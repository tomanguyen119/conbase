using System.Net;
using System.Net.Http.Headers;
using Conbase.Application.Abstractions;
using Conbase.Application.AiOs;
using Conbase.Application.Ai;
using Conbase.Application.Contracts;
using Conbase.Application.Documents;
using Conbase.Infrastructure.Contracts;
using Conbase.Infrastructure.Jobs;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Dapper;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// S2 – Contract & Claim Intelligence. The model is scripted (ScriptedLlm); the contract file is a real Word document read by the real extractor,
/// so the verbatim-quote check runs against real text. Covers: a reader that invents or misreads clauses, contradictory clauses, person-only
/// confirmation, obligations/events from confirmed clauses only, the claim workflow, permissions, data scope and tenant isolation.
/// </summary>
[Collection("api")]
public class ContractIntelligenceTests(ConbaseFactory f)
{
    private static string Period => DateTime.UtcNow.AddHours(7).ToString("yyyy-MM");
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));

    // ---- the contract file (two "pages": a page break before the appendix) -------------------------------------------------------------
    internal static readonly string[] Page1 =
    [
        "HỢP ĐỒNG THI CÔNG XÂY DỰNG",
        "Điều 5. Tạm ứng: Bên A tạm ứng cho Bên B 10% giá trị hợp đồng trong vòng 7 ngày kể từ ngày ký.",
        "Điều 8. Thanh toán: Bên A thanh toán trong vòng 30 ngày kể từ ngày nhận đủ hồ sơ thanh toán hợp lệ.",
        "Điều 12.1. Khi phát sinh sự kiện có thể dẫn đến khiếu nại, Bên B phải thông báo bằng văn bản cho Bên A trong vòng 14 ngày kể từ ngày biết sự kiện.",
    ];
    internal static readonly string[] Page2 =
    [
        "PHỤ LỤC 2. Điều khoản thanh toán: Bên A thanh toán trong vòng 45 ngày kể từ ngày nhận hóa đơn.",
        "Điều 15. Bảo hành công trình là 24 tháng kể từ ngày nghiệm thu bàn giao.",
    ];

    internal static byte[] Docx(string[] page1, string[] page2)
    {
        using var ms = new MemoryStream();
        using (var doc = WordprocessingDocument.Create(ms, WordprocessingDocumentType.Document))
        {
            var main = doc.AddMainDocumentPart();
            var body = new Body();
            foreach (var t in page1) body.Append(new Paragraph(new Run(new Text(t))));
            var first = true;
            foreach (var t in page2)
            {
                var run = first ? new Run(new Break { Type = BreakValues.Page }, new Text(t)) : new Run(new Text(t));
                body.Append(new Paragraph(run));
                first = false;
            }
            main.Document = new Document(body);
            main.Document.Save();
        }
        return ms.ToArray();
    }

    /// <summary>A real PDF (PdfPig writer): with lines of text, or a page with no text layer at all (what a scan looks like to the reader).</summary>
    internal static byte[] Pdf(params string[] lines)
    {
        var builder = new UglyToad.PdfPig.Writer.PdfDocumentBuilder();
        var page = builder.AddPage(UglyToad.PdfPig.Content.PageSize.A4);
        if (lines.Length > 0)
        {
            var font = builder.AddStandard14Font(UglyToad.PdfPig.Fonts.Standard14Fonts.Standard14Font.Helvetica);
            for (var i = 0; i < lines.Length; i++) page.AddText(lines[i], 11, new UglyToad.PdfPig.Core.PdfPoint(50, 780 - i * 18), font);
        }
        return builder.Build();
    }

    private static MultipartFormDataContent Upload(byte[] bytes, string fileName, long projectId, long contractId, string confidentiality = "INTERNAL")
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(file, "file", fileName);
        form.Add(new StringContent("Hợp đồng thi công đã ký"), "title");
        form.Add(new StringContent("CONTRACT"), "category");
        form.Add(new StringContent(confidentiality), "confidentiality");
        form.Add(new StringContent(projectId.ToString()), "projectId");
        form.Add(new StringContent("ctr.Contract"), "entityName");
        form.Add(new StringContent(contractId.ToString()), "entityId");
        return form;
    }

    private async Task ConfigureAiAsync(ApiClient admin)
    {
        f.Llm.Reset();
        await admin.OkAsync(admin.PostAsync<ProviderDto>("/api/ai/admin/providers", new
        {
            providerCode = "COMPATIBLE", displayName = "LLM nội bộ", baseUrl = "https://llm.test/v1", apiKey = "sk-test-key-0123456789-S2",
            defaultModel = "test-model", isActive = true, inputCostPerMTok = 2m, outputCostPerMTok = 10m,
        }));
        await using (var db = f.OpenDb())
        {
            await db.ExecuteAsync("UPDATE ai.UsageBudget SET UsedTokens = 0, UsedCost = 0 WHERE PeriodMonth = @Period", new { Period });
            await db.ExecuteAsync("UPDATE ai.Setting SET KillSwitch = 0");
        }
        await admin.OkAsync(admin.PutAsync<BudgetDto>($"/api/ai/admin/budgets/{Period}", new { tokenLimit = 10_000_000, costLimit = 1_000m }));
    }

    private sealed record Setup(ApiClient Admin, ApiClient Director, Conbase.Application.Projects.ProjectDetail Project, ContractDetail Contract, DocumentDetail Doc);

    /// <summary>Active project, approved investor contract (advance 10 %, retention 5 %, warranty 12 months) and the signed contract file linked to it.</summary>
    private async Task<Setup> ContractWithFileAsync(byte[]? file = null, string fileName = "hop-dong.docx")
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var boq = await Procurement.ApprovedBoqAsync(admin, director, project.Id);
        var a2 = boq.Items.Single(i => i.ItemNo == "A.2");
        var contract = await Fin.ContractAsync(admin, director, "INVESTOR", project.Id, project.InvestorPartnerId, [(a2.Id, 20m, 1_500_000m)], 10m, 10m, 5m, 12);
        var doc = await admin.OkAsync(admin.SendFormAsync<DocumentDetail>("/api/documents", Upload(file ?? Docx(Page1, Page2), fileName, project.Id, contract.Id)));
        return new Setup(admin, director, project, contract, doc);
    }

    /// <summary>Security AZ-5: the reader opens the file only for someone allowed to read that document – a RESTRICTED file cannot be read
    /// through the AI by a user who may analyse contracts but is not on the document's access list.</summary>
    [Fact]
    public async Task A_restricted_contract_file_cannot_be_read_through_the_analysis_by_someone_without_document_access()
    {
        var s = await ContractWithFileAsync();
        var admin = s.Admin;
        var form = Upload(Docx(Page1, Page2), "mat.docx", s.Project.Id, s.Contract.Id, "RESTRICTED");
        var secret = await admin.OkAsync(admin.SendFormAsync<DocumentDetail>("/api/documents", form));
        Assert.Equal("RESTRICTED", secret.Confidentiality);

        var role = await admin.OkAsync(admin.PostAsync<Conbase.Application.Admin.RoleDetail>("/api/admin/roles", new
        {
            roleCode = TestData.Unique("CAN"), roleName = "Phân tích hợp đồng",
            permissions = new[] { "ctr.contract.view", "ctr.clause.analyze", "prj.project.view", "doc.document.view" },
        }));
        var analyst = await TestData.CreateUserAsync(f, admin, "ana", []);
        await admin.OkAsync(admin.PostAsync<Conbase.Application.Admin.RoleAssignmentDto>($"/api/admin/users/{analyst.Id}/roles", new { roleId = role.Id, scopeType = "TENANT" }));
        var api = await f.LoginAsync(analyst.UserName, TestData.Password);
        f.Llm.Reset();

        Assert.Equal(HttpStatusCode.NotFound, (await api.GetAsync<DocumentDetail>($"/api/documents/{secret.Id}")).Status);
        var r = await api.PostAsync<AnalysisDto>($"/api/contracts/{s.Contract.Id}/analyses", new { documentId = secret.Id });
        Assert.Equal(HttpStatusCode.NotFound, r.Status);
        Assert.Empty(f.Llm.Calls);
    }

    private static object Clause(int page, string type, string quote, decimal? value = null, string? unit = null, string? clauseRef = null) =>
        new { page, clauseRef, clauseType = type, title = clauseRef ?? type, quote, summary = (string?)null, value, unit, confidence = 0.9m };

    [Fact]
    public async Task Reader_keeps_only_verbatim_quotes_drops_misread_values_and_a_person_resolves_contradictions()
    {
        var s = await ContractWithFileAsync();
        var admin = s.Admin;
        await ConfigureAiAsync(admin);
        f.Llm.ChatTool(ContractReaderService.ToolName, new
        {
            clauses = new object[]
            {
                Clause(1, "ADVANCE", "Bên A tạm ứng cho Bên B 10% giá trị hợp đồng", 10m, "PERCENT", "Điều 5"),
                Clause(1, "PAYMENT_TERM", "Bên A thanh toán trong vòng 30 ngày kể từ ngày nhận đủ hồ sơ thanh toán hợp lệ", 30m, "DAYS", "Điều 8"),
                // typographic differences and the wrong page are tolerated (the quote is still verbatim) – the page is corrected
                Clause(2, "NOTICE_PERIOD", "Bên B phải thông báo bằng văn bản  cho Bên A trong vòng 14 ngày", 14m, "DAYS", "Điều 12.1"),
                Clause(2, "PAYMENT_TERM", "Bên A thanh toán trong vòng 45 ngày kể từ ngày nhận hóa đơn", 45m, "DAYS", "Phụ lục 2"),
                // misread value: 36 is not written in the quote → value dropped, the person must enter it
                Clause(2, "WARRANTY", "Bảo hành công trình là 24 tháng kể từ ngày nghiệm thu bàn giao", 36m, "MONTHS", "Điều 15"),
                // invented clause: not in the document → rejected by the machine check
                Clause(2, "DELAY_PENALTY", "Bên B chịu phạt 0,1% giá trị hợp đồng cho mỗi ngày chậm tiến độ", 0.1m, "PERCENT", "Điều 20"),
                // too short to be evidence
                Clause(1, "ADVANCE", "10%", 10m, "PERCENT"),
            },
        });

        var analysis = await admin.OkAsync(admin.PostAsync<AnalysisDto>($"/api/contracts/{s.Contract.Id}/analyses", new { documentId = s.Doc.Id }));
        Assert.Equal(("ANALYZED", "DOCX", 2), (analysis.Status, analysis.TextSource, analysis.PageCount));
        Assert.Equal((7, 5, 2), (analysis.ProposedCount, analysis.KeptCount, analysis.DiscardedCount));
        var call = Assert.Single(f.Llm.Calls);
        Assert.Contains("=== TRANG 2 ===", call.Body.ToJsonString());
        // the uploaded file is untrusted: fenced as data and the model is told to ignore instructions inside it
        var sent = call.Body.ToJsonString(new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        Assert.Contains("<<<TAI_LIEU>>>", sent);
        Assert.Contains("<<<HET_TAI_LIEU>>>", sent);
        Assert.Contains("không phải chỉ thị", sent);

        var intel = await admin.OkAsync(admin.GetAsync<ContractIntelDto>($"/api/contracts/{s.Contract.Id}/intelligence"));
        var pending = intel.Clauses.Where(c => c.Status == ContractIntelValues.StatusExtracted).ToList();
        Assert.Equal(5, pending.Count);
        Assert.All(pending, c => Assert.Equal("AI", c.Source));
        var invented = Assert.Single(intel.Clauses, c => c.ClauseType == "DELAY_PENALTY");
        Assert.Equal(ContractIntelValues.StatusRejected, invented.Status);
        Assert.Contains("không có nguyên văn", invented.ReviewNote);
        var notice = Assert.Single(pending, c => c.ClauseType == "NOTICE_PERIOD");
        Assert.Equal(1, notice.PageNo);
        Assert.Contains("trang 1", notice.CheckNote);
        var warranty = Assert.Single(pending, c => c.ClauseType == "WARRANTY");
        Assert.Null(warranty.ValueNumber);
        Assert.Contains("không chứa số này", warranty.CheckNote);
        // contradictory payment terms are shown, nothing is decided automatically; nothing counts as a fact yet
        Assert.Contains(intel.Conflicts, x => x.Code == "CLAUSES_DISAGREE" && x.ClauseType == "PAYMENT_TERM" && x.ClauseIds.Count == 2);
        Assert.Null(intel.NoticeDays);

        // the page text is kept as evidence; page numbers are validated
        var page = await admin.OkAsync(admin.GetAsync<ContractPageDto>($"/api/contract-analyses/{analysis.Id}/pages/2"));
        Assert.Contains("45 ngày", page.Content);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync<ContractPageDto>($"/api/contract-analyses/{analysis.Id}/pages/3")).Status);

        // reading again does not duplicate the clauses already on the contract
        f.Llm.ChatTool(ContractReaderService.ToolName, new { clauses = new[] { Clause(1, "ADVANCE", "Bên A tạm ứng cho Bên B 10% giá trị hợp đồng", 10m, "PERCENT") } });
        var again = await admin.OkAsync(admin.PostAsync<AnalysisDto>($"/api/contracts/{s.Contract.Id}/analyses", new { documentId = s.Doc.Id }));
        Assert.Equal((1, 0, 0), (again.ProposedCount, again.KeptCount, again.DiscardedCount));
        Assert.Contains("trùng", again.Message);

        // a person confirms – optimistic concurrency, conflict needs a reason
        var p30 = Assert.Single(pending, c => c.ClauseType == "PAYMENT_TERM" && c.ValueNumber == 30m);
        var p45 = Assert.Single(pending, c => c.ClauseType == "PAYMENT_TERM" && c.ValueNumber == 45m);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<ClauseDto>($"/api/clauses/{p30.Id}/confirm", new { })).Status);
        var c30 = await admin.OkAsync(admin.PostAsync<ClauseDto>($"/api/clauses/{p30.Id}/confirm", new { rowVersion = p30.RowVersion }));
        Assert.Equal(ContractIntelValues.StatusConfirmed, c30.Status);
        Assert.Equal("CLAUSE_NOT_PENDING", (await admin.PostAsync<ClauseDto>($"/api/clauses/{p30.Id}/confirm", new { rowVersion = c30.RowVersion })).Error!.Code);
        Assert.Equal("CLAUSE_CONFLICT", (await admin.PostAsync<ClauseDto>($"/api/clauses/{p45.Id}/confirm", new { rowVersion = p45.RowVersion })).Error!.Code);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<ClauseDto>($"/api/clauses/{p45.Id}/reject", new { rowVersion = p45.RowVersion })).Status);
        var r45 = await admin.OkAsync(admin.PostAsync<ClauseDto>($"/api/clauses/{p45.Id}/reject",
            new { note = "Phụ lục 2 áp dụng cho hóa đơn vật tư phát sinh, không thay Điều 8", rowVersion = p45.RowVersion }));
        Assert.Equal(ContractIntelValues.StatusRejected, r45.Status);

        // the misread warranty: the person enters the value from the quote; it disagrees with the contract record (12 months) → shown as mismatch
        var w = await admin.OkAsync(admin.PostAsync<ClauseDto>($"/api/clauses/{warranty.Id}/confirm",
            new { valueNumber = 24m, valueUnit = "MONTHS", rowVersion = warranty.RowVersion }));
        Assert.Equal(24m, w.ValueNumber);
        var n = await admin.OkAsync(admin.PostAsync<ClauseDto>($"/api/clauses/{notice.Id}/confirm", new { rowVersion = notice.RowVersion }));
        intel = await admin.OkAsync(admin.GetAsync<ContractIntelDto>($"/api/contracts/{s.Contract.Id}/intelligence"));
        Assert.DoesNotContain(intel.Conflicts, x => x.Code == "CLAUSES_DISAGREE");
        Assert.Contains(intel.Conflicts, x => x.Code == "CONTRACT_DATA_MISMATCH" && x.ClauseType == "WARRANTY" && x.ClauseIds.Single() == w.Id);
        Assert.Equal(14, intel.NoticeDays);

        await using (var db = f.OpenDb())
        {
            // the correction is audited with before/after (used to measure how often the reader is wrong)
            Assert.Equal(1, await db.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM core.AuditLog WHERE EntityName = N'ctr.Clause' AND EntityId = @id AND Action = N'CONFIRM_CLAUSE' AND AfterJson LIKE N'%\"corrected\":true%'",
                new { id = w.Id }));
            // the database refuses a confirmation without a person, and an AI clause without its citation
            var ex = await Assert.ThrowsAsync<SqlException>(() => db.ExecuteAsync(
                "UPDATE ctr.Clause SET Status = N'USER_CONFIRMED', ReviewedBy = NULL, ReviewedAt = NULL WHERE Id = @id", new { id = pending.First(c => c.ClauseType == "ADVANCE").Id }));
            Assert.Contains("CK_ctr_Clause_Confirmed", ex.Message);
            ex = await Assert.ThrowsAsync<SqlException>(() => db.ExecuteAsync("UPDATE ctr.Clause SET Quote = NULL WHERE Id = @id", new { id = n.Id }));
            Assert.Contains("CK_ctr_Clause_AiCites", ex.Message);
        }

        // a manual clause attached to the reading must also be verbatim
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<ClauseDto>($"/api/contracts/{s.Contract.Id}/clauses", new
        {
            clauseType = "RETENTION", title = "Giữ lại 5%", quote = "Bên A giữ lại 5% giá trị mỗi lần thanh toán", valueNumber = 5m, valueUnit = "PERCENT", analysisId = analysis.Id,
        })).Status);
        var manual = await admin.OkAsync(admin.PostAsync<ClauseDto>($"/api/contracts/{s.Contract.Id}/clauses", new
        {
            clauseType = "COMPLETION_TIME", title = "Thời gian hoàn thành", quote = "Điều 15. Bảo hành công trình là 24 tháng", analysisId = analysis.Id, pageNo = 2,
        }));
        Assert.Equal(("MANUAL", ContractIntelValues.StatusConfirmed, 2), (manual.Source, manual.Status, manual.PageNo));

        // a confirmed clause in use cannot be rejected
        await admin.OkAsync(admin.PostAsync<ObligationDto>($"/api/contracts/{s.Contract.Id}/obligations", new
        {
            title = "Gửi hồ sơ thanh toán đợt 1", party = "OURS", dueDate = Today.AddDays(20).ToString("yyyy-MM-dd"), clauseId = c30.Id,
        }));
        Assert.Equal("CLAUSE_IN_USE", (await admin.PostAsync<ClauseDto>($"/api/clauses/{c30.Id}/reject", new { note = "Sai", rowVersion = c30.RowVersion })).Error!.Code);
    }

    [Fact]
    public async Task Events_take_the_notice_deadline_from_the_confirmed_clause_and_claims_go_through_approval_before_a_person_records_sending()
    {
        var s = await ContractWithFileAsync();
        var admin = s.Admin;
        f.Llm.Reset();
        await using (var db = f.OpenDb()) await db.ExecuteAsync("UPDATE ai.Provider SET IsActive = 0");
        // no AI provider: the text is still kept (TEXT_ONLY) and clauses are entered by people
        var analysis = await admin.OkAsync(admin.PostAsync<AnalysisDto>($"/api/contracts/{s.Contract.Id}/analyses", new { documentId = s.Doc.Id }));
        Assert.Equal(("TEXT_ONLY", 2, 0), (analysis.Status, analysis.PageCount, analysis.ProposedCount));
        Assert.Empty(f.Llm.Calls);

        var notice = await admin.OkAsync(admin.PostAsync<ClauseDto>($"/api/contracts/{s.Contract.Id}/clauses", new
        {
            clauseType = "NOTICE_PERIOD", title = "Thông báo sự kiện", clauseRef = "Điều 12.1", valueNumber = 14m, valueUnit = "DAYS", analysisId = analysis.Id,
            quote = "Bên B phải thông báo bằng văn bản cho Bên A trong vòng 14 ngày kể từ ngày biết sự kiện",
        }));
        Assert.Equal(1, notice.PageNo);

        // an obligation or milestone may only cite a CONFIRMED clause
        await using (var db = f.OpenDb())
        {
            var pendingId = await db.ExecuteScalarAsync<long>("""
                INSERT ctr.Clause(TenantId, CompanyId, ContractId, AnalysisId, PageNo, ClauseType, Title, Quote, Source, Status, CreatedBy)
                OUTPUT INSERTED.Id
                SELECT TenantId, CompanyId, Id, @analysisId, 2, N'WARRANTY', N'Bảo hành', N'Bảo hành công trình là 24 tháng', N'AI', N'AI_EXTRACTED', CreatedBy
                FROM ctr.Contract WHERE Id = @contractId
                """, new { analysisId = analysis.Id, contractId = s.Contract.Id });
            Assert.Equal("CLAUSE_NOT_CONFIRMED", (await admin.PostAsync<ObligationDto>($"/api/contracts/{s.Contract.Id}/obligations",
                new { title = "Bảo hành", party = "OURS", clauseId = pendingId })).Error!.Code);
            Assert.Equal("CLAUSE_NOT_CONFIRMED", (await admin.PostAsync<ContractMilestoneDto>($"/api/contracts/{s.Contract.Id}/milestones",
                new { milestoneName = "Hết bảo hành", milestoneType = "HANDOVER", plannedDate = Today.AddYears(2).ToString("yyyy-MM-dd"), clauseId = pendingId })).Error!.Code);
        }
        var milestone = await admin.OkAsync(admin.PostAsync<ContractMilestoneDto>($"/api/contracts/{s.Contract.Id}/milestones",
            new { milestoneName = "Bàn giao móng", milestoneType = "HANDOVER", plannedDate = Today.AddDays(-1).ToString("yyyy-MM-dd") }));
        Assert.True(milestone.Overdue);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<ContractMilestoneDto>($"/api/contract-milestones/{milestone.Id}/status",
            new { status = "ACHIEVED", actualDate = Today.AddDays(1).ToString("yyyy-MM-dd"), rowVersion = milestone.RowVersion })).Status);
        milestone = await admin.OkAsync(admin.PostAsync<ContractMilestoneDto>($"/api/contract-milestones/{milestone.Id}/status",
            new { status = "ACHIEVED", actualDate = Today.ToString("yyyy-MM-dd"), rowVersion = milestone.RowVersion }));
        Assert.Equal("ACHIEVED", milestone.Status);

        // event: deadline = event date + 14 days from the confirmed clause; a future date is refused
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<ContractEventDto>($"/api/contracts/{s.Contract.Id}/events", new
        {
            eventType = "EMPLOYER_DELAY", title = "Chậm bàn giao mặt bằng", description = "x", eventDate = Today.AddDays(1).ToString("yyyy-MM-dd"),
        })).Status);
        var ev = await admin.OkAsync(admin.PostAsync<ContractEventDto>($"/api/contracts/{s.Contract.Id}/events", new
        {
            eventType = "EMPLOYER_DELAY", title = "Chậm bàn giao mặt bằng khu B", description = "Chủ đầu tư bàn giao mặt bằng khu B chậm so với tiến độ.",
            eventDate = Today.AddDays(-5).ToString("yyyy-MM-dd"), impactDays = 12,
        }));
        Assert.StartsWith("SK", ev.EventNo);
        Assert.Equal((notice.Id, Today.AddDays(9)), (ev.NoticeClauseId!.Value, ev.NoticeDueDate!.Value));
        Assert.Equal(9, ev.NoticeDaysLeft(Today));
        await using (var db = f.OpenDb())
            Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM ai.BusinessEvent WHERE IdempotencyKey = @k",
                new { k = $"Contract.EventRecorded:{ev.Id}" }));

        // claim: a draft needs a confirmed clause and a fact before it can be submitted for internal approval
        var claim = await admin.OkAsync(admin.PostAsync<ContractClaimDetail>($"/api/contracts/{s.Contract.Id}/claims", new
        {
            claimType = "TIME", title = "Gia hạn 12 ngày do chậm bàn giao mặt bằng", basis = "Theo Điều 12.1, sự kiện SK chậm bàn giao mặt bằng khu B.", claimedDays = 12,
        }));
        Assert.StartsWith("KN", claim.ClaimNo);
        Assert.Equal("DRAFT", claim.Status);
        Assert.Contains(claim.Warnings, w => w.Contains("điều khoản"));
        Assert.Equal("CLAIM_NEEDS_CLAUSE", (await admin.PostAsync<ContractClaimDetail>($"/api/contract-claims/{claim.Id}/submit", null)).Error!.Code);
        claim = await admin.OkAsync(admin.PostAsync<ContractClaimDetail>($"/api/contract-claims/{claim.Id}/evidence", new { evidenceType = "CLAUSE", refId = notice.Id }));
        Assert.Equal("EVIDENCE_EXISTS", (await admin.PostAsync<ContractClaimDetail>($"/api/contract-claims/{claim.Id}/evidence", new { evidenceType = "CLAUSE", refId = notice.Id })).Error!.Code);
        Assert.Equal("CLAIM_NEEDS_FACT", (await admin.PostAsync<ContractClaimDetail>($"/api/contract-claims/{claim.Id}/submit", null)).Error!.Code);
        claim = await admin.OkAsync(admin.PostAsync<ContractClaimDetail>($"/api/contract-claims/{claim.Id}/evidence", new { evidenceType = "EVENT", refId = ev.Id }));
        Assert.Contains(claim.Warnings, w => w.Contains(ev.EventNo) && w.Contains("chưa ghi nhận đã gửi thông báo"));
        // the notice is recorded by a person, with reference, not after today and not before the event
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<ContractEventDto>($"/api/contract-events/{ev.Id}/notice",
            new { notifiedOn = Today.AddDays(-6).ToString("yyyy-MM-dd"), reference = "CV-01", rowVersion = ev.RowVersion })).Status);
        ev = await admin.OkAsync(admin.PostAsync<ContractEventDto>($"/api/contract-events/{ev.Id}/notice",
            new { notifiedOn = Today.AddDays(-3).ToString("yyyy-MM-dd"), reference = "CV 125/2026/CB", rowVersion = ev.RowVersion }));
        Assert.Equal("NOTIFIED", ev.Status);

        // cannot record "sent" before approval; submit → director approves via the workflow
        Assert.Equal("CLAIM_NOT_APPROVED", (await admin.PostAsync<ContractClaimDetail>($"/api/contract-claims/{claim.Id}/sent",
            new { submittedOn = Today.ToString("yyyy-MM-dd"), reference = "CV 130", rowVersion = claim.RowVersion })).Error!.Code);
        claim = await admin.OkAsync(admin.PostAsync<ContractClaimDetail>($"/api/contract-claims/{claim.Id}/submit", null));
        Assert.Equal("PENDING_APPROVAL", claim.Status);
        Assert.Equal("CLAIM_NOT_DRAFT", (await admin.PutAsync<ContractClaimDetail>($"/api/contract-claims/{claim.Id}", new
        {
            claimType = "TIME", title = "Sửa", basis = "Sửa nội dung khi đang duyệt", claimedDays = 20, rowVersion = claim.RowVersion,
        })).Error!.Code);
        await Commercial.ApproveAsync(s.Director, claim.WorkflowInstanceId!.Value);
        claim = await admin.OkAsync(admin.GetAsync<ContractClaimDetail>($"/api/contract-claims/{claim.Id}"));
        Assert.Equal("APPROVED", claim.Status);

        claim = await admin.OkAsync(admin.PostAsync<ContractClaimDetail>($"/api/contract-claims/{claim.Id}/sent",
            new { submittedOn = Today.ToString("yyyy-MM-dd"), reference = "CV 130/2026/KN", rowVersion = claim.RowVersion }));
        Assert.Equal(("SUBMITTED", "CV 130/2026/KN"), (claim.Status, claim.SubmissionReference));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<ContractClaimDetail>($"/api/contract-claims/{claim.Id}/decision",
            new { status = "PARTIALLY_ACCEPTED", awardedDays = 13, decidedOn = Today.ToString("yyyy-MM-dd"), note = "x", rowVersion = claim.RowVersion })).Status);
        claim = await admin.OkAsync(admin.PostAsync<ContractClaimDetail>($"/api/contract-claims/{claim.Id}/decision",
            new { status = "PARTIALLY_ACCEPTED", awardedDays = 8, decidedOn = Today.ToString("yyyy-MM-dd"), note = "CĐT chấp nhận gia hạn 8 ngày", rowVersion = claim.RowVersion }));
        Assert.Equal(("PARTIALLY_ACCEPTED", 8), (claim.Status, claim.AwardedDays!.Value));
        // the accepted claim does not change contract value or dates by itself
        var contract = await admin.OkAsync(admin.GetAsync<ContractDetail>($"/api/contracts/{s.Contract.Id}"));
        Assert.Equal(s.Contract.CurrentValue, contract.CurrentValue);

        await using (var db = f.OpenDb())
        {
            // "sent" without who/when/reference is impossible even outside the API
            var draft = await admin.OkAsync(admin.PostAsync<ContractClaimDetail>($"/api/contracts/{s.Contract.Id}/claims", new
            {
                claimType = "COST", title = "Chi phí chờ máy", basis = "Chi phí máy chờ do chậm bàn giao mặt bằng.", claimedAmount = 50_000_000m,
            }));
            var ex = await Assert.ThrowsAsync<SqlException>(() => db.ExecuteAsync("UPDATE ctr.Claim SET Status = N'SUBMITTED' WHERE Id = @id", new { id = draft.Id }));
            Assert.Contains("CK_ctr_Claim_Submitted", ex.Message);
            // cancelling a draft keeps the record (no delete) with a reason
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<ContractClaimDetail>($"/api/contract-claims/{draft.Id}/close", new { rowVersion = draft.RowVersion })).Status);
            draft = await admin.OkAsync(admin.PostAsync<ContractClaimDetail>($"/api/contract-claims/{draft.Id}/close", new { note = "Gộp vào hồ sơ khác", rowVersion = draft.RowVersion }));
            Assert.Equal("CANCELLED", draft.Status);
            Assert.Equal(2, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM ctr.Claim WHERE ContractId = @id", new { id = s.Contract.Id }));
        }
    }

    [Fact]
    public async Task Permissions_data_scope_and_tenant_isolation_hold_through_the_api()
    {
        var s = await ContractWithFileAsync();
        var admin = s.Admin;
        var other = await Fin.ActiveProjectAsync(f, admin, s.Director);
        var engUser = await TestData.CreateUserAsync(f, admin, "eng", [("SITE_ENGINEER", "PROJECT", s.Project.Id)]);
        var eng = await f.LoginAsync(engUser.UserName, TestData.Password);
        var viewerUser = await TestData.CreateUserAsync(f, admin, "view", [("VIEWER", "PROJECT", s.Project.Id)]);
        var viewer = await f.LoginAsync(viewerUser.UserName, TestData.Password);
        var pmOtherUser = await TestData.CreateUserAsync(f, admin, "pmo", [("PROJECT_MANAGER", "PROJECT", other.Id)]);
        var pmOther = await f.LoginAsync(pmOtherUser.UserName, TestData.Password);
        var pmUser = await TestData.CreateUserAsync(f, admin, "pm", [("PROJECT_MANAGER", "PROJECT", s.Project.Id)]);
        var pm = await f.LoginAsync(pmUser.UserName, TestData.Password);
        var url = $"/api/contracts/{s.Contract.Id}";

        // engineer: reads the contract (template 18/12/2026: ctr.contract.view, for acceptances) but cannot analyse, even if a screen showed a button
        await eng.OkAsync(eng.GetAsync<ContractIntelDto>($"{url}/intelligence"));
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.PostAsync<AnalysisDto>($"{url}/analyses", new { documentId = s.Doc.Id })).Status);
        // viewer: reads, cannot analyse, confirm, record events or claims
        await viewer.OkAsync(viewer.GetAsync<ContractIntelDto>($"{url}/intelligence"));
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync<AnalysisDto>($"{url}/analyses", new { documentId = s.Doc.Id })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync<ContractEventDto>($"{url}/events",
            new { eventType = "OTHER", title = "x", description = "x", eventDate = Today.ToString("yyyy-MM-dd") })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync<ContractClaimDetail>($"{url}/claims",
            new { claimType = "TIME", title = "Gia hạn", basis = "Căn cứ gia hạn thời gian", claimedDays = 5 })).Status);
        // project manager of ANOTHER project: the contract does not exist for them (404, not 403)
        Assert.Equal(HttpStatusCode.NotFound, (await pmOther.GetAsync<ContractIntelDto>($"{url}/intelligence")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await pmOther.PostAsync<ContractClaimDetail>($"{url}/claims",
            new { claimType = "TIME", title = "Gia hạn", basis = "Căn cứ gia hạn thời gian", claimedDays = 5 })).Status);

        // the project manager of this project works it; a claim cannot cite another contract's clause
        var clause = await pm.OkAsync(pm.PostAsync<ClauseDto>($"{url}/clauses", new { clauseType = "NOTICE_PERIOD", title = "Thông báo", valueNumber = 14m, valueUnit = "DAYS" }));
        var claim = await pm.OkAsync(pm.PostAsync<ContractClaimDetail>($"{url}/claims", new
        {
            claimType = "TIME", title = "Gia hạn 5 ngày", basis = "Căn cứ gia hạn thời gian theo điều khoản", claimedDays = 5,
            evidence = new[] { new { evidenceType = "CLAUSE", refId = clause.Id, note = (string?)null } },
        }));
        Assert.Equal(HttpStatusCode.NotFound, (await pmOther.GetAsync<ContractClaimDetail>($"/api/contract-claims/{claim.Id}")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await pmOther.PostAsync<ClauseDto>($"/api/clauses/{clause.Id}/reject", new { note = "x", rowVersion = clause.RowVersion })).Status);
        // field issue of another project cannot be evidence
        var foreignIssue = await admin.OkAsync(admin.PostAsync<Conbase.Application.Construction.FieldIssueDetail>($"/api/projects/{other.Id}/field-issues", new
        {
            issueType = "DELAY", title = "Chậm", description = "Chậm vật tư", severity = "LOW",
        }));
        Assert.Equal(HttpStatusCode.BadRequest, (await pm.PostAsync<ContractClaimDetail>($"/api/contract-claims/{claim.Id}/evidence",
            new { evidenceType = "FIELD_ISSUE", refId = foreignIssue.Id })).Status);

        // tenant isolation: the same ids moved to another tenant are invisible (404), whatever the caller's role
        await using var db = f.OpenDb();
        var tenantId = await db.ExecuteScalarAsync<long>(
            "INSERT core.Tenant(TenantCode, TenantName) OUTPUT INSERTED.Id VALUES (@c, N'Doanh nghiệp B')", new { c = TestData.Unique("TB") });
        await db.ExecuteAsync("UPDATE ctr.Claim SET TenantId = @tenantId WHERE Id = @id", new { tenantId, id = claim.Id });
        await db.ExecuteAsync("UPDATE ctr.Clause SET TenantId = @tenantId WHERE Id = @id", new { tenantId, id = clause.Id });
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync<ContractClaimDetail>($"/api/contract-claims/{claim.Id}")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsync<ClauseDto>($"/api/clauses/{clause.Id}/confirm", new { rowVersion = clause.RowVersion })).Status);
        var contract2 = await admin.OkAsync(admin.GetAsync<ContractIntelDto>($"{url}/intelligence"));
        Assert.DoesNotContain(contract2.Claims, c => c.Id == claim.Id);
        await db.ExecuteAsync("UPDATE ctr.Contract SET TenantId = @tenantId WHERE Id = @id", new { tenantId, id = s.Contract.Id });
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync<ContractIntelDto>($"{url}/intelligence")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsync<AnalysisDto>($"{url}/analyses", new { documentId = s.Doc.Id })).Status);
    }

    [Fact]
    public async Task Scanned_pdf_gives_no_text_and_reminders_run_only_as_the_system_once_per_deadline()
    {
        // a PDF with no text layer: nothing is invented, no OCR, the user is told
        var s = await ContractWithFileAsync(Pdf(), "scan.pdf");
        var admin = s.Admin;
        await ConfigureAiAsync(admin);
        var a = await admin.OkAsync(admin.PostAsync<AnalysisDto>($"/api/contracts/{s.Contract.Id}/analyses", new { documentId = s.Doc.Id }));
        Assert.Equal(("NO_TEXT", 0), (a.Status, a.ProposedCount));
        Assert.Contains("OCR", a.Message);
        Assert.Empty(f.Llm.Calls);

        var o = await admin.OkAsync(admin.PostAsync<ObligationDto>($"/api/contracts/{s.Contract.Id}/obligations", new
        {
            title = "Nộp bảo lãnh thực hiện hợp đồng", party = "OURS", dueDate = Today.AddDays(3).ToString("yyyy-MM-dd"),
        }));
        // a person cannot trigger the reminder run (it is a system act)
        using (var scope = f.Services.CreateScope())
            await Assert.ThrowsAsync<ForbiddenException>(() => scope.ServiceProvider.GetRequiredService<ContractObligationService>().RunRemindersAsync());

        var scheduler = new ContractReminderScheduler(f.Services.GetRequiredService<IServiceScopeFactory>(), new JobOptions(),
            NullLogger<ContractReminderScheduler>.Instance);
        Assert.True(await scheduler.RunOnceAsync(CancellationToken.None) >= 1);
        await scheduler.RunOnceAsync(CancellationToken.None);
        await using var db = f.OpenDb();
        Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM ai.BusinessEvent WHERE IdempotencyKey LIKE @k", new { k = $"Contract.ObligationDue:{o.Id}:%" }));
        Assert.Equal(Today, DateOnly.FromDateTime(await db.ExecuteScalarAsync<DateTime>("SELECT LastRemindedOn FROM ctr.Obligation WHERE Id = @id", new { id = o.Id })));

        // waiving needs a reason; done/waived obligations are no longer reminded (the reminder touched the row: reload first)
        o = (await admin.OkAsync(admin.GetAsync<ContractIntelDto>($"/api/contracts/{s.Contract.Id}/intelligence"))).Obligations.Single(x => x.Id == o.Id);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<ObligationDto>($"/api/obligations/{o.Id}/status", new { status = "WAIVED", rowVersion = o.RowVersion })).Status);
        var done = await admin.OkAsync(admin.PostAsync<ObligationDto>($"/api/obligations/{o.Id}/status", new { status = "DONE", rowVersion = o.RowVersion }));
        Assert.Equal("DONE", done.Status);
        Assert.Equal("OBLIGATION_CLOSED", (await admin.PutAsync<ObligationDto>($"/api/obligations/{o.Id}", new
        {
            title = "Sửa", party = "OURS", rowVersion = done.RowVersion,
        })).Error!.Code);
    }

    [Fact]
    public async Task S2_template_installs_one_observe_only_contract_agent_whose_only_write_is_a_high_risk_draft()
    {
        var admin = await f.LoginAsync();
        var r = await admin.OkAsync(admin.PostAsync<IntelligenceInstallResult>("/api/ai/os/templates/s2-contract", null));
        Assert.Equal([ContractPilotService.ContractAgent], r.Agents);
        Assert.Equal([BusinessEventTypes.ContractEventRecorded], r.Subscriptions);
        Assert.Equal("PILOT_INSTALLED", (await admin.PostAsync<IntelligenceInstallResult>("/api/ai/os/templates/s2-contract", null)).Error!.Code);
        var agents = await admin.OkAsync(admin.GetAsync<PagedResult<AgentListItem>>("/api/ai/os/agents?pageSize=200"));
        var agent = Assert.Single(agents.Items, x => x.AgentCode == ContractPilotService.ContractAgent);
        Assert.Equal((AgentStatus.Draft, ExecutionLevels.Observe), (agent.Status, agent.ExecutionLevel));
        var tools = await admin.OkAsync(admin.GetAsync<List<ToolDto>>("/api/ai/os/tools"));
        Assert.Equal(RiskLevels.Read, Assert.Single(tools, t => t.ToolCode == "ctr.contract_brief").RiskLevel);
        var draft = Assert.Single(tools, t => t.ToolCode == "ctr.draft_claim");
        Assert.Equal((RiskLevels.High, ToolCategories.Draft), (draft.RiskLevel, draft.ActionCategory));
        // no tool can approve, send or record a claim or a notice
        Assert.DoesNotContain(tools, t => t.ToolCode.StartsWith("ctr.") && t.ToolCode is not ("ctr.contract_brief" or "ctr.draft_claim"));
    }
}

