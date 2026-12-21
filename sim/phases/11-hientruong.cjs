/*
 * Phase 11 – Hiện trường, chất lượng, thay đổi & đóng dự án (chức năng Đợt 6). DỮ LIỆU MÔ PHỎNG: tên người lao động, đơn giá công khoán, hệ số ca,
 * chi phí bảo dưỡng, khối lượng… là giả lập để demo / kiểm thử – không phải định mức, đơn giá hay hệ số pháp lý.
 *
 * Người làm (đúng vai trò):
 *   - admin: cấu hình công ty – bật chi phí nhân công khoán từ chấm công (site.crewLaborCost.enabled, BAD-030 mặc định tắt – công ty tự bật),
 *     quy trình duyệt chấm công theo dự án (GĐ dự án duyệt). Không vai trò nghiệp vụ nào có core.config.manage.
 *   - CHT (plan.site: cht1/cht2): ca làm việc, tổ đội + thành viên, chấm công tổ đội, nhật ký công trường có thiết bị; upload hồ sơ hoàn công.
 *   - GĐ dự án (plan.pm: gdda1/gdda2): duyệt chấm công (quy trình HT_CREW_ATTENDANCE_<dự án>), áp dụng ITP, lập Change Request, checklist hoàn công,
 *     biên bản bàn giao (chỉ P01); xác nhận nhật ký.
 *   - ks1 (QA/QC): lập ITP + bước kiểm / điểm dừng, phiếu kiểm tra gắn bước kiểm.
 *   - kho1 (WAREHOUSE): thiết bị – nhập kho, điều chuyển kho → công trường, điều động, bảo dưỡng (hoàn thành ghi chi phí dự án).
 *   - gd / pgd: duyệt Change Request (quy trình mặc định PROJECT_CHANGE_REQUEST – Ban lãnh đạo).
 *
 * ĐỌC state:
 *   company.id; users; partners.suppliers; projectPlan (pm, site)
 *   projects[code]: projectId, projectCode, warehouseId, centralWarehouseId, subcontracts[0] {contractId, subcontractorId, packageName},
 *                   variations[0] {id, no, amount}, mainContract.warrantyMonths, costCodes.NC, partners.investors[code]
 * GHI state:
 *   p11Company: {shifts: {DAY, OT}, crewWorkflows: {<code>: defId}, crewLaborCost: true, closeoutTemplateId, companyItpId}
 *   projects[code].p11: {equipment: {newId, transfers, maintenance: [...]}, crews: {A: {id, members:[ids]}, B: {...}}, attendance: [{id, no, status}],
 *                        diary: {id, date, equipment}, itp: {planId, items, inspections}, changeRequests: [{id, no, status}],
 *                        closeout: {checklistId, docs, submitted, approved}, handover: {id, no, status}, skipped: [...]}
 *
 * BỎ QUA (ghi lý do): sub.Violation, sub.WarrantyClaim – chỉ có bảng (V003) và quyền sub.violation.manage, không có API / màn hình nào ghi
 * → không nạp được qua API (không ghi bằng SQL theo quy tắc).
 */
const sim = require('../lib.cjs');

const KEY = '11-hientruong';
const TODAY = sim.today(0);
const addDays = (iso, n) => { const d = new Date(iso + 'T00:00:00Z'); d.setUTCDate(d.getUTCDate() + n); return d.toISOString().slice(0, 10); };
const fmt = n => Number(n).toLocaleString('vi-VN');
const pdfBlob = text => new Blob([Buffer.from(`%PDF-1.4\n% ${text.replace(/[^\x20-\x7e]/g, '?')}\n1 0 obj<<>>endobj\ntrailer<<>>\n%%EOF\n`)], { type: 'application/pdf' });
async function uploadDoc(c, projectId, title, fileName, category) {
  const f = new FormData();
  f.append('File', pdfBlob(title), fileName); f.append('Title', title); f.append('Category', category); f.append('ProjectId', String(projectId));
  return c.post('/api/documents', undefined, { form: f });
}

const FIRST = ['Nguyễn Văn', 'Trần Văn', 'Lê Văn', 'Phạm Văn', 'Hoàng Văn', 'Võ Văn', 'Đặng Văn', 'Bùi Văn', 'Đỗ Văn', 'Huỳnh Văn', 'Ngô Văn', 'Dương Văn'];
const LAST = ['An', 'Bình', 'Cường', 'Dũng', 'Hải', 'Hòa', 'Khánh', 'Long', 'Minh', 'Nam', 'Phúc', 'Quang', 'Sơn', 'Tài', 'Thắng', 'Toàn', 'Trung', 'Vinh'];
const personName = (seed, i) => `${FIRST[(seed * 7 + i * 5) % FIRST.length]} ${LAST[(seed * 11 + i * 3) % LAST.length]} (mô phỏng)`;

