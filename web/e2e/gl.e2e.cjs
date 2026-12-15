/*
 * General ledger (V053) against a running stack (API + web). No mocks.
 *   BASE_URL=http://localhost:5173 TENANT=DEMO ADMIN_USER=admin ADMIN_PASS=... node e2e/gl.e2e.cjs
 * Setup (API): a bank account and an interest receipt (cash voucher).
 * UI: Thiết lập kế toán → (preview + enable when off, else "Định khoản ngay") → the voucher's automatic entry in Sổ nhật ký chung (Nợ 1121 / Có 515,
 * link to the voucher) → a manual entry (an unbalanced one is refused on the page) → its reversal → trial balance balanced → account ledger of the
 * bank account → reconciliation tab → journal on a phone.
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
  const today = new Date(Date.now() + 7 * 3600_000).toISOString().slice(0, 10);
  const bank = await api(token, 'POST', '/api/bank-accounts', { accountCode: `GL${run}`, bankName: 'Vietcombank', bankBranch: 'CN Hà Nội', accountNo: `0071${run}`, accountName: 'Công ty GL', currencyCode: 'VND', openingBalance: 0, openingDate: '2026-01-01', minimumBalance: 0 });
  const v = await api(token, 'POST', '/api/cash-vouchers', { direction: 'IN', category: 'INTEREST', bankAccountId: bank.id, targetAccountId: null, voucherDate: today, amount: 123_000,
    partnerId: null, personName: null, reference: null, description: `Lãi tiền gửi GL ${run}`, originalDocs: null });
  step(`setup: account ${bank.accountCode}, interest voucher ${v.voucherNo}`);

  const browser = await chromium.launch();
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, deviceScaleFactor: 1, locale: 'vi-VN' });
  const page = await ctx.newPage(); watch(page, 'desktop');
  try {
    await login(page);
    // ---- setup: chart, roles, enable or run
    await page.goto(`${BASE}/gl/setup`);
    await page.getByRole('heading', { name: 'Thiết lập kế toán' }).waitFor();
    let s = await api(token, 'GET', '/api/gl/setting');
    if (s.accountCount === 0) {
      await page.getByRole('tab', { name: /Hệ thống tài khoản/ }).click();
      await page.getByRole('button', { name: 'Nạp hệ thống tài khoản TT99' }).click();
      await page.getByText(/Đã nạp thêm \d+ tài khoản TT99/).waitFor();
      await page.getByRole('tab', { name: 'Tổng quan' }).click();
      step('chart of accounts loaded');
    }
    if (!s.enabled) {
      const startInput = page.getByLabel(/Ngày bắt đầu ghi sổ/);
      if (await startInput.isEnabled()) await startInput.fill('2026-01-01'); // fixed once automatic entries exist (re-enabling after a pause)
      await page.getByRole('button', { name: 'Xem trước' }).click();
      await page.getByText('Theo loại chứng từ').waitFor();
      await shot(page, 'gl-01-preview', true);
      await page.getByRole('button', { name: 'Bật và định khoản' }).click();
      await page.getByRole('dialog').getByRole('button', { name: 'Bật và định khoản' }).click();
      await page.getByText(/Đã định khoản \d+ bút toán/).waitFor({ timeout: 120000 });
      step(`history previewed and posted from ${s.startDate ?? '2026-01-01'}`);
    } else {
      await page.getByRole('button', { name: 'Định khoản ngay' }).click();
      await page.getByText(/Đã định khoản \d+ chứng từ mới/).waitFor({ timeout: 60000 });
      step('enabled already: posted the new documents now');
    }
    await shot(page, 'gl-02-setup');
    s = await api(token, 'GET', '/api/gl/setting');
    assert(s.enabled && s.issueCount === 0, `setting after run: ${JSON.stringify(s)}`);

    // ---- the voucher's automatic entry
    await page.goto(`${BASE}/gl/journal?search=${encodeURIComponent(v.voucherNo)}`);
    await page.getByRole('heading', { name: 'Sổ nhật ký chung' }).waitFor();
    const row = page.getByRole('row').filter({ hasText: v.voucherNo });
    await row.first().waitFor();
    await row.first().click();
    await page.getByRole('heading', { name: /^Bút toán BT-/ }).waitFor();
    const lines = page.getByRole('table', { name: /Dòng bút toán/ });
    assert(await lines.getByRole('row').filter({ hasText: '1121' }).filter({ hasText: '123.000' }).count() === 1, 'debit 1121 123.000');
    assert(await lines.getByRole('row').filter({ hasText: '515' }).count() === 1, 'credit 515');
    assert(await page.getByRole('link', { name: v.voucherNo }).getAttribute('href') === `/cash-vouchers/${v.id}`, 'link to the voucher');
    assert(await page.getByRole('button', { name: 'Đảo bút toán' }).count() === 0, 'an automatic entry is not reversed by hand');
    await shot(page, 'gl-03-auto-entry');
    step('automatic entry Nợ 1121 / Có 515 with a link to the voucher');

    // ---- manual entry: unbalanced refused, then posted and reversed
    await page.goto(`${BASE}/gl/journal`);
    await page.getByRole('button', { name: 'Lập bút toán' }).click();
    const dlg = page.getByRole('dialog', { name: 'Lập bút toán thủ công' });
    await dlg.getByLabel(/^Diễn giải\*?$/).fill(`Phí ngân hàng GL ${run}`);
    const accSel = dlg.getByLabel(/^Tài khoản\*?$/);
    await accSel.nth(0).selectOption({ label: '6427 – Chi phí dịch vụ mua ngoài' });
    const bankAcc = (await api(token, 'GET', '/api/gl/roles')).find(r => r.roleCode === 'BANK');
    await accSel.nth(1).selectOption(String(bankAcc.accountId));
    await dlg.getByLabel('Nợ').nth(0).fill('55000');
    await dlg.getByLabel('Có').nth(1).fill('50000');
    await dlg.getByText(/Lệch/).waitFor();
    await dlg.getByRole('button', { name: 'Ghi sổ' }).click();
    await dlg.getByText('Tổng Nợ phải bằng tổng Có và lớn hơn 0.').waitFor();
    await dlg.getByLabel('Có').nth(1).fill('55000');
    await dlg.getByText('Cân', { exact: true }).waitFor();
    await dlg.getByLabel('Tài khoản ngân hàng / quỹ').nth(1).selectOption(String(bank.id));
    await shot(page, 'gl-04-manual-dialog', true);
    await dlg.getByRole('button', { name: 'Ghi sổ' }).click();
    await page.getByRole('heading', { name: /^Bút toán BT-/ }).waitFor();
    const manualNo = (await page.getByRole('heading', { name: /^Bút toán BT-/ }).textContent()).replace('Bút toán ', '').trim();
    step(`manual entry ${manualNo} posted (an unbalanced one was refused first)`);
    await page.getByRole('button', { name: 'Đảo bút toán' }).click();
    await page.getByRole('dialog').getByLabel(/Lý do/).fill('Ghi nhầm (E2E)');
    await page.getByRole('dialog').getByRole('button', { name: 'Ghi bút toán đảo' }).click();
    await page.getByText(/Đã ghi bút toán đảo BT-/).waitFor();
    await page.getByText('Bị đảo bởi').waitFor();
    assert(await page.getByRole('button', { name: 'Đảo bút toán' }).count() === 0, 'reversed once only');
    await shot(page, 'gl-05-reversed');
    step('manual entry reversed with a reason');

    // ---- reports
    await page.goto(`${BASE}/gl/reports?from=2026-01-01&to=${today}`);
    await page.getByText('Tổng Nợ = tổng Có').waitFor();
    await shot(page, 'gl-06-trial-balance', true);
    await page.getByRole('button', { name: String(bankAcc.accountCode), exact: true }).click();
    await page.getByRole('tab', { name: 'Sổ cái tài khoản', selected: true }).waitFor();
    await page.getByText('Số dư cuối kỳ').waitFor();
    await shot(page, 'gl-07-ledger', true);
    step('trial balance balanced; account ledger of the bank account');

    // ---- reconciliation tab
    await page.goto(`${BASE}/gl/setup?tab=recon`);
    await page.getByRole('table', { name: /Đối chiếu sổ cái với sổ chi tiết/ }).waitFor();
    await page.getByRole('rowheader', { name: /Phải thu khách hàng/ }).waitFor();
    await shot(page, 'gl-08-reconciliation', true);
    step('reconciliation shown with explained parts');

    // ---- phone
    const phone = await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' });
    const m = await phone.newPage(); watch(m, 'mobile');
    await login(m);
    await m.goto(`${BASE}/gl/journal`);
    await m.getByRole('heading', { name: 'Sổ nhật ký chung' }).waitFor();
    await m.locator(`text=${manualNo} >> visible=true`).first().waitFor();
    await shot(m, 'gl-09-mobile');
    await phone.close();
    step('journal on a phone');
  } catch (e) {
    await shot(page, 'gl-error', true).catch(() => {});
    problems.push(String(e && e.stack || e));
  } finally {
    await browser.close();
  }
  if (expected.length) problems.push(`expected errors not seen: ${expected.join(', ')}`);
  if (problems.length) { console.error('✘ problems:\n' + problems.join('\n')); process.exit(1); }
  console.log('✔ GL E2E passed');
})().catch(e => { console.error(e); process.exit(1); });
