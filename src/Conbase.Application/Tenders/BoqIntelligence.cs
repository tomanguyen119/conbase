using Conbase.Application.Abstractions;
using Conbase.Application.Documents;
using Conbase.Application.Estimates;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Tenders;

/// <summary>
/// S4 – AI BOQ &amp; Estimation support. Everything here only READS and SUGGESTS: it finds rows with missing data, proposes a unit of measure from the
/// description and shows historical prices (purchase orders, approved BOQs) next to the current price. No price or unit is ever applied automatically –
/// a person edits the row through the existing BOQ API. File import shows a preview first; rows without a recognised unit are not imported unless the
/// person chooses a unit for them.
/// </summary>
public sealed class BoqIntelService(ITenderIntelRepository repo, EstimateService estimates, DocumentService documents, ISpreadsheetReader sheets,
    ICurrentUser me)
{
    public const int MinSamples = 3;
    public const decimal DeviationWarnPct = 25m;
    private static readonly string[] Spreadsheet = [".xlsx", ".csv"];

    public async Task<BoqAnalysisDto> AnalyzeAsync(long boqId)
    {
        var head = await estimates.ViewableAsync(boqId);
        var boq = await estimates.GetAsync(head.Id);
        var uoms = await repo.UomsAsync(me.TenantId);
        var issues = new List<BoqIssue>();
        var unitHints = new List<UnitHint>();
        var items = boq.Items.Where(i => i.ItemType != "SECTION").ToList();
        foreach (var g in boq.Items.GroupBy(i => i.ItemNo.Trim(), StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            foreach (var i in g) issues.Add(new BoqIssue(i.Id, i.ItemNo, "DUPLICATE_NO", "WARNING", $"Số hiệu {i.ItemNo} xuất hiện {g.Count()} lần."));
        foreach (var i in items)
        {
            if (i.UomId is null)
            {
                issues.Add(new BoqIssue(i.Id, i.ItemNo, "MISSING_UNIT", "CRITICAL", "Thiếu đơn vị tính."));
                if (BoqReading.UnitFromDescription(i.Description, uoms) is { } code)
                    unitHints.Add(new UnitHint(i.Id, i.ItemNo, code, "Đơn vị xuất hiện trong mô tả – cần người xác nhận."));
            }
            if (i.Quantity <= 0) issues.Add(new BoqIssue(i.Id, i.ItemNo, "MISSING_QUANTITY", "CRITICAL", "Chưa có khối lượng."));
            if (i.UnitPrice <= 0) issues.Add(new BoqIssue(i.Id, i.ItemNo, "MISSING_PRICE", "WARNING", "Chưa có đơn giá."));
            if (i.CostCodeId is null && i.MaterialId is null)
                issues.Add(new BoqIssue(i.Id, i.ItemNo, "NO_COST_CODE", "INFO", "Chưa gắn mã chi phí hoặc vật tư – không đối chiếu được giá lịch sử."));
        }

        var hints = new List<PriceHint>();
        var byMaterial = (await repo.MaterialPricesAsync(me.TenantId, me.CompanyId, items.Where(i => i.MaterialId is not null).Select(i => i.MaterialId!.Value)
            .Distinct().ToList())).GroupBy(s => s.Key).ToDictionary(g => g.Key, g => g.Select(s => s.UnitPrice).ToList());
        var keys = items.Where(i => i.MaterialId is null && i.CostCodeId is not null && i.UomId is not null)
            .Select(i => (i.CostCodeId!.Value, i.UomId!.Value)).Distinct().ToList();
        var byCostCode = (await repo.CostCodePricesAsync(me.TenantId, me.CompanyId, head.Id, keys)).GroupBy(s => s.Key)
            .ToDictionary(g => g.Key, g => g.Select(s => s.UnitPrice).ToList());
        foreach (var i in items)
        {
            List<decimal>? samples = null;
            string basis = "", source = "";
            if (i.MaterialId is { } m && byMaterial.TryGetValue(m, out var a))
                (samples, basis, source) = (a, $"Vật tư {i.MaterialCode}", "Đơn mua hàng đã duyệt (12 tháng)");
            else if (i.CostCodeId is { } cc && i.UomId is { } u && byCostCode.TryGetValue(CostKey(cc, u), out var b))
                (samples, basis, source) = (b, $"Mã chi phí {i.CostCode} / {i.UomCode}", "BOQ đã duyệt/khóa khác của công ty");
            if (samples is null || samples.Count == 0) continue;
            var sorted = samples.OrderBy(x => x).ToList();
            var enough = sorted.Count >= MinSamples;
            var median = enough ? Median(sorted) : (decimal?)null;
            hints.Add(new PriceHint(i.Id, i.ItemNo, basis, sorted[0], median, sorted[^1], sorted.Count, i.UnitPrice,
                median is { } md && md > 0 && i.UnitPrice > 0 ? Math.Round((i.UnitPrice - md) / md * 100m, 1) : null, source));
        }
        foreach (var h in hints.Where(h => h.DeviationPct is { } d && Math.Abs(d) >= DeviationWarnPct))
            issues.Add(new BoqIssue(h.ItemId, h.ItemNo, "PRICE_DEVIATION", "WARNING",
                $"Đơn giá lệch {h.DeviationPct:+0.#;-0.#}% so với trung vị lịch sử ({BidFloorRules.Vnd(h.Median ?? 0)}) – kiểm tra lại."));

        var notes = new List<string> { "Gợi ý đơn vị và giá lịch sử chỉ để tham khảo – hệ thống không tự áp dụng; sửa dòng BOQ nếu đồng ý." };
        if (hints.Count == 0) notes.Add("Chưa có dữ liệu giá lịch sử phù hợp (gắn vật tư/mã chi phí cho dòng BOQ để đối chiếu).");
        if (hints.Any(h => h.Median is null)) notes.Add($"Dòng có dưới {MinSamples} mẫu giá chỉ hiển thị khoảng thấp–cao, không tính trung vị.");
        var editable = boq.Status == BoqStatus.Draft && !boq.IsLocked;
        return new BoqAnalysisDto(boq.Id, boq.BoqNo, boq.Status, editable, items.Count, boq.Items.Count - items.Count, boq.TotalAmount,
            issues.OrderBy(i => i.Severity switch { "CRITICAL" => 0, "WARNING" => 1, _ => 2 }).ThenBy(i => i.ItemNo).ToList(), unitHints, hints,
            items.GroupBy(i => i.ItemType).ToDictionary(g => g.Key, g => g.Sum(i => i.Amount)), notes);
    }

    /// <summary>Key used by the repository for (cost code, unit) samples.</summary>
    public static long CostKey(long costCodeId, long uomId) => costCodeId * 100_000 + uomId;

    private static decimal Median(IReadOnlyList<decimal> sorted) =>
        sorted.Count % 2 == 1 ? sorted[sorted.Count / 2] : Math.Round((sorted[sorted.Count / 2 - 1] + sorted[sorted.Count / 2]) / 2m, 4);

    private async Task<(BoqHead Head, IReadOnlyList<SheetTable> Sheets, string FileName)> ReadFileAsync(BoqHead head, long documentId)
    {
        var linked = (head.TenderPackageId is { } t && await repo.DocumentLinkedAsync(me.TenantId, documentId, "tnd.TenderPackage", t))
            || (head.ProjectId is { } p && await repo.DocumentLinkedAsync(me.TenantId, documentId, "prj.Project", p));
        if (!linked) throw ValidationException.For("documentId", "Tệp phải được gắn với gói thầu/dự án của BOQ.");
        var doc = await repo.DocumentAsync(me.TenantId, documentId) ?? throw new NotFoundException("Tài liệu", documentId);
        if (!Spreadsheet.Contains(Path.GetExtension(doc.FileName).ToLowerInvariant()))
            throw ValidationException.For("documentId", "Chỉ nhập BOQ từ tệp Excel (.xlsx) hoặc CSV.");
        await documents.GetAsync(documentId); // the caller must be allowed to read this document (confidentiality, scope)
        var file = await documents.OpenAttachmentAsync(documentId);
        await using (file.Content)
        {
            try { return (head, sheets.Read(file.Content, doc.FileName), doc.FileName); }
            catch (Exception ex) when (ex is not AppException)
            {
                throw new BusinessRuleException("DOCUMENT_UNREADABLE", "Không đọc được bảng tính (tệp hỏng, có mật khẩu hoặc không phải .xlsx).");
            }
        }
    }

    private static (SheetTable? Sheet, BoqColumnMap? Map) Pick(IReadOnlyList<SheetTable> tables, string? sheetName)
    {
        if (sheetName is not null)
        {
            var s = tables.FirstOrDefault(x => x.Name == sheetName) ?? throw ValidationException.For("sheetName", "Không có trang tính này trong tệp.");
            return (s, BoqReading.FindColumns(s.Rows));
        }
        foreach (var s in tables)
            if (BoqReading.FindColumns(s.Rows) is { } m) return (s, m);
        return (tables.FirstOrDefault(), null);
    }

    public async Task<BoqImportPreviewDto> PreviewAsync(long boqId, BoqImportPreviewInput input)
    {
        var head = await estimates.EditableHeadAsync(boqId);
        var (_, tables, fileName) = await ReadFileAsync(head, input.DocumentId);
        var uoms = await repo.UomsAsync(me.TenantId);
        var (sheet, map) = Pick(tables, input.SheetName);
        var notes = new List<string>();
        IReadOnlyList<BoqImportRow> rows = [];
        if (sheet is null) notes.Add("Tệp không có trang tính nào có dữ liệu.");
        else if (map is null) notes.Add($"Không nhận diện được dòng tiêu đề trong trang “{sheet.Name}” (cần cột Nội dung/Mô tả và cột Đơn vị hoặc Khối lượng).");
        else
        {
            rows = BoqReading.ReadRows(sheet.Rows, map, uoms);
            if (sheet.Rows.Count >= ISpreadsheetReader.MaxRows) notes.Add($"Chỉ đọc {ISpreadsheetReader.MaxRows} dòng đầu của trang tính.");
            var noUnit = rows.Count(r => r.ItemType != "SECTION" && r.UomId is null);
            var rounded = rows.Count(r => r.Warnings is { Count: > 0 });
            if (rounded > 0) notes.Add($"{rounded} dòng có khối lượng/đơn giá nhiều chữ số thập phân (thường là kết quả công thức) – đã làm tròn, xem cảnh báo ở từng dòng.");
            if (noUnit > 0) notes.Add($"{noUnit} dòng thiếu hoặc không nhận diện được đơn vị tính – sẽ KHÔNG được nhập nếu bạn không chọn đơn vị.");
        }
        return new BoqImportPreviewDto(head.Id, input.DocumentId, fileName, tables.Select(t => t.Name).ToList(), sheet?.Name, map, rows,
            rows.Count(BoqReading.Importable), rows.Count(r => r.Issues.Count > 0), uoms, notes);
    }

    /// <summary>Imports the rows of the preview. A unit chosen by the person (unitChoices) replaces an unrecognised one; rows that still have no unit,
    /// no quantity or another blocking issue are skipped and reported. Unit prices are imported as written in the file – never invented.</summary>
    public async Task<BoqImportResult> ImportAsync(long boqId, BoqImportInput input)
    {
        var head = await estimates.EditableHeadAsync(boqId);
        var (_, tables, fileName) = await ReadFileAsync(head, input.DocumentId);
        var uoms = await repo.UomsAsync(me.TenantId);
        var (sheet, map) = Pick(tables, input.SheetName);
        if (sheet is null || map is null) throw new BusinessRuleException("NO_HEADER", "Không nhận diện được bảng BOQ trong tệp.");
        var skipRows = (input.SkipRows ?? []).ToHashSet();
        var choices = input.UnitChoices ?? new Dictionary<int, long>();
        foreach (var (_, uomId) in choices)
            if (uoms.All(u => u.Id != uomId)) throw ValidationException.For("unitChoices", "Đơn vị tính được chọn không hợp lệ.");
        var toImport = new List<BoqItemInput>();
        var skipped = new List<int>();
        foreach (var r0 in BoqReading.ReadRows(sheet.Rows, map, uoms))
        {
            var r = r0;
            if (skipRows.Contains(r.RowNo)) { skipped.Add(r.RowNo); continue; }
            if (r.ItemType != "SECTION" && choices.TryGetValue(r.RowNo, out var chosen))
            {
                var u = uoms.First(x => x.Id == chosen);
                r = r with { UomId = u.Id, UomCode = u.Code, Issues = r.Issues.Where(i => !i.Contains("đơn vị", StringComparison.OrdinalIgnoreCase)).ToList() };
            }
            if (!BoqReading.Importable(r)) { skipped.Add(r.RowNo); continue; }
            toImport.Add(new BoqItemInput(null, r.ItemNo, r.ItemType, r.Description, null, r.UomId, r.Quantity ?? 0, r.UnitPrice ?? 0, null, null, 0));
        }
        var (imported, sections) = await estimates.ImportItemsAsync(head.Id, toImport,
            new { input.DocumentId, fileName, sheet = sheet.Name, unitChosenRows = choices.Keys, skipped });
        var notes = new List<string>();
        if (skipped.Count > 0) notes.Add($"Bỏ qua {skipped.Count} dòng (thiếu đơn vị/khối lượng hoặc bạn chọn bỏ qua).");
        return new BoqImportResult(head.Id, imported, sections, skipped.Count, skipped, notes);
    }
}

/// <summary>S4: reminds the owner of a tender package 7, 3 and 1 days before the submission deadline (one Tender.DeadlineApproaching event each).</summary>
public sealed class TenderDeadlineService(ITenderIntelRepository repo, ICurrentUser me, SystemActor system, IBusinessEvents events,
    INotificationService notifications, IClock clock)
{
    public static readonly int[] Thresholds = [1, 3, 7];

    public Task<IReadOnlyList<(long TenantId, long CompanyId)>> ActiveCompaniesAsync()
    {
        if (!system.Active || system.UserId != 0) throw new ForbiddenException("Chỉ tác vụ hệ thống được quét hạn nộp thầu.");
        return repo.DeadlineCompaniesAsync(clock.UtcNow, clock.UtcNow.AddDays(Thresholds[^1]));
    }

    public static int? Threshold(DateTime deadlineUtc, DateTime nowUtc)
    {
        var left = deadlineUtc - nowUtc;
        if (left <= TimeSpan.Zero) return null;
        foreach (var t in Thresholds) if (left <= TimeSpan.FromDays(t)) return t;
        return null;
    }

    public async Task<TenderDeadlineResult> RunAsync()
    {
        if (!system.Active || system.UserId != 0 || system.TenantId != me.TenantId) throw new ForbiddenException("Chỉ tác vụ hệ thống được quét hạn nộp thầu.");
        var now = clock.UtcNow;
        var packages = await repo.DeadlinePackagesAsync(me.TenantId, me.CompanyId, now, now.AddDays(Thresholds[^1]));
        var published = 0;
        foreach (var p in packages)
        {
            if (p.SubmissionDeadline is not { } d || Threshold(d, now) is not { } t) continue;
            var key = $"Tender.Deadline:{p.Id}:{t}";
            if (await repo.EventExistsAsync(me.TenantId, key)) continue;
            await events.PublishAsync(AiOs.BusinessEventTypes.TenderDeadlineApproaching, "tnd.TenderPackage", p.Id,
                new { packageId = p.Id, p.PackageCode, deadline = d, daysThreshold = t, p.Status }, p.ProjectId, key);
            await notifications.NotifyAsync(me.TenantId, [p.OwnerUserId], "TENDER", $"Gói thầu {p.PackageCode} còn ≤ {t} ngày đến hạn nộp",
                $"{p.PackageName} – hạn nộp {d:dd/MM/yyyy HH:mm} (UTC). Kiểm tra checklist hồ sơ.", "tnd.TenderPackage", p.Id);
            published++;
        }
        return new TenderDeadlineResult(packages.Count, published);
    }
}
