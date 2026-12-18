using Conbase.Application.Abstractions;
using Conbase.Application.Tenders;
using Conbase.Infrastructure.Data;

namespace Conbase.Infrastructure.Repositories;

/// <summary>S4 – tender intelligence. Every query is parameterised and filtered by tenant (and company where the table has one).</summary>
public sealed class TenderIntelRepository(IDbSession db) : RepositoryBase(db), ITenderIntelRepository
{
    private static DateTime? D(DateOnly? d) => d?.ToDateTime(TimeOnly.MinValue);

    private sealed record RequirementRow(long Id, long TenderPackageId, long? AnalysisId, int? PageNo, string? FileName, string Category, string Title,
        string? Quote, string? Summary, decimal? Value, string? Unit, decimal? Confidence, bool IsMandatory, string Source, string Status, string? CheckNote,
        string? ReviewNote, string? ReviewedByName, DateTime? ReviewedAt, string Compliance, string? ComplianceNote, long? ResponsibleUserId,
        string? ResponsibleName, DateTime? DueDate, DateTime CreatedAt, string RowVersion)
    {
        public RequirementDto Dto() => new(Id, TenderPackageId, AnalysisId, PageNo, FileName, Category, Title, Quote, Summary, Value, Unit, Confidence,
            IsMandatory, Source, Status, CheckNote, ReviewNote, ReviewedByName, ReviewedAt, Compliance, ComplianceNote, ResponsibleUserId, ResponsibleName,
            DueDate is { } d ? DateOnly.FromDateTime(d) : null, CreatedAt, RowVersion);
    }

    // ------------------------------------------------------------------ package & documents
    private const string PackageSql = """
        SELECT t.Id, t.TenantId, t.CompanyId, t.PackageCode, t.PackageName, t.Status, t.InvestorPartnerId, pt.PartnerName AS InvestorName, t.OpportunityId,
               o.WinProbability, t.EstimatedValue, t.PlannedBudget, t.BidSecurityAmount, t.SubmissionDeadline, t.OwnerUserId, t.ProjectId, t.BidPrice
        FROM tnd.TenderPackage t JOIN core.Partner pt ON pt.Id = t.InvestorPartnerId
        LEFT JOIN crm.Opportunity o ON o.Id = t.OpportunityId AND o.TenantId = t.TenantId
        """;

    public Task<TiPackage?> PackageAsync(long tenantId, long companyId, long id) => FirstAsync<TiPackage?>(
        PackageSql + " WHERE t.TenantId = @tenantId AND t.CompanyId = @companyId AND t.Id = @id AND t.IsDeleted = 0", new { tenantId, companyId, id });

    private const string DocSql = """
        SELECT d.Id AS DocumentId, d.DocumentNo, d.Title, d.CurrentVersionNo, v.Id AS VersionId, v.FileName, v.ContentType, v.FileSize
        FROM doc.Document d JOIN doc.DocumentVersion v ON v.DocumentId = d.Id AND v.VersionNo = d.CurrentVersionNo
        """;

    public async Task<IReadOnlyList<TenderDocumentRef>> DocumentsAsync(long tenantId, long packageId) =>
        (await QueryAsync<TenderDocumentRef>(DocSql + """
             WHERE d.TenantId = @tenantId AND d.IsDeleted = 0
              AND EXISTS (SELECT 1 FROM doc.DocumentLink l WHERE l.DocumentId = d.Id AND l.TenantId = @tenantId AND l.EntityName = N'tnd.TenderPackage'
                          AND l.EntityId = @packageId)
            ORDER BY d.Id DESC
            """, new { tenantId, packageId })).ToList();

    public async Task<bool> DocumentLinkedAsync(long tenantId, long documentId, string entityName, long entityId) =>
        await ScalarAsync<int>("""
            SELECT COUNT(*) FROM doc.DocumentLink l JOIN doc.Document d ON d.Id = l.DocumentId AND d.IsDeleted = 0
            WHERE l.TenantId = @tenantId AND l.DocumentId = @documentId AND l.EntityName = @entityName AND l.EntityId = @entityId
            """, new { tenantId, documentId, entityName, entityId }) > 0;

    public Task<TenderDocumentRef?> DocumentAsync(long tenantId, long documentId) =>
        FirstAsync<TenderDocumentRef?>(DocSql + " WHERE d.TenantId = @tenantId AND d.Id = @documentId AND d.IsDeleted = 0", new { tenantId, documentId });

