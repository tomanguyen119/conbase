using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.Workflow;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Security;

/// <summary>
/// Bảo mật → Chính sách xuất tài liệu (sec.export.manage): classification rules and export policies of the tenant, each change versioned with a
/// snapshot in sec.ExportPolicyChange and written to the audit log. Bảo mật → Lịch sử xuất tài liệu (sec.export.audit): search, statistics and
/// export of the export log (through the pipeline itself). System-level rows (TenantId NULL) are shown read-only.
/// </summary>
public sealed class ExportPolicyService(IExportSecurityRepository repo, ICurrentUser me, IAuthorizationService authz, IDbSession db, IAuditService audit,
    IClock clock)
{
    public const string ClassificationEntity = "CLASSIFICATION", PolicyEntity = "POLICY";
    private const string Conflict = "Bản ghi vừa được người khác cập nhật. Tải lại rồi thử lại.";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static readonly string[] Purposes = [ExportPurposes.Export, ExportPurposes.Print, ExportPurposes.Download, ExportPurposes.Preview];

    /// <summary>Module codes used by the shared contract and the modules routed through the pipeline (suggestions; any valid code is accepted).</summary>
    /// <summary>Module codes of the shared export inventory (<see cref="ExportCatalog"/>).</summary>
    public static readonly string[] KnownModules = ExportCatalog.Points.Select(p => p.Module).Distinct().ToArray();

    private static byte[]? Rv(string? rowVersion) => string.IsNullOrWhiteSpace(rowVersion) ? null : Convert.FromBase64String(rowVersion);

    // ---- catalogue -------------------------------------------------------------------------------------------------------------------------

    public async Task<ExportPolicyOptions> CatalogAsync()
    {
        if (!await authz.HasPermissionAsync(Permissions.Security.ExportManage) && !await authz.HasPermissionAsync(Permissions.Security.ExportAudit))
            throw new ForbiddenException();
        var seen = await repo.KnownDocumentTypesAsync(me.TenantId);
        var known = ExportCatalog.Points.Select(p => (p.Module, p.DocumentType)).Concat(seen).ToList();
        var modules = known.Select(k => k.Module).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(m => m)
            .Select(m => new ExportCatalogModule(m, known.Where(s => string.Equals(s.Module, m, StringComparison.OrdinalIgnoreCase))
                .Select(s => s.DocumentType).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToList()))
            .ToList();
        return new ExportPolicyOptions(modules, ExportCatalog.Points, ExportFormats.All, Purposes, DocumentClassifications.All, ExportPolicyActions.All, await repo.RolesAsync(me.TenantId));
    }

    // ---- classification rules --------------------------------------------------------------------------------------------------------------

    public async Task<IReadOnlyList<ClassificationRuleDto>> ClassificationsAsync()
    {
        await authz.EnsurePermissionAsync(Permissions.Security.ExportManage);
        return await repo.ClassificationRulesAsync(me.TenantId, activeOnly: false);
    }

    public async Task<ClassificationRuleDto> SaveClassificationAsync(long? id, ClassificationRuleInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Security.ExportManage);
        var module = (input.Module ?? "").Trim().ToUpperInvariant();
        var docType = string.IsNullOrWhiteSpace(input.DocumentType) ? null : input.DocumentType.Trim().ToUpperInvariant();
        if (!ExportPolicyEvaluator.ValidCode(module, 40)) throw ValidationException.For("module", "Mã phân hệ: chữ in hoa, số, dấu gạch dưới (tối đa 40 ký tự).");
        if (docType is not null && !ExportPolicyEvaluator.ValidCode(docType, 60))
            throw ValidationException.For("documentType", "Loại tài liệu: chữ in hoa, số, dấu gạch dưới (tối đa 60 ký tự).");
        if (!DocumentClassifications.All.Contains(input.Classification)) throw ValidationException.For("classification", "Mức độ bảo mật không hợp lệ.");
        var clean = input with { Module = module, DocumentType = docType, Note = AdminService.Optional(input.Note, "note", 500) };

        return await db.InTransactionAsync(async () =>
        {
            if (await repo.ClassificationRuleExistsAsync(me.TenantId, module, docType, id ?? 0))
                throw new ConflictException("Đã có quy tắc phân loại cho phân hệ / loại tài liệu này.", "DUPLICATE_RULE");
            ClassificationRuleDto? before = null;
            long ruleId;
            if (id is { } existing)
            {
                before = await repo.ClassificationRuleAsync(me.TenantId, existing);
                if (before is null || before.IsSystem) throw new NotFoundException("Quy tắc phân loại", existing);
                if (!await repo.UpdateClassificationRuleAsync(me.TenantId, existing, clean, Rv(input.RowVersion), me.UserId))
                    throw new ConflictException(Conflict, "CONCURRENCY_CONFLICT");
                ruleId = existing;
            }
            else ruleId = await repo.InsertClassificationRuleAsync(me.TenantId, clean, me.UserId);
            var after = (await repo.ClassificationRuleAsync(me.TenantId, ruleId))!;
            await repo.InsertChangeAsync(me.TenantId, ClassificationEntity, ruleId, after.VersionNo, before is null ? "CREATE" : "UPDATE", Snapshot(after), me.UserId);
            await audit.WriteAsync(before is null ? "CREATE" : "UPDATE", "sec.DocumentClassificationRule", ruleId, before, after);
            return after;
        });
    }

    public async Task DeleteClassificationAsync(long id, string? rowVersion)
    {
        await authz.EnsurePermissionAsync(Permissions.Security.ExportManage);
        await db.InTransactionAsync(async () =>
        {
            var before = await repo.ClassificationRuleAsync(me.TenantId, id);
            if (before is null || before.IsSystem) throw new NotFoundException("Quy tắc phân loại", id);
            if (!await repo.DeleteClassificationRuleAsync(me.TenantId, id, Rv(rowVersion), me.UserId)) throw new ConflictException(Conflict, "CONCURRENCY_CONFLICT");
            await repo.InsertChangeAsync(me.TenantId, ClassificationEntity, id, before.VersionNo + 1, "DELETE", Snapshot(before), me.UserId);
            await audit.WriteAsync("DELETE", "sec.DocumentClassificationRule", id, before, null);
        });
    }

    // ---- export policies -------------------------------------------------------------------------------------------------------------------

    public async Task<IReadOnlyList<ExportPolicyDto>> PoliciesAsync()
    {
        await authz.EnsurePermissionAsync(Permissions.Security.ExportManage);
        return await repo.PoliciesAsync(me.TenantId, activeOnly: false);
    }

    public async Task<ExportPolicyDto> SavePolicyAsync(long? id, ExportPolicyInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Security.ExportManage);
        var name = AdminService.Required(input.PolicyName, "policyName");
        if (name.Length > 200) throw ValidationException.For("policyName", "Tối đa 200 ký tự.");
        if (!ExportPolicyActions.All.Contains(input.PolicyAction)) throw ValidationException.For("policyAction", "Loại chính sách không hợp lệ.");
        string? Code(string? v, string field, int max)
        {
            if (string.IsNullOrWhiteSpace(v)) return null;
            var c = v.Trim().ToUpperInvariant();
            if (!ExportPolicyEvaluator.ValidCode(c, max)) throw ValidationException.For(field, "Chỉ gồm chữ in hoa, số, dấu gạch dưới.");
            return c;
        }
        var module = Code(input.Module, "module", 40);
        var docType = Code(input.DocumentType, "documentType", 60);
        if (docType is not null && module is null) throw ValidationException.For("module", "Chọn phân hệ khi giới hạn theo loại tài liệu.");
        var classification = string.IsNullOrWhiteSpace(input.Classification) ? null : input.Classification;
        if (classification is not null && !DocumentClassifications.All.Contains(classification)) throw ValidationException.For("classification", "Mức độ bảo mật không hợp lệ.");
        var format = string.IsNullOrWhiteSpace(input.ExportFormat) ? null : input.ExportFormat;
        if (format is not null && !ExportFormats.All.Contains(format)) throw ValidationException.For("exportFormat", "Định dạng không hợp lệ.");
        var purpose = string.IsNullOrWhiteSpace(input.Purpose) ? null : input.Purpose;
        if (purpose is not null && !Purposes.Contains(purpose)) throw ValidationException.For("purpose", "Mục đích không hợp lệ.");
        long? limit = null;
        if (ExportPolicyActions.IsLimit(input.PolicyAction))
        {
            if (input.LimitValue is not > 0) throw ValidationException.For("limitValue", "Nhập giới hạn lớn hơn 0.");
            limit = input.LimitValue;
            if (input.PolicyAction == ExportPolicyActions.MaxRows && limit > 10_000_000) throw ValidationException.For("limitValue", "Tối đa 10 000 000 dòng.");
            if (input.PolicyAction == ExportPolicyActions.MaxFileSize && limit > 2L * 1024 * 1024 * 1024) throw ValidationException.For("limitValue", "Tối đa 2 GB.");
        }
        if (input.RoleId is { } roleId && !await repo.RoleExistsAsync(me.TenantId, roleId)) throw ValidationException.For("roleId", "Vai trò không tồn tại.");
        var clean = input with
        {
            PolicyName = name, Module = module, DocumentType = docType, Classification = classification, ExportFormat = format, Purpose = purpose,
            LimitValue = limit, Note = AdminService.Optional(input.Note, "note", 500),
        };

        return await db.InTransactionAsync(async () =>
        {
            ExportPolicyDto? before = null;
            long policyId;
            if (id is { } existing)
            {
                before = await repo.PolicyAsync(me.TenantId, existing);
                if (before is null || before.IsSystem) throw new NotFoundException("Chính sách xuất", existing);
                if (!await repo.UpdatePolicyAsync(me.TenantId, existing, clean, Rv(input.RowVersion), me.UserId))
                    throw new ConflictException(Conflict, "CONCURRENCY_CONFLICT");
                policyId = existing;
            }
            else policyId = await repo.InsertPolicyAsync(me.TenantId, clean, me.UserId);
            var after = (await repo.PolicyAsync(me.TenantId, policyId))!;
            await repo.InsertChangeAsync(me.TenantId, PolicyEntity, policyId, after.VersionNo, before is null ? "CREATE" : "UPDATE", Snapshot(after), me.UserId);
            await audit.WriteAsync(before is null ? "CREATE" : "UPDATE", "sec.ExportPolicy", policyId, before, after);
            return after;
        });
    }

    public async Task DeletePolicyAsync(long id, string? rowVersion)
    {
        await authz.EnsurePermissionAsync(Permissions.Security.ExportManage);
        await db.InTransactionAsync(async () =>
        {
            var before = await repo.PolicyAsync(me.TenantId, id);
            if (before is null || before.IsSystem) throw new NotFoundException("Chính sách xuất", id);
            if (!await repo.DeletePolicyAsync(me.TenantId, id, Rv(rowVersion), me.UserId)) throw new ConflictException(Conflict, "CONCURRENCY_CONFLICT");
            await repo.InsertChangeAsync(me.TenantId, PolicyEntity, id, before.VersionNo + 1, "DELETE", Snapshot(before), me.UserId);
            await audit.WriteAsync("DELETE", "sec.ExportPolicy", id, before, null);
        });
    }

    public async Task<IReadOnlyList<PolicyChangeDto>> HistoryAsync(string entityType, long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Security.ExportManage);
        var type = (entityType ?? "").ToUpperInvariant();
        if (type is not (ClassificationEntity or PolicyEntity)) throw ValidationException.For("entityType", "Loại lịch sử không hợp lệ.");
        return await repo.ChangesAsync(me.TenantId, type, id);
    }

    private static string Snapshot(object o) => JsonSerializer.Serialize(o, Json);

    // ---- export log ------------------------------------------------------------------------------------------------------------------------

    private static void Check(ExportAuditQuery q)
    {
        if (q.From is { } f && q.To is { } t && t < f) throw ValidationException.For("to", "Đến ngày phải sau từ ngày.");
        if (q.Result is { } r && !ExportAuditResults.All.Contains(r)) throw ValidationException.For("result", "Kết quả không hợp lệ.");
        if (q.Classification is { } c && !DocumentClassifications.All.Contains(c)) throw ValidationException.For("classification", "Mức độ bảo mật không hợp lệ.");
        if (q.Search is { Length: > 100 }) throw ValidationException.For("search", "Tối đa 100 ký tự.");
    }

    public async Task<PagedResult<ExportAuditRow>> AuditAsync(ExportAuditQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Security.ExportAudit);
        Check(q);
        return await repo.AuditAsync(me.TenantId, q);
    }

    public async Task<ExportAuditStats> StatsAsync(ExportAuditQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Security.ExportAudit);
        Check(q);
        return await repo.AuditStatsAsync(me.TenantId, q);
    }

    public const int MaxAuditExportRows = 50_000;

    /// <summary>Rows of the export log for its own export (the caller passes them through the pipeline as SECURITY / EXPORT_AUDIT_LOG).</summary>
    public async Task<IReadOnlyList<ExportAuditRow>> AuditRowsForExportAsync(ExportAuditQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Security.ExportAudit);
        Check(q);
        return await repo.AuditForExportAsync(me.TenantId, q, MaxAuditExportRows + 1);
    }

    // ---- approval requests ------------------------------------------------------------------------------------------------------------------

    /// <summary>box=mine (default): the caller's own requests · box=all: every request of the tenant (sec.export.audit).</summary>
    public async Task<PagedResult<ExportApprovalRow>> ApprovalsAsync(string? box, ListQuery q)
    {
        var all = string.Equals(box, "all", StringComparison.OrdinalIgnoreCase);
        if (all) await authz.EnsurePermissionAsync(Permissions.Security.ExportAudit);
        else if (!me.IsAuthenticated) throw new UnauthorizedException();
        return await repo.ApprovalsAsync(me.TenantId, all ? null : me.UserId, q);
    }

    public DateTime Now => clock.UtcNow;
}

