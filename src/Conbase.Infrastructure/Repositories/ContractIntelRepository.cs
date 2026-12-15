using Conbase.Application.Abstractions;
using Conbase.Application.Contracts;
using Conbase.Infrastructure.Data;

namespace Conbase.Infrastructure.Repositories;

/// <summary>S2 Contract & Claim Intelligence. Reads contracts/documents/issues from their single sources; writes only its own tables (+ prj.Milestone links).</summary>
public sealed class ContractIntelRepository(IDbSession db) : RepositoryBase(db), IContractIntelRepository
{
    private static DateTime D(DateOnly d) => d.ToDateTime(TimeOnly.MinValue);
    private static DateTime? D(DateOnly? d) => d?.ToDateTime(TimeOnly.MinValue);
    private static DateOnly? O(DateTime? d) => d is { } v ? DateOnly.FromDateTime(v) : null;

    // ------------------------------------------------------------------ references
    public Task<CiContract?> ContractAsync(long tenantId, long companyId, long id) => FirstAsync<CiContract?>("""
        SELECT c.Id, c.TenantId, c.CompanyId, c.ProjectId, p.ProjectCode, c.ContractNo, c.ContractName, c.ContractType, c.Direction, c.Status,
               c.AdvancePercent, c.RetentionPercent, c.WarrantyMonths, c.OwnerUserId, p.ProjectManagerUserId, cu.CurrencyCode, pt.PartnerName
        FROM ctr.Contract c JOIN prj.Project p ON p.Id = c.ProjectId JOIN core.Currency cu ON cu.Id = c.CurrencyId JOIN core.Partner pt ON pt.Id = c.PartnerId
        WHERE c.TenantId = @tenantId AND c.CompanyId = @companyId AND c.Id = @id AND c.IsDeleted = 0
        """, new { tenantId, companyId, id });

    public async Task<IReadOnlyList<ContractDocumentRef>> DocumentsAsync(long tenantId, long contractId) =>
        (await QueryAsync<ContractDocumentRef>("""
            SELECT d.Id AS DocumentId, d.DocumentNo, d.Title, d.CurrentVersionNo, v.Id AS VersionId, v.FileName, v.ContentType, v.FileSize
            FROM doc.Document d JOIN doc.DocumentVersion v ON v.DocumentId = d.Id AND v.VersionNo = d.CurrentVersionNo
            WHERE d.TenantId = @tenantId AND d.IsDeleted = 0
              AND EXISTS (SELECT 1 FROM doc.DocumentLink l WHERE l.DocumentId = d.Id AND l.TenantId = @tenantId AND l.EntityName = N'ctr.Contract' AND l.EntityId = @contractId)
            ORDER BY d.Id DESC
            """, new { tenantId, contractId })).ToList();

    public async Task<bool> DocumentForEvidenceAsync(long tenantId, long contractId, long projectId, long documentId) =>
        await ScalarAsync<int>("""
            SELECT COUNT(*) FROM doc.Document d
            WHERE d.TenantId = @tenantId AND d.Id = @documentId AND d.IsDeleted = 0
              AND (d.ProjectId = @projectId
                   OR EXISTS (SELECT 1 FROM doc.DocumentLink l WHERE l.DocumentId = d.Id AND l.TenantId = @tenantId
                              AND ((l.EntityName = N'ctr.Contract' AND l.EntityId = @contractId) OR (l.EntityName = N'prj.Project' AND l.EntityId = @projectId))))
            """, new { tenantId, contractId, projectId, documentId }) > 0;

    public Task<string?> FieldIssueNoAsync(long projectId, long fieldIssueId) => FirstAsync<string?>(
        "SELECT IssueNo FROM ops.FieldIssue WHERE Id = @fieldIssueId AND ProjectId = @projectId AND IsDeleted = 0", new { projectId, fieldIssueId });

    public async Task<bool> InternalUserAsync(long tenantId, long userId) => await ScalarAsync<int>(
        "SELECT COUNT(*) FROM core.AppUser WHERE TenantId = @tenantId AND Id = @userId AND UserType = N'INTERNAL' AND Status = N'ACTIVE'",
        new { tenantId, userId }) > 0;

    // ------------------------------------------------------------------ reading
    public Task<long> InsertAnalysisAsync(long tenantId, long companyId, NewAnalysis a, long userId) => ScalarAsync<long>("""
        INSERT ctr.ContractAnalysis(TenantId, CompanyId, ContractId, DocumentId, DocumentVersionId, VersionNo, FileName, TextSource, PageCount, CharCount, Status,
            Model, TokensIn, TokensOut, ProposedCount, KeptCount, DiscardedCount, Message, CreatedBy, FinishedAt)
        OUTPUT INSERTED.Id
        VALUES (@tenantId, @companyId, @ContractId, @DocumentId, @DocumentVersionId, @VersionNo, @FileName, @TextSource, @PageCount, @CharCount, @Status,
            @Model, @TokensIn, @TokensOut, @ProposedCount, @KeptCount, @DiscardedCount, @Message, @userId, sysutcdatetime())
        """, new
    {
        tenantId, companyId, a.ContractId, a.DocumentId, a.DocumentVersionId, a.VersionNo, a.FileName, a.TextSource, a.PageCount, a.CharCount, a.Status,
        a.Model, a.TokensIn, a.TokensOut, a.ProposedCount, a.KeptCount, a.DiscardedCount, a.Message, userId,
    });

