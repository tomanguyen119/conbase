/*
 * Phase 01 – Cơ hội kinh doanh → gói thầu → hồ sơ dự thầu → bảo lãnh dự thầu → quyết định dự thầu (BID_DECISION).
 * Người làm: kd1 (dự án lẻ) / kd2 (dự án chẵn) phụ trách cơ hội & gói thầu, người còn lại hỗ trợ; qs1 xác nhận yêu cầu kỹ thuật;
 * pgd → gd duyệt quyết định dự thầu theo quy trình HT_BID_DECISION.
 * DỮ LIỆU MÔ PHỎNG: giá trị, ngân hàng, số bảo lãnh, đối thủ là giả lập.
 *
 * ĐỌC  state: projectPlan[code], partners.investors[code], partners.competitors, users
 * GHI  state.projects[code]: opportunityId, opportunityCode, tenderId, tenderPackageId, tenderCode, tenderDeadline, bidSecurityAmount,
 *                            bidBond {id, guaranteeNo, bank, amount, expiryDate}, bidEvaluationId, bidDecisionInstanceId, competitors[], requirementIds[]
 */
const sim = require('../lib.cjs');
const { readState, step, as } = require('./_thuongmai-util.cjs');

const BANKS = ['Ngân hàng TMCP Đầu tư và Phát triển – CN Bình Dương (mô phỏng)', 'Ngân hàng TMCP Công Thương – CN Thủ Dầu Một (mô phỏng)',
  'Ngân hàng TMCP Ngoại thương – CN Sóng Thần (mô phỏng)', 'Ngân hàng TMCP Quân đội – CN Bình Dương (mô phỏng)'];
const TYPE_BY_CODE = { P01: 'CIVIL', P02: 'INDUSTRIAL', P03: 'CIVIL', P04: 'CIVIL', P05: 'TRANSPORT', P06: 'CIVIL', P07: 'CIVIL', P08: 'INFRASTRUCTURE', P09: 'INFRASTRUCTURE', P10: 'CIVIL' };
const LOCATION = { P01: 'Thị xã Phú Mỹ, Bà Rịa – Vũng Tàu', P02: 'KCN Tân Uyên, Bình Dương', P03: 'Quận 7, TP. Hồ Chí Minh', P04: 'TP. Thủ Dầu Một, Bình Dương',
  P05: 'Huyện Phú Giáo, Bình Dương', P06: 'TP. Thủ Đức, TP. Hồ Chí Minh', P07: 'TP. Biên Hòa, Đồng Nai', P08: 'Huyện Nhơn Trạch, Đồng Nai',
  P09: 'Huyện Bàu Bàng, Bình Dương', P10: 'TP. Vũng Tàu, Bà Rịa – Vũng Tàu' };

const save = (code, patch) => sim.updateState(s => { Object.assign(s.projects[code], patch); });

