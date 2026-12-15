using Conbase.Application.Abstractions;
using Conbase.Application.Finance;
using Conbase.Infrastructure.Data;

namespace Conbase.Infrastructure.Repositories;

public sealed class ApInvoiceLineRepository(IDbSession db) : RepositoryBase(db), IApInvoiceLineRepository
{
    public async Task<IReadOnlyList<ApInvoiceLineDto>> LinesAsync(long invoiceId)
    {
        using var g = await MultiAsync("""
            SELECT l.Id, l.[LineNo], l.Description, l.UomText, l.Quantity, l.UnitPrice, l.VatRate, l.Amount, l.VatAmount
            FROM fin.ApInvoiceLine l WHERE l.ApInvoiceId = @invoiceId ORDER BY l.[LineNo];

            SELECT m.InvoiceLineId, m.Id, m.PoLineId, pl.[LineNo] AS PoLineNo, mt.MaterialCode, mt.MaterialName, uo.UomCode, m.Quantity, m.Amount
            FROM fin.ApInvoiceLineMatch m JOIN fin.ApInvoiceLine l ON l.Id = m.InvoiceLineId
            JOIN pur.PurchaseOrderLine pl ON pl.Id = m.PoLineId JOIN mat.Material mt ON mt.Id = pl.MaterialId JOIN mat.Uom uo ON uo.Id = pl.UomId
            WHERE l.ApInvoiceId = @invoiceId ORDER BY pl.[LineNo], m.Id;
            """, new { invoiceId });
        var lines = (await g.ReadAsync<ApInvoiceLineDto>()).ToList();
        var matches = (await g.ReadAsync<MatchRow>()).ToLookup(m => m.InvoiceLineId);
        return lines.Select(l => l with
        {
            Matches = matches[l.Id].Select(m => new ApInvoiceMatchDto(m.Id, m.PoLineId, m.PoLineNo, m.MaterialCode, m.MaterialName, m.UomCode, m.Quantity, m.Amount))
                .ToList(),
        }).ToList();
    }

    public sealed record MatchRow(long InvoiceLineId, long Id, long PoLineId, int PoLineNo, string MaterialCode, string MaterialName, string UomCode,
        decimal Quantity, decimal Amount);

    public async Task<IReadOnlyList<InvoiceLineRef>> LineRefsAsync(long invoiceId) =>
        (await QueryAsync<InvoiceLineRef>("SELECT Id, Amount FROM fin.ApInvoiceLine WHERE ApInvoiceId = @invoiceId ORDER BY [LineNo]", new { invoiceId })).ToList();

    /// <summary>Order lines with what other live (not cancelled) invoices already matched to them.</summary>
    public async Task<IReadOnlyList<PoLineForInvoice>> PoLinesAsync(long tenantId, long poId, long? excludeInvoiceId) =>
        (await QueryAsync<PoLineForInvoice>("""
            SELECT pl.Id, pl.[LineNo], mt.MaterialCode, mt.MaterialName, uo.UomCode, pl.Quantity, pl.UnitPrice,
                   CAST(pl.ReceivedQuantity - pl.ReturnedQuantity AS decimal(19,6)) AS NetReceived,
                   CAST(ISNULL(x.Qty, 0) AS decimal(19,6)) AS MatchedElsewhere, CAST(ISNULL(x.Amt, 0) AS decimal(19,4)) AS MatchedAmountElsewhere
            FROM pur.PurchaseOrderLine pl JOIN pur.PurchaseOrder po ON po.Id = pl.PoId
            JOIN mat.Material mt ON mt.Id = pl.MaterialId JOIN mat.Uom uo ON uo.Id = pl.UomId
            OUTER APPLY (SELECT SUM(m.Quantity) AS Qty, SUM(m.Amount) AS Amt
                         FROM fin.ApInvoiceLineMatch m JOIN fin.ApInvoiceLine il ON il.Id = m.InvoiceLineId JOIN fin.ApInvoice i ON i.Id = il.ApInvoiceId
                         WHERE m.PoLineId = pl.Id AND i.IsDeleted = 0 AND i.Status <> N'CANCELLED'
                           AND (@excludeInvoiceId IS NULL OR i.Id <> @excludeInvoiceId)) x
            WHERE po.TenantId = @tenantId AND pl.PoId = @poId AND po.IsDeleted = 0
            ORDER BY pl.[LineNo]
            """, new { tenantId, poId, excludeInvoiceId })).ToList();

    public async Task ReplaceLinesAsync(long tenantId, long invoiceId, IReadOnlyList<CleanInvoiceLine> lines, long userId)
    {
        await ExecAsync("""
            DELETE m FROM fin.ApInvoiceLineMatch m JOIN fin.ApInvoiceLine l ON l.Id = m.InvoiceLineId WHERE l.ApInvoiceId = @invoiceId;
            DELETE FROM fin.ApInvoiceLine WHERE ApInvoiceId = @invoiceId;
            """, new { invoiceId });
        foreach (var l in lines)
        {
            var lineId = await ScalarAsync<long>("""
                INSERT fin.ApInvoiceLine(TenantId, ApInvoiceId, [LineNo], Description, UomText, Quantity, UnitPrice, VatRate, Amount, VatAmount, CreatedBy)
                OUTPUT inserted.Id
                VALUES (@tenantId, @invoiceId, @LineNo, @Description, @UomText, @Quantity, @UnitPrice, @VatRate, @Amount, @VatAmount, @userId)
                """, new { tenantId, invoiceId, l.LineNo, l.Description, l.UomText, l.Quantity, l.UnitPrice, l.VatRate, l.Amount, l.VatAmount, userId });
            await InsertMatchesAsync(tenantId, lineId, l.Matches, userId);
        }
    }

    public async Task<bool> ReplaceMatchesAsync(long tenantId, long invoiceId, byte[] rowVersion,
        IReadOnlyDictionary<long, IReadOnlyList<ApInvoiceMatchInput>> matches, long userId)
    {
        // touching the invoice bumps its row version: two people matching the same invoice cannot overwrite each other silently
        var touched = await ExecAsync("""
            UPDATE fin.ApInvoice SET UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @invoiceId AND RowVersion = @rowVersion AND Status <> N'CANCELLED' AND IsDeleted = 0
            """, new { invoiceId, rowVersion, userId });
        if (touched != 1) return false;
        foreach (var (lineId, list) in matches)
        {
            await ExecAsync("""
                DELETE m FROM fin.ApInvoiceLineMatch m JOIN fin.ApInvoiceLine l ON l.Id = m.InvoiceLineId
                WHERE m.InvoiceLineId = @lineId AND l.ApInvoiceId = @invoiceId
                """, new { lineId, invoiceId });
            await InsertMatchesAsync(tenantId, lineId, list, userId);
        }
        return true;
    }

    private async Task InsertMatchesAsync(long tenantId, long lineId, IReadOnlyList<ApInvoiceMatchInput> matches, long userId)
    {
        foreach (var m in matches)
            await ExecAsync("""
                INSERT fin.ApInvoiceLineMatch(TenantId, InvoiceLineId, PoLineId, Quantity, Amount, CreatedBy)
                VALUES (@tenantId, @lineId, @PoLineId, @Quantity, @Amount, @userId)
                """, new { tenantId, lineId, m.PoLineId, m.Quantity, m.Amount, userId });
    }
}
