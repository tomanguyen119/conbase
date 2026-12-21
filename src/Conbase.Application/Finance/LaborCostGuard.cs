using Conbase.Shared;

namespace Conbase.Application.Finance;

/// <summary>
/// Đợt 1, M-04 (labour): site labour reaches the project ledger through two channels – the HrOnline labour import (one amount per project and fiscal
/// period, <see cref="BudgetService.ImportLaborAsync"/>) and other payment vouchers of category SALARY charged to projects
/// (<see cref="CashVoucherService.AllocateAsync"/>). Using both for the same project and period counts the same labour twice.
/// Neither channel knows the employees behind a project amount (HrOnline sends a headcount and a total; a salary voucher has a payee name at most),
/// so the guard works on project × period:
///   * salary period of a voucher = its allocation period (COST / REVENUE basis with from – to) when given, else the month of the voucher date and
///     the month before it (salary is usually paid in the month after the work);
///   * an overlap with the other channel is refused (LABOR_COST_OVERLAP, 422) unless the user confirms explicitly that it is a different cost
///     (e.g. office staff not in the HrOnline payroll) – <c>ConfirmLaborOverlap</c> / <c>ConfirmSalaryOverlap</c>; the confirmation and the
///     overlapping documents are written to the audit log of the posting;
///   * both channels take an application lock per project first, so two postings at the same time cannot both miss each other.
/// HrOnline batches pulled automatically are never confirmed: an overlapping line is reported as skipped and must be imported by hand.
/// </summary>
public sealed class LaborCostGuard(ICashVoucherRepository repo, Abstractions.ICurrentUser me)
{
    /// <summary>Salary period of a voucher without an allocation period: [first day of the previous month, last day of the voucher month].</summary>
    public static (DateOnly From, DateOnly To) SalaryWindow(DateOnly voucherDate)
    {
        var first = new DateOnly(voucherDate.Year, voucherDate.Month, 1);
        return (first.AddMonths(-1), first.AddMonths(1).AddDays(-1));
    }

    /// <summary>Voucher dates whose salary window overlaps the fiscal period [start, end]: [first day of start month, last day of the month after end].</summary>
    public static (DateOnly From, DateOnly To) VoucherDatesFor(DateOnly periodStart, DateOnly periodEnd)
    {
        var after = new DateOnly(periodEnd.Year, periodEnd.Month, 1).AddMonths(2).AddDays(-1);
        return (new DateOnly(periodStart.Year, periodStart.Month, 1), after);
    }

    /// <summary>Inside the allocation transaction of a salary voucher. Returns the overlaps the user confirmed (empty = none).</summary>
    public async Task<IReadOnlyList<LaborOverlapRow>> CheckSalaryAllocationAsync(long voucherId, DateOnly voucherDate, DateOnly? from, DateOnly? to,
        IReadOnlyList<long> projectIds, bool confirmed)
    {
        var (f, t) = from is { } a && to is { } b ? (a, b) : SalaryWindow(voucherDate);
        var found = new List<LaborOverlapRow>();
        foreach (var projectId in projectIds.Distinct().Order())
        {
            await repo.LockProjectLaborAsync(projectId);
            found.AddRange(await repo.LaborImportsOverlappingAsync(me.TenantId, projectId, f, t));
        }
        if (found.Count > 0 && !confirmed)
            throw new BusinessRuleException("LABOR_COST_OVERLAP",
                $"Chi phí nhân công cùng dự án, cùng kỳ đã được nhập từ HrOnline ({Describe(found)}). Phân bổ thêm phiếu chi lương này sẽ tính trùng chi phí "
                + "nhân công. Nếu đây là khoản khác (không nằm trong bảng lương HrOnline), đánh dấu xác nhận rồi lưu lại.");
        return found;
    }

    /// <summary>Inside the HrOnline import transaction. Returns the overlaps the user confirmed (empty = none).</summary>
    public async Task<IReadOnlyList<LaborOverlapRow>> CheckLaborImportAsync(long projectId, DateOnly periodStart, DateOnly periodEnd, bool confirmed)
    {
        await repo.LockProjectLaborAsync(projectId);
        var (vf, vt) = VoucherDatesFor(periodStart, periodEnd);
        var found = await repo.SalaryAllocationsOverlappingAsync(me.TenantId, projectId, periodStart, periodEnd, vf, vt);
        if (found.Count > 0 && !confirmed)
            throw new BusinessRuleException("LABOR_COST_OVERLAP",
                $"Lương của dự án trong kỳ này đã được ghi chi phí qua phiếu chi lương ({Describe(found)}). Nhập thêm chi phí nhân công HrOnline sẽ tính "
                + "trùng. Hủy phân bổ phiếu chi lương, hoặc xác nhận đây là chi phí khác rồi nhập lại.");
        return found;
    }

    private static string Describe(IReadOnlyList<LaborOverlapRow> rows) =>
        string.Join("; ", rows.Take(5).Select(r => $"{r.ProjectCode} – {r.Document} kỳ {r.Period}: {r.Amount:N0}")) + (rows.Count > 5 ? "; …" : "");
}