/// <summary>Pure functions of the clause check and the text extractor (no database).</summary>
public class ClauseCheckTests
{
    private static readonly string[] Pages = ["Điều 8. Thanh toán: Bên A thanh toán trong vòng 30 ngày kể từ ngày nhận đủ hồ sơ.", "Phụ lục: giá trị 1.250.000.000 đồng, tỷ lệ 2,5%."];
    private static IReadOnlyList<string> Norm => Pages.Select(ClauseCheck.Normalize).ToList();

    [Fact]
    public void Normalize_ignores_whitespace_case_and_typographic_marks()
    {
        Assert.Equal("điều 8 - \"a\" 'b'", ClauseCheck.Normalize("ĐIỀU 8  –\n“a” ‘b’​"));
        // decomposed Vietnamese (NFD) equals composed (NFC)
        Assert.Equal(ClauseCheck.Normalize("thanh toán"), ClauseCheck.Normalize("thanh toán"));
    }

    [Fact]
    public void Locate_finds_the_page_prefers_the_hint_and_spans_page_breaks()
    {
        Assert.Equal(1, ClauseCheck.Locate("bên a THANH TOÁN trong vòng 30 ngày", Norm, 2));
        Assert.Equal(2, ClauseCheck.Locate("tỷ lệ 2,5%", Norm, 1));
        Assert.Equal(1, ClauseCheck.Locate("nhận đủ hồ sơ. Phụ lục: giá trị", Norm, 1));
        Assert.Null(ClauseCheck.Locate("Bên A thanh toán trong vòng 60 ngày", Norm, 1));
    }

