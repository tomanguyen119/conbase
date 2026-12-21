/*
 * Phase 12 – Tài chính, chi phí, kế toán BỔ SUNG (sau phase 08): phủ các màn hình còn trống.
 *   node sim/run.cjs 12-taichinh-bosung P01,P02,P03,P04,P05
 *
 * THEO DỰ ÁN (mỗi dự án):
 *   - ảnh chụp lợi nhuận (fin.ProfitSnapshot), quét bất thường chi phí + xử lý cảnh báo (fin.CostAnomaly)
 *   - dự báo chi phí còn lại theo WBS × mã chi phí (fin.CostForecast)
 *   - kịch bản dòng tiền của dự án + so sánh với kế hoạch gốc (fin.CashflowScenario / ...Adjustment)
 *   - phiếu thu CĐT chuyển thừa + hoàn trả phần thừa (pay.ReceiptRefund)
 *   - biên bản kiểm kê quỹ tiền mặt mẫu 08a-TT, đếm theo mệnh giá (pay.CashCount / CashCountLine)
 *   - kiểm kê tài sản – thiết bị tại công trường (eqp.AssetCount / AssetCountLine)
 *   - mở lại quyết toán chi phí dự án (có duyệt) → phân bổ chi phí chung vào WBS (fin.CostAllocation / ...Line) → quyết toán lại (có duyệt)
 * CẤP CÔNG TY (một lần, do dự án đến sau cùng nhận làm – khi mọi dự án đã qua phase 08 và đã phân bổ xong):
 *   - tỷ giá ngoại tệ (gl.ExchangeRate), lịch kiểm kê quỹ định kỳ (pay.CashCountSchedule), ủy quyền phê duyệt trong kỳ nghỉ (wf.ApprovalDelegation)
 *   - kiểm kê kho thiết bị trung tâm, trích khấu hao tháng 11/2026 (eqp.DepreciationRun / Depreciation / DepreciationAllocation),
 *     thanh lý máy cũ (eqp.Disposal), phân loại lại dài hạn B01 (gl.StatementReclass), kết chuyển tạm tính đến hôm nay (gl.Closing)
 *
 * ĐỌC  state.finance.bankAccounts (phase 00), state.projectPlan[].investorPartnerId, state.projects[code]: projectId, projectCode, warehouseId,
 *      centralWarehouseId, settlements.costSettlement{id,status} (phase 08), gl.cashflow (dấu hiệu phase 08 đã xong)
 * GHI  state.projects[code].p12 = { snapshotDate, anomalies, forecasts, scenario, refund, cashCount, assetCount, reopen, allocations, allocDone, resettle, findings }
 *      state.p12company = { fx, schedule, delegations, oldAsset, centralCount, depreciation, disposal, reclass, closing, done }
 * NGƯỜI LÀM: kt1/kt2 lập chứng từ kế toán; ktt xem trước / xử lý cảnh báo; quy trình duyệt theo sim.approveAll (người trình ≠ người duyệt);
 *            kho1/kho2 (quản lý thiết bị) kiểm kê / thanh lý tài sản. Không dùng admin.
 * KHÔNG LÀM: fin.ApInvoice / pur.Delivery / fin.SupplierPaymentRequestItem – phase 06/08 tạo khi chạy lại (đề nghị thanh toán NCC theo hóa đơn).
 * DỮ LIỆU MÔ PHỎNG: số tiền, tỷ giá, mệnh giá đếm quỹ là giả lập để kiểm thử.
 */
const fs = require('fs');
const path = require('path');
const sim = require('../lib.cjs');

const ORDER = { P01: 1, P02: 2, P03: 3, P04: 4, P05: 5, P06: 6, P07: 7, P08: 8, P09: 9, P10: 10 };
const addDays = (s, n) => { const d = new Date(s + 'T00:00:00Z'); d.setUTCDate(d.getUTCDate() + n); return d.toISOString().slice(0, 10); };
const fmt = n => Number(n ?? 0).toLocaleString('vi-VN');
const DENOMS = [500000, 200000, 100000, 50000, 20000, 10000, 5000, 2000, 1000, 500, 200];
const OUT_DIR = process.env.SIM_OUT ? path.resolve(process.env.SIM_OUT) : path.join(__dirname, '..', 'out');

/** Chia số tiền thành bảng mệnh giá (ưu tiên tờ lớn, giữ lại một ít tờ nhỏ cho giống thực tế). Phần lẻ < 200đ không đếm được → trả lại. */
function denominate(amount) {
  let rest = Math.round(amount);
  const lines = [];
  for (const d of DENOMS) {
    let q = Math.floor(rest / d);
    if (d >= 200000 && q > 20) q -= 10; // giữ 10 tờ cho mệnh giá nhỏ hơn
    if (q > 0) { lines.push({ denomination: d, quantity: q }); rest -= d * q; }
  }
  return { lines, remainder: rest };
}