    public Task InsertPagesAsync(long tenantId, long analysisId, IReadOnlyList<string> pages) =>
        ExecAsync("INSERT ctr.ContractPage(TenantId, AnalysisId, PageNo, Content) VALUES (@tenantId, @analysisId, @PageNo, @Content)",
            pages.Select((p, i) => new { tenantId, analysisId, PageNo = i + 1, Content = p }).ToList());

    public async Task<IReadOnlyList<AnalysisDto>> AnalysesAsync(long contractId) =>
        (await QueryAsync<AnalysisDto>("""
            SELECT a.Id, a.DocumentId, d.DocumentNo, a.VersionNo, a.FileName, a.TextSource, a.PageCount, a.CharCount, a.Status, a.Model, a.TokensIn, a.TokensOut,
                   a.ProposedCount, a.KeptCount, a.DiscardedCount, a.Message, u.FullName AS CreatedByName, a.CreatedAt, a.FinishedAt
            FROM ctr.ContractAnalysis a LEFT JOIN doc.Document d ON d.Id = a.DocumentId LEFT JOIN core.AppUser u ON u.Id = a.CreatedBy
            WHERE a.ContractId = @contractId AND a.TenantId = (SELECT k.TenantId FROM ctr.Contract k WHERE k.Id = @contractId) ORDER BY a.CreatedAt DESC, a.Id DESC
            """, new { contractId })).ToList();

    public Task<AnalysisHead?> AnalysisAsync(long tenantId, long id) => FirstAsync<AnalysisHead?>(
        "SELECT Id, TenantId, ContractId, PageCount FROM ctr.ContractAnalysis WHERE TenantId = @tenantId AND Id = @id", new { tenantId, id });

    public Task<string?> PageAsync(long analysisId, int pageNo) => FirstAsync<string?>(
        "SELECT Content FROM ctr.ContractPage WHERE AnalysisId = @analysisId AND PageNo = @pageNo", new { analysisId, pageNo });

    public async Task<IReadOnlyList<string>> PagesAsync(long analysisId) =>
        (await QueryAsync<string>("SELECT Content FROM ctr.ContractPage WHERE AnalysisId = @analysisId ORDER BY PageNo", new { analysisId })).ToList();

    // ------------------------------------------------------------------ clauses
    public Task<long> InsertClauseAsync(long tenantId, long companyId, long contractId, NewClause c, long userId) => ScalarAsync<long>("""
        INSERT ctr.Clause(TenantId, CompanyId, ContractId, AnalysisId, PageNo, ClauseRef, ClauseType, Title, Quote, Summary, ValueNumber, ValueUnit, Confidence,
            Source, Status, CheckNote, ReviewNote, ReviewedBy, ReviewedAt, CreatedBy)
        OUTPUT INSERTED.Id
        VALUES (@tenantId, @companyId, @contractId, @AnalysisId, @PageNo, @ClauseRef, @ClauseType, @Title, @Quote, @Summary, @ValueNumber, @ValueUnit, @Confidence,
            @Source, @Status, @CheckNote, @ReviewNote, @ReviewedBy, CASE WHEN @ReviewedBy IS NULL THEN NULL ELSE sysutcdatetime() END, @userId)
        """, new
    {
        tenantId, companyId, contractId, c.AnalysisId, c.PageNo, c.ClauseRef, c.ClauseType, c.Title, c.Quote, c.Summary, c.ValueNumber, c.ValueUnit,
        c.Confidence, c.Source, c.Status, c.CheckNote, c.ReviewNote, c.ReviewedBy, userId,
    });

    private static string ClauseSelect => $"""
        SELECT c.Id, c.ContractId, c.AnalysisId, c.PageNo, c.ClauseRef, c.ClauseType, c.Title, c.Quote, c.Summary, c.ValueNumber, c.ValueUnit, c.Confidence,
               c.Source, c.Status, c.CheckNote, c.ReviewNote, r.FullName AS ReviewedByName, c.ReviewedAt, c.CreatedAt, {RowVersionB64("c.RowVersion")} AS RowVersion
        FROM ctr.Clause c LEFT JOIN core.AppUser r ON r.Id = c.ReviewedBy
        """;

    public async Task<IReadOnlyList<ClauseDto>> ClausesAsync(long contractId) =>
        (await QueryAsync<ClauseDto>(ClauseSelect + """

            WHERE c.ContractId = @contractId AND c.IsDeleted = 0 AND c.TenantId = (SELECT k.TenantId FROM ctr.Contract k WHERE k.Id = @contractId)
            ORDER BY CASE c.Status WHEN N'AI_EXTRACTED' THEN 0 WHEN N'USER_CONFIRMED' THEN 1 ELSE 2 END, ISNULL(c.PageNo, 2147483647), c.Id
            """, new { contractId })).ToList();

