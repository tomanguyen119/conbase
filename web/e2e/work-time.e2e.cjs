/*
 * Work Management Phase 3 (calendar, workload, timesheet) end-to-end flow against a running stack (API + web):
 *   BASE_URL=http://localhost:5173 ADMIN_USER=admin ADMIN_PASS=... node e2e/work-time.e2e.cjs
 * Admin (desktop) opens the project calendar, moves between days with the arrow keys and reschedules a task from the calendar through the
 * Gantt preview → confirm → apply path; the workload shows the engineer overloaded in words and that leave is not deducted. A site engineer
 * (phone) logs hours in the weekly timesheet (grid cell + dialog with a note), cannot log a future day and submits; the director approves
 * (workflow engine), the week is locked (API → 422), the engineer cannot list other people's sheets (403); the admin opens the sheet from
 * its workflow link (/timesheets/:id) and reopens it with a reason. Desktop + mobile screenshots; fails on console errors, unexpected 4xx/5xx
 * or mobile overflow.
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
const NEW_PASS = 'Wm#Time2026x';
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
const ctxOpts = { locale: 'vi-VN', timezoneId: 'Asia/Ho_Chi_Minh' };

(async () => {
  const browser = await chromium.launch();
  const ctxs = [];
  try {
    // ---- setup through the API (flows covered by earlier E2E) ------------------------------------------------------------------
    const token = await loginApi(ADMIN, ADMIN_PASS);
    const me = await api(token, 'GET', '/api/auth/me');
    const roles = await api(token, 'GET', '/api/admin/roles');
    const companies = me.companies.map(c => c.id);
    const dir = (await user(token, `gdwt${run}`, 'Giám đốc Giờ công E2E', 'DIRECTOR', null, roles, companies)).token;
    const investor = await api(token, 'POST', '/api/partners', { partnerName: `CĐT Giờ công E2E ${run}`, partnerType: 'ORGANIZATION', isInvestor: true, isCustomer: true, status: 'ACTIVE', email: `cdtwt${run}@example.vn` });
    let project = await api(token, 'POST', '/api/projects', { projectName: `Giờ công E2E ${run}`, investorPartnerId: investor.id, contractValue: 1e9, budgetAmount: 8e8, currencyCode: 'VND', startDate: '2026-12-01', plannedEndDate: '2027-12-31', projectManagerUserId: me.userId });
    await approve(dir, await api(token, 'POST', `/api/projects/${project.id}/submit-activation`));
    project = await api(token, 'GET', `/api/projects/${project.id}`);
    assert(project.status === 'ACTIVE', 'project active');
    const engName = `kswt${run}`; const engFull = `Kỹ sư Giờ công ${run}`;
    const eng = await user(token, engName, engFull, 'SITE_ENGINEER', project.id, roles, companies);
    const cap = await api(token, 'GET', '/api/work/capacity');
    const week = await api(eng.token, 'GET', '/api/work/time/week');
    const [mon, tue] = week.days; const today = week.today;
    // hours can only be entered up to today: on a Monday the second entry falls on today instead of Tuesday
    const day2 = tue <= today ? tue : today;
    const A = (await api(token, 'POST', '/api/work/tasks', newTask(project.id, 'Lắp cốp pha dầm', mon, week.days[4], { assigneeUserId: eng.id, estimatedHours: 60 }))).task;
    const B = (await api(token, 'POST', '/api/work/tasks', newTask(project.id, 'Kiểm tra cốt thép', day2, day2, { assigneeUserId: eng.id, estimatedHours: 6 }))).task;
    step(`setup: project ${project.projectCode}, week ${mon}, today ${today}, capacity ${cap.hoursPerDay} h × [${cap.workingDays}], tasks ${A.taskNo}, ${B.taskNo}`);

    // ---- 1. Calendar: keyboard navigation + reschedule through the Gantt preview → confirm → apply ------------------------------
    const dctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, ...ctxOpts });
    ctxs.push(dctx);
    const a = await dctx.newPage();
    watch(a, 'admin');
    await login(a, ADMIN, ADMIN_PASS);
    await a.goto(`${BASE}/work-management?view=calendar&project=${project.id}`);
    await a.getByRole('tab', { name: 'Lịch', exact: true }).waitFor();
    const grid = a.getByRole('grid', { name: 'Lịch công việc' });
    await grid.waitFor();
    const chip = grid.getByRole('button', { name: new RegExp(`Bắt đầu: ${A.taskNo} Lắp cốp pha dầm`) });
    await chip.waitFor();
    await grid.getByRole('button', { name: new RegExp(`^${B.taskNo} Kiểm tra cốt thép`) }).waitFor();
    const cell = grid.locator(`[data-date="${today}"]`);
    await cell.focus();
    await a.keyboard.press('ArrowLeft');
    await a.waitForFunction(t => (document.activeElement?.getAttribute('data-date') ?? t) < t, today, { timeout: 3000 }).catch(() => {});
    const focusedDate = await a.evaluate(() => document.activeElement?.getAttribute('data-date'));
    assert(focusedDate && focusedDate < today, `arrow key moved focus to the previous day (got ${focusedDate})`);
    await shot(a, 'wt-01-calendar-desktop', true);
    await chip.click();
    let d = a.getByRole('dialog', { name: `${A.taskNo} Lắp cốp pha dầm` });
    await d.getByRole('button', { name: 'Dời 1 ngày' }).click();
    d = a.getByRole('dialog', { name: 'Xác nhận đổi lịch' });
    await d.getByRole('button', { name: 'Xác nhận và lưu' }).waitFor();
    let g = await api(token, 'GET', `/api/work/gantt?projectId=${project.id}`);
    assert(g.tasks.find(t => t.id === A.id).startDate === mon, 'preview saved nothing');
    await shot(a, 'wt-02-calendar-preview-desktop');
    await d.getByRole('button', { name: 'Xác nhận và lưu' }).click();
    await toastText(a, 'Đã dời lịch công việc');
    g = await api(token, 'GET', `/api/work/gantt?projectId=${project.id}`);
    assert(g.tasks.find(t => t.id === A.id).startDate === tue, 'calendar reschedule saved through gantt/apply');
    step('calendar: arrow keys move between days; "Dời 1 ngày" → preview → confirm saved the task one day later');

    // ---- 2. Workload: overload stated in words, leave not deducted ------------------------------------------------------------
    await a.goto(`${BASE}/work-management?view=workload`);
    await a.getByText(/Chưa trừ ngày nghỉ phép/).waitFor();
    await a.getByRole('checkbox', { name: 'Chỉ người quá tải' }).check();
    const row = a.getByRole('row').filter({ has: a.getByRole('rowheader', { name: new RegExp(engFull) }) });
    await row.getByText(/Quá tải \d+ tuần/).waitFor();
    await row.getByText('Quá tải', { exact: true }).first().waitFor();
    await shot(a, 'wt-03-workload-desktop', true);
    step('workload: engineer shown "Quá tải" in text; banner says leave is not deducted');

    // ---- 3. Engineer on a phone logs hours and submits --------------------------------------------------------------------------
    const mctx = await browser.newContext({ ...devices['iPhone 13'], ...ctxOpts });
    ctxs.push(mctx);
    const m = await mctx.newPage();
    watch(m, 'engineer');
    await login(m, engName, NEW_PASS);
    await m.goto(`${BASE}/work-management?view=timesheet`);
    await m.getByRole('tab', { name: 'Tuần của tôi' }).waitFor();
    await m.getByLabel('Thêm dòng công việc').selectOption({ label: `${project.projectCode} · ${A.taskNo} Lắp cốp pha dầm` });
    const dayName = iso => ['Chủ Nhật', 'Thứ Hai', 'Thứ Ba', 'Thứ Tư', 'Thứ Năm', 'Thứ Sáu', 'Thứ Bảy'][new Date(`${iso}T00:00:00Z`).getUTCDay()];
    const dm = iso => `${iso.slice(8, 10)}/${iso.slice(5, 7)}`;
    const monCell = m.getByRole('textbox', { name: `Giờ ${A.taskNo} Lắp cốp pha dầm ${dayName(mon)} ${dm(mon)}` });
    await monCell.fill('7,5');
    const saved = m.waitForResponse(r => r.url().includes('/api/work/time/entries') && r.request().method() === 'POST');
    await monCell.press('Enter');
    assert((await saved).status() === 201, 'grid cell created the entry');
    await m.getByText('7,5', { exact: true }).first().waitFor();
    const sun = week.days[6];
    if (sun > today) assert(await m.getByRole('textbox', { name: `Giờ ${A.taskNo} Lắp cốp pha dầm ${dayName(sun)} ${dm(sun)}` }).isDisabled(), 'future day disabled');
    await m.getByRole('button', { name: 'Thêm giờ công' }).click();
    d = m.getByRole('dialog', { name: 'Thêm giờ công' });
    await d.getByRole('combobox', { name: /^Công việc/ }).selectOption({ label: `${project.projectCode} · ${B.taskNo} Kiểm tra cốt thép` });
    await d.getByRole('combobox', { name: /^Ngày/ }).selectOption(day2);
    await d.getByRole('textbox', { name: /^Số giờ/ }).fill('2,25');
    await d.getByRole('textbox', { name: /^Ghi chú/ }).fill('Kiểm tra cốt thép dầm tầng 2');
    await d.getByRole('button', { name: 'Lưu' }).click();
    await toastText(m, 'Đã lưu giờ công');
    await m.getByText(/Kiểm tra cốt thép dầm tầng 2/).waitFor();
    await noOverflow(m, 'timesheet');
    await shot(m, 'wt-04-timesheet-mobile', true);
    await m.getByRole('button', { name: 'Trình duyệt' }).click();
    d = m.getByRole('dialog', { name: 'Trình duyệt bảng giờ công' });
    await d.getByRole('button', { name: 'Trình duyệt' }).click();
    await toastText(m, 'Đã trình duyệt bảng giờ công');
    await m.getByText('Chờ duyệt', { exact: true }).first().waitFor();
    const sheet = (await api(eng.token, 'GET', '/api/work/time/week')).sheet;
    assert(sheet.status === 'SUBMITTED' && sheet.totalHours === 9.75, `submitted 9.75 h (got ${sheet.status} ${sheet.totalHours})`);
    const others = await call(eng.token, 'GET', '/api/work/time/sheets?box=all');
    assert(others.status === 403, `engineer cannot list every sheet (got ${others.status})`);
    step('engineer (phone): 7,5 h in the grid + 2,25 h with a note in the dialog, submitted 9,75 h; box=all → 403; no overflow');

    // ---- 4. Director approves → locked ----------------------------------------------------------------------------------------
    await approve(dir, sheet.workflowInstanceId);
    await m.reload();
    await m.getByText(/Tuần đã được duyệt và khóa/).waitFor();
    assert(await m.getByRole('textbox', { name: new RegExp(`Giờ ${A.taskNo}`) }).count() === 0, 'approved week has no editable cells');
    const locked = await call(eng.token, 'POST', '/api/work/time/entries', { taskId: A.id, workDate: day2, hours: 1, note: null });
    assert(locked.status === 422, `locked week rejects new hours (got ${locked.status})`);
    await noOverflow(m, 'timesheet approved');
    await shot(m, 'wt-05-timesheet-approved-mobile', true);
    step('director approved through the workflow engine; the week is locked (UI read-only, API → 422)');

    // ---- 5. Admin opens the workflow link and reopens with a reason ------------------------------------------------------------
    await a.goto(`${BASE}/timesheets/${sheet.id}`);
    await a.waitForURL(/view=timesheet&sheet=/);
    await a.getByRole('button', { name: 'Mở lại tuần' }).click();
    d = a.getByRole('dialog', { name: 'Mở lại tuần đã duyệt' });
    await d.getByLabel(/Lý do mở lại/).fill('Ghi nhầm giờ ngày thứ Hai');
    await d.getByRole('button', { name: 'Mở lại' }).click();
    await toastText(a, 'Đã mở lại bảng giờ công');
    await a.getByText(/Đã mở lại 1 lần/).waitFor();
    await shot(a, 'wt-06-timesheet-reopened-desktop', true);
    const after = (await api(eng.token, 'GET', '/api/work/time/week')).sheet;
    assert(after.status === 'DRAFT' && after.reopenCount === 1, 'sheet back to draft after reopen');
    step('admin opened /timesheets/:id from the workflow link and reopened the approved week with a reason');

    if (problems.length) throw new Error(`Problems:\n${problems.join('\n')}`);
    console.log('\nE2E work-time: PASSED');
  } catch (e) {
    console.error(`\nE2E work-time: FAILED\n${e.stack || e}`);
    if (problems.length) console.error(problems.join('\n'));
    process.exitCode = 1;
  } finally {
    for (const c of ctxs) await c.close().catch(() => {});
    await browser.close();
  }
})();
