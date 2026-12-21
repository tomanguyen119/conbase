using System.Globalization;
using System.Security.Cryptography;
using Conbase.Application.Abstractions;
using Conbase.Application.Analytics.Semantic;
using Conbase.Application.Materials;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Estimates;

// ------------------------------------------------------------------ snapshot (written with the estimate, V078)

/// <summary>A BOQ line as it is when the estimate is made (input of the snapshot).</summary>
public sealed record SnapshotItem(long Id, long? ParentItemId, string ItemType, string ItemNo, string Description, long? UomId, string? UomCode, decimal Quantity,
    decimal UnitPrice, decimal Amount, string PriceSource, decimal? MaterialCost, decimal? LaborCost, decimal? EquipmentCost, decimal CoefMaterial,
    decimal CoefLabor, decimal CoefEquipment, long? CostCodeId, string? CostCodeElement, long? MaterialId, int SortOrder);

/// <summary>A component of an analysed BOQ line with its resource (type, material, fuel) as it is when the estimate is made.</summary>
public sealed record SnapshotComponent(long BoqItemId, long ResourceId, string ComponentType, string ResourceType, string ResourceCode, string ResourceName,
    string UomText, long? UomId, long? MaterialId, decimal Consumption, decimal UnitPrice, string PriceMode, string? PriceSetCode, long? FuelResourceId,
    string? FuelCode, string? FuelName, string? FuelUomText, decimal? FuelPerShift, int SortOrder, decimal? WastagePct = null);

/// <summary>A direct cost line of the estimate (est.EstimateLine).</summary>
public sealed record SnapshotLine(long BoqItemId, string CostElement, long? MaterialId, long? CostCodeId, string Description, long? UomId, string? UomText,
    decimal NormQuantity, decimal Quantity, decimal UnitCost, string ItemNo, int SortOrder, long? SectionItemId, string? SectionNo, string? SectionName,
    string PriceSource)
{
    /// <summary>As the persisted column: CAST(Quantity × UnitCost AS decimal(19,4)).</summary>
    public decimal Amount => EstimateSnapshot.R4(Quantity * UnitCost);
}

/// <summary>A resource of the estimate (est.EstimateResource). D4-01: <c>Quantity</c> and <c>Amount</c> include the material wastage
/// (<c>WastagePct</c>); <c>WastageQuantity</c> is the part of the quantity that is wastage (null without wastage).</summary>
public sealed record SnapshotResource(long BoqItemId, string ItemNo, string ItemDescription, long? SectionItemId, string? SectionNo, string? SectionName,
    long ResourceId, string ComponentType, string ResourceType, string ResourceCode, string ResourceName, string UomText, long? UomId, long? MaterialId,
    decimal ItemQuantity, decimal Consumption, decimal Quantity, decimal UnitPrice, decimal Amount, decimal Coefficient, string PriceMode, string? PriceSetCode,
    long? FuelResourceId, string? FuelCode, string? FuelName, string? FuelUomText, decimal? FuelPerShift, int SortOrder, decimal? WastagePct = null,
    decimal? WastageQuantity = null);

public interface IEstimateSnapshotRepository
{
    Task<IReadOnlyList<SnapshotItem>> ItemsAsync(long boqId);
    Task<IReadOnlyList<SnapshotComponent>> ComponentsAsync(long boqId);
    Task InsertAsync(long tenantId, long estimateId, IReadOnlyList<SnapshotLine> lines, IReadOnlyList<SnapshotResource> resources, long userId);
    /// <summary>SHA-256 (hex) of what the estimate holds now: header numbers, direct cost lines, resources, cost summary lines.</summary>
    Task<string> ComputeHashAsync(long estimateId);
    Task SetHashAsync(long estimateId, string hash);

    // reading
    Task<EstimateReportHead?> HeadAsync(long tenantId, long companyId, long estimateId);
    Task<IReadOnlyList<SnapshotLineRow>> LinesAsync(long estimateId);
    Task<IReadOnlyList<SnapshotResourceRow>> ResourcesAsync(long estimateId);
    Task InsertExportAsync(long tenantId, long estimateId, string format, string reportCode, string fileName, string fileSha256, string snapshotHash, int size,
        string status, long userId);
    Task<IReadOnlyList<EstimateExportDto>> ExportsAsync(long estimateId);
    Task<string?> UserNameAsync(long userId);
}

/// <summary>
/// Builds the snapshot of an estimate from its BOQ: direct cost lines (one per cost element of an analysed line, one for a hand-priced line) and
/// resources (components × line quantity). Pure – the same BOQ gives the same snapshot.
/// </summary>
public static class EstimateSnapshot
{
    public static decimal R4(decimal v) => Math.Round(v, 4, MidpointRounding.AwayFromZero);
    public static decimal R6(decimal v) => Math.Round(v, 6, MidpointRounding.AwayFromZero);
    private static readonly string[] LineElements = ["MATERIAL", "LABOR", "EQUIPMENT", "SUBCONTRACT", "OTHER"];

