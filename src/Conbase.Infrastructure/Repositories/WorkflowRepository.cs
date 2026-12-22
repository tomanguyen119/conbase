using Conbase.Application.Abstractions;
using Conbase.Application.Workflow;
using Conbase.Infrastructure.Data;
using Conbase.Shared;

namespace Conbase.Infrastructure.Repositories;

public sealed class WorkflowRepository(IDbSession db) : RepositoryBase(db), IWorkflowRepository
{
    private sealed record DefRow(long Id, string WorkflowCode, string WorkflowName, string DocumentType, long? CompanyId, long? BranchId, long? ProjectId,
        decimal? MinAmount, decimal? MaxAmount, int Priority, int VersionNo, bool IsActive, string? GraphJson, string? ScopeLabel);

    private const string DefSelect = """
        SELECT Id, WorkflowCode, WorkflowName, DocumentType, CompanyId, BranchId, ProjectId, MinAmount, MaxAmount, Priority, VersionNo, IsActive, GraphJson,
               COALESCE((SELECT p.ProjectCode + N' – ' + p.ProjectName FROM prj.Project p WHERE p.Id = d.ProjectId),
                        (SELECT b.BranchName FROM core.Branch b WHERE b.Id = d.BranchId)) AS ScopeLabel
        FROM wf.WorkflowDefinition d
        """;

    public async Task<bool> RoleExistsAsync(long tenantId, long roleId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM core.Role WHERE TenantId = @tenantId AND Id = @roleId AND IsDeleted = 0", new { tenantId, roleId }) > 0;

    public async Task<bool> ScopeExistsAsync(long tenantId, long? companyId, long? branchId, long? projectId) =>
        await ScalarAsync<int>("""
            SELECT CASE WHEN (@companyId IS NULL OR EXISTS (SELECT 1 FROM core.Company WHERE TenantId = @tenantId AND Id = @companyId AND IsDeleted = 0))
                         AND (@branchId IS NULL OR EXISTS (SELECT 1 FROM core.Branch WHERE TenantId = @tenantId AND Id = @branchId AND IsDeleted = 0
                                                           AND (@companyId IS NULL OR CompanyId = @companyId)))
                         AND (@projectId IS NULL OR EXISTS (SELECT 1 FROM prj.Project WHERE TenantId = @tenantId AND Id = @projectId AND IsDeleted = 0
                                                            AND (@companyId IS NULL OR CompanyId = @companyId)))
                   THEN 1 ELSE 0 END
            """, new { tenantId, companyId, branchId, projectId }) == 1;

    private const string DelegationSelect = """
        SELECT d.Id, d.FromUserId, fu.FullName AS FromUserName, d.ToUserId, tu.FullName AS ToUserName, d.DocumentType, d.StartDate, d.EndDate, d.IsActive, d.CreatedAt
        FROM wf.ApprovalDelegation d JOIN core.AppUser fu ON fu.Id = d.FromUserId JOIN core.AppUser tu ON tu.Id = d.ToUserId
        """;

    public async Task<PagedResult<DelegationDto>> ListDelegationsAsync(long tenantId, long? userId, bool activeOnly, ListQuery q, DateOnly today)
    {
        var where = """
            d.TenantId = @tenantId AND d.IsDeleted = 0 AND (@userId IS NULL OR d.FromUserId = @userId OR d.ToUserId = @userId)
            AND (@activeOnly = 0 OR (d.IsActive = 1 AND d.EndDate >= @today))
            AND (@search IS NULL OR fu.FullName LIKE @search OR tu.FullName LIKE @search)
            """;
        var p = new { tenantId, userId, activeOnly, today, search = Like(q.Search), q.Offset, q.PageSize };
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) FROM wf.ApprovalDelegation d JOIN core.AppUser fu ON fu.Id = d.FromUserId JOIN core.AppUser tu ON tu.Id = d.ToUserId WHERE {where}", p);
        var items = await QueryAsync<DelegationDto>($"{DelegationSelect} WHERE {where} ORDER BY d.IsActive DESC, d.StartDate DESC, d.Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY", p);
        return new PagedResult<DelegationDto>(items.ToList(), q.Page, q.PageSize, total);
    }

    public Task<DelegationDto?> GetDelegationAsync(long tenantId, long id) =>
        FirstAsync<DelegationDto>($"{DelegationSelect} WHERE d.TenantId = @tenantId AND d.Id = @id AND d.IsDeleted = 0", new { tenantId, id });

    public async Task<bool> DelegationOverlapsAsync(long tenantId, long fromUserId, string? documentType, DateOnly start, DateOnly end) =>
        await ScalarAsync<int>("""
            SELECT COUNT(*) FROM wf.ApprovalDelegation WITH (UPDLOCK, HOLDLOCK)
            WHERE TenantId = @tenantId AND FromUserId = @fromUserId AND IsActive = 1 AND IsDeleted = 0
              AND StartDate <= @end AND EndDate >= @start
              AND (DocumentType IS NULL OR @documentType IS NULL OR DocumentType = @documentType)
            """, new { tenantId, fromUserId, documentType, start, end }) > 0;

