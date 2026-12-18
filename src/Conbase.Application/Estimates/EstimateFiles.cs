using System.Text.RegularExpressions;
using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.Partners;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Estimates;

public sealed record EstimateTypeDto(string FileType, string BoqType, bool IsEnabled, string DisplayName, string DefaultName, string? Description,
    bool ShowTakeoff, bool AllowVariants, bool IsCustomized);

public sealed record EstimateTypeInput(bool IsEnabled, string? DisplayName, string? Description, bool ShowTakeoff = true, bool AllowVariants = true);

/// <summary>A stored type setting (est.EstimateTypeConfig).</summary>
public sealed record EstimateTypeRow(string FileType, bool IsEnabled, string? DisplayName, string? Description, bool ShowTakeoff, bool AllowVariants);

public sealed class EstimateFileQuery : ListQuery
{
    public long? ProjectId { get; set; }
    public long? TenderPackageId { get; set; }
    public string? FileType { get; set; }
}

public sealed record EstimateFileListItem(long Id, string FileNo, string FileName, string FileType, long? ProjectId, string? ProjectCode, string? ProjectName,
    long? TenderPackageId, string? PackageCode, string? PackageName, string Status, int Variants, int Versions, decimal? CurrentTotal, string CurrencyCode,
    DateTime CreatedAt, string? CreatedByName);

public sealed record EstimateVersionDto(long BoqId, string BoqNo, string VariantCode, string? VariantName, int VersionNo, string Status, bool IsLocked,
    decimal TotalAmount, int Items, string? RevisionNote, long? SourceBoqId, DateTime CreatedAt, string? CreatedByName, int ContentRevision);

public sealed record EstimateFileDetail(long Id, string FileNo, string FileName, string FileType, string BoqType, long? ProjectId, string? ProjectCode,
    string? ProjectName, long? TenderPackageId, string? PackageCode, string? PackageName, string? WorkItemName, long? InvestorPartnerId, string? InvestorPartnerName,
    string? InvestorName, string? Location, string? FundingSource, string? WorkType, string? WorkGrade, string CurrencyCode, string? PreparedBy, string? CheckedBy,
    long? ApproverUserId, string? ApproverName, DateOnly? PreparedDate, string? Description, string Status, string RowVersion, long? CreatedBy, DateTime CreatedAt,
    IReadOnlyList<EstimateVersionDto> Versions);

public sealed record EstimateFileInput(string FileName, string FileType, long? ProjectId, long? TenderPackageId, string? CurrencyCode = "VND",
    string? WorkItemName = null, long? InvestorPartnerId = null, string? InvestorName = null, string? Location = null, string? FundingSource = null,
    string? WorkType = null, string? WorkGrade = null, string? PreparedBy = null, string? CheckedBy = null, long? ApproverUserId = null,
    DateOnly? PreparedDate = null, string? Description = null, int? QuantityDecimals = null, string? FirstVariantName = null, string? RowVersion = null);

/// <summary>
/// <c>CopyFromBoqId</c>: a version of the same dossier. <c>FromContractBoqId</c> (INTERNAL dossiers only, V079): a contract estimate version of the same
/// project – lines, analysis and takeoff are copied, each line keeps the contract line it came from, the contract estimate is not changed.
/// </summary>
public sealed record EstimateVariantInput(string VariantCode, string? VariantName, long? CopyFromBoqId = null, int? QuantityDecimals = null,
    long? FromContractBoqId = null);

/// <summary>Brings an existing BOQ chain (all versions of one BOQ number, made before estimate dossiers existed) into a dossier as one variant.</summary>
public sealed record EstimateAttachInput(long BoqId, string VariantCode, string? VariantName);

public sealed record EstimateFileHead(long Id, string FileNo, string FileName, string FileType, long? ProjectId, long? TenderPackageId, long CurrencyId,
    string CurrencyCode, string Status);

public sealed record BoqChainRow(long Id, string BoqNo, string BoqType, long? ProjectId, long? TenderPackageId, long? EstimateFileId, long CurrencyId,
    int VersionNo, string Status);

