/*
 * Phase 08 – Tài chính – kế toán cho một dự án: bảo lãnh, tạm ứng, đề nghị thanh toán NCC / thầu phụ, kế hoạch chi → lệnh chi → xác nhận chi,
 * phiếu yêu cầu thanh toán chi phí, phiếu thu/chi khác, sao kê + tự ghép, sổ quỹ / sổ tiền gửi, hạch toán (định khoản tự động, sổ cái, 154 theo dự án),
 * phân bổ chi phí, quyết toán chi phí dự án, quyết toán – thanh lý HĐ thầu phụ, kết chuyển cuối kỳ (xem trước), BCTC B01/B02/B03, tờ khai GTGT (lập, không nộp),
 * dự báo dòng tiền. Kiểm tra bắt buộc: KHÔNG thanh toán vượt nghiệm thu / nhập kho (thử vượt và xác nhận bị chặn).
 *   node sim/run.cjs 08-taichinh-ketoan P03           (fixture: node sim/fixtures/dev-ketoan.cjs; node sim/run.cjs 08-taichinh-ketoan DEV_ketoan)
 *
 * ĐỌC  state.finance (phase 00: bankAccounts, chart, gl), state.projects[code]:
 *        projectId, projectCode, mainContract{id,value}, guarantees?, subcontracts[{contractId, subcontractorId, value}],
 *        purchaseOrders[{id, poNo, supplierId}], receipts[{id, poId}], acceptances[{id, contractId, kind, amount}], paymentClaims[{id, contractId, kind}]
 * GHI  state.projects[code].payments = { guarantees, advances, apInvoices, supplierRequests, claims, expenses, plans{1:tạm ứng,2:thanh toán}, orders, receiptVouchers, cashVouchers, statement, books, payables, overpayChecks, workflows, findings }
 *      state.projects[code].settlements = { costSettlement, finalSettlements }
 *      state.projects[code].gl = { entries, wip154, trialBalanced, closingPreview, b01, b02, b03, taxReturn, cashflow }
 * Người làm: kt1 (KT công nợ – thanh toán) lập đề nghị/kế hoạch/lệnh chi; kt2 (KT tổng hợp – thuế) xác nhận chi, phiếu thu/chi, sao kê, hạch toán, BCTC, thuế;
 *            ktt / gd duyệt theo quy trình (sim.approveAll). Việc mà vai trò kế toán không có quyền → thử bằng đúng người, ghi phát hiện, rồi admin làm thay
 *            (đánh dấu `byAdmin`) để các bước sau vẫn kiểm thử được.
 * DỮ LIỆU MÔ PHỎNG.
 */
const fs = require('fs');
const path = require('path');
const sim = require('../lib.cjs');

const WEEK_OFFSET = { P01: 1, P02: 2, P03: 3, P04: 4, P05: 5, P06: 6, P07: 7, P08: 8, P09: 9, P10: 10 };
const iso = d => d.toISOString().slice(0, 10);
const addDays = (s, n) => { const d = new Date(s + 'T00:00:00Z'); d.setUTCDate(d.getUTCDate() + n); return iso(d); };
const fmt = n => Number(n ?? 0).toLocaleString('vi-VN');

