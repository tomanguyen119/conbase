/*
 * Phase 05 – Thầu phụ: gói thầu phụ → mời thầu phụ (RFQ SUBCONTRACT) → báo giá qua cổng thầu phụ → mở niêm phong, so sánh, chấm điểm →
 * đề xuất chọn thầu (QUOTE_AWARD) → hợp đồng thầu phụ từ kết quả chọn thầu (CONTRACT – sơ đồ duyệt song song) → bảo lãnh nhận của thầu phụ
 * (thực hiện HĐ + tạm ứng) → đề nghị tạm ứng (công nợ phải trả ADVANCE) → phát sinh (VARIATION, duyệt xong tự sinh phụ lục HĐ).
 *
 * ĐỌC : state.projectPlan[code] (pm) hoặc state.projects[code].dev (fixture), state.projects[code].{projectId, packagesPlan[kind=SUBCONTRACT]},
 *        state.partners.subcontractors, state.users, state.workflows
 * GHI : state.projects[code].subcontracts = [{packageCode, packageName, workPackageId, workPackageCode, rfqId, rfqNo, awardId, contractId, contractNo,
 *        subcontractorId, subcontractorName, originalValue, value (giá trị hiện hành sau phát sinh), vatRate, advancePercent, retentionPercent,
 *        advancePayableId, advanceAmount, guarantees:[{id,type,amount}], variations:[{id, no, type, amount, appendixId}], bidders:[partnerId]}]
 *        state.projects[code].subWork[packageCode] = tiến độ nội bộ (để chạy lại không tạo trùng)
 *        state.subPortal = {[partnerId]: {userName, password, userId, taxCode}} – tài khoản cổng thầu phụ (dùng chung mọi dự án)
 *        state.customRoles.HT_THAUPHU = {id, permissions, users} – vai trò bổ sung (xem phát hiện trong sim/out/bugs-thauphu.md)
 *
 * CHO PHASE 07 (nghiệm thu / thanh toán thầu phụ) – không có API nghiệm thu riêng của phân hệ thầu phụ; dùng chung:
 *   POST /api/acceptances {acceptanceType:'SUBCONTRACTOR', projectId, contractId:<subcontracts[].contractId>, wbsItemId:null, periodFrom, periodTo,
 *        acceptanceDate, lines:[{boqItemId, quantity, note}]} → /{id}/submit (quy trình ACCEPTANCE)
 *   POST /api/payment-claims {contractId, claimDate, acceptanceIds, advanceRecovery, deductions} → /{id}/submit (PAYMENT_CLAIM) – thu hồi tạm ứng
 *        theo advanceAmount; công nợ tạm ứng: subcontracts[].advancePayableId (fin.Payable loại ADVANCE, chưa chi – phase 08 lập kế hoạch chi/lệnh chi).
 *   Quyết toán HĐ thầu phụ: GET/POST /api/contracts/{id}/settlement.
 *   LƯU Ý (lỗi sản phẩm, bugs-thauphu.md #1): phát sinh ADDITION ở gói đầu dự án lớn có một hạng mục MỚI (không BOQ) → giá trị đó nằm trong
 *   currentValue nhưng không có dòng HĐ nên không nghiệm thu được; nghiệm thu/quyết toán chỉ đạt Σ dòng HĐ (contract.lines[].amount).
 *
 * Người làm: GĐ dự án (pm) lập gói; mh2 mời thầu/đề xuất chọn; mh1 mở niêm phong (tách quyền); quy trình QUOTE_AWARD mh1 → (≥2 tỷ) gd;
 *   qs2 lập HĐ thầu phụ + bảo lãnh (người trình ≠ gdda1 là người duyệt bước 1); CONTRACT: gdda1 → {ktt | pgd} → (≥20 tỷ) gd;
 *   kt1 lập đề nghị tạm ứng; qs3 lập phát sinh, VARIATION: gdda1 → qs1 → (≥2 tỷ) gd.
 * DỮ LIỆU MÔ PHỎNG: đơn giá báo giá = đơn giá BOQ × hệ số giả lập. Thuế GTGT: hệ thống không có danh mục thuế suất → dùng VAT_RATE dưới đây.
 */
const fs = require('fs');
const path = require('path');
const sim = require('../lib.cjs');

const VAT_RATE = 8;              // không có danh mục thuế suất GTGT trong hệ thống (xem bugs-thauphu.md) – giảm thuế 2026, mô phỏng
const ADVANCE_PCT = 10, RETENTION_PCT = 5, WARRANTY_MONTHS = 12;
const ROLE_CODE = 'HT_THAUPHU';
const ROLE_PERMS = ['sub.package.view', 'sub.package.manage', 'ctr.contract.view', 'ctr.contract.manage'];
const ROLE_USERS = ['gdda1', 'gdda2', 'mh1', 'mh2', 'qs2', 'qs3'];
const BANKS = ['Ngân hàng TMCP Ngoại thương – CN Bình Dương (mô phỏng)', 'Ngân hàng TMCP Đầu tư và Phát triển – CN Sóng Thần (mô phỏng)',
  'Ngân hàng TMCP Công thương – CN KCN Việt Nam Singapore (mô phỏng)'];
const FACTORS = [0.88, 0.92, 0.95, 0.90, 0.86, 0.93]; // hệ số giá theo thầu phụ (mô phỏng)
const BUG_FILE = path.join(process.env.SIM_OUT ? path.resolve(process.env.SIM_OUT) : path.join(__dirname, '..', 'out'), 'bugs-thauphu.md');

const isoIn = days => new Date(Date.now() + days * 86400e3).toISOString();
const r100 = n => Math.round(n / 100) * 100;

