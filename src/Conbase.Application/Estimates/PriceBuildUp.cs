using Conbase.Application.Abstractions;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Estimates;

// ============================================================== models (D4-01, V115)

public sealed record BuildUpCrewInput(long LaborResourceId, decimal Quantity);

/// <summary>
/// How the price of a machine shift or of a labour day is built from the company's own figures (nothing is filled in by the system).
/// MACHINE: <c>OriginalPrice</c> (nguyên giá), <c>SalvageValue</c> (giá trị thu hồi, empty = none), <c>DepreciationPct</c> / <c>RepairPct</c> /
/// <c>OtherPct</c> (% of the price per year), <c>ShiftsPerYear</c>, <c>FuelAuxCoef</c> (hệ số nhiên liệu phụ – required when the machine resource
/// declares its fuel per shift), <c>Crew</c> (labour resources × number per shift, priced from the same book).
/// LABOR: <c>BaseWage</c> (mức lương đầu vào, per month), <c>GradeCoef</c> (hệ số cấp bậc), <c>AllowancePct</c> (% of the graded wage) and / or
/// <c>AllowanceAmount</c> (per month), <c>WorkingDays</c> (ngày công / tháng).
/// </summary>
public sealed record PriceBuildUpInput(string Kind, decimal? OriginalPrice = null, decimal? SalvageValue = null, decimal? DepreciationPct = null,
    decimal? RepairPct = null, decimal? OtherPct = null, decimal? ShiftsPerYear = null, decimal? FuelAuxCoef = null, IReadOnlyList<BuildUpCrewInput>? Crew = null,
    decimal? BaseWage = null, decimal? GradeCoef = null, decimal? AllowancePct = null, decimal? AllowanceAmount = null, decimal? WorkingDays = null,
    long? LegalDocumentId = null, string? Note = null);

public sealed class BuildUpCrewDto
{
    public long BuildUpId { get; init; }
    public long LaborResourceId { get; init; }
    public string ResourceCode { get; init; } = "";
    public string ResourceName { get; init; } = "";
    public decimal Quantity { get; init; }
    public decimal? UnitPrice { get; init; }
}

/// <summary>A price build-up with its computed parts. <c>CurrentPrice</c> is the resource's price in the book; <c>Stale</c>: the price in the book or
/// the prices it depends on (fuel, labour of the crew) changed since it was computed – recompute before publishing the book.</summary>
public sealed class PriceBuildUpDto
{
    public long Id { get; init; }
    public long PriceSetId { get; init; }
    public long ResourceId { get; init; }
    public string ResourceCode { get; init; } = "";
    public string ResourceName { get; init; } = "";
    public string ResourceType { get; init; } = "";
    public string UomText { get; init; } = "";
    public string Kind { get; init; } = "";
    public decimal? OriginalPrice { get; init; }
    public decimal? SalvageValue { get; init; }
    public decimal? DepreciationPct { get; init; }
    public decimal? RepairPct { get; init; }
    public decimal? OtherPct { get; init; }
    public decimal? ShiftsPerYear { get; init; }
    public decimal? FuelAuxCoef { get; init; }
    public long? FuelResourceId { get; init; }
    public string? FuelCode { get; init; }
    public decimal? FuelPerShift { get; init; }
    public decimal? BaseWage { get; init; }
    public decimal? GradeCoef { get; init; }
    public decimal? AllowancePct { get; init; }
    public decimal? AllowanceAmount { get; init; }
    public decimal? WorkingDays { get; init; }
    public decimal? DepreciationCost { get; init; }
    public decimal? RepairCost { get; init; }
    public decimal? FuelCost { get; init; }
    public decimal? OperatorCost { get; init; }
    public decimal? OtherCost { get; init; }
    public decimal UnitPrice { get; init; }
    public decimal? CurrentPrice { get; init; }
    public long? LegalDocumentId { get; init; }
    public string? Note { get; init; }
    public DateTime ComputedAt { get; init; }
    public bool Stale { get; set; }
    public string? StaleReason { get; set; }
    public IReadOnlyList<BuildUpCrewDto> Crew { get; set; } = [];
}

/// <summary>The computed parts of a build-up (each rounded to 4 decimals) and the price (their sum).</summary>
public sealed record BuildUpParts(decimal? Depreciation, decimal? Repair, decimal? Fuel, decimal? Operator, decimal? Other, decimal UnitPrice);

