/*
 * Work Management Phase 1 end-to-end flow against a running stack (API + web):
 *   BASE_URL=http://localhost:5173 ADMIN_USER=admin ADMIN_PASS=... node e2e/work-management.e2e.cjs
 * Admin (desktop) creates a task through the "Thêm công việc" dialog on /work-management, assigns it to a site engineer and marks it as
 * needing approval. The engineer (phone) finds it in "Việc của tôi", moves it on the project Kanban with the keyboard alternative to
 * dragging, ticks a checklist item and comments. The engineer cannot close it (four-eyes: the API answers 403 and the Kanban offers no
 * DONE target); the admin, who is not the assignee, closes it. The workflow settings tab and the project "Công việc" tab load.
 * Desktop + mobile screenshots; fails on console errors, unexpected 4xx/5xx or mobile overflow.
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
const NEW_PASS = 'Wm#Task2026x';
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

(async () => {
  const browser = await chromium.launch();
  const ctxs = [];
  try {
    // ---- setup through the API (flows covered by earlier E2E) ------------------------------------------------------------------
    const token = await loginApi(ADMIN, ADMIN_PASS);
    const me = await api(token, 'GET', '/api/auth/me');
    const roles = await api(token, 'GET', '/api/admin/roles');
    const companies = me.companies.map(c => c.id);
    const dir = (await user(token, `gdwm${run}`, 'Giám đốc WM E2E', 'DIRECTOR', null, roles, companies)).token;
    const investor = await api(token, 'POST', '/api/partners', { partnerName: `CĐT WM E2E ${run}`, partnerType: 'ORGANIZATION', isInvestor: true, isCustomer: true, status: 'ACTIVE', email: `cdtwm${run}@example.vn` });
    let project = await api(token, 'POST', '/api/projects', { projectName: `Công việc E2E ${run}`, investorPartnerId: investor.id, contractValue: 1e9, budgetAmount: 8e8, currencyCode: 'VND', startDate: '2026-12-01', plannedEndDate: '2027-12-31', projectManagerUserId: me.userId });
    await approve(dir, await api(token, 'POST', `/api/projects/${project.id}/submit-activation`));
    project = await api(token, 'GET', `/api/projects/${project.id}`);
    assert(project.status === 'ACTIVE', 'project active');
    const engName = `kswm${run}`, engFull = `Kỹ sư WM ${run}`;
    const eng = await user(token, engName, engFull, 'SITE_ENGINEER', project.id, roles, companies);
    step(`setup: active project ${project.projectCode}, site engineer ${engName} on the project`);

    // ---- 1. Admin creates the task through the dialog ---------------------------------------------------------------------------
    const dctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, locale: 'vi-VN' });
    ctxs.push(dctx);
    const a = await dctx.newPage();
    watch(a, 'admin');
    await login(a, ADMIN, ADMIN_PASS);
    await a.goto(`${BASE}/work-management?view=list`);
    await a.getByRole('heading', { name: 'Quản lý công việc' }).waitFor();
    await a.getByRole('button', { name: 'Thêm công việc' }).click();
    let d = a.getByRole('dialog');
    // a task without a title is refused with a field error, not a crash
    await d.getByRole('button', { name: 'Tạo công việc' }).click();
    await d.getByText('Vui lòng chọn dự án.').waitFor();
    await d.getByText('Vui lòng nhập tên công việc.').waitFor();
    await pick(d, 'Dự án', project.projectCode);
    const title = `Lắp dựng cốp pha sàn tầng 2 – ${run}`;
    await d.getByLabel('Tên công việc').fill(title);
    await d.getByLabel('Mô tả').fill('Kiểm tra tim cốt, cây chống trước khi đổ bê tông.');
    await pick(d, 'Người thực hiện', engFull);
    await d.getByLabel('Mức ưu tiên').selectOption('HIGH');
    await d.getByLabel('Hạn hoàn thành').fill('2027-01-15');
    await d.getByLabel('Cần người duyệt xác nhận hoàn thành (người thực hiện không tự duyệt)').check();
    await d.getByRole('button', { name: 'Tạo công việc' }).click();
    await toastText(a, 'Đã tạo công việc');
    d = a.getByRole('dialog');
    await d.getByText(title).first().waitFor();
    const taskId = Number(new URL(a.url()).searchParams.get('task'));
    assert(taskId > 0, 'detail opened via ?task=');
    let task = await api(token, 'GET', `/api/work/tasks/${taskId}`);
    assert(task.task.assigneeUserId === eng.id && task.task.requiresApproval && task.task.statusCode === 'TODO', 'task saved with assignee, approval flag, TODO');
    const no = task.task.taskNo;
    await shot(a, 'wm-01-detail-desktop');
    await d.getByRole('button', { name: 'Đóng' }).first().click();
    step(`admin created ${no} through the dialog (assignee, priority, due date, approval required)`);

    // ---- 2. Engineer on a phone: My Work → Kanban → checklist → comment ---------------------------------------------------------
    const mctx = await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' });
    ctxs.push(mctx);
    const m = await mctx.newPage();
    watch(m, 'engineer');
    await login(m, engName, NEW_PASS);
    await m.goto(`${BASE}/work-management`);
    await m.getByRole('heading', { name: 'Quản lý công việc' }).waitFor();
    assert(await m.getByRole('button', { name: 'Thêm công việc' }).count() === 0, 'engineer (view only) has no create button');
    assert(await m.getByRole('tab', { name: 'Quy trình' }).count() === 0, 'engineer has no workflow settings tab');
    await m.getByText(title).first().waitFor();
    await noOverflow(m, 'my work');
    await shot(m, 'wm-02-mywork-mobile', true);

    await m.goto(`${BASE}/work-management?view=board&project=${project.id}`);
    const board = m.getByRole('region', { name: 'Bảng Kanban công việc theo trạng thái' });
    await board.waitFor();
    const move = board.getByLabel(`Chuyển trạng thái ${no}`);
    const targets = await move.locator('option').evaluateAll(os => os.map(o => o.value).filter(Boolean));
    assert(!targets.includes('DONE') && !targets.includes('CANCELLED'), `assignee of an approval task cannot pick DONE/CANCELLED on the board (got ${targets})`);
    await move.selectOption('IN_PROGRESS');
    await board.getByRole('region', { name: 'Đang làm' }).getByText(title).waitFor();
    task = await api(token, 'GET', `/api/work/tasks/${taskId}`);
    assert(task.task.statusCode === 'IN_PROGRESS', 'status persisted');
    await shot(m, 'wm-03-board-mobile', true);
    step('engineer (phone) sees the task in My Work and moves it to "Đang làm" on the Kanban without dragging');

    await m.goto(`${BASE}/work-management?task=${taskId}`);
    d = m.getByRole('dialog');
    await d.getByText(title).first().waitFor();
    await d.getByRole('tab', { name: /^Kiểm tra/ }).click();
    await d.getByLabel('Mục kiểm tra mới').fill('Đã nghiệm thu cây chống');
    await d.getByRole('button', { name: 'Thêm' }).click();
    await d.getByRole('checkbox', { name: 'Đã nghiệm thu cây chống' }).click();
    await d.getByText('1/1 mục đã xong').waitFor();
    await d.getByRole('tab', { name: /^Bình luận/ }).click();
    await d.getByRole('textbox', { name: 'Bình luận' }).fill('Đã chống xong khu A, chờ kiểm tra.');
    await d.getByRole('button', { name: 'Gửi' }).click();
    await d.getByText('Đã chống xong khu A, chờ kiểm tra.').waitFor();
    await noOverflow(m, 'task detail');
    await shot(m, 'wm-04-detail-mobile');
    step('engineer ticks a checklist item and comments from the phone');

    // four-eyes: the assignee cannot close an approval task, even by calling the API directly
    task = await api(eng.token, 'GET', `/api/work/tasks/${taskId}`);
    const self = await call(eng.token, 'POST', `/api/work/tasks/${taskId}/status`, { statusCode: 'DONE', note: null, rowVersion: task.task.rowVersion });
    assert(self.status === 403, `assignee closing their own approval task → 403 (got ${self.status})`);
    // a stale row version is refused
    const stale = await call(eng.token, 'POST', `/api/work/tasks/${taskId}/status`, { statusCode: 'REVIEW', note: null, rowVersion: 'AAAAAAAAAAA=' });
    assert(stale.status === 409, `stale rowVersion → 409 (got ${stale.status})`);
    step('API refuses: assignee self-approval (403) and a stale row version (409)');

    // ---- 3. Admin closes it, checks workflow settings and the project tab -------------------------------------------------------
    await a.goto(`${BASE}/work-management?task=${taskId}`);
    d = a.getByRole('dialog');
    await d.getByText(title).first().waitFor();
    await d.getByRole('combobox', { name: 'Chuyển trạng thái' }).selectOption('DONE');
    await d.getByRole('textbox', { name: 'Ghi chú' }).fill('Đã kiểm tra hiện trường, đạt.');
    await d.getByRole('button', { name: 'Chuyển', exact: true }).click();
    await toastText(a, 'Đã chuyển trạng thái');
    task = await api(token, 'GET', `/api/work/tasks/${taskId}`);
    assert(task.task.statusCode === 'DONE' && task.task.progressPercent === 100, 'task closed by a second person, progress 100%');
    await d.getByRole('tab', { name: /^Lịch sử/ }).click();
    await d.getByText('Đã kiểm tra hiện trường, đạt.').waitFor();
    await shot(a, 'wm-05-history-desktop');
    await d.getByRole('button', { name: 'Đóng' }).first().click();
    step('admin (not the assignee) closes the task; the history shows the note');

    await a.goto(`${BASE}/work-management?view=settings`);
    await a.getByRole('button', { name: 'Lưu quy trình' }).waitFor();
    await a.getByLabel('Giới hạn WIP dòng 2').waitFor();
    await shot(a, 'wm-06-workflow-desktop', true);
    await a.goto(`${BASE}/projects/${project.id}?tab=tasks`);
    await a.getByText(title).first().waitFor();
    await shot(a, 'wm-07-project-tab-desktop', true);
    step('workflow settings and the project "Công việc" tab load');

    const notes = await api(eng.token, 'GET', '/api/notifications?pageSize=50').catch(() => null);
    if (notes) {
      const items = notes.items ?? notes;
      assert(items.some(n => (n.title ?? '').includes(no) || (n.body ?? '').includes(no) || n.entityId === taskId), 'assignee got a notification about the task');
      step('assignee notified');
    }

    if (problems.length) { console.error(problems.join('\n')); process.exitCode = 1; }
    else console.log('WORK MANAGEMENT E2E PASSED');
  } catch (e) {
    console.error(e);
    if (problems.length) console.error(problems.join('\n'));
    process.exitCode = 1;
  } finally {
    for (const c of ctxs) await c.close();
    await browser.close();
  }
})();
