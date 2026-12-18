using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.Tenders;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Estimates;

// ============================================================== models

public sealed record AnalysisComponentDto(long Id, long ResourceId, string ComponentType, string ResourceCode, string ResourceName, string UomText,
    decimal? NormConsumption, decimal Consumption, decimal UnitPrice, decimal Amount, string PriceMode, long? PriceSetId, string? PriceSetCode,
    string? ManualReason, string? AdjustReason, int SortOrder);

/// <summary>The unit price analysis of a BOQ line. <c>NormCode</c> / <c>NormSetCode</c> are null when the norm the analysis came from no longer exists.</summary>
public sealed record AnalysisDto(long BoqId, long BoqItemId, string ItemNo, string ItemType, string Description, string? UomCode, decimal Quantity,
    string PriceSource, long? NormId, string? NormCode, string? NormSetCode, decimal CoefMaterial, decimal CoefLabor, decimal CoefEquipment,
    decimal? MaterialCost, decimal? LaborCost, decimal? EquipmentCost, decimal UnitPrice, decimal Amount, bool Editable, int ContentRevision,
    IReadOnlyList<AnalysisComponentDto> Components);

/// <summary>
/// A component as saved. <c>PriceMode</c> PRICESET: the price is read on the server from the price books applied to the BOQ (first book in priority order
/// that has the resource); MANUAL: <c>UnitPrice</c> is typed and needs a reason. A consumption that differs from the norm's needs <c>AdjustReason</c>.
/// </summary>
public sealed record AnalysisComponentInput(long ResourceId, string ComponentType, decimal Consumption, string PriceMode, decimal? UnitPrice = null,
    decimal? NormConsumption = null, string? ManualReason = null, string? AdjustReason = null);

/// <summary>Replaces the analysis of a line. No component: the line goes back to a hand-typed price (it keeps its current unit price).</summary>
public sealed record AnalysisSaveInput(int BaseRevision, long? NormId, decimal CoefMaterial, decimal CoefLabor, decimal CoefEquipment,
    IReadOnlyList<AnalysisComponentInput>? Components);

public sealed record AnalysisSaveResult(AnalysisDto Analysis, BoqSheetRow Row, int ContentRevision, decimal TotalAmount);

/// <summary>A component proposed from a norm or a resource, with the price found in the BOQ's price books (<c>PriceMissing</c> when none has it).</summary>
public sealed record AnalysisDraftComponent(long ResourceId, string ComponentType, string ResourceCode, string ResourceName, string UomText,
    decimal? NormConsumption, decimal Consumption, string PriceMode, decimal? UnitPrice, long? PriceSetId, string? PriceSetCode, bool PriceMissing);

/// <summary>The analysis a norm gives (not saved): the screen shows it, the estimator adjusts it and saves.</summary>
public sealed record AnalysisDraft(long NormId, string NormCode, string NormSetCode, string WorkName, string NormUom, string? ItemUom, bool UomDiffers,
    IReadOnlyList<AnalysisDraftComponent> Components, UnitCost Cost, int MissingPrices);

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
    string? AdjustReason, int SortOrder);

public sealed record AnalysedComponentRow(long Id, long BoqItemId, long ResourceId, string ComponentType, decimal Consumption, decimal UnitPrice,
    string PriceMode, long? PriceSetId);

public sealed record ComponentPriceWrite(long Id, decimal UnitPrice, long PriceSetId, string PriceSetCode);

public interface IAnalysisRepository
{
    Task<AnalysisItemRow?> ItemAsync(long boqId, long itemId);
    Task<IReadOnlyList<AnalysisComponentDto>> ComponentsAsync(long itemId);
    Task<IReadOnlyList<ResourceRef>> ResourcesAsync(long tenantId, IReadOnlyCollection<long> ids);
    Task<IReadOnlyList<BoqPriceSourceDto>> PriceSourcesAsync(long boqId);
    Task ReplacePriceSourcesAsync(long tenantId, long boqId, IReadOnlyList<long> priceSetIds, long userId);
    /// <summary>For each resource, the price of the first book (in the given order) that has it.</summary>
    Task<IReadOnlyList<ResolvedPrice>> ResolvePricesAsync(IReadOnlyCollection<long> resourceIds, IReadOnlyList<long> priceSetIds);
    Task ReplaceComponentsAsync(long tenantId, long itemId, IReadOnlyList<AnalysisComponentWrite> components, long userId);
    Task SetItemAnalysisAsync(long itemId, string priceSource, long? normId, UnitCost? cost, decimal coefMaterial, decimal coefLabor, decimal coefEquipment,
        decimal unitPrice, long userId);
    Task<IReadOnlyList<AnalysisItemRow>> AnalysedItemsAsync(long boqId);
    Task<IReadOnlyList<AnalysedComponentRow>> AnalysedComponentsAsync(long boqId);
    Task UpdateComponentPricesAsync(IReadOnlyList<ComponentPriceWrite> rows, long userId);
}

