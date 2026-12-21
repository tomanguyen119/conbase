using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Estimates;

/// <summary>A line of the estimate sheet (flat, compact – the screen virtualises thousands of them).</summary>
public sealed record BoqSheetRow(long Id, long? ParentItemId, string ItemNo, string ItemType, string? WorkCode, string Description, string? Specification,
    long? UomId, string? UomCode, decimal Quantity, decimal UnitPrice, decimal Amount, string QuantitySource, long? MaterialId, string? MaterialCode,
    long? CostCodeId, string? CostCode, long? WbsItemId, string? WbsCode, int SortOrder, string? Note, int TakeoffLines, string PriceSource = "MANUAL",
    int AnalysisComponents = 0);

public sealed record BoqSheet(long BoqId, string BoqNo, string BoqName, string BoqType, int VersionNo, string Status, bool Editable, int ContentRevision,
    int QuantityDecimals, decimal TotalAmount, string CurrencyCode, int Total, int Offset, IReadOnlyList<BoqSheetRow> Rows);

/// <summary>Head facts the sheet needs (currency, revision, totals) without loading the lines.</summary>
public sealed record BoqSheetHead(long Id, string BoqNo, string BoqName, string BoqType, int VersionNo, string Status, bool IsLocked, int ContentRevision,
    int QuantityDecimals, decimal TotalAmount, string CurrencyCode, long? EstimateFileId, string? VariantCode);

/// <summary>
/// A new or changed line of a batch. A new line has no <c>Id</c> and a client <c>Key</c>; its parent can be an existing line (<c>ParentItemId</c>) or a new
/// line of the same batch (<c>ParentKey</c>). The quantity of a line computed from takeoff cannot be changed here.
/// </summary>
public sealed record BoqSheetRowInput(long? Id, string? Key, long? ParentItemId, string? ParentKey, string ItemNo, string ItemType, string Description,
    string? Specification, long? UomId, decimal Quantity, decimal UnitPrice, long? MaterialId, long? CostCodeId, int SortOrder, long? WbsItemId = null,
    string? WorkCode = null, string? Note = null);

/// <summary><c>BaseRevision</c>: the content revision the screen was showing – a change by someone else in between is refused (409), never overwritten.</summary>
public sealed record BoqBatchInput(int BaseRevision, IReadOnlyList<BoqSheetRowInput>? Upserts, IReadOnlyList<long>? Deletes);

public sealed record BoqBatchResult(int ContentRevision, decimal TotalAmount, IReadOnlyList<BoqSheetRow> Rows, IReadOnlyList<long> Deleted,
    IReadOnlyDictionary<string, long> Keys);

public sealed record TakeoffLineDto(long Id, int SortOrder, string? Description, string? Formula, decimal? D1, decimal? D2, decimal? D3, decimal? Count,
    decimal Result, bool IsDeduction, string? Floor, string? Zone, string? SubZone, string? ComponentType, string? DrawingRef, string? Note);

public sealed record TakeoffDto(long BoqItemId, string ItemNo, string Description, string? UomCode, string QuantitySource, decimal Quantity,
    int QuantityDecimals, bool Editable, IReadOnlyList<TakeoffLineDto> Lines);

/// <summary>Replaces the whole takeoff of a line. No lines: the takeoff is removed and the line keeps its last quantity as a manual quantity.</summary>
public sealed record TakeoffSaveInput(int BaseRevision, IReadOnlyList<TakeoffLineInput>? Lines);

public sealed record TakeoffSaveResult(TakeoffDto Takeoff, BoqSheetRow Row, int ContentRevision, decimal TotalAmount);

public sealed record FormulaEvalInput(string? Formula, decimal? D1, decimal? D2, decimal? D3, decimal? N);
public sealed record FormulaEvalResult(bool Ok, decimal? Value, string? Error, int? Position, IReadOnlyList<string> Variables);

/// <remarks>V080: <c>Changes</c> names what differs on a matched line (QUANTITY, PRICE, DESCRIPTION, UOM, TYPE, WORK_CODE, NORM, PRICE_SOURCE, ANALYSIS,
/// TAKEOFF); <c>Resources</c> lists the unit price analysis components that differ.</remarks>
public sealed record BoqCompareRow(string Status, string ItemType, string ItemNo, string? WorkCode, string Description, string? UomCode,
    decimal? QuantityA, decimal? QuantityB, decimal? UnitPriceA, decimal? UnitPriceB, decimal? AmountA, decimal? AmountB, decimal DeltaQuantity,
    decimal DeltaAmount, long? ItemIdA, long? ItemIdB, IReadOnlyList<string>? Changes = null, string? NormA = null, string? NormB = null,
    string? PriceSourceA = null, string? PriceSourceB = null, int? TakeoffA = null, int? TakeoffB = null, IReadOnlyList<BoqCompareResourceDiff>? Resources = null);

/// <summary>A unit price analysis component that differs between the two lines (ADDED / REMOVED / CHANGED).</summary>
public sealed record BoqCompareResourceDiff(string Status, string ComponentType, string ResourceCode, string ResourceName, string UomText,
    decimal? ConsumptionA, decimal? ConsumptionB, decimal? UnitPriceA, decimal? UnitPriceB);

/// <summary>Amount of a top-level section on both sides (lines outside any section under an empty item number).</summary>
public sealed record BoqCompareSection(string ItemNo, string Description, decimal AmountA, decimal AmountB, decimal Delta);

