/*
 * Fixture cho phase 05-thauphu (chỉ để phát triển/thử): dự án DEV đã kích hoạt + BOQ thi công đã duyệt + packagesPlan giả định
 * giống đầu ra của 04-dutoan-thicong.
 *   node sim/fixtures/dev-thauphu.cjs DEV_thauphu      (dự án nhỏ ~20 tỷ: 2 gói thầu phụ + 1 gói vật tư)
 *   node sim/fixtures/dev-thauphu.cjs DEV_thauphu_L    (dự án lớn ~600 tỷ: 9 gói thầu phụ + 2 gói vật tư)
 * Ghi state.projects[code] = { dev: {name, value, pm, site}, projectId, projectCode, constructionBoqId, mainContract:{value}, packagesPlan }.
 * DỮ LIỆU MÔ PHỎNG – khối lượng/đơn giá giả lập.
 */
const sim = require('../lib.cjs');

const SPECS = {
  DEV_thauphu: { name: 'Nhà điều hành 3 tầng (DEV fixture) – thầu phụ', value: 20e9, pm: 'gdda1', site: 'cht1', scale: 1,
    packages: [['NM', 'Cọc khoan nhồi & móng', 'SUBCONTRACT', 3], ['MEP', 'Cơ điện (M&E)', 'SUBCONTRACT', 3], ['VT', 'Thép & bê tông cấp cho công trường', 'MATERIAL', 2]] },
  DEV_thauphu_L: { name: 'Tổ hợp văn phòng 30 tầng (DEV fixture) – thầu phụ', value: 600e9, pm: 'gdda2', site: 'cht2', scale: 30,
    packages: [['CK', 'Cọc khoan nhồi D1200', 'SUBCONTRACT', 4], ['TH', 'Tường vây – tầng hầm', 'SUBCONTRACT', 4], ['KCT', 'Kết cấu thép mái & sảnh', 'SUBCONTRACT', 3],
      ['DIEN', 'Hệ thống điện', 'SUBCONTRACT', 4], ['HVAC', 'Điều hòa thông gió', 'SUBCONTRACT', 3], ['CTN', 'Cấp thoát nước', 'SUBCONTRACT', 3],
      ['PCCC', 'Phòng cháy chữa cháy', 'SUBCONTRACT', 3], ['HT', 'Hoàn thiện nội thất sảnh', 'SUBCONTRACT', 4], ['NK', 'Nhôm kính mặt dựng', 'SUBCONTRACT', 3],
      ['VT1', 'Thép xây dựng', 'MATERIAL', 2], ['VT2', 'Bê tông thương phẩm', 'MATERIAL', 2]] },
};
// mẫu hạng mục: mô tả, ĐVT, khối lượng cơ sở, đơn giá (mô phỏng)
const ITEMS = [['m3', 120, 2_450_000], ['m2', 900, 650_000], ['tan', 40, 24_000_000], ['m', 600, 380_000], ['bo', 12, 45_000_000]];

