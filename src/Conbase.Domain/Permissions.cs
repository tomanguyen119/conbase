namespace Conbase.Domain;

/// <summary>
/// Permission catalogue: Module.Feature.Action. Synchronised into core.Permission at startup
/// (single source of truth). The API enforces these regardless of what the UI hides.
/// </summary>
public static class Permissions
{
    public static class Core
    {
        public const string CompanyView = "core.company.view";
        public const string CompanyManage = "core.company.manage";
        public const string UserView = "core.user.view";
        public const string UserManage = "core.user.manage";
        public const string RoleView = "core.role.view";
        public const string RoleManage = "core.role.manage";
        public const string PartnerView = "core.partner.view";
        public const string PartnerManage = "core.partner.manage";
        public const string LookupManage = "core.lookup.manage";
        public const string AuditView = "core.audit.view";
        public const string PeriodManage = "core.period.manage";
        /// <summary>Reopen a closed fiscal period (separate from closing: reopening unlocks posted financial data).</summary>
        public const string PeriodReopen = "core.period.reopen";
        public const string IntegrationManage = "core.integration.manage";
        /// <summary>Đợt 5 – Cấu hình doanh nghiệp ("admin.config" trong thiết kế 05): loại hình, gói cấu hình, bật/tắt phân hệ, vai trò mẫu.</summary>
        public const string ConfigManage = "core.config.manage";
        /// <summary>Đợt 7 – định nghĩa trường tùy biến (core.CustomFieldDefinition) của tenant. Giá trị của trường đi theo quyền của chứng từ gốc.</summary>
        public const string CustomFieldManage = "core.customfield.manage";
    }

    /// <summary>Đợt 7 – tập đoàn (BAD-015).</summary>
    public static class Group
    {
        /// <summary>
        /// Báo cáo hợp nhất (chỉ đọc). Xét TỪNG công ty: người dùng phải được gán công ty (core.UserCompany) và có quyền này ở phạm vi toàn tenant hoặc
        /// phạm vi công ty đó. Được gán công ty mẹ không tự thấy công ty con.
        /// </summary>
        public const string ConsolidationView = "grp.consolidation.view";
        /// <summary>Đánh dấu một đối tác là công ty trong tập đoàn (core.Partner.LinkedCompanyId) – thay đổi số loại trừ nội bộ của báo cáo hợp nhất.</summary>
        public const string IntercompanyManage = "grp.intercompany.manage";
    }

    public static class Workflow
    {
        public const string DefinitionManage = "wf.definition.manage";
        public const string InstanceView = "wf.instance.view";
        /// <summary>View and cancel approval delegations of other users (everyone manages their own without this).</summary>
        public const string DelegationManage = "wf.delegation.manage";
        /// <summary>22/12/2026 (chủ sản phẩm): người trình được tự duyệt chứng từ của mình khi được gán quyền này (gán qua vai trò, theo phạm vi
        /// công ty/chi nhánh/dự án của chứng từ). Không vai trò mẫu nào có sẵn; quản trị viên tenant cũng phải được gán qua vai trò.</summary>
        public const string SelfApprove = "wf.approval.self";
    }

    public static class Document
    {
        public const string View = "doc.document.view";
        public const string Upload = "doc.document.upload";
        public const string Manage = "doc.document.manage";
    }

    public static class Project
    {
        public const string View = "prj.project.view";
        public const string Create = "prj.project.create";
        public const string Update = "prj.project.update";
        public const string Approve = "prj.project.approve";
        public const string MemberManage = "prj.member.manage";
        /// <summary>D6-03: lập / sửa / trình Change Request phạm vi – tiến độ của dự án (duyệt qua wf PROJECT_CHANGE_REQUEST, không có quyền *.approve riêng).</summary>
        public const string ChangeManage = "prj.change.manage";
        /// <summary>D6-03: checklist hồ sơ hoàn công (mẫu công ty và của dự án) và biên bản bàn giao.</summary>
        public const string CloseoutManage = "prj.closeout.manage";
    }