    public Task<long> InsertDelegationAsync(long tenantId, long fromUserId, DelegationInput i, long userId) =>
        ScalarAsync<long>("""
            INSERT wf.ApprovalDelegation(TenantId, FromUserId, ToUserId, DocumentType, StartDate, EndDate, IsActive, CreatedBy)
            OUTPUT inserted.Id VALUES (@tenantId, @fromUserId, @ToUserId, @DocumentType, @StartDate, @EndDate, 1, @userId)
            """, new { tenantId, fromUserId, i.ToUserId, i.DocumentType, i.StartDate, i.EndDate, userId });

    public async Task<bool> CancelDelegationAsync(long tenantId, long id, long userId) =>
        await ExecAsync("UPDATE wf.ApprovalDelegation SET IsActive = 0, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE TenantId = @tenantId AND Id = @id AND IsActive = 1",
            new { tenantId, id, userId }) == 1;

    public async Task<IReadOnlyList<DefinitionDto>> ListDefinitionsAsync(long tenantId)
    {
        var defs = (await QueryAsync<DefRow>($"{DefSelect} WHERE TenantId = @tenantId AND IsDeleted = 0 ORDER BY DocumentType, WorkflowCode, VersionNo DESC", new { tenantId })).ToList();
        var result = new List<DefinitionDto>();
        foreach (var d in defs) result.Add(ToDto(d, await GetStepsAsync(d.Id)));
        return result;
    }

    public async Task<DefinitionDto?> GetDefinitionAsync(long tenantId, long id)
    {
        var d = await FirstAsync<DefRow>($"{DefSelect} WHERE TenantId = @tenantId AND Id = @id AND IsDeleted = 0", new { tenantId, id });
        return d is null ? null : ToDto(d, await GetStepsAsync(d.Id));
    }

    private static DefinitionDto ToDto(DefRow d, IReadOnlyList<StepDto> steps) =>
        new(d.Id, d.WorkflowCode, d.WorkflowName, d.DocumentType, d.CompanyId, d.BranchId, d.ProjectId, d.MinAmount, d.MaxAmount, d.Priority, d.VersionNo, d.IsActive, steps,
            GraphRules.Parse(d.GraphJson), d.ScopeLabel);

    public Task<int> NextVersionAsync(long tenantId, string workflowCode) =>
        ScalarAsync<int>("SELECT ISNULL(MAX(VersionNo), 0) + 1 FROM wf.WorkflowDefinition WITH (UPDLOCK, HOLDLOCK) WHERE TenantId = @tenantId AND WorkflowCode = @workflowCode", new { tenantId, workflowCode });

    public Task<long> InsertDefinitionAsync(long tenantId, DefinitionInput i, int version, long userId) =>
        ScalarAsync<long>("""
            INSERT wf.WorkflowDefinition(TenantId, WorkflowCode, WorkflowName, DocumentType, CompanyId, BranchId, ProjectId, MinAmount, MaxAmount, Priority, VersionNo, IsActive, GraphJson, CreatedBy)
            OUTPUT inserted.Id VALUES (@tenantId, @WorkflowCode, @WorkflowName, @DocumentType, @CompanyId, @BranchId, @ProjectId, @MinAmount, @MaxAmount, @Priority, @version, @IsActive, @graphJson, @userId)
            """, new { tenantId, i.WorkflowCode, i.WorkflowName, i.DocumentType, i.CompanyId, i.BranchId, i.ProjectId, i.MinAmount, i.MaxAmount, i.Priority, version, i.IsActive,
                       graphJson = i.Graph is null ? null : GraphRules.Serialize(i.Graph), userId });

    public Task DeactivateDefinitionAsync(long tenantId, long id, long userId) =>
        ExecAsync("UPDATE wf.WorkflowDefinition SET IsActive = 0, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE TenantId = @tenantId AND Id = @id", new { tenantId, id, userId });

    public Task InsertStepAsync(long tenantId, long definitionId, StepInput s, string? conditionJson, string? conditionText, long userId, string? nodeId = null) =>
        ExecAsync("""
            INSERT wf.WorkflowStep(TenantId, DefinitionId, StepNo, StepName, ApprovalMode, ApproverType, ApproverRoleId, ApproverUserId, MinAmount, SlaHours, AllowDelegate, EscalateToRoleId, SkipIfApproved,
                                   ManagerLevel, QuorumCount, ConditionJson, ConditionText, AllowReturn, RequireCommentOnReject, NodeId, CreatedBy)
            VALUES (@tenantId, @definitionId, @StepNo, @StepName, @ApprovalMode, @ApproverType, @ApproverRoleId, @ApproverUserId, @MinAmount, @SlaHours, @AllowDelegate, @EscalateToRoleId, @SkipIfApproved,
                    @ManagerLevel, @QuorumCount, @conditionJson, @conditionText, @AllowReturn, @RequireCommentOnReject, @nodeId, @userId)
            """, new { tenantId, definitionId, s.StepNo, s.StepName, s.ApprovalMode, s.ApproverType, s.ApproverRoleId, s.ApproverUserId, s.MinAmount, s.SlaHours, s.AllowDelegate, s.EscalateToRoleId, s.SkipIfApproved,
                       s.ManagerLevel, s.QuorumCount, conditionJson, conditionText, s.AllowReturn, s.RequireCommentOnReject, nodeId, userId });

