using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Conbase.Application.Contracts;

// ====================================================================== S2 – Contract & Claim Intelligence: shapes, values and checks

// ---- text extraction --------------------------------------------------------------------------------------------------------------
/// <summary>Text of a document, one entry per page (PDF) or per section (Word / text). Source: PDF_TEXT | DOCX | TEXT | NONE.</summary>
public sealed record ExtractedText(string Source, IReadOnlyList<string> Pages);

/// <summary>Reads the text layer of a contract file. Scanned PDFs (no text layer) return Source NONE – no silent OCR.</summary>
public interface IContractTextExtractor
{
    Task<ExtractedText> ExtractAsync(Stream content, string fileName, CancellationToken ct = default);
}

// ---- read models ------------------------------------------------------------------------------------------------------------------
public sealed record CiContract(long Id, long TenantId, long CompanyId, long ProjectId, string ProjectCode, string ContractNo, string ContractName,
    string ContractType, string Direction, string Status, decimal AdvancePercent, decimal RetentionPercent, int WarrantyMonths, long? OwnerUserId,
    long? ProjectManagerUserId, string CurrencyCode, string PartnerName);

public sealed record ContractTerms(decimal AdvancePercent, decimal RetentionPercent, int WarrantyMonths);

public sealed record ContractDocumentRef(long DocumentId, string DocumentNo, string Title, int CurrentVersionNo, long VersionId, string FileName,
    string ContentType, long FileSize);

public sealed record AnalysisDto(long Id, long DocumentId, string? DocumentNo, int VersionNo, string FileName, string TextSource, int PageCount, int CharCount,
    string Status, string? Model, int TokensIn, int TokensOut, int ProposedCount, int KeptCount, int DiscardedCount, string? Message, string? CreatedByName,
    DateTime CreatedAt, DateTime? FinishedAt);

public sealed record AnalysisHead(long Id, long TenantId, long ContractId, int PageCount);
public sealed record ContractPageDto(long AnalysisId, int PageNo, int PageCount, string Content);

public sealed record ClauseDto(long Id, long ContractId, long? AnalysisId, int? PageNo, string? ClauseRef, string ClauseType, string Title, string? Quote,
    string? Summary, decimal? ValueNumber, string? ValueUnit, decimal? Confidence, string Source, string Status, string? CheckNote, string? ReviewNote,
    string? ReviewedByName, DateTime? ReviewedAt, DateTime CreatedAt, string RowVersion);

/// <summary>Two clauses that say different things, or a clause that disagrees with the contract record. Shown to people; never auto-resolved.</summary>
public sealed record ClauseConflict(string Code, string ClauseType, string Message, IReadOnlyList<long> ClauseIds);

public sealed record ObligationDto(long Id, long ContractId, long? ClauseId, string? ClauseTitle, string Title, string? Description, string Party,
    DateOnly? DueDate, long? ResponsibleUserId, string? ResponsibleName, string Status, string? StatusNote, DateTime? CompletedAt, string? CompletedByName,
    bool Overdue, string RowVersion);
public sealed record ObligationHead(long Id, long TenantId, long ContractId, string Status);

public sealed record ContractMilestoneDto(long Id, long? ClauseId, string MilestoneName, string MilestoneType, DateOnly PlannedDate, DateOnly? ActualDate,
    string Status, string? Note, bool Overdue, string RowVersion);
public sealed record MilestoneHead(long Id, long TenantId, long? ContractId, string Status);

public sealed record ContractEventDto(long Id, long ContractId, string EventNo, string EventType, string Title, string Description, DateOnly EventDate,
    int? ImpactDays, decimal? ImpactAmount, long? NoticeClauseId, DateOnly? NoticeDueDate, long? FieldIssueId, string? FieldIssueNo, string Status,
    DateOnly? NotifiedOn, string? NotifiedByName, string? NoticeReference, string? StatusNote, string? CreatedByName, DateTime CreatedAt, string RowVersion)
{
    /// <summary>Days left to send the notice (negative = late); null when no confirmed notice clause or already notified.</summary>
    public int? NoticeDaysLeft(DateOnly today) => Status == ContractIntelValues.EventRecorded && NoticeDueDate is { } d ? d.DayNumber - today.DayNumber : null;
}

