using Conbase.Application.Abstractions;
using Conbase.Application.Finance;
using Conbase.Infrastructure.Data;
using Conbase.Shared;

namespace Conbase.Infrastructure.Repositories;

/// <summary>
/// S3 reads: every number comes from the existing single sources (bank accounts and transactions, payables / receivables, weekly payment plans and
/// orders, contracts and payment terms, WBS, budgets and the project ledger, purchase orders). It writes only fin.CashflowItem and the scenarios.
/// Every query is filtered by tenant and company.
/// </summary>
public sealed class CashflowRepository(IDbSession db) : RepositoryBase(db), ICashflowRepository
{
    private const string Balance = """
        (b.OpeningBalance + ISNULL((SELECT SUM(CASE t.Direction WHEN N'IN' THEN t.Amount ELSE -t.Amount END) FROM pay.BankTransaction t
                                    WHERE t.BankAccountId = b.Id AND t.Status = N'POSTED'), 0))
        """;
    private const string PendingOut = """
        ISNULL((SELECT SUM(o.Amount) FROM pay.PaymentOrder o WHERE o.BankAccountId = b.Id AND o.IsDeleted = 0 AND o.Status IN (N'CREATED', N'SENT_TO_BANK')), 0)
        """;

    public async Task<CashflowInputs> LoadInputsAsync(long tenantId, long companyId, long? projectId, DateOnly today)
    {
        var sql = $"""
            SELECT cu.CurrencyCode FROM core.Company c JOIN core.Currency cu ON cu.Id = c.BaseCurrencyId WHERE c.Id = @companyId AND c.TenantId = @tenantId;

            SELECT b.Id, b.AccountCode, b.BankName, cu.CurrencyCode, {Balance} AS Balance, b.MinimumBalance, {PendingOut} AS PendingOut,
                   {Balance} - b.MinimumBalance - {PendingOut} AS Available
            FROM pay.BankAccount b JOIN core.Currency cu ON cu.Id = b.CurrencyId
            WHERE b.TenantId = @tenantId AND b.CompanyId = @companyId AND b.IsDeleted = 0 AND b.Status = N'ACTIVE'
            ORDER BY b.AccountCode;

            SELECT x.Id, x.PayableNo, pt.PartnerName, x.ProjectId, p.ProjectCode, x.ContractId, c.ContractNo, c.ContractType,
                   CAST(CASE WHEN ai.PoId IS NOT NULL THEN 1 ELSE 0 END AS bit) AS FromPurchaseOrder, x.SourceType, x.Description, x.OpenAmount, x.DueDate
            FROM fin.Payable x JOIN core.Partner pt ON pt.Id = x.PartnerId
            LEFT JOIN prj.Project p ON p.Id = x.ProjectId LEFT JOIN ctr.Contract c ON c.Id = x.ContractId LEFT JOIN fin.ApInvoice ai ON ai.Id = x.ApInvoiceId
            WHERE x.TenantId = @tenantId AND x.CompanyId = @companyId AND x.IsDeleted = 0 AND x.Status IN (N'OPEN', N'PARTIALLY_PAID') AND x.OpenAmount > 0
              AND (@projectId IS NULL OR x.ProjectId = @projectId)
            ORDER BY x.DueDate, x.Id;

            SELECT o.Id, o.OrderNo, o.PayableId, o.Amount, o.Status
            FROM pay.PaymentOrder o JOIN fin.Payable x ON x.Id = o.PayableId
            WHERE o.TenantId = @tenantId AND o.CompanyId = @companyId AND o.IsDeleted = 0 AND o.Status IN (N'CREATED', N'SENT_TO_BANK')
              AND x.Status IN (N'OPEN', N'PARTIALLY_PAID') AND (@projectId IS NULL OR x.ProjectId = @projectId)
            ORDER BY o.Id;

            SELECT l.Id, pl.PlanNo, l.PayableId,
                   l.ApprovedAmount - ISNULL((SELECT SUM(o.Amount) FROM pay.PaymentOrder o WHERE o.PlanLineId = l.Id AND o.IsDeleted = 0
                                              AND o.Status IN (N'CREATED', N'SENT_TO_BANK', N'CONFIRMED')), 0) AS Amount,
                   pl.WeekStart, pl.WeekEnd
            FROM pay.PaymentPlanLine l JOIN pay.PaymentPlan pl ON pl.Id = l.PlanId JOIN fin.Payable x ON x.Id = l.PayableId
            WHERE pl.TenantId = @tenantId AND pl.CompanyId = @companyId AND pl.IsDeleted = 0 AND pl.Status IN (N'APPROVED', N'EXECUTING')
              AND l.Status = N'APPROVED' AND l.ApprovedAmount > 0
              AND x.Status IN (N'OPEN', N'PARTIALLY_PAID') AND (@projectId IS NULL OR x.ProjectId = @projectId)
            ORDER BY pl.WeekStart, l.Id;

            SELECT r.Id, r.ReceivableNo, pt.PartnerName, r.ProjectId, p.ProjectCode, r.ContractId, r.SourceType, r.Description, r.OpenAmount, r.DueDate
            FROM fin.Receivable r JOIN core.Partner pt ON pt.Id = r.PartnerId JOIN prj.Project p ON p.Id = r.ProjectId
            WHERE r.TenantId = @tenantId AND r.CompanyId = @companyId AND r.IsDeleted = 0 AND r.Status IN (N'OPEN', N'PARTIALLY_RECEIVED') AND r.OpenAmount > 0
              AND (@projectId IS NULL OR r.ProjectId = @projectId)
            ORDER BY r.DueDate, r.Id;

            SELECT c.Id, c.ContractNo, c.ContractName, c.ContractType, c.Direction, c.ProjectId, p.ProjectCode, pt.PartnerName, cu.CurrencyCode,
                   c.CurrentValue, c.VatRate, c.AdvancePercent, c.RetentionPercent, c.WarrantyMonths, c.SignedDate, c.EffectiveDate, c.ExpiryDate, c.Status,
                   ISNULL(CASE c.Direction WHEN N'REVENUE'
                       THEN (SELECT SUM(r.Amount) FROM fin.Receivable r WHERE r.ContractId = c.Id AND r.IsDeleted = 0 AND r.Status <> N'CANCELLED')
                       ELSE (SELECT SUM(x.Amount) FROM fin.Payable x WHERE x.ContractId = c.Id AND x.IsDeleted = 0 AND x.Status <> N'CANCELLED') END, 0) AS Billed,
                   CAST(CASE WHEN EXISTS (SELECT 1 FROM fin.Receivable r WHERE r.ContractId = c.Id AND r.SourceType = N'ADVANCE' AND r.IsDeleted = 0 AND r.Status <> N'CANCELLED')
                               OR EXISTS (SELECT 1 FROM fin.Payable x WHERE x.ContractId = c.Id AND x.SourceType = N'ADVANCE' AND x.IsDeleted = 0 AND x.Status <> N'CANCELLED')
                             THEN 1 ELSE 0 END AS bit) AS HasAdvanceDebt,
                   ISNULL(CASE c.Direction WHEN N'REVENUE'
                       THEN (SELECT SUM(r.Amount) FROM fin.Receivable r WHERE r.ContractId = c.Id AND r.SourceType = N'RETENTION_RELEASE' AND r.IsDeleted = 0 AND r.Status <> N'CANCELLED')
                       ELSE (SELECT SUM(x.Amount) FROM fin.Payable x WHERE x.ContractId = c.Id AND x.SourceType = N'RETENTION_RELEASE' AND x.IsDeleted = 0 AND x.Status <> N'CANCELLED') END, 0)
                       AS RetentionReleased
            FROM ctr.Contract c JOIN prj.Project p ON p.Id = c.ProjectId JOIN core.Partner pt ON pt.Id = c.PartnerId JOIN core.Currency cu ON cu.Id = c.CurrencyId
            WHERE c.TenantId = @tenantId AND c.CompanyId = @companyId AND c.IsDeleted = 0 AND c.Status IN (N'ACTIVE', N'COMPLETED', N'SUSPENDED')
              AND (@projectId IS NULL OR c.ProjectId = @projectId)
            ORDER BY c.ContractNo;

            SELECT t.ContractId, t.TermNo, t.TermType, t.Description, t.[Percent], t.Amount, t.DueDays, t.PlannedDate,
                   COALESCE(m.ActualDate, m.PlannedDate) AS MilestoneDate, m.Status AS MilestoneStatus
            FROM ctr.PaymentTerm t JOIN ctr.Contract c ON c.Id = t.ContractId LEFT JOIN prj.Milestone m ON m.Id = t.MilestoneId
            WHERE c.TenantId = @tenantId AND c.CompanyId = @companyId AND c.IsDeleted = 0
              AND c.Status IN (N'ACTIVE', N'COMPLETED', N'SUSPENDED') AND (@projectId IS NULL OR c.ProjectId = @projectId)
            ORDER BY t.ContractId, t.TermNo;

            SELECT l.ContractId,
                   CASE WHEN l.ContractQuantity + l.VariationQuantity - l.AcceptedQuantity > 0
                        THEN (l.ContractQuantity + l.VariationQuantity - l.AcceptedQuantity) * l.UnitPrice ELSE 0 END AS Remaining,
                   w.PlannedStart, w.PlannedEnd
            FROM ctr.ContractLine l JOIN ctr.Contract c ON c.Id = l.ContractId
            JOIN est.BoqItem bi ON bi.Id = l.BoqItemId LEFT JOIN prj.WbsItem w ON w.Id = bi.WbsItemId
            WHERE c.TenantId = @tenantId AND c.CompanyId = @companyId AND c.IsDeleted = 0
              AND c.Status IN (N'ACTIVE', N'COMPLETED', N'SUSPENDED') AND (@projectId IS NULL OR c.ProjectId = @projectId);

            SELECT w.ProjectId, w.Weight, w.ProgressPercent, w.PlannedStart, w.PlannedEnd
            FROM prj.WbsItem w JOIN prj.Project p ON p.Id = w.ProjectId
            WHERE p.TenantId = @tenantId AND p.CompanyId = @companyId AND p.IsDeleted = 0
              AND (@projectId IS NULL OR p.Id = @projectId)
              AND NOT EXISTS (SELECT 1 FROM prj.WbsItem ch WHERE ch.ParentId = w.Id);

            SELECT p.Id, p.ProjectCode, p.ProjectName, p.Status, p.StartDate, p.PlannedEndDate, cu.CurrencyCode,
                   CAST(CASE WHEN EXISTS (SELECT 1 FROM fin.Budget b WHERE b.ProjectId = p.Id AND b.IsCurrent = 1 AND b.IsDeleted = 0 AND b.Status = N'APPROVED')
                             THEN 1 ELSE 0 END AS bit) AS HasApprovedBudget,
                   (SELECT COUNT(*) FROM ctr.Contract c WHERE c.ProjectId = p.Id AND c.IsDeleted = 0 AND c.Direction = N'REVENUE'
                       AND c.Status IN (N'ACTIVE', N'COMPLETED', N'SUSPENDED')) AS RevenueContracts
            FROM prj.Project p JOIN core.Currency cu ON cu.Id = p.CurrencyId
            WHERE p.TenantId = @tenantId AND p.CompanyId = @companyId AND p.IsDeleted = 0 AND p.Status IN (N'PLANNING', N'ACTIVE', N'ON_HOLD', N'COMPLETED')
              AND (@projectId IS NULL OR p.Id = @projectId)
            ORDER BY p.ProjectCode;

            SELECT x.ProjectId, cc.CostElement, SUM(x.Remaining) AS Remaining
            FROM (SELECT b.ProjectId, bl.CostCodeId,
                         SUM(bl.Amount) - (SELECT CASE WHEN ISNULL(SUM(CASE WHEN g.Stage = N'COMMITTED' THEN g.Amount END), 0) > ISNULL(SUM(CASE WHEN g.Stage = N'INCURRED' THEN g.Amount END), 0)
                                                   THEN ISNULL(SUM(CASE WHEN g.Stage = N'COMMITTED' THEN g.Amount END), 0)
                                                   ELSE ISNULL(SUM(CASE WHEN g.Stage = N'INCURRED' THEN g.Amount END), 0) END
                                           FROM fin.ProjectLedger g WHERE g.ProjectId = b.ProjectId AND g.CostCodeId = bl.CostCodeId AND g.Category = N'COST') AS Remaining
                  FROM fin.BudgetLine bl JOIN fin.Budget b ON b.Id = bl.BudgetId JOIN prj.Project p ON p.Id = b.ProjectId
                  WHERE b.TenantId = @tenantId AND b.CompanyId = @companyId AND b.IsCurrent = 1 AND b.IsDeleted = 0 AND b.Status = N'APPROVED'
                    AND p.Status = N'ACTIVE' AND p.IsDeleted = 0 AND (@projectId IS NULL OR b.ProjectId = @projectId)
                  GROUP BY b.ProjectId, bl.CostCodeId) x
            JOIN est.CostCode cc ON cc.Id = x.CostCodeId
            WHERE x.Remaining > 0
            GROUP BY x.ProjectId, cc.CostElement;

            SELECT po.Id, po.PoNo, po.ProjectId, p.ProjectCode, pt.PartnerName AS SupplierName, cu.CurrencyCode, po.OrderDate, po.ExpectedDeliveryDate,
                   po.TotalAmount - ISNULL((SELECT SUM(ai.TotalAmount) FROM fin.ApInvoice ai WHERE ai.PoId = po.Id AND ai.IsDeleted = 0 AND ai.Status = N'POSTED'), 0) AS Remaining
            FROM pur.PurchaseOrder po JOIN prj.Project p ON p.Id = po.ProjectId JOIN core.Partner pt ON pt.Id = po.SupplierPartnerId
            JOIN core.Currency cu ON cu.Id = po.CurrencyId
            WHERE po.TenantId = @tenantId AND po.CompanyId = @companyId AND po.IsDeleted = 0 AND po.ContractId IS NULL
              AND po.Status IN (N'APPROVED', N'SENT', N'PARTIALLY_RECEIVED', N'RECEIVED') AND (@projectId IS NULL OR po.ProjectId = @projectId)
            ORDER BY po.ExpectedDeliveryDate, po.Id;

            SELECT i.Id, i.ProjectId, p.ProjectCode, i.Direction, i.Category, i.Description, i.Amount, i.StartDate, i.Recurrence, i.EndDate
            FROM fin.CashflowItem i LEFT JOIN prj.Project p ON p.Id = i.ProjectId
            WHERE i.TenantId = @tenantId AND i.CompanyId = @companyId AND i.IsDeleted = 0 AND i.Status = N'ACTIVE'
              AND (@projectId IS NULL OR i.ProjectId = @projectId)
            ORDER BY i.StartDate, i.Id;
            """;
        using var g = await MultiAsync(sql, new { tenantId, companyId, projectId });
        var currency = (await g.ReadFirstOrDefaultAsync<string>()) ?? "VND";
        var banks = (await g.ReadAsync<CfBank>()).ToList();
        var payables = (await g.ReadAsync<CfPayable>()).ToList();
        var orders = (await g.ReadAsync<CfOrder>()).ToList();
        var plans = (await g.ReadAsync<CfPlanLine>()).Where(p => p.Amount > 0).ToList();
        var receivables = (await g.ReadAsync<CfReceivable>()).ToList();
        var contracts = (await g.ReadAsync<CfContract>()).ToList();
        var terms = (await g.ReadAsync<CfTerm>()).ToList();
        var cwbs = (await g.ReadAsync<CfContractWbs>()).ToList();
        var leaves = (await g.ReadAsync<CfWbsLeaf>()).ToList();
        var projects = (await g.ReadAsync<CfProject>()).ToList();
        var budget = (await g.ReadAsync<CfBudgetRemain>()).ToList();
        var pos = (await g.ReadAsync<CfPo>()).ToList();
        var items = (await g.ReadAsync<CfItem>()).ToList();
        return new CashflowInputs(today, currency, banks, payables, orders, plans, receivables, contracts, terms, cwbs, leaves, projects, budget, pos, items);
    }

