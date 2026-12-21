/*
 * Phase-2 end-to-end flow against a running stack (API + web). No mocks.
 *   BASE_URL=http://localhost:5173 TENANT=DEMO ADMIN_USER=admin ADMIN_PASS=... node e2e/commercial.e2e.cjs
 * Material master → public vendor registration ×2 → approval with portal accounts → sealed RFQ → quotations in the supplier portal
 * (each supplier sees only its own prices) → close/open → comparison → award → director approval → result in the portal;
 * CRM opportunity → tender → BOQ → estimate. Captures desktop + mobile screenshots; fails on console errors / 5xx.
 */
const { chromium, devices } = require('playwright');
const { calcTemplateId } = require('./_calc-template.cjs');
const fs = require('fs');
const path = require('path');

const BASE = process.env.BASE_URL || 'http://localhost:5173';
const TENANT = process.env.TENANT || 'DEMO';
const ADMIN = process.env.ADMIN_USER || 'admin';
const ADMIN_PASS = process.env.ADMIN_PASS || 'Admin@123456';
const OUT = process.env.SHOTS || path.join(__dirname, 'screenshots');
const run = Date.now().toString().slice(-6);
const NEW_PASS = 'Ncc#Portal12345';
fs.mkdirSync(OUT, { recursive: true });

const problems = [];
const pages = [];
function watch(page, tag) {
  pages.push([tag, page]);
  page.on('console', m => { if (m.type() === 'error') problems.push(`[${tag}] console: ${m.text()}`); });
  page.on('pageerror', e => problems.push(`[${tag}] pageerror: ${e.message}`));
  page.on('response', r => { if (r.status() >= 500) problems.push(`[${tag}] ${r.status()} ${r.url()}`); });
}
const step = s => console.log(`✔ ${s}`);
const assert = (c, msg) => { if (!c) throw new Error(`ASSERT: ${msg}`); };
const shot = (p, name, full = false) => p.screenshot({ path: `${OUT}/${name}.png`, fullPage: full });

