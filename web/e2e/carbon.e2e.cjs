/*
 * S7 end-to-end flow (Sustainability & Carbon) against a running stack (API + web). No emission factor is pre-installed and no sample data is
 * seeded: the run creates its own project, users, evidence document, factor and activity record; every emission figure is computed by the server.
 *   BASE_URL=http://localhost:5173 TENANT=DEMO ADMIN_USER=admin ADMIN_PASS=... node e2e/carbon.e2e.cjs
 * Admin, through the UI: on the project's Carbon tab enters metered electricity (refused without an evidence document, then saved with one)
 * → the record has no factor: "Chưa tính" / "Thiếu hệ số", listed under missing factors, never 0 → on /sustainability adds the factor with
 * source, year, version, boundary and method → the record is recalculated (1 200 kWh × 0,6 = 720 kg CO2e) with the calculation history →
 * verifies the record → cannot verify their own factor (ESG_SELF_VERIFY); an ESG officer verifies both with the evidence → draft report
 * states it is not audited. A viewer is refused by the API for every write (403), and on a phone sees the tab read-only without overflow.
 * Fails on console errors or unexpected 4xx/5xx.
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
const NEW_PASS = 'S7#Carbon2026';
const SUB = `LUOI_E2E_${run}`;
const FACTOR = `EF-E2E-${run}`;
fs.mkdirSync(OUT, { recursive: true });

const problems = [];
function watch(page, tag, allow = []) {
  page.on('console', m => {
    if (m.type() !== 'error' || allow.some(a => m.text().includes(a))) return;
    if (/status of 4\d\d/.test(m.text())) return;
    problems.push(`[${tag}] console: ${m.text()}`);
  });
  page.on('response', r => {
    if (r.status() >= 400 && r.status() < 500 && r.url().includes('/api/') && !allow.some(a => String(r.status()) === a))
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
async function uploadPdf(token, title, projectId) {
  const fd = new FormData();
  fd.append('File', new Blob([Buffer.from('%PDF-1.4\n1 0 obj<<>>endobj\ntrailer<<>>\n%%EOF\n')], { type: 'application/pdf' }), `${title}.pdf`);
  fd.append('Title', title);
  fd.append('Category', 'OTHER');
  if (projectId) fd.append('ProjectId', String(projectId));
  const r = await fetch(`${BASE}/api/documents`, { method: 'POST', headers: { Authorization: `Bearer ${token}` }, body: fd });
  const j = await r.json().catch(() => null);
  if (!r.ok) throw new Error(`upload ${title} → ${r.status} ${JSON.stringify(j?.error)}`);
  return j.data;
}
async function pick(scope, label, text, option) {
  await scope.getByLabel(label).fill(text);
  await scope.page().getByRole('option', { name: option ?? new RegExp(text) }).first().click();
}
async function pickOption(select, text) {
  await select.locator('option', { hasText: text }).first().waitFor({ state: 'attached', timeout: 20000 });
  const value = await select.locator('option', { hasText: text }).first().getAttribute('value');
  await select.selectOption(value);
}
async function noOverflow(p, where) {
  const overflow = (await p.evaluate(() => document.documentElement.scrollWidth)) - p.viewportSize().width;
  assert(overflow <= 1, `${where}: no horizontal overflow on mobile (got ${overflow}px)`);
}

(async () => {
  const browser = await chromium.launch();
  // ---- setup through the API (flows covered by earlier E2E) -------------------------------------------------------------------
  const token = await loginApi(ADMIN, ADMIN_PASS);
  const me = await api(token, 'GET', '/api/auth/me');
  const roles = await api(token, 'GET', '/api/admin/roles');
  const companies = me.companies.map(c => c.id);
  assert(roles.some(r => r.roleCode === 'ESG_OFFICER'), 'role ESG_OFFICER is provisioned');
  const viewer = await user(token, `xems7${run}`, 'Người xem S7 E2E', 'VIEWER', roles, companies);
  const officer = await user(token, `esgs7${run}`, 'Phụ trách ESG S7 E2E', 'ESG_OFFICER', roles, companies);
  const dir = await user(token, `gds7${run}`, 'Giám đốc S7 E2E', 'DIRECTOR', roles, companies);
  const investor = await api(token, 'POST', '/api/partners', { partnerName: `CĐT S7 E2E ${run}`, partnerType: 'ORGANIZATION', isInvestor: true, isCustomer: true, status: 'ACTIVE', email: `cdts7${run}@example.vn` });
  let project = await api(token, 'POST', '/api/projects', { projectName: `Nhà xưởng carbon E2E ${run}`, investorPartnerId: investor.id, contractValue: 40e9, budgetAmount: 32e9, currencyCode: 'VND', startDate: '2026-11-01', plannedEndDate: '2027-10-31', projectManagerUserId: me.userId });
  await approve(dir, await api(token, 'POST', `/api/projects/${project.id}/submit-activation`));
  project = await api(token, 'GET', `/api/projects/${project.id}`);
  assert(project.status === 'ACTIVE', 'project active');
  const bill = await uploadPdf(token, `Hoa don dien E2E ${run}`, project.id);
  const publication = await uploadPdf(officer, `Cong bo he so E2E ${run}`, null);
  step(`setup: project ${project.projectCode}, electricity bill ${bill.documentNo}, factor publication ${publication.documentNo}, viewer + ESG officer`);

  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, locale: 'vi-VN' });
  const page = await ctx.newPage();
  watch(page, 'admin', ['422']);
  await login(page, ADMIN, ADMIN_PASS);

  // ---- activity without a factor: not calculated, never zero -----------------------------------------------------------------------
  await page.goto(`${BASE}/projects/${project.id}?tab=carbon`);
  await page.getByTestId('project-carbon').waitFor();
  await page.getByRole('button', { name: 'Nhập dữ liệu' }).click();
  const dlg = page.getByRole('dialog');
  await pickOption(dlg.getByLabel(/^Loại hoạt động/), 'Điện');
  await dlg.getByLabel(/^Loại chi tiết/).fill(SUB);
  await dlg.getByLabel(/^Khối lượng/).fill('1200');
  await pickOption(dlg.getByLabel(/^Mức tin cậy/), 'Đo đếm');
  await dlg.getByRole('button', { name: 'Lưu' }).click();
  await dlg.getByText('Dữ liệu đo đếm / theo hóa đơn cần chứng từ.').waitFor();
  await pick(dlg, /^Chứng từ/, `Hoa don dien E2E ${run}`);
  await dlg.getByRole('button', { name: 'Lưu' }).click();
  await toastText(page, 'chưa tính: thiếu hệ số');
  const rec = (await api(token, 'GET', `/api/projects/${project.id}/carbon-activities`)).items[0];
  assert(rec && rec.calcStatus === 'MISSING_FACTOR' && rec.emissionKg === null, `record without factor is not calculated (got ${rec?.calcStatus}, ${rec?.emissionKg})`);
  const row = page.getByTestId(`esg-activity-${rec.recordNo}`);
  await row.getByText('Chưa tính').waitFor();
  await row.getByText('Thiếu hệ số').waitFor();
  await page.getByTestId('esg-missing-factors').getByText(SUB).waitFor();
  assert((await page.getByTestId('esg-completeness').innerText()).includes('0'), 'completeness shows nothing calculated yet');
  await shot(page, 's7-1-missing-factor', true);
  step(`metered electricity refused without evidence, saved with ${bill.documentNo}: ${rec.recordNo} "Chưa tính" / "Thiếu hệ số", listed under missing factors (null, not 0)`);

  // ---- factor with source → automatic recalculation ---------------------------------------------------------------------------------
  await page.goto(`${BASE}/sustainability?tab=factors`);
  await page.getByRole('heading', { name: 'Phát triển bền vững' }).waitFor();
  await page.getByRole('button', { name: 'Thêm hệ số' }).click();
  const fd = page.getByRole('dialog');
  await fd.getByLabel(/^Mã hệ số/).fill(FACTOR);
  await fd.getByLabel(/^Tên/).fill(`Điện lưới E2E ${run}`);
  await fd.getByLabel(/^Loại chi tiết/).fill(SUB);
  await fd.getByRole('button', { name: 'Lưu hệ số' }).click();
  await fd.getByText('Cần nguồn hệ số (văn bản / cơ sở dữ liệu công bố).').waitFor();
  await fd.getByLabel(/^Giá trị/).fill('0,6');
  await fd.getByLabel(/^Nguồn hệ số/).fill(`Tài liệu công bố kiểm thử ${publication.documentNo}`);
  await fd.getByLabel(/^Năm áp dụng/).fill('2026');
  await fd.getByLabel(/^Phiên bản/).fill('E2E');
  await fd.getByLabel(/^Hiệu lực từ/).fill('2026-01-01');
  await fd.getByLabel(/^Phương pháp tính/).fill('kWh tiêu thụ × hệ số lưới điện trung bình');
  await fd.getByRole('button', { name: 'Lưu hệ số' }).click();
  await toastText(page, `Đã thêm hệ số ${FACTOR}; 1 bản ghi được tính lại`);
  const frow = page.getByTestId(`esg-factor-${FACTOR}`);
  await frow.getByText('Chưa xác minh').waitFor();
  step(`factor ${FACTOR} refused without a source, saved with source/year/version/method; unverified; 1 record recalculated`);

  // own factor cannot be verified by its creator
  await frow.getByRole('button', { name: FACTOR }).click();
  const fdet = page.getByRole('dialog');
  await fdet.getByTestId('esg-own-factor').waitFor();
  assert(await fdet.getByRole('button', { name: 'Xác minh' }).count() === 0, 'no verify button for the factor\'s creator');
  await page.keyboard.press('Escape');
  const factor = (await api(token, 'GET', '/api/esg/emission-factors')).find(f => f.factorCode === FACTOR);
  const self = await call(token, 'POST', `/api/esg/emission-factors/${factor.id}/verify`, { documentId: publication.id, note: null });
  assert(self.status === 422 && self.json?.error?.code === 'ESG_SELF_VERIFY', `creator cannot verify own factor (got ${self.status} ${self.json?.error?.code})`);
  const noDoc = await call(officer, 'POST', `/api/esg/emission-factors/${factor.id}/verify`, { documentId: null, note: null });
  assert(noDoc.status === 400 || noDoc.status === 422, `verification needs a document (got ${noDoc.status})`);
  await api(officer, 'POST', `/api/esg/emission-factors/${factor.id}/verify`, { documentId: publication.id, note: 'Đã đối chiếu (E2E)' });
  await page.reload();
  await page.getByTestId(`esg-factor-${FACTOR}`).getByText('Đã xác minh').waitFor();
  await shot(page, 's7-2-factors', true);
  step(`factor verification: creator refused (422 ESG_SELF_VERIFY), without document refused (${noDoc.status}), ESG officer verified with ${publication.documentNo}`);

  // ---- recalculated record + verification -------------------------------------------------------------------------------------------
  await page.goto(`${BASE}/projects/${project.id}?tab=carbon`);
  const row2 = page.getByTestId(`esg-activity-${rec.recordNo}`);
  await row2.getByText('720 kg CO2e').waitFor();
  await row2.getByText('Đã tính').waitFor();
  await page.getByTestId('esg-total').getByText('720 kg CO2e').waitFor();
  assert(await page.getByTestId('esg-missing-factors').count() === 0, 'no missing factors left');
  await row2.getByRole('button', { name: rec.recordNo }).click();
  const adet = page.getByRole('dialog');
  await adet.getByTestId('esg-history').waitFor();
  const hist = await adet.getByTestId('esg-history').innerText();
  assert(/1\.200 KWH × 0,6 kg CO2e\/KWH/.test(hist) && hist.includes('720 kg CO2e'), `history shows activity × factor = result (got ${hist})`);
  await adet.getByText(new RegExp(`Tài liệu công bố kiểm thử ${publication.documentNo}`)).waitFor();
  await adet.getByTestId('esg-own-record').waitFor();
  assert(await adet.getByRole('button', { name: 'Xác minh' }).count() === 0, 'no verify button for the record\'s creator');
  const selfRec = await call(token, 'POST', `/api/carbon-activities/${rec.id}/verify`, { note: null });
  assert(selfRec.status === 422 && selfRec.json?.error?.code === 'ESG_SELF_VERIFY', `creator cannot verify own record through the API (got ${selfRec.status})`);
  await page.keyboard.press('Escape');
  await api(officer, 'POST', `/api/carbon-activities/${rec.id}/verify`, { note: 'Đối chiếu hóa đơn điện (E2E)' });
  await page.reload();
  await page.getByTestId(`esg-activity-${rec.recordNo}`).getByText('Đã xác minh').waitFor();
  await page.getByTestId(`esg-activity-${rec.recordNo}`).getByRole('button', { name: rec.recordNo }).click();
  await page.getByRole('dialog').getByText(/Phụ trách ESG S7 E2E/).waitFor();
  assert(await page.getByRole('dialog').getByRole('button', { name: 'Sửa' }).count() === 0, 'a verified record is no longer editable');
  await shot(page, 's7-3-recalculated-verified', true);
  await page.keyboard.press('Escape');
  const after = await api(token, 'GET', `/api/carbon-activities/${rec.id}`);
  assert(after.activity.emissionKg === 720 && after.activity.verificationStatus === 'VERIFIED', `record 1 200 kWh × 0,6 = 720 kg, verified (got ${after.activity.emissionKg}, ${after.activity.verificationStatus})`);
  const edit = await call(token, 'PUT', `/api/carbon-activities/${rec.id}`, { activityType: 'ELECTRICITY', activityDate: rec.activityDate, quantity: 1, unit: 'KWH', subType: SUB, dataQuality: 'ESTIMATED' });
  assert(edit.status === 422 || edit.status === 409, `a verified record cannot be edited through the API (got ${edit.status})`);
  step(`record recalculated to 720 kg CO2e with factor source in its history; its creator cannot verify it, the ESG officer does; edits refused afterwards (${edit.status})`);

  // ---- company dashboard + draft report ----------------------------------------------------------------------------------------------
  await page.goto(`${BASE}/sustainability`);
  await page.getByTestId('esg-dashboard').waitFor();
  await page.getByTestId('esg-assumptions').waitFor();
  await page.getByRole('tab', { name: 'Báo cáo ESG nháp' }).click();
  await page.getByRole('button', { name: 'Tạo báo cáo nháp' }).click();
  const rd = page.getByRole('dialog');
  await rd.getByLabel(/^Tiêu đề/).fill(`Báo cáo carbon E2E ${run}`);
  await pick(rd, /^Dự án/, project.projectCode);
  await rd.getByLabel(/^Từ ngày/).fill('2026-01-01');
  await rd.getByLabel(/^Đến ngày/).fill('2026-12-31');
  await rd.getByRole('button', { name: 'Tạo' }).click();
  await page.getByTestId('esg-report').waitFor({ timeout: 20000 });
  await page.getByTestId('esg-report').getByText(/BẢN NHÁP/).first().waitFor();
  await shot(page, 's7-4-draft-report', true);
  await page.keyboard.press('Escape');
  step('company dashboard with assumptions; draft report created and labelled "BẢN NHÁP – chưa được kiểm toán"');

  // ---- viewer: API refusals + phone -------------------------------------------------------------------------------------------------
  const v = [
    await call(viewer, 'POST', `/api/projects/${project.id}/carbon-activities`, { activityType: 'ELECTRICITY', activityDate: '2026-12-01', quantity: 1, unit: 'KWH', subType: SUB, dataQuality: 'ESTIMATED' }),
    await call(viewer, 'POST', `/api/projects/${project.id}/carbon-sync`),
    await call(viewer, 'POST', '/api/esg/emission-factors', { factorCode: `X${run}`, name: 'x', activityType: 'ELECTRICITY', subType: 'X', unit: 'KWH', value: 1, gasBasis: 'CO2E', source: 'x', sourceYear: 2026, versionLabel: 'x', method: 'x', boundary: 'OTHER', validFrom: '2026-01-01' }),
    await call(viewer, 'POST', `/api/carbon-activities/${rec.id}/verify`, { note: null }),
    await call(viewer, 'POST', '/api/esg/reports', { title: 'x', projectId: project.id, periodFrom: '2026-01-01', periodTo: '2026-12-31' }),
  ].map(r => r.status);
  assert(v.every(s => s === 403), `viewer is refused by the API (got ${v.join(', ')})`);
  const mctx = await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' });
  const mp = await mctx.newPage();
  watch(mp, 'viewer-mobile');
  await login(mp, `xems7${run}`, NEW_PASS);
  await mp.goto(`${BASE}/projects/${project.id}?tab=carbon`);
  await mp.getByTestId(`esg-activity-${rec.recordNo}`).waitFor();
  assert(await mp.getByRole('button', { name: /Đồng bộ chứng từ/ }).count() === 0, 'no sync for the viewer');
  assert(await mp.getByRole('button', { name: 'Nhập dữ liệu' }).count() === 0, 'no data entry for the viewer');
  await noOverflow(mp, 'viewer project carbon');
  await shot(mp, 's7-m1-viewer-project', true);
  await mp.goto(`${BASE}/sustainability?tab=factors`);
  await mp.getByTestId(`esg-factor-${FACTOR}`).waitFor();
  assert(await mp.getByRole('button', { name: 'Thêm hệ số' }).count() === 0, 'no factor entry for the viewer');
  await noOverflow(mp, 'viewer factors');
  await shot(mp, 's7-m2-viewer-factors', true);
  step(`viewer: API refuses activity/sync/factor/verify/report (${v.join(', ')}); on a phone sees data read-only without overflow`);

  await browser.close();
  if (problems.length) { console.error(problems.join('\n')); process.exit(1); }
  console.log('S7 E2E passed');
})().catch(e => { console.error(e); console.error(problems.join('\n')); process.exit(1); });
