using System.Globalization;
using System.Text;
using System.Text.Json;
using Conbase.Application.Abstractions;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Analytics.Semantic;

// ------------------------------------------------------------------ formats
public static class ExportFormats
{
    public const string Xlsx = "XLSX", XlsxTemplate = "XLSX_TEMPLATE", Pdf = "PDF", Csv = "CSV";
    public static readonly string[] All = [Xlsx, XlsxTemplate, Pdf, Csv];
    public static string Extension(string f) => f switch { Pdf => ".pdf", Csv => ".csv", _ => ".xlsx" };
    public static string ContentType(string f) => f switch
    {
        Pdf => "application/pdf",
        Csv => "text/csv; charset=utf-8",
        _ => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
    };
}

// ------------------------------------------------------------------ contracts
public sealed record ExportRequest(string Format, IReadOnlyDictionary<string, ParamValue>? Parameters = null, long? TemplateId = null);
/// <param name="Status">QUEUED · RUNNING · DONE · DENIED (the recipient may not see this report / any of its data) · FAILED</param>
public sealed record ExportJobDto(long Id, long ReportId, string? ReportName, int? ReportVersion, string Format, string Status, string? Message,
    string? FileName, long? FileSize, int DeniedSections, long? ScheduleId, string? ScheduleName, DateTime CreatedAt, DateTime? FinishedAt,
    DateTime? ExpiresAt, bool CanDownload);
public sealed record ExportJobRow(long Id, long TenantId, long CompanyId, long UserId, long ReportId, long? ScheduleId, long? ScheduleRunId, string Format,
    long? TemplateId, string? ParametersJson, bool DeliverEmail, string Status, string? Message, string? ReportName, int? ReportVersion, string? FileName,
    string? ContentType, string? StorageKey, long? FileSize, string? Sha256, int DeniedSections, int DownloadCount, DateTime CreatedAt, DateTime? FinishedAt,
    DateTime? ExpiresAt, string? ScheduleName, string? CurrentReportName);
public sealed record ExportJobInsert(long TenantId, long CompanyId, long UserId, long ReportId, long? ScheduleId, long? ScheduleRunId, string Format,
    long? TemplateId, string? ParametersJson, bool DeliverEmail);
public sealed record ExportJobResult(string Status, string? Message, string? ReportName, int? ReportVersion, string? FileName, string? ContentType,
    string? StorageKey, long? FileSize, string? Sha256, int DeniedSections, DateTime? ExpiresAt);
/// <summary>A job the worker claimed, with the identity it must run as (read from core.AppUser at claim time).</summary>
public sealed record ClaimedExportJob(long Id, long TenantId, long CompanyId, long UserId, bool IsTenantAdmin);

/// <param name="TimeOfDay">HH:mm, Vietnam time (UTC+7).</param>
/// <param name="DayOfWeek">WEEKLY: 1 = Monday … 7 = Sunday.</param>
/// <param name="DayOfMonth">MONTHLY: 1 … 28 (every month has it).</param>
public sealed record ScheduleInput(long ReportId, string ScheduleName, string Format, long? TemplateId, IReadOnlyDictionary<string, ParamValue>? Parameters,
    string Frequency, string TimeOfDay, int? DayOfWeek, int? DayOfMonth, IReadOnlyList<long>? RecipientUserIds, bool DeliverEmail = false,
    bool IsActive = true, string? RowVersion = null);
public sealed record ScheduleRecipientDto(long UserId, string FullName, string? Email);
public sealed record ScheduleDto(long Id, long ReportId, string ReportName, string ScheduleName, string Format, long? TemplateId, string? TemplateName,
    IReadOnlyDictionary<string, ParamValue>? Parameters, string Frequency, string TimeOfDay, int? DayOfWeek, int? DayOfMonth, bool DeliverEmail,
    bool IsActive, DateTime? NextRunAt, DateTime? LastRunAt, string? LastStatus, IReadOnlyList<ScheduleRecipientDto> Recipients, long OwnerUserId,
    string OwnerName, string RowVersion);
public sealed record ScheduleRow(long Id, long TenantId, long CompanyId, long OwnerUserId, string OwnerName, long ReportId, string? ReportName,
    string ScheduleName, string Format, long? TemplateId, string? TemplateName, string? ParametersJson, string Frequency, TimeSpan TimeOfDay,
    byte? DayOfWeek, byte? DayOfMonth, bool DeliverEmail, bool IsActive, DateTime? NextRunAt, DateTime? LastRunAt, string? LastStatus, string RowVersion);
public sealed record ScheduleWrite(long TenantId, long CompanyId, long OwnerUserId, long ReportId, string ScheduleName, string Format, long? TemplateId,
    string? ParametersJson, string Frequency, TimeSpan TimeOfDay, int? DayOfWeek, int? DayOfMonth, bool DeliverEmail, bool IsActive, DateTime? NextRunAt);
public sealed record ScheduleRunJobDto(long JobId, long UserId, string FullName, string Status, string? Message, int DeniedSections);
public sealed record ScheduleRunDto(long Id, string TriggerKind, string Status, int Delivered, int Denied, int Failed, DateTime StartedAt,
    DateTime? FinishedAt, IReadOnlyList<ScheduleRunJobDto> Jobs);
public sealed record ScheduleRunRow(long Id, long ScheduleId, string TriggerKind, string Status, int Delivered, int Denied, int Failed, DateTime StartedAt,
    DateTime? FinishedAt);
public sealed record RunJobRow(long JobId, long RunId, long UserId, string FullName, string Status, string? Message, int DeniedSections);
public sealed record RecipientCandidate(long UserId, string FullName, string? Email, string UserName);
/// <summary>A user as stored now; <paramref name="InCompany"/>: assigned to the schedule's company (core.UserCompany).</summary>
public sealed record RecipientUser(long Id, long TenantId, string UserName, string FullName, string? Email, string UserType, string Status, bool IsLocked,
    bool IsDeleted, bool IsTenantAdmin, bool InCompany)
{
    public bool CanReceive => !IsDeleted && !IsLocked && Status == "ACTIVE" && UserType == "INTERNAL" && InCompany;
}
public sealed record DueSchedule(long Id, long TenantId, long CompanyId, long OwnerUserId, DateTime NextRunAt, string Frequency, TimeSpan TimeOfDay,
    byte? DayOfWeek, byte? DayOfMonth);

