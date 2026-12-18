using System.Text.RegularExpressions;
using Conbase.Application.Abstractions;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Accounting;

public interface IGlRepository
{
    Task<IReadOnlyList<GlSourceLine>> SourceLinesAsync(long tenantId, long companyId, DateOnly start);
    Task<IReadOnlyList<GlCancelled>> CancelledAsync(long tenantId, long companyId);
    Task<IReadOnlyList<GlReversible>> ReversiblesAsync(long tenantId, long companyId);
    Task<IReadOnlyDictionary<long, IReadOnlyList<GlDraftLine>>> EntryLinesAsync(IReadOnlyCollection<long> entryIds);
    Task<IReadOnlyList<GlPeriod>> ClosedPeriodsAsync(long tenantId, long companyId);
    Task<GlSettingDto?> SettingAsync(long tenantId, long companyId);
    Task EnsureSettingAsync(long tenantId, long companyId);
    Task LockAsync(long companyId);
    Task<int> SetEnabledAsync(long tenantId, long companyId, bool enabled, DateOnly? start, long userId);
    Task<int> SetOptionsAsync(long tenantId, long companyId, string inventoryMethod, int fiscalYearStartMonth, byte[]? rowVersion, long userId);
    Task TouchRunAsync(long companyId);
    Task<bool> HasAutoEntriesAsync(long companyId);
    Task<IReadOnlyList<GlEnabledCompany>> EnabledCompaniesAsync();
    Task<IReadOnlyList<GlAccountDto>> AccountsAsync(long tenantId, long companyId);
    Task<GlAccountDto?> AccountAsync(long tenantId, long companyId, long id);
    Task<int> SeedChartAsync(long tenantId, long companyId, long userId);
    Task RefreshPostableAsync(long companyId);
    Task<bool> AccountCodeExistsAsync(long companyId, string code);
    Task<string?> ParentCodeForAsync(long companyId, string code);
    Task<bool> ParentHasPostingsAsync(long companyId, string parentCode);
    Task<long> InsertAccountAsync(long tenantId, long companyId, string code, string name, string? parent, string nature, bool trackPartner, bool trackProject,
        string? note, long userId);
    Task<int> UpdateAccountAsync(long tenantId, long companyId, long id, string name, string nature, bool isActive, bool trackPartner, bool trackProject,
        string? note, byte[] rowVersion, long userId);
    Task<bool> AccountMappedAsync(long accountId);
    Task<IReadOnlyDictionary<string, GlAccountRef>> RoleMapAsync(long tenantId, long companyId);
    Task SetRoleAsync(long tenantId, long companyId, string roleCode, long accountId, long userId);
    Task<long> StartRunAsync(long tenantId, long companyId, string mode, long userId);
    Task FinishRunAsync(long runId, string status, int entries, int issues, decimal total, string? message);
    Task<bool> EntryExistsAsync(long companyId, string sourceType, long sourceId, string sourceKey);
    Task<bool> IsReversedAsync(long entryId);
    Task<(long Id, string EntryNo)> InsertEntryAsync(long tenantId, long companyId, GlDraft d, long? runId, long userId);
    Task UpsertIssuesAsync(long tenantId, long companyId, long runId, IReadOnlyList<GlIssue> issues, DateTime now);
    Task<IReadOnlyList<GlRunDto>> RunsAsync(long tenantId, long companyId, int take);
    Task<PagedResult<GlIssueDto>> IssuesAsync(long tenantId, long companyId, ListQuery q);
    Task<PagedResult<GlEntryListItem>> EntriesAsync(long tenantId, long companyId, GlEntryQuery q);
    Task<GlEntryDetail?> EntryAsync(long tenantId, long companyId, long id);
    Task<GlEntryState?> EntryStateAsync(long tenantId, long companyId, long id);
    Task<IReadOnlyList<GlAccountSums>> SumsAsync(long tenantId, long companyId, DateOnly from, DateOnly to);
    Task<(decimal Opening, IReadOnlyList<GlLedgerRow> Rows, bool Truncated)> LedgerAsync(long tenantId, long companyId, string accountCode, DateOnly from,
        DateOnly to, long? partnerId, long? projectId, int max);
    Task<(decimal Debit, decimal Credit)> PeriodTotalsAsync(long tenantId, long companyId, string accountCode, DateOnly from, DateOnly to, long? partnerId,
        long? projectId);
    Task<IReadOnlyList<GlBalanceRow>> BalancesAsync(long tenantId, long companyId);
    Task<GlSubledger> SubledgerAsync(long tenantId, long companyId);
    Task<GlDebtParts> DebtPartsAsync(long tenantId, long companyId);
    Task<IReadOnlyList<GlBankParts>> BankPartsAsync(long tenantId, long companyId, DateOnly start);
    Task<GlStockParts> StockPartsAsync(long tenantId, long companyId, DateOnly start, IReadOnlyCollection<long> stockAccountIds);
    Task<(IReadOnlyList<GlBankBalance> Banks, decimal StockValue)> BalancesAtAsync(long tenantId, long companyId, DateOnly asOf);
    Task<DateOnly?> EarliestDocumentDateAsync(long tenantId, long companyId);
    Task<bool> PartnerOkAsync(long tenantId, long partnerId);
    Task<bool> ProjectOkAsync(long tenantId, long companyId, long projectId);
    Task<bool> BankAccountOkAsync(long tenantId, long companyId, long bankAccountId);

    // ---- closing & statements (V054)
    /// <summary>Balances as of a date; opening-balance entries (Kind OPENING) dated up to <paramref name="openingsThrough"/> count as already there.</summary>
    Task<IReadOnlyList<GlUnit>> UnitsAsync(long tenantId, long companyId, DateOnly asOf, DateOnly? openingsThrough = null);
    Task<IReadOnlyList<GlReclassRow>> ReclassAsync(long tenantId, long companyId, DateOnly asOf);
    Task ReplaceReclassAsync(long tenantId, long companyId, DateOnly asOf, IReadOnlyList<GlReclassInputLine> lines, long userId);
    /// <summary>Turnover per account in the period, without the closing's transfers to 911 / 421 (cost of sales and income tax from the closing stay in).</summary>
    Task<IReadOnlyList<GlTurnover>> TurnoverAsync(long tenantId, long companyId, DateOnly from, DateOnly to);
    /// <summary>Lines of the entries that move cash in the period; opening-balance entries are balances, not flows, and are left out.</summary>
    Task<IReadOnlyList<GlEntryLine>> CashEntryLinesAsync(long tenantId, long companyId, DateOnly from, DateOnly to);
    Task<decimal> CashBalanceAsync(long tenantId, long companyId, DateOnly asOf, DateOnly? openingsThrough = null);
    Task<GlCompanyInfo> CompanyInfoAsync(long companyId);
    Task<IReadOnlyDictionary<long, decimal>> RevenueByProjectAsync(long tenantId, long companyId, DateOnly from, DateOnly to);
    Task<IReadOnlyDictionary<long, (string Code, string Name)>> ProjectNamesAsync(long tenantId, long companyId, IReadOnlyCollection<long> ids);
    /// <summary>E21: planned cost (current budget, prj.Project.BudgetAmount) and contract value of projects.</summary>
    Task<IReadOnlyDictionary<long, (decimal Budget, decimal ContractValue)>> ProjectCostPlansAsync(long tenantId, long companyId, IReadOnlyCollection<long> ids);
    Task<IReadOnlyList<GlClosingDto>> ClosingsAsync(long tenantId, long companyId);
    Task<GlClosingDto?> ClosingAsync(long tenantId, long companyId, long id);
    Task<DateOnly?> LatestClosingToAsync(long tenantId, long companyId);
    Task<long?> LatestPostedClosingIdAsync(long tenantId, long companyId);
    Task<bool> LaterClosingExistsAsync(long tenantId, long companyId, DateOnly to);
    Task<long> InsertClosingAsync(long tenantId, long companyId, DateOnly from, DateOnly to, GlClosingPlan plan, bool carryForward, string? note, long userId);
    Task SetClosingEntryCountAsync(long closingId, int count);
    Task<int> CancelClosingAsync(long tenantId, long companyId, long id, string reason, long userId);
    Task<IReadOnlyList<GlReversible>> ClosingEntriesAsync(long tenantId, long companyId, long closingId);

