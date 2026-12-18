using Conbase.Application.Abstractions;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Estimates;

/// <summary>A contract estimate version of the project an INTERNAL estimate can be taken from.</summary>
public sealed record ContractSourceDto(long BoqId, string BoqNo, int VersionNo, string Status, string? FileNo, string? FileName, string? VariantCode,
    decimal TotalAmount, int Items, DateTime CreatedAt);

public sealed record InternalHead(long BoqId, string BoqNo, int VersionNo, string Status, bool IsLocked, string BoqType, long? ProjectId, long? ContractBoqId,
    decimal? TargetCost, decimal TotalAmount, string CurrencyCode, string? ContractBoqNo, int? ContractVersionNo, string? ContractStatus);

public sealed record MarginItem(long Id, long BoqId, long? ParentItemId, string ItemNo, string ItemType, string Description, string? UomText, decimal Quantity,
    decimal UnitPrice, decimal Amount, int SortOrder, long? ContractItemId);

/// <summary>
/// One line of the margin table. MATCHED: internal line(s) from a contract line; ADDED: internal line not in the contract (method, extra work);
/// MISSING: contract line with no internal line (left out or not yet priced). Margin = contract amount − internal amount.
/// </summary>
public sealed record MarginRow(string Kind, long? ItemId, long? ContractItemId, string ItemNo, string Description, string? UomText, decimal? Quantity,
    decimal? UnitPrice, decimal Amount, decimal? ContractQuantity, decimal? ContractUnitPrice, decimal ContractAmount, decimal Margin, decimal? MarginPct,
    bool QuantityDiffers);

public sealed record MarginSection(string? SectionNo, string? SectionName, IReadOnlyList<MarginRow> Rows, decimal ContractAmount, decimal Amount, decimal Margin,
    decimal? MarginPct);

public sealed record ContractMargin(long BoqId, string BoqNo, int VersionNo, string Status, long ContractBoqId, string? ContractBoqNo, int? ContractVersionNo,
    string? ContractStatus, string CurrencyCode, decimal ContractAmount, decimal Amount, decimal Margin, decimal? MarginPct, decimal? TargetCost,
    decimal? TargetGap, decimal? MarginAtTarget, decimal? MarginPctAtTarget, int Matched, int Added, int Missing, IReadOnlyList<MarginSection> Sections,
    IReadOnlyList<string> Notes);

public sealed record TargetCostInput(decimal? TargetCost);
public sealed record TargetCostResult(long BoqId, decimal? TargetCost);

public interface IInternalEstimateRepository
{
    Task<InternalHead?> HeadAsync(long tenantId, long boqId);
    Task<IReadOnlyList<MarginItem>> ItemsAsync(long boqId);
    Task<IReadOnlyList<ContractSourceDto>> ContractSourcesAsync(long tenantId, long companyId, long projectId, long currencyId);
    /// <summary>After copying a contract version: each line keeps the contract line it came from, the BOQ keeps the contract version.</summary>
    Task SetContractOriginAsync(long boqId, long contractBoqId);
    Task SetTargetCostAsync(long boqId, decimal? targetCost, long userId);
}

/// <summary>
/// Internal construction estimate taken from the contract estimate (docs/19 §5.8, V079): planned margin line by line against the contract version it was
/// copied from, and the target cost set by the estimator. The contract estimate is never changed. Both sides are BOQ amounts (direct, before the cost
/// summary of either estimate). The budget is then made from an estimate of the internal BOQ with the existing V064 function.
/// </summary>
public sealed class InternalEstimateService(IInternalEstimateRepository repo, EstimateService estimates, ICurrentUser me, IDbSession db, IAuditService audit)
{
    public async Task<ContractMargin> MarginAsync(long boqId)
    {
        var b = await estimates.ViewableAsync(boqId);
        var head = (await repo.HeadAsync(me.TenantId, b.Id))!;
        if (head.ContractBoqId is not { } contractId)
            throw new BusinessRuleException("NOT_FROM_CONTRACT", "Dự toán này không lập từ dự toán hợp đồng – không có biên lợi nhuận theo hợp đồng.");
        return Build(head, await repo.ItemsAsync(head.BoqId), await repo.ItemsAsync(contractId));
    }

    public async Task<TargetCostResult> SetTargetCostAsync(long boqId, TargetCostInput input)
    {
        var b = await estimates.EditableHeadAsync(boqId);
        if (b.BoqType != "CONSTRUCTION") throw new BusinessRuleException("NOT_INTERNAL", "Giá thành mục tiêu chỉ đặt cho dự toán thi công nội bộ.");
        if (input.TargetCost is { } t && (t < 0 || t > 1_000_000_000_000_000m)) throw ValidationException.For("targetCost", "Giá thành mục tiêu không hợp lệ.");
        var value = input.TargetCost is { } v ? Math.Round(v, 0, MidpointRounding.AwayFromZero) : (decimal?)null;
        var head = (await repo.HeadAsync(me.TenantId, b.Id))!;
        await db.InTransactionAsync(async () =>
        {
            await repo.SetTargetCostAsync(b.Id, value, me.UserId);
            await audit.WriteAsync("SET_TARGET_COST", "est.Boq", b.Id, new { head.TargetCost }, new { TargetCost = value });
        });
        return new TargetCostResult(b.Id, value);
    }

