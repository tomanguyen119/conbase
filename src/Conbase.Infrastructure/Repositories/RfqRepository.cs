using Conbase.Application.Abstractions;
using Conbase.Application.Rfqs;
using Conbase.Infrastructure.Data;
using Conbase.Infrastructure.Services;
using Conbase.Shared;

namespace Conbase.Infrastructure.Repositories;

public sealed class RfqRepository(IDbSession db) : RepositoryBase(db), IRfqRepository
{
    private static readonly Dictionary<string, string> Sorts = new()
    {
        ["rfqNo"] = "r.RfqNo", ["title"] = "r.Title", ["deadlineAt"] = "r.DeadlineAt", ["status"] = "r.Status", ["projectName"] = "p.ProjectName",
    };

    public async Task<PagedResult<RfqListItem>> ListAsync(long tenantId, long companyId, RfqQuery q, ProjectScope scope, long userId)
    {
        var where = $"""
            r.TenantId = @tenantId AND r.CompanyId = @companyId AND r.IsDeleted = 0 AND p.IsDeleted = 0
            AND (@projectId IS NULL OR r.ProjectId = @projectId) AND (@status IS NULL OR r.Status = @status)
            AND (@search IS NULL OR r.RfqNo LIKE @search OR r.Title LIKE @search OR p.ProjectName LIKE @search OR p.ProjectCode LIKE @search)
            AND {ScopeSql.ProjectPredicate}
            """;
        const string from = "FROM pur.Rfq r JOIN prj.Project p ON p.Id = r.ProjectId JOIN core.Currency cu ON cu.Id = r.CurrencyId";
        var p = ScopeSql.Params(scope, userId, new { tenantId, companyId, projectId = q.ProjectId, status = q.Status, search = Like(q.Search), q.Offset, q.PageSize });
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) {from} WHERE {where}", p);
        var order = q.Sort is null || !Sorts.ContainsKey(q.Sort) ? "r.CreatedAt DESC" : q.ResolveSort(Sorts, "r.Id");
        var items = await QueryAsync<RfqListItem>($"""
            SELECT r.Id, r.RfqNo, r.Title, r.RfqType, r.ProjectId, p.ProjectCode, p.ProjectName, r.DeadlineAt, r.Status,
                   (SELECT COUNT(*) FROM pur.RfqInvitation i WHERE i.RfqId = r.Id) AS Invited,
                   (SELECT COUNT(*) FROM pur.RfqInvitation i WHERE i.RfqId = r.Id AND i.Status = N'SUBMITTED') AS Submitted,
                   cu.CurrencyCode
            {from} WHERE {where} ORDER BY {order}, r.Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<RfqListItem>(items.ToList(), q.Page, q.PageSize, total);
    }

    private const string HeadSelect = """
        SELECT r.Id, r.TenantId, r.CompanyId, r.RfqNo, r.Title, r.RfqType, r.ProjectId, r.DeadlineAt, r.OpenedAt, r.CurrencyId, r.Status, r.CreatedBy,
               r.PurchaseRequestId, r.WorkPackageId
        FROM pur.Rfq r
        """;

    public Task<RfqHeadRow?> GetHeadAsync(long tenantId, long companyId, long id, bool forUpdate = false) =>
        FirstAsync<RfqHeadRow?>($"""
            {(forUpdate ? HeadSelect.Replace("FROM pur.Rfq r", "FROM pur.Rfq r WITH (UPDLOCK, ROWLOCK)") : HeadSelect)}
            WHERE r.TenantId = @tenantId AND r.CompanyId = @companyId AND r.Id = @id AND r.IsDeleted = 0
            """, new { tenantId, companyId, id });

    public Task<RfqHeadRow?> GetHeadByIdAsync(long tenantId, long id) =>
        FirstAsync<RfqHeadRow?>($"{HeadSelect} WHERE r.TenantId = @tenantId AND r.Id = @id AND r.IsDeleted = 0", new { tenantId, id });

    private sealed record DetailRow(long Id, string RfqNo, string Title, string RfqType, long ProjectId, string ProjectCode, string ProjectName, int RoundNo,
        DateTime? IssueDate, DateTime DeadlineAt, bool IsSealed, DateTime? ClosedAt, DateTime? OpenedAt, string? OpenedByName, string CurrencyCode,
        string? DeliveryLocation, string? Terms, string Status, string RowVersion, DateTime CreatedAt, long? CreatedBy, long? PurchaseRequestId, string? PrNo,
        long? WorkPackageId, string? WorkPackageCode);

    private const string LineSelect = """
        SELECT l.Id, l.[LineNo], l.MaterialId, m.MaterialCode, l.Description, l.Specification, l.UomId, u.UomCode, l.Quantity, l.PrLineId, l.BoqItemId
        FROM pur.RfqLine l JOIN mat.Uom u ON u.Id = l.UomId LEFT JOIN mat.Material m ON m.Id = l.MaterialId
        """;

    public async Task<RfqDetail?> GetAsync(long tenantId, long id, bool pricesVisible)
    {
        using var g = await MultiAsync($"""
            SELECT r.Id, r.RfqNo, r.Title, r.RfqType, r.ProjectId, p.ProjectCode, p.ProjectName, r.RoundNo, r.IssueDate, r.DeadlineAt, r.IsSealed, r.ClosedAt,
                   r.OpenedAt, ou.FullName AS OpenedByName, cu.CurrencyCode, r.DeliveryLocation, r.Terms, r.Status, {RowVersionB64("r.RowVersion")} AS RowVersion,
                   r.CreatedAt, r.CreatedBy, r.PurchaseRequestId, pr.PrNo, r.WorkPackageId, wp.PackageCode AS WorkPackageCode
            FROM pur.Rfq r JOIN prj.Project p ON p.Id = r.ProjectId JOIN core.Currency cu ON cu.Id = r.CurrencyId LEFT JOIN core.AppUser ou ON ou.Id = r.OpenedBy
            LEFT JOIN pur.PurchaseRequest pr ON pr.Id = r.PurchaseRequestId LEFT JOIN sub.WorkPackage wp ON wp.Id = r.WorkPackageId
            WHERE r.TenantId = @tenantId AND r.Id = @id AND r.IsDeleted = 0;

            {LineSelect} WHERE l.RfqId = @id ORDER BY l.[LineNo];

            SELECT i.Id, i.PartnerId, pa.PartnerName, i.ContactEmail, i.InvitedAt, i.FirstViewedAt, i.Status,
                   (SELECT MAX(q.SubmittedAt) FROM pur.Quotation q WHERE q.InvitationId = i.Id) AS LastSubmittedAt,
                   (SELECT COUNT(*) FROM pur.Quotation q WHERE q.InvitationId = i.Id) AS Revisions
            FROM pur.RfqInvitation i JOIN core.Partner pa ON pa.Id = i.PartnerId WHERE i.RfqId = @id ORDER BY pa.PartnerName;

            SELECT q.Id, q.PartnerId, pa.PartnerName, q.RevisionNo, q.SubmittedAt, q.SubmittedByName,
                   CASE WHEN @visible = 1 THEN q.TotalAmount END AS TotalAmount,
                   CASE WHEN @visible = 1 THEN q.DeliveryDays END AS DeliveryDays,
                   CASE WHEN @visible = 1 THEN q.ValidUntil END AS ValidUntil, q.Status
            FROM pur.Quotation q JOIN core.Partner pa ON pa.Id = q.PartnerId
            WHERE q.RfqId = @id AND q.IsLatest = 1 ORDER BY q.SubmittedAt;

            SELECT a.Id, a.QuotationId, a.PartnerId, pa.PartnerName, a.AwardedAmount, a.Reason, a.Status, a.WorkflowInstanceId, a.ApprovedAt, a.CreatedAt
            FROM pur.RfqAward a WITH (FORCESEEK) JOIN core.Partner pa ON pa.Id = a.PartnerId WHERE a.RfqId = @id AND a.IsDeleted = 0 ORDER BY a.Id DESC;
            """, new { tenantId, id, visible = pricesVisible });
        var r = await g.ReadFirstOrDefaultAsync<DetailRow>();
        if (r is null) return null;
        var lines = (await g.ReadAsync<RfqLineDto>()).ToList();
        var invitations = (await g.ReadAsync<InvitationDto>()).ToList();
        var quotations = (await g.ReadAsync<QuotationSummaryDto>()).ToList();
        var awards = (await g.ReadAsync<AwardDto>()).ToList();
        return new RfqDetail(r.Id, r.RfqNo, r.Title, r.RfqType, r.ProjectId, r.ProjectCode, r.ProjectName, r.RoundNo, r.IssueDate, r.DeadlineAt, r.IsSealed,
            r.ClosedAt, r.OpenedAt, r.OpenedByName, r.CurrencyCode, r.DeliveryLocation, r.Terms, r.Status, r.RowVersion, r.CreatedAt, r.CreatedBy, pricesVisible,
            r.PurchaseRequestId, r.PrNo, r.WorkPackageId, r.WorkPackageCode, lines, invitations, quotations, awards);
    }

    public Task<string?> ProjectStatusAsync(long tenantId, long companyId, long projectId) =>
        FirstAsync<string?>("SELECT Status FROM prj.Project WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id = @projectId AND IsDeleted = 0",
            new { tenantId, companyId, projectId });

    public Task<MaterialRef?> MaterialAsync(long tenantId, long materialId) =>
        FirstAsync<MaterialRef?>(
            "SELECT Id, MaterialName AS Name, BaseUomId, Status FROM mat.Material WHERE TenantId = @tenantId AND Id = @materialId AND IsDeleted = 0", new { tenantId, materialId });

    public async Task<bool> UomUsableAsync(long tenantId, long uomId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM mat.Uom WHERE Id = @uomId AND (TenantId IS NULL OR TenantId = @tenantId)", new { tenantId, uomId }) > 0;

    public Task<long?> FindCurrencyIdAsync(string code) => FirstAsync<long?>("SELECT Id FROM core.Currency WHERE CurrencyCode = @code", new { code });

    public Task<long> InsertAsync(long tenantId, long companyId, string rfqNo, RfqInput i, long currencyId, long userId, long? workPackageId = null) =>
        ScalarAsync<long>("""
            INSERT pur.Rfq(TenantId, CompanyId, RfqNo, Title, RfqType, ProjectId, PurchaseRequestId, WorkPackageId, RoundNo, DeadlineAt, IsSealed, CurrencyId,
                DeliveryLocation, Terms, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @companyId, @rfqNo, @Title, @RfqType, @ProjectId, @PurchaseRequestId, @workPackageId, 1, @DeadlineAt, 1, @currencyId,
                @DeliveryLocation, @Terms, @userId)
            """, new { tenantId, companyId, rfqNo, i.Title, i.RfqType, i.ProjectId, i.PurchaseRequestId, workPackageId, i.DeadlineAt, currencyId, i.DeliveryLocation, i.Terms, userId });

    public async Task<bool> UpdateAsync(long id, RfqInput i, long currencyId, byte[] rowVersion, long userId) =>
        await ExecAsync("""
            UPDATE pur.Rfq SET Title = @Title, RfqType = @RfqType, DeadlineAt = @DeadlineAt, CurrencyId = @currencyId, DeliveryLocation = @DeliveryLocation,
                Terms = @Terms, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id AND RowVersion = @rowVersion AND Status = N'DRAFT' AND IsDeleted = 0
            """, new { id, rowVersion, i.Title, i.RfqType, i.DeadlineAt, currencyId, i.DeliveryLocation, i.Terms, userId }) == 1;

    public async Task ReplaceLinesAsync(long tenantId, long rfqId, IReadOnlyList<RfqLineInput> lines, long userId)
    {
        await ExecAsync("DELETE FROM pur.RfqLine WHERE RfqId = @rfqId", new { rfqId });
        for (var n = 0; n < lines.Count; n++)
        {
            var l = lines[n];
            await ExecAsync("""
                INSERT pur.RfqLine(TenantId, RfqId, [LineNo], MaterialId, BoqItemId, PrLineId, Description, Specification, UomId, Quantity, CreatedBy)
                VALUES (@tenantId, @rfqId, @lineNo, @MaterialId, @BoqItemId, @PrLineId, @Description, @Specification, @UomId, @Quantity, @userId)
                """, new { tenantId, rfqId, lineNo = n + 1, l.MaterialId, l.BoqItemId, l.PrLineId, l.Description, l.Specification, l.UomId, l.Quantity, userId });
        }
    }

    public async Task<IReadOnlyList<VendorCandidate>> VendorCandidatesAsync(long tenantId, IReadOnlyList<long> partnerIds) =>
        (await QueryAsync<VendorCandidate>("""
            SELECT p.Id, p.PartnerName, p.IsSupplier, p.IsSubcontractor, p.Status, vp.ApprovalStatus,
                   COALESCE(p.Email, (SELECT TOP 1 c.Email FROM core.PartnerContact c WHERE c.PartnerId = p.Id AND c.IsActive = 1 AND c.Email IS NOT NULL
                                      ORDER BY c.IsPrimary DESC, c.Id)) AS Email
            FROM core.Partner p LEFT JOIN sup.VendorProfile vp ON vp.PartnerId = p.Id AND vp.IsDeleted = 0
            WHERE p.TenantId = @tenantId AND p.Id IN @partnerIds AND p.IsDeleted = 0
            """, new { tenantId, partnerIds })).ToList();

    public async Task<IReadOnlyList<long>> InvitedPartnerIdsAsync(long rfqId) =>
        (await QueryAsync<long>("SELECT PartnerId FROM pur.RfqInvitation WHERE RfqId = @rfqId", new { rfqId })).ToList();

    public Task<long> InsertInvitationAsync(long tenantId, long rfqId, long partnerId, string email, string tokenHash, DateTime expiresAt, DateTime now, long userId) =>
        ScalarAsync<long>("""
            INSERT pur.RfqInvitation(TenantId, RfqId, PartnerId, ContactEmail, AccessTokenHash, TokenExpiresAt, InvitedAt, CreatedBy)
            OUTPUT inserted.Id VALUES (@tenantId, @rfqId, @partnerId, @email, @tokenHash, @expiresAt, @now, @userId)
            """, new { tenantId, rfqId, partnerId, email, tokenHash, expiresAt, now, userId });

    public async Task<bool> DeleteInvitationAsync(long rfqId, long invitationId) =>
        await ExecAsync("""
            DELETE FROM pur.RfqInvitation WHERE RfqId = @rfqId AND Id = @invitationId
              AND NOT EXISTS (SELECT 1 FROM pur.Quotation q WHERE q.InvitationId = @invitationId)
            """, new { rfqId, invitationId }) == 1;

    public Task<int> CountLinesAsync(long rfqId) => ScalarAsync<int>("SELECT COUNT(*) FROM pur.RfqLine WHERE RfqId = @rfqId", new { rfqId });

    public Task SetIssuedAsync(long id, DateTime now, long userId) =>
        ExecAsync("UPDATE pur.Rfq SET Status = N'OPEN', IssueDate = @now, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @id AND Status = N'DRAFT'",
            new { id, now, userId });

    public Task SetStatusAsync(long id, string status, long userId) =>
        ExecAsync("UPDATE pur.Rfq SET Status = @status, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @id", new { id, status, userId });

    public Task SetClosedAsync(long id, DateTime now, long userId) =>
        ExecAsync("""
            UPDATE pur.Rfq SET Status = N'CLOSED', ClosedAt = @now, ClosedBy = @userId, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id AND Status = N'OPEN'
            """, new { id, now, userId });

    public Task SetOpenedAsync(long id, DateTime now, long userId) =>
        ExecAsync("""
            UPDATE pur.Rfq SET Status = N'OPENED', OpenedAt = @now, OpenedBy = @userId, ClosedAt = COALESCE(ClosedAt, @now),
                UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id AND Status = N'CLOSED'
            """, new { id, now, userId });

    public async Task<bool> AllInvitationsAnsweredAsync(long rfqId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM pur.RfqInvitation WHERE RfqId = @rfqId AND Status IN (N'INVITED', N'VIEWED')", new { rfqId }) == 0;

    public async Task<IReadOnlyList<long>> PortalUserIdsAsync(long tenantId, IReadOnlyList<long> partnerIds) =>
        partnerIds.Count == 0 ? [] : (await QueryAsync<long>("""
            SELECT Id FROM core.AppUser WHERE TenantId = @tenantId AND PartnerId IN @partnerIds AND IsDeleted = 0 AND Status = N'ACTIVE'
              AND UserType IN (N'SUPPLIER', N'SUBCONTRACTOR')
            """, new { tenantId, partnerIds })).ToList();

    public Task QueueEmailAsync(long tenantId, string recipient, string subject, string body) =>
        ExecAsync("INSERT core.OutboxMessage(TenantId, Channel, Recipient, Subject, Body) VALUES (@tenantId, N'EMAIL', @recipient, @subject, @body)",
            new { tenantId, recipient, subject, body });

    public Task<QuotationRow?> GetQuotationAsync(long rfqId, long quotationId) =>
        FirstAsync<QuotationRow?>("SELECT Id, RfqId, PartnerId, RevisionNo, TotalAmount, IsLatest, Status FROM pur.Quotation WHERE RfqId = @rfqId AND Id = @quotationId",
            new { rfqId, quotationId });

    private sealed record SupplierRow(long QuotationId, long PartnerId, string PartnerName, int RevisionNo, decimal SubtotalAmount, decimal VatAmount,
        decimal ShippingCost, decimal OtherCost, decimal DiscountAmount, decimal TotalAmount, int? DeliveryDays, string? PaymentTerms, int? WarrantyMonths,
        DateOnly? ValidUntil, int QuotedLines, decimal? AverageScore, int Evaluations);
    private sealed record LineRow(long RfqLineId, int LineNo, string Description, string UomCode, decimal Quantity, decimal? ReferencePrice);
    private sealed record CellRow(long RfqLineId, long QuotationId, decimal UnitPrice, decimal VatRate, decimal Amount, string? BrandOffered, string? Origin);

    public async Task<ComparisonDto> ComparisonAsync(long tenantId, long rfqId, long userId)
    {
        using var g = await MultiAsync("""
            SELECT cu.CurrencyCode FROM pur.Rfq r JOIN core.Currency cu ON cu.Id = r.CurrencyId WHERE r.Id = @rfqId AND r.TenantId = @tenantId;

            SELECT q.Id AS QuotationId, q.PartnerId, pa.PartnerName, q.RevisionNo, q.SubtotalAmount, q.VatAmount, q.ShippingCost, q.OtherCost, q.DiscountAmount,
                   q.TotalAmount, q.DeliveryDays, q.PaymentTerms, q.WarrantyMonths, q.ValidUntil,
                   (SELECT COUNT(*) FROM pur.QuotationLine ql WHERE ql.QuotationId = q.Id) AS QuotedLines,
                   (SELECT CAST(AVG(e.TotalScore) AS decimal(18,4)) FROM pur.BidEvaluation e WHERE e.QuotationId = q.Id) AS AverageScore,
                   (SELECT COUNT(*) FROM pur.BidEvaluation e WHERE e.QuotationId = q.Id) AS Evaluations
            FROM pur.Quotation q JOIN core.Partner pa ON pa.Id = q.PartnerId
            WHERE q.RfqId = @rfqId AND q.IsLatest = 1 AND q.Status = N'SUBMITTED' ORDER BY q.TotalAmount, pa.PartnerName;

            SELECT l.Id AS RfqLineId, l.[LineNo] AS [LineNo], l.Description, u.UomCode, l.Quantity,
                   (SELECT TOP 1 ph.UnitPrice FROM mat.PriceHistory ph WHERE ph.MaterialId = l.MaterialId AND ph.TenantId = @tenantId AND ph.UomId = l.UomId
                    ORDER BY ph.PriceDate DESC, ph.Id DESC) AS ReferencePrice
            FROM pur.RfqLine l JOIN mat.Uom u ON u.Id = l.UomId WHERE l.RfqId = @rfqId ORDER BY l.[LineNo];

            SELECT ql.RfqLineId, ql.QuotationId, ql.UnitPrice, ql.VatRate, ql.Amount, ql.BrandOffered, ql.Origin
            FROM pur.QuotationLine ql JOIN pur.Quotation q ON q.Id = ql.QuotationId
            WHERE q.RfqId = @rfqId AND q.IsLatest = 1 AND q.Status = N'SUBMITTED';
            """, new { tenantId, rfqId });
        var currency = await g.ReadFirstAsync<string>();
        var suppliers = (await g.ReadAsync<SupplierRow>()).ToList();
        var lines = (await g.ReadAsync<LineRow>()).ToList();
        var cells = (await g.ReadAsync<CellRow>()).ToList();

        var minTotal = suppliers.Count == 0 ? 0 : suppliers.Min(s => s.TotalAmount);
        var ranked = suppliers.Where(s => s.AverageScore is not null).OrderByDescending(s => s.AverageScore).ThenBy(s => s.TotalAmount)
            .Select((s, i) => (s.QuotationId, Rank: i + 1)).ToDictionary(x => x.QuotationId, x => x.Rank);
        var supplierDtos = suppliers.Select(s => new ComparisonSupplier(s.QuotationId, s.PartnerId, s.PartnerName, s.RevisionNo, s.SubtotalAmount, s.VatAmount,
            s.ShippingCost, s.OtherCost, s.DiscountAmount, s.TotalAmount, s.DeliveryDays, s.PaymentTerms, s.WarrantyMonths, s.ValidUntil, s.QuotedLines,
            s.TotalAmount == minTotal, s.TotalAmount <= 0 ? 100m : Math.Round(minTotal / s.TotalAmount * 100m, 2), s.AverageScore, s.Evaluations,
            ranked.TryGetValue(s.QuotationId, out var rank) ? rank : null)).ToList();
        var lineDtos = lines.Select(l =>
        {
            var lineCells = cells.Where(c => c.RfqLineId == l.RfqLineId).ToList();
            var min = lineCells.Count == 0 ? (decimal?)null : lineCells.Min(c => c.UnitPrice);
            var row = suppliers.Select(s => lineCells.FirstOrDefault(c => c.QuotationId == s.QuotationId) is { } c
                ? new ComparisonCell(s.QuotationId, c.UnitPrice, c.VatRate, c.Amount, c.BrandOffered, c.Origin, c.UnitPrice == min)
                : new ComparisonCell(s.QuotationId, null, null, null, null, null, false)).ToList();
            return new ComparisonLine(l.RfqLineId, l.LineNo, l.Description, l.UomCode, l.Quantity, l.ReferencePrice, row);
        }).ToList();
        return new ComparisonDto(rfqId, currency, supplierDtos, lineDtos);
    }

    public Task UpsertEvaluationAsync(long tenantId, long rfqId, QuotationRow q, decimal priceScore, EvaluationInput i, decimal total, long userId) =>
        ExecAsync("""
            MERGE pur.BidEvaluation WITH (HOLDLOCK, INDEX(UX_pur_BidEvaluation_1)) AS t -- V100: khóa dải theo (báo giá, người chấm), không quét khóa chính
            USING (SELECT @quotationId AS QuotationId, @userId AS EvaluatorUserId) AS s ON t.QuotationId = s.QuotationId AND t.EvaluatorUserId = s.EvaluatorUserId
            WHEN MATCHED THEN UPDATE SET PriceScore = @priceScore, CapabilityScore = @CapabilityScore, ExperienceScore = @ExperienceScore, ScheduleScore = @ScheduleScore,
                QualityScore = @QualityScore, HistoryScore = @HistoryScore, TotalScore = @total, Note = @Note, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHEN NOT MATCHED THEN INSERT (TenantId, RfqId, QuotationId, PartnerId, PriceScore, CapabilityScore, ExperienceScore, ScheduleScore, QualityScore,
                HistoryScore, TotalScore, EvaluatorUserId, Note, CreatedBy)
                VALUES (@tenantId, @rfqId, @quotationId, @partnerId, @priceScore, @CapabilityScore, @ExperienceScore, @ScheduleScore, @QualityScore,
                @HistoryScore, @total, @userId, @Note, @userId);
            """, new { tenantId, rfqId, quotationId = q.Id, partnerId = q.PartnerId, priceScore, i.CapabilityScore, i.ExperienceScore, i.ScheduleScore, i.QualityScore,
                i.HistoryScore, total, i.Note, userId });

    public async Task<bool> HasActiveAwardAsync(long rfqId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM pur.RfqAward WHERE RfqId = @rfqId AND IsDeleted = 0 AND Status IN (N'PROPOSED', N'PENDING_APPROVAL', N'APPROVED')",
            new { rfqId }) > 0;

    public async Task<long> InsertAwardAsync(long tenantId, long companyId, QuotationRow q, string? reason, long userId)
    {
        var id = await ScalarAsync<long>("""
            INSERT pur.RfqAward(TenantId, CompanyId, RfqId, QuotationId, PartnerId, AwardedAmount, Reason, IsAiSuggested, Status, CreatedBy)
            OUTPUT inserted.Id VALUES (@tenantId, @companyId, @RfqId, @Id, @PartnerId, @TotalAmount, @reason, 0, N'PROPOSED', @userId)
            """, new { tenantId, companyId, q.RfqId, q.Id, q.PartnerId, q.TotalAmount, reason, userId });
        await ExecAsync("""
            INSERT pur.RfqAwardLine(TenantId, AwardId, RfqLineId, QuotationLineId, Quantity, UnitPrice, CreatedBy)
            SELECT @tenantId, @id, ql.RfqLineId, ql.Id, ql.Quantity, ql.UnitPrice, @userId FROM pur.QuotationLine ql WHERE ql.QuotationId = @quotationId AND ql.Quantity > 0
            OPTION (LOOP JOIN) -- V100: kiểm tra khóa ngoại tới pur.RfqAward bằng seek, không quét đề xuất của RFQ khác
            """, new { tenantId, id, quotationId = q.Id, userId });
        return id;
    }

    public Task SetAwardWorkflowAsync(long awardId, long instanceId, string status) =>
        ExecAsync("UPDATE pur.RfqAward SET WorkflowInstanceId = @instanceId, Status = @status, UpdatedAt = sysutcdatetime() WHERE Id = @awardId",
            new { awardId, instanceId, status });

    public Task<AwardRow?> GetAwardAsync(long tenantId, long awardId) =>
        FirstAsync<AwardRow?>("""
            SELECT a.Id, a.TenantId, a.RfqId, r.ProjectId, a.QuotationId, a.PartnerId, a.AwardedAmount, a.Status
            FROM pur.RfqAward a JOIN pur.Rfq r ON r.Id = a.RfqId WHERE a.TenantId = @tenantId AND a.Id = @awardId AND a.IsDeleted = 0
            """, new { tenantId, awardId });

    public Task SetAwardStatusAsync(long awardId, string status, DateTime? approvedAt, long userId) =>
        ExecAsync("UPDATE pur.RfqAward SET Status = @status, ApprovedAt = COALESCE(@approvedAt, ApprovedAt), UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @awardId",
            new { awardId, status, approvedAt, userId });

    public Task<int> RecordAwardPricesAsync(long tenantId, long awardId, DateOnly priceDate) =>
        ExecAsync("""
            INSERT mat.PriceHistory(TenantId, MaterialId, PartnerId, UomId, UnitPrice, CurrencyId, PriceDate, SourceType, QuotationLineId, ProjectId)
            SELECT @tenantId, rl.MaterialId, a.PartnerId, rl.UomId, al.UnitPrice, r.CurrencyId, @priceDate, N'QUOTATION', al.QuotationLineId, r.ProjectId
            FROM pur.RfqAwardLine al
            JOIN pur.RfqAward a ON a.Id = al.AwardId
            JOIN pur.RfqLine rl ON rl.Id = al.RfqLineId
            JOIN pur.Rfq r ON r.Id = a.RfqId
            WHERE al.AwardId = @awardId AND rl.MaterialId IS NOT NULL
            """, new { tenantId, awardId, priceDate });

    public Task SetWorkPackageStatusAsync(long workPackageId, string fromStatus, string toStatus, long userId) =>
        ExecAsync("UPDATE sub.WorkPackage SET Status = @toStatus, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @workPackageId AND Status = @fromStatus",
            new { workPackageId, fromStatus, toStatus, userId });

    // ------------------------------------------------------------ portal (always filtered by PartnerId)
    public async Task<PagedResult<PortalRfqListItem>> PortalListAsync(long tenantId, long partnerId, ListQuery q, DateTime now)
    {
        const string where = """
            i.PartnerId = @partnerId AND r.TenantId = @tenantId AND r.IsDeleted = 0 AND r.Status <> N'DRAFT'
            AND (@search IS NULL OR r.RfqNo LIKE @search OR r.Title LIKE @search)
            AND (@status IS NULL OR (@status = N'ACTIVE' AND r.Status = N'OPEN' AND r.DeadlineAt > @now) OR (@status = N'CLOSED' AND NOT (r.Status = N'OPEN' AND r.DeadlineAt > @now)))
            """;
        const string from = """
            FROM pur.RfqInvitation i
            JOIN pur.Rfq r ON r.Id = i.RfqId
            JOIN core.Company co ON co.Id = r.CompanyId
            JOIN prj.Project p ON p.Id = r.ProjectId
            LEFT JOIN pur.Quotation q ON q.InvitationId = i.Id AND q.IsLatest = 1
            """;
        var p = new { tenantId, partnerId, now, search = Like(q.Search), status = q.Status, q.Offset, q.PageSize };
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) {from} WHERE {where}", p);
        var items = await QueryAsync<PortalRfqListItem>($"""
            SELECT r.Id, r.RfqNo, r.Title, co.CompanyName, p.ProjectName, r.DeadlineAt, r.Status AS RfqStatus, i.Status AS InvitationStatus,
                   q.SubmittedAt AS LastSubmittedAt, q.TotalAmount AS MyTotal,
                   CAST(CASE WHEN r.Status = N'OPEN' AND r.DeadlineAt > @now THEN 1 ELSE 0 END AS bit) AS CanSubmit
            {from} WHERE {where}
            ORDER BY CASE WHEN r.Status = N'OPEN' AND r.DeadlineAt > @now THEN 0 ELSE 1 END, r.DeadlineAt DESC, r.Id DESC
            OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<PortalRfqListItem>(items.ToList(), q.Page, q.PageSize, total);
    }