/// <summary>Direct cost by element on both sides: material / labour / equipment from the unit price analysis, the rest of the lines as not analysed.</summary>
public sealed record BoqCompareElements(decimal MaterialA, decimal MaterialB, decimal LaborA, decimal LaborB, decimal EquipmentA, decimal EquipmentB,
    decimal NotAnalysedA, decimal NotAnalysedB);

/// <summary>A component of a line's unit price analysis as read for comparison.</summary>
public sealed record BoqCompareResource(long BoqItemId, long ResourceId, string ComponentType, string ResourceCode, string ResourceName, string UomText,
    decimal Consumption, decimal UnitPrice);

public sealed record BoqCompareSide(long Id, string BoqNo, string BoqName, string? VariantCode, int VersionNo, string Status, decimal TotalAmount, string CurrencyCode);

public sealed record BoqCompareResult(BoqCompareSide A, BoqCompareSide B, int Added, int Removed, int Changed, int Same, decimal DeltaTotal,
    IReadOnlyList<BoqCompareRow> Rows, IReadOnlyList<BoqCompareSection>? Sections = null, BoqCompareElements? Elements = null,
    IReadOnlyDictionary<string, int>? ChangeCounts = null);

/// <summary>A line as read for comparison (with the line it was copied from).</summary>
public sealed record BoqCompareItem(long Id, long? SourceItemId, string ItemNo, string ItemType, string? WorkCode, string Description, string? UomCode,
    decimal Quantity, decimal UnitPrice, decimal Amount, int SortOrder, long? ParentItemId = null, string PriceSource = "MANUAL", string? NormCode = null,
    decimal? MaterialCost = null, decimal? LaborCost = null, decimal? EquipmentCost = null, int TakeoffCount = 0, string? TakeoffSig = null);

/// <summary>A validated line written by a batch (D4-02: one statement per batch instead of one per line). <c>K</c>: position in the batch.</summary>
public sealed record BoqItemWrite(int K, long? Id, long? ParentItemId, string ItemNo, string ItemType, string Description, string? Specification, long? UomId,
    decimal Quantity, decimal UnitPrice, long? MaterialId, long? CostCodeId, int SortOrder, long? WbsItemId, string? WorkCode, string? Note)
{
    public static BoqItemWrite From(int k, long? id, BoqItemInput i, string? workCode, string? note) =>
        new(k, id, i.ParentItemId, i.ItemNo, i.ItemType, i.Description, i.Specification, i.UomId, i.Quantity, i.UnitPrice, i.MaterialId, i.CostCodeId, i.SortOrder,
            i.WbsItemId, workCode, note);
}

public interface IBoqSheetRepository
{
    Task<BoqSheetHead?> HeadAsync(long boqId);
    Task<(int Total, IReadOnlyList<BoqSheetRow> Rows)> RowsAsync(long boqId, int offset, int limit);
    Task<IReadOnlyList<BoqSheetRow>> RowsByIdsAsync(long boqId, IReadOnlyCollection<long> ids);
    /// <summary>Locks the BOQ row for the transaction and returns its revision when it is still an unlocked draft, null otherwise.</summary>
    Task<int?> LockDraftAsync(long boqId);
    /// <summary>Lines among <paramref name="ids"/> that another document refers to (contracts, purchasing, mapping, estimate lines, copies…).</summary>
    Task<IReadOnlyList<long>> ItemsInUseAsync(IReadOnlyCollection<long> ids);
    Task DeleteItemsAsync(long boqId, IReadOnlyCollection<long> ids);
    Task TemporaryItemNosAsync(long boqId, IReadOnlyCollection<long> ids);
    Task<long> InsertItemAsync(long tenantId, long boqId, BoqItemInput input, string? workCode, string? note, long userId);
    Task UpdateItemAsync(long boqId, long itemId, BoqItemInput input, string? workCode, string? note, long userId);
    /// <summary>Inserts the lines in one statement, in the order of <see cref="BoqItemWrite.K"/>; returns item number → new id.</summary>
    Task<IReadOnlyDictionary<string, long>> InsertItemsAsync(long tenantId, long boqId, IReadOnlyList<BoqItemWrite> rows, long userId);
    /// <summary>Updates the lines (by <see cref="BoqItemWrite.Id"/>) in one statement.</summary>
    Task UpdateItemsAsync(long boqId, IReadOnlyList<BoqItemWrite> rows, long userId);
    Task<IReadOnlyList<TakeoffLineDto>> TakeoffAsync(long itemId);
    Task<IReadOnlyList<(long BoqItemId, TakeoffLineDto Line)>> AllTakeoffAsync(long boqId);
    Task ReplaceTakeoffAsync(long tenantId, long itemId, IReadOnlyList<(TakeoffLineInput Line, decimal Result)> lines, long userId);
    Task SetQuantityAsync(long itemId, decimal quantity, string source, long userId);
    Task<IReadOnlyList<BoqCompareItem>> CompareItemsAsync(long boqId);
    Task<IReadOnlyList<BoqCompareResource>> CompareResourcesAsync(long boqId);
}

