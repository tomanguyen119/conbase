using System.Text.Json;
using Conbase.Application.Abstractions;
using Conbase.Application.Estimates;
using Conbase.Infrastructure.Data;
using Conbase.Infrastructure.Services;
using Conbase.Shared;

namespace Conbase.Infrastructure.Repositories;

public sealed class EstimateFileRepository(IDbSession db) : RepositoryBase(db), IEstimateFileRepository
{
    private static readonly Dictionary<string, string> Sorts = new()
    {
        ["fileNo"] = "f.FileNo", ["fileName"] = "f.FileName", ["fileType"] = "f.FileType", ["createdAt"] = "f.CreatedAt", ["status"] = "f.Status",
    };

    public async Task<IReadOnlyList<EstimateTypeRow>> TypeRowsAsync(long tenantId) =>
        (await QueryAsync<EstimateTypeRow>("""
            SELECT FileType, IsEnabled, DisplayName, Description, ShowTakeoff, AllowVariants FROM est.EstimateTypeConfig WHERE TenantId = @tenantId
            """, new { tenantId })).ToList();

    public Task UpsertTypeAsync(long tenantId, string fileType, EstimateTypeInput i, long userId) =>
        ExecAsync("""
            MERGE est.EstimateTypeConfig WITH (HOLDLOCK) AS t
            USING (SELECT @tenantId AS TenantId, @fileType AS FileType) AS s ON t.TenantId = s.TenantId AND t.FileType = s.FileType
            WHEN MATCHED THEN UPDATE SET IsEnabled = @IsEnabled, DisplayName = @DisplayName, Description = @Description, ShowTakeoff = @ShowTakeoff,
                AllowVariants = @AllowVariants, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHEN NOT MATCHED THEN INSERT (TenantId, FileType, IsEnabled, DisplayName, Description, ShowTakeoff, AllowVariants, CreatedBy)
                VALUES (@tenantId, @fileType, @IsEnabled, @DisplayName, @Description, @ShowTakeoff, @AllowVariants, @userId);
            """, new { tenantId, fileType, i.IsEnabled, i.DisplayName, i.Description, i.ShowTakeoff, i.AllowVariants, userId });

