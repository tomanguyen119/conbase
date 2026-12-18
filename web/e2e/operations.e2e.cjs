/*
 * Phase-4 end-to-end flow against a running stack (API + web). No mocks.
 *   BASE_URL=http://localhost:5173 TENANT=DEMO ADMIN_USER=admin ADMIN_PASS=... node e2e/operations.e2e.cjs
 * Warehouse (UI) → receipt from an approved PO (UI) → post → PO received, stock = PO quantity → site warehouse → transfer (UI) → issue to the
 * project (UI) → stock balances equal the stock ledger and the project's incurred cost equals the issued value.
 * WBS (UI) → engineer reports progress (API) → PM verifies in the UI (the engineer cannot) → project progress comes from verified entries only.
 * Diary by the engineer, confirmed by the PM in the UI; incident reported in the UI.
 * Equipment (UI) → assignment to the project → operating cost (UI) → incurred cost reconciled.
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
const NEW_PASS = 'Kho#Thicong12345';
fs.mkdirSync(OUT, { recursive: true });

const problems = [];
function watch(page, tag) {
  page.on('console', m => { if (m.type() === 'error') problems.push(`[${tag}] console: ${m.text()}`); });
  page.on('pageerror', e => problems.push(`[${tag}] pageerror: ${e.message}`));
  page.on('response', r => { if (r.status() >= 500) problems.push(`[${tag}] ${r.status()} ${r.url()}`); });
}
// open a screen from the sidebar: groups may be closed, so go through the menu's own search box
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
  await scope.page().getByRole('option', { name: option ?? new RegExp(text) }).first().click();
}
const loginApi = async (user, pass) => (await api('', 'POST', '/api/auth/login', { tenantCode: TENANT, userName: user, password: pass })).accessToken;
async function activate(user, temp) {
  const t = await loginApi(user, temp);
  await api(t, 'POST', '/api/auth/change-password', { currentPassword: temp, newPassword: NEW_PASS });
  return loginApi(user, NEW_PASS);
}
async function user(token, name, fullName, roleCode, projectId, roles, companies) {
  const u = await api(token, 'POST', '/api/admin/users', { userName: name, fullName, email: `${name}@example.vn`, phone: null, password: 'Temp#Pass12345', userType: 'INTERNAL', partnerId: null, departmentId: null, hrOnlineEmployeeRef: null, companyIds: companies });
  await api(token, 'POST', `/api/admin/users/${u.id}/roles`, { roleId: roles.find(r => r.roleCode === roleCode).id, scopeType: projectId ? 'PROJECT' : 'TENANT', companyId: null, branchId: null, departmentId: null, projectId: projectId ?? null, validFrom: null, validTo: null });
  return activate(name, 'Temp#Pass12345');
}
async function approve(dirToken, instanceId) {
  const tasks = await api(dirToken, 'GET', '/api/workflow/tasks?pageSize=200');
  const t = tasks.items.find(x => x.instanceId === instanceId);
  assert(t, `director has a task for instance ${instanceId}`);
  await api(dirToken, 'POST', `/api/workflow/tasks/${t.taskId}/act`, { action: 'APPROVE', comment: 'Đồng ý (E2E)' });
}
const idFrom = (page, seg) => Number(new URL(page.url()).pathname.split(`/${seg}/`)[1]);
const confirm = async (page, name) => { await page.getByRole('dialog').getByRole('button', { name }).click(); };

(async () => {
  const browser = await chromium.launch();
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, deviceScaleFactor: 1, locale: 'vi-VN' });
  const page = await ctx.newPage(); watch(page, 'admin');
  globalThis.__ctxs = [ctx];

  // ---- Setup through the API (flows covered by phase-1..3 E2E) ---------------------------------------------------------------
  const token = await loginApi(ADMIN, ADMIN_PASS);
  const investor = await api(token, 'POST', '/api/partners', { partnerName: `CĐT Thi công E2E ${run}`, partnerType: 'ORGANIZATION', isInvestor: true, isCustomer: true, status: 'ACTIVE', email: `cdt${run}@example.vn` });
  const project = await api(token, 'POST', '/api/projects', { projectName: `Thi công E2E ${run}`, investorPartnerId: investor.id, contractValue: 30e9, budgetAmount: 25e9, currencyCode: 'VND', startDate: '2026-12-01', plannedEndDate: '2027-12-31' });
  const roles = await api(token, 'GET', '/api/admin/roles');
  const companies = (await api(token, 'GET', '/api/auth/me')).companies.map(c => c.id);
  const dir = await user(token, `gd${run}`, 'Giám đốc E2E', 'DIRECTOR', null, roles, companies);
  const engName = `ks${run}`;
  const eng = await user(token, engName, 'Kỹ sư công trường E2E', 'SITE_ENGINEER', project.id, roles, companies);
  const tax = '0' + String(Math.floor(100_000_000 + Math.random() * 899_999_999));
  await api('', 'POST', '/api/public/vendor-registrations', { tenantCode: TENANT, companyName: `NCC Xi măng E2E ${run}`, taxCode: tax, email: `${tax}@example.vn`, vendorType: 'SUPPLIER', phone: '0900000000' });
  const reg = (await api(token, 'GET', `/api/vendors/registrations?search=${tax}`)).items[0];
  const supplier = { id: (await api(token, 'POST', `/api/vendors/registrations/${reg.id}/approve`, { createPortalUser: false })).partnerId };
  const catalog = await api(token, 'GET', '/api/materials/catalog');
  const kg = catalog.uoms.find(u => u.uomCode === 'KG');
  const cat = await api(token, 'POST', '/api/materials/categories', { categoryCode: `K${run}`, categoryName: `Xi măng E2E ${run}`, sortOrder: 1 });
  let mat = await api(token, 'POST', '/api/materials', { materialName: `Xi măng PCB40 ${run}`, categoryId: cat.id, baseUomId: kg.id, specification: 'bao 50kg' });
  mat = await api(token, 'POST', `/api/materials/${mat.id}/status`, { status: 'ACTIVE' });
  let po = await api(token, 'POST', '/api/purchase-orders', { projectId: project.id, supplierPartnerId: supplier.id, currencyCode: 'VND', lines: [{ materialId: mat.id, quantity: 1000, unitPrice: 1_800, vatRate: 10 }] });
  po = await api(token, 'POST', `/api/purchase-orders/${po.id}/submit`);
  await approve(dir, po.workflowInstanceId);
  step(`setup: project ${project.projectCode}, engineer ${engName} (project scope), PO ${po.poNo} approved for 1,000 kg × 1,800`);

  // ---- 1. Central warehouse (UI) → receipt from the PO (UI) → post ------------------------------------------------------------
  await login(page, ADMIN, ADMIN_PASS);
  await page.getByRole('heading', { name: 'Bảng điều khiển' }).waitFor();
  await menu(page, 'Danh sách kho');
  await page.getByRole('heading', { name: 'Danh sách kho', exact: true }).waitFor();
  await page.getByRole('button', { name: 'Tạo kho' }).click();
  let d = page.getByRole('dialog');
  await d.getByLabel('Tên kho').fill(`Kho tổng E2E ${run}`);
  await d.getByRole('button', { name: 'Lưu' }).click();
  await page.waitForURL(/\/warehouses\/\d+$/);
  const centralId = idFrom(page, 'warehouses');
  const central = await api(token, 'GET', `/api/warehouses/${centralId}`);
  step(`central warehouse ${central.warehouseCode} created in the UI`);

  await page.goto(`${BASE}/purchase-orders/${po.id}`);
  await page.getByRole('button', { name: 'Nhập kho' }).click();
  d = page.getByRole('dialog');
  await d.getByLabel('Kho nhận').selectOption({ label: `${central.warehouseCode} – ${central.warehouseName}` });
  await d.getByRole('button', { name: 'Lập phiếu nhập' }).click();
  await page.waitForURL(/\/stock-documents\/\d+$/);
  const receiptId = idFrom(page, 'stock-documents');
  await page.getByRole('button', { name: 'Ghi sổ' }).click();
  await confirm(page, 'Ghi sổ');
  await page.getByText('Đã ghi sổ', { exact: true }).first().waitFor();
  await shot(page, 'p4-01-receipt-posted', true);
  po = await api(token, 'GET', `/api/purchase-orders/${po.id}`);
  assert(po.status === 'RECEIVED' && po.lines[0].receivedQuantity === 1000, `PO fully received (got ${po.status} ${po.lines[0].receivedQuantity})`);
  let bal = await api(token, 'GET', `/api/inventory/balances?warehouseId=${centralId}`);
  assert(bal.items.length === 1 && bal.items[0].quantity === 1000 && bal.items[0].totalValue === 1_800_000, 'central stock 1,000 kg worth 1,800,000');
  step(`receipt ${receiptId} generated from the PO in the UI and posted: PO RECEIVED, stock 1,000 kg = 1,800,000`);

  // ---- 2. Site warehouse → transfer (UI) → issue to the project (UI) ------------------------------------------------------------
  const site = await api(token, 'POST', '/api/warehouses', { warehouseName: `Kho công trường E2E ${run}`, warehouseType: 'SITE', projectId: project.id });
  await page.goto(`${BASE}/warehouses/${centralId}`);
  await page.getByRole('button', { name: 'Lập chứng từ' }).click();
  d = page.getByRole('dialog');
  await d.getByLabel('Loại chứng từ').selectOption('TRANSFER_OUT');
  await d.getByLabel('Kho nhận').selectOption({ label: `${site.warehouseCode} – ${site.warehouseName}` });
  await pick(d, 'Vật tư dòng 1', `PCB40 ${run}`);
  await d.getByLabel(/^Số lượng/).fill('400');
  await d.getByRole('button', { name: 'Lưu nháp' }).click();
  await page.waitForURL(/\/stock-documents\/\d+$/);
  await page.getByRole('button', { name: 'Ghi sổ' }).click();
  await confirm(page, 'Ghi sổ');
  await page.getByText('Chứng từ đối ứng').waitFor();
  step('transfer of 400 kg to the site warehouse posted in the UI; the paired transfer-in was created and posted');

  await page.goto(`${BASE}/warehouses/${site.id}`);
  await page.getByRole('button', { name: 'Lập chứng từ' }).click();
  d = page.getByRole('dialog');
  await d.getByLabel('Loại chứng từ').selectOption('ISSUE');
  await pick(d, 'Vật tư dòng 1', `PCB40 ${run}`);
  await d.getByLabel(/^Số lượng/).fill('250');
  await d.getByLabel('Lý do / diễn giải').fill('Xuất đổ bê tông móng');
  await d.getByRole('button', { name: 'Lưu nháp' }).click();
  await page.waitForURL(/\/stock-documents\/\d+$/);
  await page.getByRole('button', { name: 'Ghi sổ' }).click();
  await confirm(page, 'Ghi sổ');
  await page.getByText('Đã ghi sổ', { exact: true }).first().waitFor();
  const over = await call(token, 'POST', '/api/stock-documents', { docType: 'ISSUE', warehouseId: site.id, lines: [{ materialId: mat.id, quantity: 1000 }] });
  assert(over.status === 422 && over.json.error.code === 'INSUFFICIENT_STOCK', `issuing more than on hand is refused (got ${over.status} ${over.json?.error?.code})`);
  const sum = await api(token, 'GET', `/api/projects/${project.id}/cost-summary`);
  assert(sum.stockReconciled && sum.stockIncurredLedger === 450_000, `incurred stock cost 250 × 1,800 = 450,000 (got ${sum.stockIncurredLedger})`);
  const recon = await api(token, 'GET', '/api/inventory/reconciliation');
  assert(recon.reconciled, 'all balances equal the stock ledger');
  await page.goto(`${BASE}/warehouses`);
  await page.getByText('Tồn kho khớp sổ kho.').waitFor();
  await shot(page, 'p4-02-warehouses-reconciled');
  await page.goto(`${BASE}/warehouses/${site.id}?tab=movement`);
  await page.getByText('Báo cáo Nhập – Xuất – Tồn').waitFor();
  await shot(page, 'p4-03-site-movement', true);
  step('issue of 250 kg posted in the UI: INCURRED 450,000 = documents; stock = ledger; over-issue refused');

  // ---- 3. WBS (UI) → progress by the engineer → verification by the PM (UI) ----------------------------------------------------
  await page.goto(`${BASE}/projects/${project.id}?tab=progress`);
  await page.getByRole('button', { name: 'Thêm hạng mục' }).first().click();
  d = page.getByRole('dialog');
  await d.getByLabel('Mã WBS').fill('M');
  await d.getByLabel('Tên hạng mục').fill('Phần móng');
  await d.getByRole('button', { name: 'Lưu' }).click();
  await page.getByRole('button', { name: 'Thêm hạng mục con của M' }).waitFor();
  await page.getByRole('button', { name: 'Thêm hạng mục con của M' }).click();
  d = page.getByRole('dialog');
  await d.getByLabel('Mã WBS').fill('M1');
  await d.getByLabel('Tên hạng mục').fill('Bê tông móng');
  await d.getByLabel('Trọng số').fill('3');
  await d.getByRole('combobox', { name: 'Người phụ trách' }).fill(ADMIN);
  await d.getByRole('option').filter({ hasText: ADMIN }).first().click();
  await d.getByRole('button', { name: 'Lưu' }).click();
  await page.getByText('M1 · Bê tông móng').waitFor();
  const wbs = await api(token, 'GET', `/api/projects/${project.id}/wbs`);
  const m1 = wbs.items.find(i => i.wbsCode === 'M1');
  assert(m1 && m1.isLeaf && m1.level === 2 && wbs.items.find(i => i.wbsCode === 'M').isLeaf === false, 'M1 is a leaf under M');
  assert(m1.responsibleUserId != null, 'M1 has the person responsible chosen in the staff picker');
  const entry = await api(eng, 'POST', `/api/projects/${project.id}/progress`, { wbsItemId: m1.id, progressPercent: 40, note: 'Đổ xong móng M1–M4' });
  await api(eng, 'POST', `/api/progress-entries/${entry.id}/submit`);
  const self = await call(eng, 'POST', `/api/progress-entries/${entry.id}/verify`);
  assert(self.status === 403, `the engineer cannot verify progress (got ${self.status})`);
  await page.reload();
  await page.getByText('Đổ xong móng M1–M4', { exact: false }).waitFor();
  await page.getByRole('button', { name: 'Xác nhận', exact: true }).click();
  await toastText(page, 'Đã xác nhận');
  await page.getByText('Khớp tính toán WBS').waitFor();
  const prj = await api(token, 'GET', `/api/projects/${project.id}`);
  assert(prj.progressPercent === 40, `project progress 40% from the verified entry (got ${prj.progressPercent})`);
  await shot(page, 'p4-04-progress-verified', true);
  step('WBS built in the UI; engineer reported 40% (could not verify it); PM verified in the UI → project progress 40%');

  // ---- 4. Diary by the engineer, confirmed in the UI; incident reported in the UI ------------------------------------------------
  const diary = await api(eng, 'POST', `/api/projects/${project.id}/diaries`, { diaryDate: '2026-12-12', weatherMorning: 'Nắng', weatherAfternoon: 'Mưa nhẹ', temperatureC: 24, equipmentSummary: '1 máy đào', workSummary: 'Đổ bê tông móng M1–M4', issues: null, instructions: null, manpower: [{ partnerId: null, tradeName: 'Tổ bê tông', headCount: 12 }] });
  await api(eng, 'POST', `/api/site-diaries/${diary.id}/submit`);
  await page.goto(`${BASE}/projects/${project.id}?tab=diary`);
  await page.getByRole('button', { name: /Đổ bê tông móng M1–M4/ }).click();
  await page.getByRole('dialog').getByRole('button', { name: 'Xác nhận' }).click();
  await toastText(page, 'Đã xác nhận nhật ký');
  assert((await api(token, 'GET', `/api/site-diaries/${diary.id}`)).status === 'CONFIRMED', 'diary confirmed');
  await page.keyboard.press('Escape');
  await page.goto(`${BASE}/projects/${project.id}?tab=safety`);
  await page.getByRole('button', { name: 'Báo cáo sự cố' }).click();
  d = page.getByRole('dialog');
  await d.getByLabel('Loại').selectOption('NEAR_MISS');
  await d.getByLabel('Vị trí').fill('Hố móng M3');
  await d.getByLabel('Mô tả').fill('Vật liệu rơi từ thành hố móng, không có người bị thương');
  await d.getByRole('button', { name: 'Báo cáo' }).click();
  await toastText(page, 'Đã báo cáo sự cố');
  await page.getByText(/SC-\d{4}-\d+/).first().waitFor();
  step('diary of the engineer confirmed by the PM in the UI; near-miss incident reported in the UI');

  // ---- 5. Equipment (UI) → assignment → operating cost (UI) → incurred cost reconciled ---------------------------------------------
  await page.goto(`${BASE}/equipment`);
  await page.getByRole('button', { name: 'Thêm thiết bị' }).click();
  d = page.getByRole('dialog');
  await d.getByLabel('Tên thiết bị').fill(`Máy đào E2E ${run}`);
  await d.getByLabel('Biển số').fill(`29C-${run}`);
  await d.getByRole('button', { name: 'Lưu' }).click();
  await page.waitForURL(/\/equipment\/\d+$/);
  const eqId = idFrom(page, 'equipment');
  await page.getByRole('button', { name: 'Điều động' }).click();
  d = page.getByRole('dialog');
  await pick(d, 'Dự án', project.projectCode);
  await d.getByRole('button', { name: 'Điều động' }).click();
  await toastText(page, 'Đã điều động');
  await page.goto(`${BASE}/equipment/${eqId}?tab=cost`);
  await page.getByRole('button', { name: 'Ghi chi phí' }).click();
  d = page.getByRole('dialog');
  await d.getByLabel('Số tiền (VND)').fill('3200000');
  await d.getByLabel('Diễn giải').fill('Dầu diesel tuần 50');
  await d.getByRole('button', { name: 'Ghi chi phí' }).click();
  await toastText(page, 'Đã ghi chi phí');
  const sum2 = await api(token, 'GET', `/api/projects/${project.id}/cost-summary`);
  assert(sum2.equipmentReconciled && sum2.equipmentIncurredLedger === 3_200_000 && sum2.incurredCost === 3_650_000, `incurred = 450,000 stock + 3,200,000 equipment (got ${sum2.incurredCost})`);
  await shot(page, 'p4-05-equipment-cost', true);
  await page.goto(`${BASE}/projects/${project.id}?tab=cost`);
  await page.getByText('Vật tư xuất dùng').first().waitFor();
  await shot(page, 'p4-06-project-cost', true);
  step('equipment created, assigned and costed in the UI: INCURRED 3,650,000 reconciled (stock + equipment)');

  // ---- 6. Mobile ---------------------------------------------------------------------------------------------------------------
  const mctx = await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' });
  const m = await mctx.newPage(); watch(m, 'mobile');
  globalThis.__ctxs = [mctx];
  await login(m, engName, NEW_PASS);
  await m.getByRole('heading', { name: 'Bảng điều khiển' }).locator('visible=true').first().waitFor();
  for (const [url, name, text] of [[`/projects/${project.id}?tab=progress`, 'p4-m1-progress', 'Báo cáo tiến độ'], [`/warehouses/${site.id}`, 'p4-m2-site-warehouse', 'Tồn kho hiện thời'], [`/equipment/${eqId}`, 'p4-m3-equipment', 'Lịch sử điều động']]) {
    await m.goto(BASE + url);
    await m.getByText(text).locator('visible=true').first().waitFor();
    const overflow = (await m.evaluate(() => document.documentElement.scrollWidth)) - m.viewportSize().width;
    assert(overflow <= 1, `${url}: no horizontal overflow on mobile (got ${overflow}px)`);
    await shot(m, name);
  }
  const blocked = await call(eng, 'GET', `/api/warehouses/${centralId}/`);
  assert(blocked.status === 200 || blocked.status === 404, 'central warehouse is readable or hidden, never an error');
  step('engineer on mobile: progress, site warehouse and equipment render without horizontal overflow');

  await browser.close();
  if (problems.length) { console.error('Problems:\n' + problems.join('\n')); process.exit(1); }
  console.log('PHASE-4 E2E PASSED');
})().catch(async e => { console.error(e); try { for (const c of globalThis.__ctxs ?? []) for (const pg of c.pages()) await pg.screenshot({ path: `${OUT}/p4-FAIL.png`, fullPage: true }); } catch { /* ignore */ } process.exit(1); });
