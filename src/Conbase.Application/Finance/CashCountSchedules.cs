using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.Workflow;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Finance;

public static class CashCountFrequency
{
    public const string Monthly = "MONTHLY";
    public const string Quarterly = "QUARTERLY";
    public const string Yearly = "YEARLY";
    public static readonly string[] All = [Monthly, Quarterly, Yearly];
}

public static class CashCountDueStatus
{
    /// <summary>No schedule, or the schedule is switched off.</summary>
    public const string None = "NONE";
    /// <summary>The first period end of the schedule is still ahead.</summary>
    public const string Upcoming = "UPCOMING";
    public const string Due = "DUE";
    public const string Overdue = "OVERDUE";
    public const string Done = "DONE";
}

/// <summary>
/// The calendar of periodic cash counts (V050). A fund is counted at each period end (month / quarter / year). The count of period end T is due from
/// T − 2 days, done by a recorded count dated T − 4 or later, and overdue after T + 5 days until the next period end comes due. Pure – no clock.
/// </summary>
public static class CashCountCalendar
{
    public const int LeadDays = 2;
    public const int EarlyDays = 4;
    public const int GraceDays = 5;

    public static DateOnly PeriodEnd(string frequency, DateOnly date) => frequency switch
    {
        CashCountFrequency.Monthly => new DateOnly(date.Year, date.Month, DateTime.DaysInMonth(date.Year, date.Month)),
        CashCountFrequency.Quarterly => QuarterEnd(date),
        CashCountFrequency.Yearly => new DateOnly(date.Year, 12, 31),
        _ => throw new ArgumentOutOfRangeException(nameof(frequency)),
    };

    private static DateOnly QuarterEnd(DateOnly d)
    {
        var month = (d.Month - 1) / 3 * 3 + 3;
        return new DateOnly(d.Year, month, DateTime.DaysInMonth(d.Year, month));
    }

    /// <summary>The period end after <paramref name="periodEnd"/>.</summary>
    public static DateOnly Next(string frequency, DateOnly periodEnd) => PeriodEnd(frequency, periodEnd.AddDays(1));

    /// <summary>The latest period end whose count has come due (period end ≤ today + 2 days).</summary>
    public static DateOnly Target(string frequency, DateOnly today)
    {
        var horizon = today.AddDays(LeadDays);
        var end = PeriodEnd(frequency, horizon);
        if (end <= horizon) return end;
        var start = frequency switch
        {
            CashCountFrequency.Monthly => new DateOnly(end.Year, end.Month, 1),
            CashCountFrequency.Quarterly => new DateOnly(end.Year, end.Month - 2, 1),
            _ => new DateOnly(end.Year, 1, 1),
        };
        return PeriodEnd(frequency, start.AddDays(-1));
    }

    /// <summary>
    /// Status of a fund on <paramref name="today"/>: <c>PeriodEnd</c> is the period the status is about (for DONE / UPCOMING, the next one to count).
    /// <paramref name="startFrom"/>: the schedule's effective date or the fund's opening date, whichever is later – no period end before it is due.
    /// </summary>
    public static (string Status, DateOnly PeriodEnd) Evaluate(string frequency, DateOnly startFrom, DateOnly? lastCountDate, DateOnly today)
    {
        var target = Target(frequency, today);
        if (target < startFrom)
        {
            var first = PeriodEnd(frequency, startFrom);
            return (CashCountDueStatus.Upcoming, first);
        }
        if (lastCountDate is { } last && last >= target.AddDays(-EarlyDays)) return (CashCountDueStatus.Done, Next(frequency, target));
        return (today > target.AddDays(GraceDays) ? CashCountDueStatus.Overdue : CashCountDueStatus.Due, target);
    }
}

/// <summary>A cash fund of the company with its count schedule (if any) and where it stands today.</summary>
public sealed record CashCountScheduleDto(long BankAccountId, string AccountCode, string AccountName, string CurrencyCode, string AccountStatus,
    DateOnly OpeningDate, long? ScheduleId, string? Frequency, long? ResponsibleUserId, string? ResponsibleName, bool IsActive, DateOnly? EffectiveFrom,
    DateOnly? LastCountDate, string? RowVersion)
{
    public string DueStatus { get; init; } = CashCountDueStatus.None;
    /// <summary>The period end the status is about (DUE / OVERDUE: the one to count now; DONE / UPCOMING: the next one).</summary>
    public DateOnly? PeriodEnd { get; init; }
}

/// <summary>
/// The count schedule of a cash fund. <c>EffectiveFrom</c>: no period end before it is due (default today). <c>ResponsibleUserId</c>: who is reminded
/// (default: whoever saved the schedule). <c>RowVersion</c>: required to change an existing schedule.
/// </summary>
public sealed record CashCountScheduleInput(string? Frequency, long? ResponsibleUserId, bool IsActive, DateOnly? EffectiveFrom, string? RowVersion);

