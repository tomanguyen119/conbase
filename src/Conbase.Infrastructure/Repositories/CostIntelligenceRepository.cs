using Conbase.Application.Abstractions;
using System.Text.Json;
using Conbase.Application.Finance;
using Conbase.Infrastructure.Data;
using Conbase.Shared;

namespace Conbase.Infrastructure.Repositories;

/// <summary>Reads for Cost Intelligence come from the existing single sources (ledger, budget, contracts, POs, stock, invoices); it writes only its own tables.</summary>
public sealed class CostIntelligenceRepository(IDbSession db) : RepositoryBase(db), ICostIntelligenceRepository
{
    public Task<CiProject?> ProjectAsync(long tenantId, long companyId, long projectId) => FirstAsync<CiProject?>("""
        SELECT p.Id, p.CompanyId, p.ProjectCode, p.ProjectName, p.Status, p.ContractValue, ISNULL(p.ProgressPercent, 0) AS ProgressPercent, cu.CurrencyCode
        FROM prj.Project p JOIN core.Currency cu ON cu.Id = p.CurrencyId
        WHERE p.TenantId = @tenantId AND p.CompanyId = @companyId AND p.Id = @projectId AND p.IsDeleted = 0
        """, new { tenantId, companyId, projectId });

    public async Task<IReadOnlyList<RevenueContractDto>> RevenueContractsAsync(long projectId) =>
        (await QueryAsync<RevenueContractDto>("""
            SELECT c.Id, c.ContractNo, c.ContractName, c.Status, c.OriginalValue, c.ApprovedVariationValue, c.CurrentValue
            FROM ctr.Contract c
            WHERE c.ProjectId = @projectId AND c.IsDeleted = 0 AND c.Direction = N'REVENUE'
              AND c.Status IN (N'ACTIVE', N'SUSPENDED', N'COMPLETED', N'LIQUIDATED')
            ORDER BY c.ContractNo
            """, new { projectId })).ToList();

    private sealed record VersionRow(decimal? OriginalAmount, int? OriginalVersion, decimal? CurrentAmount, int? CurrentVersion);

    public async Task<BudgetVersions> BudgetVersionsAsync(long projectId)
    {
        var r = (await FirstAsync<VersionRow>("""
            SELECT o.TotalAmount AS OriginalAmount, o.VersionNo AS OriginalVersion, c.TotalAmount AS CurrentAmount, c.VersionNo AS CurrentVersion
            FROM (SELECT 1 AS k) x
            OUTER APPLY (SELECT TOP 1 b.TotalAmount, b.VersionNo FROM fin.Budget b
                         WHERE b.ProjectId = @projectId AND b.IsDeleted = 0 AND b.ApprovedAt IS NOT NULL AND b.Status IN (N'APPROVED', N'SUPERSEDED')
                         ORDER BY b.VersionNo) o
            OUTER APPLY (SELECT TOP 1 b.TotalAmount, b.VersionNo FROM fin.Budget b
                         WHERE b.ProjectId = @projectId AND b.IsDeleted = 0 AND b.IsCurrent = 1) c
            """, new { projectId }))!;
        return new BudgetVersions(r.OriginalAmount, r.OriginalVersion, r.CurrentAmount, r.CurrentVersion);
    }

    public async Task<IReadOnlyList<WbsBudgetRow>> WbsBudgetAsync(long projectId) =>
        (await QueryAsync<WbsBudgetRow>("""
            SELECT l.WbsItemId, SUM(l.Amount) AS Amount, MAX(w.ProgressPercent) AS ProgressPercent, MAX(w.PlannedStart) AS PlannedStart, MAX(w.PlannedEnd) AS PlannedEnd
            FROM fin.BudgetLine l JOIN fin.Budget b ON b.Id = l.BudgetId LEFT JOIN prj.WbsItem w ON w.Id = l.WbsItemId
            WHERE b.ProjectId = @projectId AND b.IsCurrent = 1 AND b.IsDeleted = 0
            GROUP BY l.WbsItemId
            """, new { projectId })).ToList();

