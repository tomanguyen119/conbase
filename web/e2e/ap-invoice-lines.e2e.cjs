/*
 * Supplier invoice lines end-to-end against a running stack (API + web). No mocks.
 *   BASE_URL=http://localhost:5173 TENANT=DEMO ADMIN_USER=admin ADMIN_PASS=... node e2e/ap-invoice-lines.e2e.cjs
 * Order: 100 bags of cement + 1,000 kg of steel; 30 bags and all the steel received. The accountant enters the supplier's invoice as printed
 * (cement in tonnes, steel grouped with transport, a discount line), takes the header from the line totals, posts it, then matches the lines to
 * the order lines in the order's unit (2 t = 40 bags). The three-way match shows 40 bags billed for 30 received and the unmatched amount.
 * Desktop + mobile; fails on console errors, 5xx or mobile overflow.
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
const NEW_PASS = 'Dong#HoaDon12345';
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
  await scope.getByRole('combobox', { name: label }).fill(text);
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

  // ---- Setup through the API ------------------------------------------------------------------------------------------------
  const token = await loginApi(ADMIN, ADMIN_PASS);
  const meInfo = await api(token, 'GET', '/api/auth/me');
  const companies = meInfo.companies.map(c => c.id);
  const roles = await api(token, 'GET', '/api/admin/roles');
  const investor = await api(token, 'POST', '/api/partners', { partnerName: `CĐT Dòng HĐ E2E ${run}`, partnerType: 'ORGANIZATION', isInvestor: true, isCustomer: true, status: 'ACTIVE', email: `cdthd${run}@example.vn` });
  const project = await api(token, 'POST', '/api/projects', { projectName: `Dòng hóa đơn E2E ${run}`, investorPartnerId: investor.id, contractValue: 50e9, budgetAmount: 40e9, currencyCode: 'VND', startDate: '2026-12-01', plannedEndDate: '2027-12-31' });
  const dir = await user(token, `gdhd${run}`, 'Giám đốc E2E', 'DIRECTOR', roles, companies);
  const acc = await user(token, `kthd${run}`, `Kế toán hóa đơn ${run}`, 'ACCOUNTANT', roles, companies);
  const wh = await api(token, 'POST', '/api/warehouses', { warehouseName: `Kho VLXD E2E ${run}`, warehouseType: 'SITE', projectId: project.id });
  const catalog = await api(token, 'GET', '/api/materials/catalog');
  const uomOf = code => catalog.uoms.find(u => u.uomCode === code) ?? catalog.uoms[0];
  const cat = await api(token, 'POST', '/api/materials/categories', { categoryCode: `HD${run}`, categoryName: `VLXD HĐ E2E ${run}`, sortOrder: 1 });
  const material = async (name, uom) => {
    const m = await api(token, 'POST', '/api/materials', { materialName: name, categoryId: cat.id, baseUomId: uomOf(uom).id, specification: 'E2E' });
    return api(token, 'POST', `/api/materials/${m.id}/status`, { status: 'ACTIVE' });
  };
  const cement = await material(`Xi măng PCB40 HĐ ${run}`, 'BAO');
  const steel = await material(`Thép D10 HĐ ${run}`, 'KG');
  const supplier = await vendor(token, `NCC VLXD dòng HĐ E2E ${run}`);
  let po = await api(token, 'POST', '/api/purchase-orders', { projectId: project.id, supplierPartnerId: supplier.partnerId, currencyCode: 'VND', deliveryWarehouseId: wh.id,
    lines: [{ materialId: cement.id, quantity: 100, unitPrice: 90000, vatRate: 10 }, { materialId: steel.id, quantity: 1000, unitPrice: 16000, vatRate: 10 }] });
  po = await api(token, 'POST', `/api/purchase-orders/${po.id}/submit`);
  await approve(dir.token, po.workflowInstanceId);
  po = await api(token, 'GET', `/api/purchase-orders/${po.id}`);
  const cl = po.lines.find(l => l.materialId === cement.id), sl = po.lines.find(l => l.materialId === steel.id);
  let receipt = await api(token, 'POST', `/api/stock-documents/from-po/${po.id}`, { warehouseId: wh.id });
  receipt = await api(token, 'PUT', `/api/stock-documents/${receipt.id}`, { docType: 'RECEIPT', warehouseId: wh.id, poId: po.id, rowVersion: receipt.rowVersion,
    lines: [{ materialId: cement.id, quantity: 30, poLineId: cl.id }, { materialId: steel.id, quantity: 1000, poLineId: sl.id }] });
  receipt = await api(token, 'POST', `/api/stock-documents/${receipt.id}/post`);
  step(`setup: ${po.poNo} 100 bao xi măng + 1.000 kg thép; nhận 30 bao + 1.000 kg (${receipt.docNo})`);

  // ---- 1. Enter the invoice as printed --------------------------------------------------------------------------------------
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, deviceScaleFactor: 1, locale: 'vi-VN' });
  const page = await ctx.newPage(); watch(page, 'accountant');
  await login(page, acc.userName, NEW_PASS);
  await menu(page, 'Hóa đơn mua vào');
  await page.getByRole('button', { name: 'Nhập hóa đơn' }).click();
  const d = page.getByRole('dialog');
  await pick(d, 'Nhà cung cấp', `NCC VLXD dòng HĐ E2E ${run}`);
  await pick(d, 'Dự án', project.projectCode);
  await d.getByLabel('Đơn mua hàng').selectOption(String(po.id));
  await d.getByLabel('Ký hiệu').fill('C26TAA');
  await d.getByLabel('Số hóa đơn').fill(`HD${run}`);
  const addLine = async (n, v) => {
    await d.getByRole('button', { name: 'Thêm dòng' }).click();
    const li = d.locator('ol > li').nth(n);
    await li.getByLabel(`Hàng hóa, dịch vụ dòng ${n + 1}`).fill(v.desc);
    if (v.uom) await li.getByLabel('ĐVT').fill(v.uom);
    if (v.qty) await li.getByLabel('Số lượng').fill(v.qty);
    if (v.price) await li.getByLabel('Đơn giá').fill(v.price);
    if (v.amount) await li.getByLabel('Thành tiền').fill(v.amount);
    await li.getByLabel('VAT %').fill('10');
  };
  await addLine(0, { desc: 'Xi măng Nghi Sơn PCB40 (bao 50kg)', uom: 'tấn', qty: '2', price: '1800000' });
  assert(await d.locator('ol > li').nth(0).getByLabel('Thành tiền').inputValue() === '3600000', 'amount = quantity × price');
  await addLine(1, { desc: 'Thép cuộn D10 + vận chuyển đến chân công trình', uom: 'lô', qty: '1', price: '16500000' });
  await addLine(2, { desc: 'Chiết khấu thương mại', amount: '-300000' });
  const totals = d.getByRole('status').filter({ hasText: 'Cộng các dòng' });
  await totals.getByText('19.800.000').waitFor();
  await d.getByRole('button', { name: 'Lấy tổng các dòng' }).click();
  assert(await d.getByLabel('Tiền hàng (chưa VAT)').inputValue() === '19800000', 'header subtotal from the lines');
  assert(await d.getByLabel('Tiền VAT').inputValue() === '1980000', 'header VAT from the lines');
  await d.getByRole('button', { name: 'Lấy tổng các dòng' }).waitFor({ state: 'detached' });
  await shot(page, 'hd-01-form', true);
  await d.getByRole('button', { name: 'Lưu' }).click();
  await toastText(page, 'Đã nhập hóa đơn.');
  await page.waitForURL(/\/ap-invoices\/\d+$/);
  const invId = idFrom(page, 'ap-invoices');
  const card = page.getByRole('list', { name: 'Dòng hàng trên hóa đơn' });
  await card.getByText('Chiết khấu – không ghép').waitFor();
  step('invoice entered as printed (tấn, grouped steel + transport, discount −300.000); header taken from the lines');

  // ---- 2. Post, then match in the order's unit ------------------------------------------------------------------------------
  await page.getByRole('button', { name: 'Ghi sổ' }).click();
  await page.getByRole('dialog').getByRole('button', { name: 'Ghi sổ' }).click();
  await toastText(page, 'Đã ghi sổ hóa đơn.');
  await page.getByText('Đã ghi sổ').first().waitFor();
  await page.getByRole('button', { name: 'Ghép dòng 1 với đơn hàng' }).click();
  let m = page.getByRole('dialog');
  await m.getByText('đơn vị tính của dòng đơn hàng').waitFor();
  await m.getByLabel('Dòng đơn hàng 1').selectOption(String(cl.id));
  assert(await m.getByLabel('Số tiền').inputValue() === '3600000', 'remaining line amount prefilled');
  await m.getByText('Còn ghép được 100').waitFor();
  await m.getByLabel('Số lượng (BAO)').fill('40');
  await shot(page, 'hd-02-match', true);
  await m.getByRole('button', { name: 'Lưu' }).click();
  await toastText(page, 'Đã lưu ghép dòng đơn hàng.');
  await card.getByText(/#1 Xi măng PCB40 HĐ/).waitFor();
  await page.getByRole('button', { name: 'Ghép dòng 2 với đơn hàng' }).click();
  m = page.getByRole('dialog');
  await m.getByLabel('Dòng đơn hàng 1').selectOption(String(sl.id));
  await m.getByLabel('Số lượng (KG)').fill('1000');
  await m.getByLabel('Số tiền').fill('16000000');
  await m.getByRole('button', { name: 'Lưu' }).click();
  await toastText(page, 'Đã lưu ghép dòng đơn hàng.');
  await card.getByText('Chưa ghép 500.000').waitFor();
  await page.getByText(/Đã ghép 19\.600\.000 \/ 19\.800\.000 tiền hàng/).waitFor();
  await shot(page, 'hd-03-detail', true);
  step('posted, then matched: 2 tấn → 40 bao; grouped steel line → 1.000 kg for 16.000.000, transport 500.000 left unmatched');

  // ---- 3. Three-way match per line -------------------------------------------------------------------------------------------
  await page.goto(`${BASE}/po-matching/${po.id}`);
  await page.getByRole('heading', { name: `Đối chiếu đơn ${po.poNo}` }).waitFor();
  await page.getByText('Vượt thực nhận 10 BAO').waitFor();
  await page.getByText(/tiền hàng trên hóa đơn chưa ghép theo dòng/).filter({ hasText: '200.000' }).waitFor();
  await page.getByText('3 dòng · đã ghép 19.600.000 ₫').waitFor();
  await shot(page, 'hd-04-po-matching', true);
  step('three-way match: 40 bao billed for 30 received is flagged; 200.000 billed without an order line (transport − discount)');

  // ---- 4. Mobile -------------------------------------------------------------------------------------------------------------------
  const mctx = await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' });
  const mp = await mctx.newPage(); watch(mp, 'mobile');
  await login(mp, acc.userName, NEW_PASS);
  for (const [url, name] of [[`/ap-invoices/${invId}`, 'hd-m1-detail'], [`/po-matching/${po.id}`, 'hd-m2-po-matching']]) {
    await mp.goto(BASE + url);
    await mp.waitForLoadState('networkidle');
    const over = (await mp.evaluate(() => document.documentElement.scrollWidth)) - mp.viewportSize().width;
    if (over > 1) problems.push(`[mobile] horizontal overflow ${over}px on ${url}`);
    await shot(mp, name, true);
  }
  await mp.goto(`${BASE}/ap-invoices/${invId}`);
  await mp.getByRole('button', { name: 'Ghép dòng 1 với đơn hàng' }).click();
  await mp.getByRole('dialog').getByLabel('Dòng đơn hàng 1').waitFor();
  await shot(mp, 'hd-m3-match');
  step('mobile pages');

  await browser.close();
  if (problems.length) { console.error(problems.join('\n')); process.exit(1); }
  console.log('ALL GOOD');
})().catch(e => { console.error(e); console.error(problems.join('\n')); process.exit(1); });
