using Conbase.Application.Abstractions;
using Conbase.Application.ClientPortal;
using Conbase.Infrastructure.Data;
using Conbase.Shared;

namespace Conbase.Infrastructure.Repositories;

/// <summary>
/// Client portal data access. Every read for the client side names its columns explicitly and never touches cost, budget, margin, purchase,
/// supplier-price or tender tables; publication rows are always filtered by ProjectId (the caller has already checked the client's access to it).
/// </summary>
public sealed class ClientPortalRepository(IDbSession db) : RepositoryBase(db), IClientPortalRepository
{
    // ------------------------------------------------------------------ identity & access
    public Task<ClientIdentity?> ClientIdentityAsync(long tenantId, long userId) =>
        FirstAsync<ClientIdentity?>("""
            SELECT u.Id AS UserId, u.TenantId, p.Id AS PartnerId, p.PartnerName, u.FullName, u.UserName
            FROM core.AppUser u
            JOIN core.Partner p ON p.Id = u.PartnerId AND p.TenantId = u.TenantId AND p.IsDeleted = 0
            WHERE u.Id = @userId AND u.TenantId = @tenantId AND u.UserType = N'CLIENT' AND u.Status = N'ACTIVE' AND u.IsLocked = 0 AND u.IsDeleted = 0
            """, new { tenantId, userId });

    public async Task<IReadOnlyList<ClientAccess>> ClientAccessesAsync(long tenantId, long userId, long partnerId, DateOnly today) =>
        (await QueryAsync<ClientAccess>("""
            SELECT a.Id AS AccessId, p.Id AS ProjectId, p.CompanyId, p.ProjectCode, p.ProjectName, p.Location, p.Status AS ProjectStatus,
                   p.StartDate, p.PlannedEndDate, p.ActualEndDate, a.AccessRole, a.CanViewFinance,
                   s.ShowProgress, s.ShowMilestones, s.ShowAcceptances, s.ShowFinance, s.WelcomeNote
            FROM cpt.ProjectAccess a
            JOIN prj.Project p ON p.Id = a.ProjectId AND p.TenantId = a.TenantId AND p.IsDeleted = 0 AND p.Status <> N'CANCELLED'
                              AND p.InvestorPartnerId = a.PartnerId
            JOIN cpt.ProjectSetting s ON s.ProjectId = p.Id AND s.IsEnabled = 1
            WHERE a.TenantId = @tenantId AND a.UserId = @userId AND a.PartnerId = @partnerId AND a.Status = N'ACTIVE'
              AND (a.ValidFrom IS NULL OR a.ValidFrom <= @today) AND (a.ValidTo IS NULL OR a.ValidTo >= @today)
            ORDER BY p.ProjectName, p.Id
            """, new { tenantId, userId, partnerId, today })).ToList();

    public async Task<IReadOnlyList<(long ProjectId, int PendingApprovals, int OpenThreads)>> ClientCountsAsync(long tenantId, IReadOnlyList<long> projectIds) =>
        projectIds.Count == 0 ? [] : (await QueryAsync<(long, int, int)>("""
            SELECT p.Id,
                   (SELECT COUNT(*) FROM cpt.Approval x WHERE x.ProjectId = p.Id AND x.Status = N'PENDING'),
                   (SELECT COUNT(*) FROM cpt.Thread t WHERE t.ProjectId = p.Id AND t.Status <> N'CLOSED')
            FROM prj.Project p WHERE p.TenantId = @tenantId AND p.Id IN @projectIds
            """, new { tenantId, projectIds })).ToList();

    // ------------------------------------------------------------------ project read model (no ContractValue / BudgetAmount)
    public Task<PortalProjectRow?> ProjectAsync(long tenantId, long projectId) =>
        FirstAsync<PortalProjectRow?>("""
            SELECT p.Id, p.CompanyId, p.ProjectCode, p.ProjectName, p.Location, p.Status, p.StartDate, p.PlannedEndDate, p.ActualEndDate,
                   p.InvestorPartnerId, i.PartnerName AS InvestorName, p.ProgressPercent
            FROM prj.Project p LEFT JOIN core.Partner i ON i.Id = p.InvestorPartnerId
            WHERE p.Id = @projectId AND p.TenantId = @tenantId AND p.IsDeleted = 0
            """, new { tenantId, projectId });

    public async Task<IReadOnlyList<WbsPlanRow>> WbsAsync(long projectId) =>
        (await QueryAsync<WbsPlanRow>("""
            SELECT Id, ParentId, WbsCode, WbsName, Level, SortOrder, PlannedStart, PlannedEnd, ActualStart, ActualEnd, Weight, ProgressPercent, IsMilestone
            FROM prj.WbsItem WHERE ProjectId = @projectId ORDER BY SortOrder, WbsCode, Id
            """, new { projectId })).ToList();

    public async Task<IReadOnlyList<MilestoneRow>> MilestonesAsync(long projectId) =>
        (await QueryAsync<MilestoneRow>("""
            SELECT m.Id, m.MilestoneName, m.MilestoneType, m.PlannedDate, m.ActualDate, m.Status, w.WbsName,
                   c.Status AS ConfirmationStatus, c.ApprovalNo AS ConfirmationNo, CASE WHEN c.Status = N'APPROVED' THEN c.DecidedAt END AS ConfirmedAt
            FROM prj.Milestone m
            LEFT JOIN prj.WbsItem w ON w.Id = m.WbsItemId
            OUTER APPLY (SELECT TOP (1) a.Status, a.ApprovalNo, a.DecidedAt FROM cpt.Approval a
                         WHERE a.MilestoneId = m.Id AND a.ProjectId = m.ProjectId AND a.Status <> N'CANCELLED' ORDER BY a.Id DESC) c
            WHERE m.ProjectId = @projectId AND m.Status <> N'CANCELLED'
            ORDER BY m.PlannedDate, m.Id
            """, new { projectId })).ToList();

    public async Task<IReadOnlyList<AcceptanceRow>> InvestorAcceptancesAsync(long projectId, long investorPartnerId) =>
        (await QueryAsync<AcceptanceRow>("""
            SELECT a.Id, a.AcceptanceNo, a.AcceptanceDate, a.PeriodFrom, a.PeriodTo, a.Status, m.MilestoneName, c.ContractNo, a.TotalAmount
            FROM acp.Acceptance a
            JOIN ctr.Contract c ON c.Id = a.ContractId AND c.Direction = N'REVENUE' AND c.PartnerId = @investorPartnerId AND c.IsDeleted = 0
            LEFT JOIN prj.Milestone m ON m.Id = a.MilestoneId
            WHERE a.ProjectId = @projectId AND a.AcceptanceType = N'INVESTOR' AND a.IsInternal = 0 AND a.IsDeleted = 0
              AND a.Status IN (N'PENDING_APPROVAL', N'APPROVED', N'REJECTED')
            ORDER BY a.AcceptanceDate DESC, a.Id DESC
            """, new { projectId, investorPartnerId })).ToList();

