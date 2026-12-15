/*
 * Assets (V047) against a running stack (API + web). No mocks.
 *   BASE_URL=http://localhost:5173 TENANT=DEMO ADMIN_USER=admin ADMIN_PASS=... node e2e/asset-lifecycle.e2e.cjs
 * Setup (API): active project, supplier, draft supply contract, two company warehouses.
 * UI: add an owned machine with its purchase contract into warehouse 1 → book value after 12 months shown; transfer to warehouse 2; asset count of
 * warehouse 2 (client check on "ở nơi khác" without a note, found + broken, complete with a conclusion, print 05-TSCĐ); sale disposal (buyer required,
 * preview of book value and gain / loss, numbered minutes, print 02-TSCĐ); list filtered by warehouse. Desktop + mobile; fails on console errors,
 * unexpected 4xx, 5xx or overflow.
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
const NEW_PASS = 'Taisan#E2E123456';
fs.mkdirSync(OUT, { recursive: true });

const problems = [];
/** 4xx answers the test provokes on purpose ("METHOD path status"), each allowed once; any other 4xx/5xx fails the run. */
const expected = [];
function watch(page, tag) {
  page.on('console', m => { if (m.type() === 'error' && !/status of 4\d\d/.test(m.text())) problems.push(`[${tag}] console: ${m.text()}`); });
  page.on('pageerror', e => problems.push(`[${tag}] pageerror: ${e.message}`));
  page.on('response', r => {
    if (r.status() >= 500) problems.push(`[${tag}] ${r.status()} ${r.url()}`);
    else if (r.status() >= 400 && r.url().includes('/api/')) {
      const key = `${r.request().method()} ${new URL(r.url()).pathname} ${r.status()}`;
      const i = expected.indexOf(key);
      if (i >= 0) expected.splice(i, 1); else problems.push(`[${tag}] unexpected ${key}`);
    }
  });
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
const loginApi = async (user, pass) => (await api('', 'POST', '/api/auth/login', { tenantCode: TENANT, userName: user, password: pass })).accessToken;
async function user(token, name, fullName, roleCode, roles, companies) {
  const u = await api(token, 'POST', '/api/admin/users', { userName: name, fullName, email: `${name}@example.vn`, phone: null, password: 'Temp#Pass12345', userType: 'INTERNAL', partnerId: null, departmentId: null, hrOnlineEmployeeRef: null, companyIds: companies });
  await api(token, 'POST', `/api/admin/users/${u.id}/roles`, { roleId: roles.find(r => r.roleCode === roleCode).id, scopeType: 'TENANT', companyId: null, branchId: null, departmentId: null, projectId: null, validFrom: null, validTo: null });
  const t = await loginApi(name, 'Temp#Pass12345');
  await api(t, 'POST', '/api/auth/change-password', { currentPassword: 'Temp#Pass12345', newPassword: NEW_PASS });
  return loginApi(name, NEW_PASS);
}
async function approve(dirToken, instanceId) {
  const tasks = await api(dirToken, 'GET', '/api/workflow/tasks?pageSize=200');
  const t = tasks.items.find(x => x.instanceId === instanceId);
  assert(t, `director has a task for instance ${instanceId}`);
  await api(dirToken, 'POST', `/api/workflow/tasks/${t.taskId}/act`, { action: 'APPROVE', comment: 'Đồng ý (E2E)' });
}
async function pick(scope, label, text) {
  await scope.getByLabel(label).fill(text);
  await scope.page().getByRole('option', { name: new RegExp(text) }).first().click();
}
const vnToday = () => new Date(Date.now() + 7 * 3600e3).toISOString().slice(0, 10);
const yearAgo = d => `${Number(d.slice(0, 4)) - 1}${d.slice(4)}`;
const money = n => `${new Intl.NumberFormat('vi-VN').format(n)} ₫`;

(async () => {
  const token = await loginApi(ADMIN, ADMIN_PASS);
  const roles = await api(token, 'GET', '/api/admin/roles');
  const me = await api(token, 'GET', '/api/auth/me');
  const companies = me.companies.map(c => c.id);
  const dir = await user(token, `gdts${run}`, 'Giám đốc E2E tài sản', 'DIRECTOR', roles, companies);
  const investor = await api(token, 'POST', '/api/partners', { partnerName: `CĐT Tài sản E2E ${run}`, partnerType: 'ORGANIZATION', taxCode: `07${run}99`, isInvestor: true, isCustomer: true, status: 'ACTIVE', email: `ts${run}@example.vn` });
  const supplier = await api(token, 'POST', '/api/partners', { partnerName: `NCC Máy E2E ${run}`, partnerType: 'ORGANIZATION', taxCode: `08${run}99`, isSupplier: true, status: 'ACTIVE', email: `ncc${run}@example.vn` });
  const buyer = await api(token, 'POST', '/api/partners', { partnerName: `Bên mua máy cũ E2E ${run}`, partnerType: 'ORGANIZATION', taxCode: `09${run}99`, isCustomer: true, status: 'ACTIVE', email: `mua${run}@example.vn` });
  let project = await api(token, 'POST', '/api/projects', { projectName: `Tài sản E2E ${run}`, investorPartnerId: investor.id, contractValue: 5e9, budgetAmount: 4e9, currencyCode: 'VND', startDate: '2026-01-01', plannedEndDate: '2027-12-31', projectManagerUserId: me.userId });
  await approve(dir, await api(token, 'POST', `/api/projects/${project.id}/submit-activation`));
  project = await api(token, 'GET', `/api/projects/${project.id}`);
  const supply = await api(token, 'POST', '/api/contracts', {
    contractType: 'SUPPLY', projectId: project.id, partnerId: supplier.id, contractName: `Mua máy xúc E2E ${run}`, signedDate: '2025-11-01', currencyCode: 'VND',
    originalValue: 1_320_000_000, vatRate: 10, advancePercent: 0, retentionPercent: 0, warrantyMonths: 12, pricingType: 'LUMP_SUM',
    paymentTerms: [{ description: 'Thanh toán khi giao máy', termType: 'PROGRESS', percent: 100, dueDays: 15 }],
  });
  const wh1 = await api(token, 'POST', '/api/warehouses', { warehouseName: `Kho thiết bị E2E ${run}`, warehouseType: 'CENTRAL', projectId: null });
  const wh2 = await api(token, 'POST', '/api/warehouses', { warehouseName: `Bãi máy E2E ${run}`, warehouseType: 'CENTRAL', projectId: null });
  step(`setup: supply contract ${supply.contractNo}, warehouses ${wh1.warehouseCode} / ${wh2.warehouseCode}`);

  const browser = await chromium.launch();
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, locale: 'vi-VN' });
  const page = await ctx.newPage(); watch(page, 'desktop');
  await login(page);
  const today = vnToday();
  const bought = yearAgo(today);
  const name = `Máy xúc E2E ${run}`;

  // ---- create with contract + warehouse --------------------------------------------------------------------------------------
  await page.goto(`${BASE}/equipment`);
  await page.getByRole('button', { name: 'Thêm thiết bị' }).click();
  const fd = page.getByRole('dialog', { name: 'Thêm thiết bị' });
  await fd.getByLabel('Tên thiết bị').fill(name);
  await fd.getByLabel('Ngày mua / nhận').fill(bought);
  await fd.getByLabel('Nguyên giá').fill('1200000000');
  await fd.getByLabel('Thời gian sử dụng (tháng)').fill('120');
  await fd.getByLabel('Hợp đồng mua').selectOption(String(supply.id));
  await fd.getByLabel('Nhập vào kho').selectOption(String(wh1.id));
  await shot(page, 'as-01-create');
  await fd.getByRole('button', { name: 'Lưu' }).click();
  await page.getByRole('heading', { name }).waitFor();
  const eqId = Number(page.url().match(/equipment\/(\d+)/)[1]);
  await page.getByText(`Kho ${wh1.warehouseCode} – ${wh1.warehouseName}`).waitFor();
  await page.getByRole('link', { name: new RegExp(supply.contractNo) }).waitFor();
  await page.getByText(money(120_000_000), { exact: true }).waitFor();
  await page.getByText(money(1_080_000_000), { exact: true }).waitFor();
  await shot(page, 'as-02-detail');
  step('asset created in a warehouse, linked to its purchase contract; 12 of 120 months depreciated → book value 1.080.000.000');

  // ---- transfer -------------------------------------------------------------------------------------------------------------
  await page.getByRole('button', { name: 'Chuyển kho' }).click();
  const td = page.getByRole('dialog', { name: /Chuyển kho/ });
  assert(!(await td.getByLabel('Kho nhận').locator(`option[value="${wh1.id}"]`).count()), 'current warehouse not offered');
  await td.getByLabel('Kho nhận').selectOption(String(wh2.id));
  await td.getByLabel('Ghi chú').fill('Chuyển ra bãi');
  await td.getByRole('button', { name: 'Chuyển kho' }).click();
  await td.waitFor({ state: 'hidden' });
  await page.getByText(`Kho ${wh2.warehouseCode} – ${wh2.warehouseName}`).waitFor();
  await page.getByRole('tab', { name: /Nhập \/ chuyển kho/ }).click();
  const moves = page.getByRole('tabpanel').getByRole('listitem');
  await moves.first().waitFor();
  assert(await moves.count() === 2, `two moves (got ${await moves.count()})`);
  assert((await moves.first().innerText()).includes('Chuyển kho'), 'latest move is the transfer');
  step('transferred to the second warehouse; history lists receive + transfer');

  // list filtered by warehouse
  await page.goto(`${BASE}/equipment?warehouseId=${wh2.id}`);
  const table = page.getByRole('table', { name: 'Danh sách thiết bị' });
  await table.getByText(name).waitFor();
  assert(await table.locator('tbody tr').count() === 1, 'one asset in the second warehouse');
  await table.getByText(`Kho ${wh2.warehouseName}`).waitFor();
  step('list shows the location and filters by warehouse');

  // ---- asset count ----------------------------------------------------------------------------------------------------------
  await page.goto(`${BASE}/asset-counts`);
  await page.getByRole('heading', { name: 'Kiểm kê tài sản' }).waitFor();
  await page.getByRole('button', { name: 'Lập biên bản kiểm kê' }).click();
  const cd = page.getByRole('dialog', { name: 'Lập biên bản kiểm kê tài sản' });
  await cd.getByLabel('Phạm vi').selectOption('WAREHOUSE');
  await cd.getByRole('button', { name: 'Lập biên bản' }).click();
  await cd.getByText('Chọn kho.').waitFor();
  await cd.getByLabel('Kho').selectOption(String(wh2.id));
  await cd.getByLabel('Ban kiểm kê').fill('Ông Nguyễn Văn An – Phó giám đốc – Trưởng ban\nBà Lê Thị Hoa – Kế toán');
  await cd.getByRole('button', { name: 'Lập biên bản' }).click();
  await page.getByRole('heading', { name: /^Kiểm kê tài sản KKTS/ }).waitFor();
  const countId = Number(page.url().match(/asset-counts\/(\d+)/)[1]);
  const line = page.getByRole('listitem', { name: new RegExp(name) });
  assert(await page.getByRole('list').last().getByRole('listitem').count() === 1, 'snapshot holds the one asset of the warehouse');
  await page.getByRole('button', { name: 'Hoàn thành kiểm kê' }).click();
  const done = page.getByRole('dialog', { name: 'Hoàn thành kiểm kê' });
  await done.getByText(/Còn 1 tài sản chưa kiểm/).waitFor();
  assert(await done.getByRole('button', { name: 'Hoàn thành' }).isDisabled(), 'cannot complete with unchecked lines');
  await done.getByRole('button', { name: 'Hủy' }).click();
  const code = (await api(token, 'GET', `/api/equipment/${eqId}`)).equipmentCode;
  await line.getByLabel(`Kết quả ${code}`).selectOption('ELSEWHERE');
  await line.getByRole('button', { name: `Lưu ${code}` }).click();
  await line.getByRole('alert').filter({ hasText: 'Ghi rõ tài sản đang ở đâu.' }).waitFor();
  await line.getByLabel(`Kết quả ${code}`).selectOption('FOUND');
  await line.getByLabel(`Tình trạng thực tế ${code}`).selectOption('BROKEN');
  await line.getByLabel(`Ghi chú ${code}`).fill('Gãy răng gầu');
  await line.getByRole('button', { name: `Lưu ${code}` }).click();
  await page.getByText('Còn 0 tài sản chưa kiểm.').waitFor();
  await shot(page, 'as-03-count', true);
  await page.getByRole('button', { name: 'Hoàn thành kiểm kê' }).click();
  await done.getByLabel('Kết luận và kiến nghị xử lý').fill('Sửa chữa gầu trước khi điều động.');
  await done.getByRole('button', { name: 'Hoàn thành' }).click();
  await done.waitFor({ state: 'hidden' });
  await page.getByText('Đã hoàn thành', { exact: true }).first().waitFor();
  await page.getByText(/Còn 1 chênh lệch chưa xử lý/).waitFor();
  const count = await api(token, 'GET', `/api/asset-counts/${countId}`);
  assert(count.status === 'COMPLETED' && count.conditionChanged === 1 && count.found === 1, 'count completed: 1 found, condition changed');
  assert((await api(token, 'GET', `/api/equipment/${eqId}`)).condition === 'AVAILABLE', 'the count changes no asset');
  step(`asset count ${count.countNo}: client check, found + broken, completed; the asset is unchanged`);

  const cp = await ctx.newPage(); watch(cp, 'print-count');
  await cp.goto(`${BASE}/print/asset-counts/${countId}`);
  await cp.getByRole('heading', { name: 'Biên bản kiểm kê tài sản cố định' }).waitFor();
  await cp.getByText('Mẫu số 05 – TSCĐ').waitFor();
  await cp.getByText(/Gãy răng gầu/).waitFor();
  await cp.getByText('Sửa chữa gầu trước khi điều động.', { exact: false }).waitFor();
  await shot(cp, 'as-04-count-print', true);
  await cp.close();
  step('count minutes print (05-TSCĐ)');

  // ---- disposal -------------------------------------------------------------------------------------------------------------
  await page.goto(`${BASE}/equipment/${eqId}`);
  await page.getByRole('button', { name: 'Thanh lý' }).click();
  const dd = page.getByRole('dialog', { name: `Thanh lý ${code}` });
  await dd.getByLabel('Hình thức').selectOption('SALE');
  await dd.getByLabel('Giá trị thu hồi (VND)').fill('1000000000');
  await dd.getByLabel('Chi phí thanh lý (VND)').fill('20000000');
  await dd.getByLabel('Lý do').fill('Máy hỏng gầu, chi phí sửa lớn – bán thanh lý');
  await dd.getByRole('button', { name: 'Thanh lý' }).click();
  await dd.getByText('Bán thanh lý phải có bên mua.').waitFor();
  await pick(dd, 'Bên mua / nhận', `Bên mua máy cũ E2E ${run}`);
  await dd.getByLabel('Ban thanh lý').fill('Ông Nguyễn Văn An – Trưởng ban');
  await dd.getByText(money(1_080_000_000), { exact: true }).waitFor();
  await dd.getByText(`-${money(100_000_000)}`, { exact: true }).waitFor();
  await shot(page, 'as-05-dispose');
  await dd.getByRole('button', { name: 'Thanh lý' }).click();
  await dd.waitFor({ state: 'hidden' });
  const disposed = await api(token, 'GET', `/api/equipment/${eqId}`);
  assert(disposed.status === 'DISPOSED' && disposed.disposal?.disposalNo?.startsWith('TLTS') && disposed.disposal.gainLoss === -100_000_000 && disposed.currentWarehouseId == null,
    `disposed with numbered minutes and gain/loss −100.000.000 (got ${JSON.stringify(disposed.disposal)})`);
  await page.getByRole('heading', { name: `Biên bản thanh lý ${disposed.disposal.disposalNo}` }).waitFor();
  await shot(page, 'as-06-disposed', true);
  step(`disposal ${disposed.disposal.disposalNo}: buyer required, preview book value 1.080.000.000 and loss 100.000.000`);

  const dp = await ctx.newPage(); watch(dp, 'print-disposal');
  await dp.goto(`${BASE}/print/equipment/${eqId}/disposal`);
  await dp.getByRole('heading', { name: 'Biên bản thanh lý TSCĐ' }).waitFor();
  await dp.getByText('Mẫu số 02 – TSCĐ').waitFor();
  await dp.getByText(buyer.partnerName, { exact: false }).waitFor();
  await dp.getByText(supply.contractNo).waitFor();
  await shot(dp, 'as-07-disposal-print', true);
  await dp.close();
  step('disposal minutes print (02-TSCĐ)');

  // ---- mobile --------------------------------------------------------------------------------------------------------------
  const mctx = await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' });
  const mp = await mctx.newPage(); watch(mp, 'mobile');
  await login(mp);
  for (const url of ['/equipment', `/equipment/${eqId}`, '/asset-counts', `/asset-counts/${countId}`]) {
    await mp.goto(`${BASE}${url}`);
    await mp.getByRole('heading', { level: 1 }).first().waitFor();
    await mp.waitForLoadState('networkidle');
    // a mobile layout viewport widens to fit wide content (innerWidth grows), so compare with the device width
    const overflow = await mp.evaluate(() => document.documentElement.scrollWidth) - mp.viewportSize().width;
    assert(overflow <= 1, `mobile ${url}: no horizontal overflow (got ${overflow}px)`);
  }
  await shot(mp, 'as-08-mobile', true);
  step('mobile: asset list, asset, counts and count without page overflow');

  await browser.close();
  if (expected.length) problems.push(`expected refusals not seen: ${expected.join(', ')}`);
  if (problems.length) { console.error(problems.join('\n')); process.exit(1); }
  console.log('Asset lifecycle E2E passed.');
})().catch(e => { console.error(e); console.error(problems.join('\n')); process.exit(1); });
