/*
 * Report Studio phase 1 (semantic layer) end-to-end against a running stack (API + web). No sample data is seeded: the run creates its own active
 * project, an approved budget of 100M on a cost code and two approved POs (8 000 × 15 000 on the cost code, 100 × 15 000 without one) through the
 * business APIs; every number below is computed by the server from those documents.
 *   BASE_URL=http://localhost:5173 TENANT=DEMO ADMIN_USER=admin ADMIN_PASS=... node e2e/studio.e2e.cjs
 * Admin, through the UI: /studio home lists only working entries → Explore: picks "Chi phí cam kết", "Ngân sách được duyệt" and the formula
 * "Tỷ lệ cam kết so với ngân sách", groups by project, filters on the run's project → 121 500 000 / 100 000 000 / 121,5 % with a totals row, a chart
 * view and the lineage of every number → Model: an invalid formula is explained, a valid one is saved (v1), edited (v2) with its history → the
 * unit price is flagged sensitive by default → the query log lists the runs. Project manager: sees only the project, payables are marked "Không
 * có quyền", the API refuses the sensitive unit price (403). Site engineer: no studio (UI gate + API 403). Phone: explore without overflow.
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
const NEW_PASS = 'Studio#P1-2026';
fs.mkdirSync(OUT, { recursive: true });

const problems = [];
function watch(page, tag, allow = []) {
  page.on('console', m => {
    if (m.type() !== 'error' || allow.some(a => m.text().includes(a))) return;
    if (/status of 4\d\d/.test(m.text())) return;
    problems.push(`[${tag}] console: ${m.text()}`);
  });
  page.on('response', r => {
    if (r.status() >= 400 && r.status() < 500 && r.url().includes('/api/') && !allow.some(a => String(r.status()) === a))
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
async function pick(page, name) {
  const box = page.getByTestId('measure-picker').getByRole('checkbox', { name, exact: true });
  await box.check();
}
async function runExplore(page, projectCode, measures) {
  for (const m of measures) await pick(page, m);
  await page.getByLabel('Thêm chiều').selectOption('PROJECT');
  await page.getByRole('button', { name: 'Thêm điều kiện' }).click();
  await page.getByLabel('Chiều lọc 1').selectOption('PROJECT');
  await page.getByLabel('Giá trị', { exact: true }).fill(projectCode);
  await page.getByRole('button', { name: 'Chạy phân tích' }).click();
  await page.getByTestId('studio-result').waitFor({ timeout: 30000 });
}

(async () => {
  const browser = await chromium.launch();
  // ---- setup through the business APIs (flows covered by earlier E2E) ---------------------------------------------------------------
  const token = await loginApi(ADMIN, ADMIN_PASS);
  const me = await api(token, 'GET', '/api/auth/me');
  const roles = await api(token, 'GET', '/api/admin/roles');
  const companies = me.companies.map(c => c.id);
  const dir = await user(token, `gdst${run}`, 'Giám đốc Studio E2E', 'DIRECTOR', null, roles, companies);
  const investor = await api(token, 'POST', '/api/partners', { partnerName: `CĐT Studio E2E ${run}`, partnerType: 'ORGANIZATION', isInvestor: true, isCustomer: true, status: 'ACTIVE', email: `cdtst${run}@example.vn` });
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
  const pmName = `pmst${run}`, engName = `ksst${run}`;
  const pm = await user(token, pmName, 'Giám đốc dự án Studio', 'PROJECT_MANAGER', project.id, roles, companies);
  const eng = await user(token, engName, 'Kỹ sư Studio', 'SITE_ENGINEER', project.id, roles, companies);
  step(`setup: ${project.projectCode} – budget 100M on ${cc.costCode}, POs 120M (coded) + 1.5M (no cost code), PM and engineer on the project`);

  // ---- 1. Admin: studio home → explore -----------------------------------------------------------------------------------------------
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 950 }, locale: 'vi-VN' });
  const page = await ctx.newPage();
  watch(page, 'admin');
  await login(page, ADMIN, ADMIN_PASS);
  await page.goto(`${BASE}/studio`);
  await page.getByRole('heading', { name: 'Report Studio' }).waitFor();
  for (const t of ['Khám phá số liệu', 'Mô hình dữ liệu & chỉ số', 'Báo cáo', 'Bảng điều khiển']) await page.getByRole('link', { name: new RegExp(t) }).first().waitFor();
  await shot(page, 'studio-01-home');
  await page.getByRole('link', { name: /Khám phá số liệu/ }).click();
  await page.getByRole('heading', { name: 'Khám phá số liệu' }).waitFor();
  await runExplore(page, project.projectCode, ['Chi phí cam kết', 'Ngân sách được duyệt', 'Tỷ lệ cam kết so với ngân sách']);
  const table = page.getByTestId('studio-result');
  const row = table.locator('tbody tr').filter({ hasText: project.projectCode });
  await row.waitFor();
  const cells = await row.locator('td').allInnerTexts();
  assert(cells.includes('121.500.000'), `committed 121.500.000 (got ${cells.join(' | ')})`);
  assert(cells.includes('100.000.000'), 'approved budget 100.000.000');
  assert(cells.includes('121,5%'), 'committed vs budget 121,5%');
  assert(cells.includes(project.projectName), 'project name label');
  const total = await table.locator('tfoot td').allInnerTexts();
  assert(total[0] === 'Tổng cộng' && total.includes('121,5%'), `totals row (got ${total.join(' | ')})`);
  await page.getByText('Nguồn gốc số liệu').waitFor();
  await page.getByText(/SUM “Số tiền” trên Sổ chi phí dự án|trên Sổ chi phí dự án/).first().waitFor();
  await page.getByText('PCT([COST_COMMITTED], [BUDGET_APPROVED])').waitFor();
  await shot(page, 'studio-02-explore-table', true);
  await page.getByRole('button', { name: 'Biểu đồ' }).click();
  await page.locator('.recharts-surface').first().waitFor();
  await page.getByText(/Biểu đồ chỉ vẽ các chỉ số cùng đơn vị/).waitFor(); // % is not drawn on the money axis
  await shot(page, 'studio-03-explore-chart');
  step('explore: 121 500 000 committed vs 100 000 000 budget = 121,5 % (totals row, lineage, chart on one axis)');

  // ---- 2. Model: formula registry with validation and versions -----------------------------------------------------------------------
  await page.goto(`${BASE}/studio/model`);
  await page.getByRole('heading', { name: 'Mô hình dữ liệu & chỉ số' }).waitFor();
  await page.getByTestId('measure-table').getByText('COST_COMMITTED', { exact: true }).waitFor();
  const code = `E2E_COMMIT_${run}`;
  await page.getByRole('button', { name: 'Tạo chỉ số' }).click();
  const dlg = page.getByRole('dialog');
  await dlg.getByLabel('Mã chỉ số').fill(code);
  await dlg.getByLabel('Tên hiển thị').fill(`Tỷ lệ cam kết E2E ${run}`);
  await dlg.getByLabel('Định nghĩa nghiệp vụ').fill('Chi phí cam kết so với ngân sách được duyệt, dùng cho họp giao ban tuần.');
  await dlg.getByLabel('Công thức').fill('EXEC([COST_COMMITTED])');
  await dlg.getByText(/Hàm 'EXEC' không được hỗ trợ/).waitFor();
  await dlg.getByLabel('Công thức').fill('PCT([COST_COMMITTED], [BUDGET_APPROVED])');
  await dlg.getByText('Hợp lệ.').waitFor();
  await dlg.getByLabel('Đơn vị').selectOption('PERCENT');
  await dlg.getByLabel('Khi không có dữ liệu').selectOption('NULL');
  await shot(page, 'studio-04-formula-editor');
  await dlg.getByRole('button', { name: 'Lưu' }).click();
  await toastText(page, 'Đã tạo chỉ số.');
  const mrow = page.getByTestId('measure-table').locator('tr').filter({ hasText: code });
  await mrow.getByText('v1').waitFor();
  await mrow.getByRole('button', { name: /^Sửa / }).click();
  await dlg.getByLabel('Công thức').fill('ROUND(PCT([COST_COMMITTED], [BUDGET_APPROVED]), 0)');
  await dlg.getByText('Hợp lệ.').waitFor();
  await dlg.getByLabel('Lý do thay đổi').fill('Làm tròn cho báo cáo tuần');
  await dlg.getByRole('button', { name: 'Lưu' }).click();
  await toastText(page, 'Đã lưu phiên bản 2.');
  await mrow.getByText('v2').waitFor();
  await mrow.getByRole('button', { name: /^Lịch sử / }).click();
  await page.getByRole('dialog').getByText(/Phiên bản 2 ·/).waitFor();
  await page.getByRole('dialog').getByText('Làm tròn cho báo cáo tuần').waitFor();
  await page.getByRole('dialog').getByText(/Phiên bản 1 ·/).waitFor();
  await page.keyboard.press('Escape');
  const viaApi = await api(token, 'POST', '/api/studio/query', { measures: [code], filters: [{ dimension: 'PROJECT', op: 'EQ', value: project.projectCode }] });
  assert(viaApi.rows[0][0] === 122, `new version used at once: ROUND(121.5) = 122 (got ${viaApi.rows[0][0]})`);
  step('model: invalid formula explained, valid one saved v1 → v2 with history; the new version computes 122');

  await page.getByRole('tab', { name: /Nguồn & trường/ }).click();
  await page.getByRole('button', { name: /Dòng đơn mua hàng/ }).click();
  const unitSel = page.getByLabel('Mức nhạy cảm của Đơn giá');
  assert((await unitSel.inputValue()) === 'default' && (await unitSel.locator('option:checked').innerText()).includes('nhạy cảm'), 'unit price sensitive by default');
  await page.getByRole('tab', { name: /Quan hệ/ }).click();
  await page.getByText('Nhiều – một').first().waitFor();
  await page.getByRole('tab', { name: /Nhật ký truy vấn/ }).click();
  await page.getByRole('table', { name: 'Nhật ký truy vấn' }).getByText(/COST_COMMITTED/).first().waitFor();
  await shot(page, 'studio-05-query-log');
  step('model: unit price sensitive by default, approved relationships listed, executions logged');

  // ---- 3. Project manager: own project only, no payables, no sensitive fields -------------------------------------------------------
  const pctx = await browser.newContext({ viewport: { width: 1280, height: 900 }, locale: 'vi-VN' });
  const ppage = await pctx.newPage();
  watch(ppage, 'pm');
  await login(ppage, pmName, NEW_PASS);
  await ppage.goto(`${BASE}/studio/explore`);
  await ppage.getByRole('heading', { name: 'Khám phá số liệu' }).waitFor();
  const payables = ppage.getByTestId('measure-picker').locator('li').filter({ hasText: 'Công nợ phải trả còn lại' });
  await payables.getByText('Không có quyền').waitFor();
  assert(await payables.getByRole('checkbox').isDisabled(), 'payables measure disabled for the PM');
  await pick(ppage, 'Chi phí cam kết');
  await ppage.getByLabel('Thêm chiều').selectOption('PROJECT');
  await ppage.getByRole('button', { name: 'Chạy phân tích' }).click();
  await ppage.getByTestId('studio-result').waitFor();
  const pmRows = await ppage.getByTestId('studio-result').locator('tbody tr').allInnerTexts();
  assert(pmRows.length === 1 && pmRows[0].includes(project.projectCode), `PM sees only the project (got ${pmRows.length} rows)`);
  const unit = await call(pm, 'POST', '/api/analytics/query', { sourceCode: 'PO_LINE', query: { columns: [{ field: 'poNo' }, { field: 'unitPrice', aggregate: 'MAX' }] } });
  assert(unit.status === 403, `PM refused the sensitive unit price (got ${unit.status})`);
  const pay = await call(pm, 'POST', '/api/studio/query', { measures: ['PAYABLE_OPEN'] });
  assert(pay.status === 403, `PM refused payables by the API (got ${pay.status})`);
  await shot(ppage, 'studio-06-pm');
  step('project manager: one project, payables not offered and refused (403), sensitive unit price refused (403)');

  // ---- 4. Site engineer: no studio; phone layout ------------------------------------------------------------------------------------
  const ectx = await browser.newContext({ viewport: { width: 1280, height: 900 }, locale: 'vi-VN' });
  const epage = await ectx.newPage();
  watch(epage, 'eng');
  await login(epage, engName, NEW_PASS);
  await epage.goto(`${BASE}/studio`);
  await epage.getByText('Bạn không có quyền truy cập chức năng này').waitFor();
  for (const [m, u, b] of [['GET', '/api/studio/model'], ['POST', '/api/studio/query', { measures: ['PROJECT_COUNT'] }]]) {
    const r = await call(eng, m, u, b);
    assert(r.status === 403, `engineer ${m} ${u} → 403 (got ${r.status})`);
  }
  step('site engineer: studio gated in the UI and refused by the API (403)');

  const mctx = await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' });
  const mpage = await mctx.newPage();
  watch(mpage, 'mobile');
  await login(mpage, ADMIN, ADMIN_PASS);
  await mpage.goto(`${BASE}/studio/explore?m=COST_COMMITTED,BUDGET_APPROVED&d=PROJECT`);
  await mpage.getByRole('heading', { name: 'Khám phá số liệu' }).waitFor();
  await mpage.getByRole('button', { name: 'Chạy phân tích' }).click();
  await mpage.getByTestId('studio-result').waitFor();
  await noOverflow(mpage, 'explore');
  await shot(mpage, 'studio-07-mobile');
  step('phone: explore runs without page overflow (the result table scrolls in its own box)');

  await browser.close();
  if (problems.length) { console.error(problems.join('\n')); process.exit(1); }
  console.log('Studio E2E passed');
})().catch(e => { console.error(e); console.error(problems.join('\n')); process.exit(1); });
