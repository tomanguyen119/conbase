using System.Net;
using System.Text.Json;
using Conbase.Application.Admin;
using Conbase.Application.Finance;
using Conbase.Application.Inventory;
using Conbase.Application.Processes;
using Conbase.Application.Purchasing;
using Conbase.Domain;
using Conbase.Tests.Infrastructure;

namespace Conbase.Tests.Integration;

/// <summary>
/// Đợt 3 – Business Process Center: counts are the totals of the list endpoints (same data scope), modules / steps follow permissions, a project-scoped user
/// counts only their projects, and the document chain follows the real links with per-document permission masking.
/// </summary>
[Collection("api")]
public class ProcessCenterTests(ConbaseFactory f)
{
    private static Task<ProcessMap> MapAsync(ApiClient api, long? projectId = null) =>
        api.OkAsync(api.GetAsync<ProcessMap>("/api/process-center/map" + (projectId is null ? "" : $"?projectId={projectId}")));

    private static Task<ProcessModuleView> ModuleAsync(ApiClient api, string key, long? projectId = null) =>
        api.OkAsync(api.GetAsync<ProcessModuleView>($"/api/process-center/modules/{key}" + (projectId is null ? "" : $"?projectId={projectId}")));

    private static Task<DocumentTraceResult> TraceAsync(ApiClient api, string type, long id) =>
        api.OkAsync(api.GetAsync<DocumentTraceResult>($"/api/process-center/trace/{type}/{id}"));

    private async Task<ApiClient> UserWithAsync(ApiClient admin, string[] permissions, string scope = "TENANT", long? projectId = null)
    {
        var role = await admin.OkAsync(admin.PostAsync<RoleDetail>("/api/admin/roles", new
        {
            roleCode = TestData.Unique("PC"), roleName = "Quy trình " + TestData.Unique("R"), description = (string?)null, permissions,
        }));
        var companyId = await TestData.CompanyIdAsync(admin);
        var user = await TestData.CreateUserAsync(f, admin, "pc", []);
        await admin.OkAsync(admin.PostAsync<RoleAssignmentDto>($"/api/admin/users/{user.Id}/roles", new
        {
            roleId = role.Id, scopeType = scope, companyId = scope == "COMPANY" ? companyId : (long?)null, projectId,
        }));
        return await f.LoginAsync(user.UserName, TestData.Password);
    }

    /// <summary>Total of the step's list endpoint filtered by one value of the counted column (paged lists: "total"; array lists: rows with that value).</summary>
    private static async Task<long> ListTotalAsync(ApiClient api, ProcessStepDef step, string status, long? projectId)
    {
        var url = step.ListApi!.Replace("{projectId}", projectId?.ToString() ?? "");
        if (projectId is not null && step.ListApiProjectParam) url += (url.Contains('?') ? "&" : "?") + $"projectId={projectId}";
        var paged = (url.Contains('?') ? "&" : "?") + $"{step.ListStatusParam}={Uri.EscapeDataString(status)}&pageSize=1";
        var res = await api.OkAsync(api.GetAsync<JsonElement>(url + paged));
        if (res.ValueKind == JsonValueKind.Array)
            return res.EnumerateArray().LongCount(e => e.TryGetProperty(step.ListStatusParam, out var v) && v.GetString() == status);
        return res.GetProperty("total").GetInt64();
    }

    private static async Task<List<string>> CompareAsync(ApiClient api, long? projectId)
    {
        var problems = new List<string>();
        var map = await MapAsync(api, projectId);
        foreach (var card in map.Modules.Where(m => !m.LinkOnly))
        {
            var view = await ModuleAsync(api, card.Key, projectId);
            foreach (var s in view.Steps.Where(s => s.Supported && !s.External))
            {
                var def = ProcessCatalog.Step(s.Key)!;
                if (def.ListApi is null) continue;
                // a list that cannot be filtered by project is compared only without the filter (and a per-project list only with it)
                var filtered = projectId is not null && def.ProjectFilter;
                if (filtered && !def.ListApiProjectParam && !def.ListApi.Contains("{projectId}")) continue;
                if (!filtered && def.ListApi.Contains("{projectId}")) continue;
                foreach (var c in s.Counts)
                {
                    var listed = await ListTotalAsync(api, def, c.Status, filtered ? projectId : null);
                    if (listed != c.Count) problems.Add($"{s.Key}/{c.Status}: process center {c.Count}, list {listed}");
                }
                Assert.Equal(s.Counts.Sum(c => c.Count), s.Total);
            }
        }
        return problems;
    }

    private sealed record Chain(ApiClient Admin, ApiClient Director, long ProjectId, PoDetail Po, StockDocDetail Receipt, ApInvoiceDetail Invoice,
        SupplierRequestDetail Request, PaymentOrderDto Order);

