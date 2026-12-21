using Conbase.Application.Abstractions;
using Conbase.Application.Workflow;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Processes;

// ---------------------------------------------------------------- DTOs

public sealed record ProcessStatusCount(string Status, string Label, long Count, bool Pending);

/// <param name="Visible">False for an unsupported step ("chưa hỗ trợ") – it has no counts.</param>
/// <param name="ProjectFiltered">False when the documents have no project: the counts are company-wide even with a project filter.</param>
/// <param name="External">The step belongs to another module (shown for continuity).</param>
public sealed record ProcessStepSummary(string Key, string Module, string Name, bool Supported, bool ProjectFiltered, bool External, int Col, int Row,
    string? DocType, string? TraceType, string? ListRoute, long? Total, long? PendingTotal, IReadOnlyList<ProcessStatusCount> Counts);

public sealed record ProcessEdgeDto(string From, string To, string? Label);

public sealed record ProcessModuleView(string Key, string Name, string Description, long? ProjectId, IReadOnlyList<ProcessStepSummary> Steps,
    IReadOnlyList<ProcessEdgeDto> Edges);

/// <param name="PendingCount">Documents waiting for someone in the steps the user may see (null for link-only modules).</param>
public sealed record ProcessModuleCard(string Key, string Name, string Description, int Order, bool LinkOnly, string? LinkRoute, long? PendingCount,
    int Steps, int UnsupportedSteps);

public sealed record ProcessMap(long? ProjectId, IReadOnlyList<ProcessModuleCard> Modules);

public sealed record ProcessWorkflowStep(int StepNo, string StepName, string ApprovalMode, string ApproverType, string? ApproverRoleName, decimal? MinAmount,
    int? SlaHours, string? ConditionText);

public sealed record ProcessWorkflow(long Id, string WorkflowCode, string WorkflowName, int VersionNo, string? ScopeLabel, decimal? MinAmount, decimal? MaxAmount,
    int Priority, IReadOnlyList<ProcessWorkflowStep> Steps);

/// <param name="TenantRoles">Roles of this tenant that hold a permission to prepare / process the document (from the role configuration).</param>
/// <param name="Workflows">Active approval workflows of the tenant for the step's document type (company-wide ones and those of the current company).</param>
public sealed record ProcessStepDetail(string Key, string Module, string ModuleName, string Name, string Purpose, bool Supported, IReadOnlyList<string> Roles,
    IReadOnlyList<string> TenantRoles, IReadOnlyList<string> Inputs, IReadOnlyList<string> Outputs, IReadOnlyList<ProcessRuleDef> Rules, string? DocType,
    IReadOnlyList<ProcessWorkflow> Workflows, string? ListRoute, string? TraceType, bool ProjectFiltered, long? ProjectId, long? Total,
    IReadOnlyList<ProcessStatusCount> Counts);

public sealed record StatusCountRow(string Status, long Total);

public interface IProcessMetricsRepository
{
    /// <summary>True when a fixed count query exists for the step.</summary>
    bool HasCount(string stepKey);
    /// <summary>
    /// Runs the step's fixed query: documents of the tenant / company grouped by status, in <paramref name="scope"/> (the same data scope as the list
    /// endpoint), optionally of one project. <paramref name="includeTender"/>: estimate BOQs of tender packages are counted (as the BOQ list does).
    /// </summary>
    Task<IReadOnlyList<StatusCountRow>> CountAsync(string stepKey, long tenantId, long companyId, long? projectId, ProjectScope scope, long userId, bool includeTender);
    Task<IReadOnlyList<string>> RolesWithAsync(long tenantId, IReadOnlyCollection<string> permissions);
    Task<bool> ProjectExistsAsync(long tenantId, long companyId, long projectId);
}

// ---------------------------------------------------------------- service

/// <summary>
/// Business Process Center, levels 1–3. Everything shown is either the static catalog or a count of the tenant's real documents, in the caller's data
/// scope (tenant and company from the signed-in identity, never from the request).
/// </summary>
public sealed class ProcessCenterService(IProcessMetricsRepository repo, IAuthorizationService authz, ICurrentUser me, IWorkflowRepository workflows)
{
    private IReadOnlySet<string>? _perms;
    private readonly Dictionary<string, StepAccess?> _access = new();
    private readonly Dictionary<(string, long?), IReadOnlyList<ProcessStatusCount>> _counts = new();

    private sealed record StepAccess(string Permission, ProjectScope Scope);

