using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.Workflow;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Work;

// ---- values ------------------------------------------------------------------------------------------------------------------------------

public static class TimesheetValues
{
    public const string Draft = "DRAFT", Submitted = "SUBMITTED", Approved = "APPROVED", Rejected = "REJECTED";
    /// <summary>States in which the owner may still change hours.</summary>
    public static readonly string[] Editable = [Draft, Rejected];
    public const string EntityName = "prj.Timesheet";
    public const string EntryEntityName = "prj.TimeEntry";
    public const decimal MinHours = 0.25m, MaxHours = 24m;

    /// <summary>Hours of one entry: a quarter of an hour up to a full day.</summary>
    public static bool ValidHours(decimal h) => h >= MinHours && h <= MaxHours && h * 4 == Math.Floor(h * 4);
}

// ---- DTOs --------------------------------------------------------------------------------------------------------------------------------

public sealed record TimesheetHeader(long Id, long CompanyId, long UserId, string UserName, DateOnly WeekStart, string Status, decimal TotalHours,
    long? WorkflowInstanceId, DateTime? SubmittedAt, string? SubmitNote, DateTime? DecidedAt, string? DecidedByName, int ReopenCount, DateTime? ReopenedAt,
    string? ReopenedByName, string? ReopenReason, string RowVersion);
public sealed record TimeEntryDto(long Id, long TaskId, DateOnly WorkDate, decimal Hours, string? Note, string RowVersion);
public sealed record TimesheetRow(long TaskId, string? TaskNo, string Title, long ProjectId, string ProjectCode, string Category, bool TaskDeleted,
    IReadOnlyList<TimeEntryDto> Entries);
public sealed record TimesheetAbilities(bool Edit, bool Submit, bool Withdraw, bool Reopen);
public sealed record TimesheetView(TimesheetHeader? Sheet, long UserId, string UserName, DateOnly WeekStart, DateOnly WeekEnd, DateOnly Today,
    IReadOnlyList<DateOnly> Days, IReadOnlyList<TimesheetRow> Rows, IReadOnlyList<decimal> DayTotals, decimal Total, CapacitySettingsDto Capacity,
    decimal WeekCapacity, TimesheetAbilities Can, IReadOnlyList<decimal> DayCapacity, IReadOnlyList<WorkCalendarDayInfo> CalendarDays);

public sealed record TimeEntryInput(long TaskId, DateOnly WorkDate, decimal Hours, string? Note);
public sealed record TimeEntryUpdateInput(decimal Hours, string? Note, string? RowVersion);
public sealed record TimesheetSubmitInput(string? RowVersion, string? Note);
public sealed record TimesheetReopenInput(string? RowVersion, string? Reason);

public sealed record LoggableTask(long Id, string? TaskNo, string Title, long ProjectId, string ProjectCode, string Category, DateOnly? StartDate, DateOnly? DueDate);

public sealed record TimesheetListItem(long Id, long UserId, string UserName, DateOnly WeekStart, string Status, decimal TotalHours, DateTime? SubmittedAt,
    DateTime? DecidedAt, int ReopenCount);
public sealed class TimesheetQuery : ListQuery
{
    /// <summary>mine (default) | all (prj.time.manage: every sheet of the company)</summary>
    public string? Box { get; set; }
    public DateOnly? WeekFrom { get; set; }
    public DateOnly? WeekTo { get; set; }
}

public sealed record TimeEntryListItem(long Id, DateOnly WorkDate, long UserId, string PersonName, long TaskId, string? TaskNo, string TaskTitle, long ProjectId,
    string ProjectCode, decimal Hours, string? Note, string SheetStatus);
public sealed record TimeEntryList(PagedResult<TimeEntryListItem> Page, decimal TotalHours);
public sealed class TimeEntryQuery : ListQuery
{
    public long? ProjectId { get; set; }
    public long? UserId { get; set; }
    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }
}

public sealed record TimeEntryHead(long Id, long TimesheetId, long UserId, long TaskId, long ProjectId, DateOnly WorkDate, decimal Hours, string? Note, string RowVersion);
/// <summary>A task as seen by the person logging time: Involved = assignee, collaborator or approver (watchers only watch).</summary>
public sealed record TaskForLog(long Id, long ProjectId, string? TaskNo, string Category, bool Involved);

