/*
 * Supplier settlement end-to-end flow against a running stack (API + web). No mocks.
 *   BASE_URL=http://localhost:5173 TENANT=DEMO ADMIN_USER=admin ADMIN_PASS=... node e2e/supplier-settlement.e2e.cjs
 * Approved order 10,000 bricks → keeper receives 9,500 → keeper records a SHORT discrepancy from the order page (UI) and confirms
 * → purchasing resolves it "return / no redelivery" (UI) → supplier invoice for 9,500 → payment request for the invoice (UI) → approval
 * → settlement request (UI): blockers gone, PO closed on approval. Desktop + mobile screenshots; fails on console errors, 5xx or mobile overflow.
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
const NEW_PASS = 'Quyet#Toan12345';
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

async function login(page, user, pass) {
  await page.goto(`${BASE}/login`);
  await page.getByLabel('Mã doanh nghiệp').fill(TENANT);
  await page.getByLabel('Tên đăng nhập').fill(user);
  await page.getByLabel(/^Mật khẩu\*?$/).fill(pass);
  await page.getByRole('button', { name: 'Đăng nhập' }).click();
  await page.getByRole('heading', { name: 'Bảng điều khiển' }).waitFor();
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
  const ok = await api(token, 'POST', `/api/vendors/registrations/${reg.id}/approve`, { createPortalUser: false });
  return { partnerId: ok.partnerId };
}
const idFrom = (page, seg) => Number(new URL(page.url()).pathname.split(`/${seg}/`)[1]);

(async () => {
  const browser = await chromium.launch();
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, deviceScaleFactor: 1, locale: 'vi-VN' });
  const page = await ctx.newPage(); watch(page, 'admin');

  // ---- Setup through the API ------------------------------------------------------------------------------------------------
  const token = await loginApi(ADMIN, ADMIN_PASS);
  const meInfo = await api(token, 'GET', '/api/auth/me');
  const companies = meInfo.companies.map(c => c.id);
  const roles = await api(token, 'GET', '/api/admin/roles');
  const investor = await api(token, 'POST', '/api/partners', { partnerName: `CĐT Quyết toán E2E ${run}`, partnerType: 'ORGANIZATION', isInvestor: true, isCustomer: true, status: 'ACTIVE', email: `cdtqt${run}@example.vn` });
  const project = await api(token, 'POST', '/api/projects', { projectName: `Quyết toán NCC E2E ${run}`, investorPartnerId: investor.id, contractValue: 50e9, budgetAmount: 40e9, currencyCode: 'VND', startDate: '2026-12-01', plannedEndDate: '2027-12-31' });
  const dir = await user(token, `gdqt${run}`, 'Giám đốc E2E', 'DIRECTOR', roles, companies);
  const keeper = await user(token, `tkqt${run}`, `Thủ kho QT ${run}`, 'WAREHOUSE', roles, companies);
  const wh = await api(token, 'POST', '/api/warehouses', { warehouseName: `Kho gạch E2E ${run}`, warehouseType: 'SITE', projectId: project.id, keeperUserId: keeper.id });
  const catalog = await api(token, 'GET', '/api/materials/catalog');
  const uom = catalog.uoms.find(u => u.uomCode === 'VIEN') ?? catalog.uoms[0];
  const cat = await api(token, 'POST', '/api/materials/categories', { categoryCode: `QT${run}`, categoryName: `Gạch QT E2E ${run}`, sortOrder: 1 });
  let brick = await api(token, 'POST', '/api/materials', { materialName: `Gạch đặc QT ${run}`, categoryId: cat.id, baseUomId: uom.id, specification: 'A1' });
  brick = await api(token, 'POST', `/api/materials/${brick.id}/status`, { status: 'ACTIVE' });
  const supplier = await vendor(token, `NCC Gạch QT E2E ${run}`);
  let po = await api(token, 'POST', '/api/purchase-orders', { projectId: project.id, supplierPartnerId: supplier.partnerId, currencyCode: 'VND', deliveryWarehouseId: wh.id, lines: [{ materialId: brick.id, quantity: 10000, unitPrice: 1000, vatRate: 10 }] });
  po = await api(token, 'POST', `/api/purchase-orders/${po.id}/submit`);
  await approve(dir.token, po.workflowInstanceId);
  let receipt = await api(keeper.token, 'POST', `/api/stock-documents/from-po/${po.id}`, { warehouseId: wh.id });
  receipt = await api(keeper.token, 'PUT', `/api/stock-documents/${receipt.id}`, { docType: 'RECEIPT', warehouseId: wh.id, poId: po.id, rowVersion: receipt.rowVersion, lines: [{ materialId: brick.id, quantity: 9500, poLineId: po.lines[0].id }] });
  await api(keeper.token, 'POST', `/api/stock-documents/${receipt.id}/post`);
  step(`setup: order ${po.poNo} 10.000 viên approved, keeper received 9.500 (${receipt.docNo ?? receipt.id})`);

  // ---- 1. Keeper records the shortfall from the order page --------------------------------------------------------------------
  const kctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, deviceScaleFactor: 1, locale: 'vi-VN' });
  const kp = await kctx.newPage(); watch(kp, 'keeper');
  await login(kp, keeper.userName, NEW_PASS);
  await kp.goto(`${BASE}/purchase-orders/${po.id}`);
  await kp.getByRole('button', { name: 'Biên bản sai lệch' }).click();
  await kp.getByRole('checkbox', { name: `Chọn Gạch đặc QT ${run}` }).check();
  await kp.getByLabel('Loại sai lệch').selectOption('SHORT');
  await kp.getByLabel('Theo phiếu giao').fill('10000');
  await kp.getByLabel('Thực nhận').fill('9500');
  await kp.getByText(/Sai lệch: 500/).waitFor();
  await kp.getByLabel('Đại diện nhà cung cấp').fill('Nguyễn Văn Giao');
  await shot(kp, 'qt-01-discrepancy-form', true);
  await kp.getByRole('button', { name: 'Lưu nháp' }).click();
  await kp.waitForURL(/\/receipt-discrepancies\/\d+$/);
  const discId = idFrom(kp, 'receipt-discrepancies');
  await kp.getByRole('button', { name: 'Xác nhận' }).click();
  await kp.getByRole('dialog').getByRole('button', { name: 'Xác nhận' }).click();
  await toastText(kp, 'Đã xác nhận');
  assert(!(await kp.getByRole('button', { name: 'Chốt xử lý' }).count()), 'keeper cannot resolve');
  step('keeper: shortfall 500 viên recorded from the order page and confirmed');

  // ---- 2. Purchasing resolves; settlement blocked until then ------------------------------------------------------------------
  await login(page, ADMIN, ADMIN_PASS);
  await page.goto(`${BASE}/purchase-orders/${po.id}?tab=payments`);
  await page.getByText('Điều kiện quyết toán chưa đủ:').waitFor();
  await shot(page, 'qt-02-po-payments-blocked', true);
  await page.goto(`${BASE}/receipt-discrepancies/${discId}`);
  await page.getByRole('button', { name: 'Chốt xử lý' }).click();
  let d = page.getByRole('dialog');
  await d.getByLabel('Cách xử lý').selectOption('RETURN');
  await d.getByLabel('Ghi chú xử lý').fill('NCC không giao bù, chỉ thanh toán 9.500 viên');
  await shot(page, 'qt-03-resolve');
  await d.getByRole('button', { name: 'Chốt xử lý' }).click();
  await toastText(page, 'Đã chốt cách xử lý');
  await page.getByText('Đã xử lý').first().waitFor();
  await shot(page, 'qt-04-discrepancy-resolved', true);
  step('purchasing: resolved "trả lại / không giao bù"');

  // ---- 3. Invoice for what was received, payment request through the UI ---------------------------------------------------------
  let inv = await api(token, 'POST', '/api/ap-invoices', { partnerId: supplier.partnerId, projectId: project.id, poId: po.id, invoiceNo: `HD${run}`, invoiceDate: '2026-12-10', subtotalAmount: 9_500_000, vatAmount: 950_000 });
  inv = await api(token, 'POST', `/api/ap-invoices/${inv.id}/post`);
  await page.goto(`${BASE}/purchase-orders/${po.id}?tab=payments`);
  await page.getByRole('button', { name: 'Đề nghị thanh toán' }).click();
  await page.getByRole('checkbox', { name: `Chọn hóa đơn HD${run}` }).check();
  await page.getByLabel('Nội dung').fill('Thanh toán hóa đơn gạch');
  await shot(page, 'qt-05-payment-form', true);
  await page.getByRole('button', { name: 'Lưu nháp' }).click();
  await page.waitForURL(/\/supplier-payments\/\d+$/);
  const payId = idFrom(page, 'supplier-payments');
  await page.getByRole('button', { name: 'Trình duyệt' }).click();
  await page.getByRole('dialog').getByRole('button', { name: 'Trình duyệt' }).click();
  await toastText(page, 'Đã trình duyệt');
  let pay = await api(token, 'GET', `/api/supplier-payment-requests/${payId}`);
  assert(pay.netAmount === 10_450_000 && pay.status === 'PENDING_APPROVAL', `payment request net 10.450.000 pending (${pay.netAmount} ${pay.status})`);
  await approve(dir.token, pay.workflowInstanceId);
  await page.reload();
  await page.getByText('Đã duyệt').first().waitFor();
  await shot(page, 'qt-06-payment-approved', true);
  step(`payment request ${pay.requestNo}: 10.450.000 approved`);

  // ---- 4. Settlement closes the order --------------------------------------------------------------------------------------------
  await page.goto(`${BASE}/purchase-orders/${po.id}?tab=payments`);
  const blockers = await page.getByText('Điều kiện quyết toán chưa đủ:').count();
  assert(blockers === 0, 'no settlement blockers after resolution and invoicing');
  await page.getByRole('button', { name: 'Đề nghị quyết toán' }).click();
  await page.getByText(/Quyết toán chi phần hóa đơn còn lại/).waitFor();
  await page.getByRole('button', { name: 'Lưu nháp' }).click();
  await page.waitForURL(/\/supplier-payments\/\d+$/);
  const stId = idFrom(page, 'supplier-payments');
  await page.getByRole('button', { name: 'Trình duyệt' }).click();
  await page.getByRole('dialog').getByRole('button', { name: 'Trình duyệt' }).click();
  await toastText(page, 'Đã trình duyệt');
  const st = await api(token, 'GET', `/api/supplier-payment-requests/${stId}`);
  await approve(dir.token, st.workflowInstanceId);
  po = await api(token, 'GET', `/api/purchase-orders/${po.id}`);
  assert(po.status === 'CLOSED', `order closed after settlement (${po.status})`);
  await page.reload();
  await page.getByText('Số liệu quyết toán').waitFor();
  await shot(page, 'qt-07-settlement', true);
  await page.goto(`${BASE}/purchase-orders/${po.id}?tab=payments`);
  await page.getByText('Đơn hàng đã quyết toán').waitFor();
  assert(!(await page.getByRole('button', { name: 'Đề nghị quyết toán' }).count()), 'no new requests on a settled order');
  step(`settlement ${st.requestNo} approved → order ${po.poNo} CLOSED`);

  // ---- 5. Lists via the menu + mobile -------------------------------------------------------------------------------------------
  await menu(page, 'Đề nghị thanh toán NCC');
  await page.getByRole('cell', { name: new RegExp(st.requestNo) }).first().waitFor();
  await shot(page, 'qt-08-list');
  await menu(page, 'Biên bản sai lệch giao nhận');
  await page.getByRole('heading', { name: 'Biên bản sai lệch giao nhận' }).waitFor();
  const mctx = await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' });
  const mp = await mctx.newPage(); watch(mp, 'mobile');
  await login(mp, ADMIN, ADMIN_PASS);
  for (const [url, name] of [[`/supplier-payments/${stId}`, 'qt-m1-settlement'], [`/receipt-discrepancies/${discId}`, 'qt-m2-discrepancy'], [`/purchase-orders/${po.id}?tab=payments`, 'qt-m3-po-payments'], ['/supplier-payments', 'qt-m4-list']]) {
    await mp.goto(BASE + url);
    await mp.waitForLoadState('networkidle');
    const over = (await mp.evaluate(() => document.documentElement.scrollWidth)) - mp.viewportSize().width;
    if (over > 1) problems.push(`[mobile] horizontal overflow ${over}px on ${url}`);
    await shot(mp, name, true);
  }
  step('menu lists + mobile pages');

  await browser.close();
  if (problems.length) { console.error(problems.join('\n')); process.exit(1); }
  console.log('ALL GOOD');
})().catch(e => { console.error(e); console.error(problems.join('\n')); process.exit(1); });
