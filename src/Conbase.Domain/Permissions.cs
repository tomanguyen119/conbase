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
        public const string IntegrationManage = "core.integration.manage";
    }

    public static class Workflow
    {
        public const string DefinitionManage = "wf.definition.manage";
        public const string InstanceView = "wf.instance.view";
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
    }

    public static class Estimate
    {
        public const string BoqView = "est.boq.view";
        public const string BoqManage = "est.boq.manage";
        public const string Manage = "est.estimate.manage";
        public const string Approve = "est.estimate.approve";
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
    }

    /// <summary>Catalogue entries for later phases — registered now so roles can be designed up-front.</summary>
    public static readonly string[] Planned =
    [
        "tnd.price.approve",
        "sub.violation.manage",
        "pur.award.approve",
        "inv.warehouse.manage", "inv.stock.view", "inv.stock.post", "inv.count.manage",
        "ops.diary.manage", "ops.quality.manage", "ops.safety.manage", "ops.incident.report",
        "acp.acceptance.manage", "acp.acceptance.approve", "acp.claim.manage", "acp.claim.certify",
        "eqp.equipment.view", "eqp.equipment.manage",
        "fin.budget.view", "fin.budget.manage", "fin.budget.approve", "fin.payable.view", "fin.payable.manage", "fin.receivable.manage", "fin.report.view",
        "pay.plan.view", "pay.plan.manage", "pay.plan.approve", "pay.order.confirm", "pay.bank.manage",
        "rpt.dashboard.manage", "rpt.report.manage", "rpt.datasource.manage",
        "ai.assistant.use", "ai.provider.manage", "ai.action.confirm",
    ];

    public static IEnumerable<string> All()
    {
        foreach (var type in typeof(Permissions).GetNestedTypes())
            foreach (var f in type.GetFields().Where(f => f.IsLiteral && f.FieldType == typeof(string)))
                yield return (string)f.GetRawConstantValue()!;
        foreach (var p in Planned) yield return p;
    }
}