    public Task<long> InsertAnalysisAsync(long tenantId, long companyId, NewTenderAnalysis a, long userId) => ScalarAsync<long>("""
        INSERT tnd.DocumentAnalysis(TenantId, CompanyId, TenderPackageId, DocumentId, DocumentVersionId, VersionNo, FileName, TextSource, PageCount, CharCount,
            Status, Model, TokensIn, TokensOut, ProposedCount, KeptCount, DiscardedCount, Message, CreatedBy)
        OUTPUT INSERTED.Id
        VALUES (@tenantId, @companyId, @TenderPackageId, @DocumentId, @DocumentVersionId, @VersionNo, @FileName, @TextSource, @PageCount, @CharCount,
            @Status, @Model, @TokensIn, @TokensOut, @Proposed, @Kept, @Discarded, @Message, @userId)
        """, new
    {
        tenantId, companyId, a.TenderPackageId, a.DocumentId, a.DocumentVersionId, a.VersionNo, a.FileName, a.TextSource, a.PageCount, a.CharCount, a.Status,
        a.Model, a.TokensIn, a.TokensOut, a.Proposed, a.Kept, a.Discarded, a.Message, userId,
    });

    public Task InsertPagesAsync(long tenantId, long analysisId, IReadOnlyList<string> pages) =>
        ExecAsync("INSERT tnd.DocumentPage(TenantId, AnalysisId, PageNo, Content) VALUES (@tenantId, @analysisId, @PageNo, @Content)",
            pages.Select((p, i) => new { tenantId, analysisId, PageNo = i + 1, Content = p }).ToList());

    public async Task<IReadOnlyList<TenderAnalysisDto>> AnalysesAsync(long packageId) =>
        (await QueryAsync<TenderAnalysisDto>("""
            SELECT a.Id, a.DocumentId, a.VersionNo, a.FileName, a.TextSource, a.PageCount, a.CharCount, a.Status, a.Model, a.ProposedCount, a.KeptCount,
                   a.DiscardedCount, a.Message, a.CreatedAt, u.FullName AS CreatedByName
            FROM tnd.DocumentAnalysis a LEFT JOIN core.AppUser u ON u.Id = a.CreatedBy
            WHERE a.TenderPackageId = @packageId ORDER BY a.CreatedAt DESC, a.Id DESC
            """, new { packageId })).ToList();

    public Task<TenderAnalysisRow?> AnalysisAsync(long tenantId, long id) => FirstAsync<TenderAnalysisRow?>(
        "SELECT Id, TenderPackageId, PageCount FROM tnd.DocumentAnalysis WHERE TenantId = @tenantId AND Id = @id", new { tenantId, id });

    public Task<string?> PageAsync(long analysisId, int pageNo) => FirstAsync<string?>(
        "SELECT Content FROM tnd.DocumentPage WHERE AnalysisId = @analysisId AND PageNo = @pageNo", new { analysisId, pageNo });

    // ------------------------------------------------------------------ requirements
    private static readonly string ReqSql = $"""
        SELECT r.Id, r.TenderPackageId, r.AnalysisId, r.PageNo, a.FileName, r.Category, r.Title, r.Quote, r.Summary, r.Value, r.Unit, r.Confidence,
               r.IsMandatory, r.Source, r.Status, r.CheckNote, r.ReviewNote, rv.FullName AS ReviewedByName, r.ReviewedAt, r.Compliance, r.ComplianceNote,
               r.ResponsibleUserId, rs.FullName AS ResponsibleName, CAST(r.DueDate AS datetime2) AS DueDate, r.CreatedAt, {RowVersionB64("r.RowVersion")} AS RowVersion
        FROM tnd.Requirement r LEFT JOIN tnd.DocumentAnalysis a ON a.Id = r.AnalysisId
        LEFT JOIN core.AppUser rv ON rv.Id = r.ReviewedBy LEFT JOIN core.AppUser rs ON rs.Id = r.ResponsibleUserId
        """;

    public async Task<IReadOnlyList<RequirementDto>> RequirementsAsync(long packageId) =>
        (await QueryAsync<RequirementRow>(ReqSql + """
             WHERE r.TenderPackageId = @packageId
            ORDER BY CASE r.Status WHEN N'AI_EXTRACTED' THEN 0 WHEN N'USER_CONFIRMED' THEN 1 ELSE 2 END, r.Category, r.PageNo, r.Id
            """, new { packageId })).Select(r => r.Dto()).ToList();

