/*
 * "Dự toán thi công & BOQ" (menu group "Thi công") and work packages built from the estimate, against a running stack (API + web). No mocks.
 *   BASE_URL=http://localhost:5173 TENANT=DEMO ADMIN_USER=admin ADMIN_PASS=... node e2e/estimate.e2e.cjs
 * 1. Menu "Thi công" → "Dự toán thi công & BOQ" → BOQ list across projects, filters, create a project estimate from the list.
 * 2. Work package (UI): items picked from the approved estimate (quantity still free) + a new item outside the estimate → saved, detail shows both.
 * 3. The estimate quantity is shared: a second package only sees what is left; editing the first counts its own quantity as free again.
 * 4. Subcontract RFQ from the package carries both kinds of lines. Probes: the sources API needs sign-in and checks the package's project.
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
async function login(page, user, pass) {
  await page.goto(`${BASE}/login`);
  await page.getByLabel('Mã doanh nghiệp').fill(TENANT);
  await page.getByLabel('Tên đăng nhập').fill(user);
  await page.getByLabel(/^Mật khẩu\*?$/).fill(pass);
  await page.getByRole('button', { name: 'Đăng nhập' }).click();
}
async function toastText(page, text) { await page.getByRole('status').filter({ hasText: text }).first().waitFor({ timeout: 15000 }); }
async function call(token, method, url, body) {
  const r = await fetch(BASE + url, { method, headers: { 'Content-Type': 'application/json', ...(token ? { Authorization: `Bearer ${token}` } : {}) }, body: body ? JSON.stringify(body) : undefined });
  return { status: r.status, json: await r.json().catch(() => null) };
}
async function api(token, method, url, body) {
  const { status, json } = await call(token, method, url, body);
  if (status >= 300) throw new Error(`${method} ${url} → ${status} ${JSON.stringify(json?.error)}`);
  return json.data;
}
async function pick(scope, label, text) {
  await scope.getByLabel(label).fill(text);
  await scope.page().getByRole('option', { name: new RegExp(text) }).first().click();
}
const loginApi = async (user, pass) => (await api('', 'POST', '/api/auth/login', { tenantCode: TENANT, userName: user, password: pass })).accessToken;
const idFrom = (page, seg) => Number(new URL(page.url()).pathname.split(`/${seg}/`)[1]);

async function approve(dirToken, instanceId) {
  const tasks = await api(dirToken, 'GET', '/api/workflow/tasks?pageSize=200');
  const t = tasks.items.find(x => x.instanceId === instanceId);
  assert(t, `director has a task for instance ${instanceId}`);
  await api(dirToken, 'POST', `/api/workflow/tasks/${t.taskId}/act`, { action: 'APPROVE', comment: 'Đồng ý (E2E)' });
}
(async () => {
  const browser = await chromium.launch();
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, deviceScaleFactor: 1, locale: 'vi-VN' });
  const page = await ctx.newPage(); watch(page, 'admin');

  // ---- setup through the API: project, approver, approved estimate (section A: A.1 100 m3, A.2 20 m3) -----------------------
  const token = await loginApi(ADMIN, ADMIN_PASS);
  const investor = await api(token, 'POST', '/api/partners', { partnerName: `CĐT Dự toán E2E ${run}`, partnerType: 'ORGANIZATION', isInvestor: true, isCustomer: true, status: 'ACTIVE', email: `dt${run}@example.vn` });
  const project = await api(token, 'POST', '/api/projects', { projectName: `Nhà xưởng dự toán E2E ${run}`, investorPartnerId: investor.id, contractValue: 20e9, budgetAmount: 15e9, currencyCode: 'VND', startDate: '2026-12-01', plannedEndDate: '2027-12-31' });
  const roles = await api(token, 'GET', '/api/admin/roles');
  const companies = (await api(token, 'GET', '/api/auth/me')).companies.map(c => c.id);
  const dirName = `gddt${run}`;
  const dirUser = await api(token, 'POST', '/api/admin/users', { userName: dirName, fullName: 'Giám đốc dự toán E2E', email: `${dirName}@example.vn`, phone: null, password: 'Temp#Pass12345', userType: 'INTERNAL', partnerId: null, departmentId: null, hrOnlineEmployeeRef: null, companyIds: companies });
  await api(token, 'POST', `/api/admin/users/${dirUser.id}/roles`, { roleId: roles.find(r => r.roleCode === 'DIRECTOR').id, scopeType: 'TENANT', companyId: null, branchId: null, departmentId: null, projectId: null, validFrom: null, validTo: null });
  const t0 = await loginApi(dirName, 'Temp#Pass12345');
  await api(t0, 'POST', '/api/auth/change-password', { currentPassword: 'Temp#Pass12345', newPassword: 'Dir#Estimate12345' });
  const dir = await loginApi(dirName, 'Dir#Estimate12345');
  const catalog = await api(token, 'GET', '/api/materials/catalog');
  const m3 = catalog.uoms.find(u => u.uomCode === 'M3');
  let boq = await api(token, 'POST', '/api/boqs', { boqName: `Dự toán hợp đồng ${run}`, boqType: 'CONTRACT', projectId: project.id, currencyCode: 'VND' });
  boq = await api(token, 'POST', `/api/boqs/${boq.id}/items`, { itemNo: 'A', itemType: 'SECTION', description: 'Phần móng', quantity: 0, unitPrice: 0, sortOrder: 1 });
  const section = boq.items[0].id;
  boq = await api(token, 'POST', `/api/boqs/${boq.id}/items`, { parentItemId: section, itemNo: 'A.1', itemType: 'WORK', description: 'Bê tông móng M300', uomId: m3.id, quantity: 100, unitPrice: 2_000_000, sortOrder: 2 });
  boq = await api(token, 'POST', `/api/boqs/${boq.id}/items`, { parentItemId: section, itemNo: 'A.2', itemType: 'WORK', description: 'Bê tông lót M100', uomId: m3.id, quantity: 20, unitPrice: 1_200_000, sortOrder: 3 });
  await approve(dir, (await api(token, 'POST', `/api/boqs/${boq.id}/submit-review`, { note: null })).reviewInstanceId);
  boq = await api(token, 'GET', `/api/boqs/${boq.id}`);
  step(`setup: project ${project.projectCode}, estimate ${boq.boqNo} approved`);

  // ---- 1. Menu → Thi công → Dự toán thi công & BOQ-------------------------------------------------------------------------------------
  await login(page, ADMIN, ADMIN_PASS);
  await page.getByRole('heading', { name: 'Bảng điều khiển' }).waitFor();
  const nav = page.getByRole('navigation', { name: 'Menu chức năng' });
  assert(await nav.getByRole('button', { name: /^Dự toán công trình/ }).count() === 0, 'no separate estimate group any more');
  const group = nav.getByRole('button', { name: /^Thi công/ });
  if (await group.getAttribute('aria-expanded') !== 'true') await group.click();
  await nav.getByRole('link', { name: 'Dự toán thi công & BOQ' }).click();
  await page.waitForURL(`${BASE}/boqs`);
  await page.getByRole('heading', { name: 'Dự toán công trình' }).waitFor();
  await page.getByLabel('Tìm dự toán').fill(project.projectCode);
  await page.getByRole('table', { name: 'Danh sách dự toán công trình' }).getByText(boq.boqNo).waitFor();
  const listed = await api(token, 'GET', `/api/boqs?search=${project.projectCode}`);
  assert(listed.items.length >= 1 && listed.items.every(b => b.projectCode === project.projectCode), 'search by project code returns only that project');
  await page.getByLabel('Lọc theo trạng thái').selectOption('APPROVED');
  await page.getByRole('table', { name: 'Danh sách dự toán công trình' }).getByText(`Dự toán hợp đồng ${run}`).waitFor();
  await shot(page, 'est-01-boq-list');
  await page.getByLabel('Lọc theo trạng thái').selectOption('');
  // new estimate from the list: the project is chosen in the dialog
  await page.getByRole('button', { name: 'Tạo dự toán' }).click();
  let d = page.getByRole('dialog');
  await pick(d, 'Dự án', project.projectCode);
  await d.getByLabel('Tên BOQ').fill(`Dự toán phát sinh ${run}`);
  await d.getByLabel('Loại').selectOption('VARIATION');
  await d.getByRole('button', { name: 'Tạo' }).click();
  await page.waitForURL(/\/boqs\/\d+$/);
  const draftId = idFrom(page, 'boqs');
  await page.getByRole('navigation', { name: 'Breadcrumb' }).getByRole('link', { name: 'Dự toán công trình' }).waitFor();
  const draft = await api(token, 'GET', `/api/boqs/${draftId}`);
  assert(draft.projectId === project.id && draft.boqType === 'VARIATION' && draft.status === 'DRAFT', 'estimate created on the chosen project as a draft');
  step(`menu "Thi công" → "Dự toán thi công & BOQ" → list (search, status filter) → new estimate ${draft.boqNo} on ${project.projectCode}`);

  // ---- 2. Work package from the estimate + a new item --------------------------------------------------------------------------
  await page.goto(`${BASE}/work-packages`);
  await page.getByRole('button', { name: 'Tạo gói' }).click();
  d = page.getByRole('dialog');
  await pick(d, 'Dự án', project.projectCode);
  await d.getByLabel('Tên gói').fill(`Móng và chống thấm ${run}`);
  await d.getByRole('button', { name: 'Lấy từ dự toán' }).click();
  let est = d.getByRole('region', { name: 'Chọn hạng mục từ dự toán' });
  await est.getByLabel('Tìm hạng mục dự toán').fill('mong m300');
  await est.getByRole('checkbox', { name: /A\.1 Bê tông móng M300/ }).check();
  assert(await est.getByRole('checkbox', { name: /Bê tông lót/ }).count() === 0, 'search narrows the estimate list (accent-free)');
  await est.getByRole('button', { name: /Thêm 1 hạng mục/ }).click();
  await d.getByLabel('Khối lượng (dòng 1)').fill('60');
  await d.getByRole('button', { name: 'Thêm hạng mục mới' }).click();
  await d.getByLabel(/^Mô tả công việc \(dòng 2\)/).fill('Chống thấm sàn tầng hầm');
  await d.getByLabel(/^ĐVT \(dòng 2\)/).selectOption({ label: 'M2' });
  await d.getByLabel(/^Đơn giá dự kiến \(dòng 2\)/).fill('150000');
  await d.getByLabel(/^Khối lượng \(dòng 2\)/).fill('200');
  await shot(page, 'est-02-package-dialog');
  await d.getByRole('button', { name: 'Lưu' }).click();
  await page.waitForURL(/\/work-packages\/\d+$/);
  const wpId = idFrom(page, 'work-packages');
  let wp = await api(token, 'GET', `/api/work-packages/${wpId}`);
  assert(wp.items.length === 2 && wp.budgetAmount === 60 * 2_000_000 + 200 * 150_000, `budget from both kinds (got ${wp.budgetAmount})`);
  const custom = wp.items.find(i => i.isCustom);
  assert(custom && custom.boqItemId === null && custom.itemNo === 'PS.1' && custom.uomCode === 'M2', 'new item kept on the package (PS.1, M2)');
  const tbl = page.getByRole('table', { name: 'Hạng mục gói thầu phụ' });
  await tbl.getByText('Chống thấm sàn tầng hầm').waitFor();
  await tbl.getByText('Mới', { exact: true }).locator('visible=true').first().waitFor();
  await tbl.getByText('Dự toán', { exact: true }).waitFor();
  await shot(page, 'est-03-package-detail', true);
  step(`work package ${wp.packageCode}: A.1 × 60 from the estimate + new item PS.1, budget ${wp.budgetAmount.toLocaleString('vi-VN')}`);

  // ---- 3. The estimate quantity is shared between packages -------------------------------------------------------------------
  const src = await api(token, 'GET', `/api/work-packages/sources?projectId=${project.id}`);
  assert(src.boqItems.find(i => i.itemNo === 'A.1').remaining === 40, 'A.1 has 40 left for other packages');
  const a1 = boq.items.find(i => i.itemNo === 'A.1').id;
  const over = await call(token, 'POST', '/api/work-packages', { projectId: project.id, packageName: 'Vượt', items: [{ boqItemId: a1, quantity: 41 }] });
  assert(over.json?.error?.code === 'QTY_EXCEEDS_BOQ', `more than what is left is refused (got ${over.status} ${over.json?.error?.code})`);
  await page.getByRole('button', { name: 'Sửa' }).click();
  d = page.getByRole('dialog');
  await d.getByText('Còn lại 100').waitFor(); // the package's own 60 counts as free while it is edited
  await d.getByLabel('Khối lượng (dòng 1)').fill('100');
  await d.getByRole('button', { name: 'Lưu' }).click();
  await toastText(page, 'Đã cập nhật gói');
  wp = await api(token, 'GET', `/api/work-packages/${wpId}`);
  assert(wp.items.find(i => !i.isCustom).quantity === 100, 'edit takes the whole estimate quantity');
  // a second package sees A.1 as given out and can still use A.2
  await page.goto(`${BASE}/work-packages`);
  await page.getByRole('button', { name: 'Tạo gói' }).click();
  d = page.getByRole('dialog');
  await pick(d, 'Dự án', project.projectCode);
  await d.getByRole('button', { name: 'Lấy từ dự toán' }).click();
  est = d.getByRole('region', { name: 'Chọn hạng mục từ dự toán' });
  assert(await est.getByRole('checkbox', { name: /A\.1 Bê tông móng/ }).isDisabled(), 'A.1 fully given out');
  await est.getByText('Đã giao hết cho gói khác').waitFor();
  await est.getByRole('checkbox', { name: /A\.2 Bê tông lót/ }).isEnabled();
  await d.getByRole('button', { name: 'Hủy' }).click();
  step('estimate quantity shared: 40 left after 60, edit counts its own as free, second package sees A.1 given out');

  // ---- 4. Subcontract RFQ carries both kinds; probes -------------------------------------------------------------------------
  await page.goto(`${BASE}/work-packages/${wpId}`);
  await page.getByRole('button', { name: 'Mời báo giá thầu phụ' }).click();
  await page.getByRole('dialog').getByRole('button', { name: 'Tạo yêu cầu báo giá' }).click();
  await page.waitForURL(/\/rfqs\/\d+$/);
  const rfq = await api(token, 'GET', `/api/rfqs/${idFrom(page, 'rfqs')}`);
  assert(rfq.lines.length === 2 && rfq.lines.filter(l => l.boqItemId === null).length === 1, 'RFQ: one estimate line + one new line');
  assert((await call('', 'GET', `/api/work-packages/sources?projectId=${project.id}`)).status === 401, 'sources need sign-in');
  const other = await api(token, 'POST', '/api/projects', { projectName: `Dự án khác E2E ${run}`, investorPartnerId: investor.id, contractValue: 1e9, budgetAmount: 1e9, currencyCode: 'VND', startDate: '2026-12-01', plannedEndDate: '2027-12-31' });
  assert((await call(token, 'GET', `/api/work-packages/sources?projectId=${other.id}&excludePackageId=${wpId}`)).status === 400, 'a package of another project is refused');
  step(`subcontract RFQ ${rfq.rfqNo}: estimate line + new line; sources API probes pass`);

  // ---- 5. Mobile ---------------------------------------------------------------------------------------------------------------
  const mc = await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' });
  const mp = await mc.newPage(); watch(mp, 'mobile');
  await login(mp, ADMIN, ADMIN_PASS);
  await mp.getByRole('heading', { name: 'Bảng điều khiển' }).waitFor();
  for (const [url, name, text] of [['/boqs', 'est-m1-boq-list', 'Dự toán công trình'], [`/work-packages/${wpId}`, 'est-m2-package', 'Chống thấm sàn tầng hầm']]) {
    await mp.goto(BASE + url); await mp.getByText(text).locator('visible=true').first().waitFor(); await mp.waitForLoadState('networkidle');
    await shot(mp, name, true);
    const overflow = (await mp.evaluate(() => document.documentElement.scrollWidth)) - mp.viewportSize().width;
    if (overflow > 1) problems.push(`${url} mobile horizontal overflow ${overflow}px`);
  }
  // the mobile menu has it under "Thi công" too
  await mp.getByRole('button', { name: 'Menu' }).click();
  const mg = mp.getByRole('dialog').getByRole('button', { name: /^Thi công/ });
  if (await mg.getAttribute('aria-expanded') !== 'true') await mg.click();
  await mp.getByRole('dialog').getByRole('link', { name: 'Dự toán thi công & BOQ' }).waitFor();
  step('mobile: estimate list and package screens, menu item present');

  await browser.close();
  if (problems.length) { console.error('PROBLEMS:\n' + problems.join('\n')); process.exit(1); }
  console.log('ESTIMATE E2E PASSED');
})().catch(e => { console.error(e); if (problems.length) console.error('PROBLEMS:\n' + problems.join('\n')); process.exit(1); });
