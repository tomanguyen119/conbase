using Conbase.Application.Abstractions;
using Conbase.Application.Finance;
using Conbase.Application.Workflow;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Estimates;

public static class BoqMappingStatus
{
    public const string Draft = "DRAFT";
    public const string PendingApproval = "PENDING_APPROVAL";
    public const string Approved = "APPROVED";
    public const string Superseded = "SUPERSEDED";
    public const string Cancelled = "CANCELLED";
}

public static class BoqMappingMethods
{
    public const string Value = "VALUE";
    public const string Ratio = "RATIO";
    public const string Quantity = "QUANTITY";
    public static readonly string[] All = [Value, Ratio, Quantity];
}

// ---- rows read from the database -----------------------------------------------------------------------------------------------

/// <summary>A line of a commercial BOQ (contract BOQ of the investor: BoqType CONTRACT, or the BOQ of a revenue contract).</summary>
public sealed record CommercialItemRow(long Id, long BoqId, string BoqNo, int BoqVersion, string BoqStatus, long? ContractId, string? ContractNo, string ItemNo,
    string Description, string? UomCode, decimal Quantity, decimal UnitPrice, decimal Amount);
/// <summary>A line of a construction BOQ (BoqType CONSTRUCTION) with the WBS item it belongs to.</summary>
public sealed record ConstructionItemRow(long Id, long BoqId, string BoqNo, int BoqVersion, string BoqStatus, string ItemNo, string Description, string? UomCode,
    decimal Quantity, decimal Amount, long? WbsItemId, string? WbsCode, string? WbsName, long? CostCodeId, string? CostCode);
public sealed record BoqMappingHead(long Id, long ProjectId, int VersionNo, string Status, DateOnly? EffectiveDate, string? Reason, long? WorkflowInstanceId,
    DateTime? ApprovedAt, DateTime CreatedAt, long? CreatedBy, string? CreatedByName, int Lines, string RowVersion);
public sealed record BoqMappingLineRow(long Id, long CommercialBoqItemId, long? ConstructionBoqItemId, long? WbsItemId, string Method, decimal? Rate,
    decimal? Value, decimal? Quantity, string? Note, int SortOrder);
/// <summary>An approved variation of a revenue contract of the project (signed: an omission is negative) and when it was decided.</summary>
public sealed record RevenueVariationRow(long Id, string VariationNo, string Title, string ContractNo, decimal Amount, DateTime DecidedAt);
public sealed record RevenueVariationLineRow(long VariationId, long? BoqItemId, decimal Amount);
public sealed record WbsNodeRow(long Id, long? ParentId, string WbsCode, string WbsName, int Level, string Status);
public sealed record MappingProjectRef(long CompanyId, string CurrencyCode, int Decimals);
public sealed record LedgerRevenue(decimal Contract, decimal Variation, decimal Other);
public sealed record ChangeOrderRow(string Kind, long Id, string DocumentNo, string Title, string Status, decimal? Amount, DateTime Date, string? Reference);

// ---- API shapes ----------------------------------------------------------------------------------------------------------------

/// <summary>
/// A mapping line with what it allocates: RATIO = commercial amount × rate %, VALUE = the value, QUANTITY = quantity × commercial unit price
/// (rounded to the project currency). <c>ResolvedWbsItemId</c>: the WBS item of the line, directly or through the construction BOQ line.
/// </summary>
public sealed record BoqMappingLineView(long Id, long CommercialBoqItemId, string CommercialItemNo, string CommercialDescription, long? ConstructionBoqItemId,
    string? ConstructionItemNo, string? ConstructionDescription, long? WbsItemId, long? ResolvedWbsItemId, string? WbsCode, string? WbsName, string Method,
    decimal? Rate, decimal? Value, decimal? Quantity, decimal Allocated, string? Note, int SortOrder);
public sealed record BoqMappingDetail(BoqMappingHead Head, IReadOnlyList<BoqMappingLineView> Lines, decimal Allocated);
/// <summary>A commercial line: its contract amount, approved variations on it, and how much the mapping in force (or the draft) allocates.</summary>
public sealed record CommercialItemView(long Id, long BoqId, string BoqNo, int BoqVersion, string BoqStatus, long? ContractId, string? ContractNo, string ItemNo,
    string Description, string? UomCode, decimal Quantity, decimal UnitPrice, decimal Amount, decimal VariationAmount, decimal Allocated, decimal Unallocated);
public sealed record MappingAlert(string Code, string Severity, string Message, IReadOnlyList<string> WbsCodes);
public sealed record BoqMappingOverview(long ProjectId, string CurrencyCode, int Decimals, BoqMappingHead? Current, BoqMappingHead? Open,
    IReadOnlyList<BoqMappingHead> Versions, IReadOnlyList<CommercialItemView> CommercialItems, IReadOnlyList<ConstructionItemRow> ConstructionItems,
    IReadOnlyList<MappingAlert> Alerts);

public sealed record BoqMappingLineInput(long CommercialBoqItemId, long? ConstructionBoqItemId, long? WbsItemId, string Method, decimal? Rate, decimal? Value,
    decimal? Quantity, string? Note);
public sealed record BoqMappingInput(DateOnly? EffectiveDate, string? Reason, IReadOnlyList<BoqMappingLineInput> Lines, string RowVersion);
public sealed record BoqMappingCreateInput(bool CopyCurrent = true);

/// <summary>Profit of a WBS item (công việc / hạng mục thi công): revenue allocated by the mapping in force vs construction cost.</summary>
public sealed record ProfitWbsRow(long? WbsItemId, long? ParentId, int Level, string? WbsCode, string? WbsName, decimal ContractRevenue, decimal VariationRevenue,
    decimal Revenue, decimal Budget, decimal Committed, decimal Actual, decimal EstimateToComplete, decimal EstimateAtCompletion, decimal ForecastProfit,
    decimal? Margin, bool NoRevenue);
