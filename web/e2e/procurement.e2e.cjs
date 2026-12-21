/*
 * Phase-3 end-to-end flow against a running stack (API + web). No mocks.
 *   BASE_URL=http://localhost:5173 TENANT=DEMO ADMIN_USER=admin ADMIN_PASS=... node e2e/procurement.e2e.cjs
 * Purchase request (UI) → director approval → RFQ from the request (UI) → supplier quotes in the portal → award → PO from the award (UI)
 * → approval → committed cost ledger matches the PO → PO sent → supplier sees it in the portal, uploads a file and attaches it to a legal document.
 * BOQ → subcontract work package (UI) → subcontract RFQ (UI) → award → subcontract from the award (UI) → approval → ledger matches the contract.
 * Security probes: a supplier cannot call internal purchasing APIs nor download another partner's file. Desktop + mobile screenshots;
 * fails on console errors, 5xx responses or horizontal overflow on mobile.
 */
const { chromium, devices } = require('playwright');
const fs = require('fs');
const os = require('os');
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
async function pick(page, label, text, option) {
  await page.getByLabel(label).fill(text);
  await page.getByRole('option', { name: option ?? new RegExp(text) }).first().click();
}
const loginApi = async (user, pass) => (await api('', 'POST', '/api/auth/login', { tenantCode: TENANT, userName: user, password: pass })).accessToken;
async function activate(user, temp) {
  const t = await loginApi(user, temp);
  await api(t, 'POST', '/api/auth/change-password', { currentPassword: temp, newPassword: NEW_PASS });
  return loginApi(user, NEW_PASS);
}
async function approve(dirToken, instanceId) {
  const tasks = await api(dirToken, 'GET', '/api/workflow/tasks?pageSize=200');
  const t = tasks.items.find(x => x.instanceId === instanceId);
  assert(t, `director has a task for instance ${instanceId}`);
  await api(dirToken, 'POST', `/api/workflow/tasks/${t.taskId}/act`, { action: 'APPROVE', comment: 'Đồng ý (E2E)' });
}
async function vendor(token, name, vendorType) {
  const tax = '0' + String(Math.floor(100_000_000 + Math.random() * 899_999_999));
  await api('', 'POST', '/api/public/vendor-registrations', { tenantCode: TENANT, companyName: name, taxCode: tax, email: `${tax}@example.vn`, vendorType, phone: '0900000000' });
  const reg = (await api(token, 'GET', `/api/vendors/registrations?search=${tax}`)).items[0];
  const ok = await api(token, 'POST', `/api/vendors/registrations/${reg.id}/approve`, { createPortalUser: true });
  return { partnerId: ok.partnerId, user: ok.portalUserName, token: await activate(ok.portalUserName, ok.temporaryPassword) };
}
async function awardBy(token, dir, rfqId, v, unitPrice) {
  await api(token, 'POST', `/api/rfqs/${rfqId}/invitations`, { partnerIds: [v.partnerId] });
  await api(token, 'POST', `/api/rfqs/${rfqId}/issue`);
  const rfq = await api(v.token, 'GET', `/api/portal/rfqs/${rfqId}`);
  await api(v.token, 'POST', `/api/portal/rfqs/${rfqId}/quotations`, {
    validUntil: '2027-12-31', deliveryDays: 7, paymentTerms: '30 ngày', warrantyMonths: 12, shippingCost: 0, otherCost: 0, discountAmount: 0,
    lines: rfq.lines.map(l => ({ rfqLineId: l.id, unitPrice, vatRate: 10, brandOffered: null, origin: 'Việt Nam' })),
  });
  await api(token, 'POST', `/api/rfqs/${rfqId}/close`);
  await api(dir, 'POST', `/api/rfqs/${rfqId}/open`); // four-eyes: someone other than the RFQ's author unseals the prices
  const cmp = await api(token, 'GET', `/api/rfqs/${rfqId}/comparison`);
  const proposed = await api(token, 'POST', `/api/rfqs/${rfqId}/award`, { quotationId: cmp.suppliers[0].quotationId, reason: 'Giá tốt nhất, đạt kỹ thuật' });
  await approve(dir, proposed.awards[0].workflowInstanceId);
}
const idFrom = (page, seg) => Number(new URL(page.url()).pathname.split(`/${seg}/`)[1]);

