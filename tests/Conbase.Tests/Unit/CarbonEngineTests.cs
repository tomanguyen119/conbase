using Conbase.Application.Carbon;
using Xunit;

namespace Conbase.Tests.Unit;

/// <summary>S7 calculation rules: a factor applies only to its own key and dates, units convert only exactly, and nothing missing becomes zero.</summary>
public class CarbonEngineTests
{
    private static readonly DateOnly D = new(2026, 6, 15);

    private static FactorKey F(long id, string type, string unit, decimal value, long? material = null, long? category = null, string? fuel = null,
        string? sub = null, DateOnly? from = null, DateOnly? to = null, string status = "ACTIVE") =>
        new(id, $"F{id}", type, material, category, fuel, sub, unit, value, from ?? new DateOnly(2020, 1, 1), to, status);

    private static ActivityCalc A(string type, decimal qty, string unit, long? material = null, long? category = null, string? fuel = null, string? sub = null,
        DateOnly? date = null) =>
        new(1, type, 3, date ?? D, qty, unit, material, category, fuel, sub, CarbonValues.Pending, null, null);

    [Fact]
    public void Missing_factor_is_reported_and_never_calculated_as_zero()
    {
        var r = CarbonEngine.Calculate(A(CarbonValues.Electricity, 1000, "KWH", sub: "GRID"), [], []);
        Assert.Equal(CarbonValues.MissingFactor, r.Status);
        Assert.Null(r.EmissionKg);
        Assert.Contains("không tính bằng 0", r.Note);
        // a factor of another key, a retired factor and one outside its validity do not apply either
        var others = new[]
        {
            F(1, CarbonValues.Electricity, "KWH", 0.7m, sub: "OTHER_GRID"),
            F(2, CarbonValues.Electricity, "KWH", 0.7m, sub: "GRID", status: "RETIRED"),
            F(3, CarbonValues.Electricity, "KWH", 0.7m, sub: "GRID", from: new DateOnly(2027, 1, 1)),
            F(4, CarbonValues.Electricity, "KWH", 0.7m, sub: "GRID", to: new DateOnly(2026, 1, 1)),
            F(5, CarbonValues.Water, "KWH", 0.7m, sub: "GRID"),
        };
        Assert.Equal(CarbonValues.MissingFactor, CarbonEngine.Calculate(A(CarbonValues.Electricity, 1000, "KWH", sub: "GRID"), others, []).Status);
    }

    [Fact]
    public void Emission_is_activity_times_factor_with_exact_unit_conversion()
    {
        var r = CarbonEngine.Calculate(A(CarbonValues.Electricity, 2500, "KWH", sub: "grid"), [F(1, CarbonValues.Electricity, "MWH", 680m, sub: "GRID")], []);
        Assert.Equal(CarbonValues.Calculated, r.Status);
        Assert.Equal(0.001m, r.ConversionFactor);
        Assert.Equal(1700m, r.EmissionKg);
        Assert.Contains("F1", r.Method);

        // a configured conversion of the material is used; an unknown pair is a unit mismatch, not a guess
        var conv = new[] { new UomConversionRow(7, "BAO", "KG", 50m) };
        var cement = CarbonEngine.Calculate(A(CarbonValues.Material, 10, "BAO", material: 7, category: 2), [F(9, CarbonValues.Material, "TAN", 900m, category: 2)], conv);
        Assert.Equal(CarbonValues.UnitMismatch, cement.Status); // BAO → KG known, KG → TAN would need two steps: refused
        var cementKg = CarbonEngine.Calculate(A(CarbonValues.Material, 10, "BAO", material: 7, category: 2), [F(9, CarbonValues.Material, "KG", 0.9m, category: 2)], conv);
        Assert.Equal((CarbonValues.Calculated, 450m), (cementKg.Status, cementKg.EmissionKg));
        var mismatch = CarbonEngine.Calculate(A(CarbonValues.Transport, 100, "KM", sub: "TRUCK"), [F(1, CarbonValues.Transport, "TKM", 0.1m, sub: "TRUCK")], []);
        Assert.Equal(CarbonValues.UnitMismatch, mismatch.Status);
        Assert.Null(mismatch.EmissionKg);
    }