    /// <summary>PO → receipt → supplier invoice (matched to the received PO line) → payment request → payment order, all through the API.</summary>
    private async Task<Chain> ChainAsync()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var steel = await Commercial.ActiveMaterialAsync(admin, "Thép quy trình");
        var (s, _) = await Commercial.SupplierAsync(f, admin, "NCC chuỗi chứng từ");
        var site = await Ops.WarehouseAsync(admin, "SITE", project.Id, "Kho chuỗi chứng từ");
        var po = await Ops.ApprovedPoAsync(admin, director, project.Id, s.PartnerId, steel.Id, 100m, 20_000m);
        var line = po.Lines.Single();
        var receipt = await admin.OkAsync(admin.PostAsync<StockDocDetail>($"/api/stock-documents/from-po/{po.Id}", new { warehouseId = site.Id }));
        receipt = await admin.OkAsync(admin.PutAsync<StockDocDetail>($"/api/stock-documents/{receipt.Id}", new
        {
            docType = "RECEIPT", warehouseId = site.Id, poId = po.Id, rowVersion = receipt.RowVersion,
            lines = new[] { new { materialId = steel.Id, quantity = 100m, poLineId = line.Id } },
        }));
        receipt = await Ops.PostAsync(admin, receipt);
        var inv = await admin.OkAsync(admin.PostAsync<ApInvoiceDetail>("/api/ap-invoices", new
        {
            partnerId = s.PartnerId, projectId = project.Id, poId = po.Id, invoiceNo = TestData.Unique("HD"), invoiceDate = "2026-12-01",
            subtotalAmount = 2_000_000m, vatAmount = 200_000m,
            lines = new[] { new { description = "Thép", vatRate = 10m, amount = 2_000_000m, matches = new[] { new { poLineId = line.Id, quantity = 100m, amount = 2_000_000m } } } },
        }));
        inv = await admin.OkAsync(admin.PostAsync<ApInvoiceDetail>($"/api/ap-invoices/{inv.Id}/post", null));
        var req = await admin.OkAsync(admin.PostAsync<SupplierRequestDetail>("/api/supplier-payment-requests", new
        {
            requestType = "PAYMENT", poId = po.Id, payableIds = new[] { inv.PayableId!.Value },
        }));
        req = await admin.OkAsync(admin.PostAsync<SupplierRequestDetail>($"/api/supplier-payment-requests/{req.Id}/submit", null));
        await Commercial.ApproveAsync(director, req.WorkflowInstanceId!.Value);
        var bank = await Fin.BankAsync(admin, 500_000_000m);
        var plan = await Fin.ApprovedPlanAsync(admin, director, inv.PayableId!.Value, 2_200_000m, bank.Id);
        var order = await admin.OkAsync(admin.PostAsync<PaymentOrderDto>($"/api/payment-plans/{plan.Id}/lines/{plan.Lines.Single().Id}/order", new { }));
        return new Chain(admin, director, project.Id, po, receipt, inv, req, order);
    }

    [Fact]
    public async Task Every_count_equals_the_total_of_its_list_endpoint_for_the_company_and_for_a_project()
    {
        var c = await ChainAsync();
        // documents in other statuses too: a draft order of the same project
        await c.Admin.OkAsync(c.Admin.PostAsync<PoDetail>("/api/purchase-orders", new
        {
            projectId = c.ProjectId, supplierPartnerId = c.Po.SupplierPartnerId, currencyCode = "VND",
            lines = new[] { new { materialId = c.Po.Lines[0].MaterialId, quantity = 1m, unitPrice = 1_000m, vatRate = 10m } },
        }));
        Assert.Empty(await CompareAsync(c.Admin, null));
        Assert.Empty(await CompareAsync(c.Admin, c.ProjectId));

        var procurement = await ModuleAsync(c.Admin, "procurement", c.ProjectId);
        var po = procurement.Steps.Single(s => s.Key == "proc.po");
        Assert.Equal(1, po.Counts.Single(x => x.Status == "DRAFT").Count);
        Assert.Equal(2, po.Total); // the received order and the draft
        Assert.Equal(1, procurement.Steps.Single(s => s.Key == "proc.receipt").Counts.Single(x => x.Status == "POSTED").Count);
        Assert.Equal(1, procurement.Steps.Single(s => s.Key == "proc.invoice").Counts.Single(x => x.Status == "POSTED").Count);
        Assert.Equal(1, procurement.Steps.Single(s => s.Key == "proc.payment-request").Counts.Single(x => x.Status == "APPROVED").Count);
        Assert.Equal(1, procurement.Steps.Single(s => s.Key == "proc.payment").Counts.Single(x => x.Status == c.Order.Status).Count);

        // level 3: the step shows the tenant's real approval workflow of purchase orders and the roles that hold the permissions
        var step = await c.Admin.OkAsync(c.Admin.GetAsync<ProcessStepDetail>("/api/process-center/steps/proc.po"));
        Assert.Equal(DocumentTypes.PurchaseOrder, step.DocType);
        Assert.NotEmpty(step.Workflows);
        Assert.All(step.Workflows, w => Assert.NotEmpty(w.Steps));
        Assert.NotEmpty(step.TenantRoles);
        Assert.Contains(step.Rules, r => r.Code == "BUDGET_EXCEEDED");
        // unsupported steps are listed without counts; unknown keys are 404
        var sales = await ModuleAsync(c.Admin, "sales");
        var bid = sales.Steps.Single(s => s.Key == "sales.bid-plan");
        Assert.False(bid.Supported);
        Assert.Null(bid.Total);
        Assert.Equal(HttpStatusCode.NotFound, (await c.Admin.GetAsync<object>("/api/process-center/modules/nope")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await c.Admin.GetAsync<object>("/api/process-center/steps/nope")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await c.Admin.GetAsync<object>("/api/process-center/map?projectId=987654321")).Status);
    }

    [Fact]
    public async Task A_user_sees_only_the_modules_and_steps_of_their_permissions()
    {
        var admin = await f.LoginAsync();
        var nothing = await UserWithAsync(admin, [Permissions.Core.AuditView]);
        Assert.Empty((await MapAsync(nothing)).Modules);
        Assert.Equal(HttpStatusCode.Forbidden, (await nothing.GetAsync<object>("/api/process-center/modules/procurement")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await nothing.GetAsync<object>("/api/process-center/steps/proc.po")).Status);

        var requester = await UserWithAsync(admin, [Permissions.Purchase.RequestView]);
        var map = await MapAsync(requester);
        Assert.Equal(["procurement", "inventory"], map.Modules.Select(m => m.Key).ToArray());
        var view = await ModuleAsync(requester, "procurement");
        Assert.Equal(["proc.pr"], view.Steps.Select(s => s.Key).ToArray());
        Assert.Empty(view.Edges);
        Assert.Equal(HttpStatusCode.Forbidden, (await requester.GetAsync<object>("/api/process-center/steps/proc.po")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await requester.GetAsync<object>("/api/process-center/modules/cash")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await requester.GetAsync<object>("/api/process-center/trace/PURCHASE_ORDER/1")).Status);
        Assert.Empty(await CompareAsync(requester, null));
    }

    [Fact]
    public async Task A_project_scoped_user_counts_only_the_documents_of_their_projects()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var p1 = await Fin.ActiveProjectAsync(f, admin, director);
        var p2 = await Fin.ActiveProjectAsync(f, admin, director);
        var m = await Commercial.ActiveMaterialAsync(admin, "Cát quy trình");
        var (s, _) = await Commercial.SupplierAsync(f, admin, "NCC phạm vi dự án");
        foreach (var p in new[] { p1, p1, p2 })
            await admin.OkAsync(admin.PostAsync<PoDetail>("/api/purchase-orders", new
            {
                projectId = p.Id, supplierPartnerId = s.PartnerId, currencyCode = "VND", lines = new[] { new { materialId = m.Id, quantity = 1m, unitPrice = 1_000m, vatRate = 10m } },
            }));
        var scoped = await UserWithAsync(admin, [Permissions.Purchase.OrderView], "PROJECT", p1.Id);

        var view = await ModuleAsync(scoped, "procurement");
        // the order permission shows the steps that list with it: orders, deliveries, supplier payment requests
        Assert.Equal(["proc.po", "proc.delivery", "proc.payment-request"], view.Steps.Select(x => x.Key).ToArray());
        Assert.Equal(2, view.Steps[0].Total); // only p1's two orders, nothing of p2 or of other tests' projects
        Assert.Equal(2, (await ModuleAsync(scoped, "procurement", p1.Id)).Steps[0].Total);
        Assert.Equal(HttpStatusCode.NotFound, (await scoped.GetAsync<object>($"/api/process-center/modules/procurement?projectId={p2.Id}")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await scoped.GetAsync<object>($"/api/process-center/map?projectId={p2.Id}")).Status);
        Assert.Empty(await CompareAsync(scoped, null));
        Assert.Empty(await CompareAsync(scoped, p1.Id));
        // the admin sees p2's order with the filter
        Assert.Equal(1, (await ModuleAsync(admin, "procurement", p2.Id)).Steps.Single(x => x.Key == "proc.po").Total);
    }

    [Fact]
    public async Task Trace_follows_order_receipt_invoice_payment_request_and_payment_order_and_masks_what_the_user_cannot_see()
    {
        var c = await ChainAsync();
        string K(string type, long id) => $"{type}:{id}";

        var t = await TraceAsync(c.Admin, TraceTypes.PurchaseOrder, c.Po.Id);
        var keys = t.Nodes.Select(n => n.Key).ToHashSet();
        Assert.Contains(K(TraceTypes.StockDocument, c.Receipt.Id), keys);
        Assert.Contains(K(TraceTypes.ApInvoice, c.Invoice.Id), keys);
        Assert.Contains(K(TraceTypes.SupplierPayment, c.Request.Id), keys);
        Assert.Contains(K(TraceTypes.PaymentOrder, c.Order.Id), keys);
        Assert.All(t.Nodes, n => Assert.True(n.Visible));
        var start = Assert.Single(t.Nodes, n => n.IsStart);
        Assert.Equal((c.Po.PoNo, c.Po.TotalAmount, 0), (start.DocNo, start.Amount, start.Depth));
        var edges = t.Edges.Select(e => (e.From, e.To)).ToHashSet();
        Assert.Contains((K(TraceTypes.PurchaseOrder, c.Po.Id), K(TraceTypes.StockDocument, c.Receipt.Id)), edges);
        Assert.Contains((K(TraceTypes.StockDocument, c.Receipt.Id), K(TraceTypes.ApInvoice, c.Invoice.Id)), edges);
        Assert.Contains((K(TraceTypes.ApInvoice, c.Invoice.Id), K(TraceTypes.SupplierPayment, c.Request.Id)), edges);
        Assert.Contains((K(TraceTypes.SupplierPayment, c.Request.Id), K(TraceTypes.PaymentOrder, c.Order.Id)), edges);
        Assert.Equal(1, t.Nodes.Single(n => n.Key == K(TraceTypes.StockDocument, c.Receipt.Id)).Depth);
        Assert.Equal("/purchase-orders/" + c.Po.Id, start.Route);

        // from the payment order backwards: the request, the invoice and the order it came from
        var back = await TraceAsync(c.Admin, TraceTypes.PaymentOrder, c.Order.Id);
        Assert.Contains(back.Nodes, n => n.Key == K(TraceTypes.SupplierPayment, c.Request.Id) && n.Depth < 0);
        Assert.Contains(back.Nodes, n => n.Key == K(TraceTypes.ApInvoice, c.Invoice.Id) && n.Depth < 0);
        Assert.Contains(back.Nodes, n => n.Key == K(TraceTypes.PurchaseOrder, c.Po.Id) && n.Depth < 0);

        // a buyer without finance permissions: the invoice and the payment order are placeholders without number or amount
        var buyer = await UserWithAsync(c.Admin, [Permissions.Purchase.OrderView, Permissions.Inventory.StockView]);
        var res = await buyer.GetAsync<DocumentTraceResult>($"/api/process-center/trace/{TraceTypes.PurchaseOrder}/{c.Po.Id}");
        var masked = await buyer.OkAsync(Task.FromResult(res));
        Assert.Contains(masked.Nodes, n => n.Key == K(TraceTypes.StockDocument, c.Receipt.Id) && n.Visible);
        Assert.Contains(masked.Nodes, n => n.Key == K(TraceTypes.SupplierPayment, c.Request.Id) && n.Visible); // the request is visible with the order permission
        Assert.DoesNotContain(masked.Nodes, n => n.Key == K(TraceTypes.ApInvoice, c.Invoice.Id) || n.Key == K(TraceTypes.PaymentOrder, c.Order.Id));
        var hidden = masked.Nodes.Where(n => !n.Visible).ToList();
        Assert.Equal(2, hidden.Count);
        Assert.All(hidden, n =>
        {
            Assert.Equal("Không có quyền xem", n.Title);
            Assert.Null(n.DocNo); Assert.Null(n.Amount); Assert.Null(n.DocType); Assert.Null(n.Id); Assert.Null(n.Route); Assert.Null(n.Status);
        });
        Assert.DoesNotContain(c.Invoice.InvoiceNo, res.Body);
        Assert.DoesNotContain(c.Order.OrderNo, res.Body);
        Assert.All(masked.Edges.Where(e => e.From.StartsWith("hidden-") || e.To.StartsWith("hidden-")), e => Assert.Null(e.Label));

        // a document the user cannot open cannot be traced (as its own page answers 404); an unknown type is a validation error
        Assert.Equal(HttpStatusCode.NotFound, (await buyer.GetAsync<object>($"/api/process-center/trace/{TraceTypes.ApInvoice}/{c.Invoice.Id}")).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await buyer.GetAsync<object>($"/api/process-center/trace/NOPE/{c.Po.Id}")).Status);
        var outsider = await UserWithAsync(c.Admin, [Permissions.Purchase.OrderView], "PROJECT", (await Fin.ActiveProjectAsync(f, c.Admin, c.Director)).Id);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync<object>($"/api/process-center/trace/{TraceTypes.PurchaseOrder}/{c.Po.Id}")).Status);
    }
}
