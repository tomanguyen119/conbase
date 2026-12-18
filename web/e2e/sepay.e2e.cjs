/*
 * SePay connection (webhook + catch-up) against a running stack (API + web). No mocks.
 *   BASE_URL=http://localhost:5173 TENANT=DEMO ADMIN_USER=admin ADMIN_PASS=... node e2e/sepay.e2e.cjs
 * Setup (API): a bank account and a receipt already recorded with its bank reference.
 * UI: statements → "Kết nối API ngân hàng" → SePay with an API token → generate the webhook key (shown once) → SePay's calls (simulated with fetch,
 * exactly the body SePay documents, "Authorization: Apikey <key>") land in the day's webhook statement: the receipt is matched by reference, a fee
 * waits to be matched, a retry is a duplicate; a wrong key is refused; replacing the key stops the old one. No real SePay is called.
 */
const { chromium, devices } = require('playwright');
const fs = require('fs');
const path = require('path');
const crypto = require('crypto');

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

async function hook(key, body) {
  const r = await fetch(`${BASE}/api/integrations/sepay/webhook`, {
    method: 'POST', headers: { 'Content-Type': 'application/json', ...(key ? { Authorization: `Apikey ${key}` } : {}) }, body: JSON.stringify(body),
  });
  return { status: r.status, json: await r.json().catch(() => null) };
}

