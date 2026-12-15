using Conbase.Application.Abstractions;
using Conbase.Application.Contracts;
using Conbase.Infrastructure.Data;

namespace Conbase.Infrastructure.Repositories;

public sealed class PriceAppendixRepository(IDbSession db) : RepositoryBase(db), IPriceAppendixRepository
{
    /// <summary>Orders that consume a framework contract (same rule as PurchaseOrderRepository.FrameworkOrders).</summary>
    private const string Orders = "po.ContractId = c.Id AND po.Status <> N'CANCELLED' AND po.IsDeleted = 0";

    public Task<FrameworkContractRow?> ContractAsync(long tenantId, long companyId, long contractId, bool forUpdate = false) =>
        FirstAsync<FrameworkContractRow?>($"""
            SELECT c.Id, c.TenantId, c.CompanyId, c.ContractNo, c.ProjectId, c.PartnerId, c.Status, c.IsFramework, c.EffectiveDate, c.ExpiryDate, c.FrameworkCeiling,
                   ISNULL((SELECT SUM(po.SubtotalAmount) FROM pur.PurchaseOrder po WHERE {Orders}), 0) AS Ordered, c.CreatedBy
            FROM ctr.Contract c {(forUpdate ? "WITH (UPDLOCK, ROWLOCK)" : "")}
            WHERE c.TenantId = @tenantId AND c.CompanyId = @companyId AND c.Id = @contractId AND c.IsDeleted = 0
            """, new { tenantId, companyId, contractId });

    public Task<AppendixHeadRow?> HeadAsync(long tenantId, long id) =>
        FirstAsync<AppendixHeadRow?>("""
            SELECT Id, TenantId, ContractId, AppendixNo, AppendixType, EffectiveDate, NewExpiryDate, NewCeiling, Status, CreatedBy
            FROM ctr.Appendix WHERE TenantId = @tenantId AND Id = @id
            """, new { tenantId, id });

    public async Task<PriceAppendixDetail?> GetAsync(long tenantId, long id)
    {
        using var g = await MultiAsync($"""
            SELECT a.Id, a.ContractId, c.ContractNo, c.ContractName, c.ProjectId, p.ProjectCode, c.PartnerId, pt.PartnerName, cu.CurrencyCode, a.AppendixNo,
                   a.SignedDate, a.EffectiveDate, a.NewExpiryDate, a.NewCeiling, c.ExpiryDate AS ContractExpiryDate, c.FrameworkCeiling AS ContractCeiling,
                   a.Description, a.Status, a.WorkflowInstanceId, a.ApprovedAt, a.CancelReason, {RowVersionB64("a.RowVersion")} AS RowVersion, a.CreatedAt,
                   a.CreatedBy, u.FullName AS CreatedByName
            FROM ctr.Appendix a JOIN ctr.Contract c ON c.Id = a.ContractId JOIN prj.Project p ON p.Id = c.ProjectId JOIN core.Partner pt ON pt.Id = c.PartnerId
                 JOIN core.Currency cu ON cu.Id = c.CurrencyId LEFT JOIN core.AppUser u ON u.Id = a.CreatedBy
            WHERE a.TenantId = @tenantId AND a.Id = @id;

            SELECT ai.Id, ai.[LineNo], ai.MaterialId, m.MaterialCode, m.MaterialName, uo.UomCode, ai.OldUnitPrice, ai.OldVatRate, ai.UnitPrice, ai.VatRate,
                   ai.MaxQuantity,
                   ISNULL((SELECT SUM(pol.Quantity) FROM pur.PurchaseOrderLine pol JOIN pur.PurchaseOrder po ON po.Id = pol.PoId
                           WHERE po.ContractId = a.ContractId AND pol.MaterialId = ai.MaterialId AND po.Status <> N'CANCELLED' AND po.IsDeleted = 0), 0) AS OrderedQuantity,
                   ai.Note
            FROM ctr.AppendixPriceItem ai JOIN ctr.Appendix a ON a.Id = ai.AppendixId JOIN mat.Material m ON m.Id = ai.MaterialId JOIN mat.Uom uo ON uo.Id = ai.UomId
            WHERE ai.AppendixId = @id ORDER BY ai.[LineNo];
            """, new { tenantId, id });
        var head = await g.ReadFirstOrDefaultAsync<PriceAppendixDetail>();
        if (head is null) return null;
        return head with { Items = (await g.ReadAsync<PriceAppendixItemDto>()).ToList() };
    }

    public async Task<bool> HasOpenAsync(long contractId, long? excludeId) =>
        await ScalarAsync<int>("""
            SELECT COUNT(*) FROM ctr.Appendix WHERE ContractId = @contractId AND AppendixType = N'PRICE_ADJUSTMENT'
              AND Status IN (N'DRAFT', N'PENDING_APPROVAL') AND (@excludeId IS NULL OR Id <> @excludeId)
            """, new { contractId, excludeId }) > 0;

