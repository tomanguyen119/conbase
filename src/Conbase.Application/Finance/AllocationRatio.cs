namespace Conbase.Application.Finance;

/// <summary>
/// How a cash voucher's allocation to projects was worked out (V050). MANUAL: amounts typed by hand. PERCENT: percents typed per project.
/// COST / REVENUE: in proportion to each project's cost / revenue INCURRED in a period (from the project ledger). CONTRACT_VALUE: in proportion to
/// each project's contract value. The basis is a record of how the split was proposed – the saved amounts are what is posted.
/// </summary>
public static class AllocationBasis
{
    public const string Manual = "MANUAL";
    public const string Percent = "PERCENT";
    public const string Cost = "COST";
    public const string Revenue = "REVENUE";
    public const string ContractValue = "CONTRACT_VALUE";
    public static readonly string[] All = [Manual, Percent, Cost, Revenue, ContractValue];
    /// <summary>Bases the server can propose a split for.</summary>
    public static readonly string[] Proposable = [Percent, Cost, Revenue, ContractValue];
    /// <summary>Bases measured over a period (from – to required).</summary>
    public static bool HasPeriod(string? basis) => basis is Cost or Revenue;
}

/// <summary>Splits a whole amount in proportion to weights, in whole units (đồng), so the parts always add up to the amount exactly.</summary>
public static class AllocationSplit
{
    public const int RatioScale = 6;

    /// <summary>
    /// Largest-remainder rounding: each part gets the floor of its exact share, then the units left over go one by one to the parts with the largest
    /// fractional remainder (ties: the earlier part). Weights must be &gt; 0; the amount a whole number &gt;= 0. Ratios are the weights' shares rounded
    /// to 6 decimals (never 0 for a positive weight).
    /// </summary>
    public static IReadOnlyList<(decimal Ratio, decimal Amount)> Split(decimal amount, IReadOnlyList<decimal> weights)
    {
        if (amount < 0 || amount != decimal.Truncate(amount)) throw new ArgumentException("Amount must be a whole number >= 0.", nameof(amount));
        if (weights.Count == 0) return [];
        if (weights.Any(w => w <= 0)) throw new ArgumentException("Weights must be > 0.", nameof(weights));
        var total = weights.Sum();
        var exact = weights.Select(w => amount * w / total).ToArray();
        var parts = exact.Select(decimal.Floor).ToArray();
        var left = (int)(amount - parts.Sum());
        foreach (var i in Enumerable.Range(0, exact.Length).OrderByDescending(i => exact[i] - parts[i]).ThenBy(i => i).Take(left))
            parts[i] += 1;
        return weights.Select((w, i) =>
        {
            var ratio = Math.Max(decimal.Round(w / total, RatioScale, MidpointRounding.AwayFromZero), 0.000001m);
            return (Math.Min(ratio, 1m), parts[i]);
        }).ToList();
    }
}

/// <summary>A project to split over; <c>Percent</c> only for basis PERCENT (all percents must add up to 100).</summary>
public sealed record AllocationProposalProject(long ProjectId, decimal? Percent);

/// <summary>
/// Asks for a proposed split of the voucher (nothing is saved). <c>Projects</c>: for PERCENT required; for the other bases optional – empty = every
/// open project in the user's scope with a weight &gt; 0. <c>Amount</c>: the part to split (default the whole voucher). <c>From</c> / <c>To</c>: the
/// period of COST / REVENUE. <c>CostCodeId</c>: put on every proposed line.
/// </summary>
public sealed record AllocationProposalInput(string? Basis, IReadOnlyList<AllocationProposalProject>? Projects, decimal? Amount, DateOnly? From,
    DateOnly? To, long? CostCodeId);

public sealed record AllocationProposalLine(long ProjectId, string ProjectCode, string ProjectName, long? CostCodeId, decimal Weight, decimal Ratio,
    decimal Amount);

public sealed record AllocationProposal(string Basis, DateOnly? From, DateOnly? To, decimal Amount, decimal TotalWeight,
    IReadOnlyList<AllocationProposalLine> Lines);

/// <summary>An open project in scope with its weight for the basis (0 when it has none).</summary>
public sealed record AllocationWeightRow(long ProjectId, string ProjectCode, string ProjectName, decimal Weight);