public interface IStudioDistributionRepository
{
    // exports
    Task<long> InsertExportJobAsync(ExportJobInsert j);
    /// <summary>The job only if it was produced for <paramref name="userId"/> (a file is never served to anyone else).</summary>
    Task<ExportJobRow?> GetExportJobAsync(long tenantId, long userId, long id);
    Task<ExportJobRow?> GetExportJobByIdAsync(long id);
    Task<IReadOnlyList<ExportJobRow>> ListExportJobsAsync(long tenantId, long userId, int take);
    Task<int> PendingExportJobsAsync(long tenantId, long userId);
    /// <summary>QUEUED → RUNNING (oldest first); jobs left RUNNING by a stopped worker for over 30 minutes are queued again first.</summary>
    Task<IReadOnlyList<ClaimedExportJob>> ClaimExportJobsAsync(int take);
    Task CompleteExportJobAsync(long id, ExportJobResult r);
    Task IncrementDownloadAsync(long id);
    Task<RecipientUser?> GetRecipientAsync(long tenantId, long companyId, long userId);
    Task<IReadOnlyList<RecipientUser>> GetRecipientsAsync(long tenantId, long companyId, IReadOnlyList<long> userIds);
    Task<IReadOnlyList<RecipientCandidate>> SearchRecipientsAsync(long tenantId, long companyId, string? search, int take);
    Task EnqueueEmailAsync(long tenantId, string recipient, string subject, string body);
    // schedules
    Task<IReadOnlyList<ScheduleRow>> ListSchedulesAsync(long tenantId, long ownerUserId);
    Task<ScheduleRow?> GetScheduleAsync(long tenantId, long id);
    Task<long> InsertScheduleAsync(ScheduleWrite s);
    /// <summary>Optimistic concurrency: false when the row changed meanwhile.</summary>
    Task<bool> UpdateScheduleAsync(long id, ScheduleWrite s, string rowVersion);
    Task DeleteScheduleAsync(long id);
    Task SetRecipientsAsync(long scheduleId, IReadOnlyList<long> userIds);
    Task<IReadOnlyList<(long ScheduleId, ScheduleRecipientDto Recipient)>> RecipientsAsync(IReadOnlyList<long> scheduleIds);
    Task<IReadOnlyList<DueSchedule>> DueSchedulesAsync(DateTime nowUtc, int take);
    /// <summary>Moves NextRunAt from <paramref name="expected"/> to <paramref name="next"/>; false when another worker already did (no double run).</summary>
    Task<bool> AdvanceScheduleAsync(long id, DateTime expected, DateTime? next, DateTime nowUtc);
    Task DeactivateScheduleAsync(long id, string lastStatus);
    Task<bool> HasOpenRunAsync(long scheduleId);
    /// <summary>Creates the run and one queued job per recipient in one transaction (a run is never seen without its jobs).</summary>
    Task<long> StartRunAsync(long tenantId, long companyId, long scheduleId, long reportId, string format, long? templateId, string? parametersJson,
        bool deliverEmail, string triggerKind);
    Task<IReadOnlyList<(long RunId, long TenantId, long ScheduleId)>> FinishedOpenRunsAsync(int take);
    Task<IReadOnlyList<RunJobRow>> RunJobsAsync(IReadOnlyList<long> runIds);
    Task FinalizeRunAsync(long runId, long scheduleId, string status, int delivered, int denied, int failed);
    Task<IReadOnlyList<ScheduleRunRow>> RunsAsync(long scheduleId, int take);
}

/// <summary>Writes the files. Implementations never evaluate anything from the template and write text cells as text (no formula injection).</summary>
public interface IReportExporter
{
    byte[] Xlsx(ExportDocument doc);
    byte[] Csv(ExportDocument doc);
    byte[] Pdf(ExportDocument doc);
    /// <summary>Fills an analysed .xlsx template with the run (sections matched by template block id); notes say what could not be filled.</summary>
    TemplateFill FillTemplate(ExportDocument doc, byte[] template, IReadOnlyList<TemplateMapping> mappings);
}
public sealed record TemplateFill(byte[] Content, IReadOnlyList<string> Notes);

// ------------------------------------------------------------------ export model (pure: tested without a database)
/// <param name="Unit">MONEY · PERCENT · … (from the semantic model), null for dimensions.</param>
public sealed record ExportColumn(string Code, string Label, bool Numeric, int? Decimals, string? Unit, string? Bucket = null);
/// <param name="Type">KPI · TABLE · MATRIX · CHART · TEXT</param>
/// <param name="Note">Why the block is empty (denied / error) or how it was exported (chart as data table, truncated…).</param>
public sealed record ExportBlock(string Id, string Type, string? Title, string? Text, IReadOnlyList<ExportColumn> Columns, IReadOnlyList<object?[]> Rows,
    object?[]? Totals, string? Note, bool Denied, SectionRun Section);
public sealed record ExportDocument(string ReportName, int? Version, string RecipientName, DateTime RunAtUtc, IReadOnlyList<AppliedParameter> Parameters,
    IReadOnlyList<ExportBlock> Blocks, IReadOnlyList<LineageItem> Lineage, StudioReportRun Run)
{
    public static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);
    public DateTime RunAtLocal => RunAtUtc + VietnamOffset;
}

public static class ReportExportModel
{
    public const string DeniedNote = "Người nhận không có quyền xem dữ liệu của phần này – phần này được để trống.";
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");

    public static ExportDocument Build(StudioReportRun run, string reportName, string recipientName)
    {
        var blocks = run.Sections.Select(Block).ToList();
        var lineage = run.Sections.SelectMany(s => (IEnumerable<LineageItem>?)s.Result?.Lineage ?? s.Matrix?.Lineage ?? [])
            .GroupBy(l => l.MeasureCode).Select(g => g.First()).ToList();
        return new ExportDocument(reportName, run.Version, recipientName, run.RunAt, run.Parameters, blocks, lineage, run);
    }

    public static ExportColumn Column(SemanticColumn c) =>
        new(c.Code, c.Label, c.Kind is not ("DIMENSION" or "LABEL"), c.Decimals, c.Kind is "DIMENSION" or "LABEL" ? null : c.Unit, c.Bucket);