public interface IEstimateFileRepository
{
    Task<IReadOnlyList<EstimateTypeRow>> TypeRowsAsync(long tenantId);
    Task UpsertTypeAsync(long tenantId, string fileType, EstimateTypeInput input, long userId);
    Task<PagedResult<EstimateFileListItem>> ListAsync(long tenantId, long companyId, EstimateFileQuery q, ProjectScope scope, bool includeTender, long userId);
    Task<EstimateFileHead?> HeadAsync(long tenantId, long companyId, long id);
    Task<EstimateFileDetail?> GetAsync(long tenantId, long companyId, long id);
    Task<long> InsertAsync(long tenantId, long companyId, string fileNo, EstimateFileInput input, long currencyId, long userId);
    Task<bool> UpdateAsync(long id, EstimateFileInput input, byte[] rowVersion, long userId);
    Task SetStatusAsync(long id, string status, long userId);
    Task<bool> PartnerExistsAsync(long tenantId, long partnerId);
    Task<bool> ActiveUserAsync(long tenantId, long userId);
    Task<bool> VariantTakenAsync(long fileId, string variantCode);
    /// <summary>All versions sharing the BOQ number of <paramref name="boqId"/> in the company (a BOQ chain).</summary>
    Task<IReadOnlyList<BoqChainRow>> ChainAsync(long companyId, long boqId);
    Task AttachChainAsync(IReadOnlyCollection<long> boqIds, long fileId, string variantCode, string? variantName, long userId);
}

