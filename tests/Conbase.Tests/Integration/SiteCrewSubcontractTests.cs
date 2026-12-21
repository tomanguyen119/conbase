using System.Net;
using Conbase.Application.Construction;
using Conbase.Application.Estimates;
using Conbase.Application.Finance;
using Conbase.Application.Projects;
using Conbase.Application.Work;
using TaskListItem = Conbase.Application.Workflow.TaskListItem;
using Conbase.Application.Workflow;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Dapper;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// Đợt 6 – D6-04 (BAD-030 phương án A, thiết kế 06_PROJECT_RESOURCES §3.1–3.3).
/// §3.1 (BAD-P28): báo cáo khối lượng ghi hợp đồng thầu phụ; nghiệm thu thầu phụ đối chiếu khối lượng đã xác nhận của chính hợp đồng đó theo chính
///      sách công ty acceptance.quantityCap NONE / WARN (mặc định) / BLOCK, chụp lúc lập biên bản (biên bản cũ không đổi). Quy tắc BAD-002 vẫn chạy.
/// §3.2: lệnh giao việc = công việc dự án loại WORK_ORDER (BOQ + khối lượng giao + thầu phụ hoặc tổ đội).
/// §3.3: tổ đội, ca, chấm công duyệt qua wf; nhật ký lấy nhân lực từ chấm công; chi phí khoán (mặc định tắt) chỉ khi duyệt và có đơn giá,
///      không tính người có HĐ lao động (HrOnline), qua cùng cổng WBS_SETTLED.
/// Kịch bản #6 (business-test-cases.md): thầu phụ – giao việc → khối lượng → nghiệm thu không vượt.
/// </summary>
[Collection("api")]
public class SiteCrewSubcontractTests(ConbaseFactory f)
{
    // ---------------------------------------------------------------------------------------------------------------- helpers

    private sealed record Setup(ApiClient Admin, ApiClient Director, ProjectDetail Project, long A1, long A2, long ManDay, long SubPartnerId);

