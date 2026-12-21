using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Conbase.Domain;

public static class MaterialStatus
{
    public const string Draft = "DRAFT";
    public const string Active = "ACTIVE";
    public const string Inactive = "INACTIVE";
    public static readonly string[] All = [Draft, Active, Inactive];
}

public static class MaterialCodeTypes
{
    public const string Company = "COMPANY";
    public const string Manufacturer = "MANUFACTURER";
    public const string Supplier = "SUPPLIER";
    public const string International = "INTERNATIONAL";
    public static readonly string[] All = [Company, Manufacturer, Supplier, International];
}

/// <summary>
/// Normalisation used to detect duplicate materials ("Thép D10 CB300" == "thep d10  cb-300").
/// Vietnamese diacritics are removed, case folded, punctuation collapsed.
/// </summary>
public static partial class MaterialKey
{
    [GeneratedRegex("[^a-z0-9]+")] private static partial Regex NonAlnum();

    public static string Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var s = text.Trim().ToLowerInvariant().Replace('đ', 'd');
        var decomposed = s.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark) sb.Append(ch);
        return NonAlnum().Replace(sb.ToString().Normalize(NormalizationForm.FormC), " ").Trim();
    }

    /// <summary>
    /// Longest key: the unique index (TenantId 8 bytes + key in nvarchar) must stay within 900 bytes, the SQL Server 2014 index-key limit (V101).
    /// </summary>
    public const int MaxLength = 446;

    /// <summary>Identity of a material: name + specification + brand + base unit. Max <see cref="MaxLength"/> chars (unique index).</summary>
    public static string Build(string name, string? specification, long? brandId, long baseUomId)
    {
        var key = $"{Normalize(name)}|{Normalize(specification)}|{brandId?.ToString(CultureInfo.InvariantCulture) ?? "-"}|{baseUomId.ToString(CultureInfo.InvariantCulture)}";
        return key.Length <= MaxLength ? key : key[..MaxLength];
    }
}

/// <summary>
/// Format rules for codes of international classification systems. A code that does not match the system's
/// published structure is refused, so internal codes can never be stored as if they were international.
/// Passing the format check does NOT mean the code is correct: that is what verification (IsVerified) records.
/// </summary>
public static partial class ClassificationFormats
{
    [GeneratedRegex(@"^\d{8}$")] private static partial Regex Unspsc();
    [GeneratedRegex(@"^\d{2} \d{2} \d{2}(\.\d{2}){0,2}$")] private static partial Regex MasterFormat();
    [GeneratedRegex(@"^\d{2}-\d{2}( \d{2}){0,5}$")] private static partial Regex OmniClass();
    [GeneratedRegex(@"^[A-Z][a-z]_\d{2}(_\d{2}){0,4}$")] private static partial Regex Uniclass();

    public static (bool Ok, string Hint) Check(string systemCode, string code) => systemCode switch
    {
        "UNSPSC" => (Unspsc().IsMatch(code), "UNSPSC gồm 8 chữ số, ví dụ 30103601."),
        "MASTERFORMAT" => (MasterFormat().IsMatch(code), "MasterFormat dạng 'NN NN NN' (có thể thêm '.NN'), ví dụ 03 21 00."),
        "OMNICLASS" => (OmniClass().IsMatch(code), "OmniClass dạng 'NN-NN NN NN…', ví dụ 23-13 35 11."),
        "UNICLASS" => (Uniclass().IsMatch(code), "Uniclass dạng 'Pr_NN_NN_NN_NN', ví dụ Pr_20_85_08_82."),
        _ => (code.Length is > 0 and <= 100, "Mã tối đa 100 ký tự."),
    };
}

public static class RfqStatus
{
    public const string Draft = "DRAFT";
    public const string Open = "OPEN";
    public const string Closed = "CLOSED";
    public const string Opened = "OPENED";
    public const string Awarded = "AWARDED";
    public const string Cancelled = "CANCELLED";
    public static readonly string[] All = [Draft, Open, Closed, Opened, Awarded, Cancelled];
}

