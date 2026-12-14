using Conbase.Application.Abstractions;
using Conbase.Application.Documents;
using Conbase.Infrastructure.Data;
using Conbase.Infrastructure.Services;
using Conbase.Shared;

namespace Conbase.Infrastructure.Repositories;

public sealed class DocumentRepository(IDbSession db) : RepositoryBase(db), IDocumentRepository
{
    private static readonly Dictionary<string, string> Sorts = new()
    {
        ["documentNo"] = "d.DocumentNo", ["title"] = "d.Title", ["category"] = "d.Category", ["updatedAt"] = "COALESCE(d.UpdatedAt, d.CreatedAt)",
    };

    /// <summary>Whitelisted entity → physical table (all tables have Id + TenantId). Never built from user input.</summary>
    private static readonly Dictionary<string, string> EntityTables = new()
    {
        ["prj.Project"] = "prj.Project", ["core.Partner"] = "core.Partner", ["ctr.Contract"] = "ctr.Contract", ["tnd.TenderPackage"] = "tnd.TenderPackage",
        ["pur.PurchaseOrder"] = "pur.PurchaseOrder", ["pur.Rfq"] = "pur.Rfq", ["acp.Acceptance"] = "acp.Acceptance", ["acp.PaymentClaim"] = "acp.PaymentClaim",
        ["ops.SiteDiary"] = "ops.SiteDiary", ["ops.Incident"] = "ops.Incident", ["ops.FieldIssue"] = "ops.FieldIssue",
    };