    public Task<int> VerifiedProgressCountAsync(long projectId) => ScalarAsync<int>(
        "SELECT COUNT(*) FROM ops.ProgressEntry WHERE ProjectId = @projectId AND IsDeleted = 0 AND Status = N'VERIFIED'", new { projectId });

    public async Task<IReadOnlyList<ProfitSnapshotDto>> SnapshotsAsync(long projectId, int take) =>
        (await QueryAsync<ProfitSnapshotDto>("""
            SELECT TOP (@take) Id, SnapshotDate, Source, RevenueAtCompletion, RevenueSource, Budget, Committed, Incurred, Settled, EstimateAtCompletion,
                   ProjectedProfit, MarginPct, ProgressPercent, EarnedValue, PlannedValue, Cpi, Spi, CreatedAt
            FROM fin.ProfitSnapshot WHERE ProjectId = @projectId ORDER BY SnapshotDate DESC
            """, new { projectId, take })).ToList();

    public Task UpsertSnapshotAsync(long tenantId, long companyId, long projectId, DateOnly date, string source, CostIntelligenceDto d, long? userId) =>
        ExecAsync("""
            MERGE fin.ProfitSnapshot WITH (HOLDLOCK) AS t
            USING (SELECT @projectId AS ProjectId, @date AS SnapshotDate) s ON t.ProjectId = s.ProjectId AND t.SnapshotDate = s.SnapshotDate
            WHEN MATCHED THEN UPDATE SET Source = @source, RevenueAtCompletion = @revenue, RevenueSource = @revenueSource, Budget = @budget,
                Committed = @committed, Incurred = @incurred, Settled = @settled, EstimateAtCompletion = @eac, ProjectedProfit = @profit, MarginPct = @margin,
                ProgressPercent = @progress, EarnedValue = @ev, PlannedValue = @pv, Cpi = @cpi, Spi = @spi, CreatedAt = sysutcdatetime(), CreatedBy = @userId
            WHEN NOT MATCHED THEN INSERT (TenantId, CompanyId, ProjectId, SnapshotDate, Source, RevenueAtCompletion, RevenueSource, Budget, Committed, Incurred,
                Settled, EstimateAtCompletion, ProjectedProfit, MarginPct, ProgressPercent, EarnedValue, PlannedValue, Cpi, Spi, CreatedBy)
                VALUES (@tenantId, @companyId, @projectId, @date, @source, @revenue, @revenueSource, @budget, @committed, @incurred, @settled, @eac, @profit,
                        @margin, @progress, @ev, @pv, @cpi, @spi, @userId);
            """, new
        {
            tenantId, companyId, projectId, date = date.ToDateTime(TimeOnly.MinValue), source, revenue = d.RevenueAtCompletion, revenueSource = d.RevenueSource,
            budget = d.CurrentBudget, committed = d.Committed, incurred = d.Incurred, settled = d.Settled, eac = d.EstimateAtCompletion, profit = d.ProjectedProfit,
            margin = d.MarginPct, progress = Math.Clamp(d.ProgressPercent, 0, 100), ev = d.EarnedValue.EarnedValue, pv = d.EarnedValue.PlannedValue,
            cpi = d.EarnedValue.Cpi, spi = d.EarnedValue.Spi, userId,
        });

    private sealed record CountRow(int Open, int High);

    public async Task<(int Open, int High)> AnomalyCountsAsync(long projectId)
    {
        var r = (await FirstAsync<CountRow>("""
            SELECT COUNT(*) AS [Open], ISNULL(SUM(CASE WHEN Severity = N'HIGH' THEN 1 ELSE 0 END), 0) AS High
            FROM fin.CostAnomaly WHERE ProjectId = @projectId AND Status IN (N'OPEN', N'ACKNOWLEDGED')
            """, new { projectId }))!;
        return (r.Open, r.High);
    }

    // ---- rule inputs -------------------------------------------------------------------------------------------------------------

