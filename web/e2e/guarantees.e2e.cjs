/*
 * Guarantee register ("chứng thư bảo lãnh") against a running stack (API + web). No mocks.
 *   BASE_URL=http://localhost:5173 TENANT=DEMO ADMIN_USER=admin ADMIN_PASS=... node e2e/guarantees.e2e.cjs
 * Guarantees on an investor contract and a subcontract → register with expiry hints and "needs action" filter → bank amendment with history,
 * claim needs a reason, overdue guarantee marked expired → contract tab links. Desktop + mobile; fails on console errors, 5xx or overflow.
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
function watch(page, tag) {
  page.on('console', m => { if (m.type() === 'error') problems.push(`[${tag}] console: ${m.text()}`); });
  page.on('pageerror', e => problems.push(`[${tag}] pageerror: ${e.message}`));
  page.on('response', r => { if (r.status() >= 500) problems.push(`[${tag}] ${r.status()} ${r.url()}`); });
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
  const day = n => { const d = new Date(); d.setDate(d.getDate() + n); return d.toISOString().slice(0, 10); };
  const investor = await api(token, 'POST', '/api/partners', { partnerName: `CĐT Bảo lãnh E2E ${run}`, partnerType: 'ORGANIZATION', isInvestor: true, isCustomer: true, status: 'ACTIVE', email: `bl${run}@example.vn` });
  const sub = await api(token, 'POST', '/api/partners', { partnerName: `Thầu phụ BL E2E ${run}`, partnerType: 'ORGANIZATION', isSupplier: true, isSubcontractor: true, status: 'ACTIVE' });
  const project = await api(token, 'POST', '/api/projects', { projectName: `Bảo lãnh E2E ${run}`, investorPartnerId: investor.id, contractValue: 5e9, budgetAmount: 4e9, currencyCode: 'VND', startDate: '2026-12-01', plannedEndDate: '2027-12-31' });
  const contract = (type, partnerId) => api(token, 'POST', '/api/contracts', { contractType: type, projectId: project.id, partnerId, contractName: `HĐ BL E2E ${type} ${run}`, currencyCode: 'VND', originalValue: 1e9, vatRate: 8, advancePercent: 10, retentionPercent: 5, warrantyMonths: 12, pricingType: 'LUMP_SUM' });
  const main = await contract('INVESTOR', investor.id);
  const subc = await contract('SUBCONTRACT', sub.id);
  const add = (c, guaranteeType, guaranteeNo, amount, expiryDate) => api(token, 'POST', `/api/contracts/${c.id}/guarantees`, { guaranteeType, issuingBank: 'BIDV CN Hà Thành', guaranteeNo, amount, issueDate: day(-90), expiryDate });
  const advNo = `BLTU-${run}`, perfNo = `BLTH-${run}`, oldNo = `BLBH-${run}`;
  let c = await add(subc, 'ADVANCE', advNo, 100_000_000, day(12));
  const adv = c.guarantees.find(g => g.guaranteeNo === advNo);
  c = await add(subc, 'WARRANTY', oldNo, 20_000_000, day(-5));
  const old = c.guarantees.find(g => g.guaranteeNo === oldNo);
  await add(main, 'PERFORMANCE', perfNo, 150_000_000, day(200));
  step(`setup: project ${project.projectCode}, contracts ${main.contractNo} (CĐT) and ${subc.contractNo} (thầu phụ), 3 guarantees`);

  const browser = await chromium.launch();
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, deviceScaleFactor: 1, locale: 'vi-VN' });
  const page = await ctx.newPage(); watch(page, 'desktop');
  await login(page);
  await page.getByRole('searchbox', { name: 'Tìm chức năng' }).fill('bảo lãnh');
  await page.getByRole('region', { name: 'Kết quả tìm chức năng' }).getByRole('link', { name: 'Chứng thư bảo lãnh', exact: true }).click();
  await page.getByRole('heading', { name: 'Chứng thư bảo lãnh' }).waitFor();
  await page.getByRole('searchbox', { name: 'Tìm bảo lãnh' }).fill(run);
  await page.waitForURL(u => u.searchParams.get('search') === run); // the search box is debounced: let it land before the next filter
  await page.getByText(advNo).first().waitFor();
  await page.getByText(perfNo).first().waitFor();
  await page.getByText('Còn 12 ngày').first().waitFor();
  await page.getByText('Quá hạn 5 ngày').first().waitFor();
  await page.getByLabel(/Cần xử lý/).click(); // controlled by the URL: it turns on once the address updates
  await page.waitForURL(u => u.searchParams.get('attention') === 'true');
  await page.getByText(advNo).first().waitFor();
  await page.waitForFunction(t => !document.body.innerText.includes(t), perfNo); // 200 days out: not in "needs action"
  await shot(page, 'guarantee-01-register');
  step('register: search, expiry hints, "needs action" filter hides the far guarantee');

  // ---- amendment from the detail page: validation, then reduce the advance guarantee and extend it
  await page.getByText(advNo).first().click();
  await page.getByRole('heading', { name: `Bảo lãnh ${advNo}` }).waitFor();
  await page.getByText(/sắp hết hạn: yêu cầu đối tác gia hạn/).waitFor();
  await page.getByRole('button', { name: 'Gia hạn / sửa đổi' }).click();
  const dlg = page.getByRole('dialog', { name: 'Gia hạn / sửa đổi bảo lãnh' });
  await dlg.getByRole('button', { name: 'Lưu sửa đổi' }).click();
  await dlg.getByText('Nhập ngày hết hạn mới hoặc giá trị mới.').waitFor();
  await dlg.getByLabel('Số văn bản sửa đổi').fill('SĐ-01/BIDV');
  await dlg.getByLabel('Ngày hết hạn mới').fill(day(120));
  await dlg.getByLabel('Giá trị mới').fill('60000000');
  await dlg.getByLabel('Ghi chú').fill('Giảm theo phần tạm ứng đã thu hồi');
  await shot(page, 'guarantee-02-extend');
  await dlg.getByRole('button', { name: 'Lưu sửa đổi' }).click();
  await page.getByText('Đã ghi nhận sửa đổi bảo lãnh.').waitFor();
  await page.getByText('SĐ-01/BIDV · ngày').waitFor();
  let g = await api(token, 'GET', `/api/guarantees/${adv.id}`);
  assert(g.guarantee.amount === 60_000_000 && g.guarantee.expiryDate === day(120) && g.extensions.length === 1, 'amended: 60M, new expiry, 1 history row');
  step('amendment: validated, saved with history (100M → 60M, expiry +108 days)');

  // ---- claim needs a reason; the overdue one can only be released or marked expired
  await page.getByRole('button', { name: 'Yêu cầu ngân hàng thanh toán' }).click();
  const claim = page.getByRole('dialog', { name: 'Yêu cầu ngân hàng thanh toán bảo lãnh' });
  await claim.getByRole('button', { name: 'Ghi nhận' }).click();
  await claim.getByText('Vui lòng nhập lý do.').waitFor();
  await claim.getByRole('button', { name: 'Hủy bỏ' }).click();
  await page.goto(`${BASE}/guarantees/${old.id}`);
  await page.getByText(/đã hết hạn ngày .* nhưng chưa đóng/).waitFor();
  assert(await page.getByRole('button', { name: 'Gia hạn / sửa đổi' }).count() === 0, 'no extension once past expiry');
  await page.getByRole('button', { name: 'Đánh dấu hết hạn' }).click();
  await page.getByRole('dialog', { name: 'Đánh dấu hết hạn' }).getByRole('button', { name: 'Đánh dấu hết hạn' }).click();
  await page.getByText('Đã đánh dấu hết hạn.').waitFor();
  g = await api(token, 'GET', `/api/guarantees/${old.id}`);
  assert(g.guarantee.status === 'EXPIRED', 'marked expired');
  await shot(page, 'guarantee-03-expired', true);
  step('claim needs a reason; an overdue guarantee cannot be extended and is marked expired');

  // ---- the contract tab links to the register
  await page.goto(`${BASE}/contracts/${subc.id}?tab=guarantees`);
  await page.getByRole('link', { name: advNo }).click();
  await page.getByRole('heading', { name: `Bảo lãnh ${advNo}` }).waitFor();
  step('contract tab links each guarantee to its register page');

  // ---- bid bond recorded on a tender package: validated against the deadline, listed in the register, take-back warning once the package is closed
  const tender = await api(token, 'POST', '/api/tenders', { packageName: `Gói thầu BL dự thầu E2E ${run}`, investorPartnerId: investor.id, estimatedValue: 2e9, plannedBudget: 0,
    bidSecurityAmount: 30_000_000, submissionDeadline: new Date(Date.now() + 10 * 864e5).toISOString(), contractType: 'LUMP_SUM' });
  const bidNo = `BLDT-${run}`;
  await page.goto(`${BASE}/tenders/${tender.id}`);
  await page.getByRole('heading', { name: 'Bảo lãnh dự thầu' }).waitFor();
  await page.getByText(/Chưa ghi bảo lãnh dự thầu/).waitFor();
  await page.getByRole('button', { name: 'Thêm' }).last().click();
  const bd = page.getByRole('dialog', { name: 'Ghi nhận bảo lãnh dự thầu' });
  await bd.getByLabel(/Ngân hàng phát hành/).fill('Vietcombank CN Thăng Long');
  await bd.getByLabel(/Số bảo lãnh/).fill(bidNo);
  await bd.getByLabel(/Ngày hết hạn/).fill(day(5));
  await bd.getByLabel('Giá trị').fill('20000000');
  await bd.getByRole('button', { name: 'Lưu' }).click();
  await bd.getByText('Bảo lãnh phải còn hiệu lực sau thời điểm đóng thầu.').waitFor();
  await bd.getByText('Thấp hơn mức bảo đảm dự thầu gói thầu yêu cầu.').waitFor();
  await bd.getByLabel(/Ngày hết hạn/).fill(day(100));
  await bd.getByLabel('Giá trị').fill('');
  await shot(page, 'guarantee-05-bid-bond');
  await bd.getByRole('button', { name: 'Lưu' }).click();
  await page.getByText(`Đã ghi nhận bảo lãnh dự thầu ${bidNo}.`).waitFor();
  await page.getByRole('button', { name: new RegExp(bidNo) }).click();
  await page.getByRole('heading', { name: `Bảo lãnh ${bidNo}` }).waitFor();
  await page.getByRole('link', { name: tender.packageCode }).waitFor();
  g = (await api(token, 'GET', `/api/guarantees?tenderPackageId=${tender.id}`)).items[0];
  assert(g.guaranteeNo === bidNo && g.amount === 30_000_000 && g.guaranteeType === 'BID' && g.contractId === null, 'bid bond defaults to the bid security, no contract');
  await api(token, 'POST', `/api/tenders/${tender.id}/cancel`, { reason: 'Chủ đầu tư dừng gói thầu (E2E)' });
  await page.reload();
  await page.getByText(/nhận lại thư bảo lãnh dự thầu từ bên mời thầu rồi bấm Giải tỏa/).waitFor();
  assert(await page.getByRole('button', { name: 'Gia hạn / sửa đổi' }).count() === 0, 'no extension once the package is cancelled');
  await page.goto(`${BASE}/tenders/${tender.id}`);
  await page.getByText(/còn 1 bảo lãnh dự thầu chưa giải tỏa/).waitFor();
  await shot(page, 'guarantee-06-tender-closed', true);
  step('bid bond: recorded on the package (deadline / amount checked), in the register, take-back warning after cancellation');

  const mctx = await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' });
  const mp = await mctx.newPage(); watch(mp, 'mobile');
  await login(mp);
  for (const url of [`/guarantees?search=${run}`, `/guarantees/${adv.id}`]) {
    await mp.goto(BASE + url);
    await mp.getByRole('heading', { level: 1 }).first().waitFor();
    await mp.waitForLoadState('networkidle');
    const overflow = (await mp.evaluate(() => document.documentElement.scrollWidth)) - mp.viewportSize().width;
    assert(overflow <= 1, `mobile ${url}: no horizontal overflow (got ${overflow}px)`);
  }
  await mp.goto(`${BASE}/guarantees?search=${run}`);
  await mp.locator(`text=${advNo} >> visible=true`).first().waitFor(); // the mobile card (the table is hidden)
  await shot(mp, 'guarantee-04-mobile', true);
  step('mobile: register and detail without page overflow');

  await browser.close();
  if (problems.length) { console.error(problems.join('\n')); process.exit(1); }
  console.log('GUARANTEE REGISTER E2E PASSED');
})().catch(e => { console.error(e); console.error(problems.join('\n')); process.exit(1); });