public static class OpportunityStage
{
    public static readonly string[] All = ["LEAD", "QUALIFIED", "PROPOSAL", "TENDERING", "NEGOTIATION", "WON", "LOST", "CANCELLED"];
    public static readonly string[] Closed = ["WON", "LOST", "CANCELLED"];
}

public static class TenderStatus
{
    public const string Preparing = "PREPARING";
    public const string PriceApproval = "PRICE_APPROVAL";
    public const string Submitted = "SUBMITTED";
    public const string Opened = "OPENED";
    public const string Won = "WON";
    public const string Lost = "LOST";
    public const string Cancelled = "CANCELLED";
    public static readonly string[] All = [Preparing, PriceApproval, Submitted, Opened, Won, Lost, Cancelled];
}

public static class BoqStatus
{
    public const string Draft = "DRAFT";
    /// <summary>A version of an estimate dossier submitted to the review workflow (V080); not editable until approved, rejected or returned.</summary>
    public const string PendingApproval = "PENDING_APPROVAL";
    public const string Approved = "APPROVED";
    public const string Locked = "LOCKED";
    public const string Superseded = "SUPERSEDED";
}

public static class PrStatus
{
    public const string Draft = "DRAFT";
    public const string PendingApproval = "PENDING_APPROVAL";
    public const string Approved = "APPROVED";
    public const string Rejected = "REJECTED";
    public const string PartiallyOrdered = "PARTIALLY_ORDERED";
    public const string Ordered = "ORDERED";
    public const string Cancelled = "CANCELLED";
    public const string Closed = "CLOSED";
    public static readonly string[] All = [Draft, PendingApproval, Approved, Rejected, PartiallyOrdered, Ordered, Cancelled, Closed];
    /// <summary>States in which lines can still be sourced (RFQ / PO).</summary>
    public static readonly string[] Orderable = [Approved, PartiallyOrdered];
}

public static class PoStatus
{
    public const string Draft = "DRAFT";
    public const string PendingApproval = "PENDING_APPROVAL";
    public const string Approved = "APPROVED";
    public const string Sent = "SENT";
    public const string PartiallyReceived = "PARTIALLY_RECEIVED";
    public const string Received = "RECEIVED";
    public const string Closed = "CLOSED";
    public const string Cancelled = "CANCELLED";
    public static readonly string[] All = [Draft, PendingApproval, Approved, Sent, PartiallyReceived, Received, Closed, Cancelled];
    /// <summary>States whose value is a commitment in the project cost ledger.</summary>
    public static readonly string[] Committed = [Approved, Sent, PartiallyReceived, Received, Closed];
}

public static class ContractStatus
{
    public const string Draft = "DRAFT";
    public const string PendingApproval = "PENDING_APPROVAL";
    public const string Active = "ACTIVE";
    public const string Suspended = "SUSPENDED";
    public const string Completed = "COMPLETED";
    public const string Liquidated = "LIQUIDATED";
    public const string Terminated = "TERMINATED";
    public const string Cancelled = "CANCELLED";
    public static readonly string[] All = [Draft, PendingApproval, Active, Suspended, Completed, Liquidated, Terminated, Cancelled];

    public static bool CanTransition(string from, string to) => (from, to) switch
    {
        (Active, Suspended) or (Suspended, Active) => true,
        (Active, Completed) => true,
        (Active, Terminated) or (Suspended, Terminated) => true,
        _ => false,
    };
}

public static class ContractTypes
{
    public static readonly string[] Revenue = ["INVESTOR", "MAIN_CONTRACTOR"];
    public static readonly string[] Cost = ["SUBCONTRACT", "SUPPLY", "SERVICE", "EQUIPMENT_RENTAL"];
    public static readonly string[] All = [.. Revenue, .. Cost];
    public static string DirectionOf(string type) => Revenue.Contains(type) ? "REVENUE" : "COST";
}