    /// <summary>Work Management (V084): tasks of projects. Being the assignee or a member of a task also lets one see and work on it.</summary>
    public static class WorkTask
    {
        /// <summary>See tasks of the projects in scope; work on the tasks one is assigned to (status, progress, checklist, comments).</summary>
        public const string View = "prj.task.view";
        /// <summary>Create, edit, assign, delete any task of the projects in scope.</summary>
        public const string Manage = "prj.task.manage";
        /// <summary>Configure the task status workflow (statuses, transitions, WIP limits) of the tenant.</summary>
        public const string Config = "prj.task.config";
    }

    // Work Management phase 3 (V086): timesheet ("Bảng giờ công")
    public static class WorkTime
    {
        /// <summary>Type one's own hours per task and day and submit the weekly sheet for approval (never tracked automatically).</summary>
        public const string Log = "prj.time.log";
        /// <summary>See hours logged by others on the projects in scope (list, Report Studio source TIMESHEET).</summary>
        public const string View = "prj.time.view";
        /// <summary>See every weekly sheet of the company and reopen an approved (locked) week – never one's own.</summary>
        public const string Manage = "prj.time.manage";
    }

    public static class Material
    {
        public const string View = "mat.material.view";
        public const string Manage = "mat.material.manage";
        public const string VerifyCode = "mat.code.verify";
    }

    public static class Vendor
    {
        public const string View = "sup.vendor.view";
        public const string Manage = "sup.vendor.manage";
        public const string Approve = "sup.vendor.approve";
    }

    public static class Rfq
    {
        public const string View = "pur.rfq.view";
        public const string Manage = "pur.rfq.manage";
        /// <summary>Unseal (open) quotations after the deadline – separated from Manage (four-eyes on price disclosure).</summary>
        public const string Open = "pur.rfq.open";
    }

    public static class Crm
    {
        public const string View = "crm.opportunity.view";
        public const string Manage = "crm.opportunity.manage";
        public const string ActivityManage = "crm.activity.manage";
    }

    public static class Tender
    {
        public const string View = "tnd.package.view";
        public const string Manage = "tnd.package.manage";
        // S4 – Tender Intelligence
        public const string DocumentAnalyze = "tnd.document.analyze";
        public const string RequirementConfirm = "tnd.requirement.confirm";
        public const string BidEvaluate = "tnd.bid.evaluate";
        public const string BidApprove = "tnd.bid.approve";
        public const string CriteriaManage = "tnd.criteria.manage";
        public const string PricingView = "tnd.pricing.view";
        public const string PricingManage = "tnd.pricing.manage";
        /// <summary>Approve / reject the internal bid floor of a package and exceptions to it (V079; four eyes – never the requester).</summary>
        public const string BidFloorApprove = "tnd.bidfloor.approve";
    }

    public static class Estimate
    {
        public const string BoqView = "est.boq.view";
        public const string BoqManage = "est.boq.manage";
        public const string Manage = "est.estimate.manage";
        public const string Approve = "est.estimate.approve";
        /// <summary>Estimate dossier types (enable / disable, labels) – V075.</summary>
        public const string ConfigManage = "est.config.manage";
        /// <summary>Estimating library (V076): legal documents, resources, norm books, price books – read / edit.</summary>
        public const string LibraryView = "est.library.view";
        public const string LibraryManage = "est.library.manage";
        /// <summary>Confirms a legal document's number and dates against the official text (decision 4) – not granted to QS by default.</summary>
        public const string LegalVerify = "est.legal.verify";
        /// <summary>Cost summary templates (V077): lines, formulas, rates, rounding; new versions.</summary>
        public const string TemplateManage = "est.template.manage";
    }

