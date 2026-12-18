using Conbase.Application.Abstractions;
using Conbase.Application.Work;
using Conbase.Infrastructure.Data;
using Conbase.Infrastructure.Services;
using Conbase.Shared;
using Dapper;

namespace Conbase.Infrastructure.Repositories;

/// <summary>prj.TaskLink (V089) and the read-only view of the linked business records, each read from its own table (nothing is copied).</summary>
public sealed class WorkLinkRepository(IDbSession db) : RepositoryBase(db), IWorkLinkRepository
{
    private async Task<IReadOnlyList<T>> Q<T>(string sql, object? p = null) => (await QueryAsync<T>(sql, p)).AsList();

    private const string OpenCats = "(N'TODO', N'IN_PROGRESS')";

    // One SELECT per linkable record kind, same aliased column list (= LinkedRecord). Only fixed SQL from this whitelist is ever used – the entity
    // name coming from a request is looked up here, never concatenated.
    private static readonly Dictionary<string, string> Sources = new()
    {
        ["ops.FieldIssue"] = "SELECT f.Id AS EntityId, f.TenantId AS TenantId, f.CompanyId AS CompanyId, CAST(f.ProjectId AS bigint) AS ProjectId, CAST(f.IssueNo AS nvarchar(120)) AS Code, CAST(f.Title AS nvarchar(300)) AS Title, CAST(f.Status AS nvarchar(30)) AS Status, f.DueDate AS DueDate, f.WbsItemId AS WbsItemId, f.AssigneeUserId AS AssigneeUserId, CAST(f.Severity AS nvarchar(30)) AS Severity, f.IsDeleted AS IsDeleted FROM ops.FieldIssue f",
        ["ops.NonConformance"] = "SELECT n.Id AS EntityId, n.TenantId AS TenantId, n.CompanyId AS CompanyId, CAST(n.ProjectId AS bigint) AS ProjectId, CAST(n.NcrNo AS nvarchar(120)) AS Code, CAST(LEFT(n.Description, 255) AS nvarchar(300)) AS Title, CAST(n.Status AS nvarchar(30)) AS Status, n.DueDate AS DueDate, i.WbsItemId AS WbsItemId, CAST(NULL AS bigint) AS AssigneeUserId, CAST(n.Severity AS nvarchar(30)) AS Severity, n.IsDeleted AS IsDeleted FROM ops.NonConformance n LEFT JOIN ops.QualityInspection i ON i.Id = n.InspectionId",
        ["ops.QualityInspection"] = "SELECT q.Id AS EntityId, q.TenantId AS TenantId, q.CompanyId AS CompanyId, CAST(q.ProjectId AS bigint) AS ProjectId, CAST(q.InspectionNo AS nvarchar(120)) AS Code, CAST(ISNULL(LEFT(q.Findings, 255), q.InspectionType) AS nvarchar(300)) AS Title, CAST(CASE WHEN q.Status = N'DONE' THEN q.Result ELSE q.Status END AS nvarchar(30)) AS Status, q.InspectionDate AS DueDate, q.WbsItemId AS WbsItemId, q.InspectorUserId AS AssigneeUserId, CAST(NULL AS nvarchar(30)) AS Severity, q.IsDeleted AS IsDeleted FROM ops.QualityInspection q",
        ["ops.SafetyRecord"] = "SELECT s.Id AS EntityId, s.TenantId AS TenantId, s.CompanyId AS CompanyId, CAST(s.ProjectId AS bigint) AS ProjectId, CAST(CONCAT(N'AT-', s.Id) AS nvarchar(120)) AS Code, CAST(LEFT(s.Description, 255) AS nvarchar(300)) AS Title, CAST(s.Status AS nvarchar(30)) AS Status, s.RecordDate AS DueDate, CAST(NULL AS bigint) AS WbsItemId, CAST(NULL AS bigint) AS AssigneeUserId, CAST(s.Severity AS nvarchar(30)) AS Severity, s.IsDeleted AS IsDeleted FROM ops.SafetyRecord s",
        ["ops.SiteDiary"] = "SELECT d.Id AS EntityId, d.TenantId AS TenantId, d.CompanyId AS CompanyId, CAST(d.ProjectId AS bigint) AS ProjectId, CAST(CONCAT(N'NK ', CONVERT(nvarchar(10), d.DiaryDate, 103)) AS nvarchar(120)) AS Code, CAST(ISNULL(LEFT(d.WorkSummary, 255), N'Nhật ký công trường') AS nvarchar(300)) AS Title, CAST(d.Status AS nvarchar(30)) AS Status, d.DiaryDate AS DueDate, CAST(NULL AS bigint) AS WbsItemId, CAST(NULL AS bigint) AS AssigneeUserId, CAST(NULL AS nvarchar(30)) AS Severity, d.IsDeleted AS IsDeleted FROM ops.SiteDiary d",
        ["ops.ProgressEntry"] = "SELECT e.Id AS EntityId, e.TenantId AS TenantId, e.CompanyId AS CompanyId, CAST(e.ProjectId AS bigint) AS ProjectId, CAST(ISNULL(w.WbsCode, CONCAT(N'TĐ-', e.Id)) AS nvarchar(120)) AS Code, CAST(CONCAT(w.WbsName, N' – ', CAST(CAST(ISNULL(e.ProgressPercent, 0) AS decimal(9,2)) AS nvarchar(20)), N'%') AS nvarchar(300)) AS Title, CAST(e.Status AS nvarchar(30)) AS Status, e.EntryDate AS DueDate, e.WbsItemId AS WbsItemId, e.ReportedBy AS AssigneeUserId, CAST(NULL AS nvarchar(30)) AS Severity, e.IsDeleted AS IsDeleted FROM ops.ProgressEntry e LEFT JOIN prj.WbsItem w ON w.Id = e.WbsItemId",
        ["ctr.Contract"] = "SELECT c.Id AS EntityId, c.TenantId AS TenantId, c.CompanyId AS CompanyId, CAST(c.ProjectId AS bigint) AS ProjectId, CAST(c.ContractNo AS nvarchar(120)) AS Code, CAST(c.ContractName AS nvarchar(300)) AS Title, CAST(c.Status AS nvarchar(30)) AS Status, c.ExpiryDate AS DueDate, CAST(NULL AS bigint) AS WbsItemId, c.OwnerUserId AS AssigneeUserId, CAST(NULL AS nvarchar(30)) AS Severity, c.IsDeleted AS IsDeleted FROM ctr.Contract c",
        ["ctr.Obligation"] = "SELECT o.Id AS EntityId, o.TenantId AS TenantId, o.CompanyId AS CompanyId, CAST(o.ProjectId AS bigint) AS ProjectId, CAST(c.ContractNo AS nvarchar(120)) AS Code, CAST(o.Title AS nvarchar(300)) AS Title, CAST(o.Status AS nvarchar(30)) AS Status, o.DueDate AS DueDate, CAST(NULL AS bigint) AS WbsItemId, o.ResponsibleUserId AS AssigneeUserId, CAST(NULL AS nvarchar(30)) AS Severity, CAST(CASE WHEN o.IsDeleted = 1 OR c.IsDeleted = 1 THEN 1 ELSE 0 END AS bit) AS IsDeleted FROM ctr.Obligation o JOIN ctr.Contract c ON c.Id = o.ContractId",
        ["est.BoqItem"] = "SELECT i.Id AS EntityId, i.TenantId AS TenantId, b.CompanyId AS CompanyId, b.ProjectId AS ProjectId, CAST(CONCAT(b.BoqNo, N' / ', i.ItemNo) AS nvarchar(120)) AS Code, CAST(LEFT(i.Description, 255) AS nvarchar(300)) AS Title, CAST(b.Status AS nvarchar(30)) AS Status, CAST(NULL AS date) AS DueDate, i.WbsItemId AS WbsItemId, CAST(NULL AS bigint) AS AssigneeUserId, CAST(NULL AS nvarchar(30)) AS Severity, b.IsDeleted AS IsDeleted FROM est.BoqItem i JOIN est.Boq b ON b.Id = i.BoqId",
        ["pur.PurchaseRequest"] = "SELECT r.Id AS EntityId, r.TenantId AS TenantId, r.CompanyId AS CompanyId, CAST(r.ProjectId AS bigint) AS ProjectId, CAST(r.PrNo AS nvarchar(120)) AS Code, CAST(ISNULL(LEFT(r.Purpose, 255), N'Đề nghị mua') AS nvarchar(300)) AS Title, CAST(r.Status AS nvarchar(30)) AS Status, r.RequiredDate AS DueDate, CAST(NULL AS bigint) AS WbsItemId, r.RequestedBy AS AssigneeUserId, CAST(NULL AS nvarchar(30)) AS Severity, r.IsDeleted AS IsDeleted FROM pur.PurchaseRequest r",
        ["pur.PurchaseOrder"] = "SELECT o.Id AS EntityId, o.TenantId AS TenantId, o.CompanyId AS CompanyId, CAST(o.ProjectId AS bigint) AS ProjectId, CAST(o.PoNo AS nvarchar(120)) AS Code, CAST(ISNULL(pa.PartnerName, N'Đơn mua hàng') AS nvarchar(300)) AS Title, CAST(o.Status AS nvarchar(30)) AS Status, o.ExpectedDeliveryDate AS DueDate, CAST(NULL AS bigint) AS WbsItemId, CAST(NULL AS bigint) AS AssigneeUserId, CAST(NULL AS nvarchar(30)) AS Severity, o.IsDeleted AS IsDeleted FROM pur.PurchaseOrder o LEFT JOIN core.Partner pa ON pa.Id = o.SupplierPartnerId",
        ["acp.Acceptance"] = "SELECT a.Id AS EntityId, a.TenantId AS TenantId, a.CompanyId AS CompanyId, CAST(a.ProjectId AS bigint) AS ProjectId, CAST(a.AcceptanceNo AS nvarchar(120)) AS Code, CAST(CONCAT(N'Nghiệm thu ngày ', CONVERT(nvarchar(10), a.AcceptanceDate, 103)) AS nvarchar(300)) AS Title, CAST(a.Status AS nvarchar(30)) AS Status, CAST(NULL AS date) AS DueDate, a.WbsItemId AS WbsItemId, CAST(NULL AS bigint) AS AssigneeUserId, CAST(NULL AS nvarchar(30)) AS Severity, a.IsDeleted AS IsDeleted FROM acp.Acceptance a",
    };