    public Task<ClauseDto?> ClauseAsync(long tenantId, long id) =>
        FirstAsync<ClauseDto?>(ClauseSelect + "\nWHERE c.TenantId = @tenantId AND c.Id = @id AND c.IsDeleted = 0", new { tenantId, id });

    public async Task<bool> ReviewClauseAsync(long id, string status, string clauseType, string title, string? summary, decimal? value, string? unit,
        string? note, long userId, byte[] rowVersion) =>
        await ExecAsync("""
            UPDATE ctr.Clause SET Status = @status, ClauseType = @clauseType, Title = @title, Summary = @summary, ValueNumber = @value, ValueUnit = @unit,
                   ReviewNote = @note, ReviewedBy = @userId, ReviewedAt = sysutcdatetime(), UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id AND IsDeleted = 0 AND RowVersion = @rowVersion
            """, new { id, status, clauseType, title, summary, value, unit, note, userId, rowVersion }) == 1;

    public Task<int> ClauseUsageAsync(long clauseId) => ScalarAsync<int>("""
        SELECT (SELECT COUNT(*) FROM ctr.Obligation WHERE ClauseId = @clauseId AND IsDeleted = 0 AND Status = N'OPEN')
             + (SELECT COUNT(*) FROM prj.Milestone WHERE ClauseId = @clauseId AND Status <> N'CANCELLED')
             + (SELECT COUNT(*) FROM ctr.ContractEvent WHERE NoticeClauseId = @clauseId AND IsDeleted = 0 AND Status <> N'CLOSED')
             + (SELECT COUNT(*) FROM ctr.ClaimEvidence e JOIN ctr.Claim cl ON cl.Id = e.ClaimId
                WHERE e.ClauseId = @clauseId AND cl.IsDeleted = 0 AND cl.Status NOT IN (N'CANCELLED', N'WITHDRAWN', N'REJECTED'))
        """, new { clauseId });

    // ------------------------------------------------------------------ obligations
    private sealed record ObligationRow(long Id, long ContractId, long? ClauseId, string? ClauseTitle, string Title, string? Description, string Party,
        DateTime? DueDate, long? ResponsibleUserId, string? ResponsibleName, string Status, string? StatusNote, DateTime? CompletedAt, string? CompletedByName,
        bool Overdue, string RowVersion);

    public async Task<IReadOnlyList<ObligationDto>> ObligationsAsync(long contractId, DateOnly today) =>
        (await QueryAsync<ObligationRow>($"""
            SELECT o.Id, o.ContractId, o.ClauseId, cl.Title AS ClauseTitle, o.Title, o.Description, o.Party, CAST(o.DueDate AS datetime2) AS DueDate,
                   o.ResponsibleUserId, r.FullName AS ResponsibleName, o.Status, o.StatusNote, o.CompletedAt, cb.FullName AS CompletedByName,
                   CAST(CASE WHEN o.Status = N'OPEN' AND o.DueDate < @today THEN 1 ELSE 0 END AS bit) AS Overdue, {RowVersionB64("o.RowVersion")} AS RowVersion
            FROM ctr.Obligation o LEFT JOIN ctr.Clause cl ON cl.Id = o.ClauseId LEFT JOIN core.AppUser r ON r.Id = o.ResponsibleUserId
            LEFT JOIN core.AppUser cb ON cb.Id = o.CompletedBy
            WHERE o.ContractId = @contractId AND o.IsDeleted = 0 AND o.TenantId = (SELECT k.TenantId FROM ctr.Contract k WHERE k.Id = @contractId)
            ORDER BY CASE o.Status WHEN N'OPEN' THEN 0 ELSE 1 END, ISNULL(o.DueDate, '9999-12-31'), o.Id
            """, new { contractId, today = D(today) }))
        .Select(r => new ObligationDto(r.Id, r.ContractId, r.ClauseId, r.ClauseTitle, r.Title, r.Description, r.Party, O(r.DueDate), r.ResponsibleUserId,
            r.ResponsibleName, r.Status, r.StatusNote, r.CompletedAt, r.CompletedByName, r.Overdue, r.RowVersion)).ToList();

    public Task<ObligationHead?> ObligationAsync(long tenantId, long id) => FirstAsync<ObligationHead?>(
        "SELECT Id, TenantId, ContractId, Status FROM ctr.Obligation WHERE TenantId = @tenantId AND Id = @id AND IsDeleted = 0", new { tenantId, id });

    public Task<long> InsertObligationAsync(long tenantId, long companyId, long contractId, long projectId, ObligationInput i, long userId) => ScalarAsync<long>("""
        INSERT ctr.Obligation(TenantId, CompanyId, ContractId, ProjectId, ClauseId, Title, Description, Party, DueDate, ResponsibleUserId, CreatedBy)
        OUTPUT INSERTED.Id
        VALUES (@tenantId, @companyId, @contractId, @projectId, @ClauseId, @Title, @Description, @Party, @DueDate, @ResponsibleUserId, @userId)
        """, new { tenantId, companyId, contractId, projectId, i.ClauseId, i.Title, i.Description, i.Party, DueDate = D(i.DueDate), i.ResponsibleUserId, userId });