    public async Task<(string BaseCurrency, IReadOnlyList<CfBank> Banks)> BanksAsync(long tenantId, long companyId)
    {
        using var g = await MultiAsync($"""
            SELECT cu.CurrencyCode FROM core.Company c JOIN core.Currency cu ON cu.Id = c.BaseCurrencyId WHERE c.Id = @companyId AND c.TenantId = @tenantId;
            SELECT b.Id, b.AccountCode, b.BankName, cu.CurrencyCode, {Balance} AS Balance, b.MinimumBalance, {PendingOut} AS PendingOut,
                   {Balance} - b.MinimumBalance - {PendingOut} AS Available
            FROM pay.BankAccount b JOIN core.Currency cu ON cu.Id = b.CurrencyId
            WHERE b.TenantId = @tenantId AND b.CompanyId = @companyId AND b.IsDeleted = 0 AND b.Status = N'ACTIVE'
            ORDER BY b.AccountCode;
            """, new { tenantId, companyId });
        var currency = (await g.ReadFirstOrDefaultAsync<string>()) ?? "VND";
        return (currency, (await g.ReadAsync<CfBank>()).ToList());
    }

    // ------------------------------------------------------------------ working capital
    public Task<WcSums> WorkingCapitalAsync(long tenantId, long companyId, long? projectId, DateOnly today) => FirstAsync<WcSums>("""
        SELECT
          ISNULL((SELECT SUM(r.OpenAmount) FROM fin.Receivable r WHERE r.TenantId = @tenantId AND r.CompanyId = @companyId AND r.IsDeleted = 0
                  AND r.Status IN (N'OPEN', N'PARTIALLY_RECEIVED') AND (@projectId IS NULL OR r.ProjectId = @projectId)), 0) AS ArOpen,
          ISNULL((SELECT SUM(r.OpenAmount) FROM fin.Receivable r WHERE r.TenantId = @tenantId AND r.CompanyId = @companyId AND r.IsDeleted = 0
                  AND r.Status IN (N'OPEN', N'PARTIALLY_RECEIVED') AND r.DueDate < @today AND (@projectId IS NULL OR r.ProjectId = @projectId)), 0) AS ArOverdue,
          ISNULL((SELECT SUM(x.OpenAmount) FROM fin.Payable x WHERE x.TenantId = @tenantId AND x.CompanyId = @companyId AND x.IsDeleted = 0
                  AND x.Status IN (N'OPEN', N'PARTIALLY_PAID') AND (@projectId IS NULL OR x.ProjectId = @projectId)), 0) AS ApOpen,
          ISNULL((SELECT SUM(x.OpenAmount) FROM fin.Payable x WHERE x.TenantId = @tenantId AND x.CompanyId = @companyId AND x.IsDeleted = 0
                  AND x.Status IN (N'OPEN', N'PARTIALLY_PAID') AND x.DueDate < @today AND (@projectId IS NULL OR x.ProjectId = @projectId)), 0) AS ApOverdue,
          ISNULL((SELECT SUM(c.RetentionAmount) FROM acp.PaymentClaim c WHERE c.TenantId = @tenantId AND c.CompanyId = @companyId AND c.IsDeleted = 0
                  AND c.Direction = N'RECEIVABLE' AND (@projectId IS NULL OR c.ProjectId = @projectId)
                  AND EXISTS (SELECT 1 FROM fin.Receivable r WHERE r.PaymentClaimId = c.Id AND r.IsDeleted = 0 AND r.Status <> N'CANCELLED')), 0)
          - ISNULL((SELECT SUM(r.Amount) FROM fin.Receivable r WHERE r.TenantId = @tenantId AND r.CompanyId = @companyId AND r.IsDeleted = 0
                  AND r.SourceType = N'RETENTION_RELEASE' AND r.Status <> N'CANCELLED' AND (@projectId IS NULL OR r.ProjectId = @projectId)), 0) AS RetentionIn,
          ISNULL((SELECT SUM(c.RetentionAmount) FROM acp.PaymentClaim c WHERE c.TenantId = @tenantId AND c.CompanyId = @companyId AND c.IsDeleted = 0
                  AND c.Direction = N'PAYABLE' AND (@projectId IS NULL OR c.ProjectId = @projectId)
                  AND EXISTS (SELECT 1 FROM fin.Payable x WHERE x.PaymentClaimId = c.Id AND x.IsDeleted = 0 AND x.Status <> N'CANCELLED')), 0)
          - ISNULL((SELECT SUM(x.Amount) FROM fin.Payable x WHERE x.TenantId = @tenantId AND x.CompanyId = @companyId AND x.IsDeleted = 0
                  AND x.SourceType = N'RETENTION_RELEASE' AND x.Status <> N'CANCELLED' AND (@projectId IS NULL OR x.ProjectId = @projectId)), 0) AS RetentionOut,
          ISNULL((SELECT SUM(r.ReceivedAmount) FROM fin.Receivable r WHERE r.TenantId = @tenantId AND r.CompanyId = @companyId AND r.IsDeleted = 0
                  AND r.SourceType = N'ADVANCE' AND r.Status <> N'CANCELLED' AND (@projectId IS NULL OR r.ProjectId = @projectId)), 0) AS AdvanceInReceived,
          ISNULL((SELECT SUM(c.AdvanceRecovery) FROM acp.PaymentClaim c WHERE c.TenantId = @tenantId AND c.CompanyId = @companyId AND c.IsDeleted = 0
                  AND c.Direction = N'RECEIVABLE' AND (@projectId IS NULL OR c.ProjectId = @projectId)
                  AND EXISTS (SELECT 1 FROM fin.Receivable r WHERE r.PaymentClaimId = c.Id AND r.IsDeleted = 0 AND r.Status <> N'CANCELLED')), 0) AS AdvanceInRecovered,
          ISNULL((SELECT SUM(x.PaidAmount) FROM fin.Payable x WHERE x.TenantId = @tenantId AND x.CompanyId = @companyId AND x.IsDeleted = 0
                  AND x.SourceType = N'ADVANCE' AND x.Status <> N'CANCELLED' AND (@projectId IS NULL OR x.ProjectId = @projectId)), 0) AS AdvanceOutPaid,
          ISNULL((SELECT SUM(c.AdvanceRecovery) FROM acp.PaymentClaim c WHERE c.TenantId = @tenantId AND c.CompanyId = @companyId AND c.IsDeleted = 0
                  AND c.Direction = N'PAYABLE' AND (@projectId IS NULL OR c.ProjectId = @projectId)
                  AND EXISTS (SELECT 1 FROM fin.Payable x WHERE x.PaymentClaimId = c.Id AND x.IsDeleted = 0 AND x.Status <> N'CANCELLED')), 0)
          + ISNULL((SELECT SUM(s.AdvanceRecovery) FROM fin.SupplierPaymentRequest s WHERE s.TenantId = @tenantId AND s.CompanyId = @companyId AND s.IsDeleted = 0
                  AND s.Status = N'APPROVED' AND (@projectId IS NULL OR s.ProjectId = @projectId)), 0) AS AdvanceOutRecovered,
          (SELECT CAST(MIN(r.CreatedAt) AS date) FROM fin.Receivable r WHERE r.TenantId = @tenantId AND r.CompanyId = @companyId AND r.IsDeleted = 0
                  AND (@projectId IS NULL OR r.ProjectId = @projectId)) AS FirstReceivableDate,
          (SELECT CAST(MIN(x.CreatedAt) AS date) FROM fin.Payable x WHERE x.TenantId = @tenantId AND x.CompanyId = @companyId AND x.IsDeleted = 0
                  AND (@projectId IS NULL OR x.ProjectId = @projectId)) AS FirstPayableDate,
          ISNULL((SELECT SUM(r.Amount) FROM fin.Receivable r WHERE r.TenantId = @tenantId AND r.CompanyId = @companyId AND r.IsDeleted = 0 AND r.Status <> N'CANCELLED'
                  AND r.SourceType <> N'ADVANCE' AND r.CreatedAt >= DATEADD(day, -90, @today) AND (@projectId IS NULL OR r.ProjectId = @projectId)), 0) AS Billed90,
          ISNULL((SELECT SUM(x.Amount) FROM fin.Payable x WHERE x.TenantId = @tenantId AND x.CompanyId = @companyId AND x.IsDeleted = 0 AND x.Status <> N'CANCELLED'
                  AND x.SourceType <> N'ADVANCE' AND x.CreatedAt >= DATEADD(day, -90, @today) AND (@projectId IS NULL OR x.ProjectId = @projectId)), 0) AS Purchased90
        """, new { tenantId, companyId, projectId, today })!;

