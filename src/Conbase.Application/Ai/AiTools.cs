using System.Text.Json;
using System.Text.Json.Nodes;
using Conbase.Application.Abstractions;
using Conbase.Application.Analytics;
using Conbase.Application.Finance;
using Conbase.Application.Projects;
using Conbase.Application.Purchasing;
using Conbase.Application.Workflow;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Ai;

/// <summary>Result of one tool call as fed back to the model. Errors are returned to the model (never thrown to the user).</summary>
public sealed record ToolOutcome(string Content, bool IsError, long? ProposalId = null);

/// <summary>
/// The tools the assistant may call. Every read tool goes through the normal application services AS THE CALLING USER, so permissions, data scope
/// and the report whitelist apply exactly as in the UI. The only "write" tool is propose_action, which stores a proposal: nothing is executed until
/// a person confirms it (see AiAssistantService.ConfirmAsync).
/// </summary>
public sealed class AiToolbox(ProjectService projects, AnalyticsService analytics, WorkflowService workflow, IAuthorizationService authz)
{
    public const int MaxResultChars = 12_000;
    public const int QueryRowCap = 200;
    // tool output goes to the model, not to a page: keep Vietnamese readable (and short in tokens)
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static IReadOnlyList<LlmTool> Definitions { get; } =
    [
        Tool("search_projects", "Tìm dự án người dùng được xem theo mã/tên. Trả về tối đa 20 dự án (mã, tên, trạng thái, tiến độ, giá trị hợp đồng, PM).",
            """{"type":"object","properties":{"search":{"type":"string","description":"Từ khóa mã hoặc tên dự án; bỏ trống để lấy dự án mới nhất"}},"additionalProperties":false}"""),
        Tool("get_project", "Thông tin chi tiết một dự án theo id (lấy id từ search_projects).",
            """{"type":"object","properties":{"projectId":{"type":"integer"}},"required":["projectId"],"additionalProperties":false}"""),
        Tool("list_data_sources", "Danh mục nguồn dữ liệu báo cáo người dùng được xem và các trường (mã trường, kiểu, phép gộp cho phép). Gọi trước run_report_query.",
            """{"type":"object","properties":{},"additionalProperties":false}"""),
        Tool("run_report_query",
            "Truy vấn một nguồn dữ liệu báo cáo trong danh mục (không phải SQL). columns: trường cần lấy, có thể kèm aggregate (SUM, AVG, MIN, MAX, COUNT, COUNT_DISTINCT; field \"*\" chỉ với COUNT) hoặc bucket ngày (DAY, MONTH, QUARTER, YEAR). filters: op là EQ, NE, GT, GTE, LT, LTE, IN, NOT_IN, CONTAINS, STARTS_WITH, BETWEEN, IS_NULL, NOT_NULL, LAST_DAYS, THIS_MONTH, THIS_YEAR; ngày dạng yyyy-MM-dd. sort: chỉ số cột (từ 0). Tối đa 200 dòng.",
            """
            {"type":"object","properties":{
              "sourceCode":{"type":"string"},
              "columns":{"type":"array","items":{"type":"object","properties":{"field":{"type":"string"},"aggregate":{"type":"string"},"bucket":{"type":"string"}},"required":["field"],"additionalProperties":false}},
              "filters":{"type":"array","items":{"type":"object","properties":{"field":{"type":"string"},"op":{"type":"string"},"value":{"type":"string"},"value2":{"type":"string"},"values":{"type":"array","items":{"type":"string"}}},"required":["field","op"],"additionalProperties":false}},
              "sort":{"type":"array","items":{"type":"object","properties":{"column":{"type":"integer"},"desc":{"type":"boolean"}},"required":["column"],"additionalProperties":false}},
              "limit":{"type":"integer"}},
             "required":["sourceCode","columns"],"additionalProperties":false}
            """),
        Tool("list_my_approvals", "Các việc phê duyệt đang chờ người dùng xử lý (chỉ đọc – trợ lý không thể phê duyệt).",
            """{"type":"object","properties":{},"additionalProperties":false}"""),
        Tool("propose_action",
            "Tạo ĐỀ XUẤT chờ người dùng xác nhận. Không thực hiện gì cho tới khi người dùng bấm Xác nhận. Chỉ hỗ trợ: CREATE_PURCHASE_REQUEST_DRAFT (payload: projectId, requiredDate yyyy-MM-dd?, purpose?, lines[{materialId, quantity, description?, estimatedUnitPrice?}]) và CREATE_PAYMENT_PLAN_DRAFT (payload: weekDate yyyy-MM-dd, note?). Cả hai chỉ tạo chứng từ NHÁP.",
            """
            {"type":"object","properties":{
              "actionType":{"type":"string","enum":["CREATE_PURCHASE_REQUEST_DRAFT","CREATE_PAYMENT_PLAN_DRAFT"]},
              "title":{"type":"string","description":"Tiêu đề ngắn của đề xuất"},
              "rationale":{"type":"string","description":"Lý do / căn cứ số liệu"},
              "payload":{"type":"object"}},
             "required":["actionType","title","payload"],"additionalProperties":false}
            """),
    ];

