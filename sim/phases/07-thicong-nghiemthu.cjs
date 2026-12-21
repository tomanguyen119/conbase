/*
 * Phase 07 – Thi công & nghiệm thu (agent "thicong"). DỮ LIỆU MÔ PHỎNG: khối lượng, giờ công, sự cố… là giả lập để kiểm thử.
 *
 * Người làm: chỉ huy trưởng (plan.site: cht1/cht2) + kỹ sư hiện trường ks1 lập; GĐ dự án (plan.pm: gdda1/gdda2) xác nhận / duyệt;
 * kho1 quản lý thiết bị; kt1 lập hồ sơ thanh toán + hóa đơn, kt2 ghi nhận CĐT xác nhận + phiếu thu; duyệt theo quy trình HT_* (sim.approveAll).
 *
 * ĐỌC state.projects[code]:
 *   projectId, projectCode                      (03)  dự án đã kích hoạt (ACTIVE)
 *   mainContract: {id, contractNo, value}       (03)  HĐ chủ đầu tư (REVENUE) – có dòng BOQ hoặc trọn gói
 *   subcontracts: [{packageCode, contractId, subcontractorId, value}]  (05) HĐ thầu phụ đã hiệu lực
 *   wbs (04, không bắt buộc) – WBS đọc lại từ API; nếu dự án chưa có WBS, GĐ dự án lập WBS mô phỏng.
 * GHI state.projects[code]:
 *   progress:      {wbsLeaves, tasks, milestones, dependencies, diaries, verifiedEntries, percent, baselineId, timesheets, …}
 *   site:          {inspections, ncrs, safety, incidents, fieldIssues, photos, equipment: [ids]}
 *   acceptances:   [{round, id, no, date, total, status}]                    nghiệm thu với chủ đầu tư theo đợt
 *   paymentClaims: [{round, id, no, gross, net, vat, certified, receivableId, status}]
 *   arInvoices:    [{round, id, no, subtotal, vat, status}]
 *   receipts:      [{round, id, no, amount}]
 *   subAcceptances:[{round, contractId, packageCode, id, no, total, status}] nghiệm thu thầu phụ (đã duyệt, CHƯA lập hồ sơ thanh toán – phase 08 làm)
 *   portal:        {enabled, clientUserName, clientPassword?, reportIds, publications}
 *   thicong:       {rounds, dates, …} – nội bộ để chạy lại không trùng
 *
 * Fixture phát triển: code DEV_thicong (tên chứa "(DEV fixture)") – dự án + BOQ + HĐ CĐT có dòng + 2 HĐ thầu phụ tạo bằng API (admin chỉ dùng cho
 * phần không vai trò nào có quyền: tạo dự án / hợp đồng – xem bugs-thicong.md).
 */
const zlib = require('zlib');
const sim = require('../lib.cjs');

const KEY = '07-thicong-nghiemthu';
const TODAY = sim.today(0);
const addDays = (iso, n) => { const d = new Date(iso + 'T00:00:00Z'); d.setUTCDate(d.getUTCDate() + n); return d.toISOString().slice(0, 10); };
const dow = iso => new Date(iso + 'T00:00:00Z').getUTCDay();
const clamp = (x, a, b) => Math.max(a, Math.min(b, x));
const smooth = t => { t = clamp(t, 0, 1); return t * t * (3 - 2 * t); };
const r3 = x => Math.floor(x * 1000 + 1e-9) / 1000;
const fmt = n => Number(n).toLocaleString('vi-VN');
/** Bộ sinh số giả ngẫu nhiên xác định theo mã dự án (chạy lại cho cùng số liệu). */
function rng(seedStr) { let h = 2166136261; for (const c of seedStr) h = Math.imul(h ^ c.charCodeAt(0), 16777619); return () => { h = Math.imul(h ^ (h >>> 15), 2246822507); h = Math.imul(h ^ (h >>> 13), 3266489909); return ((h ^= h >>> 16) >>> 0) / 4294967296; }; }

/** PNG nhỏ tự sinh (ảnh hiện trường mô phỏng): khối màu + sọc. */
function makePng(w, h, [r, g, b], stripe = 0) {
  const crcTable = Array.from({ length: 256 }, (_, n) => { let c = n; for (let k = 0; k < 8; k++) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1; return c >>> 0; });
  const crc = buf => { let c = 0xffffffff; for (const x of buf) c = crcTable[(c ^ x) & 0xff] ^ (c >>> 8); return (c ^ 0xffffffff) >>> 0; };
  const chunk = (type, data) => { const len = Buffer.alloc(4); len.writeUInt32BE(data.length); const td = Buffer.concat([Buffer.from(type), data]); const c = Buffer.alloc(4); c.writeUInt32BE(crc(td)); return Buffer.concat([len, td, c]); };
  const raw = Buffer.alloc((w * 3 + 1) * h);
  for (let y = 0; y < h; y++) { raw[y * (w * 3 + 1)] = 0; for (let x = 0; x < w; x++) { const s = ((x + y + stripe) % 16) < 3; const o = y * (w * 3 + 1) + 1 + x * 3; raw[o] = s ? 255 - r : r; raw[o + 1] = s ? 255 - g : g; raw[o + 2] = s ? 255 - b : b; } }
  const ihdr = Buffer.alloc(13); ihdr.writeUInt32BE(w, 0); ihdr.writeUInt32BE(h, 4); ihdr[8] = 8; ihdr[9] = 2; ihdr[10] = 0; ihdr[11] = 0; ihdr[12] = 0;
  return Buffer.concat([Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]), chunk('IHDR', ihdr), chunk('IDAT', zlib.deflateSync(raw)), chunk('IEND', Buffer.alloc(0))]);
}
const pdfBlob = text => new Blob([Buffer.from(`%PDF-1.4\n% ${text.replace(/[^\x20-\x7e]/g, '?')}\n1 0 obj<<>>endobj\ntrailer<<>>\n%%EOF\n`)], { type: 'application/pdf' });

async function uploadDoc(c, projectId, title, fileName) {
  const f = new FormData();
  f.append('File', pdfBlob(title), fileName); f.append('Title', title); f.append('Category', 'OTHER'); f.append('ProjectId', String(projectId));
  return c.post('/api/documents', undefined, { form: f });
}
async function uploadPhoto(c, url, png, fields) {
  const f = new FormData();
  f.append('File', new Blob([png], { type: 'image/png' }), fields.name ?? 'anh.png');
  for (const [k, v] of Object.entries(fields)) if (k !== 'name' && v != null) f.append(k, String(v));
  return c.post(url, undefined, { form: f });
}

/** Số đợt nghiệm thu theo quy mô: 20 tỷ → 3, 2.000 tỷ → 12. */
const roundsFor = v => clamp(Math.round(3 + 9 * Math.log(Math.max(v, 20e9) / 20e9) / Math.log(100)), 3, 12);
/** Khoảng thời gian thi công mô phỏng (ngày, lùi từ hôm nay). */
const spanFor = v => clamp(Math.round(45 + 135 * Math.log(Math.max(v, 20e9) / 20e9) / Math.log(100)), 45, 180);
/** Số ngày nhật ký công trường liên tục. */
const diaryDaysFor = v => clamp(Math.round(8 + 40 * Math.log(Math.max(v, 20e9) / 20e9) / Math.log(100)), 8, 48);

