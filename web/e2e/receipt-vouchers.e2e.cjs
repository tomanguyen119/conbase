/*
 * Receipt vouchers ("phiếu thu") against a running stack (API + web). No mocks.
 *   BASE_URL=http://localhost:5173 TENANT=DEMO ADMIN_USER=admin ADMIN_PASS=... node e2e/receipt-vouchers.e2e.cjs
 * Setup (API): one customer, three posted sales invoices (receivables) in two projects, a bank account.
 * UI: menu → new voucher: validation, line above what is open, lines not adding up to the money received → auto-allocation (earliest due
 * first) → posted; receivable links to the voucher; same bank reference refused; cancel with a reason reverses everything. Desktop + mobile.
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
const NEW_PASS = 'Phieuthu#E2E123456';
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
async function user(token, name, fullName, roleCode, roles, companies) {
  const u = await api(token, 'POST', '/api/admin/users', { userName: name, fullName, email: `${name}@example.vn`, phone: null, password: 'Temp#Pass12345', userType: 'INTERNAL', partnerId: null, departmentId: null, hrOnlineEmployeeRef: null, companyIds: companies });
  await api(token, 'POST', `/api/admin/users/${u.id}/roles`, { roleId: roles.find(r => r.roleCode === roleCode).id, scopeType: 'TENANT', companyId: null, branchId: null, departmentId: null, projectId: null, validFrom: null, validTo: null });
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
async function pick(scope, label, text) {
  await scope.getByRole('combobox', { name: label }).fill(text);
  await scope.page().getByRole('option', { name: new RegExp(text) }).first().click();
}


(async () => {
  // ---- setup through the API: one customer, three posted sales invoices (→ receivables) across two projects, a bank account --------
  const token = await loginApi(ADMIN, ADMIN_PASS);
  const roles = await api(token, 'GET', '/api/admin/roles');
  const me = await api(token, 'GET', '/api/auth/me');
  const companies = me.companies.map(c => c.id);
  const dir = await user(token, `gdpt${run}`, 'Giám đốc E2E phiếu thu', 'DIRECTOR', roles, companies);
  const customer = `KH Phiếu thu E2E ${run}`;
  const partner = await api(token, 'POST', '/api/partners', { partnerName: customer, partnerType: 'ORGANIZATION', taxCode: `04${run}88`, isInvestor: true, isCustomer: true, status: 'ACTIVE', email: `pt${run}@example.vn` });
  const projects = [];
  for (const n of [1, 2]) {
    const p = await api(token, 'POST', '/api/projects', { projectName: `Phiếu thu E2E ${run} – ${n}`, investorPartnerId: partner.id, contractValue: 5e9, budgetAmount: 4e9, currencyCode: 'VND', startDate: '2026-12-01', plannedEndDate: '2027-12-31', projectManagerUserId: me.userId });
    await approve(dir, await api(token, 'POST', `/api/projects/${p.id}/submit-activation`));
    projects.push(await api(token, 'GET', `/api/projects/${p.id}`));
  }
  const sale = async (project, no, subtotal, due) => {
    const inv = await api(token, 'POST', '/api/ar-invoices', { projectId: project.id, partnerId: partner.id, contractId: null, paymentClaimId: null, invoiceSeries: '1C26TPT', invoiceNo: no, invoiceDate: null, subtotalAmount: subtotal, vatAmount: subtotal / 10, dueDate: due, description: `Bán vật tư ${no}` });
    return api(token, 'POST', `/api/ar-invoices/${inv.id}/post`);
  };
  // due dates relative to today: an invoice is dated today and its due date may not be earlier (VALIDATION_ERROR dueDate)
  const dueIn = days => new Date(Date.now() + days * 86_400_000).toISOString().slice(0, 10);
  const a = await sale(projects[0], `10${run}`, 2_000_000, dueIn(10));   // 2,200,000 due first
  const b = await sale(projects[1], `11${run}`, 1_000_000, dueIn(15));   // 1,100,000 (other project)
  const c = await sale(projects[0], `12${run}`, 3_000_000, dueIn(30));   // 3,300,000 due last
  const bank = await api(token, 'POST', '/api/bank-accounts', { accountCode: `PT${run}`, bankName: 'Vietcombank', bankBranch: 'CN Hà Nội', accountNo: `0091${run}`, accountName: 'Công ty phiếu thu', currencyCode: 'VND', openingBalance: 0, openingDate: '2026-01-01', minimumBalance: 0 });
  step(`setup: customer with receivables ${a.receivableNo} (2.2 m), ${b.receivableNo} (1.1 m, other project), ${c.receivableNo} (3.3 m), account ${bank.accountCode}`);

  const browser = await chromium.launch();
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, deviceScaleFactor: 1, locale: 'vi-VN' });
  const page = await ctx.newPage(); watch(page, 'desktop');
  await login(page);

  // ---- 1. menu → list → new voucher: validation, mismatch with the money received, auto-allocation, posting ----------------------
  await page.getByRole('searchbox', { name: 'Tìm chức năng' }).fill('phiếu thu');
  await page.getByRole('region', { name: 'Kết quả tìm chức năng' }).getByRole('link', { name: 'Phiếu thu', exact: true }).click();
  await page.getByRole('heading', { name: 'Phiếu thu', level: 1 }).waitFor();
  await page.getByRole('button', { name: 'Lập phiếu thu' }).click();
  const d = page.getByRole('dialog', { name: 'Lập phiếu thu' });
  await d.getByRole('button', { name: 'Ghi sổ phiếu thu' }).click();
  await d.getByText('Nhập số tiền về, hoặc số tiền thu cho ít nhất một khoản công nợ.').waitFor();
  await d.getByText('Nhập số tham chiếu giao dịch trên sao kê ngân hàng.').waitFor();
  await pick(d, 'Khách hàng / chủ đầu tư', customer);
  for (const r of [a, b, c]) await d.getByLabel(`Số tiền thu cho ${r.receivableNo}`).waitFor();
  await d.getByLabel('Tài khoản / quỹ nhận').selectOption(String(bank.id));
  const ref = `FT26${run}`;
  await d.getByLabel('Số tham chiếu ngân hàng').fill(ref);
  await d.getByLabel('Số tiền về').fill('5000000');
  await d.getByLabel(`Số tiền thu cho ${c.receivableNo}`).fill('4000000');
  await d.getByRole('button', { name: 'Ghi sổ phiếu thu' }).click();
  await d.getByText('Vượt số còn phải thu.').waitFor();                                // above what is open
  await d.getByLabel(`Số tiền thu cho ${c.receivableNo}`).fill('1000000');
  await d.getByLabel('Số tiền về').fill('500000');
  await d.getByRole('button', { name: 'Ghi sổ phiếu thu' }).click();
  await d.getByText(/vượt số tiền về/).waitFor();                                       // lines may not exceed the money received
  await d.getByLabel('Số tiền về').fill('5000000');
  await d.getByRole('button', { name: 'Phân bổ' }).click();                             // earliest due first
  assert(await d.getByLabel(`Số tiền thu cho ${a.receivableNo}`).inputValue() === '2200000', 'first due settled in full');
  assert(await d.getByLabel(`Số tiền thu cho ${b.receivableNo}`).inputValue() === '1100000', 'second due settled in full');
  assert(await d.getByLabel(`Số tiền thu cho ${c.receivableNo}`).inputValue() === '1700000', 'rest to the last due');
  await d.getByText('5.000.000').first().waitFor();
  await d.getByLabel('Diễn giải').fill('Khách hàng chuyển khoản đợt 1');
  await shot(page, 'rv-01-form');
  await d.getByRole('button', { name: 'Ghi sổ phiếu thu' }).click();
  await page.getByText('Đã lập phiếu thu.').waitFor();
  await page.waitForURL(/\/receipt-vouchers\/\d+$/);
  const vid = Number(new URL(page.url()).pathname.split('/').pop());
  let v = await api(token, 'GET', `/api/receipt-vouchers/${vid}`);
  await page.getByRole('heading', { name: `Phiếu thu ${v.voucherNo}` }).waitFor();
  assert(v.status === 'POSTED' && v.amount === 5_000_000 && v.allocations.length === 3, 'voucher posted: 5,000,000 over 3 receivables');
  let rc = await api(token, 'GET', `/api/receivables/${c.receivableId}`);
  assert(rc.status === 'PARTIALLY_RECEIVED' && rc.receivedAmount === 1_700_000, `last receivable partly received (got ${rc.status} ${rc.receivedAmount})`);
  const acct = await api(token, 'GET', `/api/bank-accounts/${bank.id}`);
  assert(acct.balance === 5_000_000, `account balance 5,000,000 (got ${acct.balance})`);
  await shot(page, 'rv-02-detail', true);
  step(`voucher ${v.voucherNo}: validation, mismatch refused, auto-allocated 2.2 m + 1.1 m + 1.7 m across 2 projects, posted`);

  // ---- 2. the receivable shows the voucher; the same bank reference is refused -------------------------------------------------
  await page.getByRole('link', { name: c.receivableNo }).click();
  await page.getByRole('heading', { name: `Công nợ phải thu ${c.receivableNo}` }).waitFor();
  await page.getByRole('link', { name: v.voucherNo }).first().waitFor();
  const dup = await call(token, 'POST', '/api/receipt-vouchers', { partnerId: partner.id, bankAccountId: bank.id, receiptDate: null, bankReference: ref, description: null, allocations: [{ receivableId: c.receivableId, amount: 100_000 }] });
  assert(dup.status === 409 && dup.json?.error?.code === 'DUPLICATE_BANK_REFERENCE', `same bank reference refused (got ${dup.status} ${dup.json?.error?.code})`);
  await page.getByRole('link', { name: v.voucherNo }).first().click();
  await page.getByRole('heading', { name: `Phiếu thu ${v.voucherNo}` }).waitFor();
  step('receivable links back to its voucher; the same bank reference is refused (DUPLICATE_BANK_REFERENCE)');

  // ---- 3. cancel with a reason: everything reversed ----------------------------------------------------------------------------
  await page.getByRole('button', { name: 'Hủy phiếu thu' }).click();
  const cd = page.getByRole('dialog', { name: 'Hủy phiếu thu' });
  await cd.getByRole('button', { name: 'Hủy phiếu thu' }).click();
  await cd.getByText('Vui lòng nhập lý do.').waitFor();
  await cd.getByLabel('Lý do').fill('Ghi nhầm khách hàng');
  await cd.getByRole('button', { name: 'Hủy phiếu thu' }).click();
  await page.getByText('Đã hủy phiếu thu.').waitFor();
  await page.getByText(/Phiếu thu đã hủy: Ghi nhầm khách hàng/).waitFor();
  v = await api(token, 'GET', `/api/receipt-vouchers/${vid}`);
  rc = await api(token, 'GET', `/api/receivables/${a.receivableId}`);
  const after = await api(token, 'GET', `/api/bank-accounts/${bank.id}`);
  assert(v.status === 'CANCELLED' && rc.status === 'OPEN' && rc.receivedAmount === 0 && after.balance === 0, 'voucher cancelled, receivables reopened, balance back to 0');
  assert(await page.getByRole('button', { name: 'Hủy phiếu thu' }).count() === 0, 'no cancel action on a cancelled voucher');
  await shot(page, 'rv-03-cancelled', true);
  await page.goto(`${BASE}/receipt-vouchers?partnerId=${partner.id}`);
  await page.getByRole('cell', { name: new RegExp(v.voucherNo) }).waitFor();
  await shot(page, 'rv-04-list');
  step('cancelled with a reason: receivables reopened, bank balance back to 0, voucher listed as cancelled');

  // ---- 4. money from a payer not identified yet: recorded at once, allocated later, part paid back ---------------------------------
  await page.goto(`${BASE}/receipt-vouchers`);
  await page.getByRole('button', { name: 'Lập phiếu thu' }).click();
  let d2 = page.getByRole('dialog', { name: 'Lập phiếu thu' });
  await d2.getByLabel('Tài khoản / quỹ nhận').selectOption(String(bank.id));
  await d2.getByLabel('Số tham chiếu ngân hàng').fill(`FT27${run}`);
  await d2.getByRole('button', { name: 'Ghi sổ phiếu thu' }).click();
  await d2.getByText('Nhập số tiền về, hoặc số tiền thu cho ít nhất một khoản công nợ.').waitFor();
  await d2.getByLabel('Số tiền về').fill('4000000');
  await d2.getByLabel('Diễn giải').fill('Tiền về chưa rõ người chuyển');
  await d2.getByRole('button', { name: 'Ghi sổ phiếu thu' }).click();
  await page.waitForURL(/\/receipt-vouchers\/\d+$/);
  const uid = Number(new URL(page.url()).pathname.split('/').pop());
  await page.getByText('Chưa xác định khách hàng').first().waitFor();
  await page.getByText(/Còn 4\.000\.000 ₫ chưa phân bổ và chưa xác định khách hàng/).waitFor();
  await page.getByRole('button', { name: 'Phân bổ', exact: true }).click();
  const ad = page.getByRole('dialog', { name: 'Phân bổ tiền chưa phân bổ' });
  await ad.getByRole('button', { name: 'Phân bổ', exact: true }).click();
  await ad.getByText('Chọn khách hàng / chủ đầu tư đã trả tiền.').waitFor();
  await pick(ad, 'Khách hàng / chủ đầu tư đã trả tiền', customer);
  await ad.getByLabel(`Số tiền thu cho ${a.receivableNo}`).fill('2200000');
  await ad.getByRole('button', { name: 'Phân bổ', exact: true }).click();
  await page.getByText('Đã phân bổ tiền thu.').waitFor();
  let u = await api(token, 'GET', `/api/receipt-vouchers/${uid}`);
  assert(u.partnerId === partner.id && u.allocated === 2_200_000 && u.unallocated === 1_800_000, `allocated later: 2.2 m, 1.8 m left (got ${u.allocated} / ${u.unallocated})`);
  await page.getByText(/phân bổ sau/).first().waitFor();
  await page.getByRole('button', { name: 'Hoàn trả' }).click();
  const rd = page.getByRole('dialog', { name: 'Hoàn trả tiền thừa' });
  await rd.getByLabel('Số tiền hoàn trả').fill('2000000');
  await rd.getByRole('button', { name: 'Ghi nhận hoàn trả' }).click();
  await rd.getByText(/Tối đa 1\.800\.000/).waitFor();
  await rd.getByLabel('Số tiền hoàn trả').fill('1000000');
  await rd.getByLabel('Diễn giải').fill('Khách chuyển thừa');
  await rd.getByRole('button', { name: 'Ghi nhận hoàn trả' }).click();
  await page.getByText('Đã ghi nhận hoàn trả.').waitFor();
  u = await api(token, 'GET', `/api/receipt-vouchers/${uid}`);
  const bal = await api(token, 'GET', `/api/bank-accounts/${bank.id}`);
  assert(u.refunded === 1_000_000 && u.unallocated === 800_000 && bal.balance === 3_000_000, `refund 1 m: 0.8 m left, balance 3 m (got ${u.unallocated} / ${bal.balance})`);
  await shot(page, 'rv-06-unallocated', true);
  await page.goto(`${BASE}/receipt-vouchers?unallocated=true`);
  await page.getByRole('cell', { name: new RegExp(u.voucherNo) }).waitFor();
  step(`voucher ${u.voucherNo}: 4 m from an unknown payer → customer identified, 2.2 m allocated later, 1 m paid back, 0.8 m still unallocated`);

  // ---- 5. printable voucher (mẫu 01-TT) ---------------------------------------------------------------------------------------
  const pp = await ctx.newPage(); watch(pp, 'print');
  await pp.goto(`${BASE}/print/receipt-vouchers/${uid}`);
  await pp.getByRole('heading', { name: 'Phiếu thu', level: 1 }).waitFor();
  await pp.getByText('Bốn triệu đồng').waitFor();
  await pp.getByText(u.voucherNo).first().waitFor();
  await shot(pp, 'rv-07-print', true);
  await pp.close();
  step('printable voucher: amount in words, signatures');

  // ---- 6. cash fund: no bank reference needed ---------------------------------------------------------------------------------
  const cashFund = await api(token, 'POST', '/api/bank-accounts', { accountType: 'CASH', accountCode: `QTM${run}`, accountName: 'Quỹ tiền mặt văn phòng', currencyCode: 'VND', openingBalance: 0, openingDate: '2026-01-01', minimumBalance: 0 });
  await page.goto(`${BASE}/receipt-vouchers`);
  await page.getByRole('button', { name: 'Lập phiếu thu' }).click();
  d2 = page.getByRole('dialog', { name: 'Lập phiếu thu' });
  await pick(d2, 'Khách hàng / chủ đầu tư', customer);
  await d2.getByLabel('Tài khoản / quỹ nhận').selectOption(String(cashFund.id));
  await d2.getByText('Không bắt buộc với quỹ tiền mặt – để trống thì dùng số phiếu').waitFor();
  await d2.getByLabel(`Số tiền thu cho ${b.receivableNo}`).fill('500000');
  await d2.getByRole('button', { name: 'Ghi sổ phiếu thu' }).click();
  await page.waitForURL(/\/receipt-vouchers\/\d+$/);
  const cv = await api(token, 'GET', `/api/receipt-vouchers/${new URL(page.url()).pathname.split('/').pop()}`);
  assert(cv.accountType === 'CASH' && cv.bankReference === cv.voucherNo && cv.amount === 500_000, 'cash receipt without reference: the voucher number is the reference');
  await page.getByText('Quỹ tiền mặt').first().waitFor();
  step(`cash receipt ${cv.voucherNo} into ${cashFund.accountCode} without a bank reference`);

  // ---- mobile --------------------------------------------------------------------------------------------------------------
  const mctx = await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' });
  const mp = await mctx.newPage(); watch(mp, 'mobile');
  await login(mp);
  for (const url of [`/receipt-vouchers?partnerId=${partner.id}`, `/receipt-vouchers/${vid}`]) {
    await mp.goto(BASE + url);
    await mp.getByRole('heading', { level: 1 }).first().waitFor();
    await mp.waitForLoadState('networkidle');
    const overflow = (await mp.evaluate(() => document.documentElement.scrollWidth)) - mp.viewportSize().width;
    assert(overflow <= 1, `mobile ${url}: no horizontal overflow (got ${overflow}px)`);
  }
  await mp.goto(`${BASE}/receipt-vouchers`);
  await mp.getByRole('button', { name: 'Lập phiếu thu' }).click();
  const md = mp.getByRole('dialog', { name: 'Lập phiếu thu' });
  await pick(md, 'Khách hàng / chủ đầu tư', customer);
  await md.getByLabel(`Số tiền thu cho ${c.receivableNo}`).waitFor();
  const dOverflow = (await mp.evaluate(() => document.documentElement.scrollWidth)) - mp.viewportSize().width;
  assert(dOverflow <= 1, `mobile form: no horizontal overflow (got ${dOverflow}px)`);
  await shot(mp, 'rv-05-mobile-form');
  step('mobile: list, detail and form without page overflow');

  await browser.close();
  if (expected.length) problems.push(`expected refusals not seen: ${expected.join(', ')}`);
  if (problems.length) { console.error(problems.join('\n')); process.exit(1); }
  console.log('RECEIPT VOUCHERS E2E PASSED');
})().catch(e => { console.error(e); console.error(problems.join('\n')); process.exit(1); });
