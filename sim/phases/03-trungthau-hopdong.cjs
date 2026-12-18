/*
 * Phase 03 – Giá dự thầu → nộp thầu → mở thầu → trúng thầu → dự án → kích hoạt → hợp đồng chính với chủ đầu tư → bảo lãnh.
 * Người làm: qs1/qs2 kịch bản giá + đề xuất giá sàn (BID_FLOOR: pgd → ≥100 tỷ gd); kd1/kd2 trình giá dự thầu (TENDER_PRICE: pgd → ≥100 tỷ gd),
 * nộp thầu, ghi kết quả, khởi tạo dự án, lập hợp đồng, bảo lãnh; GĐ dự án (plan.pm) thêm thành viên, trình kích hoạt (PROJECT_ACTIVATION: gd);
 * hợp đồng CONTRACT theo sơ đồ song song gdda1 → {ktt | pgd} → ≥20 tỷ gd.
 * Khi vai trò nghiệp vụ không có quyền (403) cho một việc hợp lý (khởi tạo dự án, lập hợp đồng, ghi bảo lãnh hợp đồng) → ghi phát hiện và làm
 * bằng tài khoản quản trị (admin) để luồng đi tiếp – xem sim/out/bugs-thuongmai.md.
 * DỮ LIỆU MÔ PHỎNG. Quy ước giá: giá dự thầu (TENDER_PRICE) = bidEstimate.total, coi là GỒM VAT (như màn hình kịch bản giá hiển thị "Giá dự thầu (gồm VAT)");
 * giá trị hợp đồng (originalValue) = giá dự thầu / (1 + VAT) – chưa VAT, thuế suất ghi riêng ở vatRate.
 *
 * ĐỌC  state.projects[code]: tenderId, opportunityId, bidBond, competitors, bidEstimate {id?, total, vatPct?, breakdown?}  (+ plan / projectPlan)
 * GHI  state.projects[code]: bidPrice, pricingScenarioId, bidFloor {id, amount, instanceId}, priceRevisionInstanceId, tenderResult,
 *                            projectId, projectCode, projectActivationInstanceId, members[],
 *                            mainContract {id, contractNo, value, valueInclVat, vatRate, advancePercent, retentionPercent, warrantyMonths, instanceId},
 *                            guarantees {bidBond{id,status}, performance{id,...}, advance{id,...}}, adminFallbacks[]
 */
const sim = require('../lib.cjs');
const { readState, step, as } = require('./_thuongmai-util.cjs');

const save = (code, patch) => sim.updateState(s => { Object.assign(s.projects[code], patch); });
const addMonths = (iso, m) => { const d = new Date(iso + 'T00:00:00Z'); d.setUTCMonth(d.getUTCMonth() + m); return d.toISOString().slice(0, 10); };
const mil = x => Math.round(x / 1e6) * 1e6;