    private async Task<IReadOnlySet<string>> PermsAsync() => _perms ??= await authz.GetPermissionsAsync();

    /// <summary>The permission (first held, as the list endpoint picks it) and its data scope; null = the user cannot see the step.</summary>
    private async Task<StepAccess?> AccessAsync(ProcessStepDef step)
    {
        if (!step.Supported) return null;
        if (_access.TryGetValue(step.Key, out var cached)) return cached;
        var perms = await PermsAsync();
        StepAccess? access = null;
        if (step.ViewPermissions.FirstOrDefault(perms.Contains) is { } permission)
        {
            var scope = await authz.GetProjectScopeAsync(permission);
            if (!scope.IsEmpty && (!step.CompanyLevel || scope.All || scope.CompanyIds.Contains(me.CompanyId))) access = new StepAccess(permission, scope);
        }
        return _access[step.Key] = access;
    }

    private async Task<bool> ModuleVisibleAsync(ProcessModuleDef m)
    {
        if (m.LinkOnly) return m.LinkPermissions.Any((await PermsAsync()).Contains);
        foreach (var p in m.Steps)
            if (ProcessCatalog.Step(p.Step) is { } s && await AccessAsync(s) is not null) return true;
        return false;
    }

    private async Task<IReadOnlyList<ProcessStatusCount>> CountsAsync(ProcessStepDef step, StepAccess access, long? projectId)
    {
        var pid = step.ProjectFilter ? projectId : null;
        if (_counts.TryGetValue((step.Key, pid), out var cached)) return cached;
        var includeTender = (await PermsAsync()).Contains(Permissions.Tender.View);
        var rows = (await repo.CountAsync(step.Key, me.TenantId, me.CompanyId, pid, access.Scope, me.UserId, includeTender))
            .ToDictionary(r => r.Status, r => r.Total, StringComparer.Ordinal);
        // every status of the catalog, in its order, then any status the data holds that the catalog does not know (never hidden)
        var list = step.Statuses.Select(s => new ProcessStatusCount(s.Code, s.Label, rows.GetValueOrDefault(s.Code), s.Pending)).ToList();
        list.AddRange(rows.Where(r => step.Statuses.All(s => s.Code != r.Key)).OrderBy(r => r.Key).Select(r => new ProcessStatusCount(r.Key, r.Key, r.Value, false)));
        return _counts[(step.Key, pid)] = list;
    }

    /// <summary>A project filter must name a project of the current company that the user can reach with one of the permissions involved.</summary>
    private async Task EnsureProjectAsync(long? projectId, IEnumerable<string> permissions)
    {
        if (projectId is not { } id) return;
        if (id <= 0 || !await repo.ProjectExistsAsync(me.TenantId, me.CompanyId, id)) throw new NotFoundException("Dự án", id);
        foreach (var p in permissions.Prepend(Permissions.Project.View).Distinct())
        {
            if (!(await PermsAsync()).Contains(p)) continue;
            try { await authz.EnsureProjectAccessAsync(id, p); return; }
            catch (NotFoundException) { }
            catch (ForbiddenException) { }
        }
        throw new NotFoundException("Dự án", id);
    }

    private async Task<ProcessModuleDef> VisibleModuleAsync(string key)
    {
        var m = ProcessCatalog.Module(key);
        if (m is null || m.LinkOnly) throw new NotFoundException("Phân hệ", key);
        if (!await ModuleVisibleAsync(m)) throw new ForbiddenException("Bạn không có quyền xem quy trình của phân hệ này.");
        return m;
    }

    // ---- level 1

    public async Task<ProcessMap> MapAsync(long? projectId)
    {
        var supported = ProcessCatalog.Steps.Where(s => s.Supported).ToList();
        var visibleSteps = new List<(ProcessStepDef Step, StepAccess Access)>();
        foreach (var s in supported) if (await AccessAsync(s) is { } a) visibleSteps.Add((s, a));
        await EnsureProjectAsync(projectId, visibleSteps.Select(v => v.Access.Permission));
        var cards = new List<ProcessModuleCard>();
        foreach (var m in ProcessCatalog.Modules.OrderBy(m => m.Order))
        {
            if (!await ModuleVisibleAsync(m)) continue;
            if (m.LinkOnly)
            {
                cards.Add(new ProcessModuleCard(m.Key, m.Name, m.Description, m.Order, true, m.LinkRoute, null, 0, 0));
                continue;
            }
            long pending = 0;
            foreach (var p in m.Steps)
            {
                var step = ProcessCatalog.Step(p.Step)!;
                if (await AccessAsync(step) is not { } access) continue;
                pending += (await CountsAsync(step, access, projectId)).Where(c => c.Pending).Sum(c => c.Count);
            }
            var steps = m.Steps.Select(p => ProcessCatalog.Step(p.Step)!).ToList();
            cards.Add(new ProcessModuleCard(m.Key, m.Name, m.Description, m.Order, false, null, pending, steps.Count, steps.Count(s => !s.Supported)));
        }
        return new ProcessMap(projectId, cards);
    }

