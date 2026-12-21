using Conbase.Application.Abstractions;
using Conbase.Application.Projects;
using Conbase.Infrastructure.Data;
using Conbase.Infrastructure.Services;
using Conbase.Shared;

namespace Conbase.Infrastructure.Repositories;

public sealed class ProjectRepository(IDbSession db) : RepositoryBase(db), IProjectRepository
{
    private static readonly Dictionary<string, string> Sorts = new()
    {
        ["projectCode"] = "p.ProjectCode", ["projectName"] = "p.ProjectName", ["contractValue"] = "p.ContractValue", ["progressPercent"] = "p.ProgressPercent",
        ["plannedEndDate"] = "p.PlannedEndDate", ["startDate"] = "p.StartDate", ["status"] = "p.Status", ["investorName"] = "i.PartnerName",
    };

    public async Task<PagedResult<ProjectListItem>> ListAsync(long tenantId, long companyId, ProjectQuery q, ProjectScope scope, long userId, DateOnly today)
    {
        var where = $"""
            p.TenantId = @tenantId AND p.CompanyId = @companyId AND p.IsDeleted = 0
            AND (@search IS NULL OR p.ProjectCode LIKE @search OR p.ProjectName LIKE @search OR i.PartnerName LIKE @search OR p.Location LIKE @search)
            AND (@status IS NULL OR p.Status = @status)
            AND (@pm IS NULL OR p.ProjectManagerUserId = @pm)
            AND (@investor IS NULL OR p.InvestorPartnerId = @investor)
            AND {ScopeSql.ProjectPredicate}
            """;
        var p = ScopeSql.Params(scope, userId, new
        {
            tenantId, companyId, search = Like(q.Search), status = q.Status, pm = q.ProjectManagerUserId, investor = q.InvestorPartnerId, today, q.Offset, q.PageSize,
        });
        const string from = "FROM prj.Project p JOIN core.Partner i ON i.Id = p.InvestorPartnerId LEFT JOIN core.AppUser u ON u.Id = p.ProjectManagerUserId";
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) {from} WHERE {where}", p);
        var order = q.Sort is null || !Sorts.ContainsKey(q.Sort) ? "p.CreatedAt DESC" : q.ResolveSort(Sorts, "p.Id");
        var items = await QueryAsync<ProjectListItem>($"""
            SELECT p.Id, p.ProjectCode, p.ProjectName, p.InvestorPartnerId, i.PartnerName AS InvestorName, p.ContractValue, p.BudgetAmount, p.ProgressPercent,
                   p.StartDate, p.PlannedEndDate, p.ProjectManagerUserId, u.FullName AS ProjectManagerName, p.Status,
                   CAST(CASE WHEN p.Status = N'ACTIVE' AND p.PlannedEndDate < @today THEN 1 ELSE 0 END AS bit) AS IsDelayed
            {from} WHERE {where} ORDER BY {order}, p.Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<ProjectListItem>(items.ToList(), q.Page, q.PageSize, total);
    }

    private sealed record Row(long Id, string ProjectCode, string ProjectName, long InvestorPartnerId, string InvestorName, long? MainContractorPartnerId,
        string? MainContractorName, long? ProjectTypeId, string? ProjectTypeName, long? BranchId, string? BranchName, long? OpportunityId, string? Location,
        decimal ContractValue, decimal BudgetAmount, long CurrencyId, string CurrencyCode, DateOnly? StartDate, DateOnly? PlannedEndDate, DateOnly? ActualEndDate,
        long? ProjectManagerUserId, string? ProjectManagerName, decimal ProgressPercent, string? Description, string Status, string RowVersion, DateTime CreatedAt);

    public async Task<ProjectDetail?> GetAsync(long tenantId, long companyId, long id)
    {
        using var grid = await MultiAsync($"""
            SELECT p.Id, p.ProjectCode, p.ProjectName, p.InvestorPartnerId, i.PartnerName AS InvestorName, p.MainContractorPartnerId, mc.PartnerName AS MainContractorName,
                   p.ProjectTypeId, lt.ValueName AS ProjectTypeName, p.BranchId, b.BranchName, p.OpportunityId, p.Location, p.ContractValue, p.BudgetAmount,
                   p.CurrencyId, c.CurrencyCode, p.StartDate, p.PlannedEndDate, p.ActualEndDate, p.ProjectManagerUserId, u.FullName AS ProjectManagerName,
                   p.ProgressPercent, p.Description, p.Status, {RowVersionB64("p.RowVersion")} AS RowVersion, p.CreatedAt
            FROM prj.Project p
            JOIN core.Partner i ON i.Id = p.InvestorPartnerId
            JOIN core.Currency c ON c.Id = p.CurrencyId
            LEFT JOIN core.Partner mc ON mc.Id = p.MainContractorPartnerId
            LEFT JOIN core.LookupValue lt ON lt.Id = p.ProjectTypeId
            LEFT JOIN core.Branch b ON b.Id = p.BranchId
            LEFT JOIN core.AppUser u ON u.Id = p.ProjectManagerUserId
            WHERE p.TenantId = @tenantId AND p.CompanyId = @companyId AND p.Id = @id AND p.IsDeleted = 0;

            SELECT m.Id, m.UserId, u.FullName, u.Email, m.ProjectRole, m.FromDate, m.ToDate, m.IsActive
            FROM prj.ProjectMember m JOIN core.AppUser u ON u.Id = m.UserId WHERE m.ProjectId = @id AND m.IsActive = 1 ORDER BY m.ProjectRole, u.FullName;

            SELECT
              (SELECT COUNT(*) FROM ctr.Contract x WHERE x.ProjectId = @id AND x.IsDeleted = 0) AS Contracts,
              (SELECT COUNT(*) FROM est.Boq x WHERE x.ProjectId = @id AND x.IsDeleted = 0) AS Boqs,
              (SELECT COUNT(*) FROM pur.PurchaseRequest x WHERE x.ProjectId = @id AND x.IsDeleted = 0) AS PurchaseRequests,
              (SELECT COUNT(*) FROM pur.PurchaseOrder x WHERE x.ProjectId = @id AND x.IsDeleted = 0) AS PurchaseOrders,
              (SELECT COUNT(*) FROM sub.WorkPackage x WHERE x.ProjectId = @id AND x.IsDeleted = 0) AS WorkPackages,
              (SELECT COUNT(*) FROM acp.Acceptance x WHERE x.ProjectId = @id AND x.IsDeleted = 0) AS Acceptances,
              (SELECT COUNT(*) FROM doc.Document x WHERE x.ProjectId = @id AND x.IsDeleted = 0) AS Documents,
              (SELECT COUNT(*) FROM fin.Payable x WHERE x.ProjectId = @id AND x.IsDeleted = 0 AND x.Status IN (N'OPEN', N'PARTIALLY_PAID')) AS OpenPayables,
              (SELECT COUNT(*) FROM prj.Risk x WHERE x.ProjectId = @id AND x.IsDeleted = 0 AND x.Status <> N'CLOSED') AS Risks,
              (SELECT COUNT(*) FROM prj.ProjectTask x WHERE x.ProjectId = @id AND x.IsDeleted = 0 AND x.Status IN (N'TODO', N'IN_PROGRESS')) AS Tasks;

            SELECT c.Id, c.ContractNo, c.ContractName, c.ContractType, c.PartnerId, pt.PartnerName, c.CurrentValue, c.SignedDate, c.Status
            FROM prj.Project p JOIN ctr.Contract c ON c.Id = p.InvestorContractId JOIN core.Partner pt ON pt.Id = c.PartnerId
            WHERE p.Id = @id AND p.TenantId = @tenantId;
            """, new { tenantId, companyId, id });
        var r = await grid.ReadFirstOrDefaultAsync<Row>();
        if (r is null) return null;
        var members = (await grid.ReadAsync<ProjectMemberDto>()).ToList();
        var links = await grid.ReadFirstAsync<ProjectLinks>();
        var investorContract = await grid.ReadFirstOrDefaultAsync<ProjectContractRef>();
        return new ProjectDetail(r.Id, r.ProjectCode, r.ProjectName, r.InvestorPartnerId, r.InvestorName, r.MainContractorPartnerId, r.MainContractorName,
            r.ProjectTypeId, r.ProjectTypeName, r.BranchId, r.BranchName, r.OpportunityId, r.Location, r.ContractValue, r.BudgetAmount, r.CurrencyId,
            r.CurrencyCode, r.StartDate, r.PlannedEndDate, r.ActualEndDate, r.ProjectManagerUserId, r.ProjectManagerName, r.ProgressPercent, r.Description,
            r.Status, r.RowVersion, r.CreatedAt, members, links, investorContract);
    }

    public async Task<bool> CodeExistsAsync(long companyId, string code, long? excludeId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM prj.Project WHERE CompanyId = @companyId AND ProjectCode = @code AND IsDeleted = 0 AND (@excludeId IS NULL OR Id <> @excludeId)",
            new { companyId, code, excludeId }) > 0;

    public Task<long> InsertAsync(long tenantId, long companyId, ProjectInput i, long currencyId, long userId) =>
        ScalarAsync<long>("""
            INSERT prj.Project(TenantId, CompanyId, ProjectCode, ProjectName, InvestorPartnerId, MainContractorPartnerId, ProjectTypeId, BranchId, OpportunityId,
                Location, ContractValue, BudgetAmount, CurrencyId, StartDate, PlannedEndDate, ProjectManagerUserId, Description, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @companyId, @ProjectCode, @ProjectName, @InvestorPartnerId, @MainContractorPartnerId, @ProjectTypeId, @BranchId, @OpportunityId,
                @Location, @ContractValue, @BudgetAmount, @currencyId, @StartDate, @PlannedEndDate, @ProjectManagerUserId, @Description, @userId)
            """, new { tenantId, companyId, i.ProjectCode, i.ProjectName, i.InvestorPartnerId, i.MainContractorPartnerId, i.ProjectTypeId, i.BranchId, i.OpportunityId,
                i.Location, i.ContractValue, i.BudgetAmount, currencyId, i.StartDate, i.PlannedEndDate, i.ProjectManagerUserId, i.Description, userId });

    public async Task<bool> UpdateAsync(long tenantId, long companyId, long id, ProjectInput i, long currencyId, byte[] rowVersion, long userId) =>
        await ExecAsync("""
            UPDATE prj.Project SET ProjectCode = @ProjectCode, ProjectName = @ProjectName, InvestorPartnerId = @InvestorPartnerId, MainContractorPartnerId = @MainContractorPartnerId,
                ProjectTypeId = @ProjectTypeId, BranchId = @BranchId, OpportunityId = @OpportunityId, Location = @Location, ContractValue = @ContractValue,
                BudgetAmount = CASE WHEN EXISTS (SELECT 1 FROM fin.Budget bg WHERE bg.ProjectId = prj.Project.Id AND bg.IsCurrent = 1 AND bg.IsDeleted = 0) THEN BudgetAmount ELSE @BudgetAmount END, CurrencyId = @currencyId, StartDate = @StartDate, PlannedEndDate = @PlannedEndDate,
                ProjectManagerUserId = @ProjectManagerUserId, Description = @Description, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id = @id AND RowVersion = @rowVersion AND IsDeleted = 0
            """, new { tenantId, companyId, id, rowVersion, i.ProjectCode, i.ProjectName, i.InvestorPartnerId, i.MainContractorPartnerId, i.ProjectTypeId, i.BranchId,
                i.OpportunityId, i.Location, i.ContractValue, i.BudgetAmount, currencyId, i.StartDate, i.PlannedEndDate, i.ProjectManagerUserId, i.Description, userId }) == 1;

    public Task SetStatusAsync(long id, string status, DateOnly? actualEndDate, long userId) =>
        ExecAsync("UPDATE prj.Project SET Status = @status, ActualEndDate = COALESCE(@actualEndDate, ActualEndDate), UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @id",
            new { id, status, actualEndDate, userId });

    public async Task<bool> TransitionStatusAsync(long id, string from, string to, DateOnly? actualEndDate, long userId) =>
        await ExecAsync("""
            UPDATE prj.Project SET Status = @to, ActualEndDate = COALESCE(@actualEndDate, ActualEndDate), UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id AND Status = @from AND IsDeleted = 0
            """, new { id, from, to, actualEndDate, userId }) == 1;

    public async Task<ProjectOpenItems> OpenItemsAsync(long projectId)
    {
        // W2: the first 20 open documents of each kind are listed too (error details); the counts stay exact. BAD-018: equipment on site
        using var g = await MultiAsync("""
            SELECT
                (SELECT COUNT(*) FROM acp.Acceptance WHERE ProjectId = @projectId AND IsDeleted = 0 AND Status IN (N'DRAFT', N'PENDING_APPROVAL')) AS Acceptances,
                (SELECT COUNT(*) FROM acp.PaymentClaim WHERE ProjectId = @projectId AND IsDeleted = 0 AND Status IN (N'DRAFT', N'PENDING_APPROVAL', N'SUBMITTED')) AS PaymentClaims,
                (SELECT COUNT(*) FROM ops.NonConformance WHERE ProjectId = @projectId AND IsDeleted = 0 AND Status IN (N'OPEN', N'IN_PROGRESS')) AS Ncrs,
                (SELECT COUNT(*) FROM acp.FinalSettlement s JOIN ctr.Contract c ON c.Id = s.ContractId
                  WHERE c.ProjectId = @projectId AND s.IsDeleted = 0 AND s.Status IN (N'DRAFT', N'PENDING_APPROVAL')) AS FinalSettlements,
                (SELECT COUNT(DISTINCT a.EquipmentId) FROM eqp.Assignment a JOIN eqp.Equipment e ON e.Id = a.EquipmentId
                  WHERE a.ProjectId = @projectId AND a.Status = N'ACTIVE' AND e.IsDeleted = 0) AS Equipment;

            SELECT Kind, Id, DocNo, Status FROM (
                SELECT TOP 20 N'acceptances' AS Kind, Id, AcceptanceNo AS DocNo, Status FROM acp.Acceptance
                WHERE ProjectId = @projectId AND IsDeleted = 0 AND Status IN (N'DRAFT', N'PENDING_APPROVAL') ORDER BY Id
            ) a
            UNION ALL SELECT Kind, Id, DocNo, Status FROM (
                SELECT TOP 20 N'paymentClaims' AS Kind, Id, ClaimNo AS DocNo, Status FROM acp.PaymentClaim
                WHERE ProjectId = @projectId AND IsDeleted = 0 AND Status IN (N'DRAFT', N'PENDING_APPROVAL', N'SUBMITTED') ORDER BY Id
            ) b
            UNION ALL SELECT Kind, Id, DocNo, Status FROM (
                SELECT TOP 20 N'ncrs' AS Kind, Id, NcrNo AS DocNo, Status FROM ops.NonConformance
                WHERE ProjectId = @projectId AND IsDeleted = 0 AND Status IN (N'OPEN', N'IN_PROGRESS') ORDER BY Id
            ) n
            UNION ALL SELECT Kind, Id, DocNo, Status FROM (
                SELECT TOP 20 N'finalSettlements' AS Kind, c.Id, c.ContractNo AS DocNo, s.Status FROM acp.FinalSettlement s JOIN ctr.Contract c ON c.Id = s.ContractId
                WHERE c.ProjectId = @projectId AND s.IsDeleted = 0 AND s.Status IN (N'DRAFT', N'PENDING_APPROVAL') ORDER BY s.Id
            ) f
            UNION ALL SELECT Kind, Id, DocNo, Status FROM (
                SELECT TOP 20 N'equipment' AS Kind, e.Id, e.EquipmentCode AS DocNo, N'IN_USE' AS Status FROM eqp.Equipment e
                WHERE e.IsDeleted = 0 AND EXISTS (SELECT 1 FROM eqp.Assignment a WHERE a.EquipmentId = e.Id AND a.ProjectId = @projectId AND a.Status = N'ACTIVE')
                ORDER BY e.EquipmentCode
            ) q;
            """, new { projectId });
        var counts = await g.ReadFirstOrDefaultAsync<ProjectOpenItems>() ?? new ProjectOpenItems(0, 0, 0, 0, 0);
        return counts with { Items = (await g.ReadAsync<ProjectOpenItem>()).ToList() };
    }

    public async Task<bool> IsInScopeAsync(long tenantId, long companyId, long id, ProjectScope scope, long userId) =>
        await ScalarAsync<int>($"SELECT COUNT(*) FROM prj.Project p WHERE p.TenantId = @tenantId AND p.CompanyId = @companyId AND p.Id = @id AND p.IsDeleted = 0 AND {ScopeSql.ProjectPredicate}",
            ScopeSql.Params(scope, userId, new { tenantId, companyId, id })) > 0;

    public Task<long?> FindCurrencyIdAsync(string code) => FirstAsync<long?>("SELECT Id FROM core.Currency WHERE CurrencyCode = @code", new { code });

    public async Task<bool> LookupValueValidAsync(long tenantId, long id, string typeCode) =>
        await ScalarAsync<int>("""
            SELECT COUNT(*) FROM core.LookupValue v JOIN core.LookupType t ON t.Id = v.LookupTypeId
            WHERE v.Id = @id AND t.TypeCode = @typeCode AND v.IsActive = 1 AND (v.TenantId IS NULL OR v.TenantId = @tenantId)
            """, new { tenantId, id, typeCode }) > 0;

    public async Task<bool> BranchValidAsync(long tenantId, long companyId, long id) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM core.Branch WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id = @id AND IsDeleted = 0 AND Status = N'ACTIVE'",
            new { tenantId, companyId, id }) > 0;

    public async Task<bool> UserValidAsync(long tenantId, long id) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM core.AppUser WHERE TenantId = @tenantId AND Id = @id AND IsDeleted = 0 AND Status = N'ACTIVE' AND UserType = N'INTERNAL'",
            new { tenantId, id }) > 0;

    public async Task<bool> OpportunityValidAsync(long tenantId, long companyId, long id) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM crm.Opportunity WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id = @id AND IsDeleted = 0",
            new { tenantId, companyId, id }) > 0;

    public Task<long> AddMemberAsync(long tenantId, long projectId, MemberInput i, long userId) =>
        ScalarAsync<long>("""
            INSERT prj.ProjectMember(TenantId, ProjectId, UserId, ProjectRole, FromDate, ToDate, CreatedBy)
            OUTPUT inserted.Id VALUES (@tenantId, @projectId, @MemberUserId, @ProjectRole, @FromDate, @ToDate, @createdBy)
            """, new { tenantId, projectId, MemberUserId = i.UserId, i.ProjectRole, i.FromDate, i.ToDate, createdBy = userId });

    public async Task<bool> MemberExistsAsync(long projectId, long userId, string role) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM prj.ProjectMember WHERE ProjectId = @projectId AND UserId = @userId AND ProjectRole = @role", new { projectId, userId, role }) > 0;

    public async Task<bool> RemoveMemberAsync(long projectId, long memberId) =>
        await ExecAsync("DELETE FROM prj.ProjectMember WHERE ProjectId = @projectId AND Id = @memberId", new { projectId, memberId }) == 1;

    public async Task<bool> HasTransactionsAsync(long projectId) =>
        await ScalarAsync<int>("""
            SELECT CASE WHEN
                EXISTS (SELECT 1 FROM ctr.Contract WHERE ProjectId = @projectId) OR EXISTS (SELECT 1 FROM est.Boq WHERE ProjectId = @projectId)
             OR EXISTS (SELECT 1 FROM pur.PurchaseRequest WHERE ProjectId = @projectId) OR EXISTS (SELECT 1 FROM pur.PurchaseOrder WHERE ProjectId = @projectId)
             OR EXISTS (SELECT 1 FROM pur.Rfq WHERE ProjectId = @projectId) OR EXISTS (SELECT 1 FROM sub.WorkPackage WHERE ProjectId = @projectId)
             OR EXISTS (SELECT 1 FROM inv.StockDocument WHERE ProjectId = @projectId) OR EXISTS (SELECT 1 FROM acp.Acceptance WHERE ProjectId = @projectId)
             OR EXISTS (SELECT 1 FROM fin.Payable WHERE ProjectId = @projectId) OR EXISTS (SELECT 1 FROM fin.Receivable WHERE ProjectId = @projectId)
             OR EXISTS (SELECT 1 FROM fin.ProjectLedger WHERE ProjectId = @projectId) OR EXISTS (SELECT 1 FROM ops.SiteDiary WHERE ProjectId = @projectId)
             OR EXISTS (SELECT 1 FROM doc.Document WHERE ProjectId = @projectId AND IsDeleted = 0)
             OR EXISTS (SELECT 1 FROM wf.WorkflowInstance WHERE ProjectId = @projectId AND Status IN (N'PENDING', N'APPROVED'))
            THEN 1 ELSE 0 END
            """, new { projectId }) == 1;

    public Task SoftDeleteAsync(long id, long userId) =>
        ExecAsync("UPDATE prj.Project SET IsDeleted = 1, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @id", new { id, userId });

    public Task<InvestorContractCandidate?> InvestorContractCandidateAsync(long tenantId, long companyId, long contractId) =>
        FirstAsync<InvestorContractCandidate?>("""
            SELECT Id, ProjectId, ContractNo, ContractType, PartnerId, Status FROM ctr.Contract
            WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id = @contractId AND IsDeleted = 0
            """, new { tenantId, companyId, contractId });

    public Task SetInvestorContractAsync(long projectId, long? contractId, long userId) =>
        ExecAsync("""
            UPDATE p SET InvestorContractId = @contractId, ContractValue = COALESCE(c.CurrentValue, p.ContractValue), UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            FROM prj.Project p LEFT JOIN ctr.Contract c ON c.Id = @contractId
            WHERE p.Id = @projectId
            """, new { projectId, contractId, userId });
}