    private sealed record PortalHead(long Id, string RfqNo, string Title, string RfqType, string CompanyName, string ProjectName, string? DeliveryLocation,
        string? Terms, DateTime DeadlineAt, string CurrencyCode, string RfqStatus, string InvitationStatus, bool CanSubmit, string? Result);
    private sealed record PortalQuoteRow(long Id, int RevisionNo, DateTime SubmittedAt, string SubmittedByName, DateOnly? ValidUntil, int? DeliveryDays,
        string? PaymentTerms, int? WarrantyMonths, decimal ShippingCost, decimal OtherCost, decimal DiscountAmount, decimal SubtotalAmount, decimal VatAmount,
        decimal TotalAmount, string? Note, string Status);
    private sealed record PortalQuoteLineRow(long QuotationId, long RfqLineId, decimal Quantity, decimal UnitPrice, decimal VatRate, decimal Amount,
        string? BrandOffered, string? Origin, int? DeliveryDays, string? Note);

    public async Task<PortalRfqDetail?> PortalGetAsync(long tenantId, long partnerId, long rfqId, DateTime now)
    {
        using var g = await MultiAsync($"""
            SELECT r.Id, r.RfqNo, r.Title, r.RfqType, co.CompanyName, p.ProjectName, r.DeliveryLocation, r.Terms, r.DeadlineAt, cu.CurrencyCode,
                   r.Status AS RfqStatus, i.Status AS InvitationStatus,
                   CAST(CASE WHEN r.Status = N'OPEN' AND r.DeadlineAt > @now THEN 1 ELSE 0 END AS bit) AS CanSubmit,
                   CASE WHEN r.Status = N'AWARDED' THEN
                            CASE WHEN EXISTS (SELECT 1 FROM pur.RfqAward a WHERE a.RfqId = r.Id AND a.PartnerId = @partnerId AND a.Status = N'APPROVED')
                                 THEN N'SELECTED' ELSE N'NOT_SELECTED' END
                        WHEN r.Status = N'CANCELLED' THEN N'CANCELLED' END AS Result
            FROM pur.RfqInvitation i
            JOIN pur.Rfq r ON r.Id = i.RfqId
            JOIN core.Company co ON co.Id = r.CompanyId
            JOIN prj.Project p ON p.Id = r.ProjectId
            JOIN core.Currency cu ON cu.Id = r.CurrencyId
            WHERE i.RfqId = @rfqId AND i.PartnerId = @partnerId AND r.TenantId = @tenantId AND r.IsDeleted = 0 AND r.Status <> N'DRAFT';

            {LineSelect} WHERE l.RfqId = @rfqId ORDER BY l.[LineNo];

            SELECT q.Id, q.RevisionNo, q.SubmittedAt, q.SubmittedByName, q.ValidUntil, q.DeliveryDays, q.PaymentTerms, q.WarrantyMonths, q.ShippingCost, q.OtherCost,
                   q.DiscountAmount, q.SubtotalAmount, q.VatAmount, q.TotalAmount, q.Note, q.Status
            FROM pur.Quotation q WHERE q.RfqId = @rfqId AND q.PartnerId = @partnerId ORDER BY q.RevisionNo DESC;

            SELECT ql.QuotationId, ql.RfqLineId, ql.Quantity, ql.UnitPrice, ql.VatRate, ql.Amount, ql.BrandOffered, ql.Origin, ql.DeliveryDays, ql.Note
            FROM pur.QuotationLine ql JOIN pur.Quotation q ON q.Id = ql.QuotationId WHERE q.RfqId = @rfqId AND q.PartnerId = @partnerId;
            """, new { tenantId, partnerId, rfqId, now });
        var h = await g.ReadFirstOrDefaultAsync<PortalHead>();
        if (h is null) return null;
        var lines = (await g.ReadAsync<RfqLineDto>()).ToList();
        var quotes = (await g.ReadAsync<PortalQuoteRow>()).ToList();
        var qlines = (await g.ReadAsync<PortalQuoteLineRow>()).ToList();
        var mine = quotes.Select(q => new PortalQuotationDto(q.Id, q.RevisionNo, q.SubmittedAt, q.SubmittedByName, q.ValidUntil, q.DeliveryDays, q.PaymentTerms,
            q.WarrantyMonths, q.ShippingCost, q.OtherCost, q.DiscountAmount, q.SubtotalAmount, q.VatAmount, q.TotalAmount, q.Note, q.Status,
            qlines.Where(l => l.QuotationId == q.Id).Select(l => new QuotationLineDto(l.RfqLineId, l.Quantity, l.UnitPrice, l.VatRate, l.Amount, l.BrandOffered,
                l.Origin, l.DeliveryDays, l.Note)).ToList())).ToList();
        return new PortalRfqDetail(h.Id, h.RfqNo, h.Title, h.RfqType, h.CompanyName, h.ProjectName, h.DeliveryLocation, h.Terms, h.DeadlineAt, h.CurrencyCode,
            h.RfqStatus, h.InvitationStatus, h.CanSubmit, h.Result, lines, mine);
    }

