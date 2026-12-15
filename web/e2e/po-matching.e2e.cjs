/*
 * Three-way match end-to-end against a running stack (API + web). No mocks.
 *   BASE_URL=http://localhost:5173 TENANT=DEMO ADMIN_USER=admin ADMIN_PASS=... node e2e/po-matching.e2e.cjs
 * Two orders: one received 60/100 and not invoiced, one invoiced before delivery. The accountant finds both from the menu, filters by the tiles,
 * opens the detail (lines, receipts, invoices), then the first order is invoiced and shows "Chờ giao hàng". Desktop + mobile; fails on console errors,
 * 5xx or mobile overflow.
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
const NEW_PASS = 'Doi#Chieu12345';
fs.mkdirSync(OUT, { recursive: true });

const problems = [];
function watch(page, tag) {
  page.on('console', m => { if (m.type() === 'error') problems.push(`[${tag}] console: ${m.text()}`); });
  page.on('pageerror', e => problems.push(`[${tag}] pageerror: ${e.message}`));
  page.on('response', r => { if (r.status() >= 500) problems.push(`[${tag}] ${r.status()} ${r.url()}`); });
}
async function menu(page, name) {
  await page.getByRole('searchbox', { name: 'Tìm chức năng' }).fill(name);
  await page.getByRole('region', { name: 'Kết quả tìm chức năng' }).getByRole('link', { name, exact: true }).click();
}
const step = s => console.log(`✔ ${s}`);
const shot = (p, name, full = false) => p.screenshot({ path: `${OUT}/${name}.png`, fullPage: full });
const assert = (c, msg) => { if (!c) throw new Error(`ASSERT: ${msg}`); };

async function login(page, user, pass, portal = false) {
  await page.goto(`${BASE}/login`);
  await page.getByLabel('Mã doanh nghiệp').fill(TENANT);
  await page.getByLabel('Tên đăng nhập').fill(user);
  await page.getByLabel(/^Mật khẩu\*?$/).fill(pass);
  await page.getByRole('button', { name: 'Đăng nhập' }).click();
  if (portal) await page.waitForURL(`${BASE}/portal`);
  else await page.getByRole('heading', { name: 'Bảng điều khiển' }).waitFor();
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
async function pick(scope, label, text, option) {
  await scope.getByLabel(label).fill(text);
  await scope.getByRole('option', { name: option ?? new RegExp(text) }).first().click();
}
const loginApi = async (user, pass) => (await api('', 'POST', '/api/auth/login', { tenantCode: TENANT, userName: user, password: pass })).accessToken;
async function approve(dirToken, instanceId) {
  const tasks = await api(dirToken, 'GET', '/api/workflow/tasks?pageSize=200');
  const t = tasks.items.find(x => x.instanceId === instanceId);
  assert(t, `director has a task for instance ${instanceId}`);
  await api(dirToken, 'POST', `/api/workflow/tasks/${t.taskId}/act`, { action: 'APPROVE', comment: 'Đồng ý (E2E)' });
}
async function user(token, name, fullName, roleCode, roles, companies) {
  const u = await api(token, 'POST', '/api/admin/users', { userName: name, fullName, email: `${name}@example.vn`, phone: null, password: 'Temp#Pass12345', userType: 'INTERNAL', partnerId: null, departmentId: null, hrOnlineEmployeeRef: null, companyIds: companies });
  await api(token, 'POST', `/api/admin/users/${u.id}/roles`, { roleId: roles.find(r => r.roleCode === roleCode).id, scopeType: 'TENANT', companyId: null, branchId: null, departmentId: null, projectId: null, validFrom: null, validTo: null });
  const t = await loginApi(name, 'Temp#Pass12345');
  await api(t, 'POST', '/api/auth/change-password', { currentPassword: 'Temp#Pass12345', newPassword: NEW_PASS });
  return { ...u, token: await loginApi(name, NEW_PASS) };
}
async function vendor(token, name) {
  const tax = '0' + String(Math.floor(100_000_000 + Math.random() * 899_999_999));
  await api('', 'POST', '/api/public/vendor-registrations', { tenantCode: TENANT, companyName: name, taxCode: tax, email: `${tax}@example.vn`, vendorType: 'SUPPLIER', phone: '0900000000' });
  const reg = (await api(token, 'GET', `/api/vendors/registrations?search=${tax}`)).items[0];
  const ok = await api(token, 'POST', `/api/vendors/registrations/${reg.id}/approve`, { createPortalUser: true });
  const t = await loginApi(ok.portalUserName, ok.temporaryPassword);
  await api(t, 'POST', '/api/auth/change-password', { currentPassword: ok.temporaryPassword, newPassword: NEW_PASS });
  return { partnerId: ok.partnerId, user: ok.portalUserName, token: await loginApi(ok.portalUserName, NEW_PASS) };
}
const idFrom = (page, seg) => Number(new URL(page.url()).pathname.split(`/${seg}/`)[1]);


(async () => {
  const browser = await chromium.launch();
  const today = new Date(Date.now() - new Date().getTimezoneOffset() * 60000).toISOString().slice(0, 10);

  // ---- Setup through the API ------------------------------------------------------------------------------------------------
  const token = await loginApi(ADMIN, ADMIN_PASS);
  const meInfo = await api(token, 'GET', '/api/auth/me');
  const companies = meInfo.companies.map(c => c.id);
  const roles = await api(token, 'GET', '/api/admin/roles');
  const investor = await api(token, 'POST', '/api/partners', { partnerName: `CĐT Đối chiếu E2E ${run}`, partnerType: 'ORGANIZATION', isInvestor: true, isCustomer: true, status: 'ACTIVE', email: `cdtdc${run}@example.vn` });
  const project = await api(token, 'POST', '/api/projects', { projectName: `Đối chiếu 3 bên E2E ${run}`, investorPartnerId: investor.id, contractValue: 50e9, budgetAmount: 40e9, currencyCode: 'VND', startDate: '2026-12-01', plannedEndDate: '2027-12-31' });
  const dir = await user(token, `gddc${run}`, 'Giám đốc E2E', 'DIRECTOR', roles, companies);
  const acc = await user(token, `ktdc${run}`, `Kế toán đối chiếu ${run}`, 'ACCOUNTANT', roles, companies);
  const wh = await api(token, 'POST', '/api/warehouses', { warehouseName: `Kho cát E2E ${run}`, warehouseType: 'SITE', projectId: project.id });
  const catalog = await api(token, 'GET', '/api/materials/catalog');
  const uom = catalog.uoms.find(u => u.uomCode === 'M3') ?? catalog.uoms[0];
  const cat = await api(token, 'POST', '/api/materials/categories', { categoryCode: `DC${run}`, categoryName: `Cát DC E2E ${run}`, sortOrder: 1 });
  let sand = await api(token, 'POST', '/api/materials', { materialName: `Cát vàng DC ${run}`, categoryId: cat.id, baseUomId: uom.id, specification: 'Hạt to' });
  sand = await api(token, 'POST', `/api/materials/${sand.id}/status`, { status: 'ACTIVE' });
  const supplier = await vendor(token, `NCC Cát đối chiếu E2E ${run}`);
  const order = async (qty, price) => {
    let po = await api(token, 'POST', '/api/purchase-orders', { projectId: project.id, supplierPartnerId: supplier.partnerId, currencyCode: 'VND', deliveryWarehouseId: wh.id, lines: [{ materialId: sand.id, quantity: qty, unitPrice: price, vatRate: 10 }] });
    po = await api(token, 'POST', `/api/purchase-orders/${po.id}/submit`);
    await approve(dir.token, po.workflowInstanceId);
    return api(token, 'GET', `/api/purchase-orders/${po.id}`);
  };
  const invoice = async (poId, subtotal) => {
    const inv = await api(token, 'POST', '/api/ap-invoices', { partnerId: supplier.partnerId, projectId: project.id, poId, invoiceNo: `DC${run}${subtotal}`, invoiceDate: today, subtotalAmount: subtotal, vatAmount: subtotal / 10 });
    return api(token, 'POST', `/api/ap-invoices/${inv.id}/post`);
  };
  const a = await order(100, 250000);
  let receipt = await api(token, 'POST', `/api/stock-documents/from-po/${a.id}`, { warehouseId: wh.id });
  receipt = await api(token, 'PUT', `/api/stock-documents/${receipt.id}`, { docType: 'RECEIPT', warehouseId: wh.id, poId: a.id, rowVersion: receipt.rowVersion, lines: [{ materialId: sand.id, quantity: 60, poLineId: a.lines[0].id }] });
  receipt = await api(token, 'POST', `/api/stock-documents/${receipt.id}/post`);
  const b = await order(40, 300000);
  await invoice(b.id, 3_000_000);
  step(`setup: ${a.poNo} 100 m3 received 60 (${receipt.docNo}), not invoiced; ${b.poNo} invoiced 3.000.000 before delivery`);

  // ---- 1. Accountant: menu → tiles → list -------------------------------------------------------------------------------------
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, deviceScaleFactor: 1, locale: 'vi-VN' });
  const page = await ctx.newPage(); watch(page, 'accountant');
  await login(page, acc.userName, NEW_PASS);
  await menu(page, 'Đối chiếu đơn hàng – hóa đơn');
  await page.getByRole('heading', { name: 'Đối chiếu đơn hàng – nhập kho – hóa đơn' }).waitFor();
  await page.getByRole('searchbox', { name: 'Tìm đơn hàng' }).fill(`Đối chiếu 3 bên E2E ${run}`);
  await page.getByText('2 đơn', { exact: true }).waitFor();
  const rowA = page.getByRole('row').filter({ hasText: a.poNo });
  await rowA.getByText('Hàng về chưa đủ hóa đơn').waitFor();
  await rowA.getByText('−15.000.000').waitFor();
  const rowB = page.getByRole('row').filter({ hasText: b.poNo });
  await rowB.getByText('Hóa đơn vượt hàng nhận').waitFor();
  await rowB.getByText('+3.000.000').waitFor();
  const rows = page.getByRole('row');
  assert((await rows.nth(1).innerText()).includes(b.poNo), 'over-invoiced order listed first');
  await shot(page, 'dc-01-list', true);
  await page.getByRole('link', { name: /Hóa đơn vượt hàng nhận/ }).click();
  await page.waitForURL(/status=OVER_INVOICED/);
  await page.getByRole('row').filter({ hasText: b.poNo }).waitFor();
  await page.getByRole('row').filter({ hasText: a.poNo }).waitFor({ state: 'detached' }); // tile filter keeps only over-invoiced orders
  await page.getByRole('link', { name: /Hóa đơn vượt hàng nhận/ }).click();
  await page.waitForURL(u => !/status=/.test(u.toString()));
  step('accountant: list shows the uninvoiced 15.000.000 and the 3.000.000 invoiced ahead of goods (first); tile filter toggles');

  // ---- 2. Detail ------------------------------------------------------------------------------------------------------------------
  await page.getByRole('searchbox', { name: 'Tìm đơn hàng' }).fill(a.poNo);
  await page.getByRole('row').filter({ hasText: a.poNo }).click();
  await page.getByRole('heading', { name: `Đối chiếu đơn ${a.poNo}` }).waitFor();
  const lines = page.getByRole('table', { name: /theo dòng hàng/ });
  assert(/40/.test(await lines.locator('tbody tr').first().locator('td').nth(5).innerText()), '40 m3 still to deliver');
  await page.getByRole('link', { name: receipt.docNo }).waitFor();
  await page.getByText('Nhà cung cấp chưa xuất hóa đơn cho đơn này.').waitFor();
  await shot(page, 'dc-02-detail', true);
  await invoice(a.id, 15_000_000);
  await page.reload();
  await page.getByRole('heading', { name: `Đối chiếu đơn ${a.poNo}` }).waitFor();
  await page.getByText('Chờ giao hàng').first().waitFor();
  await page.getByRole('link', { name: /^HĐ / }).waitFor();
  await shot(page, 'dc-03-detail-invoiced', true);
  await page.getByRole('link', { name: `Đơn ${a.poNo}` }).click();
  await page.waitForURL(new RegExp(`/purchase-orders/${a.id}$`));
  step('detail: 40 m3 left to deliver, receipt linked; after the 15.000.000 invoice the order reads "Chờ giao hàng"');

  // ---- 3. Mobile ----------------------------------------------------------------------------------------------------------------
  const mctx = await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' });
  const mp = await mctx.newPage(); watch(mp, 'mobile');
  await login(mp, acc.userName, NEW_PASS);
  for (const [url, name] of [[`/po-matching?search=${encodeURIComponent(a.poNo)}`, 'dc-m1-list'], [`/po-matching/${a.id}`, 'dc-m2-detail']]) {
    await mp.goto(BASE + url);
    await mp.waitForLoadState('networkidle');
    const over = (await mp.evaluate(() => document.documentElement.scrollWidth)) - mp.viewportSize().width;
    if (over > 1) problems.push(`[mobile] horizontal overflow ${over}px on ${url}`);
    await shot(mp, name, true);
  }
  step('mobile pages');

  await browser.close();
  if (problems.length) { console.error(problems.join('\n')); process.exit(1); }
  console.log('ALL GOOD');
})().catch(e => { console.error(e); console.error(problems.join('\n')); process.exit(1); });