    public static class Purchase
    {
        public const string RequestView = "pur.request.view";
        public const string RequestCreate = "pur.request.create";
        public const string RequestApprove = "pur.request.approve";
        public const string OrderView = "pur.order.view";
        public const string OrderManage = "pur.order.manage";
        public const string OrderApprove = "pur.order.approve";
    }

    public static class Contract
    {
        public const string View = "ctr.contract.view";
        public const string Manage = "ctr.contract.manage";
        public const string Approve = "ctr.contract.approve";
        public const string VariationApprove = "ctr.variation.approve";
        /// <summary>S2: read a contract document (text extraction + AI reading of clauses with verbatim citations).</summary>
        public const string ClauseAnalyze = "ctr.clause.analyze";
        /// <summary>S2: confirm / reject / enter clauses – only confirmed clauses feed business data.</summary>
        public const string ClauseConfirm = "ctr.clause.confirm";
        /// <summary>S2: contract obligations and contract milestones.</summary>
        public const string ObligationManage = "ctr.obligation.manage";
        /// <summary>S2: contract events (employer delay, design change…) and the record that a notice was sent.</summary>
        public const string EventManage = "ctr.event.manage";
        /// <summary>S2: prepare contractual claims (drafts, evidence) and send them for internal approval.</summary>
        public const string ClaimManage = "ctr.claim.manage";
        /// <summary>S2: record that an APPROVED claim was sent to the counterparty, and the counterparty's answer.</summary>
        public const string ClaimSubmit = "ctr.claim.submit";
    }

    public static class Subcontract
    {
        public const string PackageView = "sub.package.view";
        public const string PackageManage = "sub.package.manage";
    }

    public static class Finance
    {
        /// <summary>Project cost ledger (committed / incurred / settled) and its reconciliation.</summary>
        public const string LedgerView = "fin.ledger.view";
        public const string BudgetView = "fin.budget.view";
        public const string BudgetManage = "fin.budget.manage";
        public const string BudgetApprove = "fin.budget.approve";
        public const string PayableView = "fin.payable.view";
        /// <summary>Supplier invoices, payables from other sources, advances.</summary>
        public const string PayableManage = "fin.payable.manage";
        public const string ReceivableView = "fin.receivable.view";
        /// <summary>Receivables and receipts from customers (recording money actually received on a bank account).</summary>
        public const string ReceivableManage = "fin.receivable.manage";
        /// <summary>Budget vs actual, cost forecast, debt ageing.</summary>
        public const string ReportView = "fin.report.view";
        /// <summary>Import labour cost batches exported from HrOnline and cost forecasts (estimate to complete).</summary>
        public const string CostImport = "fin.cost.import";
        /// <summary>Cost intelligence: revenue at completion, EAC, projected profit and margin, earned value, cost anomalies (read).</summary>
        public const string ProfitView = "fin.profit.view";
        /// <summary>Run the anomaly scan, acknowledge / resolve / dismiss anomalies and take a profit snapshot.</summary>
        public const string AnomalyManage = "fin.anomaly.manage";
        /// <summary>S3: cash flow forecast, scenarios, working capital, CFO dashboard. The company view needs company-wide scope; project scope sees its projects only.</summary>
        public const string CashflowView = "fin.cashflow.view";
        /// <summary>S3: expected cash items entered by a person and what-if scenarios (never ledger postings).</summary>
        public const string CashflowManage = "fin.cashflow.manage";
        /// <summary>Expense payment requests (utilities, rent, fuel, small costs) in scope; company-level ones need company-wide scope.</summary>
        public const string ExpenseView = "fin.expense.view";
        /// <summary>Write expense payment requests and send them for approval (approval itself is workflow EXPENSE_REQUEST).</summary>
        public const string ExpenseCreate = "fin.expense.create";
        /// <summary>General ledger (sổ cái): journal, account ledger, trial balance, posting issues, reconciliation. Needs company-wide scope.</summary>
        public const string GlView = "fin.gl.view";
        /// <summary>Manual and opening entries (and their reversal), run the automatic posting now.</summary>
        public const string GlManage = "fin.gl.manage";
        /// <summary>Chart of accounts, posting-role mapping, preview and enable automatic posting (re-posts the whole history from the start date).</summary>
        public const string GlSetup = "fin.gl.setup";
    }