public sealed record ContractClaimListItem(long Id, string ClaimNo, string ClaimType, string Title, decimal? ClaimedAmount, int? ClaimedDays, string Status,
    bool AiDrafted, decimal? AwardedAmount, int? AwardedDays, int EvidenceCount, DateTime CreatedAt);

public sealed record ContractClaimRow(long Id, long TenantId, long CompanyId, long ContractId, long ProjectId, string ClaimNo, string ClaimType, string Title,
    string Basis, decimal? ClaimedAmount, int? ClaimedDays, string Status, bool AiDrafted, long? WorkflowInstanceId, DateOnly? SubmittedOn,
    string? SubmittedByName, string? SubmissionReference, decimal? AwardedAmount, int? AwardedDays, DateOnly? DecidedOn, string? DecidedByName,
    string? StatusNote, long CreatedBy, string? CreatedByName, DateTime CreatedAt, string RowVersion);

public sealed record ContractClaimEvidenceDto(long Id, string EvidenceType, long RefId, string Label, string? Detail, string? RefStatus, string? Note);

public sealed record ContractClaimDetail(long Id, long ContractId, string ContractNo, long ProjectId, string CurrencyCode, string ClaimNo, string ClaimType,
    string Title, string Basis, decimal? ClaimedAmount, int? ClaimedDays, string Status, bool AiDrafted, long? WorkflowInstanceId, DateOnly? SubmittedOn,
    string? SubmittedByName, string? SubmissionReference, decimal? AwardedAmount, int? AwardedDays, DateOnly? DecidedOn, string? DecidedByName,
    string? StatusNote, string? CreatedByName, DateTime CreatedAt, string RowVersion, IReadOnlyList<ContractClaimEvidenceDto> Evidence,
    IReadOnlyList<string> Warnings);

public sealed record ContractIntelDto(long ContractId, string ContractNo, string ContractName, string Status, string Direction, string CurrencyCode,
    long ProjectId, string ProjectCode, string PartnerName, ContractTerms Terms, int? NoticeDays, IReadOnlyList<ContractDocumentRef> Documents,
    IReadOnlyList<AnalysisDto> Analyses, IReadOnlyList<ClauseDto> Clauses, IReadOnlyList<ClauseConflict> Conflicts, IReadOnlyList<ObligationDto> Obligations,
    IReadOnlyList<ContractMilestoneDto> Milestones, IReadOnlyList<ContractEventDto> Events, IReadOnlyList<ContractClaimListItem> Claims, DateOnly Today);

// ---- inputs -----------------------------------------------------------------------------------------------------------------------
public sealed record AnalyzeInput(long DocumentId);
public sealed record ClauseInput(string ClauseType, string Title, string? ClauseRef, string? Quote, string? Summary, decimal? ValueNumber, string? ValueUnit,
    long? AnalysisId, int? PageNo);
/// <summary>Confirm (optionally correcting type, title, summary or value – the quote is evidence and never edited).</summary>
public sealed record ClauseReviewInput(string? ClauseType, string? Title, string? Summary, decimal? ValueNumber, string? ValueUnit, bool ClearValue,
    string? Note, string? RowVersion);
public sealed record ContractNoteInput(string? Note, string? RowVersion);
public sealed record ObligationInput(string Title, string? Description, string Party, DateOnly? DueDate, long? ResponsibleUserId, long? ClauseId,
    string? RowVersion = null);
public sealed record ObligationStatusInput(string Status, string? Note, string? RowVersion);
public sealed record ContractMilestoneInput(string MilestoneName, string MilestoneType, DateOnly PlannedDate, long? ClauseId, string? Note);
public sealed record MilestoneStatusInput(string Status, DateOnly? ActualDate, string? Note, string? RowVersion);
public sealed record ContractEventInput(string EventType, string Title, string Description, DateOnly EventDate, int? ImpactDays, decimal? ImpactAmount,
    long? FieldIssueId);
