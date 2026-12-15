/*
 * Bank statement import and matching ("đối chiếu sao kê") against a running stack (API + web). No mocks.
 *   BASE_URL=http://localhost:5173 TENANT=DEMO ADMIN_USER=admin ADMIN_PASS=... node e2e/bank-statements.e2e.cjs
 * Setup (API): a customer with one posted sales invoice (receivable), a bank account, a receipt already recorded with its bank reference.
 * UI: bank menu → statements → import a CSV (preview: detected columns, totals) → the recorded receipt is matched by reference; the customer's
 * payment becomes a receipt voucher from its line (payer and receivable suggested from the description); a bank fee is recorded from its line;
 * an SMS fee is ignored with a reason; importing the same file again finds nothing new. Desktop + mobile.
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
const NEW_PASS = 'Saoke#E2E123456';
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
  const token = await loginApi(ADMIN, ADMIN_PASS);
  const roles = await api(token, 'GET', '/api/admin/roles');
  const me = await api(token, 'GET', '/api/auth/me');
  const companies = me.companies.map(c => c.id);
  const dir = await user(token, `gdsk${run}`, 'Giám đốc E2E sao kê', 'DIRECTOR', roles, companies);
  const customer = `KH Sao kê E2E ${run}`;
  const partner = await api(token, 'POST', '/api/partners', { partnerName: customer, partnerType: 'ORGANIZATION', taxCode: `05${run}77`, isInvestor: true, isCustomer: true, status: 'ACTIVE', email: `sk${run}@example.vn` });
  const p = await api(token, 'POST', '/api/projects', { projectName: `Sao kê E2E ${run}`, investorPartnerId: partner.id, contractValue: 5e9, budgetAmount: 4e9, currencyCode: 'VND', startDate: '2026-12-01', plannedEndDate: '2027-12-31', projectManagerUserId: me.userId });
  await approve(dir, await api(token, 'POST', `/api/projects/${p.id}/submit-activation`));
  const inv = await api(token, 'POST', '/api/ar-invoices', { projectId: p.id, partnerId: partner.id, contractId: null, paymentClaimId: null, invoiceSeries: '1C26TSK', invoiceNo: `20${run}`, invoiceDate: null, subtotalAmount: 2_000_000, vatAmount: 200_000, dueDate: '2026-12-31', description: 'Bán vật tư thừa' });
  const sale = await api(token, 'POST', `/api/ar-invoices/${inv.id}/post`);
  const bank = await api(token, 'POST', '/api/bank-accounts', { accountCode: `SK${run}`, bankName: 'Vietcombank', bankBranch: 'CN Hà Nội', accountNo: `0081${run}`, accountName: 'Công ty sao kê', currencyCode: 'VND', openingBalance: 0, openingDate: '2026-01-01', minimumBalance: 0 });
  const today = new Date(); const vn = `${String(today.getDate()).padStart(2, '0')}/${String(today.getMonth() + 1).padStart(2, '0')}/${today.getFullYear()}`;
  const refs = ['A', 'B', 'C', 'D'].map(x => `FT${x}${run}`);
  const early = await api(token, 'POST', '/api/receipt-vouchers', { partnerId: null, bankAccountId: bank.id, receiptDate: null, bankReference: refs[0], description: 'Tiền về chưa rõ', allocations: [], amount: 1_000_000 });
  const recNo = sale.receivableNo;
  const csv = [
    'NGÂN HÀNG TMCP NGOẠI THƯƠNG VIỆT NAM', `SAO KÊ TÀI KHOẢN ${bank.accountNo}`, '',
    'Ngày giao dịch,Số tham chiếu,Số tiền ghi nợ,Số tiền ghi có,Số dư,Mô tả,Tên đối ứng',
    `${vn},${refs[0]},,"1.000.000","1.000.000",Chuyen tien,`,
    `${vn},${refs[1]},,"2.200.000","3.200.000",CK thanh toan ${recNo.replace(/-/g, '')},${customer.toUpperCase()}`,
    `${vn},${refs[2]},"11.000",,"3.189.000",Phi chuyen tien,`,
    `${vn},${refs[3]},"5.500",,"3.183.500",Phi SMS Banking,`,
    'Tổng cộng,,"16.500","3.200.000",,,',
  ].join('\n');
  const file = path.join(OUT, `..`, `saoke-${run}.csv`);
  fs.writeFileSync(file, '﻿' + csv);
  step(`setup: ${customer}, receivable ${recNo} (2.2 m), account ${bank.accountCode}, receipt ${early.voucherNo} (${refs[0]}), statement file with 4 lines`);

  const browser = await chromium.launch();
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, deviceScaleFactor: 1, locale: 'vi-VN' });
  const page = await ctx.newPage(); watch(page, 'desktop');
  await login(page);
  try {
    // ---- 1. bank menu → statements → import with preview ------------------------------------------------------------------------
    await page.getByRole('searchbox', { name: 'Tìm chức năng' }).fill('ngân hàng');
    await page.getByRole('region', { name: 'Kết quả tìm chức năng' }).getByRole('link', { name: 'Ngân hàng & quỹ tiền mặt' }).click();
    await page.getByRole('heading', { name: 'Ngân hàng & quỹ tiền mặt', level: 1 }).waitFor();
    await page.getByRole('button', { name: 'Đối chiếu sao kê' }).click();
    await page.getByRole('heading', { name: 'Đối chiếu sao kê ngân hàng', level: 1 }).waitFor();
    await page.getByRole('button', { name: 'Nhập sao kê' }).click();
    const d = page.getByRole('dialog', { name: 'Nhập sao kê ngân hàng' });
    await d.getByLabel('Tài khoản ngân hàng').selectOption(String(bank.id));
    await d.getByLabel('Tệp sao kê').setInputFiles(file);
    await d.getByRole('button', { name: 'Đọc tệp' }).click();
    await d.getByText('tiêu đề ở dòng 4').waitFor();
    assert(await d.getByLabel('Tiền vào (ghi có)').inputValue() === '3', 'credit column detected');
    assert(await d.getByLabel('Tiền ra (ghi nợ)').inputValue() === '2', 'debit column detected');
    await d.getByText('3.200.000').first().waitFor();
    assert(await d.getByLabel('Số dư (để đối chiếu cuối kỳ)').inputValue() === '4', 'balance column detected');
    await d.getByText(/Số dư trên tệp khớp từng dòng: đầu kỳ 0.*cuối kỳ 3\.183\.500/).waitFor();
    await shot(page, 'bs-01-preview');
    await d.getByRole('button', { name: 'Nhập 4 giao dịch' }).click();
    await page.getByRole('heading', { name: `saoke-${run}.csv`, level: 1 }).waitFor();
    await page.getByText('3 dòng chưa ghép').waitFor();
    step('import: preview detected header row 4, credit / debit columns; 4 lines imported, the recorded receipt matched by reference');

    // ---- 2. the customer's payment → receipt voucher from the line ----------------------------------------------------------------
    const rowOf = ref => page.getByRole('row').filter({ hasText: ref });
    await rowOf(refs[1]).getByRole('button', { name: 'Xử lý' }).click();
    const r = page.getByRole('dialog', { name: /Xử lý dòng sao kê/ });
    await r.getByText(customer).first().waitFor();
    await r.getByText(`${recNo} ·`).waitFor();
    await shot(page, 'bs-02-resolve');
    await r.getByRole('button', { name: 'Lập phiếu thu từ dòng này' }).click();
    const rv = page.getByRole('dialog', { name: 'Lập phiếu thu từ dòng sao kê' });
    const amt = rv.getByLabel(`Số tiền thu cho ${recNo}`);
    await page.waitForFunction(el => el.value === '2200000', await amt.elementHandle());
    assert(await rv.getByLabel('Số tham chiếu ngân hàng').inputValue() === refs[1], 'reference from the line');
    assert(await rv.getByLabel('Số tiền về').isDisabled(), 'amount locked to the line');
    await rv.getByRole('button', { name: 'Ghi sổ phiếu thu' }).click();
    await page.getByText('Đã lập phiếu thu.').waitFor();
    await rowOf(refs[1]).waitFor({ state: 'detached' });
    step('customer payment: payer and receivable suggested from the description → receipt voucher recorded from the line (amount, date, reference locked)');

    // ---- 3. bank fee recorded, SMS fee ignored ----------------------------------------------------------------------------------
    await rowOf(refs[2]).getByRole('button', { name: 'Xử lý' }).click();
    await r.getByRole('button', { name: 'Lập phiếu chi khác từ dòng này' }).click();
    const cv = page.getByRole('dialog', { name: 'Lập chứng từ từ dòng sao kê' });
    assert(await cv.getByLabel('Diễn giải').inputValue() === 'Phi chuyen tien', 'description from the line');
    assert(await cv.getByLabel('Số tiền').isDisabled(), 'amount locked to the line');
    await cv.getByLabel('Nội dung').selectOption('BANK_FEE');
    await cv.getByRole('button', { name: 'Ghi sổ' }).click();
    await page.getByText('Đã lập phiếu chi khác.').waitFor();
    await rowOf(refs[3]).getByRole('button', { name: 'Xử lý' }).click();
    await r.getByRole('button', { name: 'Bỏ qua dòng này…' }).click();
    const ig = page.getByRole('dialog', { name: 'Bỏ qua dòng sao kê' });
    await ig.getByLabel('Lý do').fill('Phí SMS hạch toán gộp cuối tháng');
    await ig.getByRole('button', { name: 'Bỏ qua' }).click();
    await page.getByText('Không còn dòng chưa ghép').waitFor();
    await page.getByText('Đã xử lý hết').first().waitFor();
    await page.getByLabel('Trạng thái').selectOption('ALL');
    await page.getByText('tự ghép theo số tham chiếu').waitFor();
    await page.getByText('ghi từ dòng sao kê').first().waitFor();
    await page.getByText('Phí SMS hạch toán gộp cuối tháng').waitFor();
    await shot(page, 'bs-03-done', true);
    step('fee recorded as an other payment voucher (PCK) from its line; SMS fee ignored with a reason; every line resolved');

    // ---- 3b. closing balance: bank 3.183.500 vs book 3.189.000 → the ignored SMS fee; then the bank book of the period ------------
    await page.getByText(/^Đối chiếu số dư cuối ngày/).waitFor();
    await page.getByText('3.183.500').first().waitFor();
    await page.getByText('3.189.000').first().waitFor();
    await page.getByText('-5.500').first().waitFor();
    await page.getByText(/1 dòng đã bỏ qua/).waitFor();
    await page.getByRole('link', { name: 'Xem sổ tiền gửi' }).click();
    await page.getByRole('heading', { name: `Sổ tiền gửi ngân hàng · ${bank.accountCode}`, level: 1 }).waitFor();
    await page.getByRole('link', { name: early.voucherNo }).waitFor();
    await page.getByRole('row').filter({ hasText: 'Số dư cuối kỳ' }).getByText('3.189.000').waitFor();
    await shot(page, 'bs-05-book', true);
    const [dl] = await Promise.all([page.waitForEvent('download'), page.getByRole('button', { name: 'Tải CSV' }).click()]);
    const csvOut = fs.readFileSync(await dl.path(), 'utf8');
    assert(csvOut.includes('Số dư cuối kỳ,,,,,3189000'), 'CSV closing balance');
    const [pp] = await Promise.all([ctx.waitForEvent('page'), page.getByRole('button', { name: 'In sổ (S08-DN)' }).click()]);
    watch(pp, 'print');
    await pp.getByRole('heading', { name: 'Sổ tiền gửi ngân hàng' }).waitFor();
    await pp.getByText('Mẫu số S08-DN').waitFor();
    await pp.getByText('Cộng phát sinh trong kỳ').waitFor();
    await shot(pp, 'bs-06-book-print', true);
    await pp.close();
    step('closing balance reconciled (difference −5.500 = ignored SMS fee); bank book of the period with running balance, CSV and print (S08-DN)');

    // ---- 4. balance and the same file again ---------------------------------------------------------------------------------------
    const acc = await api(token, 'GET', `/api/bank-accounts/${bank.id}`);
    assert(acc.balance === 1_000_000 + 2_200_000 - 11_000, `balance ${acc.balance}`);
    await page.goto(`${BASE}/bank-statements?bankAccountId=${bank.id}`);
    await page.getByRole('button', { name: 'Nhập sao kê' }).click();
    assert(await d.getByLabel('Tài khoản ngân hàng').isDisabled(), 'account fixed from the filter');
    await d.getByLabel('Tệp sao kê').setInputFiles(file);
    await d.getByRole('button', { name: 'Đọc tệp' }).click();
    await d.getByText('Bỏ qua, không nhập lại').waitFor();
    assert(await d.getByRole('button', { name: 'Nhập 0 giao dịch' }).isDisabled(), 'nothing new to import');
    await d.getByRole('button', { name: 'Hủy' }).click();
    step(`balance ${acc.balance.toLocaleString('vi-VN')} (receipts + fee only; ignored line moves nothing); same file again → 4 already imported, nothing to import`);

    // ---- 4b. MT940 file of the same account; then a bank API connection (no real bank here: the fetch fails cleanly) -------------
    const yy = d8 => d8.slice(2).replace(/-/g, '');
    const iso = today.toISOString().slice(0, 10);
    const mtRef = `FTM${run}`;
    const mt = [':20:STMT' + run, `:25:VCBVVNVX/${bank.accountNo}`, ':28C:1/1', `:60F:C${yy(iso)}VND3183500,`,
      `:61:${yy(iso)}${yy(iso).slice(2)}C500000,NTRF${mtRef}//${mtRef}`, `:86:/ORDP//NAME/${customer.toUpperCase()}/REMI/TAM UNG`,
      `:62F:C${yy(iso)}VND3683500,`].join('\r\n');
    const mtFile = path.join(OUT, '..', `vcb-${run}.sta`);
    fs.writeFileSync(mtFile, mt);
    await page.getByRole('button', { name: 'Nhập sao kê' }).click();
    await d.getByLabel('Tệp sao kê').setInputFiles(mtFile);
    await d.getByRole('button', { name: 'Đọc tệp' }).click();
    await d.getByText(/Sao kê MT940 · 1 kỳ/).waitFor();
    assert(await d.getByText('Cột của sao kê').count() === 0, 'MT940 has fixed fields: no column choice');
    await d.getByText(/Số dư trên tệp khớp từng dòng/).waitFor();
    await shot(page, 'bs-05-mt940');
    await d.getByRole('button', { name: 'Nhập 1 giao dịch' }).click();
    await page.getByRole('heading', { name: `vcb-${run}.sta`, level: 1 }).waitFor();
    await page.getByText(/· MT940/).first().waitFor();
    fs.rmSync(mtFile, { force: true });
    step('MT940 (.sta): read without column mapping, account checked, balances consistent, imported with its format');

    await page.goto(`${BASE}/bank-statements?bankAccountId=${bank.id}`);
    await page.getByRole('button', { name: 'Kết nối API ngân hàng' }).click();
    const cd = page.getByRole('dialog', { name: 'Kết nối API ngân hàng' });
    await cd.getByLabel('Chuẩn kết nối').selectOption('CONBASE_JSON');
    await cd.getByLabel(/Địa chỉ API/).fill('http://bank-gateway.example.vn/v1');
    await cd.getByRole('button', { name: 'Lưu kết nối' }).click();
    await cd.getByText('Địa chỉ phải bắt đầu bằng https://').waitFor();
    await cd.getByText('Nhập khóa bí mật (API key / token) do ngân hàng cấp.').waitFor();
    await cd.getByLabel(/Địa chỉ API/).fill('https://bank-gateway.example.vn/v1');
    await cd.getByLabel(/Khóa bí mật/).fill('e2e-not-a-real-key');
    await cd.getByLabel(/Bật kết nối/).check();
    await cd.getByRole('button', { name: 'Lưu kết nối' }).click();
    await page.getByText('Đã lưu kết nối ngân hàng.').waitFor();
    await cd.getByText('Đã lưu (không hiển thị lại). Để trống để giữ nguyên.').waitFor();
    assert(await cd.getByLabel(/Khóa bí mật/).inputValue() === '', 'secret never shown again');
    const conns = await api(token, 'GET', '/api/bank-connections');
    const conn = conns.find(x => x.bankAccountId === bank.id);
    assert(conn && conn.hasSecret && !JSON.stringify(conns).includes('e2e-not-a-real-key'), 'secret stored, never returned');
    await cd.getByRole('button', { name: 'Lấy sao kê ngay' }).click();
    await cd.getByText(/Lấy sao kê không thành công/).waitFor({ timeout: 60_000 });
    assert(!(await cd.innerText()).includes('e2e-not-a-real-key'), 'failure message carries no secret');
    await cd.getByText('Lịch sử lấy sao kê').waitFor();
    await shot(page, 'bs-06-connection', true);
    await cd.getByRole('button', { name: 'Đóng' }).last().click();
    step('bank connection: https + secret required, secret write-only, a failed fetch is recorded with a message and changes nothing');

    // ---- 5. mobile ----------------------------------------------------------------------------------------------------------------
    const st = (await api(token, 'GET', `/api/bank-statements?bankAccountId=${bank.id}`)).items.find(x => x.fileName === `saoke-${run}.csv`);
    const m = await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' });
    const mp = await m.newPage(); watch(mp, 'mobile');
    await login(mp);
    await mp.goto(`${BASE}/bank-statements/${st.id}?status=ALL`);
    await mp.getByRole('heading', { name: `saoke-${run}.csv`, level: 1 }).waitFor();
    await mp.locator('p:visible', { hasText: 'Phi chuyen tien' }).first().waitFor();
    await shot(mp, 'bs-04-mobile', true);
    await m.close();
    step('mobile: statement lines as cards');
  } catch (e) {
    await shot(page, 'bs-fail', true).catch(() => {});
    throw e;
  } finally {
    await browser.close();
    fs.rmSync(file, { force: true });
  }
  if (problems.length) { console.error(problems.join('\n')); process.exit(1); }
  console.log('BANK STATEMENTS E2E PASSED');
})().catch(e => { console.error(e); process.exit(1); });
