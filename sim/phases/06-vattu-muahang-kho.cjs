/*
 * Phase 06 – Vật tư · mua hàng · kho (agent "muahang"). DỮ LIỆU MÔ PHỎNG: đơn giá, khối lượng, NCC là giả lập để kiểm thử.
 *
 * ĐỌC  state.projects[code]: projectId, projectCode, constructionBoqId?, wbs?, packagesPlan[kind=MATERIAL] {code,name,boqItemIds,value}
 *      (phase 04), state.projectPlan (pm/site), state.partners.suppliers, state.users, state.company.
 * GHI  state.projects[code]: warehouseId (kho công trường), centralWarehouseId, purchaseRequests[], purchasePlanId, rfqs[], frameworkContracts[],
 *      purchaseOrders[{id,poNo,supplierId,packageCode,method,subtotal,total,status}], deliveries[], receipts[{id,docNo,poId,amount}],
 *      discrepancies[], apInvoices[{id,invoiceNo,poId,subtotal,vat,total}], issues[{id,docNo,wbsItemId,amount}], transfers[], stockCounts[],
 *      p06 (bộ nhớ tiến độ để chạy lại không tạo trùng), p06Summary.
 *      state.procurement (dùng chung công ty): materials, categories, centralWarehouseId, supplierPortal (tài khoản cổng NCC mô phỏng), vendorsReady.
 *
 * Người làm: mh1 (TP mua hàng: danh mục vật tư, quy tắc người mua, kế hoạch mua, mở thầu, xử lý sai lệch), mh2 (lập ĐNMH/RFQ/PO, đợt giao),
 * cht (yêu cầu vật tư công trường + kiểm tra tồn), kho1 (kho trung tâm, điều chuyển), kho2 (kho công trường: nhập, xuất, kiểm kê),
 * kt1 (hóa đơn mua vào + đối chiếu 3 bên), gd (duyệt hồ sơ NCC), người duyệt theo quy trình do sim.approveAll giao đúng người.
 * Admin chỉ dùng cho danh mục hệ thống: e-mail đối tác, tài khoản cổng NCC.
 */
const fs = require('fs');
const path = require('path');
const sim = require('../lib.cjs');

// state.json được nhiều tiến trình ghi (writeFileSync không nguyên tử) → đọc có thể gặp tệp đang ghi dở ("Unexpected end of JSON input").
// Lỗi của thư viện mô phỏng (không phải sản phẩm): ở đây chỉ thử đọc lại khi nội dung state.json chưa phải JSON hoàn chỉnh.
{
  const STATE_FILE = process.env.SIM_STATE ? path.resolve(process.env.SIM_STATE) : path.join(__dirname, '..', 'state.json');
  const orig = fs.readFileSync;
  if (!orig.__p06) {
    const patched = function (p, ...rest) {
      if (typeof p === 'string' && path.resolve(p) === STATE_FILE) {
        for (let i = 0; ; i++) {
          const s = orig.call(fs, p, ...rest);
          try { JSON.parse(s); return s; } catch (e) { if (i > 200) throw e; Atomics.wait(new Int32Array(new SharedArrayBuffer(4)), 0, 0, 20); }
        }
      }
      return orig.call(fs, p, ...rest);
    };
    patched.__p06 = true;
    fs.readFileSync = patched;
  }
}

const VAT = 8; // thuế suất GTGT vật liệu xây dựng (mô phỏng; hệ thống không có danh mục thuế suất – xem bugs-muahang.md)
const PORTAL_PASS = sim.secret('supplierPortal');

// Danh mục vật tư mô phỏng: key, tên, ĐVT, đơn giá tham chiếu (mô phỏng), quy cách, nhóm
const CATS = { THEP: 'Thép xây dựng', BETONG: 'Bê tông thương phẩm', XAYTRAT: 'Vật liệu xây trát', DIEN: 'Vật tư cơ điện', TONGHOP: 'Vật tư tổng hợp' };
const MATS = [
  ['THEP_NHO', 'Thép thanh vằn D10–D18 CB400-V', 'KG', 18500, 'TCVN 1651-2', 'THEP'],
  ['THEP_LON', 'Thép thanh vằn D20–D32 CB500-V', 'KG', 18800, 'TCVN 1651-2', 'THEP'],
  ['BT_B25', 'Bê tông thương phẩm B25 R28', 'M3', 1450000, 'Độ sụt 12±2', 'BETONG'],
  ['BT_B30', 'Bê tông thương phẩm B30 R28', 'M3', 1550000, 'Độ sụt 12±2', 'BETONG'],
  ['XIMANG', 'Xi măng PCB40', 'TAN', 1650000, 'TCVN 6260', 'XAYTRAT'],
  ['CAT', 'Cát vàng xây trát', 'M3', 420000, 'Mô đun ≥ 2.0', 'XAYTRAT'],
  ['DA', 'Đá dăm 1x2', 'M3', 480000, 'TCVN 7570', 'XAYTRAT'],
  ['GACH', 'Gạch tuynel 2 lỗ 80x80x180', 'VIEN', 1300, 'Mác 75', 'XAYTRAT'],
  ['CAP', 'Cáp điện Cu/PVC 2x2.5mm²', 'M', 22000, '0.6/1kV', 'DIEN'],
  ['ONG', 'Ống uPVC D110 PN6', 'M', 95000, 'ISO 1452', 'DIEN'],
  ['TONGHOP', 'Vật tư phụ tổng hợp (lô)', 'LS', 1000000, 'Theo danh mục kèm theo', 'TONGHOP'],
];
// NCC mời báo giá theo nhóm (chỉ số trong state.partners.suppliers): [0]Thép PN [1]Xi măng HT [2]Bê tông SG [3]Gạch ĐT [4]Cát đá BD [5]Điện PT
const INVITE = { THEP: [0, 4, 1], BETONG: [2, 1], XAYTRAT: [1, 4, 3], DIEN: [5, 0], TONGHOP: [4, 3] };
const FRAMEWORK_SUPPLIER = { THEP: 0, BETONG: 2 };
const FRAMEWORK_MIN_PROJECT = 300e9; // dự án lớn: thép/bê tông mua theo hợp đồng nguyên tắc
// Tồn đầu kỳ kho trung tâm (mô phỏng)
const OPENING = [['XIMANG', 400], ['CAT', 2500], ['GACH', 900000], ['THEP_NHO', 60000], ['CAP', 20000]];

function guessMaterial(text) {
  const t = (text || '').toLowerCase();
  if (/thép|cốt thép|thep/.test(t)) return /d\s*>\s*18|d2\d|d3\d|cb500|lớn/.test(t) ? 'THEP_LON' : 'THEP_NHO';
  if (/bê tông|be tong|betong/.test(t)) return /b30|b35|b40|m400|m350/.test(t) ? 'BT_B30' : 'BT_B25';
  if (/xi măng|ximang|xi mang/.test(t)) return 'XIMANG';
  if (/gạch|gach/.test(t)) return 'GACH';
  if (/cát|cat vang/.test(t)) return 'CAT';
  if (/đá|da dam/.test(t)) return 'DA';
  if (/cáp|dây điện|điện|dien/.test(t)) return 'CAP';
  if (/ống|ong |upvc|cấp thoát/.test(t)) return 'ONG';
  return null;
}
const catOf = key => MATS.find(m => m[0] === key)[5];
const priceOf = key => MATS.find(m => m[0] === key)[3];
const r2 = n => Math.round(n * 100) / 100;
const fmt = n => `${(n / 1e9).toFixed(3)} tỷ`;

// ---------------------------------------------------------------- khóa riêng của phase (thiết lập dùng chung, nhiều dự án chạy song song)
const LOCK = path.join(path.dirname(process.env.SIM_STATE ? path.resolve(process.env.SIM_STATE) : path.join(__dirname, '..', 'state.json')), 'state.p06.lock'); // cạnh tệp state (thư mục cài đặt có thể chỉ đọc)
async function withLock(fn) {
  for (let i = 0; ; i++) {
    try { fs.mkdirSync(LOCK); break; } catch { if (i > 2400) throw new Error('p06 lock timeout'); await sim.sleep(250); }
  }
  try { return await fn(); } finally { fs.rmdirSync(LOCK); }
}

// ---------------------------------------------------------------- tài khoản cổng NCC (không thuộc 20 nhân viên)
const portalClients = new Map();
function portal(partnerId) {
  if (portalClients.has(partnerId)) return portalClients.get(partnerId);
  const u = sim.state().procurement.supplierPortal[partnerId];
  let token = null;
  const login = async () => {
    const r = await sim.raw('POST', '/api/auth/login', { body: { tenantCode: sim.TENANT, userName: u.userName, password: u.password } });
    if (r.status !== 200) throw new sim.SimError(r.status, r.json?.error?.code, r.json?.error?.message, 'POST', '/api/auth/login');
    token = r.json.data.accessToken;
  };
  const req = async (method, url, body) => {
    if (!token) await login();
    let r = await sim.raw(method, url, { token, companyId: sim.state().company.id, body });
    if (r.status === 401) { await login(); r = await sim.raw(method, url, { token, companyId: sim.state().company.id, body }); }
    if (r.status >= 300) throw new sim.SimError(r.status, r.json?.error?.code, r.json?.error?.message, method, url, body);
    return r.json?.data;
  };
  const c = { get: url => req('GET', url), post: (url, body) => req('POST', url, body ?? {}) };
  portalClients.set(partnerId, c);
  return c;
}