(async () => {
  const code = process.argv[2] || 'DEV_thauphu';
  const spec = SPECS[code] ?? (code.startsWith('DEV_thauphu_L') ? SPECS.DEV_thauphu_L : null);
  if (!spec) throw new Error(`không có fixture ${code}`);
  const log = sim.logger(`fixture-${code}`);
  const st = sim.state();
  if (st.projects?.[code]?.packagesPlan) { console.log(`${code} đã có fixture (project #${st.projects[code].projectId})`); return; }
  const admin = sim.as('admin'), qs2 = sim.as('qs2'), pm = sim.as(spec.pm);
  const investor = st.partners.investors.P01;

  // dự án: không vai trò mẫu nào có prj.project.create → fixture tạo bằng admin; kích hoạt qua quy trình PROJECT_ACTIVATION thật
  const prj = await sim.step(log, 'tạo dự án (admin – fixture)', () => admin.post('/api/projects', { projectCode: null, projectName: spec.name, investorPartnerId: investor,
    mainContractorPartnerId: null, projectTypeId: null, branchId: null, opportunityId: null, location: 'Bình Dương (mô phỏng)', contractValue: spec.value,
    budgetAmount: Math.round(spec.value * 0.9), currencyCode: 'VND', startDate: sim.today(-30), plannedEndDate: sim.today(700), projectManagerUserId: st.users[spec.pm].id,
    description: 'DEV fixture cho phase 05-thauphu (mô phỏng)' }), { required: true });
  const inst = await sim.step(log, 'trình kích hoạt dự án', () => pm.post(`/api/projects/${prj.id}/submit-activation`), { required: true });
  await sim.step(log, 'TGĐ duyệt kích hoạt', () => sim.approveAll(typeof inst === 'object' ? inst.instanceId ?? inst.id : inst), { required: true });

  // BOQ thi công do kỹ sư dự toán lập, Trưởng phòng dự toán duyệt
  const uoms = (await admin.get('/api/materials/catalog')).uoms;
  const uomId = c => (uoms.find(u => u.uomCode.toLowerCase() === c) ?? uoms.find(u => u.uomCode.toLowerCase().startsWith(c.slice(0, 1))) ?? uoms[0]).id;
  let boq = await sim.step(log, 'tạo BOQ thi công', () => qs2.post('/api/boqs', { boqName: 'BOQ thi công (DEV fixture)', boqType: 'CONSTRUCTION', projectId: prj.id, tenderPackageId: null, currencyCode: 'VND' }), { required: true });
  const plan = [];
  let sort = 1;
  for (const [pc, pname, kind, n] of spec.packages) {
    boq = await qs2.post(`/api/boqs/${boq.id}/items`, { parentItemId: null, itemNo: pc, itemType: 'SECTION', description: pname, specification: null, uomId: null,
      quantity: 0, unitPrice: 0, materialId: null, costCodeId: null, sortOrder: sort++ });
    const sec = boq.items.find(i => i.itemNo === pc && i.itemType === 'SECTION');
    const ids = [];
    for (let k = 1; k <= n; k++) {
      const [u, q, p] = ITEMS[(k + pc.length) % ITEMS.length];
      const itemNo = `${pc}.${k}`;
      boq = await qs2.post(`/api/boqs/${boq.id}/items`, { parentItemId: sec.id, itemNo, itemType: kind === 'MATERIAL' ? 'MATERIAL' : 'WORK',
        description: `${pname} – hạng mục ${k} (mô phỏng)`, specification: null, uomId: uomId(u), quantity: q * spec.scale, unitPrice: p, materialId: null, costCodeId: null, sortOrder: sort++ });
      ids.push(boq.items.find(i => i.itemNo === itemNo).id);
    }
    const value = boq.items.filter(i => ids.includes(i.id)).reduce((s, i) => s + i.quantity * i.unitPrice, 0);
    plan.push({ code: pc, name: pname, boqItemIds: ids, value, kind });
  }
  log.ok(`BOQ ${boq.boqNo}: ${boq.items.length} dòng`);
  const rev = await sim.step(log, 'trình duyệt BOQ thi công', () => qs2.post(`/api/boqs/${boq.id}/submit-review`, { note: 'DEV fixture' }), { required: true });
  await sim.step(log, 'duyệt BOQ', () => sim.approveAll(rev.reviewInstanceId ?? rev.workflowInstanceId), { required: true });
  const b2 = await qs2.get(`/api/boqs/${boq.id}`);
  if (!['APPROVED', 'LOCKED'].includes(b2.status)) throw new Error(`BOQ chưa duyệt: ${b2.status}`);
  const p2 = await admin.get(`/api/projects/${prj.id}`);
  await sim.updateState(s => {
    s.projects[code] = { dev: { name: spec.name, value: spec.value, pm: spec.pm, site: spec.site }, projectId: prj.id, projectCode: p2.projectCode,
      constructionBoqId: boq.id, mainContract: { value: spec.value }, packagesPlan: plan };
  });
  console.log(`FIXTURE ${code} OK: dự án ${p2.projectCode} (${p2.status}), BOQ ${b2.boqNo} ${b2.status}, ${plan.length} gói`);
})().catch(e => { console.error(e); process.exit(1); });