public sealed record BuildUpResource(long Id, string ResourceCode, string ResourceName, string ResourceType, long? FuelResourceId, string? FuelName,
    decimal? FuelPerShift);

public interface IPriceBuildUpRepository
{
    Task<IReadOnlyList<PriceBuildUpDto>> ListAsync(long priceSetId);
    Task<IReadOnlyList<BuildUpCrewDto>> CrewAsync(long priceSetId);
    Task<IReadOnlyList<BuildUpResource>> ResourcesAsync(long tenantId, IReadOnlyCollection<long> ids);
    /// <summary>Prices of resources in one book (resource → unit price).</summary>
    Task<IReadOnlyDictionary<long, decimal>> PricesAsync(long priceSetId, IReadOnlyCollection<long> resourceIds);
    Task<long> UpsertAsync(long tenantId, long priceSetId, long resourceId, PriceBuildUpInput input, BuildUpParts parts, long userId);
    Task UpdateComputedAsync(long buildUpId, BuildUpParts parts, long userId);
    /// <summary>Writes the computed price into the (draft) book.</summary>
    Task UpsertPriceAsync(long priceSetId, long resourceId, decimal unitPrice, string note, long userId);
    Task<bool> DeleteAsync(long priceSetId, long resourceId);
    Task<bool> LegalExistsAsync(long tenantId, long legalId);
}

/// <summary>
/// The arithmetic of a price build-up (pure, decimal). Every figure comes from the company; none has a default.
/// Machine shift = depreciation + repair + fuel + operators + other, with depreciation = (price − salvage) × rate / shifts per year, repair and other =
/// price × rate / shifts per year, fuel = fuel per shift × fuel price × auxiliary fuel coefficient, operators = Σ crew × labour price.
/// Labour day = (base wage × grade coefficient × (1 + allowance %) + allowance amount) / working days per month.
/// </summary>
public static class PriceBuildUpCalculator
{
    private static decimal R4(decimal v) => Math.Round(v, 4, MidpointRounding.AwayFromZero);

    public static BuildUpParts Labor(decimal baseWage, decimal gradeCoef, decimal? allowancePct, decimal? allowanceAmount, decimal workingDays)
    {
        var monthly = baseWage * gradeCoef * (1 + (allowancePct ?? 0) / 100m) + (allowanceAmount ?? 0);
        return new BuildUpParts(null, null, null, null, null, R4(monthly / workingDays));
    }

    public static BuildUpParts Machine(decimal originalPrice, decimal? salvageValue, decimal depreciationPct, decimal repairPct, decimal otherPct,
        decimal shiftsPerYear, decimal? fuelPerShift, decimal? fuelPrice, decimal? fuelAuxCoef, IEnumerable<(decimal Quantity, decimal Price)> crew)
    {
        var dep = R4((originalPrice - (salvageValue ?? 0)) * depreciationPct / 100m / shiftsPerYear);
        var repair = R4(originalPrice * repairPct / 100m / shiftsPerYear);
        var other = R4(originalPrice * otherPct / 100m / shiftsPerYear);
        var fuel = fuelPerShift is { } q && fuelPrice is { } p && fuelAuxCoef is { } k ? R4(q * p * k) : 0m;
        var op = R4(crew.Sum(c => c.Quantity * c.Price));
        return new BuildUpParts(dep, repair, fuel, op, other, dep + repair + fuel + op + other);
    }
}

