using System.Net;
using Conbase.Application.Contracts;
using Conbase.Application.Equipment;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>V047: asset location (warehouse), purchase / rental contract, disposal with recovery value, asset count.</summary>
[Collection("api")]
public class AssetTests(ConbaseFactory f)
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));

    private static async Task<ContractDetail> DraftContractAsync(ApiClient admin, string type, long projectId, long partnerId) =>
        await admin.OkAsync(admin.PostAsync<ContractDetail>("/api/contracts", new
        {
            contractType = type, projectId, partnerId, contractName = "Hợp đồng " + TestData.Unique("TB"), signedDate = "2025-12-01", currencyCode = "VND",
            originalValue = 1_320_000_000m, vatRate = 10m, advancePercent = 0m, retentionPercent = 0m, warrantyMonths = 12, pricingType = "LUMP_SUM",
            paymentTerms = new object[] { new { description = "Thanh toán khi giao máy", termType = "PROGRESS", percent = 100m, dueDays = 15 } },
        }));

    [Fact]
    public async Task Asset_moves_between_warehouses_and_projects_is_counted_and_disposed_with_its_recovery_value()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var central = await Ops.WarehouseAsync(admin, "CENTRAL", null, "Kho thiết bị");
        var yard = await Ops.WarehouseAsync(admin, "CENTRAL", null, "Bãi máy");
        var (s, _) = await Commercial.SupplierAsync(f, admin, "NCC máy xây dựng " + TestData.Unique("M"));
        var supply = await DraftContractAsync(admin, "SUPPLY", project.Id, s.PartnerId);
        var rental = await DraftContractAsync(admin, "EQUIPMENT_RENTAL", project.Id, s.PartnerId);
        var bought = Today.AddMonths(-12);

        // purchase contract must match the ownership
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<EquipmentDetail>("/api/equipment", new
        {
            equipmentName = "Máy xúc", equipmentType = "MACHINE", ownershipType = "OWNED", contractId = rental.Id,
        })).Status);
        var eq = await admin.OkAsync(admin.PostAsync<EquipmentDetail>("/api/equipment", new
        {
            equipmentName = "Máy xúc Hitachi ZX200", equipmentType = "MACHINE", ownershipType = "OWNED", purchaseDate = bought.ToString("yyyy-MM-dd"),
            purchaseCost = 1_200_000_000m, usefulLifeMonths = 120, residualValue = 0m, contractId = supply.Id, warehouseId = central.Id,
        }));
        Assert.Equal((central.Id, supply.Id, supply.ContractNo), (eq.CurrentWarehouseId, eq.ContractId, eq.ContractNo));
        Assert.Equal("RECEIVE", Assert.Single(eq.Transfers).TransferType);
        Assert.Equal(120_000_000m, eq.AccumulatedDepreciation); // 12 of 120 months
        Assert.Equal(1_080_000_000m, eq.BookValue);
        var bySupply = await admin.OkAsync(admin.GetAsync<PagedResult<EquipmentListItem>>($"/api/equipment?contractId={supply.Id}"));
        Assert.Equal(supply.ContractNo, Assert.Single(bySupply.Items).ContractNo);

        // warehouse → warehouse; not to the same one
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/transfer", new { warehouseId = central.Id })).Status);
        eq = await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/transfer", new { warehouseId = yard.Id, note = "Chuyển ra bãi" }));
        Assert.Equal(("TRANSFER", (long?)central.Id, yard.Id), (eq.Transfers[0].TransferType, eq.Transfers[0].FromWarehouseId, eq.Transfers[0].ToWarehouseId));
        Assert.Contains((await admin.OkAsync(admin.GetAsync<PagedResult<EquipmentListItem>>($"/api/equipment?warehouseId={yard.Id}"))).Items, x => x.Id == eq.Id);

        // to a project (leaves the warehouse) and back into a warehouse
        eq = await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/assign", new { projectId = project.Id, fromDate = Today.ToString("yyyy-MM-dd") }));
        Assert.Equal((project.Id, (long?)null), (eq.CurrentProjectId, eq.CurrentWarehouseId));
        Assert.Equal("EQUIPMENT_IN_USE", (await admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/transfer", new { warehouseId = central.Id })).Error!.Code);
        eq = await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/return", new { toDate = Today.ToString("yyyy-MM-dd"), warehouseId = central.Id }));
        Assert.Equal(((long?)null, (long?)central.Id), (eq.CurrentProjectId, eq.CurrentWarehouseId));
        Assert.Equal(("RETURN", project.ProjectCode), (eq.Transfers[0].TransferType, eq.Transfers[0].FromProjectCode));

        // count of the central warehouse: frozen list, results, completion changes no asset
        Assert.Equal("NO_ASSETS", (await admin.PostAsync<AssetCountDetail>("/api/asset-counts", new { warehouseId = yard.Id })).Error!.Code);
        var count = await admin.OkAsync(admin.PostAsync<AssetCountDetail>("/api/asset-counts", new { warehouseId = central.Id, members = "Ông A – Thủ kho; Bà B – Kế toán" }));
        Assert.StartsWith("KKTS", count.CountNo);
        var line = Assert.Single(count.Lines);
        Assert.Equal((eq.Id, (long?)central.Id, "AVAILABLE"), (line.EquipmentId, line.ExpectedWarehouseId, line.ExpectedCondition));
        Assert.Equal("COUNT_INCOMPLETE", (await admin.PostAsync<AssetCountDetail>($"/api/asset-counts/{count.Id}/complete", new { rowVersion = count.RowVersion })).Error!.Code);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsync<AssetCountDetail>($"/api/asset-counts/{count.Id}/lines/{line.Id}", new { result = "ELSEWHERE" })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsync<AssetCountDetail>($"/api/asset-counts/{count.Id}/lines/{line.Id}", new { result = "MISSING", actualCondition = "BROKEN" })).Status);
        count = await admin.OkAsync(admin.PutAsync<AssetCountDetail>($"/api/asset-counts/{count.Id}/lines/{line.Id}", new { result = "FOUND", actualCondition = "BROKEN", note = "Gãy gầu" }));
        Assert.Equal((1, 1, 0), (count.Checked, count.ConditionChanged, count.Missing));
        count = await admin.OkAsync(admin.PostAsync<AssetCountDetail>($"/api/asset-counts/{count.Id}/complete", new { conclusion = "Đề nghị sửa chữa gầu", rowVersion = count.RowVersion }));
        Assert.Equal("COMPLETED", count.Status);
        Assert.Equal("INVALID_STATUS", (await admin.PutAsync<AssetCountDetail>($"/api/asset-counts/{count.Id}/lines/{line.Id}", new { result = "MISSING" })).Error!.Code);
        Assert.Equal("AVAILABLE", (await admin.OkAsync(admin.GetAsync<EquipmentDetail>($"/api/equipment/{eq.Id}"))).Condition);
        var listed = await admin.OkAsync(admin.GetAsync<PagedResult<AssetCountListItem>>($"/api/asset-counts?search={count.CountNo}"));
        Assert.Equal((1, 1, 1), (Assert.Single(listed.Items).Lines, listed.Items[0].Checked, listed.Items[0].ConditionChanged));

        // disposal: sale needs a buyer, no future date; book value frozen at the disposal date, gain = proceeds − cost − book value
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/dispose", new { reason = "Bán", method = "SALE", proceeds = 1m })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/dispose", new
        {
            reason = "Bán", method = "SALE", buyerPartnerId = s.PartnerId, disposalDate = Today.AddDays(1).ToString("yyyy-MM-dd"),
        })).Status);
        eq = await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/dispose", new
        {
            reason = "Máy cũ, chi phí sửa chữa cao", method = "SALE", buyerPartnerId = s.PartnerId, proceeds = 1_100_000_000m, disposalCost = 10_000_000m,
            members = "Giám đốc, Kế toán trưởng, Trưởng phòng thiết bị",
        }));
        Assert.Equal(("DISPOSED", (long?)null), (eq.Status, eq.CurrentWarehouseId));
        var d = eq.Disposal!;
        Assert.StartsWith("TLTS", d.DisposalNo);
        Assert.Equal((1_200_000_000m, 120_000_000m, 1_080_000_000m, 10_000_000m), (d.OriginalCost, d.AccumulatedDepreciation, d.BookValue, d.GainLoss));
        var print = await admin.OkAsync(admin.GetAsync<DisposalPrintDto>($"/api/equipment/{eq.Id}/disposal"));
        Assert.Equal((d.DisposalNo, supply.ContractNo), (print.Disposal.DisposalNo, print.ContractNo));
        Assert.Equal("EQUIPMENT_DISPOSED", (await admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/dispose", new { reason = "x" })).Error!.Code);

        // rented: only back to the owner, no recovery value; old clients sending only a reason still work
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<EquipmentDetail>("/api/equipment", new
        {
            equipmentName = "Cẩu thuê", equipmentType = "MACHINE", ownershipType = "RENTED", ownerPartnerId = s.PartnerId, contractId = supply.Id,
        })).Status);
        var rented = await admin.OkAsync(admin.PostAsync<EquipmentDetail>("/api/equipment", new
        {
            equipmentName = "Cẩu tháp thuê", equipmentType = "MACHINE", ownershipType = "RENTED", ownerPartnerId = s.PartnerId, contractId = rental.Id,
        }));
        Assert.Equal((0m, 0m), (rented.AccumulatedDepreciation, rented.BookValue));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<EquipmentDetail>($"/api/equipment/{rented.Id}/dispose", new { reason = "Trả", method = "SALE", buyerPartnerId = s.PartnerId })).Status);
        rented = await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{rented.Id}/dispose", new { reason = "Hết hạn thuê" }));
        Assert.Equal(("RETURN_OWNER", 0m, 0m), (rented.Disposal!.Method, rented.Disposal.Proceeds, rented.Disposal.GainLoss));

        // a role without equipment rights cannot count or transfer
        var engUser = await TestData.CreateUserAsync(f, admin, "kskk", [("SITE_ENGINEER", "PROJECT", project.Id)]);
        var eng = await f.LoginAsync(engUser.UserName, TestData.Password);
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.PostAsync<AssetCountDetail>("/api/asset-counts", new { projectId = project.Id })).Status);
        await eng.OkAsync(eng.GetAsync<AssetCountDetail>($"/api/asset-counts/{count.Id}"));
    }
}