    public async Task<IReadOnlyList<FrameworkPriceRef>> PricesAsync(long contractId, DateOnly onDate) =>
        (await QueryAsync<FrameworkPriceRef>("""
            SELECT f.MaterialId, f.UomId, f.UnitPrice, f.VatRate, f.MaxQuantity,
                   ISNULL((SELECT SUM(pol.Quantity) FROM pur.PurchaseOrderLine pol JOIN pur.PurchaseOrder po ON po.Id = pol.PoId
                           WHERE po.ContractId = @contractId AND pol.MaterialId = f.MaterialId AND po.Status <> N'CANCELLED' AND po.IsDeleted = 0), 0) AS Ordered
            FROM ctr.fn_FrameworkPrices(@contractId, @onDate) f ORDER BY f.[LineNo]
            """, new { contractId, onDate })).ToList();

    public async Task<string> NextNoAsync(long contractId)
    {
        // same numbering as appendices recorded by variations (PL-01, PL-02, …); the contract row is locked by the caller
        var n = await ScalarAsync<int>("SELECT COUNT(*) FROM ctr.Appendix WHERE ContractId = @contractId", new { contractId });
        return $"PL-{n + 1:00}";
    }

    public Task<long> InsertAsync(long tenantId, long contractId, string no, PriceAppendixInput i, long userId) =>
        ScalarAsync<long>("""
            INSERT ctr.Appendix(TenantId, ContractId, AppendixNo, AppendixType, SignedDate, ValueChange, NewExpiryDate, Description, Status, EffectiveDate,
                                NewCeiling, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @contractId, @no, N'PRICE_ADJUSTMENT', @SignedDate, 0, @NewExpiryDate, @Description, N'DRAFT', @EffectiveDate, @NewCeiling, @userId)
            """, new { tenantId, contractId, no, i.SignedDate, i.NewExpiryDate, i.Description, i.EffectiveDate, i.NewCeiling, userId });

    public async Task<bool> UpdateAsync(long id, PriceAppendixInput i, byte[] rowVersion, long userId) =>
        await ExecAsync("""
            UPDATE ctr.Appendix SET SignedDate = @SignedDate, NewExpiryDate = @NewExpiryDate, Description = @Description, EffectiveDate = @EffectiveDate,
                   NewCeiling = @NewCeiling, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE Id = @id AND Status = N'DRAFT' AND RowVersion = @rowVersion
            """, new { id, i.SignedDate, i.NewExpiryDate, i.Description, i.EffectiveDate, i.NewCeiling, rowVersion, userId }) == 1;

    public async Task ReplaceItemsAsync(long tenantId, long appendixId, IReadOnlyList<CleanAppendixItem> items, long userId)
    {
        await ExecAsync("DELETE ctr.AppendixPriceItem WHERE AppendixId = @appendixId", new { appendixId });
        var n = 0;
        foreach (var x in items)
            await ExecAsync("""
                INSERT ctr.AppendixPriceItem(TenantId, AppendixId, [LineNo], MaterialId, UomId, OldUnitPrice, OldVatRate, UnitPrice, VatRate, MaxQuantity, Note, CreatedBy)
                VALUES (@tenantId, @appendixId, @lineNo, @MaterialId, @UomId, @OldUnitPrice, @OldVatRate, @UnitPrice, @VatRate, @MaxQuantity, @Note, @userId)
                """, new { tenantId, appendixId, lineNo = ++n, x.MaterialId, x.UomId, x.OldUnitPrice, x.OldVatRate, x.UnitPrice, x.VatRate, x.MaxQuantity, x.Note, userId });
    }

    public async Task<bool> SetStatusAsync(long id, string from, string to, long userId, string? reason = null) =>
        await ExecAsync("""
            UPDATE ctr.Appendix SET Status = @to, CancelReason = COALESCE(@reason, CancelReason), UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE Id = @id AND Status = @from
            """, new { id, from, to, reason, userId }) == 1;

    public Task SetWorkflowAsync(long id, long instanceId, long userId) =>
        ExecAsync("UPDATE ctr.Appendix SET WorkflowInstanceId = @instanceId, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId WHERE Id = @id",
            new { id, instanceId, userId });

    public async Task ApplyAsync(AppendixHeadRow a, DateOnly today, long userId)
    {
        await ExecAsync("""
            UPDATE ctr.Appendix SET Status = N'APPROVED', ApprovedAt = SYSUTCDATETIME(), SignedDate = COALESCE(SignedDate, @today),
                   UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE Id = @id AND Status = N'PENDING_APPROVAL'
            """, new { id = a.Id, today, userId });
        await ExecAsync("""
            UPDATE ctr.Contract SET ExpiryDate = COALESCE(@NewExpiryDate, ExpiryDate), FrameworkCeiling = COALESCE(@NewCeiling, FrameworkCeiling),
                   UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE Id = @ContractId AND (@NewExpiryDate IS NOT NULL OR @NewCeiling IS NOT NULL)
            """, new { a.NewExpiryDate, a.NewCeiling, a.ContractId, userId });
    }

    public async Task<IReadOnlyList<long>> BuyerIdsAsync(long contractId) =>
        (await QueryAsync<long>("""
            SELECT pl.BuyerUserId FROM pur.PurchasePlanLine pl JOIN pur.PurchasePlan pp ON pp.Id = pl.PlanId
            WHERE pl.ContractId = @contractId AND pl.BuyerUserId IS NOT NULL AND pp.Status IN (N'DRAFT', N'APPROVED')
            UNION
            SELECT po.CreatedBy FROM pur.PurchaseOrder po WHERE po.ContractId = @contractId AND po.CreatedBy IS NOT NULL AND po.IsDeleted = 0
            """, new { contractId })).ToList();
}
