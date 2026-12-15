using System.Text.Json;
using Conbase.Application.Abstractions;
using Conbase.Application.Benchmark;
using Conbase.Infrastructure.Data;
using Conbase.Infrastructure.Services;
using Dapper;

namespace Conbase.Infrastructure.Repositories;

/// <summary>
/// S6 benchmark data access. Facts are plain sums of POSTED / CONFIRMED / APPROVED records of one company (reversals included, so they net out);
/// nothing is estimated here. The industry pool (bmk.IndustryObservation) holds no tenant, company or project id and is only read through
/// aggregate queries that return percentiles and counts – never a row.
/// </summary>
public sealed class BenchmarkRepository(IDbSession db) : RepositoryBase(db), IBenchmarkRepository
{
    private static readonly string[] BenchmarkStatuses = ["ACTIVE", "ON_HOLD", "COMPLETED", "CLOSED"];

    public async Task<IReadOnlyList<DefinitionDto>> DefinitionsAsync() =>
        (await QueryAsync<DefinitionDto>("""
            SELECT Code, MetricGroup, Subject, Name, Definition, Formula, Unit, DataSource, DataPeriod, ComparisonCondition, Direction, RequiresArea,
                   CompletedOnly, MinSample, ConsentCategory, SortOrder
            FROM bmk.Definition WHERE IsActive = 1 ORDER BY SortOrder, Code
            """)).ToList();

    public async Task<IReadOnlyList<OptionDto>> ProjectTypesAsync(long tenantId) =>
        (await QueryAsync<OptionDto>("""
            SELECT v.ValueCode AS Code, v.ValueName AS Name FROM core.LookupValue v JOIN core.LookupType t ON t.Id = v.LookupTypeId
            WHERE t.TypeCode = N'PROJECT_TYPE' AND v.IsActive = 1 AND (v.TenantId IS NULL OR v.TenantId = @tenantId)
            ORDER BY v.SortOrder, v.ValueName
            """, new { tenantId })).ToList();

    public Task<ProjectProfileRow?> ProfileAsync(long tenantId, long companyId, long projectId) =>
        FirstAsync<ProjectProfileRow>("""
            SELECT p.Id, p.CompanyId, p.ProjectCode, p.ProjectName, p.Status, lv.ValueCode AS ProjectTypeCode, lv.ValueName AS ProjectTypeName,
                   p.GrossFloorArea, p.FloorsAbove, p.FloorsBelow, p.Region, p.Province, p.DeliveryMethod, p.BenchmarkExcluded, p.BenchmarkExcludedReason,
                   ISNULL(p.ContractValue, 0) AS ContractValue, p.StartDate, p.PlannedEndDate, p.ActualEndDate,
                   (SELECT TOP 1 c.PricingType FROM ctr.Contract c WHERE c.ProjectId = p.Id AND c.IsDeleted = 0 AND c.Direction = N'REVENUE'
                      AND c.ContractType IN (N'INVESTOR', N'MAIN_CONTRACTOR') AND c.Status NOT IN (N'DRAFT', N'CANCELLED')
                    ORDER BY c.SignedDate DESC, c.Id DESC) AS PricingType
            FROM prj.Project p LEFT JOIN core.LookupValue lv ON lv.Id = p.ProjectTypeId
            WHERE p.TenantId = @tenantId AND p.CompanyId = @companyId AND p.Id = @projectId AND p.IsDeleted = 0
            """, new { tenantId, companyId, projectId });

    public Task UpdateProfileAsync(long tenantId, long projectId, BenchmarkProfileInput i, long userId) =>
        ExecAsync("""
            UPDATE prj.Project SET GrossFloorArea = @GrossFloorArea, FloorsAbove = @FloorsAbove, FloorsBelow = @FloorsBelow, Region = @Region,
                   Province = @Province, DeliveryMethod = @DeliveryMethod, BenchmarkExcluded = @BenchmarkExcluded,
                   BenchmarkExcludedReason = @BenchmarkExcludedReason, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE TenantId = @tenantId AND Id = @projectId
            """, new { tenantId, projectId, userId, i.GrossFloorArea, i.FloorsAbove, i.FloorsBelow, i.Region, i.Province, i.DeliveryMethod,
                i.BenchmarkExcluded, i.BenchmarkExcludedReason });

    // ------------------------------------------------------------------ facts
    private sealed record BaseRow(long ProjectId, string Status, string? ProjectTypeCode, decimal? GrossFloorArea, string? Region, string? DeliveryMethod,
        DateTime? StartDate, DateTime? PlannedEndDate, DateTime? ActualEndDate, decimal ContractValue, bool BenchmarkExcluded, string? BenchmarkExcludedReason,
        string? PricingType);
    private sealed record LedgerRow(long ProjectId, decimal CostIncurred, decimal CostCommitted, int CostEntries, decimal CostLabor, decimal CostMaterial,
        decimal CostEquipment, decimal CostSubcontract, decimal CostUncoded, decimal RevenueIncurred, int RevenueEntries);
    private sealed record WbsRow(long ProjectId, int Finished, int OnTime, int DelayDays);
    private sealed record QaRow(long ProjectId, int Done, int Failed, int Inspected, int Rework, int FirstPass);
    private sealed record CountRow(long ProjectId, decimal Total, int N);
    private sealed record Count2Row(long ProjectId, int A, int B);
    private sealed record CollectRow(long ProjectId, decimal Weighted, decimal Amount, int N);
    private sealed record CashRow(long ProjectId, decimal MinCum, int Days);

