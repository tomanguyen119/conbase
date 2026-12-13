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

    /// <summary>Identity of a material: name + specification + brand + base unit. Max 450 chars (unique index).</summary>
    public static string Build(string name, string? specification, long? brandId, long baseUomId)
    {
        var key = $"{Normalize(name)}|{Normalize(specification)}|{brandId?.ToString(CultureInfo.InvariantCulture) ?? "-"}|{baseUomId.ToString(CultureInfo.InvariantCulture)}";
        return key.Length <= 450 ? key : key[..450];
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
    public const string Approved = "APPROVED";
    public const string Locked = "LOCKED";
    public const string Superseded = "SUPERSEDED";
}
