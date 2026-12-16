using Conbase.Application.Carbon;

namespace Conbase.Application.Materials;

public interface IUomConversionReader
{
    Task<(string From, string To)?> UomCodesAsync(long fromUomId, long toUomId);
    /// <summary>A system unit or one of the tenant's.</summary>
    Task<bool> UomUsableAsync(long tenantId, long id);
    /// <summary>The tenant's conversions that apply to the material: its own rows and the tenant-wide ones (MaterialId null).</summary>
    Task<IReadOnlyList<UomConversionRow>> MaterialConversionsAsync(long tenantId, long materialId);
}

/// <summary>
/// One resolver for every place that turns a quantity in one unit into another (purchase orders, stock receipts, carbon): the exact metric pairs
/// (t↔kg, m³↔l, MWh↔kWh), then the material's own declared conversion, then the tenant-wide one, either direction.
/// </summary>
public sealed class UomConverter(IUomConversionReader repo)
{
    public Task<bool> UsableAsync(long tenantId, long uomId) => repo.UomUsableAsync(tenantId, uomId);

    /// <summary>How many <paramref name="toUomId"/> make one <paramref name="fromUomId"/> of the material, or null when nothing is declared.</summary>
    public async Task<decimal?> FactorAsync(long tenantId, long materialId, long fromUomId, long toUomId)
    {
        if (fromUomId == toUomId) return 1m;
        if (await repo.UomCodesAsync(fromUomId, toUomId) is not { } codes) return null;
        var k = CarbonEngine.Conversion(codes.From, codes.To, materialId, await repo.MaterialConversionsAsync(tenantId, materialId));
        return k is > 0 ? Math.Round(k.Value, 10, MidpointRounding.AwayFromZero) : null;
    }
}
