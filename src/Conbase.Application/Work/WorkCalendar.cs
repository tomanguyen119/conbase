using System.Globalization;
using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.Documents;
using Conbase.Application.Finance;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Work;

// Work Management – tenant working calendar (V092): public holidays / company days off (whole or half days) and compensatory working days, on top
// of the standard working time (core.Setting work.capacity). Used by workload capacity, timesheet week capacity, the calendar view and recurring
// tasks. No holiday is seeded or hard-coded: administrators enter them (lunar holidays move every year).

// ---- values ------------------------------------------------------------------------------------------------------------------------------

public static class WorkCalendarValues
{
    public const string Holiday = "HOLIDAY", Workday = "WORKDAY";
    public static readonly string[] Types = [Holiday, Workday];
    public const string EntityName = "prj.WorkCalendarDay";
    public const int MaxImportRows = 500, MaxCopy = 200;

    /// <summary>Recurring rules: what an occurrence on a day off does.</summary>
    public const string Keep = "KEEP", Shift = "SHIFT", Skip = "SKIP";
    public static readonly string[] Policies = [Keep, Shift, Skip];

    /// <summary>Column names of the import file (and of the empty template the screen offers).</summary>
    public const string ColDate = "Ngày", ColName = "Tên ngày", ColType = "Loại", ColHours = "Số giờ làm", ColCompany = "Chỉ công ty hiện tại", ColNote = "Ghi chú";
}

// ---- pure model (unit tested) ------------------------------------------------------------------------------------------------------------

/// <summary>One calendar day entered by the tenant. <see cref="CompanyOnly"/> rows override the tenant-wide row of the same date.</summary>
public sealed record WorkCalendarEntry(DateOnly Date, string DayType, string DayName, decimal? WorkingHours, bool CompanyOnly);

/// <summary>
/// The working calendar of one company: the standard working time (hours per day on the working week days) adjusted by the tenant's calendar days.
/// HOLIDAY on a working week day → its half-day hours (at most the standard hours) or 0; HOLIDAY on a non-working week day → 0 (it never adds time).
/// WORKDAY → its hours, or the standard hours per day. A company's own row replaces the tenant-wide row of the same date.
/// </summary>
public sealed class WorkCalendar
{
    private readonly Dictionary<DateOnly, WorkCalendarEntry> days = new();

    public WorkCalendar(CapacityRule rule, IEnumerable<WorkCalendarEntry> entries)
    {
        Rule = rule;
        foreach (var e in entries.OrderBy(e => e.CompanyOnly)) days[e.Date] = e; // company rows last: they win
    }

    public CapacityRule Rule { get; }
    public static WorkCalendar Standard(CapacityRule rule) => new(rule, []);
    public IReadOnlyCollection<WorkCalendarEntry> Entries => days.Values;

    public WorkCalendarEntry? Entry(DateOnly d) => days.GetValueOrDefault(d);

    /// <summary>Standard capacity hours of the day for one person (before any personal data such as the HR termination date).</summary>
    public decimal Hours(DateOnly d)
    {
        var standard = Rule.IsWorkingDay(d) ? Rule.HoursPerDay : 0m;
        if (!days.TryGetValue(d, out var e)) return standard;
        return e.DayType == WorkCalendarValues.Workday ? e.WorkingHours ?? Rule.HoursPerDay : Math.Min(standard, e.WorkingHours ?? 0m);
    }

    public bool IsWorkingDay(DateOnly d) => Hours(d) > 0;

    /// <summary>The first working day after <paramref name="d"/> (at most a year ahead; null when there is none).</summary>
    public DateOnly? NextWorkingDay(DateOnly d)
    {
        for (var x = d.AddDays(1); x <= d.AddDays(366); x = x.AddDays(1)) if (IsWorkingDay(x)) return x;
        return null;
    }

    /// <summary>Why a date is not worked: the calendar day's name, or "Ngày nghỉ hằng tuần".</summary>
    public string? DayOffReason(DateOnly d) =>
        IsWorkingDay(d) ? null : days.TryGetValue(d, out var e) && e.DayType == WorkCalendarValues.Holiday ? e.DayName : "Ngày nghỉ hằng tuần";

