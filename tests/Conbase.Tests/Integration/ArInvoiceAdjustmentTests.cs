using System.Net;
using Conbase.Application.Finance;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// Sales invoices with lines, adjustment and replacement invoices, and the output VAT register: header amounts come from the lines (VAT computed per
/// rate); an adjustment moves the receivable and revenue of another sale by its signed amount and never takes the invoice below zero nor its
/// receivable below what was received; a replacement retires the original (REPLACED) and re-bills; the register lists what is posted, by rate.
/// </summary>
[Collection("api")]
public class ArInvoiceAdjustmentTests(ConbaseFactory f)
{
    private const string Url = "/api/ar-invoices";
    private static readonly string Today = DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd");

    private static object Line(string desc, decimal amount, string rate, decimal? qty = null, decimal? price = null, decimal? vat = null) =>
        new { description = desc, uomName = qty is null ? null : "m3", quantity = qty, unitPrice = price, amount, vatRateCode = rate, vatAmount = vat };

    private static object Body(long projectId, long partnerId, string no, object[]? lines, decimal subtotal = 0m, decimal vat = 0m, string? reason = null,
        long? contractId = null, long? claimId = null, string? rowVersion = null) =>
        new { projectId, partnerId, contractId, paymentClaimId = claimId, invoiceSeries = "1C26TLL", invoiceNo = no, invoiceDate = Today, subtotalAmount = subtotal,
            vatAmount = vat, description = "Bán vật tư thừa", lines, adjustmentReason = reason, agreementRef = reason is null ? null : "BB-01", rowVersion };

    [Fact]
    public async Task Lines_make_the_header_and_the_vat_register_groups_posted_invoices_by_rate()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var accountant = await Fin.AccountantAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var customer = await TestData.CreateInvestorAsync(admin);