    public async Task<IReadOnlyList<AgingRow>> AgingAsync(long tenantId, long companyId, long? projectId, DateOnly today) =>
        (await QueryAsync<AgingRow>("""
            WITH d AS (
                SELECT N'AR' AS Side, r.OpenAmount, DATEDIFF(day, r.DueDate, @today) AS Late FROM fin.Receivable r
                WHERE r.TenantId = @tenantId AND r.CompanyId = @companyId AND r.IsDeleted = 0 AND r.Status IN (N'OPEN', N'PARTIALLY_RECEIVED') AND r.OpenAmount > 0
                  AND (@projectId IS NULL OR r.ProjectId = @projectId)
                UNION ALL
                SELECT N'AP', x.OpenAmount, DATEDIFF(day, x.DueDate, @today) FROM fin.Payable x
                WHERE x.TenantId = @tenantId AND x.CompanyId = @companyId AND x.IsDeleted = 0 AND x.Status IN (N'OPEN', N'PARTIALLY_PAID') AND x.OpenAmount > 0
                  AND (@projectId IS NULL OR x.ProjectId = @projectId))
            SELECT Side, Bucket, COUNT(*) AS Count, SUM(OpenAmount) AS Amount
            FROM (SELECT Side, OpenAmount, CASE WHEN Late <= 0 THEN N'CURRENT' WHEN Late <= 30 THEN N'1_30' WHEN Late <= 60 THEN N'31_60'
                                                WHEN Late <= 90 THEN N'61_90' ELSE N'90_PLUS' END AS Bucket FROM d) b
            GROUP BY Side, Bucket
            """, new { tenantId, companyId, projectId, today })).ToList();

