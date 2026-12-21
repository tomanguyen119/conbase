using Conbase.Domain;

namespace Conbase.Application.Processes;

/// <summary>A status of the documents of a step. <paramref name="Pending"/> = the document still waits for someone (counted as "đang chờ xử lý").</summary>
public sealed record ProcessStatusDef(string Code, string Label, bool Pending = false);

/// <summary>A control rule the server enforces on the step: <paramref name="Code"/> is an error code the application really throws (checked by a test).</summary>
public sealed record ProcessRuleDef(string Code, string Text);

/// <summary>
/// One step of a business process (Đợt 3 – Business Process Center, docs/conbase-audit/03_BUSINESS_PROCESS_CENTER.md). Static definition only: counts come
/// from the business tables through a fixed query keyed by <see cref="Key"/> (ProcessMetricsRepository); nothing about documents is stored here.
/// </summary>
public sealed record ProcessStepDef
{
    public required string Key { get; init; }
    /// <summary>Module the step belongs to (a step can also be shown in another module's diagram).</summary>
    public required string Module { get; init; }
    public required string Name { get; init; }
    public required string Purpose { get; init; }
    /// <summary>False = the system has no document for this step yet: drawn as "chưa hỗ trợ", never with counts.</summary>
    public bool Supported { get; init; } = true;
    public string[] Roles { get; init; } = [];
    public string[] Inputs { get; init; } = [];
    public string[] Outputs { get; init; } = [];
    /// <summary>Approval workflow document type (wf.WorkflowDefinition.DocumentType), when the document goes through the approval engine.</summary>
    public string? DocType { get; init; }
    /// <summary>Permissions that let a user see the step; the first one the user holds gives the data scope (same order as the list endpoint).</summary>
    public string[] ViewPermissions { get; init; } = [];
    /// <summary>Permissions of the people who prepare / process the document (used to list the tenant's roles that hold them).</summary>
    public string[] ActPermissions { get; init; } = [];
    /// <summary>Company-level data (ledger, tax returns): visible only with a whole-company scope, as the list endpoint requires.</summary>
    public bool CompanyLevel { get; init; }
    /// <summary>False = the documents have no project dimension: the project filter does not apply (the counts are company-wide).</summary>
    public bool ProjectFilter { get; init; } = true;
    /// <summary>Web list of the documents; "{projectId}" is replaced by the selected project (the route is only usable with one).</summary>
    public string? ListRoute { get; init; }
    /// <summary>API list endpoint whose total the counts equal (tests compare them); "{projectId}" as above.</summary>
    public string? ListApi { get; init; }
    /// <summary>Query parameter of <see cref="ListApi"/> that filters the counted column.</summary>
    public string ListStatusParam { get; init; } = "status";
    /// <summary>True when <see cref="ListApi"/> takes a projectId query parameter.</summary>
    public bool ListApiProjectParam { get; init; }
    /// <summary>Document type of the trace (level 4) for documents of this step.</summary>
    public string? TraceType { get; init; }
    public ProcessStatusDef[] Statuses { get; init; } = [];
    public ProcessRuleDef[] Rules { get; init; } = [];
}

public sealed record ProcessPlacement(string Step, int Col, int Row);
public sealed record ProcessEdgeDef(string From, string To, string? Label = null);

public sealed record ProcessModuleDef
{
    public required string Key { get; init; }
    public required string Name { get; init; }
    public required string Description { get; init; }
    /// <summary>Position in the value chain (level 1); link-only modules come after it.</summary>
    public int Order { get; init; }
    public ProcessPlacement[] Steps { get; init; } = [];
    public ProcessEdgeDef[] Edges { get; init; } = [];
    /// <summary>Modules without a level-2 diagram (BIM, Carbon, Reports, AI): a link to their screen, visible with any of <see cref="LinkPermissions"/>.</summary>
    public string? LinkRoute { get; init; }
    public string[] LinkPermissions { get; init; } = [];
    public bool LinkOnly => LinkRoute is not null;
}

/// <summary>The value chain of the company and the process of each module – the single source of the process center and of docs/conbase-audit/workflows.</summary>
public static class ProcessCatalog
{
    // ---- statuses shared by several documents
    private static ProcessStatusDef S(string code, string label, bool pending = false) => new(code, label, pending);
    private static readonly ProcessStatusDef Draft = S("DRAFT", "Nháp", true);
    private static readonly ProcessStatusDef Pending = S("PENDING_APPROVAL", "Chờ duyệt", true);
    private static readonly ProcessStatusDef Approved = S("APPROVED", "Đã duyệt");
    private static readonly ProcessStatusDef Rejected = S("REJECTED", "Từ chối");
    private static readonly ProcessStatusDef Cancelled = S("CANCELLED", "Đã hủy");
    private static readonly ProcessStatusDef Posted = S("POSTED", "Đã ghi sổ");
    private static ProcessStatusDef[] Approval => [Draft, Pending, Approved, Rejected, Cancelled];
    private static ProcessStatusDef[] StockDoc => [Draft, Posted, Cancelled];
    private static ProcessRuleDef R(string code, string text) => new(code, text);

    private const string Project = Permissions.Project.View;