    public async Task<RequirementDto?> RequirementAsync(long tenantId, long id) =>
        (await FirstAsync<RequirementRow?>(ReqSql + " WHERE r.TenantId = @tenantId AND r.Id = @id", new { tenantId, id }))?.Dto();

    public Task<long> InsertRequirementAsync(long tenantId, long companyId, long packageId, NewRequirement r, long userId) => ScalarAsync<long>("""
        INSERT tnd.Requirement(TenantId, CompanyId, TenderPackageId, AnalysisId, PageNo, Category, Title, Quote, Summary, Value, Unit, Confidence, IsMandatory,
            Source, Status, CheckNote, ReviewNote, ReviewedBy, ReviewedAt, CreatedBy)
        OUTPUT INSERTED.Id
        VALUES (@tenantId, @companyId, @packageId, @AnalysisId, @PageNo, @Category, @Title, @Quote, @Summary, @Value, @Unit, @Confidence, @IsMandatory,
            @Source, @Status, @CheckNote, @ReviewNote,
            CASE WHEN @Source = N'USER' THEN @userId END, CASE WHEN @Source = N'USER' THEN SYSUTCDATETIME() END, @userId)
        """, new
    {
        tenantId, companyId, packageId, r.AnalysisId, r.PageNo, r.Category, r.Title, r.Quote, r.Summary, r.Value, r.Unit, r.Confidence, r.IsMandatory,
        r.Source, r.Status, r.CheckNote, r.ReviewNote, userId,
    });

    public async Task<bool> ReviewRequirementAsync(long id, string status, string category, string title, decimal? value, string? unit, bool mandatory,
        string? note, byte[] rowVersion, long userId) =>
        await ExecAsync("""
            UPDATE tnd.Requirement SET Status = @status, Category = @category, Title = @title, Value = @value, Unit = @unit, IsMandatory = @mandatory,
                ReviewNote = @note, ReviewedBy = @userId, ReviewedAt = SYSUTCDATETIME(), UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE Id = @id AND RowVersion = @rowVersion
            """, new { id, status, category, title, value, unit, mandatory, note, rowVersion, userId }) == 1;

    public async Task<bool> SetComplianceAsync(long id, string compliance, string? note, long? responsibleUserId, DateOnly? dueDate, byte[] rowVersion,
        long userId) =>
        await ExecAsync("""
            UPDATE tnd.Requirement SET Compliance = @compliance, ComplianceNote = @note, ResponsibleUserId = @responsibleUserId, DueDate = @due,
                UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE Id = @id AND RowVersion = @rowVersion
            """, new { id, compliance, note, responsibleUserId, due = D(dueDate), rowVersion, userId }) == 1;

    public async Task<bool> UserInTenantAsync(long tenantId, long userId) =>
        await ScalarAsync<int>("""
            SELECT COUNT(*) FROM core.AppUser WHERE TenantId = @tenantId AND Id = @userId AND Status = N'ACTIVE' AND IsLocked = 0 AND UserType = N'INTERNAL'
            """, new { tenantId, userId }) > 0;

    // ------------------------------------------------------------------ bid / no-bid
    public async Task<IReadOnlyList<BidCriterionRow>> CriteriaAsync(long companyId) =>
        (await QueryAsync<BidCriterionRow>("""
            SELECT Id, Code, Name, Guidance, Weight, IsKnockout, SortOrder, IsActive FROM tnd.BidCriterion WHERE CompanyId = @companyId
            ORDER BY IsActive DESC, SortOrder, Id
            """, new { companyId })).ToList();

    public Task LockCriteriaAsync(long companyId) =>
        ExecAsync("SELECT Id FROM core.Company WITH (UPDLOCK, HOLDLOCK) WHERE Id = @companyId", new { companyId });

    public Task UpsertCriterionAsync(long tenantId, long companyId, BidCriterionInput c, string code, long userId) => ExecAsync("""
        UPDATE tnd.BidCriterion SET Name = @Name, Guidance = @Guidance, Weight = @Weight, IsKnockout = @IsKnockout, SortOrder = @SortOrder, IsActive = @IsActive,
            UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
        WHERE CompanyId = @companyId AND Code = @code;
        IF @@ROWCOUNT = 0
            INSERT tnd.BidCriterion(TenantId, CompanyId, Code, Name, Guidance, Weight, IsKnockout, SortOrder, IsActive, CreatedBy)
            VALUES (@tenantId, @companyId, @code, @Name, @Guidance, @Weight, @IsKnockout, @SortOrder, @IsActive, @userId);
        """, new { tenantId, companyId, code, c.Name, c.Guidance, c.Weight, c.IsKnockout, c.SortOrder, c.IsActive, userId });