    /// <summary>The line order of the sheet (depth first by SortOrder, Id) and the top-level section of every line.</summary>
    public static IReadOnlyList<(SnapshotItem Item, SnapshotItem? Section)> Ordered(IReadOnlyList<SnapshotItem> items)
    {
        var ids = items.Select(i => i.Id).ToHashSet();
        var kids = items.GroupBy(i => i.ParentItemId is { } p && ids.Contains(p) ? p : (long?)null)
            .ToDictionary(g => g.Key ?? 0L, g => g.OrderBy(i => i.SortOrder).ThenBy(i => i.Id).ToList());
        var result = new List<(SnapshotItem, SnapshotItem?)>(items.Count);
        var stack = new Stack<(SnapshotItem Item, SnapshotItem? Section)>();
        if (kids.TryGetValue(0L, out var roots))
            for (var i = roots.Count - 1; i >= 0; i--) stack.Push((roots[i], roots[i].ItemType == "SECTION" ? roots[i] : null));
        var seen = new HashSet<long>();
        while (stack.Count > 0)
        {
            var (item, section) = stack.Pop();
            if (!seen.Add(item.Id)) continue;
            result.Add((item, section));
            if (kids.TryGetValue(item.Id, out var children))
                for (var i = children.Count - 1; i >= 0; i--) stack.Push((children[i], section));
        }
        return result;
    }

    public static (IReadOnlyList<SnapshotLine> Lines, IReadOnlyList<SnapshotResource> Resources) Build(IReadOnlyList<SnapshotItem> items,
        IReadOnlyList<SnapshotComponent> components)
    {
        var byItem = components.GroupBy(c => c.BoqItemId).ToDictionary(g => g.Key, g => g.OrderBy(c => c.SortOrder).ThenBy(c => c.ResourceCode).ToList());
        var lines = new List<SnapshotLine>();
        var resources = new List<SnapshotResource>();
        var order = 0;
        foreach (var (item, section) in Ordered(items))
        {
            if (item.ItemType == "SECTION") continue;
            order++;
            var common = new SnapshotLine(item.Id, "OTHER", null, item.CostCodeId, item.Description, item.UomId, item.UomCode, item.Quantity, item.Quantity, 0,
                item.ItemNo, order, section?.Id, section?.ItemNo, section?.Description, item.PriceSource);
            var analysed = item.PriceSource == "ANALYSIS" && (item.MaterialCost is not null || item.LaborCost is not null || item.EquipmentCost is not null);
            if (!analysed)
            {
                var element = item.ItemType is "MATERIAL" or "LABOR" or "EQUIPMENT" ? item.ItemType
                    : item.CostCodeElement is { } ce && LineElements.Contains(ce) ? ce : "OTHER";
                lines.Add(common with
                {
                    CostElement = element, MaterialId = item.ItemType == "MATERIAL" ? item.MaterialId : null, UnitCost = item.UnitPrice,
                });
                continue;
            }
            var parts = new List<SnapshotLine>();
            foreach (var (element, cost) in new[] { ("MATERIAL", item.MaterialCost), ("LABOR", item.LaborCost), ("EQUIPMENT", item.EquipmentCost) })
                if (cost is > 0) parts.Add(common with { CostElement = element, UnitCost = cost.Value });
            if (parts.Count == 0) parts.Add(common with { CostElement = "OTHER", UnitCost = 0 });
            lines.AddRange(Reconcile(parts, item.Amount));

            if (byItem.TryGetValue(item.Id, out var comps))
                foreach (var c in comps)
                {
                    var coef = c.ComponentType switch { "MATERIAL" => item.CoefMaterial, "LABOR" => item.CoefLabor, _ => item.CoefEquipment };
                    // D4-01: quantity and amount include the material wastage; without wastage the same numbers as before
                    var wastage = c.WastagePct is { } w && w != 0 ? w : (decimal?)null;
                    var gross = EstimateCalculator.Gross(c.Consumption, wastage);
                    var quantity = R6(item.Quantity * gross);
                    resources.Add(new SnapshotResource(item.Id, item.ItemNo, item.Description, section?.Id, section?.ItemNo, section?.Description, c.ResourceId,
                        c.ComponentType, c.ResourceType, c.ResourceCode, c.ResourceName, c.UomText, c.UomId, c.MaterialId, item.Quantity, c.Consumption,
                        quantity, c.UnitPrice, R4(item.Quantity * gross * c.UnitPrice), coef, c.PriceMode, c.PriceSetCode,
                        c.FuelResourceId, c.FuelCode, c.FuelName, c.FuelUomText, c.FuelPerShift, order, wastage,
                        wastage is null ? null : quantity - R6(item.Quantity * c.Consumption)));
                }
        }
        return (lines, resources);
    }

