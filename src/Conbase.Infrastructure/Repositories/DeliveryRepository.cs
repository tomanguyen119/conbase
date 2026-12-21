using Conbase.Application.Abstractions;
using Conbase.Application.Purchasing;
using Conbase.Infrastructure.Data;
using Conbase.Shared;

namespace Conbase.Infrastructure.Repositories;

public sealed class DeliveryRepository(IDbSession db) : RepositoryBase(db), IDeliveryRepository
{
    private const string Open = "N'SCHEDULED', N'DELAYED', N'IN_TRANSIT'";

    private static string Select(string where) => $"""
        SELECT d.Id, d.PoId, po.PoNo, d.DeliveryNo, d.ExpectedDate, d.OriginalDate, d.ActualDate, d.Carrier, d.VehicleNo, d.Note, d.Status, d.DelayReason,
               d.CancelReason, d.DispatchedAt, db.FullName AS DispatchedByName, d.StockDocumentId, sd.DocNo AS StockDocNo, dr.Id AS DraftReceiptId,
               dr.DocNo AS DraftReceiptNo,
               CAST(CASE WHEN d.Status IN ({Open}) AND d.ExpectedDate < @today THEN 1 ELSE 0 END AS bit) AS IsOverdue,
               {RowVersionB64("d.RowVersion")} AS RowVersion, d.CreatedAt, cb.FullName AS CreatedByName, d.DirectToSite, d.ConfirmedAt,
               fb.FullName AS ConfirmedByName
        FROM pur.Delivery d JOIN pur.PurchaseOrder po ON po.Id = d.PoId
             LEFT JOIN core.AppUser db ON db.Id = d.DispatchedBy LEFT JOIN core.AppUser cb ON cb.Id = d.CreatedBy
             LEFT JOIN core.AppUser fb ON fb.Id = d.ConfirmedBy
             LEFT JOIN inv.StockDocument sd ON sd.Id = d.StockDocumentId
             OUTER APPLY (SELECT TOP 1 x.Id, x.DocNo FROM inv.StockDocument x
                          WHERE x.DeliveryId = d.Id AND x.Status = N'DRAFT' AND x.IsDeleted = 0 ORDER BY x.Id DESC) dr
        WHERE d.TenantId = @tenantId AND {where};

        SELECT dl.Id, dl.DeliveryId, dl.PoLineId, pl.[LineNo] AS PoLineNo, pl.MaterialId, m.MaterialCode, m.MaterialName, u.UomCode,
               pl.Quantity AS OrderedQuantity, pl.ReceivedQuantity - pl.ReturnedQuantity AS ReceivedQuantity, dl.PlannedQuantity, dl.Note,
               dl.DirectQuantity
        FROM pur.DeliveryLine dl JOIN pur.Delivery d ON d.Id = dl.DeliveryId JOIN pur.PurchaseOrder po ON po.Id = d.PoId
             JOIN pur.PurchaseOrderLine pl ON pl.Id = dl.PoLineId JOIN mat.Material m ON m.Id = pl.MaterialId JOIN mat.Uom u ON u.Id = pl.UomId
        WHERE d.TenantId = @tenantId AND {where}
        ORDER BY pl.[LineNo];
        """;

    private sealed record LineRow(long Id, long DeliveryId, long PoLineId, int PoLineNo, long MaterialId, string MaterialCode, string MaterialName, string UomCode,
        decimal OrderedQuantity, decimal ReceivedQuantity, decimal PlannedQuantity, string? Note, decimal? DirectQuantity);

    private async Task<List<DeliveryDto>> LoadAsync(string where, object p)
    {
        using var g = await MultiAsync(Select(where), p);
        var heads = (await g.ReadAsync<DeliveryDto>()).ToList();
        var lines = (await g.ReadAsync<LineRow>()).ToLookup(l => l.DeliveryId);
        return heads.Select(h => h with
        {
            Lines = lines[h.Id].Select(l => new DeliveryLineDto(l.Id, l.PoLineId, l.PoLineNo, l.MaterialId, l.MaterialCode, l.MaterialName, l.UomCode,
                l.OrderedQuantity, l.ReceivedQuantity, l.PlannedQuantity, l.Note, l.DirectQuantity)).ToList(),
        }).ToList();
    }

    public async Task<IReadOnlyList<DeliveryDto>> ListByPoAsync(long tenantId, long poId, DateOnly today) =>
        (await LoadAsync("d.PoId = @poId", new { tenantId, poId, today })).OrderBy(d => d.Id).ToList();

