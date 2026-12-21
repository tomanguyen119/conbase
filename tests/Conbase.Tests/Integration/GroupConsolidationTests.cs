using System.Net;
using Conbase.Application.Admin;
using Conbase.Application.Finance;
using Conbase.Application.Group;
using Conbase.Application.Partners;
using Conbase.Application.Purchasing;
using Conbase.Domain;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Dapper;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// Đợt 7 – hợp nhất số liệu tập đoàn (docs/conbase-audit/07_GROUP_CONSOLIDATION.md §1, BAD-015). Data is created through the API in two companies of a
/// fresh tenant; the group figures are checked against the per-company endpoints (cost summary, receivables, payables, bank accounts).
/// </summary>
[Collection("api")]
public class GroupConsolidationTests(ConbaseFactory f)
{
    private static readonly string Today = Conbase.Infrastructure.Services.SystemClock.BusinessDate(DateTime.UtcNow).ToString("yyyy-MM-dd");

    private sealed record World(ApiClient Admin, ApiClient Director, string Tenant, long A, long B, long ProjectA, long ProjectB, long PartnerOfB,
        long PartnerOfA);

    private static Task<PartnerDetail> PartnerAsync(ApiClient api, string name) =>
        api.OkAsync(api.PostAsync<PartnerDetail>("/api/partners", new
        {
            partnerName = name + " " + TestData.Unique("G"), partnerType = "ORGANIZATION", isCustomer = true, isInvestor = true, isSupplier = true, status = "ACTIVE",
        }));

    private static async Task SaleAsync(ApiClient api, long projectId, long partnerId, decimal subtotal)
    {
        var inv = await api.OkAsync(api.PostAsync<ArInvoiceDetail>("/api/ar-invoices", new
        {
            projectId, partnerId, contractId = (long?)null, paymentClaimId = (long?)null, invoiceSeries = "1C26TGR", invoiceNo = TestData.Unique("GR"),
            invoiceDate = Today, subtotalAmount = subtotal, vatAmount = 0m, description = "Bán hàng khác",
        }));
        await api.OkAsync(api.PostAsync<ArInvoiceDetail>($"/api/ar-invoices/{inv.Id}/post", null));
    }

    private static async Task PurchaseAsync(ApiClient api, long projectId, long partnerId, decimal subtotal, decimal vat)
    {
        var inv = await api.OkAsync(api.PostAsync<ApInvoiceDetail>("/api/ap-invoices", new
        {
            partnerId, projectId, poId = (long?)null, invoiceNo = TestData.Unique("HD"), invoiceDate = Today, subtotalAmount = subtotal, vatAmount = vat,
            description = "Dịch vụ thuê ngoài", directCost = true,
        }));
        await api.OkAsync(api.PostAsync<ApInvoiceDetail>($"/api/ap-invoices/{inv.Id}/post", null));
    }

    /// <summary>A user of the tenant assigned to the given companies (core.UserCompany through the admin API) with the given role assignments.</summary>
    private async Task<ApiClient> UserAsync(World w, long[] companies, params (long RoleId, string Scope, long? CompanyId)[] roles)
    {
        var name = TestData.Unique("grp").ToLowerInvariant();
        var user = await w.Admin.OkAsync(w.Admin.PostAsync<UserDetail>("/api/admin/users", new
        {
            userName = name, fullName = "User " + name, email = name + "@grp.test", password = TestData.Password, userType = "INTERNAL", companyIds = companies,
        }));
        await using (var db = f.OpenDb())
            await db.ExecuteAsync("UPDATE core.AppUser SET MustChangePassword = 0 WHERE Id = @Id", new { user.Id });
        foreach (var (roleId, scope, companyId) in roles)
            await w.Admin.OkAsync(w.Admin.PostAsync<RoleAssignmentDto>($"/api/admin/users/{user.Id}/roles", new { roleId, scopeType = scope, companyId, projectId = (long?)null }));
        return await f.LoginAsync(name, TestData.Password, w.Tenant);
    }

