/*
 * Phase 02 – Dự toán dự thầu (agent "dutoan"). Người lập: qs2 (Kỹ sư dự toán); qs3 (Kỹ sư dự toán – BIM) diễn giải khối lượng;
 * qs1 (Trưởng phòng dự toán) quản lý thư viện giá, duyệt bước 1, đề xuất giá sàn; pgd / gd duyệt theo quy trình.
 *
 * ĐỌC  state.projects[code]: tenderId (phase 01), [dev] (fixture DEV_*); state.projectPlan; state.estLib (tự tạo nếu chưa có)
 * GHI  state.projects[code].bidEstimate = { id (est.Estimate dự thầu), estimateNo, fileId, fileNo, boqId, boqNo, variantBBoqId, directCost, total (gồm VAT),
 *        lines, scenarios: {SAFE|TARGET|COMPETITIVE: {id, bidPrice}}, recommendedScenarioId, bidPrice, floor: {id, amount, status} }
 *      state.projects[code].bidEstimateWip (tiến độ trung gian để chạy lại không tạo trùng)
 *      state.estLib (thư viện tài nguyên/bộ giá thiết bị dùng chung – mô phỏng)
 *
 * Luồng: hồ sơ dự toán dự thầu (EstimateFile TENDER) → bộ giá áp dụng → nhập BOQ theo lô (≈30 dòng/20 tỷ … ≈300 dòng/2.000 tỷ) → diễn giải KL →
 * phân tích đơn giá dòng thiết bị (bộ giá báo giá NCC) → dòng hạng mục chung khớp tổng → kiểm tra QS → phương án B + so sánh →
 * trình duyệt phiên bản (ESTIMATE_VERSION: qs1 → pgd ≥ 50 tỷ) → lần tính dự toán TENDER (chi phí chung / lợi nhuận mô phỏng, VAT 10% theo danh mục
 * VatRateCode của hệ thống) → duyệt dự toán (COST_ESTIMATE: qs1 → gd ≥ 50 tỷ) → báo cáo / tổng hợp tài nguyên / xuất Excel →
 * 3 kịch bản giá (SAFE / TARGET / COMPETITIVE có chiết khấu TM) → giá sàn nội bộ (BID_FLOOR: pgd → gd ≥ 100 tỷ).
 * Không thư viện định mức thật nào có trong hệ thống (chỉ bộ thử E2E) → không dùng định mức; đơn giá là đơn giá trực tiếp tổng hợp mô phỏng.
 * DỮ LIỆU MÔ PHỎNG.
 */
const sim = require('../lib.cjs');
const L = require('./dutoan-lib.cjs');

// hệ số chi phí của dự toán / kịch bản (tỷ lệ mô phỏng theo chính sách giá nội bộ – không phải tỷ lệ pháp quy)
const VAT = 10; // mã thuế suất "10" trong danh mục VatRateCode của hệ thống
const SCEN = {
  SAFE: { name: 'An toàn – biên lợi nhuận cao', oh: 6, cont: 3, ins: 0.5, profit: 8, disc: 0 },
  TARGET: { name: 'Mục tiêu – đề xuất trình giá', oh: 6, cont: 2, ins: 0.5, profit: 6, disc: 0 },
  COMPETITIVE: { name: 'Cạnh tranh – chiết khấu thương mại', oh: 5, cont: 1.5, ins: 0.5, profit: 5, disc: 2 },
};
const factor = s => (1 + (s.oh + s.cont + s.ins) / 100) * (1 + s.profit / 100) * (1 - s.disc / 100) * (1 + VAT / 100);