    public async Task<IReadOnlyList<ContractRow>> RevenueContractsAsync(long projectId, long investorPartnerId) =>
        (await QueryAsync<ContractRow>("""
            SELECT c.Id, c.ContractNo, c.ContractName, c.SignedDate, c.EffectiveDate, c.ExpiryDate, c.OriginalValue, c.ApprovedVariationValue,
                   ISNULL(c.CurrentValue, c.OriginalValue + c.ApprovedVariationValue) AS CurrentValue, c.Status
            FROM ctr.Contract c
            WHERE c.ProjectId = @projectId AND c.Direction = N'REVENUE' AND c.PartnerId = @investorPartnerId AND c.IsDeleted = 0
              AND c.Status NOT IN (N'DRAFT', N'PENDING_APPROVAL', N'CANCELLED')
            ORDER BY c.SignedDate, c.Id
            """, new { projectId, investorPartnerId })).ToList();

    public async Task<IReadOnlyList<PaymentClaimRow>> ReceivableClaimsAsync(long projectId, long investorPartnerId) =>
        (await QueryAsync<PaymentClaimRow>("""
            SELECT pc.Id, pc.ClaimNo, c.ContractNo, pc.PeriodNo, pc.ClaimDate, pc.GrossAmount, pc.AdvanceRecovery, pc.RetentionAmount, pc.Deductions,
                   pc.VatAmount, pc.CertifiedAmount, pc.CertifiedDate, ISNULL(pc.NetAmount, 0) AS NetAmount, pc.Status,
                   ISNULL((SELECT SUM(r.Amount) FROM fin.Receivable r WHERE r.PaymentClaimId = pc.Id AND r.Status <> N'CANCELLED' AND r.IsDeleted = 0), 0) AS Invoiced,
                   ISNULL((SELECT SUM(r.ReceivedAmount) FROM fin.Receivable r WHERE r.PaymentClaimId = pc.Id AND r.Status <> N'CANCELLED' AND r.IsDeleted = 0), 0) AS Received
            FROM acp.PaymentClaim pc
            JOIN ctr.Contract c ON c.Id = pc.ContractId AND c.Direction = N'REVENUE' AND c.PartnerId = @investorPartnerId AND c.IsDeleted = 0
            WHERE pc.ProjectId = @projectId AND pc.Direction = N'RECEIVABLE' AND pc.IsDeleted = 0 AND pc.Status IN (N'SUBMITTED', N'CERTIFIED')
            ORDER BY pc.ClaimDate DESC, pc.Id DESC
            """, new { projectId, investorPartnerId })).ToList();

    public async Task<(decimal Invoiced, decimal Received, decimal Open)> ReceivableTotalsAsync(long projectId, long investorPartnerId)
    {
        var r = await FirstAsync<Totals>("""
            SELECT ISNULL(SUM(r.Amount), 0) AS Invoiced, ISNULL(SUM(r.ReceivedAmount), 0) AS Received,
                   ISNULL(SUM(r.Amount - r.ReceivedAmount), 0) AS OpenAmount
            FROM fin.Receivable r
            WHERE r.ProjectId = @projectId AND r.PartnerId = @investorPartnerId AND r.Status <> N'CANCELLED' AND r.IsDeleted = 0
            """, new { projectId, investorPartnerId });
        return r is null ? (0m, 0m, 0m) : (r.Invoiced, r.Received, r.OpenAmount);
    }

    private sealed record Totals(decimal Invoiced, decimal Received, decimal OpenAmount);

    // ------------------------------------------------------------------ publications (client view)
    public async Task<IReadOnlyList<PhotoDto>> PublishedPhotosAsync(long projectId, DateOnly? from, DateOnly? to) =>
        (await QueryAsync<PhotoDto>("""
            SELECT pb.Id AS PublicationId, pb.Title, sp.Caption, sp.TakenAt, w.WbsName, sp.Stage, pb.PublishedAt
            FROM cpt.Publication pb
            JOIN ops.SitePhoto sp ON sp.Id = pb.SitePhotoId AND sp.ProjectId = pb.ProjectId
            LEFT JOIN prj.WbsItem w ON w.Id = sp.WbsItemId
            WHERE pb.ProjectId = @projectId AND pb.ItemType = N'PHOTO' AND pb.Status = N'ACTIVE'
              AND (@from IS NULL OR CAST(COALESCE(sp.TakenAt, sp.CreatedAt) AS date) >= @from)
              AND (@to IS NULL OR CAST(COALESCE(sp.TakenAt, sp.CreatedAt) AS date) <= @to)
            ORDER BY COALESCE(sp.TakenAt, sp.CreatedAt) DESC, pb.Id DESC
            """, new { projectId, from, to })).ToList();

    public async Task<IReadOnlyList<IssueDto>> PublishedIssuesAsync(long projectId) =>
        (await QueryAsync<IssueDto>("""
            SELECT pb.Id AS PublicationId, fi.IssueNo, pb.Title, fi.IssueType, fi.Severity, fi.Status, fi.Location, fi.ObservedAt, fi.DueDate,
                   fi.ResolvedAt, pb.Note, pb.PublishedAt
            FROM cpt.Publication pb
            JOIN ops.FieldIssue fi ON fi.Id = pb.FieldIssueId AND fi.ProjectId = pb.ProjectId AND fi.IsDeleted = 0
            WHERE pb.ProjectId = @projectId AND pb.ItemType = N'FIELD_ISSUE' AND pb.Status = N'ACTIVE'
            ORDER BY CASE WHEN fi.Status IN (N'OPEN', N'IN_PROGRESS') THEN 0 ELSE 1 END, fi.ObservedAt DESC, pb.Id DESC
            """, new { projectId })).ToList();

    /// <summary>Documents stay visible only while their source is not confidential / restricted (a later reclassification hides them).</summary>
    private const string DocumentVisible = "d.IsDeleted = 0 AND d.ProjectId = pb.ProjectId AND d.Confidentiality IN (N'PUBLIC', N'INTERNAL')";

    private sealed record DocHead(long PublicationId, string DocumentNo, string Title, string Category, string Origin, string? Note, DateTime PublishedAt,
        string? PublishedByName);

    private sealed record VersionRow(long PublicationId, int VersionNo, string FileName, string ContentType, long FileSize, string? ChangeNote, string? Note,
        DateTime PublishedAt);

    private async Task<IReadOnlyList<ClientDocumentDto>> DocumentsAsync(string filter, object p)
    {
        var heads = (await QueryAsync<DocHead>($"""
            SELECT pb.Id AS PublicationId, d.DocumentNo, pb.Title, pb.Category, pb.Origin, pb.Note, pb.PublishedAt, u.FullName AS PublishedByName
            FROM cpt.Publication pb
            JOIN doc.Document d ON d.Id = pb.DocumentId AND {DocumentVisible}
            LEFT JOIN core.AppUser u ON u.Id = pb.PublishedBy
            WHERE pb.ProjectId = @projectId AND pb.ItemType = N'DOCUMENT' AND pb.Status = N'ACTIVE' {filter}
            ORDER BY pb.PublishedAt DESC, pb.Id DESC
            """, p)).ToList();
        if (heads.Count == 0) return [];
        var ids = heads.Select(h => h.PublicationId).ToList();
        var versions = (await QueryAsync<VersionRow>("""
            SELECT pv.PublicationId, pv.VersionNo, dv.FileName, dv.ContentType, dv.FileSize, dv.ChangeNote, pv.Note, pv.PublishedAt
            FROM cpt.PublicationVersion pv
            JOIN cpt.Publication pb ON pb.Id = pv.PublicationId
            JOIN doc.DocumentVersion dv ON dv.DocumentId = pb.DocumentId AND dv.VersionNo = pv.VersionNo
            WHERE pv.PublicationId IN @ids
            ORDER BY pv.VersionNo DESC
            """, new { ids })).ToLookup(v => v.PublicationId);
        return heads.Select(h => new ClientDocumentDto(h.PublicationId, h.DocumentNo, h.Title, h.Category, h.Origin, h.Note, h.PublishedAt, h.PublishedByName,
            versions[h.PublicationId].Select(v => new PublishedVersionDto(v.VersionNo, v.FileName, v.ContentType, v.FileSize, v.ChangeNote, v.Note, v.PublishedAt)).ToList()))
            .ToList();
    }