/// <summary>
/// EXPORT_REQUEST documents of the shared workflow engine: approving grants the requester one download of exactly that export within
/// <see cref="ExportSecurityOptions.ApprovalGrantHours"/>; rejecting / returning / cancelling closes the request (a new attempt starts a new one).
/// </summary>
public sealed class ExportApprovalHandler(IExportSecurityRepository repo, ICurrentUser me, IAuthorizationService authz, IAuditService audit, IClock clock,
    INotificationService notifications, ExportSecurityOptions options) : IWorkflowDocumentHandler
{
    public string DocumentType => DocumentTypes.ExportRequest;

    public async Task<bool> CanViewDocumentAsync(long documentId)
    {
        var a = await repo.ApprovalAsync(me.TenantId, documentId);
        return a is not null && (a.RequestedBy == me.UserId || await authz.HasPermissionAsync(Permissions.Security.ExportAudit));
    }

    private async Task<ExportApprovalHead> HeadAsync(InstanceRow instance) =>
        await repo.ApprovalAsync(me.TenantId, instance.DocumentId, forUpdate: true) ?? throw new NotFoundException("Yêu cầu xuất tài liệu", instance.DocumentId);

    public async Task OnApprovedAsync(InstanceRow instance)
    {
        var a = await HeadAsync(instance);
        var now = clock.UtcNow;
        var until = now.AddHours(Math.Clamp(options.ApprovalGrantHours, 1, 24 * 7));
        if (!await repo.SetApprovalStatusAsync(a.Id, ExportApprovalStatus.Pending, ExportApprovalStatus.Approved, now, until))
            throw new BusinessRuleException("INVALID_STATUS", "Yêu cầu xuất không ở trạng thái chờ duyệt.");
        await audit.WriteAsync("APPROVE", "sec.ExportApprovalRequest", a.Id, new { a.Status }, new { Status = ExportApprovalStatus.Approved, ExpiresAt = until, WorkflowInstanceId = instance.Id });
        await notifications.NotifyOnceAsync(me.TenantId, [a.RequestedBy], $"export-approval:{a.Id}:approved", "SECURITY",
            $"Yêu cầu xuất {a.RequestNo} đã được duyệt",
            $"Bạn có thể tải {a.FileName} một lần trước {until.AddHours(7).ToString("HH:mm dd/MM/yyyy", CultureInfo.InvariantCulture)} (giờ Việt Nam) – mở lại màn hình và bấm xuất.",
            "sec.ExportApprovalRequest", a.Id);
    }

    private async Task CloseAsync(InstanceRow instance, string status, string verb)
    {
        var a = await HeadAsync(instance);
        if (!await repo.SetApprovalStatusAsync(a.Id, ExportApprovalStatus.Pending, status, clock.UtcNow, null))
            throw new BusinessRuleException("INVALID_STATUS", "Yêu cầu xuất không ở trạng thái chờ duyệt.");
        await audit.WriteAsync(status, "sec.ExportApprovalRequest", a.Id, new { a.Status }, new { Status = status, WorkflowInstanceId = instance.Id });
        if (status != ExportApprovalStatus.Cancelled)
            await notifications.NotifyOnceAsync(me.TenantId, [a.RequestedBy], $"export-approval:{a.Id}:{status.ToLowerInvariant()}", "SECURITY",
                $"Yêu cầu xuất {a.RequestNo} {verb}", $"Tệp {a.FileName} không được xuất.", "sec.ExportApprovalRequest", a.Id);
    }

    public Task OnRejectedAsync(InstanceRow instance) => CloseAsync(instance, ExportApprovalStatus.Rejected, "bị từ chối");
    public Task OnReturnedAsync(InstanceRow instance) => CloseAsync(instance, ExportApprovalStatus.Returned, "bị trả lại");
    public Task OnCancelledAsync(InstanceRow instance) => CloseAsync(instance, ExportApprovalStatus.Cancelled, "đã hủy");
}