    // ------------------------------------------------------------------ project cash position (what has actually moved through the bank)
    private const string ProjectMoves = """
        SELECT r.ProjectId, t.TxnDate AS MoveDate, t.Amount AS CashIn, CAST(0 AS decimal(19,4)) AS CashOut
        FROM pay.BankTransaction t JOIN fin.Receivable r ON r.Id = t.ReceivableId
        WHERE t.TenantId = @tenantId AND t.CompanyId = @companyId AND t.Status = N'POSTED' AND t.Direction = N'IN'
        UNION ALL
        SELECT x.ProjectId, v.VoucherDate, 0, v.Amount
        FROM pay.PaymentVoucher v JOIN pay.PaymentOrder o ON o.Id = v.PaymentOrderId JOIN fin.Payable x ON x.Id = o.PayableId
        WHERE v.TenantId = @tenantId AND v.CompanyId = @companyId AND v.IsDeleted = 0 AND v.Status = N'POSTED' AND x.ProjectId IS NOT NULL
        """;

    public async Task<IReadOnlyList<ProjectCashPosition>> ProjectPositionsAsync(long tenantId, long companyId) =>
        (await QueryAsync<ProjectCashPosition>($"""
            SELECT p.Id AS ProjectId, p.ProjectCode, p.ProjectName, ISNULL(SUM(m.CashIn), 0) AS Received, ISNULL(SUM(m.CashOut), 0) AS Paid,
                   ISNULL(SUM(m.CashIn), 0) - ISNULL(SUM(m.CashOut), 0) AS Position, 0 AS NegativeMonths, CAST(NULL AS decimal(19,4)) AS Forecast90Position
            FROM prj.Project p LEFT JOIN ({ProjectMoves}) m ON m.ProjectId = p.Id
            WHERE p.TenantId = @tenantId AND p.CompanyId = @companyId AND p.IsDeleted = 0 AND p.Status IN (N'ACTIVE', N'ON_HOLD', N'COMPLETED')
            GROUP BY p.Id, p.ProjectCode, p.ProjectName
            ORDER BY p.ProjectCode
            """, new { tenantId, companyId })).ToList();

