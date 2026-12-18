using Conbase.Application.Abstractions;
using Conbase.Application.Contracts;
using Conbase.Application.Rfqs;
using Conbase.Infrastructure.Data;
using Conbase.Infrastructure.Services;
using Conbase.Shared;

namespace Conbase.Infrastructure.Repositories;

public sealed class ContractRepository(IDbSession db, IClock clock) : RepositoryBase(db), IContractRepository
{
    private static readonly Dictionary<string, string> Sorts = new()
    {
        ["contractNo"] = "c.ContractNo", ["contractName"] = "c.ContractName", ["signedDate"] = "c.SignedDate", ["expiryDate"] = "c.ExpiryDate",
        ["currentValue"] = "c.CurrentValue", ["status"] = "c.Status", ["partnerName"] = "pt.PartnerName", ["projectName"] = "p.ProjectName",
    };

    public async Task<PagedResult<ContractListItem>> ListAsync(long tenantId, long companyId, ContractQuery q, ProjectScope scope, long userId)
    {
        var where = $"""
            c.TenantId = @tenantId AND c.CompanyId = @companyId AND c.IsDeleted = 0 AND p.IsDeleted = 0
            AND (@projectId IS NULL OR c.ProjectId = @projectId) AND (@status IS NULL OR c.Status = @status)
            AND (@direction IS NULL OR c.Direction = @direction) AND (@contractType IS NULL OR c.ContractType = @contractType)
            AND (@partnerId IS NULL OR c.PartnerId = @partnerId)
            AND (@search IS NULL OR c.ContractNo LIKE @search OR c.ContractName LIKE @search OR pt.PartnerName LIKE @search OR p.ProjectCode LIKE @search)
            AND {ScopeSql.ProjectPredicate}
            """;
        const string from = "FROM ctr.Contract c JOIN prj.Project p ON p.Id = c.ProjectId JOIN core.Partner pt ON pt.Id = c.PartnerId JOIN core.Currency cu ON cu.Id = c.CurrencyId";
        var p = ScopeSql.Params(scope, userId, new
        {
            tenantId, companyId, projectId = q.ProjectId, status = q.Status, direction = q.Direction, contractType = q.ContractType, partnerId = q.PartnerId,
            search = Like(q.Search), q.Offset, q.PageSize,
        });
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) {from} WHERE {where}", p);
        var order = q.Sort is null || !Sorts.ContainsKey(q.Sort) ? "c.CreatedAt DESC" : q.ResolveSort(Sorts, "c.Id");
        var items = await QueryAsync<ContractListItem>($"""
            SELECT c.Id, c.ContractNo, c.ContractName, c.ContractType, c.Direction, c.ProjectId, p.ProjectCode, p.ProjectName, c.PartnerId, pt.PartnerName,
                   c.SignedDate, c.ExpiryDate, c.OriginalValue, c.ApprovedVariationValue, c.CurrentValue, cu.CurrencyCode, c.Status, c.IsFramework
            {from} WHERE {where} ORDER BY {order}, c.Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<ContractListItem>(items.ToList(), q.Page, q.PageSize, total);
    }

    private const string HeadSelect = """
        SELECT c.Id, c.TenantId, c.CompanyId, c.ContractNo, c.ContractType, c.Direction, c.ProjectId, c.PartnerId, c.OriginalValue, c.ApprovedVariationValue,
               c.ExpiryDate, c.WorkPackageId, c.RfqAwardId, c.Status, c.CreatedBy, c.IsFramework
        FROM ctr.Contract c
        """;

    public Task<ContractHeadRow?> GetHeadAsync(long tenantId, long companyId, long id, bool forUpdate = false) =>
        FirstAsync<ContractHeadRow?>($"""
            {(forUpdate ? HeadSelect + " WITH (UPDLOCK, ROWLOCK)" : HeadSelect)}
            WHERE c.TenantId = @tenantId AND c.CompanyId = @companyId AND c.Id = @id AND c.IsDeleted = 0
            """, new { tenantId, companyId, id });

    public Task<ContractHeadRow?> GetHeadByIdAsync(long tenantId, long id) =>
        FirstAsync<ContractHeadRow?>($"{HeadSelect} WHERE c.TenantId = @tenantId AND c.Id = @id AND c.IsDeleted = 0", new { tenantId, id });

    private sealed record DetailRow(long Id, string ContractNo, string ContractName, string ContractType, string Direction, long ProjectId, string ProjectCode,
        string ProjectName, long PartnerId, string PartnerName, string? PartnerTaxCode, DateOnly? SignedDate, DateOnly? EffectiveDate, DateOnly? ExpiryDate,
        string CurrencyCode, decimal OriginalValue, decimal ApprovedVariationValue, decimal CurrentValue, decimal VatRate, decimal AdvancePercent,
        decimal RetentionPercent, int WarrantyMonths, string PricingType, long? BoqId, string? BoqNo, long? WorkPackageId, string? WorkPackageCode,
        long? RfqAwardId, string? RfqNo, long? TenderPackageId, string? TenderPackageCode, long? OwnerUserId, string? OwnerName, long? WorkflowInstanceId,
        string? Note, string Status, string RowVersion, DateTime CreatedAt, long? CreatedBy, decimal LedgerCommitted, bool IsFramework,
        decimal? FrameworkCeiling, decimal FrameworkOrdered, decimal LumpSumAccepted);

    /// <summary>Purchase orders (not cancelled) placed against a framework contract.</summary>
    internal const string FrameworkPoFilter = "po.ContractId = c.Id AND po.Status <> N'CANCELLED' AND po.IsDeleted = 0";

    public async Task<ContractDetail?> GetAsync(long tenantId, long id)
    {
        using var g = await MultiAsync($"""
            SELECT c.Id, c.ContractNo, c.ContractName, c.ContractType, c.Direction, c.ProjectId, p.ProjectCode, p.ProjectName, c.PartnerId, pt.PartnerName,
                   pt.TaxCode AS PartnerTaxCode, c.SignedDate, c.EffectiveDate, c.ExpiryDate, cu.CurrencyCode, c.OriginalValue, c.ApprovedVariationValue,
                   c.CurrentValue, c.VatRate, c.AdvancePercent, c.RetentionPercent, c.WarrantyMonths, c.PricingType, c.BoqId, b.BoqNo, c.WorkPackageId,
                   wp.PackageCode AS WorkPackageCode, c.RfqAwardId, r.RfqNo, c.TenderPackageId, tp.PackageCode AS TenderPackageCode, c.OwnerUserId,
                   ou.FullName AS OwnerName, c.WorkflowInstanceId, c.Note, c.Status, {RowVersionB64("c.RowVersion")} AS RowVersion, c.CreatedAt, c.CreatedBy,
                   ISNULL((SELECT SUM(ISNULL(e.FxAmount, e.Amount)) FROM fin.ProjectLedger e WHERE e.TenantId = c.TenantId AND e.Stage = N'COMMITTED'
                           AND ((e.SourceType = N'CONTRACT' AND e.SourceId = c.Id)
                                OR (e.SourceType = N'VARIATION' AND e.SourceId IN (SELECT v.Id FROM ctr.Variation v WHERE v.ContractId = c.Id)))), 0) AS LedgerCommitted,
                   c.IsFramework, c.FrameworkCeiling,
                   ISNULL((SELECT SUM(po.SubtotalAmount) FROM pur.PurchaseOrder po WHERE {FrameworkPoFilter}), 0) AS FrameworkOrdered,
                   ISNULL((SELECT SUM(al.CurrentQuantity) FROM acp.AcceptanceLine al JOIN acp.Acceptance aa ON aa.Id = al.AcceptanceId
                           WHERE aa.ContractId = c.Id AND aa.IsDeleted = 0 AND aa.Status = N'APPROVED' AND al.BoqItemId IS NULL), 0) AS LumpSumAccepted
            FROM ctr.Contract c JOIN prj.Project p ON p.Id = c.ProjectId JOIN core.Partner pt ON pt.Id = c.PartnerId JOIN core.Currency cu ON cu.Id = c.CurrencyId
            LEFT JOIN est.Boq b ON b.Id = c.BoqId LEFT JOIN sub.WorkPackage wp ON wp.Id = c.WorkPackageId
            LEFT JOIN pur.RfqAward a ON a.Id = c.RfqAwardId LEFT JOIN pur.Rfq r ON r.Id = a.RfqId
            LEFT JOIN tnd.TenderPackage tp ON tp.Id = c.TenderPackageId LEFT JOIN core.AppUser ou ON ou.Id = c.OwnerUserId
            WHERE c.TenantId = @tenantId AND c.Id = @id AND c.IsDeleted = 0;

            SELECT l.Id, l.BoqItemId, bi.ItemNo, bi.Description, u.UomCode, l.ContractQuantity, l.VariationQuantity, l.UnitPrice,
                   CAST((l.ContractQuantity + l.VariationQuantity) * l.UnitPrice AS decimal(19,4)) AS Amount, l.AcceptedQuantity
            FROM ctr.ContractLine l JOIN est.BoqItem bi ON bi.Id = l.BoqItemId LEFT JOIN mat.Uom u ON u.Id = bi.UomId
            WHERE l.ContractId = @id ORDER BY bi.SortOrder, bi.ItemNo, l.Id;

            SELECT t.Id, t.TermNo, t.Description, t.TermType, t.[Percent], t.Amount, t.DueDays, t.PlannedDate
            FROM ctr.PaymentTerm t WHERE t.ContractId = @id ORDER BY t.TermNo;

            SELECT gu.Id, gu.GuaranteeType, gu.IssuingBank, gu.GuaranteeNo, gu.Amount, gu.IssueDate, gu.ExpiryDate, gu.Status,
                   CAST(CASE WHEN gu.Status = N'ACTIVE' AND gu.ExpiryDate < CAST(SYSUTCDATETIME() AS date) THEN 1 ELSE 0 END AS bit) AS IsExpired,
                   DATEDIFF(day, CAST(SYSUTCDATETIME() AS date), gu.ExpiryDate) AS DaysToExpiry
            FROM ctr.Guarantee gu WHERE gu.ContractId = @id ORDER BY gu.ExpiryDate, gu.Id;

            SELECT v.Id, v.VariationNo, v.Title, v.VariationType, v.ProposedAmount, v.ApprovedAmount, v.TimeImpactDays, v.Status, v.WorkflowInstanceId, v.CreatedAt
            FROM ctr.Variation v WHERE v.ContractId = @id AND v.IsDeleted = 0 ORDER BY v.Id;

            SELECT ap.Id, ap.AppendixNo, ap.AppendixType, ap.SignedDate, ap.ValueChange, ap.NewExpiryDate, ap.Description, ap.Status, ap.EffectiveDate, ap.NewCeiling
            FROM ctr.Appendix ap WHERE ap.ContractId = @id ORDER BY ap.Id;

            -- price list in force today (signed prices, replaced per material by the latest effective approved price appendix)
            SELECT ISNULL(b.Id, -pi.[LineNo]) AS Id, pi.[LineNo], pi.MaterialId, m.MaterialCode, m.MaterialName, u.UomCode, pi.UnitPrice, pi.VatRate, pi.MaxQuantity,
                   ISNULL((SELECT SUM(pol.Quantity) FROM pur.PurchaseOrderLine pol JOIN pur.PurchaseOrder po ON po.Id = pol.PoId
                           WHERE po.ContractId = @id AND pol.MaterialId = pi.MaterialId AND po.Status <> N'CANCELLED' AND po.IsDeleted = 0), 0) AS OrderedQuantity,
                   b.Note, pi.AppendixNo, pi.EffectiveDate AS PriceFrom
            FROM ctr.fn_FrameworkPrices(@id, @today) pi JOIN mat.Material m ON m.Id = pi.MaterialId JOIN mat.Uom u ON u.Id = pi.UomId
                 LEFT JOIN ctr.ContractPriceItem b ON b.ContractId = @id AND b.MaterialId = pi.MaterialId
            ORDER BY pi.[LineNo];

            SELECT ad.Id, ad.[LineNo], ad.AdjustmentType, ad.Description, ad.VatRate, ad.GrossAmount, ad.Amount
            FROM ctr.ContractAdjustment ad WHERE ad.ContractId = @id AND ad.TenantId = @tenantId ORDER BY ad.[LineNo];
            """, new { tenantId, id, today = clock.Today });
        var r = await g.ReadFirstOrDefaultAsync<DetailRow>();
        if (r is null) return null;
        var lines = (await g.ReadAsync<ContractLineDto>()).ToList();
        var terms = (await g.ReadAsync<PaymentTermDto>()).ToList();
        var guarantees = (await g.ReadAsync<GuaranteeDto>()).ToList();
        var variations = (await g.ReadAsync<VariationSummaryDto>()).ToList();
        var appendices = (await g.ReadAsync<AppendixDto>()).ToList();
        var prices = (await g.ReadAsync<ContractPriceItemDto>()).ToList();
        var adjustments = (await g.ReadAsync<AdjustmentLineDto>()).ToList();
        return new ContractDetail(r.Id, r.ContractNo, r.ContractName, r.ContractType, r.Direction, r.ProjectId, r.ProjectCode, r.ProjectName, r.PartnerId,
            r.PartnerName, r.PartnerTaxCode, r.SignedDate, r.EffectiveDate, r.ExpiryDate, r.CurrencyCode, r.OriginalValue, r.ApprovedVariationValue,
            r.CurrentValue, r.VatRate, r.AdvancePercent, r.RetentionPercent, r.WarrantyMonths, r.PricingType, r.BoqId, r.BoqNo, r.WorkPackageId,
            r.WorkPackageCode, r.RfqAwardId, r.RfqNo, r.TenderPackageId, r.TenderPackageCode, r.OwnerUserId, r.OwnerName, r.WorkflowInstanceId, r.Note,
            r.Status, r.RowVersion, r.CreatedAt, r.CreatedBy, r.LedgerCommitted, lines, terms, guarantees, variations, appendices, r.IsFramework,
            r.FrameworkCeiling, r.FrameworkOrdered, prices, r.LumpSumAccepted) { Adjustments = adjustments };
    }

    public Task<ContractPartnerRef?> PartnerAsync(long tenantId, long partnerId) =>
        FirstAsync<ContractPartnerRef?>("""
            SELECT Id, PartnerName, IsCustomer, IsInvestor, IsSupplier, IsSubcontractor, Status
            FROM core.Partner WHERE TenantId = @tenantId AND Id = @partnerId AND IsDeleted = 0
            """, new { tenantId, partnerId });

    public Task<string?> ProjectStatusAsync(long tenantId, long companyId, long projectId) =>
        FirstAsync<string?>("SELECT Status FROM prj.Project WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id = @projectId AND IsDeleted = 0",
            new { tenantId, companyId, projectId });

    public Task<long?> FindCurrencyIdAsync(string code) => FirstAsync<long?>("SELECT Id FROM core.Currency WHERE CurrencyCode = @code", new { code });

    public Task<BoqItemRef?> BoqItemAsync(long tenantId, long projectId, long boqItemId) =>
        FirstAsync<BoqItemRef?>("""
            SELECT bi.Id, bi.ItemNo, bi.Description, bi.UomId, bi.Quantity, bi.UnitPrice, bi.BoqId
            FROM est.BoqItem bi JOIN est.Boq b ON b.Id = bi.BoqId
            WHERE bi.TenantId = @tenantId AND bi.Id = @boqItemId AND b.ProjectId = @projectId AND b.IsDeleted = 0
              AND b.Status IN (N'APPROVED', N'LOCKED') AND bi.ItemType <> N'SECTION'
            """, new { tenantId, projectId, boqItemId });

    public async Task<bool> BoqUsableAsync(long tenantId, long projectId, long boqId) =>
        await ScalarAsync<int>("""
            SELECT COUNT(*) FROM est.Boq WHERE TenantId = @tenantId AND Id = @boqId AND ProjectId = @projectId AND IsDeleted = 0 AND Status IN (N'APPROVED', N'LOCKED')
            """, new { tenantId, projectId, boqId }) > 0;

    public Task<TenderRef?> TenderAsync(long tenantId, long companyId, long tenderPackageId) =>
        FirstAsync<TenderRef?>("SELECT Id, Status, ProjectId, InvestorPartnerId FROM tnd.TenderPackage WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id = @tenderPackageId AND IsDeleted = 0",
            new { tenantId, companyId, tenderPackageId });

    public async Task<bool> LinkAsProjectInvestorContractAsync(long contractId, long userId) =>
        await ExecAsync("""
            UPDATE p SET InvestorContractId = c.Id, ContractValue = c.CurrentValue, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            FROM prj.Project p JOIN ctr.Contract c ON c.ProjectId = p.Id AND c.TenantId = p.TenantId
            WHERE c.Id = @contractId AND p.InvestorContractId IS NULL AND p.IsDeleted = 0 AND p.Status IN (N'PLANNING', N'ACTIVE')
              AND ((c.ContractType = N'INVESTOR' AND c.PartnerId = p.InvestorPartnerId)
                OR (c.ContractType = N'MAIN_CONTRACTOR' AND c.PartnerId = COALESCE(p.MainContractorPartnerId, p.InvestorPartnerId)))
            """, new { contractId, userId }) == 1;

    public Task SyncProjectContractValueAsync(long contractId, long userId) =>
        ExecAsync("""
            UPDATE p SET ContractValue = c.CurrentValue, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            FROM prj.Project p JOIN ctr.Contract c ON c.Id = p.InvestorContractId
            WHERE p.InvestorContractId = @contractId AND p.ContractValue <> c.CurrentValue
            """, new { contractId, userId });

    public Task<long?> UnlinkProjectInvestorContractAsync(long contractId, long userId) =>
        FirstAsync<long?>("""
            UPDATE prj.Project SET InvestorContractId = NULL, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            OUTPUT inserted.Id WHERE InvestorContractId = @contractId
            """, new { contractId, userId });

    public async Task<bool> InternalUserAsync(long tenantId, long userId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM core.AppUser WHERE TenantId = @tenantId AND Id = @userId AND IsDeleted = 0 AND Status = N'ACTIVE' AND UserType = N'INTERNAL'",
            new { tenantId, userId }) > 0;

    public async Task<bool> ContractNoExistsAsync(long companyId, string contractNo, long? excludeId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM ctr.Contract WHERE CompanyId = @companyId AND ContractNo = @contractNo AND (@excludeId IS NULL OR Id <> @excludeId)",
            new { companyId, contractNo, excludeId }) > 0;

    public async Task<bool> AwardHasActiveContractAsync(long awardId, long? excludeId) =>
        await ScalarAsync<int>("""
            SELECT COUNT(*) FROM ctr.Contract WHERE RfqAwardId = @awardId AND IsDeleted = 0 AND Status <> N'CANCELLED' AND (@excludeId IS NULL OR Id <> @excludeId)
            """, new { awardId, excludeId }) > 0;

    public async Task<bool> AwardHasActivePoAsync(long awardId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM pur.PurchaseOrder WHERE RfqAwardId = @awardId AND IsDeleted = 0 AND Status <> N'CANCELLED'", new { awardId }) > 0;

    public Task<string?> WorkPackageStatusAsync(long tenantId, long workPackageId) =>
        FirstAsync<string?>("SELECT Status FROM sub.WorkPackage WHERE TenantId = @tenantId AND Id = @workPackageId", new { tenantId, workPackageId });

    public async Task<bool> WorkPackageHasActiveContractAsync(long workPackageId, long? excludeId) =>
        await ScalarAsync<int>("""
            SELECT COUNT(*) FROM ctr.Contract WHERE WorkPackageId = @workPackageId AND IsDeleted = 0 AND Status <> N'CANCELLED' AND (@excludeId IS NULL OR Id <> @excludeId)
            """, new { workPackageId, excludeId }) > 0;

    public Task<long> InsertAsync(long tenantId, long companyId, string contractNo, string direction, ContractInput i, long currencyId, long userId) =>
        ScalarAsync<long>("""
            INSERT ctr.Contract(TenantId, CompanyId, ContractNo, ContractName, ContractType, Direction, ProjectId, PartnerId, SignedDate, EffectiveDate, ExpiryDate,
                CurrencyId, OriginalValue, VatRate, AdvancePercent, RetentionPercent, WarrantyMonths, PricingType, BoqId, WorkPackageId, RfqAwardId, TenderPackageId,
                OwnerUserId, Note, IsFramework, FrameworkCeiling, Status, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @companyId, @contractNo, @ContractName, @ContractType, @direction, @ProjectId, @PartnerId, @SignedDate, @EffectiveDate, @ExpiryDate,
                @currencyId, @OriginalValue, @VatRate, @AdvancePercent, @RetentionPercent, @WarrantyMonths, @PricingType, @BoqId, @WorkPackageId, @RfqAwardId,
                @TenderPackageId, @OwnerUserId, @Note, @IsFramework, @FrameworkCeiling, N'DRAFT', @userId)
            """, new
        {
            tenantId, companyId, contractNo, i.ContractName, i.ContractType, direction, i.ProjectId, i.PartnerId, i.SignedDate, i.EffectiveDate, i.ExpiryDate,
            currencyId, i.OriginalValue, i.VatRate, i.AdvancePercent, i.RetentionPercent, i.WarrantyMonths, i.PricingType, i.BoqId, i.WorkPackageId,
            i.RfqAwardId, i.TenderPackageId, i.OwnerUserId, i.Note, i.IsFramework, i.FrameworkCeiling, userId,
        });

    public async Task<bool> UpdateAsync(long id, string contractNo, ContractInput i, long currencyId, byte[] rowVersion, long userId) =>
        await ExecAsync("""
            UPDATE ctr.Contract SET ContractNo = @contractNo, ContractName = @ContractName, PartnerId = @PartnerId, SignedDate = @SignedDate,
                EffectiveDate = @EffectiveDate, ExpiryDate = @ExpiryDate, CurrencyId = @currencyId, OriginalValue = @OriginalValue, VatRate = @VatRate,
                AdvancePercent = @AdvancePercent, RetentionPercent = @RetentionPercent, WarrantyMonths = @WarrantyMonths, PricingType = @PricingType,
                BoqId = @BoqId, WorkPackageId = @WorkPackageId, TenderPackageId = @TenderPackageId, OwnerUserId = @OwnerUserId, Note = @Note,
                FrameworkCeiling = @FrameworkCeiling, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE Id = @id AND RowVersion = @rowVersion AND Status = N'DRAFT'
            """, new
        {
            id, contractNo, i.ContractName, i.PartnerId, i.SignedDate, i.EffectiveDate, i.ExpiryDate, currencyId, i.OriginalValue, i.VatRate, i.AdvancePercent,
            i.RetentionPercent, i.WarrantyMonths, i.PricingType, i.BoqId, i.WorkPackageId, i.TenderPackageId, i.OwnerUserId, i.Note, i.FrameworkCeiling,
            rowVersion, userId,
        }) == 1;

    public async Task ReplacePriceItemsAsync(long tenantId, long contractId, IReadOnlyList<CleanPriceItem> items, long userId)
    {
        await ExecAsync("DELETE ctr.ContractPriceItem WHERE ContractId = @contractId", new { contractId });
        var n = 0;
        foreach (var x in items)
            await ExecAsync("""
                INSERT ctr.ContractPriceItem(TenantId, ContractId, [LineNo], MaterialId, UomId, UnitPrice, VatRate, MaxQuantity, Note, CreatedBy)
                VALUES (@tenantId, @contractId, @lineNo, @MaterialId, @UomId, @UnitPrice, @VatRate, @MaxQuantity, @Note, @userId)
                """, new { tenantId, contractId, lineNo = ++n, x.MaterialId, x.UomId, x.UnitPrice, x.VatRate, x.MaxQuantity, x.Note, userId });
    }

    public Task<Conbase.Application.Rfqs.MaterialRef?> MaterialAsync(long tenantId, long materialId) =>
        FirstAsync<Conbase.Application.Rfqs.MaterialRef?>(
            "SELECT Id, MaterialName AS Name, BaseUomId, Status FROM mat.Material WHERE TenantId = @tenantId AND Id = @materialId AND IsDeleted = 0", new { tenantId, materialId });

    public async Task ReplaceLinesAsync(long tenantId, long contractId, IReadOnlyList<CleanContractLine> lines, long userId)
    {
        await ExecAsync("DELETE ctr.ContractLine WHERE ContractId = @contractId", new { contractId });
        foreach (var l in lines)
            await ExecAsync("""
                INSERT ctr.ContractLine(TenantId, ContractId, BoqItemId, ContractQuantity, UnitPrice, CreatedBy)
                VALUES (@tenantId, @contractId, @BoqItemId, @Quantity, @UnitPrice, @userId)
                """, new { tenantId, contractId, l.BoqItemId, l.Quantity, l.UnitPrice, userId });
    }

    public async Task ReplaceAdjustmentsAsync(long tenantId, long contractId, IReadOnlyList<AdjustmentLine> items, long userId)
    {
        await ExecAsync("DELETE ctr.ContractAdjustment WHERE ContractId = @contractId AND TenantId = @tenantId", new { contractId, tenantId });
        for (var n = 0; n < items.Count; n++)
        {
            var a = items[n];
            await ExecAsync("""
                INSERT ctr.ContractAdjustment(TenantId, ContractId, [LineNo], AdjustmentType, Description, VatRate, GrossAmount, Amount, QuotationId, CreatedBy)
                VALUES (@tenantId, @contractId, @lineNo, @AdjustmentType, @Description, @VatRate, @GrossAmount, @Amount, @QuotationId, @userId)
                """, new { tenantId, contractId, lineNo = n + 1, a.AdjustmentType, a.Description, a.VatRate, a.GrossAmount, a.Amount, a.QuotationId, userId });
        }
    }

    public async Task<IReadOnlyList<AdjustmentLine>> AdjustmentLinesAsync(long contractId) =>
        (await QueryAsync<AdjustmentLine>("""
            SELECT AdjustmentType, Description, VatRate, GrossAmount, Amount, QuotationId
            FROM ctr.ContractAdjustment WHERE ContractId = @contractId ORDER BY [LineNo]
            """, new { contractId })).ToList();

    public async Task ReplacePaymentTermsAsync(long tenantId, long contractId, IReadOnlyList<PaymentTermInput> terms, long userId)
    {
        await ExecAsync("DELETE ctr.PaymentTerm WHERE ContractId = @contractId", new { contractId });
        var n = 0;
        foreach (var t in terms)
            await ExecAsync("""
                INSERT ctr.PaymentTerm(TenantId, ContractId, TermNo, Description, TermType, [Percent], Amount, DueDays, PlannedDate, CreatedBy)
                VALUES (@tenantId, @contractId, @termNo, @Description, @TermType, @Percent, @Amount, @DueDays, @PlannedDate, @userId)
                """, new { tenantId, contractId, termNo = ++n, t.Description, t.TermType, t.Percent, t.Amount, t.DueDays, t.PlannedDate, userId });
    }

    public Task SetStatusAsync(long id, string status, long userId) =>
        ExecAsync("UPDATE ctr.Contract SET Status = @status, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId WHERE Id = @id", new { id, status, userId });

    public Task SetWorkflowAsync(long id, long instanceId, long userId) =>
        ExecAsync("""
            UPDATE ctr.Contract SET Status = N'PENDING_APPROVAL', WorkflowInstanceId = @instanceId, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId WHERE Id = @id
            """, new { id, instanceId, userId });

    public Task<long> InsertGuaranteeAsync(long tenantId, long contractId, GuaranteeInput g, long userId) =>
        ScalarAsync<long>("""
            INSERT ctr.Guarantee(TenantId, ContractId, GuaranteeType, IssuingBank, GuaranteeNo, Amount, IssueDate, ExpiryDate, Status, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @contractId, @GuaranteeType, @IssuingBank, @GuaranteeNo, @Amount, @IssueDate, @ExpiryDate, N'ACTIVE', @userId)
            """, new { tenantId, contractId, g.GuaranteeType, g.IssuingBank, g.GuaranteeNo, g.Amount, g.IssueDate, g.ExpiryDate, userId });

    public async Task<IReadOnlyList<ContractLineRow>> LineRowsAsync(long contractId) =>
        (await QueryAsync<ContractLineRow>("""
            SELECT Id, BoqItemId, ContractQuantity, VariationQuantity, AcceptedQuantity, UnitPrice FROM ctr.ContractLine WHERE ContractId = @contractId
            """, new { contractId })).ToList();

    public Task SetWorkPackageContractAsync(long workPackageId, long contractId, long userId) =>
        ExecAsync("""
            UPDATE sub.WorkPackage SET ContractId = @contractId, Status = N'CONTRACTED', UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE Id = @workPackageId AND Status <> N'CANCELLED'
            """, new { workPackageId, contractId, userId });

    // ---------------------------------------------------------------- variations
    private const string VariationHeadSelect = """
        SELECT v.Id, v.TenantId, v.CompanyId, v.ContractId, v.ProjectId, v.VariationNo, v.Title, v.ProposedAmount, v.TimeImpactDays, v.Status, v.CreatedBy
        FROM ctr.Variation v
        """;

    public Task<VariationHeadRow?> GetVariationHeadAsync(long tenantId, long id) =>
        FirstAsync<VariationHeadRow?>($"{VariationHeadSelect} WHERE v.TenantId = @tenantId AND v.Id = @id AND v.IsDeleted = 0", new { tenantId, id });

    private sealed record VariationRow(long Id, long ContractId, string ContractNo, string ContractName, string Direction, long ProjectId, string VariationNo,
        string Title, string? Reason, string VariationType, decimal ProposedAmount, decimal? ApprovedAmount, int TimeImpactDays, long? AppendixId,
        long? WorkflowInstanceId, string Status, string RowVersion, DateTime CreatedAt, long? CreatedBy);

    public async Task<VariationDetail?> GetVariationAsync(long tenantId, long id)
    {
        using var g = await MultiAsync($"""
            SELECT v.Id, v.ContractId, c.ContractNo, c.ContractName, c.Direction, v.ProjectId, v.VariationNo, v.Title, v.Reason, v.VariationType, v.ProposedAmount,
                   v.ApprovedAmount, v.TimeImpactDays, v.AppendixId, v.WorkflowInstanceId, v.Status, {RowVersionB64("v.RowVersion")} AS RowVersion, v.CreatedAt, v.CreatedBy
            FROM ctr.Variation v JOIN ctr.Contract c ON c.Id = v.ContractId
            WHERE v.TenantId = @tenantId AND v.Id = @id AND v.IsDeleted = 0;

            SELECT l.Id, l.BoqItemId, bi.ItemNo, l.Description, l.UomId, u.UomCode, l.Quantity, l.UnitPrice, l.Amount
            FROM ctr.VariationLine l LEFT JOIN est.BoqItem bi ON bi.Id = l.BoqItemId LEFT JOIN mat.Uom u ON u.Id = l.UomId
            WHERE l.VariationId = @id ORDER BY l.Id;
            """, new { tenantId, id });
        var r = await g.ReadFirstOrDefaultAsync<VariationRow>();
        if (r is null) return null;
        var lines = (await g.ReadAsync<VariationLineDto>()).ToList();
        return new VariationDetail(r.Id, r.ContractId, r.ContractNo, r.ContractName, r.Direction, r.ProjectId, r.VariationNo, r.Title, r.Reason, r.VariationType,
            r.ProposedAmount, r.ApprovedAmount, r.TimeImpactDays, r.AppendixId, r.WorkflowInstanceId, r.Status, r.RowVersion, r.CreatedAt, r.CreatedBy, lines);
    }

    public async Task<string> NextVariationNoAsync(long contractId)
    {
        var n = await ScalarAsync<int>("SELECT COUNT(*) FROM ctr.Variation WHERE ContractId = @contractId", new { contractId });
        return $"PS-{n + 1:00}";
    }

    public Task<long> InsertVariationAsync(long tenantId, ContractHeadRow c, string no, VariationInput i, decimal amount, long userId) =>
        ScalarAsync<long>("""
            INSERT ctr.Variation(TenantId, CompanyId, ProjectId, ContractId, VariationNo, Title, Reason, VariationType, ProposedAmount, TimeImpactDays, Status, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @CompanyId, @ProjectId, @Id, @no, @Title, @Reason, @VariationType, @amount, @TimeImpactDays, N'DRAFT', @userId)
            """, new { tenantId, c.CompanyId, c.ProjectId, c.Id, no, i.Title, i.Reason, i.VariationType, amount, i.TimeImpactDays, userId });

    public async Task<bool> UpdateVariationAsync(long id, VariationInput i, decimal amount, byte[] rowVersion, long userId) =>
        await ExecAsync("""
            UPDATE ctr.Variation SET Title = @Title, Reason = @Reason, VariationType = @VariationType, ProposedAmount = @amount, TimeImpactDays = @TimeImpactDays,
                UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE Id = @id AND RowVersion = @rowVersion AND Status = N'DRAFT'
            """, new { id, i.Title, i.Reason, i.VariationType, amount, i.TimeImpactDays, rowVersion, userId }) == 1;

    public async Task ReplaceVariationLinesAsync(long tenantId, long variationId, IReadOnlyList<CleanVariationLine> lines, long userId)
    {
        await ExecAsync("DELETE ctr.VariationLine WHERE VariationId = @variationId", new { variationId });
        foreach (var l in lines)
            await ExecAsync("""
                INSERT ctr.VariationLine(TenantId, VariationId, BoqItemId, Description, UomId, Quantity, UnitPrice, CreatedBy)
                VALUES (@tenantId, @variationId, @BoqItemId, @Description, @UomId, @Quantity, @UnitPrice, @userId)
                """, new { tenantId, variationId, l.BoqItemId, l.Description, l.UomId, l.Quantity, l.UnitPrice, userId });
    }

    public async Task<IReadOnlyList<VariationLineRow>> VariationLinesAsync(long variationId) =>
        (await QueryAsync<VariationLineRow>("SELECT BoqItemId, Quantity, Amount, UnitPrice FROM ctr.VariationLine WHERE VariationId = @variationId", new { variationId })).ToList();

    public Task SetVariationStatusAsync(long id, string status, long userId) =>
        ExecAsync("UPDATE ctr.Variation SET Status = @status, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId WHERE Id = @id", new { id, status, userId });

    public Task SetVariationWorkflowAsync(long id, long instanceId, long userId) =>
        ExecAsync("""
            UPDATE ctr.Variation SET Status = N'PENDING_APPROVAL', WorkflowInstanceId = @instanceId, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId WHERE Id = @id
            """, new { id, instanceId, userId });

    public async Task<long> ApplyVariationAsync(long tenantId, VariationHeadRow v, IReadOnlyList<VariationLineRow> lines, long userId)
    {
        // a variation item not yet on the contract becomes a contract line (contract quantity 0, the variation quantity at the variation's price)
        foreach (var l in lines.Where(l => l.BoqItemId is not null))
            await ExecAsync("""
                IF EXISTS (SELECT 1 FROM ctr.ContractLine WITH (UPDLOCK, HOLDLOCK) WHERE ContractId = @contractId AND BoqItemId = @BoqItemId)
                    UPDATE ctr.ContractLine SET VariationQuantity = VariationQuantity + @Quantity, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
                    WHERE ContractId = @contractId AND BoqItemId = @BoqItemId
                ELSE IF EXISTS (SELECT 1 FROM ctr.ContractLine WHERE ContractId = @contractId)
                    INSERT ctr.ContractLine(TenantId, ContractId, BoqItemId, ContractQuantity, VariationQuantity, UnitPrice, AcceptedQuantity, CreatedBy)
                    VALUES (@tenantId, @contractId, @BoqItemId, 0, @Quantity, @UnitPrice, 0, @userId)
                """, new { tenantId, contractId = v.ContractId, l.BoqItemId, l.Quantity, l.UnitPrice, userId });
        await ExecAsync("""
            UPDATE ctr.Contract SET ApprovedVariationValue = ApprovedVariationValue + @amount,
                ExpiryDate = CASE WHEN ExpiryDate IS NOT NULL AND @days <> 0 THEN DATEADD(day, @days, ExpiryDate) ELSE ExpiryDate END,
                UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE Id = @contractId
            """, new { contractId = v.ContractId, amount = v.ProposedAmount, days = v.TimeImpactDays, userId });
        var n = await ScalarAsync<int>("SELECT COUNT(*) FROM ctr.Appendix WHERE ContractId = @contractId", new { contractId = v.ContractId });
        var appendixId = await ScalarAsync<long>("""
            INSERT ctr.Appendix(TenantId, ContractId, AppendixNo, AppendixType, SignedDate, ValueChange, NewExpiryDate, Description, Status, CreatedBy)
            OUTPUT inserted.Id
            SELECT @tenantId, c.Id, @appendixNo, N'VARIATION', CAST(SYSUTCDATETIME() AS date), @amount, CASE WHEN @days <> 0 THEN c.ExpiryDate END,
                   @description, N'APPROVED', @userId
            FROM ctr.Contract c WHERE c.Id = @contractId
            """, new
        {
            tenantId, contractId = v.ContractId, appendixNo = $"PL-{n + 1:00}", amount = v.ProposedAmount, days = v.TimeImpactDays,
            description = $"Phát sinh {v.VariationNo}: {v.Title}", userId,
        });
        await ExecAsync("""
            UPDATE ctr.Variation SET Status = N'APPROVED', ApprovedAmount = ProposedAmount, AppendixId = @appendixId, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE Id = @id
            """, new { id = v.Id, appendixId, userId });
        return appendixId;
    }

    public async Task<IReadOnlyList<long>> VariationIdsAsync(long contractId) =>
        (await QueryAsync<long>("SELECT Id FROM ctr.Variation WHERE ContractId = @contractId AND Status = N'APPROVED'", new { contractId })).ToList();

    public Task<decimal> PendingVariationAmountAsync(long contractId, long? excludeId) =>
        ScalarAsync<decimal>("""
            SELECT ISNULL(SUM(ProposedAmount), 0) FROM ctr.Variation
            WHERE ContractId = @contractId AND IsDeleted = 0 AND Status IN (N'DRAFT', N'PENDING_APPROVAL') AND (@excludeId IS NULL OR Id <> @excludeId)
            """, new { contractId, excludeId });
}