    public async Task<IReadOnlyList<DefinitionCandidate>> FindCandidatesAsync(long tenantId, string documentType, decimal? amount) =>
        (await QueryAsync<DefinitionCandidate>("""
            SELECT Id, CompanyId, BranchId, ProjectId, Priority FROM wf.WorkflowDefinition
            WHERE TenantId = @tenantId AND DocumentType = @documentType AND IsActive = 1 AND IsDeleted = 0
              AND (MinAmount IS NULL OR ISNULL(@amount, 0) >= MinAmount) AND (MaxAmount IS NULL OR ISNULL(@amount, 0) <= MaxAmount)
            """, new { tenantId, documentType, amount })).ToList();

    private sealed record StepRow(long Id, int StepNo, string StepName, string ApprovalMode, string ApproverType, long? ApproverRoleId, string? ApproverRoleName,
        long? ApproverUserId, string? ApproverUserName, decimal? MinAmount, int? SlaHours, bool AllowDelegate, long? EscalateToRoleId, bool SkipIfApproved,
        int? ManagerLevel, int? QuorumCount, string? ConditionJson, string? ConditionText, bool AllowReturn, bool RequireCommentOnReject, string? NodeId);

    public async Task<IReadOnlyList<StepDto>> GetStepsAsync(long definitionId) =>
        (await QueryAsync<StepRow>("""
            SELECT s.Id, s.StepNo, s.StepName, s.ApprovalMode, s.ApproverType, s.ApproverRoleId, r.RoleName AS ApproverRoleName, s.ApproverUserId,
                   u.FullName AS ApproverUserName, s.MinAmount, s.SlaHours, s.AllowDelegate, s.EscalateToRoleId, s.SkipIfApproved,
                   CAST(s.ManagerLevel AS int) AS ManagerLevel, s.QuorumCount, s.ConditionJson, s.ConditionText, s.AllowReturn, s.RequireCommentOnReject, s.NodeId
            FROM wf.WorkflowStep s LEFT JOIN core.Role r ON r.Id = s.ApproverRoleId LEFT JOIN core.AppUser u ON u.Id = s.ApproverUserId
            WHERE s.DefinitionId = @definitionId ORDER BY s.StepNo
            """, new { definitionId }))
        .Select(x => new StepDto(x.Id, x.StepNo, x.StepName, x.ApprovalMode, x.ApproverType, x.ApproverRoleId, x.ApproverRoleName, x.ApproverUserId, x.ApproverUserName,
            x.MinAmount, x.SlaHours, x.AllowDelegate, x.EscalateToRoleId, x.SkipIfApproved, x.ManagerLevel, x.QuorumCount, WorkflowConditions.Parse(x.ConditionJson),
            x.ConditionText, x.AllowReturn, x.RequireCommentOnReject, x.NodeId))
        .ToList();

    public async Task<bool> HasPendingAsync(long tenantId, string documentType, long documentId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM wf.WorkflowInstance WITH (UPDLOCK, HOLDLOCK) WHERE TenantId = @tenantId AND DocumentType = @documentType AND DocumentId = @documentId AND Status = N'PENDING' AND IsDeleted = 0",
            new { tenantId, documentType, documentId }) > 0;

    public Task<long> InsertInstanceAsync(long tenantId, long companyId, long definitionId, SubmitRequest r, int stepNo, long userId, DateTime now) =>
        ScalarAsync<long>("""
            INSERT wf.WorkflowInstance(TenantId, CompanyId, DefinitionId, DocumentType, DocumentId, DocumentNo, Title, Amount, ProjectId, BranchId, CurrentStepNo, SubmittedBy, SubmittedAt, CreatedBy)
            OUTPUT inserted.Id VALUES (@tenantId, @companyId, @definitionId, @DocumentType, @DocumentId, @DocumentNo, LEFT(@Title, 255), @Amount, @ProjectId, @BranchId, @stepNo, @userId, @now, @userId)
            """, new { tenantId, companyId, definitionId, r.DocumentType, r.DocumentId, r.DocumentNo, r.Title, r.Amount, r.ProjectId, r.BranchId, stepNo, userId, now });

