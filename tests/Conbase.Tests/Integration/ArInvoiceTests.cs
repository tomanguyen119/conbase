using System.Net;
using Conbase.Application.Finance;
using Conbase.Application.Partners;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// Sales invoices: an invoice for an investor contract never creates a second receivable and never bills more than the claim / contract (also under
/// concurrent posting); another sale creates its receivable and revenue, reversed on cancellation until money is received; numbers are never reused.
/// </summary>
[Collection("api")]
public class ArInvoiceTests(ConbaseFactory f)
{
    private const string Url = "/api/ar-invoices";
    private static readonly string Today = Conbase.Infrastructure.Services.SystemClock.BusinessDate(DateTime.UtcNow).ToString("yyyy-MM-dd");

    private static object Invoice(long projectId, long partnerId, long? contractId, long? claimId, string no, decimal subtotal, decimal vat,
        string series = "C26TAA", string? rowVersion = null) =>
        new { projectId, partnerId, contractId, paymentClaimId = claimId, invoiceSeries = series, invoiceNo = no, invoiceDate = Today, subtotalAmount = subtotal,
            vatAmount = vat, dueDate = (string?)null, description = "Hóa đơn GTGT", rowVersion };

    [Fact]
    public async Task Contract_invoices_create_no_receivable_and_cannot_exceed_the_claim_or_contract_even_when_posted_together()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var accountant = await Fin.AccountantAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var boq = await Procurement.ApprovedBoqAsync(admin, director, project.Id);
        var a2 = boq.Items.Single(i => i.ItemNo == "A.2");
        var contract = await Fin.ContractAsync(admin, director, "INVESTOR", project.Id, project.InvestorPartnerId, [(a2.Id, 20m, 1_500_000m)], 10m, 0m, 0m);
        var acc = await Fin.ApprovedAcceptanceAsync(admin, director, "INVESTOR", project.Id, contract.Id, a2.Id, 20m);
        var claim = await admin.OkAsync(admin.PostAsync<ClaimDetail>("/api/payment-claims", new { contractId = contract.Id, acceptanceIds = new[] { acc.Id } }));

        // a draft claim cannot be invoiced yet
        Assert.Equal("CLAIM_NOT_SUBMITTED", (await accountant.PostAsync<ArInvoiceDetail>(Url,
            Invoice(project.Id, project.InvestorPartnerId, contract.Id, claim.Id, TestData.Unique("HD"), 1_000_000m, 100_000m))).Error!.Code);
        claim = await admin.OkAsync(admin.PostAsync<ClaimDetail>($"/api/payment-claims/{claim.Id}/submit", null));
        await Commercial.ApproveAsync(director, claim.WorkflowInstanceId!.Value);
        claim = await accountant.OkAsync(accountant.PostAsync<ClaimDetail>($"/api/payment-claims/{claim.Id}/certify", new { certifiedAmount = 33_000_000m }));
        Assert.Equal(30_000_000m, claim.GrossAmount);

        var due = await accountant.OkAsync(accountant.GetAsync<IReadOnlyList<UninvoicedClaim>>($"{Url}/uninvoiced-claims?projectId={project.Id}"));
        Assert.Equal((claim.Id, 30_000_000m, 0m, 10m), due.Select(x => (x.ClaimId, x.Remaining, x.InvoicedSubtotal, x.VatRate)).Single());
        var receivablesBefore = (await accountant.OkAsync(accountant.GetAsync<PagedResult<ReceivableListItem>>($"/api/receivables?contractId={contract.Id}"))).Total;