    public async Task<bool> UpdateObligationAsync(long id, ObligationInput i, long userId, byte[] rowVersion) => await ExecAsync("""
        UPDATE ctr.Obligation SET ClauseId = @ClauseId, Title = @Title, Description = @Description, Party = @Party, DueDate = @DueDate,
               ResponsibleUserId = @ResponsibleUserId, LastRemindedOn = NULL, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
        WHERE Id = @id AND IsDeleted = 0 AND Status = N'OPEN' AND RowVersion = @rowVersion
        """, new { id, i.ClauseId, i.Title, i.Description, i.Party, DueDate = D(i.DueDate), i.ResponsibleUserId, userId, rowVersion }) == 1;

    public async Task<bool> SetObligationStatusAsync(long id, string status, string? note, long userId, byte[] rowVersion) => await ExecAsync("""
        UPDATE ctr.Obligation SET Status = @status, StatusNote = @note,
               CompletedAt = CASE WHEN @status = N'OPEN' THEN NULL ELSE sysutcdatetime() END,
               CompletedBy = CASE WHEN @status = N'OPEN' THEN NULL ELSE @userId END,
               LastRemindedOn = CASE WHEN @status = N'OPEN' THEN NULL ELSE LastRemindedOn END,
               UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
        WHERE Id = @id AND IsDeleted = 0 AND Status <> @status AND RowVersion = @rowVersion
        """, new { id, status, note, userId, rowVersion }) == 1;

    // ------------------------------------------------------------------ milestones
    private sealed record MilestoneRow(long Id, long? ClauseId, string MilestoneName, string MilestoneType, DateTime PlannedDate, DateTime? ActualDate,
        string Status, string? Note, bool Overdue, string RowVersion);

    public async Task<IReadOnlyList<ContractMilestoneDto>> MilestonesAsync(long contractId, DateOnly today) =>
        (await QueryAsync<MilestoneRow>($"""
            SELECT m.Id, m.ClauseId, m.MilestoneName, m.MilestoneType, CAST(m.PlannedDate AS datetime2) AS PlannedDate, CAST(m.ActualDate AS datetime2) AS ActualDate,
                   m.Status, m.Note, CAST(CASE WHEN m.Status IN (N'PLANNED', N'DELAYED') AND m.PlannedDate < @today THEN 1 ELSE 0 END AS bit) AS Overdue,
                   {RowVersionB64("m.RowVersion")} AS RowVersion
            FROM prj.Milestone m WHERE m.ContractId = @contractId AND m.TenantId = (SELECT k.TenantId FROM ctr.Contract k WHERE k.Id = @contractId)
            ORDER BY m.PlannedDate, m.Id
            """, new { contractId, today = D(today) }))
        .Select(r => new ContractMilestoneDto(r.Id, r.ClauseId, r.MilestoneName, r.MilestoneType, DateOnly.FromDateTime(r.PlannedDate), O(r.ActualDate),
            r.Status, r.Note, r.Overdue, r.RowVersion)).ToList();

    public Task<MilestoneHead?> MilestoneAsync(long tenantId, long id) => FirstAsync<MilestoneHead?>(
        "SELECT Id, TenantId, ContractId, Status FROM prj.Milestone WHERE TenantId = @tenantId AND Id = @id", new { tenantId, id });

    public Task<long> InsertMilestoneAsync(long tenantId, long projectId, long contractId, ContractMilestoneInput i, long userId) => ScalarAsync<long>("""
        INSERT prj.Milestone(TenantId, ProjectId, MilestoneName, MilestoneType, PlannedDate, Status, ContractId, ClauseId, Note, CreatedBy)
        OUTPUT INSERTED.Id
        VALUES (@tenantId, @projectId, @MilestoneName, @MilestoneType, @PlannedDate, N'PLANNED', @contractId, @ClauseId, @Note, @userId)
        """, new { tenantId, projectId, contractId, i.MilestoneName, i.MilestoneType, PlannedDate = D(i.PlannedDate), i.ClauseId, i.Note, userId });

    public async Task<bool> SetMilestoneStatusAsync(long id, string status, DateOnly? actualDate, string? note, long userId, byte[] rowVersion) =>
        await ExecAsync("""
            UPDATE prj.Milestone SET Status = @status, ActualDate = @actualDate, Note = COALESCE(@note, Note), UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id AND RowVersion = @rowVersion
            """, new { id, status, actualDate = D(actualDate), note, userId, rowVersion }) == 1;

    // ------------------------------------------------------------------ events
    private sealed record EventRow(long Id, long ContractId, string EventNo, string EventType, string Title, string Description, DateTime EventDate,
        int? ImpactDays, decimal? ImpactAmount, long? NoticeClauseId, DateTime? NoticeDueDate, long? FieldIssueId, string? FieldIssueNo, string Status,
        DateTime? NotifiedOn, string? NotifiedByName, string? NoticeReference, string? StatusNote, string? CreatedByName, DateTime CreatedAt, string RowVersion);

