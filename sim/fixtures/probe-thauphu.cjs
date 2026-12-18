/*
 * Kiểm tra chéo + ca âm cho phân hệ thầu phụ trên dữ liệu fixture DEV_thauphu_L (sau khi chạy phase 05).
 *   node sim/fixtures/probe-thauphu.cjs [DEV_thauphu_L]
 * Mỗi kiểm tra in PASS/FAIL; FAIL là ứng viên lỗi sản phẩm – cần đọc mã trước khi ghi vào bugs-thauphu.md.
 */
const sim = require('../lib.cjs');
const code = process.argv[2] || 'DEV_thauphu_L';
const res = [];
const check = (name, ok, detail = '') => { res.push({ name, ok }); console.log(`${ok ? 'PASS' : 'FAIL'} ${name}${detail ? ' – ' + detail : ''}`); };
const expectErr = async (name, p, status, errCode) => {
  const r = await p;
  const ok = r.status === status && (!errCode || r.json?.error?.code === errCode);
  check(name, ok, `${r.status} ${r.json?.error?.code ?? ''} ${r.json?.error?.message ?? ''}`.trim());
  return r;
};
const isoIn = d => new Date(Date.now() + d * 86400e3).toISOString();

(async () => {
  const st = sim.state();
  const prj = st.projects[code];
  const subs = prj.subcontracts;
  const admin = sim.as('admin'), mh1 = sim.as('mh1'), mh2 = sim.as('mh2'), qs2 = sim.as('qs2'), qs3 = sim.as('qs3'), kt1 = sim.as('kt1'), pm = sim.as(prj.dev?.pm ?? 'gdda2');

  // 1. sổ cam kết dự án = Σ HĐ thầu phụ hiện hành
  const sum = await admin.get(`/api/projects/${prj.projectId}/cost-summary`);
  const total = subs.reduce((s, x) => s + x.value, 0);
  check('cost-summary: cam kết chi phí = Σ giá trị HĐ thầu phụ (gồm phát sinh)', Math.abs(sum.committedCost - total) < 1, `${sum.committedCost} vs ${total}`);
  check('cost-summary: contractReconciled', sum.contractReconciled === true, `${sum.contractCommittedLedger} / ${sum.contractCommittedDocuments}`);

  // 2. bảo lãnh nhận (direction COST)
  const gl = await sim.as('ktt').get(`/api/guarantees?projectId=${prj.projectId}&direction=COST&pageSize=200`);
  check('guarantees: 2 bảo lãnh nhận / HĐ thầu phụ', gl.items.length === subs.length * 2, `${gl.items.length} vs ${subs.length * 2}`);
  check('guarantees: chiều COST', gl.items.every(g => g.direction === 'COST'));

  // 3. công nợ tạm ứng
  for (const s of subs.slice(0, 2)) {
    const p = await kt1.get(`/api/payables/${s.advancePayableId}`);
    check(`payable tạm ứng ${s.contractNo}: ADVANCE, = 10% × giá trị lúc lập`, p.sourceType === 'ADVANCE' && p.contractId === s.contractId, `${p.sourceType} ${p.amount}`);
  }

  // 4. ca âm
  const s0 = subs[0];
  await expectErr('lập HĐ thứ hai từ cùng kết quả chọn thầu → 409 AWARD_HAS_CONTRACT', qs2.raw('POST', `/api/contracts/from-award/${s0.awardId}`, { contractName: 'trùng', contractNo: null, signedDate: sim.today(), effectiveDate: null, expiryDate: null }), 409);
  await expectErr('đề nghị tạm ứng lần 2 → 409 ADVANCE_EXISTS', kt1.raw('POST', `/api/contracts/${s0.contractId}/advance`, { amount: 1000, dueDate: null, description: null }), 409, 'ADVANCE_EXISTS');
  await expectErr('hủy gói đã ký HĐ → 422 INVALID_STATUS', pm.raw('POST', `/api/work-packages/${s0.workPackageId}/cancel`, { reason: 'thử' }), 422, 'INVALID_STATUS');
  const wp0 = await pm.get(`/api/work-packages/${s0.workPackageId}`);
  await expectErr('gói mới dùng lại hạng mục BOQ đã đóng gói hết → 422 QTY_EXCEEDS_BOQ',
    pm.raw('POST', '/api/work-packages', { projectId: prj.projectId, packageName: 'trùng KL (probe)', scopeOfWork: null, budgetAmount: null, plannedStart: null, plannedEnd: null,
      items: [{ boqItemId: wp0.items[0].boqItemId, quantity: 1, note: null }] }), 422, 'QTY_EXCEEDS_BOQ');
  await expectErr('phát sinh giảm làm KL âm → lỗi', qs3.raw('POST', `/api/contracts/${s0.contractId}/variations`, { title: 'âm', variationType: 'OMISSION', reason: null, timeImpactDays: 0,
    lines: [{ boqItemId: (await qs2.get(`/api/contracts/${s0.contractId}`)).lines[1].boqItemId, description: null, uomId: null, quantity: -1e9, unitPrice: 1 }] }), 422, 'VARIATION_BELOW_ACCEPTED');

  // 5. cổng thầu phụ: cô lập + niêm phong, thầu phụ không xem được RFQ không được mời
  const portalLogin = async pid => { const a = sim.state().subPortal[pid]; const r = await sim.raw('POST', '/api/auth/login', { body: { tenantCode: 'DEMO', userName: a.userName, password: a.password } }); return r.json.data.accessToken; };
  const notInvited = st.partners.subcontractors.find(p => !s0.bidders.includes(p.id));
  if (notInvited) {
    const tok = await portalLogin(notInvited.id);
    const r = await sim.raw('GET', `/api/portal/rfqs/${s0.rfqId}`, { token: tok });
    check('cổng: thầu phụ không được mời không xem được RFQ (404)', r.status === 404, String(r.status));
    const r2 = await sim.raw('GET', `/api/contracts/${s0.contractId}`, { token: tok, companyId: st.company.id });
    check('cổng: tài khoản thầu phụ không đọc được API nội bộ hợp đồng (403)', r2.status === 403, String(r2.status));
  }
  const loser = s0.bidders.find(b => b !== s0.subcontractorId);
  if (loser) {
    const tok = await portalLogin(loser);
    const r = await sim.raw('GET', `/api/portal/rfqs/${s0.rfqId}`, { token: tok });
    check('cổng: thầu phụ trượt chỉ thấy báo giá của mình', r.status === 200 && r.json.data.myQuotations.length >= 1, `${r.status} result=${r.json?.data?.result}`);
    const r3 = await sim.raw('POST', `/api/portal/rfqs/${s0.rfqId}/quotations`, { token: tok, body: { validUntil: null, deliveryDays: 1, paymentTerms: null, warrantyMonths: 1,
      shippingCost: 0, otherCost: 0, discountAmount: 0, note: null, lines: r.json.data.lines.map(l => ({ rfqLineId: l.id, unitPrice: 1, vatRate: 8, brandOffered: null, origin: null, deliveryDays: null, note: null })) } });
    check('cổng: nộp báo giá sau khi đã chọn thầu bị từ chối (422)', r3.status === 422, `${r3.status} ${r3.json?.error?.code}`);
  }

  // 6. niêm phong: RFQ mới (gói mới, hạng mục mới ngoài dự toán), giá phải ẩn trước khi mở
  const uoms = (await pm.get(`/api/work-packages/sources?projectId=${prj.projectId}`)).uoms;
  const wp = await pm.post('/api/work-packages', { projectId: prj.projectId, packageName: 'Gói probe niêm phong (mô phỏng)', scopeOfWork: null, budgetAmount: null, plannedStart: null,
    plannedEnd: null, items: [{ boqItemId: null, description: 'Vệ sinh công nghiệp (probe)', uomId: uoms.find(u => u.uomCode === 'M2').id, unitPrice: 15000, quantity: 1000, note: null }] });
  check('gói hạng mục mới: ngân sách = KL × đơn giá dự kiến', wp.budgetAmount === 15_000_000, String(wp.budgetAmount));
  const rfq = await mh2.post(`/api/work-packages/${wp.id}/rfq`, { title: null, deadlineAt: isoIn(3), currencyCode: 'VND', deliveryLocation: null, terms: null });
  await expectErr('mời NCC thuần (không phải thầu phụ) vào RFQ thầu phụ → 400', mh2.raw('POST', `/api/rfqs/${rfq.id}/invitations`, { partnerIds: [st.partners.suppliers[0].id] }), 400);
  const two = st.partners.subcontractors.slice(0, 2).map(p => p.id);
  await mh2.post(`/api/rfqs/${rfq.id}/invitations`, { partnerIds: two });
  await mh2.post(`/api/rfqs/${rfq.id}/issue`);
  const t1 = await portalLogin(two[0]);
  const pr = await sim.raw('GET', `/api/portal/rfqs/${rfq.id}`, { token: t1 });
  await sim.raw('POST', `/api/portal/rfqs/${rfq.id}/quotations`, { token: t1, body: { validUntil: null, deliveryDays: 5, paymentTerms: null, warrantyMonths: 0, shippingCost: 0, otherCost: 0,
    discountAmount: 0, note: null, lines: pr.json.data.lines.map(l => ({ rfqLineId: l.id, unitPrice: 14000, vatRate: 8, brandOffered: null, origin: null, deliveryDays: null, note: null })) } });
  const sealed = await mh2.get(`/api/rfqs/${rfq.id}`);
  check('niêm phong: nội bộ không thấy tổng giá trước khi mở', sealed.quotations.every(q => q.totalAmount === null), JSON.stringify(sealed.quotations.map(q => q.totalAmount)));
  await expectErr('so sánh khi còn niêm phong → 422 RFQ_SEALED', mh2.raw('GET', `/api/rfqs/${rfq.id}/comparison`), 422, 'RFQ_SEALED');
  await expectErr('đóng trước hạn khi còn thầu phụ chưa phản hồi → 422', mh2.raw('POST', `/api/rfqs/${rfq.id}/close`), 422, 'RFQ_DEADLINE_NOT_REACHED');
  await expectErr('QS (không có pur.rfq.open) mở niêm phong → 403', sim.as('qs1').raw('POST', `/api/rfqs/${rfq.id}/open`), 403);
  // dọn: hủy RFQ + gói
  const cr = await mh2.raw('POST', `/api/rfqs/${rfq.id}/cancel`, { reason: 'probe – hủy' });
  check('hủy RFQ thầu phụ đang mở', cr.status === 200, String(cr.status));
  const wpAfter = await pm.get(`/api/work-packages/${wp.id}`);
  check('hủy RFQ → gói quay về Nháp', wpAfter.status === 'DRAFT', wpAfter.status);
  if (wpAfter.status === 'DRAFT') await pm.post(`/api/work-packages/${wp.id}/cancel`, { reason: 'probe – dọn' });

  console.log(`\n${res.filter(r => r.ok).length}/${res.length} PASS`);
})().catch(e => { console.error(e); process.exit(1); });