    private static string Source(string entityName) =>
        Sources.TryGetValue(entityName, out var sql) ? sql : throw ValidationException.For("entityName", "Loại bản ghi không được liên kết với công việc.");

    public async Task<IReadOnlyList<LinkedRecord>> RecordsAsync(long tenantId, string entityName, IReadOnlyCollection<long> ids)
    {
        if (ids.Count == 0) return [];
        return await Q<LinkedRecord>($"""
            SELECT x.EntityId, x.TenantId, x.CompanyId, x.ProjectId, x.Code, x.Title, x.Status, x.DueDate, x.WbsItemId, x.AssigneeUserId, x.Severity, x.IsDeleted
            FROM ({Source(entityName)}) x
            WHERE x.TenantId = @tenantId AND x.EntityId IN @ids
            """, new { tenantId, ids = ids.Distinct().ToArray() });
    }

    public async Task<IReadOnlyList<LinkedRecord>> SearchAsync(long tenantId, long companyId, string entityName, long projectId, string? search, int max) =>
        await Q<LinkedRecord>($"""
            SELECT TOP (@max) x.EntityId, x.TenantId, x.CompanyId, x.ProjectId, x.Code, x.Title, x.Status, x.DueDate, x.WbsItemId, x.AssigneeUserId, x.Severity,
                   x.IsDeleted
            FROM ({Source(entityName)}) x
            WHERE x.TenantId = @tenantId AND x.CompanyId = @companyId AND x.ProjectId = @projectId AND x.IsDeleted = 0
              AND (@search IS NULL OR x.Code LIKE @search OR x.Title LIKE @search)
            ORDER BY x.EntityId DESC
            """, new { tenantId, companyId, projectId, search = Like(search), max });