    public async Task<IReadOnlyList<PoPriceRow>> RecentPoLinesAsync(long projectId, DateOnly since) =>
        (await QueryAsync<PoPriceRow>("""
            SELECT TOP 2000 l.Id AS PoLineId, po.Id AS PoId, po.PoNo, po.OrderDate, l.MaterialId, m.MaterialCode, m.MaterialName, l.UomId, po.CurrencyId,
                   l.Quantity, l.UnitPrice, pt.PartnerName AS SupplierName
            FROM pur.PurchaseOrderLine l JOIN pur.PurchaseOrder po ON po.Id = l.PoId JOIN mat.Material m ON m.Id = l.MaterialId
            LEFT JOIN core.Partner pt ON pt.Id = po.SupplierPartnerId
            WHERE po.ProjectId = @projectId AND po.IsDeleted = 0 AND l.MaterialId IS NOT NULL AND l.UnitPrice > 0 AND po.OrderDate >= @since
              AND po.Status IN (N'APPROVED', N'SENT', N'PARTIALLY_RECEIVED', N'RECEIVED', N'CLOSED')
            ORDER BY po.OrderDate DESC, l.Id
            """, new { projectId, since = since.ToDateTime(TimeOnly.MinValue) })).ToList();

    public async Task<IReadOnlyList<PriceRefRow>> PriceReferencesAsync(long tenantId, IReadOnlyCollection<long> materialIds, DateOnly since)
    {
        if (materialIds.Count == 0) return [];
        var result = new List<PriceRefRow>();
        foreach (var chunk in materialIds.Chunk(500))
            result.AddRange(await QueryAsync<PriceRefRow>("""
                SELECT MaterialId, UomId, CurrencyId, UnitPrice, PriceDate, PoLineId FROM mat.PriceHistory
                WHERE TenantId = @tenantId AND MaterialId IN @ids AND PriceDate >= @since AND UnitPrice > 0
                """, new { tenantId, ids = chunk, since = since.ToDateTime(TimeOnly.MinValue) }));
        return result;
    }

    public async Task<IReadOnlyList<InvoiceRow>> PostedInvoicesAsync(long projectId) =>
        (await QueryAsync<InvoiceRow>("""
            SELECT TOP 1000 i.Id, i.InvoiceNo, i.InvoiceSeries, i.InvoiceDate, i.PartnerId, pt.PartnerName, i.TotalAmount
            FROM fin.ApInvoice i JOIN core.Partner pt ON pt.Id = i.PartnerId
            WHERE i.ProjectId = @projectId AND i.IsDeleted = 0 AND i.Status = N'POSTED' AND i.InvoiceDate >= DATEADD(day, -400, CAST(sysutcdatetime() AS date))
            ORDER BY i.InvoiceDate DESC
            """, new { projectId })).ToList();

    public async Task<IReadOnlyList<LedgerEntryRow>> UnallocatedEntriesAsync(long tenantId, long projectId) =>
        (await QueryAsync<LedgerEntryRow>("""
            SELECT TOP 500 Id, Stage, SourceType, SourceId, EntryDate, Amount, Description FROM fin.ProjectLedger
            WHERE TenantId = @tenantId AND ProjectId = @projectId AND Category = N'COST' AND CostCodeId IS NULL AND Stage IN (N'COMMITTED', N'INCURRED')
            ORDER BY EntryDate DESC, Id DESC
            """, new { tenantId, projectId })).ToList();

