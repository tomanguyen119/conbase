/*
 * S5 end-to-end flow (Project Digital Twin) against a running stack (API with background jobs + web).
 *   BASE_URL=http://localhost:5173 TENANT=DEMO ADMIN_USER=admin ADMIN_PASS=... node e2e/bim.e2e.cjs
 * The IFC files are the real IFC4 STEP fixtures in tests/fixtures/bim (written by make_fixtures.py, 2 storeys, 14 elements); nothing is mocked.
 * Admin (project manager), through the UI: project tab "BIM / Digital Twin" → creates a model → uploads building-v1.ifc (the request only stores
 * the file; the background worker reads it) → the page updates itself → the model renders in the browser (web-ifc + three) → searches "C1",
 * selects it, sees its IFC properties → links it to WBS K1 and to BOQ line A.1 → inspector shows the schedule (verified progress only) and the
 * BOQ value → colours the model by 4D status → saves a viewpoint → uploads building-v2.ifc (C4 removed): the C4 link is kept as "lost", the page
 * warns, the Links tab offers suggestions and nothing is relinked automatically; version compare lists the change → 5D tab reconciles with
 * the ERP total. A site engineer may view (mobile, no overflow) but has no upload/link controls, and the API refuses linking (403).
 * A Revit file is refused (400). Fails on console errors, unexpected 4xx/5xx or mobile overflow.
 */
const { chromium, devices } = require('playwright');
const fs = require('fs');
const path = require('path');

const BASE = process.env.BASE_URL || 'http://localhost:5173';
const TENANT = process.env.TENANT || 'DEMO';
const ADMIN = process.env.ADMIN_USER || 'admin';
const ADMIN_PASS = process.env.ADMIN_PASS || 'Admin@123456';
const OUT = process.env.SHOTS || path.join(__dirname, 'screenshots');
const FIX = path.join(__dirname, '..', '..', 'tests', 'fixtures', 'bim');
const run = Date.now().toString().slice(-6);
const NEW_PASS = 'S5#Twin2026';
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
async function noOverflow(p, where) {
  const overflow = (await p.evaluate(() => document.documentElement.scrollWidth)) - p.viewportSize().width;
  assert(overflow <= 1, `${where}: no horizontal overflow on mobile (got ${overflow}px)`);
}


const iso = d => d.toISOString().slice(0, 10);
const today = new Date();
const addDays = n => iso(new Date(today.getTime() + n * 86_400_000));
async function upload(token, modelId, file, fileName = path.basename(file)) {
  const fd = new FormData();
  fd.append('File', new Blob([fs.readFileSync(file)]), fileName);
  fd.append('ChangeNote', 'E2E');
  const r = await fetch(`${BASE}/api/bim/models/${modelId}/versions`, { method: 'POST', headers: { Authorization: `Bearer ${token}` }, body: fd });
  return { status: r.status, json: await r.json().catch(() => null) };
}
async function waitReady(token, modelId, versionNo) {
  for (let i = 0; i < 90; i++) {
    const d = await api(token, 'GET', `/api/bim/models/${modelId}`);
    const v = d.versions.find(x => x.versionNo === versionNo);
    if (v?.status === 'READY') return d;
    if (v?.status === 'FAILED') throw new Error(`version ${versionNo} failed: ${v.error}`);
    await sleep(2000);
  }
  throw new Error(`version ${versionNo} not processed in time`);
}
async function pickOption(select, text) {
  await select.locator('option', { hasText: text }).first().waitFor({ state: 'attached', timeout: 20000 });
  const value = await select.locator('option', { hasText: text }).first().getAttribute('value');
  await select.selectOption(value);
}
async function modelRendered(page) {
  await page.getByText(/cấu kiện hiển thị/).waitFor({ timeout: 120000 });
}