    // ---- links -------------------------------------------------------------------------------------------------------------------------

    public async Task<IReadOnlyList<TaskLinkRow>> LinksAsync(long taskId) => await Q<TaskLinkRow>("""
        SELECT l.Id, l.TaskId, l.EntityName, l.EntityId, l.LinkKind, l.LastSeenStatus, l.CreatedBy, u.FullName AS CreatedByName, l.CreatedAt
        FROM prj.TaskLink l LEFT JOIN core.AppUser u ON u.Id = l.CreatedBy
        WHERE l.TaskId = @taskId ORDER BY l.CreatedAt, l.Id
        """, new { taskId });

    public Task<int> LinkCountAsync(long taskId) => ScalarAsync<int>("SELECT COUNT(*) FROM prj.TaskLink WHERE TaskId = @taskId", new { taskId });

    public Task<long?> LinkIdAsync(long taskId, string entityName, long entityId) => FirstAsync<long?>(
        "SELECT Id FROM prj.TaskLink WHERE TaskId = @taskId AND EntityName = @entityName AND EntityId = @entityId", new { taskId, entityName, entityId });

    public async Task<long> InsertAsync(long tenantId, long companyId, long projectId, long taskId, string entityName, long entityId, string kind,
        string? clientRequestId, string? status, long userId)
    {
        try
        {
            return await ScalarAsync<long>("""
                INSERT prj.TaskLink (TenantId, CompanyId, ProjectId, TaskId, EntityName, EntityId, LinkKind, ClientRequestId, LastSeenStatus, LastSeenAt, CreatedBy)
                OUTPUT INSERTED.Id
                VALUES (@tenantId, @companyId, @projectId, @taskId, @entityName, @entityId, @kind, @clientRequestId, @status, SYSUTCDATETIME(), @userId)
                """, new { tenantId, companyId, projectId, taskId, entityName, entityId, kind, clientRequestId, status, userId });
        }
        catch (Microsoft.Data.SqlClient.SqlException ex) when (ex.Number is 2601 or 2627)
        {
            throw new ConflictException("Liên kết hoặc yêu cầu này đã được ghi nhận.", "LINK_EXISTS");
        }
    }