    public async Task<IReadOnlyList<ProjectFacts>> ProjectFactsAsync(long tenantId, long companyId, DateOnly asOf)
    {
        using var g = await MultiAsync("""
            SELECT p.Id AS ProjectId, p.Status, lv.ValueCode AS ProjectTypeCode, p.GrossFloorArea, p.Region, p.DeliveryMethod,
                   CAST(p.StartDate AS datetime2) AS StartDate, CAST(p.PlannedEndDate AS datetime2) AS PlannedEndDate, CAST(p.ActualEndDate AS datetime2) AS ActualEndDate,
                   ISNULL(p.ContractValue, 0) AS ContractValue, p.BenchmarkExcluded, p.BenchmarkExcludedReason,
                   (SELECT TOP 1 c.PricingType FROM ctr.Contract c WHERE c.ProjectId = p.Id AND c.IsDeleted = 0 AND c.Direction = N'REVENUE'
                      AND c.ContractType IN (N'INVESTOR', N'MAIN_CONTRACTOR') AND c.Status NOT IN (N'DRAFT', N'CANCELLED')
                    ORDER BY c.SignedDate DESC, c.Id DESC) AS PricingType
            FROM prj.Project p LEFT JOIN core.LookupValue lv ON lv.Id = p.ProjectTypeId
            WHERE p.TenantId = @tenantId AND p.CompanyId = @companyId AND p.IsDeleted = 0 AND p.Status IN @statuses;

            SELECT l.ProjectId,
                   ISNULL(SUM(CASE WHEN l.Category = N'COST' AND l.Stage = N'INCURRED' THEN l.Amount END), 0) AS CostIncurred,
                   ISNULL(SUM(CASE WHEN l.Category = N'COST' AND l.Stage = N'COMMITTED' THEN l.Amount END), 0) AS CostCommitted,
                   SUM(CASE WHEN l.Category = N'COST' AND l.Stage = N'INCURRED' AND l.ReversalOfId IS NULL THEN 1 ELSE 0 END) AS CostEntries,
                   ISNULL(SUM(CASE WHEN l.Category = N'COST' AND l.Stage = N'INCURRED' AND cc.CostElement = N'LABOR' THEN l.Amount END), 0) AS CostLabor,
                   ISNULL(SUM(CASE WHEN l.Category = N'COST' AND l.Stage = N'INCURRED' AND cc.CostElement = N'MATERIAL' THEN l.Amount END), 0) AS CostMaterial,
                   ISNULL(SUM(CASE WHEN l.Category = N'COST' AND l.Stage = N'INCURRED' AND cc.CostElement = N'EQUIPMENT' THEN l.Amount END), 0) AS CostEquipment,
                   ISNULL(SUM(CASE WHEN l.Category = N'COST' AND l.Stage = N'INCURRED' AND cc.CostElement = N'SUBCONTRACT' THEN l.Amount END), 0) AS CostSubcontract,
                   ISNULL(SUM(CASE WHEN l.Category = N'COST' AND l.Stage = N'INCURRED' AND l.CostCodeId IS NULL THEN l.Amount END), 0) AS CostUncoded,
                   ISNULL(SUM(CASE WHEN l.Category = N'REVENUE' AND l.Stage = N'INCURRED' THEN l.Amount END), 0) AS RevenueIncurred,
                   SUM(CASE WHEN l.Category = N'REVENUE' AND l.Stage = N'INCURRED' AND l.ReversalOfId IS NULL THEN 1 ELSE 0 END) AS RevenueEntries
            FROM fin.ProjectLedger l JOIN prj.Project p ON p.Id = l.ProjectId LEFT JOIN est.CostCode cc ON cc.Id = l.CostCodeId
            WHERE p.TenantId = @tenantId AND p.CompanyId = @companyId AND l.EntryDate <= @asOf
            GROUP BY l.ProjectId;

            SELECT b.ProjectId, b.TotalAmount AS Total, 1 AS N FROM fin.Budget b JOIN prj.Project p ON p.Id = b.ProjectId
            WHERE p.TenantId = @tenantId AND p.CompanyId = @companyId AND b.IsDeleted = 0 AND b.IsCurrent = 1 AND b.Status = N'APPROVED';

            -- leaf WBS items that finished and had a planned end
            SELECT w.ProjectId, COUNT(*) AS Finished, SUM(CASE WHEN w.ActualEnd <= w.PlannedEnd THEN 1 ELSE 0 END) AS OnTime,
                   ISNULL(SUM(CASE WHEN w.ActualEnd > w.PlannedEnd THEN DATEDIFF(day, w.PlannedEnd, w.ActualEnd) END), 0) AS DelayDays
            FROM prj.WbsItem w JOIN prj.Project p ON p.Id = w.ProjectId
            WHERE p.TenantId = @tenantId AND p.CompanyId = @companyId AND w.ActualEnd IS NOT NULL AND w.PlannedEnd IS NOT NULL AND w.ActualEnd <= @asOf
              AND NOT EXISTS (SELECT 1 FROM prj.WbsItem c WHERE c.ParentId = w.Id)
            GROUP BY w.ProjectId;

            WITH q AS (
                SELECT i.Id, i.ProjectId, i.WbsItemId, i.InspectionType, i.InspectionDate, i.Result
                FROM ops.QualityInspection i JOIN prj.Project p ON p.Id = i.ProjectId
                WHERE p.TenantId = @tenantId AND p.CompanyId = @companyId AND i.IsDeleted = 0 AND i.Status = N'DONE' AND i.Result <> N'PENDING'
                  AND i.InspectionDate <= @asOf),
            w AS (
                SELECT ProjectId, WbsItemId, Result, ROW_NUMBER() OVER (PARTITION BY WbsItemId ORDER BY InspectionDate, Id) AS rn,
                       MAX(CASE WHEN Result IN (N'FAIL', N'CONDITIONAL') THEN 1 ELSE 0 END) OVER (PARTITION BY WbsItemId) AS Bad
                FROM q WHERE WbsItemId IS NOT NULL AND InspectionType IN (N'WORK', N'HOLD_POINT', N'FINAL'))
            SELECT a.ProjectId, a.Done, a.Failed, ISNULL(b.Inspected, 0) AS Inspected, ISNULL(b.Rework, 0) AS Rework, ISNULL(b.FirstPass, 0) AS FirstPass
            FROM (SELECT ProjectId, COUNT(*) AS Done, SUM(CASE WHEN Result = N'FAIL' THEN 1 ELSE 0 END) AS Failed FROM q GROUP BY ProjectId) a
            LEFT JOIN (SELECT ProjectId, COUNT(*) AS Inspected, SUM(Bad) AS Rework, SUM(CASE WHEN Result = N'PASS' THEN 1 ELSE 0 END) AS FirstPass
                       FROM w WHERE rn = 1 GROUP BY ProjectId) b ON b.ProjectId = a.ProjectId;

            SELECT n.ProjectId, COUNT(*) AS A, SUM(CASE WHEN n.Severity IN (N'MAJOR', N'CRITICAL') THEN 1 ELSE 0 END) AS B
            FROM ops.NonConformance n JOIN prj.Project p ON p.Id = n.ProjectId
            WHERE p.TenantId = @tenantId AND p.CompanyId = @companyId AND n.IsDeleted = 0 AND CAST(n.CreatedAt AS date) <= @asOf
            GROUP BY n.ProjectId;

            SELECT d.ProjectId, CAST(SUM(d.ManpowerCount) AS decimal(19,4)) AS Total, COUNT(*) AS N
            FROM ops.SiteDiary d JOIN prj.Project p ON p.Id = d.ProjectId
            WHERE p.TenantId = @tenantId AND p.CompanyId = @companyId AND d.IsDeleted = 0 AND d.Status = N'CONFIRMED' AND d.ManpowerCount > 0
              AND d.DiaryDate <= @asOf
            GROUP BY d.ProjectId;

            SELECT a.ProjectId, SUM(a.TotalAmount) AS Total, COUNT(*) AS N
            FROM acp.Acceptance a JOIN prj.Project p ON p.Id = a.ProjectId
            WHERE p.TenantId = @tenantId AND p.CompanyId = @companyId AND a.IsDeleted = 0 AND a.AcceptanceType = N'INVESTOR' AND a.Status = N'APPROVED'
              AND a.AcceptanceDate <= @asOf
            GROUP BY a.ProjectId;

            SELECT u.ProjectId, SUM(u.Hours) AS Total, COUNT(*) AS N
            FROM eqp.UsageLog u JOIN prj.Project p ON p.Id = u.ProjectId
            WHERE p.TenantId = @tenantId AND p.CompanyId = @companyId AND u.UsageDate <= @asOf AND u.Hours > 0
            GROUP BY u.ProjectId;

            SELECT d.ProjectId, SUM(CASE WHEN d.DocType = N'ISSUE' THEN sl.ValueOut ELSE -sl.ValueIn END) AS Total, COUNT(DISTINCT d.Id) AS N
            FROM inv.StockLedger sl JOIN inv.StockDocumentLine dl ON dl.Id = sl.DocumentLineId JOIN inv.StockDocument d ON d.Id = dl.DocumentId
            JOIN prj.Project p ON p.Id = d.ProjectId
            WHERE p.TenantId = @tenantId AND p.CompanyId = @companyId AND d.IsDeleted = 0 AND d.Status = N'POSTED'
              AND d.DocType IN (N'ISSUE', N'RETURN_FROM_SITE') AND d.DocDate <= @asOf
            GROUP BY d.ProjectId;

            SELECT r.ProjectId,
                   SUM(bt.Amount * CASE WHEN DATEDIFF(day, CAST(r.CreatedAt AS date), bt.TxnDate) > 0 THEN DATEDIFF(day, CAST(r.CreatedAt AS date), bt.TxnDate) ELSE 0 END) AS Weighted,
                   SUM(bt.Amount) AS Amount, COUNT(*) AS N
            FROM pay.BankTransaction bt JOIN fin.Receivable r ON r.Id = bt.ReceivableId
            WHERE r.TenantId = @tenantId AND r.CompanyId = @companyId AND r.ProjectId IS NOT NULL AND r.IsDeleted = 0
              AND bt.IsDeleted = 0 AND bt.Status = N'POSTED' AND bt.Direction = N'IN' AND bt.TxnDate <= @asOf
            GROUP BY r.ProjectId;

            WITH paid AS (
                SELECT f.ProjectId, f.DueDate,
                       (SELECT MAX(CAST(po.ConfirmedAt AS date)) FROM pay.PaymentOrder po
                        WHERE po.PayableId = f.Id AND po.IsDeleted = 0 AND po.Status = N'CONFIRMED') AS LastPaid
                FROM fin.Payable f
                WHERE f.TenantId = @tenantId AND f.CompanyId = @companyId AND f.ProjectId IS NOT NULL AND f.IsDeleted = 0 AND f.Status = N'PAID'
                  AND f.DueDate IS NOT NULL)
            SELECT ProjectId, COUNT(*) AS A, SUM(CASE WHEN LastPaid <= DueDate THEN 1 ELSE 0 END) AS B
            FROM paid WHERE LastPaid IS NOT NULL AND LastPaid <= @asOf GROUP BY ProjectId;

            WITH flows AS (
                SELECT r.ProjectId, bt.TxnDate AS D, bt.Amount AS A
                FROM pay.BankTransaction bt JOIN fin.Receivable r ON r.Id = bt.ReceivableId
                WHERE r.TenantId = @tenantId AND r.CompanyId = @companyId AND r.ProjectId IS NOT NULL AND r.IsDeleted = 0
                  AND bt.IsDeleted = 0 AND bt.Status = N'POSTED' AND bt.Direction = N'IN'
                UNION ALL
                SELECT f.ProjectId, CAST(po.ConfirmedAt AS date), -po.Amount
                FROM pay.PaymentOrder po JOIN fin.Payable f ON f.Id = po.PayableId
                WHERE f.TenantId = @tenantId AND f.CompanyId = @companyId AND f.ProjectId IS NOT NULL AND po.IsDeleted = 0 AND po.Status = N'CONFIRMED'),
            daily AS (SELECT ProjectId, D, SUM(A) AS A FROM flows WHERE D <= @asOf GROUP BY ProjectId, D),
            cum AS (SELECT ProjectId, SUM(A) OVER (PARTITION BY ProjectId ORDER BY D ROWS UNBOUNDED PRECEDING) AS C FROM daily)
            SELECT ProjectId, MIN(C) AS MinCum, COUNT(*) AS Days FROM cum GROUP BY ProjectId;
            """, new { tenantId, companyId, asOf, statuses = BenchmarkStatuses });

        var bases = (await g.ReadAsync<BaseRow>()).ToList();
        var ledger = (await g.ReadAsync<LedgerRow>()).ToDictionary(x => x.ProjectId);
        var budget = (await g.ReadAsync<CountRow>()).GroupBy(x => x.ProjectId).ToDictionary(x => x.Key, x => x.First().Total);
        var wbs = (await g.ReadAsync<WbsRow>()).ToDictionary(x => x.ProjectId);
        var qa = (await g.ReadAsync<QaRow>()).ToDictionary(x => x.ProjectId);
        var ncr = (await g.ReadAsync<Count2Row>()).ToDictionary(x => x.ProjectId);
        var diary = (await g.ReadAsync<CountRow>()).ToDictionary(x => x.ProjectId);
        var acc = (await g.ReadAsync<CountRow>()).ToDictionary(x => x.ProjectId);
        var eqp = (await g.ReadAsync<CountRow>()).ToDictionary(x => x.ProjectId);
        var mat = (await g.ReadAsync<CountRow>()).ToDictionary(x => x.ProjectId);
        var col = (await g.ReadAsync<CollectRow>()).ToDictionary(x => x.ProjectId);
        var pay = (await g.ReadAsync<Count2Row>()).ToDictionary(x => x.ProjectId);
        var cash = (await g.ReadAsync<CashRow>()).ToDictionary(x => x.ProjectId);

        static DateOnly? D(DateTime? d) => d is { } v ? DateOnly.FromDateTime(v) : null;
        return bases.Select(b =>
        {
            var f = new ProjectFacts(b.ProjectId, b.Status, b.ProjectTypeCode, b.GrossFloorArea, b.Region, b.DeliveryMethod, D(b.StartDate), D(b.PlannedEndDate),
                D(b.ActualEndDate), b.ContractValue, b.BenchmarkExcluded, b.BenchmarkExcludedReason, b.PricingType);
            if (ledger.TryGetValue(b.ProjectId, out var l))
                f = f with
                {
                    CostIncurred = l.CostIncurred, CostCommitted = l.CostCommitted, CostEntries = l.CostEntries, CostLabor = l.CostLabor,
                    CostMaterial = l.CostMaterial, CostEquipment = l.CostEquipment, CostSubcontract = l.CostSubcontract, CostUncoded = l.CostUncoded,
                    RevenueIncurred = l.RevenueIncurred, RevenueEntries = l.RevenueEntries,
                };
            if (budget.TryGetValue(b.ProjectId, out var bu)) f = f with { ApprovedBudget = bu };
            if (wbs.TryGetValue(b.ProjectId, out var w)) f = f with { WbsFinished = w.Finished, WbsOnTime = w.OnTime, WbsDelayDays = w.DelayDays };
            if (qa.TryGetValue(b.ProjectId, out var q))
                f = f with { InspectionsDone = q.Done, InspectionsFailed = q.Failed, InspectedWbs = q.Inspected, ReworkWbs = q.Rework, FirstPassWbs = q.FirstPass };
            if (ncr.TryGetValue(b.ProjectId, out var n)) f = f with { NcrCount = n.A, NcrMajor = n.B };
            if (diary.TryGetValue(b.ProjectId, out var di)) f = f with { Mandays = di.Total, Diaries = di.N };
            if (acc.TryGetValue(b.ProjectId, out var a)) f = f with { AcceptedValue = a.Total, Acceptances = a.N };
            if (eqp.TryGetValue(b.ProjectId, out var e)) f = f with { EquipmentHours = e.Total, UsageLogs = e.N };
            if (mat.TryGetValue(b.ProjectId, out var m)) f = f with { MaterialIssueValue = m.Total, StockDocuments = m.N };
            if (col.TryGetValue(b.ProjectId, out var c)) f = f with { CollectionWeightedDays = c.Weighted, CollectedAmount = c.Amount, Collections = c.N };
            if (pay.TryGetValue(b.ProjectId, out var p)) f = f with { PaidPayables = p.A, PaidOnTime = p.B };
            if (cash.TryGetValue(b.ProjectId, out var ca)) f = f with { CashMinCumulative = ca.MinCum, CashDays = ca.Days };
            return f;
        }).ToList();
    }

