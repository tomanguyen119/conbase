/*
 * Period-end closing and financial statements (V054) against a running stack (API + web). No mocks.
 *   BASE_URL=http://localhost:5173 TENANT=DEMO ADMIN_USER=admin ADMIN_PASS=... node e2e/gl-closing.e2e.cjs
 * Setup (API): the TT99 chart is (re)seeded so the closing roles are mapped.
 * UI: roles tab shows the closing roles → B01 balanced (270 = 440), B02, B03 (70 = ledger cash), CSV download, print page → closing preview
 * (entries listed) → post the closing → B01 has no unclosed-result warning → cancel the closing with a reason (books as before) → closing page on a phone.
 * The closing is cancelled at the end, so the demo data keeps its balances (only the entry and its reversal remain in the journal).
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
fs.mkdirSync(OUT, { recursive: true });

const problems = [];
/** 4xx answers the test provokes on purpose ("METHOD path status"), each allowed once; any other 4xx/5xx fails the run. */
const expected = [];
function watch(page, tag) {
  page.on('console', m => { if (m.type() === 'error' && !/status of 4\d\d/.test(m.text())) problems.push(`[${tag}] console: ${m.text()}`); });
  page.on('pageerror', e => problems.push(`[${tag}] pageerror: ${e.message}`));
  page.on('response', r => {
    if (r.status() >= 500) problems.push(`[${tag}] ${r.status()} ${r.url()}`);
    else if (r.status() >= 400 && r.url().includes('/api/')) {
      const key = `${r.request().method()} ${new URL(r.url()).pathname} ${r.status()}`;
      const i = expected.indexOf(key);
      if (i >= 0) expected.splice(i, 1); else problems.push(`[${tag}] unexpected ${key}`);
    }
  });
}
const step = s => console.log(`✔ ${s}`);
const shot = (p, name, full = false) => p.screenshot({ path: `${OUT}/${name}.png`, fullPage: full });
const assert = (c, msg) => { if (!c) throw new Error(`ASSERT: ${msg}`); };
async function login(page) {
  await page.goto(`${BASE}/login`);
  await page.getByLabel('Mã doanh nghiệp').fill(TENANT);
  await page.getByLabel('Tên đăng nhập').fill(ADMIN);
  await page.getByLabel(/^Mật khẩu\*?$/).fill(ADMIN_PASS);
  await page.getByRole('button', { name: 'Đăng nhập' }).click();
  await page.getByRole('heading', { name: 'Bảng điều khiển' }).waitFor();
}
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


