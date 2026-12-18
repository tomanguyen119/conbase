using System.Net;
using Conbase.Application.Finance;
using Conbase.Application.Partners;
using Conbase.Application.Purchasing;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>Expense payment requests: approval → EXPENSE payable + project cost; no double payment of one bill; cancel only while unplanned.</summary>
[Collection("api")]
public class ExpenseRequestTests(ConbaseFactory f)
{
    private const string Url = "/api/expense-requests";

    private static async Task<ExpenseRequestDetail> SubmitAndApproveAsync(ApiClient api, ApiClient director, long id)
    {
        var r = await api.OkAsync(api.PostAsync<ExpenseRequestDetail>($"{Url}/{id}/submit", null));
        Assert.Equal("PENDING_APPROVAL", r.Status);
        await Commercial.ApproveAsync(director, r.WorkflowInstanceId!.Value);
        return await api.OkAsync(api.GetAsync<ExpenseRequestDetail>($"{Url}/{id}"));
    }

    [Fact]
    public async Task Approved_request_becomes_an_expense_payable_and_project_cost_and_one_bill_is_never_paid_twice()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var accountant = await Fin.AccountantAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var other = await Fin.ActiveProjectAsync(f, admin, director);
        var power = await admin.OkAsync(admin.PostAsync<PartnerDetail>("/api/partners", new
        {
            partnerName = "Điện lực " + TestData.Unique("EVN"), partnerType = "ORGANIZATION", isSupplier = true, status = "ACTIVE",
        }));
        var engineerUser = await TestData.CreateUserAsync(f, admin, "kscp", [("SITE_ENGINEER", "PROJECT", project.Id)]);
        var engineer = await f.LoginAsync(engineerUser.UserName, TestData.Password);
        var today = Conbase.Infrastructure.Services.SystemClock.BusinessDate(DateTime.UtcNow);
        var bill = TestData.Unique("HD");