// ---- repository --------------------------------------------------------------------------------------------------------------------------

public interface ITimesheetRepository
{
    Task<TimesheetHeader?> SheetAsync(long tenantId, long companyId, long userId, DateOnly weekStart);
    Task<TimesheetHeader?> SheetByIdAsync(long tenantId, long id);
    /// <summary>Reads the sheet with an update lock (inside a transaction): entry changes, submit and decisions of one sheet are serialised.</summary>
    Task<TimesheetHeader?> LockSheetAsync(long tenantId, long id);
    /// <summary>The sheet of the person and week, created as DRAFT when missing (safe against two first entries at once).</summary>
    Task<long> EnsureSheetAsync(long tenantId, long companyId, long userId, DateOnly weekStart, long by);
    Task<IReadOnlyList<(TimesheetRow Row, TimeEntryDto Entry)>> EntriesAsync(long sheetId);
    Task<string?> UserNameAsync(long tenantId, long userId);

    Task<TimeEntryHead?> EntryAsync(long tenantId, long id);
    Task<bool> EntryExistsAsync(long sheetId, long taskId, DateOnly workDate);
    Task<long> InsertEntryAsync(long tenantId, long sheetId, long userId, long taskId, long projectId, DateOnly workDate, decimal hours, string? note);
    Task<bool> UpdateEntryAsync(long id, decimal hours, string? note, byte[] rowVersion, long userId);
    Task<bool> DeleteEntryAsync(long id, byte[] rowVersion);
    Task<decimal> DayTotalAsync(long tenantId, long userId, DateOnly workDate, long? exceptEntryId);
    /// <summary>Recomputes the sheet total; also moves its row version, so a submit based on an older view is refused.</summary>
    Task RecalcAsync(long sheetId, long userId);
    Task<int> EntryCountAsync(long sheetId);
    Task<IReadOnlyList<long>> ProjectIdsAsync(long sheetId);

    Task<bool> SubmitAsync(long id, long instanceId, string? note, byte[] rowVersion, DateTime at, long userId);
    Task<bool> DecideAsync(long id, long instanceId, string status, DateTime at, long userId);
    Task<bool> BackToDraftAsync(long id, long instanceId, long userId);
    Task<bool> ReopenAsync(long id, string reason, byte[] rowVersion, DateTime at, long userId);

    Task<TaskForLog?> TaskForLogAsync(long tenantId, long companyId, long taskId, long userId);
    Task<IReadOnlyList<LoggableTask>> LoggableTasksAsync(long tenantId, long companyId, long userId, string? search, int max);
    Task<bool> ParticipatesAsync(long tenantId, long sheetId, long userId);

    Task<PagedResult<TimesheetListItem>> ListSheetsAsync(long tenantId, long companyId, long? userId, TimesheetQuery q);
    Task<TimeEntryList> ListEntriesAsync(long tenantId, long companyId, TimeEntryQuery q, ProjectScope scope, long userId);
}

// ---- service -----------------------------------------------------------------------------------------------------------------------------

