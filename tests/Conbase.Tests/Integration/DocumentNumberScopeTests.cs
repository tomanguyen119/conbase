using Dapper;
using Conbase.Tests.Infrastructure;
using Microsoft.Data.SqlClient;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// Document numbers come from core.NumberSequence, one counter per company. A unique key on a document number of a company-owned table must therefore
/// be per company: keyed on (TenantId, No) a second company of the tenant draws "…-00001" again and can never create the document (V096).
/// </summary>
[Collection("api")]
public class DocumentNumberScopeTests(ConbaseFactory f)
{
    [Fact]
    public async Task Every_unique_document_number_of_a_company_table_is_unique_per_company()
    {
        await using var cn = new SqlConnection(f.ConnectionString);
        var offenders = (await cn.QueryAsync<string>("""
            SELECT s.name + N'.' + t.name + N' ' + i.name
            FROM sys.indexes i
            JOIN sys.tables t ON t.object_id = i.object_id
            JOIN sys.schemas s ON s.schema_id = t.schema_id
            WHERE i.is_unique = 1 AND i.is_primary_key = 0
              AND EXISTS (SELECT 1 FROM sys.columns c WHERE c.object_id = t.object_id AND c.name = N'CompanyId')
              -- keyed on the tenant and a document number only (keys narrower than the company – project, partner, file … – are fine)
              AND (SELECT COUNT(*) FROM sys.index_columns ic WHERE ic.object_id = i.object_id AND ic.index_id = i.index_id AND ic.is_included_column = 0) = 2
              AND EXISTS (SELECT 1 FROM sys.index_columns ic JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
                          WHERE ic.object_id = i.object_id AND ic.index_id = i.index_id AND ic.is_included_column = 0 AND c.name = N'TenantId')
              AND EXISTS (SELECT 1 FROM sys.index_columns ic JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
                          WHERE ic.object_id = i.object_id AND ic.index_id = i.index_id AND ic.is_included_column = 0 AND c.name LIKE N'%No')
            ORDER BY 1
            """)).ToList();
        Assert.Empty(offenders);
    }

    [Fact]
    public async Task The_five_tables_fixed_by_V096_are_keyed_on_company_and_number_and_liquidations_carry_their_contract_company()
    {
        await using var cn = new SqlConnection(f.ConnectionString);
        await cn.OpenAsync();
        await using var tx = (SqlTransaction)await cn.BeginTransactionAsync();
        foreach (var (table, column) in new[] { ("inv.ReceiptDiscrepancy", "DiscrepancyNo"), ("fin.SupplierPaymentRequest", "RequestNo"),
                                                ("fin.ExpenseRequest", "RequestNo"), ("sec.ExportApprovalRequest", "RequestNo") })
        {
            var keys = await cn.QueryAsync<string>("""
                SELECT c.name FROM sys.indexes i
                JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id AND ic.is_included_column = 0
                JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
                WHERE i.object_id = OBJECT_ID(@table) AND i.is_unique = 1 AND i.is_primary_key = 0
                  AND EXISTS (SELECT 1 FROM sys.index_columns k JOIN sys.columns kc ON kc.object_id = k.object_id AND kc.column_id = k.column_id
                              WHERE k.object_id = i.object_id AND k.index_id = i.index_id AND kc.name = @column)
                ORDER BY ic.key_ordinal
                """, new { table, column }, tx);
            Assert.Equal(["CompanyId", column], keys);
        }
        // ctr.Liquidation carries its contract's company and is unique on (CompanyId, LiquidationNo)
        var liqKeys = await cn.QueryAsync<string>("""
            SELECT c.name FROM sys.indexes i
            JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id AND ic.is_included_column = 0
            JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
            WHERE i.object_id = OBJECT_ID(N'ctr.Liquidation') AND i.name = N'UX_ctr_Liquidation_No' ORDER BY ic.key_ordinal
            """, transaction: tx);
        Assert.Equal(["CompanyId", "LiquidationNo"], liqKeys);
        Assert.Equal(0, await cn.ExecuteScalarAsync<int>("""
            SELECT COUNT(*) FROM ctr.Liquidation l JOIN ctr.Contract c ON c.Id = l.ContractId WHERE l.CompanyId <> c.CompanyId
            """, transaction: tx));
        await tx.RollbackAsync();
    }
}