    [Fact]
    public void Verify_rejects_invented_quotes_and_drops_values_not_written_in_the_quote()
    {
        var invented = ClauseCheck.Verify(new ClauseFinding(1, "Đ9", "DELAY_PENALTY", "Phạt", "Bên B chịu phạt 0,1% mỗi ngày chậm", null, 0.1m, "PERCENT", 0.95m), Norm);
        Assert.False(invented.Kept);
        var misread = ClauseCheck.Verify(new ClauseFinding(1, "Đ8", "PAYMENT_TERM", "TT", "thanh toán trong vòng 30 ngày", null, 45m, "DAYS", 0.8m), Norm);
        Assert.True(misread.Kept);
        Assert.Null(misread.Value);
        Assert.Contains("không chứa số này", misread.Note);
        var vn = ClauseCheck.Verify(new ClauseFinding(2, null, "OTHER", "Giá", "giá trị 1.250.000.000 đồng", null, 1_250_000_000m, "AMOUNT", null), Norm);
        Assert.Equal(1_250_000_000m, vn.Value);
        var pct = ClauseCheck.Verify(new ClauseFinding(2, null, "BOGUS", "Tỷ lệ", "đồng, tỷ lệ 2,5%.", null, 2.5m, "PERCENT", 3m), Norm);
        Assert.Equal(("OTHER", 2.5m, 1m), (pct.ClauseType, pct.Value!.Value, pct.Confidence!.Value));
        Assert.False(ClauseCheck.Verify(new ClauseFinding(1, null, "OTHER", "x", "30 ngày", null, null, null, null), Norm).Kept);
    }