    public async Task<DeliveryDto?> GetAsync(long tenantId, long id, DateOnly today) =>
        (await LoadAsync("d.Id = @id", new { tenantId, id, today })).FirstOrDefault();

    public Task<DeliveryHeadRow?> HeadAsync(long tenantId, long companyId, long id, bool forUpdate = false) => FirstAsync<DeliveryHeadRow>($"""
        SELECT d.Id, d.PoId, d.DeliveryNo, d.ExpectedDate, d.OriginalDate, d.Status, d.StockDocumentId, d.CreatedBy
        FROM pur.Delivery d {(forUpdate ? "WITH (UPDLOCK, ROWLOCK)" : "")} JOIN pur.PurchaseOrder po ON po.Id = d.PoId
        WHERE d.Id = @id AND d.TenantId = @tenantId AND po.CompanyId = @companyId AND po.IsDeleted = 0
        """, new { id, tenantId, companyId });

    public async Task<IReadOnlyList<DeliveryPoLine>> PoLinesAsync(long poId, long? excludeDeliveryId, bool forUpdate = false) => (await QueryAsync<DeliveryPoLine>($"""
        SELECT pl.Id AS PoLineId, pl.[LineNo], m.MaterialCode, pl.Quantity, pl.ReceivedQuantity - pl.ReturnedQuantity AS NetReceived,
               ISNULL((SELECT SUM(dl.PlannedQuantity) FROM pur.DeliveryLine dl JOIN pur.Delivery d ON d.Id = dl.DeliveryId
                       WHERE dl.PoLineId = pl.Id AND d.Status IN ({Open}) AND (@excludeDeliveryId IS NULL OR d.Id <> @excludeDeliveryId)), 0) AS PlannedElsewhere,
               {PoMoneySql.DirectQty("pl")} AS DirectQuantity, pl.UnitPrice, pl.CostCodeId
        FROM pur.PurchaseOrderLine pl WITH ({(forUpdate ? "UPDLOCK, ROWLOCK, " : "")}FORCESEEK) JOIN mat.Material m ON m.Id = pl.MaterialId
        WHERE pl.PoId = @poId
        """, new { poId, excludeDeliveryId })).ToList();

    public async Task<string> NextNoAsync(long poId)
    {
        var n = await ScalarAsync<int>("SELECT COUNT(*) FROM pur.Delivery WITH (UPDLOCK, HOLDLOCK) WHERE PoId = @poId", new { poId });
        return $"GH-{n + 1:00}";
    }

    public Task<long> InsertAsync(long tenantId, long poId, string no, DeliveryInput i, long userId) => ScalarAsync<long>("""
        INSERT pur.Delivery(TenantId, PoId, DeliveryNo, ExpectedDate, OriginalDate, Carrier, VehicleNo, Note, Status, CreatedBy)
        OUTPUT INSERTED.Id
        VALUES (@tenantId, @poId, @no, @ExpectedDate, @ExpectedDate, @Carrier, @VehicleNo, @Note, N'SCHEDULED', @userId)
        """, new { tenantId, poId, no, i.ExpectedDate, Carrier = Trim(i.Carrier), VehicleNo = Trim(i.VehicleNo), Note = Trim(i.Note), userId });

    public async Task<bool> UpdateAsync(long id, DeliveryInput i, byte[] rowVersion, long userId) => await ExecAsync("""
        UPDATE pur.Delivery SET Carrier = @Carrier, VehicleNo = @VehicleNo, Note = @Note, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
        WHERE Id = @id AND RowVersion = @rowVersion AND Status IN (N'SCHEDULED', N'DELAYED')
        """, new { id, Carrier = Trim(i.Carrier), VehicleNo = Trim(i.VehicleNo), Note = Trim(i.Note), rowVersion, userId }) == 1;

    public async Task ReplaceLinesAsync(long tenantId, long deliveryId, IReadOnlyList<CleanDeliveryLine> lines, long userId)
    {
        await ExecAsync("DELETE pur.DeliveryLine WHERE DeliveryId = @deliveryId", new { deliveryId });
        foreach (var l in lines)
            await ExecAsync("""
                INSERT pur.DeliveryLine(TenantId, DeliveryId, PoLineId, PlannedQuantity, Note, CreatedBy)
                VALUES (@tenantId, @deliveryId, @PoLineId, @PlannedQuantity, @Note, @userId)
                """, new { tenantId, deliveryId, l.PoLineId, l.PlannedQuantity, l.Note, userId });
    }