    public static class Acceptance
    {
        public const string View = "acp.acceptance.view";
        public const string Manage = "acp.acceptance.manage";
        public const string Approve = "acp.acceptance.approve";
        public const string ClaimView = "acp.claim.view";
        public const string ClaimManage = "acp.claim.manage";
        /// <summary>Record the certification of a payment claim by the investor / employer (amount and date certified by the other party).</summary>
        public const string ClaimCertify = "acp.claim.certify";
    }

    public static class Payment
    {
        public const string PlanView = "pay.plan.view";
        public const string PlanManage = "pay.plan.manage";
        public const string PlanApprove = "pay.plan.approve";
        /// <summary>Confirm that a transfer was actually executed by the bank (bank reference) or mark it failed. Never assumed by the system.</summary>
        public const string OrderConfirm = "pay.order.confirm";
        public const string BankView = "pay.bank.view";
        public const string BankManage = "pay.bank.manage";
    }

    public static class Inventory
    {
        public const string WarehouseManage = "inv.warehouse.manage";
        public const string StockView = "inv.stock.view";
        /// <summary>Create and post stock documents (receipt, issue, transfer, return, damage).</summary>
        public const string StockPost = "inv.stock.post";
        public const string CountManage = "inv.count.manage";
    }

    public static class Construction
    {
        public const string DiaryManage = "ops.diary.manage";
        /// <summary>Confirm a submitted site diary (site manager / PM) – never one's own.</summary>
        public const string DiaryConfirm = "ops.diary.confirm";
        public const string ProgressVerify = "ops.progress.verify";
        public const string QualityManage = "ops.quality.manage";
        public const string SafetyManage = "ops.safety.manage";
        public const string IncidentReport = "ops.incident.report";
        /// <summary>Report a field issue, add photos, work on and resolve the issues assigned to or reported by oneself.</summary>
        public const string IssueReport = "ops.issue.report";
        /// <summary>Assign, re-prioritise, cancel and resolve any field issue of the project.</summary>
        public const string IssueManage = "ops.issue.manage";
        /// <summary>Verify a resolved field issue (never one's own resolution – also enforced by the database).</summary>
        public const string IssueVerify = "ops.issue.verify";
        /// <summary>D6-04 (V125): crews, their members (minimal personal data) and shifts of the company.</summary>
        public const string CrewManage = "ops.crew.manage";
        /// <summary>D6-04 (V125): record / submit site attendance of crews (approval goes through the CREW_ATTENDANCE workflow).</summary>
        public const string AttendanceManage = "ops.attendance.manage";
        /// <summary>Work breakdown structure of a project (weights drive project progress).</summary>
        public const string WbsManage = "prj.wbs.manage";
    }

    /// <summary>S5 – Project Digital Twin (BIM).</summary>
    public static class Bim
    {
        /// <summary>See models, the 3D viewer, elements, their links, 4D status and (with the finance permissions) 5D cost of a project.</summary>
        public const string View = "bim.model.view";
        /// <summary>Create models, upload IFC versions, retry processing.</summary>
        public const string Manage = "bim.model.manage";
        /// <summary>Link elements to ERP records, remap and remove links.</summary>
        public const string MappingManage = "bim.mapping.manage";
    }

    /// <summary>S6 Project Benchmark. The values a user sees are always limited by project scope and by the finance / vendor permissions of each metric group.</summary>
    public static class Benchmark
    {
        /// <summary>Metric catalogue, comparisons of similar projects, project benchmark tab, supplier ranking (with sup.vendor.view).</summary>
        public const string View = "bmk.benchmark.view";
        /// <summary>Recompute the company data set, save / archive comparison reports, edit nothing else.</summary>
        public const string Manage = "bmk.benchmark.manage";
        /// <summary>Grant or withdraw the company's consent to share anonymised data with the industry benchmark, per data category.</summary>
        public const string ConsentManage = "bmk.consent.manage";
    }