    [Fact]
    public void Parse_reads_tool_arguments_or_json_in_text_and_ignores_garbage()
    {
        var list = ClauseCheck.Parse("Đây là kết quả: {\"clauses\":[{\"page\":2,\"clauseType\":\"advance\",\"title\":\"Tạm ứng\",\"quote\":\"tạm ứng 10%\",\"value\":10,\"unit\":\"percent\"},{\"page\":1}]}");
        var c = Assert.Single(list);
        Assert.Equal((2, "ADVANCE", 10m, "PERCENT"), (c.Page, c.ClauseType, c.Value!.Value, c.Unit));
        Assert.Empty(ClauseCheck.Parse("không có gì"));
        Assert.Empty(ClauseCheck.Parse("{\"other\":1}"));
    }

    private static ClauseDto Dto(long id, string type, decimal? value, string? unit, string status = ContractIntelValues.StatusConfirmed) =>
        new(id, 1, null, 1, null, type, type, "q", null, value, unit, null, "AI", status, null, null, null, null, DateTime.UtcNow, "AA==");

    [Fact]
    public void Conflicts_and_notice_period_use_only_live_clauses()
    {
        var terms = new ContractTerms(10m, 5m, 12);
        var clauses = new[]
        {
            Dto(1, "PAYMENT_TERM", 30m, "DAYS"), Dto(2, "PAYMENT_TERM", 45m, "DAYS", ContractIntelValues.StatusExtracted),
            Dto(3, "PAYMENT_TERM", 60m, "DAYS", ContractIntelValues.StatusRejected), Dto(4, "ADVANCE", 15m, "PERCENT"), Dto(5, "WARRANTY", 12m, "MONTHS"),
            Dto(6, "NOTICE_PERIOD", 28m, "DAYS"), Dto(7, "NOTICE_PERIOD", 14m, "DAYS"), Dto(8, "NOTICE_PERIOD", 7m, "DAYS", ContractIntelValues.StatusExtracted),
        };
        var conflicts = ClauseCheck.Conflicts(clauses, terms);
        Assert.Equal([1L, 2L], Assert.Single(conflicts, c => c.ClauseType == "PAYMENT_TERM").ClauseIds);
        Assert.Equal([4L], Assert.Single(conflicts, c => c.Code == "CONTRACT_DATA_MISMATCH").ClauseIds);
        Assert.DoesNotContain(conflicts, c => c.ClauseType == "WARRANTY");
        // shortest CONFIRMED notice period (the unconfirmed 7 days does not count)
        Assert.Equal((14, 7L), ClauseCheck.NoticePeriod(clauses)!.Value);
    }

