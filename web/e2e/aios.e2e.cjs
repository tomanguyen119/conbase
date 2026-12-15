/*
 * Phase-8 end-to-end flow (AI OS) against a running stack (API + web). The only stand-in is the model: a local OpenAI-compatible server on
 * 127.0.0.1 that plays the four pilot agents deterministically, using only ids it was given (the Development settings allow-list 127.0.0.1 in Security:Outbound:AllowedHosts – production refuses internal addresses).
 *   BASE_URL=http://localhost:5173 TENANT=DEMO ADMIN_USER=admin ADMIN_PASS=... node e2e/aios.e2e.cjs
 * Admin, through the UI: installs the procurement pilot (agents in DRAFT, nothing runs) → activates the procurement agent on its page
 * (identity + least-privilege role visible) → activates the replenishment workflow. A "stock below minimum" event starts the workflow:
 * material agent → condition → finance agent → procurement agent proposes a DRAFT purchase request and the run WAITS. No document exists
 * until the admin confirms the agent's proposal in the approval queue; the run then finishes (notify step). Evaluation of the procurement
 * agent is run from its page and its metrics are shown. Kill switch: stops AI (events are suppressed), then AI is allowed again.
 * A VIEWER has no Command Center menu and is refused by the API (403). Desktop + mobile screenshots; fails on console errors, 5xx or
 * mobile overflow. Leaves the pilot workflow paused.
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
const NEW_PASS = 'AiOs#E2E12345';
fs.mkdirSync(OUT, { recursive: true });

const problems = [];
function watch(page, tag, allow = []) {
  page.on('console', m => {
    if (m.type() !== 'error' || allow.some(a => m.text().includes(a))) return;
    if (/status of 4\d\d/.test(m.text())) return; // checked precisely by the response handler below
    problems.push(`[${tag}] console: ${m.text()}`);
  });
  page.on('response', r => {
    if (r.status() >= 400 && r.status() < 500 && r.url().includes('/api/') && !allow.some(a => String(r.status()) === a))
      problems.push(`[${tag}] unexpected ${r.status()} ${r.request().method()} ${r.url()}`);
  });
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
const sleep = ms => new Promise(r => setTimeout(r, ms));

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
async function until(what, fn, timeoutMs = 120000) {
  const end = Date.now() + timeoutMs;
  for (;;) {
    const v = await fn();
    if (v) return v;
    if (Date.now() > end) throw new Error(`timeout waiting for ${what}`);
    await sleep(2000);
  }
}

// ---- deterministic OpenAI-compatible model playing the pilot agents -----------------------------------------------------------
const llm = { requests: 0, byTool: {} };
const reply = (message, finish) => ({ id: 'cmpl', object: 'chat.completion', choices: [{ index: 0, message: { role: 'assistant', ...message }, finish_reason: finish }],
  usage: { prompt_tokens: 400, completion_tokens: 60 } });
const toolCall = (name, args) => { llm.byTool[name] = (llm.byTool[name] ?? 0) + 1; return reply({ content: null, tool_calls: [{ id: `c${llm.requests}`, type: 'function', function: { name, arguments: JSON.stringify(args) } }] }, 'tool_calls'); };
const submit = (summary, data) => toolCall('ai_submit_result', { summary, data, confidence: 0.9 });
function find(node, key) {
  if (node == null || typeof node !== 'object') return undefined;
  if (!Array.isArray(node) && node[key] !== undefined && node[key] !== null) return node[key];
  for (const v of Object.values(node)) { const f = find(v, key); if (f !== undefined) return f; }
  return undefined;
}
function agentReply(json) {
  const msgs = json.messages ?? [];
  const names = (json.tools ?? []).map(t => t.function?.name);
  const user = msgs.find(m => m.role === 'user')?.content ?? '';
  const block = /```json\s*([\s\S]*?)```/.exec(user);
  const data = block ? JSON.parse(block[1]) : {};
  const called = msgs.filter(m => m.role === 'tool').length;
  if (names.includes('inv_list_shortages')) {
    if (!called) return toolCall('inv_list_shortages', { warehouseId: find(data, 'warehouseId') });
    const materialId = find(data, 'materialId');
    return submit('Vật tư dưới định mức cần bổ sung.', { projectId: find(data, 'projectId') ?? null, warehouseId: find(data, 'warehouseId'),
      items: materialId ? [{ materialId, quantity: find(data, 'reorderQuantity') || 100 }] : [] });
  }
  if (names.includes('fin_project_cost_summary')) {
    if (!called) return toolCall('fin_project_cost_summary', { projectId: find(data, 'projectId') });
    return submit('Ngân sách dự án còn đủ cho lần mua này.', { projectId: find(data, 'projectId'), withinBudget: true });
  }
  if (names.includes('pur_create_request_draft')) {
    const items = find(data, 'items') ?? [];
    if (!called) return toolCall('pur_create_request_draft', { projectId: find(data, 'projectId'), purpose: `Bổ sung vật tư dưới định mức (E2E ${run})`,
      lines: items.map(i => ({ materialId: i.materialId, quantity: i.quantity })) });
    return submit('Đã lập đề xuất đề nghị mua NHÁP, chờ người xác nhận.', { projectId: find(data, 'projectId') });
  }
  if (names.includes('pur_get_request')) {
    if (!called) return toolCall('pur_get_request', { purchaseRequestId: find(data, 'purchaseRequestId') });
    return submit('Không có phát hiện về giá.', { purchaseRequestId: find(data, 'purchaseRequestId'), findings: [], notified: false });
  }
  return reply({ content: 'OK' }, 'stop');
}
const server = http.createServer((req, res) => {
  let body = '';
  req.on('data', c => { body += c; });
  req.on('end', () => {
    llm.requests++;
    const json = JSON.parse(body || '{}');
    const out = json.tools?.length ? agentReply(json) : reply({ content: 'OK' }, 'stop');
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
  const me = await api(token, 'GET', '/api/auth/me');
  const roles = await api(token, 'GET', '/api/admin/roles');
  await api(token, 'POST', '/api/ai/admin/providers', { providerCode: 'COMPATIBLE', displayName: `Mô hình agent E2E ${run}`, baseUrl: `http://127.0.0.1:${LLM_PORT}/v1`,
    apiKey: `sk-aios-${run}`, defaultModel: 'local-agent', isActive: true, inputCostPerMTok: 3, outputCostPerMTok: 15 });
  const d = new Date(); const period = `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}`;
  await api(token, 'PUT', `/api/ai/admin/budgets/${period}`, { tokenLimit: 5_000_000, costLimit: 50 });
  await call(token, 'PUT', '/api/ai/os/kill-switch', { enabled: false, reason: null });
  const project = (await api(token, 'GET', '/api/projects?status=ACTIVE&pageSize=1')).items[0];
  const material = (await api(token, 'GET', '/api/materials?pageSize=1&status=ACTIVE')).items[0];
  assert(project && material, 'an active project and a material exist (seeded by earlier E2E)');
  const wh = await api(token, 'POST', '/api/warehouses', { warehouseName: `Kho AI ${run}`, warehouseType: 'SITE', projectId: project.id });
  await api(token, 'PUT', `/api/warehouses/${wh.id}/min-levels`, { materialId: material.id, minQuantity: 50, reorderQuantity: 120 });
  step(`setup: provider → stand-in model, project ${project.projectCode}, material ${material.materialCode}, warehouse ${wh.warehouseCode} (min 50)`);

  // ---- 1. Command Center + pilot install (UI) ------------------------------------------------------------------------------------
  await login(page, ADMIN, ADMIN_PASS);
  await page.getByRole('heading', { name: 'Bảng điều khiển' }).first().waitFor();
  await menu(page, 'Điều hành AI');
  await page.getByRole('heading', { name: 'Trung tâm điều hành AI' }).waitFor();
  await page.getByText('AI đang hoạt động').waitFor();
  const existing = (await api(token, 'GET', '/api/ai/os/agents?pageSize=100')).items;
  if (!existing.some(a => a.agentCode === 'PROCUREMENT_AGENT')) {
    await page.getByRole('button', { name: 'Cài pilot mua hàng' }).click();
    await confirm(page, 'Cài đặt');
    await toastText(page, 'Đã cài 4 agent');
  } else {
    const again = await call(token, 'POST', '/api/ai/os/templates/procurement-pilot');
    assert(again.status === 409 && again.json.error.code === 'PILOT_INSTALLED', 'installing the pilot twice is refused');
  }
  const agents = (await api(token, 'GET', '/api/ai/os/agents?pageSize=100')).items.filter(a => a.agentCode.endsWith('_AGENT') && ['MATERIAL_AGENT', 'FINANCE_AGENT', 'PROCUREMENT_AGENT', 'SUPPLIER_AGENT'].includes(a.agentCode));
  assert(agents.length === 4, 'four pilot agents exist');
  const procurement = agents.find(a => a.agentCode === 'PROCUREMENT_AGENT');
  for (const a of agents) await api(token, 'POST', `/api/ai/os/agents/${a.id}/pause`, { reason: 'E2E chuẩn bị' }).catch(() => {}); // a known starting point
  await page.getByText('AI đang hoạt động').waitFor();
  await page.reload();
  const row = page.getByRole('row').filter({ hasText: 'PROCUREMENT_AGENT' }).first();
  await row.waitFor();
  await shot(page, 'p8-01-command-center', true);
  step('Command Center shows the kill switch, KPIs and the four pilot agents (installed in DRAFT, nothing running)');

  // ---- 2. Agent page: identity, least privilege, activation (UI) ----------------------------------------------------------------
  await row.click();
  await page.getByRole('heading', { name: 'Agent mua hàng' }).waitFor();
  await page.getByText('Danh tính của agent').waitFor();
  await page.getByText(/AI – Agent mua hàng/).first().waitFor();
  await page.getByText('pur.create_request_draft', { exact: true }).first().waitFor();
  await page.getByRole('button', { name: 'Kích hoạt' }).click();
  await confirm(page, 'Kích hoạt');
  await toastText(page, 'Đã cập nhật agent');
  await page.getByText('Đang chạy').first().waitFor();
  for (const a of agents.filter(x => x.id !== procurement.id)) await api(token, 'POST', `/api/ai/os/agents/${a.id}/activate`);
  await page.getByRole('button', { name: 'Mức thực thi' }).click();
  const levelDialog = page.getByRole('dialog');
  const gate = (await api(token, 'GET', `/api/ai/os/agents/${procurement.id}`)).autonomyGateOpen;
  assert(await levelDialog.getByRole('radio', { name: /Tự thực hiện/ }).isDisabled() === !gate,
    `EXECUTE is offered only when the latest evaluation of the current version passed (gate ${gate ? 'open' : 'closed'})`);
  await levelDialog.getByRole('button', { name: 'Hủy' }).click();
  await shot(page, 'p8-02-agent', true);
  step(`procurement agent: SYSTEM identity with role AI_AGENT_PROCUREMENT only, activated by a person; EXECUTE ${gate ? 'offered (evaluation passed)' : 'locked behind the evaluation gate'}`);

  // ---- 3. Workflow activation (UI) and an event-driven run ------------------------------------------------------------------------
  // (navigate only once the page is idle: a reload during the page's own token refresh would end the tab session – rotation is single-use)
  const workflows = await api(token, 'GET', '/api/ai/os/workflows');
  const wf = workflows.find(w => w.workflowCode === 'PROC_REPLENISH');
  if (wf.status === 'ACTIVE') await api(token, 'PUT', `/api/ai/os/workflows/${wf.id}/status`, { status: 'PAUSED' });
  await menu(page, 'Điều hành AI');
  await page.getByRole('heading', { name: 'Trung tâm điều hành AI' }).waitFor();
  await page.getByRole('tab', { name: 'Quy trình' }).click();
  await page.getByText('Bổ sung vật tư dưới định mức').first().waitFor();
  const wfCard = page.locator('div').filter({ has: page.getByText('PROC_REPLENISH', { exact: false }) }).filter({ has: page.getByRole('button') }).last();
  await wfCard.getByRole('button', { name: 'Kích hoạt' }).click();
  await toastText(page, 'Đã cập nhật quy trình');
  await shot(page, 'p8-03-workflow', true);

  for (const r of (await api(token, 'GET', `/api/ai/os/runs?workflowId=${wf.id}&pageSize=100`)).items.filter(x => ['QUEUED', 'RUNNING', 'WAITING_APPROVAL'].includes(x.status)))
    await api(token, 'POST', `/api/ai/os/runs/${r.id}/cancel`, { reason: 'Dọn lượt chạy của lần E2E trước' }); // only this run's event counts below
  const prsBefore = (await api(token, 'GET', `/api/purchase-requests?projectId=${project.id}&pageSize=200`)).total;
  const evt = await api(token, 'POST', '/api/ai/os/events/simulate', { eventType: 'Inventory.BelowMinimum', entityType: 'inv.MinStockLevel', entityId: null, projectId: project.id,
    payload: { warehouseId: wh.id, warehouseCode: wh.warehouseCode, projectId: project.id, materialId: material.id, materialCode: material.materialCode, quantity: 0, minQuantity: 50, reorderQuantity: 120 } });
  const waiting = await until('the workflow run to wait for approval', async () => {
    const mine = [];
    for (const x of (await api(token, 'GET', `/api/ai/os/runs?workflowId=${wf.id}&pageSize=20`)).items.filter(x => x.status !== 'CANCELLED'))
      if ((await api(token, 'GET', `/api/ai/os/runs/${x.id}`)).eventId === evt.id) mine.push(x);
    if (mine.some(x => ['FAILED', 'ESCALATED', 'TIMED_OUT'].includes(x.status))) throw new Error(`run failed: ${JSON.stringify(mine)}`);
    return mine.find(x => x.status === 'WAITING_APPROVAL');
  });
  const prsWaiting = (await api(token, 'GET', `/api/purchase-requests?projectId=${project.id}&pageSize=200`)).total;
  assert(prsWaiting === prsBefore, 'no purchase request exists while the agent proposal waits for a person');
  step(`event Inventory.BelowMinimum → workflow run #${waiting.id}: material → condition → finance → procurement proposal, now WAITING for a person`);

  await page.goto(`${BASE}/ai/os?tab=runs`);
  await page.getByRole('row').filter({ hasText: `#${waiting.id}` }).first().click();
  await page.getByText('Lượt chạy đang chờ người duyệt.').waitFor();
  for (const k of ['shortage', 'has_items', 'budget', 'draft']) await page.getByText(new RegExp(`\\d\\. ${k}$`)).first().waitFor();
  await page.getByText('pur.create_request_draft').first().waitFor();
  await shot(page, 'p8-04-run-waiting', true);

  // ---- 4. The person decides (UI) -----------------------------------------------------------------------------------------------
  const proposal = await until('the agent proposal', async () => (await api(token, 'GET', '/api/ai/proposals?status=PROPOSED&pageSize=100')).items.find(p => p.runId === waiting.id));
  assert(proposal.agentCode === 'PROCUREMENT_AGENT' && proposal.toolCode === 'pur.create_request_draft' && proposal.canConfirm, 'agent proposal is confirmable by the admin');
  await menu(page, 'Đề xuất AI');
  await page.getByRole('row').filter({ hasText: proposal.title }).first().click();
  const card = page.getByLabel(`Đề xuất: ${proposal.title}`).first();
  await card.getByText('Đề xuất của agent PROCUREMENT_AGENT', { exact: false }).waitFor();
  await card.getByText('Chưa có gì được thực hiện', { exact: false }).waitFor();
  await shot(page, 'p8-05-proposal', true);
  await card.getByRole('button', { name: 'Xác nhận' }).click();
  await confirm(page, 'Xác nhận và tạo nháp');
  await toastText(page, 'Đã tạo chứng từ nháp');
  const executed = await api(token, 'GET', `/api/ai/proposals/${proposal.id}`);
  assert(executed.status === 'EXECUTED' && executed.targetEntity === 'pur.PurchaseRequest' && executed.targetId, 'confirmed proposal created the draft');
  const pr = await api(token, 'GET', `/api/purchase-requests/${executed.targetId}`);
  assert(pr.status === 'DRAFT', 'the AI-made purchase request is a DRAFT (approval still goes through the workflow)');
  assert(pr.requestedBy === me.userId, 'the draft belongs to the person who confirmed, not to the agent');
  const done = await until('the run to finish', async () => { const r = await api(token, 'GET', `/api/ai/os/runs/${waiting.id}`); return ['SUCCEEDED', 'FAILED', 'ESCALATED'].includes(r.run.status) && r; });
  assert(done.run.status === 'SUCCEEDED' && done.run.humanIntervention, 'the run resumed after approval and completed (notify step)');
  assert(done.steps.some(s => s.stepKey === 'notify' && s.status === 'SUCCEEDED'), 'purchasing was notified');
  step(`admin confirmed the agent proposal → DRAFT ${pr.prNo} under the admin's name; run #${waiting.id} completed; cost ${done.run.cost} USD, ${done.run.tokensIn + done.run.tokensOut} tokens`);

  // ---- 5. Evaluation (UI) -------------------------------------------------------------------------------------------------------
  const suites = await api(token, 'GET', `/api/ai/os/eval/suites?agentId=${procurement.id}`);
  assert(suites.length >= 1 && suites[0].cases.length >= 1, 'the pilot built evaluation cases from real records');
  const lastBefore = suites[0].runs[0]?.id ?? 0;
  await page.goto(`${BASE}/ai/os/agents/${procurement.id}`);
  await page.getByRole('button', { name: 'Chạy đánh giá' }).first().click();
  await toastText(page, 'Đã đưa bộ đánh giá vào hàng đợi');
  const evalRun = await until('the evaluation to finish', async () => {
    const r = (await api(token, 'GET', `/api/ai/os/eval/suites?agentId=${procurement.id}`))[0].runs[0];
    return r && r.id !== lastBefore && r.status !== 'RUNNING' && r;
  }, 180000);
  assert(evalRun.status === 'COMPLETED' && evalRun.passed >= 1 && evalRun.hallucinationRate === 0, `evaluation measured (passed ${evalRun.passed}/${evalRun.cases})`);
  await page.reload();
  await page.getByText(new RegExp(`${evalRun.passed}/${evalRun.cases} ca đạt`)).first().waitFor();
  await page.getByText('Độ chính xác').first().waitFor();
  await shot(page, 'p8-06-evaluation', true);
  const lvl = (await api(token, 'GET', `/api/ai/os/agents/${procurement.id}`)).executionLevel;
  assert(lvl === 'PROPOSE', 'passing an evaluation never raises autonomy by itself');
  step(`evaluation: ${evalRun.passed}/${evalRun.cases} cases, accuracy ${evalRun.accuracy}, tool success ${evalRun.toolSuccessRate}, hallucination ${evalRun.hallucinationRate}, cost ${evalRun.totalCost} USD – level stays PROPOSE`);

  // ---- 6. Kill switch (UI) ------------------------------------------------------------------------------------------------------
  await page.goto(`${BASE}/ai/os`);
  await page.getByRole('button', { name: 'Dừng khẩn cấp' }).click();
  const ks = page.getByRole('dialog');
  await ks.getByRole('textbox').fill(`Kiểm thử dừng khẩn cấp ${run}`);
  await confirm(page, 'Dừng ngay');
  await toastText(page, 'Đã dừng khẩn cấp AI');
  await page.getByText('AI đang bị DỪNG KHẨN CẤP').waitFor();
  await shot(page, 'p8-07-kill-switch');
  const blocked = await call(token, 'POST', '/api/ai/os/runs', { agentId: procurement.id, instruction: 'thử' });
  assert(blocked.status === 422 && blocked.json.error.code === 'AI_KILL_SWITCH', 'no run can start while stopped');
  const suppressed = await api(token, 'POST', '/api/ai/os/events/simulate', { eventType: 'Inventory.BelowMinimum', entityType: 'inv.MinStockLevel', entityId: null, projectId: project.id,
    payload: { warehouseId: wh.id, projectId: project.id, materialId: material.id, reorderQuantity: 120 } });
  await until('the event to be suppressed', async () => (await api(token, 'GET', '/api/ai/os/events?pageSize=50')).items.find(e => e.id === suppressed.id && e.status === 'SUPPRESSED'), 60000);
  await page.getByRole('button', { name: 'Cho phép AI hoạt động lại' }).click();
  await confirm(page, 'Bật lại');
  await toastText(page, 'AI đã hoạt động lại');
  await page.getByText('AI đang hoạt động').waitFor();
  step('kill switch: AI stopped with a reason (runs refused, events suppressed), then allowed again');

  // ---- 7. Viewer: no Command Center, API refuses -------------------------------------------------------------------------------
  const viewerName = `xemai${run}`;
  const v = await api(token, 'POST', '/api/admin/users', { userName: viewerName, fullName: 'Người xem AI E2E', email: `${viewerName}@example.vn`, phone: null, password: 'Temp#Pass12345', userType: 'INTERNAL', partnerId: null, departmentId: null, hrOnlineEmployeeRef: null, companyIds: me.companies.map(c => c.id) });
  await api(token, 'POST', `/api/admin/users/${v.id}/roles`, { roleId: roles.find(r => r.roleCode === 'VIEWER').id, scopeType: 'TENANT', companyId: null, branchId: null, departmentId: null, projectId: null, validFrom: null, validTo: null });
  const vt = await loginApi(viewerName, 'Temp#Pass12345');
  await api(vt, 'POST', '/api/auth/change-password', { currentPassword: 'Temp#Pass12345', newPassword: NEW_PASS });
  const viewerToken = await loginApi(viewerName, NEW_PASS);
  for (const [method, url, body] of [['GET', '/api/ai/os/overview'], ['PUT', '/api/ai/os/kill-switch', { enabled: true, reason: 'x' }], ['POST', '/api/ai/os/templates/procurement-pilot'],
    ['POST', `/api/ai/os/agents/${procurement.id}/activate`], ['PUT', `/api/ai/os/agents/${procurement.id}/level`, { level: 'EXECUTE', reason: 'x' }], ['POST', `/api/ai/proposals/${proposal.id}/confirm`]]) {
    const r = await call(viewerToken, method, url, body);
    assert(r.status === 403 || r.status === 404, `${method} ${url} refused for a viewer (got ${r.status})`);
  }
  const vctx = await browser.newContext({ viewport: { width: 1280, height: 800 }, locale: 'vi-VN' });
  globalThis.__ctxs.push(vctx);
  const vp = await vctx.newPage(); watch(vp, 'viewer', ['403']);
  await login(vp, viewerName, NEW_PASS);
  await vp.getByRole('heading', { name: 'Bảng điều khiển' }).first().waitFor();
  assert(await menuCount(vp, 'Điều hành AI') === 0, 'viewer has no Command Center menu');
  step('viewer: no Command Center menu; API refuses overview, kill switch, pilot install, activation, level change and confirming agent proposals');

  // ---- 8. Mobile ---------------------------------------------------------------------------------------------------------------
  const mctx = await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' });
  globalThis.__ctxs.push(mctx);
  const m = await mctx.newPage(); watch(m, 'mobile');
  await login(m, ADMIN, ADMIN_PASS);
  await m.getByRole('heading', { name: 'Bảng điều khiển' }).locator('visible=true').first().waitFor();
  for (const [url, name, text] of [['/ai/os', 'p8-m1-command-center', 'AI đang hoạt động'], [`/ai/os/runs/${waiting.id}`, 'p8-m2-run', 'shortage'],
    [`/ai/os/agents/${procurement.id}`, 'p8-m3-agent', 'Danh tính của agent'], ['/ai/os?tab=workflows', 'p8-m4-workflows', 'Bổ sung vật tư dưới định mức']]) {
    await m.goto(BASE + url);
    await m.getByText(text).locator('visible=true').first().waitFor();
    const overflow = (await m.evaluate(() => document.documentElement.scrollWidth)) - m.viewportSize().width;
    assert(overflow <= 1, `${url}: no horizontal overflow on mobile (got ${overflow}px)`);
    await shot(m, name);
  }
  step('mobile: Command Center, run, agent and workflows render without horizontal overflow');

  // leave the pilot paused so it does not react to later events
  await api(token, 'PUT', `/api/ai/os/workflows/${wf.id}/status`, { status: 'PAUSED' });
  await browser.close();
  server.close();
  console.log(`model stand-in: ${llm.requests} requests, tools ${JSON.stringify(llm.byTool)}`);
  assert(llm.byTool.inv_list_shortages === 1 && llm.byTool.fin_project_cost_summary === 1, 'exactly one workflow run reached the model (idempotent dispatch, suppressed event never ran)');
  if (problems.length) { console.error('Problems:\n' + problems.join('\n')); process.exit(1); }
  console.log('PHASE-8 E2E PASSED');
})().catch(async e => { console.error(e); try { for (const c of globalThis.__ctxs ?? []) for (const pg of c.pages()) await pg.screenshot({ path: `${OUT}/p8-FAIL-${c.pages().indexOf(pg)}.png`, fullPage: true }); } catch { /* ignore */ } server.close(); process.exit(1); });
