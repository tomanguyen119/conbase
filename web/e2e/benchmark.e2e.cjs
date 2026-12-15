/*
 * S6 end-to-end flow (Project Benchmark) against a running stack (API + web). No sample data is seeded: the run creates its own project
 * through the API (catalogue project type FITOUT), and every number on screen is computed by the server from posted records.
 *   BASE_URL=http://localhost:5173 TENANT=DEMO ADMIN_USER=admin ADMIN_PASS=... node e2e/benchmark.e2e.cjs
 * Admin, through the UI: opens the project's Benchmark tab → updates the comparison profile (an exclusion without a reason is refused,
 * floor area 2 500 m², region) → recomputes the data set on /benchmark → back on the project: every metric states its sample size and
 * "Không đủ mẫu" where there are not enough comparable projects (cost per m² needs completed projects) → expands a metric to read its
 * definition, formula, source and comparison condition → saves the comparison and reopens it → criteria comparison: a type without a size
 * band is refused (no comparison of dissimilar projects) → definitions catalogue → consent: sharing needs the policy accepted, revoking
 * removes the contributed values. A viewer is refused by the API for recomputing, editing a profile, consent and saving (403), and on a
 * phone sees the project tab without edit controls and without horizontal overflow. Fails on console errors or unexpected 4xx/5xx.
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
const NEW_PASS = 'S6#Bench2026';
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


async function pickOption(select, text) {
  await select.locator('option', { hasText: text }).first().waitFor({ state: 'attached', timeout: 20000 });
  const value = await select.locator('option', { hasText: text }).first().getAttribute('value');
  await select.selectOption(value);
}

(async () => {
  const browser = await chromium.launch();
  // ---- setup through the API (flows covered by earlier E2E) -------------------------------------------------------------------
  const token = await loginApi(ADMIN, ADMIN_PASS);
  const me = await api(token, 'GET', '/api/auth/me');
  const roles = await api(token, 'GET', '/api/admin/roles');
  const companies = me.companies.map(c => c.id);
  const viewer = await user(token, `xems6${run}`, 'Người xem S6 E2E', 'VIEWER', roles, companies);
  const fitout = (await api(token, 'GET', '/api/lookups/PROJECT_TYPE')).find(t => t.code === 'FITOUT');
  assert(fitout, 'catalogue project type FITOUT exists');
  const investor = await api(token, 'POST', '/api/partners', { partnerName: `CĐT S6 E2E ${run}`, partnerType: 'ORGANIZATION', isInvestor: true, isCustomer: true, status: 'ACTIVE', email: `cdts6${run}@example.vn` });
  const dir = await user(token, `gds6${run}`, 'Giám đốc S6 E2E', 'DIRECTOR', roles, companies);
  let project = await api(token, 'POST', '/api/projects', { projectName: `Văn phòng nội thất E2E ${run}`, investorPartnerId: investor.id, projectTypeId: fitout.id, contractValue: 30e9, budgetAmount: 25e9, currencyCode: 'VND', startDate: '2026-12-01', plannedEndDate: '2027-09-30', projectManagerUserId: me.userId });
  await approve(dir, await api(token, 'POST', `/api/projects/${project.id}/submit-activation`));
  project = await api(token, 'GET', `/api/projects/${project.id}`);
  assert(project.status === 'ACTIVE', 'project active (a project still being planned is not benchmarked)');
  step(`setup: project ${project.projectCode} (Hoàn thiện nội thất) activated by the director, viewer user`);

  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, locale: 'vi-VN' });
  const page = await ctx.newPage();
  watch(page, 'admin', ['400', '422']);
  await login(page, ADMIN, ADMIN_PASS);

  // ---- project tab: profile ----------------------------------------------------------------------------------------------------
  await page.goto(`${BASE}/projects/${project.id}?tab=benchmark`);
  await page.getByTestId('bmk-profile').waitFor();
  await page.getByText('Còn thiếu:').waitFor();
  await page.getByRole('button', { name: 'Cập nhật hồ sơ' }).click();
  const dlg = page.getByRole('dialog');
  await dlg.getByLabel('Tổng diện tích sàn (m²)').fill('2500');
  await dlg.getByLabel('Số tầng nổi').fill('6');
  await pickOption(dlg.getByLabel('Vùng'), 'Miền Nam');
  await pickOption(dlg.getByLabel('Phương thức thực hiện'), 'Tổng thầu');
  await dlg.getByLabel('Tỉnh / thành phố').fill('TP. Hồ Chí Minh');
  await dlg.getByRole('checkbox', { name: /Loại dự án khỏi benchmark/ }).check();
  await dlg.getByRole('button', { name: 'Lưu' }).click();
  await dlg.getByText('Nhập lý do loại dự án khỏi benchmark.').waitFor();
  await dlg.getByRole('checkbox', { name: /Loại dự án khỏi benchmark/ }).uncheck();
  await dlg.getByRole('button', { name: 'Lưu' }).click();
  await toastText(page, 'Đã cập nhật hồ sơ so sánh');
  await page.getByTestId('bmk-profile').getByText(/2\.500 m²/).waitFor();
  step('profile: exclusion without a reason refused; floor area, floors, region, delivery method saved');

  // ---- recompute the data set ----------------------------------------------------------------------------------------------------
  await page.goto(`${BASE}/benchmark?tab=data`);
  await page.getByRole('heading', { name: 'Benchmark dự án' }).waitFor();
  await page.getByRole('button', { name: 'Tính lại' }).click();
  await toastText(page, 'Đã tính bộ dữ liệu');
  await page.getByTestId('bmk-datasets').getByText('Đang dùng').first().waitFor();
  await shot(page, 's6-1-datasets-consent', true);
  step('data set recomputed from posted records (MANUAL), marked current');

  // ---- project comparison: sample size + insufficient sample ---------------------------------------------------------------------
  await page.goto(`${BASE}/projects/${project.id}?tab=benchmark`);
  await page.getByTestId('bmk-table').waitFor({ timeout: 20000 });
  await page.getByTestId('bmk-criteria').getByText(/Loại công trình: Hoàn thiện nội thất/).waitFor();
  const costRow = page.getByTestId('bmk-row-COST_PER_M2');
  await costRow.getByText('Không đủ mẫu', { exact: true }).waitFor();
  assert(/cần tối thiểu \d+/.test(await costRow.innerText()), 'the insufficient-sample row says how many projects are needed');
  await costRow.getByRole('button', { name: /Chi phí trên m² sàn/ }).click();
  const detail = page.getByTestId('bmk-detail-COST_PER_M2');
  for (const t of ['Công thức', 'Nguồn dữ liệu', 'Kỳ dữ liệu', 'Điều kiện so sánh', 'Mẫu tối thiểu']) await detail.getByText(t, { exact: true }).waitFor();
  await detail.getByText(/Dự án này không có số liệu hợp lệ: Dự án chưa hoàn thành/).waitFor();
  const rows = await page.locator('[data-testid^="bmk-row-"]').count();
  assert(rows >= 20, `the project is compared on all project metrics (got ${rows})`);
  await shot(page, 's6-2-project-benchmark', true);
  step(`project tab: ${rows} metrics with sample size; cost per m² "Không đủ mẫu" with the reason, definition/formula/source/condition`);

  await page.getByRole('button', { name: 'Lưu báo cáo' }).click();
  await page.getByRole('dialog').getByLabel(/Tên báo cáo/).fill(`So sánh nội thất ${run}`);
  await page.getByRole('dialog').getByRole('button', { name: 'Lưu' }).click();
  await toastText(page, 'Đã lưu báo cáo BM-');
  await page.goto(`${BASE}/benchmark?tab=saved`);
  await page.getByTestId('bmk-saved').getByRole('button', { name: new RegExp(`So sánh nội thất ${run}`) }).click();
  await page.getByRole('dialog').getByTestId('bmk-table').waitFor();
  await page.keyboard.press('Escape');
  step('comparison saved (BM-…) and reopened with the reader\'s rights');

  // ---- criteria comparison ---------------------------------------------------------------------------------------------------------
  await page.goto(`${BASE}/benchmark`);
  await page.getByLabel('Theo tiêu chí').check();
  await pickOption(page.getByLabel(/^Loại công trình/), 'Hoàn thiện nội thất');
  await page.getByRole('button', { name: 'So sánh', exact: true }).click();
  await page.getByText(/Chọn nhóm diện tích hoặc nhóm giá trị/).waitFor();
  await pickOption(page.getByLabel('Nhóm diện tích sàn'), '1.000 – 5.000');
  await page.getByRole('button', { name: 'So sánh', exact: true }).click();
  await page.getByTestId('bmk-table').waitFor();
  assert(await page.getByTestId('bmk-table').getByText('Không đủ mẫu', { exact: true }).count() > 0, 'criteria comparison shows insufficient samples');
  await shot(page, 's6-3-criteria-compare', true);
  // the server refuses a comparison without a size band even when the UI is bypassed
  const raw = await call(token, 'POST', '/api/benchmark/compare', { projectTypeCode: 'FITOUT' });
  assert(raw.status === 422 && raw.json?.error?.code === 'BENCHMARK_NOT_COMPARABLE', `API refuses dissimilar comparison (got ${raw.status} ${raw.json?.error?.code})`);
  step('criteria: a type without size band refused in the UI and by the API (422 BENCHMARK_NOT_COMPARABLE); with a band → table');

  await page.getByRole('tab', { name: 'Định nghĩa chỉ số' }).click();
  for (const g of ['COST', 'SCHEDULE', 'PRODUCTIVITY', 'QUALITY', 'FINANCIAL', 'SUPPLIER']) await page.getByTestId(`bmk-defs-${g}`).waitFor();
  await page.getByText('Giới hạn hiện tại').waitFor();
  await page.getByRole('tab', { name: 'Rủi ro chi phí' }).click();
  await page.getByText(/Đã kiểm tra \d+ dự án/).waitFor();
  await page.getByRole('tab', { name: 'Xếp hạng dự án' }).click();
  await page.getByLabel('Chỉ số').waitFor();
  await page.getByRole('tab', { name: 'Nhà cung cấp' }).click();
  await page.getByText(/Chỉ tính chỉ số khi có ít nhất/).waitFor();
  step('definitions (6 groups + limitations), cost risk, ranking and supplier tabs render');

  // ---- consent --------------------------------------------------------------------------------------------------------------------
  await page.getByRole('tab', { name: 'Dữ liệu & chia sẻ' }).click();
  const consent = page.getByTestId('bmk-consent');
  await consent.waitFor();
  const costConsent = consent.getByTestId('bmk-consent-COST');
  const share = costConsent.getByRole('checkbox');
  if (await share.isChecked()) { // leftover from an earlier run: revoke first
    await share.uncheck(); await consent.getByRole('button', { name: 'Ghi nhận quyết định' }).click(); await toastText(page, 'Đã ghi nhận');
  }
  await share.check();
  await consent.getByRole('button', { name: 'Ghi nhận quyết định' }).click();
  await page.getByRole('alert').filter({ hasText: 'Cần xác nhận đã đọc chính sách' }).first().waitFor();
  await consent.getByRole('checkbox', { name: /đã đọc và đồng ý chính sách/ }).check();
  await consent.getByLabel('Ghi chú').fill('Chia sẻ chi phí ẩn danh (E2E)');
  await consent.getByRole('button', { name: 'Ghi nhận quyết định' }).click();
  await toastText(page, 'Đã ghi nhận quyết định');
  await costConsent.getByText('Đồng ý chia sẻ').waitFor();
  const granted = await api(token, 'GET', '/api/benchmark/consent');
  assert(granted.categories.find(c => c.category === 'COST').decision === 'GRANTED', 'COST consent granted');
  await shot(page, 's6-4-consent-granted', true);
  await share.uncheck();
  await consent.getByText(/Thu hồi sẽ xóa ngay/).waitFor();
  await consent.getByRole('button', { name: 'Ghi nhận quyết định' }).click();
  await toastText(page, 'Đã ghi nhận quyết định');
  await costConsent.getByText(/Đã thu hồi/).waitFor();
  const revoked = await api(token, 'GET', '/api/benchmark/consent');
  const cost = revoked.categories.find(c => c.category === 'COST');
  assert(cost.decision === 'REVOKED' && cost.contributedValues === 0, `revoking removes the contributed values (got ${cost.decision}, ${cost.contributedValues})`);
  step('consent: sharing refused until the policy is accepted; granted, then revoked → 0 contributed values');

  // ---- viewer: API refusals + phone -------------------------------------------------------------------------------------------------
  const v = [
    await call(viewer, 'POST', '/api/benchmark/datasets'),
    await call(viewer, 'PUT', `/api/projects/${project.id}/benchmark-profile`, { grossFloorArea: 1, floorsAbove: null, floorsBelow: null, region: null, province: null, deliveryMethod: null, benchmarkExcluded: false, benchmarkExcludedReason: null }),
    await call(viewer, 'PUT', '/api/benchmark/consent', { decisions: [{ category: 'COST', granted: true }], policyVersion: granted.policyVersion, note: null }),
    await call(viewer, 'POST', '/api/benchmark/comparisons', { title: 'x', criteria: { projectId: project.id } }),
  ].map(r => r.status);
  assert(v.every(s => s === 403), `viewer is refused by the API (got ${v.join(', ')})`);
  const mctx = await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' });
  const mp = await mctx.newPage();
  watch(mp, 'viewer-mobile');
  await login(mp, `xems6${run}`, NEW_PASS);
  await mp.goto(`${BASE}/projects/${project.id}?tab=benchmark`);
  await mp.getByTestId('bmk-profile').waitFor();
  await mp.getByTestId('project-benchmark').getByText(/Không đủ mẫu|chưa|không có quyền/i).first().waitFor();
  assert(await mp.getByRole('button', { name: 'Cập nhật hồ sơ' }).count() === 0, 'no profile edit for the viewer');
  assert(await mp.getByRole('button', { name: 'Lưu báo cáo' }).count() === 0, 'no save for the viewer');
  await noOverflow(mp, 'viewer project benchmark');
  await shot(mp, 's6-m1-viewer-project', true);
  await mp.goto(`${BASE}/benchmark?tab=data`);
  await mp.getByTestId('bmk-consent').waitFor();
  assert(await mp.getByRole('button', { name: 'Tính lại' }).count() === 0, 'no recompute for the viewer');
  await noOverflow(mp, 'viewer benchmark page');
  await shot(mp, 's6-m2-viewer-data', true);
  step(`viewer: API refuses recompute/profile/consent/save (${v.join(', ')}); on a phone sees the tab read-only without overflow`);

  await browser.close();
  if (problems.length) { console.error(problems.join('\n')); process.exit(1); }
  console.log('S6 E2E passed');
})().catch(e => { console.error(e); console.error(problems.join('\n')); process.exit(1); });