    private async Task<World> WorldAsync()
    {
        var (admin, tenant, _) = await IdentityKit.NewTenantAsync(f);
        var a = await TestData.CompanyIdAsync(admin);
        var b = (await admin.OkAsync(admin.PostAsync<CompanyDto>("/api/admin/companies",
            new { companyCode = TestData.Unique("GB"), companyName = "Công ty con B", baseCurrencyCode = "VND" }))).Id;
        var w0 = new World(admin, null!, tenant, a, b, 0, 0, 0, 0);
        var directorRole = await TestData.RoleIdAsync(admin, "DIRECTOR");
        var director = await UserAsync(w0, [a, b], (directorRole, "TENANT", null));

        var externalCustomer = await PartnerAsync(admin, "Khách hàng ngoài");
        var externalSupplier = await PartnerAsync(admin, "Nhà cung cấp ngoài");
        var partnerOfB = await PartnerAsync(admin, "Công ty con B (đối tác)");
        var partnerOfA = await PartnerAsync(admin, "Công ty A (đối tác)");

        // ---- company A: sells to the outside and to B, buys a service outside; one VND account
        admin.UseCompany(a);
        director.UseCompany(a);
        var pa = await Fin.ActiveProjectAsync(f, admin, director);
        await SaleAsync(admin, pa.Id, externalCustomer.Id, 10_000_000m);
        await SaleAsync(admin, pa.Id, partnerOfB.Id, 4_000_000m);
        await PurchaseAsync(admin, pa.Id, externalSupplier.Id, 3_000_000m, 300_000m);
        await Fin.BankAsync(admin, 100_000_000m);

        // ---- company B: buys from A, sells outside; a VND and a USD account
        admin.UseCompany(b);
        director.UseCompany(b);
        var pb = await Fin.ActiveProjectAsync(f, admin, director);
        await PurchaseAsync(admin, pb.Id, partnerOfA.Id, 4_000_000m, 0m);
        await SaleAsync(admin, pb.Id, externalCustomer.Id, 7_000_000m);
        await Fin.BankAsync(admin, 50_000_000m);
        await admin.OkAsync(admin.PostAsync<BankAccountDto>("/api/bank-accounts", new
        {
            accountCode = TestData.Unique("USD"), bankName = "Vietcombank", bankBranch = "CN Sài Gòn", accountNo = TestData.Unique("0072"),
            accountName = "Công ty con B – USD", currencyCode = "USD", openingBalance = 1_000m, openingDate = "2026-01-01", minimumBalance = 0m,
        }));
        admin.UseCompany(a);
        director.UseCompany(a);
        return new World(admin, director, tenant, a, b, pa.Id, pb.Id, partnerOfB.Id, partnerOfA.Id);
    }

    /// <summary>The figures of one company from the per-company endpoints (what each company's own screens show).</summary>
    private static async Task<GroupFigures> PerCompanyAsync(ApiClient api, long companyId, long projectId)
    {
        api.UseCompany(companyId);
        var s = await api.OkAsync(api.GetAsync<ProjectCostSummary>($"/api/projects/{projectId}/cost-summary"));
        var ar = await api.OkAsync(api.GetAsync<PagedResult<ReceivableListItem>>("/api/receivables?openOnly=true&pageSize=200"));
        var ap = await api.OkAsync(api.GetAsync<PagedResult<PayableListItem>>("/api/payables?openOnly=true&pageSize=200"));
        var banks = await api.OkAsync(api.GetAsync<List<BankAccountDto>>("/api/bank-accounts"));
        return new GroupFigures(s.CommittedCost, s.IncurredCost, s.SettledCost, s.CommittedRevenue, s.IncurredRevenue, s.SettledRevenue,
            ar.Items.Sum(x => x.OpenAmount), ap.Items.Sum(x => x.OpenAmount), banks.Where(x => x.CurrencyCode == "VND").Sum(x => x.Balance));
    }