public sealed record EventNoticeInput(DateOnly NotifiedOn, string Reference, string? RowVersion);
public sealed record ContractClaimInput(string ClaimType, string Title, string Basis, decimal? ClaimedAmount, int? ClaimedDays, string? RowVersion = null);
public sealed record ContractClaimEvidenceInput(string EvidenceType, long RefId, string? Note);
public sealed record ContractClaimSubmissionInput(DateOnly SubmittedOn, string Reference, string? RowVersion);
public sealed record ContractClaimDecisionInput(string Status, decimal? AwardedAmount, int? AwardedDays, DateOnly DecidedOn, string Note, string? RowVersion);

// ---- rows written by the reader ---------------------------------------------------------------------------------------------------
public sealed record NewClause(long? AnalysisId, int? PageNo, string? ClauseRef, string ClauseType, string Title, string? Quote, string? Summary,
    decimal? ValueNumber, string? ValueUnit, decimal? Confidence, string Source, string Status, string? CheckNote, string? ReviewNote, long? ReviewedBy);
public sealed record NewAnalysis(long ContractId, long DocumentId, long DocumentVersionId, int VersionNo, string FileName, string TextSource, int PageCount,
    int CharCount, string Status, string? Model, int TokensIn, int TokensOut, int ProposedCount, int KeptCount, int DiscardedCount, string? Message);
public sealed record DueObligationRow(long Id, long TenantId, long CompanyId, long ContractId, string ContractNo, long ProjectId, string Title,
    DateOnly DueDate, long? NotifyUserId);
public sealed record DueNoticeRow(long Id, long TenantId, long CompanyId, long ContractId, string ContractNo, long ProjectId, string EventNo, string Title,
    DateOnly NoticeDueDate, long NotifyUserId);

// ---- values -----------------------------------------------------------------------------------------------------------------------
public static class ContractIntelValues
{
    public static readonly IReadOnlyDictionary<string, string> ClauseTypes = new Dictionary<string, string>
    {
        ["PAYMENT_TERM"] = "thời hạn thanh toán", ["ADVANCE"] = "tạm ứng", ["RETENTION"] = "giữ lại bảo hành", ["WARRANTY"] = "thời gian bảo hành",
        ["DELAY_PENALTY"] = "phạt chậm tiến độ", ["NOTICE_PERIOD"] = "thời hạn thông báo", ["COMPLETION_TIME"] = "thời gian hoàn thành",
        ["PERFORMANCE_BOND"] = "bảo lãnh thực hiện", ["INSURANCE"] = "bảo hiểm", ["VARIATION"] = "thay đổi / phát sinh",
        ["PRICE_ADJUSTMENT"] = "điều chỉnh giá", ["TERMINATION"] = "chấm dứt hợp đồng", ["DISPUTE"] = "giải quyết tranh chấp", ["OTHER"] = "khác",
    };
    public static readonly string[] Units = ["PERCENT", "DAYS", "MONTHS", "AMOUNT"];
    public static readonly IReadOnlyDictionary<string, string> UnitLabels = new Dictionary<string, string>
    { ["PERCENT"] = "%", ["DAYS"] = " ngày", ["MONTHS"] = " tháng", ["AMOUNT"] = "" };

    public const string StatusExtracted = "AI_EXTRACTED", StatusConfirmed = "USER_CONFIRMED", StatusRejected = "REJECTED";
    public static readonly string[] Parties = ["OURS", "COUNTERPARTY"];
    public static readonly string[] ObligationStatuses = ["OPEN", "DONE", "WAIVED"];
    public static readonly string[] MilestoneTypes = ["ACCEPTANCE", "PAYMENT", "HANDOVER", "OTHER"];
    public static readonly string[] MilestoneStatuses = ["PLANNED", "ACHIEVED", "DELAYED", "CANCELLED"];
    public static readonly string[] EventTypes = ["EMPLOYER_DELAY", "LATE_PAYMENT", "DESIGN_CHANGE", "SITE_ACCESS", "SUSPENSION", "FORCE_MAJEURE",
        "ADDITIONAL_WORK", "COUNTERPARTY_DEFAULT", "OTHER"];
    public const string EventRecorded = "RECORDED", EventNotified = "NOTIFIED", EventClosed = "CLOSED";
    public static readonly string[] ClaimTypes = ["TIME", "COST", "TIME_AND_COST"];
    public const string ClaimDraft = "DRAFT", ClaimPending = "PENDING_APPROVAL", ClaimApproved = "APPROVED", ClaimSubmitted = "SUBMITTED",
        ClaimAccepted = "ACCEPTED", ClaimPartial = "PARTIALLY_ACCEPTED", ClaimRejected = "REJECTED", ClaimWithdrawn = "WITHDRAWN", ClaimCancelled = "CANCELLED";
    public static readonly string[] ClaimDecisions = [ClaimAccepted, ClaimPartial, ClaimRejected];
    public static readonly string[] EvidenceTypes = ["CLAUSE", "EVENT", "DOCUMENT", "FIELD_ISSUE"];
    /// <summary>Contract statuses in which events and claims can arise (signed and not yet closed out).</summary>
    public static readonly string[] InForce = ["ACTIVE", "SUSPENDED", "COMPLETED"];