    private sealed record PartnerCount(long PartnerId, int A, int B);
    private sealed record PartnerPrice(long PartnerId, decimal PriceIndex, int Points);

    public async Task<IReadOnlyList<PartnerFacts>> PartnerFactsAsync(long tenantId, long companyId, DateOnly asOf)
    {
        using var g = await MultiAsync("""
            SELECT po.SupplierPartnerId AS PartnerId, COUNT(*) AS A,
                   SUM(CASE WHEN d.ActualDate <= COALESCE(d.OriginalDate, d.ExpectedDate, po.ExpectedDeliveryDate) THEN 1 ELSE 0 END) AS B
            FROM pur.Delivery d JOIN pur.PurchaseOrder po ON po.Id = d.PoId
            WHERE po.TenantId = @tenantId AND po.CompanyId = @companyId AND po.IsDeleted = 0 AND po.SupplierPartnerId IS NOT NULL
              AND d.Status = N'DELIVERED' AND d.ActualDate IS NOT NULL AND d.ActualDate <= @asOf AND COALESCE(d.OriginalDate, d.ExpectedDate, po.ExpectedDeliveryDate) IS NOT NULL
            GROUP BY po.SupplierPartnerId;

            WITH h AS (
                SELECT ph.MaterialId, ph.UomId, ph.PartnerId, ph.UnitPrice
                FROM mat.PriceHistory ph JOIN pur.PurchaseOrderLine pl ON pl.Id = ph.PoLineId JOIN pur.PurchaseOrder po ON po.Id = pl.PoId
                WHERE ph.TenantId = @tenantId AND po.CompanyId = @companyId AND po.IsDeleted = 0 AND po.Status NOT IN (N'DRAFT', N'CANCELLED')
                  AND ph.SourceType = N'PURCHASE_ORDER' AND ph.PartnerId IS NOT NULL AND ph.UnitPrice > 0
                  AND ph.PriceDate > DATEADD(month, -12, @asOf) AND ph.PriceDate <= @asOf),
            k AS (SELECT MaterialId, UomId FROM h GROUP BY MaterialId, UomId HAVING COUNT(DISTINCT PartnerId) >= 2),
            m AS (SELECT DISTINCT h.MaterialId, h.UomId,
                         PERCENTILE_CONT(0.5) WITHIN GROUP (ORDER BY h.UnitPrice) OVER (PARTITION BY h.MaterialId, h.UomId) AS Med
                  FROM h JOIN k ON k.MaterialId = h.MaterialId AND k.UomId = h.UomId)
            SELECT h.PartnerId, CAST(AVG(CAST(h.UnitPrice AS float) / m.Med) * 100 AS decimal(19,4)) AS PriceIndex, COUNT(*) AS Points
            FROM h JOIN m ON m.MaterialId = h.MaterialId AND m.UomId = h.UomId
            WHERE m.Med > 0
            GROUP BY h.PartnerId;

            SELECT COALESCE(sd.PartnerId, po.SupplierPartnerId) AS PartnerId, COUNT(*) AS A, SUM(CASE WHEN i.Result = N'FAIL' THEN 1 ELSE 0 END) AS B
            FROM ops.QualityInspection i JOIN inv.StockDocument sd ON sd.Id = i.StockDocumentId LEFT JOIN pur.PurchaseOrder po ON po.Id = sd.PoId
            WHERE i.TenantId = @tenantId AND i.CompanyId = @companyId AND i.IsDeleted = 0 AND i.Status = N'DONE' AND i.Result <> N'PENDING'
              AND i.InspectionType = N'MATERIAL_INCOMING' AND i.InspectionDate <= @asOf AND COALESCE(sd.PartnerId, po.SupplierPartnerId) IS NOT NULL
            GROUP BY COALESCE(sd.PartnerId, po.SupplierPartnerId);

            SELECT n.ResponsiblePartnerId AS PartnerId, COUNT(*) AS A, 0 AS B
            FROM ops.NonConformance n
            WHERE n.TenantId = @tenantId AND n.CompanyId = @companyId AND n.IsDeleted = 0 AND n.ResponsiblePartnerId IS NOT NULL
              AND CAST(n.CreatedAt AS date) <= @asOf
            GROUP BY n.ResponsiblePartnerId;

            SELECT fi.ResponsiblePartnerId AS PartnerId, COUNT(*) AS A, 0 AS B
            FROM ops.FieldIssue fi
            WHERE fi.TenantId = @tenantId AND fi.CompanyId = @companyId AND fi.IsDeleted = 0 AND fi.ResponsiblePartnerId IS NOT NULL
              AND fi.Status <> N'CANCELLED' AND CAST(fi.ObservedAt AS date) <= @asOf
            GROUP BY fi.ResponsiblePartnerId;
            """, new { tenantId, companyId, asOf });
        var del = (await g.ReadAsync<PartnerCount>()).ToDictionary(x => x.PartnerId);
        var price = (await g.ReadAsync<PartnerPrice>()).ToDictionary(x => x.PartnerId);
        var insp = (await g.ReadAsync<PartnerCount>()).ToDictionary(x => x.PartnerId);
        var ncr = (await g.ReadAsync<PartnerCount>()).ToDictionary(x => x.PartnerId);
        var issues = (await g.ReadAsync<PartnerCount>()).ToDictionary(x => x.PartnerId);
        var ids = del.Keys.Concat(price.Keys).Concat(insp.Keys).Concat(ncr.Keys).Concat(issues.Keys).Distinct().OrderBy(x => x);
        return ids.Select(id => new PartnerFacts(id)
        {
            Deliveries = del.GetValueOrDefault(id)?.A ?? 0, DeliveriesOnTime = del.GetValueOrDefault(id)?.B ?? 0,
            PriceIndex = price.GetValueOrDefault(id)?.PriceIndex, PricePoints = price.GetValueOrDefault(id)?.Points ?? 0,
            IncomingInspections = insp.GetValueOrDefault(id)?.A ?? 0, IncomingFailed = insp.GetValueOrDefault(id)?.B ?? 0,
            Ncrs = ncr.GetValueOrDefault(id)?.A ?? 0, FieldIssues = issues.GetValueOrDefault(id)?.A ?? 0,
        }).ToList();
    }