    [Fact]
    public async Task Consolidated_equals_the_sum_of_the_companies_minus_intercompany_shown_separately()
    {
        var w = await WorldAsync();
        var perA = await PerCompanyAsync(w.Admin, w.A, w.ProjectA);
        var perB = await PerCompanyAsync(w.Admin, w.B, w.ProjectB);
        w.Admin.UseCompany(w.A);

        // ---- before any partner is marked as a group company: nothing is eliminated
        var s0 = await w.Admin.OkAsync(w.Admin.GetAsync<GroupSummary>("/api/group/summary"));
        Assert.Equal("VND", s0.CurrencyCode);
        Assert.Equal([w.A, w.B], s0.Companies.Select(c => c.CompanyId).Order());
        Assert.Equal(perA, s0.Companies.Single(c => c.CompanyId == w.A).Total); // same source as the company's own screens
        Assert.Equal(perB, s0.Companies.Single(c => c.CompanyId == w.B).Total);
        Assert.Equal(perA.Plus(perB), s0.Total);
        Assert.Equal(GroupFigures.Zero, s0.Eliminated);
        Assert.Equal(s0.Total, s0.Consolidated);
        Assert.Equal(1_000m, Assert.Single(s0.ForeignCurrencyCash).Balance); // USD listed apart, never converted or added
        Assert.Equal(150_000_000m, s0.Total.Cash);
        Assert.Contains("cần xác minh căn cứ", s0.Note);

        // ---- mark the partners as group companies (only companies the caller works in; same tenant)
        Assert.Equal(HttpStatusCode.BadRequest, (await w.Admin.PutAsync<IntercompanyPartnerDto>($"/api/group/intercompany-partners/{w.PartnerOfB}",
            new { linkedCompanyId = 999_999_999L })).Status);
        var linked = await w.Admin.OkAsync(w.Admin.PutAsync<IntercompanyPartnerDto>($"/api/group/intercompany-partners/{w.PartnerOfB}", new { linkedCompanyId = w.B }));
        Assert.Equal(w.B, linked.LinkedCompanyId);
        await w.Admin.OkAsync(w.Admin.PutAsync<IntercompanyPartnerDto>($"/api/group/intercompany-partners/{w.PartnerOfA}", new { linkedCompanyId = w.A }));
        Assert.Equal(2, (await w.Admin.OkAsync(w.Admin.GetAsync<List<IntercompanyPartnerDto>>("/api/group/intercompany-partners"))).Count);

        var s = await w.Admin.OkAsync(w.Admin.GetAsync<GroupSummary>("/api/group/summary"));
        var rowA = s.Companies.Single(c => c.CompanyId == w.A);
        var rowB = s.Companies.Single(c => c.CompanyId == w.B);
        Assert.Equal(perA, rowA.Total); // totals unchanged: the intercompany part is shown, not hidden
        Assert.Equal(perB, rowB.Total);
        Assert.Equal(4_000_000m, rowA.Intercompany.ReceivableOpen); // A's receivable from B
        Assert.Equal(4_000_000m, rowB.Intercompany.PayableOpen);    // B's payable to A
        Assert.Equal(4_000_000m, rowB.Intercompany.CostIncurred);   // B's cost bought from A
        Assert.Equal(0m, rowA.Intercompany.PayableOpen);
        Assert.Equal(0m, rowA.Intercompany.Cash + rowB.Intercompany.Cash);

        // A's revenue from B, as the ledger has it (same rows as the per-company report, filtered by the partner)
        await using (var db = f.OpenDb())
        {
            var revenueFromB = await db.ExecuteScalarAsync<decimal>(
                "SELECT ISNULL(SUM(Amount), 0) FROM rpt.vw_ProjectLedger WHERE CompanyId = @A AND Category = N'REVENUE' AND Stage = N'INCURRED' AND PartnerId = @p",
                new { w.A, p = w.PartnerOfB });
            Assert.Equal(revenueFromB, rowA.Intercompany.RevenueIncurred);
        }

        // the rule the report is built on: consolidated = Σ companies − Σ eliminations
        Assert.Equal(perA.Plus(perB), s.Total);
        Assert.Equal(rowA.Intercompany.Plus(rowB.Intercompany), s.Eliminated);
        Assert.Equal(perA.Plus(perB).Minus(s.Eliminated), s.Consolidated);
        Assert.Equal(s.Total.ReceivableOpen - 4_000_000m, s.Consolidated.ReceivableOpen);

        // ---- only one company in view: the other company is no longer "intercompany" for it
        var onlyA = await w.Admin.OkAsync(w.Admin.GetAsync<GroupSummary>($"/api/group/summary?companyIds={w.A}"));
        Assert.Equal(w.A, Assert.Single(onlyA.Companies).CompanyId);
        Assert.Equal(GroupFigures.Zero, onlyA.Eliminated);
        Assert.Equal(GroupService.NotSelected, Assert.Single(onlyA.Excluded).ExcludedReason);

        // ---- per project, with the company to trace back
        var projects = await w.Admin.OkAsync(w.Admin.GetAsync<GroupProjects>("/api/group/projects"));
        var pb = projects.Projects.Single(p => p.ProjectId == w.ProjectB);
        Assert.Equal((w.B, perB.CostIncurred, 4_000_000m), (pb.CompanyId, pb.CostIncurred, pb.IntercompanyCost));
        Assert.Equal(perA.RevenueIncurred, projects.Projects.Single(p => p.ProjectId == w.ProjectA).RevenueIncurred);
    }

