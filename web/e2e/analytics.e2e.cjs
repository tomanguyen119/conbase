/*
 * Phase-6 end-to-end flow against a running stack (API + web). The only stand-in is the LLM itself: a local OpenAI-compatible
 * server (loopback http is allowed for providers) that answers deterministically, so the gateway, tool loop, metering and
 * proposal flow run for real.
 *   BASE_URL=http://localhost:5173 TENANT=DEMO ADMIN_USER=admin ADMIN_PASS=... node e2e/analytics.e2e.cjs
 * Admin configures the AI provider + monthly budget (UI) → builds a report from the whitelisted catalogue (UI), views and exports it
 * → builds a dashboard with a KPI and a bar widget (UI) → asks the assistant (UI): it calls tools as the user and stores a
 * proposal; nothing is created until the admin confirms in a dialog → a DRAFT purchase request exists; a second confirm is refused.
 * Usage is logged. A VIEWER: sees reports but cannot create them, has no AI menu, is refused by the API (403) for chat/confirm,
 * and arbitrary SQL in a query field is rejected (400). Desktop + mobile screenshots; fails on console errors, 5xx or mobile overflow.
 */
const { chromium, devices } = require('playwright');
const http = require('http');
const fs = require('fs');
const path = require('path');

const BASE = process.env.BASE_URL || 'http://localhost:5173';
const TENANT = process.env.TENANT || 'DEMO';
const ADMIN = process.env.ADMIN_USER || 'admin';
const ADMIN_PASS = process.env.ADMIN_PASS || 'Admin@123456';
const OUT = process.env.SHOTS || path.join(__dirname, 'screenshots');
const LLM_PORT = Number(process.env.LLM_PORT || 5099);
const run = Date.now().toString().slice(-6);
const NEW_PASS = 'Phantich#E2E12345';
fs.mkdirSync(OUT, { recursive: true });