    public Task DeactivateCriteriaExceptAsync(long companyId, IReadOnlyList<string> codes, long userId) => ExecAsync("""
        UPDATE tnd.BidCriterion SET IsActive = 0, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
        WHERE CompanyId = @companyId AND IsActive = 1 AND Code NOT IN @codes
        """, new { companyId, codes, userId });

    private const string EvalSql = """
        SELECT e.Id, e.TenantId, e.CompanyId, e.TenderPackageId, e.EvaluationNo, e.Status, e.Score, e.AssessedWeightPct, e.Recommendation, e.Rationale,
               e.Conditions, e.Decision, e.DecisionNote, d.FullName AS DecidedByName, e.DecidedAt, e.CreatedAt, c.FullName AS CreatedByName, e.RowVersion,
               e.WorkflowInstanceId, e.CreatedBy
        FROM tnd.BidEvaluation e LEFT JOIN core.AppUser d ON d.Id = e.DecidedBy LEFT JOIN core.AppUser c ON c.Id = e.CreatedBy
        """;

    public async Task<IReadOnlyList<BidEvaluationRow>> EvaluationsAsync(long packageId) =>
        (await QueryAsync<BidEvaluationRow>(EvalSql + " WHERE e.TenderPackageId = @packageId ORDER BY e.EvaluationNo DESC", new { packageId })).ToList();

    public Task<BidEvaluationRow?> EvaluationAsync(long tenantId, long id) =>
        FirstAsync<BidEvaluationRow?>(EvalSql + " WHERE e.TenantId = @tenantId AND e.Id = @id", new { tenantId, id });

    public async Task<IReadOnlyList<BidScoreRow>> ScoresAsync(IReadOnlyList<long> evaluationIds) =>
        evaluationIds.Count == 0 ? [] : (await QueryAsync<BidScoreRow>("""
            SELECT Id, EvaluationId, CriterionId, CriterionCode, CriterionName, Weight, IsKnockout, SortOrder, CAST(Score AS int) AS Score,
                   CAST(SuggestedScore AS int) AS SuggestedScore, Facts, Note
            FROM tnd.BidEvaluationScore WHERE EvaluationId IN @evaluationIds ORDER BY EvaluationId, SortOrder, Id
            """, new { evaluationIds })).ToList();

    public Task<int> NextEvaluationNoAsync(long packageId) =>
        ScalarAsync<int>("SELECT ISNULL(MAX(EvaluationNo), 0) + 1 FROM tnd.BidEvaluation WITH (UPDLOCK, HOLDLOCK) WHERE TenderPackageId = @packageId",
            new { packageId });

    public async Task<long> InsertEvaluationAsync(long tenantId, long companyId, long packageId, int no, IReadOnlyList<NewBidScore> scores, long userId)
    {
        var id = await ScalarAsync<long>("""
            INSERT tnd.BidEvaluation(TenantId, CompanyId, TenderPackageId, EvaluationNo, Status, CreatedBy)
            OUTPUT INSERTED.Id VALUES (@tenantId, @companyId, @packageId, @no, N'DRAFT', @userId)
            """, new { tenantId, companyId, packageId, no, userId });
        if (scores.Count > 0)
            await ExecAsync("""
                INSERT tnd.BidEvaluationScore(TenantId, EvaluationId, CriterionId, CriterionCode, CriterionName, Weight, IsKnockout, SortOrder, SuggestedScore, Facts)
                VALUES (@tenantId, @id, @CriterionId, @Code, @Name, @Weight, @IsKnockout, @SortOrder, @SuggestedScore, @Facts)
                """, scores.Select(s => new
            {
                tenantId, id, s.CriterionId, s.Code, s.Name, s.Weight, s.IsKnockout, s.SortOrder, s.SuggestedScore,
                Facts = s.Facts is { Length: > 2000 } f ? f[..2000] : s.Facts,
            }).ToList());
        return id;
    }

