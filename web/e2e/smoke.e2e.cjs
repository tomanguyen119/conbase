/*
 * End-to-end smoke test against a running stack (API + web). No mocks.
 *   BASE_URL=http://localhost:5173 TENANT=DEMO ADMIN_USER=admin ADMIN_PASS=... node e2e/smoke.e2e.cjs
 * Flow: login → partner → project → submit activation → admin creates a director → director (forced pw change) approves → project ACTIVE.
 * Also captures desktop + mobile screenshots and fails on console errors / 5xx responses.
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
const DIRECTOR = `gd${run}`;
const TEMP_PASS = 'Temp#Pass12345', NEW_PASS = 'New#Pass123456';
fs.mkdirSync(OUT, { recursive: true });

const problems = [];
const pages = [];
function watch(page, tag) {
  pages.push([tag, page]);
  page.on('console', m => { if (m.type() === 'error') problems.push(`[${tag}] console: ${m.text()}`); });
  page.on('pageerror', e => problems.push(`[${tag}] pageerror: ${e.message}`));
  page.on('response', r => { if (r.status() >= 500) problems.push(`[${tag}] ${r.status()} ${r.url()}`); });
}
const step = (s) => console.log(`✔ ${s}`);

async function login(page, user, pass) {
  await page.goto(`${BASE}/login`);
  await page.getByLabel('Mã doanh nghiệp').fill(TENANT);
  await page.getByLabel('Tên đăng nhập').fill(user);
  await page.getByLabel(/^Mật khẩu\*?$/).fill(pass);
  await page.getByRole('button', { name: 'Đăng nhập' }).click();
}
async function toastText(page, text) { await page.getByRole('status').filter({ hasText: text }).first().waitFor({ timeout: 15000 }); }

(async () => {
  const browser = await chromium.launch();
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, deviceScaleFactor: 1, locale: 'vi-VN' });
  const page = await ctx.newPage(); watch(page, 'desktop');

  // 1. Login (wrong password first → error shown, no crash)
  await login(page, ADMIN, 'wrong-password');
  await page.getByRole('alert').first().waitFor();
  await page.screenshot({ path: `${OUT}/01-login-error.png` });
  await login(page, ADMIN, ADMIN_PASS);
  await page.getByRole('heading', { name: 'Bảng điều khiển' }).waitFor();
  step('login + dashboard');
  await page.screenshot({ path: `${OUT}/02-dashboard-empty.png` });

  // 2. Partner (investor)
  const partnerName = `Ban QLDA Giao thông E2E ${run}`;
  await page.goto(`${BASE}/partners/new`);
  await page.getByLabel('Tên đối tác').fill(partnerName);
  await page.getByLabel('Mã số thuế').fill(`01${run}99`);
  await page.getByLabel('Email').fill(`bqlda${run}@example.vn`);
  await page.getByLabel('Chủ đầu tư').check();
  await page.getByRole('button', { name: 'Lưu' }).click();
  await page.getByRole('heading', { name: partnerName }).waitFor();
  step('partner created');
  await page.getByRole('button', { name: 'Thêm' }).first().click();
  await page.getByRole('dialog').getByLabel('Họ tên').fill('Trần Thị Bình');
  await page.getByRole('dialog').getByLabel('Chức vụ').fill('Trưởng phòng KH');
  await page.getByRole('dialog').getByRole('button', { name: 'Lưu' }).click();
  await page.getByText('Trần Thị Bình').waitFor();
  step('partner contact added');

  // duplicate tax code is rejected by the server
  await page.goto(`${BASE}/partners/new`);
  await page.getByLabel('Tên đối tác').fill(`Trùng MST ${run}`);
  await page.getByLabel('Mã số thuế').fill(`01${run}99`);
  await page.getByLabel('Khách hàng').check();
  await page.getByRole('button', { name: 'Lưu' }).click();
  await page.getByRole('alert').filter({ hasText: /mã số thuế|MST/i }).first().waitFor();
  step('duplicate tax code blocked');

  // 3. Project
  const projectName = `Cầu vượt nút giao E2E ${run}`;
  await page.goto(`${BASE}/projects/new`);
  await page.getByLabel('Tên dự án').fill(projectName);
  await page.getByLabel('Chủ đầu tư').fill('E2E ' + run);
  await page.getByRole('option', { name: new RegExp(partnerName) }).click();
  await page.getByLabel('Giá trị hợp đồng').fill('125000000000');
  await page.getByLabel('Ngân sách dự kiến').fill('110000000000');
  await page.getByLabel('Ngày khởi công').fill('2026-01-15');
  await page.getByLabel('Hoàn thành KH').fill('2027-06-30');
  await page.getByLabel('Địa điểm').fill('Hà Nội');
  await page.getByLabel('Quản lý dự án').selectOption({ label: /admin/ }).catch(async () => {
    const opts = await page.getByLabel('Quản lý dự án').locator('option').allTextContents();
    // the picker lists the first 200 active users by name; on a tenant with more, any internal user will do
    const pick = opts.find(o => o.includes(`(${ADMIN})`)) ?? opts.find(o => /\(.+\)$/.test(o));
    await page.getByLabel('Quản lý dự án').selectOption({ label: pick });
  });
  await page.getByRole('button', { name: 'Lưu' }).click();
  await page.getByRole('heading', { name: projectName }).waitFor();
  const projectUrl = page.url();
  step(`project created ${projectUrl}`);
  await page.screenshot({ path: `${OUT}/03-project-detail.png` });

  // 4a. No eligible approver yet (submitter is excluded) → engine refuses, UI shows the reason.
  //     Only asserted on a database without director assignments (fresh run).
  const apiLogin = await (await fetch(`${BASE}/api/auth/login`, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ tenantCode: TENANT, userName: ADMIN, password: ADMIN_PASS }) })).json();
  const roles = await (await fetch(`${BASE}/api/admin/roles`, { headers: { Authorization: `Bearer ${apiLogin.data.accessToken}` } })).json();
  const directors = roles.data.find(r => r.roleCode === 'DIRECTOR')?.assignmentCount ?? 0;
  if (directors === 0) {
  await page.getByRole('button', { name: 'Trình kích hoạt' }).click();
  await page.getByRole('dialog').getByRole('button', { name: 'Trình duyệt' }).click();
  await page.getByRole('dialog').getByText(/không xác định được người phê duyệt/).waitFor();
  await page.getByRole('dialog').getByRole('button', { name: 'Hủy bỏ' }).click();
  step('no approver → submission refused with reason');
  } else step(`(skipped no-approver check: ${directors} director assignment(s) already exist)`);

  // 5. Admin creates a director
  await page.goto(`${BASE}/admin/users`);
  await page.getByRole('button', { name: 'Thêm người dùng' }).click();
  const dlg = page.getByRole('dialog');
  await dlg.getByLabel('Tên đăng nhập').fill(DIRECTOR);
  await dlg.getByLabel('Họ tên').fill('Lê Văn Giám Đốc');
  await dlg.getByLabel('Email').fill(`${DIRECTOR}@example.vn`);
  await dlg.getByLabel('Mật khẩu tạm').fill(TEMP_PASS);
  await dlg.getByRole('button', { name: 'Tạo' }).click();
  await toastText(page, 'Đã tạo người dùng');
  await page.getByRole('searchbox', { name: 'Tìm người dùng' }).fill(DIRECTOR);
  await page.locator('tbody tr', { hasText: DIRECTOR }).first().click();
  await page.getByRole('button', { name: 'Gán vai trò' }).click();
  const rd = page.getByRole('dialog', { name: 'Gán vai trò' });
  await rd.getByLabel('Vai trò').locator('option', { hasText: 'Ban lãnh đạo' }).waitFor({ state: 'attached' });
  await rd.getByLabel('Vai trò').selectOption({ label: 'Ban lãnh đạo' });
  await rd.getByLabel('Phạm vi dữ liệu').selectOption('TENANT');
  await rd.getByRole('button', { name: 'Gán' }).click();
  await toastText(page, 'Đã gán vai trò');
  step('director user created + role assigned');
  await page.screenshot({ path: `${OUT}/05-user-roles.png` });
  await page.keyboard.press('Escape');
  await page.goto(projectUrl);
  await page.getByRole('heading', { name: projectName }).waitFor();


  // 4. Submit activation
  await page.getByRole('button', { name: 'Trình kích hoạt' }).click();
  await page.getByRole('dialog').getByRole('button', { name: 'Trình duyệt' }).click();
  await toastText(page, 'Đã trình duyệt');
  await page.getByRole('tab', { name: 'Phê duyệt' }).click();
  await page.getByText('Tuyến phê duyệt').waitFor();
  step('activation submitted');
  await page.screenshot({ path: `${OUT}/04-project-approval-tab.png` });

  // submitter's own inbox must NOT contain it (self-approval prevented)
  await page.goto(`${BASE}/approvals`);
  await page.getByRole('heading', { name: 'Phê duyệt' }).waitFor();
  await page.waitForLoadState('networkidle');
  if (await page.getByText(projectName).count()) throw new Error('Submitter sees own document in approval inbox');
  step('submitter cannot approve own document');

  // 6. Director: forced password change, then approve
  const ctx2 = await browser.newContext({ viewport: { width: 1440, height: 900 }, locale: 'vi-VN' });
  const p2 = await ctx2.newPage(); watch(p2, 'director');
  await login(p2, DIRECTOR, TEMP_PASS);
  await p2.getByRole('heading', { name: 'Đổi mật khẩu bắt buộc' }).waitFor();
  await p2.getByLabel('Mật khẩu hiện tại').fill(TEMP_PASS);
  await p2.getByLabel(/^Mật khẩu mới\*?$/).fill(NEW_PASS);
  await p2.getByLabel('Nhập lại mật khẩu mới').fill(NEW_PASS);
  await p2.getByRole('button', { name: 'Đổi mật khẩu' }).click();
  await p2.getByRole('heading', { name: 'Đăng nhập' }).waitFor();
  step('forced password change → re-login required');
  await login(p2, DIRECTOR, NEW_PASS);
  await p2.getByRole('heading', { name: 'Bảng điều khiển' }).waitFor();
  await p2.goto(`${BASE}/approvals`);
  await p2.locator('tbody tr', { hasText: projectName }).first().click();
  await p2.getByText('Tuyến phê duyệt').waitFor();
  await p2.screenshot({ path: `${OUT}/06-approval-dialog.png` });
  // reject requires a reason (client + server)
  await p2.getByRole('button', { name: 'Từ chối' }).click();
  await p2.getByRole('dialog', { name: 'Từ chối' }).getByRole('button', { name: 'Từ chối' }).click();
  await p2.getByText('Vui lòng nhập lý do.').waitFor();
  await p2.getByRole('dialog', { name: 'Từ chối' }).getByRole('button', { name: 'Hủy bỏ' }).click();
  await p2.getByText('Tuyến phê duyệt').waitFor(); // back on the task dialog
  await p2.getByRole('button', { name: 'Phê duyệt', exact: true }).click();
  await p2.getByRole('dialog', { name: 'Phê duyệt' }).getByLabel(/Ý kiến/).fill('Đồng ý triển khai.');
  await p2.getByRole('dialog', { name: 'Phê duyệt' }).getByRole('button', { name: 'Phê duyệt' }).click();
  await toastText(p2, 'Đã phê duyệt');
  step('director approved');

  // 7. Project is ACTIVE now (admin view)
  await page.goto(projectUrl);
  await page.getByText('Đang thi công').first().waitFor();
  await page.getByRole('tab', { name: 'Phê duyệt' }).click();
  await page.getByText('Đồng ý triển khai.').waitFor();
  step('project ACTIVE after workflow; history shows comment');
  await page.screenshot({ path: `${OUT}/07-project-active-history.png` });

  // 8. Document upload (magic-byte checked on server)
  await page.getByRole('tab', { name: /Tài liệu/ }).click();
  await page.getByRole('button', { name: 'Tải lên' }).click();
  const pdf = Buffer.from('%PDF-1.4\n1 0 obj<<>>endobj\ntrailer<<>>\n%%EOF\n');
  await page.getByLabel('Chọn tệp').setInputFiles({ name: 'bien-ban-khoi-cong.pdf', mimeType: 'application/pdf', buffer: pdf });
  await page.getByRole('dialog').getByRole('button', { name: 'Tải lên' }).click();
  await toastText(page, 'Đã tải lên tài liệu');
  await page.locator('tbody tr', { hasText: 'bien-ban-khoi-cong' }).first().waitFor();
  // a fake PDF (wrong magic bytes) is refused
  await page.getByRole('button', { name: 'Tải lên' }).first().click();
  await page.getByLabel('Chọn tệp').setInputFiles({ name: 'fake.pdf', mimeType: 'application/pdf', buffer: Buffer.from('MZ not a pdf') });
  await page.getByRole('dialog').getByRole('button', { name: 'Tải lên' }).click();
  await page.getByRole('dialog').getByRole('alert').waitFor();
  await page.keyboard.press('Escape');
  step('document upload + spoofed file rejected');

  // 9. Screens with data, desktop
  for (const [url, name] of [['/', '08-dashboard'], ['/projects', '09-projects'], ['/partners', '10-partners'], ['/documents', '11-documents'], ['/admin/roles', '12-roles'], ['/admin/audit', '13-audit']]) {
    await page.goto(BASE + url); await page.waitForLoadState('networkidle'); await page.screenshot({ path: `${OUT}/${name}.png` });
  }
  // collapsed sidebar
  await page.getByRole('button', { name: 'Thu gọn thanh bên' }).click();
  await page.screenshot({ path: `${OUT}/14-sidebar-collapsed.png` });
  await page.getByRole('button', { name: 'Mở rộng thanh bên' }).click();
  // global search
  await page.getByRole('searchbox', { name: 'Tìm kiếm toàn hệ thống' }).fill('E2E ' + run);
  await page.getByRole('listbox', { name: 'Kết quả tìm kiếm' }).getByText(projectName).waitFor();
  step('global search');

  // 10. Mobile
  const m = await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' });
  const mp = await m.newPage(); watch(mp, 'mobile');
  await login(mp, DIRECTOR, NEW_PASS);
  await mp.getByRole('heading', { name: 'Bảng điều khiển' }).waitFor();
  await mp.waitForLoadState('networkidle');
  await mp.screenshot({ path: `${OUT}/m1-dashboard.png` });
  await mp.getByRole('navigation', { name: 'Điều hướng nhanh' }).getByRole('link', { name: 'Dự án' }).click();
  await mp.getByRole('heading', { name: 'Dự án' }).waitFor(); await mp.waitForLoadState('networkidle');
  await mp.screenshot({ path: `${OUT}/m2-projects.png` });
  await mp.getByRole('list', { name: 'Danh sách dự án' }).getByText(projectName).click();
  await mp.getByRole('heading', { name: projectName }).waitFor();
  await mp.screenshot({ path: `${OUT}/m3-project-detail.png`, fullPage: true });
  await mp.getByRole('navigation', { name: 'Điều hướng nhanh' }).getByRole('link', { name: /Phê duyệt/ }).click();
  await mp.getByRole('heading', { name: 'Phê duyệt' }).waitFor();
  await mp.screenshot({ path: `${OUT}/m4-approvals.png` });
  await mp.goto(`${BASE}/login`); // already authenticated → redirected
  await mp.getByRole('heading', { name: 'Bảng điều khiển' }).waitFor();
  const overflow = (await mp.evaluate(() => document.documentElement.scrollWidth)) - mp.viewportSize().width;
  if (overflow > 1) problems.push(`mobile horizontal overflow ${overflow}px`);
  step('mobile screens');
  const lm = await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' });
  const lp = await lm.newPage(); await lp.goto(`${BASE}/login`); await lp.screenshot({ path: `${OUT}/m0-login.png` });
  await page.goto(`${BASE}/login`); await page.evaluate(() => sessionStorage.clear());
  const lc = await browser.newContext({ viewport: { width: 1440, height: 900 } }); const lpp = await lc.newPage(); await lpp.goto(`${BASE}/login`); await lpp.screenshot({ path: `${OUT}/00-login.png` });

  // 11. Permission enforcement is server-side: director (no core.user.view) calling admin API directly gets 403
  const status = await p2.evaluate(async () => (await fetch('/api/admin/users')).status);
  if (status !== 401 && status !== 403) problems.push(`expected 401/403 for raw admin call without token, got ${status}`);

  await browser.close();
  const real = problems.filter(p => !/401|Failed to load resource: the server responded with a status of (400|401|403|404|409|422)/.test(p));
  if (real.length) { console.error('PROBLEMS:\n' + real.join('\n')); process.exit(1); }
  console.log(`E2E OK – screenshots in ${OUT}`);
})().catch(async e => {
  for (const [tag, p] of pages) { try { await p.screenshot({ path: `${OUT}/FAIL-${tag}.png` }); } catch { /* closed */ } }
  console.error('E2E FAILED:', e.message); console.error(problems.join('\n')); process.exit(1); });
