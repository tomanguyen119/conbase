using Conbase.Tests.Infrastructure;
using Dapper;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// BAD-025 (BAD-P08): đối chiếu tiến độ – hiện trường – nghiệm thu theo WBS định giá theo BOQ của hợp đồng doanh thu (CĐT) – BOQ loại CONTRACT hoặc BOQ có
/// hạng mục nằm trong hợp đồng REVENUE của dự án. BOQ thi công (CONSTRUCTION) và BOQ khác gắn cùng WBS không cộng thêm (lỗi cộng hai lần của W2-05). WBS chỉ
/// có BOQ thi công: không định giá, báo "chưa có BOQ hợp đồng" (NoContractBoq). Kiểu đọc phản hồi khai báo cục bộ để test biên dịch được trên mã cũ.
/// </summary>
[Collection("api")]
public class ReconciliationContractBoqTests(ConbaseFactory f)
{
    private sealed record ReconRow(long? WbsItemId, string? WbsCode, string? WbsName, decimal BoqValue, decimal SiteValue, decimal SitePercent,
        decimal InternalAcceptedValue, bool NoContractBoq);
    private sealed record Recon(long ProjectId, List<ReconRow> Rows);

    private static async Task<long> WbsAsync(ApiClient api, long projectId, string code, long? parentId = null)
    {
        var p = await api.OkAsync(api.PostAsync<Conbase.Application.Construction.ProjectProgress>($"/api/projects/{projectId}/wbs",
            new { parentId, wbsCode = code, wbsName = "Hạng mục " + code, weight = 1m }));
        return p.Items.Single(i => i.WbsCode == code).Id;
    }

    [Fact]
    public async Task Reconciliation_values_quantities_at_the_revenue_contract_boq_only()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var boq = await Procurement.ApprovedBoqAsync(admin, director, project.Id); // BOQ hợp đồng (CONTRACT): A.1 100 × 2 000 000, A.2 20 × 1 200 000
        var a1 = boq.Items.Single(i => i.ItemNo == "A.1").Id;
        var a2 = boq.Items.Single(i => i.ItemNo == "A.2").Id;
        var wA = await WbsAsync(admin, project.Id, "A");
        var wA1 = await WbsAsync(admin, project.Id, "A1", wA);
        var wB = await WbsAsync(admin, project.Id, "B");
        var wE = await WbsAsync(admin, project.Id, "E");
        long c1, v1;
        await using (var db = f.OpenDb())
        {
            await db.ExecuteAsync("UPDATE est.BoqItem SET WbsItemId = @wA1 WHERE Id IN (@a1, @a2)", new { wA1, a1, a2 });
            long Boq(string type) => db.ExecuteScalar<long>("""
                INSERT est.Boq(TenantId, CompanyId, BoqNo, BoqName, BoqType, ProjectId, CurrencyId, Status)
                OUTPUT inserted.Id SELECT TenantId, CompanyId, @no, N'BOQ ' + @type, @type, Id, CurrencyId, N'APPROVED' FROM prj.Project WHERE Id = @Id
                """, new { no = TestData.Unique("BQ"), type, project.Id });
            long Item(long boqId, string no, decimal qty, decimal price, long? wbs) => db.ExecuteScalar<long>("""
                INSERT est.BoqItem(TenantId, BoqId, ItemNo, ItemType, Description, Quantity, UnitPrice, WbsItemId)
                OUTPUT inserted.Id SELECT TenantId, Id, @no, N'WORK', N'Công việc ' + @no, @qty, @price, @wbs FROM est.Boq WHERE Id = @boqId
                """, new { boqId, no, qty, price, wbs });
            // construction BOQ of the same work on A1 (re-estimated), and a construction-only item on B, and one without WBS: none of them is valued
            var construction = Boq("CONSTRUCTION");
            c1 = Item(construction, "C.1", 100m, 1_800_000m, wA1);
            Item(construction, "C.2", 50m, 1_000_000m, wB);
            Item(construction, "C.3", 10m, 500_000m, null);
            // an item of another BOQ that the revenue (investor) contract takes: valued; the same kind of item not on that contract: not valued
            var variation = Boq("VARIATION");
            v1 = Item(variation, "V.1", 10m, 3_000_000m, wA1);
            Item(variation, "V.2", 5m, 4_000_000m, wA1);
            var contract = await db.ExecuteScalarAsync<long>("""
                INSERT ctr.Contract(TenantId, CompanyId, ContractNo, ContractName, ContractType, Direction, ProjectId, PartnerId, CurrencyId, OriginalValue)
                OUTPUT inserted.Id SELECT TenantId, CompanyId, @no, N'HĐ CĐT', N'INVESTOR', N'REVENUE', Id, InvestorPartnerId, CurrencyId, 30000000 FROM prj.Project WHERE Id = @Id
                """, new { no = TestData.Unique("HD"), project.Id });
            await db.ExecuteAsync("""
                INSERT ctr.ContractLine(TenantId, ContractId, BoqItemId, ContractQuantity, VariationQuantity, UnitPrice)
                SELECT TenantId, Id, @v1, 10, 0, 3000000 FROM ctr.Contract WHERE Id = @contract
                """, new { v1, contract });
            var u = await db.ExecuteScalarAsync<long>("SELECT TOP 1 Id FROM core.AppUser ORDER BY Id");
            foreach (var (item, qty) in new[] { (a1, 40m), (c1, 30m) })
                await db.ExecuteAsync("""
                    INSERT ops.ProgressEntry(TenantId, CompanyId, ProjectId, BoqItemId, EntryDate, Quantity, ReportedBy, VerifiedBy, Status)
                    SELECT p.TenantId, p.CompanyId, p.Id, @item, CAST(SYSUTCDATETIME() AS date), @qty, @u, @u, N'VERIFIED' FROM prj.Project p WHERE p.Id = @Id
                    """, new { item, qty, u, project.Id });
        }

        var r = await admin.OkAsync(admin.GetAsync<Recon>($"/api/acceptances/progress-reconciliation/{project.Id}"));
        var leaf = r.Rows.Single(x => x.WbsItemId == wA1);
        // contract BOQ 224 000 000 + V.1 on the investor contract 30 000 000; site: A.1 40 × 2 000 000 (C.1's 30 is a construction quantity)
        Assert.Equal((254_000_000m, 80_000_000m, 31.5m, false), (leaf.BoqValue, leaf.SiteValue, leaf.SitePercent, leaf.NoContractBoq));
        Assert.Equal((254_000_000m, 80_000_000m), (r.Rows.Single(x => x.WbsItemId == wA).BoqValue, r.Rows.Single(x => x.WbsItemId == wA).SiteValue));
        // only a construction BOQ on B: not valued, flagged
        var b = r.Rows.Single(x => x.WbsItemId == wB);
        Assert.Equal((0m, 0m, true), (b.BoqValue, b.SiteValue, b.NoContractBoq));
        // nothing mapped to E: zero, not flagged
        var e = r.Rows.Single(x => x.WbsItemId == wE);
        Assert.Equal((0m, false), (e.BoqValue, e.NoContractBoq));
        // a construction item without WBS does not make a "Chưa gắn WBS" row
        Assert.DoesNotContain(r.Rows, x => x.WbsItemId is null);
    }
}
