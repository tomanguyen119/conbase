using System.Net;
using System.Net.Http.Headers;
using Conbase.Application.Admin;
using Conbase.Application.Ai;
using Conbase.Application.AiOs;
using Conbase.Application.Documents;
using Conbase.Application.Estimates;
using Conbase.Application.Sales;
using Conbase.Application.Tenders;
using Conbase.Application.Workflow;
using Conbase.Infrastructure.Jobs;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Dapper;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using V = Conbase.Application.Tenders.TenderIntelValues;

namespace Conbase.Tests.Integration;

/// <summary>
/// S4 – Tender Intelligence through the real API and database. The model is scripted; the tender documents are real Word/Excel files read by the real
/// extractors, so the verbatim check and the BOQ reader run against real content. Covers invented requirements, person-only confirmation, weighted
/// Bid/No-Bid decided by an authorised person, pricing scenarios proposed into the existing approval workflow, "BOQ thiếu đơn vị", permissions,
/// tenant isolation and the deadline reminder.
/// </summary>
[Collection("api")]
public class TenderIntelligenceTests(ConbaseFactory f)
{
    private static string Period => DateTime.UtcNow.AddHours(7).ToString("yyyy-MM");

    internal static readonly string[] Page1 =
    [
        "HỒ SƠ MỜI THẦU – GÓI THẦU XÂY LẮP NHÀ ĐIỀU HÀNH",
        "Bảo đảm dự thầu: 2% giá gói thầu, hiệu lực 120 ngày kể từ ngày đóng thầu.",
        "Thời gian thực hiện hợp đồng: 180 ngày kể từ ngày khởi công.",
    ];
    internal static readonly string[] Page2 =
    [
        "Nhà thầu phải có tối thiểu 02 hợp đồng tương tự đã hoàn thành trong 5 năm gần đây.",
        "Hồ sơ dự thầu nộp trước 9 giờ 00 ngày đóng thầu tại văn phòng Ban quản lý dự án.",
    ];

    /// <summary>A real .xlsx with inline strings and numbers.</summary>
    internal static byte[] Xlsx(string sheetName, IReadOnlyList<object?[]> rows)
    {
        using var ms = new MemoryStream();
        using (var doc = SpreadsheetDocument.Create(ms, SpreadsheetDocumentType.Workbook))
        {
            var wb = doc.AddWorkbookPart();
            wb.Workbook = new Workbook();
            var ws = wb.AddNewPart<WorksheetPart>();
            var data = new SheetData();
            for (var r = 0; r < rows.Count; r++)
            {
                var row = new Row { RowIndex = (uint)(r + 1) };
                for (var c = 0; c < rows[r].Length; c++)
                {
                    var v = rows[r][c];
                    if (v is null) continue;
                    var cellRef = $"{(char)('A' + c)}{r + 1}";
                    row.Append(v is string s
                        ? new Cell { CellReference = cellRef, DataType = CellValues.InlineString, InlineString = new InlineString(new Text(s)) }
                        : new Cell { CellReference = cellRef, CellValue = new CellValue(Convert.ToDecimal(v)) });
                }
                data.Append(row);
            }
            ws.Worksheet = new Worksheet(data);
            var sheets = wb.Workbook.AppendChild(new Sheets());
            sheets.Append(new Sheet { Id = wb.GetIdOfPart(ws), SheetId = 1, Name = sheetName });
            wb.Workbook.Save();
        }
        return ms.ToArray();
    }