    /// <summary>Active project + approved BOQ: A.1 bê tông 100 m³, A.2 bê tông lót 20 m³, N.1 nhân công khoán 500 công (unit CONG).</summary>
    private async Task<Setup> SetupAsync(string subName)
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var uoms = (await Commercial.CatalogAsync(admin)).Uoms;
        var m3 = uoms.Single(u => u.UomCode == "M3");
        var cong = uoms.Single(u => u.UomCode == "CONG");
        var boq = await admin.OkAsync(admin.PostAsync<BoqDetail>("/api/boqs", new { boqName = "BOQ hợp đồng", boqType = "CONTRACT", projectId = project.Id, currencyCode = "VND" }));
        boq = await admin.OkAsync(admin.PostAsync<BoqDetail>($"/api/boqs/{boq.Id}/items", new { itemNo = "A", itemType = "SECTION", description = "Phần móng", quantity = 0m, unitPrice = 0m, sortOrder = 1 }));
        var section = boq.Items.Single();
        foreach (var (no, desc, uom, qty, price, sort) in new[]
                 {
                     ("A.1", "Bê tông móng M300", m3.Id, 100m, 2_000_000m, 2), ("A.2", "Bê tông lót M100", m3.Id, 20m, 1_200_000m, 3),
                     ("N.1", "Nhân công khoán", cong.Id, 500m, 450_000m, 4),
                 })
            boq = await admin.OkAsync(admin.PostAsync<BoqDetail>($"/api/boqs/{boq.Id}/items", new
            {
                parentItemId = section.Id, itemNo = no, itemType = "WORK", description = desc, uomId = uom, quantity = qty, unitPrice = price, sortOrder = sort,
            }));
        boq = await EstimateReview.ApproveBoqAsync(admin, director, boq.Id);
        var (sub, _) = await Commercial.SupplierAsync(f, admin, subName, "SUBCONTRACTOR");
        return new Setup(admin, director, project, boq.Items.Single(i => i.ItemNo == "A.1").Id, boq.Items.Single(i => i.ItemNo == "A.2").Id,
            boq.Items.Single(i => i.ItemNo == "N.1").Id, sub.PartnerId);
    }

    private static Task<SitePolicyDto> PolicyAsync(ApiClient admin, string? cap = null, bool? crewCost = null) =>
        admin.OkAsync(admin.PutAsync<SitePolicyDto>("/api/site-policy", new { quantityCap = cap, crewLaborCostEnabled = crewCost }));

    /// <summary>Back to the defaults (no company row) so the other tests of the collection run with WARN / costing off.</summary>
    private async Task ResetPolicyAsync()
    {
        await using var db = f.OpenDb();
        await db.ExecuteAsync("DELETE FROM core.Setting WHERE SettingKey IN (N'acceptance.quantityCap', N'site.crewLaborCost.enabled')");
    }

    private static async Task<long> WbsAsync(ApiClient api, long projectId, string code) =>
        (await api.OkAsync(api.PostAsync<ProjectProgress>($"/api/projects/{projectId}/wbs", new { parentId = (long?)null, wbsCode = code, wbsName = "Hạng mục " + code, weight = 1m })))
        .Items.Single(i => i.WbsCode == code).Id;

    /// <summary>Site quantity verified directly in the database (the report / verify flow is exercised in the scenario test).</summary>
    private async Task VerifiedAsync(long projectId, long boqItemId, decimal qty, long? contractId)
    {
        await using var db = f.OpenDb();
        await db.ExecuteAsync("""
            DECLARE @u bigint = (SELECT TOP 1 Id FROM core.AppUser ORDER BY Id);
            INSERT ops.ProgressEntry(TenantId, CompanyId, ProjectId, BoqItemId, EntryDate, Quantity, ReportedBy, VerifiedBy, Status, ContractId)
            SELECT p.TenantId, p.CompanyId, p.Id, @boqItemId, CAST(SYSUTCDATETIME() AS date), @qty, @u, @u, N'VERIFIED', @contractId
            FROM prj.Project p WHERE p.Id = @projectId
            """, new { projectId, boqItemId, qty, contractId });
    }

    private static object SubAcceptance(long projectId, long contractId, long boqItemId, decimal qty) => new
    {
        acceptanceType = "SUBCONTRACTOR", projectId, contractId, lines = new[] { new { boqItemId, quantity = qty, note = (string?)null } },
    };

    private static async Task<ApiClient.Result<InstanceDetail>> ActAsync(ApiClient approver, long instanceId)
    {
        var tasks = await approver.OkAsync(approver.GetAsync<PagedResult<TaskListItem>>("/api/workflow/tasks?pageSize=200"));
        var task = Assert.Single(tasks.Items, t => t.InstanceId == instanceId);
        return await approver.PostAsync<InstanceDetail>($"/api/workflow/tasks/{task.TaskId}/act", new { action = "APPROVE", comment = "Đồng ý" });
    }

    private async Task<(decimal Amount, long? Wbs)> CrewLedgerAsync(long attendanceId)
    {
        await using var db = f.OpenDb();
        var rows = (await db.QueryAsync<(decimal Amount, long? WbsItemId)>(
            "SELECT Amount, WbsItemId FROM fin.ProjectLedger WHERE SourceType = N'CREW_LABOR' AND SourceId = @attendanceId", new { attendanceId })).ToList();
        return (rows.Sum(r => r.Amount), rows.Select(r => r.WbsItemId).FirstOrDefault());
    }

    private static async Task<CrewAttendanceDetail> AttendanceAsync(ApiClient api, long projectId, long crewId, long? shiftId, long? wbsItemId, DateOnly date,
        params (long MemberId, decimal ManDays)[] lines) =>
        await api.OkAsync(api.PostAsync<CrewAttendanceDetail>($"/api/projects/{projectId}/crew-attendance", new
        {
            crewId, shiftId, wbsItemId, workDate = date.ToString("yyyy-MM-dd"), note = "Chấm công",
            lines = lines.Select(l => new { memberId = l.MemberId, manDays = l.ManDays, note = (string?)null }).ToArray(),
        }));

    private static async Task<CrewAttendanceDetail> ApprovedAsync(ApiClient api, ApiClient director, CrewAttendanceDetail a)
    {
        a = await api.OkAsync(api.PostAsync<CrewAttendanceDetail>($"/api/crew-attendance/{a.Id}/submit", null));
        Assert.Equal("PENDING_APPROVAL", a.Status);
        await Commercial.ApproveAsync(director, a.WorkflowInstanceId!.Value);
        return await api.OkAsync(api.GetAsync<CrewAttendanceDetail>($"/api/crew-attendance/{a.Id}"));
    }

    private static DateOnly Day(int daysAgo) => DateOnly.FromDateTime(DateTime.Today).AddDays(-daysAgo);

    // ---------------------------------------------------------------------------------------------------------------- §3.1 + §3.2: scenario #6

    [Fact]
    public async Task Scenario6_work_order_then_quantity_by_subcontract_then_acceptance_not_exceeding_the_contract_site_quantity()
    {
        var s = await SetupAsync("Thầu phụ kịch bản 6");
        var (admin, director, project) = (s.Admin, s.Director, s.Project);
        try
        {
            Assert.Equal("BLOCK", (await PolicyAsync(admin, "BLOCK")).QuantityCap);
            var contract = await Fin.ContractAsync(admin, director, "SUBCONTRACT", project.Id, s.SubPartnerId, [(s.A1, 60m, 1_500_000m)], 8m, 0m, 0m);
            var main = await Fin.ContractAsync(admin, director, "INVESTOR", project.Id, project.InvestorPartnerId, [(s.A1, 100m, 2_000_000m)], 8m, 0m, 0m);

            // 1. work order: 50 m³ of A.1 to the subcontract (a project task of type WORK_ORDER); the contract line holds 60 m³ only
            var wo = await admin.OkAsync(admin.PostAsync<WorkOrderItem>("/api/work/work-orders", new
            {
                projectId = project.Id, boqItemId = s.A1, assignedQuantity = 50m, contractId = contract.Id, dueDate = Day(-10).ToString("yyyy-MM-dd"),
            }));
            Assert.Equal((50m, contract.Id, (long?)null, 0m, 0m), (wo.AssignedQuantity, wo.ContractId!.Value, wo.CrewId, wo.Verified!.Value, wo.Accepted!.Value));
            var task = await admin.OkAsync(admin.GetAsync<Conbase.Application.Work.TaskDetail>($"/api/work/tasks/{wo.TaskId}"));
            Assert.Equal(wo.TaskNo, task.Task.TaskNo); // the same task system: board, members, comments …
            Assert.Equal("WORK_ORDER_EXCEEDS_CONTRACT", (await admin.PostAsync<WorkOrderItem>("/api/work/work-orders", new
            {
                projectId = project.Id, boqItemId = s.A1, assignedQuantity = 20m, contractId = contract.Id,
            })).Error!.Code);
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<WorkOrderItem>("/api/work/work-orders", new
            {
                projectId = project.Id, boqItemId = s.A2, assignedQuantity = 5m, contractId = contract.Id, // no line on A.2
            })).Status);
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<WorkOrderItem>("/api/work/work-orders", new
            {
                projectId = project.Id, boqItemId = s.A1, assignedQuantity = 5m, contractId = main.Id, // not a subcontract
            })).Status);

            // 2. the site reports the quantity executed by the subcontractor (only a subcontract of the project with a line on the BOQ item)
            var wbs = await WbsAsync(admin, project.Id, "M1");
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<ProgressEntryDto>($"/api/projects/{project.Id}/progress", new
            {
                wbsItemId = wbs, boqItemId = s.A1, quantity = 30m, progressPercent = 30m, contractId = main.Id,
            })).Status);
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<ProgressEntryDto>($"/api/projects/{project.Id}/progress", new
            {
                wbsItemId = wbs, boqItemId = s.A2, quantity = 3m, progressPercent = 30m, contractId = contract.Id,
            })).Status);
            var p = await admin.OkAsync(admin.PostAsync<ProgressEntryDto>($"/api/projects/{project.Id}/progress", new
            {
                wbsItemId = wbs, boqItemId = s.A1, quantity = 30m, progressPercent = 30m, contractId = contract.Id, note = "Thầu phụ đổ bê tông móng",
            }));
            Assert.Equal((contract.Id, contract.ContractNo), (p.ContractId!.Value, p.ContractNo));
            var choices = await admin.OkAsync(admin.GetAsync<List<ProgressContractOption>>($"/api/projects/{project.Id}/progress-contracts?boqItemId={s.A1}"));
            Assert.Equal((contract.Id, 60m), (Assert.Single(choices).Id, choices[0].ContractQuantity)); // the subcontract only, not the investor contract
            await admin.OkAsync(admin.PostAsync<ProgressEntryDto>($"/api/progress-entries/{p.Id}/submit", null));
            var pmUser = await TestData.CreateUserAsync(f, admin, "pmx", [("PROJECT_MANAGER", "PROJECT", project.Id)]);
            var pm = await f.LoginAsync(pmUser.UserName, TestData.Password);
            p = await pm.OkAsync(pm.PostAsync<ProgressEntryDto>($"/api/progress-entries/{p.Id}/verify", null));
            Assert.Equal("VERIFIED", p.Status);
            // own forces poured 40 m³ more on the item (no contract): the BAD-002 stream total is 70, the subcontract verified 30
            await VerifiedAsync(project.Id, s.A1, 40m, null);

            // 3. acceptance of the subcontract: 35 > 30 verified for this contract → refused under BLOCK (BAD-002 alone would let it pass)
            var over = await admin.PostAsync<AcceptanceDetail>("/api/acceptances", SubAcceptance(project.Id, contract.Id, s.A1, 35m));
            Assert.Equal((HttpStatusCode.UnprocessableEntity, "ACCEPTANCE_EXCEEDS_CONTRACT_SITE_QUANTITY"), (over.Status, over.Error!.Code));
            var a = await admin.OkAsync(admin.PostAsync<AcceptanceDetail>("/api/acceptances", SubAcceptance(project.Id, contract.Id, s.A1, 30m)));
            Assert.Equal("BLOCK", a.QuantityCapRule);
            var line = Assert.Single(a.ContractSite);
            Assert.Equal((30m, 0m, 30m, false), (line.Verified, line.Accepted, line.Current, line.Exceeds));
            a = await admin.OkAsync(admin.PostAsync<AcceptanceDetail>($"/api/acceptances/{a.Id}/submit", null));
            await Commercial.ApproveAsync(director, a.WorkflowInstanceId!.Value);
            Assert.Equal("APPROVED", (await admin.OkAsync(admin.GetAsync<AcceptanceDetail>($"/api/acceptances/{a.Id}"))).Status);
            // nothing more to accept on this contract until the site verifies more for it
            Assert.Equal("ACCEPTANCE_EXCEEDS_CONTRACT_SITE_QUANTITY",
                (await admin.PostAsync<AcceptanceDetail>("/api/acceptances", SubAcceptance(project.Id, contract.Id, s.A1, 1m))).Error!.Code);

            // 4. the work order and the contract overview show assigned / verified / accepted
            wo = await admin.OkAsync(admin.GetAsync<WorkOrderItem>($"/api/work/work-orders/{wo.TaskId}"));
            Assert.Equal((50m, 30m, 30m), (wo.AssignedQuantity, wo.Verified!.Value, wo.Accepted!.Value));
            var list = await admin.OkAsync(admin.GetAsync<PagedResult<WorkOrderItem>>($"/api/work/work-orders?projectId={project.Id}&contractId={contract.Id}"));
            Assert.Equal(wo.TaskId, Assert.Single(list.Items).TaskId);
            var overview = await admin.OkAsync(admin.GetAsync<ContractSiteService.Overview>($"/api/acceptances/contract-site/{contract.Id}"));
            var ol = Assert.Single(overview.Lines);
            Assert.Equal(("BLOCK", 60m, 30m, 30m, 0m), (overview.QuantityCap, ol.ContractQuantity, ol.Verified, ol.Accepted, ol.Available));
            // the assigned quantity cannot drop under what the site verified
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsync<WorkOrderItem>($"/api/work/work-orders/{wo.TaskId}/quantity", new { assignedQuantity = 20m })).Status);
            Assert.Equal(60m, (await admin.OkAsync(admin.PutAsync<WorkOrderItem>($"/api/work/work-orders/{wo.TaskId}/quantity", new { assignedQuantity = 60m }))).AssignedQuantity);
            Assert.Equal("WORK_ORDER_EXCEEDS_CONTRACT", (await admin.PutAsync<WorkOrderItem>($"/api/work/work-orders/{wo.TaskId}/quantity", new { assignedQuantity = 61m })).Error!.Code);
        }
        finally { await ResetPolicyAsync(); }
    }

    // ---------------------------------------------------------------------------------------------------------------- §3.1: NONE / WARN / BLOCK

    [Fact]
    public async Task Quantity_cap_defaults_to_WARN_NONE_only_shows_BLOCK_counts_waiting_acceptances_and_older_acceptances_keep_their_rule()
    {
        await ResetPolicyAsync();
        var s = await SetupAsync("Thầu phụ chính sách");
        var (admin, director, project) = (s.Admin, s.Director, s.Project);
        try
        {
            // a company (new or existing) that never configured anything: WARN, crew costing off
            var policy = await admin.OkAsync(admin.GetAsync<SitePolicyDto>("/api/site-policy"));
            Assert.Equal(("WARN", false, true), (policy.QuantityCap, policy.CrewLaborCostEnabled, policy.CanManage));
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsync<SitePolicyDto>("/api/site-policy", new { quantityCap = "STRICT" })).Status);
            var engUser = await TestData.CreateUserAsync(f, admin, "ksp", [("SITE_ENGINEER", "PROJECT", project.Id)]);
            var eng = await f.LoginAsync(engUser.UserName, TestData.Password);
            Assert.Equal(HttpStatusCode.Forbidden, (await eng.PutAsync<SitePolicyDto>("/api/site-policy", new { quantityCap = "NONE" })).Status);

            var contract = await Fin.ContractAsync(admin, director, "SUBCONTRACT", project.Id, s.SubPartnerId, [(s.A1, 60m, 1_500_000m)], 8m, 0m, 0m);
            await VerifiedAsync(project.Id, s.A1, 10m, contract.Id); // verified for the contract
            await VerifiedAsync(project.Id, s.A1, 50m, null);        // stream total 60 (BAD-002)

            // WARN: saved and submitted; the excess is listed on the acceptance
            var warn = await admin.OkAsync(admin.PostAsync<AcceptanceDetail>("/api/acceptances", SubAcceptance(project.Id, contract.Id, s.A1, 20m)));
            Assert.Equal("WARN", warn.QuantityCapRule);
            Assert.Equal((10m, true), (Assert.Single(warn.ContractSite).Verified, warn.ContractSite[0].Exceeds));
            warn = await admin.OkAsync(admin.PostAsync<AcceptanceDetail>($"/api/acceptances/{warn.Id}/submit", null));
            Assert.Equal("PENDING_APPROVAL", warn.Status);

            // NONE: only shown
            await PolicyAsync(admin, "NONE");
            var none = await admin.OkAsync(admin.PostAsync<AcceptanceDetail>("/api/acceptances", SubAcceptance(project.Id, contract.Id, s.A1, 15m)));
            Assert.Equal("NONE", none.QuantityCapRule);
            Assert.Single(none.ContractSite);

            // BLOCK: a new acceptance within the verified quantity (approved only while drafting) is saved, but at submission the waiting ones count
            await PolicyAsync(admin, "BLOCK");
            var block = await admin.OkAsync(admin.PostAsync<AcceptanceDetail>("/api/acceptances", SubAcceptance(project.Id, contract.Id, s.A1, 5m)));
            Assert.Equal("BLOCK", block.QuantityCapRule);
            Assert.Equal("ACCEPTANCE_EXCEEDS_CONTRACT_SITE_QUANTITY", (await admin.PostAsync<AcceptanceDetail>($"/api/acceptances/{block.Id}/submit", null)).Error!.Code);

            // the rule captured at creation stays: NONE made before BLOCK is submitted; an acceptance made before V126 (no rule) is never checked
            none = await admin.OkAsync(admin.PostAsync<AcceptanceDetail>($"/api/acceptances/{none.Id}/submit", null));
            Assert.Equal("PENDING_APPROVAL", none.Status);
            await using (var db = f.OpenDb())
                await db.ExecuteAsync("UPDATE acp.Acceptance SET QuantityCapRule = NULL WHERE Id = @Id", new { block.Id });
            Assert.Equal("PENDING_APPROVAL", (await admin.OkAsync(admin.PostAsync<AcceptanceDetail>($"/api/acceptances/{block.Id}/submit", null))).Status);

            // a WARN acceptance is approved although over; afterwards a BLOCK acceptance is refused already when saved (approved 20 > verified 10)
            await Commercial.ApproveAsync(director, warn.WorkflowInstanceId!.Value); // WARN: approved although over
            Assert.Equal("ACCEPTANCE_EXCEEDS_CONTRACT_SITE_QUANTITY",
                (await admin.PostAsync<AcceptanceDetail>("/api/acceptances", SubAcceptance(project.Id, contract.Id, s.A1, 1m))).Error!.Code);
        }
        finally { await ResetPolicyAsync(); }
    }

    // ---------------------------------------------------------------------------------------------------------------- §3.3 crews, attendance, cost

    [Fact]
    public async Task Crew_attendance_feeds_the_diary_and_piece_rate_cost_is_off_by_default_and_never_charges_hr_employees()
    {
        await ResetPolicyAsync();
        var s = await SetupAsync("Thầu phụ tổ đội");
        var (admin, director, project) = (s.Admin, s.Director, s.Project);
        try
        {
            var day = await admin.OkAsync(admin.PostAsync<ShiftDto>("/api/crews/shifts", new { shiftCode = TestData.Unique("CN"), shiftName = "Ca ngày", startTime = "07:00", endTime = "17:00", factor = 1m }));
            var night = await admin.OkAsync(admin.PostAsync<ShiftDto>("/api/crews/shifts", new { shiftCode = TestData.Unique("CD"), shiftName = "Ca đêm", startTime = "22:00", endTime = "06:00", factor = 1.5m }));
            Assert.Equal(("07:00", 1.5m), (day.StartTime, night.Factor));
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<ShiftDto>("/api/crews/shifts", new { shiftCode = "X", shiftName = "Sai", factor = 0m })).Status);

            var crew = await admin.OkAsync(admin.PostAsync<CrewDetail>("/api/crews", new
            {
                crewCode = TestData.Unique("TD"), crewName = "Tổ nề " + TestData.Unique("N"), crewType = "INTERNAL", leaderName = "Trần Văn Tổ", leaderPhone = "0912345678", dailyRate = 500_000m,
            }));
            const string idNo = "001203004567";
            crew = await admin.OkAsync(admin.PostAsync<CrewDetail>($"/api/crews/{crew.Id}/members", new { fullName = "Nguyễn Văn A", idNumber = idNo, tradeName = "Thợ nề" }));
            crew = await admin.OkAsync(admin.PostAsync<CrewDetail>($"/api/crews/{crew.Id}/members", new { fullName = "Lê Văn B", tradeName = "Phụ hồ" }));
            long hrId;
            await using (var db = f.OpenDb())
                hrId = await db.ExecuteScalarAsync<long>("""
                    INSERT core.HrEmployee (TenantId, EmployeeRef, EmployeeCode, FullName, JobTitle, Status)
                    OUTPUT inserted.Id SELECT TOP 1 Id, @ref, N'NV-TD01', N'Phạm Thị C', N'Công nhân', N'ACTIVE' FROM core.Tenant WHERE TenantCode = N'T1'
                    """, new { @ref = TestData.Unique("HR") });
            crew = await admin.OkAsync(admin.PostAsync<CrewDetail>($"/api/crews/{crew.Id}/members", new { hrEmployeeId = hrId }));
            Assert.Equal("DUPLICATE_MEMBER", (await admin.PostAsync<CrewDetail>($"/api/crews/{crew.Id}/members", new { hrEmployeeId = hrId })).Error!.Code);
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<CrewDetail>($"/api/crews/{crew.Id}/members", new { tradeName = "Không tên" })).Status);
            var a = crew.Members.Single(m => m.FullName == "Nguyễn Văn A");
            var b = crew.Members.Single(m => m.FullName == "Lê Văn B");
            var c = crew.Members.Single(m => m.HrEmployeeId == hrId);
            Assert.Equal((idNo, "Phạm Thị C", true, false), (a.IdNumber, c.FullName, c.HasEmploymentContract, a.HasEmploymentContract));
            // minimum personal data: the ID-card number and the phone never reach the audit log
            await using (var db = f.OpenDb())
                Assert.Equal(0, await db.ExecuteScalarAsync<int>(
                    "SELECT COUNT(*) FROM core.AuditLog WHERE EntityName IN (N'res.CrewMember', N'res.Crew') AND (AfterJson LIKE @id OR AfterJson LIKE N'%0912345678%')",
                    new { id = "%" + idNo + "%" }));

            // attendance 1 – costing switched off (default): approved, nothing posted
            var d1 = Day(3);
            var att1 = await AttendanceAsync(admin, project.Id, crew.Id, day.Id, null, d1, (a.Id, 1m), (b.Id, 1m), (c.Id, 1m));
            Assert.Equal((3, 3m, "DRAFT"), (att1.HeadCount, att1.TotalManDays, att1.Status));
            Assert.Equal("DUPLICATE_ATTENDANCE", (await admin.PostAsync<CrewAttendanceDetail>($"/api/projects/{project.Id}/crew-attendance", new
            {
                crewId = crew.Id, shiftId = day.Id, workDate = d1.ToString("yyyy-MM-dd"), lines = new[] { new { memberId = a.Id, manDays = 1m } },
            })).Error!.Code);
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<CrewAttendanceDetail>($"/api/projects/{project.Id}/crew-attendance", new
            {
                crewId = crew.Id, shiftId = night.Id, workDate = Day(-1).ToString("yyyy-MM-dd"), lines = new[] { new { memberId = a.Id, manDays = 1m } }, // future
            })).Status);
            att1 = await ApprovedAsync(admin, director, att1);
            Assert.Equal(("APPROVED", "DISABLED", (decimal?)null), (att1.Status, att1.RateSource, att1.CostAmount));
            Assert.Equal(0m, (await CrewLedgerAsync(att1.Id)).Amount);

            // attendance 2 – costing on, night shift ×1.5 on WBS M1: only the members without an employment contract are costed
            var wbs = await WbsAsync(admin, project.Id, "M1");
            Assert.True((await PolicyAsync(admin, crewCost: true)).CrewLaborCostEnabled);
            var d2 = Day(2);
            var att2 = await AttendanceAsync(admin, project.Id, crew.Id, night.Id, wbs, d2, (a.Id, 1m), (b.Id, 0.5m), (c.Id, 1m));
            // the same person cannot be on two sheets of one day and shift
            var crew2 = await admin.OkAsync(admin.PostAsync<CrewDetail>("/api/crews", new { crewCode = TestData.Unique("TD"), crewName = "Tổ phụ", crewType = "INTERNAL" }));
            crew2 = await admin.OkAsync(admin.PostAsync<CrewDetail>($"/api/crews/{crew2.Id}/members", new { hrEmployeeId = hrId }));
            Assert.Equal("MEMBER_ALREADY_ATTENDED", (await admin.PostAsync<CrewAttendanceDetail>($"/api/projects/{project.Id}/crew-attendance", new
            {
                crewId = crew2.Id, shiftId = night.Id, workDate = d2.ToString("yyyy-MM-dd"), lines = new[] { new { memberId = crew2.Members.Single().Id, manDays = 1m } },
            })).Error!.Code);
            att2 = await ApprovedAsync(admin, director, att2);
            Assert.Equal(("CREW", 500_000m, 2.25m, 1_125_000m), (att2.RateSource, att2.UnitRate!.Value, att2.CostedManDays!.Value, att2.CostAmount!.Value));
            Assert.Equal((1_125_000m, (long?)wbs), await CrewLedgerAsync(att2.Id));

            // the site diary of that day takes its manpower from attendance when none is typed (manual entry still wins)
            var diary = await admin.OkAsync(admin.PostAsync<DiaryDetail>($"/api/projects/{project.Id}/diaries", new { diaryDate = d2.ToString("yyyy-MM-dd"), workSummary = "Đổ bê tông ca đêm" }));
            var mp = Assert.Single(diary.Manpower);
            Assert.Equal((crew.CrewName, 3, 3), (mp.TradeName, mp.HeadCount, diary.ManpowerCount));
            var manual = await admin.OkAsync(admin.PostAsync<DiaryDetail>($"/api/projects/{project.Id}/diaries", new
            {
                diaryDate = d1.ToString("yyyy-MM-dd"), manpower = new[] { new { tradeName = "Thợ điện", headCount = 4 } },
            }));
            Assert.Equal(("Thợ điện", 4), (Assert.Single(manual.Manpower).TradeName, manual.ManpowerCount));
            var daily = await admin.OkAsync(admin.GetAsync<List<ManpowerInput>>($"/api/projects/{project.Id}/crew-attendance/manpower?date={d2:yyyy-MM-dd}"));
            Assert.Equal(3, Assert.Single(daily).HeadCount);

            // an attendance sheet only of HrOnline employees costs nothing (their pay comes through the HrOnline labour import)
            var att3 = await ApprovedAsync(admin, director, await AttendanceAsync(admin, project.Id, crew.Id, day.Id, null, Day(1), (c.Id, 1m)));
            Assert.Equal(("CREW", 0m, (decimal?)null), (att3.RateSource, att3.CostedManDays!.Value, att3.CostAmount));
            Assert.Equal(0m, (await CrewLedgerAsync(att3.Id)).Amount);
        }
        finally { await ResetPolicyAsync(); }
    }

    [Fact]
    public async Task Crew_cost_goes_through_the_WBS_settled_gate_takes_the_piece_work_contract_rate_and_is_never_accepted_twice()
    {
        await ResetPolicyAsync();
        var s = await SetupAsync("Thầu phụ khoán công");
        var (admin, director, project) = (s.Admin, s.Director, s.Project);
        try
        {
            await PolicyAsync(admin, crewCost: true);
            var contract = await Fin.ContractAsync(admin, director, "SUBCONTRACT", project.Id, s.SubPartnerId, [(s.ManDay, 200m, 400_000m)], 0m, 0m, 0m);
            var crew = await admin.OkAsync(admin.PostAsync<CrewDetail>("/api/crews", new
            {
                crewCode = TestData.Unique("TK"), crewName = "Tổ khoán " + TestData.Unique("K"), crewType = "SUBCONTRACTOR", partnerId = s.SubPartnerId,
                contractId = contract.Id, dailyRate = 999_000m,
            }));
            Assert.Equal(400_000m, crew.ContractRate);
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<CrewDetail>("/api/crews", new { crewCode = TestData.Unique("TK"), crewName = "Thiếu thầu phụ", crewType = "SUBCONTRACTOR" })).Status);
            crew = await admin.OkAsync(admin.PostAsync<CrewDetail>($"/api/crews/{crew.Id}/members", new { fullName = "Võ Văn D" }));
            var d = crew.Members.Single().Id;

            // a settled WBS item takes no more cost: the approval is refused, the sheet stays waiting and nothing is posted
            var settled = await WbsAsync(admin, project.Id, "QT");
            await using (var db = f.OpenDb())
                await db.ExecuteAsync("""
                    INSERT fin.CostSettlement(TenantId, CompanyId, ProjectId, WbsItemId, SettlementNo, AsOfDate, Status, ApprovedAt)
                    SELECT TenantId, CompanyId, Id, @wbs, @no, CAST(SYSUTCDATETIME() AS date), N'APPROVED', SYSUTCDATETIME() FROM prj.Project WHERE Id = @projectId
                    """, new { no = TestData.Unique("QTCP"), projectId = project.Id, wbs = settled });
            var gated = await AttendanceAsync(admin, project.Id, crew.Id, null, settled, Day(2), (d, 1m));
            gated = await admin.OkAsync(admin.PostAsync<CrewAttendanceDetail>($"/api/crew-attendance/{gated.Id}/submit", null));
            Assert.Equal("WBS_SETTLED", (await ActAsync(director, gated.WorkflowInstanceId!.Value)).Error!.Code);
            Assert.Equal("PENDING_APPROVAL", (await admin.OkAsync(admin.GetAsync<CrewAttendanceDetail>($"/api/crew-attendance/{gated.Id}"))).Status);
            Assert.Equal(0m, (await CrewLedgerAsync(gated.Id)).Amount);

            // the man-day line of the piece-work contract wins over the crew's own rate
            var ok = await ApprovedAsync(admin, director, await AttendanceAsync(admin, project.Id, crew.Id, null, null, Day(1), (d, 1m)));
            Assert.Equal(("CONTRACT", 400_000m, 400_000m), (ok.RateSource, ok.UnitRate!.Value, ok.CostAmount!.Value));
            Assert.Equal(400_000m, (await CrewLedgerAsync(ok.Id)).Amount);

            // that labour is costed already: accepting the contract's man-day line would cost it twice
            var twice = await admin.PostAsync<AcceptanceDetail>("/api/acceptances", SubAcceptance(project.Id, contract.Id, s.ManDay, 1m));
            Assert.Equal((HttpStatusCode.UnprocessableEntity, "LABOR_COST_OVERLAP"), (twice.Status, twice.Error!.Code));
        }
        finally { await ResetPolicyAsync(); }
    }
}