    public Task SupersedeDecidedAsync(long packageId, long userId) => ExecAsync("""
        UPDATE tnd.BidEvaluation SET Status = N'SUPERSEDED', UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
        WHERE TenderPackageId = @packageId AND Status = N'DECIDED'
        """, new { packageId, userId });

    public Task SetScoreAsync(long evaluationId, long criterionId, int? score, string? note) => ExecAsync("""
        UPDATE tnd.BidEvaluationScore SET Score = @score, Note = @note WHERE EvaluationId = @evaluationId AND CriterionId = @criterionId
        """, new { evaluationId, criterionId, score = (byte?)score, note });

    public Task SetFactsAsync(long evaluationId, long criterionId, int? suggested, string? facts) => ExecAsync("""
        UPDATE tnd.BidEvaluationScore SET SuggestedScore = @suggested, Facts = @facts WHERE EvaluationId = @evaluationId AND CriterionId = @criterionId
        """, new { evaluationId, criterionId, suggested = (byte?)suggested, facts = facts is { Length: > 2000 } f ? f[..2000] : facts });

    public async Task<bool> SetOutcomeAsync(long id, decimal? score, decimal assessedPct, string recommendation, string rationale, string? conditions,
        byte[] rowVersion, long userId) =>
        await ExecAsync("""
            UPDATE tnd.BidEvaluation SET Score = @score, AssessedWeightPct = @assessedPct, Recommendation = @recommendation, Rationale = @rationale,
                Conditions = @conditions, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE Id = @id AND Status = N'DRAFT' AND RowVersion = @rowVersion
            """, new { id, score, assessedPct, recommendation, rationale, conditions, rowVersion, userId }) == 1;

    public async Task<bool> ProposeAsync(long id, string decision, string note, long instanceId, byte[] rowVersion, long userId) =>
        await ExecAsync("""
            UPDATE tnd.BidEvaluation SET Status = N'PENDING_APPROVAL', Decision = @decision, DecisionNote = @note, WorkflowInstanceId = @instanceId,
                UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE Id = @id AND Status = N'DRAFT' AND RowVersion = @rowVersion
            """, new { id, decision, note, instanceId, rowVersion, userId }) == 1;

    public async Task<bool> DecideAsync(long id, long instanceId, long userId) =>
        await ExecAsync("""
            UPDATE tnd.BidEvaluation SET Status = N'DECIDED', DecidedBy = @userId, DecidedAt = SYSUTCDATETIME(), UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE Id = @id AND Status = N'PENDING_APPROVAL' AND WorkflowInstanceId = @instanceId
            """, new { id, instanceId, userId }) == 1;

    public async Task<bool> BackToDraftAsync(long id, long instanceId, long userId) =>
        await ExecAsync("""
            UPDATE tnd.BidEvaluation SET Status = N'DRAFT', Decision = NULL, DecisionNote = NULL, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE Id = @id AND Status = N'PENDING_APPROVAL' AND WorkflowInstanceId = @instanceId
            """, new { id, instanceId, userId }) == 1;

    /// <summary>Counts only – receivable amounts of the investor are never returned to the tender screen.</summary>
    public Task<TenderFactsRow> FactsAsync(long tenantId, long companyId, TiPackage p, DateOnly today) => FirstAsync<TenderFactsRow>("""
        SELECT
          (SELECT COUNT(*) FROM prj.Project WHERE TenantId = @tenantId AND CompanyId = @companyId AND InvestorPartnerId = @investor AND IsDeleted = 0
             AND Status <> N'CANCELLED') AS SameInvestorProjects,
          (SELECT COUNT(*) FROM prj.Project WHERE TenantId = @tenantId AND CompanyId = @companyId AND IsDeleted = 0 AND Status IN (N'PLANNING', N'ACTIVE')) AS ActiveProjects,
          (SELECT COUNT(*) FROM tnd.TenderPackage WHERE TenantId = @tenantId AND CompanyId = @companyId AND IsDeleted = 0 AND Status = N'WON') AS TendersWon,
          (SELECT COUNT(*) FROM tnd.TenderPackage WHERE TenantId = @tenantId AND CompanyId = @companyId AND IsDeleted = 0 AND Status = N'LOST') AS TendersLost,
          (SELECT COUNT(*) FROM tnd.TenderPackage WHERE TenantId = @tenantId AND CompanyId = @companyId AND IsDeleted = 0 AND Status = N'WON'
             AND InvestorPartnerId = @investor) AS WonWithInvestor,
          (SELECT COUNT(*) FROM tnd.Competitor WHERE TenantId = @tenantId AND TenderPackageId = @packageId) AS Competitors,
          (SELECT COUNT(*) FROM fin.Receivable WHERE TenantId = @tenantId AND CompanyId = @companyId AND PartnerId = @investor
             AND Status IN (N'OPEN', N'PARTIALLY_RECEIVED')) AS InvestorReceivables,
          (SELECT COUNT(*) FROM fin.Receivable WHERE TenantId = @tenantId AND CompanyId = @companyId AND PartnerId = @investor
             AND Status IN (N'OPEN', N'PARTIALLY_RECEIVED') AND DueDate < @today) AS InvestorOverdue,
          ISNULL((SELECT MAX(DATEDIFF(DAY, DueDate, @today)) FROM fin.Receivable WHERE TenantId = @tenantId AND CompanyId = @companyId AND PartnerId = @investor
             AND Status IN (N'OPEN', N'PARTIALLY_RECEIVED') AND DueDate < @today), 0) AS MaxDaysOverdue
        """, new { tenantId, companyId, investor = p.InvestorPartnerId, packageId = p.Id, today = D(today) })!;