    public async Task<PagedResult<EstimateFileListItem>> ListAsync(long tenantId, long companyId, EstimateFileQuery q, ProjectScope scope, bool includeTender, long userId)
    {
        var where = $"""
            f.TenantId = @tenantId AND f.CompanyId = @companyId AND f.IsDeleted = 0
            AND (@projectId IS NULL OR f.ProjectId = @projectId) AND (@tenderId IS NULL OR f.TenderPackageId = @tenderId)
            AND (@status IS NULL OR f.Status = @status) AND (@fileType IS NULL OR f.FileType = @fileType)
            AND (@search IS NULL OR f.FileNo LIKE @search OR f.FileName LIKE @search OR f.WorkItemName LIKE @search OR p.ProjectCode LIKE @search
                 OR p.ProjectName LIKE @search OR t.PackageCode LIKE @search OR t.PackageName LIKE @search)
            AND ((f.ProjectId IS NOT NULL AND {ScopeSql.ProjectPredicate}) OR (f.TenderPackageId IS NOT NULL AND @includeTender = 1))
            """;
        const string from = """
            FROM est.EstimateFile f JOIN core.Currency cu ON cu.Id = f.CurrencyId
            LEFT JOIN prj.Project p ON p.Id = f.ProjectId LEFT JOIN tnd.TenderPackage t ON t.Id = f.TenderPackageId
            LEFT JOIN core.AppUser u ON u.Id = f.CreatedBy
            """;
        var p = ScopeSql.Params(scope, userId, new
        {
            tenantId, companyId, projectId = q.ProjectId, tenderId = q.TenderPackageId, status = q.Status, fileType = q.FileType, search = Like(q.Search),
            includeTender, q.Offset, q.PageSize,
        });
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) {from} WHERE {where}", p);
        var order = q.Sort is null || !Sorts.ContainsKey(q.Sort) ? "f.CreatedAt DESC" : q.ResolveSort(Sorts, "f.Id");
        // CurrentTotal: the latest non-superseded version of variant A (or of the first variant)
        var items = await QueryAsync<EstimateFileListItem>($"""
            SELECT f.Id, f.FileNo, f.FileName, f.FileType, f.ProjectId, p.ProjectCode, p.ProjectName, f.TenderPackageId, t.PackageCode, t.PackageName, f.Status,
                   (SELECT COUNT(DISTINCT b.VariantCode) FROM est.Boq b WHERE b.EstimateFileId = f.Id AND b.IsDeleted = 0) AS Variants,
                   (SELECT COUNT(*) FROM est.Boq b WHERE b.EstimateFileId = f.Id AND b.IsDeleted = 0) AS Versions,
                   (SELECT TOP 1 b.TotalAmount FROM est.Boq b WHERE b.EstimateFileId = f.Id AND b.IsDeleted = 0 AND b.Status <> N'SUPERSEDED'
                    ORDER BY b.VariantCode, b.VersionNo DESC) AS CurrentTotal,
                   cu.CurrencyCode, f.CreatedAt, u.FullName AS CreatedByName
            {from} WHERE {where} ORDER BY {order}, f.Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<EstimateFileListItem>(items.ToList(), q.Page, q.PageSize, total);
    }

    public Task<EstimateFileHead?> HeadAsync(long tenantId, long companyId, long id) =>
        FirstAsync<EstimateFileHead?>("""
            SELECT f.Id, f.FileNo, f.FileName, f.FileType, f.ProjectId, f.TenderPackageId, f.CurrencyId, cu.CurrencyCode, f.Status
            FROM est.EstimateFile f JOIN core.Currency cu ON cu.Id = f.CurrencyId
            WHERE f.TenantId = @tenantId AND f.CompanyId = @companyId AND f.Id = @id AND f.IsDeleted = 0
            """, new { tenantId, companyId, id });

    private sealed record Row(long Id, string FileNo, string FileName, string FileType, long? ProjectId, string? ProjectCode, string? ProjectName,
        long? TenderPackageId, string? PackageCode, string? PackageName, string? WorkItemName, long? InvestorPartnerId, string? InvestorPartnerName,
        string? InvestorName, string? Location, string? FundingSource, string? WorkType, string? WorkGrade, string CurrencyCode, string? PreparedBy,
        string? CheckedBy, long? ApproverUserId, string? ApproverName, DateOnly? PreparedDate, string? Description, string Status, string RowVersion,
        long? CreatedBy, DateTime CreatedAt);

    public async Task<EstimateFileDetail?> GetAsync(long tenantId, long companyId, long id)
    {
        using var g = await MultiAsync($"""
            SELECT f.Id, f.FileNo, f.FileName, f.FileType, f.ProjectId, p.ProjectCode, p.ProjectName, f.TenderPackageId, t.PackageCode, t.PackageName,
                   f.WorkItemName, f.InvestorPartnerId, pa.PartnerName AS InvestorPartnerName, f.InvestorName, f.Location, f.FundingSource, f.WorkType, f.WorkGrade,
                   cu.CurrencyCode, f.PreparedBy, f.CheckedBy, f.ApproverUserId, au.FullName AS ApproverName, f.PreparedDate, f.Description, f.Status,
                   {RowVersionB64("f.RowVersion")} AS RowVersion, f.CreatedBy, f.CreatedAt
            FROM est.EstimateFile f JOIN core.Currency cu ON cu.Id = f.CurrencyId
            LEFT JOIN prj.Project p ON p.Id = f.ProjectId LEFT JOIN tnd.TenderPackage t ON t.Id = f.TenderPackageId
            LEFT JOIN core.Partner pa ON pa.Id = f.InvestorPartnerId LEFT JOIN core.AppUser au ON au.Id = f.ApproverUserId
            WHERE f.TenantId = @tenantId AND f.CompanyId = @companyId AND f.Id = @id AND f.IsDeleted = 0;

            SELECT b.Id AS BoqId, b.BoqNo, b.VariantCode, b.VariantName, b.VersionNo, b.Status, b.IsLocked, b.TotalAmount,
                   (SELECT COUNT(*) FROM est.BoqItem i WHERE i.BoqId = b.Id AND i.ItemType <> N'SECTION') AS Items, b.RevisionNote, b.SourceBoqId, b.CreatedAt,
                   u.FullName AS CreatedByName, b.ContentRevision
            FROM est.Boq b LEFT JOIN core.AppUser u ON u.Id = b.CreatedBy
            WHERE b.EstimateFileId = @id AND b.IsDeleted = 0 ORDER BY b.VariantCode, b.VersionNo DESC;
            """, new { tenantId, companyId, id });
        var r = await g.ReadFirstOrDefaultAsync<Row>();
        if (r is null) return null;
        var versions = (await g.ReadAsync<EstimateVersionDto>()).ToList();
        var boqType = EstimateFileService.Types.TryGetValue(r.FileType, out var t) ? t.BoqType : r.FileType;
        return new EstimateFileDetail(r.Id, r.FileNo, r.FileName, r.FileType, boqType, r.ProjectId, r.ProjectCode, r.ProjectName, r.TenderPackageId, r.PackageCode,
            r.PackageName, r.WorkItemName, r.InvestorPartnerId, r.InvestorPartnerName, r.InvestorName, r.Location, r.FundingSource, r.WorkType, r.WorkGrade,
            r.CurrencyCode, r.PreparedBy, r.CheckedBy, r.ApproverUserId, r.ApproverName, r.PreparedDate, r.Description, r.Status, r.RowVersion, r.CreatedBy,
            r.CreatedAt, versions);
    }

    public Task<long> InsertAsync(long tenantId, long companyId, string fileNo, EstimateFileInput i, long currencyId, long userId) =>
        ScalarAsync<long>("""
            INSERT est.EstimateFile(TenantId, CompanyId, FileNo, FileName, FileType, ProjectId, TenderPackageId, WorkItemName, InvestorPartnerId, InvestorName,
                Location, FundingSource, WorkType, WorkGrade, CurrencyId, PreparedBy, CheckedBy, ApproverUserId, PreparedDate, Description, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @companyId, @fileNo, @FileName, @FileType, @ProjectId, @TenderPackageId, @WorkItemName, @InvestorPartnerId, @InvestorName,
                @Location, @FundingSource, @WorkType, @WorkGrade, @currencyId, @PreparedBy, @CheckedBy, @ApproverUserId, @PreparedDate, @Description, @userId)
            """, new { tenantId, companyId, fileNo, i.FileName, i.FileType, i.ProjectId, i.TenderPackageId, i.WorkItemName, i.InvestorPartnerId, i.InvestorName,
                i.Location, i.FundingSource, i.WorkType, i.WorkGrade, currencyId, i.PreparedBy, i.CheckedBy, i.ApproverUserId, i.PreparedDate, i.Description, userId });

    public async Task<bool> UpdateAsync(long id, EstimateFileInput i, byte[] rowVersion, long userId) =>
        await ExecAsync("""
            UPDATE est.EstimateFile SET FileName = @FileName, WorkItemName = @WorkItemName, InvestorPartnerId = @InvestorPartnerId, InvestorName = @InvestorName,
                Location = @Location, FundingSource = @FundingSource, WorkType = @WorkType, WorkGrade = @WorkGrade, PreparedBy = @PreparedBy, CheckedBy = @CheckedBy,
                ApproverUserId = @ApproverUserId, PreparedDate = @PreparedDate, Description = @Description, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id AND IsDeleted = 0 AND RowVersion = @rowVersion
            """, new { id, i.FileName, i.WorkItemName, i.InvestorPartnerId, i.InvestorName, i.Location, i.FundingSource, i.WorkType, i.WorkGrade, i.PreparedBy,
                i.CheckedBy, i.ApproverUserId, i.PreparedDate, i.Description, rowVersion, userId }) == 1;

    public Task SetStatusAsync(long id, string status, long userId) =>
        ExecAsync("UPDATE est.EstimateFile SET Status = @status, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @id", new { id, status, userId });

    public async Task<bool> PartnerExistsAsync(long tenantId, long partnerId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM core.Partner WHERE TenantId = @tenantId AND Id = @partnerId AND IsDeleted = 0", new { tenantId, partnerId }) > 0;

    public async Task<bool> ActiveUserAsync(long tenantId, long userId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM core.AppUser WHERE TenantId = @tenantId AND Id = @userId AND IsDeleted = 0 AND Status = N'ACTIVE'",
            new { tenantId, userId }) > 0;

    public async Task<bool> VariantTakenAsync(long fileId, string variantCode) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM est.Boq WHERE EstimateFileId = @fileId AND VariantCode = @variantCode AND IsDeleted = 0",
            new { fileId, variantCode }) > 0;

    public async Task<IReadOnlyList<BoqChainRow>> ChainAsync(long companyId, long boqId) =>
        (await QueryAsync<BoqChainRow>("""
            SELECT c.Id, c.BoqNo, c.BoqType, c.ProjectId, c.TenderPackageId, c.EstimateFileId, c.CurrencyId, c.VersionNo, c.Status
            FROM est.Boq b JOIN est.Boq c ON c.CompanyId = b.CompanyId AND c.BoqNo = b.BoqNo AND c.IsDeleted = 0
            WHERE b.Id = @boqId AND b.CompanyId = @companyId ORDER BY c.VersionNo
            """, new { companyId, boqId })).ToList();

    public Task AttachChainAsync(IReadOnlyCollection<long> boqIds, long fileId, string variantCode, string? variantName, long userId) =>
        ExecAsync($"""
            UPDATE b SET EstimateFileId = @fileId, VariantCode = @variantCode, VariantName = @variantName, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            FROM est.Boq b JOIN {SqlCompat.OpenJson("@ids")} j ON CAST(j.value AS bigint) = b.Id WHERE b.EstimateFileId IS NULL
            """, new { fileId, variantCode, variantName, userId, ids = SqlCompat.ToJson(boqIds) });
}