    // ------------------------------------------------------------------ data sets
    public Task AcquireComputeLockAsync(long tenantId, long companyId) =>
        ExecAsync("""
            DECLARE @r int;
            EXEC @r = sp_getapplock @Resource = @res, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 60000;
            IF @r < 0 THROW 50001, N'Đang có một lần tính benchmark khác cho doanh nghiệp này.', 1;
            """, new { res = $"bmk:{tenantId}:{companyId}" });

    public Task<long> InsertDataSetAsync(long tenantId, long companyId, DateOnly asOf, string trigger, long? userId) =>
        ScalarAsync<long>("""
            UPDATE bmk.DataSet SET IsCurrent = 0 WHERE TenantId = @tenantId AND CompanyId = @companyId AND IsCurrent = 1;
            INSERT bmk.DataSet(TenantId, CompanyId, AsOfDate, TriggerType, IsCurrent, CreatedBy) OUTPUT inserted.Id
            VALUES (@tenantId, @companyId, @asOf, @trigger, 1, @userId);
            """, new { tenantId, companyId, asOf, trigger, userId });

    public async Task InsertObservationsAsync(long tenantId, long companyId, long dataSetId, IReadOnlyList<ObservationRow> rows)
    {
        // set-based insert from a JSON array (one round trip per chunk)
        foreach (var chunk in rows.Chunk(2000))
        {
            var json = JsonSerializer.Serialize(chunk);
            await ExecAsync("""
                INSERT bmk.Observation(TenantId, CompanyId, DataSetId, DefinitionCode, ProjectId, PartnerId, Status, Value, Numerator, Denominator, SourceCount,
                    ExclusionReason, PeriodFrom, PeriodTo, ProjectStatus, ProjectTypeCode, AreaBand, ValueBand, Region, StartYear, PricingType, DeliveryMethod,
                    GrossFloorArea)
                SELECT @tenantId, @companyId, @dataSetId, j.DefinitionCode, j.ProjectId, j.PartnerId, j.Status, j.Value, j.Numerator, j.Denominator, j.SourceCount,
                       j.ExclusionReason, j.PeriodFrom, j.PeriodTo, j.ProjectStatus, j.ProjectTypeCode, j.AreaBand, j.ValueBand, j.Region, j.StartYear,
                       j.PricingType, j.DeliveryMethod, j.GrossFloorArea
                FROM OPENJSON(@json) WITH (DefinitionCode nvarchar(50), ProjectId bigint, PartnerId bigint, Status nvarchar(10), Value decimal(28,6),
                    Numerator decimal(28,6), Denominator decimal(28,6), SourceCount int, ExclusionReason nvarchar(300), PeriodFrom date, PeriodTo date,
                    ProjectStatus nvarchar(20), ProjectTypeCode nvarchar(50), AreaBand nvarchar(10), ValueBand nvarchar(10), Region nvarchar(20), StartYear int,
                    PricingType nvarchar(20), DeliveryMethod nvarchar(30), GrossFloorArea decimal(18,2)) j
                """, new { tenantId, companyId, dataSetId, json });
        }
    }