    // ---- foreign currency (V057)
    Task<IReadOnlyList<GlRate>> RatesAsync(long tenantId, long companyId);
    Task<IReadOnlyList<GlCurrencyDto>> CurrenciesAsync(long companyId);
    Task<IReadOnlyList<GlRateDto>> RateListAsync(long tenantId, long companyId, long? currencyId, int take);
    Task<GlRateDto?> RateAsync(long tenantId, long companyId, long id);
    Task<long> UpsertRateAsync(long tenantId, long companyId, long currencyId, DateOnly rateDate, decimal rate, string? note, long userId);
    Task<int> DeleteRateAsync(long tenantId, long companyId, long id);
    Task<IReadOnlyList<GlFxUnit>> FxUnitsAsync(long tenantId, long companyId, DateOnly asOf);
    Task<IReadOnlyDictionary<long, string>> PartnerNamesAsync(long tenantId, IReadOnlyCollection<long> ids);
    Task<IReadOnlyDictionary<long, string>> BankCodesAsync(long tenantId, long companyId);
}

/// <summary>
/// General ledger: chart of accounts, role mapping, automatic posting from documents (preview → enable with full history → every 5 minutes),
/// manual / opening entries, trial balance and account ledger. Company-level data: every action needs company-wide data scope.
/// Posting never changes a business document; a document cancelled later gets a reversal entry. Automatic posting refuses closed periods
/// (the document is listed as an issue); only the history run approved when enabling posts into them, with the document's own date.
/// </summary>
public sealed partial class GlService(IGlRepository repo, IAuthorizationService authz, ICurrentUser me, IDbSession db, IAuditService audit, IClock clock,
    SystemActor system)
{
    public const string ModeHistory = "HISTORY", ModeAuto = "AUTO", ModeManual = "MANUAL";
    private const int BatchSize = 100;
    public const int MaxLedgerRows = 5000;

    // ---------- access ----------

    private async Task EnsureAsync(string permission)
    {
        await authz.EnsurePermissionAsync(permission);
        var scope = await authz.GetProjectScopeAsync(permission);
        if (!scope.All && !scope.CompanyIds.Contains(me.CompanyId))
            throw new ForbiddenException("Sổ cái là dữ liệu cấp công ty: cần phạm vi dữ liệu toàn công ty.");
    }

    public async Task<GlSettingDto> SettingAsync()
    {
        await EnsureAsync(Permissions.Finance.GlView);
        var s = (await repo.SettingAsync(me.TenantId, me.CompanyId))!;
        return s with
        {
            CanView = true,
            CanManage = await authz.HasPermissionAsync(Permissions.Finance.GlManage),
            CanSetup = await authz.HasPermissionAsync(Permissions.Finance.GlSetup),
        };
    }

    /// <summary>
    /// E18/E20: inventory method (kê khai thường xuyên / kiểm kê định kỳ – TK 631) and the month the fiscal year starts. Changed only before the first
    /// closing or right after a year-end closing, so one fiscal year never mixes two methods or two year definitions.
    /// </summary>
    public async Task<GlSettingDto> SetOptionsAsync(GlOptionsInput input)
    {
        await EnsureAsync(Permissions.Finance.GlSetup);
        var method = (input.InventoryMethod ?? "").Trim().ToUpperInvariant();
        if (!GlOptions.Methods.Contains(method)) throw ValidationException.For("inventoryMethod", "Phương pháp kế toán hàng tồn kho không hợp lệ.");
        var month = input.FiscalYearStartMonth ?? 0;
        if (month is < 1 or > 12) throw ValidationException.For("fiscalYearStartMonth", "Tháng bắt đầu năm tài chính phải từ 1 đến 12.");
        byte[]? rv = null;
        if (!string.IsNullOrEmpty(input.RowVersion))
        {
            if (!Convert.TryFromBase64String(input.RowVersion, new byte[8], out _)) throw ValidationException.For("rowVersion", "Phiên bản dữ liệu không hợp lệ.");
            rv = Convert.FromBase64String(input.RowVersion);
        }
        await db.InTransactionAsync(async () =>
        {
            await repo.EnsureSettingAsync(me.TenantId, me.CompanyId);
            await repo.LockAsync(me.CompanyId);
            var before = (await repo.SettingAsync(me.TenantId, me.CompanyId))!;
            if (rv is not null && before.RowVersion is not null && before.RowVersion != input.RowVersion)
                throw new ConflictException("Thiết lập sổ cái vừa được người khác thay đổi – tải lại trang.", "CONCURRENCY_CONFLICT");
            if (before.InventoryMethod == method && before.FiscalYearStartMonth == month) return;
            var last = await repo.LatestClosingToAsync(me.TenantId, me.CompanyId);
            if (last is { } l && !GlFiscalYear.IsYearEnd(l, before.FiscalYearStartMonth))
                throw new BusinessRuleException("OPTIONS_MID_YEAR",
                    $"Đã khóa sổ đến {l:dd/MM/yyyy}, giữa năm tài chính: chỉ đổi phương pháp hàng tồn kho / năm tài chính khi chưa khóa sổ kỳ nào hoặc ngay sau khi khóa sổ cuối năm.");
            await repo.SetOptionsAsync(me.TenantId, me.CompanyId, method, month, null, me.UserId);
            await audit.WriteAsync("SET_OPTIONS", "gl.Setting", me.CompanyId, new { before.InventoryMethod, before.FiscalYearStartMonth },
                new { InventoryMethod = method, FiscalYearStartMonth = month });
        });
        return await SettingAsync();
    }

    // ---------- chart of accounts ----------

    public async Task<IReadOnlyList<GlAccountDto>> AccountsAsync()
    {
        await EnsureAsync(Permissions.Finance.GlView);
        return await repo.AccountsAsync(me.TenantId, me.CompanyId);
    }

    public async Task<int> SeedChartAsync()
    {
        await EnsureAsync(Permissions.Finance.GlSetup);
        return await db.InTransactionAsync(async () =>
        {
            await repo.EnsureSettingAsync(me.TenantId, me.CompanyId);
            await repo.LockAsync(me.CompanyId);
            var n = await repo.SeedChartAsync(me.TenantId, me.CompanyId, me.UserId);
            await audit.WriteAsync("SEED_CHART", "gl.Account", null, null, new { Inserted = n, Regime = "TT99" });
            return n;
        });
    }

    [GeneratedRegex("^[0-9A-Za-z_.-]{3,20}$")]
    private static partial Regex CodePattern();

    public async Task<GlAccountDto> CreateAccountAsync(GlAccountInput input)
    {
        await EnsureAsync(Permissions.Finance.GlSetup);
        var code = input.Code?.Trim() ?? "";
        if (!CodePattern().IsMatch(code)) throw ValidationException.For("code", "Số hiệu tài khoản gồm 3–20 ký tự chữ, số, '.', '-', '_'.");
        var (name, nature) = ValidateAccount(input);
        var id = await db.InTransactionAsync(async () =>
        {
            await repo.EnsureSettingAsync(me.TenantId, me.CompanyId);
            await repo.LockAsync(me.CompanyId);
            if (await repo.AccountCodeExistsAsync(me.CompanyId, code)) throw new ConflictException($"Tài khoản {code} đã có.", "ACCOUNT_EXISTS");
            var parent = await repo.ParentCodeForAsync(me.CompanyId, code);
            if (parent is null && code.Length > 3)
                throw ValidationException.For("code", "Tài khoản chi tiết phải bắt đầu bằng số hiệu của một tài khoản đã có (VD 1121 thuộc 112).");
            if (parent is not null && await repo.ParentHasPostingsAsync(me.CompanyId, parent))
                throw new BusinessRuleException("PARENT_IN_USE",
                    $"Tài khoản {parent} đã có số phát sinh hoặc đang được gán định khoản: chuyển số liệu / gán sang tài khoản chi tiết trước khi mở tài khoản con.");
            var newId = await repo.InsertAccountAsync(me.TenantId, me.CompanyId, code, name, parent, nature, input.TrackPartner, input.TrackProject,
                Clean(input.Note, 500), me.UserId);
            await repo.RefreshPostableAsync(me.CompanyId);
            await audit.WriteAsync("CREATE", "gl.Account", newId, null, new { code, name, parent, nature });
            return newId;
        });
        return (await repo.AccountAsync(me.TenantId, me.CompanyId, id))!;
    }

    public async Task<GlAccountDto> UpdateAccountAsync(long id, GlAccountInput input)
    {
        await EnsureAsync(Permissions.Finance.GlSetup);
        var (name, nature) = ValidateAccount(input);
        var rv = Convert.TryFromBase64String(input.RowVersion ?? "", new byte[8], out _) ? Convert.FromBase64String(input.RowVersion!) : null;
        if (rv is null) throw ValidationException.For("rowVersion", "Thiếu phiên bản dữ liệu – tải lại trang.");
        await db.InTransactionAsync(async () =>
        {
            var before = await repo.AccountAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Tài khoản", id);
            if (!input.IsActive && before.IsActive && await repo.AccountMappedAsync(id))
                throw new BusinessRuleException("ACCOUNT_MAPPED", $"Tài khoản {before.Code} đang được dùng trong thiết lập định khoản: gán vai trò sang tài khoản khác trước.");
            if (await repo.UpdateAccountAsync(me.TenantId, me.CompanyId, id, name, nature, input.IsActive, input.TrackPartner, input.TrackProject,
                    Clean(input.Note, 500), rv, me.UserId) == 0)
                throw new ConflictException("Tài khoản vừa được người khác sửa – tải lại rồi thử lại.");
            await audit.WriteAsync("UPDATE", "gl.Account", id, new { before.Name, before.Nature, before.IsActive },
                new { name, nature, input.IsActive, input.TrackPartner, input.TrackProject });
        });
        return (await repo.AccountAsync(me.TenantId, me.CompanyId, id))!;
    }

    private static (string Name, string Nature) ValidateAccount(GlAccountInput input)
    {
        var name = input.Name?.Trim() ?? "";
        if (name.Length is < 2 or > 250) throw ValidationException.For("name", "Tên tài khoản 2–250 ký tự.");
        var nature = input.Nature ?? "";
        if (!GlNature.All.Contains(nature)) throw ValidationException.For("nature", "Tính chất số dư không hợp lệ.");
        return (name, nature);
    }

    // ---------- roles ----------

    public async Task<IReadOnlyList<GlRoleDto>> RolesAsync()
    {
        await EnsureAsync(Permissions.Finance.GlView);
        var map = await repo.RoleMapAsync(me.TenantId, me.CompanyId);
        return GlRoles.Every.Select(r => (map.TryGetValue(r.Code, out var a)
                    ? new GlRoleDto(r.Code, r.Label, r.DefaultAccount, a.Id, a.Code, a.Name, a.IsActive && a.IsPostable)
                    : new GlRoleDto(r.Code, r.Label, r.DefaultAccount, null, null, null, false))
                with { Group = GlRoles.ClosingCodes.Contains(r.Code) ? "CLOSING" : "POSTING" })
            .ToList();
    }

    public async Task<IReadOnlyList<GlRoleDto>> SetRolesAsync(IReadOnlyList<GlRoleInput>? input)
    {
        await EnsureAsync(Permissions.Finance.GlSetup);
        if (input is null || input.Count == 0) throw ValidationException.For("roles", "Chưa có vai trò nào.");
        if (input.Count > GlRoles.Every.Count) throw ValidationException.For("roles", "Quá nhiều dòng.");
        var accounts = (await repo.AccountsAsync(me.TenantId, me.CompanyId)).ToDictionary(a => a.Id);
        for (var i = 0; i < input.Count; i++)
        {
            if (!GlRoles.Codes.Contains(input[i].RoleCode)) throw ValidationException.For($"roles[{i}].roleCode", "Vai trò không hợp lệ.");
            if (!accounts.TryGetValue(input[i].AccountId, out var a)) throw ValidationException.For($"roles[{i}].accountId", "Tài khoản không tồn tại.");
            if (!a.IsActive || !a.IsPostable)
                throw ValidationException.For($"roles[{i}].accountId", $"Tài khoản {a.Code} là tài khoản tổng hợp hoặc đã ngừng dùng – chọn tài khoản chi tiết.");
        }
        if (input.Select(r => r.RoleCode).Distinct().Count() != input.Count) throw ValidationException.For("roles", "Mỗi vai trò chỉ một dòng.");
        await db.InTransactionAsync(async () =>
        {
            await repo.EnsureSettingAsync(me.TenantId, me.CompanyId);
            await repo.LockAsync(me.CompanyId);
            var before = await repo.RoleMapAsync(me.TenantId, me.CompanyId);
            foreach (var r in input) await repo.SetRoleAsync(me.TenantId, me.CompanyId, r.RoleCode, r.AccountId, me.UserId);
            await audit.WriteAsync("SET_ROLES", "gl.AccountRole", null, before.ToDictionary(k => k.Key, v => v.Value.Code),
                input.ToDictionary(r => r.RoleCode, r => accounts[r.AccountId].Code));
        });
        return await RolesAsync();
    }

    // ---------- posting ----------

    private sealed record Plan(List<GlDraft> Drafts, List<GlIssue> Issues, int ClosedSkipped);

    private static bool InClosed(DateOnly d, IReadOnlyList<GlPeriod> closed) => closed.Any(p => d >= p.StartDate && d <= p.EndDate);

    private static GlIssue ClosedIssue(GlDraft d) =>
        new(d.SourceType!, d.SourceId!.Value, d.SourceKey!, d.SourceNo, d.EntryDate, GlIssueCode.PeriodClosed,
            $"Ngày {d.EntryDate:dd/MM/yyyy} thuộc kỳ kế toán đã khóa sổ – mở lại kỳ hoặc hạch toán điều chỉnh thủ công.");

    /// <summary>Entries the documents call for now (not yet posted), with their problems. Reads only.</summary>
    private async Task<Plan> PlanAsync(DateOnly start, IReadOnlyDictionary<string, GlAccountRef> roles, bool allowClosed, bool includePendingReversals)
    {
        var rows = await repo.SourceLinesAsync(me.TenantId, me.CompanyId, start);
        var fx = rows.Any(r => r.CurrencyId is not null) ? await FxRatesAsync() : null;
        var (drafts, issues) = GlPostingRules.Build(rows, roles, fx);
        var closed = allowClosed ? [] : await repo.ClosedPeriodsAsync(me.TenantId, me.CompanyId);
        var skipped = 0;
        var ok = new List<GlDraft>();
        foreach (var d in drafts)
            if (InClosed(d.EntryDate, closed)) { issues.Add(ClosedIssue(d)); skipped++; }
            else ok.Add(d);
        if (includePendingReversals)
        {
            // Preview only: documents posted in this plan and cancelled already will be reversed in the same run.
            var cancelled = (await repo.CancelledAsync(me.TenantId, me.CompanyId)).ToDictionary(c => (c.SourceType, c.SourceId), c => c.CancelDate);
            var rev = ok.Where(d => cancelled.ContainsKey((d.SourceType!, d.SourceId!.Value)))
                .Select(d => GlPostingRules.Reverse(new GlReversible(0, d.SourceType!, d.SourceId!.Value, d.SourceKey!, d.EntryDate, d.SourceNo, d.Description,
                    cancelled[(d.SourceType!, d.SourceId!.Value)]), d.Lines)).ToList();
            foreach (var r in rev)
                if (InClosed(r.EntryDate, closed)) { issues.Add(ClosedIssue(r)); skipped++; }
                else ok.Add(r);
            ok.AddRange(await ReversalsAsync(closed, issues, s => skipped += s));
        }
        return new Plan(ok, issues, skipped);
    }

    private async Task<List<GlDraft>> ReversalsAsync(IReadOnlyList<GlPeriod> closed, List<GlIssue> issues, Action<int> skipped)
    {
        var rev = await repo.ReversiblesAsync(me.TenantId, me.CompanyId);
        if (rev.Count == 0) return [];
        var lines = await repo.EntryLinesAsync(rev.Select(r => r.EntryId).ToList());
        var list = new List<GlDraft>();
        foreach (var r in rev)
        {
            var d = GlPostingRules.Reverse(r, lines[r.EntryId]);
            if (InClosed(d.EntryDate, closed)) { issues.Add(ClosedIssue(d)); skipped(1); }
            else list.Add(d);
        }
        return list;
    }

    private async Task<(IReadOnlyDictionary<string, GlAccountRef> Roles, GlSettingDto Setting)> ReadyAsync()
    {
        var setting = await repo.SettingAsync(me.TenantId, me.CompanyId) ?? throw new BusinessRuleException("GL_NOT_SET_UP", "Chưa thiết lập sổ cái.");
        var roles = await repo.RoleMapAsync(me.TenantId, me.CompanyId);
        var missing = GlRoles.All.Where(r => !roles.TryGetValue(r.Code, out var a) || !a.IsActive || !a.IsPostable).Select(r => r.Label).ToList();
        if (missing.Count > 0)
            throw new BusinessRuleException("ROLES_INCOMPLETE", $"Chưa gán tài khoản chi tiết cho {missing.Count} vai trò định khoản: {string.Join("; ", missing.Take(5))}"
                                                                + (missing.Count > 5 ? "…" : "."));
        return (roles, setting);
    }

    /// <summary>What enabling from <paramref name="start"/> would post (all history from that date), with issues and the reconciliation after it.</summary>
    public async Task<GlPreview> PreviewAsync(DateOnly? start)
    {
        await EnsureAsync(Permissions.Finance.GlSetup);
        var (roles, setting) = await ReadyAsync();
        var from = setting.Enabled ? setting.StartDate!.Value : start ?? throw ValidationException.For("startDate", "Chọn ngày bắt đầu ghi sổ.");
        ValidateStart(from);
        var plan = await PlanAsync(from, roles, allowClosed: !setting.Enabled, includePendingReversals: true);
        var accounts = (await repo.AccountsAsync(me.TenantId, me.CompanyId)).ToDictionary(a => a.Id);
        var sources = plan.Drafts.GroupBy(d => d.SourceType!)
            .Select(g => new GlSourceSummary(g.Key, GlSource.Labels.GetValueOrDefault(g.Key, g.Key), g.Count(), g.Sum(d => d.Total)))
            .OrderBy(s => s.SourceType).ToList();
        var totals = plan.Drafts.SelectMany(d => d.Lines).GroupBy(l => l.AccountId)
            .Select(g => new GlAccountTotal(accounts[g.Key].Code, accounts[g.Key].Name, g.Sum(l => l.Debit), g.Sum(l => l.Credit)))
            .OrderBy(a => a.AccountCode, StringComparer.Ordinal).ToList();
        var recon = await ReconcileAsync(roles, plan.Drafts, from);
        return new GlPreview(from, plan.Drafts.Count(d => d.Kind == GlKind.Auto), plan.Drafts.Count(d => d.Kind == GlKind.Reversal), plan.Drafts.Sum(d => d.Total),
            sources, totals, plan.Issues.Count, plan.Issues.OrderBy(i => i.EntryDate).Take(200).ToList(), recon, plan.ClosedSkipped);
    }

    private static void ValidateStart(DateOnly start)
    {
        if (start.Year < 2000 || start.Year > 2100) throw ValidationException.For("startDate", "Ngày bắt đầu không hợp lệ.");
    }

    /// <summary>
    /// Enables automatic posting from <paramref name="start"/> and posts the whole history from that date at once (into closed periods too, with each
    /// document's own date – this is the approved re-posting). The start date is fixed once automatic entries exist.
    /// </summary>
    public async Task<GlRunDto> EnableAsync(DateOnly? start, bool confirm)
    {
        await EnsureAsync(Permissions.Finance.GlSetup);
        if (!confirm) throw ValidationException.For("confirm", "Xác nhận đã xem trước và đối chiếu trước khi định khoản toàn bộ lịch sử.");
        var (_, setting) = await ReadyAsync();
        if (setting.Enabled) throw new BusinessRuleException("GL_ALREADY_ENABLED", "Định khoản tự động đang bật.");
        var hasAuto = await repo.HasAutoEntriesAsync(me.CompanyId);
        var from = hasAuto ? setting.StartDate!.Value : start ?? throw ValidationException.For("startDate", "Chọn ngày bắt đầu ghi sổ.");
        ValidateStart(from);
        await db.InTransactionAsync(async () =>
        {
            await repo.EnsureSettingAsync(me.TenantId, me.CompanyId);
            await repo.LockAsync(me.CompanyId);
            await repo.SetEnabledAsync(me.TenantId, me.CompanyId, true, from, me.UserId);
            await audit.WriteAsync("ENABLE", "gl.Setting", me.CompanyId, new { setting.Enabled, setting.StartDate }, new { Enabled = true, StartDate = from });
        });
        return await RunAsync(hasAuto ? ModeManual : ModeHistory, from);
    }

    public async Task DisableAsync()
    {
        await EnsureAsync(Permissions.Finance.GlSetup);
        await db.InTransactionAsync(async () =>
        {
            await repo.EnsureSettingAsync(me.TenantId, me.CompanyId);
            await repo.LockAsync(me.CompanyId);
            await repo.SetEnabledAsync(me.TenantId, me.CompanyId, false, null, me.UserId);
            await audit.WriteAsync("DISABLE", "gl.Setting", me.CompanyId, new { Enabled = true }, new { Enabled = false });
        });
    }

    /// <summary>Posts what is due now (user-triggered).</summary>
    public async Task<GlRunDto> RunNowAsync()
    {
        await EnsureAsync(Permissions.Finance.GlManage);
        var setting = (await repo.SettingAsync(me.TenantId, me.CompanyId))!;
        if (!setting.Enabled) throw new BusinessRuleException("GL_DISABLED", "Định khoản tự động chưa bật.");
        return await RunAsync(ModeManual, setting.StartDate!.Value);
    }

    /// <summary>Scheduled posting under the system identity of the company (BackgroundJobs.GlPostingScheduler).</summary>
    public async Task<GlRunDto?> RunScheduledAsync()
    {
        if (!system.Active || system.UserId != 0 || system.TenantId != me.TenantId) throw new ForbiddenException("Chỉ tác vụ hệ thống được chạy định khoản theo lịch.");
        var setting = await repo.SettingAsync(me.TenantId, me.CompanyId);
        if (setting is not { Enabled: true, StartDate: not null }) return null;
        return await RunAsync(ModeAuto, setting.StartDate.Value);
    }

    private async Task<GlRunDto> RunAsync(string mode, DateOnly start)
    {
        var (roles, _) = await ReadyAsync();
        var runId = await repo.StartRunAsync(me.TenantId, me.CompanyId, mode, me.UserId);
        var startedAt = clock.UtcNow;
        var posted = 0;
        var total = 0m;
        try
        {
            var allowClosed = mode == ModeHistory;
            var plan = await PlanAsync(start, roles, allowClosed, includePendingReversals: false);
            (posted, total) = await InsertAsync(plan.Drafts, runId);
            // Second pass: documents cancelled after posting (including those posted a moment ago) get their reversal.
            var closed = allowClosed ? [] : await repo.ClosedPeriodsAsync(me.TenantId, me.CompanyId);
            var reversals = await ReversalsAsync(closed, plan.Issues, _ => { });
            var (rp, rt) = await InsertAsync(reversals, runId);
            posted += rp;
            total += rt;
            await db.InTransactionAsync(async () =>
            {
                await repo.UpsertIssuesAsync(me.TenantId, me.CompanyId, runId, plan.Issues, startedAt);
                await repo.TouchRunAsync(me.CompanyId);
            });
            await repo.FinishRunAsync(runId, "DONE", posted, plan.Issues.Count, total, null);
            if (mode != ModeAuto || posted > 0)
                await audit.WriteAsync("POST_RUN", "gl.PostingRun", runId, null, new { mode, start, posted, issues = plan.Issues.Count, total });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await repo.FinishRunAsync(runId, "FAILED", posted, 0, total, ex is AppException ? ex.Message : "Lỗi khi ghi sổ – xem nhật ký hệ thống.");
            throw;
        }
        return (await repo.RunsAsync(me.TenantId, me.CompanyId, 20)).First(r => r.Id == runId);
    }

    private async Task<(int Posted, decimal Total)> InsertAsync(IReadOnlyList<GlDraft> drafts, long runId)
    {
        var posted = 0;
        var total = 0m;
        foreach (var chunk in drafts.Chunk(BatchSize))
            await db.InTransactionAsync(async () =>
            {
                await repo.LockAsync(me.CompanyId);
                foreach (var d in chunk)
                {
                    // Re-checked under the company lock: a parallel run or an earlier batch may have posted it.
                    if (await repo.EntryExistsAsync(me.CompanyId, d.SourceType!, d.SourceId!.Value, d.SourceKey!)) continue;
                    if (d.ReversesId is { } rid && await repo.IsReversedAsync(rid)) continue;
                    await repo.InsertEntryAsync(me.TenantId, me.CompanyId, d, runId, me.UserId);
                    posted++;
                    total += d.Total;
                }
            });
        return (posted, total);
    }

    public async Task<IReadOnlyList<GlRunDto>> RunsAsync()
    {
        await EnsureAsync(Permissions.Finance.GlView);
        return await repo.RunsAsync(me.TenantId, me.CompanyId, 50);
    }

    public async Task<PagedResult<GlIssueDto>> IssuesAsync(ListQuery q)
    {
        await EnsureAsync(Permissions.Finance.GlView);
        return await repo.IssuesAsync(me.TenantId, me.CompanyId, q);
    }

    // ---------- reconciliation ----------

    public async Task<IReadOnlyList<GlReconItem>> ReconciliationAsync()
    {
        await EnsureAsync(Permissions.Finance.GlView);
        var setting = await repo.SettingAsync(me.TenantId, me.CompanyId);
        return await ReconcileAsync(await repo.RoleMapAsync(me.TenantId, me.CompanyId), [], setting?.StartDate);
    }

    /// <summary>Control accounts against their sub-ledgers (all time), optionally including entries not posted yet (preview).</summary>
    private async Task<IReadOnlyList<GlReconItem>> ReconcileAsync(IReadOnlyDictionary<string, GlAccountRef> roles, IReadOnlyList<GlDraft> extra,
        DateOnly? start)
    {
        var rows = (await repo.BalancesAsync(me.TenantId, me.CompanyId)).ToList();
        rows.AddRange(extra.SelectMany(d => d.Lines).Select(l => new GlBalanceRow(l.AccountId, l.BankAccountId, l.Debit, l.Credit, l.FxAmount ?? 0)));
        var sub = await repo.SubledgerAsync(me.TenantId, me.CompanyId);
        HashSet<long> Accounts(params string[] r) => r.Where(roles.ContainsKey).Select(x => roles[x].Id).ToHashSet();
        decimal Net(HashSet<long> ids, long? bank = null) =>
            rows.Where(r => ids.Contains(r.AccountId) && (bank is null || r.BankAccountId == bank)).Sum(r => r.Debit - r.Credit);
        var money = Accounts(GlRoles.Cash, GlRoles.CashFx, GlRoles.Bank, GlRoles.BankFx);
        var items = new List<GlReconItem>();
        static List<GlReconPart> Parts(params (string Label, decimal Amount)[] p) =>
            p.Where(x => x.Amount != 0).Select(x => new GlReconPart(x.Label, x.Amount)).ToList();
        var bankParts = start is { } st ? (await repo.BankPartsAsync(me.TenantId, me.CompanyId, st)).ToDictionary(x => x.BankAccountId) : [];
        foreach (var b in sub.Banks)
        {
            var bp = bankParts.GetValueOrDefault(b.BankAccountId);
            if (b.Foreign)
            {
                // V057: a foreign-currency account is compared in its own currency (the ledger keeps the original amount of every automatic line);
                // its VND value is original amount × booking rate, revalued at each period-end closing.
                var fxLedger = rows.Where(r => money.Contains(r.AccountId) && r.BankAccountId == b.BankAccountId).Sum(r => r.FxAmount);
                items.Add(new GlReconItem("BANK:" + b.BankAccountId, (b.AccountType == "CASH" ? "Quỹ " : "Tài khoản ") + b.AccountCode + " (nguyên tệ)", b.Balance,
                    fxLedger,
                    $"Tài khoản ngoại tệ – đối chiếu theo nguyên tệ; số tiền VND trên sổ cái là {Net(money, b.BankAccountId):N0} (theo tỷ giá ghi sổ, đánh giá lại khi kết chuyển "
                    + "cuối kỳ). Số dư đầu và giao dịch trước ngày bắt đầu ghi sổ cần bút toán số dư đầu kỳ quy đổi VND.")
                {
                    Explained = Parts(
                        ("Số dư đầu khai báo trên tài khoản", -b.OpeningBalance),
                        ("Giao dịch trước ngày bắt đầu ghi sổ", -(bp?.BeforeStart ?? 0)),
                        ("Nguyên tệ của bút toán số dư đầu kỳ / thủ công vào tài khoản này", bp?.ManualFx ?? 0)),
                });
                continue;
            }
            items.Add(new GlReconItem("BANK:" + b.BankAccountId, (b.AccountType == "CASH" ? "Quỹ " : "Tài khoản ") + b.AccountCode, b.Balance,
                Net(money, b.BankAccountId),
                $"Sổ tiền gồm số dư đầu {b.OpeningBalance:N0} ngày {b.OpeningDate:dd/MM/yyyy} và mọi giao dịch: nhập bút toán số dư đầu kỳ cho phần trước ngày bắt đầu ghi sổ.")
            {
                Explained = Parts(
                    ("Số dư đầu khai báo trên tài khoản", -b.OpeningBalance),
                    ("Giao dịch trước ngày bắt đầu ghi sổ", -(bp?.BeforeStart ?? 0)),
                    ("Bút toán số dư đầu kỳ / thủ công đã ghi vào tài khoản này", bp?.ManualEntries ?? 0)),
            });
        }
        var d = await repo.DebtPartsAsync(me.TenantId, me.CompanyId);
        items.Add(new GlReconItem("AR", $"Phải thu khách hàng ({roles.GetValueOrDefault(GlRoles.Ar)?.Code})", sub.OpenReceivables, Net(Accounts(GlRoles.Ar)),
            "Sổ công nợ chỉ gồm các khoản đang mở; sổ cái còn gồm các khoản dưới đây. Phần chưa giải thích thường là chứng từ trước ngày bắt đầu ghi sổ "
            + "(cần bút toán số dư đầu kỳ theo khách hàng).")
        {
            Explained = Parts(
                ("Tiền giữ lại bảo hành đã xác nhận, chưa đến hạn thu", d.ArRetention - d.ArRetentionReleased),
                ("Tạm ứng của chủ đầu tư: đã thu hồi qua hồ sơ thanh toán trừ khoản đề nghị tạm ứng", d.ArAdvanceRecovered - d.ArAdvance),
                ("Thuế GTGT của hồ sơ thanh toán đã xác nhận nhưng chưa xuất hóa đơn", -(d.ArClaimVat - d.ArInvoicedContractVat)),
                ("Tiền khách đã trả chưa phân bổ vào công nợ", -d.ArUnallocated),
                ("Công nợ phải thu lập tay (kế toán tự hạch toán)", -d.ArOther)),
        });
        items.Add(new GlReconItem("AP", $"Phải trả người bán ({roles.GetValueOrDefault(GlRoles.Ap)?.Code})", sub.OpenPayables, -Net(Accounts(GlRoles.Ap)),
            "Sổ công nợ chỉ gồm các khoản đang mở; sổ cái còn gồm các khoản dưới đây. Phần chưa giải thích thường là chứng từ trước ngày bắt đầu ghi sổ "
            + "(cần bút toán số dư đầu kỳ theo nhà cung cấp).")
        {
            Explained = Parts(
                ("Tiền giữ lại bảo hành của thầu phụ, chưa đến hạn trả", d.ApRetention - d.ApRetentionReleased),
                ("Tạm ứng nhà cung cấp: đã thu hồi qua hồ sơ thanh toán trừ khoản đề nghị tạm ứng", d.ApAdvanceRecovered - d.ApAdvance),
                ("Công nợ phải trả lập tay (kế toán tự hạch toán)", -d.ApOther)),
        });
        // Like the bank accounts: the stock ledger counts every document from the first one, the ledger only what was posted since the start date.
        var stockAccounts = Accounts(GlRoles.Material);
        var sp = start is { } ss ? await repo.StockPartsAsync(me.TenantId, me.CompanyId, ss, stockAccounts) : null;
        var previewed = extra.Where(x => x.SourceType == GlSource.StockDoc && x.SourceId is not null).Select(x => x.SourceId!.Value).ToHashSet();
        items.Add(new GlReconItem("STOCK", $"Vật tư tồn kho ({roles.GetValueOrDefault(GlRoles.Material)?.Code})", sub.StockValue, Net(stockAccounts),
            "Sổ kho tính từ phiếu đầu tiên; phần trước ngày bắt đầu ghi sổ cần bút toán số dư đầu kỳ (Sổ cái → Số dư đầu kỳ gợi ý giá trị tồn kho).")
        {
            Explained = sp is null ? [] : Parts(
                ("Phiếu kho trước ngày bắt đầu ghi sổ", -sp.BeforeStart),
                ("Bút toán số dư đầu kỳ / thủ công đã ghi vào tài khoản vật tư", sp.ManualEntries),
                ("Phiếu kho đã ghi sổ kho chưa có bút toán (chưa chạy định khoản hoặc không quy đổi được – xem Vấn đề định khoản)",
                    -sp.Pending.Where(x => !previewed.Contains(x.Key)).Sum(x => x.Value)),
                ("Chênh lệch làm tròn giá trị chuyển kho (chuyển kho không định khoản)", -sp.Transfers)),
        });
        items.Add(new GlReconItem("WIP", "Chi phí dự án (sổ chi phí dự án ↔ tài khoản dở dang)", sub.ProjectCost,
            Net(Accounts(GlRoles.WipMaterial, GlRoles.WipLabor, GlRoles.WipMachine, GlRoles.WipSubcontract, GlRoles.WipOther)),
            "Chênh lệch gồm khấu trừ trong hồ sơ thanh toán thầu phụ và bút toán kết chuyển giá vốn (632) do kế toán lập."));
        items.Add(new GlReconItem("REVENUE", $"Doanh thu dự án ({roles.GetValueOrDefault(GlRoles.Revenue)?.Code})", sub.ProjectRevenue, -Net(Accounts(GlRoles.Revenue)),
            "Chênh lệch gồm khấu trừ trong hồ sơ thanh toán của chủ đầu tư và bút toán kết chuyển cuối kỳ."));
        return items;
    }

    // ---------- opening & manual entries ----------

    public async Task<GlOpeningSuggestion> OpeningSuggestionAsync()
    {
        await EnsureAsync(Permissions.Finance.GlManage);
        var setting = (await repo.SettingAsync(me.TenantId, me.CompanyId))!;
        var start = setting.StartDate ?? await repo.EarliestDocumentDateAsync(me.TenantId, me.CompanyId) ?? clock.Today;
        var asOf = start.AddDays(-1);
        var roles = await repo.RoleMapAsync(me.TenantId, me.CompanyId);
        var (banks, stock) = await repo.BalancesAtAsync(me.TenantId, me.CompanyId, asOf);
        var lines = new List<GlLineInput>();
        foreach (var b in banks.Where(b => !b.Foreign && b.Balance != 0))
            if (roles.TryGetValue(b.AccountType == "CASH" ? GlRoles.Cash : GlRoles.Bank, out var acc))
                lines.Add(new GlLineInput(acc.Id, b.Balance > 0 ? b.Balance : 0, b.Balance < 0 ? -b.Balance : 0, null, null, b.BankAccountId,
                    $"Số dư {b.AccountCode} đến {asOf:dd/MM/yyyy}"));
        // V057: a foreign-currency account at the rate of that day (when entered), keeping its original amount.
        var skippedFx = new List<string>();
        if (banks.Any(b => b.Foreign && b.Balance != 0))
        {
            var fx = await FxRatesAsync();
            foreach (var b in banks.Where(b => b.Foreign && b.Balance != 0))
            {
                if (fx.Rate(b.CurrencyId, asOf) is not { } rate || !roles.TryGetValue(b.AccountType == "CASH" ? GlRoles.CashFx : GlRoles.BankFx, out var acc))
                {
                    skippedFx.Add(b.AccountCode);
                    continue;
                }
                var vnd = GlFxRates.Vnd(b.Balance, rate);
                if (vnd == 0) continue;
                lines.Add(new GlLineInput(acc.Id, vnd > 0 ? vnd : 0, vnd < 0 ? -vnd : 0, null, null, b.BankAccountId,
                    $"Số dư {b.AccountCode} đến {asOf:dd/MM/yyyy}: {b.Balance:N2} {fx.Code(b.CurrencyId)} × {rate:N2}", fx.Code(b.CurrencyId), Math.Abs(b.Balance)));
            }
        }
        if (stock != 0 && roles.TryGetValue(GlRoles.Material, out var mat))
            lines.Add(new GlLineInput(mat.Id, stock > 0 ? stock : 0, stock < 0 ? -stock : 0, Description: $"Giá trị tồn kho đến {asOf:dd/MM/yyyy}"));
        var net = lines.Sum(l => l.Debit - l.Credit);
        if (net != 0 && roles.TryGetValue(GlRoles.OpeningOffset, out var off))
            lines.Add(new GlLineInput(off.Id, net < 0 ? -net : 0, net > 0 ? net : 0, Description: "Đối ứng tạm – kế toán thay bằng số dư thật của các tài khoản nguồn vốn, công nợ"));
        return new GlOpeningSuggestion(asOf, lines,
            "Gợi ý chỉ gồm tiền (theo sổ tiền) và tồn kho (theo sổ kho) đến hết ngày trước ngày bắt đầu ghi sổ. Công nợ, tài sản cố định, vốn, lợi nhuận… "
            + "kế toán nhập theo bảng cân đối số phát sinh của hệ thống kế toán cũ. Tài khoản ngoại tệ quy đổi theo tỷ giá ngày đó"
            + (skippedFx.Count > 0 ? $" – chưa gợi ý {string.Join(", ", skippedFx)} (chưa có tỷ giá trong {GlFxRates.MaxAgeDays} ngày hoặc chưa gán tài khoản ngoại tệ)." : "."));
    }

    public async Task<GlEntryDetail> CreateEntryAsync(GlEntryInput input)
    {
        await EnsureAsync(Permissions.Finance.GlManage);
        var kind = input.Kind ?? GlKind.Manual;
        if (kind is not (GlKind.Manual or GlKind.Opening)) throw ValidationException.For("kind", "Chỉ lập bút toán thủ công hoặc số dư đầu kỳ.");
        var description = Clean(input.Description, 500) ?? throw ValidationException.For("description", "Nhập diễn giải.");
        var setting = (await repo.SettingAsync(me.TenantId, me.CompanyId))!;
        DateOnly date;
        if (kind == GlKind.Opening)
        {
            if (setting.StartDate is null) throw new BusinessRuleException("GL_NO_START", "Chọn ngày bắt đầu ghi sổ (xem trước định khoản) trước khi nhập số dư đầu kỳ.");
            date = setting.StartDate.Value.AddDays(-1);
        }
        else date = input.EntryDate ?? throw ValidationException.For("entryDate", "Chọn ngày hạch toán.");
        if (date.Year < 2000 || date > clock.Today.AddYears(1)) throw ValidationException.For("entryDate", "Ngày hạch toán không hợp lệ.");
        var lines = await ValidateLinesAsync(input.Lines);
        var id = await db.InTransactionAsync(async () =>
        {
            await repo.EnsureSettingAsync(me.TenantId, me.CompanyId);
            await repo.LockAsync(me.CompanyId);
            if (kind == GlKind.Manual && InClosed(date, await repo.ClosedPeriodsAsync(me.TenantId, me.CompanyId)))
                throw new BusinessRuleException("PERIOD_CLOSED", $"Ngày {date:dd/MM/yyyy} thuộc kỳ kế toán đã khóa sổ.");
            var (newId, no) = await repo.InsertEntryAsync(me.TenantId, me.CompanyId,
                new GlDraft(null, null, null, date, null, description, kind, null, lines), null, me.UserId);
            await audit.WriteAsync("CREATE", "gl.JournalEntry", newId, null,
                new { no, kind, date, total = lines.Sum(l => l.Debit), lines = lines.Select(l => new { l.AccountCode, l.Debit, l.Credit, l.CurrencyId, l.FxAmount }) });
            return newId;
        });
        return await EntryAsync(id);
    }

    private async Task<List<GlDraftLine>> ValidateLinesAsync(IReadOnlyList<GlLineInput>? input)
    {
        if (input is null || input.Count < 2) throw ValidationException.For("lines", "Bút toán cần ít nhất 2 dòng (Nợ và Có).");
        if (input.Count > 200) throw ValidationException.For("lines", "Tối đa 200 dòng.");
        var accounts = (await repo.AccountsAsync(me.TenantId, me.CompanyId)).ToDictionary(a => a.Id);
        var currencies = input.Any(l => !string.IsNullOrWhiteSpace(l.CurrencyCode)) ? await repo.CurrenciesAsync(me.CompanyId) : [];
        var lines = new List<GlDraftLine>();
        for (var i = 0; i < input.Count; i++)
        {
            var l = input[i];
            string F(string f) => $"lines[{i}].{f}";
            if (!accounts.TryGetValue(l.AccountId, out var a)) throw ValidationException.For(F("accountId"), "Chọn tài khoản.");
            if (!a.IsPostable || !a.IsActive) throw ValidationException.For(F("accountId"), $"Tài khoản {a.Code} là tài khoản tổng hợp hoặc đã ngừng dùng.");
            if (l.Debit < 0 || l.Credit < 0 || (l.Debit > 0) == (l.Credit > 0))
                throw ValidationException.For(F("debit"), "Mỗi dòng ghi một bên Nợ hoặc Có, số tiền > 0.");
            if (decimal.Round(l.Debit, 0) != l.Debit || decimal.Round(l.Credit, 0) != l.Credit || l.Debit + l.Credit > 999_999_999_999_999m)
                throw ValidationException.For(F("debit"), "Số tiền là số đồng nguyên, tối đa 15 chữ số.");
            if (l.PartnerId is { } p && !await repo.PartnerOkAsync(me.TenantId, p)) throw ValidationException.For(F("partnerId"), "Đối tượng không tồn tại.");
            if (l.ProjectId is { } pj && !await repo.ProjectOkAsync(me.TenantId, me.CompanyId, pj)) throw ValidationException.For(F("projectId"), "Dự án không tồn tại.");
            if (l.BankAccountId is { } b && !await repo.BankAccountOkAsync(me.TenantId, me.CompanyId, b))
                throw ValidationException.For(F("bankAccountId"), "Tài khoản tiền không tồn tại.");
            long? currencyId = null;
            decimal? fxAmount = null;
            if (!string.IsNullOrWhiteSpace(l.CurrencyCode))
            {
                var cur = currencies.FirstOrDefault(c => c.Code.Equals(l.CurrencyCode.Trim(), StringComparison.OrdinalIgnoreCase))
                          ?? throw ValidationException.For(F("currencyCode"), "Loại tiền không hợp lệ.");
                if (cur.IsBase) throw ValidationException.For(F("currencyCode"), "Dòng bằng đồng tiền hạch toán không ghi nguyên tệ.");
                if (l.FxAmount is not { } fa || fa <= 0 || decimal.Round(fa, 4) != fa || fa > 999_999_999_999_999m)
                    throw ValidationException.For(F("fxAmount"), "Nhập số nguyên tệ dương (tối đa 4 chữ số thập phân), cùng bên Nợ/Có với số tiền VND.");
                currencyId = cur.Id;
                fxAmount = l.Debit > 0 ? fa : -fa;
            }
            else if (l.FxAmount is not null) throw ValidationException.For(F("currencyCode"), "Chọn loại ngoại tệ của số nguyên tệ.");
            lines.Add(new GlDraftLine(a.Id, a.Code, l.Debit, l.Credit, l.PartnerId, l.ProjectId, l.BankAccountId, Clean(l.Description, 500), currencyId, fxAmount));
        }
        if (lines.Sum(l => l.Debit) != lines.Sum(l => l.Credit))
            throw ValidationException.For("lines", $"Tổng Nợ {lines.Sum(l => l.Debit):N0} khác tổng Có {lines.Sum(l => l.Credit):N0}.");
        return lines;
    }

    /// <summary>Cancels a manual / opening entry by a reversal (entries are never edited or deleted). Automatic entries follow their document.</summary>
    public async Task<GlEntryDetail> ReverseEntryAsync(long id, GlReverseInput input)
    {
        await EnsureAsync(Permissions.Finance.GlManage);
        var reason = Clean(input.Reason, 400) ?? throw ValidationException.For("reason", "Nhập lý do hủy.");
        var rid = await db.InTransactionAsync(async () =>
        {
            await repo.LockAsync(me.CompanyId);
            var s = await repo.EntryStateAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Bút toán", id);
            if (s.Kind == GlKind.Closing)
                throw new BusinessRuleException("ENTRY_CLOSING", "Bút toán kết chuyển chỉ hủy cùng cả lần kết chuyển (màn hình Kết chuyển cuối kỳ).");
            if (s.Kind is not (GlKind.Manual or GlKind.Opening))
                throw new BusinessRuleException("ENTRY_AUTO", "Bút toán tự động chỉ thay đổi theo chứng từ gốc (hủy chứng từ sẽ tự sinh bút toán đảo).");
            if (s.Reversed) throw new BusinessRuleException("ENTRY_REVERSED", "Bút toán đã được hủy.");
            var date = input.Date ?? (s.Kind == GlKind.Opening ? s.EntryDate : clock.Today);
            if (date < s.EntryDate) throw ValidationException.For("date", "Ngày hủy không trước ngày bút toán.");
            if (InClosed(date, await repo.ClosedPeriodsAsync(me.TenantId, me.CompanyId)))
                throw new BusinessRuleException("PERIOD_CLOSED", $"Ngày {date:dd/MM/yyyy} thuộc kỳ kế toán đã khóa sổ.");
            var original = (await repo.EntryAsync(me.TenantId, me.CompanyId, id))!;
            var lines = (await repo.EntryLinesAsync([id]))[id].Select(l => l.Swapped()).ToList();
            var (newId, no) = await repo.InsertEntryAsync(me.TenantId, me.CompanyId,
                new GlDraft(null, null, null, date, original.EntryNo, GlPostingRules.Clip($"Hủy {original.EntryNo}: {reason}", 500), GlKind.Reversal, id, lines),
                null, me.UserId);
            await audit.WriteAsync("REVERSE", "gl.JournalEntry", id, new { original.EntryNo }, new { reversal = no, reason });
            return newId;
        });
        return await EntryAsync(rid);
    }

    // ---------- books ----------

    public async Task<PagedResult<GlEntryListItem>> EntriesAsync(GlEntryQuery q)
    {
        await EnsureAsync(Permissions.Finance.GlView);
        if (q.Kind is not null && !GlKind.All.Contains(q.Kind)) throw ValidationException.For("kind", "Loại bút toán không hợp lệ.");
        if (q.SourceType is not null && !GlSource.Labels.ContainsKey(q.SourceType)) throw ValidationException.For("sourceType", "Nguồn không hợp lệ.");
        if (q.From is { } f && q.To is { } t && t < f) throw ValidationException.For("to", "Đến ngày phải sau từ ngày.");
        return await repo.EntriesAsync(me.TenantId, me.CompanyId, q);
    }

    public async Task<GlEntryDetail> EntryAsync(long id)
    {
        await EnsureAsync(Permissions.Finance.GlView);
        var e = await repo.EntryAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Bút toán", id);
        return e with
        {
            CanReverse = e.Kind is GlKind.Manual or GlKind.Opening && e.ReversedById is null && await authz.HasPermissionAsync(Permissions.Finance.GlManage),
        };
    }

    public async Task<GlTrialBalance> TrialBalanceAsync(DateOnly from, DateOnly to)
    {
        await EnsureAsync(Permissions.Finance.GlView);
        CheckRange(from, to);
        var accounts = await repo.AccountsAsync(me.TenantId, me.CompanyId);
        var sums = await repo.SumsAsync(me.TenantId, me.CompanyId, from, to);
        return GlReports.TrialBalance(from, to, accounts, sums);
    }

    public async Task<GlAccountLedger> AccountLedgerAsync(long accountId, DateOnly from, DateOnly to, long? partnerId, long? projectId)
    {
        await EnsureAsync(Permissions.Finance.GlView);
        CheckRange(from, to);
        var a = await repo.AccountAsync(me.TenantId, me.CompanyId, accountId) ?? throw new NotFoundException("Tài khoản", accountId);
        var (opening, rows, truncated) = await repo.LedgerAsync(me.TenantId, me.CompanyId, a.Code, from, to, partnerId, projectId, MaxLedgerRows);
        var (debit, credit) = await repo.PeriodTotalsAsync(me.TenantId, me.CompanyId, a.Code, from, to, partnerId, projectId);
        var balance = opening;
        var withBalance = rows.Select(r => r with { Balance = balance += r.Debit - r.Credit }).ToList();
        return new GlAccountLedger(a.Code, a.Name, from, to, opening, debit, credit, opening + debit - credit, withBalance, truncated);
    }

    private static void CheckRange(DateOnly from, DateOnly to)
    {
        if (to < from) throw ValidationException.For("to", "Đến ngày phải sau từ ngày.");
        if (to.DayNumber - from.DayNumber > 3700) throw ValidationException.For("from", "Khoảng thời gian tối đa 10 năm.");
    }

    private static string? Clean(string? s, int max)
    {
        var t = s?.Trim();
        if (string.IsNullOrEmpty(t)) return null;
        return t.Length <= max ? t : t[..max];
    }
}

