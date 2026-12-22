using Conbase.Application.Abstractions;
using Conbase.Domain;
using Conbase.Infrastructure.Data;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;

namespace Conbase.Infrastructure.Bootstrap;

public sealed class SeedOptions
{
    /// <summary>Creates the first tenant/company/admin when the database has no tenant. Disable after go-live.</summary>
    public bool Enabled { get; set; }
    public string TenantCode { get; set; } = "DEMO";
    /// <summary>V083: sign-in links (host names) of the seeded tenant, mapped at start-up when missing (development).</summary>
    public string[] Hosts { get; set; } = [];
    public string TenantName { get; set; } = "Doanh nghiệp mẫu";
    public string CompanyCode { get; set; } = "HQ";
    public string CompanyName { get; set; } = "Công ty mẹ";
    public string AdminUserName { get; set; } = "admin";
    public string AdminEmail { get; set; } = "admin@example.com";
    public string AdminPassword { get; set; } = "";
}

/// <summary>
/// Standard role templates created for every new tenant (editable afterwards, flagged IsSystem).
/// A permission that ALREADY exists and is added to a template here reaches NEW tenants only: the upgrade of a running tenant grants
/// a template only the permissions registered for the first time by that upgrade (see <see cref="Bootstrapper.SyncPermissionsAsync"/>),
/// so administrators of existing tenants assign such permissions themselves (docs/05-security-rbac.md – "Vai trò mẫu").
/// </summary>
public static class RoleTemplates
{
    public static readonly (string Code, string Name, string Description, Func<string, bool> Includes)[] All =
    [
        // H-05: the audit log (core.audit.view) is NOT granted by the template any more – it is given on purpose to auditors (tenant administrators
        // assign it); tenants created before keep their DIRECTOR grant, now limited to the data scope of the assignment
        ("DIRECTOR", "Ban lãnh đạo", "Xem toàn bộ, phê duyệt cấp cao", p => p.EndsWith(".view") && p != Permissions.Core.AuditView || p.EndsWith(".approve") || p.StartsWith("rpt.") || p == "ai.assistant.use" || p == "wf.instance.view" || p == Permissions.Ai.ActionConfirm
            || p is Permissions.Rfq.Open or Permissions.Material.VerifyCode or Permissions.Acceptance.ClaimCertify or Permissions.Tender.CriteriaManage
                or Permissions.Estimate.LegalVerify),
        // 18/12/2026 (mô phỏng toàn luồng): GĐ dự án tạo dự án (kích hoạt vẫn qua PROJECT_ACTIVATION), lập gói thầu phụ và hợp đồng (duyệt qua CONTRACT / VARIATION)
        ("PROJECT_MANAGER", "Giám đốc dự án", "Quản lý dự án được phân công", p => p.StartsWith("prj.") && p != Permissions.WorkTask.Config
            && p != Permissions.WorkTime.Manage // V086: reopening approved timesheets stays with administrators
            || p.StartsWith("bim.") || p == Permissions.Benchmark.View || p is Permissions.Sustainability.View or Permissions.Sustainability.ActivityManage
            || p.StartsWith("cpt.") || p.StartsWith("intel.")
            || p.StartsWith("doc.document.") && p != Permissions.Document.Manage || p == Permissions.Core.PartnerView || p.StartsWith("ops.") || p.StartsWith("acp.acceptance")
            || p is "pur.request.create" or "est.boq.view" or "ctr.contract.view" or "inv.stock.view" or "fin.budget.view" or "ai.assistant.use" or Permissions.Rfq.View
            || p is Permissions.Purchase.RequestView or Permissions.Purchase.OrderView or Permissions.Subcontract.PackageView or Permissions.Finance.LedgerView
                or Permissions.Finance.ExpenseView or Permissions.Finance.ExpenseCreate
                or Permissions.Equipment.View or Permissions.Acceptance.ClaimView or Permissions.Finance.ReportView or Permissions.Finance.ProfitView
                or Permissions.Finance.CashflowView or Permissions.Report.View or Permissions.Report.Manage or Permissions.Report.DashboardManage
            || p is Permissions.Contract.ClauseAnalyze or Permissions.Contract.ClauseConfirm or Permissions.Contract.ObligationManage
                or Permissions.Contract.EventManage or Permissions.Contract.ClaimManage or Permissions.Contract.ClaimSubmit
            || p is Permissions.Contract.Manage or Permissions.Subcontract.PackageManage),
        ("WAREHOUSE", "Kho – Thiết bị", "Thủ kho: nhập xuất, chuyển kho, kiểm kê; quản lý thiết bị, nhật ký máy, chi phí vận hành",
            p => p.StartsWith("inv.") || p.StartsWith("eqp.")
            || p is Permissions.Material.View or Permissions.Purchase.OrderView or Permissions.Project.View or Permissions.WorkTask.View or Permissions.Core.PartnerView
                or Permissions.Document.View or Permissions.Document.Upload or Permissions.Estimate.BoqView), // BOQ: read only
        ("PROCUREMENT", "Phòng mua hàng", "Mua hàng, báo giá, nhà cung cấp", p => p.StartsWith("pur.") && !p.EndsWith(".approve") && p != Permissions.Rfq.Open || p.StartsWith("mat.material")
            || p is Permissions.Vendor.View or Permissions.Vendor.Manage or Permissions.Estimate.BoqView
            || p is Permissions.Subcontract.PackageView or Permissions.Subcontract.PackageManage or Permissions.Contract.View or Permissions.Contract.Manage
                or Permissions.Finance.LedgerView or Permissions.Report.View or Permissions.Report.Manage or Permissions.Ai.Use or Permissions.Benchmark.View
            || p is Permissions.Core.PartnerView or Permissions.Core.PartnerManage or Permissions.Project.View or Permissions.WorkTask.View or Permissions.Document.View or Permissions.Document.Upload
            || p is Permissions.Contract.ClauseAnalyze or Permissions.Contract.ClauseConfirm or Permissions.Contract.ObligationManage),
        ("SALES", "Kinh doanh – Đấu thầu", "Cơ hội, khách hàng, gói thầu, hồ sơ dự thầu", p => p.StartsWith("crm.") || p.StartsWith("tnd.package.")
            || p is Permissions.Tender.DocumentAnalyze or Permissions.Tender.RequirementConfirm or Permissions.Tender.BidEvaluate or Permissions.Tender.PricingView
            || p is Permissions.Core.PartnerView or Permissions.Core.PartnerManage or Permissions.Project.View or Permissions.WorkTask.View or Permissions.Document.View or Permissions.Document.Upload
                or Permissions.Estimate.BoqView or Permissions.Material.View or Permissions.Contract.View or Permissions.Contract.Manage
                or Permissions.Contract.ClauseAnalyze or Permissions.Contract.ClauseConfirm or Permissions.Contract.ObligationManage),
        ("QS", "Dự toán – QS", "BOQ, dự toán, mã chi phí, giá dự thầu", p => p.StartsWith("est.") && !p.EndsWith(".approve") && p != Permissions.Estimate.LegalVerify
            || p is Permissions.Material.View or Permissions.Tender.View or Permissions.Tender.PricingView or Permissions.Tender.PricingManage or Permissions.Tender.RequirementConfirm
                or Permissions.Project.View or Permissions.WorkTask.View or Permissions.Core.PartnerView
                or Permissions.Document.View or Permissions.Document.Upload or Permissions.Rfq.View
                or Permissions.Subcontract.PackageView or Permissions.Subcontract.PackageManage or Permissions.Contract.View
                or Permissions.Bim.View or Permissions.Bim.MappingManage or Permissions.Benchmark.View),
        ("ACCOUNTANT", "Tài chính kế toán", "Công nợ, thanh toán, ngân sách", p => p.StartsWith("fin.") && !p.EndsWith(".approve") || p.StartsWith("pay.") && !p.EndsWith(".approve")
            || p is Permissions.Core.PartnerView or Permissions.Project.View or Permissions.WorkTask.View or Permissions.Document.View or Permissions.Document.Upload or "ctr.contract.view" or "acp.claim.manage"
                or Permissions.Purchase.OrderView or Permissions.Inventory.StockView or Permissions.Equipment.View
                or Permissions.Equipment.Manage // 22/12/2026 (V128): khấu hao, thanh lý, kiểm kê tài sản – cấp thêm cho tenant đang chạy bằng V128
                or Permissions.Acceptance.View or Permissions.Acceptance.ClaimView or Permissions.Acceptance.ClaimCertify
                or Permissions.Report.View or Permissions.Report.Manage or Permissions.Report.DashboardManage or Permissions.Ai.Use
                or Permissions.Benchmark.View or Permissions.Sustainability.View or Permissions.Intelligence.View
            // 18/12/2026: guarantees (issue / extend / release) and final settlement – liquidation of contracts are checked with ctr.contract.manage
            // (no narrower permission exists); closing periods (core.period.manage) – reopening (core.period.reopen) stays with administrators
            || p is Permissions.Contract.Manage or Permissions.Core.PeriodManage),
        // four-eyes: the engineer reports; confirming diaries and verifying progress belongs to the project manager
        ("SITE_ENGINEER", "Kỹ sư công trường", "Nhật ký, khối lượng, sự cố, ảnh hiện trường", p => p.StartsWith("ops.")
            && p is not (Permissions.Construction.DiaryConfirm or Permissions.Construction.ProgressVerify or Permissions.Construction.IssueVerify
                or Permissions.Construction.IssueManage)
            || p is Permissions.Project.View or Permissions.WorkTask.View or Permissions.Document.View or Permissions.Document.Upload or "pur.request.create" or "acp.acceptance.manage" or "inv.stock.view"
                or Permissions.Purchase.RequestView or Permissions.Equipment.View or Permissions.Acceptance.View or Permissions.Bim.View
                or Permissions.Sustainability.View or Permissions.Sustainability.ActivityManage or Permissions.ClientPortal.View
                or Permissions.Intelligence.View or Permissions.Finance.ExpenseView or Permissions.Finance.ExpenseCreate
                or Permissions.WorkTime.Log // V086: engineers type their own hours
                or Permissions.Estimate.BoqView or Permissions.Contract.View), // read only: BOQ, and the contract an acceptance is made against
        // least-privilege role for the procurement pilot agents (assigned to agent identities only; read + draft purchase requests)
        ("AI_AGENT_PROCUREMENT", "AI – Agent mua hàng", "Quyền tối thiểu cho agent mua hàng: đọc vật tư, tồn kho, dự án, chi phí, nhà cung cấp; lập đề nghị mua NHÁP",
            p => p is Permissions.Material.View or Permissions.Inventory.StockView or Permissions.Project.View or Permissions.Finance.LedgerView
                or Permissions.Purchase.RequestView or Permissions.Purchase.RequestCreate or Permissions.Purchase.OrderView or Permissions.Vendor.View
                or Permissions.Core.PartnerView),
        // least-privilege role for the S1 analysis agents (profit protection, field monitoring): read only, no write permission at all
        ("AI_AGENT_ANALYST", "AI – Agent phân tích", "Quyền tối thiểu cho agent phân tích chi phí/hiện trường: chỉ đọc dự án, sổ chi phí, báo cáo chi phí, lợi nhuận",
            p => p is Permissions.Project.View or Permissions.Finance.LedgerView or Permissions.Finance.ReportView or Permissions.Finance.ProfitView
                or Permissions.Finance.BudgetView or Permissions.Material.View),
        // least-privilege role for the S2 contract agent: read contracts/projects; may only PREPARE claim drafts (through a proposal a person confirms)
        ("AI_AGENT_CONTRACT", "AI – Agent hợp đồng", "Quyền tối thiểu cho agent hợp đồng: đọc hợp đồng, điều khoản đã xác nhận, nghĩa vụ, sự kiện; lập hồ sơ khiếu nại NHÁP",
            p => p is Permissions.Contract.View or Permissions.Project.View or Permissions.Contract.ClaimManage),
        // least-privilege role for the S3 financing agent: read the cash flow picture only – it cannot borrow, commit credit, plan or move money
        ("AI_AGENT_FINANCE", "AI – Agent tài chính", "Quyền tối thiểu cho agent tài chính: chỉ đọc dòng tiền, công nợ, tài khoản ngân hàng, kế hoạch chi",
            p => p is Permissions.Finance.CashflowView or Permissions.Finance.PayableView or Permissions.Finance.ReceivableView
                or Permissions.Payment.BankView or Permissions.Payment.PlanView or Permissions.Project.View),
        // least-privilege role for the S4 tender agent: read the package, confirmed requirements, Bid/No-Bid and BOQ – it cannot price, decide or submit
        ("AI_AGENT_TENDER", "AI – Agent đấu thầu", "Quyền tối thiểu cho agent đấu thầu: chỉ đọc gói thầu, yêu cầu đã xác nhận, đánh giá Bid/No-Bid, BOQ",
            p => p is Permissions.Tender.View or Permissions.Estimate.BoqView or Permissions.Core.PartnerView),
        // least-privilege role for the S5 digital-twin agent: read models, WBS/progress, BOQ, budget and ledger – it cannot map, record progress or certify
        ("AI_AGENT_BIM", "AI – Agent Digital Twin", "Quyền tối thiểu cho agent Digital Twin: chỉ đọc mô hình BIM, WBS và tiến độ, BOQ, ngân sách, sổ chi phí dự án",
            p => p is Permissions.Bim.View or Permissions.Project.View or Permissions.Estimate.BoqView or Permissions.Finance.BudgetView
                or Permissions.Finance.LedgerView),
        // least-privilege role for the S6 benchmark agent: read benchmark results, projects, ledger and vendors – it cannot recompute, save, share or consent
        ("AI_AGENT_BENCHMARK", "AI – Agent benchmark", "Quyền tối thiểu cho agent benchmark: chỉ đọc kết quả benchmark, dự án, sổ chi phí, nhà cung cấp",
            p => p is Permissions.Benchmark.View or Permissions.Project.View or Permissions.Finance.LedgerView or Permissions.Vendor.View
                or Permissions.Core.PartnerView),
        // least-privilege role for the S7 sustainability agent: read carbon data, projects, materials and equipment – it cannot record, verify or report
        ("AI_AGENT_ESG", "AI – Agent bền vững", "Quyền tối thiểu cho agent bền vững: chỉ đọc dữ liệu phát thải, dự án, vật tư, thiết bị",
            p => p is Permissions.Sustainability.View or Permissions.Project.View or Permissions.Material.View or Permissions.Equipment.View),
        // least-privilege role for the S9 unified intelligence agent: read the risk/360 layer and the module data it is built from – no write at all
        ("AI_AGENT_INTEL", "AI – Agent tổng hợp", "Quyền tối thiểu cho agent tổng hợp: chỉ đọc đánh giá rủi ro, dự án, lợi nhuận, dòng tiền, hợp đồng, cổng CĐT",
            p => p is Permissions.Intelligence.View or Permissions.Project.View or Permissions.Finance.ProfitView or Permissions.Finance.CashflowView
                or Permissions.Contract.View or Permissions.ClientPortal.View),
        ("ESG_OFFICER", "Phụ trách môi trường – ESG", "Hệ số phát thải, dữ liệu hoạt động, xác minh, mục tiêu và báo cáo ESG nháp",
            p => p.StartsWith("esg.")
            || p is Permissions.Project.View or Permissions.Material.View or Permissions.Equipment.View or Permissions.Inventory.StockView
                or Permissions.Core.PartnerView or Permissions.Document.View or Permissions.Document.Upload or Permissions.Benchmark.View),
        ("VIEWER", "Chỉ xem", "Chỉ xem dữ liệu nghiệp vụ trong phạm vi (không gồm quản trị hệ thống)",
            p => p.EndsWith(".view") && (!p.StartsWith("core.") || p == Permissions.Core.PartnerView) && p != Permissions.Workflow.InstanceView && !p.StartsWith("ai.")
                && p != Permissions.Tender.PricingView
                // sensitive report fields (unit / bid prices) follow the same rule as tnd.pricing.view; the security monitor is administration
                && p != Permissions.Report.SensitiveView && !p.StartsWith("sec.")
                // Đợt 7: group consolidation shows the figures of several companies – given on purpose (DIRECTOR template / administrators)
                && !p.StartsWith("grp.")),
    ];
}

