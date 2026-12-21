using Conbase.Application.Abstractions;
using Conbase.Application.Group;
using Conbase.Infrastructure.Data;

namespace Conbase.Infrastructure.Repositories;

/// <summary>
/// Đợt 7 – group consolidation reads (BAD-015). Figures come from the Report Studio views the per-company reports use (rpt.vw_ProjectLedger,
/// rpt.vw_Receivable, rpt.vw_Payable, rpt.vw_Project) and from the bank account balance expression of <see cref="FinanceRepository"/>; this class only
/// groups them by company and splits off the intercompany part (partner linked to another company of the same view). SQL Server 2014 compatible.
/// </summary>
public sealed class GroupRepository(IDbSession db) : RepositoryBase(db), IGroupRepository
{
    /// <summary>Partner <c>pt</c> is another company of the view (@ids) than the row's company <c>v</c>.</summary>
    private const string Intercompany = "pt.LinkedCompanyId IN @ids AND pt.LinkedCompanyId <> v.CompanyId";

    public async Task<IReadOnlyList<GroupCompanyRef>> AssignedCompaniesAsync(long tenantId, long userId) =>
        (await QueryAsync<GroupCompanyRef>("""
            SELECT c.Id AS CompanyId, c.CompanyCode, c.CompanyName, cu.CurrencyCode, c.ParentCompanyId
            FROM core.UserCompany uc
            JOIN core.Company c ON c.Id = uc.CompanyId
            JOIN core.Currency cu ON cu.Id = c.BaseCurrencyId
            WHERE uc.UserId = @userId AND c.TenantId = @tenantId AND c.IsDeleted = 0 AND c.Status = N'ACTIVE'
            ORDER BY c.CompanyCode, c.Id
            """, new { tenantId, userId })).ToList();

    public async Task<IReadOnlyList<GroupLedgerRow>> LedgerAsync(long tenantId, IReadOnlyList<long> companyIds) =>
        (await QueryAsync<GroupLedgerRow>($"""
            SELECT v.CompanyId, v.Category, v.Stage, SUM(v.Amount) AS Total,
                   SUM(CASE WHEN {Intercompany} THEN v.Amount ELSE 0 END) AS Intercompany
            FROM rpt.vw_ProjectLedger v LEFT JOIN core.Partner pt ON pt.Id = v.PartnerId
            WHERE v.TenantId = @tenantId AND v.CompanyId IN @ids
            GROUP BY v.CompanyId, v.Category, v.Stage
            """, new { tenantId, ids = companyIds })).ToList();

    public async Task<IReadOnlyList<GroupOpenRow>> ReceivablesAsync(long tenantId, IReadOnlyList<long> companyIds) =>
        (await QueryAsync<GroupOpenRow>($"""
            SELECT v.CompanyId, SUM(v.OpenAmount) AS Total, SUM(CASE WHEN {Intercompany} THEN v.OpenAmount ELSE 0 END) AS Intercompany
            FROM rpt.vw_Receivable v LEFT JOIN core.Partner pt ON pt.Id = v.PartnerId
            WHERE v.TenantId = @tenantId AND v.CompanyId IN @ids AND v.Status IN (N'OPEN', N'PARTIALLY_RECEIVED')
            GROUP BY v.CompanyId
            """, new { tenantId, ids = companyIds })).ToList();

    public async Task<IReadOnlyList<GroupOpenRow>> PayablesAsync(long tenantId, IReadOnlyList<long> companyIds) =>
        (await QueryAsync<GroupOpenRow>($"""
            SELECT v.CompanyId, SUM(v.OpenAmount) AS Total, SUM(CASE WHEN {Intercompany} THEN v.OpenAmount ELSE 0 END) AS Intercompany
            FROM rpt.vw_Payable v LEFT JOIN core.Partner pt ON pt.Id = v.PartnerId
            WHERE v.TenantId = @tenantId AND v.CompanyId IN @ids AND v.Status IN (N'OPEN', N'PARTIALLY_PAID')
            GROUP BY v.CompanyId
            """, new { tenantId, ids = companyIds })).ToList();

    public async Task<IReadOnlyList<GroupCashRow>> CashAsync(long tenantId, IReadOnlyList<long> companyIds) =>
        (await QueryAsync<GroupCashRow>($"""
            SELECT x.CompanyId, cu.CurrencyCode, CAST(CASE WHEN x.CurrencyId = c.BaseCurrencyId THEN 1 ELSE 0 END AS bit) AS IsBase, SUM(x.Balance) AS Balance
            FROM (SELECT b.CompanyId, b.CurrencyId, {FinanceRepository.Balance} AS Balance
                  FROM pay.BankAccount b WHERE b.TenantId = @tenantId AND b.CompanyId IN @ids AND b.IsDeleted = 0) x
            JOIN core.Company c ON c.Id = x.CompanyId
            JOIN core.Currency cu ON cu.Id = x.CurrencyId
            GROUP BY x.CompanyId, cu.CurrencyCode, x.CurrencyId, c.BaseCurrencyId
            """, new { tenantId, ids = companyIds })).ToList();

