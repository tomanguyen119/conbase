using System.Net;
using Conbase.Shared;
using Conbase.Application.Workflow;
using Conbase.Tests.Infrastructure;
using Dapper;
using Microsoft.Data.SqlClient;

namespace Conbase.Tests.Integration;

/// <summary>
/// Mô phỏng toàn luồng (18/12/2026): nhiều người duyệt cùng lúc các phiếu khác nhau từng bị deadlock SQL (HTTP 500) vì truy vấn nhiệm vụ / lịch sử
/// theo phiếu quét cả bảng; cập nhật tiến độ WBS của hai dự án cùng lúc cũng vậy. V099 thêm chỉ mục bao phủ (InstanceId; WBS theo ProjectId).
/// </summary>
[Collection("api")]
public class WorkflowConcurrencyTests(ConbaseFactory f)
{
    [Fact]
    public async Task Approving_many_instances_at_once_while_others_read_them_never_fails()
    {
        var admin = await f.LoginAsync();
        var director = await TestData.CreateUserAsync(f, admin, "dirc", [("DIRECTOR", "COMPANY", null)]);
        var pm = await TestData.CreateUserAsync(f, admin, "pmc", [("PROJECT_MANAGER", "ASSIGNED_PROJECTS", null)]);
        var investor = await TestData.CreateInvestorAsync(admin);
        var pmApi = await f.LoginAsync(pm.UserName, TestData.Password);

        var instanceIds = new List<long>();
        for (var i = 0; i < 12; i++)
        {
            var project = await TestData.CreateProjectAsync(admin, investor.Id, pm.Id);
            instanceIds.Add(await pmApi.OkAsync(pmApi.PostAsync<long>($"/api/projects/{project.Id}/submit-activation", null)));
        }

        var dirApi = await f.LoginAsync(director.UserName, TestData.Password);
        var tasks = (await dirApi.OkAsync(dirApi.GetAsync<PagedResult<TaskListItem>>("/api/workflow/tasks?pageSize=200"))).Items
            .Where(t => instanceIds.Contains(t.InstanceId)).ToList();
        Assert.Equal(instanceIds.Count, tasks.Count);

        // duyệt song song + người trình đọc chi tiết phiếu song song
        var approvals = tasks.Select(t => dirApi.PostAsync<InstanceDetail>($"/api/workflow/tasks/{t.TaskId}/act", new { action = "APPROVE", comment = "Đồng ý" }));
        var reads = instanceIds.Select(id => pmApi.GetAsync<InstanceDetail>($"/api/workflow/instances/{id}"));
        var acted = await Task.WhenAll(approvals);
        var read = await Task.WhenAll(reads);

        Assert.All(acted, r => Assert.Equal(HttpStatusCode.OK, r.Status));
        Assert.All(acted, r => Assert.Equal("APPROVED", r.Data!.Status));
        Assert.All(read, r => Assert.Equal(HttpStatusCode.OK, r.Status));
    }