    public async Task<IReadOnlyList<MaterialUsageRow>> MaterialUsageAsync(long projectId) =>
        (await QueryAsync<MaterialUsageRow>("""
            WITH est AS (
                SELECT TOP 1 e.Id FROM est.Estimate e
                WHERE e.ProjectId = @projectId AND e.IsDeleted = 0 AND e.Status = N'APPROVED' AND e.EstimateType IN (N'BUDGET', N'REVISED')
                ORDER BY e.VersionNo DESC, e.ApprovedAt DESC),
            planned AS (
                -- only lines in the material's base unit can be compared with issued base quantities
                -- hand-priced material lines and (V078) material resources of analysed lines
                SELECT x.MaterialId, SUM(x.Qty) AS Qty FROM (
                    SELECT l.MaterialId, l.Quantity AS Qty FROM est.EstimateLine l JOIN est ON est.Id = l.EstimateId JOIN mat.Material m ON m.Id = l.MaterialId
                    WHERE l.MaterialId IS NOT NULL AND l.UomId = m.BaseUomId
                    UNION ALL
                    SELECT r.MaterialId, r.Quantity FROM est.EstimateResource r JOIN est ON est.Id = r.EstimateId JOIN mat.Material m ON m.Id = r.MaterialId
                    WHERE r.MaterialId IS NOT NULL AND r.UomId = m.BaseUomId) x
                GROUP BY x.MaterialId),
            issued AS (
                SELECT dl.MaterialId, SUM(CASE WHEN d.DocType = N'ISSUE' THEN dl.BaseQuantity ELSE -dl.BaseQuantity END) AS Qty
                FROM inv.StockDocumentLine dl JOIN inv.StockDocument d ON d.Id = dl.DocumentId
                WHERE d.ProjectId = @projectId AND d.IsDeleted = 0 AND d.Status = N'POSTED' AND d.DocType IN (N'ISSUE', N'RETURN_FROM_SITE')
                GROUP BY dl.MaterialId)
            SELECT m.Id AS MaterialId, m.MaterialCode, m.MaterialName, u.UomCode, p.Qty AS PlannedQuantity, ISNULL(i.Qty, 0) AS IssuedQuantity
            FROM planned p JOIN mat.Material m ON m.Id = p.MaterialId LEFT JOIN mat.Uom u ON u.Id = m.BaseUomId LEFT JOIN issued i ON i.MaterialId = p.MaterialId
            """, new { projectId })).ToList();

    public async Task<IReadOnlyList<ContractPayableRow>> CostContractPayablesAsync(long projectId) =>
        (await QueryAsync<ContractPayableRow>("""
            SELECT c.Id AS ContractId, c.ContractNo, pt.PartnerName, c.CurrentValue, ISNULL(c.VatRate, 0) AS VatRate, SUM(p.Amount) AS Payables, COUNT(*) AS PayableCount
            FROM ctr.Contract c JOIN fin.Payable p ON p.ContractId = c.Id LEFT JOIN core.Partner pt ON pt.Id = c.PartnerId
            WHERE c.ProjectId = @projectId AND c.IsDeleted = 0 AND c.Direction = N'COST' AND c.Status NOT IN (N'DRAFT', N'CANCELLED')
              AND p.IsDeleted = 0 AND p.Status <> N'CANCELLED' AND p.SourceType <> N'ADVANCE'
            GROUP BY c.Id, c.ContractNo, pt.PartnerName, c.CurrentValue, c.VatRate
            """, new { projectId })).ToList();

    // ---- anomaly persistence -----------------------------------------------------------------------------------------------------

    private sealed record ExistingAnomaly(long Id, string Status);

