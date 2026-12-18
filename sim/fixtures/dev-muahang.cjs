/*
 * Fixture phát triển cho phase 06-vattu-muahang-kho (agent "muahang"). KHÔNG dùng khi chạy thật P01..P10.
 *   node sim/fixtures/dev-muahang.cjs [S|L]      S: DEV_muahang (~30 tỷ) · L: DEV_muahang_L (~1.500 tỷ, để có PO ≥ 5 tỷ)
 * Tạo dự án "(DEV fixture)" đã kích hoạt + WBS + BOQ thi công (dòng gắn WBS) và ghi state.projects[DEV_…] giả định đầu ra phase 03/04:
 *   projectId, projectCode, wbs: {items:[{id,code,name}]}, constructionBoqId, packagesPlan: [{code,name,boqItemIds,value,kind}]
 * Thiết lập fixture bằng admin (dữ liệu tiền đề của phase trước), kích hoạt dự án do gd duyệt. DỮ LIỆU MÔ PHỎNG.
 */
const sim = require('../lib.cjs');

const SIZE = (process.argv[2] || 'S').toUpperCase();
const code = SIZE === 'L' ? 'DEV_muahang_L' : 'DEV_muahang';
const scale = SIZE === 'L' ? 50 : 1; // nhân khối lượng

// WBS: code, tên ; BOQ: hạng mục (section) → dòng (mô tả, ĐVT, KL, đơn giá, wbs, gói)
const WBS = [['01', 'Phần ngầm'], ['01.01', 'Móng – đài cọc'], ['02', 'Phần thân'], ['02.01', 'Cột – dầm – sàn'], ['03', 'Hoàn thiện'], ['03.01', 'Xây – trát'], ['04', 'Cơ điện'], ['04.01', 'Điện chiếu sáng']];
const BOQ = [ // mô tả / ĐVT theo kiểu phase 04 (dutoan-lib GROUPS)
  ['A', 'Phần móng', [
    ['Cốt thép móng CB400-V', 'TAN', 42, 21500000, '01.01', 'THEP'],
    ['Bê tông móng, giằng móng M350 (bê tông thương phẩm)', 'M3', 650, 1850000, '01.01', 'BTTP'],
  ]],
  ['B', 'Phần thân', [
    ['Cốt thép dầm sàn CB400-V', 'TAN', 95, 21600000, '02.01', 'THEP'],
    ['Bê tông vách, lõi thang M400', 'M3', 1200, 2050000, '02.01', 'BTTP'],
  ]],
  ['C', 'Hoàn thiện', [
    ['Xây tường gạch không nung dày 200, vữa M75', 'M3', 330, 1600000, '03.01', 'GACH'],
    ['Trát tường trong vữa M75 dày 15', 'M2', 5300, 102000, '03.01', 'XMCD'],
    ['Cát san nền', 'M3', 630, 262000, '03.01', 'XMCD'],
  ]],
  ['D', 'Cơ điện', [
    ['Cáp điện CXV/DSTA các loại', 'M', 1130, 424000, '04.01', 'TBD'],
    ['Tủ điện tổng MSB (cung cấp, lắp đặt)', 'TB', 1, 640000000, '04.01', 'TBD'],
  ]],
];
const PKG_NAMES = { THEP: 'Thép xây dựng', BTTP: 'Bê tông thương phẩm', GACH: 'Gạch xây', XMCD: 'Xi măng – cát – đá', TBD: 'Thiết bị điện' };