/// <summary>
/// Giá ca máy / đơn giá nhân công tính từ số liệu doanh nghiệp (docs discovery C 1.3, D4-01). A build-up belongs to a draft company book
/// (ENTERPRISE_PLANNED or PROJECT_INTERNAL) that has an effective date: the computed price is written into that book (est.ResourcePrice) – its period
/// is the book's, and the unit price analysis reads it through the same lookup as every other price (published book in effect on the price date).
/// The fuel and operator labour prices are read from the same book. A book with a build-up whose price no longer matches (a fuel or labour price
/// changed, or the price was typed over) is not published until recomputed. Reading: est.library.view; writing: est.library.manage (+ project scope).
/// </summary>
public sealed class PriceBuildUpService(IPriceBuildUpRepository repo, LibraryService library, ICurrentUser me, IAuthorizationService authz, IDbSession db,
    IAuditService audit)
{
    public static readonly string[] Kinds = ["MACHINE", "LABOR"];
    public static readonly string[] Sources = ["ENTERPRISE_PLANNED", "PROJECT_INTERNAL"];
    public const int MaxCrew = 10;
    private const decimal MaxMoney = 999_999_999_999_999m;

    public async Task<IReadOnlyList<PriceBuildUpDto>> ListAsync(long priceSetId)
    {
        _ = await library.PriceSetAsync(priceSetId);   // est.library.view + project scope
        var plan = await PlanAsync(repo, priceSetId);
        return plan.Select(p => p.BuildUp).ToList();
    }

    public async Task<PriceBuildUpDto> SaveAsync(long priceSetId, long resourceId, PriceBuildUpInput input)
    {
        var set = await EditableSetAsync(priceSetId);
        var kind = (input.Kind ?? "").Trim().ToUpperInvariant();
        if (!Kinds.Contains(kind)) throw ValidationException.For("kind", "Loại bảng tính là giá ca máy (MACHINE) hoặc đơn giá nhân công (LABOR).");
        var resource = (await repo.ResourcesAsync(me.TenantId, [resourceId])).SingleOrDefault() ?? throw new NotFoundException("Tài nguyên", resourceId);
        var expected = kind == "MACHINE" ? "EQUIPMENT" : "LABOR";
        if (resource.ResourceType != expected)
            throw ValidationException.For("kind", kind == "MACHINE"
                ? $"{resource.ResourceName} không phải tài nguyên máy – giá ca máy chỉ tính cho tài nguyên loại máy."
                : $"{resource.ResourceName} không phải tài nguyên nhân công – đơn giá nhân công chỉ tính cho tài nguyên loại nhân công.");
        if (input.LegalDocumentId is { } lid && !await repo.LegalExistsAsync(me.TenantId, lid))
            throw ValidationException.For("legalDocumentId", "Văn bản pháp lý không tồn tại.");
        var note = input.Note?.Trim();
        if (note is { Length: > 500 }) throw ValidationException.For("note", "Tối đa 500 ký tự.");
        var clean = kind == "MACHINE" ? CleanMachine(input, resource) : CleanLabor(input);
        clean = clean with { Kind = kind, Note = string.IsNullOrEmpty(note) ? null : note };
        var crew = clean.Crew ?? [];
        if (crew.Count > 0)
        {
            var labour = (await repo.ResourcesAsync(me.TenantId, crew.Select(c => c.LaborResourceId).ToList())).ToDictionary(r => r.Id);
            for (var i = 0; i < crew.Count; i++)
                if (!labour.TryGetValue(crew[i].LaborResourceId, out var l) || l.ResourceType != "LABOR")
                    throw ValidationException.For($"crew[{i}].laborResourceId", $"Thợ điều khiển {i + 1}: chọn tài nguyên loại nhân công.");
        }
        var prices = await repo.PricesAsync(priceSetId, [.. crew.Select(c => c.LaborResourceId), .. resource.FuelResourceId is { } f ? new[] { f } : []]);
        var parts = Compute(clean, resource, prices, crew.Select(c => c.LaborResourceId).ToList());
        var before = (await repo.ListAsync(priceSetId)).FirstOrDefault(b => b.ResourceId == resourceId);
        await db.InTransactionAsync(async () =>
        {
            await repo.UpsertAsync(me.TenantId, priceSetId, resourceId, clean, parts, me.UserId);
            await repo.UpsertPriceAsync(priceSetId, resourceId, parts.UnitPrice, NoteOf(kind), me.UserId);
            await audit.WriteAsync("SAVE_PRICE_BUILDUP", "est.PriceSet", priceSetId, before is null ? null : new { before.Kind, before.UnitPrice },
                new { set.SetCode, resource.ResourceCode, clean, parts });
        });
        return (await PlanAsync(repo, priceSetId)).Single(p => p.BuildUp.ResourceId == resourceId).BuildUp;
    }

    public async Task DeleteAsync(long priceSetId, long resourceId)
    {
        var set = await EditableSetAsync(priceSetId, requireSource: false);
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.DeleteAsync(priceSetId, resourceId)) throw new NotFoundException("Bảng tính giá", resourceId);
            await audit.WriteAsync("DELETE_PRICE_BUILDUP", "est.PriceSet", priceSetId, new { set.SetCode, resourceId }, null);
        });
    }

    /// <summary>Recomputes every build-up of the draft book from the prices it holds now (labour first, so machines use the new labour prices).</summary>
    public async Task<IReadOnlyList<PriceBuildUpDto>> RecomputeAsync(long priceSetId)
    {
        var set = await EditableSetAsync(priceSetId, requireSource: false);
        var plan = await PlanAsync(repo, priceSetId);
        if (plan.FirstOrDefault(p => p.Error is not null) is { } bad)
            throw new BusinessRuleException("PRICE_BUILDUP_INVALID", $"{bad.BuildUp.ResourceCode} – {bad.BuildUp.ResourceName}: {bad.Error}");
        await db.InTransactionAsync(async () =>
        {
            foreach (var p in plan)
            {
                await repo.UpdateComputedAsync(p.BuildUp.Id, p.Parts!, me.UserId);
                await repo.UpsertPriceAsync(priceSetId, p.BuildUp.ResourceId, p.Parts!.UnitPrice, NoteOf(p.BuildUp.Kind), me.UserId);
            }
            await audit.WriteAsync("RECOMPUTE_PRICE_BUILDUP", "est.PriceSet", priceSetId, null,
                new { set.SetCode, items = plan.Select(p => new { p.BuildUp.ResourceCode, before = p.BuildUp.UnitPrice, after = p.Parts!.UnitPrice }) });
        });
        return (await PlanAsync(repo, priceSetId)).Select(p => p.BuildUp).ToList();
    }

    /// <summary>
    /// Build-ups whose price in the book does not match a recomputation from the book's current prices (used before publishing). Empty = consistent.
    /// </summary>
    public static async Task<IReadOnlyList<string>> StaleAsync(IPriceBuildUpRepository repo, long priceSetId) =>
        (await PlanAsync(repo, priceSetId)).Where(p => p.BuildUp.Stale).Select(p => $"{p.BuildUp.ResourceCode} ({p.BuildUp.StaleReason})").ToList();

    public sealed record PlanRow(PriceBuildUpDto BuildUp, BuildUpParts? Parts, string? Error);

    /// <summary>
    /// Recomputes (without writing) every build-up of a book in dependency order: labour first, their new prices overlaid on the book's prices, then
    /// machines. Marks each build-up stale when the book's price or the recomputed price differs from the stored one.
    /// </summary>
    public static async Task<IReadOnlyList<PlanRow>> PlanAsync(IPriceBuildUpRepository repo, long priceSetId)
    {
        var list = await repo.ListAsync(priceSetId);
        if (list.Count == 0) return [];
        var crew = (await repo.CrewAsync(priceSetId)).ToLookup(c => c.BuildUpId);
        var needed = list.Select(b => b.FuelResourceId).OfType<long>().Concat(crew.SelectMany(g => g).Select(c => c.LaborResourceId)).Distinct().ToList();
        var prices = new Dictionary<long, decimal>(await repo.PricesAsync(priceSetId, needed));
        var result = new List<PlanRow>(list.Count);
        foreach (var b in list.OrderBy(b => b.Kind == "LABOR" ? 0 : 1).ThenBy(b => b.ResourceCode, StringComparer.Ordinal))
        {
            var members = crew[b.Id].ToList();
            b.Crew = members.Select(c => new BuildUpCrewDto
            {
                BuildUpId = c.BuildUpId, LaborResourceId = c.LaborResourceId, ResourceCode = c.ResourceCode, ResourceName = c.ResourceName, Quantity = c.Quantity,
                UnitPrice = prices.TryGetValue(c.LaborResourceId, out var lp) ? lp : null,
            }).ToList();
            var input = new PriceBuildUpInput(b.Kind, b.OriginalPrice, b.SalvageValue, b.DepreciationPct, b.RepairPct, b.OtherPct, b.ShiftsPerYear,
                b.FuelAuxCoef, members.Select(c => new BuildUpCrewInput(c.LaborResourceId, c.Quantity)).ToList(), b.BaseWage, b.GradeCoef, b.AllowancePct,
                b.AllowanceAmount, b.WorkingDays);
            var res = new BuildUpResource(b.ResourceId, b.ResourceCode, b.ResourceName, b.ResourceType, b.FuelResourceId, b.FuelCode, b.FuelPerShift);
            BuildUpParts? parts = null;
            string? error = null;
            try { parts = Compute(input, res, prices, members.Select(c => c.LaborResourceId).ToList()); }
            catch (ValidationException ex) { error = ex.Message; }
            if (error is not null) { b.Stale = true; b.StaleReason = error; }
            else if (b.CurrentPrice != b.UnitPrice) { b.Stale = true; b.StaleReason = "đơn giá trong bộ giá khác giá đã tính"; }
            else if (parts!.UnitPrice != b.UnitPrice) { b.Stale = true; b.StaleReason = "giá nhiên liệu / nhân công trong bộ giá đã đổi – tính lại"; }
            if (b.Kind == "LABOR" && parts is not null) prices[b.ResourceId] = parts.UnitPrice;
            result.Add(new PlanRow(b, parts, error));
        }
        return result;
    }

    // ------------------------------------------------------------------ helpers

    private static string NoteOf(string kind) => kind == "MACHINE" ? "Tính từ bảng giá ca máy" : "Tính từ bảng đơn giá nhân công";

    private static BuildUpParts Compute(PriceBuildUpInput i, BuildUpResource resource, IReadOnlyDictionary<long, decimal> prices, IReadOnlyList<long> crewIds)
    {
        if (i.Kind == "LABOR")
            return PriceBuildUpCalculator.Labor(i.BaseWage!.Value, i.GradeCoef!.Value, i.AllowancePct, i.AllowanceAmount, i.WorkingDays!.Value);
        decimal? fuelPrice = null;
        if (resource.FuelResourceId is { } fuel && resource.FuelPerShift is > 0)
        {
            if (!prices.TryGetValue(fuel, out var fp))
                throw ValidationException.For("fuelAuxCoef", $"Bộ giá chưa có đơn giá nhiên liệu {resource.FuelName} của máy – nhập giá nhiên liệu vào bộ giá trước.");
            fuelPrice = fp;
        }
        var crew = new List<(decimal, decimal)>();
        var members = i.Crew ?? [];
        for (var k = 0; k < members.Count; k++)
        {
            if (!prices.TryGetValue(members[k].LaborResourceId, out var lp))
                throw ValidationException.For($"crew[{k}].laborResourceId", $"Thợ điều khiển {k + 1}: bộ giá chưa có đơn giá nhân công này – nhập hoặc tính đơn giá nhân công trước.");
            crew.Add((members[k].Quantity, lp));
        }
        var parts = PriceBuildUpCalculator.Machine(i.OriginalPrice!.Value, i.SalvageValue, i.DepreciationPct!.Value, i.RepairPct!.Value, i.OtherPct!.Value,
            i.ShiftsPerYear!.Value, resource.FuelPerShift, fuelPrice, i.FuelAuxCoef, crew);
        if (parts.UnitPrice > MaxMoney) throw ValidationException.For("originalPrice", "Giá ca máy quá lớn.");
        return parts;
    }

    private static PriceBuildUpInput CleanMachine(PriceBuildUpInput i, BuildUpResource resource)
    {
        static decimal Need(decimal? v, string field, string label, decimal min, decimal max, int decimals, bool strictMin = false)
        {
            if (v is not { } x) throw ValidationException.For(field, $"Nhập {label}.");
            if ((strictMin ? x <= min : x < min) || x > max || x != Math.Round(x, decimals))
                throw ValidationException.For(field, $"{label}: {(strictMin ? "lớn hơn" : "từ")} {min:0.##}{(max < MaxMoney ? $" đến {max:N0}" : "")}, tối đa {decimals} chữ số thập phân.");
            return x;
        }
        var price = Need(i.OriginalPrice, "originalPrice", "nguyên giá máy", 0, MaxMoney, 4);
        if (i.SalvageValue is { } s && (s < 0 || s > price || s != Math.Round(s, 4)))
            throw ValidationException.For("salvageValue", "Giá trị thu hồi từ 0 đến nguyên giá, tối đa 4 chữ số thập phân.");
        Need(i.DepreciationPct, "depreciationPct", "tỷ lệ khấu hao năm (%)", 0, 100, 4);
        Need(i.RepairPct, "repairPct", "tỷ lệ chi phí sửa chữa năm (%)", 0, 100, 4);
        Need(i.OtherPct, "otherPct", "tỷ lệ chi phí khác năm (%)", 0, 100, 4);
        Need(i.ShiftsPerYear, "shiftsPerYear", "số ca máy làm việc trong năm", 0, 1000, 2, strictMin: true);
        if (resource.FuelResourceId is not null && resource.FuelPerShift is > 0)
            Need(i.FuelAuxCoef, "fuelAuxCoef", "hệ số nhiên liệu phụ (máy có khai báo nhiên liệu/ca)", 0, 10, 4, strictMin: true);
        else if (i.FuelAuxCoef is not null)
            throw ValidationException.For("fuelAuxCoef", $"{resource.ResourceName} chưa khai báo nhiên liệu/ca trong danh mục tài nguyên – không nhập hệ số nhiên liệu phụ.");
        var crew = i.Crew ?? [];
        if (crew.Count > MaxCrew) throw ValidationException.For("crew", $"Tối đa {MaxCrew} loại thợ điều khiển.");
        if (crew.Select(c => c.LaborResourceId).Distinct().Count() != crew.Count) throw ValidationException.For("crew", "Một loại thợ chỉ khai báo một lần.");
        for (var k = 0; k < crew.Count; k++)
            if (crew[k].Quantity <= 0 || crew[k].Quantity > 100 || crew[k].Quantity != Math.Round(crew[k].Quantity, 4))
                throw ValidationException.For($"crew[{k}].quantity", $"Thợ điều khiển {k + 1}: số người/ca lớn hơn 0, tối đa 4 chữ số thập phân.");
        return i with { BaseWage = null, GradeCoef = null, AllowancePct = null, AllowanceAmount = null, WorkingDays = null, Crew = crew };
    }

    private static PriceBuildUpInput CleanLabor(PriceBuildUpInput i)
    {
        if (i.BaseWage is not { } wage) throw ValidationException.For("baseWage", "Nhập mức lương đầu vào (đồng/tháng).");
        if (wage < 0 || wage > MaxMoney || wage != Math.Round(wage, 4)) throw ValidationException.For("baseWage", "Mức lương đầu vào ≥ 0, tối đa 4 chữ số thập phân.");
        if (i.GradeCoef is not { } g) throw ValidationException.For("gradeCoef", "Nhập hệ số lương cấp bậc.");
        if (g <= 0 || g > 100 || g != Math.Round(g, 4)) throw ValidationException.For("gradeCoef", "Hệ số cấp bậc lớn hơn 0, tối đa 4 chữ số thập phân.");
        if (i.AllowancePct is { } a && (a < 0 || a > 1000 || a != Math.Round(a, 4)))
            throw ValidationException.For("allowancePct", "Phụ cấp (%) từ 0 đến 1000, tối đa 4 chữ số thập phân.");
        if (i.AllowanceAmount is { } am && (am < 0 || am > MaxMoney || am != Math.Round(am, 4)))
            throw ValidationException.For("allowanceAmount", "Phụ cấp (đồng/tháng) ≥ 0, tối đa 4 chữ số thập phân.");
        if (i.WorkingDays is not { } d) throw ValidationException.For("workingDays", "Nhập số ngày công trong tháng.");
        if (d <= 0 || d > 31 || d != Math.Round(d, 2)) throw ValidationException.For("workingDays", "Số ngày công trong tháng lớn hơn 0, tối đa 31.");
        if (i.Crew is { Count: > 0 }) throw ValidationException.For("crew", "Đơn giá nhân công không có thợ điều khiển.");
        return i with
        {
            OriginalPrice = null, SalvageValue = null, DepreciationPct = null, RepairPct = null, OtherPct = null, ShiftsPerYear = null, FuelAuxCoef = null,
            Crew = [],
        };
    }

    /// <summary>A draft company book with an effective date, that the user may manage.</summary>
    private async Task<PriceSetDto> EditableSetAsync(long priceSetId, bool requireSource = true)
    {
        var set = await library.PriceSetAsync(priceSetId);
        await authz.EnsurePermissionAsync(Permissions.Estimate.LibraryManage);
        if (set.ProjectId is { } p) await authz.EnsureProjectAccessAsync(p, Permissions.Estimate.LibraryManage);
        if (set.Status != "DRAFT")
            throw new BusinessRuleException("PRICE_SET_READ_ONLY", "Bộ giá đã phát hành là chỉ đọc – tạo bộ giá mới (sao chép) để tính lại giá.");
        if (requireSource && !Sources.Contains(set.SourceType))
            throw new BusinessRuleException("PRICE_BUILDUP_SOURCE",
                "Chỉ tính giá ca máy / nhân công trong bộ giá kế hoạch của doanh nghiệp hoặc bộ giá nội bộ dự án – giá công bố, khảo sát, báo giá nhập theo nguồn của nó.");
        if (requireSource && set.PeriodFrom is null)
            throw new BusinessRuleException("PRICE_SET_PERIOD_REQUIRED", "Bộ giá chưa có ngày bắt đầu áp dụng – nhập kỳ áp dụng của bộ giá trước khi tính giá.");
        return set;
    }
}