public static class WorkPackageStatus
{
    public const string Draft = "DRAFT";
    public const string Bidding = "BIDDING";
    public const string Awarded = "AWARDED";
    public const string Contracted = "CONTRACTED";
    public const string Cancelled = "CANCELLED";
    public static readonly string[] All = [Draft, Bidding, Awarded, Contracted, Cancelled];
}

/// <summary>Project cost ledger vocabulary. Postings are append-only; corrections are reversal entries.</summary>
public static class Ledger
{
    public const string Committed = "COMMITTED";
    public const string Incurred = "INCURRED";
    public const string Settled = "SETTLED";
    public const string Cost = "COST";
    public const string Revenue = "REVENUE";
    public const string SourcePo = "PO";
    public const string SourceContract = "CONTRACT";
    public const string SourceVariation = "VARIATION";
    /// <summary>Materials consumed by the project: issues, returns from site, losses in a site warehouse (moving average cost).</summary>
    public const string SourceStock = "STOCK";
    /// <summary>Equipment operating costs allocated to the project.</summary>
    public const string SourceEquipment = "EQUIPMENT";
    /// <summary>Approved acceptance of contract quantities (INCURRED: cost for cost contracts, revenue for revenue contracts).</summary>
    public const string SourceAcceptance = "ACCEPTANCE";
    /// <summary>Money actually paid out, confirmed by the user / bank (SETTLED cost, cash amount).</summary>
    public const string SourcePayment = "PAYMENT";
    /// <summary>Money received on a bank account before receipt vouchers existed (SETTLED revenue, cash amount; source = the bank transaction).</summary>
    public const string SourceReceipt = "RECEIPT";
    /// <summary>Labour cost imported from HrOnline (INCURRED cost).</summary>
    public const string SourceLabor = "LABOR";
    /// <summary>Final settlement: commitment brought down to the settled contract value.</summary>
    public const string SourceSettlement = "SETTLEMENT";
    /// <summary>Supplier invoice without a purchase order: a direct project expense (INCURRED cost).</summary>
    public const string SourceInvoice = "AP_INVOICE";
    /// <summary>Approved expense payment request of a project (INCURRED cost, before VAT).</summary>
    public const string SourceExpense = "EXPENSE";
    /// <summary>Sales invoice outside any investor contract (other sale): INCURRED revenue, before VAT.</summary>
    public const string SourceArInvoice = "AR_INVOICE";
    /// <summary>Receipt voucher (phiếu thu): money received, one SETTLED revenue line per receivable it settles (source line = the allocation).</summary>
    public const string SourceReceiptVoucher = "RECEIPT_VOUCHER";
    /// <summary>Other payment (phiếu chi khác: bank fee, loan interest, tax…) charged to a project: COST INCURRED + SETTLED (source line = the allocation).</summary>
    public const string SourceCashVoucher = "CASH_VOUCHER";
    /// <summary>Depreciation of owned equipment charged to the projects it worked on in a fiscal period (V051): COST INCURRED, source = the run,
    /// source line = the asset's project share.</summary>
    public const string SourceDepreciation = "EQUIPMENT_DEPRECIATION";
    /// <summary>V104: settlement of a purchase order (source = the order, source line = order line / −adjustment / 0): COMMITTED brought down to the
    /// invoiced value, and INCURRED price variance between the invoices and the goods received at order prices.</summary>
    public const string SourcePoSettlement = "PO_SETTLEMENT";
    /// <summary>V118 (BAD-021): goods of a purchase order delivered straight to site, INCURRED when the site confirms them (source = the delivery
    /// pur.Delivery, source line = the order line), at the order price. The settlement of the order no longer costs them again.</summary>
    public const string SourcePoDelivery = "PO_DELIVERY";
    /// <summary>D6-04 (V125): piece-rate labour of an approved crew attendance (source = res.CrewAttendance, line 0), INCURRED cost – only when the
    /// company enables it and a piece rate exists; members with an employment contract (HrEmployee) are never costed here (payroll comes from HrOnline).</summary>
    public const string SourceCrewLabor = "CREW_LABOR";
}
