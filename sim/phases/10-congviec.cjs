/*
 * Phase 10 – Quản lý công việc & tiến độ dự án (agent "congviec"). DỮ LIỆU MÔ PHỎNG: nội dung công việc, ngày, khối lượng là giả lập.
 *
 * Người làm:
 *   - admin: chỉ phần cấu hình cấp công ty cần quyền prj.task.config (không vai trò nghiệp vụ nào có): bước chuyển trạng thái công việc,
 *     lịch làm việc / ngày nghỉ, mẫu công việc, "lưu công việc thành mẫu".
 *   - GĐ dự án (plan.pm): lập công việc, giao việc, thành viên, phụ thuộc Gantt, áp dụng mẫu, quy tắc lặp, liên kết hồ sơ, mốc hợp đồng,
 *     phụ thuộc WBS, mẫu WBS, cấu hình mã WBS, baseline tiến độ.
 *   - Người thực hiện (CHT plan.site, ks1, QS dự án, mh2) tự cập nhật trạng thái / checklist / bình luận; gd là người duyệt một công việc.
 *
 * ĐỌC state.projects[code]: projectId, projectCode, mainContract.id, members (QS dự án), site.fieldIssues, thicong.done[*].acceptance.date
 * ĐỌC state.projectPlan: pm, site.
 * GHI state.projects[code].work10: { tasks: {A,A1,A2,B,C,D,E,F: {id,no}}, done: {<bước>: true}, links, deps, templateApply, recurrences: [ids],
 *                                    baselineId, wbsDeps, milestones: [ids] }
 * GHI state.work10 (cấp công ty): { workflow, calendar, templates: {SAFETY, ACCEPT, REPORT: id}, fromTaskTemplateId, wbsSetting, wbsTemplateId }
 *
 * Không làm (ghi lý do trong báo cáo): prj.Phase, prj.Risk – không có API ghi; AI công việc – cần nhà cung cấp AI.
 */
const fs = require('fs');
const sim = require('../lib.cjs');

const KEY = '10-congviec';
const T = n => sim.today(n);
const STATE_FILE = process.env.SIM_STATE ? require('path').resolve(process.env.SIM_STATE) : require('path').join(__dirname, '..', 'state.json');

/** Khóa riêng của phase cho phần cấp công ty (các dự án chạy song song) – không giữ khóa state.json lâu. */
async function companyLock(fn) {
  const lock = STATE_FILE + '.p10lock';
  for (let i = 0; ; i++) {
    try { fs.mkdirSync(lock); break; } catch {
      if (i > 2400) throw new Error('p10 lock timeout');
      // khóa mồ côi (tiến trình chết) quá 10 phút → gỡ
      try { if (Date.now() - fs.statSync(lock).mtimeMs > 600_000) fs.rmdirSync(lock); } catch { /* bỏ qua */ }
      await sim.sleep(250);
    }
  }
  try { return await fn(); } finally { fs.rmdirSync(lock); }
}
const saveCo = fn => sim.updateState(s => { s.work10 ??= {}; fn(s.work10); });

