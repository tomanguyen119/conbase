using System.Text.Json;
using System.Text.RegularExpressions;
using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.AiOs;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Carbon;

/// <summary>
/// S7 Sustainability &amp; Carbon Intelligence. Emission = activity data × emission factor, where every factor is entered by the company with its source,
/// year, unit, method and boundary (none are pre-installed). A record without an applicable factor or with a unit that cannot be converted exactly stays
/// "not calculated" with the reason – it is never counted as zero. Material and equipment-fuel activity is taken from posted ERP documents (stock issues /
/// returns, equipment usage logs); electricity, water, transport, waste, subcontract and rented equipment are entered with their supporting document.
/// Factors and records start UNVERIFIED; only a user with the verification permission (not the author) can mark them verified, against a document.
/// AI agents call the same methods under their own identity, so they never see more than the role they were given and cannot write.
/// </summary>
public sealed partial class CarbonService(ICarbonRepository repo, ICurrentUser me, IAuthorizationService authz, IDbSession db, IAuditService audit,
    IBusinessEvents events, INumberingService numbering, IClock clock, SystemActor system)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [GeneratedRegex("^[A-Z0-9][A-Z0-9_.-]{0,49}$")]
    private static partial Regex CodePattern();

    // ------------------------------------------------------------------ scope helpers
    private async Task<HashSet<long>> VisibleProjectsAsync()
    {
        await authz.EnsurePermissionAsync(Permissions.Sustainability.View);
        return await repo.ProjectIdsInScopeAsync(me.TenantId, me.CompanyId, await authz.GetProjectScopeAsync(Permissions.Sustainability.View), me.UserId);
    }

    private async Task<ActivityDto> ActivityOrThrowAsync(long id, string permission)
    {
        var a = await repo.ActivityAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Bản ghi hoạt động", id);
        await authz.EnsureProjectAccessAsync(a.ProjectId, permission);
        return a;
    }

    // ------------------------------------------------------------------ catalogue
    public async Task<CatalogDto> CatalogAsync()
    {
        await authz.EnsurePermissionAsync(Permissions.Sustainability.View);
        static IReadOnlyList<Option> O(IReadOnlyDictionary<string, string> d) => d.Select(x => new Option(x.Key, x.Value)).ToList();
        return new CatalogDto(O(CarbonValues.ActivityTypes), CarbonValues.ManualTypes, O(CarbonValues.FuelTypes), O(CarbonValues.EquipmentFuelTypes),
            O(CarbonValues.Boundaries), O(CarbonValues.DataQualities), O(CarbonValues.Units), O(CarbonValues.ScopeCategories),
            await repo.SubTypesAsync(me.TenantId, me.CompanyId), await repo.MaterialCategoriesAsync(me.TenantId), CarbonValues.Disclaimer);
    }

    // ------------------------------------------------------------------ emission factors
    public async Task<IReadOnlyList<FactorDto>> FactorsAsync(string? activityType, string? status, string? search)
    {
        await authz.EnsurePermissionAsync(Permissions.Sustainability.View);
        return await repo.FactorsAsync(me.TenantId, me.CompanyId, Upper(activityType), Upper(status), AdminService.Optional(search, "search", 100));
    }

    public async Task<FactorDto> FactorAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Sustainability.View);
        return await repo.FactorAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Hệ số phát thải", id);
    }

    public async Task<FactorDto> CreateFactorAsync(FactorInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Sustainability.FactorManage);
        var i = await ValidateFactorAsync(input);
        var keys = await repo.FactorKeysAsync(me.TenantId, me.CompanyId);
        var key = CarbonEngine.KeyOf(i.ActivityType!, i.MaterialId, i.MaterialCategoryId, i.FuelType, i.SubType);
        FactorKey? superseded = null;
        if (i.SupersedesId is { } sid)
        {
            superseded = keys.FirstOrDefault(k => k.Id == sid) ?? throw ValidationException.For("supersedesId", "Hệ số được thay thế không tồn tại.");
            if (superseded.Status != "ACTIVE") throw ValidationException.For("supersedesId", "Hệ số được thay thế đã ngừng dùng.");
            if (CarbonEngine.KeyOf(superseded.ActivityType, superseded.MaterialId, superseded.MaterialCategoryId, superseded.FuelType, superseded.SubType) != key)
                throw ValidationException.For("supersedesId", "Hệ số thay thế phải cùng loại hoạt động và cùng đối tượng (vật tư / nhiên liệu / loại chi tiết).");
            if (i.ValidFrom!.Value <= superseded.ValidFrom)
                throw ValidationException.For("validFrom", $"Hệ số mới phải có hiệu lực sau ngày bắt đầu của hệ số cũ ({superseded.ValidFrom:dd/MM/yyyy}).");
        }
        var newTo = i.ValidTo ?? DateOnly.MaxValue;
        var overlap = keys.FirstOrDefault(k => k.Status == "ACTIVE" && k.Id != superseded?.Id
            && CarbonEngine.KeyOf(k.ActivityType, k.MaterialId, k.MaterialCategoryId, k.FuelType, k.SubType) == key
            && k.ValidFrom <= newTo && (k.ValidTo ?? DateOnly.MaxValue) >= i.ValidFrom!.Value);
        if (overlap is not null)
            throw new ConflictException($"Đã có hệ số {overlap.FactorCode} đang hiệu lực cho cùng đối tượng trong khoảng thời gian này. Hãy chọn \"thay thế\" hệ số cũ "
                + "hoặc ngừng dùng nó trước, để mỗi bản ghi chỉ có một hệ số áp dụng.", "ESG_FACTOR_OVERLAP");

        var id = await db.InTransactionAsync(async () =>
        {
            await repo.AcquireSyncLockAsync(me.TenantId, me.CompanyId); // V100: cùng thứ tự khóa với đồng bộ / tính lại carbon
            if (await repo.FactorCodeExistsAsync(me.TenantId, me.CompanyId, i.FactorCode!))
                throw new ConflictException($"Mã hệ số {i.FactorCode} đã tồn tại.", "ESG_FACTOR_CODE_EXISTS");
            var newId = await repo.InsertFactorAsync(me.TenantId, me.CompanyId, i, me.UserId);
            if (superseded is not null)
            {
                await repo.RetireFactorAsync(superseded.Id, $"Được thay thế bởi hệ số {i.FactorCode}", i.ValidFrom!.Value.AddDays(-1), me.UserId);
                await audit.WriteAsync("ESG_FACTOR_RETIRE", "esg.EmissionFactor", superseded.Id, new { superseded.Status, superseded.ValidTo },
                    new { Status = "RETIRED", ValidTo = i.ValidFrom!.Value.AddDays(-1), SupersededBy = newId });
            }
            await audit.WriteAsync("ESG_FACTOR_CREATE", "esg.EmissionFactor", newId, null, i);
            await RecalculateCoreAsync(null, i.ActivityType, [], me.UserId);
            return newId;
        });
        return (await repo.FactorAsync(me.TenantId, me.CompanyId, id))!;
    }

    private async Task<FactorInput> ValidateFactorAsync(FactorInput input)
    {
        var code = AdminService.Required(input.FactorCode, "factorCode", 50).ToUpperInvariant();
        if (!CodePattern().IsMatch(code)) throw ValidationException.For("factorCode", "Mã hệ số chỉ gồm chữ in hoa, số, dấu gạch dưới, chấm, gạch ngang.");
        var name = AdminService.Required(input.Name, "name", 255);
        var type = Upper(input.ActivityType);
        if (type is null || !CarbonValues.ActivityTypes.ContainsKey(type)) throw ValidationException.For("activityType", "Loại hoạt động không hợp lệ.");
        long? materialId = null, categoryId = null;
        string? fuel = null, sub = null;
        var unit = Upper(input.Unit) ?? throw ValidationException.For("unit", "Cần đơn vị của dữ liệu hoạt động mà hệ số áp dụng (kg CO2e trên đơn vị này).");
        switch (type)
        {
            case CarbonValues.Material:
                if ((input.MaterialId is null) == (input.MaterialCategoryId is null))
                    throw ValidationException.For("materialId", "Hệ số vật liệu gắn với đúng một vật tư hoặc một nhóm vật tư.");
                if (input.MaterialId is { } mid && await repo.MaterialAsync(me.TenantId, mid) is null) throw ValidationException.For("materialId", "Vật tư không tồn tại.");
                if (input.MaterialCategoryId is { } cid && !await repo.MaterialCategoryExistsAsync(me.TenantId, cid))
                    throw ValidationException.For("materialCategoryId", "Nhóm vật tư không tồn tại.");
                (materialId, categoryId) = (input.MaterialId, input.MaterialCategoryId);
                if (!await repo.UomExistsAsync(me.TenantId, unit) && !CarbonValues.Units.ContainsKey(unit))
                    throw ValidationException.For("unit", "Đơn vị không có trong danh mục đơn vị tính.");
                break;
            case CarbonValues.Fuel:
                fuel = Upper(input.FuelType);
                if (fuel is null || !CarbonValues.FuelTypes.ContainsKey(fuel)) throw ValidationException.For("fuelType", "Loại nhiên liệu không hợp lệ.");
                if (!CarbonValues.Units.ContainsKey(unit)) throw ValidationException.For("unit", "Đơn vị không hợp lệ.");
                break;
            default:
                sub = Upper(AdminService.Optional(input.SubType, "subType", 50));
                if (sub is null || !CodePattern().IsMatch(sub))
                    throw ValidationException.For("subType", "Cần loại chi tiết (ví dụ LUOI_DIEN_MIEN_BAC, XE_TAI_10T, BE_TONG_THAI) – chữ in hoa, số, gạch dưới.");
                if (!CarbonValues.Units.ContainsKey(unit)) throw ValidationException.For("unit", "Đơn vị không hợp lệ.");
                break;
        }
        if (input.Value is not { } value) throw ValidationException.For("value", "Cần giá trị hệ số (kg CO2e trên một đơn vị).");
        if (value < 0 || value > 1_000_000_000m) throw ValidationException.For("value", "Giá trị hệ số phải từ 0 trở lên.");
        var gas = Upper(input.GasBasis) ?? "CO2E";
        if (gas is not ("CO2E" or "CO2")) throw ValidationException.For("gasBasis", "Cơ sở khí chỉ là CO2E hoặc CO2.");
        var source = AdminService.Required(input.Source, "source", 500);
        if (input.SourceYear is not { } year || year < 1990 || year > clock.Today.Year + 1)
            throw ValidationException.For("sourceYear", "Năm áp dụng của nguồn hệ số không hợp lệ.");
        var version = AdminService.Required(input.VersionLabel, "versionLabel", 50);
        var method = AdminService.Required(input.Method, "method", 1000);
        var boundary = Upper(input.Boundary);
        if (boundary is null || !CarbonValues.Boundaries.ContainsKey(boundary)) throw ValidationException.For("boundary", "Phạm vi tính của hệ số không hợp lệ.");
        if (input.ValidFrom is not { } from) throw ValidationException.For("validFrom", "Cần ngày bắt đầu hiệu lực.");
        if (input.ValidTo is { } to && to < from) throw ValidationException.For("validTo", "Ngày hết hiệu lực phải sau ngày bắt đầu.");
        return new FactorInput(code, name, type, materialId, categoryId, fuel, sub, unit, value, gas, source, year, version, method, boundary,
            AdminService.Optional(input.Region, "region", 100), from, input.ValidTo, input.SupersedesId, AdminService.Optional(input.Note, "note", 1000));
    }

    public async Task<FactorDto> RetireFactorAsync(long id, ReasonInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Sustainability.FactorManage);
        var f = await repo.FactorAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Hệ số phát thải", id);
        if (f.Status != "ACTIVE") throw new BusinessRuleException("ESG_FACTOR_RETIRED", "Hệ số đã ngừng dùng.");
        var reason = AdminService.Required(input.Reason, "reason", 500);
        await db.InTransactionAsync(async () =>
        {
            await repo.AcquireSyncLockAsync(me.TenantId, me.CompanyId); // V100: cùng thứ tự khóa với đồng bộ / tính lại carbon
            await repo.RetireFactorAsync(id, reason, null, me.UserId);
            await audit.WriteAsync("ESG_FACTOR_RETIRE", "esg.EmissionFactor", id, new { f.Status }, new { Status = "RETIRED", reason });
            // records that used it now report "missing factor" (or pick up another factor) – never silently keep the old value
            await RecalculateCoreAsync(null, f.ActivityType, [], me.UserId);
            return 0;
        });
        return (await repo.FactorAsync(me.TenantId, me.CompanyId, id))!;
    }

    public async Task<FactorDto> VerifyFactorAsync(long id, VerifyInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Sustainability.DataVerify);
        var f = await repo.FactorAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Hệ số phát thải", id);
        if (f.VerificationStatus == CarbonValues.Verified) throw new BusinessRuleException("ESG_ALREADY_VERIFIED", "Hệ số đã được xác minh.");
        if (f.Status != "ACTIVE") throw new BusinessRuleException("ESG_FACTOR_RETIRED", "Hệ số đã ngừng dùng.");
        if (f.CreatedBy == me.UserId) throw new BusinessRuleException("ESG_SELF_VERIFY", "Người nhập hệ số không được tự xác minh hệ số của mình.");
        if (input.DocumentId is not { } docId) throw ValidationException.For("documentId", "Cần tài liệu nguồn của hệ số (văn bản công bố, báo cáo kiểm định) để xác minh.");
        if (!await repo.DocumentVisibleAsync(me.TenantId, me.CompanyId, docId, null)) throw ValidationException.For("documentId", "Tài liệu không tồn tại.");
        var note = AdminService.Optional(input.Note, "note", 1000);
        await db.InTransactionAsync(async () =>
        {
            await repo.AcquireSyncLockAsync(me.TenantId, me.CompanyId); // V100: cùng thứ tự khóa với đồng bộ / tính lại carbon
            await repo.VerifyFactorAsync(id, docId, note, me.UserId);
            await audit.WriteAsync("ESG_FACTOR_VERIFY", "esg.EmissionFactor", id, new { f.VerificationStatus },
                new { VerificationStatus = CarbonValues.Verified, documentId = docId, note });
            return 0;
        });
        return (await repo.FactorAsync(me.TenantId, me.CompanyId, id))!;
    }

    // ------------------------------------------------------------------ activities
    public async Task<PagedResult<ActivityDto>> ActivitiesAsync(long projectId, ActivityQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Sustainability.View);
        await authz.EnsureProjectAccessAsync(projectId, Permissions.Sustainability.View);
        var page = Math.Max(1, q.Page);
        var size = Math.Clamp(q.PageSize, 1, 200);
        var (items, total) = await repo.ActivitiesAsync(me.TenantId, me.CompanyId, projectId,
            q with { ActivityType = Upper(q.ActivityType), CalcStatus = Upper(q.CalcStatus), SourceType = Upper(q.SourceType), Page = page, PageSize = size });
        return new PagedResult<ActivityDto>(items, page, size, total);
    }

    public async Task<ActivityDetail> ActivityAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Sustainability.View);
        var a = await ActivityOrThrowAsync(id, Permissions.Sustainability.View);
        return new ActivityDetail(a, await repo.EmissionHistoryAsync(id));
    }

    public async Task<IReadOnlyList<EmissionRecordDto>> EmissionsAsync(long projectId, DateOnly? from, DateOnly? to)
    {
        await authz.EnsurePermissionAsync(Permissions.Sustainability.View);
        await authz.EnsureProjectAccessAsync(projectId, Permissions.Sustainability.View);
        CheckPeriod(from, to);
        return await repo.CurrentEmissionsAsync(me.TenantId, me.CompanyId, projectId, from, to);
    }

    public async Task<ActivityDetail> CreateActivityAsync(long projectId, ActivityInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Sustainability.ActivityManage);
        await authz.EnsureProjectAccessAsync(projectId, Permissions.Sustainability.ActivityManage);
        await EnsureProjectOpenAsync(projectId);
        var (i, scope, category) = await ValidateActivityAsync(projectId, input);
        var id = await db.InTransactionAsync(async () =>
        {
            await repo.AcquireSyncLockAsync(me.TenantId, me.CompanyId); // V100: cùng thứ tự khóa với đồng bộ / tính lại carbon
            var no = await numbering.NextAsync("ESG_ACTIVITY", "CA");
            var newId = await repo.InsertActivityAsync(me.TenantId, me.CompanyId, projectId, no, i, scope, category, CarbonValues.Manual, null, null, null, me.UserId);
            await audit.WriteAsync("ESG_ACTIVITY_CREATE", "esg.ActivityRecord", newId, null, new { projectId, no, i, scope, category });
            await RecalculateCoreAsync(projectId, i.ActivityType, [newId], me.UserId);
            return newId;
        });
        return await ActivityAsync(id);
    }

    public async Task<ActivityDetail> UpdateActivityAsync(long id, ActivityInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Sustainability.ActivityManage);
        var a = await ActivityOrThrowAsync(id, Permissions.Sustainability.ActivityManage);
        EnsureEditable(a);
        var (i, scope, category) = await ValidateActivityAsync(a.ProjectId, input);
        await db.InTransactionAsync(async () =>
        {
            await repo.AcquireSyncLockAsync(me.TenantId, me.CompanyId); // V100: cùng thứ tự khóa với đồng bộ / tính lại carbon
            await repo.UpdateActivityAsync(id, i, scope, category, me.UserId);
            await audit.WriteAsync("ESG_ACTIVITY_UPDATE", "esg.ActivityRecord", id,
                new { a.ActivityType, a.Scope, a.ScopeCategory, a.ActivityDate, a.Quantity, a.Unit, a.SubType, a.FuelType, a.DocumentId, a.DataQuality },
                new { i, scope, category });
            await RecalculateCoreAsync(a.ProjectId, null, [id], me.UserId);
            return 0;
        });
        return await ActivityAsync(id);
    }

    public async Task<ActivityDetail> VoidActivityAsync(long id, ReasonInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Sustainability.ActivityManage);
        var a = await ActivityOrThrowAsync(id, Permissions.Sustainability.ActivityManage);
        if (a.Status != "ACTIVE") throw new BusinessRuleException("ESG_ACTIVITY_VOID", "Bản ghi đã bị hủy.");
        if (a.SourceType != CarbonValues.Manual)
            throw new BusinessRuleException("ESG_ACTIVITY_FROM_SOURCE",
                $"Bản ghi lấy từ chứng từ {a.SourceRef}. Hãy điều chỉnh / hủy chứng từ gốc rồi đồng bộ lại, không hủy trực tiếp tại đây.");
        var reason = AdminService.Required(input.Reason, "reason", 500);
        await db.InTransactionAsync(async () =>
        {
            await repo.AcquireSyncLockAsync(me.TenantId, me.CompanyId); // V100: cùng thứ tự khóa với đồng bộ / tính lại carbon
            await repo.VoidActivityAsync(id, reason, me.UserId);
            await audit.WriteAsync("ESG_ACTIVITY_VOID", "esg.ActivityRecord", id, new { a.Status, a.EmissionKg }, new { Status = "VOID", reason });
            return 0;
        });
        return await ActivityAsync(id);
    }

    public async Task<ActivityDetail> VerifyActivityAsync(long id, VerifyInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Sustainability.DataVerify);
        var a = await ActivityOrThrowAsync(id, Permissions.Sustainability.DataVerify);
        if (a.Status != "ACTIVE") throw new BusinessRuleException("ESG_ACTIVITY_VOID", "Bản ghi đã bị hủy.");
        if (a.VerificationStatus == CarbonValues.Verified) throw new BusinessRuleException("ESG_ALREADY_VERIFIED", "Bản ghi đã được xác minh.");
        if (a.CreatedBy == me.UserId) throw new BusinessRuleException("ESG_SELF_VERIFY", "Người nhập bản ghi không được tự xác minh bản ghi của mình.");
        // evidence: the attached document of a typed-in record, the ERP document of a synchronised one
        if (a.SourceType == CarbonValues.Manual && a.DocumentId is null)
            throw new BusinessRuleException("ESG_VERIFY_NEEDS_DOCUMENT", "Bản ghi chưa có chứng từ (hóa đơn, phiếu cân, biên bản). Đính kèm chứng từ trước khi xác minh.");
        var note = AdminService.Optional(input.Note, "note", 1000);
        await db.InTransactionAsync(async () =>
        {
            await repo.AcquireSyncLockAsync(me.TenantId, me.CompanyId); // V100: cùng thứ tự khóa với đồng bộ / tính lại carbon
            await repo.VerifyActivityAsync(id, me.UserId);
            await audit.WriteAsync("ESG_ACTIVITY_VERIFY", "esg.ActivityRecord", id, new { a.VerificationStatus },
                new { VerificationStatus = CarbonValues.Verified, evidence = a.SourceType == CarbonValues.Manual ? a.DocumentNo : a.SourceRef, note });
            return 0;
        });
        return await ActivityAsync(id);
    }

    private static void EnsureEditable(ActivityDto a)
    {
        if (a.Status != "ACTIVE") throw new BusinessRuleException("ESG_ACTIVITY_VOID", "Bản ghi đã bị hủy.");
        if (a.SourceType != CarbonValues.Manual)
            throw new BusinessRuleException("ESG_ACTIVITY_FROM_SOURCE", $"Bản ghi lấy từ chứng từ {a.SourceRef}; sửa chứng từ gốc rồi đồng bộ lại.");
        if (a.VerificationStatus == CarbonValues.Verified)
            throw new BusinessRuleException("ESG_ACTIVITY_VERIFIED", "Bản ghi đã được xác minh, không sửa được. Hủy bản ghi (có lý do) và nhập bản ghi mới nếu cần.");
    }

    private async Task EnsureProjectOpenAsync(long projectId)
    {
        var p = await repo.ProjectInfoAsync(me.TenantId, me.CompanyId, projectId) ?? throw new NotFoundException("Dự án", projectId);
        if (p.Status == "CANCELLED") throw new BusinessRuleException("PROJECT_CANCELLED", "Dự án đã hủy, không ghi nhận thêm dữ liệu.");
    }

    private async Task<(ActivityInput Input, byte Scope, string Category)> ValidateActivityAsync(long projectId, ActivityInput input)
    {
        var type = Upper(input.ActivityType);
        if (type == CarbonValues.Material)
            throw ValidationException.For("activityType",
                "Vật liệu được lấy tự động từ phiếu xuất kho công trình đã ghi sổ (tránh tính trùng). Hãy lập phiếu xuất kho rồi đồng bộ.");
        if (type is null || !CarbonValues.ManualTypes.Contains(type)) throw ValidationException.For("activityType", "Loại hoạt động không hợp lệ.");
        var hint = Upper(input.ScopeHint);
        var (scope, category) = CarbonValues.Classify(type, hint);
        if (input.ActivityDate is not { } date) throw ValidationException.For("activityDate", "Cần ngày phát sinh.");
        if (date > clock.Today) throw ValidationException.For("activityDate", "Ngày phát sinh không được ở tương lai.");
        if (input.PeriodFrom is { } pf && input.PeriodTo is { } pt && pt < pf) throw ValidationException.For("periodTo", "Kỳ đến phải sau kỳ từ.");
        if (input.Quantity is not { } qty || qty <= 0 || qty > 1_000_000_000_000m) throw ValidationException.For("quantity", "Khối lượng phải lớn hơn 0.");
        var unit = Upper(input.Unit);
        if (unit is null || !CarbonValues.Units.ContainsKey(unit)) throw ValidationException.For("unit", "Đơn vị không hợp lệ.");
        if (input.Hours is < 0 or > 100_000) throw ValidationException.For("hours", "Số giờ hoạt động không hợp lệ.");
        string? fuel = null, sub = null;
        if (type == CarbonValues.Fuel)
        {
            fuel = Upper(input.FuelType);
            if (fuel is null || !CarbonValues.FuelTypes.ContainsKey(fuel)) throw ValidationException.For("fuelType", "Cần loại nhiên liệu.");
        }
        else
        {
            sub = Upper(AdminService.Optional(input.SubType, "subType", 50));
            if (sub is null || !CodePattern().IsMatch(sub)) throw ValidationException.For("subType", "Cần loại chi tiết (khớp với loại chi tiết của hệ số phát thải).");
        }
        if (input.EquipmentId is { } eid && await repo.EquipmentAsync(me.TenantId, me.CompanyId, eid) is null)
            throw ValidationException.For("equipmentId", "Thiết bị không tồn tại.");
        if (input.PartnerId is { } pid && !await repo.PartnerExistsAsync(me.TenantId, pid)) throw ValidationException.For("partnerId", "Đối tác không tồn tại.");
        if (type == CarbonValues.Subcontract && input.PartnerId is null) throw ValidationException.For("partnerId", "Cần chọn nhà thầu phụ.");
        if (input.WbsItemId is { } wid && !await repo.WbsInProjectAsync(projectId, wid)) throw ValidationException.For("wbsItemId", "Hạng mục không thuộc dự án hoặc đang ngừng sử dụng.");
        if (input.DocumentId is { } did && !await repo.DocumentVisibleAsync(me.TenantId, me.CompanyId, did, projectId))
            throw ValidationException.For("documentId", "Chứng từ không tồn tại hoặc không thuộc dự án.");
        var quality = Upper(input.DataQuality) ?? "ESTIMATED";
        if (!CarbonValues.DataQualities.ContainsKey(quality)) throw ValidationException.For("dataQuality", "Mức độ tin cậy của dữ liệu không hợp lệ.");
        if (quality != "ESTIMATED" && input.DocumentId is null)
            throw ValidationException.For("documentId", "Dữ liệu đo đếm hoặc theo hóa đơn cần đính kèm chứng từ; nếu chưa có, chọn \"Ước tính\".");
        var clean = new ActivityInput(type, hint, date, input.PeriodFrom, input.PeriodTo, qty, unit, input.Hours, input.EquipmentId, input.PartnerId, fuel, sub,
            input.WbsItemId, AdminService.Optional(input.Location, "location", 255), AdminService.Optional(input.Description, "description", 500),
            input.DocumentId, quality);
        return (clean, scope, category);
    }

    // ------------------------------------------------------------------ synchronisation from ERP documents + calculation
    public async Task<SyncResult> SyncProjectAsync(long projectId)
    {
        await authz.EnsurePermissionAsync(Permissions.Sustainability.ActivityManage);
        await authz.EnsureProjectAccessAsync(projectId, Permissions.Sustainability.ActivityManage);
        return await db.InTransactionAsync(() => SyncCoreAsync(projectId, me.UserId, "MANUAL"));
    }

    /// <summary>Scheduled run for one company; only the anonymous system actor of a background scope may call it.</summary>
    public async Task<SyncResult> RunScheduledAsync()
    {
        if (!system.Active || system.UserId != 0 || system.TenantId == 0) throw new ForbiddenException("Chỉ tác vụ nền của hệ thống được đồng bộ carbon định kỳ.");
        return await db.InTransactionAsync(() => SyncCoreAsync(null, null, "SCHEDULED"));
    }

    public Task<IReadOnlyList<(long TenantId, long CompanyId)>> CompaniesAsync() =>
        system.Active && system.UserId == 0 ? repo.CompaniesWithSourcesAsync() : throw new ForbiddenException("Chỉ tác vụ nền của hệ thống được liệt kê doanh nghiệp.");

    private async Task<SyncResult> SyncCoreAsync(long? projectId, long? userId, string trigger)
    {
        await repo.AcquireSyncLockAsync(me.TenantId, me.CompanyId);
        var existing = (await repo.ExistingSourcesAsync(me.TenantId, me.CompanyId, projectId)).ToDictionary(e => (e.SourceType, e.SourceId));
        int added = 0, updated = 0, voided = 0;
        var touched = new List<long>();

        foreach (var s in await repo.StockSourcesAsync(me.TenantId, me.CompanyId, projectId))
        {
            var sourceType = s.DocType == "ISSUE" ? CarbonValues.StockIssue : CarbonValues.StockReturn;
            var qty = sourceType == CarbonValues.StockReturn ? -Math.Abs(s.BaseQuantity) : Math.Abs(s.BaseQuantity);
            existing.TryGetValue((sourceType, s.LineId), out var e);
            if (s.DocStatus == "CANCELLED")
            {
                if (e is { Status: "ACTIVE" })
                {
                    await repo.VoidActivityAsync(e.Id, $"Phiếu kho {s.DocNo} đã hủy", userId);
                    voided++;
                }
                continue;
            }
            if (qty == 0) continue;
            if (e is null)
            {
                var no = await numbering.NextAsync("ESG_ACTIVITY", "CA");
                var input = new ActivityInput(CarbonValues.Material, null, s.DocDate, null, null, qty, s.BaseUom, null, null, null, null, null, null, null,
                    $"{(sourceType == CarbonValues.StockIssue ? "Xuất kho" : "Trả lại kho")} {s.MaterialName}", null, "INVOICED");
                var (scope, cat) = CarbonValues.Classify(CarbonValues.Material, null);
                touched.Add(await repo.InsertActivityAsync(me.TenantId, me.CompanyId, s.ProjectId, no, input, scope, cat, sourceType, s.LineId, s.DocNo, s.MaterialId, null));
                added++;
            }
            else if (e.Status == "ACTIVE" && (e.Quantity != qty || e.ActivityDate != s.DocDate))
            {
                await repo.UpdateSourceActivityAsync(e.Id, qty, null, null, e.Scope, e.ScopeCategory, s.DocDate);
                touched.Add(e.Id);
                updated++;
            }
        }

        // V073: material invoiced against an order line that never went through a warehouse = delivered straight to site.
        // Once the order line is received into a warehouse the record is voided (the stock issue counts it instead); back if the receipt goes away.
        var seenDirect = new HashSet<long>();
        foreach (var s in await repo.DirectSourcesAsync(me.TenantId, me.CompanyId, projectId))
        {
            if (s.Stocked || s.BaseQuantity <= 0) continue;
            seenDirect.Add(s.MatchId);
            existing.TryGetValue((CarbonValues.DirectDelivery, s.MatchId), out var e);
            if (e is null)
            {
                var no = await numbering.NextAsync("ESG_ACTIVITY", "CA");
                var input = new ActivityInput(CarbonValues.Material, null, s.InvoiceDate, null, null, s.BaseQuantity, s.BaseUom, null, null, null, null, null, null, null,
                    $"Giao thẳng công trình {s.MaterialName} (hóa đơn {s.InvoiceNo})", null, "INVOICED");
                var (scope, cat) = CarbonValues.Classify(CarbonValues.Material, null);
                touched.Add(await repo.InsertActivityAsync(me.TenantId, me.CompanyId, s.ProjectId, no, input, scope, cat, CarbonValues.DirectDelivery, s.MatchId,
                    s.InvoiceNo, s.MaterialId, null));
                added++;
            }
            else if (e.Status != "ACTIVE")
            {
                await repo.ReactivateSourceActivityAsync(e.Id, s.BaseQuantity, s.InvoiceDate);
                touched.Add(e.Id);
                updated++;
            }
            else if (e.Quantity != s.BaseQuantity || e.ActivityDate != s.InvoiceDate)
            {
                await repo.UpdateSourceActivityAsync(e.Id, s.BaseQuantity, null, null, e.Scope, e.ScopeCategory, s.InvoiceDate);
                touched.Add(e.Id);
                updated++;
            }
        }
        foreach (var e in existing.Values.Where(e => e.SourceType == CarbonValues.DirectDelivery && e.Status == "ACTIVE" && !seenDirect.Contains(e.SourceId)))
        {
            await repo.VoidActivityAsync(e.Id, "Hóa đơn đã hủy / bỏ ghép, hoặc dòng đơn hàng đã nhập kho (tính khi xuất kho)", userId);
            voided++;
        }

        var seenLogs = new HashSet<long>();
        foreach (var u in await repo.UsageSourcesAsync(me.TenantId, me.CompanyId, projectId))
        {
            seenLogs.Add(u.LogId);
            var (scope, cat) = CarbonValues.Classify(CarbonValues.Fuel, u.OwnershipType == "RENTED" ? "RENTED" : null);
            existing.TryGetValue((CarbonValues.EquipmentUsage, u.LogId), out var e);
            if (e is null)
            {
                var no = await numbering.NextAsync("ESG_ACTIVITY", "CA");
                var input = new ActivityInput(CarbonValues.Fuel, null, u.UsageDate, null, null, u.FuelLiters, "L", u.Hours, u.EquipmentId, null, u.FuelType, null,
                    null, null, $"Nhiên liệu thiết bị {u.EquipmentCode}", null, "MEASURED");
                touched.Add(await repo.InsertActivityAsync(me.TenantId, me.CompanyId, u.ProjectId, no, input, scope, cat, CarbonValues.EquipmentUsage, u.LogId,
                    u.EquipmentCode, null, null));
                added++;
            }
            else if (e.Status == "ACTIVE" && (e.Quantity != u.FuelLiters || e.Hours != u.Hours || e.FuelType != u.FuelType || e.Scope != scope
                                              || e.ScopeCategory != cat || e.ActivityDate != u.UsageDate))
            {
                await repo.UpdateSourceActivityAsync(e.Id, u.FuelLiters, u.Hours, u.FuelType, scope, cat, u.UsageDate);
                touched.Add(e.Id);
                updated++;
            }
        }
        foreach (var e in existing.Values.Where(e => e.SourceType == CarbonValues.EquipmentUsage && e.Status == "ACTIVE" && !seenLogs.Contains(e.SourceId)))
        {
            await repo.VoidActivityAsync(e.Id, "Nhật ký máy đã bị xóa hoặc không còn ghi nhận nhiên liệu", userId);
            voided++;
        }

        var (calculated, notCalculated, changed) = await RecalculateCoreAsync(projectId, null, touched, userId);
        if (userId is not null || added + updated + voided + changed > 0)
            await audit.WriteAsync("ESG_SYNC", "esg.ActivityRecord", projectId, null, new { projectId, trigger, added, updated, voided, calculated, notCalculated, changed });
        if (added + updated + voided + changed > 0)
            await events.PublishAsync(BusinessEventTypes.CarbonEmissionsCalculated, "esg.ActivityRecord", projectId,
                new { projectId, trigger, added, updated, voided, calculated, notCalculated, changed, asOf = clock.Today }, projectId,
                $"esg-sync-{me.CompanyId}-{projectId?.ToString() ?? "all"}-{Guid.NewGuid():N}");
        return new SyncResult(added, updated, voided, calculated, notCalculated, changed);
    }

    /// <summary>Recalculates active records; a new calculation history row is written only when the result changes (or the record itself changed).</summary>
    private async Task<(int Calculated, int NotCalculated, int Changed)> RecalculateCoreAsync(long? projectId, string? activityType, IReadOnlyCollection<long> force,
        long? userId)
    {
        var rows = await repo.CalcRowsAsync(me.TenantId, me.CompanyId, projectId, activityType);
        if (rows.Count == 0) return (0, 0, 0);
        var factors = await repo.FactorKeysAsync(me.TenantId, me.CompanyId);
        var conversions = await repo.ConversionsAsync(me.TenantId);
        var forced = force.ToHashSet();
        int calc = 0, notCalc = 0, changed = 0;
        foreach (var a in rows)
        {
            var r = CarbonEngine.Calculate(a, factors, conversions);
            if (r.Status == CarbonValues.Calculated) calc++; else notCalc++;
            if (!forced.Contains(a.Id) && a.CalcStatus == r.Status && a.FactorId == r.FactorId && a.EmissionKg == r.EmissionKg) continue;
            await repo.SaveCalculationAsync(me.TenantId, me.CompanyId, a, r, userId);
            changed++;
        }
        return (calc, notCalc, changed);
    }

    // ------------------------------------------------------------------ equipment fuel type
    public async Task<IReadOnlyList<EquipmentFuelDto>> EquipmentAsync()
    {
        await authz.EnsurePermissionAsync(Permissions.Equipment.View);
        return await repo.EquipmentListAsync(me.TenantId, me.CompanyId);
    }

    public async Task<EquipmentFuelDto> SetEquipmentFuelAsync(long id, EquipmentFuelInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Equipment.Manage);
        var e = await repo.EquipmentAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Thiết bị", id);
        var fuel = Upper(input.FuelType);
        if (fuel is not null && !CarbonValues.EquipmentFuelTypes.ContainsKey(fuel)) throw ValidationException.For("fuelType", "Loại nhiên liệu không hợp lệ.");
        if (fuel == e.FuelType) return e;
        await db.InTransactionAsync(async () =>
        {
            await repo.AcquireSyncLockAsync(me.TenantId, me.CompanyId); // V100: cùng thứ tự khóa với đồng bộ / tính lại carbon
            await repo.SetEquipmentFuelAsync(id, fuel, me.UserId);
            await audit.WriteAsync("EQUIPMENT_FUEL_TYPE", "eqp.Equipment", id, new { e.FuelType }, new { FuelType = fuel });
            // usage records copy the fuel type: bring them up to date (system-derived data only)
            await SyncCoreAsync(null, me.UserId, "EQUIPMENT_FUEL_TYPE");
            return 0;
        });
        return (await repo.EquipmentAsync(me.TenantId, me.CompanyId, id))!;
    }

    // ------------------------------------------------------------------ dashboard
    public async Task<DashboardDto> ProjectDashboardAsync(long projectId, DateOnly? from, DateOnly? to)
    {
        await authz.EnsurePermissionAsync(Permissions.Sustainability.View);
        await authz.EnsureProjectAccessAsync(projectId, Permissions.Sustainability.View);
        CheckPeriod(from, to);
        return await BuildDashboardAsync([projectId], projectId, from, to);
    }

    public async Task<DashboardDto> DashboardAsync(DateOnly? from, DateOnly? to, long? projectId)
    {
        if (projectId is { } pid) return await ProjectDashboardAsync(pid, from, to);
        CheckPeriod(from, to);
        return await BuildDashboardAsync(await VisibleProjectsAsync(), null, from, to);
    }

    private async Task<DashboardDto> BuildDashboardAsync(IReadOnlyCollection<long> ids, long? projectId, DateOnly? from, DateOnly? to)
    {
        var d = await repo.DashboardDataAsync(me.TenantId, me.CompanyId, ids, from, to);
        var projects = ids.Count == 0 ? [] : await repo.ProjectsAsync(me.TenantId, me.CompanyId, ids);
        var total = d.ByScope.Sum(s => s.EmissionKg);

        var intensity = d.ByProject.Select(p =>
        {
            var gfa = projects.FirstOrDefault(x => x.Id == p.Id).Gfa;
            return new ProjectIntensity(p.Id ?? 0, p.Code, p.Name, p.EmissionKg, gfa, gfa is > 0 ? Math.Round(p.EmissionKg / gfa.Value, 4) : null);
        }).ToList();
        var withArea = intensity.Where(p => p.GrossFloorArea is > 0).ToList();
        var gfaSum = withArea.Sum(p => p.GrossFloorArea!.Value);
        decimal? kgPerM2 = gfaSum > 0 ? Math.Round(withArea.Sum(p => p.EmissionKg) / gfaSum, 4) : null;
        decimal? gfaOut = projectId is not null ? projects.FirstOrDefault().Gfa : (gfaSum > 0 ? gfaSum : null);

        var monthly = d.Monthly.GroupBy(m => m.Month).OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new MonthTotal(g.Key, g.Where(x => x.Scope == 1).Sum(x => x.Kg), g.Where(x => x.Scope == 2).Sum(x => x.Kg), g.Where(x => x.Scope == 3).Sum(x => x.Kg)))
            .ToList();

        var calculated = d.ByStatus.Where(s => s.Status == CarbonValues.Calculated).Sum(s => s.Records);
        var completeness = new Completeness(d.Total, calculated, d.Total - calculated, Pct(calculated, d.Total), d.Verified, Pct(d.Verified, d.Total),
            Pct(d.Estimated, d.Total), d.ByStatus);

        var targets = await TargetProgressAsync(ids, projectId, projects);
        var assumptions = new List<string>
        {
            "Phát thải = Dữ liệu hoạt động × Hệ số phát thải do doanh nghiệp cấu hình (kg CO2e); mỗi bản ghi dùng hệ số còn hiệu lực tại ngày phát sinh.",
            "Bản ghi chưa có hệ số, sai đơn vị hoặc thiếu dữ liệu KHÔNG được tính (không tính bằng 0) và được liệt kê riêng – tổng phát thải là tổng của phần đã tính.",
            "Vật liệu lấy từ phiếu xuất kho công trình đã ghi sổ (trừ phiếu trả lại kho) và từ vật tư giao thẳng công trình (dòng hóa đơn mua vào đã ghép với dòng đơn hàng chưa từng nhập kho); nhiên liệu máy lấy từ nhật ký thiết bị. Vật tư mua không qua đơn hàng cần nhập tay kèm chứng từ.",
            "Nhiên liệu của thiết bị thuê (bên cho thuê vận hành) xếp vào Scope 3; thiết bị sở hữu / thuê tài chính xếp vào Scope 1.",
            "Cường độ phát thải trên m² dùng diện tích sàn xây dựng khai báo trong hồ sơ dự án; dự án chưa khai báo diện tích không tính cường độ.",
        };
        if (completeness.NotCalculated > 0)
            assumptions.Add($"Có {completeness.NotCalculated}/{completeness.Total} bản ghi chưa tính được – tổng phát thải thực tế có thể cao hơn số hiển thị.");
        string? code = projectId is not null ? projects.FirstOrDefault().Code : null;
        return new DashboardDto(from, to, projectId, code, total, d.ByScope, d.ByCategory, d.ByProject, d.ByMaterial, d.ByEquipment, d.BySubcontractor, monthly,
            gfaOut, projectId is not null ? (gfaOut is > 0 ? Math.Round(total / gfaOut.Value, 4) : null) : kgPerM2, intensity, completeness, d.MissingFactors,
            d.MissingData, targets, assumptions, CarbonValues.Disclaimer);
    }

    private async Task<IReadOnlyList<TargetProgress>> TargetProgressAsync(IReadOnlyCollection<long> ids, long? projectId,
        IReadOnlyList<(long Id, string Code, string Name, decimal? Gfa)> projects)
    {
        var list = (await repo.TargetsAsync(me.TenantId, me.CompanyId, projectId, false))
            .Where(t => projectId is not null ? t.ProjectId == projectId : t.ProjectId is null || ids.Contains(t.ProjectId.Value)).ToList();
        var result = new List<TargetProgress>();
        foreach (var t in list)
        {
            IReadOnlyCollection<long> scopeIds = t.ProjectId is { } tp ? [tp] : ids;
            var data = await repo.DashboardDataAsync(me.TenantId, me.CompanyId, scopeIds, new DateOnly(t.TargetYear, 1, 1), new DateOnly(t.TargetYear, 12, 31));
            var kg = data.ByScope.Where(s => t.Scope is null || s.Scope == t.Scope).Sum(s => s.EmissionKg);
            decimal? actual;
            if (t.TargetType == "ABSOLUTE") actual = Math.Round(kg / 1000m, 4);
            else
            {
                var gfa = (t.ProjectId is { } p ? projects.Where(x => x.Id == p) : projects).Where(x => x.Gfa is > 0).Sum(x => x.Gfa!.Value);
                actual = gfa > 0 ? Math.Round(kg / gfa, 4) : null;
            }
            result.Add(new TargetProgress(t.Id, t.TargetYear, t.Scope, t.TargetType, t.TargetValue, actual,
                actual is { } v && t.TargetValue > 0 ? Math.Round(v / t.TargetValue * 100m, 1) : null, t.Note, t.ProjectId));
        }
        return result;
    }

    // ------------------------------------------------------------------ insights (rule-based, with evidence)
    public async Task<InsightDto> InsightsAsync(long? projectId)
    {
        IReadOnlyCollection<long> ids;
        if (projectId is { } pid)
        {
            await authz.EnsurePermissionAsync(Permissions.Sustainability.View);
            await authz.EnsureProjectAccessAsync(pid, Permissions.Sustainability.View);
            ids = [pid];
        }
        else ids = await VisibleProjectsAsync();
        var today = clock.Today;
        var anomalies = CarbonEngine.FuelAnomalies(await repo.FuelPointsAsync(me.TenantId, me.CompanyId, ids, today.AddDays(-365)))
            .Concat(CarbonEngine.ElectricityAnomalies(await repo.ElectricityMonthsAsync(me.TenantId, me.CompanyId, ids, new DateOnly(today.Year, today.Month, 1).AddMonths(-12))))
            .OrderBy(a => a.Severity == "WARNING" ? 0 : 1).ThenByDescending(a => a.Date).Take(50).ToList();

        var d = await BuildDashboardAsync(ids, projectId, today.AddDays(-365), today);
        var s = new List<SuggestionDto>();
        if (d.MissingFactors.Count > 0)
            s.Add(new SuggestionDto("CONFIGURE_FACTORS", "Bổ sung hệ số phát thải còn thiếu",
                $"{d.MissingFactors.Sum(m => m.Records)} bản ghi chưa tính được vì chưa có hệ số. Người phụ trách ESG cần nhập hệ số kèm nguồn công bố; hệ thống không tự tạo hệ số.",
                d.MissingFactors.Take(5).Select(m => $"{m.KeyName}: {m.Records} bản ghi, {m.Quantity:#,##0.##} {m.Unit}").ToList()));
        if (d.TotalKg > 0 && d.ByCategory.FirstOrDefault() is { } top && top.EmissionKg / d.TotalKg >= 0.5m)
            s.Add(new SuggestionDto("FOCUS_TOP_SOURCE", $"Ưu tiên giảm phát thải từ: {top.Name}",
                $"Nguồn này chiếm {top.EmissionKg / d.TotalKg * 100:0.#}% phát thải đã tính trong 12 tháng – giảm ở đây hiệu quả nhất.",
                [$"{top.Name}: {top.EmissionKg / 1000m:#,##0.##} t CO2e / tổng {d.TotalKg / 1000m:#,##0.##} t CO2e"]));
        var fuelIssues = anomalies.Where(a => a.Kind.StartsWith("FUEL", StringComparison.Ordinal)).ToList();
        if (fuelIssues.Count > 0)
            s.Add(new SuggestionDto("CHECK_FUEL_USE", "Kiểm tra tiêu hao nhiên liệu bất thường",
                "Đối chiếu nhật ký máy với phiếu cấp nhiên liệu; kiểm tra tình trạng máy, thời gian chạy không tải và việc ghi giờ máy.",
                fuelIssues.Take(5).Select(a => a.Message).ToList()));
        var elecIssues = anomalies.Where(a => a.Kind == "ELECTRICITY_JUMP").ToList();
        if (elecIssues.Count > 0)
            s.Add(new SuggestionDto("CHECK_ELECTRICITY", "Kiểm tra điện năng tăng đột biến",
                "Rà soát thiết bị điện công suất lớn, giờ vận hành ngoài ca, chiếu sáng và điều hòa văn phòng công trường.", elecIssues.Take(5).Select(a => a.Message).ToList()));
        var rentedFuel = d.ByCategory.FirstOrDefault(c => c.Code == "S3_RENTED_EQUIPMENT");
        var ownFuel = d.ByCategory.FirstOrDefault(c => c.Code == "S1_EQUIPMENT_FUEL");
        if (ownFuel is { EmissionKg: > 0 } && d.TotalKg > 0 && (ownFuel.EmissionKg + (rentedFuel?.EmissionKg ?? 0)) / d.TotalKg >= 0.2m)
            s.Add(new SuggestionDto("REDUCE_IDLE", "Giảm chạy không tải và tối ưu điều phối máy",
                "Nhiên liệu máy móc chiếm phần đáng kể phát thải; tắt máy khi chờ, gom ca làm việc và bảo dưỡng định kỳ thường giảm tiêu hao.",
                [$"Nhiên liệu máy: {(ownFuel.EmissionKg + (rentedFuel?.EmissionKg ?? 0)) / 1000m:#,##0.##} t CO2e"]));
        if (d.Completeness.Total > 0 && d.Completeness.EstimatedSharePct >= 30)
            s.Add(new SuggestionDto("IMPROVE_DATA", "Nâng mức tin cậy của dữ liệu",
                $"{d.Completeness.EstimatedSharePct:0.#}% bản ghi là ước tính. Bổ sung hóa đơn điện, phiếu cân chất thải, chứng từ vận chuyển để chuyển sang dữ liệu đo đếm / hóa đơn.",
                [$"{d.Completeness.Verified}/{d.Completeness.Total} bản ghi đã xác minh"]));
        return new InsightDto(anomalies, s,
            "Phát hiện và gợi ý dựa trên quy tắc cố định với bằng chứng kèm theo; đây là gợi ý quản trị, không phải đánh giá kỹ thuật hay cam kết giảm phát thải. "
            + CarbonValues.Disclaimer);
    }

    // ------------------------------------------------------------------ material options
    public async Task<MaterialOptionsResult> MaterialOptionsAsync(MaterialOptionsInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Sustainability.View);
        var options = input.Options ?? [];
        if (options.Count is < 2 or > 10) throw ValidationException.For("options", "So sánh từ 2 đến 10 phương án.");
        var asOf = input.AsOf ?? clock.Today;
        var factors = await repo.FactorKeysAsync(me.TenantId, me.CompanyId);
        var conversions = await repo.ConversionsAsync(me.TenantId);
        var all = (await repo.FactorsAsync(me.TenantId, me.CompanyId, CarbonValues.Material, null, null)).ToDictionary(f => f.Id);
        var results = new List<MaterialOptionResult>();
        for (var n = 0; n < options.Count; n++)
        {
            var o = options[n];
            var label = AdminService.Optional(o.Label, $"options[{n}].label", 100) ?? $"Phương án {n + 1}";
            if (o.MaterialId is not { } mid) throw ValidationException.For($"options[{n}].materialId", "Cần chọn vật tư.");
            var m = await repo.MaterialAsync(me.TenantId, mid) ?? throw ValidationException.For($"options[{n}].materialId", "Vật tư không tồn tại.");
            if (o.Quantity is not { } qty || qty <= 0) throw ValidationException.For($"options[{n}].quantity", "Khối lượng phải lớn hơn 0.");
            var unit = Upper(o.Unit) ?? m.BaseUom;
            var r = CarbonEngine.Calculate(new ActivityCalc(0, CarbonValues.Material, 3, asOf, qty, unit, mid, m.CategoryId, null, null, CarbonValues.Pending, null, null),
                factors, conversions);
            var f = r.FactorId is { } fid && all.TryGetValue(fid, out var fd) ? fd : null;
            results.Add(new MaterialOptionResult(label, mid, m.Code, m.Name, qty, unit, r.Status, r.Note, f?.FactorCode, f?.Source, f?.SourceYear, r.EmissionKg, null));
        }
        var baseKg = results[0].EmissionKg;
        results = results.Select(r => r with { DifferenceKg = baseKg is { } b && r.EmissionKg is { } k ? k - b : null }).ToList();
        return new MaterialOptionsResult(results,
            "So sánh chỉ dùng hệ số vật liệu đã cấu hình (sản xuất vật liệu). Không bao gồm vận chuyển, hao hụt thi công hay khác biệt về khối lượng do thiết kế; "
            + "phương án chưa có hệ số không được so sánh. Đây là dữ liệu tham khảo cho quyết định – lựa chọn vật liệu vẫn cần kỹ sư thiết kế đánh giá kỹ thuật.");
    }

    // ------------------------------------------------------------------ targets
    public async Task<IReadOnlyList<TargetDto>> TargetsAsync(long? projectId, bool includeArchived)
    {
        if (projectId is { } pid)
        {
            await authz.EnsurePermissionAsync(Permissions.Sustainability.View);
            await authz.EnsureProjectAccessAsync(pid, Permissions.Sustainability.View);
            return await repo.TargetsAsync(me.TenantId, me.CompanyId, pid, includeArchived);
        }
        var ids = await VisibleProjectsAsync();
        return (await repo.TargetsAsync(me.TenantId, me.CompanyId, null, includeArchived)).Where(t => t.ProjectId is null || ids.Contains(t.ProjectId.Value)).ToList();
    }

    public async Task<TargetDto> CreateTargetAsync(TargetInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Sustainability.ReportManage);
        if (input.ProjectId is { } pid) await authz.EnsureProjectAccessAsync(pid, Permissions.Sustainability.ReportManage);
        else if (!(await authz.GetProjectScopeAsync(Permissions.Sustainability.ReportManage)).CoversCompany(me.CompanyId))
            throw new ForbiddenException("Mục tiêu toàn doanh nghiệp cần phạm vi dữ liệu toàn công ty.");
        if (input.TargetYear is not { } year || year < 2000 || year > 2100) throw ValidationException.For("targetYear", "Năm mục tiêu không hợp lệ.");
        if (input.Scope is { } sc && sc is < 1 or > 3) throw ValidationException.For("scope", "Scope chỉ là 1, 2 hoặc 3.");
        var type = Upper(input.TargetType);
        if (type is not ("ABSOLUTE" or "INTENSITY")) throw ValidationException.For("targetType", "Loại mục tiêu là ABSOLUTE (t CO2e) hoặc INTENSITY (kg CO2e/m²).");
        if (input.TargetValue is not { } value || value < 0) throw ValidationException.For("targetValue", "Giá trị mục tiêu phải từ 0 trở lên.");
        if (input.BaselineValue is < 0) throw ValidationException.For("baselineValue", "Giá trị cơ sở không hợp lệ.");
        if (input.BaselineYear is { } by && (by < 1990 || by > year)) throw ValidationException.For("baselineYear", "Năm cơ sở phải trước năm mục tiêu.");
        var clean = input with { TargetType = type, Note = AdminService.Optional(input.Note, "note", 1000) };
        var id = await db.InTransactionAsync(async () =>
        {
            var newId = await repo.InsertTargetAsync(me.TenantId, me.CompanyId, clean, me.UserId);
            await audit.WriteAsync("ESG_TARGET_CREATE", "esg.Target", newId, null, clean);
            return newId;
        });
        return (await repo.TargetAsync(me.TenantId, me.CompanyId, id))!;
    }

    public async Task<TargetDto> ArchiveTargetAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Sustainability.ReportManage);
        var t = await repo.TargetAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Mục tiêu", id);
        if (t.ProjectId is { } pid) await authz.EnsureProjectAccessAsync(pid, Permissions.Sustainability.ReportManage);
        if (t.Status != "ACTIVE") return t;
        await db.InTransactionAsync(async () =>
        {
            await repo.ArchiveTargetAsync(id, me.UserId);
            await audit.WriteAsync("ESG_TARGET_ARCHIVE", "esg.Target", id, new { t.Status }, new { Status = "ARCHIVED" });
            return 0;
        });
        return (await repo.TargetAsync(me.TenantId, me.CompanyId, id))!;
    }

    // ------------------------------------------------------------------ ESG draft reports
    public async Task<IReadOnlyList<ReportListItem>> ReportsAsync(long? projectId, bool includeArchived)
    {
        var ids = await VisibleProjectsAsync();
        if (projectId is { } pid) await authz.EnsureProjectAccessAsync(pid, Permissions.Sustainability.View);
        var all = (await authz.GetProjectScopeAsync(Permissions.Sustainability.View)).CoversCompany(me.CompanyId);
        return (await repo.ReportsAsync(me.TenantId, me.CompanyId, projectId, includeArchived))
            .Where(r => r.ProjectId is { } p ? ids.Contains(p) : all).ToList();
    }

    public async Task<ReportDto> ReportAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Sustainability.View);
        var r = await repo.ReportAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Báo cáo ESG", id);
        if (r.ProjectId is { } pid) await authz.EnsureProjectAccessAsync(pid, Permissions.Sustainability.View);
        else if (!(await authz.GetProjectScopeAsync(Permissions.Sustainability.View)).CoversCompany(me.CompanyId)) throw new NotFoundException("Báo cáo ESG", id);
        return ToReport(r);
    }

    private static ReportDto ToReport(ReportRow r) => new(
        new ReportListItem(r.Id, r.ReportNo, r.Title, r.ProjectId, r.ProjectCode, r.PeriodFrom, r.PeriodTo, r.Status, r.CreatedAt, r.CreatedByName),
        JsonSerializer.Deserialize<ReportContent>(r.Content, Json)!);

    public async Task<ReportDto> CreateReportAsync(ReportInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Sustainability.ReportManage);
        await authz.EnsurePermissionAsync(Permissions.Sustainability.View);
        IReadOnlyCollection<long> ids;
        if (input.ProjectId is { } pid)
        {
            await authz.EnsureProjectAccessAsync(pid, Permissions.Sustainability.ReportManage);
            await authz.EnsureProjectAccessAsync(pid, Permissions.Sustainability.View);
            ids = [pid];
        }
        else
        {
            if (!(await authz.GetProjectScopeAsync(Permissions.Sustainability.ReportManage)).CoversCompany(me.CompanyId))
                throw new ForbiddenException("Báo cáo toàn doanh nghiệp cần phạm vi dữ liệu toàn công ty.");
            ids = await VisibleProjectsAsync();
        }
        if (input.PeriodFrom is not { } from) throw ValidationException.For("periodFrom", "Cần kỳ báo cáo từ ngày.");
        if (input.PeriodTo is not { } to) throw ValidationException.For("periodTo", "Cần kỳ báo cáo đến ngày.");
        CheckPeriod(from, to);
        var title = AdminService.Required(input.Title, "title", 255);

        var figures = await BuildDashboardAsync(ids, input.ProjectId, from, to);
        var factors = await repo.FactorsUsedAsync(me.TenantId, me.CompanyId, ids, from, to);
        var gaps = new List<string>();
        foreach (var m in figures.MissingFactors)
            gaps.Add($"Chưa có hệ số: {m.KeyName} – {m.Records} bản ghi, {m.Quantity:#,##0.##} {m.Unit} ({m.FirstDate:dd/MM/yyyy}–{m.LastDate:dd/MM/yyyy}).");
        var otherGaps = figures.Completeness.ByStatus.Where(s => s.Status is CarbonValues.UnitMismatch or CarbonValues.MissingData or CarbonValues.Pending).ToList();
        foreach (var g in otherGaps)
            gaps.Add($"{g.Records} bản ghi ở trạng thái {g.Status} (sai đơn vị / thiếu dữ liệu) – chưa tính.");
        if (figures.Completeness.Total > 0 && figures.Completeness.Verified < figures.Completeness.Total)
            gaps.Add($"{figures.Completeness.Total - figures.Completeness.Verified}/{figures.Completeness.Total} bản ghi chưa được xác minh.");
        var unverifiedFactors = factors.Count(f => f.VerificationStatus != CarbonValues.Verified);
        if (unverifiedFactors > 0) gaps.Add($"{unverifiedFactors}/{factors.Count} hệ số được dùng chưa được xác minh với tài liệu nguồn.");
        var types = figures.ByCategory.Select(c => c.Code).ToHashSet();
        var notIncluded = new List<string>();
        foreach (var (code, name) in CarbonValues.ScopeCategories)
            if (!types.Contains(code)) notIncluded.Add($"{name}: chưa có dữ liệu đã tính trong kỳ.");
        notIncluded.Add("Đi lại của nhân viên, phát thải từ hoạt động trụ sở ngoài dự án và vòng đời sử dụng công trình: hệ thống chưa thu thập.");
        notIncluded.Add("Vật tư mua không qua đơn hàng (hóa đơn không ghép với dòng đơn hàng): chỉ được tính khi nhập tay kèm chứng từ.");

        var content = new ReportContent("BẢN NHÁP – chưa được kiểm toán / xác minh độc lập", CarbonValues.Disclaimer, figures, factors,
            figures.Assumptions, gaps, notIncluded, DateTime.UtcNow);
        var json = JsonSerializer.Serialize(content, Json);
        var clean = new ReportInput(title, input.ProjectId, from, to);
        var id = await db.InTransactionAsync(async () =>
        {
            var no = await numbering.NextAsync("ESG_REPORT", "ESG");
            var newId = await repo.InsertReportAsync(me.TenantId, me.CompanyId, no, clean, json, me.UserId);
            await audit.WriteAsync("ESG_REPORT_CREATE", "esg.Report", newId, null, new { no, clean, figures.TotalKg, gaps = gaps.Count });
            return newId;
        });
        return ToReport((await repo.ReportAsync(me.TenantId, me.CompanyId, id))!);
    }

    public async Task<ReportDto> ArchiveReportAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Sustainability.ReportManage);
        var r = await repo.ReportAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Báo cáo ESG", id);
        if (r.ProjectId is { } pid) await authz.EnsureProjectAccessAsync(pid, Permissions.Sustainability.ReportManage);
        else if (!(await authz.GetProjectScopeAsync(Permissions.Sustainability.ReportManage)).CoversCompany(me.CompanyId)) throw new NotFoundException("Báo cáo ESG", id);
        if (r.Status != "ARCHIVED")
            await db.InTransactionAsync(async () =>
            {
                await repo.ArchiveReportAsync(id, me.UserId);
                await audit.WriteAsync("ESG_REPORT_ARCHIVE", "esg.Report", id, new { r.Status }, new { Status = "ARCHIVED" });
                return 0;
            });
        return ToReport((await repo.ReportAsync(me.TenantId, me.CompanyId, id))!);
    }

    // ------------------------------------------------------------------ helpers
    private static string? Upper(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim().ToUpperInvariant();
    private static decimal Pct(int part, int total) => total == 0 ? 0 : Math.Round(part * 100m / total, 1);

    private static void CheckPeriod(DateOnly? from, DateOnly? to)
    {
        if (from is { } f && to is { } t && t < f) throw ValidationException.For("to", "Ngày kết thúc phải sau ngày bắt đầu.");
        if (from is { } a && to is { } b && b.DayNumber - a.DayNumber > 3660) throw ValidationException.For("to", "Kỳ tối đa 10 năm.");
    }
}