/// <summary>
/// Unit price analysis of BOQ lines (docs/19 §5.6): components from a norm (or added by hand), prices from the price books applied to the BOQ in
/// priority order or typed with a reason, coefficients per cost element, repricing of the whole BOQ with a preview. A line priced by analysis gets its
/// unit price from the engine (<see cref="EstimateCalculator.UnitCost"/>); the sheet refuses a typed price on it.
/// Reading follows the BOQ access rules (est.boq.view + project / tender scope); writing needs an unlocked draft (est.boq.manage), checked again under
/// lock with the content revision the screen was showing. Norms and price books are read through <see cref="LibraryService"/> (est.library.view + scope).
/// </summary>
public sealed class UnitPriceAnalysisService(EstimateService estimates, IAnalysisRepository repo, IBoqSheetRepository sheets, IEstimateRepository boqs,
    LibraryService library, ICurrentUser me, IDbSession db, IAuditService audit)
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
        var norm = await library.NormAsync(input.NormId);
        if (norm.Components.Count == 0) throw new BusinessRuleException("NORM_EMPTY", "Định mức chưa có hao phí nào.");
        var prices = await PricesAsync(head.Id, norm.Components.Select(c => c.ResourceId).ToList());
        var comps = norm.Components.Select(c =>
        {
            prices.TryGetValue(c.ResourceId, out var p);
            return new AnalysisDraftComponent(c.ResourceId, c.ComponentType, c.ResourceCode, c.ResourceName, c.UomText, c.Consumption, c.Consumption,
                p is null ? "MANUAL" : "PRICESET", p?.UnitPrice, p?.PriceSetId, p?.SetCode, p is null);
        }).ToList();
        var cost = EstimateCalculator.UnitCost(comps.Select(c => new ComponentCost(c.ComponentType, c.Consumption, c.UnitPrice ?? 0)));
        var uomDiffers = item.UomCode is not null && !string.Equals(BoqReading.Fold(item.UomCode), BoqReading.Fold(norm.UomText), StringComparison.Ordinal);
        return new AnalysisDraft(norm.Id, norm.NormCode, norm.SetCode, norm.WorkName, norm.UomText, item.UomCode, uomDiffers, comps, cost,
            comps.Count(c => c.PriceMissing));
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
        if (input.NormId is { } normId && normId != item.NormId) _ = await library.NormAsync(normId);   // a new norm must be readable by the user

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
                if (!PriceModes.Contains(c.PriceMode)) throw Err("priceMode", "nguồn giá không hợp lệ.");
                if (c.Consumption < 0 || c.Consumption > MaxValue) throw Err("consumption", "hao phí không hợp lệ.");
                if (c.Consumption != Math.Round(c.Consumption, 6)) throw Err("consumption", "hao phí tối đa 6 chữ số thập phân.");
                if (c.NormConsumption is < 0 || c.NormConsumption > MaxValue || c.NormConsumption is { } nc && nc != Math.Round(nc, 6))
                    throw Err("normConsumption", "hao phí định mức không hợp lệ.");
                var adjust = Optional(c.AdjustReason, $"components[{i}].adjustReason", 500);
                if (c.NormConsumption is { } normC && normC != c.Consumption && adjust is null)
                    throw Err("adjustReason", $"{r.ResourceName}: hao phí khác định mức ({LibraryImportReader.FormatNumber(normC)}) – ghi lý do điều chỉnh.");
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
                writes.Add(new AnalysisComponentWrite(r.Id, c.ComponentType, r.ResourceCode, r.ResourceName, r.UomText, c.NormConsumption, c.Consumption,
                    price, c.PriceMode, setId, setCode, manual, adjust, (i + 1) * 10));
            }
        }
        UnitCost? cost = null;
        var unitPrice = item.UnitPrice;
        if (writes.Count > 0)
        {
            try
            {
                cost = EstimateCalculator.UnitCost(writes.Select(w => new ComponentCost(w.ComponentType, w.Consumption, w.UnitPrice)),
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
            Components: comps.Select(c => new NormComponentInput(c.ResourceId, c.ComponentType, c.Consumption, c.AdjustReason)).ToList()));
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
        for (var i = 0; i < ids.Count; i++)
        {
            var s = await library.PriceSetAsync(ids[i]);
            if (s.Status != "PUBLISHED")
                throw ValidationException.For($"priceSetIds[{i}]", $"Bộ giá {s.SetCode} chưa phát hành hoặc đã lưu trữ – chỉ áp dụng bộ giá đã phát hành.");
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
            foreach (var (item, cost) in plan.Items)
                if (cost.UnitPrice != item.UnitPrice || cost.Material != item.MaterialCost || cost.Labor != item.LaborCost || cost.Equipment != item.EquipmentCost)
                    await repo.SetItemAnalysisAsync(item.Id, "ANALYSIS", item.NormId, cost, item.CoefMaterial, item.CoefLabor, item.CoefEquipment, cost.UnitPrice,
                        me.UserId);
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
            : (await repo.ResolvePricesAsync(resourceIds, sources)).ToDictionary(p => p.ResourceId);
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
                costs.Add(new ComponentCost(c.ComponentType, c.Consumption, price));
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
        return (await repo.ResolvePricesAsync(resourceIds, sources)).ToDictionary(p => p.ResourceId);
    }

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
