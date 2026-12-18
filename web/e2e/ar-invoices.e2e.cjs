/*
 * Sales invoices ("hóa đơn bán ra") against a running stack (API + web). No mocks.
 *   BASE_URL=http://localhost:5173 TENANT=DEMO ADMIN_USER=admin ADMIN_PASS=... node e2e/ar-invoices.e2e.cjs
 * Setup (API): active project, investor contract 30 m3 × 1,500,000 (VAT 10 %), approved acceptance, claim sent and certified by the investor.
 * UI: the certified claim shows as "not yet invoiced" → invoice prefilled from it (VAT 10 %), validation, posted: no second receivable →
 * a further invoice for the claim is refused (cap) → another sale with VAT 8 % creates its receivable → cancelling it (reason) cancels the receivable.
 * Desktop + mobile; fails on console errors, 5xx or horizontal overflow.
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
const today = new Date(Date.now() - new Date().getTimezoneOffset() * 60000).toISOString().slice(0, 10);
const NEW_PASS = 'Hoadon#E2E123456';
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
  // ---- setup through the API (flows covered by the finance E2E) ---------------------------------------------------------------
  const token = await loginApi(ADMIN, ADMIN_PASS);
  const roles = await api(token, 'GET', '/api/admin/roles');
  const me = await api(token, 'GET', '/api/auth/me');
  const companies = me.companies.map(c => c.id);
  const dir = await user(token, `gdhd${run}`, 'Giám đốc E2E hóa đơn', 'DIRECTOR', roles, companies);
  const acc = await user(token, `kthd${run}`, 'Kế toán E2E hóa đơn', 'ACCOUNTANT', roles, companies);
  const investor = await api(token, 'POST', '/api/partners', { partnerName: `CĐT Hóa đơn E2E ${run}`, partnerType: 'ORGANIZATION', taxCode: `03${run}99`, isInvestor: true, isCustomer: true, status: 'ACTIVE', email: `hd${run}@example.vn` });
  let project = await api(token, 'POST', '/api/projects', { projectName: `Hóa đơn bán ra E2E ${run}`, investorPartnerId: investor.id, contractValue: 5e9, budgetAmount: 4e9, currencyCode: 'VND', startDate: '2026-12-01', plannedEndDate: '2027-12-31', projectManagerUserId: me.userId });
  await approve(dir, await api(token, 'POST', `/api/projects/${project.id}/submit-activation`));
  project = await api(token, 'GET', `/api/projects/${project.id}`);
  const m3 = (await api(token, 'GET', '/api/materials/catalog')).uoms.find(u => u.uomCode === 'M3');
  let boq = await api(token, 'POST', '/api/boqs', { boqName: 'BOQ hợp đồng', boqType: 'CONTRACT', projectId: project.id, currencyCode: 'VND' });
  boq = await api(token, 'POST', `/api/boqs/${boq.id}/items`, { itemNo: 'A', itemType: 'SECTION', description: 'Phần móng', quantity: 0, unitPrice: 0, sortOrder: 1 });
  boq = await api(token, 'POST', `/api/boqs/${boq.id}/items`, { parentItemId: boq.items[0].id, itemNo: 'A.1', itemType: 'WORK', description: 'Bê tông móng M300', uomId: m3.id, quantity: 100, unitPrice: 2_000_000, sortOrder: 2 });
  await approve(dir, (await api(token, 'POST', `/api/boqs/${boq.id}/submit-review`, { note: null })).reviewInstanceId);
  boq = await api(token, 'GET', `/api/boqs/${boq.id}`);
  const a1 = boq.items.find(i => i.itemNo === 'A.1');
  let contract = await api(token, 'POST', '/api/contracts', {
    contractType: 'INVESTOR', projectId: project.id, partnerId: investor.id, contractName: `Thi công móng – CĐT E2E ${run}`, signedDate: '2026-11-10', currencyCode: 'VND',
    originalValue: 0, vatRate: 10, advancePercent: 0, retentionPercent: 0, warrantyMonths: 12, pricingType: 'UNIT_PRICE',
    lines: [{ boqItemId: a1.id, quantity: 30, unitPrice: 1_500_000 }],
    paymentTerms: [{ description: 'Thanh toán theo khối lượng nghiệm thu', termType: 'PROGRESS', percent: 100, dueDays: 30 }],
  });
  contract = await api(token, 'POST', `/api/contracts/${contract.id}/submit`);
  await approve(dir, contract.workflowInstanceId);
  let acceptance = await api(token, 'POST', '/api/acceptances', { acceptanceType: 'INVESTOR', projectId: project.id, contractId: contract.id, lines: [{ boqItemId: a1.id, quantity: 20, note: null }] });
  acceptance = await api(token, 'POST', `/api/acceptances/${acceptance.id}/submit`);
  await approve(dir, acceptance.workflowInstanceId);
  let claim = await api(token, 'POST', '/api/payment-claims', { contractId: contract.id, acceptanceIds: [acceptance.id] });
  claim = await api(token, 'POST', `/api/payment-claims/${claim.id}/submit`);
  await approve(dir, claim.workflowInstanceId);
  claim = await api(acc, 'POST', `/api/payment-claims/${claim.id}/certify`, { certifiedAmount: 33_000_000, certifiedDate: null });
  assert(claim.status === 'CERTIFIED' && claim.grossAmount === 30_000_000, `claim certified, 30,000,000 of work (got ${claim.status} ${claim.grossAmount})`);
  const receivablesBefore = (await api(token, 'GET', `/api/receivables?contractId=${contract.id}`)).total;
  step(`setup: project ${project.projectCode}, contract ${contract.contractNo}, claim ${claim.claimNo} certified (30,000,000 + VAT 10 %)`);

  const browser = await chromium.launch();
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, deviceScaleFactor: 1, locale: 'vi-VN' });
  const page = await ctx.newPage(); watch(page, 'desktop');
  await login(page);

  // ---- 1. the certified claim is waiting for its invoice; invoice it from the list ------------------------------------------
  await page.getByRole('searchbox', { name: 'Tìm chức năng' }).fill('hóa đơn bán');
  await page.getByRole('region', { name: 'Kết quả tìm chức năng' }).getByRole('link', { name: 'Hóa đơn bán ra', exact: true }).click();
  await page.getByRole('heading', { name: 'Hóa đơn bán ra', level: 1 }).waitFor();
  await page.goto(`${BASE}/ar-invoices?projectId=${project.id}`);
  await page.getByText('Hồ sơ đã được chủ đầu tư xác nhận, chưa xuất đủ hóa đơn').waitFor();
  await page.getByRole('link', { name: claim.claimNo }).waitFor();
  await shot(page, 'ar-01-uninvoiced');
  await page.getByRole('button', { name: `Lập hóa đơn cho hồ sơ ${claim.claimNo}` }).click();
  let d = page.getByRole('dialog', { name: 'Lập hóa đơn bán ra' });
  let l1 = d.getByRole('group', { name: 'Dòng 1' });
  assert(await l1.getByLabel('Thành tiền').inputValue() === '30000000', 'prefilled with the uninvoiced value of work');
  assert(await l1.getByLabel('Thuế suất').inputValue() === '10', 'rate 10 % from the contract');
  assert(await l1.getByLabel('Tiền thuế').inputValue() === '3000000', 'VAT computed');
  assert(await d.getByLabel('Hồ sơ thanh toán').inputValue() === String(claim.id), 'claim preselected');
  await d.getByRole('button', { name: 'Lưu nháp' }).click();
  await d.getByText('Nhập số hóa đơn.').waitFor();                                   // client validation
  const no1 = `00${run}`;
  await d.getByLabel('Ký hiệu hóa đơn').fill('1C26TAA');
  await d.getByLabel('Số hóa đơn').fill(no1);
  assert(await d.getByText('Nhập số hóa đơn.').count() === 0, 'error cleared on edit');
  await shot(page, 'ar-02-form');
  await d.getByRole('button', { name: 'Lưu nháp' }).click();
  await page.waitForURL(/\/ar-invoices\/\d+$/);
  const inv1 = Number(new URL(page.url()).pathname.split('/').pop());
  await page.getByRole('heading', { name: `Hóa đơn bán ra 1C26TAA/${no1}` }).waitFor();
  await page.getByRole('button', { name: 'Ghi sổ' }).click();
  await page.getByRole('dialog', { name: 'Ghi sổ hóa đơn bán ra' }).getByText(/Không tạo thêm công nợ phải thu/).waitFor();
  await page.getByRole('dialog', { name: 'Ghi sổ hóa đơn bán ra' }).getByRole('button', { name: 'Ghi sổ' }).click();
  await page.getByText('Đã ghi sổ hóa đơn.').waitFor();
  await page.getByText('Theo hồ sơ thanh toán / tạm ứng của hợp đồng (không tạo thêm)').waitFor();
  const posted = await api(token, 'GET', `/api/ar-invoices/${inv1}`);
  assert(posted.status === 'POSTED' && posted.receivableId === null && posted.totalAmount === 33_000_000, 'posted 33,000,000, no receivable of its own');
  assert((await api(token, 'GET', `/api/receivables?contractId=${contract.id}`)).total === receivablesBefore, 'no second receivable for the contract');
  await shot(page, 'ar-03-posted', true);
  step(`invoice 1C26TAA/${no1} prefilled from ${claim.claimNo}, validated, posted: 33,000,000, no second receivable`);

  // ---- 2. the claim is fully invoiced: a further invoice for it is refused by the server ----------------------------------
  await page.goto(`${BASE}/ar-invoices?projectId=${project.id}`);
  await page.getByRole('heading', { name: 'Hóa đơn bán ra', level: 1 }).waitFor();
  assert(await page.getByText('Hồ sơ đã được chủ đầu tư xác nhận, chưa xuất đủ hóa đơn').count() === 0, 'claim no longer waiting');
  await page.getByRole('button', { name: 'Lập hóa đơn' }).click();
  d = page.getByRole('dialog', { name: 'Lập hóa đơn bán ra' });
  await pick(d, 'Dự án', project.projectCode);
  await d.getByRole('combobox', { name: /^Hợp đồng chủ đầu tư/ }).selectOption(String(contract.id));
  await d.getByLabel('Hồ sơ thanh toán').selectOption(String(claim.id));
  await d.getByLabel('Số hóa đơn').fill(`01${run}`);
  l1 = d.getByRole('group', { name: 'Dòng 1' });
  await l1.getByLabel('Tên hàng hóa, dịch vụ').fill('Khối lượng bổ sung');
  await l1.getByLabel('Thành tiền').fill('1000000');
  await l1.getByLabel('Thuế suất').selectOption('10');
  assert(await l1.getByLabel('Tiền thuế').inputValue() === '100000', 'VAT computed from the rate');
  expected.push('POST /api/ar-invoices 422');
  await d.getByRole('button', { name: 'Lưu nháp' }).click();
  await d.getByText(/vượt giá trị khối lượng của hồ sơ/).waitFor();
  await shot(page, 'ar-04-cap');
  await d.getByRole('button', { name: 'Hủy bỏ' }).click();
  step('a further invoice for the fully invoiced claim is refused (claim cap)');

  // ---- 3. another sale: VAT 8 %, posting creates its receivable; cancelling cancels it ----------------------------------------
  await page.getByRole('button', { name: 'Lập hóa đơn' }).click();
  d = page.getByRole('dialog', { name: 'Lập hóa đơn bán ra' });
  await d.getByLabel('Bán hàng, dịch vụ khác').check();
  await pick(d, 'Dự án', project.projectCode);
  await pick(d, 'Khách hàng', `CĐT Hóa đơn E2E ${run}`);
  const no2 = `02${run}`;
  await d.getByLabel('Số hóa đơn').fill(no2);
  l1 = d.getByRole('group', { name: 'Dòng 1' });
  await l1.getByLabel('Tên hàng hóa, dịch vụ').fill('Thép D16 thừa sau thi công');
  await l1.getByLabel('Đơn vị tính').fill('tấn');
  await l1.getByLabel('Số lượng').fill('2');
  await l1.getByLabel('Đơn giá').fill('2500000');
  assert(await l1.getByLabel('Thành tiền').inputValue() === '5000000', 'amount = quantity × price');
  await l1.getByLabel('Thuế suất').selectOption('8');
  await d.getByRole('button', { name: 'Thêm dòng' }).click();
  const l2 = d.getByRole('group', { name: 'Dòng 2' });
  await l2.getByLabel('Tên hàng hóa, dịch vụ').fill('Dịch vụ hướng dẫn sử dụng');
  await l2.getByLabel('Thành tiền').fill('500000');
  await l2.getByLabel('Thuế suất').selectOption('KCT');
  await d.getByText('5.900.000').first().waitFor();                                        // 5,000,000 + 400,000 + 500,000
  await d.getByLabel('Diễn giải').fill('Bán thép thừa sau thi công');
  await d.getByRole('button', { name: 'Lưu nháp' }).click();
  await page.waitForURL(/\/ar-invoices\/\d+$/);
  const inv2 = Number(new URL(page.url()).pathname.split('/').pop());
  await page.getByRole('button', { name: 'Ghi sổ' }).click();
  await page.getByRole('dialog', { name: 'Ghi sổ hóa đơn bán ra' }).getByRole('button', { name: 'Ghi sổ' }).click();
  await page.getByText('Đã ghi sổ hóa đơn.').waitFor();
  let sale = await api(token, 'GET', `/api/ar-invoices/${inv2}`);
  assert(sale.receivableId && sale.receivableStatus === 'OPEN' && sale.totalAmount === 5_900_000 && sale.lines.length === 2,
    'other sale posted with two lines and its own receivable 5,900,000');
  await page.getByRole('table', { name: 'Dòng hàng của hóa đơn' }).getByText('Dịch vụ hướng dẫn sử dụng').waitFor();

  // ---- 3b. adjustment: −1,000,000 at 8 % lowers the receivable to 4,820,000 -------------------------------------------------
  await page.getByRole('button', { name: 'Lập HĐ điều chỉnh' }).click();
  d = page.getByRole('dialog', { name: `Lập hóa đơn điều chỉnh cho ${no2}` });
  await d.getByText('Điều chỉnh cho hóa đơn').waitFor();
  const noAdj = `03${run}`;
  await d.getByLabel('Số hóa đơn').fill(noAdj);
  l1 = d.getByRole('group', { name: 'Dòng 1' });
  await l1.getByLabel('Tên hàng hóa, dịch vụ').fill('Giảm giá thép D16 do giao thiếu');
  await l1.getByLabel('Thành tiền').fill('-1000000');
  await l1.getByLabel('Thuế suất').selectOption('8');
  await d.getByRole('button', { name: 'Lưu nháp' }).click();
  await d.getByText('Nhập lý do điều chỉnh.').waitFor();
  await d.getByLabel('Lý do điều chỉnh').fill('Giao thiếu 0,4 tấn');
  await d.getByLabel('Văn bản thỏa thuận với người mua').fill('BB-01 ngày hôm nay');
  await shot(page, 'ar-05a-adjust-form');
  await d.getByRole('button', { name: 'Lưu nháp' }).click();
  await page.getByRole('heading', { name: `Hóa đơn điều chỉnh ${noAdj}` }).waitFor();
  const adjId = Number(new URL(page.url()).pathname.split('/').pop());
  await page.getByText(`Điều chỉnh cho hóa đơn ${no2}`, { exact: false }).waitFor();
  await page.getByRole('button', { name: 'Ghi sổ' }).click();
  await page.getByRole('dialog', { name: 'Ghi sổ hóa đơn bán ra' }).getByText(/Giảm công nợ của hóa đơn/).waitFor();
  await page.getByRole('dialog', { name: 'Ghi sổ hóa đơn bán ra' }).getByRole('button', { name: 'Ghi sổ' }).click();
  await page.getByText('Đã ghi sổ hóa đơn.').waitFor();
  const rcv = await api(token, 'GET', `/api/receivables/${sale.receivableId}`);
  assert(rcv.amount === 4_820_000, `receivable lowered to 4,820,000 (got ${rcv.amount})`);
  await shot(page, 'ar-05b-adjustment', true);
  // the original now lists its adjustment and can no longer be cancelled or replaced
  await page.goto(`${BASE}/ar-invoices/${inv2}`);
  await page.getByText(/Sau 1 hóa đơn điều chỉnh đã ghi sổ/).waitFor();
  assert(await page.getByRole('button', { name: 'Hủy hóa đơn' }).count() === 0, 'no cancel while an adjustment is posted');
  assert(await page.getByRole('button', { name: 'Lập HĐ thay thế' }).count() === 0, 'no replacement while an adjustment is posted');
  step(`adjustment ${noAdj}: −1,080,000, receivable ${sale.receivableNo} lowered to 4,820,000`);

  // ---- 3c. output VAT register: groups KCT / 8 %, the adjustment signed with its note; print ---------------------------------
  await page.goto(`${BASE}/ar-invoices?projectId=${project.id}`);
  await page.getByRole('button', { name: 'Bảng kê thuế GTGT đầu ra' }).click();
  await page.getByRole('heading', { name: 'Bảng kê thuế GTGT đầu ra', level: 1 }).waitFor();
  await page.goto(`${BASE}/ar-invoices/vat-register?projectId=${project.id}`);
  const reg = page.getByRole('table', { name: /Bảng kê hóa đơn bán ra/ });
  await reg.getByText('Hàng hóa, dịch vụ không chịu thuế GTGT', { exact: false }).waitFor();
  await reg.getByText('Hàng hóa, dịch vụ chịu thuế suất thuế GTGT 8%', { exact: false }).waitFor();
  await reg.getByText(`Điều chỉnh HĐ ${no2}`, { exact: false }).waitFor();
  const regApi = await api(token, 'GET', `/api/ar-invoices/vat-register?from=${today}&to=${today}&projectId=${project.id}`);
  const g8 = regApi.groups.find(g => g.vatRateCode === '8');
  assert(g8 && g8.amount === 4_000_000 && g8.vatAmount === 320_000, `8 % group nets the adjustment (got ${g8 && g8.amount})`);
  assert(regApi.groups.find(g => g.vatRateCode === '10').amount === 30_000_000, 'contract invoice in the 10 % group');
  await shot(page, 'ar-05c-vat-register', true);
  const pp = await ctx.newPage(); watch(pp, 'print');
  await pp.goto(`${BASE}/print/ar-invoices/vat-register?from=${today}&to=${today}&projectId=${project.id}`);
  await pp.getByRole('heading', { name: 'Bảng kê hóa đơn, chứng từ hàng hóa, dịch vụ bán ra' }).waitFor();
  await pp.getByText('Tổng doanh thu hàng hóa, dịch vụ bán ra').waitFor();
  await shot(pp, 'ar-05d-vat-register-print', true);
  await pp.close();
  step('VAT register: KCT / 8 % / 10 % groups, adjustment signed with its note, print page');

  // cancel the adjustment (receivable restored), then the original can be cancelled again
  await api(token, 'POST', `/api/ar-invoices/${adjId}/cancel`, { reason: 'Đã giao đủ' });
  assert((await api(token, 'GET', `/api/receivables/${sale.receivableId}`)).amount === 5_900_000, 'receivable restored to 5,900,000');
  await page.goto(`${BASE}/ar-invoices/${inv2}`);
  await page.getByRole('heading', { name: `Hóa đơn bán ra ${no2}` }).waitFor();
  await page.getByRole('link', { name: sale.receivableNo }).click();
  await page.getByRole('heading', { name: `Công nợ phải thu ${sale.receivableNo}` }).waitFor();
  await page.getByRole('link', { name: no2 }).waitFor();                                  // receivable links back to its invoice
  assert(await page.getByRole('button', { name: 'Hủy', exact: true }).count() === 0, 'an invoice receivable is cancelled only through its invoice');
  await page.getByRole('link', { name: no2 }).click();
  await page.getByRole('button', { name: 'Hủy hóa đơn' }).click();
  const cd = page.getByRole('dialog', { name: 'Hủy hóa đơn bán ra' });
  await cd.getByRole('button', { name: 'Hủy hóa đơn' }).click();
  await cd.getByText('Vui lòng nhập lý do.').waitFor();
  await cd.getByLabel('Lý do').fill('Khách hàng trả lại hàng');
  await cd.getByRole('button', { name: 'Hủy hóa đơn' }).click();
  await page.getByText('Đã hủy hóa đơn.').waitFor();
  await page.getByText(/Hóa đơn đã hủy: Khách hàng trả lại hàng/).waitFor();
  sale = await api(token, 'GET', `/api/ar-invoices/${inv2}`);
  assert(sale.status === 'CANCELLED' && sale.receivableStatus === 'CANCELLED', 'invoice and receivable cancelled');
  await shot(page, 'ar-05-cancelled', true);
  step(`other sale ${no2}: two lines (8 % + KCT), posted with receivable ${sale.receivableNo}, cancelled with a reason → receivable cancelled`);

  // ---- 4. replacement of the contract invoice: lines copied, original becomes REPLACED ---------------------------------------
  await page.goto(`${BASE}/ar-invoices/${inv1}`);
  await page.getByRole('button', { name: 'Lập HĐ thay thế' }).click();
  d = page.getByRole('dialog', { name: `Lập hóa đơn thay thế cho 1C26TAA/${no1}` });
  assert(await d.getByRole('group', { name: 'Dòng 1' }).getByLabel('Thành tiền').inputValue() === '30000000', 'replacement starts from the original lines');
  const noRep = `04${run}`;
  await d.getByLabel('Số hóa đơn').fill(noRep);
  await d.getByLabel('Lý do thay thế').fill('Sai tên công trình');
  await d.getByRole('group', { name: 'Dòng 1' }).getByLabel('Tên hàng hóa, dịch vụ').fill(`Khối lượng hoàn thành đợt 1 – công trình ${project.projectCode}`);
  await d.getByRole('button', { name: 'Lưu nháp' }).click();
  await page.getByRole('heading', { name: `Hóa đơn thay thế 1C26TAA/${noRep}` }).waitFor();
  const repId = Number(new URL(page.url()).pathname.split('/').pop());
  await page.getByRole('button', { name: 'Ghi sổ' }).click();
  await page.getByRole('dialog', { name: 'Ghi sổ hóa đơn bán ra' }).getByText(/chuyển sang "Đã bị thay thế"/).waitFor();
  await page.getByRole('dialog', { name: 'Ghi sổ hóa đơn bán ra' }).getByRole('button', { name: 'Ghi sổ' }).click();
  await page.getByText('Đã ghi sổ hóa đơn.').waitFor();
  await page.getByRole('button', { name: 'Lập HĐ điều chỉnh' }).waitFor();                     // reloaded as posted
  assert(await page.getByRole('button', { name: 'Hủy hóa đơn' }).count() === 0, 'a posted replacement cannot be cancelled');
  await page.goto(`${BASE}/ar-invoices/${inv1}`);
  await page.getByText(/Hóa đơn đã bị thay thế bởi/).waitFor();
  assert((await api(token, 'GET', `/api/ar-invoices/${inv1}`)).status === 'REPLACED', 'original REPLACED');
  assert((await api(token, 'GET', `/api/ar-invoices/${repId}`)).contractInvoiced === 0, 'the replaced invoice no longer counts against the contract');
  await shot(page, 'ar-07-replaced', true);
  step(`replacement 1C26TAA/${noRep} posted: 1C26TAA/${no1} replaced, contract caps count only the replacement`);

  // ---- mobile --------------------------------------------------------------------------------------------------------------
  const mctx = await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' });
  const mp = await mctx.newPage(); watch(mp, 'mobile');
  await login(mp);
  for (const url of [`/ar-invoices?projectId=${project.id}`, `/ar-invoices/${inv1}`, `/ar-invoices/${adjId}`, `/ar-invoices/vat-register?projectId=${project.id}`]) {
    await mp.goto(BASE + url);
    await mp.getByRole('heading', { level: 1 }).first().waitFor();
    await mp.waitForLoadState('networkidle');
    const overflow = (await mp.evaluate(() => document.documentElement.scrollWidth)) - mp.viewportSize().width;
    assert(overflow <= 1, `mobile ${url}: no horizontal overflow (got ${overflow}px)`);
  }
  await mp.goto(`${BASE}/ar-invoices?projectId=${project.id}`);
  await mp.locator(`text=1C26TAA/${no1} >> visible=true`).first().waitFor();
  await shot(mp, 'ar-06-mobile', true);
  step('mobile: list and detail without page overflow');

  await browser.close();
  if (expected.length) problems.push(`expected refusals not seen: ${expected.join(', ')}`);
  if (problems.length) { console.error(problems.join('\n')); process.exit(1); }
  console.log('AR INVOICES E2E PASSED');
})().catch(e => { console.error(e); console.error(problems.join('\n')); process.exit(1); });