// ---------------------------------------------------------------------------------------------------------------- cấp công ty
async function companySetup(log) {
  return companyLock(async () => {
    const st = sim.state();
    const co = st.work10 ?? {};
    const admin = sim.as('admin');

    // 1. Quy trình trạng thái công việc: các bước chuyển cho phép (prj.TaskTransition)
    if (!co.workflow) {
      await sim.step(log, 'admin cấu hình bước chuyển trạng thái công việc', async () => {
        const wf = await admin.get('/api/work/workflow');
        const codes = new Set(wf.statuses.map(s => s.statusCode));
        const pairs = [['TODO', 'IN_PROGRESS'], ['TODO', 'DONE'], ['TODO', 'CANCELLED'], ['IN_PROGRESS', 'TODO'], ['IN_PROGRESS', 'REVIEW'], ['IN_PROGRESS', 'DONE'],
          ['IN_PROGRESS', 'CANCELLED'], ['REVIEW', 'IN_PROGRESS'], ['REVIEW', 'DONE'], ['REVIEW', 'CANCELLED'], ['DONE', 'IN_PROGRESS'], ['CANCELLED', 'TODO']]
          .filter(([a, b]) => codes.has(a) && codes.has(b));
        // giữ nguyên các bước đã có (nếu ai đó đã cấu hình), chỉ bổ sung
        const have = new Set(wf.transitions.map(t => `${t.fromStatusCode}>${t.toStatusCode}`));
        const transitions = [...wf.transitions, ...pairs.filter(([a, b]) => !have.has(`${a}>${b}`)).map(([a, b]) => ({ fromStatusCode: a, toStatusCode: b }))];
        // giới hạn WIP mô phỏng cho cột "Chờ kiểm tra" (20 việc / dự án)
        const statuses = wf.statuses.map(s => ({ statusCode: s.statusCode, statusName: s.statusName, category: s.category, sortOrder: s.sortOrder,
          wipLimit: s.statusCode === 'REVIEW' ? (s.wipLimit ?? 20) : s.wipLimit, isDefault: s.isDefault, isActive: s.isActive }));
        const r = await admin.put('/api/work/workflow', { statuses, transitions });
        await saveCo(c => { c.workflow = { transitions: r.transitions.length }; });
      });
    }

    // 2. Lịch làm việc: ngày nghỉ lễ, nghỉ nửa ngày, ngày làm bù (prj.WorkCalendarDay)
    if (!co.calendar) {
      await sim.step(log, 'admin lập lịch làm việc / ngày nghỉ 2026–2027', async () => {
        const days = [
          ['2026-12-31', 'HOLIDAY', 'Chiều 31/12 – tổng kết năm (nghỉ nửa ngày, mô phỏng)', 4, true],
          ['2027-01-01', 'HOLIDAY', 'Tết Dương lịch', null, false],
          ['2027-02-04', 'HOLIDAY', 'Tất niên công ty (nghỉ nửa ngày, mô phỏng)', 4, true],
          ['2027-02-05', 'HOLIDAY', 'Nghỉ Tết Nguyên đán (lịch mô phỏng – theo thông báo chính thức)', null, false],
          ['2027-02-08', 'HOLIDAY', 'Nghỉ Tết Nguyên đán (lịch mô phỏng – theo thông báo chính thức)', null, false],
          ['2027-02-09', 'HOLIDAY', 'Nghỉ Tết Nguyên đán (lịch mô phỏng – theo thông báo chính thức)', null, false],
          ['2027-02-10', 'HOLIDAY', 'Nghỉ Tết Nguyên đán (lịch mô phỏng – theo thông báo chính thức)', null, false],
          ['2027-02-11', 'HOLIDAY', 'Nghỉ Tết Nguyên đán (lịch mô phỏng – theo thông báo chính thức)', null, false],
          ['2027-02-20', 'WORKDAY', 'Làm bù thứ Bảy sau Tết (mô phỏng)', null, true],
          ['2027-04-30', 'HOLIDAY', 'Ngày Giải phóng miền Nam', null, false],
          ['2027-05-01', 'HOLIDAY', 'Quốc tế Lao động', null, false],
          ['2027-09-02', 'HOLIDAY', 'Quốc khánh', null, false],
        ];
        const existing = new Set();
        for (const y of [2026, 2027]) for (const d of (await admin.get(`/api/work/calendar-days?year=${y}`)).days) existing.add(String(d.calendarDate).slice(0, 10));
        let made = 0;
        for (const [date, type, name, hours, companyOnly] of days) {
          if (existing.has(date)) continue;
          await admin.post('/api/work/calendar-days', { calendarDate: date, dayType: type, dayName: name, workingHours: hours, companyOnly, note: '(mô phỏng)' });
          made++;
        }
        await saveCo(c => { c.calendar = { created: made }; });
      });
    }

    // 3. Mẫu công việc cấp công ty (prj.TaskTemplate / Item / ChecklistItem)
    const tplDefs = {
      ACCEPT: { templateName: 'Nghiệm thu công việc xây dựng (mẫu mô phỏng)', description: 'Trình tự chuẩn bị – mời nghiệm thu – lập biên bản (mô phỏng)', items: [
        { key: 'a', parentKey: null, title: 'Chuẩn bị hồ sơ nghiệm thu', description: 'Tập hợp hồ sơ chất lượng của công việc (mô phỏng)', priority: 'HIGH', estimatedHours: 8,
          startOffsetDays: 0, dueOffsetDays: 1, requiresApproval: false, checklist: ['Biên bản lấy mẫu vật liệu', 'Kết quả thí nghiệm', 'Bản vẽ hoàn công', 'Nhật ký thi công liên quan'] },
        { key: 'b', parentKey: 'a', title: 'Mời TVGS / CĐT nghiệm thu', description: null, priority: 'MEDIUM', estimatedHours: 2, startOffsetDays: 2, dueOffsetDays: 2,
          requiresApproval: false, checklist: ['Gửi phiếu yêu cầu nghiệm thu'] },
        { key: 'c', parentKey: null, title: 'Lập và ký biên bản nghiệm thu', description: 'Người thực hiện không tự xác nhận hoàn thành', priority: 'HIGH', estimatedHours: 4,
          startOffsetDays: 3, dueOffsetDays: 4, requiresApproval: true, checklist: ['Đủ chữ ký các bên', 'Lưu hồ sơ vào hệ thống'] },
      ] },
      SAFETY: { templateName: 'Kiểm tra an toàn lao động tuần (mẫu mô phỏng)', description: 'Kiểm tra định kỳ hằng tuần tại công trường (mô phỏng)', items: [
        { key: 'a', parentKey: null, title: 'Kiểm tra an toàn hiện trường tuần', description: 'Đi kiểm tra toàn công trường, lập biên bản nếu có vi phạm (mô phỏng)',
          priority: 'HIGH', estimatedHours: 3, startOffsetDays: 0, dueOffsetDays: 0, requiresApproval: false,
          checklist: ['Giàn giáo, lan can, lưới chống rơi', 'Điện thi công, tủ điện', 'Phòng cháy chữa cháy', 'Trang bị bảo hộ lao động'] },
      ] },
      REPORT: { templateName: 'Báo cáo tiến độ tháng (mẫu mô phỏng)', description: 'Tổng hợp tiến độ – khối lượng – vướng mắc trong tháng (mô phỏng)', items: [
        { key: 'a', parentKey: null, title: 'Tổng hợp báo cáo tiến độ tháng', description: null, priority: 'MEDIUM', estimatedHours: 6, startOffsetDays: 0, dueOffsetDays: 2,
          requiresApproval: false, checklist: ['Cập nhật % hoàn thành WBS', 'So sánh với baseline', 'Liệt kê vướng mắc, kiến nghị'] },
      ] },
    };
    const templates = { ...(co.templates ?? {}) };
    if (Object.keys(tplDefs).some(k => !templates[k])) {
      await sim.step(log, 'admin lập mẫu công việc cấp công ty', async () => {
        const list = await admin.get('/api/work/templates?includeInactive=true');
        for (const [k, def] of Object.entries(tplDefs)) {
          if (templates[k]) continue;
          const found = list.find(t => t.templateName === def.templateName);
          templates[k] = found ? found.id : (await admin.post('/api/work/templates', { ...def, isActive: true })).template.id;
        }
        await saveCo(c => { c.templates = templates; });
      });
    }

    // 4. Cấu hình mã WBS của công ty (prj.WbsSetting) – GĐ dự án có prj.wbs.manage
    const plan0 = st.projectPlan[0];
    if (!co.wbsSetting) {
      await sim.step(log, `GĐDA ${plan0.pm} đặt mẫu mã WBS của công ty`, async () => {
        const pm = sim.as(plan0.pm);
        const cur = await pm.get('/api/wbs-templates/settings');
        const r = cur.codePattern ? cur : await pm.put('/api/wbs-templates/settings', { codePattern: '{L1:00}.{L2:00}.{L3:00}', rowVersion: cur.rowVersion });
        await saveCo(c => { c.wbsSetting = { codePattern: r.codePattern }; });
      });
    }

    // 5. Mẫu WBS (prj.WbsTemplate / Item): lưu từ dự án có WBS nhiều cấp nhất
    if (!co.wbsTemplateId) {
      await sim.step(log, 'GĐDA lưu WBS dự án thành mẫu WBS công ty', async () => {
        const cands = st.projectPlan.filter(p => st.projects[p.code]?.projectId);
        let best = null;
        for (const p of cands) {
          const w = await sim.as(p.pm).get(`/api/projects/${st.projects[p.code].projectId}/wbs`);
          if (!best || w.items.length > best.n) best = { p, n: w.items.length };
        }
        const pm = sim.as(best.p.pm);
        const code = 'WBS-NCT-01';
        const ex = (await pm.get('/api/wbs-templates')).find(t => t.templateCode === code);
        const t = ex ?? await pm.post(`/api/projects/${st.projects[best.p.code].projectId}/wbs/save-template`,
          { templateCode: code, templateName: 'WBS mẫu công trình dân dụng cao tầng (mô phỏng)', description: `Lưu từ dự án ${best.p.code} (mô phỏng)` });
        await saveCo(c => { c.wbsTemplateId = t.id ?? t.template?.id; });
      });
    }
    return sim.state().work10 ?? {};
  });
}