    private static string EventSelect => $"""
        SELECT e.Id, e.ContractId, e.EventNo, e.EventType, e.Title, e.Description, CAST(e.EventDate AS datetime2) AS EventDate, e.ImpactDays, e.ImpactAmount,
               e.NoticeClauseId, CAST(e.NoticeDueDate AS datetime2) AS NoticeDueDate, e.FieldIssueId, fi.IssueNo AS FieldIssueNo, e.Status,
               CAST(e.NotifiedOn AS datetime2) AS NotifiedOn, nb.FullName AS NotifiedByName, e.NoticeReference, e.StatusNote, cb.FullName AS CreatedByName,
               e.CreatedAt, {RowVersionB64("e.RowVersion")} AS RowVersion
        FROM ctr.ContractEvent e LEFT JOIN ops.FieldIssue fi ON fi.Id = e.FieldIssueId LEFT JOIN core.AppUser nb ON nb.Id = e.NotifiedBy
        LEFT JOIN core.AppUser cb ON cb.Id = e.CreatedBy
        """;

    private static ContractEventDto Map(EventRow r) => new(r.Id, r.ContractId, r.EventNo, r.EventType, r.Title, r.Description, DateOnly.FromDateTime(r.EventDate),
        r.ImpactDays, r.ImpactAmount, r.NoticeClauseId, O(r.NoticeDueDate), r.FieldIssueId, r.FieldIssueNo, r.Status, O(r.NotifiedOn), r.NotifiedByName,
        r.NoticeReference, r.StatusNote, r.CreatedByName, r.CreatedAt, r.RowVersion);

    public async Task<IReadOnlyList<ContractEventDto>> EventsAsync(long contractId) =>
        (await QueryAsync<EventRow>(EventSelect + "\nWHERE e.ContractId = @contractId AND e.IsDeleted = 0 AND e.TenantId = (SELECT k.TenantId FROM ctr.Contract k WHERE k.Id = @contractId) ORDER BY e.EventDate DESC, e.Id DESC", new { contractId }))
        .Select(Map).ToList();

    public async Task<ContractEventDto?> EventAsync(long tenantId, long id)
    {
        var r = await FirstAsync<EventRow?>(EventSelect + "\nWHERE e.TenantId = @tenantId AND e.Id = @id AND e.IsDeleted = 0", new { tenantId, id });
        return r is null ? null : Map(r);
    }

    public Task<long> InsertEventAsync(long tenantId, long companyId, long contractId, long projectId, string eventNo, ContractEventInput i, long? noticeClauseId,
        DateOnly? noticeDueDate, long userId) => ScalarAsync<long>("""
        INSERT ctr.ContractEvent(TenantId, CompanyId, ContractId, ProjectId, EventNo, EventType, Title, Description, EventDate, ImpactDays, ImpactAmount,
            NoticeClauseId, NoticeDueDate, FieldIssueId, CreatedBy)
        OUTPUT INSERTED.Id
        VALUES (@tenantId, @companyId, @contractId, @projectId, @eventNo, @EventType, @Title, @Description, @EventDate, @ImpactDays, @ImpactAmount,
            @noticeClauseId, @noticeDueDate, @FieldIssueId, @userId)
        """, new
    {
        tenantId, companyId, contractId, projectId, eventNo, i.EventType, i.Title, i.Description, EventDate = D(i.EventDate), i.ImpactDays, i.ImpactAmount,
        noticeClauseId, noticeDueDate = D(noticeDueDate), i.FieldIssueId, userId,
    });

    public async Task<bool> NotifyEventAsync(long id, DateOnly notifiedOn, string reference, long userId, byte[] rowVersion) => await ExecAsync("""
        UPDATE ctr.ContractEvent SET Status = N'NOTIFIED', NotifiedOn = @notifiedOn, NotifiedBy = @userId, NoticeReference = @reference,
               UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
        WHERE Id = @id AND IsDeleted = 0 AND Status = N'RECORDED' AND RowVersion = @rowVersion
        """, new { id, notifiedOn = D(notifiedOn), reference, userId, rowVersion }) == 1;

    public async Task<bool> CloseEventAsync(long id, string note, long userId, byte[] rowVersion) => await ExecAsync("""
        UPDATE ctr.ContractEvent SET Status = N'CLOSED', StatusNote = @note, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
        WHERE Id = @id AND IsDeleted = 0 AND Status <> N'CLOSED' AND RowVersion = @rowVersion
        """, new { id, note, userId, rowVersion }) == 1;

    // ------------------------------------------------------------------ claims
    public async Task<IReadOnlyList<ContractClaimListItem>> ClaimsAsync(long contractId) =>
        (await QueryAsync<ContractClaimListItem>("""
            SELECT c.Id, c.ClaimNo, c.ClaimType, c.Title, c.ClaimedAmount, c.ClaimedDays, c.Status, c.AiDrafted, c.AwardedAmount, c.AwardedDays,
                   (SELECT COUNT(*) FROM ctr.ClaimEvidence e WHERE e.ClaimId = c.Id) AS EvidenceCount, c.CreatedAt
            FROM ctr.Claim c WHERE c.ContractId = @contractId AND c.IsDeleted = 0 AND c.TenantId = (SELECT k.TenantId FROM ctr.Contract k WHERE k.Id = @contractId) ORDER BY c.CreatedAt DESC, c.Id DESC
            """, new { contractId })).ToList();