module.exports = {
  key: '02-dutoan-duthau',
  needs: ['01-cohoi-dauthau'],
  async run(code, log) {
    const st = sim.state();
    const plan = L.planOf(code);
    const prj = st.projects[code] ?? {};
    if (prj.bidEstimate?.id) { log.ok(`đã có dự toán dự thầu #${prj.bidEstimate.id} – bỏ qua`); return; }
    if (!prj.tenderId) throw new Error(`${code}: chưa có tenderId (phase 01)`);
    const qs1 = sim.as('qs1'), qs2 = sim.as('qs2'), qs3 = sim.as('qs3');
    const wip = { ...(prj.bidEstimateWip ?? {}) };
    const save = async patch => { Object.assign(wip, patch); await sim.updateState(s => { s.projects[code].bidEstimateWip = { ...wip }; }); };
    const direct = Math.round(plan.value / factor(SCEN.TARGET));
    const lib = await sim.step(log, 'thư viện giá thiết bị (qs1, mô phỏng)', () => L.ensureLibrary(log));

    // ---- 1. hồ sơ dự toán dự thầu
    if (!wip.fileId) {
      const f = await sim.step(log, 'qs2 lập hồ sơ dự toán dự thầu (EstimateFile TENDER)', () => qs2.post('/api/estimate-files', {
        fileName: `Dự toán dự thầu – ${plan.name}`, fileType: 'TENDER', projectId: null, tenderPackageId: prj.tenderId, currencyCode: 'VND', workItemName: plan.name,
        investorPartnerId: plan.investorPartnerId ?? null, location: 'Bình Dương (mô phỏng)', fundingSource: 'Vốn chủ đầu tư (mô phỏng)', workType: L.typeOf(plan.name),
        preparedBy: st.users.qs2.fullName, checkedBy: st.users.qs1.fullName, preparedDate: sim.today(), quantityDecimals: 2, firstVariantName: 'Phương án A – thiết kế cơ sở',
        description: `Dự toán dự thầu mô phỏng, đơn giá trực tiếp tổng hợp (mô phỏng). Giá trị gói thầu ${L.fmt(plan.value)} đ.` }), { required: true });
      await save({ fileId: f.id, fileNo: f.fileNo, boqId: f.versions[0].boqId, boqNo: f.versions[0].boqNo });
    }
    const boqId = wip.boqId;
    await sim.step(log, 'qs2 áp dụng bộ giá báo giá NCC cho phiên bản', () => qs2.put(`/api/boqs/${boqId}/price-sources`, { priceSetIds: [lib.priceSetId] }));

    // ---- 2. BOQ theo lô
    const gen = L.buildBoq(code, plan.name, direct);
    const uomIdOf = {};
    for (const u of new Set(gen.rows.filter(r => r.uom).map(r => r.uom).concat(['LS']))) uomIdOf[u] = await L.uomId(qs2, u);
    if (!wip.linesSaved) {
      const sh0 = await qs2.get(`/api/boqs/${boqId}/sheet?limit=1`);
      if (sh0.total > 0) throw new Error(`BOQ ${boqId} đã có ${sh0.total} dòng nhưng state chưa ghi – kiểm tra tay`);
      const r = await sim.step(log, `qs2 nhập BOQ dự thầu theo lô: ${gen.rows.filter(x => x.itemType === 'WORK').length} dòng công tác, ${gen.rows.filter(x => x.itemType === 'SECTION').length} hạng mục (${gen.type}, ${gen.zones} khu)`,
        () => L.saveBatches(qs2, boqId, gen.rows.map(x => L.rowInput(x, uomIdOf))), { required: true });
      await save({ linesSaved: true, keys: r.keys });
    }
    let sheet = await qs2.get(`/api/boqs/${boqId}/sheet`);
    const byNo = Object.fromEntries(sheet.rows.map(x => [x.itemNo, x]));

    // ---- 3. diễn giải khối lượng (qs3) cho ~10% dòng đo bóc được
    if (!wip.takeoffDone) {
      const r = L.rng(`${code}-takeoff`);
      const cands = gen.rows.filter(x => x.itemType === 'WORK' && ['M3', 'M2', 'M'].includes(x.uom));
      const pick = cands.filter((_, i) => i % 10 === 0).slice(0, 30);
      let ok = 0;
      for (const g of pick) {
        const row = byNo[g.itemNo];
        if (!row) continue;
        const q = row.quantity, n = 2 + Math.floor(r() * 6), d2 = Math.round((1 + r() * 4) * 100) / 100, d3 = g.uom === 'M3' ? Math.round((0.3 + r() * 1.2) * 100) / 100 : null;
        const d1 = Math.round(q * 0.7 / (n * d2 * (d3 ?? 1)) * 1000) / 1000;
        const a = Math.round(q * 0.32 / 4 * 1000) / 1000;
        const lines = [
          { description: 'Theo bản vẽ thiết kế cơ sở (mô phỏng)', formula: null, d1, d2, d3, count: n, isDeduction: false, floor: g.zone != null ? `Khu ${g.zone + 1}` : null, zone: null, subZone: null, componentType: null, drawingRef: `KC-${String(g.sort).padStart(3, '0')}`, note: null },
          { description: 'Bổ sung theo chi tiết (mô phỏng)', formula: `${a}*4`, d1: null, d2: null, d3: null, count: null, isDeduction: false, floor: null, zone: null, subZone: null, componentType: null, drawingRef: null, note: null },
          { description: 'Trừ phần giao / lỗ mở (mô phỏng)', formula: null, d1: Math.round(q * 0.02 * 1000) / 1000, d2: null, d3: null, count: null, isDeduction: true, floor: null, zone: null, subZone: null, componentType: null, drawingRef: null, note: null },
        ];
        const res = await sim.step(log, `qs3 diễn giải KL dòng ${g.itemNo}`, async () => {
          const h = await qs3.get(`/api/boqs/${boqId}/sheet?limit=1`);
          return qs3.put(`/api/boqs/${boqId}/items/${row.id}/takeoff`, { baseRevision: h.contentRevision, lines });
        });
        if (res) { ok++; if (res.row.quantitySource !== 'TAKEOFF') log.fail(`dòng ${g.itemNo}: nguồn KL sau diễn giải = ${res.row.quantitySource}`, 'kỳ vọng TAKEOFF'); }
      }
      log.ok(`diễn giải KL: ${ok}/${pick.length} dòng`);
      await save({ takeoffDone: true, takeoffLines: ok });
    }

    // ---- 4. phân tích đơn giá dòng thiết bị (1 thiết bị / 1 đơn vị, giá từ bộ giá báo giá NCC)
    if (!wip.analysisDone) {
      let ok = 0;
      for (const g of gen.rows.filter(x => x.equip)) {
        const row = byNo[g.itemNo];
        const res = await sim.step(log, `qs2 phân tích đơn giá dòng ${g.itemNo} (thiết bị ${g.equip})`, async () => {
          const h = await qs2.get(`/api/boqs/${boqId}/sheet?limit=1`);
          return qs2.put(`/api/boqs/${boqId}/items/${row.id}/analysis`, { baseRevision: h.contentRevision, normId: null, coefMaterial: 1, coefLabor: 1, coefEquipment: 1,
            components: [{ resourceId: lib.resources[g.equip], componentType: 'MATERIAL', consumption: 1, priceMode: 'PRICESET' }] });
        });
        if (res) { ok++; if (res.row.priceSource !== 'ANALYSIS' || Math.abs(res.row.unitPrice - L.EQUIP[g.equip][2]) > 1) log.fail(`dòng ${g.itemNo}: đơn giá phân tích`, `${res.row.priceSource} ${res.row.unitPrice} ≠ ${L.EQUIP[g.equip][2]}`); }
      }
      await sim.step(log, 'xem trước cập nhật giá theo bộ giá (reprice/preview)', async () => {
        const p = await qs2.post(`/api/boqs/${boqId}/reprice/preview`);
        if (p.changedItems !== 0) throw new Error(`bộ giá không đổi mà có ${p.changedItems} dòng đổi giá`);
        return p;
      });
      log.ok(`phân tích đơn giá: ${ok} dòng thiết bị`);
      await save({ analysisDone: true, analysisLines: ok });
    }

    // ---- 5. hạng mục chung khớp tổng chi phí trực tiếp
    if (!wip.plugDone) {
      sheet = await qs2.get(`/api/boqs/${boqId}/sheet?limit=1`);
      const rest = Math.round(direct - sheet.totalAmount);
      const gNo = String(L.TYPES[gen.type].length + 1);
      await sim.step(log, `qs2 thêm hạng mục chung ${L.fmt(rest)} đ để khớp chi phí trực tiếp ${L.fmt(direct)}`, () => qs2.post(`/api/boqs/${boqId}/items/batch`, {
        baseRevision: sheet.contentRevision, deletes: [], upserts: [
          L.rowInput({ key: 'chung', parentKey: null, itemNo: gNo, itemType: 'SECTION', description: 'Hạng mục chung', sort: 9000 }, uomIdOf),
          L.rowInput({ key: 'chung1', parentKey: 'chung', itemNo: `${gNo}.1`, itemType: 'WORK', description: 'Chi phí xây dựng nhà tạm, lán trại, biện pháp thi công, an toàn lao động (mô phỏng)',
            uom: 'LS', qty: 1, price: Math.max(rest, 1_000_000), sort: 9001, workCode: 'HT.CHUNG.01' }, uomIdOf)] }), { required: true });
      await save({ plugDone: true });
    }
    sheet = await qs2.get(`/api/boqs/${boqId}/sheet`);
    const works = sheet.rows.filter(x => x.itemType !== 'SECTION');
    log.ok(`BOQ dự thầu ${sheet.boqNo}: ${sheet.rows.length} dòng (${works.length} công tác), tổng trực tiếp ${L.fmt(sheet.totalAmount)} đ (mục tiêu ${L.fmt(direct)})`);
    if (Math.abs(sheet.totalAmount - direct) > direct * 0.01) log.fail('tổng BOQ lệch mục tiêu > 1%', `${sheet.totalAmount} vs ${direct}`);

    // ---- 6. kiểm tra QS (chỉ đọc)
    await sim.step(log, 'qs1 chạy kiểm tra QS (chỉ đọc)', async () => {
      const q = await qs1.get(`/api/boqs/${boqId}/qs-review?suggestNorms=true`);
      const by = {};
      for (const it of q.items ?? []) by[it.code] = (by[it.code] ?? 0) + 1;
      log.ok(`kiểm tra QS: ${(q.items ?? []).length} mục (${JSON.stringify(by)}), ${q.lines} dòng, ${q.analysedLines} dòng có phân tích`);
      return q;
    });

    // ---- 7. phương án B (tối ưu chi phí) + so sánh
    if (!wip.variantBBoqId) {
      const fB = await sim.step(log, 'qs2 thêm phương án B (sao chép A, tối ưu giá vật liệu)', () => qs2.post(`/api/estimate-files/${wip.fileId}/variants`,
        { variantCode: 'B', variantName: 'Phương án B – tối ưu vật liệu', copyFromBoqId: boqId }));
      if (fB) {
        const bId = fB.versions.find(v => v.variantCode === 'B').boqId;
        const shB = await qs2.get(`/api/boqs/${bId}/sheet`);
        const change = shB.rows.filter(x => x.itemType === 'WORK' && x.priceSource !== 'ANALYSIS' && x.quantitySource !== 'TAKEOFF').filter((_, i) => i % 15 === 3);
        await sim.step(log, `phương án B: giảm 3% đơn giá ${change.length} dòng`, () => qs2.post(`/api/boqs/${bId}/items/batch`, { baseRevision: shB.contentRevision, deletes: [],
          upserts: change.map(x => L.editRow(x, { unitPrice: Math.round(x.unitPrice * 0.97) })) }));
        await save({ variantBBoqId: bId });
        await sim.step(log, 'so sánh phương án A ↔ B', async () => {
          const c = await qs2.get(`/api/boqs/${boqId}/compare/${bId}`);
          if (c.changed !== change.length) throw new Error(`so sánh: ${c.changed} dòng thay đổi, kỳ vọng ${change.length}`);
          log.ok(`so sánh A ↔ B: ${c.changed} dòng thay đổi, ${c.same} giữ nguyên, chênh ${L.fmt(c.deltaTotal)} đ`);
          return c;
        });
      }
    }

    // ---- 8. trình duyệt phiên bản A (ESTIMATE_VERSION)
    let review = await qs2.get(`/api/boqs/${boqId}/review`);
    if (review.status !== 'APPROVED') {
      if (review.status !== 'PENDING_APPROVAL')
        review = await sim.step(log, 'qs2 trình duyệt phiên bản dự toán dự thầu (ESTIMATE_VERSION)', () => qs2.post(`/api/boqs/${boqId}/submit-review`,
          { note: `Trình duyệt dự toán dự thầu ${plan.name} – tổng trực tiếp ${L.fmt(sheet.totalAmount)} đ` }), { required: true });
      await sim.step(log, `duyệt phiên bản (qs1${sheet.totalAmount >= 50e9 ? ' → pgd' : ''})`, () => sim.approveAll(review.reviewInstanceId), { required: true });
      review = await qs2.get(`/api/boqs/${boqId}/review`);
    }
    if (review.status !== 'APPROVED') throw new Error(`phiên bản chưa duyệt: ${review.status}`);
    log.ok(`phiên bản ${sheet.boqNo} đã duyệt bởi ${review.approvedByName}, tổng ${L.fmt(review.approvedTotal)}, toàn vẹn: ${review.integrity}`);
    await sim.step(log, 'sửa phiên bản đã duyệt phải bị chặn', async () => {
      const h = await qs2.get(`/api/boqs/${boqId}/sheet?limit=1`);
      const r = await qs2.raw('POST', `/api/boqs/${boqId}/items/batch`, { baseRevision: h.contentRevision, deletes: [], upserts: [L.editRow(works[0], { quantity: works[0].quantity + 1 })] });
      if (r.status < 400) throw new Error(`phiên bản đã duyệt vẫn sửa được (${r.status})`);
      return r.status;
    });

    // ---- 9. lần tính dự toán dự thầu + duyệt COST_ESTIMATE
    if (!wip.estimateId) {
      const e = await sim.step(log, 'qs2 tính dự toán dự thầu (chi phí chung 8,5%, lợi nhuận 6% – mô phỏng; VAT 10%)', () => qs2.post('/api/estimates',
        { boqId, estimateType: 'TENDER', overheadPct: 8.5, profitPct: 6, vatPct: VAT }), { required: true });
      await save({ estimateId: e.id, estimateNo: e.estimateNo });
    }
    let est = await qs2.get(`/api/estimates/${wip.estimateId}`);
    if (est.status !== 'APPROVED') {
      if (!est.workflowInstanceId || est.status === 'DRAFT')
        est = await sim.step(log, 'qs2 trình duyệt dự toán (COST_ESTIMATE)', () => qs2.post(`/api/estimates/${wip.estimateId}/submit`, { note: 'Trình duyệt dự toán dự thầu (mô phỏng)' }), { required: true });
      await sim.step(log, `duyệt dự toán ${est.estimateNo} (qs1${est.totalAmount >= 50e9 ? ' → gd' : ''})`, () => sim.approveAll(est.workflowInstanceId), { required: true });
      est = await qs2.get(`/api/estimates/${wip.estimateId}`);
    }
    log.ok(`dự toán ${est.estimateNo}: trực tiếp ${L.fmt(est.directCost)}, chung ${L.fmt(est.overheadAmount)}, LN ${L.fmt(est.profitAmount)}, VAT ${L.fmt(est.vatAmount)} → tổng ${L.fmt(est.totalAmount)} (${est.status})`);
    if (Math.abs(est.totalAmount - plan.value) > plan.value * 0.02) log.fail('tổng dự toán dự thầu lệch giá trị dự án > 2%', `${est.totalAmount} vs ${plan.value}`);

    // ---- 10. báo cáo, tổng hợp tài nguyên, xuất Excel
    await sim.step(log, 'xem báo cáo dự toán (bảng tổng hợp kinh phí)', async () => {
      const r = await qs1.get(`/api/estimates/${est.id}/report`);
      return r;
    });
    await sim.step(log, 'tổng hợp tài nguyên vật liệu', async () => {
      const r = await qs1.get(`/api/estimates/${est.id}/resources?type=MATERIAL&groupBy=all`);
      const rows = (r.groups ?? []).flatMap(g => g.rows);
      const rec = (r.reconciliation ?? []).find(x => x.componentType === 'MATERIAL');
      log.ok(`tổng hợp tài nguyên: ${rows.length} thiết bị/vật liệu từ phân tích, ${L.fmt(rows.reduce((a, x) => a + x.amount, 0))} đ; đối chiếu phân tích chênh ${rec?.difference ?? '?'}; dòng giá tay ${L.fmt(r.manualLinesAmount)} đ`);
      if (rec && rec.difference !== 0) throw new Error(`tổng hợp tài nguyên lệch phân tích ${rec.difference}`);
      return r;
    });
    await sim.step(log, 'xuất Excel dự toán (FULL) từ máy chủ', async () => {
      const r = await qs2.raw('GET', `/api/estimates/${est.id}/export?format=xlsx&report=FULL`);
      if (r.status !== 200 || !r.bin || r.bin.subarray(0, 2).toString() !== 'PK') throw new Error(`xuất Excel: ${r.status} ${JSON.stringify(r.json?.error ?? '')}`);
      return r.bin.length;
    });

    // ---- 11. kịch bản giá
    const scen = { ...(wip.scenarios ?? {}) };
    for (const [type, s] of Object.entries(SCEN)) {
      if (scen[type]) continue;
      const sc = await sim.step(log, `qs2 lập kịch bản giá ${type}`, () => qs2.post(`/api/tenders/${prj.tenderId}/pricing-scenarios`, { scenarioName: s.name, scenarioType: type,
        estimateId: est.id, lines: [], companyOverheadPct: s.oh, contingencyPct: s.cont, insurancePct: s.ins, profitPct: s.profit, vatPct: VAT,
        commercialDiscountPct: s.disc, note: 'Tỷ lệ mô phỏng theo chính sách giá nội bộ' }));
      if (sc) { scen[type] = { id: sc.id, bidPrice: sc.figures.bidPrice, totalCost: sc.figures.totalCost, marginPct: sc.figures.marginPct }; await save({ scenarios: scen }); }
    }
    for (const [t, s] of Object.entries(scen)) log.ok(`kịch bản ${t}: giá dự thầu ${L.fmt(s.bidPrice)} (biên ${s.marginPct}%)`);
    if (scen.TARGET && Math.abs(scen.TARGET.bidPrice - plan.value) > plan.value * 0.01) log.fail('kịch bản TARGET lệch giá trị dự án > 1%', `${scen.TARGET.bidPrice} vs ${plan.value}`);

    // ---- 12. giá sàn nội bộ (BID_FLOOR)
    let floor = wip.floor;
    if (!floor && scen.COMPETITIVE) {
      const amount = Math.round(scen.COMPETITIVE.bidPrice * 0.98 / 1e6) * 1e6;
      const ov = await sim.step(log, `qs1 đề xuất giá sàn nội bộ ${L.fmt(amount)} (gồm VAT)`, () => qs1.post(`/api/tenders/${prj.tenderId}/bid-floor`, {
        amount, basis: `Giá thành nội bộ ${L.fmt(scen.COMPETITIVE.totalCost)} + biên tối thiểu (mô phỏng)`, scenarioId: scen.COMPETITIVE.id }));
      if (ov?.pending) {
        await sim.step(log, `duyệt giá sàn (pgd${amount >= 100e9 ? ' → gd' : ''})`, () => sim.approveAll(ov.pending.workflowInstanceId));
        const now = await qs1.get(`/api/tenders/${prj.tenderId}/bid-floor`);
        floor = { id: ov.pending.id, amount, status: now.current?.id === ov.pending.id ? 'APPROVED' : (now.pending?.status ?? 'UNKNOWN') };
        await save({ floor });
        log.ok(`giá sàn ${L.fmt(amount)}: ${floor.status}`);
      }
    }

    await sim.updateState(s => {
      s.projects[code].bidEstimate = { id: est.id, estimateNo: est.estimateNo, fileId: wip.fileId, fileNo: wip.fileNo, boqId, boqNo: sheet.boqNo, variantBBoqId: wip.variantBBoqId ?? null,
        directCost: est.directCost, total: est.totalAmount, lines: works.length, scenarios: scen, recommendedScenarioId: scen.TARGET?.id ?? null,
        bidPrice: scen.TARGET?.bidPrice ?? est.totalAmount, floor: floor ?? null };
    });
    log.ok(`ghi bidEstimate: dự toán #${est.id}, tổng ${L.fmt(est.totalAmount)}, giá đề xuất ${L.fmt(scen.TARGET?.bidPrice ?? 0)}`);
  },
};
