/*
 * Expense payment request ("phiếu yêu cầu thanh toán chi phí") against a running stack (API + web). No mocks.
 *   BASE_URL=http://localhost:5173 TENANT=DEMO ADMIN_USER=admin ADMIN_PASS=... node e2e/expense-requests.e2e.cjs
 * Electricity bill of a project written in the UI → submitted → approved by a director → EXPENSE payable + project cost;
 * the same bill cannot be requested again nor recorded as a supplier invoice. Desktop + mobile; fails on console errors, 5xx or overflow.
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
const NEW_PASS = 'Gd#Expense12345';
fs.mkdirSync(OUT, { recursive: true });

const problems = [];
function watch(page, tag) {
  page.on('console', m => { if (m.type() === 'error') problems.push(`[${tag}] console: ${m.text()}`); });
  page.on('pageerror', e => problems.push(`[${tag}] pageerror: ${e.message}`));
  page.on('response', r => { if (r.status() >= 500) problems.push(`[${tag}] ${r.status()} ${r.url()}`); });
}
const step = s => console.log(`✔ ${s}`);
const shot = (p, name, full = false) => p.screenshot({ path: `${OUT}/${name}.png`, fullPage: full });
const assert = (c, msg) => { if (!c) throw new Error(`ASSERT: ${msg}`); };
async function login(page) {
  await page.goto(`${BASE}/login`);
  await page.getByLabel('Mã doanh nghiệp').fill(TENANT);
  await page.getByLabel('Tên đăng nhập').fill(ADMIN);
  await page.getByLabel(/^Mật khẩu\*?$/).fill(ADMIN_PASS);
  await page.getByRole('button', { name: 'Đăng nhập' }).click();
  await page.getByRole('heading', { name: 'Bảng điều khiển' }).waitFor();
}
async function call(token, method, url, body) {
  const r = await fetch(BASE + url, { method, headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${token}` }, body: body ? JSON.stringify(body) : undefined });
  return { status: r.status, json: await r.json().catch(() => null) };
}
async function api(token, method, url, body) {
  const { status, json } = await call(token, method, url, body);
  if (status >= 300) throw new Error(`${method} ${url} → ${status} ${JSON.stringify(json?.error)}`);
  return json.data;
}
async function pick(page, label, text) {
  await page.getByRole('combobox', { name: label }).fill(text);
  await page.getByRole('option', { name: new RegExp(text) }).first().click();
}
const loginApi = async (user, pass) => (await api('', 'POST', '/api/auth/login', { tenantCode: TENANT, userName: user, password: pass })).accessToken;
async function approve(dirToken, instanceId) {
  const tasks = await api(dirToken, 'GET', '/api/workflow/tasks?pageSize=200');
  const t = tasks.items.find(x => x.instanceId === instanceId);
  assert(t, `director has a task for instance ${instanceId}`);
  await api(dirToken, 'POST', `/api/workflow/tasks/${t.taskId}/act`, { action: 'APPROVE', comment: 'Đồng ý (E2E)' });
}

(async () => {
  const token = await loginApi(ADMIN, ADMIN_PASS);
  const investor = await api(token, 'POST', '/api/partners', { partnerName: `CĐT Chi phí E2E ${run}`, partnerType: 'ORGANIZATION', isInvestor: true, isCustomer: true, status: 'ACTIVE', email: `cp${run}@example.vn` });
  const project = await api(token, 'POST', '/api/projects', { projectName: `Chi phí E2E ${run}`, investorPartnerId: investor.id, contractValue: 5e9, budgetAmount: 4e9, currencyCode: 'VND', startDate: '2026-12-01', plannedEndDate: '2027-12-31' });
  const power = await api(token, 'POST', '/api/partners', { partnerName: `Điện lực E2E ${run}`, partnerType: 'ORGANIZATION', isSupplier: true, status: 'ACTIVE' });
  const roles = await api(token, 'GET', '/api/admin/roles');
  const companies = (await api(token, 'GET', '/api/auth/me')).companies.map(c => c.id);
  const dirName = `gdcp${run}`;
  const dirUser = await api(token, 'POST', '/api/admin/users', { userName: dirName, fullName: 'Giám đốc E2E chi phí', email: `${dirName}@example.vn`, phone: null, password: 'Temp#Pass12345', userType: 'INTERNAL', partnerId: null, departmentId: null, hrOnlineEmployeeRef: null, companyIds: companies });
  await api(token, 'POST', `/api/admin/users/${dirUser.id}/roles`, { roleId: roles.find(r => r.roleCode === 'DIRECTOR').id, scopeType: 'TENANT', companyId: null, branchId: null, departmentId: null, projectId: null, validFrom: null, validTo: null });
  const t0 = await loginApi(dirName, 'Temp#Pass12345');
  await api(t0, 'POST', '/api/auth/change-password', { currentPassword: 'Temp#Pass12345', newPassword: NEW_PASS });
  const dir = await loginApi(dirName, NEW_PASS);
  const bill = `E2E${run}`;
  step(`setup: project ${project.projectCode}, payee ${power.partnerName}, director ${dirName}`);

  const browser = await chromium.launch();
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, deviceScaleFactor: 1, locale: 'vi-VN' });
  const page = await ctx.newPage(); watch(page, 'desktop');
  await login(page);
  await page.getByRole('searchbox', { name: 'Tìm chức năng' }).fill('Phiếu yêu cầu thanh toán chi phí');
  await page.getByRole('region', { name: 'Kết quả tìm chức năng' }).getByRole('link', { name: 'Phiếu yêu cầu thanh toán chi phí', exact: true }).click();
  await page.getByRole('heading', { name: 'Phiếu yêu cầu thanh toán chi phí' }).waitFor();
  await page.getByRole('button', { name: 'Lập phiếu' }).click();
  await page.getByRole('heading', { name: 'Lập phiếu yêu cầu thanh toán chi phí' }).waitFor();
  // validation before anything is sent
  await page.getByRole('button', { name: 'Lưu nháp' }).click();
  await page.getByText('Chọn đơn vị nhận tiền.').waitFor();
  await pick(page, 'Dự án', project.projectCode);
  await pick(page, 'Đơn vị nhận tiền', `Điện lực E2E ${run}`);
  await page.getByLabel('Loại chi phí').selectOption('ELECTRICITY');
  await page.getByLabel('Nội dung').fill('Tiền điện công trường tháng 11');
  await page.getByLabel('Số hóa đơn').fill(bill);
  await page.getByLabel('Trước thuế').fill('4000000');
  await page.getByLabel('Thuế GTGT').fill('400000');
  await page.getByText('4.400.000').first().waitFor();
  await shot(page, 'expense-01-form');
  await page.getByRole('button', { name: 'Lưu nháp' }).click();
  await page.waitForURL(/\/expense-requests\/\d+$/);
  const id = Number(new URL(page.url()).pathname.split('/expense-requests/')[1]);
  await page.getByRole('button', { name: 'Trình duyệt' }).click();
  await page.getByRole('dialog').getByRole('button', { name: 'Trình duyệt' }).click();
  await page.getByRole('status').filter({ hasText: 'Đã trình duyệt' }).first().waitFor();
  let r = await api(token, 'GET', `/api/expense-requests/${id}`);
  assert(r.status === 'PENDING_APPROVAL' && r.totalAmount === 4_400_000, `pending, 4.4M (got ${r.status} ${r.totalAmount})`);
  step(`UI: ${r.requestNo} written, validated and submitted`);

  await approve(dir, r.workflowInstanceId);
  await page.reload();
  await page.getByText(/Đã duyệt/).first().waitFor();
  r = await api(token, 'GET', `/api/expense-requests/${id}`);
  assert(r.status === 'APPROVED' && r.payableId, 'approved with a payable');
  const payable = await api(token, 'GET', `/api/payables/${r.payableId}`);
  assert(payable.sourceType === 'EXPENSE' && payable.amount === 4_400_000, `EXPENSE payable 4.4M (got ${payable.sourceType} ${payable.amount})`);
  const ledger = await api(token, 'GET', `/api/projects/${project.id}/ledger?sourceType=EXPENSE`);
  assert(ledger.items.length === 1 && ledger.items[0].amount === 4_000_000, 'project cost 4.0M before VAT');
  await page.getByRole('link', { name: payable.payableNo }).waitFor();
  await shot(page, 'expense-02-approved', true);
  step('approved: EXPENSE payable 4,400,000 and project cost 4,000,000 (before VAT)');

  const dup = await call(token, 'POST', '/api/expense-requests', { projectId: project.id, partnerId: power.id, category: 'ELECTRICITY', invoiceNo: bill, description: 'Lần 2', subtotalAmount: 1, vatAmount: 0 });
  assert(dup.status === 409 && dup.json.error.code === 'DUPLICATE_INVOICE', 'same bill twice → 409');
  const inv = await call(token, 'POST', '/api/ap-invoices', { partnerId: power.id, projectId: project.id, invoiceNo: bill, invoiceDate: '2026-12-01', subtotalAmount: 4000000, vatAmount: 400000 });
  assert(inv.status === 409 && inv.json.error.code === 'DUPLICATE_INVOICE', 'same bill as supplier invoice → 409');
  step('no double payment: the bill is refused as a second request and as a supplier invoice');

  const mctx = await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' });
  const mp = await mctx.newPage(); watch(mp, 'mobile');
  await login(mp);
  for (const url of ['/expense-requests', `/expense-requests/${id}`, '/expense-requests/new']) {
    await mp.goto(BASE + url);
    await mp.getByRole('heading', { level: 1 }).first().waitFor();
    await mp.waitForLoadState('networkidle');
    const overflow = (await mp.evaluate(() => document.documentElement.scrollWidth)) - mp.viewportSize().width;
    assert(overflow <= 1, `mobile ${url}: no horizontal overflow (got ${overflow}px)`);
  }
  await shot(mp, 'expense-03-mobile-new', true);
  step('mobile: list, detail and form without page overflow');

  await browser.close();
  if (problems.length) { console.error(problems.join('\n')); process.exit(1); }
  console.log('EXPENSE REQUEST E2E PASSED');
})().catch(e => { console.error(e); console.error(problems.join('\n')); process.exit(1); });
