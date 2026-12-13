// Mirror of Conbase.Domain.Permissions. UI uses these only to hide actions; the API enforces every check again.
export const P = {
  core: {
    companyView: 'core.company.view', companyManage: 'core.company.manage', userView: 'core.user.view', userManage: 'core.user.manage',
    roleView: 'core.role.view', roleManage: 'core.role.manage', partnerView: 'core.partner.view', partnerManage: 'core.partner.manage',
    lookupManage: 'core.lookup.manage', auditView: 'core.audit.view', periodManage: 'core.period.manage',
  },
  wf: { definitionManage: 'wf.definition.manage', instanceView: 'wf.instance.view' },
  doc: { view: 'doc.document.view', upload: 'doc.document.upload', manage: 'doc.document.manage' },
  prj: { view: 'prj.project.view', create: 'prj.project.create', update: 'prj.project.update', approve: 'prj.project.approve', memberManage: 'prj.member.manage' },
  mat: { view: 'mat.material.view', manage: 'mat.material.manage', verifyCode: 'mat.code.verify' },
  sup: { view: 'sup.vendor.view', manage: 'sup.vendor.manage', approve: 'sup.vendor.approve' },
  rfq: { view: 'pur.rfq.view', manage: 'pur.rfq.manage', open: 'pur.rfq.open' },
  crm: { view: 'crm.opportunity.view', manage: 'crm.opportunity.manage', activity: 'crm.activity.manage' },
  tnd: { view: 'tnd.package.view', manage: 'tnd.package.manage' },
  pur: {
    requestView: 'pur.request.view', requestCreate: 'pur.request.create', requestApprove: 'pur.request.approve',
    orderView: 'pur.order.view', orderManage: 'pur.order.manage', orderApprove: 'pur.order.approve',
  },
  ctr: { view: 'ctr.contract.view', manage: 'ctr.contract.manage', approve: 'ctr.contract.approve', variationApprove: 'ctr.variation.approve' },
  sub: { packageView: 'sub.package.view', packageManage: 'sub.package.manage' },
  fin: { ledgerView: 'fin.ledger.view' },
  est: { boqView: 'est.boq.view', boqManage: 'est.boq.manage', estimateManage: 'est.estimate.manage', estimateApprove: 'est.estimate.approve' },
} as const;