module.exports = {
  key: '01-cohoi-dauthau',
  needs: [],
  async run(code, log) {
    const st = readState();
    const plan = st.projectPlan.find(p => p.code === code) ?? st.projects[code]?.plan;
    if (!plan) throw new Error(`không có kế hoạch cho ${code}`);
    const prj = () => readState().projects[code];
    const n = Number(code.replace(/\D/g, '')) || 1;
    const ownerKey = n % 2 === 1 ? 'kd1' : 'kd2';
    const helperKey = ownerKey === 'kd1' ? 'kd2' : 'kd1';
    const kd = as(ownerKey), kdh = as(helperKey);
    const U = k => st.users[k].id;
    const keyOf = id => Object.entries(st.users).find(([, u]) => u.id === id)?.[0] ?? null;
    const investor = plan.investorPartnerId ?? st.partners.investors[code];
    const big = plan.value >= 500e9;
    const months = plan.value < 100e9 ? 12 : plan.value < 500e9 ? 18 : plan.value < 1000e9 ? 24 : 36;

    // ---------- danh mục tham chiếu (có sẵn trong hệ thống)
    const types = await step(log, 'đọc danh mục loại dự án', () => kd.get('/api/lookups/PROJECT_TYPE')) ?? [];
    const sources = await step(log, 'đọc danh mục nguồn khách hàng', () => kd.get('/api/lookups/LEAD_SOURCE')) ?? [];
    const lk = (list, c) => list.find(x => (x.code ?? x.valueCode) === c)?.id ?? null;
    const projectTypeId = lk(types, TYPE_BY_CODE[code] ?? 'CIVIL');
    const sourceId = lk(sources, plan.value >= 180e9 ? 'TENDER_PORTAL' : n % 3 === 0 ? 'EXISTING_CLIENT' : 'REFERRAL');

    // ---------- 1. cơ hội kinh doanh
    if (!prj().opportunityId) {
      const o = await step(log, `${ownerKey} tạo cơ hội kinh doanh ${plan.name}`, () => kd.post('/api/crm/opportunities', {
        opportunityCode: null, opportunityName: plan.name.replace(' (HT)', '') + ' (HT)', customerPartnerId: investor, investorPartnerId: investor, contactId: null,
        sourceId, projectTypeId, location: LOCATION[code] ?? 'Bình Dương', estimatedValue: plan.value, winProbability: 25,
        expectedAwardDate: sim.today(40), ownerUserId: U(ownerKey),
        description: `Cơ hội thi công ${plan.name} – chủ đầu tư ${plan.investor}. Quy mô dự kiến ${(plan.value / 1e9).toLocaleString('vi-VN')} tỷ đồng, thời gian thi công khoảng ${months} tháng. (mô phỏng)`,
      }), { required: true });
      await save(code, { opportunityId: o.id, opportunityCode: o.opportunityCode });
    }
    const oppId = prj().opportunityId;

    // ---------- 2. hoạt động chăm sóc khách hàng
    if (!prj().activitiesDone) {
      const acts = [
        ['MEETING', 'Gặp chủ đầu tư giới thiệu năng lực công ty', 'Đã trình bày hồ sơ năng lực, 5 công trình tương tự. CĐT quan tâm, hẹn gửi hồ sơ mời thầu.'],
        ['VISIT', 'Khảo sát hiện trường dự án', 'Mặt bằng đã giải phóng, đường vào công trường thuận lợi, nguồn điện nước tạm có sẵn.'],
        ['CALL', 'Trao đổi tiến độ phát hành hồ sơ mời thầu', 'CĐT dự kiến phát hành HSMT trong tuần, hình thức đấu thầu rộng rãi qua mạng.'],
      ];
      if (big) acts.push(['MEETING', 'Làm việc với ngân hàng về hạn mức bảo lãnh cho gói thầu lớn', 'Ngân hàng xác nhận hạn mức bảo lãnh dự thầu và thực hiện hợp đồng đủ cho gói thầu.']);
      let done = 0;
      for (const [i, [type, subject, outcome]] of acts.entries()) {
        const who = i % 2 === 0 ? kd : kdh;
        const a = await step(log, `${who.key} ghi hoạt động ${type}: ${subject}`, () => who.post('/api/crm/activities', {
          activityType: type, subject: `${subject} (mô phỏng)`, description: null, partnerId: null, contactId: null, opportunityId: oppId,
          scheduledAt: `${sim.today(-10 + i * 2)}T02:00:00Z`, ownerUserId: who.id,
        }));
        if (a && await step(log, `${who.key} hoàn thành hoạt động #${a.id}`, () => who.post(`/api/crm/activities/${a.id}/complete`, { outcome, cancel: false }))) done++;
      }
      // thiếu kết quả → máy chủ phải từ chối
      const t = await step(log, 'kiểm tra: hoàn thành hoạt động không ghi kết quả bị từ chối', async () => {
        const a = await kdh.post('/api/crm/activities', { activityType: 'TASK', subject: 'Chuẩn bị hồ sơ pháp lý công ty (mô phỏng)', description: null, partnerId: null,
          contactId: null, opportunityId: oppId, scheduledAt: `${sim.today(1)}T02:00:00Z`, ownerUserId: kdh.id });
        const r = await kdh.raw('POST', `/api/crm/activities/${a.id}/complete`, { outcome: null, cancel: false });
        if (r.status !== 422 && r.status !== 400) throw new Error(`mong đợi 400/422, nhận ${r.status}`);
        await kdh.post(`/api/crm/activities/${a.id}/complete`, { outcome: 'Đã chuẩn bị đủ hồ sơ pháp lý.', cancel: false });
        return a;
      });
      await save(code, { activitiesDone: done + (t ? 1 : 0) });
    }

    // ---------- 3. chuyển giai đoạn cơ hội
    for (const [stage, prob] of [['QUALIFIED', 35], ['PROPOSAL', 45], ['TENDERING', 50]]) {
      const o = await kd.get(`/api/crm/opportunities/${oppId}`);
      const order = ['LEAD', 'QUALIFIED', 'PROPOSAL', 'TENDERING', 'NEGOTIATION', 'WON', 'LOST', 'CANCELLED'];
      if (order.indexOf(o.stage) >= order.indexOf(stage)) continue;
      await step(log, `${ownerKey} chuyển giai đoạn cơ hội → ${stage}`, () => kd.post(`/api/crm/opportunities/${oppId}/stage`, { stage, lostReason: null, convertedProjectId: null }));
      if (stage === 'PROPOSAL') {
        // cập nhật xác suất thắng khi đã nắm HSMT
        await step(log, `${ownerKey} cập nhật xác suất thắng ${prob}%`, async () => {
          const cur = await kd.get(`/api/crm/opportunities/${oppId}`);
          return kd.put(`/api/crm/opportunities/${oppId}`, { opportunityCode: cur.opportunityCode, opportunityName: cur.opportunityName, customerPartnerId: cur.customerPartnerId,
            investorPartnerId: cur.investorPartnerId, contactId: cur.contactId, sourceId: cur.sourceId, projectTypeId: cur.projectTypeId, location: cur.location,
            estimatedValue: cur.estimatedValue, winProbability: prob, expectedAwardDate: cur.expectedAwardDate, ownerUserId: cur.ownerUserId,
            description: cur.description, rowVersion: cur.rowVersion });
        });
      }
    }
    await step(log, 'kiểm tra: pipeline có cơ hội ở giai đoạn TENDERING', async () => {
      const pl = await kd.get('/api/crm/pipeline');
      const s = pl.find(x => x.stage === 'TENDERING');
      if (!s || s.count < 1) throw new Error(`pipeline TENDERING = ${JSON.stringify(s)}`);
    });

    // ---------- 4. gói thầu
    const packageValue = Math.round(plan.value * 1.03 / 1e6) * 1e6;      // giá gói thầu CĐT công bố (mô phỏng: +3%)
    const bidSecurity = Math.round(packageValue * (plan.value >= 1000e9 ? 0.01 : 0.015) / 1e6) * 1e6; // bảo đảm dự thầu 1–1,5% (mô phỏng)
    const deadline = `${sim.today(25)}T02:00:00Z`;                          // 09:00 giờ VN
    if (!prj().tenderId) {
      const t = await step(log, `${ownerKey} tạo gói thầu từ cơ hội`, () => kd.post('/api/tenders', {
        packageCode: null, packageName: `Gói thầu thi công xây dựng – ${plan.name}`, projectId: null, opportunityId: oppId, investorPartnerId: investor,
        estimatedValue: packageValue, plannedBudget: Math.round(plan.value * 0.004 / 1e6) * 1e6 /* chi phí lập HSDT */, bidSecurityAmount: bidSecurity,
        issueDate: sim.today(-3), submissionDeadline: deadline, openingDate: `${sim.today(25)}T03:00:00Z`, ownerUserId: U(ownerKey),
        contractType: plan.value >= 450e9 ? 'UNIT_PRICE' : 'LUMP_SUM',
      }), { required: true });
      await save(code, { tenderId: t.id, tenderPackageId: t.id, tenderCode: t.packageCode, tenderDeadline: deadline, bidSecurityAmount: bidSecurity, packageValue });
    }
    const tenderId = prj().tenderId;
    await step(log, 'kiểm tra: cơ hội hiển thị gói thầu liên kết', async () => {
      const o = await kd.get(`/api/crm/opportunities/${oppId}`);
      if (!o.tenders?.some(x => x.id === tenderId)) throw new Error('cơ hội không liệt kê gói thầu vừa tạo');
    });

    // ---------- 5. checklist chuẩn bị hồ sơ dự thầu
    if (!prj().tenderTasksDone) {
      const tasks = [
        ['Mua/tải hồ sơ mời thầu và làm rõ HSMT', ownerKey, -2, 'DONE'], ['Lập hồ sơ năng lực, kinh nghiệm', helperKey, 5, 'DONE'],
        ['Bóc khối lượng, lập dự toán dự thầu', 'qs1', 12, 'IN_PROGRESS'], ['Lập biện pháp thi công, tiến độ', big ? 'gdda1' : 'cht1', 14, 'IN_PROGRESS'],
        ['Xin thư bảo lãnh dự thầu ngân hàng', 'ktt', 7, 'DONE'], ['Xin cam kết tín dụng', 'ktt', 10, 'TODO'], ['Rà soát, ký, nộp HSDT qua mạng', ownerKey, 24, 'TODO'],
      ];
      let t = null;
      for (const [title, who, due] of tasks)
        t = await step(log, `${ownerKey} thêm việc chuẩn bị HSDT: ${title} → ${who}`, () => kd.post(`/api/tenders/${tenderId}/tasks`, { title, assigneeUserId: U(who), dueDate: sim.today(due) })) ?? t;
      if (t) for (const tk of t.tasks) {
        const want = tasks.find(x => x[0] === tk.title)?.[3];
        if (want && want !== 'TODO' && tk.status !== want)
          await step(log, `cập nhật việc "${tk.title}" → ${want}`, () => kd.post(`/api/tenders/${tenderId}/tasks/${tk.id}/status`, { status: want }));
      }
      await save(code, { tenderTasksDone: true });
    }

    // ---------- 6. yêu cầu HSMT (nhập thủ công) + đánh giá đáp ứng
    if (!prj().requirementIds) {
      const reqs = [
        ['DURATION', `Thời gian thực hiện hợp đồng ${months} tháng`, months, 'MONTHS', true, 'MET'],
        ['BID_SECURITY', 'Bảo đảm dự thầu bằng thư bảo lãnh ngân hàng', bidSecurity, 'AMOUNT', true, 'MET'],
        ['PERFORMANCE_BOND', 'Bảo lãnh thực hiện hợp đồng 10% giá hợp đồng', 10, 'PERCENT', true, 'MET'],
        ['PAYMENT', 'Tạm ứng 10% giá hợp đồng, thanh toán theo khối lượng nghiệm thu hằng tháng', 10, 'PERCENT', false, 'MET'],
        ['QUALIFICATION', `Đã thực hiện ít nhất 2 công trình tương tự giá trị ≥ ${Math.round(plan.value * 0.5 / 1e9)} tỷ trong 5 năm`, 2, 'COUNT', true, big ? 'PARTIAL' : 'MET'],
        ['PERSONNEL', 'Chỉ huy trưởng có chứng chỉ hành nghề hạng I, ≥ 7 năm kinh nghiệm', 7, 'YEARS', true, 'MET'],
        ['WARRANTY', 'Bảo hành công trình 24 tháng', 24, 'MONTHS', false, 'MET'],
        ['PENALTY', 'Phạt chậm tiến độ 0,1%/ngày, tối đa 12% giá trị hợp đồng', 12, 'PERCENT', false, 'MET'],
      ];
      const ids = [];
      for (const [i, [category, title, value, unit, mandatory, compliance]] of reqs.entries()) {
        const who = i % 2 === 0 ? kd : as('qs1');
        const r = await step(log, `${who.key} nhập yêu cầu HSMT ${category}`, () => who.post(`/api/tenders/${tenderId}/requirements`, {
          category, title, quote: null, summary: '(mô phỏng)', value, unit, isMandatory: mandatory }));
        if (!r) continue;
        ids.push(r.id);
        await step(log, `${ownerKey} đánh giá đáp ứng ${category} = ${compliance}`, () => kd.put(`/api/tender-requirements/${r.id}/compliance`, {
          compliance, note: compliance === 'MET' ? null : 'Liên danh/thuê thầu phụ có kinh nghiệm để bổ sung năng lực (mô phỏng).',
          responsibleUserId: U(i % 3 === 0 ? helperKey : ownerKey), dueDate: sim.today(10), rowVersion: r.rowVersion }));
      }
      await save(code, { requirementIds: ids });
    }

    // ---------- 7. đối thủ cạnh tranh (giá dự kiến theo thông tin thị trường)
    if (!prj().competitors) {
      const comps = st.partners.competitors.map((c, i) => ({ partnerId: c.id, competitorName: null, bidPrice: null, technicalScore: null, rank: null, isWinner: false,
        note: `Đối thủ thường xuyên ở phân khúc này; dự kiến chào thấp hơn giá gói thầu ${3 + i * 2}% (mô phỏng).` }));
      if (big) comps.push({ partnerId: null, competitorName: 'Liên danh Tổng công ty XD Số 9 – Công ty CP Hạ tầng Phương Đông (mô phỏng)', bidPrice: null, technicalScore: null,
        rank: null, isWinner: false, note: 'Liên danh mới thành lập cho gói thầu này (mô phỏng).' });
      let last = null;
      for (const c of comps) last = await step(log, `${helperKey} ghi đối thủ ${c.competitorName ?? c.partnerId}`, () => kdh.post(`/api/tenders/${tenderId}/competitors`, c)) ?? last;
      if (last) await save(code, { competitors: last.competitors.map(c => ({ id: c.id, partnerId: c.partnerId, name: c.competitorName })) });
    }

    // ---------- 8. bảo lãnh dự thầu (ngân hàng phát hành)
    if (!prj().bidBond) {
      const bank = BANKS[n % BANKS.length];
      const guaranteeNo = `BLDT/${st.company.code}/${code}/${tenderId}`;
      const expiry = sim.today(25 + 120); // hiệu lực HSDT 90 ngày + 30 ngày (mô phỏng)
      // kiểm tra máy chủ: thấp hơn mức bảo đảm yêu cầu bị từ chối
      await step(log, 'kiểm tra: bảo lãnh dự thầu thấp hơn mức bảo đảm bị từ chối', async () => {
        const r = await kd.raw('POST', `/api/tenders/${tenderId}/bid-bonds`, { issuingBank: bank, guaranteeNo: guaranteeNo + '-X', amount: bidSecurity - 1e6, issueDate: sim.today(), expiryDate: expiry });
        if (r.status !== 422 && r.status !== 400) throw new Error(`mong đợi 400/422, nhận ${r.status}`);
      });
      await step(log, 'kiểm tra: bảo lãnh hết hạn trước thời điểm đóng thầu bị từ chối', async () => {
        const r = await kd.raw('POST', `/api/tenders/${tenderId}/bid-bonds`, { issuingBank: bank, guaranteeNo: guaranteeNo + '-Y', amount: bidSecurity, issueDate: sim.today(), expiryDate: sim.today(20) });
        if (r.status !== 422 && r.status !== 400) throw new Error(`mong đợi 400/422, nhận ${r.status}`);
      });
      const g = await step(log, `${ownerKey} ghi nhận thư bảo lãnh dự thầu ${guaranteeNo} – ${bank}`, () => kd.post(`/api/tenders/${tenderId}/bid-bonds`, {
        issuingBank: bank, guaranteeNo, amount: bidSecurity, issueDate: sim.today(), expiryDate: expiry }));
      if (g) {
        await save(code, { bidBond: { id: g.guarantee.id, guaranteeNo, bank, amount: g.guarantee.amount, expiryDate: expiry } });
        await step(log, 'kiểm tra: sổ bảo lãnh lọc theo gói thầu có thư bảo lãnh dự thầu', async () => {
          const l = await kd.get(`/api/guarantees?tenderPackageId=${tenderId}&pageSize=20`);
          const it = l.items.find(x => x.id === g.guarantee.id);
          if (!it || it.guaranteeType !== 'BID' || it.direction !== 'REVENUE' || it.amount !== bidSecurity) throw new Error(`dòng sổ bảo lãnh không đúng: ${JSON.stringify(it)}`);
        });
        await step(log, 'kiểm tra: trùng số bảo lãnh cùng ngân hàng bị từ chối', async () => {
          const r = await kd.raw('POST', `/api/tenders/${tenderId}/bid-bonds`, { issuingBank: bank, guaranteeNo, amount: bidSecurity, issueDate: sim.today(), expiryDate: expiry });
          if (r.status < 400 || r.status >= 500) throw new Error(`mong đợi 4xx, nhận ${r.status}`);
        });
      }
    }

    // ---------- 9. đánh giá Bid/No-Bid → quyết định dự thầu qua quy trình BID_DECISION (pgd → gd)
    if (!prj().bidDecisionDone) {
      let ev = prj().bidEvaluationId ? await kd.get(`/api/tenders/${tenderId}/bid-evaluations`).then(l => l.find(e => e.id === prj().bidEvaluationId)) : null;
      if (!ev) {
        ev = await step(log, `${ownerKey} lập đánh giá Bid/No-Bid`, () => kd.post(`/api/tenders/${tenderId}/bid-evaluations`), { required: true });
        await save(code, { bidEvaluationId: ev.id });
      }
      if (ev.status === 'DRAFT') {
        const scoreOf = c => ({ CAPABILITY: big ? 3 : 4, EXPERIENCE: 4, MOBILIZATION: 4, COMPETITION: 3, PAYMENT: 4, WIN_CHANCE: 3, SCHEDULE: 4, FINANCE: big ? 3 : 4,
          CONTRACT_RISK: 3, MARGIN: 3, PERSONNEL: 4, EQUIPMENT: 4 }[c] ?? 3);
        ev = await step(log, `${ownerKey} chấm điểm ${ev.scores.length} tiêu chí`, () => kd.put(`/api/bid-evaluations/${ev.id}`, {
          scores: ev.scores.map(s => ({ criterionId: s.criterionId, score: scoreOf(s.code), note: `Đánh giá theo HSMT và năng lực hiện có (mô phỏng)` })),
          rowVersion: ev.rowVersion }), { required: true });
        log.ok(`đánh giá: điểm ${ev.score}, khuyến nghị ${ev.recommendation}, đã chấm ${ev.assessedWeightPct}% trọng số`);
        ev = await step(log, `${ownerKey} đề xuất quyết định BID, trình duyệt`, () => kd.post(`/api/bid-evaluations/${ev.id}/decide`, {
          decision: 'BID', note: `Đề xuất tham dự: phù hợp năng lực, khuyến nghị hệ thống ${ev.recommendation}, điểm ${ev.score}. Biên lợi nhuận mục tiêu 6–8% (mô phỏng).`,
          rowVersion: ev.rowVersion }), { required: true });
      }
      if (ev.status === 'PENDING_APPROVAL') {
        await save(code, { bidDecisionInstanceId: ev.workflowInstanceId });
        // người trình không tự duyệt được
        await step(log, 'kiểm tra: người trình không phải người duyệt BID_DECISION', async () => {
          const inst = await as('admin').get(`/api/workflow/instances/${ev.workflowInstanceId}`);
          if (inst.tasks.some(t => t.status === 'PENDING' && t.assigneeUserId === U(ownerKey))) throw new Error('người trình được giao duyệt chính hồ sơ của mình');
          const steps = inst.tasks.map(t => keyOf(t.assigneeUserId));
          if (!steps.includes('pgd')) throw new Error(`bước đầu không giao pgd: ${steps}`);
        });
        const inst = await step(log, 'duyệt quyết định dự thầu: pgd → gd', () => sim.approveAll(ev.workflowInstanceId), { required: true });
        log.ok(`BID_DECISION instance #${inst.id} → ${inst.status} (${inst.tasks.filter(t => t.status === 'APPROVED').map(t => keyOf(t.assigneeUserId) ?? t.assigneeName).join(' → ')})`);
      }
      const after = (await kd.get(`/api/tenders/${tenderId}/bid-evaluations`)).find(e => e.id === prj().bidEvaluationId);
      if (after?.status === 'DECIDED' && after.decision === 'BID') {
        log.ok(`quyết định dự thầu đã có hiệu lực (người quyết định cuối: ${after.decidedByName})`);
        await save(code, { bidDecisionDone: true });
      } else log.fail('quyết định dự thầu chưa có hiệu lực sau khi duyệt', new Error(JSON.stringify({ status: after?.status, decision: after?.decision })));
    }

    // ---------- 10. đối chiếu cuối
    await step(log, 'đối chiếu gói thầu sau phase 01', async () => {
      const t = await kd.get(`/api/tenders/${tenderId}`);
      const problems = [];
      if (!['PREPARING', 'PRICE_APPROVAL', 'SUBMITTED', 'OPENED', 'WON'].includes(t.status)) problems.push(`status ${t.status}`);
      if (t.opportunityId !== oppId) problems.push('opportunityId lệch');
      if (t.bidSecurityAmount !== prj().bidSecurityAmount) problems.push('bidSecurityAmount lệch');
      if (problems.length) throw new Error(problems.join('; '));
      log.ok(`gói thầu ${t.packageCode}: ${t.tasks.length} việc (${t.tasks.filter(x => x.status === 'DONE').length} xong), ${t.competitors.length} đối thủ, giá gói ${t.estimatedValue.toLocaleString('vi-VN')}`);
    });
  },
};