    public Task<InvitationRow?> GetInvitationForUpdateAsync(long tenantId, long rfqId, long partnerId) =>
        FirstAsync<InvitationRow?>("""
            SELECT i.Id, i.RfqId, i.PartnerId, i.ContactEmail, i.Status
            FROM pur.RfqInvitation i WITH (UPDLOCK, ROWLOCK) JOIN pur.Rfq r ON r.Id = i.RfqId
            WHERE i.RfqId = @rfqId AND i.PartnerId = @partnerId AND r.TenantId = @tenantId AND r.IsDeleted = 0 AND r.Status <> N'DRAFT'
            """, new { tenantId, rfqId, partnerId });

    public Task MarkViewedAsync(long invitationId, DateTime now) =>
        ExecAsync("""
            UPDATE pur.RfqInvitation SET FirstViewedAt = COALESCE(FirstViewedAt, @now), Status = CASE WHEN Status = N'INVITED' THEN N'VIEWED' ELSE Status END,
                UpdatedAt = sysutcdatetime()
            WHERE Id = @invitationId
            """, new { invitationId, now });

    public Task SetInvitationStatusAsync(long invitationId, string status) =>
        ExecAsync("UPDATE pur.RfqInvitation SET Status = @status, FirstViewedAt = COALESCE(FirstViewedAt, sysutcdatetime()), UpdatedAt = sysutcdatetime() WHERE Id = @invitationId",
            new { invitationId, status });