    /// <summary>The calendar days in [from, to] with their capacity hours (for the screens).</summary>
    public IReadOnlyList<WorkCalendarDayInfo> Between(DateOnly from, DateOnly to) => days.Values
        .Where(e => e.Date >= from && e.Date <= to).OrderBy(e => e.Date)
        .Select(e => new WorkCalendarDayInfo(e.Date, e.DayType, e.DayName, Hours(e.Date), e.CompanyOnly)).ToList();
}

/// <summary>A recurrence date resolved against the calendar: the date its tasks are created for, or skipped.</summary>
public sealed record RecurrencePlanDay(DateOnly Scheduled, DateOnly? TaskDate, bool Skipped, string? Reason);

public static class HolidayPolicy
{
    /// <summary>
    /// KEEP: the scheduled date (even on a day off – the behaviour before V092). SHIFT: a day off moves to the next working day (kept when there is none
    /// within a year). SKIP: a day off creates nothing. A half-day holiday is a working day here.
    /// </summary>
    public static RecurrencePlanDay Resolve(DateOnly scheduled, string? policy, WorkCalendar? calendar)
    {
        if (calendar is null || policy is null or WorkCalendarValues.Keep || calendar.IsWorkingDay(scheduled))
            return new(scheduled, scheduled, false, null);
        var reason = calendar.DayOffReason(scheduled);
        if (policy == WorkCalendarValues.Skip) return new(scheduled, null, true, reason);
        return calendar.NextWorkingDay(scheduled) is { } next ? new(scheduled, next, false, reason) : new(scheduled, scheduled, false, reason);
    }
}

// ---- DTOs --------------------------------------------------------------------------------------------------------------------------------

/// <summary>A calendar day as the planning screens show it: <see cref="Hours"/> = standard capacity of that day after the calendar.</summary>
public sealed record WorkCalendarDayInfo(DateOnly Date, string DayType, string DayName, decimal Hours, bool CompanyOnly);

public sealed record WorkCalendarDayDto(long Id, DateOnly CalendarDate, string DayType, string DayName, decimal? WorkingHours, bool CompanyOnly,
    string? CompanyName, string? Note, string? UpdatedByName, DateTime? UpdatedAt, string RowVersion);

public sealed record WorkCalendarDayInput(DateOnly CalendarDate, string DayType, string DayName, decimal? WorkingHours, bool CompanyOnly, string? Note,
    string? RowVersion = null);

public sealed record WorkCalendarYear(int Year, CapacitySettingsDto Capacity, IReadOnlyList<WorkCalendarDayDto> Days, bool CanManage);

public sealed record WorkCalendarCopyInput(int FromYear, int ToYear, IReadOnlyList<long>? Ids);
public sealed record WorkCalendarCopyResult(int Created, IReadOnlyList<string> Skipped, WorkCalendarYear Target);

public sealed record WorkCalendarImportRow(int RowNo, DateOnly CalendarDate, string DayType, string DayName, decimal? WorkingHours, bool CompanyOnly,
    string? Note, bool Exists);
public sealed record WorkCalendarImportError(int RowNo, string Message);
public sealed record WorkCalendarImportResult(bool Applied, int Created, int Skipped, IReadOnlyList<WorkCalendarImportRow> Rows,
    IReadOnlyList<WorkCalendarImportError> Errors);

/// <summary>Row of prj.WorkCalendarDay (column order = constructor).</summary>
public sealed record WorkCalendarDayRow(long Id, long TenantId, long? CompanyId, DateOnly CalendarDate, string DayType, string DayName, decimal? WorkingHours,
    string? Note, string RowVersion);

public interface IWorkCalendarRepository
{
    /// <summary>Calendar days of the tenant (CompanyId NULL) and of <paramref name="companyId"/> in [from, to].</summary>
    Task<IReadOnlyList<WorkCalendarEntry>> EntriesAsync(long tenantId, long companyId, DateOnly from, DateOnly to);
    Task<IReadOnlyList<WorkCalendarDayDto>> ListAsync(long tenantId, long companyId, DateOnly from, DateOnly to);
    Task<WorkCalendarDayRow?> GetAsync(long tenantId, long companyId, long id);
    Task<bool> ExistsAsync(long tenantId, long? companyId, DateOnly date, long? exceptId);
    Task<long> InsertAsync(long tenantId, long? companyId, WorkCalendarDayInput i, long userId);
    Task<bool> UpdateAsync(long id, long? companyId, WorkCalendarDayInput i, byte[]? rowVersion, long userId);
    Task<bool> DeleteAsync(long id, byte[]? rowVersion);
}