    public static readonly IReadOnlyList<ProcessStepDef> Steps =
    [
        // ---------------------------------------------------------------- CRM / Đấu thầu
        new()
        {
            Key = "sales.opportunity", Module = "sales", Name = "Cơ hội kinh doanh", Purpose = "Theo dõi cơ hội từ khi tiếp cận khách hàng đến khi thắng / thua.",
            Roles = ["Kinh doanh", "Ban giám đốc"], Inputs = ["Thông tin khách hàng / chủ đầu tư"], Outputs = ["Cơ hội (giai đoạn, giá trị, xác suất)", "Gói thầu"],
            ViewPermissions = [Permissions.Crm.View], ActPermissions = [Permissions.Crm.Manage], ProjectFilter = false,
            ListRoute = "/crm", ListApi = "/api/crm/opportunities", ListStatusParam = "stage",
            Statuses = [S("LEAD", "Tiềm năng", true), S("QUALIFIED", "Đã đánh giá", true), S("PROPOSAL", "Đề xuất", true), S("TENDERING", "Đang dự thầu", true),
                S("NEGOTIATION", "Đàm phán", true), S("WON", "Thắng"), S("LOST", "Thua"), S("CANCELLED", "Đã hủy")],
            Rules = [R("OPPORTUNITY_TENDER_ACTIVE", "Không đóng cơ hội khi còn gói thầu đang thực hiện."), R("OPPORTUNITY_CLOSED", "Cơ hội đã đóng không sửa được.")],
        },
        new()
        {
            Key = "sales.bid-plan", Module = "sales", Name = "Kế hoạch đấu thầu / HSMT", Supported = false,
            Purpose = "Kế hoạch lựa chọn nhà thầu và hồ sơ mời thầu do doanh nghiệp phát hành – hệ thống chưa có chứng từ này.",
        },
        new()
        {
            Key = "sales.tender", Module = "sales", Name = "Gói thầu & giá dự thầu", Purpose = "Chuẩn bị hồ sơ dự thầu, trình duyệt giá, nộp thầu và ghi kết quả.",
            Roles = ["Phòng dự thầu", "Ban giám đốc"], Inputs = ["Cơ hội", "Hồ sơ mời thầu của chủ đầu tư", "BOQ / dự toán dự thầu"], Outputs = ["Giá dự thầu đã duyệt", "Kết quả thầu", "Hợp đồng chủ đầu tư"],
            DocType = DocumentTypes.TenderPrice, ViewPermissions = [Permissions.Tender.View], ActPermissions = [Permissions.Tender.Manage], ProjectFilter = false,
            ListRoute = "/tenders", ListApi = "/api/tenders",
            Statuses = [S("PREPARING", "Đang chuẩn bị", true), S("PRICE_APPROVAL", "Chờ duyệt giá", true), S("SUBMITTED", "Đã nộp", true), S("OPENED", "Đã mở thầu", true),
                S("WON", "Trúng thầu"), S("LOST", "Trượt thầu"), Cancelled],
            Rules = [R("PRICE_NOT_APPROVED", "Chỉ nộp thầu khi giá dự thầu đã được duyệt."), R("TENDER_CLOSED", "Gói thầu đã đóng không sửa được."),
                R("TENDER_NOT_WON", "Chỉ lập hợp đồng chủ đầu tư từ gói thầu đã trúng.")],
        },

        // ---------------------------------------------------------------- Hợp đồng
        new()
        {
            Key = "contract.negotiation", Module = "contract", Name = "Đàm phán hợp đồng", Supported = false,
            Purpose = "Biên bản đàm phán, các vòng điều chỉnh điều khoản trước khi ký – hệ thống chưa có chứng từ này.",
        },
        new()
        {
            Key = "contract.contract", Module = "contract", Name = "Hợp đồng", Purpose = "Hợp đồng chủ đầu tư, thầu phụ, cung cấp, dịch vụ, thuê thiết bị: giá trị, điều khoản thanh toán, tạm ứng, giữ lại.",
            Roles = ["Phòng hợp đồng", "Ban giám đốc"], Inputs = ["Kết quả thầu / kết quả chọn nhà cung cấp", "BOQ hợp đồng"], Outputs = ["Hợp đồng hiệu lực", "Chi phí cam kết (hợp đồng chi)"],
            DocType = DocumentTypes.Contract, ViewPermissions = [Permissions.Contract.View], ActPermissions = [Permissions.Contract.Manage, Permissions.Contract.Approve],
            ListRoute = "/contracts", ListApi = "/api/contracts", ListApiProjectParam = true, TraceType = TraceTypes.Contract,
            Statuses = [Draft, Pending, S("ACTIVE", "Đang hiệu lực"), S("SUSPENDED", "Tạm dừng"), S("COMPLETED", "Hoàn thành"), S("LIQUIDATED", "Đã thanh lý"),
                S("TERMINATED", "Chấm dứt"), Cancelled],
            Rules = [R("DUPLICATE_CONTRACT_NO", "Số hợp đồng không trùng."), R("TENDER_NOT_WON", "Hợp đồng chủ đầu tư từ gói thầu phải là gói đã trúng."),
                R("AWARD_NOT_APPROVED", "Hợp đồng từ kết quả chọn nhà cung cấp chưa duyệt bị chặn."), R("PROJECT_NOT_OPEN", "Dự án phải đang thực hiện."),
                R("BUDGET_EXCEEDED", "Chi phí cam kết vượt ngân sách bị chặn khi dự án đặt quy tắc chặn vượt ngân sách."),
                R("WBS_SETTLED", "Không ghi thêm chi phí vào hạng mục / dự án đã quyết toán chi phí.")],
        },
        new()
        {
            Key = "contract.variation", Module = "contract", Name = "Phát sinh / phụ lục", Purpose = "Phát sinh tăng giảm giá trị hợp đồng, duyệt rồi lập phụ lục; chỉ ghi phần chênh lệch.",
            Roles = ["Phòng hợp đồng", "Chỉ huy trưởng"], Inputs = ["Hợp đồng đang hiệu lực"], Outputs = ["Giá trị hợp đồng sau phát sinh", "Phụ lục"],
            DocType = DocumentTypes.Variation, ViewPermissions = [Permissions.Contract.View], ActPermissions = [Permissions.Contract.Manage, Permissions.Contract.VariationApprove],
            ListRoute = "/contracts",
            Statuses = Approval,
            Rules = [R("CONTRACT_NOT_ACTIVE", "Chỉ lập phát sinh cho hợp đồng đang hiệu lực."), R("VARIATION_BELOW_ACCEPTED", "Không giảm khối lượng dưới mức đã nghiệm thu."),
                R("VARIATION_PENDING", "Hồ sơ thanh toán bị chặn khi còn phát sinh chờ duyệt.")],
        },

        // ---------------------------------------------------------------- Dự toán / Ngân sách
        new()
        {
            Key = "budget.investment", Module = "budget", Name = "Tổng mức đầu tư", Supported = false,
            Purpose = "Tổng mức đầu tư (thiết bị, quản lý dự án, tư vấn, dự phòng, chỉ số giá) – dự kiến ở Đợt 4, hệ thống chưa có chứng từ này.",
        },
        new()
        {
            Key = "budget.boq", Module = "budget", Name = "Dự toán / BOQ", Purpose = "Lập BOQ và dự toán theo định mức – bộ giá; phiên bản được duyệt thì khóa nội dung.",
            Roles = ["Phòng dự toán (QS)"], Inputs = ["Hồ sơ thiết kế", "Thư viện định mức, bộ giá"], Outputs = ["BOQ / dự toán đã duyệt", "Nguồn lập ngân sách"],
            DocType = DocumentTypes.EstimateVersion, ViewPermissions = [Permissions.Estimate.BoqView], ActPermissions = [Permissions.Estimate.BoqManage, Permissions.Estimate.Approve],
            ListRoute = "/boqs", ListApi = "/api/boqs", ListApiProjectParam = true,
            Statuses = [Draft, Pending, Approved, S("LOCKED", "Đã khóa"), S("SUPERSEDED", "Đã thay thế")],
            Rules = [R("BOQ_LOCKED", "BOQ đã khóa không sửa được."), R("ESTIMATE_STALE", "Dự toán phải tính lại sau khi BOQ thay đổi."),
                R("ESTIMATE_VERSION_OUTDATED", "Không trình phiên bản cũ hơn phiên bản đang có.")],
        },
        new()
        {
            Key = "budget.budget", Module = "budget", Name = "Ngân sách dự án", Purpose = "Ngân sách theo WBS × mã chi phí, có phiên bản; là mức chặn của chi phí cam kết.",
            Roles = ["Phòng dự toán (QS)", "Giám đốc dự án", "Ban giám đốc"], Inputs = ["Dự toán đã duyệt"], Outputs = ["Ngân sách hiện hành"],
            DocType = DocumentTypes.Budget, ViewPermissions = [Permissions.Finance.BudgetView], ActPermissions = [Permissions.Finance.BudgetManage, Permissions.Finance.BudgetApprove],
            ListRoute = "/projects/{projectId}?tab=finance", ListApi = "/api/projects/{projectId}/budgets",
            Statuses = [Draft, Pending, Approved, Rejected, S("SUPERSEDED", "Đã thay thế")],
            Rules = [R("BUDGET_DRAFT_EXISTS", "Mỗi dự án chỉ có một ngân sách nháp."), R("BUDGET_EMPTY", "Không trình ngân sách rỗng."),
                R("ESTIMATE_NOT_APPROVED", "Chỉ lập ngân sách từ dự toán đã duyệt."),
                R("BUDGET_SOURCE_ESTIMATE_SUPERSEDED", "Không trình / duyệt ngân sách lập từ dự toán đã bị thay thế."),
                R("BUDGET_EXCEEDED", "Ngân sách hiện hành là mức chặn chi phí cam kết (quy tắc chặn vượt ngân sách).")],
        },

        // ---------------------------------------------------------------- Mua sắm
        new()
        {
            Key = "proc.pr", Module = "procurement", Name = "Đề nghị mua", Purpose = "Công trường / bộ phận đề nghị mua vật tư, có kiểm tồn kho trước khi mua.",
            Roles = ["Chỉ huy trưởng", "Kỹ thuật công trường"], Inputs = ["Nhu cầu vật tư theo tiến độ / BOQ"], Outputs = ["Đề nghị mua đã duyệt"],
            DocType = DocumentTypes.PurchaseRequest, ViewPermissions = [Permissions.Purchase.RequestView], ActPermissions = [Permissions.Purchase.RequestCreate, Permissions.Purchase.RequestApprove],
            ListRoute = "/purchase-requests?requestType=PURCHASE", ListApi = "/api/purchase-requests?requestType=PURCHASE", ListApiProjectParam = true,
            TraceType = TraceTypes.PurchaseRequest,
            Statuses = [Draft, Pending, S("APPROVED", "Đã duyệt – chờ mua", true), Rejected, S("PARTIALLY_ORDERED", "Đã đặt một phần", true), S("ORDERED", "Đã đặt hàng"),
                Cancelled, S("CLOSED", "Đã đóng")],
            Rules = [R("PR_NO_LINES", "Không trình đề nghị không có dòng."), R("PROJECT_NOT_OPEN", "Dự án phải đang thực hiện."),
                R("PR_NOT_APPROVED", "Chỉ hỏi giá / đặt hàng từ đề nghị đã duyệt.")],
        },
        new()
        {
            Key = "proc.rfq", Module = "procurement", Name = "Hỏi giá (RFQ)", Purpose = "Mời nhà cung cấp báo giá; báo giá niêm phong đến hạn mới mở.",
            Roles = ["Phòng mua hàng"], Inputs = ["Đề nghị mua đã duyệt"], Outputs = ["Báo giá của nhà cung cấp"],
            ViewPermissions = [Permissions.Rfq.View], ActPermissions = [Permissions.Rfq.Manage, Permissions.Rfq.Open],
            ListRoute = "/rfqs", ListApi = "/api/rfqs", ListApiProjectParam = true, TraceType = TraceTypes.Rfq,
            Statuses = [Draft, S("OPEN", "Đang nhận báo giá", true), S("CLOSED", "Đã đóng nhận", true), S("OPENED", "Đã mở báo giá", true), S("AWARDED", "Đã chọn"), Cancelled],
            Rules = [R("RFQ_SEALED", "Báo giá niêm phong không xem được trước khi mở."), R("RFQ_DEADLINE_NOT_REACHED", "Chỉ mở báo giá sau hạn nộp."),
                R("RFQ_OPEN_SAME_USER", "Người lập RFQ không tự mở báo giá."), R("VENDOR_NOT_APPROVED", "Chỉ mời nhà cung cấp đã được duyệt.")],
        },
        new()
        {
            Key = "proc.award", Module = "procurement", Name = "Chọn nhà cung cấp", Purpose = "So sánh báo giá, đề xuất và duyệt nhà cung cấp trúng.",
            Roles = ["Phòng mua hàng", "Ban giám đốc"], Inputs = ["Báo giá đã mở"], Outputs = ["Kết quả chọn đã duyệt"],
            DocType = DocumentTypes.QuoteAward, ViewPermissions = [Permissions.Rfq.View], ActPermissions = [Permissions.Rfq.Manage],
            ListRoute = "/rfqs",
            Statuses = [S("PROPOSED", "Đề xuất", true), Pending, Approved, Rejected, Cancelled],
            Rules = [R("AWARD_NOT_APPROVED", "Chỉ lập đơn hàng / hợp đồng từ kết quả chọn đã duyệt."), R("QTY_EXCEEDS_AWARD", "Đơn hàng không vượt khối lượng đã chọn.")],
        },
        new()
        {
            Key = "proc.po", Module = "procurement", Name = "Đơn hàng", Purpose = "Đặt hàng nhà cung cấp; khi duyệt ghi chi phí cam kết vào sổ chi phí dự án.",
            Roles = ["Phòng mua hàng", "Ban giám đốc"], Inputs = ["Kết quả chọn / đề nghị mua / hợp đồng nguyên tắc"], Outputs = ["Đơn hàng đã duyệt", "Chi phí cam kết"],
            DocType = DocumentTypes.PurchaseOrder, ViewPermissions = [Permissions.Purchase.OrderView], ActPermissions = [Permissions.Purchase.OrderManage, Permissions.Purchase.OrderApprove],
            ListRoute = "/purchase-orders", ListApi = "/api/purchase-orders", ListApiProjectParam = true, TraceType = TraceTypes.PurchaseOrder,
            Statuses = [Draft, Pending, S("APPROVED", "Đã duyệt", true), S("SENT", "Đã gửi NCC", true), S("PARTIALLY_RECEIVED", "Nhận một phần", true),
                S("RECEIVED", "Đã nhận đủ"), S("CLOSED", "Đã quyết toán"), Cancelled],
            Rules = [R("VENDOR_NOT_APPROVED", "Chỉ đặt hàng nhà cung cấp đã được duyệt."), R("QTY_EXCEEDS_REQUEST", "Không đặt vượt khối lượng đề nghị."),
                R("PO_NO_LINES", "Không trình đơn hàng không có dòng."), R("BUDGET_EXCEEDED", "Chặn vượt ngân sách khi duyệt (quy tắc của dự án)."),
                R("WBS_SETTLED", "Không ghi chi phí vào hạng mục đã quyết toán.")],
        },
        new()
        {
            Key = "proc.delivery", Module = "procurement", Name = "Giao hàng", Purpose = "Lịch giao hàng của nhà cung cấp, trễ hẹn có lý do.",
            Roles = ["Phòng mua hàng", "Nhà cung cấp (cổng NCC)"], Inputs = ["Đơn hàng đã duyệt"], Outputs = ["Đợt giao hàng"],
            ViewPermissions = [Permissions.Purchase.OrderView], ActPermissions = [Permissions.Purchase.OrderManage],
            ListRoute = "/purchase-orders",
            Statuses = [S("SCHEDULED", "Đã lên lịch", true), S("IN_TRANSIT", "Đang vận chuyển", true), S("DELAYED", "Trễ hẹn", true), S("DELIVERED", "Đã nhận"), Cancelled],
            Rules = [R("PO_NOT_DELIVERABLE", "Chỉ lên lịch giao cho đơn hàng đã duyệt, chưa nhận đủ."), R("DELIVERY_HAS_RECEIPT", "Đợt giao đã nhập kho không hủy được.")],
        },
        new()
        {
            Key = "proc.receipt", Module = "procurement", Name = "Nhập kho", Purpose = "Thủ kho nhập hàng theo đơn; hàng chờ / không đạt QC bị giữ, không xuất được.",
            Roles = ["Thủ kho", "QA/QC"], Inputs = ["Đơn hàng / đợt giao hàng"], Outputs = ["Phiếu nhập kho", "Tồn kho"],
            ViewPermissions = [Permissions.Inventory.StockView], ActPermissions = [Permissions.Inventory.StockPost],
            ListRoute = "/stock-documents?docType=RECEIPT", ListApi = "/api/stock-documents?docType=RECEIPT", ListApiProjectParam = true, TraceType = TraceTypes.StockDocument,
            Statuses = StockDoc,
            Rules = [R("QTY_EXCEEDS_PO", "Không nhập vượt khối lượng đơn hàng."), R("PO_NOT_RECEIVABLE", "Chỉ nhập theo đơn đã duyệt, chưa quyết toán."),
                R("QC_HOLD", "Hàng chờ QC không xuất được."), R("PERIOD_CLOSED", "Không ghi sổ vào kỳ đã khóa.")],
        },
        new()
        {
            Key = "proc.invoice", Module = "procurement", Name = "Hóa đơn nhà cung cấp", Purpose = "Ghi nhận hóa đơn mua vào, đối chiếu với đơn hàng / phiếu nhập; ghi sổ thì phát sinh công nợ phải trả.",
            Roles = ["Kế toán công nợ"], Inputs = ["Hóa đơn GTGT của nhà cung cấp", "Đơn hàng, phiếu nhập"], Outputs = ["Hóa đơn đã ghi sổ", "Công nợ phải trả"],
            ViewPermissions = [Permissions.Finance.PayableView], ActPermissions = [Permissions.Finance.PayableManage],
            ListRoute = "/ap-invoices", ListApi = "/api/ap-invoices", ListApiProjectParam = true, TraceType = TraceTypes.ApInvoice,
            Statuses = StockDoc,
            Rules = [R("INVOICE_EXCEEDS_PO", "Tổng hóa đơn không vượt giá trị hàng đã nhận của đơn."), R("PO_SETTLED", "Đơn hàng đã quyết toán không nhận thêm hóa đơn."),
                R("DUPLICATE_INVOICE", "Không ghi trùng một hóa đơn."), R("MATCH_EXCEEDS_ORDER", "Đối chiếu dòng hóa đơn không vượt dòng đơn hàng."),
                R("PERIOD_CLOSED", "Không ghi sổ vào kỳ đã khóa.")],
        },
        new()
        {
            Key = "proc.payment-request", Module = "procurement", Name = "Đề nghị thanh toán NCC", Purpose = "Đề nghị tạm ứng / thanh toán / quyết toán theo đơn hàng, thu hồi tạm ứng.",
            Roles = ["Phòng mua hàng", "Kế toán công nợ", "Ban giám đốc"], Inputs = ["Hóa đơn đã ghi sổ", "Đơn hàng"], Outputs = ["Đề nghị đã duyệt", "Khoản chi chờ lên kế hoạch"],
            DocType = DocumentTypes.SupplierPayment, ViewPermissions = [Permissions.Purchase.OrderView, Permissions.Finance.PayableView],
            ActPermissions = [Permissions.Purchase.OrderManage, Permissions.Finance.PayableManage],
            ListRoute = "/supplier-payments", ListApi = "/api/supplier-payment-requests", ListApiProjectParam = true, TraceType = TraceTypes.SupplierPayment,
            Statuses = Approval,
            Rules = [R("PAYABLE_IN_REQUEST", "Một hóa đơn chỉ nằm trong một đề nghị đang mở."), R("ADVANCE_NOT_RECOVERED", "Thu hồi tạm ứng không vượt tạm ứng đã chi."),
                R("SETTLEMENT_BLOCKED", "Quyết toán bị chặn khi còn sai lệch giao nhận / thiếu hàng chưa xử lý."), R("PO_SETTLED", "Đơn đã quyết toán không nhận thêm đề nghị.")],
        },
        new()
        {
            Key = "proc.payment", Module = "procurement", Name = "Chi tiền (lệnh chi)", Purpose = "Lệnh chi từ kế hoạch chi đã duyệt; người khác người lập xác nhận đã chi theo số tham chiếu ngân hàng.",
            Roles = ["Kế toán thanh toán", "Thủ quỹ"], Inputs = ["Kế hoạch chi đã duyệt"], Outputs = ["Lệnh chi đã xác nhận", "Công nợ đã trả"],
            ViewPermissions = [Permissions.Payment.PlanView], ActPermissions = [Permissions.Payment.PlanManage, Permissions.Payment.OrderConfirm],
            ListRoute = "/payment-orders", ListApi = "/api/payment-orders", TraceType = TraceTypes.PaymentOrder,
            Statuses = [S("CREATED", "Đã lập", true), S("SENT_TO_BANK", "Đã gửi ngân hàng", true), S("CONFIRMED", "Đã chi"), S("FAILED", "Thất bại"), Cancelled],
            Rules = [R("INSUFFICIENT_BALANCE", "Số dư tài khoản chi phải đủ."), R("DUPLICATE_BANK_REFERENCE", "Số tham chiếu ngân hàng không ghi nhận hai lần."),
                R("ALREADY_CONFIRMED", "Lệnh chi đã xác nhận không xác nhận lần hai."), R("PAYABLE_OVERPAID", "Không chi vượt công nợ còn lại.")],
        },

        // ---------------------------------------------------------------- Kho
        new()
        {
            Key = "inv.coq", Module = "inventory", Name = "Hồ sơ CO/CQ", Supported = false,
            Purpose = "Chứng nhận xuất xứ / chất lượng gắn với lô hàng nhập – hệ thống chưa có chứng từ này.",
        },
        new()
        {
            Key = "inv.issue-request", Module = "inventory", Name = "Đề nghị cấp vật tư", Purpose = "Công trường đề nghị kho cấp vật tư; khi duyệt giữ chỗ tồn kho.",
            Roles = ["Chỉ huy trưởng", "Kỹ thuật công trường"], Inputs = ["Nhu cầu theo BOQ / WBS"], Outputs = ["Tồn kho được giữ chỗ"],
            DocType = DocumentTypes.PurchaseRequest, ViewPermissions = [Permissions.Purchase.RequestView], ActPermissions = [Permissions.Purchase.RequestCreate, Permissions.Purchase.RequestApprove],
            ListRoute = "/purchase-requests?requestType=STOCK_ISSUE", ListApi = "/api/purchase-requests?requestType=STOCK_ISSUE", ListApiProjectParam = true,
            Statuses = [Draft, Pending, S("APPROVED", "Đã duyệt – chờ cấp", true), Rejected, Cancelled, S("CLOSED", "Đã cấp đủ / đóng")],
            Rules = [R("STOCK_RESERVED", "Tồn đã giữ chỗ cho đề nghị khác không xuất được."), R("ISSUE_EXCEEDS_REQUEST", "Không xuất vượt đề nghị."),
                R("PR_PARTLY_ISSUED", "Đề nghị đã xuất một phần không hủy được (dùng Đóng)."), R("WAREHOUSE_RESERVED", "Kho còn giữ chỗ không đóng được.")],
        },
        new()
        {
            Key = "inv.issue", Module = "inventory", Name = "Xuất kho", Purpose = "Xuất vật tư cho công trình; giá trị xuất là chi phí thực tế của dự án.",
            Roles = ["Thủ kho"], Inputs = ["Đề nghị cấp vật tư", "Tồn kho"], Outputs = ["Phiếu xuất", "Chi phí thực tế dự án"],
            ViewPermissions = [Permissions.Inventory.StockView], ActPermissions = [Permissions.Inventory.StockPost],
            ListRoute = "/stock-documents?docType=ISSUE", ListApi = "/api/stock-documents?docType=ISSUE", ListApiProjectParam = true, TraceType = TraceTypes.StockDocument,
            Statuses = StockDoc,
            Rules = [R("INSUFFICIENT_STOCK", "Không xuất quá tồn."), R("QC_HOLD", "Hàng chờ QC không xuất được."), R("QC_QUARANTINE", "Hàng không đạt chỉ chuyển sang kho cách ly / trả NCC."),
                R("STOCK_RESERVED", "Không lấy phần tồn đã giữ chỗ."), R("WBS_SETTLED", "Không ghi chi phí vào hạng mục đã quyết toán."), R("PERIOD_CLOSED", "Không ghi sổ vào kỳ đã khóa.")],
        },
        new()
        {
            Key = "inv.transfer", Module = "inventory", Name = "Chuyển kho", Purpose = "Chuyển vật tư giữa kho tổng và kho công trình (phiếu xuất chuyển sinh phiếu nhận).",
            Roles = ["Thủ kho"], Inputs = ["Tồn kho nguồn"], Outputs = ["Phiếu chuyển kho", "Tồn kho đích"],
            ViewPermissions = [Permissions.Inventory.StockView], ActPermissions = [Permissions.Inventory.StockPost],
            ListRoute = "/stock-documents?docType=TRANSFER_OUT", ListApi = "/api/stock-documents?docType=TRANSFER_OUT", ListApiProjectParam = true, TraceType = TraceTypes.StockDocument,
            Statuses = StockDoc,
            Rules = [R("INSUFFICIENT_STOCK", "Không chuyển quá tồn."), R("WAREHOUSE_CLOSED", "Kho đã đóng không nhận / xuất.")],
        },
        new()
        {
            Key = "inv.count", Module = "inventory", Name = "Kiểm kê", Purpose = "Kiểm kê kho; chênh lệch được duyệt thì ghi phiếu điều chỉnh.",
            Roles = ["Thủ kho", "Kế toán kho"], Inputs = ["Tồn kho sổ sách"], Outputs = ["Biên bản kiểm kê", "Phiếu điều chỉnh"],
            DocType = DocumentTypes.StockCount, ViewPermissions = [Permissions.Inventory.StockView], ActPermissions = [Permissions.Inventory.CountManage],
            ListRoute = "/stock-counts", ListApi = "/api/stock-counts",
            Statuses = [S("COUNTING", "Đang kiểm", true), Pending, S("COMPLETED", "Hoàn tất"), S("ADJUSTED", "Đã điều chỉnh")],
            Rules = [R("WAREHOUSE_COUNTING", "Kho đang kiểm kê thì vật tư chênh lệch bị khóa xuất nhập.")],
        },

        // ---------------------------------------------------------------- Thi công / Chất lượng
        new()
        {
            Key = "ops.crew", Module = "construction", Name = "Tổ đội / chấm công hiện trường", Supported = false,
            Purpose = "Tổ đội, ca, năng suất, chấm công tại công trường – dự kiến ở Đợt 6, hệ thống chưa có chứng từ này.",
        },
        new()
        {
            Key = "ops.diary", Module = "construction", Name = "Nhật ký công trường", Purpose = "Nhật ký hằng ngày: thời tiết, nhân lực, thiết bị, công việc; người khác xác nhận.",
            Roles = ["Chỉ huy trưởng", "Kỹ thuật công trường"], Inputs = ["Hoạt động trong ngày"], Outputs = ["Nhật ký đã xác nhận"],
            ViewPermissions = [Project], ActPermissions = [Permissions.Construction.DiaryManage, Permissions.Construction.DiaryConfirm],
            ListRoute = "/projects/{projectId}?tab=diary", ListApi = "/api/projects/{projectId}/diaries",
            Statuses = [Draft, S("SUBMITTED", "Chờ xác nhận", true), S("CONFIRMED", "Đã xác nhận")],
            Rules = [R("DUPLICATE_DIARY", "Mỗi ngày một nhật ký."), R("PROJECT_NOT_OPEN", "Dự án phải đang thực hiện.")],
        },
        new()
        {
            Key = "ops.progress", Module = "construction", Name = "Báo cáo tiến độ", Purpose = "Khối lượng / % hoàn thành theo WBS; người khác người báo xác nhận (bốn mắt).",
            Roles = ["Kỹ thuật công trường", "Giám sát"], Inputs = ["Nhật ký", "WBS"], Outputs = ["Tiến độ đã xác nhận", "Khối lượng cho nghiệm thu"],
            ViewPermissions = [Project], ActPermissions = [Permissions.Construction.DiaryManage, Permissions.Construction.ProgressVerify],
            ListRoute = "/projects/{projectId}?tab=progress", ListApi = "/api/projects/{projectId}/progress",
            Statuses = [Draft, S("SUBMITTED", "Chờ xác nhận", true), S("VERIFIED", "Đã xác nhận"), Rejected],
            Rules = [R("FOUR_EYES", "Người báo không tự xác nhận."), R("PROGRESS_REGRESSION", "Lũy kế không giảm."), R("PROGRESS_OUT_OF_ORDER", "Xác nhận theo thứ tự ngày.")],
        },
        new()
        {
            Key = "ops.inspection", Module = "construction", Name = "Kiểm tra chất lượng", Purpose = "Kiểm tra QA/QC theo hạng mục / lô vật tư; không đạt thì lập NCR.",
            Roles = ["QA/QC"], Inputs = ["Hạng mục WBS / lô vật tư nhập"], Outputs = ["Biên bản kiểm tra", "NCR"],
            ViewPermissions = [Project], ActPermissions = [Permissions.Construction.QualityManage],
            ListRoute = "/projects/{projectId}?tab=quality", ListApi = "/api/projects/{projectId}/inspections",
            Statuses = [Draft, S("DONE", "Đã kiểm tra")],
            Rules = [R("PROJECT_NOT_OPEN", "Dự án phải đang thực hiện."), R("ACCEPTANCE_QUALITY_OPEN_ISSUES", "Kiểm tra không đạt chưa xử lý chặn nghiệm thu hạng mục.")],
        },
        new()
        {
            Key = "ops.ncr", Module = "construction", Name = "NCR (sự không phù hợp)", Purpose = "Theo dõi khắc phục sự không phù hợp đến khi đóng.",
            Roles = ["QA/QC", "Chỉ huy trưởng", "Thầu phụ"], Inputs = ["Kiểm tra không đạt"], Outputs = ["NCR đã đóng"],
            ViewPermissions = [Project], ActPermissions = [Permissions.Construction.QualityManage],
            ListRoute = "/projects/{projectId}?tab=quality", ListApi = "/api/projects/{projectId}/ncrs",
            Statuses = [S("OPEN", "Mở", true), S("IN_PROGRESS", "Đang xử lý", true), S("CLOSED", "Đã đóng")],
            Rules = [R("ACCEPTANCE_QUALITY_OPEN_ISSUES", "NCR chưa đóng chặn nghiệm thu hạng mục."), R("PROJECT_HAS_OPEN_ITEMS", "NCR chưa đóng chặn hoàn thành / đóng dự án.")],
        },

        // ---------------------------------------------------------------- Nghiệm thu
        new()
        {
            Key = "acp.acceptance", Module = "acceptance", Name = "Nghiệm thu khối lượng", Purpose = "Nghiệm thu với chủ đầu tư / thầu phụ theo đơn giá hợp đồng; duyệt thì ghi chi phí / doanh thu.",
            Roles = ["Kỹ thuật", "QS", "Chỉ huy trưởng"], Inputs = ["Tiến độ đã xác nhận", "Hợp đồng"], Outputs = ["Biên bản nghiệm thu đã duyệt"],
            DocType = DocumentTypes.Acceptance, ViewPermissions = [Permissions.Acceptance.View], ActPermissions = [Permissions.Acceptance.Manage, Permissions.Acceptance.Approve],
            ListRoute = "/acceptances", ListApi = "/api/acceptances", ListApiProjectParam = true, TraceType = TraceTypes.Acceptance,
            Statuses = Approval,
            Rules = [R("ACCEPTANCE_EXCEEDS_CONTRACT", "Không nghiệm thu vượt khối lượng hợp đồng."), R("ACCEPTANCE_EXCEEDS_BOQ", "Không vượt khối lượng BOQ."),
                R("ACCEPTANCE_EXCEEDS_SITE_QUANTITY", "Vượt khối lượng hiện trường đã xác nhận phải có lý do / bị chặn theo chính sách."),
                R("ACCEPTANCE_QUALITY_OPEN_ISSUES", "Hạng mục còn NCR / kiểm tra không đạt chưa xử lý không nghiệm thu được."),
                R("CONTRACT_NOT_ACTIVE", "Hợp đồng phải đang hiệu lực."), R("PROJECT_HAS_OPEN_ITEMS", "Nghiệm thu chưa xong chặn đóng dự án.")],
        },
        new()
        {
            Key = "acp.claim", Module = "acceptance", Name = "Hồ sơ thanh toán", Purpose = "Đề nghị thanh toán theo các đợt nghiệm thu: tạm ứng, thu hồi, giữ lại, VAT → công nợ.",
            Roles = ["QS", "Kế toán", "Ban giám đốc"], Inputs = ["Nghiệm thu đã duyệt"], Outputs = ["Hồ sơ được xác nhận", "Công nợ phải thu / phải trả"],
            DocType = DocumentTypes.PaymentClaim, ViewPermissions = [Permissions.Acceptance.ClaimView], ActPermissions = [Permissions.Acceptance.ClaimManage, Permissions.Acceptance.ClaimCertify],
            ListRoute = "/payment-claims", ListApi = "/api/payment-claims", ListApiProjectParam = true, TraceType = TraceTypes.PaymentClaim,
            Statuses = [Draft, Pending, S("SUBMITTED", "Đã gửi CĐT", true), S("CERTIFIED", "Đã xác nhận"), Rejected, Cancelled],
            Rules = [R("CLAIM_NOT_POSITIVE", "Giá trị đề nghị phải dương."), R("ADVANCE_NOT_RECOVERED", "Thu hồi tạm ứng đúng tỷ lệ hợp đồng."),
                R("VARIATION_PENDING", "Còn phát sinh chờ duyệt thì chưa lập hồ sơ."), R("CONTRACT_NOT_ACTIVE", "Hợp đồng phải đang hiệu lực.")],
        },
        new()
        {
            Key = "acp.ar-invoice", Module = "acceptance", Name = "Hóa đơn bán ra", Purpose = "Xuất hóa đơn GTGT cho chủ đầu tư theo hồ sơ thanh toán được xác nhận.",
            Roles = ["Kế toán"], Inputs = ["Hồ sơ thanh toán được xác nhận"], Outputs = ["Hóa đơn đã ghi sổ", "Công nợ phải thu"],
            ViewPermissions = [Permissions.Finance.ReceivableView], ActPermissions = [Permissions.Finance.ReceivableManage],
            ListRoute = "/ar-invoices", ListApi = "/api/ar-invoices", ListApiProjectParam = true, TraceType = TraceTypes.ArInvoice,
            Statuses = [Draft, Posted, Cancelled, S("REPLACED", "Đã thay thế")],
            Rules = [R("INVOICE_EXCEEDS_CLAIM", "Hóa đơn không vượt giá trị hồ sơ được xác nhận."), R("DUPLICATE_INVOICE", "Không trùng số hóa đơn."),
                R("PERIOD_CLOSED", "Không ghi sổ vào kỳ đã khóa.")],
        },
        new()
        {
            Key = "acp.final-settlement", Module = "acceptance", Name = "Quyết toán hợp đồng", Purpose = "Quyết toán giá trị cuối cùng của hợp đồng rồi thanh lý.",
            Roles = ["QS", "Kế toán", "Ban giám đốc"], Inputs = ["Toàn bộ nghiệm thu, thanh toán của hợp đồng"], Outputs = ["Quyết toán đã duyệt", "Thanh lý hợp đồng"],
            DocType = DocumentTypes.FinalSettlement, ViewPermissions = [Permissions.Contract.View], ActPermissions = [Permissions.Contract.Manage],
            ListRoute = "/contracts",
            Statuses = [Draft, Pending, Approved],
            Rules = [R("PROJECT_HAS_OPEN_ITEMS", "Quyết toán chưa duyệt chặn đóng dự án.")],
        },

        // ---------------------------------------------------------------- Thanh toán / Công nợ
        new()
        {
            Key = "cash.expense", Module = "cash", Name = "Đề nghị thanh toán chi phí", Purpose = "Chi phí không có đơn hàng / hợp đồng (điện, nước, thuê, nhiên liệu…).",
            Roles = ["Nhân viên", "Kế toán", "Trưởng bộ phận"], Inputs = ["Hóa đơn / chứng từ chi phí"], Outputs = ["Công nợ phải trả", "Chi phí dự án"],
            DocType = DocumentTypes.ExpenseRequest, ViewPermissions = [Permissions.Finance.ExpenseView], ActPermissions = [Permissions.Finance.ExpenseCreate],
            ListRoute = "/expense-requests", ListApi = "/api/expense-requests", ListApiProjectParam = true,
            Statuses = Approval,
            Rules = [R("DUPLICATE_INVOICE", "Không ghi trùng hóa đơn."), R("PROJECT_NOT_OPEN", "Dự án phải đang thực hiện."), R("PERIOD_CLOSED", "Không ghi vào kỳ đã khóa.")],
        },
        new()
        {
            Key = "cash.payable", Module = "cash", Name = "Công nợ phải trả", Purpose = "Công nợ phát sinh từ hóa đơn, hồ sơ thanh toán, tạm ứng, chi phí.",
            Roles = ["Kế toán công nợ"], Inputs = ["Hóa đơn / hồ sơ / đề nghị đã duyệt"], Outputs = ["Khoản chi chờ lên kế hoạch"],
            ViewPermissions = [Permissions.Finance.PayableView], ActPermissions = [Permissions.Finance.PayableManage],
            ListRoute = "/payables", ListApi = "/api/payables", ListApiProjectParam = true,
            Statuses = [S("OPEN", "Chưa trả", true), S("PARTIALLY_PAID", "Trả một phần", true), S("PAID", "Đã trả"), Cancelled],
            Rules = [R("PAYABLE_OVERPAID", "Không trả vượt công nợ."), R("PAYABLE_IN_USE", "Công nợ đã lên kế hoạch / đã trả không hủy được.")],
        },
        new()
        {
            Key = "cash.plan", Module = "cash", Name = "Kế hoạch chi tuần", Purpose = "Lên kế hoạch chi theo số dư khả dụng, ưu tiên; duyệt thì lập lệnh chi.",
            Roles = ["Kế toán trưởng", "Giám đốc tài chính"], Inputs = ["Công nợ đến hạn", "Số dư ngân hàng"], Outputs = ["Kế hoạch chi đã duyệt"],
            DocType = DocumentTypes.PaymentPlan, ViewPermissions = [Permissions.Payment.PlanView], ActPermissions = [Permissions.Payment.PlanManage, Permissions.Payment.PlanApprove],
            ProjectFilter = false, ListRoute = "/payment-plans", ListApi = "/api/payment-plans",
            Statuses = [Draft, Pending, S("APPROVED", "Đã duyệt", true), Rejected, S("EXECUTING", "Đang chi", true), S("CLOSED", "Đã đóng"), Cancelled],
            Rules = [R("PLAN_NO_LINES", "Không trình kế hoạch rỗng."), R("PAYABLE_OVER_SCHEDULED", "Không lên kế hoạch vượt công nợ còn lại."),
                R("INSUFFICIENT_FUNDS", "Tổng chi đã duyệt không vượt số dư khả dụng.")],
        },
        new()
        {
            Key = "cash.receivable", Module = "cash", Name = "Công nợ phải thu", Purpose = "Công nợ phải thu từ hồ sơ thanh toán / hóa đơn bán ra.",
            Roles = ["Kế toán công nợ"], Inputs = ["Hồ sơ được xác nhận", "Hóa đơn bán ra"], Outputs = ["Khoản phải thu"],
            ViewPermissions = [Permissions.Finance.ReceivableView], ActPermissions = [Permissions.Finance.ReceivableManage],
            ListRoute = "/receivables", ListApi = "/api/receivables", ListApiProjectParam = true,
            Statuses = [S("OPEN", "Chưa thu", true), S("PARTIALLY_RECEIVED", "Thu một phần", true), S("RECEIVED", "Đã thu"), Cancelled],
            Rules = [R("RECEIVABLE_IN_USE", "Công nợ đã thu không hủy được.")],
        },
        new()
        {
            Key = "cash.receipt-voucher", Module = "cash", Name = "Phiếu thu", Purpose = "Ghi nhận tiền về và phân bổ vào công nợ phải thu.",
            Roles = ["Kế toán thanh toán"], Inputs = ["Giấy báo có / sao kê"], Outputs = ["Công nợ đã thu"],
            ViewPermissions = [Permissions.Finance.ReceivableView], ActPermissions = [Permissions.Finance.ReceivableManage],
            ListRoute = "/receipt-vouchers", ListApi = "/api/receipt-vouchers", ListApiProjectParam = true, TraceType = TraceTypes.ReceiptVoucher,
            Statuses = [Posted, Cancelled],
            Rules = [R("RECEIPT_EXCEEDS_OPEN", "Không phân bổ vượt công nợ còn lại."), R("DUPLICATE_BANK_REFERENCE", "Không ghi trùng số tham chiếu ngân hàng."),
                R("PERIOD_CLOSED", "Không ghi vào kỳ đã khóa.")],
        },

        // ---------------------------------------------------------------- Kế toán
        new()
        {
            Key = "acc.journal", Module = "accounting", Name = "Bút toán sổ nhật ký chung", Purpose = "Bút toán tự động từ chứng từ nghiệp vụ và bút toán thủ công (TT99).",
            Roles = ["Kế toán tổng hợp"], Inputs = ["Chứng từ đã ghi sổ"], Outputs = ["Sổ cái, bảng cân đối phát sinh"],
            ViewPermissions = [Permissions.Finance.GlView], ActPermissions = [Permissions.Finance.GlManage], CompanyLevel = true, ProjectFilter = false,
            ListRoute = "/gl/journal", ListApi = "/api/gl/entries", ListStatusParam = "kind",
            Statuses = [S("AUTO", "Tự động"), S("MANUAL", "Thủ công"), S("REVERSAL", "Đảo bút toán"), S("OPENING", "Số dư đầu kỳ"), S("CLOSING", "Kết chuyển")],
            Rules = [R("PERIOD_CLOSED", "Không ghi vào kỳ đã khóa."), R("GL_NOT_SET_UP", "Phải thiết lập sổ cái trước khi ghi."), R("GL_DISABLED", "Sổ cái chưa bật cho công ty.")],
        },
        new()
        {
            Key = "acc.tax-return", Module = "accounting", Name = "Tờ khai thuế", Purpose = "Lập tờ khai GTGT / TNDN từ sổ sách, chốt và xuất HTKK.",
            Roles = ["Kế toán thuế"], Inputs = ["Sổ cái", "Bảng kê hóa đơn"], Outputs = ["Tờ khai đã chốt"],
            ViewPermissions = [Permissions.Finance.GlView], ActPermissions = [Permissions.Finance.GlManage], CompanyLevel = true, ProjectFilter = false,
            ListRoute = "/gl/tax-returns", ListApi = "/api/gl/tax-returns",
            Statuses = [Draft, S("FINAL", "Đã chốt"), Cancelled],
            Rules = [R("TAX_RETURN_EXISTS", "Mỗi kỳ một tờ khai chính thức."), R("TAX_PERIOD_OPEN", "Chỉ chốt tờ khai khi kỳ đã kết thúc.")],
        },
        new()
        {
            Key = "acc.consolidation", Module = "accounting", Name = "Hợp nhất tập đoàn", Supported = false,
            Purpose = "Hợp nhất số liệu nhiều công ty, loại trừ giao dịch nội bộ – dự kiến ở Đợt 7, hệ thống chưa có chứng từ này.",
        },
    ];

