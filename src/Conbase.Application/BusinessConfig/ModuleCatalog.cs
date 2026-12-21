using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.BusinessConfig;

/// <summary>
/// A business module that a tenant can switch off (design 05 §3). <see cref="Controllers"/> are the API controllers (class names) whose every
/// endpoint belongs to the module – the server gate (Api ModuleGateFilter) maps a request to its module through its controller, so nested routes
/// such as /api/projects/{id}/budgets follow the controller that serves them and no route prefix can slip through. <see cref="WebPaths"/> are the
/// menu paths (web) hidden while the module is off. <see cref="DocumentTypes"/> are the approval document types counted as "open documents"
/// (pending approvals) before switching the module off.
/// </summary>
public sealed record ModuleDefinition(
    string Key, string Name, string Group, bool IsCore, string Description,
    IReadOnlyList<string> Controllers, IReadOnlyList<string> WebPaths, IReadOnlyList<string> DocumentTypes, IReadOnlyList<string> DependsOn);

/// <summary>
/// Static module catalogue (design 05 §3). Core modules (Quản trị, Dự án, Đối tác, Phê duyệt) cannot be switched off. Every API controller is
/// listed in exactly one module – enforced by a unit test, so a new controller cannot be added without deciding its module.
/// Settings: core.Setting key <c>module.&lt;key&gt;.enabled</c> ("true" / "false"), tenant level (CompanyId NULL) with an optional company override.
/// No row = enabled (behaviour of tenants that never configured anything is unchanged).
/// </summary>
public static class ModuleCatalog
{
    public const string SettingPrefix = "module.";
    public const string SettingSuffix = ".enabled";
    public static string SettingKey(string moduleKey) => SettingPrefix + moduleKey + SettingSuffix;

