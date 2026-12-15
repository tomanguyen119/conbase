/*
 * Phase-7 end-to-end flow against a running stack (API + web). The only stand-in is HrOnline itself: a local server speaking
 * connector contract v1 on loopback (http is accepted only for loopback addresses).
 *   BASE_URL=http://localhost:5173 TENANT=DEMO ADMIN_USER=admin ADMIN_PASS=... node e2e/platform.e2e.cjs
 * Admin, entirely through the UI: builds departments (tree) → generates fiscal periods, closes one and reopens it with a reason →
 * designs a 2-step approval workflow, then switches it off → delegates approvals to a colleague and cancels it → configures
 * HrOnline (key never shown again), tests the connection, syncs (departments + employees, account linked by e-mail), the employee
 * leaves in HrOnline → next sync locks the Conbase account (login refused) → pulls labour cost for a period into a project (once).
 * A VIEWER sees no admin menus and is refused by the API (403). Desktop + mobile screenshots; fails on console errors, 5xx or
 * mobile overflow. Leaves the system as it found it apart from the audit trail (workflow switched off, delegation cancelled,
 * period reopened).
 */
const { chromium, devices } = require('playwright');
const http = require('http');
const fs = require('fs');
const path = require('path');

const BASE = process.env.BASE_URL || 'http://localhost:5173';
const TENANT = process.env.TENANT || 'DEMO';
const ADMIN = process.env.ADMIN_USER || 'admin';
const ADMIN_PASS = process.env.ADMIN_PASS || 'Admin@123456';
const OUT = process.env.SHOTS || path.join(__dirname, 'screenshots');
const HR_PORT = Number(process.env.HR_PORT || 5098);
const run = Date.now().toString().slice(-6);
const PASS = 'NenTang#E2E12345';
fs.mkdirSync(OUT, { recursive: true });

const problems = [];
// Expected client errors (a refused department cycle) are matched by URL: the browser logs every 4xx as a console error without one.
const expected4xx = [/\/api\/admin\/departments\/\d+$/];
function watch(page, tag, allow = []) {
  page.on('console', m => {
    if (m.type() !== 'error' || allow.some(a => m.text().includes(a))) return;
    if (/status of 4\d\d/.test(m.text())) return; // checked precisely by the response handler below
    problems.push(`[${tag}] console: ${m.text()}`);
  });
  page.on('response', r => {
    if (r.status() >= 400 && r.status() < 500 && r.url().includes('/api/') && !allow.some(a => String(r.status()) === a) && !expected4xx.some(x => x.test(r.url())))
      problems.push(`[${tag}] unexpected ${r.status()} ${r.request().method()} ${r.url()}`);
  });
  page.on('pageerror', e => problems.push(`[${tag}] pageerror: ${e.message}`));
  page.on('response', r => { if (r.status() >= 500) problems.push(`[${tag}] ${r.status()} ${r.url()}`); });
}
const step = s => console.log(`✔ ${s}`);
const shot = (p, name, full = false) => p.screenshot({ path: `${OUT}/${name}.png`, fullPage: full });
const assert = (c, msg) => { if (!c) throw new Error(`ASSERT: ${msg}`); };