    [Fact]
    public async Task Hot_child_table_lookups_are_covered_by_an_index()
    {
        await using var cn = new SqlConnection(f.ConnectionString);
        foreach (var (spec, keys, included) in new[]
        {
            ("wf.WorkflowTask", new[] { "InstanceId", "StepNo", "Id" },
                new[] { "TenantId", "StepId", "AssigneeUserId", "DelegatedFromUserId", "DueAt", "ActedAt", "Comment", "Status", "RowVersion", "IsSuperseded" }),
            ("wf.WorkflowHistory", new[] { "InstanceId", "Id" }, new[] { "TenantId", "TaskId", "Action", "ActorUserId", "Comment", "CreatedAt" }),
            // WbsRowsAsync(forUpdate) khóa phạm vi WBS của một dự án (UPDLOCK, HOLDLOCK): phải tìm theo dự án, không quét PK của cả bảng
            ("prj.WbsItem", new[] { "ProjectId", "Id" }, new[] { "ParentId", "WbsCode", "Level", "Weight", "ProgressPercent", "ActualStart", "ActualEnd", "Status" }),
            ("est.BoqItem|Sheet", new[] { "BoqId", "SortOrder", "ItemNo", "Id" }, new[] { "ItemType", "Amount" }),      // tổng BOQ sau mỗi lần lưu + phân trang bảng (V121, D4-02)
            ("tnd.BidEvaluation|Package", new[] { "TenderPackageId", "Status" }, Array.Empty<string>()),    // thay thế đánh giá đã quyết định
            ("fin.BudgetLine|Budget", new[] { "BudgetId", "Id" }, new[] { "CostCodeId", "WbsItemId", "Description", "Amount" }),   // tổng ngân sách
            ("acp.AcceptanceLine|Acceptance", new[] { "AcceptanceId", "Id" }, new[] { "BoqItemId", "ContractLineId", "CurrentQuantity", "UnitPrice", "Amount" }),
            ("acp.Acceptance|ContractId", new[] { "ContractId" }, new[] { "IsDeleted", "Status", "AdjustmentAmount" }),
            ("ctr.ContractAdjustment|Contract", new[] { "ContractId" }, new[] { "Amount" }),
            ("pur.PurchaseRequestLine|Pr", new[] { "PrId", "Id" }, new[] { "Quantity", "OrderedQuantity" }),     // trạng thái đề nghị mua
            ("tnd.TenderPackage|OpportunityId", new[] { "OpportunityId" }, new[] { "PackageCode", "PackageName", "BidPrice", "Status", "IsDeleted" }), // ghi kết quả thầu
            // V100 (mô phỏng lần 6)
            ("fin.Budget|Project", new[] { "ProjectId", "Id" }, new[] { "IsDeleted", "Status", "IsCurrent", "VersionNo" }),       // lập / duyệt ngân sách
            ("ctr.ContractLine|Contract", new[] { "ContractId", "Id" }, new[] { "ContractQuantity", "UnitPrice" }),                // nghiệm thu
            ("pay.PaymentPlanLine|Plan", new[] { "PlanId", "Id" }, new[] { "ProposedAmount", "ApprovedAmount", "Status" }),       // tổng kế hoạch chi
            ("prj.TimeEntry|Sheet", new[] { "TimesheetId", "Id" }, new[] { "Hours" }),                                            // tổng giờ chấm công
            ("pur.Delivery|Po", new[] { "PoId", "Id" }, new[] { "Status", "StockDocumentId" }),                                   // tự đóng đợt giao
            ("sub.WorkPackage|Project", new[] { "ProjectId", "Id" }, Array.Empty<string>()),                                       // lập gói thầu phụ
            ("ops.ProgressEntry|Project", new[] { "ProjectId", "WbsItemId", "EntryDate", "Id" }, new[] { "ProgressPercent", "IsDeleted", "Status" }),
            ("sub.WorkPackageItem|Boq", new[] { "BoqItemId", "Id" }, new[] { "WorkPackageId", "Quantity" }),                  // khối lượng BOQ còn lại khi lập gói thầu phụ
            ("pur.RfqAward|Rfq", new[] { "RfqId", "Id" }, new[] { "IsDeleted", "Status", "PartnerId" }),                         // đề xuất trúng thầu RFQ
            ("pur.PurchaseOrderLine|Po", new[] { "PoId", "Id" }, new[] { "LineNo", "MaterialId", "UomId", "Quantity", "UnitPrice", "VatRate", "Amount", "PrLineId",
                "AwardLineId", "BoqItemId", "CostCodeId", "ReceivedQuantity", "ReturnedQuantity", "InvoicedQuantity", "BaseFactor", "Description" }),       // dòng đơn hàng theo đơn
            ("pur.PurchaseOrderLine|PrLine", new[] { "PrLineId", "Id" }, new[] { "PoId", "Quantity" }),                                  // đã đặt theo dòng đề nghị mua
            ("pur.DeliveryLine|PoLine", new[] { "PoLineId", "Id" }, new[] { "DeliveryId", "PlannedQuantity" }),                          // đã lên kế hoạch giao
        })
        {
            var table = spec.Split('|')[0];
            var index = "IX_" + table.Replace('.', '_') + "_" + (spec.Contains('|') ? spec.Split('|')[1] : keys[0]);
            var cols = (await cn.QueryAsync<(string Name, bool Included)>("""
                SELECT c.name, ic.is_included_column FROM sys.indexes i
                JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id
                JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
                WHERE i.object_id = OBJECT_ID(@table) AND i.name = @index
                ORDER BY ic.is_included_column, ic.key_ordinal, c.name
                """, new { table, index })).ToList();
            Assert.Equal(keys, cols.Where(c => !c.Included).Select(c => c.Name));
            Assert.Equal(included.Order(), cols.Where(c => c.Included).Select(c => c.Name).Order());
        }
    }
}
