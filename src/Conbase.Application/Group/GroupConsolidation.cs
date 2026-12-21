using Conbase.Application.Abstractions;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Group;

// ---------------------------------------------------------------------------------------------------------------- models

/// <summary>A company of the caller (core.UserCompany, active). <paramref name="Included"/>: the caller holds grp.consolidation.view for it.</summary>
public sealed record GroupCompanyDto(long CompanyId, string CompanyCode, string CompanyName, string CurrencyCode, long? ParentCompanyId, bool Included,
    string? ExcludedReason);

/// <summary>
/// Figures of one company (or a sum). Money is in the companies' bookkeeping currency (never converted). Cost / revenue by stage come from
/// rpt.vw_ProjectLedger (Category × Stage), open receivables / payables from rpt.vw_Receivable / rpt.vw_Payable (open statuses), cash from the
/// balances of the company's bank / cash accounts in its bookkeeping currency (same expression as the bank account list).
/// </summary>
public sealed record GroupFigures(decimal CostCommitted, decimal CostIncurred, decimal CostSettled, decimal RevenueCommitted, decimal RevenueIncurred,
    decimal RevenueSettled, decimal ReceivableOpen, decimal PayableOpen, decimal Cash)
{
    public static readonly GroupFigures Zero = new(0, 0, 0, 0, 0, 0, 0, 0, 0);
    public GroupFigures Plus(GroupFigures o) => new(CostCommitted + o.CostCommitted, CostIncurred + o.CostIncurred, CostSettled + o.CostSettled,
        RevenueCommitted + o.RevenueCommitted, RevenueIncurred + o.RevenueIncurred, RevenueSettled + o.RevenueSettled, ReceivableOpen + o.ReceivableOpen,
        PayableOpen + o.PayableOpen, Cash + o.Cash);
    public GroupFigures Minus(GroupFigures o) => new(CostCommitted - o.CostCommitted, CostIncurred - o.CostIncurred, CostSettled - o.CostSettled,
        RevenueCommitted - o.RevenueCommitted, RevenueIncurred - o.RevenueIncurred, RevenueSettled - o.RevenueSettled, ReceivableOpen - o.ReceivableOpen,
        PayableOpen - o.PayableOpen, Cash - o.Cash);
}

/// <summary><paramref name="Intercompany"/>: the part of <paramref name="Total"/> whose partner is another company of the same view (eliminated).</summary>
public sealed record GroupCompanyRow(long CompanyId, string CompanyCode, string CompanyName, string CurrencyCode, GroupFigures Total, GroupFigures Intercompany);

/// <summary>Cash on accounts in a currency other than the company's bookkeeping currency: listed, never converted or added.</summary>
public sealed record GroupForeignCash(long CompanyId, string CompanyCode, string CurrencyCode, decimal Balance);

/// <summary>
/// Management view of the group (not a consolidated financial statement under VAS – "cần xác minh căn cứ" before any statutory use).
/// <c>Consolidated</c> = <c>Total</c> − <c>Eliminated</c>; both are shown.
/// </summary>
public sealed record GroupSummary(string? CurrencyCode, IReadOnlyList<GroupCompanyRow> Companies, IReadOnlyList<GroupCompanyDto> Excluded,
    GroupFigures Total, GroupFigures Eliminated, GroupFigures Consolidated, IReadOnlyList<GroupForeignCash> ForeignCurrencyCash, string Note);

public sealed record GroupProjectRow(long CompanyId, string CompanyCode, long ProjectId, string ProjectCode, string ProjectName, string Status,
    decimal RevenueCommitted, decimal RevenueIncurred, decimal RevenueSettled, decimal CostCommitted, decimal CostIncurred, decimal CostSettled,
    decimal IntercompanyRevenue, decimal IntercompanyCost);

public sealed record GroupProjects(string? CurrencyCode, IReadOnlyList<GroupProjectRow> Projects, IReadOnlyList<GroupCompanyDto> Excluded);

