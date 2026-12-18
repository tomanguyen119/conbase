/*
 * V093 – approval workflow aligned with the shared workflow-engine design (HrOnline v2 WORKFLOW_ARCHITECTURE.md), end to end against a running stack:
 *   BASE_URL=http://localhost:5173 ADMIN_USER=admin ADMIN_PASS=... node e2e/workflow-hronline.e2e.cjs
 * Setup by API: an active project, a department tree (Ban giám đốc T ⊃ Phòng dự toán M ∋ requester R), a fresh role with three council members.
 * Admin (desktop, UI, V094 diagram designer): Quy trình duyệt → new diagram for "Phiên bản dự toán / BOQ" on the project – line manager level 1 →
 * condition "≥ 1 triệu" → council "đủ 2 người" → condition "> 1 tỷ" → line manager level 2; both "else" lines to Đã duyệt (one by the select, one by
 * dragging a line); a palette node dragged in and left unconnected is reported and deleted with the Delete key. Simulates the unsaved draft (path
 * on the diagram highlighted), saves it, simulates again from the page and reopens the saved diagram; the designer on a phone does not overflow. R submits two real BOQs (API). M (desktop) filters the inbox, reads the
 * SLA as text and approves both in bulk (per-item result). A council member on a phone approves both in bulk; a second member does the same → the
 * quorum is reached and both BOQs are approved (API check), the third member's tasks are closed. Fails on console errors, unexpected 4xx/5xx or
 * horizontal overflow on the phone; screenshots in e2e/screenshots.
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
const NEW_PASS = 'Wf#Hron2026x';
fs.mkdirSync(OUT, { recursive: true });

const problems = [];
function watch(page, tag) {
  page.on('console', m => {
    if (m.type() !== 'error') return;
    if (/status of 4\d\d/.test(m.text())) return; // the response listener below decides about 4xx
    problems.push(`[${tag}] console: ${m.text()}`);
  });
  page.on('response', r => {
    if (r.status() === 401 && r.url().endsWith('/api/auth/refresh') && new URL(page.url()).pathname === '/login') return;
    if (r.status() >= 400 && r.url().includes('/api/')) problems.push(`[${tag}] unexpected ${r.status()} ${r.request().method()} ${r.url()}`);
  });
  page.on('pageerror', e => problems.push(`[${tag}] pageerror: ${e.message}`));
}
const step = s => console.log(`✔ ${s}`);
const shot = (p, name, full = true) => p.screenshot({ path: `${OUT}/wfh-${name}.png`, fullPage: full });
const assert = (c, msg) => { if (!c) throw new Error(`ASSERT: ${msg}`); };
const sleep = ms => new Promise(r => setTimeout(r, ms));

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
async function user(token, name, fullName, roleCode, scope, roles, companies, departmentId = null) {
  const u = await api(token, 'POST', '/api/admin/users', { userName: name, fullName, email: `${name}@example.vn`, phone: null, password: 'Temp#Pass12345', userType: 'INTERNAL', partnerId: null, departmentId, hrOnlineEmployeeRef: null, companyIds: companies });
  for (const [code, projectId] of roleCode)
    await api(token, 'POST', `/api/admin/users/${u.id}/roles`, { roleId: roles.find(r => r.roleCode === code).id, scopeType: projectId ? 'PROJECT' : scope, companyId: null, branchId: null, departmentId: null, projectId: projectId ?? null, validFrom: null, validTo: null });
  const t = await loginApi(name, 'Temp#Pass12345');
  await api(t, 'POST', '/api/auth/change-password', { currentPassword: 'Temp#Pass12345', newPassword: NEW_PASS });
  return { id: u.id, name, fullName, token: await loginApi(name, NEW_PASS) };
}
async function login(page, name, pass) {
  await page.context().clearCookies();
  await page.goto(`${BASE}/login`);
  await page.getByLabel('Tên đăng nhập').fill(name);
  await page.getByLabel(/^Mật khẩu\*?$/).fill(pass);
  await page.getByRole('button', { name: 'Đăng nhập' }).click();
  await page.getByRole('heading', { name: 'Bảng điều khiển' }).locator('visible=true').first().waitFor({ timeout: 20000 });
}
async function noOverflow(p, where) {
  const overflow = await p.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
  assert(overflow <= 1, `${where}: no horizontal overflow on the phone (got ${overflow}px)`);
}
async function pick(scope, label, text) {
  const box = scope.getByRole('combobox', { name: label, exact: true });
  await box.click();
  await box.fill(text);
  await scope.page().getByRole('option', { name: new RegExp(text) }).first().click();
}

(async () => {
  // ------------------------------------------------------------------ setup (API)
  const token = await loginApi(ADMIN, ADMIN_PASS);
  const me = await api(token, 'GET', '/api/auth/me');
  const companies = me.companies.map(c => c.id);
  const roles0 = await api(token, 'GET', '/api/admin/roles');
  const dir = await user(token, `gdwf${run}`, `Giám đốc WF ${run}`, [['DIRECTOR', null]], 'TENANT', roles0, companies);
  const investor = await api(token, 'POST', '/api/partners', { partnerName: `CĐT Quy trình E2E ${run}`, partnerType: 'ORGANIZATION', isInvestor: true, isCustomer: true, status: 'ACTIVE', email: `cdtwf${run}@example.vn` });
  let project = await api(token, 'POST', '/api/projects', { projectName: `Quy trình duyệt E2E ${run}`, investorPartnerId: investor.id, contractValue: 1e9, budgetAmount: 8e8, currencyCode: 'VND', startDate: '2026-12-01', plannedEndDate: '2027-12-31', projectManagerUserId: me.userId });
  const act = await api(token, 'POST', `/api/projects/${project.id}/submit-activation`);
  const dt = (await api(dir.token, 'GET', '/api/workflow/tasks?pageSize=200')).items.find(x => x.instanceId === act);
  await api(dir.token, 'POST', `/api/workflow/tasks/${dt.taskId}/act`, { action: 'APPROVE', comment: 'E2E' });
  project = await api(token, 'GET', `/api/projects/${project.id}`);
  assert(project.status === 'ACTIVE', 'project active');

  const councilRole = `HD${run}`;
  await api(token, 'POST', '/api/admin/roles', { roleCode: councilRole, roleName: `Hội đồng duyệt E2E ${run}`, description: null, permissions: [] });
  const roles = await api(token, 'GET', '/api/admin/roles');
  const top = await api(token, 'POST', '/api/admin/departments', { departmentCode: `BGD${run}`, departmentName: `Ban giám đốc ${run}`, parentDepartmentId: null, branchId: null, headUserId: null, status: 'ACTIVE' });
  const dept = await api(token, 'POST', '/api/admin/departments', { departmentCode: `PDT${run}`, departmentName: `Phòng dự toán ${run}`, parentDepartmentId: top.id, branchId: null, headUserId: null, status: 'ACTIVE' });
  const R = await user(token, `wfr${run}`, `Người lập dự toán ${run}`, [['QS', project.id]], 'PROJECT', roles, companies, dept.id);
  const M = await user(token, `wfm${run}`, `Trưởng phòng dự toán ${run}`, [['QS', project.id]], 'PROJECT', roles, companies, dept.id);
  const T = await user(token, `wft${run}`, `Giám đốc khối ${run}`, [['QS', project.id]], 'PROJECT', roles, companies, top.id);
  const A = [];
  for (let i = 1; i <= 3; i++) A.push(await user(token, `wfa${i}${run}`, `Thành viên hội đồng ${i} ${run}`, [[councilRole, project.id]], 'PROJECT', roles, companies));
  await api(token, 'PUT', `/api/admin/departments/${dept.id}`, { departmentCode: dept.departmentCode, departmentName: dept.departmentName, parentDepartmentId: top.id, branchId: null, headUserId: M.id, status: 'ACTIVE' });
  await api(token, 'PUT', `/api/admin/departments/${top.id}`, { departmentCode: top.departmentCode, departmentName: top.departmentName, parentDepartmentId: null, branchId: null, headUserId: T.id, status: 'ACTIVE' });
  step(`setup: dự án ${project.projectCode}; ${dept.departmentName} (trưởng phòng M) ⊂ ${top.departmentName} (T); hội đồng 3 người (vai trò ${councilRole})`);

  const browser = await chromium.launch();
  try {
    // ------------------------------------------------------------------ admin draws the workflow in the diagram designer (desktop UI)
    const ctx = await browser.newContext({ viewport: { width: 1440, height: 1000 }, locale: 'vi-VN' });
    const page = await ctx.newPage();
    watch(page, 'admin');
    await login(page, ADMIN, ADMIN_PASS);
    await page.goto(`${BASE}/admin/workflows`);
    await page.getByRole('heading', { name: 'Quy trình duyệt' }).first().waitFor();
    await page.getByRole('button', { name: 'Thêm quy trình' }).click();
    await page.waitForURL(/\/admin\/workflows\/new$/);
    await page.getByRole('heading', { name: 'Thiết kế quy trình mới' }).waitFor();
    const panel = page.getByRole('complementary', { name: 'Thuộc tính' });
    const canvas = page.getByRole('region', { name: 'Sơ đồ quy trình' });
    const node = text => canvas.locator('.react-flow__node').filter({ hasText: text }).first();
    const nodeId = async text => node(text).getAttribute('data-id');
    const add = async type => page.getByRole('complementary', { name: 'Thành phần sơ đồ' }).getByRole('button', { name: new RegExp(`^${type}`) }).click();

    // general info (nothing selected)
    await panel.getByRole('heading', { name: 'Thông tin chung' }).waitFor();
    await panel.getByLabel(/^Mã quy trình/).fill(`DT3C${run}`);
    await panel.getByLabel(/^Tên quy trình/).fill(`Dự toán 3 cấp E2E ${run}`);
    await panel.getByLabel(/^Loại chứng từ/).selectOption('ESTIMATE_VERSION');
    await panel.getByLabel('Phạm vi áp dụng').selectOption('PROJECT');
    await pick(panel, 'Dự án', project.projectCode);
    await panel.getByText('Sơ đồ hợp lệ về cấu trúc.').waitFor();

    // step 1 (starter node): line manager level 1
    await node('Bước duyệt 1').click();
    await panel.getByLabel(/^Tên bước/).fill('Quản lý trực tiếp');
    assert(await panel.getByLabel('Người duyệt', { exact: true }).inputValue() === 'LINE_MANAGER', 'new step defaults to the line manager');
    await panel.getByLabel('Cấp quản lý').selectOption('1');
    // condition after step 1 (inserted into its line): amount ≥ 1.000.000
    await add('Điều kiện');
    await panel.getByLabel(/^Tên hiển thị/).fill('Giá trị chứng từ');
    await panel.getByRole('textbox', { name: 'Tên nhánh 1' }).fill('Từ 1 triệu');
    await panel.getByRole('button', { name: 'Thêm điều kiện' }).click();
    await panel.getByRole('combobox', { name: 'Phép so sánh 1 của nhánh 1' }).selectOption('ge');
    await panel.getByRole('textbox', { name: 'Giá trị điều kiện 1 của nhánh 1' }).fill('1.000.000');
    // council on the branch: 2 of 3, no return
    await add('Bước duyệt');
    await panel.getByLabel(/^Tên bước/).fill('Hội đồng thẩm định');
    await panel.getByLabel('Người duyệt', { exact: true }).selectOption('ROLE');
    await panel.getByLabel(/^Vai trò/).first().selectOption({ label: `Hội đồng duyệt E2E ${run}` });
    await panel.getByLabel('Cách duyệt').selectOption('QUORUM');
    await panel.getByLabel('Số người cần duyệt').fill('2');
    await panel.getByLabel('Cho phép trả lại người trình').uncheck();
    // second condition: above 1 billion → line manager level 2
    await add('Điều kiện');
    await panel.getByLabel(/^Tên hiển thị/).fill('Trên 1 tỷ?');
    await panel.getByRole('textbox', { name: 'Tên nhánh 1' }).fill('Trên 1 tỷ');
    await panel.getByRole('button', { name: 'Thêm điều kiện' }).click();
    await panel.getByRole('combobox', { name: 'Phép so sánh 1 của nhánh 1' }).selectOption('gt');
    await panel.getByRole('textbox', { name: 'Giá trị điều kiện 1 của nhánh 1' }).fill('1.000.000.000');
    await add('Bước duyệt');
    await panel.getByLabel(/^Tên bước/).fill('Giám đốc khối');
    await panel.getByLabel('Cấp quản lý').selectOption('2');
    step('vẽ sơ đồ: bấm bảng nút để chèn điều kiện / bước duyệt sau nút đang chọn, nhập thuộc tính ở bảng bên phải');

    // "else" of the first condition via the keyboard-friendly select, of the second by dragging a line between the handles
    await node('Giá trị chứng từ').click();
    await panel.getByLabel('Trường hợp khác → tới').selectOption({ label: 'Đã duyệt' });
    const okId = await nodeId('Đã duyệt');
    const c2 = await nodeId('Trên 1 tỷ?');
    await canvas.locator(`.react-flow__node[data-id="${c2}"] .react-flow__handle[data-handleid="else"]`)
      .dragTo(canvas.locator(`.react-flow__node[data-id="${okId}"] .react-flow__handle.target`));
    await canvas.locator('.react-flow__edge').filter({ hasText: 'Trường hợp khác' }).nth(1).waitFor();
    // a node dragged in from the palette, left unconnected, is reported, then removed with the Delete key
    await page.getByRole('complementary', { name: 'Thành phần sơ đồ' }).getByRole('button', { name: /^Gửi thông báo/ }).dragTo(canvas, { targetPosition: { x: 200, y: 60 } });
    await panel.getByText('“Gửi thông báo” chưa nối tới bước tiếp theo.').waitFor({ timeout: 5000 }).catch(async () => {
      await canvas.locator('.react-flow__pane').click({ position: { x: 5, y: 5 } });
      await panel.getByText('“Gửi thông báo” chưa nối tới bước tiếp theo.').waitFor();
    });
    await canvas.locator('.react-flow__pane').click({ position: { x: 5, y: 5 } });
    await panel.getByRole('button', { name: /Gửi thông báo.*không nằm trên đường đi/ }).click();
    await page.keyboard.press('Delete');
    await canvas.locator('.react-flow__node').filter({ hasText: 'Gửi thông báo' }).waitFor({ state: 'detached' });
    await canvas.locator('.react-flow__pane').click({ position: { x: 5, y: 5 } });
    await panel.getByText('Sơ đồ hợp lệ về cấu trúc.').waitFor();
    await page.getByRole('button', { name: 'Sắp xếp tự động' }).click();
    await sleep(500);
    await shot(page, '01-designer', false);
    step('nối “Trường hợp khác” bằng ô chọn và bằng kéo dây; nút kéo từ bảng vào mà chưa nối bị báo lỗi, xóa bằng phím Delete; sắp xếp tự động');

    // simulate the unsaved draft: 13 million → step 1, council; the second condition goes "else"
    await page.getByRole('button', { name: 'Mô phỏng', exact: true }).click();
    const sim = page.getByRole('dialog', { name: 'Mô phỏng bản nháp' });
    await sim.getByLabel('Giá trị chứng từ (VND)').fill('13.000.000');
    await pick(sim, 'Dự án', project.projectCode);
    await pick(sim, 'Người trình', R.fullName);
    await sim.getByRole('button', { name: 'Chạy mô phỏng' }).click();
    const res = sim.getByRole('region', { name: 'Kết quả mô phỏng' });
    await res.getByText('Chứng từ trình được: mọi bước có người duyệt.').waitFor();
    await res.getByText('bản nháp chưa lưu', { exact: false }).waitFor();
    const steps = res.getByRole('list', { name: 'Các bước dự kiến' }).getByRole('listitem').filter({ hasText: /^Bước \d/ });
    assert(await steps.count() === 2, `two approval steps on the path (got ${await steps.count()})`);
    await res.getByRole('list', { name: 'Người duyệt dự kiến bước 1' }).getByText(M.fullName).waitFor();
    for (const a of A) await res.getByRole('list', { name: 'Người duyệt dự kiến bước 2' }).getByText(a.fullName).waitFor();
    await res.getByText(/cần 2\/3 người/).waitFor();
    const path1 = res.getByRole('list', { name: 'Đường đi trên sơ đồ' });
    await path1.getByText('(Từ 1 triệu)').waitFor();
    await path1.getByText('(Trường hợp khác)').waitFor();
    await shot(page, '02-simulate-draft', false);
    await sim.getByRole('button', { name: 'Đóng' }).last().click();
    await page.getByText('Đường đi mô phỏng được tô màu cam').waitFor();
    assert(await node('Giám đốc khối').locator('.opacity-35').count() === 1, 'a step off the simulated path is dimmed');
    assert(await node('Hội đồng thẩm định').locator('.opacity-35').count() === 0, 'a step on the path is not dimmed');
    await shot(page, '03-route-highlight', false);
    step('mô phỏng bản nháp: đường đi Bắt đầu → quản lý → “Từ 1 triệu” → hội đồng (2/3) → “Trường hợp khác” → Đã duyệt, tô màu trên sơ đồ');

    await page.getByRole('button', { name: 'Tạo quy trình' }).click();
    await page.getByRole('status').filter({ hasText: 'Đã tạo quy trình.' }).first().waitFor();
    await page.waitForURL(/\/admin\/workflows$/);
    await page.getByText(`Dự toán 3 cấp E2E ${run}`).waitFor();
    await page.getByText('Sơ đồ · 3 bước duyệt · 2 điều kiện').first().waitFor();
    await page.getByText('(đủ 2 người)').first().waitFor();
    await page.getByText(`Dự án ${project.projectCode}`, { exact: false }).first().waitFor();
    await shot(page, '04-list');
    step('đã lưu: danh sách hiện tên dự án, “Sơ đồ · 3 bước duyệt · 2 điều kiện”, “đủ 2 người”');

    // page-level simulation with sample values above 1 billion → step 3 applies (T)
    await page.getByRole('button', { name: 'Mô phỏng', exact: true }).click();
    const sim2 = page.getByRole('dialog', { name: 'Mô phỏng quy trình duyệt' });
    await sim2.getByLabel('Loại chứng từ').selectOption('ESTIMATE_VERSION');
    await sim2.getByLabel('Giá trị chứng từ (VND)').fill('2.000.000.000');
    await pick(sim2, 'Dự án', project.projectCode);
    await pick(sim2, 'Người trình', R.fullName);
    await sim2.getByRole('button', { name: 'Chạy mô phỏng' }).click();
    await sim2.getByRole('list', { name: 'Người duyệt dự kiến bước 3' }).getByText(T.fullName).waitFor();
    await sim2.getByText(`DT3C${run}`.toUpperCase(), { exact: false }).waitFor();
    await sim2.getByRole('list', { name: 'Đường đi trên sơ đồ' }).getByText('(Trên 1 tỷ)').waitFor();
    await sim2.getByRole('button', { name: 'Đóng' }).last().click();
    step('mô phỏng từ trang (giá trị 2 tỷ): đi nhánh “Trên 1 tỷ”, bước 3 → giám đốc khối');

    // reopen the saved diagram
    await page.getByRole('button', { name: `Sửa sơ đồ Dự toán 3 cấp E2E ${run}` }).click();
    await page.waitForURL(/\/admin\/workflows\/\d+$/);
    await node('Hội đồng thẩm định').waitFor();
    await canvas.locator('.react-flow__edge').filter({ hasText: 'Trên 1 tỷ' }).waitFor();
    assert(await panel.getByLabel(/^Mã quy trình/).isDisabled(), 'code is kept for a new version');
    await shot(page, '05-reopen', false);
    await page.locator('#main').getByRole('link', { name: 'Quy trình duyệt' }).click();
    await page.waitForURL(/\/admin\/workflows$/);
    step('mở lại sơ đồ đã lưu: nút, nhánh và nhãn đường nối giữ nguyên');
    await ctx.close();

    // designer on a phone: panels stack, no horizontal overflow
    const phone = await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' });
    const pp0 = await phone.newPage();
    watch(pp0, 'admin-phone');
    await login(pp0, ADMIN, ADMIN_PASS);
    await pp0.goto(`${BASE}/admin/workflows/new`);
    await pp0.getByRole('heading', { name: 'Thiết kế quy trình mới' }).waitFor();
    await pp0.locator('.react-flow__node').first().waitFor();
    await noOverflow(pp0, 'designer (phone)');
    await shot(pp0, '06-designer-phone');
    await phone.close();
    step('màn hình thiết kế trên điện thoại: các bảng xếp chồng, không tràn ngang');

    // ------------------------------------------------------------------ R submits two real BOQs (API)
    const m3 = (await api(token, 'GET', '/api/materials/catalog')).uoms.find(u => u.uomCode.toUpperCase() === 'M3');
    const boqs = [];
    for (const [i, price] of [[1, 1_300_000], [2, 2_100_000]]) {
      const b = await api(R.token, 'POST', '/api/boqs', { boqName: `BOQ duyệt hội đồng ${i} – ${run}`, boqType: 'CONTRACT', projectId: project.id, currencyCode: 'VND' });
      await api(R.token, 'POST', `/api/boqs/${b.id}/items`, { itemNo: '1', itemType: 'WORK', description: `Bê tông móng ${i}`, uomId: m3.id, quantity: 10, unitPrice: price, sortOrder: 1 });
      const rv = await api(R.token, 'POST', `/api/boqs/${b.id}/submit-review`, { note: 'Trình duyệt E2E' });
      boqs.push({ id: b.id, instanceId: rv.reviewInstanceId, name: `BOQ duyệt hội đồng ${i} – ${run}` });
    }
    const mTasks = (await api(M.token, 'GET', '/api/workflow/tasks?pageSize=200')).items.filter(t => boqs.some(b => b.instanceId === t.instanceId));
    assert(mTasks.length === 2, `M has both tasks (got ${mTasks.length})`);
    step('R trình 2 BOQ thật (13 tr, 21 tr) → cả hai chờ trưởng phòng');

    // ------------------------------------------------------------------ M approves both in bulk (desktop)
    const mctx = await browser.newContext({ viewport: { width: 1366, height: 900 }, locale: 'vi-VN' });
    const mp = await mctx.newPage();
    watch(mp, 'manager');
    await login(mp, M.name, NEW_PASS);
    await mp.goto(`${BASE}/approvals`);
    await mp.getByLabel('Loại chứng từ').selectOption('ESTIMATE_VERSION');
    for (const b of boqs) await mp.getByRole('cell', { name: new RegExp(b.name) }).first().waitFor();
    await mp.getByText(/^Còn \d+ (giờ|phút)$/).first().waitFor();
    await mp.getByLabel('Chỉ việc quá hạn SLA').click();
    await mp.getByText('Không có chứng từ phù hợp bộ lọc.').first().waitFor();
    await mp.getByLabel('Chỉ việc quá hạn SLA').click();
    await mp.getByRole('row').filter({ hasText: boqs[0].name }).first().waitFor();
    for (const b of boqs) await mp.getByRole('row').filter({ hasText: b.name }).getByRole('checkbox').check();
    await mp.getByText('Đã chọn 2 chứng từ').waitFor();
    await shot(mp, '07-inbox-selected');
    await mp.getByRole('button', { name: 'Phê duyệt 2 mục' }).click();
    const conf = mp.getByRole('dialog', { name: 'Phê duyệt 2 chứng từ' });
    await conf.getByLabel(/Ý kiến/).fill('Đồng ý hàng loạt (E2E)');
    await conf.getByRole('button', { name: 'Phê duyệt tất cả' }).click();
    const rdlg = mp.getByRole('dialog', { name: 'Kết quả xử lý hàng loạt' });
    await rdlg.getByText('2 thành công · 0 không thực hiện được').waitFor();
    await shot(mp, '08-bulk-result');
    await rdlg.getByRole('button', { name: 'Đóng' }).last().click();
    step('trưởng phòng: lọc loại chứng từ / quá hạn, SLA bằng chữ, chọn 2 và phê duyệt hàng loạt – kết quả từng mục');
    await mctx.close();

    // ------------------------------------------------------------------ council members on a phone: 2 of 3 approve in bulk
    for (const [i, a] of [[0, A[0]], [1, A[1]]]) {
      const pctx = await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' });
      const pp = await pctx.newPage();
      watch(pp, `council-${i + 1}`);
      await login(pp, a.name, NEW_PASS);
      await pp.goto(`${BASE}/approvals`);
      await pp.getByRole('checkbox', { name: /^Chọn / }).nth(1).waitFor();
      await noOverflow(pp, 'inbox (phone)');
      const boxes = pp.getByRole('checkbox', { name: /^Chọn / });
      const n = await boxes.count();
      assert(n >= 2, `member ${i + 1} sees both tasks (got ${n})`);
      for (let k = 0; k < n; k++) await boxes.nth(k).check();
      await pp.getByText(`Đã chọn ${n} chứng từ`).waitFor();
      await noOverflow(pp, 'inbox with selection (phone)');
      if (i === 0) await shot(pp, '09-phone-selected');
      await pp.getByRole('button', { name: `Phê duyệt ${n} mục` }).click();
      await pp.getByRole('dialog', { name: `Phê duyệt ${n} chứng từ` }).getByRole('button', { name: 'Phê duyệt tất cả' }).click();
      const r = pp.getByRole('dialog', { name: 'Kết quả xử lý hàng loạt' });
      await r.getByText(`${n} thành công · 0 không thực hiện được`).waitFor();
      await noOverflow(pp, 'bulk result (phone)');
      if (i === 1) await shot(pp, '10-phone-result');
      await r.getByRole('button', { name: 'Đóng' }).last().click();
      await pctx.close();
    }
    step('hội đồng trên điện thoại: 2/3 thành viên duyệt hàng loạt, không tràn ngang');

    // ------------------------------------------------------------------ outcome (API)
    for (const b of boqs) {
      const d = await api(token, 'GET', `/api/workflow/instances/${b.instanceId}`);
      assert(d.status === 'APPROVED', `${b.name}: approved (got ${d.status})`);
      assert(d.tasks.filter(t => t.stepNo === 2 && t.status === 'APPROVED').length === 2, 'two council approvals');
      assert(d.tasks.some(t => t.stepNo === 2 && t.status === 'SKIPPED'), 'third council task closed');
      assert(!d.tasks.some(t => t.stepNo === 3), 'step 3 is not on the path of a document below 1 billion');
      const rv = await api(token, 'GET', `/api/boqs/${b.id}/review`);
      assert(rv.status === 'APPROVED', `${b.name}: BOQ approved (got ${rv.status})`);
    }
    const left = (await api(A[2].token, 'GET', '/api/workflow/tasks?pageSize=200')).items.filter(t => boqs.some(b => b.instanceId === t.instanceId));
    assert(left.length === 0, 'the third member has nothing left to approve');
    step('kết quả: 2 BOQ đã duyệt (đủ 2/3), việc của thành viên thứ 3 đóng, bước 3 không nằm trên đường đi (nhánh “Trường hợp khác”)');

    // ------------------------------------------------------------------ cleanup: switch the E2E workflow off (other E2E runs pick active projects)
    for (const d of (await api(token, 'GET', '/api/workflow/definitions')).filter(x => x.workflowCode === `DT3C${run}` && x.isActive))
      await api(token, 'POST', `/api/workflow/definitions/${d.id}/deactivate`);
    step('dọn dẹp: tắt quy trình E2E (phiên bản cũ vẫn được giữ)');
  } finally {
    await browser.close();
  }
  if (problems.length) { console.error(problems.join('\n')); process.exit(1); }
  console.log('ALL OK');
})().catch(e => { console.error(e); if (problems.length) console.error(problems.join('\n')); process.exit(1); });
