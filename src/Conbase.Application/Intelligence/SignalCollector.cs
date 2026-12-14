using Conbase.Application.Abstractions;
using Conbase.Application.Construction;
using Conbase.Application.Finance;
using Conbase.Shared;

namespace Conbase.Application.Intelligence;

/// <summary>
/// Reads the signals of one project from the modules that own them (WBS/progress, Cost Intelligence, cash flow, contract intelligence, field,
/// client portal). It does not check permissions itself: the caller has already established that the project may be assessed, and every
/// reader-facing output is filtered by <see cref="DomainAccess"/>. A module that fails is recorded as an error and its factors become
/// INSUFFICIENT – one broken module never blocks the others.
/// </summary>
public sealed class SignalCollector(IIntelligenceRepository repo, IConstructionRepository construction, IFieldIssueRepository field,
    ICostIntelligenceRepository costRepo, CostIntelligenceService costs, ICashflowRepository cash, IClock clock)
{
    public async Task<ProjectSignals> CollectAsync(RiskProject p)
    {
        var now = clock.UtcNow;
        var today = clock.Today;
        var errors = new Dictionary<string, string>();

        async Task<T?> Try<T>(string domain, Func<Task<T>> read) where T : class
        {
            try { return await read(); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                errors[domain] = ex is AppException app ? app.Message : "Không đọc được dữ liệu: " + ex.GetType().Name;
                return null;
            }
        }

        var wbs = await Try(RiskDomains.Schedule, async () => await construction.WbsAsync(p.Id));
        var cost = await Try(RiskDomains.Cost, async () =>
        {
            var ci = await costRepo.ProjectAsync(p.TenantId, p.CompanyId, p.Id) ?? throw new NotFoundException("Dự án", p.Id);
            var d = await costs.BuildAsync(ci, withTrend: true);
            return new CostSignals(d.RevenueAtCompletion, d.CurrentBudget, d.EstimateAtCompletion, d.ProjectedProfit, d.MarginPct, d.BudgetedMarginPct,
                d.OpenAnomalies, d.HighAnomalies, d.Trend.Select(t => new MarginPoint(t.SnapshotDate, t.MarginPct)).ToList(), d.EacWarnings, d.AsOf);
        });
        var cashSignals = await Try(RiskDomains.Cash, async () =>
        {
            var position = (await cash.ProjectPositionsAsync(p.TenantId, p.CompanyId)).FirstOrDefault(x => x.ProjectId == p.Id);
            var wc = await cash.WorkingCapitalAsync(p.TenantId, p.CompanyId, p.Id, today);
            return new CashSignals(position?.Received ?? 0, position?.Paid ?? 0, position?.Position, wc.ArOpen, wc.ArOverdue, wc.ApOverdue, now);
        });
        var contract = await Try(RiskDomains.Contract, () => repo.ContractSignalsAsync(p.Id, today, now));
        var fieldSummary = await Try(RiskDomains.Field, () => field.SummaryAsync(p.Id, now, today));
        var client = await Try(RiskDomains.Client, () => repo.ClientSignalsAsync(p.Id, today, now));
        return new ProjectSignals(p, today, now, wbs, cost, cashSignals, contract, fieldSummary, client, errors);
    }
}

/// <summary>
/// Which risk domains a reader may see, per project: the module permission of the domain AND the project inside that permission's data scope.
/// Built once per request for a set of projects.
/// </summary>
public sealed class DomainAccess
{
    private readonly Dictionary<string, HashSet<long>> _visible;
    private DomainAccess(Dictionary<string, HashSet<long>> visible) => _visible = visible;

    public static async Task<DomainAccess> ForAsync(IIntelligenceRepository repo, IAuthorizationService authz, ICurrentUser me, IReadOnlyCollection<long> projectIds)
    {
        var map = new Dictionary<string, HashSet<long>>();
        var byPermission = new Dictionary<string, HashSet<long>>();
        foreach (var domain in RiskDomains.All)
        {
            var permission = RiskDomains.Permission(domain);
            if (!byPermission.TryGetValue(permission, out var ids))
            {
                ids = await authz.HasPermissionAsync(permission)
                    ? await repo.ProjectIdsInScopeAsync(me.TenantId, me.CompanyId, await authz.GetProjectScopeAsync(permission), me.UserId, projectIds)
                    : [];
                byPermission[permission] = ids;
            }
            map[domain] = ids;
        }
        return new DomainAccess(map);
    }

    public bool CanSee(string domain, long projectId) => _visible.TryGetValue(domain, out var ids) && ids.Contains(projectId);
    public bool CanSeeAll(IEnumerable<string> domains, long projectId) => domains.All(d => CanSee(d, projectId));
    public IReadOnlyList<string> Hidden(long projectId) => RiskDomains.All.Where(d => !CanSee(d, projectId)).ToList();

    /// <summary>Only the factors the reader may see, and the overall level recomputed from them alone (nothing hidden leaks into the score).</summary>
    public VisibleAssessment Project(RiskProject p, IReadOnlyList<RiskFactor> factors, DateTime? computedAt, DateOnly? date, string? source, bool stale)
    {
        var visible = factors.Where(f => CanSee(f.Domain, p.Id)).ToList();
        var (score, level, assessed, insufficient) = RiskEngine.Overall(visible);
        return new VisibleAssessment(p.Id, p.ProjectCode, p.ProjectName, p.Status, computedAt, date, source, score, level, assessed, insufficient, visible,
            Hidden(p.Id), stale);
    }
}