public sealed record IntercompanyPartnerDto(long PartnerId, string PartnerCode, string PartnerName, string? TaxCode, long? LinkedCompanyId,
    string? LinkedCompanyCode, string? LinkedCompanyName);

public sealed record IntercompanyLinkInput(long? LinkedCompanyId);

public sealed class GroupQuery
{
    /// <summary>Optional subset of the caller's companies; ids the caller is not assigned to are ignored (never revealed).</summary>
    public long[]? CompanyIds { get; set; }
}

// persistence rows
public sealed record GroupCompanyRef(long CompanyId, string CompanyCode, string CompanyName, string CurrencyCode, long? ParentCompanyId);
public sealed record GroupLedgerRow(long CompanyId, string Category, string Stage, decimal Total, decimal Intercompany);
public sealed record GroupOpenRow(long CompanyId, decimal Total, decimal Intercompany);
public sealed record GroupCashRow(long CompanyId, string CurrencyCode, bool IsBase, decimal Balance);

public interface IGroupRepository
{
    Task<IReadOnlyList<GroupCompanyRef>> AssignedCompaniesAsync(long tenantId, long userId);
    Task<IReadOnlyList<GroupLedgerRow>> LedgerAsync(long tenantId, IReadOnlyList<long> companyIds);
    Task<IReadOnlyList<GroupOpenRow>> ReceivablesAsync(long tenantId, IReadOnlyList<long> companyIds);
    Task<IReadOnlyList<GroupOpenRow>> PayablesAsync(long tenantId, IReadOnlyList<long> companyIds);
    Task<IReadOnlyList<GroupCashRow>> CashAsync(long tenantId, IReadOnlyList<long> companyIds);
    Task<IReadOnlyList<GroupProjectRow>> ProjectsAsync(long tenantId, IReadOnlyList<long> companyIds);
    Task<IReadOnlyList<IntercompanyPartnerDto>> IntercompanyPartnersAsync(long tenantId);
    Task<IntercompanyPartnerDto?> PartnerAsync(long tenantId, long partnerId);
    Task SetLinkedCompanyAsync(long tenantId, long partnerId, long? companyId, long userId);
}

// ---------------------------------------------------------------------------------------------------------------- service

/// <summary>
/// Đợt 7 – hợp nhất số liệu tập đoàn, chỉ đọc (docs/conbase-audit/07_GROUP_CONSOLIDATION.md §1, BAD-015).
/// <list type="bullet">
/// <item>Scope: the companies the caller is assigned to (core.UserCompany, as the company switcher) for which the caller holds grp.consolidation.view at
/// tenant scope or at the scope of that company. An assigned company without the permission is listed as excluded ("không có quyền xem"); a company the
/// caller is not assigned to never appears. Assignment to a parent company does not open its subsidiaries.</item>
/// <item>Same source as the per-company reports (Report Studio views and the bank account balance) – only summed per company here.</item>
/// <item>Different bookkeeping currencies → 422 GROUP_CURRENCY_MISMATCH (no silent conversion).</item>
/// <item>Intercompany: rows whose partner is marked as another company of the same view (core.Partner.LinkedCompanyId) are shown in a separate
/// "eliminated" column; nothing is posted to any ledger.</item>
/// </list>
/// Tenant, user and company always come from the authenticated identity.
/// </summary>
public sealed class GroupService(IGroupRepository repo, ICurrentUser me, IAuthorizationService authz, IDbSession db, IAuditService audit)
{
    public const string NoPermission = "NO_PERMISSION";
    public const string NotSelected = "NOT_SELECTED";
    public const string ManagementNote =
        "Số liệu quản trị cộng theo từng công ty, chưa phải báo cáo tài chính hợp nhất theo chuẩn mực kế toán (cần xác minh căn cứ trước khi dùng cho mục đích pháp lý). "
        + "Loại trừ nội bộ chỉ gồm giao dịch với đối tác được đánh dấu là công ty trong phạm vi xem; không sinh bút toán.";