/// <summary>
/// Timesheet ("Bảng giờ công", V086): each person types their own hours per task and day (0,25 – 24 h, quarter hours; at most 24 h per day over all
/// sheets; never in the future; never tracked automatically) on tasks they take part in (assignee, collaborator, approver) or manage. One sheet per
/// person, company and Monday–Sunday week: DRAFT → SUBMITTED (existing workflow engine, document type TIMESHEET, multi-step chains as configured)
/// → APPROVED (locked) or REJECTED / returned / withdrawn (editable again). Nobody approves their own sheet (engine rule + handler check). An approved
/// week is reopened only by a holder of prj.time.manage who is not its owner, with a reason – back to DRAFT, then submitted and approved again.
/// Optimistic concurrency on entries and sheets, audit of every change. Hours are not posted to accounting or project cost.
/// </summary>
public sealed class TimesheetService(ITimesheetRepository repo, WorkPlanService plan, ICurrentUser me, IAuthorizationService authz, IDbSession db,
    IAuditService audit, INotificationService notifications, IClock clock, WorkflowService workflow, WorkCalendarService calendars)
{
    private const string Conflict = "Bảng giờ công vừa được cập nhật ở nơi khác. Tải lại rồi thử lại.";

    private static byte[] Rv(string? rowVersion, string field = "rowVersion") => string.IsNullOrWhiteSpace(rowVersion)
        ? throw ValidationException.For(field, "Thiếu phiên bản dữ liệu (rowVersion).")
        : Convert.FromBase64String(rowVersion);

    private static void EnsureEditable(TimesheetHeader s)
    {
        if (s.Status == TimesheetValues.Approved)
            throw new BusinessRuleException("TIMESHEET_LOCKED", "Tuần này đã được duyệt và khóa – cần người quản lý bảng giờ công mở lại trước khi sửa.");
        if (s.Status == TimesheetValues.Submitted)
            throw new BusinessRuleException("TIMESHEET_SUBMITTED", "Bảng giờ công đang chờ duyệt – rút lại yêu cầu trước khi sửa.");
    }

    // ---- reads -------------------------------------------------------------------------------------------------------------------------

    /// <summary>The caller's own sheet of the week containing <paramref name="anyDay"/> (an empty view when nothing was logged yet).</summary>
    public async Task<TimesheetView> MyWeekAsync(DateOnly? anyDay)
    {
        await authz.EnsurePermissionAsync(Permissions.WorkTime.Log);
        var week = WorkWeek.Monday(anyDay ?? clock.Today);
        if (week.Year < 2000 || week.Year > 2100) throw ValidationException.For("week", "Tuần không hợp lệ.");
        var sheet = await repo.SheetAsync(me.TenantId, me.CompanyId, me.UserId, week);
        return await ViewAsync(sheet, me.UserId, week);
    }

    /// <summary>Any sheet the caller may see: their own, one they take part in approving, or – with prj.time.manage – any sheet of the company.</summary>
    public async Task<TimesheetView> GetAsync(long id)
    {
        var s = await VisibleAsync(id);
        return await ViewAsync(s, s.UserId, s.WeekStart);
    }

    private async Task<TimesheetHeader> VisibleAsync(long id)
    {
        var s = await repo.SheetByIdAsync(me.TenantId, id) ?? throw new NotFoundException("Bảng giờ công", id);
        if (s.UserId == me.UserId && s.CompanyId == me.CompanyId) return s;
        if (s.CompanyId == me.CompanyId && await authz.HasPermissionAsync(Permissions.WorkTime.Manage)) return s;
        if (await repo.ParticipatesAsync(me.TenantId, id, me.UserId)) return s;
        throw new NotFoundException("Bảng giờ công", id);
    }

    private async Task<TimesheetView> ViewAsync(TimesheetHeader? sheet, long userId, DateOnly week)
    {
        var capacity = await plan.CurrentCapacityAsync();
        // the working calendar of the sheet's company (holidays, half days, extra working days – V092)
        var calendar = await calendars.LoadAsync(me.TenantId, sheet?.CompanyId ?? me.CompanyId, week, week.AddDays(6));
        var days = Enumerable.Range(0, 7).Select(i => week.AddDays(i)).ToList();
        var dayCapacity = days.Select(calendar.Hours).ToList();
        var pairs = sheet is null ? [] : await repo.EntriesAsync(sheet.Id);
        var rows = pairs.GroupBy(p => p.Row.TaskId)
            .Select(g => g.First().Row with { Entries = g.Select(x => x.Entry).OrderBy(e => e.WorkDate).ToList() })
            .OrderBy(r => r.ProjectCode).ThenBy(r => r.TaskNo).ToList();
        var dayTotals = days.Select(d => pairs.Where(p => p.Entry.WorkDate == d).Sum(p => p.Entry.Hours)).ToList();
        var own = userId == me.UserId;
        var editable = sheet is null || TimesheetValues.Editable.Contains(sheet.Status);
        var canLog = own && await authz.HasPermissionAsync(Permissions.WorkTime.Log);
        var can = new TimesheetAbilities(
            Edit: canLog && editable,
            Submit: canLog && sheet is not null && editable && pairs.Count > 0,
            Withdraw: own && sheet is { Status: TimesheetValues.Submitted },
            Reopen: !own && sheet is { Status: TimesheetValues.Approved } && sheet.CompanyId == me.CompanyId
                    && await authz.HasPermissionAsync(Permissions.WorkTime.Manage));
        var name = sheet?.UserName ?? await repo.UserNameAsync(me.TenantId, userId) ?? "";
        return new TimesheetView(sheet, userId, name, week, week.AddDays(6), clock.Today, days, rows, dayTotals, dayTotals.Sum(), capacity,
            dayCapacity.Sum(), can, dayCapacity, calendar.Between(week, week.AddDays(6)));
    }

    public async Task<IReadOnlyList<LoggableTask>> LoggableTasksAsync(string? search)
    {
        await authz.EnsurePermissionAsync(Permissions.WorkTime.Log);
        var s = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
        if (s is { Length: > 100 }) throw ValidationException.For("search", "Tối đa 100 ký tự.");
        return await repo.LoggableTasksAsync(me.TenantId, me.CompanyId, me.UserId, s, 50);
    }

    public async Task<PagedResult<TimesheetListItem>> ListAsync(TimesheetQuery q)
    {
        var all = string.Equals(q.Box, "all", StringComparison.OrdinalIgnoreCase);
        await authz.EnsurePermissionAsync(all ? Permissions.WorkTime.Manage : Permissions.WorkTime.Log);
        if (q.Status is { } st && !new[] { TimesheetValues.Draft, TimesheetValues.Submitted, TimesheetValues.Approved, TimesheetValues.Rejected }.Contains(st))
            throw ValidationException.For("status", "Trạng thái không hợp lệ.");
        return await repo.ListSheetsAsync(me.TenantId, me.CompanyId, all ? null : me.UserId, q);
    }

    /// <summary>Hours on the projects in the caller's prj.time.view scope, plus the caller's own hours.</summary>
    public async Task<TimeEntryList> EntriesAsync(TimeEntryQuery q)
    {
        var canView = await authz.HasPermissionAsync(Permissions.WorkTime.View);
        if (!canView) await authz.EnsurePermissionAsync(Permissions.WorkTime.Log);
        if (q.From is { } f && q.To is { } t && t < f) throw ValidationException.For("to", "Ngày kết thúc phải sau ngày bắt đầu.");
        if (q.ProjectId is { } pid && canView) await authz.EnsureProjectAccessAsync(pid, Permissions.WorkTime.View);
        var scope = canView ? await authz.GetProjectScopeAsync(Permissions.WorkTime.View) : new ProjectScope(false, [], [], [], false, false);
        return await repo.ListEntriesAsync(me.TenantId, me.CompanyId, q, scope, me.UserId);
    }

    // ---- entries -----------------------------------------------------------------------------------------------------------------------

    private async Task<TaskForLog> LoggableAsync(long taskId)
    {
        var t = await repo.TaskForLogAsync(me.TenantId, me.CompanyId, taskId, me.UserId) ?? throw new NotFoundException("Công việc", taskId);
        if (!t.Involved && !(await authz.HasPermissionAsync(Permissions.WorkTask.Manage) && await InScopeAsync(t.ProjectId, Permissions.WorkTask.Manage)))
        {
            // a task the caller cannot even see stays hidden (404); one they can see but do not work on is refused (403)
            if (!await InScopeAsync(t.ProjectId, Permissions.WorkTask.View)) throw new NotFoundException("Công việc", taskId);
            throw new ForbiddenException("Chỉ ghi giờ cho công việc bạn thực hiện, phối hợp, duyệt hoặc quản lý.");
        }
        if (t.Category == TaskValues.Cancelled) throw new BusinessRuleException("TASK_CANCELLED", $"Công việc {t.TaskNo} đã hủy – không ghi giờ.");
        return t;
    }

    private async Task<bool> InScopeAsync(long projectId, string permission)
    {
        try { await authz.EnsureProjectAccessAsync(projectId, permission); return true; }
        catch (NotFoundException) { return false; }
        catch (ForbiddenException) { return false; }
    }

    private (decimal Hours, string? Note) Clean(decimal hours, string? note)
    {
        if (!TimesheetValues.ValidHours(hours)) throw ValidationException.For("hours", "Số giờ từ 0,25 đến 24, bước 0,25 giờ (15 phút).");
        return (hours, AdminService.Optional(note, "note", 500));
    }

    private async Task EnsureDayAsync(DateOnly day, decimal hours, long? exceptEntryId)
    {
        var other = await repo.DayTotalAsync(me.TenantId, me.UserId, day, exceptEntryId);
        if (other + hours > 24m)
            throw new BusinessRuleException("DAY_OVER_24", $"Tổng giờ ngày {day:dd/MM/yyyy} sẽ là {other + hours:0.##} giờ – một ngày tối đa 24 giờ.");
    }

    public async Task<TimesheetView> AddEntryAsync(TimeEntryInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.WorkTime.Log);
        var (hours, note) = Clean(input.Hours, input.Note);
        if (input.WorkDate == default || input.WorkDate.Year < 2000) throw ValidationException.For("workDate", "Ngày làm không hợp lệ.");
        if (input.WorkDate > clock.Today) throw ValidationException.For("workDate", "Không ghi giờ cho ngày trong tương lai.");
        var task = await LoggableAsync(input.TaskId);
        var week = WorkWeek.Monday(input.WorkDate);
        long sheetId = 0;
        await db.InTransactionAsync(async () =>
        {
            sheetId = await repo.EnsureSheetAsync(me.TenantId, me.CompanyId, me.UserId, week, me.UserId);
            var sheet = (await repo.LockSheetAsync(me.TenantId, sheetId))!;
            EnsureEditable(sheet);
            if (await repo.EntryExistsAsync(sheetId, task.Id, input.WorkDate))
                throw new ConflictException("Ngày này đã có giờ cho công việc này – tải lại để sửa dòng đã có.", "ENTRY_EXISTS");
            await EnsureDayAsync(input.WorkDate, hours, null);
            var id = await repo.InsertEntryAsync(me.TenantId, sheetId, me.UserId, task.Id, task.ProjectId, input.WorkDate, hours, note);
            await repo.RecalcAsync(sheetId, me.UserId);
            await audit.WriteAsync("CREATE", TimesheetValues.EntryEntityName, id, null, new { sheetId, task.Id, input.WorkDate, hours, note });
        });
        return await ViewAsync(await repo.SheetByIdAsync(me.TenantId, sheetId), me.UserId, week);
    }

    private async Task<(TimeEntryHead Entry, TimesheetHeader Sheet)> OwnEntryAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.WorkTime.Log);
        var e = await repo.EntryAsync(me.TenantId, id);
        if (e is null || e.UserId != me.UserId) throw new NotFoundException("Dòng giờ công", id);
        var s = (await repo.LockSheetAsync(me.TenantId, e.TimesheetId))!;
        if (s.CompanyId != me.CompanyId) throw new NotFoundException("Dòng giờ công", id);
        EnsureEditable(s);
        return (e, s);
    }

    public async Task<TimesheetView> UpdateEntryAsync(long id, TimeEntryUpdateInput input)
    {
        var (hours, note) = Clean(input.Hours, input.Note);
        var rv = Rv(input.RowVersion);
        TimesheetHeader? sheet = null;
        await db.InTransactionAsync(async () =>
        {
            var (e, s) = await OwnEntryAsync(id);
            sheet = s;
            await EnsureDayAsync(e.WorkDate, hours, e.Id);
            if (!await repo.UpdateEntryAsync(id, hours, note, rv, me.UserId)) throw new ConflictException(Conflict, "CONCURRENCY_CONFLICT");
            await repo.RecalcAsync(s.Id, me.UserId);
            await audit.WriteAsync("UPDATE", TimesheetValues.EntryEntityName, id, new { e.Hours, e.Note }, new { hours, note });
        });
        return await ViewAsync(await repo.SheetByIdAsync(me.TenantId, sheet!.Id), me.UserId, sheet.WeekStart);
    }

    public async Task<TimesheetView> DeleteEntryAsync(long id, string? rowVersion)
    {
        var rv = Rv(rowVersion);
        TimesheetHeader? sheet = null;
        await db.InTransactionAsync(async () =>
        {
            var (e, s) = await OwnEntryAsync(id);
            sheet = s;
            if (!await repo.DeleteEntryAsync(id, rv)) throw new ConflictException(Conflict, "CONCURRENCY_CONFLICT");
            await repo.RecalcAsync(s.Id, me.UserId);
            await audit.WriteAsync("DELETE", TimesheetValues.EntryEntityName, id, e, null);
        });
        return await ViewAsync(await repo.SheetByIdAsync(me.TenantId, sheet!.Id), me.UserId, sheet.WeekStart);
    }

    // ---- submit / reopen ---------------------------------------------------------------------------------------------------------------

    public async Task<TimesheetView> SubmitAsync(long id, TimesheetSubmitInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.WorkTime.Log);
        var rv = Rv(input.RowVersion);
        var note = AdminService.Optional(input.Note, "note", 1000);
        TimesheetHeader? sheet = null;
        await db.InTransactionAsync(async () =>
        {
            var s = await repo.LockSheetAsync(me.TenantId, id);
            if (s is null || s.UserId != me.UserId || s.CompanyId != me.CompanyId) throw new NotFoundException("Bảng giờ công", id);
            sheet = s;
            EnsureEditable(s);
            if (!Convert.ToBase64String(rv).Equals(s.RowVersion, StringComparison.Ordinal)) throw new ConflictException(Conflict, "CONCURRENCY_CONFLICT");
            if (await repo.EntryCountAsync(id) == 0) throw new BusinessRuleException("TIMESHEET_EMPTY", "Bảng giờ công chưa có giờ nào.");
            var projectIds = await repo.ProjectIdsAsync(id);
            var title = $"Bảng giờ công tuần {s.WeekStart:dd/MM} – {s.WeekStart.AddDays(6):dd/MM/yyyy} của {s.UserName} ({s.TotalHours:0.##} giờ)";
            if (title.Length > 255) title = title[..255];
            // a sheet of one project carries it, so a chain may use that project's manager; a sheet over several projects has none
            var instanceId = await workflow.SubmitAsync(new SubmitRequest(DocumentTypes.Timesheet, id, $"BGC-{s.WeekStart:yyyyMMdd}", title, null,
                projectIds.Count == 1 ? projectIds[0] : null, null));
            if (!await repo.SubmitAsync(id, instanceId, note, rv, clock.UtcNow, me.UserId)) throw new ConflictException(Conflict, "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("SUBMIT", TimesheetValues.EntityName, id, new { s.Status }, new { Status = TimesheetValues.Submitted, instanceId, s.TotalHours, note });
        });
        return await ViewAsync(await repo.SheetByIdAsync(me.TenantId, id), me.UserId, sheet!.WeekStart);
    }

    public async Task<TimesheetView> ReopenAsync(long id, TimesheetReopenInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.WorkTime.Manage);
        var rv = Rv(input.RowVersion);
        var reason = AdminService.Required(input.Reason, "reason", 1000);
        if (reason.Length < 5) throw ValidationException.For("reason", "Nêu rõ lý do mở lại (ít nhất 5 ký tự).");
        TimesheetHeader? sheet = null;
        await db.InTransactionAsync(async () =>
        {
            var s = await repo.LockSheetAsync(me.TenantId, id);
            if (s is null || s.CompanyId != me.CompanyId) throw new NotFoundException("Bảng giờ công", id);
            sheet = s;
            if (s.UserId == me.UserId) throw new ForbiddenException("Không tự mở lại bảng giờ công của chính mình.");
            if (s.Status != TimesheetValues.Approved) throw new BusinessRuleException("TIMESHEET_NOT_APPROVED", "Chỉ mở lại tuần đã được duyệt.");
            if (!await repo.ReopenAsync(id, reason, rv, clock.UtcNow, me.UserId)) throw new ConflictException(Conflict, "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("REOPEN", TimesheetValues.EntityName, id, new { s.Status, s.TotalHours }, new { Status = TimesheetValues.Draft, reason });
            await notifications.NotifyOnceAsync(me.TenantId, [s.UserId], $"timesheet:{id}:reopened:{s.ReopenCount + 1}", "TIMESHEET",
                $"Bảng giờ công tuần {s.WeekStart:dd/MM/yyyy} được mở lại", reason, TimesheetValues.EntityName, id);
        });
        return await ViewAsync(await repo.SheetByIdAsync(me.TenantId, id), sheet!.UserId, sheet.WeekStart);
    }
}