    // BAD-029 (V122): the document's own branch first (a stock count: its warehouse's), else the project's; a branch outside the tenant never counts
    public Task<long?> SubmissionBranchAsync(long tenantId, string documentType, long documentId, long? projectId) =>
        FirstAsync<long?>("""
            SELECT COALESCE(
                CASE WHEN @documentType = N'STOCK_COUNT' THEN (SELECT w.BranchId FROM inv.StockCount c JOIN inv.Warehouse w ON w.Id = c.WarehouseId
                                                              WHERE c.TenantId = @tenantId AND c.Id = @documentId) END,
                (SELECT p.BranchId FROM prj.Project p WHERE p.TenantId = @tenantId AND p.Id = @projectId)) AS BranchId
            """, new { tenantId, documentType, documentId, projectId });

    private const string InstanceSelect = """
        SELECT Id, CompanyId, DefinitionId, DocumentType, DocumentId, DocumentNo, Title, Amount, ProjectId, CurrentStepNo, SubmittedBy, SubmittedAt, CompletedAt, Status,
               BranchId
        FROM wf.WorkflowInstance
        """;

    public Task<InstanceRow?> GetInstanceForUpdateAsync(long tenantId, long instanceId) =>
        FirstAsync<InstanceRow>(InstanceSelect.Replace("FROM wf.WorkflowInstance", "FROM wf.WorkflowInstance WITH (UPDLOCK, ROWLOCK)") + " WHERE TenantId = @tenantId AND Id = @instanceId",
            new { tenantId, instanceId });

    public Task<InstanceRow?> GetInstanceAsync(long tenantId, long instanceId) =>
        FirstAsync<InstanceRow>($"{InstanceSelect} WHERE TenantId = @tenantId AND Id = @instanceId", new { tenantId, instanceId });

    public Task<long?> FindLatestInstanceIdAsync(long tenantId, string documentType, long documentId) =>
        FirstAsync<long?>("SELECT TOP 1 Id FROM wf.WorkflowInstance WHERE TenantId = @tenantId AND DocumentType = @documentType AND DocumentId = @documentId ORDER BY Id DESC",
            new { tenantId, documentType, documentId });

    public Task UpdateInstanceAsync(long instanceId, int stepNo, string status, DateTime? completedAt, long userId) =>
        ExecAsync("UPDATE wf.WorkflowInstance SET CurrentStepNo = @stepNo, Status = @status, CompletedAt = @completedAt, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @instanceId",
            new { instanceId, stepNo, status, completedAt, userId });

    public Task<long> InsertTaskAsync(long tenantId, long instanceId, long stepId, int stepNo, long assignee, long? delegatedFrom, DateTime? dueAt, long userId) =>
        ScalarAsync<long>("""
            INSERT wf.WorkflowTask(TenantId, InstanceId, StepId, StepNo, AssigneeUserId, DelegatedFromUserId, DueAt, CreatedBy)
            OUTPUT inserted.Id VALUES (@tenantId, @instanceId, @stepId, @stepNo, @assignee, @delegatedFrom, @dueAt, @userId)
            """, new { tenantId, instanceId, stepId, stepNo, assignee, delegatedFrom, dueAt, userId });

    private const string TaskSelect = "SELECT Id, InstanceId, StepId, StepNo, AssigneeUserId, DelegatedFromUserId, DueAt, ActedAt, Comment, Status, RowVersion, IsSuperseded FROM wf.WorkflowTask";

    public Task<TaskRow?> GetTaskForUpdateAsync(long tenantId, long taskId) =>
        FirstAsync<TaskRow>(TaskSelect.Replace("FROM wf.WorkflowTask", "FROM wf.WorkflowTask WITH (UPDLOCK, ROWLOCK)") + " WHERE TenantId = @tenantId AND Id = @taskId", new { tenantId, taskId });

    public Task<TaskRow?> GetTaskAsync(long tenantId, long taskId) =>
        FirstAsync<TaskRow>($"{TaskSelect} WHERE TenantId = @tenantId AND Id = @taskId", new { tenantId, taskId });

    public async Task<bool> CloseTaskAsync(long taskId, byte[] rowVersion, string status, string? comment, DateTime actedAt, long userId) =>
        await ExecAsync("""
            UPDATE wf.WorkflowTask SET Status = @status, Comment = @comment, ActedAt = @actedAt, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @taskId AND Status = N'PENDING' AND RowVersion = @rowVersion
            """, new { taskId, rowVersion, status, comment, actedAt, userId }) == 1;

    public async Task<IReadOnlyList<TaskRow>> GetTasksAsync(long instanceId) =>
        (await QueryAsync<TaskRow>($"{TaskSelect} WHERE InstanceId = @instanceId ORDER BY StepNo, Id", new { instanceId })).ToList();

    public Task UpdateTaskAsync(long taskId, string status, string? comment, DateTime? actedAt, long userId) =>
        ExecAsync("UPDATE wf.WorkflowTask SET Status = @status, Comment = @comment, ActedAt = @actedAt, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @taskId",
            new { taskId, status, comment, actedAt, userId });

