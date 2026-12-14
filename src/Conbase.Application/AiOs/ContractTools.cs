using System.Text.Json;
using System.Text.Json.Nodes;
using Conbase.Application.Contracts;
using Conbase.Domain;

namespace Conbase.Application.AiOs.Tools;

// ====================================================================== S2 – Contract & Claim Intelligence
// Both tools call the normal application services in the executing identity's scope (contract view / claim manage + project data scope).
// The agent sees only CONFIRMED clauses as facts; AI-extracted clauses are listed as unconfirmed and never used as evidence.
// The only write is a claim DRAFT, proposed as a High-risk action that a person must approve; approval, sending to the counterparty and recording
// the outcome stay with authorised people – there is no tool for them.

public sealed class ContractBriefTool(ContractReaderService reader) : AiTool
{
    public override ToolDefinition Definition { get; } = new("ctr.contract_brief", "Tóm tắt hợp đồng & điều khoản đã xác nhận",
        "Bức tranh pháp lý – vận hành của một hợp đồng: các điều khoản ĐÃ XÁC NHẬN (có trích dẫn nguyên văn, số trang), số điều khoản AI đọc còn chờ xác nhận, "
        + "mâu thuẫn giữa các điều khoản, nghĩa vụ đang mở, mốc, sự kiện có hạn gửi thông báo và các hồ sơ khiếu nại.",
        "CONTRACT", """
        {"type":"object","properties":{"contractId":{"type":"integer","minimum":1}},"required":["contractId"],"additionalProperties":false}
        """, null, Permissions.Contract.View, RiskLevels.Read, ToolCategories.Query);

    public override async Task<object?> ExecuteAsync(ToolContext ctx, JsonObject input, CancellationToken ct)
    {
        var d = await reader.GetAsync(In.Long(input, "contractId"));
        return new
        {
            d.ContractId, d.ContractNo, d.ContractName, d.Status, d.Direction, d.CurrencyCode, d.ProjectId, d.ProjectCode, d.PartnerName,
            RecordedTerms = d.Terms, d.NoticeDays,
            ConfirmedClauses = d.Clauses.Where(c => c.Status == ContractIntelValues.StatusConfirmed).Select(c => new
            {
                ClauseId = c.Id, c.ClauseRef, c.ClauseType, c.Title, c.PageNo, c.Quote, c.Summary, c.ValueNumber, c.ValueUnit,
            }),
            UnconfirmedClauseCount = d.Clauses.Count(c => c.Status == ContractIntelValues.StatusExtracted),
            d.Conflicts,
            OpenObligations = d.Obligations.Where(o => o.Status == "OPEN").Select(o => new { ObligationId = o.Id, o.Title, o.Party, o.DueDate, o.Overdue, o.ClauseId }),
            Milestones = d.Milestones.Select(m => new { MilestoneId = m.Id, m.MilestoneName, m.MilestoneType, m.PlannedDate, m.ActualDate, m.Status, m.Overdue }),
            Events = d.Events.Select(e => new
            {
                EventId = e.Id, e.EventNo, e.EventType, e.Title, e.EventDate, e.ImpactDays, e.ImpactAmount, e.Status, e.NoticeDueDate,
                NoticeDaysLeft = e.NoticeDaysLeft(d.Today), e.NotifiedOn, e.FieldIssueId,
            }),
            Claims = d.Claims.Select(c => new { ClaimId = c.Id, c.ClaimNo, c.ClaimType, c.Title, c.Status, c.ClaimedAmount, c.ClaimedDays, c.AiDrafted }),
            d.Today,
        };
    }
}

public sealed class DraftClaimTool(ContractClaimService claims) : AiTool
{
    public override ToolDefinition Definition { get; } = new("ctr.draft_claim", "Soạn NHÁP hồ sơ khiếu nại hợp đồng",
        "Lập hồ sơ khiếu nại (gia hạn thời gian và/hoặc chi phí) ở trạng thái NHÁP, có căn cứ: ít nhất một điều khoản ĐÃ XÁC NHẬN (clauseIds) và sự kiện hợp đồng "
        + "(eventIds). Không trình duyệt, không gửi bên kia – việc đó luôn do người có thẩm quyền thực hiện. Chỉ dùng id lấy từ ctr.contract_brief.",
        "CONTRACT", """
        {"type":"object","properties":{
          "contractId":{"type":"integer","minimum":1},
          "claimType":{"type":"string","enum":["TIME","COST","TIME_AND_COST"]},
          "title":{"type":"string","minLength":5,"maxLength":255},
          "basis":{"type":"string","minLength":20,"maxLength":8000},
          "claimedAmount":{"type":"number","exclusiveMinimum":0},
          "claimedDays":{"type":"integer","minimum":1,"maximum":3650},
          "clauseIds":{"type":"array","minItems":1,"maxItems":10,"items":{"type":"integer","minimum":1}},
          "eventIds":{"type":"array","maxItems":10,"items":{"type":"integer","minimum":1}}},
         "required":["contractId","claimType","title","basis","clauseIds"],"additionalProperties":false}
        """, null, Permissions.Contract.ClaimManage, RiskLevels.High, ToolCategories.Draft, TargetEntity: "ctr.Claim");

    private static IEnumerable<long> Ids(JsonObject input, string key) =>
        (input[key] as JsonArray ?? []).Select(n => n is JsonValue v && v.TryGetValue<long>(out var l) ? l : 0).Where(l => l > 0).Distinct();

    public override JsonObject Facts(JsonObject input)
    {
        var facts = (JsonObject)input.DeepClone();
        facts["clauseCount"] = Ids(input, "clauseIds").Count();
        facts["eventCount"] = Ids(input, "eventIds").Count();
        return facts;
    }

    public override string ProposalTitle(JsonObject input) => $"Soạn nháp hồ sơ khiếu nại ({In.Str(input, "claimType")}): {In.Str(input, "title")}";

    public override async Task<object?> ExecuteAsync(ToolContext ctx, JsonObject input, CancellationToken ct)
    {
        var evidence = Ids(input, "clauseIds").Select(id => new ContractClaimEvidenceInput("CLAUSE", id, null))
            .Concat(Ids(input, "eventIds").Select(id => new ContractClaimEvidenceInput("EVENT", id, null))).ToList();
        var days = In.Dec(input, "claimedDays");
        var claim = await claims.CreateAsync(In.Long(input, "contractId"),
            new ContractClaimInput(In.Str(input, "claimType") ?? "", In.Str(input, "title") ?? "", In.Str(input, "basis") ?? "", In.Dec(input, "claimedAmount"),
                days is null ? null : (int)days.Value), evidence, aiDrafted: true);
        return new { ClaimId = claim.Id, claim.ClaimNo, claim.Status, claim.ClaimType, claim.ClaimedAmount, claim.ClaimedDays, claim.Warnings };
    }

    public override long? TargetId(object? result) =>
        result is null ? null : JsonSerializer.SerializeToElement(result, ToolJson.Options).TryGetProperty("claimId", out var id) ? id.GetInt64() : null;
}