/// <summary>Redeemed link: who it was issued to and for which file. The handler re-checks the user's permission now (rights may have changed).</summary>
public sealed record DownloadGrant(long TenantId, long CompanyId, long UserId, bool IsTenantAdmin, string Resource, string Key, DateTime ExpiresAt);

/// <summary>
/// A module that hands out a link (client portal, e-mail) registers one handler per resource. The endpoint redeems the token, runs the scope AS the
/// user it was issued to (<see cref="SystemActor.ActAsRecipient"/>: rights and data scope as they are now) and calls <see cref="DownloadAsync"/>,
/// which must check the permission again and produce the file through <see cref="IExportSecurityPipeline"/>.
/// </summary>
public interface ISignedDownloadHandler
{
    string Resource { get; }
    Task<ExportResult> DownloadAsync(string key);
}

/// <summary>
/// Short-lived signed download links (HMAC-SHA256, minutes) bound to tenant + company + user + resource + key. No public file URL exists: the link
/// alone is useless after it expires, for another user, or once the user lost access (checked when it is redeemed). Tokens are never logged.
/// </summary>
public sealed class DownloadTokenService(ExportSecurityOptions options, ICurrentUser me, IClock clock, IExportSecurityRepository repo)
{
    private const string Version = "d1";

    private byte[] Key()
    {
        if (options.DownloadTokenKey is not { Length: >= 32 }) throw new InvalidOperationException("Security:Export:DownloadTokenKey is not configured.");
        return Encoding.UTF8.GetBytes(options.DownloadTokenKey);
    }