    public Task CancelPendingTasksAsync(long instanceId, string newStatus, long userId) =>
        ExecAsync("UPDATE wf.WorkflowTask SET Status = @newStatus, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE InstanceId = @instanceId AND Status = N'PENDING'",
            new { instanceId, newStatus, userId });

    public Task SupersedeStepTasksAsync(long instanceId, IReadOnlyCollection<long> stepIds, long userId) =>
        ExecAsync("""
            UPDATE wf.WorkflowTask SET IsSuperseded = 1, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE InstanceId = @instanceId AND StepId IN @stepIds AND IsSuperseded = 0 AND Status <> N'PENDING'
            """, new { instanceId, stepIds, userId });

    public Task InsertHistoryAsync(long tenantId, long instanceId, long? taskId, string action, long? actorId, string? comment) =>
        ExecAsync("INSERT wf.WorkflowHistory(TenantId, InstanceId, TaskId, Action, ActorUserId, Comment) VALUES (@tenantId, @instanceId, @taskId, @action, @actorId, @comment)",
            new { tenantId, instanceId, taskId, action, actorId, comment });

    public async Task<IReadOnlyList<long>> UsersInRoleForContextAsync(long tenantId, long roleId, long companyId, long? branchId, long? projectId, DateOnly today) =>
        (await QueryAsync<long>("""
            SELECT DISTINCT u.Id
            FROM core.RoleAssignment a
            LEFT JOIN core.UserGroupMember gm ON gm.GroupId = a.GroupId
            JOIN core.AppUser u ON u.Id = COALESCE(a.UserId, gm.UserId)
            WHERE a.TenantId = @tenantId AND a.RoleId = @roleId AND a.IsDeleted = 0
              AND u.IsDeleted = 0 AND u.Status = N'ACTIVE' AND u.IsLocked = 0 AND u.UserType = N'INTERNAL'
              AND (a.ValidFrom IS NULL OR a.ValidFrom <= @today) AND (a.ValidTo IS NULL OR a.ValidTo >= @today)
              AND EXISTS (SELECT 1 FROM core.UserCompany uc WHERE uc.UserId = u.Id AND uc.CompanyId = @companyId)
              AND (a.ScopeType = N'TENANT'
                   OR (a.ScopeType = N'COMPANY' AND a.CompanyId = @companyId)
                   OR (a.ScopeType = N'BRANCH' AND a.BranchId = @branchId)
                   OR (a.ScopeType = N'PROJECT' AND a.ProjectId = @projectId)
                   OR (a.ScopeType = N'ASSIGNED_PROJECTS' AND @projectId IS NOT NULL AND EXISTS (
                        SELECT 1 FROM prj.ProjectMember m WHERE m.ProjectId = @projectId AND m.UserId = u.Id AND m.IsActive = 1)))
            """, new { tenantId, roleId, companyId, branchId, projectId, today })).ToList();

    public async Task<bool> UserHasPermissionForContextAsync(long tenantId, long userId, string permission, long companyId, long? branchId, long? projectId, DateOnly today) =>
        await FirstAsync<int?>("""
            SELECT TOP 1 1
            FROM core.RoleAssignment a
            JOIN core.Role r ON r.Id = a.RoleId AND r.TenantId = @tenantId AND r.IsDeleted = 0
            JOIN core.RolePermission rp ON rp.RoleId = a.RoleId
            JOIN core.Permission p ON p.Id = rp.PermissionId AND p.PermissionCode = @permission
            JOIN core.AppUser u ON u.Id = @userId AND u.TenantId = @tenantId
            WHERE a.TenantId = @tenantId AND a.IsDeleted = 0
              AND u.IsDeleted = 0 AND u.Status = N'ACTIVE' AND u.IsLocked = 0 AND u.UserType = N'INTERNAL'
              AND (a.UserId = u.Id OR a.GroupId IN (SELECT gm.GroupId FROM core.UserGroupMember gm WHERE gm.UserId = u.Id))
              AND (a.ValidFrom IS NULL OR a.ValidFrom <= @today) AND (a.ValidTo IS NULL OR a.ValidTo >= @today)
              AND EXISTS (SELECT 1 FROM core.UserCompany uc WHERE uc.UserId = u.Id AND uc.CompanyId = @companyId)
              AND (a.ScopeType = N'TENANT'
                   OR (a.ScopeType = N'COMPANY' AND a.CompanyId = @companyId)
                   OR (a.ScopeType = N'BRANCH' AND a.BranchId = @branchId)
                   OR (a.ScopeType = N'PROJECT' AND a.ProjectId = @projectId)
                   OR (a.ScopeType = N'ASSIGNED_PROJECTS' AND @projectId IS NOT NULL AND EXISTS (
                        SELECT 1 FROM prj.ProjectMember m WHERE m.ProjectId = @projectId AND m.UserId = u.Id AND m.IsActive = 1)))
            """, new { tenantId, userId, permission, companyId, branchId, projectId, today }) == 1;