public sealed class Bootstrapper(DatabaseOptions db, SeedOptions seed, IPasswordHasher hasher, ILogger<Bootstrapper> logger)
{
    /// <summary>
    /// Upserts the permission catalogue from code (single source of truth). Permissions introduced by an upgrade are granted
    /// to the matching system roles of every existing tenant (never re-granting what an administrator removed earlier),
    /// missing system roles are created and default approval workflows for new document types are added.
    /// </summary>
    public async Task SyncPermissionsAsync()
    {
        await using var conn = new SqlConnection(db.ConnectionString);
        await conn.OpenAsync();
        var added = new List<string>();
        foreach (var code in Permissions.All().Distinct())
        {
            var parts = code.Split('.');
            var n = await conn.ExecuteAsync("""
                IF NOT EXISTS (SELECT 1 FROM core.Permission WHERE PermissionCode = @code)
                INSERT core.Permission(PermissionCode, ModuleCode, FeatureCode, ActionCode) VALUES (@code, @m, @f, @a)
                """, new { code, m = parts[0], f = parts[1], a = parts[2] });
            if (n > 0) added.Add(code);
        }

        var tenants = (await conn.QueryAsync<(long Id, long AdminId)>("""
            SELECT t.Id, COALESCE((SELECT TOP 1 u.Id FROM core.AppUser u WHERE u.TenantId = t.Id AND u.IsTenantAdmin = 1 ORDER BY u.Id), 0) FROM core.Tenant t
            """)).ToList();
        foreach (var (tenantId, adminId) in tenants)
        {
            if (adminId == 0) continue;
            await using var tx = (SqlTransaction)await conn.BeginTransactionAsync();
            await UpgradeTenantAsync(conn, tx, tenantId, adminId, added);
            await tx.CommitAsync();
        }
        if (added.Count > 0) logger.LogInformation("Registered {Count} new permissions: {Codes}", added.Count, string.Join(", ", added));
    }