(async () => {
  const token = await loginApi(ADMIN, ADMIN_PASS);
  const bank = await api(token, 'POST', '/api/bank-accounts', { accountCode: `SP${run}`, bankName: 'Vietcombank', bankBranch: 'CN Hà Nội', accountNo: `0091${run}`, accountName: 'Công ty SePay', currencyCode: 'VND', openingBalance: 0, openingDate: '2026-01-01', minimumBalance: 0 });
  const refA = `FTSP${run}`;
  const early = await api(token, 'POST', '/api/receipt-vouchers', { partnerId: null, bankAccountId: bank.id, receiptDate: null, bankReference: refA, description: 'Tiền về chưa rõ', allocations: [], amount: 1_500_000 });
  const now = new Date(Date.now() + 7 * 3600_000).toISOString().slice(0, 19).replace('T', ' '); // Vietnam time, as SePay sends it
  const sepayId = Number(`9${run}`);
  const body = (id, type, amount, ref, content) => ({ id, gateway: 'Vietcombank', transactionDate: now, accountNumber: bank.accountNo, subAccount: '', code: null,
    content, transferType: type, description: `NGUYEN VAN A ${content}`, transferAmount: amount, accumulated: 0, referenceCode: ref });
  step(`setup: account ${bank.accountCode} (${bank.accountNo}), receipt ${early.voucherNo} with reference ${refA}`);

  const browser = await chromium.launch();
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, deviceScaleFactor: 1, locale: 'vi-VN' });
  const page = await ctx.newPage(); watch(page, 'desktop');
  try {
    await login(page);
    await page.goto(`${BASE}/bank-statements?bankAccountId=${bank.id}`);
    await page.getByRole('button', { name: 'Kết nối API ngân hàng' }).click();
    const cd = page.getByRole('dialog', { name: 'Kết nối API ngân hàng' });
    await cd.getByLabel('Tài khoản ngân hàng').selectOption(String(bank.id)).catch(() => {});
    await cd.getByLabel('Chuẩn kết nối').selectOption('SEPAY');
    assert(await cd.getByLabel(/Địa chỉ API/).count() === 0, 'SePay needs no server address');
    await cd.getByText(/webhook và lấy bù định kỳ/).waitFor();
    await cd.getByLabel(/Khóa bí mật/).fill('e2e-sepay-token-not-real');
    await cd.getByLabel(/Bật kết nối/).check();
    await cd.getByRole('button', { name: 'Lưu kết nối' }).click();
    await page.getByText('Đã lưu kết nối ngân hàng.').waitFor();
    await cd.getByRole('heading', { name: 'Webhook SePay (nhận giao dịch tức thì)' }).waitFor();
    await cd.getByText('Chưa có – SePay chưa gửi được webhook vào Conbase.').waitFor();
    await cd.getByText(`${new URL(BASE).origin}/api/integrations/sepay/webhook`).waitFor();
    step('SePay connection saved with its API token; the webhook URL is shown');

    assert(await cd.getByLabel('HMAC-SHA256 (khuyến nghị)').isChecked(), 'HMAC is the default (SePay recommends it)');
    await cd.getByLabel('API Key', { exact: true }).check();
    await cd.getByRole('button', { name: 'Tạo khóa webhook' }).click();
    const key = (await cd.getByTestId('webhook-key').innerText()).trim();
    assert(key.startsWith('cbsp_') && key.length > 40, 'a long random key');
    await cd.getByText(new RegExp(`kết thúc bằng …${key.slice(-4)}`)).waitFor();
    await shot(page, 'sp-01-key', true);
    const conns = await api(token, 'GET', '/api/bank-connections');
    assert(!JSON.stringify(conns).includes(key) && !JSON.stringify(conns).includes('e2e-sepay-token-not-real'), 'key and token never come back');
    step('webhook key generated, shown once; the API returns only its last 4 characters');

    // SePay calls: no key / wrong key refused; the receipt's transfer matched; a fee stored; a retry is a duplicate
    assert((await hook(null, body(sepayId, 'in', 1_500_000, refA, 'CK tam ung'))).status === 401, 'no key → 401');
    assert((await hook('cbsp_wrongwrongwrongwrongwrongwrong', body(sepayId, 'in', 1_500_000, refA, 'CK tam ung'))).status === 401, 'wrong key → 401');
    const a = await hook(key, body(sepayId, 'in', 1_500_000, refA, 'CK tam ung'));
    assert(a.status === 200 && a.json.success === true, `accepted ${JSON.stringify(a)}`);
    const b = await hook(key, body(sepayId + 1, 'out', 22_000, null, 'Phi SMS'));
    assert(b.status === 200 && b.json.success === true, 'fee accepted');
    const again = await hook(key, body(sepayId, 'in', 1_500_000, refA, 'CK tam ung'));
    assert(again.status === 200 && again.json.success === true, 'retry is a success for SePay');
    const other = await hook(key, { ...body(sepayId + 2, 'in', 5_000, null, 'x'), accountNumber: '1234567890' });
    assert(other.status === 422 && other.json.success === false, 'another account → 422');
    step('webhooks: 401 without / with a wrong key; two transactions stored; the retry skipped; another account refused');

    await cd.getByRole('button', { name: 'Đóng' }).last().click();
    await page.getByRole('button', { name: 'Kết nối API ngân hàng' }).click();
    await cd.getByText('Đã tự ghép').waitFor();
    await cd.getByText('Trùng – bỏ qua').waitFor();
    await cd.getByText('Giao dịch thuộc tài khoản khác tài khoản của kết nối.').waitFor();
    await cd.getByText(/Webhook gần nhất/).waitFor();
    await shot(page, 'sp-02-events', true);
    await cd.getByRole('link', { name: 'Mở sao kê' }).first().click();
    await page.getByRole('heading', { name: /SePay webhook/, level: 1 }).waitFor();
    await page.getByText(/Webhook SePay/).first().waitFor();
    await page.goto(`${page.url().split('?')[0]}?status=ALL`); // matched lines are hidden by default
    await page.getByText(early.voucherNo).first().waitFor();
    await shot(page, 'sp-03-statement', true);
    step('history lists accepted (auto-matched), duplicate and rejected webhooks; the webhook statement shows the receipt matched by reference');

    // replacing the key: the old one stops at once
    await page.goto(`${BASE}/bank-statements?bankAccountId=${bank.id}`);
    await page.getByRole('button', { name: 'Kết nối API ngân hàng' }).click();
    await cd.getByRole('button', { name: 'Tạo khóa mới…' }).click();
    await cd.getByText('Tạo khóa mới: khóa (và URL riêng nếu dùng HMAC) cũ ngừng hoạt động ngay, cần cập nhật lại trong SePay.').waitFor();
    await cd.getByRole('button', { name: 'Tạo khóa mới', exact: true }).click();
    const key2 = (await cd.getByTestId('webhook-key').innerText()).trim();
    assert(key2 !== key, 'a new key');
    assert((await hook(key, body(sepayId + 3, 'in', 1_000, null, 'x'))).status === 401, 'old key refused');
    assert((await hook(key2, body(sepayId + 3, 'in', 1_000, null, 'x'))).status === 200, 'new key works');
    step('new key replaces the old one at once');

    // HMAC-SHA256 (V082): own URL + Secret Key shown once; SePay signs "{timestamp}.{raw body}"
    await cd.getByLabel('HMAC-SHA256 (khuyến nghị)').check();
    await cd.getByRole('button', { name: 'Tạo khóa mới…' }).click();
    await cd.getByRole('button', { name: 'Tạo khóa mới', exact: true }).click();
    await cd.getByTestId('webhook-key').filter({ hasText: /^cbsh_/ }).waitFor(); // the previous key stays shown until the new one arrives
    const secret = (await cd.getByTestId('webhook-key').innerText()).trim();
    const hmacUrl = (await cd.getByTestId('webhook-url').innerText()).trim();
    assert(/\/api\/integrations\/sepay\/webhook\/[A-Za-z0-9_-]{22}$/.test(hmacUrl), `own URL ${hmacUrl}`);
    await cd.getByText(/Secret Key và URL chỉ hiển thị một lần/).waitFor();
    await shot(page, 'sp-05-hmac', true);
    const signed = async (sec, raw, ts = Math.floor(Date.now() / 1000)) => {
      const sig = 'sha256=' + crypto.createHmac('sha256', sec).update(`${ts}.${raw}`).digest('hex');
      const r = await fetch(hmacUrl, { method: 'POST', headers: { 'Content-Type': 'application/json', 'X-SePay-Signature': sig, 'X-SePay-Timestamp': String(ts) }, body: raw });
      return { status: r.status, json: await r.json() };
    };
    const raw = JSON.stringify(body(sepayId + 4, 'in', 2_000, null, 'HMAC test'));
    assert((await signed('cbsh_wrong', raw)).status === 401, 'wrong secret → 401');
    assert((await signed(secret, raw, Math.floor(Date.now() / 1000) - 600)).status === 401, 'old signature → 401');
    const ok = await signed(secret, raw);
    assert(ok.status === 200 && ok.json.success === true, `signed webhook accepted ${JSON.stringify(ok)}`);
    assert((await hook(key2, body(sepayId + 5, 'in', 1_000, null, 'x'))).status === 401, 'the API key stops when switching to HMAC');
    await cd.getByRole('button', { name: 'Đóng' }).last().click();
    await page.getByRole('button', { name: 'Kết nối API ngân hàng' }).click();
    await cd.getByText(/URL riêng của kết nối – chỉ hiển thị lúc tạo khóa/).waitFor();
    await cd.getByText('HMAC-SHA256 (khuyến nghị)', { exact: true }).first().waitFor();
    await cd.getByRole('button', { name: 'Đóng' }).last().click();
    step('HMAC: own URL + secret shown once; wrong secret / old signature refused; signed webhook stored; after reopening the URL is not shown again');

    // mobile: the connection dialog
    const m = await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' });
    const mp = await m.newPage(); watch(mp, 'mobile');
    await login(mp);
    await mp.goto(`${BASE}/bank-statements?bankAccountId=${bank.id}`);
    await mp.getByRole('button', { name: 'Kết nối API ngân hàng' }).click();
    await mp.getByRole('heading', { name: 'Webhook SePay (nhận giao dịch tức thì)' }).waitFor();
    await shot(mp, 'sp-04-mobile', true);
    await m.close();
    step('mobile: webhook section readable');
  } catch (e) {
    await shot(page, 'sp-fail', true).catch(() => {});
    throw e;
  } finally {
    await browser.close();
  }
  if (problems.length) { console.error(problems.join('\n')); process.exit(1); }
  console.log('SePay E2E passed');
})().catch(e => { console.error(e); process.exit(1); });
