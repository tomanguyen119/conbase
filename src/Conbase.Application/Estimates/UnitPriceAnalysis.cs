using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.Tenders;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Estimates;

// ============================================================== models

public sealed record AnalysisComponentDto(long Id, long ResourceId, string ComponentType, string ResourceCode, string ResourceName, string UomText,
    decimal? NormConsumption, decimal Consumption, decimal UnitPrice, decimal Amount, string PriceMode, long? PriceSetId, string? PriceSetCode,
    string? ManualReason, string? AdjustReason, int SortOrder, decimal? WastagePct = null);

/// <summary>The unit price analysis of a BOQ line. <c>NormCode</c> / <c>NormSetCode</c> are null when the norm the analysis came from no longer exists.</summary>
public sealed record AnalysisDto(long BoqId, long BoqItemId, string ItemNo, string ItemType, string Description, string? UomCode, decimal Quantity,
    string PriceSource, long? NormId, string? NormCode, string? NormSetCode, decimal CoefMaterial, decimal CoefLabor, decimal CoefEquipment,
    decimal? MaterialCost, decimal? LaborCost, decimal? EquipmentCost, decimal UnitPrice, decimal Amount, bool Editable, int ContentRevision,
    IReadOnlyList<AnalysisComponentDto> Components);

/// <summary>
/// A component as saved. <c>PriceMode</c> PRICESET: the price is read on the server from the price books applied to the BOQ (first book in priority order
/// that has the resource); MANUAL: <c>UnitPrice</c> is typed and needs a reason. A consumption that differs from the norm's needs <c>AdjustReason</c>.
/// <c>WastagePct</c> (D4-01, materials only): null = the norm's wastage rate (read on the server), a value other than the norm's needs a reason too.
/// </summary>
public sealed record AnalysisComponentInput(long ResourceId, string ComponentType, decimal Consumption, string PriceMode, decimal? UnitPrice = null,
    decimal? NormConsumption = null, string? ManualReason = null, string? AdjustReason = null, decimal? WastagePct = null);

/// <summary>Replaces the analysis of a line. No component: the line goes back to a hand-typed price (it keeps its current unit price).</summary>
public sealed record AnalysisSaveInput(int BaseRevision, long? NormId, decimal CoefMaterial, decimal CoefLabor, decimal CoefEquipment,
    IReadOnlyList<AnalysisComponentInput>? Components);

public sealed record AnalysisSaveResult(AnalysisDto Analysis, BoqSheetRow Row, int ContentRevision, decimal TotalAmount);

/// <summary>A component proposed from a norm or a resource, with the price found in the BOQ's price books (<c>PriceMissing</c> when none has it).</summary>
public sealed record AnalysisDraftComponent(long ResourceId, string ComponentType, string ResourceCode, string ResourceName, string UomText,
    decimal? NormConsumption, decimal Consumption, string PriceMode, decimal? UnitPrice, long? PriceSetId, string? PriceSetCode, bool PriceMissing,
    decimal? WastagePct = null);

/// <summary>The analysis a norm gives (not saved): the screen shows it, the estimator adjusts it and saves.
/// <c>UomFactor</c>: consumption per line unit = consumption per norm unit × factor (0,01 for a norm per 100m3 on a line in m3); the components are
/// already converted.</summary>
public sealed record AnalysisDraft(long NormId, string NormCode, string NormSetCode, string WorkName, string NormUom, string? ItemUom, bool UomDiffers,
    IReadOnlyList<AnalysisDraftComponent> Components, UnitCost Cost, int MissingPrices, decimal UomFactor = 1);

public sealed record AnalysisFromNormInput(long NormId);
public sealed record ResourcePricesInput(IReadOnlyList<long>? ResourceIds);

/// <summary>Saves the analysis of a line as a norm of an editable (enterprise / project) norm book.</summary>
public sealed record SaveAsNormInput(long NormSetId, string NormCode, string? WorkName = null, string? Chapter = null);

public sealed record BoqPriceSourceDto(long PriceSetId, string SetCode, string SetName, string SourceType, string Status, int Priority, DateOnly? PeriodFrom,
    DateOnly? PeriodTo, string CurrencyCode, int Prices, long? ProjectId);

public sealed record BoqPriceSourcesInput(IReadOnlyList<long>? PriceSetIds);

public sealed record RepriceRow(long BoqItemId, string ItemNo, string Description, decimal Quantity, decimal OldUnitPrice, decimal NewUnitPrice,
    decimal OldAmount, decimal NewAmount, int Components, int Changed, int Missing);

/// <summary>What re-reading the prices from the price books would change (no data written). <c>BaseRevision</c> goes back with the apply.</summary>
public sealed record RepricePreview(int BaseRevision, int Items, int ChangedItems, int MissingPrices, decimal OldTotal, decimal NewTotal,
    IReadOnlyList<RepriceRow> Rows);

/// <summary>Applies the repricing to the given analysed lines (all of them when <c>ItemIds</c> is empty).</summary>
public sealed record RepriceApplyInput(int BaseRevision, IReadOnlyList<long>? ItemIds);

public sealed record RepriceResult(int Items, int Components, int MissingPrices, int ContentRevision, decimal TotalAmount);

