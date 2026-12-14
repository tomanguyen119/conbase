using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Conbase.Application.Abstractions;
using Conbase.Application.Ai;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Analytics.Semantic;

// ------------------------------------------------------------------ contracts
/// <param name="Kind">REPORT or DASHBOARD.</param>
/// <param name="Prompt">The user's request in natural language.</param>
/// <param name="CurrentReport">REFINE: the builder's current report definition the change applies to.</param>
/// <param name="CurrentDashboard">REFINE: the builder's current dashboard definition the change applies to.</param>
public sealed record StudioAiInput(string Kind, string Prompt, StudioReportDefinition? CurrentReport = null, StudioDashboardDefinition? CurrentDashboard = null);

/// <summary>How the model read one term of the request. <paramref name="Known"/> is checked by the server against the model, not taken from the AI.</summary>
public sealed record AiMappingDto(string Term, string Code, string Kind, string? Name, string Confidence, bool Known);

/// <summary>Where a number comes from – built by the server from the semantic model, never written by the AI.</summary>
public sealed record AiLineage(string Code, string Name, string Kind, string Unit, string? Source, string? Field, string? Aggregate, string? Expression,
    int? Version, string? ScopeNote, string? Description);

public sealed record StudioAiResult(long GenerationId, string Status, string? Message, string Kind, string Mode, string? Title,
    StudioReportDefinition? Report, StudioDashboardDefinition? Dashboard, IReadOnlyList<AiMappingDto> Mappings, IReadOnlyList<string> Unmapped,
    IReadOnlyList<string> Assumptions, IReadOnlyList<string> Warnings, string? Explanation, IReadOnlyList<AiLineage> Lineage, IReadOnlyList<string> Changes,
    StudioReportRun? ReportPreview, StudioDashboardRun? DashboardPreview, string? PreviewError, string? Model, int Attempts, int TokensIn, int TokensOut);

public sealed record AiGenerationRow(long Id, string TargetKind, string Mode, string Prompt, string Status, string? Message, string? Model, int Attempts,
    int TokensIn, int TokensOut, int DurationMs, DateTime CreatedAt);

public sealed record AiGenerationInsert(long TenantId, long UserId, string TargetKind, string Mode, string Prompt, string? BaseDefinitionJson,
    string? ResultDefinitionJson, string Status, string? Message, string? WarningsJson, string? Model, int Attempts, int TokensIn, int TokensOut, int DurationMs);

public interface IStudioAiRepository
{
    Task<long> InsertAiGenerationAsync(AiGenerationInsert g);
    Task<IReadOnlyList<AiGenerationRow>> AiGenerationsAsync(long tenantId, long userId, int take);
}

/// <summary>What the model hands back through the propose tool (parsed leniently; everything is re-checked by the server).</summary>
internal sealed record AiProposal(string? Title, JsonElement Definition, IReadOnlyList<AiProposalMapping>? Mappings, IReadOnlyList<string>? Unmapped,
    IReadOnlyList<string>? Assumptions, string? Explanation);
internal sealed record AiProposalMapping(string? Term, string? Code, string? Kind, string? Confidence);