    public Task<IReadOnlyList<ClientDocumentDto>> PublishedDocumentsAsync(long projectId, string? category, string? search) =>
        DocumentsAsync("AND (@category IS NULL OR pb.Category = @category) AND (@search IS NULL OR pb.Title LIKE @search OR d.DocumentNo LIKE @search)",
            new { projectId, category, search = Like(search) });

    public async Task<ClientDocumentDto?> PublishedDocumentAsync(long projectId, long publicationId) =>
        (await DocumentsAsync("AND pb.Id = @publicationId", new { projectId, publicationId })).FirstOrDefault();

    public async Task<IReadOnlyList<BimPublicationDto>> PublishedModelsAsync(long projectId) =>
        (await QueryAsync<BimPublicationDto>("""
            SELECT pb.Id AS PublicationId, pb.Title, m.ModelName, m.Discipline, mv.VersionNo, mv.FileName, mv.FileSize, mv.IfcSchema, mv.ElementCount, pb.PublishedAt
            FROM cpt.Publication pb
            JOIN bim.Model m ON m.Id = pb.BimModelId AND m.ProjectId = pb.ProjectId
            JOIN bim.ModelVersion mv ON mv.Id = pb.BimVersionId AND mv.ModelId = m.Id AND mv.Status = N'READY'
            WHERE pb.ProjectId = @projectId AND pb.ItemType = N'BIM_MODEL' AND pb.Status = N'ACTIVE'
            ORDER BY pb.PublishedAt DESC, pb.Id DESC
            """, new { projectId })).ToList();

    private sealed record PubSource(string ItemType, long? DocumentId, long? PhotoDocumentId, long? BimDocumentId);
    private sealed record FileRow(long DocumentId, string FileName, string ContentType, string StorageKey);

    public async Task<(long DocumentId, string FileName, string ContentType, string StorageKey)?> PublishedFileAsync(long projectId, long publicationId, int? versionNo)
    {
        var src = await FirstAsync<PubSource>("""
            SELECT pb.ItemType, pb.DocumentId, sp.DocumentId AS PhotoDocumentId, mv.DocumentId AS BimDocumentId
            FROM cpt.Publication pb
            LEFT JOIN ops.SitePhoto sp ON sp.Id = pb.SitePhotoId AND sp.ProjectId = pb.ProjectId
            LEFT JOIN bim.ModelVersion mv ON mv.Id = pb.BimVersionId AND mv.Status = N'READY'
            WHERE pb.Id = @publicationId AND pb.ProjectId = @projectId AND pb.Status = N'ACTIVE'
            """, new { projectId, publicationId });
        if (src is null) return null;
        FileRow? f = src.ItemType switch
        {
            // Only versions the contractor published; the latest published one when none is asked for.
            "DOCUMENT" => await FirstAsync<FileRow>($"""
                SELECT dv.DocumentId, dv.FileName, dv.ContentType, dv.StorageKey
                FROM cpt.Publication pb
                JOIN doc.Document d ON d.Id = pb.DocumentId AND {DocumentVisible}
                JOIN cpt.PublicationVersion pv ON pv.PublicationId = pb.Id
                JOIN doc.DocumentVersion dv ON dv.DocumentId = d.Id AND dv.VersionNo = pv.VersionNo
                WHERE pb.Id = @publicationId AND (@versionNo IS NULL OR pv.VersionNo = @versionNo)
                ORDER BY pv.VersionNo DESC OFFSET 0 ROWS FETCH NEXT 1 ROWS ONLY
                """, new { publicationId, versionNo }),
            "PHOTO" when versionNo is null && src.PhotoDocumentId is { } docId => await CurrentFileAsync(docId),
            "BIM_MODEL" when versionNo is null && src.BimDocumentId is { } docId => await CurrentFileAsync(docId),
            _ => null,
        };
        return f is null ? null : (f.DocumentId, f.FileName, f.ContentType, f.StorageKey);
    }

    private Task<FileRow?> CurrentFileAsync(long documentId) =>
        FirstAsync<FileRow?>("""
            SELECT dv.DocumentId, dv.FileName, dv.ContentType, dv.StorageKey
            FROM doc.Document d JOIN doc.DocumentVersion dv ON dv.DocumentId = d.Id AND dv.VersionNo = d.CurrentVersionNo
            WHERE d.Id = @documentId AND d.IsDeleted = 0
            """, new { documentId });

    // ------------------------------------------------------------------ publications (contractor view)
    private const string PublicationSelect = """
        SELECT pb.Id, pb.ItemType, pb.Origin, pb.Category, pb.Title, pb.Note, pb.Status,
               COALESCE(pb.DocumentId, pb.SitePhotoId, pb.FieldIssueId, pb.BimModelId) AS SourceId,
               COALESCE(d.DocumentNo, fi.IssueNo, m.ModelCode) AS SourceNo,
               (SELECT MAX(pv.VersionNo) FROM cpt.PublicationVersion pv WHERE pv.PublicationId = pb.Id) AS LatestVersionNo,
               d.CurrentVersionNo AS SourceCurrentVersion, pb.PublishedAt, u.FullName AS PublishedByName, pb.WithdrawnAt, pb.WithdrawReason
        FROM cpt.Publication pb
        LEFT JOIN doc.Document d ON d.Id = pb.DocumentId
        LEFT JOIN ops.FieldIssue fi ON fi.Id = pb.FieldIssueId
        LEFT JOIN bim.Model m ON m.Id = pb.BimModelId
        LEFT JOIN core.AppUser u ON u.Id = pb.PublishedBy
        WHERE pb.ProjectId = @projectId
        """;

