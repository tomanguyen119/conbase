using Conbase.Application.Abstractions;
using Conbase.Application.Estimates;
using Conbase.Infrastructure.Data;

namespace Conbase.Infrastructure.Repositories;

/// <summary>V080 QS review: lines with their norm book and takeoff totals, analysis components with their price book (read only, by BOQ id).</summary>
public sealed class EstimateQsRepository(IDbSession db) : RepositoryBase(db), IEstimateQsRepository
{
    public async Task<IReadOnlyList<QsLine>> LinesAsync(long boqId) =>
        (await QueryAsync<QsLine>("""
            SELECT i.Id, i.ItemNo, i.ItemType, i.Description, i.WorkCode, u.UomCode, i.QuantitySource, i.Quantity, i.UnitPrice, i.PriceSource, i.NormId,
                   n.NormCode, ns.SetCode AS NormSetCode, ns.Status AS NormSetStatus, CAST(ns.EffectiveTo AS datetime2) AS NormSetEffectiveTo,
                   CAST(ld.EffectiveTo AS datetime2) AS NormLegalEffectiveTo, i.MaterialCost, i.LaborCost, i.EquipmentCost,
                   COALESCE(tk.Cnt, 0) AS TakeoffCount, tk.Total AS TakeoffTotal
            FROM est.BoqItem i
            LEFT JOIN mat.Uom u ON u.Id = i.UomId
            LEFT JOIN est.Norm n ON n.Id = i.NormId
            LEFT JOIN est.NormSet ns ON ns.Id = n.NormSetId
            LEFT JOIN est.LegalDocument ld ON ld.Id = ns.LegalDocumentId
            LEFT JOIN (SELECT t.BoqItemId, COUNT(*) AS Cnt, SUM(CASE WHEN t.IsDeduction = 1 THEN -t.Result ELSE t.Result END) AS Total
                       FROM est.TakeoffLine t JOIN est.BoqItem ti ON ti.Id = t.BoqItemId WHERE ti.BoqId = @boqId GROUP BY t.BoqItemId) tk ON tk.BoqItemId = i.Id
            WHERE i.BoqId = @boqId
            ORDER BY i.SortOrder, i.ItemNo, i.Id
            """, new { boqId })).ToList();

    public async Task<IReadOnlyList<QsComponent>> ComponentsAsync(long boqId) =>
        (await QueryAsync<QsComponent>("""
            SELECT r.BoqItemId, r.ComponentType, r.ResourceCode, r.ResourceName, r.UomText, r.NormConsumption, r.Consumption, r.UnitPrice, r.PriceMode,
                   r.PriceSetCode, ps.Status AS PriceSetStatus, CAST(ps.PeriodTo AS datetime2) AS PriceSetPeriodTo,
                   CAST(ld.EffectiveTo AS datetime2) AS PriceLegalEffectiveTo, r.ManualReason, r.AdjustReason
            FROM est.BoqItemResource r
            JOIN est.BoqItem i ON i.Id = r.BoqItemId
            LEFT JOIN est.PriceSet ps ON ps.Id = r.PriceSetId
            LEFT JOIN est.LegalDocument ld ON ld.Id = ps.LegalDocumentId
            WHERE i.BoqId = @boqId
            ORDER BY r.BoqItemId, r.SortOrder, r.Id
            """, new { boqId })).ToList();
}
