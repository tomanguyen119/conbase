using Conbase.Application.Abstractions;
using Conbase.Application.Sales;
using Conbase.Infrastructure.Data;
using Conbase.Shared;

namespace Conbase.Infrastructure.Repositories;

public sealed class CrmRepository(IDbSession db) : RepositoryBase(db), ICrmRepository
{
    private static readonly Dictionary<string, string> Sorts = new()
    {
        ["opportunityCode"] = "o.OpportunityCode", ["opportunityName"] = "o.OpportunityName", ["estimatedValue"] = "o.EstimatedValue",
        ["expectedRevenue"] = "o.ExpectedRevenue", ["expectedAwardDate"] = "o.ExpectedAwardDate", ["stage"] = "o.Stage", ["customerName"] = "c.PartnerName",
    };

    public async Task<PagedResult<OpportunityListItem>> ListAsync(long tenantId, long companyId, OpportunityQuery q)
    {
        const string where = """
            o.TenantId = @tenantId AND o.CompanyId = @companyId AND o.IsDeleted = 0
            AND (@stage IS NULL OR o.Stage = @stage) AND (@owner IS NULL OR o.OwnerUserId = @owner) AND (@customer IS NULL OR o.CustomerPartnerId = @customer)
            AND (@search IS NULL OR o.OpportunityCode LIKE @search OR o.OpportunityName LIKE @search OR c.PartnerName LIKE @search OR o.Location LIKE @search)
            """;
        const string from = "FROM crm.Opportunity o JOIN core.Partner c ON c.Id = o.CustomerPartnerId JOIN core.AppUser u ON u.Id = o.OwnerUserId";
        var p = new { tenantId, companyId, stage = q.Stage, owner = q.OwnerUserId, customer = q.CustomerPartnerId, search = Like(q.Search), q.Offset, q.PageSize };
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) {from} WHERE {where}", p);
        var order = q.Sort is null || !Sorts.ContainsKey(q.Sort) ? "o.CreatedAt DESC" : q.ResolveSort(Sorts, "o.Id");
        var items = await QueryAsync<OpportunityListItem>($"""
            SELECT o.Id, o.OpportunityCode, o.OpportunityName, o.CustomerPartnerId, c.PartnerName AS CustomerName, o.EstimatedValue, o.WinProbability,
                   o.ExpectedRevenue, o.ExpectedAwardDate, o.OwnerUserId, u.FullName AS OwnerName, o.Stage,
                   (SELECT COUNT(*) FROM crm.Activity a WHERE a.OpportunityId = o.Id AND a.Status = N'PLANNED' AND a.IsDeleted = 0) AS OpenActivities
            {from} WHERE {where} ORDER BY {order}, o.Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<OpportunityListItem>(items.ToList(), q.Page, q.PageSize, total);
    }

    private sealed record Row(long Id, string OpportunityCode, string OpportunityName, long CustomerPartnerId, string CustomerName, long? InvestorPartnerId,
        string? InvestorName, long? ContactId, string? ContactName, long? SourceId, string? SourceName, long? ProjectTypeId, string? ProjectTypeName,
        string? Location, decimal EstimatedValue, decimal WinProbability, decimal ExpectedRevenue, DateOnly? ExpectedAwardDate, long OwnerUserId, string OwnerName,
        string Stage, string? LostReason, long? ConvertedProjectId, string? ConvertedProjectCode, string? Description, string RowVersion, DateTime CreatedAt);

    private const string ActivitySelect = """
        SELECT a.Id, a.ActivityType, a.Subject, a.Description, a.PartnerId, p.PartnerName, a.ContactId, pc.FullName AS ContactName, a.OpportunityId,
               o.OpportunityName, a.ScheduledAt, a.CompletedAt, a.OwnerUserId, u.FullName AS OwnerName, a.Outcome, a.Status
        FROM crm.Activity a
        JOIN core.AppUser u ON u.Id = a.OwnerUserId
        LEFT JOIN core.Partner p ON p.Id = a.PartnerId
        LEFT JOIN core.PartnerContact pc ON pc.Id = a.ContactId
        LEFT JOIN crm.Opportunity o ON o.Id = a.OpportunityId
        """;

    public async Task<OpportunityDetail?> GetAsync(long tenantId, long companyId, long id)
    {
        using var g = await MultiAsync($"""
            SELECT o.Id, o.OpportunityCode, o.OpportunityName, o.CustomerPartnerId, c.PartnerName AS CustomerName, o.InvestorPartnerId, i.PartnerName AS InvestorName,
                   o.ContactId, pc.FullName AS ContactName, o.SourceId, ls.ValueName AS SourceName, o.ProjectTypeId, pt.ValueName AS ProjectTypeName, o.Location,
                   o.EstimatedValue, o.WinProbability, o.ExpectedRevenue, o.ExpectedAwardDate, o.OwnerUserId, u.FullName AS OwnerName, o.Stage, o.LostReason,
                   o.ConvertedProjectId, pr.ProjectCode AS ConvertedProjectCode, o.Description, {RowVersionB64("o.RowVersion")} AS RowVersion, o.CreatedAt
            FROM crm.Opportunity o
            JOIN core.Partner c ON c.Id = o.CustomerPartnerId
            JOIN core.AppUser u ON u.Id = o.OwnerUserId
            LEFT JOIN core.Partner i ON i.Id = o.InvestorPartnerId
            LEFT JOIN core.PartnerContact pc ON pc.Id = o.ContactId
            LEFT JOIN core.LookupValue ls ON ls.Id = o.SourceId
            LEFT JOIN core.LookupValue pt ON pt.Id = o.ProjectTypeId
            LEFT JOIN prj.Project pr ON pr.Id = o.ConvertedProjectId
            WHERE o.TenantId = @tenantId AND o.CompanyId = @companyId AND o.Id = @id AND o.IsDeleted = 0;

            {ActivitySelect} WHERE a.OpportunityId = @id AND a.IsDeleted = 0 ORDER BY COALESCE(a.ScheduledAt, a.CreatedAt) DESC, a.Id DESC;

            SELECT t.Id, t.PackageCode, t.PackageName, t.BidPrice, t.Status FROM tnd.TenderPackage t
            WHERE t.OpportunityId = @id AND t.IsDeleted = 0 ORDER BY t.Id DESC;
            """, new { tenantId, companyId, id });
        var r = await g.ReadFirstOrDefaultAsync<Row>();
        if (r is null) return null;
        var activities = (await g.ReadAsync<ActivityDto>()).ToList();
        var tenders = (await g.ReadAsync<LinkedTenderDto>()).ToList();
        return new OpportunityDetail(r.Id, r.OpportunityCode, r.OpportunityName, r.CustomerPartnerId, r.CustomerName, r.InvestorPartnerId, r.InvestorName,
            r.ContactId, r.ContactName, r.SourceId, r.SourceName, r.ProjectTypeId, r.ProjectTypeName, r.Location, r.EstimatedValue, r.WinProbability,
            r.ExpectedRevenue, r.ExpectedAwardDate, r.OwnerUserId, r.OwnerName, r.Stage, r.LostReason, r.ConvertedProjectId, r.ConvertedProjectCode,
            r.Description, r.RowVersion, r.CreatedAt, activities, tenders);
    }

    public async Task<bool> CodeExistsAsync(long companyId, string code, long? excludeId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM crm.Opportunity WHERE CompanyId = @companyId AND OpportunityCode = @code AND IsDeleted = 0 AND (@excludeId IS NULL OR Id <> @excludeId)",
            new { companyId, code, excludeId }) > 0;

    public Task<long> InsertAsync(long tenantId, long companyId, OpportunityInput i, long ownerId, long userId) =>
        ScalarAsync<long>("""
            INSERT crm.Opportunity(TenantId, CompanyId, OpportunityCode, OpportunityName, CustomerPartnerId, InvestorPartnerId, ContactId, SourceId, ProjectTypeId,
                Location, EstimatedValue, WinProbability, ExpectedAwardDate, OwnerUserId, Description, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @companyId, @OpportunityCode, @OpportunityName, @CustomerPartnerId, @InvestorPartnerId, @ContactId, @SourceId, @ProjectTypeId,
                @Location, @EstimatedValue, @WinProbability, @ExpectedAwardDate, @ownerId, @Description, @userId)
            """, new { tenantId, companyId, i.OpportunityCode, i.OpportunityName, i.CustomerPartnerId, i.InvestorPartnerId, i.ContactId, i.SourceId, i.ProjectTypeId,
                i.Location, i.EstimatedValue, i.WinProbability, i.ExpectedAwardDate, ownerId, i.Description, userId });

    public async Task<bool> UpdateAsync(long tenantId, long companyId, long id, OpportunityInput i, long ownerId, byte[] rowVersion, long userId) =>
        await ExecAsync("""
            UPDATE crm.Opportunity SET OpportunityCode = @OpportunityCode, OpportunityName = @OpportunityName, CustomerPartnerId = @CustomerPartnerId,
                InvestorPartnerId = @InvestorPartnerId, ContactId = @ContactId, SourceId = @SourceId, ProjectTypeId = @ProjectTypeId, Location = @Location,
                EstimatedValue = @EstimatedValue, WinProbability = @WinProbability, ExpectedAwardDate = @ExpectedAwardDate, OwnerUserId = @ownerId,
                Description = @Description, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id = @id AND RowVersion = @rowVersion AND IsDeleted = 0
            """, new { tenantId, companyId, id, rowVersion, i.OpportunityCode, i.OpportunityName, i.CustomerPartnerId, i.InvestorPartnerId, i.ContactId, i.SourceId,
                i.ProjectTypeId, i.Location, i.EstimatedValue, i.WinProbability, i.ExpectedAwardDate, ownerId, i.Description, userId }) == 1;

    public Task SetStageAsync(long id, string stage, string? lostReason, long? projectId, decimal? probability, long userId) =>
        ExecAsync("""
            UPDATE crm.Opportunity SET Stage = @stage, LostReason = @lostReason, ConvertedProjectId = COALESCE(@projectId, ConvertedProjectId),
                WinProbability = COALESCE(@probability, WinProbability), UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id
            """, new { id, stage, lostReason, projectId, probability, userId });

    public async Task<IReadOnlyList<PipelineStage>> PipelineAsync(long tenantId, long companyId) =>
        (await QueryAsync<PipelineStage>("""
            SELECT Stage, COUNT(*) AS Count, ISNULL(SUM(EstimatedValue), 0) AS EstimatedValue, ISNULL(SUM(ExpectedRevenue), 0) AS ExpectedRevenue
            FROM crm.Opportunity WHERE TenantId = @tenantId AND CompanyId = @companyId AND IsDeleted = 0 GROUP BY Stage
            """, new { tenantId, companyId })).ToList();

    public async Task<bool> ContactOfPartnerAsync(long contactId, long partnerId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM core.PartnerContact WHERE Id = @contactId AND PartnerId = @partnerId AND IsActive = 1", new { contactId, partnerId }) > 0;

    public async Task<bool> LookupValidAsync(long tenantId, long id, string typeCode) =>
        await ScalarAsync<int>("""
            SELECT COUNT(*) FROM core.LookupValue v JOIN core.LookupType t ON t.Id = v.LookupTypeId
            WHERE v.Id = @id AND t.TypeCode = @typeCode AND v.IsActive = 1 AND (v.TenantId IS NULL OR v.TenantId = @tenantId)
            """, new { tenantId, id, typeCode }) > 0;

    public async Task<bool> InternalUserAsync(long tenantId, long userId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM core.AppUser WHERE TenantId = @tenantId AND Id = @userId AND IsDeleted = 0 AND Status = N'ACTIVE' AND UserType = N'INTERNAL'",
            new { tenantId, userId }) > 0;

    public async Task<bool> ProjectInCompanyAsync(long tenantId, long companyId, long projectId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM prj.Project WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id = @projectId AND IsDeleted = 0",
            new { tenantId, companyId, projectId }) > 0;

    public async Task<PagedResult<ActivityDto>> ListActivitiesAsync(long tenantId, long companyId, ActivityQuery q, long userId)
    {
        const string where = """
            a.TenantId = @tenantId AND a.CompanyId = @companyId AND a.IsDeleted = 0
            AND (@opp IS NULL OR a.OpportunityId = @opp) AND (@partner IS NULL OR a.PartnerId = @partner) AND (@mine = 0 OR a.OwnerUserId = @userId)
            AND (@status IS NULL OR a.Status = @status) AND (@search IS NULL OR a.Subject LIKE @search OR p.PartnerName LIKE @search)
            """;
        var p = new { tenantId, companyId, opp = q.OpportunityId, partner = q.PartnerId, mine = q.Mine, userId, status = q.Status, search = Like(q.Search), q.Offset, q.PageSize };
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) FROM crm.Activity a LEFT JOIN core.Partner p ON p.Id = a.PartnerId WHERE {where}", p);
        var items = await QueryAsync<ActivityDto>($"""
            {ActivitySelect} WHERE {where}
            ORDER BY CASE WHEN a.Status = N'PLANNED' THEN 0 ELSE 1 END, COALESCE(a.ScheduledAt, a.CreatedAt) DESC, a.Id DESC
            OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<ActivityDto>(items.ToList(), q.Page, q.PageSize, total);
    }