(async () => {
  const browser = await chromium.launch();
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, deviceScaleFactor: 1, locale: 'vi-VN' });
  const page = await ctx.newPage(); watch(page, 'admin');

  // ---- Setup through the API (flows covered by phase-1/2 E2E) -----------------------------------------------------------
  const token = await loginApi(ADMIN, ADMIN_PASS);
  const investor = await api(token, 'POST', '/api/partners', { partnerName: `CĐT Kho vận E2E ${run}`, partnerType: 'ORGANIZATION', isInvestor: true, isCustomer: true, status: 'ACTIVE', email: `cdt${run}@example.vn` });
  const project = await api(token, 'POST', '/api/projects', { projectName: `Kho vận E2E ${run}`, investorPartnerId: investor.id, contractValue: 50e9, budgetAmount: 40e9, currencyCode: 'VND', startDate: '2026-12-01', plannedEndDate: '2027-12-31' });
  const roles = await api(token, 'GET', '/api/admin/roles');
  const companies = (await api(token, 'GET', '/api/auth/me')).companies.map(c => c.id);
  const dirName = `gdmh${run}`;
  const dirUser = await api(token, 'POST', '/api/admin/users', { userName: dirName, fullName: 'Giám đốc mua hàng E2E', email: `${dirName}@example.vn`, phone: null, password: 'Temp#Pass12345', userType: 'INTERNAL', partnerId: null, departmentId: null, hrOnlineEmployeeRef: null, companyIds: companies });
  await api(token, 'POST', `/api/admin/users/${dirUser.id}/roles`, { roleId: roles.find(r => r.roleCode === 'DIRECTOR').id, scopeType: 'TENANT', companyId: null, branchId: null, departmentId: null, projectId: null, validFrom: null, validTo: null });
  // pur.rfq.open joined the DIRECTOR template after this tenant was created; templates do not change existing roles, so grant it explicitly
  const openRole = await api(token, 'POST', '/api/admin/roles', { roleCode: `MOTHAU${run}`, roleName: `Mở niêm phong báo giá E2E ${run}`, description: null, permissions: ['pur.rfq.open', 'pur.rfq.view'] });
  await api(token, 'POST', `/api/admin/users/${dirUser.id}/roles`, { roleId: openRole.id, scopeType: 'TENANT', companyId: null, branchId: null, departmentId: null, projectId: null, validFrom: null, validTo: null });
  const dir = await activate(dirName, 'Temp#Pass12345');
  const catalog = await api(token, 'GET', '/api/materials/catalog');
  const kg = catalog.uoms.find(u => u.uomCode === 'KG'), m3 = catalog.uoms.find(u => u.uomCode === 'M3');
  const cat = await api(token, 'POST', '/api/materials/categories', { categoryCode: `P${run}`, categoryName: `Thép E2E ${run}`, sortOrder: 1 });
  let mat = await api(token, 'POST', '/api/materials', { materialName: `Thép thanh vằn D20 ${run}`, categoryId: cat.id, baseUomId: kg.id, specification: 'CB400-V' });
  mat = await api(token, 'POST', `/api/materials/${mat.id}/status`, { status: 'ACTIVE' });
  let boq = await api(token, 'POST', '/api/boqs', { boqName: 'BOQ hợp đồng', boqType: 'CONTRACT', projectId: project.id, currencyCode: 'VND' });
  boq = await api(token, 'POST', `/api/boqs/${boq.id}/items`, { itemNo: 'A', itemType: 'SECTION', description: 'Phần móng', quantity: 0, unitPrice: 0, sortOrder: 1 });
  const sectionId = boq.items[0].id;
  boq = await api(token, 'POST', `/api/boqs/${boq.id}/items`, { parentItemId: sectionId, itemNo: 'A.1', itemType: 'WORK', description: 'Bê tông móng M300', uomId: m3.id, quantity: 100, unitPrice: 2_000_000, sortOrder: 2 });
  await approve(dir, (await api(token, 'POST', `/api/boqs/${boq.id}/submit-review`, { note: null })).reviewInstanceId);
  boq = await api(token, 'GET', `/api/boqs/${boq.id}`);
  const supplier = await vendor(token, `NCC Thép E2E ${run}`, 'SUPPLIER');
  const sub = await vendor(token, `Thầu phụ bê tông E2E ${run}`, 'SUBCONTRACTOR');
  step(`setup: project ${project.projectCode}, director ${dirName}, supplier ${supplier.user}, subcontractor ${sub.user}, BOQ ${boq.boqNo} approved`);

  // ---- 1. Purchase request in the UI ---------------------------------------------------------------------------------------
  await login(page, ADMIN, ADMIN_PASS);
  await page.getByRole('heading', { name: 'Bảng điều khiển' }).waitFor();
  await menu(page, 'Phiếu yêu cầu vật tư');
  await page.getByRole('heading', { name: 'Phiếu yêu cầu vật tư' }).waitFor();
  await page.getByRole('button', { name: 'Tạo đề nghị' }).click();
  let d = page.getByRole('dialog');
  await pick(d, 'Dự án', project.projectCode);
  await d.getByLabel('Cần hàng trước ngày').fill('2027-01-15');
  await d.getByLabel('Mục đích sử dụng').fill('Thép móng khối A');
  await pick(d, /Dòng 1 – vật tư/, `D20 ${run}`);
  await d.getByLabel(/^Số lượng/).fill('10000');
  await d.getByLabel(/^Đơn giá dự kiến/).fill('16000');
  await shot(page, 'p3-01-pr-form');
  await d.getByRole('button', { name: 'Lưu nháp' }).click();
  await page.waitForURL(/\/purchase-requests\/\d+$/);
  const prId = idFrom(page, 'purchase-requests');
  await page.getByRole('button', { name: 'Trình duyệt' }).click();
  await page.getByRole('dialog').getByRole('button', { name: 'Trình duyệt' }).click();
  await toastText(page, 'Đã trình');
  const pr = await api(token, 'GET', `/api/purchase-requests/${prId}`);
  assert(pr.status === 'PENDING_APPROVAL' && pr.estimatedAmount === 160_000_000, `PR pending, 160M (got ${pr.status} ${pr.estimatedAmount})`);
  await approve(dir, pr.workflowInstanceId);
  step(`PR ${pr.prNo} created in the UI, submitted, approved by the director`);

  // ---- 2. RFQ from the request (UI) → portal quotation → award -------------------------------------------------------------
  await page.reload();
  await page.getByRole('button', { name: 'Mời báo giá' }).click();
  d = page.getByRole('dialog');
  await d.getByLabel('Tiêu đề').fill(`Báo giá thép D20 ${run}`);
  await d.getByRole('button', { name: 'Tạo yêu cầu báo giá' }).click();
  await page.waitForURL(/\/rfqs\/\d+$/);
  const rfqId = idFrom(page, 'rfqs');
  await page.getByText(`Từ đề nghị`).waitFor();
  await awardBy(token, dir, rfqId, supplier, 15_500);
  step('RFQ generated from the PR (linked), quoted in the portal, awarded and approved');

  // ---- 3. PO from the award (UI) → approval → ledger matches ----------------------------------------------------------------
  await page.goto(`${BASE}/rfqs/${rfqId}?tab=award`);
  await page.getByRole('button', { name: 'Tạo đơn mua hàng' }).click();
  d = page.getByRole('dialog');
  await d.getByLabel('Ngày giao dự kiến').fill('2027-01-20');
  await d.getByRole('button', { name: 'Tạo đơn nháp' }).click();
  await page.waitForURL(/\/purchase-orders\/\d+$/);
  const poId = idFrom(page, 'purchase-orders');
  await page.getByRole('button', { name: 'Trình duyệt' }).click();
  await page.getByRole('dialog').getByRole('button', { name: 'Trình duyệt' }).click();
  await toastText(page, 'Đã trình');
  let po = await api(token, 'GET', `/api/purchase-orders/${poId}`);
  assert(po.subtotalAmount === 155_000_000 && po.lines[0].unitPrice === 15_500, 'PO uses the awarded price');
  let sum = await api(token, 'GET', `/api/projects/${project.id}/cost-summary`);
  assert(sum.committedCost === 0, 'nothing committed before approval');
  await approve(dir, po.workflowInstanceId);
  await page.reload();
  await page.getByText('khớp giá trị đơn (chưa VAT)').waitFor();
  await shot(page, 'p3-02-po-approved-ledger-match', true);
  await page.getByRole('button', { name: 'Gửi nhà cung cấp' }).click();
  await page.getByRole('dialog').getByRole('button', { name: 'Gửi' }).click();
  await page.getByText('Đã gửi NCC').first().waitFor();
  sum = await api(token, 'GET', `/api/projects/${project.id}/cost-summary`);
  assert(sum.poReconciled && sum.poCommittedLedger === 155_000_000, `ledger matches PO (got ${sum.poCommittedLedger})`);
  step(`PO ${po.poNo} from the award: approved, COMMITTED 155,000,000 = PO subtotal, sent to supplier`);

  // ---- 4. Subcontract: work package (UI) → subcontract RFQ (UI) → award → contract (UI) → approval --------------------------
  await page.goto(`${BASE}/work-packages`);
  await page.getByRole('button', { name: 'Tạo gói' }).click();
  d = page.getByRole('dialog');
  await pick(d, 'Dự án', project.projectCode);
  await d.getByLabel('Tên gói').fill('Bê tông móng');
  await d.getByRole('button', { name: 'Lấy từ dự toán' }).click();
  const est = d.getByRole('region', { name: 'Chọn hạng mục từ dự toán' });
  await est.getByRole('checkbox', { name: /A\.1 Bê tông móng M300/ }).check();
  await est.getByRole('button', { name: /Thêm 1 hạng mục/ }).click();
  await d.getByLabel('Khối lượng (dòng 1)').fill('100');
  await d.getByRole('button', { name: 'Lưu' }).click();
  await page.waitForURL(/\/work-packages\/\d+$/);
  await page.getByRole('button', { name: 'Mời báo giá thầu phụ' }).click();
  await page.getByRole('dialog').getByRole('button', { name: 'Tạo yêu cầu báo giá' }).click();
  await page.waitForURL(/\/rfqs\/\d+$/);
  const subRfqId = idFrom(page, 'rfqs');
  const probe = await call(token, 'POST', `/api/rfqs/${subRfqId}/invitations`, { partnerIds: [supplier.partnerId] });
  assert(probe.status === 400, `a plain supplier cannot be invited to a subcontract RFQ (got ${probe.status})`);
  await awardBy(token, dir, subRfqId, sub, 1_500_000);
  await page.goto(`${BASE}/rfqs/${subRfqId}?tab=award`);
  assert(await page.getByRole('button', { name: 'Tạo đơn mua hàng' }).count() === 0, 'no PO button on a subcontract award');
  await page.getByRole('button', { name: 'Tạo hợp đồng' }).click();
  d = page.getByRole('dialog');
  await d.getByLabel('Tên hợp đồng').fill('HĐ thầu phụ bê tông móng');
  await d.getByLabel('Ngày ký').fill('2026-12-10');
  await d.getByRole('button', { name: 'Tạo hợp đồng nháp' }).click();
  await page.waitForURL(/\/contracts\/\d+$/);
  const ctrId = idFrom(page, 'contracts');
  await page.getByRole('button', { name: 'Trình duyệt' }).click();
  await page.getByRole('dialog').getByRole('button', { name: 'Trình duyệt' }).click();
  await toastText(page, 'Đã trình');
  const ctr = await api(token, 'GET', `/api/contracts/${ctrId}`);
  assert(ctr.contractType === 'SUBCONTRACT' && ctr.pricingType === 'UNIT_PRICE' && ctr.originalValue === 150_000_000, 'unit-price subcontract at the awarded price');
  await approve(dir, ctr.workflowInstanceId);
  await page.reload();
  await page.getByText('Đang hiệu lực').first().waitFor();
  await shot(page, 'p3-03-contract-active', true);
  step(`subcontract ${ctr.contractNo} from work package + subcontract RFQ: approved, 150,000,000 committed`);

  // ---- 5. Project cost tab: both reconciliations hold ---------------------------------------------------------------------
  await page.goto(`${BASE}/projects/${project.id}?tab=cost`);
  await page.getByText('Đơn mua hàng: sổ cam kết khớp chứng từ').waitFor();
  await page.getByText('Hợp đồng & phát sinh: sổ cam kết khớp chứng từ').waitFor();
  sum = await api(token, 'GET', `/api/projects/${project.id}/cost-summary`);
  assert(sum.committedCost === 305_000_000 && sum.poReconciled && sum.contractReconciled, `committed 305M and reconciled (got ${sum.committedCost})`);
  await shot(page, 'p3-04-project-cost', true);
  await page.goto(`${BASE}/projects/${project.id}?tab=contracts`);
  await page.getByText(ctr.contractNo).first().waitFor();
  step('project cost ledger: COMMITTED 305,000,000 = PO 155,000,000 + subcontract 150,000,000 (both reconciled)');

  // ---- 6. Supplier portal: orders, files, legal document attachment, isolation -------------------------------------------
  const sc = await browser.newContext({ viewport: { width: 1366, height: 900 }, locale: 'vi-VN' });
  const sp = await sc.newPage(); watch(sp, 'supplier');
  await login(sp, supplier.user, NEW_PASS);
  await sp.waitForURL(`${BASE}/portal`);
  await sp.getByRole('navigation', { name: 'Điều hướng cổng NCC' }).getByRole('link', { name: 'Đơn đặt hàng' }).click();
  await sp.getByText(po.poNo).first().click();
  await sp.getByRole('heading', { name: `Đơn đặt hàng ${po.poNo}` }).waitFor();
  await shot(sp, 'p3-05-portal-order', true);
  const file = path.join(os.tmpdir(), `nangluc-${run}.pdf`);
  fs.writeFileSync(file, '%PDF-1.4\n1 0 obj<<>>endobj\ntrailer<<>>\n%%EOF\n');
  await sp.goto(`${BASE}/portal/files`);
  await sp.getByRole('button', { name: 'Tải tệp lên' }).click();
  d = sp.getByRole('dialog');
  await d.locator('input[type=file]').setInputFiles(file);
  await d.getByLabel('Tiêu đề').fill('Giấy phép kinh doanh (scan)');
  await d.getByRole('button', { name: 'Tải lên' }).click();
  await toastText(sp, 'Đã tải tệp lên');
  await sp.getByText('Giấy phép kinh doanh (scan)').first().waitFor();
  await sp.goto(`${BASE}/portal/profile`);
  await sp.getByRole('button', { name: 'Thêm' }).click();
  d = sp.getByRole('dialog');
  await d.getByLabel('Số hiệu').fill(`GP-${run}`);
  await d.getByLabel('Bản scan đính kèm').selectOption({ index: 1 });
  await d.getByRole('button', { name: 'Lưu' }).click();
  await toastText(sp, 'Đã thêm giấy tờ');
  const myFiles = await api(supplier.token, 'GET', '/api/portal/files');
  const fileId = myFiles.items[0].id;
  assert((await call(supplier.token, 'GET', '/api/purchase-orders')).status === 403, 'supplier cannot call the internal PO API');
  assert((await call(supplier.token, 'GET', `/api/projects/${project.id}/cost-summary`)).status === 403, 'supplier cannot read the cost ledger');
  const other = await fetch(`${BASE}/api/portal/files/${fileId}/download`, { headers: { Authorization: `Bearer ${sub.token}` } });
  assert(other.status === 404, `another partner cannot download the file (got ${other.status})`);
  assert(!(await api(sub.token, 'GET', '/api/portal/purchase-orders')).items.some(x => x.id === poId), "subcontractor does not see the supplier's PO");
  step('portal: order visible to its supplier only; file uploaded, attached to a legal document; isolation checks pass');

  // ---- 7. Mobile ---------------------------------------------------------------------------------------------------------
  const mc = await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' });
  const mp = await mc.newPage(); watch(mp, 'mobile-portal');
  await login(mp, supplier.user, NEW_PASS);
  await mp.waitForURL(`${BASE}/portal`);
  await mp.goto(`${BASE}/portal/orders`); await mp.getByText(po.poNo).locator('visible=true').first().waitFor();
  await shot(mp, 'p3-m1-portal-orders');
  let overflow = (await mp.evaluate(() => document.documentElement.scrollWidth)) - mp.viewportSize().width;
  if (overflow > 1) problems.push(`portal orders mobile horizontal overflow ${overflow}px`);
  const mi = await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' });
  const ip = await mi.newPage(); watch(ip, 'mobile-internal');
  await login(ip, ADMIN, ADMIN_PASS);
  await ip.getByRole('heading', { name: 'Bảng điều khiển' }).waitFor();
  for (const [url, name, text] of [[`/contracts/${ctrId}`, 'p3-m2-contract', ctr.contractNo], [`/purchase-orders/${poId}`, 'p3-m3-po', po.poNo], [`/projects/${project.id}?tab=cost`, 'p3-m4-project-cost', 'Chi phí dự án']]) {
    await ip.goto(BASE + url); await ip.getByText(text).locator('visible=true').first().waitFor(); await ip.waitForLoadState('networkidle');
    await shot(ip, name, true);
    overflow = (await ip.evaluate(() => document.documentElement.scrollWidth)) - ip.viewportSize().width;
    if (overflow > 1) problems.push(`${url} mobile horizontal overflow ${overflow}px`);
  }
  step('mobile screens captured');

  await browser.close();
  if (problems.length) { console.error('PROBLEMS:\n' + problems.join('\n')); process.exit(1); }
  console.log('PHASE 3 E2E PASSED');
})().catch(e => { console.error(e); if (problems.length) console.error('PROBLEMS:\n' + problems.join('\n')); process.exit(1); });