        // quantity × price must match the amount; an unknown rate is refused; KHAC needs VAT ≤ amount
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<ArInvoiceDetail>(Url, Body(project.Id, customer.Id, TestData.Unique("L"),
            [Line("Cát vàng", 1_000_000m, "10", 10m, 99_000m)]))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<ArInvoiceDetail>(Url, Body(project.Id, customer.Id, TestData.Unique("L"),
            [Line("Cát vàng", 1_000_000m, "7")]))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<ArInvoiceDetail>(Url, Body(project.Id, customer.Id, TestData.Unique("L"),
            [Line("Cát vàng", 1_000_000m, "KHAC", vat: 1_000_001m)]))).Status);

        // 10 % (VAT computed, client VAT ignored), 8 %, KCT, KHAC (typed VAT) and a discount line
        var inv = await accountant.OkAsync(accountant.PostAsync<ArInvoiceDetail>(Url, Body(project.Id, customer.Id, TestData.Unique("L"), [
            Line("Cát vàng", 3_333_333m, "10", 10m, 333_333.3m, vat: 1m), Line("Đá 1x2", 2_000_000m, "8"), Line("Dịch vụ đào tạo", 500_000m, "KCT"),
            Line("Phí khác", 100_000m, "KHAC", vat: 7_000m), Line("Chiết khấu thương mại", -200_000m, "10"),
        ], 1m, 1m)));
        Assert.Equal((5, 5_733_333m, 333_333m + 160_000m + 0m + 7_000m - 20_000m), (inv.Lines.Count, inv.SubtotalAmount, inv.VatAmount));
        Assert.Equal(["10", "8", "KCT", "KHAC", "10"], inv.Lines.Select(l => l.VatRateCode));
        Assert.Equal((10m, 333_333.3m, "m3"), (inv.Lines[0].Quantity!.Value, inv.Lines[0].UnitPrice!.Value, inv.Lines[0].UomName!));
        Assert.Equal("ORIGINAL", inv.InvoiceKind);
        inv = await accountant.OkAsync(accountant.PostAsync<ArInvoiceDetail>($"{Url}/{inv.Id}/post", null));
        var receivable = await accountant.OkAsync(accountant.GetAsync<ReceivableDetail>($"/api/receivables/{inv.ReceivableId}"));
        Assert.Equal(inv.TotalAmount, receivable.Amount);

        // an invoice entered without lines gets one line with the rate its amounts match
        var plain = await accountant.OkAsync(accountant.PostAsync<ArInvoiceDetail>(Url, Body(project.Id, customer.Id, TestData.Unique("L"), null, 1_000_000m, 80_000m)));
        Assert.Equal(("8", 1_000_000m, 80_000m, "Bán vật tư thừa"), (plain.Lines.Single().VatRateCode, plain.Lines[0].Amount, plain.Lines[0].VatAmount, plain.Lines[0].Description));
        var odd = await accountant.OkAsync(accountant.PostAsync<ArInvoiceDetail>(Url, Body(project.Id, customer.Id, TestData.Unique("L"), null, 1_000_000m, 77_000m)));
        Assert.Equal("KHAC", odd.Lines.Single().VatRateCode);
        // editing a draft replaces its lines
        plain = await accountant.OkAsync(accountant.PutAsync<ArInvoiceDetail>($"{Url}/{plain.Id}", Body(project.Id, customer.Id, plain.InvoiceNo,
            [Line("Thép", 1_000_000m, "10"), Line("Xi măng", 500_000m, "5")], rowVersion: plain.RowVersion)));
        Assert.Equal((2, 1_500_000m, 125_000m), (plain.Lines.Count, plain.SubtotalAmount, plain.VatAmount));
        plain = await accountant.OkAsync(accountant.PostAsync<ArInvoiceDetail>($"{Url}/{plain.Id}/post", null));

        // ---- register: only posted invoices (the KHAC draft is left out), grouped KCT, …, 5, 8, 10, KHAC
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.GetAsync<ArVatRegister>($"{Url}/vat-register?from={Today}")).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.GetAsync<ArVatRegister>($"{Url}/vat-register?from=2025-01-01&to={Today}")).Status);
        var reg = await accountant.OkAsync(accountant.GetAsync<ArVatRegister>($"{Url}/vat-register?from={Today}&to={Today}&projectId={project.Id}"));
        Assert.Equal(["KCT", "5", "8", "10", "KHAC"], reg.Groups.Select(g => g.VatRateCode));
        Assert.Equal((2, inv.SubtotalAmount + plain.SubtotalAmount, inv.VatAmount + plain.VatAmount), (reg.Invoices, reg.Amount, reg.VatAmount));
        var ten = reg.Groups.Single(g => g.VatRateCode == "10");
        Assert.Equal((2, 3_133_333m + 1_000_000m, 313_333m + 100_000m), (ten.Rows.Count, ten.Amount, ten.VatAmount));
        Assert.DoesNotContain(reg.Groups.SelectMany(g => g.Rows), r => r.InvoiceId == odd.Id);
    }

    [Fact]
    public async Task Adjustments_of_another_sale_move_its_receivable_and_revenue_and_never_go_below_zero_or_below_what_was_received()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var accountant = await Fin.AccountantAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var customer = await TestData.CreateInvestorAsync(admin);
        var revenue0 = (await Procurement.SummaryAsync(admin, project.Id)).IncurredRevenue;

        var orig = await accountant.OkAsync(accountant.PostAsync<ArInvoiceDetail>(Url, Body(project.Id, customer.Id, TestData.Unique("G"),
            [Line("Thép D16", 10_000_000m, "10")])));
        // a draft cannot be adjusted
        Assert.Equal("ORIGINAL_NOT_POSTED", (await accountant.PostAsync<ArInvoiceDetail>($"{Url}/{orig.Id}/adjustments", Body(0, 0, TestData.Unique("G"),
            [Line("Giảm giá", -1_000_000m, "10")], reason: "Giảm giá"))).Error!.Code);
        orig = await accountant.OkAsync(accountant.PostAsync<ArInvoiceDetail>($"{Url}/{orig.Id}/post", null));
        var rid = orig.ReceivableId!.Value;

        // a reason is required; more than the invoice cannot be taken off
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<ArInvoiceDetail>($"{Url}/{orig.Id}/adjustments", Body(0, 0, TestData.Unique("G"),
            [Line("Giảm giá", -1_000_000m, "10")]))).Status);
        Assert.Equal("ADJUSTMENT_BELOW_ZERO", (await accountant.PostAsync<ArInvoiceDetail>($"{Url}/{orig.Id}/adjustments", Body(0, 0, TestData.Unique("G"),
            [Line("Giảm giá", -10_000_001m, "10")], reason: "Giảm giá"))).Error!.Code);

        // ---- decrease 2 m (+VAT): the original receivable falls to 8.8 m, revenue −2 m; customer / project are taken from the original whatever is sent
        var dec = await accountant.OkAsync(accountant.PostAsync<ArInvoiceDetail>($"{Url}/{orig.Id}/adjustments", Body(999_999, 999_999, TestData.Unique("G"),
            [Line("Giảm giá do giao thiếu", -2_000_000m, "10")], reason: "Giao thiếu 2 tấn")));
        Assert.Equal(("ADJUSTMENT", orig.Id, -2_000_000m, -200_000m, project.Id, customer.Id, orig.InvoiceNo),
            (dec.InvoiceKind, dec.OriginalInvoiceId!.Value, dec.SubtotalAmount, dec.VatAmount, dec.ProjectId, dec.PartnerId, dec.OriginalNo!));
        dec = await accountant.OkAsync(accountant.PostAsync<ArInvoiceDetail>($"{Url}/{dec.Id}/post", null));
        Assert.Null(dec.ReceivableId);
        Assert.Equal((8_800_000m, "OPEN"), await ReceivableAsync(accountant, rid));
        Assert.Equal(revenue0 + 8_000_000m, (await Procurement.SummaryAsync(admin, project.Id)).IncurredRevenue);
        orig = await accountant.OkAsync(accountant.GetAsync<ArInvoiceDetail>($"{Url}/{orig.Id}"));
        Assert.Equal((dec.Id, "ADJUSTMENT", "POSTED"), orig.Related.Select(r => (r.Id, r.InvoiceKind, r.Status)).Single());

        // ---- an adjustment of an adjustment, a cancel of the original or a replacement are refused while adjustments are posted
        Assert.Equal("ORIGINAL_IS_ADJUSTMENT", (await accountant.PostAsync<ArInvoiceDetail>($"{Url}/{dec.Id}/adjustments", Body(0, 0, TestData.Unique("G"),
            [Line("x", 1_000m, "10")], reason: "x"))).Error!.Code);
        Assert.Equal("HAS_ADJUSTMENTS", (await accountant.PostAsync<ArInvoiceDetail>($"{Url}/{orig.Id}/cancel", new { reason = "Sai" })).Error!.Code);
        Assert.Equal("HAS_ADJUSTMENTS", (await accountant.PostAsync<ArInvoiceDetail>($"{Url}/{orig.Id}/replacements", Body(0, 0, TestData.Unique("G"),
            [Line("Thép D16", 8_000_000m, "10")], reason: "Sai đơn giá"))).Error!.Code);

        // ---- 8 m received: a further decrease below what was received is refused, at posting
        var bank = await Fin.BankAsync(admin, 0m);
        await accountant.OkAsync(accountant.PostAsync<ReceivableDetail>($"/api/receivables/{rid}/receipts", new
        {
            bankAccountId = bank.Id, amount = 8_000_000m, reference = TestData.Unique("CT"),
        }));
        var dec2 = await accountant.OkAsync(accountant.PostAsync<ArInvoiceDetail>($"{Url}/{orig.Id}/adjustments", Body(0, 0, TestData.Unique("G"),
            [Line("Giảm giá thêm", -1_000_000m, "10")], reason: "Chiết khấu")));
        Assert.Equal("RECEIVABLE_BELOW_RECEIVED", (await accountant.PostAsync<ArInvoiceDetail>($"{Url}/{dec2.Id}/post", null)).Error!.Code);
        Assert.Equal((8_800_000m, "PARTIALLY_RECEIVED"), await ReceivableAsync(accountant, rid));
        // down to exactly what was received: fully received
        dec2 = await accountant.OkAsync(accountant.PutAsync<ArInvoiceDetail>($"{Url}/{dec2.Id}", Body(0, 0, dec2.InvoiceNo,
            [Line("Giảm giá thêm", -727_273m, "10")], reason: "Chiết khấu", rowVersion: dec2.RowVersion)));
        Assert.Equal(-800_000m, dec2.TotalAmount);
        dec2 = await accountant.OkAsync(accountant.PostAsync<ArInvoiceDetail>($"{Url}/{dec2.Id}/post", null));
        Assert.Equal((8_000_000m, "RECEIVED"), await ReceivableAsync(accountant, rid));

        // ---- increase: a new receivable for the difference and the revenue back up
        var inc = await accountant.OkAsync(accountant.PostAsync<ArInvoiceDetail>($"{Url}/{orig.Id}/adjustments", Body(0, 0, TestData.Unique("G"),
            [Line("Giao bổ sung 1 tấn", 1_500_000m, "10")], reason: "Giao bổ sung")));
        inc = await accountant.OkAsync(accountant.PostAsync<ArInvoiceDetail>($"{Url}/{inc.Id}/post", null));
        Assert.NotNull(inc.ReceivableId);
        Assert.Equal((1_650_000m, "OPEN"), await ReceivableAsync(accountant, inc.ReceivableId!.Value));
        Assert.Equal(revenue0 + 10_000_000m - 2_000_000m - 727_273m + 1_500_000m, (await Procurement.SummaryAsync(admin, project.Id)).IncurredRevenue);

        // ---- cancelling the posted increase cancels its receivable and reverses its revenue
        inc = await accountant.OkAsync(accountant.PostAsync<ArInvoiceDetail>($"{Url}/{inc.Id}/cancel", new { reason = "Khách không nhận thêm" }));
        Assert.Equal(("CANCELLED", "CANCELLED"), (inc.Status, inc.ReceivableStatus));
        // cancelling the first decrease gives the 2.2 m back to the original receivable
        await accountant.OkAsync(accountant.PostAsync<ArInvoiceDetail>($"{Url}/{dec.Id}/cancel", new { reason = "Đã giao đủ" }));
        Assert.Equal((10_200_000m, "PARTIALLY_RECEIVED"), await ReceivableAsync(accountant, rid));
        Assert.Equal(revenue0 + 10_000_000m - 727_273m, (await Procurement.SummaryAsync(admin, project.Id)).IncurredRevenue);

        // the register lists the posted decrease with its sign and the original's number
        var reg = await accountant.OkAsync(accountant.GetAsync<ArVatRegister>($"{Url}/vat-register?from={Today}&to={Today}&projectId={project.Id}"));
        var rows = reg.Groups.Single().Rows;
        Assert.Equal([(orig.Id, 10_000_000m, (string?)null), (dec2.Id, -727_273m, orig.InvoiceNo)], rows.OrderBy(r => r.InvoiceId).Select(r => (r.InvoiceId, r.Amount, r.OriginalNo)));
    }

    [Fact]
    public async Task A_replacement_retires_the_original_and_rebills_once_and_contract_caps_count_only_the_replacement()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var accountant = await Fin.AccountantAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var customer = await TestData.CreateInvestorAsync(admin);
        var revenue0 = (await Procurement.SummaryAsync(admin, project.Id)).IncurredRevenue;

        // ---- another sale replaced before any receipt
        var orig = await accountant.OkAsync(accountant.PostAsync<ArInvoiceDetail>(Url, Body(project.Id, customer.Id, TestData.Unique("R"),
            [Line("Gạch", 4_000_000m, "10")])));
        orig = await accountant.OkAsync(accountant.PostAsync<ArInvoiceDetail>($"{Url}/{orig.Id}/post", null));
        var rep = await accountant.OkAsync(accountant.PostAsync<ArInvoiceDetail>($"{Url}/{orig.Id}/replacements", Body(0, 0, TestData.Unique("R"),
            [Line("Gạch", 4_500_000m, "8")], reason: "Sai thuế suất")));
        Assert.Equal(("REPLACEMENT", "DRAFT"), (rep.InvoiceKind, rep.Status));
        // one open replacement per invoice; a replacement is not an adjustment (positive amounts)
        Assert.Equal("REPLACEMENT_EXISTS", (await accountant.PostAsync<ArInvoiceDetail>($"{Url}/{orig.Id}/replacements", Body(0, 0, TestData.Unique("R"),
            [Line("Gạch", 1m, "8")], reason: "x"))).Error!.Code);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PutAsync<ArInvoiceDetail>($"{Url}/{rep.Id}", Body(0, 0, rep.InvoiceNo,
            [Line("Gạch", -1m, "8")], reason: "x", rowVersion: rep.RowVersion))).Status);
        rep = await accountant.OkAsync(accountant.PostAsync<ArInvoiceDetail>($"{Url}/{rep.Id}/post", null));
        orig = await accountant.OkAsync(accountant.GetAsync<ArInvoiceDetail>($"{Url}/{orig.Id}"));
        Assert.Equal(("REPLACED", "CANCELLED", "POSTED"), (orig.Status, orig.ReceivableStatus, rep.Status));
        Assert.Equal((4_860_000m, "OPEN"), await ReceivableAsync(accountant, rep.ReceivableId!.Value));
        Assert.Equal(revenue0 + 4_500_000m, (await Procurement.SummaryAsync(admin, project.Id)).IncurredRevenue);
        // a replaced invoice cannot be cancelled, adjusted or replaced again; a posted replacement cannot be cancelled
        Assert.Equal("INVALID_STATUS", (await accountant.PostAsync<ArInvoiceDetail>($"{Url}/{orig.Id}/cancel", new { reason = "x" })).Error!.Code);
        Assert.Equal("ORIGINAL_NOT_POSTED", (await accountant.PostAsync<ArInvoiceDetail>($"{Url}/{orig.Id}/adjustments", Body(0, 0, TestData.Unique("R"),
            [Line("x", 1_000m, "8")], reason: "x"))).Error!.Code);
        Assert.Equal("INVALID_STATUS", (await accountant.PostAsync<ArInvoiceDetail>($"{Url}/{rep.Id}/cancel", new { reason = "x" })).Error!.Code);
        var list = await accountant.OkAsync(accountant.GetAsync<PagedResult<ArInvoiceListItem>>($"{Url}?projectId={project.Id}&status=REPLACED"));
        Assert.Equal(orig.Id, list.Items.Single().Id);

        // ---- money received: the replacement is refused at posting and nothing changes
        var sale = await accountant.OkAsync(accountant.PostAsync<ArInvoiceDetail>(Url, Body(project.Id, customer.Id, TestData.Unique("R"),
            [Line("Cát", 1_000_000m, "10")])));
        sale = await accountant.OkAsync(accountant.PostAsync<ArInvoiceDetail>($"{Url}/{sale.Id}/post", null));
        var bank = await Fin.BankAsync(admin, 0m);
        await accountant.OkAsync(accountant.PostAsync<ReceivableDetail>($"/api/receivables/{sale.ReceivableId}/receipts", new
        {
            bankAccountId = bank.Id, amount = 100_000m, reference = TestData.Unique("CT"),
        }));
        var rep2 = await accountant.OkAsync(accountant.PostAsync<ArInvoiceDetail>($"{Url}/{sale.Id}/replacements", Body(0, 0, TestData.Unique("R"),
            [Line("Cát", 900_000m, "10")], reason: "Sai số lượng")));
        Assert.Equal("RECEIVABLE_IN_USE", (await accountant.PostAsync<ArInvoiceDetail>($"{Url}/{rep2.Id}/post", null)).Error!.Code);
        Assert.Equal("POSTED", (await accountant.OkAsync(accountant.GetAsync<ArInvoiceDetail>($"{Url}/{sale.Id}"))).Status);
        // the draft replacement can be dropped, freeing the invoice for an adjustment
        await accountant.OkAsync(accountant.PostAsync<ArInvoiceDetail>($"{Url}/{rep2.Id}/cancel", new { reason = "Dùng điều chỉnh" }));

        // ---- contract invoice: the original's amount does not count against the contract once replaced
        var boq = await Procurement.ApprovedBoqAsync(admin, director, project.Id);
        var a2 = boq.Items.Single(i => i.ItemNo == "A.2");
        var contract = await Fin.ContractAsync(admin, director, "INVESTOR", project.Id, project.InvestorPartnerId, [(a2.Id, 10m, 1_000_000m)], 10m, 0m, 0m);
        var full = await accountant.OkAsync(accountant.PostAsync<ArInvoiceDetail>(Url, Body(project.Id, project.InvestorPartnerId, TestData.Unique("R"),
            [Line("Khối lượng hoàn thành", 10_000_000m, "10")], contractId: contract.Id)));
        full = await accountant.OkAsync(accountant.PostAsync<ArInvoiceDetail>($"{Url}/{full.Id}/post", null));
        // a decrease of a contract invoice makes room again; it creates no receivable
        var cdec = await accountant.OkAsync(accountant.PostAsync<ArInvoiceDetail>($"{Url}/{full.Id}/adjustments", Body(0, 0, TestData.Unique("R"),
            [Line("Giảm khối lượng", -1_000_000m, "10")], reason: "Đo lại khối lượng")));
        cdec = await accountant.OkAsync(accountant.PostAsync<ArInvoiceDetail>($"{Url}/{cdec.Id}/post", null));
        Assert.Null(cdec.ReceivableId);
        // the detail counts the other posted invoices of the contract: the 10 m invoice
        Assert.Equal(10_000_000m, cdec.ContractInvoiced);
        // increasing above the contract value is refused
        Assert.Equal("INVOICE_EXCEEDS_CONTRACT", (await accountant.PostAsync<ArInvoiceDetail>($"{Url}/{full.Id}/adjustments", Body(0, 0, TestData.Unique("R"),
            [Line("Tăng", 1_000_001m, "10")], reason: "Tăng"))).Error!.Code);
        await accountant.OkAsync(accountant.PostAsync<ArInvoiceDetail>($"{Url}/{cdec.Id}/cancel", new { reason = "Khối lượng đúng" }));
        // replacing the full invoice with the same 10 m passes: the original is not counted twice
        var crep = await accountant.OkAsync(accountant.PostAsync<ArInvoiceDetail>($"{Url}/{full.Id}/replacements", Body(0, 0, TestData.Unique("R"),
            [Line("Khối lượng hoàn thành (ghi đúng tên công trình)", 10_000_000m, "10")], reason: "Sai tên công trình")));
        crep = await accountant.OkAsync(accountant.PostAsync<ArInvoiceDetail>($"{Url}/{crep.Id}/post", null));
        Assert.Equal((contract.Id, "POSTED", 0m), (crep.ContractId!.Value, crep.Status, crep.ContractInvoiced!.Value));
        Assert.Equal("REPLACED", (await accountant.OkAsync(accountant.GetAsync<ArInvoiceDetail>($"{Url}/{full.Id}"))).Status);
    }

    private static async Task<(decimal Amount, string Status)> ReceivableAsync(ApiClient c, long id)
    {
        var r = await c.OkAsync(c.GetAsync<ReceivableDetail>($"/api/receivables/{id}"));
        return (r.Amount, r.Status);
    }
}