    [Fact]
    public void Material_factor_beats_category_factor_and_latest_validity_wins()
    {
        var factors = new[]
        {
            F(1, CarbonValues.Material, "KG", 1.0m, category: 2),
            F(2, CarbonValues.Material, "KG", 2.0m, material: 7, from: new DateOnly(2024, 1, 1)),
            F(3, CarbonValues.Material, "KG", 3.0m, material: 7, from: new DateOnly(2026, 1, 1)),
        };
        Assert.Equal(3, CarbonEngine.FindFactor(A(CarbonValues.Material, 1, "KG", material: 7, category: 2), factors)!.Id);
        Assert.Equal(2, CarbonEngine.FindFactor(A(CarbonValues.Material, 1, "KG", material: 7, category: 2, date: new DateOnly(2025, 5, 1)), factors)!.Id);
        Assert.Equal(1, CarbonEngine.FindFactor(A(CarbonValues.Material, 1, "KG", material: 8, category: 2), factors)!.Id);
        // a return to stock carries a negative quantity and therefore a negative emission
        Assert.Equal(-60m, CarbonEngine.Calculate(A(CarbonValues.Material, -20, "KG", material: 7, category: 2), factors, []).EmissionKg);
    }

    [Fact]
    public void Fuel_without_fuel_type_or_for_an_electric_machine_is_missing_data()
    {
        var diesel = new[] { F(1, CarbonValues.Fuel, "L", 2.7m, fuel: "DIESEL") };
        Assert.Equal(CarbonValues.MissingData, CarbonEngine.Calculate(A(CarbonValues.Fuel, 100, "L"), diesel, []).Status);
        Assert.Equal(CarbonValues.MissingData, CarbonEngine.Calculate(A(CarbonValues.Fuel, 100, "L", fuel: "ELECTRIC"), diesel, []).Status);
        Assert.Equal(270m, CarbonEngine.Calculate(A(CarbonValues.Fuel, 100, "L", fuel: "DIESEL"), diesel, []).EmissionKg);
        Assert.Equal(270m, CarbonEngine.Calculate(A(CarbonValues.Fuel, 0.1m, "M3", fuel: "DIESEL"), diesel, []).EmissionKg);
        Assert.Equal(CarbonValues.MissingData, CarbonEngine.Calculate(A(CarbonValues.Waste, 5, "TAN"), [], []).Status);
    }

    [Fact]
    public void Scope_classification_follows_ownership_and_use()
    {
        Assert.Equal((1, "S1_EQUIPMENT_FUEL"), ((int, string))CarbonValues.Classify(CarbonValues.Fuel, null));
        Assert.Equal((3, "S3_RENTED_EQUIPMENT"), ((int, string))CarbonValues.Classify(CarbonValues.Fuel, "RENTED"));
        Assert.Equal((1, "S1_STATIONARY_FUEL"), ((int, string))CarbonValues.Classify(CarbonValues.Fuel, "STATIONARY"));
        Assert.Equal((2, "S2_OFFICE_ELECTRICITY"), ((int, string))CarbonValues.Classify(CarbonValues.Electricity, "OFFICE"));
        Assert.Equal((2, "S2_SITE_ELECTRICITY"), ((int, string))CarbonValues.Classify(CarbonValues.Electricity, null));
        Assert.Equal((3, "S3_SUBCONTRACT"), ((int, string))CarbonValues.Classify(CarbonValues.Subcontract, null));
        Assert.Equal((3, "S3_MATERIAL"), ((int, string))CarbonValues.Classify(CarbonValues.Material, null));
    }

    [Fact]
    public void Fuel_and_electricity_anomalies_need_a_reference_and_carry_evidence()
    {
        var day = new DateOnly(2026, 6, 1);
        FuelPoint P(int i, decimal l, decimal h) => new(i, $"CA-{i}", 1, "DA-1", 5, "TB-5", day.AddDays(i), l, h);
        // four logs are not enough for a machine-specific reference
        Assert.Empty(CarbonEngine.FuelAnomalies([P(1, 80, 8), P(2, 80, 8), P(3, 80, 8), P(4, 400, 8)]));
        var found = CarbonEngine.FuelAnomalies([P(1, 80, 8), P(2, 80, 8), P(3, 88, 8), P(4, 72, 8), P(5, 400, 8), P(6, 30, 0)]);
        var high = Assert.Single(found, a => a.Kind == "FUEL_RATE_HIGH");
        Assert.Equal(5, high.ActivityId);
        Assert.Contains(high.Evidence, e => e.Contains("Trung vị"));
        Assert.Single(found, a => a.Kind == "FUEL_WITHOUT_HOURS");

        ElectricityMonth M(string m, decimal k) => new(1, "DA-1", m, k);
        Assert.Single(CarbonEngine.ElectricityAnomalies([M("2026-01", 1000), M("2026-02", 1100), M("2026-03", 900), M("2026-04", 2000)]));
        Assert.Empty(CarbonEngine.ElectricityAnomalies([M("2026-01", 1000), M("2026-02", 1100), M("2026-03", 900), M("2026-04", 1400)]));
        // a gap in the months means there is no comparable 3-month reference
        Assert.Empty(CarbonEngine.ElectricityAnomalies([M("2025-10", 1000), M("2026-02", 1100), M("2026-03", 900), M("2026-04", 2000)]));
    }
}
