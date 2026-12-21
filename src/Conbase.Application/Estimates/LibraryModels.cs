using System.Globalization;
using System.Text;
using Conbase.Application.Tenders;
using Conbase.Shared;

namespace Conbase.Application.Estimates;

// ============================================================== legal documents (docs/19 §5.4, decision 4)

public sealed record LegalDocRow(long Id, string DocNo, string Title, string DocKind, string? Issuer, string? Province, DateOnly? IssuedDate,
    DateOnly? EffectiveFrom, DateOnly? EffectiveTo, long? ReplacedById, long? AmendsId, long? DocumentId, string? DocumentName, string? Note,
    long? VerifiedBy, string? VerifiedByName, DateTime? VerifiedAt, string? VerificationNote, string RowVersion, int UsedBy);

public sealed record LegalDocDto(long Id, string DocNo, string Title, string DocKind, string? Issuer, string? Province, DateOnly? IssuedDate,
    DateOnly? EffectiveFrom, DateOnly? EffectiveTo, long? ReplacedById, string? ReplacedByNo, long? AmendsId, string? AmendsNo,
    IReadOnlyList<string> AmendedBy, long? DocumentId, string? DocumentName, string? Note, bool IsVerified, string? VerifiedByName, DateTime? VerifiedAt,
    string? VerificationNote, string Validity, DateOnly ValidityDate, bool Usable, string RowVersion, int UsedBy);

public sealed record LegalDocInput(string DocNo, string Title, string DocKind, string? Issuer = null, string? Province = null, DateOnly? IssuedDate = null,
    DateOnly? EffectiveFrom = null, DateOnly? EffectiveTo = null, long? ReplacedById = null, long? AmendsId = null, long? DocumentId = null,
    string? Note = null, string? RowVersion = null);

public sealed record LegalVerifyInput(string? Note, string? RowVersion);

public sealed class LegalDocQuery
{
    public string? Search { get; set; }
    public string? DocKind { get; set; }
    /// <summary>The day validity is evaluated at (default today, Vietnam time).</summary>
    public DateOnly? AsOf { get; set; }
}

/// <summary>
/// Validity of a legal document on a given day, from its dates and the documents that replace or amend it – never from a status typed by hand
/// (decision 4). UNKNOWN: no effective date entered.
/// </summary>
public static class LegalValidity
{
    public const string Effective = "EFFECTIVE", Amended = "PARTIALLY_AMENDED", NotYet = "NOT_YET_EFFECTIVE", Expired = "EXPIRED", Replaced = "REPLACED",
        Unknown = "UNKNOWN";

    public static string Of(DateOnly? from, DateOnly? to, DateOnly? replacementFrom, IEnumerable<DateOnly?> amendmentsFrom, DateOnly asOf)
    {
        if (from is null) return Unknown;
        if (asOf < from) return NotYet;
        if (to is not null && asOf > to) return Expired;
        if (replacementFrom is not null && replacementFrom <= asOf) return Replaced;
        return amendmentsFrom.Any(a => a is not null && a <= asOf) ? Amended : Effective;
    }

    public static bool IsUsable(string validity) => validity is Effective or Amended;

    public static string Label(string validity) => validity switch
    {
        Effective => "còn hiệu lực",
        Amended => "còn hiệu lực (đã được sửa đổi một phần)",
        NotYet => "chưa có hiệu lực",
        Expired => "hết hiệu lực",
        Replaced => "đã bị thay thế",
        _ => "chưa rõ ngày hiệu lực",
    };
}

// ============================================================== resources

public sealed class ResourceQuery : ListQuery
{
    public string? ResourceType { get; set; }
    public bool? Active { get; set; }
}

public sealed record ResourceDto(long Id, string ResourceCode, string ResourceName, string ResourceType, string UomText, long? UomId, string? UomCode,
    long? MaterialId, string? MaterialCode, string? MaterialName, string? Grade, string? Specification, long? FuelResourceId, string? FuelResourceCode,
    decimal? FuelPerShift, bool IsActive, string RowVersion, int UsedInNorms, int UsedInPrices);

