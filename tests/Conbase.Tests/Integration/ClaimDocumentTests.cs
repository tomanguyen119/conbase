using System.Net;
using System.Net.Http.Headers;
using Conbase.Application.Documents;
using Conbase.Application.Finance;
using Conbase.Tests.Infrastructure;
using Dapper;
using Microsoft.Data.SqlClient;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// V045: (1) a payment claim carries a document checklist (template by direction, acceptance minutes and the VAT invoice satisfied from data in
/// Conbase); a required item not received blocks submission. (2) The contract – acceptance – claim – invoice reconciliation shows the figures and
/// the differences (invoice amount ≠ accepted value, certified claim without invoice, approved acceptance not claimed).
/// </summary>
[Collection("api")]
public class ClaimDocumentTests(ConbaseFactory f)
{
    private static readonly string Today = DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd");
    private static readonly byte[] Pdf = "%PDF-1.7\n1 0 obj<<>>endobj\ntrailer<<>>\n%%EOF"u8.ToArray();

    private static MultipartFormDataContent DocForm(string title, long projectId)
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(Pdf);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(file, "file", "denghi.pdf");
        form.Add(new StringContent(title), "title");
        form.Add(new StringContent("PAYMENT"), "category");
        form.Add(new StringContent("INTERNAL"), "confidentiality");
        form.Add(new StringContent(projectId.ToString()), "projectId");
        return form;
    }

    [Fact]
    public async Task A_required_document_not_received_blocks_submission_and_the_reconciliation_shows_the_differences()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var accountant = await Fin.AccountantAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var boq = await Procurement.ApprovedBoqAsync(admin, director, project.Id);
        var a2 = boq.Items.Single(i => i.ItemNo == "A.2");
        var contract = await Fin.ContractAsync(admin, director, "INVESTOR", project.Id, project.InvestorPartnerId, [(a2.Id, 30m, 1_000_000m)], 10m, 0m, 0m);
        var acc1 = await Fin.ApprovedAcceptanceAsync(admin, director, "INVESTOR", project.Id, contract.Id, a2.Id, 10m);
        var acc2 = await Fin.ApprovedAcceptanceAsync(admin, director, "INVESTOR", project.Id, contract.Id, a2.Id, 5m);
        var claim = await admin.OkAsync(admin.PostAsync<ClaimDetail>("/api/payment-claims", new { contractId = contract.Id, acceptanceIds = new[] { acc1.Id } }));

        // ---- template: 7 items for an investor claim; acceptance minutes required and satisfied by the claim itself
        Assert.Equal(7, claim.Documents.Count);
        var acceptanceItem = claim.Documents.Single(d => d.DocType == "ACCEPTANCE");
        Assert.True(acceptanceItem.IsRequired && acceptanceItem.Satisfied && acceptanceItem.AutoSource is not null);
        Assert.Equal(0, claim.DocumentsMissing);
        var request = claim.Documents.Single(d => d.DocType == "REQUEST_LETTER");
        Assert.False(request.IsRequired || request.Satisfied);
        var url = $"/api/payment-claims/{claim.Id}/documents";

        // ---- make the request letter required + a custom required item: submission refused while missing
        claim = await admin.OkAsync(admin.PutAsync<ClaimDetail>($"{url}/{request.Id}", new { isRequired = true }));
        claim = await admin.OkAsync(admin.PostAsync<ClaimDetail>(url, new { title = "Biên bản xác nhận khối lượng của TVGS", isRequired = true }));
        Assert.Equal(8, claim.Documents.Count);
        Assert.Equal(2, claim.DocumentsMissing);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<ClaimDetail>(url, new { title = "Biên bản xác nhận khối lượng của TVGS", isRequired = false })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<ClaimDetail>(url, new { title = " ", isRequired = false })).Status);
        var submitted = await admin.PostAsync<ClaimDetail>($"/api/payment-claims/{claim.Id}/submit", null);
        Assert.Equal("CLAIM_DOCS_MISSING", submitted.Error!.Code);
        Assert.Contains("Văn bản đề nghị thanh toán", submitted.Error.Message);
        // the acceptance minutes cannot be removed; a template item can
        Assert.Equal("CHECKLIST_LOCKED", (await admin.DeleteAsync<ClaimDetail>($"{url}/{acceptanceItem.Id}")).Error!.Code);
        var variation = claim.Documents.Single(d => d.DocType == "VARIATION");
        claim = await admin.OkAsync(admin.DeleteAsync<ClaimDetail>($"{url}/{variation.Id}"));
        Assert.Equal(7, claim.Documents.Count);

        // ---- receive: the letter linked to a stored document; the custom item ticked
        var doc = await admin.OkAsync(admin.SendFormAsync<DocumentDetail>("/api/documents", DocForm("Công văn đề nghị thanh toán đợt 1", project.Id)));
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PutAsync<ClaimDetail>($"{url}/{request.Id}", new { isReceived = true, documentId = long.MaxValue })).Status);
        claim = await admin.OkAsync(admin.PutAsync<ClaimDetail>($"{url}/{request.Id}", new { isReceived = true, documentId = doc.Id, note = "Bản gốc lưu phòng KT" }));
        var letter = claim.Documents.Single(d => d.Id == request.Id);
        Assert.True(letter.IsReceived && letter.ReceivedAt is not null && letter.DocumentNo == doc.DocumentNo && letter.ReceivedByName is not null);
        var custom = claim.Documents.Single(d => d.DocType == "CUSTOM");
        claim = await admin.OkAsync(admin.PutAsync<ClaimDetail>($"{url}/{custom.Id}", new { isReceived = true }));
        Assert.Equal(0, claim.DocumentsMissing);
        // an engineer without the claim permission cannot tick
        var engineer = await f.LoginAsync((await TestData.CreateUserAsync(f, admin, "eng", [("SITE_ENGINEER", "COMPANY", null)])).UserName, TestData.Password);
        Assert.Equal(HttpStatusCode.Forbidden, (await engineer.PutAsync<ClaimDetail>($"{url}/{custom.Id}", new { isReceived = false })).Status);

        claim = await admin.OkAsync(admin.PostAsync<ClaimDetail>($"/api/payment-claims/{claim.Id}/submit", null));
        // after submission: ticking still allowed, the list itself is frozen
        Assert.Equal("INVALID_STATUS", (await admin.PutAsync<ClaimDetail>($"{url}/{custom.Id}", new { isRequired = false })).Error!.Code);
        Assert.Equal("INVALID_STATUS", (await admin.PostAsync<ClaimDetail>(url, new { title = "Khác", isRequired = false })).Error!.Code);
        await Commercial.ApproveAsync(director, claim.WorkflowInstanceId!.Value);
        claim = await accountant.OkAsync(accountant.PostAsync<ClaimDetail>($"/api/payment-claims/{claim.Id}/certify", new { certifiedAmount = 11_000_000m }));

        // ---- reconciliation before any invoice: certified claim without invoice, acc2 not claimed
        var rec = await accountant.OkAsync(accountant.GetAsync<ContractReconciliation>($"/api/contracts/{contract.Id}/reconciliation"));
        Assert.Equal(30_000_000m, rec.CurrentValue);
        Assert.Equal(15_000_000m, rec.AcceptedApproved);
        Assert.Equal(10_000_000m, rec.Claimed);
        Assert.Equal(11_000_000m, rec.Certified);
        Assert.Contains(rec.Issues, i => i.Code == "NO_INVOICE" && i.ClaimId == claim.Id);
        Assert.Contains(rec.Issues, i => i.Code == "UNCLAIMED");

        // ---- an invoice below the accepted value: amount and VAT differences; the invoice item is now satisfied from data
        var inv = await accountant.OkAsync(accountant.PostAsync<ArInvoiceDetail>("/api/ar-invoices", new
        {
            projectId = project.Id, partnerId = project.InvestorPartnerId, contractId = contract.Id, paymentClaimId = claim.Id, invoiceSeries = "C26TAA",
            invoiceNo = TestData.Unique("HD"), invoiceDate = Today, subtotalAmount = 9_000_000m, vatAmount = 900_000m, dueDate = (string?)null, description = "Đợt 1",
        }));
        await accountant.OkAsync(accountant.PostAsync<ArInvoiceDetail>($"/api/ar-invoices/{inv.Id}/post", null));
        rec = await accountant.OkAsync(accountant.GetAsync<ContractReconciliation>($"/api/contracts/{contract.Id}/reconciliation"));
        Assert.Equal(9_000_000m, rec.InvoicedSubtotal);
        var line = rec.Claims.Single(c => c.ClaimId == claim.Id);
        Assert.Equal((1, inv.InvoiceNo), (line.InvoiceCount, line.InvoiceNos));
        Assert.Contains(rec.Issues, i => i.Code == "INVOICE_AMOUNT" && i.ClaimId == claim.Id);
        Assert.Contains(rec.Issues, i => i.Code == "INVOICE_VAT");
        Assert.DoesNotContain(rec.Issues, i => i.Code == "NO_INVOICE");
        claim = await admin.OkAsync(admin.GetAsync<ClaimDetail>($"/api/payment-claims/{claim.Id}"));
        Assert.NotNull(claim.Documents.Single(d => d.DocType == "INVOICE").AutoSource);

        // ---- permissions: an engineer sees neither the reconciliation nor another company's contract
        Assert.Equal(HttpStatusCode.Forbidden, (await engineer.GetAsync<ContractReconciliation>($"/api/contracts/{contract.Id}/reconciliation")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync<ContractReconciliation>($"/api/contracts/{long.MaxValue}/reconciliation")).Status);
    }

    [Fact]
    public async Task A_claim_made_before_the_checklist_gets_it_on_request_once()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var boq = await Procurement.ApprovedBoqAsync(admin, director, project.Id);
        var a2 = boq.Items.Single(i => i.ItemNo == "A.2");
        var contract = await Fin.ContractAsync(admin, director, "INVESTOR", project.Id, project.InvestorPartnerId, [(a2.Id, 10m, 1_000_000m)], 10m, 0m, 0m);
        var acc = await Fin.ApprovedAcceptanceAsync(admin, director, "INVESTOR", project.Id, contract.Id, a2.Id, 10m);
        var claim = await admin.OkAsync(admin.PostAsync<ClaimDetail>("/api/payment-claims", new { contractId = contract.Id, acceptanceIds = new[] { acc.Id } }));
        // simulate a claim recorded before V045: no checklist rows
        await using (var conn = new SqlConnection(f.ConnectionString))
            await conn.ExecuteAsync("DELETE acp.PaymentClaimDocument WHERE ClaimId = @id", new { id = claim.Id });
        claim = await admin.OkAsync(admin.GetAsync<ClaimDetail>($"/api/payment-claims/{claim.Id}"));
        Assert.Empty(claim.Documents);
        Assert.Equal(0, claim.DocumentsMissing);
        claim = await admin.OkAsync(admin.PostAsync<ClaimDetail>($"/api/payment-claims/{claim.Id}/documents/init", null));
        Assert.Equal(7, claim.Documents.Count);
        Assert.Equal("CHECKLIST_EXISTS", (await admin.PostAsync<ClaimDetail>($"/api/payment-claims/{claim.Id}/documents/init", null)).Error!.Code);
    }
}