// ---- repository rows
public sealed record AnalysisItemRow(long Id, long BoqId, string ItemNo, string ItemType, string Description, string? UomCode, decimal Quantity,
    decimal UnitPrice, decimal Amount, string PriceSource, long? NormId, string? NormCode, string? NormSetCode, decimal CoefMaterial, decimal CoefLabor,
    decimal CoefEquipment, decimal? MaterialCost, decimal? LaborCost, decimal? EquipmentCost);

public sealed record ResolvedPrice(long ResourceId, long PriceSetId, string SetCode, decimal UnitPrice);

public sealed record AnalysisComponentWrite(long ResourceId, string ComponentType, string ResourceCode, string ResourceName, string UomText,
    decimal? NormConsumption, decimal Consumption, decimal UnitPrice, string PriceMode, long? PriceSetId, string? PriceSetCode, string? ManualReason,
    string? AdjustReason, int SortOrder, decimal? WastagePct = null);

public sealed record AnalysedComponentRow(long Id, long BoqItemId, long ResourceId, string ComponentType, decimal Consumption, decimal UnitPrice,
    string PriceMode, long? PriceSetId, decimal? WastagePct);

public sealed record ComponentPriceWrite(long Id, decimal UnitPrice, long PriceSetId, string PriceSetCode);
/// <summary>New element costs and unit price of an analysed line (repricing).</summary>
public sealed record ItemCostWrite(long Id, decimal MaterialCost, decimal LaborCost, decimal EquipmentCost, decimal UnitPrice);

public interface IAnalysisRepository
{
    Task<AnalysisItemRow?> ItemAsync(long boqId, long itemId);
    Task<IReadOnlyList<AnalysisComponentDto>> ComponentsAsync(long itemId);
    Task<IReadOnlyList<ResourceRef>> ResourcesAsync(long tenantId, IReadOnlyCollection<long> ids);
    Task<IReadOnlyList<BoqPriceSourceDto>> PriceSourcesAsync(long boqId);
    Task ReplacePriceSourcesAsync(long tenantId, long boqId, IReadOnlyList<long> priceSetIds, long userId);
    /// <summary>
    /// For each resource, the price of the first book (in the given order) that has it, among the books that are published and in effect on
    /// <paramref name="priceDate"/> (PeriodFrom ≤ date ≤ PeriodTo, an open end counts as in effect).
    /// </summary>
    Task<IReadOnlyList<ResolvedPrice>> ResolvePricesAsync(IReadOnlyCollection<long> resourceIds, IReadOnlyList<long> priceSetIds, DateOnly priceDate);
    /// <summary>The prepared date (ngày lập) of the estimate file of the BOQ, null when none is given.</summary>
    Task<DateOnly?> PriceDateAsync(long boqId);
    Task ReplaceComponentsAsync(long tenantId, long itemId, IReadOnlyList<AnalysisComponentWrite> components, long userId);
    Task SetItemAnalysisAsync(long itemId, string priceSource, long? normId, UnitCost? cost, decimal coefMaterial, decimal coefLabor, decimal coefEquipment,
        decimal unitPrice, long userId);
    Task<IReadOnlyList<AnalysisItemRow>> AnalysedItemsAsync(long boqId);
    Task<IReadOnlyList<AnalysedComponentRow>> AnalysedComponentsAsync(long boqId);
    Task UpdateComponentPricesAsync(IReadOnlyList<ComponentPriceWrite> rows, long userId);
    /// <summary>D4-02: element costs and unit price of many analysed lines (repricing) – a few statements instead of one per line.</summary>
    Task UpdateItemCostsAsync(IReadOnlyList<ItemCostWrite> rows, long userId);
}

