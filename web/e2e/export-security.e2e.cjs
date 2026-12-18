/*
 * Export control / DLP end-to-end (docs/26-export-security.md) against a running stack (API + web):
 *   BASE_URL=http://localhost:5173 ADMIN_USER=admin ADMIN_PASS=... node e2e/export-security.e2e.cjs
 * Desktop (admin):
 *   1. Bảo mật → Chính sách xuất tài liệu: creates a DENY policy for the partner list (module PARTNER) through the form.
 *   2. Đối tác → "Xuất Excel" is refused (403 EXPORT_DENIED) and the server message is shown; no file is downloaded.
 *   3. The policy is edited to REQUIRE_APPROVAL (new version, history shows v1 + v2); the export now opens the "approval requested" notice.
 *   4. A director (created through the API) approves the request in the workflow engine; the next export downloads the file once,
 *      with the pipeline headers.
 *   5. Bảo mật → Lịch sử xuất tài liệu shows the DENIED, PENDING_APPROVAL and SUCCESS rows, the detail dialog and the approvals tab.
 *   6. The policy is deleted through the UI (cleanup).
 * Mobile: both screens render without horizontal overflow.
 * Fails on console errors, unexpected 4xx/5xx or mobile overflow; screenshots to e2e/screenshots/.
 */
const { chromium, devices } = require('playwright');
const fs = require('fs');
const path = require('path');

const BASE = process.env.BASE_URL || 'http://localhost:5173';
const TENANT = process.env.TENANT || 'DEMO';
const ADMIN = process.env.ADMIN_USER || 'admin';
const ADMIN_PASS = process.env.ADMIN_PASS || 'Admin@123456';
const OUT = process.env.SHOTS || path.join(__dirname, 'screenshots');
const NEW_PASS = 'ExpSec#E2E12345';
const run = Date.now().toString().slice(-6);
fs.mkdirSync(OUT, { recursive: true });

const problems = [];
/** `allow`: [status, url part] pairs the scenario provokes on purpose (refused exports). */
function watch(page, tag, allow) {
  page.on('console', m => {
    if (m.type() !== 'error' || /status of 4\d\d/.test(m.text())) return;
    problems.push(`[${tag}] console: ${m.text()}`);
  });
  page.on('response', r => {
    if (r.status() === 401 && r.url().endsWith('/api/auth/refresh') && new URL(page.url()).pathname === '/login') return;
    if (r.status() < 400 || !r.url().includes('/api/')) return;
    if (allow.some(([s, part]) => s === r.status() && r.url().includes(part))) return;
    problems.push(`[${tag}] unexpected ${r.status()} ${r.request().method()} ${r.url()}`);
  });
  page.on('pageerror', e => problems.push(`[${tag}] pageerror: ${e.message}`));
}
const step = s => console.log(`✔ ${s}`);
const shot = (p, name) => p.screenshot({ path: `${OUT}/${name}.png`, fullPage: true });
const assert = (c, msg) => { if (!c) throw new Error(`ASSERT: ${msg}`); };
const sleep = ms => new Promise(r => setTimeout(r, ms));

async function call(token, method, url, body, tries = 0) {
  const r = await fetch(BASE + url, {
    method, headers: { 'Content-Type': 'application/json', ...(token ? { Authorization: `Bearer ${token}` } : {}) },
    body: body ? JSON.stringify(body) : undefined,
  });
  if (r.status === 429 && tries < 3) { await sleep(Number(r.headers.get('retry-after') || 30) * 1000); return call(token, method, url, body, tries + 1); }
  return r;
}
async function api(token, method, url, body) {
  const r = await call(token, method, url, body);
  const json = await r.json().catch(() => null);
  if (r.status >= 300) throw new Error(`${method} ${url} → ${r.status} ${JSON.stringify(json?.error)}`);
  return json.data;
}
const loginApi = async (user, pass) => (await api('', 'POST', '/api/auth/login', { tenantCode: TENANT, userName: user, password: pass })).accessToken;