    public Task FinishDataSetAsync(long dataSetId, int projects, int partners, int valid, int excluded, int shared) =>
        ExecAsync("""
            UPDATE bmk.DataSet SET ProjectCount = @projects, PartnerCount = @partners, ValidCount = @valid, ExcludedCount = @excluded, SharedCount = @shared
            WHERE Id = @dataSetId
            """, new { dataSetId, projects, partners, valid, excluded, shared });

    private const string DataSetSelect = """
        SELECT d.Id, d.AsOfDate, d.TriggerType, d.ProjectCount, d.PartnerCount, d.ValidCount, d.ExcludedCount, d.SharedCount, d.IsCurrent, d.CreatedAt,
               u.FullName AS CreatedByName
        FROM bmk.DataSet d LEFT JOIN core.AppUser u ON u.Id = d.CreatedBy
        """;

    public Task<DataSetDto?> CurrentDataSetAsync(long tenantId, long companyId) =>
        FirstAsync<DataSetDto>(DataSetSelect + " WHERE d.TenantId = @tenantId AND d.CompanyId = @companyId AND d.IsCurrent = 1", new { tenantId, companyId });

    public Task<DataSetDto?> DataSetAsync(long tenantId, long companyId, long id) =>
        FirstAsync<DataSetDto>(DataSetSelect + " WHERE d.TenantId = @tenantId AND d.CompanyId = @companyId AND d.Id = @id", new { tenantId, companyId, id });

