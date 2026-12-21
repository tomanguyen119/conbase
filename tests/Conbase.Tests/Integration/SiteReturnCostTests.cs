using Conbase.Application.Inventory;
using Conbase.Tests.Infrastructure;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// Q6 / BUG-08: material returned from site credits the project at the cost it was issued at (weighted net cost of the project's issues of the
/// material), not at a price typed by the user nor at the warehouse's average cost on the day of the return.
/// </summary>
[Collection("api")]
public class SiteReturnCostTests(ConbaseFactory f)
{
    [Fact]
    public async Task Return_from_site_is_valued_at_the_original_issue_cost()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var steel = await Commercial.ActiveMaterialAsync(admin, "Thép hoàn trả");
        var site = await Ops.WarehouseAsync(admin, "SITE", project.Id, "Kho công trường hoàn trả");
        await Ops.DocAsync(admin, new { docType = "RECEIPT", warehouseId = site.Id, reason = "Tồn đầu kỳ", lines = new[] { new { materialId = steel.Id, quantity = 10m, unitCost = 15_000m } } });
        await Ops.DocAsync(admin, new { docType = "ISSUE", warehouseId = site.Id, lines = new[] { new { materialId = steel.Id, quantity = 10m } } });
        // the warehouse average rises after the issue
        await Ops.DocAsync(admin, new { docType = "RECEIPT", warehouseId = site.Id, reason = "Mua thêm", lines = new[] { new { materialId = steel.Id, quantity = 10m, unitCost = 21_000m } } });
        Assert.Equal(21_000m, (await Ops.BalanceAsync(admin, site.Id, steel.Id))!.AvgUnitCost);

        // a typed price is not what the project is credited with
        var r1 = await Ops.DocAsync(admin, new
        {
            docType = "RETURN_FROM_SITE", warehouseId = site.Id, lines = new[] { new { materialId = steel.Id, quantity = 4m, unitCost = (decimal?)30_000m } },
        });
        Assert.Equal((15_000m, 60_000m), (r1.Lines.Single().UnitCost, r1.TotalAmount));
        // nor the current average
        var r2 = await Ops.DocAsync(admin, new { docType = "RETURN_FROM_SITE", warehouseId = site.Id, lines = new[] { new { materialId = steel.Id, quantity = 6m } } });
        Assert.Equal((15_000m, 90_000m), (r2.Lines.Single().UnitCost, r2.TotalAmount));

        // everything issued came back: the project carries no material cost
        var summary = await Procurement.SummaryAsync(admin, project.Id);
        Assert.Equal(0m, summary.StockIncurredLedger);
        Assert.True(summary.StockReconciled);
        var bal = (await Ops.BalanceAsync(admin, site.Id, steel.Id))!;
        Assert.Equal((20m, 10m * 21_000m + 10m * 15_000m), (bal.Quantity, bal.TotalValue));
    }

    [Fact]
    public async Task Return_without_issue_history_keeps_the_previous_rule()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var sand = await Commercial.ActiveMaterialAsync(admin, "Cát hoàn trả", "M3");
        var site = await Ops.WarehouseAsync(admin, "SITE", project.Id, "Kho công trường hoàn trả");
        // material bought directly for the site (no stock issue recorded): the user's price, else the warehouse average
        var r = await Ops.DocAsync(admin, new
        {
            docType = "RETURN_FROM_SITE", warehouseId = site.Id, lines = new[] { new { materialId = sand.Id, quantity = 2m, unitCost = (decimal?)300_000m } },
        });
        Assert.Equal(300_000m, r.Lines.Single().UnitCost);
    }
}