// ---- service -----------------------------------------------------------------------------------------------------------------------------

/// <summary>
/// The tenant working calendar: read with prj.task.view, maintained with prj.task.config (the permission of the standard working time). Tenant and
/// company always come from the signed-in identity; a "company only" row belongs to the caller's current company. Every change is audited and
/// checked with its rowVersion (409). <see cref="LoadAsync"/> is the one way other services read the calendar.
/// </summary>
public sealed class WorkCalendarService(IWorkCalendarRepository repo, IWorkPlanRepository plan, ICurrentUser me, IAuthorizationService authz, IDbSession db,
    IAuditService audit, ISpreadsheetReader sheets)
{
    private const string Conflict = "Ngày trong lịch làm việc vừa được người khác cập nhật. Tải lại rồi thử lại.";

    /// <summary>The working calendar of a company in [from, to] (no permission check – callers already checked theirs).</summary>
    public async Task<WorkCalendar> LoadAsync(long tenantId, long companyId, DateOnly from, DateOnly to)
    {
        var rule = WorkPlanService.Parse((await plan.CapacityAsync(tenantId))?.SettingValue);
        return new WorkCalendar(rule, await repo.EntriesAsync(tenantId, companyId, from, to));
    }

    /// <summary>The caller's calendar days in [from, to] (for the Gantt and other read-only screens).</summary>
    public async Task<IReadOnlyList<WorkCalendarDayInfo>> RangeAsync(DateOnly from, DateOnly to)
    {
        await authz.EnsurePermissionAsync(Permissions.WorkTask.View);
        if (from == default || to == default || to < from || from.Year < 2000 || to.Year > 2100 || to.DayNumber - from.DayNumber > 1100)
            throw ValidationException.For("to", "Khoảng ngày không hợp lệ (tối đa 3 năm).");
        return (await LoadAsync(me.TenantId, me.CompanyId, from, to)).Between(from, to);
    }

    public async Task<WorkCalendarYear> YearAsync(int year)
    {
        await authz.EnsurePermissionAsync(Permissions.WorkTask.View);
        return await YearDtoAsync(year);
    }

    private async Task<WorkCalendarYear> YearDtoAsync(int year)
    {
        if (year is < 2000 or > 2100) throw ValidationException.For("year", "Năm không hợp lệ.");
        var row = await plan.CapacityAsync(me.TenantId);
        var rule = WorkPlanService.Parse(row?.SettingValue);
        var capacity = new CapacitySettingsDto(rule.HoursPerDay, rule.WorkingDays, row is not null, row?.RowVersion);
        var days = await repo.ListAsync(me.TenantId, me.CompanyId, new DateOnly(year, 1, 1), new DateOnly(year, 12, 31));
        return new WorkCalendarYear(year, capacity, days, await authz.HasPermissionAsync(Permissions.WorkTask.Config));
    }

    public static WorkCalendarDayInput Clean(WorkCalendarDayInput i)
    {
        if (i.CalendarDate == default || i.CalendarDate.Year is < 2000 or > 2100) throw ValidationException.For("calendarDate", "Ngày không hợp lệ.");
        var type = (i.DayType ?? "").Trim().ToUpperInvariant();
        if (!WorkCalendarValues.Types.Contains(type)) throw ValidationException.For("dayType", "Loại ngày phải là ngày nghỉ hoặc ngày làm bù.");
        var name = AdminService.Required(i.DayName, "dayName", 200);
        if (i.WorkingHours is { } h)
        {
            var max = type == WorkCalendarValues.Holiday ? 23.75m : 24m;
            if (h < 0.25m || h > max || h * 4 != Math.Floor(h * 4))
                throw ValidationException.For("workingHours", type == WorkCalendarValues.Holiday
                    ? "Số giờ làm của ngày nghỉ nửa ngày từ 0,25 đến 23,75, bước 0,25 giờ (để trống = nghỉ cả ngày)."
                    : "Số giờ làm của ngày làm bù từ 0,25 đến 24, bước 0,25 giờ (để trống = giờ chuẩn).");
        }
        var note = string.IsNullOrWhiteSpace(i.Note) ? null : i.Note.Trim();
        if (note is { Length: > 500 }) throw ValidationException.For("note", "Ghi chú tối đa 500 ký tự.");
        return i with { DayType = type, DayName = name, Note = note };
    }

    private long? Scope(bool companyOnly) => companyOnly ? me.CompanyId : null;

    private static string Fmt(DateOnly d) => d.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    public async Task<WorkCalendarDayDto> CreateAsync(WorkCalendarDayInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.WorkTask.Config);
        var i = Clean(input);
        var id = await db.InTransactionAsync(async () =>
        {
            if (await repo.ExistsAsync(me.TenantId, Scope(i.CompanyOnly), i.CalendarDate, null))
                throw new ConflictException($"Ngày {Fmt(i.CalendarDate)} đã có trong lịch làm việc.", "DAY_EXISTS");
            var newId = await repo.InsertAsync(me.TenantId, Scope(i.CompanyOnly), i, me.UserId);
            await audit.WriteAsync("CREATE", WorkCalendarValues.EntityName, newId, null, i with { RowVersion = null });
            return newId;
        });
        return await DtoAsync(id, i.CalendarDate);
    }

    private async Task<WorkCalendarDayDto> DtoAsync(long id, DateOnly date) =>
        (await repo.ListAsync(me.TenantId, me.CompanyId, date, date)).Single(x => x.Id == id);

    private async Task<WorkCalendarDayRow> RowAsync(long id) =>
        await repo.GetAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Ngày trong lịch làm việc", id);

    public async Task<WorkCalendarDayDto> UpdateAsync(long id, WorkCalendarDayInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.WorkTask.Config);
        var before = await RowAsync(id);
        var i = Clean(input);
        await db.InTransactionAsync(async () =>
        {
            if (await repo.ExistsAsync(me.TenantId, Scope(i.CompanyOnly), i.CalendarDate, id))
                throw new ConflictException($"Ngày {Fmt(i.CalendarDate)} đã có trong lịch làm việc.", "DAY_EXISTS");
            if (!await repo.UpdateAsync(id, Scope(i.CompanyOnly), i, TaskTemplateService.Rv(input.RowVersion), me.UserId))
                throw new ConflictException(Conflict, "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("UPDATE", WorkCalendarValues.EntityName, id, before, i with { RowVersion = null });
        });
        return await DtoAsync(id, i.CalendarDate);
    }

    public async Task DeleteAsync(long id, string? rowVersion)
    {
        await authz.EnsurePermissionAsync(Permissions.WorkTask.Config);
        var before = await RowAsync(id);
        if (string.IsNullOrWhiteSpace(rowVersion)) throw ValidationException.For("rowVersion", "Thiếu phiên bản dữ liệu – tải lại rồi thử lại.");
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.DeleteAsync(id, TaskTemplateService.Rv(rowVersion))) throw new ConflictException(Conflict, "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("DELETE", WorkCalendarValues.EntityName, id, before, null);
        });
    }

    /// <summary>
    /// "Sao chép từ năm trước": copies the chosen days of <c>FromYear</c> (fixed-date holidays – the administrator picks them; lunar ones must be
    /// entered again) to the same day and month of <c>ToYear</c>, keeping their scope. Dates already present and 29/02 in a common year are skipped.
    /// </summary>
    public async Task<WorkCalendarCopyResult> CopyYearAsync(WorkCalendarCopyInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.WorkTask.Config);
        if (input.FromYear is < 2000 or > 2100) throw ValidationException.For("fromYear", "Năm nguồn không hợp lệ.");
        if (input.ToYear is < 2000 or > 2100 || input.ToYear == input.FromYear) throw ValidationException.For("toYear", "Năm đích phải khác năm nguồn.");
        var ids = (input.Ids ?? []).Distinct().ToList();
        if (ids.Count == 0) throw ValidationException.For("ids", "Chọn ít nhất một ngày để sao chép.");
        if (ids.Count > WorkCalendarValues.MaxCopy) throw ValidationException.For("ids", $"Tối đa {WorkCalendarValues.MaxCopy} ngày mỗi lần.");
        var source = await repo.ListAsync(me.TenantId, me.CompanyId, new DateOnly(input.FromYear, 1, 1), new DateOnly(input.FromYear, 12, 31));
        var chosen = source.Where(s => ids.Contains(s.Id)).ToList();
        if (chosen.Count != ids.Count) throw ValidationException.For("ids", "Có ngày không thuộc năm nguồn hoặc không còn tồn tại.");
        var skipped = new List<string>();
        var created = await db.InTransactionAsync(async () =>
        {
            var n = 0;
            foreach (var s in chosen.OrderBy(s => s.CalendarDate))
            {
                var d = s.CalendarDate;
                if (d.Month == 2 && d.Day == 29 && !DateTime.IsLeapYear(input.ToYear))
                {
                    skipped.Add($"{s.DayName} ({Fmt(d)}): năm {input.ToYear} không có ngày 29/02.");
                    continue;
                }
                var target = new DateOnly(input.ToYear, d.Month, d.Day);
                if (await repo.ExistsAsync(me.TenantId, Scope(s.CompanyOnly), target, null))
                {
                    skipped.Add($"{s.DayName} ({Fmt(target)}): đã có.");
                    continue;
                }
                var i = new WorkCalendarDayInput(target, s.DayType, s.DayName, s.WorkingHours, s.CompanyOnly, s.Note);
                var id = await repo.InsertAsync(me.TenantId, Scope(s.CompanyOnly), i, me.UserId);
                await audit.WriteAsync("COPY", WorkCalendarValues.EntityName, id, null, new { i.CalendarDate, i.DayType, i.DayName, i.WorkingHours, i.CompanyOnly, SourceId = s.Id });
                n++;
            }
            return n;
        });
        return new WorkCalendarCopyResult(created, skipped, await YearDtoAsync(input.ToYear));
    }

    private static decimal? ParseHours(string raw)
    {
        var s = raw.Trim().Replace(',', '.');
        return decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out var h) ? h : null;
    }

    private static string? ParseType(string raw) => raw.Trim().ToLowerInvariant() switch
    {
        "" or "nghỉ" or "ngày nghỉ" or "nghi" or "holiday" or "nghỉ lễ" => WorkCalendarValues.Holiday,
        "làm bù" or "ngày làm bù" or "lam bu" or "làm việc" or "workday" => WorkCalendarValues.Workday,
        _ => null,
    };

    private static bool? ParseYesNo(string raw) => raw.Trim().ToLowerInvariant() switch
    {
        "" or "không" or "khong" or "no" or "0" or "false" => false,
        "có" or "co" or "yes" or "1" or "x" or "true" => true,
        _ => null,
    };

    /// <summary>
    /// Imports an Excel / CSV file with the columns Ngày, Tên ngày, Loại (Nghỉ / Làm bù), Số giờ làm, Chỉ công ty hiện tại (Có / Không), Ghi chú.
    /// Every row is checked first; with <paramref name="apply"/> false, or any error, nothing is written. Dates already in the calendar are skipped.
    /// </summary>
    public async Task<WorkCalendarImportResult> ImportAsync(Stream content, string fileName, bool apply)
    {
        await authz.EnsurePermissionAsync(Permissions.WorkTask.Config);
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        if (ext is not (".xlsx" or ".csv")) throw ValidationException.For("file", "Chỉ nhận tệp .xlsx hoặc .csv.");
        IReadOnlyList<SheetTable> tables;
        try { tables = sheets.Read(content, fileName); }
        catch (Exception e) when (e is InvalidDataException or FormatException or IOException or System.Xml.XmlException or InvalidOperationException)
        { throw ValidationException.For("file", "Không đọc được tệp – kiểm tra định dạng."); }
        var table = tables.FirstOrDefault(t => t.Rows.Count > 0) ?? throw ValidationException.For("file", "Tệp không có dữ liệu.");
        var header = table.Rows[0].Select(h => h.Trim().TrimStart('\uFEFF')).ToList();
        int Col(string name) => header.FindIndex(h => string.Equals(h, name, StringComparison.OrdinalIgnoreCase));
        int cDate = Col(WorkCalendarValues.ColDate), cName = Col(WorkCalendarValues.ColName), cType = Col(WorkCalendarValues.ColType),
            cHours = Col(WorkCalendarValues.ColHours), cCompany = Col(WorkCalendarValues.ColCompany), cNote = Col(WorkCalendarValues.ColNote);
        if (cDate < 0 || cName < 0)
            throw ValidationException.For("file", $"Dòng đầu phải có cột \"{WorkCalendarValues.ColDate}\" và \"{WorkCalendarValues.ColName}\" (dùng tệp mẫu).");
        var body = table.Rows.Skip(1).Select((r, k) => (RowNo: k + 2, Cells: r)).Where(x => x.Cells.Any(c => !string.IsNullOrWhiteSpace(c))).ToList();
        if (body.Count == 0) throw ValidationException.For("file", "Tệp không có dòng dữ liệu.");
        if (body.Count > WorkCalendarValues.MaxImportRows) throw ValidationException.For("file", $"Tối đa {WorkCalendarValues.MaxImportRows} dòng mỗi lần.");

        string Cell(IReadOnlyList<string> r, int c) => c >= 0 && c < r.Count ? r[c] ?? "" : "";
        var errors = new List<WorkCalendarImportError>();
        var rows = new List<WorkCalendarImportRow>();
        var seen = new HashSet<(bool, DateOnly)>();
        foreach (var (rowNo, cells) in body)
        {
            var date = BankStatementParser.ParseDate(Cell(cells, cDate));
            if (date is null) { errors.Add(new(rowNo, "Ngày không hợp lệ (dd/MM/yyyy).")); continue; }
            var type = ParseType(Cell(cells, cType));
            if (type is null) { errors.Add(new(rowNo, "Loại phải là \"Nghỉ\" hoặc \"Làm bù\".")); continue; }
            decimal? hours = null;
            var rawHours = Cell(cells, cHours);
            if (!string.IsNullOrWhiteSpace(rawHours))
            {
                hours = ParseHours(rawHours);
                if (hours is null) { errors.Add(new(rowNo, "Số giờ làm không hợp lệ.")); continue; }
            }
            var company = ParseYesNo(Cell(cells, cCompany));
            if (company is null) { errors.Add(new(rowNo, "Cột \"Chỉ công ty hiện tại\" phải là Có hoặc Không.")); continue; }
            WorkCalendarDayInput clean;
            try { clean = Clean(new WorkCalendarDayInput(date.Value, type, Cell(cells, cName), hours, company.Value, Cell(cells, cNote))); }
            catch (ValidationException ex) { errors.Add(new(rowNo, ex.Message)); continue; }
            if (!seen.Add((clean.CompanyOnly, clean.CalendarDate))) { errors.Add(new(rowNo, $"Ngày {Fmt(clean.CalendarDate)} bị lặp trong tệp.")); continue; }
            var exists = await repo.ExistsAsync(me.TenantId, Scope(clean.CompanyOnly), clean.CalendarDate, null);
            rows.Add(new WorkCalendarImportRow(rowNo, clean.CalendarDate, clean.DayType, clean.DayName, clean.WorkingHours, clean.CompanyOnly, clean.Note, exists));
        }
        var skipped = rows.Count(r => r.Exists);
        if (!apply || errors.Count > 0) return new WorkCalendarImportResult(false, 0, skipped, rows, errors);
        var created = await db.InTransactionAsync(async () =>
        {
            var n = 0;
            foreach (var r in rows.Where(r => !r.Exists))
            {
                if (await repo.ExistsAsync(me.TenantId, Scope(r.CompanyOnly), r.CalendarDate, null)) continue; // added meanwhile
                var i = new WorkCalendarDayInput(r.CalendarDate, r.DayType, r.DayName, r.WorkingHours, r.CompanyOnly, r.Note);
                var id = await repo.InsertAsync(me.TenantId, Scope(r.CompanyOnly), i, me.UserId);
                await audit.WriteAsync("IMPORT", WorkCalendarValues.EntityName, id, null, i);
                n++;
            }
            return n;
        });
        return new WorkCalendarImportResult(true, created, rows.Count - created, rows, errors);
    }
}