// ------------------------------------------------------------------ thiết lập dùng chung (một lần, khóa liên tiến trình)
let sharedOnce = null;
async function withFileLock(name, fn) {
  const lock = path.join(process.env.SIM_OUT ? path.resolve(process.env.SIM_OUT) : path.join(__dirname, '..', 'out'), `.${name}.lock`);
  for (let i = 0; ; i++) {
    try { fs.mkdirSync(lock); break; } catch { if (i > 2400) throw new Error(`khóa ${name} quá lâu`); await sim.sleep(250); }
  }
  try { return await fn(); } finally { fs.rmdirSync(lock); }
}

/** Client cổng thầu phụ (tài khoản loại SUBCONTRACTOR). */
const portalClients = new Map();
function portal(partnerId) {
  if (portalClients.has(partnerId)) return portalClients.get(partnerId);
  let token = null;
  const acc = () => sim.state().subPortal[partnerId];
  const login = async () => {
    const r = await sim.raw('POST', '/api/auth/login', { body: { tenantCode: sim.TENANT, userName: acc().userName, password: acc().password } });
    if (r.status !== 200) throw new sim.SimError(r.status, r.json?.error?.code, r.json?.error?.message, 'POST', '/api/auth/login');
    token = r.json.data.accessToken;
  };
  const req = async (method, url, body) => {
    if (!token) await login();
    let r = await sim.raw(method, url, { token, body });
    if (r.status === 401) { await login(); r = await sim.raw(method, url, { token, body }); }
    if (r.status >= 300) throw new sim.SimError(r.status, r.json?.error?.code, r.json?.error?.message, method, url, body);
    return r.json?.data;
  };
  const c = { get: u => req('GET', u), post: (u, b) => req('POST', u, b ?? {}) };
  portalClients.set(partnerId, c);
  return c;
}

async function setupShared(log) {
  const st0 = sim.state();
  if (st0.customRoles?.[ROLE_CODE] && st0.partners.subcontractors.every(p => st0.subPortal?.[p.id])) return;
  await withFileLock('thauphu-setup', async () => {
    let st = sim.state();
    const admin = sim.as('admin');
    // 1) vai trò: không vai trò mẫu nào có sub.package.manage / ctr.contract.manage → thử trước để ghi nhận, rồi quản trị cấu hình vai trò bổ sung
    if (!st.customRoles?.[ROLE_CODE]) {
      const probe1 = await sim.as(st.projectPlan[0].pm).raw('POST', '/api/work-packages', { projectId: 0, packageName: 'probe', scopeOfWork: null, budgetAmount: null, plannedStart: null, plannedEnd: null, items: [] });
      const probe2 = await sim.as('qs1').raw('POST', '/api/contracts', { contractType: 'SUBCONTRACT', projectId: 0, partnerId: 0, contractName: 'probe', contractNo: null,
        signedDate: null, effectiveDate: null, expiryDate: null, currencyCode: 'VND', originalValue: 1, vatRate: VAT_RATE, advancePercent: 0, retentionPercent: 0,
        warrantyMonths: 0, pricingType: 'LUMP_SUM', boqId: null, rfqAwardId: null, workPackageId: null, tenderPackageId: null, ownerUserId: null, note: null, lines: [], paymentTerms: [] });
      log.ok(`kiểm tra quyền vai trò mẫu: GĐDA tạo gói thầu phụ → ${probe1.status}; QS tạo hợp đồng → ${probe2.status}`);
      let role = (await admin.get('/api/admin/roles')).find(r => r.roleCode === ROLE_CODE);
      role ??= await admin.post('/api/admin/roles', { roleCode: ROLE_CODE, roleName: 'Thầu phụ & hợp đồng (Hưng Thịnh mô phỏng)',
        description: 'Lập gói thầu phụ, hợp đồng thầu phụ, phát sinh, bảo lãnh (vai trò bổ sung – mô phỏng)', permissions: ROLE_PERMS });
      for (const k of ROLE_USERS) {
        const u = await admin.get(`/api/admin/users/${st.users[k].id}`);
        if (u.roles?.some(r => r.roleId === role.id)) continue;
        await admin.post(`/api/admin/users/${st.users[k].id}/roles`, { roleId: role.id, scopeType: 'COMPANY', companyId: st.company.id, branchId: null,
          departmentId: null, projectId: null, validFrom: null, validTo: null });
      }
      await sim.updateState(s => { s.customRoles ??= {}; s.customRoles[ROLE_CODE] = { id: role.id, permissions: ROLE_PERMS, users: ROLE_USERS,
        probe: { workPackageCreateByPm: probe1.status, contractCreateByQs: probe2.status } }; });
      log.ok(`vai trò bổ sung ${ROLE_CODE} #${role.id} cho ${ROLE_USERS.join(', ')}`);
    }
    // 2) hồ sơ thầu phụ: mh2 bổ sung MST + e-mail, thầu phụ đăng ký trên cổng, Phó TGĐ duyệt hồ sơ + tạo tài khoản cổng
    st = sim.state();
    const mh2 = sim.as('mh2'), pgd = sim.as('pgd');
    for (const sp of st.partners.subcontractors) {
      if (sim.state().subPortal?.[sp.id]) continue;
      const taxCode = '03' + String(sp.id).padStart(8, '0').slice(-8);
      const email = `tp${sp.id}@thauphu-sim.${sim.MAIL_TLD}`;
      let p = await mh2.get(`/api/partners/${sp.id}`);
      if (!p.taxCode || !p.email) {
        p = await mh2.put(`/api/partners/${sp.id}`, { partnerCode: p.partnerCode, partnerName: p.partnerName, shortName: p.shortName ?? null, partnerType: p.partnerType,
          taxCode: p.taxCode ?? taxCode, address: p.address ?? 'Bình Dương (mô phỏng)', countryId: p.countryId ?? null, phone: p.phone ?? '0274000' + String(sp.id).slice(-4),
          email: p.email ?? email, website: p.website ?? null, legalRepresentative: p.legalRepresentative ?? 'Giám đốc (mô phỏng)', isCustomer: p.isCustomer, isInvestor: p.isInvestor,
          isSupplier: p.isSupplier, isSubcontractor: p.isSubcontractor, isCompetitor: p.isCompetitor, note: p.note ?? null, status: p.status, rowVersion: p.rowVersion });
      }
      const reg = await sim.raw('POST', '/api/public/vendor-registrations', { body: { tenantCode: sim.TENANT, companyName: p.partnerName, taxCode: p.taxCode, email: p.email,
        phone: p.phone ?? '0274000000', address: p.address ?? null, vendorType: 'SUBCONTRACTOR', description: 'Đăng ký thầu phụ (mô phỏng)' } });
      if (reg.status !== 201 && reg.status !== 200) throw new sim.SimError(reg.status, reg.json?.error?.code, reg.json?.error?.message, 'POST', '/api/public/vendor-registrations');
      const regs = (await pgd.get(`/api/vendors/registrations?search=${p.taxCode}&pageSize=20`)).items.filter(x => x.status === 'SUBMITTED');
      if (!regs.length) throw new Error(`không thấy hồ sơ đăng ký của ${p.partnerName}`);
      const userName = `ht.tp${sp.id}`;
      const ok = await pgd.post(`/api/vendors/registrations/${regs[0].id}/approve`, { createPortalUser: true, userName, fullName: `Đại diện ${p.partnerName}` });
      if (ok.partnerId !== sp.id) throw new Error(`hồ sơ ${p.taxCode} gắn vào đối tác #${ok.partnerId}, mong đợi #${sp.id}`);
      const password = sim.secret('subPortal');
      const t = await sim.raw('POST', '/api/auth/login', { body: { tenantCode: sim.TENANT, userName: ok.portalUserName, password: ok.temporaryPassword } });
      const ch = await sim.raw('POST', '/api/auth/change-password', { token: t.json?.data?.accessToken, body: { currentPassword: ok.temporaryPassword, newPassword: password } });
      if (ch.status !== 200) throw new Error(`đổi mật khẩu cổng ${userName}: ${ch.status}`);
      await sim.updateState(s => { s.subPortal ??= {}; s.subPortal[sp.id] = { userName: ok.portalUserName, password, userId: ok.portalUserId, taxCode: p.taxCode, name: p.partnerName }; });
      log.ok(`thầu phụ ${p.partnerName}: MST ${p.taxCode}, hồ sơ được duyệt, tài khoản cổng ${ok.portalUserName}`);
    }
  });
}