    /// <summary>
    /// The element lines of one BOQ line must add up to its amount (round4(quantity × unit price)) to the last digit. The rounding difference (at most a
    /// few 0.0001) is absorbed by the largest element, written as quantity 1 × its amount so the persisted Amount column holds the exact value.
    /// </summary>
    public static IReadOnlyList<SnapshotLine> Reconcile(List<SnapshotLine> parts, decimal target)
    {
        var diff = target - parts.Sum(p => p.Amount);
        if (diff == 0) return parts;
        foreach (var i in Enumerable.Range(0, parts.Count).OrderByDescending(i => parts[i].Amount))
        {
            if (diff == 0) break;
            var amount = parts[i].Amount;
            var fixedAmount = Math.Max(0, amount + diff);
            diff -= fixedAmount - amount;
            parts[i] = parts[i] with { Quantity = 1, UnitCost = fixedAmount };
        }
        return parts;
    }
}

// ------------------------------------------------------------------ reading: report, resource summary, exports

public sealed record EstimateReportHead(long Id, string EstimateNo, string EstimateType, int VersionNo, string Status, long BoqId, string BoqNo, string BoqName,
    long? ProjectId, string? ProjectCode, string? ProjectName, string? PackageCode, string CurrencyCode, decimal DirectCost, decimal TotalAmount,
    DateTime CreatedAt, string? CreatedByName, DateTime? ApprovedAt, string? SnapshotHash, string? TemplateName, int? TemplateVersion, bool IsStale);

public sealed record SnapshotLineRow(long BoqItemId, string CostElement, string Description, string? ItemNo, string? UomText, decimal NormQuantity,
    decimal Quantity, decimal UnitCost, decimal Amount, int? SortOrder, long? SectionItemId, string? SectionNo, string? SectionName, string? PriceSource);

public sealed record SnapshotResourceRow(long BoqItemId, string ItemNo, long? SectionItemId, string? SectionNo, string? SectionName, string ComponentType,
    string ResourceType, string ResourceCode, string ResourceName, string UomText, long? UomId, long? MaterialId, string? MaterialCode, long? BaseUomId,
    string? BaseUomCode, decimal Quantity, decimal UnitPrice, decimal Amount, decimal Coefficient, long? FuelResourceId, string? FuelCode, string? FuelName,
    string? FuelUomText, decimal? FuelPerShift, decimal? WastageQuantity = null);

/// <summary>One line of the detail table: a BOQ line with its unit cost split and amount.</summary>
public sealed record EstimateDetailRow(long BoqItemId, string ItemNo, string Description, string? UomText, decimal Quantity, decimal Material, decimal Labor,
    decimal Equipment, decimal Other, decimal UnitPrice, decimal Amount, string PriceSource);
public sealed record EstimateDetailSection(long? SectionItemId, string? SectionNo, string? SectionName, IReadOnlyList<EstimateDetailRow> Rows, decimal Amount);
public sealed record EstimateElementTotal(string CostElement, decimal Amount);

public sealed record EstimateReport(EstimateReportHead Head, bool HasSnapshot, bool SnapshotVerified, IReadOnlyList<CalcLineResult> CostLines,
    decimal CostTotal, IReadOnlyList<EstimateDetailSection> Sections, IReadOnlyList<EstimateElementTotal> Elements, decimal DirectTotal);

/// <summary>A resource summed over the estimate (or over one section): quantity in its own unit and, for a resource linked to a material, in the
/// material's base unit when a conversion is known (<c>ConvertNote</c> says why not otherwise). D4-01: <c>Quantity</c> includes the material wastage;
/// <c>WastageQuantity</c> is the part of it that is wastage (null when no line of the resource has wastage).</summary>
public sealed record ResourceSummaryRow(string ResourceType, string ResourceCode, string ResourceName, string UomText, decimal Quantity, decimal? UnitPrice,
    decimal Amount, bool MixedPrices, int Lines, string? MaterialCode, decimal? BaseQuantity, string? BaseUomCode, string? ConvertNote, bool Derived,
    decimal? WastageQuantity = null);
public sealed record ResourceSummaryGroup(long? SectionItemId, string? SectionNo, string? SectionName, IReadOnlyList<ResourceSummaryRow> Rows, decimal Amount);
/// <summary>Resources at component price vs. the element amounts of the analysed lines: the difference is the element coefficients and rounding.</summary>
public sealed record ResourceReconciliation(string ComponentType, decimal ResourceAmount, decimal AnalysisAmount, decimal Difference);
public sealed record ResourceTypeCount(string ResourceType, int Resources, decimal Amount);
public sealed record ResourceSummary(long EstimateId, string EstimateNo, bool HasSnapshot, string? Type, string GroupBy, bool ConvertToBase,
    IReadOnlyList<ResourceTypeCount> Types, IReadOnlyList<ResourceSummaryGroup> Groups, IReadOnlyList<ResourceReconciliation> Reconciliation,
    decimal ManualLinesAmount);

