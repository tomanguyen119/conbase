using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.Finance;
using Conbase.Application.Purchasing;
using Conbase.Application.Rfqs;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Equipment;

public sealed record DepreciationRunInput(long FiscalPeriodId, bool PostToProjects, string? Note = null);
public sealed record DepreciationShareDto(long ProjectId, string ProjectCode, string? ProjectName, int Days, decimal Amount);
public sealed record DepreciationLineDto(long EquipmentId, string EquipmentCode, string EquipmentName, decimal PurchaseCost, decimal ResidualValue,
    int UsefulLifeMonths, decimal OpeningAccumulated, decimal Amount, decimal AccumulatedAmount, IReadOnlyList<DepreciationShareDto> Projects)
{
    public decimal BookValue => PurchaseCost - AccumulatedAmount;
    public decimal ProjectAmount => Projects.Sum(p => p.Amount);
}
/// <summary>The computed depreciation of a period, before (preview) or as posted (run detail).</summary>
public sealed record DepreciationPreview(long FiscalPeriodId, string PeriodCode, DateOnly StartDate, DateOnly EndDate, bool PostToProjects,
    IReadOnlyList<DepreciationLineDto> Lines)
{
    public decimal TotalAmount => Lines.Sum(l => l.Amount);
    public decimal ProjectAmount => Lines.Sum(l => l.ProjectAmount);
    public int AssetCount => Lines.Count;
}
public sealed record DepreciationRunListItem(long Id, long FiscalPeriodId, string PeriodCode, DateOnly StartDate, DateOnly EndDate, bool PostToProjects,
    int AssetCount, decimal TotalAmount, decimal ProjectAmount, string Status, string? Note, string? CancelReason, DateTime? CancelledAt,
    string? CancelledByName, DateTime CreatedAt, string? CreatedByName);
public sealed record DepreciationRunDetail(DepreciationRunListItem Run, IReadOnlyList<DepreciationLineDto> Lines)
{
    public bool CanCancel { get; init; }
}

// persistence
/// <summary>An owned asset to depreciate in a period: <c>OpeningAccumulated</c> = depreciation already posted for earlier periods.</summary>
public sealed record DepreciationAsset(long EquipmentId, string EquipmentCode, string EquipmentName, DateOnly PurchaseDate, decimal PurchaseCost,
    decimal ResidualValue, int UsefulLifeMonths, DateOnly? DisposalDate, decimal OpeningAccumulated, string DepreciationMethod = "STRAIGHT_LINE",
    decimal? TotalUnits = null, decimal UsedUnits = 0);
public sealed record AssignmentSpan(long EquipmentId, long ProjectId, string ProjectCode, string? ProjectName, DateOnly FromDate, DateOnly? ToDate);
public sealed record DepreciationRunRow(long Id, long CompanyId, long FiscalPeriodId, string Status, DateOnly StartDate, DateOnly EndDate, bool PostToProjects);

public interface IDepreciationRepository
{
    /// <summary>Locks the company's depreciation runs (UPDLOCK, HOLDLOCK) so two runs never interleave.</summary>
    Task LockAsync(long companyId);
    Task<long?> PostedRunAsync(long companyId, long fiscalPeriodId);
    /// <summary>Period code of a posted run of a period that starts after <paramref name="after"/>.</summary>
    Task<string?> LaterPostedRunAsync(long companyId, DateOnly after);
    /// <summary>Owned assets of the company with a purchase date ≤ <paramref name="end"/>, a useful life and cost &gt; residual, active or disposed on / after
    /// <paramref name="start"/>; opening accumulated = posted depreciation of earlier periods.</summary>
    Task<IReadOnlyList<DepreciationAsset>> AssetsAsync(long tenantId, long companyId, DateOnly start, DateOnly end);
    Task<IReadOnlyList<AssignmentSpan>> SpansAsync(IReadOnlyList<long> equipmentIds, DateOnly start, DateOnly end);
    Task<long> InsertRunAsync(long tenantId, long companyId, long fiscalPeriodId, bool postToProjects, int assetCount, decimal total, decimal projectAmount,
        string? note, long userId);
    Task<long> InsertLineAsync(long tenantId, long runId, long equipmentId, long fiscalPeriodId, decimal amount, decimal accumulated, long userId);
    Task<long> InsertShareAsync(long depreciationId, long projectId, int days, decimal amount);
    Task<IReadOnlyList<DepreciationRunListItem>> ListAsync(long tenantId, long companyId, int? year);
    Task<DepreciationRunListItem?> GetAsync(long tenantId, long companyId, long id);
    Task<IReadOnlyList<DepreciationLineDto>> LinesAsync(long runId);
    Task<DepreciationRunRow?> RowAsync(long tenantId, long companyId, long id);
    Task<bool> CancelAsync(long id, string reason, long userId);
}

