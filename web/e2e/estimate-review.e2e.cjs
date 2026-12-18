/*
 * Phê duyệt phiên bản dự toán qua quy trình, khóa và dấu vân tay nội dung, so sánh đầy đủ, kiểm tra QS chỉ đọc (docs/19, giai đoạn 7).
 * Real stack, no mocks. All data created here is test data marked "E2E" – not real norms, prices or legal rates.
 *   BASE_URL=http://localhost:5173 TENANT=DEMO ADMIN_USER=admin ADMIN_PASS=... node e2e/estimate-review.e2e.cjs
 */
const { chromium } = require('playwright');
const fs = require('fs');
const path = require('path');

const BASE = process.env.BASE_URL || 'http://localhost:5173';
const TENANT = process.env.TENANT || 'DEMO';
const ADMIN = process.env.ADMIN_USER || 'admin';
const ADMIN_PASS = process.env.ADMIN_PASS || 'Admin@123456';
const NEW_PASS = 'DuyetDT#E2E12345';
const OUT = process.env.SHOTS || path.join(__dirname, 'screenshots');
fs.mkdirSync(OUT, { recursive: true });

const problems = [];
function watch(page, tag) {
  page.on('console', m => { if (m.type() === 'error' && !/status of (40[0-4]|409|422)/.test(m.text())) problems.push(`[${tag}] console: ${m.text()}`); });
  page.on('pageerror', e => problems.push(`[${tag}] pageerror: ${e.message}`));
  page.on('response', r => { if (r.status() >= 500) problems.push(`[${tag}] ${r.status()} ${r.url()}`); });
}
const step = s => console.log(`✔ ${s}`);
const assert = (c, m) => { if (!c) throw new Error(m); };
async function call(token, method, url, body) {
  const r = await fetch(BASE + url, { method, headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${token}` }, body: body ? JSON.stringify(body) : undefined });
  return { status: r.status, body: await r.json().catch(() => null) };
}
async function api(token, method, url, body) {
  const r = await call(token, method, url, body);
  if (r.status >= 300) throw new Error(`${method} ${url} → ${r.status} ${JSON.stringify(r.body)}`);
  return r.body?.data ?? null;
}
const loginApi = async (user, pass) => (await api('', 'POST', '/api/auth/login', { tenantCode: TENANT, userName: user, password: pass })).accessToken;
async function login(page) {
  await page.goto(`${BASE}/login`);
  await page.getByLabel('Mã doanh nghiệp').fill(TENANT);
  await page.getByLabel('Tên đăng nhập').fill(ADMIN);
  await page.getByLabel(/^Mật khẩu\*?$/).fill(ADMIN_PASS);
  await page.getByRole('button', { name: 'Đăng nhập' }).click();
  await page.getByRole('heading', { name: 'Bảng điều khiển' }).first().waitFor({ timeout: 20000 });
}
const noOverflow = async (page, what) => {
  const w = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
  assert(w <= 1, `${what}: page scrolls sideways by ${w}px`);
};

(async () => {
  const token = await loginApi(ADMIN, ADMIN_PASS);
  const s = Date.now().toString().slice(-6);
  const me = await api(token, 'GET', '/api/auth/me');
  const roles = await api(token, 'GET', '/api/admin/roles');
  const projects = await api(token, 'GET', '/api/projects?pageSize=50');
  const project = projects.items.find(p => p.status === 'ACTIVE') ?? projects.items[0];
  const uom = (await api(token, 'GET', '/api/materials/catalog')).uoms.find(u => u.uomCode.toUpperCase() === 'M3');
  const line = (key, no, type, desc, qty, price, sort, parentKey = null) => ({ id: null, key, parentItemId: null, parentKey, itemNo: no, itemType: type, description: desc,
    specification: null, uomId: type === 'WORK' ? uom.id : null, quantity: qty, unitPrice: price, materialId: null, costCodeId: null, sortOrder: sort, wbsItemId: null, workCode: null, note: null });

  // a director (approver) – the admin prepares and submits, so cannot approve
  const dirName = `e2e_dir_dt_${s}`;
  const d = await api(token, 'POST', '/api/admin/users', { userName: dirName, fullName: 'Giám đốc duyệt dự toán E2E', email: `${dirName}@example.vn`, phone: null,
    password: 'Temp#Pass12345', userType: 'INTERNAL', partnerId: null, departmentId: null, hrOnlineEmployeeRef: null, companyIds: me.companies.map(c => c.id) });
  await api(token, 'POST', `/api/admin/users/${d.id}/roles`, { roleId: roles.find(r => r.roleCode === 'DIRECTOR').id, scopeType: 'TENANT', companyId: null, branchId: null,
    departmentId: null, projectId: null, validFrom: null, validTo: null });
  const dt0 = await loginApi(dirName, 'Temp#Pass12345');
  await api(dt0, 'POST', '/api/auth/change-password', { currentPassword: 'Temp#Pass12345', newPassword: NEW_PASS });
  const dirToken = await loginApi(dirName, NEW_PASS);

  const file = await api(token, 'POST', '/api/estimate-files', { fileName: `E2E dự toán duyệt ${s}`, fileType: 'CONTRACT', projectId: project.id, tenderPackageId: null, currencyCode: 'VND' });
  const boqId = file.versions[0].boqId;
  const sh = await api(token, 'GET', `/api/boqs/${boqId}/sheet`);
  await api(token, 'POST', `/api/boqs/${boqId}/items/batch`, { baseRevision: sh.contentRevision, deletes: [], upserts: [
    line('s1', '1', 'SECTION', 'Phần móng E2E', 0, 0, 1), line('w1', '1.1', 'WORK', 'Bê tông móng E2E', 10, 1_000_000, 2, 's1'),
    line('w2', '1.2', 'WORK', 'Đào đất E2E', 30, 100_000, 3, 's1')] });
  const direct = await call(dirToken, 'POST', `/api/boqs/${boqId}/approve`);
  assert(direct.status === 422 && direct.body.error.code === 'USE_REVIEW', `direct approval refused (${direct.status})`);
  step(`API: hồ sơ ${file.fileNo} (13.000.000); duyệt trực tiếp bị từ chối USE_REVIEW`);

  const browser = await chromium.launch();
  const ctx = await browser.newContext({ viewport: { width: 1366, height: 900 }, locale: 'vi-VN' });
  const page = await ctx.newPage();
  watch(page, 'desktop');
  try {
    await login(page);

    // ---- submit for review from the BOQ page ------------------------------------------------------------------------------------
    await page.goto(`${BASE}/boqs/${boqId}`);
    const card = page.getByTestId('estimate-review');
    await card.waitFor();
    assert(await page.getByRole('button', { name: 'Duyệt BOQ' }).count() === 0, 'no direct approve button on a dossier version');
    await card.getByRole('button', { name: 'Trình duyệt' }).click();
    const dlg = page.getByRole('dialog', { name: 'Trình duyệt phiên bản dự toán' });
    await dlg.getByLabel(/Ghi chú cho người duyệt/).fill('Trình duyệt E2E');
    await dlg.getByRole('button', { name: 'Trình duyệt' }).click();
    await card.getByText('Chờ duyệt').first().waitFor();
    await card.getByText(/Trình bởi/).waitFor();
    await page.screenshot({ path: path.join(OUT, 'review-01-pending.png'), fullPage: true });
    step('trình duyệt: phiên bản "Chờ duyệt", không còn nút duyệt trực tiếp');

    // the sheet is read only while pending
    await page.goto(`${BASE}/boqs/${boqId}/sheet`);
    await page.getByText(/chờ duyệt – chỉ xem/i).waitFor();
    assert(await page.getByRole('button', { name: 'Lưu' }).count() === 0, 'no save while pending');
    step('bảng dự toán chỉ xem khi chờ duyệt');

    // ---- the director approves through the workflow -----------------------------------------------------------------------------
    const rv = await api(token, 'GET', `/api/boqs/${boqId}/review`);
    const tasks = await api(dirToken, 'GET', '/api/workflow/tasks?pageSize=200');
    const t = tasks.items.find(x => x.instanceId === rv.reviewInstanceId);
    assert(t, 'director has the approval task');
    await api(dirToken, 'POST', `/api/workflow/tasks/${t.taskId}/act`, { action: 'APPROVE', comment: 'Đồng ý (E2E)' });
    await page.goto(`${BASE}/boqs/${boqId}`);
    await card.getByText(/khớp với lúc duyệt/).waitFor();
    await card.getByText(/Giám đốc duyệt dự toán E2E/).first().waitFor();
    await card.getByText(/Dấu vân tay:/).waitFor();
    await page.screenshot({ path: path.join(OUT, 'review-02-approved.png'), fullPage: true });
    step('giám đốc duyệt qua quy trình: Đã duyệt, khóa, nội dung khớp dấu vân tay');

    // ---- new version, price change, full comparison -----------------------------------------------------------------------------
    const v2 = await api(token, 'POST', `/api/boqs/${boqId}/versions`, { revisionNote: 'E2E điều chỉnh' });
    const s2 = await api(token, 'GET', `/api/boqs/${v2.id}/sheet`);
    const dig = s2.rows.find(r => r.itemNo === '1.2');
    await api(token, 'POST', `/api/boqs/${v2.id}/items/batch`, { baseRevision: s2.contentRevision, deletes: [], upserts: [{ ...dig, key: null, parentKey: null, unitPrice: 120_000 }] });
    await page.goto(`${BASE}/boqs/${boqId}/compare/${v2.id}`);
    await page.getByTestId('compare-sections').getByText('Phần móng E2E').waitFor();
    await page.getByTestId('compare-elements').getByRole('cell', { name: 'Không phân tích' }).waitFor();
    await page.getByLabel('Lọc theo nội dung thay đổi').selectOption('PRICE');
    await page.getByText('Đào đất E2E').first().waitFor();
    assert(await page.getByText('Bê tông móng E2E').count() === 0, 'price filter hides unchanged lines');
    await page.screenshot({ path: path.join(OUT, 'review-03-compare.png'), fullPage: true });
    step('so sánh: theo hạng mục, theo yếu tố chi phí, lọc theo nội dung thay đổi');

    // ---- QS review (read only) --------------------------------------------------------------------------------------------------
    await page.goto(`${BASE}/boqs/${v2.id}/sheet`);
    await page.getByRole('button', { name: 'Kiểm tra QS' }).click();
    const qs = page.getByTestId('qs-review');
    await qs.getByText(/chỉ đọc/).first().waitFor();
    await qs.getByText(/dòng phân tích đơn giá/).waitFor();
    await page.screenshot({ path: path.join(OUT, 'review-04-qs.png'), fullPage: true });
    await page.getByRole('button', { name: 'Đóng' }).last().click();
    const after = await api(token, 'GET', `/api/boqs/${v2.id}/sheet`);
    assert(after.contentRevision === s2.contentRevision + 1, 'QS review changed nothing');
    step('kiểm tra QS: chỉ đọc, không thay đổi dự toán');

    // ---- mobile -----------------------------------------------------------------------------------------------------------------
    const m = await browser.newContext({ viewport: { width: 390, height: 844 }, locale: 'vi-VN', isMobile: true, hasTouch: true });
    const mp = await m.newPage();
    watch(mp, 'mobile');
    await mp.goto(`${BASE}/login`);
    await mp.getByLabel('Mã doanh nghiệp').fill(TENANT);
    await mp.getByLabel('Tên đăng nhập').fill(ADMIN);
    await mp.getByLabel(/^Mật khẩu\*?$/).fill(ADMIN_PASS);
    await mp.getByRole('button', { name: 'Đăng nhập' }).click();
    await mp.getByRole('heading', { name: 'Bảng điều khiển' }).first().waitFor({ timeout: 20000 });
    await mp.goto(`${BASE}/boqs/${boqId}`);
    await mp.getByTestId('estimate-review').waitFor();
    await noOverflow(mp, 'BOQ page with review card (mobile)');
    await mp.screenshot({ path: path.join(OUT, 'review-05-mobile.png'), fullPage: true });
    await m.close();
    step('mobile: thẻ phê duyệt không tràn ngang');

    assert(problems.length === 0, `browser problems:\n${problems.join('\n')}`);
    console.log('\nE2E estimate review: OK');
  } catch (e) {
    await page.screenshot({ path: path.join(OUT, 'review-FAIL.png'), fullPage: true }).catch(() => {});
    console.error(e);
    if (problems.length) console.error(problems.join('\n'));
    process.exitCode = 1;
  } finally {
    await browser.close();
  }
})();