    // ------------------------------------------------------------------ pricing
    private const string ScenarioSql = """
        SELECT s.Id, s.TenantId, s.TenderPackageId, s.ScenarioName, s.ScenarioType, s.EstimateId, e.EstimateNo, s.CompanyOverheadPct, s.ContingencyPct,
               s.InsurancePct, s.ProfitPct, s.VatPct, s.Status, s.Note, s.CreatedAt, u.FullName AS CreatedByName, s.RowVersion, s.CommercialDiscountPct
        FROM tnd.PricingScenario s LEFT JOIN est.Estimate e ON e.Id = s.EstimateId LEFT JOIN core.AppUser u ON u.Id = s.CreatedBy
        """;

    public async Task<IReadOnlyList<PricingScenarioRow>> ScenariosAsync(long packageId) =>
        (await QueryAsync<PricingScenarioRow>(ScenarioSql + " WHERE s.TenderPackageId = @packageId ORDER BY CASE s.Status WHEN N'ACTIVE' THEN 0 ELSE 1 END, s.Id",
            new { packageId })).ToList();

    public Task<PricingScenarioRow?> ScenarioAsync(long tenantId, long id) =>
        FirstAsync<PricingScenarioRow?>(ScenarioSql + " WHERE s.TenantId = @tenantId AND s.Id = @id", new { tenantId, id });

    public async Task<IReadOnlyList<PricingLineRow>> LinesAsync(IReadOnlyList<long> scenarioIds) =>
        scenarioIds.Count == 0 ? [] : (await QueryAsync<PricingLineRow>(
            "SELECT ScenarioId, Component, Amount, Basis, Note FROM tnd.PricingScenarioLine WHERE ScenarioId IN @scenarioIds ORDER BY ScenarioId, Id",
            new { scenarioIds })).ToList();

    public async Task<bool> ScenarioNameExistsAsync(long packageId, string name, long? excludeId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM tnd.PricingScenario WHERE TenderPackageId = @packageId AND ScenarioName = @name AND (@excludeId IS NULL OR Id <> @excludeId)",
            new { packageId, name, excludeId }) > 0;

    private static object Figures(NewPricingScenario s) => new
    {
        s.ScenarioName, s.ScenarioType, s.EstimateId, s.CompanyOverheadPct, s.ContingencyPct, s.InsurancePct, s.ProfitPct, s.VatPct,
        s.Figures.CostBase, s.Figures.TotalCost, ProfitAmount = s.Figures.Profit, s.Figures.PriceExclVat, VatAmount = s.Figures.Vat, s.Figures.BidPrice, s.Note,
        s.CommercialDiscountPct, DiscountAmount = s.Figures.Discount,
    };