public sealed record EstimateExportDto(long Id, string Format, string ReportCode, string FileName, string FileSha256, string SnapshotHash, int ByteSize,
    string EstimateStatus, DateTime CreatedAt, string? CreatedByName);
/// <summary>The delivered file (it went through the Export Security Pipeline) and the SHA-256 of exactly those bytes, as recorded in est.EstimateExport.</summary>
public sealed record EstimateExport(Security.ExportResult Result, string Sha256);

/// <summary>
/// Reports of an estimate (docs/19 §5.10): every number comes from the snapshot written when the estimate was made – nothing is recalculated. Exports
/// (Excel / PDF made on the server) carry the estimate number, version, status, calculation template and the snapshot hash, are refused when the snapshot
/// no longer matches its hash, and are logged with the SHA-256 of the file.
/// </summary>
public sealed class EstimateReportService(IEstimateSnapshotRepository repo, EstimateService estimates, ICurrentUser me, IAuthorizationService authz,
    IReportExporter exporter, UomConverter converter, IAuditService audit, IClock clock, Security.IExportSecurityPipeline pipeline)
{
    public static readonly string[] ResourceTypes = ["MATERIAL", "LABOR", "EQUIPMENT", "FUEL", "SUPPLY", "OTHER"];
    public static readonly string[] ReportCodes = ["FULL", "SUMMARY", "DETAIL", "RESOURCES"];
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");

    private async Task<EstimateReportHead> HeadAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Estimate.BoqView);
        await estimates.EnsureEstimateVisibleAsync(id);
        return await repo.HeadAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Dự toán", id);
    }

    public async Task<EstimateReport> ReportAsync(long id)
    {
        var head = await HeadAsync(id);
        return await BuildReportAsync(head);
    }

    private async Task<EstimateReport> BuildReportAsync(EstimateReportHead head)
    {
        var summary = await estimates.CostSummaryAsync(head.Id);
        var hasSnapshot = head.SnapshotHash is not null;
        var verified = hasSnapshot && await repo.ComputeHashAsync(head.Id) == head.SnapshotHash;
        var lines = hasSnapshot ? await repo.LinesAsync(head.Id) : [];
        var sections = Detail(lines);
        var elements = lines.GroupBy(l => l.CostElement).Select(g => new EstimateElementTotal(g.Key, g.Sum(l => l.Amount)))
            .OrderBy(e => Array.IndexOf(ElementOrder, e.CostElement)).ToList();
        return new EstimateReport(head, hasSnapshot, verified, summary.Lines, summary.Total, sections, elements, lines.Sum(l => l.Amount));
    }

    private static readonly string[] ElementOrder = ["MATERIAL", "LABOR", "EQUIPMENT", "SUBCONTRACT", "OTHER"];

    /// <summary>The direct cost lines back to one row per BOQ line, grouped by top-level section in sheet order.</summary>
    public static IReadOnlyList<EstimateDetailSection> Detail(IReadOnlyList<SnapshotLineRow> lines)
    {
        var rows = lines.GroupBy(l => l.BoqItemId).Select(g =>
        {
            var f = g.First();
            var qty = f.NormQuantity;
            // a line's unit cost is its own; a line that absorbed rounding (1 × amount) shows amount / quantity
            decimal Unit(SnapshotLineRow l) => l.Quantity == l.NormQuantity ? l.UnitCost : qty == 0 ? 0 : EstimateSnapshot.R4(l.Amount / qty);
            decimal Part(Func<string, bool> element) => g.Where(l => element(l.CostElement)).Sum(Unit);
            var amount = g.Sum(l => l.Amount);
            return (Sort: f.SortOrder ?? int.MaxValue, f.SectionItemId, f.SectionNo, f.SectionName,
                Row: new EstimateDetailRow(g.Key, f.ItemNo ?? "", f.Description, f.UomText, qty, Part(e => e == "MATERIAL"), Part(e => e == "LABOR"),
                    Part(e => e == "EQUIPMENT"), Part(e => e is not ("MATERIAL" or "LABOR" or "EQUIPMENT")), g.Sum(Unit), amount, f.PriceSource ?? "MANUAL"));
        }).OrderBy(r => r.Sort).ToList();
        // D4-02: rows are collected per run of the same section (copying the row list for every line was quadratic – minutes at 100 000 lines)
        var result = new List<EstimateDetailSection>();
        List<EstimateDetailRow>? run = null;
        foreach (var r in rows)
        {
            if (run is null || result[^1].SectionItemId != r.SectionItemId)
            {
                run = [];
                result.Add(new EstimateDetailSection(r.SectionItemId, r.SectionNo, r.SectionName, run, 0));
            }
            result[^1] = result[^1] with { Amount = result[^1].Amount + r.Row.Amount };
            run.Add(r.Row);
        }
        return result;
    }

    // ------------------------------------------------------------------ resources

    public async Task<ResourceSummary> ResourcesAsync(long id, string? type, string? groupBy, bool convertToBase)
    {
        var head = await HeadAsync(id);
        return await BuildResourcesAsync(head, type, groupBy, convertToBase);
    }

    private async Task<ResourceSummary> BuildResourcesAsync(EstimateReportHead head, string? type, string? groupBy, bool convertToBase)
    {
        if (type is not null && !ResourceTypes.Contains(type)) throw ValidationException.For("type", "Loại tài nguyên không hợp lệ.");
        var by = groupBy ?? "all";
        if (by is not ("all" or "section")) throw ValidationException.For("groupBy", "Gom theo “all” (toàn công trình) hoặc “section” (hạng mục).");
        var hasSnapshot = head.SnapshotHash is not null;
        var rows = hasSnapshot ? await repo.ResourcesAsync(head.Id) : [];
        var lines = hasSnapshot ? await repo.LinesAsync(head.Id) : [];
        IReadOnlyDictionary<(long, long), decimal?>? factors = convertToBase ? await FactorsAsync(rows) : null;
        var order = lines.GroupBy(l => l.BoqItemId).ToDictionary(g => g.Key, g => g.Min(l => l.SortOrder ?? int.MaxValue));
        var all = Summarize(rows, null, factors);
        var types = ResourceTypes.Select(t => new ResourceTypeCount(t, all.Count(r => r.ResourceType == t), all.Where(r => r.ResourceType == t && !r.Derived)
            .Sum(r => r.Amount))).ToList();
        IReadOnlyList<ResourceSummaryGroup> groups;
        if (by == "all")
        {
            var list = all.Where(r => type is null || r.ResourceType == type).ToList();
            groups = [new ResourceSummaryGroup(null, null, null, list, list.Where(r => !r.Derived).Sum(r => r.Amount))];
        }
        else
        {
            groups = rows.GroupBy(r => (r.SectionItemId, r.SectionNo, r.SectionName))
                .OrderBy(g => g.Min(r => order.GetValueOrDefault(r.BoqItemId, int.MaxValue)))
                .Select(g =>
                {
                    var list = Summarize(g.ToList(), null, factors).Where(r => type is null || r.ResourceType == type).ToList();
                    return new ResourceSummaryGroup(g.Key.SectionItemId, g.Key.SectionNo, g.Key.SectionName, list, list.Where(r => !r.Derived).Sum(r => r.Amount));
                }).Where(g => g.Rows.Count > 0).ToList();
        }
        var analysed = lines.Where(l => l.PriceSource == "ANALYSIS").ToList();
        var recon = new[] { "MATERIAL", "LABOR", "EQUIPMENT" }.Select(t =>
        {
            var res = rows.Where(r => r.ComponentType == t).Sum(r => r.Amount);
            var ana = analysed.Where(l => l.CostElement == t).Sum(l => l.Amount);
            return new ResourceReconciliation(t, res, ana, ana - res);
        }).ToList();
        var manual = lines.Where(l => l.PriceSource != "ANALYSIS").Sum(l => l.Amount) + analysed.Where(l => l.CostElement == "OTHER").Sum(l => l.Amount);
        return new ResourceSummary(head.Id, head.EstimateNo, hasSnapshot, type, by, convertToBase, types, groups, recon, manual);
    }

    /// <summary>
    /// Sums resource rows by type and code (unit price shown only when it is the same on every line). Fuel: an equipment that declares its fuel per
    /// shift adds a derived fuel row (shifts × fuel per shift, no amount – the fuel cost is in the shift price).
    /// </summary>
    /// <param name="factors">Conversion factors to the material's base unit (null: no conversion asked).</param>
    public static IReadOnlyList<ResourceSummaryRow> Summarize(IReadOnlyList<SnapshotResourceRow> rows, string? type,
        IReadOnlyDictionary<(long MaterialId, long UomId), decimal?>? factors)
    {
        var result = rows.GroupBy(r => (r.ResourceType, r.ResourceCode, r.UomText)).Select(g =>
        {
            var f = g.First();
            var prices = g.Select(r => r.UnitPrice).Distinct().ToList();
            var qty = g.Sum(r => r.Quantity);
            var (baseQty, baseUom, note) = Convert(f, qty, factors);
            var wastage = g.Any(r => r.WastageQuantity is not null) ? g.Sum(r => r.WastageQuantity ?? 0) : (decimal?)null;
            return new ResourceSummaryRow(f.ResourceType, f.ResourceCode, f.ResourceName, f.UomText, qty, prices.Count == 1 ? prices[0] : null,
                g.Sum(r => r.Amount), prices.Count > 1, g.Count(), f.MaterialCode, baseQty, baseUom, note, false, wastage);
        }).ToList();
        var fuel = rows.Where(r => r.ComponentType == "EQUIPMENT" && r.FuelCode is not null && r.FuelPerShift is not null)
            .GroupBy(r => (r.FuelCode!, r.FuelUomText ?? ""))
            .Select(g => new ResourceSummaryRow("FUEL", g.Key.Item1, g.First().FuelName ?? g.Key.Item1, g.Key.Item2,
                EstimateSnapshot.R6(g.Sum(r => r.Quantity * r.FuelPerShift!.Value)), null, 0, false, g.Count(), null, null, null,
                "Quy đổi từ ca máy × nhiên liệu/ca – chi phí đã nằm trong giá ca máy.", true));
        result.AddRange(fuel);
        return result.Where(r => type is null || r.ResourceType == type)
            .OrderBy(r => Array.IndexOf(ResourceTypes, r.ResourceType)).ThenBy(r => r.Derived).ThenBy(r => r.ResourceCode, StringComparer.Ordinal).ToList();
    }

    private static (decimal? Qty, string? Uom, string? Note) Convert(SnapshotResourceRow r, decimal qty, IReadOnlyDictionary<(long, long), decimal?>? factors)
    {
        if (factors is null || r.MaterialId is not { } m) return (null, null, null);
        if (r.BaseUomId is not { } b) return (null, null, "Vật tư chưa có đơn vị cơ sở.");
        if (r.UomId is not { } u) return (null, r.BaseUomCode, "Tài nguyên chưa gắn đơn vị trong danh mục – không quy đổi được.");
        if (u == b) return (qty, r.BaseUomCode, null);
        return factors.TryGetValue((m, u), out var k) && k is { } f
            ? (EstimateSnapshot.R6(qty * f), r.BaseUomCode, null)
            : (null, r.BaseUomCode, "Chưa khai báo quy đổi đơn vị cho vật tư này.");
    }

    private async Task<IReadOnlyDictionary<(long MaterialId, long UomId), decimal?>> FactorsAsync(IReadOnlyList<SnapshotResourceRow> rows)
    {
        var result = new Dictionary<(long, long), decimal?>();
        foreach (var r in rows.Where(r => r.MaterialId is not null && r.UomId is not null && r.BaseUomId is not null && r.UomId != r.BaseUomId))
        {
            var key = (r.MaterialId!.Value, r.UomId!.Value);
            if (!result.ContainsKey(key)) result[key] = await converter.FactorAsync(me.TenantId, key.Item1, key.Item2, r.BaseUomId!.Value);
        }
        return result;
    }

    // ------------------------------------------------------------------ export

    public async Task<IReadOnlyList<EstimateExportDto>> ExportsAsync(long id)
    {
        await HeadAsync(id);
        return await repo.ExportsAsync(id);
    }

    public async Task<EstimateExport> ExportAsync(long id, string? format, string? report)
    {
        var fmt = (format ?? "").ToUpperInvariant();
        if (fmt is not ("XLSX" or "PDF")) throw ValidationException.For("format", "Định dạng xuất là xlsx hoặc pdf.");
        var code = (report ?? "FULL").ToUpperInvariant();
        if (!ReportCodes.Contains(code)) throw ValidationException.For("report", "Báo cáo không hợp lệ.");
        var head = await HeadAsync(id);
        if (head.SnapshotHash is null)
            throw new BusinessRuleException("ESTIMATE_NO_SNAPSHOT",
                $"Dự toán {head.EstimateNo} lập trước khi có ảnh chụp số liệu – lập lại dự toán trên BOQ hiện tại để xuất báo cáo có mã kiểm tra.");
        var data = await BuildReportAsync(head);
        if (!data.SnapshotVerified)
        {
            await audit.WriteAsync("EXPORT_REFUSED", "est.Estimate", id, null, new { reason = "SNAPSHOT_MISMATCH", head.SnapshotHash });
            throw new BusinessRuleException("SNAPSHOT_MISMATCH", "Số liệu đã lưu của dự toán không còn khớp mã kiểm tra – không xuất. Báo quản trị hệ thống kiểm tra.");
        }
        var resources = code is "FULL" or "RESOURCES" ? await BuildResourcesAsync(head, null, "all", true) : null;
        var now = clock.UtcNow;
        var fileName = $"{Safe(head.EstimateNo)}_v{head.VersionNo}_{code}_{(now + ExportDocument.VietnamOffset):yyyyMMdd-HHmm}.{fmt.ToLowerInvariant()}";
        // permission, scope and snapshot checks are done: the pipeline applies export policy, watermark and the export audit
        var request = new Security.ExportRequest(Security.ExportModules.Estimate, Security.ExportDocumentTypes.EstimateReport,
            fmt == "XLSX" ? Security.ExportFormats.Xlsx : Security.ExportFormats.Pdf, fileName, head.EstimateNo, "est.Estimate", id, head.ProjectId);
        var result = await pipeline.ExportAsync(request, async () =>
        {
            var doc = Document(data, resources, code, await repo.UserNameAsync(me.UserId) ?? "", now);
            var content = fmt == "XLSX" ? exporter.Xlsx(doc) : exporter.Pdf(doc);
            return new Security.ExportFile(content, fmt == "XLSX" ? "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" : "application/pdf",
                fileName);
        });
        // the register holds the hash of the bytes actually delivered (after any watermark)
        var delivered = result.File.Content;
        var sha = System.Convert.ToHexString(SHA256.HashData(delivered)).ToLowerInvariant();
        await repo.InsertExportAsync(me.TenantId, id, fmt, code, fileName, sha, head.SnapshotHash, delivered.Length, head.Status, me.UserId);
        await audit.WriteAsync("EXPORT", "est.Estimate", id, null, new { format = fmt, report = code, fileName, sha256 = sha, head.SnapshotHash });
        return new EstimateExport(result, sha);
    }

    private static string Safe(string s) => new(s.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_').ToArray());

    public static readonly IReadOnlyDictionary<string, string> TypeNames = new Dictionary<string, string>
    {
        ["MATERIAL"] = "Vật liệu", ["LABOR"] = "Nhân công", ["EQUIPMENT"] = "Máy thi công", ["FUEL"] = "Nhiên liệu", ["SUPPLY"] = "Vật tư phụ",
        ["OTHER"] = "Khác", ["SUBCONTRACT"] = "Thầu phụ",
    };
    private static readonly IReadOnlyDictionary<string, string> StatusNames = new Dictionary<string, string>
    {
        // B6: the labels of the estimate statuses shown in the application (DRAFT is a draft, not "waiting for approval")
        ["DRAFT"] = "Nháp", ["PENDING_APPROVAL"] = "Chờ duyệt", ["APPROVED"] = "Đã duyệt", ["REJECTED"] = "Từ chối", ["SUPERSEDED"] = "Đã thay thế",
    };

    /// <summary>The export document: an identification block, then the tables of the chosen report – all from the snapshot.</summary>
    public static ExportDocument Document(EstimateReport r, ResourceSummary? resources, string code, string recipient, DateTime nowUtc)
    {
        var h = r.Head;
        var blocks = new List<ExportBlock>();
        static SectionRun Sec(string id, string type, string? title) => new(id, type, title, "FULL", null, null, null, null, null, false);
        ExportBlock Text(string id, string? title, string text) => new(id, "TEXT", title, text, [], [], null, null, false, Sec(id, "TEXT", title));
        ExportBlock Table(string id, string title, IReadOnlyList<ExportColumn> cols, IReadOnlyList<object?[]> rows, object?[]? totals, string? note = null) =>
            new(id, "TABLE", title, null, cols, rows, totals, note, false, Sec(id, "TABLE", title));
        static ExportColumn S(string code, string label) => new(code, label, false, null, null);
        static ExportColumn N(string code, string label, int dec) => new(code, label, true, dec, null);

        var owner = h.ProjectCode is not null ? $"Dự án {h.ProjectCode} – {h.ProjectName}" : h.PackageCode is not null ? $"Gói thầu {h.PackageCode}" : "";
        blocks.Add(Text("meta", null, string.Join('\n', new[]
        {
            $"Dự toán: {h.EstimateNo} · Phiên bản {h.VersionNo} · Trạng thái: {StatusNames.GetValueOrDefault(h.Status, h.Status)}" + (h.IsStale ? " (BOQ đã thay đổi sau khi lập)" : ""),
            $"BOQ: {h.BoqNo} – {h.BoqName}" + (owner.Length > 0 ? $" · {owner}" : ""),
            $"Mẫu tổng hợp kinh phí: {h.TemplateName ?? "Mặc định (tương thích)"}" + (h.TemplateVersion is { } tv ? $" (phiên bản {tv})" : "") + $" · Đơn vị tiền: {h.CurrencyCode}",
            $"Lập lúc {(h.CreatedAt + ExportDocument.VietnamOffset):dd/MM/yyyy HH:mm} bởi {h.CreatedByName ?? "—"}" + (h.ApprovedAt is { } ap ? $" · Duyệt lúc {(ap + ExportDocument.VietnamOffset):dd/MM/yyyy HH:mm}" : ""),
            $"Mã kiểm tra số liệu (SHA-256): {h.SnapshotHash}",
            "Số liệu lấy từ ảnh chụp lưu cùng dự toán lúc lập – không tính lại khi xuất.",
        })));

        if (code is "FULL" or "SUMMARY")
        {
            var rows = r.CostLines.Where(l => l.IsVisible).Select(l => new object?[] { l.LineCode, l.LineName, l.Formula, l.RatePct, l.Amount }).ToList();
            blocks.Add(Table("summary", "Bảng tổng hợp kinh phí", [S("code", "Ký hiệu"), S("name", "Khoản mục chi phí"), S("formula", "Cách tính"),
                N("rate", "Tỷ lệ (%)", 4), N("amount", "Giá trị", 0)], rows, null));
        }
        if (code is "FULL" or "DETAIL")
        {
            var rows = new List<object?[]>();
            foreach (var s in r.Sections)
            {
                if (s.SectionItemId is not null) rows.Add([s.SectionNo, (s.SectionName ?? "").ToUpper(Vi), null, null, null, null, null, null, s.Amount]);
                rows.AddRange(s.Rows.Select(x => new object?[]
                    { x.ItemNo, x.Description, x.UomText, x.Quantity, x.Material, x.Labor, x.Equipment, x.UnitPrice, x.Amount }));
            }
            blocks.Add(Table("detail", "Bảng dự toán chi tiết", [S("no", "STT"), S("desc", "Nội dung công việc"), S("uom", "ĐVT"), N("qty", "Khối lượng", 3),
                N("vl", "Đơn giá VL", 0), N("nc", "Đơn giá NC", 0), N("m", "Đơn giá máy", 0), N("price", "Đơn giá", 0), N("amount", "Thành tiền", 0)], rows,
                [null, "Tổng chi phí trực tiếp", null, null, null, null, null, null, r.DirectTotal]));
        }
        if (resources is not null)
        {
            var all = resources.Groups.SelectMany(g => g.Rows).ToList();
            foreach (var t in ResourceTypes)
            {
                var list = all.Where(x => x.ResourceType == t).ToList();
                if (list.Count == 0) continue;
                var rows = list.Select(x => new object?[]
                {
                    x.ResourceCode, x.ResourceName, x.UomText, x.Quantity, x.UnitPrice, x.Derived ? null : x.Amount,
                    x.BaseQuantity is { } bq && x.BaseUomCode is not null && x.BaseUomCode != x.UomText ? $"{bq.ToString("N3", Vi)} {x.BaseUomCode}" : x.ConvertNote,
                }).ToList();
                var derived = list.Any(x => x.Derived);
                blocks.Add(Table("res-" + t, "Bảng tổng hợp " + TypeNames[t].ToLower(Vi), [S("code", "Mã"), S("name", "Tên tài nguyên"), S("uom", "ĐVT"),
                    N("qty", "Khối lượng", 3), N("price", "Đơn giá", 0), N("amount", "Thành tiền", 0), S("base", "Quy đổi / ghi chú")], rows,
                    derived ? null : [null, "Cộng", null, null, null, list.Sum(x => x.Amount), null],
                    list.Any(x => x.MixedPrices) ? "Đơn giá để trống: tài nguyên có nhiều đơn giá khác nhau giữa các công tác." : null));
            }
            blocks.Add(Table("recon", "Đối chiếu tài nguyên với phân tích đơn giá", [S("type", "Thành phần"), N("res", "Tổng theo giá tài nguyên", 0),
                N("ana", "Tổng theo phân tích đơn giá", 0), N("diff", "Chênh lệch (hệ số điều chỉnh, làm tròn)", 4)],
                resources.Reconciliation.Select(x => new object?[] { TypeNames[x.ComponentType], x.ResourceAmount, x.AnalysisAmount, x.Difference }).ToList(),
                null, resources.ManualLinesAmount > 0 ? $"Ngoài ra {resources.ManualLinesAmount.ToString("N0", Vi)} là các dòng nhập đơn giá trực tiếp (không có tài nguyên)." : null));
        }
        var title = code switch { "SUMMARY" => "Bảng tổng hợp kinh phí", "DETAIL" => "Bảng dự toán chi tiết", "RESOURCES" => "Bảng tổng hợp tài nguyên", _ => "Hồ sơ dự toán" };
        return new ExportDocument($"{title} – {h.EstimateNo}", h.VersionNo, recipient, nowUtc, [], blocks, [],
            new StudioReportRun(null, title, h.VersionNo, nowUtc, [], []));
    }
}