        // ---- the site engineer writes the electricity bill of their project (not of another project, not company overhead)
        var body = new
        {
            projectId = (long?)project.Id, partnerId = power.Id, category = "ELECTRICITY", expenseDate = today.ToString("yyyy-MM-dd"),
            periodFrom = today.AddDays(-30).ToString("yyyy-MM-dd"), periodTo = today.ToString("yyyy-MM-dd"), invoiceSeries = (string?)"1K26TEV", invoiceNo = bill,
            invoiceDate = today.ToString("yyyy-MM-dd"), description = "Tiền điện công trường tháng này", subtotalAmount = 4_000_000m, vatAmount = 400_000m, rowVersion = (string?)null,
        };
        Assert.Equal(HttpStatusCode.NotFound, (await engineer.PostAsync<ExpenseRequestDetail>(Url, body with { projectId = (long?)other.Id })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await engineer.PostAsync<ExpenseRequestDetail>(Url, body with { projectId = (long?)null })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await engineer.PostAsync<ExpenseRequestDetail>(Url, body with { category = "PARTY" })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await engineer.PostAsync<ExpenseRequestDetail>(Url, body with { vatAmount = 5_000_000m })).Status);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await engineer.PostAsync<ExpenseRequestDetail>(Url, body with { expenseDate = today.AddDays(1).ToString("yyyy-MM-dd") })).Status);
        var r = await engineer.OkAsync(engineer.PostAsync<ExpenseRequestDetail>(Url, body));
        Assert.Equal(("DRAFT", 4_400_000m), (r.Status, r.TotalAmount));
        Assert.StartsWith("DNCP", r.RequestNo);

        // ---- the same bill cannot go in twice, nor be recorded as a supplier invoice on top
        var dup = await accountant.PostAsync<ExpenseRequestDetail>(Url, body);
        Assert.Equal(("DUPLICATE_INVOICE", HttpStatusCode.Conflict), (dup.Error!.Code, dup.Status));
        var inv = await accountant.PostAsync<ApInvoiceDetail>("/api/ap-invoices", new
        {
            partnerId = power.Id, projectId = project.Id, invoiceSeries = "1K26TEV", invoiceNo = bill, invoiceDate = today.ToString("yyyy-MM-dd"),
            subtotalAmount = 4_000_000m, vatAmount = 400_000m,
        });
        Assert.Equal("DUPLICATE_INVOICE", inv.Error!.Code);
        // …and the other way round: a bill already recorded as a supplier invoice
        var recorded = TestData.Unique("HD");
        await accountant.OkAsync(accountant.PostAsync<ApInvoiceDetail>("/api/ap-invoices", new
        {
            partnerId = power.Id, projectId = project.Id, invoiceNo = recorded, invoiceDate = today.ToString("yyyy-MM-dd"), subtotalAmount = 1_000_000m, vatAmount = 0m,
        }));
        Assert.Equal("DUPLICATE_INVOICE", (await engineer.PostAsync<ExpenseRequestDetail>(Url, body with { invoiceSeries = (string?)null, invoiceNo = recorded })).Error!.Code);

        // ---- only the writer (or payables) edits; another engineer of the project cannot
        var peerUser = await TestData.CreateUserAsync(f, admin, "kscp2", [("SITE_ENGINEER", "PROJECT", project.Id)]);
        var peer = await f.LoginAsync(peerUser.UserName, TestData.Password);
        Assert.Equal(HttpStatusCode.Forbidden, (await peer.PostAsync<ExpenseRequestDetail>($"{Url}/{r.Id}/submit", null)).Status);
        r = await engineer.OkAsync(engineer.PutAsync<ExpenseRequestDetail>($"{Url}/{r.Id}", body with { subtotalAmount = 4_200_000m, vatAmount = 420_000m, rowVersion = (string?)r.RowVersion }));

        // ---- approval: EXPENSE payable for the total, INCURRED cost before VAT at the expense date
        r = await SubmitAndApproveAsync(engineer, director, r.Id);
        Assert.Equal("APPROVED", r.Status);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await engineer.PutAsync<ExpenseRequestDetail>($"{Url}/{r.Id}", body with { rowVersion = (string?)r.RowVersion })).Status);
        var payable = await accountant.OkAsync(accountant.GetAsync<PayableDetail>($"/api/payables/{r.PayableId}"));
        Assert.Equal(("EXPENSE", 4_620_000m, project.Id), (payable.SourceType, payable.Amount, payable.ProjectId!.Value));
        var ledger = await admin.OkAsync(admin.GetAsync<PagedResult<LedgerEntryDto>>($"/api/projects/{project.Id}/ledger?sourceType=EXPENSE"));
        var entry = Assert.Single(ledger.Items);
        Assert.Equal(("INCURRED", 4_200_000m, today), (entry.Stage, entry.Amount, entry.EntryDate));
        Assert.Equal(1, (await accountant.OkAsync(accountant.GetAsync<PagedResult<PayableListItem>>($"/api/payables?sourceType=EXPENSE&search={r.RequestNo}"))).Total);

        // ---- the engineer cannot cancel an approved request; payables can while it is not planned: payable cancelled, cost reversed
        Assert.Equal(HttpStatusCode.Forbidden, (await engineer.PostAsync<ExpenseRequestDetail>($"{Url}/{r.Id}/cancel", new { reason = "Nhập nhầm" })).Status);
        r = await accountant.OkAsync(accountant.PostAsync<ExpenseRequestDetail>($"{Url}/{r.Id}/cancel", new { reason = "Điện lực xuất lại hóa đơn" }));
        Assert.Equal(("CANCELLED", "CANCELLED"), (r.Status, r.PayableStatus));
        ledger = await admin.OkAsync(admin.GetAsync<PagedResult<LedgerEntryDto>>($"/api/projects/{project.Id}/ledger?sourceType=EXPENSE"));
        Assert.Equal(0m, ledger.Items.Sum(e => e.Amount));

        // ---- the bill is free again once its request is cancelled; a planned payable blocks the cancellation
        var again = await engineer.OkAsync(engineer.PostAsync<ExpenseRequestDetail>(Url, body));
        again = await SubmitAndApproveAsync(engineer, director, again.Id);
        var bank = await Fin.BankAsync(admin, 50_000_000m);
        await Fin.ApprovedPlanAsync(admin, director, again.PayableId!.Value, 4_400_000m, bank.Id);
        var blocked = await accountant.PostAsync<ExpenseRequestDetail>($"{Url}/{again.Id}/cancel", new { reason = "Thử hủy" });
        Assert.Equal("PAYABLE_IN_USE", blocked.Error!.Code);
    }

    [Fact]
    public async Task Company_overhead_needs_company_scope_posts_no_project_cost_and_is_hidden_from_project_users()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var accountant = await Fin.AccountantAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var landlord = await admin.OkAsync(admin.PostAsync<PartnerDetail>("/api/partners", new
        {
            partnerName = "Chủ nhà văn phòng " + TestData.Unique("CN"), partnerType = "ORGANIZATION", isSupplier = true, status = "ACTIVE",
        }));
        var r = await accountant.OkAsync(accountant.PostAsync<ExpenseRequestDetail>(Url, new
        {
            projectId = (long?)null, partnerId = landlord.Id, category = "RENT", description = "Thuê văn phòng quý này", subtotalAmount = 30_000_000m, vatAmount = 3_000_000m,
        }));
        Assert.Null(r.ProjectId);
        Assert.Null(r.InvoiceNo);
        // no invoice yet: two requests without a number are allowed (rent paid before the bill)
        Assert.Equal(HttpStatusCode.Created, (await accountant.PostAsync<ExpenseRequestDetail>(Url, new
        {
            projectId = (long?)null, partnerId = landlord.Id, category = "RENT", description = "Đặt cọc", subtotalAmount = 1_000_000m, vatAmount = 0m,
        })).Status);
        // an invoice date without a number is refused
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<ExpenseRequestDetail>(Url, new
        {
            projectId = (long?)null, partnerId = landlord.Id, category = "RENT", invoiceDate = Conbase.Infrastructure.Services.SystemClock.BusinessDate(DateTime.UtcNow).ToString("yyyy-MM-dd"), description = "X",
            subtotalAmount = 1m, vatAmount = 0m,
        })).Status);

        r = await SubmitAndApproveAsync(accountant, director, r.Id);
        var payable = await accountant.OkAsync(accountant.GetAsync<PayableDetail>($"/api/payables/{r.PayableId}"));
        Assert.Equal(("EXPENSE", 33_000_000m), (payable.SourceType, payable.Amount));
        Assert.Null(payable.ProjectId);

        // a project-scoped user does not see company overhead, neither in the list nor by id
        var pmUser = await TestData.CreateUserAsync(f, admin, "gdcp", [("PROJECT_MANAGER", "PROJECT", project.Id)]);
        var pm = await f.LoginAsync(pmUser.UserName, TestData.Password);
        Assert.Equal(HttpStatusCode.NotFound, (await pm.GetAsync<ExpenseRequestDetail>($"{Url}/{r.Id}")).Status);
        var list = await pm.OkAsync(pm.GetAsync<PagedResult<ExpenseRequestListItem>>($"{Url}?search={r.RequestNo}"));
        Assert.Equal(0, list.Total);
        Assert.Equal(1, (await accountant.OkAsync(accountant.GetAsync<PagedResult<ExpenseRequestListItem>>($"{Url}?companyOnly=true&search={r.RequestNo}"))).Total);
        // an agent with payables view only has no access to expense requests
        var aiUser = await TestData.CreateUserAsync(f, admin, "aicp", [("AI_AGENT_FINANCE", "TENANT", null)]);
        var ai = await f.LoginAsync(aiUser.UserName, TestData.Password);
        Assert.Equal(HttpStatusCode.Forbidden, (await ai.GetAsync<PagedResult<ExpenseRequestListItem>>(Url)).Status);
    }
}