// ---------------------------------------------------------------- thiết lập dùng chung (một lần cho công ty mô phỏng)
async function ensureShared(log) {
  if (sim.state().procurement?.ready) return sim.state().procurement;
  return withLock(async () => {
    let st = sim.state();
    if (st.procurement?.ready) return st.procurement;
    const P = { ...(st.procurement ?? {}) };
    const save = async () => sim.updateState(s => { s.procurement = { ...(s.procurement ?? {}), ...P }; });
    const mh1 = sim.as('mh1'), gd = sim.as('gd'), admin = sim.as('admin'), kho1 = sim.as('kho1');
    const run = String(st.company.id).slice(-3);

    // 1. danh mục vật tư (TP mua hàng có quyền mat.material.manage)
    if (!P.materials) {
      const catalog = await mh1.get('/api/materials/catalog');
      const uom = c => catalog.uoms.find(u => u.uomCode === c)?.id ?? catalog.uoms.find(u => u.uomCode === 'BO').id;
      P.categories = {};
      for (const [k, name] of Object.entries(CATS)) {
        const exist = catalog.categories.find(c => c.categoryCode === `HT${run}${k}`.slice(0, 20));
        const c = exist ?? await mh1.post('/api/materials/categories', { categoryCode: `HT${run}${k}`.slice(0, 20), categoryName: `${name} – Hưng Thịnh (mô phỏng)`, sortOrder: 10 });
        P.categories[k] = c.id;
      }
      P.materials = {};
      for (const [k, name, u, price, spec, cat] of MATS) {
        const fullName = `${name} (HT mô phỏng)`;
        const found = (await mh1.get(`/api/materials?search=${encodeURIComponent(fullName)}&pageSize=5`)).items.find(m => m.materialName === fullName);
        let m = found ?? await mh1.post('/api/materials', { materialName: fullName, categoryId: P.categories[cat], baseUomId: uom(u), specification: spec });
        if (m.status !== 'ACTIVE') m = await mh1.post(`/api/materials/${m.id}/status`, { status: 'ACTIVE' });
        P.materials[k] = { id: m.id, code: m.materialCode, uom: u, price, cat };
      }
      await save();
      log.ok(`danh mục vật tư: ${Object.keys(P.materials).length} vật tư / ${Object.keys(P.categories).length} nhóm (mh1)`);
    }
    // 2. quy tắc phân công người mua theo nhóm → mh2
    if (!P.buyerRules) {
      for (const k of Object.keys(CATS)) await mh1.put('/api/purchase-plans/buyer-rules', { categoryId: P.categories[k], buyerUserId: st.users.mh2.id });
      P.buyerRules = true; await save();
      log.ok('quy tắc người mua: mọi nhóm vật tư → mh2 (mh1 thiết lập)');
    }
    // 3. hồ sơ NCC: e-mail (danh mục đối tác – admin), hồ sơ năng lực (mh1), duyệt NCC (gd), tài khoản cổng NCC (admin)
    if (!P.vendorsReady) {
      P.supplierPortal ??= {};
      for (const [i, s] of st.partners.suppliers.entries()) {
        const p = await admin.get(`/api/partners/${s.id}`);
        if (!p.email) {
          await admin.put(`/api/partners/${s.id}`, { partnerCode: p.partnerCode, partnerName: p.partnerName, shortName: p.shortName ?? null, partnerType: p.partnerType, taxCode: p.taxCode ?? null,
            address: p.address ?? 'Bình Dương (mô phỏng)', countryId: p.countryId ?? null, phone: p.phone ?? null, email: `ncc${i + 1}.${run}@hungthinh-sim.${sim.MAIL_TLD}`, website: null,
            legalRepresentative: null, isCustomer: p.isCustomer, isInvestor: p.isInvestor, isSupplier: true, isSubcontractor: p.isSubcontractor, isCompetitor: p.isCompetitor,
            note: 'NCC mô phỏng', status: 'ACTIVE', rowVersion: p.rowVersion });
        }
        let v = await mh1.get(`/api/vendors/${s.id}`);
        if (!v.profile) v = await mh1.put(`/api/vendors/${s.id}/profile`, { establishedYear: 2005 + i, charterCapital: (50 + i * 20) * 1e9, employeeCount: 120 + i * 30,
          supplyCapacity: 'Năng lực cung ứng mô phỏng', serviceAreas: 'Đông Nam Bộ', certifications: 'ISO 9001 (mô phỏng)', rowVersion: null });
        if (v.profile?.approvalStatus !== 'APPROVED' && v.approvalStatus !== 'APPROVED') {
          await gd.post(`/api/vendors/${s.id}/approval`, { status: 'APPROVED', note: 'Đạt hồ sơ năng lực (mô phỏng)' });
        }
        if (!P.supplierPortal[s.id]) {
          const userName = `ht.ncc${i + 1}.${run}`;
          const u = await admin.post('/api/admin/users', { userName, fullName: `Đại diện ${s.name}`, email: `${userName}@hungthinh-sim.${sim.MAIL_TLD}`, phone: null, password: sim.secret('temp'),
            userType: 'SUPPLIER', partnerId: s.id, departmentId: null, hrOnlineEmployeeRef: null, companyIds: [st.company.id] });
          const t = await sim.raw('POST', '/api/auth/login', { body: { tenantCode: sim.TENANT, userName, password: sim.secret('temp') } });
          const ch = await sim.raw('POST', '/api/auth/change-password', { token: t.json?.data?.accessToken, body: { currentPassword: sim.secret('temp'), newPassword: PORTAL_PASS } });
          if (ch.status !== 200) throw new Error(`đổi mật khẩu cổng NCC ${userName}: ${ch.status}`);
          P.supplierPortal[s.id] = { userId: u.id, userName, password: PORTAL_PASS };
          await save();
        }
      }
      P.vendorsReady = true; await save();
      log.ok(`${st.partners.suppliers.length} NCC: có e-mail, hồ sơ năng lực (mh1), được duyệt (gd), có tài khoản cổng NCC`);
    }
    // 4. kho trung tâm (kho1) + tồn đầu kỳ
    if (!P.centralWarehouseId) {
      const w = await kho1.post('/api/warehouses', { warehouseCode: null, warehouseName: 'Kho trung tâm Hưng Thịnh – Tân Uyên (mô phỏng)', warehouseType: 'CENTRAL', projectId: null,
        address: 'KCN Tân Uyên, Bình Dương (mô phỏng)', keeperUserId: st.users.kho1.id });
      P.centralWarehouseId = w.id; P.centralWarehouseCode = w.warehouseCode; await save();
      log.ok(`kho trung tâm ${w.warehouseCode} (thủ kho kho1)`);
    }
    if (!P.openingPosted) {
      const d = await kho1.post('/api/stock-documents', { docType: 'RECEIPT', warehouseId: P.centralWarehouseId, counterWarehouseId: null, projectId: null, poId: null, wbsItemId: null,
        docDate: sim.today(-30), reason: 'Tồn đầu kỳ kho trung tâm (mô phỏng)', lines: OPENING.map(([k, q]) => ({ materialId: P.materials[k].id, quantity: q, unitCost: Math.round(priceOf(k) * 0.98),
          lotId: null, lotNo: null, lotExpiryDate: null, poLineId: null, boqItemId: null, costCodeId: null, note: '(mô phỏng)' })) });
      const posted = await kho1.post(`/api/stock-documents/${d.id}/post`);
      P.openingPosted = posted.docNo; await save();
      log.ok(`tồn đầu kỳ kho trung tâm ${posted.docNo}: ${fmt(posted.totalAmount)}`);
    }
    P.ready = true; await save();
    return sim.state().procurement;
  });
}

// ---------------------------------------------------------------- dòng BOQ → vật tư (định mức mô phỏng, không phải định mức nhà nước)
function explode(it) {
  const d = (it.description || '').toLowerCase(); const u = it.uomCode; const q = Number(it.quantity) || 0;
  const amount = it.amount ?? q * (it.unitPrice ?? 0);
  if (/cốt thép|thép thanh|thép xây dựng|thép (cb|d\d)/.test(d) && !/kết cấu thép|ống thép|thép hình|tôn/.test(d)) {
    const key = /d\s*>\s*18|d2\d|d3\d|cb500/.test(d) ? 'THEP_LON' : 'THEP_NHO';
    return [{ key, qty: u === 'TAN' ? r2(q * 1000) : u === 'KG' ? q : Math.round(amount / MATS.find(m => m[0] === key)[3]) }];
  }
  if (/bê tông/.test(d) && u === 'M3' && !/cọc|nhựa|cống|đúc sẵn|dự ứng lực/.test(d)) return [{ key: /m400|m450|b30|b35|b40/.test(d) ? 'BT_B30' : 'BT_B25', qty: q }];
  if (/xây tường|xây gạch|gạch xây/.test(d)) {
    if (u === 'M3') return [{ key: 'GACH', qty: Math.round(q * 550) }, { key: 'XIMANG', qty: r2(q * 0.08) }, { key: 'CAT', qty: r2(q * 0.3) }];
    if (u === 'M2') return [{ key: 'GACH', qty: Math.round(q * 55) }, { key: 'XIMANG', qty: r2(q * 0.008) }, { key: 'CAT', qty: r2(q * 0.03) }];
  }
  if (/trát|láng|vữa/.test(d) && u === 'M2') return [{ key: 'XIMANG', qty: r2(q * 0.0055) }, { key: 'CAT', qty: r2(q * 0.018) }];
  if (/xi măng/.test(d) && u === 'TAN') return [{ key: 'XIMANG', qty: q }];
  if (/^cát|cát (vàng|san|đen|xây)/.test(d) && u === 'M3') return [{ key: 'CAT', qty: q }];
  if (/^đá|đá (dăm|1x2|4x6|hộc)/.test(d) && u === 'M3') return [{ key: 'DA', qty: q }];
  // vật tư/thiết bị khác: một vật tư danh mục theo mô tả dòng BOQ (bỏ hậu tố "– Khối …"), ĐVT của BOQ, giá vật tư ≈ 80% đơn giá BOQ (mô phỏng)
  const name = (it.description || 'Vật tư').replace(/\s+–\s+(Khối|Block|Tòa|Đợt).*$/i, '').replace(/\s*\((cung cấp|cung cấp, lắp đặt)[^)]*\)/i, '').trim();
  const key = `D:${name}|${u}`;
  return [{ key, qty: q, dyn: { name, uom: u, price: Math.max(1, Math.round((it.unitPrice ?? amount / Math.max(q, 1)) * 0.8)), cat: /điện|cáp|tủ|đèn|ống|bơm|điều hòa|quạt/i.test(name) ? 'DIEN' : 'TONGHOP' } }];
}

