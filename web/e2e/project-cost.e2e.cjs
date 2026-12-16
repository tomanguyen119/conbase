/*
 * Project cost management (V063–V068) against a running stack (API + web). No mocks.
 *   BASE_URL=http://localhost:5173 TENANT=DEMO ADMIN_USER=admin ADMIN_PASS=... node e2e/project-cost.e2e.cjs
 * Setup (API): an active project with WBS 01 (01.01) and 02, a cost code, an approved budget, an approved order allocated to 01.01; a director.
 * UI: finance tab → cost control card → "Lập quyết toán" WBS 01 → draft with its lines and warnings → submit (approved by the director through the API)
 * → "đã quyết toán", WBS locked → a new order on 01.01 is refused at approval (WBS_SETTLED, API) → reopen request needs a reason → approved → reopened
 * → delay scenario validates the months and shows EAC before / after → Report Studio template "Kiểm soát chi phí theo WBS" renders without errors
 * → the finance tab on a phone has no horizontal scroll. Test data stays (settlements are history); the test dashboard is deleted.
 */
const { chromium, devices } = require('playwright');
const fs = require('fs');
const path = require('path');

const BASE = process.env.BASE_URL || 'http://localhost:5173';
const TENANT = process.env.TENANT || 'DEMO';
const ADMIN = process.env.ADMIN_USER || 'admin';
const ADMIN_PASS = process.env.ADMIN_PASS || 'Admin@123456';
const NEW_PASS = 'E2e#Strong-Pass-2026';
const OUT = process.env.SHOTS || path.join(__dirname, 'screenshots');
const run = Date.now().toString().slice(-6);
fs.mkdirSync(OUT, { recursive: true });

const problems = [];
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
const loginApi = async (user, pass) => (await api('', 'POST', '/api/auth/login', { tenantCode: TENANT, userName: user, password: pass })).accessToken;
async function act(dirToken, instanceId, action = 'APPROVE') {
  const tasks = await api(dirToken, 'GET', '/api/workflow/tasks?pageSize=200');
  const t = tasks.items.find(x => x.instanceId === instanceId);
  assert(t, `director has a task for instance ${instanceId}`);
  return call(dirToken, 'POST', `/api/workflow/tasks/${t.taskId}/act`, { action, comment: 'Ý kiến (E2E)' });
}
async function approve(dirToken, instanceId) {
  const r = await act(dirToken, instanceId);
  if (r.status >= 300) throw new Error(`approve ${instanceId} → ${r.status} ${JSON.stringify(r.json?.error)}`);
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
  return { partnerId: ok.partnerId };
}