    /// <summary>S7 Sustainability & Carbon. Emission factors are entered by the company with their source; nothing is pre-installed or certified by the system.</summary>
    public static class Sustainability
    {
        /// <summary>Carbon dashboards, activity records, emission results, factors catalogue, targets and report drafts (within project scope).</summary>
        public const string View = "esg.carbon.view";
        /// <summary>Record activity data (electricity, water, transport, waste, subcontractor…), void records with a reason, synchronise ERP sources.</summary>
        public const string ActivityManage = "esg.activity.manage";
        /// <summary>Create emission factors (source, year, version, unit, method, boundary), supersede and retire them.</summary>
        public const string FactorManage = "esg.factor.manage";
        /// <summary>Mark activity records and factors as verified against a supporting document (never one's own record).</summary>
        public const string DataVerify = "esg.data.verify";
        /// <summary>Reduction targets and ESG report drafts.</summary>
        public const string ReportManage = "esg.report.manage";
    }

    /// <summary>S8 Client Portal – contractor side. Client (investor) accounts never hold these: they only reach /api/client-portal, filtered by
    /// their own project access, and see only what was published.</summary>
    public static class ClientPortal
    {
        /// <summary>See the portal of a project: settings, client accounts, publications, threads, approvals, activity log (within project scope).</summary>
        public const string View = "cpt.portal.view";
        /// <summary>Enable the portal, choose the live sections, create client accounts of the project's investor, grant / revoke project access.</summary>
        public const string Manage = "cpt.portal.manage";
        /// <summary>Publish / withdraw documents, photos, field issues and BIM models; write weekly / monthly reports; answer client threads.</summary>
        public const string Publish = "cpt.content.publish";
        /// <summary>Submit packages for the client's decision, resubmit after a request for information, cancel.</summary>
        public const string ApprovalSubmit = "cpt.approval.submit";
    }

    /// <summary>S9 Unified Intelligence – a read layer over S1–S8. Holding it never widens data access: every factor, section and answer is
    /// still filtered by the module permission (fin.profit.view, fin.cashflow.view, ctr.contract.view …) and project scope of the reader.</summary>
    public static class Intelligence
    {
        /// <summary>Project 360 / risk assessment, portfolio risk, CEO 360, recommendations and the global AI command box.</summary>
        public const string View = "intel.insight.view";
        /// <summary>Acknowledge or dismiss cross-module recommendations of projects in scope.</summary>
        public const string RecommendationManage = "intel.recommendation.manage";
    }

    public static class Equipment
    {
        public const string View = "eqp.equipment.view";
        public const string Manage = "eqp.equipment.manage";
    }

    public static class Report
    {
        /// <summary>Open and run reports / dashboards shared with the user (data still limited by the user's own scope).</summary>
        public const string View = "rpt.report.view";
        /// <summary>Design reports on the whitelisted data sources (no SQL: fields, filters and aggregates from the catalogue only).</summary>
        public const string Manage = "rpt.report.manage";
        public const string DashboardManage = "rpt.dashboard.manage";
        /// <summary>See the technical catalogue (view names, required permissions). Data sources themselves are managed by migrations only.</summary>
        public const string DataSourceManage = "rpt.datasource.manage";
        /// <summary>Maintain the semantic model of the tenant: KPI / formula registry (measures, versions) and custom dimensions.</summary>
        public const string ModelManage = "rpt.model.manage";
        /// <summary>Use fields flagged sensitive (unit prices, bid prices…) in reports, dashboards and AI answers.</summary>
        public const string SensitiveView = "rpt.sensitive.view";
    }

