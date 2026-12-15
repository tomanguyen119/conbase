using System.Net;
using Conbase.Application.Admin;
using Conbase.Application.Equipment;
using Conbase.Application.Finance;
using Conbase.Application.Purchasing;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// V051: (1) depreciation is posted by fiscal period, in period order, and the share of the days an asset worked on a project is charged to that project;
/// (2) a disposal shows its suggested entries and its proceeds / cost are collected / paid with other vouchers linked to it, never beyond the amount;
/// (3) the differences of a completed asset count are handled line by line through the usual equipment actions.
/// </summary>
[Collection("api")]
public class DepreciationDisposalCountTests(ConbaseFactory f)
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));

    private static async Task<EquipmentDetail> OwnedAsync(ApiClient api, string name, DateOnly bought, decimal cost, int life, long? warehouseId = null) =>
        await api.OkAsync(api.PostAsync<EquipmentDetail>("/api/equipment", new
        {
            equipmentName = name + " " + TestData.Unique("E"), equipmentType = "MACHINE", ownershipType = "OWNED", purchaseDate = bought.ToString("yyyy-MM-dd"),
            purchaseCost = cost, usefulLifeMonths = life, residualValue = 0m, warehouseId,
        }));

    [Fact]
    public async Task Depreciation_is_posted_by_period_in_order_and_charged_to_projects_by_days()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var p1 = await Fin.ActiveProjectAsync(f, admin, director);
        var p2 = await Fin.ActiveProjectAsync(f, admin, director);
        // a non-leap year far in the past: no other test has assets or periods there
        var y = Enumerable.Range(1905, 40).Where(x => !DateTime.IsLeapYear(x)).ElementAt(Random.Shared.Next(0, 25));
        var periods = new List<FiscalPeriodDto>();
        foreach (var m in new[] { 1, 2, 3 })
        {
            var end = new DateOnly(y, m, DateTime.DaysInMonth(y, m));
            periods.Add(await admin.OkAsync(admin.PostAsync<FiscalPeriodDto>("/api/admin/fiscal-periods", new
            {
                periodCode = $"{y}-{m:00}", startDate = $"{y}-{m:00}-01", endDate = end.ToString("yyyy-MM-dd"),
            })));
        }
        var (jan, feb, mar) = (periods[0], periods[1], periods[2]);
        // 12.000.000 over 12 months from 1 Dec of the year before: 1.000.000 a month
        var eq = await OwnedAsync(admin, "Máy đầm", new DateOnly(y - 1, 12, 1), 12_000_000m, 12);
        // on p1 1–10 Feb (10 days), on p2 from 15 Feb (14 days to the end of February), idle 4 days
        await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/assign", new { projectId = p1.Id, fromDate = $"{y}-02-01" }));
        await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/return", new { toDate = $"{y}-02-10" }));
        await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/assign", new { projectId = p2.Id, fromDate = $"{y}-02-15" }));

        // January: no project
        var pv = await admin.OkAsync(admin.PostAsync<DepreciationPreview>("/api/equipment-depreciation/preview", new { fiscalPeriodId = jan.Id, postToProjects = true }));
        var l = Assert.Single(pv.Lines, x => x.EquipmentId == eq.Id);
        Assert.Equal((0m, 1_000_000m, 1_000_000m, 0), (l.OpeningAccumulated, l.Amount, l.AccumulatedAmount, l.Projects.Count));

        // February first, then January is refused (periods in order); February twice is refused
        var febRun = await admin.OkAsync(admin.PostAsync<DepreciationRunDetail>("/api/equipment-depreciation", new { fiscalPeriodId = feb.Id, postToProjects = true, note = "Trích tháng 2" }));
        l = Assert.Single(febRun.Lines, x => x.EquipmentId == eq.Id);
        Assert.Equal((0m, 2_000_000m, 2_000_000m), (l.OpeningAccumulated, l.Amount, l.AccumulatedAmount)); // catches January up
        Assert.Equal([(p1.Id, 10, 714_286m), (p2.Id, 14, 1_000_000m)], l.Projects.OrderBy(p => p.Days).Select(p => (p.ProjectId, p.Days, p.Amount)));
        Assert.Equal(("POSTED", true), (febRun.Run.Status, febRun.CanCancel));
        Assert.Equal("LATER_RUN_EXISTS", (await admin.PostAsync<DepreciationRunDetail>("/api/equipment-depreciation", new { fiscalPeriodId = jan.Id, postToProjects = false })).Error!.Code);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync<DepreciationRunDetail>("/api/equipment-depreciation", new { fiscalPeriodId = feb.Id, postToProjects = false })).Status);

        // the project share is a project cost (source EQUIPMENT_DEPRECIATION)
        var ledger = await admin.OkAsync(admin.GetAsync<PagedResult<LedgerEntryDto>>($"/api/projects/{p1.Id}/ledger?sourceType=EQUIPMENT_DEPRECIATION"));
        var entry = Assert.Single(ledger.Items);
        Assert.Equal(("COST", "INCURRED", 714_286m, new DateOnly(y, 2, 28)), (entry.Category, entry.Stage, entry.Amount, entry.EntryDate));
        Assert.Equal($"{eq.EquipmentCode} / {y}-02", entry.SourceNo);

        // the register on the asset; a disposal dated within a depreciated period is refused
        var detail = await admin.OkAsync(admin.GetAsync<EquipmentDetail>($"/api/equipment/{eq.Id}"));
        Assert.Equal(($"{y}-02", 2_000_000m, 1_714_286m), (Assert.Single(detail.Depreciations).PeriodCode, detail.Depreciations[0].AccumulatedAmount, detail.Depreciations[0].ProjectAmount));

        // cancel February: the project postings are reversed; January, then February again without projects
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<DepreciationRunDetail>($"/api/equipment-depreciation/{febRun.Run.Id}/cancel", new { reason = "" })).Status);
        var cancelled = await admin.OkAsync(admin.PostAsync<DepreciationRunDetail>($"/api/equipment-depreciation/{febRun.Run.Id}/cancel", new { reason = "Trích sai thứ tự" }));
        Assert.Equal(("CANCELLED", false), (cancelled.Run.Status, cancelled.CanCancel));
        ledger = await admin.OkAsync(admin.GetAsync<PagedResult<LedgerEntryDto>>($"/api/projects/{p1.Id}/ledger?sourceType=EQUIPMENT_DEPRECIATION"));
        Assert.Equal(0m, ledger.Items.Sum(e => e.Amount));
        var janRun = await admin.OkAsync(admin.PostAsync<DepreciationRunDetail>("/api/equipment-depreciation", new { fiscalPeriodId = jan.Id, postToProjects = false }));
        Assert.Equal(1_000_000m, Assert.Single(janRun.Lines, x => x.EquipmentId == eq.Id).Amount);
        var feb2 = await admin.OkAsync(admin.PostAsync<DepreciationRunDetail>("/api/equipment-depreciation", new { fiscalPeriodId = feb.Id, postToProjects = false }));
        l = Assert.Single(feb2.Lines, x => x.EquipmentId == eq.Id);
        Assert.Equal((1_000_000m, 1_000_000m, 2_000_000m, 0m), (l.OpeningAccumulated, l.Amount, l.AccumulatedAmount, l.ProjectAmount));
        Assert.False((await admin.OkAsync(admin.GetAsync<DepreciationRunDetail>($"/api/equipment-depreciation/{janRun.Run.Id}"))).CanCancel); // February is later
        var runs = await admin.OkAsync(admin.GetAsync<List<DepreciationRunListItem>>($"/api/equipment-depreciation?year={y}"));
        Assert.Equal([("POSTED", $"{y}-02"), ("CANCELLED", $"{y}-02"), ("POSTED", $"{y}-01")], runs.Select(r => (r.Status, r.PeriodCode)));

        // a closed period cannot be run; a period not yet ended cannot be run
        foreach (var p in new[] { jan, feb, mar }) await admin.OkAsync(admin.PostAsync<FiscalPeriodDto>($"/api/admin/fiscal-periods/{p.Id}/close", null));
        Assert.Equal("PERIOD_CLOSED", (await admin.PostAsync<DepreciationRunDetail>($"/api/equipment-depreciation/{feb2.Run.Id}/cancel", new { reason = "Thử" })).Error!.Code);
        Assert.Equal("PERIOD_CLOSED", (await admin.PostAsync<DepreciationRunDetail>("/api/equipment-depreciation", new { fiscalPeriodId = mar.Id, postToProjects = false })).Error!.Code);
        var future = Today.AddYears(50);
        var fp = await admin.OkAsync(admin.PostAsync<FiscalPeriodDto>("/api/admin/fiscal-periods", new
        {
            periodCode = future.ToString("yyyy-MM") + "X", startDate = future.ToString("yyyy-MM-dd"), endDate = future.AddDays(1).ToString("yyyy-MM-dd"),
        }));
        Assert.Equal("PERIOD_NOT_ENDED", (await admin.PostAsync<DepreciationPreview>("/api/equipment-depreciation/preview", new { fiscalPeriodId = fp.Id, postToProjects = false })).Error!.Code);

        // a disposal dated in a depreciated period is refused
        await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/return", new { toDate = $"{y}-02-20" }));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/dispose", new { reason = "Hỏng", disposalDate = $"{y}-02-25" })).Status);

        // without equipment rights: no run, no preview; the list needs equipment view
        var eng = await TestData.CreateUserAsync(f, admin, "kh", [("SITE_ENGINEER", "PROJECT", p1.Id)]);
        var engApi = await f.LoginAsync(eng.UserName, TestData.Password);
        Assert.Equal(HttpStatusCode.Forbidden, (await engApi.PostAsync<DepreciationRunDetail>("/api/equipment-depreciation", new { fiscalPeriodId = mar.Id, postToProjects = false })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await engApi.PostAsync<DepreciationPreview>("/api/equipment-depreciation/preview", new { fiscalPeriodId = jan.Id, postToProjects = false })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await engApi.GetAsync<List<FiscalPeriodDto>>("/api/equipment-depreciation/periods")).Status);
        var pickable = await admin.OkAsync(admin.GetAsync<List<FiscalPeriodDto>>("/api/equipment-depreciation/periods"));
        Assert.Contains(pickable, x => x.Id == jan.Id && x.IsClosed);
    }

    [Fact]
    public async Task Disposal_shows_its_entries_and_its_money_is_collected_and_paid_with_linked_vouchers()
    {
        var admin = await f.LoginAsync();
        var accountant = await Fin.AccountantAsync(f, admin);
        var (buyer, _) = await Commercial.SupplierAsync(f, admin, "Bên mua máy cũ " + TestData.Unique("B"));
        var eq = await OwnedAsync(admin, "Máy trộn", Today.AddMonths(-24), 120_000_000m, 60);
        eq = await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/dispose", new
        {
            reason = "Bán máy cũ", method = "SALE", buyerPartnerId = buyer.PartnerId, proceeds = 80_000_000m, disposalCost = 2_000_000m,
        }));
        var d = eq.Disposal!;
        Assert.Equal([("214", "211", 48_000_000m), ("811", "211", 72_000_000m), ("111 / 112 / 131", "711", 80_000_000m), ("811", "111 / 112 / 331", 2_000_000m)],
            d.Entries.Select(e => (e.Debit, e.Credit, e.Amount)));
        Assert.Equal((0m, 0m, 80_000_000m, 2_000_000m), (d.Collected, d.Paid, d.ProceedsOutstanding, d.CostOutstanding));

        var bank = await Fin.BankAsync(accountant, 10_000_000m);
        object V(string direction, string category, decimal amount, long? disposalId) => new
        {
            direction, category, bankAccountId = bank.Id, voucherDate = Today.ToString("yyyy-MM-dd"), amount, partnerId = buyer.PartnerId,
            description = "Tiền thanh lý " + d.DisposalNo, equipmentDisposalId = disposalId,
        };
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<CashVoucherDetail>("/api/cash-vouchers", V("IN", "OTHER_IN", 1_000_000m, d.Id))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<CashVoucherDetail>("/api/cash-vouchers", V("IN", "ASSET_SALE", 80_000_001m, d.Id))).Status);
        var first = await accountant.OkAsync(accountant.PostAsync<CashVoucherDetail>("/api/cash-vouchers", V("IN", "ASSET_SALE", 50_000_000m, d.Id)));
        Assert.Equal((d.Id, d.DisposalNo, eq.Id), (first.EquipmentDisposalId, first.EquipmentDisposalNo, first.EquipmentId));
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<CashVoucherDetail>("/api/cash-vouchers", V("IN", "ASSET_SALE", 30_000_001m, d.Id))).Status);
        await accountant.OkAsync(accountant.PostAsync<CashVoucherDetail>("/api/cash-vouchers", V("IN", "ASSET_SALE", 30_000_000m, d.Id)));
        Assert.Equal("DISPOSAL_SETTLED", (await accountant.PostAsync<CashVoucherDetail>("/api/cash-vouchers", V("IN", "ASSET_SALE", 1m, d.Id))).Error!.Code);
        await accountant.OkAsync(accountant.PostAsync<CashVoucherDetail>("/api/cash-vouchers", V("OUT", "OTHER_OUT", 2_000_000m, d.Id)));
        Assert.Equal("DISPOSAL_SETTLED", (await accountant.PostAsync<CashVoucherDetail>("/api/cash-vouchers", V("OUT", "OTHER_OUT", 1m, d.Id))).Error!.Code);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<CashVoucherDetail>("/api/cash-vouchers", V("OUT", "BANK_FEE", 1m, d.Id))).Status);

        d = (await admin.OkAsync(admin.GetAsync<EquipmentDetail>($"/api/equipment/{eq.Id}"))).Disposal!;
        Assert.Equal((80_000_000m, 2_000_000m, 0m, 0m), (d.Collected, d.Paid, d.ProceedsOutstanding, d.CostOutstanding));
        // a cancelled voucher no longer counts
        await accountant.OkAsync(accountant.PostAsync<CashVoucherDetail>($"/api/cash-vouchers/{first.Id}/cancel", new { reason = "Ghi nhầm" }));
        d = (await admin.OkAsync(admin.GetAsync<DisposalPrintDto>($"/api/equipment/{eq.Id}/disposal"))).Disposal;
        Assert.Equal((30_000_000m, 50_000_000m), (d.Collected, d.ProceedsOutstanding));
        Assert.Equal(4, d.Entries.Count);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<CashVoucherDetail>("/api/cash-vouchers", V("IN", "ASSET_SALE", 1m, -1))).Status);
    }

    [Fact]
    public async Task Count_differences_are_handled_line_by_line_through_the_equipment_actions()
    {
        var admin = await f.LoginAsync();
        var central = await Ops.WarehouseAsync(admin, "CENTRAL", null, "Kho thiết bị");
        var yard = await Ops.WarehouseAsync(admin, "CENTRAL", null, "Bãi máy");
        var bought = Today.AddMonths(-6);
        var elsewhere = await OwnedAsync(admin, "Máy cắt", bought, 10_000_000m, 60, central.Id);
        var missing = await OwnedAsync(admin, "Máy khoan", bought, 20_000_000m, 60, central.Id);
        var worn = await OwnedAsync(admin, "Máy hàn", bought, 5_000_000m, 60, central.Id);
        var fine = await OwnedAsync(admin, "Máy mài", bought, 3_000_000m, 60, central.Id);

        var count = await admin.OkAsync(admin.PostAsync<AssetCountDetail>("/api/asset-counts", new { warehouseId = central.Id }));
        long Line(long equipmentId) => count.Lines.Single(x => x.EquipmentId == equipmentId).Id;
        string Url(long equipmentId) => $"/api/asset-counts/{count.Id}/lines/{Line(equipmentId)}";
        await admin.OkAsync(admin.PutAsync<AssetCountDetail>(Url(elsewhere.Id), new { result = "ELSEWHERE", actualCondition = "BROKEN", note = "Ở bãi máy" }));
        await admin.OkAsync(admin.PutAsync<AssetCountDetail>(Url(missing.Id), new { result = "MISSING" }));
        await admin.OkAsync(admin.PutAsync<AssetCountDetail>(Url(worn.Id), new { result = "FOUND", actualCondition = "MAINTENANCE" }));
        count = await admin.OkAsync(admin.PutAsync<AssetCountDetail>(Url(fine.Id), new { result = "FOUND", actualCondition = "AVAILABLE" }));
        Assert.Equal("INVALID_STATUS", (await admin.PostAsync<AssetCountDetail>($"{Url(worn.Id)}/resolve", new { action = "CONDITION" })).Error!.Code);
        count = await admin.OkAsync(admin.PostAsync<AssetCountDetail>($"/api/asset-counts/{count.Id}/complete", new { conclusion = "Có chênh lệch", rowVersion = count.RowVersion }));
        Assert.Equal(3, count.Unresolved);
        Assert.Equal(3, Assert.Single((await admin.OkAsync(admin.GetAsync<PagedResult<AssetCountListItem>>($"/api/asset-counts?search={count.CountNo}"))).Items).Unresolved);

        Assert.Equal("NO_DIFFERENCE", (await admin.PostAsync<AssetCountDetail>($"{Url(fine.Id)}/resolve", new { action = "NO_ACTION", note = "x" })).Error!.Code);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<AssetCountDetail>($"{Url(elsewhere.Id)}/resolve", new { action = "TRANSFER" })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<AssetCountDetail>($"{Url(elsewhere.Id)}/resolve", new { action = "DISPOSE", note = "x" })).Status);
        count = await admin.OkAsync(admin.PostAsync<AssetCountDetail>($"{Url(elsewhere.Id)}/resolve", new { action = "TRANSFER", warehouseId = yard.Id }));
        Assert.Equal("TRANSFER", count.Lines.Single(x => x.EquipmentId == elsewhere.Id).ResolvedAction);
        var e1 = await admin.OkAsync(admin.GetAsync<EquipmentDetail>($"/api/equipment/{elsewhere.Id}"));
        Assert.Equal(((long?)yard.Id, "BROKEN"), (e1.CurrentWarehouseId, e1.Condition));
        Assert.Contains(count.CountNo, e1.Transfers[0].Note);
        Assert.Equal("ALREADY_RESOLVED", (await admin.PostAsync<AssetCountDetail>($"{Url(elsewhere.Id)}/resolve", new { action = "NO_ACTION", note = "x" })).Error!.Code);

        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<AssetCountDetail>($"{Url(missing.Id)}/resolve", new { action = "DISPOSE" })).Status);
        count = await admin.OkAsync(admin.PostAsync<AssetCountDetail>($"{Url(missing.Id)}/resolve", new { action = "DISPOSE", note = "Mất cắp, đã báo công an" }));
        var e2 = await admin.OkAsync(admin.GetAsync<EquipmentDetail>($"/api/equipment/{missing.Id}"));
        Assert.Equal(("DISPOSED", "LOSS", "1381"), (e2.Status, e2.Disposal!.Method, e2.Disposal.Entries[1].Debit));

        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<AssetCountDetail>($"{Url(worn.Id)}/resolve", new { action = "NO_ACTION" })).Status);
        count = await admin.OkAsync(admin.PostAsync<AssetCountDetail>($"{Url(worn.Id)}/resolve", new { action = "CONDITION" }));
        Assert.Equal("MAINTENANCE", (await admin.OkAsync(admin.GetAsync<EquipmentDetail>($"/api/equipment/{worn.Id}"))).Condition);
        Assert.Equal(0, count.Unresolved);
        Assert.NotNull(count.Lines.Single(x => x.EquipmentId == worn.Id).ResolvedByName);

        // without equipment rights nothing is handled
        var eng = await TestData.CreateUserAsync(f, admin, "kkx", [("SITE_ENGINEER", "COMPANY", null)]);
        var engApi = await f.LoginAsync(eng.UserName, TestData.Password);
        Assert.Equal(HttpStatusCode.Forbidden, (await engApi.PostAsync<AssetCountDetail>($"{Url(fine.Id)}/resolve", new { action = "NO_ACTION", note = "x" })).Status);
    }
}
