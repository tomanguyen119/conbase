using System.Globalization;
using Conbase.Application.Abstractions;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Accounting;

public sealed record TaxReturnDto(long Id, string FormCode, string PeriodKind, int PeriodYear, int PeriodNo, DateOnly PeriodFrom, DateOnly PeriodTo,
    int SupplementNo, string Status, decimal? TaxRate, decimal PayableAmount, decimal CarryForwardAmount, string? Note, DateTime CreatedAt,
    string? CreatedByName, DateTime? UpdatedAt, DateTime? FinalizedAt, string? FinalizedByName, DateTime? CancelledAt, string? CancelledByName,
    string? CancelReason, string? RowVersion)
{
    public string PeriodLabel => TaxForm.PeriodLabel(PeriodKind, PeriodYear, PeriodNo, PeriodFrom, PeriodTo);
    public string Title => TaxForm.Title(FormCode);
}

public sealed record TaxReturnStoredLine(string Code, decimal Amount, bool IsManual);

/// <summary>A document whose ledger entry carries input VAT in the period (bảng kê chứng từ có thuế GTGT đầu vào).</summary>
public sealed record TaxInputRow(long EntryId, string EntryNo, DateOnly EntryDate, string Kind, string? SourceType, string? SourceNo, string? PartnerName,
    string? PartnerTaxCode, decimal? Value, decimal Vat);

public sealed record TaxOutputRate(string VatRateCode, decimal Amount, decimal VatAmount, int Invoices);

public sealed record TaxReturnDetail(TaxReturnDto Return, string Title, string PeriodLabel, IReadOnlyList<TaxLine> Lines, IReadOnlyList<GlStatementCheck> Checks,
    IReadOnlyList<string> Warnings, IReadOnlyList<TaxInputRow> Inputs, bool InputsTruncated, IReadOnlyList<TaxOutputRate> Outputs, string CompanyName,
    string? TaxCode, string? Address, bool CanManage, bool CanFinalize, bool CanCancel, bool CanSupplement, bool Live)
{
    /// <summary>Supplementary return: what changes against the last finalized return of the period (01/KHBS).</summary>
    public TaxAmendment? Amendment { get; init; }
    /// <summary>01/GTGT: sales invoice lines at the reduced 8 % rate (Phụ lục giảm thuế GTGT).</summary>
    public IReadOnlyList<TaxReliefRow> Relief { get; init; } = [];
    public bool ReliefTruncated { get; init; }
}

public sealed record TaxReturnCreateInput(string? FormCode, string? PeriodKind, int? Year, int? PeriodNo, bool Supplement, decimal? TaxRate,
    IReadOnlyDictionary<string, decimal?>? Values, string? Note);

public sealed record TaxReturnUpdateInput(decimal? TaxRate, IReadOnlyDictionary<string, decimal?>? Values, string? Note, string? RowVersion);

public sealed record TaxReturnCancelInput(string? Reason);

