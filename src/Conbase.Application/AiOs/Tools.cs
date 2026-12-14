using System.Text.Json;
using System.Text.Json.Nodes;
using Conbase.Application.Abstractions;
using Conbase.Application.Inventory;
using Conbase.Application.Materials;
using Conbase.Application.Projects;
using Conbase.Application.Purchasing;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.AiOs.Tools;

internal static class In
{
    public static long Long(JsonObject o, string key) =>
        o[key] is JsonValue v && (v.TryGetValue<long>(out var l) || (v.TryGetValue<decimal>(out var d) && (l = (long)d) == d)) ? l
            : throw ValidationException.For(key, $"Thiếu {key}.");
    public static long? OptLong(JsonObject o, string key) => o[key] is null ? null : Long(o, key);
    public static string? Str(JsonObject o, string key) => o[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    public static decimal? Dec(JsonObject? o, string key) => o is null ? null : JsonPaths.Number(o[key]);
    public static DateOnly? Date(JsonObject o, string key) =>
        Str(o, key) is { } s ? DateOnly.TryParseExact(s, "yyyy-MM-dd", out var d) ? d : throw ValidationException.For(key, "Ngày dạng yyyy-MM-dd.") : null;
}

// ====================================================================== built-in tools (AI OS)
/// <summary>Ends a step with a structured result. Always offered; the runtime checks that ids in <c>data</c> were actually looked up.</summary>
public sealed class SubmitResultTool : AiTool
{
    public override ToolDefinition Definition { get; } = new("ai.submit_result", "Nộp kết quả",
        "Nộp kết quả cuối cùng của nhiệm vụ (gọi đúng một lần khi xong). summary: tóm tắt tiếng Việt; data: kết quả có cấu trúc theo yêu cầu nhiệm vụ; recommendation; confidence 0–1.",
        "WORKFLOW", """
        {"type":"object","properties":{
          "summary":{"type":"string","minLength":1,"maxLength":4000},
          "data":{"type":"object"},
          "recommendation":{"type":"string","maxLength":2000},
          "confidence":{"type":"number","minimum":0,"maximum":1}},
         "required":["summary"],"additionalProperties":false}
        """, null, null, RiskLevels.Read, ToolCategories.Result);

    public override Task<object?> ExecuteAsync(ToolContext ctx, JsonObject input, CancellationToken ct)
    {
        ctx.Result = (JsonObject)input.DeepClone();
        return Task.FromResult<object?>(new { Accepted = true });
    }
}

public sealed class KnowledgeSearchTool(IAiOsRepository repo) : AiTool
{
    public override ToolDefinition Definition { get; } = new("kb.search", "Tra cứu kho tri thức",
        "Tìm trong kho tri thức doanh nghiệp (quy định, quy trình, định mức, điều khoản mẫu) theo từ khóa. Trả về tối đa 5 đoạn liên quan nhất.",
        "GENERAL", """
        {"type":"object","properties":{"query":{"type":"string","minLength":2,"maxLength":200},"domain":{"type":"string","maxLength":30}},
         "required":["query"],"additionalProperties":false}
        """, null, null, RiskLevels.Read, ToolCategories.Query);

