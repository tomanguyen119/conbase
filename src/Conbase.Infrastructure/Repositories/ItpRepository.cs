using Conbase.Application.Abstractions;
using Conbase.Application.Quality;
using Conbase.Infrastructure.Data;
using Dapper;

namespace Conbase.Infrastructure.Repositories;

/// <summary>D6-05 (V127): ITP / điểm dừng – qa.InspectionTestPlan, qa.ItpItem và liên kết phiếu kiểm tra sẵn có (ops.QualityInspection.ItpItemId).</summary>
public sealed class ItpRepository(IDbSession db) : RepositoryBase(db), IItpRepository
{
    private async Task<IReadOnlyList<T>> Q<T>(string sql, object? p = null) => (await QueryAsync<T>(sql, p)).AsList();

    private static readonly string PlanSelect = $"""
        SELECT p.Id, p.CompanyId, p.ProjectId, pr.ProjectCode, p.WbsItemId, w.WbsCode, w.WbsName, p.WorkType, p.PlanCode, p.PlanName, p.Description,
               p.Status, p.ActivatedAt, ISNULL(p.UpdatedAt, p.CreatedAt) AS UpdatedAt, {RowVersionB64("p.RowVersion")} AS RowVersion
        FROM qa.InspectionTestPlan p
        LEFT JOIN prj.Project pr ON pr.Id = p.ProjectId
        LEFT JOIN prj.WbsItem w ON w.Id = p.WbsItemId
        """;

    public Task<IReadOnlyList<ItpPlanRow>> PlansAsync(long tenantId, long companyId, long? projectId, bool includeCompanyWide, bool includeProjects,
        bool activeOnly) => Q<ItpPlanRow>($"""
        {PlanSelect}
        WHERE p.TenantId = @tenantId AND p.CompanyId = @companyId AND p.IsDeleted = 0
          AND (@activeOnly = 0 OR p.Status = N'ACTIVE')
          AND ((@includeCompanyWide = 1 AND p.ProjectId IS NULL)
               OR (@includeProjects = 1 AND p.ProjectId IS NOT NULL AND (@projectId IS NULL OR p.ProjectId = @projectId)))
        ORDER BY CASE WHEN p.ProjectId IS NULL THEN 1 ELSE 0 END, p.PlanCode
        """, new { tenantId, companyId, projectId, includeCompanyWide, includeProjects, activeOnly });

    public Task<ItpPlanRow?> PlanAsync(long tenantId, long companyId, long id) => FirstAsync<ItpPlanRow>($"""
        {PlanSelect}
        WHERE p.Id = @id AND p.TenantId = @tenantId AND p.CompanyId = @companyId AND p.IsDeleted = 0
        """, new { tenantId, companyId, id });

    public Task<IReadOnlyList<ItpItemRow>> ItemsAsync(IReadOnlyCollection<long> planIds) => Q<ItpItemRow>("""
        SELECT Id, PlanId, SeqNo, StepName, AcceptanceCriteria, PointType, Parties, ProgressGate
        FROM qa.ItpItem WHERE PlanId IN @planIds AND IsDeleted = 0
        ORDER BY PlanId, SeqNo
        """, new { planIds });

    public async Task<bool> PlanCodeExistsAsync(long companyId, string code, long? exceptId) => await ScalarAsync<int>("""
        SELECT COUNT(*) FROM qa.InspectionTestPlan WITH (UPDLOCK, HOLDLOCK)
        WHERE CompanyId = @companyId AND PlanCode = @code AND IsDeleted = 0 AND (@exceptId IS NULL OR Id <> @exceptId)
        """, new { companyId, code, exceptId }) > 0;

    public Task<long> InsertPlanAsync(long tenantId, long companyId, ItpPlanInput p, long userId) => ScalarAsync<long>("""
        INSERT qa.InspectionTestPlan (TenantId, CompanyId, ProjectId, WbsItemId, WorkType, PlanCode, PlanName, Description, CreatedBy)
        OUTPUT INSERTED.Id
        VALUES (@tenantId, @companyId, @ProjectId, @WbsItemId, @WorkType, @PlanCode, @PlanName, @Description, @userId)
        """, new { tenantId, companyId, userId, p.ProjectId, p.WbsItemId, p.WorkType, p.PlanCode, p.PlanName, p.Description });

    public async Task<bool> UpdatePlanAsync(long id, ItpPlanInput p, byte[] rowVersion, long userId) => await ExecAsync("""
        UPDATE qa.InspectionTestPlan SET WbsItemId = @WbsItemId, WorkType = @WorkType, PlanCode = @PlanCode, PlanName = @PlanName, Description = @Description,
               UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
        WHERE Id = @id AND IsDeleted = 0 AND RowVersion = @rowVersion AND Status <> N'ACTIVE'
        """, new { id, rowVersion, userId, p.WbsItemId, p.WorkType, p.PlanCode, p.PlanName, p.Description }) == 1;