/// <summary>
/// Unit price analysis of BOQ lines (docs/19 §5.6): components from a norm (or added by hand), prices from the price books applied to the BOQ in
/// priority order or typed with a reason, coefficients per cost element, repricing of the whole BOQ with a preview. A line priced by analysis gets its
/// unit price from the engine (<see cref="EstimateCalculator.UnitCost"/>); the sheet refuses a typed price on it.
/// Reading follows the BOQ access rules (est.boq.view + project / tender scope); writing needs an unlocked draft (est.boq.manage), checked again under
/// lock with the content revision the screen was showing. Norms and price books are read through <see cref="LibraryService"/> (est.library.view + scope).
/// </summary>
public sealed class UnitPriceAnalysisService(EstimateService estimates, IAnalysisRepository repo, IBoqSheetRepository sheets, IEstimateRepository boqs,
    LibraryService library, ICurrentUser me, IDbSession db, IAuditService audit, IClock clock)
{
    public const int MaxComponents = 200, MaxPriceSources = 10;
    private static readonly string[] PriceModes = ["PRICESET", "MANUAL"];
    private const decimal MaxValue = 9_999_999_999_999m;

    public async Task<AnalysisDto> GetAsync(long boqId, long itemId)
    {
        var head = await estimates.ViewableAsync(boqId);
        return await DtoAsync(head.Id, itemId);
    }

    /// <summary>The analysis a norm gives for this line, priced from the BOQ's price books. Nothing is written.</summary>
    public async Task<AnalysisDraft> FromNormAsync(long boqId, long itemId, AnalysisFromNormInput input)
    {
        var head = await estimates.ViewableAsync(boqId);
        var item = await repo.ItemAsync(head.Id, itemId) ?? throw new NotFoundException("Dòng BOQ", itemId);
        var norm = await UsableNormAsync(input.NormId);
        if (norm.Components.Count == 0) throw new BusinessRuleException("NORM_EMPTY", "Định mức chưa có hao phí nào.");
        var factor = UomFactor(norm, item);
        var prices = await PricesAsync(head.Id, norm.Components.Select(c => c.ResourceId).ToList());
        var comps = norm.Components.Select(c =>
        {
            prices.TryGetValue(c.ResourceId, out var p);
            var consumption = NormUnit.Convert(c.Consumption, factor);
            return new AnalysisDraftComponent(c.ResourceId, c.ComponentType, c.ResourceCode, c.ResourceName, c.UomText, consumption, consumption,
                p is null ? "MANUAL" : "PRICESET", p?.UnitPrice, p?.PriceSetId, p?.SetCode, p is null, c.WastagePct);
        }).ToList();
        var cost = EstimateCalculator.UnitCost(comps.Select(c =>
            new ComponentCost(c.ComponentType, EstimateCalculator.Gross(c.Consumption, c.WastagePct), c.UnitPrice ?? 0)));
        var uomDiffers = item.UomCode is not null && !string.Equals(BoqReading.Fold(item.UomCode), BoqReading.Fold(norm.UomText), StringComparison.Ordinal);
        return new AnalysisDraft(norm.Id, norm.NormCode, norm.SetCode, norm.WorkName, norm.UomText, item.UomCode, uomDiffers, comps, cost,
            comps.Count(c => c.PriceMissing), factor);
    }

    /// <summary>Prices of resources from the BOQ's price books (a component added by hand). Resources without a price come back with PriceMissing.</summary>
    public async Task<IReadOnlyList<AnalysisDraftComponent>> ResourcePricesAsync(long boqId, ResourcePricesInput input)
    {
        var head = await estimates.ViewableAsync(boqId);
        var ids = (input.ResourceIds ?? []).Distinct().ToList();
        if (ids.Count is 0 or > MaxComponents) throw ValidationException.For("resourceIds", $"Chọn từ 1 đến {MaxComponents} tài nguyên.");
        var resources = await repo.ResourcesAsync(me.TenantId, ids);
        if (resources.Count != ids.Count) throw ValidationException.For("resourceIds", "Có tài nguyên không tồn tại.");
        var prices = await PricesAsync(head.Id, ids);
        return resources.Select(r =>
        {
            prices.TryGetValue(r.Id, out var p);
            var type = LibraryService.ComponentTypes.Contains(r.ResourceType) ? r.ResourceType : "MATERIAL";
            return new AnalysisDraftComponent(r.Id, type, r.ResourceCode, r.ResourceName, r.UomText, null, 0, p is null ? "MANUAL" : "PRICESET",
                p?.UnitPrice, p?.PriceSetId, p?.SetCode, p is null);
        }).ToList();
    }

    public async Task<AnalysisSaveResult> SaveAsync(long boqId, long itemId, AnalysisSaveInput input)
    {
        var head = await estimates.EditableHeadAsync(boqId);
        var item = await repo.ItemAsync(head.Id, itemId) ?? throw new NotFoundException("Dòng BOQ", itemId);
        if (item.ItemType == "SECTION") throw new BusinessRuleException("SECTION_NO_ANALYSIS", "Hạng mục (SECTION) không có phân tích đơn giá.");
        foreach (var (f, v) in new[] { ("coefMaterial", input.CoefMaterial), ("coefLabor", input.CoefLabor), ("coefEquipment", input.CoefEquipment) })
        {
            if (v is < 0 or > 99_999m) throw ValidationException.For(f, "Hệ số từ 0 đến 99.999.");
            if (v != Math.Round(v, 4)) throw ValidationException.For(f, "Hệ số tối đa 4 chữ số thập phân.");
        }
        var raw = input.Components ?? [];
        if (raw.Count > MaxComponents) throw ValidationException.For("components", $"Tối đa {MaxComponents} hao phí cho một công tác.");
        // The norm consumptions are read here, never taken from the client (B3); a new norm must be readable and of a published book (B8); its unit must
        // be convertible to the line's (B5).
        Dictionary<long, (string Type, decimal Consumption, decimal? Wastage)>? normComps = null;
        if (input.NormId is { } normId)
        {
            NormDto? norm;
            if (normId != item.NormId) norm = await UsableNormAsync(normId);
            else
            {
                // the line's own norm: kept even if its book was retired since; if the norm itself is gone, the consumptions saved with it stand in
                try { norm = await library.NormAsync(normId); }
                catch (NotFoundException) { norm = null; }
            }
            if (norm is not null)
            {
                var factor = UomFactor(norm, item);
                normComps = norm.Components.GroupBy(c => c.ResourceId)
                    .ToDictionary(g => g.Key, g => (g.First().ComponentType, NormUnit.Convert(g.First().Consumption, factor), g.First().WastagePct));
            }
            else
                normComps = (await repo.ComponentsAsync(item.Id)).Where(c => c.NormConsumption is not null)
                    .ToDictionary(c => c.ResourceId, c => (c.ComponentType, c.NormConsumption!.Value, c.WastagePct));
        }

        var writes = new List<AnalysisComponentWrite>(raw.Count);
        if (raw.Count > 0)
        {
            var ids = raw.Select(c => c.ResourceId).ToList();
            if (ids.Distinct().Count() != ids.Count) throw ValidationException.For("components", "Một tài nguyên chỉ xuất hiện một lần trong phân tích.");
            var resources = (await repo.ResourcesAsync(me.TenantId, ids)).ToDictionary(r => r.Id);
            var prices = await PricesAsync(head.Id, raw.Where(c => c.PriceMode == "PRICESET").Select(c => c.ResourceId).ToList());
            for (var i = 0; i < raw.Count; i++)
            {
                var c = raw[i];
                ValidationException Err(string field, string message) =>
                    ValidationException.For($"components[{i}].{field}", $"Hao phí {i + 1}: {message}");
                if (!resources.TryGetValue(c.ResourceId, out var r)) throw Err("resourceId", "tài nguyên không tồn tại.");
                if (!LibraryService.ComponentTypes.Contains(c.ComponentType)) throw Err("componentType", "loại hao phí phải là vật liệu, nhân công hoặc máy.");
                if (!TypeFits(r.ResourceType, c.ComponentType))
                    throw Err("componentType", $"{r.ResourceName} là tài nguyên loại {ResourceTypeLabel(r.ResourceType)} – không khai là {ResourceTypeLabel(c.ComponentType)}.");
                (string Type, decimal Consumption, decimal? Wastage)? fromNorm = normComps is not null && normComps.TryGetValue(c.ResourceId, out var nc0) ? nc0 : null;
                if (fromNorm is { } fn && fn.Type != c.ComponentType)
                    throw Err("componentType", $"{r.ResourceName}: định mức xếp hao phí này là {ResourceTypeLabel(fn.Type)}.");
                if (!PriceModes.Contains(c.PriceMode)) throw Err("priceMode", "nguồn giá không hợp lệ.");
                if (c.Consumption < 0 || c.Consumption > MaxValue) throw Err("consumption", "hao phí không hợp lệ.");
                if (c.Consumption != Math.Round(c.Consumption, 6)) throw Err("consumption", "hao phí tối đa 6 chữ số thập phân.");
                if (c.NormConsumption is < 0 || c.NormConsumption > MaxValue || c.NormConsumption is { } nc && nc != Math.Round(nc, 6))
                    throw Err("normConsumption", "hao phí định mức không hợp lệ.");
                var adjust = Optional(c.AdjustReason, $"components[{i}].adjustReason", 500);
                // the norm's consumption (per line unit) when the resource is in the norm; none for a component added by hand
                decimal? normConsumption = fromNorm?.Consumption;
                if (normConsumption is { } normC && normC != c.Consumption && adjust is null)
                    throw Err("adjustReason", $"{r.ResourceName}: hao phí khác định mức ({LibraryImportReader.FormatNumber(normC)}) – ghi lý do điều chỉnh.");
                // D4-01: material wastage – the norm's rate (read here) unless another is given, which then needs a reason like a changed consumption
                var normWastage = fromNorm?.Wastage is { } nw && nw != 0 ? nw : (decimal?)null;
                decimal? wastage = c.WastagePct is { } givenW ? (givenW == 0 ? null : givenW) : normWastage;
                if (wastage is { } wv)
                {
                    if (c.ComponentType != "MATERIAL") throw Err("wastagePct", "tỷ lệ hao hụt chỉ áp dụng cho hao phí vật liệu.");
                    if (wv < 0 || wv > 100 || wv != Math.Round(wv, 4)) throw Err("wastagePct", "tỷ lệ hao hụt từ 0 đến 100%, tối đa 4 chữ số thập phân.");
                }
                if (fromNorm is not null && wastage != normWastage && adjust is null)
                    throw Err("adjustReason", $"{r.ResourceName}: tỷ lệ hao hụt khác định mức ({LibraryImportReader.FormatNumber(normWastage ?? 0)}%) – ghi lý do điều chỉnh.");
                decimal price;
                long? setId = null;
                string? setCode = null, manual = null;
                if (c.PriceMode == "PRICESET")
                {
                    if (!prices.TryGetValue(c.ResourceId, out var p))
                        throw Err("priceMode", $"{r.ResourceName}: không có giá trong các bộ giá áp dụng cho BOQ – nhập giá tay kèm lý do hoặc thêm bộ giá.");
                    (price, setId, setCode) = (p.UnitPrice, p.PriceSetId, p.SetCode);
                }
                else
                {
                    if (c.UnitPrice is not { } typed || typed < 0 || typed > 999_999_999_999_999m) throw Err("unitPrice", "nhập đơn giá (không âm).");
                    if (typed != Math.Round(typed, 4)) throw Err("unitPrice", "đơn giá tối đa 4 chữ số thập phân.");
                    manual = Optional(c.ManualReason, $"components[{i}].manualReason", 500);
                    if (manual is null || manual.Length < 5) throw Err("manualReason", $"{r.ResourceName}: ghi lý do nhập giá tay (ít nhất 5 ký tự).");
                    price = typed;
                }
                writes.Add(new AnalysisComponentWrite(r.Id, c.ComponentType, r.ResourceCode, r.ResourceName, r.UomText, normConsumption, c.Consumption,
                    price, c.PriceMode, setId, setCode, manual, adjust, (i + 1) * 10, wastage));
            }
        }
        UnitCost? cost = null;
        var unitPrice = item.UnitPrice;
        if (writes.Count > 0)
        {
            try
            {
                cost = EstimateCalculator.UnitCost(writes.Select(w => new ComponentCost(w.ComponentType, EstimateCalculator.Gross(w.Consumption, w.WastagePct), w.UnitPrice)),
                    input.CoefMaterial, input.CoefLabor, input.CoefEquipment);
            }
            catch (CalcException ex) { throw ValidationException.For("components", ex.Message); }
            unitPrice = cost.UnitPrice;
            if (unitPrice > 999_999_999_999_999m || item.Quantity * unitPrice > 999_999_999_999_999m)
                throw ValidationException.For("components", "Thành tiền quá lớn.");
        }
        await db.InTransactionAsync(async () =>
        {
            var revision = await sheets.LockDraftAsync(head.Id)
                ?? throw new BusinessRuleException("BOQ_LOCKED", "BOQ đã duyệt/khóa – hãy tạo phiên bản mới để điều chỉnh.");
            if (revision != input.BaseRevision)
                throw new ConflictException("BOQ vừa được người khác thay đổi. Tải lại để xem số liệu mới nhất.", "CONCURRENCY_CONFLICT");
            await repo.ReplaceComponentsAsync(me.TenantId, item.Id, writes, me.UserId);
            if (cost is null)
                await repo.SetItemAnalysisAsync(item.Id, "MANUAL", null, null, 1, 1, 1, unitPrice, me.UserId);
            else
                await repo.SetItemAnalysisAsync(item.Id, "ANALYSIS", input.NormId, cost, input.CoefMaterial, input.CoefLabor, input.CoefEquipment, unitPrice,
                    me.UserId);
            await boqs.RecalculateAsync(head.Id);
            await audit.WriteAsync("SAVE_ANALYSIS", "est.Boq", head.Id,
                new { itemId = item.Id, item.ItemNo, item.PriceSource, item.UnitPrice, item.NormId },
                new
                {
                    itemId = item.Id, priceSource = cost is null ? "MANUAL" : "ANALYSIS", unitPrice, input.NormId, components = writes.Count,
                    manual = writes.Count(w => w.PriceMode == "MANUAL"), adjusted = writes.Count(w => w.AdjustReason is not null),
                    wastage = writes.Where(w => w.WastagePct is not null).Select(w => new { w.ResourceCode, w.WastagePct }),
                    coef = new { input.CoefMaterial, input.CoefLabor, input.CoefEquipment },
                });
        });
        var h = (await sheets.HeadAsync(head.Id))!;
        var row = (await sheets.RowsByIdsAsync(head.Id, [item.Id])).Single();
        return new AnalysisSaveResult(await DtoAsync(head.Id, item.Id), row, h.ContentRevision, h.TotalAmount);
    }

    /// <summary>
    /// Saves the analysis of the line as a new norm of an editable norm book (enterprise / project, through the library's own checks): consumptions
    /// become the norm's, the unit of the line becomes the norm's unit. Prices are not part of a norm.
    /// </summary>
    public async Task<NormDto> SaveAsNormAsync(long boqId, long itemId, SaveAsNormInput input)
    {
        var head = await estimates.ViewableAsync(boqId);
        var item = await repo.ItemAsync(head.Id, itemId) ?? throw new NotFoundException("Dòng BOQ", itemId);
        var comps = await repo.ComponentsAsync(item.Id);
        if (comps.Count == 0) throw new BusinessRuleException("NO_ANALYSIS", "Dòng chưa có phân tích đơn giá để lưu thành định mức.");
        if (item.UomCode is null) throw new BusinessRuleException("UOM_REQUIRED", "Dòng chưa có đơn vị tính – không lưu thành định mức được.");
        var workName = AdminService.Optional(input.WorkName, "workName", 1000) ?? item.Description;
        var norm = await library.CreateNormAsync(input.NormSetId, new NormInput(input.NormCode, workName, item.UomCode, input.Chapter,
            Components: comps.Select(c => new NormComponentInput(c.ResourceId, c.ComponentType, c.Consumption, c.AdjustReason, c.WastagePct)).ToList()));
        await audit.WriteAsync("SAVE_AS_NORM", "est.Boq", head.Id, null, new { itemId = item.Id, item.ItemNo, normId = norm.Id, norm.NormCode, input.NormSetId });
        return norm;
    }

    // ------------------------------------------------------------------ price books applied to the BOQ

    public async Task<IReadOnlyList<BoqPriceSourceDto>> PriceSourcesAsync(long boqId)
    {
        var head = await estimates.ViewableAsync(boqId);
        return await repo.PriceSourcesAsync(head.Id);
    }

    /// <summary>
    /// Sets the price books of a draft BOQ in priority order (first = highest). Each book must be published, in the BOQ's currency and – for a project
    /// book – of the BOQ's project. Prices already in the analysis do not change: repricing does that, with a preview.
    /// </summary>
    public async Task<IReadOnlyList<BoqPriceSourceDto>> SetPriceSourcesAsync(long boqId, BoqPriceSourcesInput input)
    {
        var head = await estimates.EditableHeadAsync(boqId);
        var ids = input.PriceSetIds ?? [];
        if (ids.Count > MaxPriceSources) throw ValidationException.For("priceSetIds", $"Tối đa {MaxPriceSources} bộ giá cho một BOQ.");
        if (ids.Distinct().Count() != ids.Count) throw ValidationException.For("priceSetIds", "Một bộ giá chỉ chọn một lần.");
        var sheet = (await sheets.HeadAsync(head.Id))!;
        var priceDate = await PriceDateAsync(head.Id);
        for (var i = 0; i < ids.Count; i++)
        {
            var s = await library.PriceSetAsync(ids[i]);
            if (s.Status != "PUBLISHED")
                throw ValidationException.For($"priceSetIds[{i}]", $"Bộ giá {s.SetCode} chưa phát hành hoặc đã lưu trữ – chỉ áp dụng bộ giá đã phát hành.");
            if (s.PeriodFrom > priceDate || s.PeriodTo < priceDate)
                throw ValidationException.For($"priceSetIds[{i}]",
                    $"Bộ giá {s.SetCode} có hiệu lực {s.PeriodFrom?.ToString("dd/MM/yyyy") ?? "…"} – {s.PeriodTo?.ToString("dd/MM/yyyy") ?? "…"}, không bao gồm ngày lập giá {priceDate:dd/MM/yyyy} của hồ sơ dự toán.");
            if (s.CurrencyCode != sheet.CurrencyCode)
                throw ValidationException.For($"priceSetIds[{i}]", $"Bộ giá {s.SetCode} dùng {s.CurrencyCode}, BOQ dùng {sheet.CurrencyCode}.");
            if (s.ProjectId is { } p && p != head.ProjectId)
                throw ValidationException.For($"priceSetIds[{i}]", $"Bộ giá {s.SetCode} là bộ giá riêng của dự án khác.");
        }
        var before = await repo.PriceSourcesAsync(head.Id);
        await db.InTransactionAsync(async () =>
        {
            _ = await sheets.LockDraftAsync(head.Id) ?? throw new BusinessRuleException("BOQ_LOCKED", "BOQ đã duyệt/khóa – hãy tạo phiên bản mới để điều chỉnh.");
            await repo.ReplacePriceSourcesAsync(me.TenantId, head.Id, ids, me.UserId);
            await audit.WriteAsync("SET_PRICE_SOURCES", "est.Boq", head.Id, before.Select(b => b.SetCode), ids);
        });
        return await repo.PriceSourcesAsync(head.Id);
    }

    // ------------------------------------------------------------------ repricing

    public async Task<RepricePreview> RepricePreviewAsync(long boqId)
    {
        var head = await estimates.ViewableAsync(boqId);
        var h = (await sheets.HeadAsync(head.Id))!;
        var plan = await PlanRepriceAsync(head.Id, null);
        var oldTotal = h.TotalAmount;
        var newTotal = oldTotal + plan.Rows.Sum(r => r.NewAmount - r.OldAmount);
        return new RepricePreview(h.ContentRevision, plan.Rows.Count, plan.Rows.Count(r => r.Changed > 0), plan.Rows.Sum(r => r.Missing), oldTotal, newTotal,
            plan.Rows);
    }

    /// <summary>
    /// Re-reads the price of every price-book component of the analysed lines from the BOQ's current price books, recomputes the unit prices and the BOQ
    /// total. A typed price stays; a resource no applied book has keeps its former price (counted as missing). One transaction, one audit entry.
    /// </summary>
    public async Task<RepriceResult> RepriceApplyAsync(long boqId, RepriceApplyInput input)
    {
        var head = await estimates.EditableHeadAsync(boqId);
        var only = input.ItemIds is { Count: > 0 } ids ? ids.ToHashSet() : null;
        var result = await db.InTransactionAsync(async () =>
        {
            var revision = await sheets.LockDraftAsync(head.Id)
                ?? throw new BusinessRuleException("BOQ_LOCKED", "BOQ đã duyệt/khóa – hãy tạo phiên bản mới để điều chỉnh.");
            if (revision != input.BaseRevision)
                throw new ConflictException("BOQ vừa được người khác thay đổi. Xem lại bản xem trước rồi áp dụng.", "CONCURRENCY_CONFLICT");
            var plan = await PlanRepriceAsync(head.Id, only);
            if (only is not null && only.Except(plan.Rows.Select(r => r.BoqItemId)).Any())
                throw ValidationException.For("itemIds", "Có dòng không thuộc BOQ hoặc chưa phân tích đơn giá.");
            if (plan.Prices.Count > 0) await repo.UpdateComponentPricesAsync(plan.Prices, me.UserId);
            // D4-02: one write for all changed lines (100 000 analysed lines were 100 000 round trips inside the transaction); the line stays ANALYSIS
            // with its norm and coefficients – only the element costs and the unit price change, as before
            await repo.UpdateItemCostsAsync(plan.Items
                .Where(x => x.Cost.UnitPrice != x.Item.UnitPrice || x.Cost.Material != x.Item.MaterialCost || x.Cost.Labor != x.Item.LaborCost
                            || x.Cost.Equipment != x.Item.EquipmentCost)
                .Select(x => new ItemCostWrite(x.Item.Id, x.Cost.Material, x.Cost.Labor, x.Cost.Equipment, x.Cost.UnitPrice)).ToList(), me.UserId);
            await boqs.RecalculateAsync(head.Id);
            var missing = plan.Rows.Sum(r => r.Missing);
            await audit.WriteAsync("REPRICE", "est.Boq", head.Id, new { input.BaseRevision },
                new { items = plan.Rows.Count, changedItems = plan.Rows.Count(r => r.Changed > 0), components = plan.Prices.Count, missing });
            return (Items: plan.Rows.Count, Components: plan.Prices.Count, Missing: missing);
        });
        var h = (await sheets.HeadAsync(head.Id))!;
        return new RepriceResult(result.Items, result.Components, result.Missing, h.ContentRevision, h.TotalAmount);
    }

    private sealed record RepricePlan(List<RepriceRow> Rows, List<ComponentPriceWrite> Prices, List<(AnalysisItemRow Item, UnitCost Cost)> Items);

    private async Task<RepricePlan> PlanRepriceAsync(long boqId, HashSet<long>? only)
    {
        var items = (await repo.AnalysedItemsAsync(boqId)).Where(i => only is null || only.Contains(i.Id)).ToList();
        var comps = (await repo.AnalysedComponentsAsync(boqId)).ToLookup(c => c.BoqItemId);
        var sources = (await repo.PriceSourcesAsync(boqId)).OrderBy(s => s.Priority).Select(s => s.PriceSetId).ToList();
        var resourceIds = items.SelectMany(i => comps[i.Id]).Where(c => c.PriceMode == "PRICESET").Select(c => c.ResourceId).Distinct().ToList();
        var prices = resourceIds.Count == 0 || sources.Count == 0
            ? new Dictionary<long, ResolvedPrice>()
            : (await repo.ResolvePricesAsync(resourceIds, sources, await PriceDateAsync(boqId))).ToDictionary(p => p.ResourceId);
        var rows = new List<RepriceRow>(items.Count);
        var writes = new List<ComponentPriceWrite>();
        var updated = new List<(AnalysisItemRow, UnitCost)>(items.Count);
        foreach (var item in items)
        {
            int changed = 0, missing = 0;
            var list = comps[item.Id].ToList();
            var costs = new List<ComponentCost>(list.Count);
            foreach (var c in list)
            {
                var price = c.UnitPrice;
                if (c.PriceMode == "PRICESET")
                {
                    if (prices.TryGetValue(c.ResourceId, out var p))
                    {
                        if (p.UnitPrice != c.UnitPrice || p.PriceSetId != c.PriceSetId)
                        {
                            writes.Add(new ComponentPriceWrite(c.Id, p.UnitPrice, p.PriceSetId, p.SetCode));
                            if (p.UnitPrice != c.UnitPrice) changed++;
                        }
                        price = p.UnitPrice;
                    }
                    else missing++;
                }
                costs.Add(new ComponentCost(c.ComponentType, EstimateCalculator.Gross(c.Consumption, c.WastagePct), price));
            }
            var cost = EstimateCalculator.UnitCost(costs, item.CoefMaterial, item.CoefLabor, item.CoefEquipment);
            var newAmount = Math.Round(item.Quantity * cost.UnitPrice, 4, MidpointRounding.AwayFromZero);
            rows.Add(new RepriceRow(item.Id, item.ItemNo, item.Description, item.Quantity, item.UnitPrice, cost.UnitPrice, item.Amount, newAmount, list.Count,
                changed, missing));
            updated.Add((item, cost));
        }
        return new RepricePlan(rows, writes, updated);
    }

    // ------------------------------------------------------------------ helpers

    private async Task<Dictionary<long, ResolvedPrice>> PricesAsync(long boqId, IReadOnlyCollection<long> resourceIds)
    {
        if (resourceIds.Count == 0) return [];
        var sources = (await repo.PriceSourcesAsync(boqId)).OrderBy(s => s.Priority).Select(s => s.PriceSetId).ToList();
        if (sources.Count == 0) return [];
        return (await repo.ResolvePricesAsync(resourceIds, sources, await PriceDateAsync(boqId))).ToDictionary(p => p.ResourceId);
    }

    /// <summary>The price date of a BOQ: the prepared date of its estimate file, else today. Prices are read from books in effect on that day.</summary>
    private async Task<DateOnly> PriceDateAsync(long boqId) => await repo.PriceDateAsync(boqId) ?? clock.Today;

    /// <summary>A norm the user may read, of a published book (a draft book is still being written, a retired one is no longer applied).</summary>
    private async Task<NormDto> UsableNormAsync(long normId)
    {
        var norm = await library.NormAsync(normId);
        if (norm.SetStatus != "PUBLISHED")
            throw new BusinessRuleException("NORM_SET_NOT_PUBLISHED", norm.SetStatus == "RETIRED"
                ? $"Bộ định mức {norm.SetCode} đã ngừng áp dụng – chọn định mức của bộ đang áp dụng."
                : $"Bộ định mức {norm.SetCode} chưa phát hành – phát hành bộ định mức trước khi dùng để phân tích đơn giá.");
        return norm;
    }

    private static decimal UomFactor(NormDto norm, AnalysisItemRow item) =>
        NormUnit.Factor(norm.UomText, item.UomCode) ?? throw new BusinessRuleException("NORM_UOM_INCOMPATIBLE",
            $"Đơn vị định mức {norm.NormCode} ({norm.UomText}) không quy đổi được sang đơn vị của dòng ({item.UomCode ?? "chưa có"}) – chọn định mức cùng đơn vị hoặc sửa đơn vị của dòng.");

    /// <summary>
    /// A labour resource is only labour, a machine only machine, a material only material; fuel, supplies and other resources may be material or machine
    /// (fuel of a machine shift) but never labour.
    /// </summary>
    public static bool TypeFits(string resourceType, string componentType) => resourceType switch
    {
        "LABOR" or "EQUIPMENT" or "MATERIAL" => componentType == resourceType,
        _ => componentType is "MATERIAL" or "EQUIPMENT",
    };

    private static string ResourceTypeLabel(string type) => type switch
    {
        "MATERIAL" => "vật liệu", "LABOR" => "nhân công", "EQUIPMENT" => "máy", "FUEL" => "nhiên liệu", "SUPPLY" => "vật tư phụ", _ => "khác",
    };

    private async Task<AnalysisDto> DtoAsync(long boqId, long itemId)
    {
        var item = await repo.ItemAsync(boqId, itemId) ?? throw new NotFoundException("Dòng BOQ", itemId);
        var h = (await sheets.HeadAsync(boqId))!;
        var editable = h.Status == BoqStatus.Draft && !h.IsLocked && item.ItemType != "SECTION";
        return new AnalysisDto(boqId, item.Id, item.ItemNo, item.ItemType, item.Description, item.UomCode, item.Quantity, item.PriceSource, item.NormId,
            item.NormCode, item.NormSetCode, item.CoefMaterial, item.CoefLabor, item.CoefEquipment, item.MaterialCost, item.LaborCost, item.EquipmentCost,
            item.UnitPrice, item.Amount, editable, h.ContentRevision, await repo.ComponentsAsync(item.Id));
    }

    private static string? Optional(string? value, string field, int max) => AdminService.Optional(value, field, max);
}