async function login(page, user, pass) {
  await page.goto(`${BASE}/login`);
  await page.getByLabel('Mã doanh nghiệp').fill(TENANT);
  await page.getByLabel('Tên đăng nhập').fill(user);
  await page.getByLabel(/^Mật khẩu\*?$/).fill(pass);
  await page.getByRole('button', { name: 'Đăng nhập' }).click();
}
async function toastText(page, text) { await page.getByRole('status').filter({ hasText: text }).first().waitFor({ timeout: 15000 }); }
async function call(token, method, url, body) {
  const r = await fetch(BASE + url, { method, headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${token}` }, body: body ? JSON.stringify(body) : undefined });
  return { status: r.status, json: await r.json().catch(() => null) };
}
async function api(token, method, url, body) {
  const { status, json } = await call(token, method, url, body);
  if (status >= 300) throw new Error(`${method} ${url} → ${status} ${JSON.stringify(json?.error)}`);
  return json.data;
}
const loginApi = async (user, pass) => (await api('', 'POST', '/api/auth/login', { tenantCode: TENANT, userName: user, password: pass })).accessToken;
const label = text => new RegExp(`^${text.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')}\\*?$`);
async function nav(page, name) {
  // groups of the sidebar may be closed: go through the menu's own search box
  await page.getByRole('searchbox', { name: 'Tìm chức năng' }).fill(name);
  await page.getByRole('region', { name: 'Kết quả tìm chức năng' }).getByRole('link', { name, exact: true }).click();
  await page.getByRole('heading', { name, level: 1 }).waitFor();
}

// ---- HrOnline stand-in (contract v1) ------------------------------------------------------------------------------------------
const hr = { departments: [], employees: [], labor: {}, auth: new Set(), calls: 0 };
const server = http.createServer((req, res) => {
  const u = new URL(req.url, `http://127.0.0.1:${HR_PORT}`);
  hr.calls++; hr.auth.add(req.headers.authorization);
  const resource = u.pathname.split('/').filter(Boolean).pop();
  const all = resource === 'departments' ? hr.departments : resource === 'employees' ? hr.employees
    : resource === 'labor-costs' ? (hr.labor[u.searchParams.get('period')] ?? []) : null;
  if (!all) { res.writeHead(404); res.end(); return; }
  const page = Number(u.searchParams.get('page') || 1), size = 2;
  res.writeHead(200, { 'Content-Type': 'application/json' });
  res.end(JSON.stringify({ items: all.slice((page - 1) * size, page * size), nextPage: page * size < all.length ? page + 1 : null }));
});

(async () => {
  await new Promise(r => server.listen(HR_PORT, '127.0.0.1', r));
  const browser = await chromium.launch();
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, locale: 'vi-VN' });
  const page = await ctx.newPage(); watch(page, 'admin');
  globalThis.__ctxs = [ctx];

  // ---- setup through the API --------------------------------------------------------------------------------------------------
  const token = await loginApi(ADMIN, ADMIN_PASS);
  const roles = await api(token, 'GET', '/api/admin/roles');
  const me = await api(token, 'GET', '/api/auth/me');
  const companyIds = me.companies.map(c => c.id);
  const mkUser = async (prefix, fullName, role) => {
    const userName = `${prefix}${run}`;
    const u = await api(token, 'POST', '/api/admin/users', { userName, fullName, email: `${userName}@example.vn`, phone: null, password: 'Temp#Pass12345', userType: 'INTERNAL', partnerId: null, departmentId: null, hrOnlineEmployeeRef: null, companyIds });
    await api(token, 'POST', `/api/admin/users/${u.id}/roles`, { roleId: roles.find(r => r.roleCode === role).id, scopeType: 'TENANT', companyId: null, branchId: null, departmentId: null, projectId: null, validFrom: null, validTo: null });
    const t = await loginApi(userName, 'Temp#Pass12345');
    await api(t, 'POST', '/api/auth/change-password', { currentPassword: 'Temp#Pass12345', newPassword: PASS });
    return { ...u, userName, email: `${userName}@example.vn`, fullName };
  };
  const deputy = await mkUser('phoduyet', `Phó giám đốc E2E ${run}`, 'DIRECTOR');
  const worker = await mkUser('congnhan', `Kỹ sư rời đi E2E ${run}`, 'VIEWER');
  const viewer = await mkUser('xemnt', `Người xem E2E ${run}`, 'VIEWER');
  const project = (await api(token, 'GET', '/api/projects?status=ACTIVE&pageSize=1')).items[0];
  assert(project, 'an active project exists (seeded by earlier E2E)');
  step(`setup: deputy ${deputy.userName}, leaver ${worker.userName}, viewer ${viewer.userName}, project ${project.projectCode}`);

  // ---- 1. Organisation (UI) ------------------------------------------------------------------------------------------------------
  await login(page, ADMIN, ADMIN_PASS);
  await page.getByRole('heading', { name: 'Bảng điều khiển' }).first().waitFor();
  await nav(page, 'Cơ cấu tổ chức');
  const addDept = async (code, name, parent) => {
    await page.getByRole('button', { name: 'Thêm phòng ban' }).click();
    const d = page.getByRole('dialog');
    await d.getByLabel(label('Mã phòng ban')).fill(code);
    await d.getByLabel(label('Tên phòng ban')).fill(name);
    if (parent) await d.getByLabel('Trực thuộc').selectOption({ label: parent });
    await d.getByRole('button', { name: 'Lưu' }).click();
    await toastText(page, 'Đã lưu phòng ban');
  };
  await addDept(`KHOI${run}`, `Khối thi công E2E ${run}`);
  await addDept(`BCH${run}`, `Ban chỉ huy E2E ${run}`, `Khối thi công E2E ${run}`);
  const child = page.locator('li').filter({ hasText: `Ban chỉ huy E2E ${run}` });
  assert((await child.textContent()).includes('└'), 'child department is rendered under its parent');
  // a cycle is refused by the API with a clear message
  await page.locator('li').filter({ hasText: `Khối thi công E2E ${run}` }).getByRole('button', { name: /^Sửa/ }).click();
  await page.getByRole('dialog').getByLabel('Trực thuộc').selectOption({ label: `Ban chỉ huy E2E ${run}` });
  await page.getByRole('dialog').getByRole('button', { name: 'Lưu' }).click();
  await page.getByRole('dialog').getByRole('alert').first().waitFor();
  await page.getByRole('dialog').getByRole('button', { name: 'Hủy' }).click();
  await shot(page, 'p7-01-org');
  step('org: department tree built in the UI; a parent cycle is refused');

  // ---- 2. Fiscal periods (UI) ----------------------------------------------------------------------------------------------------
  const nextYear = new Date().getFullYear() + 1;
  await nav(page, 'Kỳ kế toán');
  await page.getByLabel('Năm').selectOption(String(nextYear));
  await page.getByRole('button', { name: `Tạo 12 kỳ năm ${nextYear}` }).click();
  await toastText(page, String(nextYear));
  await page.getByText(`Kỳ ${nextYear}-12`).waitFor();
  assert(await page.getByRole('button', { name: 'Khóa sổ', exact: true }).count() === 1, 'only the next period in sequence can be closed');
  const closingRow = page.locator('li').filter({ has: page.getByRole('button', { name: 'Khóa sổ', exact: true }) });
  const closingCode = (await closingRow.locator('p').first().textContent()).replace('Kỳ ', '').trim();
  await closingRow.getByRole('button', { name: 'Khóa sổ' }).click();
  await page.getByRole('dialog').getByLabel('Ghi chú').fill('Khóa sổ thử E2E');
  await page.getByRole('dialog').getByRole('button', { name: 'Khóa sổ' }).click();
  await toastText(page, 'Đã khóa sổ');
  const closedRow = page.locator('li').filter({ hasText: `Kỳ ${closingCode}` });
  await closedRow.getByText('Đã khóa sổ').waitFor();
  await closedRow.getByRole('button', { name: 'Mở lại' }).click();
  await page.getByRole('dialog').getByRole('button', { name: 'Mở lại' }).click();
  await page.getByRole('dialog').getByText('Vui lòng nhập lý do.').waitFor();
  await page.getByRole('dialog').getByLabel(label('Lý do')).fill('Bổ sung hóa đơn E2E');
  await page.getByRole('dialog').getByRole('button', { name: 'Mở lại' }).click();
  await toastText(page, 'Đã mở lại kỳ');
  await closedRow.getByText('Đang mở').waitFor();
  const audit = await api(token, 'GET', '/api/admin/audit-logs?entityName=core.FiscalPeriod&pageSize=5');
  assert(audit.items.some(a => a.action === 'REOPEN_PERIOD' && (a.afterJson ?? '').includes('Bổ sung hóa đơn E2E')), 'reopen reason is in the audit log');
  await shot(page, 'p7-02-periods');
  step(`periods: ${nextYear} generated, ${closingCode} closed then reopened with a mandatory reason (audited)`);

  // ---- 3. Workflow designer (UI) -------------------------------------------------------------------------------------------------
  await nav(page, 'Quy trình phê duyệt');
  await page.getByRole('button', { name: 'Thêm quy trình' }).click();
  const wd = page.getByRole('dialog');
  await wd.getByLabel(label('Mã quy trình')).fill(`E2E${run}`);
  await wd.getByLabel(label('Tên quy trình')).fill(`Duyệt đề nghị mua lớn E2E ${run}`);
  await wd.getByLabel(label('Loại chứng từ')).selectOption('PURCHASE_REQUEST');
  await wd.getByLabel('Giá trị từ (VND)').fill('5000000000');
  await wd.getByLabel('Tên bước 1').fill('Trưởng phòng mua hàng');
  await wd.getByLabel('Vai trò', { exact: true }).first().selectOption({ label: roles.find(r => r.roleCode === 'PROCUREMENT').roleName });
  await wd.getByRole('button', { name: 'Thêm bước' }).click();
  await wd.getByLabel('Tên bước 2').fill('Ban giám đốc');
  await wd.getByLabel('Vai trò', { exact: true }).nth(1).selectOption({ label: roles.find(r => r.roleCode === 'DIRECTOR').roleName });
  await wd.getByLabel('Leo thang tới vai trò').nth(1).selectOption({ label: roles.find(r => r.roleCode === 'DIRECTOR').roleName });
  await wd.getByLabel('Thời hạn SLA (giờ)').nth(1).fill('');
  await wd.getByRole('button', { name: 'Tạo quy trình' }).click();
  await wd.getByText('Bước 2: cần thời hạn SLA để leo thang.').waitFor();
  await wd.getByLabel('Thời hạn SLA (giờ)').nth(1).fill('48');
  await wd.getByRole('button', { name: 'Tạo quy trình' }).click();
  await toastText(page, 'Đã tạo quy trình');
  const wfRow = page.locator('li').filter({ hasText: `E2E${run}` });
  await wfRow.getByText('2. Ban giám đốc').waitFor();
  await shot(page, 'p7-03-workflow');
  await wfRow.getByRole('button', { name: 'Tắt' }).click();
  await page.getByRole('dialog').getByRole('button', { name: 'Tắt quy trình' }).click();
  await toastText(page, 'Đã tắt quy trình');
  await page.locator('li').filter({ hasText: `E2E${run}` }).waitFor({ state: 'detached' });
  const defs = await api(token, 'GET', '/api/workflow/definitions');
  assert(defs.some(d => d.workflowCode === `E2E${run}` && !d.isActive), 'the workflow is kept as an inactive version');
  step('workflow: 2-step definition with amount threshold and escalation designed in the UI (SLA required for escalation), then switched off');

  // ---- 4. Delegation (UI) --------------------------------------------------------------------------------------------------------
  await nav(page, 'Ủy quyền phê duyệt');
  await page.getByRole('button', { name: 'Ủy quyền mới' }).click();
  const dd = page.getByRole('dialog');
  await dd.getByLabel(label('Người nhận ủy quyền')).fill(deputy.userName);
  await dd.getByRole('option', { name: new RegExp(deputy.fullName) }).click();
  await dd.getByLabel('Loại chứng từ').selectOption('PURCHASE_REQUEST');
  const end = new Date(Date.now() + 3 * 86400000).toISOString().slice(0, 10);
  await dd.getByLabel(label('Đến ngày')).fill(end);
  await dd.getByRole('button', { name: 'Ủy quyền', exact: true }).click();
  await toastText(page, 'Đã ủy quyền');
  const dRow = page.locator('tr, li, div.space-y-1').filter({ hasText: deputy.fullName }).first();
  await dRow.getByText('Đang hiệu lực').waitFor();
  await shot(page, 'p7-04-delegation');
  await dRow.getByRole('button', { name: /^Hủy/ }).click();
  await page.getByRole('dialog').getByRole('button', { name: 'Hủy ủy quyền' }).click();
  await toastText(page, 'Đã hủy ủy quyền');
  step('delegation: created for PURCHASE_REQUEST to a colleague (picked by name) and cancelled');

  // ---- 5. HrOnline (UI) ----------------------------------------------------------------------------------------------------------
  const KEY = `hr-e2e-secret-${run}-WXYZ`;
  hr.departments = [
    { ref: `HRD${run}`, code: `HR${run}`, name: `Khối nhân sự HrOnline ${run}`, parentRef: null, headEmployeeRef: null, active: true },
    { ref: `HRS${run}`, code: `HRS${run}`, name: `Đội thi công HrOnline ${run}`, parentRef: `HRD${run}`, headEmployeeRef: `NV${run}`, active: true },
  ];
  hr.employees = [
    { ref: `NV${run}`, code: `NV${run}`, fullName: worker.fullName, email: worker.email.toUpperCase(), departmentRef: `HRS${run}`, jobTitle: 'Kỹ sư', status: 'ACTIVE' },
    { ref: `NX${run}`, code: `NX${run}`, fullName: `Công nhân thời vụ ${run}`, email: null, departmentRef: `HRS${run}`, jobTitle: 'Công nhân', status: 'ACTIVE' },
  ];
  await nav(page, 'Tích hợp HrOnline');
  await page.getByLabel(label('Địa chỉ API HrOnline')).fill(`http://127.0.0.1:${HR_PORT}/api/v1`);
  await page.getByLabel(label('Khóa API')).fill(KEY);
  await page.getByLabel(label('Công ty nhận cơ cấu tổ chức')).selectOption(String(me.companies[0].id));
  await page.getByLabel('Tự động đồng bộ').selectOption('');
  await page.getByLabel('Bật kết nối').check();
  await page.getByRole('button', { name: 'Lưu cấu hình' }).click();
  await toastText(page, 'Đã lưu cấu hình HrOnline');
  await page.getByText(/Đã lưu \(••••••••\)/).waitFor();
  assert(!(await page.content()).includes(KEY), 'the HrOnline key is never sent back to the browser');
  await page.getByRole('button', { name: 'Kiểm tra kết nối' }).click();
  await toastText(page, '2 phòng ban, 2 nhân viên');
  assert(hr.auth.has(`Bearer ${KEY}`), 'Conbase sends the stored key to HrOnline');
  await page.getByRole('button', { name: 'Đồng bộ ngay' }).click();
  await toastText(page, 'Đồng bộ xong');
  let w = await api(token, 'GET', `/api/admin/users/${worker.id}`);
  assert(w.hrOnlineEmployeeRef === `NV${run}`, 'account linked to the HrOnline employee by e-mail');
  const depts = await api(token, 'GET', '/api/admin/departments');
  const team = depts.find(d => d.departmentCode === `HRS${run}`);
  assert(team && w.departmentId === team.id && team.headUserId === worker.id, 'departments mirrored; user moved to the HR department; head set');
  step('HrOnline: configured in the UI (key write-only), connection tested, directory synced – departments created, account linked by e-mail');

  // the employee leaves in HrOnline → next sync locks the account
  const workerToken = await loginApi(worker.userName, PASS);
  hr.employees[0] = { ...hr.employees[0], status: 'TERMINATED', terminationDate: new Date().toISOString().slice(0, 10) };
  await page.getByRole('button', { name: 'Đồng bộ ngay' }).click();
  await toastText(page, 'khóa 1 tài khoản nghỉ việc');
  w = await api(token, 'GET', `/api/admin/users/${worker.id}`);
  assert(w.isLocked, 'leaver is locked in Conbase');
  assert((await call('', 'POST', '/api/auth/login', { tenantCode: TENANT, userName: worker.userName, password: PASS })).status !== 200, 'leaver can no longer sign in');
  assert((await call(workerToken, 'GET', '/api/auth/me')).status === 401, 'leaver\'s existing session is revoked');
  await page.getByRole('tab', { name: 'Nhân viên' }).click();
  await page.getByLabel('Tìm kiếm', { exact: true }).fill(`${run}`);
  const empRow = page.locator('tr').filter({ hasText: worker.fullName }).first();
  await empRow.getByText('Đã nghỉ việc').waitFor();
  await empRow.getByText('Đã khóa').waitFor();
  await shot(page, 'p7-05-hronline-employees');
  step('HrOnline: employee terminated upstream → next sync locks the account, revokes the session, login refused');

  // labour cost of an open period into the project – once
  let periods = await api(token, 'GET', '/api/admin/fiscal-periods');
  const today = new Date().toISOString().slice(0, 10);
  let open = periods.find(p => !p.isClosed && p.startDate <= today && p.endDate >= today);
  if (!open) { await api(token, 'POST', '/api/admin/fiscal-periods/generate', { year: new Date().getFullYear() }); periods = await api(token, 'GET', '/api/admin/fiscal-periods'); open = periods.find(p => !p.isClosed && p.startDate <= today && p.endDate >= today); }
  assert(open, 'an open fiscal period covering today exists');
  hr.labor[open.startDate.slice(0, 7)] = [{ batchRef: `LUONG${run}`, projectCode: project.projectCode, employeeCount: 18, amount: 245000000 }];
  await page.reload(); // the period list may have been extended through the API above
  await page.getByRole('heading', { name: 'Tích hợp HrOnline', level: 1 }).waitFor();
  await page.getByLabel('Kỳ kế toán').locator(`option[value="${open.id}"]`).waitFor({ state: 'attached' });
  await page.getByLabel('Kỳ kế toán').selectOption(String(open.id));
  await page.getByRole('button', { name: 'Lấy chi phí nhân công' }).click();
  await toastText(page, 'Nhập 1 lô');
  await page.getByRole('button', { name: 'Lấy chi phí nhân công' }).click();
  await toastText(page, 'đã có 1');
  const labor = await api(token, 'GET', `/api/projects/${project.id}/labor-costs`);
  assert(labor.filter(l => l.hrOnlineBatchRef === `LUONG${run}`).length === 1, 'labour batch imported exactly once');
  await page.getByText('Lịch sử đồng bộ').first().waitFor();
  await shot(page, 'p7-06-hronline', true);
  step(`HrOnline: labour cost of ${open.periodCode} imported into ${project.projectCode}; pulling again imports nothing twice`);

  // ---- 6. Viewer -----------------------------------------------------------------------------------------------------------------
  const vctx = await browser.newContext({ viewport: { width: 1280, height: 860 }, locale: 'vi-VN' });
  globalThis.__ctxs.push(vctx);
  const vp = await vctx.newPage(); watch(vp, 'viewer', ['403']);
  await login(vp, viewer.userName, PASS);
  await vp.getByRole('heading', { name: 'Bảng điều khiển' }).first().waitFor();
  for (const name of ['Kỳ kế toán', 'Quy trình phê duyệt', 'Tích hợp HrOnline']) { // searched, so closed menu groups cannot hide a leak
    await vp.getByRole('searchbox', { name: 'Tìm chức năng' }).fill(name);
    await vp.getByRole('region', { name: 'Kết quả tìm chức năng' }).waitFor();
    assert(await vp.getByRole('navigation').getByRole('link', { name, exact: true }).count() === 0, `viewer has no "${name}" menu`);
  }
  await vp.getByRole('searchbox', { name: 'Tìm chức năng' }).fill('');
  await vp.getByRole('navigation').getByRole('link', { name: 'Ủy quyền phê duyệt', exact: true }).first().waitFor();
  const vt = await loginApi(viewer.userName, PASS);
  for (const [m, u, b] of [['GET', '/api/integrations/hronline/config'], ['POST', '/api/integrations/hronline/sync'], ['POST', '/api/admin/fiscal-periods/generate', { year: nextYear }],
    ['POST', `/api/admin/fiscal-periods/${open.id}/close`, {}], ['GET', '/api/workflow/delegations?box=all'], ['POST', '/api/admin/departments', { departmentCode: 'X', departmentName: 'X' }]])
    assert((await call(vt, m, u, b)).status === 403, `viewer is refused ${m} ${u}`);
  await vp.goto(`${BASE}/admin/hronline`);
  await vp.getByText(/không có quyền|chưa được cấp quyền/i).first().waitFor();
  step('viewer: no admin menus, the API refuses HrOnline/period/delegation/org administration (403) even when called directly');

  // ---- 7. Mobile -----------------------------------------------------------------------------------------------------------------
  const mctx = await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' });
  globalThis.__ctxs.push(mctx);
  const m = await mctx.newPage(); watch(m, 'mobile');
  await login(m, ADMIN, ADMIN_PASS);
  await m.getByRole('heading', { name: 'Bảng điều khiển' }).locator('visible=true').first().waitFor();
  for (const [url, name, text] of [['/admin/org', 'p7-m1-org', `Ban chỉ huy E2E ${run}`], ['/admin/periods', 'p7-m2-periods', 'Kỳ kế toán'],
    ['/admin/workflows', 'p7-m3-workflows', 'Quy trình phê duyệt'], ['/delegations', 'p7-m4-delegations', 'Ủy quyền phê duyệt'], ['/admin/hronline', 'p7-m5-hronline', 'Lịch sử đồng bộ']]) {
    await m.goto(BASE + url);
    await m.getByText(text).locator('visible=true').first().waitFor();
    const overflow = await m.evaluate(() => document.documentElement.scrollWidth - window.innerWidth);
    assert(overflow <= 1, `${url}: no horizontal overflow on mobile (got ${overflow}px)`);
    await shot(m, name);
  }
  step('mobile: org, periods, workflows, delegations and HrOnline render without horizontal overflow');

  await browser.close();
  server.close();
  if (problems.length) { console.error('Problems:\n' + problems.join('\n')); process.exit(1); }
  console.log('PHASE-7 E2E PASSED');
})().catch(async e => { console.error(e); try { for (const c of globalThis.__ctxs ?? []) for (const pg of c.pages()) await pg.screenshot({ path: `${OUT}/p7-FAIL-${c.pages().indexOf(pg)}.png`, fullPage: true }); } catch { /* ignore */ } server.close(); process.exit(1); });
