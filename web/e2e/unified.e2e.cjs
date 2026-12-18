/*
 * S9 end-to-end flow (Unified Intelligence) against a running stack (API + web). No sample data is seeded: the run creates its own
 * project (WBS planned to have finished yesterday, nothing reported), investor contract and an employer-delay event through the business APIs;
 * every risk level and recommendation is computed by the server from that data.
 *   BASE_URL=http://localhost:5173 TENANT=DEMO ADMIN_USER=admin ADMIN_PASS=... node e2e/unified.e2e.cjs
 * Admin, through the UI: /apps lists the intelligence apps → /intelligence CEO 360 and the role tabs → on the project's "Tổng hợp 360" tab the
 * risk is UNKNOWN until computed, "Tính lại" makes it critical with factors that carry their data kind and source → the cross-module
 * recommendation DELAY_CLAIM is acknowledged by a person (a dismissal without a reason is refused) → the global command (Ctrl+J) answers a
 * portfolio question and a project question with labelled lines → an autonomy limit is added in the AI OS matrix for the DRAFT
 * intelligence agent (effective level OBSERVE) and is deactivated. A site engineer scoped to the project sees contract/cost/cash hidden, no decision buttons, is refused by the API (403)
 * for decisions, policy writes and the agent template, and on a phone sees the 360 tab without overflow. Fails on console errors or
 * unexpected 4xx/5xx.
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
const NEW_PASS = 'S9#Unified2026';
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
const day = n => { const d = new Date(); d.setDate(d.getDate() + n); return d.toISOString().slice(0, 10); };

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
async function pickOption(select, text) {
  await select.locator('option', { hasText: text }).first().waitFor({ state: 'attached', timeout: 20000 });
  const value = await select.locator('option', { hasText: text }).first().getAttribute('value');
  await select.selectOption(value);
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
  assert(roles.some(r => r.roleCode === 'AI_AGENT_INTEL'), 'role AI_AGENT_INTEL is provisioned');
  const dir = await user(token, `gds9${run}`, 'Giám đốc S9 E2E', 'DIRECTOR', null, roles, companies);
  const investor = await api(token, 'POST', '/api/partners', { partnerName: `CĐT S9 E2E ${run}`, partnerType: 'ORGANIZATION', isInvestor: true, isCustomer: true, status: 'ACTIVE', email: `cdts9${run}@example.vn` });
  let project = await api(token, 'POST', '/api/projects', { projectName: `Trường học tổng hợp E2E ${run}`, investorPartnerId: investor.id, contractValue: 30e9, budgetAmount: 24e9, currencyCode: 'VND', startDate: day(-90), plannedEndDate: day(200), projectManagerUserId: me.userId });
  await approve(dir, await api(token, 'POST', `/api/projects/${project.id}/submit-activation`));
  project = await api(token, 'GET', `/api/projects/${project.id}`);
  assert(project.status === 'ACTIVE', 'project active');
  const pid = project.id;
  await api(token, 'POST', `/api/projects/${pid}/wbs`, { wbsCode: 'K1', wbsName: 'Kết cấu móng', weight: 1, plannedStart: day(-60), plannedEnd: day(-1) });
  const m3 = (await api(token, 'GET', '/api/materials/catalog')).uoms.find(u => u.uomCode === 'M3');
  let boq = await api(token, 'POST', '/api/boqs', { boqName: 'BOQ hợp đồng CĐT', boqType: 'CONTRACT', projectId: pid, currencyCode: 'VND' });
  boq = await api(token, 'POST', `/api/boqs/${boq.id}/items`, { itemNo: 'A', itemType: 'SECTION', description: 'Phần móng', quantity: 0, unitPrice: 0, sortOrder: 1 });
  boq = await api(token, 'POST', `/api/boqs/${boq.id}/items`, { parentItemId: boq.items[0].id, itemNo: 'A.1', itemType: 'WORK', description: 'Bê tông móng M300', uomId: m3.id, quantity: 100, unitPrice: 2_000_000, sortOrder: 2 });
  await approve(dir, (await api(token, 'POST', `/api/boqs/${boq.id}/submit-review`, { note: null })).reviewInstanceId);
  boq = await api(token, 'GET', `/api/boqs/${boq.id}`);
  let contract = await api(token, 'POST', '/api/contracts', {
    contractType: 'INVESTOR', projectId: pid, partnerId: investor.id, contractName: `Thi công trường học S9 ${run}`, signedDate: day(-80), currencyCode: 'VND',
    originalValue: 0, vatRate: 8, advancePercent: 0, retentionPercent: 5, warrantyMonths: 12, pricingType: 'UNIT_PRICE',
    lines: [{ boqItemId: boq.items.find(i => i.itemNo === 'A.1').id, quantity: 100, unitPrice: 2_000_000 }],
    paymentTerms: [{ description: 'Thanh toán theo khối lượng nghiệm thu', termType: 'PROGRESS', percent: 100, dueDays: 30 }],
  });
  contract = await api(token, 'POST', `/api/contracts/${contract.id}/submit`);
  await approve(dir, contract.workflowInstanceId);
  await api(token, 'POST', `/api/contracts/${contract.id}/events`, { eventType: 'EMPLOYER_DELAY', title: 'Chậm bàn giao mặt bằng khu B', description: 'Chủ đầu tư bàn giao mặt bằng khu B chậm so với tiến độ.', eventDate: day(-20), impactDays: 12 });
  const engName = `kss9${run}`;
  const eng = await user(token, engName, 'Kỹ sư hiện trường S9', 'SITE_ENGINEER', pid, roles, companies);
  step(`setup: project ${project.projectCode} (K1 planned to end yesterday, nothing reported), investor contract with an unclaimed employer delay, engineer on the project`);

  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, locale: 'vi-VN' });
  const page = await ctx.newPage();
  watch(page, 'admin', ['400']);
  await login(page, ADMIN, ADMIN_PASS);

  // ---- 1. App launcher + role dashboards ----------------------------------------------------------------------------------------------
  await page.goto(`${BASE}/apps`);
  const apps = page.getByRole('list', { name: 'Danh sách ứng dụng' });
  await apps.getByText('Trung tâm điều hành tổng hợp').waitFor();
  for (const name of ['Bảo vệ lợi nhuận', 'Hợp đồng thông minh', 'Dòng tiền & vốn lưu động', 'Điều hành AI']) await apps.getByText(name).waitFor();
  await shot(page, 's9-01-apps');
  await apps.getByText('Trung tâm điều hành tổng hợp').click();
  await page.getByRole('heading', { name: 'Trung tâm điều hành tổng hợp' }).waitFor();
  await page.getByTestId('intel-ceo').waitFor();
  await page.getByText('Danh mục dự án').first().waitFor();
  await shot(page, 's9-02-ceo360', true);
  for (const [tab, testId] of [['Giám đốc tài chính', 'intel-cfo'], ['Giám đốc dự án', 'intel-pd'], ['Chỉ huy trưởng', 'intel-site'], ['Kế toán', 'intel-acct'], ['Hàng đợi sự kiện', 'intel-queue']]) {
    await page.getByRole('tab', { name: tab }).click();
    await page.getByTestId(testId).waitFor();
  }
  await page.getByTestId('intel-queue').getByText('Hàng đợi đánh giá theo sự kiện').waitFor();
  step('/apps lists the intelligence apps; /intelligence shows CEO 360 and the CFO / project director / site / accountant / queue views');

  // ---- 2. Project 360: unknown until computed, then factors with kind and source -------------------------------------------------------
  await page.goto(`${BASE}/projects/${pid}?tab=intel`);
  await page.getByTestId('project-intel').waitFor();
  const before = await api(token, 'GET', `/api/intelligence/projects/${pid}/risk`);
  assert(before.overallLevel === 'UNKNOWN' && before.factors.length === 0, `not assessed yet is UNKNOWN, never "low risk" (got ${before.overallLevel})`);
  await page.getByRole('button', { name: 'Tính lại' }).click();
  await toastText(page, 'Đã tính lại');
  const slip = page.getByTestId('factor-SCHEDULE_SLIP');
  await slip.waitFor();
  await slip.getByText('Đã xác nhận').first().waitFor();
  await page.getByTestId('factor-CONTRACT_UNCLAIMED').waitFor();
  const risk = await api(token, 'GET', `/api/intelligence/projects/${pid}/risk`);
  assert(['HIGH', 'CRITICAL'].includes(risk.overallLevel), `refreshed risk is high/critical (got ${risk.overallLevel})`);
  assert(risk.factors.every(f => f.source && f.source.label && f.asOf), 'every factor carries a source and a time');
  assert(risk.factors.filter(f => f.level === 'INSUFFICIENT').every(f => f.missing.length > 0), 'insufficient factors say what is missing');
  // no budget and no cost yet: profit and margin are "not assessed", never a 100 % margin
  const cost = page.getByTestId('section-COST');
  assert(await cost.getByText('Chưa đánh giá được').count() === 2 && await cost.getByText('100%').count() === 0, 'no 100 % margin without a cost base');
  await shot(page, 's9-03-project-360', true);
  step(`project 360: UNKNOWN before computing → ${risk.overallLevel} after "Tính lại", ${risk.factors.length} factors each with kind, source and time`);

  // ---- 3. Cross-module recommendation decided by a person ---------------------------------------------------------------------------------
  const rec = page.getByTestId('rec-DELAY_CLAIM');
  await rec.waitFor();
  await rec.getByRole('button', { name: 'Bỏ qua' }).click();
  let dlg = page.getByRole('dialog');
  await dlg.getByRole('button', { name: 'Bỏ qua' }).click();
  await dlg.getByText('Nhập lý do', { exact: false }).first().waitFor();
  await dlg.getByRole('button', { name: 'Hủy' }).click();
  await rec.getByRole('button', { name: 'Nhận xử lý' }).click();
  dlg = page.getByRole('dialog');
  await dlg.getByLabel(/^Ghi chú/).fill('Phòng hợp đồng lập hồ sơ khiếu nại gia hạn (E2E)');
  await dlg.getByRole('button', { name: 'Nhận xử lý' }).click();
  await toastText(page, 'Đã cập nhật');
  let recs = (await api(token, 'GET', `/api/intelligence/recommendations?projectId=${pid}`)).items;
  const claim = recs.find(r => r.ruleCode === 'DELAY_CLAIM');
  assert(claim && claim.status === 'ACKNOWLEDGED' && claim.decidedByName, `DELAY_CLAIM acknowledged by a person (got ${claim?.status})`);
  await api(token, 'POST', `/api/intelligence/projects/${pid}/risk/refresh`);
  recs = (await api(token, 'GET', `/api/intelligence/recommendations?projectId=${pid}`)).items;
  assert(recs.filter(r => r.ruleCode === 'DELAY_CLAIM').length === 1 && recs.find(r => r.ruleCode === 'DELAY_CLAIM').status === 'ACKNOWLEDGED', 'recomputing keeps the decision and creates no duplicate');
  await shot(page, 's9-04-recommendation');
  step('DELAY_CLAIM (schedule + contract) needs a reason to dismiss, is acknowledged by a person, and recomputing keeps that decision');

  // ---- 4. Global command (Ctrl+J) ---------------------------------------------------------------------------------------------------------
  await page.keyboard.press('Control+j');
  dlg = page.getByRole('dialog', { name: 'Hỏi Conbase' });
  await dlg.getByLabel('Câu hỏi').fill('ab');
  await dlg.getByRole('button', { name: 'Hỏi' }).click();
  await dlg.getByText('Nhập câu hỏi từ 3 ký tự.').waitFor();
  await dlg.getByLabel('Câu hỏi').fill('Dự án nào có nguy cơ thiếu tiền trong 30 ngày tới?');
  await dlg.getByRole('button', { name: 'Hỏi' }).click();
  await dlg.getByTestId('command-result').getByText('Dòng tiền', { exact: false }).first().waitFor();
  await shot(page, 's9-05-command-cash');
  await dlg.getByLabel('Câu hỏi').fill(`Đánh giá rủi ro dự án ${project.projectCode}`);
  await dlg.getByRole('button', { name: 'Hỏi' }).click();
  const result = dlg.getByTestId('command-result');
  await result.getByText(project.projectCode, { exact: false }).first().waitFor();
  await result.getByText('Đánh giá tổng hợp dự án').waitFor();
  assert(await result.getByText(/Thực tế|Đã xác nhận|Dự báo|Suy luận|Kế hoạch/).count() > 0, 'answer lines are labelled with their data kind');
  await shot(page, 's9-06-command-project');
  await result.getByRole('link', { name: 'Mở màn hình dữ liệu' }).click();
  await page.waitForURL(new RegExp(`/projects/${pid}`));
  const history = await api(token, 'GET', '/api/intelligence/command/history');
  assert(history.slice(0, 2).every(h => h.outcome !== 'ERROR') && history.some(h => h.projectId === pid), 'commands are logged with their outcome');
  step('Ctrl+J: short question refused, cash question answered, project question answered with labelled lines and opens the project');

  // ---- 5. Autonomy matrix ----------------------------------------------------------------------------------------------------------------
  // the template is installed once per tenant: a second install is refused (409), so a re-run finds the existing one
  const inst = await call(token, 'POST', '/api/intelligence/agent/install');
  assert(inst.status === 200 || (inst.status === 409 && inst.json?.error?.code === 'PILOT_INSTALLED'), `agent template install (got ${inst.status})`);
  const installed = { agent: 'UNIFIED_INTELLIGENCE_AGENT' };
  const agent = (await api(token, 'GET', `/api/ai/os/agents?search=${installed.agent}&pageSize=50`)).items.find(a => a.agentCode === installed.agent);
  assert(agent && agent.status === 'DRAFT', `the intelligence agent template is created in DRAFT (got ${agent?.status})`);
  await page.goto(`${BASE}/ai/os?tab=autonomy`);
  await page.getByText('Ma trận mức tự chủ').first().waitFor();
  await page.getByRole('button', { name: 'Thêm giới hạn' }).click();
  dlg = page.getByRole('dialog', { name: 'Thêm giới hạn mức tự chủ' });
  await pickOption(dlg.getByLabel('Agent'), installed.agent);
  await pickOption(dlg.getByLabel('Lĩnh vực nghiệp vụ'), 'Chung');
  await dlg.getByLabel(/^Ghi chú/).fill(`Agent tổng hợp chỉ quan sát (E2E ${run})`);
  await dlg.getByRole('button', { name: 'Lưu' }).click();
  await toastText(page, 'Đã thêm giới hạn');
  const list = page.getByTestId('autonomy-list');
  const row = list.locator('li', { hasText: `E2E ${run}` });
  await row.waitFor();
  const eff = await api(token, 'GET', `/api/ai/autonomy-policies/effective?agentId=${agent.id}&toolCode=intel.project_overview`);
  assert(eff.level === 'OBSERVE' && eff.agentLevel === 'OBSERVE', `the template agent never acts above OBSERVE (got ${JSON.stringify(eff)})`);
  const rules = await api(token, 'GET', '/api/ai/autonomy-policies');
  assert(rules.some(r => r.agentId === agent.id && r.domain === 'GENERAL' && r.maxLevel === 'OBSERVE' && r.isActive), 'the limit is stored for the agent');
  await shot(page, 's9-07-autonomy');
  await row.getByRole('button', { name: 'Ngừng áp dụng' }).click();
  await toastText(page, 'Đã ngừng áp dụng');
  await page.getByText('Hiện cả giới hạn đã ngừng').click();
  await list.locator('li', { hasText: `E2E ${run}` }).getByText('Đã ngừng').waitFor();
  step(`agent template ${installed.agent} in DRAFT; an autonomy limit (general → observe) is added, the effective level stays OBSERVE, and the limit is deactivated`);

  // ---- 6. Site engineer: least privilege ------------------------------------------------------------------------------------------------
  const engRisk = await api(eng, 'GET', `/api/intelligence/projects/${pid}/risk`);
  assert(['CONTRACT', 'COST', 'CASH'].every(d => engRisk.hiddenDomains.includes(d)), `contract/cost/cash hidden for the engineer (got ${engRisk.hiddenDomains})`);
  assert(engRisk.factors.every(f => !['CONTRACT', 'COST', 'CASH'].includes(f.domain)), 'no hidden-domain factor reaches the engineer');
  const e = [
    await call(eng, 'POST', `/api/intelligence/recommendations/${claim.id}/decision`, { status: 'DISMISSED', note: 'không', rowVersion: claim.rowVersion }),
    await call(eng, 'POST', '/api/ai/autonomy-policies', { agentId: null, domain: null, toolCode: null, maxLevel: 'EXECUTE', note: null }),
    await call(eng, 'POST', '/api/intelligence/agent/install'),
  ].map(r => r.status);
  assert(e.every(s => s === 403), `engineer is refused by the API (got ${e.join(', ')})`);
  const mctx = await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' });
  const mp = await mctx.newPage();
  watch(mp, 'engineer-mobile');
  await login(mp, engName, NEW_PASS);
  await mp.goto(`${BASE}/projects/${pid}?tab=intel`);
  await mp.getByTestId('project-intel').waitFor();
  await mp.getByText('Không gồm các mảng bạn không có quyền xem', { exact: false }).waitFor();
  await mp.getByTestId('factor-SCHEDULE_SLIP').waitFor();
  assert(await mp.getByTestId('factor-CONTRACT_UNCLAIMED').count() === 0, 'contract factor not shown to the engineer');
  assert(await mp.getByRole('button', { name: 'Nhận xử lý' }).count() === 0 && await mp.getByRole('button', { name: 'Bỏ qua' }).count() === 0, 'no decision buttons for the engineer');
  await noOverflow(mp, 'engineer project 360');
  await shot(mp, 's9-m1-engineer-360', true);
  await mp.goto(`${BASE}/intelligence`);
  await mp.getByTestId('intel-ceo').waitFor();
  await noOverflow(mp, 'engineer intelligence');
  await shot(mp, 's9-m2-engineer-intelligence', true);
  step(`engineer: contract/cost/cash hidden, API refuses decision/policy/agent (${e.join(', ')}); on a phone sees the 360 tab read-only without overflow`);

  await browser.close();
  if (problems.length) { console.error(problems.join('\n')); process.exit(1); }
  console.log('S9 E2E passed');
})().catch(e => { console.error(e); console.error(problems.join('\n')); process.exit(1); });