public interface ITaxReturnRepository
{
    Task<IReadOnlyList<TaxReturnDto>> ListAsync(long tenantId, long companyId, int? year);
    Task<TaxReturnDto?> GetAsync(long tenantId, long companyId, long id);
    Task<IReadOnlyList<TaxReturnStoredLine>> LinesAsync(long tenantId, long id);
    /// <summary>Returns of the form for the same period that are not cancelled.</summary>
    Task<IReadOnlyList<TaxReturnDto>> ActiveForPeriodAsync(long tenantId, long companyId, string form, DateOnly from, DateOnly to);
    /// <summary>[43] of the latest finalized VAT return whose period ends the day before <paramref name="from"/>.</summary>
    Task<decimal?> VatCarryInAsync(long tenantId, long companyId, DateOnly from);
    /// <summary>Payable of the latest finalized provisional CIT sheet of each quarter of the year before quarter <paramref name="beforeQuarter"/>.</summary>
    Task<(decimal Amount, int Quarters)> CitPaidAsync(long tenantId, long companyId, int year, int beforeQuarter);
    /// <summary>E22: C1, C2, C3a of the latest finalized annual CIT return of each year before <paramref name="year"/>.</summary>
    Task<IReadOnlyList<CitYearResult>> CitYearResultsAsync(long tenantId, long companyId, int year);
    Task<long> InsertAsync(long tenantId, long companyId, string form, string kind, int year, int no, DateOnly from, DateOnly to, int supplementNo,
        decimal? rate, decimal payable, decimal carry, string? note, long userId);
    Task<int> UpdateAsync(long tenantId, long companyId, long id, decimal? rate, decimal payable, decimal carry, string? note, byte[]? rowVersion, long userId);
    Task ReplaceLinesAsync(long tenantId, long id, IReadOnlyList<TaxReturnStoredLine> lines);
    Task<int> FinalizeAsync(long tenantId, long companyId, long id, long userId);
    Task<int> CancelAsync(long tenantId, long companyId, long id, string fromStatus, string reason, long userId);
    Task LockAsync(long companyId);
    Task<IReadOnlyList<TaxOutputRate>> OutputsAsync(long tenantId, long companyId, DateOnly from, DateOnly to);
    Task<(IReadOnlyList<TaxInputRow> Rows, bool Truncated)> InputsAsync(long tenantId, long companyId, IReadOnlyCollection<long> vatAccountIds, DateOnly from,
        DateOnly to, int max);
    /// <summary>Net (debit − credit) of the accounts in the period, closing entries excluded; and how many document entries the sum covers.</summary>
    Task<decimal> MovementAsync(long tenantId, long companyId, IReadOnlyCollection<long> accountIds, DateOnly from, DateOnly to);
    /// <summary>Lines of the period's issued sales invoices at the 8 % rate.</summary>
    Task<(IReadOnlyList<TaxReliefRow> Rows, bool Truncated)> ReliefAsync(long tenantId, long companyId, DateOnly from, DateOnly to, int max);
}

