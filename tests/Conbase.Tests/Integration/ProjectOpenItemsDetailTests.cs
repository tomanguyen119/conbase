using Conbase.Application.Contracts;
using Conbase.Application.Projects;
using Conbase.Tests.Infrastructure;
using Dapper;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// W2-06: the refusal PROJECT_HAS_OPEN_ITEMS lists the open documents (kind → "id|số|trạng thái") in the error details so the web page can show
/// and link them, not only their counts in the message.
/// </summary>
[Collection("api")]
public class ProjectOpenItemsDetailTests(ConbaseFactory f)
{
    [Fact]
    public async Task Refusal_to_complete_lists_each_open_document()
    {
        var admin = await f.LoginAsync();
        var investor = await TestData.CreateInvestorAsync(admin);
        var project = await TestData.CreateProjectAsync(admin, investor.Id);
        var contract = await admin.OkAsync(admin.PostAsync<ContractDetail>("/api/contracts", new
        {
            contractType = "INVESTOR", projectId = project.Id, partnerId = investor.Id, contractName = "Hợp đồng " + TestData.Unique("C"), signedDate = "2026-01-10",
            currencyCode = "VND", originalValue = 1_000_000_000m, vatRate = 8m, advancePercent = 0m, retentionPercent = 5m, warrantyMonths = 12, pricingType = "LUMP_SUM",
        }));
        var p = new { id = project.Id, contractId = contract.Id, no = TestData.Unique("D") };
        long acceptanceId, claimId, ncrId;
        await using (var db = f.OpenDb())
        {
            await db.ExecuteAsync("UPDATE prj.Project SET Status = N'ACTIVE' WHERE Id = @id", p);
            acceptanceId = await db.ExecuteScalarAsync<long>("""
                INSERT acp.Acceptance(TenantId, CompanyId, AcceptanceNo, AcceptanceType, ProjectId, AcceptanceDate, Status)
                OUTPUT INSERTED.Id SELECT TenantId, CompanyId, N'NT-' + @no, N'WORK', Id, '2026-06-01', N'PENDING_APPROVAL' FROM prj.Project WHERE Id = @id
                """, p);
            claimId = await db.ExecuteScalarAsync<long>("""
                INSERT acp.PaymentClaim(TenantId, CompanyId, ClaimNo, ContractId, ProjectId, Direction, PeriodNo, ClaimDate, Status)
                OUTPUT INSERTED.Id SELECT TenantId, CompanyId, N'TT-' + @no, @contractId, Id, N'RECEIVABLE', 1, '2026-06-02', N'SUBMITTED' FROM prj.Project WHERE Id = @id
                """, p);
            ncrId = await db.ExecuteScalarAsync<long>("""
                INSERT ops.NonConformance(TenantId, CompanyId, ProjectId, NcrNo, Description, Severity, Status)
                OUTPUT INSERTED.Id SELECT TenantId, CompanyId, Id, N'NCR-' + @no, N'Nứt dầm', N'MAJOR', N'OPEN' FROM prj.Project WHERE Id = @id
                """, p);
            await db.ExecuteAsync("""
                INSERT acp.FinalSettlement(TenantId, CompanyId, ContractId, SettlementDate, ContractValue, VariationValue, AcceptedValue, PaidValue, RetentionValue, FinalValue, Status)
                SELECT TenantId, CompanyId, @contractId, '2026-06-03', 0, 0, 0, 0, 0, 0, N'DRAFT' FROM prj.Project WHERE Id = @id
                """, p);
        }

        var blocked = await admin.PostAsync<ProjectDetail>($"/api/projects/{project.Id}/status", new { status = "COMPLETED" });
        Assert.Equal("PROJECT_HAS_OPEN_ITEMS", blocked.Error?.Code);
        Assert.Contains("1 biên bản nghiệm thu", blocked.Error!.Message); // the counts stay in the message
        var d = blocked.Error.Details;
        Assert.NotNull(d);
        Assert.Equal([$"{acceptanceId}|NT-{p.no}|PENDING_APPROVAL"], d!["acceptances"]);
        Assert.Equal([$"{claimId}|TT-{p.no}|SUBMITTED"], d["paymentClaims"]);
        Assert.Equal([$"{ncrId}|NCR-{p.no}|OPEN"], d["ncrs"]);
        Assert.Equal([$"{contract.Id}|{contract.ContractNo}|DRAFT"], d["finalSettlements"]);

        // only the kinds still open are listed
        await using (var db = f.OpenDb())
        {
            await db.ExecuteAsync("UPDATE acp.Acceptance SET Status = N'APPROVED' WHERE ProjectId = @id", p);
            await db.ExecuteAsync("UPDATE acp.PaymentClaim SET Status = N'CERTIFIED' WHERE ProjectId = @id", p);
            await db.ExecuteAsync("UPDATE acp.FinalSettlement SET Status = N'APPROVED' WHERE ContractId = @contractId", p);
        }
        var still = await admin.PostAsync<ProjectDetail>($"/api/projects/{project.Id}/status", new { status = "COMPLETED" });
        Assert.Equal("PROJECT_HAS_OPEN_ITEMS", still.Error?.Code);
        Assert.Equal(["ncrs"], still.Error!.Details!.Keys.ToArray());
    }
}
