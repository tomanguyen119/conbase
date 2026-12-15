/*
 * Procurement planning end-to-end flow against a running stack (API + web). No mocks.
 *   BASE_URL=http://localhost:5173 TENANT=DEMO ADMIN_USER=admin ADMIN_PASS=... node e2e/purchasing-plan.e2e.cjs
 * Framework supply contract with a price list (UI) → approval (value 0, nothing on the ledger) → approved material request
 * → purchase plan from the request (UI): buyer per line, method "framework contract" → issue → buyer sees "Việc mua hàng của tôi"
 * → purchase order from the request referencing the framework contract (UI): price taken from the contract, delivery warehouse defaulted
 * → approval: ledger = order subtotal, storekeeper notified → storekeeper opens "Đơn hàng chờ nhận" and starts the receipt (UI).
 * Desktop + mobile screenshots; fails on console errors, 5xx responses or horizontal overflow on mobile.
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
const NEW_PASS = 'Mua#Hang12345';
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
  const investor = await api(token, 'POST', '/api/partners', { partnerName: `CĐT Mua hàng E2E ${run}`, partnerType: 'ORGANIZATION', isInvestor: true, isCustomer: true, status: 'ACTIVE', email: `cdtmh${run}@example.vn` });
  const project = await api(token, 'POST', '/api/projects', { projectName: `Mua hàng E2E ${run}`, investorPartnerId: investor.id, contractValue: 50e9, budgetAmount: 40e9, currencyCode: 'VND', startDate: '2026-12-01', plannedEndDate: '2027-12-31' });
  const dir = await user(token, `gd${run}`, 'Giám đốc E2E', 'DIRECTOR', roles, companies);
  const keeper = await user(token, `tk${run}`, `Thủ kho E2E ${run}`, 'WAREHOUSE', roles, companies);
  const buyer = await user(token, `mh${run}`, `Nhân viên mua E2E ${run}`, 'PROCUREMENT', roles, companies);
  const wh = await api(token, 'POST', '/api/warehouses', { warehouseName: `Kho công trình E2E ${run}`, warehouseType: 'SITE', projectId: project.id, keeperUserId: keeper.id });
  const catalog = await api(token, 'GET', '/api/materials/catalog');
  const kg = catalog.uoms.find(u => u.uomCode === 'KG');
  const cat = await api(token, 'POST', '/api/materials/categories', { categoryCode: `MH${run}`, categoryName: `Thép mua E2E ${run}`, sortOrder: 1 });
  let steel = await api(token, 'POST', '/api/materials', { materialName: `Thép D16 khung ${run}`, categoryId: cat.id, baseUomId: kg.id, specification: 'CB400-V' });
  steel = await api(token, 'POST', `/api/materials/${steel.id}/status`, { status: 'ACTIVE' });
  await api(token, 'PUT', '/api/purchase-plans/buyer-rules', { categoryId: cat.id, buyerUserId: buyer.id });
  const supplier = await vendor(token, `NCC Thép khung E2E ${run}`);
  let pr = await api(token, 'POST', '/api/purchase-requests', { projectId: project.id, purpose: 'Thép khung tầng 1', lines: [{ materialId: steel.id, quantity: 8000, estimatedUnitPrice: 17000 }] });
  pr = await api(token, 'POST', `/api/purchase-requests/${pr.id}/submit`);
  await approve(dir.token, pr.workflowInstanceId);
  step(`setup: project ${project.projectCode}, keeper of ${wh.warehouseCode}, buyer rule ${cat.categoryCode} → buyer, request ${pr.prNo} approved`);

  // ---- 1. Framework supply contract in the UI --------------------------------------------------------------------------------
  await login(page, ADMIN, ADMIN_PASS);
  await menu(page, 'Hợp đồng nhà cung cấp');
  await page.getByRole('button', { name: 'Tạo hợp đồng nhà cung cấp' }).click();
  let d = page.getByRole('dialog');
  await pick(d, 'Dự án', project.projectCode);
  await pick(d, 'Đối tác', `Thép khung E2E ${run}`);
  await d.getByLabel(/^Tên hợp đồng/).fill(`HĐ nguyên tắc thép ${run}`);
  await d.getByLabel(/^Ngày ký/).fill('2026-12-01');
  await d.getByLabel(/^Hiệu lực từ/).fill('2026-12-01');
  await d.getByLabel(/^Hết hạn/).fill('2027-12-31');
  await d.getByRole('checkbox', { name: /Hợp đồng nguyên tắc/ }).check();
  await d.getByLabel(/^Hạn mức giá trị/).fill('500000000');
  await d.getByRole('button', { name: 'Thêm vật tư' }).click();
  await pick(d, /^Vật tư 1/, `D16 khung ${run}`);
  await d.getByLabel(/^Đơn giá/).first().fill('16500');
  await d.getByLabel(/^VAT \(%\)/).last().fill('8');
  await d.getByLabel(/^KL tối đa/).fill('20000');
  await shot(page, 'pp-01-framework-form');
  await d.getByRole('button', { name: 'Lưu nháp' }).click();
  await page.waitForURL(/\/contracts\/\d+/);
  const contractId = idFrom(page, 'contracts');
  await page.getByRole('tab', { name: /Bảng giá/ }).waitFor();
  let contract = await api(token, 'POST', `/api/contracts/${contractId}/submit`);
  await approve(dir.token, contract.workflowInstanceId);
  contract = await api(token, 'GET', `/api/contracts/${contractId}`);
  assert(contract.status === 'ACTIVE' && contract.isFramework && contract.originalValue === 0 && contract.ledgerCommitted === 0, 'framework contract active with value 0 and no ledger');
  await page.reload();
  await page.getByText('Hợp đồng nguyên tắc không ghi sổ cam kết').waitFor();
  await shot(page, 'pp-02-framework-detail');
  step(`framework contract ${contract.contractNo}: price list 16.500 đ/kg, ceiling 500 tr, approved with value 0`);

  // ---- 2. Purchase plan from the request (UI) ---------------------------------------------------------------------------------
  await page.goto(`${BASE}/purchase-requests/${pr.id}`);
  await page.getByRole('button', { name: 'Lập kế hoạch mua' }).click();
  await page.waitForURL(/\/purchase-plans\/new/);
  const row = page.getByRole('checkbox', { name: new RegExp(`D16 khung ${run}`) });
  await row.waitFor();
  assert(await row.isChecked(), 'request line preselected');
  assert((await page.getByLabel('Người mua').inputValue()).includes(`Nhân viên mua E2E ${run}`), 'buyer suggested from the category rule');
  await page.getByLabel('Cách mua').selectOption('FRAMEWORK');
  await page.getByLabel('Hợp đồng nguyên tắc').selectOption(String(contractId));
  await page.getByLabel('Tiêu đề').fill('Thép khung tháng 12');
  await shot(page, 'pp-03-plan-form', true);
  await page.getByRole('button', { name: 'Lưu nháp' }).click();
  await page.waitForURL(/\/purchase-plans\/\d+$/);
  const planId = idFrom(page, 'purchase-plans');
  await page.getByRole('button', { name: 'Ban hành' }).click();
  await page.getByRole('dialog').getByRole('button', { name: 'Ban hành' }).click();
  await toastText(page, 'Đã ban hành');
  await shot(page, 'pp-04-plan-issued');
  const notes = await api(buyer.token, 'GET', '/api/notifications?pageSize=50');
  assert(notes.items.some(n => n.entityName === 'pur.PurchasePlan' && n.entityId === planId), 'buyer notified of the plan');
  const tasks = await api(buyer.token, 'GET', '/api/purchase-plans/my-tasks');
  assert(tasks.items.length === 1 && tasks.items[0].method === 'FRAMEWORK' && tasks.items[0].progress === 'NOT_STARTED', 'task on the buyer list');
  step('purchase plan issued: buyer suggested by category, framework method, buyer notified and sees the task');

  // ---- 3. Purchase order on the framework contract (UI) ------------------------------------------------------------------------
  await page.goto(`${BASE}/purchase-requests/${pr.id}`);
  await page.getByRole('button', { name: 'Lập đơn mua' }).click();
  d = page.getByRole('dialog');
  await pick(d, 'Nhà cung cấp', `Thép khung E2E ${run}`);
  await d.getByLabel('Hợp đồng nguyên tắc').selectOption(String(contractId));
  await d.getByText(/Lấy 1 vật tư có trong bảng giá/).waitFor();
  assert(await d.getByLabel('Thuế GTGT (%)').count() === 0, 'VAT comes from the price list');
  await shot(page, 'pp-05-po-from-framework');
  await d.getByRole('button', { name: 'Tạo đơn nháp' }).click();
  await page.waitForURL(/\/purchase-orders\/\d+$/);
  const poId = idFrom(page, 'purchase-orders');
  await page.getByRole('link', { name: contract.contractNo }).waitFor();
  await page.getByRole('link', { name: wh.warehouseName }).waitFor();
  let po = await api(token, 'GET', `/api/purchase-orders/${poId}`);
  assert(po.lines[0].unitPrice === 16500 && po.lines[0].vatRate === 8 && po.deliveryWarehouseId === wh.id, 'contract price and site warehouse');
  po = await api(token, 'POST', `/api/purchase-orders/${poId}/submit`);
  await approve(dir.token, po.workflowInstanceId);
  po = await api(token, 'GET', `/api/purchase-orders/${poId}`);
  assert(po.status === 'APPROVED' && po.ledgerCommitted === po.subtotalAmount, 'ledger = order subtotal');
  const planNow = await api(token, 'GET', `/api/purchase-plans/${planId}`);
  assert(planNow.lines[0].progress === 'DONE', 'plan line done once the order is approved');
  await page.reload();
  await shot(page, 'pp-06-po-approved');
  step(`order ${po.poNo}: 8.000 kg × 16.500 đ (VAT 8%) from the contract, kho ${wh.warehouseCode}, approved, ledger matches, plan line done`);

  // ---- 4. Storekeeper inbox (UI) ---------------------------------------------------------------------------------------------
  const kn = await api(keeper.token, 'GET', '/api/notifications?pageSize=50');
  assert(kn.items.some(n => n.entityName === 'pur.PurchaseOrder' && n.entityId === poId && n.category === 'INVENTORY'), 'keeper notified');
  const kctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, deviceScaleFactor: 1, locale: 'vi-VN' });
  const kp = await kctx.newPage(); watch(kp, 'keeper');
  await login(kp, keeper.userName, NEW_PASS);
  await menu(kp, 'Thông báo');
  await kp.getByRole('link', { name: new RegExp(po.poNo) }).first().click();
  await kp.waitForURL(/\/pending-receipts/);
  await kp.getByRole('checkbox', { name: 'Chỉ kho tôi phụ trách' }).click(); // the filter lives in the URL (async navigation)
  await kp.waitForURL(/mine=true/);
  await kp.getByRole('link', { name: po.poNo }).waitFor();
  await shot(kp, 'pp-07-pending-receipts');
  await kp.getByRole('button', { name: 'Nhập kho' }).click();
  const kd = kp.getByRole('dialog');
  assert((await kd.getByLabel(/Kho nhận/).inputValue()) === String(wh.id), 'receipt defaults to the delivery warehouse');
  await kd.getByRole('button', { name: 'Lập phiếu nhập' }).click();
  await kp.waitForURL(/\/stock-documents\/\d+$/);
  await shot(kp, 'pp-08-receipt-draft');
  await kp.goto(`${BASE}/pending-receipts?mine=true`);
  await kp.getByRole('button', { name: /^Phiếu / }).waitFor();
  step('storekeeper: notice → "Đơn hàng chờ nhận" → draft receipt on the delivery warehouse; inbox shows the draft');

  // ---- 5. Mobile ---------------------------------------------------------------------------------------------------------------
  const mctx = await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' });
  const mp = await mctx.newPage(); watch(mp, 'mobile');
  await login(mp, ADMIN, ADMIN_PASS);
  for (const [url, name] of [[`/purchase-plans/${planId}`, 'pp-m1-plan'], ['/purchase-plans', 'pp-m2-plans'], [`/contracts/${contractId}`, 'pp-m3-contract'], ['/pending-receipts', 'pp-m4-pending']]) {
    await mp.goto(BASE + url);
    await mp.getByRole('heading', { level: 1 }).first().waitFor();
    await mp.waitForLoadState('networkidle');
    const overflow = await mp.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
    if (overflow > 1) problems.push(`[mobile] horizontal overflow ${overflow}px on ${url}`);
    await shot(mp, name);
  }
  step('mobile screens checked');

  await browser.close();
  if (problems.length) { console.error(problems.join('\n')); process.exit(1); }
  console.log('ALL PURCHASING-PLAN E2E CHECKS PASSED');
})().catch(e => { console.error(e); console.error(problems.join('\n')); process.exit(1); });
