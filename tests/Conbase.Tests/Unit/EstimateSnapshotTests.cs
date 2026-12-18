using Conbase.Application.Estimates;
using Xunit;

namespace Conbase.Tests.Unit;

/// <summary>The estimate snapshot (V078): sheet order and sections, element lines adding up to the BOQ line to the last digit, resources, summary.</summary>
public class EstimateSnapshotTests
{
    private static SnapshotItem Item(long id, long? parent, string type, string no, decimal qty = 0, decimal price = 0, string source = "MANUAL",
        decimal? m = null, decimal? l = null, decimal? e = null, int sort = 0, decimal coefLabor = 1, string? costElement = null) =>
        new(id, parent, type, no, "Dòng " + no, null, "m3", qty, price, EstimateSnapshot.R4(qty * price), source, m, l, e, 1, coefLabor, 1, null, costElement,
            null, sort);

    [Fact]
    public void Lines_follow_the_sheet_order_with_their_top_level_section()
    {
        var items = new[]
        {
            Item(5, null, "SECTION", "2", sort: 3), Item(1, null, "SECTION", "1", sort: 1), Item(3, 1, "SECTION", "1.A", sort: 2),
            Item(4, 3, "WORK", "1.A.1", 2, 10, sort: 1), Item(2, 1, "WORK", "1.1", 1, 5, sort: 1), Item(6, 5, "WORK", "2.1", 3, 7, sort: 1),
            Item(7, null, "WORK", "3", 1, 1, sort: 9), Item(8, 99, "WORK", "orphan", 1, 1, sort: 10),
        };
        var ordered = EstimateSnapshot.Ordered(items);
        Assert.Equal(new[] { "1", "1.1", "1.A", "1.A.1", "2", "2.1", "3", "orphan" }, ordered.Select(o => o.Item.ItemNo));
        Assert.Equal(new long?[] { 1, 1, 1, 1, 5, 5, null, null }, ordered.Select(o => o.Section?.Id));
    }

    [Fact]
    public void Element_lines_of_an_analysed_line_add_up_to_its_amount_to_the_last_digit()
    {
        // 0.333333 × (1.0001 + 1.0001 + 1.0001): the elements rounded one by one differ from the line rounded once
        var item = Item(1, null, "WORK", "1", 0.333333m, 3.0003m, "ANALYSIS", 1.0001m, 1.0001m, 1.0001m);
        var (lines, _) = EstimateSnapshot.Build([item], []);
        Assert.Equal(3, lines.Count);
        Assert.Equal(item.Amount, lines.Sum(x => x.Amount));
        Assert.All(lines, x => Assert.True(x.Amount >= 0));
    }

    [Fact]
    public void Reconcile_never_makes_a_line_negative()
    {
        var parts = new List<SnapshotLine>
        {
            new(1, "MATERIAL", null, null, "x", null, null, 1, 1, 0.0001m, "1", 1, null, null, null, "ANALYSIS"),
            new(1, "LABOR", null, null, "x", null, null, 1, 1, 0.0001m, "1", 1, null, null, null, "ANALYSIS"),
        };
        var fixedLines = EstimateSnapshot.Reconcile(parts, 0m);
        Assert.Equal(0m, fixedLines.Sum(x => x.Amount));
        Assert.All(fixedLines, x => Assert.Equal(0m, x.Amount));
    }

    [Fact]
    public void Hand_priced_lines_take_their_element_from_the_line_type_or_the_cost_code()
    {
        var (lines, resources) = EstimateSnapshot.Build(
        [
            Item(1, null, "MATERIAL", "1", 2, 10), Item(2, null, "WORK", "2", 1, 5, costElement: "SUBCONTRACT"),
            Item(3, null, "WORK", "3", 1, 5, costElement: "OVERHEAD"), Item(4, null, "PROVISIONAL", "4", 1, 5),
        ], []);
        Assert.Equal(new[] { "MATERIAL", "SUBCONTRACT", "OTHER", "OTHER" }, lines.Select(x => x.CostElement));
        Assert.Equal(new[] { 20m, 5m, 5m, 5m }, lines.Select(x => x.Amount));
        Assert.Empty(resources);
    }

    [Fact]
    public void Resources_are_consumption_times_quantity_at_the_component_price_with_the_coefficient_kept()
    {
        var item = Item(1, null, "WORK", "1", 2.5m, 1_000m, "ANALYSIS", 600m, 330m, 70m, coefLabor: 1.1m);
        SnapshotComponent C(long id, string comp, string type, decimal cons, decimal price, long? fuel = null, decimal? perShift = null) =>
            new(1, id, comp, type, "R" + id, "Tài nguyên " + id, "đv", null, null, cons, price, "PRICESET", "BG", fuel, fuel is null ? null : "F",
                fuel is null ? null : "Dầu", fuel is null ? null : "lít", perShift, (int)id);
        var (_, res) = EstimateSnapshot.Build([item],
            [C(1, "MATERIAL", "MATERIAL", 3m, 200m), C(2, "LABOR", "LABOR", 1m, 300m), C(3, "EQUIPMENT", "EQUIPMENT", 0.1m, 700m, 9, 8.5m)]);
        Assert.Equal(new[] { 7.5m, 2.5m, 0.25m }, res.Select(r => r.Quantity));
        Assert.Equal(new[] { 1_500m, 750m, 175m }, res.Select(r => r.Amount));
        Assert.Equal(new[] { 1m, 1.1m, 1m }, res.Select(r => r.Coefficient));

        var rows = res.Select(r => new SnapshotResourceRow(r.BoqItemId, r.ItemNo, null, null, null, r.ComponentType, r.ResourceType, r.ResourceCode,
            r.ResourceName, r.UomText, null, null, null, null, null, r.Quantity, r.UnitPrice, r.Amount, r.Coefficient, r.FuelResourceId, r.FuelCode, r.FuelName,
            r.FuelUomText, r.FuelPerShift)).ToList();
        var summary = EstimateReportService.Summarize(rows, null, null);
        var fuel = summary.Single(x => x.Derived);
        Assert.Equal(("FUEL", 0.25m * 8.5m, 0m), (fuel.ResourceType, fuel.Quantity, fuel.Amount));
        Assert.Single(EstimateReportService.Summarize(rows, "LABOR", null));
    }

    [Fact]
    public void Detail_groups_lines_by_section_and_shows_the_unit_cost_split()
    {
        var item = Item(2, 1, "WORK", "1.1", 2m, 1_000m, "ANALYSIS", 600m, 330m, 70m);
        var (lines, _) = EstimateSnapshot.Build([Item(1, null, "SECTION", "1"), item, Item(3, null, "WORK", "2", 1, 50)], []);
        var rows = lines.Select(x => new SnapshotLineRow(x.BoqItemId, x.CostElement, x.Description, x.ItemNo, x.UomText, x.NormQuantity, x.Quantity, x.UnitCost,
            x.Amount, x.SortOrder, x.SectionItemId, x.SectionNo, x.SectionName, x.PriceSource)).ToList();
        var detail = EstimateReportService.Detail(rows);
        Assert.Equal(2, detail.Count);
        var r = detail[0].Rows.Single();
        Assert.Equal((600m, 330m, 70m, 1_000m, 2_000m), (r.Material, r.Labor, r.Equipment, r.UnitPrice, r.Amount));
        Assert.Equal((null, 50m, 50m), (detail[1].SectionItemId, detail[1].Rows.Single().Other, detail[1].Amount));
    }
}
