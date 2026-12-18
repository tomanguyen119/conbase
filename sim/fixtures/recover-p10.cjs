/*
 * Khôi phục P10 sau khi chuỗi chạy nền chạy phase 08 (quyết toán chi phí dự án) trước khi phase 07 xong:
 *  1. kt2 yêu cầu MỞ LẠI quyết toán chi phí (có lý do) → quy trình duyệt COST_SETTLEMENT duyệt việc mở lại;
 *  2. các biên bản nghiệm thu thầu phụ đã trình nhưng bị chặn WBS_SETTLED → duyệt tiếp bằng đúng người được giao;
 *  3. ghi biên bản vào state theo đợt (ngày nghiệm thu) để phase 07 không lập trùng;
 *  4. xóa đánh dấu quyết toán trong state để phase 08 lập quyết toán mới sau khi thi công xong.
 * Mọi thao tác qua API thật, không sửa DB trực tiếp.  node sim/fixtures/recover-p10.cjs
 */
const sim = require('../lib.cjs');
const CODE = 'P10';

(async () => {
  const st = sim.state(); const p = st.projects[CODE];
  const kt2 = sim.as('kt2');
  const cs = p.settlements?.costSettlement;
  if (cs?.id) {
    let d = await kt2.get(`/api/cost-settlements/${cs.id}`); let h = d.head ?? d;
    console.log('quyết toán', h.settlementNo, h.status);
    if (h.status === 'APPROVED') {
      d = await kt2.post(`/api/cost-settlements/${cs.id}/reopen`, { reason: 'Lập quyết toán khi thi công chưa xong (mô phỏng chạy sai thứ tự) – mở lại để ghi nghiệm thu thầu phụ còn lại', rowVersion: h.rowVersion });
      h = d.head ?? d;
      console.log('yêu cầu mở lại →', h.status, 'quy trình', h.workflowInstanceId ?? h.reopenWorkflowInstanceId);
    }
    d = await kt2.get(`/api/cost-settlements/${cs.id}`); h = d.head ?? d;
    if (h.status === 'REOPEN_PENDING') {
      const inst = h.reopenWorkflowInstanceId ?? h.workflowInstanceId;
      const r = await sim.approveAll(inst);
      console.log('duyệt mở lại:', r.status);
    }
    d = await kt2.get(`/api/cost-settlements/${cs.id}`); h = d.head ?? d;
    console.log('quyết toán sau mở lại:', h.status);
    if (h.status === 'APPROVED') throw new Error('quyết toán chưa được mở lại');
  }

  // biên bản thầu phụ đang chờ duyệt
  const ks1 = sim.as('ks1');
  const subIds = new Set((p.subcontracts ?? []).map(s => s.contractId));
  const list = (await ks1.get(`/api/acceptances?projectId=${p.projectId}&pageSize=500`)).items ?? [];
  const mine = list.filter(a => a.acceptanceType === 'SUBCONTRACTOR' && subIds.has(a.contractId));
  // bản nháp bị chặn khi trình (khối lượng tính khi chưa có biên bản nào được duyệt → lũy kế sai): hủy, phase 07 lập lại đúng
  const drafts = mine.filter(a => a.status === 'DRAFT');
  for (const a of drafts) await ks1.post(`/api/acceptances/${a.id}/cancel`);
  console.log('hủy bản nháp bị chặn:', drafts.length);
  const pending = mine.filter(a => a.status === 'PENDING_APPROVAL').sort((x, y) => String(x.acceptanceDate).localeCompare(String(y.acceptanceDate)));
  console.log('biên bản thầu phụ chờ duyệt:', pending.length);
  const rounds = (p.acceptances ?? []).map(a => [a.date, a.round]);
  const roundOf = date => { const r = rounds.find(([d]) => d === date); return r ? r[1] : null; };
  for (const a0 of pending) {
    const a1 = await ks1.get(`/api/acceptances/${a0.id}`);
    await sim.approveAll(a1.workflowInstanceId);
    const a = await ks1.get(`/api/acceptances/${a0.id}`);
    const k = roundOf(String(a.acceptanceDate).slice(0, 10));
    const sub = p.subcontracts.find(s => s.contractId === a.contractId);
    console.log(a.acceptanceNo, a.status, 'đợt', k, sub?.packageCode);
    if (k == null || a.status !== 'APPROVED') continue;
    await sim.updateState(s => {
      const q = s.projects[CODE];
      const rec = { round: k, contractId: a.contractId, packageCode: sub?.packageCode, id: a.id, no: a.acceptanceNo, date: String(a.acceptanceDate).slice(0, 10), total: a.totalAmount, status: a.status, recovered: true };
      q.subAcceptances = [...(q.subAcceptances ?? []).filter(x => !(x.round === k && x.contractId === a.contractId)), rec];
      q.thicong.done ??= {}; q.thicong.done[k] ??= {};
      q.thicong.done[k].subs = { ...(q.thicong.done[k].subs ?? {}), [a.contractId]: a.id };
    });
  }
  // quyết toán đã mở lại được lưu vào lịch sử; phase 08 lập quyết toán mới khi thi công xong
  await sim.updateState(s => { const q = s.projects[CODE]; const c = q.settlements?.costSettlement;
    if (c) { q.settlements.previousCostSettlements = [...(q.settlements.previousCostSettlements ?? []), { ...c, status: 'REOPENED' }]; delete q.settlements.costSettlement; } });
  console.log('xong');
})().catch(e => { console.error('LỖI', e.message); process.exit(1); });