// ------------------------------------------------------------------ service
/// <summary>
/// Natural language → report / dashboard definition. The model sees only the part of the semantic model the requesting user may read (no data,
/// no SQL, no other tenant) and can only answer through one tool that returns a definition of codes. The server then validates that definition
/// with the user's own rights (one repair round with the error), previews it as the user (query log origin AI), checks every term mapping against
/// the model, drops explanation sentences that quote numbers the request did not contain, and builds the lineage itself. Nothing is saved: the
/// draft goes back to the builder and only the user's own save creates a report or dashboard. Every request is logged in rpt.AiGeneration.
/// </summary>
public sealed partial class StudioAiService(IAiRepository ai, ILlmClient llm, ISecretProtector secrets, IClock clock, ICurrentUser me, IAuthorizationService authz,
    SemanticModelService model, StudioReportService reports, StudioDashboardService dashboards, IStudioAiRepository repo)
{
    public const int MaxPromptLength = 2000, MaxAttempts = 2, MaxOutputTokens = 6000, HistorySize = 30;
    public const string UsageFeature = "STUDIO_GENERATOR", ToolName = "propose_definition";
    public static readonly string[] Kinds = ["REPORT", "DASHBOARD"];
    private static readonly string[] Confidences = ["HIGH", "MEDIUM", "LOW"];

    [GeneratedRegex(@"\d[\d.,]*\d|\d")] private static partial Regex NumberRegex();
    [GeneratedRegex(@"(?<=[.!?…])\s+")] private static partial Regex SentenceSplit();

    public async Task<IReadOnlyList<AiGenerationRow>> HistoryAsync()
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.Use);
        return await repo.AiGenerationsAsync(me.TenantId, me.UserId, HistorySize);
    }

    public async Task<StudioAiResult> GenerateAsync(StudioAiInput input, CancellationToken ct = default)
    {
        var kind = (input.Kind ?? "").Trim().ToUpperInvariant();
        if (!Kinds.Contains(kind)) throw ValidationException.For("kind", "Chỉ hỗ trợ tạo báo cáo (REPORT) hoặc dashboard (DASHBOARD).");
        await authz.EnsurePermissionAsync(Permissions.Ai.Use);
        await authz.EnsurePermissionAsync(kind == "REPORT" ? Permissions.Report.Manage : Permissions.Report.DashboardManage);
        var prompt = (input.Prompt ?? "").Trim();
        if (prompt.Length == 0) throw ValidationException.For("prompt", "Nhập yêu cầu.");
        if (prompt.Length > MaxPromptLength) throw ValidationException.For("prompt", $"Yêu cầu tối đa {MaxPromptLength} ký tự.");

        // REFINE: the base must itself be valid for this user (no smuggling a definition the user could not save).
        string? baseJson = null;
        if (kind == "REPORT" && input.CurrentReport is not null) baseJson = JsonSerializer.Serialize(await reports.CheckAsync(input.CurrentReport), AnalyticsService.Json);
        if (kind == "DASHBOARD" && input.CurrentDashboard is not null)
            baseJson = JsonSerializer.Serialize(await dashboards.CheckAsync(input.CurrentDashboard), AnalyticsService.Json);
        var mode = baseJson is null ? "CREATE" : "REFINE";
        var sw = Stopwatch.StartNew();

        async Task<StudioAiResult> Stop(string status, string message, string? modelName = null, int attempts = 0, int tin = 0, int tout = 0)
        {
            var id = await repo.InsertAiGenerationAsync(new AiGenerationInsert(me.TenantId, me.UserId, kind, mode, prompt, baseJson, null, status, message, null,
                modelName, attempts, tin, tout, (int)sw.ElapsedMilliseconds));
            return new StudioAiResult(id, status, message, kind, mode, null, null, null, [], [], [], [], null, [], [], null, null, null, modelName, attempts, tin, tout);
        }

        if (await ai.ActiveProviderAsync(me.TenantId) is not { } provider)
            return await Stop("NO_PROVIDER", "Doanh nghiệp chưa cấu hình nhà cung cấp AI. Bạn vẫn có thể dựng thủ công trong trình dựng.");
        var dto = await model.GetAsync();
        var system = SystemPrompt(kind, dto, clock.Today);
        var tool = new LlmTool(ToolName, kind == "REPORT"
                ? "Đề xuất cấu hình báo cáo Studio (chỉ mã chỉ tiêu/chiều trong mô hình). Đây là cách DUY NHẤT để trả lời."
                : "Đề xuất cấu hình dashboard Studio (chỉ mã chỉ tiêu/chiều trong mô hình). Đây là cách DUY NHẤT để trả lời.",
            ToolSchema(kind));
        var user = new StringBuilder();
        if (baseJson is not null) user.Append("Cấu hình hiện tại (sửa trên cấu hình này, giữ nguyên id các phần không đổi):\n").Append(baseJson).Append("\n\n");
        user.Append("Yêu cầu của người dùng:\n").Append(prompt);
        var history = new List<LlmMessage> { new("user", user.ToString()) };

        var period = AiAdminService.Period(clock);
        var endpoint = AiAdminService.Endpoint(provider, secrets);
        var modelName = provider.DefaultModel;
        int attempts = 0, tokensIn = 0, tokensOut = 0;
        AiProposal? proposal = null;
        StudioReportDefinition? report = null;
        StudioDashboardDefinition? board = null;
        string? lastError = null;
        while (attempts < MaxAttempts)
        {
            ct.ThrowIfCancellationRequested();
            var budget = await ai.EnsureBudgetAsync(me.TenantId, period);
            if (budget is null || AiAdminService.Exhausted(budget))
                return await Stop("BUDGET", budget is null ? "Chưa thiết lập ngân sách AI của doanh nghiệp." : "Đã dùng hết ngân sách AI của tháng.", modelName, attempts, tokensIn, tokensOut);
            LlmResponse r;
            attempts++;
            try { r = await llm.CompleteAsync(endpoint, new LlmRequest(modelName, system, history, [tool], MaxOutputTokens), ct); }
            catch (LlmException ex) { return await Stop("ERROR", "Nhà cung cấp AI không phản hồi (" + ex.Message + ").", modelName, attempts, tokensIn, tokensOut); }
            tokensIn += r.TokensIn;
            tokensOut += r.TokensOut;
            await ai.AddUsageAsync(me.TenantId, period, provider.Id, me.UserId, modelName, UsageFeature, r.TokensIn, r.TokensOut,
                AiAdminService.Cost(provider, r.TokensIn, r.TokensOut));
            if (r.StopReason == "refusal") return await Stop("REFUSED", "Mô hình AI từ chối yêu cầu này.", modelName, attempts, tokensIn, tokensOut);
            var call = r.ToolCalls.FirstOrDefault(t => t.Name == ToolName);
            if (call is null)
            {
                lastError = "Mô hình không trả về cấu hình" + (string.IsNullOrWhiteSpace(r.Text) ? "." : ": " + Trim(r.Text, 300));
                if (attempts >= MaxAttempts) break;
                history.Add(new LlmMessage("assistant", r.Text, r.ToolCalls, Raw: r.Raw));
                history.Add(new LlmMessage("user", $"Hãy trả lời bằng cách gọi công cụ {ToolName}. Nếu không đáp ứng được, vẫn gọi công cụ và ghi các nội dung không ánh xạ được vào unmapped."));
                continue;
            }
            try
            {
                proposal = JsonSerializer.Deserialize<AiProposal>(call.ArgumentsJson, AnalyticsService.Json)
                    ?? throw new JsonException("empty");
                if (kind == "REPORT")
                    report = await reports.CheckAsync(Strip(proposal.Definition.Deserialize<StudioReportDefinition>(AnalyticsService.Json)));
                else
                    board = await dashboards.CheckAsync(Strip(proposal.Definition.Deserialize<StudioDashboardDefinition>(AnalyticsService.Json)));
                lastError = null;
                break;
            }
            catch (Exception ex) when (ex is JsonException or ValidationException or ForbiddenException or NotFoundException or NotSupportedException)
            {
                lastError = ex switch
                {
                    JsonException or NotSupportedException => "Cấu hình không đúng định dạng.",
                    ValidationException v => Describe(v),
                    _ => ex.Message,
                };
                proposal = null; report = null; board = null;
                if (attempts >= MaxAttempts) break;
                history.Add(new LlmMessage("assistant", r.Text, r.ToolCalls, Raw: r.Raw));
                history.Add(new LlmMessage("tool", $"Cấu hình bị máy chủ từ chối: {lastError} Hãy sửa và gọi lại {ToolName}; chỉ dùng mã có trong mô hình.",
                    ToolCallId: call.Id, IsError: true));
                foreach (var extra in r.ToolCalls.Where(t => t.Id != call.Id))
                    history.Add(new LlmMessage("tool", "Bỏ qua.", ToolCallId: extra.Id, IsError: true));
            }
        }
        if (proposal is null || (report is null && board is null))
            return await Stop("INVALID", "AI chưa tạo được cấu hình hợp lệ: " + (lastError ?? "không rõ lý do."), modelName, attempts, tokensIn, tokensOut);

        // ---- server-side checks of what the AI says about its own answer
        var resultJson = JsonSerializer.Serialize((object?)report ?? board, AnalyticsService.Json);
        var calcs = (report?.Calculations ?? board?.Calculations ?? []).ToDictionary(c => c.Code, c => c);
        var measures = dto.Measures.Where(m => m.Accessible && m.Status == "ACTIVE").ToDictionary(m => m.MeasureCode, m => m);
        var dims = dto.Dimensions.Where(d => d.IsActive).ToDictionary(d => d.DimensionCode, d => d);
        var warnings = new List<string>();
        var mappings = new List<AiMappingDto>();
        foreach (var m in proposal.Mappings ?? [])
        {
            var code = (m.Code ?? "").Trim().ToUpperInvariant();
            var term = (m.Term ?? "").Trim();
            if (term.Length == 0 || code.Length == 0) continue;
            var conf = Confidences.Contains((m.Confidence ?? "").Trim().ToUpperInvariant()) ? m.Confidence!.Trim().ToUpperInvariant() : "LOW";
            string? name = measures.TryGetValue(code, out var mm) ? mm.DisplayName
                : dims.TryGetValue(code, out var dd) ? dd.DisplayName
                : calcs.TryGetValue(code, out var cc) ? cc.Label : null;
            var known = name is not null;
            mappings.Add(new AiMappingDto(Trim(term, 200), code, (m.Kind ?? "").Trim().ToUpperInvariant(), name, conf, known));
            if (!known) warnings.Add($"AI ánh xạ “{Trim(term, 80)}” vào mã {Trim(code, 40)} không có trong mô hình – mục này không được dùng.");
            else if (conf != "HIGH") warnings.Add($"AI hiểu “{Trim(term, 80)}” là “{name}” (độ chắc chắn {(conf == "LOW" ? "thấp" : "trung bình")}) – hãy kiểm tra lại.");
        }
        var unmapped = (proposal.Unmapped ?? []).Select(x => Trim(x.Trim(), 200)).Where(x => x.Length > 0).Distinct().Take(20).ToList();
        foreach (var u in unmapped) warnings.Add($"Chưa có dữ liệu cho “{u}” trong mô hình – cấu hình không gồm nội dung này.");
        var used = UsedMeasures(report, board);
        var unexplained = used.Where(c => mappings.All(m => m.Code != c)).ToList();
        if (unexplained.Count > 0)
            warnings.Add("Chỉ tiêu AI tự thêm, không nêu từ yêu cầu: " + string.Join(", ", unexplained.Select(c => measures.TryGetValue(c, out var x) ? x.DisplayName : calcs.TryGetValue(c, out var k) ? k.Label : c)) + ".");
        var assumptions = (proposal.Assumptions ?? []).Select(x => Trim(x.Trim(), 300)).Where(x => x.Length > 0).Take(10).ToList();
        var explanation = CleanExplanation(proposal.Explanation, prompt + " " + resultJson + " " + (baseJson ?? ""), warnings);

        var lineage = used.Select(c => measures.TryGetValue(c, out var m)
                ? new AiLineage(c, m.DisplayName, m.Kind, m.Unit, m.SourceName, m.FieldName, m.Aggregate, m.Expression, m.Version, m.ScopeNote, m.Description)
                : calcs.TryGetValue(c, out var k)
                    ? new AiLineage(c, k.Label, "CALCULATION", k.Unit, null, null, null, k.Expression, null, "Trường tính của bản nháp này", null)
                    : null)
            .OfType<AiLineage>().ToList();
        var changes = kind == "REPORT"
            ? Changes(report!.Sections.Select(s => (s.Id, s.Title ?? s.Type, s.Type, (object)s)), baseJson is null ? null
                : StudioReportService.Parse(baseJson).Sections.Select(s => (s.Id, s.Title ?? s.Type, s.Type, (object)s)))
            : Changes(board!.Widgets.Select(w => (w.Id, w.Title ?? w.Type, w.Type, (object)w)), baseJson is null ? null
                : StudioDashboardService.Parse(baseJson).Widgets.Select(w => (w.Id, w.Title ?? w.Type, w.Type, (object)w)));
        if (baseJson is not null)
        {
            var before = JsonNode.Parse(baseJson)!.AsObject();
            var after = JsonNode.Parse(resultJson)!.AsObject();
            foreach (var (key, label) in new[] { ("parameters", "tham số"), ("filters", kind == "REPORT" ? "điều kiện chung" : "bộ lọc chung"),
                         ("fixedFilters", "điều kiện cố định"), ("calculations", "trường tính") })
                if (!JsonNode.DeepEquals(before[key], after[key]) && (before[key] is not null || after[key] is not null)) changes.Add($"Đổi {label}.");
            if (changes.Count == 0) warnings.Add("AI không thay đổi gì so với cấu hình hiện tại.");
        }

        // ---- preview as the user (origin AI in the query log); a failure is reported, not hidden
        StudioReportRun? reportRun = null;
        StudioDashboardRun? boardRun = null;
        string? previewError = null;
        try
        {
            if (report is not null) reportRun = await reports.PreviewAsync(new StudioPreviewInput(report), ct, "AI");
            else boardRun = await dashboards.PreviewAsync(new DashboardPreviewInput(board!), ct, "AI");
        }
        catch (Exception ex) when (ex is ValidationException or ForbiddenException)
        {
            previewError = ex.Message;
        }

        var title = string.IsNullOrWhiteSpace(proposal.Title) ? null : Trim(proposal.Title.Trim(), 200);
        var genId = await repo.InsertAiGenerationAsync(new AiGenerationInsert(me.TenantId, me.UserId, kind, mode, prompt, baseJson, resultJson, "OK", title,
            JsonSerializer.Serialize(warnings, AnalyticsService.Json), modelName, attempts, tokensIn, tokensOut, (int)sw.ElapsedMilliseconds));
        return new StudioAiResult(genId, "OK", null, kind, mode, title, report, board, mappings, unmapped, assumptions, warnings, explanation, lineage, changes,
            reportRun, boardRun, previewError, modelName, attempts, tokensIn, tokensOut);
    }

    // ------------------------------------------------------------------ helpers
    private static string Trim(string s, int max) => s.Length <= max ? s : s[..max] + "…";

    private static string Describe(ValidationException v) =>
        v.Details is { Count: > 0 } d ? string.Join(" ", d.Values.SelectMany(x => x).Distinct()) : v.Message;

    /// <summary>The AI may not wire drill-through to a report (it does not see report ids): those settings are removed before validation.</summary>
    private static StudioDashboardDefinition? Strip(StudioDashboardDefinition? d) =>
        d is null ? null : d with { Widgets = (d.Widgets ?? []).Select(w => w with { DrillReportId = null, DrillReportParameter = null }).ToList() };
    private static StudioReportDefinition? Strip(StudioReportDefinition? d) => d;

    internal static IReadOnlyList<string> UsedMeasures(StudioReportDefinition? r, StudioDashboardDefinition? b) =>
        (r?.Sections.SelectMany(s => s.Measures ?? []) ?? b?.Widgets.SelectMany(w => w.Measures ?? []) ?? []).Distinct().ToList();

    /// <summary>
    /// The AI never sees data, so any number in its explanation that is not in the request or the definition would be invented:
    /// such sentences are dropped and the user is told.
    /// </summary>
    internal static string? CleanExplanation(string? text, string allowed, List<string> warnings)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var allowedNumbers = NumberRegex().Matches(allowed).Select(m => Digits(m.Value)).ToHashSet();
        var kept = new List<string>();
        var dropped = 0;
        foreach (var sentence in SentenceSplit().Split(text.Trim()))
        {
            var invented = NumberRegex().Matches(sentence).Select(m => Digits(m.Value)).Any(n => n.Length >= 2 && !allowedNumbers.Contains(n));
            if (invented) dropped++;
            else if (sentence.Trim().Length > 0) kept.Add(sentence.Trim());
        }
        if (dropped > 0) warnings.Add($"Đã bỏ {dropped} câu giải thích của AI có số liệu không kiểm chứng được (số liệu chỉ lấy từ phần xem trước).");
        var result = string.Join(" ", kept);
        return result.Length == 0 ? null : Trim(result, 2000);
        static string Digits(string s) => new(s.Where(char.IsDigit).ToArray());
    }

    internal static List<string> Changes(IEnumerable<(string Id, string Title, string Type, object Item)> after, IEnumerable<(string Id, string Title, string Type, object Item)>? before)
    {
        var a = after.ToList();
        if (before is null) return a.Select(x => $"Tạo “{x.Title}” ({x.Type}).").ToList();
        var b = before.ToList();
        var list = new List<string>();
        foreach (var x in a)
        {
            var old = b.FirstOrDefault(y => y.Id == x.Id);
            if (old.Id is null) list.Add($"Thêm “{x.Title}” ({x.Type}).");
            else if (JsonSerializer.Serialize(old.Item, AnalyticsService.Json) != JsonSerializer.Serialize(x.Item, AnalyticsService.Json)) list.Add($"Sửa “{x.Title}”.");
        }
        foreach (var y in b.Where(y => a.All(x => x.Id != y.Id))) list.Add($"Bỏ “{y.Title}” ({y.Type}).");
        if (list.Count == 0 && !a.Select(x => x.Id).SequenceEqual(b.Select(y => y.Id))) list.Add("Đổi thứ tự.");
        return list;
    }

    internal static string SystemPrompt(string kind, SemanticModelDto dto, DateOnly today)
    {
        var sb = new StringBuilder();
        sb.Append("Bạn là trợ lý dựng ").Append(kind == "REPORT" ? "báo cáo" : "dashboard")
          .Append(" trong Report Studio của ERP xây dựng Conbase. Bạn KHÔNG truy cập dữ liệu và KHÔNG viết SQL: bạn chỉ đề xuất cấu hình gồm mã chỉ tiêu, mã chiều, ")
          .Append("bộ lọc và bố cục, bằng cách gọi công cụ ").Append(ToolName).Append(". Máy chủ sẽ kiểm tra cấu hình theo quyền của người dùng và tự tính số liệu.\n")
          .Append("Quy tắc:\n- Chỉ dùng mã có trong danh sách dưới đây (đây là phần mô hình người dùng được xem). Không tự đặt mã chỉ tiêu mới.\n")
          .Append("- Nếu người dùng hỏi thứ không có trong mô hình: KHÔNG thay bằng chỉ tiêu gần giống; ghi nguyên văn vào unmapped.\n")
          .Append("- Ghi mappings cho MỌI cụm từ của yêu cầu mà bạn ánh xạ vào mã (term = cụm từ người dùng viết), với confidence HIGH/MEDIUM/LOW trung thực.\n")
          .Append("- Không đưa bất kỳ con số kết quả nào vào explanation (bạn không biết số liệu). explanation chỉ mô tả cấu hình.\n")
          .Append("- Giá trị cụ thể người dùng nêu (mã dự án, năm…) đặt thành ").Append(kind == "REPORT" ? "tham số (parameters)" : "bộ lọc chung (filters)")
          .Append(" có giá trị mặc định, để người xem đổi được.\n")
          .Append("- Công thức trường tính dùng [MÃ_CHỈ_TIÊU], + - * /, số và các hàm: ").Append(string.Join(", ", dto.Functions)).Append(".\n")
          .Append("- Hôm nay là ").Append(today.ToString("yyyy-MM-dd")).Append(". Chiều thời gian (TIME) có bucket DAY/MONTH/QUARTER/YEAR; giá trị lọc thời gian dạng yyyy-MM-dd.\n")
          .Append("- Phép lọc: EQ, NE, IN (values), BETWEEN (value, value2), GT, GTE, LT, LTE, IS_NULL, NOT_NULL, CONTAINS; với thời gian thêm LAST_DAYS (value = số ngày), THIS_MONTH, THIS_YEAR.\n");
        if (kind == "REPORT")
            sb.Append("Báo cáo: sections ≤ 20, mỗi phần có id (a-z0-9_-), type KPI (1–6 chỉ tiêu, không chiều) | TABLE (chiều + chỉ tiêu, sort, limit) | ")
              .Append("MATRIX (dimensions = chiều dòng ≤ 4, columnDimension = một chiều cột, 1–4 chỉ tiêu) | CHART (chart BAR/LINE/AREA/PIE/DONUT, đúng một chiều, ")
              .Append("các chỉ tiêu cùng đơn vị; PIE/DONUT một chỉ tiêu) | TEXT (text thuần); width FULL/HALF. parameters ≤ 8: code (A-Z0-9_), label, dimension, op ")
              .Append("(EQ, IN, BETWEEN, GTE, LTE, LAST_DAYS, THIS_MONTH, THIS_YEAR), required, defaultValue / defaultValues. calculations ≤ 10: code, label, expression, ")
              .Append("unit (MONEY/PERCENT/COUNT/NUMBER/DAYS), decimals.\n");
        else
            sb.Append("Dashboard: widgets ≤ 16, mỗi widget có id (a-z0-9_-), type KPI (chỉ tiêu, không chiều) | BAR | LINE | AREA | PIE | DONUT (đúng một chiều; ")
              .Append("các chỉ tiêu cùng đơn vị; PIE/DONUT một chỉ tiêu) | TABLE (chiều + chỉ tiêu); span 3/4/6/8/12 trên lưới 12 cột; crossFilter (widget một chiều, ")
              .Append("không phải KPI); drillPath ≤ 3 mức (thời gian phải mịn dần năm → quý → tháng → ngày, chiều khác không lặp). filters (bộ lọc chung) ≤ 6: code, ")
              .Append("label, dimension, op (EQ, IN, BETWEEN, GTE, LTE, LAST_DAYS, THIS_MONTH, THIS_YEAR), defaultValue / defaultValues; mỗi bộ lọc phải áp dụng được ")
              .Append("cho ít nhất một widget. fixedFilters: điều kiện luôn áp dụng. calculations như báo cáo.\n");
        sb.Append("\nCHIỀU (code – tên – loại):\n");
        foreach (var d in dto.Dimensions.Where(d => d.IsActive))
            sb.Append("- ").Append(d.DimensionCode).Append(" – ").Append(d.DisplayName).Append(" – ").Append(d.DimensionType)
              .Append(string.IsNullOrWhiteSpace(d.Description) ? "" : " – " + Trim(d.Description, 160)).Append('\n');
        sb.Append("\nCHỈ TIÊU (code – tên – đơn vị – các chiều phân tích được – mô tả):\n");
        foreach (var m in dto.Measures.Where(m => m.Accessible && m.Status == "ACTIVE"))
            sb.Append("- ").Append(m.MeasureCode).Append(" – ").Append(m.DisplayName).Append(" – ").Append(m.Unit).Append(" – [")
              .Append(string.Join(", ", m.Dimensions)).Append("] – ").Append(Trim(m.Description ?? "", 200)).Append('\n');
        return sb.ToString();
    }

    private static readonly JsonElement FilterSchema = JsonSerializer.SerializeToElement(new
    {
        type = "object",
        properties = new
        {
            dimension = new { type = "string" }, op = new { type = "string" }, value = new { type = "string" }, value2 = new { type = "string" },
            values = new { type = "array", items = new { type = "string" } },
        },
        required = new[] { "dimension", "op" },
    });

    internal static JsonElement ToolSchema(string kind)
    {
        var dim = new { type = "object", properties = new { dimension = new { type = "string" }, bucket = new { type = "string" } }, required = new[] { "dimension" } };
        var param = new
        {
            type = "object",
            properties = new
            {
                code = new { type = "string" }, label = new { type = "string" }, dimension = new { type = "string" }, op = new { type = "string" },
                required = new { type = "boolean" }, defaultValue = new { type = "string" }, defaultValue2 = new { type = "string" },
                defaultValues = new { type = "array", items = new { type = "string" } },
            },
            required = new[] { "code", "label", "dimension", "op" },
        };
        var calc = new
        {
            type = "object",
            properties = new { code = new { type = "string" }, label = new { type = "string" }, expression = new { type = "string" }, unit = new { type = "string" }, decimals = new { type = "integer" } },
            required = new[] { "code", "label", "expression" },
        };
        var sort = new { type = "object", properties = new { key = new { type = "string" }, desc = new { type = "boolean" } }, required = new[] { "key" } };
        var strings = new { type = "array", items = new { type = "string" } };
        object definition = kind == "REPORT"
            ? new
            {
                type = "object",
                properties = new
                {
                    sections = new
                    {
                        type = "array",
                        items = new
                        {
                            type = "object",
                            properties = new
                            {
                                id = new { type = "string" }, type = new { type = "string", @enum = StudioReportService.SectionTypes }, title = new { type = "string" },
                                measures = strings, dimensions = new { type = "array", items = dim }, columnDimension = dim,
                                filters = new { type = "array", items = FilterSchema }, sort = new { type = "array", items = sort }, limit = new { type = "integer" },
                                chart = new { type = "string", @enum = StudioReportService.ChartTypes }, text = new { type = "string" },
                                width = new { type = "string", @enum = new[] { "FULL", "HALF" } },
                            },
                            required = new[] { "id", "type" },
                        },
                    },
                    parameters = new { type = "array", items = param },
                    filters = new { type = "array", items = FilterSchema },
                    calculations = new { type = "array", items = calc },
                },
                required = new[] { "sections" },
            }
            : new
            {
                type = "object",
                properties = new
                {
                    widgets = new
                    {
                        type = "array",
                        items = new
                        {
                            type = "object",
                            properties = new
                            {
                                id = new { type = "string" }, type = new { type = "string", @enum = StudioDashboardService.WidgetTypes }, title = new { type = "string" },
                                measures = strings, dimensions = new { type = "array", items = dim }, filters = new { type = "array", items = FilterSchema },
                                sort = new { type = "array", items = sort }, limit = new { type = "integer" }, span = new { type = "integer", @enum = StudioDashboardService.Spans },
                                crossFilter = new { type = "boolean" }, drillPath = new { type = "array", items = dim },
                            },
                            required = new[] { "id", "type" },
                        },
                    },
                    filters = new { type = "array", items = param },
                    fixedFilters = new { type = "array", items = FilterSchema },
                    calculations = new { type = "array", items = calc },
                },
                required = new[] { "widgets" },
            };
        return JsonSerializer.SerializeToElement(new
        {
            type = "object",
            properties = new
            {
                title = new { type = "string", description = "Tên đề xuất" },
                definition,
                mappings = new
                {
                    type = "array",
                    items = new
                    {
                        type = "object",
                        properties = new
                        {
                            term = new { type = "string" }, code = new { type = "string" },
                            kind = new { type = "string", @enum = new[] { "MEASURE", "DIMENSION", "FILTER", "CALCULATION" } },
                            confidence = new { type = "string", @enum = Confidences },
                        },
                        required = new[] { "term", "code", "kind", "confidence" },
                    },
                },
                unmapped = new { type = "array", items = new { type = "string" }, description = "Cụm từ của yêu cầu không có trong mô hình" },
                assumptions = new { type = "array", items = new { type = "string" } },
                explanation = new { type = "string", description = "Mô tả ngắn cấu hình, không có số liệu" },
            },
            required = new[] { "definition", "mappings", "unmapped" },
        });
    }
}