    public async Task<IReadOnlyList<DataSetDto>> DataSetsAsync(long tenantId, long companyId, int take) =>
        (await QueryAsync<DataSetDto>(DataSetSelect.Replace("SELECT d.Id", "SELECT TOP (@take) d.Id")
            + " WHERE d.TenantId = @tenantId AND d.CompanyId = @companyId ORDER BY d.Id DESC", new { tenantId, companyId, take })).ToList();

    private const string ObservationSelect = """
        SELECT DefinitionCode, ProjectId, PartnerId, Status, Value, Numerator, Denominator, SourceCount, ExclusionReason, PeriodFrom, PeriodTo, ProjectStatus,
               ProjectTypeCode, AreaBand, ValueBand, Region, StartYear, PricingType, DeliveryMethod, GrossFloorArea
        FROM bmk.Observation
        """;

    public async Task<IReadOnlyList<ObservationRow>> ObservationsAsync(long dataSetId, IReadOnlyCollection<string> codes) =>
        (await QueryAsync<ObservationRow>(ObservationSelect + " WHERE DataSetId = @dataSetId AND DefinitionCode IN @codes", new { dataSetId, codes })).ToList();

    public async Task<IReadOnlyList<ObservationRow>> ProjectObservationsAsync(long dataSetId, long projectId) =>
        (await QueryAsync<ObservationRow>(ObservationSelect + " WHERE DataSetId = @dataSetId AND ProjectId = @projectId", new { dataSetId, projectId })).ToList();

    public async Task<IReadOnlyList<(long TenantId, long CompanyId)>> CompaniesDueAsync(DateOnly today) =>
        (await QueryAsync<(long, long)>("""
            SELECT c.TenantId, c.Id FROM core.Company c
            WHERE c.IsDeleted = 0 AND c.Status = N'ACTIVE'
              AND EXISTS (SELECT 1 FROM prj.Project p WHERE p.CompanyId = c.Id AND p.IsDeleted = 0 AND p.Status IN (N'ACTIVE', N'ON_HOLD', N'COMPLETED', N'CLOSED'))
              AND NOT EXISTS (SELECT 1 FROM bmk.DataSet d WHERE d.CompanyId = c.Id AND d.IsCurrent = 1 AND d.AsOfDate >= @today)
            """, new { today })).ToList();