    public static class Ai
    {
        public const string Use = "ai.assistant.use";
        /// <summary>Configure the tenant's LLM provider, monthly budget, and read usage logs.</summary>
        public const string ProviderManage = "ai.provider.manage";
        /// <summary>Confirm AI action proposals created in other users' conversations (the action's own permission is always required too).</summary>
        public const string ActionConfirm = "ai.action.confirm";

        // ---- AI OS (phase 8)
        /// <summary>See the Command Center: agents, runs, steps, tool executions, events, cost and evaluation results.</summary>
        public const string AgentView = "ai.agent.view";
        /// <summary>Create agents, publish versions, activate/pause, change the execution level (within the evaluation gate), manage agent identities.</summary>
        public const string AgentManage = "ai.agent.manage";
        /// <summary>Cancel/retry runs, start manual runs, record quality feedback.</summary>
        public const string RunControl = "ai.run.control";
        /// <summary>Automation workflows, event subscriptions and tenant tool settings.</summary>
        public const string AutomationManage = "ai.automation.manage";
        public const string KnowledgeManage = "ai.knowledge.manage";
        /// <summary>Create evaluation suites/cases and run them (spends model tokens).</summary>
        public const string EvalRun = "ai.eval.run";
        /// <summary>Stop all AI activity of the tenant immediately.</summary>
        public const string KillSwitch = "ai.killswitch.manage";
        /// <summary>Granted to an agent identity: tool output is not masked for personal/bank data.</summary>
        public const string DataPii = "ai.data.pii";
    }

    public static class Security
    {
        /// <summary>Tenant security policy: MFA rules, session limits, sign-in methods, IP allow-list.</summary>
        public const string PolicyManage = "sec.policy.manage";
        /// <summary>Security dashboard, security events and sign-in history of all users of the tenant.</summary>
        public const string MonitorView = "sec.monitor.view";
        /// <summary>Acknowledge/resolve security alerts; revoke other users' sessions; reset a user's second factor.</summary>
        public const string IncidentManage = "sec.incident.manage";
        /// <summary>Watermark settings (V090): policy versions, templates, rules, logos, preview. Tenant admins have it implicitly.</summary>
        public const string WatermarkManage = "sec.watermark.manage";
        // Export Security Pipeline (V091)
        /// <summary>Bảo mật → Lịch sử xuất tài liệu: the export log of the tenant (search, statistics, export of the log) and every export approval request.</summary>
        public const string ExportAudit = "sec.export.audit";
        /// <summary>Bảo mật → Chính sách xuất tài liệu: document classification rules and export policies (allow / deny / MFA / approval / limits).</summary>
        public const string ExportManage = "sec.export.manage";
    }

    /// <summary>Who must use a second factor under the tenant rules "admins", "finance" and "sensitive configuration".</summary>
    public static class MfaGroups
    {
        public static readonly string[] Admin = [Core.UserManage, Core.RoleManage, Security.PolicyManage, Security.IncidentManage];
        public static readonly string[] Finance =
            [Payment.PlanApprove, Payment.OrderConfirm, Payment.BankManage, Permissions.Finance.BudgetApprove, Permissions.Finance.PayableManage, Permissions.Finance.ReceivableManage];
        public static readonly string[] Sensitive = [Core.IntegrationManage, Ai.ProviderManage, Ai.KillSwitch, Core.PeriodReopen, Permissions.Finance.GlSetup];
    }

    /// <summary>Catalogue entries for later phases — registered now so roles can be designed up-front.</summary>
    public static readonly string[] Planned =
    [
        "tnd.price.approve",
        "sub.violation.manage",
        "pur.award.approve",
    ];

    public static IEnumerable<string> All()
    {
        foreach (var type in typeof(Permissions).GetNestedTypes())
            foreach (var f in type.GetFields().Where(f => f.IsLiteral && f.FieldType == typeof(string)))
                yield return (string)f.GetRawConstantValue()!;
        foreach (var p in Planned) yield return p;
    }
}