    private sealed record ClaimDbRow(long Id, long TenantId, long CompanyId, long ContractId, long ProjectId, string ClaimNo, string ClaimType, string Title,
        string Basis, decimal? ClaimedAmount, int? ClaimedDays, string Status, bool AiDrafted, long? WorkflowInstanceId, DateTime? SubmittedOn,
        string? SubmittedByName, string? SubmissionReference, decimal? AwardedAmount, int? AwardedDays, DateTime? DecidedOn, string? DecidedByName,
        string? StatusNote, long CreatedBy, string? CreatedByName, DateTime CreatedAt, string RowVersion);

    public async Task<ContractClaimRow?> ClaimAsync(long tenantId, long id, bool forUpdate = false)
    {
        var r = await FirstAsync<ClaimDbRow?>($"""
            SELECT c.Id, c.TenantId, c.CompanyId, c.ContractId, c.ProjectId, c.ClaimNo, c.ClaimType, c.Title, c.Basis, c.ClaimedAmount, c.ClaimedDays, c.Status,
                   c.AiDrafted, c.WorkflowInstanceId, CAST(c.SubmittedOn AS datetime2) AS SubmittedOn, sb.FullName AS SubmittedByName, c.SubmissionReference,
                   c.AwardedAmount, c.AwardedDays, CAST(c.DecidedOn AS datetime2) AS DecidedOn, db.FullName AS DecidedByName, c.StatusNote, c.CreatedBy,
                   cb.FullName AS CreatedByName, c.CreatedAt, {RowVersionB64("c.RowVersion")} AS RowVersion
            FROM ctr.Claim c {(forUpdate ? "WITH (UPDLOCK, ROWLOCK)" : "")}
            LEFT JOIN core.AppUser sb ON sb.Id = c.SubmittedBy LEFT JOIN core.AppUser db ON db.Id = c.DecidedBy LEFT JOIN core.AppUser cb ON cb.Id = c.CreatedBy
            WHERE c.TenantId = @tenantId AND c.Id = @id AND c.IsDeleted = 0
            """, new { tenantId, id });
        return r is null ? null : new ContractClaimRow(r.Id, r.TenantId, r.CompanyId, r.ContractId, r.ProjectId, r.ClaimNo, r.ClaimType, r.Title, r.Basis,
            r.ClaimedAmount, r.ClaimedDays, r.Status, r.AiDrafted, r.WorkflowInstanceId, O(r.SubmittedOn), r.SubmittedByName, r.SubmissionReference,
            r.AwardedAmount, r.AwardedDays, O(r.DecidedOn), r.DecidedByName, r.StatusNote, r.CreatedBy, r.CreatedByName, r.CreatedAt, r.RowVersion);
    }

    public async Task<IReadOnlyList<ContractClaimEvidenceDto>> EvidenceAsync(long claimId) =>
        (await QueryAsync<ContractClaimEvidenceDto>("""
            SELECT e.Id, e.EvidenceType, e.RefId,
                   CASE e.EvidenceType
                        WHEN N'CLAUSE' THEN COALESCE(cl.ClauseRef + N' – ', N'') + cl.Title
                        WHEN N'EVENT' THEN ev.EventNo + N' – ' + ev.Title
                        WHEN N'DOCUMENT' THEN d.DocumentNo + N' – ' + d.Title
                        ELSE fi.IssueNo + N' – ' + fi.Title END AS Label,
                   CASE e.EvidenceType
                        WHEN N'CLAUSE' THEN cl.Quote
                        WHEN N'EVENT' THEN ev.Description
                        WHEN N'DOCUMENT' THEN d.Description
                        ELSE LEFT(fi.Description, 2000) END AS Detail,
                   CASE e.EvidenceType WHEN N'CLAUSE' THEN cl.Status WHEN N'EVENT' THEN ev.Status WHEN N'DOCUMENT' THEN d.Status ELSE fi.Status END AS RefStatus,
                   e.Note
            FROM ctr.ClaimEvidence e
            LEFT JOIN ctr.Clause cl ON cl.Id = e.ClauseId LEFT JOIN ctr.ContractEvent ev ON ev.Id = e.EventId
            LEFT JOIN doc.Document d ON d.Id = e.DocumentId LEFT JOIN ops.FieldIssue fi ON fi.Id = e.FieldIssueId
            WHERE e.ClaimId = @claimId ORDER BY CASE e.EvidenceType WHEN N'CLAUSE' THEN 0 WHEN N'EVENT' THEN 1 WHEN N'FIELD_ISSUE' THEN 2 ELSE 3 END, e.Id
            """, new { claimId })).ToList();