(async () => {
  const st = sim.state();
  if (st.projects?.[code]?.projectId) { console.log(`${code} đã có (#${st.projects[code].projectId})`); return; }
  const admin = sim.as('admin');
  const run = Date.now().toString().slice(-5);
  const value = BOQ.flatMap(s => s[2]).reduce((t, l) => t + l[2] * (l[1] === 'TB' ? 1 : scale) * l[3], 0) / 0.45; // vật tư ≈ 45% giá trị HĐ
  const project = await admin.post('/api/projects', { projectCode: null, projectName: `Mua hàng – kho (DEV fixture ${SIZE}) ${run}`, investorPartnerId: st.partners.investors.P01,
    mainContractorPartnerId: null, projectTypeId: null, branchId: null, opportunityId: null, location: 'Bình Dương (mô phỏng)', contractValue: Math.round(value), budgetAmount: Math.round(value * 0.88),
    currencyCode: 'VND', startDate: '2026-12-01', plannedEndDate: '2028-06-30', projectManagerUserId: st.users.gdda1.id, description: 'DEV fixture cho agent muahang (mô phỏng)' });
  console.log('dự án', project.projectCode, project.status);
  try {
    const inst = await admin.post(`/api/projects/${project.id}/submit-activation`);
    const r = await sim.approveAll(inst);
    console.log('kích hoạt:', r.status);
  } catch (e) { console.log('kích hoạt lỗi:', e.message); }
  const wbs = {};
  for (const [c, n] of WBS) {
    const parent = c.includes('.') ? wbs[c.split('.')[0]] : null;
    const r = await admin.post(`/api/projects/${project.id}/wbs`, { parentId: parent?.id ?? null, wbsCode: c, wbsName: `${n} (mô phỏng)`, weight: 1 });
    const it = r.items.find(i => i.wbsCode === c);
    wbs[c] = { id: it.id, code: c, name: n };
  }
  const catalog = await admin.get('/api/materials/catalog');
  const uom = c => catalog.uoms.find(u => u.uomCode === c).id;
  let boq = await admin.post('/api/boqs', { boqName: `BOQ thi công (DEV fixture ${SIZE})`, boqType: 'CONSTRUCTION', projectId: project.id, currencyCode: 'VND' });
  const pk = {};
  let sort = 1;
  for (const [no, title, lines] of BOQ) {
    boq = await admin.post(`/api/boqs/${boq.id}/items`, { parentItemId: null, itemNo: no, itemType: 'SECTION', description: title, specification: null, uomId: null, quantity: 0, unitPrice: 0, materialId: null, costCodeId: null, sortOrder: sort++ });
    const secId = boq.items.find(i => i.itemNo === no).id;
    let k = 1;
    for (const [desc, u, q, p, w, pkg] of lines) {
      const itemNo = `${no}.${k++}`;
      const qq = u === 'TB' ? q : q * scale;
      boq = await admin.post(`/api/boqs/${boq.id}/items`, { parentItemId: secId, itemNo, itemType: 'WORK', description: desc, specification: null, uomId: uom(u), quantity: qq, unitPrice: p, materialId: null, costCodeId: null, sortOrder: sort++, wbsItemId: wbs[w].id });
      const it = boq.items.find(i => i.itemNo === itemNo);
      pk[pkg] ??= { code: pkg, name: PKG_NAMES[pkg], boqId: boq.id, boqItemIds: [], value: 0, kind: 'MATERIAL', items: [] };
      pk[pkg].boqItemIds.push(it.id); pk[pkg].value += qq * p;
      pk[pkg].items.push({ boqItemId: it.id, itemNo, description: desc, uomId: uom(u), uomCode: u, quantity: qq, unitPrice: p, amount: qq * p, wbsItemId: wbs[w].id, costCodeId: null });
    }
  }
  // BOQ thi công được duyệt (qs2 trình → qs1 duyệt) như đầu ra phase 04
  const rv = await sim.as('qs2').post(`/api/boqs/${boq.id}/submit-review`, { note: 'DEV fixture' });
  console.log('duyệt BOQ thi công:', (await sim.approveAll(rv.reviewInstanceId)).status);
  await sim.updateState(s => {
    s.projects[code] = { projectId: project.id, projectCode: project.projectCode, fixture: true, value: Math.round(value), pm: 'gdda1', site: 'cht1',
      wbs: { nodes: Object.fromEntries(Object.values(wbs).map(w => [w.code, w.id])) }, constructionBoqId: boq.id,
      packagesPlan: [...Object.values(pk), { code: 'TP-HOANTHIEN', name: 'Thầu phụ hoàn thiện (không thuộc phase 06)', boqItemIds: [], value: 1e9, kind: 'SUBCONTRACT' }] };
  });
  console.log(`${code}: dự án #${project.id}, BOQ #${boq.id}, ${Object.keys(pk).length} gói MATERIAL`, Object.values(pk).map(p => `${p.code}=${(p.value / 1e9).toFixed(2)} tỷ`).join(', '));
})().catch(e => { console.error(e); process.exit(1); });
