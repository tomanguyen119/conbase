using Conbase.Application.Abstractions;
using Conbase.Application.Purchasing;
using Conbase.Infrastructure.Data;
using Conbase.Infrastructure.Services;
using Conbase.Shared;

namespace Conbase.Infrastructure.Repositories;

public sealed class PurchasePlanRepository(IDbSession db) : RepositoryBase(db), IPurchasePlanRepository
{
    /// <summary>Request line l is in another plan that is still active.</summary>
    private const string PlannedElsewhere = """
        EXISTS (SELECT 1 FROM pur.PurchasePlanLine x JOIN pur.PurchasePlan pp ON pp.Id = x.PlanId
                WHERE x.PrLineId = l.Id AND pp.Status IN (N'DRAFT', N'APPROVED') AND pp.IsDeleted = 0 AND (@excludePlanId IS NULL OR pp.Id <> @excludePlanId))
        """;

    /// <summary>Derived progress of plan line pl against its request line l (see <see cref="PurchasePlanLineDto"/>).</summary>
    private static readonly string Progress = $"""
        CASE WHEN l.Id IS NULL THEN N'NOT_STARTED'
             WHEN l.OrderedQuantity >= pl.Quantity THEN N'DONE'
             WHEN {PurchaseSql.PrLineReserved} > 0 OR {HasRfq} = 1 THEN N'IN_PROGRESS'
             ELSE N'NOT_STARTED' END
        """;

    private const string HasRfq = """
        CAST(CASE WHEN EXISTS (SELECT 1 FROM pur.RfqLine rl JOIN pur.Rfq q ON q.Id = rl.RfqId
                               WHERE rl.PrLineId = l.Id AND q.IsDeleted = 0 AND q.Status <> N'CANCELLED') THEN 1 ELSE 0 END AS bit)
        """;

    private static readonly Dictionary<string, string> Sorts = new()
    {
        ["planNo"] = "pp.PlanNo", ["periodFrom"] = "pp.PeriodFrom", ["periodTo"] = "pp.PeriodTo", ["status"] = "pp.Status", ["projectName"] = "p.ProjectName",
    };

