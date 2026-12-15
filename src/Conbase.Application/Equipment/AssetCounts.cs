using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.Rfqs;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Equipment;

public sealed class AssetCountQuery : ListQuery
{
    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }
}

public sealed record AssetCountListItem(long Id, string CountNo, DateOnly CountDate, long? WarehouseId, string? WarehouseName, long? ProjectId,
    string? ProjectCode, string Status, int Lines, int Checked, int Missing, int Elsewhere, int ConditionChanged, int Unresolved);
public sealed record AssetCountLineDto(long Id, long EquipmentId, string EquipmentCode, string EquipmentName, string EquipmentType, string? Model,
    string? SerialNo, string? PlateNo, string OwnershipType, decimal OriginalCost, long? ExpectedWarehouseId, string? ExpectedWarehouseName,
    long? ExpectedProjectId, string? ExpectedProjectCode, string ExpectedCondition, string? Result, string? ActualCondition, string? Note,
    DateTime? CheckedAt, string? CheckedByName, string? ResolvedAction, string? ResolutionNote, DateTime? ResolvedAt, string? ResolvedByName,
    string EquipmentStatus)
{
    /// <summary>Found but in another condition than the register shows.</summary>
    public bool ConditionChanged => Result is "FOUND" or "ELSEWHERE" && ActualCondition is not null && ActualCondition != ExpectedCondition;
    /// <summary>A difference to follow up (V051): missing, found elsewhere or in another condition.</summary>
    public bool HasDifference => Result is "MISSING" or "ELSEWHERE" || ConditionChanged;
}
public sealed record AssetCountDetail(long Id, string CountNo, DateOnly CountDate, long? WarehouseId, string? WarehouseName, long? ProjectId,
    string? ProjectCode, string? ProjectName, string? Members, string? Note, string? Conclusion, string Status, DateTime? CompletedAt,
    string? CompletedByName, string? CancelReason, DateTime CreatedAt, string? CreatedByName, string RowVersion, string CompanyName,
    IReadOnlyList<AssetCountLineDto> Lines)
{
    public int Checked => Lines.Count(l => l.Result is not null);
    public int Found => Lines.Count(l => l.Result == "FOUND");
    public int Missing => Lines.Count(l => l.Result == "MISSING");
    public int Elsewhere => Lines.Count(l => l.Result == "ELSEWHERE");
    public int ConditionChanged => Lines.Count(l => l.ConditionChanged);
    public decimal MissingCost => Lines.Where(l => l.Result == "MISSING").Sum(l => l.OriginalCost);
    /// <summary>Differences not yet handled (V051).</summary>
    public int Unresolved => Lines.Count(l => l.HasDifference && l.ResolvedAction is null);
}
public sealed record AssetCountInput(DateOnly? CountDate, long? WarehouseId, long? ProjectId, string? Members, string? Note);
public sealed record AssetCountLineInput(string? Result, string? ActualCondition, string? Note);
public sealed record CompleteCountInput(string? Conclusion, string? RowVersion);
/// <summary>
/// How a count difference is handled (V051): TRANSFER – move the asset found elsewhere into <c>WarehouseId</c> (and set the condition seen);
/// CONDITION – set the condition seen; DISPOSE – dispose of a missing owned asset as lost (<c>Note</c> = reason); NO_ACTION – keep the register as it
/// is (<c>Note</c> required).
/// </summary>
public sealed record ResolveCountLineInput(string? Action, long? WarehouseId, string? Note);
public sealed record AssetCountLineRow(long Id, long EquipmentId, string ExpectedCondition, string? Result, string? ActualCondition, string? ResolvedAction,
    string OwnershipType)
{
    public bool ConditionChanged => Result is "FOUND" or "ELSEWHERE" && ActualCondition is not null && ActualCondition != ExpectedCondition;
}

public sealed record AssetCountRow(long Id, string Status, long? WarehouseId, long? ProjectId, DateOnly CountDate, string CountNo);