    public Task<long?> ProjectManagerAsync(long tenantId, long projectId) =>
        FirstAsync<long?>("SELECT ProjectManagerUserId FROM prj.Project WHERE TenantId = @tenantId AND Id = @projectId", new { tenantId, projectId });

    public Task<long?> DepartmentHeadOfUserAsync(long tenantId, long userId) =>
        FirstAsync<long?>("SELECT d.HeadUserId FROM core.AppUser u JOIN core.Department d ON d.Id = u.DepartmentId WHERE u.TenantId = @tenantId AND u.Id = @userId", new { tenantId, userId });

    public Task<long?> ManagerAboveAsync(long tenantId, long userId, bool skipOwnDepartment) =>
        FirstAsync<long?>("""
            WITH chain AS (
                SELECT d.Id, d.ParentDepartmentId, d.HeadUserId, 0 AS Depth
                FROM core.AppUser u JOIN core.Department d ON d.Id = u.DepartmentId AND d.TenantId = u.TenantId
                WHERE u.TenantId = @tenantId AND u.Id = @userId
                UNION ALL
                SELECT p.Id, p.ParentDepartmentId, p.HeadUserId, c.Depth + 1
                FROM chain c JOIN core.Department p ON p.Id = c.ParentDepartmentId AND p.TenantId = @tenantId
                WHERE c.Depth < 20)
            SELECT TOP 1 c.HeadUserId FROM chain c
            JOIN core.AppUser h ON h.Id = c.HeadUserId AND h.Status = N'ACTIVE' AND h.IsDeleted = 0
            WHERE c.HeadUserId <> @userId AND (@skip = 0 OR c.Depth > 0)
            ORDER BY c.Depth
            """, new { tenantId, userId, skip = skipOwnDepartment });

    public async Task<IReadOnlyList<long>> DepartmentHeadsUpAsync(long tenantId, long userId) =>
        (await QueryAsync<long>("""
            WITH chain AS (
                SELECT d.Id, d.ParentDepartmentId, d.HeadUserId, 0 AS Depth
                FROM core.AppUser u JOIN core.Department d ON d.Id = u.DepartmentId AND d.TenantId = u.TenantId
                WHERE u.TenantId = @tenantId AND u.Id = @userId
                UNION ALL
                SELECT p.Id, p.ParentDepartmentId, p.HeadUserId, c.Depth + 1
                FROM chain c JOIN core.Department p ON p.Id = c.ParentDepartmentId AND p.TenantId = @tenantId
                WHERE c.Depth < 20)
            SELECT c.HeadUserId FROM chain c
            JOIN core.AppUser h ON h.Id = c.HeadUserId AND h.Status = N'ACTIVE' AND h.IsDeleted = 0
            ORDER BY c.Depth
            """, new { tenantId, userId })).ToList();

    public Task<long?> UserDepartmentAsync(long tenantId, long userId) =>
        FirstAsync<long?>("SELECT DepartmentId FROM core.AppUser WHERE TenantId = @tenantId AND Id = @userId", new { tenantId, userId });

    public Task SetSubjectSnapshotAsync(long instanceId, string json) =>
        ExecAsync("UPDATE wf.WorkflowInstance SET SubjectSnapshotJson = @json WHERE Id = @instanceId", new { instanceId, json });

    public Task SetRouteAsync(long instanceId, string json) =>
        ExecAsync("UPDATE wf.WorkflowInstance SET RouteJson = @json WHERE Id = @instanceId", new { instanceId, json });

    public Task<string?> GetRouteAsync(long instanceId) =>
        FirstAsync<string?>("SELECT RouteJson FROM wf.WorkflowInstance WHERE Id = @instanceId", new { instanceId });

    public async Task<WorkflowGraph?> GetGraphAsync(long definitionId) =>
        GraphRules.Parse(await FirstAsync<string?>("SELECT GraphJson FROM wf.WorkflowDefinition WHERE Id = @definitionId", new { definitionId }));

    public Task<string?> GetSubjectSnapshotAsync(long instanceId) =>
        FirstAsync<string?>("SELECT SubjectSnapshotJson FROM wf.WorkflowInstance WHERE Id = @instanceId", new { instanceId });

    private sealed record NameRow(long Id, string Name);

