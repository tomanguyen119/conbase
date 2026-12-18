using System.Text.Json;
using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.AiOs;
using Conbase.Application.Documents;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Bim;

/// <summary>Resolves a model in the caller's tenant/company and checks project scope for the permission (outside scope → 404).</summary>
public sealed class BimAccess(IBimRepository repo, ICurrentUser me, IAuthorizationService authz)
{
    public async Task<BimModelRow> ModelAsync(long modelId, string permission)
    {
        await authz.EnsurePermissionAsync(permission);
        var m = await repo.ModelAsync(me.TenantId, me.CompanyId, modelId) ?? throw new NotFoundException("Mô hình BIM", modelId);
        await authz.EnsureProjectAccessAsync(m.ProjectId, permission);
        return m;
    }

    /// <summary>The version to read: the requested one (must belong to the model) or the current one.</summary>
    public async Task<VersionRow> VersionAsync(BimModelRow m, long? versionId, bool requireReady = true)
    {
        var id = versionId ?? m.CurrentVersionId
            ?? throw new BusinessRuleException("BIM_NO_VERSION", "Mô hình chưa có phiên bản nào xử lý xong. Hãy tải tệp IFC và chờ xử lý.");
        var v = await repo.VersionAsync(me.TenantId, id);
        if (v is null || v.ModelId != m.Id) throw new NotFoundException("Phiên bản mô hình", id);
        if (requireReady && v.Status != BimValues.Ready)
            throw new BusinessRuleException("BIM_VERSION_NOT_READY", $"Phiên bản {v.VersionNo} chưa xử lý xong (trạng thái {v.Status}).");
        return v;
    }
}