    public Task<ActivityDto?> GetActivityAsync(long tenantId, long companyId, long id) =>
        FirstAsync<ActivityDto?>($"{ActivitySelect} WHERE a.TenantId = @tenantId AND a.CompanyId = @companyId AND a.Id = @id AND a.IsDeleted = 0", new { tenantId, companyId, id });

    public Task<long> InsertActivityAsync(long tenantId, long companyId, ActivityInput i, long ownerId, long userId) =>
        ScalarAsync<long>("""
            INSERT crm.Activity(TenantId, CompanyId, ActivityType, Subject, Description, PartnerId, ContactId, OpportunityId, ScheduledAt, OwnerUserId, CreatedBy)
            OUTPUT inserted.Id VALUES (@tenantId, @companyId, @ActivityType, @Subject, @Description, @PartnerId, @ContactId, @OpportunityId, @ScheduledAt, @ownerId, @userId)
            """, new { tenantId, companyId, i.ActivityType, i.Subject, i.Description, i.PartnerId, i.ContactId, i.OpportunityId, i.ScheduledAt, ownerId, userId });

    public Task SetActivityStatusAsync(long id, string status, string? outcome, long userId) =>
        ExecAsync("""
            UPDATE crm.Activity SET Status = @status, Outcome = @outcome, CompletedAt = CASE WHEN @status = N'DONE' THEN sysutcdatetime() END,
                UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id
            """, new { id, status, outcome, userId });
}

