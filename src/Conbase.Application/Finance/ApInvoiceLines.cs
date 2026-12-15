using Conbase.Application.Admin;
using Conbase.Shared;

namespace Conbase.Application.Finance;

// ------------------------------------------------------------------ supplier invoice lines (V035)
/// <summary>Part of an invoice line attributed to an order line; Quantity is in the ORDER line's unit (converted by the user when units differ).</summary>
public sealed record ApInvoiceMatchInput(long PoLineId, decimal Quantity, decimal Amount);

/// <summary>A line as printed on the supplier's invoice. VatAmount null = computed from VatRate (rounded to the đồng).</summary>
public sealed record ApInvoiceLineInput(string? Description, string? UomText, decimal? Quantity, decimal? UnitPrice, decimal? VatRate, decimal Amount,
    decimal? VatAmount, IReadOnlyList<ApInvoiceMatchInput>? Matches = null);

/// <summary>Matching of the lines of a recorded invoice (also after posting: it changes no money).</summary>
public sealed record ApInvoiceLineMatchesInput(long LineId, IReadOnlyList<ApInvoiceMatchInput>? Matches);
public sealed record ApInvoiceMatchesInput(IReadOnlyList<ApInvoiceLineMatchesInput>? Lines, string? RowVersion);

public sealed record ApInvoiceMatchDto(long Id, long PoLineId, int PoLineNo, string MaterialCode, string MaterialName, string UomCode, decimal Quantity, decimal Amount);
public sealed record ApInvoiceLineDto(long Id, int LineNo, string Description, string? UomText, decimal? Quantity, decimal? UnitPrice, decimal? VatRate, decimal Amount,
    decimal VatAmount)
{
    public IReadOnlyList<ApInvoiceMatchDto> Matches { get; init; } = [];
    public decimal MatchedAmount => Matches.Sum(m => m.Amount);
}

/// <summary>Order line as offered for matching: ordered, received net of returns, and what other live invoices already matched to it.</summary>
public sealed record PoLineForInvoice(long Id, int LineNo, string MaterialCode, string MaterialName, string UomCode, decimal Quantity, decimal UnitPrice,
    decimal NetReceived, decimal MatchedElsewhere, decimal MatchedAmountElsewhere);

public sealed record CleanInvoiceLine(int LineNo, string Description, string? UomText, decimal? Quantity, decimal? UnitPrice, decimal? VatRate, decimal Amount,
    decimal VatAmount, IReadOnlyList<ApInvoiceMatchInput> Matches);
public sealed record InvoiceLineRef(long Id, decimal Amount);

public interface IApInvoiceLineRepository
{
    Task<IReadOnlyList<ApInvoiceLineDto>> LinesAsync(long invoiceId);
    Task<IReadOnlyList<InvoiceLineRef>> LineRefsAsync(long invoiceId);
    Task<IReadOnlyList<PoLineForInvoice>> PoLinesAsync(long tenantId, long poId, long? excludeInvoiceId);
    /// <summary>Replaces all lines (and their matches) of a draft invoice.</summary>
    Task ReplaceLinesAsync(long tenantId, long invoiceId, IReadOnlyList<CleanInvoiceLine> lines, long userId);
    /// <summary>Replaces the matches of the given lines; returns false when the invoice row version changed.</summary>
    Task<bool> ReplaceMatchesAsync(long tenantId, long invoiceId, byte[] rowVersion, IReadOnlyDictionary<long, IReadOnlyList<ApInvoiceMatchInput>> matches, long userId);
}

/// <summary>
/// Rules for invoice lines. Lines follow the invoice, not the order: free description and unit, optional quantity / price, negative lines allowed
/// (discounts). When lines are given they must add up to the header (1 đồng for goods, 1 đồng per line for VAT rounding). Matching to order lines is
/// optional and many-to-many; only positive lines are matched, a line is never matched for more than its amount, and an order line is never matched for
/// more than its ordered quantity over all live invoices.
/// </summary>
public sealed class ApInvoiceLineRules(IApInvoiceLineRepository repo)
{
    public const int MaxLines = 200;

    public async Task<IReadOnlyList<CleanInvoiceLine>?> CleanAsync(long tenantId, IReadOnlyList<ApInvoiceLineInput>? lines, long? poId, decimal subtotal,
        decimal vat, long? invoiceId)
    {
        if (lines is null || lines.Count == 0) return null;
        if (lines.Count > MaxLines) throw ValidationException.For("lines", $"Tối đa {MaxLines} dòng hóa đơn.");
        var clean = new List<CleanInvoiceLine>();
        for (var n = 0; n < lines.Count; n++)
        {
            var l = lines[n];
            var f = $"lines[{n}]";
            var desc = AdminService.Required(l.Description, $"{f}.description", 500);
            var uom = AdminService.Optional(l.UomText, $"{f}.uomText", 30);
            if (l.Quantity is { } q && q <= 0) throw ValidationException.For($"{f}.quantity", $"Dòng {n + 1}: số lượng phải > 0 (bỏ trống nếu hóa đơn không ghi).");
            if (l.UnitPrice is < 0) throw ValidationException.For($"{f}.unitPrice", $"Dòng {n + 1}: đơn giá không được âm.");
            if (l.VatRate is < 0 or > 100) throw ValidationException.For($"{f}.vatRate", $"Dòng {n + 1}: thuế suất không hợp lệ.");
            if (l.Amount == 0) throw ValidationException.For($"{f}.amount", $"Dòng {n + 1}: thành tiền phải khác 0 (dòng chiết khấu ghi số âm).");
            var lineVat = l.VatAmount ?? (l.VatRate is { } r ? Math.Round(l.Amount * r / 100m, 0, MidpointRounding.AwayFromZero) : 0m);
            if (lineVat != 0 && Math.Sign(lineVat) != Math.Sign(l.Amount) || Math.Abs(lineVat) > Math.Abs(l.Amount))
                throw ValidationException.For($"{f}.vatAmount", $"Dòng {n + 1}: tiền thuế không hợp lệ.");
            clean.Add(new CleanInvoiceLine(n + 1, desc, uom, l.Quantity, l.UnitPrice, l.VatRate, l.Amount, lineVat, l.Matches ?? []));
        }
        var sum = clean.Sum(x => x.Amount);
        if (Math.Abs(sum - subtotal) > 1)
            throw ValidationException.For("lines", $"Tổng thành tiền các dòng ({sum:N0}) khác tiền hàng của hóa đơn ({subtotal:N0}).");
        var sumVat = clean.Sum(x => x.VatAmount);
        if (Math.Abs(sumVat - vat) > Math.Max(1, clean.Count))
            throw ValidationException.For("lines", $"Tổng tiền thuế các dòng ({sumVat:N0}) khác tiền VAT của hóa đơn ({vat:N0}).");
        await CheckMatchesAsync(tenantId, poId, invoiceId, clean.Select((x, i) => (Label: $"Dòng {i + 1}", x.Amount, x.Matches)).ToList());
        return clean;
    }