/// <summary>Models, IFC versions (upload → background job), elements, element detail, version comparison and viewpoints.</summary>
public sealed class BimModelService(IBimRepository repo, BimAccess access, ICurrentUser me, IAuthorizationService authz, IDbSession db, IAuditService audit,
    DocumentService documents, BimInsightService insight)
{
    public async Task<PagedResult<BimModelDto>> ListAsync(long? projectId, BimModelQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Bim.View);
        if (projectId is { } pid) await authz.EnsureProjectAccessAsync(pid, Permissions.Bim.View);
        var scope = await authz.GetProjectScopeAsync(Permissions.Bim.View);
        return await repo.ListModelsAsync(me.TenantId, me.CompanyId, projectId, q, scope, me.UserId);
    }

    public async Task<BimModelDetail> GetAsync(long modelId)
    {
        var m = await access.ModelAsync(modelId, Permissions.Bim.View);
        var dto = (await repo.ModelDtoAsync(me.TenantId, modelId))!;
        var versions = await repo.VersionsAsync(me.TenantId, modelId, m.CurrentVersionId);
        IReadOnlyList<StoreyDto> storeys = [];
        IReadOnlyList<TypeCountDto> types = [];
        var mapped = 0;
        if (m.CurrentVersionId is { } cv)
        {
            storeys = await repo.StoreysAsync(cv);
            types = await repo.TypeCountsAsync(cv);
            mapped = await repo.MappedElementsAsync(modelId, cv);
        }
        return new BimModelDetail(dto, versions, storeys, types, await repo.MappingStatsAsync(modelId), mapped);
    }

    private static BimModelInput Clean(BimModelInput i)
    {
        if (!BimValues.Disciplines.ContainsKey(i.Discipline ?? "")) throw ValidationException.For("discipline", "Bộ môn không hợp lệ.");
        var code = AdminService.Required(i.ModelCode, "modelCode", 50).ToUpperInvariant();
        if (!code.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.'))
            throw ValidationException.For("modelCode", "Mã mô hình chỉ gồm chữ, số, '-', '_', '.'.");
        return new BimModelInput(code, AdminService.Required(i.ModelName, "modelName"), i.Discipline!, AdminService.Optional(i.Description, "description", 1000));
    }

    public async Task<BimModelDto> CreateAsync(long projectId, BimModelInput input)
    {
        await authz.EnsureProjectAccessAsync(projectId, Permissions.Bim.Manage);
        var i = Clean(input);
        if (await repo.ModelCodeExistsAsync(projectId, i.ModelCode, null)) throw new ConflictException($"Mã mô hình {i.ModelCode} đã tồn tại trong dự án.", "DUPLICATE_CODE");
        var id = await db.InTransactionAsync(async () =>
        {
            var newId = await repo.InsertModelAsync(me.TenantId, me.CompanyId, projectId, i, me.UserId);
            await audit.WriteAsync("CREATE", "bim.Model", newId, null, i);
            return newId;
        });
        return (await repo.ModelDtoAsync(me.TenantId, id))!;
    }

    public async Task<BimModelDto> UpdateAsync(long modelId, BimModelInput input, string? status)
    {
        var m = await access.ModelAsync(modelId, Permissions.Bim.Manage);
        var i = Clean(input);
        if (status is not null and not (BimValues.Active or "ARCHIVED")) throw ValidationException.For("status", "Trạng thái không hợp lệ.");
        if (await repo.ModelCodeExistsAsync(m.ProjectId, i.ModelCode, modelId)) throw new ConflictException($"Mã mô hình {i.ModelCode} đã tồn tại trong dự án.", "DUPLICATE_CODE");
        await db.InTransactionAsync(async () =>
        {
            await repo.UpdateModelAsync(modelId, i, status, me.UserId);
            await audit.WriteAsync("UPDATE", "bim.Model", modelId, new { m.ModelCode, m.ModelName, m.Discipline, m.Status }, new { i, status });
        });
        return (await repo.ModelDtoAsync(me.TenantId, modelId))!;
    }

    /// <summary>
    /// Stores the IFC file (streamed to the document store, header checked) and queues a processing job. The file is NOT parsed here: large models are
    /// processed by the background job, and the version shows PENDING → PROCESSING → READY / FAILED.
    /// </summary>
    public async Task<ModelVersionDto> UploadVersionAsync(long modelId, IncomingFile file, string? changeNote)
    {
        var m = await access.ModelAsync(modelId, Permissions.Bim.Manage);
        if (m.Status != BimValues.Active) throw new BusinessRuleException("BIM_MODEL_ARCHIVED", "Mô hình đã lưu trữ – không tải phiên bản mới.");
        if (!string.Equals(Path.GetExtension(file.FileName ?? ""), ".ifc", StringComparison.OrdinalIgnoreCase))
            throw ValidationException.For("file", "Chỉ nhận tệp IFC (.ifc, IFC2x3 / IFC4). Tệp Revit (.rvt) cần xuất sang IFC trước.");
        var note = AdminService.Optional(changeNote, "changeNote", 1000);
        // the file is streamed to the store in its own short transaction (a large upload never holds the version transaction open)
        var safeName = SafeFileName(file.FileName);
        var docId = await documents.StoreAttachmentAsync(new UploadMeta($"{m.ModelCode} – IFC {safeName}", "DESIGN", m.ProjectId, null,
            "INTERNAL", "BIM,IFC", note, "bim.Model", m.Id), file, BimValues.Extensions, BimValues.MaxUploadBytes);
        var versionId = await db.InTransactionAsync(async () =>
        {
            var versionNo = await repo.NextVersionNoAsync(modelId);
            var vid = await repo.InsertVersionAsync(me.TenantId, modelId, versionNo, docId, safeName, file.Length, note, me.UserId);
            await repo.InsertJobAsync(me.TenantId, me.CompanyId, vid, me.UserId);
            await audit.WriteAsync("UPLOAD", "bim.ModelVersion", vid, null, new { modelId, versionNo, docId, FileName = safeName, file.Length });
            return vid;
        });
        return (await repo.VersionsAsync(me.TenantId, modelId, m.CurrentVersionId)).Single(v => v.Id == versionId);
    }

    /// <summary>Queues a failed version again (e.g. after a transient error). A file rejected as broken stays broken – upload a corrected file instead.</summary>
    public async Task<ModelVersionDto> RetryAsync(long modelId, long versionId)
    {
        var m = await access.ModelAsync(modelId, Permissions.Bim.Manage);
        var v = await access.VersionAsync(m, versionId, requireReady: false);
        if (v.Status != BimValues.Failed) throw new BusinessRuleException("BIM_NOT_FAILED", "Chỉ xử lý lại phiên bản bị lỗi.");
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.RequeueAsync(me.TenantId, versionId)) throw new ConflictException("Phiên bản vừa thay đổi trạng thái.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("RETRY", "bim.ModelVersion", versionId, null, null);
        });
        return (await repo.VersionsAsync(me.TenantId, modelId, m.CurrentVersionId)).Single(x => x.Id == versionId);
    }

    /// <summary>The IFC file of a version, for the browser viewer (which renders the geometry itself).</summary>
    public async Task<FileDownload> VersionFileAsync(long modelId, long versionId)
    {
        var m = await access.ModelAsync(modelId, Permissions.Bim.View);
        var v = await access.VersionAsync(m, versionId, requireReady: false);
        if (v.Status != BimValues.Ready) throw new BusinessRuleException("BIM_VERSION_NOT_READY", "Phiên bản chưa xử lý xong – chưa mở được trong trình xem.");
        return await documents.OpenAttachmentAsync(v.DocumentId);
    }

    public async Task<PagedResult<ElementDto>> ElementsAsync(long modelId, ElementQuery q)
    {
        var m = await access.ModelAsync(modelId, Permissions.Bim.View);
        var v = await access.VersionAsync(m, q.VersionId);
        return await repo.ElementsAsync(modelId, v.Id, q);
    }

    /// <summary>Everything about one element: attributes, properties, ERP links (details only where the caller may see them), schedule, cost share.</summary>
    public async Task<ElementDetailDto> ElementAsync(long modelId, string globalId, long? versionId)
    {
        var m = await access.ModelAsync(modelId, Permissions.Bim.View);
        var v = await access.VersionAsync(m, versionId);
        var e = await repo.ElementAsync(modelId, v.Id, globalId ?? "") ?? throw new NotFoundException("Cấu kiện", globalId ?? "");
        var props = await repo.PropertiesAsync(v.Id, e.ExpressId);
        var mappings = await MaskAsync(await repo.MappingsForElementAsync(modelId, e.GlobalId, v.Id));
        var (schedule, status) = await insight.ElementScheduleAsync(m, v, e.GlobalId);
        var cost = await insight.ElementCostAsync(m, v, e.GlobalId);
        var truncated = (await repo.VersionsAsync(me.TenantId, modelId, m.CurrentVersionId)).FirstOrDefault(x => x.Id == v.Id)?.Warnings
            .Any(w => w.Contains("dòng thuộc tính", StringComparison.Ordinal)) ?? false;
        return new ElementDetailDto(e, modelId, v.Id, v.VersionNo, props, mappings, schedule, status, cost,
            await repo.HistoryForElementAsync(modelId, e.GlobalId), truncated);
    }

    /// <summary>Hides the details of linked records the caller may not see (the link itself stays visible as "hidden").</summary>
    internal async Task<IReadOnlyList<MappingDto>> MaskAsync(IReadOnlyList<MappingDto> list)
    {
        var allowed = new Dictionary<string, bool>();
        var result = new List<MappingDto>(list.Count);
        foreach (var x in list)
        {
            if (!allowed.TryGetValue(x.TargetType, out var ok))
                allowed[x.TargetType] = ok = BimValues.Targets.TryGetValue(x.TargetType, out var t) && await authz.HasPermissionAsync(t.ViewPermission);
            result.Add(ok && !x.Hidden ? x : x with { TargetCode = null, TargetName = null, TargetStatus = null, Hidden = true });
        }
        return result;
    }

    public async Task<VersionCompareDto> CompareAsync(long modelId, long fromVersionId, long toVersionId, string? change)
    {
        var m = await access.ModelAsync(modelId, Permissions.Bim.View);
        var from = await access.VersionAsync(m, fromVersionId);
        var to = await access.VersionAsync(m, toVersionId);
        if (from.Id == to.Id) throw ValidationException.For("toVersionId", "Chọn hai phiên bản khác nhau.");
        if (change is not null and not ("ADDED" or "REMOVED" or "CHANGED")) throw ValidationException.For("change", "Loại thay đổi không hợp lệ.");
        var (added, removed, changed, unchanged, onRemoved) = await repo.CompareCountsAsync(modelId, from.Id, to.Id);
        const int max = 1000;
        var items = await repo.CompareItemsAsync(modelId, from.Id, to.Id, change, max + 1);
        return new VersionCompareDto(from.Id, from.VersionNo, to.Id, to.VersionNo, added, removed, changed, unchanged, onRemoved, items.Take(max).ToList(),
            items.Count > max);
    }

    // ---------------------------------------------------------------- viewpoints
    public async Task<IReadOnlyList<ViewpointDto>> ViewpointsAsync(long modelId)
    {
        await access.ModelAsync(modelId, Permissions.Bim.View);
        return await repo.ViewpointsAsync(modelId);
    }

    public async Task<ViewpointDto> SaveViewpointAsync(long modelId, ViewpointInput input)
    {
        var m = await access.ModelAsync(modelId, Permissions.Bim.View);
        await access.VersionAsync(m, input.VersionId);
        var name = AdminService.Required(input.Name, "name");
        static bool Json(string? s, int max)
        {
            if (s is null || s.Length > max) return false;
            try { using var d = JsonDocument.Parse(s); return d.RootElement.ValueKind == JsonValueKind.Object; }
            catch (JsonException) { return false; }
        }
        if (!Json(input.Camera, 1000)) throw ValidationException.For("camera", "Thông tin camera không hợp lệ.");
        if (input.State is not null && !Json(input.State, 200_000)) throw ValidationException.For("state", "Trạng thái hiển thị không hợp lệ hoặc quá lớn.");
        var id = await db.InTransactionAsync(async () =>
        {
            var newId = await repo.InsertViewpointAsync(me.TenantId, modelId, input with { Name = name }, me.UserId);
            await audit.WriteAsync("CREATE", "bim.Viewpoint", newId, null, new { modelId, input.VersionId, name });
            return newId;
        });
        return (await repo.ViewpointAsync(me.TenantId, id))!;
    }

    public async Task DeleteViewpointAsync(long modelId, long viewpointId)
    {
        var m = await access.ModelAsync(modelId, Permissions.Bim.View);
        var vp = await repo.ViewpointAsync(me.TenantId, viewpointId);
        if (vp is null || vp.ModelId != m.Id) throw new NotFoundException("Góc nhìn", viewpointId);
        if (vp.CreatedBy != me.UserId && !await authz.HasPermissionAsync(Permissions.Bim.Manage))
            throw new ForbiddenException("Chỉ người tạo hoặc người quản lý mô hình được xoá góc nhìn.");
        await db.InTransactionAsync(async () =>
        {
            await repo.DeleteViewpointAsync(viewpointId);
            await audit.WriteAsync("DELETE", "bim.Viewpoint", viewpointId, new { vp.Name }, null);
        });
    }

    /// <summary>Same cleaning as a document upload: file name only, no path or control/invalid characters, at most 255 characters.</summary>
    internal static string SafeFileName(string? raw)
    {
        var name = Path.GetFileName(raw ?? "").Trim();
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        name = new string(name.Select(ch => char.IsControl(ch) ? '_' : ch).ToArray());
        if (name.Length == 0) name = "model.ifc";
        return name.Length > 255 ? name[^255..] : name;
    }
}

