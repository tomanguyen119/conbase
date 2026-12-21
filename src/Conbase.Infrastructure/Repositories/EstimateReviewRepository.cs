using Conbase.Application.Abstractions;
using Conbase.Application.Estimates;
using Conbase.Infrastructure.Data;

namespace Conbase.Infrastructure.Repositories;

/// <summary>V080 review of estimate dossier versions: submission, approval with the content fingerprint, back to draft. Filtered by tenant / BOQ id.</summary>
public sealed class EstimateReviewRepository(IDbSession db) : RepositoryBase(db), IEstimateReviewRepository
{
    /// <summary>
    /// The fingerprint expression: lines, unit price analysis and quantity takeoff in id order, as JSON (null values included), hashed with SHA-256.
    /// Used at approval and on every read – both sides are computed by the same expression in the same database.
    /// </summary>
    private const string Fingerprint = """
        HASHBYTES('SHA2_256', CONCAT(
            (SELECT i.Id, i.ParentItemId, i.ItemNo, i.ItemType, i.Description, i.Specification, i.UomId, i.Quantity, i.UnitPrice, i.Amount, i.WorkCode,
                    i.QuantitySource, i.PriceSource, i.NormId, i.MaterialCost, i.LaborCost, i.EquipmentCost, i.CoefMaterial, i.CoefLabor, i.CoefEquipment,
                    i.MaterialId, i.CostCodeId, i.WbsItemId
             FROM est.BoqItem i WITH (FORCESEEK) WHERE i.BoqId = @boqId ORDER BY i.Id FOR JSON PATH, INCLUDE_NULL_VALUES),
            N'|',
            (SELECT r.BoqItemId, r.ResourceId, r.ComponentType, r.NormConsumption, r.Consumption, r.UnitPrice, r.PriceMode, r.PriceSetId
             FROM est.BoqItemResource r JOIN est.BoqItem i WITH (FORCESEEK) ON i.Id = r.BoqItemId WHERE i.BoqId = @boqId ORDER BY r.Id FOR JSON PATH, INCLUDE_NULL_VALUES),
            N'|',
            (SELECT t.BoqItemId, t.Formula, t.D1, t.D2, t.D3, t.[Count], t.Result, t.IsDeduction
             FROM est.TakeoffLine t JOIN est.BoqItem i WITH (FORCESEEK) ON i.Id = t.BoqItemId WHERE i.BoqId = @boqId ORDER BY t.Id FOR JSON PATH, INCLUDE_NULL_VALUES),
            (SELECT N'|' + (SELECT r.Id, r.WastagePct
             FROM est.BoqItemResource r JOIN est.BoqItem i WITH (FORCESEEK) ON i.Id = r.BoqItemId WHERE i.BoqId = @boqId AND r.WastagePct IS NOT NULL ORDER BY r.Id
             FOR JSON PATH))))
        """;

    public Task<ReviewHead?> HeadAsync(long tenantId, long boqId) =>
        FirstAsync<ReviewHead?>("""
            SELECT b.Id, b.BoqNo, b.BoqName, b.VersionNo, b.Status, b.IsLocked, b.CreatedBy, b.ProjectId, b.TenderPackageId, b.EstimateFileId, b.VariantCode,
                   b.TotalAmount, b.ReviewInstanceId, b.ReviewSubmittedBy AS SubmittedBy, su.FullName AS SubmittedByName, b.ReviewSubmittedAt AS SubmittedAt,
                   b.ReviewApprovedBy AS ApprovedBy, au.FullName AS ApprovedByName, b.ReviewApprovedAt AS ApprovedAt, b.ReviewApprovedTotal AS ApprovedTotal,
                   b.ReviewApprovedHash AS ApprovedHash,
                   CAST(CASE WHEN EXISTS (SELECT 1 FROM est.BoqItem i WHERE i.BoqId = b.Id AND i.ItemType <> N'SECTION') THEN 1 ELSE 0 END AS bit) AS HasLines
            FROM est.Boq b
            LEFT JOIN core.AppUser su ON su.Id = b.ReviewSubmittedBy
            LEFT JOIN core.AppUser au ON au.Id = b.ReviewApprovedBy
            WHERE b.TenantId = @tenantId AND b.Id = @boqId AND b.IsDeleted = 0
            """, new { tenantId, boqId });

    public async Task SubmitAsync(long boqId, long instanceId, long userId) =>
        Ensure(await ExecAsync("""
            UPDATE est.Boq SET Status = N'PENDING_APPROVAL', ReviewInstanceId = @instanceId, ReviewSubmittedBy = @userId, ReviewSubmittedAt = sysutcdatetime(),
                   UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @boqId AND Status = N'DRAFT' AND IsLocked = 0
            """, new { boqId, instanceId, userId }));

