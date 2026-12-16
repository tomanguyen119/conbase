using Conbase.Application.Abstractions;
using Conbase.Application.Construction;
using Conbase.Infrastructure.Data;
using Conbase.Shared;
using Microsoft.Data.SqlClient;

namespace Conbase.Infrastructure.Repositories;

public sealed class FieldIssueRepository(IDbSession db) : RepositoryBase(db), IFieldIssueRepository
{
    private const string Overdue = "CAST(CASE WHEN i.Status IN (N'OPEN', N'IN_PROGRESS') AND i.DueDate < @today THEN 1 ELSE 0 END AS bit)";

    public async Task<PagedResult<FieldIssueListItem>> ListAsync(long projectId, FieldIssueQuery q, long userId, DateOnly today)
    {
        const string where = """
            i.ProjectId = @projectId AND i.IsDeleted = 0 AND (@status IS NULL OR i.Status = @status) AND (@type IS NULL OR i.IssueType = @type)
            AND (@severity IS NULL OR i.Severity = @severity) AND (@mine = 0 OR i.AssigneeUserId = @userId)
            AND (@overdue = 0 OR (i.Status IN (N'OPEN', N'IN_PROGRESS') AND i.DueDate < @today))
            AND (@search IS NULL OR i.IssueNo LIKE @search OR i.Title LIKE @search OR i.Location LIKE @search)
            """;
        var p = new
        {
            projectId, status = q.Status, type = q.Type, severity = q.Severity, mine = q.Mine, overdue = q.Overdue, userId, today = today.ToDateTime(TimeOnly.MinValue),
            search = Like(q.Search), q.Offset, q.PageSize,
        };
        var sort = q.ResolveSort(new Dictionary<string, string>
        {
            ["observedAt"] = "i.ObservedAt", ["dueDate"] = "i.DueDate", ["severity"] = "CASE i.Severity WHEN N'CRITICAL' THEN 4 WHEN N'HIGH' THEN 3 WHEN N'MEDIUM' THEN 2 ELSE 1 END",
            ["issueNo"] = "i.IssueNo",
        }, "i.ObservedAt");
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) FROM ops.FieldIssue i WHERE {where}", p);
        var items = await QueryAsync<FieldIssueListItem>($"""
            SELECT i.Id, i.IssueNo, i.IssueType, i.Title, i.Severity, i.Status, i.Location, i.WbsItemId, w.WbsCode, i.AssigneeUserId, a.FullName AS AssigneeName,
                   i.DueDate, i.ObservedAt, {Overdue} AS Overdue,
                   (SELECT COUNT(*) FROM ops.SitePhoto ph WHERE ph.FieldIssueId = i.Id) AS PhotoCount, c.FullName AS CreatedByName, i.CreatedAt
            FROM ops.FieldIssue i LEFT JOIN prj.WbsItem w ON w.Id = i.WbsItemId LEFT JOIN core.AppUser a ON a.Id = i.AssigneeUserId
            LEFT JOIN core.AppUser c ON c.Id = i.CreatedBy
            WHERE {where} ORDER BY {sort}, i.Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<FieldIssueListItem>(items.ToList(), q.Page, q.PageSize, total);
    }

    private sealed record DetailRow(long Id, long ProjectId, string ProjectCode, string ProjectName, string IssueNo, string IssueType, string Title,
        string Description, string? Location, long? WbsItemId, string? WbsCode, string? WbsName, string Severity, string Status, DateTime ObservedAt,
        long? AssigneeUserId, string? AssigneeName, long? ResponsiblePartnerId, string? ResponsiblePartnerName, DateTime? DueDate, string? RootCause,
        string? Resolution, DateTime? ResolvedAt, long? ResolvedBy, string? ResolvedByName, DateTime? VerifiedAt, long? VerifiedBy, string? VerifiedByName,
        string? StatusNote, long? NcrId, string? NcrNo, long? IncidentId, string? IncidentNo, long? SiteDiaryId, decimal? Latitude, decimal? Longitude,
        long CreatedBy, string? CreatedByName, DateTime CreatedAt, bool Overdue, string RowVersion);

    public async Task<FieldIssueDetail?> GetAsync(long tenantId, long id, DateOnly today)
    {
        var r = await FirstAsync<DetailRow?>($"""
            SELECT i.Id, i.ProjectId, pr.ProjectCode, pr.ProjectName, i.IssueNo, i.IssueType, i.Title, i.Description, i.Location, i.WbsItemId, w.WbsCode, w.WbsName,
                   i.Severity, i.Status, i.ObservedAt, i.AssigneeUserId, a.FullName AS AssigneeName, i.ResponsiblePartnerId, pt.PartnerName AS ResponsiblePartnerName,
                   CAST(i.DueDate AS datetime2) AS DueDate, i.RootCause, i.Resolution, i.ResolvedAt, i.ResolvedBy, rb.FullName AS ResolvedByName, i.VerifiedAt,
                   i.VerifiedBy, vb.FullName AS VerifiedByName, i.StatusNote, i.NcrId, n.NcrNo, i.IncidentId, inc.IncidentNo, i.SiteDiaryId, i.Latitude, i.Longitude,
                   i.CreatedBy, c.FullName AS CreatedByName, i.CreatedAt, {Overdue} AS Overdue, {RowVersionB64("i.RowVersion")} AS RowVersion
            FROM ops.FieldIssue i JOIN prj.Project pr ON pr.Id = i.ProjectId
            LEFT JOIN prj.WbsItem w ON w.Id = i.WbsItemId LEFT JOIN core.AppUser a ON a.Id = i.AssigneeUserId LEFT JOIN core.Partner pt ON pt.Id = i.ResponsiblePartnerId
            LEFT JOIN core.AppUser rb ON rb.Id = i.ResolvedBy LEFT JOIN core.AppUser vb ON vb.Id = i.VerifiedBy LEFT JOIN core.AppUser c ON c.Id = i.CreatedBy
            LEFT JOIN ops.NonConformance n ON n.Id = i.NcrId LEFT JOIN ops.Incident inc ON inc.Id = i.IncidentId
            WHERE i.TenantId = @tenantId AND i.Id = @id AND i.IsDeleted = 0
            """, new { tenantId, id, today = today.ToDateTime(TimeOnly.MinValue) });
        if (r is null) return null;
        var photos = await PhotosAsync(r.ProjectId, new SitePhotoQuery { FieldIssueId = id, PageSize = 200 });
        return new FieldIssueDetail(r.Id, r.ProjectId, r.ProjectCode, r.ProjectName, r.IssueNo, r.IssueType, r.Title, r.Description, r.Location, r.WbsItemId,
            r.WbsCode, r.WbsName, r.Severity, r.Status, r.ObservedAt, r.AssigneeUserId, r.AssigneeName, r.ResponsiblePartnerId, r.ResponsiblePartnerName,
            r.DueDate is { } d ? DateOnly.FromDateTime(d) : null, r.RootCause, r.Resolution, r.ResolvedAt, r.ResolvedBy, r.ResolvedByName, r.VerifiedAt,
            r.VerifiedBy, r.VerifiedByName, r.StatusNote, r.NcrId, r.NcrNo, r.IncidentId, r.IncidentNo, r.SiteDiaryId, r.Latitude, r.Longitude, r.CreatedBy,
            r.CreatedByName, r.CreatedAt, r.Overdue, r.RowVersion, photos.Items);
    }

    public Task<FieldIssueHead?> HeadAsync(long tenantId, long companyId, long id) =>
        FirstAsync<FieldIssueHead?>("""
            SELECT Id, TenantId, ProjectId, IssueNo, Severity, Status, AssigneeUserId, CreatedBy, ResolvedBy, RootCause FROM ops.FieldIssue
            WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id = @id AND IsDeleted = 0
            """, new { tenantId, companyId, id });

    public Task<long?> ByClientRequestAsync(long tenantId, string clientRequestId) =>
        FirstAsync<long?>("SELECT Id FROM ops.FieldIssue WHERE TenantId = @tenantId AND ClientRequestId = @clientRequestId", new { tenantId, clientRequestId });

    public async Task<bool> WbsInProjectAsync(long projectId, long wbsItemId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM prj.WbsItem WHERE Id = @wbsItemId AND ProjectId = @projectId AND Status = N'ACTIVE'", new { projectId, wbsItemId }) > 0;

    public async Task<bool> DiaryInProjectAsync(long projectId, long diaryId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM ops.SiteDiary WHERE Id = @diaryId AND ProjectId = @projectId AND IsDeleted = 0", new { projectId, diaryId }) > 0;

    public async Task<bool> NcrInProjectAsync(long projectId, long ncrId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM ops.NonConformance WHERE Id = @ncrId AND ProjectId = @projectId AND IsDeleted = 0", new { projectId, ncrId }) > 0;

    public async Task<bool> IncidentInProjectAsync(long projectId, long incidentId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM ops.Incident WHERE Id = @incidentId AND ProjectId = @projectId AND IsDeleted = 0", new { projectId, incidentId }) > 0;

    public async Task<long> InsertAsync(long tenantId, long companyId, long projectId, string no, FieldIssueInput i, DateTime observedAt, long userId)
    {
        try
        {
            return await ScalarAsync<long>("""
                INSERT ops.FieldIssue(TenantId, CompanyId, ProjectId, IssueNo, IssueType, Title, Description, Location, WbsItemId, Severity, Status, ObservedAt,
                    AssigneeUserId, ResponsiblePartnerId, DueDate, NcrId, IncidentId, SiteDiaryId, Latitude, Longitude, ClientRequestId, CreatedBy)
                OUTPUT inserted.Id
                VALUES (@tenantId, @companyId, @projectId, @no, @IssueType, @Title, @Description, @Location, @WbsItemId, @Severity, N'OPEN', @observedAt,
                    @AssigneeUserId, @ResponsiblePartnerId, @DueDate, @NcrId, @IncidentId, @SiteDiaryId, @Latitude, @Longitude, @ClientRequestId, @userId)
                """, new
            {
                tenantId, companyId, projectId, no, i.IssueType, i.Title, i.Description, i.Location, i.WbsItemId, i.Severity, observedAt, i.AssigneeUserId,
                i.ResponsiblePartnerId, DueDate = i.DueDate?.ToDateTime(TimeOnly.MinValue), i.NcrId, i.IncidentId, i.SiteDiaryId, i.Latitude, i.Longitude,
                i.ClientRequestId, userId,
            });
        }
        catch (SqlException ex) when (ex.Number is 2601 or 2627 && ex.Message.Contains("UQ_ops_FieldIssue_ClientRequest"))
        {
            throw new ConflictException("Yêu cầu này đã được ghi nhận.", "CLIENT_REQUEST_DUPLICATE");
        }
    }

    public async Task<bool> UpdateAsync(long id, FieldIssueInput i, byte[]? rowVersion, long userId) =>
        await ExecAsync("""
            UPDATE ops.FieldIssue SET IssueType = @IssueType, Title = @Title, Description = @Description, Location = @Location, WbsItemId = @WbsItemId,
                Severity = @Severity, ObservedAt = ISNULL(@ObservedAt, ObservedAt), AssigneeUserId = @AssigneeUserId, ResponsiblePartnerId = @ResponsiblePartnerId,
                DueDate = @DueDate, NcrId = @NcrId, IncidentId = @IncidentId, SiteDiaryId = @SiteDiaryId, Latitude = @Latitude, Longitude = @Longitude,
                UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE Id = @id AND Status IN (N'OPEN', N'IN_PROGRESS') AND (@rowVersion IS NULL OR RowVersion = @rowVersion)
            """, new
        {
            id, i.IssueType, i.Title, i.Description, i.Location, i.WbsItemId, i.Severity, i.ObservedAt, i.AssigneeUserId, i.ResponsiblePartnerId,
            DueDate = i.DueDate?.ToDateTime(TimeOnly.MinValue), i.NcrId, i.IncidentId, i.SiteDiaryId, i.Latitude, i.Longitude, rowVersion, userId,
        }) == 1;

    public async Task<bool> SetStatusAsync(long id, string from, string to, long userId, byte[]? rowVersion, string? note = null) =>
        await ExecAsync("""
            UPDATE ops.FieldIssue SET Status = @to, StatusNote = ISNULL(@note, StatusNote), UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE Id = @id AND Status = @from AND (@rowVersion IS NULL OR RowVersion = @rowVersion)
            """, new { id, from, to, note, userId, rowVersion }) == 1;

    public async Task<bool> ResolveAsync(long id, string from, string resolution, string? rootCause, long userId, byte[]? rowVersion) =>
        await ExecAsync("""
            UPDATE ops.FieldIssue SET Status = N'RESOLVED', Resolution = @resolution, RootCause = @rootCause, ResolvedAt = SYSUTCDATETIME(), ResolvedBy = @userId,
                UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE Id = @id AND Status = @from AND (@rowVersion IS NULL OR RowVersion = @rowVersion)
            """, new { id, from, resolution, rootCause, userId, rowVersion }) == 1;

    public async Task<bool> VerifyAsync(long id, long userId, byte[]? rowVersion) =>
        await ExecAsync("""
            UPDATE ops.FieldIssue SET Status = N'VERIFIED', VerifiedAt = SYSUTCDATETIME(), VerifiedBy = @userId, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE Id = @id AND Status = N'RESOLVED' AND ResolvedBy <> @userId AND (@rowVersion IS NULL OR RowVersion = @rowVersion)
            """, new { id, userId, rowVersion }) == 1;

    public async Task<bool> ReturnAsync(long id, string note, long userId, byte[]? rowVersion) =>
        await ExecAsync("""
            UPDATE ops.FieldIssue SET Status = N'IN_PROGRESS', StatusNote = @note, ResolvedAt = NULL, ResolvedBy = NULL, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE Id = @id AND Status = N'RESOLVED' AND (@rowVersion IS NULL OR RowVersion = @rowVersion)
            """, new { id, note, userId, rowVersion }) == 1;

    public Task<int> PhotoCountAsync(long issueId, string stage) =>
        ScalarAsync<int>("SELECT COUNT(*) FROM ops.SitePhoto WHERE FieldIssueId = @issueId AND Stage = @stage", new { issueId, stage });

    public Task<long?> PhotoByClientRequestAsync(long tenantId, string clientRequestId) =>
        FirstAsync<long?>("SELECT Id FROM ops.SitePhoto WHERE TenantId = @tenantId AND ClientRequestId = @clientRequestId", new { tenantId, clientRequestId });

    public async Task<long> InsertPhotoAsync(long tenantId, long projectId, long documentId, long? issueId, PhotoMeta m, string stage, long userId)
    {
        try
        {
            return await ScalarAsync<long>("""
                INSERT ops.SitePhoto(TenantId, ProjectId, DocumentId, TakenAt, Latitude, Longitude, Caption, WbsItemId, SiteDiaryId, FieldIssueId, Stage, ClientRequestId, CreatedBy)
                OUTPUT inserted.Id
                VALUES (@tenantId, @projectId, @documentId, @TakenAt, @Latitude, @Longitude, @Caption, @WbsItemId, @SiteDiaryId, @issueId, @stage, @ClientRequestId, @userId)
                """, new { tenantId, projectId, documentId, m.TakenAt, m.Latitude, m.Longitude, m.Caption, m.WbsItemId, m.SiteDiaryId, issueId, stage, m.ClientRequestId, userId });
        }
        catch (SqlException ex) when (ex.Number is 2601 or 2627 && ex.Message.Contains("UQ_ops_SitePhoto_ClientRequest"))
        {
            throw new ConflictException("Ảnh này đã được ghi nhận.", "CLIENT_REQUEST_DUPLICATE");
        }
    }

    private const string PhotoSelect = """
        SELECT ph.Id, ph.ProjectId, ph.DocumentId, ph.FieldIssueId, ph.SiteDiaryId, ph.Stage, ph.Caption, ph.TakenAt, ph.Latitude, ph.Longitude,
               v.FileName, v.ContentType, v.FileSize, u.FullName AS CreatedByName, ph.CreatedAt
        FROM ops.SitePhoto ph JOIN doc.Document d ON d.Id = ph.DocumentId
        JOIN doc.DocumentVersion v ON v.DocumentId = d.Id AND v.VersionNo = d.CurrentVersionNo
        LEFT JOIN core.AppUser u ON u.Id = ph.CreatedBy
        """;

    public Task<SitePhotoDto?> PhotoAsync(long tenantId, long id) =>
        FirstAsync<SitePhotoDto?>($"{PhotoSelect} WHERE ph.TenantId = @tenantId AND ph.Id = @id", new { tenantId, id });

    public async Task<PagedResult<SitePhotoDto>> PhotosAsync(long projectId, SitePhotoQuery q)
    {
        const string where = "ph.ProjectId = @projectId AND (@issue IS NULL OR ph.FieldIssueId = @issue) AND (@diary IS NULL OR ph.SiteDiaryId = @diary)";
        var p = new { projectId, issue = q.FieldIssueId, diary = q.SiteDiaryId, q.Offset, q.PageSize };
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) FROM ops.SitePhoto ph WHERE {where}", p);
        var items = await QueryAsync<SitePhotoDto>($"{PhotoSelect} WHERE {where} ORDER BY ISNULL(ph.TakenAt, ph.CreatedAt) DESC, ph.Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY", p);
        return new PagedResult<SitePhotoDto>(items.ToList(), q.Page, q.PageSize, total);
    }

    private sealed record SummaryHead(int Open, int InProgress, int AwaitingVerification, int Overdue, int OpenHighOrCritical, int OpenWithoutPhoto,
        decimal? AvgResolutionDays, int OpenNcrs, int OpenIncidents);

    public async Task<FieldSummary> SummaryAsync(long projectId, DateTime now, DateOnly today)
    {
        var from = today.AddDays(-7);
        using var g = await MultiAsync("""
            SELECT ISNULL(SUM(CASE WHEN i.Status = N'OPEN' THEN 1 ELSE 0 END), 0) AS [Open],
                   ISNULL(SUM(CASE WHEN i.Status = N'IN_PROGRESS' THEN 1 ELSE 0 END), 0) AS InProgress,
                   ISNULL(SUM(CASE WHEN i.Status = N'RESOLVED' THEN 1 ELSE 0 END), 0) AS AwaitingVerification,
                   ISNULL(SUM(CASE WHEN i.Status IN (N'OPEN', N'IN_PROGRESS') AND i.DueDate < @today THEN 1 ELSE 0 END), 0) AS Overdue,
                   ISNULL(SUM(CASE WHEN i.Status IN (N'OPEN', N'IN_PROGRESS') AND i.Severity IN (N'HIGH', N'CRITICAL') THEN 1 ELSE 0 END), 0) AS OpenHighOrCritical,
                   ISNULL(SUM(CASE WHEN i.Status IN (N'OPEN', N'IN_PROGRESS') AND i.HasPhoto = 0 THEN 1 ELSE 0 END), 0) AS OpenWithoutPhoto,
                   CAST(AVG(CASE WHEN i.Status IN (N'RESOLVED', N'VERIFIED') AND i.ResolvedAt >= DATEADD(day, -90, @now)
                                 THEN DATEDIFF(minute, i.ObservedAt, i.ResolvedAt) / 1440.0 END) AS decimal(9,1)) AS AvgResolutionDays,
                   (SELECT COUNT(*) FROM ops.NonConformance n WHERE n.ProjectId = @projectId AND n.IsDeleted = 0 AND n.Status <> N'CLOSED') AS OpenNcrs,
                   (SELECT COUNT(*) FROM ops.Incident x WHERE x.ProjectId = @projectId AND x.IsDeleted = 0 AND x.Status NOT IN (N'RESOLVED', N'CLOSED')) AS OpenIncidents
            FROM (SELECT f.Status, f.DueDate, f.Severity, f.ResolvedAt, f.ObservedAt,
                         CASE WHEN EXISTS (SELECT 1 FROM ops.SitePhoto ph WHERE ph.FieldIssueId = f.Id) THEN 1 ELSE 0 END AS HasPhoto
                  FROM ops.FieldIssue f WHERE f.ProjectId = @projectId AND f.IsDeleted = 0) i;

            SELECT i.IssueType AS [Key], COUNT(*) AS [Count] FROM ops.FieldIssue i
            WHERE i.ProjectId = @projectId AND i.IsDeleted = 0 AND i.Status IN (N'OPEN', N'IN_PROGRESS') GROUP BY i.IssueType ORDER BY COUNT(*) DESC;

            SELECT i.Severity AS [Key], COUNT(*) AS [Count] FROM ops.FieldIssue i
            WHERE i.ProjectId = @projectId AND i.IsDeleted = 0 AND i.Status IN (N'OPEN', N'IN_PROGRESS') GROUP BY i.Severity;

            SELECT d.DiaryDate FROM ops.SiteDiary d WHERE d.ProjectId = @projectId AND d.IsDeleted = 0 AND d.DiaryDate >= @from AND d.DiaryDate < @today;

            SELECT p.Status, p.StartDate FROM prj.Project p WHERE p.Id = @projectId;
            """, new { projectId, today = today.ToDateTime(TimeOnly.MinValue), now, from = from.ToDateTime(TimeOnly.MinValue) });
        var h = await g.ReadFirstAsync<SummaryHead>();
        var byType = (await g.ReadAsync<CountByKey>()).ToList();
        var bySeverity = (await g.ReadAsync<CountByKey>()).ToList();
        var diaryDays = (await g.ReadAsync<DateTime>()).Select(DateOnly.FromDateTime).ToHashSet();
        var project = await g.ReadFirstAsync<(string Status, DateTime? StartDate)>();
        // missing diaries only count for an active project and for days after it started (a fact, listed day by day)
        var missing = new List<DateOnly>();
        if (project.Status == "ACTIVE")
            for (var d = from; d < today; d = d.AddDays(1))
                if ((project.StartDate is null || d >= DateOnly.FromDateTime(project.StartDate.Value)) && !diaryDays.Contains(d)) missing.Add(d);
        var alerts = new List<FieldAlert>();
        if (h.Overdue > 0) alerts.Add(new FieldAlert("ISSUES_OVERDUE", "HIGH", $"{h.Overdue} vấn đề quá hạn xử lý.", h.Overdue));
        if (h.OpenHighOrCritical > 0) alerts.Add(new FieldAlert("SERIOUS_OPEN", "HIGH", $"{h.OpenHighOrCritical} vấn đề mức cao/nghiêm trọng đang mở.", h.OpenHighOrCritical));
        if (h.AwaitingVerification > 0) alerts.Add(new FieldAlert("AWAITING_VERIFICATION", "MEDIUM", $"{h.AwaitingVerification} vấn đề đã xử lý đang chờ xác nhận.", h.AwaitingVerification));
        if (missing.Count > 0) alerts.Add(new FieldAlert("DIARY_MISSING", "MEDIUM", $"Thiếu nhật ký công trường {missing.Count} ngày trong 7 ngày qua.", missing.Count));
        if (h.OpenWithoutPhoto > 0) alerts.Add(new FieldAlert("NO_PHOTO", "LOW", $"{h.OpenWithoutPhoto} vấn đề đang mở chưa có ảnh hiện trường.", h.OpenWithoutPhoto));
        if (h.OpenNcrs > 0) alerts.Add(new FieldAlert("NCR_OPEN", "MEDIUM", $"{h.OpenNcrs} NCR chưa đóng.", h.OpenNcrs));
        return new FieldSummary(projectId, now, h.Open, h.InProgress, h.AwaitingVerification, h.Overdue, h.OpenHighOrCritical, h.OpenWithoutPhoto,
            h.AvgResolutionDays, h.OpenNcrs, h.OpenIncidents, missing, byType, bySeverity, alerts);
    }
}
