using System.Net;
using Conbase.Application.Contracts;
using Conbase.Application.Finance;
using Conbase.Tests.Infrastructure;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>BUG-KT-02 (contract side): a paid contract advance must stay recoverable from the contract value not yet claimed.</summary>
[Collection("api")]
public class ContractAdvanceRecoveryTests(ConbaseFactory f)
{
    private static async Task<AcceptanceDetail> AcceptanceAsync(ApiClient admin, ApiClient director, long projectId, long contractId, long boqItemId, decimal qty)
    {
        var a = await admin.OkAsync(admin.PostAsync<AcceptanceDetail>("/api/acceptances", new
        {
            acceptanceType = "SUBCONTRACTOR", projectId, contractId, lines = new[] { new { boqItemId, quantity = qty } },
        }));
        a = await admin.OkAsync(admin.PostAsync<AcceptanceDetail>($"/api/acceptances/{a.Id}/submit", null));
        await Commercial.ApproveAsync(director, a.WorkflowInstanceId!.Value);
        return a;
    }

    [Fact]
    public async Task Claim_must_recover_what_the_rest_of_the_contract_cannot()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var accountant = await Fin.AccountantAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var boq = await Procurement.ApprovedBoqAsync(admin, director, project.Id);
        var a1 = boq.Items.Single(i => i.ItemNo == "A.1");
        var (sub, _) = await Commercial.SupplierAsync(f, admin, "Thầu phụ tạm ứng", "SUBCONTRACTOR");
        // 60 m3 × 1.2M = 72M; advance 10 % = 7.2M, retention 5 %, VAT 8 %
        var contract = await Fin.ContractAsync(admin, director, "SUBCONTRACT", project.Id, sub.PartnerId, [(a1.Id, 60m, 1_200_000m)], 8m, 10m, 5m);
        var advance = await admin.OkAsync(admin.PostAsync<PayableDetail>($"/api/contracts/{contract.Id}/advance", new { }));
        var bank = await Fin.BankAsync(admin, 500_000_000m);
        var plan = await Fin.ApprovedPlanAsync(admin, director, advance.Id, advance.Amount, bank.Id);
        var order = await admin.OkAsync(admin.PostAsync<PaymentOrderDto>($"/api/payment-plans/{plan.Id}/lines/{plan.Lines.Single().Id}/order", new { }));
        await admin.OkAsync(admin.PostAsync<PaymentOrderDto>($"/api/payment-orders/{order.Id}/sent", null));
        await accountant.OkAsync(accountant.PostAsync<PaymentOrderDto>($"/api/payment-orders/{order.Id}/confirm", new { bankReference = TestData.Unique("FT") }));

        // 55 m3 = 66M claimed: only 6M of the contract stays unclaimed, so at least 7.2M − 6M = 1.2M must be recovered now
        var acc1 = await AcceptanceAsync(admin, director, project.Id, contract.Id, a1.Id, 55m);
        var none = await admin.PostAsync<ClaimDetail>("/api/payment-claims", new { contractId = contract.Id, acceptanceIds = new[] { acc1.Id }, advanceRecovery = 0m });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, none.Status);
        Assert.Equal("ADVANCE_NOT_RECOVERED", none.Error!.Code);
        var preview = await admin.OkAsync(admin.PostAsync<ClaimPreview>("/api/payment-claims/preview", new { contractId = contract.Id, acceptanceIds = new[] { acc1.Id } }));
        Assert.Equal(6_600_000m, preview.AdvanceRecovery); // the contract's 10 % already covers it
        var claim1 = await admin.OkAsync(admin.PostAsync<ClaimDetail>("/api/payment-claims", new { contractId = contract.Id, acceptanceIds = new[] { acc1.Id }, advanceRecovery = 1_200_000m }));
        Assert.Equal(1_200_000m, claim1.AdvanceRecovery);

        // the last 5 m3 (6M): the remaining 6M advance must be recovered in full; the default does it
        var acc2 = await AcceptanceAsync(admin, director, project.Id, contract.Id, a1.Id, 5m);
        Assert.Equal("ADVANCE_NOT_RECOVERED", (await admin.PostAsync<ClaimDetail>("/api/payment-claims", new
        {
            contractId = contract.Id, acceptanceIds = new[] { acc2.Id }, advanceRecovery = 600_000m,
        })).Error!.Code);
        preview = await admin.OkAsync(admin.PostAsync<ClaimPreview>("/api/payment-claims/preview", new { contractId = contract.Id, acceptanceIds = new[] { acc2.Id } }));
        Assert.Equal((6_000_000m, 6_000_000m), (preview.AdvanceOutstanding, preview.AdvanceRecovery));
    }
}