    // ------------------------------------------------------------------ scope helpers
    public async Task<HashSet<long>> ProjectIdsInScopeAsync(long tenantId, long companyId, ProjectScope scope, long userId)
    {
        if (scope.IsEmpty) return [];
        return (await QueryAsync<long>($"""
            SELECT p.Id FROM prj.Project p WHERE p.TenantId = @tenantId AND p.CompanyId = @companyId AND p.IsDeleted = 0 AND {ScopeSql.ProjectPredicate}
            """, ScopeSql.Params(scope, userId, new { tenantId, companyId }))).ToHashSet();
    }

    public async Task<IReadOnlyDictionary<long, (string Code, string Name, string Status)>> ProjectNamesAsync(long tenantId, IReadOnlyCollection<long> ids)
    {
        if (ids.Count == 0) return new Dictionary<long, (string, string, string)>();
        return (await QueryAsync<(long Id, string Code, string Name, string Status)>(
                "SELECT Id, ProjectCode, ProjectName, Status FROM prj.Project WHERE TenantId = @tenantId AND Id IN @ids", new { tenantId, ids }))
            .ToDictionary(x => x.Id, x => (x.Code, x.Name, x.Status));
    }

    public async Task<IReadOnlyList<(long ProjectId, string CostCode, string CostName, decimal Amount)>> CostByRootCodeAsync(long tenantId,
        IReadOnlyCollection<long> projectIds)
    {
        if (projectIds.Count == 0) return [];
        return (await QueryAsync<(long, string, string, decimal)>("""
            WITH tree AS (
                SELECT c.Id, c.Id AS RootId FROM est.CostCode c WHERE c.TenantId = @tenantId AND c.ParentId IS NULL
                UNION ALL
                SELECT c.Id, t.RootId FROM est.CostCode c JOIN tree t ON c.ParentId = t.Id WHERE c.TenantId = @tenantId)
            SELECT l.ProjectId, ISNULL(r.CostCode, N'(chưa gắn mã)') AS CostCode, ISNULL(r.CostName, N'Chi phí chưa gắn mã chi phí') AS CostName,
                   SUM(l.Amount) AS Amount
            FROM fin.ProjectLedger l LEFT JOIN tree t ON t.Id = l.CostCodeId LEFT JOIN est.CostCode r ON r.Id = t.RootId
            WHERE l.TenantId = @tenantId AND l.ProjectId IN @projectIds AND l.Category = N'COST' AND l.Stage = N'INCURRED'
            GROUP BY l.ProjectId, r.CostCode, r.CostName
            HAVING SUM(l.Amount) <> 0
            OPTION (MAXRECURSION 20)
            """, new { tenantId, projectIds })).ToList();
    }

    public async Task<IReadOnlyList<(long Id, string Code, string Name, bool IsSupplier, bool IsSubcontractor, decimal? Score, int Evaluations)>> PartnersAsync(
        long tenantId, long companyId, IReadOnlyCollection<long> ids)
    {
        if (ids.Count == 0) return [];
        return (await QueryAsync<(long, string, string, bool, bool, decimal?, int)>("""
            SELECT pt.Id, pt.PartnerCode, pt.PartnerName, pt.IsSupplier, pt.IsSubcontractor, ev.Score, ISNULL(ev.N, 0)
            FROM core.Partner pt
            OUTER APPLY (SELECT CAST(AVG(e.OverallScore) AS decimal(18,2)) AS Score, COUNT(*) AS N FROM core.PartnerEvaluation e
                         WHERE e.PartnerId = pt.Id AND e.CompanyId = @companyId AND e.IsDeleted = 0 AND e.OverallScore IS NOT NULL) ev
            WHERE pt.TenantId = @tenantId AND pt.Id IN @ids AND pt.IsDeleted = 0
            """, new { tenantId, companyId, ids })).ToList();
    }

    // ------------------------------------------------------------------ comparisons
    public Task<long> InsertComparisonAsync(long tenantId, long companyId, string no, string title, long? projectId, long dataSetId, string criteria,
        string result, long userId) =>
        ScalarAsync<long>("""
            INSERT bmk.Comparison(TenantId, CompanyId, ComparisonNo, Title, ProjectId, DataSetId, Criteria, Result, CreatedBy) OUTPUT inserted.Id
            VALUES (@tenantId, @companyId, @no, @title, @projectId, @dataSetId, @criteria, @result, @userId)
            """, new { tenantId, companyId, no, title, projectId, dataSetId, criteria, result, userId });

    public Task<ComparisonRow?> ComparisonAsync(long tenantId, long companyId, long id) =>
        FirstAsync<ComparisonRow>("""
            SELECT Id, CompanyId, ComparisonNo, Title, ProjectId, DataSetId, Criteria, Status, CreatedAt, CreatedBy
            FROM bmk.Comparison WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id = @id
            """, new { tenantId, companyId, id });

    public async Task<IReadOnlyList<ComparisonListItem>> ComparisonsAsync(long tenantId, long companyId, long? projectId, bool includeArchived) =>
        (await QueryAsync<ComparisonListItem>("""
            SELECT c.Id, c.ComparisonNo, c.Title, c.ProjectId, p.ProjectCode, c.DataSetId, d.AsOfDate, c.Status, c.CreatedAt, u.FullName AS CreatedByName, c.CreatedBy
            FROM bmk.Comparison c JOIN bmk.DataSet d ON d.Id = c.DataSetId LEFT JOIN prj.Project p ON p.Id = c.ProjectId LEFT JOIN core.AppUser u ON u.Id = c.CreatedBy
            WHERE c.TenantId = @tenantId AND c.CompanyId = @companyId AND (@projectId IS NULL OR c.ProjectId = @projectId)
              AND (@includeArchived = 1 OR c.Status = N'ACTIVE')
            ORDER BY c.Id DESC
            """, new { tenantId, companyId, projectId, includeArchived })).ToList();