    private static async Task UpgradeTenantAsync(SqlConnection conn, SqlTransaction tx, long tenantId, long adminId, IReadOnlyCollection<string> newPermissions)
    {
        var perms = (await conn.QueryAsync<(long Id, string Code)>("SELECT Id, PermissionCode FROM core.Permission", transaction: tx)).ToList();
        foreach (var (code, name, desc, includes) in RoleTemplates.All)
        {
            var roleId = await conn.ExecuteScalarAsync<long?>(
                "SELECT Id FROM core.Role WHERE TenantId = @tenantId AND RoleCode = @code AND IsDeleted = 0", new { tenantId, code }, tx);
            if (roleId is null)
            {
                await CreateRoleAsync(conn, tx, tenantId, adminId, code, name, desc, perms.Where(p => includes(p.Code)));
                continue;
            }
            foreach (var p in perms.Where(p => newPermissions.Contains(p.Code) && includes(p.Code)))
                await conn.ExecuteAsync("""
                    IF NOT EXISTS (SELECT 1 FROM core.RolePermission WHERE RoleId = @roleId AND PermissionId = @pid)
                    INSERT core.RolePermission(TenantId, RoleId, PermissionId, CreatedBy) VALUES (@tenantId, @roleId, @pid, @adminId)
                    """, new { tenantId, roleId, pid = p.Id, adminId }, tx);
        }
        var directorRoleId = await conn.ExecuteScalarAsync<long>(
            "SELECT Id FROM core.Role WHERE TenantId = @tenantId AND RoleCode = N'DIRECTOR' AND IsDeleted = 0", new { tenantId }, tx);
        foreach (var (wfCode, wfName, docType, stepName) in DefaultWorkflows)
        {
            if (await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM wf.WorkflowDefinition WHERE TenantId = @tenantId AND DocumentType = @docType",
                    new { tenantId, docType }, tx) > 0) continue;
            var defId = await conn.ExecuteScalarAsync<long>("""
                INSERT wf.WorkflowDefinition(TenantId, WorkflowCode, WorkflowName, DocumentType, Priority, VersionNo, IsActive, CreatedBy)
                OUTPUT inserted.Id VALUES (@tenantId, @wfCode, @wfName, @docType, 0, 1, 1, @adminId)
                """, new { tenantId, wfCode, wfName, docType, adminId }, tx);
            await conn.ExecuteAsync("""
                INSERT wf.WorkflowStep(TenantId, DefinitionId, StepNo, StepName, ApprovalMode, ApproverType, ApproverRoleId, SlaHours, AllowDelegate, CreatedBy)
                VALUES (@tenantId, @defId, 1, @stepName, N'ANY', N'ROLE', @directorRoleId, 48, 1, @adminId)
                """, new { tenantId, defId, stepName, directorRoleId, adminId }, tx);
        }
    }

    /// <summary>Default single-step approval (Ban lãnh đạo) per document type; tenants re-design them in Quy trình phê duyệt.</summary>
    private static readonly (string Code, string Name, string DocumentType, string StepName)[] DefaultWorkflows =
    [
        ("PROJECT_ACTIVATION", "Phê duyệt kích hoạt dự án", DocumentTypes.ProjectActivation, "Ban lãnh đạo phê duyệt"),
        ("QUOTE_AWARD", "Phê duyệt chọn nhà cung cấp", DocumentTypes.QuoteAward, "Ban lãnh đạo phê duyệt kết quả chọn thầu"),
        ("TENDER_PRICE", "Phê duyệt giá dự thầu", DocumentTypes.TenderPrice, "Ban lãnh đạo phê duyệt giá dự thầu"),
        ("PURCHASE_REQUEST", "Phê duyệt đề nghị mua hàng", DocumentTypes.PurchaseRequest, "Ban lãnh đạo phê duyệt đề nghị mua"),
        ("PURCHASE_ORDER", "Phê duyệt đơn mua hàng", DocumentTypes.PurchaseOrder, "Ban lãnh đạo phê duyệt đơn mua hàng"),
        ("CONTRACT", "Phê duyệt hợp đồng", DocumentTypes.Contract, "Ban lãnh đạo phê duyệt hợp đồng"),
        ("VARIATION", "Phê duyệt phát sinh hợp đồng", DocumentTypes.Variation, "Ban lãnh đạo phê duyệt phát sinh"),
        ("ACCEPTANCE", "Phê duyệt biên bản nghiệm thu khối lượng", DocumentTypes.Acceptance, "Ban lãnh đạo phê duyệt nghiệm thu"),
        ("PAYMENT_CLAIM", "Phê duyệt hồ sơ thanh toán", DocumentTypes.PaymentClaim, "Ban lãnh đạo phê duyệt hồ sơ thanh toán"),
        ("PAYMENT_PLAN", "Phê duyệt kế hoạch thanh toán tuần", DocumentTypes.PaymentPlan, "Ban lãnh đạo phê duyệt kế hoạch chi"),
        ("BUDGET", "Phê duyệt ngân sách dự án", DocumentTypes.Budget, "Ban lãnh đạo phê duyệt ngân sách"),
        ("FINAL_SETTLEMENT", "Phê duyệt quyết toán – thanh lý hợp đồng", DocumentTypes.FinalSettlement, "Ban lãnh đạo phê duyệt quyết toán"),
        ("CONTRACT_CLAIM", "Phê duyệt khiếu nại hợp đồng trước khi gửi", DocumentTypes.ContractClaim, "Ban lãnh đạo phê duyệt hồ sơ khiếu nại"),
        ("SUPPLIER_PAYMENT", "Phê duyệt đề nghị tạm ứng / thanh toán / quyết toán nhà cung cấp", DocumentTypes.SupplierPayment, "Ban lãnh đạo phê duyệt đề nghị chi"),
        ("CONTRACT_APPENDIX", "Phê duyệt phụ lục điều chỉnh giá hợp đồng nguyên tắc", DocumentTypes.ContractAppendix, "Ban lãnh đạo phê duyệt phụ lục"),
        ("EXPENSE_REQUEST", "Phê duyệt phiếu yêu cầu thanh toán chi phí", DocumentTypes.ExpenseRequest, "Ban lãnh đạo phê duyệt chi phí"),
        ("BOQ_MAPPING", "Phê duyệt liên kết BOQ thương mại – thi công", DocumentTypes.BoqMapping, "Ban lãnh đạo phê duyệt liên kết thương mại – thi công"),
        ("COST_SETTLEMENT", "Phê duyệt quyết toán / mở lại quyết toán chi phí WBS", DocumentTypes.CostSettlement, "Ban lãnh đạo phê duyệt quyết toán chi phí"),
        ("ESTIMATE_VERSION", "Phê duyệt phiên bản dự toán", DocumentTypes.EstimateVersion, "Ban lãnh đạo phê duyệt phiên bản dự toán"),
        ("BID_FLOOR", "Phê duyệt giá sàn / ngoại lệ giá sàn gói thầu", DocumentTypes.BidFloor, "Ban lãnh đạo phê duyệt giá sàn"),
        ("BID_DECISION", "Phê duyệt quyết định dự thầu / không dự thầu", DocumentTypes.BidDecision, "Ban lãnh đạo phê duyệt quyết định dự thầu"),
        ("COST_ESTIMATE", "Phê duyệt dự toán chi phí", DocumentTypes.CostEstimate, "Ban lãnh đạo phê duyệt dự toán"),
        // V086: weekly timesheet; tenants re-design it as a multi-level chain (line manager → department head …) in Quy trình phê duyệt
        ("TIMESHEET", "Phê duyệt bảng giờ công tuần", DocumentTypes.Timesheet, "Ban lãnh đạo phê duyệt bảng giờ công"),
        // Export Security Pipeline (V091): exports an export policy marks "require approval"
        ("EXPORT_REQUEST", "Phê duyệt xuất tài liệu", DocumentTypes.ExportRequest, "Ban lãnh đạo phê duyệt xuất tài liệu"),
        // V098: a stock count with differences is approved before the adjustment is posted (the storekeeper never adjusts the books alone)
        ("STOCK_COUNT", "Phê duyệt kết quả kiểm kê có chênh lệch", DocumentTypes.StockCount, "Ban lãnh đạo phê duyệt điều chỉnh kiểm kê"),
        // D6-04 (V125): site attendance of a crew; tenants usually re-design it (chỉ huy trưởng → ban lãnh đạo) in Quy trình phê duyệt
        ("CREW_ATTENDANCE", "Phê duyệt bảng chấm công hiện trường", DocumentTypes.CrewAttendance, "Ban lãnh đạo phê duyệt bảng chấm công"),
        // D6-03 (V123): project change requests (scope / schedule) and schedule baselines
        ("PROJECT_CHANGE_REQUEST", "Phê duyệt yêu cầu thay đổi phạm vi / tiến độ dự án", DocumentTypes.ProjectChangeRequest, "Ban lãnh đạo phê duyệt thay đổi"),
        ("WBS_BASELINE", "Phê duyệt baseline tiến độ dự án", DocumentTypes.WbsBaseline, "Ban lãnh đạo phê duyệt baseline"),
    ];

    private static async Task<long> CreateRoleAsync(SqlConnection conn, SqlTransaction tx, long tenantId, long adminId, string code, string name, string desc,
        IEnumerable<(long Id, string Code)> perms)
    {
        var roleId = await conn.ExecuteScalarAsync<long>(
            "INSERT core.Role(TenantId, RoleCode, RoleName, Description, IsSystem, CreatedBy) OUTPUT inserted.Id VALUES (@tenantId, @code, @name, @desc, 1, @adminId)",
            new { tenantId, code, name, desc, adminId }, tx);
        foreach (var p in perms)
            await conn.ExecuteAsync("INSERT core.RolePermission(TenantId, RoleId, PermissionId, CreatedBy) VALUES (@tenantId, @roleId, @pid, @adminId)",
                new { tenantId, roleId, pid = p.Id, adminId }, tx);
        return roleId;
    }

    public async Task SeedFirstTenantAsync()
    {
        if (!seed.Enabled) return;
        await using var conn = new SqlConnection(db.ConnectionString);
        await conn.OpenAsync();
        if (await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.Tenant") > 0) { await SeedHostsAsync(conn); return; }
        if (string.IsNullOrWhiteSpace(seed.AdminPassword) || seed.AdminPassword.Length < 10)
            throw new InvalidOperationException("Seed:AdminPassword must be configured (≥ 10 chars) to bootstrap the first tenant.");

        await using var tx = (SqlTransaction)await conn.BeginTransactionAsync();
        var tenantId = await conn.ExecuteScalarAsync<long>("INSERT core.Tenant(TenantCode, TenantName) OUTPUT inserted.Id VALUES (@TenantCode, @TenantName)", seed, tx);
        var vnd = await conn.ExecuteScalarAsync<long>("SELECT Id FROM core.Currency WHERE CurrencyCode = 'VND'", transaction: tx);
        var companyId = await conn.ExecuteScalarAsync<long>(
            "INSERT core.Company(TenantId, CompanyCode, CompanyName, BaseCurrencyId) OUTPUT inserted.Id VALUES (@tenantId, @CompanyCode, @CompanyName, @vnd)",
            new { tenantId, seed.CompanyCode, seed.CompanyName, vnd }, tx);
        var adminId = await conn.ExecuteScalarAsync<long>("""
            INSERT core.AppUser(TenantId, UserName, Email, NormalizedEmail, PasswordHash, FullName, UserType, DefaultCompanyId, IsTenantAdmin, MustChangePassword)
            OUTPUT inserted.Id VALUES (@tenantId, @user, @email, UPPER(@email), @hash, N'Quản trị hệ thống', N'INTERNAL', @companyId, 1, 0)
            """, new { tenantId, user = seed.AdminUserName, email = seed.AdminEmail, hash = hasher.Hash(seed.AdminPassword), companyId }, tx);
        await conn.ExecuteAsync("INSERT core.UserCompany(TenantId, UserId, CompanyId, IsDefault) VALUES (@tenantId, @adminId, @companyId, 1)", new { tenantId, adminId, companyId }, tx);
        await CreateTenantDefaultsAsync(conn, tx, tenantId, adminId);
        await tx.CommitAsync();
        logger.LogWarning("Bootstrapped tenant {Tenant} with admin user {User}. Change the admin password and disable Seed:Enabled.", seed.TenantCode, seed.AdminUserName);
        await SeedHostsAsync(conn);
    }

    /// <summary>Maps Seed:Hosts to the seeded tenant when the host is not mapped yet (never moves a host of another tenant).</summary>
    private async Task SeedHostsAsync(SqlConnection conn)
    {
        foreach (var raw in seed.Hosts)
        {
            if (Conbase.Application.Auth.TenantSiteResolver.NormalizeHost(raw) is not { } host) continue;
            await conn.ExecuteAsync("""
                INSERT core.TenantHost(TenantId, HostName)
                SELECT t.Id, @host FROM core.Tenant t
                WHERE t.TenantCode = @code AND NOT EXISTS (SELECT 1 FROM core.TenantHost WHERE HostName = @host)
                """, new { host, code = seed.TenantCode });
        }
    }

    /// <summary>System roles + default approval workflows for a new tenant.</summary>
    public static Task CreateTenantDefaultsAsync(SqlConnection conn, SqlTransaction tx, long tenantId, long adminId) =>
        UpgradeTenantAsync(conn, tx, tenantId, adminId, []);
}