/// <summary>Profit of a commercial line: its revenue and the construction cost (EAC) of the WBS items it is mapped to, shared by revenue.</summary>
public sealed record ProfitCommercialRow(long ItemId, long? ContractId, string? ContractNo, string BoqNo, string ItemNo, string Description, decimal ContractRevenue,
    decimal VariationRevenue, decimal Revenue, decimal Mapped, decimal EstimateAtCompletion, decimal ForecastProfit, decimal? Margin);
public sealed record ProfitContractRow(long? ContractId, string? ContractNo, decimal Revenue, decimal EstimateAtCompletion, decimal ForecastProfit, decimal? Margin);
public sealed record Profitability(long ProjectId, string CurrencyCode, int? MappingVersion, decimal ContractRevenue, decimal ApprovedVariation,
    decimal LedgerRevenue, decimal BoqRevenue, decimal AllocatedRevenue, decimal UnmappedRevenue, decimal Budget, decimal Committed, decimal Actual,
    decimal EstimateToComplete, decimal EstimateAtCompletion, decimal UnallocatedCost, decimal ForecastProfit, decimal? Margin,
    IReadOnlyList<ProfitWbsRow> Wbs, IReadOnlyList<ProfitCommercialRow> Commercial, IReadOnlyList<ProfitContractRow> Contracts, IReadOnlyList<string> Warnings);

public interface IBoqMappingRepository
{
    Task<MappingProjectRef?> ProjectAsync(long tenantId, long projectId);
    /// <summary>Lines (no SECTION) of the commercial BOQs of the project that are approved / locked, plus the lines listed in <paramref name="alsoIds"/>.</summary>
    Task<IReadOnlyList<CommercialItemRow>> CommercialItemsAsync(long tenantId, long projectId, IReadOnlyCollection<long> alsoIds);
    Task<IReadOnlyList<ConstructionItemRow>> ConstructionItemsAsync(long tenantId, long projectId, IReadOnlyCollection<long> alsoIds);
    Task<IReadOnlyList<BoqMappingHead>> HeadsAsync(long tenantId, long projectId);
    Task<BoqMappingHead?> HeadAsync(long tenantId, long id);
    Task<IReadOnlyList<BoqMappingLineRow>> LinesAsync(long mappingId);
    Task<long> InsertAsync(long tenantId, long companyId, long projectId, string? reason, long userId);
    Task<bool> ReplaceLinesAsync(long tenantId, long id, DateOnly? effectiveDate, string? reason, IReadOnlyList<BoqMappingLineInput> lines, byte[] rowVersion, long userId);
    Task SetStatusAsync(long id, string status, long userId);
    Task SetWorkflowAsync(long id, long instanceId, long userId);
    /// <summary>The version in force becomes SUPERSEDED and this one APPROVED (with the approval time), in the caller's transaction.</summary>
    Task ApproveAsync(long projectId, long id, long userId);
    /// <summary>For each line id, the matching line of the newest version of its BOQ (following SourceItemId), or the line itself.</summary>
    Task<IReadOnlyDictionary<long, long>> LatestItemIdsAsync(IReadOnlyCollection<long> itemIds);
    Task<IReadOnlyList<RevenueVariationRow>> RevenueVariationsAsync(long tenantId, long projectId);
    Task<IReadOnlyList<RevenueVariationLineRow>> RevenueVariationLinesAsync(long tenantId, long projectId);
    Task<IReadOnlyList<WbsNodeRow>> WbsAsync(long tenantId, long projectId);
    Task<LedgerRevenue> LedgerRevenueAsync(long tenantId, long projectId);
    Task<DateTime?> LatestConstructionEstimateAsync(long tenantId, long projectId);
    Task<DateTime?> CurrentBudgetApprovedAtAsync(long tenantId, long projectId);
    Task<IReadOnlyList<ChangeOrderRow>> ChangeOrdersAsync(long tenantId, long projectId, bool variations, bool budgets);
}

/// <summary>Pure calculations of the mapping (allocations, profit) – no I/O, unit tested.</summary>
public static class BoqMappingCalc
{
    public static decimal Round(decimal v, int decimals) => Math.Round(v, decimals, MidpointRounding.AwayFromZero);

    public static decimal Allocate(string method, decimal? rate, decimal? value, decimal? quantity, decimal itemAmount, decimal unitPrice, int decimals) => method switch
    {
        BoqMappingMethods.Ratio => Round(itemAmount * (rate ?? 0) / 100m, decimals),
        BoqMappingMethods.Quantity => Round((quantity ?? 0) * unitPrice, decimals),
        _ => Round(value ?? 0, decimals),
    };