/// <summary>
/// Workflow callbacks of TIMESHEET: approved → APPROVED and locked (never by the sheet's owner); rejected → REJECTED; returned / withdrawn → DRAFT.
/// Both rejected and draft sheets can be corrected and submitted again. The engine notifies approvers and the submitter; nothing is notified here.
/// </summary>
public sealed class TimesheetHandler(ITimesheetRepository repo, IAuditService audit, ICurrentUser me, IAuthorizationService authz, IClock clock, SelfApprovalPolicy selfApproval)
    : IWorkflowDocumentHandler
{
    public string DocumentType => DocumentTypes.Timesheet;

    public async Task<bool> CanViewDocumentAsync(long documentId)
    {
        var s = await repo.SheetByIdAsync(me.TenantId, documentId);
        if (s is null) return false;
        return s.UserId == me.UserId || (s.CompanyId == me.CompanyId && await authz.HasPermissionAsync(Permissions.WorkTime.Manage));
    }

    private async Task<TimesheetHeader> PendingAsync(InstanceRow instance)
    {
        var s = await repo.LockSheetAsync(me.TenantId, instance.DocumentId) ?? throw new NotFoundException("Bảng giờ công", instance.DocumentId);
        if (s.Status != TimesheetValues.Submitted || s.WorkflowInstanceId != instance.Id)
            throw new BusinessRuleException("INVALID_STATUS", "Bảng giờ công không ở trạng thái chờ duyệt của quy trình này.");
        return s;
    }

    public async Task OnApprovedAsync(InstanceRow instance)
    {
        var s = await PendingAsync(instance);
        if (s.UserId == me.UserId && !await selfApproval.AllowedAsync(instance)) throw new ForbiddenException("Không tự duyệt bảng giờ công của chính mình (cần quyền wf.approval.self).");
        await DecideAsync(s, instance, TimesheetValues.Approved, "APPROVE");
    }

    public async Task OnRejectedAsync(InstanceRow instance) => await DecideAsync(await PendingAsync(instance), instance, TimesheetValues.Rejected, "REJECT");

    public Task OnReturnedAsync(InstanceRow instance) => BackAsync(instance, "WORKFLOW_RETURNED");
    public Task OnCancelledAsync(InstanceRow instance) => BackAsync(instance, "WORKFLOW_CANCELLED");

    private async Task DecideAsync(TimesheetHeader s, InstanceRow instance, string status, string action)
    {
        if (!await repo.DecideAsync(s.Id, instance.Id, status, clock.UtcNow, me.UserId))
            throw new ConflictException("Bảng giờ công vừa được cập nhật ở nơi khác. Tải lại rồi thử lại.", "CONCURRENCY_CONFLICT");
        await audit.WriteAsync(action, TimesheetValues.EntityName, s.Id, new { s.Status }, new { Status = status, WorkflowInstanceId = instance.Id, s.TotalHours });
    }

    private async Task BackAsync(InstanceRow instance, string action)
    {
        var s = await PendingAsync(instance);
        if (!await repo.BackToDraftAsync(s.Id, instance.Id, me.UserId))
            throw new ConflictException("Bảng giờ công vừa được cập nhật ở nơi khác. Tải lại rồi thử lại.", "CONCURRENCY_CONFLICT");
        await audit.WriteAsync(action, TimesheetValues.EntityName, s.Id, new { s.Status }, new { Status = TimesheetValues.Draft, WorkflowInstanceId = instance.Id });
    }
}
