using Conbase.Application.Abstractions;
using Conbase.Application.Accounting;
using Conbase.Infrastructure.Data;

namespace Conbase.Infrastructure.Repositories;

/// <summary>Reads gl.ExchangeRate with the same rule as the ledger (<see cref="GlFxRates.Find"/>): latest rate on or before the date, at most MaxAgeDays old.</summary>
public sealed class ExchangeRates(IDbSession db) : RepositoryBase(db), IExchangeRates
{
    public Task<GlRate?> FindAsync(long tenantId, long companyId, long currencyId, DateOnly date) =>
        FirstAsync<GlRate?>("""
            SELECT TOP 1 CurrencyId, RateDate, Rate FROM gl.ExchangeRate
            WHERE TenantId = @tenantId AND CompanyId = @companyId AND CurrencyId = @currencyId AND RateDate <= @date AND RateDate >= DATEADD(DAY, -@maxAge, @date)
            ORDER BY RateDate DESC
            """, new { tenantId, companyId, currencyId, date, maxAge = GlFxRates.MaxAgeDays });
}