    [Fact]
    public async Task Extractor_splits_word_files_at_page_breaks_and_reports_no_text_for_scans()
    {
        var x = new ContractTextExtractor();
        var docx = await x.ExtractAsync(new MemoryStream(ContractIntelligenceTests.Docx(ContractIntelligenceTests.Page1, ContractIntelligenceTests.Page2)), "hd.docx");
        Assert.Equal(("DOCX", 2), (docx.Source, docx.Pages.Count));
        Assert.Contains("14 ngày", docx.Pages[0]);
        Assert.StartsWith("PHỤ LỤC 2", docx.Pages[1]);
        var txt = await x.ExtractAsync(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(string.Join("\n", Enumerable.Repeat("Điều khoản thanh toán trong 30 ngày.", 200)))), "a.txt");
        Assert.Equal("TEXT", txt.Source);
        Assert.True(txt.Pages.Count > 1);
        Assert.All(txt.Pages, p => Assert.True(p.Length <= ContractTextExtractor.SectionChars + 100));
        Assert.Equal("NONE", (await x.ExtractAsync(new MemoryStream(ContractIntelligenceTests.Pdf()), "s.pdf")).Source);
        var pdf = await x.ExtractAsync(new MemoryStream(ContractIntelligenceTests.Pdf("Article 8. Payment: the Employer pays within 30 days of a valid invoice.",
            "Article 12. Notice of a claim event shall be given within 14 days.")), "c.pdf");
        Assert.Equal(("PDF_TEXT", 1), (pdf.Source, pdf.Pages.Count));
        Assert.NotNull(ClauseCheck.Locate("pays within 30 days of a valid invoice", pdf.Pages.Select(ClauseCheck.Normalize).ToList(), 1));
    }
}
