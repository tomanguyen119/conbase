/*
 * Report Studio phase 2 (report builder) end-to-end against a running stack (API + web). No sample data: the run creates an active project with an
 * approved budget of 100M on a cost code and two approved POs (8 000 × 15 000 on the cost code, 100 × 15 000 without one) through the business APIs.
 *   BASE_URL=http://localhost:5173 TENANT=DEMO ADMIN_USER=admin ADMIN_PASS=... node e2e/studio-reports.e2e.cjs
 * Admin, through the UI: builds a report – a required project parameter, a report calculation "Ngân sách còn lại", a KPI section, a project ×
 * cost-code matrix, a chart and a text section – previews it (121 500 000 / 100 000 000 / −21 500 000), saves it, reads the matrix (120M on the
 * cost code, 1.5M without one, server totals), edits it into version 2 and restores version 1 as version 3. Shared read-only with the project
 * manager: he runs it with their own rights and cannot edit. Site engineer: no studio reports. Phone: the report without page overflow.
 * Fails on console errors or unexpected 4xx/5xx.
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
const NEW_PASS = 'Studio#P2-2026';
fs.mkdirSync(OUT, { recursive: true });

const problems = [];
function watch(page, tag, allow = []) {
  page.on('console', m => {
    if (m.type() !== 'error' || allow.some(a => typeof a === 'string' && m.text().includes(a))) return;
    if (/status of 4\d\d/.test(m.text())) return;
    problems.push(`[${tag}] console: ${m.text()}`);
  });
  page.on('response', r => {
    const sig = `${r.status()} ${r.request().method()} ${new URL(r.url()).pathname}`;
    if (r.status() >= 400 && r.status() < 500 && r.url().includes('/api/') && !allow.some(a => (a instanceof RegExp ? a.test(sig) : String(r.status()) === a)))
      problems.push(`[${tag}] unexpected ${r.status()} ${r.request().method()} ${r.url()}`);
    if (r.status() >= 500) problems.push(`[${tag}] ${r.status()} ${r.url()}`);
  });
  page.on('pageerror', e => problems.push(`[${tag}] pageerror: ${e.message}`));
}
const step = s => console.log(`✔ ${s}`);
const shot = (p, name, full = false) => p.screenshot({ path: `${OUT}/${name}.png`, fullPage: full });
const assert = (c, msg) => { if (!c) throw new Error(`ASSERT: ${msg}`); };
const sleep = ms => new Promise(r => setTimeout(r, ms));

async function login(page, user, pass) {
  await page.goto(`${BASE}/login`);
  await page.getByLabel('Mã doanh nghiệp').fill(TENANT);
  await page.getByLabel('Tên đăng nhập').fill(user);
  await page.getByLabel(/^Mật khẩu\*?$/).fill(pass);
  await page.getByRole('button', { name: 'Đăng nhập' }).click();
  await page.getByRole('heading', { name: 'Bảng điều khiển' }).locator('visible=true').first().waitFor();
}
async function toastText(page, text) { await page.getByRole('status').filter({ hasText: text }).first().waitFor({ timeout: 20000 }); }
async function call(token, method, url, body, tries = 0) {
  const r = await fetch(BASE + url, { method, headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${token}` }, body: body ? JSON.stringify(body) : undefined });
  if (r.status === 429 && tries < 3) { await sleep(Number(r.headers.get('retry-after') || 30) * 1000); return call(token, method, url, body, tries + 1); }
  return { status: r.status, json: await r.json().catch(() => null) };
}
async function api(token, method, url, body) {
  const { status, json } = await call(token, method, url, body);
  if (status >= 300) throw new Error(`${method} ${url} → ${status} ${JSON.stringify(json?.error)}`);
  return json.data;
}
const loginApi = async (user, pass) => (await api('', 'POST', '/api/auth/login', { tenantCode: TENANT, userName: user, password: pass })).accessToken;
async function user(token, name, fullName, roleCode, projectId, roles, companies) {
  const u = await api(token, 'POST', '/api/admin/users', { userName: name, fullName, email: `${name}@example.vn`, phone: null, password: 'Temp#Pass12345', userType: 'INTERNAL', partnerId: null, departmentId: null, hrOnlineEmployeeRef: null, companyIds: companies });
  await api(token, 'POST', `/api/admin/users/${u.id}/roles`, { roleId: roles.find(r => r.roleCode === roleCode).id, scopeType: projectId ? 'PROJECT' : 'TENANT', companyId: null, branchId: null, departmentId: null, projectId, validFrom: null, validTo: null });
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
async function noOverflow(p, where) {
  const overflow = (await p.evaluate(() => document.documentElement.scrollWidth)) - p.viewportSize().width;
  assert(overflow <= 1, `${where}: no horizontal overflow on mobile (got ${overflow}px)`);
}
(async () => {
  const browser = await chromium.launch();
  // ---- setup through the business APIs (flows covered by earlier E2E) ---------------------------------------------------------------
  const token = await loginApi(ADMIN, ADMIN_PASS);
  const me = await api(token, 'GET', '/api/auth/me');
  const roles = await api(token, 'GET', '/api/admin/roles');
  const companies = me.companies.map(c => c.id);
  const dir = await user(token, `gdsr${run}`, 'Giám đốc Studio E2E', 'DIRECTOR', null, roles, companies);
  const investor = await api(token, 'POST', '/api/partners', { partnerName: `CĐT Studio E2E ${run}`, partnerType: 'ORGANIZATION', isInvestor: true, isCustomer: true, status: 'ACTIVE', email: `cdtsr${run}@example.vn` });
  let project = await api(token, 'POST', '/api/projects', { projectName: `Nhà xưởng Studio E2E ${run}`, investorPartnerId: investor.id, contractValue: 3e9, budgetAmount: 2e9, currencyCode: 'VND', startDate: '2026-12-01', plannedEndDate: '2027-12-31', projectManagerUserId: me.userId });
  await approve(dir, await api(token, 'POST', `/api/projects/${project.id}/submit-activation`));
  project = await api(token, 'GET', `/api/projects/${project.id}`);
  const cc = await api(token, 'POST', '/api/boqs/cost-codes', { costCode: `ST${run}`, costName: `Kết cấu thép ${run}`, costElement: 'MATERIAL' });
  let budget = await api(token, 'POST', `/api/projects/${project.id}/budgets`);
  budget = await api(token, 'PUT', `/api/budgets/${budget.id}`, { lines: [{ costCodeId: cc.id, wbsItemId: null, description: 'Kết cấu thép', amount: 100_000_000 }], rowVersion: budget.rowVersion });
  budget = await api(token, 'POST', `/api/budgets/${budget.id}/submit`);
  await approve(dir, budget.workflowInstanceId);
  const tax = '0' + String(Math.floor(100_000_000 + Math.random() * 899_999_999));
  await api('', 'POST', '/api/public/vendor-registrations', { tenantCode: TENANT, companyName: `NCC Thép Studio ${run}`, taxCode: tax, email: `${tax}@example.vn`, vendorType: 'SUPPLIER', phone: '0900000000' });
  const reg = (await api(token, 'GET', `/api/vendors/registrations?search=${tax}`)).items[0];
  const supplierId = (await api(token, 'POST', `/api/vendors/registrations/${reg.id}/approve`, { createPortalUser: false })).partnerId;
  const catalog = await api(token, 'GET', '/api/materials/catalog');
  const kg = catalog.uoms.find(u => u.uomCode === 'KG');
  const cat = await api(token, 'POST', '/api/materials/categories', { categoryCode: `ST${run}`, categoryName: `Thép Studio ${run}`, sortOrder: 1 });
  let mat = await api(token, 'POST', '/api/materials', { materialName: `Thép hình Studio ${run}`, categoryId: cat.id, baseUomId: kg.id, specification: 'SS400' });
  mat = await api(token, 'POST', `/api/materials/${mat.id}/status`, { status: 'ACTIVE' });
  for (const line of [{ quantity: 8_000, costCodeId: cc.id }, { quantity: 100, costCodeId: null }]) {
    let po = await api(token, 'POST', '/api/purchase-orders', { projectId: project.id, supplierPartnerId: supplierId, currencyCode: 'VND', lines: [{ materialId: mat.id, unitPrice: 15_000, vatRate: 10, ...line }] });
    po = await api(token, 'POST', `/api/purchase-orders/${po.id}/submit`);
    await approve(dir, po.workflowInstanceId);
  }
  const pmName = `pmsr${run}`, engName = `kssr${run}`;
  const pm = await user(token, pmName, 'Giám đốc dự án Studio', 'PROJECT_MANAGER', project.id, roles, companies);
  const eng = await user(token, engName, 'Kỹ sư Studio', 'SITE_ENGINEER', project.id, roles, companies);
  step(`setup: ${project.projectCode} – budget 100M on ${cc.costCode}, POs 120M (coded) + 1.5M (no cost code), PM and engineer on the project`);


  // ---- 1. Admin builds the report in the UI ----------------------------------------------------------------------------------------
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 950 }, locale: 'vi-VN' });
  const page = await ctx.newPage();
  watch(page, 'admin', [/^400 POST \/api\/studio\/reports\/\d+\/run$/]); // the required-parameter check below
  await login(page, ADMIN, ADMIN_PASS);
  await page.goto(`${BASE}/studio`);
  await page.getByRole('link', { name: /Báo cáo Studio/ }).click();
  await page.getByRole('heading', { name: 'Báo cáo Studio' }).waitFor();
  await page.getByRole('button', { name: 'Tạo báo cáo' }).click();
  await page.getByRole('heading', { name: 'Báo cáo mới' }).waitFor();
  const reportName = `Giao ban chi phí ${run}`;
  await page.getByLabel('Tên báo cáo').fill(reportName);
  await page.getByRole('button', { name: 'Thêm tham số' }).click();
  await page.getByLabel('Giá trị mặc định').fill(project.projectCode);
  await page.getByRole('checkbox', { name: 'Bắt buộc' }).check();
  const add = name => page.getByRole('button', { name: `Thêm “${name}” vào phần` }).click();
  // KPI (selected by default)
  await add('Chi phí cam kết');
  await add('Ngân sách được duyệt');
  await page.getByRole('button', { name: 'Thêm trường tính' }).click();
  const dlg = page.getByRole('dialog');
  await dlg.getByLabel('Mã trường tính').fill('CON_LAI');
  await dlg.getByLabel('Tên hiển thị').fill('Ngân sách còn lại');
  await dlg.getByLabel('Công thức trường tính').fill('[BUDGET_APPROVED] - [COST_COMMITTED]');
  await dlg.getByLabel('Đơn vị trường tính').selectOption('MONEY');
  await dlg.getByLabel('Số chữ số thập phân').selectOption('0');
  await dlg.getByRole('button', { name: 'Lưu trường tính' }).click();
  await add('Ngân sách còn lại');
  // matrix: project × cost code
  await page.getByRole('group', { name: 'Thêm phần' }).getByRole('button', { name: 'Ma trận' }).click();
  await add('Chi phí cam kết');
  await page.getByRole('button', { name: 'Thêm chiều “Công trình / dự án”' }).click();
  await page.getByLabel('Chiều cột').selectOption('COST_CODE');
  // chart and text
  await page.getByRole('group', { name: 'Thêm phần' }).getByRole('button', { name: 'Biểu đồ' }).click();
  await add('Chi phí cam kết');
  await add('Ngân sách được duyệt');
  await page.getByRole('button', { name: 'Thêm chiều “Công trình / dự án”' }).click();
  await page.getByRole('group', { name: 'Thêm phần' }).getByRole('button', { name: 'Văn bản' }).click();
  await page.getByLabel('Nội dung').fill('Số liệu cam kết gồm cả đơn hàng chưa gắn mã chi phí.');
  await page.getByRole('button', { name: 'Xem trước' }).click();
  const kpi = page.locator('[data-testid^="kpi-"]').first();
  await kpi.waitFor({ timeout: 30000 });
  const kpiText = await kpi.innerText();
  for (const v of ['121.500.000', '100.000.000', '-21.500.000']) assert(kpiText.includes(v), `preview KPI shows ${v} (got ${kpiText.replace(/\n/g, ' | ')})`);
  await shot(page, 'studio-reports-01-builder', true);
  await page.getByRole('button', { name: 'Lưu báo cáo' }).click();
  await toastText(page, 'Đã tạo báo cáo.');
  await page.getByRole('heading', { name: reportName }).waitFor();
  const reportId = Number(page.url().split('/').pop());
  assert(reportId > 0, 'navigated to the saved report');
  step('builder: parameter, calculation, KPI, matrix, chart, text – preview 121 500 000 / 100 000 000 / −21 500 000, saved');

  // ---- 2. Saved report: computed by the server for the reader ---------------------------------------------------------------------
  await page.getByTestId('studio-report').waitFor({ timeout: 30000 });
  const mrow = page.locator('[data-testid^="matrix-"] tbody tr').filter({ hasText: project.projectCode });
  const mtext = await mrow.innerText();
  for (const v of ['120.000.000', '1.500.000', '121.500.000']) assert(mtext.includes(v), `matrix row shows ${v} (got ${mtext.replace(/\s+/g, ' ')})`);
  const mhead = (await page.locator('[data-testid^="matrix-"] thead').textContent()).toLowerCase();
  assert(mhead.includes(cc.costName.toLowerCase()) && mhead.includes('(trống)') && mhead.includes('tổng'), `matrix columns: cost code, empty key, total (got ${mhead.replace(/\s+/g, ' ')})`);
  await page.getByText('Số liệu cam kết gồm cả đơn hàng chưa gắn mã chi phí.').waitFor();
  await page.locator('.recharts-surface').first().waitFor();
  await page.getByLabel(/^Dự án/).fill('');
  await page.getByRole('button', { name: 'Chạy báo cáo' }).click();
  await page.getByText('Nhập giá trị cho “Dự án”.').waitFor();
  await page.getByLabel(/^Dự án/).fill(project.projectCode);
  await page.getByRole('button', { name: 'Chạy báo cáo' }).click();
  await page.locator('[data-testid^="kpi-"]').first().getByText('121.500.000').waitFor();
  await shot(page, 'studio-reports-02-view', true);
  step('view: matrix 120 000 000 on the cost code + 1 500 000 without one = 121 500 000; required parameter enforced');

  // ---- 3. Versions: edit → v2, restore v1 → v3 -------------------------------------------------------------------------------------
  await page.getByRole('button', { name: 'Sửa', exact: true }).click();
  await page.getByRole('heading', { name: /Sửa báo cáo/ }).waitFor();
  await page.getByRole('list', { name: 'Các phần của báo cáo' }).getByRole('button', { name: /^Văn bản/ }).click();
  await page.getByLabel('Tiêu đề phần').fill('Ghi chú giao ban');
  await page.getByLabel('Lý do thay đổi').fill('Đặt tên phần ghi chú');
  await page.getByRole('button', { name: 'Lưu phiên bản mới' }).click();
  await toastText(page, 'Đã lưu phiên bản 2.');
  await page.getByRole('heading', { name: 'Ghi chú giao ban' }).waitFor();
  await page.getByRole('button', { name: 'Lịch sử' }).click();
  const hist = page.getByRole('dialog');
  await hist.getByText(/Phiên bản 2 ·/).waitFor();
  await hist.getByText('Đặt tên phần ghi chú', { exact: false }).waitFor();
  await hist.locator('li').filter({ hasText: /Phiên bản 1 ·/ }).getByRole('button', { name: 'Khôi phục' }).click();
  await toastText(page, 'Đã khôi phục thành phiên bản 3.');
  await page.getByText('v3', { exact: true }).waitFor();
  step('versions: v2 saved with its reason, v1 restored as v3 (history kept)');

  // ---- 4. Project manager: shared read-only, his own rights ------------------------------------------------------------------------
  const pmId = (await api(pm, 'GET', '/api/auth/me')).userId;
  await api(token, 'PUT', `/api/studio/reports/${reportId}/shares`, [{ userId: pmId, roleId: null, canEdit: false }]);
  const pctx = await browser.newContext({ viewport: { width: 1280, height: 900 }, locale: 'vi-VN' });
  const ppage = await pctx.newPage();
  watch(ppage, 'pm');
  await login(ppage, pmName, NEW_PASS);
  await ppage.goto(`${BASE}/studio/reports`);
  await ppage.getByText(reportName).locator('visible=true').first().click();
  await ppage.locator('[data-testid^="kpi-"]').first().getByText('121.500.000').waitFor({ timeout: 30000 });
  assert(await ppage.getByRole('button', { name: 'Sửa', exact: true }).count() === 0, 'read-only share: no edit button');
  const edit = await call(pm, 'PUT', `/api/studio/reports/${reportId}`, { reportName: 'x', definition: { sections: [{ id: 'k', type: 'KPI', measures: ['COST_COMMITTED'] }] }, rowVersion: 'AAAAAAAAAAA=' });
  assert(edit.status === 403, `PM cannot edit through the API (got ${edit.status})`);
  await shot(ppage, 'studio-reports-03-pm');
  step('project manager: sees the shared report with their own rights, cannot edit (UI hidden, API 403)');

  // ---- 5. Site engineer + phone ---------------------------------------------------------------------------------------------------
  const ectx = await browser.newContext({ viewport: { width: 1280, height: 900 }, locale: 'vi-VN' });
  const epage = await ectx.newPage();
  watch(epage, 'eng');
  await login(epage, engName, NEW_PASS);
  await epage.goto(`${BASE}/studio/reports`);
  await epage.getByText('Bạn không có quyền truy cập chức năng này').waitFor();
  const er = await call(eng, 'POST', `/api/studio/reports/${reportId}/run`, {});
  assert(er.status === 403, `engineer refused by the API (got ${er.status})`);
  step('site engineer: no studio reports (UI gate + API 403)');

  const mctx = await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' });
  const mpage = await mctx.newPage();
  watch(mpage, 'mobile');
  await login(mpage, ADMIN, ADMIN_PASS);
  await mpage.goto(`${BASE}/studio/reports/${reportId}`);
  await mpage.getByTestId('studio-report').waitFor({ timeout: 30000 });
  await noOverflow(mpage, 'report view');
  const wide = await mpage.evaluate(() => [...document.querySelectorAll('[data-testid="studio-report"] > *')].map(e => e.getBoundingClientRect().right).filter(r => r > window.innerWidth + 1).length);
  assert(wide === 0, `phone: every section fits the screen (${wide} wider)`);
  await shot(mpage, 'studio-reports-04-mobile', true);
  step('phone: the report renders without page overflow (tables scroll in their own box)');

  await browser.close();
  if (problems.length) { console.error(problems.join('\n')); process.exit(1); }
  console.log('Studio reports E2E passed');
})().catch(e => { console.error(e); console.error(problems.join('\n')); process.exit(1); });
