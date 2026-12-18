/*
 * Fixture DEV_thuongmai cho agent "thuongmai" (phase 01 + 03): một chủ đầu tư riêng "(DEV fixture)" và một kế hoạch dự án 120 tỷ ghi vào
 * state.projects.DEV_thuongmai.plan. Phase 03 cần `bidEstimate` (do phase 02 ghi khi chạy thật) – fixture tự ghi bản giả định.
 *   node sim/fixtures/dev-thuongmai.cjs [plan|estimate] [CODE] [giá trị VND, mặc định 120e9]
 */
const sim = require('../lib.cjs');

(async () => {
  const [, , what = 'plan', code = 'DEV_thuongmai', valueArg] = process.argv;
  if (what === 'plan') {
    let st = sim.state();
    if (st.projects[code]?.plan) { console.log('đã có', JSON.stringify(st.projects[code].plan)); return; }
    const p = await sim.as('admin').post('/api/partners', { partnerName: `Ban QLDA thử nghiệm ${code} (DEV fixture)`, partnerType: 'ORGANIZATION', isInvestor: true,
      isCustomer: true, isSupplier: false, isSubcontractor: false, isCompetitor: false, status: 'ACTIVE', email: null });
    await sim.updateState(s => {
      s.projects[code] ??= {};
      s.projects[code].plan = { code, name: `Nhà điều hành thử nghiệm ${code} (DEV fixture)`, value: Number(valueArg ?? 120e9), investorPartnerId: p.id,
        investor: p.partnerName, pm: 'gdda1', site: 'cht1' };
    });
    console.log('plan OK', p.id);
  } else if (what === 'estimate') {
    const st = sim.state();
    const plan = st.projects[code].plan ?? st.projectPlan.find(x => x.code === code);
    const total = Math.round(plan.value * 0.985 / 1e6) * 1e6; // giả định: dự toán dự thầu (gồm VAT) thấp hơn giá trị kế hoạch 1,5%
    await sim.updateState(s => { s.projects[code].bidEstimate = { id: null, boqId: null, total, vatPct: 8, assumed: true,
      breakdown: { MATERIAL: 0.52, LABOR: 0.18, EQUIPMENT: 0.08, SUBCONTRACT: 0.12, SITE_OVERHEAD: 0.04 } }; });
    console.log('bidEstimate giả định', total);
  }
})().catch(e => { console.error(e); process.exit(1); });
