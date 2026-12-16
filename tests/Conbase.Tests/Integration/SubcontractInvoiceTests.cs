using System.Net;
using Conbase.Application.Finance;
using Conbase.Tests.Infrastructure;
using Dapper;
using Microsoft.Data.SqlClient;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// V060 (audit finding A1): a subcontractor's invoice is attached to its certified payment claim and is then only the claim's tax document – no second
/// payable, no second project cost (the acceptance already carries it). An invoice without order or claim from a partner holding a cost contract on
/// the project is refused unless confirmed as outside the contract.
/// </summary>
[Collection("api")]
public class SubcontractInvoiceTests(ConbaseFactory f)
{
    private static readonly string Today = DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd");

    private static object Invoice(long projectId, long partnerId, decimal subtotal, decimal vat, long? claimId = null, bool outside = false, long? poId = null) => new
    {
        partnerId, projectId, poId, paymentClaimId = claimId, outsideContract = outside, invoiceSeries = "1C26TTP", invoiceNo = TestData.Unique("HD"),
        invoiceDate = Today, subtotalAmount = subtotal, vatAmount = vat, dueDate = (string?)null, description = "Hóa đơn thầu phụ",
    };

    [Fact]
    public async Task Subcontractor_invoice_attached_to_its_claim_adds_no_cost_or_payable()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var accountant = await Fin.AccountantAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var boq = await Procurement.ApprovedBoqAsync(admin, director, project.Id);
        var a1 = boq.Items.Single(i => i.ItemNo == "A.1");
        var (sub, _) = await Commercial.SupplierAsync(f, admin, "Thầu phụ cọc", "SUBCONTRACTOR");
        var contract = await Fin.ContractAsync(admin, director, "SUBCONTRACT", project.Id, sub.PartnerId, [(a1.Id, 60m, 1_200_000m)], 8m, 0m, 0m);
        var acc = await Fin.ApprovedAcceptanceAsync(admin, director, "SUBCONTRACTOR", project.Id, contract.Id, a1.Id, 30m); // 36 000 000
        Assert.Equal(36_000_000m, (await Procurement.SummaryAsync(admin, project.Id)).IncurredCost);

        // ---- a draft claim cannot take invoices yet
        var claim = await admin.OkAsync(admin.PostAsync<ClaimDetail>("/api/payment-claims", new { contractId = contract.Id, acceptanceIds = new[] { acc.Id } }));
        Assert.Equal("CLAIM_NOT_CERTIFIED", (await accountant.PostAsync<ApInvoiceDetail>("/api/ap-invoices",
            Invoice(project.Id, sub.PartnerId, 36_000_000m, 2_880_000m, claim.Id))).Error!.Code);
        claim = await admin.OkAsync(admin.PostAsync<ClaimDetail>($"/api/payment-claims/{claim.Id}/submit", null));
        await Commercial.ApproveAsync(director, claim.WorkflowInstanceId!.Value);
        claim = await admin.OkAsync(admin.GetAsync<ClaimDetail>($"/api/payment-claims/{claim.Id}"));
        Assert.Equal("CERTIFIED", claim.Status);

