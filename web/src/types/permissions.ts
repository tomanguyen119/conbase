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
} as const;