const problems = [];
function watch(page, tag, allow = []) {
  page.on('console', m => { if (m.type() === 'error' && !allow.some(a => m.text().includes(a))) problems.push(`[${tag}] console: ${m.text()}`); });
  page.on('pageerror', e => problems.push(`[${tag}] pageerror: ${e.message}`));
  page.on('response', r => { if (r.status() >= 500) problems.push(`[${tag}] ${r.status()} ${r.url()}`); });
}
// the sidebar's groups may be closed: open screens (and check what the menu offers) through its own search box
async function menu(page, name) {
  await page.getByRole('searchbox', { name: 'Tìm chức năng' }).fill(name);
  await page.getByRole('region', { name: 'Kết quả tìm chức năng' }).getByRole('link', { name, exact: true }).click();
}
async function menuCount(page, name) {
  const box = page.getByRole('searchbox', { name: 'Tìm chức năng' });
  await box.fill(name);
  await page.getByRole('region', { name: 'Kết quả tìm chức năng' }).waitFor();
  const n = await page.getByRole('region', { name: 'Kết quả tìm chức năng' }).getByRole('link', { name, exact: true }).count();
  await box.fill('');
  return n;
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
const loginApi = async (user, pass) => (await api('', 'POST', '/api/auth/login', { tenantCode: TENANT, userName: user, password: pass })).accessToken;
const confirm = async (page, name) => { await page.getByRole('dialog').getByRole('button', { name, exact: true }).click(); };

// ---- deterministic OpenAI-compatible model ---------------------------------------------------------------------------------
const llm = { projectId: 0, materialId: 0, requests: [], keys: new Set() };
const reply = (message, finish, usage = { prompt_tokens: 120, completion_tokens: 30 }) =>
  ({ id: 'cmpl', object: 'chat.completion', choices: [{ index: 0, message: { role: 'assistant', ...message }, finish_reason: finish }], usage });
const toolCall = (id, name, args) => reply({ content: null, tool_calls: [{ id, type: 'function', function: { name, arguments: JSON.stringify(args) } }] }, 'tool_calls');
const server = http.createServer((req, res) => {
  let body = '';
  req.on('data', c => { body += c; });
  req.on('end', () => {
    const json = JSON.parse(body || '{}');
    llm.requests.push(json); llm.keys.add(req.headers.authorization);
    const msgs = json.messages ?? [];
    const last = msgs[msgs.length - 1] ?? {};
    let out;
    if (!json.tools?.length) out = reply({ content: 'OK' }, 'stop', { prompt_tokens: 10, completion_tokens: 1 });
    else if (last.role === 'user') out = toolCall('call_rpt', 'run_report_query', { sourceCode: 'PROJECT', columns: [{ field: 'status' }, { field: '*', aggregate: 'COUNT' }] });
    else if (last.role === 'tool' && last.tool_call_id === 'call_rpt') out = toolCall('call_prop', 'propose_action', {
      actionType: 'CREATE_PURCHASE_REQUEST_DRAFT', title: `Đề nghị mua thép tầng 3 (E2E ${run})`, rationale: 'Tiến độ tầng 3 cần thép trong tuần tới.',
      payload: { projectId: llm.projectId, purpose: 'Thép sàn tầng 3', lines: [{ materialId: llm.materialId, quantity: 12, description: 'Thép D16' }] },
    });
    else if (last.role === 'tool' && last.tool_call_id === 'call_prop') out = reply({ content: 'Dữ liệu dự án đã được tổng hợp. Tôi đã tạo một đề xuất phiếu đề nghị mua thép – bạn cần bấm Xác nhận thì hệ thống mới tạo phiếu nháp.' }, 'stop');
    else out = reply({ content: 'Không rõ yêu cầu.' }, 'stop');
    res.writeHead(200, { 'Content-Type': 'application/json' });
    res.end(JSON.stringify(out));
  });
});

(async () => {
  await new Promise(r => server.listen(LLM_PORT, '127.0.0.1', r));
  const browser = await chromium.launch();
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, deviceScaleFactor: 1, locale: 'vi-VN' });
  const page = await ctx.newPage(); watch(page, 'admin');
  globalThis.__ctxs = [ctx];

  // ---- setup through the API (flows covered by earlier E2E) -------------------------------------------------------------------
  const token = await loginApi(ADMIN, ADMIN_PASS);
  const roles = await api(token, 'GET', '/api/admin/roles');
  const me = await api(token, 'GET', '/api/auth/me');
  const project = (await api(token, 'GET', '/api/projects?status=ACTIVE&pageSize=1')).items[0];
  const material = (await api(token, 'GET', '/api/materials?pageSize=1&status=ACTIVE')).items[0];
  assert(project && material, 'an active project and a material exist (seeded by earlier E2E)');
  llm.projectId = project.id; llm.materialId = material.id;
  const viewerName = `xem${run}`;
  const v = await api(token, 'POST', '/api/admin/users', { userName: viewerName, fullName: 'Người xem báo cáo E2E', email: `${viewerName}@example.vn`, phone: null, password: 'Temp#Pass12345', userType: 'INTERNAL', partnerId: null, departmentId: null, hrOnlineEmployeeRef: null, companyIds: me.companies.map(c => c.id) });
  await api(token, 'POST', `/api/admin/users/${v.id}/roles`, { roleId: roles.find(r => r.roleCode === 'VIEWER').id, scopeType: 'TENANT', companyId: null, branchId: null, departmentId: null, projectId: null, validFrom: null, validTo: null });
  const vt = await loginApi(viewerName, 'Temp#Pass12345');
  await api(vt, 'POST', '/api/auth/change-password', { currentPassword: 'Temp#Pass12345', newPassword: NEW_PASS });
  const viewerToken = await loginApi(viewerName, NEW_PASS);
  // Leave no other active provider from an earlier run in the way: the UI below activates the new one (one active per tenant).
  step(`setup: project ${project.projectCode}, material ${material.materialCode}, viewer ${viewerName}`);

  // ---- 1. AI configuration (UI) --------------------------------------------------------------------------------------------------
  // a dev database accumulates AI usage across runs: start from limits above what this month already used (the UI sets them again below)
  const month = new Date().toISOString().slice(0, 7);
  const used = (await api(token, 'GET', '/api/ai/admin/budgets')).find(b => b.periodMonth === month);
  const tokenLimit = (used?.usedTokens ?? 0) + 200000, costLimit = Math.ceil(Number(used?.usedCost ?? 0)) + 5;
  await api(token, 'PUT', `/api/ai/admin/budgets/${month}`, { tokenLimit, costLimit });
  await login(page, ADMIN, ADMIN_PASS);
  await page.getByRole('heading', { name: 'Bảng điều khiển' }).first().waitFor();
  await menu(page, 'Cấu hình AI');
  await page.getByRole('heading', { name: 'Cấu hình AI' }).waitFor();
  await page.getByRole('button', { name: 'Thêm nhà cung cấp' }).click();
  const pd = page.getByRole('dialog');
  await pd.getByLabel(/^Nhà cung cấp\*?$/).selectOption('COMPATIBLE');
  await pd.getByLabel('Tên hiển thị').fill(`Mô hình nội bộ E2E ${run}`);
  await pd.getByLabel('Mô hình mặc định').fill('local-e2e');
  await pd.getByLabel('Địa chỉ máy chủ').fill(`http://127.0.0.1:${LLM_PORT}/v1`);
  await pd.getByLabel('Khóa API').fill(`sk-e2e-secret-${run}-ABCD`);
  await pd.getByLabel('Đơn giá đầu vào (USD / 1 triệu token)').fill('3');
  await pd.getByLabel('Đơn giá đầu ra (USD / 1 triệu token)').fill('15');
  await pd.getByLabel('Dùng nhà cung cấp này (tắt các nhà cung cấp khác)').check();
  await pd.getByRole('button', { name: 'Lưu' }).click();
  await toastText(page, 'Đã lưu');
  const row = page.locator('li, tr').filter({ hasText: `Mô hình nội bộ E2E ${run}` }).first();
  await row.getByText(/••••ABCD/).waitFor();
  assert(!(await page.content()).includes(`sk-e2e-secret-${run}`), 'the API key is never sent back to the browser');
  await row.getByRole('button', { name: 'Kiểm tra' }).click();
  await toastText(page, 'Kết nối thành công');
  await page.getByLabel('Giới hạn token').fill(String(tokenLimit));
  await page.getByLabel('Giới hạn chi phí (USD)').fill(String(costLimit));
  await page.getByRole('button', { name: 'Lưu', exact: true }).last().click();
  await toastText(page, 'Đã lưu ngân sách');
  await shot(page, 'p6-01-ai-admin', true);
  step('admin configured a provider (key write-only, shown as ••••ABCD), tested it and set the monthly budget');

  // ---- 2. Report designer (UI) ---------------------------------------------------------------------------------------------------
  await menu(page, 'Báo cáo');
  await page.getByRole('button', { name: 'Tạo báo cáo' }).click();
  await page.getByLabel('Tên báo cáo').fill(`Dự án theo trạng thái E2E ${run}`);
  await page.getByLabel('Nguồn dữ liệu').selectOption('PROJECT');
  await page.getByLabel('Hiển thị').selectOption('BAR');
  await page.getByRole('img').first().waitFor({ timeout: 15000 });
  await shot(page, 'p6-02-report-designer', true);
  await page.getByRole('button', { name: 'Lưu báo cáo' }).click();
  await toastText(page, 'Đã lưu');
  await page.waitForURL(/\/reports\/\d+$/);
  const reportId = Number(new URL(page.url()).pathname.split('/reports/')[1]);
  await page.getByRole('img').first().waitFor();
  await page.getByRole('button', { name: 'Xem dạng bảng' }).first().click();
  await page.getByRole('cell', { name: 'ACTIVE' }).first().waitFor();
  const [dl] = await Promise.all([page.waitForEvent('download'), page.getByRole('button', { name: 'Excel' }).click()]);
  assert(/\.xlsx$/.test(dl.suggestedFilename()), `export is an xlsx (${dl.suggestedFilename()})`);
  await shot(page, 'p6-03-report-view', true);
  step(`report ${reportId} built from the whitelisted catalogue, shown as bar chart + table, exported to ${dl.suggestedFilename()}`);

  // ---- 3. Dashboard (UI) ---------------------------------------------------------------------------------------------------------
  await menu(page, 'Bảng điều khiển động');
  await page.getByRole('button', { name: 'Tạo bảng' }).click();
  await page.getByRole('dialog').getByLabel(/^Tên\*?$/).fill(`Điều hành E2E ${run}`);
  await page.getByRole('dialog').getByRole('button', { name: 'Lưu' }).click();
  await page.waitForURL(/\/dashboards\/\d+$/);
  const boardId = Number(new URL(page.url()).pathname.split('/dashboards/')[1]);
  for (const [title, type, width] of [['Tổng số dự án', 'KPI', '4'], ['Dự án theo trạng thái', 'BAR', '8']]) {
    await page.getByRole('button', { name: 'Thêm widget' }).first().click();
    const wd = page.getByRole('dialog');
    await wd.getByLabel('Tiêu đề').fill(title);
    await wd.getByLabel('Kiểu').selectOption(type);
    await wd.getByLabel('Rộng (cột)').selectOption(width);
    await wd.getByLabel('Nguồn dữ liệu').selectOption('PROJECT');
    if (type === 'KPI') {
      // KPI = a single number: keep only the row count.
      await wd.getByRole('button', { name: 'Xóa cột Trạng thái' }).click();
    }
    await (type === 'KPI' ? wd.getByText('Số dòng', { exact: true }).locator('visible=true') : wd.getByRole('img')).first().waitFor({ timeout: 15000 });
    await wd.getByRole('button', { name: 'Lưu widget' }).click();
    await page.getByRole('heading', { name: title }).waitFor();
  }
  await page.getByRole('img').first().waitFor();
  await shot(page, 'p6-04-dashboard', true);
  const board = await api(token, 'GET', `/api/dashboards/${boardId}`);
  assert(board.widgets.length === 2, 'dashboard has two widgets');
  step(`dashboard ${boardId} with KPI + bar widgets`);

  // ---- 4. Assistant proposes, the human confirms (UI) ---------------------------------------------------------------------------
  await menu(page, 'Trợ lý AI');
  await page.getByLabel('Câu hỏi cho trợ lý').fill('Tình hình dự án thế nào? Lập giúp phiếu đề nghị mua 12 tấn thép cho tầng 3.');
  await page.getByRole('button', { name: 'Gửi' }).click();
  const card = page.getByLabel(`Đề xuất: Đề nghị mua thép tầng 3 (E2E ${run})`).first();
  await card.waitFor({ timeout: 30000 });
  await card.getByText('Chưa có gì được thực hiện').waitFor();
  const before = await api(token, 'GET', '/api/ai/proposals?status=PROPOSED&pageSize=50');
  const proposal = before.items.find(p => p.title.includes(`E2E ${run}`));
  assert(proposal && proposal.status === 'PROPOSED' && proposal.targetId == null, 'proposal stored, nothing executed yet');
  const prsBefore = (await api(token, 'GET', `/api/purchase-requests?projectId=${project.id}&pageSize=200`)).total;
  // the model saw only tool output produced with the caller's rights, and the key went in the header only
  assert(llm.keys.has(`Bearer sk-e2e-secret-${run}-ABCD`), 'provider received the decrypted key in the Authorization header');
  assert(llm.requests.some(r => (r.messages ?? []).some(m => m.role === 'tool' && /ACTIVE/.test(m.content ?? ''))), 'report tool result reached the model');
  await shot(page, 'p6-05-assistant-proposal', true);
  await card.getByRole('button', { name: 'Xác nhận' }).click();
  await confirm(page, 'Xác nhận và tạo nháp');
  await toastText(page, 'Đã tạo chứng từ nháp');
  await card.getByText(/Đã tạo chứng từ nháp/).waitFor();
  const done = await api(token, 'GET', `/api/ai/proposals/${proposal.id}`);
  assert(done.status === 'EXECUTED' && done.targetId, 'proposal executed after confirmation');
  const pr = await api(token, 'GET', `/api/purchase-requests/${done.targetId}`);
  assert(pr.status === 'DRAFT', `the created purchase request is a DRAFT (got ${pr.status})`);
  assert((await api(token, 'GET', `/api/purchase-requests?projectId=${project.id}&pageSize=200`)).total === prsBefore + 1, 'exactly one PR created');
  const again = await call(token, 'POST', `/api/ai/proposals/${proposal.id}/confirm`);
  assert(again.status === 409, `second confirm refused (got ${again.status})`);
  await shot(page, 'p6-06-assistant-executed', true);
  step(`assistant proposed; admin confirmed → purchase request ${pr.prNo} created as DRAFT; second confirm → 409`);

  // ---- 5. Metering -----------------------------------------------------------------------------------------------------------------
  const today = new Date().toISOString().slice(0, 10);
  const usage = await api(token, 'GET', `/api/ai/admin/usage?from=${today.slice(0, 8)}01&to=${today}`);
  assert(usage.rows.length > 0 && usage.tokensIn > 0, 'usage is logged per call');
  step(`usage logged: ${usage.tokensIn} tokens in / ${usage.tokensOut} out`);

  // ---- 6. Viewer: least privilege, enforced by the API ---------------------------------------------------------------------------
  for (const [m, u, b, code] of [
    ['POST', '/api/ai/chat', { conversationId: null, agentType: 'GENERAL', message: 'Xin chào' }, 403],
    ['POST', `/api/ai/proposals/${proposal.id}/confirm`, null, 403],
    ['GET', '/api/ai/admin/providers', null, 403],
    ['POST', '/api/reports', { reportName: 'x', description: null, sourceCode: 'PROJECT', query: { columns: [{ field: 'status' }] }, visual: null, isShared: false, rowVersion: null }, 403],
  ]) {
    const r = await call(viewerToken, m, u, b);
    assert(r.status === code || (code === 403 && r.status === 404), `viewer ${m} ${u} → ${code} (got ${r.status})`);
  }
  for (const evil of ['status; DROP TABLE core.[User]--', 'ProjectName) FROM core.[User] --', '1=1']) {
    const r = await call(token, 'POST', '/api/analytics/query', { sourceCode: 'PROJECT', query: { columns: [{ field: evil }] } });
    assert(r.status === 400, `free-form field "${evil}" rejected (got ${r.status})`);
  }
  assert((await call(viewerToken, 'POST', '/api/analytics/query', { sourceCode: 'PROJECT', query: { columns: [{ field: 'status' }] } })).status === 403, 'viewer cannot run ad-hoc queries');
  const notCatalogued = await call(token, 'POST', '/api/analytics/query', { sourceCode: 'core.User', query: { columns: [{ field: '*', aggregate: 'COUNT' }] } });
  assert(notCatalogued.status === 400 || notCatalogued.status === 404, `non-catalogued source rejected (got ${notCatalogued.status})`);
  const vctx = await browser.newContext({ viewport: { width: 1280, height: 800 }, locale: 'vi-VN' });
  globalThis.__ctxs.push(vctx);
  const vp = await vctx.newPage(); watch(vp, 'viewer', ['403']);
  await login(vp, viewerName, NEW_PASS);
  await vp.getByRole('heading', { name: 'Bảng điều khiển' }).first().waitFor();
  assert(await menuCount(vp, 'Trợ lý AI') === 0, 'viewer has no AI menu');
  assert(await menuCount(vp, 'Báo cáo') > 0, 'viewer sees the reports menu');
  await vp.goto(`${BASE}/reports`);
  await vp.getByRole('heading', { name: 'Báo cáo' }).first().waitFor();
  assert(await vp.getByRole('button', { name: 'Tạo báo cáo' }).count() === 0, 'viewer cannot create reports');
  await vp.goto(`${BASE}/ai`);
  await vp.getByText(/không có quyền|chưa được cấp quyền/i).first().waitFor();
  await shot(vp, 'p6-07-viewer-ai-denied');
  step('viewer: reports read-only, no AI menu or page; API refuses chat/confirm/admin/report create/ad-hoc query; even for admin, SQL fragments and non-catalogued sources are rejected');

  // ---- 7. Mobile -----------------------------------------------------------------------------------------------------------------
  const mctx = await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' });
  globalThis.__ctxs.push(mctx);
  const m = await mctx.newPage(); watch(m, 'mobile');
  await login(m, ADMIN, ADMIN_PASS);
  await m.getByRole('heading', { name: 'Bảng điều khiển' }).locator('visible=true').first().waitFor();
  for (const [url, name, text] of [[`/dashboards/${boardId}`, 'p6-m1-dashboard', 'Tổng số dự án'], [`/reports/${reportId}`, 'p6-m2-report', `E2E ${run}`],
    [`/ai/${proposal.conversationId}`, 'p6-m3-assistant', 'Đã tạo chứng từ nháp'], ['/ai/proposals', 'p6-m4-proposals', `E2E ${run}`], ['/admin/ai', 'p6-m5-ai-admin', 'Ngân sách sử dụng']]) {
    await m.goto(BASE + url);
    if (url === '/ai/proposals') await m.getByLabel('Trạng thái').selectOption('EXECUTED');
    await m.getByText(text).locator('visible=true').first().waitFor();
    const overflow = (await m.evaluate(() => document.documentElement.scrollWidth)) - m.viewportSize().width;
    assert(overflow <= 1, `${url}: no horizontal overflow on mobile (got ${overflow}px)`);
    await shot(m, name);
  }
  step('mobile: dashboard, report, assistant, proposals and AI admin render without horizontal overflow');

  await browser.close();
  server.close();
  if (problems.length) { console.error('Problems:\n' + problems.join('\n')); process.exit(1); }
  console.log('PHASE-6 E2E PASSED');
})().catch(async e => { console.error(e); try { for (const c of globalThis.__ctxs ?? []) for (const pg of c.pages()) await pg.screenshot({ path: `${OUT}/p6-FAIL-${c.pages().indexOf(pg)}.png`, fullPage: true }); } catch { /* ignore */ } server.close(); process.exit(1); });