module.exports = {
  key: '12-taichinh-bosung',
  needs: ['00-thietlap-taichinh', '03-trungthau-hopdong', '06-vattu-muahang-kho', '08-taichinh-ketoan'],
  async run(code, log) {
    const st = sim.state();
    const plan = st.projectPlan.find(p => p.code === code);
    const prj = st.projects[code];
    if (!prj?.projectId) throw new Error(`dự án ${code} chưa có projectId (phase 03)`);
    if (!st.finance?.bankAccounts) throw new Error('chưa chạy phase 00-thietlap-taichinh');
    const projectId = prj.projectId;
    const today = sim.today();
    const kt1 = sim.as('kt1'), kt2 = sim.as('kt2'), ktt = sim.as('ktt'), kho1 = sim.as('kho1'), kho2 = sim.as('kho2');
    const BIDV = st.finance.bankAccounts.BIDV.id, CASH = st.finance.bankAccounts.CASH.id;
    const out = { ...(prj.p12 ?? {}) };
    out.findings ??= [];
    const save = async () => sim.updateState(s => { s.projects[code].p12 = { ...s.projects[code].p12, ...out }; }); // giữ khóa do phần cấp công ty ghi (resettle)
    const bugFile = path.join(OUT_DIR, 'findings-12.jsonl');
    const finding = (title, extra = {}) => {
      if (!out.findings.includes(title)) out.findings.push(title);
      fs.appendFileSync(bugFile, JSON.stringify({ t: new Date().toISOString(), code, title, ...extra }) + '\n');
      log.ok(`PHÁT HIỆN: ${title}`);
    };
    const approve = async (instanceId, what) => {
      const inst = await sim.approveAll(instanceId, { maxRounds: 8 });
      const steps = inst.tasks.filter(t => t.status !== 'PENDING').map(t => `${sim.keyOfUserId(t.assigneeUserId) ?? t.assigneeName}:${t.status}`).join(' → ');
      log.ok(`duyệt ${what}: ${inst.status} [${steps}]`);
      if (inst.status !== 'APPROVED') throw new Error(`${what}: quy trình ${inst.status}`);
      return inst;
    };
    /** Thử bằng người có vai trò nghiệp vụ; 403 → ghi phát hiện, làm bằng người khác cũng có quyền (không phải admin). */
    const denied = new Set();
    async function byRole(first, second, what, fn) {
      if (denied.has(first.key + what)) return { r: await fn(second), by: second.key };
      try { return { r: await fn(first), by: first.key }; }
      catch (e) {
        if (e.status !== 403) throw e;
        denied.add(first.key + what);
        finding(`${first.key} (${first.user.title}) không có quyền: ${what} – ${e.apiMessage}`, { url: e.url, method: e.method, severity: 'Thấp' });
        return { r: await fn(second), by: second.key };
      }
    }

    // ============ 1. Lợi nhuận dự án: ảnh chụp + bất thường chi phí ========================================================================
    await sim.step(log, 'ảnh chụp lợi nhuận dự án (kt2)', async () => {
      if (out.snapshotDate === today) return;
      const s = await kt2.post(`/api/projects/${projectId}/profit-snapshots`);
      out.snapshotDate = today;
      out.snapshot = { id: s.id, eac: s.estimateAtCompletion, rac: s.revenueAtCompletion, profit: s.projectedProfit, margin: s.marginPct };
      await save();
      log.ok(`snapshot: doanh thu hoàn thành ${fmt(s.revenueAtCompletion)}, EAC ${fmt(s.estimateAtCompletion)}, lãi dự kiến ${fmt(s.projectedProfit)} (${s.marginPct}%)`);
    });
    await sim.step(log, 'quét bất thường chi phí (kt2) + KTT xác nhận / xử lý cảnh báo', async () => {
      const scan = await kt2.post(`/api/projects/${projectId}/cost-anomalies/scan`);
      const list = await ktt.get(`/api/projects/${projectId}/cost-anomalies?pageSize=50`);
      out.anomalies = { found: scan.found, new: scan.new, rules: scan.rulesRun, total: list.total ?? list.items.length, decided: out.anomalies?.decided ?? [] };
      const open = list.items.filter(a => a.status === 'OPEN' && !out.anomalies.decided.includes(a.id));
      for (const [i, a] of open.slice(0, 2).entries()) {
        const status = i === 0 ? 'ACKNOWLEDGED' : 'RESOLVED';
        const note = i === 0 ? 'Đã ghi nhận, giao QS rà soát chi phí với GĐDA (mô phỏng)' : 'Đã kiểm tra chứng từ gốc – chi phí đúng thực tế, điều chỉnh dự báo (mô phỏng)';
        await ktt.post(`/api/cost-anomalies/${a.id}/status`, { status, note, rowVersion: a.rowVersion });
        out.anomalies.decided.push(a.id);
      }
      await save();
      log.ok(`bất thường: quét ${scan.rulesRun?.length ?? 0} quy tắc, tìm ${scan.found} (mới ${scan.new}); danh sách ${out.anomalies.total}; đã xử lý ${out.anomalies.decided.length}`);
      if (!out.anomalies.total) log.ok('không có cảnh báo bất thường (quy tắc không kích hoạt với dữ liệu hiện có)');
    });

    // ============ 2. Dự báo chi phí còn lại (ETC) ==============================================================================================
    await sim.step(log, 'dự báo chi phí còn lại theo WBS × mã chi phí', async () => {
      if (out.forecasts?.length) return;
      const cc = await kt1.get(`/api/projects/${projectId}/cost-control`);
      const rows = cc.rows.filter(r => r.budget > 0 && r.wbsItemId && r.costCodeId).sort((a, b) => b.budget - a.budget).slice(0, 4);
      if (!rows.length) { log.ok('không có dòng ngân sách WBS × mã chi phí'); return; }
      const res = [];
      for (const [k, r] of rows.entries()) {
        const factor = [1.05, 0.97, 1.12, 1.0][k];
        const remain = Math.max(0, r.budget - r.incurred);
        const etc = Math.round(remain * factor / 1000) * 1000;
        const body = { costCodeId: r.costCodeId, wbsItemId: r.wbsItemId, estimateToComplete: etc, method: 'MANUAL',
          note: `Dự báo còn lại ${r.wbsCode} – ${r.costName}: ${factor >= 1 ? 'tăng' : 'giảm'} ${Math.abs(Math.round((factor - 1) * 100))}% so với ngân sách còn lại (mô phỏng)` };
        const { by } = await byRole(sim.as('qs1'), kt1, 'lập dự báo chi phí còn lại (POST /api/projects/{id}/cost-forecasts, cần fin.budget.manage)',
          c => c.post(`/api/projects/${projectId}/cost-forecasts`, body));
        res.push({ wbs: r.wbsCode, costCode: r.costCode, etc, by });
      }
      out.forecasts = res; await save();
      log.ok(`dự báo: ${res.map(x => `${x.wbs}/${x.costCode} ${fmt(x.etc)}`).join('; ')}`);
    });

    // ============ 3. Kịch bản dòng tiền ==========================================================================================================
    await sim.step(log, 'kịch bản dòng tiền dự án (KTT) + so sánh kế hoạch gốc', async () => {
      if (!out.scenario) {
        const name = `${prj.projectCode}: CĐT chậm trả + giá vật tư tăng (mô phỏng)`;
        const ex = (await ktt.get('/api/cashflow/scenarios?includeArchived=true')).find(s => s.scenarioName === name);
        const sc = ex ?? await ktt.post('/api/cashflow/scenarios', {
          scenarioName: name, description: `Giả định rủi ro dòng tiền dự án ${prj.projectCode} – ${plan.name} (mô phỏng)`,
          adjustments: [
            { adjustmentType: 'CUSTOMER_DELAY', projectId, days: 15 + 15 * (ORDER[code] % 3), note: 'CĐT chậm giải ngân vốn (mô phỏng)' },
            { adjustmentType: 'MATERIAL_PRICE', projectId, percent: 5 + ORDER[code], note: 'Giá thép, xi măng tăng (mô phỏng)' },
            { adjustmentType: 'EXTRA_COST', projectId, amount: Math.round(plan.value * 0.01 / 1e6) * 1e6, effectiveDate: addDays(today, 45), note: 'Chi phí phát sinh xử lý nền (mô phỏng)' },
          ],
        });
        out.scenario = { id: sc.id, name };
        await save();
      }
      const cmp = await ktt.get(`/api/cashflow/compare?scenarioId=${out.scenario.id}&horizonDays=90`);
      out.scenario.compare = { baseLowest: cmp.baseLowest, scenarioLowest: cmp.scenarioLowest, baseIn: cmp.baseIn, scenarioIn: cmp.scenarioIn, baseOut: cmp.baseOut, scenarioOut: cmp.scenarioOut };
      await save();
      log.ok(`kịch bản ${out.scenario.name}: thu 90 ngày ${fmt(cmp.baseIn)} → ${fmt(cmp.scenarioIn)}, chi ${fmt(cmp.baseOut)} → ${fmt(cmp.scenarioOut)}, số dư thấp nhất ${fmt(cmp.baseLowest)} → ${fmt(cmp.scenarioLowest)}`);
    });

    // ============ 4. Phiếu thu CĐT chuyển thừa + hoàn trả =========================================================================================
    await sim.step(log, 'phiếu thu CĐT chuyển thừa (kt2) + hoàn trả phần thừa (kt1)', async () => {
      if (out.refund?.refunded) return;
      const amount = Math.round(plan.value * 0.0005 / 1e5) * 1e5 + 25_000_000;
      if (!out.refund) {
        const ref = `FT26TT${String(projectId).padStart(3, '0')}${String(Date.now()).slice(-5)}`;
        const v = await kt2.post('/api/receipt-vouchers', { partnerId: plan.investorPartnerId, bankAccountId: BIDV, receiptDate: today, bankReference: ref,
          description: `${plan.investor} chuyển thừa so với hồ sơ thanh toán (mô phỏng)`, allocations: [], amount });
        out.refund = { voucherId: v.id, voucherNo: v.voucherNo, amount: v.amount };
        await save();
      }
      const back = Math.round(out.refund.amount * 0.8);
      const r = await kt1.post(`/api/receipt-vouchers/${out.refund.voucherId}/refund`, { amount: back, refundDate: today, reference: `HT${String(out.refund.voucherId).padStart(6, '0')}`,
        description: `Hoàn trả tiền chuyển thừa cho ${plan.investor}; phần còn lại cấn trừ đợt thanh toán sau (mô phỏng)` });
      out.refund.refunded = back; out.refund.unallocated = r.unallocated ?? null;
      await save();
      log.ok(`phiếu thu ${out.refund.voucherNo} ${fmt(out.refund.amount)} → hoàn trả ${fmt(back)}`);
    });

    // ============ 5. Kiểm kê quỹ tiền mặt – mẫu 08a-TT ===========================================================================================
    await sim.step(log, 'biên bản kiểm kê quỹ tiền mặt mẫu 08a-TT (kt2 lập, đếm theo mệnh giá)', async () => {
      if (out.cashCount) return;
      const date = addDays(today, -Math.max(0, 5 - (ORDER[code] ?? 5)));
      const shortage = code === 'P03' ? 50_000 : 0;
      let c, last;
      for (let attempt = 0; attempt < 3 && !c; attempt++) {
        const book = await kt2.get(`/api/bank-accounts/${CASH}/book?from=${date}&to=${date}`);
        const { lines, remainder } = denominate(book.closingBalance - shortage);
        const diff = shortage + remainder;
        const r = await kt2.raw('POST', '/api/cash-counts', { bankAccountId: CASH, countDate: date, actualAmount: null, lines,
          members: `Bà ${ktt.user.fullName} – Kế toán trưởng\nBà ${kt2.user.fullName} – Kế toán tổng hợp\nÔng ${kt1.user.fullName} – Kế toán thanh toán (kiêm thủ quỹ)`,
          cashierName: kt1.user.fullName,
          reason: diff ? `Thiếu ${fmt(diff)} đồng: ${shortage ? 'chi tạm ứng công tác phí chưa có chứng từ' : 'tiền lẻ dưới 200 đồng không đếm được'} (mô phỏng)` : null,
          conclusion: diff ? 'Thủ quỹ bổ sung chứng từ / nộp bù trong 3 ngày (mô phỏng)' : 'Tồn quỹ thực tế khớp sổ quỹ (mô phỏng)' });
        if (r.status < 300) c = r.json.data; else last = r;
      }
      if (!c) throw new sim.SimError(last.status, last.json?.error?.code, last.json?.error?.message, 'POST', '/api/cash-counts');
      out.cashCount = { id: c.id, no: c.countNo, date, book: c.bookBalance, actual: c.actualAmount, form: c.formCode ?? null, lines: (c.lines ?? []).length };
      await save();
      log.ok(`kiểm kê quỹ ${c.countNo} ngày ${date}: sổ ${fmt(c.bookBalance)}, thực tế ${fmt(c.actualAmount)}, ${(c.lines ?? []).length} mệnh giá`);
    });

    // ============ 6. Kiểm kê tài sản – thiết bị tại công trường ===================================================================================
    await sim.step(log, 'kiểm kê thiết bị tại công trường (kho2 lập, hoàn thành)', async () => {
      if (out.assetCount?.status === 'COMPLETED') return;
      let c = out.assetCount?.id ? await kho2.get(`/api/asset-counts/${out.assetCount.id}`)
        : await kho2.post('/api/asset-counts', { countDate: today, warehouseId: null, projectId,
          members: `${kho2.user.fullName} – Thủ kho công trường; ${st.users[plan.site]?.fullName ?? 'Chỉ huy trưởng'} – Chỉ huy trưởng; ${kt2.user.fullName} – Kế toán`,
          note: `Kiểm kê thiết bị cuối năm tại công trường ${prj.projectCode} (mô phỏng)` });
      out.assetCount = { id: c.id, no: c.countNo, status: c.status }; await save();
      if (!c.lines.length) { log.ok('không có thiết bị tại công trường'); return; }
      for (const [i, l] of c.lines.entries()) {
        if (l.result) continue;
        const changed = code === 'P02' && i === 0;
        c = await kho2.put(`/api/asset-counts/${c.id}/lines/${l.id}`, { result: 'FOUND', actualCondition: changed ? 'MAINTENANCE' : null,
          note: changed ? 'Đang bảo dưỡng định kỳ tại chỗ, chưa cập nhật sổ (mô phỏng)' : 'Có mặt, hoạt động bình thường (mô phỏng)' });
      }
      c = await kho2.post(`/api/asset-counts/${c.id}/complete`, { conclusion: 'Thiết bị đủ theo sổ (mô phỏng)', rowVersion: c.rowVersion });
      for (const l of c.lines.filter(x => x.result === 'FOUND' && x.actualCondition && x.actualCondition !== x.expectedCondition && !x.resolvedAction))
        c = await kho2.post(`/api/asset-counts/${c.id}/lines/${l.id}/resolve`, { action: 'NO_ACTION', warehouseId: null, note: 'Bảo dưỡng tại chỗ trong ngày, giữ nguyên tình trạng đang sử dụng (mô phỏng)' });
      out.assetCount = { id: c.id, no: c.countNo, status: c.status, lines: c.lines.length };
      await save();
      log.ok(`kiểm kê tài sản ${c.countNo}: ${c.lines.length} thiết bị, ${c.status}`);
    });

    // ============ 7. Mở lại quyết toán chi phí → phân bổ chi phí chung vào WBS ====================================================================
    const cs = prj.settlements?.costSettlement;
    await sim.step(log, 'mở lại quyết toán chi phí dự án để phân bổ chi phí chung (kt2 đề nghị → duyệt)', async () => {
      if (out.reopen?.status === 'REOPENED' || out.allocDone) return;
      if (!cs?.id) { out.reopen = { status: 'NONE' }; await save(); return; }
      // quyết toán cả dự án đang hiệu lực – phase khác (11) có thể đã mở lại và quyết toán lại, nên tìm qua API chứ không theo id của phase 08
      const ov = await kt2.get(`/api/projects/${projectId}/cost-settlements`);
      const whole = ov.items.filter(x => x.wbsItemId == null);
      const live = whole.find(x => ['APPROVED', 'REOPEN_PENDING', 'PENDING_REOPEN'].includes(x.status)) ?? whole.find(x => x.status === 'REOPENED') ?? { id: cs.id };
      let d = await kt2.get(`/api/cost-settlements/${live.id}`);
      let h = d.head ?? d;
      const csId = h.id;
      if (h.status === 'APPROVED') {
        d = await kt2.post(`/api/cost-settlements/${csId}/reopen`, { reason: 'Còn chi phí chung (phí ngân hàng, chi phí công trường, thiết bị) chưa phân bổ vào hạng mục WBS – mở lại để phân bổ rồi quyết toán lại (mô phỏng)', rowVersion: h.rowVersion });
        h = d.head ?? d;
      }
      if (h.status === 'REOPEN_PENDING' || h.status === 'PENDING_REOPEN' || (h.workflowInstanceId && h.status !== 'REOPENED')) {
        const inst = (await kt2.get(`/api/cost-settlements/${csId}`)); const hh = inst.head ?? inst;
        await approve(hh.reopenInstanceId ?? hh.workflowInstanceId, `mở lại quyết toán chi phí ${hh.settlementNo}`);
        h = (await kt2.get(`/api/cost-settlements/${csId}`)).head ?? h;
      }
      out.reopen = { id: csId, no: h.settlementNo, status: h.status };
      await save();
      log.ok(`quyết toán ${h.settlementNo}: ${h.status}`);
      if (h.status !== 'REOPENED') throw new Error(`quyết toán ${h.settlementNo} chưa được mở lại (${h.status})`);
    });
    await sim.step(log, 'phân bổ chi phí chung vào hạng mục WBS (kt2: theo tỷ lệ, theo giá trị, phân bổ theo ngân sách)', async () => {
      if (out.allocDone) return;
      if (out.reopen?.status !== 'REOPENED' && out.reopen?.status !== 'NONE') throw new Error('quyết toán chưa mở lại – không phân bổ được');
      out.allocations ??= [];
      const pre = await kt2.post(`/api/projects/${projectId}/cost-allocation/spread`, { basis: 'BUDGET', sourceTypes: null, onlyIndirect: false, fromDate: null, toDate: null, wbsItemIds: null, reason: null, apply: false });
      const targets = [...pre.targets].sort((a, b) => b.weight - a.weight).slice(0, 3);
      if (!targets.length) throw new Error('không có hạng mục WBS nhận phân bổ');
      const srcs = (await kt2.get(`/api/projects/${projectId}/cost-allocation/sources`)).filter(s => s.posted && s.unallocatedIncurred > 0 && s.activeVersionNo == null);
      const pick = (types, n) => srcs.filter(s => types.includes(s.sourceType) && !out.allocations.some(a => a.sourceType === s.sourceType && a.sourceId === s.sourceId)).slice(0, n);
      // (a) theo tỷ lệ %: chi phí công trường (yêu cầu thanh toán chi phí)
      for (const s of pick(['EXPENSE', 'CASH_VOUCHER'], 1)) {
        const tw = targets.reduce((a, t) => a + t.weight, 0);
        const pct = targets.map(t => Math.round(t.weight * 10000 / tw) / 100);
        pct[0] = Math.round((100 - pct.slice(1).reduce((a, x) => a + x, 0)) * 100) / 100;
        const r = await kt2.post(`/api/projects/${projectId}/cost-allocation`, { sourceType: s.sourceType, sourceId: s.sourceId, method: 'RATIO', reason: null, expectedVersionNo: null,
          lines: targets.map((t, i) => ({ wbsItemId: t.wbsItemId, costCodeId: null, basisValue: pct[i], note: `${pct[i]}% theo tỷ trọng ngân sách (mô phỏng)` })) });
        out.allocations.push({ sourceType: s.sourceType, sourceId: s.sourceId, no: s.sourceNo, method: 'RATIO', version: r.source.activeVersionNo });
        await save();
      }
      // (b) theo giá trị: một chứng từ nghiệm thu / chi phí chia đúng số tiền cho 2 hạng mục
      for (const s of pick(['ACCEPTANCE', 'EXPENSE', 'PO'], 1)) {
        const det = await kt2.get(`/api/projects/${projectId}/cost-allocation/sources/${s.sourceType}/${s.sourceId}`);
        const amount = det.source.incurred !== 0 ? det.source.incurred : det.source.committed;
        if (!(amount > 0) || targets.length < 2) continue;
        const a1 = Math.round(amount * 0.6 * 10000) / 10000; const a2 = Math.round((amount - a1) * 10000) / 10000;
        const r = await kt2.post(`/api/projects/${projectId}/cost-allocation`, { sourceType: s.sourceType, sourceId: s.sourceId, method: 'VALUE', reason: null, expectedVersionNo: null,
          lines: [{ wbsItemId: targets[0].wbsItemId, costCodeId: null, basisValue: a1, note: 'Phần thi công hạng mục chính (mô phỏng)' },
                  { wbsItemId: targets[1].wbsItemId, costCodeId: null, basisValue: a2, note: 'Phần phụ trợ (mô phỏng)' }] });
        out.allocations.push({ sourceType: s.sourceType, sourceId: s.sourceId, no: s.sourceNo, method: 'VALUE', amount, version: r.source.activeVersionNo });
        await save();
      }
      // (c) phân bổ chi phí chung còn lại (thiết bị, phí ngân hàng) theo ngân sách hạng mục
      const sp = await kt2.post(`/api/projects/${projectId}/cost-allocation/spread`, { basis: 'BUDGET', sourceTypes: ['EQUIPMENT', 'CASH_VOUCHER'], onlyIndirect: false, fromDate: null, toDate: null,
        wbsItemIds: null, reason: 'Phân bổ chi phí máy và phí ngân hàng chung theo ngân sách hạng mục (mô phỏng)', apply: true });
      for (const x of sp.sources.filter(x => x.result === 'ALLOCATED')) out.allocations.push({ sourceType: x.sourceType, sourceId: x.sourceId, no: x.sourceNo, method: 'FACTOR', amount: x.amount });
      out.allocDone = true;
      await save();
      log.ok(`phân bổ: ${out.allocations.map(a => `${a.sourceType} ${a.no ?? a.sourceId} (${a.method})`).join('; ')}; spread bỏ qua ${sp.skipped}`);
    });

    // ============ 8. Cấp công ty (người đến sau cùng làm) + quyết toán lại ========================================================================
    await sim.step(log, 'cấp công ty: tỷ giá, lịch kiểm kê quỹ, ủy quyền, khấu hao, thanh lý, phân loại B01, kết chuyển', async () => {
      const claimed = await sim.updateState(s => {
        s.p12company ??= {};
        const c = s.p12company;
        if (c.done) return 'done';
        if (c.claim && c.claim.code !== code && Date.now() - c.claim.at < 20 * 60e3) return 'busy';
        const pending = Object.entries(s.projects).filter(([, p]) => p.projectId && p.gl?.cashflow && !p.p12?.allocDone).map(([k]) => k);
        if (pending.length) return `chờ ${pending.join(',')}`;
        c.claim = { code, at: Date.now() };
        return 'mine';
      });
      if (claimed !== 'mine') { log.ok(`cấp công ty: ${claimed === 'done' ? 'đã làm' : claimed === 'busy' ? 'dự án khác đang làm' : claimed}`); return; }
      try { await companyLevel(log, { today, kt1, kt2, ktt, kho1, kho2, approve, byRole, finding }); }
      finally { await sim.updateState(s => { delete s.p12company.claim; }); }
    });
    await sim.step(log, 'quyết toán lại chi phí dự án sau phân bổ (kt2 lập → duyệt)', async () => {
      out.resettle = sim.state().projects[code].p12?.resettle ?? out.resettle; // có thể do dự án nhận phần cấp công ty làm thay
      if (out.resettle?.status === 'APPROVED' || out.reopen?.status === 'NONE' || !out.allocDone) return;
      const company = sim.state().p12company ?? {};
      if (!company.done) { log.ok('chờ phần cấp công ty (trích khấu hao vào dự án) xong mới quyết toán lại – dự án làm sau cùng sẽ quyết toán lại'); return; }
      out.resettle = await resettle(code, kt2, approve);
      await save();
    });

    await save();
    log.ok(`phase 12 ${code}: ${out.findings.length} phát hiện`);
  },
};