/// <summary>
/// Links between elements and ERP records. Many-to-many, at MODEL level by IFC GlobalId (never as a key of the ERP tables), versioned
/// (valid-from / last-seen version) with a full change history. A person creates, remaps and removes links; a new model version only carries them over
/// or marks them ORPHANED.
/// </summary>
public sealed class BimMappingService(IBimRepository repo, BimAccess access, BimModelService models, ICurrentUser me, IAuthorizationService authz,
    IDbSession db, IAuditService audit)
{
    public const int MaxElementsPerCall = 5000;

    private async Task<TargetRef> TargetAsync(BimModelRow m, string targetType, long targetId)
    {
        if (!BimValues.Targets.TryGetValue(targetType ?? "", out var t)) throw ValidationException.For("targetType", "Loại đối tượng liên kết không hợp lệ.");
        // linking needs the right to see the record linked to
        if (!await authz.HasPermissionAsync(t.ViewPermission)) throw new ForbiddenException($"Bạn không có quyền xem {t.Label.ToLowerInvariant()}.");
        var target = await repo.TargetAsync(me.TenantId, me.CompanyId, targetType!, targetId) ?? throw new NotFoundException(t.Label, targetId);
        if (target.ProjectId is { } pid && pid != m.ProjectId)
            throw new BusinessRuleException("BIM_TARGET_OTHER_PROJECT", $"{t.Label} {target.Code} thuộc dự án khác – không liên kết được.");
        return target;
    }

    public async Task<PagedResult<TargetOptionDto>> TargetOptionsAsync(long modelId, string targetType, string? search)
    {
        var m = await access.ModelAsync(modelId, Permissions.Bim.MappingManage);
        if (!BimValues.Targets.TryGetValue(targetType ?? "", out var t)) throw ValidationException.For("targetType", "Loại đối tượng liên kết không hợp lệ.");
        if (!await authz.HasPermissionAsync(t.ViewPermission)) throw new ForbiddenException($"Bạn không có quyền xem {t.Label.ToLowerInvariant()}.");
        return await repo.TargetOptionsAsync(me.TenantId, me.CompanyId, m.ProjectId, targetType!, AdminService.Optional(search, "search", 100), 30);
    }

    public async Task<MappingCreateResult> MapAsync(MappingInput input)
    {
        var m = await access.ModelAsync(input.ModelId, Permissions.Bim.MappingManage);
        var v = await access.VersionAsync(m, null);
        var guids = (input.GlobalIds ?? []).Select(g => g?.Trim() ?? "").Distinct(StringComparer.Ordinal).ToList();
        if (guids.Count == 0) throw ValidationException.For("globalIds", "Chưa chọn cấu kiện.");
        if (guids.Count > MaxElementsPerCall) throw ValidationException.For("globalIds", $"Tối đa {MaxElementsPerCall} cấu kiện mỗi lần.");
        if (guids.Any(g => !IfcStepReader.IsValidGlobalId(g))) throw ValidationException.For("globalIds", "Có GlobalId không hợp lệ.");
        var target = await TargetAsync(m, input.TargetType, input.TargetId);
        var existing = await repo.ExistingGlobalIdsAsync(v.Id, guids);
        var missing = guids.Except(existing, StringComparer.Ordinal).ToList();
        if (missing.Count > 0)
            throw new BusinessRuleException("BIM_ELEMENT_NOT_IN_VERSION", $"{missing.Count} cấu kiện không có trong phiên bản hiện hành (ví dụ {missing[0]}).");
        var note = AdminService.Optional(input.Note, "note", 500);
        return await db.InTransactionAsync(async () =>
        {
            var live = (await repo.LiveMappingsAsync(m.Id, input.TargetType, input.TargetId, guids)).Select(x => x.GlobalId).ToHashSet(StringComparer.Ordinal);
            var created = new List<long>();
            foreach (var g in guids.Where(g => !live.Contains(g)))
            {
                var id = await repo.InsertMappingAsync(me.TenantId, me.CompanyId, m.ProjectId, m.Id, g, input.TargetType, input.TargetId, note, v.Id, me.UserId);
                await repo.InsertChangeAsync(me.TenantId, id, v.Id, "CREATED", null, g, note, me.UserId);
                created.Add(id);
            }
            await audit.WriteAsync("MAP", "bim.Model", m.Id, null, new { input.TargetType, input.TargetId, target.Code, created = created.Count, skipped = live.Count });
            var list = new List<MappingDto>();
            foreach (var id in created.Take(200)) list.Add((await repo.MappingAsync(me.TenantId, me.CompanyId, id))!);
            return new MappingCreateResult(created.Count, live.Count, list);
        });
    }

    /// <summary>Moves a link to another element of the current version – the usual answer to an ORPHANED link after the designer replaced an element.</summary>
    public async Task<MappingDto> RemapAsync(long mappingId, RemapInput input)
    {
        var h = await repo.MappingHeadAsync(me.TenantId, me.CompanyId, mappingId) ?? throw new NotFoundException("Liên kết", mappingId);
        var m = await access.ModelAsync(h.ModelId, Permissions.Bim.MappingManage);
        var v = await access.VersionAsync(m, null);
        if (h.Status == BimValues.Removed) throw new BusinessRuleException("BIM_MAPPING_REMOVED", "Liên kết đã gỡ – tạo liên kết mới.");
        var g = input.NewGlobalId?.Trim() ?? "";
        if (!IfcStepReader.IsValidGlobalId(g)) throw ValidationException.For("newGlobalId", "GlobalId không hợp lệ.");
        if (g == h.GlobalId && h.Status == BimValues.Active) throw ValidationException.For("newGlobalId", "Liên kết đã gắn với cấu kiện này.");
        if ((await repo.ExistingGlobalIdsAsync(v.Id, [g])).Count == 0)
            throw new BusinessRuleException("BIM_ELEMENT_NOT_IN_VERSION", "Cấu kiện mới không có trong phiên bản hiện hành.");
        var cur = (await repo.MappingAsync(me.TenantId, me.CompanyId, mappingId))!;
        if ((await repo.LiveMappingsAsync(m.Id, cur.TargetType, cur.TargetId, [g])).Any(x => x.MappingId != mappingId))
            throw new ConflictException("Cấu kiện mới đã có liên kết tới cùng đối tượng.", "DUPLICATE_MAPPING");
        var note = AdminService.Optional(input.Note, "note", 500);
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.RemapAsync(mappingId, g, v.Id, me.UserId)) throw new ConflictException("Liên kết vừa thay đổi.", "CONCURRENCY_CONFLICT");
            await repo.InsertChangeAsync(me.TenantId, mappingId, v.Id, "REMAPPED", h.GlobalId, g, note, me.UserId);
            await audit.WriteAsync("REMAP", "bim.ElementMapping", mappingId, new { h.GlobalId, h.Status }, new { GlobalId = g, note });
        });
        return (await models.MaskAsync([(await repo.MappingAsync(me.TenantId, me.CompanyId, mappingId))!]))[0];
    }

    /// <summary>Removes a link (kept as REMOVED with its history – links are never deleted).</summary>
    public async Task RemoveAsync(long mappingId, RemoveMappingInput input)
    {
        var h = await repo.MappingHeadAsync(me.TenantId, me.CompanyId, mappingId) ?? throw new NotFoundException("Liên kết", mappingId);
        await access.ModelAsync(h.ModelId, Permissions.Bim.MappingManage);
        if (h.Status == BimValues.Removed) return;
        var reason = AdminService.Required(input.Reason, "reason", 500);
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.RemoveMappingAsync(mappingId, me.UserId)) throw new ConflictException("Liên kết vừa thay đổi.", "CONCURRENCY_CONFLICT");
            await repo.InsertChangeAsync(me.TenantId, mappingId, null, "REMOVED", h.GlobalId, null, reason, me.UserId);
            await audit.WriteAsync("UNMAP", "bim.ElementMapping", mappingId, new { h.GlobalId, h.Status }, new { reason });
        });
    }

    public async Task<PagedResult<MappingDto>> ListAsync(long projectId, MappingQuery q)
    {
        await authz.EnsureProjectAccessAsync(projectId, Permissions.Bim.View);
        if (q.Status is not null and not (BimValues.Active or BimValues.Orphaned or BimValues.Removed)) throw ValidationException.For("status", "Trạng thái không hợp lệ.");
        long current = 0;
        if (q.ModelId is { } mid)
        {
            var m = await access.ModelAsync(mid, Permissions.Bim.View);
            if (m.ProjectId != projectId) throw new NotFoundException("Mô hình BIM", mid);
            current = m.CurrentVersionId ?? 0;
        }
        var page = await repo.MappingsAsync(me.TenantId, projectId, q, current);
        return page with { Items = await models.MaskAsync(page.Items) };
    }

    /// <summary>ORPHANED links of a model with what the element was and candidates in the current version (same type, then same name / tag / storey).</summary>
    public async Task<IReadOnlyList<OrphanDto>> OrphansAsync(long modelId)
    {
        var m = await access.ModelAsync(modelId, Permissions.Bim.View);
        if (m.CurrentVersionId is not { } cv) return [];
        var q = new MappingQuery { ModelId = modelId, Status = BimValues.Orphaned, PageSize = 200 };
        var page = await repo.MappingsAsync(me.TenantId, m.ProjectId, q, cv);
        var list = new List<OrphanDto>();
        foreach (var x in await models.MaskAsync(page.Items))
        {
            var h = await repo.MappingHeadAsync(me.TenantId, me.CompanyId, x.Id);
            var old = h is null ? null : await repo.ElementAsync(modelId, h.Value.LastSeenVersionId, x.GlobalId);
            IReadOnlyList<ElementDto> suggestions = old is null ? [] : await repo.SuggestionsAsync(modelId, cv, old, 5);
            list.Add(new OrphanDto(x, old, suggestions));
        }
        return list;
    }

    public async Task<IReadOnlyList<MappingChangeDto>> HistoryAsync(long mappingId)
    {
        var h = await repo.MappingHeadAsync(me.TenantId, me.CompanyId, mappingId) ?? throw new NotFoundException("Liên kết", mappingId);
        await access.ModelAsync(h.ModelId, Permissions.Bim.View);
        return await repo.HistoryAsync(mappingId);
    }
}

