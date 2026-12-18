using System.Net;
using Conbase.Application.Contracts;
using Conbase.Application.Projects;
using Conbase.Application.Sales;
using Conbase.Tests.Infrastructure;
using Dapper;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// Won tender → project → investor contract: the project is created from the package, the first investor contract becomes the project's contract,
/// the project's contract value follows that contract (variations included), and the link is checked on the server.
/// </summary>
[Collection("api")]
public class ProjectContractLinkTests(ConbaseFactory f)
{
    private static object ContractBody(long projectId, long partnerId, string type, decimal value, long? tenderPackageId = null) => new
    {
        contractType = type, projectId, partnerId, contractName = "Hợp đồng " + TestData.Unique("C"), signedDate = "2026-01-10", currencyCode = "VND",
        originalValue = value, vatRate = 8m, advancePercent = 0m, retentionPercent = 5m, warrantyMonths = 12, pricingType = "LUMP_SUM", tenderPackageId,
    };

    private static object ProjectBody(long investorId, string name) => new
    {
        projectName = name, investorPartnerId = investorId, contractValue = 1m, budgetAmount = 0m, currencyCode = "VND", location = "Bình Dương",
    };

    [Fact]
    public async Task Won_tender_creates_the_project_and_its_investor_contract_drives_the_contract_value()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var investor = await TestData.CreateInvestorAsync(admin);
        var otherInvestor = await TestData.CreateInvestorAsync(admin);
        var opp = await admin.OkAsync(admin.PostAsync<OpportunityDetail>("/api/crm/opportunities", new
        {
            opportunityName = "Cơ hội " + TestData.Unique("O"), customerPartnerId = investor.Id, estimatedValue = 50_000_000_000m, winProbability = 50m,
        }));
        var tender = await admin.OkAsync(admin.PostAsync<TenderDetail>("/api/tenders", new
        {
            packageName = "Gói xây lắp " + TestData.Unique("T"), opportunityId = opp.Id, investorPartnerId = investor.Id, estimatedValue = 50_000_000_000m, plannedBudget = 0m,
            bidSecurityAmount = 0m, submissionDeadline = DateTime.UtcNow.AddDays(5), contractType = "LUMP_SUM",
        }));

        // not won yet → refused
        Assert.Equal("TENDER_NOT_WON", (await admin.PostAsync<ProjectDetail>($"/api/tenders/{tender.Id}/project", ProjectBody(investor.Id, "x"))).Error!.Code);
        await using (var db = f.OpenDb())
            await db.ExecuteAsync("UPDATE tnd.TenderPackage SET Status = N'WON', BidPrice = 48000000000, ResultDate = '2026-12-01' WHERE Id = @id", new { id = tender.Id });

        // the investor always comes from the package, whatever the request says
        var project = await admin.OkAsync(admin.PostAsync<ProjectDetail>($"/api/tenders/{tender.Id}/project", ProjectBody(otherInvestor.Id, "Dự án từ gói thầu")));
        Assert.Equal((investor.Id, "PLANNING"), (project.InvestorPartnerId, project.Status));
        Assert.Null(project.InvestorContract);
        Assert.Equal(project.Id, (await admin.OkAsync(admin.GetAsync<TenderDetail>($"/api/tenders/{tender.Id}"))).ProjectId);
        Assert.Equal("TENDER_HAS_PROJECT", (await admin.PostAsync<ProjectDetail>($"/api/tenders/{tender.Id}/project", ProjectBody(investor.Id, "lần 2"))).Error!.Code);
        // the opportunity records the project it turned into
        Assert.Equal(opp.Id, project.OpportunityId);
        Assert.Equal(project.Id, (await admin.OkAsync(admin.GetAsync<OpportunityDetail>($"/api/crm/opportunities/{opp.Id}"))).ConvertedProjectId);