    public static readonly IReadOnlyList<ProcessModuleDef> Modules =
    [
        new()
        {
            Key = "sales", Name = "CRM / Đấu thầu", Order = 1, Description = "Từ cơ hội kinh doanh đến gói thầu và kết quả thầu.",
            Steps = [new("sales.opportunity", 0, 0), new("sales.bid-plan", 1, 1), new("sales.tender", 2, 0)],
            Edges = [new("sales.opportunity", "sales.tender", "dự thầu"), new("sales.opportunity", "sales.bid-plan"), new("sales.bid-plan", "sales.tender")],
        },
        new()
        {
            Key = "contract", Name = "Hợp đồng", Order = 2, Description = "Ký hợp đồng chủ đầu tư / thầu phụ / nhà cung cấp và quản lý phát sinh.",
            Steps = [new("contract.negotiation", 0, 1), new("contract.contract", 1, 0), new("contract.variation", 2, 0)],
            Edges = [new("contract.negotiation", "contract.contract"), new("contract.contract", "contract.variation", "phát sinh")],
        },
        new()
        {
            Key = "budget", Name = "Dự toán / Ngân sách", Order = 3, Description = "Dự toán theo định mức – bộ giá và ngân sách dự án theo WBS × mã chi phí.",
            Steps = [new("budget.investment", 0, 1), new("budget.boq", 1, 0), new("budget.budget", 2, 0)],
            Edges = [new("budget.investment", "budget.boq"), new("budget.boq", "budget.budget", "lập ngân sách")],
        },
        new()
        {
            Key = "procurement", Name = "Mua sắm", Order = 4, Description = "Đề nghị mua → hỏi giá → chọn NCC → đơn hàng → giao hàng → nhập kho → hóa đơn → đề nghị thanh toán → chi tiền.",
            Steps = [new("proc.pr", 0, 0), new("proc.rfq", 1, 0), new("proc.award", 2, 0), new("proc.po", 3, 0), new("proc.delivery", 4, 1), new("proc.receipt", 5, 0),
                new("proc.invoice", 6, 0), new("proc.payment-request", 7, 0), new("proc.payment", 8, 0)],
            Edges = [new("proc.pr", "proc.rfq"), new("proc.rfq", "proc.award"), new("proc.award", "proc.po"), new("proc.pr", "proc.po", "mua trực tiếp"),
                new("proc.po", "proc.delivery"), new("proc.delivery", "proc.receipt"), new("proc.po", "proc.receipt"), new("proc.receipt", "proc.invoice"),
                new("proc.invoice", "proc.payment-request"), new("proc.payment-request", "proc.payment")],
        },
        new()
        {
            Key = "inventory", Name = "Kho", Order = 5, Description = "Nhập – xuất – chuyển – kiểm kê; giữ chỗ tồn theo đề nghị cấp vật tư.",
            Steps = [new("proc.receipt", 0, 0), new("inv.coq", 0, 1), new("inv.issue-request", 1, 1), new("inv.transfer", 1, 0), new("inv.issue", 2, 0), new("inv.count", 3, 0)],
            Edges = [new("proc.receipt", "inv.coq"), new("proc.receipt", "inv.transfer"), new("proc.receipt", "inv.issue"), new("inv.transfer", "inv.issue"),
                new("inv.issue-request", "inv.issue", "cấp theo đề nghị"), new("inv.issue", "inv.count")],
        },
        new()
        {
            Key = "construction", Name = "Thi công / Chất lượng", Order = 6, Description = "Nhật ký, tiến độ có xác nhận, kiểm tra chất lượng và NCR.",
            Steps = [new("ops.crew", 0, 1), new("ops.diary", 1, 0), new("ops.progress", 2, 0), new("ops.inspection", 1, 2), new("ops.ncr", 2, 2)],
            Edges = [new("ops.crew", "ops.diary"), new("ops.diary", "ops.progress"), new("ops.inspection", "ops.ncr", "không đạt")],
        },
        new()
        {
            Key = "acceptance", Name = "Nghiệm thu", Order = 7, Description = "Nghiệm thu khối lượng → hồ sơ thanh toán → hóa đơn bán ra → quyết toán hợp đồng.",
            Steps = [new("acp.acceptance", 0, 0), new("acp.claim", 1, 0), new("acp.ar-invoice", 2, 0), new("acp.final-settlement", 2, 1)],
            Edges = [new("acp.acceptance", "acp.claim"), new("acp.claim", "acp.ar-invoice", "chủ đầu tư"), new("acp.claim", "acp.final-settlement")],
        },
        new()
        {
            Key = "cash", Name = "Thanh toán / Công nợ", Order = 8, Description = "Công nợ phải trả → kế hoạch chi → lệnh chi; công nợ phải thu → phiếu thu.",
            Steps = [new("cash.expense", 0, 0), new("cash.payable", 1, 0), new("cash.plan", 2, 0), new("proc.payment", 3, 0), new("cash.receivable", 1, 1),
                new("cash.receipt-voucher", 2, 1)],
            Edges = [new("cash.expense", "cash.payable"), new("cash.payable", "cash.plan"), new("cash.plan", "proc.payment"),
                new("cash.receivable", "cash.receipt-voucher")],
        },
        new()
        {
            Key = "accounting", Name = "Kế toán", Order = 9, Description = "Sổ nhật ký chung, sổ cái, tờ khai thuế.",
            Steps = [new("acc.journal", 0, 0), new("acc.tax-return", 1, 0), new("acc.consolidation", 1, 1)],
            Edges = [new("acc.journal", "acc.tax-return"), new("acc.journal", "acc.consolidation")],
        },
        new()
        {
            Key = "reports", Name = "Báo cáo", Order = 10, Description = "Report Studio, báo cáo động và bảng điều khiển.", LinkRoute = "/reports",
            LinkPermissions = [Permissions.Report.View, Permissions.Report.Manage],
        },
        new()
        {
            Key = "bim", Name = "BIM / Digital Twin", Order = 11, Description = "Mô hình IFC gắn WBS / BOQ / chi phí (mở từ trang dự án).", LinkRoute = "/projects",
            LinkPermissions = [Permissions.Bim.View],
        },
        new()
        {
            Key = "carbon", Name = "Carbon / ESG", Order = 12, Description = "Phát thải theo hoạt động × hệ số do doanh nghiệp khai báo.", LinkRoute = "/sustainability",
            LinkPermissions = [Permissions.Sustainability.View],
        },
        new()
        {
            Key = "ai", Name = "AI", Order = 13, Description = "Trung tâm điều hành AI: agent, đề xuất chờ người xác nhận.", LinkRoute = "/ai/os",
            LinkPermissions = [Permissions.Ai.AgentView],
        },
    ];

