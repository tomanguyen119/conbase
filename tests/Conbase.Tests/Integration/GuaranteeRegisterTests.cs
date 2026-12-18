using System.Net;
using Conbase.Application.Contracts;
using Conbase.Application.Partners;
using Conbase.Infrastructure.Jobs;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>Central guarantee register: scope, amendments with history, release / claim / expire rules, reminders once per stage.</summary>
[Collection("api")]
public class GuaranteeRegisterTests(ConbaseFactory f)
{
    private const string Url = "/api/guarantees";
    private static readonly DateOnly Today = Conbase.Infrastructure.Services.SystemClock.BusinessDate(DateTime.UtcNow);
    private static string D(DateOnly d) => d.ToString("yyyy-MM-dd");

    private static async Task<ContractDetail> ContractAsync(ApiClient admin, string type, long projectId, long partnerId) =>
        await admin.OkAsync(admin.PostAsync<ContractDetail>("/api/contracts", new
        {
            contractType = type, projectId, partnerId, contractName = "HĐ bảo lãnh " + TestData.Unique("BL"), currencyCode = "VND", originalValue = 1_000_000_000m,
            vatRate = 8m, advancePercent = 10m, retentionPercent = 5m, warrantyMonths = 12, pricingType = "LUMP_SUM",
        }));

    private static async Task<GuaranteeDto> AddAsync(ApiClient api, long contractId, string type, string no, decimal amount, DateOnly expiry)
    {
        var c = await api.OkAsync(api.PostAsync<ContractDetail>($"/api/contracts/{contractId}/guarantees", new
        {
            guaranteeType = type, issuingBank = "Vietinbank CN Hà Nội", guaranteeNo = no, amount, issueDate = D(Today.AddDays(-60)), expiryDate = D(expiry),
        }));
        return c.Guarantees.Single(g => g.GuaranteeNo == no);
    }

    [Fact]
    public async Task Register_lists_guarantees_in_scope_and_amendments_release_claim_and_expiry_follow_the_rules()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var other = await Fin.ActiveProjectAsync(f, admin, director);
        var supplier = await admin.OkAsync(admin.PostAsync<PartnerDetail>("/api/partners", new
        {
            partnerName = "Thầu phụ " + TestData.Unique("TP"), partnerType = "ORGANIZATION", isSupplier = true, isSubcontractor = true, status = "ACTIVE",
        }));
        var sub = await ContractAsync(admin, "SUBCONTRACT", project.Id, supplier.Id);
        var otherSub = await ContractAsync(admin, "SUBCONTRACT", other.Id, supplier.Id);
        var no = TestData.Unique("BLTU");
        var advance = await AddAsync(admin, sub.Id, "ADVANCE", no, 100_000_000m, Today.AddDays(20));
        var expired = await AddAsync(admin, sub.Id, "PERFORMANCE", TestData.Unique("BLTH"), 50_000_000m, Today.AddDays(-3));
        var hidden = await AddAsync(admin, otherSub.Id, "WARRANTY", TestData.Unique("BLBH"), 30_000_000m, Today.AddDays(200));