/// <summary>
/// The unit of a norm against the unit of a BOQ line (discovery C – B5). A norm is often given per a multiple of a unit ("100m3", "1000 m2", "1 tấn"):
/// its consumptions are for that whole quantity. <see cref="Factor"/> turns a consumption per norm unit into a consumption per line unit, or returns null
/// when the two units cannot be compared (then the analysis is refused – no silent ×100 error). Only exact conversions are used: the same unit, a numeric
/// multiplier, and the exact metric pairs the system knows (tấn↔kg, m³↔lít, MWh↔kWh).
/// </summary>
public static partial class NormUnit
{
    [System.Text.RegularExpressions.GeneratedRegex(@"^(\d+(?:,\d+)?)?\s*(.*)$")]
    private static partial System.Text.RegularExpressions.Regex Pattern();

    private static readonly Dictionary<string, string> Aliases = new(StringComparer.Ordinal)
    {
        ["m"] = "M", ["md"] = "M", ["met"] = "M", ["mdai"] = "M", ["m2"] = "M2", ["metvuong"] = "M2", ["m3"] = "M3", ["metkhoi"] = "M3", ["khoi"] = "M3",
        ["l"] = "L", ["lit"] = "L", ["kg"] = "KG", ["kilogam"] = "KG", ["tan"] = "TAN", ["t"] = "TAN", ["kwh"] = "KWH", ["mwh"] = "MWH",
    };

