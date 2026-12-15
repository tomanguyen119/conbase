/*
 * Report Studio phase 4 (AI generator) end-to-end against a running stack (API + web). The AI provider is a local deterministic OpenAI-compatible
 * server on 127.0.0.1:LLM_PORT (default 5099; loopback http is allowed for providers): only the model is simulated – the gateway, the budget, the
 * server-side validation and repair round, the preview with the user's rights and the save run for real. No sample data: the run creates an active
 * project with an approved budget of 100M on a cost code and approved POs of 120M (coded) + 1.5M (no cost code) through the business APIs.
 *   BASE_URL=http://localhost:5173 TENANT=DEMO ADMIN_USER=admin ADMIN_PASS=... node e2e/studio-ai.e2e.cjs
 * Admin: asks for a report in Vietnamese → sees the warnings (a term with no data, a medium-confidence reading), how each term was read and the
 * source of every measure → applies it (preview 121 500 000 / 100 000 000) → refines it ("thêm bảng theo dự án") → saves it. Project manager:
 * asks for a dashboard with payables – the model never sees payables, its first answer using them is refused by the server, the repaired answer is
 * applied and saved; the PM's numbers come from their own rights. Site engineer: no generator (UI gate + API 403). Phone: the dialog fits.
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
const NEW_PASS = 'Studio#P4-2026';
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
const http = require('http');
const LLM_PORT = Number(process.env.LLM_PORT || 5099);

// ---- deterministic OpenAI-compatible model: answers only through propose_definition ----------------------------------------------
const llm = { projectCode: '', requests: [] };
const reply = (message, finish) => ({ id: 'cmpl', object: 'chat.completion', choices: [{ index: 0, message: { role: 'assistant', ...message }, finish_reason: finish }],
  usage: { prompt_tokens: 900, completion_tokens: 200 } });
const propose = (id, args) => reply({ content: null, tool_calls: [{ id, type: 'function', function: { name: 'propose_definition', arguments: JSON.stringify(args) } }] }, 'tool_calls');
const reportDef = withTable => ({
  parameters: [{ code: 'DU_AN', label: 'Dự án', dimension: 'PROJECT', op: 'IN', defaultValues: [llm.projectCode] }],
  sections: [
    { id: 'kpi', type: 'KPI', title: 'Tổng quan chi phí', measures: ['COST_COMMITTED', 'BUDGET_APPROVED'] },
    { id: 'chart', type: 'CHART', title: 'Cam kết theo mã chi phí', chart: 'BAR', measures: ['COST_COMMITTED'], dimensions: [{ dimension: 'COST_CODE' }] },
    ...(withTable ? [{ id: 'tbl', type: 'TABLE', title: 'Theo dự án', measures: ['COST_COMMITTED', 'BUDGET_APPROVED'], dimensions: [{ dimension: 'PROJECT' }] }] : []),
  ],
});
const server = http.createServer((req, res) => {
  let body = '';
  req.on('data', c => { body += c; });
  req.on('end', () => {
    const json = JSON.parse(body || '{}');
    llm.requests.push(json);
    const msgs = json.messages ?? [];
    const system = msgs.find(m => m.role === 'system')?.content ?? '';
    const user = msgs.filter(m => m.role === 'user').map(m => m.content).join('\n');
    const last = msgs[msgs.length - 1] ?? {};
    let out;
    if (!(json.tools ?? []).some(t => t.function?.name === 'propose_definition')) out = reply({ content: 'OK' }, 'stop');
    else if (system.includes('dựng báo cáo')) out = propose('r1', {
      title: `Chi phí cam kết so với ngân sách ${run}`, definition: reportDef(user.includes('Cấu hình hiện tại')),
      mappings: [
        { term: 'chi phí cam kết', code: 'COST_COMMITTED', kind: 'MEASURE', confidence: 'HIGH' },
        { term: 'ngân sách', code: 'BUDGET_APPROVED', kind: 'MEASURE', confidence: 'MEDIUM' },
        { term: 'mã chi phí', code: 'COST_CODE', kind: 'DIMENSION', confidence: 'HIGH' },
        ...(user.includes('Cấu hình hiện tại') ? [{ term: 'bảng theo dự án', code: 'PROJECT', kind: 'DIMENSION', confidence: 'HIGH' }] : []),
      ],
      unmapped: user.includes('lợi nhuận gộp') ? ['lợi nhuận gộp'] : [],
      explanation: 'Báo cáo gồm thẻ KPI, biểu đồ cột theo mã chi phí và tham số dự án.',
    });
    else if (last.role !== 'tool') out = propose('d1', {    // first dashboard answer uses payables (refused for the PM by the server)
      title: 'Chi phí và công nợ', definition: { widgets: [{ id: 'pay', type: 'KPI', title: 'Công nợ', measures: ['PAYABLE_OPEN'] }] },
      mappings: [{ term: 'công nợ', code: 'PAYABLE_OPEN', kind: 'MEASURE', confidence: 'HIGH' }], unmapped: [],
    });
    else out = propose('d2', {
      title: `Chi phí dự án ${run}`,
      definition: {
        filters: [{ code: 'DU_AN', label: 'Dự án', dimension: 'PROJECT', op: 'IN', defaultValues: [llm.projectCode] }],
        widgets: [
          { id: 'kpi', type: 'KPI', title: 'Chi phí cam kết', measures: ['COST_COMMITTED'], span: 12 },
          { id: 'bar', type: 'BAR', title: 'Cam kết theo dự án', measures: ['COST_COMMITTED'], dimensions: [{ dimension: 'PROJECT' }], drillPath: [{ dimension: 'COST_CODE' }], span: 12 },
        ],
      },
      mappings: [{ term: 'chi phí cam kết', code: 'COST_COMMITTED', kind: 'MEASURE', confidence: 'HIGH' }, { term: 'theo dự án', code: 'PROJECT', kind: 'DIMENSION', confidence: 'HIGH' }],
      unmapped: ['công nợ'], explanation: 'Thẻ KPI chi phí cam kết và biểu đồ cột theo dự án, đi sâu theo mã chi phí.',
    });
    res.writeHead(200, { 'Content-Type': 'application/json' });
    res.end(JSON.stringify(out));
  });
});

(async () => {
  await new Promise(r => server.listen(LLM_PORT, '127.0.0.1', r));
  const browser = await chromium.launch();
  // ---- setup through the business APIs (flows covered by earlier E2E) ---------------------------------------------------------------
  const token = await loginApi(ADMIN, ADMIN_PASS);
  const me = await api(token, 'GET', '/api/auth/me');
  const roles = await api(token, 'GET', '/api/admin/roles');
  const companies = me.companies.map(c => c.id);
  const dir = await user(token, `gdai${run}`, 'Giám đốc Studio E2E', 'DIRECTOR', null, roles, companies);
  const investor = await api(token, 'POST', '/api/partners', { partnerName: `CĐT Studio E2E ${run}`, partnerType: 'ORGANIZATION', isInvestor: true, isCustomer: true, status: 'ACTIVE', email: `cdtai${run}@example.vn` });
  let project = await api(token, 'POST', '/api/projects', { projectName: `Nhà xưởng Studio E2E ${run}`, investorPartnerId: investor.id, contractValue: 3e9, budgetAmount: 2e9, currencyCode: 'VND', startDate: '2026-12-01', plannedEndDate: '2027-12-31', projectManagerUserId: me.userId });
  await approve(dir, await api(token, 'POST', `/api/projects/${project.id}/submit-activation`));
  project = await api(token, 'GET', `/api/projects/${project.id}`);
  const cc = await api(token, 'POST', '/api/boqs/cost-codes', { costCode: `SA${run}`, costName: `Kết cấu thép ${run}`, costElement: 'MATERIAL' });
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
  const cat = await api(token, 'POST', '/api/materials/categories', { categoryCode: `SA${run}`, categoryName: `Thép Studio ${run}`, sortOrder: 1 });
  let mat = await api(token, 'POST', '/api/materials', { materialName: `Thép hình Studio ${run}`, categoryId: cat.id, baseUomId: kg.id, specification: 'SS400' });
  mat = await api(token, 'POST', `/api/materials/${mat.id}/status`, { status: 'ACTIVE' });
  for (const line of [{ quantity: 8_000, costCodeId: cc.id }, { quantity: 100, costCodeId: null }]) {
    let po = await api(token, 'POST', '/api/purchase-orders', { projectId: project.id, supplierPartnerId: supplierId, currencyCode: 'VND', lines: [{ materialId: mat.id, unitPrice: 15_000, vatRate: 10, ...line }] });
    po = await api(token, 'POST', `/api/purchase-orders/${po.id}/submit`);
    await approve(dir, po.workflowInstanceId);
  }
  const pmName = `pmai${run}`, engName = `ksai${run}`;
  const pm = await user(token, pmName, 'Giám đốc dự án Studio', 'PROJECT_MANAGER', project.id, roles, companies);
  const eng = await user(token, engName, 'Kỹ sư Studio', 'SITE_ENGINEER', project.id, roles, companies);
  step(`setup: ${project.projectCode} – budget 100M on ${cc.costCode}, POs 120M (coded) + 1.5M (no cost code), PM and engineer on the project`);

  // ---- AI provider + budget (configuration covered by analytics.e2e) ----------------------------------------------------------
  llm.projectCode = project.projectCode;
  // a new active provider deactivates the previous one (one active per tenant)
  await api(token, 'POST', '/api/ai/admin/providers', { providerCode: 'COMPATIBLE', displayName: `Mô hình Studio E2E ${run}`, baseUrl: `http://127.0.0.1:${LLM_PORT}/v1`,
    apiKey: `sk-e2e-studio-${run}`, defaultModel: 'local-e2e', isActive: true, inputCostPerMTok: 1, outputCostPerMTok: 2 });
  const period = new Date(Date.now() + 7 * 3600e3).toISOString().slice(0, 7);
  await api(token, 'PUT', `/api/ai/admin/budgets/${period}`, { tokenLimit: 50_000_000, costLimit: 10_000 });
  step('AI provider (local deterministic model) and monthly budget configured');

  // ---- 1. Admin: report from a request -------------------------------------------------------------------------------------------
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 950 }, locale: 'vi-VN' });
  const page = await ctx.newPage();
  watch(page, 'admin');
  await login(page, ADMIN, ADMIN_PASS);
  await page.goto(`${BASE}/studio/reports`);
  await page.getByRole('button', { name: 'Tạo bằng AI' }).click();
  await page.getByRole('heading', { name: 'Báo cáo mới' }).waitFor();
  let dlg = page.getByRole('dialog');
  await dlg.getByRole('heading', { name: 'Tạo báo cáo bằng AI' }).waitFor();
  await dlg.getByLabel('Yêu cầu cho AI').fill(`Báo cáo chi phí cam kết so với ngân sách của dự án ${project.projectCode} theo mã chi phí, kèm lợi nhuận gộp`);
  await dlg.getByRole('button', { name: 'Tạo bằng AI' }).click();
  await dlg.getByTestId('ai-result').waitFor({ timeout: 30000 });
  const warn = await dlg.getByTestId('ai-warnings').innerText();
  assert(warn.includes('lợi nhuận gộp') && warn.includes('trung bình'), `warnings name the missing term and the medium-confidence reading (got ${warn})`);
  assert((await dlg.getByTestId('ai-lineage').innerText()).includes('Chi phí cam kết'), 'lineage lists the committed cost');
  await shot(page, 'studio-ai-01-report-draft', true);
  await dlg.getByRole('button', { name: 'Áp dụng vào trình dựng' }).click();
  await toastText(page, 'Đã áp dụng bản nháp của AI');
  assert((await page.getByLabel('Tên báo cáo').inputValue()).startsWith('Chi phí cam kết so với ngân sách'), 'the AI title fills the empty report name');
  const kpi = page.locator('[data-testid^="kpi-"]').first();
  await kpi.waitFor({ timeout: 30000 });
  const kpiText = await kpi.innerText();
  for (const v of ['121.500.000', '100.000.000']) assert(kpiText.includes(v), `preview KPI shows ${v} (got ${kpiText.replace(/\n/g, ' | ')})`);
  step('report draft: warnings (no data for “lợi nhuận gộp”, medium confidence), term readings, lineage; applied – preview 121 500 000 / 100 000 000');

  await page.getByRole('button', { name: 'Tạo bằng AI' }).click();
  dlg = page.getByRole('dialog');
  assert(await dlg.getByRole('checkbox', { name: /Sửa trên báo cáo đang dựng/ }).isChecked(), 'refine is offered for the current draft');
  await dlg.getByLabel('Yêu cầu cho AI').fill('Thêm bảng theo dự án');
  await dlg.getByRole('button', { name: 'Tạo bằng AI' }).click();
  await dlg.getByTestId('ai-changes').getByText('Thêm “Theo dự án” (TABLE).').waitFor({ timeout: 30000 });
  await dlg.getByRole('button', { name: 'Áp dụng vào trình dựng' }).click();
  await page.getByRole('list', { name: 'Các phần của báo cáo' }).getByText('Theo dự án').first().waitFor();
  await page.getByRole('button', { name: 'Lưu báo cáo' }).click();
  await toastText(page, 'Đã tạo báo cáo.');
  await page.getByTestId('studio-report').waitFor({ timeout: 30000 });
  await page.locator('[data-testid^="kpi-"]').first().getByText('121.500.000').waitFor({ timeout: 30000 });
  const reportReq = llm.requests.find(r => (r.messages ?? []).some(m => m.role === 'system' && m.content.includes('dựng báo cáo')));
  const sys = reportReq.messages.find(m => m.role === 'system').content;
  assert(sys.includes('COST_COMMITTED') && !sys.includes('SELECT') && !sys.includes('121500000'), 'the model saw codes only – no SQL, no data');
  step('refine: “Thêm bảng theo dự án” → change list from the server, applied; saved only when the user pressed Lưu');

  // ---- 2. Project manager: dashboard; payables are outside their model -------------------------------------------------------
  const pctx = await browser.newContext({ viewport: { width: 1280, height: 900 }, locale: 'vi-VN' });
  const ppage = await pctx.newPage();
  watch(ppage, 'pm');
  await login(ppage, pmName, NEW_PASS);
  const before = llm.requests.length;
  await ppage.goto(`${BASE}/studio/dashboards`);
  await ppage.getByRole('button', { name: 'Tạo bằng AI' }).click();
  await ppage.getByRole('heading', { name: 'Dashboard mới' }).waitFor();
  dlg = ppage.getByRole('dialog');
  await dlg.getByLabel('Yêu cầu cho AI').fill('Dashboard chi phí cam kết theo dự án, đi sâu theo mã chi phí, kèm công nợ nhà cung cấp');
  await dlg.getByRole('button', { name: 'Tạo bằng AI' }).click();
  await dlg.getByTestId('ai-result').waitFor({ timeout: 30000 });
  assert((await dlg.getByTestId('ai-result').innerText()).includes('2 lượt'), 'the refused first answer was repaired in a second round');
  assert((await dlg.getByTestId('ai-warnings').innerText()).includes('công nợ'), 'the payables request is reported as not available');
  const pmReqs = llm.requests.slice(before);
  assert(pmReqs.length === 2, `two model calls for the PM (got ${pmReqs.length})`);
  assert(!pmReqs[0].messages.find(m => m.role === 'system').content.includes('PAYABLE_OPEN'), 'the PM\'s model context has no payables');
  const refusal = pmReqs[1].messages.find(m => m.role === 'tool');
  assert(refusal && /từ chối/.test(refusal.content), 'the server refusal went back to the model');
  await shot(ppage, 'studio-ai-02-pm-draft', true);
  await dlg.getByRole('button', { name: 'Áp dụng vào trình dựng' }).click();
  await toastText(ppage, 'Đã áp dụng bản nháp của AI');
  const canvas = ppage.getByRole('list', { name: 'Các widget của dashboard' });
  await canvas.locator('[data-testid^="kpi-"]').first().getByText('121.500.000').waitFor({ timeout: 30000 });
  await ppage.getByRole('button', { name: 'Lưu dashboard' }).click();
  await toastText(ppage, 'Đã tạo dashboard.');
  await ppage.getByTestId('studio-dashboard').waitFor({ timeout: 30000 });
  await ppage.locator('section[aria-label="Cam kết theo dự án"]').getByRole('button', { name: 'Đi sâu: Mã chi phí' }).waitFor({ timeout: 30000 });
  step('project manager: payables never offered to the model; the answer using them refused by the server, repaired, applied, saved (drill to cost codes)');

  // ---- 3. Site engineer + phone ----------------------------------------------------------------------------------------------
  const er = await call(eng, 'POST', '/api/studio/ai/generate', { kind: 'REPORT', prompt: 'Báo cáo chi phí' });
  assert(er.status === 403, `engineer refused by the API (got ${er.status})`);
  step('site engineer: generator refused by the API (403)');

  const mctx = await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' });
  const mpage = await mctx.newPage();
  watch(mpage, 'mobile');
  await login(mpage, ADMIN, ADMIN_PASS);
  await mpage.goto(`${BASE}/studio/reports/new?ai=1`);
  const mdlg = mpage.getByRole('dialog');
  await mdlg.getByLabel('Yêu cầu cho AI').fill('Báo cáo chi phí cam kết theo mã chi phí');
  await mdlg.getByRole('button', { name: 'Tạo bằng AI' }).click();
  await mdlg.getByTestId('ai-result').waitFor({ timeout: 30000 });
  await noOverflow(mpage, 'AI dialog');
  await shot(mpage, 'studio-ai-03-mobile');
  step('phone: the AI dialog fits the screen');

  await browser.close();
  server.close();
  if (problems.length) { console.error(problems.join('\n')); process.exit(1); }
  console.log('Studio AI E2E passed');
})().catch(e => { console.error(e); console.error(problems.join('\n')); server.close(); process.exit(1); });