    public Task<long> InsertScenarioAsync(long tenantId, long companyId, long packageId, NewPricingScenario s, long userId)
    {
        var p = new Dapper.DynamicParameters(Figures(s));
        p.AddDynamicParams(new { tenantId, companyId, packageId, userId });
        return ScalarAsync<long>("""
            INSERT tnd.PricingScenario(TenantId, CompanyId, TenderPackageId, ScenarioName, ScenarioType, EstimateId, CompanyOverheadPct, ContingencyPct,
                InsurancePct, ProfitPct, VatPct, CostBase, TotalCost, ProfitAmount, PriceExclVat, VatAmount, BidPrice, Note, CreatedBy, CommercialDiscountPct,
                DiscountAmount)
            OUTPUT INSERTED.Id
            VALUES (@tenantId, @companyId, @packageId, @ScenarioName, @ScenarioType, @EstimateId, @CompanyOverheadPct, @ContingencyPct, @InsurancePct,
                @ProfitPct, @VatPct, @CostBase, @TotalCost, @ProfitAmount, @PriceExclVat, @VatAmount, @BidPrice, @Note, @userId, @CommercialDiscountPct,
                @DiscountAmount)
            """, p);
    }

    public async Task<bool> UpdateScenarioAsync(long id, NewPricingScenario s, byte[] rowVersion, long userId)
    {
        var p = new Dapper.DynamicParameters(Figures(s));
        p.AddDynamicParams(new { id, rowVersion, userId });
        return await ExecAsync("""
            UPDATE tnd.PricingScenario SET ScenarioName = @ScenarioName, ScenarioType = @ScenarioType, EstimateId = @EstimateId,
                CompanyOverheadPct = @CompanyOverheadPct, ContingencyPct = @ContingencyPct, InsurancePct = @InsurancePct, ProfitPct = @ProfitPct, VatPct = @VatPct,
                CostBase = @CostBase, TotalCost = @TotalCost, ProfitAmount = @ProfitAmount, PriceExclVat = @PriceExclVat, VatAmount = @VatAmount,
                BidPrice = @BidPrice, Note = @Note, CommercialDiscountPct = @CommercialDiscountPct, DiscountAmount = @DiscountAmount,
                UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE Id = @id AND Status = N'ACTIVE' AND RowVersion = @rowVersion
            """, p) == 1;
    }

    public async Task ReplaceLinesAsync(long tenantId, long scenarioId, IReadOnlyList<PricingLineDto> lines)
    {
        await ExecAsync("DELETE tnd.PricingScenarioLine WHERE ScenarioId = @scenarioId", new { scenarioId });
        if (lines.Count > 0)
            await ExecAsync("""
                INSERT tnd.PricingScenarioLine(TenantId, ScenarioId, Component, Amount, Basis, Note) VALUES (@tenantId, @scenarioId, @Component, @Amount, @Basis, @Note)
                """, lines.Select(l => new { tenantId, scenarioId, l.Component, l.Amount, l.Basis, l.Note }).ToList());
    }

    public async Task<bool> SetScenarioStatusAsync(long id, string status, byte[] rowVersion, long userId) =>
        await ExecAsync("""
            UPDATE tnd.PricingScenario SET Status = @status, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId WHERE Id = @id AND RowVersion = @rowVersion
            """, new { id, status, rowVersion, userId }) == 1;

    public async Task<IReadOnlyList<TenderEstimateRef>> EstimatesAsync(long tenantId, long packageId) =>
        (await QueryAsync<TenderEstimateRef>("""
            SELECT e.Id, e.EstimateNo, e.Status, e.DirectCost, e.TotalAmount, (SELECT COUNT(*) FROM est.EstimateLine l WHERE l.EstimateId = e.Id) AS Lines
            FROM est.Estimate e
            WHERE e.TenantId = @tenantId AND e.TenderPackageId = @packageId AND e.IsDeleted = 0
            ORDER BY e.Id DESC
            """, new { tenantId, packageId })).ToList();

    public async Task<IReadOnlyList<(string Element, decimal Amount)>> EstimateElementsAsync(long estimateId) =>
        (await QueryAsync<(string, decimal)>(
            "SELECT CostElement, SUM(Amount) FROM est.EstimateLine WHERE EstimateId = @estimateId GROUP BY CostElement ORDER BY CostElement",
            new { estimateId })).ToList();

    public async Task<IReadOnlyList<CompetitorPrice>> CompetitorsAsync(long packageId) =>
        (await QueryAsync<CompetitorPrice>(
            "SELECT CompetitorName, BidPrice, [Rank], IsWinner FROM tnd.Competitor WHERE TenderPackageId = @packageId ORDER BY ISNULL([Rank], 999), CompetitorName",
            new { packageId })).ToList();

    // ------------------------------------------------------------------ BOQ history
    public async Task<IReadOnlyList<UomRef>> UomsAsync(long tenantId) =>
        (await QueryAsync<UomRef>("SELECT Id, UomCode AS Code, UomName AS Name FROM mat.Uom WHERE TenantId IS NULL OR TenantId = @tenantId ORDER BY UomCode",
            new { tenantId })).ToList();

