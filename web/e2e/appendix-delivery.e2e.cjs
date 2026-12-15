/*
 * Procurement round 3 end-to-end against a running stack (API + web). No mocks.
 *   BASE_URL=http://localhost:5173 TENANT=DEMO ADMIN_USER=admin ADMIN_PASS=... node e2e/appendix-delivery.e2e.cjs
 * Framework contract → price appendix PL-01 in the UI (approved) → order takes the new price → buyer splits it into two deliveries,
 * sends it → the supplier confirms dispatch of one and reports a new date for the other in the supplier portal (UI) → the buyer sees both →
 * keeper receives the dispatched one from the inbox (UI) → posting closes it DELIVERED.
 * Desktop + mobile screenshots; fails on console errors, 5xx or mobile overflow.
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
const NEW_PASS = 'Giao#Hang12345';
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
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, deviceScaleFactor: 1, locale: 'vi-VN' });
  const page = await ctx.newPage(); watch(page, 'admin');
  const today = new Date(Date.now() - new Date().getTimezoneOffset() * 60000).toISOString().slice(0, 10);
  const plus = n => new Date(Date.parse(today) + n * 86400000).toISOString().slice(0, 10);

  // ---- Setup through the API ------------------------------------------------------------------------------------------------
  const token = await loginApi(ADMIN, ADMIN_PASS);
  const meInfo = await api(token, 'GET', '/api/auth/me');
  const companies = meInfo.companies.map(c => c.id);
  const roles = await api(token, 'GET', '/api/admin/roles');
  const investor = await api(token, 'POST', '/api/partners', { partnerName: `CĐT Giao hàng E2E ${run}`, partnerType: 'ORGANIZATION', isInvestor: true, isCustomer: true, status: 'ACTIVE', email: `cdtgh${run}@example.vn` });
  const project = await api(token, 'POST', '/api/projects', { projectName: `Phụ lục & giao hàng E2E ${run}`, investorPartnerId: investor.id, contractValue: 50e9, budgetAmount: 40e9, currencyCode: 'VND', startDate: '2026-12-01', plannedEndDate: '2027-12-31' });
  const dir = await user(token, `gdgh${run}`, 'Giám đốc E2E', 'DIRECTOR', roles, companies);
  const keeper = await user(token, `tkgh${run}`, `Thủ kho GH ${run}`, 'WAREHOUSE', roles, companies);
  const wh = await api(token, 'POST', '/api/warehouses', { warehouseName: `Kho xi măng E2E ${run}`, warehouseType: 'SITE', projectId: project.id, keeperUserId: keeper.id });
  const catalog = await api(token, 'GET', '/api/materials/catalog');
  const uom = catalog.uoms.find(u => u.uomCode === 'BAO') ?? catalog.uoms[0];
  const cat = await api(token, 'POST', '/api/materials/categories', { categoryCode: `GH${run}`, categoryName: `Xi măng GH E2E ${run}`, sortOrder: 1 });
  let cement = await api(token, 'POST', '/api/materials', { materialName: `Xi măng GH ${run}`, categoryId: cat.id, baseUomId: uom.id, specification: 'PCB40' });
  cement = await api(token, 'POST', `/api/materials/${cement.id}/status`, { status: 'ACTIVE' });
  const supplier = await vendor(token, `NCC Xi măng GH E2E ${run}`);
  let contract = await api(token, 'POST', '/api/contracts', {
    contractType: 'SUPPLY', projectId: project.id, partnerId: supplier.partnerId, contractName: `HĐ nguyên tắc xi măng ${run}`, signedDate: plus(-5), effectiveDate: plus(-5),
    expiryDate: plus(90), currencyCode: 'VND', originalValue: 0, vatRate: 8, advancePercent: 0, retentionPercent: 0, warrantyMonths: 0, pricingType: 'UNIT_PRICE',
    isFramework: true, frameworkCeiling: 100_000_000, priceItems: [{ materialId: cement.id, unitPrice: 85000, vatRate: 8, maxQuantity: 300, note: null }],
  });
  contract = await api(token, 'POST', `/api/contracts/${contract.id}/submit`);
  await approve(dir.token, contract.workflowInstanceId);
  step(`setup: framework contract ${contract.contractNo} approved, cement 85.000/bao, cap 300`);

  // ---- 1. Price-adjustment appendix through the UI ---------------------------------------------------------------------------
  await login(page, ADMIN, ADMIN_PASS);
  await page.goto(`${BASE}/contracts/${contract.id}`);
  await page.getByRole('button', { name: 'Lập phụ lục giá' }).click();
  let d = page.getByRole('dialog');
  await d.getByRole('combobox', { name: 'Vật tư 1' }).fill(`Xi măng GH ${run}`);
  await d.getByRole('option', { name: new RegExp(`Xi măng GH ${run}`) }).first().click();
  await d.getByText(/Giá đang áp dụng 85\.000/).waitFor();
  await d.getByLabel(/^Đơn giá mới/).fill('90000');
  await d.getByLabel('KL tối đa').fill('400');
  await d.getByLabel(/^Hạn mức mới/).fill('150000000');
  await d.getByLabel('Nội dung / căn cứ điều chỉnh').fill('Giá xi măng tăng theo thông báo nhà máy');
  await shot(page, 'gh-01-appendix-form', true);
  await d.getByRole('button', { name: 'Lưu nháp' }).click();
  await toastText(page, 'Đã tạo phụ lục PL-01');
  await page.getByRole('heading', { name: /Phụ lục PL-01/ }).waitFor();
  await page.getByRole('button', { name: 'Trình duyệt' }).click();
  await page.getByRole('dialog').getByRole('button', { name: 'Trình duyệt' }).click();
  await toastText(page, 'Đã trình duyệt phụ lục');
  const apxId = Number(new URL(page.url()).searchParams.get('appendix'));
  const apx = await api(token, 'GET', `/api/price-appendices/${apxId}`);
  assert(apx.status === 'PENDING_APPROVAL', `appendix pending (${apx.status})`);
  await approve(dir.token, apx.workflowInstanceId);
  await page.goto(`${BASE}/contract-appendices/${apxId}`);
  await page.waitForURL(new RegExp(`/contracts/${contract.id}\\?tab=appendices&appendix=${apxId}`));
  await page.getByText('Đã duyệt').first().waitFor();
  await shot(page, 'gh-02-appendix-approved', true);
  await page.goto(`${BASE}/contracts/${contract.id}?tab=lines`);
  await page.getByText(/theo PL-01 từ/).waitFor();
  await shot(page, 'gh-03-price-list', true);
  step('appendix PL-01 created in the UI, approved → price list shows 90.000 "theo PL-01"');

  // ---- 2. Order takes the new price; split into deliveries in the UI ---------------------------------------------------------
  let po = await api(token, 'POST', '/api/purchase-orders', { projectId: project.id, supplierPartnerId: supplier.partnerId, currencyCode: 'VND', contractId: contract.id, deliveryWarehouseId: wh.id, expectedDeliveryDate: plus(3), lines: [{ materialId: cement.id, quantity: 350, unitPrice: 1, vatRate: 0 }] });
  assert(po.lines[0].unitPrice === 90000, `order priced from the appendix (${po.lines[0].unitPrice})`);
  po = await api(token, 'POST', `/api/purchase-orders/${po.id}/submit`);
  await approve(dir.token, po.workflowInstanceId);
  await page.goto(`${BASE}/purchase-orders/${po.id}?tab=deliveries`);
  await page.getByRole('button', { name: 'Lập đợt giao' }).click();
  d = page.getByRole('dialog');
  await d.getByLabel(/^Số lượng giao/).fill('200');
  await d.getByLabel('Đơn vị vận chuyển').fill('Vận tải An Phát');
  await shot(page, 'gh-04-delivery-form', true);
  await d.getByRole('button', { name: 'Lập đợt giao' }).click();
  await toastText(page, 'Đã lập đợt giao GH-01');
  await page.getByRole('button', { name: 'Lập đợt giao' }).click();
  d = page.getByRole('dialog');
  assert(await d.getByLabel(/^Số lượng giao/).inputValue() === '150', 'second delivery prefilled with the 150 left');
  await d.getByRole('button', { name: 'Lập đợt giao' }).click();
  await toastText(page, 'Đã lập đợt giao GH-02');
  assert((await api(supplier.token, 'GET', `/api/portal/purchase-orders/${po.id}/deliveries`)).length === 0, 'supplier sees no delivery before the order is sent');
  await api(token, 'POST', `/api/purchase-orders/${po.id}/send`);
  step('order 350 bao @ 90.000 split into GH-01 (200) and GH-02 (150), then sent to the supplier');

  // ---- 2b. Supplier portal: confirm dispatch, report a new date ----------------------------------------------------------------
  const sctx = await browser.newContext({ viewport: { width: 1366, height: 900 }, deviceScaleFactor: 1, locale: 'vi-VN' });
  const sp = await sctx.newPage(); watch(sp, 'supplier');
  await login(sp, supplier.user, NEW_PASS, true);
  await sp.goto(`${BASE}/portal/orders/${po.id}`);
  await sp.getByRole('heading', { name: 'Lịch giao hàng' }).waitFor();
  const s1 = sp.getByRole('listitem').filter({ hasText: 'GH-01' }).first();
  await s1.getByRole('button', { name: 'Xác nhận xuất hàng' }).click();
  d = sp.getByRole('dialog');
  await d.getByRole('button', { name: 'Xác nhận' }).click();
  await d.getByText('Nhập biển số xe để thủ kho đón hàng.').waitFor();
  await d.getByLabel(/Biển số xe/).fill('29C-123.45');
  await shot(sp, 'gh-05a-portal-dispatch');
  await d.getByRole('button', { name: 'Xác nhận' }).click();
  await toastText(sp, 'Đã ghi nhận xuất hàng');
  await s1.getByText('Đang vận chuyển').waitFor();
  const s2 = sp.getByRole('listitem').filter({ hasText: 'GH-02' }).first();
  await s2.getByRole('button', { name: 'Báo đổi ngày giao' }).click();
  d = sp.getByRole('dialog');
  await d.getByLabel(/Ngày giao mới/).fill(plus(10));
  await d.getByText(/giao chậm so với hẹn ban đầu/).waitFor();
  await d.getByLabel(/Lý do/).fill('Nhà máy bảo trì lò');
  await d.getByRole('button', { name: 'Gửi bên mua' }).click();
  await toastText(sp, 'Đã đổi ngày giao');
  await s2.getByText('Giao chậm').waitFor();
  await s2.getByText(/NCC báo: Nhà máy bảo trì lò/).waitFor();
  assert(await s1.getByRole('button').count() === 0, 'no action left on a dispatched delivery in the portal');
  await shot(sp, 'gh-05b-portal-deliveries', true);
  const buyerNotes = await api(token, 'GET', '/api/notifications?pageSize=50');
  assert(buyerNotes.items.some(n => /NCC báo đổi ngày giao GH-02/.test(n.title)), 'buyer notified of the new date');
  await page.goto(`${BASE}/purchase-orders/${po.id}?tab=deliveries`);
  await page.getByRole('listitem').filter({ hasText: 'GH-01' }).first().getByText('Đang vận chuyển').waitFor();
  await page.getByRole('listitem').filter({ hasText: 'GH-02' }).first().getByText(/NCC báo: Nhà máy bảo trì lò/).waitFor();
  await shot(page, 'gh-05-deliveries', true);
  step('supplier confirmed GH-01 dispatch (plate required) and moved GH-02 with a reason in the portal; buyer notified and sees both');

  // ---- 3. Keeper receives the shipment from the inbox ------------------------------------------------------------------------
  const notes = await api(keeper.token, 'GET', '/api/notifications?pageSize=50');
  assert(notes.items.some(n => /NCC đã xuất hàng đợt GH-01/.test(n.title)), 'keeper notified that the supplier dispatched GH-01');
  const kctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, deviceScaleFactor: 1, locale: 'vi-VN' });
  const kp = await kctx.newPage(); watch(kp, 'keeper');
  await login(kp, keeper.userName, NEW_PASS);
  await kp.goto(`${BASE}/pending-receipts?mine=true`);
  const row = kp.getByRole('row').filter({ hasText: po.poNo });
  await row.getByText('Đợt GH-01').waitFor();
  await shot(kp, 'gh-06-pending-receipts');
  await row.getByRole('button', { name: 'Nhập kho' }).click();
  d = kp.getByRole('dialog');
  const sel = d.getByLabel('Đợt giao hàng');
  assert(/GH-01/.test(await sel.locator('option:checked').innerText()), 'GH-01 preselected');
  await shot(kp, 'gh-07-receive-dialog');
  await d.getByRole('button', { name: 'Lập phiếu nhập' }).click();
  await kp.waitForURL(/\/stock-documents\/\d+$/);
  const docId = idFrom(kp, 'stock-documents');
  const doc = await api(keeper.token, 'GET', `/api/stock-documents/${docId}`);
  assert(doc.lines.length === 1 && doc.lines[0].quantity === 200, `receipt for the shipment's 200 (${doc.lines[0]?.quantity})`);
  await api(keeper.token, 'POST', `/api/stock-documents/${docId}/post`);
  const dels = await api(token, 'GET', `/api/purchase-orders/${po.id}/deliveries`);
  const g1 = dels.find(x => x.deliveryNo === 'GH-01');
  assert(g1.status === 'DELIVERED' && g1.actualDate === today && g1.stockDocumentId === docId, `GH-01 delivered by the receipt (${g1.status} ${g1.actualDate})`);
  await page.goto(`${BASE}/purchase-orders/${po.id}?tab=deliveries`);
  await page.getByRole('listitem').filter({ hasText: 'GH-01' }).first().getByText('Đã nhận').waitFor();
  await shot(page, 'gh-08-delivered', true);
  step(`keeper received GH-01 from the inbox (${doc.docNo}) → posted → GH-01 DELIVERED`);

  // ---- 4. Mobile ----------------------------------------------------------------------------------------------------------------
  const mctx = await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' });
  const msp = await (await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' })).newPage(); watch(msp, 'mobile-supplier');
  await login(msp, supplier.user, NEW_PASS, true);
  await msp.goto(`${BASE}/portal/orders/${po.id}`);
  await msp.getByRole('heading', { name: 'Lịch giao hàng' }).waitFor();
  const sover = (await msp.evaluate(() => document.documentElement.scrollWidth)) - msp.viewportSize().width;
  if (sover > 1) problems.push(`[mobile-supplier] horizontal overflow ${sover}px on portal order`);
  await shot(msp, 'gh-m0-portal-deliveries', true);
  const mp = await mctx.newPage(); watch(mp, 'mobile');
  await login(mp, ADMIN, ADMIN_PASS);
  for (const [url, name] of [[`/purchase-orders/${po.id}?tab=deliveries`, 'gh-m1-deliveries'], [`/contracts/${contract.id}?tab=appendices&appendix=${apxId}`, 'gh-m2-appendix'], ['/pending-receipts', 'gh-m3-pending']]) {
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