    public static string Value(decimal? v, string? unit) =>
        v is null ? "—" : v.Value.ToString("0.####", CultureInfo.GetCultureInfo("vi-VN")) + (unit is not null && UnitLabels.TryGetValue(unit, out var u) ? u : "");
}

// ---- what the model returns and what survives the machine check ------------------------------------------------------------------
public sealed record ClauseFinding(int Page, string? ClauseRef, string ClauseType, string Title, string Quote, string? Summary, decimal? Value, string? Unit,
    decimal? Confidence);
public sealed record CheckedClause(ClauseFinding Finding, bool Kept, int PageNo, string ClauseType, decimal? Value, string? Unit, decimal? Confidence,
    string? Note, string? DiscardReason);

/// <summary>
/// The hard guard against invented clauses: a clause read by AI is kept only if its quote appears VERBATIM in the extracted text (after normalising
/// whitespace, typographic quotes/dashes and letter case). A value is kept only if that number is written in the quote. Pure functions – unit tested.
/// </summary>
public static class ClauseCheck
{
    public const int MinQuoteChars = 12, MaxQuoteChars = 3000;

    public static string Normalize(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var text = s.Normalize(NormalizationForm.FormC);
        var sb = new StringBuilder(text.Length);
        var space = false;
        foreach (var c0 in text)
        {
            var c = c0 switch
            {
                '“' or '”' or '„' or '«' or '»' => '"',
                '‘' or '’' or '‚' => '\'',
                '‐' or '‑' or '‒' or '–' or '—' or '−' => '-',
                _ => c0,
            };
            if (c is '­' or '​' or '﻿') continue;
            if (char.IsWhiteSpace(c)) { space = true; continue; }
            if (space && sb.Length > 0) sb.Append(' ');
            space = false;
            sb.Append(char.ToLowerInvariant(c));
        }
        return sb.ToString();
    }

    /// <summary>The page holding the quote: the hinted page first, then every page, then across a page break (reported as the first page).</summary>
    public static int? Locate(string quote, IReadOnlyList<string> normalizedPages, int hintedPage)
    {
        var q = Normalize(quote);
        if (q.Length == 0) return null;
        if (hintedPage >= 1 && hintedPage <= normalizedPages.Count && normalizedPages[hintedPage - 1].Contains(q, StringComparison.Ordinal)) return hintedPage;
        for (var i = 0; i < normalizedPages.Count; i++)
            if (normalizedPages[i].Contains(q, StringComparison.Ordinal)) return i + 1;
        for (var i = 0; i + 1 < normalizedPages.Count; i++)
            if ((normalizedPages[i] + " " + normalizedPages[i + 1]).Contains(q, StringComparison.Ordinal)) return i + 1;
        return null;
    }

    private static readonly Regex Number = new(@"\d+(?:[.,]\d+)*", RegexOptions.Compiled);