    /// <summary>Errors of a set of mapping lines (empty = valid): method fields, one target, no duplicate (commercial, target), at most the commercial amount.</summary>
    public static IReadOnlyList<string> Validate(IReadOnlyList<BoqMappingLineInput> lines, IReadOnlyDictionary<long, CommercialItemRow> commercial,
        IReadOnlyDictionary<long, ConstructionItemRow> construction, IReadOnlySet<long> activeWbs, int decimals)
    {
        var errors = new List<string>();
        var keys = new HashSet<(long, long?, long?)>();
        var allocated = new Dictionary<long, (decimal Amount, int Lines)>();
        for (var i = 0; i < lines.Count; i++)
        {
            var l = lines[i];
            var n = i + 1;
            if (!commercial.TryGetValue(l.CommercialBoqItemId, out var c)) { errors.Add($"Dòng {n}: dòng BOQ thương mại không thuộc BOQ thương mại đã duyệt của dự án."); continue; }
            if ((l.ConstructionBoqItemId is null) == (l.WbsItemId is null)) { errors.Add($"Dòng {n}: chọn đúng một đích – dòng BOQ thi công hoặc hạng mục WBS."); continue; }
            if (l.ConstructionBoqItemId is { } cid && !construction.ContainsKey(cid)) errors.Add($"Dòng {n}: dòng BOQ thi công không thuộc BOQ thi công đã duyệt của dự án.");
            if (l.WbsItemId is { } wid && !activeWbs.Contains(wid)) errors.Add($"Dòng {n}: hạng mục WBS không thuộc dự án hoặc đã ngừng sử dụng.");
            if (!keys.Add((l.CommercialBoqItemId, l.ConstructionBoqItemId, l.WbsItemId))) errors.Add($"Dòng {n}: liên kết này đã có ở dòng khác.");
            switch (l.Method)
            {
                case BoqMappingMethods.Ratio when l.Rate is not (> 0 and <= 100):
                    errors.Add($"Dòng {n}: tỷ lệ phải lớn hơn 0 và không quá 100%."); continue;
                case BoqMappingMethods.Value when l.Value is not > 0:
                    errors.Add($"Dòng {n}: giá trị phải lớn hơn 0."); continue;
                case BoqMappingMethods.Quantity when l.Quantity is not > 0:
                    errors.Add($"Dòng {n}: khối lượng phải lớn hơn 0."); continue;
                case BoqMappingMethods.Ratio or BoqMappingMethods.Value or BoqMappingMethods.Quantity: break;
                default: errors.Add($"Dòng {n}: cách liên kết không hợp lệ."); continue;
            }
            if (l.Rate is { } r && decimal.Round(r, 4) != r) errors.Add($"Dòng {n}: tỷ lệ tối đa 4 chữ số thập phân.");
            if (l.Value is { } v && decimal.Round(v, 4) != v) errors.Add($"Dòng {n}: giá trị tối đa 4 chữ số thập phân.");
            if (l.Quantity is { } q && decimal.Round(q, 6) != q) errors.Add($"Dòng {n}: khối lượng tối đa 6 chữ số thập phân.");
            var a = Allocate(l.Method, l.Rate, l.Value, l.Quantity, c.Amount, c.UnitPrice, decimals);
            var (sum, count) = allocated.GetValueOrDefault(c.Id);
            allocated[c.Id] = (sum + a, count + 1);
        }
        var vi = System.Globalization.CultureInfo.GetCultureInfo("vi-VN");
        foreach (var (id, (a, count)) in allocated)
        {
            var c = commercial[id];
            // each allocation is rounded to the currency's decimals (half a unit at most), so mapping 100% of an unrounded line amount is not an excess
            var tolerance = count * 0.5m / (decimal)Math.Pow(10, decimals);
            if (a - c.Amount > tolerance)
                errors.Add($"Dòng thương mại {c.ItemNo}: tổng liên kết {a.ToString("N0", vi)} vượt giá trị dòng {Round(c.Amount, decimals).ToString("N0", vi)}.");
        }
        return errors;
    }

    /// <summary>
    /// Revenue of each commercial line given to WBS items: the contract part as allocated, the approved variations on the line shared in the same proportions.
    /// Key null = mapped to a construction line without WBS. Returns also what stays unmapped (contract part, variations without a line or on unmapped lines).
    /// </summary>
    public static (Dictionary<(long ItemId, long? WbsId), (decimal Contract, decimal Variation)> ByItemWbs, decimal Unmapped) Distribute(
        IReadOnlyList<CommercialItemRow> items, IReadOnlyDictionary<long, decimal> variationByItem, decimal variationWithoutItem,
        IReadOnlyList<(long ItemId, long? WbsId, decimal Allocated)> allocations, int decimals)
    {
        var result = new Dictionary<(long, long?), (decimal, decimal)>();
        var unmapped = variationWithoutItem;
        var byItem = allocations.GroupBy(a => a.ItemId).ToDictionary(g => g.Key, g => g.ToList());
        foreach (var it in items)
        {
            var variation = variationByItem.GetValueOrDefault(it.Id);
            if (!byItem.TryGetValue(it.Id, out var al) || al.Sum(a => a.Allocated) <= 0) { unmapped += it.Amount + variation; continue; }
            var total = al.Sum(a => a.Allocated);
            unmapped += it.Amount - total;
            // the variation follows the allocated share of the line (share = allocated / line amount); the last target takes the rounding rest
            var varShare = it.Amount > 0 ? Round(variation * total / it.Amount, decimals) : variation;
            unmapped += variation - varShare;
            var left = varShare;
            for (var i = 0; i < al.Count; i++)
            {
                var a = al[i];
                var v = i == al.Count - 1 ? left : Round(varShare * a.Allocated / total, decimals);
                left -= v;
                var k = (it.Id, a.WbsId);
                var cur = result.GetValueOrDefault(k);
                result[k] = (cur.Item1 + a.Allocated, cur.Item2 + v);
            }
        }
        return (result, unmapped);
    }

    public static decimal? Margin(decimal profit, decimal revenue) => revenue == 0 ? null : Math.Round(profit / revenue * 100m, 2, MidpointRounding.AwayFromZero);