public sealed record ResourceInput(string ResourceCode, string ResourceName, string ResourceType, string UomText, long? MaterialId = null, string? Grade = null,
    string? Specification = null, long? FuelResourceId = null, decimal? FuelPerShift = null, bool IsActive = true, string? RowVersion = null);

public sealed record ResourceRef(long Id, string ResourceCode, string ResourceName, string ResourceType, string UomText);

// ============================================================== norm books

public sealed class NormSetQuery : ListQuery
{
    public string? SourceType { get; set; }
    public long? ProjectId { get; set; }
}

public sealed record NormSetDto(long Id, string SetCode, string SetName, string SourceType, long? LegalDocumentId, string? LegalDocNo, string? LegalValidity,
    string? VersionLabel, string? Province, DateOnly? EffectiveFrom, DateOnly? EffectiveTo, long? ParentSetId, string? ParentSetCode, long? ProjectId,
    string? ProjectCode, string? Description, string Status, string? LegalOverrideReason, DateTime? PublishedAt, string? PublishedByName, int Norms,
    int Components, bool Editable, string RowVersion, DateTime CreatedAt);

public sealed record NormSetRow(long Id, string SetCode, string SetName, string SourceType, long? LegalDocumentId, string? LegalDocNo, string? VersionLabel,
    string? Province, DateOnly? EffectiveFrom, DateOnly? EffectiveTo, long? ParentSetId, string? ParentSetCode, long? ProjectId, string? ProjectCode,
    string? Description, string Status, string? LegalOverrideReason, DateTime? PublishedAt, string? PublishedByName, int Norms, int Components,
    string RowVersion, DateTime CreatedAt);

public sealed record NormSetInput(string SetCode, string SetName, string SourceType, long? LegalDocumentId = null, string? VersionLabel = null,
    string? Province = null, DateOnly? EffectiveFrom = null, DateOnly? EffectiveTo = null, long? ProjectId = null, string? Description = null,
    long? CopyFromSetId = null, string? RowVersion = null);

public sealed record LibraryPublishInput(string? LegalOverrideReason, string? RowVersion);

public sealed class NormQuery : ListQuery
{
    public string? Chapter { get; set; }
}

public sealed record NormListItem(long Id, string NormCode, string WorkName, string UomText, string? Chapter, int Components, long? SourceNormId,
    bool Changed);

public sealed record NormComponentDto(long Id, long ResourceId, string ResourceCode, string ResourceName, string ResourceType, string UomText,
    string ComponentType, decimal Consumption, int SortOrder, string? Note, decimal? SourceConsumption, decimal? WastagePct = null);

public sealed record NormDto(long Id, long NormSetId, string SetCode, string SourceType, string SetStatus, string NormCode, string WorkName, string UomText,
    long? UomId, string? Chapter, string? WorkContent, string? TechNote, long? SourceNormId, string? SourceSetCode, bool Editable,
    IReadOnlyList<NormComponentDto> Components);

/// <summary><c>WastagePct</c> (D4-01): the material wastage rate (%) the company declares for this component – materials only, null = none.</summary>
public sealed record NormComponentInput(long ResourceId, string ComponentType, decimal Consumption, string? Note = null, decimal? WastagePct = null);

public sealed record NormInput(string NormCode, string WorkName, string UomText, string? Chapter = null, string? WorkContent = null, string? TechNote = null,
    IReadOnlyList<NormComponentInput>? Components = null);

public sealed record NormHit(long NormId, long NormSetId, string SetCode, string SetName, string SourceType, string SetStatus, string NormCode,
    string WorkName, string UomText, string? Chapter, decimal Score, string Match);

public sealed record NormCompareSide(long NormId, long NormSetId, string SetCode, string SourceType, string SetStatus, string WorkName, string UomText,
    IReadOnlyList<NormComponentDto> Components);

public sealed record NormCompareResult(string NormCode, IReadOnlyList<NormCompareSide> Sides);

// ============================================================== price books

public sealed class PriceSetQuery : ListQuery
{
    public string? SourceType { get; set; }
    public string? Province { get; set; }
    public long? ProjectId { get; set; }
}

