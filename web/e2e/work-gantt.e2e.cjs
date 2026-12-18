/*
 * Work Management Phase 2 (Gantt) end-to-end flow against a running stack (API + web):
 *   BASE_URL=http://localhost:5173 ADMIN_USER=admin ADMIN_PASS=... node e2e/work-gantt.e2e.cjs
 * Admin (desktop) opens /work-management?view=gantt for a project with three tasks, links A → B (FS) through the dialog – the preview shows
 * B pushed forward and nothing is saved until "Xác nhận và lưu" – then drags A's bar three days later with the mouse (preview: B cascades),
 * moves the milestone with the keyboard alternative ("Sửa ngày"), meets a 409 when somebody else changed a task between preview and
 * confirm, saves a plan version and compares against it, changes zoom levels and removes the link. A site engineer (phone) sees the plan
 * read-only. Desktop + mobile screenshots; fails on console errors, unexpected 4xx/5xx or mobile overflow.
 */
const { chromium, devices } = require('playwright');
const fs = require('fs');
const path = require('path');

const BASE = process.env.BASE_URL || 'http://localhost:5173';
const TENANT = process.env.TENANT || 'DEMO';
const ADMIN = process.env.ADMIN_USER || 'admin';
const ADMIN_PASS = process.env.ADMIN_PASS || 'Admin@123456';
const OUT = process.env.SHOTS || path.join(__dirname, 'screenshots');
const run = Date.now().toString().slice(-6);
const NEW_PASS = 'Wm#Gantt2026x';
fs.mkdirSync(OUT, { recursive: true });

const problems = [];
function watch(page, tag, allow = []) {
  page.on('console', m => {
    if (m.type() !== 'error' || allow.some(a => m.text().includes(a))) return;
    if (/status of 4\d\d/.test(m.text())) return;
    problems.push(`[${tag}] console: ${m.text()}`);
  });
  page.on('response', r => {
    if (r.status() === 401 && r.url().endsWith('/api/auth/refresh') && new URL(page.url()).pathname === '/login') return;
    if (r.status() >= 400 && r.status() < 500 && r.url().includes('/api/') && !allow.some(a => String(r.status()) === a))
      problems.push(`[${tag}] unexpected ${r.status()} ${r.request().method()} ${r.url()}`);
    if (r.status() >= 500) problems.push(`[${tag}] ${r.status()} ${r.url()}`);
  });
  page.on('pageerror', e => problems.push(`[${tag}] pageerror: ${e.message}`));
}
const step = s => console.log(`✔ ${s}`);
const shot = (p, name, full = false) => p.screenshot({ path: `${OUT}/${name}.png`, fullPage: full });
const assert = (c, msg) => { if (!c) throw new Error(`ASSERT: ${msg}`); };
const sleep = ms => new Promise(r => setTimeout(r, ms));

