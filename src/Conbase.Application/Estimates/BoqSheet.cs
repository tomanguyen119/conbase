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

public sealed record BoqCompareRow(string Status, string ItemType, string ItemNo, string? WorkCode, string Description, string? UomCode,
    decimal? QuantityA, decimal? QuantityB, decimal? UnitPriceA, decimal? UnitPriceB, decimal? AmountA, decimal? AmountB, decimal DeltaQuantity,
    decimal DeltaAmount, long? ItemIdA, long? ItemIdB);

public sealed record BoqCompareSide(long Id, string BoqNo, string BoqName, string? VariantCode, int VersionNo, string Status, decimal TotalAmount, string CurrencyCode);

public sealed record BoqCompareResult(BoqCompareSide A, BoqCompareSide B, int Added, int Removed, int Changed, int Same, decimal DeltaTotal,
    IReadOnlyList<BoqCompareRow> Rows);

/// <summary>A line as read for comparison (with the line it was copied from).</summary>
public sealed record BoqCompareItem(long Id, long? SourceItemId, string ItemNo, string ItemType, string? WorkCode, string Description, string? UomCode,
    decimal Quantity, decimal UnitPrice, decimal Amount, int SortOrder);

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
    Task<IReadOnlyList<TakeoffLineDto>> TakeoffAsync(long itemId);
    Task<IReadOnlyList<(long BoqItemId, TakeoffLineDto Line)>> AllTakeoffAsync(long boqId);
    Task ReplaceTakeoffAsync(long tenantId, long itemId, IReadOnlyList<(TakeoffLineInput Line, decimal Result)> lines, long userId);
    Task SetQuantityAsync(long itemId, decimal quantity, string source, long userId);
    Task<IReadOnlyList<BoqCompareItem>> CompareItemsAsync(long boqId);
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

    public async Task<BoqSheet> SheetAsync(long boqId, int offset = 0, int limit = 50_000)
    {
        var access = await estimates.ViewableAsync(boqId);
        if (offset < 0) throw ValidationException.For("offset", "Vị trí không hợp lệ.");
        if (limit is < 1 or > 50_000) throw ValidationException.For("limit", "Mỗi lần đọc từ 1 đến 50.000 dòng.");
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
            // parents before children: new sections are inserted in the order given, and a child that comes before its new parent is inserted after it
            var pending = finalCleaned;
            while (pending.Count > 0)
            {
                var deferred = new List<(BoqSheetRowInput Raw, BoqItemInput Clean, long Id, string? WorkCode, string? Note)>();
                foreach (var x in pending)
                {
                    if (x.Clean.ParentItemId is { } p && p < 0 && !realIds.ContainsKey(p)) { deferred.Add(x); continue; }
                    var clean = x.Clean with { ParentItemId = Real(x.Clean.ParentItemId) };
                    if (x.Raw.Id is { } id)
                    {
                        await repo.UpdateItemAsync(head.Id, id, clean, x.WorkCode, x.Note, me.UserId);
                        changedIds.Add(id);
                    }
                    else
                    {
                        var newId = await repo.InsertItemAsync(me.TenantId, head.Id, clean, x.WorkCode, x.Note, me.UserId);
                        realIds[x.Id] = newId;
                        keys[x.Raw.Key!.Trim()] = newId;
                        changedIds.Add(newId);
                    }
                }
                if (deferred.Count == pending.Count) throw ValidationException.For("upserts", "Quan hệ cha – con của các dòng mới không hợp lệ.");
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
    /// (a version's line points to the line it was copied from), then by item number.
    /// </summary>
    public async Task<BoqCompareResult> CompareAsync(long boqIdA, long boqIdB)
    {
        if (boqIdA == boqIdB) throw ValidationException.For("b", "Chọn hai BOQ khác nhau để so sánh.");
        var a = await estimates.ViewableAsync(boqIdA);
        var b = await estimates.ViewableAsync(boqIdB);
        var ha = (await repo.HeadAsync(a.Id))!;
        var hb = (await repo.HeadAsync(b.Id))!;
        if (ha.CurrencyCode != hb.CurrencyCode) throw new BusinessRuleException("CURRENCY_MISMATCH", "Hai BOQ khác loại tiền – không so sánh trực tiếp được.");
        var rows = Compare(await repo.CompareItemsAsync(a.Id), await repo.CompareItemsAsync(b.Id));
        var lines = rows.Where(r => r.ItemType != "SECTION").ToList();
        return new BoqCompareResult(Side(ha), Side(hb), lines.Count(r => r.Status == "ADDED"), lines.Count(r => r.Status == "REMOVED"),
            lines.Count(r => r.Status == "CHANGED"), lines.Count(r => r.Status == "SAME"), hb.TotalAmount - ha.TotalAmount, rows);
    }

    /// <summary>Pure comparison (unit-tested): rows in the order of B, then lines only in A.</summary>
    public static IReadOnlyList<BoqCompareRow> Compare(IReadOnlyList<BoqCompareItem> a, IReadOnlyList<BoqCompareItem> b)
    {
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
                var same = y.Quantity == x.Quantity && y.UnitPrice == x.UnitPrice && y.Description == x.Description && y.UomCode == x.UomCode
                           && y.ItemType == x.ItemType && y.WorkCode == x.WorkCode;
                rows.Add(new BoqCompareRow(same ? "SAME" : "CHANGED", x.ItemType, x.ItemNo, x.WorkCode, x.Description, x.UomCode, y.Quantity, x.Quantity,
                    y.UnitPrice, x.UnitPrice, y.Amount, x.Amount, x.Quantity - y.Quantity, x.Amount - y.Amount, y.Id, x.Id));
            }
            else
                rows.Add(new BoqCompareRow("ADDED", x.ItemType, x.ItemNo, x.WorkCode, x.Description, x.UomCode, null, x.Quantity, null, x.UnitPrice, null,
                    x.Amount, x.Quantity, x.Amount, null, x.Id));
        }
        foreach (var y in a.Where(y => !usedA.Contains(y.Id)).OrderBy(y => y.SortOrder).ThenBy(y => y.ItemNo, StringComparer.Ordinal))
            rows.Add(new BoqCompareRow("REMOVED", y.ItemType, y.ItemNo, y.WorkCode, y.Description, y.UomCode, y.Quantity, null, y.UnitPrice, null, y.Amount,
                null, -y.Quantity, -y.Amount, y.Id, null));
        return rows;
    }

    /// <summary>Head, lines and takeoff of a BOQ for the Excel export (view permission + scope).</summary>
    public async Task<(BoqSheet Sheet, IReadOnlyList<(long BoqItemId, TakeoffLineDto Line)> Takeoff)> ExportDataAsync(long boqId, bool withTakeoff)
    {
        var sheet = await SheetAsync(boqId);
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
