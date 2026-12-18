using Conbase.Application.Finance;
using Conbase.Tests.Infrastructure;
using Dapper;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>V097: acceptance line amounts are rounded to the contract currency's minor unit (VND: whole đồng), so claims and payables are too.</summary>
[Collection("api")]
public class AcceptanceAmountRoundingTests(ConbaseFactory f)
{
    [Fact]
    public async Task Acceptance_amount_is_whole_dong_and_the_claim_follows()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var boq = await Procurement.ApprovedBoqAsync(admin, director, project.Id);
        var a1 = boq.Items.Single(i => i.ItemNo == "A.1");
        var (sub, _) = await Commercial.SupplierAsync(f, admin, "Thầu phụ làm tròn", "SUBCONTRACTOR");
        var contract = await Fin.ContractAsync(admin, director, "SUBCONTRACT", project.Id, sub.PartnerId, [(a1.Id, 60m, 1_234_567m)], 8m, 0m, 0m);

        // 12.345 m3 × 1,234,567 = 15,240,729.615 → 15,240,730 đồng
        var acc = await Fin.ApprovedAcceptanceAsync(admin, director, "SUBCONTRACTOR", project.Id, contract.Id, a1.Id, 12.345m);
        Assert.Equal(15_240_730m, acc.TotalAmount);
        Assert.Equal(15_240_730m, Assert.Single(acc.Lines).Amount);
        await using (var db = f.OpenDb())
            Assert.Equal((byte?)0, await db.ExecuteScalarAsync<byte?>("SELECT AmountDecimals FROM acp.AcceptanceLine WHERE AcceptanceId = @id", new { id = acc.Id }));

        var claim = await admin.OkAsync(admin.PostAsync<ClaimDetail>("/api/payment-claims", new { contractId = contract.Id, acceptanceIds = new[] { acc.Id } }));
        Assert.Equal(15_240_730m, claim.GrossAmount);
        Assert.Equal(decimal.Round(claim.NetAmount, 0), claim.NetAmount);
    }
}