    public static Profitability Profit(long projectId, MappingProjectRef p, int? mappingVersion, IReadOnlyList<CommercialItemRow> items,
        IReadOnlyList<RevenueVariationLineRow> variationLines, IReadOnlyList<RevenueVariationRow> variations,
        IReadOnlyList<(long ItemId, long? WbsId, decimal Allocated)> allocations, IReadOnlyList<WbsNodeRow> wbs, IReadOnlyList<CostControlRow> cost,
        LedgerRevenue ledger)
    {
        var dec = p.Decimals;
        var itemIds = items.Select(i => i.Id).ToHashSet();
        var variationByItem = variationLines.Where(l => l.BoqItemId is { } b && itemIds.Contains(b)).GroupBy(l => l.BoqItemId!.Value)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Amount));
        var linked = variationLines.Where(l => l.BoqItemId is { } b && itemIds.Contains(b)).Sum(l => l.Amount);
        var variationTotal = variations.Sum(v => v.Amount);
        var (byItemWbs, unmapped) = Distribute(items, variationByItem, variationTotal - linked, allocations, dec);

        var revenueByWbs = byItemWbs.GroupBy(kv => kv.Key.WbsId ?? 0L).ToDictionary(g => g.Key, g => (Contract: g.Sum(x => x.Value.Contract), Variation: g.Sum(x => x.Value.Variation)));
        var costByWbs = cost.GroupBy(r => r.WbsItemId ?? 0L).ToDictionary(g => g.Key, g => (
            Budget: g.Sum(r => r.Budget), Committed: g.Sum(r => r.Committed), Actual: g.Sum(r => r.Incurred), Etc: g.Sum(r => r.EstimateToComplete),
            Eac: g.Sum(r => r.EstimateAtCompletion)));
        var nodes = wbs.ToDictionary(w => w.Id);
        var rows = new List<ProfitWbsRow>();
        // key 0 = no WBS (ids are positive)
        foreach (var id in revenueByWbs.Keys.Concat(costByWbs.Keys).Where(k => k != 0).Distinct())
        {
            var rv = revenueByWbs.GetValueOrDefault(id);
            var c = costByWbs.GetValueOrDefault(id);
            nodes.TryGetValue(id, out var node);
            var revenue = rv.Contract + rv.Variation;
            var profit = revenue - c.Eac;
            rows.Add(new ProfitWbsRow(id, node?.ParentId, node?.Level ?? 1, node?.WbsCode, node?.WbsName, rv.Contract, rv.Variation, revenue, c.Budget, c.Committed,
                c.Actual, c.Etc, c.Eac, profit, Margin(profit, revenue), revenue == 0 && (c.Eac > 0 || c.Budget > 0)));
        }
        rows.Sort((a, b) => string.CompareOrdinal(a.WbsCode, b.WbsCode));
        // revenue mapped to construction lines without WBS, cost without WBS: own rows (never hidden)
        if (revenueByWbs.TryGetValue(0, out var noWbsRevenue) | costByWbs.ContainsKey(0))
        {
            var c = costByWbs.GetValueOrDefault(0);
            var revenue = noWbsRevenue.Contract + noWbsRevenue.Variation;
            rows.Add(new ProfitWbsRow(null, null, 1, null, null, noWbsRevenue.Contract, noWbsRevenue.Variation, revenue, c.Budget, c.Committed, c.Actual, c.Etc, c.Eac,
                revenue - c.Eac, Margin(revenue - c.Eac, revenue), false));
        }

        // cost of a commercial line = Σ over its WBS targets of (WBS EAC × its revenue in that WBS ÷ all revenue in that WBS)
        var wbsRevenue = revenueByWbs.ToDictionary(kv => kv.Key, kv => kv.Value.Contract + kv.Value.Variation);
        var commercial = new List<ProfitCommercialRow>();
        foreach (var it in items)
        {
            var variation = variationByItem.GetValueOrDefault(it.Id);
            var mine = byItemWbs.Where(kv => kv.Key.ItemId == it.Id).ToList();
            var mapped = mine.Sum(kv => kv.Value.Contract + kv.Value.Variation);
            decimal eac = 0;
            foreach (var kv in mine)
            {
                if (kv.Key.WbsId is not { } w) continue;
                var total = wbsRevenue.GetValueOrDefault(w);
                var c = costByWbs.GetValueOrDefault(w);
                if (total > 0) eac += Round(c.Eac * (kv.Value.Contract + kv.Value.Variation) / total, dec);
            }
            var revenue = it.Amount + variation;
            commercial.Add(new ProfitCommercialRow(it.Id, it.ContractId, it.ContractNo, it.BoqNo, it.ItemNo, it.Description, it.Amount, variation, revenue, mapped, eac,
                revenue - eac, Margin(revenue - eac, revenue)));
        }
        var contracts = commercial.GroupBy(c => (c.ContractId, c.ContractNo)).Select(g =>
        {
            var revenue = g.Sum(x => x.Revenue);
            var eac = g.Sum(x => x.EstimateAtCompletion);
            return new ProfitContractRow(g.Key.ContractId, g.Key.ContractNo, revenue, eac, revenue - eac, Margin(revenue - eac, revenue));
        }).OrderBy(c => c.ContractNo).ToList();

        var totalCost = (Budget: cost.Sum(r => r.Budget), Committed: cost.Sum(r => r.Committed), Actual: cost.Sum(r => r.Incurred),
            Etc: cost.Sum(r => r.EstimateToComplete), Eac: cost.Sum(r => r.EstimateAtCompletion));
        var ledgerRevenue = ledger.Contract + ledger.Variation + ledger.Other;
        var boqRevenue = items.Sum(i => i.Amount) + variationTotal;
        var allocatedRevenue = byItemWbs.Values.Sum(v => v.Contract + v.Variation);
        // the project's forecast profit uses the revenue in the project ledger (contracts + approved variations) when there is one, else the BOQ revenue
        var revenueBase = ledgerRevenue != 0 ? ledgerRevenue : boqRevenue;
        var projectProfit = revenueBase - totalCost.Eac;
        var warnings = new List<string>();
        if (mappingVersion is null) warnings.Add("Dự án chưa có liên kết BOQ thương mại – thi công được duyệt: doanh thu chưa phân về công việc thi công.");
        if (unmapped != 0) warnings.Add($"Doanh thu chưa liên kết với công việc thi công: {unmapped:N0}.");
        var noRevenue = rows.Count(r => r.NoRevenue);
        if (noRevenue > 0) warnings.Add($"{noRevenue} công việc thi công có chi phí nhưng chưa có doanh thu.");
        if (ledgerRevenue != 0 && ledgerRevenue != boqRevenue)
            warnings.Add($"Doanh thu theo hợp đồng / phát sinh trên sổ ({ledgerRevenue:N0}) khác tổng BOQ thương mại ({boqRevenue:N0}) – chênh lệch {ledgerRevenue - boqRevenue:N0}.");
        return new Profitability(projectId, p.CurrencyCode, mappingVersion, ledger.Contract, ledger.Variation, ledgerRevenue, boqRevenue, allocatedRevenue, unmapped,
            totalCost.Budget, totalCost.Committed, totalCost.Actual, totalCost.Etc, totalCost.Eac, costByWbs.GetValueOrDefault(0).Eac, projectProfit,
            Margin(projectProfit, revenueBase), rows, commercial, contracts, warnings);
    }
}