// ================================================================================================================ cấu hình cấp công ty (một lần)
async function companySetup(log) {
  const st = sim.state();
  const admin = sim.as('admin');
  // 1) bật chi phí nhân công khoán từ chấm công (BAD-030 điểm 2: mặc định tắt, công ty tự bật)
  if (!st.p11Company?.crewLaborCost) {
    await sim.step(log, 'admin: bật chi phí nhân công khoán từ chấm công tổ đội (site.crewLaborCost.enabled)', async () => {
      const cur = await admin.get('/api/site-policy');
      if (!cur.crewLaborCostEnabled) await admin.put('/api/site-policy', { quantityCap: null, crewLaborCostEnabled: true });
      await sim.updateState(s => { s.p11Company ??= {}; s.p11Company.crewLaborCost = true; });
    });
  }
  // 2) ca làm việc (danh mục công ty) – CHT lập; khóa state để 5 dự án chạy song song không tạo trùng
  await sim.updateState(async s => {
    s.p11Company ??= {};
    if (s.p11Company.shifts) return;
    const cht = sim.as('cht1');
    const have = await cht.get('/api/crews/shifts?includeInactive=true');
    const ensure = async (code, body) => have.find(x => x.shiftCode === code)?.id ?? (await cht.post('/api/crews/shifts', { shiftCode: code, ...body })).id;
    const DAY = await ensure('CA-NGAY', { shiftName: 'Ca ngày (07:00–17:00)', startTime: '07:00', endTime: '17:00', factor: 1, isActive: true });
    const OT = await ensure('CA-TOI', { shiftName: 'Ca tối tăng cường (18:00–22:00) – hệ số mô phỏng', startTime: '18:00', endTime: '22:00', factor: 1.5, isActive: true });
    s.p11Company.shifts = { DAY, OT };
    log.ok(`ca làm việc: CA-NGAY #${DAY}, CA-TOI #${OT} (hệ số công 1,0 / 1,5 – mô phỏng, công ty tự đặt)`);
  });
  // 3) mẫu checklist hồ sơ hoàn công của công ty – GĐ dự án lập (prj.closeout.manage)
  await sim.updateState(async s => {
    if (s.p11Company.closeoutTemplateId) return;
    const pm = sim.as('gdda1');
    const name = 'Hồ sơ hoàn công công trình dân dụng (mô phỏng)';
    const existing = (await pm.get('/api/project-lifecycle/closeout-templates')).find(t => t.checklistName === name);
    const items = [
      ['Bản vẽ hoàn công phần kết cấu', true], ['Bản vẽ hoàn công phần kiến trúc – hoàn thiện', true], ['Bản vẽ hoàn công hệ thống cơ điện (M&E)', true],
      ['Biên bản nghiệm thu hoàn thành hạng mục / công trình', true], ['Nhật ký thi công công trình', true],
      ['Kết quả thí nghiệm vật liệu, chứng chỉ xuất xưởng', true], ['Quy trình vận hành – bảo trì thiết bị', true], ['Ảnh hiện trạng tại thời điểm bàn giao', false],
    ];
    const t = existing ?? await pm.post('/api/project-lifecycle/closeout-templates', {
      checklistName: name, description: 'Danh mục hồ sơ hoàn công nội bộ – công ty tự lập (mô phỏng, chưa đối chiếu quy định quản lý chất lượng công trình hiện hành)',
      items: items.map(([itemName, isRequired], i) => ({ itemName, description: '(mô phỏng)', isRequired, sortOrder: i + 1 })),
    });
    s.p11Company.closeoutTemplateId = t.id;
    log.ok(`mẫu checklist hoàn công #${t.id} (${items.length} mục)`);
  });
  // 4) ITP dùng chung của công ty (nháp – mẫu tham khảo theo loại công việc), QA/QC ks1 lập
  await sim.updateState(async s => {
    if (s.p11Company.companyItpId) return;
    const ks = sim.as('ks1');
    const code = 'ITP-CT-BTCT';
    const ex = (await ks.get('/api/quality/itp/plans')).find(p => p.planCode === code);
    const body = {
      projectId: null, wbsItemId: null, workType: 'Công tác bê tông cốt thép', planCode: code, planName: 'ITP mẫu công tác bê tông cốt thép (dùng chung, mô phỏng)',
      description: 'Mẫu ITP của công ty – sao chép cho dự án khi áp dụng (mô phỏng)', items: [
        { id: null, seqNo: 1, stepName: 'Kiểm tra hồ sơ vật liệu đầu vào (thép, xi măng, cốt liệu)', acceptanceCriteria: 'Có chứng chỉ, kết quả thí nghiệm đạt (mô phỏng)', pointType: 'REVIEW', parties: 'QA/QC nhà thầu, TVGS', progressGate: 10 },
        { id: null, seqNo: 2, stepName: 'Nghiệm thu cốt thép, ván khuôn trước khi đổ bê tông', acceptanceCriteria: 'Đúng bản vẽ thi công, sai số trong giới hạn hồ sơ thiết kế', pointType: 'HOLD', parties: 'TVGS, CĐT', progressGate: 40 },
        { id: null, seqNo: 3, stepName: 'Lấy mẫu bê tông tại hiện trường', acceptanceCriteria: 'Đúng tần suất theo chỉ dẫn kỹ thuật dự án', pointType: 'WITNESS', parties: 'TVGS', progressGate: 60 },
        { id: null, seqNo: 4, stepName: 'Nghiệm thu hoàn thành cấu kiện', acceptanceCriteria: 'Kết quả nén mẫu đạt mác thiết kế', pointType: 'HOLD', parties: 'TVGS, CĐT', progressGate: 100 },
      ],
    };
    if (ex) { s.p11Company.companyItpId = ex.id; return; }
    // QA/QC có vai trò phạm vi CÔNG TY vẫn bị từ chối: máy chủ chỉ coi phạm vi TENANT là "mọi dự án" (lỗi sản phẩm – bugs-11-hientruong.md, không lách bằng admin)
    const r = await ks.raw('POST', '/api/quality/itp/plans', body);
    if (r.status === 403) { s.p11Company.companyItpId = 'BLOCKED_403'; log.ok(`BỎ QUA ITP dùng chung ${code}: ks1 (QA/QC, phạm vi công ty) bị 403 – lỗi sản phẩm đã ghi`); return; }
    if (r.status >= 300) throw new sim.SimError(r.status, r.json?.error?.code, r.json?.error?.message, 'POST', '/api/quality/itp/plans');
    s.p11Company.companyItpId = r.json.data.id;
    log.ok(`ITP dùng chung ${code} #${r.json.data.id} (nháp – mẫu tham khảo)`);
  });
}