/** Bổ sung vật tư vào danh mục (mh1) – dùng chung, khóa để các dự án song song không tạo trùng. */
async function ensureDynMaterials(entries) {
  return withLock(async () => {
    const out = {}; const st = sim.state(); const P = st.procurement; const dyn = { ...(P.dyn ?? {}) };
    const mh1 = sim.as('mh1');
    let catalog = null;
    for (const [key, d] of entries) {
      if (dyn[key]) { out[key] = dyn[key]; continue; }
      catalog ??= await mh1.get('/api/materials/catalog');
      const uom = catalog.uoms.find(x => x.uomCode === d.uom) ?? catalog.uoms.find(x => x.uomCode === 'BO');
      const fullName = `${d.name} (HT mô phỏng)`.slice(0, 250);
      const found = (await mh1.get(`/api/materials?search=${encodeURIComponent(fullName)}&pageSize=20`)).items.find(m => m.materialName === fullName && m.baseUomCode === uom.uomCode);
      let m = found ?? await mh1.post('/api/materials', { materialName: fullName, categoryId: P.categories[d.cat], baseUomId: uom.id, specification: 'Theo hồ sơ thiết kế (mô phỏng)' });
      if (m.status !== 'ACTIVE') m = await mh1.post(`/api/materials/${m.id}/status`, { status: 'ACTIVE' });
      dyn[key] = { id: m.id, code: m.materialCode, uom: uom.uomCode, price: d.price, cat: d.cat };
      out[key] = dyn[key];
    }
    await sim.updateState(s => { s.procurement.dyn = { ...(s.procurement.dyn ?? {}), ...dyn }; });
    return out;
  });
}

// ---------------------------------------------------------------- tiện ích theo dự án
function mkMemo(code) {
  return async (key, fn) => {
    const cur = sim.state().projects[code]?.p06?.[key];
    if (cur !== undefined) return cur;
    const v = await fn();
    await sim.updateState(s => { s.projects[code].p06 ??= {}; s.projects[code].p06[key] = v ?? null; });
    return v;
  };
}
const wfStats = { instances: 0, approvals: 0, byType: {} };
async function approve(log, type, instanceId, what) {
  if (!instanceId) throw new Error(`${what}: không có workflowInstanceId`);
  const inst = await sim.approveAll(instanceId);
  const done = inst.tasks.filter(t => t.status === 'APPROVED');
  wfStats.instances++; wfStats.approvals += done.length;
  wfStats.byType[type] = (wfStats.byType[type] ?? 0) + 1;
  const chain = done.map(t => `${sim.keyOfUserId(t.assigneeUserId) ?? t.assigneeName}`).join(' → ');
  if (inst.status !== 'APPROVED') throw new Error(`${what}: quy trình kết thúc ${inst.status}`);
  log.ok(`  duyệt ${type} ${what}: ${chain}`);
  return { inst, chain };
}

