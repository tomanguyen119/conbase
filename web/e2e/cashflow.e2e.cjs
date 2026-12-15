/*
 * S3 end-to-end flow (Cashflow & Financing Intelligence) against a running stack (API + web):
 *   BASE_URL=http://localhost:5173 TENANT=DEMO ADMIN_USER=admin ADMIN_PASS=... node e2e/cashflow.e2e.cjs
 * A NEW company (clean slate, no sample data): the forecast says it cannot know the opening balance and refuses to show a funding gap.
 * After a bank account (100 M, minimum 20 M) the accountant enters an expected tax payment of 150 M in the UI → the forecast shows the
 * funding gap 70 M with the first shortfall date. A scenario "phát sinh 10 M" built in the UI raises the gap to 80 M in the comparison;
 * the base plan is unchanged. A VIEWER sees the forecast but no add/edit buttons, and the API refuses the write (403).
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
const NEW_PASS = 'S3#Cash2026x';
fs.mkdirSync(OUT, { recursive: true });

const problems = [];
function watch(page, tag) {
  page.on('console', m => {
    if (m.type() !== 'error' || /status of 4\d\d/.test(m.text())) return;
    problems.push(`[${tag}] console: ${m.text()}`);
  });
  page.on('response', r => {
    if (r.status() >= 400 && r.url().includes('/api/')) problems.push(`[${tag}] unexpected ${r.status()} ${r.request().method()} ${r.url()}`);
  });
  page.on('pageerror', e => problems.push(`[${tag}] pageerror: ${e.message}`));
}
// open a screen from the sidebar: groups may be closed, so go through the menu's own search box
async function menu(page, name) {
  await page.getByRole('searchbox', { name: 'Tìm chức năng' }).fill(name);
  await page.getByRole('region', { name: 'Kết quả tìm chức năng' }).getByRole('link', { name, exact: true }).click();
}
const step = s => console.log(`✔ ${s}`);
const shot = (p, name, full = false) => p.screenshot({ path: `${OUT}/${name}.png`, fullPage: full });
const assert = (c, msg) => { if (!c) throw new Error(`ASSERT: ${msg}`); };
const sleep = ms => new Promise(r => setTimeout(r, ms));
// dates as the server sees them (Asia/Ho_Chi_Minh)
const vnDay = (plus = 0) => new Date(Date.now() + 7 * 3600_000 + plus * 86400_000).toISOString().slice(0, 10);
const vnShow = iso => iso.split('-').reverse().join('/');

async function call(token, method, url, body, companyId, tries = 0) {
  const headers = { 'Content-Type': 'application/json', Authorization: `Bearer ${token}` };
  if (companyId) headers['X-Company-Id'] = String(companyId);
  const r = await fetch(BASE + url, { method, headers, body: body ? JSON.stringify(body) : undefined });
  if (r.status === 429 && tries < 3) { await sleep(Number(r.headers.get('retry-after') || 30) * 1000); return call(token, method, url, body, companyId, tries + 1); }
  return { status: r.status, json: await r.json().catch(() => null) };
}
async function api(token, method, url, body, companyId) {
  const { status, json } = await call(token, method, url, body, companyId);
  if (status >= 300) throw new Error(`${method} ${url} → ${status} ${JSON.stringify(json?.error)}`);
  return json.data;
}
const loginApi = async (user, pass) => (await api('', 'POST', '/api/auth/login', { tenantCode: TENANT, userName: user, password: pass })).accessToken;
async function login(page, user, pass, companyId) {
  await page.goto(`${BASE}/login`);
  await page.evaluate(id => localStorage.setItem('conbase.company', String(id)), companyId);
  await page.getByLabel('Mã doanh nghiệp').fill(TENANT);
  await page.getByLabel('Tên đăng nhập').fill(user);
  await page.getByLabel(/^Mật khẩu\*?$/).fill(pass);
  await page.getByRole('button', { name: 'Đăng nhập' }).click();
  await page.getByRole('heading', { name: 'Bảng điều khiển' }).locator('visible=true').first().waitFor();
}
async function toastText(page, text) { await page.getByRole('status').filter({ hasText: text }).first().waitFor({ timeout: 15000 }); }
async function noOverflow(p, where) {
  const overflow = (await p.evaluate(() => document.documentElement.scrollWidth)) - p.viewportSize().width;
  assert(overflow <= 1, `${where}: no horizontal overflow on mobile (got ${overflow}px)`);
}
const tab = (p, name) => p.getByRole('tab', { name: new RegExp(`^${name}`) }).click();

(async () => {
  const browser = await chromium.launch();
  globalThis.__ctxs = [];

  // ---- setup: a fresh company (no data at all) and a read-only user on it -------------------------------------------------------
  const token = await loginApi(ADMIN, ADMIN_PASS);
  const company = await api(token, 'POST', '/api/admin/companies', { companyCode: `CF${run}`, companyName: `Công ty dòng tiền ${run}`, baseCurrencyCode: 'VND' });
  const roles = await api(token, 'GET', '/api/admin/roles');
  const viewerName = `xem${run}`;
  const v = await api(token, 'POST', '/api/admin/users', { userName: viewerName, fullName: 'Người xem dòng tiền', email: `${viewerName}@example.vn`, phone: null, password: 'Temp#Pass12345', userType: 'INTERNAL', partnerId: null, departmentId: null, hrOnlineEmployeeRef: null, companyIds: [company.id] });
  await api(token, 'POST', `/api/admin/users/${v.id}/roles`, { roleId: roles.find(r => r.roleCode === 'VIEWER').id, scopeType: 'TENANT', companyId: null, branchId: null, departmentId: null, projectId: null, validFrom: null, validTo: null });
  const vt0 = await loginApi(viewerName, 'Temp#Pass12345');
  await api(vt0, 'POST', '/api/auth/change-password', { currentPassword: 'Temp#Pass12345', newPassword: NEW_PASS });
  step(`setup: new company ${company.companyCode} (empty), viewer ${viewerName}`);

  // ---- 1. Missing data: no invented balance, no funding gap, the reason is shown ---------------------------------------------------
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, locale: 'vi-VN' });
  globalThis.__ctxs.push(ctx);
  const page = await ctx.newPage(); watch(page, 'admin');
  await login(page, ADMIN, ADMIN_PASS, company.id);
  await menu(page, 'Dòng tiền');
  await page.getByRole('heading', { name: 'Dòng tiền', exact: true }).waitFor();
  const dash = page.getByTestId('cfo-dashboard');
  await dash.waitFor();
  assert((await dash.textContent()).includes('Chưa xác định'), 'dashboard: cash on hand unknown');
  assert((await page.getByTestId('data-gaps').textContent()).includes('số dư'), 'dashboard: missing opening balance stated');
  await shot(page, 's3-01-dashboard-empty', true);
  await tab(page, 'Dự báo');
  const summary = page.getByTestId('cf-summary');
  await summary.waitFor();
  const s0 = await summary.textContent();
  assert(s0.includes('Chưa xác định') && s0.includes('Không tính được'), `forecast: opening unknown and funding gap not computed (${s0})`);
  step('missing data: dashboard + forecast show "Chưa xác định"/"Không tính được" and list the data gap, no fake numbers');

  // ---- 2. Bank account (API, covered by P5 E2E) + expected tax payment entered in the UI -------------------------------------------
  await api(token, 'POST', '/api/bank-accounts', { accountCode: `TK${run}`, bankName: 'Vietcombank', bankBranch: 'CN Sài Gòn', accountNo: `0071${run}`, accountName: 'Công ty dòng tiền', currencyCode: 'VND', openingBalance: 100_000_000, openingDate: '2026-01-01', minimumBalance: 20_000_000 }, company.id);
  const due = vnDay(10);
  await tab(page, 'Khoản dự kiến');
  await page.getByRole('button', { name: 'Thêm khoản' }).click();
  const d = page.getByRole('dialog');
  await d.getByLabel('Nhóm').selectOption('TAX');
  await d.getByLabel(/^Nội dung/).fill('Thuế GTGT quý');
  await d.getByLabel(/^Số tiền/).fill('150000000');
  await d.getByLabel(/^Ngày dự kiến/).fill(due);
  await d.getByRole('button', { name: 'Lưu' }).click();
  await toastText(page, 'Đã lưu khoản dự kiến');
  await page.getByTestId('cf-items').getByText('Thuế GTGT quý').waitFor();
  await tab(page, 'Dự báo');
  await page.getByTestId('cf-summary').getByText(`Thiếu từ ${vnShow(due)}`).waitFor();
  const s1 = await page.getByTestId('cf-summary').textContent();
  assert(s1.includes('70.000.000') && s1.includes('100.000.000'), `funding gap 70 M from opening 100 M (${s1})`);
  assert((await page.getByTestId('cf-line').first().textContent()).includes('Đã xác nhận'), 'line labelled as user-confirmed');
  await shot(page, 's3-02-forecast-gap', true);
  const f = await api(token, 'GET', '/api/cashflow?horizonDays=90', null, company.id);
  assert(f.fundingGap === 70_000_000 && f.firstShortfallDate === due, `API agrees: gap ${f.fundingGap} on ${f.firstShortfallDate}`);
  step(`expected tax 150 M entered in the UI → funding gap 70.000.000 from ${vnShow(due)} (UI and API agree)`);

  // ---- 3. Scenario built in the UI, compared with the base plan --------------------------------------------------------------------
  await tab(page, 'Kịch bản');
  await page.getByRole('button', { name: 'Kịch bản mới' }).click();
  const sd = page.getByRole('dialog');
  await sd.getByLabel(/^Tên kịch bản/).fill('Phát sinh xử lý nền');
  await sd.getByLabel('Giả định').selectOption('EXTRA_COST');
  await sd.getByLabel('Số tiền').fill('10000000');
  await sd.getByLabel('Ngày chi').fill(vnDay(5));
  await sd.getByRole('button', { name: 'Lưu kịch bản' }).click();
  await toastText(page, 'Đã lưu kịch bản');
  await page.getByTestId('cf-scenarios').getByRole('button', { name: 'So sánh' }).click();
  const cmp = page.getByTestId('cf-compare');
  await cmp.getByText('80.000.000').first().waitFor();
  assert((await cmp.textContent()).includes('70.000.000'), 'comparison shows base gap 70 M next to scenario 80 M');
  await shot(page, 's3-03-scenario-compare', true);
  const base = await api(token, 'GET', '/api/cashflow?horizonDays=90', null, company.id);
  assert(base.fundingGap === 70_000_000, 'base forecast unchanged by the scenario');
  step('scenario "phát sinh 10 M" built in the UI: gap 70 M → 80 M in the comparison; base plan unchanged');

  await tab(page, 'Vốn lưu động');
  await page.getByTestId('cf-wc').waitFor();
  assert((await page.getByTestId('cf-wc').textContent()).includes('Chưa tính'), 'DSO/DPO withheld without enough accounting data');
  await tab(page, 'Ưu tiên thanh toán');
  await page.getByText('Gợi ý thứ tự thanh toán').waitFor();
  step('working capital withholds DSO/DPO; payment priority renders');

  // ---- 4. Viewer: sees, cannot change (UI hides, API refuses) ---------------------------------------------------------------------
  const vctx = await browser.newContext({ viewport: { width: 1280, height: 800 }, locale: 'vi-VN' });
  globalThis.__ctxs.push(vctx);
  const vp = await vctx.newPage(); watch(vp, 'viewer');
  await login(vp, viewerName, NEW_PASS, company.id);
  await vp.goto(`${BASE}/cashflow`);
  await vp.getByTestId('cfo-dashboard').waitFor();
  await tab(vp, 'Khoản dự kiến');
  await vp.getByTestId('cf-items').getByText('Thuế GTGT quý').waitFor();
  assert(await vp.getByRole('button', { name: 'Thêm khoản' }).count() === 0, 'viewer has no add button');
  assert(await vp.getByRole('button', { name: 'Sửa' }).count() === 0, 'viewer has no edit button');
  const vt = await loginApi(viewerName, NEW_PASS);
  const denied = await call(vt, 'POST', '/api/cashflow/items', { direction: 'OUT', category: 'TAX', description: 'x', amount: 1, startDate: vnDay(3) }, company.id);
  assert(denied.status === 403, `viewer write refused by the API (${denied.status})`);
  step('viewer: reads forecast and items; no add/edit in the UI; API returns 403 on write');

  // ---- 5. Mobile -----------------------------------------------------------------------------------------------------------------
  const mctx = await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' });
  globalThis.__ctxs.push(mctx);
  const m = await mctx.newPage(); watch(m, 'mobile');
  await login(m, ADMIN, ADMIN_PASS, company.id);
  await m.goto(`${BASE}/cashflow`);
  await m.getByTestId('cfo-dashboard').waitFor();
  await noOverflow(m, 'cashflow dashboard');
  await shot(m, 's3-m1-dashboard', true);
  await tab(m, 'Dự báo');
  await m.getByTestId('cf-summary').getByText('70.000.000', { exact: false }).first().waitFor();
  await noOverflow(m, 'cashflow forecast');
  await shot(m, 's3-m2-forecast', true);
  step('mobile: dashboard and forecast render without horizontal overflow');

  await browser.close();
  if (problems.length) { console.error('Problems:\n' + problems.join('\n')); process.exit(1); }
  console.log('S3 E2E PASSED');
})().catch(async e => { console.error(e); try { for (const c of globalThis.__ctxs ?? []) for (const pg of c.pages()) await pg.screenshot({ path: `${OUT}/s3-FAIL-${c.pages().indexOf(pg)}.png`, fullPage: true }); } catch { /* ignore */ } process.exit(1); });
