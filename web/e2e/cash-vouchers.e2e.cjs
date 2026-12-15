/*
 * Other receipt / payment vouchers ("phiếu thu / chi khác", V042) against a running stack (API + web). No mocks.
 *   BASE_URL=http://localhost:5173 TENANT=DEMO ADMIN_USER=admin ADMIN_PASS=... node e2e/cash-vouchers.e2e.cjs
 * Setup (API): a bank account and a cash fund. UI: entry from the bank page → validation → internal transfer bank → cash (two transactions) →
 * cash salary above the fund balance refused, then posted → print (mẫu 02-TT) → other receipt from the account page → cancel → balances restored.
 * Desktop + mobile.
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
  const mk = (type, code, opening) => api(token, 'POST', '/api/bank-accounts', {
    accountType: type, accountCode: code, bankName: type === 'BANK' ? 'Vietcombank' : null, bankBranch: null, accountNo: type === 'BANK' ? `0071${run}` : null,
    accountName: type === 'BANK' ? 'Công ty E2E' : 'Quỹ tiền mặt E2E', currencyCode: 'VND', openingBalance: opening, openingDate: '2026-01-01', minimumBalance: 0,
  });
  const bank = await mk('BANK', `CVB${run}`, 5_000_000);
  const cash = await mk('CASH', `CVQ${run}`, 0);
  const balance = async id => (await api(token, 'GET', `/api/bank-accounts/${id}`)).balance;
  step(`setup: bank ${bank.accountCode} (5.000.000) and cash fund ${cash.accountCode} (0)`);

  const browser = await chromium.launch();
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, locale: 'vi-VN', deviceScaleFactor: 2 });
  const page = await ctx.newPage(); watch(page, 'desktop');
  await login(page);

  // ---- 1. entry point + validation ----------------------------------------------------------------------------------------------
  await page.goto(`${BASE}/bank-accounts`);
  await page.getByRole('button', { name: 'Phiếu thu / chi khác' }).click();
  await page.getByRole('heading', { name: 'Phiếu thu / chi khác' }).waitFor();
  await page.getByRole('button', { name: 'Lập phiếu chi' }).click();
  let d = page.getByRole('dialog', { name: 'Lập phiếu chi khác' });
  await d.getByRole('button', { name: 'Ghi sổ' }).click();
  await d.getByText('Chọn nội dung thu / chi.').waitFor();
  await d.getByText('Nhập diễn giải.').waitFor();
  step('form: nothing posted without category, account, amount and description');

  // ---- 2. cash withdrawn from the bank into the cash fund ------------------------------------------------------------------------
  await d.getByLabel('Nội dung').selectOption('TRANSFER');
  await d.getByLabel('Tài khoản / quỹ chi tiền').selectOption(String(bank.id));
  await d.getByLabel('Chuyển đến tài khoản / quỹ').selectOption(String(cash.id));
  await d.getByLabel('Số tiền').fill('2000000');
  await d.getByLabel('Diễn giải').fill('Rút tiền mặt về quỹ văn phòng');
  await shot(page, 'cv-01-transfer-form');
  await d.getByRole('button', { name: 'Ghi sổ' }).click();
  await page.getByText('Đã ghi chuyển tiền nội bộ.').waitFor();
  await page.getByRole('heading', { name: /^Chuyển tiền nội bộ PCK-/ }).waitFor();
  const transferUrl = page.url();
  assert(await balance(bank.id) === 3_000_000 && await balance(cash.id) === 2_000_000, 'transfer moved the money once');
  await page.getByText('Chưa đối chiếu sao kê').first().waitFor();
  await shot(page, 'cv-02-transfer-detail', true);
  step('internal transfer: one PCK voucher, OUT on the bank + IN on the cash fund');

  // ---- 3. salary paid in cash: above the balance is refused in the form ----------------------------------------------------------
  await page.goto(`${BASE}/cash-vouchers`);
  await page.getByRole('button', { name: 'Lập phiếu chi' }).click();
  d = page.getByRole('dialog', { name: 'Lập phiếu chi khác' });
  await d.getByLabel('Nội dung').selectOption('SALARY');
  await d.getByLabel('Tài khoản / quỹ chi tiền').selectOption(String(cash.id));
  await d.getByLabel('Người nhận tiền').fill('Nguyễn Văn Bảo');
  await d.getByLabel('Số tiền').fill('3000000');
  await d.getByLabel('Diễn giải').fill('Lương bảo vệ tháng');
  await d.getByLabel('Kèm theo chứng từ gốc').fill('1 bảng lương');
  await d.getByRole('button', { name: 'Ghi sổ' }).click();
  await d.getByText(/Vượt số dư tài khoản/).waitFor();
  await d.getByLabel('Số tiền').fill('1500000');
  await d.getByRole('button', { name: 'Ghi sổ' }).click();
  await page.getByText('Đã lập phiếu chi khác.').waitFor();
  await page.getByRole('heading', { name: /^Phiếu chi PCK-/ }).waitFor();
  const salaryUrl = page.url();
  const salaryNo = (await page.getByRole('heading', { level: 1 }).first().innerText()).replace('Phiếu chi ', '').trim();
  assert(await balance(cash.id) === 500_000, 'salary paid from the cash fund');
  step('cash payment: amount above the fund balance refused in the form; posted with payee and attachments');

  // ---- 4. print (mẫu 02-TT) -------------------------------------------------------------------------------------------------------
  const id = salaryUrl.split('/').pop();
  const pp = await ctx.newPage(); watch(pp, 'print');
  await pp.goto(`${BASE}/print/cash-vouchers/${id}`);
  await pp.getByRole('heading', { name: 'Phiếu chi' }).waitFor();
  await pp.getByText('Mẫu số 02 – TT').waitFor();
  await pp.getByText('Một triệu năm trăm nghìn đồng', { exact: false }).waitFor();
  await pp.getByText('1 bảng lương').waitFor();
  await shot(pp, 'cv-03-print', true);
  await pp.close();
  step('print: payment voucher (mẫu 02-TT) with amount in words, payee and attachments');

  // ---- 5. the voucher shows on the account; interest received; list totals ----------------------------------------------------------
  await page.goto(`${BASE}/bank-accounts/${cash.id}`);
  await page.getByRole('link', { name: salaryNo }).first().waitFor();
  await page.getByRole('button', { name: 'Lập phiếu thu / chi khác' }).click();
  d = page.getByRole('dialog', { name: 'Lập phiếu chi khác' });
  await d.getByLabel('Loại chứng từ').selectOption('IN');
  d = page.getByRole('dialog', { name: 'Lập phiếu thu khác' });
  await d.getByLabel('Tài khoản / quỹ nhận tiền').locator(`option[value="${cash.id}"]`).waitFor({ state: 'attached' }); // the account list loads after the dialog opens
  assert(await d.getByLabel('Tài khoản / quỹ nhận tiền').inputValue() === String(cash.id), 'account preselected from the account page');
  await d.getByLabel('Nội dung').selectOption('OTHER_IN');
  await d.getByLabel('Người nộp tiền').fill('Trần Thị Hoa');
  await d.getByLabel('Số tiền').fill('200000');
  await d.getByLabel('Diễn giải').fill('Hoàn tạm ứng công tác phí thừa');
  await d.getByRole('button', { name: 'Ghi sổ' }).click();
  await page.getByText('Đã lập phiếu thu khác.').waitFor();
  await page.getByRole('heading', { name: /^Phiếu thu PTK-/ }).waitFor();
  assert(await balance(cash.id) === 700_000, 'receipt into the cash fund');
  await page.goto(`${BASE}/cash-vouchers?bankAccountId=${cash.id}`);
  await page.getByText('3 phiếu').waitFor();
  await shot(page, 'cv-04-list');
  step('account page: voucher linked from the transaction list; other receipt (PTK) recorded from it; list filtered by account');

  // ---- 6. cancel: salary first, then the transfer – balances back ---------------------------------------------------------------------
  for (const url of [salaryUrl, transferUrl]) {
    await page.goto(url);
    await page.getByRole('button', { name: 'Hủy chứng từ' }).click();
    const c = page.getByRole('dialog', { name: 'Hủy chứng từ' });
    await c.getByLabel('Lý do').fill('Ghi nhầm (E2E)');
    await c.getByRole('button', { name: 'Hủy chứng từ' }).click();
    await page.getByText('Đã hủy chứng từ.').waitFor();
    await page.getByText(/Chứng từ đã hủy: Ghi nhầm/).waitFor();
  }
  assert(await balance(bank.id) === 5_000_000 && await balance(cash.id) === 200_000, 'cancelling gave the money back');
  step('cancel with a reason: transactions voided, balances restored');

  // ---- 7. mobile ------------------------------------------------------------------------------------------------------------------------
  const mctx = await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' });
  const mp = await mctx.newPage(); watch(mp, 'mobile');
  await login(mp);
  for (const url of [`/cash-vouchers?bankAccountId=${cash.id}`, new URL(salaryUrl).pathname]) {
    await mp.goto(BASE + url);
    await mp.getByRole('heading', { level: 1 }).first().waitFor();
    await mp.waitForLoadState('networkidle');
    const overflow = (await mp.evaluate(() => document.documentElement.scrollWidth)) - mp.viewportSize().width;
    assert(overflow <= 1, `mobile ${url}: no horizontal overflow (got ${overflow}px)`);
  }
  await mp.goto(`${BASE}/cash-vouchers`);
  await mp.getByRole('button', { name: 'Lập phiếu chi' }).click();
  const md = mp.getByRole('dialog', { name: 'Lập phiếu chi khác' });
  await md.getByLabel('Nội dung').selectOption('TRANSFER');
  await md.getByLabel('Chuyển đến tài khoản / quỹ').waitFor();
  const dOverflow = (await mp.evaluate(() => document.documentElement.scrollWidth)) - mp.viewportSize().width;
  assert(dOverflow <= 1, `mobile form: no horizontal overflow (got ${dOverflow}px)`);
  await shot(mp, 'cv-05-mobile-form');
  step('mobile: list, detail and form without page overflow');

  await browser.close();
  if (expected.length) problems.push(`expected refusals not seen: ${expected.join(', ')}`);
  if (problems.length) { console.error(problems.join('\n')); process.exit(1); }
  console.log('CASH VOUCHERS E2E PASSED');
})().catch(e => { console.error(e); console.error(problems.join('\n')); process.exit(1); });