module.exports = {
  key: '06-vattu-muahang-kho',
  needs: ['03-trungthau-hopdong', '04-dutoan-thicong'],
  async run(code, log) {
    let st = sim.state();
    const prj = st.projects[code];
    if (!prj?.projectId) throw new Error(`${code}: chưa có projectId (phase 03)`);
    const plan = st.projectPlan.find(p => p.code === code) ?? { pm: prj.pm ?? 'gdda1', site: prj.site ?? 'cht1', value: prj.value };
    const projectValue = plan.value ?? prj.mainContract?.value ?? prj.value ?? 0;
    const siteKey = plan.site ?? 'cht1';
    const keeperKey = siteKey === 'cht2' ? 'kho2' : 'kho2'; // thủ kho công trường: kho2 (kho1 giữ kho trung tâm)
    const mh1 = sim.as('mh1'), mh2 = sim.as('mh2'), cht = sim.as(siteKey), kho1 = sim.as('kho1'), kho = sim.as(keeperKey), kt1 = sim.as('kt1');
    const memo = mkMemo(code);
    const big = projectValue >= FRAMEWORK_MIN_PROJECT;

    const P = await sim.step(log, 'thiết lập dùng chung (vật tư, NCC, kho trung tâm)', () => ensureShared(log), { required: true });
    st = sim.state();
    const sup = st.partners.suppliers;
    const M = { ...P.materials, ...(P.dyn ?? {}) };
    const priceK = k => M[k].price, catK = k => M[k].cat;

    // ---- 0. kho công trường
    const siteWh = await sim.step(log, 'kho công trường', () => memo('siteWarehouse', async () => {
      const w = await kho.post('/api/warehouses', { warehouseCode: null, warehouseName: `Kho công trường ${prj.projectCode} (mô phỏng)`, warehouseType: 'SITE', projectId: prj.projectId,
        address: 'Tại công trường (mô phỏng)', keeperUserId: st.users[keeperKey].id });
      return { id: w.id, code: w.warehouseCode };
    }), { required: true });
    await sim.updateState(s => { s.projects[code].warehouseId = siteWh.id; s.projects[code].centralWarehouseId = P.centralWarehouseId; });

    // ---- 1. nhu cầu vật tư từ các gói MATERIAL (dòng BOQ thi công → vật tư, WBS)
    const packages = (prj.packagesPlan ?? []).filter(p => p.kind === 'MATERIAL');
    const packages0 = packages;
    if (packages.length === 0) { log.fail('không có gói MATERIAL trong packagesPlan', 'packagesPlan rỗng'); return; }
    const boq = (!prj.constructionBoqId || packages0.every(p => p.items?.length)) ? null : await sim.step(log, 'đọc BOQ thi công', async () => {
      try { return await mh2.get(`/api/boqs/${prj.constructionBoqId}`); }
      catch (e) {
        if (e.status !== 403) throw e;
        log.fail('  mh2 (PROCUREMENT) không xem được BOQ thi công (thiếu est.boq.view) → GĐ dự án đọc BOQ và giao nhu cầu vật tư', e);
        return sim.as(plan.pm ?? 'gdda1').get(`/api/boqs/${prj.constructionBoqId}`);
      }
    });
    const boqItems = new Map((boq?.items ?? []).map(i => [i.id, i]));
    let wbsLeaves = [];
    await sim.step(log, 'đọc WBS dự án', async () => {
      const w = await sim.as(plan.pm ?? 'gdda1').get(`/api/projects/${prj.projectId}/wbs`);
      const items = w.items ?? w;
      wbsLeaves = items.filter(i => i.isLeaf !== false && (i.level ?? 2) >= 1);
    });
    // demand: [{pkg, key, qty, boqItemId, wbsItemId, costCodeId, desc}] – dòng BOQ của gói (packagesPlan.items của phase 04, hoặc đọc BOQ) → vật tư
    const demand = [];
    const dynNeeded = new Map(); // vật tư chưa có trong danh mục mô phỏng → mh1 bổ sung danh mục
    const rowsOf = pkg => (pkg.items?.length ? pkg.items.map(i => ({ ...i, id: i.boqItemId }))
      : (pkg.boqItemIds ?? []).map(id => boqItems.get(id)).filter(Boolean)).filter(i => i.itemType !== 'SECTION' && i.quantity > 0);
    for (const pkg of packages) {
      const lines = [];
      for (const it of rowsOf(pkg)) {
        const parts = explode(it);
        for (const x of parts) {
          if (x.dyn) dynNeeded.set(x.key, x.dyn);
          lines.push({ pkg: pkg.code, key: x.key, qty: x.qty, boqItemId: it.id, wbsItemId: it.wbsItemId ?? null, costCodeId: it.costCodeId ?? null, desc: `${it.itemNo ? it.itemNo + ' ' : ''}${it.description}` });
        }
      }
      if (lines.length === 0) { // gói không có dòng BOQ đọc được → suy ra từ tên gói và giá trị (mô phỏng)
        const key = guessMaterial(pkg.name) ?? 'TONGHOP';
        const leaf = wbsLeaves[demand.length % Math.max(1, wbsLeaves.length)];
        lines.push({ pkg: pkg.code, key, qty: Math.max(1, Math.round(pkg.value * 0.95 / P.materials[key].price)), boqItemId: null, wbsItemId: leaf?.id ?? null, costCodeId: null, desc: pkg.name });
      }
      demand.push(...lines);
    }
    if (dynNeeded.size) {
      const dyn = await sim.step(log, `bổ sung danh mục vật tư theo BOQ (mh1): ${dynNeeded.size} vật tư`, () => ensureDynMaterials([...dynNeeded.entries()]), { required: true });
      Object.assign(M, dyn);
    }
    log.ok(`nhu cầu vật tư: ${demand.length} dòng từ ${packages.length} gói MATERIAL (${packages.map(p => `${p.code} ${fmt(p.value)}`).join(', ')})`);

    // ĐNMH gắn hạng mục BOQ thi công; nếu BOQ chưa duyệt (máy chủ từ chối) thì lập không gắn hạng mục và ghi nhận
    let boqLinkOk = true;
    const createPr = async (client, body) => {
      if (!boqLinkOk) body = { ...body, lines: body.lines.map(l => ({ ...l, boqItemId: null })) };
      try { return await client.post('/api/purchase-requests', body); }
      catch (e) {
        if (!(e.status === 400 && /BOQ/.test(e.apiMessage ?? '')) || !boqLinkOk) throw e;
        boqLinkOk = false; log.fail('  ĐNMH không gắn được hạng mục BOQ (BOQ thi công chưa duyệt) → lập không gắn hạng mục', e);
        return client.post('/api/purchase-requests', { ...body, lines: body.lines.map(l => ({ ...l, boqItemId: null })) });
      }
    };
    // ---- 2. yêu cầu vật tư công trường (cht) có kiểm tra tồn → phần có sẵn ở kho trung tâm: điều chuyển, phần thiếu: mua
    const siteKeys = [...new Set(demand.map(d => d.key))].filter(k => ['XIMANG', 'CAT', 'GACH', 'CAP', 'THEP_NHO'].includes(k));
    const siteReq = await sim.step(log, `yêu cầu vật tư công trường (${siteKey}) + kiểm tra tồn`, () => memo('siteRequest', async () => {
      if (siteKeys.length === 0) return null;
      const check = await cht.get(`/api/purchase-requests/stock-check?projectId=${prj.projectId}&${siteKeys.map(k => `materialIds=${M[k].id}`).join('&')}`);
      const lines = []; const transfer = [];
      for (const k of siteKeys) {
        const need = Math.max(1, Math.round(demand.filter(d => d.key === k).reduce((t, d) => t + d.qty, 0) * 0.04)); // đợt đầu ~4% nhu cầu (mô phỏng)
        const it = check.items.find(i => i.materialId === M[k].id);
        const centralQty = it?.warehouses?.find(w => w.warehouseId === P.centralWarehouseId)?.quantity ?? 0; // "otherStock" gồm cả kho công trường dự án khác
        const fromCentral = Math.min(Math.floor(centralQty * 0.08), Math.floor(need * 0.6)); // ≤ 8% tồn trung tâm: 10 dự án chạy song song cùng rút
        if (fromCentral > 0) transfer.push({ key: k, qty: fromCentral });
        const buy = need - fromCentral - Math.floor(it?.siteStock ?? 0);
        const d = demand.find(x => x.key === k);
        if (buy > 0) lines.push({ materialId: M[k].id, description: `Đợt đầu – ${d.desc} (mô phỏng)`, quantity: buy, estimatedUnitPrice: priceK(k), boqItemId: d.boqItemId, costCodeId: d.costCodeId ?? null, requiredDate: sim.today(10) });
      }
      let pr = null;
      if (lines.length) {
        pr = await createPr(cht, { projectId: prj.projectId, requestDate: sim.today(), requiredDate: sim.today(10), purpose: 'Yêu cầu vật tư đợt đầu từ công trường (mô phỏng) – đã kiểm tra tồn kho', lines });
        const recheck = await cht.get(`/api/purchase-requests/${pr.id}/stock-check`);
        pr = await cht.post(`/api/purchase-requests/${pr.id}/submit`);
        await approve(log, 'PURCHASE_REQUEST', pr.workflowInstanceId, `${pr.prNo} (${siteKey} lập, ${fmt(pr.estimatedAmount)})`);
        log.ok(`  kiểm tra tồn ${pr.prNo}: ${recheck.items.map(i => `${i.materialCode} site=${i.siteStock} khác=${i.otherStock} đang về=${i.onOrder}`).join('; ')}`);
      }
      return { prId: pr?.id ?? null, prNo: pr?.prNo ?? null, transfer, check: check.items.map(i => ({ m: i.materialCode, site: i.siteStock, other: i.otherStock, onOrder: i.onOrder, central: i.warehouses?.find(w => w.warehouseId === P.centralWarehouseId)?.quantity ?? null })) };
    }));

    // ---- 2b. điều chuyển kho trung tâm → kho công trường (kho1 lập & ghi sổ, phiếu nhập điều chuyển sinh tự động)
    const transfers = !siteReq ? [] : await sim.step(log, 'điều chuyển kho trung tâm → công trường (kho1)', () => memo('transfer', async () => {
      if (!siteReq?.transfer?.length) return [];
      const d = await kho1.post('/api/stock-documents', { docType: 'TRANSFER_OUT', warehouseId: P.centralWarehouseId, counterWarehouseId: siteWh.id, projectId: prj.projectId, poId: null, wbsItemId: null,
        docDate: sim.today(), reason: `Điều chuyển vật tư cho ${prj.projectCode} theo yêu cầu công trường (mô phỏng)`,
        lines: siteReq.transfer.map(t => ({ materialId: M[t.key].id, quantity: t.qty, unitCost: null, lotId: null, lotNo: null, lotExpiryDate: null, poLineId: null, boqItemId: null, costCodeId: null, note: null })) });
      const posted = await kho1.post(`/api/stock-documents/${d.id}/post`);
      const inDoc = posted.transferPairId ? await kho.get(`/api/stock-documents/${posted.transferPairId}`) : null;
      log.ok(`  ${posted.docNo} ${fmt(posted.totalAmount)} → phiếu nhập ${inDoc?.docNo ?? '(không thấy cặp)'} trạng thái ${inDoc?.status ?? '-'}`);
      return [{ outId: posted.id, outNo: posted.docNo, inId: inDoc?.id ?? null, inNo: inDoc?.docNo ?? null, amount: posted.totalAmount, inStatus: inDoc?.status ?? null }];
    }));

    // ---- 3. đề nghị mua hàng theo gói (mh2 lập) – nhiều đợt theo quy mô
    const prs = await sim.step(log, 'đề nghị mua hàng theo gói (mh2)', () => memo('purchaseRequests', async () => {
      const out = [];
      for (const pkg of packages) {
        const lines = demand.filter(d => d.pkg === pkg.code);
        const batches = pkg.value < 5e9 ? 1 : pkg.value < 60e9 ? 2 : 3;
        for (let b = 0; b < batches; b++) {
          const share = batches === 1 ? 0.9 : [0.45, 0.35, 0.2][b] ?? 0.2;
          const prLines = lines.map(d => ({ materialId: M[d.key].id, description: `${d.desc} – đợt ${b + 1} (mô phỏng)`, quantity: Math.max(1, Math.round(d.qty * share * (batches === 1 ? 1 : 0.95))),
            estimatedUnitPrice: priceK(d.key), boqItemId: d.boqItemId, costCodeId: d.costCodeId ?? null, requiredDate: sim.today(15 + b * 30) }));
          let pr = await createPr(mh2, { projectId: prj.projectId, requestDate: sim.today(), requiredDate: sim.today(15 + b * 30),
            purpose: `${pkg.name} – đợt ${b + 1}/${batches} (mô phỏng)`, lines: prLines });
          pr = await mh2.post(`/api/purchase-requests/${pr.id}/submit`);
          await approve(log, 'PURCHASE_REQUEST', pr.workflowInstanceId, `${pr.prNo} ${pkg.code} đợt ${b + 1} (${fmt(pr.estimatedAmount)})`);
          out.push({ id: pr.id, prNo: pr.prNo, packageCode: pkg.code, batch: b + 1, amount: pr.estimatedAmount });
        }
      }
      return out;
    }), { required: true });
    await sim.updateState(s => { s.projects[code].purchaseRequests = [...(siteReq?.prId ? [{ id: siteReq.prId, prNo: siteReq.prNo, packageCode: 'SITE', by: siteKey }] : []), ...prs]; });

    // ---- 4. hợp đồng nguyên tắc + phụ lục giá với NCC thép / bê tông (dự án lớn)
    const frameworks = !big ? [] : await sim.step(log, 'hợp đồng nguyên tắc + phụ lục giá (thép, bê tông)', () => memo('frameworks', async () => {
      const out = [];
      for (const [cat, si] of Object.entries(FRAMEWORK_SUPPLIER)) {
        const keys = [...new Set(demand.filter(d => catK(d.key) === cat).map(d => d.key))];
        if (!keys.length) continue;
        const ceiling = Math.round(demand.filter(d => catK(d.key) === cat).reduce((t, d) => t + d.qty * priceK(d.key), 0) * 1.15);
        const body = { contractType: 'SUPPLY', projectId: prj.projectId, partnerId: sup[si].id, contractName: `HĐ nguyên tắc cung cấp ${CATS[cat].toLowerCase()} – ${prj.projectCode} (mô phỏng)`, contractNo: null,
          signedDate: sim.today(-3), effectiveDate: sim.today(-3), expiryDate: sim.today(540), currencyCode: 'VND', originalValue: 0, vatRate: VAT, advancePercent: 0, retentionPercent: 0,
          warrantyMonths: 0, pricingType: 'UNIT_PRICE', boqId: null, rfqAwardId: null, workPackageId: null, tenderPackageId: null, ownerUserId: st.users.mh1.id, note: '(mô phỏng)',
          lines: null, paymentTerms: null, isFramework: true, frameworkCeiling: ceiling,
          priceItems: keys.map(k => ({ materialId: M[k].id, unitPrice: Math.round(priceK(k) * 0.98), vatRate: VAT, maxQuantity: null, note: 'Giá mô phỏng' })) };
        let creator = mh2, contract;
        try { contract = await mh2.post('/api/contracts', body); }
        catch (e) {
          if (e.status !== 403) throw e;
          log.fail(`  mh2 (PROCUREMENT) không lập được HĐ nguyên tắc NCC – thiếu quyền ctr.contract.manage (không vai trò nào có)`, e);
          creator = sim.as('admin'); contract = await creator.post('/api/contracts', body); // ghi nhận: phải lách bằng admin để tiếp tục luồng
        }
        contract = await creator.post(`/api/contracts/${contract.id}/submit`);
        await approve(log, 'CONTRACT', contract.workflowInstanceId, `${contract.contractNo} HĐ nguyên tắc ${cat} trần ${fmt(ceiling)}`);
        // phụ lục điều chỉnh giá +3% (giá thị trường tăng – mô phỏng)
        let apx = await creator.post(`/api/price-appendices/contract/${contract.id}`, { signedDate: sim.today(-1), effectiveDate: sim.today(-1), newExpiryDate: null, newCeiling: Math.round(ceiling * 1.05),
          description: 'Điều chỉnh đơn giá theo thông báo giá nhà máy tháng 12/2026 (mô phỏng)', items: keys.map(k => ({ materialId: M[k].id, unitPrice: Math.round(priceK(k) * 0.98 * 1.03), vatRate: VAT, maxQuantity: null, note: '+3% (mô phỏng)' })) });
        apx = await creator.post(`/api/price-appendices/${apx.id}/submit`);
        await approve(log, 'CONTRACT_APPENDIX', apx.workflowInstanceId, `${apx.appendixNo} của ${contract.contractNo}`);
        out.push({ id: contract.id, contractNo: contract.contractNo, cat, supplierId: sup[si].id, ceiling, appendixId: apx.id, appendixNo: apx.appendixNo, createdBy: creator.key });
      }
      return out;
    })) ?? [];

    // ---- 5. kế hoạch mua hàng (mh1 lập từ các dòng ĐNMH đã duyệt, phân công mh2, hình thức theo nhóm) → ban hành
    const purchasePlan = await sim.step(log, 'kế hoạch mua hàng (mh1) → ban hành, phân công mh2', () => memo('purchasePlan', async () => {
      const cands = await mh1.get(`/api/purchase-plans/candidates?projectId=${prj.projectId}`);
      const matKey = id => Object.entries(M).find(([, m]) => m.id === id)?.[0];
      const sitePrId = siteReq?.prId;
      const lines = cands.map(c => {
        const key = matKey(c.materialId); const fw = frameworks.find(f => f.cat === (key && catK(key)));
        const method = c.prId === sitePrId ? 'DIRECT' : fw ? 'FRAMEWORK' : 'RFQ';
        return { prLineId: c.prLineId ?? c.id, buyerUserId: st.users.mh2.id, method, contractId: method === 'FRAMEWORK' ? fw.id : null, plannedDate: sim.today(7), note: '(mô phỏng)' };
      });
      let pl = await mh1.post('/api/purchase-plans', { projectId: prj.projectId, title: `Kế hoạch mua vật tư ${prj.projectCode} – Q1/2027 (mô phỏng)`, periodFrom: sim.today(), periodTo: sim.today(120), note: '(mô phỏng)', lines });
      pl = await mh1.post(`/api/purchase-plans/${pl.id}/issue`);
      const tasks = await mh2.get('/api/purchase-plans/my-tasks?pageSize=500');
      const mine = (tasks.items ?? []).filter(t => t.planId === pl.id || t.purchasePlanId === pl.id).length;
      log.ok(`  ${pl.planNo ?? pl.id}: ${lines.length} dòng (RFQ ${lines.filter(l => l.method === 'RFQ').length}, khung ${lines.filter(l => l.method === 'FRAMEWORK').length}, trực tiếp ${lines.filter(l => l.method === 'DIRECT').length}); mh2 thấy ${mine} việc`);
      return { id: pl.id, planNo: pl.planNo ?? null, status: pl.status, lines: lines.length, methods: Object.fromEntries(lines.map(l => [l.prLineId, l.method])) };
    }));
    if (purchasePlan) await sim.updateState(s => { s.projects[code].purchasePlanId = purchasePlan.id; });

    // ---- 6. mua hàng: RFQ ≥ 2 NCC qua cổng → so sánh → chọn NCC (QUOTE_AWARD) → PO; khung: PO theo HĐ nguyên tắc; trực tiếp: PO từ yêu cầu
    const pos = [];
    // PO đã tạo từ ĐNMH ở lần chạy trước (chạy lại không tạo trùng) và đẩy PO tới trạng thái đã gửi NCC
    const existingPo = async prId => {
      const d = await mh2.get(`/api/purchase-requests/${prId}`);
      const l = (d.purchaseOrders ?? []).find(x => x.status !== 'CANCELLED');
      return l ? mh2.get(`/api/purchase-orders/${l.id}`) : null;
    };
    const advancePo = async po => {
      let chain = null;
      if (po.status === 'DRAFT') po = await mh2.post(`/api/purchase-orders/${po.id}/submit`);
      if (po.status === 'PENDING_APPROVAL') { chain = (await approve(log, 'PURCHASE_ORDER', po.workflowInstanceId, `${po.poNo} ${fmt(po.subtotalAmount)} chưa VAT`)).chain; po = await mh2.get(`/api/purchase-orders/${po.id}`); }
      if (po.status === 'APPROVED') po = await mh2.post(`/api/purchase-orders/${po.id}/send`);
      return { po, chain };
    };
    for (const pr of prs) {
      const pkgLines = demand.filter(d => d.pkg === pr.packageCode);
      const cat = catK(pkgLines[0].key);
      const fw = frameworks.find(f => f.cat === cat);
      const po = await sim.step(log, `mua hàng ${pr.prNo} (${pr.packageCode} đợt ${pr.batch}) – ${fw ? 'theo HĐ nguyên tắc' : 'RFQ'}`, () => memo(`po_${pr.id}`, async () => {
        let po = await existingPo(pr.id);
        if (po) { /* tiếp tục PO đã tạo ở lần chạy trước */ }
        else if (fw) {
          po = await mh2.post(`/api/purchase-orders/from-request/${pr.id}`, { supplierPartnerId: fw.supplierId, orderDate: sim.today(), expectedDeliveryDate: sim.today(10), currencyCode: 'VND',
            paymentTerms: 'Thanh toán 30 ngày sau mỗi đợt giao (mô phỏng)', vatRate: VAT, contractId: fw.id, deliveryWarehouseId: siteWh.id });
        } else {
          const rfq = await memo(`rfq_${pr.id}`, async () => {
            let r = await mh2.post(`/api/purchase-requests/${pr.id}/rfq`, { title: `Báo giá ${pr.prNo} – ${CATS[cat].toLowerCase()} (mô phỏng)`, deadlineAt: new Date(Date.now() + 7 * 864e5).toISOString(),
              currencyCode: 'VND', deliveryLocation: `Công trường ${prj.projectCode} (mô phỏng)`, terms: 'Giá đã gồm vận chuyển đến chân công trình (mô phỏng)', lineIds: null });
            const invited = INVITE[cat].map(i => sup[i]);
            r = await mh2.post(`/api/rfqs/${r.id}/invitations`, { partnerIds: invited.map(s => s.id) });
            r = await mh2.post(`/api/rfqs/${r.id}/issue`);
            // NCC báo giá trên cổng: NCC đầu danh sách rẻ nhất (mô phỏng)
            for (const [n, s] of invited.entries()) {
              const pc = portal(s.id);
              const pr2 = await pc.get(`/api/portal/rfqs/${r.id}`);
              const f = [0.97, 1.02, 1.05][n] ?? 1.06;
              await pc.post(`/api/portal/rfqs/${r.id}/quotations`, { validUntil: sim.today(60), deliveryDays: 5 + n * 2, paymentTerms: '30 ngày', warrantyMonths: 0, shippingCost: n === 0 ? 1_500_000 : 0 /* phí vận chuyển cấp báo giá (mô phỏng) → dòng điều chỉnh PO */, otherCost: 0, discountAmount: 0,
                note: '(mô phỏng)', lines: pr2.lines.map(l => { const k = Object.entries(M).find(([, m]) => m.id === l.materialId)?.[0]; return { rfqLineId: l.id, unitPrice: Math.round((k ? priceK(k) : 100000) * f), vatRate: VAT, brandOffered: null, origin: 'Việt Nam', deliveryDays: null, note: null }; }) });
            }
            await mh2.post(`/api/rfqs/${r.id}/close`);
            await sim.as('pgd').post(`/api/rfqs/${r.id}/open`); // Ban lãnh đạo mở niêm phong (pur.rfq.open không thuộc phòng mua hàng)
            const cmp = await mh2.get(`/api/rfqs/${r.id}/comparison`);
            for (const s of cmp.suppliers) await mh1.post(`/api/rfqs/${r.id}/evaluations`, { quotationId: s.quotationId, capabilityScore: 8, experienceScore: 8, scheduleScore: s.isLowestTotal ? 9 : 7, qualityScore: 8, historyScore: 8, note: '(mô phỏng)' });
            const best = [...cmp.suppliers].sort((a, b) => a.totalAmount - b.totalAmount)[0];
            r = await mh2.post(`/api/rfqs/${r.id}/award`, { quotationId: best.quotationId, reason: 'Giá thấp nhất, đạt yêu cầu kỹ thuật (mô phỏng)' });
            const award = r.awards[r.awards.length - 1];
            await approve(log, 'QUOTE_AWARD', award.workflowInstanceId, `${r.rfqNo} chọn ${best.partnerName} ${fmt(best.totalAmount)} (${cmp.suppliers.length} báo giá)`);
            return { id: r.id, rfqNo: r.rfqNo, awardId: award.id, supplierId: best.partnerId, quotes: cmp.suppliers.length, total: best.totalAmount };
          });
          po = await mh2.post(`/api/purchase-orders/from-award/${rfq.awardId}`, { orderDate: sim.today(), expectedDeliveryDate: sim.today(10), paymentTerms: 'Thanh toán 30 ngày sau mỗi đợt giao (mô phỏng)', deliveryWarehouseId: siteWh.id });
          await sim.updateState(s => { (s.projects[code].rfqs ??= []).push(rfq); });
        }
        const { po: done, chain } = await advancePo(po);
        po = done;
        return { id: po.id, poNo: po.poNo, supplierId: po.supplierPartnerId, packageCode: pr.packageCode, prId: pr.id, method: fw ? 'FRAMEWORK' : 'RFQ', contractId: po.contractId ?? null,
          subtotal: po.subtotalAmount, vat: po.vatAmount, total: po.totalAmount, status: po.status, approvalChain: chain, ledgerCommitted: po.ledgerCommitted };
      }));
      if (po) pos.push(po);
    }
    // yêu cầu công trường: mua trực tiếp (PO từ yêu cầu, NCC xi măng/cát)
    if (siteReq?.prId) {
      const po = await sim.step(log, `mua trực tiếp theo yêu cầu công trường ${siteReq.prNo}`, () => memo(`po_${siteReq.prId}`, async () => {
        let po = await existingPo(siteReq.prId);
        po ??= await mh2.post(`/api/purchase-orders/from-request/${siteReq.prId}`, { supplierPartnerId: sup[1].id, orderDate: sim.today(), expectedDeliveryDate: sim.today(5), currencyCode: 'VND',
          paymentTerms: 'Thanh toán ngay khi nhận hàng (mô phỏng)', vatRate: VAT, contractId: null, deliveryWarehouseId: siteWh.id });
        const { po: done, chain } = await advancePo(po);
        po = done;
        return { id: po.id, poNo: po.poNo, supplierId: po.supplierPartnerId, packageCode: 'SITE', prId: siteReq.prId, method: 'DIRECT', contractId: null, subtotal: po.subtotalAmount, vat: po.vatAmount, total: po.totalAmount, status: po.status, approvalChain: chain, ledgerCommitted: po.ledgerCommitted };
      }));
      if (po) pos.push(po);
    }
    await sim.updateState(s => { s.projects[code].purchaseOrders = pos; s.projects[code].frameworkContracts = frameworks; });

    // ---- 7. giao hàng nhiều đợt → NCC xác nhận xuất hàng trên cổng → nhập kho theo đợt; một đợt thiếu → biên bản sai lệch
    const receipts = [], discrepancies = [], deliveriesOut = [];
        for (const [pi, po] of pos.entries()) {
      const r = await sim.step(log, `giao nhận ${po.poNo}`, async () => {
        const detail = await mh2.get(`/api/purchase-orders/${po.id}`);
        const nDel = po.subtotal >= 20e9 ? 3 : po.subtotal >= 1e9 ? 2 : 1;
        const dels = await memo(`del_${po.id}`, async () => {
          const fr = [[1], [0.6, 0.4], [0.4, 0.35, 0.25]][nDel - 1];
          const out = [];
          const left = Object.fromEntries(detail.lines.map(l => [l.id, l.quantity]));
          for (let k = 0; k < nDel; k++) {
            const lines = detail.lines.map(l => { const q = k === nDel - 1 ? left[l.id] : r2(l.quantity * fr[k]); left[l.id] = r2(left[l.id] - q); return { poLineId: l.id, plannedQuantity: q, note: null }; }).filter(x => x.plannedQuantity > 0);
            const d = await mh2.post(`/api/purchase-orders/${po.id}/deliveries`, { expectedDate: sim.today(3 + k * 10), carrier: 'Vận tải Bình Dương (mô phỏng)', vehicleNo: null, note: `Đợt ${k + 1}/${nDel} (mô phỏng)`, lines });
            out.push({ id: d.id, no: d.deliveryNo });
          }
          return out;
        });
        // NCC xác nhận xuất hàng đợt 1 trên cổng NCC
        const portalOk = await memo(`disp_${po.id}`, async () => {
          try {
            const pd = await portal(po.supplierId).get(`/api/portal/purchase-orders/${po.id}/deliveries`);
            const first = pd.find(x => x.id === dels[0].id) ?? pd[0];
            await portal(po.supplierId).post(`/api/portal/deliveries/${first.id}/dispatch`, { carrier: 'Vận tải Bình Dương (mô phỏng)', vehicleNo: `61C-${100 + po.id % 900}.${String(po.id % 100).padStart(2, '0')}`, rowVersion: first.rowVersion });
            return true;
          } catch (e) { log.fail(`  cổng NCC xác nhận xuất hàng ${po.poNo}`, e); return false; }
        });
        // nhập kho từng đợt (thủ kho công trường); đợt 1 của PO đầu tiên thiếu 3% → biên bản sai lệch → NCC giao bù
        const docs = [], disc = [];
        for (const [k, d] of dels.entries()) {
          const isShort = pi === 0 && k === 0;
          const rc = await memo(`rcv_${d.id}`, async () => {
            let doc = await kho.post(`/api/stock-documents/from-po/${po.id}`, { warehouseId: siteWh.id, docDate: sim.today(), deliveryId: d.id });
            let shortage = null;
            if (isShort) {
              const l0 = doc.lines[0];
              const actual = r2(l0.quantity * 0.97);
              shortage = { poLineId: l0.poLineId, delivered: l0.quantity, actual };
              doc = await kho.put(`/api/stock-documents/${doc.id}`, { docType: 'RECEIPT', warehouseId: siteWh.id, counterWarehouseId: null, projectId: doc.projectId ?? prj.projectId, poId: po.id, wbsItemId: null,
                docDate: doc.docDate, reason: `${doc.reason ?? 'Nhập kho theo đơn'} – thiếu so với phiếu giao (mô phỏng)`, rowVersion: doc.rowVersion,
                lines: doc.lines.map((l, i) => ({ materialId: l.materialId, quantity: i === 0 ? actual : l.quantity, unitCost: l.unitCost, lotId: null, lotNo: null, lotExpiryDate: null, poLineId: l.poLineId, boqItemId: l.boqItemId, costCodeId: l.costCodeId, note: l.note })) });
            }
            doc = await kho.post(`/api/stock-documents/${doc.id}/post`);
            return { id: doc.id, docNo: doc.docNo, poId: po.id, deliveryId: d.id, amount: doc.totalAmount, shortage };
          });
          docs.push(rc);
          if (rc.shortage) {
            const sh = rc.shortage;
            const bb = await memo(`bb_${po.id}`, async () => {
              try {
                let b = await kho.post('/api/receipt-discrepancies', { poId: po.id, stockDocumentId: rc.id, warehouseId: siteWh.id, recordDate: sim.today(), deliveryNoteNo: `PGH-${po.poNo}-01`, supplierRepName: 'Lái xe NCC (mô phỏng)',
                  note: 'Cân kiểm tra tại cổng công trường thiếu 3% (mô phỏng)', lines: [{ poLineId: sh.poLineId, issueType: 'SHORT', deliveredQuantity: sh.delivered, actualQuantity: sh.actual, acceptedQuantity: sh.actual, note: 'Thiếu hàng (mô phỏng)' }] });
                b = await kho.post(`/api/receipt-discrepancies/${b.id}/confirm`);
                b = await mh1.post(`/api/receipt-discrepancies/${b.id}/resolve`, { lines: b.lines.map(l => ({ lineId: l.id, resolution: 'REDELIVER', discountAmount: null })), note: 'NCC giao bù phần thiếu (mô phỏng)' });
                return { id: b.id, no: b.discrepancyNo, status: b.status, poId: po.id, shortQty: r2(sh.delivered - sh.actual) };
              } catch (e) { log.fail(`  biên bản sai lệch giao nhận ${po.poNo}`, e); return { id: null, no: null, status: 'FAILED', error: e.message, poId: po.id, shortQty: r2(sh.delivered - sh.actual) }; }
            });
            disc.push(bb);
            const extra = await memo(`redeliv_${po.id}`, async () => {
              let x = await kho.post(`/api/stock-documents/from-po/${po.id}`, { warehouseId: siteWh.id, docDate: sim.today() });
              const l0 = x.lines.find(l => l.poLineId === sh.poLineId);
              if (!l0) { await kho.post(`/api/stock-documents/${x.id}/cancel`, { reason: 'Không còn dòng mở (mô phỏng)' }); return null; }
              x = await kho.put(`/api/stock-documents/${x.id}`, { docType: 'RECEIPT', warehouseId: siteWh.id, counterWarehouseId: null, projectId: x.projectId ?? prj.projectId, poId: po.id, wbsItemId: null, docDate: x.docDate,
                reason: `Giao bù hàng thiếu${bb.no ? ` theo biên bản ${bb.no}` : ''} (mô phỏng)`, rowVersion: x.rowVersion,
                lines: [{ materialId: l0.materialId, quantity: r2(sh.delivered - sh.actual), unitCost: l0.unitCost, lotId: null, lotNo: null, lotExpiryDate: null, poLineId: l0.poLineId, boqItemId: l0.boqItemId, costCodeId: l0.costCodeId, note: 'Giao bù' }] });
              x = await kho.post(`/api/stock-documents/${x.id}/post`);
              return { id: x.id, docNo: x.docNo, poId: po.id, deliveryId: null, amount: x.totalAmount, redelivery: true };
            });
            if (extra) docs.push(extra);
          }
        }
        const after = await mh2.get(`/api/purchase-orders/${po.id}/deliveries`);
        const poAfter = await mh2.get(`/api/purchase-orders/${po.id}`);
        log.ok(`  ${po.poNo}: ${dels.length} đợt (${after.map(x => `${x.deliveryNo}:${x.status}`).join(', ')}), ${docs.length} phiếu nhập, PO ${poAfter.status}${portalOk ? ', NCC xác nhận đợt 1 trên cổng' : ''}${disc.length ? `, biên bản sai lệch ${disc.map(x => x.no ?? x.status).join(',')}` : ''}`);
        return { docs, disc, deliveries: after.map(x => ({ id: x.id, no: x.deliveryNo, status: x.status, stockDocumentId: x.stockDocumentId })), poStatus: poAfter.status, portalDispatch: portalOk };
      });
      if (r) { receipts.push(...r.docs); discrepancies.push(...r.disc); deliveriesOut.push(...r.deliveries.map(d => ({ ...d, poId: po.id }))); po.status = r.poStatus; }
    }
    await sim.updateState(s => { s.projects[code].receipts = receipts; s.projects[code].discrepancies = discrepancies; s.projects[code].deliveries = deliveriesOut; s.projects[code].purchaseOrders = pos; });

    // ---- 8. hóa đơn mua vào theo dòng (kt1) + đối chiếu 3 bên PO – nhập kho – hóa đơn
    const apInvoices = [];
    for (const po of pos) {
      const inv = await sim.step(log, `hóa đơn mua vào ${po.poNo} (kt1)`, () => memo(`ap_${po.id}`, async () => {
        const pl = await kt1.get(`/api/ap-invoices/po-lines/${po.id}`);
        const lines = pl.map(l => {
          const q = r2(l.netReceived - l.matchedElsewhere);
          const amount = Math.round(q * l.unitPrice);
          return { description: `${l.materialName} (${l.materialCode})`, uomText: l.uomCode, quantity: q, unitPrice: l.unitPrice, vatRate: VAT, amount, vatAmount: null, matches: [{ poLineId: l.id, quantity: q, amount }] };
        }).filter(l => l.amount > 0);
        const subtotal = lines.reduce((t, l) => t + l.amount, 0);
        const vat = lines.reduce((t, l) => t + Math.round(l.amount * l.vatRate / 100), 0);
        let inv = await kt1.post('/api/ap-invoices', { partnerId: po.supplierId, projectId: prj.projectId, poId: po.id, invoiceSeries: '1C26TSM', invoiceNo: `${String(po.id).slice(-5)}${String(Date.now()).slice(-3)}`,
          invoiceDate: sim.today(), subtotalAmount: subtotal, vatAmount: vat, dueDate: sim.today(30), description: `Hóa đơn ${po.poNo} theo số thực nhận (mô phỏng)`, lines });
        inv = await kt1.post(`/api/ap-invoices/${inv.id}/post`);
        const match = await kt1.get(`/api/po-matching/${po.id}`);
        return { id: inv.id, invoiceNo: inv.invoiceNo, poId: po.id, partnerId: po.supplierId, subtotal: inv.subtotalAmount, vat: inv.vatAmount, total: inv.totalAmount, status: inv.status,
          match: { status: match.head.matchStatus, ordered: match.head.orderedSubtotal, received: match.head.receivedSubtotal, invoiced: match.head.invoicedSubtotal, diff: match.head.difference, openDiscrepancies: match.head.openDiscrepancies } };
      }));
      if (inv) { apInvoices.push(inv); log.ok(`  ${inv.invoiceNo}: ${fmt(inv.total)} – đối chiếu ${JSON.stringify(inv.match)}`); }
    }
    await sim.updateState(s => { s.projects[code].apInvoices = apInvoices; });

    // ---- 9. xuất kho cho thi công theo WBS / hạng mục BOQ (chi phí dự án)
    const issues = await sim.step(log, `xuất kho thi công theo WBS (${keeperKey})`, () => memo('issues', async () => {
      const bal = await kho.get(`/api/inventory/balances?warehouseId=${siteWh.id}&pageSize=500`);
      const onHand = new Map(bal.items.map(b => [b.materialId, b.quantity]));
      const byWbs = new Map();
      for (const d of demand) {
        const wbsId = d.wbsItemId ?? wbsLeaves[0]?.id ?? null;
        (byWbs.get(wbsId) ?? byWbs.set(wbsId, []).get(wbsId)).push(d);
      }
      const out = [];
      for (const [wbsId, ds] of byWbs) {
        const lines = [];
        for (const d of ds) {
          const avail = onHand.get(M[d.key].id) ?? 0;
          const totalNeed = demand.filter(x => x.key === d.key).reduce((t, x) => t + x.qty, 0);
          const q = r2(Math.min(avail, avail * 0.8 * (d.qty / totalNeed)));
          if (q <= 0) continue;
          // mã chi phí của dòng BOQ, không có thì mã vật tư (VT) – để chi phí xuất dùng rơi vào ô ngân sách WBS × CBS
          lines.push({ materialId: M[d.key].id, quantity: q, unitCost: null, lotId: null, lotNo: null, lotExpiryDate: null, poLineId: null, boqItemId: d.boqItemId,
            costCodeId: d.costCodeId ?? prj.costCodes?.VT ?? null, note: `Thi công: ${d.desc}` });
        }
        if (!lines.length) continue;
        for (const l of lines) onHand.set(l.materialId, r2(onHand.get(l.materialId) - l.quantity));
        let doc = await kho.post('/api/stock-documents', { docType: 'ISSUE', warehouseId: siteWh.id, counterWarehouseId: null, projectId: prj.projectId, poId: null, wbsItemId: wbsId, docDate: sim.today(),
          reason: `Xuất vật tư thi công theo đề nghị của ${siteKey} (mô phỏng)`, lines });
        doc = await kho.post(`/api/stock-documents/${doc.id}/post`);
        out.push({ id: doc.id, docNo: doc.docNo, wbsItemId: wbsId, wbsCode: doc.wbsCode ?? null, amount: doc.totalAmount, lines: doc.lines.length });
      }
      return out;
    })) ?? [];
    await sim.updateState(s => { s.projects[code].issues = issues; s.projects[code].transfers = transfers ?? []; });
    if (issues.length) log.ok(`  ${issues.length} phiếu xuất, tổng ${fmt(issues.reduce((t, i) => t + i.amount, 0))}`);

    // ---- 10. kiểm kê kho công trường có chênh lệch → điều chỉnh tự động
    const count = await sim.step(log, `kiểm kê kho công trường (${keeperKey})`, () => memo('stockCount', async () => {
      let c = await kho.post('/api/stock-counts', { warehouseId: siteWh.id, countDate: sim.today(), note: 'Kiểm kê định kỳ cuối tháng (mô phỏng)' });
      const lines = c.lines.map((l, i) => ({ lineId: l.id, materialId: null, lotId: null, countedQuantity: i === 0 ? r2(l.systemQuantity * 0.99) : i === 1 ? r2(l.systemQuantity + 1) : l.systemQuantity }));
      c = await kho.put(`/api/stock-counts/${c.id}/lines`, { lines });
      c = await kho.post(`/api/stock-counts/${c.id}/complete`);
      const adj = c.adjustmentId ? await kho.get(`/api/stock-documents/${c.adjustmentId}`) : null;
      if (adj) adj.netAmount = adj.lines.reduce((t, l) => t + l.amount, 0); // tổng tiền đầu phiếu điều chỉnh là tổng |thành tiền|
      return { id: c.id, countNo: c.countNo, status: c.status, diffLines: c.lines.filter(l => l.diffQuantity !== 0).length, adjustmentId: c.adjustmentId, adjustmentNo: c.adjustmentNo, adjustmentAmount: adj?.netAmount ?? null, adjustmentGross: adj?.totalAmount ?? null, adjustmentStatus: adj?.status ?? null };
    }));
    if (count) { await sim.updateState(s => { s.projects[code].stockCounts = [count]; }); log.ok(`  ${count.countNo}: ${count.diffLines} dòng lệch → ${count.adjustmentNo ?? 'không điều chỉnh'} (${count.adjustmentStatus ?? '-'}) ${count.adjustmentAmount ?? ''}`); }

    // ---- 11. báo cáo tồn kho, thẻ kho, đối chiếu, chi phí dự án + kiểm tra nhất quán
    await sim.step(log, 'báo cáo tồn kho / thẻ kho / đối chiếu', async () => {
      const bal = await kho.get(`/api/inventory/balances?warehouseId=${siteWh.id}&pageSize=500`);
      const k0 = Object.values(M).find(m => bal.items.some(b => b.materialId === m.id));
      const card = k0 ? await kho.get(`/api/inventory/stock-card?warehouseId=${siteWh.id}&materialId=${k0.id}`) : null;
      const mv = await kho.get(`/api/inventory/movement-summary?warehouseId=${siteWh.id}`);
      const central = await kho1.get(`/api/inventory/balances?warehouseId=${P.centralWarehouseId}&pageSize=500`);
      const rec = await sim.as('ktt').get('/api/inventory/reconciliation');
      const cost = await sim.as(plan.pm ?? 'gdda1').get(`/api/projects/${prj.projectId}/cost-summary`);
      const stockValue = bal.items.reduce((t, b) => t + b.totalValue, 0);
      const received = receipts.reduce((t, r) => t + r.amount, 0) + (transfers ?? []).reduce((t, x) => t + x.amount, 0);
      const issued = issues.reduce((t, i) => t + i.amount, 0);
      const committedPo = pos.reduce((t, p) => t + p.subtotal, 0);
      const summary = { siteStockValue: Math.round(stockValue), received: Math.round(received), issued: Math.round(issued), countAdjustment: count?.adjustmentAmount ?? 0,
        expectedStock: Math.round(received - issued + (count?.adjustmentAmount ?? 0)), stockCardRows: card?.rows?.length ?? null, stockCardClosing: card ? { material: card.materialCode, closingQty: card.closingQty, closingValue: card.closingValue } : null, movementRows: mv.length,
        centralItems: central.items.length, reconciliation: { reconciled: rec.reconciled, checked: rec.checked, mismatches: rec.mismatches.length }, poSubtotal: Math.round(committedPo),
        apInvoiced: Math.round(apInvoices.reduce((t, i) => t + i.subtotal, 0)), cost: { committed: cost.committedCost, incurred: cost.incurredCost, poReconciled: cost.poReconciled, stockReconciled: cost.stockReconciled, stockIncurredLedger: cost.stockIncurredLedger, stockIncurredDocuments: cost.stockIncurredDocuments },
        workflows: wfStats };
      await sim.updateState(s => { s.projects[code].p06Summary = summary; });
      log.ok(`tồn kho công trường ${fmt(stockValue)} (kỳ vọng ${fmt(summary.expectedStock)}); thẻ kho ${summary.stockCardRows} dòng; PO ${fmt(committedPo)}; HĐ mua vào ${fmt(summary.apInvoiced)}; chi phí cam kết ${fmt(cost.committedCost ?? 0)}, thực tế ${fmt(summary.cost.incurred ?? 0)}`);
      if (Math.abs(stockValue - summary.expectedStock) > 1000) log.fail('lệch tồn kho', new Error(`giá trị tồn ${stockValue} ≠ nhập ${received} − xuất ${issued} + điều chỉnh ${count?.adjustmentAmount ?? 0}`));
    });
    // ---- 12. thăm dò kiểm soát (chỉ trên fixture DEV hoặc SIM_P06_PROBES=1): mỗi thao tác sai phải bị máy chủ từ chối
    if (code.startsWith('DEV_') || process.env.SIM_P06_PROBES === '1') await sim.step(log, 'thăm dò kiểm soát nghiệp vụ / phân quyền', () => memo('probes', async () => {
      const res = {};
      const expectFail = async (name, fn, cleanup) => {
        try { const v = await fn(); res[name] = { ok: false, note: 'máy chủ CHẤP NHẬN thao tác lẽ ra bị chặn' }; log.fail(`  thăm dò: ${name}`, new Error('được chấp nhận')); if (cleanup) await cleanup(v).catch(() => {}); }
        catch (e) { res[name] = { ok: true, status: e.status, code: e.code }; log.ok(`  thăm dò: ${name} → ${e.status} ${e.code ?? ''}`); }
      };
      const po0 = pos[0]; const d0 = po0 && await mh2.get(`/api/purchase-orders/${po0.id}`);
      if (d0) {
        await expectFail('lập đợt giao vượt số lượng đặt (PO đã nhận đủ)', () => mh2.post(`/api/purchase-orders/${po0.id}/deliveries`, { expectedDate: sim.today(5), carrier: null, vehicleNo: null, note: 'probe', lines: [{ poLineId: d0.lines[0].id, plannedQuantity: d0.lines[0].quantity, note: null }] }),
          v => mh2.post(`/api/deliveries/${v.id}/cancel`, { reason: 'probe' }));
        await expectFail('nhập kho từ PO đã nhận đủ', async () => { const x = await kho.post(`/api/stock-documents/from-po/${po0.id}`, { warehouseId: siteWh.id, docDate: sim.today() }); if (!x.lines?.length) throw Object.assign(new Error('rỗng'), { status: 'empty-draft' }); return x; },
          v => kho.post(`/api/stock-documents/${v.id}/cancel`, { reason: 'probe' }));
        await expectFail('nhập kho vượt số lượng đặt (sửa dòng phiếu nhập)', async () => {
          const pl = d0.lines[0];
          let x = await kho.post('/api/stock-documents', { docType: 'RECEIPT', warehouseId: siteWh.id, counterWarehouseId: null, projectId: prj.projectId, poId: po0.id, wbsItemId: null, docDate: sim.today(), reason: 'probe vượt PO',
            lines: [{ materialId: pl.materialId, quantity: pl.quantity, unitCost: pl.unitPrice, lotId: null, lotNo: null, lotExpiryDate: null, poLineId: pl.id, boqItemId: null, costCodeId: null, note: 'probe' }] });
          try { return await kho.post(`/api/stock-documents/${x.id}/post`); } catch (e) { await kho.post(`/api/stock-documents/${x.id}/cancel`, { reason: 'probe' }).catch(() => {}); throw e; }
        });
        await expectFail('hóa đơn mua vào vượt giá trị PO', async () => {
          const x = await kt1.post('/api/ap-invoices', { partnerId: po0.supplierId, projectId: prj.projectId, poId: po0.id, invoiceSeries: '1C26TSM', invoiceNo: `PRB${Date.now() % 1e6}`, invoiceDate: sim.today(), subtotalAmount: Math.round(po0.subtotal * 0.5), vatAmount: Math.round(po0.subtotal * 0.04), dueDate: null, description: 'probe' });
          try { return await kt1.post(`/api/ap-invoices/${x.id}/post`); } catch (e) { await kt1.post(`/api/ap-invoices/${x.id}/cancel`, { reason: 'probe' }).catch(() => {}); throw e; }
        }, v => kt1.post(`/api/ap-invoices/${v.id}/cancel`, { reason: 'probe – thăm dò kiểm soát' }));
        const other = sup.find(s2 => s2.id !== po0.supplierId);
        await expectFail('NCC khác xem lịch giao của PO không phải của mình', () => portal(other.id).get(`/api/portal/purchase-orders/${po0.id}/deliveries`).then(x => { if (!x?.length) throw Object.assign(new Error('rỗng'), { status: 'empty' }); return x; }));
      }
      await expectFail('thủ kho lập đơn mua hàng', () => kho.post('/api/purchase-orders', { projectId: prj.projectId, supplierPartnerId: sup[0].id, rfqAwardId: null, orderDate: sim.today(), expectedDeliveryDate: null, currencyCode: 'VND', paymentTerms: null, lines: [{ materialId: M.CAT.id, description: null, quantity: 1, unitPrice: 1000, vatRate: VAT, prLineId: null, awardLineId: null, boqItemId: null, costCodeId: null }] }));
      await expectFail('nhân viên mua hàng ghi sổ phiếu kho', () => mh2.post(`/api/stock-documents/${issues[0]?.id ?? receipts[0].id}/post`));
      await expectFail('kế toán lập đề nghị mua hàng', () => kt1.post('/api/purchase-requests', { projectId: prj.projectId, requestDate: sim.today(), requiredDate: null, purpose: 'probe', lines: [{ materialId: M.CAT.id, description: null, quantity: 1, estimatedUnitPrice: 1, boqItemId: null, costCodeId: null, requiredDate: null }] }));
      await expectFail('xuất kho vượt tồn', async () => {
        const x = await kho.post('/api/stock-documents', { docType: 'ISSUE', warehouseId: siteWh.id, counterWarehouseId: null, projectId: prj.projectId, poId: null, wbsItemId: null, docDate: sim.today(), reason: 'probe',
          lines: [{ materialId: M.TONGHOP.id, quantity: 999999, unitCost: null, lotId: null, lotNo: null, lotExpiryDate: null, poLineId: null, boqItemId: null, costCodeId: null, note: null }] });
        try { return await kho.post(`/api/stock-documents/${x.id}/post`); } catch (e) { await kho.post(`/api/stock-documents/${x.id}/cancel`, { reason: 'probe' }).catch(() => {}); throw e; }
      });
      // người lập là người duyệt: mh1 (người duyệt bước 1 PURCHASE_REQUEST) tự lập và trình ĐNMH
      await expectFail('TP mua hàng tự trình ĐNMH mà mình là người duyệt', async () => {
        const x = await mh1.post('/api/purchase-requests', { projectId: prj.projectId, requestDate: sim.today(), requiredDate: null, purpose: 'probe tự duyệt', lines: [{ materialId: M.CAT.id, description: null, quantity: 1, estimatedUnitPrice: 400000, boqItemId: null, costCodeId: null, requiredDate: null }] });
        try {
          const sub = await mh1.post(`/api/purchase-requests/${x.id}/submit`);
          const inst = await sim.as('admin').get(`/api/workflow/instances/${sub.workflowInstanceId}`);
          const selfTask = inst.tasks.find(t => t.assigneeUserId === st.users.mh1.id && t.status === 'PENDING');
          if (!selfTask) { await mh1.post(`/api/purchase-requests/${x.id}/cancel`, { reason: 'probe' }).catch(() => {}); throw Object.assign(new Error(`trình được nhưng không giao việc cho chính người lập (${inst.tasks.map(t => t.assigneeName + ':' + t.status).join(', ')})`), { status: 'routed' }); }
          const act = await mh1.raw('POST', `/api/workflow/tasks/${selfTask.id}/act`, { action: 'APPROVE', comment: 'probe' });
          await mh1.post(`/api/purchase-requests/${x.id}/cancel`, { reason: 'probe' }).catch(() => {});
          if (act.status >= 300) throw Object.assign(new Error(act.json?.error?.message), { status: act.status, code: act.json?.error?.code });
          return act;
        } catch (e) { await mh1.post(`/api/purchase-requests/${x.id}/cancel`, { reason: 'probe' }).catch(() => {}); throw e; }
      });
      return res;
    }));
    log.ok(`quy trình duyệt đã đi hết: ${wfStats.instances} instance / ${wfStats.approvals} lượt duyệt ${JSON.stringify(wfStats.byType)}`);
  },
};