    public async Task<IReadOnlyList<ProjectMonthFlow>> ProjectMonthFlowsAsync(long tenantId, long companyId, DateOnly from) =>
        (await QueryAsync<ProjectMonthFlow>($"""
            SELECT m.ProjectId, DATEFROMPARTS(YEAR(m.MoveDate), MONTH(m.MoveDate), 1) AS Month, SUM(m.CashIn) AS CashIn, SUM(m.CashOut) AS CashOut
            FROM ({ProjectMoves}) m
            WHERE m.MoveDate >= @from
            GROUP BY m.ProjectId, DATEFROMPARTS(YEAR(m.MoveDate), MONTH(m.MoveDate), 1)
            ORDER BY m.ProjectId, Month
            """, new { tenantId, companyId, from })).ToList();

    public async Task<IReadOnlyList<OverdueItem>> OverdueAsync(long tenantId, long companyId, DateOnly today, int take) =>
        (await QueryAsync<OverdueItem>("""
            SELECT TOP (@take) * FROM (
                SELECT N'AR' AS Side, r.Id, r.ReceivableNo AS DocumentNo, pt.PartnerName, p.ProjectCode, r.OpenAmount, r.DueDate, DATEDIFF(day, r.DueDate, @today) AS DaysOverdue
                FROM fin.Receivable r JOIN core.Partner pt ON pt.Id = r.PartnerId JOIN prj.Project p ON p.Id = r.ProjectId
                WHERE r.TenantId = @tenantId AND r.CompanyId = @companyId AND r.IsDeleted = 0 AND r.Status IN (N'OPEN', N'PARTIALLY_RECEIVED') AND r.OpenAmount > 0
                  AND r.DueDate < @today
                UNION ALL
                SELECT N'AP', x.Id, x.PayableNo, pt.PartnerName, p.ProjectCode, x.OpenAmount, x.DueDate, DATEDIFF(day, x.DueDate, @today)
                FROM fin.Payable x JOIN core.Partner pt ON pt.Id = x.PartnerId LEFT JOIN prj.Project p ON p.Id = x.ProjectId
                WHERE x.TenantId = @tenantId AND x.CompanyId = @companyId AND x.IsDeleted = 0 AND x.Status IN (N'OPEN', N'PARTIALLY_PAID') AND x.OpenAmount > 0
                  AND x.DueDate < @today) z
            ORDER BY z.DaysOverdue DESC, z.OpenAmount DESC
            """, new { tenantId, companyId, today, take })).ToList();