(async () => {
  const token = await loginApi(ADMIN, ADMIN_PASS);
  const t = new Date(Date.now() + 7 * 3600_000);
  const monthEnd = new Date(Date.UTC(t.getUTCFullYear(), t.getUTCMonth(), 0)).toISOString().slice(0, 10); // last day of the previous month
  const yearStart = `${monthEnd.slice(0, 4)}-01-01`;
  await api(token, 'POST', '/api/gl/accounts/seed', {});
  const pre = await api(token, 'POST', '/api/gl/closings/preview', { to: monthEnd });
  assert(pre.blockers.length === 0 && pre.entries.length > 0, `demo data can be closed at ${monthEnd}: ${JSON.stringify(pre.blockers)}`);
  step(`setup: closing roles mapped, ${pre.entries.length} closing entries possible at ${monthEnd}`);

  const browser = await chromium.launch();
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, deviceScaleFactor: 1, locale: 'vi-VN', acceptDownloads: true });
  const page = await ctx.newPage(); watch(page, 'desktop');
  try {
    await login(page);

    // ---- closing roles appear on the role mapping tab
    await page.goto(`${BASE}/gl/setup?tab=roles`);
    await page.getByRole('cell', { name: /Xác định kết quả kinh doanh/ }).first().waitFor();
    assert(await page.getByText('Kết chuyển', { exact: true }).count() >= 6, 'six closing roles marked');
    step('closing roles listed on the role mapping tab');

    // ---- B01 / B02 / B03
    await page.goto(`${BASE}/gl/statements?form=b01&asOf=${monthEnd}`);
    await page.getByRole('heading', { name: 'Báo cáo tài chính' }).waitFor();
    const checks = page.getByRole('list', { name: 'Kiểm tra số liệu' });
    await checks.getByText(/Tổng tài sản \(270\) = Tổng nguồn vốn \(440\) – cuối kỳ/).waitFor();
    assert(await checks.getByText('Không đạt:').count() === 0, 'B01 checks pass');
    await page.getByRole('rowheader', { name: 'TỔNG CỘNG TÀI SẢN' }).waitFor();
    await page.getByRole('status').filter({ hasText: 'chưa kết chuyển' }).waitFor(); // the warning, not the 421b source column
    await shot(page, 'fs-01-b01', true);
    const rc = page.locator('details').filter({ hasText: 'Phân loại dài hạn' });
    if (!(await rc.evaluate(el => el.open))) await rc.locator('summary').click();
    await rc.getByText(/Sổ cái không biết thời hạn/).waitFor();
    step('B01 long-term reclassification panel shown');
    step('B01 balanced (270 = 440) with the unclosed-result warning');

    await page.getByRole('tab', { name: /B02-DN/ }).click();
    await page.getByRole('rowheader', { name: /Lợi nhuận sau thuế thu nhập doanh nghiệp/ }).waitFor();
    await page.getByLabel('Kỳ báo cáo').selectOption({ label: `Năm ${monthEnd.slice(0, 4)}` });
    await page.waitForURL(/from=\d{4}-01-01&to=\d{4}-12-31|to=\d{4}-12-31/);
    const [dl] = await Promise.all([page.waitForEvent('download'), page.getByRole('button', { name: 'Tải CSV' }).click()]);
    assert(/^B02-DN_\d{8}-\d{8}\.csv$/.test(dl.suggestedFilename()), `csv name ${dl.suggestedFilename()}`);
    await shot(page, 'fs-02-b02', true);
    step(`B02 for the year; CSV ${dl.suggestedFilename()}`);

    await page.goto(`${BASE}/gl/statements?form=b03&from=${yearStart}&to=${monthEnd}`);
    const checks3 = page.getByRole('list', { name: 'Kiểm tra số liệu' });
    await checks3.getByText(/Tiền cuối kỳ \(70\) = số dư tiền trên sổ cái – kỳ này/).waitFor();
    assert(await checks3.getByText('Không đạt:').count() === 0, 'B03 checks pass');
    await shot(page, 'fs-03-b03', true);
    const [print] = await Promise.all([ctx.waitForEvent('page'), page.getByRole('link', { name: /^In/ }).click()]);
    watch(print, 'print');
    await print.getByRole('heading', { name: /BÁO CÁO LƯU CHUYỂN TIỀN TỆ/ }).waitFor();
    await print.getByText('Người đại diện theo pháp luật').waitFor();
    await shot(print, 'fs-04-b03-print', true);
    await print.close();
    step('B03 (70 = ledger cash) and its print page');

    // ---- closing: preview, post, check, cancel
    await page.goto(`${BASE}/gl/closing`);
    await page.getByRole('heading', { name: 'Kết chuyển cuối kỳ' }).waitFor();
    await page.getByLabel(/Ngày kết chuyển/).fill(monthEnd);
    await page.getByRole('button', { name: 'Xem trước' }).click();
    await page.getByRole('heading', { name: /Bút toán sẽ ghi \(\d+\)/ }).waitFor();
    await page.getByText('Kết chuyển doanh thu, chi phí', { exact: true }).waitFor();
    await shot(page, 'fs-05-closing-preview', true);
    await page.getByRole('button', { name: 'Ghi kết chuyển' }).click();
    await page.getByRole('dialog').getByRole('button', { name: 'Ghi kết chuyển' }).click();
    await page.getByText(/Đã kết chuyển đến/).waitFor({ timeout: 60000 });
    const closings = await api(token, 'GET', '/api/gl/closings');
    const mine = closings.find(c => c.status === 'POSTED' && c.periodTo === monthEnd && c.canCancel);
    assert(mine, 'closing posted and cancellable');
    step(`closing posted: ${mine.entryCount} entries, net profit ${mine.netProfit}`);

    await page.goto(`${BASE}/gl/statements?form=b01&asOf=${monthEnd}`);
    await page.getByRole('list', { name: 'Kiểm tra số liệu' }).getByText(/– cuối kỳ/).waitFor();
    assert(await page.getByRole('status').filter({ hasText: 'chưa kết chuyển' }).count() === 0, 'no unclosed results after closing');
    assert(await page.getByRole('list', { name: 'Kiểm tra số liệu' }).getByText('Không đạt:').count() === 0, 'B01 still balanced');
    step('B01 after closing: balanced, no unclosed results');

    await page.goto(`${BASE}/gl/closing`);
    await page.getByRole('button', { name: `Hủy kết chuyển đến ${monthEnd.split('-').reverse().join('/')}` }).click();
    const dlg = page.getByRole('dialog');
    await dlg.getByLabel(/Lý do hủy/).fill('Kiểm thử E2E');
    await dlg.getByRole('button', { name: 'Hủy kết chuyển' }).click();
    await page.getByText('Đã hủy kết chuyển.').waitFor();
    await page.getByText('Hủy: Kiểm thử E2E', { exact: false }).first().waitFor();
    await shot(page, 'fs-06-closing-cancelled', true);
    const after = await api(token, 'GET', `/api/gl/statements/b01?asOf=${monthEnd}`);
    assert(after.warnings.some(w => w.includes('chưa kết chuyển')), 'results unclosed again after cancelling');
    step('closing cancelled with a reason; results unclosed again');

    // ---- phone
    const phone = await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' });
    const m = await phone.newPage(); watch(m, 'mobile');
    await login(m);
    await m.goto(`${BASE}/gl/statements?form=b02&from=${yearStart}&to=${monthEnd}`);
    await m.getByRole('heading', { name: 'Báo cáo tài chính' }).waitFor();
    await m.getByRole('rowheader', { name: /Doanh thu bán hàng và cung cấp dịch vụ/ }).first().waitFor();
    await shot(m, 'fs-07-mobile');
    await phone.close();
    step('statements on a phone');
  } catch (e) {
    await shot(page, 'fs-error', true).catch(() => {});
    problems.push(String(e && e.stack || e));
  } finally {
    await browser.close();
  }
  if (expected.length) problems.push(`expected errors not seen: ${expected.join(', ')}`);
  if (problems.length) { console.error('✘ problems:\n' + problems.join('\n')); process.exit(1); }
  console.log('✔ closing & statements E2E passed');
})().catch(e => { console.error(e); process.exit(1); });