    public async Task<bool> RescheduleAsync(long id, DateOnly date, string status, string reason, byte[] rowVersion, long userId) => await ExecAsync($"""
        UPDATE pur.Delivery SET ExpectedDate = @date, OriginalDate = COALESCE(OriginalDate, ExpectedDate, @date), Status = @status, DelayReason = @reason,
               UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
        WHERE Id = @id AND RowVersion = @rowVersion AND Status IN ({Open})
        """, new { id, date, status, reason, rowVersion, userId }) == 1;

    public async Task<bool> DispatchAsync(long id, string? carrier, string? vehicleNo, byte[] rowVersion, long userId) => await ExecAsync("""
        UPDATE pur.Delivery SET Status = N'IN_TRANSIT', Carrier = COALESCE(@carrier, Carrier), VehicleNo = COALESCE(@vehicleNo, VehicleNo),
               DispatchedAt = SYSUTCDATETIME(), DispatchedBy = @userId, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
        WHERE Id = @id AND RowVersion = @rowVersion AND Status IN (N'SCHEDULED', N'DELAYED')
        """, new { id, carrier, vehicleNo, rowVersion, userId }) == 1;

    public async Task<bool> CancelAsync(long id, string reason, long userId) => await ExecAsync($"""
        UPDATE pur.Delivery SET Status = N'CANCELLED', CancelReason = @reason, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
        WHERE Id = @id AND Status IN ({Open}) AND StockDocumentId IS NULL
        """, new { id, reason, userId }) == 1;

    public async Task<IReadOnlyList<CleanDeliveryLine>> LinesAsync(long deliveryId) => (await QueryAsync<CleanDeliveryLine>(
        "SELECT PoLineId, PlannedQuantity, Note FROM pur.DeliveryLine WHERE DeliveryId = @deliveryId", new { deliveryId })).ToList();

    public Task LinkReceiptAsync(long stockDocumentId, long deliveryId) =>
        ExecAsync("UPDATE inv.StockDocument SET DeliveryId = @deliveryId WHERE Id = @stockDocumentId", new { stockDocumentId, deliveryId });

    public Task<long?> CompleteByReceiptAsync(long stockDocumentId, DateOnly actualDate, long userId) => ScalarAsync<long?>($"""
        UPDATE d SET Status = N'DELIVERED', ActualDate = @actualDate, StockDocumentId = @stockDocumentId, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
        OUTPUT INSERTED.Id
        FROM pur.Delivery d JOIN inv.StockDocument sd ON sd.DeliveryId = d.Id
        WHERE sd.Id = @stockDocumentId AND d.Status IN ({Open})
        """, new { stockDocumentId, actualDate, userId });

    public Task<int> CloseFulfilledAsync(long poId, long userId) => ExecAsync($"""
        UPDATE d SET Status = N'CANCELLED', CancelReason = N'Tự đóng: các dòng của đợt đã được nhận đủ qua phiếu nhập khác.', UpdatedAt = SYSUTCDATETIME(),
               UpdatedBy = @userId
        FROM pur.Delivery d
        WHERE d.PoId = @poId AND d.Status IN ({Open}) AND d.StockDocumentId IS NULL
          AND NOT EXISTS (SELECT 1 FROM pur.DeliveryLine dl JOIN pur.PurchaseOrderLine pl ON pl.Id = dl.PoLineId
                          WHERE dl.DeliveryId = d.Id AND pl.Quantity > pl.ReceivedQuantity - pl.ReturnedQuantity + {PoMoneySql.DirectQty("pl")})
          AND NOT EXISTS (SELECT 1 FROM inv.StockDocument x WHERE x.DeliveryId = d.Id AND x.Status = N'DRAFT' AND x.IsDeleted = 0)
        """, new { poId, userId });

    public async Task<bool> ConfirmDirectAsync(long tenantId, long deliveryId, DateOnly date, string? note, IReadOnlyList<DirectDeliveryLineInput> lines, long userId)
    {
        // lines of the delivery not confirmed keep no direct quantity; confirmed lines missing from the plan are added (planned = confirmed)
        foreach (var l in lines)
            await ExecAsync("""
                UPDATE pur.DeliveryLine SET DirectQuantity = @Quantity
                WHERE DeliveryId = @deliveryId AND PoLineId = @PoLineId;
                IF @@ROWCOUNT = 0
                    INSERT pur.DeliveryLine(TenantId, DeliveryId, PoLineId, PlannedQuantity, DirectQuantity, CreatedBy)
                    VALUES (@tenantId, @deliveryId, @PoLineId, @Quantity, @Quantity, @userId);
                """, new { tenantId, deliveryId, l.PoLineId, l.Quantity, userId });
        return await ExecAsync($"""
            UPDATE pur.Delivery SET Status = N'DELIVERED', DirectToSite = 1, ConfirmedBy = @userId, ConfirmedAt = SYSUTCDATETIME(), ActualDate = @date,
                   Note = COALESCE(@note, Note), UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE Id = @deliveryId AND Status IN ({Open}) AND StockDocumentId IS NULL
            """, new { deliveryId, date, note, userId }) == 1;
    }