module.exports = {
  key: '03-trungthau-hopdong',
  needs: ['01-cohoi-dauthau', '02-dutoan-duthau'],
  async run(code, log) {
    const st = readState();
    const plan = st.projectPlan.find(p => p.code === code) ?? st.projects[code]?.plan;
    const prj = () => readState().projects[code];
    if (!plan || !prj().tenderId) throw new Error(`${code}: thiếu kế hoạch hoặc tenderId (chạy phase 01 trước)`);
    if (!prj().bidEstimate?.total) throw new Error(`${code}: thiếu bidEstimate (phase 02 chưa ghi)`);
    const n = Number(code.replace(/\D/g, '')) || 1;
    const ownerKey = n % 2 === 1 ? 'kd1' : 'kd2';
    const kd = as(ownerKey);
    const qsKey = n % 2 === 1 ? 'qs2' : 'qs3';
    const pmKey = plan.pm, siteKey = plan.site;
    const pm = as(pmKey);
    const admin = as('admin');
    const U = k => st.users[k].id;
    const keyOf = id => Object.entries(st.users).find(([, u]) => u.id === id)?.[0] ?? null;
    const tenderId = prj().tenderId;
    const est = prj().bidEstimate;
    const vat = est.vatPct ?? 8;
    const bidPrice = mil(est.total);
    const months = plan.value < 100e9 ? 12 : plan.value < 500e9 ? 18 : plan.value < 1000e9 ? 24 : 36;
    const fallbacks = [...(prj().adminFallbacks ?? [])];

    /** Thử bằng người có vai trò nghiệp vụ; 403 → ghi phát hiện, làm bằng admin. */
    const asRoleOrAdmin = async (who, what, fn) => {
      try { return await fn(who); }
      catch (e) {
        if (e.status !== 403) throw e;
        log.fail(`${who.key} không có quyền: ${what} (${e.apiMessage}) → dùng admin`, e);
        if (!fallbacks.includes(what)) { fallbacks.push(what); await save(code, { adminFallbacks: fallbacks }); }
        return fn(admin);
      }
    };

    let t = await kd.get(`/api/tenders/${tenderId}`);

    // ---------- 1. kịch bản giá (QS) + giá sàn nội bộ (BID_FLOOR)
    if (t.status === 'PREPARING' && !t.bidPrice && !prj().pricingScenarioId) {
      const qs = as(qsKey);
      const cost = Math.round(bidPrice / (1 + vat / 100) / 1.06);   // lợi nhuận mục tiêu 6% (mô phỏng)
      const shares = est.breakdown ?? { MATERIAL: 0.52, LABOR: 0.18, EQUIPMENT: 0.08, SUBCONTRACT: 0.12, SITE_OVERHEAD: 0.04 };
      const sum = Object.values(shares).reduce((a, b) => a + b, 0);
      const comps = Object.entries(shares).map(([component, s]) => ({ component, amount: Math.round(cost * s / sum), note: '(mô phỏng)' }));
      comps[0].amount += cost - comps.reduce((a, c) => a + c.amount, 0);
      let sc = null;
      if (est.id) sc = await step(log, `${qsKey} lập kịch bản giá MỤC TIÊU từ dự toán dự thầu #${est.id}`, () => qs.post(`/api/tenders/${tenderId}/pricing-scenarios`, {
        scenarioName: 'Mục tiêu (theo dự toán)', scenarioType: 'TARGET', estimateId: est.id, lines: [], companyOverheadPct: 0, contingencyPct: 0, insurancePct: 0,
        profitPct: 6, vatPct: vat, note: 'Kịch bản giá theo dự toán dự thầu (mô phỏng)', commercialDiscountPct: 0 }));
      sc ??= await step(log, `${qsKey} lập kịch bản giá MỤC TIÊU (nhập theo cơ cấu chi phí)`, () => qs.post(`/api/tenders/${tenderId}/pricing-scenarios`, {
        scenarioName: 'Mục tiêu', scenarioType: 'TARGET', estimateId: null, lines: comps, companyOverheadPct: 0, contingencyPct: 0, insurancePct: 0,
        profitPct: 6, vatPct: vat, note: 'Cơ cấu chi phí theo dự toán dự thầu (mô phỏng)', commercialDiscountPct: 0 }));
      const scSafe = await step(log, `${qsKey} lập kịch bản giá AN TOÀN (lợi nhuận 9%)`, () => qs.post(`/api/tenders/${tenderId}/pricing-scenarios`, {
        scenarioName: 'An toàn', scenarioType: 'SAFE', estimateId: null, lines: comps, companyOverheadPct: 1, contingencyPct: 1, insurancePct: 0.2,
        profitPct: 9, vatPct: vat, note: '(mô phỏng)', commercialDiscountPct: 0 }));
      if (sc) {
        log.ok(`kịch bản ${sc.scenarioName}: giá vốn ${sc.figures.totalCost.toLocaleString('vi-VN')}, giá dự thầu ${sc.figures.bidPrice.toLocaleString('vi-VN')} (biên ${sc.figures.marginPct}%)` + (scSafe ? `; an toàn ${scSafe.figures.bidPrice.toLocaleString('vi-VN')}` : ''));
        await save(code, { pricingScenarioId: sc.id });
      }
      // giá sàn nội bộ = giá vốn + 1% (gồm VAT), QS đề xuất – BID_FLOOR do pgd (→ gd khi ≥ 100 tỷ) duyệt
      const floorAmount = mil(cost * 1.01 * (1 + vat / 100));
      const fl = await step(log, `${qsKey} đề xuất giá sàn nội bộ ${floorAmount.toLocaleString('vi-VN')}`, () => qs.post(`/api/tenders/${tenderId}/bid-floor`, {
        amount: floorAmount, basis: 'Giá vốn dự toán dự thầu + 1% chi phí quản lý tối thiểu, gồm VAT (mô phỏng)', scenarioId: sc?.id ?? null }));
      if (fl?.pending?.workflowInstanceId) {
        const inst = await step(log, 'duyệt giá sàn BID_FLOOR', () => sim.approveAll(fl.pending.workflowInstanceId));
        if (inst) log.ok(`BID_FLOOR #${inst.id} → ${inst.status} (${inst.tasks.filter(x => x.status === 'APPROVED').map(x => keyOf(x.assigneeUserId)).join(' → ')})`);
        const ov = await step(log, 'đọc giá sàn đang áp dụng', () => kd.get(`/api/tenders/${tenderId}/bid-floor`));
        await save(code, { bidFloor: { id: fl.pending.id, amount: floorAmount, instanceId: fl.pending.workflowInstanceId, status: ov?.current?.status ?? null } });
        // trình giá thấp hơn sàn phải bị chặn (chỉ thử khi giá sàn đã có hiệu lực – nếu không, lần trình thử sẽ thành lần trình giá thật)
        if (ov?.current?.status === 'APPROVED') await step(log, 'kiểm tra: trình giá thấp hơn giá sàn bị chặn (BID_BELOW_FLOOR)', async () => {
          const r = await kd.raw('POST', `/api/tenders/${tenderId}/price-revisions`, { estimateId: null, bidPrice: floorAmount - 1e9, discountPct: 0, reason: 'thử' });
          if (r.status !== 422 || r.json?.error?.code !== 'BID_BELOW_FLOOR') throw new Error(`mong đợi 422 BID_BELOW_FLOOR, nhận ${r.status} ${r.json?.error?.code}`);
        });
      }
    }

    // giá sàn đã đề xuất nhưng chưa duyệt xong (lần chạy trước dừng giữa chừng) → duyệt tiếp
    if (prj().bidFloor?.instanceId && prj().bidFloor.status !== 'APPROVED') {
      const inst = await step(log, 'duyệt tiếp giá sàn BID_FLOOR', () => sim.approveAll(prj().bidFloor.instanceId));
      if (inst) { const ov = await kd.get(`/api/tenders/${tenderId}/bid-floor`); await save(code, { bidFloor: { ...prj().bidFloor, status: ov.current?.status ?? null } }); }
    }

    // ---------- 2. trình giá dự thầu TENDER_PRICE
    t = await kd.get(`/api/tenders/${tenderId}`);
    if (t.status === 'PREPARING' && !t.bidPrice) {
      // QS bấm "Trình giá" từ kịch bản: cần cả tnd.pricing.manage lẫn tnd.package.manage
      let viaScenario = null;
      if (prj().pricingScenarioId) {
        const r = await as(qsKey).raw('POST', `/api/pricing-scenarios/${prj().pricingScenarioId}/propose-price`, { discountPct: 0, reason: 'Trình giá theo kịch bản mục tiêu (mô phỏng)' });
        if (r.status === 200) { viaScenario = r.json.data; log.ok(`${qsKey} trình giá từ kịch bản giá thành công`); }
        else log.fail(`${qsKey} trình giá từ kịch bản giá bị từ chối`, new sim.SimError(r.status, r.json?.error?.code, r.json?.error?.message, 'POST', 'propose-price'));
      }
      if (!viaScenario) {
        const body = { estimateId: est.id ?? null, bidPrice, discountPct: 0, reason: `Giá dự thầu theo dự toán dự thầu ${est.id ? '#' + est.id : ''} (mô phỏng)` };
        t = await step(log, `${ownerKey} trình giá dự thầu ${bidPrice.toLocaleString('vi-VN')}`, async () => {
          try { return await kd.post(`/api/tenders/${tenderId}/price-revisions`, body); }
          catch (e) {
            if (body.estimateId && e.status === 422 && /estimate/i.test(JSON.stringify(e.body ?? '') + e.message)) {
              log.fail('trình giá kèm dự toán bị từ chối – trình lại không gắn dự toán', e);
              return kd.post(`/api/tenders/${tenderId}/price-revisions`, { ...body, estimateId: null });
            }
            throw e;
          }
        }, { required: true });
      } else t = viaScenario;
    }
    t = await kd.get(`/api/tenders/${tenderId}`);
    const rev = [...t.revisions].sort((a, b) => b.revisionNo - a.revisionNo)[0];
    if (rev?.status === 'PENDING_APPROVAL') {
      await step(log, 'kiểm tra: không nộp thầu khi giá chưa duyệt', async () => {
        const r = await kd.raw('POST', `/api/tenders/${tenderId}/submit`);
        if (r.status < 400 || r.status >= 500) throw new Error(`mong đợi 4xx, nhận ${r.status}`);
      });
      const inst = await step(log, 'duyệt giá dự thầu TENDER_PRICE', () => sim.approveAll(rev.workflowInstanceId), { required: true });
      log.ok(`TENDER_PRICE #${inst.id} → ${inst.status} (${inst.tasks.filter(x => x.status === 'APPROVED').map(x => keyOf(x.assigneeUserId)).join(' → ')})`);
      const expectGd = rev.bidPrice >= 100e9;
      if (expectGd !== inst.tasks.some(x => keyOf(x.assigneeUserId) === 'gd' && x.status === 'APPROVED'))
        log.fail('TENDER_PRICE: bước TGĐ (≥100 tỷ) không đúng ngưỡng', new Error(`giá ${rev.bidPrice}, có gd: ${!expectGd}`));
      await save(code, { priceRevisionInstanceId: rev.workflowInstanceId });
    }
    t = await kd.get(`/api/tenders/${tenderId}`);
    if (t.bidPrice == null) throw new Error('giá dự thầu chưa được duyệt');
    await save(code, { bidPrice: t.bidPrice });

    // ---------- 3. nộp thầu → mở thầu → kết quả đối thủ → trúng thầu
    if (t.status === 'PREPARING') t = await step(log, `${ownerKey} nộp hồ sơ dự thầu`, () => kd.post(`/api/tenders/${tenderId}/submit`), { required: true });
    if (t.status === 'SUBMITTED') {
      await step(log, 'kiểm tra: hồ sơ đã nộp không sửa được', async () => {
        const r = await kd.raw('POST', `/api/tenders/${tenderId}/tasks`, { title: 'việc mới', assigneeUserId: null, dueDate: null });
        if (r.status < 400 || r.status >= 500) throw new Error(`mong đợi 4xx, nhận ${r.status}`);
      });
      t = await step(log, `${ownerKey} ghi nhận mở thầu`, () => kd.post(`/api/tenders/${tenderId}/opened`), { required: true });
    }
    if (t.status === 'OPENED' && !prj().openingRecorded) {
      // biên bản mở thầu: thay giá dự kiến của đối thủ bằng giá chào thực tế
      const ours = t.bidPrice;
      const opening = [[1.034, 86, 2], [1.061, 82, 3], [1.018, 78, 4]];
      const old = t.competitors;
      for (const [i, c] of old.entries()) {
        const [k, tech, rank] = opening[i] ?? [1.08, 75, 5 + i];
        await step(log, `cập nhật giá mở thầu của ${c.competitorName}`, async () => {
          await kd.del(`/api/tenders/${tenderId}/competitors/${c.id}`);
          return kd.post(`/api/tenders/${tenderId}/competitors`, { partnerId: c.partnerId, competitorName: c.partnerId ? null : c.competitorName,
            bidPrice: mil(ours * k), technicalScore: tech, rank, isWinner: false, note: 'Giá theo biên bản mở thầu (mô phỏng)' });
        });
      }
      await save(code, { openingRecorded: true });
      t = await kd.get(`/api/tenders/${tenderId}`);
    }
    if (t.status === 'OPENED' || t.status === 'SUBMITTED') {
      await step(log, 'kiểm tra: ghi trượt thầu không có lý do bị từ chối', async () => {
        const r = await kd.raw('POST', `/api/tenders/${tenderId}/result`, { result: 'LOST', resultDate: sim.today(), resultNote: null });
        if (r.status !== 400 && r.status !== 422) throw new Error(`mong đợi 400/422, nhận ${r.status}`);
      });
      t = await step(log, `${ownerKey} ghi kết quả TRÚNG THẦU`, () => kd.post(`/api/tenders/${tenderId}/result`, {
        result: 'WON', resultDate: sim.today(), resultNote: `Quyết định phê duyệt kết quả lựa chọn nhà thầu – giá trúng thầu ${t.bidPrice.toLocaleString('vi-VN')} đ (mô phỏng)` }), { required: true });
    }
    await step(log, 'đối chiếu: cơ hội tự chuyển WON, lịch sử trạng thái gói thầu, báo cáo kết quả đấu thầu', async () => {
      const problems = [];
      const o = await kd.get(`/api/crm/opportunities/${prj().opportunityId}`);
      if (o.stage !== 'WON' || o.winProbability !== 100) problems.push(`cơ hội ${o.stage}/${o.winProbability}%`);
      const h = await kd.get(`/api/tenders/${tenderId}/history`);
      const path = h.map(x => x.toStatus);
      for (const s of ['SUBMITTED', 'OPENED', 'WON']) if (!path.includes(s)) problems.push(`lịch sử thiếu ${s} (${path.join('→')})`);
      const rep = await kd.get(`/api/tenders/results?from=${sim.today(-1)}&to=${sim.today(1)}`);
      const row = rep.packages.find(x => x.id === tenderId);
      if (!row || row.status !== 'WON' || row.bidPrice !== t.bidPrice) problems.push(`báo cáo kết quả: ${JSON.stringify(row)}`);
      if (row && row.competitorCount !== t.competitors.length) problems.push(`báo cáo đếm ${row.competitorCount} đối thủ, gói có ${t.competitors.length}`);
      await save(code, { tenderResult: { status: t.status, resultDate: t.resultDate, history: path } });
      if (problems.length) throw new Error(problems.join('; '));
      log.ok(`lịch sử gói thầu: ${path.join(' → ')}; tỷ lệ thắng kỳ: ${rep.summary.winRate}%`);
    });

    // ---------- 4. khởi tạo dự án từ gói thầu đã trúng
    const startDate = sim.today(14), endDate = addMonths(sim.today(14), months);
    const valueExcl = Math.round(t.bidPrice / (1 + vat / 100));
    if (!prj().projectId) {
      const opp = await kd.get(`/api/crm/opportunities/${prj().opportunityId}`);
      const input = { projectCode: null, projectName: plan.name, investorPartnerId: t.investorPartnerId, mainContractorPartnerId: null, projectTypeId: opp.projectTypeId,
        branchId: null, opportunityId: null, location: opp.location, contractValue: valueExcl, budgetAmount: mil(valueExcl * 0.9), currencyCode: 'VND',
        startDate, plannedEndDate: endDate, projectManagerUserId: U(pmKey),
        description: `Dự án từ gói thầu ${t.packageCode} – trúng thầu ${sim.today()}. Thời gian thi công ${months} tháng. (mô phỏng)` };
      const p = await step(log, `${ownerKey} khởi tạo dự án từ gói thầu ${t.packageCode}`, () =>
        asRoleOrAdmin(kd, 'khởi tạo dự án từ gói thầu (POST /api/tenders/{id}/project)', c => c.post(`/api/tenders/${tenderId}/project`, input)), { required: true });
      await save(code, { projectId: p.id, projectCode: p.projectCode });
      log.ok(`dự án ${p.projectCode} (${p.status}), GĐDA ${p.projectManagerName}, giá trị ${p.contractValue.toLocaleString('vi-VN')}`);
    }
    const projectId = prj().projectId;
    await step(log, 'đối chiếu: dự án gắn gói thầu, chủ đầu tư, cơ hội', async () => {
      const p = await pm.get(`/api/projects/${projectId}`);
      const tt = await kd.get(`/api/tenders/${tenderId}`);
      const problems = [];
      if (tt.projectId !== projectId) problems.push('gói thầu chưa trỏ tới dự án');
      if (p.investorPartnerId !== tt.investorPartnerId) problems.push('chủ đầu tư lệch');
      if (p.opportunityId !== prj().opportunityId) problems.push(`opportunityId dự án = ${p.opportunityId}`);
      const o = await kd.get(`/api/crm/opportunities/${prj().opportunityId}`);
      if (o.convertedProjectId !== projectId) problems.push(`cơ hội chưa ghi dự án chuyển đổi (convertedProjectId=${o.convertedProjectId})`);
      if (problems.length) throw new Error(problems.join('; '));
    });

    // ---------- 5. thành viên dự án (GĐ dự án)
    if (!prj().members) {
      const want = [[siteKey, 'SITE_COMMANDER'], ['ks1', 'QA_QC'], ['ks1', 'SAFETY'], [qsKey, 'QS'], ['kt1', 'ACCOUNTANT'], ['mh2', 'PROCUREMENT'], ['gd', 'DIRECTOR'], ['esg', 'VIEWER']];
      if (plan.value >= 450e9) want.push([siteKey === 'cht1' ? 'cht2' : 'cht1', 'ENGINEER'], ['qs1', 'QS'], ['mh1', 'PROCUREMENT']);
      const added = [];
      for (const [k, role] of want)
        if (await step(log, `${pmKey} thêm thành viên ${k} – ${role}`, () => pm.post(`/api/projects/${projectId}/members`, { userId: U(k), projectRole: role, fromDate: startDate, toDate: null })))
          added.push({ key: k, role });
      await step(log, 'kiểm tra: thêm trùng vai trò bị từ chối (409)', async () => {
        const r = await pm.raw('POST', `/api/projects/${projectId}/members`, { userId: U(siteKey), projectRole: 'SITE_COMMANDER', fromDate: startDate, toDate: null });
        if (r.status !== 409) throw new Error(`mong đợi 409, nhận ${r.status}`);
      });
      await save(code, { members: added });
    }

    // ---------- 6. hợp đồng chính với chủ đầu tư (CONTRACT – song song)
    if (!prj().mainContract) {
      const terms = [
        { description: 'Tạm ứng 10% giá trị hợp đồng sau khi nộp bảo lãnh tạm ứng', termType: 'ADVANCE', percent: 10, amount: null, dueDays: 15, plannedDate: sim.today(20) },
        { description: 'Thanh toán theo khối lượng nghiệm thu hằng tháng (thu hồi tạm ứng, giữ lại 5%)', termType: 'PROGRESS', percent: 75, amount: null, dueDays: 30, plannedDate: null },
        { description: 'Thanh toán khi nghiệm thu hoàn thành, bàn giao công trình', termType: 'MILESTONE', percent: 5, amount: null, dueDays: 30, plannedDate: endDate },
        { description: 'Quyết toán hợp đồng', termType: 'FINAL', percent: 5, amount: null, dueDays: 60, plannedDate: addMonths(endDate, 3) },
        { description: 'Hoàn trả tiền giữ lại bảo hành khi hết thời hạn bảo hành', termType: 'RETENTION_RELEASE', percent: 5, amount: null, dueDays: 30, plannedDate: addMonths(endDate, 24) },
      ];
      const body = { contractType: 'INVESTOR', projectId, partnerId: t.investorPartnerId, contractName: `Hợp đồng thi công xây dựng – ${plan.name}`, contractNo: null,
        signedDate: sim.today(), effectiveDate: sim.today(), expiryDate: addMonths(endDate, 24), currencyCode: 'VND', originalValue: valueExcl, vatRate: vat,
        advancePercent: 10, retentionPercent: 5, warrantyMonths: 24, pricingType: t.contractType ?? 'LUMP_SUM', boqId: null, rfqAwardId: null, workPackageId: null,
        tenderPackageId: tenderId, ownerUserId: U(pmKey), note: `Theo kết quả trúng thầu gói ${t.packageCode}, giá trúng thầu ${t.bidPrice.toLocaleString('vi-VN')} đ gồm VAT ${vat}% (mô phỏng)`,
        lines: [], paymentTerms: terms };
      await step(log, 'kiểm tra: tổng các đợt thanh toán > 100% bị từ chối', async () => {
        const r = await admin.raw('POST', '/api/contracts', { ...body, paymentTerms: [...terms, { description: 'thừa', termType: 'PROGRESS', percent: 1, amount: null, dueDays: 1, plannedDate: null }] });
        if (r.status !== 400 && r.status !== 422) throw new Error(`mong đợi 400/422, nhận ${r.status}`);
      });
      const c = await step(log, `${ownerKey} lập hợp đồng chính với chủ đầu tư`, () =>
        asRoleOrAdmin(kd, 'lập hợp đồng chủ đầu tư (POST /api/contracts)', cl => cl.post('/api/contracts', body).then(x => ({ x, by: cl.key }))), { required: true });
      await save(code, { mainContract: { id: c.x.id, contractNo: c.x.contractNo, value: c.x.originalValue, valueInclVat: t.bidPrice, vatRate: vat, advancePercent: 10,
        retentionPercent: 5, warrantyMonths: 24, status: c.x.status, createdBy: c.by } });
      log.ok(`hợp đồng ${c.x.contractNo}: ${c.x.originalValue.toLocaleString('vi-VN')} đ chưa VAT, ${c.x.paymentTerms.length} đợt thanh toán`);
    }
    const mc = prj().mainContract;
    let contract = await admin.get(`/api/contracts/${mc.id}`);
    if (contract.status === 'DRAFT') {
      const submitter = as(mc.createdBy ?? 'admin');
      contract = await step(log, `${submitter.key} trình duyệt hợp đồng ${contract.contractNo}`, () =>
        asRoleOrAdmin(submitter, 'trình duyệt hợp đồng (POST /api/contracts/{id}/submit)', cl => cl.post(`/api/contracts/${mc.id}/submit`)), { required: true });
      await save(code, { mainContract: { ...prj().mainContract, instanceId: contract.workflowInstanceId } });
    }
    if (contract.status === 'PENDING_APPROVAL') {
      const iid = contract.workflowInstanceId;
      const pend = async () => (await admin.get(`/api/workflow/instances/${iid}`)).tasks.filter(x => x.status === 'PENDING' && !x.isSuperseded);
      const act = async (task, key) => { const r = await as(key).raw('POST', `/api/workflow/tasks/${task.id}/act`, { action: 'APPROVE', comment: 'Đồng ý (mô phỏng)' });
        if (r.status >= 300) throw new sim.SimError(r.status, r.json?.error?.code, r.json?.error?.message, 'POST', `/api/workflow/tasks/${task.id}/act`); };
      await step(log, 'HĐ: bước 1 – GĐ dự án gdda1 duyệt', async () => {
        const p = await pend(); const k = p.map(x => keyOf(x.assigneeUserId));
        if (p.length !== 1 || k[0] !== 'gdda1') throw new Error(`mong đợi 1 việc của gdda1, có ${k}`);
        await act(p[0], 'gdda1');
      }, { required: true });
      await step(log, 'HĐ: nhánh song song – ktt và pgd cùng có việc', async () => {
        const p = await pend(); const k = p.map(x => keyOf(x.assigneeUserId)).sort();
        if (k.join(',') !== 'ktt,pgd') throw new Error(`mong đợi việc song song ktt,pgd; có ${k}`);
        await act(p.find(x => keyOf(x.assigneeUserId) === 'ktt'), 'ktt');
        const p2 = await pend(); const k2 = p2.map(x => keyOf(x.assigneeUserId));
        if (k2.join(',') !== 'pgd') throw new Error(`sau khi ktt duyệt, mong đợi chỉ còn pgd (chờ gộp nhánh), có ${k2}`);
        await act(p2[0], 'pgd');
      }, { required: true });
      await step(log, `HĐ: sau gộp nhánh – ${mc.value >= 20e9 ? 'TGĐ gd ký duyệt (≥ 20 tỷ)' : 'không qua TGĐ (< 20 tỷ)'}`, async () => {
        const p = await pend(); const k = p.map(x => keyOf(x.assigneeUserId));
        if (mc.value >= 20e9) { if (k.join(',') !== 'gd') throw new Error(`mong đợi gd, có ${k}`); await act(p[0], 'gd'); }
        else if (p.length) throw new Error(`HĐ < 20 tỷ nhưng còn việc ${k}`);
      }, { required: true });
      contract = await admin.get(`/api/contracts/${mc.id}`);
      const inst = await admin.get(`/api/workflow/instances/${iid}`);
      log.ok(`CONTRACT #${iid} → ${inst.status}; hợp đồng ${contract.contractNo} → ${contract.status}`);
    }
    await save(code, { mainContract: { ...prj().mainContract, status: contract.status } });
    await step(log, 'đối chiếu: dự án nhận HĐ chủ đầu tư, giá trị dự án = giá trị HĐ', async () => {
      const p = await pm.get(`/api/projects/${projectId}`);
      if (p.investorContract?.id !== mc.id) throw new Error(`investorContract = ${JSON.stringify(p.investorContract)}`);
      if (p.contractValue !== contract.currentValue) throw new Error(`giá trị dự án ${p.contractValue} ≠ HĐ ${contract.currentValue}`);
      if (contract.status !== 'ACTIVE') throw new Error(`HĐ ${contract.status}`);
    });

    // ---------- 7. bảo lãnh thực hiện HĐ + bảo lãnh tạm ứng, giải tỏa bảo lãnh dự thầu
    const g = { ...(prj().guarantees ?? {}) };
    const bank = prj().bidBond?.bank ?? 'Ngân hàng TMCP Đầu tư và Phát triển – CN Bình Dương (mô phỏng)';
    for (const [k, type, pct, expiry] of [['performance', 'PERFORMANCE', 10, addMonths(endDate, 1)], ['advance', 'ADVANCE', 10, addMonths(startDate, Math.min(months, 12))]]) {
      if (g[k]) continue;
      const amount = mil(contract.originalValue * pct / 100);
      const guaranteeNo = `${type === 'PERFORMANCE' ? 'BLTH' : 'BLTU'}/${st.company.code}/${code}/${mc.id}`;
      const r = await step(log, `${ownerKey} ghi bảo lãnh ${type} ${amount.toLocaleString('vi-VN')} (${pct}%)`, () =>
        asRoleOrAdmin(kd, 'ghi bảo lãnh hợp đồng (POST /api/contracts/{id}/guarantees)', cl => cl.post(`/api/contracts/${mc.id}/guarantees`, {
          guaranteeType: type, issuingBank: bank, guaranteeNo, amount, issueDate: sim.today(), expiryDate: expiry })));
      const row = r?.guarantees?.find(x => x.guaranteeNo === guaranteeNo);
      if (row) { g[k] = { id: row.id, guaranteeNo, type, amount, expiryDate: expiry, bank }; await save(code, { guarantees: g }); }
    }
    if (prj().bidBond && !g.bidBond?.released) {
      const r = await step(log, `${ownerKey} giải tỏa bảo lãnh dự thầu ${prj().bidBond.guaranteeNo}`, () => kd.post(`/api/guarantees/${prj().bidBond.id}/release`, {
        note: 'Bên mời thầu hoàn trả thư bảo lãnh dự thầu sau khi ký hợp đồng và nộp bảo lãnh thực hiện hợp đồng (mô phỏng)', date: sim.today() }));
      if (r) { g.bidBond = { id: prj().bidBond.id, status: r.guarantee.status, released: r.guarantee.status === 'RELEASED' }; await save(code, { guarantees: g }); }
    }
    await step(log, 'đối chiếu sổ bảo lãnh của hợp đồng và gói thầu', async () => {
      const lc = await as('ktt').get(`/api/guarantees?contractId=${mc.id}&pageSize=20`);
      const types = lc.items.map(x => `${x.guaranteeType}:${x.status}`).sort();
      const lt = await kd.get(`/api/guarantees?tenderPackageId=${tenderId}&pageSize=20`);
      const bb = lt.items.find(x => x.id === prj().bidBond?.id);
      const problems = [];
      if (!types.includes('ADVANCE:ACTIVE') || !types.includes('PERFORMANCE:ACTIVE')) problems.push(`HĐ: ${types}`);
      if (bb?.status !== 'RELEASED') problems.push(`BL dự thầu: ${bb?.status}`);
      if (bb && bb.projectId !== projectId) problems.push(`BL dự thầu chưa gắn dự án (projectId=${bb.projectId})`);
      if (problems.length) throw new Error(problems.join('; '));
    });

    // ---------- 8. kích hoạt dự án PROJECT_ACTIVATION (gd)
    let p = await pm.get(`/api/projects/${projectId}`);
    if (p.status === 'PLANNING') {
      let iid = prj().projectActivationInstanceId;
      if (!iid) {
        iid = await step(log, `${pmKey} trình kích hoạt dự án ${p.projectCode}`, () => pm.post(`/api/projects/${projectId}/submit-activation`), { required: true });
        await save(code, { projectActivationInstanceId: iid });
      }
      const inst = await step(log, 'duyệt kích hoạt dự án (gd)', () => sim.approveAll(iid), { required: true });
      log.ok(`PROJECT_ACTIVATION #${iid} → ${inst.status}`);
      p = await pm.get(`/api/projects/${projectId}`);
    }
    if (p.status !== 'ACTIVE') log.fail('dự án chưa ACTIVE sau khi duyệt kích hoạt', new Error(p.status));
    else log.ok(`dự án ${p.projectCode} ACTIVE – ${p.members.length} thành viên, giá trị HĐ ${p.contractValue.toLocaleString('vi-VN')} đ`);
    await save(code, { projectStatus: p.status });
  },
};