    private static ExportBlock Block(SectionRun s)
    {
        if (s.Type == "TEXT") return new ExportBlock(s.Id, s.Type, s.Title, s.Text, [], [], null, null, false, s);
        if (s.Denied) return new ExportBlock(s.Id, s.Type, s.Title, null, [], [], null, DeniedNote, true, s);
        if (s.Error is not null) return new ExportBlock(s.Id, s.Type, s.Title, null, [], [], null, "Không chạy được phần này: " + s.Error, false, s);
        if (s.Matrix is { } m) return Matrix(s, m);
        var r = s.Result!;
        var cols = r.Columns.Select(Column).ToList();
        var notes = new List<string>();
        if (s.Type == "CHART") notes.Add("Biểu đồ được xuất dưới dạng bảng số liệu.");
        if (r.Truncated) notes.Add($"Chỉ gồm {r.Rows.Count:N0} dòng đầu (giới hạn {r.Limit:N0} dòng).");
        if (s.Type == "KPI")
        {
            // one row per measure: "Chỉ tiêu | Giá trị"
            var row = r.Rows.Count > 0 ? r.Rows[0] : new object?[cols.Count];
            return new ExportBlock(s.Id, s.Type, s.Title, null, cols, [row], null, notes.Count == 0 ? null : string.Join(" ", notes), false, s);
        }
        if (r.Rows.Count == 0) notes.Add("Không có dữ liệu phù hợp.");
        return new ExportBlock(s.Id, s.Type, s.Title, null, cols, r.Rows, r.Totals, notes.Count == 0 ? null : string.Join(" ", notes), false, s);
    }

    private static ExportBlock Matrix(SectionRun s, MatrixResult m)
    {
        var cols = m.RowColumns.Select(Column).ToList();
        var single = m.Measures.Count == 1;
        foreach (var k in m.ColumnKeys)
            foreach (var me in m.Measures)
                cols.Add(Column(me) with { Code = me.Code, Label = single ? k.Label ?? "(trống)" : $"{k.Label ?? "(trống)"} – {me.Label}" });
        foreach (var me in m.Measures) cols.Add(Column(me) with { Label = single ? "Tổng" : $"Tổng – {me.Label}" });
        var rows = new List<object?[]>();
        foreach (var r in m.Rows)
        {
            var line = new List<object?>(r.Headers);
            foreach (var cell in r.Cells) for (var i = 0; i < m.Measures.Count; i++) line.Add(cell?[i]);
            line.AddRange(r.Total);
            rows.Add([.. line]);
        }
        object?[]? totals = null;
        if (m.GrandTotal is not null)
        {
            var t = new List<object?>(new object?[m.RowColumns.Count]);
            foreach (var ct in m.ColumnTotals) for (var i = 0; i < m.Measures.Count; i++) t.Add(ct?[i]);
            t.AddRange(m.GrandTotal);
            totals = [.. t];
        }
        var note = m.Truncated ? "Ma trận đã bị cắt bớt theo giới hạn số dòng / cột." : rows.Count == 0 ? "Không có dữ liệu phù hợp." : null;
        return new ExportBlock(s.Id, s.Type, s.Title, null, cols, rows, totals, note, false, s);
    }

    /// <summary>Display text of a value (PDF / CSV): numbers in Vietnamese format with the column's decimals; % for PERCENT.</summary>
    public static string Format(object? v, ExportColumn c)
    {
        switch (v)
        {
            case null: return "";
            case DateTime dt: return dt.TimeOfDay == TimeSpan.Zero ? dt.ToString("dd/MM/yyyy", Vi) : dt.ToString("dd/MM/yyyy HH:mm", Vi);
            case DateOnly d: return d.ToString("dd/MM/yyyy", Vi);
            case bool b: return b ? "Có" : "Không";
            case string s: return s;
        }
        if (v is IConvertible conv && IsNumber(v))
        {
            var d = conv.ToDecimal(CultureInfo.InvariantCulture);
            var dec = c.Decimals ?? (c.Unit == "PERCENT" ? 1 : d == Math.Truncate(d) ? 0 : 2);
            return d.ToString("N" + Math.Clamp(dec, 0, 6), Vi) + (c.Unit == "PERCENT" ? " %" : "");
        }
        return v.ToString() ?? "";
    }

    public static bool IsNumber(object? v) => v is decimal or double or float or int or long or short or byte;

    public static string ParameterText(AppliedParameter p)
    {
        var value = p.Values is { Count: > 0 } ? string.Join(", ", p.Values) : p.Op == FilterOps.Between ? $"{p.Value} – {p.Value2}"
            : p.Op == FilterOps.ThisMonth ? "tháng này" : p.Op == FilterOps.ThisYear ? "năm nay" : p.Op == FilterOps.LastDays ? $"{p.Value} ngày gần nhất" : p.Value;
        return $"{p.Label}: {(string.IsNullOrEmpty(value) ? "(tất cả)" : value)}";
    }

    /// <summary>CSV cell: a leading = + - @ (or tab / CR) is neutralised with an apostrophe so no spreadsheet runs it as a formula.</summary>
    public static string CsvCell(string s)
    {
        if (s.Length > 0 && "=+-@\t\r".Contains(s[0])) s = "'" + s;
        return s.IndexOfAny([',', '"', '\n', '\r', ';']) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
    }

    public static string SafeFileName(string name)
    {
        var sb = new StringBuilder();
        foreach (var ch in name.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            var c = ch is 'đ' ? 'd' : ch is 'Đ' ? 'D' : ch;
            sb.Append(char.IsAsciiLetterOrDigit(c) ? c : c is '-' or '_' ? c : '_');
        }
        var s = System.Text.RegularExpressions.Regex.Replace(sb.ToString(), "_+", "_").Trim('_');
        if (s.Length == 0) s = "BaoCao";
        return s.Length > 80 ? s[..80] : s;
    }
}

// ------------------------------------------------------------------ calendar (Vietnam time, no daylight saving)
public static class ScheduleCalendar
{
    public static readonly string[] Frequencies = ["DAILY", "WEEKLY", "MONTHLY"];
    private static readonly TimeSpan Offset = ExportDocument.VietnamOffset;