    public static readonly IReadOnlyList<ModuleDefinition> All =
    [
        // ---------------------------------------------------------------- core (cannot be switched off)
        new("admin", "Quản trị hệ thống", "Hệ thống", true,
            "Công ty, người dùng, vai trò, nhật ký, kỳ kế toán, bảo mật, tích hợp, thông báo, cấu hình doanh nghiệp.",
            ["CompaniesController", "BranchesController", "DepartmentsController", "UsersController", "RolesController", "AuditController",
             "FiscalPeriodsController", "LookupsController", "AuthController", "SecurityController", "SecurityMonitorController",
             "ExportSecurityController", "SignedDownloadController", "WatermarkController", "HrOnlineController", "DashboardController",
             "NotificationsController", "MyPreferencesController", "PushController", "BusinessConfigController",
             "CustomFieldsController", "StatusLabelsController", // Đợt 7: custom fields (values follow the source document's permission), status labels
             "SitePolicyController"], // D6-04: company site policy (acceptance quantity cap, piece-rate crew labour)
            [], [DocumentTypes.ExportRequest], []),
        new("projects", "Dự án", "Thi công", true,
            "Hồ sơ dự án, thành viên, WBS, mẫu WBS, tài liệu dự án, vòng đời dự án (Change Request, baseline, đóng dự án, hoàn công, bàn giao).",
            ["ProjectsController", "WbsBuilderController", "WbsTemplatesController", "DocumentsController",
             "ProjectLifecycleController"], // D6-03
            [], [DocumentTypes.ProjectActivation, DocumentTypes.ProjectChangeRequest, DocumentTypes.WbsBaseline], []),
        // materials are a shared catalogue (estimating, purchasing and stock all read it): kept with partners so no module loses it
        new("partners", "Đối tác & danh mục dùng chung", "Danh mục", true,
            "Chủ đầu tư, khách hàng, đối tác; danh mục vật tư dùng chung.",
            ["PartnersController", "MaterialsController"],
            [], [], []),
        new("workflow", "Phê duyệt & quy trình", "Tổng quan", true,
            "Quy trình duyệt, phiếu chờ duyệt, ủy quyền, trung tâm quy trình.",
            ["WorkflowController", "ProcessCenterController"],
            [], [], []),

        // ---------------------------------------------------------------- optional modules
        new("sales", "Kinh doanh – đấu thầu", "Kinh doanh", false,
            "Cơ hội kinh doanh, gói thầu, phân tích hồ sơ mời thầu, giá dự thầu.",
            ["CrmController", "TendersController", "TenderIntelligenceController"],
            ["/crm", "/tenders"], [DocumentTypes.TenderPrice, DocumentTypes.BidFloor, DocumentTypes.BidDecision], []),
        new("estimation", "Dự toán – BOQ", "Thi công", false,
            "Hồ sơ dự toán, BOQ, thư viện định mức / đơn giá, mẫu tổng hợp kinh phí, liên kết BOQ.",
            ["EstimateFilesController", "BoqSheetController", "FormulasController", "BoqAnalysisController", "InternalEstimateController",
             "EstimateReviewController", "CalcTemplatesController", "EstimateLibraryController", "BoqsController", "EstimatesController",
             "BoqIntelligenceController", "BoqMappingController"],
            ["/boqs", "/estimate-files", "/est-library", "/est-calc-templates"],
            [DocumentTypes.EstimateVersion, DocumentTypes.CostEstimate, DocumentTypes.BoqMapping, DocumentTypes.EstimateAdjustment], []),
        new("contracts", "Hợp đồng", "Kinh doanh", false,
            "Hợp đồng đầu vào / đầu ra, phát sinh, bảo lãnh, phụ lục giá, gói thầu phụ, quyết toán – thanh lý, điều khoản.",
            ["ContractsController", "GuaranteesController", "PriceAppendicesController", "VariationsController", "WorkPackagesController",
             "ContractReconciliationController", "ContractFinanceController", "SettlementsController", "ContractIntelligenceController"],
            ["/contracts", "/guarantees", "/work-packages"],
            [DocumentTypes.Contract, DocumentTypes.Variation, DocumentTypes.FinalSettlement, DocumentTypes.ContractClaim, DocumentTypes.ContractAppendix], []),
        new("acceptance", "Nghiệm thu – hồ sơ thanh toán", "Kinh doanh", false,
            "Nghiệm thu khối lượng, hồ sơ / đề nghị thanh toán chủ đầu tư và thầu phụ.",
            ["AcceptancesController", "PaymentClaimsController"],
            ["/acceptances", "/payment-claims"], [DocumentTypes.Acceptance, DocumentTypes.PaymentClaim], ["contracts"]),
        new("procurement", "Mua hàng", "Mua hàng", false,
            "Đề nghị mua, kế hoạch mua, yêu cầu báo giá, đơn hàng, giao hàng, nhà cung cấp, cổng nhà cung cấp, đề nghị thanh toán NCC.",
            ["PurchaseRequestsController", "PurchaseOrdersController", "PurchasePlansController", "PoMatchingController", "DeliveriesController",
             "RfqsController", "VendorsController", "PortalController", "PublicController", "SupplierPaymentRequestsController"],
            ["/purchase-requests", "/purchase-plans", "/rfqs", "/purchase-orders", "/po-matching", "/supplier-payments", "/vendors"],
            [DocumentTypes.PurchaseRequest, DocumentTypes.PurchaseOrder, DocumentTypes.QuoteAward, DocumentTypes.SupplierPayment], []),
        // stock can be kept without purchasing (receipts from other sources, issues to site): no hard dependency
        new("inventory", "Kho công trình", "Kho", false,
            "Kho, nhập / xuất / chuyển kho, kiểm kê, biên bản sai lệch giao nhận.",
            ["WarehousesController", "StockDocumentsController", "StockCountsController", "InventoryReportsController", "ReceiptDiscrepanciesController"],
            ["/warehouses", "/pending-receipts", "/receipt-discrepancies", "/stock-documents", "/stock-counts"], [DocumentTypes.StockCount], []),
        new("equipment", "Thiết bị – tài sản", "Tài sản", false,
            "Danh sách tài sản / thiết bị, kiểm kê tài sản, khấu hao.",
            ["EquipmentController", "AssetCountsController", "EquipmentDepreciationController"],
            ["/equipment", "/asset-counts", "/equipment-depreciation"], [], []),
        new("site", "Hiện trường – chất lượng – an toàn", "Thi công", false,
            "Nhật ký công trường, khối lượng thực hiện, kiểm tra chất lượng, ITP / điểm dừng, NCR, an toàn, sự cố, vấn đề hiện trường.",
            ["ProjectOperationsController", "ProgressEntriesController", "SiteDiariesController", "QualitySafetyController", "FieldIntelligenceController",
             "CrewsController", "CrewAttendanceController", // D6-04: crews, shifts, site attendance
             "ItpController"], // D6-05: ITP / hold points (V127)
            [], [DocumentTypes.CrewAttendance], []),
        new("finance", "Tài chính – công nợ", "Kế toán & tài chính", false,
            "Ngân sách, chi phí dự án, công nợ, hóa đơn, phiếu thu / chi, ngân hàng, kế hoạch chi, lệnh chi, dòng tiền.",
            ["PayablesController", "ReceivablesController", "ApInvoicesController", "ArInvoicesController", "ReceiptVouchersController",
             "CashVouchersController", "CashCountsController", "BankAccountsController", "PaymentPlansController", "PaymentOrdersController",
             "BudgetsController", "CostControlController", "CostSettlementController", "ExpenseRequestsController", "BankConnectionsController",
             "SePayWebhookController", "BankStatementsController", "ProjectLedgerController", "CostAllocationController",
             "CostIntelligenceController", "CashflowController"],
            ["/payment-plans", "/payment-orders", "/payables", "/receivables", "/ap-invoices", "/ar-invoices", "/receipt-vouchers",
             "/bank-accounts", "/cashflow", "/expense-requests"],
            [DocumentTypes.PaymentPlan, DocumentTypes.Budget, DocumentTypes.ExpenseRequest, DocumentTypes.CostSettlement], []),
        new("accounting", "Sổ sách kế toán", "Sổ sách kế toán", false,
            "Sổ nhật ký chung, sổ cái, kết chuyển, báo cáo tài chính, tờ khai thuế, tỷ giá.",
            ["GlController", "TaxReturnsController"],
            ["/gl"], [], []),
        new("work", "Quản lý công việc", "Thi công", false,
            "Công việc, Gantt, lịch, khối lượng công việc, bảng giờ công, mẫu và lặp công việc.",
            ["WorkAiController", "WorkLinksController", "WorkManagementController", "GanttController", "WorkTemplatesController",
             "WorkRecurrencesController", "WorkPlanController", "WorkCalendarController", "TimesheetController",
             "WorkOrdersController"], // D6-04: work orders (tasks with an assigned BOQ quantity)
            ["/work-management"], [DocumentTypes.Timesheet], []),
        new("reporting", "Báo cáo – phân tích", "Phân tích & AI", false,
            "Report Studio, báo cáo, bảng điều khiển động, điều hành tổng hợp, benchmark, hợp nhất số liệu tập đoàn.",
            ["AnalyticsController", "ReportsController", "DashboardsController", "StudioModelController", "StudioQueryController",
             "StudioReportsController", "StudioDashboardsController", "StudioAiController", "StudioTemplatesController", "StudioExportsController",
             "StudioSchedulesController", "StudioInsightsController", "UnifiedIntelligenceController", "BenchmarkController",
             "GroupController"], // Đợt 7: group consolidation (read-only report)
            ["/intelligence", "/studio", "/dashboards", "/reports", "/benchmark", "/group"], [], []),
        new("ai", "Trợ lý AI", "Phân tích & AI", false,
            "Trợ lý AI, đề xuất AI, điều hành agent, chính sách tự động.",
            ["AiController", "AiAdminController", "AiOsController", "AutonomyPolicyController"],
            ["/ai", "/admin/ai"], [], []),
        new("bim", "BIM", "Thi công", false,
            "Mô hình BIM, liên kết mô hình – WBS – BOQ.",
            ["BimController"],
            [], [], []),
        new("esg", "Phát triển bền vững (ESG)", "Phân tích & AI", false,
            "Hệ số phát thải, dữ liệu hoạt động, báo cáo ESG.",
            ["CarbonController"],
            ["/sustainability"], [], []),
        new("client_portal", "Cổng chủ đầu tư", "Kinh doanh", false,
            "Cổng thông tin cho chủ đầu tư: nội dung công bố, xin ý kiến phê duyệt.",
            ["ClientPortalController", "ProjectClientPortalController"],
            [], [], []),
    ];

