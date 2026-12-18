using System.IO.Compression;
using System.Security.Cryptography;
using Conbase.Application.Abstractions;
using Conbase.Application.Identity;
using Conbase.Application.Workflow;
using Conbase.Domain;
using Conbase.Shared;
using Microsoft.Extensions.Logging;

namespace Conbase.Application.Security;

/// <summary>
/// The one Export Security Pipeline (spec §39 steps 2–9). Every file a person (or a background job acting for a person) receives from Conbase goes
/// through <see cref="ExportAsync"/>:
/// 2 identity + tenant from <see cref="ICurrentUser"/> (or the <see cref="SystemActor"/> of a background job) – never from the client;
/// 3 the module has already checked its own data permission (it calls the pipeline only after that);
/// 4 classification (tenant/system rules, module proposal, default INTERNAL); 5 export policy (deny, step-up, max rows, MFA, approval);
/// 6 the module produces the file; 7 watermark through <see cref="IWatermarkService"/>; sidecars are zipped with the file (never for IFC / previews: the manifest goes to the audit);
/// 8 audit row in sec.ExportAuditLog for EVERY attempt – allowed, refused, failed, waiting for approval – with the SHA-256 of what was delivered;
/// 9 the file is returned. Defaults keep today's behaviour: no policy = allowed, no rule = INTERNAL, audit always on.
/// Do not call it inside a database transaction: a refusal throws, and the caller's rollback would also discard the approval request it created.
/// </summary>
public sealed class ExportSecurityPipeline(
    IExportSecurityRepository repo, IWatermarkService watermark, ICurrentUser me, SystemActor system, ExportActorContext actorContext, IClock clock,
    IDbSession db, WorkflowService workflow, INumberingService numbering, SecurityPolicyService tenantPolicies, StepUpGuard stepUp,
    SecurityEvents events, SecurityDetector detector, ExportSecurityOptions options, ILogger<ExportSecurityPipeline> logger) : IExportSecurityPipeline
{
    private static readonly string[] Purposes = [ExportPurposes.Export, ExportPurposes.Print, ExportPurposes.Download, ExportPurposes.Preview];

    private sealed record Actor(long TenantId, long? CompanyId, long? UserId, bool IsSystem, string? Detail);

    public async Task<ExportResult> ExportAsync(ExportRequest request, Func<Task<ExportFile>> produce)
    {
        Validate(request);
        var actor = ResolveActor();
        var now = clock.UtcNow;
        var rules = await repo.ClassificationRulesAsync(actor.TenantId, activeOnly: true);
        var classification = ExportPolicyEvaluator.Classify(rules, request.Module, request.DocumentType, request.Classification);
        var roles = actor.UserId is { } uid ? await repo.RoleIdsOfUserAsync(actor.TenantId, uid, clock.Today) : [];
        var decision = ExportPolicyEvaluator.Evaluate(await repo.PoliciesAsync(actor.TenantId, activeOnly: true),
            new ExportFacts(request.Module, request.DocumentType, classification, request.Format, request.Purpose, roles));

        var watermarked = false; // what the watermark service actually did (ApplyDetailed), not only what was decided
        Task<long> Audit(string result, string? reason, ExportPolicyDto? policy, WatermarkDecision? wm = null, ExportFile? delivered = null,
            string? sha = null, long? approvalId = null, IReadOnlyList<string>? notes = null) =>
            repo.InsertAuditAsync(new ExportAuditEntry(actor.TenantId, actor.CompanyId, actor.UserId, actor.IsSystem ? "SYSTEM" : "USER", actor.Detail,
                request.Module, request.DocumentType, request.Format, request.Purpose, classification, Trim(delivered?.FileName ?? request.FileName, 260)!,
                Trim(request.DocumentCode, 100), Trim(request.EntityName, 100), request.EntityId, request.ProjectId, result, reason, policy?.Id,
                policy?.VersionNo, wm?.PolicyId, wm?.PolicyVersion, wm?.TemplateId, watermarked && result == ExportAuditResults.Success,
                request.RowCount, delivered?.Content.LongLength, sha, approvalId, notes is { Count: > 0 } ? Trim(string.Join(" | ", notes), 1000) : null,
                Trim(me.IpAddress, 64), actor.IsSystem ? null : me.SessionId, Trim(me.CorrelationId, 64)));

        async Task<ExportBlockedException> Refuse(string reason, ExportPolicyDto? policy, string message, int status = 422,
            IReadOnlyDictionary<string, string[]>? details = null, string result = ExportAuditResults.Denied, long? approvalId = null)
        {
            await Audit(result, reason, policy, approvalId: approvalId);
            return new ExportBlockedException(reason, message, status, details);
        }

        // 5a. deny (tenant / role / module / classification / format / purpose)
        if (decision.DenyRule is { } deny)
            throw await Refuse(ExportReasons.Denied, deny, $"Chính sách bảo mật không cho phép xuất tài liệu này ({deny.PolicyName}).", 403);

        // 5b. tenant setting "export requires step-up" (security phase 2) – bulk data exports by a person
        if (!actor.IsSystem && request.Purpose == ExportPurposes.Export && (await tenantPolicies.GetAsync(actor.TenantId)).ExportRequiresStepUp)
        {
            try { await stepUp.EnsureAsync(); }
            catch (StepUpRequiredException) { await Audit(ExportAuditResults.Denied, ExportReasons.StepUpRequired, null); throw; }
        }

        // 5c. max rows – before anything is produced when the module knows the count
        if (decision.MaxRows is { } maxRows && request.RowCount is { } rows && rows > maxRows)
            throw await Refuse(ExportReasons.TooManyRows, decision.MaxRowsRule,
                $"Tệp có {rows:N0} dòng, vượt giới hạn {maxRows:N0} dòng mỗi lần xuất. Hãy lọc bớt dữ liệu rồi xuất lại.");

        // 5d. MFA – a recent step-up confirmed with a second factor in this session
        if (decision.MfaRule is { } mfaRule)
        {
            if (actor.IsSystem)
                throw await Refuse(ExportReasons.SystemCannotConfirm, mfaRule, "Tài liệu này yêu cầu xác thực hai lớp khi xuất – tác vụ tự động không thể xuất.");
            if (!await HasRecentMfaAsync(actor, now))
                throw await Refuse(ExportReasons.MfaRequired, mfaRule,
                    "Xuất tài liệu này cần xác thực hai lớp: nhập mã từ ứng dụng xác thực rồi thử lại. Nếu chưa bật, hãy bật trong Trung tâm bảo mật.");
        }

        // 5e. approval through the workflow engine – one approved, unused, unexpired grant for exactly this export scope
        long? grantId = null;
        if (decision.ApprovalRule is { } approvalRule)
        {
            if (actor.IsSystem)
                throw await Refuse(ExportReasons.SystemCannotConfirm, approvalRule, "Tài liệu này cần phê duyệt trước khi xuất – tác vụ tự động không thể xuất.");
            var fingerprint = ExportPolicyEvaluator.Fingerprint(actor.TenantId, actor.UserId!.Value, request, classification);
            grantId = await repo.ClaimApprovalGrantAsync(actor.TenantId, actor.UserId.Value, fingerprint, now);
            if (grantId is null)
            {
                var (approval, created) = await RequestApprovalAsync(actor, request, classification, fingerprint, approvalRule);
                var details = new Dictionary<string, string[]>
                {
                    ["approvalRequestId"] = [approval.Id.ToString()], ["requestNo"] = [approval.RequestNo], ["status"] = [approval.Status],
                };
                throw await Refuse(ExportReasons.ApprovalRequired, approvalRule, created
                        ? $"Xuất tài liệu này cần phê duyệt. Đã gửi yêu cầu {approval.RequestNo}; khi được duyệt bạn sẽ nhận thông báo và tải lại trong {options.ApprovalGrantHours} giờ."
                        : $"Yêu cầu xuất {approval.RequestNo} đang chờ phê duyệt. Bạn sẽ nhận thông báo khi được duyệt.",
                    details: details, result: ExportAuditResults.PendingApproval, approvalId: approval.Id);
            }
        }

        // 6. produce
        ExportFile file;
        try { file = await produce(); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (grantId is { } g) await repo.ReleaseApprovalGrantAsync(g);
            await Audit(ExportAuditResults.Failed, ex is AppException app ? Trim(app.Code, 40) : ExportReasons.ProduceFailed, null, approvalId: grantId);
            throw;
        }

        // 7. watermark (resolved for this user / tenant / role / module / document / classification; applied according to the format)
        var notes = new List<string>();
        WatermarkDecision? wm = null;
        try
        {
            wm = await watermark.ResolveAsync(new WatermarkScope(request.Module, request.DocumentType, request.Format, classification, request.Purpose,
                request.DocumentCode, now));
            notes.AddRange(wm.Notes);
            if (wm.Apply)
            {
                var applied = watermark.ApplyDetailed(file, request.Format, wm);
                file = applied.File;
                watermarked = applied.Applied;
                notes.AddRange(applied.Notes);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Watermark failed for export {Module}/{DocumentType} ({Format})", request.Module, request.DocumentType, request.Format);
            if (grantId is { } g) await repo.ReleaseApprovalGrantAsync(g);
            await Audit(ExportAuditResults.Failed, ExportReasons.WatermarkFailed, null, wm, approvalId: grantId);
            throw;
        }

        // sidecars (CSV README when the watermark policy asks for one, IFC manifest …). An IFC model is delivered unchanged – the in-app IFC
        // viewers load it from the same URL – so its manifest is recorded in the audit instead of zipped; other formats get one .zip.
        var auditNotes = new List<string>(notes);
        if (file.Sidecars is { Count: > 0 } sidecars)
        {
            if (KeepUnzipped(request))
            {
                file = file with { Sidecars = null };
                auditNotes.AddRange(sidecars.Select(DescribeSidecar));
                notes.Add("Mô hình được giao nguyên vẹn; thông tin nhận diện (manifest) được ghi vào nhật ký xuất.");
            }
            else
            {
                file = Zip(file, sidecars);
                notes.Add($"Tệp được nén kèm {sidecars.Count} tệp mô tả (.zip).");
                auditNotes.Add(notes[^1]);
            }
        }

        // 5f. max file size – of what would actually be delivered
        if (decision.MaxFileSize is { } maxBytes && file.Content.LongLength > maxBytes)
        {
            if (grantId is { } g) await repo.ReleaseApprovalGrantAsync(g);
            throw await Refuse(ExportReasons.TooLarge, decision.MaxSizeRule,
                $"Tệp xuất ({file.Content.LongLength / 1024.0 / 1024.0:N1} MB) vượt giới hạn {maxBytes / 1024.0 / 1024.0:N1} MB. Hãy lọc bớt dữ liệu rồi xuất lại.",
                approvalId: grantId);
        }

        // 8. audit + security event (never the content: name, size and hash only)
        var sha = Convert.ToHexString(SHA256.HashData(file.Content)).ToLowerInvariant();
        var governing = grantId is not null ? decision.ApprovalRule : decision.MfaRule ?? decision.MaxSizeRule ?? decision.MaxRowsRule;
        // "Enable Audit Tracking" off (watermark policy) only silences successful on-screen previews; exports, downloads, prints, refusals and
        // failures are always recorded (export control evidence, spec §41 "Export Audit").
        long? auditId = wm?.AuditTracking == false && request.Purpose == ExportPurposes.Preview && grantId is null ? null
            : await Audit(ExportAuditResults.Success, grantId is null ? null : ExportReasons.ApprovalGrantUsed, governing, wm, file, sha, grantId, auditNotes);
        if (grantId is { } used && auditId is { } aid) await repo.LinkApprovalGrantAuditAsync(used, aid);
        if (!actor.IsSystem && request.Purpose == ExportPurposes.Export && !actorContext.SecurityEventByCaller)
        {
            var resource = Trim($"{request.Module}/{request.DocumentType}:{file.FileName}", 300);
            await events.WriteAsync(new SecurityEventEntry("DATA_EXPORT", "SUCCESS", "INFO", actor.TenantId, actor.UserId, me.IpAddress,
                SessionId: me.SessionId, Resource: resource, Detail: request.RowCount is { } n ? $"rows:{n}" : null));
            await detector.AfterExportAsync(resource!);
        }

        // 9. return
        return new ExportResult(file, auditId, classification, watermarked, notes);
    }

    /// <summary>What the export screen needs before the user clicks: allowed, classification, MFA / approval, CSV warning, limits.</summary>
    public async Task<ExportPreflight> PreflightAsync(string module, string documentType, string format, string purpose)
    {
        if (!me.IsAuthenticated) throw new UnauthorizedException();
        var req = new ExportRequest(module, documentType, format, "preflight", Purpose: purpose);
        Validate(req);
        var actor = ResolveActor();
        var rules = await repo.ClassificationRulesAsync(actor.TenantId, activeOnly: true);
        var classification = ExportPolicyEvaluator.Classify(rules, module, documentType, null);
        var roles = await repo.RoleIdsOfUserAsync(actor.TenantId, actor.UserId!.Value, clock.Today);
        var d = ExportPolicyEvaluator.Evaluate(await repo.PoliciesAsync(actor.TenantId, activeOnly: true),
            new ExportFacts(module, documentType, classification, format, purpose, roles));
        var mfaOk = d.MfaRule is null || await HasRecentMfaAsync(actor, clock.UtcNow);
        return new ExportPreflight(d.Allowed, classification, d.MfaRule is not null, mfaOk, d.ApprovalRule is not null,
            ExportPolicyEvaluator.Warning(format, classification), d.MaxRows, d.MaxFileSize,
            d.DenyRule is { } deny ? $"Chính sách bảo mật không cho phép xuất tài liệu này ({deny.PolicyName})." : null);
    }

    private Actor ResolveActor()
    {
        if (system.Active)
        {
            if (system.TenantId <= 0) throw new InvalidOperationException("A background export must act for a tenant (SystemActor.ActFor / ActAsRecipient).");
            if (actorContext.SignedLink && system.UserId > 0)
                return new Actor(system.TenantId, system.CompanyId > 0 ? system.CompanyId : null, system.UserId, false, "Tải qua liên kết có ký");
            var who = system.UserId > 0 ? $"người nhận #{system.UserId}" : null;
            var detail = string.Join(" – ", new[] { actorContext.SystemDetail, who }.Where(x => !string.IsNullOrEmpty(x)));
            return new Actor(system.TenantId, system.CompanyId > 0 ? system.CompanyId : null, system.UserId > 0 ? system.UserId : null, true,
                detail.Length == 0 ? "Tác vụ hệ thống" : Trim(detail, 300));
        }
        if (!me.IsAuthenticated || me.TenantId <= 0 || me.UserId <= 0) throw new UnauthorizedException();
        return new Actor(me.TenantId, me.CompanyId > 0 ? me.CompanyId : null, me.UserId, false, null);
    }

    private async Task<bool> HasRecentMfaAsync(Actor actor, DateTime now) =>
        me.SessionId is { } sid && await repo.SessionAsync(sid) is { } s && ExportPolicyEvaluator.HasRecentMfa(s, actor.TenantId, actor.UserId!.Value, now);

    private async Task<(ExportApprovalHead Approval, bool Created)> RequestApprovalAsync(Actor actor, ExportRequest r, string classification, string fingerprint,
        ExportPolicyDto rule)
    {
        if (await repo.PendingApprovalAsync(actor.TenantId, actor.UserId!.Value, fingerprint) is { } pending) return (pending, false);
        if (actor.CompanyId is not { } companyId) throw new ForbiddenException("Chọn công ty làm việc trước khi xuất tài liệu.");
        try
        {
            var id = await db.InTransactionAsync(async () =>
            {
                var no = await numbering.NextAsync("EXPORT_APPROVAL", "YCX");
                var newId = await repo.InsertApprovalAsync(new NewExportApproval(actor.TenantId, companyId, no, actor.UserId.Value, fingerprint, r, classification));
                var title = Trim($"Xuất {r.FileName} ({r.Format}, {ClassificationLabel(classification)})", 250)!;
                var instance = await workflow.SubmitAsync(new SubmitRequest(DocumentTypes.ExportRequest, newId, no, title, null, r.ProjectId, null));
                await repo.SetApprovalWorkflowAsync(newId, instance);
                return newId;
            });
            return ((await repo.ApprovalAsync(actor.TenantId, id))!, true);
        }
        catch (AppException ex) when (ex is not ExportBlockedException)
        {
            // e.g. NO_WORKFLOW / NO_APPROVER: the export stays refused and the reason is recorded
            await repo.InsertAuditAsync(new ExportAuditEntry(actor.TenantId, actor.CompanyId, actor.UserId, "USER", null, r.Module, r.DocumentType, r.Format,
                r.Purpose, classification, Trim(r.FileName, 260)!, Trim(r.DocumentCode, 100), Trim(r.EntityName, 100), r.EntityId, r.ProjectId,
                ExportAuditResults.Denied, Trim(ex.Code, 40), rule.Id, rule.VersionNo, null, null, null, false, r.RowCount, null, null, null,
                Trim(ex.Message, 1000), Trim(me.IpAddress, 64), me.SessionId, Trim(me.CorrelationId, 64)));
            throw;
        }
    }

    public static string ClassificationLabel(string c) => c switch
    {
        DocumentClassifications.Public => "Công khai", DocumentClassifications.Internal => "Nội bộ", DocumentClassifications.Confidential => "Mật",
        DocumentClassifications.HighlyConfidential => "Tuyệt mật", _ => c,
    };

    private static void Validate(ExportRequest r)
    {
        if (!ExportPolicyEvaluator.ValidCode(r.Module, 40)) throw ValidationException.For("module", "Mã phân hệ không hợp lệ.");
        if (!ExportPolicyEvaluator.ValidCode(r.DocumentType, 60)) throw ValidationException.For("documentType", "Loại tài liệu không hợp lệ.");
        if (!ExportFormats.All.Contains(r.Format)) throw ValidationException.For("format", "Định dạng xuất không hợp lệ.");
        if (!Purposes.Contains(r.Purpose)) throw ValidationException.For("purpose", "Mục đích xuất không hợp lệ.");
        if (string.IsNullOrWhiteSpace(r.FileName)) throw ValidationException.For("fileName", "Thiếu tên tệp.");
        if (r.Classification is not null && !DocumentClassifications.All.Contains(r.Classification))
            throw ValidationException.For("classification", "Mức độ bảo mật không hợp lệ.");
        if (r.RowCount is < 0) throw ValidationException.For("rowCount", "Số dòng không hợp lệ.");
    }

    /// <summary>IFC (structure must not change; viewers stream it) and previews are never wrapped in an archive.</summary>
    public static bool KeepUnzipped(ExportRequest r) => r.Format == ExportFormats.Ifc || r.Purpose == ExportPurposes.Preview;

    /// <summary>Audit text of a sidecar that was not delivered: name, size, SHA-256 and – for a short UTF-8 text manifest – its first lines.</summary>
    public static string DescribeSidecar(ExportFile f)
    {
        var sha = Convert.ToHexString(SHA256.HashData(f.Content)).ToLowerInvariant();
        var head = $"Manifest {f.FileName} ({f.Content.Length} B, SHA-256 {sha})";
        if (f.Content.Length is 0 or > 4096) return head;
        try
        {
            var text = new System.Text.UTF8Encoding(false, true).GetString(f.Content).Trim('\uFEFF', ' ', '\r', '\n');
            if (text.Any(c => char.IsControl(c) && c is not '\r' and not '\n' and not '\t')) return head;
            text = System.Text.RegularExpressions.Regex.Replace(text, @"\s+", " ");
            return head + ": " + (text.Length > 300 ? text[..300] + "…" : text);
        }
        catch (System.Text.DecoderFallbackException) { return head; }
    }

    /// <summary>One .zip with the file and its sidecars (names made unique; the archive is named after the file).</summary>
    public static ExportFile Zip(ExportFile file, IReadOnlyList<ExportFile> sidecars)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in sidecars.Prepend(file with { Sidecars = null }))
            {
                var name = Path.GetFileName(f.FileName);
                if (string.IsNullOrWhiteSpace(name)) name = "file";
                var unique = name;
                for (var i = 2; !names.Add(unique); i++) unique = $"{Path.GetFileNameWithoutExtension(name)} ({i}){Path.GetExtension(name)}";
                var entry = zip.CreateEntry(unique, CompressionLevel.Optimal);
                using var s = entry.Open();
                s.Write(f.Content);
            }
        }
        return new ExportFile(ms.ToArray(), "application/zip", Path.GetFileNameWithoutExtension(file.FileName) + ".zip");
    }

    private static string? Trim(string? s, int max) => s is null ? null : s.Length <= max ? s : s[..max];
}