/** Quyết toán lại chi phí cả dự án (sau khi mở lại + phân bổ): kt2 lập nháp → trình → duyệt theo COST_SETTLEMENT. */
async function resettle(code, kt2, approve) {
  const prj = sim.state().projects[code];
  const cur = prj.p12?.resettle;
  let d = cur?.id ? await kt2.get(`/api/cost-settlements/${cur.id}`)
    : await kt2.post(`/api/projects/${prj.projectId}/cost-settlements`, { wbsItemId: null, asOfDate: sim.today(), note: 'Quyết toán lại chi phí sau khi phân bổ chi phí chung và trích khấu hao thiết bị (mô phỏng)' });
  let h = d.head ?? d;
  await sim.updateState(s => { s.projects[code].p12 = { ...s.projects[code].p12, resettle: { id: h.id, no: h.settlementNo, status: h.status } }; });
  if (h.status === 'DRAFT') { d = await kt2.post(`/api/cost-settlements/${h.id}/submit`, { rowVersion: h.rowVersion }); h = d.head ?? d; }
  if (h.status === 'PENDING_APPROVAL') await approve(h.workflowInstanceId, `quyết toán lại chi phí ${h.settlementNo}`);
  h = (await kt2.get(`/api/cost-settlements/${h.id}`)).head;
  return { id: h.id, no: h.settlementNo, status: h.status, incurred: h.incurred };
}