    /// <summary>First run strictly after <paramref name="afterUtc"/>; returned in UTC.</summary>
    public static DateTime Next(string frequency, TimeSpan timeOfDay, int? dayOfWeek, int? dayOfMonth, DateTime afterUtc)
    {
        var local = afterUtc + Offset;
        for (var i = 0; i <= 62; i++)
        {
            var date = local.Date.AddDays(i);
            var ok = frequency switch
            {
                "DAILY" => true,
                "WEEKLY" => ((int)date.DayOfWeek + 6) % 7 + 1 == dayOfWeek,
                "MONTHLY" => date.Day == dayOfMonth,
                _ => throw new ArgumentOutOfRangeException(nameof(frequency)),
            };
            var at = date + timeOfDay;
            if (ok && at > local) return DateTime.SpecifyKind(at - Offset, DateTimeKind.Utc);
        }
        throw new InvalidOperationException("No schedule date within 62 days.");
    }

    public static TimeSpan? ParseTime(string? s) =>
        TimeSpan.TryParseExact(s?.Trim(), [@"hh\:mm", @"h\:mm"], CultureInfo.InvariantCulture, out var t) && t >= TimeSpan.Zero && t < TimeSpan.FromDays(1)
            ? t : null;
}

// ------------------------------------------------------------------ on-demand exports
/// <summary>
/// Export requests: the file is produced in the background AS the requester (rights and scope checked when it runs) and only they can
/// download it. A template export uses one of the requester's own analysed Excel templates.
/// </summary>
public sealed class StudioExportService(IStudioDistributionRepository repo, IStudioReportRepository reports, IStudioTemplateRepository templates,
    IAuthorizationService authz, ICurrentUser me, IAuditService audit, IFileStorage storage, IClock clock, Security.IExportSecurityPipeline pipeline)
{
    public const int MaxPendingPerUser = 5, ListSize = 50;
    private static readonly JsonSerializerOptions Json = AnalyticsService.Json;

    internal static async Task EnsureViewAsync(IAuthorizationService authz)
    {
        var perms = await authz.GetPermissionsAsync();
        if (!perms.Contains(Permissions.Report.View) && !perms.Contains(Permissions.Report.Manage)) throw new ForbiddenException();
    }

    public async Task<ExportJobDto> RequestAsync(long reportId, ExportRequest input)
    {
        await EnsureViewAsync(authz);
        var format = (input.Format ?? "").Trim().ToUpperInvariant();
        if (!ExportFormats.All.Contains(format)) throw ValidationException.For("format", "Định dạng xuất phải là XLSX, XLSX_TEMPLATE, PDF hoặc CSV.");
        var report = await reports.GetStudioReportAsync(me.TenantId, me.UserId, reportId) ?? throw new NotFoundException("Báo cáo", reportId);
        var templateId = await CheckTemplateAsync(templates, me, format, input.TemplateId, me.UserId);
        CheckParameters(report.DefinitionJson, input.Parameters);
        if (await repo.PendingExportJobsAsync(me.TenantId, me.UserId) >= MaxPendingPerUser)
            throw ValidationException.For("format", $"Bạn đang có {MaxPendingPerUser} yêu cầu xuất chưa xong – vui lòng đợi các tệp đó hoàn tất.");
        var id = await repo.InsertExportJobAsync(new ExportJobInsert(me.TenantId, me.CompanyId, me.UserId, report.Id, null, null, format, templateId,
            input.Parameters is { Count: > 0 } ? JsonSerializer.Serialize(input.Parameters, Json) : null, false));
        await audit.WriteAsync("EXPORT_REQUEST", "rpt.ExportJob", id, null, new { ReportId = report.Id, report.ReportName, Format = format, TemplateId = templateId });
        return await GetAsync(id);
    }

    internal static async Task<long?> CheckTemplateAsync(IStudioTemplateRepository templates, ICurrentUser me, string format, long? templateId, long ownerUserId)
    {
        if (format != ExportFormats.XlsxTemplate)
        {
            if (templateId is not null) throw ValidationException.For("templateId", "Chỉ định dạng XLSX_TEMPLATE mới dùng mẫu Excel.");
            return null;
        }
        if (templateId is null) throw ValidationException.For("templateId", "Hãy chọn mẫu Excel để điền số liệu.");
        var t = await templates.GetTemplateAsync(me.TenantId, ownerUserId, templateId.Value)
            ?? throw ValidationException.For("templateId", "Không tìm thấy mẫu Excel (chỉ dùng được mẫu do chính bạn tải lên).");
        if (t.SourceKind != "EXCEL" || t.Status != "ANALYZED")
            throw ValidationException.For("templateId", "Chỉ điền được vào mẫu Excel (.xlsx) đã phân tích thành công – ảnh mẫu không dùng để xuất.");
        return t.Id;
    }

    /// <summary>Reader values are checked against the report's parameters now (bad values are refused now, not in the background).</summary>
    internal static void CheckParameters(string definitionJson, IReadOnlyDictionary<string, ParamValue>? values)
    {
        var def = StudioReportService.Parse(definitionJson);
        StudioReportService.ApplyParameters(def.Parameters, values);
    }

    public async Task<IReadOnlyList<ExportJobDto>> ListAsync()
    {
        await EnsureViewAsync(authz);
        return (await repo.ListExportJobsAsync(me.TenantId, me.UserId, ListSize)).Select(r => ToDto(r, clock.UtcNow)).ToList();
    }

    public async Task<ExportJobDto> GetAsync(long id)
    {
        await EnsureViewAsync(authz);
        var row = await repo.GetExportJobAsync(me.TenantId, me.UserId, id) ?? throw new NotFoundException("Tệp xuất", id);
        return ToDto(row, clock.UtcNow);
    }

    /// <summary>
    /// The requester's own file, handed over through the Export Security Pipeline at download time (policy, watermark and export audit apply
    /// to the person downloading, with the policy in force now). The background job only stores the file privately; its e-mail holds a link.
    /// </summary>
    public async Task<Security.ExportResult> DownloadAsync(long id, CancellationToken ct)
    {
        await EnsureViewAsync(authz);
        var row = await repo.GetExportJobAsync(me.TenantId, me.UserId, id) ?? throw new NotFoundException("Tệp xuất", id);
        if (row.Status != "DONE" || row.StorageKey is null) throw ValidationException.For("id", "Tệp chưa sẵn sàng để tải.");
        if (row.ExpiresAt is { } exp && exp <= clock.UtcNow) throw ValidationException.For("id", "Tệp đã hết hạn tải – hãy xuất lại báo cáo.");
        var fileName = row.FileName ?? $"BaoCao{ExportFormats.Extension(row.Format)}";
        var request = new Security.ExportRequest(Security.ExportModules.ReportStudio,
            row.ScheduleId is null ? Security.ExportDocumentTypes.StudioReport : Security.ExportDocumentTypes.StudioScheduledReport,
            Security.ExportFormats.FromFileName(fileName), fileName, $"RPT-{row.ReportId}", "rpt.ExportJob", row.Id);
        return await pipeline.ExportAsync(request, async () =>
        {
            byte[] content;
            await using (var stream = await storage.OpenReadAsync(row.StorageKey, ct))
            using (var ms = new MemoryStream())
            {
                await stream.CopyToAsync(ms, ct);
                content = ms.ToArray();
            }
            await repo.IncrementDownloadAsync(row.Id);
            await audit.WriteAsync("DOWNLOAD", "rpt.ExportJob", row.Id, null, new { row.ReportId, row.FileName, row.Sha256 });
            return new Security.ExportFile(content, row.ContentType ?? ExportFormats.ContentType(row.Format), fileName);
        });
    }

    internal static ExportJobDto ToDto(ExportJobRow r, DateTime now) =>
        new(r.Id, r.ReportId, r.ReportName ?? r.CurrentReportName, r.ReportVersion, r.Format, r.Status, r.Message, r.FileName, r.FileSize, r.DeniedSections,
            r.ScheduleId, r.ScheduleName, r.CreatedAt, r.FinishedAt, r.ExpiresAt,
            r.Status == "DONE" && r.StorageKey is not null && (r.ExpiresAt is null || r.ExpiresAt > now));
}

