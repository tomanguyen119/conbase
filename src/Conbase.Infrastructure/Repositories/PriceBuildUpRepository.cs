using Conbase.Application.Abstractions;
using Conbase.Application.Estimates;
using Conbase.Infrastructure.Data;

namespace Conbase.Infrastructure.Repositories;

/// <summary>Price build-ups of machine shifts / labour days in a price book (V115).</summary>
public sealed class PriceBuildUpRepository(IDbSession db) : RepositoryBase(db), IPriceBuildUpRepository
{
    public async Task<IReadOnlyList<PriceBuildUpDto>> ListAsync(long priceSetId) =>
        (await QueryAsync<PriceBuildUpDto>("""
            SELECT b.Id, b.PriceSetId, b.ResourceId, r.ResourceCode, r.ResourceName, r.ResourceType, r.UomText, b.Kind, b.OriginalPrice, b.SalvageValue,
                   b.DepreciationPct, b.RepairPct, b.OtherPct, b.ShiftsPerYear, b.FuelAuxCoef, r.FuelResourceId, f.ResourceCode AS FuelCode, r.FuelPerShift,
                   b.BaseWage, b.GradeCoef, b.AllowancePct, b.AllowanceAmount, b.WorkingDays, b.DepreciationCost, b.RepairCost, b.FuelCost, b.OperatorCost,
                   b.OtherCost, b.UnitPrice, rp.UnitPrice AS CurrentPrice, b.LegalDocumentId, b.Note, b.ComputedAt
            FROM est.ResourcePriceBuildUp b
            JOIN est.Resource r ON r.Id = b.ResourceId
            LEFT JOIN est.Resource f ON f.Id = r.FuelResourceId
            LEFT JOIN est.ResourcePrice rp ON rp.PriceSetId = b.PriceSetId AND rp.ResourceId = b.ResourceId
            WHERE b.PriceSetId = @priceSetId
            ORDER BY r.ResourceCode
            """, new { priceSetId })).ToList();

    public async Task<IReadOnlyList<BuildUpCrewDto>> CrewAsync(long priceSetId) =>
        (await QueryAsync<BuildUpCrewDto>("""
            SELECT c.BuildUpId, c.LaborResourceId, r.ResourceCode, r.ResourceName, c.Quantity
            FROM est.ResourcePriceBuildUpCrew c JOIN est.ResourcePriceBuildUp b ON b.Id = c.BuildUpId JOIN est.Resource r ON r.Id = c.LaborResourceId
            WHERE b.PriceSetId = @priceSetId ORDER BY c.BuildUpId, c.SortOrder, c.Id
            """, new { priceSetId })).ToList();

    public async Task<IReadOnlyList<BuildUpResource>> ResourcesAsync(long tenantId, IReadOnlyCollection<long> ids) =>
        ids.Count == 0 ? [] : (await QueryAsync<BuildUpResource>($"""
            SELECT r.Id, r.ResourceCode, r.ResourceName, r.ResourceType, r.FuelResourceId, f.ResourceName AS FuelName, r.FuelPerShift
            FROM est.Resource r LEFT JOIN est.Resource f ON f.Id = r.FuelResourceId
            WHERE r.TenantId = @tenantId AND r.Id IN (SELECT CAST(j.value AS bigint) FROM {SqlCompat.OpenJson("@ids")} j)
            """, new { tenantId, ids = SqlCompat.ToJson(ids.Distinct()) })).ToList();

    public async Task<IReadOnlyDictionary<long, decimal>> PricesAsync(long priceSetId, IReadOnlyCollection<long> resourceIds) =>
        resourceIds.Count == 0 ? new Dictionary<long, decimal>() : (await QueryAsync<(long ResourceId, decimal UnitPrice)>($"""
            SELECT rp.ResourceId, rp.UnitPrice FROM est.ResourcePrice rp
            WHERE rp.PriceSetId = @priceSetId AND rp.ResourceId IN (SELECT CAST(j.value AS bigint) FROM {SqlCompat.OpenJson("@ids")} j)
            """, new { priceSetId, ids = SqlCompat.ToJson(resourceIds.Distinct()) })).ToDictionary(x => x.ResourceId, x => x.UnitPrice);

