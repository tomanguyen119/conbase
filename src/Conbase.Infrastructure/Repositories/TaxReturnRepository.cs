using Conbase.Application.Abstractions;
using Conbase.Application.Accounting;
using Conbase.Infrastructure.Data;

namespace Conbase.Infrastructure.Repositories;

/// <summary>Tax returns (gl.TaxReturn / gl.TaxReturnLine, V055) and the read-only figures they are computed from.</summary>
public sealed class TaxReturnRepository(IDbSession db) : RepositoryBase(db), ITaxReturnRepository
{
    private static readonly string Select = $"""
        SELECT r.Id, r.FormCode, r.PeriodKind, r.PeriodYear, r.PeriodNo, r.PeriodFrom, r.PeriodTo, r.SupplementNo, r.Status, r.TaxRate, r.PayableAmount,
               r.CarryForwardAmount, r.Note, r.CreatedAt, u.FullName AS CreatedByName, r.UpdatedAt, r.FinalizedAt, f.FullName AS FinalizedByName,
               r.CancelledAt, x.FullName AS CancelledByName, r.CancelReason, {RowVersionB64("r.RowVersion")} AS RowVersion
        FROM gl.TaxReturn r LEFT JOIN core.AppUser u ON u.Id = r.CreatedBy LEFT JOIN core.AppUser f ON f.Id = r.FinalizedBy
        LEFT JOIN core.AppUser x ON x.Id = r.CancelledBy
        """;

    /// <summary>Entries that count for tax: no opening balances, no period-end closing transfers.</summary>
    private const string Countable = "e.Kind <> N'OPENING' AND ISNULL(e.SourceType, N'') <> N'GL_CLOSING'";

    public async Task<IReadOnlyList<TaxReturnDto>> ListAsync(long tenantId, long companyId, int? year) =>
        (await QueryAsync<TaxReturnDto>($"""
            {Select.Replace("SELECT r.Id", "SELECT TOP 500 r.Id")}
            WHERE r.TenantId = @tenantId AND r.CompanyId = @companyId AND (@year IS NULL OR r.PeriodYear = @year)
            ORDER BY r.PeriodFrom DESC, r.FormCode, r.SupplementNo DESC, r.Id DESC
            """, new { tenantId, companyId, year })).ToList();

    public Task<TaxReturnDto?> GetAsync(long tenantId, long companyId, long id) =>
        FirstAsync<TaxReturnDto?>($"{Select} WHERE r.TenantId = @tenantId AND r.CompanyId = @companyId AND r.Id = @id", new { tenantId, companyId, id });

    public async Task<IReadOnlyList<TaxReturnStoredLine>> LinesAsync(long tenantId, long id) =>
        (await QueryAsync<TaxReturnStoredLine>("SELECT Code, Amount, IsManual FROM gl.TaxReturnLine WHERE TenantId = @tenantId AND ReturnId = @id",
            new { tenantId, id })).ToList();

    public async Task<IReadOnlyList<TaxReturnDto>> ActiveForPeriodAsync(long tenantId, long companyId, string form, DateOnly from, DateOnly to) =>
        (await QueryAsync<TaxReturnDto>($"""
            {Select}
            WHERE r.TenantId = @tenantId AND r.CompanyId = @companyId AND r.FormCode = @form AND r.PeriodFrom = @from AND r.PeriodTo = @to AND r.Status <> N'CANCELLED'
            ORDER BY r.SupplementNo
            """, new { tenantId, companyId, form, from, to })).ToList();

    public Task<decimal?> VatCarryInAsync(long tenantId, long companyId, DateOnly from) =>
        ScalarAsync<decimal?>("""
            SELECT TOP 1 CarryForwardAmount FROM gl.TaxReturn
            WHERE TenantId = @tenantId AND CompanyId = @companyId AND FormCode = N'01/GTGT' AND Status = N'FINAL' AND PeriodTo = DATEADD(DAY, -1, @from)
            ORDER BY SupplementNo DESC, Id DESC
            """, new { tenantId, companyId, from });

    public async Task<(decimal Amount, int Quarters)> CitPaidAsync(long tenantId, long companyId, int year, int beforeQuarter) =>
        (await QueryAsync<(decimal, int)>("""
            WITH x AS (
                SELECT PeriodNo, PayableAmount, ROW_NUMBER() OVER (PARTITION BY PeriodNo ORDER BY SupplementNo DESC, Id DESC) AS rn
                FROM gl.TaxReturn
                WHERE TenantId = @tenantId AND CompanyId = @companyId AND FormCode = N'TNDN_Q' AND Status = N'FINAL' AND PeriodYear = @year
                  AND PeriodNo < @beforeQuarter)
            SELECT ISNULL(SUM(PayableAmount), 0), COUNT(*) FROM x WHERE rn = 1
            """, new { tenantId, companyId, year, beforeQuarter })).First();