// persistence
public sealed record CashCountScheduleRow(long Id, long TenantId, long CompanyId, long BankAccountId, string AccountCode, string AccountName,
    DateOnly OpeningDate, string Frequency, long? ResponsibleUserId, bool ResponsibleActive, long? CreatedBy, bool IsActive, DateOnly EffectiveFrom,
    DateOnly? LastReminderPeriodEnd, string? LastReminderStage, DateOnly? LastCountDate);

public interface ICashCountScheduleRepository
{
    Task<IReadOnlyList<CashCountScheduleDto>> ListAsync(long tenantId, long companyId);
    Task<CashCountScheduleRow?> ByAccountAsync(long tenantId, long bankAccountId);
    Task<long> InsertAsync(long tenantId, long companyId, long bankAccountId, string frequency, long? responsibleUserId, bool isActive,
        DateOnly effectiveFrom, long userId);
    /// <summary>Updates when the row version matches; <c>resetReminder</c> clears the reminder stage (frequency or start changed).</summary>
    Task<bool> UpdateAsync(long id, string frequency, long? responsibleUserId, bool isActive, DateOnly effectiveFrom, bool resetReminder, long userId,
        byte[] rowVersion);
    /// <summary>Active schedules of active cash funds of the company.</summary>
    Task<IReadOnlyList<CashCountScheduleRow>> ActiveAsync(long tenantId, long companyId);
    Task MarkRemindedAsync(long id, DateOnly periodEnd, string stage);
    Task<IReadOnlyList<(long TenantId, long CompanyId)>> ActiveCompaniesAsync();
}