public sealed record PriceSetDto(long Id, string SetCode, string SetName, string SourceType, string? Province, string? Area, DateOnly? PeriodFrom,
    DateOnly? PeriodTo, DateOnly? PublishedDate, long? LegalDocumentId, string? LegalDocNo, string? LegalValidity, long? ProjectId, string? ProjectCode,
    long? PartnerId, string? PartnerName, string CurrencyCode, string? Description, string Status, string? LegalOverrideReason, DateTime? PublishedAt,
    string? PublishedByName, int Prices, bool Editable, string RowVersion, DateTime CreatedAt);

public sealed record PriceSetRow(long Id, string SetCode, string SetName, string SourceType, string? Province, string? Area, DateOnly? PeriodFrom,
    DateOnly? PeriodTo, DateOnly? PublishedDate, long? LegalDocumentId, string? LegalDocNo, long? ProjectId, string? ProjectCode, long? PartnerId,
    string? PartnerName, long CurrencyId, string CurrencyCode, string? Description, string Status, string? LegalOverrideReason, DateTime? PublishedAt,
    string? PublishedByName, int Prices, string RowVersion, DateTime CreatedAt);

public sealed record PriceSetInput(string SetCode, string SetName, string SourceType, string? Province = null, string? Area = null, DateOnly? PeriodFrom = null,
    DateOnly? PeriodTo = null, DateOnly? PublishedDate = null, long? LegalDocumentId = null, long? ProjectId = null, long? PartnerId = null,
    string? CurrencyCode = "VND", string? Description = null, long? CopyFromSetId = null, string? RowVersion = null);

public sealed class PriceQuery : ListQuery
{
    public string? ResourceType { get; set; }
}

public sealed record ResourcePriceDto(long Id, long ResourceId, string ResourceCode, string ResourceName, string ResourceType, string UomText,
    decimal UnitPrice, decimal? VatPct, string? Note, DateTime UpdatedAt);

public sealed record PriceUpsert(long ResourceId, decimal UnitPrice, decimal? VatPct = null, string? Note = null);

public sealed record PriceBatchInput(IReadOnlyList<PriceUpsert>? Upserts, IReadOnlyList<long>? Deletes);

public sealed record PriceBatchResult(int Saved, int Deleted, int Prices);

public sealed record PriceHistoryInput(DateOnly? From, DateOnly? To, long? PartnerId, bool OnlyQuotations = true);

public sealed record PriceCompareRow(long ResourceId, string ResourceCode, string ResourceName, string ResourceType, string UomText, decimal? PriceA,
    decimal? PriceB, decimal? Diff, decimal? DiffPct);

public sealed record PriceCompareResult(long SetA, string SetACode, long SetB, string SetBCode, int Same, int Changed, int OnlyA, int OnlyB,
    IReadOnlyList<PriceCompareRow> Rows);

// ============================================================== import

public sealed record LibraryImportOptions(string? SheetName, bool CreateMissingResources = true);

public sealed record ImportIssue(int Row, string Message);

/// <summary>A resource met in a file: matched to the catalogue by code (or name + unit + type when the file has no code), else a new one.</summary>
public sealed record ImportResource(string? Code, string Name, string ResourceType, string UomText);

public sealed record ImportPreview(string FileName, int Rows, int Norms, int Components, int Prices, int NewNorms, int ReplacedNorms,
    int ExistingResources, IReadOnlyList<ImportResource> NewResources, IReadOnlyList<ImportIssue> Errors, IReadOnlyList<string> Notes);

public sealed record ImportResult(int Norms, int Components, int Prices, int CreatedResources, int NewNorms, int ReplacedNorms);

// ============================================================== pure helpers

/// <summary>Search keys and approximate matching for the library (accent-free, multi-word, trigram similarity).</summary>
public static class LibrarySearch
{
    private static readonly System.Text.RegularExpressions.Regex NonWord = new(@"[^\p{L}\p{N}]+", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>Folded (lowercase, no accents, no dots) with punctuation turned into spaces: "Bê tông móng, đá 1x2" → "be tong mong da 1x2".</summary>
    public static string Clean(string? s) => NonWord.Replace(BoqReading.Fold(s), " ").Trim();

    public static string Key(params string?[] parts) =>
        string.Join(' ', parts.Select(Clean).Where(p => p.Length > 0));

    /// <summary>Folded words of a query; a word of one character is kept only when it is a digit (sizes such as "M 2" are written apart).</summary>
    public static IReadOnlyList<string> Words(string? q) =>
        Clean(q).Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => w.Length > 1 || char.IsDigit(w[0])).Distinct().Take(8).ToList();