/// <summary>
/// Tax returns prepared from the application's data (V055): 01/GTGT from the output VAT register (sales by rate) and the ledger (input VAT),
/// the quarterly provisional CIT sheet and the yearly 03/TNDN worksheet from the income statement (B02-DN). A draft is recomputed from the live
/// data every time it is opened or saved, with the figures the accountant typed; finalizing freezes the figures. Nothing is filed by the
/// application: the accountant keys the figures into HTKK / the tax portal (XML only once the official schema is supplied).
/// Company-level data: every action needs company-wide data scope; viewing needs fin.gl.view, everything else fin.gl.manage.
/// </summary>
public sealed class TaxReturnService(ITaxReturnRepository repo, IGlRepository gl, GlService ledger, IAuthorizationService authz, ICurrentUser me, IDbSession db,
    IAuditService audit, IClock clock)
{
    public const int MaxInputRows = 3000;
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");
    private static readonly decimal[] CommonRates = [20m, 17m, 15m];

    private async Task EnsureAsync(string permission)
    {
        await authz.EnsurePermissionAsync(permission);
        var scope = await authz.GetProjectScopeAsync(permission);
        if (!scope.All && !scope.CompanyIds.Contains(me.CompanyId))
            throw new ForbiddenException("Tờ khai thuế là dữ liệu cấp công ty: cần phạm vi dữ liệu toàn công ty.");
    }

    public async Task<IReadOnlyList<TaxReturnDto>> ListAsync(int? year)
    {
        await EnsureAsync(Permissions.Finance.GlView);
        if (year is < 2000 or > 2200) throw ValidationException.For("year", "Năm không hợp lệ.");
        return await repo.ListAsync(me.TenantId, me.CompanyId, year);
    }

    public async Task<TaxReturnDetail> GetAsync(long id)
    {
        await EnsureAsync(Permissions.Finance.GlView);
        var r = await repo.GetAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Tờ khai", id);
        var stored = await repo.LinesAsync(me.TenantId, id);
        var manual = stored.Where(l => l.IsManual).ToDictionary(l => l.Code, l => l.Amount, StringComparer.Ordinal);
        var w = await ComputeAsync(r.FormCode, r.PeriodKind, r.PeriodYear, r.PeriodNo, r.PeriodFrom, r.PeriodTo, r.TaxRate, manual);
        var canManage = await authz.HasPermissionAsync(Permissions.Finance.GlManage);
        var active = await repo.ActiveForPeriodAsync(me.TenantId, me.CompanyId, r.FormCode, r.PeriodFrom, r.PeriodTo);
        var latest = active.Count == 0 ? null : active.MaxBy(a => a.SupplementNo);
        var lines = w.Computation.Lines;
        var warnings = w.Warnings.ToList();
        var checks = w.Checks;
        var live = r.Status == "DRAFT";
        if (!live)
        {
            // Frozen: the figures stored when finalized; a later change in the data is pointed out, never applied.
            var byCode = stored.ToDictionary(l => l.Code, StringComparer.Ordinal);
            lines = lines.Select(l => byCode.TryGetValue(l.Code, out var s) ? l with { Amount = s.Amount, IsManual = s.IsManual } : l with { Amount = 0 }).ToList();
            warnings.Clear(); // reminders about what to type no longer apply to a frozen return
            if (r.Status == "FINAL" && (w.Computation.Payable != r.PayableAmount || w.Computation.CarryForward != r.CarryForwardAmount))
                warnings.Add($"Dữ liệu đã thay đổi sau khi chốt: tính lại theo dữ liệu hiện tại thì số phải nộp là {Vnd(w.Computation.Payable)}"
                    + (r.FormCode == TaxForm.Vat ? $", chuyển kỳ sau {Vnd(w.Computation.CarryForward)}" : "")
                    + ". Cân nhắc lập tờ khai bổ sung.");
            checks = [];
        }
        TaxAmendment? amendment = null;
        if (r.SupplementNo > 0 && r.Status != "CANCELLED")
        {
            // The return this one supplements: the latest finalized one of the period before it.
            var prior = active.Where(a => a.Status == "FINAL" && a.SupplementNo < r.SupplementNo).MaxBy(a => a.SupplementNo);
            if (prior is not null)
            {
                var priorStored = (await repo.LinesAsync(me.TenantId, prior.Id)).ToDictionary(l => l.Code, l => l.Amount, StringComparer.Ordinal);
                var declared = lines.Select(l => l with { Amount = priorStored.GetValueOrDefault(l.Code) }).ToList();
                var payable = live ? w.Computation.Payable : r.PayableAmount;
                var carry = live ? w.Computation.CarryForward : r.CarryForwardAmount;
                var until = r.FinalizedAt is { } f ? DateOnly.FromDateTime(f.ToLocalTime()) : clock.Today;
                amendment = TaxAmendments.Build(r.FormCode, r.PeriodKind, r.PeriodTo, prior.Id, prior.SupplementNo, declared, lines, prior.PayableAmount,
                    prior.CarryForwardAmount, payable, carry, until);
            }
        }
        var (relief, reliefTruncated) = r.FormCode == TaxForm.Vat
            ? await repo.ReliefAsync(me.TenantId, me.CompanyId, r.PeriodFrom, r.PeriodTo, MaxInputRows)
            : ([], false);
        var c = await gl.CompanyInfoAsync(me.CompanyId);
        return new TaxReturnDetail(r, TaxForm.Title(r.FormCode), TaxForm.PeriodLabel(r.PeriodKind, r.PeriodYear, r.PeriodNo, r.PeriodFrom, r.PeriodTo), lines, checks, warnings,
            w.Inputs, w.InputsTruncated, w.Outputs, c.CompanyName, c.TaxCode, c.Address,
            canManage && r.Status == "DRAFT", canManage && r.Status == "DRAFT" && r.PeriodTo <= clock.Today,
            canManage && r.Status != "CANCELLED" && latest?.Id == r.Id,
            canManage && r.Status == "FINAL" && latest?.Id == r.Id && r.SupplementNo < 99, live)
        {
            Amendment = amendment,
            Relief = relief,
            ReliefTruncated = reliefTruncated,
        };
    }

    public async Task<TaxReturnDetail> CreateAsync(TaxReturnCreateInput input)
    {
        await EnsureAsync(Permissions.Finance.GlManage);
        var form = input.FormCode?.Trim() ?? "";
        if (!TaxForm.All.Contains(form)) throw ValidationException.For("formCode", "Chọn loại tờ khai.");
        var kind = form == TaxForm.CitQuarter ? "Q" : form == TaxForm.CitYear ? "Y" : input.PeriodKind?.Trim().ToUpperInvariant() ?? "";
        if (!TaxForm.KindAllowed(form, kind)) throw ValidationException.For("periodKind", "Chọn kê khai theo tháng hoặc theo quý.");
        var year = input.Year ?? throw ValidationException.For("year", "Chọn năm.");
        if (year is < 2000 or > 2200) throw ValidationException.For("year", "Năm không hợp lệ.");
        var no = kind == "Y" ? 1 : input.PeriodNo ?? 0;
        if (!TaxForm.PeriodNoOk(kind, no)) throw ValidationException.For("periodNo", kind == "M" ? "Chọn tháng." : "Chọn quý.");
        var fiscalStart = form == TaxForm.Vat ? 1 : (await gl.SettingAsync(me.TenantId, me.CompanyId))?.FiscalYearStartMonth ?? 1;
        var (from, to) = TaxForm.Period(kind, year, no, fiscalStart);
        if (from > clock.Today) throw ValidationException.For("periodNo", "Kỳ tính thuế chưa bắt đầu.");
        var rate = CheckRate(form, input.TaxRate ?? (form == TaxForm.Vat ? null : 20m));
        var manual = CheckValues(form, input.Values);
        var note = Clean(input.Note, 500);
        await PostPendingAsync();

        var id = await db.InTransactionAsync(async () =>
        {
            await repo.LockAsync(me.CompanyId);
            var active = await repo.ActiveForPeriodAsync(me.TenantId, me.CompanyId, form, from, to);
            if (form == TaxForm.Vat)
            {
                var other = (await repo.ListAsync(me.TenantId, me.CompanyId, year))
                    .FirstOrDefault(x => x.FormCode == form && x.Status != "CANCELLED" && x.PeriodKind != kind && x.PeriodFrom <= to && x.PeriodTo >= from);
                if (other is not null)
                    throw new BusinessRuleException("TAX_PERIOD_OVERLAP", $"Đã có tờ khai {other.PeriodLabel} trùng thời gian: một kỳ chỉ kê khai theo tháng hoặc theo quý.");
            }
            int supplementNo;
            if (!input.Supplement)
            {
                if (active.Count > 0)
                    throw new BusinessRuleException("TAX_RETURN_EXISTS", "Kỳ này đã có tờ khai: mở tờ khai đó, hoặc lập tờ khai bổ sung sau khi đã chốt.");
                supplementNo = 0;
            }
            else
            {
                var latest = active.MaxBy(a => a.SupplementNo);
                if (latest is null || latest.Status != "FINAL")
                    throw new BusinessRuleException("TAX_SUPPLEMENT_NEEDS_FINAL", "Chỉ lập tờ khai bổ sung khi tờ khai gần nhất của kỳ đã chốt.");
                supplementNo = latest.SupplementNo + 1;
                if (supplementNo > 99) throw new BusinessRuleException("TAX_SUPPLEMENT_LIMIT", "Đã quá số lần bổ sung cho kỳ này.");
                // A supplement starts from the figures typed in the return it corrects.
                if (input.Values is null)
                    manual = (await repo.LinesAsync(me.TenantId, latest.Id)).Where(l => l.IsManual).ToDictionary(l => l.Code, l => l.Amount, StringComparer.Ordinal);
                rate ??= latest.TaxRate;
            }
            var w = await ComputeAsync(form, kind, year, no, from, to, rate, manual);
            Fail(w.Computation);
            var newId = await repo.InsertAsync(me.TenantId, me.CompanyId, form, kind, year, no, from, to, supplementNo, rate, w.Computation.Payable,
                w.Computation.CarryForward, note, me.UserId);
            await repo.ReplaceLinesAsync(me.TenantId, newId, Store(w.Computation));
            await audit.WriteAsync("CREATE", "gl.TaxReturn", newId, null, new { form, kind, year, no, supplementNo, w.Computation.Payable });
            return newId;
        });
        return await GetAsync(id);
    }

    /// <summary>Saves the figures typed into a draft and recomputes the rest from the current data.</summary>
    public async Task<TaxReturnDetail> UpdateAsync(long id, TaxReturnUpdateInput input)
    {
        await EnsureAsync(Permissions.Finance.GlManage);
        byte[]? rv = null;
        if (input.RowVersion is { Length: > 0 } s)
        {
            var buf = new byte[s.Length];
            if (!Convert.TryFromBase64String(s, buf, out var n)) throw ValidationException.For("rowVersion", "Phiên bản không hợp lệ – tải lại tờ khai.");
            rv = buf[..n];
        }
        await PostPendingAsync();
        await db.InTransactionAsync(async () =>
        {
            await repo.LockAsync(me.CompanyId);
            var r = await repo.GetAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Tờ khai", id);
            if (r.Status != "DRAFT") throw new BusinessRuleException("TAX_RETURN_NOT_DRAFT", "Tờ khai đã chốt hoặc đã hủy: không sửa được.");
            var rate = CheckRate(r.FormCode, input.TaxRate ?? r.TaxRate);
            var manual = CheckValues(r.FormCode, input.Values);
            var w = await ComputeAsync(r.FormCode, r.PeriodKind, r.PeriodYear, r.PeriodNo, r.PeriodFrom, r.PeriodTo, rate, manual);
            Fail(w.Computation);
            if (await repo.UpdateAsync(me.TenantId, me.CompanyId, id, rate, w.Computation.Payable, w.Computation.CarryForward, Clean(input.Note, 500), rv,
                    me.UserId) == 0)
                throw new ConflictException("Tờ khai vừa được người khác thay đổi – tải lại rồi thử lại.");
            await repo.ReplaceLinesAsync(me.TenantId, id, Store(w.Computation));
        });
        return await GetAsync(id);
    }

    /// <summary>Recomputes from the current data one last time and freezes the figures.</summary>
    public async Task<TaxReturnDetail> FinalizeAsync(long id)
    {
        await EnsureAsync(Permissions.Finance.GlManage);
        await PostPendingAsync();
        await db.InTransactionAsync(async () =>
        {
            await repo.LockAsync(me.CompanyId);
            var r = await repo.GetAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Tờ khai", id);
            if (r.Status != "DRAFT") throw new BusinessRuleException("TAX_RETURN_NOT_DRAFT", "Tờ khai đã chốt hoặc đã hủy.");
            if (r.PeriodTo > clock.Today) throw new BusinessRuleException("TAX_PERIOD_OPEN", "Kỳ tính thuế chưa kết thúc: chưa chốt được tờ khai.");
            if (r.FormCode != TaxForm.Vat && r.TaxRate is null) throw ValidationException.For("taxRate", "Chọn thuế suất.");
            var manual = (await repo.LinesAsync(me.TenantId, id)).Where(l => l.IsManual).ToDictionary(l => l.Code, l => l.Amount, StringComparer.Ordinal);
            var w = await ComputeAsync(r.FormCode, r.PeriodKind, r.PeriodYear, r.PeriodNo, r.PeriodFrom, r.PeriodTo, r.TaxRate, manual);
            Fail(w.Computation);
            if (await repo.UpdateAsync(me.TenantId, me.CompanyId, id, r.TaxRate, w.Computation.Payable, w.Computation.CarryForward, r.Note, null, me.UserId) == 0
                || await repo.FinalizeAsync(me.TenantId, me.CompanyId, id, me.UserId) == 0)
                throw new ConflictException("Tờ khai vừa được thay đổi – tải lại rồi thử lại.");
            await repo.ReplaceLinesAsync(me.TenantId, id, Store(w.Computation));
            await audit.WriteAsync("FINALIZE", "gl.TaxReturn", id, new { r.Status }, new
            {
                Status = "FINAL", r.FormCode, r.PeriodFrom, r.PeriodTo, r.SupplementNo, w.Computation.Payable, w.Computation.CarryForward,
            });
        });
        return await GetAsync(id);
    }

    /// <summary>Cancels a draft, or a finalized return that has no later supplement (e.g. finalized by mistake before filing). Kept, never deleted.</summary>
    public async Task<TaxReturnDetail> CancelAsync(long id, TaxReturnCancelInput input)
    {
        await EnsureAsync(Permissions.Finance.GlManage);
        var reason = Clean(input.Reason, 400) ?? throw ValidationException.For("reason", "Nhập lý do hủy tờ khai.");
        await db.InTransactionAsync(async () =>
        {
            await repo.LockAsync(me.CompanyId);
            var r = await repo.GetAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Tờ khai", id);
            if (r.Status == "CANCELLED") throw new BusinessRuleException("TAX_RETURN_CANCELLED", "Tờ khai đã được hủy.");
            var active = await repo.ActiveForPeriodAsync(me.TenantId, me.CompanyId, r.FormCode, r.PeriodFrom, r.PeriodTo);
            if (active.Any(a => a.SupplementNo > r.SupplementNo))
                throw new BusinessRuleException("TAX_SUPPLEMENT_EXISTS", "Kỳ này đã có tờ khai bổ sung sau tờ khai này: hủy tờ khai bổ sung trước.");
            if (await repo.CancelAsync(me.TenantId, me.CompanyId, id, r.Status, reason, me.UserId) == 0)
                throw new ConflictException("Tờ khai vừa được thay đổi – tải lại rồi thử lại.");
            await audit.WriteAsync("CANCEL", "gl.TaxReturn", id, new { r.Status }, new { Status = "CANCELLED", reason });
        });
        return await GetAsync(id);
    }

    // ---------- computation ----------

    private sealed record Work(TaxComputation Computation, IReadOnlyList<GlStatementCheck> Checks, IReadOnlyList<string> Warnings, IReadOnlyList<TaxInputRow> Inputs,
        bool InputsTruncated, IReadOnlyList<TaxOutputRate> Outputs);

    private async Task<Work> ComputeAsync(string form, string kind, int year, int no, DateOnly from, DateOnly to, decimal? rate,
        IReadOnlyDictionary<string, decimal> manual)
    {
        var warnings = new List<string>();
        var setting = (await gl.SettingAsync(me.TenantId, me.CompanyId))!;
        if (!setting.Enabled) warnings.Add("Định khoản tự động đang tắt: chứng từ chưa vào sổ cái, số liệu lấy từ sổ cái có thể thiếu.");
        else if (setting.StartDate is { } start && start > from)
            warnings.Add($"Sổ cái bắt đầu từ {start:dd/MM/yyyy}: phát sinh trước ngày này không có trong sổ cái.");
        if (setting.IssueCount > 0) warnings.Add($"Còn {setting.IssueCount} chứng từ chưa định khoản được (Thiết lập kế toán → Chứng từ chưa định khoản).");
        if (to > clock.Today) warnings.Add("Kỳ tính thuế chưa kết thúc: số liệu còn thay đổi.");

        if (form == TaxForm.Vat) return await VatAsync(from, to, manual, warnings);

        var r = rate ?? 20m;
        if (!CommonRates.Contains(r))
            warnings.Add($"Thuế suất {r.ToString("0.##", Vi)}%: kiểm tra căn cứ áp dụng (ưu đãi thuế…).");
        warnings.Add("Thuế suất phổ thông 20%; doanh nghiệp có tổng doanh thu năm nhỏ áp dụng 15% hoặc 17% theo Luật Thuế TNDN 2025 – kế toán chọn theo điều kiện thực tế.");
        var profitTo = to;
        // Profit from the first day of the (fiscal) year: the year's own start, or the start of the quarter's year (quarters are 3 months from it).
        var yearFrom = form == TaxForm.CitQuarter ? from.AddMonths(-3 * (no - 1)) : from;
        var statement = await ledger.IncomeStatementAsync(yearFrom, profitTo);
        var profit = statement.Lines.First(l => l.Code == "50").Current;
        if (form == TaxForm.CitQuarter)
        {
            var (paid, quarters) = await repo.CitPaidAsync(me.TenantId, me.CompanyId, year, no);
            if (quarters < no - 1) warnings.Add($"Mới có {quarters}/{no - 1} quý trước được chốt: số đã tạm nộp (T9) có thể thiếu – nhập tay nếu cần.");
            var comp = TaxForms.CitQuarter(profit, r, paid, manual);
            if (no == 4)
                warnings.Add("Tổng số tạm nộp 4 quý không được thấp hơn 80% số thuế TNDN phải nộp của năm (phần thiếu bị tính tiền chậm nộp).");
            return new Work(comp, [], warnings, [], false, []);
        }
        var (provisional, q) = await repo.CitPaidAsync(me.TenantId, me.CompanyId, year, 5);
        if (q < 4) warnings.Add($"Mới có {q}/4 quý có bảng tính tạm nộp đã chốt: số đã tạm nộp (X5) lấy từ các bảng đã chốt – nhập tay theo chứng từ nộp tiền nếu khác.");
        var c = TaxForms.CitYear(profit, r, provisional, manual);
        var losses = CitLossCarry.Available(year, await repo.CitYearResultsAsync(me.TenantId, me.CompanyId, year));
        if (losses.Count > 0)
        {
            var room = Math.Max(0, c.Lines.First(l => l.Code == "C1").Amount - c.Lines.First(l => l.Code == "C2").Amount);
            var total = losses.Sum(l => l.Amount);
            warnings.Add($"Lỗ các năm trước còn được chuyển (theo tờ khai 03/TNDN đã chốt): {string.Join("; ", losses.Select(l => $"năm {l.LossYear}: {Vnd(l.Amount)}"))}. "
                         + $"Gợi ý C3a = {Vnd(Math.Min(total, room))} (lỗ năm trước chuyển trước, tối đa {CitLossCarry.MaxYears} năm) – kế toán trưởng xác nhận rồi nhập tay.");
        }
        if (c.Lines.First(l => l.Code == "B14").Amount != 0)
            warnings.Add("Thu nhập từ chuyển nhượng bất động sản (B14) kê khai trên phụ lục riêng của 03/TNDN.");
        if (c.Lines.First(l => l.Code == "X8").Amount > 0)
            warnings.Add($"Số tạm nộp trong năm thấp hơn 80% số thuế phải nộp: thiếu {Vnd(c.Lines.First(l => l.Code == "X8").Amount)} (tính tiền chậm nộp).");
        var cit = statement.Lines.First(l => l.Code == "51").Current;
        var checks = new List<GlStatementCheck>
        {
            new("Chi phí thuế TNDN hiện hành (B02 mã 51) so với thuế phải nộp của năm (X4)", cit == c.Lines.First(l => l.Code == "X4").Amount,
                $"B02 mã 51 = {Vnd(cit)}; X4 = {Vnd(c.Lines.First(l => l.Code == "X4").Amount)}. Chênh lệch: điều chỉnh khi kết chuyển cuối năm."),
        };
        return new Work(c, checks, warnings, [], false, []);
    }

    private async Task<Work> VatAsync(DateOnly from, DateOnly to, IReadOnlyDictionary<string, decimal> manual, List<string> warnings)
    {
        var outputs = await repo.OutputsAsync(me.TenantId, me.CompanyId, from, to);
        decimal A(string code) => outputs.Where(o => o.VatRateCode == code).Sum(o => o.Amount);
        decimal V(string code) => outputs.Where(o => o.VatRateCode == code).Sum(o => o.VatAmount);
        var roles = await gl.RoleMapAsync(me.TenantId, me.CompanyId);
        var accounts = await gl.AccountsAsync(me.TenantId, me.CompanyId);
        var vatIn = roles.TryGetValue(GlRoles.VatIn, out var vin) ? vin : null;
        // Input VAT accounts: the account of the VAT_IN role and every account under 133 (1331, 1332 and their details).
        var inIds = accounts.Where(a => a.Code.StartsWith("133", StringComparison.Ordinal) || a.Id == vatIn?.Id).Select(a => a.Id).ToList();
        if (inIds.Count == 0) warnings.Add("Chưa có tài khoản thuế GTGT đầu vào (133) trong hệ thống tài khoản: [23], [24] bằng 0.");
        IReadOnlyList<TaxInputRow> inputs = [];
        var truncated = false;
        if (inIds.Count > 0) (inputs, truncated) = await repo.InputsAsync(me.TenantId, me.CompanyId, inIds, from, to, MaxInputRows);
        var inputVat = inIds.Count == 0 ? 0 : await repo.MovementAsync(me.TenantId, me.CompanyId, inIds, from, to);
        var purchase = inputs.Sum(i => i.Value ?? 0);
        var carry = await repo.VatCarryInAsync(me.TenantId, me.CompanyId, from);
        var s = new VatSource(A("KCT"), A("0"), A("5"), V("5"), A("8"), V("8"), A("10"), V("10"), A("KKKNT"), A("KHAC"), V("KHAC"), purchase, inputVat, carry);
        var comp = TaxForms.Vat(s, manual);

        if (s.OtherValue != 0 || s.OtherVat != 0)
            warnings.Add($"Có hóa đơn bán ra thuế suất khác (KHAC): giá trị {Vnd(s.OtherValue)}, thuế {Vnd(s.OtherVat)} – chưa đưa vào tờ khai, kế toán kê theo hướng dẫn riêng.");
        if (s.Value8 != 0)
            warnings.Add("Có hóa đơn thuế suất 8% (giảm thuế GTGT): đã cộng vào [32]/[33] theo số thuế trên hóa đơn; kế toán kê Phụ lục giảm thuế GTGT và đối chiếu cách kê theo hướng dẫn hiện hành.");
        if (inputs.Any(i => i.Value is null))
            warnings.Add($"{inputs.Count(i => i.Value is null)} bút toán có thuế đầu vào không gắn chứng từ mua (bút toán thủ công): giá trị hàng mua của các bút toán này chưa có trong [23] – nhập [23] nếu cần.");
        if (truncated) warnings.Add($"Bảng kê đầu vào chỉ hiện {MaxInputRows} dòng đầu; [23] và [24] vẫn tính đủ.");
        if (carry is null) warnings.Add("Chưa có tờ khai kỳ trước đã chốt trong hệ thống: nhập [22] theo [43] của tờ khai kỳ trước.");
        if (comp.Lines.First(l => l.Code == "39a").Amount == 0)
            warnings.Add("Công trình ngoại tỉnh: số thuế GTGT đã nộp tại địa phương nơi có công trình (mẫu 05/GTGT) nhập vào [39a].");

        var checks = new List<GlStatementCheck>();
        var registerVat = s.Vat5 + s.Vat8 + s.Vat10 + s.OtherVat;
        if (roles.TryGetValue(GlRoles.VatOut, out var vout))
        {
            var ledgerOut = -await repo.MovementAsync(me.TenantId, me.CompanyId, [vout.Id], from, to);
            checks.Add(new GlStatementCheck("Thuế đầu ra: bảng kê hóa đơn bán ra so với sổ cái TK " + vout.Code, ledgerOut == registerVat,
                $"Bảng kê {Vnd(registerVat)}; sổ cái (Có − Nợ, không gồm kết chuyển) {Vnd(ledgerOut)}."
                + (ledgerOut == registerVat ? "" : " Chênh lệch thường do hóa đơn hủy/thay thế khác kỳ, bút toán thủ công hoặc chứng từ chưa định khoản.")));
        }
        var listed = inputs.Sum(i => i.Vat);
        if (!truncated)
            checks.Add(new GlStatementCheck("Thuế đầu vào: bảng kê chứng từ so với phát sinh TK 133", listed == inputVat,
                $"Bảng kê {Vnd(listed)}; phát sinh {Vnd(inputVat)}."));
        return new Work(comp, checks, warnings, inputs, truncated, outputs);
    }

    // ---------- helpers ----------

    /// <summary>Posts the documents not yet in the ledger (when automatic posting is on) so the figures include them – as the closing does.</summary>
    private async Task PostPendingAsync()
    {
        var setting = await gl.SettingAsync(me.TenantId, me.CompanyId);
        if (setting is { Enabled: true, StartDate: not null }) await ledger.RunNowAsync();
    }

    private static decimal? CheckRate(string form, decimal? rate)
    {
        if (form == TaxForm.Vat) return null;
        if (rate is null) return null;
        if (rate < 0 || rate > 50 || decimal.Round(rate.Value, 2) != rate) throw ValidationException.For("taxRate", "Thuế suất từ 0 đến 50%.");
        return rate;
    }

    private static Dictionary<string, decimal> CheckValues(string form, IReadOnlyDictionary<string, decimal?>? values)
    {
        var result = new Dictionary<string, decimal>(StringComparer.Ordinal);
        if (values is null) return result;
        var editable = TaxForms.Editable(form);
        foreach (var (code, amount) in values)
        {
            if (!editable.Contains(code)) throw ValidationException.For($"values.{code}", $"Chỉ tiêu {code} không nhập tay được.");
            if (amount is null) continue; // empty = use the computed figure
            if (amount < 0 || amount > TaxForms.MaxAmount || decimal.Round(amount.Value, 0) != amount)
                throw ValidationException.For($"values.{code}", "Nhập số đồng nguyên không âm.");
            result[code] = amount.Value;
        }
        return result;
    }

    private static void Fail(TaxComputation c)
    {
        if (c.Errors.Count == 0) return;
        var (code, message) = c.Errors[0];
        throw ValidationException.For($"values.{code}", message);
    }

    private static List<TaxReturnStoredLine> Store(TaxComputation c) =>
        c.Lines.Select(l => new TaxReturnStoredLine(l.Code, l.Amount, l.IsManual)).ToList();

    private static string Vnd(decimal v) => v.ToString("N0", Vi);

    private static string? Clean(string? s, int max)
    {
        var t = s?.Trim();
        if (string.IsNullOrEmpty(t)) return null;
        return t.Length <= max ? t : t[..max];
    }
}