    private static readonly Dictionary<string, ProcessStepDef> StepByKey = Steps.ToDictionary(s => s.Key, StringComparer.Ordinal);
    private static readonly Dictionary<string, ProcessModuleDef> ModuleByKey = Modules.ToDictionary(m => m.Key, StringComparer.Ordinal);

    public static ProcessStepDef? Step(string key) => StepByKey.GetValueOrDefault(key);
    public static ProcessModuleDef? Module(string key) => ModuleByKey.GetValueOrDefault(key);

    /// <summary>Structural problems of the catalog (empty = consistent). Checked by a unit test.</summary>
    public static IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        var known = Permissions.All().ToHashSet();
        foreach (var dup in Steps.GroupBy(s => s.Key).Where(g => g.Count() > 1)) errors.Add($"duplicate step {dup.Key}");
        foreach (var dup in Modules.GroupBy(m => m.Key).Where(g => g.Count() > 1)) errors.Add($"duplicate module {dup.Key}");
        foreach (var s in Steps)
        {
            if (!ModuleByKey.TryGetValue(s.Module, out var home) || home.LinkOnly) errors.Add($"{s.Key}: unknown module {s.Module}");
            else if (home.Steps.All(p => p.Step != s.Key)) errors.Add($"{s.Key}: not placed in its own module {s.Module}");
            if (s.Supported)
            {
                if (s.ViewPermissions.Length == 0) errors.Add($"{s.Key}: no view permission");
                if (s.Statuses.Length == 0) errors.Add($"{s.Key}: no statuses");
                if (s.ListRoute is null) errors.Add($"{s.Key}: no list route");
                if (s.DocType is not null && !DocumentTypes.All.Contains(s.DocType)) errors.Add($"{s.Key}: unknown workflow document type {s.DocType}");
                if (s.TraceType is not null && !TraceTypes.All.Contains(s.TraceType)) errors.Add($"{s.Key}: unknown trace type {s.TraceType}");
                foreach (var p in s.ViewPermissions.Concat(s.ActPermissions)) if (!known.Contains(p)) errors.Add($"{s.Key}: unknown permission {p}");
                if (s.Statuses.GroupBy(x => x.Code).Any(g => g.Count() > 1)) errors.Add($"{s.Key}: duplicate status");
            }
            else if (s.ViewPermissions.Length > 0 || s.Statuses.Length > 0 || s.DocType is not null || s.ListRoute is not null)
                errors.Add($"{s.Key}: an unsupported step must not look supported");
        }
        foreach (var m in Modules)
        {
            if (m.LinkOnly)
            {
                if (m.Steps.Length > 0 || m.LinkPermissions.Length == 0) errors.Add($"{m.Key}: link-only module with steps or without permission");
                continue;
            }
            if (m.Steps.Length == 0) errors.Add($"{m.Key}: no steps");
            foreach (var p in m.Steps) if (!StepByKey.ContainsKey(p.Step)) errors.Add($"{m.Key}: unknown step {p.Step}");
            if (m.Steps.GroupBy(p => (p.Col, p.Row)).Any(g => g.Count() > 1)) errors.Add($"{m.Key}: two steps on one cell");
            var placed = m.Steps.Select(p => p.Step).ToHashSet();
            foreach (var e in m.Edges)
                if (!placed.Contains(e.From) || !placed.Contains(e.To)) errors.Add($"{m.Key}: edge {e.From} → {e.To} leaves the module");
        }
        return errors;
    }
}

/// <summary>Document types of the trace (level 4).</summary>
public static class TraceTypes
{
    public const string PurchaseRequest = "PURCHASE_REQUEST";
    public const string Rfq = "RFQ";
    public const string PurchaseOrder = "PURCHASE_ORDER";
    public const string StockDocument = "STOCK_DOCUMENT";
    public const string ApInvoice = "AP_INVOICE";
    public const string SupplierPayment = "SUPPLIER_PAYMENT";
    public const string PaymentOrder = "PAYMENT_ORDER";
    public const string Contract = "CONTRACT";
    public const string Acceptance = "ACCEPTANCE";
    public const string PaymentClaim = "PAYMENT_CLAIM";
    public const string ArInvoice = "AR_INVOICE";
    public const string ReceiptVoucher = "RECEIPT_VOUCHER";
    public static readonly string[] All = [PurchaseRequest, Rfq, PurchaseOrder, StockDocument, ApInvoice, SupplierPayment, PaymentOrder, Contract, Acceptance,
        PaymentClaim, ArInvoice, ReceiptVoucher];
}