// ------------------------------------------------------------------ schedules
/// <summary>
/// Report schedules: who receives which report, when and in which format. Recipients are internal users of the company to whom the report is
/// visible; each one gets a file produced with THEIR rights at run time (never the owner's), in-app and optionally by an e-mail that holds a
/// link only. Rights that changed since the schedule was saved are applied when it runs.
/// </summary>
public sealed class StudioScheduleService(IStudioDistributionRepository repo, IStudioReportRepository reports, IStudioTemplateRepository templates,
    IAuthorizationService authz, ICurrentUser me, IAuditService audit, IClock clock)
{
    public const int MaxRecipients = 50, MaxSchedulesPerUser = 50, RunHistory = 20;
    private static readonly JsonSerializerOptions Json = AnalyticsService.Json;

    public async Task<IReadOnlyList<ScheduleDto>> ListAsync()
    {
        await authz.EnsurePermissionAsync(Permissions.Report.Manage);
        var rows = await repo.ListSchedulesAsync(me.TenantId, me.UserId);
        return await ToDtosAsync(rows);
    }

    public async Task<ScheduleDto> GetAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Report.Manage);
        return (await ToDtosAsync([await OwnAsync(id)]))[0];
    }

    private async Task<ScheduleRow> OwnAsync(long id)
    {
        var s = await repo.GetScheduleAsync(me.TenantId, id);
        if (s is null || s.OwnerUserId != me.UserId) throw new NotFoundException("Lịch gửi báo cáo", id);
        return s;
    }

    public async Task<ScheduleDto> CreateAsync(ScheduleInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Report.Manage);
        if ((await repo.ListSchedulesAsync(me.TenantId, me.UserId)).Count >= MaxSchedulesPerUser)
            throw ValidationException.For("scheduleName", $"Mỗi người dùng tối đa {MaxSchedulesPerUser} lịch gửi báo cáo.");
        var (write, recipients) = await ValidateAsync(input);
        var id = await repo.InsertScheduleAsync(write);
        await repo.SetRecipientsAsync(id, recipients);
        await audit.WriteAsync("CREATE", "rpt.ReportSchedule", id, null, Snapshot(write, recipients));
        return await GetAsync(id);
    }

    public async Task<ScheduleDto> UpdateAsync(long id, ScheduleInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Report.Manage);
        var before = await OwnAsync(id);
        if (string.IsNullOrEmpty(input.RowVersion)) throw ValidationException.For("rowVersion", "Thiếu phiên bản dữ liệu.");
        var (write, recipients) = await ValidateAsync(input);
        if (!await repo.UpdateScheduleAsync(id, write, input.RowVersion)) throw new ConflictException("Lịch gửi đã được thay đổi bởi phiên khác – hãy tải lại.");
        await repo.SetRecipientsAsync(id, recipients);
        await audit.WriteAsync("UPDATE", "rpt.ReportSchedule", id, new { before.ScheduleName, before.Format, before.Frequency, before.IsActive },
            Snapshot(write, recipients));
        return await GetAsync(id);
    }

    public async Task DeleteAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Report.Manage);
        var s = await OwnAsync(id);
        await repo.DeleteScheduleAsync(s.Id);
        await audit.WriteAsync("DELETE", "rpt.ReportSchedule", s.Id, new { s.ScheduleName, s.ReportId }, null);
    }

    /// <summary>Queues a run now (same per-recipient rights as a scheduled run); the next scheduled time is unchanged.</summary>
    public async Task<ScheduleRunDto> RunNowAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Report.Manage);
        var s = await OwnAsync(id);
        if (await reports.GetStudioReportAsync(me.TenantId, me.UserId, s.ReportId) is null)
            throw ValidationException.For("reportId", "Bạn không còn quyền xem báo cáo của lịch này.");
        if (await repo.HasOpenRunAsync(s.Id)) throw ValidationException.For("id", "Lịch này đang có một lượt gửi chưa xong.");
        var runId = await ReportDistributionProcessor.StartRunAsync(repo, s.Id, s.TenantId, s.CompanyId, s.Format, s.TemplateId, s.ParametersJson,
            s.DeliverEmail, s.ReportId, "MANUAL");
        await audit.WriteAsync("RUN", "rpt.ReportSchedule", s.Id, null, new { RunId = runId, Trigger = "MANUAL" });
        return (await RunsAsync(id)).First(r => r.Id == runId);
    }

    public async Task<IReadOnlyList<ScheduleRunDto>> RunsAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Report.Manage);
        var s = await OwnAsync(id);
        var runs = await repo.RunsAsync(s.Id, RunHistory);
        var jobs = (await repo.RunJobsAsync(runs.Select(r => r.Id).ToList())).ToLookup(j => j.RunId);
        return runs.Select(r => new ScheduleRunDto(r.Id, r.TriggerKind, r.Status, r.Delivered, r.Denied, r.Failed, r.StartedAt, r.FinishedAt,
            jobs[r.Id].Select(j => new ScheduleRunJobDto(j.JobId, j.UserId, j.FullName, j.Status, j.Message, j.DeniedSections)).ToList())).ToList();
    }

    public async Task<IReadOnlyList<RecipientCandidate>> RecipientCandidatesAsync(string? search)
    {
        await authz.EnsurePermissionAsync(Permissions.Report.Manage);
        return await repo.SearchRecipientsAsync(me.TenantId, me.CompanyId, string.IsNullOrWhiteSpace(search) ? null : search.Trim(), 20);
    }

    private async Task<(ScheduleWrite, IReadOnlyList<long>)> ValidateAsync(ScheduleInput i)
    {
        var errors = new Dictionary<string, string[]>();
        void Err(string f, string m) => errors[f] = [m];
        var name = (i.ScheduleName ?? "").Trim();
        if (name.Length is 0 or > 200) Err("scheduleName", "Tên lịch gửi bắt buộc, tối đa 200 ký tự.");
        var format = (i.Format ?? "").Trim().ToUpperInvariant();
        if (!ExportFormats.All.Contains(format)) Err("format", "Định dạng phải là XLSX, XLSX_TEMPLATE, PDF hoặc CSV.");
        var freq = (i.Frequency ?? "").Trim().ToUpperInvariant();
        if (!ScheduleCalendar.Frequencies.Contains(freq)) Err("frequency", "Tần suất phải là DAILY, WEEKLY hoặc MONTHLY.");
        var time = ScheduleCalendar.ParseTime(i.TimeOfDay);
        if (time is null) Err("timeOfDay", "Giờ gửi phải theo dạng HH:mm (giờ Việt Nam).");
        int? dow = freq == "WEEKLY" ? i.DayOfWeek : null, dom = freq == "MONTHLY" ? i.DayOfMonth : null;
        if (freq == "WEEKLY" && dow is not (>= 1 and <= 7)) Err("dayOfWeek", "Chọn thứ trong tuần (1 = thứ Hai … 7 = Chủ nhật).");
        if (freq == "MONTHLY" && dom is not (>= 1 and <= 28)) Err("dayOfMonth", "Chọn ngày trong tháng từ 1 đến 28.");
        var ids = (i.RecipientUserIds ?? []).Distinct().ToList();
        if (ids.Count == 0) Err("recipientUserIds", "Chọn ít nhất một người nhận.");
        if (ids.Count > MaxRecipients) Err("recipientUserIds", $"Tối đa {MaxRecipients} người nhận.");
        if (errors.Count > 0) throw new ValidationException(errors.First().Value[0], errors);

        var report = await reports.GetStudioReportAsync(me.TenantId, me.UserId, i.ReportId) ?? throw new NotFoundException("Báo cáo", i.ReportId);
        var templateId = await StudioExportService.CheckTemplateAsync(templates, me, format, i.TemplateId, me.UserId);
        StudioExportService.CheckParameters(report.DefinitionJson, i.Parameters);

        // recipients: active internal users of this company who can see the report (rights to its DATA are applied per recipient at run time)
        var users = (await repo.GetRecipientsAsync(me.TenantId, me.CompanyId, ids)).ToDictionary(u => u.Id);
        foreach (var uid in ids)
        {
            if (!users.TryGetValue(uid, out var u)) throw ValidationException.For("recipientUserIds", $"Người nhận #{uid} không thuộc doanh nghiệp này.");
            if (!u.CanReceive)
                throw ValidationException.For("recipientUserIds", $"{u.FullName}: chỉ gửi được cho người dùng nội bộ đang hoạt động của công ty hiện tại.");
            if (await reports.GetStudioReportAsync(me.TenantId, uid, report.Id) is null)
                throw ValidationException.For("recipientUserIds", $"{u.FullName} chưa được chia sẻ báo cáo “{report.ReportName}” – hãy chia sẻ trước khi lập lịch.");
            if (i.DeliverEmail && string.IsNullOrWhiteSpace(u.Email))
                throw ValidationException.For("deliverEmail", $"{u.FullName} chưa có địa chỉ e-mail – bỏ chọn gửi e-mail hoặc cập nhật hồ sơ người dùng.");
        }
        var next = i.IsActive ? ScheduleCalendar.Next(freq, time!.Value, dow, dom, clock.UtcNow) : (DateTime?)null;
        return (new ScheduleWrite(me.TenantId, me.CompanyId, me.UserId, report.Id, name, format, templateId,
            i.Parameters is { Count: > 0 } ? JsonSerializer.Serialize(i.Parameters, Json) : null, freq, time!.Value, dow, dom, i.DeliverEmail, i.IsActive, next), ids);
    }

    private static object Snapshot(ScheduleWrite w, IReadOnlyList<long> recipients) =>
        new { w.ScheduleName, w.ReportId, w.Format, w.TemplateId, w.Frequency, TimeOfDay = w.TimeOfDay.ToString(@"hh\:mm"), w.DayOfWeek, w.DayOfMonth,
            w.DeliverEmail, w.IsActive, w.NextRunAt, Recipients = recipients };

    private async Task<IReadOnlyList<ScheduleDto>> ToDtosAsync(IReadOnlyList<ScheduleRow> rows)
    {
        var recipients = (await repo.RecipientsAsync(rows.Select(r => r.Id).ToList())).ToLookup(x => x.ScheduleId, x => x.Recipient);
        return rows.Select(s => new ScheduleDto(s.Id, s.ReportId, s.ReportName ?? $"#{s.ReportId}", s.ScheduleName, s.Format, s.TemplateId, s.TemplateName,
            s.ParametersJson is null ? null : JsonSerializer.Deserialize<Dictionary<string, ParamValue>>(s.ParametersJson, Json), s.Frequency,
            s.TimeOfDay.ToString(@"hh\:mm"), s.DayOfWeek, s.DayOfMonth, s.DeliverEmail, s.IsActive, s.NextRunAt, s.LastRunAt, s.LastStatus,
            recipients[s.Id].ToList(), s.OwnerUserId, s.OwnerName, s.RowVersion)).ToList();
    }
}