    // ---- level 2

    public async Task<ProcessModuleView> ModuleAsync(string key, long? projectId)
    {
        var m = await VisibleModuleAsync(key);
        var accesses = new Dictionary<string, StepAccess?>();
        foreach (var p in m.Steps) accesses[p.Step] = await AccessAsync(ProcessCatalog.Step(p.Step)!);
        await EnsureProjectAsync(projectId, accesses.Values.Where(a => a is not null).Select(a => a!.Permission));
        var steps = new List<ProcessStepSummary>();
        foreach (var p in m.Steps)
        {
            var s = ProcessCatalog.Step(p.Step)!;
            var access = accesses[p.Step];
            // a supported step the user may not see is left out of the diagram entirely (with the edges that touch it)
            if (s.Supported && access is null) continue;
            var counts = access is null ? [] : await CountsAsync(s, access, projectId);
            steps.Add(new ProcessStepSummary(s.Key, s.Module, s.Name, s.Supported, s.ProjectFilter, s.Module != m.Key, p.Col, p.Row, s.DocType, s.TraceType,
                s.ListRoute, access is null ? null : counts.Sum(c => c.Count), access is null ? null : counts.Where(c => c.Pending).Sum(c => c.Count), counts));
        }
        var shown = steps.Select(s => s.Key).ToHashSet();
        var edges = m.Edges.Where(e => shown.Contains(e.From) && shown.Contains(e.To)).Select(e => new ProcessEdgeDto(e.From, e.To, e.Label)).ToList();
        return new ProcessModuleView(m.Key, m.Name, m.Description, projectId, steps, edges);
    }

    // ---- level 3

    public async Task<ProcessStepDetail> StepAsync(string key, long? projectId)
    {
        var s = ProcessCatalog.Step(key) ?? throw new NotFoundException("Bước quy trình", key);
        var m = ProcessCatalog.Module(s.Module)!;
        StepAccess? access = null;
        if (s.Supported)
        {
            access = await AccessAsync(s) ?? throw new ForbiddenException("Bạn không có quyền xem bước quy trình này.");
        }
        else if (!await ModuleVisibleAsync(m)) throw new ForbiddenException("Bạn không có quyền xem quy trình của phân hệ này.");
        await EnsureProjectAsync(projectId, access is null ? [] : [access.Permission]);

        var counts = access is null ? [] : await CountsAsync(s, access, projectId);
        var tenantRoles = s.ActPermissions.Length == 0 ? [] : await repo.RolesWithAsync(me.TenantId, s.ActPermissions);
        IReadOnlyList<ProcessWorkflow> flows = [];
        if (s.DocType is { } docType)
        {
            flows = (await workflows.ListDefinitionsAsync(me.TenantId))
                .Where(d => d.DocumentType == docType && d.IsActive && (d.CompanyId is null || d.CompanyId == me.CompanyId))
                .OrderBy(d => d.Priority).ThenBy(d => d.WorkflowCode)
                .Select(d => new ProcessWorkflow(d.Id, d.WorkflowCode, d.WorkflowName, d.VersionNo, d.ScopeLabel, d.MinAmount, d.MaxAmount, d.Priority,
                    d.Steps.Select(x => new ProcessWorkflowStep(x.StepNo, x.StepName, x.ApprovalMode, x.ApproverType, x.ApproverRoleName, x.MinAmount, x.SlaHours,
                        x.ConditionText)).ToList()))
                .ToList();
        }
        return new ProcessStepDetail(s.Key, s.Module, m.Name, s.Name, s.Purpose, s.Supported, s.Roles, tenantRoles, s.Inputs, s.Outputs, s.Rules, s.DocType, flows,
            s.ListRoute, s.TraceType, s.ProjectFilter, projectId, access is null ? null : counts.Sum(c => c.Count), counts);
    }
}