    public Task<long> InsertClaimAsync(long tenantId, long companyId, long contractId, long projectId, string claimNo, ContractClaimInput i, bool aiDrafted, long userId) =>
        ScalarAsync<long>("""
            INSERT ctr.Claim(TenantId, CompanyId, ContractId, ProjectId, ClaimNo, ClaimType, Title, Basis, ClaimedAmount, ClaimedDays, AiDrafted, CreatedBy)
            OUTPUT INSERTED.Id
            VALUES (@tenantId, @companyId, @contractId, @projectId, @claimNo, @ClaimType, @Title, @Basis, @ClaimedAmount, @ClaimedDays, @aiDrafted, @userId)
            """, new { tenantId, companyId, contractId, projectId, claimNo, i.ClaimType, i.Title, i.Basis, i.ClaimedAmount, i.ClaimedDays, aiDrafted, userId });

    public async Task<bool> UpdateClaimAsync(long id, ContractClaimInput i, long userId, byte[] rowVersion) => await ExecAsync("""
        UPDATE ctr.Claim SET ClaimType = @ClaimType, Title = @Title, Basis = @Basis, ClaimedAmount = @ClaimedAmount, ClaimedDays = @ClaimedDays,
               UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
        WHERE Id = @id AND IsDeleted = 0 AND Status = N'DRAFT' AND RowVersion = @rowVersion
        """, new { id, i.ClaimType, i.Title, i.Basis, i.ClaimedAmount, i.ClaimedDays, userId, rowVersion }) == 1;

    public Task<long> InsertEvidenceAsync(long tenantId, long claimId, ContractClaimEvidenceInput i, long userId) => ScalarAsync<long>("""
        INSERT ctr.ClaimEvidence(TenantId, ClaimId, EvidenceType, ClauseId, EventId, DocumentId, FieldIssueId, Note, CreatedBy)
        OUTPUT INSERTED.Id
        VALUES (@tenantId, @claimId, @EvidenceType,
                CASE WHEN @EvidenceType = N'CLAUSE' THEN @RefId END, CASE WHEN @EvidenceType = N'EVENT' THEN @RefId END,
                CASE WHEN @EvidenceType = N'DOCUMENT' THEN @RefId END, CASE WHEN @EvidenceType = N'FIELD_ISSUE' THEN @RefId END, @Note, @userId)
        """, new { tenantId, claimId, i.EvidenceType, i.RefId, i.Note, userId });

    public async Task<bool> DeleteEvidenceAsync(long claimId, long evidenceId) =>
        await ExecAsync("DELETE ctr.ClaimEvidence WHERE ClaimId = @claimId AND Id = @evidenceId", new { claimId, evidenceId }) == 1;

    public Task SetClaimStatusAsync(long id, string status, string? note, long userId) => ExecAsync("""
        UPDATE ctr.Claim SET Status = @status, StatusNote = COALESCE(@note, StatusNote), UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @id
        """, new { id, status, note, userId });

    public Task SetClaimWorkflowAsync(long id, long instanceId, long userId) => ExecAsync("""
        UPDATE ctr.Claim SET Status = N'PENDING_APPROVAL', WorkflowInstanceId = @instanceId, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
        WHERE Id = @id AND Status = N'DRAFT'
        """, new { id, instanceId, userId });

    public async Task<bool> RecordSubmissionAsync(long id, DateOnly submittedOn, string reference, long userId, byte[] rowVersion) => await ExecAsync("""
        UPDATE ctr.Claim SET Status = N'SUBMITTED', SubmittedOn = @submittedOn, SubmittedBy = @userId, SubmissionReference = @reference,
               UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
        WHERE Id = @id AND IsDeleted = 0 AND Status = N'APPROVED' AND RowVersion = @rowVersion
        """, new { id, submittedOn = D(submittedOn), reference, userId, rowVersion }) == 1;

    public async Task<bool> RecordDecisionAsync(long id, string status, decimal? awardedAmount, int? awardedDays, DateOnly decidedOn, string note, long userId,
        byte[] rowVersion) => await ExecAsync("""
        UPDATE ctr.Claim SET Status = @status, AwardedAmount = @awardedAmount, AwardedDays = @awardedDays, DecidedOn = @decidedOn, DecidedBy = @userId,
               StatusNote = @note, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
        WHERE Id = @id AND IsDeleted = 0 AND Status = N'SUBMITTED' AND RowVersion = @rowVersion
        """, new { id, status, awardedAmount, awardedDays, decidedOn = D(decidedOn), note, userId, rowVersion }) == 1;

    public async Task<bool> CloseClaimAsync(long id, string status, string note, long userId, byte[] rowVersion) => await ExecAsync("""
        UPDATE ctr.Claim SET Status = @status, StatusNote = @note, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
        WHERE Id = @id AND IsDeleted = 0 AND Status IN (N'DRAFT', N'APPROVED', N'SUBMITTED') AND RowVersion = @rowVersion
        """, new { id, status, note, userId, rowVersion }) == 1;

    // ------------------------------------------------------------------ reminders
    private sealed record CompanyRow(long TenantId, long CompanyId);