(async () => {
  // ---- Setup through the API ------------------------------------------------------------------------------------------------
  const token = await loginApi(ADMIN, ADMIN_PASS);
  const meInfo = await api(token, 'GET', '/api/auth/me');
  const companies = meInfo.companies.map(c => c.id);
  const roles = await api(token, 'GET', '/api/admin/roles');
  const dir = await user(token, `gdcp${run}`, 'Giám đốc chi phí E2E', 'DIRECTOR', roles, companies);
  const investor = await api(token, 'POST', '/api/partners', { partnerName: `CĐT chi phí E2E ${run}`, partnerType: 'ORGANIZATION', isInvestor: true, isCustomer: true, status: 'ACTIVE', email: `cdtcp${run}@example.vn` });
  let project = await api(token, 'POST', '/api/projects', { projectName: `Chi phí WBS E2E ${run}`, investorPartnerId: investor.id, contractValue: 50e9, budgetAmount: 40e9,
    currencyCode: 'VND', startDate: '2026-01-01', plannedEndDate: '2027-12-31', projectManagerUserId: meInfo.userId });
  const activation = await api(token, 'POST', `/api/projects/${project.id}/submit-activation`);
  await approve(dir.token, activation);
  const wbs = async (code, name, parentId = null) =>
    (await api(token, 'POST', `/api/projects/${project.id}/wbs`, { parentId, wbsCode: code, wbsName: name, weight: 1 })).items.find(i => i.wbsCode === code);
  const w1 = await wbs('01', 'Phần ngầm');
  const w11 = await wbs('01.01', 'Móng', w1.id);
  const w2 = await wbs('02', 'Phần thân');
  const code = await api(token, 'POST', '/api/boqs/cost-codes', { costCode: `CP${run}`, costName: 'Vật liệu E2E', costElement: 'MATERIAL' });
  let budget = await api(token, 'POST', `/api/projects/${project.id}/budgets`);
  budget = await api(token, 'PUT', `/api/budgets/${budget.id}`, { rowVersion: budget.rowVersion, lines: [
    { costCodeId: code.id, wbsItemId: w11.id, description: 'Móng', amount: 100_000_000 },
    { costCodeId: code.id, wbsItemId: w2.id, description: 'Thân', amount: 200_000_000 }] });
  budget = await api(token, 'POST', `/api/budgets/${budget.id}/submit`);
  await approve(dir.token, budget.workflowInstanceId);
  const catalog = await api(token, 'GET', '/api/materials/catalog');
  const cat = await api(token, 'POST', '/api/materials/categories', { categoryCode: `CP${run}`, categoryName: `VL chi phí E2E ${run}`, sortOrder: 1 });
  let mat = await api(token, 'POST', '/api/materials', { materialName: `Xi măng chi phí ${run}`, categoryId: cat.id, baseUomId: catalog.uoms[0].id, specification: 'E2E' });
  mat = await api(token, 'POST', `/api/materials/${mat.id}/status`, { status: 'ACTIVE' });
  const supplier = await vendor(token, `NCC chi phí E2E ${run}`);
  const order = async qty => {
    let po = await api(token, 'POST', '/api/purchase-orders', { projectId: project.id, supplierPartnerId: supplier.partnerId, currencyCode: 'VND',
      lines: [{ materialId: mat.id, quantity: qty, unitPrice: 60000, vatRate: 10, costCodeId: code.id }] });
    await api(token, 'POST', `/api/projects/${project.id}/cost-allocation`, { sourceType: 'PO', sourceId: po.id, method: 'RATIO', reason: null, expectedVersionNo: null,
      lines: [{ wbsItemId: w11.id, costCodeId: null, basisValue: 100, note: null }] });
    return api(token, 'POST', `/api/purchase-orders/${po.id}/submit`);
  };
  const po1 = await order(1000);                         // 60.000.000 committed on 01.01
  await approve(dir.token, po1.workflowInstanceId);
  const po2 = await order(100);                          // waits for approval while 01 gets settled
  step(`setup: ${project.projectCode} WBS 01/01.01/02, ngân sách 300.000.000, ${po1.poNo} duyệt (01.01), ${po2.poNo} chờ duyệt`);

  const browser = await chromium.launch();
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, locale: 'vi-VN', deviceScaleFactor: 2 });
  const page = await ctx.newPage(); watch(page, 'desktop');
  await login(page);

  // ---- 1. Finance tab: cost control and the settlement card ---------------------------------------------------------------------
  await page.goto(`${BASE}/projects/${project.id}?tab=finance`);
  await page.getByText(/Kiểm soát chi phí theo WBS × mã chi phí/).first().waitFor();
  await page.getByRole('heading', { name: /Quyết toán chi phí theo WBS/ }).scrollIntoViewIfNeeded();
  await page.getByText('Chưa có quyết toán chi phí').waitFor();
  step('tab Tài chính: thẻ Kiểm soát chi phí + Quyết toán (chưa có)');

  // ---- 2. Draft for WBS 01 ---------------------------------------------------------------------------------------------------------
  await page.getByRole('button', { name: 'Lập quyết toán' }).click();
  const dlg = page.getByRole('dialog', { name: 'Lập quyết toán chi phí' });
  await dlg.getByLabel('Phạm vi').selectOption({ label: '01 – Phần ngầm' });
  await dlg.getByRole('button', { name: 'Lập nháp' }).click();
  await toastText(page, 'Đã lập quyết toán nháp');
  const detail = page.getByRole('dialog', { name: /Quyết toán QTCP-.* – WBS 01 – Phần ngầm/ });
  await detail.waitFor();
  await detail.getByText('01.01 – Móng').waitFor();
  await detail.getByText(/cam kết/i).first().waitFor();
  const settlementNo = (await detail.getByRole('heading').first().textContent()).match(/QTCP-\d{4}-\d+/)[0];
  await shot(page, 'project-cost-01-settlement-draft');
  step(`${settlementNo}: nháp WBS 01 – dòng 01.01, cảnh báo`);

  // ---- 3. Submit; the director approves ----------------------------------------------------------------------------------------------
  await detail.getByRole('button', { name: 'Trình duyệt' }).click();
  const confirmSubmit = page.getByRole('dialog', { name: 'Trình duyệt quyết toán' });
  await confirmSubmit.getByRole('button', { name: 'Trình duyệt' }).click();
  await toastText(page, 'Đã cập nhật quyết toán');
  const list = await api(token, 'GET', `/api/projects/${project.id}/cost-settlements`);
  const s = list.items.find(x => x.settlementNo === settlementNo);
  assert(s.status === 'PENDING_APPROVAL', `pending: ${s.status}`);
  await approve(dir.token, s.workflowInstanceId);
  await page.keyboard.press('Escape');
  await page.reload();
  await page.getByText(/1 hạng mục WBS đang khóa chi phí|2 hạng mục WBS đang khóa chi phí/).waitFor();
  await page.getByRole('row').filter({ hasText: settlementNo }).getByText('Đã quyết toán').waitFor();
  step('trình → giám đốc duyệt → Đã quyết toán, WBS khóa');

  // ---- 4. The gate: the pending order on 01.01 is refused at approval -------------------------------------------------------------
  const refused = await act(dir.token, po2.workflowInstanceId);
  assert(refused.status === 422 && refused.json?.error?.code === 'WBS_SETTLED', `WBS_SETTLED: ${refused.status} ${JSON.stringify(refused.json?.error)}`);
  step(`${po2.poNo} bị từ chối khi duyệt (WBS_SETTLED)`);

  // ---- 5. Reopen: reason required, then approved -------------------------------------------------------------------------------------
  await page.getByRole('button', { name: `Xem quyết toán ${settlementNo}` }).click();
  const d2 = page.getByRole('dialog', { name: new RegExp(`Quyết toán ${settlementNo}`) });
  await d2.getByText('Số liệu đã chốt khi trình duyệt', { exact: false }).waitFor();
  await d2.getByRole('button', { name: 'Đề nghị mở lại' }).click();
  const reopen = page.getByRole('dialog', { name: 'Đề nghị mở lại quyết toán' });
  await reopen.getByRole('button', { name: 'Gửi đề nghị' }).click();
  await reopen.getByText('Vui lòng nhập lý do.').waitFor();
  await reopen.getByLabel(/Lý do mở lại/).fill('Bổ sung vật tư móng (E2E)');
  await reopen.getByRole('button', { name: 'Gửi đề nghị' }).click();
  await toastText(page, 'Đã cập nhật quyết toán');
  await d2.getByText('Chờ duyệt mở lại').first().waitFor();
  await shot(page, 'project-cost-02-reopen-pending');
  const pending = (await api(token, 'GET', `/api/cost-settlements/${s.id}`)).head;
  await approve(dir.token, pending.workflowInstanceId);
  await page.keyboard.press('Escape');
  await page.reload();
  await page.getByRole('row').filter({ hasText: settlementNo }).getByText('Đã mở lại').waitFor();
  await approve(dir.token, po2.workflowInstanceId);       // the scope takes cost again
  step('đề nghị mở lại (bắt buộc lý do) → duyệt → Đã mở lại; đơn hàng chờ được duyệt');

  // ---- 6. Delay scenario ---------------------------------------------------------------------------------------------------------
  await page.getByRole('heading', { name: 'Kịch bản chậm tiến độ (ước tính)' }).scrollIntoViewIfNeeded();
  await page.getByLabel('Số tháng chậm').fill('40');
  await page.getByRole('button', { name: 'Tính', exact: true }).click();
  await page.getByText('Số tháng chậm từ 1 đến 36.').waitFor();
  await page.getByLabel('Số tháng chậm').fill('3');
  await page.getByRole('button', { name: 'Tính', exact: true }).click();
  await page.getByText('Chi phí phát sinh thêm', { exact: true }).waitFor();
  await page.getByText('EAC hiện tại → mới', { exact: true }).waitFor();
  await shot(page, 'project-cost-03-delay');
  step('kịch bản chậm 3 tháng: kiểm tra số tháng, EAC trước → sau');

  // ---- 7. Report Studio template "cost by WBS" ---------------------------------------------------------------------------------
  const tpl = await api(token, 'POST', '/api/studio/dashboards/from-template', { templateCode: 'COST_WBS', dashboardName: `Chi phí WBS E2E ${run}` });
  assert(tpl.omitted.length === 0, `nothing omitted: ${tpl.omitted.join('; ')}`);
  await page.goto(`${BASE}/studio/dashboards/${tpl.dashboard.id}`);
  await page.getByRole('heading', { name: 'Ngân sách, cam kết, thực hiện theo WBS' }).waitFor();
  await page.getByRole('heading', { name: 'WBS × mã chi phí – vượt ngân sách trước' }).waitFor();
  await page.waitForLoadState('networkidle');
  assert(await page.getByText(/Không chạy được|Lỗi truy vấn/).count() === 0, 'widgets run without errors');
  await shot(page, 'project-cost-04-dashboard', true);
  await api(token, 'DELETE', `/api/studio/dashboards/${tpl.dashboard.id}`);
  step('mẫu dashboard "Kiểm soát chi phí theo WBS" chạy, không lỗi');

  // ---- 8. Phone -----------------------------------------------------------------------------------------------------------------------
  const mctx = await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' });
  const m = await mctx.newPage(); watch(m, 'phone');
  await login(m);
  await m.goto(`${BASE}/projects/${project.id}?tab=finance`);
  await m.getByRole('heading', { name: /Quyết toán chi phí theo WBS/ }).waitFor();
  const overflow = await m.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
  assert(overflow <= 1, `no horizontal page scroll on a phone (${overflow}px)`);
  await m.getByRole('heading', { name: /Quyết toán chi phí theo WBS/ }).scrollIntoViewIfNeeded();
  await shot(m, 'project-cost-05-phone');
  step('điện thoại: tab Tài chính không tràn ngang');

  await browser.close();
  assert(expected.length === 0, `expected errors not seen: ${expected.join(', ')}`);
  if (problems.length) { console.error(problems.join('\n')); process.exit(1); }
  console.log('PROJECT COST E2E OK');
})().catch(e => { console.error(e); console.error(problems.join('\n')); process.exit(1); });
