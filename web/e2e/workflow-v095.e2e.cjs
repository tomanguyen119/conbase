/*
 * V095 – parallel branches, "trả về bước trước" and the notification settings, end to end against a running stack:
 *   BASE_URL=http://localhost:5173 ADMIN_USER=admin ADMIN_PASS=... node e2e/workflow-v095.e2e.cjs
 * Setup by API: an active project, a department (head M ∋ requester R), users X, P1, P2 and a diagram for "Phiên bản dự toán / BOQ" on the project:
 *   Bắt đầu → quản lý trực tiếp (M) → kiểm tra (X) → Song song { Kỹ thuật: P1 | Tài chính: P2 } → Gộp nhánh → Đã duyệt.
 * Admin (UI): the designer shows the parallel node with both branch labels and the join; adding a "Song song" node from the palette gives two
 * branches. R submits a real BOQ (API); M approves (API). X opens the task in "Phê duyệt" and returns it to the previous step with a reason (UI);
 * the timeline shows "Trả về bước trước" and M's earlier approval as an earlier round. M approves again, X approves (API); P1 and P2 both have a
 * task at the same time; returning from inside a branch is refused (API, RETURN_ACROSS_PARALLEL). P1 approves in the UI, P2 by API → BOQ approved.
 * R (phone): Cá nhân → Thông báo turns e-mail about approvals on (stored preference), sees the push card, no horizontal overflow.
 * Fails on console errors, unexpected 4xx/5xx; screenshots in e2e/screenshots.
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
const NEW_PASS = 'Wf#V095x2026';
fs.mkdirSync(OUT, { recursive: true });

const problems = [];
function watch(page, tag) {
  page.on('console', m => {
    if (m.type() !== 'error') return;
    if (/status of 4\d\d/.test(m.text())) return;
    problems.push(`[${tag}] console: ${m.text()}`);
  });
  page.on('response', r => {
    if (r.status() === 401 && r.url().endsWith('/api/auth/refresh') && new URL(page.url()).pathname === '/login') return;
    if (r.status() >= 400 && r.url().includes('/api/')) problems.push(`[${tag}] unexpected ${r.status()} ${r.request().method()} ${r.url()}`);
  });
  page.on('pageerror', e => problems.push(`[${tag}] pageerror: ${e.message}`));
}
const step = s => console.log(`✔ ${s}`);
const shot = (p, name, full = true) => p.screenshot({ path: `${OUT}/v095-${name}.png`, fullPage: full });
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
const tasksOf = async (u, instanceId) => (await api(u.token, 'GET', '/api/workflow/tasks?pageSize=200')).items.filter(t => t.instanceId === instanceId);
async function openTask(page, boqName) {
  await page.goto(`${BASE}/approvals`);
  await page.getByLabel('Loại chứng từ').selectOption('ESTIMATE_VERSION');
  await page.getByRole('row').filter({ hasText: boqName }).first().waitFor();
  await page.getByRole('cell', { name: new RegExp(boqName) }).first().click(); // a row opens the task
  const dlg = page.getByRole('dialog').filter({ hasText: boqName }).first();
  await dlg.getByRole('heading', { name: 'Tuyến phê duyệt' }).waitFor();
  return dlg;
}

(async () => {
  // ------------------------------------------------------------------ setup (API)
  const token = await loginApi(ADMIN, ADMIN_PASS);
  const me = await api(token, 'GET', '/api/auth/me');
  const companies = me.companies.map(c => c.id);
  const roles = await api(token, 'GET', '/api/admin/roles');
  const dir = await user(token, `gd95${run}`, `Giám đốc V095 ${run}`, [['DIRECTOR', null]], 'TENANT', roles, companies);
  const investor = await api(token, 'POST', '/api/partners', { partnerName: `CĐT V095 ${run}`, partnerType: 'ORGANIZATION', isInvestor: true, isCustomer: true, status: 'ACTIVE', email: `cdt95${run}@example.vn` });
  let project = await api(token, 'POST', '/api/projects', { projectName: `Song song E2E ${run}`, investorPartnerId: investor.id, contractValue: 1e9, budgetAmount: 8e8, currencyCode: 'VND', startDate: '2026-12-01', plannedEndDate: '2027-12-31', projectManagerUserId: me.userId });
  const act = await api(token, 'POST', `/api/projects/${project.id}/submit-activation`);
  const dt = (await api(dir.token, 'GET', '/api/workflow/tasks?pageSize=200')).items.find(x => x.instanceId === act);
  await api(dir.token, 'POST', `/api/workflow/tasks/${dt.taskId}/act`, { action: 'APPROVE', comment: 'E2E' });
  project = await api(token, 'GET', `/api/projects/${project.id}`);
  assert(project.status === 'ACTIVE', 'project active');
  const dept = await api(token, 'POST', '/api/admin/departments', { departmentCode: `P95${run}`, departmentName: `Phòng dự toán V095 ${run}`, parentDepartmentId: null, branchId: null, headUserId: null, status: 'ACTIVE' });
  const R = await user(token, `v95r${run}`, `Người lập ${run}`, [['QS', project.id]], 'PROJECT', roles, companies, dept.id);
  const M = await user(token, `v95m${run}`, `Trưởng phòng ${run}`, [['QS', project.id]], 'PROJECT', roles, companies, dept.id);
  const X = await user(token, `v95x${run}`, `Kiểm tra viên ${run}`, [['QS', project.id]], 'PROJECT', roles, companies);
  const P1 = await user(token, `v95k${run}`, `Kỹ thuật ${run}`, [['QS', project.id]], 'PROJECT', roles, companies);
  const P2 = await user(token, `v95t${run}`, `Tài chính ${run}`, [['QS', project.id]], 'PROJECT', roles, companies);
  await api(token, 'PUT', `/api/admin/departments/${dept.id}`, { departmentCode: dept.departmentCode, departmentName: dept.departmentName, parentDepartmentId: null, branchId: null, headUserId: M.id, status: 'ACTIVE' });
  const stepOf = (extra) => ({ stepName: 'x', approvalMode: 'ANY', allowReturn: true, allowDelegate: true, requireCommentOnReject: true, ...extra });
  const def = await api(token, 'POST', '/api/workflow/definitions', {
    workflowCode: `SS${run}`, workflowName: `Song song E2E ${run}`, documentType: 'ESTIMATE_VERSION', projectId: project.id, priority: 0, isActive: true, steps: [],
    graph: {
      nodes: [
        { id: 'start', type: 'start', x: 0, y: 0 },
        { id: 'm', type: 'approval', x: 0, y: 170, name: 'Quản lý trực tiếp', step: stepOf({ approverType: 'LINE_MANAGER', managerLevel: 1 }) },
        { id: 'x', type: 'approval', x: 0, y: 340, name: 'Kiểm tra hồ sơ', step: stepOf({ approverType: 'USER', approverUserId: X.id }) },
        { id: 'p', type: 'parallel', x: 0, y: 510, name: 'Duyệt song song', branches: [{ id: 'k', label: 'Kỹ thuật' }, { id: 't', label: 'Tài chính' }] },
        { id: 'a1', type: 'approval', x: -150, y: 680, name: 'Kỹ thuật duyệt', step: stepOf({ approverType: 'USER', approverUserId: P1.id }) },
        { id: 'a2', type: 'approval', x: 150, y: 680, name: 'Tài chính duyệt', step: stepOf({ approverType: 'USER', approverUserId: P2.id }) },
        { id: 'j', type: 'join', x: 0, y: 850, name: 'Gộp nhánh' },
        { id: 'ok', type: 'approved', x: 0, y: 1020 },
      ],
      edges: [
        { source: 'start', target: 'm' }, { source: 'm', target: 'x' }, { source: 'x', target: 'p' },
        { source: 'p', sourceHandle: 'k', target: 'a1' }, { source: 'p', sourceHandle: 't', target: 'a2' },
        { source: 'a1', target: 'j' }, { source: 'a2', target: 'j' }, { source: 'j', target: 'ok' },
      ],
    },
  });
  step(`setup: dự án ${project.projectCode}; quy trình ${def.workflowCode}: quản lý → kiểm tra → song song (Kỹ thuật | Tài chính) → gộp → đã duyệt`);

  const browser = await chromium.launch();
  try {
    // ------------------------------------------------------------------ admin: the designer shows parallel + join; the palette adds a parallel node with two branches
    const ctx = await browser.newContext({ viewport: { width: 1440, height: 1000 }, locale: 'vi-VN' });
    const page = await ctx.newPage();
    watch(page, 'admin');
    await login(page, ADMIN, ADMIN_PASS);
    await page.goto(`${BASE}/admin/workflows/${def.id}`);
    const canvas = page.getByRole('region', { name: 'Sơ đồ quy trình' });
    const node = text => canvas.locator('.react-flow__node').filter({ hasText: text }).first();
    await node('Duyệt song song').waitFor();
    for (const t of ['Kỹ thuật', 'Tài chính']) await node('Duyệt song song').getByText(t, { exact: true }).first().waitFor();
    await node('Gộp nhánh').waitFor();
    await shot(page, '01-designer-parallel');
    const panel = page.getByRole('complementary', { name: 'Thuộc tính' });
    await node('Duyệt song song').click();
    await panel.getByRole('textbox', { name: 'Tên nhánh song song 2' }).waitFor();
    const before = await canvas.locator('.react-flow__node').count();
    await page.getByRole('complementary', { name: 'Thành phần sơ đồ' }).getByRole('button', { name: /^Song song/ }).click();
    await page.waitForFunction(n => document.querySelectorAll('[aria-label="Sơ đồ quy trình"] .react-flow__node').length > n, before);
    await panel.getByRole('textbox', { name: 'Tên nhánh song song 1' }).waitFor();
    await panel.getByRole('textbox', { name: 'Tên nhánh song song 2' }).waitFor();
    step('thiết kế: nút Song song hiện 2 nhánh “Kỹ thuật”, “Tài chính” và nút Gộp nhánh; chèn Song song từ bảng nút có sẵn 2 nhánh (không lưu)');
    await ctx.close();

    // ------------------------------------------------------------------ R submits a real BOQ (API), M approves (API)
    const m3 = (await api(token, 'GET', '/api/materials/catalog')).uoms.find(u => u.uomCode.toUpperCase() === 'M3');
    const boqName = `BOQ song song ${run}`;
    const b = await api(R.token, 'POST', '/api/boqs', { boqName, boqType: 'CONTRACT', projectId: project.id, currencyCode: 'VND' });
    await api(R.token, 'POST', `/api/boqs/${b.id}/items`, { itemNo: '1', itemType: 'WORK', description: 'Bê tông móng', uomId: m3.id, quantity: 10, unitPrice: 1_500_000, sortOrder: 1 });
    const inst = (await api(R.token, 'POST', `/api/boqs/${b.id}/submit-review`, { note: 'Trình duyệt E2E' })).reviewInstanceId;
    let mt = await tasksOf(M, inst);
    assert(mt.length === 1, `M has the task (got ${mt.length})`);
    await api(M.token, 'POST', `/api/workflow/tasks/${mt[0].taskId}/act`, { action: 'APPROVE', comment: 'Đồng ý' });
    assert((await tasksOf(X, inst)).length === 1, 'X has the task after M');
    step('R trình BOQ thật → M duyệt → chờ X kiểm tra');

    // ------------------------------------------------------------------ X returns to the previous step (desktop UI)
    const xctx = await browser.newContext({ viewport: { width: 1366, height: 900 }, locale: 'vi-VN' });
    const xp = await xctx.newPage();
    watch(xp, 'checker');
    await login(xp, X.name, NEW_PASS);
    let dlg = await openTask(xp, boqName);
    await dlg.getByRole('button', { name: 'Trả về bước trước' }).click();
    const conf = xp.getByRole('dialog', { name: 'Trả về bước trước' });
    await conf.getByText('quay lại bước duyệt liền trước').waitFor();
    await conf.getByRole('button', { name: 'Trả về bước trước' }).click();
    await conf.getByText(/bắt buộc|Nhập lý do/i).first().waitFor(); // a reason is required
    await conf.getByRole('textbox').fill('Thiếu biên bản khảo sát, đề nghị quản lý xem lại');
    await conf.getByRole('button', { name: 'Trả về bước trước' }).click();
    await xp.getByText('Đã trả về bước trước.').waitFor();
    mt = await tasksOf(M, inst);
    assert(mt.length === 1, 'M has a new task after the return');
    assert((await tasksOf(X, inst)).length === 0, 'X has no pending task after returning');
    const detail = await api(R.token, 'GET', `/api/workflow/instances/${inst}`);
    assert(detail.history.some(h => h.action === 'RETURN_PREVIOUS' && /Thiếu biên bản/.test(h.comment ?? '')), 'history has RETURN_PREVIOUS with the reason');
    assert(detail.tasks.some(t => t.isSuperseded && t.status === 'APPROVED'), "M's first approval is kept as superseded");
    step('X: “Trả về bước trước” bắt buộc lý do → M có việc mới, lịch sử ghi RETURN_PREVIOUS, lượt duyệt cũ của M được giữ (đã trả về)');

    // ------------------------------------------------------------------ the timeline (R's view of the instance via the approvals dialog of M)
    const mctx = await browser.newContext({ viewport: { width: 1366, height: 900 }, locale: 'vi-VN' });
    const mp = await mctx.newPage();
    watch(mp, 'manager');
    await login(mp, M.name, NEW_PASS);
    dlg = await openTask(mp, boqName);
    await dlg.getByText(/Trả về bước trước \(bước \d+\)/).first().waitFor();
    await dlg.getByText('(lượt trước – đã trả về)').first().waitFor();
    await dlg.getByText('Thiếu biên bản khảo sát').first().waitFor();
    await shot(mp, '02-timeline-returned');
    await dlg.getByRole('button', { name: 'Phê duyệt', exact: true }).click();
    await mp.getByRole('dialog', { name: 'Phê duyệt' }).getByRole('button', { name: 'Phê duyệt', exact: true }).click();
    await mp.getByText('Đã phê duyệt.').waitFor();
    step('M: dòng thời gian hiện “Trả về bước trước” + lý do, lượt cũ mờ “(lượt trước – đã trả về)”; M duyệt lại trên giao diện');
    await mctx.close();

    // ------------------------------------------------------------------ X approves (API) → both branches at once
    const xt = await tasksOf(X, inst);
    assert(xt.length === 1, 'X has the task again');
    await api(X.token, 'POST', `/api/workflow/tasks/${xt[0].taskId}/act`, { action: 'APPROVE', comment: 'Đủ hồ sơ' });
    const k = await tasksOf(P1, inst), t = await tasksOf(P2, inst);
    assert(k.length === 1 && t.length === 1, `both branches active at once (P1 ${k.length}, P2 ${t.length})`);
    const across = await call(P2.token, 'POST', `/api/workflow/tasks/${t[0].taskId}/act`, { action: 'RETURN_PREVIOUS', comment: 'Thử trả về' });
    assert(across.status === 422 && across.json?.error?.code === 'RETURN_ACROSS_PARALLEL', `return from inside a branch refused (got ${across.status} ${across.json?.error?.code})`);
    step('X duyệt → P1 và P2 cùng có việc (song song); trả về từ trong nhánh bị từ chối RETURN_ACROSS_PARALLEL');

    // P1 approves in the UI; the document stays pending until P2 approves
    const kctx = await browser.newContext({ viewport: { width: 1366, height: 900 }, locale: 'vi-VN' });
    const kp = await kctx.newPage();
    watch(kp, 'branch');
    await login(kp, P1.name, NEW_PASS);
    dlg = await openTask(kp, boqName);
    await dlg.getByRole('button', { name: 'Phê duyệt', exact: true }).click();
    await kp.getByRole('dialog', { name: 'Phê duyệt' }).getByRole('button', { name: 'Phê duyệt', exact: true }).click();
    await kp.getByText('Đã phê duyệt.').waitFor();
    await kctx.close();
    assert((await api(R.token, 'GET', `/api/workflow/instances/${inst}`)).status === 'PENDING', 'still pending after one branch');
    await api(P2.token, 'POST', `/api/workflow/tasks/${t[0].taskId}/act`, { action: 'APPROVE', comment: 'OK' });
    const done = await api(R.token, 'GET', `/api/workflow/instances/${inst}`);
    assert(done.status === 'APPROVED', `approved after both branches (got ${done.status})`);
    step('P1 duyệt trên giao diện → vẫn chờ; P2 duyệt → BOQ đã duyệt (gộp nhánh)');
    await xctx.close();

    // ------------------------------------------------------------------ R (phone): Cá nhân → Thông báo
    const rctx = await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' });
    const rp = await rctx.newPage();
    watch(rp, 'requester');
    await login(rp, R.name, NEW_PASS);
    await rp.goto(`${BASE}/me?tab=notifications`);
    const email = rp.getByRole('checkbox', { name: /Gửi email khi có chứng từ chờ tôi duyệt/ });
    await email.waitFor();
    assert(!(await email.isChecked()), 'e-mail opt-in starts off');
    await email.click();
    await rp.getByText('Đã bật nhận email về phê duyệt.').waitFor();
    const pref = await api(R.token, 'GET', '/api/me/preferences/notify.channels');
    assert(pref.value?.emailApproval === true, 'preference stored');
    await rp.getByRole('heading', { name: 'Thông báo đẩy trên thiết bị này' }).waitFor();
    await rp.getByText(/Máy chủ chưa bật thông báo đẩy|không hỗ trợ thông báo đẩy|Trạng thái/).first().waitFor();
    await noOverflow(rp, 'Cá nhân → Thông báo');
    await shot(rp, '03-me-notifications-phone');
    await email.click();
    await rp.getByText('Đã tắt nhận email về phê duyệt.').waitFor();
    step('R (điện thoại): tab Thông báo – bật/tắt email phê duyệt (lưu vào tùy chọn), thẻ thông báo đẩy, không tràn ngang');
    await rctx.close();

    // ------------------------------------------------------------------ cleanup
    await api(token, 'POST', `/api/workflow/definitions/${def.id}/deactivate`);
    step('dọn dẹp: tắt quy trình E2E');
  } finally {
    await browser.close();
  }
  if (problems.length) { console.error(problems.join('\n')); process.exit(1); }
  console.log('ALL OK');
})().catch(e => { console.error(e); if (problems.length) console.error(problems.join('\n')); process.exit(1); });