    /// <summary>Multiplier and canonical base unit of a unit text ("100 m³" → (100, "M3")); null when the text is empty.</summary>
    public static (decimal Multiplier, string Unit)? Parse(string? text)
    {
        var folded = BoqReading.Fold(text).Replace('³', '3').Replace('²', '2').Replace(" ", "", StringComparison.Ordinal);
        if (folded.Length == 0) return null;
        var m = Pattern().Match(folded);
        var unit = m.Groups[2].Value;
        decimal multiplier = 1;
        if (m.Groups[1].Success && unit.Length > 0)
        {
            if (!decimal.TryParse(m.Groups[1].Value.Replace(',', '.'), System.Globalization.NumberStyles.AllowDecimalPoint,
                    System.Globalization.CultureInfo.InvariantCulture, out multiplier) || multiplier <= 0) return null;
        }
        else if (unit.Length == 0) unit = folded;   // a bare number is a unit name, not a multiplier
        return (multiplier, Aliases.TryGetValue(unit, out var code) ? code : unit.ToUpperInvariant());
    }

    /// <summary>Consumption per line unit = consumption per norm unit × factor; null when the units cannot be compared.</summary>
    public static decimal? Factor(string? normUom, string? itemUom)
    {
        var n = Parse(normUom);
        var i = Parse(itemUom);
        if (n is null) return i is null || i.Value.Multiplier == 1 ? 1m : null;
        if (i is null) return n.Value.Multiplier == 1 ? 1m : null;   // a line without unit: only a plain norm unit is taken as is
        // how many base norm units make one base line unit
        var k = Conbase.Application.Carbon.CarbonEngine.Conversion(i.Value.Unit, n.Value.Unit, null, []);
        if (k is not > 0) return null;
        return k.Value * i.Value.Multiplier / n.Value.Multiplier;
    }

    /// <summary>A norm consumption expressed per line unit, rounded like a stored consumption (6 decimals).</summary>
    public static decimal Convert(decimal consumption, decimal factor) =>
        factor == 1 ? consumption : Math.Round(consumption * factor, 6, MidpointRounding.AwayFromZero);
}