        // ---- without order or claim: refused while the partner holds the contract (would count the work twice)
        var refused = await accountant.PostAsync<ApInvoiceDetail>("/api/ap-invoices", Invoice(project.Id, sub.PartnerId, 36_000_000m, 2_880_000m));
        Assert.Equal("INVOICE_UNDER_CONTRACT", refused.Error!.Code);
        Assert.Contains(contract.ContractNo, refused.Error.Message);
        // an order and a claim at the same time: refused
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<ApInvoiceDetail>("/api/ap-invoices",
            Invoice(project.Id, sub.PartnerId, 1_000_000m, 0m, claim.Id, poId: long.MaxValue))).Status);
        // a claim of another partner: refused
        var (other, _) = await Commercial.SupplierAsync(f, admin, "Thầu phụ khác", "SUBCONTRACTOR");
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<ApInvoiceDetail>("/api/ap-invoices",
            Invoice(project.Id, other.PartnerId, 1_000_000m, 0m, claim.Id))).Status);

        // ---- attached to the certified claim: posted without payable, the project cost does not move
        var inv = await accountant.OkAsync(accountant.PostAsync<ApInvoiceDetail>("/api/ap-invoices", Invoice(project.Id, sub.PartnerId, 20_000_000m, 1_600_000m, claim.Id)));
        Assert.Equal((claim.ClaimNo, contract.Id), (inv.ClaimNo, inv.ContractId!.Value));
        inv = await accountant.OkAsync(accountant.PostAsync<ApInvoiceDetail>($"/api/ap-invoices/{inv.Id}/post", null));
        Assert.Equal("POSTED", inv.Status);
        Assert.Null(inv.PayableId);
        Assert.Equal(36_000_000m, (await Procurement.SummaryAsync(admin, project.Id)).IncurredCost);
        // the claim's checklist sees the invoice
        claim = await admin.OkAsync(admin.GetAsync<ClaimDetail>($"/api/payment-claims/{claim.Id}"));
        Assert.NotNull(claim.Documents.Single(d => d.DocType == "INVOICE").AutoSource);
        // the invoices of a claim never exceed its value before VAT (36 000 000) nor its VAT (2 880 000)
        Assert.Equal("INVOICE_EXCEEDS_CLAIM", (await accountant.PostAsync<ApInvoiceDetail>("/api/ap-invoices",
            Invoice(project.Id, sub.PartnerId, 16_000_001m, 1_280_000m, claim.Id))).Error!.Code);
        Assert.Equal("INVOICE_EXCEEDS_CLAIM", (await accountant.PostAsync<ApInvoiceDetail>("/api/ap-invoices",
            Invoice(project.Id, sub.PartnerId, 16_000_000m, 1_280_001m, claim.Id))).Error!.Code);
        var second = await accountant.OkAsync(accountant.PostAsync<ApInvoiceDetail>("/api/ap-invoices", Invoice(project.Id, sub.PartnerId, 16_000_000m, 1_280_000m, claim.Id)));
        await accountant.OkAsync(accountant.PostAsync<ApInvoiceDetail>($"/api/ap-invoices/{second.Id}/post", null));
        // cancelling one changes no money either
        var cancelled = await accountant.OkAsync(accountant.PostAsync<ApInvoiceDetail>($"/api/ap-invoices/{second.Id}/cancel", new { reason = "Sai ký hiệu hóa đơn" }));
        Assert.Equal("CANCELLED", cancelled.Status);
        Assert.Equal(36_000_000m, (await Procurement.SummaryAsync(admin, project.Id)).IncurredCost);

        // ---- confirmed outside the contract: a direct project cost with its own payable, as before
        var extra = await accountant.OkAsync(accountant.PostAsync<ApInvoiceDetail>("/api/ap-invoices", Invoice(project.Id, sub.PartnerId, 1_500_000m, 120_000m, outside: true)));
        Assert.True(extra.OutsideContract);
        extra = await accountant.OkAsync(accountant.PostAsync<ApInvoiceDetail>($"/api/ap-invoices/{extra.Id}/post", null));
        Assert.NotNull(extra.PayableId);
        Assert.Equal(37_500_000m, (await Procurement.SummaryAsync(admin, project.Id)).IncurredCost);

        // ---- one payable for the claim, one for the outside-contract invoice; none for the claim's invoices
        await using var cn = new SqlConnection(f.ConnectionString);
        var payables = await cn.QueryAsync<(string SourceType, long? ApInvoiceId)>(
            "SELECT SourceType, ApInvoiceId FROM fin.Payable WHERE ProjectId = @p AND PartnerId = @s AND IsDeleted = 0", new { p = project.Id, s = sub.PartnerId });
        Assert.Equal(["AP_INVOICE:" + extra.Id, "PAYMENT_CLAIM:"], payables.Select(x => $"{x.SourceType}:{x.ApInvoiceId}").Order().ToArray());
    }
}