    /// <summary>Unit prices of approved purchase orders (last 12 months) of the same company, in the material's base unit only.</summary>
    public async Task<IReadOnlyList<PriceSample>> MaterialPricesAsync(long tenantId, long companyId, IReadOnlyList<long> materialIds) =>
        materialIds.Count == 0 ? [] : (await QueryAsync<PriceSample>("""
            SELECT TOP (5000) l.MaterialId AS [Key], l.UnitPrice
            FROM pur.PurchaseOrderLine l JOIN pur.PurchaseOrder o ON o.Id = l.PoId JOIN mat.Material m ON m.Id = l.MaterialId
            WHERE o.TenantId = @tenantId AND o.CompanyId = @companyId AND o.IsDeleted = 0
              AND o.Status IN (N'APPROVED', N'SENT', N'PARTIALLY_RECEIVED', N'RECEIVED', N'CLOSED')
              AND o.OrderDate >= DATEADD(MONTH, -12, CAST(SYSUTCDATETIME() AS date)) AND l.UnitPrice > 0 AND l.UomId = m.BaseUomId
              AND l.MaterialId IN @materialIds
            ORDER BY o.OrderDate DESC
            """, new { tenantId, companyId, materialIds })).ToList();

    /// <summary>Unit prices of the same cost code + unit in OTHER approved/locked BOQs of the company.</summary>
    public async Task<IReadOnlyList<PriceSample>> CostCodePricesAsync(long tenantId, long companyId, long excludeBoqId, IReadOnlyList<(long CostCodeId, long UomId)> keys)
    {
        if (keys.Count == 0) return [];
        var costCodes = keys.Select(k => k.CostCodeId).Distinct().ToList();
        var rows = await QueryAsync<(long CostCodeId, long UomId, decimal UnitPrice)>("""
            SELECT TOP (5000) i.CostCodeId, i.UomId, i.UnitPrice
            FROM est.BoqItem i JOIN est.Boq b ON b.Id = i.BoqId
            WHERE b.TenantId = @tenantId AND b.CompanyId = @companyId AND b.IsDeleted = 0 AND b.Status IN (N'APPROVED', N'LOCKED') AND b.Id <> @excludeBoqId
              AND i.ItemType <> N'SECTION' AND i.UnitPrice > 0 AND i.UomId IS NOT NULL AND i.CostCodeId IN @costCodes
            ORDER BY b.Id DESC
            """, new { tenantId, companyId, excludeBoqId, costCodes });
        var wanted = keys.ToHashSet();
        return rows.Where(r => wanted.Contains((r.CostCodeId, r.UomId)))
            .Select(r => new PriceSample(BoqIntelService.CostKey(r.CostCodeId, r.UomId), r.UnitPrice)).ToList();
    }

    // ------------------------------------------------------------------ deadline job
    public async Task<IReadOnlyList<(long TenantId, long CompanyId)>> DeadlineCompaniesAsync(DateTime nowUtc, DateTime untilUtc) =>
        (await QueryAsync<(long, long)>("""
            SELECT DISTINCT TenantId, CompanyId FROM tnd.TenderPackage
            WHERE IsDeleted = 0 AND Status IN (N'PREPARING', N'PRICE_APPROVAL') AND SubmissionDeadline > @nowUtc AND SubmissionDeadline <= @untilUtc
            """, new { nowUtc, untilUtc })).ToList();

    public async Task<IReadOnlyList<TiPackage>> DeadlinePackagesAsync(long tenantId, long companyId, DateTime nowUtc, DateTime untilUtc) =>
        (await QueryAsync<TiPackage>(PackageSql + """
             WHERE t.TenantId = @tenantId AND t.CompanyId = @companyId AND t.IsDeleted = 0 AND t.Status IN (N'PREPARING', N'PRICE_APPROVAL')
              AND t.SubmissionDeadline > @nowUtc AND t.SubmissionDeadline <= @untilUtc
            ORDER BY t.SubmissionDeadline
            """, new { tenantId, companyId, nowUtc, untilUtc })).ToList();

    public async Task<bool> EventExistsAsync(long tenantId, string key) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM ai.BusinessEvent WHERE TenantId = @tenantId AND IdempotencyKey = @key", new { tenantId, key }) > 0;
}