/// <summary>Pure depreciation of one asset for one period (V051).</summary>
public static class DepreciationCalc
{
    /// <summary>
    /// Amount of the period = straight-line accumulated depreciation at the period end (or the disposal date if earlier) − depreciation already posted;
    /// 0 or less → nothing to post. With <paramref name="toProjects"/> the whole-đồng part is split by the days the asset was assigned to each project in
    /// the period (from the period start to the end / disposal) against the days it was not on a project; the idle share stays a company cost.
    /// </summary>
    public static DepreciationLineDto? Compute(DepreciationAsset a, DateOnly start, DateOnly end, IReadOnlyList<AssignmentSpan> spans, bool toProjects)
    {
        var asOf = a.DisposalDate is { } d && d < end ? d : end;
        if (asOf < start) return null;
        var accumulated = EquipmentValues.Depreciation(a.DepreciationMethod, a.PurchaseCost, a.ResidualValue, a.UsefulLifeMonths, a.PurchaseDate, asOf,
            a.TotalUnits, a.UsedUnits);
        var amount = accumulated - a.OpeningAccumulated;
        if (amount <= 0) return null;
        var shares = new List<DepreciationShareDto>();
        if (toProjects)
        {
            var periodDays = asOf.DayNumber - start.DayNumber + 1;
            var byProject = spans.Where(s => s.EquipmentId == a.EquipmentId)
                .Select(s => (s, days: Math.Min(asOf.DayNumber, (s.ToDate ?? asOf).DayNumber) - Math.Max(start.DayNumber, s.FromDate.DayNumber) + 1))
                .Where(x => x.days > 0)
                .GroupBy(x => x.s.ProjectId)
                .Select(g => (span: g.First().s, days: Math.Min(g.Sum(x => x.days), periodDays)))
                .OrderBy(x => x.span.ProjectCode).ToList();
            if (byProject.Count > 0)
            {
                var onProjects = byProject.Sum(x => x.days);
                var idle = Math.Max(periodDays - onProjects, 0);
                var weights = byProject.Select(x => (decimal)x.days).ToList();
                if (idle > 0) weights.Add(idle);
                var parts = AllocationSplit.Split(decimal.Floor(amount), weights);
                for (var i = 0; i < byProject.Count; i++)
                    if (parts[i].Amount > 0)
                        shares.Add(new DepreciationShareDto(byProject[i].span.ProjectId, byProject[i].span.ProjectCode, byProject[i].span.ProjectName,
                            byProject[i].days, parts[i].Amount));
            }
        }
        return new DepreciationLineDto(a.EquipmentId, a.EquipmentCode, a.EquipmentName, a.PurchaseCost, a.ResidualValue, a.UsefulLifeMonths,
            a.OpeningAccumulated, amount, accumulated, shares);
    }
}

