/*
 * Transfer between a VND and a USD account (V058, mua ngoại tệ) against a running stack (API + web). No mocks.
 *   BASE_URL=http://localhost:5173 TENANT=DEMO ADMIN_USER=admin ADMIN_PASS=... node e2e/cash-fx-transfer.e2e.cjs
 * Setup (API): a VND bank account (10.000.000) and a USD account (0), both new. UI: other payment → transfer → choosing the USD account shows
 * "Số tiền nhận (USD)" → required in the form → 3 decimals refused → saved → the detail shows the amount received → balances moved in each
 * currency → the form on a phone. The voucher is cancelled at the end (balances back); the two test accounts stay (closed accounts keep history).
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
  const mk = (code, currencyCode, opening) => api(token, 'POST', '/api/bank-accounts', {
    accountType: 'BANK', accountCode: code, bankName: 'Vietcombank', bankBranch: null, accountNo: `${currencyCode}${run}`,
    accountName: `Công ty E2E ${currencyCode}`, currencyCode, openingBalance: opening, openingDate: '2026-01-01', minimumBalance: 0,
  });
  const vnd = await mk(`FXV${run}`, 'VND', 10_000_000);
  const usd = await mk(`FXU${run}`, 'USD', 0);
  const balance = async id => (await api(token, 'GET', `/api/bank-accounts/${id}`)).balance;
  step(`setup: ${vnd.accountCode} (10.000.000 VND), ${usd.accountCode} (0 USD)`);

  const browser = await chromium.launch();
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, locale: 'vi-VN', deviceScaleFactor: 2 });
  const page = await ctx.newPage(); watch(page, 'desktop');
  await login(page);

  await page.goto(`${BASE}/cash-vouchers`);
  await page.getByRole('button', { name: 'Lập phiếu chi' }).click();
  const d = page.getByRole('dialog', { name: 'Lập phiếu chi khác' });
  await d.getByLabel('Nội dung').selectOption('TRANSFER');
  await d.getByLabel('Tài khoản / quỹ chi tiền').locator(`option[value="${vnd.id}"]`).waitFor({ state: 'attached' });
  await d.getByLabel('Tài khoản / quỹ chi tiền').selectOption(String(vnd.id));
  await d.getByLabel('Chuyển đến tài khoản / quỹ').selectOption(String(usd.id));
  await d.getByLabel('Số tiền nhận (USD)').waitFor();
  await d.getByLabel('Số tiền chuyển đi (VND)').fill('2540000');
  await d.getByLabel('Diễn giải').fill('Mua ngoại tệ thanh toán nhập khẩu');
  await d.getByRole('button', { name: 'Ghi sổ' }).click();
  await d.getByText('Nhập số tiền nhận (USD).').waitFor();
  await d.getByLabel('Số tiền nhận (USD)').fill('100,123');
  await d.getByRole('button', { name: 'Ghi sổ' }).click();
  await d.getByText('Số tiền nhận tối đa 2 chữ số thập phân.').waitFor();
  step('form: choosing a USD account asks for the amount received; required, at most 2 decimals');

  await d.getByLabel('Số tiền nhận (USD)').fill('100,5');
  await shot(page, 'fxt-01-form');
  await d.getByRole('button', { name: 'Ghi sổ' }).click();
  await page.getByText('Đã ghi chuyển tiền nội bộ.').waitFor();
  await page.getByRole('heading', { name: /^Chuyển tiền nội bộ PCK-/ }).waitFor();
  await page.getByText('Số tiền nhận').waitFor();
  const voucherId = page.url().split('/').pop();
  assert(await balance(vnd.id) === 7_460_000, 'VND account paid 2.540.000');
  assert(await balance(usd.id) === 100.5, 'USD account received 100,50');
  await shot(page, 'fxt-02-detail', true);
  step('saved: OUT 2.540.000 VND, IN 100,50 USD; the detail shows the amount received');

  const phone = await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' });
  const pp = await phone.newPage(); watch(pp, 'phone');
  await login(pp);
  await pp.goto(`${BASE}/cash-vouchers/${voucherId}`);
  await pp.getByText('Số tiền nhận').waitFor();
  const overflow = await pp.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
  assert(overflow <= 1, `no horizontal scroll on a phone (${overflow}px)`);
  await shot(pp, 'fxt-03-phone', true);
  step('phone: detail readable, no horizontal scroll');

  await api(token, 'POST', `/api/cash-vouchers/${voucherId}/cancel`, { reason: 'E2E dọn dữ liệu' });
  assert(await balance(vnd.id) === 10_000_000 && await balance(usd.id) === 0, 'cancel gives both balances back');
  step('cleanup: voucher cancelled, balances restored');

  await browser.close();
  if (problems.length) { console.error(problems.join('\n')); process.exit(1); }
  console.log('PASS');
})().catch(e => { console.error(e); console.error(problems.join('\n')); process.exit(1); });