public sealed class TenderRepository(IDbSession db) : RepositoryBase(db), ITenderRepository
{
    private static readonly Dictionary<string, string> Sorts = new()
    {
        ["packageCode"] = "t.PackageCode", ["packageName"] = "t.PackageName", ["estimatedValue"] = "t.EstimatedValue", ["submissionDeadline"] = "t.SubmissionDeadline",
        ["status"] = "t.Status", ["investorName"] = "i.PartnerName",
    };

    public async Task<PagedResult<TenderListItem>> ListAsync(long tenantId, long companyId, TenderQuery q)
    {
        const string where = """
            t.TenantId = @tenantId AND t.CompanyId = @companyId AND t.IsDeleted = 0 AND (@status IS NULL OR t.Status = @status)
            AND (@opp IS NULL OR t.OpportunityId = @opp)
            AND (@search IS NULL OR t.PackageCode LIKE @search OR t.PackageName LIKE @search OR i.PartnerName LIKE @search)
            """;
        const string from = "FROM tnd.TenderPackage t JOIN core.Partner i ON i.Id = t.InvestorPartnerId JOIN core.AppUser u ON u.Id = t.OwnerUserId";
        var p = new { tenantId, companyId, status = q.Status, opp = q.OpportunityId, search = Like(q.Search), q.Offset, q.PageSize };
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) {from} WHERE {where}", p);
        var order = q.Sort is null || !Sorts.ContainsKey(q.Sort) ? "t.CreatedAt DESC" : q.ResolveSort(Sorts, "t.Id");
        var items = await QueryAsync<TenderListItem>($"""
            SELECT t.Id, t.PackageCode, t.PackageName, t.InvestorPartnerId, i.PartnerName AS InvestorName, t.EstimatedValue, t.BidPrice, t.SubmissionDeadline,
                   t.OwnerUserId, u.FullName AS OwnerName, t.Status,
                   (SELECT COUNT(*) FROM tnd.TenderTask k WHERE k.TenderPackageId = t.Id AND k.Status = N'DONE') AS TasksDone,
                   (SELECT COUNT(*) FROM tnd.TenderTask k WHERE k.TenderPackageId = t.Id) AS TasksTotal
            {from} WHERE {where} ORDER BY {order}, t.Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<TenderListItem>(items.ToList(), q.Page, q.PageSize, total);
    }

    private sealed record Row(long Id, string PackageCode, string PackageName, long? ProjectId, string? ProjectCode, long? OpportunityId, string? OpportunityName,
        long InvestorPartnerId, string InvestorName, decimal EstimatedValue, decimal PlannedBudget, decimal BidSecurityAmount, DateOnly? IssueDate,
        DateTime? SubmissionDeadline, DateTime? OpeningDate, long OwnerUserId, string OwnerName, string? ContractType, decimal? BidPrice,
        DateTime? BidPriceApprovedAt, DateOnly? ResultDate, string? ResultNote, string Status, string RowVersion, DateTime CreatedAt);

    public async Task<TenderDetail?> GetAsync(long tenantId, long companyId, long id)
    {
        using var g = await MultiAsync($"""
            SELECT t.Id, t.PackageCode, t.PackageName, t.ProjectId, pr.ProjectCode, t.OpportunityId, o.OpportunityName, t.InvestorPartnerId, i.PartnerName AS InvestorName,
                   t.EstimatedValue, t.PlannedBudget, t.BidSecurityAmount, t.IssueDate, t.SubmissionDeadline, t.OpeningDate, t.OwnerUserId, u.FullName AS OwnerName,
                   t.ContractType, t.BidPrice, t.BidPriceApprovedAt, t.ResultDate, t.ResultNote, t.Status, {RowVersionB64("t.RowVersion")} AS RowVersion, t.CreatedAt
            FROM tnd.TenderPackage t
            JOIN core.Partner i ON i.Id = t.InvestorPartnerId
            JOIN core.AppUser u ON u.Id = t.OwnerUserId
            LEFT JOIN prj.Project pr ON pr.Id = t.ProjectId
            LEFT JOIN crm.Opportunity o ON o.Id = t.OpportunityId
            WHERE t.TenantId = @tenantId AND t.CompanyId = @companyId AND t.Id = @id AND t.IsDeleted = 0;

            SELECT k.Id, k.Title, k.AssigneeUserId, u.FullName AS AssigneeName, k.DueDate, k.DoneAt, k.Status
            FROM tnd.TenderTask k LEFT JOIN core.AppUser u ON u.Id = k.AssigneeUserId WHERE k.TenderPackageId = @id ORDER BY k.DueDate, k.Id;

            SELECT r.Id, r.RevisionNo, r.EstimateId, e.EstimateNo, r.BidPrice, r.DiscountPct, r.Reason, r.WorkflowInstanceId, r.Status, r.CreatedAt, u.FullName AS CreatedByName
            FROM tnd.PriceRevision r LEFT JOIN est.Estimate e ON e.Id = r.EstimateId LEFT JOIN core.AppUser u ON u.Id = r.CreatedBy
            WHERE r.TenderPackageId = @id ORDER BY r.RevisionNo DESC;

            SELECT c.Id, c.PartnerId, c.CompetitorName, c.BidPrice, c.TechnicalScore, c.Rank, c.IsWinner, c.Note
            FROM tnd.Competitor c WHERE c.TenderPackageId = @id ORDER BY ISNULL(c.Rank, 999), c.BidPrice, c.Id;

            SELECT b.Id, b.BoqNo, b.BoqName, b.VersionNo, b.TotalAmount, b.Status FROM est.Boq b
            WHERE b.TenderPackageId = @id AND b.IsDeleted = 0 ORDER BY b.BoqNo, b.VersionNo DESC;
            """, new { tenantId, companyId, id });
        var r = await g.ReadFirstOrDefaultAsync<Row>();
        if (r is null) return null;
        var tasks = (await g.ReadAsync<TenderTaskDto>()).ToList();
        var revisions = (await g.ReadAsync<PriceRevisionDto>()).ToList();
        var competitors = (await g.ReadAsync<CompetitorDto>()).ToList();
        var boqs = (await g.ReadAsync<LinkedBoqDto>()).ToList();
        return new TenderDetail(r.Id, r.PackageCode, r.PackageName, r.ProjectId, r.ProjectCode, r.OpportunityId, r.OpportunityName, r.InvestorPartnerId,
            r.InvestorName, r.EstimatedValue, r.PlannedBudget, r.BidSecurityAmount, r.IssueDate, r.SubmissionDeadline, r.OpeningDate, r.OwnerUserId, r.OwnerName,
            r.ContractType, r.BidPrice, r.BidPriceApprovedAt, r.ResultDate, r.ResultNote, r.Status, r.RowVersion, r.CreatedAt, tasks, revisions, competitors, boqs);
    }

    public async Task<bool> CodeExistsAsync(long companyId, string code, long? excludeId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM tnd.TenderPackage WHERE CompanyId = @companyId AND PackageCode = @code AND IsDeleted = 0 AND (@excludeId IS NULL OR Id <> @excludeId)",
            new { companyId, code, excludeId }) > 0;

    public Task<long> InsertAsync(long tenantId, long companyId, TenderInput i, long ownerId, long userId) =>
        ScalarAsync<long>("""
            INSERT tnd.TenderPackage(TenantId, CompanyId, PackageCode, PackageName, ProjectId, OpportunityId, InvestorPartnerId, EstimatedValue, PlannedBudget,
                BidSecurityAmount, IssueDate, SubmissionDeadline, OpeningDate, OwnerUserId, ContractType, CreatedBy)
            VALUES (@tenantId, @companyId, @PackageCode, @PackageName, @ProjectId, @OpportunityId, @InvestorPartnerId, @EstimatedValue, @PlannedBudget,
                @BidSecurityAmount, @IssueDate, @SubmissionDeadline, @OpeningDate, @ownerId, @ContractType, @userId);
            DECLARE @id bigint = SCOPE_IDENTITY();
            INSERT tnd.TenderStatusHistory(TenantId, TenderPackageId, FromStatus, ToStatus, CreatedBy) VALUES (@tenantId, @id, NULL, N'PREPARING', @userId);
            SELECT @id;
            """, new { tenantId, companyId, i.PackageCode, i.PackageName, i.ProjectId, i.OpportunityId, i.InvestorPartnerId, i.EstimatedValue, i.PlannedBudget,
                i.BidSecurityAmount, i.IssueDate, i.SubmissionDeadline, i.OpeningDate, ownerId, i.ContractType, userId });

    public async Task<bool> UpdateAsync(long tenantId, long companyId, long id, TenderInput i, long ownerId, byte[] rowVersion, long userId) =>
        await ExecAsync("""
            UPDATE tnd.TenderPackage SET PackageCode = @PackageCode, PackageName = @PackageName, ProjectId = @ProjectId, OpportunityId = @OpportunityId,
                InvestorPartnerId = @InvestorPartnerId, EstimatedValue = @EstimatedValue, PlannedBudget = @PlannedBudget, BidSecurityAmount = @BidSecurityAmount,
                IssueDate = @IssueDate, SubmissionDeadline = @SubmissionDeadline, OpeningDate = @OpeningDate, OwnerUserId = @ownerId, ContractType = @ContractType,
                UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id = @id AND RowVersion = @rowVersion AND IsDeleted = 0
            """, new { tenantId, companyId, id, rowVersion, i.PackageCode, i.PackageName, i.ProjectId, i.OpportunityId, i.InvestorPartnerId, i.EstimatedValue,
                i.PlannedBudget, i.BidSecurityAmount, i.IssueDate, i.SubmissionDeadline, i.OpeningDate, ownerId, i.ContractType, userId }) == 1;

    // Every status change also writes tnd.TenderStatusHistory (V046) from the row as it is before the update, in the caller's transaction.
    private const string History = """
        INSERT tnd.TenderStatusHistory(TenantId, TenderPackageId, FromStatus, ToStatus, ResultDate, BidPrice, Note, CreatedBy)
        SELECT TenantId, Id, Status, @status, @resultDate, COALESCE(@price, BidPrice), @note, @userId FROM tnd.TenderPackage WHERE Id = @id AND Status <> @status;
        """;

    public Task SetStatusAsync(long id, string status, long userId) =>
        ExecAsync(History + "UPDATE tnd.TenderPackage SET Status = @status, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @id",
            new { id, status, userId, resultDate = (DateOnly?)null, price = (decimal?)null, note = (string?)null });

    public async Task<bool> AttachProjectAsync(long id, long projectId, long userId) =>
        await ExecAsync("UPDATE tnd.TenderPackage SET ProjectId = @projectId, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @id AND ProjectId IS NULL",
            new { id, projectId, userId }) == 1;

    public async Task<bool> LinkOpportunityProjectAsync(long opportunityId, long projectId, long userId) =>
        await ExecAsync("UPDATE crm.Opportunity SET ConvertedProjectId = @projectId, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @opportunityId AND ConvertedProjectId IS NULL",
            new { opportunityId, projectId, userId }) == 1;

    public Task SetResultAsync(long id, string status, DateOnly resultDate, string? note, long userId) =>
        ExecAsync(History + "UPDATE tnd.TenderPackage SET Status = @status, ResultDate = @resultDate, ResultNote = @note, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @id",
            new { id, status, resultDate = (DateOnly?)resultDate, note, userId, price = (decimal?)null });

    public Task SetApprovedPriceAsync(long id, decimal price, DateTime approvedAt, long userId) =>
        ExecAsync(History + """
            UPDATE tnd.TenderPackage SET BidPrice = @price, BidPriceApprovedAt = @approvedAt, Status = N'PREPARING', UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id
            """, new { id, price = (decimal?)price, approvedAt, userId, status = "PREPARING", resultDate = (DateOnly?)null, note = "Giá dự thầu được duyệt" });

    public async Task<bool> OpportunityInCompanyAsync(long tenantId, long companyId, long id) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM crm.Opportunity WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id = @id AND IsDeleted = 0",
            new { tenantId, companyId, id }) > 0;

    public Task<long> InsertTaskAsync(long tenantId, long packageId, TenderTaskInput i, long userId) =>
        ScalarAsync<long>("""
            INSERT tnd.TenderTask(TenantId, TenderPackageId, Title, AssigneeUserId, DueDate, CreatedBy)
            OUTPUT inserted.Id VALUES (@tenantId, @packageId, @Title, @AssigneeUserId, @DueDate, @userId)
            """, new { tenantId, packageId, i.Title, i.AssigneeUserId, i.DueDate, userId });

    public async Task<bool> SetTaskStatusAsync(long packageId, long taskId, string status, long userId) =>
        await ExecAsync("""
            UPDATE tnd.TenderTask SET Status = @status, DoneAt = CASE WHEN @status = N'DONE' THEN sysutcdatetime() END, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE TenderPackageId = @packageId AND Id = @taskId
            """, new { packageId, taskId, status, userId }) == 1;

    public async Task<bool> DeleteTaskAsync(long packageId, long taskId) =>
        await ExecAsync("DELETE FROM tnd.TenderTask WHERE TenderPackageId = @packageId AND Id = @taskId", new { packageId, taskId }) == 1;

    public Task<int> NextRevisionNoAsync(long packageId) =>
        ScalarAsync<int>("SELECT ISNULL(MAX(RevisionNo), 0) + 1 FROM tnd.PriceRevision WITH (UPDLOCK, HOLDLOCK) WHERE TenderPackageId = @packageId", new { packageId });

    public Task<long> InsertRevisionAsync(long tenantId, long packageId, int revisionNo, PriceRevisionInput i, long userId) =>
        ScalarAsync<long>("""
            INSERT tnd.PriceRevision(TenantId, TenderPackageId, RevisionNo, EstimateId, BidPrice, DiscountPct, Reason, CreatedBy)
            OUTPUT inserted.Id VALUES (@tenantId, @packageId, @revisionNo, @EstimateId, @BidPrice, @DiscountPct, @Reason, @userId)
            """, new { tenantId, packageId, revisionNo, i.EstimateId, i.BidPrice, i.DiscountPct, i.Reason, userId });

    public Task SetRevisionWorkflowAsync(long revisionId, long instanceId, string status) =>
        ExecAsync("UPDATE tnd.PriceRevision SET WorkflowInstanceId = @instanceId, Status = @status, UpdatedAt = sysutcdatetime() WHERE Id = @revisionId",
            new { revisionId, instanceId, status });

    public Task<RevisionRow?> GetRevisionAsync(long tenantId, long revisionId) =>
        FirstAsync<RevisionRow?>("SELECT Id, TenantId, TenderPackageId, RevisionNo, BidPrice, Status FROM tnd.PriceRevision WHERE TenantId = @tenantId AND Id = @revisionId",
            new { tenantId, revisionId });

    public Task SetRevisionStatusAsync(long revisionId, string status, long userId) =>
        ExecAsync("UPDATE tnd.PriceRevision SET Status = @status, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @revisionId", new { revisionId, status, userId });

    public Task<EstimateRef?> GetEstimateAsync(long tenantId, long companyId, long estimateId) =>
        FirstAsync<EstimateRef?>("SELECT Id, TenderPackageId, Status FROM est.Estimate WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id = @estimateId AND IsDeleted = 0",
            new { tenantId, companyId, estimateId });

    public Task<long> InsertCompetitorAsync(long tenantId, long packageId, CompetitorInput i, string name, long userId) =>
        ScalarAsync<long>("""
            INSERT tnd.Competitor(TenantId, TenderPackageId, PartnerId, CompetitorName, BidPrice, TechnicalScore, Rank, IsWinner, Note, CreatedBy)
            OUTPUT inserted.Id VALUES (@tenantId, @packageId, @PartnerId, @name, @BidPrice, @TechnicalScore, @Rank, @IsWinner, @Note, @userId)
            """, new { tenantId, packageId, i.PartnerId, name, i.BidPrice, i.TechnicalScore, i.Rank, i.IsWinner, i.Note, userId });

    public async Task<bool> DeleteCompetitorAsync(long packageId, long id) =>
        await ExecAsync("DELETE FROM tnd.Competitor WHERE TenderPackageId = @packageId AND Id = @id", new { packageId, id }) == 1;
}

/// <summary>Tender status history and finished-package results (V046).</summary>
public sealed class TenderResultRepository(IDbSession db) : RepositoryBase(db), ITenderResultRepository
{
    public async Task<IReadOnlyList<TenderHistoryDto>> HistoryAsync(long packageId) =>
        (await QueryAsync<TenderHistoryDto>("""
            SELECT h.Id, h.FromStatus, h.ToStatus, h.ResultDate, h.BidPrice, h.Note, h.IsBackfill, h.CreatedAt, u.FullName AS CreatedByName
            FROM tnd.TenderStatusHistory h LEFT JOIN core.AppUser u ON u.Id = h.CreatedBy
            WHERE h.TenderPackageId = @packageId ORDER BY h.Id
            """, new { packageId })).ToList();

    public async Task<IReadOnlyList<TenderResultRow>> FinishedAsync(long tenantId, long companyId, DateOnly? from, DateOnly? to, long? investorId, int max) =>
        (await QueryAsync<TenderResultRow>("""
            SELECT TOP (@max) t.Id, t.PackageCode, t.PackageName, t.InvestorPartnerId, i.PartnerName AS InvestorName, t.EstimatedValue, t.BidPrice, t.ResultDate,
                   t.Status, t.ResultNote, t.ProjectId, p.ProjectCode
            FROM tnd.TenderPackage t JOIN core.Partner i ON i.Id = t.InvestorPartnerId LEFT JOIN prj.Project p ON p.Id = t.ProjectId
            WHERE t.TenantId = @tenantId AND t.CompanyId = @companyId AND t.IsDeleted = 0 AND t.Status IN (N'WON', N'LOST', N'CANCELLED')
              AND (@from IS NULL OR t.ResultDate >= @from) AND (@to IS NULL OR t.ResultDate <= @to)
              AND (@investorId IS NULL OR t.InvestorPartnerId = @investorId)
            ORDER BY t.ResultDate DESC, t.Id DESC
            """, new { tenantId, companyId, from, to, investorId, max })).ToList();

    public async Task<IReadOnlyList<TenderCompetitorRow>> CompetitorsAsync(IReadOnlyCollection<long> packageIds) =>
        (await QueryAsync<TenderCompetitorRow>($"""
            SELECT c.TenderPackageId, c.PartnerId, COALESCE(pt.PartnerName, c.CompetitorName) AS CompetitorName, c.BidPrice, c.IsWinner
            FROM tnd.Competitor c LEFT JOIN core.Partner pt ON pt.Id = c.PartnerId
            WHERE c.TenderPackageId IN (SELECT CAST(value AS bigint) FROM {SqlCompat.SplitCsv("@ids")} s)
            """, new { ids = SqlCompat.Csv(string.Join(',', packageIds)) })).ToList();
}