/// <summary>
/// The background processing of one IFC version (runs under the system actor of the version's tenant/company, never inside an HTTP request): stream-parse,
/// bulk-write elements/properties, then in one transaction mark READY, make it current when newest, carry mappings over (ORPHANED when the GlobalId is
/// gone), publish <c>Bim.VersionProcessed</c> and notify the uploader. A broken file fails at once with the reason; other errors retry.
/// </summary>
public sealed class BimProcessingService(IBimRepository repo, IBimBulkWriter bulk, IFileStorage storage, BimOptions options, ICurrentUser me, IDbSession db,
    IAuditService audit, IBusinessEvents events, INotificationService notifications)
{
    public sealed record Outcome(string Status, int Elements, CarryOverResult? Mappings, string? Error);

    public async Task<Outcome> ProcessAsync(JobClaim claim, CancellationToken ct)
    {
        var job = await repo.JobContextAsync(me.TenantId, claim.JobId) ?? throw new NotFoundException("Job xử lý BIM", claim.JobId);
        await repo.MarkProcessingAsync(job.VersionId);
        IfcReadResult result;
        try
        {
            await repo.SetStageAsync(job.JobId, "PARSING");
            await using (var stream = await storage.OpenReadAsync(job.StorageKey, ct))
                result = IfcStepReader.Read(stream, new IfcReadOptions { MaxPropertyRows = options.MaxPropertyRows, MaxMalformedRecords = options.MaxMalformedRecords }, ct);
        }
        catch (IfcFormatException ex)
        {
            await FailAsync(job, $"Tệp IFC lỗi: {ex.Message}", final: true);
            return new Outcome(BimValues.Failed, 0, null, ex.Message);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or System.Text.DecoderFallbackException)
        {
            var final = claim.Attempts >= options.MaxAttempts;
            await FailAsync(job, $"Không đọc được tệp: {ex.Message}", final);
            return new Outcome(final ? BimValues.Failed : BimValues.Queued, 0, null, ex.Message);
        }

        // A readable file without a single element (e.g. only project / storeys exported) must never replace the current version: every ERP mapping
        // would turn ORPHANED. The version fails with the reason; the current version and its mappings stay as they are.
        if (result.Elements.Count == 0)
        {
            const string noElements = "Tệp IFC không có cấu kiện nào (mã BIM_NO_ELEMENTS) – phiên bản này không được dùng làm phiên bản hiện hành; "
                + "phiên bản hiện hành và các liên kết ERP giữ nguyên. Kiểm tra lại tùy chọn xuất IFC của phần mềm BIM rồi tải lên phiên bản mới.";
            await FailAsync(job, noElements, final: true);
            return new Outcome(BimValues.Failed, 0, null, noElements);
        }

        long propertyRows;
        try
        {
            await repo.SetStageAsync(job.JobId, "WRITING");
            await bulk.PurgeVersionAsync(job.VersionId, ct); // idempotent re-run after a crash
            var storeyIds = await repo.InsertStoreysAsync(me.TenantId, job.VersionId, result.Storeys);
            await bulk.WriteElementsAsync(me.TenantId, job.VersionId, result.Elements, storeyIds, ct);
            propertyRows = await bulk.WritePropertiesAsync(me.TenantId, job.VersionId, result.Properties(), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await bulk.PurgeVersionAsync(job.VersionId, CancellationToken.None);
            var final = claim.Attempts >= options.MaxAttempts;
            await FailAsync(job, $"Lỗi ghi dữ liệu mô hình: {ex.Message}", final);
            return new Outcome(final ? BimValues.Failed : BimValues.Queued, 0, null, ex.Message);
        }

        var warnings = result.Warnings.Count == 0 ? null : JsonSerializer.Serialize(result.Warnings.Take(60));
        var becomesCurrent = job.CurrentVersionNo is null || job.VersionNo > job.CurrentVersionNo;
        CarryOverResult? carried = null;
        await db.InTransactionAsync(async () =>
        {
            await repo.MarkReadyAsync(job.JobId, job.VersionId, result, propertyRows, warnings);
            if (becomesCurrent)
            {
                await repo.SetCurrentVersionAsync(job.ModelId, job.VersionId);
                carried = await repo.CarryOverMappingsAsync(me.TenantId, job.ModelId, job.VersionId);
            }
            await audit.WriteAsync("PROCESS", "bim.ModelVersion", job.VersionId, null, new
            {
                result.Schema, Elements = result.Elements.Count, Storeys = result.Storeys.Count, propertyRows, result.EntityCount, becomesCurrent, carried,
            });
            await events.PublishAsync(BusinessEventTypes.BimVersionProcessed, "bim.ModelVersion", job.VersionId, new
            {
                modelId = job.ModelId, job.ModelCode, versionId = job.VersionId, job.VersionNo, elements = result.Elements.Count, current = becomesCurrent,
                orphaned = carried?.Orphaned ?? 0, restored = carried?.Restored ?? 0, warnings = result.Warnings.Count,
            }, job.ProjectId, $"Bim.VersionProcessed:{job.VersionId}");
            var body = $"{result.Elements.Count:N0} cấu kiện, {result.Storeys.Count} tầng." + (carried is { Orphaned: > 0 }
                ? $" {carried.Orphaned} liên kết ERP bị mất do cấu kiện không còn trong mô hình – cần gán lại." : "")
                + (result.Warnings.Count > 0 ? $" {result.Warnings.Count} cảnh báo." : "");
            await notifications.NotifyAsync(me.TenantId, [job.CreatedBy], "BIM", $"Đã xử lý xong mô hình {job.ModelCode} – phiên bản {job.VersionNo}", body,
                "bim.Model", job.ModelId);
        });
        return new Outcome(BimValues.Ready, result.Elements.Count, carried, null);
    }

    private async Task FailAsync(JobContext job, string error, bool final)
    {
        var msg = error.Length > 1900 ? error[..1900] + "…" : error;
        await db.InTransactionAsync(async () =>
        {
            await repo.MarkFailedAsync(job.JobId, job.VersionId, msg, final);
            if (!final) return;
            await audit.WriteAsync("PROCESS_FAILED", "bim.ModelVersion", job.VersionId, null, new { error = msg });
            await notifications.NotifyAsync(me.TenantId, [job.CreatedBy], "BIM", $"Không xử lý được mô hình {job.ModelCode} – phiên bản {job.VersionNo}", msg,
                "bim.Model", job.ModelId);
        });
    }
}