    public Task DeleteAsync(long linkId) => ExecAsync("DELETE prj.TaskLink WHERE Id = @linkId", new { linkId });

    public async Task<(long TaskId, string EntityName, long EntityId, long CreatedBy)?> ByClientRequestAsync(long tenantId, string clientRequestId)
    {
        var rows = await Q<(long, string, long, long)>(
            "SELECT TaskId, EntityName, EntityId, CreatedBy FROM prj.TaskLink WHERE TenantId = @tenantId AND ClientRequestId = @clientRequestId",
            new { tenantId, clientRequestId });
        return rows.Count == 0 ? null : rows[0];
    }

    /// <summary>Tasks linked to a record that the caller may see (project in scope, or a task the caller takes part in); deleted tasks never.</summary>
    public async Task<IReadOnlyList<RecordTaskDto>> TasksOfRecordAsync(long tenantId, long companyId, string entityName, long entityId, ProjectScope scope,
        long userId, DateOnly today) =>
        await Q<RecordTaskDto>($"""
            SELECT t.Id AS TaskId, t.TaskNo, t.Title, t.StatusCode, ISNULL(s.StatusName, t.StatusCode) AS StatusName, t.Status AS Category,
                   a.FullName AS AssigneeName, t.DueDate, t.ProgressPercent,
                   CAST(CASE WHEN t.Status IN {OpenCats} AND t.DueDate < @today THEN 1 ELSE 0 END AS bit) AS Overdue, l.LinkKind
            FROM prj.TaskLink l
            JOIN prj.ProjectTask t ON t.Id = l.TaskId
            JOIN prj.Project p ON p.Id = t.ProjectId
            LEFT JOIN prj.TaskStatus s ON s.TenantId = t.TenantId AND s.StatusCode = t.StatusCode
            LEFT JOIN core.AppUser a ON a.Id = t.AssigneeUserId
            WHERE l.TenantId = @tenantId AND l.EntityName = @entityName AND l.EntityId = @entityId
              AND t.TenantId = @tenantId AND t.CompanyId = @companyId AND t.IsDeleted = 0 AND p.IsDeleted = 0
              AND (t.AssigneeUserId = @userId OR EXISTS (SELECT 1 FROM prj.TaskMember im WHERE im.TaskId = t.Id AND im.UserId = @userId)
                   OR {ScopeSql.ProjectPredicate})
            ORDER BY CASE WHEN t.Status IN {OpenCats} THEN 0 ELSE 1 END, t.DueDate, t.Id
            """, ScopeSql.Params(scope, userId, new { tenantId, companyId, entityName, entityId, userId, today }));