// ======================================================================================================================================
// Fixture phát triển (chỉ khi code = DEV_thicong và chưa có dự án)
// ======================================================================================================================================
async function buildFixture(code, log) {
  const st = sim.state();
  const admin = sim.as('admin'); const qs2 = sim.as('qs2');
  const investorId = st.partners.investors.P03;
  const F = code === 'DEV_thicong' ? 1 : 10;             // DEV_thicong2: quy mô ×10 (≈ 400 tỷ, 9 đợt), gói MEP trọn gói
  const value = 30e9 * F;
  const p0 = st.projects[code] ?? {};
  let projectId = p0.projectId;
  if (!projectId) {
    const p = await sim.step(log, 'fixture: tạo dự án (DEV fixture)', () => admin.post('/api/projects', {
      projectName: `(DEV fixture) ${F > 1 ? 'Tổ hợp văn phòng 20 tầng' : 'Nhà điều hành 5 tầng'} – thi công & nghiệm thu [${code}]`, investorPartnerId: investorId, contractValue: value, budgetAmount: 25e9 * F,
      currencyCode: 'VND', startDate: addDays(TODAY, -150), plannedEndDate: addDays(TODAY, 200), projectManagerUserId: st.users.gdda1.id,
      description: 'Dự án fixture phát triển phase 07 (mô phỏng)' }), { required: true });
    const inst = await admin.post(`/api/projects/${p.id}/submit-activation`);
    await sim.approveAll(typeof inst === 'object' ? inst.id ?? inst.instanceId : inst);
    const after = await admin.get(`/api/projects/${p.id}`);
    if (after.status !== 'ACTIVE') throw new Error(`fixture: dự án chưa ACTIVE (${after.status})`);
    projectId = p.id;
    await sim.updateState(s => { s.projects[code] = { ...(s.projects[code] ?? {}), projectId, projectCode: after.projectCode, plan: { code, name: after.projectName, value, investorPartnerId: investorId, pm: 'gdda1', site: 'cht1' } }; });
    log.ok(`fixture: dự án ${after.projectCode} ACTIVE (TGĐ kích hoạt)`);
  }
  let prj = sim.state().projects[code];
  if (!prj.constructionBoqId) {
    const uoms = (await qs2.get('/api/materials/catalog')).uoms; const U = c => uoms.find(u => u.uomCode === c).id;
    let boq = await qs2.post('/api/boqs', { boqName: 'BOQ hợp đồng (DEV fixture)', boqType: 'CONTRACT', projectId, currencyCode: 'VND' });
    const sections = [
      ['A', 'Phần móng', [['A.1', 'Đào đất hố móng', 'M3', 3200, 180_000], ['A.2', 'Bê tông móng M300', 'M3', 1450, 2_150_000], ['A.3', 'Cốt thép móng', 'TAN', 160, 24_500_000], ['A.4', 'Cọc khoan nhồi D800', 'M', 2400, 3_100_000]]],
      ['B', 'Phần thân', [['B.1', 'Bê tông cột, dầm, sàn M350', 'M3', 2600, 2_350_000], ['B.2', 'Cốt thép thân', 'TAN', 310, 24_800_000], ['B.3', 'Ván khuôn', 'M2', 14500, 210_000], ['B.4', 'Xây tường gạch', 'M3', 900, 1_650_000]]],
      ['C', 'Hoàn thiện & cơ điện', [['C.1', 'Trát, bả, sơn hoàn thiện', 'M2', 21000, 165_000], ['C.2', 'Lát sàn gạch granite', 'M2', 5200, 520_000], ['C.3', 'Hệ thống điện', 'HT', 1, 1_150_000_000], ['C.4', 'Cấp thoát nước', 'HT', 1, 620_000_000]]],
    ];
    let sort = 1;
    for (const [no, name, items] of sections) {
      boq = await qs2.post(`/api/boqs/${boq.id}/items`, { parentItemId: null, itemNo: no, itemType: 'SECTION', description: name, quantity: 0, unitPrice: 0, sortOrder: sort++ });
      const parent = boq.items.find(i => i.itemNo === no);
      for (const [ino, desc, uom, q, up] of items)
        boq = await qs2.post(`/api/boqs/${boq.id}/items`, { parentItemId: parent.id, itemNo: ino, itemType: 'WORK', description: `${desc} (mô phỏng)`, uomId: U(uom), quantity: uom === 'HT' ? q : q * F, unitPrice: uom === 'HT' ? up * F : up, sortOrder: sort++ });
    }
    const rv = await qs2.post(`/api/boqs/${boq.id}/submit-review`, { note: 'Trình duyệt BOQ hợp đồng (DEV fixture)' });
    await sim.approveAll(rv.reviewInstanceId);
    boq = await qs2.get(`/api/boqs/${boq.id}`);
    const works = boq.items.filter(i => i.itemType === 'WORK');
    await sim.updateState(s => { s.projects[code].constructionBoqId = boq.id; s.projects[code].fixtureBoqItems = works.map(w => ({ id: w.id, itemNo: w.itemNo, q: w.quantity, up: w.unitPrice })); });
    log.ok(`fixture: BOQ hợp đồng ${works.length} dòng, tổng ${fmt(works.reduce((a, w) => a + w.quantity * w.unitPrice, 0))} – qs1 duyệt`);
  }
  prj = sim.state().projects[code];
  const items = prj.fixtureBoqItems;
  const mkContract = async (body) => {
    let c = await admin.post('/api/contracts', { currencyCode: 'VND', warrantyMonths: 12, pricingType: 'UNIT_PRICE', signedDate: addDays(TODAY, -160), ...body });
    c = await admin.post(`/api/contracts/${c.id}/submit`);
    await sim.approveAll(c.workflowInstanceId);
    c = await admin.get(`/api/contracts/${c.id}`);
    if (c.status !== 'ACTIVE') throw new Error(`fixture: HĐ ${c.contractNo} chưa ACTIVE (${c.status})`);
    return c;
  };
  if (!prj.mainContract) {
    const c = await mkContract({ contractType: 'INVESTOR', projectId, partnerId: investorId, contractName: '(DEV fixture) HĐ thi công xây dựng nhà điều hành', vatRate: 8,
      advancePercent: 0, retentionPercent: 5, originalValue: 0, lines: items.map(i => ({ boqItemId: i.id, quantity: i.q, unitPrice: i.up })),
      paymentTerms: [{ description: 'Thanh toán theo khối lượng nghiệm thu từng đợt', termType: 'PROGRESS', percent: 95, dueDays: 30 }, { description: 'Giữ lại bảo hành', termType: 'RETENTION_RELEASE', percent: 5, dueDays: 365 }] });
    await admin.put(`/api/projects/${projectId}/investor-contract`, { contractId: c.id }).catch(e => log.fail('fixture: gắn HĐ CĐT cho dự án', e));
    await sim.updateState(s => { s.projects[code].mainContract = { id: c.id, contractNo: c.contractNo, value: c.currentValue }; });
    log.ok(`fixture: HĐ CĐT ${c.contractNo} ${fmt(c.currentValue)} ACTIVE (quy trình song song)`);
  }
  prj = sim.state().projects[code];
  if (!prj.subcontracts) {
    const subs = st.partners.subcontractors;
    const defs = [
      { packageCode: 'GT-MONG', sub: subs[1], name: 'Thi công phần móng (thầu phụ)', items: items.filter(i => i.itemNo.startsWith('A.')) },
      { packageCode: 'GT-MEP', sub: subs[0], name: 'Thi công điện, cấp thoát nước (thầu phụ)', items: items.filter(i => ['C.3', 'C.4'].includes(i.itemNo)) },
    ];
    const out = [];
    for (const d of defs) {
      const lump = F > 1 && d.packageCode === 'GT-MEP';
      const c = await mkContract({ contractType: 'SUBCONTRACT', projectId, partnerId: d.sub.id, contractName: `(DEV fixture) ${d.name}`, vatRate: 8, advancePercent: 0, retentionPercent: 5,
        pricingType: lump ? 'LUMP_SUM' : 'UNIT_PRICE', originalValue: lump ? Math.round(d.items.reduce((a, i) => a + i.q * i.up, 0) * 0.82) : 0,
        lines: lump ? [] : d.items.map(i => ({ boqItemId: i.id, quantity: i.q, unitPrice: Math.round(i.up * 0.82) })),
        paymentTerms: [{ description: 'Thanh toán theo khối lượng nghiệm thu', termType: 'PROGRESS', percent: 95, dueDays: 30 }] });
      out.push({ packageCode: d.packageCode, contractId: c.id, contractNo: c.contractNo, subcontractorId: d.sub.id, value: c.currentValue });
      log.ok(`fixture: HĐ thầu phụ ${c.contractNo} (${d.sub.name}) ${fmt(c.currentValue)} ACTIVE`);
    }
    await sim.updateState(s => { s.projects[code].subcontracts = out; });
  }
}