    private static MultipartFormDataContent Upload(byte[] bytes, string fileName, string entityName, long entityId)
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(file, "file", fileName);
        form.Add(new StringContent("Hồ sơ mời thầu"), "title");
        form.Add(new StringContent("TENDER"), "category");
        form.Add(new StringContent("INTERNAL"), "confidentiality");
        form.Add(new StringContent(entityName), "entityName");
        form.Add(new StringContent(entityId.ToString()), "entityId");
        return form;
    }

    private async Task ConfigureAiAsync(ApiClient admin)
    {
        f.Llm.Reset();
        await admin.OkAsync(admin.PostAsync<ProviderDto>("/api/ai/admin/providers", new
        {
            providerCode = "COMPATIBLE", displayName = "LLM nội bộ", baseUrl = "https://llm.test/v1", apiKey = "sk-test-key-0123456789-S4",
            defaultModel = "test-model", isActive = true, inputCostPerMTok = 2m, outputCostPerMTok = 10m,
        }));
        await using (var db = f.OpenDb())
        {
            await db.ExecuteAsync("UPDATE ai.UsageBudget SET UsedTokens = 0, UsedCost = 0 WHERE PeriodMonth = @Period", new { Period });
            await db.ExecuteAsync("UPDATE ai.Setting SET KillSwitch = 0");
        }
        await admin.OkAsync(admin.PutAsync<BudgetDto>($"/api/ai/admin/budgets/{Period}", new { tokenLimit = 10_000_000, costLimit = 1_000m }));
    }

    private static async Task<TenderDetail> TenderAsync(ApiClient api, DateTime? deadline = null, long? investorId = null)
    {
        var investor = investorId ?? (await TestData.CreateInvestorAsync(api)).Id;
        return await api.OkAsync(api.PostAsync<TenderDetail>("/api/tenders", new
        {
            packageName = "Gói thầu xây lắp nhà điều hành", investorPartnerId = investor, estimatedValue = 5_000_000_000m, plannedBudget = 0m,
            bidSecurityAmount = 100_000_000m, submissionDeadline = deadline ?? DateTime.UtcNow.AddDays(20), contractType = "LUMP_SUM",
        }));
    }

    private async Task<ApiClient> AsAsync(ApiClient admin, string prefix, params (string Role, string Scope, long? ProjectId)[] roles)
    {
        var u = await TestData.CreateUserAsync(f, admin, prefix, roles);
        return await f.LoginAsync(u.UserName, TestData.Password);
    }

    private static object Req(int page, string category, string title, string quote, decimal? value = null, string? unit = null, bool mandatory = false) =>
        new { page, category, title, quote, summary = (string?)null, value, unit, mandatory, confidence = 0.9m };

    [Fact]
    public async Task Reader_keeps_only_requirements_quoted_verbatim_and_a_person_confirms_them_into_the_checklist()
    {
        var admin = await f.LoginAsync();
        var tender = await TenderAsync(admin);
        var doc = await admin.OkAsync(admin.SendFormAsync<DocumentDetail>("/api/documents",
            Upload(ContractIntelligenceTests.Docx(Page1, Page2), "hsmt.docx", "tnd.TenderPackage", tender.Id)));
        await ConfigureAiAsync(admin);
        f.Llm.ChatTool(TenderReaderService.ToolName, new
        {
            requirements = new object[]
            {
                Req(1, "BID_SECURITY", "Bảo đảm dự thầu", "Bảo đảm dự thầu: 2% giá gói thầu", 2m, "PERCENT", true),
                Req(1, "DURATION", "Thời gian thực hiện", "Thời gian thực hiện hợp đồng: 180 ngày kể từ ngày khởi công", 180m, "DAYS"),
                // misread value (3 is not written in the quote) → kept without a value
                Req(2, "QUALIFICATION", "Hợp đồng tương tự", "Nhà thầu phải có tối thiểu 02 hợp đồng tương tự đã hoàn thành", 3m, "COUNT", true),
                // invented condition: not in the document → discarded by the machine check
                Req(2, "PENALTY", "Phạt chậm", "Phạt chậm tiến độ 0,5% giá trị hợp đồng mỗi ngày", 0.5m, "PERCENT"),
            },
        });
        var url = $"/api/tenders/{tender.Id}";
        var a = await admin.OkAsync(admin.PostAsync<TenderAnalysisDto>($"{url}/analyses", new { documentId = doc.Id }));
        Assert.Equal(("ANALYZED", "DOCX", 2), (a.Status, a.TextSource, a.PageCount));
        Assert.Equal((4, 3, 1), (a.ProposedCount, a.KeptCount, a.DiscardedCount));
        Assert.Contains("=== TRANG 2 ===", Assert.Single(f.Llm.Calls).Body.ToJsonString());

        var intel = await admin.OkAsync(admin.GetAsync<TenderIntelDto>($"{url}/intelligence"));
        var pending = intel.Requirements.Where(r => r.Status == V.Extracted).ToList();
        Assert.Equal(3, pending.Count);
        Assert.All(pending, r => Assert.True(r.AnalysisId == a.Id && r.PageNo > 0 && r.Quote is not null && r.FileName == "hsmt.docx"));
        var invented = Assert.Single(intel.Requirements, r => r.Category == "PENALTY");
        Assert.Equal(V.Rejected, invented.Status);
        Assert.Contains("không có nguyên văn", invented.ReviewNote);
        var qual = Assert.Single(pending, r => r.Category == "QUALIFICATION");
        Assert.Null(qual.Value);
        Assert.Contains("không chứa số này", qual.CheckNote);
        // nothing AI proposed counts until a person confirms it
        Assert.Equal(0, intel.Confirmed);
        Assert.Contains(intel.Gaps, g => g.Code == "PENDING_REVIEW");
        Assert.Contains(intel.Gaps, g => g.Code == "CATEGORY_MISSING" && g.Category == "BID_SECURITY");

        // the page text is kept as evidence
        Assert.Contains("02 hợp đồng", (await admin.OkAsync(admin.GetAsync<TenderPageDto>($"/api/tender-analyses/{a.Id}/pages/2"))).Content);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync<TenderPageDto>($"/api/tender-analyses/{a.Id}/pages/3")).Status);

        // reading again does not duplicate requirements
        f.Llm.ChatTool(TenderReaderService.ToolName, new { requirements = new[] { Req(1, "BID_SECURITY", "Bảo đảm", "Bảo đảm dự thầu: 2% giá gói thầu", 2m, "PERCENT") } });
        var again = await admin.OkAsync(admin.PostAsync<TenderAnalysisDto>($"{url}/analyses", new { documentId = doc.Id }));
        Assert.Equal((1, 0, 0), (again.ProposedCount, again.KeptCount, again.DiscardedCount));
        Assert.Contains("trùng", again.Message);

        // a person confirms (optimistic concurrency) and records compliance
        var sec = Assert.Single(pending, r => r.Category == "BID_SECURITY");
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<RequirementDto>($"/api/tender-requirements/{sec.Id}/confirm", new { })).Status);
        var csec = await admin.OkAsync(admin.PostAsync<RequirementDto>($"/api/tender-requirements/{sec.Id}/confirm", new { rowVersion = sec.RowVersion }));
        Assert.Equal((V.Confirmed, 2m, "PERCENT"), (csec.Status, csec.Value, csec.Unit));
        Assert.NotNull(csec.ReviewedByName);
        Assert.Equal("INVALID_STATUS", (await admin.PostAsync<RequirementDto>($"/api/tender-requirements/{sec.Id}/confirm",
            new { rowVersion = csec.RowVersion })).Error!.Code);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync<RequirementDto>($"/api/tender-requirements/{qual.Id}/confirm",
            new { rowVersion = sec.RowVersion })).Status);
        var cqual = await admin.OkAsync(admin.PostAsync<RequirementDto>($"/api/tender-requirements/{qual.Id}/confirm",
            new { value = 2m, unit = "COUNT", rowVersion = qual.RowVersion }));
        Assert.Equal(2m, cqual.Value);
        // a value that is not the number in the quote needs a reason
        var dur = Assert.Single(pending, r => r.Category == "DURATION");
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<RequirementDto>($"/api/tender-requirements/{dur.Id}/confirm",
            new { value = 150m, unit = "DAYS", rowVersion = dur.RowVersion })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<RequirementDto>($"/api/tender-requirements/{dur.Id}/reject",
            new { rowVersion = dur.RowVersion })).Status);
        await admin.OkAsync(admin.PostAsync<RequirementDto>($"/api/tender-requirements/{dur.Id}/reject", new { note = "Trùng mục 1.3", rowVersion = dur.RowVersion }));

        Assert.Equal("NOT_CONFIRMED", (await admin.PutAsync<RequirementDto>($"/api/tender-requirements/{dur.Id}/compliance",
            new { compliance = "MET" })).Error!.Code);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsync<RequirementDto>($"/api/tender-requirements/{cqual.Id}/compliance",
            new { compliance = "NOT_MET", rowVersion = cqual.RowVersion })).Status);
        await admin.OkAsync(admin.PutAsync<RequirementDto>($"/api/tender-requirements/{cqual.Id}/compliance",
            new { compliance = "NOT_MET", note = "Mới có 01 hợp đồng tương tự – cần liên danh", rowVersion = cqual.RowVersion }));
        await admin.OkAsync(admin.PutAsync<RequirementDto>($"/api/tender-requirements/{csec.Id}/compliance", new { compliance = "MET", rowVersion = csec.RowVersion }));

        // a manual requirement is entered by a person and counts immediately
        var manual = await admin.OkAsync(admin.PostAsync<RequirementDto>($"{url}/requirements", new
        {
            category = "SUBMISSION", title = "Nộp hồ sơ trước 9h00", quote = "Hồ sơ dự thầu nộp trước 9 giờ 00 ngày đóng thầu",
        }));
        Assert.Equal(("USER", V.Confirmed), (manual.Source, manual.Status));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<RequirementDto>($"{url}/requirements", new { category = "NOPE", title = "x" })).Status);

        intel = await admin.OkAsync(admin.GetAsync<TenderIntelDto>($"{url}/intelligence"));
        Assert.Equal((3, 1, 1), (intel.Confirmed, intel.Met, intel.NotMet));
        Assert.Contains(intel.Gaps, g => g.Code == "MANDATORY_NOT_MET" && g.Severity == "CRITICAL");
        Assert.DoesNotContain(intel.Gaps, g => g.Code == "CATEGORY_MISSING" && g.Category is "BID_SECURITY" or "SUBMISSION" or "QUALIFICATION");

        await using var db = f.OpenDb();
        // the database refuses an AI requirement without its citation
        var ex = await Assert.ThrowsAsync<SqlException>(() => db.ExecuteAsync("UPDATE tnd.Requirement SET Quote = NULL WHERE Id = @id", new { id = csec.Id }));
        Assert.Contains("CK_tnd_Requirement_Evidence", ex.Message);
        Assert.Equal(1, await db.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM core.AuditLog WHERE EntityName = N'tnd.Requirement' AND EntityId = @id AND Action = N'CONFIRM'", new { id = cqual.Id }));
    }

    [Fact]
    public async Task Without_a_provider_the_text_is_kept_and_unsupported_files_are_refused()
    {
        var admin = await f.LoginAsync();
        var tender = await TenderAsync(admin);
        var doc = await admin.OkAsync(admin.SendFormAsync<DocumentDetail>("/api/documents",
            Upload(ContractIntelligenceTests.Docx(Page1, Page2), "hsmt.docx", "tnd.TenderPackage", tender.Id)));
        f.Llm.Reset();
        await using (var db = f.OpenDb()) await db.ExecuteAsync("UPDATE ai.Provider SET IsActive = 0");
        var a = await admin.OkAsync(admin.PostAsync<TenderAnalysisDto>($"/api/tenders/{tender.Id}/analyses", new { documentId = doc.Id }));
        Assert.Equal(("TEXT_ONLY", 2, 0), (a.Status, a.PageCount, a.ProposedCount));
        Assert.Empty(f.Llm.Calls);
        // a document of another package cannot be read for this one
        var other = await TenderAsync(admin);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<TenderAnalysisDto>($"/api/tenders/{other.Id}/analyses", new { documentId = doc.Id })).Status);
        // a scanned PDF: no text, no OCR, nothing invented
        var scan = await admin.OkAsync(admin.SendFormAsync<DocumentDetail>("/api/documents",
            Upload(ContractIntelligenceTests.Pdf(), "scan.pdf", "tnd.TenderPackage", tender.Id)));
        var s = await admin.OkAsync(admin.PostAsync<TenderAnalysisDto>($"/api/tenders/{tender.Id}/analyses", new { documentId = scan.Id }));
        Assert.Equal("NO_TEXT", s.Status);
        Assert.Contains("OCR", s.Message);
    }

    private static object Scores(BidEvaluationDto e, int score, string? knockoutNote = null) => new
    {
        rowVersion = e.RowVersion,
        scores = e.Scores.Select(s => new { criterionId = s.CriterionId, score = (int?)score, note = s.IsKnockout ? knockoutNote : null }).ToArray(),
    };

    [Fact]
    public async Task Bid_no_bid_is_scored_by_people_explained_and_decided_only_by_an_authorised_person()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var sales = await AsAsync(admin, "sales", ("SALES", "COMPANY", null));
        var tender = await TenderAsync(admin);
        var url = $"/api/tenders/{tender.Id}/bid-evaluations";

        var e = await sales.OkAsync(sales.PostAsync<BidEvaluationDto>(url, null));
        Assert.Equal(("DRAFT", V.Insufficient), (e.Status, e.Recommendation));
        Assert.True(e.Scores.Count >= 3);
        Assert.Equal(100m, e.Scores.Sum(s => s.Weight));
        Assert.All(e.Scores, s => Assert.Null(s.Score));
        // facts come from CONBASE data, never a score by themselves
        Assert.Contains(e.Scores, s => s.Facts is not null);
        // one open assessment per package
        Assert.Equal(HttpStatusCode.Conflict, (await sales.PostAsync<BidEvaluationDto>(url, null)).Status);

        // a knock-out criterion at 0–1 needs a reason
        Assert.Equal(HttpStatusCode.BadRequest, (await sales.PutAsync<BidEvaluationDto>($"/api/bid-evaluations/{e.Id}", Scores(e, 1))).Status);
        var scored = await sales.OkAsync(sales.PutAsync<BidEvaluationDto>($"/api/bid-evaluations/{e.Id}", Scores(e, 4)));
        Assert.Equal((V.Bid, 80m, 100m), (scored.Recommendation, scored.Score, scored.AssessedWeightPct));
        Assert.NotEmpty(scored.Reasons);
        Assert.Equal(HttpStatusCode.Conflict, (await sales.PutAsync<BidEvaluationDto>($"/api/bid-evaluations/{e.Id}", Scores(e, 4))).Status);
        var knocked = await sales.OkAsync(sales.PutAsync<BidEvaluationDto>($"/api/bid-evaluations/{e.Id}", Scores(scored, 1, "Không thu xếp được bảo lãnh")));
        Assert.Equal(V.NoBid, knocked.Recommendation);
        Assert.StartsWith("Tiêu chí loại trừ", knocked.Reasons[0]);
        scored = await sales.OkAsync(sales.PutAsync<BidEvaluationDto>($"/api/bid-evaluations/{e.Id}", Scores(knocked, 4)));

        // V081: the evaluator proposes the decision (with a reason) to the BID_DECISION approval workflow; the approver decides there
        Assert.Equal(HttpStatusCode.BadRequest, (await sales.PostAsync<BidEvaluationDto>($"/api/bid-evaluations/{e.Id}/decide",
            new { decision = "BID", rowVersion = scored.RowVersion })).Status);
        var proposed = await sales.OkAsync(sales.PostAsync<BidEvaluationDto>($"/api/bid-evaluations/{e.Id}/decide",
            new { decision = "BID", note = "Đủ năng lực, biên lợi nhuận chấp nhận được", rowVersion = scored.RowVersion }));
        Assert.Equal(("PENDING_APPROVAL", "BID"), (proposed.Status, proposed.Decision));
        Assert.Null(proposed.DecidedByName);
        Assert.Equal("INVALID_STATUS", (await sales.PutAsync<BidEvaluationDto>($"/api/bid-evaluations/{e.Id}", Scores(proposed, 3))).Error!.Code);
        // no second open assessment while one waits for approval; the proposer has no approval task
        Assert.Equal(HttpStatusCode.Conflict, (await sales.PostAsync<BidEvaluationDto>(url, null)).Status);
        Assert.DoesNotContain((await sales.OkAsync(sales.GetAsync<PagedResult<TaskListItem>>("/api/workflow/tasks?pageSize=200"))).Items,
            t => t.InstanceId == proposed.WorkflowInstanceId);
        await Commercial.ApproveAsync(director, proposed.WorkflowInstanceId!.Value);
        var decided = (await sales.OkAsync(sales.GetAsync<List<BidEvaluationDto>>(url))).Single(x => x.Id == e.Id);
        Assert.Equal(("DECIDED", "BID"), (decided.Status, decided.Decision));
        Assert.NotNull(decided.DecidedByName);
        Assert.Equal("INVALID_STATUS", (await sales.PutAsync<BidEvaluationDto>($"/api/bid-evaluations/{e.Id}", Scores(decided, 3))).Error!.Code);

        // a new assessment supersedes the decided one
        var next = await sales.OkAsync(sales.PostAsync<BidEvaluationDto>(url, null));
        Assert.Equal(2, next.EvaluationNo);
        var all = await sales.OkAsync(sales.GetAsync<List<BidEvaluationDto>>(url));
        Assert.Equal("SUPERSEDED", all.Single(x => x.Id == e.Id).Status);

        await using var db = f.OpenDb();
        Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM ai.BusinessEvent WHERE IdempotencyKey = @k", new { k = $"Tender.BidDecided:{e.Id}" }));
        // the database refuses a decision without a person
        var ex = await Assert.ThrowsAsync<SqlException>(() => db.ExecuteAsync(
            "UPDATE tnd.BidEvaluation SET Status = N'DECIDED', Decision = N'BID' WHERE Id = @id", new { id = next.Id }));
        Assert.Contains("CK_tnd_BidEvaluation", ex.Message);
    }

    [Fact]
    public async Task Criteria_and_weights_are_configured_per_company_and_must_sum_to_100()
    {
        var admin = await f.LoginAsync();
        var investor = await TestData.CreateInvestorAsync(admin); // partners belong to the tenant
        var c = await admin.OkAsync(admin.PostAsync<CompanyDto>("/api/admin/companies", new { companyCode = TestData.Unique("TD"), companyName = "Công ty đấu thầu", baseCurrencyCode = "VND" }));
        admin.UseCompany(c.Id);
        var defaults = await admin.OkAsync(admin.GetAsync<BidCriteriaDto>("/api/tender-criteria"));
        Assert.False(defaults.Configured);
        Assert.Equal(12, defaults.Criteria.Count);
        Assert.Equal(100m, defaults.Criteria.Sum(x => x.Weight));

        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsync<BidCriteriaDto>("/api/tender-criteria", new
        {
            criteria = new[] { new { code = "A", name = "Năng lực", weight = 60m, isKnockout = true, sortOrder = 1, isActive = true } },
        })).Status);
        var saved = await admin.OkAsync(admin.PutAsync<BidCriteriaDto>("/api/tender-criteria", new
        {
            criteria = new object[]
            {
                new { code = "CAPABILITY", name = "Năng lực", weight = 50m, isKnockout = true, sortOrder = 1, isActive = true },
                new { code = "MARGIN", name = "Biên lợi nhuận", weight = 30m, isKnockout = false, sortOrder = 2, isActive = true },
                new { code = (string?)null, name = "Quan hệ chủ đầu tư", weight = 20m, isKnockout = false, sortOrder = 3, isActive = true },
            },
        }));
        Assert.True(saved.Configured);
        Assert.Equal(3, saved.Criteria.Count(x => x.IsActive));

        var tender = await TenderAsync(admin, investorId: investor.Id);
        var e = await admin.OkAsync(admin.PostAsync<BidEvaluationDto>($"/api/tenders/{tender.Id}/bid-evaluations", null));
        Assert.Equal(["CAPABILITY", "MARGIN", saved.Criteria.Single(x => x.SortOrder == 3).Code], e.Scores.Select(s => s.Code));

        // changing weights later does not rewrite an assessment already made (it keeps its copy)
        await admin.OkAsync(admin.PutAsync<BidCriteriaDto>("/api/tender-criteria", new
        {
            criteria = new object[]
            {
                new { code = "CAPABILITY", name = "Năng lực", weight = 70m, isKnockout = true, sortOrder = 1, isActive = true },
                new { code = "MARGIN", name = "Biên lợi nhuận", weight = 30m, isKnockout = false, sortOrder = 2, isActive = true },
            },
        }));
        var kept = (await admin.OkAsync(admin.GetAsync<List<BidEvaluationDto>>($"/api/tenders/{tender.Id}/bid-evaluations"))).Single();
        Assert.Equal(50m, kept.Scores.Single(s => s.Code == "CAPABILITY").Weight);

        var sales = await AsAsync(admin, "salesc", ("SALES", "COMPANY", null));
        sales.UseCompany(c.Id);
        Assert.Equal(HttpStatusCode.Forbidden, (await sales.PutAsync<BidCriteriaDto>("/api/tender-criteria", new { criteria = Array.Empty<object>() })).Status);
    }

    [Fact]
    public async Task Pricing_scenarios_compute_the_price_and_go_to_the_existing_price_approval_never_straight_to_the_bid()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var tender = await TenderAsync(admin);
        var url = $"/api/tenders/{tender.Id}";
        var viewer = await AsAsync(admin, "vwp", ("VIEWER", "COMPANY", null));
        var sales = await AsAsync(admin, "salesp", ("SALES", "COMPANY", null));
        var qs = await AsAsync(admin, "qsp", ("QS", "COMPANY", null));

        var body = new
        {
            scenarioName = "Mục tiêu", scenarioType = "TARGET", estimateId = (long?)null, rowVersion = (string?)null,
            lines = new[]
            {
                new { component = "MATERIAL", amount = 2_400_000_000m, note = (string?)null },
                new { component = "LABOR", amount = 1_000_000_000m, note = (string?)null },
                new { component = "SITE_OVERHEAD", amount = 600_000_000m, note = (string?)null },
            },
            companyOverheadPct = 5m, contingencyPct = 3m, insurancePct = 0.5m, profitPct = 6m, vatPct = 8m,
        };
        // prices are hidden from viewers; sales sees but cannot change them
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync<TenderPricingDto>($"{url}/pricing")).Status);
        await sales.OkAsync(sales.GetAsync<TenderPricingDto>($"{url}/pricing"));
        Assert.Equal(HttpStatusCode.Forbidden, (await sales.PostAsync<PricingScenarioDto>($"{url}/pricing-scenarios", body)).Status);

        var sc = await qs.OkAsync(qs.PostAsync<PricingScenarioDto>($"{url}/pricing-scenarios", body));
        var expected = Pricing.Compute(new Dictionary<string, decimal> { ["MATERIAL"] = 2_400_000_000m, ["LABOR"] = 1_000_000_000m, ["SITE_OVERHEAD"] = 600_000_000m },
            5m, 3m, 0.5m, 6m, 8m);
        Assert.Equal(expected, sc.Figures);
        Assert.Equal(4_000_000_000m, sc.Figures.CostBase);
        Assert.NotEmpty(sc.Sensitivity);
        Assert.NotNull(sc.VsPackageValuePct);
        Assert.Equal(HttpStatusCode.Conflict, (await qs.PostAsync<PricingScenarioDto>($"{url}/pricing-scenarios", body)).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await qs.PostAsync<PricingScenarioDto>($"{url}/pricing-scenarios",
            body with { scenarioName = "Sai", lines = new[] { new { component = "PROFIT", amount = 1m, note = (string?)null } } })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await qs.PostAsync<PricingScenarioDto>($"{url}/pricing-scenarios", body with { scenarioName = "Âm", profitPct = -60m })).Status);

        // from an estimate: the costs come from the estimate and cannot be overridden by hand
        var boq = await admin.OkAsync(admin.PostAsync<BoqDetail>("/api/boqs", new { boqName = "BOQ dự thầu", boqType = "TENDER", tenderPackageId = tender.Id, currencyCode = "VND" }));
        var m3 = (await Commercial.CatalogAsync(admin)).Uoms.Single(u => u.UomCode == "M3");
        boq = await admin.OkAsync(admin.PostAsync<BoqDetail>($"/api/boqs/{boq.Id}/items", new
        {
            itemNo = "1", itemType = "WORK", description = "Bê tông móng", uomId = m3.Id, quantity = 100m, unitPrice = 2_000_000m, sortOrder = 1,
        }));
        boq = await EstimateReview.ApproveBoqAsync(admin, director, boq.Id);
        var est = await admin.OkAsync(admin.PostAsync<EstimateDto>("/api/estimates", new { boqId = boq.Id, estimateType = "TENDER", overheadPct = 0m, profitPct = 0m, vatPct = 8m }));
        var fromEst = await qs.OkAsync(qs.PostAsync<PricingScenarioDto>($"{url}/pricing-scenarios", body with
        {
            scenarioName = "Theo dự toán", scenarioType = "SAFE", estimateId = (long?)est.Id,
            lines = new[] { new { component = "TRANSPORT", amount = 10_000_000m, note = (string?)"Vận chuyển" } },
        }));
        Assert.Equal(est.DirectCost + 10_000_000m, fromEst.Figures.CostBase);
        Assert.Contains(fromEst.Lines, l => l.Basis == "ESTIMATE");
        Assert.Equal(est.EstimateNo, fromEst.EstimateNo);

        // propose: a new price revision in the existing TENDER_PRICE workflow; the bid price changes only after approval
        Assert.Equal(HttpStatusCode.Forbidden, (await sales.PostAsync<TenderDetail>($"/api/pricing-scenarios/{sc.Id}/propose-price", new { discountPct = 0m })).Status);
        var proposed = await admin.OkAsync(admin.PostAsync<TenderDetail>($"/api/pricing-scenarios/{sc.Id}/propose-price", new { discountPct = 0m, reason = "Theo kịch bản mục tiêu" }));
        Assert.Equal("PRICE_APPROVAL", proposed.Status);
        var rev = Assert.Single(proposed.Revisions);
        Assert.Equal(sc.Figures.BidPrice, rev.BidPrice);
        Assert.Contains("Mục tiêu", rev.Reason);
        Assert.Null(proposed.BidPrice);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await admin.PostAsync<TenderDetail>($"/api/pricing-scenarios/{fromEst.Id}/propose-price", new { discountPct = 0m })).Status);
        await Commercial.ApproveAsync(director, rev.WorkflowInstanceId!.Value);
        Assert.Equal(sc.Figures.BidPrice, (await admin.OkAsync(admin.GetAsync<TenderDetail>(url))).BidPrice);

        // archive / restore keep history (nothing is deleted)
        var archived = await qs.OkAsync(qs.PostAsync<PricingScenarioDto>($"/api/pricing-scenarios/{fromEst.Id}/archive", new { rowVersion = fromEst.RowVersion }));
        Assert.Equal("ARCHIVED", archived.Status);
        Assert.Equal("INVALID_STATUS", (await qs.PutAsync<PricingScenarioDto>($"/api/pricing-scenarios/{fromEst.Id}", body with { rowVersion = archived.RowVersion })).Error!.Code);
        var pricing = await qs.OkAsync(qs.GetAsync<TenderPricingDto>($"{url}/pricing"));
        Assert.Equal(2, pricing.Scenarios.Count);
        Assert.Equal(sc.Figures.BidPrice, pricing.ApprovedBidPrice);
    }

    private static readonly object?[][] BoqSheet =
    [
        ["BẢNG KHỐI LƯỢNG MỜI THẦU"],
        ["STT", "Nội dung công việc", "Đơn vị", "Khối lượng", "Đơn giá"],
        ["A", "PHẦN MÓNG", null, null, null],
        ["1", "Bê tông móng M300", "m3", 120.5m, 1_850_000m],
        ["2", "Cốt thép móng (tấn)", null, 12m, 21_000_000m],
        ["3", "Đắp đất hoàn trả", "m3", 40m, null],
        ["4", "Ván khuôn móng", "hộp", 300m, 150_000m],
    ];

    [Fact]
    public async Task Boq_thieu_don_vi_rows_without_a_unit_are_reported_and_never_imported_unless_a_person_chooses_the_unit()
    {
        var admin = await f.LoginAsync();
        var tender = await TenderAsync(admin);
        var boq = await admin.OkAsync(admin.PostAsync<BoqDetail>("/api/boqs", new { boqName = "BOQ mời thầu", boqType = "TENDER", tenderPackageId = tender.Id, currencyCode = "VND" }));
        var doc = await admin.OkAsync(admin.SendFormAsync<DocumentDetail>("/api/documents", Upload(Xlsx("KL", BoqSheet), "boq.xlsx", "tnd.TenderPackage", tender.Id)));

        var preview = await admin.OkAsync(admin.PostAsync<BoqImportPreviewDto>($"/api/boqs/{boq.Id}/import/preview", new { documentId = doc.Id }));
        Assert.Equal("KL", preview.SheetName);
        Assert.Equal(5, preview.Rows.Count);
        var noUnit = Assert.Single(preview.Rows, r => r.Description.StartsWith("Cốt thép"));
        Assert.Contains("Thiếu đơn vị tính.", noUnit.Issues);
        Assert.Null(noUnit.UomId);
        Assert.Equal("TAN", noUnit.SuggestedUomCode); // a suggestion only
        var unknown = Assert.Single(preview.Rows, r => r.Description.StartsWith("Ván khuôn"));
        Assert.Contains(unknown.Issues, i => i.Contains("không có trong danh mục"));
        Assert.Equal(3, preview.Importable); // section + 2 rows with a unit
        Assert.Contains(preview.Notes, n => n.Contains("KHÔNG được nhập"));

        // import without choosing: the two rows are skipped and reported, nothing is guessed
        var r1 = await admin.OkAsync(admin.PostAsync<BoqImportResult>($"/api/boqs/{boq.Id}/import", new { documentId = doc.Id, sheetName = "KL" }));
        Assert.Equal((2, 1, 2), (r1.Imported, r1.Sections, r1.Skipped));
        Assert.Contains(noUnit.RowNo, r1.SkippedRows);
        var detail = await admin.OkAsync(admin.GetAsync<BoqDetail>($"/api/boqs/{boq.Id}"));
        Assert.Equal(3, detail.Items.Count);
        Assert.All(detail.Items.Where(i => i.ItemType != "SECTION"), i => Assert.NotNull(i.UomId));
        Assert.All(detail.Items.Where(i => i.ItemType != "SECTION"), i => Assert.Equal(detail.Items.Single(s => s.ItemType == "SECTION").Id, i.ParentItemId));
        Assert.Equal(120.5m * 1_850_000m, detail.TotalAmount);

        // the person chooses a unit for the row: now it is imported (the number already used gets a suffix, never overwritten)
        var tan = preview.Units.Single(u => u.Code == "TAN");
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<BoqImportResult>($"/api/boqs/{boq.Id}/import",
            new { documentId = doc.Id, sheetName = "KL", unitChoices = new Dictionary<int, long> { [noUnit.RowNo] = -1 } })).Status);
        var r2 = await admin.OkAsync(admin.PostAsync<BoqImportResult>($"/api/boqs/{boq.Id}/import", new
        {
            documentId = doc.Id, sheetName = "KL", unitChoices = new Dictionary<int, long> { [noUnit.RowNo] = tan.Id }, skipRows = new[] { 3, 4, 6 },
        }));
        Assert.Equal((1, 0), (r2.Imported, r2.Sections));
        detail = await admin.OkAsync(admin.GetAsync<BoqDetail>($"/api/boqs/{boq.Id}"));
        var steel = Assert.Single(detail.Items, i => i.Description.StartsWith("Cốt thép"));
        Assert.Equal(("TAN", "2"), (steel.UomCode, steel.ItemNo));

        // analysis: missing price is flagged; no price is applied automatically
        var analysis = await admin.OkAsync(admin.GetAsync<BoqAnalysisDto>($"/api/boqs/{boq.Id}/analysis"));
        Assert.Contains(analysis.Issues, i => i.Code == "MISSING_PRICE" && i.ItemNo == "3");
        Assert.Contains(analysis.Notes, n => n.Contains("không tự áp dụng"));
        Assert.Equal(0m, (await admin.OkAsync(admin.GetAsync<BoqDetail>($"/api/boqs/{boq.Id}"))).Items.Single(i => i.ItemNo == "3").UnitPrice);

        // a file not linked to the package/project of the BOQ is refused; viewers cannot import
        var otherTender = await TenderAsync(admin);
        var foreign = await admin.OkAsync(admin.SendFormAsync<DocumentDetail>("/api/documents", Upload(Xlsx("KL", BoqSheet), "boq2.xlsx", "tnd.TenderPackage", otherTender.Id)));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<BoqImportPreviewDto>($"/api/boqs/{boq.Id}/import/preview", new { documentId = foreign.Id })).Status);
        var viewer = await AsAsync(admin, "vwb", ("VIEWER", "COMPANY", null));
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync<BoqImportPreviewDto>($"/api/boqs/{boq.Id}/import/preview", new { documentId = doc.Id })).Status);
        await viewer.OkAsync(viewer.GetAsync<BoqAnalysisDto>($"/api/boqs/{boq.Id}/analysis"));
    }

    [Fact]
    public async Task Permissions_and_tenant_isolation_hold_through_the_api_and_reminders_run_only_as_the_system()
    {
        var admin = await f.LoginAsync();
        var tender = await TenderAsync(admin, DateTime.UtcNow.AddDays(2));
        var url = $"/api/tenders/{tender.Id}";
        var eng = await AsAsync(admin, "engt", ("SITE_ENGINEER", "COMPANY", null));
        var viewer = await AsAsync(admin, "vwt", ("VIEWER", "COMPANY", null));

        // no tender permission: refused even though a screen could have shown the button
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.GetAsync<TenderIntelDto>($"{url}/intelligence")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.PostAsync<BidEvaluationDto>($"{url}/bid-evaluations", null)).Status);
        // viewer reads the checklist, cannot add, evaluate, analyse or decide
        await viewer.OkAsync(viewer.GetAsync<TenderIntelDto>($"{url}/intelligence"));
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync<RequirementDto>($"{url}/requirements", new { category = "SCOPE", title = "x" })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync<BidEvaluationDto>($"{url}/bid-evaluations", null)).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync<TenderAnalysisDto>($"{url}/analyses", new { documentId = 1 })).Status);

        var req = await admin.OkAsync(admin.PostAsync<RequirementDto>($"{url}/requirements", new { category = "SCOPE", title = "Thi công phần thân" }));
        var e = await admin.OkAsync(admin.PostAsync<BidEvaluationDto>($"{url}/bid-evaluations", null));
        var sc = await admin.OkAsync(admin.PostAsync<PricingScenarioDto>($"{url}/pricing-scenarios", new
        {
            scenarioName = "Cạnh tranh", scenarioType = "COMPETITIVE", lines = new[] { new { component = "MATERIAL", amount = 1_000_000m, note = (string?)null } },
            companyOverheadPct = 0m, contingencyPct = 0m, insurancePct = 0m, profitPct = 5m, vatPct = 8m,
        }));

        // deadline reminder: only the system runs it; one event per threshold, not repeated
        using (var scope = f.Services.CreateScope())
            await Assert.ThrowsAsync<ForbiddenException>(() => scope.ServiceProvider.GetRequiredService<TenderDeadlineService>().RunAsync());
        var job = new TenderDeadlineScheduler(f.Services.GetRequiredService<IServiceScopeFactory>(), new JobOptions(), NullLogger<TenderDeadlineScheduler>.Instance);
        await job.RunOnceAsync(CancellationToken.None);
        await job.RunOnceAsync(CancellationToken.None);
        await using var db = f.OpenDb();
        Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM ai.BusinessEvent WHERE IdempotencyKey = @k", new { k = $"Tender.Deadline:{tender.Id}:3" }));

        // tenant isolation: the same ids moved to another tenant are not found, whoever asks
        var tenantId = await db.ExecuteScalarAsync<long>("INSERT core.Tenant(TenantCode, TenantName) OUTPUT INSERTED.Id VALUES (@c, N'Doanh nghiệp B')", new { c = TestData.Unique("TB") });
        await db.ExecuteAsync("UPDATE tnd.Requirement SET TenantId = @tenantId WHERE Id = @id", new { tenantId, id = req.Id });
        await db.ExecuteAsync("UPDATE tnd.BidEvaluation SET TenantId = @tenantId WHERE Id = @id", new { tenantId, id = e.Id });
        await db.ExecuteAsync("UPDATE tnd.PricingScenario SET TenantId = @tenantId WHERE Id = @id", new { tenantId, id = sc.Id });
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsync<RequirementDto>($"/api/tender-requirements/{req.Id}/reject", new { note = "x", rowVersion = req.RowVersion })).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PutAsync<BidEvaluationDto>($"/api/bid-evaluations/{e.Id}", Scores(e, 3))).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PutAsync<PricingScenarioDto>($"/api/pricing-scenarios/{sc.Id}", new { scenarioName = "x" })).Status);
        await db.ExecuteAsync("UPDATE tnd.TenderPackage SET TenantId = @tenantId WHERE Id = @id", new { tenantId, id = tender.Id });
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync<TenderIntelDto>($"{url}/intelligence")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync<TenderPricingDto>($"{url}/pricing")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync<List<BidEvaluationDto>>($"{url}/bid-evaluations")).Status);
    }

    [Fact]
    public async Task S4_template_installs_one_observe_only_tender_agent_with_read_only_tools()
    {
        var admin = await f.LoginAsync();
        var r = await admin.OkAsync(admin.PostAsync<IntelligenceInstallResult>("/api/ai/os/templates/s4-tender", null));
        Assert.Equal([TenderPilotService.TenderAgent], r.Agents);
        Assert.Equal([BusinessEventTypes.TenderDeadlineApproaching], r.Subscriptions);
        Assert.Equal("PILOT_INSTALLED", (await admin.PostAsync<IntelligenceInstallResult>("/api/ai/os/templates/s4-tender", null)).Error!.Code);
        var agents = await admin.OkAsync(admin.GetAsync<PagedResult<AgentListItem>>("/api/ai/os/agents?pageSize=200"));
        var agent = Assert.Single(agents.Items, x => x.AgentCode == TenderPilotService.TenderAgent);
        Assert.Equal((AgentStatus.Draft, ExecutionLevels.Observe), (agent.Status, agent.ExecutionLevel));
        var tools = await admin.OkAsync(admin.GetAsync<List<ToolDto>>("/api/ai/os/tools"));
        foreach (var code in new[] { "tnd.tender_brief", "tnd.bid_assessment", "est.boq_check" })
            Assert.Equal((RiskLevels.Read, ToolCategories.Query), (Assert.Single(tools, t => t.ToolCode == code).RiskLevel, tools.Single(t => t.ToolCode == code).ActionCategory));
        // no tool can decide, price or submit a bid
        Assert.DoesNotContain(tools, t => t.ToolCode.StartsWith("tnd.") && (t.ToolCode.Contains("decide") || t.ToolCode.Contains("price") || t.ToolCode.Contains("submit")));
    }
}