    /// <summary>True when the query looks like a norm / resource code (AB.11111, AF.1, V0001): one token with a digit or a dot.</summary>
    public static bool LooksLikeCode(string? q)
    {
        var t = q?.Trim() ?? "";
        return t.Length is > 0 and <= 50 && !t.Contains(' ') && (t.Any(char.IsDigit) || t.Contains('.'));
    }

    public static HashSet<string> Trigrams(string folded)
    {
        var s = $"  {folded} ";
        var set = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i + 3 <= s.Length; i++) set.Add(s.Substring(i, 3));
        return set;
    }

    /// <summary>Dice coefficient of the trigrams of the query and of the best window of the text (so a short query is not punished by a long name).</summary>
    public static decimal Similarity(string query, string text)
    {
        var q = Clean(query);
        var t = Clean(text);
        if (q.Length == 0 || t.Length == 0) return 0;
        var qt = Trigrams(q);
        var words = t.Split(' ');
        var qWords = Math.Max(1, q.Split(' ').Length);
        decimal best = 0;
        for (var w = Math.Max(1, qWords - 1); w <= Math.Min(words.Length, qWords + 1); w++)
            for (var i = 0; i + w <= words.Length; i++)
            {
                var tt = Trigrams(string.Join(' ', words, i, w));
                var common = qt.Count(tt.Contains);
                var dice = 2m * common / (qt.Count + tt.Count);
                if (dice > best) best = dice;
            }
        return Math.Round(best, 4);
    }
}

/// <summary>Reads norm-book and price-book files. Columns are found by their header (first 30 rows); numbers accept 1.234,5 and 1234.5.</summary>
public static class LibraryImportReader
{
    public const int MaxRows = 400_000;

    private static readonly System.Text.RegularExpressions.Regex ThousandsWithDots = new(@"^\d{1,3}(\.\d{3})+$", System.Text.RegularExpressions.RegexOptions.Compiled);

    private static readonly string[] NormCodeLabels = ["ma hieu", "ma hieu dinh muc", "ma dinh muc", "ma cong tac", "ma hieu cong tac", "ma dm"];
    private static readonly string[] WorkNameLabels = ["ten cong tac", "noi dung cong viec", "ten cong viec", "danh muc cong tac", "cong tac"];
    private static readonly string[] WorkUomLabels = ["don vi", "don vi cong tac", "dvt cong tac", "dvt", "don vi tinh"];
    private static readonly string[] ChapterLabels = ["chuong", "chuong muc", "nhom", "chuong/muc"];
    private static readonly string[] WorkContentLabels = ["thanh phan cong viec", "noi dung thanh phan cong viec"];
    private static readonly string[] TypeLabels = ["loai", "loai hao phi", "thanh phan", "loai tai nguyen"];
    private static readonly string[] ResCodeLabels = ["ma tai nguyen", "ma vat tu", "ma tn", "ma vt"];
    private static readonly string[] ResNameLabels = ["ten tai nguyen", "ten vat tu", "thanh phan hao phi", "ten thanh phan hao phi", "ten vat lieu"];
    private static readonly string[] ResUomLabels = ["don vi tai nguyen", "dvt tai nguyen", "don vi hao phi", "dvt hao phi", "don vi vat tu"];
    private static readonly string[] ConsumptionLabels = ["hao phi", "dinh muc hao phi", "luong hao phi", "so luong hao phi"];
    private static readonly string[] PriceLabels = ["don gia", "gia", "don gia truoc thue", "gia truoc thue", "don gia chua vat"];
    private static readonly string[] VatLabels = ["vat", "thue gtgt", "vat %", "thue suat", "thue gtgt %", "% vat"];
    private static readonly string[] NoteLabels = ["ghi chu", "note"];

    public sealed record NormColumns(int Header, int Code, int Name, int? Uom, int? Chapter, int? Content, int? Type, int? ResCode, int ResName, int? ResUom,
        int Consumption);