    public async Task<PagedResult<DocumentListItem>> ListAsync(long tenantId, long companyId, DocumentQuery q, ProjectScope scope, long userId, bool canSeeRestricted)
    {
        var where = $"""
            d.TenantId = @tenantId AND d.CompanyId = @companyId AND d.IsDeleted = 0
            AND (@search IS NULL OR d.Title LIKE @search OR d.DocumentNo LIKE @search OR d.Tags LIKE @search)
            AND (@category IS NULL OR d.Category = @category) AND (@projectId IS NULL OR d.ProjectId = @projectId) AND (@partnerId IS NULL OR d.PartnerId = @partnerId)
            AND (@entityName IS NULL OR EXISTS (SELECT 1 FROM doc.DocumentLink l WHERE l.DocumentId = d.Id AND l.EntityName = @entityName AND l.EntityId = @entityId))
            AND (d.ProjectId IS NULL OR EXISTS (SELECT 1 FROM prj.Project p WHERE p.Id = d.ProjectId AND {ScopeSql.ProjectPredicate}))
            AND (d.Confidentiality <> N'RESTRICTED' OR @canSeeRestricted = 1 OR d.CreatedBy = @ScopeUserId
                 OR EXISTS (SELECT 1 FROM doc.DocumentAccess a WHERE a.DocumentId = d.Id AND a.UserId = @ScopeUserId))
            """;
        var p = ScopeSql.Params(scope, userId, new
        {
            tenantId, companyId, search = Like(q.Search), category = q.Category, projectId = q.ProjectId, partnerId = q.PartnerId,
            entityName = q.EntityName, entityId = q.EntityId, canSeeRestricted, q.Offset, q.PageSize,
        });
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) FROM doc.Document d WHERE {where}", p);
        var order = q.Sort is null || !Sorts.ContainsKey(q.Sort) ? "COALESCE(d.UpdatedAt, d.CreatedAt) DESC" : q.ResolveSort(Sorts, "d.Id");
        var items = await QueryAsync<DocumentListItem>($"""
            SELECT d.Id, d.DocumentNo, d.Title, d.Category, d.ProjectId, pr.ProjectName, d.PartnerId, d.CurrentVersionNo, d.Confidentiality,
                   v.FileName, v.FileSize, v.ContentType, COALESCE(d.UpdatedAt, d.CreatedAt) AS UpdatedAt, u.FullName AS CreatedByName
            FROM doc.Document d
            LEFT JOIN prj.Project pr ON pr.Id = d.ProjectId
            LEFT JOIN doc.DocumentVersion v ON v.DocumentId = d.Id AND v.VersionNo = d.CurrentVersionNo
            LEFT JOIN core.AppUser u ON u.Id = d.CreatedBy
            WHERE {where} ORDER BY {order}, d.Id DESC
            OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<DocumentListItem>(items.ToList(), q.Page, q.PageSize, total);
    }

    private sealed record Row(long Id, string DocumentNo, string Title, string Category, long? FolderId, long? ProjectId, string? ProjectName, long? PartnerId,
        int CurrentVersionNo, string Confidentiality, string? Tags, string? Description, string Status, long? CreatedBy);

    public async Task<DocumentDetail?> GetAsync(long tenantId, long companyId, long id)
    {
        using var grid = await MultiAsync("""
            SELECT d.Id, d.DocumentNo, d.Title, d.Category, d.FolderId, d.ProjectId, p.ProjectName, d.PartnerId, d.CurrentVersionNo, d.Confidentiality,
                   d.Tags, d.Description, d.Status, d.CreatedBy
            FROM doc.Document d LEFT JOIN prj.Project p ON p.Id = d.ProjectId
            WHERE d.TenantId = @tenantId AND d.CompanyId = @companyId AND d.Id = @id AND d.IsDeleted = 0;
            SELECT v.Id, v.VersionNo, v.FileName, v.ContentType, v.FileSize, v.Sha256, v.ChangeNote, v.CreatedAt, u.FullName AS CreatedByName
            FROM doc.DocumentVersion v LEFT JOIN core.AppUser u ON u.Id = v.CreatedBy WHERE v.DocumentId = @id ORDER BY v.VersionNo DESC;
            SELECT EntityName, EntityId, Purpose FROM doc.DocumentLink WHERE DocumentId = @id ORDER BY Id;
            """, new { tenantId, companyId, id });
        var r = await grid.ReadFirstOrDefaultAsync<Row>();
        if (r is null) return null;
        var versions = (await grid.ReadAsync<VersionDto>()).ToList();
        var links = (await grid.ReadAsync<LinkDto>()).ToList();
        return new DocumentDetail(r.Id, r.DocumentNo, r.Title, r.Category, r.FolderId, r.ProjectId, r.ProjectName, r.PartnerId, r.CurrentVersionNo,
            r.Confidentiality, r.Tags, r.Description, r.Status, r.CreatedBy, versions, links);
    }

    public Task<long> InsertAsync(long tenantId, long companyId, string docNo, UploadMeta m, long userId) =>
        ScalarAsync<long>("""
            INSERT doc.Document(TenantId, CompanyId, DocumentNo, Title, Category, ProjectId, PartnerId, CurrentVersionNo, Confidentiality, Tags, Description, CreatedBy)
            OUTPUT inserted.Id VALUES (@tenantId, @companyId, @docNo, @Title, @Category, @ProjectId, @PartnerId, 1, @Confidentiality, @Tags, @Description, @userId)
            """, new { tenantId, companyId, docNo, m.Title, m.Category, m.ProjectId, m.PartnerId, m.Confidentiality, m.Tags, m.Description, userId });

    public Task InsertVersionAsync(long tenantId, long documentId, int versionNo, string fileName, string contentType, StoredFile file, string? note, long userId) =>
        ExecAsync("""
            INSERT doc.DocumentVersion(TenantId, DocumentId, VersionNo, FileName, ContentType, FileSize, StorageKey, Sha256, ChangeNote, CreatedBy)
            VALUES (@tenantId, @documentId, @versionNo, @fileName, @contentType, @Size, @StorageKey, @Sha256, @note, @userId)
            """, new { tenantId, documentId, versionNo, fileName, contentType, file.Size, file.StorageKey, file.Sha256, note, userId });

    public Task<int> BumpVersionAsync(long documentId, long userId) =>
        ScalarAsync<int>("UPDATE doc.Document SET CurrentVersionNo = CurrentVersionNo + 1, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId OUTPUT inserted.CurrentVersionNo WHERE Id = @documentId",
            new { documentId, userId });

    public Task InsertLinkAsync(long tenantId, long documentId, string entityName, long entityId, string? purpose, long userId) =>
        ExecAsync("INSERT doc.DocumentLink(TenantId, DocumentId, EntityName, EntityId, Purpose, CreatedBy) VALUES (@tenantId, @documentId, @entityName, @entityId, @purpose, @userId)",
            new { tenantId, documentId, entityName, entityId, purpose, userId });

    public Task<VersionDto?> GetVersionAsync(long tenantId, long documentId, int versionNo) =>
        FirstAsync<VersionDto>("""
            SELECT v.Id, v.VersionNo, v.FileName, v.ContentType, v.FileSize, v.Sha256, v.ChangeNote, v.CreatedAt, u.FullName AS CreatedByName
            FROM doc.DocumentVersion v LEFT JOIN core.AppUser u ON u.Id = v.CreatedBy
            WHERE v.TenantId = @tenantId AND v.DocumentId = @documentId AND v.VersionNo = @versionNo
            """, new { tenantId, documentId, versionNo });

    public Task<string?> GetStorageKeyAsync(long versionId) => FirstAsync<string?>("SELECT StorageKey FROM doc.DocumentVersion WHERE Id = @versionId", new { versionId });

    public async Task<bool> HasExplicitAccessAsync(long documentId, long userId) =>
        await ScalarAsync<int>("""
            SELECT COUNT(*) FROM doc.DocumentAccess a WHERE a.DocumentId = @documentId
              AND (a.UserId = @userId OR a.RoleId IN (
                    SELECT ra.RoleId FROM core.RoleAssignment ra JOIN core.Role r ON r.Id = ra.RoleId AND r.IsDeleted = 0
                    WHERE ra.UserId = @userId AND ra.IsDeleted = 0 AND ra.TenantId = a.TenantId
                      AND (ra.ValidFrom IS NULL OR ra.ValidFrom <= CAST(sysutcdatetime() AS date))
                      AND (ra.ValidTo IS NULL OR ra.ValidTo >= CAST(sysutcdatetime() AS date))))
            """, new { documentId, userId }) > 0;

    public async Task<EntityOwner?> GetEntityOwnerAsync(long tenantId, string entityName, long entityId)
    {
        if (!EntityTables.TryGetValue(entityName, out var table)) return null;
        // owning company / project of the target record (projects own themselves; partners are tenant-wide master data)
        var cols = entityName switch
        {
            "core.Partner" => "CAST(NULL AS bigint) AS CompanyId, CAST(NULL AS bigint) AS ProjectId",
            "prj.Project" => "CompanyId, Id AS ProjectId",
            _ => "CompanyId, ProjectId",
        };
        return await FirstAsync<EntityOwner>($"SELECT {cols} FROM {table} WHERE TenantId = @tenantId AND Id = @entityId AND IsDeleted = 0", new { tenantId, entityId });
    }

    public async Task<bool> PartnerExistsAsync(long tenantId, long partnerId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM core.Partner WHERE TenantId = @tenantId AND Id = @partnerId AND IsDeleted = 0", new { tenantId, partnerId }) > 0;

    public Task<long?> PortalCompanyIdAsync(long tenantId, long userId) =>
        FirstAsync<long?>("""
            SELECT COALESCE((SELECT u.DefaultCompanyId FROM core.AppUser u WHERE u.Id = @userId AND u.TenantId = @tenantId),
                            (SELECT MIN(c.Id) FROM core.Company c WHERE c.TenantId = @tenantId))
            """, new { tenantId, userId });

    private const string PortalFileSelect = """
        SELECT d.Id, d.DocumentNo, d.Title, d.Category, v.FileName, v.ContentType, v.FileSize, d.CreatedAt, u.FullName AS CreatedByName
        FROM doc.Document d JOIN doc.DocumentVersion v ON v.DocumentId = d.Id AND v.VersionNo = 1 JOIN core.AppUser u ON u.Id = d.CreatedBy
        WHERE d.TenantId = @tenantId AND d.PartnerId = @partnerId AND d.IsDeleted = 0 AND u.PartnerId = @partnerId AND u.UserType <> N'INTERNAL'
        """;

    public async Task<PagedResult<PortalFileDto>> PortalListAsync(long tenantId, long partnerId, ListQuery q)
    {
        var p = new { tenantId, partnerId, search = Like(q.Search), q.Offset, q.PageSize };
        var filter = "AND (@search IS NULL OR d.Title LIKE @search OR v.FileName LIKE @search)";
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) FROM ({PortalFileSelect} {filter}) x", p);
        var items = await QueryAsync<PortalFileDto>($"{PortalFileSelect} {filter} ORDER BY d.CreatedAt DESC, d.Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY", p);
        return new PagedResult<PortalFileDto>(items.ToList(), q.Page, q.PageSize, total);
    }

    public Task<PortalFileDto?> PortalGetAsync(long tenantId, long partnerId, long documentId) =>
        FirstAsync<PortalFileDto?>($"{PortalFileSelect} AND d.Id = @documentId", new { tenantId, partnerId, documentId });
}