    public async Task<IReadOnlyList<GroupCompanyDto>> CompaniesAsync()
    {
        var (included, excluded) = await ScopeAsync(null);
        return included.Select(c => Dto(c, true, null)).Concat(excluded).OrderBy(c => c.CompanyCode, StringComparer.Ordinal).ToList();
    }

    public async Task<GroupSummary> SummaryAsync(GroupQuery q)
    {
        var (included, excluded) = await ScopeAsync(q.CompanyIds);
        var currency = EnsureOneCurrency(included);
        if (included.Count == 0)
            return new(currency, [], excluded, GroupFigures.Zero, GroupFigures.Zero, GroupFigures.Zero, [], ManagementNote);
        var ids = included.Select(c => c.CompanyId).ToList();
        var ledger = await repo.LedgerAsync(me.TenantId, ids);
        var ar = (await repo.ReceivablesAsync(me.TenantId, ids)).ToDictionary(r => r.CompanyId);
        var ap = (await repo.PayablesAsync(me.TenantId, ids)).ToDictionary(r => r.CompanyId);
        var cash = await repo.CashAsync(me.TenantId, ids);

        var rows = new List<GroupCompanyRow>();
        foreach (var c in included)
        {
            var l = ledger.Where(x => x.CompanyId == c.CompanyId).ToList();
            decimal L(string cat, string stage, bool inter) =>
                l.Where(x => x.Category == cat && x.Stage == stage).Sum(x => inter ? x.Intercompany : x.Total);
            var cashBase = cash.Where(x => x.CompanyId == c.CompanyId && x.IsBase).Sum(x => x.Balance);
            var total = new GroupFigures(L("COST", "COMMITTED", false), L("COST", "INCURRED", false), L("COST", "SETTLED", false),
                L("REVENUE", "COMMITTED", false), L("REVENUE", "INCURRED", false), L("REVENUE", "SETTLED", false),
                ar.GetValueOrDefault(c.CompanyId)?.Total ?? 0, ap.GetValueOrDefault(c.CompanyId)?.Total ?? 0, cashBase);
            var inter = new GroupFigures(L("COST", "COMMITTED", true), L("COST", "INCURRED", true), L("COST", "SETTLED", true),
                L("REVENUE", "COMMITTED", true), L("REVENUE", "INCURRED", true), L("REVENUE", "SETTLED", true),
                ar.GetValueOrDefault(c.CompanyId)?.Intercompany ?? 0, ap.GetValueOrDefault(c.CompanyId)?.Intercompany ?? 0, 0);
            rows.Add(new GroupCompanyRow(c.CompanyId, c.CompanyCode, c.CompanyName, c.CurrencyCode, total, inter));
        }
        var sum = rows.Aggregate(GroupFigures.Zero, (a, r) => a.Plus(r.Total));
        var eliminated = rows.Aggregate(GroupFigures.Zero, (a, r) => a.Plus(r.Intercompany));
        var names = included.ToDictionary(c => c.CompanyId, c => c.CompanyCode);
        var foreign = cash.Where(x => !x.IsBase).Select(x => new GroupForeignCash(x.CompanyId, names[x.CompanyId], x.CurrencyCode, x.Balance))
            .OrderBy(x => x.CompanyCode, StringComparer.Ordinal).ThenBy(x => x.CurrencyCode, StringComparer.Ordinal).ToList();
        return new(currency, rows, excluded, sum, eliminated, sum.Minus(eliminated), foreign, ManagementNote);
    }

    public async Task<GroupProjects> ProjectsAsync(GroupQuery q)
    {
        var (included, excluded) = await ScopeAsync(q.CompanyIds);
        var currency = EnsureOneCurrency(included);
        if (included.Count == 0) return new(currency, [], excluded);
        return new(currency, await repo.ProjectsAsync(me.TenantId, included.Select(c => c.CompanyId).ToList()), excluded);
    }

