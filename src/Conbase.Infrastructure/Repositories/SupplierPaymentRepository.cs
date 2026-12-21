using Conbase.Application.Abstractions;
using Conbase.Application.Finance;
using Conbase.Infrastructure.Data;
using Conbase.Infrastructure.Services;
using Conbase.Shared;

namespace Conbase.Infrastructure.Repositories;

public sealed class SupplierPaymentRepository(IDbSession db) : RepositoryBase(db), ISupplierPaymentRepository
{
    private const string Live = "N'DRAFT', N'PENDING_APPROVAL'";

    private static readonly Dictionary<string, string> Sorts = new()
    {
        ["requestNo"] = "r.RequestNo", ["requestDate"] = "r.RequestDate", ["status"] = "r.Status", ["poNo"] = "po.PoNo", ["partnerName"] = "pt.PartnerName",
        ["netAmount"] = "r.NetAmount", ["requestType"] = "r.RequestType",
    };

    public async Task<PagedResult<SupplierRequestListItem>> ListAsync(long tenantId, long companyId, SupplierRequestQuery q, ProjectScope scope, long userId)
    {
        var where = $"""
            r.TenantId = @tenantId AND r.CompanyId = @companyId AND r.IsDeleted = 0 AND p.IsDeleted = 0
            AND (@projectId IS NULL OR r.ProjectId = @projectId) AND (@poId IS NULL OR r.PoId = @poId) AND (@status IS NULL OR r.Status = @status)
            AND (@requestType IS NULL OR r.RequestType = @requestType)
            AND (@search IS NULL OR r.RequestNo LIKE @search OR po.PoNo LIKE @search OR pt.PartnerName LIKE @search)
            AND {ScopeSql.ProjectPredicate}
            """;
        const string from = """
            FROM fin.SupplierPaymentRequest r JOIN prj.Project p ON p.Id = r.ProjectId JOIN pur.PurchaseOrder po ON po.Id = r.PoId
            JOIN core.Partner pt ON pt.Id = r.PartnerId LEFT JOIN core.AppUser cb ON cb.Id = r.CreatedBy
            """;
        var p = ScopeSql.Params(scope, userId, new { tenantId, companyId, projectId = q.ProjectId, poId = q.PoId, status = q.Status, requestType = q.RequestType,
            search = Like(q.Search), q.Offset, q.PageSize });
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) {from} WHERE {where}", p);
        var order = q.Sort is null || !Sorts.ContainsKey(q.Sort) ? "r.CreatedAt DESC" : q.ResolveSort(Sorts, "r.Id");
        var items = await QueryAsync<SupplierRequestListItem>($"""
            SELECT r.Id, r.RequestNo, r.RequestType, r.PoId, po.PoNo, r.ProjectId, p.ProjectCode, p.ProjectName, r.PartnerId, pt.PartnerName, r.RequestDate,
                   r.GrossAmount, r.AdvanceRecovery, r.NetAmount, r.Status, r.CreatedAt, cb.FullName AS CreatedByName
            {from} WHERE {where} ORDER BY {order}, r.Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<SupplierRequestListItem>(items.ToList(), q.Page, q.PageSize, total);
    }

    public Task<SupplierRequestHeadRow?> HeadAsync(long tenantId, long id, bool forUpdate = false) =>
        FirstAsync<SupplierRequestHeadRow?>($"""
            SELECT r.Id, r.CompanyId, r.RequestNo, r.RequestType, r.PoId, po.PoNo, r.ProjectId, r.PartnerId, r.ContractId, r.DueDate, r.GrossAmount, r.AdvanceRecovery,
                   r.Status, r.CreatedBy
            FROM fin.SupplierPaymentRequest r {(forUpdate ? "WITH (UPDLOCK, ROWLOCK)" : "")} JOIN pur.PurchaseOrder po ON po.Id = r.PoId
            WHERE r.TenantId = @tenantId AND r.Id = @id AND r.IsDeleted = 0
            """, new { tenantId, id });

    public async Task<SupplierRequestDetail?> GetAsync(long tenantId, long id)
    {
        using var g = await MultiAsync($"""
            SELECT r.Id, r.RequestNo, r.RequestType, r.PoId, po.PoNo, po.Status AS PoStatus, r.ProjectId, p.ProjectCode, p.ProjectName, r.PartnerId, pt.PartnerName,
                   r.ContractId, ct.ContractNo, r.RequestDate, r.DueDate, r.Description, r.GrossAmount, r.AdvanceRecovery, r.NetAmount, r.OrderedValue, r.ReceivedValue,
                   r.DiscountValue, r.InvoicedValue, r.AdvancePaid, r.PaidValue, r.Status, r.WorkflowInstanceId, r.PayableId, py.PayableNo, r.ApprovedAt, r.CancelReason,
                   {RowVersionB64("r.RowVersion")} AS RowVersion, r.CreatedAt, r.CreatedBy, cb.FullName AS CreatedByName
            FROM fin.SupplierPaymentRequest r JOIN prj.Project p ON p.Id = r.ProjectId JOIN pur.PurchaseOrder po ON po.Id = r.PoId
            JOIN core.Partner pt ON pt.Id = r.PartnerId LEFT JOIN ctr.Contract ct ON ct.Id = r.ContractId LEFT JOIN fin.Payable py ON py.Id = r.PayableId
            LEFT JOIN core.AppUser cb ON cb.Id = r.CreatedBy
            WHERE r.TenantId = @tenantId AND r.Id = @id AND r.IsDeleted = 0;

            SELECT it.Id, it.PayableId, x.PayableNo, {InvoiceLabel} AS InvoiceNo, x.DueDate, x.Amount AS PayableAmount, x.PaidAmount AS PayablePaid, it.Amount, it.Recovery
            FROM fin.SupplierPaymentRequestItem it JOIN fin.Payable x ON x.Id = it.PayableId LEFT JOIN fin.ApInvoice i ON i.Id = x.ApInvoiceId
            WHERE it.RequestId = @id ORDER BY x.DueDate, x.Id;
            """, new { tenantId, id });
        var head = await g.ReadFirstOrDefaultAsync<SupplierRequestDetail>();
        if (head is null) return null;
        return head with { Items = (await g.ReadAsync<SupplierRequestItemDto>()).ToList() };
    }

    private const string InvoiceLabel = "CASE WHEN i.InvoiceSeries IS NULL THEN i.InvoiceNo ELSE i.InvoiceSeries + N'/' + i.InvoiceNo END";

    public async Task<IReadOnlyList<SupplierRequestItemRow>> ItemsAsync(long requestId) =>
        (await QueryAsync<SupplierRequestItemRow>("SELECT Id, PayableId, Amount, Recovery FROM fin.SupplierPaymentRequestItem WHERE RequestId = @requestId ORDER BY Id",
            new { requestId })).ToList();

    public Task<PoPaymentPosition?> PositionAsync(long tenantId, long poId, long? excludeRequestId, bool forUpdate = false) =>
        FirstAsync<PoPaymentPosition?>($"""
            SELECT po.Id AS PoId, po.PoNo, po.Status AS PoStatus, po.CompanyId, po.ProjectId, po.SupplierPartnerId AS PartnerId, pt.PartnerName, po.ContractId,
                   ct.ContractNo, po.SubtotalAmount AS OrderedSubtotal, po.TotalAmount AS OrderedTotal,
                   {PoMoneySql.ReceivedSubtotal} AS ReceivedSubtotal,
                   {PoMoneySql.DiscountValue} AS DiscountValue,
                   {PoMoneySql.InvoicedSubtotal} AS InvoicedSubtotal,
                   ISNULL((SELECT SUM(i.TotalAmount) FROM fin.ApInvoice i WHERE i.PoId = po.Id AND i.IsDeleted = 0 AND i.Status = N'POSTED'), 0) AS InvoicedTotal,
                   ISNULL((SELECT SUM(r.GrossAmount) FROM fin.SupplierPaymentRequest r WHERE r.PoId = po.Id AND r.IsDeleted = 0 AND r.RequestType = N'ADVANCE'
                           AND (r.Status IN ({Live}) OR (r.Status = N'APPROVED' AND NOT EXISTS (SELECT 1 FROM fin.Payable x WHERE x.Id = r.PayableId AND x.Status = N'CANCELLED')))
                           AND (@excludeRequestId IS NULL OR r.Id <> @excludeRequestId)), 0) AS AdvanceRequested,
                   ISNULL((SELECT SUM(x.PaidAmount) FROM fin.Payable x JOIN fin.SupplierPaymentRequest r ON r.Id = x.SupplierPaymentRequestId
                           WHERE r.PoId = po.Id AND x.IsDeleted = 0 AND x.Status <> N'CANCELLED'), 0) AS AdvancePaid,
                   ISNULL((SELECT SUM(x.Amount - x.PaidAmount) FROM fin.Payable x JOIN fin.SupplierPaymentRequest r ON r.Id = x.SupplierPaymentRequestId
                           WHERE r.PoId = po.Id AND x.IsDeleted = 0 AND x.Status <> N'CANCELLED'), 0) AS AdvanceUnpaid,
                   ISNULL((SELECT SUM(r.AdvanceRecovery) FROM fin.SupplierPaymentRequest r WHERE r.PoId = po.Id AND r.IsDeleted = 0 AND r.Status = N'APPROVED'), 0)
                       AS AdvanceRecovered,
                   ISNULL((SELECT SUM(r.AdvanceRecovery) FROM fin.SupplierPaymentRequest r WHERE r.PoId = po.Id AND r.IsDeleted = 0 AND r.Status IN ({Live})
                           AND (@excludeRequestId IS NULL OR r.Id <> @excludeRequestId)), 0) AS AdvanceRecoveryPending,
                   ISNULL((SELECT SUM(x.PaidAmount) FROM fin.Payable x JOIN fin.ApInvoice i ON i.Id = x.ApInvoiceId
                           WHERE i.PoId = po.Id AND x.IsDeleted = 0 AND x.Status <> N'CANCELLED'), 0) AS InvoicePaid,
                   ISNULL((SELECT SUM(x.Amount - x.PaidAmount) FROM fin.Payable x JOIN fin.ApInvoice i ON i.Id = x.ApInvoiceId
                           WHERE i.PoId = po.Id AND x.IsDeleted = 0 AND x.Status <> N'CANCELLED'), 0) AS InvoiceOpen,
                   CAST(CASE WHEN EXISTS (SELECT 1 FROM fin.SupplierPaymentRequest r WHERE r.PoId = po.Id AND r.IsDeleted = 0 AND r.RequestType = N'SETTLEMENT'
                           AND r.Status = N'APPROVED') THEN 1 ELSE 0 END AS bit) AS Settled,
                   {PoMoneySql.OpenDiscrepancies} AS OpenDiscrepancies,
                   (SELECT COUNT(*) FROM fin.SupplierPaymentRequest r WHERE r.PoId = po.Id AND r.IsDeleted = 0 AND r.Status IN ({Live})
                           AND (@excludeRequestId IS NULL OR r.Id <> @excludeRequestId)) AS LiveRequests,
                   CAST({PoMoneySql.AcceptedSubtotal} AS decimal(19,4)) AS AcceptedSubtotal,
                   ISNULL((SELECT SUM(x.ScheduledAmount) FROM fin.Payable x JOIN fin.ApInvoice i ON i.Id = x.ApInvoiceId
                           WHERE i.PoId = po.Id AND x.IsDeleted = 0 AND x.Status <> N'CANCELLED'), 0) AS InvoiceScheduled,
                   CAST({PoMoneySql.DirectSubtotal} AS decimal(19,4)) AS DirectSubtotal,
                   CAST({PoMoneySql.DirectConfirmedSubtotal} AS decimal(19,4)) AS DirectConfirmedSubtotal
            FROM pur.PurchaseOrder po {(forUpdate ? "WITH (UPDLOCK, ROWLOCK)" : "")} JOIN core.Partner pt ON pt.Id = po.SupplierPartnerId
            LEFT JOIN ctr.Contract ct ON ct.Id = po.ContractId
            WHERE po.TenantId = @tenantId AND po.Id = @poId AND po.IsDeleted = 0
            """, new { tenantId, poId, excludeRequestId });

    public async Task<IReadOnlyList<OpenInvoicePayable>> OpenPayablesAsync(long poId, long? excludeRequestId) =>
        (await QueryAsync<OpenInvoicePayable>($"""
            SELECT x.Id AS PayableId, x.PayableNo, {InvoiceLabel} AS InvoiceNo, x.DueDate, x.Amount, x.PaidAmount, x.ScheduledAmount,
                   x.Amount - x.PaidAmount - x.ScheduledAmount AS Unscheduled,
                   (SELECT TOP 1 r.RequestNo FROM fin.SupplierPaymentRequestItem it JOIN fin.SupplierPaymentRequest r ON r.Id = it.RequestId
                    WHERE it.PayableId = x.Id AND r.IsDeleted = 0 AND r.Status IN ({Live}) AND (@excludeRequestId IS NULL OR r.Id <> @excludeRequestId)) AS InRequestNo
            FROM fin.Payable x JOIN fin.ApInvoice i ON i.Id = x.ApInvoiceId
            WHERE i.PoId = @poId AND x.IsDeleted = 0 AND x.Status IN (N'OPEN', N'PARTIALLY_PAID')
            ORDER BY x.DueDate, x.Id
            """, new { poId, excludeRequestId })).ToList();

    public Task<long?> PoOfPayableAsync(long payableId) =>
        ScalarAsync<long?>("""
            SELECT i.PoId FROM fin.Payable x JOIN fin.ApInvoice i ON i.Id = x.ApInvoiceId
            WHERE x.Id = @payableId AND x.SourceType = N'AP_INVOICE' AND x.IsDeleted = 0 AND i.IsDeleted = 0
            """, new { payableId });

    /// <summary>W2-03: quantity of an order line (alias <c>l</c>) matched by posted supplier invoices.</summary>
    private const string MatchedQty = """
        SELECT ISNULL(SUM(m.Quantity), 0) AS Qty FROM fin.ApInvoiceLineMatch m JOIN fin.ApInvoiceLine il ON il.Id = m.InvoiceLineId
        JOIN fin.ApInvoice i ON i.Id = il.ApInvoiceId WHERE m.PoLineId = l.Id AND i.IsDeleted = 0 AND i.Status = N'POSTED'
        """;

    public async Task<IReadOnlyList<string>> UncoveredShortfallsAsync(long poId) =>
        (await QueryAsync<string>($"""
            SELECT m.MaterialName FROM pur.PurchaseOrderLine l JOIN mat.Material m ON m.Id = l.MaterialId
            CROSS APPLY ({MatchedQty}) mq
            CROSS APPLY (SELECT l.ReceivedQuantity - l.ReturnedQuantity + {PoMoneySql.DirectQty("l")} AS Qty) d
            WHERE l.PoId = @poId
              -- W2-03: quantities delivered straight to site (matched by posted invoices beyond the receipts; V119: confirmed by the site) count as delivered
              AND l.Quantity - CASE WHEN mq.Qty > d.Qty THEN mq.Qty ELSE d.Qty END
                  > ISNULL((SELECT SUM(dl.IssueQuantity) FROM inv.ReceiptDiscrepancyLine dl JOIN inv.ReceiptDiscrepancy d ON d.Id = dl.DiscrepancyId
                            WHERE dl.PoLineId = l.Id AND d.IsDeleted = 0 AND d.Status = N'RESOLVED' AND dl.Resolution = N'RETURN'), 0)
            ORDER BY l.[LineNo]
            """, new { poId })).ToList();

    public Task<long> InsertAsync(long tenantId, long companyId, string no, CleanSupplierRequest r, long userId) =>
        ScalarAsync<long>("""
            INSERT fin.SupplierPaymentRequest(TenantId, CompanyId, RequestNo, RequestType, PoId, ProjectId, PartnerId, ContractId, RequestDate, DueDate, Description,
                GrossAmount, AdvanceRecovery, OrderedValue, ReceivedValue, DiscountValue, InvoicedValue, AdvancePaid, PaidValue, Status, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @companyId, @no, @RequestType, @PoId, @ProjectId, @PartnerId, @ContractId, @RequestDate, @DueDate, @Description, @Gross, @Recovery,
                @OrderedValue, @ReceivedValue, @DiscountValue, @InvoicedValue, @AdvancePaid, @PaidValue, N'DRAFT', @userId)
            """, Params(r, new { tenantId, companyId, no, userId }));

    public async Task<bool> UpdateAsync(long id, CleanSupplierRequest r, byte[] rowVersion, long userId) =>
        await ExecAsync("""
            UPDATE fin.SupplierPaymentRequest SET RequestDate = @RequestDate, DueDate = @DueDate, Description = @Description, GrossAmount = @Gross,
                AdvanceRecovery = @Recovery, OrderedValue = @OrderedValue, ReceivedValue = @ReceivedValue, DiscountValue = @DiscountValue,
                InvoicedValue = @InvoicedValue, AdvancePaid = @AdvancePaid, PaidValue = @PaidValue, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id AND RowVersion = @rowVersion AND Status = N'DRAFT' AND IsDeleted = 0
            """, Params(r, new { id, rowVersion, userId })) == 1;

    public Task UpdateAmountsAsync(long id, CleanSupplierRequest r, long userId) =>
        ExecAsync("""
            UPDATE fin.SupplierPaymentRequest SET GrossAmount = @Gross, AdvanceRecovery = @Recovery, OrderedValue = @OrderedValue, ReceivedValue = @ReceivedValue,
                DiscountValue = @DiscountValue, InvoicedValue = @InvoicedValue, AdvancePaid = @AdvancePaid, PaidValue = @PaidValue,
                UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id
            """, Params(r, new { id, userId }));

    private static Dapper.DynamicParameters Params(CleanSupplierRequest r, object extra)
    {
        var p = new Dapper.DynamicParameters(extra);
        p.Add("RequestType", r.RequestType); p.Add("PoId", r.PoId); p.Add("ProjectId", r.ProjectId); p.Add("PartnerId", r.PartnerId);
        p.Add("ContractId", r.ContractId); p.Add("RequestDate", r.RequestDate); p.Add("DueDate", r.DueDate); p.Add("Description", r.Description);
        p.Add("Gross", r.Gross); p.Add("Recovery", r.Recovery);
        p.Add("OrderedValue", r.Snapshot?.OrderedValue); p.Add("ReceivedValue", r.Snapshot?.ReceivedValue); p.Add("DiscountValue", r.Snapshot?.DiscountValue);
        p.Add("InvoicedValue", r.Snapshot?.InvoicedValue); p.Add("AdvancePaid", r.Snapshot?.AdvancePaid); p.Add("PaidValue", r.Snapshot?.PaidValue);
        return p;
    }

    public async Task ReplaceItemsAsync(long tenantId, long id, IReadOnlyList<CleanRequestItem> items, long userId)
    {
        await ExecAsync("DELETE FROM fin.SupplierPaymentRequestItem WHERE RequestId = @id", new { id });
        foreach (var it in items)
            await ExecAsync("""
                INSERT fin.SupplierPaymentRequestItem(TenantId, RequestId, PayableId, Amount, Recovery, CreatedBy)
                VALUES (@tenantId, @id, @PayableId, @Amount, @Recovery, @userId)
                """, new { tenantId, id, it.PayableId, it.Amount, it.Recovery, userId });
    }

    public async Task<bool> SetStatusAsync(long id, string from, string to, long userId, string? reason = null) =>
        await ExecAsync("""
            UPDATE fin.SupplierPaymentRequest SET Status = @to, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId,
                CancelReason = CASE WHEN @to = N'CANCELLED' THEN @reason ELSE CancelReason END
            WHERE Id = @id AND Status = @from AND IsDeleted = 0
            """, new { id, from, to, userId, reason }) == 1;

    public Task SetWorkflowAsync(long id, long instanceId, long userId) =>
        ExecAsync("""
            UPDATE fin.SupplierPaymentRequest SET WorkflowInstanceId = @instanceId, Status = N'PENDING_APPROVAL', UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id
            """, new { id, instanceId, userId });

    public Task SetApprovedAsync(long id, long? payableId, long userId) =>
        ExecAsync("""
            UPDATE fin.SupplierPaymentRequest SET Status = N'APPROVED', ApprovedAt = sysutcdatetime(), PayableId = @payableId, UpdatedAt = sysutcdatetime(),
                UpdatedBy = @userId
            WHERE Id = @id
            """, new { id, payableId, userId });

    public Task LinkAdvancePayableAsync(long payableId, long requestId) =>
        ExecAsync("UPDATE fin.Payable SET SupplierPaymentRequestId = @requestId WHERE Id = @payableId", new { payableId, requestId });

    /// <summary>
    /// V119: on hand of the material of an order line (alias <c>l</c>) in the warehouses that received the line, in the order's unit – the estimate of
    /// the line's goods still in stock (BAD-022, W2-03).
    /// </summary>
    private const string OnHandQty = """
        SELECT ISNULL(SUM(b.Quantity), 0) / ISNULL(NULLIF(l.BaseFactor, 0), 1) AS Qty FROM inv.StockBalance b
        WHERE b.MaterialId = l.MaterialId AND b.Quantity > 0
          AND b.WarehouseId IN (SELECT sd.WarehouseId FROM inv.StockDocumentLine sdl JOIN inv.StockDocument sd ON sd.Id = sdl.DocumentId
                                WHERE sdl.PoLineId = l.Id AND sd.DocType = N'RECEIPT' AND sd.Status = N'POSTED' AND sd.IsDeleted = 0)
        """;

    public async Task<IReadOnlyList<PoSettlementLine>> SettlementLinesAsync(long poId) =>
        (await QueryAsync<PoSettlementLine>($"""
            SELECT l.Id AS SourceLineId, l.[LineNo], l.CostCodeId, l.Description, l.Amount AS Committed,
                   CAST((l.ReceivedQuantity - l.ReturnedQuantity) * l.UnitPrice AS decimal(19,4)) AS ReceivedValue,
                   CAST(CASE WHEN mq.Qty > l.ReceivedQuantity - l.ReturnedQuantity + d.Qty THEN mq.Qty - (l.ReceivedQuantity - l.ReturnedQuantity + d.Qty) ELSE 0 END
                        * l.UnitPrice AS decimal(19,4)) AS DirectValue,
                   CAST(d.Qty * l.UnitPrice AS decimal(19,4)) AS DirectConfirmedValue,
                   l.ReceivedQuantity - l.ReturnedQuantity AS NetQuantity,
                   CAST(CASE WHEN st.Qty < l.ReceivedQuantity - l.ReturnedQuantity THEN st.Qty ELSE l.ReceivedQuantity - l.ReturnedQuantity END AS decimal(19,6))
                       AS StockQuantity,
                   l.MaterialId
            FROM pur.PurchaseOrderLine l CROSS APPLY ({MatchedQty}) mq CROSS APPLY (SELECT {PoMoneySql.DirectQty("l")} AS Qty) d
            CROSS APPLY ({OnHandQty}) st
            WHERE l.PoId = @poId
            UNION ALL
            SELECT -a.Id, 100000 + a.[LineNo], NULL, a.Description, a.Amount, CAST(0 AS decimal(19,4)), CAST(0 AS decimal(19,4)), CAST(0 AS decimal(19,4)),
                   CAST(0 AS decimal(19,6)), CAST(0 AS decimal(19,6)), CAST(NULL AS bigint)
            FROM pur.PurchaseOrderAdjustment a WHERE a.PoId = @poId AND a.Amount <> 0
            ORDER BY 2
            """, new { poId })).ToList();

    public Task<decimal> StockOnHandValueAsync(long poId) =>
        ScalarAsync<decimal>($"""
            SELECT ISNULL(SUM(CASE WHEN st.Qty < l.ReceivedQuantity - l.ReturnedQuantity THEN st.Qty ELSE l.ReceivedQuantity - l.ReturnedQuantity END
                              * l.UnitPrice), 0)
            FROM pur.PurchaseOrderLine l CROSS APPLY ({OnHandQty}) st
            WHERE l.PoId = @poId AND l.ReceivedQuantity - l.ReturnedQuantity > 0
            """, new { poId });

    public Task SetPoSettledSubtotalAsync(long poId, decimal settledSubtotal, long userId) =>
        ExecAsync("UPDATE pur.PurchaseOrder SET SettledSubtotal = @settledSubtotal, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @poId",
            new { poId, settledSubtotal, userId });

    public async Task<bool> ClosePoAsync(long poId, long userId) =>
        await ExecAsync("""
            UPDATE pur.PurchaseOrder SET Status = N'CLOSED', UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @poId AND Status IN (N'RECEIVED', N'PARTIALLY_RECEIVED', N'APPROVED', N'SENT') AND IsDeleted = 0
            """, new { poId, userId }) == 1;
}