    public async Task<bool> SetPlanStatusAsync(long id, string from, string to, byte[] rowVersion, long userId) => await ExecAsync("""
        UPDATE qa.InspectionTestPlan SET Status = @to,
               ActivatedAt = CASE WHEN @to = N'ACTIVE' THEN SYSUTCDATETIME() ELSE ActivatedAt END,
               ActivatedBy = CASE WHEN @to = N'ACTIVE' THEN @userId ELSE ActivatedBy END,
               UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
        WHERE Id = @id AND IsDeleted = 0 AND Status = @from AND RowVersion = @rowVersion
        """, new { id, from, to, rowVersion, userId }) == 1;

    public async Task<bool> DeletePlanAsync(long id, byte[] rowVersion, long userId) => await ExecAsync("""
        UPDATE qa.ItpItem SET IsDeleted = 1, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
        WHERE PlanId = @id AND IsDeleted = 0 AND EXISTS (SELECT 1 FROM qa.InspectionTestPlan WHERE Id = @id AND RowVersion = @rowVersion AND Status = N'DRAFT');
        UPDATE qa.InspectionTestPlan SET IsDeleted = 1, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
        WHERE Id = @id AND IsDeleted = 0 AND RowVersion = @rowVersion AND Status = N'DRAFT';
        """, new { id, rowVersion, userId }) >= 1;

    public Task InsertItemAsync(long tenantId, long planId, ItpItemInput i, long userId) => ExecAsync("""
        INSERT qa.ItpItem (TenantId, PlanId, SeqNo, StepName, AcceptanceCriteria, PointType, Parties, ProgressGate, CreatedBy)
        VALUES (@tenantId, @planId, @SeqNo, @StepName, @AcceptanceCriteria, @PointType, @Parties, @ProgressGate, @userId)
        """, new { tenantId, planId, userId, i.SeqNo, i.StepName, i.AcceptanceCriteria, i.PointType, i.Parties, ProgressGate = i.ProgressGate ?? 100m });

    public Task UpdateItemAsync(long id, ItpItemInput i, long userId) => ExecAsync("""
        UPDATE qa.ItpItem SET SeqNo = @SeqNo, StepName = @StepName, AcceptanceCriteria = @AcceptanceCriteria, PointType = @PointType, Parties = @Parties,
               ProgressGate = @ProgressGate, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
        WHERE Id = @id AND IsDeleted = 0
        """, new { id, userId, i.SeqNo, i.StepName, i.AcceptanceCriteria, i.PointType, i.Parties, ProgressGate = i.ProgressGate ?? 100m });

    public Task SoftDeleteItemAsync(long id, long userId) =>
        ExecAsync("UPDATE qa.ItpItem SET IsDeleted = 1, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId WHERE Id = @id AND IsDeleted = 0", new { id, userId });

    public Task<IReadOnlyList<ItpWbsRow>> WbsAsync(long projectId) => Q<ItpWbsRow>("""
        SELECT Id, ParentId, WbsCode, WbsName, NodeType, Status FROM prj.WbsItem WHERE ProjectId = @projectId
        """, new { projectId });

    public Task<IReadOnlyList<ItpEvidenceRow>> EvidenceAsync(long projectId) => Q<ItpEvidenceRow>("""
        SELECT Id AS InspectionId, ItpItemId, WbsItemId, InspectionNo, InspectionDate, Status, Result
        FROM ops.QualityInspection
        WHERE ProjectId = @projectId AND ItpItemId IS NOT NULL AND WbsItemId IS NOT NULL AND IsDeleted = 0
        """, new { projectId });

    public Task<ItpInspectionRow?> InspectionAsync(long tenantId, long companyId, long id) => FirstAsync<ItpInspectionRow>("""
        SELECT i.Id, i.ProjectId, i.InspectionNo, i.WbsItemId, w.WbsCode, i.Status, i.Result, i.Findings, i.ItpItemId, it.StepName, it.PointType, p.PlanCode
        FROM ops.QualityInspection i
        LEFT JOIN prj.WbsItem w ON w.Id = i.WbsItemId
        LEFT JOIN qa.ItpItem it ON it.Id = i.ItpItemId
        LEFT JOIN qa.InspectionTestPlan p ON p.Id = it.PlanId
        WHERE i.Id = @id AND i.TenantId = @tenantId AND i.CompanyId = @companyId AND i.IsDeleted = 0
        """, new { tenantId, companyId, id });

    public Task<IReadOnlyList<string>> OpenNcrNosAsync(long inspectionId) => Q<string>("""
        SELECT NcrNo FROM ops.NonConformance WHERE InspectionId = @inspectionId AND IsDeleted = 0 AND Status IN (N'OPEN', N'IN_PROGRESS') ORDER BY NcrNo
        """, new { inspectionId });

    public Task LinkInspectionAsync(long inspectionId, long itpItemId) =>
        ExecAsync("UPDATE ops.QualityInspection SET ItpItemId = @itpItemId WHERE Id = @inspectionId AND ItpItemId IS NULL", new { inspectionId, itpItemId });

    public Task<DateTime?> ProgressCreatedAtAsync(long progressEntryId) =>
        ScalarAsync<DateTime?>("SELECT CreatedAt FROM ops.ProgressEntry WHERE Id = @progressEntryId", new { progressEntryId });

    public Task<DateTime?> AcceptanceCreatedAtAsync(long acceptanceId) =>
        ScalarAsync<DateTime?>("SELECT CreatedAt FROM acp.Acceptance WHERE Id = @acceptanceId", new { acceptanceId });
}
