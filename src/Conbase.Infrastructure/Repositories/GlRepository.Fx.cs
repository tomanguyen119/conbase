using Conbase.Application.Accounting;

namespace Conbase.Infrastructure.Repositories;

/// <summary>Exchange rates and foreign-currency balances (V057).</summary>
public sealed partial class GlRepository
{
    public async Task<IReadOnlyList<GlRate>> RatesAsync(long tenantId, long companyId) =>
        (await QueryAsync<GlRate>("""
            SELECT CurrencyId, RateDate, Rate FROM gl.ExchangeRate WHERE TenantId = @tenantId AND CompanyId = @companyId ORDER BY CurrencyId, RateDate
            """, new { tenantId, companyId })).ToList();

    public async Task<IReadOnlyList<GlCurrencyDto>> CurrenciesAsync(long companyId) =>
        (await QueryAsync<GlCurrencyDto>("""
            SELECT cu.Id, cu.CurrencyCode AS Code, cu.CurrencyName AS Name, CAST(CASE WHEN cu.Id = c.BaseCurrencyId THEN 1 ELSE 0 END AS bit) AS IsBase
            FROM core.Currency cu CROSS JOIN core.Company c WHERE c.Id = @companyId ORDER BY CASE WHEN cu.Id = c.BaseCurrencyId THEN 0 ELSE 1 END, cu.CurrencyCode
            """, new { companyId })).ToList();

    public async Task<IReadOnlyList<GlRateDto>> RateListAsync(long tenantId, long companyId, long? currencyId, int take) =>
        (await QueryAsync<GlRateDto>("""
            SELECT TOP (@take) r.Id, r.CurrencyId, cu.CurrencyCode, r.RateDate, r.Rate, r.Note, r.UpdatedAt, u.FullName AS UpdatedByName
            FROM gl.ExchangeRate r JOIN core.Currency cu ON cu.Id = r.CurrencyId LEFT JOIN core.AppUser u ON u.Id = r.UpdatedBy
            WHERE r.TenantId = @tenantId AND r.CompanyId = @companyId AND (@currencyId IS NULL OR r.CurrencyId = @currencyId)
            ORDER BY r.RateDate DESC, cu.CurrencyCode
            """, new { tenantId, companyId, currencyId, take })).ToList();

    public Task<GlRateDto?> RateAsync(long tenantId, long companyId, long id) =>
        FirstAsync<GlRateDto?>("""
            SELECT r.Id, r.CurrencyId, cu.CurrencyCode, r.RateDate, r.Rate, r.Note, r.UpdatedAt, u.FullName AS UpdatedByName
            FROM gl.ExchangeRate r JOIN core.Currency cu ON cu.Id = r.CurrencyId LEFT JOIN core.AppUser u ON u.Id = r.UpdatedBy
            WHERE r.TenantId = @tenantId AND r.CompanyId = @companyId AND r.Id = @id
            """, new { tenantId, companyId, id });

    public Task<long> UpsertRateAsync(long tenantId, long companyId, long currencyId, DateOnly rateDate, decimal rate, string? note, long userId) =>
        ScalarAsync<long>("""
            MERGE gl.ExchangeRate WITH (HOLDLOCK) AS t
            USING (SELECT @companyId AS CompanyId, @currencyId AS CurrencyId, @rateDate AS RateDate) AS s
               ON t.CompanyId = s.CompanyId AND t.CurrencyId = s.CurrencyId AND t.RateDate = s.RateDate
            WHEN MATCHED THEN UPDATE SET Rate = @rate, Note = @note, UpdatedAt = sysutcdatetime(), UpdatedBy = NULLIF(@userId, 0)
            WHEN NOT MATCHED THEN INSERT (TenantId, CompanyId, CurrencyId, RateDate, Rate, Note, UpdatedBy)
                 VALUES (@tenantId, @companyId, @currencyId, @rateDate, @rate, @note, NULLIF(@userId, 0))
            OUTPUT inserted.Id;
            """, new { tenantId, companyId, currencyId, rateDate, rate, note, userId });

    public Task<int> DeleteRateAsync(long tenantId, long companyId, long id) =>
        ExecAsync("DELETE FROM gl.ExchangeRate WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id = @id", new { tenantId, companyId, id });

    /// <summary>Foreign-currency balances of the ledger as of a date, per account, partner, bank account and currency (lines that carry a currency).</summary>
    public async Task<IReadOnlyList<GlFxUnit>> FxUnitsAsync(long tenantId, long companyId, DateOnly asOf) =>
        (await QueryAsync<GlFxUnit>("""
            SELECT l.AccountId, a.Code, l.PartnerId, l.BankAccountId, l.CurrencyId, SUM(l.FxAmount) AS FxNet, SUM(l.Debit - l.Credit) AS VndNet
            FROM gl.JournalLine l JOIN gl.JournalEntry e ON e.Id = l.EntryId JOIN gl.Account a ON a.Id = l.AccountId
            WHERE e.TenantId = @tenantId AND e.CompanyId = @companyId AND e.EntryDate <= @asOf AND l.CurrencyId IS NOT NULL
            GROUP BY l.AccountId, a.Code, l.PartnerId, l.BankAccountId, l.CurrencyId
            HAVING SUM(l.FxAmount) <> 0 OR SUM(l.Debit - l.Credit) <> 0
            """, new { tenantId, companyId, asOf })).ToList();

    public async Task<IReadOnlyDictionary<long, string>> PartnerNamesAsync(long tenantId, IReadOnlyCollection<long> ids)
    {
        var result = new Dictionary<long, string>();
        foreach (var chunk in ids.Chunk(1000))
            foreach (var r in await QueryAsync<(long Id, string Name)>("SELECT Id, PartnerName FROM core.Partner WHERE TenantId = @tenantId AND Id IN @ids",
                         new { tenantId, ids = chunk }))
                result[r.Id] = r.Name;
        return result;
    }

    public async Task<IReadOnlyDictionary<long, string>> BankCodesAsync(long tenantId, long companyId) =>
        (await QueryAsync<(long Id, string Code)>("SELECT Id, AccountCode FROM pay.BankAccount WHERE TenantId = @tenantId AND CompanyId = @companyId",
            new { tenantId, companyId })).ToDictionary(r => r.Id, r => r.Code);
}