    public async Task<(long Id, bool Created, bool Reopened)> UpsertAnomalyAsync(long tenantId, long companyId, long projectId, AnomalyFinding f, string evidenceJson,
        DateTime now)
    {
        var p = new
        {
            tenantId, companyId, projectId, f.RuleCode, f.Severity, f.Confidence, Title = Cut(f.Title, 300), Explanation = Cut(f.Explanation, 2000),
            Suggestion = Cut(f.Suggestion, 2000), f.ActualValue, f.ExpectedValue, f.DeviationPct, f.AmountAtRisk, f.SourceType, f.SourceId,
            SourceRef = f.SourceRef is null ? null : Cut(f.SourceRef, 100), evidenceJson, f.Fingerprint, now,
        };
        var existing = await FirstAsync<ExistingAnomaly?>(
            "SELECT Id, Status FROM fin.CostAnomaly WITH (UPDLOCK, HOLDLOCK) WHERE TenantId = @tenantId AND Fingerprint = @Fingerprint", p);
        if (existing is null)
        {
            var id = await ScalarAsync<long>("""
                INSERT fin.CostAnomaly(TenantId, CompanyId, ProjectId, RuleCode, Severity, Confidence, Title, Explanation, Suggestion, ActualValue, ExpectedValue,
                    DeviationPct, AmountAtRisk, SourceType, SourceId, SourceRef, EvidenceJson, Fingerprint, Status, FirstDetectedAt, LastDetectedAt)
                OUTPUT inserted.Id
                VALUES (@tenantId, @companyId, @projectId, @RuleCode, @Severity, @Confidence, @Title, @Explanation, @Suggestion, @ActualValue, @ExpectedValue,
                    @DeviationPct, @AmountAtRisk, @SourceType, @SourceId, @SourceRef, @evidenceJson, @Fingerprint, N'OPEN', @now, @now)
                """, p);
            return (id, true, false);
        }
        if (existing.Status is "RESOLVED" or "DISMISSED")
        {
            // a person already decided on this finding: keep the decision, only record that the condition still holds
            await ExecAsync("UPDATE fin.CostAnomaly SET LastDetectedAt = @now WHERE Id = @id", new { id = existing.Id, now });
            return (existing.Id, false, false);
        }
        var reopen = existing.Status == "CLEARED";
        await ExecAsync("""
            UPDATE fin.CostAnomaly SET Severity = @Severity, Confidence = @Confidence, Title = @Title, Explanation = @Explanation, Suggestion = @Suggestion,
                ActualValue = @ActualValue, ExpectedValue = @ExpectedValue, DeviationPct = @DeviationPct, AmountAtRisk = @AmountAtRisk, SourceRef = @SourceRef,
                EvidenceJson = @evidenceJson, LastDetectedAt = @now,
                Status = CASE WHEN Status = N'CLEARED' THEN N'OPEN' ELSE Status END,
                ResolutionNote = CASE WHEN Status = N'CLEARED' THEN NULL ELSE ResolutionNote END,
                ResolvedBy = CASE WHEN Status = N'CLEARED' THEN NULL ELSE ResolvedBy END,
                ResolvedAt = CASE WHEN Status = N'CLEARED' THEN NULL ELSE ResolvedAt END
            WHERE Id = @id
            """, new
        {
            id = existing.Id, p.Severity, p.Confidence, p.Title, p.Explanation, p.Suggestion, p.ActualValue, p.ExpectedValue, p.DeviationPct, p.AmountAtRisk,
            p.SourceRef, evidenceJson, now,
        });
        return (existing.Id, false, reopen);
    }