    // ------------------------------------------------------------------ intercompany partners

    public async Task<IReadOnlyList<IntercompanyPartnerDto>> IntercompanyPartnersAsync()
    {
        await authz.EnsurePermissionAsync(Permissions.Group.IntercompanyManage);
        var mine = (await repo.AssignedCompaniesAsync(me.TenantId, me.UserId)).Select(c => c.CompanyId).ToHashSet();
        // a partner linked to a company the caller is not assigned to is listed without that company's name
        return (await repo.IntercompanyPartnersAsync(me.TenantId))
            .Select(p => p.LinkedCompanyId is { } id && !mine.Contains(id) ? p with { LinkedCompanyCode = null, LinkedCompanyName = null } : p).ToList();
    }

    public async Task<IntercompanyPartnerDto> LinkAsync(long partnerId, IntercompanyLinkInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Group.IntercompanyManage);
        var before = await repo.PartnerAsync(me.TenantId, partnerId) ?? throw new NotFoundException("Đối tác", partnerId);
        if (input.LinkedCompanyId is { } companyId)
        {
            // only a company of the same tenant that the caller works in (the same rule as the company switcher)
            var mine = await repo.AssignedCompaniesAsync(me.TenantId, me.UserId);
            if (mine.All(c => c.CompanyId != companyId))
                throw ValidationException.For("linkedCompanyId", "Công ty không tồn tại hoặc bạn không được gán công ty này.");
        }
        if (before.LinkedCompanyId == input.LinkedCompanyId) return before;
        await db.InTransactionAsync(async () =>
        {
            await repo.SetLinkedCompanyAsync(me.TenantId, partnerId, input.LinkedCompanyId, me.UserId);
            await audit.WriteAsync("LINK_GROUP_COMPANY", "core.Partner", partnerId, new { before.LinkedCompanyId }, new { input.LinkedCompanyId });
        });
        return (await repo.PartnerAsync(me.TenantId, partnerId))!;
    }

    // ------------------------------------------------------------------ scope

    private async Task<(List<GroupCompanyRef> Included, List<GroupCompanyDto> Excluded)> ScopeAsync(long[]? requested)
    {
        await authz.EnsurePermissionAsync(Permissions.Group.ConsolidationView);
        var scope = await authz.GetProjectScopeAsync(Permissions.Group.ConsolidationView);
        var assigned = await repo.AssignedCompaniesAsync(me.TenantId, me.UserId);
        var wanted = requested is { Length: > 0 } ? requested.ToHashSet() : null;
        var included = new List<GroupCompanyRef>();
        var excluded = new List<GroupCompanyDto>();
        foreach (var c in assigned)
        {
            if (!(scope.All || scope.CompanyIds.Contains(c.CompanyId))) excluded.Add(Dto(c, false, NoPermission));
            else if (wanted is not null && !wanted.Contains(c.CompanyId)) excluded.Add(Dto(c, false, NotSelected));
            else included.Add(c);
        }
        return (included, excluded);
    }

    private static GroupCompanyDto Dto(GroupCompanyRef c, bool included, string? reason) =>
        new(c.CompanyId, c.CompanyCode, c.CompanyName, c.CurrencyCode, c.ParentCompanyId, included, reason);

    /// <summary>All included companies keep their books in one currency, or the figures are refused (never converted).</summary>
    private static string? EnsureOneCurrency(IReadOnlyList<GroupCompanyRef> included)
    {
        var currencies = included.Select(c => c.CurrencyCode).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (currencies.Count > 1)
            throw new BusinessRuleException("GROUP_CURRENCY_MISMATCH",
                "Các công ty trong phạm vi xem dùng tiền hạch toán khác nhau (" + string.Join(", ", included.Select(c => $"{c.CompanyCode}: {c.CurrencyCode}"))
                + "). Hệ thống không tự quy đổi – chọn các công ty cùng tiền hạch toán để xem hợp nhất.");
        return currencies.FirstOrDefault();
    }
}
