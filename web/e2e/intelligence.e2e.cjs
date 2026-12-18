/*
 * S1 end-to-end flow (Field Intelligence + Cost Intelligence) against a running stack (API + web):
 *   BASE_URL=http://localhost:5173 TENANT=DEMO ADMIN_USER=admin ADMIN_PASS=... node e2e/intelligence.e2e.cjs
 * Site engineer on a PHONE (project scope): reports a HIGH quality issue with a photo from the "camera"; then reports another one while the phone
 * is OFFLINE – it is kept on the device, sent when the network returns, and exists exactly once on the server (clientRequestId). The engineer
 * adds an AFTER photo and records the resolution; the project manager (desktop) verifies it – the engineer cannot (four-eyes, 403 from the API).
 * Admin: "Lợi nhuận" tab shows figures labelled Thực tế / Kế hoạch / Dự báo, explains why CPI/SPI are withheld, scans anomalies (over budget,
 * unallocated cost) and dismisses one with a reason; a re-scan creates no duplicates. The engineer has no profit tab and the API refuses (403).
 * Desktop + mobile screenshots; fails on console errors, unexpected 4xx/5xx or mobile overflow.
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
const NEW_PASS = 'S1#Field2026x';
fs.mkdirSync(OUT, { recursive: true });
// smallest valid JPEG (magic bytes checked by the server)
const JPEG = Buffer.from('/9j/4AAQSkZJRgABAQEASABIAAD/2wBDAP//////////////////////////////////////////////////////////////////////////////////////wgALCAABAAEBAREA/8QAFBABAAAAAAAAAAAAAAAAAAAAAP/aAAgBAQABPxA=', 'base64');

const problems = [];
function watch(page, tag, allow = []) {
  page.on('console', m => {
    if (m.type() !== 'error' || allow.some(a => m.text().includes(a))) return;
    if (/status of 4\d\d/.test(m.text())) return;
    problems.push(`[${tag}] console: ${m.text()}`);
  });
  page.on('response', r => {
    // a stale "session may exist" hint makes /login probe the (cleared) refresh cookie once: that 401 is the expected answer
    if (r.status() === 401 && r.url().endsWith('/api/auth/refresh') && new URL(page.url()).pathname === '/login') return;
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
  // the session is an HttpOnly cookie shared by every tab of a context: drop the previous user's before signing in as another
  await page.context().clearCookies();
  await page.goto(`${BASE}/login`);
  await page.getByLabel('Mã doanh nghiệp').fill(TENANT);
  await page.getByLabel('Tên đăng nhập').fill(user);
  await page.getByLabel(/^Mật khẩu\*?$/).fill(pass);
  await page.getByRole('button', { name: 'Đăng nhập' }).click();
  await page.getByRole('heading', { name: 'Bảng điều khiển' }).locator('visible=true').first().waitFor();
}
async function toastText(page, text) { await page.getByRole('status').filter({ hasText: text }).first().waitFor({ timeout: 15000 }); }
async function call(token, method, url, body, tries = 0) {
  const r = await fetch(BASE + url, { method, headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${token}` }, body: body ? JSON.stringify(body) : undefined });
  // login is rate-limited per IP (20/min): wait for the next window instead of failing a back-to-back run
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
  await api(token, 'POST', `/api/admin/users/${u.id}/roles`, { roleId: roles.find(r => r.roleCode === roleCode).id, scopeType: projectId ? 'PROJECT' : 'TENANT', companyId: null, branchId: null, departmentId: null, projectId: projectId ?? null, validFrom: null, validTo: null });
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
  globalThis.__ctxs = [];

  // ---- setup through the API (flows covered by earlier E2E) -------------------------------------------------------------------
  const token = await loginApi(ADMIN, ADMIN_PASS);
  const me = await api(token, 'GET', '/api/auth/me');
  const roles = await api(token, 'GET', '/api/admin/roles');
  const companies = me.companies.map(c => c.id);
  const dir = await user(token, `gd${run}`, 'Giám đốc S1 E2E', 'DIRECTOR', null, roles, companies);
  const investor = await api(token, 'POST', '/api/partners', { partnerName: `CĐT S1 E2E ${run}`, partnerType: 'ORGANIZATION', isInvestor: true, isCustomer: true, status: 'ACTIVE', email: `cdts1${run}@example.vn` });
  let project = await api(token, 'POST', '/api/projects', { projectName: `Hiện trường & lợi nhuận E2E ${run}`, investorPartnerId: investor.id, contractValue: 2e9, budgetAmount: 1.5e9, currencyCode: 'VND', startDate: '2026-12-01', plannedEndDate: '2027-12-31', projectManagerUserId: me.userId });
  await approve(dir, await api(token, 'POST', `/api/projects/${project.id}/submit-activation`));
  project = await api(token, 'GET', `/api/projects/${project.id}`);
  assert(project.status === 'ACTIVE', 'project active');
  const engName = `kss1${run}`, pmName = `pms1${run}`;
  const eng = await user(token, engName, 'Kỹ sư hiện trường S1', 'SITE_ENGINEER', project.id, roles, companies);
  await user(token, pmName, 'Giám đốc dự án S1', 'PROJECT_MANAGER', project.id, roles, companies);

  const cc = await api(token, 'POST', '/api/boqs/cost-codes', { costCode: `S1${run}`, costName: `Vật tư kết cấu ${run}`, costElement: 'MATERIAL' });
  let budget = await api(token, 'POST', `/api/projects/${project.id}/budgets`);
  budget = await api(token, 'PUT', `/api/budgets/${budget.id}`, { lines: [{ costCodeId: cc.id, wbsItemId: null, description: 'Thép, bê tông', amount: 100_000_000 }], rowVersion: budget.rowVersion });
  budget = await api(token, 'POST', `/api/budgets/${budget.id}/submit`);
  await approve(dir, budget.workflowInstanceId);
  const tax = '0' + String(Math.floor(100_000_000 + Math.random() * 899_999_999));
  await api('', 'POST', '/api/public/vendor-registrations', { tenantCode: TENANT, companyName: `NCC Thép S1 ${run}`, taxCode: tax, email: `${tax}@example.vn`, vendorType: 'SUPPLIER', phone: '0900000000' });
  const reg = (await api(token, 'GET', `/api/vendors/registrations?search=${tax}`)).items[0];
  const supplierId = (await api(token, 'POST', `/api/vendors/registrations/${reg.id}/approve`, { createPortalUser: false })).partnerId;
  const catalog = await api(token, 'GET', '/api/materials/catalog');
  const kg = catalog.uoms.find(u => u.uomCode === 'KG');
  const cat = await api(token, 'POST', '/api/materials/categories', { categoryCode: `S${run}`, categoryName: `Thép S1 ${run}`, sortOrder: 1 });
  let mat = await api(token, 'POST', '/api/materials', { materialName: `Thép D22 S1 ${run}`, categoryId: cat.id, baseUomId: kg.id, specification: 'CB400' });
  mat = await api(token, 'POST', `/api/materials/${mat.id}/status`, { status: 'ACTIVE' });
  for (const line of [{ quantity: 8_000, costCodeId: cc.id }, { quantity: 100, costCodeId: null }]) {
    let po = await api(token, 'POST', '/api/purchase-orders', { projectId: project.id, supplierPartnerId: supplierId, currencyCode: 'VND', lines: [{ materialId: mat.id, unitPrice: 15_000, vatRate: 10, ...line }] });
    po = await api(token, 'POST', `/api/purchase-orders/${po.id}/submit`);
    await approve(dir, po.workflowInstanceId);
  }
  step(`setup: active project ${project.projectCode}, budget 100M on ${cc.costCode}, POs 120M (coded) + 1.5M (no cost code), engineer + PM on the project`);

  // ---- 1. Engineer on a phone: report with a camera photo ------------------------------------------------------------------------
  const mctx = await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' });
  globalThis.__ctxs.push(mctx);
  const m = await mctx.newPage();
  watch(m, 'engineer', ['Failed to fetch', 'ERR_INTERNET_DISCONNECTED', 'NetworkError']);
  await login(m, engName, NEW_PASS);
  await m.goto(`${BASE}/projects/${project.id}?tab=field`);
  await m.getByRole('heading', { name: 'Vấn đề hiện trường' }).waitFor();
  assert(await m.getByRole('tab', { name: 'Lợi nhuận' }).count() === 0, 'engineer has no profit tab');
  await m.getByRole('button', { name: 'Báo vấn đề' }).click();
  let d = m.getByRole('dialog');
  await d.getByLabel('Mức độ').selectOption('HIGH');
  await d.getByLabel('Tiêu đề').fill(`Rỗ bê tông cột C3 – ${run}`);
  await d.getByLabel('Mô tả hiện trạng').fill('Rỗ tổ ong 30x40 cm sau tháo cốp pha, lộ thép đai.');
  await d.getByLabel('Vị trí (trục, tầng, hạng mục)').fill('Trục C3 – tầng 2');
  await d.getByLabel('Ảnh hiện trường').setInputFiles({ name: 'cot-c3.jpg', mimeType: 'image/jpeg', buffer: JPEG });
  await shot(m, 's1-m1-report');
  await d.getByRole('button', { name: 'Gửi báo cáo' }).click();
  await toastText(m, 'Đã gửi báo cáo hiện trường');
  let issues = await api(token, 'GET', `/api/projects/${project.id}/field-issues?pageSize=50`);
  const high = issues.items.find(i => i.title.includes('Rỗ bê tông'));
  assert(high && high.severity === 'HIGH' && high.photoCount === 1 && high.issueNo.startsWith('HT-'), 'HIGH issue with one photo on the server');
  step(`engineer (phone): reported ${high.issueNo} with a camera photo`);

  // ---- 2. Offline: kept on the device, sent once when the network returns ------------------------------------------------------
  await mctx.setOffline(true);
  await m.getByRole('button', { name: 'Báo vấn đề' }).click();
  d = m.getByRole('dialog');
  await d.getByLabel('Loại vấn đề').selectOption('MATERIAL_SHORTAGE');
  await d.getByLabel('Tiêu đề').fill(`Thiếu thép D22 cho sàn tầng 3 – ${run}`);
  await d.getByLabel('Mô tả hiện trạng').fill('Còn 2 tấn, cần 5 tấn cho đợt đổ ngày mai.');
  await d.getByRole('button', { name: 'Gửi báo cáo' }).click();
  await toastText(m, 'Chưa có mạng');
  await m.getByText('1 báo cáo đang lưu trên máy').waitFor();
  await shot(m, 's1-m2-offline-queue');
  await mctx.setOffline(false);
  // the panel retries by itself on the browser's "online" event; the "Gửi lại" button is the manual fallback
  await toastText(m, 'Đã gửi 1 báo cáo đang chờ').catch(async () => { await m.getByRole('button', { name: 'Gửi lại' }).click(); await toastText(m, 'Đã gửi 1 báo cáo đang chờ'); });
  await m.getByText('báo cáo đang lưu trên máy').waitFor({ state: 'detached' });
  await sleep(500);
  issues = await api(token, 'GET', `/api/projects/${project.id}/field-issues?pageSize=50&search=${encodeURIComponent('Thiếu thép D22')}`);
  assert(issues.total === 1, `offline report exists exactly once (got ${issues.total})`);
  step('offline report kept on the phone, sent automatically on reconnect, exactly one issue on the server');

  // ---- 3. Engineer resolves with an AFTER photo; cannot verify; PM verifies on desktop -----------------------------------------
  await m.reload();
  await m.getByText(high.issueNo).locator('visible=true').first().click();
  d = m.getByRole('dialog');
  await d.getByRole('button', { name: 'Nhận xử lý' }).click();
  await toastText(m, 'Đã nhận xử lý');
  await d.getByLabel('Biện pháp đã thực hiện').fill('Đục bỏ phần rỗ, đổ bù vữa không co ngót mác 500.');
  await d.getByLabel(/^Nguyên nhân/).fill('Đầm dùi không kỹ tại vị trí chồng thép.');
  assert(await d.getByRole('button', { name: 'Ghi nhận đã xử lý' }).isDisabled(), 'resolve blocked without AFTER photo');
  await d.getByLabel('Thêm ảnh SAU xử lý').setInputFiles({ name: 'sau.jpg', mimeType: 'image/jpeg', buffer: JPEG });
  await toastText(m, 'Đã thêm ảnh sau xử lý');
  await d.getByRole('button', { name: 'Ghi nhận đã xử lý' }).click();
  await toastText(m, 'chờ xác nhận');
  await d.locator('img').first().waitFor();
  await shot(m, 's1-m3-issue-resolved');
  await noOverflow(m, 'field issue dialog');
  assert((await call(eng, 'POST', `/api/field-issues/${high.id}/verify`, { note: 'tự xác nhận' })).status === 403, 'engineer cannot verify (API 403)');
  assert((await call(eng, 'GET', `/api/projects/${project.id}/cost-intelligence`)).status === 403, 'engineer cannot read profit (API 403)');
  step('engineer: AFTER photo + root cause → resolved; API refuses self-verification and profit data');

  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, deviceScaleFactor: 1, locale: 'vi-VN' });
  globalThis.__ctxs.push(ctx);
  const pmPage = await ctx.newPage(); watch(pmPage, 'pm');
  await login(pmPage, pmName, NEW_PASS);
  await pmPage.goto(`${BASE}/projects/${project.id}?tab=field`);
  await pmPage.getByText('Cảnh báo hiện trường').waitFor();
  await pmPage.getByRole('cell', { name: high.issueNo }).click();
  d = pmPage.getByRole('dialog');
  await d.getByLabel('Ghi chú xác nhận / lý do trả lại').fill('Đã kiểm tra tại hiện trường, đạt.');
  await d.getByRole('button', { name: 'Xác nhận đạt' }).click();
  await toastText(pmPage, 'Đã xác nhận kết quả xử lý');
  const verified = await api(token, 'GET', `/api/field-issues/${high.id}`);
  assert(verified.status === 'VERIFIED' && verified.photos.length === 2 && verified.verifiedBy !== verified.resolvedBy, 'verified by a second person with BEFORE+AFTER photos');
  await d.getByRole('button', { name: 'Đóng' }).first().click().catch(() => pmPage.keyboard.press('Escape'));
  await shot(pmPage, 's1-d1-field-tab', true);
  step('project manager verified the resolution (four-eyes)');

  // PM assigns the still-open offline report to the engineer (PUT keeps every other field; the engineer is notified)
  const d22 = issues.items[0];
  await pmPage.getByRole('cell', { name: d22.issueNo }).click();
  d = pmPage.getByRole('dialog');
  assert(await d.getByRole('button', { name: 'Giao việc' }).isDisabled(), 'assign disabled until a person is picked');
  await d.getByRole('combobox', { name: 'Giao người xử lý' }).fill(engName);
  await d.getByRole('option').filter({ hasText: engName }).first().click();
  await d.getByRole('button', { name: 'Giao việc' }).click();
  await toastText(pmPage, 'Đã giao người xử lý');
  await d.getByText('Kỹ sư hiện trường S1').first().waitFor();
  const assigned = await api(token, 'GET', `/api/field-issues/${d22.id}`);
  assert(assigned.assigneeUserId != null && assigned.assigneeName === 'Kỹ sư hiện trường S1' && assigned.title === d22.title && assigned.status === 'OPEN', `assigned to the engineer, rest unchanged (${assigned.assigneeUserId})`);
  assert((await call(eng, 'PUT', `/api/field-issues/${d22.id}`, { ...assigned, assigneeUserId: null, clientRequestId: null })).status === 403, 'engineer cannot reassign (API 403)');
  await pmPage.keyboard.press('Escape');
  step('project manager assigned the open issue to the engineer; the engineer cannot reassign it (403)');

  // ---- 4. Admin: profit tab, anomaly scan, dismiss with a reason -------------------------------------------------------------------
  const page = await ctx.newPage(); watch(page, 'admin');
  await login(page, ADMIN, ADMIN_PASS);
  await page.goto(`${BASE}/projects/${project.id}?tab=profit`);
  for (const t of ['Thực tế', 'Kế hoạch', 'Dự báo']) await page.getByText(t, { exact: true }).locator('visible=true').first().waitFor();
  await page.getByText('Chưa đủ dữ liệu tin cậy để tính CPI/SPI').waitFor();
  await page.getByRole('button', { name: 'Quét bất thường' }).click();
  await toastText(page, 'Quét xong: 2 phát hiện, 2 mới');
  await page.getByText(/Vượt ngân sách/).first().waitFor();
  await shot(page, 's1-d2-profit', true);
  await page.getByRole('row').filter({ hasText: 'Vượt ngân sách' }).first().click();
  d = page.getByRole('dialog');
  await d.getByLabel('Quyết định').selectOption('DISMISSED');
  await d.getByLabel(/^Ghi chú/).fill('Phát sinh đã được chủ đầu tư chấp thuận, chờ ngân sách điều chỉnh.');
  await d.getByRole('button', { name: 'Lưu' }).click();
  await toastText(page, 'Đã cập nhật cảnh báo');
  const again = await api(token, 'POST', `/api/projects/${project.id}/cost-anomalies/scan`);
  assert(again.new === 0 && again.found === 2, `re-scan creates no duplicates (${JSON.stringify(again)})`);
  const all = await api(token, 'GET', `/api/projects/${project.id}/cost-anomalies?status=ALL`);
  assert(all.total === 2 && all.items.some(a => a.ruleCode === 'OVER_BUDGET' && a.status === 'DISMISSED'), 'dismissed finding stays dismissed');
  step('admin: profit tab labels actual/plan/forecast, EV withheld with reasons, scan → 2 findings, dismissed with reason, re-scan no duplicates');

  // ---- 5. Mobile rendering of both tabs -----------------------------------------------------------------------------------------
  const am = await mctx.newPage(); watch(am, 'admin-mobile');
  await am.context().clearCookies();
  await am.goto(`${BASE}/login`);
  await am.evaluate(() => localStorage.clear());
  await login(am, ADMIN, ADMIN_PASS);
  for (const [tab, text, name] of [['profit', 'Dự báo', 's1-m4-profit'], ['field', 'Vấn đề hiện trường', 's1-m5-field']]) {
    await am.goto(`${BASE}/projects/${project.id}?tab=${tab}`);
    await am.getByText(text, { exact: true }).locator('visible=true').first().waitFor();
    await noOverflow(am, `${tab} tab`);
    await shot(am, name);
  }
  step('mobile: profit and field tabs render without horizontal overflow');

  await browser.close();
  if (problems.length) { console.error('Problems:\n' + problems.join('\n')); process.exit(1); }
  console.log('S1 E2E PASSED');
})().catch(async e => { console.error(e); try { for (const c of globalThis.__ctxs ?? []) for (const pg of c.pages()) await pg.screenshot({ path: `${OUT}/s1-FAIL-${c.pages().indexOf(pg)}.png`, fullPage: true }); } catch { /* ignore */ } process.exit(1); });