/// <summary>Trial balance (bảng cân đối số phát sinh) arithmetic. Two-sided accounts (131, 331…) show debit and credit balances by partner.</summary>
public static class GlReports
{
    public static GlTrialBalance TrialBalance(DateOnly from, DateOnly to, IReadOnlyList<GlAccountDto> accounts, IReadOnlyList<GlAccountSums> sums)
    {
        var byId = accounts.ToDictionary(a => a.Id);
        var byCode = accounts.ToDictionary(a => a.Code, StringComparer.Ordinal);
        var own = new Dictionary<string, decimal[]>(StringComparer.Ordinal); // od, oc, pd, pc, cd, cc
        foreach (var g in sums.GroupBy(s => s.AccountId))
        {
            var a = byId[g.Key];
            var v = new decimal[6];
            foreach (var s in g)
            {
                v[2] += s.PeriodDebit;
                v[3] += s.PeriodCredit;
            }
            if (a.Nature == GlNature.Both)
                foreach (var s in g)
                {
                    Split(s.OpeningNet, ref v[0], ref v[1]);
                    Split(s.OpeningNet + s.PeriodDebit - s.PeriodCredit, ref v[4], ref v[5]);
                }
            else
            {
                Split(g.Sum(s => s.OpeningNet), ref v[0], ref v[1]);
                Split(g.Sum(s => s.OpeningNet + s.PeriodDebit - s.PeriodCredit), ref v[4], ref v[5]);
            }
            own[a.Code] = v;
        }
        var totals = new Dictionary<string, decimal[]>(StringComparer.Ordinal);
        foreach (var (code, v) in own)
        {
            for (var c = code; c is not null; c = byCode.TryGetValue(c, out var acc) ? acc.ParentCode : null)
            {
                if (!totals.TryGetValue(c, out var t)) totals[c] = t = new decimal[6];
                for (var i = 0; i < 6; i++) t[i] += v[i];
                if (!byCode.ContainsKey(c)) break;
            }
        }
        int Level(string code) { var n = 1; for (var p = byCode[code].ParentCode; p is not null && byCode.ContainsKey(p); p = byCode[p].ParentCode) n++; return n; }
        var rows = totals.Where(t => byCode.ContainsKey(t.Key) && t.Value.Any(x => x != 0)).OrderBy(t => t.Key, StringComparer.Ordinal)
            .Select(t => new GlTrialRow(t.Key, byCode[t.Key].Name, Level(t.Key), byCode[t.Key].IsPostable, t.Value[0], t.Value[1], t.Value[2], t.Value[3], t.Value[4], t.Value[5]))
            .ToList();
        var top = rows.Where(r => r.Level == 1).ToList();
        var total = new GlTrialRow("", "Tổng cộng", 0, false, top.Sum(r => r.OpeningDebit), top.Sum(r => r.OpeningCredit), top.Sum(r => r.PeriodDebit),
            top.Sum(r => r.PeriodCredit), top.Sum(r => r.ClosingDebit), top.Sum(r => r.ClosingCredit));
        var balanced = total.PeriodDebit == total.PeriodCredit && total.OpeningDebit - total.OpeningCredit == 0 && total.ClosingDebit - total.ClosingCredit == 0;
        return new GlTrialBalance(from, to, rows, total, balanced);
    }

    private static void Split(decimal net, ref decimal debit, ref decimal credit)
    {
        if (net > 0) debit += net;
        else credit -= net;
    }
}