    public async Task<IReadOnlyList<CitYearResult>> CitYearResultsAsync(long tenantId, long companyId, int year) =>
        (await QueryAsync<CitYearResult>("""
            WITH x AS (
                SELECT Id, PeriodYear, ROW_NUMBER() OVER (PARTITION BY PeriodYear ORDER BY SupplementNo DESC, Id DESC) AS rn
                FROM gl.TaxReturn
                WHERE TenantId = @tenantId AND CompanyId = @companyId AND FormCode = N'03/TNDN' AND Status = N'FINAL' AND PeriodYear < @year)
            SELECT x.PeriodYear AS Year,
                   ISNULL((SELECT l.Amount FROM gl.TaxReturnLine l WHERE l.ReturnId = x.Id AND l.Code = N'C1'), 0) AS C1,
                   ISNULL((SELECT l.Amount FROM gl.TaxReturnLine l WHERE l.ReturnId = x.Id AND l.Code = N'C2'), 0) AS C2,
                   ISNULL((SELECT l.Amount FROM gl.TaxReturnLine l WHERE l.ReturnId = x.Id AND l.Code = N'C3a'), 0) AS C3a
            FROM x WHERE x.rn = 1 ORDER BY x.PeriodYear
            """, new { tenantId, companyId, year })).ToList();

    public async Task<long> InsertAsync(long tenantId, long companyId, string form, string kind, int year, int no, DateOnly from, DateOnly to, int supplementNo,
        decimal? rate, decimal payable, decimal carry, string? note, long userId) =>
        (await ScalarAsync<long?>("""
            INSERT gl.TaxReturn (TenantId, CompanyId, FormCode, PeriodKind, PeriodYear, PeriodNo, PeriodFrom, PeriodTo, SupplementNo, Status, TaxRate,
                                 PayableAmount, CarryForwardAmount, Note, CreatedBy)
            OUTPUT INSERTED.Id
            VALUES (@tenantId, @companyId, @form, @kind, @year, @no, @from, @to, @supplementNo, N'DRAFT', @rate, @payable, @carry, @note, @userId)
            """, new { tenantId, companyId, form, kind, year, no, from, to, supplementNo, rate, payable, carry, note, userId }))!.Value;

    public Task<int> UpdateAsync(long tenantId, long companyId, long id, decimal? rate, decimal payable, decimal carry, string? note, byte[]? rowVersion,
        long userId) =>
        ExecAsync("""
            UPDATE gl.TaxReturn SET TaxRate = @rate, PayableAmount = @payable, CarryForwardAmount = @carry, Note = @note, UpdatedAt = sysutcdatetime(),
                   UpdatedBy = @userId
            WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id = @id AND Status = N'DRAFT' AND (@rowVersion IS NULL OR RowVersion = @rowVersion)
            """, new { tenantId, companyId, id, rate, payable, carry, note, rowVersion, userId });

    public async Task ReplaceLinesAsync(long tenantId, long id, IReadOnlyList<TaxReturnStoredLine> lines)
    {
        await ExecAsync("DELETE FROM gl.TaxReturnLine WHERE TenantId = @tenantId AND ReturnId = @id", new { tenantId, id });
        await ExecAsync("INSERT gl.TaxReturnLine (TenantId, ReturnId, Code, Amount, IsManual) VALUES (@tenantId, @id, @Code, @Amount, @IsManual)",
            lines.Select(l => new { tenantId, id, l.Code, l.Amount, l.IsManual }).ToList());
    }

    public Task<int> FinalizeAsync(long tenantId, long companyId, long id, long userId) =>
        ExecAsync("""
            UPDATE gl.TaxReturn SET Status = N'FINAL', FinalizedAt = sysutcdatetime(), FinalizedBy = @userId
            WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id = @id AND Status = N'DRAFT'
            """, new { tenantId, companyId, id, userId });

    public Task<int> CancelAsync(long tenantId, long companyId, long id, string fromStatus, string reason, long userId) =>
        ExecAsync("""
            UPDATE gl.TaxReturn SET Status = N'CANCELLED', CancelledAt = sysutcdatetime(), CancelledBy = @userId, CancelReason = @reason
            WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id = @id AND Status = @fromStatus
            """, new { tenantId, companyId, id, fromStatus, reason, userId });

    /// <summary>Serialises creating / changing the returns of one company (held until the transaction ends).</summary>
    public Task LockAsync(long companyId) =>
        ExecAsync("SELECT Id FROM core.Company WITH (UPDLOCK, HOLDLOCK) WHERE Id = @companyId", new { companyId });

    /// <summary>Posted sales invoices of the period by VAT rate – the same invoices as the output VAT register (bảng kê hóa đơn bán ra), company-wide.</summary>
    public async Task<IReadOnlyList<TaxOutputRate>> OutputsAsync(long tenantId, long companyId, DateOnly from, DateOnly to) =>
        (await QueryAsync<TaxOutputRate>("""
            SELECT l.VatRateCode, SUM(l.Amount) AS Amount, SUM(l.VatAmount) AS VatAmount, COUNT(DISTINCT i.Id) AS Invoices
            FROM fin.ArInvoice i JOIN fin.ArInvoiceLine l ON l.InvoiceId = i.Id
            WHERE i.TenantId = @tenantId AND i.CompanyId = @companyId AND i.IsDeleted = 0 AND i.Status = N'POSTED' AND i.InvoiceDate BETWEEN @from AND @to
            GROUP BY l.VatRateCode
            ORDER BY l.VatRateCode
            """, new { tenantId, companyId, from, to })).ToList();