module.exports = {
  key: '08-taichinh-ketoan',
  needs: ['00-thietlap-taichinh', '03-trungthau-hopdong', '05-thauphu', '06-vattu-muahang-kho', '07-thicong-nghiemthu'],
  async run(code, log) {
    const st = sim.state();
    const P = () => sim.state().projects[code];
    const prj = P();
    const fin = st.finance;
    if (!fin?.bankAccounts) throw new Error('chưa chạy phase 00-thietlap-taichinh');
    if (!prj?.projectId) throw new Error(`dự án ${code} chưa có projectId (phase 03)`);
    const projectId = prj.projectId;
    const today = sim.today();
    const kt1 = sim.as('kt1'), kt2 = sim.as('kt2'), ktt = sim.as('ktt'), admin = sim.as('admin');
    const VCB = fin.bankAccounts.VCB.id, BIDV = fin.bankAccounts.BIDV.id, CASH = fin.bankAccounts.CASH.id;
    const out = { payments: { ...(prj.payments ?? {}) }, settlements: { ...(prj.settlements ?? {}) }, gl: { ...(prj.gl ?? {}) } };
    const save = async () => sim.updateState(s => { Object.assign(s.projects[code], out); });
    const findings = [];
    const bugFile = path.join(process.env.SIM_OUT ? path.resolve(process.env.SIM_OUT) : path.join(__dirname, '..', 'out'), `findings-08-${code}.jsonl`);
    const finding = (title, extra = {}) => { findings.push(title); fs.appendFileSync(bugFile, JSON.stringify({ t: new Date().toISOString(), code, title, ...extra }) + '\n'); log.ok(`PHÁT HIỆN: ${title}`); };

    /** Làm bằng người đúng vai trò; nếu 403 → ghi phát hiện, admin làm thay để luồng sau vẫn chạy. */
    async function asRole(client, what, fn) {
      try { return { r: await fn(client), byAdmin: false }; }
      catch (e) {
        if (e.status !== 403) throw e;
        finding(`${client.key} (${client.user.title}) không có quyền: ${what} – ${e.apiMessage}`, { url: e.url, method: e.method });
        return { r: await fn(admin), byAdmin: true };
      }
    }
    /** Gọi phải bị chặn (4xx); trả mã lỗi. Nếu lọt → phát hiện nghiêm trọng. */
    async function mustRefuse(client, label, method, url, body) {
      const r = await client.raw(method, url, body);
      const ok = r.status >= 400 && r.status < 500;
      const res = { label, status: r.status, code: r.json?.error?.code ?? null, message: r.json?.error?.message ?? null, blocked: ok };
      (out.payments.overpayChecks ??= []).push(res);
      if (!ok) finding(`KHÔNG bị chặn: ${label} (${method} ${url} → ${r.status})`, { body, severity: 'Cao', data: r.json?.data });
      else log.ok(`chặn đúng: ${label} → ${r.status} ${res.code}`);
      return r;
    }
    const approve = async (instanceId, what) => {
      let inst;
      try { inst = await sim.approveAll(instanceId, { maxRounds: 6 }); }
      catch (e) {
        // approveAll bỏ qua 409 (coi là người khác đã duyệt) – thử lại một lần để lấy lỗi thật của bước kẹt
        const cur = await admin.get(`/api/workflow/instances/${instanceId}`);
        const t = cur.tasks.find(x => x.status === 'PENDING' && !x.isSuperseded);
        if (!t) throw e;
        const k = sim.keyOfUserId(t.assigneeUserId);
        const r = await sim.as(k).raw('POST', `/api/workflow/tasks/${t.id}/act`, { action: 'APPROVE', comment: 'Đồng ý (mô phỏng)' });
        throw new Error(`${what}: kẹt ở bước "${t.stepName}" (${k}) – duyệt trả ${r.status} ${r.json?.error?.code} ${r.json?.error?.message}`);
      }
      const steps = inst.tasks.filter(t => t.status !== 'PENDING').map(t => `${sim.keyOfUserId(t.assigneeUserId) ?? t.assigneeName}:${t.status}`).join(' → ');
      log.ok(`duyệt ${what}: ${inst.status} [${steps}]`);
      (out.payments.workflows ??= []).push({ what, instanceId, status: inst.status, steps });
      if (inst.status !== 'APPROVED') throw new Error(`${what}: quy trình ${inst.status}`);
      return inst;
    };

    // ============ 1. Bảo lãnh ======================================================================================================
    await sim.step(log, 'bảo lãnh: lập (thực hiện HĐ chính, tạm ứng thầu phụ, bảo hành sắp hết hạn)', async () => {
      if (out.payments.guarantees?.length) return;
      const g = [];
      const main = prj.mainContract;
      const sub = prj.subcontracts?.[0];
      const list = [];
      if (main) list.push([main.id, 'PERFORMANCE', 'BIDV CN Thủ Dầu Một', `BL-THHD-${code}`, Math.round(main.value * 0.1), addDays(today, -15), addDays(today, 365)]);
      if (main) list.push([main.id, 'ADVANCE', 'Vietcombank CN Bình Dương', `BL-TU-${code}`, Math.round(main.value * 0.1), addDays(today, -10), addDays(today, 25)]);
      if (sub) list.push([sub.contractId, 'ADVANCE', 'Techcombank CN Sài Gòn', `BL-TUTP-${code}`, Math.round(sub.value * 0.15), addDays(today, -5), addDays(today, 180)]);
      for (const [cid, type, bank, no, amount, issue, expiry] of list) {
        const ex = (await kt1.get(`/api/guarantees?contractId=${cid}&pageSize=50`)).items.find(x => x.guaranteeNo === no);
        if (ex) { g.push({ id: ex.id, contractId: cid, type, no, amount: ex.amount }); continue; }
        const { r: c, byAdmin } = await asRole(kt1, 'lập bảo lãnh hợp đồng (POST /api/contracts/{id}/guarantees, cần ctr.contract.manage)',
          cl => cl.post(`/api/contracts/${cid}/guarantees`, { guaranteeType: type, issuingBank: bank, guaranteeNo: no, amount, issueDate: issue, expiryDate: expiry }));
        const gg = c.guarantees.find(x => x.guaranteeNo === no);
        g.push({ id: gg.id, contractId: cid, type, no, amount, expiry, byAdmin });
      }
      out.payments.guarantees = g; await save();
      log.ok(`bảo lãnh: ${g.map(x => `${x.no} ${fmt(x.amount)}`).join('; ')}`);
    });
    await sim.step(log, 'bảo lãnh: danh sách tập trung + cảnh báo sắp hết hạn', async () => {
      const lst = await kt1.get(`/api/guarantees?projectId=${projectId}&pageSize=100`);
      const attention = await kt1.get(`/api/guarantees?projectId=${projectId}&attention=true&pageSize=100`);
      const sum = await ktt.get('/api/guarantees/summary');
      const soon = (out.payments.guarantees ?? []).find(x => x.no === `BL-TU-${code}`);
      const flagged = attention.items.some(x => x.id === soon?.id);
      out.payments.guaranteeRegister = { total: lst.total ?? lst.items.length, attention: attention.items.length, summary: sum };
      if (soon && !flagged) finding('Bảo lãnh còn 25 ngày hết hạn không nằm trong danh sách cần chú ý (attention=true)', { guaranteeId: soon.id });
      if (soon && sum.expiringCount < 1) finding('Tổng hợp bảo lãnh không đếm bảo lãnh sắp hết hạn (expiringCount = 0)', { summary: sum });
      log.ok(`đăng ký bảo lãnh dự án: ${lst.items.length}; cần chú ý: ${attention.items.length}; công ty: phát hành ${fmt(sum.issuedAmount)}, nhận ${fmt(sum.receivedAmount)}, sắp hết hạn ${sum.expiringCount}`);
    });
    await sim.step(log, 'bảo lãnh: gia hạn bảo lãnh tạm ứng sắp hết hạn', async () => {
      const g = (out.payments.guarantees ?? []).find(x => x.no === `BL-TU-${code}`);
      if (!g || g.extended) return;
      const { byAdmin } = await asRole(kt1, 'gia hạn bảo lãnh (POST /api/guarantees/{id}/extend)', cl => cl.post(`/api/guarantees/${g.id}/extend`,
        { amendmentNo: `SĐ01-${g.no}`, amendmentDate: today, newExpiryDate: addDays(today, 120), newAmount: Math.round(g.amount * 0.6), note: 'Gia hạn + giảm trừ theo tạm ứng đã thu hồi (mô phỏng)' }));
      const d = await kt1.get(`/api/guarantees/${g.id}`);
      if (d.guarantee.expiryDate !== addDays(today, 120) || d.extensions.length < 1) throw new Error(`gia hạn chưa ghi nhận: ${JSON.stringify(d.guarantee).slice(0, 200)}`);
      g.extended = true; g.extendedByAdmin = byAdmin; await save();
    });

    await sim.step(log, 'bảo lãnh: giải tỏa bảo lãnh tạm ứng (CĐT hoàn trả) + kiểm tra sau giải tỏa', async () => {
      const g = (out.payments.guarantees ?? []).find(x => x.no === `BL-TU-${code}`);
      if (!g || g.released) return;
      const { byAdmin } = await asRole(kt1, 'giải tỏa bảo lãnh (POST /api/guarantees/{id}/release)', cl => cl.post(`/api/guarantees/${g.id}/release`,
        { note: 'CĐT hoàn trả thư bảo lãnh tạm ứng (mô phỏng)', date: today }));
      const d = await kt1.get(`/api/guarantees/${g.id}`);
      if (d.guarantee.status !== 'RELEASED') throw new Error(`trạng thái sau giải tỏa ${d.guarantee.status}`);
      const again = await admin.raw('POST', `/api/guarantees/${g.id}/extend`, { amendmentNo: 'X', amendmentDate: today, newExpiryDate: addDays(today, 400), newAmount: null, note: 'thử' });
      (out.payments.overpayChecks ??= []).push({ label: 'gia hạn bảo lãnh đã giải tỏa', status: again.status, code: again.json?.error?.code, blocked: again.status >= 400 });
      if (again.status < 300) finding('Bảo lãnh đã giải tỏa vẫn gia hạn được', { guaranteeId: g.id });
      g.released = true; g.releasedByAdmin = byAdmin; await save();
    });

    // ============ 2. Tạm ứng thầu phụ (HĐ) + tạm ứng NCC (đề nghị thanh toán NCC – ADVANCE) =========================================
    out.payments.advances ??= {};
    await sim.step(log, 'tạm ứng thầu phụ theo điều khoản HĐ', async () => {
      const sub = (prj.subcontracts ?? []).find(s => s.value > 0);
      if (!sub || out.payments.advances.sub) return;
      const c = await kt1.get(`/api/contracts/${sub.contractId}`);
      if (!(c.advancePercent > 0)) { log.ok(`HĐ ${c.contractNo} không có tạm ứng`); return; }
      const max = Math.round(c.currentValue * c.advancePercent / 100);
      if (sub.advancePayableId) { // phase 05 đã lập đề nghị tạm ứng cho HĐ này → hệ thống phải từ chối lập lần hai, dùng lại khoản đã có
        await mustRefuse(kt1, `tạm ứng thầu phụ lần hai cho HĐ ${c.contractNo}`, 'POST', `/api/contracts/${sub.contractId}/advance`, { amount: max, dueDate: today, description: 'lần hai (mô phỏng)' });
        out.payments.advances.sub = { contractId: sub.contractId, payableId: sub.advancePayableId, amount: sub.advanceAmount, fromPhase: '05' };
        await save(); return;
      }
      await mustRefuse(kt1, `tạm ứng thầu phụ vượt ${c.advancePercent}% giá trị HĐ`, 'POST', `/api/contracts/${sub.contractId}/advance`, { amount: max + 1_000_000, dueDate: today, description: 'vượt (mô phỏng)' });
      const p = await kt1.post(`/api/contracts/${sub.contractId}/advance`, { amount: max, dueDate: addDays(today, 3), description: `Tạm ứng ${c.advancePercent}% HĐ ${c.contractNo} (mô phỏng)` });
      out.payments.advances.sub = { contractId: sub.contractId, payableId: p.id, payableNo: p.payableNo, amount: p.amount };
      await save();
    });
    await sim.step(log, 'tạm ứng NCC (đề nghị thanh toán NCC loại ADVANCE → SUPPLIER_PAYMENT)', async () => {
      const po = prj.purchaseOrders?.[0];
      if (!po || out.payments.advances.supplier) return;
      const pos = await kt1.get(`/api/supplier-payment-requests/po/${po.id}/position`);
      const amount = Math.round(pos.orderedTotal * 0.2);
      await mustRefuse(kt1, 'tạm ứng NCC vượt giá trị đơn hàng', 'POST', '/api/supplier-payment-requests',
        { requestType: 'ADVANCE', poId: po.id, requestDate: today, dueDate: today, description: 'vượt (mô phỏng)', amount: pos.orderedTotal * 2 });
      let r = await kt1.post('/api/supplier-payment-requests', { requestType: 'ADVANCE', poId: po.id, requestDate: today, dueDate: addDays(today, 5),
        description: `Tạm ứng 20% đơn hàng ${pos.poNo} (mô phỏng)`, amount });
      r = await kt1.post(`/api/supplier-payment-requests/${r.id}/submit`);
      await approve(r.workflowInstanceId, `tạm ứng NCC ${r.requestNo}`);
      r = await kt1.get(`/api/supplier-payment-requests/${r.id}`);
      out.payments.advances.supplier = { poId: po.id, requestId: r.id, requestNo: r.requestNo, payableId: r.payableId, amount: r.netAmount, status: r.status };
      await save();
    });

    await payRound(1, 'tạm ứng thầu phụ / NCC', p => p.sourceType === 'ADVANCE');

    // ============ 3. Hóa đơn NCC theo nhập kho + đề nghị thanh toán NCC (PAYMENT, thu hồi tạm ứng) ===================================
    out.payments.supplierRequests ??= [];
    out.payments.apInvoices ??= [];
    for (const [i, po] of (prj.purchaseOrders ?? []).entries()) {
      await sim.step(log, `hóa đơn NCC + đề nghị thanh toán theo nhập kho – ${po.poNo}`, async () => {
        if (out.payments.supplierRequests.some(x => x.poId === po.id && x.type === 'PAYMENT')) return;
        let pos = await kt1.get(`/api/supplier-payment-requests/po/${po.id}/position`);
        const received = pos.receivedSubtotal - pos.discountValue - pos.invoicedSubtotal;
        if (received <= 0) { log.ok(`${po.poNo}: chưa có nhập kho chưa xuất hóa đơn`); return; }
        const vatRate = pos.orderedSubtotal > 0 ? (pos.orderedTotal - pos.orderedSubtotal) / pos.orderedSubtotal : 0.1;
        // vượt nhập kho: hóa đơn lớn hơn giá trị đã nhập
        const over = await kt1.raw('POST', '/api/ap-invoices', { partnerId: po.supplierId, projectId, poId: po.id, invoiceSeries: '1C26TKT', invoiceNo: `OV${code.replace(/\W/g, '')}${i}${Date.now() % 100000}`,
          invoiceDate: today, subtotalAmount: Math.round(pos.orderedSubtotal * 1.2), vatAmount: Math.round(pos.orderedSubtotal * 1.2 * vatRate), dueDate: addDays(today, 30), description: 'Hóa đơn vượt nhập kho (thử)' });
        if (over.status < 300) {
          const postOver = await kt1.raw('POST', `/api/ap-invoices/${over.json.data.id}/post`);
          (out.payments.overpayChecks ??= []).push({ label: 'hóa đơn NCC vượt giá trị nhập kho (lưu nháp được, ghi sổ?)', status: postOver.status, code: postOver.json?.error?.code ?? null, blocked: postOver.status >= 400 });
          if (postOver.status < 300) finding(`Hóa đơn NCC vượt 120% giá trị đặt hàng (nhập kho mới ${fmt(pos.receivedSubtotal)}) vẫn ghi sổ được → công nợ phải trả vượt nhập kho`, { severity: 'Cao', poId: po.id });
          else { log.ok(`chặn đúng khi ghi sổ hóa đơn vượt nhập kho → ${postOver.status} ${postOver.json?.error?.code}`); await kt1.raw('POST', `/api/ap-invoices/${over.json.data.id}/cancel`, { reason: 'Hóa đơn thử vượt nhập kho' }); }
        } else { (out.payments.overpayChecks ??= []).push({ label: 'hóa đơn NCC vượt giá trị nhập kho', status: over.status, code: over.json?.error?.code, blocked: true }); log.ok(`chặn đúng hóa đơn vượt nhập kho → ${over.status} ${over.json?.error?.code}`); }
        // hóa đơn đúng giá trị đã nhập
        const sub = Math.round(received);
        let inv = await kt1.post('/api/ap-invoices', { partnerId: po.supplierId, projectId, poId: po.id, invoiceSeries: '1C26TKT', invoiceNo: `${String(Date.now()).slice(-7)}`,
          invoiceDate: today, subtotalAmount: sub, vatAmount: Math.round(sub * vatRate), dueDate: addDays(today, 30), description: `Hóa đơn theo phiếu nhập ${po.poNo} (mô phỏng)` });
        inv = await kt1.post(`/api/ap-invoices/${inv.id}/post`);
        out.payments.apInvoices.push({ id: inv.id, poId: po.id, invoiceNo: inv.invoiceNo, subtotal: sub, payableId: inv.payableId ?? null });
        pos = await kt1.get(`/api/supplier-payment-requests/po/${po.id}/position`);
        const open = pos.openPayables.filter(x => x.unscheduled > 0 && !x.inRequestNo);
        if (!open.length) throw new Error(`${po.poNo}: không có hóa đơn mở để đề nghị thanh toán`);
        const recovery = Math.min(pos.advanceOutstanding ?? 0, open.reduce((a, x) => a + x.unscheduled, 0));
        // vượt: thu hồi tạm ứng lớn hơn tạm ứng đã chi
        await mustRefuse(kt1, 'đề nghị thanh toán NCC thu hồi tạm ứng vượt số đã tạm ứng', 'POST', '/api/supplier-payment-requests',
          { requestType: 'PAYMENT', poId: po.id, requestDate: today, dueDate: addDays(today, 7), description: 'vượt', payableIds: open.map(x => x.payableId), advanceRecovery: (pos.advancePaid ?? 0) + 1e9 });
        let r = await kt1.post('/api/supplier-payment-requests', { requestType: 'PAYMENT', poId: po.id, requestDate: today, dueDate: addDays(today, 7),
          description: `Thanh toán hóa đơn theo nhập kho ${po.poNo} (mô phỏng)`, payableIds: open.map(x => x.payableId), advanceRecovery: recovery || null });
        r = await kt1.post(`/api/supplier-payment-requests/${r.id}/submit`);
        await approve(r.workflowInstanceId, `đề nghị thanh toán NCC ${r.requestNo}`);
        r = await kt1.get(`/api/supplier-payment-requests/${r.id}`);
        out.payments.supplierRequests.push({ id: r.id, requestNo: r.requestNo, type: 'PAYMENT', poId: po.id, gross: r.grossAmount, recovery: r.advanceRecovery, net: r.netAmount,
          payableIds: r.items.map(x => x.payableId), status: r.status });
        await save();
      });
    }

    // ============ 4. Hồ sơ thanh toán thầu phụ theo nghiệm thu (thu hồi tạm ứng) + kiểm tra vượt nghiệm thu ===========================
    out.payments.claims ??= [];
    for (const sub of prj.subcontracts ?? []) {
      await sim.step(log, `hồ sơ thanh toán thầu phụ theo nghiệm thu – HĐ ${sub.contractNo ?? sub.contractId}`, async () => {
        if (out.payments.claims.some(c => c.contractId === sub.contractId)) return;
        const accs = (prj.acceptances ?? []).filter(a => a.contractId === sub.contractId && (a.status ?? 'APPROVED') === 'APPROVED');
        const already = (prj.paymentClaims ?? []).filter(c => c.contractId === sub.contractId).length;
        if (!accs.length || already) { log.ok(`bỏ qua HĐ ${sub.contractId}: ${accs.length} nghiệm thu, ${already} hồ sơ phase trước`); return; }
        const adv = out.payments.advances.sub?.contractId === sub.contractId ? out.payments.advances.sub : null;
        const pv = await kt1.post('/api/payment-claims/preview', { contractId: sub.contractId, acceptanceIds: accs.map(a => a.id), advanceRecovery: null, deductions: null });
        // vượt nghiệm thu: khấu trừ âm (đội giá trị) / thu hồi tạm ứng âm
        await mustRefuse(kt1, 'hồ sơ thanh toán thầu phụ với khấu trừ âm (đội giá trị vượt nghiệm thu)', 'POST', '/api/payment-claims/preview',
          { contractId: sub.contractId, acceptanceIds: accs.map(a => a.id), advanceRecovery: null, deductions: -1e9 });
        await mustRefuse(kt1, 'hồ sơ thanh toán thầu phụ với thu hồi tạm ứng âm', 'POST', '/api/payment-claims/preview',
          { contractId: sub.contractId, acceptanceIds: accs.map(a => a.id), advanceRecovery: -5e8, deductions: null });
        await mustRefuse(kt1, 'hồ sơ thanh toán không kèm biên bản nghiệm thu', 'POST', '/api/payment-claims', { contractId: sub.contractId, acceptanceIds: [] });
        const recovery = adv ? Math.round(adv.amount * Math.min(1, (accs.reduce((a, x) => a + (x.amount ?? 0), 0)) / sub.value)) : null;
        let c = await kt1.post('/api/payment-claims', { contractId: sub.contractId, claimDate: today, acceptanceIds: accs.map(a => a.id), advanceRecovery: recovery, deductions: null });
        await mustRefuse(kt1, 'lập hồ sơ thanh toán lần 2 cho cùng biên bản nghiệm thu', 'POST', '/api/payment-claims', { contractId: sub.contractId, acceptanceIds: accs.map(a => a.id) });
        c = await kt1.post(`/api/payment-claims/${c.id}/submit`);
        await approve(c.workflowInstanceId, `hồ sơ thanh toán thầu phụ ${c.claimNo}`);
        c = await kt1.get(`/api/payment-claims/${c.id}`);
        const tinv = (no, extra) => ({ partnerId: sub.subcontractorId, projectId, contractId: sub.contractId, invoiceSeries: '1C26TTP', invoiceNo: `${no}${String(Date.now()).slice(-6)}`, invoiceDate: today,
          subtotalAmount: Math.round(sub.value * 2), vatAmount: Math.round(sub.value * 0.16), dueDate: addDays(today, 30), description: 'Thử hóa đơn thầu phụ vượt nghiệm thu (mô phỏng)', ...extra });
        await mustRefuse(kt1, 'hóa đơn thầu phụ gắn HĐ nhưng không qua hồ sơ thanh toán (vượt nghiệm thu)', 'POST', '/api/ap-invoices', tinv('91', {}));
        await mustRefuse(kt1, 'hóa đơn thầu phụ vượt giá trị hồ sơ thanh toán (vượt nghiệm thu)', 'POST', '/api/ap-invoices', tinv('92', { paymentClaimId: c.id }));
        if (c.grossAmount > accs.reduce((a, x) => a + (x.amount ?? 0), 0) + 1) finding(`Hồ sơ ${c.claimNo}: giá trị ${fmt(c.grossAmount)} > tổng nghiệm thu`, { severity: 'Cao' });
        out.payments.claims.push({ id: c.id, claimNo: c.claimNo, contractId: sub.contractId, gross: c.grossAmount, recovery: c.advanceRecovery, retention: c.retentionAmount,
          vat: c.vatAmount, net: c.netAmount, payableId: c.payableId, status: c.status, previewNet: pv.netAmount });
        await save();
      });
    }

    // ============ 5. Phiếu yêu cầu thanh toán chi phí (EXPENSE_REQUEST) =================================================================
    out.payments.expenses ??= [];
    await sim.step(log, 'yêu cầu thanh toán chi phí công trường (ks1 lập → trưởng bộ phận → KTT)', async () => {
      if (out.payments.expenses.length) return;
      const pr = await kt1.get(`/api/projects/${projectId}`);
      const power = st.partners.suppliers.find(s => /điện/i.test(s.name)) ?? st.partners.suppliers[0];
      const mk = async (who, body) => {
        let e = await sim.as(who).post('/api/expense-requests', body);
        e = await sim.as(who).post(`/api/expense-requests/${e.id}/submit`);
        await approve(e.workflowInstanceId, `chi phí ${e.requestNo} (${who})`);
        e = await kt1.get(`/api/expense-requests/${e.id}`);
        out.payments.expenses.push({ id: e.id, requestNo: e.requestNo, by: who, total: e.totalAmount, payableId: e.payableId, status: e.status });
        return e;
      };
      const inv = `${String(Date.now()).slice(-7)}`;
      await mk('ks1', { projectId, partnerId: power.id, category: 'ELECTRICITY', requestDate: today, expenseDate: today, periodFrom: addDays(today, -30), periodTo: today,
        dueDate: addDays(today, 10), invoiceSeries: '1K26TDL', invoiceNo: inv, invoiceDate: today, description: `Tiền điện thi công tháng 12 – ${pr.projectCode} (mô phỏng)`,
        subtotalAmount: 48_500_000, vatAmount: 4_850_000 });
      const dup = await kt1.raw('POST', '/api/expense-requests', { projectId, partnerId: power.id, category: 'ELECTRICITY', invoiceSeries: '1K26TDL', invoiceNo: inv, description: 'Trùng hóa đơn', subtotalAmount: 1, vatAmount: 0 });
      (out.payments.overpayChecks ??= []).push({ label: 'chi phí trùng số hóa đơn', status: dup.status, code: dup.json?.error?.code, blocked: dup.status >= 400 });
      if (dup.status < 300) finding('Yêu cầu thanh toán chi phí trùng số hóa đơn vẫn được lập', { severity: 'Cao' });
      await mk('kt2', { projectId, partnerId: power.id, category: 'TRANSPORT', requestDate: today, expenseDate: today, dueDate: addDays(today, 10), invoiceSeries: '1K26TVC',
        invoiceNo: `${String(Date.now() + 7).slice(-7)}`, invoiceDate: today, description: 'Vận chuyển thiết bị ra công trường (mô phỏng)', subtotalAmount: 32_000_000, vatAmount: 2_560_000 });
      await save();
    });

    // ============ 6. Kế hoạch chi tuần (PAYMENT_PLAN) → lệnh chi → xác nhận chi (2 đợt: tạm ứng trước, thanh toán sau) ==============
    /** Một đợt chi: kế hoạch tuần riêng của dự án (mỗi công ty một kế hoạch/tuần) → khoản chi theo công nợ → duyệt → lệnh chi → kt2 xác nhận. */
    async function payRound(round, label, pick) {
      out.payments.plans ??= {};
      out.payments.orders ??= [];
      await sim.step(log, `kế hoạch chi đợt ${round} (${label}) + chặn vượt công nợ`, async () => {
        const cur = out.payments.plans[round];
        if (cur?.status && cur.status !== 'DRAFT') return;
        const payables = (await kt1.get(`/api/payables?projectId=${projectId}&pageSize=200`)).items.filter(p => p.unscheduled > 0 && p.status !== 'CANCELLED' && pick(p));
        if (!payables.length && !cur?.id) { log.ok(`đợt ${round}: không có công nợ cần chi`); return; }
        let plan;
        if (cur?.id) plan = await kt1.get(`/api/payment-plans/${cur.id}`);
        else {
          const off = (WEEK_OFFSET[code] ?? 20) + (round - 1) * 30;
          for (let k = 0; k < 8 && !plan; k++) {
            const r = await kt1.raw('POST', '/api/payment-plans', { weekDate: addDays(today, 7 * (off + k * 11)), note: `Kế hoạch chi đợt ${round} – ${label} – ${prj.projectCode ?? code} (mô phỏng)` });
            if (r.status < 300) plan = r.json.data; else if (r.json?.error?.code !== 'PLAN_WEEK_EXISTS') throw new sim.SimError(r.status, r.json?.error?.code, r.json?.error?.message, 'POST', '/api/payment-plans');
          }
          out.payments.plans[round] = { id: plan.id, planNo: plan.planNo, week: `${plan.weekNo}/${plan.weekYear}`, status: plan.status };
          await save();
        }
        const inPlan = new Set(plan.lines.map(l => l.payableId));
        const cashBal = (await kt1.get(`/api/bank-accounts/${CASH}`)).available;
        for (const p of payables) {
          if (inPlan.has(p.id)) continue;
          let amount = p.unscheduled;
          // hóa đơn NCC của đơn hàng còn tạm ứng chưa thu hồi: kế hoạch chi có cho chi đủ hóa đơn (tổng chi > giá trị nhập kho)?
          if (p.sourceType === 'AP_INVOICE') {
            const pd = await kt1.get(`/api/payables/${p.id}`);
            const inv = pd.apInvoiceId ? await kt1.get(`/api/ap-invoices/${pd.apInvoiceId}`) : null;
            const po = inv?.poId ? (prj.purchaseOrders ?? []).find(x => x.id === inv.poId) ?? { id: inv.poId } : null;
            if (po) {
              const pos = await kt1.get(`/api/supplier-payment-requests/po/${po.id}/position`);
              if (pos.advanceOutstanding > 0) {
                const r = await kt1.raw('POST', `/api/payment-plans/${plan.id}/lines`, { payableId: p.id, amount, priority: 'NORMAL', sourceBankAccountId: VCB, description: `Hóa đơn ${pd.invoiceNo} (đủ, chưa trừ tạm ứng)` });
                const total = pos.advancePaid + pos.invoicePaid + amount;
                const rec = { label: `kế hoạch chi đủ hóa đơn NCC khi tạm ứng ${fmt(pos.advanceOutstanding)} chưa thu hồi (tổng chi ${fmt(total)} > nhập kho gồm VAT ${fmt(pos.invoicedTotal)})`,
                  status: r.status, code: r.json?.error?.code ?? null, blocked: r.status >= 400 };
                (out.payments.overpayChecks ??= []).push(rec);
                if (r.status < 300) {
                  finding(`Kế hoạch chi nhận công nợ hóa đơn NCC ${pd.payableNo} đủ ${fmt(amount)} trong khi đơn ${pos.poNo} còn tạm ứng ${fmt(pos.advanceOutstanding)} chưa thu hồi → tổng chi cho NCC vượt giá trị nhập kho`, { severity: 'Cao', poId: po.id, payableId: p.id });
                  // giữ số liệu nhất quán: chỉ chi phần hóa đơn sau khi trừ tạm ứng
                  const pl = await kt1.get(`/api/payment-plans/${plan.id}`);
                  const line = pl.lines.find(l => l.payableId === p.id);
                  const capped = Math.max(0, amount - pos.advanceOutstanding);
                  if (capped > 0) await kt1.put(`/api/payment-plans/${plan.id}/lines/${line.id}`, { amount: capped, priority: 'NORMAL', sourceBankAccountId: VCB });
                  else await kt1.del(`/api/payment-plans/${plan.id}/lines/${line.id}`);
                  continue;
                }
                log.ok(`chặn đúng: ${rec.label} → ${r.status} ${rec.code}`);
                amount = Math.max(0, amount - pos.advanceOutstanding);
                if (!amount) continue;
              }
            }
          }
          const src = p.sourceType === 'EXPENSE' && amount < cashBal ? CASH : amount > 50e9 ? BIDV : VCB;
          await kt1.post(`/api/payment-plans/${plan.id}/lines`, { payableId: p.id, amount, priority: p.sourceType === 'ADVANCE' ? 'HIGH' : 'NORMAL', sourceBankAccountId: src, description: `${p.sourceType} ${p.sourceNo ?? p.payableNo}` });
        }
        plan = await kt1.get(`/api/payment-plans/${plan.id}`);
        if (!plan.lines.length) { await kt1.post(`/api/payment-plans/${plan.id}/cancel`); out.payments.plans[round].status = 'CANCELLED'; await save(); return; }
        // vượt công nợ (= vượt nghiệm thu/hóa đơn): thêm lần nữa cùng công nợ vào một kế hoạch khác; sửa khoản chi lớn hơn công nợ
        const l0 = plan.lines[0];
        const other = await kt1.raw('POST', '/api/payment-plans', { weekDate: addDays(today, 7 * ((WEEK_OFFSET[code] ?? 20) + 90 + round)), note: 'thử vượt' });
        if (other.status < 300) {
          await mustRefuse(kt1, 'lên kế hoạch chi vượt số còn phải trả của công nợ (vượt nghiệm thu/hóa đơn)', 'POST', `/api/payment-plans/${other.json.data.id}/lines`, { payableId: l0.payableId, amount: 1_000_000 });
          await kt1.post(`/api/payment-plans/${other.json.data.id}/cancel`);
        }
        await mustRefuse(kt1, 'sửa khoản chi lớn hơn công nợ', 'PUT', `/api/payment-plans/${plan.id}/lines/${l0.id}`, { amount: l0.proposedAmount * 3 + 1e9, priority: 'NORMAL', sourceBankAccountId: VCB });
        Object.assign(out.payments.plans[round], { lines: plan.lines.length, total: plan.totalProposed });
        await save();
        log.ok(`kế hoạch ${plan.planNo} tuần ${plan.weekNo}/${plan.weekYear}: ${plan.lines.length} khoản, ${fmt(plan.totalProposed)}`);
      });
      await sim.step(log, `trình duyệt kế hoạch chi đợt ${round} (PAYMENT_PLAN)`, async () => {
        const cur = out.payments.plans[round];
        if (!cur?.id || ['APPROVED', 'EXECUTING', 'CLOSED', 'CANCELLED'].includes(cur.status)) return;
        let plan = await kt1.get(`/api/payment-plans/${cur.id}`);
        if (plan.status === 'DRAFT') plan = await kt1.post(`/api/payment-plans/${plan.id}/submit`);
        const myTask = (await kt1.get('/api/workflow/tasks?pageSize=200')).items?.find(t => t.instanceId === plan.workflowInstanceId);
        if (myTask) finding(`Người lập kế hoạch chi (kt1) có việc duyệt chính kế hoạch của mình (${plan.planNo})`, { severity: 'Cao' });
        await approve(plan.workflowInstanceId, `kế hoạch chi ${plan.planNo}`);
        plan = await kt1.get(`/api/payment-plans/${plan.id}`);
        cur.status = plan.status; await save();
      });
      await sim.step(log, `lệnh chi / ủy nhiệm chi đợt ${round} + xác nhận chi (kt2) + chặn chi trùng`, async () => {
        const cur = out.payments.plans[round];
        if (!cur?.id || cur.status === 'CANCELLED') return;
        let plan = await kt1.get(`/api/payment-plans/${cur.id}`);
        if (plan.status === 'CLOSED') { cur.status = 'CLOSED'; await save(); log.ok(`đợt ${round}: kế hoạch ${plan.planNo} đã chi xong (CLOSED)`); return; } // chạy lại sau khi đã chi hết
        if (!['APPROVED', 'EXECUTING'].includes(plan.status)) throw new Error(`kế hoạch ${plan.status}`);
        let n = 0;
        for (const l of plan.lines) {
          if (out.payments.orders.some(o => o.lineId === l.id) || l.orderStatus === 'CONFIRMED') continue;
          // chọn tài khoản đủ tiền (dùng chung cho 10 dự án): tài khoản dự kiến nếu đủ, không thì tài khoản còn nhiều tiền nhất
          let bank = l.sourceBankAccountId ?? VCB;
          const amt = l.approvedAmount ?? l.proposedAmount;
          if ((await kt2.get(`/api/bank-accounts/${bank}`)).available < amt) {
            const accs = await Promise.all(Object.values(fin.bankAccounts).map(b => kt2.get(`/api/bank-accounts/${b.id}`)));
            const best = accs.sort((a, b) => b.available - a.available)[0];
            if (best.available < amt) { log.ok(`bỏ qua khoản chi ${l.payableNo}: các tài khoản không đủ ${fmt(amt)} (lớn nhất ${best.accountCode} ${fmt(best.available)})`); continue; }
            bank = best.id;
          }
          const before = await kt2.get(`/api/bank-accounts/${bank}`);
          await kt1.post(`/api/payment-plans/${plan.id}/lines/${l.id}/order`, { bankAccountId: bank });
          const o = (await kt1.get(`/api/payment-orders?planId=${plan.id}&pageSize=200`)).items.find(x => x.planLineId === l.id && x.status !== 'CANCELLED');
          const ref = `FT26${String(o.id).padStart(6, '0')}${code.replace(/\W/g, '').slice(-3)}`;
          if (n === 0) {
            await mustRefuse(kt1, 'lập lệnh chi lần 2 cho cùng khoản chi', 'POST', `/api/payment-plans/${plan.id}/lines/${l.id}/order`, { bankAccountId: bank });
            await mustRefuse(kt1, 'người lập lệnh chi tự xác nhận chi', 'POST', `/api/payment-orders/${o.id}/confirm`, { bankReference: `FTX${o.id}`, paidDate: today });
          }
          const r = await kt2.raw('POST', `/api/payment-orders/${o.id}/sent`, {});
          const done = await kt2.post(`/api/payment-orders/${o.id}/confirm`, { bankReference: ref, paidDate: today });
          if (n === 0) await mustRefuse(kt2, 'xác nhận chi lần 2 cùng lệnh', 'POST', `/api/payment-orders/${o.id}/confirm`, { bankReference: ref + 'B', paidDate: today });
          const after = await kt2.get(`/api/bank-accounts/${bank}`);
          if (Math.round(before.balance - after.balance) !== Math.round(o.amount)) finding(`Số dư TK ${after.accountCode} giảm ${fmt(before.balance - after.balance)} ≠ lệnh chi ${fmt(o.amount)} (có thể do nghiệp vụ song song của dự án khác)`, { orderId: o.id });
          out.payments.orders.push({ round, id: o.id, orderNo: o.orderNo, lineId: l.id, payableId: l.payableId, amount: o.amount, bankAccountId: bank, ref, sent: r.status < 300, status: done.status ?? 'CONFIRMED', date: today });
          n++;
          await save();
        }
        plan = await kt1.get(`/api/payment-plans/${plan.id}`);
        cur.status = plan.status; await save();
        log.ok(`đợt ${round}: ${n} lệnh chi mới đã xác nhận; tổng mọi đợt ${fmt(out.payments.orders.reduce((a, o) => a + o.amount, 0))}`);
      });
    }
    await sim.step(log, 'phiếu thu tiền chủ đầu tư theo hồ sơ thanh toán (trước đợt chi 2)', async () => {
      if (out.payments.receiptVouchers?.length) return;
      out.payments.receiptVouchers = [];
      const recs = (await kt2.get(`/api/receivables?projectId=${projectId}&pageSize=100`)).items.filter(r => r.openAmount > 0 && r.status !== 'CANCELLED');
      if (!recs.length) { log.ok('không có công nợ phải thu mở'); return; }
      await mustRefuse(kt2, 'phân bổ phiếu thu vượt số còn phải thu', 'POST', '/api/receipt-vouchers', { partnerId: recs[0].partnerId, bankAccountId: BIDV, receiptDate: today,
        bankReference: `RVX${recs[0].id}`, description: 'thu vượt', allocations: [{ receivableId: recs[0].id, amount: recs[0].openAmount + 1e9 }] });
      for (const r0 of recs) {
        const ref = `FT26TH${String(r0.id).padStart(6, '0')}`;
        const v = await kt2.post('/api/receipt-vouchers', { partnerId: r0.partnerId, bankAccountId: BIDV, receiptDate: today, bankReference: ref,
          description: `CĐT thanh toán ${r0.sourceNo ?? r0.receivableNo} (mô phỏng)`, allocations: [{ receivableId: r0.id, amount: r0.openAmount }] });
        out.payments.receiptVouchers.push({ id: v.id, voucherNo: v.voucherNo, amount: v.amount, ref, receivableId: r0.id, bankAccountId: BIDV });
        await save();
      }
      log.ok(`${out.payments.receiptVouchers.length} phiếu thu, tổng ${fmt(out.payments.receiptVouchers.reduce((a, v) => a + v.amount, 0))}`);
    });

    await payRound(2, 'thanh toán theo nghiệm thu / hóa đơn / chi phí', () => true);

    await sim.step(log, 'công nợ sau chi: đã thanh toán, không vượt', async () => {
      const ps = (await kt1.get(`/api/payables?projectId=${projectId}&pageSize=200`)).items;
      const bad = ps.filter(p => p.paidAmount > p.amount + 0.5);
      if (bad.length) finding(`Công nợ trả vượt số phải trả: ${bad.map(p => `${p.payableNo} ${fmt(p.paidAmount)}/${fmt(p.amount)}`).join(', ')}`, { severity: 'Cao' });
      out.payments.payables = ps.map(p => ({ id: p.id, no: p.payableNo, type: p.sourceType, amount: p.amount, paid: p.paidAmount, status: p.status }));
      await save();
      log.ok(`công nợ: ${ps.map(p => `${p.payableNo}[${p.sourceType}] ${p.status}`).join(', ')}`);
    });

    // ============ 7. Phiếu thu CĐT, phiếu thu/chi khác, phân bổ chi phí ==============================================================
    out.payments.cashVouchers ??= [];
    await sim.step(log, 'phiếu chi khác (phí NH, chuyển quỹ) + phiếu thu lãi + phân bổ phí cho dự án', async () => {
      if (out.payments.cashVouchers.length) return;
      const mk = async body => { const v = await kt2.post('/api/cash-vouchers', { targetAccountId: null, partnerId: null, personName: null, originalDocs: null, voucherDate: today, ...body });
        out.payments.cashVouchers.push({ id: v.id, voucherNo: v.voucherNo, category: v.category, amount: v.amount, direction: v.direction, reference: body.reference ?? null }); return v; };
      const fee = await mk({ direction: 'OUT', category: 'BANK_FEE', bankAccountId: VCB, amount: 1_650_000, reference: `FEE${String(Date.now()).slice(-6)}`, description: 'Phí chuyển tiền + phí bảo lãnh tháng 12 (mô phỏng)' });
      await mk({ direction: 'OUT', category: 'TRANSFER', bankAccountId: VCB, targetAccountId: CASH, amount: 150_000_000, reference: `RUT${String(Date.now()).slice(-6)}`, description: 'Rút tiền nhập quỹ chi công trường (mô phỏng)' });
      await mk({ direction: 'IN', category: 'INTEREST', bankAccountId: BIDV, amount: 12_345_000, reference: `LAI${String(Date.now()).slice(-6)}`, description: 'Lãi tiền gửi không kỳ hạn (mô phỏng)' });
      // vượt: chi quỹ tiền mặt quá số dư
      const cash = await kt2.get(`/api/bank-accounts/${CASH}`);
      await mustRefuse(kt2, 'phiếu chi tiền mặt vượt số dư quỹ', 'POST', '/api/cash-vouchers', { direction: 'OUT', category: 'OTHER_OUT', bankAccountId: CASH, targetAccountId: null, voucherDate: today,
        amount: cash.balance + 1e9, partnerId: null, personName: 'Thủ quỹ', reference: null, description: 'chi vượt quỹ', originalDocs: null });
      // phân bổ phí ngân hàng cho dự án (phân bổ chi phí)
      const a = await kt2.put(`/api/cash-vouchers/${fee.id}/allocations`, { lines: [{ projectId, costCodeId: null, amount: 1_650_000, note: 'Phí bảo lãnh của dự án (mô phỏng)' }] });
      out.payments.feeAllocation = { voucherId: fee.id, allocated: (a.allocations ?? []).reduce((s, x) => s + x.amount, 0) };
      await save();
    });

    // ============ 8. Sao kê ngân hàng: nhập + tự ghép; sổ tiền gửi / sổ quỹ ========================================================
    await sim.step(log, 'sao kê ngân hàng VCB: nhập CSV + tự ghép', async () => {
      if (out.payments.statement) return;
      const vcbTx = (await kt2.get(`/api/bank-accounts/${VCB}/transactions?pageSize=500`)).items ?? [];
      const mine = vcbTx.filter(t => t.status === 'POSTED' && !t.isReconciled && t.txnDate === today
        && ((out.payments.orders ?? []).some(o => o.ref === t.reference) || out.payments.cashVouchers.some(v => v.reference && v.reference === t.reference)));
      if (!mine.length) throw new Error('không có giao dịch VCB của dự án để đối chiếu');
      const vn = d => d.split('-').reverse().join('/');
      const money = n => `"${Math.round(n).toLocaleString('vi-VN')}"`;
      const lines = mine.map(t => `${vn(t.txnDate)},${t.reference},${t.direction === 'OUT' ? money(t.amount) : ''},${t.direction === 'IN' ? money(t.amount) : ''},,${(t.description ?? '').replace(/[,"\n]/g, ' ').slice(0, 80)},`);
      lines.push(`${vn(today)},SMS${String(Date.now()).slice(-6)},"11.000",,,Phi SMS Banking,`);
      const csv = ['NGÂN HÀNG TMCP NGOẠI THƯƠNG VIỆT NAM', 'SAO KÊ TÀI KHOẢN 0281000123456', '', 'Ngày giao dịch,Số tham chiếu,Số tiền ghi nợ,Số tiền ghi có,Số dư,Mô tả,Tên đối ứng', ...lines].join('\n');
      const file = path.join(process.env.SIM_OUT ? path.resolve(process.env.SIM_OUT) : path.join(__dirname, '..', 'out'), `saoke-${code}-${Date.now()}.csv`);
      fs.writeFileSync(file, '\ufeff' + csv);
      const form = () => { const f = new FormData(); f.append('file', new Blob([fs.readFileSync(file)], { type: 'text/csv' }), path.basename(file)); f.append('bankAccountId', String(VCB)); f.append('note', `Sao kê ${code} (mô phỏng)`); return f; };
      const pv = await kt2.post('/api/bank-statements/preview', undefined, { form: form() });
      let s = await kt2.post('/api/bank-statements', undefined, { form: form() });
      s = await kt2.post(`/api/bank-statements/${s.statement?.id ?? s.id}/auto-match`);
      const head = s.statement ?? s;
      const ls = (await kt2.get(`/api/bank-statements/${head.id}/lines?pageSize=200`)).items;
      const matched = ls.filter(l => l.status === 'MATCHED' || l.bankTransactionId).length;
      const sms = ls.find(l => /SMS/.test(l.reference ?? l.description ?? ''));
      if (sms) await kt2.post(`/api/bank-statements/lines/${sms.id}/ignore`, { reason: 'Phí SMS ghi nhận cuối tháng (mô phỏng)' });
      out.payments.statement = { id: head.id, lines: ls.length, matched, expected: mine.length, previewLines: pv.lines?.length ?? pv.lineCount ?? null };
      if (matched < mine.length) finding(`Tự ghép sao kê chỉ ghép ${matched}/${mine.length} dòng có cùng số tham chiếu, số tiền, ngày`, { statementId: head.id, lines: ls.map(l => ({ ref: l.reference, st: l.status })) });
      await save();
      log.ok(`sao kê ${head.id}: ${ls.length} dòng, tự ghép ${matched}/${mine.length}`);
    });
    await sim.step(log, 'sổ tiền gửi VCB + sổ quỹ tiền mặt', async () => {
      const from = fin.gl?.startDate ?? '2026-12-01';
      const b = await kt2.get(`/api/bank-accounts/${VCB}/book?from=${from}&to=${today}`);
      const c = await kt2.get(`/api/bank-accounts/${CASH}/book?from=${from}&to=${today}`);
      const close = x => x.closingBalance ?? x.closing ?? null;
      const acc = await kt2.get(`/api/bank-accounts/${VCB}`);
      if (close(b) !== null && Math.round(close(b)) !== Math.round(acc.balance)) finding(`Sổ tiền gửi VCB số dư cuối ${fmt(close(b))} ≠ số dư tài khoản ${fmt(acc.balance)}`);
      out.payments.books = { vcbClosing: close(b), vcbRows: (b.rows ?? b.lines ?? []).length, cashClosing: close(c), cashRows: (c.rows ?? c.lines ?? []).length };
      await save();
      log.ok(`sổ tiền gửi VCB: ${out.payments.books.vcbRows} dòng, cuối ${fmt(out.payments.books.vcbClosing)}; sổ quỹ: cuối ${fmt(out.payments.books.cashClosing)}`);
    });

    // ============ 9. Hạch toán: định khoản tự động, sổ cái, 154 theo dự án ==========================================================
    await sim.step(log, 'định khoản tự động (chạy ngay) + vấn đề định khoản', async () => {
      const run = await ktt.post('/api/gl/run');
      const s = await kt2.get('/api/gl/setting');
      out.gl.run = { status: run.status, entries: run.entryCount, issues: run.issueCount, totalIssues: s.issueCount };
      if (s.issueCount > 0) {
        const iss = await kt2.get('/api/gl/issues?pageSize=50');
        out.gl.issues = (iss.items ?? iss).slice(0, 20).map(i => `${i.sourceType} ${i.sourceNo}: ${i.code} ${i.message}`);
        finding(`Định khoản tự động còn ${s.issueCount} vấn đề: ${out.gl.issues.slice(0, 5).join(' | ')}`);
      }
      await save();
    });
    await sim.step(log, 'sổ nhật ký chung + sổ cái 154 chi tiết theo dự án + đối chiếu', async () => {
      const from = fin.gl?.startDate ?? '2026-12-01';
      const ents = await kt2.get(`/api/gl/entries?from=${from}&to=${today}&pageSize=500`);   // sổ NKC toàn công ty (không lọc được theo dự án)
      const items = ents.items ?? [];
      const bySrc = {};
      for (const e of items) bySrc[e.sourceType ?? e.kind] = (bySrc[e.sourceType ?? e.kind] ?? 0) + 1;
      const wip = {};
      const accIds = Object.fromEntries((await kt2.get('/api/gl/accounts')).map(a => [a.code, a.id]));
      for (const acc of ['1541', '1544', '1548', '131', '331', '5112']) {
        const r = await kt2.raw('GET', `/api/gl/reports/account-ledger?accountId=${accIds[acc]}&from=${from}&to=${today}&projectId=${projectId}`);
        wip[acc] = r.status < 300 ? { debit: r.json.data.periodDebit, credit: r.json.data.periodCredit, closing: r.json.data.closingBalance, rows: r.json.data.rows?.length } : { error: `${r.status} ${r.json?.error?.code}` };
      }
      const ledger = await kt2.get(`/api/projects/${projectId}/cost-summary`);
      const tb = await kt2.get(`/api/gl/reports/trial-balance?from=${from}&to=${today}`);
      const rc = await kt2.get('/api/gl/reconciliation');
      const diff = (rc.items ?? rc).filter(x => Math.abs(x.difference ?? 0) > 1 && !(x.explained?.length));
      out.gl = { ...out.gl, entries: items.length, bySource: bySrc, ledger154: wip, trialBalanced: tb.balanced, costSummary: { incurred: ledger.incurred ?? ledger.totalCost ?? null, reconciled: ledger.paymentReconciled },
        reconUnexplained: diff.map(x => `${x.label}: ${fmt(x.difference)}`) };
      if (!tb.balanced) finding('Bảng cân đối số phát sinh không cân sau các nghiệp vụ dự án', { severity: 'Cao' });
      if (!(wip['1544']?.debit > 0) && (out.payments.claims ?? []).length) finding(`Sổ cái 1544 lọc theo dự án ${prj.projectCode} không có phát sinh dù đã có nghiệm thu/hồ sơ thanh toán thầu phụ`, { severity: 'Cao' });
      await save();
      log.ok(`bút toán dự án: ${items.length} ${JSON.stringify(bySrc)}; 154x: ${JSON.stringify(wip)}`);
    });
    await sim.step(log, 'phân bổ chi phí (nguồn chi phí, phân bổ chung theo dự toán – xem trước)', async () => {
      const srcs = await kt2.get(`/api/projects/${projectId}/cost-allocation/sources`);
      const bd = await kt2.get(`/api/projects/${projectId}/cost-allocation/breakdown`);
      const spread = await kt2.raw('POST', `/api/projects/${projectId}/cost-allocation/spread`, { basis: 'BUDGET', sourceTypes: null, onlyIndirect: false, fromDate: null, toDate: null, wbsItemIds: null, reason: 'Xem trước phân bổ (mô phỏng)', apply: false });
      out.gl.allocation = { sources: srcs.length, breakdown: bd.total ?? bd.totals ?? null, spread: spread.status < 300 ? (spread.json.data.sources?.length ?? 0) : `${spread.status} ${spread.json?.error?.code} ${spread.json?.error?.message}` };
      await save();
      log.ok(`phân bổ: ${srcs.length} nguồn; spread: ${JSON.stringify(out.gl.allocation.spread)}`);
    });

    // ============ 10. Quyết toán – thanh lý HĐ thầu phụ (FINAL_SETTLEMENT) =============================================================
    out.settlements.finalSettlements ??= [];
    for (const sub of prj.subcontracts ?? []) {
      await sim.step(log, `quyết toán – thanh lý HĐ thầu phụ ${sub.contractNo ?? sub.contractId}`, async () => {
        if (out.settlements.finalSettlements.some(s => s.contractId === sub.contractId && s.status === 'APPROVED')) return;
        const pos = await kt1.get(`/api/contracts/${sub.contractId}/settlement`).catch(e => (e.status === 404 ? null : Promise.reject(e)));
        const { r: s, byAdmin } = await asRole(kt1, 'lập quyết toán HĐ (POST /api/contracts/{id}/settlement, cần ctr.contract.manage)',
          cl => cl.post(`/api/contracts/${sub.contractId}/settlement`, { settlementDate: today, note: 'Quyết toán theo khối lượng nghiệm thu (mô phỏng)' }));
        const rec = { contractId: sub.contractId, id: s.id ?? s.settlement?.id, byAdmin, figures: { accepted: s.acceptedValue, paid: s.paidValue, retention: s.retentionValue, final: s.finalValue } };
        const sid = rec.id;
        const sub1 = await (byAdmin ? admin : kt1).raw('POST', `/api/settlements/${sid}/submit`);
        if (sub1.status >= 300) {
          rec.status = 'DRAFT'; rec.blocked = `${sub1.json?.error?.code}: ${sub1.json?.error?.message}`;
          out.settlements.finalSettlements.push(rec); await save();
          log.ok(`quyết toán ${sid} chưa trình được (điều kiện): ${rec.blocked}`);
          return;
        }
        await approve(sub1.json.data.workflowInstanceId, `quyết toán HĐ thầu phụ ${sub.contractNo ?? sub.contractId}`);
        const d = await kt1.get(`/api/settlements/${sid}`);
        rec.status = d.status;
        const { byAdmin: liqAdmin } = await asRole(kt1, 'lập biên bản thanh lý (PUT /api/settlements/{id}/liquidation)', cl => cl.put(`/api/settlements/${sid}/liquidation`,
          { place: 'Văn phòng công ty (mô phỏng)', ownerRepName: st.users.gd.fullName, ownerRepTitle: 'Tổng giám đốc', partnerRepName: 'Đại diện thầu phụ (mô phỏng)', partnerRepTitle: 'Giám đốc', note: 'Thanh lý theo quyết toán (mô phỏng)' }));
        const liq = await kt1.get(`/api/settlements/${sid}/liquidation`);
        rec.liquidation = { no: liq.liquidationNo, byAdmin: liqAdmin };
        const c = await kt1.get(`/api/contracts/${sub.contractId}`);
        rec.contractStatus = c.status;
        out.settlements.finalSettlements.push(rec); await save();
        log.ok(`quyết toán ${sid} ${rec.status}; HĐ ${c.contractNo} → ${c.status}; thanh lý ${liq.liquidationNo ?? '-'}`);
      });
    }

    // ============ 11. Quyết toán chi phí dự án (COST_SETTLEMENT) ======================================================================
    await sim.step(log, 'quyết toán chi phí dự án (kt2 lập → qs1 → ktt → gd)', async () => {
      if (out.settlements.costSettlement?.status === 'APPROVED') return;
      let s = out.settlements.costSettlement?.id ? await kt2.get(`/api/cost-settlements/${out.settlements.costSettlement.id}`)
        : await kt2.post(`/api/projects/${projectId}/cost-settlements`, { wbsItemId: null, asOfDate: today, note: 'Quyết toán chi phí đến ngày (mô phỏng)' });
      const head = s.head ?? s;
      out.settlements.costSettlement = { id: head.id, no: head.settlementNo, budget: head.budget, committed: head.committed, incurred: head.incurred, settled: head.settled, status: head.status };
      await save();
      if (head.status === 'DRAFT') {
        const r = await kt2.post(`/api/cost-settlements/${head.id}/submit`, { rowVersion: head.rowVersion });
        const h2 = r.head ?? r;
        await approve(h2.workflowInstanceId, `quyết toán chi phí ${head.settlementNo}`);
      }
      const d = await kt2.get(`/api/cost-settlements/${head.id}`);
      const h = d.head ?? d;
      Object.assign(out.settlements.costSettlement, { budget: h.budget, committed: h.committed, incurred: h.incurred, settled: h.settled, eac: h.estimateAtCompletion, status: h.status,
        warnings: (d.warnings ?? []).map(w => w.code) });
      await save();
      log.ok(`quyết toán chi phí ${h.settlementNo}: ngân sách ${fmt(h.budget)}, cam kết ${fmt(h.committed)}, phát sinh ${fmt(h.incurred)}, đã thanh toán ${fmt(h.settled)} → ${h.status} [${out.settlements.costSettlement.warnings.join(',')}]`);
    });

    // ============ 12. Kết chuyển cuối kỳ (xem trước), BCTC, thuế GTGT, dòng tiền ====================================================
    const monthEnd = '2026-12-31';
    await sim.step(log, 'kết chuyển cuối kỳ tháng 12 – xem trước', async () => {
      const r = await ktt.raw('POST', '/api/gl/closings/preview', { from: '2026-12-01', to: monthEnd, cogs: null, vatOffset: true, citAmount: null, carryForward: false, note: null, confirm: false, revalue: true });
      if (r.status >= 300) {
        // kỳ chưa kết thúc → thử đến hôm nay
        const r2 = await ktt.raw('POST', '/api/gl/closings/preview', { from: '2026-12-01', to: today, vatOffset: true, confirm: false });
        out.gl.closingPreview = { monthEnd: `${r.status} ${r.json?.error?.code} ${r.json?.error?.message}`, toToday: r2.status < 300 ? summarizeClosing(r2.json.data) : `${r2.status} ${r2.json?.error?.code} ${r2.json?.error?.message}` };
      } else out.gl.closingPreview = summarizeClosing(r.json.data);
      await save();
      log.ok(`kết chuyển (xem trước): ${JSON.stringify(out.gl.closingPreview).slice(0, 400)}`);
    });
    await sim.step(log, 'BCTC B01 / B02 / B03', async () => {
      const b01 = await kt2.get(`/api/gl/statements/b01?asOf=${today}`);
      const b02 = await kt2.get(`/api/gl/statements/b02?from=2026-12-01&to=${today}`);
      const b03 = await kt2.get(`/api/gl/statements/b03?from=2026-12-01&to=${today}`);
      const line = (st, c) => (st.lines ?? []).find(l => l.code === c)?.current ?? (st.lines ?? []).find(l => l.code === c)?.amount ?? null;
      out.gl.b01 = { assets: line(b01, '270'), liabEq: line(b01, '440'), checks: (b01.checks ?? []).filter(c => !c.ok).map(c => c.label ?? c.message) };
      out.gl.b02 = { revenue: line(b02, '01'), netRevenue: line(b02, '10'), cogs: line(b02, '11'), profit: line(b02, '60') };
      out.gl.b03 = { opening: line(b03, '60'), net: line(b03, '50'), closing: line(b03, '70'), checks: (b03.checks ?? []).filter(c => !c.ok).map(c => c.label ?? c.message) };
      if (out.gl.b01.assets != null && Math.round(out.gl.b01.assets) !== Math.round(out.gl.b01.liabEq)) finding(`B01: tổng tài sản ${fmt(out.gl.b01.assets)} ≠ tổng nguồn vốn ${fmt(out.gl.b01.liabEq)}`, { severity: 'Cao' });
      if (out.gl.b01.checks.length) finding(`B01 kiểm tra không đạt: ${out.gl.b01.checks.join('; ')}`);
      if (out.gl.b03.checks.length) finding(`B03 kiểm tra không đạt: ${out.gl.b03.checks.join('; ')}`);
      await save();
      log.ok(`B01 TS=${fmt(out.gl.b01.assets)} NV=${fmt(out.gl.b01.liabEq)}; B02 DT=${fmt(out.gl.b02.revenue)} LN=${fmt(out.gl.b02.profit)}; B03 tiền cuối=${fmt(out.gl.b03.closing)}`);
    });
    await sim.step(log, 'tờ khai thuế GTGT 01/GTGT tháng 12/2026 (lập, không nộp)', async () => {
      if (out.gl.taxReturn) return;
      const ex = (await kt2.get('/api/gl/tax-returns?year=2026')).find(r => r.formCode === '01/GTGT' && r.periodKind === 'M' && r.periodNo === 12 && r.status !== 'CANCELLED');
      let id = ex?.id;
      if (!id) {
        const r = await kt2.raw('POST', '/api/gl/tax-returns', { formCode: '01/GTGT', periodKind: 'M', year: 2026, periodNo: 12, supplement: false, taxRate: null });
        // dự án khác chạy song song vừa lập tờ khai cùng kỳ → dùng tờ khai đó
        const raced = r.status === 422 && r.json?.error?.code === 'TAX_PERIOD_OVERLAP'
          ? (await kt2.get('/api/gl/tax-returns?year=2026')).find(x => x.formCode === '01/GTGT' && x.status !== 'CANCELLED' && ((x.periodKind === 'M' && x.periodNo === 12) || (x.periodKind === 'Q' && x.periodNo === 4)))
          : null;
        if (raced) id = raced.id;
        else if (r.status >= 300) {
          const q = await kt2.raw('POST', '/api/gl/tax-returns', { formCode: '01/GTGT', periodKind: 'Q', year: 2026, periodNo: 4, supplement: false, taxRate: null });
          if (q.status >= 300) throw new sim.SimError(q.status, q.json?.error?.code, `${r.json?.error?.message} / ${q.json?.error?.message}`, 'POST', '/api/gl/tax-returns');
          id = (q.json.data.return ?? q.json.data).id;
        } else id = (r.json.data.return ?? r.json.data).id;
      }
      const d = await kt2.get(`/api/gl/tax-returns/${id}`);
      const L = c => d.lines.find(l => l.code === c)?.amount ?? null;
      out.gl.taxReturn = { id, form: d.return.formCode, period: d.periodLabel, status: d.return.status, inputVat: L('25'), outputVat: L('28') ?? L('27'), payable: L('40'), carry: L('43'),
        failedChecks: (d.checks ?? []).filter(c => !c.ok).map(c => c.label ?? c.message) };
      await save();
      log.ok(`tờ khai ${d.return.formCode} ${d.periodLabel} ${d.return.status}: thuế đầu vào [25]=${fmt(out.gl.taxReturn.inputVat)}, đầu ra=${fmt(out.gl.taxReturn.outputVat)}, phải nộp [40]=${fmt(out.gl.taxReturn.payable)}`);
    });
    await sim.step(log, 'dự báo dòng tiền dự án + công ty + khoản dự kiến', async () => {
      if (!out.gl.cashflowItem) {
        const it = await kt1.post('/api/cashflow/items', { projectId, direction: 'IN', category: 'CUSTOMER', description: 'CĐT dự kiến thanh toán đợt 2 (mô phỏng)', amount: 5e9, startDate: addDays(today, 30), recurrence: null, endDate: null });
        out.gl.cashflowItem = it.id;
      }
      const pf = await kt1.get(`/api/projects/${projectId}/cashflow?horizonDays=90`);
      const cf = await ktt.get('/api/cashflow?horizonDays=90');
      const wc = await ktt.get(`/api/cashflow/working-capital?projectId=${projectId}`);
      out.gl.cashflow = { projectIn: pf.totalIn, projectOut: pf.totalOut, projectNet: pf.net, companyOpening: cf.openingBalance, companyClosing: cf.closingBalance, companyLowest: cf.lowestBalance,
        lowestDate: cf.lowestDate, fundingGap: cf.fundingGap, wcReceivables: wc.receivablesOpen, wcPayables: wc.payablesOpen, wcAdvancesPaidUnrecovered: wc.advancesPaidUnrecovered, workingCapital: wc.workingCapital };
      await save();
      log.ok(`dòng tiền: ${JSON.stringify(out.gl.cashflow)}`);
    });

    out.payments.findings = findings;
    await save();
    log.ok(`phase 08 ${code}: ${findings.length} phát hiện`);
  },
};

function summarizeClosing(p) {
  return { entries: (p.entries ?? p.drafts ?? []).length, lines: (p.entries ?? p.drafts ?? []).reduce((a, e) => a + (e.lines?.length ?? 0), 0), warnings: (p.warnings ?? p.issues ?? []).slice(0, 5),
    profit: p.profit ?? p.result ?? null };
}
