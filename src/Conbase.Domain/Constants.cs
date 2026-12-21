namespace Conbase.Domain;

public static class DataScopeTypes
{
    public const string Tenant = "TENANT";
    public const string Company = "COMPANY";
    public const string Branch = "BRANCH";
    public const string Department = "DEPARTMENT";
    public const string Project = "PROJECT";
    public const string AssignedProjects = "ASSIGNED_PROJECTS";
    public const string Own = "OWN";

    public static readonly string[] All = [Tenant, Company, Branch, Department, Project, AssignedProjects, Own];
}

public static class ProjectStatus
{
    public const string Planning = "PLANNING";
    public const string Active = "ACTIVE";
    public const string OnHold = "ON_HOLD";
    public const string Completed = "COMPLETED";
    public const string Closed = "CLOSED";
    public const string Cancelled = "CANCELLED";

    public static readonly string[] All = [Planning, Active, OnHold, Completed, Closed, Cancelled];

    /// <summary>Allowed manual transitions. PLANNING → ACTIVE goes through the approval workflow.</summary>
    public static bool CanTransition(string from, string to) => (from, to) switch
    {
        (Active, OnHold) or (OnHold, Active) => true,
        (Active, Completed) or (Completed, Closed) => true,
        (Planning, Cancelled) or (OnHold, Cancelled) => true,
        _ => false,
    };
}

public static class ProjectRoles
{
    public static readonly string[] All =
        ["DIRECTOR", "PROJECT_MANAGER", "SITE_COMMANDER", "QS", "ENGINEER", "QA_QC", "SAFETY", "ACCOUNTANT", "PROCUREMENT", "VIEWER"];
}

public static class WorkflowStatus
{
    public const string Pending = "PENDING";
    public const string Approved = "APPROVED";
    public const string Rejected = "REJECTED";
    public const string Returned = "RETURNED";
    public const string Cancelled = "CANCELLED";
    public const string Skipped = "SKIPPED";
}

public static class WorkflowActions
{
    public const string Submit = "SUBMIT";
    public const string Approve = "APPROVE";
    public const string Reject = "REJECT";
    public const string Return = "RETURN";
    public const string Delegate = "DELEGATE";
    public const string Cancel = "CANCEL";
    public const string Comment = "COMMENT";
    public const string Remind = "REMIND";
    public const string Escalate = "ESCALATE";
    /// <summary>A step passed automatically because its approver already approved an earlier step (wf.WorkflowStep.SkipIfApproved, V081).</summary>
    public const string AutoApprove = "AUTO_APPROVE";
    /// <summary>A step skipped because its condition was false (wf.WorkflowStep.ConditionJson, V093).</summary>
    public const string Skip = "SKIP";
    /// <summary>A notify node of a diagram definition sent its notification (V094).</summary>
    public const string Notify = "NOTIFY";
    /// <summary>V095: an approver sent the request back to the previous approval step (action and history).</summary>
    public const string ReturnPrevious = "RETURN_PREVIOUS";
}

