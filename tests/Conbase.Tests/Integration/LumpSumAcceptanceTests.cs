using Conbase.Application.Contracts;
using Conbase.Application.Finance;
using Conbase.Tests.Infrastructure;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// V072: a contract without BOQ lines (lump sum) is accepted by value, stage by stage. The cumulative value – approved plus waiting for approval – never
/// exceeds the contract value (original + approved variations); the approved value is posted INCURRED and can be claimed like any acceptance.
/// </summary>
[Collection("api")]
public class LumpSumAcceptanceTests(ConbaseFactory f)
{
    [Fact]
    public async Task Lump_sum_subcontract_is_accepted_by_stage_value_up_to_the_contract_value()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var (sub, _) = await Commercial.SupplierAsync(f, admin, "Thầu phụ trọn gói", "SUBCONTRACTOR");
        var c = await admin.OkAsync(admin.PostAsync<ContractDetail>("/api/contracts", new
        {
            contractType = "SUBCONTRACT", projectId = project.Id, partnerId = sub.PartnerId, contractName = "Thi công hoàn thiện trọn gói " + TestData.Unique("C"),
            signedDate = "2026-01-10", currencyCode = "VND", originalValue = 500_000_000m, vatRate = 8m, advancePercent = 0m, retentionPercent = 5m,
            warrantyMonths = 12, pricingType = "LUMP_SUM",
            paymentTerms = new object[] { new { description = "Theo giai đoạn nghiệm thu", termType = "PROGRESS", percent = 100m, dueDays = 15 } },
        }));
        c = await admin.OkAsync(admin.PostAsync<ContractDetail>($"/api/contracts/{c.Id}/submit", null));
        await Commercial.ApproveAsync(director, c.WorkflowInstanceId!.Value);
        c = await admin.OkAsync(admin.GetAsync<ContractDetail>($"/api/contracts/{c.Id}"));
        Assert.Equal(("ACTIVE", 0, 500_000_000m), (c.Status, c.Lines.Count, c.CurrentValue));

        object Body(params (string Stage, decimal Value)[] stages) => new
        {
            acceptanceType = "SUBCONTRACTOR", projectId = project.Id, contractId = c.Id,
            lines = stages.Select(s => new { boqItemId = (long?)null, quantity = s.Value, note = (string?)null, description = s.Stage }).ToArray(),
        };

        // a stage needs its description, and a BOQ item cannot be named on a contract without BOQ lines
        var noStage = await admin.PostAsync<AcceptanceDetail>("/api/acceptances", Body(("", 100_000_000m)));
        Assert.True(noStage.Error!.Details!.ContainsKey("lines[0].description"));
        var boq = await Procurement.ApprovedBoqAsync(admin, director, project.Id);
        var withItem = await admin.PostAsync<AcceptanceDetail>("/api/acceptances", new
        {
            acceptanceType = "SUBCONTRACTOR", projectId = project.Id, contractId = c.Id, lines = new[] { new { boqItemId = boq.Items[0].Id, quantity = 1m, note = (string?)null } },
        });
        Assert.True(withItem.Error!.Details!.ContainsKey("lines[0].boqItemId"));
        // more than the contract value is refused at once
        Assert.Equal("ACCEPTANCE_EXCEEDS_CONTRACT", (await admin.PostAsync<AcceptanceDetail>("/api/acceptances", Body(("Toàn bộ", 500_000_001m)))).Error!.Code);

        // stage 1: two parts, 200 M in all, approved → INCURRED cost
        var a1 = await admin.OkAsync(admin.PostAsync<AcceptanceDetail>("/api/acceptances", Body(("Trát tường tầng 1–3", 120_000_000m), ("Sơn bả tầng 1–3", 80_000_000m))));
        Assert.Equal(200_000_000m, a1.TotalAmount);
        Assert.All(a1.Lines, l => Assert.Null(l.BoqItemId));
        Assert.Equal(new[] { "Trát tường tầng 1–3", "Sơn bả tầng 1–3" }, a1.Lines.Select(l => l.Description));
        a1 = await admin.OkAsync(admin.PostAsync<AcceptanceDetail>($"/api/acceptances/{a1.Id}/submit", null));
        await Commercial.ApproveAsync(director, a1.WorkflowInstanceId!.Value);
        a1 = await admin.OkAsync(admin.GetAsync<AcceptanceDetail>($"/api/acceptances/{a1.Id}"));
        Assert.Equal(("APPROVED", 200_000_000m), (a1.Status, a1.LedgerIncurred));
        Assert.Equal((0m, 120_000_000m), (a1.Lines[0].PreviousQuantity, a1.Lines[1].PreviousQuantity));
        Assert.Equal(200_000_000m, (await admin.OkAsync(admin.GetAsync<ContractDetail>($"/api/contracts/{c.Id}"))).LumpSumAccepted);

        // stage 2 waits for approval: 250 M; a third draft of 100 M would take the total past 500 M
        var a2 = await admin.OkAsync(admin.PostAsync<AcceptanceDetail>("/api/acceptances", Body(("Hoàn thiện tầng 4–6", 250_000_000m))));
        a2 = await admin.OkAsync(admin.PostAsync<AcceptanceDetail>($"/api/acceptances/{a2.Id}/submit", null));
        Assert.Equal("ACCEPTANCE_EXCEEDS_CONTRACT", (await admin.PostAsync<AcceptanceDetail>("/api/acceptances", Body(("Hoàn thiện mái", 100_000_000m)))).Error!.Code);
        var a3 = await admin.OkAsync(admin.PostAsync<AcceptanceDetail>("/api/acceptances", Body(("Hoàn thiện mái", 50_000_000m))));
        Assert.Equal(50_000_000m, a3.TotalAmount);

        // the stage-1 acceptance is claimed like any other: 200 M gross, 5 % retention, 8 % VAT
        var claim = await admin.OkAsync(admin.PostAsync<ClaimDetail>("/api/payment-claims", new { contractId = c.Id, acceptanceIds = new[] { a1.Id } }));
        Assert.Equal((200_000_000m, 10_000_000m), (claim.GrossAmount, claim.RetentionAmount));

        // a contract with accepted value cannot be terminated (it is liquidated instead)
        var terminate = await admin.PostAsync<ContractDetail>($"/api/contracts/{c.Id}/status", new { status = "TERMINATED", reason = "Thử chấm dứt" });
        Assert.Equal("CONTRACT_HAS_ACCEPTANCE", terminate.Error!.Code);
    }
}