    /// <summary>Numbers written in a text, read both the Vietnamese way (1.000.000,5) and the English way (1,000,000.5).</summary>
    public static IEnumerable<decimal> Numbers(string text)
    {
        foreach (Match m in Number.Matches(text))
        {
            var raw = m.Value;
            var vn = raw.Replace(".", "").Replace(',', '.');
            var en = raw.Replace(",", "");
            if (decimal.TryParse(vn, NumberStyles.Number, CultureInfo.InvariantCulture, out var a)) yield return a;
            if (decimal.TryParse(en, NumberStyles.Number, CultureInfo.InvariantCulture, out var b) && b != a) yield return b;
        }
    }

    public static bool ValueInQuote(decimal value, string quote) => Numbers(quote).Any(n => n == value);

    public static CheckedClause Verify(ClauseFinding f, IReadOnlyList<string> normalizedPages)
    {
        var type = ContractIntelValues.ClauseTypes.ContainsKey(f.ClauseType ?? "") ? f.ClauseType! : "OTHER";
        var notes = new List<string>();
        if (type != f.ClauseType) notes.Add($"Loại “{f.ClauseType}” không hợp lệ – đã xếp vào Khác.");
        var confidence = f.Confidence is null ? null : (decimal?)Math.Clamp(f.Confidence.Value, 0m, 1m);
        var q = Normalize(f.Quote);
        if (q.Length < MinQuoteChars) return new(f, false, f.Page, type, null, null, confidence, null, "Trích dẫn quá ngắn để làm bằng chứng.");
        if (q.Length > MaxQuoteChars) return new(f, false, f.Page, type, null, null, confidence, null, "Trích dẫn quá dài – không phải một điều khoản.");
        var page = Locate(f.Quote, normalizedPages, f.Page);
        if (page is null) return new(f, false, f.Page, type, null, null, confidence, null, "Trích dẫn không có nguyên văn trong văn bản hợp đồng.");
        if (page != f.Page) notes.Add($"AI ghi trang {f.Page}; trích dẫn nằm ở trang {page}.");

        decimal? value = f.Value;
        var unit = f.Unit;
        if (value is not null && (unit is null || !ContractIntelValues.Units.Contains(unit)))
        {
            notes.Add($"Đơn vị “{unit}” không hợp lệ – đã bỏ giá trị {value}.");
            value = null; unit = null;
        }
        else if (value is { } v && (v < 0 || !ValueInQuote(v, f.Quote)))
        {
            notes.Add($"AI đưa giá trị {v.ToString(CultureInfo.InvariantCulture)} nhưng trích dẫn không chứa số này – đã bỏ, người xác nhận cần nhập.");
            value = null; unit = null;
        }
        else if (value is null) unit = null;
        return new(f, true, page.Value, type, value, unit, confidence, notes.Count == 0 ? null : string.Join(" ", notes), null);
    }