// ------------------------------------------------------------------ background processing
public sealed class StudioDistributionOptions
{
    /// <summary>Public address of the web app, used in e-mail links (e.g. https://erp.example.vn). Without it the e-mail names the menu path.</summary>
    public string? AppUrl { get; set; }
    public int ExportRetentionDays { get; set; } = 30;
}

/// <summary>
/// Work done by the distribution worker. <see cref="ProcessJobAsync"/> must run in a scope acting AS the job's user
/// (<see cref="SystemActor.ActAsRecipient"/>): the report is run with that person's permissions and data scope as they are now.
/// </summary>
public sealed class ReportDistributionProcessor(IStudioDistributionRepository repo, IStudioReportRepository reports, IStudioTemplateRepository templates,
    StudioReportService runner, IReportExporter exporter, IFileStorage storage, INotificationService notify, IAuthorizationService authz, ICurrentUser me,
    IAuditService audit, IClock clock, StudioDistributionOptions options)
{
    public const int BatchSize = 20;
    private static readonly JsonSerializerOptions Json = AnalyticsService.Json;

    internal static Task<long> StartRunAsync(IStudioDistributionRepository repo, long scheduleId, long tenantId, long companyId, string format,
        long? templateId, string? parametersJson, bool deliverEmail, long reportId, string trigger) =>
        repo.StartRunAsync(tenantId, companyId, scheduleId, reportId, format, templateId, parametersJson, deliverEmail, trigger);

    /// <summary>Starts the runs that are due (system scope). A schedule whose owner left or was locked is switched off instead of sending.</summary>
    public async Task<int> StartDueSchedulesAsync(CancellationToken ct)
    {
        var now = clock.UtcNow;
        var started = 0;
        foreach (var d in await repo.DueSchedulesAsync(now, BatchSize))
        {
            ct.ThrowIfCancellationRequested();
            var next = ScheduleCalendar.Next(d.Frequency, d.TimeOfDay, d.DayOfWeek, d.DayOfMonth, now);
            if (!await repo.AdvanceScheduleAsync(d.Id, d.NextRunAt, next, now)) continue; // another worker took it
            var s = await repo.GetScheduleAsync(d.TenantId, d.Id);
            if (s is null) continue;
            var owner = await repo.GetRecipientAsync(d.TenantId, d.CompanyId, d.OwnerUserId);
            if (owner is null || !owner.CanReceive)
            {
                await repo.DeactivateScheduleAsync(d.Id, "FAILED");
                continue;
            }
            if (await repo.HasOpenRunAsync(d.Id)) continue; // previous run still producing files: skip this slot rather than pile up
            await StartRunAsync(repo, s.Id, s.TenantId, s.CompanyId, s.Format, s.TemplateId, s.ParametersJson, s.DeliverEmail, s.ReportId, "SCHEDULE");
            started++;
        }
        return started;
    }

    /// <summary>Produces one file AS the current (recipient) user. Never throws for business outcomes: the job ends DONE, DENIED or FAILED.</summary>
    public async Task<string> ProcessJobAsync(long jobId, CancellationToken ct)
    {
        var job = await repo.GetExportJobByIdAsync(jobId) ?? throw new NotFoundException("Tệp xuất", jobId);
        if (job.UserId != me.UserId || job.TenantId != me.TenantId) throw new InvalidOperationException("Export job must run as its own user.");
        if (job.Status != "RUNNING") return job.Status;
        var reportName = job.CurrentReportName;
        try
        {
            var user = await repo.GetRecipientAsync(job.TenantId, job.CompanyId, job.UserId);
            if (user is null || !user.CanReceive) return await DenyAsync(job, "Người nhận không còn là người dùng nội bộ đang hoạt động của công ty.");
            var perms = await authz.GetPermissionsAsync();
            if (!perms.Contains(Permissions.Report.View) && !perms.Contains(Permissions.Report.Manage))
                return await DenyAsync(job, "Người nhận không có quyền xem báo cáo.");
            var report = await reports.GetStudioReportAsync(job.TenantId, job.UserId, job.ReportId);
            if (report is null) return await DenyAsync(job, "Báo cáo không còn được chia sẻ với người nhận (hoặc đã bị xóa).");
            reportName = report.ReportName;
            var values = job.ParametersJson is null ? null : JsonSerializer.Deserialize<Dictionary<string, ParamValue>>(job.ParametersJson, Json);
            var run = await runner.RunAsync(job.ReportId, new StudioRunInput(values), ct, job.ScheduleId is null ? "EXPORT" : "SCHEDULE");
            var dataSections = run.Sections.Where(s => s.Type != "TEXT").ToList();
            var denied = dataSections.Count(s => s.Denied);
            if (dataSections.Count > 0 && denied == dataSections.Count)
                return await DenyAsync(job, "Người nhận không có quyền xem dữ liệu của bất kỳ phần nào trong báo cáo.", report.ReportName, denied);

            var doc = ReportExportModel.Build(run, report.ReportName, user.FullName);
            var notes = new List<string>();
            byte[] bytes;
            switch (job.Format)
            {
                case ExportFormats.Pdf: bytes = exporter.Pdf(doc); break;
                case ExportFormats.Csv: bytes = exporter.Csv(doc); break;
                case ExportFormats.XlsxTemplate:
                    var t = job.TemplateId is null ? null : await templates.GetTemplateByIdAsync(job.TenantId, job.TemplateId.Value);
                    if (t is null || t.SourceKind != "EXCEL" || t.Status != "ANALYZED") return await FailAsync(job, "Mẫu Excel không còn dùng được.", report.ReportName);
                    byte[] content;
                    await using (var s = await storage.OpenReadAsync(t.StorageKey, ct))
                    using (var ms = new MemoryStream())
                    {
                        await s.CopyToAsync(ms, ct);
                        content = ms.ToArray();
                    }
                    var mappings = JsonSerializer.Deserialize<List<TemplateMapping>>(t.MappingJson, Json) ?? [];
                    var fill = exporter.FillTemplate(doc, content, mappings);
                    bytes = fill.Content;
                    notes.AddRange(fill.Notes);
                    break;
                default: bytes = exporter.Xlsx(doc); break;
            }
            if (denied > 0) notes.Insert(0, $"{denied} phần không có quyền xem được để trống.");
            var ext = ExportFormats.Extension(job.Format);
            StoredFile stored;
            using (var ms = new MemoryStream(bytes)) stored = await storage.SaveAsync(job.TenantId, ms, ext, ct);
            var fileName = $"{ReportExportModel.SafeFileName(report.ReportName)}_{doc.RunAtLocal:yyyyMMdd_HHmm}{ext}";
            var expires = clock.UtcNow.AddDays(Math.Max(1, options.ExportRetentionDays));
            var message = notes.Count == 0 ? null : Trim(string.Join(" ", notes), 1000);
            await repo.CompleteExportJobAsync(job.Id, new ExportJobResult("DONE", message, report.ReportName, run.Version, fileName, ExportFormats.ContentType(job.Format),
                stored.StorageKey, stored.Size, stored.Sha256, denied, expires));
            await audit.WriteAsync("EXPORT", "rpt.ExportJob", job.Id, null,
                new { job.ReportId, run.Version, job.Format, fileName, stored.Sha256, DeniedSections = denied, job.ScheduleId });
            var title = $"Báo cáo “{report.ReportName}” đã sẵn sàng";
            await notify.NotifyAsync(job.TenantId, [job.UserId], "REPORT", title,
                $"Tệp {job.Format.Replace("_TEMPLATE", " theo mẫu")} lập lúc {doc.RunAtLocal:dd/MM/yyyy HH:mm}{(denied > 0 ? $" – {denied} phần để trống do quyền xem" : "")}.",
                "rpt.ExportJob", job.Id, ct);
            if (job.DeliverEmail && !string.IsNullOrWhiteSpace(user.Email))
            {
                var link = string.IsNullOrWhiteSpace(options.AppUrl) ? "Conbase → Báo cáo & Dashboard → Tệp xuất của tôi"
                    : $"{options.AppUrl!.TrimEnd('/')}/studio/exports?job={job.Id}";
                // the e-mail carries a link only: the data stays behind sign-in and the recipient's own rights
                await repo.EnqueueEmailAsync(job.TenantId, user.Email!, title,
                    $"Chào {user.FullName},\n\nBáo cáo “{report.ReportName}” lập lúc {doc.RunAtLocal:dd/MM/yyyy HH:mm} (giờ Việt Nam) đã sẵn sàng.\n" +
                    $"Đăng nhập Conbase để tải tệp: {link}\n\nTệp được lập theo quyền xem dữ liệu của chính bạn và chỉ bạn tải được. Liên kết hết hạn sau {options.ExportRetentionDays} ngày.");
            }
            return "DONE";
        }
        catch (ForbiddenException e) { return await DenyAsync(job, e.Message, reportName); }
        catch (NotFoundException e) { return await DenyAsync(job, e.Message, reportName); }
        catch (ValidationException e) { return await FailAsync(job, e.Message, reportName); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception e)
        {
            await FailAsync(job, "Lỗi khi lập tệp: " + Trim(e.Message, 400), reportName);
            throw;
        }
    }

    private async Task<string> DenyAsync(ExportJobRow job, string message, string? reportName = null, int deniedSections = 0)
    {
        await repo.CompleteExportJobAsync(job.Id, new ExportJobResult("DENIED", Trim(message, 1000), reportName ?? job.CurrentReportName, null, null, null, null, null,
            null, deniedSections, null));
        await audit.WriteAsync("EXPORT_DENIED", "rpt.ExportJob", job.Id, null, new { job.ReportId, job.ScheduleId, Reason = message });
        if (job.ScheduleId is null)
            await notify.NotifyAsync(job.TenantId, [job.UserId], "REPORT", "Không lập được tệp báo cáo", message, "rpt.ExportJob", job.Id);
        return "DENIED";
    }

    private async Task<string> FailAsync(ExportJobRow job, string message, string? reportName = null)
    {
        await repo.CompleteExportJobAsync(job.Id, new ExportJobResult("FAILED", Trim(message, 1000), reportName ?? job.CurrentReportName, null, null, null, null, null,
            null, 0, null));
        await audit.WriteAsync("EXPORT_FAILED", "rpt.ExportJob", job.Id, null, new { job.ReportId, job.ScheduleId, Reason = message });
        await notify.NotifyAsync(job.TenantId, [job.UserId], "REPORT", "Không lập được tệp báo cáo", message, "rpt.ExportJob", job.Id);
        return "FAILED";
    }

    /// <summary>Closes the runs whose files are all finished and tells the schedule owner who did not receive it (system scope).</summary>
    public async Task<int> FinalizeRunsAsync(CancellationToken ct)
    {
        var open = await repo.FinishedOpenRunsAsync(BatchSize);
        if (open.Count == 0) return 0;
        var jobs = (await repo.RunJobsAsync(open.Select(o => o.RunId).ToList())).ToLookup(j => j.RunId);
        foreach (var (runId, tenantId, scheduleId) in open)
        {
            ct.ThrowIfCancellationRequested();
            var js = jobs[runId].ToList();
            int delivered = js.Count(j => j.Status == "DONE"), denied = js.Count(j => j.Status == "DENIED"), failed = js.Count(j => j.Status == "FAILED");
            var status = js.Count == 0 || delivered == 0 ? "FAILED" : denied + failed == 0 ? "DONE" : "PARTIAL";
            await repo.FinalizeRunAsync(runId, scheduleId, status, delivered, denied, failed);
            if (denied + failed == 0) continue;
            var s = await repo.GetScheduleAsync(tenantId, scheduleId);
            if (s is null) continue;
            var missed = js.Where(j => j.Status != "DONE").Select(j => $"{j.FullName} ({(j.Status == "DENIED" ? "không đủ quyền" : "lỗi")})");
            await notify.NotifyAsync(tenantId, [s.OwnerUserId], "REPORT", $"Lịch gửi “{s.ScheduleName}”: {delivered}/{js.Count} người nhận được tệp",
                "Chưa gửi được cho: " + string.Join(", ", missed) + ". Kiểm tra quyền xem / chia sẻ báo cáo của họ.", "rpt.ReportSchedule", s.Id, ct);
        }
        return open.Count;
    }

    private static string Trim(string s, int max) => s.Length > max ? s[..max] : s;
}
