/*
 * Work Management phase 6 (construction integration) end-to-end flow against a running stack (API + web):
 *   BASE_URL=http://localhost:5173 ADMIN_USER=admin ADMIN_PASS=... node e2e/work-links.e2e.cjs
 * Admin (desktop) opens a field issue on the project "Hiện trường" tab and creates a follow-up task from it ("Tạo công việc", prefilled);
 * a double submit never creates a second task. On the task's "Liên kết" tab the admin finds and links a second issue, then unlinks it.
 * The site engineer (phone) finishes the two tasks of a WBS item and proposes the progress update: it only creates a SUBMITTED progress
 * report – the WBS stays at 0% until someone with ops.progress.verify verifies it. The engineer sees the linked task on the issue, without
 * the "Tạo công việc" button (no prj.task.manage). Desktop + mobile screenshots; fails on console errors, unexpected 4xx/5xx or mobile overflow.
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
const NEW_PASS = 'Wl#Link2026x';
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

(async () => {
  const browser = await chromium.launch();
  const ctxs = [];
  try {
    // ---- setup through the API (flows covered by earlier E2E) ------------------------------------------------------------------
    const token = await loginApi(ADMIN, ADMIN_PASS);
    const me = await api(token, 'GET', '/api/auth/me');
    const roles = await api(token, 'GET', '/api/admin/roles');
    const companies = me.companies.map(c => c.id);
    const dir = (await user(token, `gdwl${run}`, 'Giám đốc WL E2E', 'DIRECTOR', null, roles, companies)).token;
    const investor = await api(token, 'POST', '/api/partners', { partnerName: `CĐT WL E2E ${run}`, partnerType: 'ORGANIZATION', isInvestor: true, isCustomer: true, status: 'ACTIVE', email: `cdtwl${run}@example.vn` });
    let project = await api(token, 'POST', '/api/projects', { projectName: `Liên kết công việc E2E ${run}`, investorPartnerId: investor.id, contractValue: 1e9, budgetAmount: 8e8, currencyCode: 'VND', startDate: '2026-12-01', plannedEndDate: '2027-12-31', projectManagerUserId: me.userId });
    await approve(dir, await api(token, 'POST', `/api/projects/${project.id}/submit-activation`));
    project = await api(token, 'GET', `/api/projects/${project.id}`);
    assert(project.status === 'ACTIVE', 'project active');
    const engName = `kswl${run}`, engFull = `Kỹ sư WL ${run}`;
    const eng = await user(token, engName, engFull, 'SITE_ENGINEER', project.id, roles, companies);
    const issue = await api(token, 'POST', `/api/projects/${project.id}/field-issues`, { issueType: 'QUALITY', title: `Nứt dầm trục B – ${run}`, description: 'Vết nứt chân chim mặt dưới dầm.', severity: 'HIGH', location: 'Trục B', assigneeUserId: eng.id, dueDate: '2027-02-28' });
    const other = await api(token, 'POST', `/api/projects/${project.id}/field-issues`, { issueType: 'SAFETY', title: `Lan can tạm thiếu – ${run}`, description: 'Thiếu lan can sàn tầng 3.', severity: 'MEDIUM', location: 'Tầng 3', assigneeUserId: null, dueDate: '2027-01-31' });
    const wbs = (await api(token, 'POST', `/api/projects/${project.id}/wbs`, { wbsCode: 'M1', wbsName: 'Móng khối A', weight: 1 })).items.find(w => w.wbsCode === 'M1');
    const newTask = (title) => ({ projectId: project.id, parentTaskId: null, title, description: null, priority: 'MEDIUM', assigneeUserId: eng.id, wbsItemId: wbs.id, startDate: '2026-12-10', dueDate: '2027-03-31', estimatedHours: null, reminderAt: null, requiresApproval: false, rowVersion: null });
    const wa = await api(token, 'POST', '/api/work/tasks', newTask(`Đào đất móng – ${run}`));
    const wb = await api(token, 'POST', '/api/work/tasks', newTask(`Đổ bê tông móng – ${run}`));
    step(`setup: active project ${project.projectCode}, engineer ${engName}, issues ${issue.issueNo}/${other.issueNo}, WBS M1 with 2 tasks`);

    // ---- 1. Admin creates a follow-up task from the field issue ----------------------------------------------------------------
    const dctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, locale: 'vi-VN' });
    ctxs.push(dctx);
    const a = await dctx.newPage();
    watch(a, 'admin');
    await login(a, ADMIN, ADMIN_PASS);
    await a.goto(`${BASE}/projects/${project.id}?tab=field`);
    await a.getByRole('table', { name: 'Danh sách vấn đề hiện trường' }).getByText(issue.issueNo).click();
    let d = a.getByRole('dialog', { name: new RegExp(issue.issueNo) });
    const panel = d.getByRole('region', { name: 'Công việc liên quan' });
    await panel.getByText('Chưa có công việc nào liên kết.').waitFor();
    await panel.getByRole('button', { name: 'Tạo công việc' }).click();
    const f = a.getByRole('dialog', { name: /^Tạo công việc từ/ });
    const title = await f.getByLabel('Tên công việc').inputValue();
    assert(title.includes(issue.issueNo) && title.includes('Nứt dầm'), `title prefilled from the issue (got "${title}")`);
    assert(await f.getByLabel('Mức ưu tiên').inputValue() === 'HIGH', 'priority follows the issue severity');
    assert(await f.getByLabel('Hạn hoàn thành').inputValue() === '2027-02-28', 'due date follows the issue');
    await shot(a, 'wl-01-followup-form-desktop');
    // a double click sends the same request id twice: the server returns the same task
    const create = f.getByRole('button', { name: 'Tạo công việc' });
    await create.dblclick();
    await toastText(a, 'Đã tạo công việc');
    await panel.getByRole('link', { name: /^CV-/ }).first().waitFor();
    const rec = await api(token, 'GET', `/api/work/records/ops.FieldIssue/${issue.id}/tasks`);
    assert(rec.tasks.length === 1 && rec.tasks[0].linkKind === 'SOURCE', `exactly one SOURCE task on the issue (got ${rec.tasks.length})`);
    const followId = rec.tasks[0].taskId, followNo = rec.tasks[0].taskNo;
    const follow = await api(token, 'GET', `/api/work/tasks/${followId}`);
    assert(follow.task.assigneeUserId === eng.id && follow.task.projectId === project.id, 'follow-up task in the same project, assigned to the issue owner');
    await shot(a, 'wl-02-issue-tasks-desktop');
    await d.getByRole('button', { name: 'Đóng' }).first().click();
    step(`admin creates ${followNo} from ${issue.issueNo} (prefilled, double submit → one task, one SOURCE link)`);

    // ---- 2. Admin links and unlinks a second record on the task ------------------------------------------------------------------
    await a.goto(`${BASE}/work-management?task=${followId}`);
    d = a.getByRole('dialog');
    await d.getByText(follow.task.title).first().waitFor();
    await d.getByRole('tab', { name: /^Liên kết/ }).click();
    const list = d.getByRole('list', { name: 'Bản ghi liên kết' });
    await list.getByText(issue.issueNo).waitFor();
    await list.getByText('Tạo từ bản ghi này').waitFor();
    await d.getByLabel('Loại bản ghi').selectOption('ops.FieldIssue');
    await d.getByLabel('Tìm theo số / nội dung (trong dự án của công việc)').fill('Lan can');
    await d.getByRole('button', { name: 'Tìm', exact: true }).click();
    await d.getByRole('button', { name: `Liên kết ${other.issueNo}` }).click();
    await toastText(a, 'Đã liên kết.');
    await list.getByText(other.issueNo).waitFor();
    await shot(a, 'wl-03-links-desktop');
    let links = await api(token, 'GET', `/api/work/tasks/${followId}/links`);
    assert(links.links.length === 2, 'two links after linking');
    await list.getByRole('button', { name: `Bỏ liên kết ${other.issueNo}` }).click();
    await toastText(a, 'Đã bỏ liên kết.');
    links = await api(token, 'GET', `/api/work/tasks/${followId}/links`);
    assert(links.links.length === 1 && links.links[0].linkKind === 'SOURCE', 'back to the SOURCE link only');
    // the server refuses a record of another project
    const p2 = await api(token, 'POST', '/api/projects', { projectName: `Dự án khác WL ${run}`, investorPartnerId: investor.id, contractValue: 1e9, budgetAmount: 8e8, currencyCode: 'VND', startDate: '2026-12-01', plannedEndDate: '2027-12-31', projectManagerUserId: me.userId });
    await approve(dir, await api(token, 'POST', `/api/projects/${p2.id}/submit-activation`));
    const foreign = await api(token, 'POST', `/api/projects/${p2.id}/field-issues`, { issueType: 'QUALITY', title: 'Khác dự án', description: 'x', severity: 'LOW', location: null, assigneeUserId: null, dueDate: null });
    const cross = await call(token, 'POST', `/api/work/tasks/${followId}/links`, { entityName: 'ops.FieldIssue', entityId: foreign.id });
    assert(cross.status === 400, `record of another project → 400 (got ${cross.status})`);
    await d.getByRole('button', { name: 'Đóng' }).first().click();
    step('admin links/unlinks a second issue on the "Liên kết" tab; a record of another project is refused (400)');

    // ---- 3. Engineer (phone) finishes the WBS tasks and proposes progress --------------------------------------------------------
    for (const t of [wa, wb]) {
      const cur = await api(eng.token, 'GET', `/api/work/tasks/${t.task.id}`);
      await api(eng.token, 'POST', `/api/work/tasks/${t.task.id}/status`, { statusCode: 'DONE', note: null, rowVersion: cur.task.rowVersion });
    }
    let progress = await api(token, 'GET', `/api/projects/${project.id}/wbs`);
    const before = progress.items.find(w => w.id === wbs.id);
    assert(Number(before.progressPercent) === 0, 'WBS still 0% after both tasks are done');

    const mctx = await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' });
    ctxs.push(mctx);
    const m = await mctx.newPage();
    watch(m, 'engineer');
    await login(m, engName, NEW_PASS);
    await m.goto(`${BASE}/work-management?task=${wa.task.id}`);
    d = m.getByRole('dialog');
    await d.getByText(wa.task.title).first().waitFor();
    await d.getByRole('tab', { name: /^Liên kết/ }).click();
    const box = d.getByRole('region', { name: /^Hạng mục WBS M1/ });
    await box.getByText('2/2 công việc gắn hạng mục đã hoàn thành', { exact: false }).waitFor();
    await noOverflow(m, 'links tab');
    await shot(m, 'wl-04-proposal-mobile');
    await box.getByRole('button', { name: 'Đề xuất cập nhật khối lượng/tiến độ' }).click();
    await toastText(m, 'Đã gửi báo cáo tiến độ chờ xác nhận.');
    progress = await api(token, 'GET', `/api/projects/${project.id}/wbs`);
    const after = progress.items.find(w => w.id === wbs.id);
    assert(Number(after.progressPercent) === 0, `WBS progress unchanged until verification (got ${after.progressPercent})`);
    const onTask = await api(token, 'GET', `/api/work/tasks/${wa.task.id}/links`);
    const entry = onTask.links.find(l => l.linkKind === 'PROGRESS');
    assert(entry && entry.entityName === 'ops.ProgressEntry' && entry.status === 'SUBMITTED', `a SUBMITTED progress report waits for verification (got ${entry && entry.status})`);
    const again = await call(eng.token, 'POST', '/api/work/wbs-proposals', { projectId: project.id, wbsItemId: wbs.id, entryDate: null, progressPercent: 100, note: null, submit: true });
    assert(again.status === 422, `a second proposal while one is pending → 422 (got ${again.status})`);
    await d.getByRole('button', { name: 'Đóng' }).first().click();
    step('engineer (phone) proposes the WBS progress: one SUBMITTED report, WBS unchanged, no second proposal while pending');

    // ---- 4. Engineer sees the linked task on the issue, without "Tạo công việc" -------------------------------------------------
    await m.goto(`${BASE}/projects/${project.id}?tab=field`);
    await m.getByText(issue.issueNo).locator('visible=true').first().click();
    d = m.getByRole('dialog', { name: new RegExp(issue.issueNo) });
    const mp = d.getByRole('region', { name: 'Công việc liên quan' });
    await mp.getByRole('link', { name: followNo }).waitFor();
    assert(await mp.getByRole('button', { name: 'Tạo công việc' }).count() === 0, 'engineer (no prj.task.manage) has no "Tạo công việc" button');
    await noOverflow(m, 'issue dialog');
    await shot(m, 'wl-05-issue-tasks-mobile');
    await mp.getByRole('link', { name: followNo }).click();
    await m.getByRole('dialog').getByText(follow.task.title).first().waitFor();
    step('engineer sees the follow-up task on the issue (phone) and opens it from there');

    if (problems.length) { console.error(problems.join('\n')); process.exitCode = 1; }
    else console.log('WORK LINKS E2E PASSED');
  } catch (e) {
    console.error(e);
    if (problems.length) console.error(problems.join('\n'));
    process.exitCode = 1;
  } finally {
    for (const c of ctxs) await c.close();
    await browser.close();
  }
})();