async function companyLevel(log, { today, kt1, kt2, ktt, kho1, kho2, approve, byRole, finding }) {
  const st = sim.state();
  const C = { ...(st.p12company ?? {}) };
  delete C.claim;
  const save = () => sim.updateState(s => { s.p12company = { ...s.p12company, ...C }; });
  const CASH = st.finance.bankAccounts.CASH.id;
  const central = Object.values(st.projects).find(p => p.centralWarehouseId)?.centralWarehouseId ?? 1;

  await sim.step(log, 'tỷ giá ngoại tệ USD / EUR (kt2, mô phỏng)', async () => {
    if (C.fx?.length) return;
    const fx = await kt2.get(`/api/gl/fx?asOf=${today}`);
    const rates = [['USD', -7, 25_380], ['USD', 0, 25_415], ['EUR', -7, 26_690], ['EUR', 0, 26_745]]; // tỷ giá giả lập
    C.fx = [];
    for (const [cur, off, rate] of rates) {
      const d = addDays(today, off);
      const ex = fx.rates.find(r => r.currencyCode === cur && r.rateDate === d);
      const r = ex ?? await kt2.put('/api/gl/fx/rates', { currencyCode: cur, rateDate: d, rate, note: 'Tỷ giá mua chuyển khoản tham khảo (mô phỏng)' });
      C.fx.push({ id: r.id, cur, date: d, rate: r.rate ?? rate });
    }
    await save();
    log.ok(`tỷ giá: ${C.fx.map(x => `${x.cur} ${x.date} ${fmt(x.rate)}`).join('; ')}`);
  });
  await sim.step(log, 'lịch kiểm kê quỹ tiền mặt định kỳ hằng tháng (KTT)', async () => {
    if (C.schedule) return;
    const cur = (await ktt.get('/api/cash-counts/schedules')).find(x => x.bankAccountId === CASH);
    const r = await ktt.put(`/api/cash-counts/schedules/${CASH}`, { frequency: 'MONTHLY', responsibleUserId: kt1.id, isActive: true, effectiveFrom: '2026-12-01', rowVersion: cur?.rowVersion ?? null });
    C.schedule = { bankAccountId: CASH, frequency: r.frequency, responsible: r.responsibleName, due: r.dueStatus ?? null };
    await save();
    log.ok(`lịch kiểm kê quỹ ${r.accountCode}: ${r.frequency}, phụ trách ${r.responsibleName}`);
  });
  await sim.step(log, 'ủy quyền phê duyệt trong kỳ nghỉ Tết (TGĐ → Phó TGĐ; KTT → KT tổng hợp cho yêu cầu thanh toán chi phí)', async () => {
    if (C.delegations?.length) return;
    const pgd = sim.as('pgd'), gd = sim.as('gd');
    const list = [[gd, pgd, null, 40, 50, 'TGĐ nghỉ Tết'], [ktt, kt2, 'EXPENSE_REQUEST', 40, 47, 'KTT nghỉ phép']];
    C.delegations = [];
    for (const [from, to, docType, s, e, why] of list) {
      const mine = await from.get('/api/workflow/delegations?box=mine&pageSize=50');
      const ex = (mine.items ?? mine).find(x => x.toUserId === to.id && (x.documentType ?? null) === docType && x.isActive);
      const d = ex ?? await from.post('/api/workflow/delegations', { fromUserId: null, toUserId: to.id, documentType: docType, startDate: addDays(today, s), endDate: addDays(today, e) });
      C.delegations.push({ id: d.id, from: from.key, to: to.key, docType, start: d.startDate, end: d.endDate, why });
    }
    await save();
    log.ok(`ủy quyền: ${C.delegations.map(x => `${x.from}→${x.to} ${x.docType ?? 'mọi chứng từ'} ${x.start}..${x.end}`).join('; ')}`);
  });

  // ---- tài sản: máy cũ ở kho trung tâm → kiểm kê → khấu hao kỳ 11 → thanh lý ----
  await sim.step(log, 'kho trung tâm: máy trộn bê tông cũ (kho1 ghi sổ tài sản)', async () => {
    if (C.oldAsset) return;
    const name = 'Máy trộn bê tông 350L JZC350 cũ (mô phỏng)';
    const ex = (await kho1.get(`/api/equipment?search=${encodeURIComponent('JZC350')}&pageSize=20`)).items.find(e => e.equipmentName === name);
    const e = ex ?? await kho1.post('/api/equipment', { equipmentCode: null, equipmentName: name, equipmentType: 'MACHINE', model: 'JZC350', serialNo: 'SIM-JZC-2021-07', plateNo: null,
      ownershipType: 'OWNED', ownerPartnerId: null, purchaseDate: '2021-12-01', purchaseCost: 185_000_000, usefulLifeMonths: 60, residualValue: 10_000_000, warehouseId: central });
    C.oldAsset = { id: e.id, code: e.equipmentCode };
    await save();
    log.ok(`tài sản ${e.equipmentCode} ${name} – kho ${central}`);
  });
  await sim.step(log, 'kiểm kê tài sản kho trung tâm (kho1) – phát hiện máy trộn hỏng, cập nhật tình trạng', async () => {
    if (C.centralCount?.status === 'COMPLETED' && C.centralCount.resolved) return;
    let c = C.centralCount?.id ? await kho1.get(`/api/asset-counts/${C.centralCount.id}`)
      : await kho1.post('/api/asset-counts', { countDate: today, warehouseId: central, projectId: null,
        members: `${kho1.user.fullName} – Thủ kho trung tâm; ${kt2.user.fullName} – Kế toán tổng hợp`, note: 'Kiểm kê tài sản cố định cuối năm 2026 (mô phỏng)' });
    C.centralCount = { id: c.id, no: c.countNo, status: c.status }; await save();
    for (const l of c.lines.filter(x => !x.result)) {
      const old = l.equipmentId === C.oldAsset?.id;
      c = await kho1.put(`/api/asset-counts/${c.id}/lines/${l.id}`, { result: 'FOUND', actualCondition: old ? 'BROKEN' : null,
        note: old ? 'Hỏng hộp số, nứt thùng trộn – đề nghị thanh lý (mô phỏng)' : 'Có mặt (mô phỏng)' });
    }
    if (c.status !== 'COMPLETED') c = await kho1.post(`/api/asset-counts/${c.id}/complete`, { conclusion: 'Máy trộn JZC350 hư hỏng nặng – lập hồ sơ thanh lý (mô phỏng)', rowVersion: c.rowVersion });
    for (const l of c.lines.filter(x => x.actualCondition && x.actualCondition !== x.expectedCondition && !x.resolvedAction))
      c = await kho1.post(`/api/asset-counts/${c.id}/lines/${l.id}/resolve`, { action: 'CONDITION', warehouseId: null, note: 'Cập nhật tình trạng hỏng theo kiểm kê (mô phỏng)' });
    C.centralCount = { id: c.id, no: c.countNo, status: c.status, lines: c.lines.length, resolved: true };
    await save();
    log.ok(`kiểm kê ${c.countNo}: ${c.lines.length} tài sản, ${c.status}`);
  });
  await sim.step(log, 'trích khấu hao thiết bị kỳ 2026-11 (xem trước → trích, phân bổ vào dự án)', async () => {
    if (C.depreciation?.runId) return;
    const periods = await kho1.get('/api/equipment-depreciation/periods');
    const p = periods.find(x => x.periodCode === '2026-11');
    if (!p) throw new Error('không có kỳ 2026-11');
    const runs = await kho1.get('/api/equipment-depreciation?year=2026');
    const ex = runs.find(r => r.fiscalPeriodId === p.id && r.status === 'POSTED');
    let run = ex;
    let by = 'kho1';
    if (!run) {
      const body = { fiscalPeriodId: p.id, postToProjects: true, note: 'Trích khấu hao TSCĐ tháng 11/2026 – phân bổ theo ngày điều động (mô phỏng)' };
      const res = await byRole(kt2, kho1, 'trích khấu hao thiết bị (POST /api/equipment-depreciation, cần eqp.equipment.manage) – kế toán TSCĐ không trích được',
        async c => { const pv = await c.post('/api/equipment-depreciation/preview', body); log.ok(`xem trước khấu hao ${p.periodCode}: ${pv.lines.length} tài sản`); return c.post('/api/equipment-depreciation', body); });
      run = res.r; by = res.by;
    }
    const det = await kho1.get(`/api/equipment-depreciation/${run.run?.id ?? run.id}`);
    const head = det.run ?? det;
    C.depreciation = { runId: head.id, period: p.periodCode, assets: head.assetCount, total: head.totalAmount, toProjects: head.projectAmount, by };
    const catchUp = (det.lines ?? []).filter(l => l.openingAccumulated === 0 && l.amount > Math.ceil((l.purchaseCost - l.residualValue) / l.usefulLifeMonths) * 1.5);
    if (catchUp.length) finding(`Trích khấu hao kỳ ${p.periodCode} lần đầu dồn khấu hao bù từ ngày mua (${catchUp.map(l => `${l.equipmentCode} ${fmt(l.amount)}`).slice(0, 3).join(', ')}…) và phân bổ toàn bộ vào dự án đang dùng thiết bị trong kỳ – chi phí dự án bị đội lên bởi khấu hao các năm trước`, { severity: 'Trung bình' });
    await save();
    log.ok(`khấu hao ${p.periodCode}: ${head.assetCount} tài sản, ${fmt(head.totalAmount)} (vào dự án ${fmt(head.projectAmount)})`);
  });
  await sim.step(log, 'thanh lý máy trộn hỏng (kho1 lập biên bản, bán phế liệu)', async () => {
    if (C.disposal) return;
    let e = await kho1.get(`/api/equipment/${C.oldAsset.id}`);
    if (e.status === 'ACTIVE') e = await kho1.post(`/api/equipment/${C.oldAsset.id}/dispose`, { reason: 'Hư hỏng nặng sau kiểm kê, sửa chữa không hiệu quả (mô phỏng)', disposalDate: today, method: 'SCRAP',
      buyerPartnerId: null, proceeds: 12_000_000, disposalCost: 1_500_000, members: `${kho1.user.fullName} – Thủ kho; ${kt2.user.fullName} – Kế toán; ${ktt.user.fullName} – Kế toán trưởng` });
    C.disposal = { equipmentId: e.id, no: e.disposal?.disposalNo ?? null, bookValue: e.disposal?.bookValue ?? null };
    await save();
    log.ok(`thanh lý ${e.equipmentCode}: ${C.disposal.no}`);
  });

  // ---- quyết toán lại các dự án đã mở lại (sau khi khấu hao đã vào dự án) ----
  for (const [code, p] of Object.entries(sim.state().projects)) {
    if (!p.p12?.allocDone || p.p12?.reopen?.status !== 'REOPENED' || p.p12?.resettle?.status === 'APPROVED') continue;
    await sim.step(log, `quyết toán lại chi phí dự án ${code}`, async () => {
      const r = await resettle(code, kt2, approve);
      await sim.updateState(s => { s.projects[code].p12.resettle = r; });
      log.ok(`${code}: ${r.no} ${r.status} – phát sinh ${fmt(r.incurred)}`);
    });
  }

  await sim.step(log, 'phân loại lại phần dài hạn trên B01 (kt2)', async () => {
    if (C.reclass) return;
    const v = await kt2.get(`/api/gl/statements/b01/reclass?asOf=${today}`);
    const lines = v.lines.filter(l => l.shortTermBalance > 0 && ['132', '311', '131'].includes(l.lineCode))
      .map(l => ({ lineCode: l.lineCode, amount: Math.round(l.shortTermBalance * (l.lineCode === '311' ? 0.05 : 0.1) / 1e6) * 1e6,
        note: l.lineCode === '311' ? 'Tiền giữ lại bảo hành thầu phụ đến hạn sau 12 tháng (mô phỏng)' : l.lineCode === '132' ? 'Trả trước NCC cho hợp đồng giao hàng năm 2028 (mô phỏng)' : 'Giữ lại bảo hành CĐT trả sau 12 tháng (mô phỏng)' }))
      .filter(l => l.amount > 0);
    if (!lines.length) { log.ok('không có số dư ngắn hạn cần phân loại'); return; }
    const r = await kt2.put('/api/gl/statements/b01/reclass', { asOf: today, lines });
    C.reclass = { asOf: today, lines: r.lines.filter(l => l.amount).map(l => ({ code: l.lineCode, amount: l.amount })) };
    await save();
    log.ok(`phân loại B01 ${today}: ${C.reclass.lines.map(l => `${l.code} ${fmt(l.amount)}`).join('; ')}`);
  });
  await sim.step(log, 'kết chuyển cuối kỳ tạm tính đến hôm nay (KTT xem trước, kt2 thực hiện)', async () => {
    if (C.closing?.id) return;
    const body = { from: '2026-12-01', to: today, cogs: null, vatOffset: false, citAmount: null, carryForward: false, confirm: false, revalue: true,
      note: `Kết chuyển doanh thu – chi phí tạm tính đến ${today} để lập báo cáo quản trị (mô phỏng); không bù trừ thuế GTGT vì tờ khai tháng 12 đang lập` };
    // Giá vốn gợi ý mặc định (cogs = null) = toàn bộ chi phí dở dang 154 có số lẻ đồng → máy chủ lỗi 500 "Closing step COGS does not balance" (đã ghi lỗi).
    // Kế toán nhập giá vốn từng dự án = phần nguyên của số gợi ý (máy chủ chỉ nhận số đồng nguyên).
    const raw = await ktt.raw('POST', '/api/gl/closings/preview', body);
    if (raw.status === 500) finding('Xem trước kết chuyển cuối kỳ với giá vốn gợi ý mặc định trả 500 (Closing step COGS does not balance) khi chi phí dở dang 154 có số lẻ đồng', { severity: 'Cao', url: '/api/gl/closings/preview' });
    const sug = await ktt.post('/api/gl/closings/preview', { ...body, cogs: [] });
    body.cogs = sug.projects.filter(p => p.suggested >= 1).map(p => ({ projectId: p.projectId, amount: Math.floor(p.suggested) }));
    const pv = await ktt.post('/api/gl/closings/preview', body);
    C.closingPreview = { entries: pv.entries.length, cogs: pv.cogs, profitBeforeTax: pv.profitBeforeTax, warnings: pv.warnings, blockers: pv.blockers };
    await save();
    if (pv.blockers.length) { log.ok(`kết chuyển bị chặn (chỉ xem trước): ${pv.blockers.join(' ')}`); return; }
    const c = await kt2.post('/api/gl/closings', { ...body, confirm: true });
    C.closing = { id: c.id, from: c.periodFrom, to: c.periodTo, entries: c.entryCount, cogs: c.cogsAmount, profitBeforeTax: c.profitBeforeTax, status: c.status };
    await save();
    log.ok(`kết chuyển ${c.periodFrom}..${c.periodTo}: ${c.entryCount} bút toán, giá vốn ${fmt(c.cogsAmount)}, LN trước thuế ${fmt(c.profitBeforeTax)}`);
  });
  C.done = !!(C.fx && C.schedule && C.delegations && C.centralCount?.resolved && C.depreciation && C.disposal && (C.closing || C.closingPreview));
  await save();
  log.ok(`cấp công ty: ${C.done ? 'xong' : 'còn bước lỗi – chạy lại phase để làm tiếp'}`);
}
