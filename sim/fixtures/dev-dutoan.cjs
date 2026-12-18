/*
 * Fixture cho phase 02-dutoan-duthau và 04-dutoan-thicong (chỉ để phát triển/thử – KHÔNG dùng cho P01..P10).
 *   node sim/fixtures/dev-dutoan.cjs DEV_dutoan      (≈ 20 tỷ – trường học 3 tầng)
 *   node sim/fixtures/dev-dutoan.cjs DEV_dutoan_M    (≈ 260 tỷ – cầu bê tông DƯL)
 *   node sim/fixtures/dev-dutoan.cjs DEV_dutoan_L    (≈ 2.000 tỷ – tổ hợp khách sạn – căn hộ)
 * Tạo: gói thầu (kd1 – SALES), dự án đã kích hoạt (admin tạo vì không vai trò mẫu nào có prj.project.create; GĐ dự án trình, TGĐ duyệt qua
 * PROJECT_ACTIVATION). Ghi state.projects[code] = { dev:{name,value,pm,site}, opportunityId:null, tenderId, projectId, projectCode,
 * mainContract:{id:null, contractNo:null, value} } – giống đầu ra phase 01/03 giả định.
 * DỮ LIỆU MÔ PHỎNG.
 */
const sim = require('../lib.cjs');

const SPECS = {
  DEV_dutoan: { name: 'Trường tiểu học 3 tầng (DEV fixture) – dự toán', value: 20e9, pm: 'gdda1', site: 'cht1', investor: 'P01' },
  DEV_dutoan_M: { name: 'Cầu bê tông dự ứng lực (DEV fixture) – dự toán', value: 260e9, pm: 'gdda1', site: 'cht1', investor: 'P05' },
  DEV_dutoan_L: { name: 'Tổ hợp khách sạn – căn hộ 45 tầng (DEV fixture) – dự toán', value: 2000e9, pm: 'gdda2', site: 'cht2', investor: 'P10' },
};

(async () => {
  const code = process.argv[2] || 'DEV_dutoan';
  const spec = SPECS[code];
  if (!spec) throw new Error(`không có fixture ${code}`);
  const log = sim.logger(`fixture-${code}`);
  let st = sim.state();
  const cur = st.projects?.[code] ?? {};
  if (cur.tenderId && cur.projectId) { console.log(`${code} đã có fixture (tender #${cur.tenderId}, project #${cur.projectId})`); return; }
  const admin = sim.as('admin'), kd1 = sim.as('kd1'), pm = sim.as(spec.pm);
  const investor = st.partners.investors[spec.investor];

  const tender = cur.tenderId ? { id: cur.tenderId } : await sim.step(log, 'kd1 tạo gói thầu (fixture)', () => kd1.post('/api/tenders', {
    packageCode: null, packageName: `Gói thầu xây lắp – ${spec.name}`, projectId: null, opportunityId: null, investorPartnerId: investor,
    estimatedValue: spec.value, plannedBudget: 0, bidSecurityAmount: Math.round(spec.value * 0.01), issueDate: sim.today(-10),
    submissionDeadline: new Date(Date.UTC(2027, 0, 20, 9)).toISOString(), openingDate: null, ownerUserId: st.users.kd1.id, contractType: 'LUMP_SUM' }), { required: true });
  await sim.updateState(s => { s.projects[code] = { ...(s.projects[code] ?? {}), dev: { name: spec.name, value: spec.value, pm: spec.pm, site: spec.site }, opportunityId: null, tenderId: tender.id }; });

  const prj = await sim.step(log, 'tạo dự án (admin – fixture)', () => admin.post('/api/projects', { projectCode: null, projectName: spec.name, investorPartnerId: investor,
    mainContractorPartnerId: null, projectTypeId: null, branchId: null, opportunityId: null, location: 'Bình Dương (mô phỏng)', contractValue: spec.value,
    budgetAmount: Math.round(spec.value * 0.88), currencyCode: 'VND', startDate: sim.today(14), plannedEndDate: sim.today(spec.value > 500e9 ? 1080 : 420),
    projectManagerUserId: st.users[spec.pm].id, description: 'DEV fixture cho phase 02/04 dự toán (mô phỏng)' }), { required: true });
  const inst = await sim.step(log, 'GĐ dự án trình kích hoạt', () => pm.post(`/api/projects/${prj.id}/submit-activation`), { required: true });
  await sim.step(log, 'TGĐ duyệt kích hoạt', () => sim.approveAll(typeof inst === 'object' ? inst.instanceId ?? inst.id : inst), { required: true });
  const p2 = await admin.get(`/api/projects/${prj.id}`);
  await sim.updateState(s => { Object.assign(s.projects[code], { projectId: prj.id, projectCode: p2.projectCode, mainContract: { id: null, contractNo: null, value: spec.value } }); });
  console.log(`FIXTURE ${code} OK: gói thầu #${tender.id}, dự án ${p2.projectCode} (${p2.status})`);
})().catch(e => { console.error(e); process.exit(1); });