    public sealed record PriceColumns(int Header, int? ResCode, int ResName, int? ResUom, int? Type, int Price, int? Vat, int? Note);

    public sealed record ParsedComponent(int Row, string? ResourceCode, string ResourceName, string ResourceType, string UomText, decimal Consumption);

    public sealed record ParsedNorm(int Row, string NormCode, string WorkName, string UomText, string? Chapter, string? WorkContent,
        List<ParsedComponent> Components);

    public sealed record ParsedPrice(int Row, string? ResourceCode, string ResourceName, string? ResourceType, string? UomText, decimal UnitPrice,
        decimal? VatPct, string? Note);

    private static int? Find(IReadOnlyList<string> folded, string[] labels, ICollection<int>? taken = null)
    {
        for (var i = 0; i < folded.Count; i++)
            if (labels.Contains(folded[i]) && (taken is null || !taken.Contains(i))) return i;
        return null;
    }

    public static NormColumns? FindNormColumns(IReadOnlyList<IReadOnlyList<string>> head)
    {
        for (var r = 0; r < Math.Min(head.Count, 30); r++)
        {
            var f = head[r].Select(BoqReading.Fold).ToList();
            var taken = new List<int>();
            int? Take(string[] labels) { var i = Find(f, labels, taken); if (i is not null) taken.Add(i.Value); return i; }
            var resCode = Take(ResCodeLabels);
            var resName = Take(ResNameLabels);
            var resUom = Take(ResUomLabels);
            var consumption = Take(ConsumptionLabels);
            var code = Take(NormCodeLabels);
            var name = Take(WorkNameLabels);
            var uom = Take(WorkUomLabels);
            if (code is null || name is null || resName is null || consumption is null) continue;
            return new NormColumns(r, code.Value, name.Value, uom, Take(ChapterLabels), Take(WorkContentLabels), Take(TypeLabels), resCode, resName.Value,
                resUom, consumption.Value);
        }
        return null;
    }

    public static PriceColumns? FindPriceColumns(IReadOnlyList<IReadOnlyList<string>> head)
    {
        for (var r = 0; r < Math.Min(head.Count, 30); r++)
        {
            var f = head[r].Select(BoqReading.Fold).ToList();
            var taken = new List<int>();
            int? Take(string[] labels) { var i = Find(f, labels, taken); if (i is not null) taken.Add(i.Value); return i; }
            var code = Take(ResCodeLabels);
            var name = Take([.. ResNameLabels, "ten", "ten vat lieu, thiet bi", "ten nhan cong, may"]);
            var price = Take(PriceLabels);
            if (name is null || price is null) continue;
            return new PriceColumns(r, code, name.Value, Take([.. ResUomLabels, .. WorkUomLabels]), Take(TypeLabels), price.Value, Take(VatLabels),
                Take(NoteLabels));
        }
        return null;
    }

    /// <summary>VL / Vật liệu / MATERIAL → MATERIAL, NC → LABOR, M / MTC / Máy → EQUIPMENT; empty / unknown → null.</summary>
    public static string? ComponentType(string? text) => BoqReading.Fold(text) switch
    {
        "vl" or "vat lieu" or "vat tu" or "material" or "a" => "MATERIAL",
        "nc" or "nhan cong" or "labor" or "labour" or "b" => "LABOR",
        "m" or "mtc" or "may" or "may thi cong" or "ca may" or "equipment" or "c" => "EQUIPMENT",
        _ => null,
    };

    /// <summary>Resource type of a price-book line: the component types, plus nhiên liệu / vật tư phụ / khác.</summary>
    public static string? ResourceType(string? text) => ComponentType(text) ?? BoqReading.Fold(text) switch
    {
        "nl" or "nhien lieu" or "fuel" => "FUEL",
        "vtp" or "vat tu phu" or "vat lieu phu" or "supply" => "SUPPLY",
        "khac" or "other" => "OTHER",
        _ => null,
    };

    private static string Cell(IReadOnlyList<string> row, int? col) => col is { } c && c < row.Count ? row[c].Trim() : "";

