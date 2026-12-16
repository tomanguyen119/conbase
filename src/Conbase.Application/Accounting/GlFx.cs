namespace Conbase.Application.Accounting;

/// <summary>A company exchange rate: VND (base currency) per 1 unit of the currency, valid from its date until the next one.</summary>
public sealed record GlRate(long CurrencyId, DateOnly RateDate, decimal Rate);

/// <summary>Foreign-currency balance of one monetary account for one partner / bank account (V057): original amount and its VND carrying amount.</summary>
public sealed record GlFxUnit(long AccountId, string Code, long? PartnerId, long? BankAccountId, long CurrencyId, decimal FxNet, decimal VndNet);

/// <summary>
/// Exchange-rate lookup and the conversion arithmetic (V057). Pure – unit tested.
/// The rate of a date is the latest one entered on or before it, at most <see cref="MaxAgeDays"/> days old (an older rate is not used silently).
/// </summary>
public sealed class GlFxRates
{
    public const int MaxAgeDays = 31;

    /// <summary>Roles whose balance is a monetary item in foreign currency (tiền, phải thu, phải trả, vay, ký quỹ): their lines keep the original amount
    /// and are revalued at period end. Revenue, cost, VAT and stock are converted once at the transaction rate and never revalued.</summary>
    public static readonly IReadOnlySet<string> MonetaryRoles = new HashSet<string>(StringComparer.Ordinal)
    {
        GlRoles.CashFx, GlRoles.BankFx, GlRoles.Ar, GlRoles.Ap, GlRoles.Unidentified, GlRoles.Loan, GlRoles.Deposit, GlRoles.Grni,
    };

    public static bool IsMonetary(string role) => MonetaryRoles.Contains(role);

    private readonly Dictionary<long, List<GlRate>> byCurrency;
    private readonly IReadOnlyDictionary<long, string> codes;

    public GlFxRates(IEnumerable<GlRate> rates, IReadOnlyDictionary<long, string>? currencyCodes = null)
    {
        byCurrency = rates.GroupBy(r => r.CurrencyId).ToDictionary(g => g.Key, g => g.OrderBy(r => r.RateDate).ToList());
        codes = currencyCodes ?? new Dictionary<long, string>();
    }

    public string Code(long currencyId) => codes.TryGetValue(currencyId, out var c) ? c : $"#{currencyId}";

    public GlRate? Find(long currencyId, DateOnly date)
    {
        if (!byCurrency.TryGetValue(currencyId, out var list)) return null;
        GlRate? found = null;
        foreach (var r in list)
        {
            if (r.RateDate > date) break;
            found = r;
        }
        return found is not null && found.RateDate.AddDays(MaxAgeDays) >= date ? found : null;
    }

    public decimal? Rate(long currencyId, DateOnly date) => Find(currencyId, date)?.Rate;

    public static decimal Vnd(decimal amount, decimal rate) => decimal.Round(amount * rate, 0, MidpointRounding.AwayFromZero);

    /// <summary>
    /// Converts the signed amounts of one balanced entry to whole VND and keeps it balanced: the rounding residual goes to the largest non-monetary line
    /// (revenue, cost, VAT…), or to the largest line when every line is monetary (e.g. a receipt settling a receivable).
    /// </summary>
    public static decimal[] Convert(IReadOnlyList<decimal> amounts, decimal rate, IReadOnlyList<bool> monetary)
    {
        var result = amounts.Select(a => Vnd(a, rate)).ToArray();
        var residual = -result.Sum();
        if (residual == 0 || result.Length == 0) return result;
        var candidates = Enumerable.Range(0, result.Length).Where(i => !monetary[i] && result[i] != 0).ToList();
        if (candidates.Count == 0) candidates = Enumerable.Range(0, result.Length).ToList();
        var target = candidates.OrderByDescending(i => Math.Abs(result[i])).First();
        result[target] += residual;
        return result;
    }

    /// <summary>Revaluation difference of one balance at a rate: what the carrying amount must change by (debit &gt; 0).</summary>
    public static decimal Difference(GlFxUnit u, decimal rate) => Vnd(u.FxNet, rate) - u.VndNet;
}

/// <summary>
/// The company's rate of a currency on a date (latest on or before it, at most <see cref="GlFxRates.MaxAgeDays"/> days old) – for modules outside the
/// ledger that value foreign-currency documents in VND (e.g. stock received on a foreign purchase order).
/// </summary>
public interface IExchangeRates
{
    Task<GlRate?> FindAsync(long tenantId, long companyId, long currencyId, DateOnly date);
}