    public Task RefreshPoStatusAsync(long poId, long userId) => ExecAsync($"""
        UPDATE po SET Status = CASE WHEN x.OpenLines = 0 THEN N'RECEIVED' ELSE N'PARTIALLY_RECEIVED' END, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
        FROM pur.PurchaseOrder po
        CROSS APPLY (SELECT SUM(CASE WHEN pl.Quantity > pl.ReceivedQuantity - pl.ReturnedQuantity + dq.Qty THEN 1 ELSE 0 END) AS OpenLines
                     FROM pur.PurchaseOrderLine pl CROSS APPLY (SELECT {PoMoneySql.DirectQty("pl")} AS Qty) dq WHERE pl.PoId = po.Id) x
        WHERE po.Id = @poId AND po.Status IN (N'APPROVED', N'SENT', N'PARTIALLY_RECEIVED')
          AND po.Status <> CASE WHEN x.OpenLines = 0 THEN N'RECEIVED' ELSE N'PARTIALLY_RECEIVED' END
        """, new { poId, userId });

    /// <summary>Same visibility as the supplier's orders on the portal: sent to the partner (or later).</summary>
    private const string PortalPo = "po.TenantId = @tenantId AND po.SupplierPartnerId = @partnerId AND po.IsDeleted = 0 AND po.Status IN (N'SENT', N'PARTIALLY_RECEIVED', N'RECEIVED', N'CLOSED')";

    private sealed record PortalLineRow(long DeliveryId, int PoLineNo, string MaterialName, string UomCode, decimal PlannedQuantity, string? Note);

    public async Task<IReadOnlyList<PortalDeliveryDto>> PortalListAsync(long tenantId, long partnerId, long poId)
    {
        using var g = await MultiAsync($"""
            SELECT d.Id, d.DeliveryNo, d.ExpectedDate, d.OriginalDate, d.ActualDate, d.Carrier, d.VehicleNo, d.Note, d.Status, d.DelayReason, d.CancelReason,
                   d.DispatchedAt, {RowVersionB64("d.RowVersion")} AS RowVersion
            FROM pur.Delivery d JOIN pur.PurchaseOrder po ON po.Id = d.PoId
            WHERE d.PoId = @poId AND {PortalPo}
            ORDER BY d.Id;

            SELECT dl.DeliveryId, pl.[LineNo] AS PoLineNo, m.MaterialName, u.UomCode, dl.PlannedQuantity, dl.Note
            FROM pur.DeliveryLine dl JOIN pur.Delivery d ON d.Id = dl.DeliveryId JOIN pur.PurchaseOrder po ON po.Id = d.PoId
                 JOIN pur.PurchaseOrderLine pl ON pl.Id = dl.PoLineId JOIN mat.Material m ON m.Id = pl.MaterialId JOIN mat.Uom u ON u.Id = pl.UomId
            WHERE d.PoId = @poId AND {PortalPo}
            ORDER BY pl.[LineNo];
            """, new { tenantId, partnerId, poId });
        var heads = (await g.ReadAsync<PortalDeliveryDto>()).ToList();
        var lines = (await g.ReadAsync<PortalLineRow>()).ToLookup(l => l.DeliveryId);
        return heads.Select(h => h with
        {
            Lines = lines[h.Id].Select(l => new PortalDeliveryLine(l.PoLineNo, l.MaterialName, l.UomCode, l.PlannedQuantity, l.Note)).ToList(),
        }).ToList();
    }

    public Task<DeliveryHeadRow?> PortalHeadAsync(long tenantId, long partnerId, long id) => FirstAsync<DeliveryHeadRow>($"""
        SELECT d.Id, d.PoId, d.DeliveryNo, d.ExpectedDate, d.OriginalDate, d.Status, d.StockDocumentId, d.CreatedBy
        FROM pur.Delivery d JOIN pur.PurchaseOrder po ON po.Id = d.PoId
        WHERE d.Id = @id AND d.TenantId = @tenantId AND {PortalPo}
        """, new { id, tenantId, partnerId });

    private static string? Trim(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