    /// <summary>Issues a link for the signed-in user. <paramref name="resource"/> names the handler, <paramref name="key"/> the file inside it.</summary>
    public string Issue(string resource, string key, int? minutes = null)
    {
        if (!me.IsAuthenticated || me.UserId <= 0) throw new UnauthorizedException();
        if (!ExportPolicyEvaluator.ValidCode(resource, 60)) throw new ArgumentException("Resource must be an upper-case code.", nameof(resource));
        if (string.IsNullOrEmpty(key) || key.Length > 200 || key.Contains('|')) throw new ArgumentException("Invalid key.", nameof(key));
        var ttl = Math.Clamp(minutes ?? options.DownloadTokenMinutes, 1, 60);
        var exp = new DateTimeOffset(clock.UtcNow.AddMinutes(ttl), TimeSpan.Zero).ToUnixTimeSeconds();
        var payload = string.Join('|', Version, me.TenantId, me.CompanyId, me.UserId, resource, key, exp);
        var body = Base64Url(Encoding.UTF8.GetBytes(payload));
        return body + "." + Base64Url(HMACSHA256.HashData(Key(), Encoding.ASCII.GetBytes(body)));
    }

    /// <summary>Validates signature, expiry and that the user is still an active user (not locked) of that tenant and company. Any failure: 404.</summary>
    public async Task<DownloadGrant> RedeemAsync(string token)
    {
        static NotFoundException Gone() => new("Liên kết tải", "—");
        if (string.IsNullOrEmpty(token) || token.Length > 1000) throw Gone();
        var dot = token.IndexOf('.');
        if (dot <= 0) throw Gone();
        var body = token[..dot];
        byte[] sig;
        string payload;
        try { sig = FromBase64Url(token[(dot + 1)..]); payload = Encoding.UTF8.GetString(FromBase64Url(body)); }
        catch (FormatException) { throw Gone(); }
        if (!CryptographicOperations.FixedTimeEquals(sig, HMACSHA256.HashData(Key(), Encoding.ASCII.GetBytes(body)))) throw Gone();
        var p = payload.Split('|');
        if (p.Length != 7 || p[0] != Version || !long.TryParse(p[1], out var tenantId) || !long.TryParse(p[2], out var companyId)
            || !long.TryParse(p[3], out var userId) || !long.TryParse(p[6], out var exp)) throw Gone();
        var expiresAt = DateTimeOffset.FromUnixTimeSeconds(exp).UtcDateTime;
        if (expiresAt <= clock.UtcNow) throw Gone();
        var user = await repo.ActiveUserAsync(tenantId, userId, companyId);
        if (user is null || !user.InCompany) throw Gone();
        return new DownloadGrant(tenantId, companyId, userId, user.IsTenantAdmin, p[4], p[5], expiresAt);
    }

    private static string Base64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    private static byte[] FromBase64Url(string s)
    {
        var t = s.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(t.PadRight(t.Length + (4 - t.Length % 4) % 4, '='));
    }
}