    public async Task<long> UpsertAsync(long tenantId, long priceSetId, long resourceId, PriceBuildUpInput i, BuildUpParts parts, long userId)
    {
        var p = new
        {
            tenantId, priceSetId, resourceId, i.Kind, i.OriginalPrice, i.SalvageValue, i.DepreciationPct, i.RepairPct, i.OtherPct, i.ShiftsPerYear, i.FuelAuxCoef,
            i.BaseWage, i.GradeCoef, i.AllowancePct, i.AllowanceAmount, i.WorkingDays, dep = parts.Depreciation, rep = parts.Repair, fuel = parts.Fuel,
            op = parts.Operator, oth = parts.Other, parts.UnitPrice, i.LegalDocumentId, i.Note, userId,
        };
        var id = await FirstAsync<long?>("SELECT Id FROM est.ResourcePriceBuildUp WITH (UPDLOCK, HOLDLOCK) WHERE PriceSetId = @priceSetId AND ResourceId = @resourceId",
            new { priceSetId, resourceId });
        if (id is { } existing)
            await ExecAsync("""
                UPDATE est.ResourcePriceBuildUp SET Kind = @Kind, OriginalPrice = @OriginalPrice, SalvageValue = @SalvageValue, DepreciationPct = @DepreciationPct,
                    RepairPct = @RepairPct, OtherPct = @OtherPct, ShiftsPerYear = @ShiftsPerYear, FuelAuxCoef = @FuelAuxCoef, BaseWage = @BaseWage,
                    GradeCoef = @GradeCoef, AllowancePct = @AllowancePct, AllowanceAmount = @AllowanceAmount, WorkingDays = @WorkingDays,
                    DepreciationCost = @dep, RepairCost = @rep, FuelCost = @fuel, OperatorCost = @op, OtherCost = @oth, UnitPrice = @UnitPrice,
                    LegalDocumentId = @LegalDocumentId, Note = @Note, ComputedAt = sysutcdatetime(), UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
                WHERE Id = @id
                """, WithId(p, existing));
        else
            id = await ScalarAsync<long>("""
                INSERT est.ResourcePriceBuildUp (TenantId, PriceSetId, ResourceId, Kind, OriginalPrice, SalvageValue, DepreciationPct, RepairPct, OtherPct,
                    ShiftsPerYear, FuelAuxCoef, BaseWage, GradeCoef, AllowancePct, AllowanceAmount, WorkingDays, DepreciationCost, RepairCost, FuelCost,
                    OperatorCost, OtherCost, UnitPrice, LegalDocumentId, Note, CreatedBy)
                OUTPUT inserted.Id
                VALUES (@tenantId, @priceSetId, @resourceId, @Kind, @OriginalPrice, @SalvageValue, @DepreciationPct, @RepairPct, @OtherPct, @ShiftsPerYear,
                    @FuelAuxCoef, @BaseWage, @GradeCoef, @AllowancePct, @AllowanceAmount, @WorkingDays, @dep, @rep, @fuel, @op, @oth, @UnitPrice,
                    @LegalDocumentId, @Note, @userId)
                """, p);
        await ExecAsync("DELETE FROM est.ResourcePriceBuildUpCrew WHERE BuildUpId = @id", new { id });
        var crew = i.Crew ?? [];
        if (crew.Count > 0)
            await ExecAsync($"""
                INSERT est.ResourcePriceBuildUpCrew (BuildUpId, LaborResourceId, Quantity, SortOrder)
                SELECT @id, j.r, j.q, j.o FROM {SqlCompat.OpenJson("@payload", "r bigint '$.r', q decimal(9,4) '$.q', o int '$.o'")} j
                """, new { id, payload = SqlCompat.ToJson(crew.Select((c, k) => new { r = c.LaborResourceId, q = c.Quantity, o = (k + 1) * 10 })) });
        return id!.Value;
    }

    private static Dapper.DynamicParameters WithId(object values, long id)
    {
        var d = new Dapper.DynamicParameters(values);
        d.Add("id", id);
        return d;
    }

    public Task UpdateComputedAsync(long buildUpId, BuildUpParts parts, long userId) =>
        ExecAsync("""
            UPDATE est.ResourcePriceBuildUp SET DepreciationCost = @dep, RepairCost = @rep, FuelCost = @fuel, OperatorCost = @op, OtherCost = @oth,
                UnitPrice = @UnitPrice, ComputedAt = sysutcdatetime(), UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @buildUpId
            """, new { buildUpId, dep = parts.Depreciation, rep = parts.Repair, fuel = parts.Fuel, op = parts.Operator, oth = parts.Other, parts.UnitPrice, userId });

    public Task UpsertPriceAsync(long priceSetId, long resourceId, decimal unitPrice, string note, long userId) =>
        ExecAsync("""
            IF EXISTS (SELECT 1 FROM est.ResourcePrice WITH (UPDLOCK, HOLDLOCK) WHERE PriceSetId = @priceSetId AND ResourceId = @resourceId)
                UPDATE est.ResourcePrice SET UnitPrice = @unitPrice, Note = @note, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
                WHERE PriceSetId = @priceSetId AND ResourceId = @resourceId;
            ELSE
                INSERT est.ResourcePrice (PriceSetId, ResourceId, UnitPrice, Note, UpdatedBy) VALUES (@priceSetId, @resourceId, @unitPrice, @note, @userId);
            """, new { priceSetId, resourceId, unitPrice, note, userId });

    public async Task<bool> DeleteAsync(long priceSetId, long resourceId) =>
        await ExecAsync("""
            DELETE c FROM est.ResourcePriceBuildUpCrew c JOIN est.ResourcePriceBuildUp b ON b.Id = c.BuildUpId
            WHERE b.PriceSetId = @priceSetId AND b.ResourceId = @resourceId;
            DELETE FROM est.ResourcePriceBuildUp WHERE PriceSetId = @priceSetId AND ResourceId = @resourceId;
            """, new { priceSetId, resourceId }) > 0;

    public async Task<bool> LegalExistsAsync(long tenantId, long legalId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM est.LegalDocument WHERE TenantId = @tenantId AND Id = @legalId AND IsDeleted = 0", new { tenantId, legalId }) > 0;
}
