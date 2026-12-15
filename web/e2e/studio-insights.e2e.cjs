/*
 * Report Studio phase 7 (advanced BI intelligence) end-to-end against a running stack. No sample data: purchase orders with past order dates go
 * through the business APIs (create → submit → director approves):
 *   A: steel 1 000…8 000 kg × 10 000 over the last 8 months (10 000 000 … 80 000 000 a month – a clean upward trend);
 *   B: cement 100 bags last month from four suppliers at 100 000 / 102 000 / 98 000 / 150 000 a bag (one supplier far above its peers).
 *   BASE_URL=http://localhost:5173 TENANT=DEMO ADMIN_USER=admin ADMIN_PASS=... node e2e/studio-insights.e2e.cjs
 * 1. Forecast of "Giá trị đơn mua hàng" on A: labelled as a forecast; next value 90 000 000 in the table view, history 10 … 80 000 000.
 * 2. Anomaly: average purchase price by supplier, compared within the same material on B → the 150 000 supplier, +48,5 %.
 * 3. Cross-module on A + B: governed measures from several modules, rule-based recommendations with evidence and a link to the module.
 * 4. A project manager (rights on A only) gets only A from the same analysis (API). History lists the admin's runs.
 * 5. CEO dashboard from the role template: analysis widgets run as the viewer.
 * 6. Phone: the analysis page fits the screen. Fails on console errors or unexpected 4xx/5xx.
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
const NEW_PASS = 'Studio#P7-2026';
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
  const token = await loginApi(ADMIN, ADMIN_PASS);
  const me = await api(token, 'GET', '/api/auth/me');
  const roles = await api(token, 'GET', '/api/admin/roles');
  const companies = me.companies.map(c => c.id);
  const dir = await user(token, `gdin${run}`, `Giám đốc Phân tích ${run}`, 'DIRECTOR', null, roles, companies);
  const investor = await api(token, 'POST', '/api/partners', { partnerName: `CĐT Phân tích E2E ${run}`, partnerType: 'ORGANIZATION', isInvestor: true, isCustomer: true, status: 'ACTIVE', email: `cdtin${run}@example.vn` });
  const projects = [];
  for (const n of ['A', 'B']) {
    const p = await api(token, 'POST', '/api/projects', { projectName: `Nhà máy ${n} Phân tích ${run}`, investorPartnerId: investor.id, contractValue: 5e9, budgetAmount: 3e9, currencyCode: 'VND', startDate: '2026-01-05', plannedEndDate: '2027-12-31', projectManagerUserId: me.userId });
    await approve(dir, await api(token, 'POST', `/api/projects/${p.id}/submit-activation`));
    projects.push(await api(token, 'GET', `/api/projects/${p.id}`));
  }
  const [A, B] = projects;
  async function supplier(label) {
    const tax = '0' + String(Math.floor(100_000_000 + Math.random() * 899_999_999));
    await api('', 'POST', '/api/public/vendor-registrations', { tenantCode: TENANT, companyName: `NCC ${label} Phân tích ${run}`, taxCode: tax, email: `${tax}@example.vn`, vendorType: 'SUPPLIER', phone: '0900000000' });
    const reg = (await api(token, 'GET', `/api/vendors/registrations?search=${tax}`)).items[0];
    return (await api(token, 'POST', `/api/vendors/registrations/${reg.id}/approve`, { createPortalUser: false })).partnerId;
  }
  const suppliers = [];
  for (const l of ['An Phát', 'Bình Minh', 'Cường Thịnh', 'Đại Lộc']) suppliers.push(await supplier(l));
  const catalog = await api(token, 'GET', '/api/materials/catalog');
  const kg = catalog.uoms.find(u => u.uomCode === 'KG');
  const cat = await api(token, 'POST', '/api/materials/categories', { categoryCode: `PT${run}`, categoryName: `Vật liệu Phân tích ${run}`, sortOrder: 1 });
  async function material(name) {
    const m = await api(token, 'POST', '/api/materials', { materialName: `${name} Phân tích ${run}`, categoryId: cat.id, baseUomId: kg.id, specification: 'TCVN' });
    return api(token, 'POST', `/api/materials/${m.id}/status`, { status: 'ACTIVE' });
  }
  const steel = await material('Thép'), cement = await material('Xi măng');
  async function po(projectId, supplierPartnerId, materialId, quantity, unitPrice, orderDate) {
    let o = await api(token, 'POST', '/api/purchase-orders', { projectId, supplierPartnerId, orderDate, currencyCode: 'VND', lines: [{ materialId, unitPrice, vatRate: 10, quantity, costCodeId: null }] });
    o = await api(token, 'POST', `/api/purchase-orders/${o.id}/submit`);
    await approve(dir, o.workflowInstanceId);
  }
  const now = new Date();
  const monthDay = (back, day) => { const d = new Date(Date.UTC(now.getUTCFullYear(), now.getUTCMonth() - back, day)); return d.toISOString().slice(0, 10); };
  for (let back = 8; back >= 1; back--) await po(A.id, suppliers[0], steel.id, 1000 * (9 - back), 10_000, monthDay(back, 5));
  const prices = [100_000, 102_000, 98_000, 150_000];
  for (let i = 0; i < 4; i++) await po(B.id, suppliers[i], cement.id, 100, prices[i], monthDay(1, 10 + i));
  const pm = await user(token, `pmin${run}`, `Giám đốc dự án Phân tích ${run}`, 'PROJECT_MANAGER', A.id, roles, companies);
  step(`setup: ${A.projectCode} 8 monthly POs 10 000 000 → 80 000 000; ${B.projectCode} cement from 4 suppliers (100 000 / 102 000 / 98 000 / 150 000)`);

  // ---- 1. Forecast ------------------------------------------------------------------------------------------------------------------
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 950 }, locale: 'vi-VN' });
  const page = await ctx.newPage();
  watch(page, 'admin');
  await login(page, ADMIN, ADMIN_PASS);
  await page.goto(`${BASE}/studio`);
  await page.getByRole('link', { name: /Phân tích nâng cao/ }).click();
  await page.getByRole('heading', { name: 'Phân tích nâng cao' }).waitFor();
  const panel = () => page.locator('form[role="tabpanel"]');
  async function onlyProject(code) {
    if (!(await panel().getByLabel('Chiều lọc 1').count())) await page.getByRole('button', { name: 'Thêm điều kiện lọc' }).click();
    await panel().getByLabel('Chiều lọc 1').selectOption('PROJECT');
    await panel().getByLabel('Phép so sánh').selectOption('EQ');
    await panel().getByLabel('Giá trị').fill(code);
  }
  await panel().getByLabel('Chỉ số', { exact: true }).selectOption({ label: 'Giá trị đơn mua hàng' });
  await panel().getByLabel('Số tháng lịch sử').fill('8');
  await onlyProject(A.projectCode);
  await panel().getByRole('button', { name: 'Phân tích' }).click();
  const result = page.getByTestId('insight-result');
  await result.getByText('Dự báo – không phải số thực tế').waitFor({ timeout: 30000 });
  await result.getByRole('button', { name: 'Xem bảng số liệu' }).click();
  const ftable = await page.getByTestId('forecast-table').innerText();
  assert(ftable.includes('10.000.000') && ftable.includes('80.000.000') && ftable.includes('90.000.000'), `history 10…80M and forecast 90M in the table (got ${ftable.replace(/\n/g, ' | ')})`);
  const findings = await page.getByTestId('insight-findings').innerText();
  assert(/DỰ BÁO \(không phải số thực tế\)/.test(findings), 'the forecast finding says it is not actual');
  await shot(page, 'studio-insights-01-forecast', true);
  step('forecast: labelled as a forecast; history 10 000 000 … 80 000 000, next month 90 000 000');

  // ---- 2. Peer price anomaly --------------------------------------------------------------------------------------------------------
  await page.getByRole('tab', { name: 'Bất thường' }).click();
  await panel().getByLabel('Chỉ số', { exact: true }).selectOption({ label: 'Đơn giá mua bình quân' });
  await panel().getByLabel('Xét theo').selectOption('PARTNER');
  await panel().getByLabel(/So sánh trong cùng/).selectOption('MATERIAL');
  await onlyProject(B.projectCode);
  await panel().getByRole('button', { name: 'Phân tích' }).click();
  const at = page.getByTestId('anomaly-table');
  await at.waitFor({ timeout: 30000 });
  const atext = await at.innerText();
  assert(atext.includes(`Đại Lộc Phân tích ${run}`) && atext.includes('150.000') && atext.includes('101.000') && atext.includes('+48,5%'), `the 150 000 supplier is flagged against a median of 101 000 (got ${atext.replace(/\n/g, ' | ')})`);
  assert(!atext.includes(`An Phát Phân tích ${run}`), 'normal suppliers are not flagged');
  await shot(page, 'studio-insights-02-anomaly', true);
  step('anomaly: supplier "Đại Lộc" 150 000 vs median 101 000 for the same cement (+48,5 %)');

  // ---- 3. Cross-module ------------------------------------------------------------------------------------------------------------
  await page.getByRole('tab', { name: /Liên phân hệ/ }).click();
  assert(await panel().getByLabel('Chiều lọc 1').count() === 1, 'the project filter is kept across tabs');
  await panel().getByLabel('Chiều lọc 1').selectOption('PROJECT');
  await panel().getByLabel('Phép so sánh').selectOption('IN');
  await panel().getByLabel('Các giá trị').fill(`${A.projectCode}, ${B.projectCode}`);
  await panel().getByRole('button', { name: 'Phân tích' }).click();
  const cross = page.getByTestId('cross-table');
  await cross.waitFor({ timeout: 30000 });
  const ctext = await cross.innerText();
  assert(ctext.includes(A.projectName) && ctext.includes(B.projectName) && ctext.includes('360.000.000') && ctext.includes('45.000.000'), `both projects in the cross-module table (got ${ctext.slice(0, 500).replace(/\n/g, ' | ')})`);
  const recs = page.getByTestId('recommendations');
  const rtext = await recs.innerText();
  assert(rtext.includes('Căn cứ:') && rtext.includes('Đề xuất:'), `recommendations carry evidence and a proposed action (got ${rtext.slice(0, 300)})`);
  await shot(page, 'studio-insights-03-cross', true);
  step(`cross-module: ${await recs.locator('li').count()} recommendation(s) with evidence for ${A.projectCode} / ${B.projectCode}`);

  // ---- 4. Rights of the viewer + history --------------------------------------------------------------------------------------------
  const pmCross = await api(pm, 'POST', '/api/studio/insights/analyze', { kind: 'CROSS_MODULE', filters: [{ dimension: 'PROJECT', op: 'IN', values: [A.projectCode, B.projectCode] }] });
  const pmKeys = pmCross.cross.rows.map(r => r.key);
  assert(pmKeys.includes(A.projectCode) && !pmKeys.includes(B.projectCode), `PM sees only A (got ${pmKeys})`);
  assert(!JSON.stringify(pmCross.recommendations).includes(B.projectCode), 'no recommendation about B for the PM');
  const pmBad = await call(pm, 'POST', '/api/studio/insights/analyze', { kind: 'FORECAST', measure: 'NOT_A_MEASURE' });
  assert(pmBad.status === 400, `unknown measure rejected (got ${pmBad.status})`);
  await page.reload();
  const hist = await page.getByTestId('insight-history').innerText();
  assert(hist.includes('Dự báo') && hist.includes('Bất thường') && hist.includes('Liên phân hệ'), 'history lists the three runs');
  step('rights: the PM gets only A from the same request; history lists the admin\'s runs');

  // ---- 5. CEO dashboard from the role template --------------------------------------------------------------------------------------
  await page.goto(`${BASE}/studio/dashboards`);
  await page.getByRole('button', { name: 'Tạo từ mẫu' }).click();
  const tpl = page.getByTestId('template-CEO');
  await tpl.waitFor({ timeout: 20000 });
  const tplName = `Điều hành CEO ${run}`;
  await tpl.getByRole('textbox').fill(tplName);
  await tpl.getByRole('button', { name: 'Tạo từ mẫu này' }).click();
  await toastText(page, 'Đã tạo dashboard từ mẫu.');
  await page.getByRole('heading', { name: tplName }).waitFor();
  await page.getByTestId('studio-dashboard').waitFor({ timeout: 30000 });
  const tplId = Number(page.url().split('/').pop());
  for (const id of ['health', 'cost-forecast', 'cost-anomaly']) await page.getByTestId(`widget-${id}`).getByTestId('insight-result').waitFor({ timeout: 60000 });
  await page.getByTestId('widget-health').getByTestId('recommendations').or(page.getByTestId('widget-health').getByText(/Không có khuyến nghị/)).first().waitFor();
  await shot(page, 'studio-insights-04-ceo', true);
  step('CEO template: health recommendations, cost forecast and cost anomaly widgets run as the viewer');

  // ---- 6. Phone -----------------------------------------------------------------------------------------------------------------------
  const mctx = await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' });
  const mpage = await mctx.newPage();
  watch(mpage, 'mobile');
  await login(mpage, ADMIN, ADMIN_PASS);
  await mpage.goto(`${BASE}/studio/insights`);
  await mpage.getByRole('heading', { name: 'Phân tích nâng cao' }).locator('visible=true').first().waitFor();
  const mp = mpage.locator('form[role="tabpanel"]');
  await mp.getByLabel('Chỉ số', { exact: true }).selectOption({ label: 'Giá trị đơn mua hàng' });
  await mp.getByLabel('Số tháng lịch sử').fill('8');
  await mpage.getByRole('button', { name: 'Thêm điều kiện lọc' }).click();
  await mp.getByLabel('Giá trị').fill(A.projectCode);
  await mp.getByRole('button', { name: 'Phân tích' }).click();
  await mpage.getByTestId('forecast-view').waitFor({ timeout: 30000 });
  await noOverflow(mpage, 'insights page');
  await shot(mpage, 'studio-insights-05-mobile', true);
  await mpage.goto(`${BASE}/studio/dashboards/${tplId}`);
  await mpage.getByTestId('widget-health').getByTestId('insight-result').waitFor({ timeout: 60000 });
  await noOverflow(mpage, 'CEO dashboard');
  await shot(mpage, 'studio-insights-06-mobile-ceo', true);
  step('phone: analysis page and CEO dashboard fit the screen');

  await api(token, 'DELETE', `/api/studio/dashboards/${tplId}`);
  await browser.close();
  if (problems.length) { console.error(problems.join('\n')); process.exit(1); }
  console.log('Studio insights E2E passed');
})().catch(e => { console.error(e); console.error(problems.join('\n')); process.exit(1); });