    public async Task<PagedResult<PurchasePlanListItem>> ListAsync(long tenantId, long companyId, PurchasePlanQuery q, ProjectScope scope, long userId)
    {
        var where = $"""
            pp.TenantId = @tenantId AND pp.CompanyId = @companyId AND pp.IsDeleted = 0 AND p.IsDeleted = 0
            AND (@projectId IS NULL OR pp.ProjectId = @projectId) AND (@status IS NULL OR pp.Status = @status)
            AND (@search IS NULL OR pp.PlanNo LIKE @search OR pp.Title LIKE @search OR p.ProjectName LIKE @search OR p.ProjectCode LIKE @search)
            AND {ScopeSql.ProjectPredicate}
            """;
        const string from = "FROM pur.PurchasePlan pp JOIN prj.Project p ON p.Id = pp.ProjectId LEFT JOIN core.AppUser cb ON cb.Id = pp.CreatedBy";
        var p = ScopeSql.Params(scope, userId, new { tenantId, companyId, projectId = q.ProjectId, status = q.Status, search = Like(q.Search), q.Offset, q.PageSize,
            excludePoId = (long?)null });
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) {from} WHERE {where}", p);
        var order = q.Sort is null || !Sorts.ContainsKey(q.Sort) ? "pp.CreatedAt DESC" : q.ResolveSort(Sorts, "pp.Id");
        var items = await QueryAsync<PurchasePlanListItem>($"""
            SELECT pp.Id, pp.PlanNo, pp.Title, pp.ProjectId, p.ProjectCode, p.ProjectName, pp.PeriodFrom, pp.PeriodTo,
                   (SELECT COUNT(*) FROM pur.PurchasePlanLine x WHERE x.PlanId = pp.Id) AS Lines,
                   (SELECT COUNT(DISTINCT x.BuyerUserId) FROM pur.PurchasePlanLine x WHERE x.PlanId = pp.Id) AS Buyers,
                   (SELECT COUNT(*) FROM pur.PurchasePlanLine x JOIN pur.PurchaseRequestLine rl ON rl.Id = x.PrLineId
                    WHERE x.PlanId = pp.Id AND rl.OrderedQuantity >= x.Quantity) AS DoneLines,
                   pp.Status, pp.CreatedAt, cb.FullName AS CreatedByName
            {from} WHERE {where} ORDER BY {order}, pp.Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<PurchasePlanListItem>(items.ToList(), q.Page, q.PageSize, total);
    }

    private const string HeadSelect = "SELECT pp.Id, pp.TenantId, pp.CompanyId, pp.PlanNo, pp.ProjectId, pp.Status, pp.CreatedBy FROM pur.PurchasePlan pp";

    public Task<PurchasePlanHeadRow?> GetHeadAsync(long tenantId, long companyId, long id, bool forUpdate = false) =>
        FirstAsync<PurchasePlanHeadRow?>($"""
            {(forUpdate ? HeadSelect + " WITH (UPDLOCK, ROWLOCK)" : HeadSelect)}
            WHERE pp.TenantId = @tenantId AND pp.CompanyId = @companyId AND pp.Id = @id AND pp.IsDeleted = 0
            """, new { tenantId, companyId, id });

    private sealed record DetailRow(long Id, string PlanNo, string? Title, long ProjectId, string ProjectCode, string ProjectName, DateOnly PeriodFrom, DateOnly PeriodTo,
        string? Note, string Status, DateTime? IssuedAt, string? IssuedByName, string RowVersion, DateTime CreatedAt, long? CreatedBy, string? CreatedByName);

    private static readonly string LineSelect = $"""
        SELECT pl.Id, ISNULL(pl.[LineNo], 0) AS [LineNo], pl.PrLineId, l.PrId, pr.PrNo, pl.MaterialId, m.MaterialCode, m.MaterialName, cat.CategoryName, u.UomCode,
               pl.Quantity, pl.PlannedDate, pl.BuyerUserId, bu.FullName AS BuyerName, pl.Method, pl.ContractId, ct.ContractNo, pl.Note,
               CASE WHEN l.Id IS NULL THEN 0 ELSE {PurchaseSql.PrLineReserved} END AS ReservedQuantity, ISNULL(l.OrderedQuantity, 0) AS OrderedQuantity,
               CASE WHEN l.Id IS NULL THEN CAST(0 AS bit) ELSE {HasRfq} END AS HasRfq, {Progress} AS Progress
        FROM pur.PurchasePlanLine pl JOIN mat.Material m ON m.Id = pl.MaterialId JOIN mat.Uom u ON u.Id = pl.UomId
        LEFT JOIN mat.Category cat ON cat.Id = m.CategoryId LEFT JOIN pur.PurchaseRequestLine l ON l.Id = pl.PrLineId
        LEFT JOIN pur.PurchaseRequest pr ON pr.Id = l.PrId LEFT JOIN core.AppUser bu ON bu.Id = pl.BuyerUserId LEFT JOIN ctr.Contract ct ON ct.Id = pl.ContractId
        """;

    public async Task<PurchasePlanDetail?> GetAsync(long tenantId, long id)
    {
        using var g = await MultiAsync($"""
            SELECT pp.Id, pp.PlanNo, pp.Title, pp.ProjectId, p.ProjectCode, p.ProjectName, pp.PeriodFrom, pp.PeriodTo, pp.Note, pp.Status, pp.IssuedAt,
                   ib.FullName AS IssuedByName, {RowVersionB64("pp.RowVersion")} AS RowVersion, pp.CreatedAt, pp.CreatedBy, cb.FullName AS CreatedByName
            FROM pur.PurchasePlan pp JOIN prj.Project p ON p.Id = pp.ProjectId LEFT JOIN core.AppUser ib ON ib.Id = pp.IssuedBy
            LEFT JOIN core.AppUser cb ON cb.Id = pp.CreatedBy
            WHERE pp.TenantId = @tenantId AND pp.Id = @id AND pp.IsDeleted = 0;

            {LineSelect} WHERE pl.PlanId = @id ORDER BY pl.[LineNo], pl.Id;
            """, new { tenantId, id, excludePoId = (long?)null });
        var r = await g.ReadFirstOrDefaultAsync<DetailRow>();
        if (r is null) return null;
        var lines = (await g.ReadAsync<PurchasePlanLineDto>()).ToList();
        return new PurchasePlanDetail(r.Id, r.PlanNo, r.Title, r.ProjectId, r.ProjectCode, r.ProjectName, r.PeriodFrom, r.PeriodTo, r.Note, r.Status, r.IssuedAt,
            r.IssuedByName, r.RowVersion, r.CreatedAt, r.CreatedBy, r.CreatedByName, lines);
    }

    public async Task<IReadOnlyList<PurchasePlanLineRow>> LinesAsync(long planId) =>
        (await QueryAsync<PurchasePlanLineRow>("""
            SELECT pl.Id, pl.PrLineId, pl.BuyerUserId, pl.Method, pl.ContractId, m.MaterialName
            FROM pur.PurchasePlanLine pl JOIN mat.Material m ON m.Id = pl.MaterialId WHERE pl.PlanId = @planId ORDER BY pl.[LineNo], pl.Id
            """, new { planId })).ToList();

    public async Task<IReadOnlyList<PurchasePlanCandidate>> CandidatesAsync(long tenantId, long companyId, long projectId, long? excludePlanId) =>
        (await QueryAsync<PurchasePlanCandidate>($"""
            SELECT l.Id AS PrLineId, r.Id AS PrId, r.PrNo, l.MaterialId, m.MaterialCode, m.MaterialName, m.CategoryId, cat.CategoryName, u.UomCode,
                   l.Quantity - {PurchaseSql.PrLineReserved} AS RemainingQuantity, COALESCE(l.RequiredDate, r.RequiredDate) AS RequiredDate,
                   br.BuyerUserId AS SuggestedBuyerUserId, bu.FullName AS SuggestedBuyerName
            FROM pur.PurchaseRequestLine l JOIN pur.PurchaseRequest r ON r.Id = l.PrId JOIN mat.Material m ON m.Id = l.MaterialId JOIN mat.Uom u ON u.Id = l.UomId
            LEFT JOIN mat.Category cat ON cat.Id = m.CategoryId
            LEFT JOIN pur.BuyerRule br ON br.CompanyId = r.CompanyId AND br.CategoryId = m.CategoryId LEFT JOIN core.AppUser bu ON bu.Id = br.BuyerUserId
            WHERE r.TenantId = @tenantId AND r.CompanyId = @companyId AND r.ProjectId = @projectId AND r.IsDeleted = 0
              AND r.Status IN (N'APPROVED', N'PARTIALLY_ORDERED') AND r.RequestType = N'PURCHASE' AND l.Quantity - {PurchaseSql.PrLineReserved} > 0 AND NOT {PlannedElsewhere}
            ORDER BY COALESCE(l.RequiredDate, r.RequiredDate), r.PrNo, l.[LineNo]
            """, new { tenantId, companyId, projectId, excludePlanId, excludePoId = (long?)null })).ToList();

    public Task<PrLineForPlan?> PrLineAsync(long tenantId, long companyId, long prLineId, long? excludePlanId) =>
        FirstAsync<PrLineForPlan?>($"""
            SELECT l.Id, l.PrId, r.PrNo, r.ProjectId, r.Status AS PrStatus, l.MaterialId, l.UomId, l.Quantity, {PurchaseSql.PrLineReserved} AS Reserved, l.BoqItemId,
                   CAST(CASE WHEN {PlannedElsewhere} THEN 1 ELSE 0 END AS bit) AS PlannedElsewhere
            FROM pur.PurchaseRequestLine l JOIN pur.PurchaseRequest r ON r.Id = l.PrId
            WHERE l.TenantId = @tenantId AND r.CompanyId = @companyId AND l.Id = @prLineId AND r.IsDeleted = 0 AND r.RequestType = N'PURCHASE'
            """, new { tenantId, companyId, prLineId, excludePlanId, excludePoId = (long?)null });

    public async Task<bool> InternalUserAsync(long tenantId, long userId) =>
        await ScalarAsync<int>("""
            SELECT COUNT(*) FROM core.AppUser WHERE TenantId = @tenantId AND Id = @userId AND IsDeleted = 0 AND Status = N'ACTIVE' AND UserType = N'INTERNAL'
            """, new { tenantId, userId }) > 0;

    public async Task<IReadOnlyList<BuyerOption>> BuyersAsync(long tenantId, string? search) =>
        (await QueryAsync<BuyerOption>("""
            SELECT TOP 30 Id, FullName, Username FROM core.AppUser
            WHERE TenantId = @tenantId AND IsDeleted = 0 AND Status = N'ACTIVE' AND UserType = N'INTERNAL'
              AND (@search IS NULL OR FullName LIKE @like OR Username LIKE @like)
            ORDER BY FullName
            """, new { tenantId, search, like = search == null ? null : Like(search) })).ToList();

    public async Task<bool> FrameworkUsableAsync(long tenantId, long companyId, long contractId) =>
        await ScalarAsync<int>("""
            SELECT COUNT(*) FROM ctr.Contract WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id = @contractId AND IsDeleted = 0
              AND IsFramework = 1 AND Status = N'ACTIVE'
            """, new { tenantId, companyId, contractId }) > 0;

    public Task<long> InsertAsync(long tenantId, long companyId, string planNo, PurchasePlanInput i, DateOnly from, DateOnly to, long userId) =>
        ScalarAsync<long>("""
            INSERT pur.PurchasePlan(TenantId, CompanyId, PlanNo, ProjectId, PeriodFrom, PeriodTo, Title, Note, Status, CreatedBy)
            OUTPUT inserted.Id VALUES (@tenantId, @companyId, @planNo, @ProjectId, @from, @to, @Title, @Note, N'DRAFT', @userId)
            """, new { tenantId, companyId, planNo, i.ProjectId, from, to, i.Title, i.Note, userId });

    public async Task<bool> UpdateAsync(long id, PurchasePlanInput i, DateOnly from, DateOnly to, byte[] rowVersion, long userId) =>
        await ExecAsync("""
            UPDATE pur.PurchasePlan SET PeriodFrom = @from, PeriodTo = @to, Title = @Title, Note = @Note, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id AND RowVersion = @rowVersion AND Status = N'DRAFT' AND IsDeleted = 0
            """, new { id, from, to, i.Title, i.Note, rowVersion, userId }) == 1;

    public async Task ReplaceLinesAsync(long tenantId, long planId, IReadOnlyList<CleanPlanLine> lines, long userId)
    {
        await ExecAsync("DELETE FROM pur.PurchasePlanLine WHERE PlanId = @planId", new { planId });
        for (var n = 0; n < lines.Count; n++)
        {
            var l = lines[n];
            await ExecAsync("""
                INSERT pur.PurchasePlanLine(TenantId, PlanId, [LineNo], PrLineId, MaterialId, UomId, Quantity, PlannedDate, BoqItemId, BuyerUserId, Method, ContractId,
                    Note, CreatedBy)
                VALUES (@tenantId, @planId, @lineNo, @PrLineId, @MaterialId, @UomId, @Quantity, @PlannedDate, @BoqItemId, @BuyerUserId, @Method, @ContractId, @Note, @userId)
                """, new { tenantId, planId, lineNo = n + 1, l.PrLineId, l.MaterialId, l.UomId, l.Quantity, l.PlannedDate, l.BoqItemId, l.BuyerUserId, l.Method,
                l.ContractId, l.Note, userId });
        }
    }

    public async Task<bool> SetStatusAsync(long id, string from, string to, long userId, bool issued = false) =>
        await ExecAsync("""
            UPDATE pur.PurchasePlan SET Status = @to, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId,
                IssuedAt = CASE WHEN @issued = 1 THEN sysutcdatetime() ELSE IssuedAt END, IssuedBy = CASE WHEN @issued = 1 THEN @userId ELSE IssuedBy END
            WHERE Id = @id AND Status = @from AND IsDeleted = 0
            """, new { id, from, to, userId, issued }) == 1;

    public async Task<bool> AssignLineAsync(long planId, long lineId, PurchasePlanLineAssignInput i, long userId) =>
        await ExecAsync("""
            UPDATE pur.PurchasePlanLine SET BuyerUserId = @BuyerUserId, Method = @Method, ContractId = @ContractId, PlannedDate = @PlannedDate, Note = @Note,
                UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @lineId AND PlanId = @planId
            """, new { planId, lineId, i.BuyerUserId, i.Method, i.ContractId, i.PlannedDate, i.Note, userId }) == 1;

    public async Task<PagedResult<MyPurchaseTask>> MyTasksAsync(long tenantId, long companyId, long userId, MyTaskQuery q, DateOnly today)
    {
        var where = """
            pp.TenantId = @tenantId AND pp.CompanyId = @companyId AND pp.IsDeleted = 0 AND pp.Status = N'APPROVED' AND pl.BuyerUserId = @userId
            AND (@openOnly = 0 OR l.Id IS NULL OR l.OrderedQuantity < pl.Quantity)
            AND (@search IS NULL OR m.MaterialName LIKE @search OR m.MaterialCode LIKE @search OR pp.PlanNo LIKE @search OR pr.PrNo LIKE @search
                 OR p.ProjectCode LIKE @search)
            """;
        const string from = """
            FROM pur.PurchasePlanLine pl JOIN pur.PurchasePlan pp ON pp.Id = pl.PlanId JOIN prj.Project p ON p.Id = pp.ProjectId
            JOIN mat.Material m ON m.Id = pl.MaterialId JOIN mat.Uom u ON u.Id = pl.UomId LEFT JOIN pur.PurchaseRequestLine l ON l.Id = pl.PrLineId
            LEFT JOIN pur.PurchaseRequest pr ON pr.Id = l.PrId LEFT JOIN ctr.Contract ct ON ct.Id = pl.ContractId
            """;
        var p = new { tenantId, companyId, userId, openOnly = q.OpenOnly, search = Like(q.Search), today, q.Offset, q.PageSize, excludePoId = (long?)null };
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) {from} WHERE {where}", p);
        var items = await QueryAsync<MyPurchaseTask>($"""
            SELECT pl.Id AS PlanLineId, pp.Id AS PlanId, pp.PlanNo, pp.ProjectId, p.ProjectCode, p.ProjectName, l.PrId, pr.PrNo, pl.MaterialId, m.MaterialCode,
                   m.MaterialName, u.UomCode, pl.Quantity, CASE WHEN l.Id IS NULL THEN 0 ELSE {PurchaseSql.PrLineReserved} END AS ReservedQuantity,
                   ISNULL(l.OrderedQuantity, 0) AS OrderedQuantity, pl.PlannedDate, pl.Method, pl.ContractId, ct.ContractNo, pl.Note,
                   CASE WHEN l.Id IS NULL THEN CAST(0 AS bit) ELSE {HasRfq} END AS HasRfq, {Progress} AS Progress,
                   CAST(CASE WHEN pl.PlannedDate < @today AND (l.Id IS NULL OR l.OrderedQuantity < pl.Quantity) THEN 1 ELSE 0 END AS bit) AS IsOverdue
            {from} WHERE {where}
            ORDER BY CASE WHEN pl.PlannedDate IS NULL THEN 1 ELSE 0 END, pl.PlannedDate, pp.PlanNo, pl.[LineNo]
            OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<MyPurchaseTask>(items.ToList(), q.Page, q.PageSize, total);
    }