/** Quy trình duyệt chấm công riêng của dự án: GĐ dự án duyệt (thay mặc định "Ban lãnh đạo" của hệ thống). */
async function ensureCrewWorkflow(code, projectId, pmKey, log) {
  if (sim.state().p11Company?.crewWorkflows?.[code]) return;
  await sim.step(log, `admin: quy trình duyệt chấm công dự án ${code} – GĐ dự án ${pmKey} duyệt`, async () => {
    const st = sim.state(); const admin = sim.as('admin');
    const wfCode = `HT_CREW_ATTENDANCE_${code}`;
    const ex = (await admin.get('/api/workflow/definitions')).find(d => d.workflowCode === wfCode && d.isActive);
    const d = ex ?? await admin.post('/api/workflow/definitions', {
      workflowCode: wfCode, workflowName: `Hưng Thịnh – chấm công tổ đội ${code} (GĐ dự án duyệt)`, documentType: 'CREW_ATTENDANCE', companyId: st.company.id,
      branchId: null, projectId, minAmount: null, maxAmount: null, priority: 20, isActive: true,
      steps: [{ stepNo: 1, stepName: 'Giám đốc dự án duyệt bảng chấm công', approvalMode: 'ANY', approverType: 'USER', approverRoleId: null, approverUserId: st.users[pmKey].id,
        minAmount: null, slaHours: 24, allowDelegate: true, escalateToRoleId: null, skipIfApproved: false, managerLevel: null, quorumCount: null, conditions: [],
        allowReturn: true, requireCommentOnReject: true }],
    });
    await sim.updateState(s => { s.p11Company ??= {}; s.p11Company.crewWorkflows ??= {}; s.p11Company.crewWorkflows[code] = d.id; s.workflows[`CREW_ATTENDANCE_${code}`] = d.id; });
  });
}

