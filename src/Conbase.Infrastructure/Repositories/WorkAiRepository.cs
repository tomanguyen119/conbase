using Conbase.Application.Abstractions;
using Conbase.Application.Work;
using Conbase.Infrastructure.Data;
using Dapper;

namespace Conbase.Infrastructure.Repositories;

/// <summary>Work Management AI drafts (V088) and the tenant switch on ai.Setting. Every query is bound to the tenant (and company) of the caller.</summary>
public sealed class WorkAiRepository(IDbSession db) : RepositoryBase(db), IWorkAiRepository
{
    public Task<bool?> TenantSwitchAsync(long tenantId) =>
        ScalarAsync<bool?>("SELECT WorkAssistEnabled FROM ai.Setting WHERE TenantId = @tenantId", new { tenantId });

    public Task SetTenantSwitchAsync(long tenantId, bool? enabled) => ExecAsync("""
        UPDATE ai.Setting WITH (UPDLOCK, HOLDLOCK) SET WorkAssistEnabled = @enabled, UpdatedAt = SYSUTCDATETIME() WHERE TenantId = @tenantId;
        IF @@ROWCOUNT = 0
            INSERT ai.Setting (TenantId, WorkAssistEnabled, UpdatedAt) VALUES (@tenantId, @enabled, SYSUTCDATETIME());
        """, new { tenantId, enabled });

    public Task<long> InsertAsync(WorkDraftInsert d) => ScalarAsync<long>("""
        INSERT ai.WorkDraft (TenantId, CompanyId, ProjectId, TaskId, DraftType, PromptVersion, FactsJson, OutputJson, WarningsJson, ProviderId, Model,
                             TokensIn, TokensOut, CreatedBy)
        OUTPUT INSERTED.Id
        VALUES (@TenantId, @CompanyId, @ProjectId, @TaskId, @DraftType, @PromptVersion, @FactsJson, @OutputJson, @WarningsJson, @ProviderId, @Model,
                @TokensIn, @TokensOut, @UserId)
        """, d);

    public Task<WorkDraftRow?> GetAsync(long tenantId, long companyId, long id) => FirstAsync<WorkDraftRow>($"""
        SELECT d.Id, d.TenantId, d.CompanyId, d.ProjectId, d.TaskId, d.DraftType, d.PromptVersion, d.FactsJson, d.OutputJson, d.WarningsJson, d.Status, d.Model,
               d.CreatedBy, c.FullName AS CreatedByName, d.CreatedAt, a.FullName AS AppliedByName, d.AppliedAt, d.AppliedJson, d.DiscardedAt,
               CASE WHEN d.TaskId IS NOT NULL THEN ISNULL(t.TaskNo + N' – ', N'') + t.Title ELSE p.ProjectCode + N' – ' + p.ProjectName END AS SourceLabel,
               {RowVersionB64("d.RowVersion")} AS RowVersion
        FROM ai.WorkDraft d
        JOIN core.AppUser c ON c.Id = d.CreatedBy
        JOIN prj.Project p ON p.Id = d.ProjectId
        LEFT JOIN prj.ProjectTask t ON t.Id = d.TaskId
        LEFT JOIN core.AppUser a ON a.Id = d.AppliedBy
        WHERE d.Id = @id AND d.TenantId = @tenantId AND d.CompanyId = @companyId
        """, new { tenantId, companyId, id });

    public async Task<IReadOnlyList<WorkAiDraftListItem>> ListAsync(long tenantId, long companyId, long userId, WorkAiDraftQuery q, int take) =>
        (await QueryAsync<WorkAiDraftListItem>("""
            SELECT TOP (@take) d.Id, d.DraftType, d.ProjectId, d.TaskId,
                   CASE WHEN d.TaskId IS NOT NULL THEN ISNULL(t.TaskNo + N' – ', N'') + t.Title ELSE p.ProjectCode + N' – ' + p.ProjectName END AS SourceLabel,
                   d.Status, d.CreatedAt, d.AppliedAt
            FROM ai.WorkDraft d
            JOIN prj.Project p ON p.Id = d.ProjectId
            LEFT JOIN prj.ProjectTask t ON t.Id = d.TaskId
            WHERE d.TenantId = @tenantId AND d.CompanyId = @companyId AND d.CreatedBy = @userId
              AND (@ProjectId IS NULL OR d.ProjectId = @ProjectId) AND (@TaskId IS NULL OR d.TaskId = @TaskId)
              AND (@DraftType IS NULL OR d.DraftType = @DraftType)
            ORDER BY d.CreatedAt DESC, d.Id DESC
            """, new { tenantId, companyId, userId, take, q.ProjectId, q.TaskId, q.DraftType })).AsList();

    public async Task<bool> MarkAppliedAsync(long id, byte[] rowVersion, long userId, string appliedJson) => await ExecAsync("""
        UPDATE ai.WorkDraft SET Status = N'APPLIED', AppliedBy = @userId, AppliedAt = SYSUTCDATETIME(), AppliedJson = @appliedJson
        WHERE Id = @id AND Status = N'DRAFT' AND RowVersion = @rowVersion
        """, new { id, rowVersion, userId, appliedJson }) == 1;

    public async Task<bool> MarkDiscardedAsync(long id, byte[] rowVersion, long userId) => await ExecAsync("""
        UPDATE ai.WorkDraft SET Status = N'DISCARDED', DiscardedBy = @userId, DiscardedAt = SYSUTCDATETIME()
        WHERE Id = @id AND Status = N'DRAFT' AND RowVersion = @rowVersion
        """, new { id, rowVersion, userId }) == 1;

    public async Task<IReadOnlyDictionary<long, string>> OpenPrioritiesAsync(long tenantId, long projectId) =>
        (await QueryAsync<(long Id, string Priority)>("""
            SELECT Id, Priority FROM prj.ProjectTask
            WHERE ProjectId = @projectId AND TenantId = @tenantId AND IsDeleted = 0 AND Status IN (N'TODO', N'IN_PROGRESS')
            """, new { tenantId, projectId })).ToDictionary(x => x.Id, x => x.Priority);
}
