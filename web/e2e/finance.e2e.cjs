/*
 * Phase-5 end-to-end flow against a running stack (API + web). No mocks.
 *   BASE_URL=http://localhost:5173 TENANT=DEMO ADMIN_USER=admin ADMIN_PASS=... node e2e/finance.e2e.cjs
 * Bank account (UI) → subcontractor acceptance (UI) → director approval → payment claim from the acceptance with the server preview (UI)
 * → approval → payable → weekly payment plan (UI) → approval → payment order (UI).
 * The order's maker sees no confirm button and is refused by the API; the accountant confirms the payment in the UI with a bank reference
 * and an explicit "reconciled with the statement" check → payable PAID, bank balance reduced once, a second confirm / second order is refused.
 * Desktop + mobile screenshots; fails on console errors, 5xx responses or horizontal overflow on mobile.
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
const NEW_PASS = 'Taichinh#E2E12345';
fs.mkdirSync(OUT, { recursive: true });

const problems = [];
function watch(page, tag) {
  page.on('console', m => { if (m.type() === 'error') problems.push(`[${tag}] console: ${m.text()}`); });
  page.on('pageerror', e => problems.push(`[${tag}] pageerror: ${e.message}`));
  page.on('response', r => { if (r.status() >= 500) problems.push(`[${tag}] ${r.status()} ${r.url()}`); });
}
// open a screen from the sidebar: groups may be closed, so go through the menu's own search box
async function menu(page, name) {
  await page.getByRole('searchbox', { name: 'Tìm chức năng' }).fill(name);
  await page.getByRole('region', { name: 'Kết quả tìm chức năng' }).getByRole('link', { name, exact: true }).click();
}
const step = s => console.log(`✔ ${s}`);
const shot = (p, name, full = false) => p.screenshot({ path: `${OUT}/${name}.png`, fullPage: full });
const assert = (c, msg) => { if (!c) throw new Error(`ASSERT: ${msg}`); };

async function login(page, user, pass) {
  await page.goto(`${BASE}/login`);
  await page.getByLabel('Mã doanh nghiệp').fill(TENANT);
  await page.getByLabel('Tên đăng nhập').fill(user);
  await page.getByLabel(/^Mật khẩu\*?$/).fill(pass);
  await page.getByRole('button', { name: 'Đăng nhập' }).click();
}
async function toastText(page, text) { await page.getByRole('status').filter({ hasText: text }).first().waitFor({ timeout: 15000 }); }
async function call(token, method, url, body) {
  const r = await fetch(BASE + url, { method, headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${token}` }, body: body ? JSON.stringify(body) : undefined });
  return { status: r.status, json: await r.json().catch(() => null) };
}
async function api(token, method, url, body) {
  const { status, json } = await call(token, method, url, body);
  if (status >= 300) throw new Error(`${method} ${url} → ${status} ${JSON.stringify(json?.error)}`);
  return json.data;
}
async function pick(scope, label, text, option) {
  await scope.getByLabel(label).fill(text);
  await scope.page().getByRole('option', { name: option ?? new RegExp(text) }).first().click();
}
const loginApi = async (user, pass) => (await api('', 'POST', '/api/auth/login', { tenantCode: TENANT, userName: user, password: pass })).accessToken;
async function activate(user, temp) {
  const t = await loginApi(user, temp);
  await api(t, 'POST', '/api/auth/change-password', { currentPassword: temp, newPassword: NEW_PASS });
  return loginApi(user, NEW_PASS);
}
async function user(token, name, fullName, roleCode, projectId, roles, companies) {
  const u = await api(token, 'POST', '/api/admin/users', { userName: name, fullName, email: `${name}@example.vn`, phone: null, password: 'Temp#Pass12345', userType: 'INTERNAL', partnerId: null, departmentId: null, hrOnlineEmployeeRef: null, companyIds: companies });
  await api(token, 'POST', `/api/admin/users/${u.id}/roles`, { roleId: roles.find(r => r.roleCode === roleCode).id, scopeType: projectId ? 'PROJECT' : 'TENANT', companyId: null, branchId: null, departmentId: null, projectId: projectId ?? null, validFrom: null, validTo: null });
  return activate(name, 'Temp#Pass12345');
}
async function approve(dirToken, instanceId) {
  const tasks = await api(dirToken, 'GET', '/api/workflow/tasks?pageSize=200');
  const t = tasks.items.find(x => x.instanceId === instanceId);
  assert(t, `director has a task for instance ${instanceId}`);
  await api(dirToken, 'POST', `/api/workflow/tasks/${t.taskId}/act`, { action: 'APPROVE', comment: 'Đồng ý (E2E)' });
}
const idFrom = (page, seg) => Number(new URL(page.url()).pathname.split(`/${seg}/`)[1]);
const confirm = async (page, name) => { await page.getByRole('dialog').getByRole('button', { name, exact: true }).click(); };
const isoDate = d => d.toISOString().slice(0, 10);

(async () => {
  const browser = await chromium.launch();
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, deviceScaleFactor: 1, locale: 'vi-VN' });
  const page = await ctx.newPage(); watch(page, 'admin');
  globalThis.__ctxs = [ctx];

  // ---- Setup through the API (flows covered by phase-1..4 E2E) ---------------------------------------------------------------
  const token = await loginApi(ADMIN, ADMIN_PASS);
  const roles = await api(token, 'GET', '/api/admin/roles');
  const me = await api(token, 'GET', '/api/auth/me');
  const companies = me.companies.map(c => c.id);
  const dir = await user(token, `gdtc${run}`, 'Giám đốc tài chính E2E', 'DIRECTOR', null, roles, companies);
  const accName = `kt${run}`;
  const acc = await user(token, accName, 'Kế toán thanh toán E2E', 'ACCOUNTANT', null, roles, companies);
  const investor = await api(token, 'POST', '/api/partners', { partnerName: `CĐT Tài chính E2E ${run}`, partnerType: 'ORGANIZATION', isInvestor: true, isCustomer: true, status: 'ACTIVE', email: `cdt${run}@example.vn` });
  let project = await api(token, 'POST', '/api/projects', { projectName: `Thanh toán E2E ${run}`, investorPartnerId: investor.id, contractValue: 20e9, budgetAmount: 15e9, currencyCode: 'VND', startDate: '2026-12-01', plannedEndDate: '2027-12-31', projectManagerUserId: me.userId });
  await approve(dir, await api(token, 'POST', `/api/projects/${project.id}/submit-activation`));
  project = await api(token, 'GET', `/api/projects/${project.id}`);
  assert(project.status === 'ACTIVE', 'project active');
  const m3 = (await api(token, 'GET', '/api/materials/catalog')).uoms.find(u => u.uomCode === 'M3');
  let boq = await api(token, 'POST', '/api/boqs', { boqName: 'BOQ hợp đồng', boqType: 'CONTRACT', projectId: project.id, currencyCode: 'VND' });
  boq = await api(token, 'POST', `/api/boqs/${boq.id}/items`, { itemNo: 'A', itemType: 'SECTION', description: 'Phần móng', quantity: 0, unitPrice: 0, sortOrder: 1 });
  boq = await api(token, 'POST', `/api/boqs/${boq.id}/items`, { parentItemId: boq.items[0].id, itemNo: 'A.1', itemType: 'WORK', description: 'Bê tông móng M300', uomId: m3.id, quantity: 100, unitPrice: 2_000_000, sortOrder: 2 });
  await approve(dir, (await api(token, 'POST', `/api/boqs/${boq.id}/submit-review`, { note: null })).reviewInstanceId);
  boq = await api(token, 'GET', `/api/boqs/${boq.id}`);
  const a1 = boq.items.find(i => i.itemNo === 'A.1');
  const tax = '0' + String(Math.floor(100_000_000 + Math.random() * 899_999_999));
  await api('', 'POST', '/api/public/vendor-registrations', { tenantCode: TENANT, companyName: `Thầu phụ móng E2E ${run}`, taxCode: tax, email: `${tax}@example.vn`, vendorType: 'SUBCONTRACTOR', phone: '0900000000' });
  const reg = (await api(token, 'GET', `/api/vendors/registrations?search=${tax}`)).items[0];
  const subId = (await api(token, 'POST', `/api/vendors/registrations/${reg.id}/approve`, { createPortalUser: false })).partnerId;
  let contract = await api(token, 'POST', '/api/contracts', {
    contractType: 'SUBCONTRACT', projectId: project.id, partnerId: subId, contractName: `Thi công móng E2E ${run}`, signedDate: '2026-11-10', currencyCode: 'VND',
    originalValue: 0, vatRate: 8, advancePercent: 0, retentionPercent: 5, warrantyMonths: 12, pricingType: 'UNIT_PRICE',
    lines: [{ boqItemId: a1.id, quantity: 60, unitPrice: 1_200_000 }],
    paymentTerms: [{ description: 'Thanh toán theo khối lượng nghiệm thu', termType: 'PROGRESS', percent: 100, dueDays: 15 }],
  });
  contract = await api(token, 'POST', `/api/contracts/${contract.id}/submit`);
  await approve(dir, contract.workflowInstanceId);
  contract = await api(token, 'GET', `/api/contracts/${contract.id}`);
  assert(contract.status === 'ACTIVE' && contract.currentValue === 72_000_000, 'subcontract 60 m3 × 1,200,000 active');
  step(`setup: project ${project.projectCode}, subcontract ${contract.contractNo} 72,000,000 (retention 5 %, VAT 8 %), accountant ${accName}`);

  // ---- 1. Bank account (UI) ----------------------------------------------------------------------------------------------------
  await login(page, ADMIN, ADMIN_PASS);
  await page.getByRole('heading', { name: 'Bảng điều khiển' }).waitFor();
  await menu(page, 'Ngân hàng & quỹ tiền mặt');
  await page.getByRole('heading', { name: 'Ngân hàng & quỹ tiền mặt' }).waitFor();
  await page.getByRole('button', { name: 'Thêm tài khoản' }).click();
  let d = page.getByRole('dialog');
  const bankCode = `TK${run}`;
  await d.getByLabel('Mã tài khoản').fill(bankCode);
  await d.getByLabel('Ngân hàng').fill('Vietcombank');
  await d.getByLabel('Chi nhánh').fill('CN Sài Gòn');
  await d.getByLabel('Số tài khoản').fill(`0071${run}`);
  await d.getByLabel('Tên chủ tài khoản').fill('Công ty CP Xây dựng Conbase');
  await d.getByLabel(/^Số dư đầu kỳ\*?$/).fill('500000000');
  await d.getByLabel('Ngày số dư đầu kỳ').fill('2026-11-01');
  await d.getByRole('button', { name: 'Lưu' }).click();
  await page.waitForURL(/\/bank-accounts\/\d+$/);
  const bankId = idFrom(page, 'bank-accounts');
  let bank = await api(token, 'GET', `/api/bank-accounts/${bankId}`);
  assert(bank.accountCode === bankCode && bank.balance === 500_000_000, 'bank account with 500,000,000 opening balance');
  await shot(page, 'p5-01-bank-account', true);
  step(`bank account ${bankCode} created in the UI, balance 500,000,000`);

  // ---- 2. Acceptance (UI) → submit → director approval -------------------------------------------------------------------------
  await menu(page, 'Nghiệm thu khối lượng thầu phụ');
  await page.getByRole('heading', { name: 'Nghiệm thu khối lượng thầu phụ' }).waitFor();
  await page.getByRole('button', { name: 'Lập biên bản' }).click();
  d = page.getByRole('dialog');
  await pick(d, 'Dự án', project.projectCode);
  await d.getByLabel('Loại nghiệm thu').selectOption('SUBCONTRACTOR');
  await d.getByLabel('Hợp đồng').selectOption(String(contract.id));
  await d.getByLabel('Khối lượng đợt này A.1').fill('70');
  await d.getByRole('button', { name: 'Lưu nháp' }).click();
  await d.getByRole('alert').first().waitFor();                       // 70 m3 > 60 m3 under contract
  assert(page.url().endsWith('/acceptances/subcontract'), 'over-contract acceptance is not saved');
  await d.getByLabel('Khối lượng đợt này A.1').fill('30');
  await d.getByText('36.000.000').first().waitFor();
  await d.getByRole('button', { name: 'Lưu nháp' }).click();
  await page.waitForURL(/\/acceptances\/\d+$/);
  const accId = idFrom(page, 'acceptances');
  await page.getByRole('button', { name: 'Trình duyệt' }).click();
  await confirm(page, 'Trình duyệt');
  await toastText(page, 'Đã trình duyệt');
  let acceptance = await api(token, 'GET', `/api/acceptances/${accId}`);
  await approve(dir, acceptance.workflowInstanceId);
  acceptance = await api(token, 'GET', `/api/acceptances/${accId}`);
  assert(acceptance.status === 'APPROVED' && acceptance.totalAmount === 36_000_000, `acceptance approved at 36,000,000 (got ${acceptance.status} ${acceptance.totalAmount})`);
  await page.reload();
  await page.getByText('Đã duyệt', { exact: true }).first().waitFor();
  await shot(page, 'p5-02-acceptance-approved', true);
  step(`acceptance ${acceptance.acceptanceNo} (30 m3) created in the UI – 70 m3 refused – approved: 36,000,000`);

  // ---- 3. Payment claim from the acceptance (UI, server preview) → approval → payable ----------------------------------------
  await menu(page, 'Hồ sơ thanh toán');
  await page.getByRole('heading', { name: 'Hồ sơ thanh toán' }).waitFor();
  await page.getByRole('button', { name: 'Lập hồ sơ' }).click();
  d = page.getByRole('dialog');
  await pick(d, 'Dự án', project.projectCode);
  await d.getByLabel('Hợp đồng').selectOption(String(contract.id));
  await d.getByRole('checkbox', { name: new RegExp(acceptance.acceptanceNo) }).check();
  await d.getByText('Đề nghị thanh toán').waitFor();
  await d.getByText('37.080.000').first().waitFor();                  // 36M − 5 % retention 1.8M + 8 % VAT 2.88M
  await shot(page, 'p5-03-claim-preview');
  await d.getByRole('button', { name: 'Lưu nháp' }).click();
  await page.waitForURL(/\/payment-claims\/\d+$/);
  const claimId = idFrom(page, 'payment-claims');
  await page.getByRole('button', { name: 'Trình duyệt' }).click();
  await confirm(page, 'Trình duyệt');
  await toastText(page, 'Đã trình duyệt');
  let claim = await api(token, 'GET', `/api/payment-claims/${claimId}`);
  await approve(dir, claim.workflowInstanceId);
  claim = await api(token, 'GET', `/api/payment-claims/${claimId}`);
  assert(claim.netAmount === 37_080_000 && claim.payableId, `claim approved, net 37,080,000 with a payable (got ${claim.status} ${claim.netAmount})`);
  let payable = await api(token, 'GET', `/api/payables/${claim.payableId}`);
  assert(payable.amount === 37_080_000 && payable.paidAmount === 0, 'payable 37,080,000 open');
  const dup = await call(token, 'POST', '/api/payment-claims', { contractId: contract.id, acceptanceIds: [accId] });
  assert(dup.json?.error?.code === 'ACCEPTANCE_ALREADY_CLAIMED', `an acceptance cannot be claimed twice (got ${dup.status} ${dup.json?.error?.code})`);
  await page.reload();
  await page.getByText('Biên bản nghiệm thu').first().waitFor();
  await shot(page, 'p5-04-claim-approved', true);
  step(`claim ${claim.claimNo} from the acceptance in the UI: preview 37,080,000, approved → payable ${payable.payableNo}; claiming the acceptance again is refused`);

  // ---- 4. Weekly payment plan (UI) → approval → payment order (UI) ---------------------------------------------------------
  const week = new Date(); week.setDate(week.getDate() + 7 * (3 + (Number(run) % 600)));
  await menu(page, 'Kế hoạch chi');
  await page.getByRole('heading', { name: 'Kế hoạch chi' }).waitFor();
  await page.getByRole('button', { name: 'Lập kế hoạch' }).click();
  d = page.getByRole('dialog');
  await d.getByLabel('Một ngày trong tuần').fill(isoDate(week));
  await d.getByLabel('Ghi chú').fill(`Chi thầu phụ móng E2E ${run}`);
  await d.getByRole('button', { name: 'Lập', exact: true }).click();
  await page.waitForURL(/\/payment-plans\/\d+$/);
  const planId = idFrom(page, 'payment-plans');
  await page.getByRole('button', { name: 'Thêm khoản chi' }).click();
  d = page.getByRole('dialog');
  await d.getByLabel('Công nợ phải trả').selectOption(String(payable.id));
  assert(await d.getByLabel('Số tiền đề xuất').inputValue() === '37080000', 'amount defaults to the unscheduled balance');
  await d.getByLabel('Tài khoản chi dự kiến').selectOption(String(bankId));
  await d.getByRole('button', { name: 'Thêm', exact: true }).click();
  await toastText(page, 'Đã thêm khoản chi');
  payable = await api(token, 'GET', `/api/payables/${payable.id}`);
  assert(payable.scheduledAmount === 37_080_000, 'the payable is reserved by the plan line');
  const other = await api(token, 'POST', '/api/payment-plans', { weekDate: isoDate(new Date(week.getTime() + 7 * 86400000)) });
  const over = await call(token, 'POST', `/api/payment-plans/${other.id}/lines`, { payableId: payable.id, amount: 1 });
  assert(over.json?.error?.code === 'PAYABLE_OVER_SCHEDULED', `a payable cannot be scheduled twice (got ${over.status} ${over.json?.error?.code})`);
  await api(token, 'POST', `/api/payment-plans/${other.id}/cancel`);
  await page.getByRole('button', { name: 'Trình duyệt' }).click();
  await confirm(page, 'Trình duyệt');
  await toastText(page, 'Đã trình duyệt');
  let plan = await api(token, 'GET', `/api/payment-plans/${planId}`);
  await approve(dir, plan.workflowInstanceId);
  await page.reload();
  await page.getByRole('button', { name: 'Lập lệnh chi' }).click();
  d = page.getByRole('dialog');
  await d.getByRole('button', { name: 'Lập lệnh chi' }).click();
  await toastText(page, 'Đã lập lệnh chi');
  plan = await api(token, 'GET', `/api/payment-plans/${planId}`);
  const line = plan.lines[0];
  assert(plan.status === 'EXECUTING' || plan.status === 'APPROVED', `plan approved/executing (got ${plan.status})`);
  const second = await call(token, 'POST', `/api/payment-plans/${planId}/lines/${line.id}/order`, { bankAccountId: bankId });
  assert(second.json?.error?.code === 'ORDER_EXISTS', `one live order per plan line (got ${second.status} ${second.json?.error?.code})`);
  bank = await api(token, 'GET', `/api/bank-accounts/${bankId}`);
  assert(bank.balance === 500_000_000 && bank.pendingOut === 37_080_000, `creating the order moves no money: balance unchanged, 37,080,000 pending (got ${bank.balance} / ${bank.pendingOut})`);
  await shot(page, 'p5-05-plan-ordered', true);
  step(`plan ${plan.planNo} created in the UI, approved, order created in the UI: balance unchanged, a second order / second schedule refused`);

  // ---- 5. Maker cannot confirm; the accountant confirms with the bank reference (UI) ---------------------------------------
  await page.goto(`${BASE}/payment-orders?planId=${planId}`);
  await page.getByText(line.payableNo).first().waitFor();
  assert(await page.getByRole('button', { name: 'Xác nhận chi' }).count() === 0, 'the order maker has no confirm button');
  const orders = await api(token, 'GET', `/api/payment-orders?planId=${planId}`);
  const order = orders.items[0];
  const self = await call(token, 'POST', `/api/payment-orders/${order.id}/confirm`, { bankReference: `FT${run}X` });
  assert(self.status === 403, `the maker is refused by the API too (got ${self.status})`);
  await shot(page, 'p5-06-orders-maker');

  const actx = await browser.newContext({ viewport: { width: 1440, height: 900 }, deviceScaleFactor: 1, locale: 'vi-VN' });
  globalThis.__ctxs.push(actx);
  const ap = await actx.newPage(); watch(ap, 'accountant');
  await login(ap, accName, NEW_PASS);
  await ap.getByRole('heading', { name: 'Bảng điều khiển' }).waitFor();
  await ap.goto(`${BASE}/payment-orders?planId=${planId}`);
  await ap.getByRole('button', { name: 'Xác nhận chi' }).click();
  d = ap.getByRole('dialog');
  const ref = `FT26${run}`;
  await d.getByLabel('Số tham chiếu ngân hàng').fill(ref);
  await d.getByRole('button', { name: 'Xác nhận đã chi' }).click();
  await d.getByText('Xác nhận bạn đã đối chiếu chứng từ ngân hàng.').waitFor();   // statement check is mandatory
  bank = await api(token, 'GET', `/api/bank-accounts/${bankId}`);
  assert(bank.balance === 500_000_000, 'nothing posted without the statement check');
  await d.getByRole('checkbox').check();
  await shot(ap, 'p5-07-confirm-dialog');
  await d.getByRole('button', { name: 'Xác nhận đã chi' }).click();
  await toastText(ap, 'Đã xác nhận chi');
  await ap.getByText(`TC ${ref}`).first().waitFor();
  await shot(ap, 'p5-08-order-confirmed', true);
  payable = await api(token, 'GET', `/api/payables/${payable.id}`);
  assert(payable.paidAmount === 37_080_000 && payable.status === 'PAID', `payable PAID (got ${payable.status} ${payable.paidAmount})`);
  bank = await api(token, 'GET', `/api/bank-accounts/${bankId}`);
  assert(bank.balance === 500_000_000 - 37_080_000 && bank.pendingOut === 0, `bank debited exactly once (got ${bank.balance})`);
  const again = await call(acc, 'POST', `/api/payment-orders/${order.id}/confirm`, { bankReference: `FT26${run}B` });
  assert(again.json?.error?.code === 'ALREADY_CONFIRMED', `a second confirmation is refused (got ${again.status} ${again.json?.error?.code})`);
  const reorder = await call(token, 'POST', `/api/payment-plans/${planId}/lines/${line.id}/order`, { bankAccountId: bankId });
  assert(reorder.status >= 400 && reorder.status < 500, `a paid line cannot be ordered again (got ${reorder.status})`);
  bank = await api(token, 'GET', `/api/bank-accounts/${bankId}`);
  assert(bank.balance === 500_000_000 - 37_080_000, 'balance unchanged after the refused attempts');
  const sum = await api(token, 'GET', `/api/projects/${project.id}/cost-summary`);
  assert(sum.paymentReconciled === true, 'settled cost reconciles with confirmed payments');
  await ap.goto(`${BASE}/bank-accounts/${bankId}`);
  await ap.getByText(ref).first().waitFor();
  await shot(ap, 'p5-09-bank-transactions', true);
  step(`accountant confirmed with reference ${ref} in the UI: payable PAID, bank 462,920,000; second confirm and re-order refused`);

  // ---- 6. Contract finance tab -------------------------------------------------------------------------------------------------
  await page.goto(`${BASE}/contracts/${contract.id}?tab=finance`);
  await page.getByText(claim.claimNo).first().waitFor();
  await shot(page, 'p5-10-contract-finance', true);
  step('contract "Thanh toán & quyết toán" tab lists the claim and debts');

  // ---- 7. Mobile ---------------------------------------------------------------------------------------------------------------
  const mctx = await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' });
  globalThis.__ctxs.push(mctx);
  const m = await mctx.newPage(); watch(m, 'mobile');
  await login(m, accName, NEW_PASS);
  await m.getByRole('heading', { name: 'Bảng điều khiển' }).locator('visible=true').first().waitFor();
  for (const [url, name, text] of [[`/payment-orders?planId=${planId}`, 'p5-m1-orders', ref], [`/payment-plans/${planId}`, 'p5-m2-plan', 'Khoản chi'],
    [`/payment-claims/${claimId}`, 'p5-m3-claim', 'Giá trị thanh toán'], [`/bank-accounts/${bankId}`, 'p5-m4-bank', ref]]) {
    await m.goto(BASE + url);
    await m.getByText(text).locator('visible=true').first().waitFor();
    const overflow = (await m.evaluate(() => document.documentElement.scrollWidth)) - m.viewportSize().width;
    assert(overflow <= 1, `${url}: no horizontal overflow on mobile (got ${overflow}px)`);
    await shot(m, name);
  }
  step('accountant on mobile: orders, plan, claim and bank account render without horizontal overflow');

  await browser.close();
  if (problems.length) { console.error('Problems:\n' + problems.join('\n')); process.exit(1); }
  console.log('PHASE-5 E2E PASSED');
})().catch(async e => { console.error(e); try { for (const c of globalThis.__ctxs ?? []) for (const pg of c.pages()) await pg.screenshot({ path: `${OUT}/p5-FAIL-${c.pages().indexOf(pg)}.png`, fullPage: true }); } catch { /* ignore */ } process.exit(1); });
