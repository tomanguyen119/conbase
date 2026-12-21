using Conbase.Tests.Infrastructure;
using Dapper;
using Microsoft.Data.SqlClient;
using Xunit;

namespace Conbase.Tests.Database;

/// <summary>
/// Proves the anti-duplication / financial-integrity guards are enforced by the DATABASE itself,
/// so no code path (present or future) can bypass them.
/// </summary>
[Collection("api")]
public class SchemaGuardTests(ConbaseFactory f)
{
    private sealed record Ctx(long TenantId, long CompanyId, long UserId, long CurrencyId, long PartnerId, long ProjectId);

    private async Task<Ctx> SetupAsync(SqlConnection db, SqlTransaction tx)
    {
        var t = await db.QuerySingleAsync<(long TenantId, long CompanyId, long UserId, long CurrencyId)>(
            "SELECT TOP 1 c.TenantId, c.Id, u.Id, c.BaseCurrencyId FROM core.Company c JOIN core.AppUser u ON u.TenantId = c.TenantId AND u.IsTenantAdmin = 1 ORDER BY c.Id", transaction: tx);
        var code = Guid.NewGuid().ToString("N")[..10];
        var partner = await db.ExecuteScalarAsync<long>(
            "INSERT core.Partner(TenantId, PartnerCode, PartnerName, IsInvestor, IsSupplier) OUTPUT inserted.Id VALUES (@TenantId, @code, N'P', 1, 1)",
            new { t.TenantId, code }, tx);
        var project = await db.ExecuteScalarAsync<long>(
            "INSERT prj.Project(TenantId, CompanyId, ProjectCode, ProjectName, InvestorPartnerId, CurrencyId) OUTPUT inserted.Id VALUES (@TenantId, @CompanyId, @code, N'P', @partner, @CurrencyId)",
            new { t.TenantId, t.CompanyId, code, partner, t.CurrencyId }, tx);
        return new Ctx(t.TenantId, t.CompanyId, t.UserId, t.CurrencyId, partner, project);
    }

    private static async Task<SqlException> ExpectSqlError(Func<Task> act) => await Assert.ThrowsAsync<SqlException>(act);

    [Fact]
    public async Task Accepted_quantity_can_never_exceed_contract_plus_variation()
    {
        await using var db = f.OpenDb();
        await using var tx = db.BeginTransaction();
        var c = await SetupAsync(db, tx);
        var boq = await db.ExecuteScalarAsync<long>("""
            INSERT est.Boq(TenantId, CompanyId, BoqNo, BoqName, BoqType, ProjectId, CurrencyId) OUTPUT inserted.Id VALUES (@TenantId, @CompanyId, N'B1', N'BOQ', N'CONTRACT', @ProjectId, @CurrencyId)
            """, c, tx);
        var item = await db.ExecuteScalarAsync<long>("INSERT est.BoqItem(TenantId, BoqId, ItemNo, ItemType, Description, Quantity, UnitPrice) OUTPUT inserted.Id VALUES (@TenantId, @boq, N'1', N'WORK', N'Bê tông', 100, 1000000)",
            new { c.TenantId, boq }, tx);
        var contract = await db.ExecuteScalarAsync<long>("""
            INSERT ctr.Contract(TenantId, CompanyId, ContractNo, ContractName, ContractType, Direction, ProjectId, PartnerId, CurrencyId, OriginalValue)
            OUTPUT inserted.Id VALUES (@TenantId, @CompanyId, N'HD1', N'HĐ', N'SUBCONTRACT', N'COST', @ProjectId, @PartnerId, @CurrencyId, 100000000)
            """, c, tx);
        var line = await db.ExecuteScalarAsync<long>("INSERT ctr.ContractLine(TenantId, ContractId, BoqItemId, ContractQuantity, VariationQuantity, UnitPrice) OUTPUT inserted.Id VALUES (@TenantId, @contract, @item, 100, 10, 1000000)",
            new { c.TenantId, contract, item }, tx);

        await db.ExecuteAsync("UPDATE ctr.ContractLine SET AcceptedQuantity = 110 WHERE Id = @line", new { line }, tx);
        var ex = await ExpectSqlError(() => db.ExecuteAsync("UPDATE ctr.ContractLine SET AcceptedQuantity = 110.000001 WHERE Id = @line", new { line }, tx));
        Assert.Equal(547, ex.Number); // CHECK constraint
        Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM ctr.ContractLine WHERE Id = @line", new { line }, tx));
    }