module.exports = {
  key: KEY,
  needs: ['07-thicong-nghiemthu'],
  async run(code, log) {
    let st = sim.state();
    const plan = st.projectPlan.find(p => p.code === code);
    const prj = st.projects[code];
    if (!prj?.projectId) throw new Error(`${code}: chưa có projectId (phase 03)`);
    const projectId = prj.projectId;
    const pmKey = plan.pm, siteKey = plan.site;
    const pm = sim.as(pmKey), site = sim.as(siteKey), ks = sim.as('ks1'), kho = sim.as('kho1');
    const U = k => st.users[k].id;
    const seed = Number(code.slice(1));
    const P = () => sim.state().projects[code].p11 ?? {};
    const save = fn => sim.updateState(s => { s.projects[code].p11 ??= {}; fn(s.projects[code].p11); });

    await companySetup(log);
    await ensureCrewWorkflow(code, projectId, pmKey, log);
    st = sim.state();

    const project = await pm.get(`/api/projects/${projectId}`);
    const wbs = (await pm.get(`/api/projects/${projectId}/wbs`)).items.filter(i => i.status === 'ACTIVE');
    const leaves = wbs.filter(i => i.isLeaf && i.isCostBearing !== false).sort((a, b) => a.wbsCode.localeCompare(b.wbsCode, 'vi', { numeric: true }));
    const leafBy = (re, fallback) => leaves.find(l => re.test(l.wbsName)) ?? fallback;
    const wStruct = leafBy(/bê tông|kết cấu|thân/i, leaves[0]);
    const wFinish = leafBy(/hoàn thiện|kiến trúc/i, leaves[Math.min(4, leaves.length - 1)]);
    const wInfra = leafBy(/hạ tầng|ngoài nhà/i, leaves[leaves.length - 1]);
    const wElec = leafBy(/điện/i, leaves[Math.min(5, leaves.length - 1)]);

    // ============================================================================================================ 0. Quyết toán chi phí đã duyệt → mở lại (có duyệt)
    // Phase 08 đã duyệt quyết toán chi phí toàn dự án (đến ngày) → cổng WBS_SETTLED chặn MỌI chi phí mới (BAD-028), kể cả chi phí ngày sau mốc quyết toán.
    // Nghiệp vụ hệ thống chỉ cho: mở lại quyết toán (có duyệt) → ghi chi phí → lập quyết toán mới. kt2 (kế toán tổng hợp, fin.budget.manage) làm; qs1 → ktt → gd duyệt.
    const kt2 = sim.as('kt2');
    const needCost = !P().equipment || !P().attendance;
    if (needCost && !P().settlement?.reopened) {
      await sim.step(log, 'kt2: mở lại quyết toán chi phí dự án (có duyệt) để ghi chi phí bảo dưỡng + nhân công khoán phát sinh sau mốc quyết toán', async () => {
        const ov = await kt2.get(`/api/projects/${projectId}/cost-settlements`);
        const whole = ov.items.find(h => h.wbsItemId == null && ['APPROVED', 'REOPEN_PENDING'].includes(h.status));
        let info = { reopened: true, reopenedId: null };
        if (whole) {
          let h = whole;
          if (h.status === 'APPROVED') { const d = await kt2.post(`/api/cost-settlements/${h.id}/reopen`, { reason: 'Ghi nhận chi phí nhân công khoán theo chấm công tổ đội và chi phí bảo dưỡng thiết bị phát sinh sau ngày quyết toán (mô phỏng)', rowVersion: h.rowVersion }); h = d.head ?? d; }
          if (h.status === 'REOPEN_PENDING') await sim.approveAll(h.workflowInstanceId, { comment: 'Đồng ý mở lại quyết toán (mô phỏng)' });
          h = (await kt2.get(`/api/cost-settlements/${h.id}`)).head;
          if (h.status !== 'REOPENED') throw new Error(`quyết toán ${h.settlementNo} chưa mở lại (${h.status})`);
          info = { reopened: true, reopenedId: h.id, reopenedNo: h.settlementNo };
        }
        await save(p => { p.settlement = info; });
        log.ok(info.reopenedId ? `quyết toán ${info.reopenedNo} → REOPENED (qs1 → ktt → gd duyệt)` : 'không có quyết toán toàn dự án đã duyệt – không cần mở lại');
      });
    }

    // ============================================================================================================ 1. Thiết bị: nhập kho, điều chuyển, bảo dưỡng
    if (!P().equipment) {
      await sim.step(log, 'Thiết bị (kho1): nhập kho trung tâm → điều chuyển ra kho công trường → điều động; bảo dưỡng cẩu tháp / máy đào', async () => {
        const central = prj.centralWarehouseId, siteWh = prj.warehouseId;
        if (!central || !siteWh) throw new Error('thiếu kho trung tâm / kho công trường (phase 06)');
        const name = `Máy cắt uốn thép GQ40 – ${project.projectCode} (mô phỏng)`;
        const all = (await kho.get('/api/equipment?pageSize=200')).items;
        let eq = all.find(e => e.equipmentName === name);
        let transfers = 0;
        if (!eq) {
          eq = await kho.post('/api/equipment', { equipmentName: name, equipmentType: 'MACHINE', model: 'GQ40', serialNo: `GQ40-${projectId}-${seed}`, plateNo: null,
            ownershipType: 'OWNED', ownerPartnerId: null, purchaseDate: addDays(TODAY, -70), purchaseCost: 85_000_000, usefulLifeMonths: 60, residualValue: 5_000_000,
            warehouseId: central });
          transfers++; // RECEIVE vào kho trung tâm
          await kho.post(`/api/equipment/${eq.id}/transfer`, { warehouseId: siteWh, transferDate: addDays(TODAY, -35), note: `Điều chuyển kho trung tâm → kho công trường ${project.projectCode} (mô phỏng)` });
          transfers++;
          await kho.post(`/api/equipment/${eq.id}/assign`, { projectId, fromDate: addDays(TODAY, -30), dailyRate: 350_000, responsibleUserId: U(siteKey), wbsItemId: wStruct?.id ?? null });
        }
        // bảo dưỡng: máy đang điều động vào dự án
        const onSite = all.filter(e => e.currentProjectId === projectId && e.condition === 'IN_USE');
        const crane = onSite.find(e => /cẩu/i.test(e.equipmentName)), digger = onSite.find(e => /đào/i.test(e.equipmentName));
        const vendor = st.partners.suppliers[5].id;
        const maint = [];
        const planAndMaybeDone = async (e, type, planned, cost, desc, done) => {
          const cur = (await kho.get(`/api/equipment/${e.id}`)).maintenance ?? [];
          let m = cur.find(x => x.description === `${desc} (mô phỏng)` && x.status !== 'CANCELLED');
          if (!m) {
            const before = new Set(cur.map(x => x.id));
            const d = await kho.post(`/api/equipment/${e.id}/maintenance`, { maintenanceType: type, plannedDate: planned, vendorPartnerId: vendor, cost, description: `${desc} (mô phỏng)` });
            m = (d.maintenance ?? []).find(x => !before.has(x.id));
          }
          if (!m) throw new Error('không đọc được lịch bảo dưỡng vừa lập');
          if (done && m.status === 'PLANNED') await kho.post(`/api/equipment/maintenance/${m.id}/complete`, { performedDate: done.date, cost: done.cost, meterReading: done.meter ?? null, description: `${desc} – đã thực hiện (mô phỏng)` });
          maint.push({ id: m.id, equipment: e.equipmentCode, type, status: done ? 'DONE' : 'PLANNED' });
        };
        if (crane) {
          await planAndMaybeDone(crane, 'PREVENTIVE', addDays(TODAY, -6), 6_500_000, 'Bảo dưỡng định kỳ cẩu tháp: thay dầu tời, kiểm tra cáp, phanh', { date: addDays(TODAY, -5), cost: 6_800_000 });
          await planAndMaybeDone(crane, 'INSPECTION', addDays(TODAY, 25), 12_000_000, 'Kiểm định an toàn cẩu tháp định kỳ (đơn vị kiểm định)', null);
        }
        if (digger) await planAndMaybeDone(digger, 'REPAIR', addDays(TODAY, -9), 3_200_000, 'Sửa chữa: thay ống thủy lực gàu máy đào', { date: addDays(TODAY, -8), cost: 3_450_000, meter: 1250 + seed * 37 });
        await save(p => { p.equipment = { newId: eq.id, newCode: eq.equipmentCode, transfers, maintenance: maint }; });
        log.ok(`thiết bị: ${eq.equipmentCode} nhập kho + điều chuyển (${transfers} phiếu) + điều động; bảo dưỡng ${maint.length} phiếu (${maint.filter(m => m.status === 'DONE').length} hoàn thành – ghi chi phí dự án)`);
      });
    }

    // ============================================================================================================ 2. Tổ đội + thành viên
    if (!P().crews) {
      await sim.step(log, `CHT ${siteKey}: lập 2 tổ đội (tổ khoán nội bộ có đơn giá công, tổ của thầu phụ) + thành viên`, async () => {
        const sub = (prj.subcontracts ?? [])[0];
        const codeBase = project.projectCode.replace(/^DA-\d{4}-0*/, '');
        const existing = await site.get('/api/crews?includeInactive=true');
        const crews = {};
        const defs = [
          { k: 'A', crewCode: `TK-${codeBase}-BTCT`, crewName: `Tổ khoán bê tông – cốt thép ${project.projectCode} (mô phỏng)`, crewType: 'INTERNAL', partnerId: null, contractId: null,
            leaderName: personName(seed, 0).replace(' (mô phỏng)', ' – tổ trưởng (mô phỏng)'), dailyRate: 420_000 + seed * 10_000, costCodeId: prj.costCodes?.NC ?? null, size: 6,
            trades: ['Thợ cốt thép', 'Thợ cốt thép', 'Thợ bê tông', 'Thợ bê tông', 'Thợ cốp pha', 'Lao động phổ thông'] },
          sub && { k: 'B', crewCode: `TP-${codeBase}-${sub.packageCode}`.slice(0, 30), crewName: `Tổ thi công ${sub.packageName} – ${sub.subcontractorName}`.slice(0, 200), crewType: 'SUBCONTRACTOR',
            partnerId: sub.subcontractorId, contractId: sub.contractId, leaderName: personName(seed + 3, 9), dailyRate: null, costCodeId: null, size: 5,
            trades: ['Thợ chính', 'Thợ chính', 'Thợ phụ', 'Thợ phụ', 'Lao động phổ thông'] },
        ].filter(Boolean);
        for (const d of defs) {
          let c = existing.find(x => x.crewCode === d.crewCode);
          if (!c) c = await site.post('/api/crews', { crewCode: d.crewCode, crewName: d.crewName, crewType: d.crewType, partnerId: d.partnerId, contractId: d.contractId,
            leaderName: d.leaderName, leaderPhone: null, dailyRate: d.dailyRate, costCodeId: d.costCodeId, isActive: true });
          let detail = await site.get(`/api/crews/${c.id}`);
          for (let i = detail.members.length; i < d.size; i++)
            detail = await site.post(`/api/crews/${c.id}/members`, { hrEmployeeId: null, fullName: personName(seed * 3 + (d.k === 'B' ? 17 : 0), i + 1), idNumber: null,
              tradeName: d.trades[i], joinedOn: addDays(TODAY, -60), leftOn: null, isActive: true });
          crews[d.k] = { id: c.id, code: d.crewCode, type: d.crewType, rate: d.dailyRate, members: detail.members.filter(m => m.isActive).map(m => m.id) };
        }
        await save(p => { p.crews = crews; });
        log.ok(`tổ đội: ${Object.values(crews).map(c => `${c.code} (${c.members.length} người${c.rate ? `, ${fmt(c.rate)}/công` : ''})`).join('; ')}`);
      });
    }

    // ============================================================================================================ 3. Chấm công tổ đội có duyệt (CREW_LABOR)
    // ngày nhật ký có thiết bị: ngày gần nhất trước hôm nay chưa có nhật ký – chấm công cùng ngày để nhật ký lấy nhân lực từ chấm công
    const diaryDates = new Set((await site.get(`/api/projects/${projectId}/diaries?pageSize=500`)).items.map(d => d.diaryDate));
    let diaryDate = P().diary?.date ?? P().diaryDatePlanned;
    if (!diaryDate) {
      diaryDate = addDays(TODAY, -1);
      for (let i = 0; i < 60 && diaryDates.has(diaryDate); i++) diaryDate = addDays(diaryDate, -1);
      await save(p => { p.diaryDatePlanned = diaryDate; });
    }
    if (!P().attendance && P().crews) {
      await sim.step(log, `Chấm công tổ đội (CHT ${siteKey} lập, GĐDA ${pmKey} duyệt) – chi phí nhân công khoán CREW_LABOR`, async () => {
        const { DAY, OT } = sim.state().p11Company.shifts;
        const crews = P().crews;
        const days = [addDays(diaryDate, -2), addDays(diaryDate, -1), diaryDate];
        const have = (await site.get(`/api/projects/${projectId}/crew-attendance?pageSize=200`)).items;
        const out = [];
        const mk = async (crew, date, shiftId, wbsItemId, lines, note) => {
          const dup = have.find(a => a.crewId === crew.id && a.workDate === date && a.shiftId === shiftId && !['CANCELLED', 'REJECTED'].includes(a.status));
          if (dup) return dup;
          return site.post(`/api/projects/${projectId}/crew-attendance`, { crewId: crew.id, shiftId, wbsItemId, workDate: date, note, lines });
        };
        for (const [di, date] of days.entries()) {
          const A = crews.A;
          const aLines = A.members.map((m, i) => ({ memberId: m, manDays: (i + di) % 5 === 4 ? 0.5 : 1, note: (i + di) % 5 === 4 ? 'Nghỉ nửa buổi (mô phỏng)' : null }));
          const a = await mk(A, date, DAY, wStruct?.id ?? null, aLines, `Đổ bê tông, gia công cốt thép ${wStruct?.wbsName ?? ''} (mô phỏng)`);
          out.push({ a, crew: 'A', date, approve: true });
          if (di === 2) { // ca tối tăng cường ngày nhật ký
            const ot = await mk(A, date, OT, wStruct?.id ?? null, A.members.slice(0, 3).map(m => ({ memberId: m, manDays: 0.5, note: 'Tăng ca bảo dưỡng bê tông (mô phỏng)' })), 'Tăng ca tối (mô phỏng)');
            out.push({ a: ot, crew: 'A', date, approve: true });
          }
          if (crews.B) {
            const B = crews.B;
            const b = await mk(B, date, DAY, wFinish?.id ?? null, B.members.map(m => ({ memberId: m, manDays: 1, note: null })), `Thi công gói thầu phụ – theo dõi nhân lực (mô phỏng)`);
            out.push({ a: b, crew: 'B', date, approve: di < 2 }); // bảng ngày cuối của tổ thầu phụ để GĐDA duyệt trên màn hình (chờ duyệt)
          }
        }
        const res = [];
        for (const o of out) {
          let cur = await site.get(`/api/crew-attendance/${o.a.id}`);
          if (cur.status === 'DRAFT') cur = await site.post(`/api/crew-attendance/${o.a.id}/submit`);
          if (cur.status === 'PENDING_APPROVAL' && o.approve) {
            const inst = await sim.approveAll(cur.workflowInstanceId, { comment: 'Xác nhận công thực tế (mô phỏng)' });
            const who = [...new Set((inst.tasks ?? []).filter(t => t.status === 'APPROVED').map(t => sim.keyOfUserId(t.assigneeUserId)))].join(',');
            cur = await site.get(`/api/crew-attendance/${o.a.id}`);
            cur.approvedBy = who;
          }
          res.push({ id: cur.id, no: cur.attendanceNo, crew: o.crew, date: o.date, status: cur.status, manDays: cur.totalManDays, rateSource: cur.rateSource ?? null, cost: cur.costAmount ?? null, approvedBy: cur.approvedBy ?? null });
        }
        await save(p => { p.attendance = res; });
        const cost = res.reduce((s, r) => s + (r.cost ?? 0), 0);
        log.ok(`chấm công: ${res.length} bảng (${res.filter(r => r.status === 'APPROVED').length} duyệt bởi ${[...new Set(res.map(r => r.approvedBy).filter(Boolean))].join('/')}, ${res.filter(r => r.status === 'PENDING_APPROVAL').length} chờ duyệt); chi phí nhân công khoán ${fmt(cost)} (nguồn ${[...new Set(res.map(r => r.rateSource).filter(Boolean))].join('/')})`);
        if (!res.some(r => r.cost > 0)) throw new Error('không bảng chấm công nào ghi chi phí CREW_LABOR');
      });
    }

    // ============================================================================================================ 3b. Lập lại quyết toán chi phí (đến ngày) sau khi ghi chi phí
    if (P().settlement?.reopened && P().equipment && P().attendance && !P().settlement?.newId) {
      await sim.step(log, 'kt2: lập quyết toán chi phí mới đến ngày (qs1 → ktt → gd duyệt)', async () => {
        const ov = await kt2.get(`/api/projects/${projectId}/cost-settlements`);
        let h = ov.items.find(x => x.wbsItemId == null && ['DRAFT', 'PENDING_APPROVAL', 'APPROVED'].includes(x.status));
        if (!h) { const d = await kt2.post(`/api/projects/${projectId}/cost-settlements`, { wbsItemId: null, asOfDate: addDays(TODAY, -1), note: 'Quyết toán chi phí đến ngày – sau khi mở lại để ghi nhân công khoán, bảo dưỡng (mô phỏng)' }); h = d.head ?? d; }
        if (h.status === 'DRAFT') { const r = await kt2.post(`/api/cost-settlements/${h.id}/submit`, { rowVersion: h.rowVersion }); h = r.head ?? r; }
        if (h.status === 'PENDING_APPROVAL') await sim.approveAll(h.workflowInstanceId, { comment: 'Duyệt quyết toán chi phí (mô phỏng)' });
        h = (await kt2.get(`/api/cost-settlements/${h.id}`)).head;
        await save(p => { p.settlement = { ...p.settlement, newId: h.id, newNo: h.settlementNo, status: h.status, incurred: h.incurred }; });
        log.ok(`quyết toán chi phí mới ${h.settlementNo} đến ${h.asOfDate}: phát sinh ${fmt(h.incurred)} → ${h.status}`);
      });
    }

    // ============================================================================================================ 4. Nhật ký công trường có thiết bị + nhân lực từ chấm công
    if (!P().diary && P().attendance) {
      await sim.step(log, `Nhật ký ngày ${diaryDate} (CHT ${siteKey}): nhân lực lấy từ chấm công, thiết bị điều động; GĐDA xác nhận`, async () => {
        let dia = (await site.get(`/api/projects/${projectId}/diaries?pageSize=500`)).items.find(d => d.diaryDate === diaryDate);
        const eqs = await site.get(`/api/projects/${projectId}/diary-equipment?date=${diaryDate}`);
        if (!eqs.length) throw new Error('không có thiết bị điều động vào dự án ngày nhật ký');
        if (!dia) {
          dia = await site.post(`/api/projects/${projectId}/diaries`, { diaryDate, weatherMorning: 'Nắng nhẹ', weatherAfternoon: 'Nhiều mây', temperatureC: 29,
            equipmentSummary: eqs.map(e => e.equipmentName.replace(/ \(mô phỏng\)$/, '')).join('; '),
            workSummary: `Tăng cường thi công ${wStruct?.wbsName ?? 'kết cấu'} – đổ bê tông, bảo dưỡng; tổ thầu phụ thi công ${wFinish?.wbsName ?? 'hoàn thiện'} (mô phỏng)`,
            issues: null, instructions: 'GĐDA yêu cầu bố trí ca tối bảo dưỡng bê tông (mô phỏng)', manpower: null,
            equipment: eqs.map((e, i) => ({ equipmentId: e.equipmentId, note: i === 0 ? 'Hoạt động cả ca (mô phỏng)' : 'Hoạt động buổi sáng (mô phỏng)', createUsageLog: false })) });
        }
        let cur = await site.get(`/api/site-diaries/${dia.id}`);
        if (cur.status === 'DRAFT') cur = await site.post(`/api/site-diaries/${dia.id}/submit`);
        if (cur.status === 'SUBMITTED') cur = await pm.post(`/api/site-diaries/${dia.id}/confirm`);
        await save(p => { p.diary = { id: cur.id, date: diaryDate, status: cur.status, equipment: (cur.equipment ?? []).length, manpower: cur.manpowerCount, warnings: (cur.warnings ?? []).length }; });
        log.ok(`nhật ký ${diaryDate}: ${(cur.equipment ?? []).length} thiết bị, ${cur.manpowerCount} người từ chấm công (${(cur.manpower ?? []).length} dòng), trạng thái ${cur.status}`);
      });
    }

    // ============================================================================================================ 5. ITP + bước kiểm / điểm dừng + phiếu kiểm tra gắn bước kiểm
    if (!P().itp && wStruct) {
      await sim.step(log, `ITP (ks1 lập, GĐDA ${pmKey} áp dụng) cho ${wStruct.wbsCode} ${wStruct.wbsName} + phiếu kiểm tra theo bước kiểm`, async () => {
        const planCode = `ITP-${project.projectCode}-01`;
        let plan = (await ks.get(`/api/quality/itp/plans?projectId=${projectId}`)).find(p => p.planCode === planCode);
        if (!plan) plan = await ks.post('/api/quality/itp/plans', {
          projectId, wbsItemId: wStruct.id, workType: null, planCode, planName: `ITP ${wStruct.wbsName} – ${project.projectCode} (mô phỏng)`,
          description: 'Kế hoạch kiểm tra & thử nghiệm hạng mục kết cấu – điểm dừng TVGS/CĐT (mô phỏng)', items: [
            { id: null, seqNo: 1, stepName: 'Kiểm tra hồ sơ vật liệu đầu vào (thép, bê tông thương phẩm)', acceptanceCriteria: 'Chứng chỉ chất lượng, phiếu thí nghiệm đạt (mô phỏng)', pointType: 'REVIEW', parties: 'QA/QC, TVGS', progressGate: 10 },
            { id: null, seqNo: 2, stepName: 'Nghiệm thu cốt thép, ván khuôn trước khi đổ bê tông', acceptanceCriteria: 'Đúng bản vẽ thi công được duyệt (mô phỏng)', pointType: 'HOLD', parties: 'TVGS, CĐT', progressGate: 40 },
            { id: null, seqNo: 3, stepName: 'Lấy mẫu, đúc mẫu bê tông tại hiện trường', acceptanceCriteria: 'Đúng tần suất chỉ dẫn kỹ thuật dự án (mô phỏng)', pointType: 'WITNESS', parties: 'TVGS', progressGate: 60 },
            { id: null, seqNo: 4, stepName: 'Nghiệm thu hoàn thành kết cấu', acceptanceCriteria: 'Kết quả nén mẫu đạt mác thiết kế (mô phỏng)', pointType: 'HOLD', parties: 'TVGS, CĐT', progressGate: 100 },
          ] });
        let full = await ks.get(`/api/quality/itp/plans/${plan.id}`);
        if (full.status !== 'ACTIVE') full = await pm.post(`/api/quality/itp/plans/${plan.id}/activate`, { rowVersion: full.rowVersion });
        const items = [...full.items].sort((a, b) => a.seqNo - b.seqNo);
        const results = [['PASS', null], ['PASS', null], ['CONDITIONAL', 'Đạt – bổ sung biên bản lấy mẫu có chữ ký TVGS (mô phỏng)'], null]; // bước 4 (điểm dừng) đang chờ kết quả
        const insps = [];
        for (const [i, it] of items.entries()) {
          const insp = await ks.post(`/api/projects/${projectId}/inspections`, { inspectionType: it.pointType === 'HOLD' ? 'HOLD_POINT' : 'WORK', wbsItemId: wStruct.id, inspectionDate: addDays(TODAY, -(items.length - i) * 2),
            inspectorUserId: U('ks1'), findings: `Kiểm tra theo bước ${it.seqNo} – ${it.stepName} (mô phỏng)`, itpItemId: it.id });
          if (results[i]) await ks.post(`/api/inspections/${insp.id}/complete`, { result: results[i][0], findings: results[i][1] });
          insps.push({ id: insp.id, no: insp.inspectionNo, step: it.seqNo, result: results[i]?.[0] ?? 'DRAFT' });
        }
        const status = await pm.get(`/api/quality/itp/projects/${projectId}/status?wbsItemId=${wStruct.id}`);
        await save(p => { p.itp = { planId: plan.id, planCode, status: full.status, items: items.length, inspections: insps, states: status.map(s => `${s.seqNo}:${s.state}`) }; });
        log.ok(`ITP ${planCode}: ${items.length} bước (${items.filter(i => i.pointType === 'HOLD').length} điểm dừng), ${insps.length} phiếu kiểm tra; trạng thái ${status.map(s => `${s.seqNo}:${s.state}`).join(' ')}`);
      });
    }

    // ============================================================================================================ 6. Change Request (thay đổi ngày / tỷ trọng) có duyệt
    if (!P().changeRequests && wInfra && wFinish) {
      await sim.step(log, `Change Request (GĐDA ${pmKey} lập, Ban lãnh đạo duyệt) – áp dụng ngày & tỷ trọng WBS`, async () => {
        const v = (prj.variations ?? []).find(x => x.status === 'APPROVED');
        const list = await pm.get(`/api/projects/${projectId}/change-requests`);
        const title1 = `Điều chỉnh tiến độ ${wInfra.wbsName} và tỷ trọng ${wFinish.wbsName} theo phát sinh ${v?.no ?? ''} (mô phỏng)`.replace(/\s+/g, ' ');
        let cr = list.find(c => c.title === title1);
        if (!cr) cr = await pm.post(`/api/projects/${projectId}/change-requests`, {
          title: title1, reason: 'Chủ đầu tư bổ sung phạm vi hạ tầng ngoài nhà; điều chỉnh thời hạn và tỷ trọng tương ứng (mô phỏng)', variationId: v?.id ?? null,
          items: [
            { wbsItemId: wInfra.id, newStart: null, newEnd: addDays(wInfra.plannedEnd, 21), newWeight: null, unit: null, oldQuantity: null, newQuantity: null,
              estimatedCost: v ? Math.round(v.amount * 0.6) : 50_000_000, note: 'Gia hạn 21 ngày (mô phỏng)' },
            { wbsItemId: wFinish.id, newStart: null, newEnd: null, newWeight: Number(wFinish.weight) + 1, unit: 'm2', oldQuantity: 1000 * seed, newQuantity: 1000 * seed + 120,
              estimatedCost: v ? Math.round(v.amount * 0.4) : 30_000_000, note: 'Tăng khối lượng hoàn thiện (mô phỏng)' },
          ] });
        cr = await pm.get(`/api/projects/${projectId}/change-requests/${cr.id}`);
        if (cr.status === 'DRAFT') cr = await pm.post(`/api/projects/${projectId}/change-requests/${cr.id}/submit`, { rowVersion: cr.rowVersion });
        let approvedBy = null;
        if (cr.status === 'PENDING') {
          const inst = await sim.approveAll(cr.workflowInstanceId, { comment: 'Đồng ý điều chỉnh (mô phỏng)' });
          approvedBy = [...new Set(inst.tasks.filter(t => t.status === 'APPROVED').map(t => sim.keyOfUserId(t.assigneeUserId)))].join(',');
          cr = await pm.get(`/api/projects/${projectId}/change-requests/${cr.id}`);
        }
        const after = (await pm.get(`/api/projects/${projectId}/wbs`)).items;
        const infraAfter = after.find(i => i.id === wInfra.id), finishAfter = after.find(i => i.id === wFinish.id);
        // yêu cầu thứ hai: nháp (đang soạn) – dời ngày hạng mục điện
        const title2 = `Dời ngày bắt đầu ${wElec.wbsName} do chờ thiết bị nhập khẩu (mô phỏng)`;
        let cr2 = list.find(c => c.title === title2);
        if (!cr2 && wElec && wElec.id !== wInfra.id && wElec.id !== wFinish.id && wElec.plannedStart)
          cr2 = await pm.post(`/api/projects/${projectId}/change-requests`, { title: title2, reason: 'Thiết bị tủ điện tổng giao trễ 2 tuần (mô phỏng)', variationId: null,
            items: [{ wbsItemId: wElec.id, newStart: addDays(wElec.plannedStart, 14), newEnd: wElec.plannedEnd ? addDays(wElec.plannedEnd, 14) : null, newWeight: null, unit: null,
              oldQuantity: null, newQuantity: null, estimatedCost: null, note: 'Đang soạn (mô phỏng)' }] });
        const crs = [{ id: cr.id, no: cr.requestNo, status: cr.status, approvedBy }, cr2 && { id: cr2.id, no: cr2.requestNo, status: cr2.status }].filter(Boolean);
        await save(p => { p.changeRequests = crs; });
        log.ok(`Change Request: ${cr.requestNo} ${cr.status} (duyệt: ${approvedBy}) – ${wInfra.wbsCode} kết thúc ${wInfra.plannedEnd} → ${infraAfter?.plannedEnd}, ${wFinish.wbsCode} trọng số ${wFinish.weight} → ${finishAfter?.weight}; ${cr2 ? `${cr2.requestNo} nháp` : 'không có CR nháp'}`);
        if (cr.status !== 'APPROVED') throw new Error(`Change Request ${cr.requestNo} chưa duyệt (${cr.status})`);
      });
    }

    // ============================================================================================================ 7. Đóng dự án: checklist hoàn công (+ bàn giao P01)
    const full = code === 'P01'; // dự án nhỏ nhất: đủ hồ sơ hoàn công + bàn giao; các dự án khác chỉ lập checklist, nộp một phần
    if (!P().closeout) {
      await sim.step(log, `Checklist hồ sơ hoàn công (GĐDA ${pmKey}; CHT ${siteKey} upload tài liệu ASBUILT)${full ? ' – đủ hồ sơ' : ' – nộp một phần'}`, async () => {
        const tid = sim.state().p11Company.closeoutTemplateId;
        let cl = (await pm.get(`/api/projects/${projectId}/closeout-checklists`)).find(c => c.sourceChecklistId === tid);
        if (!cl) cl = await pm.post(`/api/projects/${projectId}/closeout-checklists`, { templateId: tid, checklistName: `Hồ sơ hoàn công ${project.projectCode} (mô phỏng)`, description: null });
        const items = [...cl.items].sort((a, b) => a.sortOrder - b.sortOrder);
        const nSubmit = full ? items.length : 3, nApprove = full ? items.filter(i => i.isRequired).length : 1;
        let docs = 0, sub = 0, appr = 0;
        for (const [i, it] of items.entries()) {
          if (i >= nSubmit) break;
          let cur = it;
          if (cur.status === 'NOT_SUBMITTED') {
            const doc = await uploadDoc(site, projectId, `${it.itemName} – ${project.projectCode} (mô phỏng)`, `hoan-cong-${project.projectCode}-${i + 1}.pdf`, 'ASBUILT');
            docs++;
            cl = await pm.post(`/api/projects/${projectId}/closeout-checklists/${cl.id}/items/${it.id}/status`, { status: 'SUBMITTED', documentId: doc.id, note: 'Nộp hồ sơ (mô phỏng)', rowVersion: cur.rowVersion });
            cur = cl.items.find(x => x.id === it.id); sub++;
          }
          if (cur.status === 'SUBMITTED' && cur.isRequired && appr < nApprove && (full || i === 0)) {
            cl = await pm.post(`/api/projects/${projectId}/closeout-checklists/${cl.id}/items/${it.id}/status`, { status: 'APPROVED', documentId: null, note: 'Đạt – đủ chữ ký (mô phỏng)', rowVersion: cur.rowVersion });
            appr++;
          }
        }
        cl = (await pm.get(`/api/projects/${projectId}/closeout-checklists`)).find(c => c.id === cl.id);
        await save(p => { p.closeout = { checklistId: cl.id, items: cl.items.length, docs, submitted: cl.items.filter(x => x.status !== 'NOT_SUBMITTED').length, approvedRequired: cl.approvedRequiredCount, required: cl.requiredCount }; });
        log.ok(`checklist hoàn công #${cl.id}: ${cl.items.length} mục, đã nộp ${cl.items.filter(x => x.status !== 'NOT_SUBMITTED').length}, bắt buộc đã duyệt ${cl.approvedRequiredCount}/${cl.requiredCount}; ${docs} tài liệu ASBUILT`);
      });
    }
    if (full && !P().handover) {
      await sim.step(log, `Biên bản bàn giao công trình cho chủ đầu tư (GĐDA ${pmKey}) + bảo hành`, async () => {
        const title = `Bàn giao đưa vào sử dụng công trình ${project.projectName} (mô phỏng)`.slice(0, 200);
        let h = (await pm.get(`/api/projects/${projectId}/handovers`)).find(x => x.title === title);
        if (!h) h = (await pm.post(`/api/projects/${projectId}/handovers`, { title, wbsItemId: null, handoverDate: addDays(TODAY, -1), receiverName: 'Đại diện Ban QLDA chủ đầu tư (mô phỏng)',
          receiverPartnerId: st.partners.investors[code] ?? null, warrantyMonths: prj.mainContract?.warrantyMonths ?? 24, milestoneId: null, portalApprovalId: null,
          note: 'Bàn giao toàn bộ công trình; tồn tại nhỏ khắc phục trong thời gian bảo hành (mô phỏng)' })).handover;
        let d = await pm.get(`/api/projects/${projectId}/handovers/${h.id}`);
        if (d.handover.status === 'DRAFT') d = await pm.post(`/api/projects/${projectId}/handovers/${h.id}/confirm`, { rowVersion: d.handover.rowVersion });
        const check = await pm.get(`/api/projects/${projectId}/close-check`);
        await save(p => { p.handover = { id: d.handover.id, no: d.handover.handoverNo, status: d.handover.status, warrantyEnd: d.handover.warrantyEndDate, guarantees: d.warrantyGuarantees.length,
          closeCheck: { canClose: check.canClose, blockers: check.blockers.map(b => `${b.kind}:${b.count}`) } }; });
        log.ok(`bàn giao ${d.handover.handoverNo} ${d.handover.status}, bảo hành đến ${d.handover.warrantyEndDate}, ${d.warrantyGuarantees.length} bảo lãnh cần theo dõi giải tỏa; điều kiện đóng dự án: ${check.canClose ? 'đủ' : 'chưa đủ – ' + check.blockers.map(b => `${b.title} (${b.count})`).join('; ')} → không chuyển trạng thái dự án`);
      });
    }

    // ============================================================================================================ 8. Vi phạm / bảo hành thầu phụ – không có API
    if (!P().skipped) {
      await save(p => { p.skipped = ['sub.Violation', 'sub.WarrantyClaim']; });
      log.ok('BỎ QUA vi phạm & bảo hành thầu phụ (sub.Violation, sub.WarrantyClaim): hệ thống chỉ có bảng + quyền sub.violation.manage, không có API/màn hình ghi dữ liệu');
    }
  },
};