    // ------------------------------------------------------------------ payment priority
    public async Task<IReadOnlyList<CfPriorityRow>> UnplannedPayablesAsync(long tenantId, long companyId, long? projectId) =>
        (await QueryAsync<CfPriorityRow>("""
            SELECT x.Id AS PayableId, x.PayableNo, pt.PartnerName, x.ProjectId, p.ProjectCode, c.ContractNo, c.ContractType, x.OpenAmount, x.ScheduledAmount, x.DueDate
            FROM fin.Payable x JOIN core.Partner pt ON pt.Id = x.PartnerId
            LEFT JOIN prj.Project p ON p.Id = x.ProjectId LEFT JOIN ctr.Contract c ON c.Id = x.ContractId
            WHERE x.TenantId = @tenantId AND x.CompanyId = @companyId AND x.IsDeleted = 0 AND x.Status IN (N'OPEN', N'PARTIALLY_PAID')
              AND x.Amount - x.PaidAmount - x.ScheduledAmount > 0 AND (@projectId IS NULL OR x.ProjectId = @projectId)
            ORDER BY x.DueDate, x.Id
            """, new { tenantId, companyId, projectId })).ToList();

    public Task<decimal> ApprovedNotOrderedAsync(long tenantId, long companyId) => ScalarAsync<decimal>("""
        SELECT ISNULL(SUM(l.ApprovedAmount - ISNULL(o.Ordered, 0)), 0)
        FROM pay.PaymentPlanLine l JOIN pay.PaymentPlan pl ON pl.Id = l.PlanId
        OUTER APPLY (SELECT SUM(x.Amount) AS Ordered FROM pay.PaymentOrder x WHERE x.PlanLineId = l.Id AND x.IsDeleted = 0
                     AND x.Status IN (N'CREATED', N'SENT_TO_BANK', N'CONFIRMED')) o
        WHERE pl.TenantId = @tenantId AND pl.CompanyId = @companyId AND pl.IsDeleted = 0 AND pl.Status IN (N'APPROVED', N'EXECUTING')
          AND l.Status = N'APPROVED' AND l.ApprovedAmount > 0
        """, new { tenantId, companyId });

    // ------------------------------------------------------------------ cash items
    private static string ItemSelect => $"""
        SELECT i.Id, i.ProjectId, p.ProjectCode, i.Direction, i.Category, i.Description, i.Amount, i.StartDate, i.Recurrence, i.EndDate, i.Status, i.StatusNote,
               u.FullName AS CreatedByName, i.CreatedAt, {RowVersionB64("i.RowVersion")} AS RowVersion
        FROM fin.CashflowItem i LEFT JOIN prj.Project p ON p.Id = i.ProjectId LEFT JOIN core.AppUser u ON u.Id = i.CreatedBy
        """;

    public async Task<PagedResult<CashflowItemDto>> ItemsAsync(long tenantId, long companyId, CashflowItemQuery q)
    {
        const string where = """
            i.TenantId = @tenantId AND i.CompanyId = @companyId AND i.IsDeleted = 0 AND (@includeCancelled = 1 OR i.Status = N'ACTIVE')
            AND (@projectId IS NULL OR i.ProjectId = @projectId) AND (@search IS NULL OR i.Description LIKE @search)
            """;
        var p = new { tenantId, companyId, includeCancelled = q.IncludeCancelled, q.ProjectId, search = Like(q.Search), skip = q.Offset, take = q.PageSize };
        var total = await ScalarAsync<long>($"SELECT COUNT(*) FROM fin.CashflowItem i WHERE {where}", p);
        var items = (await QueryAsync<CashflowItemDto>($"""
            {ItemSelect} WHERE {where}
            ORDER BY i.Status, i.StartDate, i.Id OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY
            """, p)).ToList();
        return new PagedResult<CashflowItemDto>(items, q.Page, q.PageSize, total);
    }