(async () => {
  const browser = await chromium.launch();
  // ---- setup through the API (flows covered by earlier E2E) -------------------------------------------------------------------
  const token = await loginApi(ADMIN, ADMIN_PASS);
  const me = await api(token, 'GET', '/api/auth/me');
  const roles = await api(token, 'GET', '/api/admin/roles');
  const companies = me.companies.map(c => c.id);
  const dir = await user(token, `gds5${run}`, 'Giám đốc S5 E2E', 'DIRECTOR', roles, companies);
  const investor = await api(token, 'POST', '/api/partners', { partnerName: `CĐT S5 E2E ${run}`, partnerType: 'ORGANIZATION', isInvestor: true, isCustomer: true, status: 'ACTIVE', email: `cdts5${run}@example.vn` });
  let project = await api(token, 'POST', '/api/projects', { projectName: `Digital Twin E2E ${run}`, investorPartnerId: investor.id, contractValue: 20e9, budgetAmount: 15e9, currencyCode: 'VND', startDate: '2026-12-01', plannedEndDate: '2027-12-31', projectManagerUserId: me.userId });
  await approve(dir, await api(token, 'POST', `/api/projects/${project.id}/submit-activation`));
  project = await api(token, 'GET', `/api/projects/${project.id}`);
  assert(project.status === 'ACTIVE', 'project active');
  const wbs = await api(token, 'POST', `/api/projects/${project.id}/wbs`, { wbsCode: 'K1', wbsName: 'Cột tầng 1', weight: 1, plannedStart: addDays(-30), plannedEnd: addDays(30) });
  const k1 = wbs.items.find(i => i.wbsCode === 'K1');
  const m3 = (await api(token, 'GET', '/api/materials/catalog')).uoms.find(u => u.uomCode === 'M3');
  let boq = await api(token, 'POST', '/api/boqs', { boqName: 'BOQ kết cấu', boqType: 'CONTRACT', projectId: project.id, currencyCode: 'VND' });
  boq = await api(token, 'POST', `/api/boqs/${boq.id}/items`, { itemNo: 'A', itemType: 'SECTION', description: 'Phần khung', quantity: 0, unitPrice: 0, sortOrder: 1 });
  boq = await api(token, 'POST', `/api/boqs/${boq.id}/items`, { parentItemId: boq.items[0].id, itemNo: 'A.1', itemType: 'WORK', description: 'Bê tông cột M300', uomId: m3.id, quantity: 4, unitPrice: 2_500_000, sortOrder: 2 });
  await approve(dir, (await api(token, 'POST', `/api/boqs/${boq.id}/submit-review`, { note: null })).reviewInstanceId);
  const eng = await user(token, `kss5${run}`, 'Kỹ sư hiện trường S5', 'SITE_ENGINEER', roles, companies);
  step(`setup: project ${project.projectCode} active, WBS K1 (±30 days), approved BOQ A.1, engineer`);

  // ---- 1. Model + upload (UI); processing happens in the background ------------------------------------------------------------
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, deviceScaleFactor: 1, locale: 'vi-VN' });
  const page = await ctx.newPage();
  watch(page, 'admin');
  await login(page, ADMIN, ADMIN_PASS);
  await page.goto(`${BASE}/projects/${project.id}?tab=bim`);
  await page.getByText('Chưa có mô hình BIM').waitFor();
  await page.getByRole('button', { name: 'Thêm mô hình' }).click();
  const dlg = page.getByRole('dialog');
  await dlg.getByLabel(/^Mã mô hình/).fill(`KT${run}`);
  await dlg.getByLabel(/^Tên mô hình/).fill('Kiến trúc – kết cấu khung');
  await dlg.getByLabel('Bộ môn').selectOption('STRUCTURE');
  await dlg.getByRole('button', { name: 'Tạo mô hình' }).click();
  await page.waitForURL(/\/bim\/models\/\d+/);
  const modelId = Number(page.url().match(/models\/(\d+)/)[1]);
  await page.getByText('Chưa có phiên bản mô hình sẵn sàng').waitFor();
  await page.getByRole('button', { name: 'Tải IFC' }).click();
  await page.getByRole('dialog').getByLabel(/^Tệp IFC/).setInputFiles(path.join(FIX, 'building-v1.ifc'));
  const t0 = Date.now();
  await page.getByRole('dialog').getByRole('button', { name: 'Tải lên' }).click();
  await toastText(page, 'xử lý ở nền');
  const uploadMs = Date.now() - t0;
  await waitReady(token, modelId, 1);
  await modelRendered(page);
  await sleep(500);
  await shot(page, 's5-01-model-viewer');
  step(`model created and IFC uploaded in the UI (request returned in ${uploadMs} ms, parsed by the background worker); the page refreshed itself and the browser renders the model`);

  // ---- 2. Select by search → inspector → link to WBS and BOQ (UI) -------------------------------------------------------------
  await page.getByLabel('Tìm cấu kiện').fill('C1');
  await page.getByRole('list', { name: 'Kết quả tìm kiếm' }).getByRole('button', { name: /Cột C1/ }).click();
  const insp = page.getByTestId('bim-inspector');
  await insp.getByText('Cột C1').first().waitFor();
  await insp.getByText(/GlobalId:/).waitFor();
  await insp.getByText('Chưa gán hạng mục WBS').waitFor();
  const form = page.getByLabel('Gán liên kết');
  await pickOption(form.getByLabel('Đối tượng', { exact: true }), 'K1');
  await form.getByRole('button', { name: 'Liên kết' }).click();
  await toastText(page, 'Đã tạo 1 liên kết');
  await insp.getByText('K1 – Cột tầng 1').first().waitFor();
  await form.getByLabel('Loại đối tượng ERP').selectOption('BOQ_ITEM');
  await pickOption(form.getByLabel('Đối tượng', { exact: true }), 'A.1');
  await form.getByRole('button', { name: 'Liên kết' }).click();
  await toastText(page, 'Đã tạo 1 liên kết');
  await insp.getByText('Giá trị BOQ').waitFor();
  const again = await call(token, 'POST', '/api/bim/elements/mappings', { modelId, globalIds: [(await api(token, 'GET', `/api/bim/models/${modelId}/elements?search=C1`)).items[0].globalId], targetType: 'WBS', targetId: k1.id, note: null });
  assert(again.status < 300 && again.json.data.created === 0 && again.json.data.alreadyMapped === 1, `linking the same element again creates nothing (got ${again.status} ${JSON.stringify(again.json?.data)})`);
  await shot(page, 's5-02-element-linked');
  step('searched "C1", selected it, saw its IFC identity; linked it to WBS K1 and BOQ A.1 in the UI; inspector shows schedule + BOQ value; relinking is idempotent');

  // ---- 3. Progress comes only from verified field data ------------------------------------------------------------------------
  const c4 = (await api(token, 'GET', `/api/bim/models/${modelId}/elements?search=C4`)).items[0];
  await api(token, 'POST', '/api/bim/elements/mappings', { modelId, globalIds: [c4.globalId], targetType: 'WBS', targetId: k1.id, note: 'Cột C4' });
  let fourD = await api(token, 'GET', `/api/projects/${project.id}/bim/progress?modelId=${modelId}`);
  const k1Row = () => fourD.wbs.find(w => w.id === k1.id);
  assert(k1Row().actualPct === 0, `no verified progress yet → 0% (got ${k1Row().actualPct})`);
  const entry = await api(eng, 'POST', `/api/projects/${project.id}/progress`, { wbsItemId: k1.id, progressPercent: 30, note: 'Đổ xong cột C1–C2' });
  await api(eng, 'POST', `/api/progress-entries/${entry.id}/submit`);
  fourD = await api(token, 'GET', `/api/projects/${project.id}/bim/progress?modelId=${modelId}`);
  assert(k1Row().actualPct === 0, `submitted but not verified progress is not shown (got ${k1Row().actualPct})`);
  await api(token, 'POST', `/api/progress-entries/${entry.id}/verify`);
  fourD = await api(token, 'GET', `/api/projects/${project.id}/bim/progress?modelId=${modelId}`);
  assert(k1Row().actualPct === 30, `verified progress 30% (got ${k1Row().actualPct})`);
  await page.getByLabel('Tô màu theo').selectOption('fourd');
  await page.getByRole('list', { name: 'Chú giải tiến độ' }).waitFor();
  await sleep(500);
  await shot(page, 's5-03-4d-colours');
  await page.getByRole('tab', { name: /Tiến độ 4D/ }).click();
  await page.getByText(/^K1/).locator('visible=true').first().waitFor();
  await shot(page, 's5-04-4d-tab', true);
  step('4D: submitted progress is ignored, only the PM-verified 30% counts; model coloured by 4D status');

  // ---- 4. Viewpoint ----------------------------------------------------------------------------------------------------------
  await page.getByRole('tab', { name: /Mô hình 3D/ }).click();
  await page.getByLabel('Tên góc nhìn').fill('Tổng thể khung');
  await page.getByRole('button', { name: 'Lưu góc nhìn' }).click();
  await page.getByRole('region', { name: 'Góc nhìn đã lưu' }).getByText('Tổng thể khung').waitFor();
  step('viewpoint saved');

  // ---- 5. New version: C4 removed → link kept as lost, a person decides -------------------------------------------------------
  await page.getByRole('button', { name: 'Tải IFC' }).click();
  await page.getByRole('dialog').getByLabel(/^Tệp IFC/).setInputFiles(path.join(FIX, 'building-v2.ifc'));
  await page.getByRole('dialog').getByRole('button', { name: 'Tải lên' }).click();
  await toastText(page, 'xử lý ở nền');
  await waitReady(token, modelId, 2);
  await page.getByText(/liên kết ERP bị mất/).waitFor({ timeout: 30000 });
  await page.getByRole('tab', { name: /Liên kết ERP/ }).click();
  await page.getByText(/Cấu kiện cũ: Cột C4/).waitFor();
  const lost = (await api(token, 'GET', `/api/bim/models/${modelId}/orphans`));
  assert(lost.length === 1 && lost[0].mapping.status === 'ORPHANED', 'exactly the C4 link is lost, not deleted');
  const c1Links = (await api(token, 'GET', `/api/projects/${project.id}/bim/mappings?modelId=${modelId}&status=ACTIVE`)).items;
  assert(c1Links.length === 2, `C1 links survived the new version (got ${c1Links.length})`);
  await shot(page, 's5-05-lost-links', true);
  await page.getByRole('tab', { name: /Phiên bản/ }).click();
  await page.getByRole('list', { name: 'Tổng hợp thay đổi' }).waitFor();
  await page.getByText(/1 liên kết ERP trên cấu kiện bị xóa/).waitFor();
  await shot(page, 's5-06-version-compare', true);
  step('v2 uploaded: C4 link kept as "lost" with suggestions (no automatic relink), C1 links carried over, compare shows the removed element and its link');

  // ---- 6. 5D ------------------------------------------------------------------------------------------------------------------
  await page.getByRole('tab', { name: /Chi phí 5D/ }).click();
  await page.getByText('Tổng dự án (ERP)').waitFor();
  const five = await api(token, 'GET', `/api/projects/${project.id}/bim/cost?modelId=${modelId}&groupBy=STOREY`);
  assert(five.allocated.boqValue === 10_000_000 && five.projectTotal.boqValue === 10_000_000, `BOQ A.1 (4 × 2.5M) allocated once (got ${five.allocated.boqValue}/${five.projectTotal.boqValue})`);
  await shot(page, 's5-07-5d', true);
  step('5D: BOQ value 10M allocated to the model once and equal to the ERP total');

  // ---- 7. Security: Revit refused, engineer read-only (UI + API), mobile --------------------------------------------------------
  const rvt = await upload(token, modelId, path.join(FIX, 'building-v1.ifc'), 'model.rvt');
  assert(rvt.status === 400, `a Revit file is refused (got ${rvt.status})`);
  const engMap = await call(eng, 'POST', '/api/bim/elements/mappings', { modelId, globalIds: [c4.globalId], targetType: 'WBS', targetId: k1.id, note: null });
  assert(engMap.status === 403, `the engineer cannot link through the API (got ${engMap.status})`);
  const engUp = await upload(eng, modelId, path.join(FIX, 'building-v1.ifc'));
  assert(engUp.status === 403, `the engineer cannot upload through the API (got ${engUp.status})`);
  const mctx = await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' });
  const mp = await mctx.newPage();
  watch(mp, 'engineer-mobile');
  await login(mp, `kss5${run}`, NEW_PASS);
  await mp.goto(`${BASE}/bim/models/${modelId}`);
  await modelRendered(mp);
  assert(await mp.getByRole('button', { name: 'Tải IFC' }).count() === 0, 'no upload button for the engineer');
  await mp.getByLabel('Tìm cấu kiện').fill('C1');
  await mp.getByRole('list', { name: 'Kết quả tìm kiếm' }).getByRole('button', { name: /Cột C1/ }).click();
  await mp.getByTestId('bim-inspector').getByText('K1 – Cột tầng 1').first().waitFor();
  assert(await mp.getByLabel('Gán liên kết').count() === 0, 'no link form for the engineer');
  await noOverflow(mp, 'engineer BIM viewer');
  await mp.getByTestId('bim-canvas').scrollIntoViewIfNeeded();
  await shot(mp, 's5-m1-engineer-viewer');
  await shot(mp, 's5-m2-engineer-full', true);
  step('Revit refused (400); engineer: API refuses link/upload (403), on a phone sees the model and C1 with its WBS link, no edit controls, no overflow');

  await browser.close();
  if (problems.length) { console.error(problems.join('\n')); process.exit(1); }
  console.log('S5 E2E passed');
})().catch(e => { console.error(e); console.error(problems.join('\n')); process.exit(1); });