    /// <summary>
    /// Entries of the period that move the input VAT accounts, with the value before VAT of their document (supplier invoice, expense, subcontractor
    /// claim; negative for a reversal). Manual entries have no document value.
    /// </summary>
    public async Task<(IReadOnlyList<TaxInputRow> Rows, bool Truncated)> InputsAsync(long tenantId, long companyId, IReadOnlyCollection<long> vatAccountIds,
        DateOnly from, DateOnly to, int max)
    {
        var rows = (await QueryAsync<TaxInputRow>($"""
            SELECT TOP (@take) e.Id AS EntryId, e.EntryNo, e.EntryDate, e.Kind, e.SourceType, e.SourceNo, pt.PartnerName, pt.TaxCode AS PartnerTaxCode,
                   CASE WHEN e.Kind = N'REVERSAL' THEN -1 ELSE 1 END * b.Value AS Value, v.Vat
            FROM (SELECT l.EntryId, SUM(l.Debit - l.Credit) AS Vat
                  FROM gl.JournalLine l JOIN gl.JournalEntry e ON e.Id = l.EntryId
                  WHERE e.TenantId = @tenantId AND e.CompanyId = @companyId AND e.EntryDate BETWEEN @from AND @to AND {Countable} AND l.AccountId IN @ids
                  GROUP BY l.EntryId HAVING SUM(l.Debit - l.Credit) <> 0) v
            JOIN gl.JournalEntry e ON e.Id = v.EntryId
            OUTER APPLY (SELECT TOP 1 jl.PartnerId FROM gl.JournalLine jl WHERE jl.EntryId = e.Id AND jl.PartnerId IS NOT NULL ORDER BY jl.[LineNo]) p
            LEFT JOIN core.Partner pt ON pt.Id = p.PartnerId
            OUTER APPLY (SELECT CASE e.SourceType
                    WHEN N'AP_INVOICE' THEN (SELECT i.SubtotalAmount FROM fin.ApInvoice i WHERE i.Id = e.SourceId AND i.TenantId = @tenantId)
                    WHEN N'EXPENSE' THEN (SELECT x.SubtotalAmount FROM fin.ExpenseRequest x WHERE x.Id = e.SourceId AND x.TenantId = @tenantId)
                    WHEN N'PAYMENT_CLAIM' THEN (SELECT c.GrossAmount - c.Deductions FROM acp.PaymentClaim c WHERE c.Id = e.SourceId AND c.TenantId = @tenantId)
                 END AS Value) b
            ORDER BY e.EntryDate, e.Id
            """, new { tenantId, companyId, from, to, ids = vatAccountIds, take = max + 1 })).ToList();
        return rows.Count > max ? (rows.Take(max).ToList(), true) : (rows, false);
    }

    public async Task<decimal> MovementAsync(long tenantId, long companyId, IReadOnlyCollection<long> accountIds, DateOnly from, DateOnly to) =>
        await ScalarAsync<decimal?>($"""
            SELECT SUM(l.Debit - l.Credit)
            FROM gl.JournalLine l JOIN gl.JournalEntry e ON e.Id = l.EntryId
            WHERE e.TenantId = @tenantId AND e.CompanyId = @companyId AND e.EntryDate BETWEEN @from AND @to AND {Countable} AND l.AccountId IN @ids
            """, new { tenantId, companyId, from, to, ids = accountIds }) ?? 0;

    public async Task<(IReadOnlyList<TaxReliefRow> Rows, bool Truncated)> ReliefAsync(long tenantId, long companyId, DateOnly from, DateOnly to, int max)
    {
        var rows = (await QueryAsync<TaxReliefRow>("""
            SELECT TOP (@take) i.Id AS InvoiceId, i.InvoiceSeries, i.InvoiceNo, i.InvoiceDate, pt.PartnerName, l.Description, l.Amount, l.VatAmount
            FROM fin.ArInvoice i JOIN fin.ArInvoiceLine l ON l.InvoiceId = i.Id
            LEFT JOIN core.Partner pt ON pt.Id = i.PartnerId
            WHERE i.TenantId = @tenantId AND i.CompanyId = @companyId AND i.IsDeleted = 0 AND i.Status = N'POSTED' AND i.InvoiceDate BETWEEN @from AND @to
              AND l.VatRateCode = N'8'
            ORDER BY i.InvoiceDate, i.InvoiceNo, l.LineNumber
            """, new { tenantId, companyId, from, to, take = max + 1 })).ToList();
        var truncated = rows.Count > max;
        return (truncated ? rows.Take(max).ToList() : rows, truncated);
    }
}