/// <summary>
/// Periodic depreciation of owned equipment (trích khấu hao theo kỳ, V051). One posted run per company and fiscal period, in period order: a run computes,
/// for each owned asset, straight-line depreciation to the period end less what earlier runs posted, and – when asked – charges the part matching the
/// days the asset worked on each project to that project (project ledger COST INCURRED, dated the period end). The period must be open and have ended.
/// Cancelling the latest run reverses its project postings. The run is the depreciation register of the system; the general ledger entry (Dr 623 / 627 /
/// 642, Cr 214) is booked by the accountant in the accounting software.
/// </summary>
public sealed class DepreciationService(IDepreciationRepository repo, IAdminRepository admin, ICurrentUser me, IAuthorizationService authz, IDbSession db,
    IAuditService audit, LedgerPoster ledger, IClock clock)
{
    public const int MaxAssets = 2000;

    public async Task<IReadOnlyList<DepreciationRunListItem>> ListAsync(int? year)
    {
        await authz.EnsurePermissionAsync(Permissions.Equipment.View);
        if (year is < 1900 or > 2200) throw ValidationException.For("year", "Năm không hợp lệ.");
        return await repo.ListAsync(me.TenantId, me.CompanyId, year);
    }

    // Fiscal periods to pick a run from (the finance list needs finance rights; whoever manages equipment depreciates it).
    public async Task<IReadOnlyList<Conbase.Application.Admin.FiscalPeriodDto>> PeriodsAsync()
    {
        await authz.EnsurePermissionAsync(Permissions.Equipment.Manage);
        return await admin.ListPeriodsAsync(me.TenantId, me.CompanyId);
    }

    public async Task<DepreciationRunDetail> GetAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Equipment.View);
        var run = await repo.GetAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Lần trích khấu hao", id);
        var canCancel = run.Status == "POSTED" && await authz.HasPermissionAsync(Permissions.Equipment.Manage)
            && await repo.LaterPostedRunAsync(me.CompanyId, run.EndDate) is null;
        return new DepreciationRunDetail(run, await repo.LinesAsync(id)) { CanCancel = canCancel };
    }

    public async Task<DepreciationPreview> PreviewAsync(DepreciationRunInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Equipment.Manage);
        var period = await PeriodAsync(input.FiscalPeriodId);
        return await ComputeAsync(period, input.PostToProjects);
    }

    public async Task<DepreciationRunDetail> RunAsync(DepreciationRunInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Equipment.Manage);
        var note = AdminService.Optional(input.Note, "note", 500);
        var period = await PeriodAsync(input.FiscalPeriodId);
        var id = await db.InTransactionAsync(async () =>
        {
            await repo.LockAsync(me.CompanyId);
            if (await repo.PostedRunAsync(me.CompanyId, period.Id) is not null)
                throw new ConflictException($"Kỳ {period.PeriodCode} đã trích khấu hao.", "DEPRECIATION_EXISTS");
            if (await repo.LaterPostedRunAsync(me.CompanyId, period.EndDate) is { } later)
                throw new BusinessRuleException("LATER_RUN_EXISTS", $"Đã trích khấu hao kỳ sau ({later}) – hủy lần trích đó trước khi trích kỳ {period.PeriodCode}.");
            var preview = await ComputeAsync(period, input.PostToProjects);
            if (preview.Lines.Count == 0) throw new BusinessRuleException("NOTHING_TO_DEPRECIATE", $"Kỳ {period.PeriodCode} không có tài sản nào phải trích khấu hao.");
            foreach (var p in preview.Lines.SelectMany(l => l.Projects).Select(p => p.ProjectId).Distinct())
                await authz.EnsureProjectAccessAsync(p, Permissions.Equipment.Manage);
            var runId = await repo.InsertRunAsync(me.TenantId, me.CompanyId, period.Id, input.PostToProjects, preview.AssetCount, preview.TotalAmount,
                preview.ProjectAmount, note, me.UserId);
            var postings = new List<LedgerPosting>();
            foreach (var l in preview.Lines)
            {
                var lineId = await repo.InsertLineAsync(me.TenantId, runId, l.EquipmentId, period.Id, l.Amount, l.AccumulatedAmount, me.UserId);
                foreach (var s in l.Projects)
                {
                    var shareId = await repo.InsertShareAsync(lineId, s.ProjectId, s.Days, s.Amount);
                    postings.Add(new LedgerPosting(s.ProjectId, Ledger.Cost, Ledger.Incurred, null, null, s.Amount, Ledger.SourceDepreciation, runId, shareId,
                        $"Khấu hao {l.EquipmentCode} kỳ {period.PeriodCode} ({s.Days} ngày)"));
                }
            }
            await ledger.PostAtAsync(me.TenantId, me.CompanyId, period.EndDate, postings);
            await audit.WriteAsync("DEPRECIATE", "eqp.DepreciationRun", runId, null,
                new { period.PeriodCode, input.PostToProjects, preview.AssetCount, preview.TotalAmount, preview.ProjectAmount, note });
            return runId;
        });
        return await GetAsync(id);
    }

    public async Task<DepreciationRunDetail> CancelAsync(long id, ReasonInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Equipment.Manage);
        var reason = AdminService.Required(input.Reason, "reason", 1000);
        var row = await repo.RowAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Lần trích khấu hao", id);
        if (row.Status != "POSTED") throw new BusinessRuleException("INVALID_STATUS", "Lần trích khấu hao đã hủy.");
        await db.InTransactionAsync(async () =>
        {
            await repo.LockAsync(me.CompanyId);
            if (await repo.LaterPostedRunAsync(me.CompanyId, row.EndDate) is { } later)
                throw new BusinessRuleException("LATER_RUN_EXISTS", $"Đã trích khấu hao kỳ sau ({later}) – hủy lần trích đó trước.");
            if (await admin.IsDateInClosedPeriodAsync(me.TenantId, me.CompanyId, row.EndDate))
                throw new BusinessRuleException("PERIOD_CLOSED", "Kỳ kế toán đã khóa sổ – không thể hủy lần trích khấu hao.");
            if (row.PostToProjects)
                await ledger.ReverseAsync(me.CompanyId, Ledger.SourceDepreciation, id, $"Hủy trích khấu hao: {reason}");
            if (!await repo.CancelAsync(id, reason, me.UserId)) throw new ConflictException("Lần trích khấu hao vừa thay đổi. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("CANCEL", "eqp.DepreciationRun", id, new { row.Status }, new { Status = "CANCELLED", reason });
        });
        return await GetAsync(id);
    }

    private async Task<FiscalPeriodDto> PeriodAsync(long periodId)
    {
        var p = await admin.GetPeriodAsync(me.TenantId, me.CompanyId, periodId) ?? throw ValidationException.For("fiscalPeriodId", "Kỳ kế toán không tồn tại.");
        if (p.IsClosed) throw new BusinessRuleException("PERIOD_CLOSED", $"Kỳ {p.PeriodCode} đã khóa sổ.");
        if (p.EndDate > clock.Today) throw new BusinessRuleException("PERIOD_NOT_ENDED", $"Kỳ {p.PeriodCode} chưa kết thúc (đến {p.EndDate:dd/MM/yyyy}).");
        return p;
    }

    private async Task<DepreciationPreview> ComputeAsync(FiscalPeriodDto p, bool toProjects)
    {
        var assets = await repo.AssetsAsync(me.TenantId, me.CompanyId, p.StartDate, p.EndDate);
        if (assets.Count > MaxAssets) throw new BusinessRuleException("TOO_MANY_ASSETS", $"Có {assets.Count} tài sản – tối đa {MaxAssets} mỗi lần trích.");
        var spans = toProjects && assets.Count > 0 ? await repo.SpansAsync(assets.Select(a => a.EquipmentId).ToList(), p.StartDate, p.EndDate) : [];
        var lines = assets.Select(a => DepreciationCalc.Compute(a, p.StartDate, p.EndDate, spans, toProjects)).OfType<DepreciationLineDto>()
            .OrderBy(l => l.EquipmentCode).ToList();
        return new DepreciationPreview(p.Id, p.PeriodCode, p.StartDate, p.EndDate, toProjects, lines);
    }
}