/// <summary>
/// Estimate dossiers (hồ sơ dự toán, docs/19 §5.1): a project or tender package has dossiers of 7 types; a dossier has variants (phương án A, B…); a variant
/// is a chain of versions, each an est.Boq (so every module reading BOQs keeps working). Type settings per tenant (INVESTMENT is off by default).
/// View: est.boq.view; create / edit / variants: est.boq.manage; type settings: est.config.manage. Always within the project scope or tender access.
/// </summary>
public sealed class EstimateFileService(IEstimateFileRepository repo, IEstimateRepository boqs, EstimateService estimates, ICurrentUser me,
    IAuthorizationService authz, IDbSession db, IAuditService audit, INumberingService numbering, IInternalEstimateRepository internals)
{
    /// <summary>Dossier type → BOQ type, default label, enabled by default (decision 1 of docs/19 §11: INVESTMENT off).</summary>
    public static readonly IReadOnlyDictionary<string, (string BoqType, string Name, bool Enabled)> Types = new Dictionary<string, (string, string, bool)>
    {
        ["DESIGN"] = ("DESIGN", "Dự toán thiết kế", true),
        ["INVESTMENT"] = ("INVESTMENT", "Tổng mức đầu tư", false),
        ["TENDER"] = ("TENDER", "Dự toán dự thầu", true),
        ["CONTRACT"] = ("CONTRACT", "Dự toán hợp đồng", true),
        ["INTERNAL"] = ("CONSTRUCTION", "Dự toán thi công nội bộ", true),
        ["ADJUSTMENT"] = ("VARIATION", "Dự toán điều chỉnh", true),
        ["SETTLEMENT"] = ("SETTLEMENT", "Dự toán quyết toán", true),
    };

    private static readonly Regex VariantPattern = new("^[A-Z0-9][A-Z0-9_-]{0,9}$", RegexOptions.Compiled);

    public async Task<IReadOnlyList<EstimateTypeDto>> TypesAsync()
    {
        await authz.EnsurePermissionAsync(Permissions.Estimate.BoqView);
        return await TypeListAsync();
    }

    public async Task<IReadOnlyList<EstimateTypeDto>> UpdateTypeAsync(string fileType, EstimateTypeInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Estimate.ConfigManage);
        if (!Types.ContainsKey(fileType)) throw new NotFoundException("Loại hồ sơ dự toán", fileType);
        var clean = input with
        {
            DisplayName = AdminService.Optional(input.DisplayName, "displayName", 150), Description = AdminService.Optional(input.Description, "description", 1000),
        };
        var before = (await TypeListAsync()).Single(t => t.FileType == fileType);
        await db.InTransactionAsync(async () =>
        {
            await repo.UpsertTypeAsync(me.TenantId, fileType, clean, me.UserId);
            await audit.WriteAsync("UPDATE_TYPE", "est.EstimateTypeConfig", 0, before, new { fileType, clean });
        });
        return await TypeListAsync();
    }

    public async Task<PagedResult<EstimateFileListItem>> ListAsync(EstimateFileQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Estimate.BoqView);
        if (q.FileType is not null && !Types.ContainsKey(q.FileType)) throw ValidationException.For("fileType", "Loại hồ sơ không hợp lệ.");
        if (q.Status is not (null or "ACTIVE" or "ARCHIVED")) throw ValidationException.For("status", "Trạng thái không hợp lệ.");
        var scope = await authz.GetProjectScopeAsync(Permissions.Estimate.BoqView);
        var includeTender = await authz.HasPermissionAsync(Permissions.Tender.View);
        return await repo.ListAsync(me.TenantId, me.CompanyId, q, scope, includeTender, me.UserId);
    }

    public async Task<EstimateFileDetail> GetAsync(long id)
    {
        var head = await AccessAsync(id, Permissions.Estimate.BoqView);
        return (await repo.GetAsync(me.TenantId, me.CompanyId, head.Id))!;
    }

    /// <summary>Creates the dossier and its first variant "A" (version 1, empty draft) in one transaction.</summary>
    public async Task<EstimateFileDetail> CreateAsync(EstimateFileInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Estimate.BoqManage);
        if (!Types.TryGetValue(input.FileType ?? "", out var type)) throw ValidationException.For("fileType", "Loại hồ sơ không hợp lệ.");
        var config = (await TypeListAsync()).Single(t => t.FileType == input.FileType);
        if (!config.IsEnabled) throw new BusinessRuleException("FILE_TYPE_DISABLED", $"Loại hồ sơ “{config.DisplayName}” đang tắt – quản trị bật trong cấu hình loại hồ sơ.");
        if (input.ProjectId is null == input.TenderPackageId is null) throw ValidationException.For("projectId", "Hồ sơ thuộc đúng một dự án hoặc một gói thầu.");
        if (input.FileType == "TENDER" && input.TenderPackageId is null) throw ValidationException.For("tenderPackageId", "Hồ sơ dự thầu phải gắn với gói thầu.");
        if (input.FileType != "TENDER" && input.ProjectId is null) throw ValidationException.For("projectId", "Loại hồ sơ này phải thuộc một dự án.");
        await estimates.EnsureOwnerAccessAsync(input.ProjectId, input.TenderPackageId, Permissions.Estimate.BoqManage);
        var clean = await CleanAsync(input);
        var decimals = input.QuantityDecimals ?? 3;
        if (decimals is < 0 or > 6) throw ValidationException.For("quantityDecimals", "Số chữ số thập phân của khối lượng từ 0 đến 6.");
        var currencyId = await boqs.FindCurrencyIdAsync((input.CurrencyCode ?? "VND").ToUpperInvariant()) ?? throw ValidationException.For("currencyCode", "Tiền tệ không hợp lệ.");
        var variantName = AdminService.Optional(input.FirstVariantName, "firstVariantName", 150) ?? "Phương án A";
        var id = await db.InTransactionAsync(async () =>
        {
            var fileNo = await numbering.NextAsync("ESTFILE", "HSDT");
            var fileId = await repo.InsertAsync(me.TenantId, me.CompanyId, fileNo, clean, currencyId, me.UserId);
            var boqNo = await numbering.NextAsync("BOQ", "BOQ");
            var boqId = await boqs.InsertAsync(me.TenantId, me.CompanyId, boqNo, 1, null,
                new BoqInput(clean.FileName, type.BoqType, clean.ProjectId, clean.TenderPackageId, input.CurrencyCode ?? "VND"), currencyId, me.UserId,
                new BoqLink(fileId, "A", variantName, null, decimals));
            await audit.WriteAsync("CREATE", "est.EstimateFile", fileId, null, new { fileNo, clean, boqId, boqNo });
            return fileId;
        });
        return (await repo.GetAsync(me.TenantId, me.CompanyId, id))!;
    }

    /// <summary>Edits the dossier information. Type, project and tender package cannot change (the versions belong to them).</summary>
    public async Task<EstimateFileDetail> UpdateAsync(long id, EstimateFileInput input)
    {
        var head = await AccessAsync(id, Permissions.Estimate.BoqManage);
        if (input.FileType != head.FileType || input.ProjectId != head.ProjectId || input.TenderPackageId != head.TenderPackageId)
            throw ValidationException.For("fileType", "Không đổi loại hồ sơ, dự án hoặc gói thầu của hồ sơ đã lập – lập hồ sơ mới.");
        var rv = PartnerService.ParseRowVersion(input.RowVersion);
        var clean = await CleanAsync(input);
        var before = await repo.GetAsync(me.TenantId, me.CompanyId, id);
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.UpdateAsync(id, clean, rv, me.UserId)) throw new ConflictException("Hồ sơ đã được người khác cập nhật. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("UPDATE", "est.EstimateFile", id, before! with { Versions = [] }, clean);
        });
        return (await repo.GetAsync(me.TenantId, me.CompanyId, id))!;
    }

    public async Task<EstimateFileDetail> SetArchivedAsync(long id, bool archived)
    {
        var head = await AccessAsync(id, Permissions.Estimate.BoqManage);
        var status = archived ? "ARCHIVED" : "ACTIVE";
        if (head.Status == status) throw new BusinessRuleException("INVALID_STATUS", archived ? "Hồ sơ đã lưu trữ." : "Hồ sơ đang sử dụng.");
        await db.InTransactionAsync(async () =>
        {
            await repo.SetStatusAsync(id, status, me.UserId);
            await audit.WriteAsync(archived ? "ARCHIVE" : "RESTORE", "est.EstimateFile", id, new { head.Status }, new { Status = status });
        });
        return (await repo.GetAsync(me.TenantId, me.CompanyId, id))!;
    }

    /// <summary>
    /// A new variant (version 1, draft). Copied from a version of the same dossier when <c>CopyFromBoqId</c> is given: lines, tree and takeoff are copied,
    /// the source stays unchanged and freely editable.
    /// </summary>
    public async Task<EstimateFileDetail> AddVariantAsync(long id, EstimateVariantInput input)
    {
        var head = await AccessAsync(id, Permissions.Estimate.BoqManage);
        if (head.Status != "ACTIVE") throw new BusinessRuleException("FILE_ARCHIVED", "Hồ sơ đã lưu trữ – khôi phục trước khi thêm phương án.");
        var config = (await TypeListAsync()).Single(t => t.FileType == head.FileType);
        var code = CleanVariant(input.VariantCode);
        var name = AdminService.Optional(input.VariantName, "variantName", 150);
        var detail = (await repo.GetAsync(me.TenantId, me.CompanyId, id))!;
        if (!config.AllowVariants && detail.Versions.Count > 0) throw new BusinessRuleException("VARIANTS_DISABLED", "Loại hồ sơ này chỉ có một phương án.");
        if (await repo.VariantTakenAsync(id, code)) throw ValidationException.For("variantCode", $"Phương án {code} đã có trong hồ sơ.");
        var decimals = input.QuantityDecimals ?? 3;
        BoqHead? source = null;
        var fromContract = false;
        if (input.CopyFromBoqId is not null && input.FromContractBoqId is not null)
            throw ValidationException.For("fromContractBoqId", "Chọn sao chép từ phương án của hồ sơ hoặc từ dự toán hợp đồng, không chọn cả hai.");
        if (input.CopyFromBoqId is { } fromId)
        {
            source = await estimates.ViewableAsync(fromId);
            if (source.EstimateFileId != id) throw ValidationException.For("copyFromBoqId", "Chỉ sao chép từ một phiên bản của chính hồ sơ này.");
            decimals = input.QuantityDecimals ?? source.QuantityDecimals;
        }
        if (input.FromContractBoqId is { } contractId)
        {
            if (head.FileType != "INTERNAL") throw ValidationException.For("fromContractBoqId", "Chỉ dự toán thi công nội bộ lập từ dự toán hợp đồng.");
            source = await estimates.ViewableAsync(contractId);
            if (source.BoqType != "CONTRACT") throw ValidationException.For("fromContractBoqId", "BOQ chọn không phải dự toán hợp đồng.");
            if (source.ProjectId != head.ProjectId) throw ValidationException.For("fromContractBoqId", "Dự toán hợp đồng phải cùng dự án với hồ sơ.");
            if (source.CurrencyId != head.CurrencyId) throw ValidationException.For("fromContractBoqId", "Dự toán hợp đồng phải cùng loại tiền với hồ sơ.");
            decimals = input.QuantityDecimals ?? source.QuantityDecimals;
            fromContract = true;
        }
        if (decimals is < 0 or > 6) throw ValidationException.For("quantityDecimals", "Số chữ số thập phân của khối lượng từ 0 đến 6.");
        var boqId = await db.InTransactionAsync(async () =>
        {
            var boqNo = await numbering.NextAsync("BOQ", "BOQ");
            var newId = await boqs.InsertAsync(me.TenantId, me.CompanyId, boqNo, 1, null,
                new BoqInput(detail.FileName, Types[head.FileType].BoqType, head.ProjectId, head.TenderPackageId, head.CurrencyCode), head.CurrencyId, me.UserId,
                new BoqLink(id, code, name, source is null ? null
                    : fromContract ? $"Lập từ dự toán hợp đồng {source.BoqNo} v{source.VersionNo}" : $"Sao chép từ phương án {source.VariantCode} v{source.VersionNo}",
                    decimals));
            var copied = 0L;
            if (source is not null)
            {
                copied = await boqs.CopyItemsAsync(me.TenantId, source.Id, newId, me.UserId, keepSource: fromContract);
                if (fromContract) await internals.SetContractOriginAsync(newId, source.Id);
                await boqs.RecalculateAsync(newId);
            }
            await audit.WriteAsync(fromContract ? "ADD_VARIANT_FROM_CONTRACT" : "ADD_VARIANT", "est.EstimateFile", id, null,
                new { boqId = newId, boqNo, code, name, from = source?.Id, copied });
            return newId;
        });
        _ = boqId;
        return (await repo.GetAsync(me.TenantId, me.CompanyId, id))!;
    }

    /// <summary>Contract estimate versions of the dossier's project (same currency) an INTERNAL variant can be taken from.</summary>
    public async Task<IReadOnlyList<ContractSourceDto>> ContractSourcesAsync(long id)
    {
        var head = await AccessAsync(id, Permissions.Estimate.BoqView);
        if (head.FileType != "INTERNAL" || head.ProjectId is not { } projectId) return [];
        return await internals.ContractSourcesAsync(me.TenantId, me.CompanyId, projectId, head.CurrencyId);
    }

    /// <summary>Optional: brings an existing BOQ chain into the dossier as a variant. Only the dossier link of the BOQs is set; no line or figure changes.</summary>
    public async Task<EstimateFileDetail> AttachAsync(long id, EstimateAttachInput input)
    {
        var head = await AccessAsync(id, Permissions.Estimate.BoqManage);
        if (head.Status != "ACTIVE") throw new BusinessRuleException("FILE_ARCHIVED", "Hồ sơ đã lưu trữ.");
        var boq = await estimates.ViewableAsync(input.BoqId);
        await authz.EnsurePermissionAsync(Permissions.Estimate.BoqManage);
        var code = CleanVariant(input.VariantCode);
        var name = AdminService.Optional(input.VariantName, "variantName", 150);
        var chain = await repo.ChainAsync(me.CompanyId, boq.Id);
        if (chain.Any(c => c.EstimateFileId is not null)) throw new BusinessRuleException("BOQ_IN_FILE", "BOQ này đã thuộc một hồ sơ dự toán.");
        if (chain.Any(c => c.BoqType != Types[head.FileType].BoqType))
            throw new BusinessRuleException("BOQ_TYPE_MISMATCH", "Loại BOQ không khớp loại hồ sơ.");
        if (chain.Any(c => c.ProjectId != head.ProjectId || c.TenderPackageId != head.TenderPackageId || c.CurrencyId != head.CurrencyId))
            throw new BusinessRuleException("BOQ_OWNER_MISMATCH", "BOQ phải cùng dự án / gói thầu và cùng loại tiền với hồ sơ.");
        if (await repo.VariantTakenAsync(id, code)) throw ValidationException.For("variantCode", $"Phương án {code} đã có trong hồ sơ.");
        await db.InTransactionAsync(async () =>
        {
            await repo.AttachChainAsync(chain.Select(c => c.Id).ToList(), id, code, name, me.UserId);
            await audit.WriteAsync("ATTACH_BOQ", "est.EstimateFile", id, null, new { boqNo = chain[0].BoqNo, versions = chain.Select(c => c.Id), code, name });
        });
        return (await repo.GetAsync(me.TenantId, me.CompanyId, id))!;
    }

    // ------------------------------------------------------------ helpers
    private async Task<IReadOnlyList<EstimateTypeDto>> TypeListAsync()
    {
        var rows = (await repo.TypeRowsAsync(me.TenantId)).ToDictionary(r => r.FileType);
        return Types.Select(t => rows.TryGetValue(t.Key, out var r)
                ? new EstimateTypeDto(t.Key, t.Value.BoqType, r.IsEnabled, r.DisplayName ?? t.Value.Name, t.Value.Name, r.Description, r.ShowTakeoff, r.AllowVariants, true)
                : new EstimateTypeDto(t.Key, t.Value.BoqType, t.Value.Enabled, t.Value.Name, t.Value.Name, null, true, true, false))
            .ToList();
    }

    private async Task<EstimateFileHead> AccessAsync(long id, string permission)
    {
        await authz.EnsurePermissionAsync(permission);
        var head = await repo.HeadAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Hồ sơ dự toán", id);
        try { await estimates.EnsureOwnerAccessAsync(head.ProjectId, head.TenderPackageId, permission); }
        catch (NotFoundException) { throw new NotFoundException("Hồ sơ dự toán", id); }
        return head;
    }

    private static string CleanVariant(string? code)
    {
        var c = (code ?? "").Trim().ToUpperInvariant();
        if (!VariantPattern.IsMatch(c)) throw ValidationException.For("variantCode", "Mã phương án 1–10 ký tự: chữ in hoa, số, '-' hoặc '_' (ví dụ A, B, PA2).");
        return c;
    }

    private async Task<EstimateFileInput> CleanAsync(EstimateFileInput i)
    {
        var clean = i with
        {
            FileName = AdminService.Required(i.FileName, "fileName", 255),
            WorkItemName = AdminService.Optional(i.WorkItemName, "workItemName", 255), InvestorName = AdminService.Optional(i.InvestorName, "investorName", 255),
            Location = AdminService.Optional(i.Location, "location", 500), FundingSource = AdminService.Optional(i.FundingSource, "fundingSource", 255),
            WorkType = AdminService.Optional(i.WorkType, "workType", 100), WorkGrade = AdminService.Optional(i.WorkGrade, "workGrade", 50),
            PreparedBy = AdminService.Optional(i.PreparedBy, "preparedBy", 150), CheckedBy = AdminService.Optional(i.CheckedBy, "checkedBy", 150),
            Description = AdminService.Optional(i.Description, "description", 2000),
        };
        if (clean.InvestorPartnerId is { } p && !await repo.PartnerExistsAsync(me.TenantId, p)) throw ValidationException.For("investorPartnerId", "Chủ đầu tư không tồn tại.");
        if (clean.ApproverUserId is { } u && !await repo.ActiveUserAsync(me.TenantId, u)) throw ValidationException.For("approverUserId", "Người duyệt không hợp lệ.");
        if (clean.PreparedDate is { } d && (d.Year < 1990 || d > DateOnly.FromDateTime(DateTime.UtcNow).AddYears(1)))
            throw ValidationException.For("preparedDate", "Ngày lập không hợp lệ.");
        return clean;
    }
}