    public async Task<IReadOnlyDictionary<long, string>> NamesAsync(long tenantId, string kind, IReadOnlyCollection<long> ids)
    {
        if (ids.Count == 0) return new Dictionary<long, string>();
        var sql = kind switch
        {
            "user" => "SELECT Id, FullName AS Name FROM core.AppUser WHERE TenantId = @tenantId AND IsDeleted = 0 AND Id IN @ids",
            "project" => "SELECT Id, ProjectCode + N' – ' + ProjectName AS Name FROM prj.Project WHERE TenantId = @tenantId AND IsDeleted = 0 AND Id IN @ids",
            "department" => "SELECT Id, DepartmentName AS Name FROM core.Department WHERE TenantId = @tenantId AND IsDeleted = 0 AND Id IN @ids",
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
        return (await QueryAsync<NameRow>(sql, new { tenantId, ids })).ToDictionary(x => x.Id, x => x.Name);
    }

    public async Task<IReadOnlyList<SimulationDocument>> SimulationDocumentsAsync(long tenantId, string documentType, string? search) =>
        (await QueryAsync<SimulationDocument>("""
            SELECT TOP (20) i.DocumentId, i.DocumentNo, i.Title, i.Amount, i.Status, i.SubmittedAt
            FROM wf.WorkflowInstance i
            WHERE i.TenantId = @tenantId AND i.DocumentType = @documentType AND i.IsDeleted = 0
              AND i.Id = (SELECT MAX(x.Id) FROM wf.WorkflowInstance x WHERE x.TenantId = i.TenantId AND x.DocumentType = i.DocumentType AND x.DocumentId = i.DocumentId)
              AND (@search IS NULL OR i.Title LIKE @search OR i.DocumentNo LIKE @search)
            ORDER BY i.SubmittedAt DESC, i.Id DESC
            """, new { tenantId, documentType, search = Like(search) })).ToList();

    public Task<long?> ActiveDelegateAsync(long tenantId, long fromUserId, string documentType, DateOnly today) =>
        FirstAsync<long?>("""
            SELECT TOP 1 d.ToUserId FROM wf.ApprovalDelegation d JOIN core.AppUser u ON u.Id = d.ToUserId AND u.Status = N'ACTIVE' AND u.IsDeleted = 0
            WHERE d.TenantId = @tenantId AND d.FromUserId = @fromUserId AND d.IsActive = 1 AND d.IsDeleted = 0
              AND @today BETWEEN d.StartDate AND d.EndDate AND (d.DocumentType IS NULL OR d.DocumentType = @documentType)
            ORDER BY CASE WHEN d.DocumentType IS NULL THEN 1 ELSE 0 END, d.Id DESC
            """, new { tenantId, fromUserId, documentType, today });

    public async Task<IReadOnlyList<UserPick>> DelegateCandidatesAsync(long tenantId, long companyId, long exceptUserId, string? search) =>
        (await QueryAsync<UserPick>("""
            SELECT TOP (20) u.Id, u.FullName, u.UserName FROM core.AppUser u
            WHERE u.TenantId = @tenantId AND u.Id <> @exceptUserId AND u.IsDeleted = 0 AND u.Status = N'ACTIVE' AND u.IsLocked = 0 AND u.UserType = N'INTERNAL'
              AND EXISTS (SELECT 1 FROM core.UserCompany uc WHERE uc.UserId = u.Id AND uc.CompanyId = @companyId)
              AND (@search IS NULL OR u.FullName LIKE @search OR u.UserName LIKE @search)
            ORDER BY u.FullName
            """, new { tenantId, companyId, exceptUserId, search = Like(search) })).ToList();

    public async Task<bool> IsActiveInternalUserAsync(long tenantId, long userId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM core.AppUser WHERE TenantId = @tenantId AND Id = @userId AND IsDeleted = 0 AND Status = N'ACTIVE' AND IsLocked = 0 AND UserType = N'INTERNAL'",
            new { tenantId, userId }) > 0;

    public async Task<bool> UserInCompanyAsync(long tenantId, long userId, long companyId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM core.UserCompany WHERE TenantId = @tenantId AND UserId = @userId AND CompanyId = @companyId",
            new { tenantId, userId, companyId }) > 0;

    public async Task<bool> UsersShareCompanyAsync(long tenantId, long a, long b) =>
        await ScalarAsync<int>("""
            SELECT COUNT(*) FROM core.UserCompany x JOIN core.UserCompany y ON y.CompanyId = x.CompanyId AND y.TenantId = x.TenantId
            WHERE x.TenantId = @tenantId AND x.UserId = @a AND y.UserId = @b
            """, new { tenantId, a, b }) > 0;

    public async Task<PagedResult<TaskListItem>> ListTasksAsync(long tenantId, long userId, TaskQuery q, DateTime now)
    {
        var done = string.Equals(q.Box, "done", StringComparison.OrdinalIgnoreCase);
        var where = $"""
            t.TenantId = @tenantId AND t.AssigneeUserId = @userId AND {(done ? "t.Status IN (N'APPROVED', N'REJECTED', N'RETURNED')" : "t.Status = N'PENDING' AND i.Status = N'PENDING'")}
            AND (@search IS NULL OR i.Title LIKE @search OR i.DocumentNo LIKE @search)
            AND (@documentType IS NULL OR i.DocumentType = @documentType)
            AND (@overdue = 0 OR (t.Status = N'PENDING' AND t.DueAt < @now))
            """;
        var p = new { tenantId, userId, now, search = Like(q.Search), documentType = string.IsNullOrWhiteSpace(q.DocumentType) ? null : q.DocumentType, overdue = q.Overdue == true, q.Offset, q.PageSize };
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) FROM wf.WorkflowTask t JOIN wf.WorkflowInstance i ON i.Id = t.InstanceId WHERE {where}", p);
        var items = await QueryAsync<TaskListItem>($"""
            SELECT t.Id AS TaskId, i.Id AS InstanceId, i.DocumentType, i.DocumentId, i.DocumentNo, i.Title, i.Amount, i.ProjectId, pr.ProjectName,
                   t.StepNo, s.StepName, su.FullName AS SubmittedByName, i.SubmittedAt, t.DueAt,
                   CAST(CASE WHEN t.Status = N'PENDING' AND t.DueAt < @now THEN 1 ELSE 0 END AS bit) AS IsOverdue, t.Status, t.DelegatedFromUserId,
                   s.AllowReturn, s.AllowDelegate, s.RequireCommentOnReject
            FROM wf.WorkflowTask t
            JOIN wf.WorkflowInstance i ON i.Id = t.InstanceId
            JOIN wf.WorkflowStep s ON s.Id = t.StepId
            JOIN core.AppUser su ON su.Id = i.SubmittedBy
            LEFT JOIN prj.Project pr ON pr.Id = i.ProjectId
            WHERE {where}
            ORDER BY {(done ? "t.ActedAt DESC" : "CASE WHEN t.DueAt IS NULL THEN 1 ELSE 0 END, t.DueAt, i.SubmittedAt")}, t.Id
            OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<TaskListItem>(items.ToList(), q.Page, q.PageSize, total);
    }

    private sealed record DetailRow(long Id, string DocumentType, long DocumentId, string? DocumentNo, string? Title, decimal? Amount, long? ProjectId,
        int CurrentStepNo, string Status, long SubmittedBy, string SubmittedByName, DateTime SubmittedAt, DateTime? CompletedAt);

    public async Task<InstanceDetail?> GetInstanceDetailAsync(long tenantId, long instanceId)
    {
        using var grid = await MultiAsync("""
            SELECT i.Id, i.DocumentType, i.DocumentId, i.DocumentNo, i.Title, i.Amount, i.ProjectId, i.CurrentStepNo, i.Status, i.SubmittedBy,
                   u.FullName AS SubmittedByName, i.SubmittedAt, i.CompletedAt
            FROM wf.WorkflowInstance i JOIN core.AppUser u ON u.Id = i.SubmittedBy WHERE i.TenantId = @tenantId AND i.Id = @instanceId;
            SELECT t.Id, t.StepNo, s.StepName, t.AssigneeUserId, u.FullName AS AssigneeName, t.Status, t.DueAt, t.ActedAt, t.Comment, t.IsSuperseded
            FROM wf.WorkflowTask t JOIN wf.WorkflowStep s ON s.Id = t.StepId JOIN core.AppUser u ON u.Id = t.AssigneeUserId
            WHERE t.InstanceId = @instanceId ORDER BY t.StepNo, t.Id;
            SELECT h.Id, h.CreatedAt, h.Action, h.ActorUserId, u.FullName AS ActorName, h.Comment, t.StepNo
            FROM wf.WorkflowHistory h LEFT JOIN core.AppUser u ON u.Id = h.ActorUserId LEFT JOIN wf.WorkflowTask t ON t.Id = h.TaskId
            WHERE h.InstanceId = @instanceId ORDER BY h.Id;
            """, new { tenantId, instanceId });
        var d = await grid.ReadFirstOrDefaultAsync<DetailRow>();
        if (d is null) return null;
        var tasks = (await grid.ReadAsync<TaskDetailItem>()).ToList();
        var history = (await grid.ReadAsync<HistoryItem>()).ToList();
        return new InstanceDetail(d.Id, d.DocumentType, d.DocumentId, d.DocumentNo, d.Title, d.Amount, d.ProjectId, d.CurrentStepNo, d.Status, d.SubmittedBy,
            d.SubmittedByName, d.SubmittedAt, d.CompletedAt, tasks, history);
    }

    public async Task<bool> UserParticipatesAsync(long instanceId, long userId) =>
        await ScalarAsync<int>("""
            SELECT COUNT(*) FROM wf.WorkflowInstance i WHERE i.Id = @instanceId
              AND (i.SubmittedBy = @userId OR EXISTS (SELECT 1 FROM wf.WorkflowTask t WHERE t.InstanceId = i.Id AND (t.AssigneeUserId = @userId OR t.DelegatedFromUserId = @userId)))
            """, new { instanceId, userId }) > 0;
}
