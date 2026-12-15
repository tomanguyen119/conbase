/*
 * Report Studio phase 6 (scheduling, distribution, export engine) end-to-end against a running stack (API with its background worker + web).
 * No sample data: two active projects get approved purchase orders through the business APIs – A: 8 000 kg × 15 000 = 120 000 000, B: 100 kg ×
 * 15 000 = 1 500 000 (committed cost). The administrator builds a report on both projects and shares it with a project manager (rights on A only)
 * and a director (whole company).
 *   BASE_URL=http://localhost:5173 TENANT=DEMO ADMIN_USER=admin ADMIN_PASS=... node e2e/studio-schedules.e2e.cjs
 * 1. Admin: "Xuất tệp" → Excel produced in the background → downloaded (a real .xlsx).
 * 2. Admin: "Lập lịch gửi" → schedule (CSV, weekly) for the PM and the director → "Gửi ngay" → run history: both delivered.
 * 3. Each recipient's file holds only what THEY may see: the PM's has A (120 000 000) and not B; the director's has both. Nobody else can download
 *    a recipient's file (404). The PM sees the file in "Tệp xuất của tôi" and not the admin's schedule.
 * 4. Phone: schedules and exports pages without horizontal overflow. Fails on console errors or unexpected 4xx/5xx.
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
const NEW_PASS = 'Studio#P6-2026';
fs.mkdirSync(OUT, { recursive: true });

const problems = [];
function watch(page, tag, allow = []) {
  page.on('console', m => {
    if (m.type() !== 'error' || allow.some(a => typeof a === 'string' && m.text().includes(a))) return;
    if (/status of 4\d\d/.test(m.text())) return;
    problems.push(`[${tag}] console: ${m.text()}`);
  });
  page.on('response', r => {
    const sig = `${r.status()} ${r.request().method()} ${new URL(r.url()).pathname}`;
    if (r.status() >= 400 && r.status() < 500 && r.url().includes('/api/') && !allow.some(a => (a instanceof RegExp ? a.test(sig) : String(r.status()) === a)))
      problems.push(`[${tag}] unexpected ${r.status()} ${r.request().method()} ${r.url()}`);
    if (r.status() >= 500) problems.push(`[${tag}] ${r.status()} ${r.url()}`);
  });
  page.on('pageerror', e => problems.push(`[${tag}] pageerror: ${e.message}`));
}
const step = s => console.log(`✔ ${s}`);
const shot = (p, name, full = false) => p.screenshot({ path: `${OUT}/${name}.png`, fullPage: full });
const assert = (c, msg) => { if (!c) throw new Error(`ASSERT: ${msg}`); };
const sleep = ms => new Promise(r => setTimeout(r, ms));

async function login(page, user, pass) {
  await page.goto(`${BASE}/login`);
  await page.getByLabel('Mã doanh nghiệp').fill(TENANT);
  await page.getByLabel('Tên đăng nhập').fill(user);
  await page.getByLabel(/^Mật khẩu\*?$/).fill(pass);
  await page.getByRole('button', { name: 'Đăng nhập' }).click();
  await page.getByRole('heading', { name: 'Bảng điều khiển' }).locator('visible=true').first().waitFor();
}
async function toastText(page, text) { await page.getByRole('status').filter({ hasText: text }).first().waitFor({ timeout: 20000 }); }
async function call(token, method, url, body, tries = 0) {
  const r = await fetch(BASE + url, { method, headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${token}` }, body: body ? JSON.stringify(body) : undefined });
  if (r.status === 429 && tries < 3) { await sleep(Number(r.headers.get('retry-after') || 30) * 1000); return call(token, method, url, body, tries + 1); }
  return { status: r.status, json: await r.json().catch(() => null) };
}
async function api(token, method, url, body) {
  const { status, json } = await call(token, method, url, body);
  if (status >= 300) throw new Error(`${method} ${url} → ${status} ${JSON.stringify(json?.error)}`);
  return json.data;
}
const loginApi = async (user, pass) => (await api('', 'POST', '/api/auth/login', { tenantCode: TENANT, userName: user, password: pass })).accessToken;
async function user(token, name, fullName, roleCode, projectId, roles, companies) {
  const u = await api(token, 'POST', '/api/admin/users', { userName: name, fullName, email: `${name}@example.vn`, phone: null, password: 'Temp#Pass12345', userType: 'INTERNAL', partnerId: null, departmentId: null, hrOnlineEmployeeRef: null, companyIds: companies });
  await api(token, 'POST', `/api/admin/users/${u.id}/roles`, { roleId: roles.find(r => r.roleCode === roleCode).id, scopeType: projectId ? 'PROJECT' : 'TENANT', companyId: null, branchId: null, departmentId: null, projectId, validFrom: null, validTo: null });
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
async function noOverflow(p, where) {
  const overflow = (await p.evaluate(() => document.documentElement.scrollWidth)) - p.viewportSize().width;
  assert(overflow <= 1, `${where}: no horizontal overflow on mobile (got ${overflow}px)`);
}

(async () => {
  const browser = await chromium.launch();
  // ---- setup through the business APIs (flows covered by earlier E2E) ---------------------------------------------------------------
  const token = await loginApi(ADMIN, ADMIN_PASS);
  const me = await api(token, 'GET', '/api/auth/me');
  const roles = await api(token, 'GET', '/api/admin/roles');
  const companies = me.companies.map(c => c.id);
  const dirName = `gdls${run}`, pmName = `pmls${run}`;
  const dir = await user(token, dirName, `Giám đốc Lịch gửi ${run}`, 'DIRECTOR', null, roles, companies);
  const investor = await api(token, 'POST', '/api/partners', { partnerName: `CĐT Lịch gửi E2E ${run}`, partnerType: 'ORGANIZATION', isInvestor: true, isCustomer: true, status: 'ACTIVE', email: `cdtls${run}@example.vn` });
  const projects = [];
  for (const n of ['A', 'B']) {
    let p = await api(token, 'POST', '/api/projects', { projectName: `Kho lạnh ${n} Lịch gửi ${run}`, investorPartnerId: investor.id, contractValue: 3e9, budgetAmount: 2e9, currencyCode: 'VND', startDate: '2026-12-01', plannedEndDate: '2027-12-31', projectManagerUserId: me.userId });
    await approve(dir, await api(token, 'POST', `/api/projects/${p.id}/submit-activation`));
    projects.push(await api(token, 'GET', `/api/projects/${p.id}`));
  }
  const [A, B] = projects;
  const tax = '0' + String(Math.floor(100_000_000 + Math.random() * 899_999_999));
  await api('', 'POST', '/api/public/vendor-registrations', { tenantCode: TENANT, companyName: `NCC Thép Lịch gửi ${run}`, taxCode: tax, email: `${tax}@example.vn`, vendorType: 'SUPPLIER', phone: '0900000000' });
  const reg = (await api(token, 'GET', `/api/vendors/registrations?search=${tax}`)).items[0];
  const supplierId = (await api(token, 'POST', `/api/vendors/registrations/${reg.id}/approve`, { createPortalUser: false })).partnerId;
  const catalog = await api(token, 'GET', '/api/materials/catalog');
  const kg = catalog.uoms.find(u => u.uomCode === 'KG');
  const cat = await api(token, 'POST', '/api/materials/categories', { categoryCode: `LG${run}`, categoryName: `Thép Lịch gửi ${run}`, sortOrder: 1 });
  let mat = await api(token, 'POST', '/api/materials', { materialName: `Thép hình Lịch gửi ${run}`, categoryId: cat.id, baseUomId: kg.id, specification: 'SS400' });
  mat = await api(token, 'POST', `/api/materials/${mat.id}/status`, { status: 'ACTIVE' });
  for (const [p, quantity] of [[A, 8_000], [B, 100]]) {
    let po = await api(token, 'POST', '/api/purchase-orders', { projectId: p.id, supplierPartnerId: supplierId, currencyCode: 'VND', lines: [{ materialId: mat.id, unitPrice: 15_000, vatRate: 10, quantity, costCodeId: null }] });
    po = await api(token, 'POST', `/api/purchase-orders/${po.id}/submit`);
    await approve(dir, po.workflowInstanceId);
  }
  const pm = await user(token, pmName, `Giám đốc dự án Lịch gửi ${run}`, 'PROJECT_MANAGER', A.id, roles, companies);
  const pmId = (await api(pm, 'GET', '/api/auth/me')).userId, dirId = (await api(dir, 'GET', '/api/auth/me')).userId;
  const reportName = `Chi phí định kỳ ${run}`;
  let report = await api(token, 'POST', '/api/studio/reports', { reportName, definition: {
    sections: [
      { id: 'k', type: 'KPI', title: 'Tổng quan', measures: ['COST_COMMITTED'] },
      { id: 't', type: 'TABLE', title: 'Theo dự án', measures: ['COST_COMMITTED'], dimensions: [{ dimension: 'PROJECT' }], showTotals: true },
    ],
    filters: [{ dimension: 'PROJECT', op: 'IN', values: [A.projectCode, B.projectCode] }],
  } });
  report = await api(token, 'PUT', `/api/studio/reports/${report.id}/shares`, [pmId, dirId].map(userId => ({ userId, roleId: null, canEdit: false })));
  step(`setup: ${A.projectCode} 120 000 000 / ${B.projectCode} 1 500 000 committed; report shared with the PM (A only) and the director`);

  // ---- 1. Admin: export to Excel from the report --------------------------------------------------------------------------------
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 950 }, locale: 'vi-VN', acceptDownloads: true });
  const page = await ctx.newPage();
  watch(page, 'admin');
  await login(page, ADMIN, ADMIN_PASS);
  await page.goto(`${BASE}/studio/reports/${report.id}`);
  await page.locator('[data-testid^="kpi-"]').first().getByText('121.500.000').waitFor({ timeout: 30000 });
  await page.getByRole('button', { name: 'Xuất tệp' }).click();
  const exp = page.getByRole('dialog');
  await exp.getByLabel(/Excel \(\.xlsx\)/).check();
  await exp.getByRole('button', { name: 'Lập tệp' }).click();
  await exp.getByRole('status').getByText('Hoàn tất').waitFor({ timeout: 120000 });
  await shot(page, 'studio-dist-01-export');
  const [dl] = await Promise.all([page.waitForEvent('download'), exp.getByRole('button', { name: 'Tải tệp' }).click()]);
  const xlsx = fs.readFileSync(await dl.path());
  assert(dl.suggestedFilename().endsWith('.xlsx') && xlsx.subarray(0, 2).toString() === 'PK' && xlsx.length > 2000, `a real workbook was downloaded (${dl.suggestedFilename()}, ${xlsx.length} B)`);
  await exp.getByRole('button', { name: 'Đóng', exact: true }).last().click();
  step(`export: Excel produced by the background worker and downloaded (${dl.suggestedFilename()}, ${xlsx.length} bytes)`);

  // ---- 2. Admin: schedule for the PM and the director, sent now ----------------------------------------------------------------
  await page.getByRole('button', { name: 'Lập lịch gửi' }).click();
  await page.getByRole('heading', { name: 'Lịch gửi báo cáo' }).first().waitFor();
  const sd = page.getByRole('dialog');
  await sd.getByRole('heading', { name: 'Lịch gửi báo cáo mới' }).waitFor();
  await sd.getByLabel(/Tên lịch gửi/).fill(`Gửi giao ban ${run}`);
  assert(await sd.getByLabel(/^Báo cáo/).inputValue() === String(report.id), 'the report is preset from the report page');
  await sd.getByLabel(/^Định dạng/).selectOption('CSV');
  await sd.getByLabel(/Giờ gửi/).fill('07:15');
  for (const name of [pmName, dirName]) {
    await sd.getByLabel('Tìm người nhận').fill(name);
    await sd.getByRole('list', { name: 'Người dùng có thể nhận' }).getByRole('button', { name: new RegExp(name) }).click();
  }
  await sd.getByRole('list', { name: 'Người nhận đã chọn' }).getByRole('listitem').nth(1).waitFor();
  await shot(page, 'studio-dist-02-schedule-dialog');
  await sd.getByRole('button', { name: 'Tạo lịch' }).click();
  await toastText(page, 'Đã tạo lịch gửi.');
  const sname = `Gửi giao ban ${run}`;
  await page.getByRole('row').filter({ hasText: sname }).getByText('Thứ Hai hằng tuần lúc 07:15').waitFor();
  await page.getByRole('button', { name: `Gửi ngay “${sname}”` }).click();
  await toastText(page, 'vào hàng đợi gửi');
  const runs = page.getByRole('list', { name: 'Các lượt gửi' });
  // wait for the run's own tally, not the first "Hoàn tất": a recipient line can finish before the run is complete
  await runs.locator('li').first().getByText(/Đã nhận: 2/).first().waitFor({ timeout: 150000 });
  const runText = await runs.innerText();
  assert(runText.includes('Gửi ngay') && runText.includes('Đã nhận: 2') && runText.includes(`Giám đốc dự án Lịch gửi ${run}`) && runText.includes(`Giám đốc Lịch gửi ${run}`), `both recipients delivered (got ${runText.replace(/\n/g, ' | ')})`);
  await shot(page, 'studio-dist-03-runs');
  await page.getByRole('dialog').getByRole('button', { name: 'Đóng', exact: true }).last().click();
  step('schedule created from the report (CSV, Monday 07:15), sent now: run DONE, 2 delivered');

  // ---- 3. Each file with its recipient's own rights ------------------------------------------------------------------------------
  async function recipientFile(t) {
    const jobs = await api(t, 'GET', '/api/studio/exports');
    const j = jobs.find(x => x.scheduleName === sname);
    assert(j && j.status === 'DONE' && j.canDownload, 'the recipient has the scheduled file');
    const r = await fetch(`${BASE}/api/studio/exports/${j.id}/download`, { headers: { Authorization: `Bearer ${t}` } });
    assert(r.status === 200, `recipient downloads the file (got ${r.status})`);
    return { job: j, csv: await r.text() };
  }
  const pmFile = await recipientFile(pm), dirFile = await recipientFile(dir);
  assert(pmFile.csv.includes(A.projectCode) && pmFile.csv.includes('120000000') && !pmFile.csv.includes(B.projectCode) && !pmFile.csv.includes('121500000'), 'PM file: project A only');
  assert(dirFile.csv.includes(A.projectCode) && dirFile.csv.includes(B.projectCode) && dirFile.csv.includes('121500000'), 'director file: both projects');
  for (const t of [token, dir]) {
    const r = await fetch(`${BASE}/api/studio/exports/${pmFile.job.id}/download`, { headers: { Authorization: `Bearer ${t}` } });
    assert(r.status === 404, `nobody else downloads the PM's file (got ${r.status})`);
  }
  const pmSchedules = await api(pm, 'GET', '/api/studio/schedules');
  assert(!pmSchedules.some(s => s.scheduleName === sname), 'the PM does not see the admin\'s schedule');
  step('per-recipient rights: PM file = A 120 000 000 only, director file = A + B (121 500 000); others get 404 on a recipient\'s file');

  const pctx = await browser.newContext({ viewport: { width: 1280, height: 900 }, locale: 'vi-VN' });
  const ppage = await pctx.newPage();
  watch(ppage, 'pm');
  await login(ppage, pmName, NEW_PASS);
  await ppage.goto(`${BASE}/studio/exports`);
  const prow = ppage.getByRole('row').filter({ hasText: sname });
  await prow.getByText('Hoàn tất').waitFor();
  await prow.getByRole('button', { name: 'Tải' }).waitFor();
  await shot(ppage, 'studio-dist-04-pm-exports');
  step('PM: the scheduled file is in "Tệp xuất của tôi"');

  // ---- 4. Phone ---------------------------------------------------------------------------------------------------------------
  const mctx = await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' });
  const mpage = await mctx.newPage();
  watch(mpage, 'mobile');
  await login(mpage, ADMIN, ADMIN_PASS);
  await mpage.goto(`${BASE}/studio/schedules`);
  await mpage.getByText(sname).locator('visible=true').first().waitFor();
  await noOverflow(mpage, 'schedules page');
  await shot(mpage, 'studio-dist-05-mobile-schedules');
  await mpage.goto(`${BASE}/studio/exports`);
  await mpage.getByText(reportName).locator('visible=true').first().waitFor();
  await noOverflow(mpage, 'exports page');
  await shot(mpage, 'studio-dist-06-mobile-exports');
  step('phone: schedules and exports pages fit the screen');

  await browser.close();
  if (problems.length) { console.error(problems.join('\n')); process.exit(1); }
  console.log('Studio schedules E2E passed');
})().catch(e => { console.error(e); console.error(problems.join('\n')); process.exit(1); });