        // ---- validation: wrong customer, a supplier, future date, VAT above the amount, claim without contract
        var supplier = await admin.OkAsync(admin.PostAsync<PartnerDetail>("/api/partners", new
        {
            partnerName = "NCC " + TestData.Unique("N"), partnerType = "ORGANIZATION", isSupplier = true, status = "ACTIVE",
        }));
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<ArInvoiceDetail>(Url,
            Invoice(project.Id, supplier.Id, null, null, TestData.Unique("HD"), 1_000_000m, 0m))).Status);
        var otherCustomer = await TestData.CreateInvestorAsync(admin);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<ArInvoiceDetail>(Url,
            Invoice(project.Id, otherCustomer.Id, contract.Id, null, TestData.Unique("HD"), 1_000_000m, 0m))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<ArInvoiceDetail>(Url, new
        {
            projectId = project.Id, partnerId = project.InvestorPartnerId, invoiceNo = TestData.Unique("HD"),
            invoiceDate = Conbase.Infrastructure.Services.SystemClock.BusinessDate(DateTime.UtcNow).AddDays(1).ToString("yyyy-MM-dd"), subtotalAmount = 1_000_000m, vatAmount = 0m,
        })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<ArInvoiceDetail>(Url,
            Invoice(project.Id, project.InvestorPartnerId, null, null, TestData.Unique("HD"), 1_000_000m, 1_000_001m))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<ArInvoiceDetail>(Url,
            Invoice(project.Id, project.InvestorPartnerId, null, claim.Id, TestData.Unique("HD"), 1_000_000m, 0m))).Status);

        // ---- first invoice: 20 of the 30 million of work, posted: no new receivable, no revenue posting (acceptance already recognised it)
        var revenueBefore = (await Procurement.SummaryAsync(admin, project.Id)).IncurredRevenue;
        var no1 = TestData.Unique("HD");
        var inv1 = await accountant.OkAsync(accountant.PostAsync<ArInvoiceDetail>(Url,
            Invoice(project.Id, project.InvestorPartnerId, contract.Id, claim.Id, no1, 20_000_000m, 2_000_000m)));
        Assert.Equal(("DRAFT", 22_000_000m, true, 30_000_000m, 0m), (inv1.Status, inv1.TotalAmount, inv1.CanManage, inv1.ClaimGross!.Value, inv1.ClaimInvoiced!.Value));
        // stale row version
        Assert.Equal(HttpStatusCode.Conflict, (await accountant.PutAsync<ArInvoiceDetail>($"{Url}/{inv1.Id}",
            Invoice(project.Id, project.InvestorPartnerId, contract.Id, claim.Id, no1, 20_000_000m, 2_000_000m, rowVersion: "AAAAAAAAB9E="))).Status);
        inv1 = await accountant.OkAsync(accountant.PostAsync<ArInvoiceDetail>($"{Url}/{inv1.Id}/post", null));
        Assert.Equal("POSTED", inv1.Status);
        Assert.Null(inv1.ReceivableId);
        Assert.Equal(receivablesBefore, (await accountant.OkAsync(accountant.GetAsync<PagedResult<ReceivableListItem>>($"/api/receivables?contractId={contract.Id}"))).Total);
        Assert.Equal(revenueBefore, (await Procurement.SummaryAsync(admin, project.Id)).IncurredRevenue);
        Assert.Equal("INVALID_STATUS", (await accountant.PutAsync<ArInvoiceDetail>($"{Url}/{inv1.Id}",
            Invoice(project.Id, project.InvestorPartnerId, contract.Id, claim.Id, no1, 1_000_000m, 0m, rowVersion: inv1.RowVersion))).Error!.Code);

        // ---- caps: claim (30 m of work) and contract (30 m before VAT)
        Assert.Equal("INVOICE_EXCEEDS_CLAIM", (await accountant.PostAsync<ArInvoiceDetail>(Url,
            Invoice(project.Id, project.InvestorPartnerId, contract.Id, claim.Id, TestData.Unique("HD"), 10_000_001m, 0m))).Error!.Code);
        Assert.Equal("INVOICE_EXCEEDS_CONTRACT", (await accountant.PostAsync<ArInvoiceDetail>(Url,
            Invoice(project.Id, project.InvestorPartnerId, contract.Id, null, TestData.Unique("HD"), 10_000_001m, 0m))).Error!.Code);
        // the same number again – also after cancellation – is refused
        Assert.Equal("DUPLICATE_INVOICE", (await accountant.PostAsync<ArInvoiceDetail>(Url,
            Invoice(project.Id, project.InvestorPartnerId, null, null, no1, 1_000_000m, 0m))).Error!.Code);

        // ---- two drafts for the remaining 10 m each, posted at the same time: only one passes
        var d1 = await accountant.OkAsync(accountant.PostAsync<ArInvoiceDetail>(Url,
            Invoice(project.Id, project.InvestorPartnerId, contract.Id, claim.Id, TestData.Unique("HD"), 10_000_000m, 1_000_000m)));
        var d2 = await accountant.OkAsync(accountant.PostAsync<ArInvoiceDetail>(Url,
            Invoice(project.Id, project.InvestorPartnerId, contract.Id, claim.Id, TestData.Unique("HD"), 10_000_000m, 1_000_000m)));
        var posts = await Task.WhenAll(accountant.PostAsync<ArInvoiceDetail>($"{Url}/{d1.Id}/post", null), accountant.PostAsync<ArInvoiceDetail>($"{Url}/{d2.Id}/post", null));
        Assert.Single(posts, p => p.Status == HttpStatusCode.OK);
        // claim and contract are both full here: either cap stops the second one
        Assert.Single(posts, p => p.Error?.Code is "INVOICE_EXCEEDS_CLAIM" or "INVOICE_EXCEEDS_CONTRACT");
        Assert.Empty(await accountant.OkAsync(accountant.GetAsync<IReadOnlyList<UninvoicedClaim>>($"{Url}/uninvoiced-claims?projectId={project.Id}")));

        // ---- cancelling needs a reason; the claim becomes partly uninvoiced again and the number stays used
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<ArInvoiceDetail>($"{Url}/{inv1.Id}/cancel", new { reason = "" })).Status);
        inv1 = await accountant.OkAsync(accountant.PostAsync<ArInvoiceDetail>($"{Url}/{inv1.Id}/cancel", new { reason = "Lập sai thuế suất" }));
        Assert.Equal(("CANCELLED", "Lập sai thuế suất"), (inv1.Status, inv1.CancelReason));
        Assert.Equal(20_000_000m, (await accountant.OkAsync(accountant.GetAsync<IReadOnlyList<UninvoicedClaim>>($"{Url}/uninvoiced-claims?projectId={project.Id}"))).Single().Remaining);
        Assert.Equal("DUPLICATE_INVOICE", (await accountant.PostAsync<ArInvoiceDetail>(Url,
            Invoice(project.Id, project.InvestorPartnerId, contract.Id, claim.Id, no1, 1_000_000m, 0m))).Error!.Code);

        var summary = await accountant.OkAsync(accountant.GetAsync<ArInvoiceSummary>($"{Url}/summary?projectId={project.Id}"));
        Assert.Equal((1, 1, 10_000_000m, 1_000_000m, 1, 20_000_000m),
            (summary.Drafts, summary.Posted, summary.PostedSubtotal, summary.PostedVat, summary.UninvoicedClaims, summary.UninvoicedAmount));
        var list = await accountant.OkAsync(accountant.GetAsync<PagedResult<ArInvoiceListItem>>($"{Url}?projectId={project.Id}&kind=CONTRACT&status=POSTED"));
        Assert.Equal((claim.ClaimNo, contract.ContractNo), list.Items.Select(x => (x.ClaimNo!, x.ContractNo!)).Single());
    }

    [Fact]
    public async Task Other_sales_create_their_receivable_and_revenue_cancel_reverses_them_and_access_follows_the_project_scope()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var accountant = await Fin.AccountantAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var other = await Fin.ActiveProjectAsync(f, admin, director);
        var customer = await TestData.CreateInvestorAsync(admin);
        var revenue0 = (await Procurement.SummaryAsync(admin, project.Id)).IncurredRevenue;

        var no = TestData.Unique("PX");
        var sale = await accountant.OkAsync(accountant.PostAsync<ArInvoiceDetail>(Url, Invoice(project.Id, customer.Id, null, null, no, 5_000_000m, 400_000m, "1C26TBB")));
        sale = await accountant.OkAsync(accountant.PostAsync<ArInvoiceDetail>($"{Url}/{sale.Id}/post", null));
        Assert.Equal(("POSTED", "OPEN"), (sale.Status, sale.ReceivableStatus));
        Assert.NotNull(sale.PostedAt);
        var receivable = await accountant.OkAsync(accountant.GetAsync<ReceivableDetail>($"/api/receivables/{sale.ReceivableId}"));
        Assert.Equal(("AR_INVOICE", 5_400_000m, sale.Id, $"1C26TBB/{no}"), (receivable.SourceType, receivable.Amount, receivable.ArInvoiceId!.Value, receivable.InvoiceNo!));
        var listed = await accountant.OkAsync(accountant.GetAsync<PagedResult<ReceivableListItem>>($"/api/receivables?projectId={project.Id}&sourceType=AR_INVOICE"));
        Assert.Equal($"1C26TBB/{no}", listed.Items.Single().SourceNo);
        Assert.Equal(revenue0 + 5_000_000m, (await Procurement.SummaryAsync(admin, project.Id)).IncurredRevenue);
        // posting twice / cancelling the receivable directly
        Assert.Equal("INVALID_STATUS", (await accountant.PostAsync<ArInvoiceDetail>($"{Url}/{sale.Id}/post", null)).Error!.Code);
        Assert.Equal("RECEIVABLE_FROM_INVOICE", (await accountant.PostAsync<ReceivableDetail>($"/api/receivables/{receivable.Id}/cancel", new { reason = "x" })).Error!.Code);

        // money received: the invoice can no longer be cancelled
        var bank = await Fin.BankAsync(admin, 0m);
        await accountant.OkAsync(accountant.PostAsync<ReceivableDetail>($"/api/receivables/{receivable.Id}/receipts", new
        {
            bankAccountId = bank.Id, amount = 1_000_000m, reference = TestData.Unique("CT"),
        }));
        Assert.Equal("RECEIVABLE_IN_USE", (await accountant.PostAsync<ArInvoiceDetail>($"{Url}/{sale.Id}/cancel", new { reason = "Sai" })).Error!.Code);

        // a second sale cancelled before any receipt: receivable cancelled, revenue reversed
        var sale2 = await accountant.OkAsync(accountant.PostAsync<ArInvoiceDetail>(Url, Invoice(project.Id, customer.Id, null, null, TestData.Unique("PX"), 2_000_000m, 0m)));
        sale2 = await accountant.OkAsync(accountant.PostAsync<ArInvoiceDetail>($"{Url}/{sale2.Id}/post", null));
        Assert.Equal(revenue0 + 7_000_000m, (await Procurement.SummaryAsync(admin, project.Id)).IncurredRevenue);
        sale2 = await accountant.OkAsync(accountant.PostAsync<ArInvoiceDetail>($"{Url}/{sale2.Id}/cancel", new { reason = "Khách trả lại hàng" }));
        Assert.Equal(("CANCELLED", "CANCELLED"), (sale2.Status, sale2.ReceivableStatus));
        Assert.Equal(revenue0 + 5_000_000m, (await Procurement.SummaryAsync(admin, project.Id)).IncurredRevenue);

        // ---- scope: an accountant of the other project neither sees nor changes this project's invoices
        var scopedUser = await TestData.CreateUserAsync(f, admin, "arscope", [("ACCOUNTANT", "PROJECT", other.Id)]);
        var scoped = await f.LoginAsync(scopedUser.UserName, TestData.Password);
        Assert.DoesNotContain((await scoped.OkAsync(scoped.GetAsync<PagedResult<ArInvoiceListItem>>(Url))).Items, x => x.ProjectId == project.Id);
        Assert.Equal(HttpStatusCode.NotFound, (await scoped.GetAsync<ArInvoiceDetail>($"{Url}/{sale.Id}")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await scoped.PostAsync<ArInvoiceDetail>($"{Url}/{sale.Id}/cancel", new { reason = "x" })).Status);
        Assert.Contains((await scoped.PostAsync<ArInvoiceDetail>(Url, Invoice(project.Id, customer.Id, null, null, TestData.Unique("PX"), 1_000_000m, 0m))).Status,
            new[] { HttpStatusCode.NotFound, HttpStatusCode.Forbidden });

        // ---- read-only user: sees, cannot manage
        var viewerUser = await TestData.CreateUserAsync(f, admin, "arview", [("VIEWER", "COMPANY", null)]);
        var viewer = await f.LoginAsync(viewerUser.UserName, TestData.Password);
        Assert.False((await viewer.OkAsync(viewer.GetAsync<ArInvoiceDetail>($"{Url}/{sale.Id}"))).CanManage);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync<ArInvoiceDetail>(Url, Invoice(project.Id, customer.Id, null, null, TestData.Unique("PX"), 1_000_000m, 0m))).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync<ArInvoiceDetail>($"{Url}/{sale.Id}/cancel", new { reason = "x" })).Status);
    }
}