    public Task<CashflowItemDto?> ItemAsync(long tenantId, long companyId, long id) => FirstAsync<CashflowItemDto?>(
        $"{ItemSelect} WHERE i.Id = @id AND i.TenantId = @tenantId AND i.CompanyId = @companyId AND i.IsDeleted = 0", new { tenantId, companyId, id });

    public Task<long> InsertItemAsync(long tenantId, long companyId, CashflowItemInput i, long userId) => ScalarAsync<long>("""
        INSERT fin.CashflowItem(TenantId, CompanyId, ProjectId, Direction, Category, Description, Amount, StartDate, Recurrence, EndDate, CreatedBy)
        OUTPUT inserted.Id
        VALUES (@tenantId, @companyId, @ProjectId, @Direction, @Category, @Description, @Amount, @StartDate, @Recurrence, @EndDate, @userId)
        """, new { tenantId, companyId, i.ProjectId, i.Direction, i.Category, i.Description, i.Amount, i.StartDate, i.Recurrence, i.EndDate, userId });

    public Task<int> UpdateItemAsync(long id, CashflowItemInput i, long userId) => ExecAsync("""
        UPDATE fin.CashflowItem SET ProjectId = @ProjectId, Direction = @Direction, Category = @Category, Description = @Description, Amount = @Amount,
               StartDate = @StartDate, Recurrence = @Recurrence, EndDate = @EndDate, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
        WHERE Id = @id AND Status = N'ACTIVE' AND IsDeleted = 0 AND RowVersion = @rv
        """, new { id, i.ProjectId, i.Direction, i.Category, i.Description, i.Amount, i.StartDate, i.Recurrence, i.EndDate, userId, rv = Rv(i.RowVersion) });

    public Task<int> CancelItemAsync(long id, string note, string rowVersion, long userId) => ExecAsync("""
        UPDATE fin.CashflowItem SET Status = N'CANCELLED', StatusNote = @note, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
        WHERE Id = @id AND Status = N'ACTIVE' AND IsDeleted = 0 AND RowVersion = @rv
        """, new { id, note, userId, rv = Rv(rowVersion) });

    private static byte[] Rv(string? b64)
    {
        try { return string.IsNullOrEmpty(b64) ? [] : Convert.FromBase64String(b64); }
        catch (FormatException) { return []; }
    }

    // ------------------------------------------------------------------ scenarios
    private sealed record ScenarioRow(long Id, string ScenarioName, string? Description, string Status, string? CreatedByName, DateTime CreatedAt, string RowVersion);
    private sealed record AdjustmentRow(long ScenarioId, long Id, int LineNo, string AdjustmentType, long? ProjectId, string? ProjectCode, int? Days,
        decimal? Percent, decimal? Amount, DateOnly? EffectiveDate, string? Note);

    private async Task<IReadOnlyList<CashflowScenarioDto>> LoadScenariosAsync(long tenantId, long companyId, long? id, bool includeArchived)
    {
        using var g = await MultiAsync($"""
            SELECT s.Id, s.ScenarioName, s.Description, s.Status, u.FullName AS CreatedByName, s.CreatedAt, {RowVersionB64("s.RowVersion")} AS RowVersion
            FROM fin.CashflowScenario s LEFT JOIN core.AppUser u ON u.Id = s.CreatedBy
            WHERE s.TenantId = @tenantId AND s.CompanyId = @companyId AND s.IsDeleted = 0 AND (@id IS NULL OR s.Id = @id)
              AND (@includeArchived = 1 OR s.Status = N'ACTIVE')
            ORDER BY s.Status, s.ScenarioName;
            SELECT a.ScenarioId, a.Id, a.[LineNo], a.AdjustmentType, a.ProjectId, p.ProjectCode, a.Days, a.[Percent], a.Amount, a.EffectiveDate, a.Note
            FROM fin.CashflowScenarioAdjustment a JOIN fin.CashflowScenario s ON s.Id = a.ScenarioId LEFT JOIN prj.Project p ON p.Id = a.ProjectId
            WHERE s.TenantId = @tenantId AND s.CompanyId = @companyId AND s.IsDeleted = 0 AND (@id IS NULL OR s.Id = @id)
            ORDER BY a.ScenarioId, a.[LineNo];
            """, new { tenantId, companyId, id, includeArchived });
        var heads = (await g.ReadAsync<ScenarioRow>()).ToList();
        var adj = (await g.ReadAsync<AdjustmentRow>()).ToLookup(a => a.ScenarioId);
        return heads.Select(h => new CashflowScenarioDto(h.Id, h.ScenarioName, h.Description, h.Status, h.CreatedByName, h.CreatedAt, h.RowVersion,
            adj[h.Id].Select(a => new CashflowAdjustmentDto(a.Id, a.LineNo, a.AdjustmentType, a.ProjectId, a.ProjectCode, a.Days, a.Percent, a.Amount,
                a.EffectiveDate, a.Note)).ToList())).ToList();
    }

    public Task<IReadOnlyList<CashflowScenarioDto>> ScenariosAsync(long tenantId, long companyId, bool includeArchived) =>
        LoadScenariosAsync(tenantId, companyId, null, includeArchived);

    public async Task<CashflowScenarioDto?> ScenarioAsync(long tenantId, long companyId, long id) =>
        (await LoadScenariosAsync(tenantId, companyId, id, true)).FirstOrDefault();