    public async Task<IReadOnlyList<BuyerRuleDto>> RulesAsync(long tenantId, long companyId) =>
        (await QueryAsync<BuyerRuleDto>("""
            SELECT br.Id, br.CategoryId, c.CategoryCode, c.CategoryName, br.BuyerUserId, u.FullName AS BuyerName
            FROM pur.BuyerRule br JOIN mat.Category c ON c.Id = br.CategoryId JOIN core.AppUser u ON u.Id = br.BuyerUserId
            WHERE br.TenantId = @tenantId AND br.CompanyId = @companyId ORDER BY c.SortOrder, c.CategoryName
            """, new { tenantId, companyId })).ToList();

    public async Task<bool> CategoryExistsAsync(long tenantId, long categoryId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM mat.Category WHERE TenantId = @tenantId AND Id = @categoryId AND IsDeleted = 0", new { tenantId, categoryId }) > 0;

    public Task UpsertRuleAsync(long tenantId, long companyId, BuyerRuleInput i, long userId) =>
        ExecAsync("""
            MERGE pur.BuyerRule WITH (HOLDLOCK) AS t
            USING (SELECT @companyId AS CompanyId, @CategoryId AS CategoryId) AS s ON t.CompanyId = s.CompanyId AND t.CategoryId = s.CategoryId
            WHEN MATCHED THEN UPDATE SET BuyerUserId = @BuyerUserId, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHEN NOT MATCHED THEN INSERT (TenantId, CompanyId, CategoryId, BuyerUserId, CreatedBy) VALUES (@tenantId, @companyId, @CategoryId, @BuyerUserId, @userId);
            """, new { tenantId, companyId, i.CategoryId, i.BuyerUserId, userId });

    public async Task<bool> DeleteRuleAsync(long companyId, long id) =>
        await ExecAsync("DELETE FROM pur.BuyerRule WHERE CompanyId = @companyId AND Id = @id", new { companyId, id }) == 1;
}