    /// <summary>Parses the model's answer: the record_clauses tool arguments, or a JSON object in the text.</summary>
    public static IReadOnlyList<ClauseFinding> Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        var start = json.IndexOf('{');
        var end = json.LastIndexOf('}');
        if (start < 0 || end <= start) return [];
        using var doc = JsonDocument.Parse(json[start..(end + 1)]);
        if (!doc.RootElement.TryGetProperty("clauses", out var arr) || arr.ValueKind != JsonValueKind.Array) return [];
        var list = new List<ClauseFinding>();
        foreach (var c in arr.EnumerateArray().Take(200))
        {
            if (c.ValueKind != JsonValueKind.Object) continue;
            string? S(string k) => c.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            decimal? D(string k) => c.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDecimal(out var d) ? d : null;
            var quote = S("quote");
            if (string.IsNullOrWhiteSpace(quote)) continue;
            var page = D("page") is { } p ? (int)Math.Clamp(p, 0, 100000) : 0;
            list.Add(new ClauseFinding(page, Trim(S("clauseRef"), 50), S("clauseType")?.Trim().ToUpperInvariant() ?? "OTHER",
                Trim(S("title"), 255) ?? "Điều khoản", quote, Trim(S("summary"), 2000), D("value"), S("unit")?.Trim().ToUpperInvariant(), D("confidence")));
        }
        return list;
    }

    private static string? Trim(string? s, int max) => string.IsNullOrWhiteSpace(s) ? null : (s.Trim().Length > max ? s.Trim()[..max] : s.Trim());

    /// <summary>
    /// Clauses that disagree with each other (same kind and unit, different values) or with the contract record (advance, retention, warranty).
    /// Rejected clauses are ignored. Nothing is changed automatically: a person decides which clause applies.
    /// </summary>
    public static IReadOnlyList<ClauseConflict> Conflicts(IEnumerable<ClauseDto> clauses, ContractTerms terms)
    {
        var live = clauses.Where(c => c.Status != ContractIntelValues.StatusRejected && c.ValueNumber is not null && c.ValueUnit is not null
            && c.ClauseType is not ("OTHER" or "DISPUTE" or "TERMINATION")).ToList();
        var result = new List<ClauseConflict>();
        foreach (var g in live.GroupBy(c => (c.ClauseType, c.ValueUnit)))
        {
            if (g.Select(c => c.ValueNumber).Distinct().Count() < 2) continue;
            var parts = g.OrderBy(c => c.PageNo ?? int.MaxValue)
                .Select(c => $"{ContractIntelValues.Value(c.ValueNumber, c.ValueUnit)} ({c.ClauseRef ?? c.Title}{(c.PageNo is { } p ? $", tr.{p}" : "")})");
            result.Add(new ClauseConflict("CLAUSES_DISAGREE", g.Key.ClauseType,
                $"Các điều khoản {ContractIntelValues.ClauseTypes[g.Key.ClauseType]} ghi khác nhau: {string.Join("; ", parts)}. Cần xác định điều khoản nào được áp dụng.",
                g.Select(c => c.Id).ToList()));
        }
        void Record(string type, string unit, decimal recorded, string label)
        {
            foreach (var c in live.Where(c => c.ClauseType == type && c.ValueUnit == unit && c.ValueNumber != recorded))
                result.Add(new ClauseConflict("CONTRACT_DATA_MISMATCH", type,
                    $"Điều khoản {c.ClauseRef ?? c.Title} ghi {ContractIntelValues.Value(c.ValueNumber, unit)} nhưng dữ liệu hợp đồng ghi {label} "
                    + $"{ContractIntelValues.Value(recorded, unit)}.", [c.Id]));
        }
        Record("ADVANCE", "PERCENT", terms.AdvancePercent, "tạm ứng");
        Record("RETENTION", "PERCENT", terms.RetentionPercent, "giữ lại");
        Record("WARRANTY", "MONTHS", terms.WarrantyMonths, "bảo hành");
        return result;
    }

    /// <summary>The binding notice period: the shortest confirmed NOTICE_PERIOD in days (the conservative reading when clauses differ).</summary>
    public static (int Days, long ClauseId)? NoticePeriod(IEnumerable<ClauseDto> clauses) =>
        clauses.Where(c => c.ClauseType == "NOTICE_PERIOD" && c.Status == ContractIntelValues.StatusConfirmed && c.ValueUnit == "DAYS" && c.ValueNumber > 0)
            .OrderBy(c => c.ValueNumber).Select(c => ((int)c.ValueNumber!.Value, c.Id)).Cast<(int, long)?>().FirstOrDefault();
}

public interface IContractIntelRepository
{
    Task<CiContract?> ContractAsync(long tenantId, long companyId, long id);
    Task<IReadOnlyList<ContractDocumentRef>> DocumentsAsync(long tenantId, long contractId);
    Task<bool> DocumentForEvidenceAsync(long tenantId, long contractId, long projectId, long documentId);
    Task<string?> FieldIssueNoAsync(long projectId, long fieldIssueId);
    Task<bool> InternalUserAsync(long tenantId, long userId);

    // reading
    Task<long> InsertAnalysisAsync(long tenantId, long companyId, NewAnalysis a, long userId);
    Task InsertPagesAsync(long tenantId, long analysisId, IReadOnlyList<string> pages);
    Task<IReadOnlyList<AnalysisDto>> AnalysesAsync(long contractId);
    Task<AnalysisHead?> AnalysisAsync(long tenantId, long id);
    Task<string?> PageAsync(long analysisId, int pageNo);
    Task<IReadOnlyList<string>> PagesAsync(long analysisId);