async function login(page, user, pass) {
  await page.context().clearCookies();
  await page.goto(`${BASE}/login`);
  await page.getByLabel('Tên đăng nhập').fill(user);
  await page.getByLabel(/^Mật khẩu\*?$/).fill(pass);
  await page.getByRole('button', { name: 'Đăng nhập' }).click();
  await page.getByRole('heading', { name: 'Bảng điều khiển' }).locator('visible=true').first().waitFor();
}
async function toastText(page, text) { await page.getByRole('status').filter({ hasText: text }).first().waitFor({ timeout: 15000 }); }
async function call(token, method, url, body, tries = 0) {
  const r = await fetch(BASE + url, { method, headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${token}` }, body: body ? JSON.stringify(body) : undefined });
  if (r.status === 429 && tries < 3) { await sleep(Number(r.headers.get('retry-after') || 30) * 1000); return call(token, method, url, body, tries + 1); }
  return { status: r.status, json: await r.json().catch(() => null) };
}
async function api(token, method, url, body) {
  const { status, json } = await call(token, method, url, body);
  if (status >= 300) throw new Error(`${method} ${url} → ${status} ${JSON.stringify(json?.error)}`);
  return json.data;
}
const loginApi = async (user, pass) => (await api('', 'POST', '/api/auth/login', { tenantCode: TENANT, userName: user, password: pass })).accessToken;
async function user(token, name, fullName, roleCode, projectId, roles, companies) {
  const u = await api(token, 'POST', '/api/admin/users', { userName: name, fullName, email: `${name}@example.vn`, phone: null, password: 'Temp#Pass12345', userType: 'INTERNAL', partnerId: null, departmentId: null, hrOnlineEmployeeRef: null, companyIds: companies });
  await api(token, 'POST', `/api/admin/users/${u.id}/roles`, { roleId: roles.find(r => r.roleCode === roleCode).id, scopeType: projectId ? 'PROJECT' : 'TENANT', companyId: null, branchId: null, departmentId: null, projectId: projectId ?? null, validFrom: null, validTo: null });
  const t = await loginApi(name, 'Temp#Pass12345');
  await api(t, 'POST', '/api/auth/change-password', { currentPassword: 'Temp#Pass12345', newPassword: NEW_PASS });
  return { id: u.id, token: await loginApi(name, NEW_PASS) };
}
async function approve(dirToken, instanceId) {
  const tasks = await api(dirToken, 'GET', '/api/workflow/tasks?pageSize=200');
  const t = tasks.items.find(x => x.instanceId === instanceId);
  assert(t, `director has a task for instance ${instanceId}`);
  await api(dirToken, 'POST', `/api/workflow/tasks/${t.taskId}/act`, { action: 'APPROVE', comment: 'Đồng ý (E2E)' });
}
async function noOverflow(p, where) {
  const overflow = (await p.evaluate(() => document.documentElement.scrollWidth)) - p.viewportSize().width;
  assert(overflow <= 1, `${where}: no horizontal overflow on mobile (got ${overflow}px)`);
}
async function pick(scope, label, text) {
  const box = scope.getByRole('combobox', { name: label, exact: true });
  await box.click();
  await box.fill(text);
  await scope.page().getByRole('option', { name: new RegExp(text) }).first().click();
}

const newTask = (projectId, title, startDate, dueDate, o = {}) => ({
  projectId, parentTaskId: null, title, description: null, priority: 'MEDIUM', assigneeUserId: null, wbsItemId: null, startDate, dueDate,
  estimatedHours: null, reminderAt: null, requiresApproval: false, isMilestone: false, ...o,
});
const bar = (p, taskId) => p.locator(`svg[role=img] [data-bar="${taskId}"]`);

(async () => {
  const browser = await chromium.launch();
  const ctxs = [];
  try {
    // ---- setup through the API (flows covered by earlier E2E) ------------------------------------------------------------------
    const token = await loginApi(ADMIN, ADMIN_PASS);
    const me = await api(token, 'GET', '/api/auth/me');
    const roles = await api(token, 'GET', '/api/admin/roles');
    const companies = me.companies.map(c => c.id);
    const dir = (await user(token, `gdgt${run}`, 'Giám đốc Gantt E2E', 'DIRECTOR', null, roles, companies)).token;
    const investor = await api(token, 'POST', '/api/partners', { partnerName: `CĐT Gantt E2E ${run}`, partnerType: 'ORGANIZATION', isInvestor: true, isCustomer: true, status: 'ACTIVE', email: `cdtgt${run}@example.vn` });
    let project = await api(token, 'POST', '/api/projects', { projectName: `Gantt E2E ${run}`, investorPartnerId: investor.id, contractValue: 1e9, budgetAmount: 8e8, currencyCode: 'VND', startDate: '2026-12-01', plannedEndDate: '2027-12-31', projectManagerUserId: me.userId });
    await approve(dir, await api(token, 'POST', `/api/projects/${project.id}/submit-activation`));
    project = await api(token, 'GET', `/api/projects/${project.id}`);
    assert(project.status === 'ACTIVE', 'project active');
    const engName = `ksgt${run}`;
    const eng = await user(token, engName, `Kỹ sư Gantt ${run}`, 'SITE_ENGINEER', project.id, roles, companies);
    const A = (await api(token, 'POST', '/api/work/tasks', newTask(project.id, 'Đào đất hố móng', '2027-01-04', '2027-01-08', { assigneeUserId: eng.id }))).task;
    const B = (await api(token, 'POST', '/api/work/tasks', newTask(project.id, 'Đổ bê tông lót', '2027-01-06', '2027-01-08', { assigneeUserId: eng.id }))).task;
    const M = (await api(token, 'POST', '/api/work/tasks', newTask(project.id, 'Nghiệm thu móng', null, '2027-01-20', { isMilestone: true }))).task;
    assert(M.isMilestone && M.startDate === '2027-01-20', 'milestone stored as one day');
    step(`setup: active project ${project.projectCode}, tasks ${A.taskNo}, ${B.taskNo}, milestone ${M.taskNo}`);

    // ---- 1. Link A → B through the dialog: preview first, nothing saved until confirmed ----------------------------------------
    const dctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, locale: 'vi-VN' });
    ctxs.push(dctx);
    const a = await dctx.newPage();
    watch(a, 'admin', ['409']);
    await login(a, ADMIN, ADMIN_PASS);
    await a.goto(`${BASE}/work-management?view=gantt&project=${project.id}`);
    await a.getByRole('img', { name: /Biểu đồ Gantt/ }).waitFor();
    await a.getByRole('button', { name: 'Thêm phụ thuộc' }).click();
    let d = a.getByRole('dialog', { name: 'Thêm phụ thuộc' });
    await d.getByLabel('Công việc trước').selectOption(String(A.id));
    await d.getByLabel('Công việc sau').selectOption(String(B.id));
    await d.getByLabel('Loại phụ thuộc').selectOption('FS');
    await d.getByRole('button', { name: 'Xem trước' }).click();
    d = a.getByRole('dialog', { name: 'Xác nhận thêm phụ thuộc' });
    await d.getByText('Tự dời theo phụ thuộc').waitFor();
    await d.getByText('09/01/2027 – 11/01/2027').waitFor();
    let g = await api(token, 'GET', `/api/work/gantt?projectId=${project.id}`);
    assert(g.dependencies.length === 0 && g.tasks.find(t => t.id === B.id).startDate === '2027-01-06', 'preview saved nothing');
    await shot(a, 'wg-01-link-preview-desktop');
    await d.getByRole('button', { name: 'Xác nhận và lưu' }).click();
    await toastText(a, 'Đã thêm phụ thuộc');
    await a.getByRole('table', { name: 'Danh sách phụ thuộc' }).getByText('Thỏa').waitFor();
    g = await api(token, 'GET', `/api/work/gantt?projectId=${project.id}`);
    assert(g.dependencies.length === 1 && g.tasks.find(t => t.id === B.id).startDate === '2027-01-09', 'link + shift saved together');
    step('link A → B (FS): preview showed B pushed to 09/01, saved only after confirmation');

    // ---- 2. Drag A's bar three days later with the mouse -----------------------------------------------------------------------
    const box = await bar(a, A.id).boundingBox();
    assert(box, 'A has a bar');
    await a.mouse.move(box.x + box.width / 2, box.y + box.height / 2);
    await a.mouse.down();
    for (let i = 1; i <= 6; i++) await a.mouse.move(box.x + box.width / 2 + i * 7, box.y + box.height / 2);
    await a.mouse.up();
    d = a.getByRole('dialog', { name: 'Xác nhận đổi lịch' });
    await d.getByText('07/01/2027 – 11/01/2027').waitFor();
    await d.getByText('12/01/2027 – 14/01/2027').waitFor();
    await d.getByText('Tự dời theo phụ thuộc').waitFor();
    await shot(a, 'wg-02-drag-preview-desktop');
    await d.getByRole('button', { name: 'Xác nhận và lưu' }).click();
    await toastText(a, 'Đã đổi lịch 2 công việc');
    g = await api(token, 'GET', `/api/work/gantt?projectId=${project.id}`);
    assert(g.tasks.find(t => t.id === A.id).startDate === '2027-01-07' && g.tasks.find(t => t.id === B.id).dueDate === '2027-01-14', 'drag saved A and the cascaded B');
    step('dragged A by 3 days: preview cascaded B, both saved after confirmation');

    // ---- 3. Keyboard alternative on the milestone ------------------------------------------------------------------------------
    const editM = a.getByRole('button', { name: `Sửa ngày ${M.taskNo} Nghiệm thu móng` });
    await editM.focus();
    await a.keyboard.press('Enter');
    d = a.getByRole('dialog', { name: new RegExp(`Sửa ngày ${M.taskNo}`) });
    await d.getByLabel('Ngày mốc').fill('2027-01-22');
    await d.getByRole('button', { name: 'Xem trước' }).click();
    d = a.getByRole('dialog', { name: 'Xác nhận đổi lịch' });
    await d.getByText('22/01/2027 – 22/01/2027').waitFor();
    await d.getByRole('button', { name: 'Xác nhận và lưu' }).click();
    await toastText(a, 'Đã đổi lịch 1 công việc');
    step('milestone moved to 22/01 with the "Sửa ngày" dialog (keyboard)');

    // ---- 4. Somebody else changes B between preview and confirm → 409, nothing overwritten -------------------------------------
    await a.getByRole('button', { name: `Sửa ngày ${B.taskNo} Đổ bê tông lót` }).click();
    d = a.getByRole('dialog', { name: new RegExp(`Sửa ngày ${B.taskNo}`) });
    await d.getByLabel('Hạn hoàn thành').fill('2027-01-15');
    await d.getByRole('button', { name: 'Xem trước' }).click();
    d = a.getByRole('dialog', { name: 'Xác nhận đổi lịch' });
    await d.getByText('12/01/2027 – 15/01/2027').waitFor();
    g = await api(token, 'GET', `/api/work/gantt?projectId=${project.id}`);
    const b0 = g.tasks.find(t => t.id === B.id);
    await api(token, 'POST', '/api/work/gantt/apply', { projectId: project.id, changes: [{ taskId: B.id, startDate: '2027-01-13', dueDate: '2027-01-15', rowVersion: b0.rowVersion }] });
    await d.getByRole('button', { name: 'Xác nhận và lưu' }).click();
    await d.getByText(/vừa được người khác cập nhật/).waitFor();
    await d.getByRole('button', { name: 'Hủy' }).click();
    g = await api(token, 'GET', `/api/work/gantt?projectId=${project.id}`);
    assert(g.tasks.find(t => t.id === B.id).startDate === '2027-01-13', 'the other change was kept');
    step('stale confirm answered 409 in the dialog; the other user\'s change was kept');

    // ---- 5. Plan version, compare, zoom levels ---------------------------------------------------------------------------------
    await a.keyboard.press('Escape').catch(() => {});
    await a.getByRole('button', { name: 'Lưu phiên bản kế hoạch' }).click();
    d = a.getByRole('dialog', { name: 'Lưu phiên bản kế hoạch' });
    await d.getByLabel('Tên phiên bản').fill(`Kế hoạch tuần 1 ${run}`);
    await d.getByRole('button', { name: 'Lưu phiên bản' }).click();
    await toastText(a, 'Đã lưu phiên bản kế hoạch');
    const g0 = await api(token, 'GET', `/api/work/gantt?projectId=${project.id}`);
    const a0 = g0.tasks.find(t => t.id === A.id);
    await api(token, 'POST', '/api/work/gantt/apply', { projectId: project.id, changes: [{ taskId: A.id, startDate: '2027-01-05', dueDate: '2027-01-09', rowVersion: a0.rowVersion }] });
    await a.reload();
    await a.getByRole('img', { name: /Biểu đồ Gantt/ }).waitFor();
    const compare = a.getByLabel('So sánh với phiên bản kế hoạch');
    await compare.selectOption({ label: new RegExp(`Kế hoạch tuần 1 ${run}`) }).catch(async () => {
      const v = await compare.locator('option', { hasText: `Kế hoạch tuần 1 ${run}` }).getAttribute('value');
      await compare.selectOption(v);
    });
    await a.locator('svg[role=img] title', { hasText: 'Phiên bản đã lưu: 07/01/2027 – 11/01/2027' }).first().waitFor({ state: 'attached' });
    await shot(a, 'wg-03-baseline-desktop', true);
    for (const z of ['Ngày', 'Tháng', 'Quý', 'Năm', 'Tuần']) {
      await a.getByLabel('Thang thời gian').selectOption({ label: z });
      await a.getByRole('img', { name: /Biểu đồ Gantt/ }).waitFor();
    }
    step('plan version saved; comparing shows the saved dates under the moved bar; zoom Day → Year renders');

    // ---- 6. Remove the link ------------------------------------------------------------------------------------------------------
    await a.getByRole('button', { name: new RegExp(`Xóa phụ thuộc ${A.taskNo}`) }).click();
    await toastText(a, 'Đã xóa phụ thuộc');
    await a.getByText('Chưa có phụ thuộc giữa các công việc.').waitFor();
    step('link removed');

    // ---- 7. Site engineer on a phone: read-only -------------------------------------------------------------------------------
    const mctx = await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' });
    ctxs.push(mctx);
    const m = await mctx.newPage();
    watch(m, 'engineer');
    await login(m, engName, NEW_PASS);
    await m.goto(`${BASE}/work-management?view=gantt&project=${project.id}`);
    await m.getByRole('img', { name: /Biểu đồ Gantt/ }).waitFor();
    await m.getByText(A.taskNo).first().waitFor();
    assert(await m.getByRole('button', { name: /Sửa ngày/ }).count() === 0, 'engineer has no edit buttons');
    assert(await m.getByRole('button', { name: 'Thêm phụ thuộc' }).count() === 0, 'engineer cannot add links');
    const denied = await call(eng.token, 'POST', '/api/work/gantt/preview', { projectId: project.id, changes: [] });
    assert(denied.status === 403, `engineer preview → 403 (got ${denied.status})`);
    await noOverflow(m, 'gantt');
    await shot(m, 'wg-04-gantt-mobile', true);
    step('site engineer sees the Gantt read-only on a phone (no overflow); preview API → 403');

    if (problems.length) throw new Error(`Problems:\n${problems.join('\n')}`);
    console.log('\nE2E work-gantt: PASSED');
  } catch (e) {
    console.error(`\nE2E work-gantt: FAILED\n${e.stack || e}`);
    if (problems.length) console.error(problems.join('\n'));
    process.exitCode = 1;
  } finally {
    for (const c of ctxs) await c.close().catch(() => {});
    await browser.close();
  }
})();