    /// <summary>Validates matches of an already recorded invoice; returns them keyed by line id (lines not listed keep their matches).</summary>
    public async Task<IReadOnlyDictionary<long, IReadOnlyList<ApInvoiceMatchInput>>> CleanMatchesAsync(long tenantId, long invoiceId, long? poId,
        IReadOnlyList<ApInvoiceLineMatchesInput>? input)
    {
        if (input is null || input.Count == 0) throw ValidationException.For("lines", "Chưa có dòng nào để ghép.");
        var refs = (await repo.LineRefsAsync(invoiceId)).ToDictionary(x => x.Id);
        if (refs.Count == 0) throw new BusinessRuleException("NO_INVOICE_LINES", "Hóa đơn chưa có dòng hàng – sửa hóa đơn (khi còn nháp) để nhập dòng trước khi ghép.");
        if (input.Select(x => x.LineId).Distinct().Count() != input.Count) throw ValidationException.For("lines", "Một dòng hóa đơn chỉ được gửi một lần.");
        var result = new Dictionary<long, IReadOnlyList<ApInvoiceMatchInput>>();
        foreach (var l in input)
        {
            if (!refs.TryGetValue(l.LineId, out var r)) throw ValidationException.For("lines", "Dòng hóa đơn không thuộc hóa đơn này.");
            result[l.LineId] = l.Matches ?? [];
        }
        // the ordered-quantity cap counts every line of this invoice: untouched lines keep their current matches
        var current = (await repo.LinesAsync(invoiceId)).ToDictionary(x => x.Id);
        var all = refs.Values.Select(r => (Label: $"Dòng {current[r.Id].LineNo}", r.Amount,
            Matches: result.TryGetValue(r.Id, out var m) ? m : current[r.Id].Matches.Select(x => new ApInvoiceMatchInput(x.PoLineId, x.Quantity, x.Amount)).ToList())).ToList();
        await CheckMatchesAsync(tenantId, poId, invoiceId, all);
        return result;
    }

    private async Task CheckMatchesAsync(long tenantId, long? poId, long? invoiceId,
        IReadOnlyList<(string Label, decimal Amount, IReadOnlyList<ApInvoiceMatchInput> Matches)> lines)
    {
        if (lines.All(l => l.Matches.Count == 0)) return;
        if (poId is null) throw ValidationException.For("lines", "Chỉ ghép dòng hóa đơn với dòng đơn hàng khi hóa đơn theo đơn mua hàng.");
        var poLines = (await repo.PoLinesAsync(tenantId, poId.Value, invoiceId)).ToDictionary(x => x.Id);
        var perPoLine = new Dictionary<long, decimal>();
        foreach (var (label, amount, matches) in lines)
        {
            if (matches.Count == 0) continue;
            if (amount < 0) throw ValidationException.For("lines", $"{label}: dòng chiết khấu (số âm) không ghép với dòng đơn hàng.");
            if (matches.Select(m => m.PoLineId).Distinct().Count() != matches.Count)
                throw ValidationException.For("lines", $"{label}: mỗi dòng đơn hàng chỉ ghép một lần trong cùng dòng hóa đơn.");
            foreach (var m in matches)
            {
                if (!poLines.ContainsKey(m.PoLineId)) throw ValidationException.For("lines", $"{label}: dòng đơn hàng không thuộc đơn của hóa đơn.");
                if (m.Quantity <= 0 || m.Amount <= 0) throw ValidationException.For("lines", $"{label}: số lượng và số tiền ghép phải > 0.");
                perPoLine[m.PoLineId] = perPoLine.GetValueOrDefault(m.PoLineId) + m.Quantity;
            }
            var matched = matches.Sum(m => m.Amount);
            if (matched > amount) throw ValidationException.For("lines", $"{label}: số tiền ghép ({matched:N0}) vượt thành tiền của dòng ({amount:N0}).");
        }
        foreach (var (poLineId, qty) in perPoLine)
        {
            var p = poLines[poLineId];
            if (p.MatchedElsewhere + qty > p.Quantity)
                throw new BusinessRuleException("MATCH_EXCEEDS_ORDER",
                    $"Dòng đơn hàng #{p.LineNo} {p.MaterialName}: số lượng ghép trên các hóa đơn ({p.MatchedElsewhere + qty:N2} {p.UomCode}) vượt số lượng đặt ({p.Quantity:N2}).");
        }
    }
}