async function login(page, user, pass) {
  await page.goto(`${BASE}/login`);
  await page.getByLabel('Tên đăng nhập').fill(user);
  await page.getByLabel(/^Mật khẩu\*?$/).fill(pass);
  await page.getByRole('button', { name: 'Đăng nhập' }).click();
  await page.getByRole('heading', { name: 'Bảng điều khiển' }).locator('visible=true').first().waitFor();
}
async function noOverflow(page, what) {
  const o = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
  assert(o <= 1, `${what}: no horizontal overflow on mobile (overflow ${o}px)`);
}
/** Clicks "Xuất Excel" on the partner list and returns the export response. */
async function exportPartners(page) {
  const [res] = await Promise.all([
    page.waitForResponse(r => r.url().includes('/api/partners/export') && r.request().method() === 'GET', { timeout: 30000 }),
    page.getByRole('button', { name: 'Xuất Excel' }).click(),
  ]);
  return res;
}

(async () => {
  // ---------- seed: a director who approves export requests (the workflow engine's default EXPORT_REQUEST step)
  const token = await loginApi(ADMIN, ADMIN_PASS);
  const me = await api(token, 'GET', '/api/auth/me');
  const roles = await api(token, 'GET', '/api/admin/roles');
  const dirName = `gdxuat${run}`;
  const dir = await api(token, 'POST', '/api/admin/users', { userName: dirName, fullName: `Giám đốc duyệt xuất ${run}`, email: `${dirName}@example.vn`, phone: null,
    password: 'Temp#Pass12345', userType: 'INTERNAL', partnerId: null, departmentId: null, hrOnlineEmployeeRef: null, companyIds: me.companies.map(c => c.id) });
  await api(token, 'POST', `/api/admin/users/${dir.id}/roles`, { roleId: roles.find(r => r.roleCode === 'DIRECTOR').id, scopeType: 'TENANT', companyId: null,
    branchId: null, departmentId: null, projectId: null, validFrom: null, validTo: null });
  await api(await loginApi(dirName, 'Temp#Pass12345'), 'POST', '/api/auth/change-password', { currentPassword: 'Temp#Pass12345', newPassword: NEW_PASS });
  const dirToken = await loginApi(dirName, NEW_PASS);
  // leftovers of an interrupted earlier run would change the scenario
  for (const p of await api(token, 'GET', '/api/security/exports/policies'))
    if (p.policyName.startsWith('Đối tác – E2E')) await api(token, 'DELETE', `/api/security/exports/policies/${p.id}?rowVersion=${encodeURIComponent(p.rowVersion)}`);
  for (const a of (await api(token, 'GET', '/api/security/exports/approvals?box=mine&pageSize=100')).items)
    if (a.status === 'PENDING' && a.module === 'PARTNER' && a.workflowInstanceId)
      await api(token, 'POST', `/api/workflow/instances/${a.workflowInstanceId}/cancel`, { comment: 'Dọn dữ liệu E2E' });
  step(`seeded approver ${dirName}`);

  const policyName = `Đối tác – E2E ${run}`;
  const browser = await chromium.launch();
  try {
    // ---------- desktop
    const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, acceptDownloads: true });
    const page = await ctx.newPage();
    watch(page, 'desktop', [[403, '/api/partners/export'], [422, '/api/partners/export']]);
    await login(page, ADMIN, ADMIN_PASS);

    // 1. deny policy through the form
    await page.goto(`${BASE}/security/export-policies`);
    await page.getByRole('heading', { name: 'Chính sách xuất tài liệu' }).waitFor();
    await page.getByRole('button', { name: 'Thêm quy tắc' }).click();
    const dlg = page.getByRole('dialog');
    await dlg.getByLabel(/Tên quy tắc/).fill(policyName);
    await dlg.getByLabel(/Hành động/).selectOption('DENY');
    await dlg.getByLabel('Phân hệ').selectOption('PARTNER');
    await dlg.getByLabel(/Loại tài liệu/).fill('PARTNER_LIST');
    await dlg.getByRole('button', { name: 'Lưu' }).click();
    await dlg.waitFor({ state: 'detached' });
    const card = page.getByRole('listitem').filter({ hasText: policyName });
    await card.getByText('Chặn xuất').waitFor();
    await shot(page, 'export-security-desktop-policies');
    step('DENY policy created through the policy screen');

    // 2. the real export is refused
    await page.goto(`${BASE}/partners`);
    await page.getByRole('heading', { name: 'Chủ đầu tư & đối tác' }).waitFor();
    let downloaded = false;
    page.on('download', () => { downloaded = true; });
    let res = await exportPartners(page);
    assert(res.status() === 403, `deny: 403 (got ${res.status()})`);
    assert((await res.json()).error.code === 'EXPORT_DENIED', 'deny: EXPORT_DENIED');
    await page.getByText(/không cho phép|bị chặn|Chính sách/i).first().waitFor();
    await shot(page, 'export-security-desktop-denied');
    assert(!downloaded, 'deny: nothing downloaded');
    step('partner export refused with EXPORT_DENIED and the server message shown');

    // 3. edit → approval required (version 2)
    await page.goto(`${BASE}/security/export-policies`);
    await card.getByRole('button', { name: 'Sửa' }).click();
    await dlg.getByLabel(/Hành động/).selectOption('REQUIRE_APPROVAL');
    await dlg.getByRole('button', { name: 'Lưu' }).click();
    await dlg.waitFor({ state: 'detached' });
    await card.getByText('Yêu cầu phê duyệt').waitFor();
    await card.getByText(/Phiên bản 2/).waitFor();
    await card.getByRole('button', { name: 'Lịch sử' }).click();
    await dlg.getByText('Phiên bản 1').waitFor();
    await dlg.getByText('Phiên bản 2').waitFor();
    await shot(page, 'export-security-desktop-history');
    await page.keyboard.press('Escape');
    step('policy changed to REQUIRE_APPROVAL; history shows versions 1 and 2');

    await page.goto(`${BASE}/partners`);
    await page.getByRole('heading', { name: 'Chủ đầu tư & đối tác' }).waitFor();
    res = await exportPartners(page);
    assert(res.status() === 422, `approval: 422 (got ${res.status()})`);
    const body = await res.json();
    assert(body.error.code === 'EXPORT_APPROVAL_REQUIRED', 'approval: EXPORT_APPROVAL_REQUIRED');
    const requestNo = body.error.details.requestNo[0];
    const notice = page.getByRole('dialog', { name: 'Đã gửi yêu cầu phê duyệt xuất tài liệu' });
    await notice.getByText(requestNo, { exact: true }).waitFor();
    await shot(page, 'export-security-desktop-approval-notice');
    await notice.getByRole('button', { name: 'Đã hiểu' }).click();
    assert(!downloaded, 'approval: nothing downloaded yet');
    step(`approval requested (${requestNo}) – notice shown, no file`);

    // 4. the director approves in the workflow engine; one download follows
    const instanceId = Number(body.error.details.workflowInstanceId?.[0] ?? 0)
      || (await api(token, 'GET', '/api/security/exports/approvals?box=mine&pageSize=50')).items.find(a => a.requestNo === requestNo).workflowInstanceId;
    const tasks = await api(dirToken, 'GET', '/api/workflow/tasks?pageSize=200');
    const task = tasks.items.find(t => t.instanceId === instanceId);
    assert(task, 'director has the approval task');
    await api(dirToken, 'POST', `/api/workflow/tasks/${task.taskId}/act`, { action: 'APPROVE', comment: 'Đồng ý (E2E)' });
    const [okRes, dl] = await Promise.all([
      page.waitForResponse(r => r.url().includes('/api/partners/export') && r.request().method() === 'GET', { timeout: 30000 }),
      page.waitForEvent('download', { timeout: 30000 }),
      page.getByRole('button', { name: 'Xuất Excel' }).click(),
    ]);
    const h = okRes.headers();
    assert(okRes.status() === 200 && h['x-export-audit-id'] && /no-store/.test(h['cache-control'] || ''), 'approved export: 200 with pipeline headers');
    const file = path.join(OUT, `dl-${run}-${dl.suggestedFilename()}`);
    await dl.saveAs(file);
    const bytes = fs.readFileSync(file);
    assert(bytes[0] === 0x50 && bytes[1] === 0x4b, 'approved export: an XLSX file');
    step(`approved export downloaded once (audit #${h['x-export-audit-id']})`);

    // 5. export log
    await page.goto(`${BASE}/security/export-log`);
    await page.getByRole('heading', { name: 'Lịch sử xuất tài liệu' }).waitFor();
    await page.getByLabel('Phân hệ').selectOption('PARTNER');
    const table = page.locator('table');
    await table.getByText('Bị từ chối').first().waitFor();
    await table.getByText('Chờ phê duyệt').first().waitFor();
    await table.getByText('Thành công').first().waitFor();
    await shot(page, 'export-security-desktop-log');
    await table.locator('tbody tr').first().click();
    const detail = page.getByRole('dialog', { name: 'Chi tiết lượt xuất' });
    await detail.getByText('SHA-256').waitFor();
    await shot(page, 'export-security-desktop-log-detail');
    await page.keyboard.press('Escape');
    await page.getByRole('tab', { name: 'Yêu cầu phê duyệt' }).click();
    const approvalRow = page.locator('table tbody tr').filter({ hasText: requestNo });
    await approvalRow.getByText('Đã duyệt').waitFor();
    await approvalRow.getByText(/Đã dùng/).waitFor();
    await shot(page, 'export-security-desktop-approvals');
    step('export log shows denied, pending and successful attempts; the request is approved and used');

    // 6. cleanup through the UI
    await page.goto(`${BASE}/security/export-policies`);
    await card.getByRole('button', { name: /^Xóa/ }).click();
    await page.getByRole('dialog', { name: 'Xóa quy tắc?' }).getByRole('button', { name: 'Xóa' }).click();
    await card.waitFor({ state: 'detached' });
    step('policy deleted');
    await ctx.close();

    // ---------- mobile
    const mctx = await browser.newContext({ ...devices['iPhone 13'] });
    const m = await mctx.newPage();
    watch(m, 'mobile', []);
    await login(m, ADMIN, ADMIN_PASS);
    await m.goto(`${BASE}/security/export-log`);
    await m.getByRole('heading', { name: 'Lịch sử xuất tài liệu' }).waitFor();
    await m.getByText(/lượt$/).first().waitFor();
    await m.getByText('Thành công').locator('visible=true').first().waitFor();
    await noOverflow(m, 'export log');
    await shot(m, 'export-security-mobile-log');
    await m.goto(`${BASE}/security/export-policies?tab=classifications`);
    await m.getByRole('heading', { name: 'Chính sách xuất tài liệu' }).waitFor();
    await m.getByRole('button', { name: 'Thêm phân loại' }).waitFor();
    await noOverflow(m, 'export policies');
    await m.getByRole('button', { name: 'Thêm phân loại' }).click();
    await m.getByRole('dialog').getByLabel(/Phân hệ/).selectOption('SECURITY');
    await m.getByRole('dialog').getByLabel(/Loại tài liệu/).fill('EXPORT_AUDIT_LOG');
    await m.getByRole('dialog').getByText(/Lịch sử xuất tài liệu: đề xuất Mật/).waitFor();
    await shot(m, 'export-security-mobile-classification-form');
    await m.keyboard.press('Escape');
    await noOverflow(m, 'classification form');
    step('mobile: export log and policy screens without horizontal overflow');
    await mctx.close();
  } finally {
    await browser.close();
  }

  if (problems.length) {
    console.error('Problems:\n' + problems.join('\n'));
    process.exit(1);
  }
  console.log('export-security e2e passed');
})().catch(e => { console.error(e); console.error(problems.join('\n')); process.exit(1); });