public static class DocumentTypes
{
    /// <summary>Workflow document types (wf.WorkflowDefinition.DocumentType).</summary>
    public const string ProjectActivation = "PROJECT_ACTIVATION";
    public const string PurchaseRequest = "PURCHASE_REQUEST";
    public const string PaymentPlan = "PAYMENT_PLAN";
    public const string QuoteAward = "QUOTE_AWARD";
    public const string Contract = "CONTRACT";
    public const string Budget = "BUDGET";
    public const string Acceptance = "ACCEPTANCE";
    public const string Variation = "VARIATION";
    public const string EstimateAdjustment = "ESTIMATE_ADJUSTMENT";
    public const string TenderPrice = "TENDER_PRICE";
    public const string PurchaseOrder = "PURCHASE_ORDER";
    public const string PaymentClaim = "PAYMENT_CLAIM";
    public const string FinalSettlement = "FINAL_SETTLEMENT";
    public const string ContractClaim = "CONTRACT_CLAIM";
    /// <summary>Supplier advance / payment / settlement request of a purchase order (fin.SupplierPaymentRequest).</summary>
    public const string SupplierPayment = "SUPPLIER_PAYMENT";
    /// <summary>Price-adjustment appendix of a framework contract (ctr.Appendix, AppendixType PRICE_ADJUSTMENT).</summary>
    public const string ContractAppendix = "CONTRACT_APPENDIX";
    /// <summary>Expense payment request: utilities, rent, fuel, small costs without an order or contract (fin.ExpenseRequest).</summary>
    public const string ExpenseRequest = "EXPENSE_REQUEST";
    /// <summary>Version of the link commercial BOQ ↔ construction BOQ / WBS of a project (est.BoqMapping, V066).</summary>
    public const string BoqMapping = "BOQ_MAPPING";
    /// <summary>Cost settlement of a WBS item / phase / project and its reopen requests (fin.CostSettlement, V067).</summary>
    public const string CostSettlement = "COST_SETTLEMENT";
    /// <summary>A version of an estimate dossier (est.Boq with EstimateFileId, V080): approved, it is locked with a content fingerprint.</summary>
    public const string EstimateVersion = "ESTIMATE_VERSION";
    /// <summary>Internal bid floor of a tender package or an exception to it (tnd.BidFloor, V081).</summary>
    public const string BidFloor = "BID_FLOOR";
    /// <summary>Proposed Bid / No-Bid decision of a tender assessment (tnd.BidEvaluation, V081).</summary>
    public const string BidDecision = "BID_DECISION";
    /// <summary>Cost estimate calculated on a BOQ (est.Estimate, V081).</summary>
    public const string CostEstimate = "COST_ESTIMATE";
    /// <summary>Weekly timesheet of one person (prj.Timesheet, V086): approved, the week is locked.</summary>
    public const string Timesheet = "TIMESHEET";
    /// <summary>Export that an export policy requires to be approved first (sec.ExportApprovalRequest, V091).</summary>
    public const string ExportRequest = "EXPORT_REQUEST";
    /// <summary>Stock count with differences (inv.StockCount, V098): approved, the ADJUSTMENT document is posted; rejected, the count is reopened.</summary>
    public const string StockCount = "STOCK_COUNT";
    /// <summary>D6-04 (V125): site attendance of a crew for a day / shift (res.CrewAttendance): approved, piece-rate labour may be costed.</summary>
    public const string CrewAttendance = "CREW_ATTENDANCE";
    /// <summary>D6-03 (V123): Change Request phạm vi / tiến độ của dự án (prj.ChangeRequest) – duyệt xong, ngày / trọng số mới được áp vào WBS.</summary>
    public const string ProjectChangeRequest = "PROJECT_CHANGE_REQUEST";
    /// <summary>D6-03 (V123): baseline tiến độ (prj.WbsBaseline) – duyệt xong thành baseline hiện hành của dự án.</summary>
    public const string WbsBaseline = "WBS_BASELINE";

    public static readonly string[] All =
        [ProjectActivation, PurchaseRequest, PurchaseOrder, PaymentPlan, QuoteAward, Contract, Budget, Acceptance, Variation, EstimateAdjustment, TenderPrice,
         PaymentClaim, FinalSettlement, ContractClaim, SupplierPayment, ContractAppendix, ExpenseRequest, BoqMapping, CostSettlement, EstimateVersion,
         BidFloor, BidDecision, CostEstimate, Timesheet, ExportRequest, StockCount, CrewAttendance, ProjectChangeRequest, WbsBaseline];
}

public static class DocumentCategories
{
    public static readonly string[] All =
        ["PROJECT", "CONTRACT", "LEGAL", "DESIGN", "TECHNICAL", "ACCEPTANCE", "PAYMENT", "ASBUILT", "SUPPLIER", "SUBCONTRACTOR", "TENDER", "PHOTO", "OTHER"];
}