/// <summary>
/// Link between the commercial BOQ (what the investor pays for) and the construction BOQ / WBS (how the work is built and costed). Versions are approved
/// through the BOQ_MAPPING workflow; the version in force feeds the profit by WBS / commercial line. Contract values, BOQs, estimates, budgets are never changed.
/// View: est.boq.view; prepare / submit: est.boq.manage; profit: fin.profit.view; always within the project scope.
/// </summary>
public sealed class BoqMappingService(IBoqMappingRepository repo, ICostControlRepository costControl, ICurrentUser me, IAuthorizationService authz,
    IDbSession db, IAuditService audit, WorkflowService workflow)
{
    public const int MaxLines = 2000;

    private async Task<MappingProjectRef> ProjectAsync(long projectId, string permission)
    {
        await authz.EnsurePermissionAsync(permission);
        await authz.EnsureProjectAccessAsync(projectId, permission);
        var p = await repo.ProjectAsync(me.TenantId, projectId) ?? throw new NotFoundException("Dự án", projectId);
        if (p.CompanyId != me.CompanyId) throw new NotFoundException("Dự án", projectId);
        return p;
    }

    private async Task<(BoqMappingHead Head, MappingProjectRef Project)> MappingAsync(long id, string permission)
    {
        var h = await repo.HeadAsync(me.TenantId, id) ?? throw new NotFoundException("Liên kết BOQ", id);
        try { return (h, await ProjectAsync(h.ProjectId, permission)); }
        catch (NotFoundException) { throw new NotFoundException("Liên kết BOQ", id); }
    }

    private async Task<(Dictionary<long, CommercialItemRow> Commercial, Dictionary<long, ConstructionItemRow> Construction)> ItemsAsync(long projectId,
        IReadOnlyCollection<BoqMappingLineRow> lines)
    {
        var commercial = await repo.CommercialItemsAsync(me.TenantId, projectId, lines.Select(l => l.CommercialBoqItemId).Distinct().ToList());
        var construction = await repo.ConstructionItemsAsync(me.TenantId, projectId,
            lines.Where(l => l.ConstructionBoqItemId is not null).Select(l => l.ConstructionBoqItemId!.Value).Distinct().ToList());
        return (commercial.ToDictionary(c => c.Id), construction.ToDictionary(c => c.Id));
    }

    private static List<BoqMappingLineView> Views(IReadOnlyList<BoqMappingLineRow> lines, IReadOnlyDictionary<long, CommercialItemRow> commercial,
        IReadOnlyDictionary<long, ConstructionItemRow> construction, IReadOnlyDictionary<long, WbsNodeRow> wbs, int decimals) =>
        lines.Select(l =>
        {
            commercial.TryGetValue(l.CommercialBoqItemId, out var c);
            ConstructionItemRow? k = l.ConstructionBoqItemId is { } kid && construction.TryGetValue(kid, out var kk) ? kk : null;
            var wbsId = l.WbsItemId ?? k?.WbsItemId;
            WbsNodeRow? w = wbsId is { } wid && wbs.TryGetValue(wid, out var ww) ? ww : null;
            return new BoqMappingLineView(l.Id, l.CommercialBoqItemId, c?.ItemNo ?? "?", c?.Description ?? "", l.ConstructionBoqItemId, k?.ItemNo, k?.Description,
                l.WbsItemId, wbsId, w?.WbsCode, w?.WbsName, l.Method, l.Rate, l.Value, l.Quantity,
                c is null ? 0 : BoqMappingCalc.Allocate(l.Method, l.Rate, l.Value, l.Quantity, c.Amount, c.UnitPrice, decimals), l.Note, l.SortOrder);
        }).ToList();

    public async Task<BoqMappingOverview> OverviewAsync(long projectId)
    {
        var p = await ProjectAsync(projectId, Permissions.Estimate.BoqView);
        var heads = await repo.HeadsAsync(me.TenantId, projectId);
        var current = heads.FirstOrDefault(h => h.Status == BoqMappingStatus.Approved);
        var open = heads.FirstOrDefault(h => h.Status is BoqMappingStatus.Draft or BoqMappingStatus.PendingApproval);
        var currentLines = current is null ? [] : await repo.LinesAsync(current.Id);
        var (commercial, construction) = await ItemsAsync(projectId, currentLines);
        var wbs = (await repo.WbsAsync(me.TenantId, projectId)).ToDictionary(w => w.Id);
        var views = Views(currentLines, commercial, construction, wbs, p.Decimals);
        var variationLines = await repo.RevenueVariationLinesAsync(me.TenantId, projectId);
        var variationByItem = variationLines.Where(l => l.BoqItemId is not null).GroupBy(l => l.BoqItemId!.Value).ToDictionary(g => g.Key, g => g.Sum(x => x.Amount));
        var allocatedByItem = views.GroupBy(v => v.CommercialBoqItemId).ToDictionary(g => g.Key, g => g.Sum(v => v.Allocated));
        var items = commercial.Values.OrderBy(c => c.BoqNo).ThenBy(c => c.BoqVersion).ThenBy(c => c.ItemNo, StringComparer.Ordinal).Select(c =>
        {
            var a = allocatedByItem.GetValueOrDefault(c.Id);
            return new CommercialItemView(c.Id, c.BoqId, c.BoqNo, c.BoqVersion, c.BoqStatus, c.ContractId, c.ContractNo, c.ItemNo, c.Description, c.UomCode, c.Quantity,
                c.UnitPrice, c.Amount, variationByItem.GetValueOrDefault(c.Id), a, c.Amount - a);
        }).ToList();
        var alerts = await AlertsAsync(projectId, current, views, commercial, construction, wbs);
        return new BoqMappingOverview(projectId, p.CurrencyCode, p.Decimals, current, open, heads, items,
            construction.Values.OrderBy(c => c.BoqNo).ThenBy(c => c.ItemNo, StringComparer.Ordinal).ToList(), alerts);
    }

    /// <summary>What needs a new mapping version (or attention): computed when read, never stored, so it is always up to date.</summary>
    private async Task<List<MappingAlert>> AlertsAsync(long projectId, BoqMappingHead? current, IReadOnlyList<BoqMappingLineView> lines,
        IReadOnlyDictionary<long, CommercialItemRow> commercial, IReadOnlyDictionary<long, ConstructionItemRow> construction, IReadOnlyDictionary<long, WbsNodeRow> wbs)
    {
        var alerts = new List<MappingAlert>();
        List<string> CodesOf(IEnumerable<BoqMappingLineView> ls) => ls.Where(l => l.WbsCode is not null).Select(l => l.WbsCode!).Distinct().Order(StringComparer.Ordinal).ToList();
        if (current is null)
        {
            if (commercial.Count > 0) alerts.Add(new MappingAlert("NO_MAPPING", "warning", "Chưa có phiên bản liên kết BOQ thương mại – thi công được duyệt.", []));
            return alerts;
        }
        var oldCommercial = lines.Where(l => commercial.TryGetValue(l.CommercialBoqItemId, out var c) && c.BoqStatus == BoqStatus.Superseded).ToList();
        if (oldCommercial.Count > 0)
            alerts.Add(new MappingAlert("COMMERCIAL_BOQ_REVISED", "warning",
                $"BOQ thương mại đã có phiên bản mới – {oldCommercial.Count} dòng liên kết đang trỏ vào phiên bản cũ. Lập phiên bản liên kết mới (chép tự động sang phiên bản mới).",
                CodesOf(oldCommercial)));
        var oldConstruction = lines.Where(l => l.ConstructionBoqItemId is { } k && construction.TryGetValue(k, out var c) && c.BoqStatus == BoqStatus.Superseded).ToList();
        if (oldConstruction.Count > 0)
            alerts.Add(new MappingAlert("CONSTRUCTION_BOQ_REVISED", "warning",
                $"BOQ thi công đã có phiên bản mới – {oldConstruction.Count} dòng liên kết đang trỏ vào phiên bản cũ.", CodesOf(oldConstruction)));
        var inactive = lines.Where(l => l.ResolvedWbsItemId is { } w && wbs.TryGetValue(w, out var n) && n.Status != "ACTIVE").ToList();
        if (inactive.Count > 0)
            alerts.Add(new MappingAlert("WBS_INACTIVE", "warning", $"{inactive.Count} dòng liên kết trỏ tới hạng mục WBS đã ngừng sử dụng.", CodesOf(inactive)));
        var noWbs = lines.Count(l => l.ResolvedWbsItemId is null);
        if (noWbs > 0)
            alerts.Add(new MappingAlert("CONSTRUCTION_ITEM_NO_WBS", "info", $"{noWbs} dòng liên kết tới dòng BOQ thi công chưa gắn hạng mục WBS – doanh thu của chúng hiện ở dòng *Chưa có WBS*.", []));
        var mappedItems = lines.Select(l => l.CommercialBoqItemId).ToHashSet();
        var unmapped = commercial.Values.Count(c => c.BoqStatus != BoqStatus.Superseded && c.Amount > 0 && !mappedItems.Contains(c.Id));
        if (unmapped > 0) alerts.Add(new MappingAlert("UNMAPPED_COMMERCIAL", "info", $"{unmapped} dòng BOQ thương mại chưa liên kết với công việc thi công.", []));
        if (current.ApprovedAt is { } approvedAt)
        {
            var variationLines = await repo.RevenueVariationLinesAsync(me.TenantId, projectId);
            foreach (var v in (await repo.RevenueVariationsAsync(me.TenantId, projectId)).Where(v => v.DecidedAt > approvedAt))
            {
                var touched = variationLines.Where(l => l.VariationId == v.Id && l.BoqItemId is not null).Select(l => l.BoqItemId!.Value).ToHashSet();
                alerts.Add(new MappingAlert("VARIATION_APPROVED", "warning",
                    $"Phát sinh {v.VariationNo} ({v.ContractNo}) được duyệt sau phiên bản liên kết hiện hành – kiểm tra liên kết. Giá trị hợp đồng không bị thay đổi bởi liên kết.",
                    CodesOf(lines.Where(l => touched.Contains(l.CommercialBoqItemId)))));
            }
        }
        if (await repo.LatestConstructionEstimateAsync(me.TenantId, projectId) is { } est
            && (await repo.CurrentBudgetApprovedAtAsync(me.TenantId, projectId) is not { } budgetAt || est > budgetAt))
            alerts.Add(new MappingAlert("CONSTRUCTION_ESTIMATE_CHANGED", "info",
                "Dự toán thi công mới được duyệt sau ngân sách hiện hành – lập bản điều chỉnh ngân sách (Lấy từ dự toán) để cập nhật ngân sách / EAC; giá trị hợp đồng không đổi.", []));
        return alerts;
    }

    public async Task<BoqMappingDetail> GetAsync(long id)
    {
        var (h, p) = await MappingAsync(id, Permissions.Estimate.BoqView);
        return await DetailAsync(h, p);
    }

    private async Task<BoqMappingDetail> DetailAsync(BoqMappingHead h, MappingProjectRef p)
    {
        var lines = await repo.LinesAsync(h.Id);
        var (commercial, construction) = await ItemsAsync(h.ProjectId, lines);
        var wbs = (await repo.WbsAsync(me.TenantId, h.ProjectId)).ToDictionary(w => w.Id);
        var views = Views(lines, commercial, construction, wbs, p.Decimals);
        return new BoqMappingDetail(h, views, views.Sum(v => v.Allocated));
    }

    /// <summary>New draft version: empty, or a copy of the version in force with every line moved to the newest version of its BOQ lines.</summary>
    public async Task<BoqMappingDetail> CreateAsync(long projectId, BoqMappingCreateInput input)
    {
        var p = await ProjectAsync(projectId, Permissions.Estimate.BoqManage);
        var heads = await repo.HeadsAsync(me.TenantId, projectId);
        if (heads.Any(h => h.Status is BoqMappingStatus.Draft or BoqMappingStatus.PendingApproval))
            throw new BusinessRuleException("MAPPING_OPEN", "Dự án đang có phiên bản liên kết nháp / chờ duyệt – hoàn tất hoặc hủy trước.");
        var current = heads.FirstOrDefault(h => h.Status == BoqMappingStatus.Approved);
        var copy = new List<BoqMappingLineInput>();
        if (input.CopyCurrent && current is not null)
        {
            var lines = await repo.LinesAsync(current.Id);
            var ids = lines.Select(l => l.CommercialBoqItemId).Concat(lines.Where(l => l.ConstructionBoqItemId is not null).Select(l => l.ConstructionBoqItemId!.Value))
                .Distinct().ToList();
            var latest = await repo.LatestItemIdsAsync(ids);
            copy.AddRange(lines.Select(l => new BoqMappingLineInput(latest.GetValueOrDefault(l.CommercialBoqItemId, l.CommercialBoqItemId),
                l.ConstructionBoqItemId is { } k ? latest.GetValueOrDefault(k, k) : null, l.WbsItemId, l.Method, l.Rate, l.Value, l.Quantity, l.Note)));
            // a line whose target line no longer exists in the newest version is dropped (shown as unmapped) rather than pointing to an old version
        }
        var id = await db.InTransactionAsync(async () =>
        {
            var newId = await repo.InsertAsync(me.TenantId, me.CompanyId, projectId, null, me.UserId);
            if (copy.Count > 0)
            {
                var h = (await repo.HeadAsync(me.TenantId, newId))!;
                await repo.ReplaceLinesAsync(me.TenantId, newId, null, null, copy, Convert.FromBase64String(h.RowVersion), me.UserId);
            }
            await audit.WriteAsync("CREATE", "est.BoqMapping", newId, null, new { projectId, copiedFrom = input.CopyCurrent ? current?.Id : null, lines = copy.Count });
            return newId;
        });
        return await DetailAsync((await repo.HeadAsync(me.TenantId, id))!, p);
    }

    public async Task<BoqMappingDetail> UpdateAsync(long id, BoqMappingInput input)
    {
        var (h, p) = await MappingAsync(id, Permissions.Estimate.BoqManage);
        if (h.Status != BoqMappingStatus.Draft) throw new BusinessRuleException("INVALID_STATUS", "Chỉ sửa phiên bản liên kết ở trạng thái Nháp.");
        var lines = input.Lines ?? [];
        if (lines.Count > MaxLines) throw ValidationException.For("lines", $"Tối đa {MaxLines} dòng liên kết.");
        var reason = input.Reason?.Trim();
        if (reason is { Length: > 1000 }) throw ValidationException.For("reason", "Lý do tối đa 1.000 ký tự.");
        if (lines.Any(l => l.Note is { Length: > 500 })) throw ValidationException.For("note", "Ghi chú tối đa 500 ký tự.");
        var rows = lines.Select(l => new BoqMappingLineRow(0, l.CommercialBoqItemId, l.ConstructionBoqItemId, l.WbsItemId, l.Method, l.Rate, l.Value, l.Quantity,
            l.Note, 0)).ToList();
        var (commercial, construction) = await ItemsAsync(h.ProjectId, []);
        var activeWbs = (await repo.WbsAsync(me.TenantId, h.ProjectId)).Where(w => w.Status == "ACTIVE").Select(w => w.Id).ToHashSet();
        // only lines of approved / locked BOQs that are not superseded can be linked
        var usableCommercial = commercial.Where(kv => kv.Value.BoqStatus != BoqStatus.Superseded).ToDictionary();
        var usableConstruction = construction.Where(kv => kv.Value.BoqStatus != BoqStatus.Superseded).ToDictionary();
        var errors = BoqMappingCalc.Validate(lines, usableCommercial, usableConstruction, activeWbs, p.Decimals);
        if (errors.Count > 0) throw new ValidationException(errors[0], new Dictionary<string, string[]> { ["lines"] = errors.Take(50).ToArray() });
        byte[] rv;
        try { rv = Convert.FromBase64String(input.RowVersion ?? ""); } catch (FormatException) { throw ValidationException.For("rowVersion", "Phiên bản dữ liệu không hợp lệ."); }
        await db.InTransactionAsync(async () =>
        {
            var clean = lines.Select(l => l with { Note = string.IsNullOrWhiteSpace(l.Note) ? null : l.Note.Trim() }).ToList();
            if (!await repo.ReplaceLinesAsync(me.TenantId, id, input.EffectiveDate, string.IsNullOrEmpty(reason) ? null : reason, clean, rv, me.UserId))
                throw new ConflictException("Phiên bản liên kết đã được người khác thay đổi – tải lại trước khi lưu.");
            await audit.WriteAsync("UPDATE", "est.BoqMapping", id, new { h.Lines }, new { lines = clean.Count, input.EffectiveDate, reason });
        });
        return await DetailAsync((await repo.HeadAsync(me.TenantId, id))!, p);
    }

    public async Task<BoqMappingDetail> SubmitAsync(long id)
    {
        var (h, p) = await MappingAsync(id, Permissions.Estimate.BoqManage);
        if (h.Status != BoqMappingStatus.Draft) throw new BusinessRuleException("INVALID_STATUS", "Chỉ trình phiên bản liên kết ở trạng thái Nháp.");
        if (h.Lines == 0) throw new BusinessRuleException("MAPPING_EMPTY", "Phiên bản liên kết chưa có dòng.");
        // re-check against the BOQs as they are now (a BOQ may have been superseded since the draft was saved)
        var detail = await DetailAsync(h, p);
        var (commercial, construction) = await ItemsAsync(h.ProjectId, []);
        var activeWbs = (await repo.WbsAsync(me.TenantId, h.ProjectId)).Where(w => w.Status == "ACTIVE").Select(w => w.Id).ToHashSet();
        var errors = BoqMappingCalc.Validate(detail.Lines.Select(l => new BoqMappingLineInput(l.CommercialBoqItemId, l.ConstructionBoqItemId, l.WbsItemId, l.Method,
                l.Rate, l.Value, l.Quantity, l.Note)).ToList(),
            commercial.Where(kv => kv.Value.BoqStatus != BoqStatus.Superseded).ToDictionary(),
            construction.Where(kv => kv.Value.BoqStatus != BoqStatus.Superseded).ToDictionary(), activeWbs, p.Decimals);
        if (errors.Count > 0) throw new ValidationException(errors[0], new Dictionary<string, string[]> { ["lines"] = errors.Take(50).ToArray() });
        await db.InTransactionAsync(async () =>
        {
            var instanceId = await workflow.SubmitAsync(new SubmitRequest(DocumentTypes.BoqMapping, id, $"LK-{h.VersionNo}",
                $"Liên kết BOQ thương mại – thi công (phiên bản {h.VersionNo})", detail.Allocated, h.ProjectId, null));
            await repo.SetWorkflowAsync(id, instanceId, me.UserId);
            await audit.WriteAsync("SUBMIT", "est.BoqMapping", id, new { h.Status }, new { Status = BoqMappingStatus.PendingApproval, instanceId });
        });
        return await DetailAsync((await repo.HeadAsync(me.TenantId, id))!, p);
    }

    public async Task<BoqMappingDetail> CancelAsync(long id)
    {
        var (h, p) = await MappingAsync(id, Permissions.Estimate.BoqManage);
        if (h.Status != BoqMappingStatus.Draft) throw new BusinessRuleException("INVALID_STATUS", "Chỉ hủy phiên bản liên kết ở trạng thái Nháp.");
        await db.InTransactionAsync(async () =>
        {
            await repo.SetStatusAsync(id, BoqMappingStatus.Cancelled, me.UserId);
            await audit.WriteAsync("CANCEL", "est.BoqMapping", id, new { h.Status }, new { Status = BoqMappingStatus.Cancelled });
        });
        return await DetailAsync((await repo.HeadAsync(me.TenantId, id))!, p);
    }

    /// <summary>Profit by WBS item, commercial line and revenue contract: revenue through the mapping in force, cost from cost control (V065).</summary>
    public async Task<Profitability> ProfitabilityAsync(long projectId)
    {
        var p = await ProjectAsync(projectId, Permissions.Finance.ProfitView);
        var heads = await repo.HeadsAsync(me.TenantId, projectId);
        var current = heads.FirstOrDefault(h => h.Status == BoqMappingStatus.Approved);
        var lines = current is null ? [] : await repo.LinesAsync(current.Id);
        var (commercial, construction) = await ItemsAsync(projectId, lines);
        var wbs = await repo.WbsAsync(me.TenantId, projectId);
        var views = Views(lines, commercial, construction, wbs.ToDictionary(w => w.Id), p.Decimals);
        var data = await costControl.DataAsync(me.TenantId, projectId) ?? throw new NotFoundException("Dự án", projectId);
        var cost = CostControlCalc.Build(projectId, data).Rows;
        // the profit uses the commercial lines in force (not superseded) plus any older line the mapping in force still points to
        var items = commercial.Values.Where(c => c.BoqStatus != BoqStatus.Superseded || views.Any(v => v.CommercialBoqItemId == c.Id)).ToList();
        return BoqMappingCalc.Profit(projectId, p, current?.VersionNo, items, await repo.RevenueVariationLinesAsync(me.TenantId, projectId),
            await repo.RevenueVariationsAsync(me.TenantId, projectId), views.Select(v => (v.CommercialBoqItemId, v.ResolvedWbsItemId, v.Allocated)).ToList(), wbs, cost,
            await repo.LedgerRevenueAsync(me.TenantId, projectId));
    }

    /// <summary>
    /// Change orders of a project in one list: variations of revenue and cost contracts, commercial / construction BOQ versions, estimates, budget versions
    /// and mapping versions (newest first). Variations need ctr.contract.view, budgets fin.budget.view; the rest est.boq.view.
    /// </summary>
    public async Task<IReadOnlyList<ChangeOrderRow>> ChangeOrdersAsync(long projectId)
    {
        await ProjectAsync(projectId, Permissions.Estimate.BoqView);
        var variations = await authz.HasPermissionAsync(Permissions.Contract.View);
        var budgets = await authz.HasPermissionAsync(Permissions.Finance.BudgetView);
        return await repo.ChangeOrdersAsync(me.TenantId, projectId, variations, budgets);
    }
}