        // contract for the package: must be on the package's project and with the package's investor
        var elsewhere = await TestData.CreateProjectAsync(admin, investor.Id);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await admin.PostAsync<ContractDetail>("/api/contracts", ContractBody(elsewhere.Id, investor.Id, "INVESTOR", 1m, tender.Id))).Status);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await admin.PostAsync<ContractDetail>("/api/contracts", ContractBody(project.Id, otherInvestor.Id, "MAIN_CONTRACTOR", 1m, tender.Id))).Status);

        // first investor contract of the project → linked automatically, value copied
        var main = await admin.OkAsync(admin.PostAsync<ContractDetail>("/api/contracts", ContractBody(project.Id, investor.Id, "INVESTOR", 48_000_000_000m, tender.Id)));
        project = await admin.OkAsync(admin.GetAsync<ProjectDetail>($"/api/projects/{project.Id}"));
        Assert.Equal((main.Id, 48_000_000_000m), (project.InvestorContract!.Id, project.ContractValue));

        // the typed contract value is ignored while a contract is linked
        var edit = new
        {
            projectCode = project.ProjectCode, projectName = project.ProjectName, investorPartnerId = investor.Id, contractValue = 5m, budgetAmount = 0m, currencyCode = "VND",
            opportunityId = project.OpportunityId, rowVersion = project.RowVersion,
        };
        project = await admin.OkAsync(admin.PutAsync<ProjectDetail>($"/api/projects/{project.Id}", edit));
        Assert.Equal(48_000_000_000m, project.ContractValue);
        // changing the investor away from the contract's party is refused
        var wrongInvestor = await admin.PutAsync<ProjectDetail>($"/api/projects/{project.Id}", new
        {
            projectCode = project.ProjectCode, projectName = project.ProjectName, investorPartnerId = otherInvestor.Id, contractValue = 0m, budgetAmount = 0m,
            currencyCode = "VND", rowVersion = project.RowVersion,
        });
        Assert.Equal(HttpStatusCode.BadRequest, wrongInvestor.Status);

        // a second investor contract does not steal the link
        var second = await admin.OkAsync(admin.PostAsync<ContractDetail>("/api/contracts", ContractBody(project.Id, investor.Id, "INVESTOR", 2_000_000_000m)));
        Assert.Equal(main.Id, (await admin.OkAsync(admin.GetAsync<ProjectDetail>($"/api/projects/{project.Id}"))).InvestorContract!.Id);

        // approved variation → project value follows the contract
        main = await admin.OkAsync(admin.PostAsync<ContractDetail>($"/api/contracts/{main.Id}/submit", null));
        await Commercial.ApproveAsync(director, main.WorkflowInstanceId!.Value);
        var variation = await admin.OkAsync(admin.PostAsync<VariationDetail>($"/api/contracts/{main.Id}/variations", new
        {
            title = "Bổ sung hạng mục cổng", variationType = "ADDITION", reason = "CĐT yêu cầu", timeImpactDays = 0,
            lines = new[] { new { boqItemId = (long?)null, description = "Cổng chính", quantity = 1m, unitPrice = 1_500_000_000m } },
        }));
        variation = await admin.OkAsync(admin.PostAsync<VariationDetail>($"/api/variations/{variation.Id}/submit", null));
        await Commercial.ApproveAsync(director, variation.WorkflowInstanceId!.Value);
        project = await admin.OkAsync(admin.GetAsync<ProjectDetail>($"/api/projects/{project.Id}"));
        Assert.Equal((49_500_000_000m, 49_500_000_000m), (project.ContractValue, project.InvestorContract!.CurrentValue));

        // switch manually to the second contract, then clear: the last value stays
        project = await admin.OkAsync(admin.PutAsync<ProjectDetail>($"/api/projects/{project.Id}/investor-contract", new { contractId = second.Id }));
        Assert.Equal((second.Id, 2_000_000_000m), (project.InvestorContract!.Id, project.ContractValue));
        project = await admin.OkAsync(admin.PutAsync<ProjectDetail>($"/api/projects/{project.Id}/investor-contract", new { contractId = (long?)null }));
        Assert.Null(project.InvestorContract);
        Assert.Equal(2_000_000_000m, project.ContractValue);
    }

    [Fact]
    public async Task Link_is_checked_on_the_server_and_a_cancelled_contract_is_unlinked()
    {
        var admin = await f.LoginAsync();
        var investor = await TestData.CreateInvestorAsync(admin);
        var mainContractor = await TestData.CreateInvestorAsync(admin);
        var project = await TestData.CreateProjectAsync(admin, investor.Id);
        var other = await TestData.CreateProjectAsync(admin, investor.Id);
        var (supplier, _) = await Commercial.SupplierAsync(f, admin, "NCC liên kết");

        var foreign = await admin.OkAsync(admin.PostAsync<ContractDetail>("/api/contracts", ContractBody(other.Id, investor.Id, "INVESTOR", 3_000_000_000m)));
        var supply = await admin.OkAsync(admin.PostAsync<ContractDetail>("/api/contracts", ContractBody(project.Id, supplier.PartnerId, "SUPPLY", 1_000_000m)));
        // MAIN_CONTRACTOR contract with a party that is not the project's main contractor: not linked automatically, refused manually
        var withMain = await admin.OkAsync(admin.PostAsync<ContractDetail>("/api/contracts", ContractBody(project.Id, mainContractor.Id, "MAIN_CONTRACTOR", 7_000_000_000m)));
        var p = await admin.OkAsync(admin.GetAsync<ProjectDetail>($"/api/projects/{project.Id}"));
        Assert.Null(p.InvestorContract);
        Assert.Equal(12_500_000_000m, p.ContractValue);

        foreach (var bad in new long[] { foreign.Id, supply.Id, withMain.Id, long.MaxValue })
            Assert.Equal(HttpStatusCode.BadRequest,
                (await admin.PutAsync<ProjectDetail>($"/api/projects/{project.Id}/investor-contract", new { contractId = bad })).Status);

        // a user without project update rights cannot link
        var viewer = await TestData.CreateUserAsync(f, admin, "lnkview", [("VIEWER", "TENANT", null)]);
        var viewerApi = await f.LoginAsync(viewer.UserName, TestData.Password);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await viewerApi.PutAsync<ProjectDetail>($"/api/projects/{project.Id}/investor-contract", new { contractId = (long?)null })).Status);

        // the first INVESTOR contract with the investor is linked; cancelling it clears the link
        var main = await admin.OkAsync(admin.PostAsync<ContractDetail>("/api/contracts", ContractBody(project.Id, investor.Id, "INVESTOR", 9_000_000_000m)));
        p = await admin.OkAsync(admin.GetAsync<ProjectDetail>($"/api/projects/{project.Id}"));
        Assert.Equal((main.Id, 9_000_000_000m), (p.InvestorContract!.Id, p.ContractValue));
        await admin.OkAsync(admin.PostAsync<ContractDetail>($"/api/contracts/{main.Id}/status", new { status = "CANCELLED", reason = "Ký lại" }));
        p = await admin.OkAsync(admin.GetAsync<ProjectDetail>($"/api/projects/{project.Id}"));
        Assert.Null(p.InvestorContract);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await admin.PutAsync<ProjectDetail>($"/api/projects/{project.Id}/investor-contract", new { contractId = main.Id })).Status);
    }
}