// ---------------------------------------------------------------------------------------------------------------- theo dự án
module.exports = {
  key: KEY,
  needs: ['03-trungthau-hopdong', '04-dutoan-thicong', '07-thicong-nghiemthu'],
  async run(code, log) {
    const st = sim.state();
    const plan = st.projectPlan.find(p => p.code === code);
    const prj = st.projects[code];
    if (!prj?.projectId) throw new Error(`${code}: chưa có projectId (phase 03)`);
    const projectId = prj.projectId;
    const U = k => st.users[k].id;
    const pmKey = plan.pm, siteKey = plan.site, engKey = 'ks1', mhKey = 'mh2', apprKey = 'gd';
    const qsKey = prj.members?.find(m => m.role === 'QS')?.key ?? 'qs2';
    const pm = sim.as(pmKey);
    const save = fn => sim.updateState(s => { s.projects[code].work10 ??= {}; fn(s.projects[code].work10); });
    const w10 = () => sim.state().projects[code].work10 ?? {};
    const done = k => !!w10().done?.[k];
    const mark = k => save(w => { w.done ??= {}; w.done[k] = true; });

    const co = await companySetup(log);

    // ------------------------------------------------------------------ 1. Công việc 3 tuần tới (look-ahead)
    const defs = {
      A: { title: 'Lập biện pháp thi công đợt kế tiếp', description: 'Biện pháp thi công cho phần việc tháng 01/2027, trình GĐ duyệt (mô phỏng)', priority: 'HIGH',
        assignee: siteKey, start: T(-5), due: T(7), hours: 24, approval: true },
      A1: { parent: 'A', title: 'Khảo sát mặt bằng, hiện trạng thi công', description: null, priority: 'MEDIUM', assignee: siteKey, start: T(-5), due: T(-2), hours: 6 },
      A2: { parent: 'A', title: 'Thuyết minh biện pháp và bản vẽ biện pháp', description: null, priority: 'MEDIUM', assignee: engKey, start: T(-2), due: T(5), hours: 16 },
      B: { title: 'Kiểm tra an toàn giàn giáo, lan can các tầng đang thi công', description: 'Kiểm tra định kỳ theo kế hoạch ATLĐ (mô phỏng)', priority: 'HIGH',
        assignee: engKey, start: T(-3), due: T(4), hours: 8 },
      C: { title: 'Đối chiếu khối lượng cho đợt thanh toán kế tiếp', description: 'Đối chiếu khối lượng thực hiện với BOQ hợp đồng (mô phỏng)', priority: 'MEDIUM',
        assignee: qsKey, start: T(8), due: T(20), hours: 32 },
      D: { title: 'Đặt hàng vật tư chính tháng 01/2027', description: 'Thép, xi măng, cát đá theo kế hoạch vật tư (mô phỏng)', priority: 'MEDIUM',
        assignee: mhKey, start: T(1), due: T(10), hours: 12 },
      E: { title: 'Mốc: hoàn thành khối lượng kế hoạch tháng 01/2027', description: null, priority: 'HIGH', assignee: pmKey, start: null, due: T(30), milestone: true },
      F: { title: 'Họp phối hợp thầu phụ cơ điện (dời sang tuần sau)', description: null, priority: 'LOW', assignee: siteKey, start: T(2), due: T(2), hours: 2 },
    };
    if (!done('tasks')) {
      await sim.step(log, `GĐDA ${pmKey} lập ${Object.keys(defs).length} công việc 3 tuần tới (có việc con, mốc)`, async () => {
        const have = { ...(w10().tasks ?? {}) };
        for (const [k, d] of Object.entries(defs)) {
          if (have[k]) continue;
          const t = (await pm.post('/api/work/tasks', { projectId, parentTaskId: d.parent ? have[d.parent].id : null, title: `${d.title} (mô phỏng)`, description: d.description,
            priority: d.priority, assigneeUserId: U(d.assignee), wbsItemId: null, startDate: d.start, dueDate: d.due, estimatedHours: d.hours ?? null, reminderAt: null,
            requiresApproval: !!d.approval, isMilestone: !!d.milestone })).task;
          have[k] = { id: t.id, no: t.taskNo };
          await save(w => { w.tasks = { ...(w.tasks ?? {}), [k]: have[k] }; });
        }
        await mark('tasks');
      }, { required: true });
    }
    const tk = w10().tasks;
    const get = (who, k) => sim.as(who).get(`/api/work/tasks/${tk[k].id}`);
    const status = async (who, k, statusCode, note = null) => {
      const cur = await get(who, k);
      if (cur.task.statusCode === statusCode) return cur;
      return sim.as(who).post(`/api/work/tasks/${tk[k].id}/status`, { statusCode, note, rowVersion: cur.task.rowVersion });
    };

    // ------------------------------------------------------------------ 2. Thành viên
    if (!done('members')) {
      await sim.step(log, 'GĐDA thêm thành viên công việc (phối hợp, theo dõi, người duyệt)', async () => {
        const add = async (k, who, role) => {
          const cur = await pm.get(`/api/work/tasks/${tk[k].id}`);
          if (cur.members.some(m => m.userId === U(who) && m.memberRole === role)) return;
          await pm.post(`/api/work/tasks/${tk[k].id}/members`, { userId: U(who), memberRole: role });
        };
        await add('A', engKey, 'COLLABORATOR');
        await add('A', qsKey, 'WATCHER');
        await add('A', apprKey, 'APPROVER');
        await add('B', siteKey, 'COLLABORATOR');
        await add('C', 'kt1', 'WATCHER');
        await add('D', 'mh1', 'WATCHER');
        await add('D', siteKey, 'COLLABORATOR');
        await mark('members');
      });
    }

    // ------------------------------------------------------------------ 3. Checklist (người thực hiện tích)
    if (!done('checklist')) {
      await sim.step(log, 'người thực hiện lập checklist và tích mục đã xong', async () => {
        const lists = {
          A: [siteKey, ['Xác định mặt bằng tập kết vật tư', 'Phương án cẩu lắp, vận chuyển lên cao', 'Biện pháp an toàn kèm theo', 'Tiến độ chi tiết 3 tuần'], 2],
          B: [engKey, ['Giàn giáo bao che mặt ngoài', 'Lan can mép sàn', 'Lưới chống rơi', 'Biển báo khu vực nguy hiểm'], 3],
          D: [mhKey, ['Chốt số lượng với CHT', 'Lấy báo giá tối thiểu 3 NCC', 'Lập yêu cầu mua hàng'], 1],
        };
        for (const [k, [who, items, nDone]] of Object.entries(lists)) {
          const c = sim.as(who);
          let cur = await c.get(`/api/work/tasks/${tk[k].id}`);
          for (const title of items) if (!cur.checklist.some(i => i.title === title)) cur = await c.post(`/api/work/tasks/${tk[k].id}/checklist`, { title, isDone: null, rowVersion: null });
          for (const it of cur.checklist.filter(i => items.indexOf(i.title) >= 0 && items.indexOf(i.title) < nDone && !i.isDone))
            await c.put(`/api/work/tasks/${tk[k].id}/checklist/${it.id}`, { title: it.title, isDone: true, rowVersion: it.rowVersion });
        }
        await mark('checklist');
      });
    }

    // ------------------------------------------------------------------ 7. Liên kết công việc ↔ hồ sơ (prj.TaskLink)
    if (!done('links')) {
      await sim.step(log, 'GĐDA liên kết công việc với hợp đồng CĐT và vấn đề hiện trường', async () => {
        const link = async (k, entityName, entityId) => {
          const v = await pm.get(`/api/work/tasks/${tk[k].id}/links`);
          if (!v.canEdit) return; // công việc đã đóng (chạy lại sau khi hoàn thành) – máy chủ không cho liên kết
          if (v.links.some(l => l.entityName === entityName && l.entityId === entityId)) return;
          await pm.post(`/api/work/tasks/${tk[k].id}/links`, { entityName, entityId });
        };
        if (prj.mainContract?.id) { await link('A', 'ctr.Contract', prj.mainContract.id); await link('C', 'ctr.Contract', prj.mainContract.id); }
        const fi = prj.site?.fieldIssues?.[0];
        if (fi) await link('B', 'ops.FieldIssue', fi.id);
        await mark('links');
      });
    }

    // ------------------------------------------------------------------ 4. Chuyển trạng thái + tiến độ (lịch sử)
    if (!done('statuses')) {
      await sim.step(log, 'người thực hiện cập nhật trạng thái / % hoàn thành; gd duyệt hoàn thành việc cần duyệt; GĐDA hủy một việc', async () => {
        await status(siteKey, 'A', 'IN_PROGRESS', 'Bắt đầu lập biện pháp (mô phỏng)');
        await status(siteKey, 'A1', 'IN_PROGRESS');
        await status(siteKey, 'A1', 'DONE', 'Đã khảo sát xong, có ảnh hiện trạng (mô phỏng)');
        await status(engKey, 'A2', 'IN_PROGRESS');
        await status(engKey, 'A2', 'DONE', 'Đã nộp thuyết minh và bản vẽ (mô phỏng)');
        await status(siteKey, 'A', 'REVIEW', 'Trình GĐ xem xét biện pháp (mô phỏng)');
        await status(apprKey, 'A', 'DONE', 'Đồng ý biện pháp thi công (mô phỏng)');
        await status(engKey, 'B', 'IN_PROGRESS', 'Đã kiểm tra tầng 1–3 (mô phỏng)');
        const b = await get(engKey, 'B');
        if (Number(b.task.progressPercent) < 60) await sim.as(engKey).post(`/api/work/tasks/${tk.B.id}/progress`, { progressPercent: 60, rowVersion: b.task.rowVersion });
        await status(mhKey, 'D', 'IN_PROGRESS', 'Đang lấy báo giá (mô phỏng)');
        const d = await get(mhKey, 'D');
        if (Number(d.task.progressPercent) < 30) await sim.as(mhKey).post(`/api/work/tasks/${tk.D.id}/progress`, { progressPercent: 30, rowVersion: d.task.rowVersion });
        await status(pmKey, 'F', 'CANCELLED', 'Thầu phụ xin dời lịch, sẽ tạo lại tuần sau (mô phỏng)');
        await mark('statuses');
      });
    }

    // ------------------------------------------------------------------ 5. Bình luận
    if (!done('comments')) {
      await sim.step(log, 'trao đổi bình luận trên công việc (có nhắc tên)', async () => {
        const cm = async (who, k, body, mentions, rid) => {
          const cur = await sim.as(who).get(`/api/work/tasks/${tk[k].id}`);
          if (cur.comments.some(c => c.body === body)) return;
          await sim.as(who).post(`/api/work/tasks/${tk[k].id}/comments`, { body, mentionUserIds: mentions.map(U), clientRequestId: `p10-${code}-${rid}` });
        };
        await cm(siteKey, 'A', 'Đã gửi bản thảo biện pháp, nhờ anh xem phần cẩu lắp (mô phỏng).', [pmKey], 'A1');
        await cm(pmKey, 'A', 'Bổ sung phương án dự phòng khi mưa lớn, còn lại ổn (mô phỏng).', [siteKey], 'A2');
        await cm(apprKey, 'A', 'Đã duyệt. Triển khai theo biện pháp này (mô phỏng).', [], 'A3');
        await cm(engKey, 'B', 'Tầng 3 thiếu 2 đoạn lan can mép sàn, đã yêu cầu tổ đội bổ sung trong ngày (mô phỏng).', [siteKey], 'B1');
        await cm(siteKey, 'B', 'Đã bổ sung xong, kiểm tra lại giúp (mô phỏng).', [engKey], 'B2');
        await cm(qsKey, 'C', 'Chờ biên bản nghiệm thu nội bộ đợt này để chốt khối lượng (mô phỏng).', ['kt1'], 'C1');
        await cm(mhKey, 'D', 'Giá thép tuần này tăng nhẹ, đề xuất chốt sớm (mô phỏng).', ['mh1'], 'D1');
        await mark('comments');
      });
    }

    // ------------------------------------------------------------------ 6. Phụ thuộc Gantt giữa công việc mới
    if (!done('gantt')) {
      await sim.step(log, 'GĐDA nối phụ thuộc Gantt A→C, C→mốc E, D→mốc E (FS)', async () => {
        const g = await pm.get(`/api/work/gantt?projectId=${projectId}`);
        const deps = g.dependencies ?? g.links ?? [];
        const has = (a, b) => deps.some(d => d.predecessorTaskId === tk[a].id && d.successorTaskId === tk[b].id);
        for (const [a, b] of [['A', 'C'], ['C', 'E'], ['D', 'E']]) {
          if (has(a, b)) continue;
          const r = await pm.raw('POST', '/api/work/gantt/dependencies', { projectId, predecessorTaskId: tk[a].id, successorTaskId: tk[b].id, dependencyType: 'FS', lagDays: 0 });
          if (r.status >= 300 && r.json?.error?.code !== 'DUPLICATE') throw new sim.SimError(r.status, r.json?.error?.code, r.json?.error?.message, 'POST', '/api/work/gantt/dependencies');
        }
        await mark('gantt');
      });
    }

    // ------------------------------------------------------------------ 8. Áp dụng mẫu công việc vào dự án
    if (!done('templateApply') && co.templates?.ACCEPT) {
      await sim.step(log, 'GĐDA áp dụng mẫu "Nghiệm thu công việc xây dựng" vào dự án', async () => {
        const r = await pm.post(`/api/work/templates/${co.templates.ACCEPT}/apply`, { projectId, startDate: T(10), assigneeUserId: U(siteKey) });
        await save(w => { w.templateApply = { created: r.createdCount, taskNos: r.taskNos }; });
        await mark('templateApply');
      });
    }

    // ------------------------------------------------------------------ 9. Công việc lặp lại (quy tắc + lần tạo)
    if (!done('recurrences') && co.templates?.SAFETY && co.templates?.REPORT) {
      await sim.step(log, 'GĐDA lập công việc lặp: kiểm tra ATLĐ hằng tuần, báo cáo tiến độ hằng tháng; chạy "Tạo ngay"', async () => {
        const list = await pm.get(`/api/work/recurrences?projectId=${projectId}`);
        const rules = [
          { templateId: co.templates.SAFETY, ruleName: 'Kiểm tra ATLĐ thứ Hai hằng tuần (mô phỏng)', assigneeUserId: U(engKey), frequency: 'WEEKLY', intervalCount: 1, weekDays: 1,
            monthDay: null, startDate: T(0), endDate: T(180), maxOccurrences: null, leadDays: 7, holidayPolicy: 'SHIFT' },
          { templateId: co.templates.REPORT, ruleName: 'Báo cáo tiến độ ngày 25 hằng tháng (mô phỏng)', assigneeUserId: U(siteKey), frequency: 'MONTHLY', intervalCount: 1, weekDays: null,
            monthDay: 25, startDate: T(0), endDate: null, maxOccurrences: 12, leadDays: 10, holidayPolicy: 'SHIFT' },
        ];
        const ids = [];
        let created = 0;
        for (const r of rules) {
          const ex = list.find(x => x.ruleName === r.ruleName);
          const rule = ex ?? (await pm.post('/api/work/recurrences', { projectId, ...r })).rule;
          ids.push(rule.id);
          created += (await pm.post(`/api/work/recurrences/${rule.id}/run`, {})).createdCount;
        }
        await save(w => { w.recurrences = ids; w.recurrenceTasks = created; });
        await mark('recurrences');
      });
    }

    // ------------------------------------------------------------------ 10. Lưu một công việc thành mẫu (một lần, cấp công ty)
    if (code === st.projectPlan[0].code && !sim.state().work10?.fromTaskTemplateId) {
      await sim.step(log, 'admin lưu công việc "Lập biện pháp thi công" (kèm việc con) thành mẫu', async () => {
        const name = 'Lập biện pháp thi công (lưu từ công việc, mô phỏng)';
        const ex = (await sim.as('admin').get('/api/work/templates?includeInactive=true')).find(t => t.templateName === name);
        const t = ex ?? (await sim.as('admin').post(`/api/work/templates/from-task/${tk.A.id}`, { templateName: name, description: 'Mẫu lưu từ công việc thực tế (mô phỏng)', includeSubtasks: true })).template;
        await saveCo(c => { c.fromTaskTemplateId = t.id; });
      });
    }

    // ------------------------------------------------------------------ 11. Mốc hợp đồng (prj.Milestone)
    if (!done('milestones') && prj.mainContract?.id) {
      await sim.step(log, 'GĐDA lập mốc hợp đồng (nghiệm thu, thanh toán, bàn giao) và ghi nhận mốc đã đạt', async () => {
        const accDate = prj.thicong?.done?.['1']?.acceptance?.date;
        const proj = await pm.get(`/api/projects/${projectId}`);
        const ids = [...(w10().milestones ?? [])];
        const defsM = [
          accDate ? { milestoneName: 'Nghiệm thu khối lượng đợt 1 với chủ đầu tư', milestoneType: 'ACCEPTANCE', plannedDate: accDate, achieved: accDate } : null,
          { milestoneName: 'Thanh toán đợt kế tiếp theo hợp đồng', milestoneType: 'PAYMENT', plannedDate: T(25) },
          { milestoneName: 'Hoàn thành phần thô công trình', milestoneType: 'OTHER', plannedDate: T(150) },
          { milestoneName: 'Bàn giao đưa công trình vào sử dụng', milestoneType: 'HANDOVER', plannedDate: String(proj.plannedEndDate ?? T(400)).slice(0, 10) },
        ].filter(Boolean);
        for (const [i, m] of defsM.entries()) {
          if (ids[i]) continue;
          const r = await pm.post(`/api/contracts/${prj.mainContract.id}/milestones`, { milestoneName: `${m.milestoneName} (mô phỏng)`, milestoneType: m.milestoneType,
            plannedDate: m.plannedDate, clauseId: null, note: '(mô phỏng)' });
          ids[i] = r.id;
          await save(w => { w.milestones = [...ids]; });
          if (m.achieved) await pm.post(`/api/contract-milestones/${r.id}/status`, { status: 'ACHIEVED', actualDate: m.achieved, note: 'Đã có biên bản nghiệm thu (mô phỏng)', rowVersion: r.rowVersion });
        }
        await mark('milestones');
      });
    }

    // ------------------------------------------------------------------ 12. Phụ thuộc WBS (prj.WbsDependency)
    if (!done('wbsDeps')) {
      await sim.step(log, 'GĐDA lập quan hệ phụ thuộc giữa các hạng mục WBS (đường găng)', async () => {
        const wbs = (await pm.get(`/api/projects/${projectId}/wbs`)).items.filter(i => i.status !== 'INACTIVE');
        const top = wbs.filter(i => !i.parentId).sort((a, b) => a.wbsCode.localeCompare(b.wbsCode, 'vi', { numeric: true }));
        const existing = await pm.get(`/api/projects/${projectId}/wbs-dependencies`);
        const pairs = [];
        for (let i = 1; i < Math.min(top.length, 8); i++) pairs.push([top[i - 1], top[i], 'SS', 20]);
        // trong một nhóm có hạng mục con: nối tuần tự FS
        const grp = top.find(t => wbs.filter(x => x.parentId === t.id).length >= 2);
        if (grp) { const ch = wbs.filter(x => x.parentId === grp.id).sort((a, b) => a.wbsCode.localeCompare(b.wbsCode, 'vi', { numeric: true })); for (let i = 1; i < Math.min(ch.length, 4); i++) pairs.push([ch[i - 1], ch[i], 'FS', 0]); }
        let n = 0;
        for (const [a, b, type, lag] of pairs) {
          if (existing.some(d => d.predecessorId === a.id && d.successorId === b.id)) continue;
          await pm.post(`/api/projects/${projectId}/wbs-dependencies`, { predecessorId: a.id, successorId: b.id, dependencyType: type, lagDays: lag });
          n++;
        }
        await save(w => { w.wbsDeps = n + existing.length; });
        await mark('wbsDeps');
      });
    }

    // ------------------------------------------------------------------ 13. Baseline tiến độ (đóng băng cả WBS và công việc → prj.TaskBaselineItem)
    if (!w10().baselineId) {
      await sim.step(log, 'GĐDA chốt baseline tiến độ công việc tháng 12/2026', async () => {
        const b = await pm.post(`/api/projects/${projectId}/wbs/baselines`, { baselineName: 'Baseline tiến độ công việc 12/2026', note: 'Chốt sau khi lập kế hoạch 3 tuần (mô phỏng)' });
        await save(w => { w.baselineId = b.id; });
        const g = await pm.get(`/api/work/gantt?projectId=${projectId}&baselineId=${b.id}`);
        log.ok(`Gantt so với baseline: ${(g.tasks ?? []).length} dòng`);
      });
    }
    if (w10().baselineId && !done('baselineApproved')) {
      await sim.step(log, 'GĐDA trình duyệt baseline tiến độ, đi hết quy trình duyệt', async () => {
        const id = w10().baselineId;
        let b = (await pm.get(`/api/projects/${projectId}/wbs/baselines`)).find(x => x.id === id);
        if (b.status === 'DRAFT') b = await pm.post(`/api/projects/${projectId}/wbs/baselines/${id}/submit`);
        if (b.status === 'PENDING' && b.workflowInstanceId) await sim.approveAll(b.workflowInstanceId);
        b = (await pm.get(`/api/projects/${projectId}/wbs/baselines`)).find(x => x.id === id);
        if (b.status !== 'APPROVED') throw new Error(`baseline ${id} trạng thái ${b.status}`);
        await mark('baselineApproved');
      });
    }
  },
};