    [Fact]
    public async Task A_user_sees_only_assigned_companies_where_the_permission_is_held()
    {
        var w = await WorldAsync();
        var directorRole = await TestData.RoleIdAsync(w.Admin, "DIRECTOR");
        var groupRole = (await w.Admin.OkAsync(w.Admin.PostAsync<RoleDetail>("/api/admin/roles", new
        {
            roleCode = TestData.Unique("GRP"), roleName = "Xem hợp nhất", description = (string?)null, permissions = new[] { Permissions.Group.ConsolidationView },
        }))).Id;

        // assigned to A only, tenant-wide permission: B never appears, not even when asked for by id or through the company header
        var onlyA = await UserAsync(w, [w.A], (directorRole, "TENANT", null));
        var companies = await onlyA.OkAsync(onlyA.GetAsync<List<GroupCompanyDto>>("/api/group/companies"));
        Assert.Equal([w.A], companies.Select(c => c.CompanyId));
        var asked = await onlyA.OkAsync(onlyA.GetAsync<GroupSummary>($"/api/group/summary?companyIds={w.A}&companyIds={w.B}"));
        Assert.Equal([w.A], asked.Companies.Select(c => c.CompanyId));
        Assert.DoesNotContain(asked.Excluded, c => c.CompanyId == w.B);
        Assert.DoesNotContain(w.B.ToString(), (await onlyA.GetAsync<GroupSummary>("/api/group/summary")).Body.Replace(w.A.ToString(), ""));
        var bOnly = await onlyA.OkAsync(onlyA.GetAsync<GroupSummary>($"/api/group/summary?companyIds={w.B}"));
        Assert.Empty(bOnly.Companies);
        Assert.Equal(GroupFigures.Zero, bOnly.Total);
        onlyA.UseCompany(w.B);
        Assert.Equal("COMPANY_FORBIDDEN", (await onlyA.GetAsync<GroupSummary>("/api/group/summary")).Error!.Code);
        onlyA.UseCompany(w.A);

        // assigned to A and B, permission at the scope of company A only: B is listed as excluded ("không có quyền xem"), its figures are not
        var scoped = await UserAsync(w, [w.A, w.B], (groupRole, "COMPANY", w.A));
        var s = await scoped.OkAsync(scoped.GetAsync<GroupSummary>("/api/group/summary"));
        Assert.Equal([w.A], s.Companies.Select(c => c.CompanyId));
        var excluded = Assert.Single(s.Excluded);
        Assert.Equal((w.B, GroupService.NoPermission, false), (excluded.CompanyId, excluded.ExcludedReason, excluded.Included));
        var full = await w.Admin.OkAsync(w.Admin.GetAsync<GroupSummary>("/api/group/summary"));
        Assert.Equal(full.Companies.Single(c => c.CompanyId == w.A).Total, s.Total);

        // the parent company assignment does not open the subsidiary: B has A as parent, a user of A alone still never sees B
        await using (var db = f.OpenDb())
            await db.ExecuteAsync("UPDATE core.Company SET ParentCompanyId = @A WHERE Id = @B", new { w.A, w.B });
        Assert.Equal([w.A], (await onlyA.OkAsync(onlyA.GetAsync<List<GroupCompanyDto>>("/api/group/companies"))).Select(c => c.CompanyId));

        // no permission at all: 403; marking group partners needs its own permission
        var none = await UserAsync(w, [w.A, w.B]);
        Assert.Equal(HttpStatusCode.Forbidden, (await none.GetAsync<GroupSummary>("/api/group/summary")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await onlyA.PutAsync<IntercompanyPartnerDto>($"/api/group/intercompany-partners/{w.PartnerOfB}",
            new { linkedCompanyId = w.A })).Status);
    }

    [Fact]
    public async Task Companies_with_different_bookkeeping_currencies_are_refused_not_converted()
    {
        var w = await WorldAsync();
        var usd = (await w.Admin.OkAsync(w.Admin.PostAsync<CompanyDto>("/api/admin/companies",
            new { companyCode = TestData.Unique("GU"), companyName = "Công ty con USD", baseCurrencyCode = "USD" }))).Id;
        var refused = await w.Admin.GetAsync<GroupSummary>("/api/group/summary");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.Status);
        Assert.Equal("GROUP_CURRENCY_MISMATCH", refused.Error!.Code);
        Assert.Equal("GROUP_CURRENCY_MISMATCH", (await w.Admin.GetAsync<GroupProjects>("/api/group/projects")).Error!.Code);

        // choosing companies with one currency works; the other company is listed as not selected
        var vnd = await w.Admin.OkAsync(w.Admin.GetAsync<GroupSummary>($"/api/group/summary?companyIds={w.A}&companyIds={w.B}"));
        Assert.Equal(2, vnd.Companies.Count);
        Assert.Equal((usd, GroupService.NotSelected), (Assert.Single(vnd.Excluded).CompanyId, vnd.Excluded[0].ExcludedReason));
        var usdOnly = await w.Admin.OkAsync(w.Admin.GetAsync<GroupSummary>($"/api/group/summary?companyIds={usd}"));
        Assert.Equal("USD", usdOnly.CurrencyCode);
    }
}