    /// <summary>SQL Server 2014 (no FOR JSON): the same three row sets, hashed in C# – see <see cref="RepositoryBase.RowsSha256Async"/>.</summary>
    private static readonly string[] LegacyFingerprintQueries =
    [
        """
        SELECT i.Id, i.ParentItemId, i.ItemNo, i.ItemType, i.Description, i.Specification, i.UomId, i.Quantity, i.UnitPrice, i.Amount, i.WorkCode,
               i.QuantitySource, i.PriceSource, i.NormId, i.MaterialCost, i.LaborCost, i.EquipmentCost, i.CoefMaterial, i.CoefLabor, i.CoefEquipment,
               i.MaterialId, i.CostCodeId, i.WbsItemId
        FROM est.BoqItem i WITH (FORCESEEK) WHERE i.BoqId = @boqId ORDER BY i.Id
        """,
        """
        SELECT r.BoqItemId, r.ResourceId, r.ComponentType, r.NormConsumption, r.Consumption, r.UnitPrice, r.PriceMode, r.PriceSetId
        FROM est.BoqItemResource r JOIN est.BoqItem i WITH (FORCESEEK) ON i.Id = r.BoqItemId WHERE i.BoqId = @boqId ORDER BY r.Id
        """,
        """
        SELECT t.BoqItemId, t.Formula, t.D1, t.D2, t.D3, t.[Count], t.Result, t.IsDeduction
        FROM est.TakeoffLine t JOIN est.BoqItem i WITH (FORCESEEK) ON i.Id = t.BoqItemId WHERE i.BoqId = @boqId ORDER BY t.Id
        """,
    ];

    public async Task ApproveAsync(long boqId, long userId)
    {
        if (SqlCompat.Legacy)
        {
            var hash = await FingerprintAsync(boqId);
            Ensure(await ExecAsync("""
                UPDATE est.Boq SET Status = N'APPROVED', IsLocked = 1, ReviewApprovedBy = @userId, ReviewApprovedAt = sysutcdatetime(), ReviewApprovedTotal = TotalAmount,
                       ReviewApprovedHash = @hash, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
                WHERE Id = @boqId AND Status = N'PENDING_APPROVAL'
                """, new { boqId, userId, hash }));
            return;
        }
        Ensure(await ExecAsync($"""
            UPDATE est.Boq SET Status = N'APPROVED', IsLocked = 1, ReviewApprovedBy = @userId, ReviewApprovedAt = sysutcdatetime(), ReviewApprovedTotal = TotalAmount,
                   ReviewApprovedHash = {Fingerprint}, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @boqId AND Status = N'PENDING_APPROVAL'
            """, new { boqId, userId }));
    }

    public async Task BackToDraftAsync(long boqId, long userId) =>
        Ensure(await ExecAsync("""
            UPDATE est.Boq SET Status = N'DRAFT', UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @boqId AND Status = N'PENDING_APPROVAL'
            """, new { boqId, userId }));

    /// <summary>D4-01: the material wastage of the analysis is part of the fingerprint only when there is some – a BOQ approved before keeps its hash.</summary>
    private const string LegacyWastageQuery = """
        SELECT r.Id, r.WastagePct
        FROM est.BoqItemResource r JOIN est.BoqItem i WITH (FORCESEEK) ON i.Id = r.BoqItemId WHERE i.BoqId = @boqId AND r.WastagePct IS NOT NULL ORDER BY r.Id
        """;

    public async Task<byte[]> FingerprintAsync(long boqId) =>
        SqlCompat.Legacy ? await RowsSha256Async(new { boqId }, await ScalarAsync<int>("""
                SELECT CASE WHEN EXISTS (SELECT 1 FROM est.BoqItemResource r JOIN est.BoqItem i ON i.Id = r.BoqItemId
                                         WHERE i.BoqId = @boqId AND r.WastagePct IS NOT NULL) THEN 1 ELSE 0 END
                """, new { boqId }) == 1 ? [.. LegacyFingerprintQueries, LegacyWastageQuery] : LegacyFingerprintQueries)
                         : (await ScalarAsync<byte[]>($"SELECT {Fingerprint}", new { boqId }))!;

    private static void Ensure(int rows)
    {
        if (rows != 1) throw new Conbase.Shared.ConflictException("Phiên bản dự toán vừa được người khác thay đổi trạng thái – tải lại rồi thử lại.", "CONCURRENT_CHANGE");
    }
}