    /// <summary>
    /// Norm rows: a row with a norm code starts (or continues) that norm; a row with a resource name and a consumption is a component of the current norm.
    /// So both the flat layout (code repeated on every line) and the grouped one (code on the first line only) read the same. The component type comes
    /// from the type column, else from a group row such as "Vật liệu:" / "Nhân công:" / "Máy thi công:" under the norm.
    /// </summary>
    public static (List<ParsedNorm> Norms, List<ImportIssue> Errors) ReadNorms(IEnumerable<IReadOnlyList<string>> rows, NormColumns c)
    {
        var norms = new List<ParsedNorm>();
        var byCode = new Dictionary<string, ParsedNorm>(StringComparer.OrdinalIgnoreCase);
        var errors = new List<ImportIssue>();
        ParsedNorm? current = null;
        string? groupType = null;
        var rowNo = 0;
        foreach (var row in rows)
        {
            rowNo++;
            if (rowNo <= c.Header + 1 || row.Count == 0 || row.All(string.IsNullOrWhiteSpace)) continue;
            void Err(string m) { if (errors.Count < 500) errors.Add(new ImportIssue(rowNo, m)); }
            var code = Cell(row, c.Code);
            var name = Cell(row, c.Name);
            var resName = Cell(row, c.ResName);
            var consumptionText = Cell(row, c.Consumption);
            if (code.Length > 0)
            {
                if (code.Length > 50) { Err("Mã hiệu dài quá 50 ký tự."); current = null; continue; }
                if (byCode.TryGetValue(code, out var existing)) current = existing;
                else
                {
                    if (name.Length == 0) { Err($"Mã hiệu {code}: thiếu tên công tác."); current = null; continue; }
                    var uom = Cell(row, c.Uom);
                    if (uom.Length == 0) { Err($"Mã hiệu {code}: thiếu đơn vị."); current = null; continue; }
                    if (name.Length > 1000 || uom.Length > 30) { Err($"Mã hiệu {code}: tên tối đa 1000, đơn vị tối đa 30 ký tự."); current = null; continue; }
                    var chapter = Cell(row, c.Chapter);
                    var content = Cell(row, c.Content);
                    current = new ParsedNorm(rowNo, code, name, uom, chapter.Length == 0 ? null : chapter[..Math.Min(255, chapter.Length)],
                        content.Length == 0 ? null : content[..Math.Min(4000, content.Length)], []);
                    byCode[code] = current;
                    norms.Add(current);
                }
                groupType = null;
            }
            if (resName.Length == 0 && consumptionText.Length == 0) continue;
            if (consumptionText.Length == 0)
            {
                // a group heading under the norm ("Vật liệu", "Nhân công", "Máy thi công")
                if (ComponentType(resName.TrimEnd(':')) is { } g) { groupType = g; continue; }
                if (code.Length == 0) Err($"“{resName}”: thiếu hao phí.");
                continue;
            }
            if (current is null) { Err("Dòng hao phí không thuộc mã hiệu nào (thiếu mã hiệu phía trên)."); continue; }
            if (resName.Length == 0) { Err($"Mã hiệu {current.NormCode}: thiếu tên tài nguyên."); continue; }
            var consumption = BoqReading.Number(consumptionText);
            if (consumption is null || consumption < 0) { Err($"Mã hiệu {current.NormCode}, “{resName}”: hao phí “{consumptionText}” không hợp lệ."); continue; }
            if (decimal.Round(consumption.Value, 6) != consumption.Value || consumption > 9_999_999_999_999m)
            { Err($"Mã hiệu {current.NormCode}, “{resName}”: hao phí tối đa 6 chữ số thập phân."); continue; }
            var typeText = Cell(row, c.Type);
            var type = typeText.Length > 0 ? ComponentType(typeText) : groupType;
            if (type is null) { Err($"Mã hiệu {current.NormCode}, “{resName}”: không rõ loại hao phí (VL / NC / M)."); continue; }
            var resUom = Cell(row, c.ResUom);
            if (resUom.Length == 0) { Err($"Mã hiệu {current.NormCode}, “{resName}”: thiếu đơn vị tài nguyên."); continue; }
            var resCode = Cell(row, c.ResCode);
            if (resCode.Length > 50 || resName.Length > 500 || resUom.Length > 30)
            { Err($"Mã hiệu {current.NormCode}: mã tài nguyên ≤ 50, tên ≤ 500, đơn vị ≤ 30 ký tự."); continue; }
            current.Components.Add(new ParsedComponent(rowNo, resCode.Length == 0 ? null : resCode, resName, type, resUom, consumption.Value));
        }
        return (norms, errors);
    }

