using Conbase.Application.Abstractions;
using Conbase.Application.Finance;
using Conbase.Infrastructure.Data;
using Conbase.Infrastructure.Services;
using Conbase.Shared;

namespace Conbase.Infrastructure.Repositories;

public sealed class AcceptanceRepository(IDbSession db) : RepositoryBase(db), IAcceptanceRepository
{
    public Task<ContractRef?> ContractAsync(long tenantId, long id, bool forUpdate = false) =>
        FirstAsync<ContractRef?>($"""
            SELECT c.Id, c.TenantId, c.CompanyId, c.ContractNo, c.ContractType, c.Direction, c.ProjectId, c.PartnerId, pt.PartnerName, c.Status,
                   c.OriginalValue, c.ApprovedVariationValue, c.AdvancePercent, c.RetentionPercent, c.VatRate, c.WarrantyMonths, c.IsFramework
            FROM ctr.Contract c {(forUpdate ? "WITH (UPDLOCK, ROWLOCK)" : "")} JOIN core.Partner pt ON pt.Id = c.PartnerId
            WHERE c.TenantId = @tenantId AND c.Id = @id AND c.IsDeleted = 0
            """, new { tenantId, id });

    public async Task<IReadOnlyList<ContractLineRef>> ContractLinesAsync(long contractId, bool forUpdate = false) =>
        (await QueryAsync<ContractLineRef>($"""
            SELECT l.Id, l.BoqItemId, l.ContractQuantity, l.VariationQuantity, l.AcceptedQuantity, l.UnitPrice
            FROM ctr.ContractLine l {(forUpdate ? "WITH (UPDLOCK, ROWLOCK)" : "")} WHERE l.ContractId = @contractId
            """, new { contractId })).ToList();

    public Task<string?> ProjectStatusAsync(long tenantId, long companyId, long projectId) =>
        FirstAsync<string?>("SELECT Status FROM prj.Project WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id = @projectId AND IsDeleted = 0",
            new { tenantId, companyId, projectId });

