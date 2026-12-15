/*
 * Report Studio phase 3 (dashboard builder) end-to-end against a running stack (API + web). No sample data: the run creates an active project with an
 * approved budget of 100M on a cost code and two approved POs (8 000 × 15 000 on the cost code, 100 × 15 000 without one) through the business APIs.
 *   BASE_URL=http://localhost:5173 TENANT=DEMO ADMIN_USER=admin ADMIN_PASS=... node e2e/studio-dashboards.e2e.cjs
 * Admin, through the UI: builds a dashboard – a global project filter, a KPI widget (committed / budget), a bar chart of committed cost by project
 * that drills into cost codes, and a payables KPI – previews and saves it. On the saved dashboard: drills the project into its cost codes
 * (120M + 1.5M), cross-filters the cost code so the KPI shows 120M, clears it and goes back up one level. Creates a dashboard from a role template.
 * Assigns the dashboard to the project-manager role: the project manager finds it under their role and runs it with their own rights (payables
 * denied, no edit). Site engineer: no dashboards (UI gate + API 403). Phone: no page overflow. Fails on console errors or unexpected 4xx/5xx.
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
const NEW_PASS = 'Studio#P3-2026';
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
  const dir = await user(token, `gdsd${run}`, 'Giám đốc Studio E2E', 'DIRECTOR', null, roles, companies);
  const investor = await api(token, 'POST', '/api/partners', { partnerName: `CĐT Studio E2E ${run}`, partnerType: 'ORGANIZATION', isInvestor: true, isCustomer: true, status: 'ACTIVE', email: `cdtsd${run}@example.vn` });
  let project = await api(token, 'POST', '/api/projects', { projectName: `Nhà xưởng Studio E2E ${run}`, investorPartnerId: investor.id, contractValue: 3e9, budgetAmount: 2e9, currencyCode: 'VND', startDate: '2026-12-01', plannedEndDate: '2027-12-31', projectManagerUserId: me.userId });
  await approve(dir, await api(token, 'POST', `/api/projects/${project.id}/submit-activation`));
  project = await api(token, 'GET', `/api/projects/${project.id}`);
  const cc = await api(token, 'POST', '/api/boqs/cost-codes', { costCode: `SD${run}`, costName: `Kết cấu thép ${run}`, costElement: 'MATERIAL' });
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
  const cat = await api(token, 'POST', '/api/materials/categories', { categoryCode: `SD${run}`, categoryName: `Thép Studio ${run}`, sortOrder: 1 });
  let mat = await api(token, 'POST', '/api/materials', { materialName: `Thép hình Studio ${run}`, categoryId: cat.id, baseUomId: kg.id, specification: 'SS400' });
  mat = await api(token, 'POST', `/api/materials/${mat.id}/status`, { status: 'ACTIVE' });
  for (const line of [{ quantity: 8_000, costCodeId: cc.id }, { quantity: 100, costCodeId: null }]) {
    let po = await api(token, 'POST', '/api/purchase-orders', { projectId: project.id, supplierPartnerId: supplierId, currencyCode: 'VND', lines: [{ materialId: mat.id, unitPrice: 15_000, vatRate: 10, ...line }] });
    po = await api(token, 'POST', `/api/purchase-orders/${po.id}/submit`);
    await approve(dir, po.workflowInstanceId);
  }
  const pmName = `pmsd${run}`, engName = `kssd${run}`;
  const pm = await user(token, pmName, 'Giám đốc dự án Studio', 'PROJECT_MANAGER', project.id, roles, companies);
  const eng = await user(token, engName, 'Kỹ sư Studio', 'SITE_ENGINEER', project.id, roles, companies);
  step(`setup: ${project.projectCode} – budget 100M on ${cc.costCode}, POs 120M (coded) + 1.5M (no cost code), PM and engineer on the project`);

  // ---- 1. Admin builds the dashboard in the UI ---------------------------------------------------------------------------------------
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 950 }, locale: 'vi-VN' });
  const page = await ctx.newPage();
  watch(page, 'admin');
  await login(page, ADMIN, ADMIN_PASS);
  await page.goto(`${BASE}/studio`);
  await page.getByRole('link', { name: /Dashboard Studio/ }).click();
  await page.getByRole('heading', { name: 'Dashboard Studio' }).waitFor();
  await page.getByRole('button', { name: 'Tạo dashboard' }).click();
  await page.getByRole('heading', { name: 'Dashboard mới' }).waitFor();
  const boardName = `Điều hành chi phí ${run}`;
  await page.getByLabel('Tên dashboard').fill(boardName);
  await page.getByRole('button', { name: 'Thêm bộ lọc chung' }).click();
  await page.getByLabel('Giá trị mặc định').fill(project.projectCode);
  const add = name => page.getByRole('button', { name: `Thêm “${name}” vào widget` }).click();
  // the KPI widget is there from the start
  await page.getByLabel('Tiêu đề widget').fill('Chi phí và ngân sách');
  await add('Chi phí cam kết');
  await add('Ngân sách được duyệt');
  // bar: committed by project, drill into cost codes
  await page.getByRole('group', { name: 'Thêm widget' }).getByRole('button', { name: 'Cột' }).click();
  await page.getByLabel('Tiêu đề widget').fill('Cam kết theo dự án');
  await add('Chi phí cam kết');
  await page.getByRole('button', { name: 'Thêm chiều “Công trình / dự án”' }).click();
  await page.getByLabel('Thêm mức đi sâu').selectOption('COST_CODE');
  // payables KPI: the project manager may not see it
  await page.getByRole('group', { name: 'Thêm widget' }).getByRole('button', { name: 'Thẻ KPI' }).click();
  await page.getByLabel('Tiêu đề widget').fill('Công nợ phải trả');
  await page.getByLabel('Độ rộng widget').selectOption('4');
  await add('Công nợ phải trả còn lại');
  await page.getByRole('button', { name: 'Xem trước' }).click();
  const canvas = page.getByRole('list', { name: 'Các widget của dashboard' });
  await canvas.locator('[data-testid^="kpi-"]').first().waitFor({ timeout: 30000 });
  const pre = await canvas.locator('[data-testid^="kpi-"]').first().innerText();
  for (const v of ['121.500.000', '100.000.000']) assert(pre.includes(v), `preview KPI shows ${v} (got ${pre.replace(/\n/g, ' | ')})`);
  await shot(page, 'studio-dashboards-01-builder', true);
  await page.getByRole('button', { name: 'Lưu dashboard' }).click();
  await toastText(page, 'Đã tạo dashboard.');
  await page.getByRole('heading', { name: boardName }).waitFor();
  const boardId = Number(page.url().split('/').pop());
  assert(boardId > 0, 'navigated to the saved dashboard');
  step('builder: global project filter, KPI, bar with a drill level, payables KPI – preview 121 500 000 / 100 000 000, saved');

  // ---- 2. Drill, cross-filter, back up ---------------------------------------------------------------------------------------------
  await page.getByTestId('studio-dashboard').waitFor({ timeout: 30000 });
  const kpiBox = page.locator('section[aria-label="Chi phí và ngân sách"]');
  await kpiBox.getByText('121.500.000').waitFor({ timeout: 30000 });
  const bar = page.locator('section[aria-label="Cam kết theo dự án"]');
  const pickIn = async (title, re) => {
    const sel = page.getByLabel(`Chọn giá trị – ${title}`);
    const opts = await sel.locator('option').allInnerTexts();
    const i = opts.findIndex(o => re.test(o));
    assert(i > 0, `option ${re} in ${title} (got ${opts.join(' | ')})`);
    await sel.selectOption({ index: i });
  };
  await pickIn('Cam kết theo dự án', new RegExp(project.projectCode));
  await bar.getByRole('button', { name: 'Đi sâu: Mã chi phí' }).click();
  await bar.getByRole('navigation', { name: 'Đường đi sâu' }).waitFor();
  await pickIn('Cam kết theo dự án', new RegExp(cc.costCode));
  await bar.getByRole('button', { name: 'Lọc các widget khác' }).click();
  await page.getByTestId('cross-filters').waitFor();
  await kpiBox.getByText('120.000.000').first().waitFor({ timeout: 30000 });
  await bar.getByText(/Đang lọc các widget khác/).waitFor();
  await shot(page, 'studio-dashboards-02-drill-cross', true);
  await page.getByTestId('cross-filters').getByRole('button', { name: 'Bỏ tất cả' }).click();
  await kpiBox.getByText('121.500.000').waitFor({ timeout: 30000 });
  await bar.getByRole('button', { name: 'Lên một mức' }).click();
  await bar.getByRole('button', { name: 'Đi sâu: Mã chi phí' }).waitFor({ timeout: 30000 });
  step('view: drill project → cost codes, cross-filter the cost code (KPI 120 000 000), clear (121 500 000), back up one level');

  // ---- 3. Template ------------------------------------------------------------------------------------------------------------------
  await page.goto(`${BASE}/studio/dashboards`);
  await page.getByRole('button', { name: 'Tạo từ mẫu' }).click();
  const tpl = page.getByTestId('template-PROCUREMENT');
  await tpl.waitFor({ timeout: 20000 });
  const tplName = `Mua sắm ${run}`;
  await tpl.getByRole('textbox').fill(tplName);
  await tpl.getByRole('button', { name: 'Tạo từ mẫu này' }).click();
  await toastText(page, 'Đã tạo dashboard từ mẫu.');
  await page.getByRole('heading', { name: tplName }).waitFor();
  await page.getByTestId('studio-dashboard').waitFor({ timeout: 30000 });
  const tplId = Number(page.url().split('/').pop());
  assert(await page.locator('[data-testid^="widget-"]').count() > 0, 'template widgets rendered');
  step('template: procurement dashboard created from a role template and run');

  // ---- 4. Assign to the project-manager role ----------------------------------------------------------------------------------------
  await page.goto(`${BASE}/studio/dashboards/${boardId}`);
  await page.getByRole('heading', { name: boardName }).waitFor();
  await page.getByRole('button', { name: 'Vai trò', exact: true }).click();
  const rdlg = page.getByRole('dialog');
  const pmRole = roles.find(r => r.roleCode === 'PROJECT_MANAGER');
  await rdlg.getByRole('checkbox', { name: pmRole.roleName, exact: true }).check();
  await rdlg.getByRole('button', { name: 'Lưu vai trò' }).click();
  await toastText(page, 'Đã cập nhật vai trò.');

  const pctx = await browser.newContext({ viewport: { width: 1280, height: 900 }, locale: 'vi-VN' });
  const ppage = await pctx.newPage();
  watch(ppage, 'pm');
  await login(ppage, pmName, NEW_PASS);
  await ppage.goto(`${BASE}/studio/dashboards`);
  await ppage.getByRole('heading', { name: 'Dành cho vai trò của bạn' }).waitFor();
  await ppage.getByText(boardName).locator('visible=true').first().click();
  await ppage.getByRole('heading', { name: boardName }).waitFor();
  await ppage.locator('section[aria-label="Chi phí và ngân sách"]').getByText('121.500.000').waitFor({ timeout: 30000 });
  await ppage.locator('section[aria-label="Công nợ phải trả"]').getByText(/Không có quyền/).waitFor();
  assert(await ppage.getByRole('button', { name: 'Sửa', exact: true }).count() === 0, 'role assignment is read-only: no edit button');
  const pedit = await call(pm, 'DELETE', `/api/studio/dashboards/${boardId}`);
  assert(pedit.status === 403, `PM cannot delete through the API (got ${pedit.status})`);
  await shot(ppage, 'studio-dashboards-03-pm', true);
  step('project manager: finds the dashboard under their role, runs it with their own rights (payables denied), cannot edit (API 403)');

  // ---- 5. Site engineer + phone ---------------------------------------------------------------------------------------------------
  const ectx = await browser.newContext({ viewport: { width: 1280, height: 900 }, locale: 'vi-VN' });
  const epage = await ectx.newPage();
  watch(epage, 'eng');
  await login(epage, engName, NEW_PASS);
  await epage.goto(`${BASE}/studio/dashboards`);
  await epage.getByText('Bạn không có quyền truy cập chức năng này').waitFor();
  const er = await call(eng, 'POST', `/api/studio/dashboards/${boardId}/run`, {});
  assert(er.status === 403, `engineer refused by the API (got ${er.status})`);
  step('site engineer: no dashboards (UI gate + API 403)');

  const mctx = await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' });
  const mpage = await mctx.newPage();
  watch(mpage, 'mobile');
  await login(mpage, ADMIN, ADMIN_PASS);
  await mpage.goto(`${BASE}/studio/dashboards/${boardId}`);
  await mpage.getByTestId('studio-dashboard').waitFor({ timeout: 30000 });
  await mpage.locator('section[aria-label="Chi phí và ngân sách"]').getByText('121.500.000').waitFor({ timeout: 30000 });
  await noOverflow(mpage, 'dashboard view');
  await shot(mpage, 'studio-dashboards-04-mobile', true);
  step('phone: the dashboard renders without page overflow');

  // clean up the template dashboard (the run's own data)
  await api(token, 'DELETE', `/api/studio/dashboards/${tplId}`);
  await browser.close();
  if (problems.length) { console.error(problems.join('\n')); process.exit(1); }
  console.log('Studio dashboards E2E passed');
})().catch(e => { console.error(e); console.error(problems.join('\n')); process.exit(1); });