// ------------------------------------------------------------------ phase
module.exports = {
  key: '05-thauphu',
  needs: ['04-dutoan-thicong'],
  async run(code, log) {
    let st = sim.state();
    const prj = st.projects[code];
    const plan = st.projectPlan.find(p => p.code === code) ?? prj.dev;
    if (!prj?.projectId || !prj.packagesPlan) throw new Error(`${code}: thiếu projectId/packagesPlan (phase 04)`);
    const subPlans = prj.packagesPlan.filter(p => p.kind === 'SUBCONTRACT');
    if (!subPlans.length) { log.ok('không có gói SUBCONTRACT'); return; }
    sharedOnce ??= setupShared(log);
    await sim.step(log, 'thiết lập dùng chung: vai trò thầu phụ, hồ sơ + tài khoản cổng thầu phụ', () => sharedOnce, { required: true });
    st = sim.state();
    const projectValue = prj.mainContract?.value ?? plan.value;
    const large = projectValue >= 200e9;
    const pmKey = plan.pm;
    const pm = sim.as(pmKey), mh2 = sim.as('mh2'), mh1 = sim.as('mh1'), pgd = sim.as('pgd'), qs2 = sim.as('qs2'), qs3 = sim.as('qs3'), kt1 = sim.as('kt1');
    const subs = st.partners.subcontractors;
    const project = await pm.get(`/api/projects/${prj.projectId}`);
    const work = () => sim.state().projects[code].subWork ?? {};
    const saveWork = (pc, patch) => sim.updateState(s => { s.projects[code].subWork ??= {}; s.projects[code].subWork[pc] = { ...(s.projects[code].subWork[pc] ?? {}), ...patch }; });
    const saveSub = rec => sim.updateState(s => {
      const arr = (s.projects[code].subcontracts ??= []);
      const i = arr.findIndex(x => x.packageCode === rec.packageCode);
      if (i >= 0) arr[i] = { ...arr[i], ...rec }; else arr.push(rec);
    });

    // gói đầu tiên có điều chỉnh: dự án lớn → phát sinh tăng (gói 1) + giảm (gói 2)
    for (const [idx, pk] of subPlans.entries()) {
      const tag = `[${pk.code}]`;
      const done = (sim.state().projects[code].subcontracts ?? []).find(x => x.packageCode === pk.code);
      if (done?.contractId && done.complete) { log.ok(`${tag} đã có HĐ thầu phụ ${done.contractNo} – bỏ qua`); continue; }
      try {
        await runPackage(idx, pk, tag);
      } catch (e) {
        log.fail(`${tag} gói thầu phụ dừng`, e);
      }
    }
    const out = sim.state().projects[code].subcontracts ?? [];
    const complete = out.filter(x => x.complete).length;
    log.ok(`tổng: ${complete}/${subPlans.length} gói có HĐ thầu phụ hiệu lực; giá trị ${out.reduce((s, x) => s + (x.value ?? 0), 0).toLocaleString('vi-VN')} đ`);
    if (complete < subPlans.length) throw new Error(`${subPlans.length - complete} gói chưa xong`);

    async function runPackage(idx, pk, tag) {
      // ---- 1. gói thầu phụ (GĐ dự án)
      let w = work()[pk.code] ?? {};
      if (!w.workPackageId) {
        const src = await pm.get(`/api/work-packages/sources?projectId=${prj.projectId}`);
        const items = pk.boqItemIds.map(id => {
          const b = src.boqItems.find(x => x.id === id);
          if (!b) throw new Error(`${tag} hạng mục BOQ #${id} không có trong nguồn đóng gói (BOQ chưa duyệt?)`);
          if (b.remaining <= 0) throw new Error(`${tag} hạng mục ${b.itemNo} đã được đóng gói hết`);
          return { boqItemId: id, quantity: b.remaining, note: null };
        });
        const wp = await sim.step(log, `${tag} GĐDA lập gói thầu phụ "${pk.name}" (${items.length} hạng mục)`, () => pm.post('/api/work-packages', {
          projectId: prj.projectId, packageName: `Gói thầu phụ ${pk.name}`, scopeOfWork: `Thi công ${pk.name} theo hồ sơ thiết kế và BOQ thi công (mô phỏng)`,
          budgetAmount: null, plannedStart: sim.today(15 + idx * 10), plannedEnd: sim.today(15 + idx * 10 + (large ? 300 : 150)), items }), { required: true });
        if (Math.abs(wp.budgetAmount - pk.value) > 1) log.fail(`${tag} ngân sách gói ${wp.budgetAmount} ≠ giá trị packagesPlan ${pk.value}`, 'lệch số liệu');
        await saveWork(pk.code, { workPackageId: wp.id, workPackageCode: wp.packageCode, budget: wp.budgetAmount });
        w = work()[pk.code];
      }
      // ---- 2. RFQ thầu phụ từ gói + mời ≥2 thầu phụ (mua hàng)
      const invited = [0, 1, 2].map(k => subs[(idx + k) % subs.length].id);
      const decliner = large && idx % 3 === 0 ? subs[(idx + 3) % subs.length].id : null; // một thầu phụ từ chối tham gia
      if (!w.rfqId) {
        const rfq = await sim.step(log, `${tag} mh2 tạo yêu cầu báo giá thầu phụ từ gói`, () => mh2.post(`/api/work-packages/${w.workPackageId}/rfq`, {
          title: null, deadlineAt: isoIn(5), currencyCode: 'VND', deliveryLocation: `Công trường ${project.projectName}`,
          terms: 'Đơn giá cố định, bao gồm nhân công, máy, vật tư phụ; tạm ứng 10%, giữ lại bảo hành 5% (mô phỏng)' }), { required: true });
        await saveWork(pk.code, { rfqId: rfq.id, rfqNo: rfq.rfqNo });
        w = work()[pk.code];
      }
      let rfq = await mh2.get(`/api/rfqs/${w.rfqId}`);
      if (rfq.status === 'DRAFT') {
        const ids = [...invited, ...(decliner ? [decliner] : [])].filter(id => !rfq.invitations.some(i => i.partnerId === id));
        if (ids.length) await sim.step(log, `${tag} mời ${ids.length} thầu phụ`, () => mh2.post(`/api/rfqs/${w.rfqId}/invitations`, { partnerIds: ids }), { required: true });
        rfq = await sim.step(log, `${tag} phát hành ${rfq.rfqNo}`, () => mh2.post(`/api/rfqs/${w.rfqId}/issue`), { required: true });
      }
      // ---- 3. báo giá qua cổng thầu phụ
      if (rfq.status === 'OPEN') {
        for (const inv of rfq.invitations) {
          if (inv.status === 'SUBMITTED' || inv.status === 'DECLINED') continue;
          const pc = portal(inv.partnerId);
          const pr = await pc.get(`/api/portal/rfqs/${w.rfqId}`);
          if (inv.partnerId === decliner) {
            await sim.step(log, `${tag} ${inv.partnerName} từ chối tham gia (cổng)`, () => pc.post(`/api/portal/rfqs/${w.rfqId}/decline`), { required: true });
            continue;
          }
          const src = await pm.get(`/api/work-packages/${w.workPackageId}`);
          const f = FACTORS[subs.findIndex(s => s.id === inv.partnerId) % FACTORS.length] + ((idx * 7 + inv.partnerId) % 5) / 100 - 0.02;
          const lines = pr.lines.map(l => {
            const it = src.items.find(x => x.boqItemId === l.boqItemId) ?? src.items.find(x => x.description === l.description);
            return { rfqLineId: l.id, unitPrice: r100((it?.unitPrice ?? 0) * f), vatRate: VAT_RATE, brandOffered: null, origin: 'Việt Nam', deliveryDays: null, note: null };
          });
          await sim.step(log, `${tag} ${inv.partnerName} nộp báo giá (hệ số ${f.toFixed(2)})`, () => pc.post(`/api/portal/rfqs/${w.rfqId}/quotations`, {
            validUntil: sim.today(120), deliveryDays: large ? 300 : 150, paymentTerms: 'Tạm ứng 10%, thanh toán theo khối lượng nghiệm thu hằng tháng',
            warrantyMonths: WARRANTY_MONTHS, shippingCost: 0, otherCost: 0,
            // chiết khấu thương mại cấp báo giá (mô phỏng): thầu phụ thứ nhất giảm 1% giá trị chào trước thuế → HĐ phải có dòng điều chỉnh (V098)
            discountAmount: subs.findIndex(s => s.id === inv.partnerId) === 0 ? Math.round(lines.reduce((a, l) => a + l.unitPrice * (pr.lines.find(x => x.id === l.rfqLineId)?.quantity ?? 0), 0) * 0.01) : 0,
            note: 'Báo giá thầu phụ (mô phỏng)', lines }), { required: true });
        }
        // ---- 4. đóng nhận báo giá (mh2), mở niêm phong (pgd – tách quyền)
        await sim.step(log, `${tag} mh2 đóng nhận báo giá (mọi thầu phụ đã phản hồi)`, () => mh2.post(`/api/rfqs/${w.rfqId}/close`), { required: true });
        rfq = await mh2.get(`/api/rfqs/${w.rfqId}`);
      }
      if (rfq.status === 'CLOSED') {
        // pur.rfq.open thuộc Ban lãnh đạo (vai trò PROCUREMENT không có) và người mở phải khác người lập YCBG (RFQ_OPEN_SAME_USER)
        rfq = await sim.step(log, `${tag} pgd mở niêm phong (Ban lãnh đạo, khác người lập YCBG)`, () => pgd.post(`/api/rfqs/${w.rfqId}/open`), { required: true });
      }
      // ---- 5. so sánh + chấm điểm + đề xuất chọn thầu
      if (rfq.status === 'OPENED' && !rfq.awards.some(a => ['PENDING_APPROVAL', 'APPROVED'].includes(a.status))) {
        let cmp = await mh2.get(`/api/rfqs/${w.rfqId}/comparison`);
        if (cmp.suppliers.length < 2) throw new Error(`${tag} chỉ có ${cmp.suppliers.length} báo giá`);
        for (const [k, s] of cmp.suppliers.entries()) {
          if (s.evaluations > 0) continue;
          cmp = await sim.step(log, `${tag} chấm điểm ${s.partnerName}`, () => mh2.post(`/api/rfqs/${w.rfqId}/evaluations`, { quotationId: s.quotationId,
            capabilityScore: 80 - k * 3, experienceScore: 78 + k * 2, scheduleScore: 85 - k * 2, qualityScore: 82, historyScore: 75, note: 'Hội đồng chấm thầu phụ (mô phỏng)' })) ?? cmp;
        }
        const sorted = [...cmp.suppliers].sort((a, b) => (a.rank ?? 99) - (b.rank ?? 99) || a.totalAmount - b.totalAmount);
        const win = sorted[0];
        const lowest = [...cmp.suppliers].sort((a, b) => a.totalAmount - b.totalAmount)[0];
        // kiểm số: tổng báo giá = Σ KL × đơn giá + VAT
        const sub = cmp.lines.reduce((s, l) => s + (l.cells.find(c => c.quotationId === win.quotationId)?.amount ?? 0), 0);
        if (Math.abs(sub - win.subtotalAmount) > 1) log.fail(`${tag} so sánh: tổng dòng ${sub} ≠ subtotal ${win.subtotalAmount}`, 'lệch số liệu');
        // tổng = subtotal + VAT + vận chuyển + chi phí khác − chiết khấu cấp báo giá (các khoản cấp báo giá → dòng điều chỉnh HĐ, V098)
        const expTotal = win.subtotalAmount + win.vatAmount + win.shippingCost + win.otherCost - win.discountAmount;
        if (Math.abs(win.subtotalAmount * VAT_RATE / 100 - win.vatAmount) > 5) log.fail(`${tag} VAT ${win.vatAmount} ≠ ${win.subtotalAmount}×${VAT_RATE}%`, 'lệch số liệu');
        if (Math.abs(expTotal - win.totalAmount) > 5) log.fail(`${tag} tổng ${win.totalAmount} ≠ ${win.subtotalAmount} + VAT ${win.vatAmount} + VC ${win.shippingCost} + khác ${win.otherCost} − CK ${win.discountAmount}`, 'lệch số liệu');
        log.ok(`${tag} so sánh ${cmp.suppliers.length} báo giá: chọn ${win.partnerName} ${win.totalAmount.toLocaleString('vi-VN')} đ (hạng ${win.rank ?? '-'}, điểm ${win.averageScore ?? '-'}; thấp nhất ${lowest.partnerName})`);
        rfq = await sim.step(log, `${tag} mh2 đề xuất chọn ${win.partnerName}`, () => mh2.post(`/api/rfqs/${w.rfqId}/award`, { quotationId: win.quotationId,
          reason: win.quotationId === lowest.quotationId ? 'Giá thấp nhất, đạt yêu cầu kỹ thuật (mô phỏng)' : 'Điểm tổng hợp cao nhất (giá + năng lực) (mô phỏng)' }), { required: true });
      }
      const award = rfq.awards.find(a => ['PENDING_APPROVAL', 'APPROVED'].includes(a.status));
      if (!award) throw new Error(`${tag} không có đề xuất chọn thầu`);
      if (award.status === 'PENDING_APPROVAL') {
        const inst = await sim.step(log, `${tag} duyệt chọn thầu QUOTE_AWARD (${award.awardedAmount >= 2e9 ? 'mh1 → TGĐ' : 'mh1'})`, () => sim.approveAll(award.workflowInstanceId), { required: true });
        if (inst.status !== 'APPROVED') throw new Error(`${tag} QUOTE_AWARD kết thúc ${inst.status}`);
      }
      await saveWork(pk.code, { awardId: award.id, subcontractorId: award.partnerId, bidders: rfq.invitations.map(i => i.partnerId) });
      w = work()[pk.code];
      const wpAfterAward = await pm.get(`/api/work-packages/${w.workPackageId}`);
      if (!['AWARDED', 'CONTRACTED'].includes(wpAfterAward.status)) log.fail(`${tag} gói sau chọn thầu ở trạng thái ${wpAfterAward.status}, mong đợi AWARDED`, 'trạng thái');

      // ---- 6. hợp đồng thầu phụ từ kết quả chọn thầu (QS) + điều khoản tạm ứng/giữ lại/bảo hành
      if (!w.contractId) {
        const c = await sim.step(log, `${tag} qs2 lập HĐ thầu phụ từ kết quả chọn thầu`, () => qs2.post(`/api/contracts/from-award/${w.awardId}`, {
          contractName: `Hợp đồng thầu phụ ${pk.name} – ${project.projectName}`, contractNo: null, signedDate: sim.today(), effectiveDate: sim.today(),
          expiryDate: project.plannedEndDate ?? sim.today(600) }), { required: true });
        await saveWork(pk.code, { contractId: c.id, contractNo: c.contractNo });
        w = work()[pk.code];
      }
      let c = await qs2.get(`/api/contracts/${w.contractId}`);
      if (c.status === 'DRAFT') {
        if (c.advancePercent !== ADVANCE_PCT) {
          c = await sim.step(log, `${tag} cập nhật điều khoản: tạm ứng ${ADVANCE_PCT}%, giữ lại ${RETENTION_PCT}%, bảo hành ${WARRANTY_MONTHS} tháng`, () => qs2.put(`/api/contracts/${c.id}`, {
            contractType: c.contractType, projectId: c.projectId, partnerId: c.partnerId, contractName: c.contractName, contractNo: c.contractNo, signedDate: c.signedDate,
            effectiveDate: c.effectiveDate, expiryDate: c.expiryDate, currencyCode: c.currencyCode, originalValue: c.originalValue, vatRate: c.vatRate,
            advancePercent: ADVANCE_PCT, retentionPercent: RETENTION_PCT, warrantyMonths: WARRANTY_MONTHS, pricingType: c.pricingType, boqId: c.boqId,
            rfqAwardId: c.rfqAwardId, workPackageId: c.workPackageId, tenderPackageId: null, ownerUserId: st.users[pmKey].id,
            note: 'HĐ thầu phụ theo đơn giá cố định (mô phỏng)', lines: c.lines.map(l => ({ boqItemId: l.boqItemId, quantity: l.contractQuantity, unitPrice: l.unitPrice })),
            paymentTerms: [
              { description: 'Tạm ứng sau khi nhận bảo lãnh tạm ứng', termType: 'ADVANCE', percent: ADVANCE_PCT, amount: null, dueDays: 7, plannedDate: null },
              { description: 'Thanh toán theo khối lượng nghiệm thu hằng tháng (thu hồi tạm ứng)', termType: 'PROGRESS', percent: 100 - ADVANCE_PCT - RETENTION_PCT, amount: null, dueDays: 30, plannedDate: null },
              { description: 'Hoàn trả giữ lại bảo hành', termType: 'RETENTION_RELEASE', percent: RETENTION_PCT, amount: null, dueDays: 30, plannedDate: null },
            ], rowVersion: c.rowVersion }), { required: true });
        }
        if (c.pricingType !== 'UNIT_PRICE' || c.workPackageId !== w.workPackageId || c.contractType !== 'SUBCONTRACT')
          log.fail(`${tag} HĐ từ chọn thầu: ${c.contractType}/${c.pricingType}/gói ${c.workPackageId}`, 'mong đợi SUBCONTRACT/UNIT_PRICE gắn gói');
        // ---- 7. bảo lãnh nhận của thầu phụ (thực hiện HĐ + tạm ứng) trước khi trình ký
        const bank = BANKS[(idx + c.partnerId) % BANKS.length];
        if (!c.guarantees.some(g => g.guaranteeType === 'PERFORMANCE'))
          c = await sim.step(log, `${tag} nhận bảo lãnh thực hiện HĐ 10%`, () => qs2.post(`/api/contracts/${c.id}/guarantees`, { guaranteeType: 'PERFORMANCE', issuingBank: bank,
            guaranteeNo: `BLTH-${c.contractNo}`, amount: sim.vnd(c.originalValue * 0.1), issueDate: sim.today(), expiryDate: c.expiryDate ?? sim.today(600) })) ?? c;
        if (!c.guarantees.some(g => g.guaranteeType === 'ADVANCE'))
          c = await sim.step(log, `${tag} nhận bảo lãnh tạm ứng ${ADVANCE_PCT}%`, () => qs2.post(`/api/contracts/${c.id}/guarantees`, { guaranteeType: 'ADVANCE', issuingBank: bank,
            guaranteeNo: `BLTU-${c.contractNo}`, amount: sim.vnd(c.originalValue * ADVANCE_PCT / 100), issueDate: sim.today(), expiryDate: sim.today(240) })) ?? c;
        c = await sim.step(log, `${tag} qs2 trình duyệt HĐ ${c.contractNo} (${c.originalValue.toLocaleString('vi-VN')} đ)`, () => qs2.post(`/api/contracts/${c.id}/submit`), { required: true });
      }
      // dự án lớn, gói thứ 3: Kế toán trưởng trả lại một lần (thiếu hồ sơ) → QS bổ sung, trình lại → duyệt hết
      const wantReturn = large && idx === 2 && !w.returnedOnce;
      for (let round = 0; c.status === 'PENDING_APPROVAL' && round < 2; round++) {
        let parallelOk = null, returned = false;
        const inst = await sim.step(log, `${tag} duyệt HĐ: GĐDA → song song {KTT | PTGĐ}${c.originalValue >= 20e9 ? ' → TGĐ' : ''}${wantReturn && round === 0 ? ' (KTT trả lại)' : ''}`,
          () => sim.approveAll(c.workflowInstanceId, {
            act: async ({ task, key }) => {
              if (key === 'ktt' || key === 'pgd') { // hai nhánh song song phải cùng chờ
                const cur = await sim.as('admin').get(`/api/workflow/instances/${c.workflowInstanceId}`);
                const open = cur.tasks.filter(t => t.status === 'PENDING' && !t.isSuperseded).map(t => sim.keyOfUserId(t.assigneeUserId));
                if (parallelOk === null) parallelOk = open.includes('ktt') && open.includes('pgd');
              }
              if (wantReturn && round === 0 && key === 'ktt') { returned = true; return { action: 'RETURN', comment: 'Thiếu bảng tiến độ thanh toán chi tiết – bổ sung (mô phỏng)' }; }
              return { action: 'APPROVE', comment: 'Đồng ý ký HĐ thầu phụ (mô phỏng)' };
            } }), { required: true });
        if (parallelOk === false) log.fail(`${tag} sơ đồ song song: KTT và PTGĐ không cùng chờ duyệt`, 'quy trình');
        if (returned) {
          c = await qs2.get(`/api/contracts/${c.id}`);
          const other = inst.tasks.filter(t => sim.keyOfUserId(t.assigneeUserId) === 'pgd');
          log.ok(`${tag} HĐ bị trả lại: quy trình ${inst.status}, HĐ ${c.status}; nhánh PTGĐ: ${other.map(t => t.status + (t.isSuperseded ? '/superseded' : '')).join(',') || 'không có việc'}`);
          if (c.status !== 'DRAFT') throw new Error(`${tag} HĐ bị trả lại nhưng ở trạng thái ${c.status}`);
          if (other.some(t => t.status === 'PENDING' && !t.isSuperseded)) log.fail(`${tag} trả lại xong nhánh PTGĐ vẫn còn việc chờ`, 'quy trình kẹt');
          await saveWork(pk.code, { returnedOnce: true });
          c = await sim.step(log, `${tag} qs2 bổ sung ghi chú, trình lại HĐ`, async () => {
            const d = await qs2.get(`/api/contracts/${c.id}`);
            await qs2.put(`/api/contracts/${c.id}`, { contractType: d.contractType, projectId: d.projectId, partnerId: d.partnerId, contractName: d.contractName,
              contractNo: d.contractNo, signedDate: d.signedDate, effectiveDate: d.effectiveDate, expiryDate: d.expiryDate, currencyCode: d.currencyCode,
              originalValue: d.originalValue, vatRate: d.vatRate, advancePercent: d.advancePercent, retentionPercent: d.retentionPercent, warrantyMonths: d.warrantyMonths,
              pricingType: d.pricingType, boqId: d.boqId, rfqAwardId: d.rfqAwardId, workPackageId: d.workPackageId, tenderPackageId: null, ownerUserId: d.ownerUserId,
              note: `${d.note ?? ''} – Đã bổ sung bảng tiến độ thanh toán theo yêu cầu KTT (mô phỏng)`,
              lines: d.lines.map(l => ({ boqItemId: l.boqItemId, quantity: l.contractQuantity, unitPrice: l.unitPrice })),
              paymentTerms: d.paymentTerms.map(t => ({ description: t.description, termType: t.termType, percent: t.percent, amount: t.amount, dueDays: t.dueDays, plannedDate: t.plannedDate })),
              rowVersion: d.rowVersion });
            return qs2.post(`/api/contracts/${c.id}/submit`);
          }, { required: true });
          continue;
        }
        if (inst.status !== 'APPROVED') throw new Error(`${tag} CONTRACT kết thúc ${inst.status}`);
        const acted = inst.tasks.filter(t => t.status === 'APPROVED').map(t => t.assigneeName);
        log.ok(`${tag} HĐ duyệt xong qua ${acted.length} việc: ${acted.join(' → ')}${parallelOk ? ' (KTT ‖ PTGĐ song song)' : ''}`);
        c = await qs2.get(`/api/contracts/${c.id}`);
      }
      if (c.status !== 'ACTIVE') throw new Error(`${tag} HĐ ${c.contractNo} ở trạng thái ${c.status}`);
      if (Math.abs(c.ledgerCommitted - c.currentValue) > 1) log.fail(`${tag} sổ cam kết ${c.ledgerCommitted} ≠ giá trị HĐ ${c.currentValue}`, 'lệch số liệu');
      const wpAfter = await pm.get(`/api/work-packages/${w.workPackageId}`);
      if (wpAfter.status !== 'CONTRACTED' || wpAfter.contractId !== c.id) log.fail(`${tag} gói ${wpAfter.packageCode} trạng thái ${wpAfter.status} (HĐ ${wpAfter.contractId})`, 'mong đợi CONTRACTED');
      if (c.originalValue > wpAfter.budgetAmount) log.fail(`${tag} giá HĐ ${c.originalValue} vượt ngân sách gói ${wpAfter.budgetAmount}`, 'cảnh báo số liệu');

      // ---- 8. đề nghị tạm ứng cho thầu phụ (kế toán công nợ)
      if (!w.advancePayableId) {
        const adv = await sim.step(log, `${tag} kt1 lập đề nghị tạm ứng ${ADVANCE_PCT}%`, () => kt1.post(`/api/contracts/${c.id}/advance`, { amount: null, dueDate: sim.today(7),
          description: `Tạm ứng ${ADVANCE_PCT}% HĐ thầu phụ ${c.contractNo} (mô phỏng)` }));
        if (adv) {
          const expect = Math.round(c.currentValue * ADVANCE_PCT / 100);
          const amt = adv.amount ?? adv.originalAmount ?? adv.totalAmount;
          if (amt !== undefined && Math.abs(amt - expect) > 1) log.fail(`${tag} tạm ứng ${amt} ≠ ${expect}`, 'lệch số liệu');
          await saveWork(pk.code, { advancePayableId: adv.id, advanceAmount: amt ?? expect, advanceNo: adv.payableNo ?? adv.documentNo });
          w = work()[pk.code];
        }
      }

      // ---- 9. phát sinh (dự án lớn): gói 1 tăng khối lượng (hạng mục BOQ), gói 2 giảm → duyệt VARIATION → phụ lục HĐ
      const variations = w.variations ?? [];
      const wantVar = large && idx < 2 && !variations.length;
      if (wantVar) {
        const l0 = c.lines[0];
        const input = idx === 0
          ? { title: `Phát sinh tăng khối lượng ${pk.name} theo thiết kế điều chỉnh`, variationType: 'ADDITION', reason: 'Thiết kế điều chỉnh do CĐT yêu cầu (mô phỏng)', timeImpactDays: 20,
              // HĐ có BOQ: mọi dòng phát sinh phải gắn hạng mục BOQ đã duyệt của dự án (VARIATION_NEEDS_BOQ_ITEM) – tăng KL 2 hạng mục của HĐ
              lines: c.lines.slice(0, 2).map(l => ({ boqItemId: l.boqItemId, description: null, uomId: null, quantity: Math.round(l.contractQuantity * 0.1 * 1000) / 1000, unitPrice: l.unitPrice })) }
          : { title: `Phát sinh giảm khối lượng ${pk.name}`, variationType: 'OMISSION', reason: 'Tối ưu thiết kế, cắt giảm khối lượng (mô phỏng)', timeImpactDays: 0,
              lines: [{ boqItemId: l0.boqItemId, description: null, uomId: null, quantity: -Math.round(l0.contractQuantity * 0.05 * 1000) / 1000, unitPrice: l0.unitPrice }] };
        const v = await sim.step(log, `${tag} qs3 lập phát sinh ${input.variationType}`, () => qs3.post(`/api/contracts/${c.id}/variations`, input));
        if (v) {
          const vs = await sim.step(log, `${tag} trình phát sinh ${v.variationNo} (${v.proposedAmount.toLocaleString('vi-VN')} đ)`, () => qs3.post(`/api/variations/${v.id}/submit`));
          let inst = null;
          if (vs) inst = await sim.step(log, `${tag} duyệt VARIATION: GĐDA → TP dự toán${Math.abs(v.proposedAmount) >= 2e9 ? ' → TGĐ' : ''}`, () => sim.approveAll(vs.workflowInstanceId));
          const vd = await qs3.get(`/api/variations/${v.id}`);
          const before = c.currentValue;
          c = await qs2.get(`/api/contracts/${c.id}`);
          if (vd.status === 'APPROVED') {
            if (Math.abs(c.currentValue - (before + vd.proposedAmount)) > 1) log.fail(`${tag} giá trị HĐ sau phát sinh ${c.currentValue} ≠ ${before}+${vd.proposedAmount}`, 'lệch số liệu');
            if (Math.abs(c.ledgerCommitted - c.currentValue) > 1) log.fail(`${tag} sổ cam kết sau phát sinh ${c.ledgerCommitted} ≠ ${c.currentValue}`, 'lệch số liệu');
            const app = c.appendices.find(a => a.appendixNo && vd.appendixId === a.id);
            if (!app) log.fail(`${tag} phát sinh duyệt nhưng không thấy phụ lục HĐ`, 'thiếu phụ lục');
            else log.ok(`${tag} phụ lục ${app.appendixNo} (${app.appendixType}) ${app.valueChange.toLocaleString('vi-VN')} đ – HĐ còn ${c.currentValue.toLocaleString('vi-VN')} đ`);
          }
          variations.push({ id: v.id, no: v.variationNo, type: input.variationType, amount: vd.proposedAmount, status: vd.status, appendixId: vd.appendixId ?? null,
            workflowStatus: inst?.status ?? null });
          await saveWork(pk.code, { variations });
        }
      }

      // ---- kt2 phân chia chi phí HĐ thầu phụ theo hạng mục WBS × mã chi phí (trọng số = giá trị BOQ, cách chia FACTOR vì HĐ còn phát sinh): nghiệm thu / phát sinh / quyết toán không ghi
      //      WBS trên phiếu sẽ kế thừa bảng chia này (BAD-027) – không có thì chi phí thầu phụ nằm ngoài mọi ô ngân sách WBS × CBS
      await sim.step(log, `${tag} kt2 phân chia chi phí HĐ ${c.contractNo} theo hạng mục WBS (theo BOQ của HĐ)`, async () => {
        const kt2 = sim.as('kt2');
        const src = await kt2.get(`/api/projects/${prj.projectId}/cost-allocation/sources/CONTRACT/${c.id}`);
        if (src.source?.activeVersionNo) return;
        const cd = await qs2.get(`/api/contracts/${c.id}`);
        if (!cd.lines?.length || !cd.boqId) return; // HĐ trọn gói không dòng BOQ: để phân bổ sau
        const items = new Map(((await qs2.get(`/api/boqs/${cd.boqId}`)).items ?? []).map(i => [i.id, i]));
        const cells = new Map();
        for (const l of cd.lines) {
          const it = items.get(l.boqItemId);
          if (!it?.wbsItemId || !(l.amount > 0)) continue;
          const k = `${it.wbsItemId}|${it.costCodeId ?? ''}`;
          const cell = cells.get(k) ?? { wbsItemId: it.wbsItemId, costCodeId: it.costCodeId ?? null, basisValue: 0, note: `${it.wbsCode ?? ''} ${it.wbsName ?? ''} (theo BOQ)`.trim() };
          cell.basisValue += l.amount;
          cells.set(k, cell);
        }
        if (!cells.size) return;
        const lines = [...cells.values()].map(x => ({ ...x, basisValue: Math.round(x.basisValue) })).filter(x => x.basisValue > 0);
        const d = await kt2.post(`/api/projects/${prj.projectId}/cost-allocation`, { sourceType: 'CONTRACT', sourceId: c.id, method: 'FACTOR', lines,
          reason: 'Chia chi phí HĐ thầu phụ theo hạng mục WBS của BOQ (mô phỏng)', expectedVersionNo: null });
        log.ok(`${tag} bảng chia ${lines.length} ô WBS × CBS → phiên bản ${d.source?.activeVersionNo ?? '?'}`);
      });

      // ---- ghi đầu ra
      c = await qs2.get(`/api/contracts/${c.id}`);
      await saveSub({ packageCode: pk.code, packageName: pk.name, workPackageId: w.workPackageId, workPackageCode: w.workPackageCode, rfqId: w.rfqId, rfqNo: w.rfqNo,
        awardId: w.awardId, contractId: c.id, contractNo: c.contractNo, subcontractorId: c.partnerId, subcontractorName: c.partnerName, bidders: w.bidders,
        originalValue: c.originalValue, value: c.currentValue, vatRate: c.vatRate, advancePercent: c.advancePercent, retentionPercent: c.retentionPercent,
        advancePayableId: w.advancePayableId ?? null, advanceAmount: w.advanceAmount ?? null,
        guarantees: c.guarantees.map(g => ({ id: g.id, type: g.guaranteeType, amount: g.amount, expiryDate: g.expiryDate })),
        variations: (work()[pk.code].variations ?? []).map(v => ({ id: v.id, no: v.no, type: v.type, amount: v.amount, status: v.status, appendixId: v.appendixId })),
        complete: true });
      log.ok(`${tag} XONG: HĐ ${c.contractNo} – ${c.partnerName} – ${c.currentValue.toLocaleString('vi-VN')} đ`);
    }
  },
};