    private static LlmTool Tool(string name, string description, string schema) =>
        new(name, description, JsonDocument.Parse(schema).RootElement.Clone());

    /// <summary>Runs one tool call. Proposals are stored through <paramref name="propose"/> so the caller controls the conversation.</summary>
    public async Task<ToolOutcome> RunAsync(LlmToolCall call, Func<ValidatedProposal, Task<long>> propose)
    {
        try
        {
            var args = ParseArgs(call.ArgumentsJson);
            return call.Name switch
            {
                "search_projects" => Ok(await SearchProjectsAsync(Str(args, "search"))),
                "get_project" => Ok(await GetProjectAsync(Long(args, "projectId"))),
                "list_data_sources" => Ok(await SourcesAsync()),
                "run_report_query" => Ok(await QueryAsync(args)),
                "list_my_approvals" => Ok(await ApprovalsAsync()),
                "propose_action" => await ProposeAsync(args, propose),
                _ => Error($"Công cụ '{call.Name}' không tồn tại."),
            };
        }
        catch (ForbiddenException ex) { return Error("Không có quyền: " + ex.Message); }
        catch (NotFoundException ex) { return Error(ex.Message); }
        catch (AppException ex) { return Error(ex.Message + Details(ex)); }
        catch (JsonException) { return Error("Tham số không phải JSON hợp lệ theo lược đồ của công cụ."); }
    }

    private async Task<object> SearchProjectsAsync(string? search)
    {
        var page = await projects.ListAsync(new ProjectQuery { Search = search, PageSize = 20 });
        return page.Items.Select(p => new
        {
            p.Id, p.ProjectCode, p.ProjectName, p.InvestorName, p.Status, p.ProgressPercent, p.ContractValue, p.BudgetAmount, p.StartDate, p.PlannedEndDate,
            p.ProjectManagerName, p.IsDelayed,
        });
    }

    private async Task<object> GetProjectAsync(long id)
    {
        var p = await projects.GetAsync(id);
        return new
        {
            p.Id, p.ProjectCode, p.ProjectName, p.InvestorName, p.MainContractorName, p.ProjectTypeName, p.BranchName, p.Location, p.ContractValue,
            p.BudgetAmount, p.CurrencyCode, p.StartDate, p.PlannedEndDate, p.ActualEndDate, p.ProjectManagerName, p.ProgressPercent, p.Status,
            Members = p.Members.Where(m => m.IsActive).Select(m => new { m.FullName, m.ProjectRole }),
        };
    }

    private async Task<object> SourcesAsync() =>
        (await analytics.SourcesAsync()).Where(s => s.Accessible)
            .Select(s => new { s.SourceCode, s.DisplayName, Fields = s.Fields.Select(f => new { f.FieldCode, f.DisplayName, f.DataType, f.Groupable, f.Aggregates }) });

    private async Task<object> QueryAsync(JsonObject args)
    {
        var source = Str(args, "sourceCode") ?? throw ValidationException.For("sourceCode", "Thiếu sourceCode.");
        var spec = args.Deserialize<QuerySpec>(Json) ?? throw ValidationException.For("columns", "Thiếu cột.");
        var r = await analytics.RunForCallerAsync(source, spec, QueryRowCap);
        return new { Columns = r.Columns.Select(c => c.Label), r.Rows, r.Truncated };
    }

    private async Task<object> ApprovalsAsync()
    {
        var page = await workflow.MyTasksAsync(new TaskQuery { PageSize = 20 });
        return new
        {
            page.Total,
            Items = page.Items.Select(t => new { t.DocumentType, t.DocumentNo, t.Title, t.Amount, t.ProjectName, t.StepName, t.SubmittedByName, t.SubmittedAt, t.DueAt, t.IsOverdue }),
        };
    }

    private async Task<ToolOutcome> ProposeAsync(JsonObject args, Func<ValidatedProposal, Task<long>> propose)
    {
        var proposal = await ValidateProposalAsync(Str(args, "actionType"), Str(args, "title"), Str(args, "rationale"), args["payload"] as JsonObject);
        var id = await propose(proposal);
        return new ToolOutcome(JsonSerializer.Serialize(new
        {
            ProposalId = id,
            Status = ProposalStatus.Proposed,
            Note = "Đề xuất đã được lưu và CHƯA được thực hiện. Người dùng phải bấm Xác nhận trên thẻ đề xuất. Không được nói rằng việc đã hoàn tất.",
        }, Json), false, id);
    }