// ======================================================================================================================================
// Phase
// ======================================================================================================================================
module.exports = {
  key: KEY,
  needs: ['03-trungthau-hopdong', '04-dutoan-thicong', '05-thauphu'],
  async run(code, log) {
    if (code.startsWith('DEV_') && !sim.state().projects[code]?.subcontracts) await buildFixture(code, log);
    let st = sim.state();
    const prj0 = st.projects[code] ?? {};
    const plan = st.projectPlan.find(p => p.code === code) ?? prj0.plan;
    if (!plan) throw new Error(`không có kế hoạch dự án ${code}`);
    if (!prj0.projectId || !prj0.mainContract?.id) throw new Error(`${code}: thiếu projectId / mainContract (phase 03 chưa chạy)`);
    const projectId = prj0.projectId;
    const planIndex = Math.max(0, st.projectPlan.findIndex(p => p.code === code));
    const R = rng(code);
    const pmKey = plan.pm, siteKey = plan.site, engKey = 'ks1';
    const pm = sim.as(pmKey), site = sim.as(siteKey), eng = sim.as(engKey), kho = sim.as('kho1');
    const kt1 = sim.as('kt1'), kt2 = sim.as('kt2'), ktt = sim.as('ktt');
    const U = k => st.users[k].id;
    const value = Number(prj0.mainContract.value ?? plan.value);
    const N = roundsFor(value), SPAN = spanFor(value), DIARY_DAYS = diaryDaysFor(value);
    const t0 = addDays(TODAY, -SPAN);
    const roundDate = k => addDays(TODAY, -Math.round(SPAN * (N - k) / N));
    const dateAt = t => addDays(t0, Math.round(SPAN * clamp(t, 0, 1)));
    const save = fn => sim.updateState(s => { s.projects[code] ??= {}; fn(s.projects[code]); });
    await save(p => { p.thicong ??= {}; p.thicong.rounds = N; p.thicong.span = SPAN; p.thicong.startDate = t0; });
    log.ok(`${code}: giá trị HĐ ${fmt(value)} → ${N} đợt nghiệm thu trong ${SPAN} ngày (${t0} → ${TODAY}); GĐDA ${pmKey}, CHT ${siteKey}`);

    const project = await sim.step(log, 'đọc dự án', () => pm.get(`/api/projects/${projectId}`), { required: true });
    if (project.status !== 'ACTIVE') throw new Error(`${code}: dự án ${project.projectCode} không ở trạng thái ACTIVE (${project.status})`);
    const main = await sim.step(log, 'đọc HĐ chủ đầu tư', () => pm.get(`/api/contracts/${prj0.mainContract.id}`), { required: true });
    const subs = [];
    for (const s of prj0.subcontracts ?? []) {
      const c = await sim.step(log, `đọc HĐ thầu phụ ${s.packageCode}`, () => pm.get(`/api/contracts/${s.contractId}`));
      if (c && ['ACTIVE', 'COMPLETED'].includes(c.status)) subs.push({ ...s, detail: c });
      else if (c) log.fail(`HĐ thầu phụ ${c.contractNo} không hiệu lực (${c.status}) – bỏ qua nghiệm thu thầu phụ`, new Error(c.status));
    }

    // ---------------------------------------------------------------------------------------------------------------- 1. WBS + baseline
    let wbs = await pm.get(`/api/projects/${projectId}/wbs`);
    if (!wbs.items.some(i => i.isLeaf)) {
      await sim.step(log, `GĐDA ${pmKey} lập WBS thi công (chưa có từ phase 04)`, async () => {
        const L = clamp(Math.round(6 + 34 * Math.log(Math.max(value, 20e9) / 20e9) / Math.log(100)), 6, 40);
        const groups = [['1', 'Chuẩn bị & phần ngầm', ['Mặt bằng, lán trại', 'Cọc, tường vây', 'Đào đất, chống vách', 'Đài móng, giằng móng', 'Tầng hầm']],
          ['2', 'Kết cấu phần thân', ['Cột, vách', 'Dầm, sàn', 'Cầu thang', 'Mái', 'Kết cấu thép']],
          ['3', 'Kiến trúc & hoàn thiện', ['Xây tường', 'Trát, bả, sơn', 'Lát, ốp', 'Cửa, vách kính', 'Trần thạch cao']],
          ['4', 'Cơ điện (MEP)', ['Điện động lực, chiếu sáng', 'Cấp thoát nước', 'Điều hòa thông gió', 'PCCC', 'Thang máy']],
          ['5', 'Hạ tầng ngoài nhà & bàn giao', ['Đường nội bộ', 'Cây xanh', 'Thoát nước ngoài nhà', 'Chạy thử, nghiệm thu PCCC', 'Hồ sơ hoàn công']]];
        const per = Math.ceil(L / groups.length);
        let gi = 0;
        for (const [gc, gname, leaves] of groups) {
          const gs = gi / groups.length * 0.75, ge = Math.min(1, gs + 0.45);
          const parent = await pm.post(`/api/projects/${projectId}/wbs`, { parentId: null, wbsCode: gc, wbsName: gname, sortOrder: gi + 1, plannedStart: dateAt(gs), plannedEnd: dateAt(ge), weight: 1, responsibleUserId: U(siteKey), isMilestone: false, nodeType: 'Giai đoạn' });
          const pid = parent.items.find(i => i.wbsCode === gc).id;
          for (let j = 0; j < Math.min(per, leaves.length * 3); j++) {
            const name = leaves[j % leaves.length] + (j >= leaves.length ? ` – khu ${Math.floor(j / leaves.length) + 1}` : '');
            const ls = gs + (ge - gs) * j / (per + 1), le = Math.min(1, ls + (ge - gs) * 0.5);
            await pm.post(`/api/projects/${projectId}/wbs`, { parentId: pid, wbsCode: `${gc}.${j + 1}`, wbsName: name, sortOrder: j + 1, plannedStart: dateAt(ls), plannedEnd: dateAt(le), weight: 1 + Math.round(R() * 4), responsibleUserId: U(j % 2 ? engKey : siteKey), isMilestone: false, nodeType: 'Công việc' });
          }
          gi++;
        }
      });
      wbs = await pm.get(`/api/projects/${projectId}/wbs`);
    }
    const leaves = wbs.items.filter(i => i.isLeaf && i.status !== 'INACTIVE').sort((a, b) => (a.plannedStart ?? '').localeCompare(b.plannedStart ?? '') || a.wbsCode.localeCompare(b.wbsCode, 'vi', { numeric: true }));
    const leafWindow = new Map(leaves.map((l, i) => { const s = 0.7 * i / Math.max(1, leaves.length); return [l.id, [s, Math.min(1, s + 0.35)]]; }));
    log.ok(`WBS: ${wbs.items.length} hạng mục, ${leaves.length} hạng mục lá`);
    if (!sim.state().projects[code].progress?.baselineId) {
      const bl = await sim.step(log, 'GĐDA chốt baseline kế hoạch WBS', () => pm.post(`/api/projects/${projectId}/wbs/baselines`, { baselineName: `Kế hoạch gốc ${t0}`, note: 'Baseline trước thi công (mô phỏng)' }));
      if (bl) await save(p => { p.progress = { ...(p.progress ?? {}), baselineId: bl.id }; });
    }

    // ---------------------------------------------------------------------------------------------------------------- 2. Work management: công việc, phụ thuộc, mốc
    if (!sim.state().projects[code].progress?.tasks) {
      await sim.step(log, 'GĐDA lập kế hoạch công việc (Gantt) theo WBS', async () => {
        const maxTasks = clamp(leaves.length, 1, 60);
        const chosen = leaves.slice(0, maxTasks);
        const tasks = [];
        for (const [i, l] of chosen.entries()) {
          const [s, e] = leafWindow.get(l.id);
          const t = (await pm.post('/api/work/tasks', { projectId, parentTaskId: null, title: `${l.wbsCode} ${l.wbsName}`, description: `Thi công hạng mục ${l.wbsCode} theo WBS (mô phỏng)`,
            priority: i % 5 === 0 ? 'HIGH' : 'MEDIUM', assigneeUserId: U(i % 2 ? engKey : siteKey), wbsItemId: l.id, startDate: dateAt(s), dueDate: dateAt(e),
            estimatedHours: 40 + Math.round(R() * 120), reminderAt: null, requiresApproval: false, isMilestone: false })).task;
          tasks.push({ id: t.id, no: t.taskNo, wbsItemId: l.id, assignee: i % 2 ? engKey : siteKey, start: t.startDate, due: t.dueDate });
        }
        // mốc: một mốc nghiệm thu / đợt (tối đa 12)
        const milestones = [];
        for (let k = 1; k <= N; k++) {
          const m = (await pm.post('/api/work/tasks', { projectId, parentTaskId: null, title: `Mốc nghiệm thu đợt ${k} với chủ đầu tư`, description: null, priority: 'HIGH', assigneeUserId: U(pmKey),
            wbsItemId: null, startDate: null, dueDate: roundDate(k), estimatedHours: null, reminderAt: null, requiresApproval: false, isMilestone: true })).task;
          milestones.push({ id: m.id, no: m.taskNo, round: k, date: m.dueDate });
        }
        // phụ thuộc FS giữa các công việc liên tiếp cùng nhóm WBS (mã cha), và công việc cuối → mốc cuối
        let deps = 0, depFail = 0;
        for (let i = 1; i < tasks.length; i++) {
          const a = chosen[i - 1], b = chosen[i];
          if (a.parentId !== b.parentId) continue;
          const type = tasks[i - 1].due < tasks[i].start ? 'FS' : 'SS'; // chồng thời gian → bắt đầu–bắt đầu
          const r = await pm.raw('POST', '/api/work/gantt/dependencies', { projectId, predecessorTaskId: tasks[i - 1].id, successorTaskId: tasks[i].id, dependencyType: type, lagDays: 0 });
          if (r.status < 300) deps++; else { depFail++; if (depFail <= 2) log.fail(`phụ thuộc ${tasks[i - 1].no} → ${tasks[i].no}`, new sim.SimError(r.status, r.json?.error?.code, r.json?.error?.message, 'POST', '/api/work/gantt/dependencies')); }
        }
        await save(p => { p.progress = { ...(p.progress ?? {}), tasks, milestones, dependencies: deps }; });
        const g = await pm.get(`/api/work/gantt?projectId=${projectId}`);
        log.ok(`Gantt: ${tasks.length} công việc + ${milestones.length} mốc, ${deps} phụ thuộc (lỗi ${depFail}); gantt trả ${g.rows?.length ?? g.tasks?.length ?? '?'} dòng`);
      });
    }

    // ---------------------------------------------------------------------------------------------------------------- 3. Nhật ký công trường hằng ngày
    if (!sim.state().projects[code].progress?.diaries) {
      await sim.step(log, `CHT ${siteKey} lập ${DIARY_DAYS} nhật ký công trường, GĐDA xác nhận`, async () => {
        const existing = new Set((await site.get(`/api/projects/${projectId}/diaries?pageSize=200`)).items.map(d => d.diaryDate));
        const weather = ['Nắng', 'Nắng nhẹ', 'Nhiều mây', 'Mưa rào chiều', 'Mưa nhẹ', 'Nắng nóng'];
        const subsP = subs.map(s => s.subcontractorId);
        let made = 0, returned = 0, d = TODAY, n = 0;
        const scale = clamp(value / 20e9, 1, 100);
        while (n < DIARY_DAYS) {
          if (dow(d) !== 0) {
            n++;
            if (!existing.has(d)) {
              const crews = [{ partnerId: null, tradeName: 'Tổ bê tông – cốt thép', headCount: Math.round(12 * Math.sqrt(scale) + R() * 8) },
                { partnerId: null, tradeName: 'Tổ cốp pha', headCount: Math.round(8 * Math.sqrt(scale) + R() * 6) },
                ...subsP.map((pid, i) => ({ partnerId: pid, tradeName: `Thầu phụ ${subs[i].packageCode}`, headCount: Math.round(6 * Math.sqrt(scale) + R() * 10) }))];
              const wm = weather[Math.floor(R() * weather.length)];
              const dia = await site.post(`/api/projects/${projectId}/diaries`, { diaryDate: d, weatherMorning: wm, weatherAfternoon: weather[Math.floor(R() * weather.length)], temperatureC: 27 + Math.round(R() * 8),
                equipmentSummary: `${1 + Math.round(R() * 3)} máy đào, ${Math.ceil(scale / 20)} cẩu tháp, ${1 + Math.round(R() * 2)} máy bơm bê tông`,
                workSummary: `Thi công ${leaves[Math.floor(R() * leaves.length)]?.wbsName ?? 'hạng mục'}; vận chuyển vật tư; vệ sinh công trường (mô phỏng)`,
                issues: R() < 0.15 ? 'Mưa lớn tạm dừng đổ bê tông 2 giờ' : null, instructions: R() < 0.2 ? 'TVGS yêu cầu bổ sung biên bản lấy mẫu bê tông' : null, manpower: crews });
              await site.post(`/api/site-diaries/${dia.id}/submit`);
              if (made === 1) { // một nhật ký bị trả lại để bổ sung rồi trình lại
                await pm.post(`/api/site-diaries/${dia.id}/return`, { reason: 'Bổ sung số lượng máy thi công thực tế (mô phỏng)' });
                const cur = await site.get(`/api/site-diaries/${dia.id}`);
                await site.put(`/api/site-diaries/${dia.id}`, { diaryDate: cur.diaryDate, weatherMorning: cur.weatherMorning, weatherAfternoon: cur.weatherAfternoon, temperatureC: cur.temperatureC,
                  equipmentSummary: cur.equipmentSummary + '; bổ sung 1 máy lu', workSummary: cur.workSummary, issues: cur.issues, instructions: cur.instructions,
                  manpower: cur.manpower.map(m => ({ partnerId: m.partnerId, tradeName: m.tradeName, headCount: m.headCount })), rowVersion: cur.rowVersion });
                await site.post(`/api/site-diaries/${dia.id}/submit`);
                returned++;
              }
              await pm.post(`/api/site-diaries/${dia.id}/confirm`);
              made++;
            }
          }
          d = addDays(d, -1);
        }
        await save(p => { p.progress = { ...(p.progress ?? {}), diaries: made, diariesReturned: returned }; });
        log.ok(`nhật ký: ${made} ngày lập + xác nhận (1 lần trả lại – trình lại: ${returned})`);
      });
    }

    // ---------------------------------------------------------------------------------------------------------------- 4. Thiết bị thi công
    if (!sim.state().projects[code].site?.equipment) {
      await sim.step(log, 'Kho – thiết bị (kho1): điều động máy, nhật ký máy, chi phí vận hành', async () => {
        const count = clamp(Math.round(1 + Math.log10(value / 20e9) * 1.5), 1, 4);
        const kinds = [['Cẩu tháp QTZ80', 'MACHINE', 'RENTED', 4_500_000], ['Máy đào Komatsu PC200', 'MACHINE', 'OWNED', 3_200_000], ['Xe bơm bê tông 42m', 'VEHICLE', 'RENTED', 6_000_000], ['Máy phát điện 250kVA', 'MACHINE', 'OWNED', 1_800_000]];
        const ids = [];
        let costTotal = 0;
        for (let i = 0; i < count; i++) {
          const [name, type, own, rate] = kinds[i];
          const eq = await kho.post('/api/equipment', { equipmentName: `${name} – ${project.projectCode} (mô phỏng)`, equipmentType: type, model: name.split(' ').slice(-1)[0], serialNo: `SN-${projectId}-${i + 1}`,
            plateNo: type === 'VEHICLE' ? `61C-${String(projectId).slice(-3)}.${i}${i}` : null, ownershipType: own, ownerPartnerId: own === 'RENTED' ? st.partners.suppliers[5].id : null,
            purchaseDate: own === 'OWNED' ? '2024-03-01' : null, purchaseCost: own === 'OWNED' ? 2_400_000_000 : null, usefulLifeMonths: own === 'OWNED' ? 96 : null, residualValue: own === 'OWNED' ? 200_000_000 : null });
          const from = addDays(TODAY, -Math.min(SPAN, 40));
          await kho.post(`/api/equipment/${eq.id}/assign`, { projectId, fromDate: from, dailyRate: rate, responsibleUserId: U(siteKey) });
          for (let d = 0; d < 5; d++) {
            const day = addDays(TODAY, -(d * 3 + 1));
            await kho.post(`/api/equipment/${eq.id}/usage`, { usageDate: day, hours: 6 + Math.round(R() * 4), fuelLiters: type === 'MACHINE' ? 80 + Math.round(R() * 60) : 40, operatorName: `Thợ vận hành ${i + 1}`, note: 'Ca máy (mô phỏng)' });
          }
          for (const [ct, amt] of [['FUEL', 12_000_000 + Math.round(R() * 8e6)], ['OPERATOR', 9_000_000], own === 'RENTED' ? ['TRANSPORT', 3_000_000] : ['REPAIR', 4_500_000]]) { // máy thuê: tiền thuê đã tính theo đơn giá ngày của lệnh điều động (máy chủ chặn ghi trùng RENTAL)
            await kho.post(`/api/equipment/${eq.id}/costs`, { projectId, costDate: addDays(TODAY, -2), costType: ct, amount: amt, description: `${ct} tháng 12 – ${name} (mô phỏng)` });
            costTotal += amt;
          }
          ids.push(eq.id);
        }
        // CHT có cần ghi nhật ký máy không? (quyền thực tế ngoài công trường)
        const probe = await site.raw('POST', `/api/equipment/${ids[0]}/usage`, { usageDate: TODAY, hours: 1, fuelLiters: null, operatorName: 'CHT', note: 'thử quyền' });
        await save(p => { p.site = { ...(p.site ?? {}), equipment: ids, equipmentCost: costTotal, siteEngineerUsageStatus: probe.status }; });
        log.ok(`thiết bị: ${ids.length} máy điều động, chi phí vận hành ${fmt(costTotal)}; CHT ghi nhật ký máy → ${probe.status}`);
      });
    }

    // ---------------------------------------------------------------------------------------------------------------- 5. QA/QC, an toàn, sự cố, hiện trường
    if (!sim.state().projects[code].site?.inspections) {
      await sim.step(log, 'QA/QC: kiểm tra công việc, không đạt → NCR → khắc phục → kiểm tra lại', async () => {
        const nInsp = clamp(Math.round(leaves.length / 3), 3, 15);
        let pass = 0, fail = 0, ncrs = 0;
        for (let i = 0; i < nInsp; i++) {
          const l = leaves[Math.floor(i * leaves.length / nInsp)];
          const insp = await eng.post(`/api/projects/${projectId}/inspections`, { inspectionType: i % 4 === 3 ? 'HOLD_POINT' : 'WORK', wbsItemId: l.id, inspectionDate: addDays(TODAY, -Math.round((nInsp - i) * SPAN / nInsp)), inspectorUserId: U(engKey), findings: null });
          if (i % 3 === 1) {
            await eng.post(`/api/inspections/${insp.id}/complete`, { result: 'FAIL', findings: `Rỗ mặt bê tông, sai lệch cao độ ${10 + i} mm tại ${l.wbsName} (mô phỏng)` });
            fail++;
            const resp = subs[i % Math.max(1, subs.length)]?.subcontractorId ?? null;
            const ncr = await eng.post(`/api/projects/${projectId}/ncrs`, { inspectionId: insp.id, description: `Khắc phục khuyết tật ${l.wbsCode}: đục tẩy, vá vữa không co ngót (mô phỏng)`, severity: i % 2 ? 'MAJOR' : 'MINOR', responsiblePartnerId: resp, dueDate: addDays(TODAY, 7) });
            await site.post(`/api/ncrs/${ncr.id}/status`, { status: 'IN_PROGRESS', note: 'Thầu phụ đang khắc phục' });
            await pm.post(`/api/ncrs/${ncr.id}/status`, { status: 'CLOSED', note: 'Đã kiểm tra lại đạt yêu cầu' });
            ncrs++;
            const re = await eng.post(`/api/projects/${projectId}/inspections`, { inspectionType: 'WORK', wbsItemId: l.id, inspectionDate: TODAY, inspectorUserId: U(engKey), findings: 'Kiểm tra lại sau khắc phục NCR' });
            await eng.post(`/api/inspections/${re.id}/complete`, { result: 'PASS', findings: null });
            pass++;
          } else {
            await eng.post(`/api/inspections/${insp.id}/complete`, { result: i % 5 === 4 ? 'CONDITIONAL' : 'PASS', findings: i % 5 === 4 ? 'Đạt có điều kiện: bổ sung hồ sơ thí nghiệm' : null });
            pass++;
          }
        }
        await save(p => { p.site = { ...(p.site ?? {}), inspections: nInsp + fail, inspectionsFailed: fail, ncrs }; });
        log.ok(`QA/QC: ${nInsp + fail} phiếu kiểm tra (${fail} không đạt → ${ncrs} NCR đóng → kiểm tra lại đạt)`);
      });
    }
    if (!sim.state().projects[code].site?.safety) {
      await sim.step(log, 'An toàn lao động & sự cố', async () => {
        const recs = [['TOOLBOX_TALK', null, 'Huấn luyện an toàn đầu ca – làm việc trên cao'], ['INSPECTION', 'LOW', 'Kiểm tra giàn giáo, lan can tầng'], ['TRAINING', null, 'Huấn luyện PCCC cho công nhân mới'],
          ['VIOLATION', 'MEDIUM', 'Công nhân thầu phụ không đeo dây an toàn khi lắp cốp pha biên'], ['PERMIT', null, 'Giấy phép làm việc nóng (hàn cắt) khu kỹ thuật']];
        let n = 0, closed = 0;
        const reps = clamp(Math.round(value / 200e9) + 1, 1, 4);
        for (let r = 0; r < reps; r++) for (const [type, sev, desc] of recs) {
          const s = await eng.post(`/api/projects/${projectId}/safety`, { recordType: type, recordDate: addDays(TODAY, -(r * 9 + n % 7)), description: `${desc} (mô phỏng)`, severity: sev,
            responsiblePartnerId: type === 'VIOLATION' ? subs[0]?.subcontractorId ?? null : null, correctiveAction: null });
          n++;
          if (type === 'VIOLATION' || type === 'INSPECTION') { await site.post(`/api/safety-records/${s.id}/close`, { correctiveAction: 'Nhắc nhở, phạt theo quy chế an toàn; kiểm tra lại đạt' }); closed++; }
        }
        const inc = await eng.post(`/api/projects/${projectId}/incidents`, { incidentAt: `${addDays(TODAY, -5)}T09:30:00Z`, incidentType: 'NEAR_MISS', severity: 'MEDIUM', location: 'Sàn thao tác tầng 3',
          description: 'Rơi bó thép từ cẩu tháp xuống khu vực đã rào chắn, không có người bị thương (mô phỏng)', injuredCount: 0 });
        await site.post(`/api/incidents/${inc.id}/status`, { status: 'INVESTIGATING', rootCause: null, correctiveAction: null });
        await site.post(`/api/incidents/${inc.id}/status`, { status: 'RESOLVED', rootCause: 'Móc cẩu không khóa an toàn', correctiveAction: 'Thay móc cẩu, kiểm tra trước ca' });
        const cl = await pm.raw('POST', `/api/incidents/${inc.id}/status`, { status: 'CLOSED', rootCause: 'Móc cẩu không khóa an toàn', correctiveAction: 'Thay móc cẩu, kiểm tra trước ca' });
        if (cl.status >= 300) log.fail('GĐDA đóng sự cố', new sim.SimError(cl.status, cl.json?.error?.code, cl.json?.error?.message, 'POST', `/api/incidents/${inc.id}/status`));
        await save(p => { p.site = { ...(p.site ?? {}), safety: n, safetyClosed: closed, incidents: [inc.id] }; });
        log.ok(`an toàn: ${n} hồ sơ (${closed} đã đóng), sự cố ${inc.incidentNo} REPORTED → INVESTIGATING → RESOLVED → ${cl.status < 300 ? 'CLOSED' : 'chưa đóng'}`);
      });
    }
    if (!sim.state().projects[code].site?.fieldIssues) {
      await sim.step(log, 'Hiện trường: vấn đề + ảnh trước/sau, xử lý, GĐDA xác minh; ảnh công trường', async () => {
        const kinds = [['MATERIAL_SHORTAGE', 'Thiếu thép D25 cho dầm tầng 4', 'HIGH'], ['DESIGN_ERROR', 'Sai cao độ sàn vệ sinh so với bản vẽ kiến trúc', 'MEDIUM'],
          ['SUBCONTRACTOR', 'Thầu phụ MEP thiếu nhân lực đi ống trục', 'MEDIUM'], ['SAFETY', 'Lỗ mở sàn chưa che chắn', 'CRITICAL'], ['CLASH', 'Ống gió va chạm dầm biên trục C', 'LOW']];
        const nI = clamp(Math.round(value / 150e9) + 2, 2, 5);
        const issues = []; let photos = 0;
        for (let i = 0; i < nI; i++) {
          const [type, title, sev] = kinds[i];
          const l = leaves[Math.floor(R() * leaves.length)];
          const fin = { issueType: type, title: `${title} (mô phỏng)`, description: `Phát hiện khi kiểm tra hiện trường hạng mục ${l.wbsCode} (mô phỏng)`, severity: sev,
            location: `Trục ${'ABCDE'[i]}-${i + 2}`, wbsItemId: l.id, observedAt: `${addDays(TODAY, -(i + 2))}T08:00:00Z`, assigneeUserId: U(siteKey), responsiblePartnerId: type === 'SUBCONTRACTOR' ? subs[0]?.subcontractorId ?? null : null,
            dueDate: addDays(TODAY, 5), latitude: 10.75 + R() / 100, longitude: 106.7 + R() / 100, siteDiaryId: null, ncrId: null, incidentId: null, clientRequestId: `${code}-fi-${i}` };
          let fi = await eng.post(`/api/projects/${projectId}/field-issues`, { ...fin, assigneeUserId: null });
          // KS chỉ báo cáo; GĐDA (ops.issue.manage) giao việc cho CHT
          fi = await pm.put(`/api/field-issues/${fi.id}`, { ...fin, assigneeUserId: U(siteKey), rowVersion: fi.rowVersion });
          await uploadPhoto(eng, `/api/field-issues/${fi.id}/photos`, makePng(64, 48, [180, 60 + i * 30, 40], i), { name: `truoc-${i}.png`, Stage: 'BEFORE', Caption: `Hiện trạng ${title}`, TakenAt: `${addDays(TODAY, -(i + 2))}T08:05:00Z` }); photos++;
          fi = await site.post(`/api/field-issues/${fi.id}/start`, { note: 'Đã giao tổ đội xử lý', rowVersion: fi.rowVersion });
          await uploadPhoto(site, `/api/field-issues/${fi.id}/photos`, makePng(64, 48, [40, 160, 60 + i * 20], i + 3), { name: `sau-${i}.png`, Stage: 'AFTER', Caption: 'Sau khắc phục' }); photos++;
          fi = await site.get(`/api/field-issues/${fi.id}`);
          fi = await site.post(`/api/field-issues/${fi.id}/resolve`, { resolution: 'Đã khắc phục theo chỉ dẫn kỹ thuật (mô phỏng)', rootCause: 'Phối hợp chưa chặt chẽ', rowVersion: fi.rowVersion });
          if (i === 0) { // trả lại 1 lần
            fi = await pm.post(`/api/field-issues/${fi.id}/return`, { note: 'Cần bổ sung ảnh nghiệm thu', rowVersion: fi.rowVersion });
            fi = await site.get(`/api/field-issues/${fi.id}`);
            if (fi.status === 'OPEN') fi = await site.post(`/api/field-issues/${fi.id}/start`, { note: 'Xử lý lại', rowVersion: fi.rowVersion });
            fi = await site.post(`/api/field-issues/${fi.id}/resolve`, { resolution: 'Đã bổ sung ảnh và biên bản (mô phỏng)', rootCause: 'Phối hợp chưa chặt chẽ', rowVersion: fi.rowVersion });
          }
          fi = await pm.post(`/api/field-issues/${fi.id}/verify`, { note: 'Đạt', rowVersion: fi.rowVersion });
          issues.push({ id: fi.id, no: fi.issueNo, status: fi.status });
        }
        const sitePhotos = [];
        for (let i = 0; i < 3; i++) {
          const ph = await uploadPhoto(site, `/api/projects/${projectId}/site-photos`, makePng(96, 64, [90 + i * 40, 120, 200 - i * 50], i), { name: `cong-truong-${i}.png`, Stage: 'GENERAL', Caption: `Toàn cảnh công trường tuần ${i + 1} (mô phỏng)`, WbsItemId: leaves[i % leaves.length].id });
          sitePhotos.push(ph.id); photos++;
        }
        const sum = await pm.get(`/api/projects/${projectId}/field-intelligence`);
        await save(p => { p.site = { ...(p.site ?? {}), fieldIssues: issues, photos, sitePhotos }; });
        log.ok(`hiện trường: ${issues.length} vấn đề (${issues.map(x => x.status).join(',')}), ${photos} ảnh PNG; tổng hợp ${JSON.stringify(sum).slice(0, 160)}`);
      });
    }

    // ---------------------------------------------------------------------------------------------------------------- 5b. Phát sinh (VARIATION) – nếu phase 05 chưa làm
    if (!prj0.variations?.length && !sim.state().projects[code].thicong?.variation) {
      await sim.step(log, 'Phát sinh tăng HĐ CĐT (QS lập, GĐDA → TP dự toán → TGĐ duyệt) trước các đợt nghiệm thu', async () => {
        const qs = sim.as('qs2');
        const line = (main.lines ?? []).slice().sort((x, y) => y.amount - x.amount)[0];
        const lines = line
          ? [{ boqItemId: line.boqItemId, description: null, uomId: null, quantity: r3(line.contractQuantity * 0.04) || 1, unitPrice: line.unitPrice }]
          : [{ boqItemId: null, description: 'Mái che sảnh khung thép, lợp kính (mô phỏng)', uomId: null, quantity: 1, unitPrice: Math.round(value * 0.004) }];
        let v = await qs.post(`/api/contracts/${main.id}/variations`, { title: `Phát sinh tăng khối lượng ${line ? line.itemNo : 'mái che sảnh'} theo yêu cầu CĐT (mô phỏng)`, variationType: 'ADDITION',
          reason: 'Điều chỉnh thiết kế theo văn bản của chủ đầu tư (mô phỏng)', timeImpactDays: 10, lines });
        v = await qs.post(`/api/variations/${v.id}/submit`);
        const inst = await sim.approveAll(v.workflowInstanceId);
        v = await qs.get(`/api/variations/${v.id}`);
        const fresh = await pm.get(`/api/contracts/${main.id}`);
        Object.assign(main, fresh);
        const rec = { id: v.id, no: v.variationNo, amount: v.approvedAmount ?? v.proposedAmount, status: v.status, workflow: inst.status, contractValueAfter: fresh.currentValue };
        await save(p => { p.thicong.variation = rec; p.variations = [...(p.variations ?? []), rec]; p.mainContract = { ...p.mainContract, value: fresh.currentValue }; });
        log.ok(`phát sinh ${rec.no} ${fmt(rec.amount)} ${rec.status} (quy trình ${inst.status}) → giá trị HĐ ${fmt(fresh.currentValue)}`);
      });
    }

    // ---------------------------------------------------------------------------------------------------------------- 6. Đợt nghiệm thu: tiến độ → NT CĐT → NT thầu phụ → hồ sơ TT → hóa đơn → thu tiền
    const bank = (await kt2.get('/api/bank-accounts')).find(b => b.accountType === 'BANK' && b.status === 'ACTIVE' && b.currencyCode === 'VND');
    const bankOpen = bank?.openingDate ?? '2026-01-01';
    const progressRounds = new Set(); { const maxEntries = 320; const R0 = clamp(Math.floor(maxEntries / Math.max(1, leaves.length)), 1, N); for (let i = 1; i <= R0; i++) progressRounds.add(Math.round(i * N / R0)); }
    const lineFrac = (i, L, t) => { const s = 0.6 * i / Math.max(1, L); return t >= 1 ? 1 : clamp((t - s) / 0.4, 0, 1); };

    /** Dòng nghiệm thu đợt k của một hợp đồng (BOQ: khối lượng theo đường cong S từng dòng; trọn gói: giá trị). */
    async function acceptanceLines(c, k, who) {
      const fresh = await who.get(`/api/contracts/${c.id}`);
      const t = k / N;
      if (fresh.lines?.length) {
        const out = []; const L = fresh.lines.length;
        fresh.lines.forEach((l, i) => {
          const total = l.contractQuantity + (l.variationQuantity ?? 0);
          // khối lượng lớn: số nguyên (thành tiền chẵn đồng – tránh lỗi tiền lẻ đồng, xem bugs-thicong.md); khối lượng nhỏ: 3 chữ số thập phân
          const target = k === N ? total : total >= 50 ? Math.floor(total * lineFrac(i, L, t)) : r3(total * lineFrac(i, L, t));
          const qty = k === N ? total - l.acceptedQuantity : r3(target - l.acceptedQuantity);
          if (qty > 0.0005) out.push({ boqItemId: l.boqItemId, quantity: Number(qty.toFixed(4)), note: `Đợt ${k} (mô phỏng)` });
        });
        return out;
      }
      const lumpDone = (sim.state().projects[code].thicong?.lump?.[c.id] ?? 0);
      const target = k === N ? fresh.currentValue : Math.round(fresh.currentValue * smooth(t));
      const v = target - lumpDone;
      return v > 0 ? [{ boqItemId: null, quantity: v, note: `Đợt ${k}`, description: `Giá trị hoàn thành giai đoạn ${k}/${N} (mô phỏng)` }] : [];
    }

    for (let k = 1; k <= N; k++) {
      const date = roundDate(k);
      const prev = sim.state().projects[code];
      const rk = (prev.thicong?.done ?? {})[k] ?? {};
      // đợt đã thu tiền nhưng còn thầu phụ chưa nghiệm thu (vd. bị chặn rồi khôi phục) → chạy tiếp phần thầu phụ; các bước khác tự bỏ qua theo state
      if ((rk.receipt || rk.closed) && subs.every(s => (rk.subs ?? {})[s.contractId])) continue;
      const period = { from: k === 1 ? t0 : addDays(roundDate(k - 1), 1), to: date };

      // 6a. cập nhật tiến độ % theo WBS (CHT/KS báo cáo, GĐDA xác nhận) + công việc
      if (progressRounds.has(k) && !rk.progress) {
        await sim.step(log, `đợt ${k}: báo cáo tiến độ WBS ngày ${date}`, async () => {
          const cur = new Map((await pm.get(`/api/projects/${projectId}/wbs`)).items.map(i => [i.id, i.progressPercent]));
          let n = 0;
          for (const [i, l] of leaves.entries()) {
            const [s, e] = leafWindow.get(l.id);
            const pct = k === N ? 100 : Math.round(100 * clamp((k / N - s) / (e - s), 0, 1));
            if (pct <= (cur.get(l.id) ?? 0)) continue;
            const reporter = i % 2 ? eng : site;
            const en = await reporter.post(`/api/projects/${projectId}/progress`, { wbsItemId: l.id, boqItemId: null, entryDate: date, quantity: null, progressPercent: pct, siteDiaryId: null, note: `Lũy kế ${pct}% (đợt ${k}, mô phỏng)` });
            await reporter.post(`/api/progress-entries/${en.id}/submit`);
            await pm.post(`/api/progress-entries/${en.id}/verify`);
            n++;
          }
          const pr = await pm.get(`/api/projects/${projectId}/wbs`);
          if (!pr.reconciled) log.fail(`đợt ${k}: tiến độ dự án không khớp tính toán WBS`, new Error(`stored ${pr.progressPercent} vs computed ${pr.computedPercent}`));
          // công việc: cập nhật % / trạng thái theo người được giao
          const tasks = sim.state().projects[code].progress?.tasks ?? [];
          let tdone = 0;
          for (const t of tasks) {
            const [s, e] = leafWindow.get(t.wbsItemId) ?? [0, 1];
            const pct = k === N ? 100 : Math.round(100 * clamp((k / N - s) / (e - s), 0, 1));
            if (pct <= (t.pct ?? 0)) continue;
            const who = sim.as(t.assignee);
            let td = (await who.get(`/api/work/tasks/${t.id}`)).task;
            if (td.statusCode === 'TODO') td = (await who.post(`/api/work/tasks/${t.id}/status`, { statusCode: 'IN_PROGRESS', note: null, rowVersion: td.rowVersion })).task;
            if (pct < 100) td = (await who.post(`/api/work/tasks/${t.id}/progress`, { progressPercent: pct, rowVersion: td.rowVersion })).task;
            else {
              const r = await who.raw('POST', `/api/work/tasks/${t.id}/status`, { statusCode: 'DONE', note: 'Hoàn thành (mô phỏng)', rowVersion: td.rowVersion });
              if (r.status >= 300) { // người được giao không tự đóng được → chuyển chờ kiểm tra, GĐDA đóng
                td = (await who.post(`/api/work/tasks/${t.id}/status`, { statusCode: 'REVIEW', note: 'Đề nghị nghiệm thu nội bộ', rowVersion: td.rowVersion })).task;
                await pm.post(`/api/work/tasks/${t.id}/status`, { statusCode: 'DONE', note: 'GĐDA xác nhận hoàn thành', rowVersion: td.rowVersion });
              }
              tdone++;
            }
            t.pct = pct;
          }
          const ms = (sim.state().projects[code].progress?.milestones ?? []).find(m => m.round === k);
          if (ms) { const td = (await pm.get(`/api/work/tasks/${ms.id}`)).task; if (td.category !== 'DONE') await pm.post(`/api/work/tasks/${ms.id}/status`, { statusCode: 'DONE', note: `Đạt mốc nghiệm thu đợt ${k}`, rowVersion: td.rowVersion }); }
          await save(p => { p.progress.tasks = tasks; p.progress.verifiedEntries = (p.progress.verifiedEntries ?? 0) + n; p.progress.percent = pr.progressPercent; p.thicong.done ??= {}; p.thicong.done[k] = { ...(p.thicong.done[k] ?? {}), progress: true }; });
          log.ok(`đợt ${k}: ${n} báo cáo tiến độ xác nhận → dự án ${pr.progressPercent}% (khớp ${pr.reconciled}); ${tdone} công việc hoàn thành`);
        });
      }

      // 6b. nghiệm thu khối lượng với chủ đầu tư
      let acc = rk.acceptance;
      if (!acc) {
        acc = await sim.step(log, `đợt ${k}: CHT lập biên bản nghiệm thu CĐT, trình GĐDA/KTT duyệt`, async () => {
          const lines = await acceptanceLines(main, k, pm); // CHT không xem được HĐ (ctr.contract.view) – xem bugs-thicong.md
          if (!lines.length) throw new Error('không còn khối lượng để nghiệm thu');
          let a = await site.post('/api/acceptances', { acceptanceType: 'INVESTOR', projectId, contractId: main.id, wbsItemId: null, periodFrom: period.from, periodTo: period.to, acceptanceDate: date, lines });
          a = await site.post(`/api/acceptances/${a.id}/submit`);
          const inst = await sim.approveAll(a.workflowInstanceId);
          a = await site.get(`/api/acceptances/${a.id}`);
          if (a.status !== 'APPROVED') throw new Error(`biên bản ${a.acceptanceNo} chưa duyệt (${a.status}, quy trình ${inst.status})`);
          if (!main.lines?.length) await save(p => { p.thicong.lump ??= {}; p.thicong.lump[main.id] = (p.thicong.lump[main.id] ?? 0) + a.totalAmount; });
          const rec = { round: k, id: a.id, no: a.acceptanceNo, date, total: a.totalAmount, lines: a.lines.length, status: a.status };
          await save(p => { p.acceptances = [...(p.acceptances ?? []).filter(x => x.round !== k), rec]; p.thicong.done ??= {}; p.thicong.done[k] = { ...(p.thicong.done[k] ?? {}), acceptance: rec }; });
          return rec;
        }, { required: true });
        log.ok(`đợt ${k}: ${acc.no} ${acc.lines} dòng, ${fmt(acc.total)} – đã duyệt`);
      }

      // 6c. nghiệm thu thầu phụ (để phase 08 lập hồ sơ thanh toán / chi)
      for (const s of subs) {
        if ((sim.state().projects[code].thicong.done?.[k]?.subs ?? {})[s.contractId]) continue;
        await sim.step(log, `đợt ${k}: KS ${engKey} nghiệm thu thầu phụ ${s.packageCode} (${s.detail.contractNo})`, async () => {
          const lines = await acceptanceLines(s.detail, k, pm);
          if (!lines.length) { await save(p => { p.thicong.done[k].subs = { ...(p.thicong.done[k].subs ?? {}), [s.contractId]: 'none' }; }); return; }
          let a = await eng.post('/api/acceptances', { acceptanceType: 'SUBCONTRACTOR', projectId, contractId: s.contractId, wbsItemId: null, periodFrom: period.from, periodTo: period.to, acceptanceDate: date, lines });
          a = await eng.post(`/api/acceptances/${a.id}/submit`);
          await sim.approveAll(a.workflowInstanceId);
          a = await eng.get(`/api/acceptances/${a.id}`);
          if (!s.detail.lines?.length && a.status === 'APPROVED') await save(p => { p.thicong.lump ??= {}; p.thicong.lump[s.contractId] = (p.thicong.lump[s.contractId] ?? 0) + a.totalAmount; });
          const rec = { round: k, contractId: s.contractId, packageCode: s.packageCode, id: a.id, no: a.acceptanceNo, date, total: a.totalAmount, status: a.status };
          await save(p => { p.subAcceptances = [...(p.subAcceptances ?? []).filter(x => !(x.round === k && x.contractId === s.contractId)), rec]; p.thicong.done[k].subs = { ...(p.thicong.done[k].subs ?? {}), [s.contractId]: a.id }; });
          log.ok(`đợt ${k}: NT thầu phụ ${a.acceptanceNo} ${fmt(a.totalAmount)} ${a.status}`);
        });
      }

      // 6d. hồ sơ đề nghị thanh toán (kt1) – chứng từ – duyệt – CĐT xác nhận (kt2)
      let claim = sim.state().projects[code].thicong.done[k]?.claim;
      if (!claim) {
        claim = await sim.step(log, `đợt ${k}: KT lập hồ sơ thanh toán CĐT, chứng từ, trình duyệt, CĐT xác nhận`, async () => {
          const pv = await kt1.post('/api/payment-claims/preview', { contractId: main.id, claimDate: date, acceptanceIds: [acc.id], advanceRecovery: null, deductions: null });
          const advanceRecovery = k === N ? Math.min(pv.advanceOutstanding, pv.grossAmount) : null;
          let c = await kt1.post('/api/payment-claims', { contractId: main.id, claimDate: date, acceptanceIds: [acc.id], advanceRecovery, deductions: null });
          if (!c.documents?.length) c = await kt1.post(`/api/payment-claims/${c.id}/documents/init`);
          // chứng từ: văn bản đề nghị + bảng giá trị + hồ sơ chất lượng (bắt buộc, đã nhận, gắn tài liệu lưu trữ)
          for (const type of ['REQUEST_LETTER', 'VALUE_STATEMENT', 'QUALITY']) {
            const item = c.documents.find(d => d.docType === type); if (!item) continue;
            const doc = await uploadDoc(kt1, projectId, `${item.title} – ${c.claimNo} (mô phỏng)`, `${type.toLowerCase()}-${c.claimNo}.pdf`);
            c = await kt1.put(`/api/payment-claims/${c.id}/documents/${item.id}`, { isRequired: true, isReceived: true, documentId: doc.id, note: 'Bản gốc lưu phòng kế toán (mô phỏng)' });
          }
          if (c.documentsMissing > 0) throw new Error(`còn thiếu ${c.documentsMissing} chứng từ bắt buộc`);
          c = await kt1.post(`/api/payment-claims/${c.id}/submit`);
          await sim.approveAll(c.workflowInstanceId);
          c = await kt1.get(`/api/payment-claims/${c.id}`);
          if (c.status !== 'SUBMITTED') throw new Error(`hồ sơ ${c.claimNo} sau duyệt ở trạng thái ${c.status}`);
          const certDate = addDays(date, 0);
          c = await kt2.post(`/api/payment-claims/${c.id}/certify`, { certifiedAmount: c.netAmount, certifiedDate: certDate });
          const rec = { round: k, id: c.id, no: c.claimNo, gross: c.grossAmount, advanceRecovery: c.advanceRecovery, retention: c.retentionAmount, vat: c.vatAmount, net: c.netAmount,
            certified: c.certifiedAmount, certifiedDate: c.certifiedDate, receivableId: c.receivableId, receivableNo: c.receivableNo, status: c.status };
          await save(p => { p.paymentClaims = [...(p.paymentClaims ?? []).filter(x => x.round !== k), rec]; p.thicong.done[k].claim = rec; });
          return rec;
        });
        if (claim) log.ok(`đợt ${k}: hồ sơ ${claim.no} gross ${fmt(claim.gross)} – giữ lại ${fmt(claim.retention)} – thu hồi TƯ ${fmt(claim.advanceRecovery)} + VAT ${fmt(claim.vat)} = ${fmt(claim.net)}; CĐT xác nhận → công nợ ${claim.receivableNo}`);
      }
      if (!claim) continue;

      // 6e. hóa đơn bán ra theo đợt (kt1)
      let inv = sim.state().projects[code].thicong.done[k]?.invoice;
      if (!inv) {
        inv = await sim.step(log, `đợt ${k}: KT xuất hóa đơn GTGT cho CĐT, ghi sổ`, async () => {
          const no = String(projectId % 1000).padStart(3, '0') + String(k).padStart(2, '0') + String(planIndex).padStart(2, '0');
          let i = await kt1.post('/api/ar-invoices', { projectId, partnerId: main.partnerId, contractId: main.id, paymentClaimId: claim.id, invoiceSeries: '1C26THT', invoiceNo: no,
            invoiceDate: claim.certifiedDate ?? date, subtotalAmount: claim.gross, vatAmount: claim.vat, dueDate: addDays(claim.certifiedDate ?? date, 30), description: `Thanh toán khối lượng đợt ${k} – HĐ ${main.contractNo} (mô phỏng)` });
          i = await kt1.post(`/api/ar-invoices/${i.id}/post`);
          const rec = { round: k, id: i.id, no: `${i.invoiceSeries}/${i.invoiceNo}`, subtotal: i.subtotalAmount, vat: i.vatAmount, status: i.status };
          await save(p => { p.arInvoices = [...(p.arInvoices ?? []).filter(x => x.round !== k), rec]; p.thicong.done[k].invoice = rec; });
          return rec;
        });
        if (inv) log.ok(`đợt ${k}: hóa đơn ${inv.no} ${fmt(inv.subtotal)} + VAT ${fmt(inv.vat)} – ${inv.status}`);
      }

      // 6f. phiếu thu tiền CĐT (kt2) – thu đủ giá trị xác nhận
      if (bank && claim.receivableId) {
        await sim.step(log, `đợt ${k}: KT thu tiền CĐT theo công nợ ${claim.receivableNo}`, async () => {
          const rDate = [addDays(claim.certifiedDate ?? date, 3), addDays(bankOpen, 1)].sort().pop();
          const v = await kt2.post('/api/receipt-vouchers', { partnerId: main.partnerId, bankAccountId: bank.id, receiptDate: rDate > TODAY ? TODAY : rDate, bankReference: `CDT-${projectId}-${k}`,
            description: `CĐT thanh toán đợt ${k} – ${claim.no} (mô phỏng)`, allocations: [{ receivableId: claim.receivableId, amount: claim.certified }] });
          const rec = { round: k, id: v.id, no: v.voucherNo, amount: v.amount, date: v.receiptDate };
          await save(p => { p.receipts = [...(p.receipts ?? []).filter(x => x.round !== k), rec]; p.thicong.done[k].receipt = rec; });
          log.ok(`đợt ${k}: phiếu thu ${v.voucherNo} ${fmt(v.amount)} vào ${bank.accountCode}`);
        });
      }
    }

    // ---------------------------------------------------------------------------------------------------------------- 7. Giờ công (TIMESHEET)
    if (!sim.state().projects[code].progress?.timesheets) {
      await sim.step(log, 'Bảng giờ công tuần: KS + CHT ghi giờ theo công việc, trình duyệt quản lý trực tiếp', async () => {
        const tasks = sim.state().projects[code].progress?.tasks ?? [];
        const out = [];
        // mỗi dự án dùng tuần riêng để bảng giờ công của cùng một người không đụng nhau giữa các dự án
        const weekAgo = 1 + planIndex + (code.startsWith('DEV_') ? 12 : 0);
        for (const who of [engKey, siteKey]) {
          const mine = tasks.filter(t => t.assignee === who).slice(0, 3);
          if (!mine.length) continue;
          const c = sim.as(who);
          const monday = (() => { let d = addDays(TODAY, -7 * weekAgo); while (dow(d) !== 1) d = addDays(d, -1); return d; })();
          let view = await c.get(`/api/work/time/week?week=${monday}`);
          if (view.sheet && view.sheet.status !== 'DRAFT') { out.push({ user: who, id: view.sheet.id, status: view.sheet.status, note: 'đã có' }); continue; }
          for (let d = 0; d < 6; d++) {
            const day = addDays(monday, d);
            for (const [j, t] of mine.entries()) {
              const h = j === 0 ? 4 : j === 1 ? 2.5 : 1.5;
              const r = await c.raw('POST', '/api/work/time/entries', { taskId: t.id, workDate: day, hours: h, note: j === 0 ? 'Giám sát thi công (mô phỏng)' : null });
              if (r.status >= 300 && r.status !== 409) throw new sim.SimError(r.status, r.json?.error?.code, r.json?.error?.message, 'POST', '/api/work/time/entries');
            }
          }
          view = await c.get(`/api/work/time/week?week=${monday}`);
          const sh = await c.post(`/api/work/time/sheets/${view.sheet.id}/submit`, { rowVersion: view.sheet.rowVersion, note: `Giờ công tuần ${monday} – ${project.projectCode}` });
          const inst = await sim.approveAll(sh.sheet?.workflowInstanceId ?? view.sheet.workflowInstanceId ?? (await c.get(`/api/work/time/week?week=${monday}`)).sheet.workflowInstanceId);
          const fin = (await c.get(`/api/work/time/week?week=${monday}`)).sheet;
          out.push({ user: who, id: fin.id, week: monday, hours: fin.totalHours, status: fin.status, approvedBy: inst.tasks?.map(x => x.assigneeName).join(',') });
        }
        await save(p => { p.progress.timesheets = out; });
        log.ok(`giờ công: ${out.map(o => `${o.user} ${o.week ?? ''} ${o.hours ?? ''}h ${o.status} (${o.approvedBy ?? o.note})`).join('; ')}`);
      });
    }

    // ---------------------------------------------------------------------------------------------------------------- 9. Đối chiếu HĐ – nghiệm thu – hồ sơ TT – hóa đơn
    await sim.step(log, 'KTT đối chiếu hợp đồng – nghiệm thu – thanh toán – hóa đơn', async () => {
      const rc = await ktt.get(`/api/contracts/${main.id}/reconciliation`);
      const p = sim.state().projects[code];
      const accSum = (p.acceptances ?? []).reduce((a, x) => a + x.total, 0), invSum = (p.arInvoices ?? []).reduce((a, x) => a + x.subtotal, 0);
      const cur = (await ktt.get(`/api/contracts/${main.id}`)).currentValue;
      if (accSum > cur + 1) throw new Error(`tổng nghiệm thu ${fmt(accSum)} > giá trị HĐ ${fmt(cur)}`);
      await save(q => { q.thicong.reconciliation = { acceptedTotal: accSum, invoicedSubtotal: invSum, contractValue: cur, issues: rc.issues ?? rc.differences ?? null }; });
      log.ok(`đối chiếu: HĐ ${fmt(cur)}, nghiệm thu ${fmt(accSum)} (${(100 * accSum / cur).toFixed(2)}%), hóa đơn ${fmt(invSum)}; chênh lệch: ${JSON.stringify(rc.issues ?? rc.differences ?? rc).slice(0, 300)}`);
    });

    // ---------------------------------------------------------------------------------------------------------------- 10. Cổng chủ đầu tư
    if (!sim.state().projects[code].portal?.done) {
      await sim.step(log, 'Cổng CĐT: bật cổng, tạo tài khoản CĐT, công bố ảnh + báo cáo tuần; CĐT đăng nhập xem tiến độ', async () => {
        await pm.put(`/api/projects/${projectId}/client-portal/settings`, { isEnabled: true, showProgress: true, showMilestones: true, showAcceptances: true, showFinance: true, welcomeNote: `Chào mừng Quý chủ đầu tư – cổng thông tin dự án ${project.projectCode} (mô phỏng)` });
        const PASS = sim.secret('clientPortal');
        let created = sim.state().projects[code].portal?.clientUserName ? { userName: sim.state().projects[code].portal.clientUserName } : null;
        if (!created) {
          const userName = `cdt.${String(code).toLowerCase().replace(/[^a-z0-9]/g, '')}.${projectId}`;
          created = await pm.post(`/api/projects/${projectId}/client-portal/users`, { userName, fullName: `Đại diện ${plan.investor ?? 'CĐT'}`.slice(0, 100), email: `${userName}@cdt-sim.${sim.MAIL_TLD}`, phone: null, accessRole: 'APPROVER', canViewFinance: true, validTo: null });
          const l1 = await sim.raw('POST', '/api/auth/login', { body: { tenantCode: sim.TENANT, userName: created.userName, password: created.temporaryPassword } });
          const ch = await sim.raw('POST', '/api/auth/change-password', { token: l1.json?.data?.accessToken, body: { currentPassword: created.temporaryPassword, newPassword: PASS } });
          if (ch.status !== 200) throw new Error(`CĐT đổi mật khẩu lần đầu: ${ch.status}`);
          await save(p => { p.portal = { enabled: true, clientUserName: created.userName, clientPassword: PASS, clientUserId: created.userId }; });
        }
        const pubs = [];
        for (const phId of (sim.state().projects[code].site?.sitePhotos ?? []).slice(0, 2)) {
          const r = await pm.raw('POST', `/api/projects/${projectId}/client-portal/publications`, { itemType: 'PHOTO', sourceId: phId, category: 'PROGRESS', title: 'Ảnh tiến độ công trường (mô phỏng)', note: null });
          if (r.status < 300) pubs.push(r.json.data.id); else log.fail('công bố ảnh cho CĐT', new sim.SimError(r.status, r.json?.error?.code, r.json?.error?.message, 'POST', 'publications'));
        }
        let rep = await pm.post(`/api/projects/${projectId}/client-portal/reports`, { reportType: 'WEEKLY', periodFrom: addDays(TODAY, -6), periodTo: TODAY, title: `Báo cáo tuần ${addDays(TODAY, -6)} – ${TODAY}`,
          summary: `Tiến độ lũy kế ${sim.state().projects[code].progress?.percent ?? '?'}%. Đã nghiệm thu ${(sim.state().projects[code].acceptances ?? []).length} đợt (mô phỏng).`, nextSteps: 'Hoàn thiện hồ sơ hoàn công, chuẩn bị bàn giao (mô phỏng)' });
        const repId = rep.id ?? rep.header?.id;
        rep = await pm.post(`/api/projects/${projectId}/client-portal/reports/${repId}/publish`);
        const login = await sim.raw('POST', '/api/auth/login', { body: { tenantCode: sim.TENANT, userName: created.userName, password: PASS } });
        const tok = login.json?.data?.accessToken;
        const seen = {};
        for (const part of ['overview', 'progress', 'milestones', 'acceptances', 'finance', 'photos', 'reports']) {
          const r = await sim.raw('GET', `/api/client-portal/projects/${projectId}/${part}`, { token: tok });
          seen[part] = r.status;
          if (part === 'overview' && r.status === 200) seen.overviewProgress = r.json.data.progress;
        }
        const internal = await sim.raw('GET', '/api/projects', { token: tok });
        await save(p => { p.portal = { ...p.portal, done: true, publications: pubs, reportIds: [repId], clientSeen: seen, clientInternalApi: internal.status }; });
        log.ok(`cổng CĐT: tài khoản ${created.userName}, ${pubs.length} ảnh + báo cáo ${rep.reportNo ?? rep.header?.reportNo ?? repId} công bố; CĐT xem ${JSON.stringify(seen).slice(0, 260)}; API nội bộ → ${internal.status}`);
      });
    }

    const fin = sim.state().projects[code];
    log.ok(`TỔNG ${code}: ${fin.acceptances?.length ?? 0} NT CĐT, ${fin.subAcceptances?.length ?? 0} NT thầu phụ, ${fin.paymentClaims?.length ?? 0} hồ sơ TT, ${fin.arInvoices?.length ?? 0} hóa đơn, ${fin.receipts?.length ?? 0} phiếu thu; tiến độ ${fin.progress?.percent ?? '?'}%`);
  },
};