/// <summary>
/// Periodic cash count reminders (V050): each cash fund may have a schedule (monthly / quarterly / yearly) and a responsible person, who is notified
/// once when the count of a period end comes due and once more when it is overdue (<see cref="CashCountCalendar"/>). A recorded count dated from four
/// days before the period end settles it. The schedule moves no money and changes no count.
/// </summary>
public sealed class CashCountScheduleService(ICashCountScheduleRepository repo, IFinanceRepository finance, ICurrentUser me, IAuthorizationService authz,
    IDbSession db, IAuditService audit, IClock clock, SystemActor system, INotificationService notifications, IWorkflowRepository users)
{
    public const string Entity = "pay.CashCountSchedule";

    public async Task<IReadOnlyList<CashCountScheduleDto>> ListAsync()
    {
        await authz.EnsurePermissionAsync(Permissions.Payment.BankView);
        var today = clock.Today;
        return (await repo.ListAsync(me.TenantId, me.CompanyId)).Select(s => WithStatus(s, today)).ToList();
    }

    public static CashCountScheduleDto WithStatus(CashCountScheduleDto s, DateOnly today)
    {
        if (s.Frequency is null || !s.IsActive || s.AccountStatus != "ACTIVE" || s.EffectiveFrom is null) return s;
        var start = s.EffectiveFrom.Value > s.OpeningDate ? s.EffectiveFrom.Value : s.OpeningDate;
        var (status, end) = CashCountCalendar.Evaluate(s.Frequency, start, s.LastCountDate, today);
        return s with { DueStatus = status, PeriodEnd = end };
    }

    public async Task<CashCountScheduleDto> SaveAsync(long bankAccountId, CashCountScheduleInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Payment.BankManage);
        var frequency = input.Frequency ?? "";
        if (!CashCountFrequency.All.Contains(frequency)) throw ValidationException.For("frequency", "Chọn chu kỳ: tháng, quý hoặc năm.");
        if (input.ResponsibleUserId is { } uid
            && (!await users.IsActiveInternalUserAsync(me.TenantId, uid) || !await users.UserInCompanyAsync(me.TenantId, uid, me.CompanyId)))
            throw ValidationException.For("responsibleUserId", "Người phụ trách không tồn tại, đã khóa hoặc không thuộc công ty.");
        var effective = input.EffectiveFrom ?? clock.Today;
        if (effective < new DateOnly(2000, 1, 1) || effective > clock.Today.AddYears(1))
            throw ValidationException.For("effectiveFrom", "Ngày bắt đầu không hợp lệ.");

        await db.InTransactionAsync(async () =>
        {
            var account = await finance.BankAccountAsync(me.TenantId, bankAccountId, forUpdate: true);
            if (account is null || account.CompanyId != me.CompanyId) throw new NotFoundException("Quỹ tiền mặt", bankAccountId);
            if (account.AccountType != "CASH") throw new BusinessRuleException("NOT_CASH_FUND", "Chỉ đặt lịch kiểm kê cho quỹ tiền mặt.");
            var existing = await repo.ByAccountAsync(me.TenantId, bankAccountId);
            if (existing is null)
            {
                if (account.Status != "ACTIVE") throw new BusinessRuleException("BANK_ACCOUNT_CLOSED", $"Quỹ {account.AccountCode} đã đóng.");
                var id = await repo.InsertAsync(me.TenantId, me.CompanyId, bankAccountId, frequency, input.ResponsibleUserId, input.IsActive, effective, me.UserId);
                await audit.WriteAsync("CREATE", Entity, id, null,
                    new { account = account.AccountCode, frequency, input.ResponsibleUserId, input.IsActive, effectiveFrom = effective });
                return;
            }
            var rv = RowVersionOf(input.RowVersion);
            var reset = existing.Frequency != frequency || existing.EffectiveFrom != effective;
            if (!await repo.UpdateAsync(existing.Id, frequency, input.ResponsibleUserId, input.IsActive, effective, reset, me.UserId, rv))
                throw new ConflictException("Lịch kiểm kê vừa được người khác sửa. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("UPDATE", Entity, existing.Id,
                new { existing.Frequency, existing.ResponsibleUserId, existing.IsActive, effectiveFrom = existing.EffectiveFrom },
                new { frequency, input.ResponsibleUserId, input.IsActive, effectiveFrom = effective, reminderReset = reset });
        });
        return (await ListAsync()).First(s => s.BankAccountId == bankAccountId);
    }

    /// <summary>Active internal colleagues of the company who can be made responsible (same lookup as delegations).</summary>
    public async Task<IReadOnlyList<UserPick>> StaffAsync(string? search)
    {
        await authz.EnsurePermissionAsync(Permissions.Payment.BankManage);
        return await users.DelegateCandidatesAsync(me.TenantId, me.CompanyId, 0, string.IsNullOrWhiteSpace(search) ? null : search.Trim());
    }

    private static byte[] RowVersionOf(string? rowVersion)
    {
        if (string.IsNullOrWhiteSpace(rowVersion)) throw ValidationException.For("rowVersion", "Thiếu phiên bản dữ liệu – tải lại trang.");
        try { return Convert.FromBase64String(rowVersion); }
        catch (FormatException) { throw ValidationException.For("rowVersion", "Phiên bản dữ liệu không hợp lệ."); }
    }

    // ---- reminders (system job) -----------------------------------------------------------------------------------------------------
    public Task<IReadOnlyList<(long TenantId, long CompanyId)>> ActiveCompaniesAsync()
    {
        if (!system.Active || system.UserId != 0) throw new ForbiddenException("Chỉ tác vụ hệ thống được quét lịch kiểm kê quỹ.");
        return repo.ActiveCompaniesAsync();
    }

    private static int Rank(string? stage) => stage switch { CashCountDueStatus.Due => 1, CashCountDueStatus.Overdue => 2, _ => 0 };

    /// <summary>
    /// Notifies the responsible person (or whoever created the schedule) once when a fund's count comes due and once when it is overdue. Runs only
    /// under the system identity of the scope's company.
    /// </summary>
    public async Task<int> RunRemindersAsync()
    {
        if (!system.Active || system.UserId != 0 || system.TenantId != me.TenantId) throw new ForbiddenException("Chỉ tác vụ hệ thống được gửi nhắc kiểm kê quỹ.");
        var today = clock.Today;
        var sent = 0;
        foreach (var s in await repo.ActiveAsync(me.TenantId, me.CompanyId))
        {
            var start = s.EffectiveFrom > s.OpeningDate ? s.EffectiveFrom : s.OpeningDate;
            var (status, end) = CashCountCalendar.Evaluate(s.Frequency, start, s.LastCountDate, today);
            if (status is not (CashCountDueStatus.Due or CashCountDueStatus.Overdue)) continue;
            if (s.LastReminderPeriodEnd == end && Rank(status) <= Rank(s.LastReminderStage)) continue;
            var user = s.ResponsibleUserId is { } r && s.ResponsibleActive ? r : s.CreatedBy;
            var title = status == CashCountDueStatus.Overdue
                ? $"Quá hạn kiểm kê quỹ {s.AccountCode} kỳ {end:dd/MM/yyyy}"
                : $"Đến hạn kiểm kê quỹ {s.AccountCode} kỳ {end:dd/MM/yyyy}";
            var body = $"Quỹ {s.AccountName}: lập biên bản kiểm kê quỹ (08a-TT / 08b-TT) cho kỳ kết thúc {end:dd/MM/yyyy}"
                + (status == CashCountDueStatus.Overdue ? $" – đã quá {CashCountCalendar.GraceDays} ngày sau cuối kỳ." : ".");
            if (user is { } u) await notifications.NotifyAsync(s.TenantId, [u], "FINANCE", title.Length > 255 ? title[..255] : title, body, Entity, s.Id);
            await repo.MarkRemindedAsync(s.Id, end, status);
            sent++;
        }
        return sent;
    }
}
