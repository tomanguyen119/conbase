/*
 * Phase 04 – Dự toán thi công sau trúng thầu (agent "dutoan").
 * Người làm: qs2 lập dự toán hợp đồng / nội bộ / liên kết BOQ / lần tính chi phí; qs1 nạp danh mục CBS mặc định, duyệt;
 * GĐ dự án (plan.pm) lập WBS + đường cơ sở; kt1 (kế toán) lập ngân sách WBS × CBS phân kỳ (QS không có quyền fin.budget.*);
 * duyệt: ESTIMATE_VERSION (qs1 → pgd ≥ 50 tỷ), COST_ESTIMATE (qs1 → gd ≥ 50 tỷ), BUDGET (qs1 → ktt → gd ≥ 20 tỷ), BOQ_MAPPING (qs1).
 *
 * ĐỌC  state.projects[code]: projectId, mainContract {id?, value, boqId?} (phase 03), bidEstimate {boqId} (phase 02), [dev] (fixture)
 * GHI  state.projects[code]: contractBoqId, constructionBoqId, internalFileId, costEstimateId, budgetId, boqMappingId, costCodes {VT,NC,MTB,TP,QLCT,...},
 *      wbs { nodes: {wbsCode: id}, groups: {itemNo: wbsId}, baselineId }, packagesPlan: [{code, name, kind, boqItemIds, value, items:[{boqItemId,itemNo,description,uomId,uomCode,quantity,unitPrice,amount}]}],
 *      estimateThiCong { contractTotal, internalTotal, marginPct, targetCost }, dutoan04Wip (tiến độ trung gian)
 *
 * Giá trị: BOQ hợp đồng (chưa VAT) = giá trị hợp đồng / (1 + VAT HĐ); đơn giá = đơn giá dự thầu × hệ số khớp giá trị hợp đồng.
 * Dự toán nội bộ = sao chép từ dự toán hợp đồng (V079), đơn giá chi phí ≈ 85–90% giá HĐ (mô phỏng), dòng thiết bị phân tích theo bộ giá báo giá NCC.
 * DỮ LIỆU MÔ PHỎNG.
 */
const sim = require('../lib.cjs');
const L = require('./dutoan-lib.cjs');

const COST_RATIO = { SUBCONTRACT: 0.9, MATERIAL: 0.88, SELF: 0.84, CHUNG: 0.8 }; // tỷ lệ chi phí / giá HĐ (mô phỏng)
const CBS_OF = { SUBCONTRACT: 'TP', MATERIAL: 'VT', SELF: 'NC', CHUNG: 'QLCT' };

const pkgOfWorkCode = wc => {
  const m = /^HT\.([A-Z_]+)\.(\d+)$/.exec(wc ?? '');
  if (!m) return wc === 'HT.CHUNG.01' ? 'CHUNG' : null;
  if (m[1] === 'CHUNG') return 'CHUNG';
  const it = L.GROUPS[m[1]]?.[1]?.[Number(m[2]) - 1];
  return it ? (it[3] ?? 'SELF') : null;
};
const equipOfWorkCode = wc => { const m = /^HT\.([A-Z_]+)\.(\d+)$/.exec(wc ?? ''); return m ? L.GROUPS[m[1]]?.[1]?.[Number(m[2]) - 1]?.[4] ?? null : null; };
const kindOf = pkg => (pkg === 'CHUNG' ? 'CHUNG' : pkg === 'SELF' || !pkg ? 'SELF' : L.PACKAGES[pkg][1]);
const months = (from, to) => { const r = []; const d = new Date(`${from.slice(0, 7)}-01T00:00:00Z`); const e = to.slice(0, 7); while (r.length < 120) { const m = d.toISOString().slice(0, 7); r.push(m); if (m >= e) break; d.setUTCMonth(d.getUTCMonth() + 1); } return r; };