    /// <summary>Normalises the payload to the typed input of the target service and checks the proposer could do it themselves.</summary>
    public async Task<ValidatedProposal> ValidateProposalAsync(string? actionType, string? title, string? rationale, JsonObject? payload)
    {
        if (actionType is null || !AiActions.All.Contains(actionType)) throw ValidationException.For("actionType", "Loại đề xuất không được hỗ trợ.");
        if (payload is null) throw ValidationException.For("payload", "Thiếu payload.");
        var cleanTitle = Admin.AdminService.Required(title, "title", 255);
        var cleanRationale = rationale?.Trim() is { Length: > 0 } r ? (r.Length > 2000 ? r[..2000] : r) : null;
        switch (actionType)
        {
            case AiActions.CreatePurchaseRequestDraft:
            {
                var input = payload.Deserialize<PrInput>(Json) ?? throw ValidationException.For("payload", "Payload không hợp lệ.");
                if (input.ProjectId <= 0) throw ValidationException.For("payload.projectId", "Thiếu dự án.");
                if (input.Lines is not { Count: > 0 and <= 50 }) throw ValidationException.For("payload.lines", "Cần từ 1 đến 50 dòng vật tư.");
                if (input.Lines.Any(l => l.MaterialId <= 0 || l.Quantity <= 0)) throw ValidationException.For("payload.lines", "Mỗi dòng cần materialId và số lượng > 0.");
                await authz.EnsurePermissionAsync(Permissions.Purchase.RequestCreate);
                await authz.EnsureProjectAccessAsync(input.ProjectId, Permissions.Purchase.RequestCreate);
                var clean = new PrInput(input.ProjectId, null, input.RequiredDate, input.Purpose, input.Lines
                    .Select(l => new PrLineInput(l.MaterialId, l.Description, l.Quantity, l.EstimatedUnitPrice, l.BoqItemId, l.CostCodeId, l.RequiredDate)).ToList());
                return new ValidatedProposal(actionType, "pur.PurchaseRequest", cleanTitle, cleanRationale, JsonSerializer.Serialize(clean, Json),
                    Permissions.Purchase.RequestCreate);
            }
            case AiActions.CreatePaymentPlanDraft:
            {
                var input = payload.Deserialize<PlanInput>(Json) ?? throw ValidationException.For("payload", "Payload không hợp lệ.");
                if (input.WeekDate == default) throw ValidationException.For("payload.weekDate", "Thiếu tuần kế hoạch.");
                await authz.EnsurePermissionAsync(Permissions.Payment.PlanManage);
                return new ValidatedProposal(actionType, "pay.PaymentPlan", cleanTitle, cleanRationale,
                    JsonSerializer.Serialize(new PlanInput(input.WeekDate, input.Note), Json), Permissions.Payment.PlanManage);
            }
            default:
                throw ValidationException.For("actionType", "Loại đề xuất không được hỗ trợ.");
        }
    }

    // ------------------------------------------------------------------ helpers
    private static ToolOutcome Ok(object value)
    {
        var json = JsonSerializer.Serialize(value, Json);
        if (json.Length > MaxResultChars) json = json[..MaxResultChars] + " …(đã cắt bớt – hãy thu hẹp truy vấn)";
        return new ToolOutcome(json, false);
    }

    private static ToolOutcome Error(string message) => new(JsonSerializer.Serialize(new { Error = message }, Json), true);

    private static string Details(AppException ex) =>
        ex.Details is { Count: > 0 } d ? " (" + string.Join("; ", d.Select(kv => $"{kv.Key}: {string.Join(", ", kv.Value)}")) + ")" : "";

    private static JsonObject ParseArgs(string json) =>
        string.IsNullOrWhiteSpace(json) ? [] : JsonNode.Parse(json) as JsonObject ?? throw new JsonException("not an object");

    private static string? Str(JsonObject o, string key) =>
        o[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static long Long(JsonObject o, string key) =>
        o[key] is JsonValue v && (v.TryGetValue<long>(out var l) || (v.TryGetValue<string>(out var s) && long.TryParse(s, out l)))
            ? l : throw ValidationException.For(key, $"Thiếu {key}.");
}

public sealed record ValidatedProposal(string ActionType, string TargetEntity, string Title, string? Rationale, string PayloadJson, string RequiredPermission);
