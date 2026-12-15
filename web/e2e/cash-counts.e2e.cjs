/*
 * V044 against a running stack (API + web). No mocks.
 *   BASE_URL=http://localhost:5173 TENANT=DEMO ADMIN_USER=admin ADMIN_PASS=... node e2e/cash-counts.e2e.cjs
 * (1) An other payment (loan interest) charged to a project from the voucher page: over-allocation refused in the form, part allocated →
 *     project ledger INCURRED; re-allocated to nothing → reversed. (2) Cash count (mẫu 08a-TT) from the cash fund page: book balance shown live,
 *     a difference needs a reason, print, shortage settled by one other payment voucher prefilled from the count, fund balance = counted cash.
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
async function pick(scope, label, text) {
  await scope.getByRole('combobox', { name: label }).fill(text);
  await scope.page().getByRole('option', { name: new RegExp(text) }).first().click();
}
const noOverflow = async (p, what) => {
  const o = (await p.evaluate(() => document.documentElement.scrollWidth)) - p.viewportSize().width;
  assert(o <= 1, `mobile ${what}: no horizontal overflow (got ${o}px)`);
};

(async () => {
  const token = await loginApi(ADMIN, ADMIN_PASS);
  const mk = (type, code, opening) => api(token, 'POST', '/api/bank-accounts', {
    accountType: type, accountCode: code, bankName: type === 'BANK' ? 'BIDV' : null, bankBranch: null, accountNo: type === 'BANK' ? `1250${run}` : null,
    accountName: type === 'BANK' ? 'Công ty E2E' : 'Quỹ kiểm kê E2E', currencyCode: 'VND', openingBalance: opening, openingDate: '2026-01-01', minimumBalance: 0,
  });
  const bank = await mk('BANK', `KKB${run}`, 20_000_000);
  const cash = await mk('CASH', `KKQ${run}`, 1_000_000);
  const investor = await api(token, 'POST', '/api/partners', { partnerName: `CĐT Lãi vay E2E ${run}`, partnerType: 'ORGANIZATION', isInvestor: true, isCustomer: true, status: 'ACTIVE', email: `lv${run}@example.vn` });
  const project = await api(token, 'POST', '/api/projects', { projectName: `Lãi vay E2E ${run}`, investorPartnerId: investor.id, contractValue: 5e9, budgetAmount: 4e9, currencyCode: 'VND', startDate: '2026-12-01', plannedEndDate: '2027-12-31' });
  const today = new Date().toISOString().slice(0, 10);
  const interest = await api(token, 'POST', '/api/cash-vouchers', {
    direction: 'OUT', category: 'LOAN_REPAY', bankAccountId: bank.id, targetAccountId: null, voucherDate: today, amount: 3_000_000, partnerId: null,
    personName: 'BIDV', reference: null, description: 'Lãi vay vốn lưu động tháng 12', originalDocs: null,
  });
  const balance = async id => (await api(token, 'GET', `/api/bank-accounts/${id}`)).balance;
  const projectCost = async () => (await api(token, 'GET', `/api/projects/${project.id}/ledger?sourceType=CASH_VOUCHER&stage=INCURRED&pageSize=100`)).items
    .reduce((s, e) => s + e.amount, 0);
  step(`setup: bank ${bank.accountCode}, cash fund ${cash.accountCode} (1.000.000), project ${project.projectCode}, interest ${interest.voucherNo} 3.000.000`);

  const browser = await chromium.launch();
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, locale: 'vi-VN', deviceScaleFactor: 2 });
  const page = await ctx.newPage(); watch(page, 'desktop');
  await login(page);

  // ---- 1. allocate the interest to the project ------------------------------------------------------------------------------------
  await page.goto(`${BASE}/cash-vouchers/${interest.id}`);
  await page.getByText(/Chưa phân bổ – toàn bộ là chi phí chung/).waitFor();
  await page.getByRole('button', { name: 'Phân bổ cho dự án' }).click();
  let d = page.getByRole('dialog', { name: `Phân bổ ${interest.voucherNo} cho dự án` });
  assert(await d.getByLabel('Số tiền').inputValue() === '3000000', 'first row prefilled with the voucher amount');
  await d.getByLabel('Số tiền').fill('4000000');
  await d.getByRole('button', { name: 'Lưu phân bổ' }).click();
  await d.getByText('Chọn dự án.').waitFor();
  await d.getByText(/vượt số tiền phiếu chi/).waitFor();
  await pick(d, 'Dự án', project.projectCode);
  await d.getByLabel('Số tiền').fill('2000000');
  await d.getByLabel('Ghi chú').fill('Khoản vay giải ngân cho dự án');
  await shot(page, 'kk-01-allocate');
  await d.getByRole('button', { name: 'Lưu phân bổ' }).click();
  await page.getByText('Đã phân bổ chi phí cho dự án.').waitFor();
  await page.getByText(/còn 1\.000\.000 ₫ là chi phí chung/).waitFor();
  await page.getByRole('link', { name: project.projectCode }).waitFor();
  assert(await projectCost() === 2_000_000, 'project actual cost +2.000.000');
  await shot(page, 'kk-02-allocated', true);
  step('allocation: over the voucher refused in the form; 2.000.000 charged to the project (ledger INCURRED), rest stays overhead');

  await page.getByRole('button', { name: 'Sửa phân bổ' }).click();
  d = page.getByRole('dialog', { name: `Phân bổ ${interest.voucherNo} cho dự án` });
  await d.getByRole('button', { name: 'Xóa dòng phân bổ 1' }).click();
  await d.getByText(/Không còn dòng nào/).waitFor();
  await d.getByRole('button', { name: 'Lưu phân bổ' }).click();
  await page.getByText('Đã bỏ phân bổ – toàn bộ là chi phí chung.').waitFor();
  assert(await projectCost() === 0, 'removing the allocation reversed the project cost');
  step('allocation removed: earlier postings reversed, project cost back to 0');

  // ---- 2. cash count from the fund page ---------------------------------------------------------------------------------------------
  await page.goto(`${BASE}/bank-accounts/${cash.id}`);
  await page.getByRole('button', { name: 'Kiểm kê quỹ' }).click();
  await page.getByRole('heading', { name: `Kiểm kê quỹ ${cash.accountCode}` }).waitFor();
  await page.getByRole('button', { name: 'Lập biên bản kiểm kê' }).click();
  d = page.getByRole('dialog', { name: 'Lập biên bản kiểm kê quỹ' });
  assert(await d.getByLabel('Quỹ tiền mặt').inputValue() === String(cash.id), 'fund preselected from the fund page');
  await d.getByText('1.000.000 ₫', { exact: true }).first().waitFor();
  await d.getByLabel('Số tờ mệnh giá 500.000').fill('1');
  await d.getByLabel('Số tờ mệnh giá 200.000').fill('2');
  await d.getByLabel('Số tờ mệnh giá 50.000').fill('1');
  await d.getByText('Thiếu so với sổ').waitFor();
  await d.getByRole('button', { name: 'Lập biên bản' }).click();
  await d.getByText('Có chênh lệch – nhập lý do thừa / thiếu.').waitFor();
  await d.getByLabel('Lý do thừa / thiếu').fill('Chi tạm ứng chưa có chứng từ');
  await d.getByLabel('Thành phần kiểm kê').fill('Bà Lê Thu Hà – Kế toán trưởng\nÔng Phạm Minh – Thủ quỹ');
  await d.getByLabel('Thủ quỹ').fill('Phạm Minh');
  await d.getByLabel('Kết luận sau kiểm kê').fill('Thủ quỹ bổ sung chứng từ trong 3 ngày');
  await shot(page, 'kk-03-count-form');
  await d.getByRole('button', { name: 'Lập biên bản' }).click();
  await page.getByText('Đã lập biên bản kiểm kê quỹ.').waitFor();
  await page.getByRole('heading', { name: /^Biên bản kiểm kê quỹ KKQ-/ }).waitFor();
  const countUrl = page.url();
  const countId = countUrl.split('/').pop();
  await page.getByText(/Quỹ thiếu 50\.000 ₫ so với sổ – chưa xử lý/).waitFor();
  assert(await balance(cash.id) === 1_000_000, 'the count itself moves no money');
  await shot(page, 'kk-04-count-detail', true);
  step('cash count: book balance shown live, a difference needs a reason; recorded −50.000 without touching the balance');

  const pp = await ctx.newPage(); watch(pp, 'print');
  await pp.goto(`${BASE}/print/cash-counts/${countId}`);
  await pp.getByRole('heading', { name: 'Biên bản kiểm kê quỹ' }).waitFor();
  await pp.getByText('Mẫu số 08a – TT').waitFor();
  await pp.getByText('Chênh lệch (III = I – II)').waitFor();
  await pp.getByText('Chín trăm năm mươi nghìn đồng', { exact: false }).waitFor();
  await pp.getByText('Bà Lê Thu Hà – Kế toán trưởng').waitFor();
  await shot(pp, 'kk-05-print', true);
  await pp.close();
  step('print: mẫu 08a-TT with team, denominations, I – II and amount in words');

  // ---- 3. shortage settled by one other payment -----------------------------------------------------------------------------------------
  await page.getByRole('button', { name: 'Lập phiếu chi xử lý thiếu' }).click();
  d = page.getByRole('dialog', { name: /^Xử lý thiếu quỹ – biên bản KKQ-/ });
  assert(await d.getByLabel('Số tiền').inputValue() === '50000', 'amount = shortage');
  assert(await d.getByLabel('Nội dung').inputValue() === 'OTHER_OUT', 'category = other payment');
  await d.getByRole('button', { name: 'Ghi sổ' }).click();
  await page.getByText('Đã lập phiếu chi khác.').waitFor();
  await page.getByRole('heading', { name: /^Phiếu chi PCK-/ }).waitFor();
  await page.getByText(/Phiếu xử lý chênh lệch của biên bản kiểm kê quỹ/).waitFor();
  assert(await balance(cash.id) === 950_000, 'fund balance = counted cash');
  await page.goto(countUrl);
  await page.getByText(/Chênh lệch đã xử lý bằng phiếu/).waitFor();
  assert(await page.getByRole('button', { name: 'Hủy biên bản' }).count() === 0, 'a settled count cannot be cancelled');
  await page.goto(`${BASE}/cash-counts?bankAccountId=${cash.id}`);
  await page.getByText('1 biên bản').waitFor();
  await shot(page, 'kk-06-list');
  step('settlement: other payment prefilled from the count, fund balance now 950.000; settled count locked');

  // ---- 4. mobile -----------------------------------------------------------------------------------------------------------------------
  const mctx = await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' });
  const mp = await mctx.newPage(); watch(mp, 'mobile');
  await login(mp);
  for (const url of [`/cash-counts?bankAccountId=${cash.id}`, new URL(countUrl).pathname, `/cash-vouchers/${interest.id}`]) {
    await mp.goto(BASE + url);
    await mp.getByRole('heading', { level: 1 }).first().waitFor();
    await mp.waitForLoadState('networkidle');
    await noOverflow(mp, url);
  }
  await mp.goto(`${BASE}/cash-counts?bankAccountId=${cash.id}`);
  await mp.getByRole('button', { name: 'Lập biên bản kiểm kê' }).click();
  await mp.getByRole('dialog', { name: 'Lập biên bản kiểm kê quỹ' }).getByLabel('Số tờ mệnh giá 500.000').waitFor();
  await noOverflow(mp, 'count form');
  await shot(mp, 'kk-07-mobile-form');
  await mp.goto(`${BASE}/cash-vouchers/${interest.id}`);
  await mp.getByRole('button', { name: 'Phân bổ cho dự án' }).click();
  await mp.getByRole('dialog', { name: `Phân bổ ${interest.voucherNo} cho dự án` }).getByLabel('Số tiền').waitFor();
  await noOverflow(mp, 'allocation form');
  step('mobile: list, detail, count form and allocation form without page overflow');

  await browser.close();
  if (expected.length) problems.push(`expected refusals not seen: ${expected.join(', ')}`);
  if (problems.length) { console.error(problems.join('\n')); process.exit(1); }
  console.log('CASH COUNTS E2E PASSED');
})().catch(e => { console.error(e); console.error(problems.join('\n')); process.exit(1); });