public interface IAssetCountRepository
{
    Task<PagedResult<AssetCountListItem>> ListAsync(long tenantId, long companyId, AssetCountQuery q);
    Task<AssetCountDetail?> GetAsync(long tenantId, long companyId, long id);
    Task<AssetCountRow?> RowAsync(long tenantId, long companyId, long id, bool forUpdate = false);
    Task<long> InsertAsync(long tenantId, long companyId, string no, DateOnly date, long? warehouseId, long? projectId, string? members, string? note, long userId);
    /// <summary>Freezes the expected list: every active asset of the company in the scope (warehouse / project / all). Returns the number of lines.</summary>
    Task<int> SnapshotAsync(long countId, long companyId, long? warehouseId, long? projectId);
    Task<bool> UpdateLineAsync(long countId, long lineId, string? result, string? condition, string? note, long userId);
    Task<int> UncheckedAsync(long countId);
    Task<bool> CompleteAsync(long id, string? conclusion, byte[] rowVersion, long userId);
    Task<bool> CancelAsync(long id, string reason, long userId);
    Task<AssetCountLineRow?> LineAsync(long countId, long lineId);
    Task<bool> ResolveLineAsync(long countId, long lineId, string action, string? note, long userId);
}

/// <summary>
/// Asset count (biên bản kiểm kê TSCĐ, mẫu 05-TSCĐ, V047). Creating a count freezes the expected list of active assets in its scope; each line is
/// marked found / missing / found elsewhere with the condition seen. Completing it records the result only – no asset is changed automatically:
/// differences are handled after review, line by line (V051): the chosen equipment action (transfer, condition, disposal as lost) runs with its own
/// checks and the line records how it was handled.
/// </summary>
public sealed class AssetCountService(IAssetCountRepository repo, IEquipmentRepository equipment, ICurrentUser me, IAuthorizationService authz, IDbSession db,
    IAuditService audit, INumberingService numbering, IClock clock, EquipmentService assets)
{
    public static readonly string[] Actions = ["TRANSFER", "CONDITION", "DISPOSE", "NO_ACTION"];

    public static readonly string[] Results = ["FOUND", "MISSING", "ELSEWHERE"];
    public static readonly string[] Conditions = ["AVAILABLE", "IN_USE", "MAINTENANCE", "BROKEN"];

    public async Task<PagedResult<AssetCountListItem>> ListAsync(AssetCountQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Equipment.View);
        if (q.From is { } f && q.To is { } t && f > t) throw ValidationException.For("to", "Đến ngày phải sau từ ngày.");
        return await repo.ListAsync(me.TenantId, me.CompanyId, q);
    }

    public async Task<AssetCountDetail> GetAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Equipment.View);
        return await repo.GetAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Biên bản kiểm kê tài sản", id);
    }

    public async Task<AssetCountDetail> CreateAsync(AssetCountInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Equipment.Manage);
        if (input.WarehouseId is not null && input.ProjectId is not null) throw ValidationException.For("projectId", "Chọn kho hoặc dự án, không chọn cả hai.");
        var date = input.CountDate ?? clock.Today;
        if (date > clock.Today) throw ValidationException.For("countDate", "Ngày kiểm kê không được ở tương lai.");
        if (input.WarehouseId is { } w)
        {
            var wh = await equipment.WarehouseAsync(me.TenantId, me.CompanyId, w) ?? throw ValidationException.For("warehouseId", "Kho không tồn tại.");
            if (wh.ProjectId is { } wp) await authz.EnsureProjectAccessAsync(wp, Permissions.Equipment.Manage);
        }
        if (input.ProjectId is { } p)
        {
            _ = await equipment.ProjectStatusAsync(me.TenantId, me.CompanyId, p) ?? throw ValidationException.For("projectId", "Dự án không tồn tại.");
            await authz.EnsureProjectAccessAsync(p, Permissions.Equipment.Manage);
        }
        var members = AdminService.Optional(input.Members, "members", 1000);
        var note = AdminService.Optional(input.Note, "note", 2000);
        var id = await db.InTransactionAsync(async () =>
        {
            var no = await numbering.NextAsync("ASSET_COUNT", "KKTS");
            var cid = await repo.InsertAsync(me.TenantId, me.CompanyId, no, date, input.WarehouseId, input.ProjectId, members, note, me.UserId);
            var lines = await repo.SnapshotAsync(cid, me.CompanyId, input.WarehouseId, input.ProjectId);
            if (lines == 0) throw new BusinessRuleException("NO_ASSETS", "Không có tài sản đang sử dụng trong phạm vi kiểm kê.");
            await audit.WriteAsync("CREATE", "eqp.AssetCount", cid, null, new { no, date, input.WarehouseId, input.ProjectId, lines });
            return cid;
        });
        return (await repo.GetAsync(me.TenantId, me.CompanyId, id))!;
    }

    public async Task<AssetCountDetail> UpdateLineAsync(long id, long lineId, AssetCountLineInput input)
    {
        await DraftAsync(id);
        if (input.Result is not null && !Results.Contains(input.Result)) throw ValidationException.For("result", "Kết quả không hợp lệ.");
        if (input.ActualCondition is not null && !Conditions.Contains(input.ActualCondition)) throw ValidationException.For("actualCondition", "Tình trạng không hợp lệ.");
        if (input.Result == "MISSING" && input.ActualCondition is not null) throw ValidationException.For("actualCondition", "Tài sản không tìm thấy thì không ghi tình trạng.");
        if (input.Result is null && input.ActualCondition is not null) throw ValidationException.For("result", "Chọn kết quả kiểm kê.");
        var note = AdminService.Optional(input.Note, "note", 500);
        if (input.Result == "ELSEWHERE" && note is null) throw ValidationException.For("note", "Ghi rõ nơi tìm thấy tài sản.");
        await db.InTransactionAsync(async () =>
        {
            var row = (await repo.RowAsync(me.TenantId, me.CompanyId, id, forUpdate: true))!;
            if (row.Status != "DRAFT") throw new BusinessRuleException("INVALID_STATUS", "Biên bản kiểm kê đã kết thúc.");
            if (!await repo.UpdateLineAsync(id, lineId, input.Result, input.Result == "MISSING" ? null : input.ActualCondition, note, me.UserId))
                throw new NotFoundException("Dòng kiểm kê", lineId);
            await audit.WriteAsync("COUNT_LINE", "eqp.AssetCount", id, null, new { lineId, input.Result, input.ActualCondition, note });
        });
        return (await repo.GetAsync(me.TenantId, me.CompanyId, id))!;
    }

    public async Task<AssetCountDetail> CompleteAsync(long id, CompleteCountInput input)
    {
        await DraftAsync(id);
        var conclusion = AdminService.Optional(input.Conclusion, "conclusion", 2000);
        var rv = Partners.PartnerService.ParseRowVersion(input.RowVersion);
        await db.InTransactionAsync(async () =>
        {
            var row = (await repo.RowAsync(me.TenantId, me.CompanyId, id, forUpdate: true))!;
            if (row.Status != "DRAFT") throw new BusinessRuleException("INVALID_STATUS", "Biên bản kiểm kê đã kết thúc.");
            var open = await repo.UncheckedAsync(id);
            if (open > 0) throw new BusinessRuleException("COUNT_INCOMPLETE", $"Còn {open} tài sản chưa ghi kết quả kiểm kê.");
            if (!await repo.CompleteAsync(id, conclusion, rv, me.UserId))
                throw new ConflictException("Biên bản đã được người khác cập nhật. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("COMPLETE", "eqp.AssetCount", id, new { row.Status }, new { Status = "COMPLETED", conclusion });
        });
        return (await repo.GetAsync(me.TenantId, me.CompanyId, id))!;
    }

    public async Task<AssetCountDetail> CancelAsync(long id, ReasonInput input)
    {
        await DraftAsync(id);
        var reason = AdminService.Required(input.Reason, "reason", 1000);
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.CancelAsync(id, reason, me.UserId)) throw new BusinessRuleException("INVALID_STATUS", "Biên bản kiểm kê đã kết thúc.");
            await audit.WriteAsync("CANCEL", "eqp.AssetCount", id, null, new { reason });
        });
        return (await repo.GetAsync(me.TenantId, me.CompanyId, id))!;
    }

    public async Task<AssetCountDetail> ResolveLineAsync(long id, long lineId, ResolveCountLineInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Equipment.Manage);
        var row = await repo.RowAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Biên bản kiểm kê tài sản", id);
        if (row.ProjectId is { } p) await authz.EnsureProjectAccessAsync(p, Permissions.Equipment.Manage);
        if (row.Status != "COMPLETED") throw new BusinessRuleException("INVALID_STATUS", "Chỉ xử lý chênh lệch khi biên bản kiểm kê đã hoàn thành.");
        var action = (input.Action ?? "").Trim().ToUpperInvariant();
        if (!Actions.Contains(action)) throw ValidationException.For("action", "Chọn cách xử lý.");
        var note = AdminService.Optional(input.Note, "note", 500);
        var line = await repo.LineAsync(id, lineId) ?? throw new NotFoundException("Dòng kiểm kê", lineId);
        if (line.ResolvedAction is not null) throw new BusinessRuleException("ALREADY_RESOLVED", "Chênh lệch của tài sản này đã được xử lý.");
        var difference = line.Result is "MISSING" or "ELSEWHERE" || line.ConditionChanged;
        if (!difference) throw new BusinessRuleException("NO_DIFFERENCE", "Tài sản khớp sổ – không có chênh lệch cần xử lý.");
        var manualCondition = line.ActualCondition is not null && EquipmentValues.ManualConditions.Contains(line.ActualCondition);
        switch (action)
        {
            case "TRANSFER":
                if (line.Result != "ELSEWHERE") throw ValidationException.For("action", "Chỉ chuyển kho tài sản tìm thấy ở nơi khác.");
                if (input.WarehouseId is null) throw ValidationException.For("warehouseId", "Chọn kho đang giữ tài sản.");
                break;
            case "CONDITION":
                if (!line.ConditionChanged) throw ValidationException.For("action", "Tình trạng thực tế khớp sổ.");
                if (!manualCondition) throw ValidationException.For("action", "Tình trạng 'đang sử dụng' theo điều động – điều động / thu hồi tài sản thay vì đổi tình trạng.");
                break;
            case "DISPOSE":
                if (line.Result != "MISSING") throw ValidationException.For("action", "Chỉ thanh lý (mất) tài sản không tìm thấy.");
                if (line.OwnershipType != "OWNED") throw ValidationException.For("action", "Thiết bị thuê bị mất: xử lý với bên cho thuê, chọn 'Không điều chỉnh' và ghi chú.");
                if (note is null) throw ValidationException.For("note", "Ghi lý do thanh lý (mất).");
                break;
            default:
                if (note is null) throw ValidationException.For("note", "Ghi lý do không điều chỉnh sổ.");
                break;
        }
        await db.InTransactionAsync(async () =>
        {
            var why = note ?? $"Theo biên bản kiểm kê {row.CountNo}";
            switch (action)
            {
                case "TRANSFER":
                    await assets.TransferAsync(line.EquipmentId, new TransferInput(input.WarehouseId!.Value, null, $"Theo kiểm kê {row.CountNo}: {why}"));
                    if (line.ConditionChanged && manualCondition) await assets.SetConditionAsync(line.EquipmentId, new ConditionInput(line.ActualCondition!));
                    break;
                case "CONDITION":
                    await assets.SetConditionAsync(line.EquipmentId, new ConditionInput(line.ActualCondition!));
                    break;
                case "DISPOSE":
                    await assets.DisposeAsync(line.EquipmentId, new DisposeInput($"Mất khi kiểm kê {row.CountNo}: {note}", Method: "LOSS"));
                    break;
            }
            if (!await repo.ResolveLineAsync(id, lineId, action, note, me.UserId))
                throw new ConflictException("Dòng kiểm kê vừa được xử lý. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("RESOLVE_LINE", "eqp.AssetCount", id, null, new { lineId, line.EquipmentId, action, input.WarehouseId, note });
        });
        return (await repo.GetAsync(me.TenantId, me.CompanyId, id))!;
    }

    private async Task<AssetCountRow> DraftAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Equipment.Manage);
        var row = await repo.RowAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Biên bản kiểm kê tài sản", id);
        if (row.ProjectId is { } p) await authz.EnsureProjectAccessAsync(p, Permissions.Equipment.Manage);
        if (row.Status != "DRAFT") throw new BusinessRuleException("INVALID_STATUS", "Biên bản kiểm kê đã kết thúc.");
        return row;
    }
}
