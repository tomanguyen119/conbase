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

    /// <summary>Catalogue entries for later phases — registered now so roles can be designed up-front.</summary>
    public static readonly string[] Planned =
    [
        "crm.opportunity.view", "crm.opportunity.manage", "crm.activity.manage",
        "tnd.package.view", "tnd.package.manage", "tnd.price.approve",
        "est.boq.view", "est.boq.manage", "est.estimate.manage", "est.estimate.approve",
        "ctr.contract.view", "ctr.contract.manage", "ctr.contract.approve", "ctr.variation.approve",
        "mat.material.view", "mat.material.manage", "mat.code.verify",
        "sup.vendor.view", "sup.vendor.approve",
        "sub.package.manage", "sub.violation.manage",
        "pur.request.create", "pur.request.approve", "pur.rfq.manage", "pur.rfq.open", "pur.award.approve", "pur.order.manage", "pur.order.approve",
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