    public async Task<PagedResult<PublicationListItem>> PublicationsAsync(long projectId, PublicationQuery q)
    {
        var p = new { projectId, q.ItemType, q.Status, search = Like(q.Search), q.Offset, q.PageSize };
        const string filter = """
            AND (@ItemType IS NULL OR pb.ItemType = @ItemType) AND (@Status IS NULL OR pb.Status = @Status)
            AND (@search IS NULL OR pb.Title LIKE @search OR d.DocumentNo LIKE @search OR fi.IssueNo LIKE @search)
            """;
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) FROM ({PublicationSelect} {filter}) x", p);
        var items = await QueryAsync<PublicationListItem>($"{PublicationSelect} {filter} ORDER BY pb.PublishedAt DESC, pb.Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY", p);
        return new PagedResult<PublicationListItem>(items.ToList(), q.Page, q.PageSize, total);
    }

    public Task<PublicationListItem?> PublicationAsync(long projectId, long id) =>
        FirstAsync<PublicationListItem?>($"{PublicationSelect} AND pb.Id = @id", new { projectId, id });

    private sealed record PubLock(long Id, string Status, string ItemType, long? DocumentId);

    public async Task<(long Id, string Status, string ItemType, long? DocumentId)?> PublicationForUpdateAsync(long projectId, long id)
    {
        var r = await FirstAsync<PubLock>(
            "SELECT Id, Status, ItemType, DocumentId FROM cpt.Publication WITH (UPDLOCK, ROWLOCK) WHERE Id = @id AND ProjectId = @projectId", new { projectId, id });
        return r is null ? null : (r.Id, r.Status, r.ItemType, r.DocumentId);
    }

    /// <summary>
    /// What may be published, per type. Documents: of this project, active, PUBLIC/INTERNAL only, never tender / supplier / subcontractor files,
    /// never a document of another partner than the investor and never one linked to tenders, purchasing, cost contracts, payable claims or
    /// subcontractor acceptances. Photos / issues / models: of this project (issues not cancelled, models with a processed current version).
    /// </summary>
    private static string Eligible(string itemType) => itemType switch
    {
        "DOCUMENT" => """
            SELECT d.Id AS SourceId, N'DOCUMENT' AS ItemType, d.DocumentNo + N' – ' + d.Title AS Label, d.Category AS Detail,
                   COALESCE(d.UpdatedAt, d.CreatedAt) AS Date, d.CurrentVersionNo AS CurrentVersion, d.Title, CAST(NULL AS bigint) AS BimVersionId
            FROM doc.Document d
            JOIN prj.Project p ON p.Id = d.ProjectId
            WHERE d.ProjectId = @projectId AND d.TenantId = @tenantId AND d.IsDeleted = 0 AND d.Status = N'ACTIVE'
              AND d.Confidentiality IN (N'PUBLIC', N'INTERNAL') AND d.Category NOT IN (N'TENDER', N'SUPPLIER', N'SUBCONTRACTOR')
              AND (d.PartnerId IS NULL OR d.PartnerId = p.InvestorPartnerId)
              AND NOT EXISTS (SELECT 1 FROM doc.DocumentLink l WHERE l.DocumentId = d.Id AND (
                    l.EntityName IN (N'tnd.TenderPackage', N'pur.PurchaseOrder', N'pur.Rfq')
                    OR (l.EntityName = N'core.Partner' AND l.EntityId <> p.InvestorPartnerId)
                    OR (l.EntityName = N'ctr.Contract' AND EXISTS (SELECT 1 FROM ctr.Contract c WHERE c.Id = l.EntityId AND c.Direction = N'COST'))
                    OR (l.EntityName = N'acp.PaymentClaim' AND EXISTS (SELECT 1 FROM acp.PaymentClaim c WHERE c.Id = l.EntityId AND c.Direction = N'PAYABLE'))
                    OR (l.EntityName = N'acp.Acceptance' AND EXISTS (SELECT 1 FROM acp.Acceptance c WHERE c.Id = l.EntityId
                                                                      AND (c.AcceptanceType <> N'INVESTOR' OR c.IsInternal = 1)))))
            """,
        "PHOTO" => """
            SELECT sp.Id AS SourceId, N'PHOTO' AS ItemType,
                   COALESCE(sp.Caption, N'Ảnh hiện trường ' + CONVERT(nvarchar(10), COALESCE(sp.TakenAt, sp.CreatedAt), 103)) AS Label,
                   w.WbsName AS Detail, COALESCE(sp.TakenAt, sp.CreatedAt) AS Date, CAST(NULL AS int) AS CurrentVersion,
                   COALESCE(sp.Caption, N'Ảnh hiện trường ' + CONVERT(nvarchar(10), COALESCE(sp.TakenAt, sp.CreatedAt), 103)) AS Title, CAST(NULL AS bigint) AS BimVersionId
            FROM ops.SitePhoto sp
            LEFT JOIN prj.WbsItem w ON w.Id = sp.WbsItemId
            WHERE sp.ProjectId = @projectId AND sp.TenantId = @tenantId
            """,
        "FIELD_ISSUE" => """
            SELECT fi.Id AS SourceId, N'FIELD_ISSUE' AS ItemType, fi.IssueNo + N' – ' + fi.Title AS Label, fi.Status AS Detail, fi.ObservedAt AS Date,
                   CAST(NULL AS int) AS CurrentVersion, fi.Title, CAST(NULL AS bigint) AS BimVersionId
            FROM ops.FieldIssue fi
            WHERE fi.ProjectId = @projectId AND fi.TenantId = @tenantId AND fi.IsDeleted = 0 AND fi.Status <> N'CANCELLED'
            """,
        "BIM_MODEL" => """
            SELECT m.Id AS SourceId, N'BIM_MODEL' AS ItemType, m.ModelCode + N' – ' + m.ModelName AS Label, m.Discipline AS Detail,
                   mv.CreatedAt AS Date, mv.VersionNo AS CurrentVersion, m.ModelName AS Title, mv.Id AS BimVersionId
            FROM bim.Model m
            JOIN bim.ModelVersion mv ON mv.Id = m.CurrentVersionId AND mv.Status = N'READY'
            WHERE m.ProjectId = @projectId AND m.TenantId = @tenantId AND m.Status = N'ACTIVE'
            """,
        _ => throw new ArgumentOutOfRangeException(nameof(itemType)),
    };

    private static string SourceColumn(string itemType) => itemType switch
    {
        "DOCUMENT" => "DocumentId",
        "PHOTO" => "SitePhotoId",
        "FIELD_ISSUE" => "FieldIssueId",
        "BIM_MODEL" => "BimModelId",
        _ => throw new ArgumentOutOfRangeException(nameof(itemType)),
    };

    public async Task<IReadOnlyList<CandidateDto>> CandidatesAsync(long tenantId, long projectId, string itemType, string? search) =>
        (await QueryAsync<CandidateDto>($"""
            SELECT TOP (200) e.SourceId, e.ItemType, e.Label, e.Detail, e.Date, e.CurrentVersion
            FROM ({Eligible(itemType)}) e
            WHERE NOT EXISTS (SELECT 1 FROM cpt.Publication pb WHERE pb.ProjectId = @projectId AND pb.Status = N'ACTIVE' AND pb.{SourceColumn(itemType)} = e.SourceId)
              AND (@search IS NULL OR e.Label LIKE @search)
            ORDER BY e.Date DESC, e.SourceId DESC
            """, new { tenantId, projectId, search = Like(search) })).ToList();

    private sealed record SourceRow(string Title, int? CurrentVersion, long? BimVersionId);

    public async Task<(string Title, int? CurrentVersion, long? BimVersionId, bool Exists)> SourceAsync(long tenantId, long projectId, string itemType, long sourceId)
    {
        var r = await FirstAsync<SourceRow>($"SELECT e.Title, e.CurrentVersion, e.BimVersionId FROM ({Eligible(itemType)}) e WHERE e.SourceId = @sourceId",
            new { tenantId, projectId, sourceId });
        return r is null ? ("", null, null, false) : (r.Title, r.CurrentVersion, r.BimVersionId, true);
    }

    public async Task<bool> SourcePublishedAsync(long projectId, string itemType, long sourceId) =>
        await ScalarAsync<int>($"SELECT COUNT(*) FROM cpt.Publication WHERE ProjectId = @projectId AND Status = N'ACTIVE' AND {SourceColumn(itemType)} = @sourceId",
            new { projectId, sourceId }) > 0;

    public Task<long> InsertPublicationAsync(long tenantId, long companyId, long projectId, string itemType, string origin, long sourceId, long? bimVersionId,
        string category, string title, string? note, long userId) =>
        ScalarAsync<long>($"""
            INSERT cpt.Publication(TenantId, CompanyId, ProjectId, ItemType, Origin, {SourceColumn(itemType)}, BimVersionId, Category, Title, Note, PublishedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @companyId, @projectId, @itemType, @origin, @sourceId, @bimVersionId, @category, @title, @note, @userId)
            """, new { tenantId, companyId, projectId, itemType, origin, sourceId, bimVersionId, category, title, note, userId });

    public Task InsertPublicationVersionAsync(long tenantId, long publicationId, int versionNo, string? note, long userId) =>
        ExecAsync("""
            INSERT cpt.PublicationVersion(TenantId, PublicationId, VersionNo, Note, PublishedBy) VALUES (@tenantId, @publicationId, @versionNo, @note, @userId);
            UPDATE cpt.Publication SET UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @publicationId;
            """, new { tenantId, publicationId, versionNo, note, userId });

    public Task<int?> LatestPublishedVersionAsync(long publicationId) =>
        ScalarAsync<int?>("SELECT MAX(VersionNo) FROM cpt.PublicationVersion WHERE PublicationId = @publicationId", new { publicationId });

    public Task WithdrawPublicationAsync(long id, string reason, long userId) =>
        ExecAsync("""
            UPDATE cpt.Publication SET Status = N'WITHDRAWN', WithdrawnAt = sysutcdatetime(), WithdrawnBy = @userId, WithdrawReason = @reason,
                   UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id AND Status = N'ACTIVE'
            """, new { id, reason, userId });

    // ------------------------------------------------------------------ reports
    private const string ReportSelect = """
        SELECT r.Id, r.ReportNo, r.ReportType, r.PeriodFrom, r.PeriodTo, r.Title, r.Status, r.PublishedAt, pu.FullName AS PublishedByName,
               r.CreatedAt, cu.FullName AS CreatedByName
        FROM cpt.Report r
        LEFT JOIN core.AppUser pu ON pu.Id = r.PublishedBy
        LEFT JOIN core.AppUser cu ON cu.Id = r.CreatedBy
        WHERE r.ProjectId = @projectId
        """;

    public async Task<IReadOnlyList<ReportListItem>> ReportsAsync(long projectId, bool publishedOnly) =>
        (await QueryAsync<ReportListItem>($"""
            {ReportSelect} AND (@publishedOnly = 0 OR r.Status = N'PUBLISHED')
            ORDER BY CASE WHEN r.Status = N'PUBLISHED' THEN r.PublishedAt ELSE r.CreatedAt END DESC, r.Id DESC
            """, new { projectId, publishedOnly })).ToList();

    private sealed record ReportBody(string Summary, string? NextSteps, string Snapshot);

    public async Task<(ReportListItem Header, string Summary, string? NextSteps, string Snapshot)?> ReportAsync(long projectId, long id)
    {
        var header = await FirstAsync<ReportListItem>($"{ReportSelect} AND r.Id = @id", new { projectId, id });
        if (header is null) return null;
        var body = (await FirstAsync<ReportBody>("SELECT Summary, NextSteps, Snapshot FROM cpt.Report WHERE Id = @id", new { id }))!;
        return (header, body.Summary, body.NextSteps, body.Snapshot);
    }

    public Task<long> InsertReportAsync(long tenantId, long companyId, long projectId, string reportNo, ReportInput i, string snapshot, long userId) =>
        ScalarAsync<long>("""
            INSERT cpt.Report(TenantId, CompanyId, ProjectId, ReportNo, ReportType, PeriodFrom, PeriodTo, Title, Summary, NextSteps, Snapshot, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @companyId, @projectId, @reportNo, @ReportType, @PeriodFrom, @PeriodTo, @Title, @Summary, @NextSteps, @snapshot, @userId)
            """, new { tenantId, companyId, projectId, reportNo, i.ReportType, i.PeriodFrom, i.PeriodTo, i.Title, i.Summary, i.NextSteps, snapshot, userId });

    public Task UpdateReportAsync(long id, ReportInput i, string snapshot, long userId) =>
        ExecAsync("""
            UPDATE cpt.Report SET ReportType = @ReportType, PeriodFrom = @PeriodFrom, PeriodTo = @PeriodTo, Title = @Title, Summary = @Summary,
                   NextSteps = @NextSteps, Snapshot = @snapshot, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id AND Status = N'DRAFT'
            """, new { id, i.ReportType, i.PeriodFrom, i.PeriodTo, i.Title, i.Summary, i.NextSteps, snapshot, userId });

    public Task PublishReportAsync(long id, long userId) =>
        ExecAsync("""
            UPDATE cpt.Report SET Status = N'PUBLISHED', PublishedAt = sysutcdatetime(), PublishedBy = @userId, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id AND Status = N'DRAFT'
            """, new { id, userId });

    public Task WithdrawReportAsync(long id, string reason, long userId) =>
        ExecAsync("""
            UPDATE cpt.Report SET Status = N'WITHDRAWN', WithdrawnAt = sysutcdatetime(), WithdrawnBy = @userId, WithdrawReason = @reason,
                   UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id AND Status = N'PUBLISHED'
            """, new { id, reason, userId });

    // ------------------------------------------------------------------ threads
    private const string ThreadSelect = """
        SELECT t.Id, t.ProjectId, t.Kind, t.Subject, t.TargetType, t.TargetId,
               CASE t.TargetType
                   WHEN N'PUBLICATION' THEN (SELECT pb.Title FROM cpt.Publication pb WHERE pb.Id = t.TargetId AND pb.ProjectId = t.ProjectId)
                   WHEN N'REPORT' THEN (SELECT r.ReportNo + N' – ' + r.Title FROM cpt.Report r WHERE r.Id = t.TargetId AND r.ProjectId = t.ProjectId)
                   WHEN N'APPROVAL' THEN (SELECT a.ApprovalNo + N' – ' + a.Title FROM cpt.Approval a WHERE a.Id = t.TargetId AND a.ProjectId = t.ProjectId)
                   WHEN N'MILESTONE' THEN (SELECT m.MilestoneName FROM prj.Milestone m WHERE m.Id = t.TargetId AND m.ProjectId = t.ProjectId)
                   WHEN N'WBS' THEN (SELECT w.WbsCode + N' ' + w.WbsName FROM prj.WbsItem w WHERE w.Id = t.TargetId AND w.ProjectId = t.ProjectId)
               END AS TargetLabel,
               t.Status, t.CreatedSide, u.FullName AS CreatedByName, t.CreatedAt, t.LastMessageAt,
               (SELECT COUNT(*) FROM cpt.Message x WHERE x.ThreadId = t.Id) AS Messages
        FROM cpt.Thread t LEFT JOIN core.AppUser u ON u.Id = t.CreatedBy
        WHERE t.ProjectId = @projectId
        """;

    public async Task<IReadOnlyList<ThreadListItem>> ThreadsAsync(long projectId, string? status) =>
        (await QueryAsync<ThreadListItem>($"{ThreadSelect} AND (@status IS NULL OR t.Status = @status) ORDER BY t.LastMessageAt DESC, t.Id DESC",
            new { projectId, status })).ToList();

    public async Task<ThreadDto?> ThreadAsync(long projectId, long id)
    {
        var header = await FirstAsync<ThreadListItem>($"{ThreadSelect} AND t.Id = @id", new { projectId, id });
        if (header is null) return null;
        var messages = await QueryAsync<MessageDto>("""
            SELECT m.Id, m.AuthorSide, u.FullName AS AuthorName, m.Body, m.CreatedAt
            FROM cpt.Message m LEFT JOIN core.AppUser u ON u.Id = m.AuthorUserId
            WHERE m.ThreadId = @id ORDER BY m.Id
            """, new { id });
        return new ThreadDto(header, messages.ToList());
    }

    public async Task<bool> TargetExistsAsync(long projectId, string targetType, long targetId, bool clientVisibleOnly)
    {
        var sql = targetType switch
        {
            "PUBLICATION" => "SELECT COUNT(*) FROM cpt.Publication WHERE Id = @targetId AND ProjectId = @projectId AND Status = N'ACTIVE'",
            "REPORT" => "SELECT COUNT(*) FROM cpt.Report WHERE Id = @targetId AND ProjectId = @projectId AND (@clientVisibleOnly = 0 OR Status = N'PUBLISHED')",
            "APPROVAL" => "SELECT COUNT(*) FROM cpt.Approval WHERE Id = @targetId AND ProjectId = @projectId AND Status <> N'CANCELLED'",
            "MILESTONE" => "SELECT COUNT(*) FROM prj.Milestone WHERE Id = @targetId AND ProjectId = @projectId AND Status <> N'CANCELLED'",
            "WBS" => "SELECT COUNT(*) FROM prj.WbsItem WHERE Id = @targetId AND ProjectId = @projectId",
            _ => null,
        };
        return sql is not null && await ScalarAsync<int>(sql, new { projectId, targetId, clientVisibleOnly }) > 0;
    }

    public Task<long> InsertThreadAsync(long tenantId, long companyId, long projectId, string kind, string subject, string targetType, long? targetId, string side,
        long userId) =>
        ScalarAsync<long>("""
            INSERT cpt.Thread(TenantId, CompanyId, ProjectId, Kind, Subject, TargetType, TargetId, Status, CreatedSide, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @companyId, @projectId, @kind, @subject, @targetType, @targetId, N'OPEN', @side, @userId)
            """, new { tenantId, companyId, projectId, kind, subject, targetType, targetId, side, userId });

    public Task InsertMessageAsync(long tenantId, long threadId, long userId, string side, string body) =>
        ExecAsync("""
            INSERT cpt.Message(TenantId, ThreadId, AuthorUserId, AuthorSide, Body) VALUES (@tenantId, @threadId, @userId, @side, @body);
            UPDATE cpt.Thread SET LastMessageAt = sysutcdatetime() WHERE Id = @threadId;
            """, new { tenantId, threadId, userId, side, body });

    public Task SetThreadStatusAsync(long id, string status, long? closedBy) =>
        ExecAsync("""
            UPDATE cpt.Thread SET Status = @status,
                   ClosedAt = CASE WHEN @status = N'CLOSED' THEN sysutcdatetime() END, ClosedBy = CASE WHEN @status = N'CLOSED' THEN @closedBy END
            WHERE Id = @id
            """, new { id, status, closedBy });

    // ------------------------------------------------------------------ approvals
    private const string ApprovalSelect = """
        SELECT a.Id, a.ProjectId, a.ApprovalNo, a.RequestType, a.Title, a.Status, a.Round, a.DueDate, a.SubmittedAt, su.FullName AS SubmittedByName,
               a.DecidedAt, du.FullName AS DecidedByName, m.MilestoneName,
               (SELECT COUNT(*) FROM cpt.ApprovalItem i WHERE i.ApprovalId = a.Id AND i.Round = a.Round) AS Documents
        FROM cpt.Approval a
        LEFT JOIN core.AppUser su ON su.Id = a.SubmittedBy
        LEFT JOIN core.AppUser du ON du.Id = a.DecidedBy
        LEFT JOIN prj.Milestone m ON m.Id = a.MilestoneId
        WHERE a.ProjectId = @projectId
        """;

    public async Task<IReadOnlyList<ApprovalListItem>> ApprovalsAsync(long projectId, string? status) =>
        (await QueryAsync<ApprovalListItem>($"""
            {ApprovalSelect} AND (@status IS NULL OR a.Status = @status)
            ORDER BY CASE a.Status WHEN N'PENDING' THEN 0 WHEN N'NEEDS_INFO' THEN 1 ELSE 2 END, a.SubmittedAt DESC, a.Id DESC
            """, new { projectId, status })).ToList();

    private sealed record ApprovalBody(string? Description, string? DecisionComment, long? MilestoneId);

    public async Task<ApprovalDto?> ApprovalAsync(long projectId, long id)
    {
        var header = await FirstAsync<ApprovalListItem>($"{ApprovalSelect} AND a.Id = @id", new { projectId, id });
        if (header is null) return null;
        var body = (await FirstAsync<ApprovalBody>("SELECT Description, DecisionComment, MilestoneId FROM cpt.Approval WHERE Id = @id", new { id }))!;
        var items = await QueryAsync<ApprovalItemDto>("""
            SELECT i.PublicationId, pb.Title, d.DocumentNo, i.VersionNo, dv.FileName, i.Round
            FROM cpt.ApprovalItem i
            JOIN cpt.Publication pb ON pb.Id = i.PublicationId
            LEFT JOIN doc.Document d ON d.Id = pb.DocumentId
            LEFT JOIN doc.DocumentVersion dv ON dv.DocumentId = pb.DocumentId AND dv.VersionNo = i.VersionNo
            WHERE i.ApprovalId = @id ORDER BY i.Round DESC, i.Id
            """, new { id });
        var history = await QueryAsync<ApprovalHistoryDto>("""
            SELECT h.Id, h.Action, h.Round, h.ActorSide, u.FullName AS ActorName, h.Comment, h.Reauthenticated, h.CreatedAt
            FROM cpt.ApprovalHistory h LEFT JOIN core.AppUser u ON u.Id = h.ActorUserId
            WHERE h.ApprovalId = @id ORDER BY h.Id
            """, new { id });
        return new ApprovalDto(header, body.Description, body.DecisionComment, body.MilestoneId, items.ToList(), history.ToList());
    }

    private sealed record ApprovalLock(long Id, string Status, int Round, string RequestType, long? MilestoneId, string Title);

    public async Task<(long Id, string Status, int Round, string RequestType, long? MilestoneId, string Title)?> ApprovalForUpdateAsync(long projectId, long id)
    {
        var r = await FirstAsync<ApprovalLock>("""
            SELECT Id, Status, Round, RequestType, MilestoneId, Title FROM cpt.Approval WITH (UPDLOCK, ROWLOCK) WHERE Id = @id AND ProjectId = @projectId
            """, new { projectId, id });
        return r is null ? null : (r.Id, r.Status, r.Round, r.RequestType, r.MilestoneId, r.Title);
    }

    public Task<long> InsertApprovalAsync(long tenantId, long companyId, long projectId, string approvalNo, ApprovalInput i, string requestType, long userId) =>
        ScalarAsync<long>("""
            INSERT cpt.Approval(TenantId, CompanyId, ProjectId, ApprovalNo, RequestType, Title, Description, MilestoneId, DueDate, Status, Round, SubmittedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @companyId, @projectId, @approvalNo, @requestType, @Title, @Description, @MilestoneId, @DueDate, N'PENDING', 1, @userId)
            """, new { tenantId, companyId, projectId, approvalNo, requestType, i.Title, i.Description, i.MilestoneId, i.DueDate, userId });

    public Task InsertApprovalItemAsync(long tenantId, long approvalId, long publicationId, int? versionNo, int round) =>
        ExecAsync("""
            INSERT cpt.ApprovalItem(TenantId, ApprovalId, PublicationId, VersionNo, Round) VALUES (@tenantId, @approvalId, @publicationId, @versionNo, @round)
            """, new { tenantId, approvalId, publicationId, versionNo, round });

    public Task InsertApprovalHistoryAsync(long tenantId, long approvalId, string action, int round, long userId, string side, string? comment, bool reauth, string? ip) =>
        ExecAsync("""
            INSERT cpt.ApprovalHistory(TenantId, ApprovalId, Action, Round, ActorUserId, ActorSide, Comment, Reauthenticated, IpAddress)
            VALUES (@tenantId, @approvalId, @action, @round, @userId, @side, @comment, @reauth, @ip)
            """, new { tenantId, approvalId, action, round, userId, side, comment, reauth, ip = ip is { Length: > 64 } ? ip[..64] : ip });

    public Task DecideApprovalAsync(long id, string status, long userId, string? comment) =>
        ExecAsync("""
            UPDATE cpt.Approval SET Status = @status, DecidedAt = sysutcdatetime(), DecidedBy = @userId, DecisionComment = @comment, UpdatedAt = sysutcdatetime()
            WHERE Id = @id AND Status = N'PENDING'
            """, new { id, status, userId, comment });

    public Task ResubmitApprovalAsync(long id, int round) =>
        ExecAsync("""
            UPDATE cpt.Approval SET Status = N'PENDING', Round = @round, DecidedAt = NULL, DecidedBy = NULL, DecisionComment = NULL,
                   SubmittedAt = sysutcdatetime(), UpdatedAt = sysutcdatetime()
            WHERE Id = @id AND Status IN (N'NEEDS_INFO', N'REJECTED')
            """, new { id, round });

    public Task CancelApprovalAsync(long id, long userId) =>
        ExecAsync("""
            UPDATE cpt.Approval SET Status = N'CANCELLED', CancelledAt = sysutcdatetime(), CancelledBy = @userId, UpdatedAt = sysutcdatetime()
            WHERE Id = @id AND Status IN (N'PENDING', N'NEEDS_INFO', N'REJECTED')
            """, new { id, userId });

    public async Task<bool> MilestoneBelongsAsync(long projectId, long milestoneId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM prj.Milestone WHERE Id = @milestoneId AND ProjectId = @projectId AND Status <> N'CANCELLED'",
            new { projectId, milestoneId }) > 0;

    public async Task<bool> OpenMilestoneApprovalExistsAsync(long milestoneId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM cpt.Approval WHERE MilestoneId = @milestoneId AND Status IN (N'PENDING', N'NEEDS_INFO')",
            new { milestoneId }) > 0;

    // ------------------------------------------------------------------ settings & access
    public Task<PortalSettingDto?> SettingAsync(long projectId) =>
        FirstAsync<PortalSettingDto?>("""
            SELECT s.IsEnabled, s.ShowProgress, s.ShowMilestones, s.ShowAcceptances, s.ShowFinance, s.WelcomeNote,
                   COALESCE(s.UpdatedAt, s.CreatedAt) AS UpdatedAt, u.FullName AS UpdatedByName
            FROM cpt.ProjectSetting s LEFT JOIN core.AppUser u ON u.Id = COALESCE(s.UpdatedBy, s.CreatedBy)
            WHERE s.ProjectId = @projectId
            """, new { projectId });

    public Task UpsertSettingAsync(long tenantId, long companyId, long projectId, SettingInput i, long userId) =>
        ExecAsync("""
            IF EXISTS (SELECT 1 FROM cpt.ProjectSetting WITH (UPDLOCK, HOLDLOCK) WHERE ProjectId = @projectId)
                UPDATE cpt.ProjectSetting SET IsEnabled = @IsEnabled, ShowProgress = @ShowProgress, ShowMilestones = @ShowMilestones,
                       ShowAcceptances = @ShowAcceptances, ShowFinance = @ShowFinance, WelcomeNote = @WelcomeNote, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
                WHERE ProjectId = @projectId;
            ELSE
                INSERT cpt.ProjectSetting(TenantId, CompanyId, ProjectId, IsEnabled, ShowProgress, ShowMilestones, ShowAcceptances, ShowFinance, WelcomeNote, CreatedBy)
                VALUES (@tenantId, @companyId, @projectId, @IsEnabled, @ShowProgress, @ShowMilestones, @ShowAcceptances, @ShowFinance, @WelcomeNote, @userId);
            """, new { tenantId, companyId, projectId, i.IsEnabled, i.ShowProgress, i.ShowMilestones, i.ShowAcceptances, i.ShowFinance, i.WelcomeNote, userId });

    private const string AccessSelect = """
        SELECT a.Id, a.UserId, u.UserName, u.FullName, u.Email, a.AccessRole, a.CanViewFinance, a.ValidFrom, a.ValidTo, a.Status, u.Status AS UserStatus,
               u.LastLoginAt, a.GrantedAt, g.FullName AS GrantedByName, a.RevokedAt, a.RevokeReason
        FROM cpt.ProjectAccess a
        JOIN core.AppUser u ON u.Id = a.UserId
        LEFT JOIN core.AppUser g ON g.Id = a.GrantedBy
        WHERE a.ProjectId = @projectId
        """;

    public async Task<IReadOnlyList<AccessDto>> AccessesAsync(long projectId) =>
        (await QueryAsync<AccessDto>($"{AccessSelect} ORDER BY CASE a.Status WHEN N'ACTIVE' THEN 0 ELSE 1 END, u.FullName, a.Id DESC", new { projectId })).ToList();

    public Task<AccessDto?> AccessAsync(long projectId, long accessId) =>
        FirstAsync<AccessDto?>($"{AccessSelect} AND a.Id = @accessId", new { projectId, accessId });

    public async Task<IReadOnlyList<ClientUserDto>> OrganizationUsersAsync(long tenantId, long partnerId) =>
        (await QueryAsync<ClientUserDto>("""
            SELECT u.Id, u.UserName, u.FullName, u.Email, u.Status, u.LastLoginAt,
                   (SELECT COUNT(*) FROM cpt.ProjectAccess a WHERE a.UserId = u.Id AND a.Status = N'ACTIVE') AS Projects
            FROM core.AppUser u
            WHERE u.TenantId = @tenantId AND u.PartnerId = @partnerId AND u.UserType = N'CLIENT' AND u.IsDeleted = 0
            ORDER BY u.FullName, u.Id
            """, new { tenantId, partnerId })).ToList();

    private sealed record UserRow(long Id, long? PartnerId, string UserType, string Status, string UserName);

    public async Task<(long Id, long? PartnerId, string UserType, string Status, string UserName)?> UserAsync(long tenantId, long userId)
    {
        var r = await FirstAsync<UserRow>("SELECT Id, PartnerId, UserType, Status, UserName FROM core.AppUser WHERE Id = @userId AND TenantId = @tenantId AND IsDeleted = 0",
            new { tenantId, userId });
        return r is null ? null : (r.Id, r.PartnerId, r.UserType, r.Status, r.UserName);
    }

    public async Task<bool> HasActiveAccessAsync(long projectId, long userId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM cpt.ProjectAccess WHERE ProjectId = @projectId AND UserId = @userId AND Status = N'ACTIVE'",
            new { projectId, userId }) > 0;

    public Task<long> InsertAccessAsync(long tenantId, long companyId, long projectId, long userId, long partnerId, string role, bool finance, DateOnly? from,
        DateOnly? to, long grantedBy) =>
        ScalarAsync<long>("""
            INSERT cpt.ProjectAccess(TenantId, CompanyId, ProjectId, UserId, PartnerId, AccessRole, CanViewFinance, ValidFrom, ValidTo, Status, GrantedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @companyId, @projectId, @userId, @partnerId, @role, @finance, @from, @to, N'ACTIVE', @grantedBy)
            """, new { tenantId, companyId, projectId, userId, partnerId, role, finance, from, to, grantedBy });

    public Task UpdateAccessAsync(long accessId, string role, bool finance, DateOnly? from, DateOnly? to) =>
        ExecAsync("""
            UPDATE cpt.ProjectAccess SET AccessRole = @role, CanViewFinance = @finance, ValidFrom = @from, ValidTo = @to WHERE Id = @accessId AND Status = N'ACTIVE'
            """, new { accessId, role, finance, from, to });

    public Task RevokeAccessAsync(long accessId, string reason, long userId) =>
        ExecAsync("""
            UPDATE cpt.ProjectAccess SET Status = N'REVOKED', RevokedAt = sysutcdatetime(), RevokedBy = @userId, RevokeReason = @reason
            WHERE Id = @accessId AND Status = N'ACTIVE'
            """, new { accessId, reason, userId });

    public Task RevokeAllAccessAsync(long tenantId, long userId, string reason, long by) =>
        ExecAsync("""
            UPDATE cpt.ProjectAccess SET Status = N'REVOKED', RevokedAt = sysutcdatetime(), RevokedBy = @by, RevokeReason = @reason
            WHERE TenantId = @tenantId AND UserId = @userId AND Status = N'ACTIVE'
            """, new { tenantId, userId, reason, by });

    public Task EnsureUserCompanyAsync(long userId, long companyId) =>
        ExecAsync("""
            IF NOT EXISTS (SELECT 1 FROM core.UserCompany WHERE UserId = @userId AND CompanyId = @companyId)
                INSERT core.UserCompany(TenantId, UserId, CompanyId, IsDefault)
                SELECT u.TenantId, u.Id, @companyId, CASE WHEN EXISTS (SELECT 1 FROM core.UserCompany x WHERE x.UserId = u.Id) THEN 0 ELSE 1 END
                FROM core.AppUser u WHERE u.Id = @userId;
            """, new { userId, companyId });

    /// <summary>Changing the security stamp ends the account's open sessions at their next request.</summary>
    public Task SetUserStatusAsync(long tenantId, long userId, string status, long by) =>
        ExecAsync("""
            UPDATE core.AppUser SET Status = @status, SecurityStamp = NEWID(), UpdatedAt = sysutcdatetime(), UpdatedBy = @by
            WHERE Id = @userId AND TenantId = @tenantId AND UserType = N'CLIENT'
            """, new { tenantId, userId, status, by });

    public async Task<IReadOnlyList<long>> ProjectUserIdsAsync(long projectId, string? role) =>
        (await QueryAsync<long>("""
            SELECT DISTINCT a.UserId
            FROM cpt.ProjectAccess a JOIN core.AppUser u ON u.Id = a.UserId AND u.Status = N'ACTIVE' AND u.IsDeleted = 0 AND u.UserType = N'CLIENT'
            WHERE a.ProjectId = @projectId AND a.Status = N'ACTIVE' AND (@role IS NULL OR a.AccessRole = @role)
              AND (a.ValidFrom IS NULL OR a.ValidFrom <= CAST(sysutcdatetime() AS date)) AND (a.ValidTo IS NULL OR a.ValidTo >= CAST(sysutcdatetime() AS date))
            """, new { projectId, role })).ToList();

    /// <summary>Contractor staff to notify about client activity: the project manager and the active management members of the project team.</summary>
    public async Task<IReadOnlyList<long>> ContractorRecipientsAsync(long projectId) =>
        (await QueryAsync<long>("""
            SELECT x.UserId FROM (
                SELECT p.ProjectManagerUserId AS UserId FROM prj.Project p WHERE p.Id = @projectId AND p.ProjectManagerUserId IS NOT NULL
                UNION
                SELECT m.UserId FROM prj.ProjectMember m
                WHERE m.ProjectId = @projectId AND m.IsActive = 1 AND m.ProjectRole IN (N'DIRECTOR', N'PROJECT_MANAGER', N'SITE_COMMANDER')
            ) x JOIN core.AppUser u ON u.Id = x.UserId AND u.UserType = N'INTERNAL' AND u.Status = N'ACTIVE' AND u.IsDeleted = 0
            """, new { projectId })).ToList();

    // ------------------------------------------------------------------ activity
    public Task LogAsync(long tenantId, long projectId, long userId, string side, string action, string? targetType, long? targetId, string? detail, string? ip) =>
        ExecAsync("""
            INSERT cpt.ActivityLog(TenantId, ProjectId, UserId, Side, Action, TargetType, TargetId, Detail, IpAddress)
            VALUES (@tenantId, @projectId, @userId, @side, @action, @targetType, @targetId, @detail, @ip)
            """, new { tenantId, projectId, userId, side, action, targetType, targetId, detail, ip = ip is { Length: > 64 } ? ip[..64] : ip });

    public async Task<PagedResult<ActivityDto>> ActivityAsync(long projectId, long? userId, ListQuery q)
    {
        var p = new { projectId, userId, q.Offset, q.PageSize };
        const string where = "WHERE l.ProjectId = @projectId AND (@userId IS NULL OR l.UserId = @userId)";
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) FROM cpt.ActivityLog l {where}", p);
        var items = await QueryAsync<ActivityDto>($"""
            SELECT l.Id, l.Side, u.FullName AS UserName, l.Action, l.TargetType, l.TargetId, l.Detail, l.CreatedAt
            FROM cpt.ActivityLog l LEFT JOIN core.AppUser u ON u.Id = l.UserId
            {where} ORDER BY l.Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<ActivityDto>(items.ToList(), q.Page, q.PageSize, total);
    }
}
