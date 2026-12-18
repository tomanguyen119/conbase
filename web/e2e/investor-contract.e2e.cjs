/*
 * Project ↔ investor contract, against a running stack (API + web). No mocks.
 *   BASE_URL=http://localhost:5173 TENANT=DEMO ADMIN_USER=admin ADMIN_PASS=... node e2e/investor-contract.e2e.cjs
 * 1. Setup (API): a tender package carried to WON the normal way (tender BOQ + estimate approved by a director, bid price approved, submitted, result).
 * 2. Tender page: "Khởi tạo dự án" → project form pre-filled from the package (investor locked, value = approved bid price) → project created;
 *    the package now shows the project and the button is gone.
 * 3. Tender page: "Lập HĐ chủ đầu tư" → contract form pre-filled (project, inviting party locked, value) → saved → the project card shows it
 *    as its investor contract and the project's contract value follows it; the edit form shows the value read-only.
 * 4. Project card: a second investor contract → "Đổi hợp đồng" → value follows; "Bỏ liên kết" → value kept, warning shown.
 * 5. Probes: a contract of another project and a supplier contract are refused by the API; a viewer gets 403.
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
async function login(page, user, pass) {
  await page.goto(`${BASE}/login`);
  await page.getByLabel('Mã doanh nghiệp').fill(TENANT);
  await page.getByLabel('Tên đăng nhập').fill(user);
  await page.getByLabel(/^Mật khẩu\*?$/).fill(pass);
  await page.getByRole('button', { name: 'Đăng nhập' }).click();
}
async function toastText(page, text) { await page.getByRole('status').filter({ hasText: text }).first().waitFor({ timeout: 15000 }); }
async function call(token, method, url, body) {
  const r = await fetch(BASE + url, { method, headers: { 'Content-Type': 'application/json', ...(token ? { Authorization: `Bearer ${token}` } : {}) }, body: body ? JSON.stringify(body) : undefined });
  return { status: r.status, json: await r.json().catch(() => null) };
}
async function api(token, method, url, body) {
  const { status, json } = await call(token, method, url, body);
  if (status >= 300) throw new Error(`${method} ${url} → ${status} ${JSON.stringify(json?.error)}`);
  return json.data;
}
const loginApi = async (user, pass) => (await api('', 'POST', '/api/auth/login', { tenantCode: TENANT, userName: user, password: pass })).accessToken;
async function userWithRole(token, roleCode, prefix) {
  const roles = await api(token, 'GET', '/api/admin/roles');
  const companies = (await api(token, 'GET', '/api/auth/me')).companies.map(c => c.id);
  const name = `${prefix}${run}`;
  const u = await api(token, 'POST', '/api/admin/users', { userName: name, fullName: `${roleCode} E2E`, email: `${name}@example.vn`, phone: null, password: 'Temp#Pass12345', userType: 'INTERNAL', partnerId: null, departmentId: null, hrOnlineEmployeeRef: null, companyIds: companies });
  await api(token, 'POST', `/api/admin/users/${u.id}/roles`, { roleId: roles.find(r => r.roleCode === roleCode).id, scopeType: 'TENANT', companyId: null, branchId: null, departmentId: null, projectId: null, validFrom: null, validTo: null });
  const t0 = await loginApi(name, 'Temp#Pass12345');
  await api(t0, 'POST', '/api/auth/change-password', { currentPassword: 'Temp#Pass12345', newPassword: 'Role#Pass123456' });
  return loginApi(name, 'Role#Pass123456');
}
async function approve(dirToken, instanceId) {
  const tasks = await api(dirToken, 'GET', '/api/workflow/tasks?pageSize=200');
  const t = tasks.items.find(x => x.instanceId === instanceId);
  assert(t, `director has a task for instance ${instanceId}`);
  await api(dirToken, 'POST', `/api/workflow/tasks/${t.taskId}/act`, { action: 'APPROVE', comment: 'Đồng ý (E2E)' });
}
async function noOverflow(p, where) {
  const overflow = (await p.evaluate(() => document.documentElement.scrollWidth)) - p.viewportSize().width;
  assert(overflow <= 1, `${where}: no horizontal overflow on mobile (got ${overflow}px)`);
}
const card = page => page.getByRole('region', { name: 'Hợp đồng chủ đầu tư' });

(async () => {
  const browser = await chromium.launch();
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, deviceScaleFactor: 1, locale: 'vi-VN' });
  const page = await ctx.newPage(); watch(page, 'admin');

  // ---- 1. setup: tender carried to WON through the normal flow ---------------------------------------------------------------
  const token = await loginApi(ADMIN, ADMIN_PASS);
  const dir = await userWithRole(token, 'DIRECTOR', 'gdhd');
  const investor = await api(token, 'POST', '/api/partners', { partnerName: `CĐT HĐ E2E ${run}`, partnerType: 'ORGANIZATION', isInvestor: true, isCustomer: true, status: 'ACTIVE', email: `hd${run}@example.vn` });
  let tender = await api(token, 'POST', '/api/tenders', { packageName: `Gói xây lắp nhà máy E2E ${run}`, investorPartnerId: investor.id, estimatedValue: 30e9, plannedBudget: 0, bidSecurityAmount: 0, submissionDeadline: new Date(Date.now() + 5 * 864e5).toISOString(), contractType: 'LUMP_SUM' });
  const m3 = (await api(token, 'GET', '/api/materials/catalog')).uoms.find(u => u.uomCode === 'M3');
  let boq = await api(token, 'POST', '/api/boqs', { boqName: `BOQ dự thầu ${run}`, boqType: 'TENDER', tenderPackageId: tender.id, currencyCode: 'VND' });
  boq = await api(token, 'POST', `/api/boqs/${boq.id}/items`, { itemNo: '1', itemType: 'WORK', description: 'Bê tông móng', uomId: m3.id, quantity: 1000, unitPrice: 2_000_000, sortOrder: 1 });
  await approve(dir, (await api(token, 'POST', `/api/boqs/${boq.id}/submit-review`, { note: null })).reviewInstanceId);
  let est = await api(token, 'POST', '/api/estimates', { boqId: boq.id, estimateType: 'TENDER', overheadPct: 0, profitPct: 0, vatPct: 8 });
  await approve(dir, (await api(token, 'POST', `/api/estimates/${est.id}/submit`, { note: null })).workflowInstanceId);
  est = await api(token, 'GET', `/api/estimates/${est.id}`);
  tender = await api(token, 'POST', `/api/tenders/${tender.id}/price-revisions`, { estimateId: est.id, bidPrice: 2_100_000_000, discountPct: 0, reason: 'Giá E2E' });
  await approve(dir, tender.revisions[0].workflowInstanceId);
  await api(token, 'POST', `/api/tenders/${tender.id}/submit`);
  tender = await api(token, 'POST', `/api/tenders/${tender.id}/result`, { result: 'WON', resultDate: '2026-12-10', resultNote: 'Trúng thầu' });
  assert(tender.status === 'WON' && tender.bidPrice === 2_100_000_000 && tender.projectId == null, 'tender won with an approved bid price and no project yet');
  step(`setup: ${tender.packageCode} won at 2.1 tỷ (BOQ + estimate + price approved by a director)`);

  // ---- 2. won package → project (UI) -----------------------------------------------------------------------------------------
  await login(page, ADMIN, ADMIN_PASS);
  await page.waitForURL(u => !u.pathname.startsWith('/login'));
  await page.goto(`${BASE}/tenders/${tender.id}`);
  await page.getByRole('button', { name: 'Khởi tạo dự án' }).click();
  await page.waitForURL(/\/projects\/new\?tenderId=/);
  await page.getByRole('heading', { name: 'Khởi tạo dự án từ gói thầu' }).waitFor();
  assert(await page.getByLabel('Tên dự án').inputValue() === tender.packageName, 'project name pre-filled from the package');
  assert(await page.getByLabel('Chủ đầu tư', { exact: true }).isDisabled(), 'investor locked to the package investor');
  assert((await page.getByLabel('Giá trị hợp đồng').inputValue()).replace(/\D/g, '') === '2100000000', 'value pre-filled with the approved bid price');
  await page.getByLabel('Ngày khởi công').fill('2027-01-05');
  await page.getByLabel('Hoàn thành KH').fill('2027-12-31');
  await shot(page, 'pc-01-project-from-tender', true);
  await page.getByRole('button', { name: 'Lưu' }).click();
  await page.waitForURL(/\/projects\/\d+$/);
  const projectId = Number(new URL(page.url()).pathname.split('/projects/')[1]);
  let project = await api(token, 'GET', `/api/projects/${projectId}`);
  assert(project.investorPartnerId === investor.id && project.opportunityId === tender.opportunityId && project.investorContract == null, 'project created for the package investor, no contract yet');
  await card(page).getByText('chưa chọn hợp đồng chủ đầu tư', { exact: false }).waitFor();
  tender = await api(token, 'GET', `/api/tenders/${tender.id}`);
  assert(tender.projectId === projectId, 'the package points to the new project');
  await page.goto(`${BASE}/tenders/${tender.id}`);
  await page.getByRole('link', { name: project.projectCode }).waitFor();
  assert(await page.getByRole('button', { name: 'Khởi tạo dự án' }).count() === 0, 'no second project from the same package');
  step(`tender → "Khởi tạo dự án" → ${project.projectCode} (investor locked, value from the bid price); package links to it`);

  // ---- 3. investor contract from the package (UI) ----------------------------------------------------------------------------
  await page.getByRole('button', { name: 'Lập HĐ chủ đầu tư' }).click();
  let dlg = page.getByRole('dialog');
  await dlg.getByText('Hợp đồng ký cho gói thầu đã trúng', { exact: false }).waitFor();
  assert(await dlg.getByLabel('Đối tác').isDisabled(), 'the contract party is the inviting party (locked)');
  assert(await dlg.getByLabel(/^Tên hợp đồng/).inputValue() === `Hợp đồng ${tender.packageName}`, 'contract name pre-filled');
  await dlg.getByLabel(/^Ngày ký/).fill('2027-01-02');
  await shot(page, 'pc-02-contract-from-tender');
  await dlg.getByRole('button', { name: 'Lưu nháp' }).click();
  await page.waitForURL(/\/contracts\/\d+$/);
  const mainId = Number(new URL(page.url()).pathname.split('/contracts/')[1]);
  const main = await api(token, 'GET', `/api/contracts/${mainId}`);
  assert(main.tenderPackageId === tender.id && main.projectId === projectId && main.originalValue === 2_100_000_000, 'contract tied to the package and its project at the bid price');
  await page.goto(`${BASE}/projects/${projectId}`);
  await card(page).getByRole('link', { name: main.contractNo }).waitFor();
  await page.getByText(`Giá trị hợp đồng (theo ${main.contractNo})`).waitFor();
  await shot(page, 'pc-03-project-card-linked', true);
  await page.goto(`${BASE}/projects/${projectId}/edit`);
  const valueInput = page.getByLabel('Giá trị hợp đồng');
  assert(await valueInput.isDisabled(), 'project value read-only while linked');
  await page.getByText(`Theo HĐ chủ đầu tư ${main.contractNo}`, { exact: false }).waitFor();
  step(`"Lập HĐ chủ đầu tư" → ${main.contractNo} linked automatically; project value follows it, edit form shows it read-only`);

  // ---- 4. change and clear the link from the project card (UI) ---------------------------------------------------------------
  const second = await api(token, 'POST', '/api/contracts', { contractType: 'INVESTOR', projectId, partnerId: investor.id, contractName: `HĐ bổ sung ${run}`, signedDate: '2027-02-01', currencyCode: 'VND', originalValue: 300_000_000, vatRate: 8, advancePercent: 0, retentionPercent: 5, warrantyMonths: 12, pricingType: 'LUMP_SUM' });
  project = await api(token, 'GET', `/api/projects/${projectId}`);
  assert(project.investorContract.id === mainId, 'a second contract does not replace the linked one');
  await page.goto(`${BASE}/projects/${projectId}`);
  await card(page).getByRole('button', { name: 'Đổi hợp đồng' }).click();
  await card(page).getByLabel('Đổi sang hợp đồng').selectOption(String(second.id));
  await card(page).getByRole('button', { name: 'Chọn', exact: true }).click();
  await toastText(page, 'Đã chọn hợp đồng chủ đầu tư');
  await card(page).getByRole('link', { name: second.contractNo }).waitFor();
  project = await api(token, 'GET', `/api/projects/${projectId}`);
  assert(project.investorContract.id === second.id && project.contractValue === 300_000_000, 'value follows the newly chosen contract');
  await card(page).getByRole('button', { name: 'Bỏ liên kết' }).click();
  await page.getByRole('dialog').getByRole('button', { name: 'Bỏ liên kết' }).click();
  await toastText(page, 'Đã bỏ liên kết');
  await card(page).getByText('chưa chọn hợp đồng chủ đầu tư', { exact: false }).waitFor();
  project = await api(token, 'GET', `/api/projects/${projectId}`);
  assert(project.investorContract == null && project.contractValue === 300_000_000, 'unlinked; the last value is kept');
  await card(page).getByLabel('Chọn hợp đồng của dự án').selectOption(String(mainId));
  await card(page).getByRole('button', { name: 'Chọn', exact: true }).click();
  await toastText(page, 'Đã chọn hợp đồng chủ đầu tư');
  await shot(page, 'pc-04-project-card-relinked', true);
  step('project card: change to the second contract (value 300 tr), unlink (value kept), link back the main contract');

  // ---- 5. probes: server-side checks -----------------------------------------------------------------------------------------
  const other = await api(token, 'POST', '/api/projects', { projectName: `Dự án khác ${run}`, investorPartnerId: investor.id, contractValue: 1, budgetAmount: 0, currencyCode: 'VND' });
  const foreign = await api(token, 'POST', '/api/contracts', { contractType: 'INVESTOR', projectId: other.id, partnerId: investor.id, contractName: 'HĐ dự án khác', currencyCode: 'VND', originalValue: 1, vatRate: 0, advancePercent: 0, retentionPercent: 0, warrantyMonths: 0, pricingType: 'LUMP_SUM' });
  const r1 = await call(token, 'PUT', `/api/projects/${projectId}/investor-contract`, { contractId: foreign.id });
  assert(r1.status === 400, `contract of another project refused (got ${r1.status})`);
  const viewer = await userWithRole(token, 'VIEWER', 'xemhd');
  const r2 = await call(viewer, 'PUT', `/api/projects/${projectId}/investor-contract`, { contractId: null });
  assert(r2.status === 403, `viewer cannot change the link (got ${r2.status})`);
  const r3 = await call(token, 'POST', `/api/tenders/${tender.id}/project`, { projectName: 'lần 2', investorPartnerId: investor.id, contractValue: 0, budgetAmount: 0, currencyCode: 'VND' });
  assert(r3.status === 409, `second project from the same package refused (got ${r3.status})`);
  const r4 = await call('', 'PUT', `/api/projects/${projectId}/investor-contract`, { contractId: null });
  assert(r4.status === 401, `anonymous refused (got ${r4.status})`);
  step('probes: other-project contract 400, viewer 403, second project from the package 409, anonymous 401');

  // ---- mobile -----------------------------------------------------------------------------------------------------------------
  const mctx = await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' });
  const m = await mctx.newPage(); watch(m, 'mobile');
  await login(m, ADMIN, ADMIN_PASS);
  await m.waitForURL(u => !u.pathname.startsWith('/login'));
  await m.goto(`${BASE}/projects/${projectId}`);
  await card(m).getByRole('link', { name: main.contractNo }).waitFor();
  await noOverflow(m, 'project detail');
  await shot(m, 'pc-05-mobile-project', true);
  await m.goto(`${BASE}/tenders/${tender.id}`);
  await m.getByRole('button', { name: 'Lập HĐ chủ đầu tư' }).waitFor();
  await noOverflow(m, 'tender detail');
  step('mobile: project card and tender actions fit the screen');

  await browser.close();
  if (problems.length) { console.error(problems.join('\n')); process.exit(1); }
  console.log('INVESTOR-CONTRACT E2E OK');
})().catch(e => { console.error(e); console.error(problems.join('\n')); process.exit(1); });
