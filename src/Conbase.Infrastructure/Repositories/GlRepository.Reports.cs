using Conbase.Application.Accounting;

namespace Conbase.Infrastructure.Repositories;

/// <summary>Period-end closing register and the ledger reads behind the financial statements (V054).</summary>
public sealed partial class GlRepository
{
    private const string CashPredicate = "(a.Code LIKE N'111%' OR a.Code LIKE N'112%' OR a.Code LIKE N'113%' OR a.Code LIKE N'1281%')";

    private const string AsOfPredicate = "(e.EntryDate <= @asOf OR (e.Kind = N'OPENING' AND e.EntryDate <= @openingsThrough))";

    public async Task<IReadOnlyList<GlUnit>> UnitsAsync(long tenantId, long companyId, DateOnly asOf, DateOnly? openingsThrough = null) =>
        (await QueryAsync<GlUnit>($"""
            SELECT l.AccountId, a.Code, l.PartnerId, l.ProjectId, SUM(l.Debit - l.Credit) AS Net
            FROM gl.JournalLine l JOIN gl.JournalEntry e ON e.Id = l.EntryId JOIN gl.Account a ON a.Id = l.AccountId
            WHERE e.TenantId = @tenantId AND e.CompanyId = @companyId AND {AsOfPredicate}
            GROUP BY l.AccountId, a.Code, l.PartnerId, l.ProjectId
            HAVING SUM(l.Debit - l.Credit) <> 0
            """, new { tenantId, companyId, asOf, openingsThrough = openingsThrough ?? asOf })).ToList();

    /// <summary>Closing steps that only move balances (to 911, to 421, and their cancellations); COGS, VAT offset and CIT are real postings and stay in.</summary>
    private static readonly string TransferKeys = string.Join(", ",
        new[] { GlClosingRules.StepPl, GlClosingRules.StepResult, GlClosingRules.StepCarry }.SelectMany(k => new[] { k, "X" + k }).Select(k => $"N'{k}'"));

    public async Task<IReadOnlyList<GlTurnover>> TurnoverAsync(long tenantId, long companyId, DateOnly from, DateOnly to) =>
        (await QueryAsync<GlTurnover>($"""
            SELECT l.AccountId, a.Code, SUM(l.Debit) AS Debit, SUM(l.Credit) AS Credit
            FROM gl.JournalLine l JOIN gl.JournalEntry e ON e.Id = l.EntryId JOIN gl.Account a ON a.Id = l.AccountId
            WHERE e.TenantId = @tenantId AND e.CompanyId = @companyId AND e.EntryDate BETWEEN @from AND @to
              AND NOT (ISNULL(e.SourceType, N'') = N'{GlSource.Closing}' AND ISNULL(e.SourceKey, N'') IN ({TransferKeys}))
            GROUP BY l.AccountId, a.Code
            """, new { tenantId, companyId, from, to })).ToList();

    public async Task<IReadOnlyList<GlEntryLine>> CashEntryLinesAsync(long tenantId, long companyId, DateOnly from, DateOnly to) =>
        (await QueryAsync<GlEntryLine>($"""
            SELECT l.EntryId, a.Code, l.Debit, l.Credit,
                   CAST(CASE WHEN je.SourceType = N'{GlSource.Closing}' AND je.SourceKey IN (N'{GlClosingRules.StepFx}', N'X{GlClosingRules.StepFx}') THEN 1 ELSE 0 END AS bit) AS Fx
            FROM gl.JournalLine l JOIN gl.Account a ON a.Id = l.AccountId JOIN gl.JournalEntry je ON je.Id = l.EntryId
            WHERE l.EntryId IN (SELECT e.Id FROM gl.JournalEntry e JOIN gl.JournalLine cl ON cl.EntryId = e.Id JOIN gl.Account a ON a.Id = cl.AccountId
                                WHERE e.TenantId = @tenantId AND e.CompanyId = @companyId AND e.EntryDate BETWEEN @from AND @to AND e.Kind <> N'OPENING'
                                  AND {CashPredicate})
            ORDER BY l.EntryId, l.[LineNo]
            """, new { tenantId, companyId, from, to })).ToList();