/// <summary>
/// The estimate sheet (docs/19 §5.12, risks R4/R5): paged reading, batch saving in one transaction with an optimistic revision check, quantity takeoff
/// with formulas, comparison of two versions / variants. Every call goes through the BOQ access checks of <see cref="EstimateService"/> (permission +
/// project / tender scope, 404 outside it); writes need an unlocked draft, checked again under lock inside the transaction.
/// </summary>
public sealed class BoqSheetService(EstimateService estimates, IEstimateRepository boqs, IBoqSheetRepository repo, ICurrentUser me, IDbSession db,
    IAuditService audit, IAuthorizationService authz)
{
    public const int MaxBatch = 5000;
    /// <summary>Most lines of one read. A larger estimate is read in pages (offset / limit) – <c>Total</c> tells the client how many there are.</summary>
    public const int MaxPage = 50_000;

    public async Task<BoqSheet> SheetAsync(long boqId, int offset = 0, int limit = MaxPage)
    {
        var access = await estimates.ViewableAsync(boqId);
        if (offset < 0) throw ValidationException.For("offset", "Vị trí không hợp lệ.");
        if (limit is < 1 or > MaxPage) throw ValidationException.For("limit", "Mỗi lần đọc từ 1 đến 50.000 dòng.");
        var h = (await repo.HeadAsync(access.Id))!;
        var (total, rows) = await repo.RowsAsync(access.Id, offset, limit);
        var editable = h.Status == BoqStatus.Draft && !h.IsLocked;
        return new BoqSheet(h.Id, h.BoqNo, h.BoqName, h.BoqType, h.VersionNo, h.Status, editable, h.ContentRevision, h.QuantityDecimals, h.TotalAmount,
            h.CurrencyCode, total, offset, rows);
    }

    /// <summary>Saves many new / changed / deleted lines at once: all or nothing, one recalculation, one audit entry.</summary>
    public async Task<BoqBatchResult> SaveBatchAsync(long boqId, BoqBatchInput input)
    {
        var head = await estimates.EditableHeadAsync(boqId);
        var upserts = input.Upserts ?? [];
        var deletes = (input.Deletes ?? []).Distinct().ToList();
        if (upserts.Count == 0 && deletes.Count == 0) throw ValidationException.For("upserts", "Không có thay đổi để lưu.");
        if (upserts.Count > MaxBatch || deletes.Count > MaxBatch) throw ValidationException.For("upserts", $"Tối đa {MaxBatch:N0} dòng mỗi lần lưu.");

        var lookups = await estimates.LookupsAsync(head, upserts.Select(ToItemInput));
        var existing = lookups.ItemTypes.Keys.ToHashSet();
        var noOf = lookups.ItemNos.ToDictionary(kv => kv.Value, kv => kv.Key);
        var current = await CurrentRowsAsync(head.Id, upserts.Where(u => u.Id is not null).Select(u => u.Id!.Value).ToList());

        // ---- deletes: lines of this BOQ, not referred to elsewhere, children deleted with them or kept elsewhere
        foreach (var id in deletes)
            if (!existing.Contains(id)) throw ValidationException.For("deletes", $"Dòng {id} không thuộc BOQ.");
        var deleteSet = deletes.ToHashSet();
        var updatedIds = upserts.Where(u => u.Id is not null).Select(u => u.Id!.Value).ToHashSet();
        if (updatedIds.Overlaps(deleteSet)) throw ValidationException.For("deletes", "Một dòng vừa sửa vừa xóa trong cùng lần lưu.");
        if (deletes.Count > 0)
        {
            var inUse = await repo.ItemsInUseAsync(deletes);
            if (inUse.Count > 0)
            {
                var nos = lookups.ItemNos.Where(kv => inUse.Contains(kv.Value)).Select(kv => kv.Key).Take(5);
                throw new BusinessRuleException("ITEM_IN_USE", $"Dòng {string.Join(", ", nos)} đã được dùng ở chứng từ khác (hợp đồng, mua hàng, ánh xạ, phiên bản sau…) – không xóa được.");
            }
            foreach (var id in deletes)
            {
                lookups.ItemNos.Remove(noOf[id]);
                lookups.ItemTypes.Remove(id);
                lookups.Parents.Remove(id);
            }
        }

        // ---- validate the final state in memory: numbers unique, parents exist and are sections, no loop
        var keys = new Dictionary<string, long>(StringComparer.Ordinal);
        var tempIds = new Dictionary<string, long>(StringComparer.Ordinal);
        long nextTemp = -1;
        foreach (var u in upserts)
        {
            if (u.Id is { } id)
            {
                if (!lookups.ItemTypes.ContainsKey(id)) throw ValidationException.For("upserts", $"Dòng {id} không thuộc BOQ.");
                if (noOf.TryGetValue(id, out var old) && lookups.ItemNos.TryGetValue(old, out var holder) && holder == id) lookups.ItemNos.Remove(old);
            }
            else
            {
                var key = (u.Key ?? "").Trim();
                if (key.Length is 0 or > 64) throw ValidationException.For("upserts", "Dòng mới cần mã tạm (key).");
                if (!tempIds.TryAdd(key, nextTemp--)) throw ValidationException.For("upserts", $"Mã tạm {key} bị trùng.");
            }
        }
        // new lines take temporary negative ids so the validator can check parents among them
        var cleaned = new List<(BoqSheetRowInput Raw, BoqItemInput Clean, long Id)>(upserts.Count);
        var row = 0;
        foreach (var u in upserts)
        {
            row++;
            var id = u.Id ?? tempIds[u.Key!.Trim()];
            long? parent = u.ParentItemId;
            if (u.ParentKey is { Length: > 0 } pk)
            {
                if (!tempIds.TryGetValue(pk.Trim(), out var p)) throw EstimateService.RowError(row, ValidationException.For("parentKey", "Hạng mục cha mới không có trong lần lưu."));
                parent = p;
            }
            if (parent is { } pid && deleteSet.Contains(pid)) throw EstimateService.RowError(row, ValidationException.For("parentItemId", "Hạng mục cha đang bị xóa."));
            lookups.ItemTypes[id] = u.ItemType;
            lookups.Parents[id] = parent;
            var itemInput = ToItemInput(u) with { ParentItemId = parent };
            cleaned.Add((u, itemInput, id));
        }
        var withChildren = lookups.Parents.Values.Where(v => v is not null).Select(v => v!.Value).ToHashSet();
        var finalCleaned = new List<(BoqSheetRowInput Raw, BoqItemInput Clean, long Id, string? WorkCode, string? Note)>(cleaned.Count);
        row = 0;
        foreach (var (raw, itemInput, id) in cleaned)
        {
            row++;
            BoqItemInput clean;
            string? workCode, note;
            try
            {
                clean = EstimateService.ValidateItem(head, itemInput, id, lookups);
                workCode = CleanWorkCode(raw.WorkCode);
                note = AdminService.Optional(raw.Note, "note", 1000);
            }
            catch (ValidationException ex) { throw EstimateService.RowError(row, ex); }
            if (raw.Id is { } existingId && current.TryGetValue(existingId, out var before) && before.QuantitySource == "TAKEOFF")
            {
                if (clean.ItemType == "SECTION")
                    throw EstimateService.RowError(row, ValidationException.For("itemType", "Dòng có diễn giải khối lượng – xóa diễn giải trước khi đổi thành hạng mục."));
                if (clean.Quantity != before.Quantity)
                    throw EstimateService.RowError(row, ValidationException.For("quantity", "Khối lượng lấy từ diễn giải khối lượng – sửa ở bảng diễn giải."));
            }
            if (raw.Id is { } analysedId && current.TryGetValue(analysedId, out var priced) && priced.PriceSource == "ANALYSIS"
                && (clean.UnitPrice != priced.UnitPrice || clean.ItemType == "SECTION"))
                throw EstimateService.RowError(row, ValidationException.For("unitPrice",
                    "Đơn giá lấy từ phân tích đơn giá – sửa ở bảng phân tích (hoặc bỏ phân tích)."));
            if (raw.Id is { } changedId && current.TryGetValue(changedId, out var was) && was.ItemType == "SECTION" && clean.ItemType != "SECTION"
                && withChildren.Contains(changedId))
                throw EstimateService.RowError(row, ValidationException.For("itemType", "Hạng mục đang chứa dòng con – không đổi loại được."));
            lookups.ItemNos[clean.ItemNo] = id;
            finalCleaned.Add((raw, clean, id, workCode, note));
        }
        // a deleted section must not leave children behind
        foreach (var id in deletes)
            if (withChildren.Contains(id)) throw new BusinessRuleException("SECTION_HAS_CHILDREN", "Hạng mục đang xóa còn dòng con – xóa hoặc chuyển dòng con cùng lúc.");

        // ---- apply
        var changedIds = new List<long>();
        await db.InTransactionAsync(async () =>
        {
            var revision = await repo.LockDraftAsync(head.Id)
                ?? throw new BusinessRuleException("BOQ_LOCKED", "BOQ đã duyệt/khóa – hãy tạo phiên bản mới để điều chỉnh.");
            if (revision != input.BaseRevision)
                throw new ConflictException("BOQ vừa được người khác thay đổi. Tải lại bảng để xem số liệu mới nhất rồi nhập lại.", "CONCURRENCY_CONFLICT");
            if (deletes.Count > 0) await repo.DeleteItemsAsync(head.Id, deletes);
            // renamed lines first take a temporary number, so swapping two numbers in one batch never collides
            var renamed = finalCleaned.Where(x => x.Raw.Id is not null && current[x.Id].ItemNo != x.Clean.ItemNo).Select(x => x.Id).ToList();
            if (renamed.Count > 0) await repo.TemporaryItemNosAsync(head.Id, renamed);
            var realIds = new Dictionary<long, long>();
            long? Real(long? id) => id is { } v && v < 0 ? realIds[v] : id;
            // parents before children: new lines whose parent is new wait for the level that inserts the parent (usually two levels: sections, lines).
            // D4-02: each level is one INSERT and one UPDATE statement (5 000 lines were 5 000 round trips inside the transaction).
            var pending = finalCleaned;
            while (pending.Count > 0)
            {
                var deferred = new List<(BoqSheetRowInput Raw, BoqItemInput Clean, long Id, string? WorkCode, string? Note)>();
                var inserts = new List<(BoqItemWrite Write, long TempId, string Key)>();
                var updates = new List<BoqItemWrite>();
                foreach (var x in pending)
                {
                    if (x.Clean.ParentItemId is { } p && p < 0 && !realIds.ContainsKey(p)) { deferred.Add(x); continue; }
                    var clean = x.Clean with { ParentItemId = Real(x.Clean.ParentItemId) };
                    if (x.Raw.Id is { } id)
                    {
                        updates.Add(BoqItemWrite.From(updates.Count, id, clean, x.WorkCode, x.Note));
                        changedIds.Add(id);
                    }
                    else inserts.Add((BoqItemWrite.From(inserts.Count, null, clean, x.WorkCode, x.Note), x.Id, x.Raw.Key!.Trim()));
                }
                if (deferred.Count == pending.Count) throw ValidationException.For("upserts", "Quan hệ cha – con của các dòng mới không hợp lệ.");
                await repo.UpdateItemsAsync(head.Id, updates, me.UserId);
                var newIds = await repo.InsertItemsAsync(me.TenantId, head.Id, inserts.Select(x => x.Write).ToList(), me.UserId);
                foreach (var (write, tempId, key) in inserts)
                {
                    var newId = newIds[write.ItemNo];
                    realIds[tempId] = newId;
                    keys[key] = newId;
                    changedIds.Add(newId);
                }
                pending = deferred;
            }
            await boqs.RecalculateAsync(head.Id);
            await audit.WriteAsync("SAVE_SHEET", "est.Boq", head.Id, null, new
            {
                inserted = keys.Count, updated = changedIds.Count - keys.Count, deleted = deletes.Count, deletedIds = deletes.Take(200),
                baseRevision = input.BaseRevision,
            });
        });
        var h = (await repo.HeadAsync(head.Id))!;
        return new BoqBatchResult(h.ContentRevision, h.TotalAmount, await repo.RowsByIdsAsync(head.Id, changedIds), deletes, keys);
    }

    public async Task<TakeoffDto> TakeoffAsync(long boqId, long itemId)
    {
        var head = await estimates.ViewableAsync(boqId);
        var h = (await repo.HeadAsync(head.Id))!;
        var item = (await repo.RowsByIdsAsync(head.Id, [itemId])).FirstOrDefault() ?? throw new NotFoundException("Dòng BOQ", itemId);
        return await TakeoffDtoAsync(h, item);
    }

    /// <summary>Replaces the takeoff of a line, recomputes the line quantity (rounded to the BOQ's quantity decimals) and the BOQ total.</summary>
    public async Task<TakeoffSaveResult> SaveTakeoffAsync(long boqId, long itemId, TakeoffSaveInput input)
    {
        var head = await estimates.EditableHeadAsync(boqId);
        var item = (await repo.RowsByIdsAsync(head.Id, [itemId])).FirstOrDefault() ?? throw new NotFoundException("Dòng BOQ", itemId);
        if (item.ItemType == "SECTION") throw new BusinessRuleException("SECTION_NO_TAKEOFF", "Hạng mục (SECTION) không có diễn giải khối lượng.");
        var lines = (input.Lines ?? []).Select((l, i) => CleanTakeoffLine(l, i)).ToList();
        IReadOnlyList<decimal> results;
        decimal quantity;
        try { (results, quantity) = TakeoffCalculator.Calculate(lines, head.QuantityDecimals); }
        catch (TakeoffException ex) { throw ValidationException.For($"lines[{ex.Line}].{ex.Field}", $"Dòng diễn giải {ex.Line + 1}: {ex.Message}"); }
        if (quantity * item.UnitPrice > 999_999_999_999_999m) throw ValidationException.For("lines", "Thành tiền quá lớn.");
        await db.InTransactionAsync(async () =>
        {
            var revision = await repo.LockDraftAsync(head.Id)
                ?? throw new BusinessRuleException("BOQ_LOCKED", "BOQ đã duyệt/khóa – hãy tạo phiên bản mới để điều chỉnh.");
            if (revision != input.BaseRevision)
                throw new ConflictException("BOQ vừa được người khác thay đổi. Tải lại để xem số liệu mới nhất.", "CONCURRENCY_CONFLICT");
            await repo.ReplaceTakeoffAsync(me.TenantId, itemId, lines.Select((l, i) => (l, results[i])).ToList(), me.UserId);
            if (lines.Count > 0) await repo.SetQuantityAsync(itemId, quantity, "TAKEOFF", me.UserId);
            else await repo.SetQuantityAsync(itemId, item.Quantity, "MANUAL", me.UserId);
            await boqs.RecalculateAsync(head.Id);
            await audit.WriteAsync("SAVE_TAKEOFF", "est.Boq", head.Id, new { itemId, item.Quantity, item.QuantitySource },
                new { itemId, lines = lines.Count, quantity = lines.Count > 0 ? quantity : item.Quantity });
        });
        var h = (await repo.HeadAsync(head.Id))!;
        var row = (await repo.RowsByIdsAsync(head.Id, [itemId])).Single();
        return new TakeoffSaveResult(await TakeoffDtoAsync(h, row), row, h.ContentRevision, h.TotalAmount);
    }

    /// <summary>Checks a formula and returns its value for the given dimensions (no data is read or written).</summary>
    public async Task<FormulaEvalResult> EvaluateAsync(FormulaEvalInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Estimate.BoqView);
        IReadOnlyList<string> vars;
        try { vars = FormulaEvaluator.Variables(input.Formula); }
        catch (TakeoffFormulaException ex) { return new FormulaEvalResult(false, null, ex.Message, ex.Position, []); }
        try
        {
            var v = FormulaEvaluator.Evaluate(input.Formula, new Dictionary<string, decimal?>
            {
                ["D1"] = input.D1, ["D2"] = input.D2, ["D3"] = input.D3, ["N"] = input.N,
            });
            return new FormulaEvalResult(true, Math.Round(v, 6, MidpointRounding.AwayFromZero), null, null, vars);
        }
        catch (TakeoffFormulaException ex) { return new FormulaEvalResult(false, null, ex.Message, ex.Position < 0 ? null : ex.Position, vars); }
    }

    /// <summary>
    /// Compares two BOQs (versions of a chain or variants of a dossier): quantity, unit price, amount per line. Lines are matched by copy lineage first
    /// (a version's line points to the line it was copied from), then by item number. V080: per line what changed (norm, price source, analysis
    /// components, quantity takeoff besides quantity / price / text), totals by top-level section and by cost element.
    /// </summary>
    public async Task<BoqCompareResult> CompareAsync(long boqIdA, long boqIdB)
    {
        if (boqIdA == boqIdB) throw ValidationException.For("b", "Chọn hai BOQ khác nhau để so sánh.");
        var a = await estimates.ViewableAsync(boqIdA);
        var b = await estimates.ViewableAsync(boqIdB);
        var ha = (await repo.HeadAsync(a.Id))!;
        var hb = (await repo.HeadAsync(b.Id))!;
        if (ha.CurrencyCode != hb.CurrencyCode) throw new BusinessRuleException("CURRENCY_MISMATCH", "Hai BOQ khác loại tiền – không so sánh trực tiếp được.");
        var itemsA = await repo.CompareItemsAsync(a.Id);
        var itemsB = await repo.CompareItemsAsync(b.Id);
        var rows = Compare(itemsA, itemsB, await repo.CompareResourcesAsync(a.Id), await repo.CompareResourcesAsync(b.Id));
        var lines = rows.Where(r => r.ItemType != "SECTION").ToList();
        var counts = lines.SelectMany(r => r.Changes ?? []).GroupBy(c => c).ToDictionary(g => g.Key, g => g.Count());
        return new BoqCompareResult(Side(ha), Side(hb), lines.Count(r => r.Status == "ADDED"), lines.Count(r => r.Status == "REMOVED"),
            lines.Count(r => r.Status == "CHANGED"), lines.Count(r => r.Status == "SAME"), hb.TotalAmount - ha.TotalAmount, rows,
            Sections(itemsA, itemsB, rows), Elements(itemsA, itemsB), counts);
    }

    /// <summary>Amount of every top-level section on both sides; sections are paired by the line matching of <see cref="Compare"/>.</summary>
    public static IReadOnlyList<BoqCompareSection> Sections(IReadOnlyList<BoqCompareItem> a, IReadOnlyList<BoqCompareItem> b, IReadOnlyList<BoqCompareRow> rows)
    {
        static Dictionary<long, decimal> ByRoot(IReadOnlyList<BoqCompareItem> items)
        {
            var byId = items.ToDictionary(x => x.Id);
            var sums = new Dictionary<long, decimal>();
            foreach (var x in items.Where(x => x.ItemType != "SECTION"))
            {
                var root = x; var guard = 0;
                while (root.ParentItemId is { } p && byId.TryGetValue(p, out var parent) && guard++ < 64) root = parent;
                var key = root.ItemType == "SECTION" ? root.Id : 0;
                sums[key] = sums.GetValueOrDefault(key) + x.Amount;
            }
            return sums;
        }
        var sumA = ByRoot(a);
        var sumB = ByRoot(b);
        var rootsA = a.Where(x => x.ItemType == "SECTION" && x.ParentItemId is null).Select(x => x.Id).ToHashSet();
        var rootsB = b.Where(x => x.ItemType == "SECTION" && x.ParentItemId is null).Select(x => x.Id).ToHashSet();
        var list = new List<BoqCompareSection>();
        foreach (var r in rows.Where(r => r.ItemType == "SECTION"))
        {
            var inA = r.ItemIdA is { } ia && rootsA.Contains(ia);
            var inB = r.ItemIdB is { } ib && rootsB.Contains(ib);
            if (!inA && !inB) continue;
            var va = inA ? sumA.GetValueOrDefault(r.ItemIdA!.Value) : 0m;
            var vb = inB ? sumB.GetValueOrDefault(r.ItemIdB!.Value) : 0m;
            list.Add(new BoqCompareSection(r.ItemNo, r.Description, va, vb, vb - va));
        }
        var looseA = sumA.GetValueOrDefault(0);
        var looseB = sumB.GetValueOrDefault(0);
        if (looseA != 0 || looseB != 0) list.Add(new BoqCompareSection("", "Không thuộc hạng mục", looseA, looseB, looseB - looseA));
        return list;
    }

    /// <summary>Direct cost by element: quantity × unit cost of each element for analysed lines, the amount of the other lines as not analysed.</summary>
    public static BoqCompareElements Elements(IReadOnlyList<BoqCompareItem> a, IReadOnlyList<BoqCompareItem> b)
    {
        static (decimal M, decimal L, decimal E, decimal N) Sum(IReadOnlyList<BoqCompareItem> items)
        {
            decimal m = 0, l = 0, e = 0, n = 0;
            foreach (var x in items.Where(x => x.ItemType != "SECTION"))
            {
                if (x.PriceSource == "ANALYSIS" && (x.MaterialCost ?? 0) + (x.LaborCost ?? 0) + (x.EquipmentCost ?? 0) != 0)
                {
                    var dm = Math.Round(x.Quantity * (x.MaterialCost ?? 0), 0, MidpointRounding.AwayFromZero);
                    var dl = Math.Round(x.Quantity * (x.LaborCost ?? 0), 0, MidpointRounding.AwayFromZero);
                    var de = Math.Round(x.Quantity * (x.EquipmentCost ?? 0), 0, MidpointRounding.AwayFromZero);
                    m += dm; l += dl; e += de;
                    n += x.Amount - dm - dl - de; // rounding of the line stays visible instead of disappearing
                }
                else n += x.Amount;
            }
            return (m, l, e, n);
        }
        var sa = Sum(a);
        var sb = Sum(b);
        return new BoqCompareElements(sa.M, sb.M, sa.L, sb.L, sa.E, sb.E, sa.N, sb.N);
    }

    /// <summary>Pure comparison (unit-tested): rows in the order of B, then lines only in A.</summary>
    public static IReadOnlyList<BoqCompareRow> Compare(IReadOnlyList<BoqCompareItem> a, IReadOnlyList<BoqCompareItem> b,
        IReadOnlyList<BoqCompareResource>? resourcesA = null, IReadOnlyList<BoqCompareResource>? resourcesB = null)
    {
        var resA = (resourcesA ?? []).ToLookup(r => r.BoqItemId);
        var resB = (resourcesB ?? []).ToLookup(r => r.BoqItemId);
        var byIdA = a.ToDictionary(x => x.Id);
        var matched = new Dictionary<long, BoqCompareItem>(); // B id → A line
        var usedA = new HashSet<long>();
        foreach (var x in b)
            if (x.SourceItemId is { } src && byIdA.TryGetValue(src, out var ya) && usedA.Add(ya.Id)) matched[x.Id] = ya;
        var bySourceA = a.Where(x => x.SourceItemId is not null).GroupBy(x => x.SourceItemId!.Value).ToDictionary(g => g.Key, g => g.First());
        foreach (var x in b)
            if (!matched.ContainsKey(x.Id) && bySourceA.TryGetValue(x.Id, out var ya) && usedA.Add(ya.Id)) matched[x.Id] = ya;
        var byNoA = a.Where(x => !usedA.Contains(x.Id)).GroupBy(x => x.ItemNo, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        foreach (var x in b)
            if (!matched.ContainsKey(x.Id) && byNoA.TryGetValue(x.ItemNo, out var ya) && usedA.Add(ya.Id)) matched[x.Id] = ya;

        var rows = new List<BoqCompareRow>(a.Count + b.Count);
        foreach (var x in b.OrderBy(x => x.SortOrder).ThenBy(x => x.ItemNo, StringComparer.Ordinal).ThenBy(x => x.Id))
        {
            if (matched.TryGetValue(x.Id, out var y))
            {
                var diffs = ResourceDiffs(resA[y.Id].ToList(), resB[x.Id].ToList());
                var changes = Changes(y, x, diffs.Count > 0);
                rows.Add(new BoqCompareRow(changes.Count == 0 ? "SAME" : "CHANGED", x.ItemType, x.ItemNo, x.WorkCode, x.Description, x.UomCode, y.Quantity,
                    x.Quantity, y.UnitPrice, x.UnitPrice, y.Amount, x.Amount, x.Quantity - y.Quantity, x.Amount - y.Amount, y.Id, x.Id, changes, y.NormCode,
                    x.NormCode, y.PriceSource, x.PriceSource, y.TakeoffCount, x.TakeoffCount, diffs.Count > 0 ? diffs : null));
            }
            else
                rows.Add(new BoqCompareRow("ADDED", x.ItemType, x.ItemNo, x.WorkCode, x.Description, x.UomCode, null, x.Quantity, null, x.UnitPrice, null,
                    x.Amount, x.Quantity, x.Amount, null, x.Id, null, null, x.NormCode, null, x.PriceSource, null, x.TakeoffCount));
        }
        foreach (var y in a.Where(y => !usedA.Contains(y.Id)).OrderBy(y => y.SortOrder).ThenBy(y => y.ItemNo, StringComparer.Ordinal))
            rows.Add(new BoqCompareRow("REMOVED", y.ItemType, y.ItemNo, y.WorkCode, y.Description, y.UomCode, y.Quantity, null, y.UnitPrice, null, y.Amount,
                null, -y.Quantity, -y.Amount, y.Id, null, null, y.NormCode, null, y.PriceSource, null, y.TakeoffCount, null));
        return rows;
    }

    /// <summary>What differs between a line of A (<paramref name="y"/>) and its match in B (<paramref name="x"/>).</summary>
    public static IReadOnlyList<string> Changes(BoqCompareItem y, BoqCompareItem x, bool analysisDiffers)
    {
        var c = new List<string>();
        if (y.Quantity != x.Quantity) c.Add("QUANTITY");
        if (y.UnitPrice != x.UnitPrice) c.Add("PRICE");
        if (y.Description != x.Description) c.Add("DESCRIPTION");
        if (y.UomCode != x.UomCode) c.Add("UOM");
        if (y.ItemType != x.ItemType) c.Add("TYPE");
        if (y.WorkCode != x.WorkCode) c.Add("WORK_CODE");
        if (y.NormCode != x.NormCode) c.Add("NORM");
        if (y.PriceSource != x.PriceSource) c.Add("PRICE_SOURCE");
        if (analysisDiffers) c.Add("ANALYSIS");
        if (y.TakeoffCount != x.TakeoffCount || y.TakeoffSig != x.TakeoffSig) c.Add("TAKEOFF");
        return c;
    }

    /// <summary>Analysis components of two matched lines, paired by resource: added, removed, or changed consumption / unit price.</summary>
    public static IReadOnlyList<BoqCompareResourceDiff> ResourceDiffs(IReadOnlyList<BoqCompareResource> a, IReadOnlyList<BoqCompareResource> b)
    {
        var byA = a.GroupBy(r => r.ResourceId).ToDictionary(g => g.Key, g => g.First());
        var list = new List<BoqCompareResourceDiff>();
        var seen = new HashSet<long>();
        foreach (var r in b)
        {
            if (!seen.Add(r.ResourceId)) continue;
            if (byA.TryGetValue(r.ResourceId, out var o))
            {
                if (o.Consumption != r.Consumption || o.UnitPrice != r.UnitPrice)
                    list.Add(new BoqCompareResourceDiff("CHANGED", r.ComponentType, r.ResourceCode, r.ResourceName, r.UomText, o.Consumption, r.Consumption,
                        o.UnitPrice, r.UnitPrice));
            }
            else list.Add(new BoqCompareResourceDiff("ADDED", r.ComponentType, r.ResourceCode, r.ResourceName, r.UomText, null, r.Consumption, null, r.UnitPrice));
        }
        foreach (var o in a.Where(o => !seen.Contains(o.ResourceId)).GroupBy(o => o.ResourceId).Select(g => g.First()))
            list.Add(new BoqCompareResourceDiff("REMOVED", o.ComponentType, o.ResourceCode, o.ResourceName, o.UomText, o.Consumption, null, o.UnitPrice, null));
        return list;
    }

    /// <summary>Head, lines and takeoff of a BOQ for the Excel export (view permission + scope).</summary>
    public async Task<(BoqSheet Sheet, IReadOnlyList<(long BoqItemId, TakeoffLineDto Line)> Takeoff)> ExportDataAsync(long boqId, bool withTakeoff)
    {
        var sheet = await SheetAsync(boqId);
        // D4-02: an unpaged read stops at MaxPage lines; the export holds every line (a 100 000-line estimate lost half of them)
        if (sheet.Rows.Count < sheet.Total)
        {
            var rows = new List<BoqSheetRow>(sheet.Total);
            rows.AddRange(sheet.Rows);
            while (rows.Count < sheet.Total)
            {
                var (_, page) = await repo.RowsAsync(sheet.BoqId, rows.Count, MaxPage);
                if (page.Count == 0) break;
                rows.AddRange(page);
            }
            sheet = sheet with { Rows = rows };
        }
        await audit.WriteAsync("EXPORT", "est.Boq", sheet.BoqId, null, new { rows = sheet.Rows.Count, withTakeoff, sheet.ContentRevision });
        return (sheet, withTakeoff ? await repo.AllTakeoffAsync(sheet.BoqId) : []);
    }

    // ------------------------------------------------------------ helpers
    private static BoqCompareSide Side(BoqSheetHead h) => new(h.Id, h.BoqNo, h.BoqName, h.VariantCode, h.VersionNo, h.Status, h.TotalAmount, h.CurrencyCode);

    private async Task<TakeoffDto> TakeoffDtoAsync(BoqSheetHead h, BoqSheetRow item) =>
        new(item.Id, item.ItemNo, item.Description, item.UomCode, item.QuantitySource, item.Quantity, h.QuantityDecimals,
            h.Status == BoqStatus.Draft && !h.IsLocked && item.ItemType != "SECTION", await repo.TakeoffAsync(item.Id));

    private async Task<Dictionary<long, BoqSheetRow>> CurrentRowsAsync(long boqId, IReadOnlyCollection<long> ids) =>
        ids.Count == 0 ? [] : (await repo.RowsByIdsAsync(boqId, ids)).ToDictionary(r => r.Id);

    private static BoqItemInput ToItemInput(BoqSheetRowInput u) =>
        new(u.ParentItemId, u.ItemNo, u.ItemType, u.Description, u.Specification, u.UomId, u.Quantity, u.UnitPrice, u.MaterialId, u.CostCodeId, u.SortOrder,
            u.WbsItemId);

    private static string? CleanWorkCode(string? code)
    {
        var c = AdminService.Optional(code, "workCode", 50);
        return c?.ToUpperInvariant();
    }

    private static TakeoffLineInput CleanTakeoffLine(TakeoffLineInput l, int index)
    {
        try
        {
            return l with
            {
                Description = AdminService.Optional(l.Description, "description", 500),
                Formula = AdminService.Optional(l.Formula, "formula", FormulaEvaluator.MaxLength),
                Floor = AdminService.Optional(l.Floor, "floor", 100), Zone = AdminService.Optional(l.Zone, "zone", 100),
                SubZone = AdminService.Optional(l.SubZone, "subZone", 100), ComponentType = AdminService.Optional(l.ComponentType, "componentType", 100),
                DrawingRef = AdminService.Optional(l.DrawingRef, "drawingRef", 255), Note = AdminService.Optional(l.Note, "note", 1000),
            };
        }
        catch (ValidationException ex)
        {
            throw new ValidationException($"Dòng diễn giải {index + 1}: {ex.Message}",
                ex.Details?.ToDictionary(d => $"lines[{index}].{d.Key}", d => d.Value));
        }
    }
}