    public async Task<IReadOnlyList<GroupProjectRow>> ProjectsAsync(long tenantId, IReadOnlyList<long> companyIds) =>
        (await QueryAsync<GroupProjectRow>($"""
            SELECT p.CompanyId, c.CompanyCode, p.ProjectId, p.ProjectCode, p.ProjectName, p.Status,
                   ISNULL(SUM(CASE WHEN v.Category = N'REVENUE' AND v.Stage = N'COMMITTED' THEN v.Amount END), 0) AS RevenueCommitted,
                   ISNULL(SUM(CASE WHEN v.Category = N'REVENUE' AND v.Stage = N'INCURRED' THEN v.Amount END), 0) AS RevenueIncurred,
                   ISNULL(SUM(CASE WHEN v.Category = N'REVENUE' AND v.Stage = N'SETTLED' THEN v.Amount END), 0) AS RevenueSettled,
                   ISNULL(SUM(CASE WHEN v.Category = N'COST' AND v.Stage = N'COMMITTED' THEN v.Amount END), 0) AS CostCommitted,
                   ISNULL(SUM(CASE WHEN v.Category = N'COST' AND v.Stage = N'INCURRED' THEN v.Amount END), 0) AS CostIncurred,
                   ISNULL(SUM(CASE WHEN v.Category = N'COST' AND v.Stage = N'SETTLED' THEN v.Amount END), 0) AS CostSettled,
                   ISNULL(SUM(CASE WHEN v.Category = N'REVENUE' AND v.Stage = N'INCURRED' AND {Intercompany} THEN v.Amount END), 0) AS IntercompanyRevenue,
                   ISNULL(SUM(CASE WHEN v.Category = N'COST' AND v.Stage = N'INCURRED' AND {Intercompany} THEN v.Amount END), 0) AS IntercompanyCost
            FROM rpt.vw_Project p
            JOIN core.Company c ON c.Id = p.CompanyId
            LEFT JOIN rpt.vw_ProjectLedger v ON v.ProjectId = p.ProjectId
            LEFT JOIN core.Partner pt ON pt.Id = v.PartnerId
            WHERE p.TenantId = @tenantId AND p.CompanyId IN @ids
            GROUP BY p.CompanyId, c.CompanyCode, p.ProjectId, p.ProjectCode, p.ProjectName, p.Status
            ORDER BY c.CompanyCode, p.ProjectCode
            """, new { tenantId, ids = companyIds })).ToList();

    private const string PartnerSelect = """
        SELECT pt.Id AS PartnerId, pt.PartnerCode, pt.PartnerName, pt.TaxCode, pt.LinkedCompanyId, c.CompanyCode AS LinkedCompanyCode, c.CompanyName AS LinkedCompanyName
        FROM core.Partner pt LEFT JOIN core.Company c ON c.Id = pt.LinkedCompanyId AND c.TenantId = pt.TenantId
        """;

    public async Task<IReadOnlyList<IntercompanyPartnerDto>> IntercompanyPartnersAsync(long tenantId) =>
        (await QueryAsync<IntercompanyPartnerDto>($"""
            {PartnerSelect} WHERE pt.TenantId = @tenantId AND pt.IsDeleted = 0 AND pt.LinkedCompanyId IS NOT NULL ORDER BY pt.PartnerName, pt.Id
            """, new { tenantId })).ToList();

    public Task<IntercompanyPartnerDto?> PartnerAsync(long tenantId, long partnerId) =>
        FirstAsync<IntercompanyPartnerDto?>($"{PartnerSelect} WHERE pt.TenantId = @tenantId AND pt.Id = @partnerId AND pt.IsDeleted = 0", new { tenantId, partnerId });

    public Task SetLinkedCompanyAsync(long tenantId, long partnerId, long? companyId, long userId) =>
        ExecAsync("""
            UPDATE pt SET LinkedCompanyId = @companyId, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            FROM core.Partner pt
            WHERE pt.TenantId = @tenantId AND pt.Id = @partnerId AND pt.IsDeleted = 0
              AND (@companyId IS NULL OR EXISTS (SELECT 1 FROM core.Company c WHERE c.Id = @companyId AND c.TenantId = @tenantId AND c.IsDeleted = 0))
            """, new { tenantId, partnerId, companyId, userId });
}