    public Task<long> InsertScenarioAsync(long tenantId, long companyId, string name, string? description, long userId) => ScalarAsync<long>("""
        INSERT fin.CashflowScenario(TenantId, CompanyId, ScenarioName, Description, CreatedBy) OUTPUT inserted.Id
        VALUES (@tenantId, @companyId, @name, @description, @userId)
        """, new { tenantId, companyId, name, description, userId });

    public Task<int> UpdateScenarioAsync(long id, string name, string? description, string rowVersion, long userId) => ExecAsync("""
        UPDATE fin.CashflowScenario SET ScenarioName = @name, Description = @description, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
        WHERE Id = @id AND IsDeleted = 0 AND Status = N'ACTIVE' AND RowVersion = @rv
        """, new { id, name, description, userId, rv = Rv(rowVersion) });

    public async Task ReplaceAdjustmentsAsync(long tenantId, long scenarioId, IReadOnlyList<CashflowAdjustmentInput> adjustments, long userId)
    {
        await ExecAsync("DELETE FROM fin.CashflowScenarioAdjustment WHERE ScenarioId = @scenarioId AND TenantId = @tenantId", new { scenarioId, tenantId });
        var n = 0;
        foreach (var a in adjustments)
            await ExecAsync("""
                INSERT fin.CashflowScenarioAdjustment(TenantId, ScenarioId, [LineNo], AdjustmentType, ProjectId, Days, [Percent], Amount, EffectiveDate, Note, CreatedBy)
                VALUES (@tenantId, @scenarioId, @lineNo, @AdjustmentType, @ProjectId, @Days, @Percent, @Amount, @EffectiveDate, @Note, @userId)
                """, new { tenantId, scenarioId, lineNo = ++n, a.AdjustmentType, a.ProjectId, a.Days, a.Percent, a.Amount, a.EffectiveDate, a.Note, userId });
    }

    public Task<int> SetScenarioStatusAsync(long id, string status, string rowVersion, long userId) => ExecAsync("""
        UPDATE fin.CashflowScenario SET Status = @status, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
        WHERE Id = @id AND IsDeleted = 0 AND Status <> @status AND RowVersion = @rv
        """, new { id, status, userId, rv = Rv(rowVersion) });

    public async Task<bool> ScenarioNameExistsAsync(long companyId, string name, long? exceptId) => await ScalarAsync<int>("""
        SELECT COUNT(*) FROM fin.CashflowScenario WHERE CompanyId = @companyId AND ScenarioName = @name AND IsDeleted = 0 AND (@exceptId IS NULL OR Id <> @exceptId)
        """, new { companyId, name, exceptId }) > 0;

    private sealed record ProjectRow(long Id, string ProjectCode, long CompanyId);

    public async Task<(long Id, string ProjectCode, long CompanyId)?> ProjectAsync(long tenantId, long projectId)
    {
        var r = await FirstAsync<ProjectRow?>("SELECT Id, ProjectCode, CompanyId FROM prj.Project WHERE Id = @projectId AND TenantId = @tenantId AND IsDeleted = 0",
            new { tenantId, projectId });
        return r is null ? null : (r.Id, r.ProjectCode, r.CompanyId);
    }

    // ------------------------------------------------------------------ watch job
    private sealed record CompanyRow(long TenantId, long CompanyId);

    public async Task<IReadOnlyList<(long TenantId, long CompanyId)>> ActiveCompaniesAsync() =>
        (await QueryAsync<CompanyRow>("""
            SELECT co.TenantId, co.Id AS CompanyId FROM core.Company co JOIN core.Tenant t ON t.Id = co.TenantId
            WHERE co.IsDeleted = 0 AND co.Status = N'ACTIVE' AND t.Status = N'ACTIVE'
              AND EXISTS (SELECT 1 FROM pay.BankAccount b WHERE b.CompanyId = co.Id AND b.IsDeleted = 0 AND b.Status = N'ACTIVE')
            """)).Select(r => (r.TenantId, r.CompanyId)).ToList();

    public async Task<bool> EventExistsAsync(long tenantId, string idempotencyKey) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM ai.BusinessEvent WHERE TenantId = @tenantId AND IdempotencyKey = @idempotencyKey",
            new { tenantId, idempotencyKey }) > 0;

    public async Task<IReadOnlyList<long>> CompanyUsersWithPermissionAsync(long tenantId, long companyId, string permission) =>
        (await QueryAsync<long>("""
            SELECT DISTINCT u.Id FROM core.AppUser u
            WHERE u.TenantId = @tenantId AND u.IsDeleted = 0 AND u.IsLocked = 0 AND u.Status = N'ACTIVE' AND u.UserType = N'INTERNAL'
              AND EXISTS (SELECT 1 FROM core.UserCompany uc WHERE uc.UserId = u.Id AND uc.CompanyId = @companyId)
              AND (u.IsTenantAdmin = 1 OR EXISTS (
                  SELECT 1 FROM core.RoleAssignment a
                  JOIN core.RolePermission rp ON rp.RoleId = a.RoleId JOIN core.Permission p ON p.Id = rp.PermissionId
                  WHERE a.TenantId = @tenantId AND a.IsDeleted = 0 AND p.PermissionCode = @permission
                    AND (a.ValidFrom IS NULL OR a.ValidFrom <= CAST(SYSUTCDATETIME() AS date)) AND (a.ValidTo IS NULL OR a.ValidTo >= CAST(SYSUTCDATETIME() AS date))
                    AND (a.UserId = u.Id OR a.GroupId IN (SELECT gm.GroupId FROM core.UserGroupMember gm WHERE gm.UserId = u.Id))))
            """, new { tenantId, companyId, permission })).ToList();
}