    public async Task<IReadOnlyList<(long Id, decimal Quantity)>> LineQuantitiesAsync(long rfqId) =>
        (await QueryAsync<(long Id, decimal Quantity)>("SELECT Id, Quantity FROM pur.RfqLine WHERE RfqId = @rfqId", new { rfqId })).ToList();

    public Task<int> LatestRevisionAsync(long rfqId, long partnerId) =>
        ScalarAsync<int>("SELECT ISNULL(MAX(RevisionNo), 0) FROM pur.Quotation WITH (UPDLOCK, HOLDLOCK) WHERE RfqId = @rfqId AND PartnerId = @partnerId", new { rfqId, partnerId });

    public Task SupersedeLatestAsync(long rfqId, long partnerId) =>
        ExecAsync("""
            UPDATE pur.Quotation SET IsLatest = 0, Status = CASE WHEN Status = N'SUBMITTED' THEN N'SUPERSEDED' ELSE Status END, UpdatedAt = sysutcdatetime()
            WHERE RfqId = @rfqId AND PartnerId = @partnerId AND IsLatest = 1
            """, new { rfqId, partnerId });

    public async Task<long> InsertQuotationAsync(long tenantId, NewQuotation n, IReadOnlyDictionary<long, decimal> quantities)
    {
        var i = n.Input;
        var id = await ScalarAsync<long>("""
            INSERT pur.Quotation(TenantId, RfqId, InvitationId, PartnerId, RevisionNo, IsLatest, SubmittedAt, SubmittedByUserId, SubmittedByName, SubmittedIp,
                ValidUntil, DeliveryDays, PaymentTerms, WarrantyMonths, ShippingCost, OtherCost, DiscountAmount, SubtotalAmount, VatAmount, TotalAmount, Note,
                Status, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @RfqId, @InvitationId, @PartnerId, @RevisionNo, 1, sysutcdatetime(), @UserId, @SubmittedByName, @Ip,
                @ValidUntil, @DeliveryDays, @PaymentTerms, @WarrantyMonths, @ShippingCost, @OtherCost, @DiscountAmount, @Subtotal, @Vat, @Total, @Note,
                N'SUBMITTED', @UserId)
            """, new { tenantId, n.RfqId, n.InvitationId, n.PartnerId, n.RevisionNo, n.UserId, n.SubmittedByName, n.Ip, i.ValidUntil, i.DeliveryDays,
                i.PaymentTerms, i.WarrantyMonths, i.ShippingCost, i.OtherCost, i.DiscountAmount, n.Subtotal, n.Vat, n.Total, i.Note });
        foreach (var l in i.Lines)
            await ExecAsync("""
                INSERT pur.QuotationLine(TenantId, QuotationId, RfqLineId, Quantity, UnitPrice, VatRate, BrandOffered, Origin, DeliveryDays, Note, CreatedBy)
                VALUES (@tenantId, @id, @RfqLineId, @quantity, @UnitPrice, @VatRate, @BrandOffered, @Origin, @DeliveryDays, @Note, @UserId)
                """, new { tenantId, id, l.RfqLineId, quantity = quantities[l.RfqLineId], l.UnitPrice, l.VatRate, l.BrandOffered, l.Origin, l.DeliveryDays, l.Note, n.UserId });
        return id;
    }
}