    public Task SetComparisonStatusAsync(long id, string status, long userId) =>
        ExecAsync("UPDATE bmk.Comparison SET Status = @status, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @id", new { id, status, userId });

    // ------------------------------------------------------------------ consent + industry pool
    public async Task<IReadOnlyList<ConsentHistoryItem>> ConsentHistoryAsync(long tenantId, long companyId) =>
        (await QueryAsync<ConsentHistoryItem>("""
            SELECT s.Id, s.Category, s.Decision, s.PolicyVersion, s.Note, s.DecidedAt, u.FullName AS DecidedByName
            FROM bmk.SharingConsent s LEFT JOIN core.AppUser u ON u.Id = s.DecidedBy
            WHERE s.TenantId = @tenantId AND s.CompanyId = @companyId ORDER BY s.Id DESC
            """, new { tenantId, companyId })).ToList();

    public Task InsertConsentAsync(long tenantId, long companyId, string category, string decision, string policyVersion, string? note, long userId) =>
        ExecAsync("""
            INSERT bmk.SharingConsent(TenantId, CompanyId, Category, Decision, PolicyVersion, Note, DecidedBy)
            VALUES (@tenantId, @companyId, @category, @decision, @policyVersion, @note, @userId)
            """, new { tenantId, companyId, category, decision, policyVersion, note, userId });

    public Task<int> DeletePoolAsync(string companyKey, string category) =>
        ExecAsync("DELETE FROM bmk.IndustryObservation WHERE CompanyKey = @companyKey AND Category = @category", new { companyKey, category });

    public async Task<int> ContributeAsync(string contributorKey, string companyKey,
        IReadOnlyList<(string ProjectKey, string Code, string Category, IndustryRow Row)> rows, DateOnly on)
    {
        var n = 0;
        foreach (var chunk in rows.Chunk(2000))
        {
            var json = JsonSerializer.Serialize(chunk.Select(r => new
            {
                r.ProjectKey, r.Code, r.Category, r.Row.ProjectTypeCode, r.Row.AreaBand, r.Row.ValueBand, r.Row.Region, r.Row.StartYear, r.Row.Value,
            }));
            await ExecAsync("""
                DELETE i FROM bmk.IndustryObservation i
                JOIN OPENJSON(@json) WITH (ProjectKey char(64), Code nvarchar(50)) j ON j.ProjectKey = i.ProjectKey AND j.Code = i.DefinitionCode
                WHERE i.CompanyKey = @companyKey;
                INSERT bmk.IndustryObservation(ContributorKey, CompanyKey, ProjectKey, DefinitionCode, Category, Value, ProjectTypeCode, AreaBand, ValueBand,
                    Region, StartYear, ContributedOn)
                SELECT @contributorKey, @companyKey, j.ProjectKey, j.Code, j.Category, j.Value, j.ProjectTypeCode, j.AreaBand, j.ValueBand, j.Region, j.StartYear, @on
                FROM OPENJSON(@json) WITH (ProjectKey char(64), Code nvarchar(50), Category nvarchar(20), Value decimal(28,6), ProjectTypeCode nvarchar(50),
                    AreaBand nvarchar(10), ValueBand nvarchar(10), Region nvarchar(20), StartYear int) j;
                """, new { json, contributorKey, companyKey, on });
            n += chunk.Length;
        }
        return n;
    }

    public async Task<IReadOnlyDictionary<string, int>> PoolCountsAsync(string companyKey) =>
        (await QueryAsync<(string Category, int N)>(
            "SELECT Category, COUNT(*) FROM bmk.IndustryObservation WHERE CompanyKey = @companyKey GROUP BY Category", new { companyKey }))
        .ToDictionary(x => x.Category, x => x.N);

    public async Task<IndustryCell> IndustryCellAsync(string code, string projectTypeCode, string? areaBand, string? valueBand)
    {
        // only aggregates leave the pool; percentiles are computed by SQL Server over the whole cell
        var head = await FirstAsync<(int Enterprises, int Projects)>("""
            SELECT COUNT(DISTINCT ContributorKey), COUNT(DISTINCT ProjectKey) FROM bmk.IndustryObservation
            WHERE DefinitionCode = @code AND ProjectTypeCode = @projectTypeCode
              AND (@areaBand IS NULL OR AreaBand = @areaBand) AND (@valueBand IS NULL OR ValueBand = @valueBand)
            """, new { code, projectTypeCode, areaBand, valueBand });
        if (head.Enterprises < BenchmarkValues.IndustryMinEnterprises || head.Projects < BenchmarkValues.IndustryMinProjects)
            return new IndustryCell(head.Enterprises, head.Projects, null, null, null);
        var p = await FirstAsync<(double P25, double P50, double P75)>("""
            SELECT DISTINCT PERCENTILE_CONT(0.25) WITHIN GROUP (ORDER BY Value) OVER (), PERCENTILE_CONT(0.5) WITHIN GROUP (ORDER BY Value) OVER (),
                   PERCENTILE_CONT(0.75) WITHIN GROUP (ORDER BY Value) OVER ()
            FROM bmk.IndustryObservation
            WHERE DefinitionCode = @code AND ProjectTypeCode = @projectTypeCode
              AND (@areaBand IS NULL OR AreaBand = @areaBand) AND (@valueBand IS NULL OR ValueBand = @valueBand)
            """, new { code, projectTypeCode, areaBand, valueBand });
        return new IndustryCell(head.Enterprises, head.Projects, Math.Round((decimal)p.P25, 4), Math.Round((decimal)p.P50, 4), Math.Round((decimal)p.P75, 4));
    }
}