    public async Task<IReadOnlyList<(long TenantId, long CompanyId)>> ActiveCompaniesAsync() =>
        (await QueryAsync<CompanyRow>("""
            SELECT co.TenantId, co.Id AS CompanyId FROM core.Company co JOIN core.Tenant t ON t.Id = co.TenantId
            WHERE co.IsDeleted = 0 AND co.Status = N'ACTIVE' AND t.Status = N'ACTIVE'
              AND (EXISTS (SELECT 1 FROM ctr.Obligation o WHERE o.CompanyId = co.Id AND o.Status = N'OPEN' AND o.IsDeleted = 0 AND o.DueDate IS NOT NULL)
                   OR EXISTS (SELECT 1 FROM ctr.ContractEvent e WHERE e.CompanyId = co.Id AND e.Status = N'RECORDED' AND e.IsDeleted = 0 AND e.NoticeDueDate IS NOT NULL)
                   OR EXISTS (SELECT 1 FROM ctr.Guarantee g JOIN ctr.Contract c ON c.Id = g.ContractId
                              WHERE c.CompanyId = co.Id AND c.IsDeleted = 0 AND g.Status = N'ACTIVE')
                   OR EXISTS (SELECT 1 FROM ctr.Guarantee g JOIN tnd.TenderPackage tp ON tp.Id = g.TenderPackageId
                              WHERE g.ContractId IS NULL AND tp.CompanyId = co.Id AND tp.IsDeleted = 0 AND g.Status = N'ACTIVE'))
            """)).Select(r => (r.TenantId, r.CompanyId)).ToList();

    private sealed record DueObligationDb(long Id, long TenantId, long CompanyId, long ContractId, string ContractNo, long ProjectId, string Title,
        DateTime DueDate, long? NotifyUserId);

    public async Task<IReadOnlyList<DueObligationRow>> DueObligationsAsync(long tenantId, long companyId, DateOnly until, DateOnly today) =>
        (await QueryAsync<DueObligationDb>("""
            SELECT o.Id, o.TenantId, o.CompanyId, o.ContractId, c.ContractNo, o.ProjectId, o.Title, CAST(o.DueDate AS datetime2) AS DueDate,
                   COALESCE(o.ResponsibleUserId, c.OwnerUserId, p.ProjectManagerUserId) AS NotifyUserId
            FROM ctr.Obligation o JOIN ctr.Contract c ON c.Id = o.ContractId JOIN prj.Project p ON p.Id = o.ProjectId
            WHERE o.TenantId = @tenantId AND o.CompanyId = @companyId AND o.Status = N'OPEN' AND o.IsDeleted = 0 AND o.DueDate IS NOT NULL
              AND o.DueDate <= @until AND c.IsDeleted = 0 AND c.Status IN (N'ACTIVE', N'SUSPENDED', N'COMPLETED')
              AND (o.LastRemindedOn IS NULL OR (o.DueDate < @today AND o.LastRemindedOn <= o.DueDate))
            ORDER BY o.DueDate, o.Id
            """, new { tenantId, companyId, until = D(until), today = D(today) }))
        .Select(r => new DueObligationRow(r.Id, r.TenantId, r.CompanyId, r.ContractId, r.ContractNo, r.ProjectId, r.Title, DateOnly.FromDateTime(r.DueDate),
            r.NotifyUserId)).ToList();

    public Task MarkObligationRemindedAsync(long id, DateOnly today) =>
        ExecAsync("UPDATE ctr.Obligation SET LastRemindedOn = @today WHERE Id = @id", new { id, today = D(today) });

    private sealed record DueNoticeDb(long Id, long TenantId, long CompanyId, long ContractId, string ContractNo, long ProjectId, string EventNo, string Title,
        DateTime NoticeDueDate, long NotifyUserId);

    public async Task<IReadOnlyList<DueNoticeRow>> DueNoticesAsync(long tenantId, long companyId, DateOnly until, DateOnly today) =>
        (await QueryAsync<DueNoticeDb>("""
            SELECT e.Id, e.TenantId, e.CompanyId, e.ContractId, c.ContractNo, e.ProjectId, e.EventNo, e.Title, CAST(e.NoticeDueDate AS datetime2) AS NoticeDueDate,
                   COALESCE(c.OwnerUserId, p.ProjectManagerUserId, e.CreatedBy) AS NotifyUserId
            FROM ctr.ContractEvent e JOIN ctr.Contract c ON c.Id = e.ContractId JOIN prj.Project p ON p.Id = e.ProjectId
            WHERE e.TenantId = @tenantId AND e.CompanyId = @companyId AND e.Status = N'RECORDED' AND e.IsDeleted = 0 AND e.NoticeDueDate IS NOT NULL
              AND e.NoticeDueDate <= @until
              AND (e.LastRemindedOn IS NULL OR (e.NoticeDueDate < @today AND e.LastRemindedOn <= e.NoticeDueDate))
            ORDER BY e.NoticeDueDate, e.Id
            """, new { tenantId, companyId, until = D(until), today = D(today) }))
        .Select(r => new DueNoticeRow(r.Id, r.TenantId, r.CompanyId, r.ContractId, r.ContractNo, r.ProjectId, r.EventNo, r.Title,
            DateOnly.FromDateTime(r.NoticeDueDate), r.NotifyUserId)).ToList();

    public Task MarkEventRemindedAsync(long id, DateOnly today) =>
        ExecAsync("UPDATE ctr.ContractEvent SET LastRemindedOn = @today WHERE Id = @id", new { id, today = D(today) });
}