    // clauses
    Task<long> InsertClauseAsync(long tenantId, long companyId, long contractId, NewClause c, long userId);
    Task<IReadOnlyList<ClauseDto>> ClausesAsync(long contractId);
    Task<ClauseDto?> ClauseAsync(long tenantId, long id);
    Task<bool> ReviewClauseAsync(long id, string status, string clauseType, string title, string? summary, decimal? value, string? unit, string? note,
        long userId, byte[] rowVersion);
    /// <summary>References that would lose their basis if the clause were rejected: open obligations, active milestones, open events, live claims.</summary>
    Task<int> ClauseUsageAsync(long clauseId);

    // obligations & milestones
    Task<IReadOnlyList<ObligationDto>> ObligationsAsync(long contractId, DateOnly today);
    Task<ObligationHead?> ObligationAsync(long tenantId, long id);
    Task<long> InsertObligationAsync(long tenantId, long companyId, long contractId, long projectId, ObligationInput i, long userId);
    Task<bool> UpdateObligationAsync(long id, ObligationInput i, long userId, byte[] rowVersion);
    Task<bool> SetObligationStatusAsync(long id, string status, string? note, long userId, byte[] rowVersion);
    Task<IReadOnlyList<ContractMilestoneDto>> MilestonesAsync(long contractId, DateOnly today);
    Task<MilestoneHead?> MilestoneAsync(long tenantId, long id);
    Task<long> InsertMilestoneAsync(long tenantId, long projectId, long contractId, ContractMilestoneInput i, long userId);
    Task<bool> SetMilestoneStatusAsync(long id, string status, DateOnly? actualDate, string? note, long userId, byte[] rowVersion);

    // events
    Task<IReadOnlyList<ContractEventDto>> EventsAsync(long contractId);
    Task<ContractEventDto?> EventAsync(long tenantId, long id);
    Task<long> InsertEventAsync(long tenantId, long companyId, long contractId, long projectId, string eventNo, ContractEventInput i, long? noticeClauseId,
        DateOnly? noticeDueDate, long userId);
    Task<bool> NotifyEventAsync(long id, DateOnly notifiedOn, string reference, long userId, byte[] rowVersion);
    Task<bool> CloseEventAsync(long id, string note, long userId, byte[] rowVersion);

    // claims
    Task<IReadOnlyList<ContractClaimListItem>> ClaimsAsync(long contractId);
    Task<ContractClaimRow?> ClaimAsync(long tenantId, long id, bool forUpdate = false);
    Task<IReadOnlyList<ContractClaimEvidenceDto>> EvidenceAsync(long claimId);
    Task<long> InsertClaimAsync(long tenantId, long companyId, long contractId, long projectId, string claimNo, ContractClaimInput i, bool aiDrafted, long userId);
    Task<bool> UpdateClaimAsync(long id, ContractClaimInput i, long userId, byte[] rowVersion);
    Task<long> InsertEvidenceAsync(long tenantId, long claimId, ContractClaimEvidenceInput i, long userId);
    Task<bool> DeleteEvidenceAsync(long claimId, long evidenceId);
    Task SetClaimStatusAsync(long id, string status, string? note, long userId);
    Task SetClaimWorkflowAsync(long id, long instanceId, long userId);
    Task<bool> RecordSubmissionAsync(long id, DateOnly submittedOn, string reference, long userId, byte[] rowVersion);
    Task<bool> RecordDecisionAsync(long id, string status, decimal? awardedAmount, int? awardedDays, DateOnly decidedOn, string note, long userId,
        byte[] rowVersion);
    Task<bool> CloseClaimAsync(long id, string status, string note, long userId, byte[] rowVersion);

    // reminders (system job)
    Task<IReadOnlyList<(long TenantId, long CompanyId)>> ActiveCompaniesAsync();
    Task<IReadOnlyList<DueObligationRow>> DueObligationsAsync(long tenantId, long companyId, DateOnly until, DateOnly today);
    Task MarkObligationRemindedAsync(long id, DateOnly today);
    Task<IReadOnlyList<DueNoticeRow>> DueNoticesAsync(long tenantId, long companyId, DateOnly until, DateOnly today);
    Task MarkEventRemindedAsync(long id, DateOnly today);
}
