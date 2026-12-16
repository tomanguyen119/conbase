/*
 * Exchange rates and foreign-currency balances (V057) against a running stack (API + web). No mocks.
 *   BASE_URL=http://localhost:5173 TENANT=DEMO ADMIN_USER=admin ADMIN_PASS=... node e2e/gl-fx.e2e.cjs
 * UI: menu entry → page loads → client-side check refuses rate 0 → save a USD rate on an old date (2001, outside any demo data)
 *   → it shows in the rate list → server refuses a rate with 7 decimals → delete the rate (confirm) → page on a phone.
 * The rate is deleted at the end, so the demo data is unchanged.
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
  const DAY = '2001-01-02';
  const pre = await api(token, 'GET', `/api/gl/fx?asOf=${DAY}`);
  assert(pre.currencies.some(c => c.code === 'USD' && !c.isBase), 'USD is a foreign currency');
  for (const r of pre.rates.filter(x => x.rateDate === DAY)) await api(token, 'DELETE', `/api/gl/fx/rates/${r.id}`); // leftovers of a failed run
  // server-side validation (API): 7 decimals refused
  const bad = await call(token, 'PUT', '/api/gl/fx/rates', { currencyCode: 'USD', rateDate: DAY, rate: 25000.1234567 });
  assert(bad.status === 400, `rate with 7 decimals refused (${bad.status})`);
  const base = await call(token, 'PUT', '/api/gl/fx/rates', { currencyCode: 'VND', rateDate: DAY, rate: 1 });
  assert(base.status === 400, `rate of the base currency refused (${base.status})`);
  step('API refuses a rate with 7 decimals and a rate for VND');

  const browser = await chromium.launch();
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, deviceScaleFactor: 1, locale: 'vi-VN', acceptDownloads: true });
  const page = await ctx.newPage(); watch(page, 'desktop');
  try {
    await login(page);
    await page.getByRole('button', { name: /Sổ sách kế toán/i }).first().click();
    await page.getByRole('link', { name: 'Tỷ giá & ngoại tệ' }).first().click();
    await page.getByRole('heading', { name: 'Tỷ giá & số dư ngoại tệ' }).waitFor();
    step('menu entry opens the exchange-rate page');

    await page.getByLabel(/^Ngày áp dụng/).fill(DAY);
    await page.getByLabel(/^Tỷ giá/).fill('0');
    await page.getByRole('button', { name: 'Lưu tỷ giá' }).click();
    await page.getByText('Chọn loại tiền, ngày và nhập tỷ giá dương.').waitFor();
    step('rate 0 refused on the form');

    await page.getByLabel(/^Loại tiền/).last().selectOption('USD');
    await page.getByLabel(/^Tỷ giá/).fill('16.000,5');
    await page.getByLabel(/^Ghi chú/).fill(`E2E ${run}`);
    await page.getByRole('button', { name: 'Lưu tỷ giá' }).click();
    await page.getByText('Đã lưu tỷ giá USD ngày 02/01/2001.').waitFor();
    const del = page.getByRole('button', { name: 'Xóa tỷ giá USD ngày 02/01/2001' });
    await del.waitFor();
    await page.getByRole('cell', { name: `E2E ${run}` }).waitFor();
    const saved = (await api(token, 'GET', `/api/gl/fx?asOf=${DAY}`)).rates.find(r => r.rateDate === DAY && r.currencyCode === 'USD');
    assert(saved && saved.rate === 16000.5, `rate stored as 16000.5 (${saved && saved.rate})`);
    await shot(page, 'fx-01-rate-saved', true);
    step('USD rate saved (16.000,5) and listed');

    await del.click();
    await page.getByRole('dialog').getByRole('button', { name: 'Xóa tỷ giá' }).click();
    await page.getByText('Đã xóa tỷ giá.').waitFor();
    await del.waitFor({ state: 'detached' });
    const after = (await api(token, 'GET', `/api/gl/fx?asOf=${DAY}`)).rates.filter(r => r.rateDate === DAY);
    assert(after.length === 0, 'rate deleted');
    step('rate deleted after confirmation');

    // ---- phone
    const phone = await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' });
    const m = await phone.newPage(); watch(m, 'mobile');
    await login(m);
    await m.goto(`${BASE}/gl/fx`);
    await m.getByRole('heading', { name: 'Tỷ giá & số dư ngoại tệ' }).waitFor();
    await m.getByRole('button', { name: 'Lưu tỷ giá' }).waitFor();
    await shot(m, 'fx-02-mobile');
    await phone.close();
    step('exchange-rate page on a phone');
  } catch (e) {
    await shot(page, 'fx-error', true).catch(() => {});
    problems.push(String(e && e.stack || e));
  } finally {
    await browser.close();
  }
  if (expected.length) problems.push(`expected errors not seen: ${expected.join(', ')}`);
  if (problems.length) { console.error('✘ problems:\n' + problems.join('\n')); process.exit(1); }
  console.log('✔ exchange rates E2E passed');
})().catch(e => { console.error(e); process.exit(1); });