    public async Task<bool> WbsItemExistsAsync(long projectId, long wbsItemId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM prj.WbsItem WHERE Id = @wbsItemId AND ProjectId = @projectId AND Status = N'ACTIVE'", new { projectId, wbsItemId }) > 0;

    public Task<BoqItemQty?> ApprovedBoqItemAsync(long tenantId, long projectId, long boqItemId) =>
        FirstAsync<BoqItemQty?>("""
            SELECT bi.Id, bi.ItemNo, bi.Quantity FROM est.BoqItem bi JOIN est.Boq b ON b.Id = bi.BoqId
            WHERE bi.TenantId = @tenantId AND bi.Id = @boqItemId AND b.ProjectId = @projectId AND b.IsDeleted = 0
              AND b.Status IN (N'APPROVED', N'LOCKED') AND bi.ItemType <> N'SECTION'
            """, new { tenantId, projectId, boqItemId });

    public Task<decimal> InternalAcceptedAsync(long projectId, long boqItemId, long? excludeAcceptanceId) =>
        ScalarAsync<decimal>("""
            SELECT ISNULL(SUM(l.CurrentQuantity), 0) FROM acp.AcceptanceLine l JOIN acp.Acceptance a ON a.Id = l.AcceptanceId
            WHERE a.ProjectId = @projectId AND a.IsInternal = 1 AND a.IsDeleted = 0 AND a.Status = N'APPROVED' AND l.BoqItemId = @boqItemId
              AND (@excludeAcceptanceId IS NULL OR a.Id <> @excludeAcceptanceId)
            """, new { projectId, boqItemId, excludeAcceptanceId });

    public async Task<IReadOnlyDictionary<long, decimal>> PendingByContractLineAsync(long contractId, long? excludeAcceptanceId) =>
        (await QueryAsync<(long ContractLineId, decimal Qty)>("""
            SELECT l.ContractLineId, SUM(l.CurrentQuantity) FROM acp.AcceptanceLine l JOIN acp.Acceptance a ON a.Id = l.AcceptanceId
            WHERE a.ContractId = @contractId AND a.IsDeleted = 0 AND a.Status = N'PENDING_APPROVAL' AND l.ContractLineId IS NOT NULL
              AND (@excludeAcceptanceId IS NULL OR a.Id <> @excludeAcceptanceId)
            GROUP BY l.ContractLineId
            """, new { contractId, excludeAcceptanceId })).ToDictionary(x => x.ContractLineId, x => x.Qty);

    public async Task<(decimal Approved, decimal Pending)> LumpSumAcceptedAsync(long contractId, long? excludeAcceptanceId) =>
        await FirstAsync<(decimal Approved, decimal Pending)>("""
            SELECT ISNULL(SUM(CASE WHEN a.Status = N'APPROVED' THEN l.CurrentQuantity END), 0) AS Approved,
                   ISNULL(SUM(CASE WHEN a.Status = N'PENDING_APPROVAL' THEN l.CurrentQuantity END), 0) AS Pending
            FROM acp.AcceptanceLine l JOIN acp.Acceptance a ON a.Id = l.AcceptanceId
            WHERE a.ContractId = @contractId AND a.IsDeleted = 0 AND l.BoqItemId IS NULL AND a.Status IN (N'APPROVED', N'PENDING_APPROVAL')
              AND (@excludeAcceptanceId IS NULL OR a.Id <> @excludeAcceptanceId)
            """, new { contractId, excludeAcceptanceId });

    public Task SetPreviousQuantityAsync(long acceptanceLineId, decimal previousQuantity, long userId) =>
        ExecAsync("UPDATE acp.AcceptanceLine SET PreviousQuantity = @previousQuantity, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @acceptanceLineId",
            new { acceptanceLineId, previousQuantity, userId });

    private static readonly Dictionary<string, string> Sorts = new()
    {
        ["acceptanceNo"] = "a.AcceptanceNo", ["acceptanceDate"] = "a.AcceptanceDate", ["totalAmount"] = "a.TotalAmount", ["status"] = "a.Status",
    };

    private const string ClaimLink = """
        OUTER APPLY (SELECT TOP 1 pc.Id AS ClaimId, pc.ClaimNo FROM acp.PaymentClaimAcceptance x JOIN acp.PaymentClaim pc ON pc.Id = x.ClaimId
                     WHERE x.AcceptanceId = a.Id) cl
        """;

    public async Task<PagedResult<AcceptanceListItem>> ListAsync(long tenantId, long companyId, AcceptanceQuery q, ProjectScope scope, long userId)
    {
        var where = $"""
            a.TenantId = @tenantId AND a.CompanyId = @companyId AND a.IsDeleted = 0 AND p.IsDeleted = 0
            AND (@projectId IS NULL OR a.ProjectId = @projectId) AND (@contractId IS NULL OR a.ContractId = @contractId)
            AND (@status IS NULL OR a.Status = @status) AND (@type IS NULL OR a.AcceptanceType = @type)
            AND (@unclaimed = 0 OR (a.Status = N'APPROVED' AND a.ContractId IS NOT NULL AND cl.ClaimId IS NULL))
            AND (@search IS NULL OR a.AcceptanceNo LIKE @search OR c.ContractNo LIKE @search OR pt.PartnerName LIKE @search OR p.ProjectCode LIKE @search)
            AND {ScopeSql.ProjectPredicate}
            """;
        var from = $"""
            FROM acp.Acceptance a JOIN prj.Project p ON p.Id = a.ProjectId LEFT JOIN ctr.Contract c ON c.Id = a.ContractId
            LEFT JOIN core.Partner pt ON pt.Id = a.PartnerId {ClaimLink}
            """;
        var p = ScopeSql.Params(scope, userId, new
        {
            tenantId, companyId, projectId = q.ProjectId, contractId = q.ContractId, status = q.Status, type = q.AcceptanceType, unclaimed = q.Unclaimed,
            search = Like(q.Search), q.Offset, q.PageSize,
        });
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) {from} WHERE {where}", p);
        var order = q.Sort is null || !Sorts.ContainsKey(q.Sort) ? "a.AcceptanceDate DESC" : q.ResolveSort(Sorts, "a.Id");
        var items = await QueryAsync<AcceptanceListItem>($"""
            SELECT a.Id, a.AcceptanceNo, a.AcceptanceType, a.ProjectId, p.ProjectCode, p.ProjectName, a.ContractId, c.ContractNo, c.Direction, pt.PartnerName,
                   a.AcceptanceDate, a.PeriodFrom, a.PeriodTo, a.IsInternal, a.TotalAmount, a.Status, cl.ClaimId, cl.ClaimNo
            {from} WHERE {where} ORDER BY {order}, a.Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<AcceptanceListItem>(items.ToList(), q.Page, q.PageSize, total);
    }

    public Task<AcceptanceRow?> RowAsync(long tenantId, long id, bool forUpdate = false) =>
        FirstAsync<AcceptanceRow?>($"""
            SELECT a.Id, a.TenantId, a.CompanyId, a.AcceptanceNo, a.AcceptanceType, a.ProjectId, a.ContractId, a.PartnerId, a.AcceptanceDate, a.IsInternal,
                   a.TotalAmount, a.Status, a.CreatedBy, a.WbsItemId, a.OverSiteReason, a.OverSiteQuantity
            FROM acp.Acceptance a {(forUpdate ? "WITH (UPDLOCK, ROWLOCK)" : "")} WHERE a.TenantId = @tenantId AND a.Id = @id AND a.IsDeleted = 0
            """, new { tenantId, id });

    private sealed record DetailRow(long Id, string AcceptanceNo, string AcceptanceType, long ProjectId, string ProjectCode, string ProjectName,
        long? ContractId, string? ContractNo, string? ContractName, string? Direction, long? PartnerId, string? PartnerName, long? WbsItemId, string? WbsName,
        DateOnly? PeriodFrom, DateOnly? PeriodTo, DateOnly AcceptanceDate, bool IsInternal, decimal TotalAmount, long? WorkflowInstanceId, DateTime? ApprovedAt,
        string Status, string RowVersion, DateTime CreatedAt, long? CreatedBy, string? CreatedByName, long? ClaimId, string? ClaimNo, decimal LedgerIncurred,
        decimal AdjustmentAmount, string? OverSiteReason, bool OverSiteQuantity);

    public async Task<AcceptanceDetail?> GetAsync(long tenantId, long id)
    {
        using var g = await MultiAsync($"""
            SELECT a.Id, a.AcceptanceNo, a.AcceptanceType, a.ProjectId, p.ProjectCode, p.ProjectName, a.ContractId, c.ContractNo, c.ContractName, c.Direction,
                   a.PartnerId, pt.PartnerName, a.WbsItemId, w.WbsName, a.PeriodFrom, a.PeriodTo, a.AcceptanceDate, a.IsInternal, a.TotalAmount,
                   a.WorkflowInstanceId, a.ApprovedAt, a.Status, {RowVersionB64("a.RowVersion")} AS RowVersion, a.CreatedAt, a.CreatedBy, u.FullName AS CreatedByName,
                   cl.ClaimId, cl.ClaimNo,
                   ISNULL((SELECT SUM(ISNULL(e.FxAmount, e.Amount)) FROM fin.ProjectLedger e WHERE e.TenantId = a.TenantId AND e.SourceType = N'ACCEPTANCE' AND e.SourceId = a.Id), 0) AS LedgerIncurred,
                   a.AdjustmentAmount, a.OverSiteReason, a.OverSiteQuantity
            FROM acp.Acceptance a JOIN prj.Project p ON p.Id = a.ProjectId LEFT JOIN ctr.Contract c ON c.Id = a.ContractId
            LEFT JOIN core.Partner pt ON pt.Id = a.PartnerId LEFT JOIN prj.WbsItem w ON w.Id = a.WbsItemId LEFT JOIN core.AppUser u ON u.Id = a.CreatedBy
            {ClaimLink}
            WHERE a.TenantId = @tenantId AND a.Id = @id AND a.IsDeleted = 0;

            SELECT l.Id, l.BoqItemId, bi.ItemNo, ISNULL(bi.Description, l.Description) AS Description, u.UomCode, l.ContractLineId, l.ContractQuantity, l.PreviousQuantity, l.CurrentQuantity,
                   l.CumulativeQuantity, l.UnitPrice, l.Amount, l.Note
            FROM acp.AcceptanceLine l LEFT JOIN est.BoqItem bi ON bi.Id = l.BoqItemId LEFT JOIN mat.Uom u ON u.Id = bi.UomId
            WHERE l.AcceptanceId = @id ORDER BY bi.SortOrder, bi.ItemNo, l.Id;
            """, new { tenantId, id });
        var r = await g.ReadFirstOrDefaultAsync<DetailRow>();
        if (r is null) return null;
        var lines = (await g.ReadAsync<AcceptanceLineDto>()).ToList();
        return new AcceptanceDetail(r.Id, r.AcceptanceNo, r.AcceptanceType, r.ProjectId, r.ProjectCode, r.ProjectName, r.ContractId, r.ContractNo, r.ContractName,
            r.Direction, r.PartnerId, r.PartnerName, r.WbsItemId, r.WbsName, r.PeriodFrom, r.PeriodTo, r.AcceptanceDate, r.IsInternal, r.TotalAmount,
            r.WorkflowInstanceId, r.ApprovedAt, r.Status, r.RowVersion, r.CreatedAt, r.CreatedBy, r.CreatedByName, r.ClaimId, r.ClaimNo, r.LedgerIncurred, lines)
            { AdjustmentAmount = r.AdjustmentAmount, OverSiteReason = r.OverSiteReason, OverSiteQuantity = r.OverSiteQuantity };
    }

    public async Task<ContractAdjustmentBasis> ContractAdjustmentBasisAsync(long contractId, long acceptanceId) =>
        (await FirstAsync<ContractAdjustmentBasis>("""
            SELECT ISNULL((SELECT SUM(ad.Amount) FROM ctr.ContractAdjustment ad WHERE ad.ContractId = c.Id), 0) AS Adjustments,
                   ISNULL((SELECT SUM(CAST(cl.ContractQuantity * cl.UnitPrice AS decimal(19,4))) FROM ctr.ContractLine cl WHERE cl.ContractId = c.Id), 0) AS LinesBase,
                   ISNULL((SELECT SUM(al.Amount) FROM acp.AcceptanceLine al JOIN acp.Acceptance a ON a.Id = al.AcceptanceId
                           WHERE a.ContractId = c.Id AND a.Id <> @acceptanceId AND a.IsDeleted = 0 AND a.Status = N'APPROVED' AND al.ContractLineId IS NOT NULL), 0) AS AcceptedBefore,
                   ISNULL((SELECT SUM(a.AdjustmentAmount) FROM acp.Acceptance a
                           WHERE a.ContractId = c.Id AND a.Id <> @acceptanceId AND a.IsDeleted = 0 AND a.Status = N'APPROVED'), 0) AS AdjustedBefore,
                   ISNULL((SELECT SUM(al.Amount) FROM acp.AcceptanceLine al WHERE al.AcceptanceId = @acceptanceId AND al.ContractLineId IS NOT NULL), 0) AS LinesNow,
                   cu.CurrencyCode
            FROM ctr.Contract c JOIN core.Currency cu ON cu.Id = c.CurrencyId WHERE c.Id = @contractId
            """, new { contractId, acceptanceId }))!;

    /// <summary>Sets the acceptance's share of the contract adjustments; TotalAmount moves by the difference (so it stays lines + share).</summary>
    public Task SetAdjustmentAsync(long acceptanceId, decimal amount, long userId) =>
        ExecAsync("""
            UPDATE acp.Acceptance SET TotalAmount = TotalAmount - AdjustmentAmount + @amount, AdjustmentAmount = @amount, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @acceptanceId
            """, new { acceptanceId, amount, userId });

    public Task<long> InsertAsync(long tenantId, long companyId, string no, AcceptanceInput i, DateOnly date, bool isInternal, long? partnerId, long userId) =>
        ScalarAsync<long>("""
            INSERT acp.Acceptance(TenantId, CompanyId, AcceptanceNo, AcceptanceType, ProjectId, ContractId, PartnerId, WbsItemId, PeriodFrom, PeriodTo,
                                  AcceptanceDate, IsInternal, Status, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @companyId, @no, @AcceptanceType, @ProjectId, @ContractId, @partnerId, @WbsItemId, @PeriodFrom, @PeriodTo, @date, @isInternal,
                    N'DRAFT', @userId)
            """, new { tenantId, companyId, no, i.AcceptanceType, i.ProjectId, i.ContractId, partnerId, i.WbsItemId, i.PeriodFrom, i.PeriodTo, date, isInternal, userId });

    public async Task<bool> UpdateAsync(long id, AcceptanceInput i, DateOnly date, byte[] rowVersion, long userId) =>
        await ExecAsync("""
            UPDATE acp.Acceptance SET AcceptanceType = @AcceptanceType, WbsItemId = @WbsItemId, PeriodFrom = @PeriodFrom, PeriodTo = @PeriodTo,
                   AcceptanceDate = @date, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id AND RowVersion = @rowVersion AND Status = N'DRAFT'
            """, new { id, i.AcceptanceType, i.WbsItemId, i.PeriodFrom, i.PeriodTo, date, rowVersion, userId }) == 1;

    public async Task ReplaceLinesAsync(long tenantId, long acceptanceId, IReadOnlyList<CleanAcceptanceLine> lines, long userId)
    {
        await ExecAsync("DELETE acp.AcceptanceLine WHERE AcceptanceId = @acceptanceId", new { acceptanceId });
        // V097: the line amount is rounded to the decimals of the contract currency (project currency without contract) – VND: whole đồng
        var decimals = await ScalarAsync<byte>("""
            SELECT CAST(ISNULL(COALESCE(cc.DecimalPlaces, pc.DecimalPlaces), 0) AS tinyint)
            FROM acp.Acceptance a JOIN prj.Project p ON p.Id = a.ProjectId LEFT JOIN core.Currency pc ON pc.Id = p.CurrencyId
            LEFT JOIN ctr.Contract c ON c.Id = a.ContractId LEFT JOIN core.Currency cc ON cc.Id = c.CurrencyId
            WHERE a.Id = @acceptanceId
            """, new { acceptanceId });
        foreach (var l in lines)
            await ExecAsync("""
                INSERT acp.AcceptanceLine(TenantId, AcceptanceId, BoqItemId, ContractLineId, ContractQuantity, PreviousQuantity, CurrentQuantity, UnitPrice, Note, Description,
                    AmountDecimals, CreatedBy)
                VALUES (@tenantId, @acceptanceId, @BoqItemId, @ContractLineId, @ContractQuantity, @PreviousQuantity, @CurrentQuantity, @UnitPrice, @Note, @Description,
                    @decimals, @userId)
                """, new { tenantId, acceptanceId, l.BoqItemId, l.ContractLineId, l.ContractQuantity, l.PreviousQuantity, l.CurrentQuantity, l.UnitPrice, l.Note, l.Description,
                    decimals, userId });
        await ExecAsync("""
            UPDATE acp.Acceptance SET TotalAmount = ISNULL((SELECT SUM(Amount) FROM acp.AcceptanceLine WHERE AcceptanceId = @acceptanceId), 0)
            WHERE Id = @acceptanceId
            """, new { acceptanceId });
    }

    public async Task<IReadOnlyList<AcceptanceLineRow>> LinesAsync(long acceptanceId) =>
        (await QueryAsync<AcceptanceLineRow>("""
            SELECT Id, BoqItemId, ContractLineId, CurrentQuantity, UnitPrice, Amount, ContractQuantity FROM acp.AcceptanceLine WHERE AcceptanceId = @acceptanceId ORDER BY Id
            """, new { acceptanceId })).ToList();

    public Task SetStatusAsync(long id, string status, long userId) =>
        ExecAsync("""
            UPDATE acp.Acceptance SET Status = @status, ApprovedAt = CASE WHEN @status = N'APPROVED' THEN sysutcdatetime() ELSE ApprovedAt END,
                   UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @id
            """, new { id, status, userId });

    public Task SetWorkflowAsync(long id, long instanceId, long userId) =>
        ExecAsync("""
            UPDATE acp.Acceptance SET WorkflowInstanceId = @instanceId, Status = N'PENDING_APPROVAL', UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @id
            """, new { id, instanceId, userId });

    public async Task ApplyContractLineAsync(long contractLineId, long acceptanceLineId, decimal previousQuantity, decimal delta, long userId)
    {
        await ExecAsync("""
            UPDATE ctr.ContractLine SET AcceptedQuantity = AcceptedQuantity + @delta, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @contractLineId
            """, new { contractLineId, delta, userId });
        if (delta > 0)
            await ExecAsync("UPDATE acp.AcceptanceLine SET PreviousQuantity = @previousQuantity, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @acceptanceLineId",
                new { acceptanceLineId, previousQuantity, userId });
    }

    // ---- V102 (D1-02): BOQ / site-quantity guards
    public async Task LockBoqItemsAsync(IReadOnlyCollection<long> boqItemIds)
    {
        foreach (var id in boqItemIds.Distinct().OrderBy(x => x))
            await ScalarAsync<long?>("SELECT Id FROM est.BoqItem WITH (UPDLOCK, ROWLOCK) WHERE Id = @id", new { id });
    }

    public async Task<IReadOnlyDictionary<long, decimal>> AcceptedByStreamAsync(long projectId, IReadOnlyCollection<long> boqItemIds, string? direction,
        long? excludeAcceptanceId, bool includePending) =>
        boqItemIds.Count == 0 ? new Dictionary<long, decimal>() :
        (await QueryAsync<(long BoqItemId, decimal Qty)>("""
            SELECT l.BoqItemId, SUM(l.CurrentQuantity) FROM acp.AcceptanceLine l JOIN acp.Acceptance a ON a.Id = l.AcceptanceId
            LEFT JOIN ctr.Contract c ON c.Id = a.ContractId
            WHERE a.ProjectId = @projectId AND a.IsDeleted = 0 AND l.BoqItemId IN @boqItemIds
              AND (a.Status = N'APPROVED' OR (@includePending = 1 AND a.Status = N'PENDING_APPROVAL'))
              AND (@excludeAcceptanceId IS NULL OR a.Id <> @excludeAcceptanceId)
              AND ((@direction IS NULL AND a.ContractId IS NULL) OR (@direction IS NOT NULL AND c.Direction = @direction))
            GROUP BY l.BoqItemId
            """, new { projectId, boqItemIds, direction, excludeAcceptanceId, includePending })).ToDictionary(x => x.BoqItemId, x => x.Qty);

    public async Task<IReadOnlyDictionary<long, SiteQuantity>> SiteQuantitiesAsync(long projectId, IReadOnlyCollection<long> boqItemIds) =>
        boqItemIds.Count == 0 ? new Dictionary<long, SiteQuantity>() :
        (await QueryAsync<SiteQuantity>("""
            SELECT bi.Id AS BoqItemId, bi.ItemNo,
                   CAST(CASE WHEN EXISTS (SELECT 1 FROM ops.ProgressEntry e WHERE e.BoqItemId = bi.Id AND e.ProjectId = @projectId AND e.IsDeleted = 0
                                          AND e.Status <> N'REJECTED' AND e.Quantity > 0) THEN 1 ELSE 0 END AS bit) AS Tracked,
                   ISNULL((SELECT SUM(e.Quantity) FROM ops.ProgressEntry e WHERE e.BoqItemId = bi.Id AND e.ProjectId = @projectId AND e.IsDeleted = 0
                           AND e.Status = N'VERIFIED'), 0) AS Verified
            FROM est.BoqItem bi WHERE bi.Id IN @boqItemIds
            """, new { projectId, boqItemIds })).ToDictionary(x => x.BoqItemId);

    public async Task<string> OverSiteRuleAsync(long projectId) =>
        await ScalarAsync<string?>("SELECT AcceptanceOverSiteRule FROM fin.ProjectCostPolicy WHERE ProjectId = @projectId", new { projectId })
        ?? AcceptanceOverSiteRules.Block;

    public Task SaveOverSiteRuleAsync(long tenantId, long projectId, string rule, long userId) =>
        ExecAsync("""
            IF EXISTS (SELECT 1 FROM fin.ProjectCostPolicy WITH (UPDLOCK, HOLDLOCK) WHERE ProjectId = @projectId)
                UPDATE fin.ProjectCostPolicy SET AcceptanceOverSiteRule = @rule, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId WHERE ProjectId = @projectId;
            ELSE
                INSERT fin.ProjectCostPolicy(TenantId, ProjectId, AcceptanceOverSiteRule, UpdatedBy) VALUES (@tenantId, @projectId, @rule, @userId);
            """, new { tenantId, projectId, rule, userId });

    public Task SetOverSiteAsync(long acceptanceId, string? reason, bool overSite, long userId) =>
        ExecAsync("""
            UPDATE acp.Acceptance SET OverSiteReason = @reason, OverSiteQuantity = @overSite, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @acceptanceId
            """, new { acceptanceId, reason, overSite, userId });

    public Task<int> DistinctApproversAsync(long instanceId, long? excludeUserId) =>
        ScalarAsync<int>("""
            SELECT COUNT(DISTINCT h.ActorUserId) FROM wf.WorkflowHistory h
            WHERE h.InstanceId = @instanceId AND h.Action = N'APPROVE' AND h.ActorUserId IS NOT NULL AND (@excludeUserId IS NULL OR h.ActorUserId <> @excludeUserId)
            """, new { instanceId, excludeUserId });

    public Task<string?> ClaimNoOfAcceptanceAsync(long acceptanceId) =>
        FirstAsync<string?>("""
            SELECT TOP 1 pc.ClaimNo FROM acp.PaymentClaimAcceptance x JOIN acp.PaymentClaim pc ON pc.Id = x.ClaimId WHERE x.AcceptanceId = @acceptanceId
            """, new { acceptanceId });

    // ---- V112 (W2-05): quality → acceptance, site suggestion, progress reconciliation
    public async Task<string> QualityRuleAsync(long projectId) =>
        await ScalarAsync<string?>("SELECT AcceptanceQualityRule FROM fin.ProjectCostPolicy WHERE ProjectId = @projectId", new { projectId })
        ?? AcceptanceQualityRules.Warn;

    public Task SaveQualityRuleAsync(long tenantId, long projectId, string rule, long userId) =>
        ExecAsync("""
            IF EXISTS (SELECT 1 FROM fin.ProjectCostPolicy WITH (UPDLOCK, HOLDLOCK) WHERE ProjectId = @projectId)
                UPDATE fin.ProjectCostPolicy SET AcceptanceQualityRule = @rule, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId WHERE ProjectId = @projectId;
            ELSE
                INSERT fin.ProjectCostPolicy(TenantId, ProjectId, AcceptanceQualityRule, UpdatedBy) VALUES (@tenantId, @projectId, @rule, @userId);
            """, new { tenantId, projectId, rule, userId });

    public async Task<IReadOnlyList<long>> BoqItemWbsAsync(IReadOnlyCollection<long> boqItemIds) =>
        boqItemIds.Count == 0 ? [] :
        (await QueryAsync<long>("SELECT DISTINCT WbsItemId FROM est.BoqItem WHERE Id IN @boqItemIds AND WbsItemId IS NOT NULL", new { boqItemIds })).ToList();

    /// <summary>The WBS items given and their children, as a recursive CTE (SQL Server 2014).</summary>
    private const string WbsScope = """
        WITH scope AS (
            SELECT w.Id FROM prj.WbsItem w WHERE w.ProjectId = @projectId AND w.Id IN @wbsItemIds
            UNION ALL
            SELECT c.Id FROM prj.WbsItem c JOIN scope s ON c.ParentId = s.Id WHERE c.ProjectId = @projectId
        )
        """;

    public async Task<IReadOnlyList<AcceptanceQualityIssue>> QualityIssuesAsync(long projectId, IReadOnlyCollection<long> wbsItemIds) =>
        wbsItemIds.Count == 0 ? [] :
        (await QueryAsync<AcceptanceQualityIssue>($"""
            {WbsScope}
            SELECT N'NCR_OPEN' AS Kind, n.Id, n.NcrNo AS RefNo, w.WbsCode, CAST(LEFT(n.Description, 500) AS nvarchar(500)) AS Detail
            FROM ops.NonConformance n LEFT JOIN ops.QualityInspection i ON i.Id = n.InspectionId JOIN prj.WbsItem w ON w.Id = ISNULL(n.WbsItemId, i.WbsItemId)
            WHERE n.ProjectId = @projectId AND n.IsDeleted = 0 AND n.Status IN (N'OPEN', N'IN_PROGRESS') AND w.Id IN (SELECT Id FROM scope)
            UNION ALL
            SELECT N'INSPECTION_FAIL', i.Id, i.InspectionNo, w.WbsCode, CAST(LEFT(i.Findings, 500) AS nvarchar(500))
            FROM ops.QualityInspection i JOIN prj.WbsItem w ON w.Id = i.WbsItemId
            WHERE i.ProjectId = @projectId AND i.IsDeleted = 0 AND i.Status = N'DONE' AND i.Result = N'FAIL' AND i.InspectionType <> N'MATERIAL_INCOMING'
              AND i.WbsItemId IN (SELECT Id FROM scope)
              AND NOT EXISTS (SELECT 1 FROM ops.NonConformance n WHERE n.InspectionId = i.Id AND n.IsDeleted = 0)
              AND NOT EXISTS (SELECT 1 FROM ops.QualityInspection r
                              WHERE r.ProjectId = i.ProjectId AND r.WbsItemId = i.WbsItemId AND r.IsDeleted = 0 AND r.Status = N'DONE'
                                AND r.Result IN (N'PASS', N'CONDITIONAL') AND r.InspectionType <> N'MATERIAL_INCOMING'
                                AND (r.InspectionDate > i.InspectionDate OR (r.InspectionDate = i.InspectionDate AND r.Id > i.Id)))
            ORDER BY Kind DESC, RefNo
            OPTION (MAXRECURSION 100)
            """, new { projectId, wbsItemIds })).ToList();

    public async Task<IReadOnlyList<long>> WbsSubtreeAsync(long projectId, long wbsItemId) =>
        (await QueryAsync<long>($"{WbsScope} SELECT DISTINCT Id FROM scope OPTION (MAXRECURSION 100)", new { projectId, wbsItemIds = new[] { wbsItemId } })).ToList();

    public async Task<IReadOnlyList<SuggestionItem>> SuggestionItemsAsync(long tenantId, long projectId, long? contractId) =>
        (await QueryAsync<SuggestionItem>(contractId is null
            ? """
              SELECT bi.Id AS BoqItemId, bi.ItemNo, bi.Description, u.UomCode, CAST(NULL AS bigint) AS ContractLineId, CAST(0 AS decimal(19,4)) AS UnitPrice,
                     bi.Quantity AS Limit, bi.WbsItemId
              FROM est.BoqItem bi JOIN est.Boq b ON b.Id = bi.BoqId LEFT JOIN mat.Uom u ON u.Id = bi.UomId
              WHERE bi.TenantId = @tenantId AND b.ProjectId = @projectId AND b.IsDeleted = 0 AND b.Status IN (N'APPROVED', N'LOCKED') AND bi.ItemType <> N'SECTION'
              ORDER BY b.Id, bi.SortOrder, bi.ItemNo
              """
            : """
              SELECT bi.Id AS BoqItemId, bi.ItemNo, bi.Description, u.UomCode, cl.Id AS ContractLineId, cl.UnitPrice,
                     cl.ContractQuantity + cl.VariationQuantity AS Limit, bi.WbsItemId
              FROM ctr.ContractLine cl JOIN ctr.Contract c ON c.Id = cl.ContractId JOIN est.BoqItem bi ON bi.Id = cl.BoqItemId LEFT JOIN mat.Uom u ON u.Id = bi.UomId
              WHERE c.TenantId = @tenantId AND c.ProjectId = @projectId AND cl.ContractId = @contractId
              ORDER BY bi.SortOrder, bi.ItemNo
              """, new { tenantId, projectId, contractId })).ToList();

    public async Task<IReadOnlyList<ReconWbs>> ReconWbsAsync(long projectId) =>
        (await QueryAsync<ReconWbs>("""
            SELECT w.Id, w.ParentId, w.WbsCode, w.WbsName, CAST(w.Level AS int) AS Level, w.ProgressPercent
            FROM prj.WbsItem w WHERE w.ProjectId = @projectId AND w.Status = N'ACTIVE' ORDER BY w.Level, w.SortOrder, w.WbsCode
            """, new { projectId })).ToList();

    public async Task<IReadOnlyList<ReconItem>> ReconItemsAsync(long tenantId, long projectId) =>
        (await QueryAsync<ReconItem>("""
            SELECT bi.Id AS BoqItemId, bi.WbsItemId, bi.Quantity, bi.UnitPrice,
                   ISNULL((SELECT SUM(e.Quantity) FROM ops.ProgressEntry e WHERE e.BoqItemId = bi.Id AND e.ProjectId = @projectId AND e.IsDeleted = 0
                           AND e.Status = N'VERIFIED'), 0) AS Verified,
                   ISNULL(acc.InternalQty, 0) AS InternalAccepted, ISNULL(acc.RevenueQty, 0) AS RevenueAccepted, ISNULL(acc.CostQty, 0) AS CostAccepted,
                   -- BAD-025: valued only when part of the revenue contract's BOQ (type CONTRACT, the BOQ of a REVENUE contract, or a line of one)
                   CAST(CASE WHEN b.BoqType = N'CONTRACT'
                               OR EXISTS (SELECT 1 FROM ctr.Contract rc WHERE rc.ProjectId = @projectId AND rc.Direction = N'REVENUE' AND rc.IsDeleted = 0
                                            AND rc.Status <> N'CANCELLED'
                                            AND (rc.BoqId = b.Id OR EXISTS (SELECT 1 FROM ctr.ContractLine rl WHERE rl.ContractId = rc.Id AND rl.BoqItemId = bi.Id)))
                             THEN 1 ELSE 0 END AS bit) AS ContractBoq
            FROM est.BoqItem bi JOIN est.Boq b ON b.Id = bi.BoqId
            OUTER APPLY (SELECT SUM(CASE WHEN a.ContractId IS NULL THEN l.CurrentQuantity END) AS InternalQty,
                                SUM(CASE WHEN c.Direction = N'REVENUE' THEN l.CurrentQuantity END) AS RevenueQty,
                                SUM(CASE WHEN c.Direction = N'COST' THEN l.CurrentQuantity END) AS CostQty
                         FROM acp.AcceptanceLine l JOIN acp.Acceptance a ON a.Id = l.AcceptanceId LEFT JOIN ctr.Contract c ON c.Id = a.ContractId
                         WHERE l.BoqItemId = bi.Id AND a.ProjectId = @projectId AND a.IsDeleted = 0 AND a.Status = N'APPROVED') acc
            WHERE bi.TenantId = @tenantId AND b.ProjectId = @projectId AND b.IsDeleted = 0 AND b.Status IN (N'APPROVED', N'LOCKED') AND bi.ItemType <> N'SECTION'
            """, new { tenantId, projectId })).ToList();
}

public sealed class ClaimRepository(IDbSession db) : RepositoryBase(db), IClaimRepository
{
    private static readonly Dictionary<string, string> Sorts = new()
    {
        ["claimNo"] = "pc.ClaimNo", ["claimDate"] = "pc.ClaimDate", ["netAmount"] = "pc.NetAmount", ["status"] = "pc.Status", ["periodNo"] = "pc.PeriodNo",
    };

    public async Task<PagedResult<ClaimListItem>> ListAsync(long tenantId, long companyId, ClaimQuery q, ProjectScope scope, long userId)
    {
        var where = $"""
            pc.TenantId = @tenantId AND pc.CompanyId = @companyId AND pc.IsDeleted = 0 AND p.IsDeleted = 0
            AND (@projectId IS NULL OR pc.ProjectId = @projectId) AND (@contractId IS NULL OR pc.ContractId = @contractId)
            AND (@status IS NULL OR pc.Status = @status) AND (@direction IS NULL OR pc.Direction = @direction)
            AND (@contractType IS NULL OR c.ContractType = @contractType) AND (@partnerId IS NULL OR c.PartnerId = @partnerId)
            AND (@search IS NULL OR pc.ClaimNo LIKE @search OR c.ContractNo LIKE @search OR pt.PartnerName LIKE @search OR p.ProjectCode LIKE @search)
            AND {ScopeSql.ProjectPredicate}
            """;
        const string from = """
            FROM acp.PaymentClaim pc JOIN prj.Project p ON p.Id = pc.ProjectId JOIN ctr.Contract c ON c.Id = pc.ContractId JOIN core.Partner pt ON pt.Id = c.PartnerId
            """;
        var p = ScopeSql.Params(scope, userId, new
        {
            tenantId, companyId, projectId = q.ProjectId, contractId = q.ContractId, status = q.Status, direction = q.Direction, contractType = q.ContractType, partnerId = q.PartnerId, search = Like(q.Search),
            q.Offset, q.PageSize,
        });
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) {from} WHERE {where}", p);
        var order = q.Sort is null || !Sorts.ContainsKey(q.Sort) ? "pc.ClaimDate DESC" : q.ResolveSort(Sorts, "pc.Id");
        var items = await QueryAsync<ClaimListItem>($"""
            SELECT pc.Id, pc.ClaimNo, pc.ContractId, c.ContractNo, pc.ProjectId, p.ProjectCode, pt.PartnerName, pc.Direction, pc.PeriodNo, pc.ClaimDate,
                   pc.GrossAmount, pc.AdvanceRecovery, pc.RetentionAmount, pc.Deductions, pc.VatAmount, pc.NetAmount, pc.CertifiedAmount, pc.CertifiedDate, pc.Status
            {from} WHERE {where} ORDER BY {order}, pc.Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<ClaimListItem>(items.ToList(), q.Page, q.PageSize, total);
    }

    public Task<ClaimRow?> RowAsync(long tenantId, long id, bool forUpdate = false) =>
        FirstAsync<ClaimRow?>($"""
            SELECT pc.Id, pc.TenantId, pc.CompanyId, pc.ClaimNo, pc.ContractId, pc.ProjectId, pc.Direction, pc.PeriodNo, pc.ClaimDate, pc.GrossAmount,
                   pc.AdvanceRecovery, pc.RetentionAmount, pc.Deductions, pc.VatAmount, pc.NetAmount, pc.CertifiedAmount, pc.Status, pc.CreatedBy
            FROM acp.PaymentClaim pc {(forUpdate ? "WITH (UPDLOCK, ROWLOCK)" : "")} WHERE pc.TenantId = @tenantId AND pc.Id = @id AND pc.IsDeleted = 0
            """, new { tenantId, id });

    private sealed record DetailRow(long Id, string ClaimNo, long ContractId, string ContractNo, string ContractName, long ProjectId, string ProjectCode,
        string ProjectName, long PartnerId, string PartnerName, string Direction, int PeriodNo, DateOnly ClaimDate, decimal GrossAmount, decimal AdvanceRecovery,
        decimal RetentionAmount, decimal Deductions, decimal VatAmount, decimal NetAmount, decimal? CertifiedAmount, DateOnly? CertifiedDate,
        long? WorkflowInstanceId, string Status, string RowVersion, DateTime CreatedAt, long? CreatedBy, string? CreatedByName,
        decimal ContractValue, decimal AdvancePercent, decimal RetentionPercent, decimal VatRate,
        long? PayableId, string? PayableNo, long? ReceivableId, string? ReceivableNo, decimal? DebtAmount, decimal? DebtSettled, string? DebtStatus);

    public async Task<ClaimDetail?> GetAsync(long tenantId, long id)
    {
        using var g = await MultiAsync($"""
            SELECT pc.Id, pc.ClaimNo, pc.ContractId, c.ContractNo, c.ContractName, pc.ProjectId, p.ProjectCode, p.ProjectName, c.PartnerId, pt.PartnerName,
                   pc.Direction, pc.PeriodNo, pc.ClaimDate, pc.GrossAmount, pc.AdvanceRecovery, pc.RetentionAmount, pc.Deductions, pc.VatAmount, pc.NetAmount,
                   pc.CertifiedAmount, pc.CertifiedDate, pc.WorkflowInstanceId, pc.Status, {RowVersionB64("pc.RowVersion")} AS RowVersion, pc.CreatedAt,
                   pc.CreatedBy, u.FullName AS CreatedByName, c.CurrentValue AS ContractValue, c.AdvancePercent, c.RetentionPercent, c.VatRate,
                   py.Id AS PayableId, py.PayableNo, rv.Id AS ReceivableId, rv.ReceivableNo,
                   COALESCE(py.Amount, rv.Amount) AS DebtAmount, COALESCE(py.PaidAmount, rv.ReceivedAmount) AS DebtSettled, COALESCE(py.Status, rv.Status) AS DebtStatus
            FROM acp.PaymentClaim pc JOIN ctr.Contract c ON c.Id = pc.ContractId JOIN prj.Project p ON p.Id = pc.ProjectId JOIN core.Partner pt ON pt.Id = c.PartnerId
            LEFT JOIN core.AppUser u ON u.Id = pc.CreatedBy
            LEFT JOIN fin.Payable py ON py.PaymentClaimId = pc.Id AND py.IsDeleted = 0
            LEFT JOIN fin.Receivable rv ON rv.PaymentClaimId = pc.Id AND rv.IsDeleted = 0
            WHERE pc.TenantId = @tenantId AND pc.Id = @id AND pc.IsDeleted = 0;

            SELECT x.AcceptanceId, a.AcceptanceNo, a.AcceptanceDate, x.Amount
            FROM acp.PaymentClaimAcceptance x JOIN acp.Acceptance a ON a.Id = x.AcceptanceId WHERE x.ClaimId = @id ORDER BY a.AcceptanceDate, a.Id;
            """, new { tenantId, id });
        var r = await g.ReadFirstOrDefaultAsync<DetailRow>();
        if (r is null) return null;
        var acc = (await g.ReadAsync<ClaimAcceptanceDto>()).ToList();
        return new ClaimDetail(r.Id, r.ClaimNo, r.ContractId, r.ContractNo, r.ContractName, r.ProjectId, r.ProjectCode, r.ProjectName, r.PartnerId, r.PartnerName,
            r.Direction, r.PeriodNo, r.ClaimDate, r.GrossAmount, r.AdvanceRecovery, r.RetentionAmount, r.Deductions, r.VatAmount, r.NetAmount, r.CertifiedAmount,
            r.CertifiedDate, r.WorkflowInstanceId, r.Status, r.RowVersion, r.CreatedAt, r.CreatedBy, r.CreatedByName, r.ContractValue, r.AdvancePercent,
            r.RetentionPercent, r.VatRate, r.PayableId, r.PayableNo, r.ReceivableId, r.ReceivableNo, r.DebtAmount, r.DebtSettled, r.DebtStatus, acc);
    }

    public async Task<IReadOnlyList<AcceptanceForClaim>> AcceptancesAsync(IReadOnlyList<long> ids, bool forUpdate = false) =>
        (await QueryAsync<AcceptanceForClaim>($"""
            SELECT a.Id, a.ContractId, a.AcceptanceNo, a.Status, a.TotalAmount,
                   (SELECT TOP 1 x.ClaimId FROM acp.PaymentClaimAcceptance x WHERE x.AcceptanceId = a.Id) AS ClaimId
            FROM acp.Acceptance a {(forUpdate ? "WITH (UPDLOCK, ROWLOCK)" : "")} WHERE a.Id IN @ids AND a.IsDeleted = 0
            """, new { ids })).ToList();

    public Task<int> NextPeriodNoAsync(long contractId) =>
        ScalarAsync<int>("SELECT ISNULL(MAX(PeriodNo), 0) + 1 FROM acp.PaymentClaim WITH (UPDLOCK, HOLDLOCK) WHERE ContractId = @contractId AND IsDeleted = 0",
            new { contractId });

    public Task<decimal> ClaimedGrossAsync(long contractId, long? excludeClaimId) =>
        ScalarAsync<decimal>("""
            SELECT ISNULL(SUM(GrossAmount), 0) FROM acp.PaymentClaim
            WHERE ContractId = @contractId AND IsDeleted = 0 AND Status NOT IN (N'CANCELLED', N'REJECTED') AND (@excludeClaimId IS NULL OR Id <> @excludeClaimId)
            """, new { contractId, excludeClaimId });

    public Task<long> InsertAsync(long tenantId, long companyId, string no, ContractRef c, string direction, int periodNo, ClaimValues v, long userId) =>
        ScalarAsync<long>("""
            INSERT acp.PaymentClaim(TenantId, CompanyId, ClaimNo, ContractId, ProjectId, Direction, PeriodNo, ClaimDate, GrossAmount, AdvanceRecovery,
                                    RetentionAmount, Deductions, VatAmount, Status, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @companyId, @no, @contractId, @projectId, @direction, @periodNo, @ClaimDate, @GrossAmount, @AdvanceRecovery, @RetentionAmount,
                    @Deductions, @VatAmount, N'DRAFT', @userId)
            """, new { tenantId, companyId, no, contractId = c.Id, projectId = c.ProjectId, direction, periodNo, v.ClaimDate, v.GrossAmount, v.AdvanceRecovery,
                v.RetentionAmount, v.Deductions, v.VatAmount, userId });

    public async Task<bool> UpdateAsync(long id, ClaimValues v, byte[] rowVersion, long userId) =>
        await ExecAsync("""
            UPDATE acp.PaymentClaim SET ClaimDate = @ClaimDate, GrossAmount = @GrossAmount, AdvanceRecovery = @AdvanceRecovery, RetentionAmount = @RetentionAmount,
                   Deductions = @Deductions, VatAmount = @VatAmount, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id AND RowVersion = @rowVersion AND Status = N'DRAFT'
            """, new { id, v.ClaimDate, v.GrossAmount, v.AdvanceRecovery, v.RetentionAmount, v.Deductions, v.VatAmount, rowVersion, userId }) == 1;

    public async Task ReplaceAcceptancesAsync(long tenantId, long claimId, IReadOnlyList<AcceptanceForClaim> acceptances, long userId)
    {
        await ClearAcceptancesAsync(claimId);
        foreach (var a in acceptances)
            await ExecAsync("INSERT acp.PaymentClaimAcceptance(TenantId, ClaimId, AcceptanceId, Amount, CreatedBy) VALUES (@tenantId, @claimId, @Id, @TotalAmount, @userId)",
                new { tenantId, claimId, a.Id, a.TotalAmount, userId });
    }

    public Task ClearAcceptancesAsync(long claimId) => ExecAsync("DELETE acp.PaymentClaimAcceptance WHERE ClaimId = @claimId", new { claimId });

    public Task SetStatusAsync(long id, string status, long userId) =>
        ExecAsync("UPDATE acp.PaymentClaim SET Status = @status, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @id", new { id, status, userId });

    public Task SetWorkflowAsync(long id, long instanceId, long userId) =>
        ExecAsync("""
            UPDATE acp.PaymentClaim SET WorkflowInstanceId = @instanceId, Status = N'PENDING_APPROVAL', UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @id
            """, new { id, instanceId, userId });

    public Task CertifyAsync(long id, decimal amount, DateOnly date, long userId) =>
        ExecAsync("""
            UPDATE acp.PaymentClaim SET CertifiedAmount = @amount, CertifiedDate = @date, Status = N'CERTIFIED', UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id
            """, new { id, amount, date, userId });

    // ------------------------------------------------------------ settlement
    public async Task<SettlementFigures> SettlementFiguresAsync(long contractId, string direction)
    {
        var debt = direction == "REVENUE"
            ? "ISNULL((SELECT SUM(r.ReceivedAmount) FROM fin.Receivable r WHERE r.ContractId = @contractId AND r.IsDeleted = 0 AND r.Status <> N'CANCELLED' AND r.SourceType IN (N'PAYMENT_CLAIM', N'ADVANCE')), 0)"
            : "ISNULL((SELECT SUM(py.PaidAmount) FROM fin.Payable py WHERE py.ContractId = @contractId AND py.IsDeleted = 0 AND py.Status <> N'CANCELLED' AND py.SourceType IN (N'PAYMENT_CLAIM', N'ADVANCE')), 0)";
        var unpaid = direction == "REVENUE"
            ? "(SELECT COUNT(*) FROM acp.PaymentClaim pc JOIN fin.Receivable r ON r.PaymentClaimId = pc.Id AND r.IsDeleted = 0 WHERE pc.ContractId = @contractId AND pc.Status = N'CERTIFIED' AND r.Status <> N'RECEIVED')"
            : "(SELECT COUNT(*) FROM acp.PaymentClaim pc JOIN fin.Payable py ON py.PaymentClaimId = pc.Id AND py.IsDeleted = 0 WHERE pc.ContractId = @contractId AND pc.Status = N'CERTIFIED' AND py.Status <> N'PAID')";
        return (await FirstAsync<SettlementFigures>($"""
            SELECT ISNULL((SELECT SUM(a.TotalAmount) FROM acp.Acceptance a WHERE a.ContractId = @contractId AND a.IsDeleted = 0 AND a.Status = N'APPROVED'), 0) AS AcceptedValue,
                   ISNULL((SELECT SUM(pc.RetentionAmount * ISNULL(pc.CertifiedAmount, pc.NetAmount) / NULLIF(pc.NetAmount, 0)) FROM acp.PaymentClaim pc
                           WHERE pc.ContractId = @contractId AND pc.IsDeleted = 0 AND pc.Status = N'CERTIFIED'), 0) AS RetentionHeld,
                   {debt} AS Settled,
                   (SELECT COUNT(*) FROM acp.Acceptance a WHERE a.ContractId = @contractId AND a.IsDeleted = 0 AND a.Status = N'APPROVED'
                       AND NOT EXISTS (SELECT 1 FROM acp.PaymentClaimAcceptance x WHERE x.AcceptanceId = a.Id)) AS UnclaimedAcceptances,
                   (SELECT COUNT(*) FROM acp.Acceptance a WHERE a.ContractId = @contractId AND a.IsDeleted = 0 AND a.Status IN (N'DRAFT', N'PENDING_APPROVAL')) AS OpenAcceptances,
                   (SELECT COUNT(*) FROM acp.PaymentClaim pc WHERE pc.ContractId = @contractId AND pc.IsDeleted = 0
                       AND pc.Status IN (N'DRAFT', N'PENDING_APPROVAL', N'SUBMITTED')) AS OpenClaims,
                   (SELECT COUNT(*) FROM ctr.Variation v WHERE v.ContractId = @contractId AND v.IsDeleted = 0 AND v.Status = N'PENDING_APPROVAL') AS PendingVariations,
                   {unpaid} AS UnpaidClaims
            """, new { contractId }))!;
    }

    private const string SettlementSelect = """
        SELECT s.Id, s.TenantId, s.CompanyId, s.ContractId, s.SettlementDate, s.ContractValue, s.VariationValue, s.AcceptedValue, s.PaidValue, s.RetentionValue,
               s.FinalValue, s.Status, s.CreatedBy
        """;

    public Task<SettlementRow?> SettlementAsync(long tenantId, long id, bool forUpdate = false) =>
        FirstAsync<SettlementRow?>($"""
            {SettlementSelect} FROM acp.FinalSettlement s {(forUpdate ? "WITH (UPDLOCK, ROWLOCK)" : "")}
            WHERE s.TenantId = @tenantId AND s.Id = @id AND s.IsDeleted = 0
            """, new { tenantId, id });

    public Task<long?> SettlementIdOfContractAsync(long contractId) =>
        FirstAsync<long?>("SELECT Id FROM acp.FinalSettlement WHERE ContractId = @contractId AND IsDeleted = 0", new { contractId });

    public Task<SettlementDetail?> GetSettlementAsync(long tenantId, long id) =>
        FirstAsync<SettlementDetail?>("""
            SELECT s.Id, s.ContractId, c.ContractNo, c.ContractName, c.Direction, c.ProjectId, p.ProjectCode, pt.PartnerName, s.SettlementDate, s.ContractValue,
                   s.VariationValue, s.AcceptedValue, s.PaidValue, s.RetentionValue, s.FinalValue, s.WorkflowInstanceId, s.Status, s.CreatedAt, l.Note,
                   COALESCE(py.Id, rv.Id) AS RetentionDebtId, COALESCE(py.PayableNo, rv.ReceivableNo) AS RetentionDebtNo
            FROM acp.FinalSettlement s JOIN ctr.Contract c ON c.Id = s.ContractId JOIN prj.Project p ON p.Id = c.ProjectId JOIN core.Partner pt ON pt.Id = c.PartnerId
            LEFT JOIN ctr.Liquidation l ON l.ContractId = s.ContractId
            LEFT JOIN fin.Payable py ON py.ContractId = s.ContractId AND py.SourceType = N'RETENTION_RELEASE' AND py.IsDeleted = 0 AND py.Status <> N'CANCELLED'
            LEFT JOIN fin.Receivable rv ON rv.ContractId = s.ContractId AND rv.SourceType = N'RETENTION_RELEASE' AND rv.IsDeleted = 0 AND rv.Status <> N'CANCELLED'
            WHERE s.TenantId = @tenantId AND s.Id = @id AND s.IsDeleted = 0
            """, new { tenantId, id });

    public Task<long> InsertSettlementAsync(long tenantId, long companyId, ContractRef c, DateOnly date, SettlementFigures f, long userId) =>
        ScalarAsync<long>("""
            INSERT acp.FinalSettlement(TenantId, CompanyId, ContractId, SettlementDate, ContractValue, VariationValue, AcceptedValue, PaidValue, RetentionValue,
                                       FinalValue, Status, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @companyId, @contractId, @date, @OriginalValue, @ApprovedVariationValue, @AcceptedValue, @Settled, @RetentionHeld, @AcceptedValue,
                    N'DRAFT', @userId)
            """, new { tenantId, companyId, contractId = c.Id, date, c.OriginalValue, c.ApprovedVariationValue, f.AcceptedValue, f.Settled, f.RetentionHeld, userId });

    public async Task<bool> RefreshSettlementAsync(long id, DateOnly date, ContractRef c, SettlementFigures f, long userId) =>
        await ExecAsync("""
            UPDATE acp.FinalSettlement SET SettlementDate = @date, ContractValue = @OriginalValue, VariationValue = @ApprovedVariationValue,
                   AcceptedValue = @AcceptedValue, PaidValue = @Settled, RetentionValue = @RetentionHeld, FinalValue = @AcceptedValue,
                   UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id AND Status <> N'APPROVED'
            """, new { id, date, c.OriginalValue, c.ApprovedVariationValue, f.AcceptedValue, f.Settled, f.RetentionHeld, userId }) == 1;

    public Task SetSettlementStatusAsync(long id, string status, long userId) =>
        ExecAsync("UPDATE acp.FinalSettlement SET Status = @status, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @id", new { id, status, userId });

    public Task SetSettlementWorkflowAsync(long id, long instanceId, long userId) =>
        ExecAsync("""
            UPDATE acp.FinalSettlement SET WorkflowInstanceId = @instanceId, Status = N'PENDING_APPROVAL', UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @id
            """, new { id, instanceId, userId });

    public Task UpsertLiquidationAsync(long tenantId, long contractId, DateOnly date, decimal finalValue, decimal paid, decimal retention, string? note,
        string status, long userId) =>
        ExecAsync("""
            IF EXISTS (SELECT 1 FROM ctr.Liquidation WITH (UPDLOCK, HOLDLOCK) WHERE ContractId = @contractId)
                UPDATE ctr.Liquidation SET LiquidationDate = @date, FinalValue = @finalValue, PaidAmount = @paid, RetentionAmount = @retention, Note = @note,
                       Status = @status, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
                WHERE ContractId = @contractId AND Status <> N'APPROVED'
            ELSE
                INSERT ctr.Liquidation(TenantId, CompanyId, ContractId, LiquidationDate, FinalValue, PaidAmount, RetentionAmount, Note, Status, CreatedBy)
                SELECT @tenantId, c.CompanyId, @contractId, @date, @finalValue, @paid, @retention, @note, @status, @userId
                FROM ctr.Contract c WHERE c.Id = @contractId AND c.TenantId = @tenantId
            """, new { tenantId, contractId, date, finalValue, paid, retention, note, status, userId });

    public Task<string?> LiquidationNoteAsync(long contractId) =>
        FirstAsync<string?>("SELECT Note FROM ctr.Liquidation WHERE ContractId = @contractId", new { contractId });
}