    private static readonly Dictionary<string, ModuleDefinition> ByKey = All.ToDictionary(m => m.Key, StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, ModuleDefinition> ByController =
        All.SelectMany(m => m.Controllers.Select(c => (c, m))).ToDictionary(x => x.c, x => x.m, StringComparer.Ordinal);

    public static ModuleDefinition? Find(string key) => ByKey.GetValueOrDefault(key);

    /// <summary>The module an API controller belongs to (null: not catalogued – the unit test keeps this empty).</summary>
    public static ModuleDefinition? OfController(string controllerTypeName) => ByController.GetValueOrDefault(controllerTypeName);

    /// <summary>"true" / "false" stored in core.Setting; anything else (or no row) means enabled.</summary>
    public static bool? ParseEnabled(string? value) =>
        value is null ? null
        : value.Trim().Equals("false", StringComparison.OrdinalIgnoreCase) ? false
        : value.Trim().Equals("true", StringComparison.OrdinalIgnoreCase) ? true
        : null;
}

/// <summary>Đợt 5: an API of a module the tenant (or company) switched off – 403 MODULE_DISABLED, data untouched.</summary>
public sealed class ModuleDisabledException(ModuleDefinition module)
    : AppException("MODULE_DISABLED", $"Phân hệ \"{module.Name}\" đang tắt cho doanh nghiệp / công ty này. Dữ liệu vẫn được giữ nguyên; quản trị viên có thể bật lại trong Cấu hình doanh nghiệp.", 403)
{
    public ModuleDefinition Module { get; } = module;
}