    // ---- WBS roll-up ---------------------------------------------------------------------------------------------------------------------

    public async Task<IReadOnlyList<WbsTaskRollup>> WbsRollupAsync(long tenantId, long projectId, long? wbsItemId) => await Q<WbsTaskRollup>("""
        SELECT w.Id AS WbsItemId, w.WbsCode, w.WbsName,
               CAST(CASE WHEN EXISTS (SELECT 1 FROM prj.WbsItem c WHERE c.ParentId = w.Id) THEN 0 ELSE 1 END AS bit) AS IsLeaf,
               CAST(w.Status AS nvarchar(30)) AS WbsStatus,
               COUNT(*) AS TaskCount, SUM(CASE WHEN t.Status = N'DONE' THEN 1 ELSE 0 END) AS DoneCount
        FROM prj.ProjectTask t JOIN prj.WbsItem w ON w.Id = t.WbsItemId AND w.ProjectId = t.ProjectId
        WHERE t.TenantId = @tenantId AND t.ProjectId = @projectId AND t.IsDeleted = 0 AND t.Status <> N'CANCELLED'
          AND (@wbsItemId IS NULL OR t.WbsItemId = @wbsItemId)
        GROUP BY w.Id, w.WbsCode, w.WbsName, w.Status
        ORDER BY w.WbsCode
        """, new { tenantId, projectId, wbsItemId });

    public async Task<IReadOnlyList<long>> WbsTaskIdsAsync(long tenantId, long projectId, long wbsItemId) => await Q<long>("""
        SELECT t.Id FROM prj.ProjectTask t
        WHERE t.TenantId = @tenantId AND t.ProjectId = @projectId AND t.WbsItemId = @wbsItemId AND t.IsDeleted = 0 AND t.Status = N'DONE'
        ORDER BY t.Id
        """, new { tenantId, projectId, wbsItemId });

    // ---- status watch --------------------------------------------------------------------------------------------------------------------

    public async Task<IReadOnlyList<(long TenantId, long CompanyId)>> CompaniesWithWatchedLinksAsync() =>
        (await Q<(long, long)>($"""
            SELECT DISTINCT l.TenantId, l.CompanyId FROM prj.TaskLink l JOIN prj.ProjectTask t ON t.Id = l.TaskId
            WHERE t.IsDeleted = 0 AND t.Status IN {OpenCats}
            """)).ToList();

    public async Task<IReadOnlyList<LinkWatchRow>> WatchRowsAsync(long tenantId, long companyId, int max) => await Q<LinkWatchRow>($"""
        SELECT TOP (@max) l.Id AS LinkId, l.TenantId, l.TaskId, t.TaskNo, t.Title AS TaskTitle, l.EntityName, l.EntityId, l.LastSeenStatus, l.SeenChanges, t.AssigneeUserId
        FROM prj.TaskLink l JOIN prj.ProjectTask t ON t.Id = l.TaskId
        WHERE l.TenantId = @tenantId AND l.CompanyId = @companyId AND t.IsDeleted = 0 AND t.Status IN {OpenCats}
        ORDER BY l.LastSeenAt, l.Id
        """, new { tenantId, companyId, max });

    public Task MarkSeenAsync(long linkId, string status, DateTime at) =>
        ExecAsync("UPDATE prj.TaskLink SET LastSeenStatus = @status, LastSeenAt = @at, SeenChanges = SeenChanges + 1 WHERE Id = @linkId", new { linkId, status, at });
}