    [Fact]
    public async Task One_acceptance_can_only_be_claimed_once()
    {
        await using var db = f.OpenDb();
        await using var tx = db.BeginTransaction();
        var c = await SetupAsync(db, tx);
        var contract = await db.ExecuteScalarAsync<long>("""
            INSERT ctr.Contract(TenantId, CompanyId, ContractNo, ContractName, ContractType, Direction, ProjectId, PartnerId, CurrencyId)
            OUTPUT inserted.Id VALUES (@TenantId, @CompanyId, N'HD2', N'HĐ', N'INVESTOR', N'REVENUE', @ProjectId, @PartnerId, @CurrencyId)
            """, c, tx);
        var acc = await db.ExecuteScalarAsync<long>("""
            INSERT acp.Acceptance(TenantId, CompanyId, AcceptanceNo, AcceptanceType, ProjectId, ContractId, AcceptanceDate)
            OUTPUT inserted.Id VALUES (@TenantId, @CompanyId, N'NT1', N'INVESTOR', @ProjectId, @contract, '2026-03-01')
            """, new { c.TenantId, c.CompanyId, c.ProjectId, contract }, tx);
        long Claim(int period) => db.ExecuteScalar<long>("""
            INSERT acp.PaymentClaim(TenantId, CompanyId, ClaimNo, ContractId, ProjectId, Direction, PeriodNo, ClaimDate)
            OUTPUT inserted.Id VALUES (@TenantId, @CompanyId, @no, @contract, @ProjectId, N'RECEIVABLE', @period, '2026-03-05')
            """, new { c.TenantId, c.CompanyId, no = $"TT{period}", contract, c.ProjectId, period }, tx);
        var claim1 = Claim(1);
        var claim2 = Claim(2);
        await db.ExecuteAsync("INSERT acp.PaymentClaimAcceptance(TenantId, ClaimId, AcceptanceId, Amount) VALUES (@TenantId, @claim1, @acc, 1)", new { c.TenantId, claim1, acc }, tx);
        var ex = await ExpectSqlError(() => db.ExecuteAsync("INSERT acp.PaymentClaimAcceptance(TenantId, ClaimId, AcceptanceId, Amount) VALUES (@TenantId, @claim2, @acc, 1)", new { c.TenantId, claim2, acc }, tx));
        Assert.Equal(2601, ex.Number); // unique index

        // same period twice on one contract is also blocked
        var dupPeriod = await ExpectSqlError(() => Task.FromResult(Claim(1)));
        Assert.Equal(2601, dupPeriod.Number);
    }

    [Fact]
    public async Task Payable_can_not_be_overpaid_or_over_scheduled_and_source_is_unique()
    {
        await using var db = f.OpenDb();
        await using var tx = db.BeginTransaction();
        var c = await SetupAsync(db, tx);
        var inv = await db.ExecuteScalarAsync<long>("""
            INSERT fin.ApInvoice(TenantId, CompanyId, InvoiceNo, InvoiceSeries, InvoiceDate, PartnerId, ProjectId, SubtotalAmount, VatAmount)
            OUTPUT inserted.Id VALUES (@TenantId, @CompanyId, N'0000123', N'1C26TAA', '2026-03-01', @PartnerId, @ProjectId, 100000000, 8000000)
            """, c, tx);
        string PayableSql(string no) => $"""
            INSERT fin.Payable(TenantId, CompanyId, PayableNo, PartnerId, ProjectId, SourceType, ApInvoiceId, Description, Amount, DueDate)
            OUTPUT inserted.Id VALUES (@TenantId, @CompanyId, N'{no}', @PartnerId, @ProjectId, N'AP_INVOICE', @inv, N'HĐ 123', 108000000, '2026-04-01')
            """;
        var payable = await db.ExecuteScalarAsync<long>(PayableSql("CN1"), new { c.TenantId, c.CompanyId, c.PartnerId, c.ProjectId, inv }, tx);
        Assert.Equal(2601, (await ExpectSqlError(() => db.ExecuteScalarAsync<long>(PayableSql("CN2"), new { c.TenantId, c.CompanyId, c.PartnerId, c.ProjectId, inv }, tx))).Number);

        await db.ExecuteAsync("UPDATE fin.Payable SET ScheduledAmount = 58000000, PaidAmount = 50000000 WHERE Id = @payable", new { payable }, tx);
        Assert.Equal(547, (await ExpectSqlError(() => db.ExecuteAsync("UPDATE fin.Payable SET ScheduledAmount = 58000001 WHERE Id = @payable", new { payable }, tx))).Number);
        var open = await db.ExecuteScalarAsync<decimal>("SELECT OpenAmount FROM fin.Payable WHERE Id = @payable", new { payable }, tx);
        Assert.Equal(58000000m, open);
    }