    public override async Task<object?> ExecuteAsync(ToolContext ctx, JsonObject input, CancellationToken ct)
    {
        var terms = (In.Str(input, "query") ?? "").Split(new[] { ' ', ',', ';', '.' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(t => t.Length >= 2).Distinct(StringComparer.OrdinalIgnoreCase).Take(8).ToList();
        if (terms.Count == 0) return new { Hits = Array.Empty<object>() };
        var hits = await repo.SearchKnowledgeAsync(ctx.TenantId, terms, In.Str(input, "domain"), 5);
        return new { Hits = hits.Select(h => new { h.Title, h.ChunkNo, h.Content, h.Score }) };
    }
}

public sealed class MemoryRecallTool(IAiOsRepository repo, IClock clock) : AiTool
{
    public override ToolDefinition Definition { get; } = new("memory.recall", "Đọc bộ nhớ agent",
        "Đọc ghi nhớ của chính agent (đã lưu ở các lần chạy trước). scope: AGENT | PROJECT | ENTITY; scopeKey: mã dự án/đối tượng (tùy chọn).",
        "GENERAL", """
        {"type":"object","properties":{"scope":{"type":"string","enum":["AGENT","PROJECT","ENTITY"]},"scopeKey":{"type":"string","maxLength":100},
          "key":{"type":"string","maxLength":150}},"required":["scope"],"additionalProperties":false}
        """, null, null, RiskLevels.Read, ToolCategories.Memory);

    public override async Task<object?> ExecuteAsync(ToolContext ctx, JsonObject input, CancellationToken ct)
    {
        if (ctx.Agent is null) throw new BusinessRuleException("NO_AGENT", "Chỉ agent mới có bộ nhớ.");
        var items = await repo.RecallMemoryAsync(ctx.Agent.Id, In.Str(input, "scope")!, In.Str(input, "scopeKey") ?? "", In.Str(input, "key"), clock.UtcNow);
        return new { Items = items.Select(m => new { m.Scope, m.ScopeKey, m.MemoryKey, m.Content, m.UpdatedAt }) };
    }
}

public sealed class MemorySaveTool(IAiOsRepository repo, IClock clock) : AiTool
{
    public override ToolDefinition Definition { get; } = new("memory.save", "Ghi bộ nhớ agent",
        "Lưu một ghi nhớ ngắn cho các lần chạy sau (ví dụ: nhà cung cấp hay giao trễ). Không lưu dữ liệu cá nhân. Ghi đè nếu trùng khóa.",
        "GENERAL", """
        {"type":"object","properties":{"scope":{"type":"string","enum":["AGENT","PROJECT","ENTITY"]},"scopeKey":{"type":"string","maxLength":100},
          "key":{"type":"string","minLength":1,"maxLength":150},"content":{"type":"string","minLength":1,"maxLength":2000}},
         "required":["scope","key","content"],"additionalProperties":false}
        """, null, null, RiskLevels.Read, ToolCategories.Memory);

    public override async Task<object?> ExecuteAsync(ToolContext ctx, JsonObject input, CancellationToken ct)
    {
        if (ctx.Agent is null || ctx.Version is null) throw new BusinessRuleException("NO_AGENT", "Chỉ agent mới có bộ nhớ.");
        if (ctx.DryRun) return new { Saved = false, Note = "Chế độ đánh giá: không ghi bộ nhớ." };
        var content = AiSafety.RedactText(In.Str(input, "content")!);
        await repo.SaveMemoryAsync(ctx.TenantId, ctx.Agent.Id, In.Str(input, "scope")!, In.Str(input, "scopeKey") ?? "", In.Str(input, "key")!, content,
            ctx.RunId, clock.UtcNow.AddDays(ctx.Version.MemoryRetentionDays));
        return new { Saved = true };
    }
}

/// <summary>Multi-agent collaboration: hands a sub-task to another agent (its own identity, tools and limits) and returns its structured result.</summary>
public sealed class DelegateTool : AiTool
{
    public override ToolDefinition Definition { get; } = new("agent.delegate", "Giao việc cho agent khác",
        "Giao một nhiệm vụ con cho agent khác trong danh sách được phép (ví dụ FINANCE_AGENT kiểm tra ngân sách). Agent đó chạy bằng quyền riêng và trả về kết quả.",
        "WORKFLOW", """
        {"type":"object","properties":{"agentCode":{"type":"string","minLength":2,"maxLength":50},"task":{"type":"string","minLength":5,"maxLength":2000}},
         "required":["agentCode","task"],"additionalProperties":false}
        """, null, null, RiskLevels.Read, ToolCategories.Delegate);

    public override async Task<object?> ExecuteAsync(ToolContext ctx, JsonObject input, CancellationToken ct)
    {
        if (ctx.Delegate is null || ctx.Depth >= 1) throw new BusinessRuleException("DELEGATION_DEPTH", "Không được giao tiếp việc ở cấp này.");
        var code = In.Str(input, "agentCode")!.Trim().ToUpperInvariant();
        var allowed = ctx.Version?.AllowedDelegatesJson is { } j ? JsonSerializer.Deserialize<List<string>>(j) ?? [] : [];
        if (!allowed.Contains(code)) throw new ForbiddenException($"Agent không được phép giao việc cho {code}.");
        return await ctx.Delegate(code, In.Str(input, "task")!, ct);
    }
}

// ====================================================================== procurement pilot tools (business API only)
public sealed class ListShortagesTool(InventoryService inventory) : AiTool
{
    public override ToolDefinition Definition { get; } = new("inv.list_shortages", "Vật tư dưới định mức",
        "Danh sách vật tư có tồn kho dưới định mức tối thiểu (theo kho), kèm mức đặt hàng lại và số lượng đề xuất mua. Lọc theo kho, dự án hoặc vật tư.",
        "MATERIAL", """
        {"type":"object","properties":{"warehouseId":{"type":"integer","minimum":1},"projectId":{"type":"integer","minimum":1},"materialId":{"type":"integer","minimum":1}},
         "additionalProperties":false}
        """, null, Permissions.Inventory.StockView, RiskLevels.Read, ToolCategories.Query);

    public override async Task<object?> ExecuteAsync(ToolContext ctx, JsonObject input, CancellationToken ct)
    {
        var page = await inventory.BalancesAsync(new BalanceQuery
        {
            BelowMin = true, WarehouseId = In.OptLong(input, "warehouseId"), ProjectId = In.OptLong(input, "projectId"),
            MaterialId = In.OptLong(input, "materialId"), PageSize = 200,
        });
        var groups = page.Items.GroupBy(b => (b.WarehouseId, b.MaterialId)).ToList();
        var warehouses = new Dictionary<long, WarehouseDetail>();
        foreach (var wid in groups.Select(g => g.Key.WarehouseId).Distinct().Take(20))
            warehouses[wid] = await inventory.GetWarehouseAsync(wid);
        var items = groups.Where(g => warehouses.ContainsKey(g.Key.WarehouseId)).Select(g =>
        {
            var first = g.First();
            var wh = warehouses[g.Key.WarehouseId];
            var level = wh.MinLevels.FirstOrDefault(l => l.MaterialId == g.Key.MaterialId);
            var onHand = g.Sum(b => b.Quantity);
            var min = level?.MinQuantity ?? first.MinQuantity ?? 0;
            var reorder = level?.ReorderQuantity ?? 0;
            var suggested = reorder > 0 ? Math.Max(reorder, min - onHand) : min - onHand;
            return new
            {
                WarehouseId = wh.Id, wh.WarehouseCode, wh.WarehouseName, wh.ProjectId, wh.ProjectCode, MaterialId = g.Key.MaterialId, first.MaterialCode,
                first.MaterialName, first.UomCode, OnHand = onHand, MinQuantity = min, ReorderQuantity = reorder, SuggestedQuantity = Math.Max(0, suggested),
                AvgUnitCost = first.AvgUnitCost,
            };
        }).ToList();
        return new { Total = items.Count, Items = items };
    }
}

public sealed class GetMaterialTool(MaterialService materials) : AiTool
{
    public override ToolDefinition Definition { get; } = new("mat.get_material", "Thông tin vật tư",
        "Chi tiết một vật tư: mã, tên, quy cách, đơn vị, lịch sử giá (10 lần gần nhất) và các nhà cung cấp đã đăng ký cung cấp vật tư này.",
        "MATERIAL", """
        {"type":"object","properties":{"materialId":{"type":"integer","minimum":1}},"required":["materialId"],"additionalProperties":false}
        """, null, Permissions.Material.View, RiskLevels.Read, ToolCategories.Query);

    public override async Task<object?> ExecuteAsync(ToolContext ctx, JsonObject input, CancellationToken ct)
    {
        var m = await materials.GetAsync(In.Long(input, "materialId"));
        return new
        {
            MaterialId = m.Id, m.MaterialCode, m.MaterialName, m.Specification, m.BaseUomId, m.BaseUomCode, m.CategoryName, m.Status,
            Prices = m.Prices.OrderByDescending(p => p.PriceDate).Take(10).Select(p => new { p.PriceDate, p.UnitPrice, p.CurrencyCode, p.UomCode, p.PartnerId, p.PartnerName, p.SourceType }),
            Vendors = m.Vendors.Select(v => new { v.PartnerId, v.PartnerName, v.LeadTimeDays, v.MinOrderQty }),
        };
    }
}

public sealed class ProjectCostTool(LedgerService ledger, ProjectService projects) : AiTool
{
    public override ToolDefinition Definition { get; } = new("fin.project_cost_summary", "Ngân sách & chi phí dự án",
        "Ngân sách, chi phí cam kết, chi phí phát sinh và ngân sách còn lại của một dự án (từ sổ chi phí dự án).",
        "FINANCE", """
        {"type":"object","properties":{"projectId":{"type":"integer","minimum":1}},"required":["projectId"],"additionalProperties":false}
        """, null, Permissions.Finance.LedgerView, RiskLevels.Read, ToolCategories.Query);

    public override async Task<object?> ExecuteAsync(ToolContext ctx, JsonObject input, CancellationToken ct)
    {
        var id = In.Long(input, "projectId");
        var p = await projects.GetAsync(id);
        var s = await ledger.SummaryAsync(id);
        return new
        {
            ProjectId = p.Id, p.ProjectCode, p.ProjectName, p.Status, s.CurrencyCode, s.BudgetAmount, s.ContractValue, s.CommittedCost, s.IncurredCost,
            s.BudgetRemaining, BudgetUsedPercent = s.BudgetAmount > 0 ? Math.Round(s.CommittedCost * 100m / s.BudgetAmount, 2) : (decimal?)null,
        };
    }
}

public sealed class ListPurchaseRequestsTool(PurchaseRequestService requests) : AiTool
{
    private static readonly string[] Open = ["DRAFT", "PENDING_APPROVAL", "APPROVED", "PARTIALLY_ORDERED"];

    public override ToolDefinition Definition { get; } = new("pur.list_open_requests", "Đề nghị mua đang mở",
        "Các đề nghị mua hàng chưa đóng của một dự án (nháp, chờ duyệt, đã duyệt, đặt một phần); lọc theo vật tư để tránh lập trùng.",
        "PROCUREMENT", """
        {"type":"object","properties":{"projectId":{"type":"integer","minimum":1},"materialId":{"type":"integer","minimum":1}},
         "required":["projectId"],"additionalProperties":false}
        """, null, Permissions.Purchase.RequestView, RiskLevels.Read, ToolCategories.Query);

    public override async Task<object?> ExecuteAsync(ToolContext ctx, JsonObject input, CancellationToken ct)
    {
        var projectId = In.Long(input, "projectId");
        var materialId = In.OptLong(input, "materialId");
        var page = await requests.ListAsync(new PrQuery { ProjectId = projectId, PageSize = 50, Sort = "requestDate", Desc = true });
        var result = new List<object>();
        foreach (var pr in page.Items.Where(i => Open.Contains(i.Status)).Take(15))
        {
            var d = await requests.GetAsync(pr.Id);
            var lines = d.Lines.Where(l => materialId is null || l.MaterialId == materialId)
                .Select(l => new { l.MaterialId, l.MaterialCode, l.MaterialName, l.Quantity, l.RemainingQuantity, l.RequiredDate }).ToList();
            if (materialId is not null && lines.Count == 0) continue;
            result.Add(new { PurchaseRequestId = d.Id, d.PrNo, d.Status, d.RequestDate, d.RequiredDate, d.EstimatedAmount, Lines = lines });
        }
        return new { Total = result.Count, Items = result };
    }
}

/// <summary>The only write tool of the pilot: a purchase request DRAFT. Submitting, approving and ordering stay with people.</summary>
public sealed class CreatePurchaseRequestDraftTool(PurchaseRequestService requests) : AiTool
{
    public override ToolDefinition Definition { get; } = new("pur.create_request_draft", "Lập đề nghị mua hàng NHÁP",
        "Lập đề nghị mua hàng ở trạng thái NHÁP (không gửi duyệt, không đặt hàng). lines: materialId, quantity > 0, estimatedUnitPrice (tùy chọn), description.",
        "PROCUREMENT", """
        {"type":"object","properties":{
          "projectId":{"type":"integer","minimum":1},
          "requiredDate":{"type":"string","format":"date"},
          "purpose":{"type":"string","minLength":3,"maxLength":1000},
          "lines":{"type":"array","minItems":1,"maxItems":50,"items":{"type":"object","properties":{
             "materialId":{"type":"integer","minimum":1},"quantity":{"type":"number","exclusiveMinimum":0},
             "estimatedUnitPrice":{"type":"number","minimum":0},"description":{"type":"string","maxLength":500}},
             "required":["materialId","quantity"],"additionalProperties":false}}},
         "required":["projectId","purpose","lines"],"additionalProperties":false}
        """, null, Permissions.Purchase.RequestCreate, RiskLevels.Low, ToolCategories.Draft, TargetEntity: "pur.PurchaseRequest");

    public override JsonObject Facts(JsonObject input)
    {
        var facts = (JsonObject)input.DeepClone();
        var lines = input["lines"] as JsonArray ?? [];
        facts["lineCount"] = lines.Count;
        facts["estimatedAmount"] = lines.OfType<JsonObject>().Sum(l => (In.Dec(l, "quantity") ?? 0) * (In.Dec(l, "estimatedUnitPrice") ?? 0));
        return facts;
    }

    public override string ProposalTitle(JsonObject input) =>
        $"Lập đề nghị mua nháp ({(input["lines"] as JsonArray)?.Count ?? 0} dòng): {In.Str(input, "purpose")}";

    public override async Task<object?> ExecuteAsync(ToolContext ctx, JsonObject input, CancellationToken ct)
    {
        var lines = (input["lines"] as JsonArray ?? []).OfType<JsonObject>()
            .Select(l => new PrLineInput(In.Long(l, "materialId"), In.Str(l, "description"), In.Dec(l, "quantity") ?? 0, In.Dec(l, "estimatedUnitPrice"), null, null, null))
            .ToList();
        var pr = await requests.CreateAsync(new PrInput(In.Long(input, "projectId"), null, In.Date(input, "requiredDate"), In.Str(input, "purpose"), lines));
        return new { PurchaseRequestId = pr.Id, pr.PrNo, pr.Status, pr.EstimatedAmount, Lines = pr.Lines.Count };
    }

    public override long? TargetId(object? result) =>
        result is null ? null : JsonSerializer.SerializeToElement(result, ToolJson.Options).TryGetProperty("purchaseRequestId", out var id) ? id.GetInt64() : null;
}

/// <summary>Internal notification to the person who raised a purchase request (recommendations of the supplier agent).</summary>
public sealed class NotifyRequesterTool(PurchaseRequestService requests, INotificationService notifications) : AiTool
{
    public override ToolDefinition Definition { get; } = new("pur.notify_requester", "Gửi khuyến nghị cho người lập đề nghị mua",
        "Gửi thông báo nội bộ (khuyến nghị) cho người lập đề nghị mua hàng. Không thay đổi chứng từ.",
        "PROCUREMENT", """
        {"type":"object","properties":{"purchaseRequestId":{"type":"integer","minimum":1},"title":{"type":"string","minLength":3,"maxLength":200},
          "message":{"type":"string","minLength":3,"maxLength":2000}},"required":["purchaseRequestId","title","message"],"additionalProperties":false}
        """, null, Permissions.Purchase.RequestView, RiskLevels.Low, ToolCategories.Notify, TargetEntity: "pur.PurchaseRequest");

    public override async Task<object?> ExecuteAsync(ToolContext ctx, JsonObject input, CancellationToken ct)
    {
        var pr = await requests.GetAsync(In.Long(input, "purchaseRequestId"));
        await notifications.NotifyAsync(ctx.TenantId, [pr.RequestedBy], "AI", "[AI] " + In.Str(input, "title"), In.Str(input, "message"),
            "pur.PurchaseRequest", pr.Id, ct);
        return new { Notified = true, PurchaseRequestId = pr.Id, pr.PrNo };
    }

    public override long? TargetId(object? result) =>
        result is null ? null : JsonSerializer.SerializeToElement(result, ToolJson.Options).TryGetProperty("purchaseRequestId", out var id) ? id.GetInt64() : null;
}

public sealed class GetPurchaseRequestTool(PurchaseRequestService requests) : AiTool
{
    public override ToolDefinition Definition { get; } = new("pur.get_request", "Chi tiết đề nghị mua",
        "Chi tiết một đề nghị mua hàng: dự án, người lập, các dòng vật tư, số lượng, đơn giá ước tính.",
        "PROCUREMENT", """
        {"type":"object","properties":{"purchaseRequestId":{"type":"integer","minimum":1}},"required":["purchaseRequestId"],"additionalProperties":false}
        """, null, Permissions.Purchase.RequestView, RiskLevels.Read, ToolCategories.Query);

    public override async Task<object?> ExecuteAsync(ToolContext ctx, JsonObject input, CancellationToken ct)
    {
        var d = await requests.GetAsync(In.Long(input, "purchaseRequestId"));
        return new
        {
            PurchaseRequestId = d.Id, d.PrNo, d.ProjectId, d.ProjectCode, d.ProjectName, d.Status, d.RequestDate, d.RequiredDate, d.Purpose, d.EstimatedAmount,
            d.RequestedByName,
            Lines = d.Lines.Select(l => new { l.MaterialId, l.MaterialCode, l.MaterialName, l.UomCode, l.Quantity, l.EstimatedUnitPrice, l.EstimatedAmount }),
        };
    }
}