    private static decimal? Pct(decimal margin, decimal basis) => basis == 0 ? null : Math.Round(margin / basis * 100m, 2, MidpointRounding.AwayFromZero);

    /// <summary>Pure: builds the margin table from the two BOQs' lines (unit tested).</summary>
    public static ContractMargin Build(InternalHead head, IReadOnlyList<MarginItem> own, IReadOnlyList<MarginItem> contract)
    {
        var contractById = contract.ToDictionary(c => c.Id);
        var ownById = own.ToDictionary(c => c.Id);
        (string? No, string? Name, int Order) Section(MarginItem item, Dictionary<long, MarginItem> byId)
        {
            MarginItem? top = null;
            var cur = item;
            var guard = 0;
            while (cur.ParentItemId is { } pid && byId.TryGetValue(pid, out var parent) && guard++ < 64)
            {
                if (parent.ItemType == "SECTION") top = parent;
                cur = parent;
            }
            return top is null ? (null, null, -1) : (top.ItemNo, top.Description, top.SortOrder);
        }
        static IEnumerable<MarginItem> Ordered(IReadOnlyList<MarginItem> items)
        {
            var ids = items.Select(i => i.Id).ToHashSet();
            var children = items.ToLookup(i => i.ParentItemId is { } p && ids.Contains(p) ? p : (long?)null);
            IEnumerable<MarginItem> Walk(long? parent)
            {
                foreach (var i in children[parent].OrderBy(i => i.SortOrder).ThenBy(i => i.Id))
                {
                    yield return i;
                    foreach (var c in Walk(i.Id)) yield return c;
                }
            }
            return Walk(null);
        }

        var rows = new List<(string? No, string? Name, MarginRow Row)>();
        var used = new HashSet<long>();
        var ownLines = Ordered(own).Where(i => i.ItemType != "SECTION").ToList();
        foreach (var group in ownLines.GroupBy(i => i.ContractItemId is { } c && contractById.ContainsKey(c) ? c : -i.Id))
        {
            var first = group.First();
            var sec = Section(first, ownById);
            var qty = group.Sum(i => i.Quantity);
            var amount = group.Sum(i => i.Amount);
            if (group.Key > 0)
            {
                var c = contractById[group.Key];
                used.Add(c.Id);
                var margin = c.Amount - amount;
                rows.Add((sec.No, sec.Name, new MarginRow("MATCHED", first.Id, c.Id, first.ItemNo, first.Description, first.UomText, qty,
                    group.Count() == 1 ? first.UnitPrice : null, amount, c.Quantity, c.UnitPrice, c.Amount, margin, Pct(margin, c.Amount), qty != c.Quantity)));
            }
            else
                rows.Add((sec.No, sec.Name, new MarginRow("ADDED", first.Id, null, first.ItemNo, first.Description, first.UomText, first.Quantity, first.UnitPrice,
                    amount, null, null, 0, -amount, null, false)));
        }
        foreach (var c in Ordered(contract).Where(i => i.ItemType != "SECTION" && !used.Contains(i.Id)))
        {
            var sec = Section(c, contractById);
            rows.Add((sec.No, sec.Name, new MarginRow("MISSING", null, c.Id, c.ItemNo, c.Description, c.UomText, null, null, 0, c.Quantity, c.UnitPrice, c.Amount,
                c.Amount, 100m, false)));
        }
        var sections = rows.GroupBy(r => (r.No, r.Name)).Select(g =>
        {
            var list = g.Select(x => x.Row).ToList();
            var ca = list.Sum(x => x.ContractAmount);
            var a = list.Sum(x => x.Amount);
            return new MarginSection(g.Key.No, g.Key.Name, list, ca, a, ca - a, Pct(ca - a, ca));
        }).ToList();
        var contractAmount = contract.Where(i => i.ItemType != "SECTION").Sum(i => i.Amount);
        var amountAll = ownLines.Sum(i => i.Amount);
        var marginAll = contractAmount - amountAll;
        var notes = new List<string>
        {
            "Số liệu là thành tiền BOQ (chi phí trực tiếp) của hai bên, chưa gồm các khoản của bảng tổng hợp kinh phí.",
        };
        var missing = rows.Count(r => r.Row.Kind == "MISSING");
        if (missing > 0) notes.Add($"{missing} công tác của hợp đồng chưa có trong dự toán nội bộ – biên lợi nhuận đang tính như chi phí bằng 0.");
        if (head.ContractStatus == "SUPERSEDED") notes.Add("Phiên bản hợp đồng dùng để so sánh đã có phiên bản mới.");
        decimal? gap = head.TargetCost is { } tc ? amountAll - tc : null;
        decimal? marginAtTarget = head.TargetCost is { } t2 ? contractAmount - t2 : null;
        return new ContractMargin(head.BoqId, head.BoqNo, head.VersionNo, head.Status, head.ContractBoqId!.Value, head.ContractBoqNo, head.ContractVersionNo,
            head.ContractStatus, head.CurrencyCode, contractAmount, amountAll, marginAll, Pct(marginAll, contractAmount), head.TargetCost, gap, marginAtTarget,
            marginAtTarget is { } m ? Pct(m, contractAmount) : null, rows.Count(r => r.Row.Kind == "MATCHED"), rows.Count(r => r.Row.Kind == "ADDED"), missing,
            sections, notes);
    }
}