public sealed class BoqMappingHandler(IBoqMappingRepository repo, IAuditService audit, ICurrentUser me, IAuthorizationService authz) : IWorkflowDocumentHandler
{
    public string DocumentType => DocumentTypes.BoqMapping;

    public async Task<bool> CanViewDocumentAsync(long documentId)
    {
        var h = await repo.HeadAsync(me.TenantId, documentId);
        if (h is null) return false;
        try { await authz.EnsureProjectAccessAsync(h.ProjectId, Permissions.Estimate.BoqView); return true; }
        catch (AppException) { return false; }
    }

    public async Task OnApprovedAsync(InstanceRow instance)
    {
        var h = await repo.HeadAsync(me.TenantId, instance.DocumentId) ?? throw new NotFoundException("Liên kết BOQ", instance.DocumentId);
        if (h.Status != BoqMappingStatus.PendingApproval) throw new BusinessRuleException("INVALID_STATUS", "Phiên bản liên kết không ở trạng thái chờ duyệt.");
        await repo.ApproveAsync(h.ProjectId, h.Id, me.UserId);
        await audit.WriteAsync("APPROVE", "est.BoqMapping", h.Id, new { h.Status }, new { Status = BoqMappingStatus.Approved, h.VersionNo, WorkflowInstanceId = instance.Id });
    }

    public Task OnRejectedAsync(InstanceRow instance) => SetAsync(instance, BoqMappingStatus.Cancelled);
    public Task OnReturnedAsync(InstanceRow instance) => SetAsync(instance, BoqMappingStatus.Draft);
    public Task OnCancelledAsync(InstanceRow instance) => SetAsync(instance, BoqMappingStatus.Draft);

    private async Task SetAsync(InstanceRow instance, string status)
    {
        var h = await repo.HeadAsync(me.TenantId, instance.DocumentId) ?? throw new NotFoundException("Liên kết BOQ", instance.DocumentId);
        await repo.SetStatusAsync(h.Id, status, me.UserId);
        await audit.WriteAsync("WORKFLOW_" + status, "est.BoqMapping", h.Id, new { h.Status }, new { Status = status, WorkflowInstanceId = instance.Id });
    }
}