    public Task<decimal> CashBalanceAsync(long tenantId, long companyId, DateOnly asOf, DateOnly? openingsThrough = null) =>
        ScalarAsync<decimal>($"""
            SELECT ISNULL(SUM(l.Debit - l.Credit), 0)
            FROM gl.JournalLine l JOIN gl.JournalEntry e ON e.Id = l.EntryId JOIN gl.Account a ON a.Id = l.AccountId
            WHERE e.TenantId = @tenantId AND e.CompanyId = @companyId AND {AsOfPredicate} AND {CashPredicate}
            """, new { tenantId, companyId, asOf, openingsThrough = openingsThrough ?? asOf });

    public async Task<GlCompanyInfo> CompanyInfoAsync(long companyId) =>
        (await FirstAsync<GlCompanyInfo?>("SELECT CompanyName, TaxCode, Address FROM core.Company WHERE Id = @companyId", new { companyId }))!;

    /// <summary>Revenue (credit − debit of the REVENUE role account) per project in the period, closing entries excluded.</summary>
    public async Task<IReadOnlyDictionary<long, decimal>> RevenueByProjectAsync(long tenantId, long companyId, DateOnly from, DateOnly to) =>
        (await QueryAsync<(long ProjectId, decimal Amount)>($"""
            SELECT l.ProjectId, SUM(l.Credit - l.Debit)
            FROM gl.JournalLine l JOIN gl.JournalEntry e ON e.Id = l.EntryId
            JOIN gl.AccountRole r ON r.CompanyId = e.CompanyId AND r.RoleCode = N'{GlRoles.Revenue}' AND r.AccountId = l.AccountId
            WHERE e.TenantId = @tenantId AND e.CompanyId = @companyId AND e.EntryDate BETWEEN @from AND @to AND l.ProjectId IS NOT NULL
              AND (e.SourceType IS NULL OR e.SourceType <> N'{GlSource.Closing}')
            GROUP BY l.ProjectId
            """, new { tenantId, companyId, from, to })).ToDictionary(r => r.ProjectId, r => r.Amount);

    public async Task<IReadOnlyDictionary<long, (decimal Budget, decimal ContractValue)>> ProjectCostPlansAsync(long tenantId, long companyId, IReadOnlyCollection<long> ids)
    {
        var result = new Dictionary<long, (decimal Budget, decimal ContractValue)>();
        foreach (var chunk in ids.Chunk(1000))
            foreach (var r in await QueryAsync<(long Id, decimal Budget, decimal ContractValue)>(
                         "SELECT Id, BudgetAmount, ContractValue FROM prj.Project WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id IN @ids",
                         new { tenantId, companyId, ids = chunk }))
                result[r.Id] = (r.Budget, r.ContractValue);
        return result;
    }

    public async Task<IReadOnlyDictionary<long, (string Code, string Name)>> ProjectNamesAsync(long tenantId, long companyId, IReadOnlyCollection<long> ids)
    {
        var result = new Dictionary<long, (string Code, string Name)>();
        foreach (var chunk in ids.Chunk(1000))
            foreach (var r in await QueryAsync<(long Id, string Code, string Name)>(
                         "SELECT Id, ProjectCode, ProjectName FROM prj.Project WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id IN @ids",
                         new { tenantId, companyId, ids = chunk }))
                result[r.Id] = (r.Code, r.Name);
        return result;
    }

    private const string ClosingSelect = """
        SELECT c.Id, c.PeriodFrom, c.PeriodTo, c.CogsAmount, c.VatOffsetAmount, c.CitAmount, c.ProfitBeforeTax, c.NetProfit, c.CarryForward, c.EntryCount, c.Status,
               c.Note, c.CreatedAt, u.FullName AS CreatedByName, c.CancelledAt, x.FullName AS CancelledByName, c.CancelReason, c.FxDiffAmount
        FROM gl.Closing c LEFT JOIN core.AppUser u ON u.Id = c.CreatedBy LEFT JOIN core.AppUser x ON x.Id = c.CancelledBy
        """;