        // ---- the register: filter, attention (≤ 30 days or past expiry), direction (COST = received from the partner)
        var mine = await admin.OkAsync(admin.GetAsync<PagedResult<GuaranteeListItem>>($"{Url}?contractId={sub.Id}"));
        Assert.Equal(2, mine.Items.Count);
        var row = mine.Items.Single(x => x.Id == advance.Id);
        Assert.Equal(("COST", 20, "ACTIVE", sub.ContractNo, supplier.PartnerName), (row.Direction, row.DaysToExpiry, row.Status, row.ContractNo, row.PartnerName));
        var attention = await admin.OkAsync(admin.GetAsync<PagedResult<GuaranteeListItem>>($"{Url}?attention=true&pageSize=200&search={supplier.PartnerName}"));
        Assert.Equal(new[] { expired.Id, advance.Id }.Order(), attention.Items.Select(x => x.Id).Order());
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync<PagedResult<GuaranteeListItem>>($"{Url}?status=LOST")).Status);
        var summary = await admin.OkAsync(admin.GetAsync<GuaranteeSummary>($"{Url}/summary"));
        Assert.True(summary.ExpiringCount >= 1 && summary.OverdueCount >= 1 && summary.ReceivedAmount >= 180_000_000m);

        // ---- a buyer scoped to the project sees and manages only that project's guarantees; a site engineer (contract view only) only reads
        var pmUser = await TestData.CreateUserAsync(f, admin, "blpm", [("PROCUREMENT", "PROJECT", project.Id)]);
        var pm = await f.LoginAsync(pmUser.UserName, TestData.Password);
        var pmList = await pm.OkAsync(pm.GetAsync<PagedResult<GuaranteeListItem>>($"{Url}?pageSize=200"));
        Assert.Contains(pmList.Items, x => x.Id == advance.Id);
        Assert.DoesNotContain(pmList.Items, x => x.Id == hidden.Id);
        Assert.Equal(HttpStatusCode.NotFound, (await pm.GetAsync<GuaranteeDetail>($"{Url}/{hidden.Id}")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await pm.PostAsync<GuaranteeDetail>($"{Url}/{hidden.Id}/release", new { })).Status);
        Assert.True((await pm.OkAsync(pm.GetAsync<GuaranteeDetail>($"{Url}/{advance.Id}"))).CanManage);
        var engUser = await TestData.CreateUserAsync(f, admin, "blks", [("SITE_ENGINEER", "PROJECT", project.Id)]);
        var eng = await f.LoginAsync(engUser.UserName, TestData.Password);
        Assert.False((await eng.OkAsync(eng.GetAsync<GuaranteeDetail>($"{Url}/{advance.Id}"))).CanManage);
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.PostAsync<GuaranteeDetail>($"{Url}/{advance.Id}/extend", new { newExpiryDate = D(Today.AddDays(90)) })).Status);

        // ---- amendment: later expiry and / or a new amount, kept as history; never earlier, never "no change", never after expiry
        Assert.Equal(HttpStatusCode.BadRequest, (await pm.PostAsync<GuaranteeDetail>($"{Url}/{advance.Id}/extend", new { newExpiryDate = D(Today.AddDays(10)) })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await pm.PostAsync<GuaranteeDetail>($"{Url}/{advance.Id}/extend", new { })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await pm.PostAsync<GuaranteeDetail>($"{Url}/{advance.Id}/extend", new { newAmount = 0m })).Status);
        Assert.Equal("GUARANTEE_EXPIRED", (await pm.PostAsync<GuaranteeDetail>($"{Url}/{expired.Id}/extend", new { newExpiryDate = D(Today.AddDays(90)) })).Error!.Code);
        var ext = await pm.OkAsync(pm.PostAsync<GuaranteeDetail>($"{Url}/{advance.Id}/extend", new
        {
            amendmentNo = "SĐ-01", newExpiryDate = D(Today.AddDays(120)), newAmount = 60_000_000m, note = "Giảm theo phần tạm ứng đã thu hồi",
        }));
        Assert.Equal((D(Today.AddDays(120)), 60_000_000m, 1), (D(ext.Guarantee.ExpiryDate), ext.Guarantee.Amount, ext.Guarantee.ExtensionCount));
        var h = Assert.Single(ext.Extensions);
        Assert.Equal((Today.AddDays(20), 100_000_000m, "SĐ-01"), (h.OldExpiryDate, h.OldAmount, h.AmendmentNo));
        // the contract screen shows the amended values
        Assert.Equal(60_000_000m, (await admin.OkAsync(admin.GetAsync<ContractDetail>($"/api/contracts/{sub.Id}"))).Guarantees.Single(g => g.Id == advance.Id).Amount);

        // ---- expire only once past expiry; claim needs a reason and must be made before expiry
        Assert.Equal("GUARANTEE_NOT_EXPIRED", (await pm.PostAsync<GuaranteeDetail>($"{Url}/{advance.Id}/expire", new { })).Error!.Code);
        Assert.Equal(HttpStatusCode.BadRequest, (await pm.PostAsync<GuaranteeDetail>($"{Url}/{expired.Id}/claim", new { note = "Thầu phụ bỏ công trường" })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await pm.PostAsync<GuaranteeDetail>($"{Url}/{advance.Id}/claim", new { note = " " })).Status);
        var exp = await pm.OkAsync(pm.PostAsync<GuaranteeDetail>($"{Url}/{expired.Id}/expire", new { note = "Hết hạn, thầu phụ đã hoàn thành" }));
        Assert.Equal(("EXPIRED", Today), (exp.Guarantee.Status, exp.Guarantee.StatusDate));
        Assert.Equal("GUARANTEE_CLOSED", (await pm.PostAsync<GuaranteeDetail>($"{Url}/{expired.Id}/release", new { })).Error!.Code);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await pm.PostAsync<GuaranteeDetail>($"{Url}/{advance.Id}/claim", new { note = "x", date = D(Today.AddDays(1)) })).Status);
        var claimed = await pm.OkAsync(pm.PostAsync<GuaranteeDetail>($"{Url}/{advance.Id}/claim", new { note = "Thầu phụ không hoàn trả tạm ứng" }));
        Assert.Equal(("CLAIMED", "Thầu phụ không hoàn trả tạm ứng"), (claimed.Guarantee.Status, claimed.Guarantee.StatusNote));

        // ---- the contract screen's release goes through the same rules and stays pinned to its contract
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsync<ContractDetail>($"/api/contracts/{sub.Id}/guarantees/{hidden.Id}/release", null)).Status);
        var c = await admin.OkAsync(admin.PostAsync<ContractDetail>($"/api/contracts/{otherSub.Id}/guarantees/{hidden.Id}/release", null));
        Assert.Equal("RELEASED", c.Guarantees.Single(g => g.Id == hidden.Id).Status);

        await using var db = f.OpenDb();
        Assert.Equal(4, await db.ExecuteScalarAsync<int>("""
            SELECT COUNT(*) FROM core.AuditLog WHERE EntityName = N'ctr.Guarantee' AND EntityId IN @ids AND Action IN (N'EXTEND', N'EXPIRE', N'CLAIM', N'RELEASE')
            """, new { ids = new[] { advance.Id, expired.Id, hidden.Id } }));
    }

    [Fact]
    public async Task Reminders_go_once_per_stage_to_the_contract_owner_and_restart_after_an_extension()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var investor = await TestData.CreateInvestorAsync(admin);
        var revenue = await ContractAsync(admin, "INVESTOR", project.Id, investor.Id);
        var g = await AddAsync(admin, revenue.Id, "PERFORMANCE", TestData.Unique("BLTH"), 120_000_000m, Today.AddDays(25));
        var far = await AddAsync(admin, revenue.Id, "WARRANTY", TestData.Unique("BLBH"), 40_000_000m, Today.AddDays(400));
        Assert.Equal("REVENUE", (await admin.OkAsync(admin.GetAsync<GuaranteeDetail>($"{Url}/{g.Id}"))).Guarantee.Direction);

        // a person cannot run the reminders
        using (var scope = f.Services.CreateScope())
            await Assert.ThrowsAsync<ForbiddenException>(() => scope.ServiceProvider.GetRequiredService<GuaranteeService>().RunRemindersAsync());

        var scheduler = new ContractReminderScheduler(f.Services.GetRequiredService<IServiceScopeFactory>(), new JobOptions(), NullLogger<ContractReminderScheduler>.Instance);
        await scheduler.RunOnceAsync(CancellationToken.None);
        await scheduler.RunOnceAsync(CancellationToken.None); // same stage: not again
        await using var db = f.OpenDb();
        async Task<int> Notes(long id) => await db.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM core.Notification WHERE EntityName = N'ctr.Guarantee' AND EntityId = @id", new { id });
        Assert.Equal(1, await Notes(g.Id)); // the contract author (admin) – also the one who recorded it
        Assert.Equal(0, await Notes(far.Id));
        Assert.Equal("D30", await db.ExecuteScalarAsync<string>("SELECT LastReminderStage FROM ctr.Guarantee WHERE Id = @id", new { id = g.Id }));
        var title = await db.ExecuteScalarAsync<string>("SELECT TOP 1 Title FROM core.Notification WHERE EntityName = N'ctr.Guarantee' AND EntityId = @id", new { id = g.Id });
        Assert.Contains("còn 25 ngày", title);

        // 7 days before: one more; an amendment clears the stage so the new expiry is reminded again in its turn
        await db.ExecuteAsync("UPDATE ctr.Guarantee SET ExpiryDate = @d WHERE Id = @id", new { id = g.Id, d = Today.AddDays(5).ToDateTime(TimeOnly.MinValue) });
        await scheduler.RunOnceAsync(CancellationToken.None);
        Assert.Equal(2, await Notes(g.Id));
        await admin.OkAsync(admin.PostAsync<GuaranteeDetail>($"{Url}/{g.Id}/extend", new { newExpiryDate = D(Today.AddDays(28)) }));
        Assert.Null(await db.ExecuteScalarAsync<string?>("SELECT LastReminderStage FROM ctr.Guarantee WHERE Id = @id", new { id = g.Id }));
        await scheduler.RunOnceAsync(CancellationToken.None);
        Assert.Equal(3, await Notes(g.Id));

        Assert.Equal((null, "D30", "D7", "D7", "EXPIRED"), (GuaranteeService.StageOf(Today.AddDays(31), Today), GuaranteeService.StageOf(Today.AddDays(30), Today),
            GuaranteeService.StageOf(Today.AddDays(7), Today), GuaranteeService.StageOf(Today, Today), GuaranteeService.StageOf(Today.AddDays(-1), Today)));
    }

    [Fact]
    public async Task Bid_bonds_are_recorded_on_the_tender_package_and_follow_the_register_rules()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var investor = await TestData.CreateInvestorAsync(admin);
        var deadline = DateTime.UtcNow.AddDays(10);
        var tender = await admin.OkAsync(admin.PostAsync<Conbase.Application.Sales.TenderDetail>("/api/tenders", new
        {
            packageName = "Gói thầu BLDT " + TestData.Unique("GT"), investorPartnerId = investor.Id, estimatedValue = 20_000_000_000m, plannedBudget = 0m,
            bidSecurityAmount = 200_000_000m, submissionDeadline = deadline, contractType = "LUMP_SUM",
        }));
        var bondUrl = $"/api/tenders/{tender.Id}/bid-bonds";
        var no = TestData.Unique("BLDT");
        object Bond(object? amount = null, DateOnly? expiry = null, string? number = null) => new
        {
            issuingBank = "BIDV CN Sở Giao dịch 1", guaranteeNo = number ?? no, amount, issueDate = D(Today.AddDays(-2)), expiryDate = D(expiry ?? Today.AddDays(120)),
        };

        // amount: the package's bid security by default, never less; valid after the submission deadline; required fields; no duplicate
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<GuaranteeDetail>(bondUrl, Bond(amount: 150_000_000m))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<GuaranteeDetail>(bondUrl, Bond(expiry: Today.AddDays(5)))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<GuaranteeDetail>(bondUrl, new { issuingBank = "BIDV", guaranteeNo = "X" })).Status);
        var bond = await admin.OkAsync(admin.PostAsync<GuaranteeDetail>(bondUrl, Bond()));
        Assert.Equal(("BID", 200_000_000m, (long?)null, tender.Id, tender.PackageCode, "REVENUE", investor.Id, true),
            (bond.Guarantee.GuaranteeType, bond.Guarantee.Amount, bond.Guarantee.ContractId, bond.Guarantee.TenderPackageId, bond.Guarantee.TenderPackageCode,
             bond.Guarantee.Direction, bond.Guarantee.PartnerId, bond.CanManage));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<GuaranteeDetail>(bondUrl, Bond())).Status);
        var second = await admin.OkAsync(admin.PostAsync<GuaranteeDetail>(bondUrl, Bond(amount: 250_000_000m, number: TestData.Unique("BLDT"))));

        // listed in the register (filter by package) and counted as issued by the company
        var list = await admin.OkAsync(admin.GetAsync<PagedResult<GuaranteeListItem>>($"{Url}?tenderPackageId={tender.Id}"));
        Assert.Equal(new[] { bond.Guarantee.Id, second.Guarantee.Id }.Order(), list.Items.Select(x => x.Id).Order());
        var byType = await admin.OkAsync(admin.GetAsync<PagedResult<GuaranteeListItem>>($"{Url}?guaranteeType=BID&direction=REVENUE&pageSize=200&search={tender.PackageCode}"));
        Assert.Equal(2, byType.Items.Count);

        // a project manager (no tender rights) does not see bid bonds; a sales user scoped to another project sees them (packages are company-wide)
        var pmUser = await TestData.CreateUserAsync(f, admin, "bdpm", [("PROJECT_MANAGER", "PROJECT", project.Id)]);
        var pm = await f.LoginAsync(pmUser.UserName, TestData.Password);
        Assert.DoesNotContain((await pm.OkAsync(pm.GetAsync<PagedResult<GuaranteeListItem>>($"{Url}?pageSize=200"))).Items, x => x.TenderPackageId == tender.Id);
        Assert.Equal(HttpStatusCode.Forbidden, (await pm.GetAsync<GuaranteeDetail>($"{Url}/{bond.Guarantee.Id}")).Status);
        var other = await Fin.ActiveProjectAsync(f, admin, director);
        var salesUser = await TestData.CreateUserAsync(f, admin, "bdsl", [("SALES", "PROJECT", other.Id)]);
        var sales = await f.LoginAsync(salesUser.UserName, TestData.Password);
        Assert.Equal(2, (await sales.OkAsync(sales.GetAsync<PagedResult<GuaranteeListItem>>($"{Url}?tenderPackageId={tender.Id}"))).Items.Count);
        Assert.True((await sales.OkAsync(sales.GetAsync<GuaranteeDetail>($"{Url}/{bond.Guarantee.Id}"))).CanManage);

        // bid validity extended at the investor's request; released when the result is known
        var ext = await sales.OkAsync(sales.PostAsync<GuaranteeDetail>($"{Url}/{bond.Guarantee.Id}/extend", new { amendmentNo = "GH-01", newExpiryDate = D(Today.AddDays(150)) }));
        Assert.Equal(1, ext.Guarantee.ExtensionCount);

        // a package with a result takes no new bid bond; a lost package's bonds can only be released
        await using var db = f.OpenDb();
        await db.ExecuteAsync("UPDATE tnd.TenderPackage SET Status = N'LOST' WHERE Id = @id", new { id = tender.Id });
        Assert.Equal("TENDER_CLOSED", (await admin.PostAsync<GuaranteeDetail>(bondUrl, Bond(number: TestData.Unique("BLDT")))).Error!.Code);
        Assert.Equal("INVALID_STATUS", (await admin.PostAsync<GuaranteeDetail>($"{Url}/{second.Guarantee.Id}/extend", new { newExpiryDate = D(Today.AddDays(200)) })).Error!.Code);
        var released = await sales.OkAsync(sales.PostAsync<GuaranteeDetail>($"{Url}/{second.Guarantee.Id}/release", new { note = "Bên mời thầu trả lại sau khi có kết quả" }));
        Assert.Equal("RELEASED", released.Guarantee.Status);

        // the database refuses a contract-less guarantee that is not a bid bond, and one tied to both a contract and a package
        await Assert.ThrowsAnyAsync<Microsoft.Data.SqlClient.SqlException>(() => db.ExecuteAsync("""
            INSERT ctr.Guarantee(TenantId, ContractId, TenderPackageId, GuaranteeType, IssuingBank, GuaranteeNo, Amount, IssueDate, ExpiryDate, Status)
            SELECT TenantId, NULL, Id, N'PERFORMANCE', N'X', N'X', 1, '2026-01-01', '2026-02-01', N'ACTIVE' FROM tnd.TenderPackage WHERE Id = @id
            """, new { id = tender.Id }));

        // reminders reach the package owner like contract guarantees
        await db.ExecuteAsync("UPDATE tnd.TenderPackage SET Status = N'SUBMITTED' WHERE Id = @id", new { id = tender.Id });
        await db.ExecuteAsync("UPDATE ctr.Guarantee SET ExpiryDate = @d WHERE Id = @id", new { id = bond.Guarantee.Id, d = Today.AddDays(6).ToDateTime(TimeOnly.MinValue) });
        var scheduler = new ContractReminderScheduler(f.Services.GetRequiredService<IServiceScopeFactory>(), new JobOptions(), NullLogger<ContractReminderScheduler>.Instance);
        await scheduler.RunOnceAsync(CancellationToken.None);
        var title = await db.ExecuteScalarAsync<string>("SELECT TOP 1 Title FROM core.Notification WHERE EntityName = N'ctr.Guarantee' AND EntityId = @id",
            new { id = bond.Guarantee.Id });
        Assert.Contains($"gói thầu {tender.PackageCode}", title);
        Assert.Equal(2, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.AuditLog WHERE EntityName = N'ctr.Guarantee' AND Action = N'ADD_BID_BOND' AND EntityId IN @ids",
            new { ids = new[] { bond.Guarantee.Id, second.Guarantee.Id } }));
    }

    /// <summary>Simulation finding: a guarantee 25 days from expiry, seen by a company-scope accountant (list attention + summary).</summary>
    [Fact]
    public async Task Guarantee_25_days_from_expiry_needs_attention_for_a_company_scope_accountant()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var investor = await TestData.CreateInvestorAsync(admin);
        var main = await ContractAsync(admin, "INVESTOR", project.Id, investor.Id);
        var soon = await AddAsync(admin, main.Id, "ADVANCE", TestData.Unique("BLTU"), 100_000_000m, Today.AddDays(25));
        var later = await AddAsync(admin, main.Id, "PERFORMANCE", TestData.Unique("BLTH"), 100_000_000m, Today.AddDays(365));
        var user = await TestData.CreateUserAsync(f, admin, "ktbl", [("ACCOUNTANT", "COMPANY", null)]);
        var kt = await f.LoginAsync(user.UserName, TestData.Password);

        var all = await kt.OkAsync(kt.GetAsync<PagedResult<GuaranteeListItem>>($"{Url}?projectId={project.Id}&pageSize=100"));
        Assert.Equal(new[] { soon.Id, later.Id }.Order(), all.Items.Select(x => x.Id).Order());
        var attention = await kt.OkAsync(kt.GetAsync<PagedResult<GuaranteeListItem>>($"{Url}?projectId={project.Id}&attention=true&pageSize=100"));
        Assert.Equal(soon.Id, Assert.Single(attention.Items).Id);
        var summary = await kt.OkAsync(kt.GetAsync<GuaranteeSummary>($"{Url}/summary"));
        Assert.True(summary.ExpiringCount >= 1);
    }
}
