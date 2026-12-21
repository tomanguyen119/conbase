using Conbase.Domain;

namespace Conbase.Application.BusinessConfig;

/// <summary>
/// A role template (design 05 §4). Permissions are existing permission codes only (unit test); a tenant creates a role from it – nothing is
/// assigned to anyone automatically. <see cref="SuggestedScope"/> is the data scope suggested when an administrator later assigns the role
/// (external parties such as the investor's representative or the supervision consultant: only the projects they are assigned to).
/// </summary>
public sealed record RoleTemplate(string Code, string Name, string Description, string SuggestedScope, IReadOnlyList<string> Permissions);

/// <summary>Lookup value a pack adds (name only – never a rate, price, norm or tax figure).</summary>
public sealed record PackLookup(string TypeCode, string ValueCode, string ValueName);

/// <summary>Document number counter a pack prepares for the current year (prefix = the application's built-in prefix, padding 5).</summary>
public sealed record PackSequence(string SequenceCode, string Prefix, string Name);

/// <summary>
/// A business model and its configuration pack (design 05 §2). Applying a pack only ADDS: missing role templates, lookup values, number
/// counters, the model in <c>business.models</c> and an explicit "enabled" row for each recommended module that has no row yet.
/// It never switches a module off, never edits a role, a lookup value or a counter that exists.
/// </summary>
public sealed record BusinessModel(string Code, string Name, string Description,
    IReadOnlyList<string> Modules, IReadOnlyList<string> RoleTemplates, IReadOnlyList<PackLookup> Lookups, IReadOnlyList<PackSequence> Sequences);

public static class BusinessModelCatalog
{
    /// <summary>core.Setting key (company level): the business models chosen, codes separated by commas (parsed in C#, never STRING_SPLIT).</summary>
    public const string ModelsSettingKey = "business.models";

