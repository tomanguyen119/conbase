// Mirror of Conbase.Domain.Permissions. UI uses these only to hide actions; the API enforces every check again.
export const P = {
  core: {
    companyView: 'core.company.view', companyManage: 'core.company.manage', userView: 'core.user.view', userManage: 'core.user.manage',
    roleView: 'core.role.view', roleManage: 'core.role.manage', partnerView: 'core.partner.view', partnerManage: 'core.partner.manage',
    lookupManage: 'core.lookup.manage', auditView: 'core.audit.view', periodManage: 'core.period.manage',
    periodReopen: 'core.period.reopen', integrationManage: 'core.integration.manage', configManage: 'core.config.manage',
    customFieldManage: 'core.customfield.manage', // Đợt 7
  },
  // Đợt 7 – tập đoàn: báo cáo hợp nhất (chỉ đọc), đánh dấu đối tác là công ty trong tập đoàn
  grp: { consolidationView: 'grp.consolidation.view', intercompanyManage: 'grp.intercompany.manage' },
  wf: { definitionManage: 'wf.definition.manage', instanceView: 'wf.instance.view', delegationManage: 'wf.delegation.manage', selfApprove: 'wf.approval.self' },
  doc: { view: 'doc.document.view', upload: 'doc.document.upload', manage: 'doc.document.manage' },
  prj: { view: 'prj.project.view', create: 'prj.project.create', update: 'prj.project.update', approve: 'prj.project.approve', memberManage: 'prj.member.manage',
    // D6-03: change requests of scope / schedule; closeout checklists and handovers
    changeManage: 'prj.change.manage', closeoutManage: 'prj.closeout.manage' },
  work: { view: 'prj.task.view', manage: 'prj.task.manage', config: 'prj.task.config' },
  // Work Management phase 3 (V086): timesheet
  workTime: { log: 'prj.time.log', view: 'prj.time.view', manage: 'prj.time.manage' },
  mat: { view: 'mat.material.view', manage: 'mat.material.manage', verifyCode: 'mat.code.verify' },
  sup: { view: 'sup.vendor.view', manage: 'sup.vendor.manage', approve: 'sup.vendor.approve' },
  rfq: { view: 'pur.rfq.view', manage: 'pur.rfq.manage', open: 'pur.rfq.open' },
  crm: { view: 'crm.opportunity.view', manage: 'crm.opportunity.manage', activity: 'crm.activity.manage' },
  tnd: {
    view: 'tnd.package.view', manage: 'tnd.package.manage', documentAnalyze: 'tnd.document.analyze', requirementConfirm: 'tnd.requirement.confirm',
    bidEvaluate: 'tnd.bid.evaluate', bidApprove: 'tnd.bid.approve', criteriaManage: 'tnd.criteria.manage', pricingView: 'tnd.pricing.view', pricingManage: 'tnd.pricing.manage', bidFloorApprove: 'tnd.bidfloor.approve',
  },
  pur: {
    requestView: 'pur.request.view', requestCreate: 'pur.request.create', requestApprove: 'pur.request.approve',
    orderView: 'pur.order.view', orderManage: 'pur.order.manage', orderApprove: 'pur.order.approve',
  },
  ctr: {
    view: 'ctr.contract.view', manage: 'ctr.contract.manage', approve: 'ctr.contract.approve', variationApprove: 'ctr.variation.approve',
    clauseAnalyze: 'ctr.clause.analyze', clauseConfirm: 'ctr.clause.confirm', obligationManage: 'ctr.obligation.manage', eventManage: 'ctr.event.manage',
    claimManage: 'ctr.claim.manage', claimSubmit: 'ctr.claim.submit',
  },
  sub: { packageView: 'sub.package.view', packageManage: 'sub.package.manage' },
  fin: {
    ledgerView: 'fin.ledger.view', budgetView: 'fin.budget.view', budgetManage: 'fin.budget.manage', budgetApprove: 'fin.budget.approve',
    payableView: 'fin.payable.view', payableManage: 'fin.payable.manage', receivableView: 'fin.receivable.view', receivableManage: 'fin.receivable.manage',
    reportView: 'fin.report.view', costImport: 'fin.cost.import', profitView: 'fin.profit.view', anomalyManage: 'fin.anomaly.manage',
    cashflowView: 'fin.cashflow.view', cashflowManage: 'fin.cashflow.manage', expenseView: 'fin.expense.view', expenseCreate: 'fin.expense.create',
    glView: 'fin.gl.view', glManage: 'fin.gl.manage', glSetup: 'fin.gl.setup',
  },
  acp: {
    view: 'acp.acceptance.view', manage: 'acp.acceptance.manage', approve: 'acp.acceptance.approve',
    claimView: 'acp.claim.view', claimManage: 'acp.claim.manage', claimCertify: 'acp.claim.certify',
  },
  pay: {
    planView: 'pay.plan.view', planManage: 'pay.plan.manage', planApprove: 'pay.plan.approve', orderConfirm: 'pay.order.confirm',
    bankView: 'pay.bank.view', bankManage: 'pay.bank.manage',
  },
  inv: { warehouseManage: 'inv.warehouse.manage', stockView: 'inv.stock.view', stockPost: 'inv.stock.post', countManage: 'inv.count.manage' },
  ops: {
    diaryManage: 'ops.diary.manage', diaryConfirm: 'ops.diary.confirm', progressVerify: 'ops.progress.verify', qualityManage: 'ops.quality.manage',
    safetyManage: 'ops.safety.manage', incidentReport: 'ops.incident.report', wbsManage: 'prj.wbs.manage',
    issueReport: 'ops.issue.report', issueManage: 'ops.issue.manage', issueVerify: 'ops.issue.verify',
    // D6-04 (V125): crews / shifts, site attendance (approval through the CREW_ATTENDANCE workflow)
    crewManage: 'ops.crew.manage', attendanceManage: 'ops.attendance.manage',
  },
  eqp: { view: 'eqp.equipment.view', manage: 'eqp.equipment.manage' },
  rpt: { view: 'rpt.report.view', manage: 'rpt.report.manage', dashboardManage: 'rpt.dashboard.manage', dataSourceManage: 'rpt.datasource.manage', modelManage: 'rpt.model.manage', sensitiveView: 'rpt.sensitive.view' },
  sec: { policyManage: 'sec.policy.manage', monitorView: 'sec.monitor.view', incidentManage: 'sec.incident.manage',
    // Export Security Pipeline (V091)
    exportAudit: 'sec.export.audit', exportManage: 'sec.export.manage',
    watermarkManage: 'sec.watermark.manage' /* Watermark (V090) */ },
  ai: {
    use: 'ai.assistant.use', providerManage: 'ai.provider.manage', actionConfirm: 'ai.action.confirm',
    agentView: 'ai.agent.view', agentManage: 'ai.agent.manage', runControl: 'ai.run.control', automationManage: 'ai.automation.manage',
    knowledgeManage: 'ai.knowledge.manage', evalRun: 'ai.eval.run', killSwitch: 'ai.killswitch.manage',
  },
  bmk: { view: 'bmk.benchmark.view', manage: 'bmk.benchmark.manage', consentManage: 'bmk.consent.manage' },
  esg: {
    view: 'esg.carbon.view', activityManage: 'esg.activity.manage', factorManage: 'esg.factor.manage', dataVerify: 'esg.data.verify', reportManage: 'esg.report.manage',
  },
  cpt: { view: 'cpt.portal.view', manage: 'cpt.portal.manage', publish: 'cpt.content.publish', approvalSubmit: 'cpt.approval.submit' },
  intel: { view: 'intel.insight.view', recommendationManage: 'intel.recommendation.manage' },
  bim: { view: 'bim.model.view', manage: 'bim.model.manage', mappingManage: 'bim.mapping.manage' },
  est: { boqView: 'est.boq.view', boqManage: 'est.boq.manage', estimateManage: 'est.estimate.manage', estimateApprove: 'est.estimate.approve', configManage: 'est.config.manage', libraryView: 'est.library.view', libraryManage: 'est.library.manage', legalVerify: 'est.legal.verify', templateManage: 'est.template.manage' },
} as const;
