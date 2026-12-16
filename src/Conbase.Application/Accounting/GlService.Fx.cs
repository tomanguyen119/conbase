using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Accounting;

public sealed record GlCurrencyDto(long Id, string Code, string Name, bool IsBase);

public sealed record GlRateDto(long Id, long CurrencyId, string CurrencyCode, DateOnly RateDate, decimal Rate, string? Note, DateTime UpdatedAt, string? UpdatedByName);

public sealed record GlRateInput(string? CurrencyCode, DateOnly? RateDate, decimal? Rate, string? Note);

/// <summary>A foreign-currency balance of the ledger and what the revaluation at the date's rate would make of it.</summary>
public sealed record GlFxBalance(string AccountCode, string? PartnerName, string? BankAccountCode, string CurrencyCode, decimal FxBalance, decimal VndBalance,
    decimal? Rate, DateOnly? RateDate, decimal? Revalued, decimal? Difference);

public sealed record GlFxView(DateOnly AsOf, string BaseCurrency, int MaxRateAgeDays, IReadOnlyList<GlCurrencyDto> Currencies, IReadOnlyList<GlRateDto> Rates,
    IReadOnlyList<GlFxBalance> Balances, bool CanManage);

/// <summary>Exchange rates and foreign-currency balances (V057).</summary>
public sealed partial class GlService
{
    public const int MaxRateRows = 500;
    public const decimal MaxRate = 9_999_999m;

    private async Task<GlFxRates> FxRatesAsync()
    {
        var codes = (await repo.CurrenciesAsync(me.CompanyId)).ToDictionary(c => c.Id, c => c.Code);
        return new GlFxRates(await repo.RatesAsync(me.TenantId, me.CompanyId), codes);
    }

    public async Task<GlFxView> FxAsync(DateOnly? asOf, string? currencyCode)
    {
        await EnsureAsync(Permissions.Finance.GlView);
        var date = asOf ?? clock.Today;
        if (date.Year is < 2000 or > 2200) throw ValidationException.For("asOf", "Ngày không hợp lệ.");
        var currencies = await repo.CurrenciesAsync(me.CompanyId);
        long? currencyId = null;
        if (!string.IsNullOrWhiteSpace(currencyCode))
            currencyId = currencies.FirstOrDefault(c => c.Code.Equals(currencyCode.Trim(), StringComparison.OrdinalIgnoreCase))?.Id
                         ?? throw ValidationException.For("currency", "Tiền tệ không hợp lệ.");
        var rates = new GlFxRates(await repo.RatesAsync(me.TenantId, me.CompanyId), currencies.ToDictionary(c => c.Id, c => c.Code));
        var units = await repo.FxUnitsAsync(me.TenantId, me.CompanyId, date);
        var partners = await repo.PartnerNamesAsync(me.TenantId, units.Where(u => u.PartnerId is not null).Select(u => u.PartnerId!.Value).Distinct().ToList());
        var banks = await repo.BankCodesAsync(me.TenantId, me.CompanyId);
        var balances = units.Where(u => currencyId is null || u.CurrencyId == currencyId)
            .Select(u =>
            {
                var r = rates.Find(u.CurrencyId, date);
                return new GlFxBalance(u.Code, u.PartnerId is { } p ? partners.GetValueOrDefault(p) : null, u.BankAccountId is { } b ? banks.GetValueOrDefault(b) : null,
                    rates.Code(u.CurrencyId), u.FxNet, u.VndNet, r?.Rate, r?.RateDate, r is null ? null : GlFxRates.Vnd(u.FxNet, r.Rate),
                    r is null ? null : GlFxRates.Difference(u, r.Rate));
            })
            .OrderBy(b => b.CurrencyCode, StringComparer.Ordinal).ThenBy(b => b.AccountCode, StringComparer.Ordinal).ThenBy(b => b.PartnerName).ToList();
        return new GlFxView(date, currencies.FirstOrDefault(c => c.IsBase)?.Code ?? "VND", GlFxRates.MaxAgeDays, currencies,
            await repo.RateListAsync(me.TenantId, me.CompanyId, currencyId, MaxRateRows), balances, await authz.HasPermissionAsync(Permissions.Finance.GlManage));
    }

    public async Task<GlRateDto> SaveRateAsync(GlRateInput input)
    {
        await EnsureAsync(Permissions.Finance.GlManage);
        var currencies = await repo.CurrenciesAsync(me.CompanyId);
        var code = (input.CurrencyCode ?? "").Trim();
        var currency = currencies.FirstOrDefault(c => c.Code.Equals(code, StringComparison.OrdinalIgnoreCase))
                       ?? throw ValidationException.For("currencyCode", "Chọn loại tiền.");
        if (currency.IsBase) throw ValidationException.For("currencyCode", "Không nhập tỷ giá cho đồng tiền hạch toán.");
        var date = input.RateDate ?? throw ValidationException.For("rateDate", "Nhập ngày áp dụng tỷ giá.");
        if (date.Year < 2000 || date > clock.Today) throw ValidationException.For("rateDate", "Ngày tỷ giá không được ở tương lai.");
        var rate = input.Rate ?? throw ValidationException.For("rate", "Nhập tỷ giá.");
        if (rate <= 0 || rate > MaxRate || decimal.Round(rate, 6) != rate)
            throw ValidationException.For("rate", "Tỷ giá là số dương (tối đa 6 chữ số thập phân), số đồng cho 1 đơn vị ngoại tệ.");
        var note = Clean(input.Note, 300);
        var id = await db.InTransactionAsync(async () =>
        {
            var before = (await repo.RateListAsync(me.TenantId, me.CompanyId, currency.Id, MaxRateRows)).FirstOrDefault(r => r.RateDate == date);
            var newId = await repo.UpsertRateAsync(me.TenantId, me.CompanyId, currency.Id, date, rate, note, me.UserId);
            await audit.WriteAsync("RATE_SET", "gl.ExchangeRate", newId, before is null ? null : new { before.Rate, before.Note },
                new { currency = currency.Code, date, rate, note });
            return newId;
        });
        return (await repo.RateAsync(me.TenantId, me.CompanyId, id))!;
    }

    public async Task DeleteRateAsync(long id)
    {
        await EnsureAsync(Permissions.Finance.GlManage);
        var row = await repo.RateAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Tỷ giá", id);
        await db.InTransactionAsync(async () =>
        {
            if (await repo.DeleteRateAsync(me.TenantId, me.CompanyId, id) == 0) throw new ConflictException("Tỷ giá vừa được thay đổi – tải lại rồi thử lại.");
            await audit.WriteAsync("RATE_DELETE", "gl.ExchangeRate", id, new { row.CurrencyCode, row.RateDate, row.Rate }, null);
            return 0;
        });
    }
}