    public static IReadOnlyList<string> ParseModels(string? value) =>
        (value ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(c => c.ToUpperInvariant()).Distinct().ToList();

    public static string FormatModels(IEnumerable<string> codes) => string.Join(",", codes.Select(c => c.ToUpperInvariant()).Distinct().OrderBy(c => c, StringComparer.Ordinal));

    private const string Assigned = DataScopeTypes.AssignedProjects;

    public static readonly IReadOnlyList<RoleTemplate> RoleTemplates =
    [
        new("OWNER_REP", "Đại diện chủ đầu tư", "Theo dõi dự án được giao: tiến độ, hợp đồng, nghiệm thu, hồ sơ thanh toán, ngân sách (chỉ xem); gửi tài liệu.", Assigned,
        [
            Permissions.Project.View, Permissions.WorkTask.View, Permissions.Document.View, Permissions.Document.Upload, Permissions.Contract.View,
            Permissions.Acceptance.View, Permissions.Acceptance.ClaimView, Permissions.Estimate.BoqView, Permissions.Finance.BudgetView,
            Permissions.Report.View, Permissions.Workflow.InstanceView,
        ]),
        new("PMU", "Ban quản lý dự án", "Quản lý dự án được giao phía chủ đầu tư: thành viên, công việc, hợp đồng, nghiệm thu, xác nhận hồ sơ thanh toán, xác nhận khối lượng.", Assigned,
        [
            Permissions.Project.View, Permissions.Project.Update, Permissions.Project.MemberManage, Permissions.WorkTask.View, Permissions.WorkTask.Manage,
            Permissions.Document.View, Permissions.Document.Upload, Permissions.Contract.View, Permissions.Contract.Manage,
            Permissions.Acceptance.View, Permissions.Acceptance.Manage, Permissions.Acceptance.ClaimView, Permissions.Acceptance.ClaimCertify,
            Permissions.Estimate.BoqView, Permissions.Finance.BudgetView, Permissions.Finance.ReportView, Permissions.Report.View,
            Permissions.Construction.ProgressVerify, Permissions.Workflow.InstanceView,
        ]),
        new("SUPERVISION_CONSULTANT", "Tư vấn giám sát", "Giám sát dự án được giao: kiểm tra chất lượng, NCR, xác nhận khối lượng, xác minh vấn đề hiện trường; xem BOQ, nghiệm thu.", Assigned,
        [
            Permissions.Project.View, Permissions.WorkTask.View, Permissions.Document.View, Permissions.Document.Upload, Permissions.Estimate.BoqView,
            Permissions.Acceptance.View, Permissions.Construction.QualityManage, Permissions.Construction.ProgressVerify,
            Permissions.Construction.IssueReport, Permissions.Construction.IssueVerify,
        ]),
        new("DESIGN_CONSULTANT", "Tư vấn thiết kế", "Dự án được giao: tài liệu thiết kế, mô hình BIM, BOQ (xem), báo vấn đề hiện trường.", Assigned,
        [
            Permissions.Project.View, Permissions.WorkTask.View, Permissions.Document.View, Permissions.Document.Upload, Permissions.Estimate.BoqView,
            Permissions.Bim.View, Permissions.Bim.Manage, Permissions.Construction.IssueReport,
        ]),
        new("SITE_COMMANDER", "Chỉ huy trưởng công trường", "Điều hành công trường dự án được giao: nhật ký, khối lượng, chất lượng, an toàn, sự cố, đề nghị vật tư, nghiệm thu nội bộ.", Assigned,
        [
            Permissions.Project.View, Permissions.WorkTask.View, Permissions.WorkTask.Manage, Permissions.WorkTime.Log, Permissions.Document.View,
            Permissions.Document.Upload, Permissions.Construction.DiaryManage, Permissions.Construction.DiaryConfirm, Permissions.Construction.ProgressVerify,
            Permissions.Construction.QualityManage, Permissions.Construction.SafetyManage, Permissions.Construction.IncidentReport,
            Permissions.Construction.IssueReport, Permissions.Construction.IssueManage, Permissions.Purchase.RequestView, Permissions.Purchase.RequestCreate,
            Permissions.Inventory.StockView, Permissions.Equipment.View, Permissions.Acceptance.View, Permissions.Acceptance.Manage,
            Permissions.Estimate.BoqView, Permissions.Contract.View, Permissions.Finance.ExpenseView, Permissions.Finance.ExpenseCreate,
        ]),
        new("QAQC", "Kỹ sư QA/QC", "Kiểm tra chất lượng, NCR, báo / xác minh vấn đề chất lượng ở dự án được giao.", Assigned,
        [
            Permissions.Project.View, Permissions.WorkTask.View, Permissions.Document.View, Permissions.Document.Upload, Permissions.Construction.QualityManage,
            Permissions.Construction.IssueReport, Permissions.Construction.IssueVerify, Permissions.Acceptance.View, Permissions.Estimate.BoqView,
            Permissions.Inventory.StockView,
        ]),
        new("HSE", "Cán bộ an toàn – sức khỏe – môi trường", "Hồ sơ an toàn, sự cố, vấn đề hiện trường ở dự án được giao; xem thiết bị và dữ liệu phát thải.", Assigned,
        [
            Permissions.Project.View, Permissions.WorkTask.View, Permissions.Document.View, Permissions.Document.Upload, Permissions.Construction.SafetyManage,
            Permissions.Construction.IncidentReport, Permissions.Construction.IssueReport, Permissions.Equipment.View, Permissions.Sustainability.View,
        ]),
        // no HR module exists yet: the template gathers the people-related permissions that do exist (user list, timesheets)
        new("HR", "Nhân sự", "Xem danh sách người dùng, bảng giờ công (xem, mở lại bảng đã duyệt), công việc; tài liệu.", DataScopeTypes.Company,
        [
            Permissions.Core.UserView, Permissions.WorkTime.View, Permissions.WorkTime.Manage, Permissions.Project.View, Permissions.WorkTask.View,
            Permissions.Document.View, Permissions.Document.Upload,
        ]),
    ];

    // number counters: codes and prefixes exactly as the application numbers these documents (unit test compares with the source)
    private static readonly PackSequence Project = new("PROJECT", "DA", "Dự án");
    private static readonly PackSequence Contract = new("CONTRACT", "HD", "Hợp đồng");
    private static readonly PackSequence Acceptance = new("ACCEPTANCE", "NT", "Biên bản nghiệm thu");
    private static readonly PackSequence PaymentClaim = new("PAYMENT_CLAIM", "HSTT", "Hồ sơ thanh toán");
    private static readonly PackSequence Budget = new("BUDGET", "NS", "Ngân sách");
    private static readonly PackSequence PurchaseRequest = new("PURCHASE_REQUEST", "DNM", "Đề nghị mua hàng");
    private static readonly PackSequence PurchaseOrder = new("PURCHASE_ORDER", "DMH", "Đơn mua hàng");
    private static readonly PackSequence Inspection = new("QA_INSPECTION", "KT", "Phiếu kiểm tra chất lượng");
    private static readonly PackSequence Ncr = new("QA_NCR", "NCR", "Phiếu không phù hợp (NCR)");
    private static readonly PackSequence Incident = new("INCIDENT", "SC", "Sự cố");
    private static readonly PackSequence Document = new("DOCUMENT", "TL", "Tài liệu");
    private static readonly PackSequence Tender = new("TENDER", "GT", "Gói thầu");
    private static readonly PackSequence Estimate = new("ESTIMATE", "DUTOAN", "Dự toán");

    public static readonly IReadOnlyList<BusinessModel> Models =
    [
        new("INVESTOR", "Chủ đầu tư", "Doanh nghiệp đầu tư dự án: theo dõi hợp đồng, nghiệm thu, thanh toán, ngân sách; làm việc với TVGS, TVTK.",
            ["contracts", "acceptance", "finance", "estimation", "reporting", "site"],
            ["OWNER_REP", "PMU", "SUPERVISION_CONSULTANT", "DESIGN_CONSULTANT"],
            [new("PROJECT_TYPE", "HOUSING", "Nhà ở"), new("PROJECT_TYPE", "COMMERCIAL", "Thương mại – dịch vụ"), new("PROJECT_TYPE", "URBAN_AREA", "Khu đô thị")],
            [Project, Contract, Acceptance, PaymentClaim, Budget]),
        new("PMU", "Ban quản lý dự án", "Ban QLDA (chuyên ngành / khu vực / do chủ đầu tư lập): quản lý dự án, hợp đồng, nghiệm thu, hồ sơ thanh toán.",
            ["contracts", "acceptance", "finance", "estimation", "reporting", "site", "work"],
            ["OWNER_REP", "PMU", "SUPERVISION_CONSULTANT", "DESIGN_CONSULTANT", "HR"],
            [new("PROJECT_TYPE", "HOUSING", "Nhà ở"), new("PROJECT_TYPE", "PUBLIC_WORKS", "Công trình công cộng")],
            [Project, Contract, Acceptance, PaymentClaim, Budget]),
        new("EPC", "Tổng thầu / EPC", "Tổng thầu thiết kế – cung cấp thiết bị – thi công: toàn chuỗi kinh doanh, dự toán, mua hàng, kho, hiện trường, tài chính.",
            ["sales", "estimation", "contracts", "acceptance", "procurement", "inventory", "equipment", "site", "finance", "accounting", "work", "reporting", "bim"],
            ["SITE_COMMANDER", "QAQC", "HSE", "HR", "DESIGN_CONSULTANT"],
            [new("TRADE", "PROCESS_EQUIPMENT", "Lắp đặt thiết bị công nghệ"), new("TRADE", "COMMISSIONING", "Chạy thử – hiệu chỉnh thiết bị")],
            [Project, Tender, Estimate, Contract, PurchaseRequest, PurchaseOrder, Acceptance, PaymentClaim, Inspection, Ncr, Incident]),
        new("MAIN_CONTRACTOR", "Nhà thầu chính", "Nhà thầu thi công chính: đấu thầu, dự toán, hợp đồng, mua hàng, kho, thiết bị, hiện trường, tài chính.",
            ["sales", "estimation", "contracts", "acceptance", "procurement", "inventory", "equipment", "site", "finance", "accounting", "work", "reporting"],
            ["SITE_COMMANDER", "QAQC", "HSE", "HR"],
            [new("TRADE", "FORMWORK", "Cốp pha – giàn giáo")],
            [Project, Tender, Estimate, Contract, PurchaseRequest, PurchaseOrder, Acceptance, PaymentClaim, Inspection, Ncr, Incident]),
        new("SUBCONTRACTOR", "Nhà thầu phụ", "Nhận thầu lại phần việc: hợp đồng với nhà thầu chính, mua hàng, kho, hiện trường, nghiệm thu – thanh toán.",
            ["sales", "estimation", "contracts", "acceptance", "procurement", "inventory", "equipment", "site", "finance", "work"],
            ["SITE_COMMANDER", "QAQC", "HSE"],
            [],
            [Project, Contract, PurchaseRequest, PurchaseOrder, Acceptance, PaymentClaim, Inspection, Ncr]),
        new("DESIGN_CONSULTANT", "Tư vấn thiết kế", "Đơn vị tư vấn thiết kế: hợp đồng dịch vụ, tài liệu thiết kế, BIM, dự toán thiết kế, quản lý công việc.",
            ["contracts", "estimation", "work", "reporting", "bim"],
            ["DESIGN_CONSULTANT", "HR"],
            [],
            [Project, Contract, Document, Estimate]),
        new("SUPERVISION_CONSULTANT", "Tư vấn giám sát", "Đơn vị tư vấn giám sát: hợp đồng dịch vụ, kiểm tra chất lượng, an toàn, quản lý công việc.",
            ["contracts", "site", "work", "reporting"],
            ["SUPERVISION_CONSULTANT", "QAQC", "HSE", "HR"],
            [],
            [Project, Contract, Inspection, Ncr, Document]),
        new("MATERIAL_SUPPLIER", "Cung ứng vật tư", "Doanh nghiệp cung ứng vật tư / thiết bị: kinh doanh, hợp đồng, mua hàng, kho, tài chính, kế toán.",
            ["sales", "contracts", "procurement", "inventory", "finance", "accounting", "reporting"],
            ["HR"],
            [],
            [Contract, PurchaseRequest, PurchaseOrder]),
        // consolidation across companies is Đợt 7 (07_GROUP_CONSOLIDATION.md): this pack only records the model and the reporting modules
        new("GROUP", "Tập đoàn (nhiều công ty)", "Nhiều công ty trong một tenant: báo cáo, tài chính, kế toán theo từng công ty (hợp nhất tập đoàn ở Đợt 7).",
            ["finance", "accounting", "reporting"],
            ["HR"],
            [],
            []),
    ];

    public static BusinessModel? FindModel(string code) => Models.FirstOrDefault(m => m.Code.Equals(code, StringComparison.OrdinalIgnoreCase));
    public static RoleTemplate? FindRole(string code) => RoleTemplates.FirstOrDefault(r => r.Code.Equals(code, StringComparison.OrdinalIgnoreCase));
}