module.exports = {
  key: '04-dutoan-thicong',
  needs: ['02-dutoan-duthau', '03-trungthau-hopdong'],
  async run(code, log) {
    const st = sim.state();
    const plan = L.planOf(code);
    const prj = st.projects[code] ?? {};
    if (prj.packagesPlan && prj.budgetId && prj.constructionBoqId) { log.ok('đã có dự toán thi công / ngân sách / packagesPlan – bỏ qua'); return; }
    if (!prj.projectId || !prj.mainContract) throw new Error(`${code}: thiếu projectId / mainContract (phase 03)`);
    const pmKey = plan.pm;
    const qs1 = sim.as('qs1'), qs2 = sim.as('qs2'), pm = sim.as(pmKey), kt1 = sim.as('kt1');
    const wip = { ...(prj.dutoan04Wip ?? {}) };
    const save = async patch => { Object.assign(wip, patch); await sim.updateState(s => { s.projects[code].dutoan04Wip = { ...wip }; }); };
    const project = await pm.get(`/api/projects/${prj.projectId}`);
    const lib = await sim.step(log, 'thư viện giá thiết bị (mô phỏng)', () => L.ensureLibrary(log));

    // ---- 0. CBS mặc định của hệ thống (VT, NC, MTB, TP, VC, QLCT, ATLD, DN, TVTK, QLDN, KHAC)
    const codes = await sim.step(log, 'qs1 nạp danh mục CBS mặc định (cost-codes/defaults)', async () => {
      const r = await qs1.post('/api/boqs/cost-codes/defaults');
      const m = Object.fromEntries(r.items.filter(c => ['VT', 'NC', 'MTB', 'TP', 'VC', 'QLCT', 'ATLD', 'DN', 'KHAC'].includes(c.costCode)).map(c => [c.costCode, c.id]));
      log.ok(`CBS: thêm ${r.added}, đã có ${r.skipped}; dùng ${Object.keys(m).join(', ')}`);
      return m;
    }, { required: true });

    // ---- 1. dự toán hợp đồng (BOQ thương mại)
    let vat = 10;
    if (prj.mainContract.id) {
      const c = await sim.step(log, 'đọc hợp đồng chính', () => qs2.get(`/api/contracts/${prj.mainContract.id}`));
      if (c?.vatRate != null) vat = Number(c.vatRate);
    }
    // Phase 03 ghi `value` = giá trị HĐ CHƯA VAT (+ `valueInclVat`); fixture cũ chỉ có `value` gồm VAT.
    const contractExVat = prj.mainContract.valueInclVat != null ? Math.round(prj.mainContract.value) : Math.round(prj.mainContract.value / (1 + vat / 100));
    if (!wip.contractBoqId) {
      const existing = prj.mainContract.boqId ? await qs2.get(`/api/boqs/${prj.mainContract.boqId}`).catch(() => null) : null;
      if (existing?.boqType === 'CONTRACT') { await save({ contractBoqId: existing.id, contractFromPhase03: true }); log.ok(`dùng BOQ hợp đồng ${existing.boqNo} của phase 03`); }
      else {
        const f = await sim.step(log, 'qs2 lập hồ sơ dự toán hợp đồng (EstimateFile CONTRACT)', () => qs2.post('/api/estimate-files', {
          fileName: `Dự toán hợp đồng – ${plan.name}`, fileType: 'CONTRACT', projectId: prj.projectId, tenderPackageId: null, currencyCode: 'VND', workItemName: plan.name,
          investorPartnerId: plan.investorPartnerId ?? project.investorPartnerId, preparedBy: st.users.qs2.fullName, checkedBy: st.users.qs1.fullName, preparedDate: sim.today(),
          quantityDecimals: 2, firstVariantName: 'Theo hợp đồng ký kết', description: `BOQ hợp đồng chưa VAT ${L.fmt(contractExVat)} đ (VAT ${vat}%) – mô phỏng` }), { required: true });
        await save({ contractFileId: f.id, contractBoqId: f.versions[0].boqId });
      }
    }
    const cBoq = wip.contractBoqId;
    if (!wip.contractFromPhase03 && !wip.contractLinesSaved) {
      // lấy dòng từ BOQ dự thầu đã duyệt (phase 02); thiếu thì sinh lại theo cùng mẫu
      let src;
      if (prj.bidEstimate?.boqId) src = (await qs2.get(`/api/boqs/${prj.bidEstimate.boqId}/sheet`)).rows;
      const k = src ? contractExVat / src.reduce((a, r) => a + (r.itemType === 'SECTION' ? 0 : r.amount), 0) : 1;
      let ups;
      if (src) {
        ups = src.map(r => ({ id: null, key: `r${r.id}`, parentItemId: null, parentKey: r.parentItemId ? `r${r.parentItemId}` : null, itemNo: r.itemNo, itemType: r.itemType,
          description: r.description, specification: r.specification, uomId: r.uomId, quantity: r.itemType === 'SECTION' ? 0 : r.quantity,
          unitPrice: r.itemType === 'SECTION' ? 0 : Math.round(r.unitPrice * k), materialId: null, costCodeId: null, sortOrder: r.sortOrder, wbsItemId: null,
          workCode: r.workCode, note: r.itemType === 'SECTION' ? null : 'Đơn giá hợp đồng (mô phỏng)' }));
      } else {
        const gen = L.buildBoq(code, plan.name, contractExVat);
        const uomIdOf = {};
        for (const u of new Set(gen.rows.filter(r => r.uom).map(r => r.uom))) uomIdOf[u] = await L.uomId(qs2, u);
        ups = gen.rows.map(x => L.rowInput(x, uomIdOf));
        log.fail('không có BOQ dự thầu (phase 02) – sinh BOQ hợp đồng từ mẫu', 'bidEstimate.boqId trống');
      }
      await sim.step(log, `qs2 nhập BOQ hợp đồng theo lô (${ups.length} dòng, hệ số giá ${k.toFixed(4)})`, () => L.saveBatches(qs2, cBoq, ups), { required: true });
      // khớp đúng giá trị HĐ bằng dòng hạng mục chung (dòng cuối có ĐVT LS) hoặc dòng cuối
      const sh = await qs2.get(`/api/boqs/${cBoq}/sheet`);
      const diff = contractExVat - sh.totalAmount;
      const last = [...sh.rows].reverse().find(r => r.itemType !== 'SECTION' && r.quantity === 1) ?? [...sh.rows].reverse().find(r => r.itemType !== 'SECTION');
      if (Math.abs(diff) >= 1) await sim.step(log, `điều chỉnh dòng ${last.itemNo} ${L.fmt(diff)} đ để BOQ HĐ = ${L.fmt(contractExVat)}`, () => qs2.post(`/api/boqs/${cBoq}/items/batch`,
        { baseRevision: sh.contentRevision, deletes: [], upserts: [L.editRow(last, { unitPrice: Math.round((last.amount + diff) / last.quantity * 100) / 100 })] }));
      await save({ contractLinesSaved: true });
    }
    let csheet = await qs2.get(`/api/boqs/${cBoq}/sheet`);
    log.ok(`BOQ hợp đồng ${csheet.boqNo}: ${csheet.rows.length} dòng, ${L.fmt(csheet.totalAmount)} đ (HĐ chưa VAT ${L.fmt(contractExVat)})`);
    if (Math.abs(csheet.totalAmount - contractExVat) > 1000) log.fail('BOQ hợp đồng lệch giá trị HĐ chưa VAT', `${csheet.totalAmount} vs ${contractExVat}`);
    let cr = await qs2.get(`/api/boqs/${cBoq}/review`);
    if (cr.status !== 'APPROVED' && cr.status !== 'LOCKED') {
      if (cr.status !== 'PENDING_APPROVAL') cr = await sim.step(log, 'qs2 trình duyệt dự toán hợp đồng (ESTIMATE_VERSION)', () => qs2.post(`/api/boqs/${cBoq}/submit-review`, { note: 'BOQ hợp đồng theo giá trúng thầu (mô phỏng)' }), { required: true });
      await sim.step(log, `duyệt dự toán hợp đồng (qs1${csheet.totalAmount >= 50e9 ? ' → pgd' : ''})`, () => sim.approveAll(cr.reviewInstanceId), { required: true });
      cr = await qs2.get(`/api/boqs/${cBoq}/review`);
    }
    log.ok(`dự toán hợp đồng: ${cr.status}, duyệt bởi ${cr.approvedByName ?? '-'}`);

    // ---- 2. WBS (GĐ dự án): cấp 1 = hạng mục, cấp 2 = khu (nếu có), cộng "Hạng mục chung"
    const wbs = { nodes: { ...(wip.wbsNodes ?? {}) }, groups: { ...(wip.wbsGroups ?? {}) } };
    if (!wip.wbsDone) {
      const start = project.startDate ?? sim.today(14), end = project.plannedEndDate ?? sim.today(420);
      const t0 = Date.parse(start), span = Date.parse(end) - t0;
      const at = f => new Date(t0 + span * f).toISOString().slice(0, 10);
      const top = csheet.rows.filter(r => r.itemType === 'SECTION' && !r.parentItemId);
      const kids = csheet.rows.filter(r => r.itemType === 'SECTION' && r.parentItemId);
      await sim.step(log, 'GĐ dự án xem mã WBS gợi ý (next-code)', () => pm.get(`/api/projects/${prj.projectId}/wbs/next-code`));
      let prog = await pm.get(`/api/projects/${prj.projectId}/wbs`);
      const have = Object.fromEntries((prog.items ?? []).map(i => [i.wbsCode, i.id]));
      for (const [gi, sec] of top.entries()) {
        const wc = String(gi + 1).padStart(2, '0');
        const f0 = Math.min(0.85, gi / (top.length + 1) * 0.9), f1 = Math.min(1, f0 + 0.35);
        if (!have[wc]) {
          prog = await sim.step(log, `GĐ dự án tạo WBS ${wc} ${sec.description}`, () => pm.post(`/api/projects/${prj.projectId}/wbs`, { parentId: null, wbsCode: wc, wbsName: sec.description,
            sortOrder: gi + 1, plannedStart: at(f0), plannedEnd: at(f1), weight: Math.max(1, Math.round(csheet.rows.filter(r => r.itemNo.startsWith(`${sec.itemNo}.`) && r.itemType !== 'SECTION').reduce((a, r) => a + r.amount, 0) / csheet.totalAmount * 100)),
            responsibleUserId: st.users[plan.site]?.id ?? null, isMilestone: false, nodeType: 'Hạng mục', description: '(mô phỏng)' }));
          if (prog) have[wc] = prog.items.find(i => i.wbsCode === wc)?.id;
        }
        wbs.nodes[wc] = have[wc]; wbs.groups[sec.itemNo] = have[wc];
        for (const [zi, z] of kids.filter(k => k.parentItemId === sec.id).entries()) {
          const zc = `${wc}.${String(zi + 1).padStart(2, '0')}`;
          if (!have[zc]) {
            prog = await sim.step(log, `GĐ dự án tạo WBS ${zc}`, () => pm.post(`/api/projects/${prj.projectId}/wbs`, { parentId: have[wc], wbsCode: zc, wbsName: z.description,
              sortOrder: zi + 1, plannedStart: at(f0 + zi * 0.02), plannedEnd: at(Math.min(1, f1 + zi * 0.02)), weight: 1, responsibleUserId: st.users[plan.site]?.id ?? null,
              isMilestone: false, nodeType: 'Khu vực', description: '(mô phỏng)' }));
            if (prog) have[zc] = prog.items.find(i => i.wbsCode === zc)?.id;
          }
          wbs.nodes[zc] = have[zc]; wbs.groups[z.itemNo] = have[zc];
        }
      }
      const mc = `${String(top.length + 1).padStart(2, '0')}`; // dự phòng: dòng không thuộc hạng mục nào
      await save({ wbsNodes: wbs.nodes, wbsGroups: wbs.groups, wbsDone: true });
      log.ok(`WBS: ${Object.keys(wbs.nodes).length} nút (${top.length} hạng mục cấp 1)${mc ? '' : ''}`);
    }
    if (!wip.baselineId) {
      const b = await sim.step(log, 'GĐ dự án chốt đường cơ sở WBS (baseline)', () => pm.post(`/api/projects/${prj.projectId}/wbs/baselines`, { baselineName: 'Đường cơ sở khi khởi công', note: '(mô phỏng)' }));
      if (b) await save({ baselineId: b.id });
    }
    wbs.baselineId = wip.baselineId ?? null;

    // ---- 3. dự toán thi công nội bộ từ dự toán hợp đồng (V079)
    if (!wip.internalBoqId) {
      const f = await sim.step(log, 'qs2 lập hồ sơ dự toán thi công nội bộ (EstimateFile INTERNAL)', () => qs2.post('/api/estimate-files', {
        fileName: `Dự toán thi công nội bộ – ${plan.name}`, fileType: 'INTERNAL', projectId: prj.projectId, tenderPackageId: null, currencyCode: 'VND', workItemName: plan.name,
        preparedBy: st.users.qs2.fullName, checkedBy: st.users.qs1.fullName, preparedDate: sim.today(), quantityDecimals: 2, firstVariantName: 'Phương án A (để trống)',
        description: 'Dự toán chi phí thi công nội bộ – mô phỏng' }), { required: true });
      const srcs = await sim.step(log, 'xem nguồn dự toán hợp đồng sao chép được', () => qs2.get(`/api/estimate-files/${f.id}/contract-sources`));
      if (srcs && !srcs.some(s => s.boqId === cBoq || s.id === cBoq)) log.fail('BOQ hợp đồng không có trong danh sách nguồn', JSON.stringify(srcs).slice(0, 300));
      const f2 = await sim.step(log, 'qs2 thêm phương án B sao chép từ dự toán hợp đồng', () => qs2.post(`/api/estimate-files/${f.id}/variants`,
        { variantCode: 'B', variantName: 'Phương án thi công – từ dự toán hợp đồng', fromContractBoqId: cBoq }), { required: true });
      await save({ internalFileId: f.id, internalBoqId: f2.versions.find(v => v.variantCode === 'B').boqId });
    }
    const iBoq = wip.internalBoqId;
    if (!wip.internalPriced) {
      await sim.step(log, 'áp dụng bộ giá báo giá NCC cho dự toán nội bộ', () => qs2.put(`/api/boqs/${iBoq}/price-sources`, { priceSetIds: [lib.priceSetId] }));
      const sh = await qs2.get(`/api/boqs/${iBoq}/sheet`);
      const sectionOf = id => { let r = sh.rows.find(x => x.id === id); while (r && r.itemType !== 'SECTION') r = sh.rows.find(x => x.id === r.parentItemId); return r; };
      const rr = L.rng(`${code}-internal`);
      const ups = [];
      for (const r of sh.rows) {
        if (r.itemType === 'SECTION') continue;
        const pkg = pkgOfWorkCode(r.workCode), kind = kindOf(pkg);
        const sec = sectionOf(r.parentItemId);
        const wbsId = sec ? wbs.groups[sec.itemNo] : null;
        const price = r.priceSource === 'ANALYSIS' ? r.unitPrice : Math.round(r.unitPrice * COST_RATIO[kind] * (0.97 + rr() * 0.06));
        ups.push(L.editRow(r, { unitPrice: price, costCodeId: codes[CBS_OF[kind]] ?? null, wbsItemId: wbsId ?? null, note: `Chi phí nội bộ (${kind}) – mô phỏng` }));
      }
      // phát sinh nội bộ: biện pháp thi công (không có trong HĐ)
      const chung = sh.rows.find(r => r.itemType === 'SECTION' && r.description === 'Hạng mục chung');
      const nMonths = months(project.startDate ?? sim.today(14), project.plannedEndDate ?? sim.today(420)).length;
      const added = { id: null, key: 'bp', parentItemId: chung?.id ?? null, parentKey: null, itemNo: `${chung?.itemNo ?? '99'}.9`, itemType: 'WORK',
        description: 'Biện pháp thi công nội bộ: cẩu tháp, giàn giáo, vận thăng (mô phỏng)', specification: '(mô phỏng)', uomId: await L.uomId(qs2, 'THANG'),
        quantity: nMonths, unitPrice: Math.round(sh.totalAmount * 0.008 / nMonths / 1e5) * 1e5, materialId: null, costCodeId: codes.MTB ?? null, sortOrder: 9990,
        wbsItemId: chung ? wbs.groups[chung.itemNo] ?? null : null, workCode: 'HT.CHUNG.BP', note: 'Phát sinh nội bộ, không thuộc HĐ' };
      await sim.step(log, `qs2 lập giá chi phí nội bộ, gắn WBS + CBS cho ${ups.length} dòng, thêm 1 dòng biện pháp`, () => L.saveBatches(qs2, iBoq, [...ups, added]), { required: true });
      await save({ internalPriced: true });
    }
    let isheet = await qs2.get(`/api/boqs/${iBoq}/sheet`);
    if (!wip.internalAnalysis) {
      let n = 0;
      for (const r of isheet.rows.filter(x => x.itemType !== 'SECTION' && equipOfWorkCode(x.workCode))) {
        const eq = equipOfWorkCode(r.workCode);
        const res = await sim.step(log, `qs2 phân tích đơn giá nội bộ dòng ${r.itemNo} (${eq})`, async () => {
          const h = await qs2.get(`/api/boqs/${iBoq}/sheet?limit=1`);
          return qs2.put(`/api/boqs/${iBoq}/items/${r.id}/analysis`, { baseRevision: h.contentRevision, normId: null, coefMaterial: 1, coefLabor: 1, coefEquipment: 1,
            components: [{ resourceId: lib.resources[eq], componentType: 'MATERIAL', consumption: 1, priceMode: 'PRICESET' }] });
        });
        if (res) n++;
      }
      log.ok(`phân tích đơn giá nội bộ: ${n} dòng thiết bị`);
      await save({ internalAnalysis: true });
      isheet = await qs2.get(`/api/boqs/${iBoq}/sheet`);
    }
    const targetCost = Math.round(csheet.totalAmount * 0.9);
    if (!wip.targetSet) {
      const t = await sim.step(log, `qs2 đặt chi phí mục tiêu ${L.fmt(targetCost)} (90% HĐ)`, () => qs2.put(`/api/boqs/${iBoq}/target-cost`, { targetCost }));
      if (t) await save({ targetSet: true });
    }
    const margin = await sim.step(log, 'xem lãi kế hoạch dự toán nội bộ ↔ hợp đồng', async () => {
      const m = await qs1.get(`/api/boqs/${iBoq}/contract-margin`);
      log.ok(`lãi kế hoạch: HĐ ${L.fmt(m.contractAmount)} – nội bộ ${L.fmt(m.amount)} = ${L.fmt(m.margin)} (${m.marginPct}%); khớp ${m.matched}, phát sinh ${m.added}, thiếu ${m.missing}; mục tiêu chênh ${L.fmt(m.targetGap ?? 0)}`);
      if (m.added !== 1 || m.missing !== 0) throw new Error(`kỳ vọng 1 dòng phát sinh, 0 dòng thiếu: ${m.added}/${m.missing}`);
      if (Math.abs(m.contractAmount - csheet.totalAmount) > 1) throw new Error(`tổng HĐ trong lãi kế hoạch ${m.contractAmount} ≠ ${csheet.totalAmount}`);
      return m;
    });
    let ir = await qs2.get(`/api/boqs/${iBoq}/review`);
    if (ir.status !== 'APPROVED' && ir.status !== 'LOCKED') {
      if (ir.status !== 'PENDING_APPROVAL') ir = await sim.step(log, 'qs2 trình duyệt dự toán thi công nội bộ (ESTIMATE_VERSION)', () => qs2.post(`/api/boqs/${iBoq}/submit-review`, { note: 'Dự toán thi công nội bộ (mô phỏng)' }), { required: true });
      await sim.step(log, `duyệt dự toán nội bộ (qs1${isheet.totalAmount >= 50e9 ? ' → pgd' : ''})`, () => sim.approveAll(ir.reviewInstanceId), { required: true });
      ir = await qs2.get(`/api/boqs/${iBoq}/review`);
    }
    log.ok(`dự toán thi công ${isheet.boqNo}: ${isheet.rows.length} dòng, ${L.fmt(isheet.totalAmount)} đ, ${ir.status}`);

    // ---- 4. lần tính dự toán chi phí (COST_ESTIMATE)
    if (!wip.costEstimateId) {
      const e = await sim.step(log, 'qs2 tính dự toán chi phí thi công (BUDGET, không chung/LN/VAT)', () => qs2.post('/api/estimates', { boqId: iBoq, estimateType: 'BUDGET', overheadPct: 0, profitPct: 0, vatPct: 0 }), { required: true });
      await save({ costEstimateId: e.id });
    }
    let est = await qs2.get(`/api/estimates/${wip.costEstimateId}`);
    if (est.status !== 'APPROVED') {
      if (est.status === 'DRAFT') est = await sim.step(log, 'qs2 trình duyệt dự toán chi phí (COST_ESTIMATE)', () => qs2.post(`/api/estimates/${est.id}/submit`, { note: 'Dự toán chi phí thi công (mô phỏng)' }), { required: true });
      await sim.step(log, `duyệt dự toán chi phí ${est.estimateNo} (qs1${est.totalAmount >= 50e9 ? ' → gd' : ''})`, () => sim.approveAll(est.workflowInstanceId), { required: true });
      est = await qs2.get(`/api/estimates/${est.id}`);
    }
    log.ok(`dự toán chi phí ${est.estimateNo}: ${L.fmt(est.totalAmount)} đ (${est.status})`);
    await sim.step(log, 'tổng hợp tài nguyên dự toán chi phí theo hạng mục', async () => {
      const r = await qs1.get(`/api/estimates/${est.id}/resources?type=MATERIAL&groupBy=section`);
      log.ok(`tài nguyên theo hạng mục: ${(r.groups ?? []).length} nhóm, ${(r.groups ?? []).reduce((a, g) => a + g.rows.length, 0)} dòng`);
      return r;
    });

    // ---- 5. ngân sách WBS × CBS phân kỳ (kt1 lập; qs1 → ktt → gd)
    if (!wip.budgetId) {
      const opts = await sim.step(log, 'kt1 xem dự toán dùng được cho ngân sách', () => kt1.get(`/api/projects/${prj.projectId}/budget-estimates`));
      if (opts && !opts.some(o => o.id === est.id)) log.fail('dự toán chi phí đã duyệt không có trong danh sách budget-estimates', JSON.stringify(opts).slice(0, 300));
      const b = await sim.step(log, 'kt1 tạo ngân sách dự án', () => kt1.post(`/api/projects/${prj.projectId}/budgets`), { required: true });
      await save({ budgetId: b.id });
    }
    let budget = await kt1.get(`/api/budgets/${wip.budgetId}`);
    if (budget.status === 'DRAFT' && !budget.estimateId)
      budget = await sim.step(log, 'kt1 lấy dự toán chi phí vào ngân sách (from-estimate)', () => kt1.post(`/api/budgets/${budget.id}/from-estimate`,
        { estimateId: est.id, defaultCostCodeId: codes.QLCT ?? null, rowVersion: budget.rowVersion,
          // yếu tố VL / NC / M của đơn giá phân tích → mã CBS (bắt buộc từ Đợt 1 – D1-04, như hộp thoại web)
          elementCostCodes: { material: codes.VT ?? null, labor: codes.NC ?? null, equipment: codes.MTB ?? null, other: codes.KHAC ?? null } }), { required: true });
    if (budget.status === 'DRAFT' && !budget.lines.some(l => (l.periods ?? []).length)) {
      const ms = months(project.startDate ?? sim.today(14), project.plannedEndDate ?? sim.today(420));
      const nodeOrder = Object.values(wbs.nodes);
      const lines = budget.lines.map(l => {
        // phân kỳ: hạng mục làm trước tiêu trước; trải đều trong cửa sổ ~45% thời gian (mô phỏng), phần lẻ dồn tháng cuối
        const idx = Math.max(0, nodeOrder.indexOf(l.wbsItemId));
        const s0 = Math.floor(idx / Math.max(1, nodeOrder.length) * ms.length * 0.6), len = Math.max(1, Math.round(ms.length * 0.45));
        const win = ms.slice(s0, Math.min(ms.length, s0 + len));
        const each = Math.floor(l.amount / win.length);
        return { costCodeId: l.costCodeId, wbsItemId: l.wbsItemId, description: l.description, amount: l.amount,
          periods: win.map((m, i) => ({ month: m, amount: i === win.length - 1 ? l.amount - each * (win.length - 1) : each })) };
      });
      budget = await sim.step(log, `kt1 phân kỳ ngân sách ${lines.length} dòng × ${ms.length} tháng`, () => kt1.put(`/api/budgets/${budget.id}`, { rowVersion: budget.rowVersion, lines }), { required: true });
    }
    if (budget.status === 'DRAFT') budget = await sim.step(log, 'kt1 trình duyệt ngân sách (BUDGET)', () => kt1.post(`/api/budgets/${budget.id}/submit`), { required: true });
    if (budget.status !== 'APPROVED') {
      await sim.step(log, `duyệt ngân sách (qs1 → ktt${budget.totalAmount >= 20e9 ? ' → gd' : ''})`, () => sim.approveAll(budget.workflowInstanceId), { required: true });
      budget = await kt1.get(`/api/budgets/${budget.id}`);
    }
    log.ok(`ngân sách ${budget.budgetNo}: ${budget.lines.length} dòng WBS×CBS, ${L.fmt(budget.totalAmount)} đ (${budget.status})`);
    if (Math.abs(budget.totalAmount - est.directCost) > budget.lines.length) log.fail('tổng ngân sách ≠ chi phí trực tiếp dự toán', `${budget.totalAmount} vs ${est.directCost}`);

    // ---- 6. liên kết BOQ thương mại ↔ thi công (BOQ_MAPPING)
    if (!wip.mappingId) {
      const ov = await qs2.get(`/api/projects/${prj.projectId}/boq-mapping`);
      let m = ov.open ? { head: ov.open } : await sim.step(log, 'qs2 tạo phiên bản liên kết BOQ', () => qs2.post(`/api/projects/${prj.projectId}/boq-mapping`, { copyCurrent: true }), { required: true });
      const head = m.head ?? m.Head;
      const ov2 = await qs2.get(`/api/projects/${prj.projectId}/boq-mapping`);
      const comm = ov2.commercialItems.filter(c => c.boqId === cBoq);
      const consByNo = Object.fromEntries(ov2.constructionItems.filter(c => c.boqId === iBoq).map(c => [c.itemNo, c]));
      // RATIO 100% bị từ chối khi thành tiền dòng HĐ có phần lẻ đồng (lỗi sản phẩm #1 bugs-dutoan.md) → dòng đó dùng VALUE làm tròn xuống
      const lines = comm.filter(c => consByNo[c.itemNo]).map(c => Number.isInteger(c.amount)
        ? { commercialBoqItemId: c.id, constructionBoqItemId: consByNo[c.itemNo].id, wbsItemId: null, method: 'RATIO', rate: 100, value: null, quantity: null, note: null }
        : { commercialBoqItemId: c.id, constructionBoqItemId: consByNo[c.itemNo].id, wbsItemId: null, method: 'VALUE', rate: null, value: Math.floor(c.amount), quantity: null, note: 'VALUE thay RATIO 100% (thành tiền lẻ đồng)' });
      log.ok(`liên kết: ${comm.length} dòng HĐ, ${Object.keys(consByNo).length} dòng thi công, ${lines.length} cặp`);
      const cur = await qs2.get(`/api/boq-mappings/${head.id}`);
      m = await sim.step(log, `qs2 lưu ${lines.length} dòng liên kết`, () => qs2.put(`/api/boq-mappings/${head.id}`, { effectiveDate: sim.today(), reason: 'Liên kết BOQ hợp đồng ↔ thi công (mô phỏng)', lines, rowVersion: cur.head.rowVersion }), { required: true });
      log.ok(`liên kết phân bổ ${L.fmt(m.allocated)} đ / HĐ ${L.fmt(csheet.totalAmount)}`);
      m = await sim.step(log, 'qs2 trình duyệt liên kết BOQ (BOQ_MAPPING)', () => qs2.post(`/api/boq-mappings/${head.id}/submit`), { required: true });
      await sim.step(log, 'qs1 duyệt liên kết BOQ', () => sim.approveAll(m.head.workflowInstanceId), { required: true });
      await save({ mappingId: head.id });
    }
    if (!wip.policySet) {
      const pol = await sim.step(log, 'kt1 thiết lập chính sách chi phí dự án (thiếu WBS: cảnh báo, vượt ngân sách: cảnh báo, EAC theo ngân sách còn lại)', async () => {
        const cur = await kt1.get(`/api/projects/${prj.projectId}/cost-allocation/policy`);
        return kt1.put(`/api/projects/${prj.projectId}/cost-allocation/policy`, { missingWbsRule: 'WARN', budgetOverrunRule: 'WARN', eacMethod: 'BUDGET_REMAINING', rowVersion: cur.rowVersion ?? null });
      });
      if (pol) await save({ policySet: true });
    }
    await sim.step(log, 'xem lợi nhuận dự kiến theo WBS (profitability – GĐ dự án)', async () => {
      const p = await pm.get(`/api/projects/${prj.projectId}/profitability`);
      log.ok(`lợi nhuận: doanh thu phân bổ ${L.fmt(p.allocatedRevenue)}, chưa phân bổ ${L.fmt(p.unmappedRevenue)}, ngân sách ${L.fmt(p.budget)}, EAC ${L.fmt(p.estimateAtCompletion)} → LN dự báo ${L.fmt(p.forecastProfit)} (${p.margin}%) ${p.warnings?.length ? '⚠ ' + p.warnings.join(' | ') : ''}`);
      return p;
    });
    await sim.step(log, 'xem kiểm soát chi phí (cost-control – kt1)', () => kt1.get(`/api/projects/${prj.projectId}/cost-control`));

    // ---- 7. chia gói thầu phụ / vật tư tự mua từ dự toán thi công đã duyệt
    isheet = await qs2.get(`/api/boqs/${iBoq}/sheet`);
    const groups = {};
    for (const r of isheet.rows) {
      if (r.itemType === 'SECTION') continue;
      const pkg = pkgOfWorkCode(r.workCode);
      if (!pkg || pkg === 'SELF' || pkg === 'CHUNG') continue;
      (groups[pkg] ??= []).push(r);
    }
    const packagesPlan = Object.entries(groups).map(([pc, rows]) => ({
      code: pc, name: L.PACKAGES[pc][0], kind: L.PACKAGES[pc][1], boqId: iBoq, boqItemIds: rows.map(r => r.id), value: Math.round(rows.reduce((a, r) => a + r.amount, 0)),
      items: rows.map(r => ({ boqItemId: r.id, itemNo: r.itemNo, description: r.description, uomId: r.uomId, uomCode: r.uomCode, quantity: r.quantity, unitPrice: r.unitPrice,
        amount: Math.round(r.amount), wbsItemId: r.wbsItemId, costCodeId: r.costCodeId })),
    })).sort((a, b) => b.value - a.value);
    for (const p of packagesPlan) log.ok(`gói ${p.code} (${p.kind}) ${p.name}: ${p.boqItemIds.length} dòng, ${L.fmt(p.value)} đ`);

    await sim.updateState(s => Object.assign(s.projects[code], {
      contractBoqId: cBoq, constructionBoqId: iBoq, internalFileId: wip.internalFileId, costEstimateId: est.id, budgetId: budget.id, boqMappingId: wip.mappingId,
      costCodes: codes, wbs, packagesPlan,
      estimateThiCong: { contractTotal: csheet.totalAmount, internalTotal: isheet.totalAmount, marginPct: margin?.marginPct ?? null, targetCost, budgetTotal: budget.totalAmount },
    }));
    log.ok(`ghi state: BOQ HĐ #${cBoq}, BOQ thi công #${iBoq}, dự toán chi phí #${est.id}, ngân sách #${budget.id}, ${packagesPlan.length} gói`);
  },
};