    public async Task<IReadOnlyList<GlClosingDto>> ClosingsAsync(long tenantId, long companyId) =>
        (await QueryAsync<GlClosingDto>($"{ClosingSelect} WHERE c.TenantId = @tenantId AND c.CompanyId = @companyId ORDER BY c.PeriodTo DESC, c.Id DESC",
            new { tenantId, companyId })).ToList();

    public Task<GlClosingDto?> ClosingAsync(long tenantId, long companyId, long id) =>
        FirstAsync<GlClosingDto?>($"{ClosingSelect} WHERE c.TenantId = @tenantId AND c.CompanyId = @companyId AND c.Id = @id", new { tenantId, companyId, id });

    public async Task<DateOnly?> LatestClosingToAsync(long tenantId, long companyId) =>
        await ScalarAsync<DateTime?>("SELECT MAX(PeriodTo) FROM gl.Closing WHERE TenantId = @tenantId AND CompanyId = @companyId AND Status = N'POSTED'",
            new { tenantId, companyId }) is { } d ? DateOnly.FromDateTime(d) : null;

    public Task<long?> LatestPostedClosingIdAsync(long tenantId, long companyId) =>
        ScalarAsync<long?>("""
            SELECT TOP 1 Id FROM gl.Closing WHERE TenantId = @tenantId AND CompanyId = @companyId AND Status = N'POSTED' ORDER BY PeriodTo DESC, Id DESC
            """, new { tenantId, companyId });

    public async Task<bool> LaterClosingExistsAsync(long tenantId, long companyId, DateOnly to) =>
        await ScalarAsync<int>("""
            SELECT COUNT(*) FROM gl.Closing WHERE TenantId = @tenantId AND CompanyId = @companyId AND Status = N'POSTED' AND PeriodTo > @to
            """, new { tenantId, companyId, to }) > 0;

    public Task<long> InsertClosingAsync(long tenantId, long companyId, DateOnly from, DateOnly to, GlClosingPlan plan, bool carryForward, string? note, long userId) =>
        ScalarAsync<long>("""
            INSERT gl.Closing(TenantId, CompanyId, PeriodFrom, PeriodTo, CogsAmount, VatOffsetAmount, CitAmount, ProfitBeforeTax, NetProfit, CarryForward, Note, CreatedBy,
                              FxDiffAmount)
            OUTPUT inserted.Id
            VALUES (@tenantId, @companyId, @from, @to, @Cogs, @VatOffset, @Cit, @ProfitBeforeTax, @NetProfit, @carryForward, @note, NULLIF(@userId, 0), @FxDifference)
            """, new { tenantId, companyId, from, to, plan.Cogs, plan.VatOffset, plan.Cit, plan.ProfitBeforeTax, plan.NetProfit, carryForward, note, userId,
            plan.FxDifference });

    public Task SetClosingEntryCountAsync(long closingId, int count) =>
        ExecAsync("UPDATE gl.Closing SET EntryCount = @count WHERE Id = @closingId", new { closingId, count });

    public Task<int> CancelClosingAsync(long tenantId, long companyId, long id, string reason, long userId) =>
        ExecAsync("""
            UPDATE gl.Closing SET Status = N'CANCELLED', CancelledAt = sysutcdatetime(), CancelledBy = NULLIF(@userId, 0), CancelReason = @reason
            WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id = @id AND Status = N'POSTED'
            """, new { tenantId, companyId, id, reason, userId });

    public async Task<IReadOnlyList<GlReversible>> ClosingEntriesAsync(long tenantId, long companyId, long closingId) =>
        (await QueryAsync<GlReversible>($"""
            SELECT e.Id AS EntryId, e.SourceType, e.SourceId, e.SourceKey, e.EntryDate, e.SourceNo, e.Description, e.EntryDate AS CancelDate
            FROM gl.JournalEntry e
            WHERE e.TenantId = @tenantId AND e.CompanyId = @companyId AND e.SourceType = N'{GlSource.Closing}' AND e.SourceId = @closingId
              AND e.Kind = N'{GlKind.Closing}' AND NOT EXISTS (SELECT 1 FROM gl.JournalEntry r WHERE r.ReversesId = e.Id)
            ORDER BY e.EntryDate DESC, e.Id DESC
            """, new { tenantId, companyId, closingId })).ToList();
}