async function login(page, user, pass) {
  await page.goto(`${BASE}/login`);
  await page.getByLabel('Tên đăng nhập').fill(user);
  await page.getByLabel(/^Mật khẩu\*?$/).fill(pass);
  await page.getByRole('button', { name: 'Đăng nhập' }).click();
}
async function toastText(page, text) { await page.getByRole('status').filter({ hasText: text }).first().waitFor({ timeout: 15000 }); }
async function api(token, method, url, body) {
  const r = await fetch(BASE + url, { method, headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${token}` }, body: body ? JSON.stringify(body) : undefined });
  const j = await r.json().catch(() => null);
  if (!r.ok) throw new Error(`${method} ${url} → ${r.status} ${JSON.stringify(j?.error)}`);
  return j.data;
}
async function pick(page, label, text, option) {
  await page.getByLabel(label).fill(text);
  await page.getByRole('option', { name: option ?? new RegExp(text) }).first().click();
}

(async () => {
  const browser = await chromium.launch();
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, deviceScaleFactor: 1, locale: 'vi-VN' });
  const page = await ctx.newPage(); watch(page, 'admin');

  // Setup through the API (covered by phase-1 E2E): investor, project, director.
  const token = (await api('', 'POST', '/api/auth/login', { tenantCode: TENANT, userName: ADMIN, password: ADMIN_PASS })).accessToken;
  const investor = await api(token, 'POST', '/api/partners', { partnerName: `CĐT Nhà máy E2E ${run}`, partnerType: 'ORGANIZATION', isInvestor: true, isCustomer: true, status: 'ACTIVE', email: `cdt${run}@example.vn` });
  const project = await api(token, 'POST', '/api/projects', { projectName: `Nhà máy E2E ${run}`, investorPartnerId: investor.id, contractValue: 80e9, budgetAmount: 70e9, currencyCode: 'VND', startDate: '2026-12-01', plannedEndDate: '2027-12-31' });
  const roles = await api(token, 'GET', '/api/admin/roles');
  const companies = (await api(token, 'GET', '/api/auth/me')).companies.map(c => c.id);
  const dirName = `gdpc${run}`;
  const dirUser = await api(token, 'POST', '/api/admin/users', { userName: dirName, fullName: 'Giám đốc E2E', email: `${dirName}@example.vn`, phone: null, password: 'Temp#Pass12345', userType: 'INTERNAL', partnerId: null, departmentId: null, hrOnlineEmployeeRef: null, companyIds: companies });
  await api(token, 'POST', `/api/admin/users/${dirUser.id}/roles`, { roleId: roles.find(r => r.roleCode === 'DIRECTOR').id, scopeType: 'TENANT', companyId: null, branchId: null, departmentId: null, projectId: null, validFrom: null, validTo: null });
  // four-eyes on price disclosure: a second director (not the RFQ's author) unseals the quotations
  const openerName = `gdmnp${run}`;
  const opener = await api(token, 'POST', '/api/admin/users', { userName: openerName, fullName: 'Người mở niêm phong E2E', email: `${openerName}@example.vn`, phone: null, password: 'Temp#Pass12345', userType: 'INTERNAL', partnerId: null, departmentId: null, hrOnlineEmployeeRef: null, companyIds: companies });
  await api(token, 'POST', `/api/admin/users/${opener.id}/roles`, { roleId: roles.find(r => r.roleCode === 'DIRECTOR').id, scopeType: 'TENANT', companyId: null, branchId: null, departmentId: null, projectId: null, validFrom: null, validTo: null });
  // pur.rfq.open joined the DIRECTOR template after this tenant was created; templates do not change existing roles, so grant it explicitly
  const openRole = await api(token, 'POST', '/api/admin/roles', { roleCode: `MONP${run}`, roleName: `Mở niêm phong báo giá E2E ${run}`, description: null, permissions: ['pur.rfq.open', 'pur.rfq.view'] });
  await api(token, 'POST', `/api/admin/users/${opener.id}/roles`, { roleId: openRole.id, scopeType: 'TENANT', companyId: null, branchId: null, departmentId: null, projectId: null, validFrom: null, validTo: null });
  const openerTemp = (await api('', 'POST', '/api/auth/login', { tenantCode: TENANT, userName: openerName, password: 'Temp#Pass12345' })).accessToken;
  await api(openerTemp, 'POST', '/api/auth/change-password', { currentPassword: 'Temp#Pass12345', newPassword: NEW_PASS });
  const openerToken = (await api('', 'POST', '/api/auth/login', { tenantCode: TENANT, userName: openerName, password: NEW_PASS })).accessToken;
  step(`setup: project ${project.projectCode}, director ${dirName}`);

  // 1. Material master
  await login(page, ADMIN, ADMIN_PASS);
  await page.getByRole('heading', { name: 'Bảng điều khiển' }).waitFor();
  await page.goto(`${BASE}/materials`);
  await page.getByRole('heading', { name: 'Danh mục vật tư' }).waitFor();
  const catCode = `T${run}`;
  await page.getByRole('button', { name: 'Thêm danh mục' }).click();
  await page.getByRole('dialog').getByLabel('Mã danh mục').fill(catCode);
  await page.getByRole('dialog').getByLabel('Tên danh mục').fill(`Thép xây dựng ${run}`);
  await page.getByRole('dialog').getByRole('button', { name: 'Lưu' }).click();
  await toastText(page, 'Đã thêm danh mục');
  const matName = `Thép thanh vằn D16 ${run}`;
  await page.getByRole('button', { name: 'Thêm vật tư' }).click();
  let d = page.getByRole('dialog');
  await d.getByLabel('Tên vật tư').fill(matName);
  await d.getByLabel('Danh mục').selectOption({ label: `${catCode} – Thép xây dựng ${run}` });
  await d.getByLabel('Quy cách / mác').fill('CB400-V');
  await d.getByLabel('Đơn vị tính cơ sở').selectOption({ label: 'KG – Kilôgam' }).catch(async () => {
    const opts = await d.getByLabel('Đơn vị tính cơ sở').locator('option').allTextContents();
    await d.getByLabel('Đơn vị tính cơ sở').selectOption({ label: opts.find(o => o.startsWith('KG')) });
  });
  await shot(page, 'p2-01-material-form');
  await d.getByRole('button', { name: 'Lưu' }).click();
  await page.getByRole('heading', { name: matName }).waitFor();
  step('material created with auto code');
  // duplicate written differently is refused by the server
  await page.goto(`${BASE}/materials`);
  await page.getByRole('button', { name: 'Thêm vật tư' }).click();
  d = page.getByRole('dialog');
  await d.getByLabel('Tên vật tư').fill(`THEP THANH VAN d16 ${run}`);
  await d.getByText(/Vật tư này đã tồn tại|Có vật tư tương tự/).waitFor();
  await page.keyboard.press('Escape');
  await page.goto(`${BASE}/materials?search=${run}`);
  await page.locator('tbody tr', { hasText: matName }).first().click();
  await page.getByRole('heading', { name: matName }).waitFor();
  await page.getByRole('button', { name: 'Kích hoạt' }).click();
  await page.getByRole('dialog').getByRole('button', { name: 'Kích hoạt' }).click();
  await toastText(page, 'Đã cập nhật trạng thái');
  // international code: invalid format refused, valid one added, creator cannot verify
  await page.getByRole('button', { name: 'Thêm mã' }).click();
  d = page.getByRole('dialog');
  const sysSel = d.getByLabel('Hệ thống phân loại');
  await sysSel.locator('option', { hasText: 'UNSPSC' }).waitFor({ state: 'attached' });
  const unspsc = await sysSel.locator('option', { hasText: 'UNSPSC' }).first().getAttribute('value');
  await sysSel.selectOption(unspsc);
  await d.getByLabel(/^Mã\*?$/).fill('THEP-00001');
  await d.getByRole('button', { name: 'Lưu' }).click();
  await d.getByRole('alert').first().waitFor();
  await d.getByLabel(/^Mã\*?$/).fill('30102201');
  await d.getByRole('button', { name: 'Lưu' }).click();
  await toastText(page, 'Đã thêm mã');
  await page.getByText('Chưa xác minh').first().waitFor();
  if (await page.getByRole('button', { name: 'Xác minh' }).count()) throw new Error('creator is offered to verify own code');
  step('UNSPSC format enforced; creator cannot verify');
  await shot(page, 'p2-02-material-detail', true);

  // 2. Public vendor registration ×2 (anonymous)
  const anon = await browser.newContext({ viewport: { width: 1280, height: 900 }, locale: 'vi-VN' });
  const ap = await anon.newPage(); watch(ap, 'anon');
  const vendors = [{ name: `Công ty Thép An Phát ${run}`, tax: `03${run}01`, price: '17850' }, { name: `Công ty Thép Bình Minh ${run}`, tax: `03${run}02`, price: '16990' }];
  for (const v of vendors) {
    await ap.goto(`${BASE}/vendor-registration`);
    await ap.getByLabel(/Tên đơn vị/).fill(v.name);
    await ap.getByLabel(/Mã số thuế/).fill(v.tax);
    await ap.getByLabel(/^Email/).fill(`ncc${v.tax}@example.vn`);
    await ap.getByLabel(/Giới thiệu năng lực/).fill('Phân phối thép xây dựng Hòa Phát, Pomina.');
    if (v === vendors[0]) await shot(ap, 'p2-03-vendor-registration');
    await ap.getByRole('button', { name: 'Gửi hồ sơ' }).click();
    await ap.getByText('Đã gửi hồ sơ').waitFor();
  }
  step('2 public vendor registrations');

  // 3. Approve registrations with portal accounts
  await page.goto(`${BASE}/vendors?tab=registrations`);
  for (const v of vendors) {
    await page.locator('tbody tr', { hasText: v.name }).getByRole('button', { name: 'Duyệt' }).click();
    if (v === vendors[0]) await shot(page, 'p2-04-approve-registration');
    await page.getByRole('dialog').getByRole('button', { name: 'Duyệt' }).click();
    const pw = page.getByRole('dialog').locator('dd span.font-mono').last();
    await pw.waitFor();
    v.user = await page.getByRole('dialog').locator('dd.font-mono').textContent();
    v.temp = await pw.textContent();
    await page.getByRole('dialog').getByRole('button', { name: 'Tôi đã lưu thông tin' }).click();
  }
  step(`registrations approved: ${vendors.map(v => v.user).join(', ')}`);
  await page.goto(`${BASE}/vendors`);
  // a long-lived database has many suppliers: look the new one up instead of expecting it on the first page
  await page.getByRole('searchbox', { name: 'Tìm nhà cung cấp' }).or(page.getByLabel('Tìm nhà cung cấp')).first().fill(vendors[0].tax);
  await page.locator('tbody tr', { hasText: vendors[0].name }).waitFor();
  await shot(page, 'p2-05-vendors');

  // 4. Sealed RFQ
  await page.goto(`${BASE}/rfqs`);
  await page.getByRole('button', { name: 'Tạo yêu cầu' }).click();
  d = page.getByRole('dialog');
  await pick(d, 'Dự án', project.projectCode);
  await d.getByLabel('Tiêu đề').fill(`Thép móng khu A ${run}`);
  await d.getByLabel('Địa điểm giao hàng').fill('Công trường KCN, Bình Dương');
  await pick(d, /Dòng 1 – vật tư/, run, new RegExp(matName));
  await d.getByLabel('Số lượng').fill('12000');
  await d.getByLabel('Quy cách yêu cầu').fill('CB400-V, cây 11.7m');
  await shot(page, 'p2-06-rfq-form');
  await d.getByRole('button', { name: 'Lưu nháp' }).click();
  await page.getByRole('heading', { name: `Thép móng khu A ${run}` }).waitFor();
  const rfqUrl = page.url(); const rfqId = rfqUrl.split('/').pop().split('?')[0];
  await page.getByRole('tab', { name: /Nhà cung cấp/ }).click();
  await page.getByRole('button', { name: 'Mời thêm' }).click();
  d = page.getByRole('dialog');
  for (const v of vendors) await pick(d, 'Tìm nhà cung cấp', v.tax, new RegExp(v.name));
  await d.getByRole('button', { name: 'Mời' }).click();
  await toastText(page, 'Đã thêm 2 nhà cung cấp');
  await page.getByRole('button', { name: 'Gửi mời' }).click();
  await page.getByRole('dialog').getByRole('button', { name: 'Gửi mời' }).click();
  await toastText(page, 'Đã cập nhật');
  await page.getByText('Đang nhận báo giá').first().waitFor();
  step(`RFQ issued ${rfqUrl}`);

  // 5. Suppliers quote in the portal (forced password change first)
  for (const [i, v] of vendors.entries()) {
    const c = await browser.newContext({ viewport: { width: 1366, height: 900 }, locale: 'vi-VN' });
    const p = await c.newPage(); watch(p, `vendor${i}`);
    await login(p, v.user, v.temp);
    await p.getByRole('heading', { name: 'Đổi mật khẩu bắt buộc' }).waitFor();
    await p.getByLabel('Mật khẩu hiện tại').fill(v.temp);
    await p.getByLabel(/^Mật khẩu mới\*?$/).fill(NEW_PASS);
    await p.getByLabel('Nhập lại mật khẩu mới').fill(NEW_PASS);
    await p.getByRole('button', { name: 'Đổi mật khẩu' }).click();
    await p.getByRole('heading', { name: 'Đăng nhập' }).waitFor();
    await login(p, v.user, NEW_PASS);
    await p.waitForURL(`${BASE}/portal`);
    await p.getByRole('heading', { name: /Xin chào/ }).waitFor();
    if (i === 0) await shot(p, 'p2-07-portal-rfqs');
    // internal pages are not reachable from the portal
    await p.goto(`${BASE}/projects`); await p.waitForURL(`${BASE}/portal`);
    await p.locator('tbody tr', { hasText: `Thép móng khu A ${run}` }).first().click();
    await p.getByLabel('Đơn giá dòng 1').fill(v.price);
    await p.getByLabel('Nhãn hiệu dòng 1').fill('Hòa Phát');
    await p.getByLabel('Thời gian giao (ngày)').fill('7');
    await p.getByLabel('Điều kiện thanh toán').fill('30 ngày sau giao hàng');
    if (i === 0) await shot(p, 'p2-08-portal-quotation', true);
    await p.getByRole('button', { name: 'Gửi báo giá' }).click();
    await p.getByRole('dialog').getByRole('button', { name: 'Gửi' }).click();
    await toastText(p, 'Đã gửi báo giá');
    v.page = p; v.ctx = c;
  }
  step('both suppliers submitted through the portal');

  // 6. Supplier B never sees A's price – UI and raw API
  const b = vendors[1], a = vendors[0];
  await b.page.reload(); await b.page.getByText('Báo giá đã gửi').waitFor(); await b.page.waitForLoadState('networkidle');
  const body = await b.page.content();
  if (body.includes(a.price) || body.includes('17.850') || body.includes(a.name)) throw new Error('supplier B can see supplier A data');
  const bToken = (await api('', 'POST', '/api/auth/login', { tenantCode: TENANT, userName: b.user, password: NEW_PASS })).accessToken;
  const raw = [];
  for (const u of [`/api/rfqs/${rfqId}`, `/api/rfqs/${rfqId}/comparison`, '/api/rfqs', '/api/projects']) raw.push((await fetch(BASE + u, { headers: { Authorization: `Bearer ${bToken}` } })).status);
  if (raw.some(x => x !== 403)) throw new Error(`supplier reached internal RFQ API: ${raw}`);
  await shot(b.page, 'p2-09-portal-own-quotation-only', true);
  step(`supplier B sees only its own quotation; internal RFQ API → ${raw.join('/')}`);

  // 7. Internal view is sealed, then close → open → compare → award
  await page.goto(rfqUrl);
  await page.getByText(/Giá đang được niêm phong/).waitFor();
  await page.getByRole('tab', { name: /Báo giá/ }).click();
  await page.getByText('Niêm phong').first().waitFor();
  if ((await page.content()).includes('16.990')) throw new Error('price visible before opening');
  await shot(page, 'p2-10-rfq-sealed');
  await page.getByRole('button', { name: 'Đóng nhận báo giá' }).click();
  await page.getByRole('dialog').getByRole('button', { name: 'Đóng', exact: true }).last().click();
  await toastText(page, 'Đã cập nhật');
  // the author cannot unseal (four-eyes) – the button is not offered; another director opens it
  assert(await page.getByRole('button', { name: 'Mở niêm phong' }).count() === 0, 'RFQ author is offered "Mở niêm phong"');
  await api(openerToken, 'POST', `/api/rfqs/${rfqId}/open`);
  await page.reload();
  // the page is still on ?tab=quotes (clicked above) – the opener's unsealing does not move it, so switch to the comparison
  await page.getByRole('tab', { name: 'So sánh & chọn' }).click();
  await page.getByRole('heading', { name: 'Tổng hợp nhà cung cấp' }).waitFor();
  await shot(page, 'p2-11-rfq-comparison', true);
  step('RFQ closed, unsealed, comparison shown');
  await page.locator('tr', { hasText: b.name }).getByRole('button', { name: 'Đề xuất chọn' }).click();
  await page.getByRole('dialog').getByLabel(/Lý do lựa chọn/).fill('Giá thấp nhất, giao hàng 7 ngày.');
  await page.getByRole('dialog').getByRole('button', { name: 'Trình duyệt' }).click();
  await toastText(page, 'Đã trình duyệt');
  await page.getByText('Chờ phê duyệt').first().waitFor();
  step('award proposed (QUOTE_AWARD workflow)');

  // 8. Director approves → RFQ awarded → supplier B sees "Được chọn"
  const dc = await browser.newContext({ viewport: { width: 1440, height: 900 }, locale: 'vi-VN' });
  const dp = await dc.newPage(); watch(dp, 'director');
  await login(dp, dirName, 'Temp#Pass12345');
  await dp.getByRole('heading', { name: 'Đổi mật khẩu bắt buộc' }).waitFor();
  await dp.getByLabel('Mật khẩu hiện tại').fill('Temp#Pass12345');
  await dp.getByLabel(/^Mật khẩu mới\*?$/).fill(NEW_PASS);
  await dp.getByLabel('Nhập lại mật khẩu mới').fill(NEW_PASS);
  await dp.getByRole('button', { name: 'Đổi mật khẩu' }).click();
  await dp.getByRole('heading', { name: 'Đăng nhập' }).waitFor();
  await login(dp, dirName, NEW_PASS);
  await dp.getByRole('heading', { name: 'Bảng điều khiển' }).waitFor();
  await dp.goto(`${BASE}/approvals`);
  await dp.locator('tbody tr', { hasText: `Thép móng khu A ${run}` }).first().click();
  await dp.getByRole('button', { name: 'Phê duyệt', exact: true }).click();
  await dp.getByRole('dialog', { name: 'Phê duyệt' }).getByLabel(/Ý kiến/).fill('Đồng ý chọn NCC.');
  await dp.getByRole('dialog', { name: 'Phê duyệt' }).getByRole('button', { name: 'Phê duyệt' }).click();
  await toastText(dp, 'Đã phê duyệt');
  await page.goto(rfqUrl);
  await page.getByText('Đã chọn NCC').first().waitFor();
  await b.page.reload(); await b.page.getByText('Được chọn').first().waitFor();
  await a.page.reload(); await a.page.getByText('Không được chọn').first().waitFor();
  if ((await a.page.content()).includes('16.990')) throw new Error('loser sees winning price');
  await page.goto(`${BASE}/materials?search=${run}`);
  await page.locator('tbody tr', { hasText: matName }).getByText(/16\.990/).waitFor();
  step('award approved; portal results shown; price recorded in material history');

  // 9. CRM → tender → BOQ → estimate
  await page.goto(`${BASE}/crm`);
  await page.getByRole('button', { name: 'Thêm cơ hội' }).click();
  d = page.getByRole('dialog');
  const oppName = `Nhà xưởng KCN Tân Uyên ${run}`;
  await d.getByLabel('Tên cơ hội').fill(oppName);
  await pick(d, 'Khách hàng', `E2E ${run}`, new RegExp(`CĐT Nhà máy E2E ${run}`));
  await d.getByLabel('Giá trị ước tính (VND)').fill('45000000000');
  await d.getByLabel('Xác suất thắng (%)').fill('40');
  await d.getByRole('button', { name: 'Lưu' }).click();
  await page.getByRole('heading', { name: oppName }).waitFor();
  await page.getByRole('link', { name: 'Tạo gói thầu' }).click();
  d = page.getByRole('dialog');
  await page.waitForFunction(() => { const i = [...document.querySelectorAll('[role=dialog] input')].find(x => x.labels?.[0]?.textContent?.includes('Tên gói thầu')); return i && i.value; }, null, { timeout: 15000 })
    .catch(() => { throw new Error('tender not prefilled from opportunity'); });
  await d.getByRole('button', { name: 'Lưu' }).click();
  await page.getByRole('heading', { name: oppName }).waitFor();
  const tenderUrl = page.url();
  await page.getByRole('button', { name: 'Tạo BOQ' }).click();
  await page.getByRole('dialog').getByLabel('Tên BOQ').fill('BOQ dự thầu phần móng');
  await page.getByRole('dialog').getByRole('button', { name: 'Tạo' }).click();
  await page.getByRole('heading', { name: 'BOQ dự thầu phần móng' }).waitFor();
  await page.getByRole('button', { name: 'Thêm dòng' }).click();
  d = page.getByRole('dialog');
  await d.getByLabel('Loại').selectOption('SECTION');
  await d.getByLabel('Số hiệu').fill('A'); await d.getByLabel('Diễn giải').fill('Phần móng');
  await d.getByRole('button', { name: 'Lưu' }).click(); await toastText(page, 'Đã thêm dòng');
  await page.getByRole('button', { name: 'Thêm dòng' }).click();
  d = page.getByRole('dialog');
  await d.getByLabel('Thuộc hạng mục').selectOption({ label: 'A – Phần móng' });
  await d.getByLabel('Số hiệu').fill('A.1'); await d.getByLabel('Diễn giải').fill('Bê tông móng M300');
  await d.getByLabel('ĐVT').selectOption({ label: 'M3' });
  await d.getByLabel('Khối lượng').fill('850'); await d.getByLabel('Đơn giá').fill('1950000');
  await d.getByRole('button', { name: 'Lưu' }).click(); await toastText(page, 'Đã thêm dòng');
  await page.getByText('1.657.500.000').first().waitFor();
  // Q5 (Đợt 2): an estimate is made on a cost summary template the company declared – the E2E template, rates typed in the dialog
  const tplId = await calcTemplateId(api, token);
  await page.getByRole('button', { name: 'Lập dự toán' }).click();
  d = page.getByRole('dialog');
  await d.getByLabel(/^Mẫu tổng hợp kinh phí/).selectOption(String(tplId));
  for (const name of ['Chi phí chung (%)', 'Thu nhập chịu thuế tính trước (%)', 'Thuế GTGT (%)']) await d.getByLabel(name).fill('0');
  await d.getByRole('button', { name: 'Lập dự toán' }).click();
  await toastText(page, 'Đã lập dự toán');
  await shot(page, 'p2-12-boq-estimate', true);
  const boqUrl = page.url();
  // V081: the BOQ and then the estimate go through the configured approval workflow; the director decides in the approval inbox
  const approveInInbox = async (text) => {
    await dp.goto(`${BASE}/approvals`);
    await dp.locator('tbody tr', { hasText: text }).first().click();
    await dp.getByRole('button', { name: 'Phê duyệt', exact: true }).click();
    await dp.getByRole('dialog', { name: 'Phê duyệt' }).getByLabel(/Ý kiến/).fill('Đồng ý.');
    await dp.getByRole('dialog', { name: 'Phê duyệt' }).getByRole('button', { name: 'Phê duyệt' }).click();
    await toastText(dp, 'Đã phê duyệt');
  };
  assert(await page.getByRole('button', { name: 'Duyệt BOQ' }).count() === 0, 'no direct BOQ approval');
  await page.getByTestId('estimate-review').getByRole('button', { name: 'Trình duyệt' }).click();
  await page.getByRole('dialog').getByRole('button', { name: 'Trình duyệt' }).click();
  await toastText(page, 'Đã trình duyệt');
  await approveInInbox('BOQ dự thầu phần móng');
  await page.goto(boqUrl);
  await page.getByRole('row').filter({ hasText: 'Nháp' }).getByRole('button', { name: 'Trình duyệt' }).click();
  await toastText(page, 'Đã trình duyệt dự toán');
  await approveInInbox('Dự toán chi phí');
  await page.goto(boqUrl);
  await page.getByText('Đã duyệt').first().waitFor();
  step('opportunity → tender → BOQ (section + item, total recalculated) → BOQ and estimate approved by director through the workflow');
  await page.goto(tenderUrl);
  await page.getByRole('button', { name: 'Trình giá' }).click();
  d = page.getByRole('dialog');
  await d.getByLabel('BOQ dự thầu (đã duyệt)').selectOption({ index: 1 });
  await d.getByLabel('Dự toán đã duyệt').locator('option').nth(1).waitFor({ state: 'attached' });
  await d.getByLabel('Dự toán đã duyệt').selectOption({ index: 1 });
  await d.getByRole('button', { name: 'Trình duyệt' }).click();
  await toastText(page, 'Đã trình duyệt giá');
  await page.getByText('Giá dự thầu đang chờ phê duyệt').waitFor();
  await shot(page, 'p2-13-tender-price-approval', true);
  step('tender price submitted for approval');

  // 10. Screens + mobile (portal and internal)
  for (const [url, name] of [['/crm', 'p2-14-crm'], ['/tenders', 'p2-15-tenders'], ['/rfqs', 'p2-16-rfqs'], ['/materials', 'p2-17-materials']]) {
    await page.goto(BASE + url); await page.waitForLoadState('networkidle'); await shot(page, name);
  }
  const m = await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' });
  const mp = await m.newPage(); watch(mp, 'mobile-portal');
  await login(mp, b.user, NEW_PASS);
  await mp.waitForURL(`${BASE}/portal`); await mp.waitForLoadState('networkidle');
  await shot(mp, 'p2-m1-portal');
  await mp.getByRole('list', { name: 'Yêu cầu báo giá được mời' }).getByText(`Thép móng khu A ${run}`).click();
  await mp.getByText('Báo giá đã gửi').waitFor(); await shot(mp, 'p2-m2-portal-rfq', true);
  const overflow = (await mp.evaluate(() => document.documentElement.scrollWidth)) - mp.viewportSize().width;
  if (overflow > 1) problems.push(`portal mobile horizontal overflow ${overflow}px`);
  const mi = await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' });
  const mip = await mi.newPage(); watch(mip, 'mobile-internal');
  await login(mip, ADMIN, ADMIN_PASS); await mip.getByRole('heading', { name: 'Bảng điều khiển' }).waitFor();
  await mip.goto(rfqUrl); await mip.getByText('Đã chọn NCC').first().waitFor(); await shot(mip, 'p2-m3-rfq', true);
  await mip.goto(`${BASE}/materials`); await mip.waitForLoadState('networkidle'); await shot(mip, 'p2-m4-materials');
  const o2 = (await mip.evaluate(() => document.documentElement.scrollWidth)) - mip.viewportSize().width;
  if (o2 > 1) problems.push(`internal mobile horizontal overflow ${o2}px`);
  step('mobile screens');

  await browser.close();
  const real = problems.filter(p => !/Failed to load resource: the server responded with a status of (400|401|403|404|409|422)/.test(p));
  if (real.length) { console.error('PROBLEMS:\n' + real.join('\n')); process.exit(1); }
  console.log(`E2E phase 2 OK – screenshots in ${OUT}`);
})().catch(async e => {
  for (const [tag, p] of pages) { try { await p.screenshot({ path: `${OUT}/FAIL-${tag}.png` }); } catch { /* closed */ } }
  console.error('E2E FAILED:', e.message); console.error(problems.join('\n')); process.exit(1);
});