    private static string Cut(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";

    public Task<int> ClearMissingAsync(long projectId, IReadOnlyCollection<string> fingerprints, DateTime now) =>
        fingerprints.Count == 0
            ? ExecAsync("""
                UPDATE fin.CostAnomaly SET Status = N'CLEARED', ResolvedAt = @now
                WHERE ProjectId = @projectId AND Status IN (N'OPEN', N'ACKNOWLEDGED')
                """, new { projectId, now })
            : ExecAsync("""
                UPDATE fin.CostAnomaly SET Status = N'CLEARED', ResolvedAt = @now
                WHERE ProjectId = @projectId AND Status IN (N'OPEN', N'ACKNOWLEDGED') AND Fingerprint NOT IN @fingerprints
                """, new { projectId, now, fingerprints });

    private sealed record AnomalyRow(long Id, long ProjectId, string RuleCode, string Severity, decimal Confidence, string Title, string Explanation,
        string Suggestion, decimal? ActualValue, decimal? ExpectedValue, decimal? DeviationPct, decimal? AmountAtRisk, string SourceType, long? SourceId,
        string? SourceRef, string EvidenceJson, string Status, DateTime FirstDetectedAt, DateTime LastDetectedAt, string? ResolutionNote,
        string? ResolvedByName, DateTime? ResolvedAt, string RowVersion);

    private static string AnomalySelect => $"""
        SELECT a.Id, a.ProjectId, a.RuleCode, a.Severity, a.Confidence, a.Title, a.Explanation, a.Suggestion, a.ActualValue, a.ExpectedValue, a.DeviationPct,
               a.AmountAtRisk, a.SourceType, a.SourceId, a.SourceRef, a.EvidenceJson, a.Status, a.FirstDetectedAt, a.LastDetectedAt, a.ResolutionNote,
               u.FullName AS ResolvedByName, a.ResolvedAt, {RowVersionB64("a.RowVersion")} AS RowVersion
        FROM fin.CostAnomaly a LEFT JOIN core.AppUser u ON u.Id = a.ResolvedBy
        """;

    private static CostAnomalyDto Map(AnomalyRow r)
    {
        JsonElement evidence;
        try { evidence = JsonDocument.Parse(r.EvidenceJson).RootElement.Clone(); }
        catch (JsonException) { evidence = JsonDocument.Parse("{}").RootElement.Clone(); }
        return new CostAnomalyDto(r.Id, r.ProjectId, r.RuleCode, r.Severity, r.Confidence, r.Title, r.Explanation, r.Suggestion, r.ActualValue, r.ExpectedValue,
            r.DeviationPct, r.AmountAtRisk, r.SourceType, r.SourceId, r.SourceRef, evidence, r.Status, r.FirstDetectedAt, r.LastDetectedAt, r.ResolutionNote,
            r.ResolvedByName, r.ResolvedAt, r.RowVersion);
    }

    public async Task<PagedResult<CostAnomalyDto>> ListAnomaliesAsync(long projectId, AnomalyQuery q)
    {
        // no status filter = what still needs attention; "ALL" = everything including cleared/decided findings
        const string where = """
            a.ProjectId = @projectId
            AND ((@status IS NULL AND a.Status IN (N'OPEN', N'ACKNOWLEDGED')) OR @status = N'ALL' OR a.Status = @status)
            AND (@rule IS NULL OR a.RuleCode = @rule) AND (@search IS NULL OR a.Title LIKE @search OR a.SourceRef LIKE @search)
            """;
        var p = new { projectId, status = q.Status, rule = q.Rule, search = Like(q.Search), q.Offset, q.PageSize };
        var sort = q.ResolveSort(new Dictionary<string, string>
        {
            ["lastDetectedAt"] = "a.LastDetectedAt", ["amountAtRisk"] = "a.AmountAtRisk",
            ["severity"] = "CASE a.Severity WHEN N'HIGH' THEN 3 WHEN N'MEDIUM' THEN 2 ELSE 1 END",
        }, "CASE a.Severity WHEN N'HIGH' THEN 3 WHEN N'MEDIUM' THEN 2 ELSE 1 END");
        if (q.Sort is null) sort = "CASE a.Severity WHEN N'HIGH' THEN 3 WHEN N'MEDIUM' THEN 2 ELSE 1 END DESC, a.LastDetectedAt DESC";
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) FROM fin.CostAnomaly a WHERE {where}", p);
        var rows = await QueryAsync<AnomalyRow>($"{AnomalySelect} WHERE {where} ORDER BY {sort}, a.Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY", p);
        return new PagedResult<CostAnomalyDto>(rows.Select(Map).ToList(), q.Page, q.PageSize, total);
    }

    public async Task<CostAnomalyDto?> AnomalyAsync(long tenantId, long id)
    {
        var r = await FirstAsync<AnomalyRow?>($"{AnomalySelect} WHERE a.TenantId = @tenantId AND a.Id = @id", new { tenantId, id });
        return r is null ? null : Map(r);
    }

    public Task<AnomalyHead?> AnomalyHeadAsync(long tenantId, long companyId, long id) => FirstAsync<AnomalyHead?>("""
        SELECT Id, ProjectId, Status, Severity, Title FROM fin.CostAnomaly WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id = @id
        """, new { tenantId, companyId, id });

    public async Task<bool> DecideAnomalyAsync(long id, string from, string to, string? note, long userId, byte[]? rowVersion) =>
        await ExecAsync("""
            UPDATE fin.CostAnomaly SET Status = @to, ResolutionNote = ISNULL(@note, ResolutionNote), ResolvedBy = @userId, ResolvedAt = sysutcdatetime()
            WHERE Id = @id AND Status = @from AND (@rowVersion IS NULL OR RowVersion = @rowVersion)
            """, new { id, from, to, note, userId, rowVersion }) == 1;

    public async Task<IReadOnlyList<ProjectRef>> ActiveProjectsAsync() =>
        (await QueryAsync<ProjectRef>("""
            SELECT p.TenantId, p.CompanyId, p.Id AS ProjectId FROM prj.Project p JOIN core.Tenant t ON t.Id = p.TenantId
            WHERE p.IsDeleted = 0 AND p.Status = N'ACTIVE' AND t.Status = N'ACTIVE'
            """)).ToList();
}
