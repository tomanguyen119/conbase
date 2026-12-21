/*
 * Work Management Phase 4 (task templates, recurring tasks, reports in Report Studio) end-to-end flow against a running stack (API + web):
 *   BASE_URL=http://localhost:5173 ADMIN_USER=admin ADMIN_PASS=... node e2e/work-templates.e2e.cjs
 * Admin (desktop) opens a task with a sub-task and a checklist and saves it as a template ("Lưu thành mẫu"), adds one more task to the template in
 * the editor, applies it to an active project (date preview, one transaction: 3 real tasks), creates a daily recurring rule for a site engineer,
 * runs it now ("Tạo ngay": 2 occurrences × 3 tasks, a second click creates nothing), reads its occurrences and pauses it. Then creates the
 * Report Studio dashboard WORK_OVERVIEW from its template and checks the KPI against the task list. The site engineer (phone) sees the rule
 * read-only and his generated tasks; the admin (phone) opens the template editor. Desktop + mobile screenshots; fails on console errors,
 * unexpected 4xx/5xx or mobile overflow.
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
const NEW_PASS = 'Wm#Tpl2026x';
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
  projectId, parentTaskId: null, title, description: null, priority: 'HIGH', assigneeUserId: null, wbsItemId: null, startDate, dueDate,
  estimatedHours: 6, reminderAt: null, requiresApproval: false, isMilestone: false, ...o,
});
const fmt = iso => iso.split('-').reverse().join('/');
const vnToday = () => new Date(Date.now() + 7 * 3600000).toISOString().slice(0, 10);
const addDays = (iso, n) => new Date(Date.parse(`${iso}T00:00:00Z`) + n * 86400000).toISOString().slice(0, 10);

(async () => {
  const browser = await chromium.launch();
  try {
    // ---- setup through the API (flows covered by earlier E2E) ------------------------------------------------------------------
    const token = await loginApi(ADMIN, ADMIN_PASS);
    const me = await api(token, 'GET', '/api/auth/me');
    const roles = await api(token, 'GET', '/api/admin/roles');
    const companies = me.companies.map(c => c.id);
    const dir = (await user(token, `gdtp${run}`, 'Giám đốc Mẫu E2E', 'DIRECTOR', null, roles, companies)).token;
    const investor = await api(token, 'POST', '/api/partners', { partnerName: `CĐT Mẫu E2E ${run}`, partnerType: 'ORGANIZATION', isInvestor: true, isCustomer: true, status: 'ACTIVE', email: `cdttp${run}@example.vn` });
    let project = await api(token, 'POST', '/api/projects', { projectName: `Mẫu việc E2E ${run}`, investorPartnerId: investor.id, contractValue: 1e9, budgetAmount: 8e8, currencyCode: 'VND', startDate: '2026-12-01', plannedEndDate: '2027-12-31', projectManagerUserId: me.userId });
    await approve(dir, await api(token, 'POST', `/api/projects/${project.id}/submit-activation`));
    project = await api(token, 'GET', `/api/projects/${project.id}`);
    assert(project.status === 'ACTIVE', 'project active');
    const engName = `kstp${run}`;
    const engFull = `Kỹ sư Mẫu ${run}`;
    const eng = await user(token, engName, engFull, 'SITE_ENGINEER', project.id, roles, companies);
    const src = (await api(token, 'POST', '/api/work/tasks', newTask(project.id, `Nghiệm thu cốt thép ${run}`, '2027-01-04', '2027-01-06'))).task;
    await api(token, 'POST', '/api/work/tasks', newTask(project.id, `Lập biên bản ${run}`, '2027-01-06', '2027-01-07', { parentTaskId: src.id, priority: 'MEDIUM' }));
    await api(token, 'POST', `/api/work/tasks/${src.id}/checklist`, { title: 'Kiểm tra khoảng cách thép', isDone: null, rowVersion: null });
    step(`setup: active project ${project.projectCode}, task ${src.taskNo} with a sub-task and a checklist item`);

    const dctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, locale: 'vi-VN' });
    const a = await dctx.newPage();
    watch(a, 'admin');
    await login(a, ADMIN, ADMIN_PASS);

    // ---- 1. "Lưu thành mẫu" from the task ----------------------------------------------------------------------------------------
    const tplName = `Nghiệm thu thép ${run}`;
    await a.goto(`${BASE}/work-management?task=${src.id}`);
    const detail = a.getByRole('dialog', { name: new RegExp(`Nghiệm thu cốt thép ${run}`) });
    await detail.getByRole('button', { name: 'Lưu thành mẫu' }).click();
    let d = a.getByRole('dialog', { name: 'Lưu thành mẫu' });
    await d.getByLabel('Tên mẫu').fill(tplName);
    await d.getByRole('checkbox', { name: 'Gồm cả công việc con' }).waitFor();
    await shot(a, 'wt-01-save-as-template-desktop');
    await d.getByRole('button', { name: 'Lưu mẫu' }).click();
    await toastText(a, `Đã lưu mẫu “${tplName}” với 2 công việc.`);
    await detail.getByRole('button', { name: 'Đóng' }).last().click();
    const tpl = (await api(token, 'GET', `/api/work/templates?search=${encodeURIComponent(tplName)}`))[0];
    assert(tpl && tpl.itemCount === 2, 'template stored with the task and its sub-task');
    step('task saved as a template (task + sub-task + checklist, relative dates)');

    // ---- 2. edit the template: one more task --------------------------------------------------------------------------------------
    await a.getByRole('tab', { name: 'Mẫu công việc' }).click();
    await a.getByRole('button', { name: `Sửa mẫu ${tplName}` }).click();
    d = a.getByRole('dialog', { name: `Sửa mẫu “${tplName}”` });
    await d.getByRole('button', { name: 'Thêm công việc', exact: true }).click();
    await d.getByLabel('Tên công việc').last().fill('Chụp ảnh hiện trường');
    await d.getByLabel('Bắt đầu sau (ngày)').last().fill('3');
    await d.getByLabel('Hạn sau (ngày)').last().fill('4');
    await d.getByLabel('Mục kiểm tra (mỗi dòng một mục)').last().fill('Ảnh tổng thể\nẢnh chi tiết');
    await shot(a, 'wt-02-template-editor-desktop');
    await d.getByRole('button', { name: 'Lưu mẫu' }).click();
    await toastText(a, 'Đã lưu mẫu công việc.');
    await a.getByText('3 công việc · 0 lịch lặp đang chạy', { exact: false }).first().waitFor();
    step('template edited in the tree editor: 3 tasks');

    // ---- 3. apply to the project: preview of dates, then 3 real tasks in one go -----------------------------------------------------
    await a.getByRole('button', { name: `Áp dụng mẫu ${tplName}` }).click();
    d = a.getByRole('dialog', { name: `Áp dụng mẫu “${tplName}”` });
    await pick(d, 'Dự án', project.projectCode);
    await d.getByLabel('Ngày bắt đầu').fill('2027-03-01');
    await d.getByRole('table', { name: 'Xem trước các công việc sẽ tạo' }).getByText('05/03/2027').waitFor();
    await shot(a, 'wt-03-apply-preview-desktop');
    await d.getByRole('button', { name: 'Tạo công việc' }).click();
    await toastText(a, 'Đã tạo 3 công việc từ mẫu.');
    await a.getByRole('dialog', { name: new RegExp(`Nghiệm thu cốt thép ${run}`) }).getByText('01/03/2027').first().waitFor();
    const applied = await api(token, 'GET', `/api/work/tasks?projectId=${project.id}&pageSize=100`);
    const fromTpl = applied.items.filter(t => t.title === 'Chụp ảnh hiện trường');
    assert(fromTpl.length === 1 && fromTpl[0].dueDate === '2027-03-05' && fromTpl[0].startDate === '2027-03-04', 'applied task dated from the chosen start');
    assert(applied.total === 5, `project has the 2 original + 3 applied tasks (got ${applied.total})`);
    await shot(a, 'wt-04-applied-task-desktop');
    await a.getByRole('dialog', { name: new RegExp(`Nghiệm thu cốt thép ${run}`) }).getByRole('button', { name: 'Đóng' }).last().click();
    step('template applied: 3 tasks created with dates relative to 01/03/2027');

    // ---- 4. recurring rule: daily for the engineer, run now, idempotent, details, pause --------------------------------------------
    const ruleName = `Kiểm tra an toàn hằng ngày ${run}`;
    await a.getByRole('tab', { name: 'Lặp lại' }).click();
    await a.getByRole('button', { name: 'Thêm lịch lặp' }).click();
    d = a.getByRole('dialog', { name: 'Thêm lịch lặp' });
    await d.getByLabel('Tên lịch lặp').fill(ruleName);
    await pick(d, 'Dự án', project.projectCode);
    await d.getByLabel('Mẫu công việc').selectOption({ label: tplName });
    await pick(d, 'Người thực hiện', engFull);
    await d.getByLabel('Kiểu lặp').selectOption('DAILY');
    await d.getByLabel('Tạo trước (ngày)').fill('1');
    const today = vnToday();
    await d.getByText(`5 lần tới (theo lịch, chưa xét ngày nghỉ): ${[0, 1, 2, 3, 4].map(n => fmt(addDays(today, n))).join(' · ')}`).waitFor();
    await d.getByText('Hằng ngày', { exact: true }).waitFor();
    await shot(a, 'wt-05-rule-dialog-desktop');
    await d.getByRole('button', { name: 'Lưu lịch lặp' }).click();
    await toastText(a, 'Đã tạo lịch lặp');
    await a.getByRole('heading', { name: ruleName }).waitFor();
    await a.getByRole('button', { name: `Tạo ngay các lần đến hạn của ${ruleName}` }).click();
    await toastText(a, 'Đã tạo 6 công việc cho các lần lặp đến hạn.');
    await a.getByRole('button', { name: `Tạo ngay các lần đến hạn của ${ruleName}` }).click();
    await toastText(a, 'Không có lần lặp nào đến hạn chưa tạo.');
    await a.getByRole('button', { name: `Chi tiết ${ruleName}` }).click();
    d = a.getByRole('dialog', { name: ruleName });
    const occ = d.getByRole('table', { name: 'Các lần lặp đã tạo công việc' });
    await occ.getByText(fmt(addDays(today, 1))).first().waitFor();
    assert(await occ.locator('tbody tr').count() === 2, 'two occurrences (today and tomorrow)');
    await shot(a, 'wt-06-rule-detail-desktop');
    await d.getByRole('button', { name: 'Đóng' }).last().click();
    const engTasks = await api(eng.token, 'GET', `/api/work/tasks?mine=true&pageSize=100`);
    assert(engTasks.items.filter(t => t.projectId === project.id).length === 6, `engineer got the 6 generated tasks (got ${engTasks.items.length})`);
    const notes = await api(eng.token, 'GET', '/api/notifications?pageSize=50');
    assert(notes.items.filter(n => /Nghiệm thu cốt thép|Lập biên bản|Chụp ảnh/.test(`${n.title} ${n.body}`)).length >= 6, 'one notification per generated task');
    await a.getByRole('button', { name: `Tạm dừng ${ruleName}` }).click();
    d = a.getByRole('dialog', { name: 'Tạm dừng lịch lặp' });
    await d.getByRole('button', { name: 'Tạm dừng' }).click();
    await toastText(a, 'Đã cập nhật lịch lặp.');
    await a.getByRole('button', { name: `Tiếp tục ${ruleName}` }).waitFor();
    await shot(a, 'wt-07-rules-desktop', true);
    step('recurring rule: created, "Tạo ngay" 6 tasks (2 occurrences), rerun creates nothing, engineer notified, paused');

    // ---- 5. Report Studio: WORK_OVERVIEW from its template on real data --------------------------------------------------------------
    const open = (await api(token, 'GET', '/api/work/tasks?openOnly=true&pageSize=1')).total;
    await a.getByRole('link', { name: 'Báo cáo công việc (Report Studio)' }).click();
    await a.getByRole('button', { name: 'Tạo từ mẫu' }).click();
    const card = a.getByTestId('template-WORK_OVERVIEW');
    await card.waitFor({ timeout: 20000 });
    const boardName = `Công việc E2E ${run}`;
    await card.getByRole('textbox').fill(boardName);
    await card.getByRole('button', { name: 'Tạo từ mẫu này' }).click();
    await toastText(a, 'Đã tạo dashboard từ mẫu.');
    await a.getByRole('heading', { name: boardName }).waitFor();
    await a.getByTestId('studio-dashboard').waitFor({ timeout: 30000 });
    const boardId = Number(a.url().split('/').pop());
    const kpi = a.getByTestId('widget-kpi');
    await kpi.getByText('Công việc đang mở').waitFor({ timeout: 30000 });
    const kpiText = await kpi.innerText();
    assert(kpiText.includes(new Intl.NumberFormat('vi-VN').format(open)), `KPI shows ${open} open tasks (got ${kpiText.replace(/\n/g, ' | ')})`);
    await a.getByTestId('widget-projects').getByText(project.projectCode).first().waitFor({ timeout: 30000 });
    await a.getByTestId('widget-by-status').waitFor();
    await shot(a, 'wt-08-studio-work-overview-desktop', true);
    step(`Report Studio: dashboard WORK_OVERVIEW from template – KPI ${open} open tasks = task list, project row present`);

    // ---- 6. phone: engineer sees the rule read-only and his tasks; admin opens the template editor ---------------------------------
    const mctx = await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' });
    const m = await mctx.newPage();
    watch(m, 'engineer-phone');
    await login(m, engName, NEW_PASS);
    await m.goto(`${BASE}/work-management?view=recurring`);
    await m.getByRole('heading', { name: ruleName }).waitFor();
    await m.getByText('Tạm dừng', { exact: true }).first().waitFor();
    assert(await m.getByRole('button', { name: 'Thêm lịch lặp' }).count() === 0, 'engineer cannot create rules');
    assert(await m.getByRole('button', { name: `Tiếp tục ${ruleName}` }).count() === 0, 'engineer cannot resume');
    assert(await m.getByRole('tab', { name: 'Mẫu công việc' }).count() === 0, 'no template tab without manage/config');
    await noOverflow(m, 'recurring (phone)');
    await shot(m, 'wt-09-recurring-mobile', true);
    await m.getByRole('button', { name: `Chi tiết ${ruleName}` }).click();
    await m.getByRole('dialog', { name: ruleName }).getByRole('table', { name: 'Các lần lặp đã tạo công việc' }).waitFor();
    await noOverflow(m, 'rule detail (phone)');
    await shot(m, 'wt-10-rule-detail-mobile');
    await mctx.close();

    const actx = await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' });
    const am = await actx.newPage();
    watch(am, 'admin-phone');
    await login(am, ADMIN, ADMIN_PASS);
    await am.goto(`${BASE}/work-management?view=templates`);
    await am.getByRole('button', { name: `Sửa mẫu ${tplName}` }).click();
    await am.getByRole('dialog', { name: `Sửa mẫu “${tplName}”` }).getByLabel('Tên công việc').first().waitFor();
    await noOverflow(am, 'template editor (phone)');
    await shot(am, 'wt-11-template-editor-mobile');
    await am.keyboard.press('Escape');
    await am.getByRole('button', { name: `Áp dụng mẫu ${tplName}` }).click();
    await am.getByRole('dialog', { name: `Áp dụng mẫu “${tplName}”` }).getByRole('table').waitFor();
    await noOverflow(am, 'apply dialog (phone)');
    await shot(am, 'wt-12-apply-mobile');
    await am.keyboard.press('Escape');
    await am.goto(`${BASE}/studio/dashboards/${boardId}`);
    await am.getByTestId('widget-kpi').getByText('Công việc đang mở').waitFor({ timeout: 30000 });
    await noOverflow(am, 'work dashboard (phone)');
    await shot(am, 'wt-13-studio-mobile', true);
    await actx.close();
    step('phone: engineer read-only rule + occurrences, admin template editor / apply / dashboard without overflow');

    // clean up the run's own dashboard and rule (templates and tasks stay as real history)
    await api(token, 'DELETE', `/api/studio/dashboards/${boardId}`);
    const rules = await api(token, 'GET', `/api/work/recurrences?projectId=${project.id}`);
    for (const r of rules.filter(x => x.status !== 'ENDED')) await api(token, 'POST', `/api/work/recurrences/${r.id}/end`, { rowVersion: r.rowVersion });
    await browser.close();
    if (problems.length) { console.error(problems.join('\n')); process.exit(1); }
    console.log('Work templates E2E passed');
  } catch (e) {
    console.error(e);
    console.error(problems.join('\n'));
    await browser.close();
    process.exit(1);
  }
})();