    public static (List<ParsedPrice> Prices, List<ImportIssue> Errors) ReadPrices(IEnumerable<IReadOnlyList<string>> rows, PriceColumns c)
    {
        var prices = new List<ParsedPrice>();
        var errors = new List<ImportIssue>();
        var rowNo = 0;
        foreach (var row in rows)
        {
            rowNo++;
            if (rowNo <= c.Header + 1 || row.Count == 0 || row.All(string.IsNullOrWhiteSpace)) continue;
            void Err(string m) { if (errors.Count < 500) errors.Add(new ImportIssue(rowNo, m)); }
            var name = Cell(row, c.ResName);
            var priceText = Cell(row, c.Price);
            if (name.Length == 0 && priceText.Length == 0) continue;
            if (priceText.Length == 0) continue;   // a group heading
            if (name.Length == 0) { Err("Thiếu tên tài nguyên."); continue; }
            // price lists write thousands with dots ("1.650" = 1 650): a number made only of 3-digit groups separated by dots is read that way
            var price = ThousandsWithDots.IsMatch(priceText) ? decimal.Parse(priceText.Replace(".", ""), CultureInfo.InvariantCulture) : BoqReading.Number(priceText);
            if (price is null || price < 0 || price > 999_999_999_999_999m) { Err($"“{name}”: đơn giá “{priceText}” không hợp lệ."); continue; }
            if (decimal.Round(price.Value, 4) != price.Value) { Err($"“{name}”: đơn giá tối đa 4 chữ số thập phân."); continue; }
            decimal? vat = null;
            var vatText = Cell(row, c.Vat).TrimEnd('%').Trim();
            if (vatText.Length > 0)
            {
                vat = BoqReading.Number(vatText);
                if (vat is > 0 and < 1 && !vatText.Contains('%')) vat *= 100;   // 0.08 written as a fraction
                if (vat is null or < 0 or > 100) { Err($"“{name}”: thuế GTGT “{vatText}” không hợp lệ (0–100%)."); continue; }
            }
            var typeText = Cell(row, c.Type);
            var type = typeText.Length == 0 ? null : ResourceType(typeText);
            if (typeText.Length > 0 && type is null) { Err($"“{name}”: loại “{typeText}” không hợp lệ (VL, NC, M, NL, VTP, khác)."); continue; }
            var code = Cell(row, c.ResCode);
            var uom = Cell(row, c.ResUom);
            if (code.Length > 50 || name.Length > 500 || uom.Length > 30) { Err($"“{name}”: mã ≤ 50, tên ≤ 500, đơn vị ≤ 30 ký tự."); continue; }
            var note = Cell(row, c.Note);
            prices.Add(new ParsedPrice(rowNo, code.Length == 0 ? null : code, name, type, uom.Length == 0 ? null : uom, price.Value, vat,
                note.Length == 0 ? null : note[..Math.Min(255, note.Length)]));
        }
        return (prices, errors);
    }

    /// <summary>The prefix of generated resource codes by type (a file without codes): VL000001, NC000001, M000001…</summary>
    public static string CodePrefix(string resourceType) => resourceType switch
    {
        "MATERIAL" => "VL", "LABOR" => "NC", "EQUIPMENT" => "M", "FUEL" => "NL", "SUPPLY" => "VTP", _ => "TN",
    };

    public static string MatchKey(string name, string type, string uom) => $"{type}|{BoqReading.Fold(name)}|{BoqReading.Fold(uom)}";

    public static string FormatNumber(decimal d) => d.ToString("0.######", CultureInfo.InvariantCulture);

    internal static string Truncate(string s, int max) => s.Length <= max ? s : s[..max];

    internal static string Describe(IEnumerable<ImportIssue> issues) =>
        new StringBuilder().AppendJoin("; ", issues.Take(5).Select(i => $"dòng {i.Row}: {i.Message}")).ToString();
}