    [Fact]
    public async Task Project_ledger_never_double_counts_the_same_source()
    {
        await using var db = f.OpenDb();
        await using var tx = db.BeginTransaction();
        var c = await SetupAsync(db, tx);
        const string sql = """
            INSERT fin.ProjectLedger(TenantId, CompanyId, ProjectId, Category, Stage, EntryDate, Amount, SourceType, SourceId, SourceLineId)
            VALUES (@TenantId, @CompanyId, @ProjectId, N'COST', N'INCURRED', '2026-03-01', 5000000, N'STOCK_ISSUE', 42, 1)
            """;
        await db.ExecuteAsync(sql, c, tx);
        Assert.Equal(2601, (await ExpectSqlError(() => db.ExecuteAsync(sql, c, tx))).Number);
        // the same source may still appear once per stage (commitment → incurred → settled)
        await db.ExecuteAsync(sql.Replace("N'INCURRED'", "N'COMMITTED'"), c, tx);
    }

    [Fact]
    public async Task Soft_deleted_codes_can_be_reused_but_live_duplicates_cannot()
    {
        await using var db = f.OpenDb();
        await using var tx = db.BeginTransaction();
        var c = await SetupAsync(db, tx);
        const string ins = "INSERT core.Partner(TenantId, PartnerCode, PartnerName, IsSupplier) VALUES (@TenantId, N'DUPCODE', N'X', 1)";
        await db.ExecuteAsync(ins, c, tx);
        Assert.Equal(2601, (await ExpectSqlError(() => db.ExecuteAsync(ins, c, tx))).Number);
        await db.ExecuteAsync("UPDATE core.Partner SET IsDeleted = 1 WHERE TenantId = @TenantId AND PartnerCode = N'DUPCODE'", c, tx);
        await db.ExecuteAsync(ins, c, tx);
    }

    [Fact]
    public async Task International_material_code_requires_a_classification_system()
    {
        await using var db = f.OpenDb();
        await using var tx = db.BeginTransaction();
        var c = await SetupAsync(db, tx);
        var cat = await db.ExecuteScalarAsync<long>("INSERT mat.Category(TenantId, CategoryCode, CategoryName) OUTPUT inserted.Id VALUES (@TenantId, N'XM', N'Xi măng')", c, tx);
        var uom = await db.ExecuteScalarAsync<long>("SELECT Id FROM mat.Uom WHERE UomCode = N'BAO' AND TenantId IS NULL", transaction: tx);
        var mat = await db.ExecuteScalarAsync<long>("""
            INSERT mat.Material(TenantId, MaterialCode, MaterialName, CategoryId, BaseUomId, NormalizedKey)
            OUTPUT inserted.Id VALUES (@TenantId, N'VT-0001', N'Xi măng PCB40', @cat, @uom, N'XIMANG|PCB40|50KG')
            """, new { c.TenantId, cat, uom }, tx);
        var ex = await ExpectSqlError(() => db.ExecuteAsync(
            "INSERT mat.MaterialCode(TenantId, MaterialId, CodeType, Code) VALUES (@TenantId, @mat, N'INTERNATIONAL', N'30111601')", new { c.TenantId, mat }, tx));
        Assert.Equal(547, ex.Number);
        // duplicate material by normalized key is blocked
        Assert.Equal(2601, (await ExpectSqlError(() => db.ExecuteAsync("""
            INSERT mat.Material(TenantId, MaterialCode, MaterialName, CategoryId, BaseUomId, NormalizedKey)
            VALUES (@TenantId, N'VT-0002', N'Xi măng PCB 40', @cat, @uom, N'XIMANG|PCB40|50KG')
            """, new { c.TenantId, cat, uom }, tx))).Number);
    }

    [Fact]
    public async Task Migrations_are_recorded_and_schema_is_complete()
    {
        await using var db = f.OpenDb();
        Assert.True(await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.SchemaVersion") >= 4);
        Assert.Equal(400, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM sys.tables WHERE schema_id <> SCHEMA_ID('dbo')")); // 358 + V086 2 + V087 5 + V088 1 + V089 1 + V090 5 + V091 5 + V092 1 + V095 1 + V098 2 + V107 1 + V113 1 + V114 1 + V115 2 + V120 2 + V123 2 + V124 3 + V125 5 + V127 2
        // every FK column is indexed (except audit columns)
        var unindexed = await db.ExecuteScalarAsync<int>("""
            SELECT COUNT(*) FROM sys.foreign_key_columns fkc
            JOIN sys.columns col ON col.object_id = fkc.parent_object_id AND col.column_id = fkc.parent_column_id
            WHERE col.name NOT IN ('CreatedBy', 'UpdatedBy', 'TenantId', 'CompanyId')
              AND NOT EXISTS (SELECT 1 FROM sys.index_columns ic WHERE ic.object_id = fkc.parent_object_id AND ic.column_id = fkc.parent_column_id AND ic.key_ordinal = 1)
            """);
        Assert.Equal(0, unindexed);
    }
}
