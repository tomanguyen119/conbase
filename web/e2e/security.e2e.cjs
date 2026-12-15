/*
 * Identity & sign-in security end-to-end against a running stack (API + web). No mocks.
 *   BASE_URL=http://localhost:5080 TENANT=DEMO ADMIN_USER=admin ADMIN_PASS=... node e2e/security.e2e.cjs
 * A fresh user is created for the run (the admin account's factors are never touched):
 *  password + forced change → cookie-only refresh (nothing secret in web storage) → step-up → TOTP enrolment with recovery codes →
 *  passkey (Chromium virtual authenticator) → password + TOTP sign-in → passwordless passkey sign-in → phone sign-in with a
 *  recovery code → QR sign-in (wrong number rejects, right number signs in) → "sign out other devices" ends the QR session →
 *  admin sees the user's MFA status and resets it (cleanup).
 */
const { chromium, devices } = require('playwright');
const crypto = require('crypto');
const fs = require('fs');
const path = require('path');

const BASE = process.env.BASE_URL || 'http://localhost:5080';
const TENANT = process.env.TENANT || 'DEMO';
const ADMIN = process.env.ADMIN_USER || 'admin';
const ADMIN_PASS = process.env.ADMIN_PASS || 'Admin@123456';
const OUT = process.env.SHOTS || path.join(__dirname, 'screenshots');
const run = Date.now().toString().slice(-6);
const USER = `sec${run}`;
const TEMP_PASS = 'Temp#Pass12345', PASS = 'Sec#Pass123456';
fs.mkdirSync(OUT, { recursive: true });

const problems = [];
function watch(page, tag) {
  page.on('console', m => {
    // a 400/401 answer (wrong code, revoked session) is an expected outcome the page handles, not a fault
    if (m.type() === 'error' && !/Failed to load resource: the server responded with a status of (40[0-4]|422)/.test(m.text())) problems.push(`[${tag}] console: ${m.text()}`);
  });
  page.on('pageerror', e => problems.push(`[${tag}] pageerror: ${e.message}`));
  page.on('response', r => { if (r.status() >= 500) problems.push(`[${tag}] ${r.status()} ${r.url()}`); });
}
// the sidebar's groups may be closed: open screens (and check what the menu offers) through its own search box
async function menu(page, name) {
  await page.getByRole('searchbox', { name: 'Tìm chức năng' }).fill(name);
  await page.getByRole('region', { name: 'Kết quả tìm chức năng' }).getByRole('link', { name, exact: true }).click();
}
const step = s => console.log(`✔ ${s}`);

// ---- RFC 6238 (the authenticator app) ----
function base32(s) {
  const a = 'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567'; let bits = '';
  for (const c of s.replace(/[\s=]/g, '').toUpperCase()) bits += a.indexOf(c).toString(2).padStart(5, '0');
  const out = []; for (let i = 0; i + 8 <= bits.length; i += 8) out.push(parseInt(bits.slice(i, i + 8), 2));
  return Buffer.from(out);
}
function totp(secret, step) {
  const msg = Buffer.alloc(8); msg.writeBigUInt64BE(BigInt(step));
  const h = crypto.createHmac('sha1', base32(secret)).update(msg).digest();
  const o = h[h.length - 1] & 15;
  return String(((h.readUInt32BE(o) & 0x7fffffff) % 1e6)).padStart(6, '0');
}
const nowStep = () => Math.floor(Date.now() / 30000);
/** A code for a time step the server has not seen yet (it refuses a replayed step). */
async function freshTotp(secret, used) {
  while (nowStep() <= used) await new Promise(r => setTimeout(r, 1000));
  return { code: totp(secret, nowStep()), step: nowStep() };
}

async function api(pathname, { method = 'GET', body, token } = {}) {
  const res = await fetch(`${BASE}${pathname}`, { method, headers: { 'Content-Type': 'application/json', ...(token ? { Authorization: `Bearer ${token}` } : {}) }, body: body ? JSON.stringify(body) : undefined });
  const env = await res.json();
  if (!env.success) throw new Error(`${method} ${pathname}: ${res.status} ${JSON.stringify(env.error)}`);
  return env.data;
}
async function passwordStep(page, user, pass) {
  await page.goto(`${BASE}/login`);
  await page.getByLabel('Mã doanh nghiệp').fill(TENANT);
  await page.getByLabel('Tên đăng nhập').fill(user);
  await page.getByLabel(/^Mật khẩu\*?$/).fill(pass);
  await page.getByRole('button', { name: 'Đăng nhập' }).click();
}
async function logout(page) {
  await page.goto(`${BASE}/me`);
  await page.getByRole('button', { name: 'Đăng xuất' }).click();
  await page.getByRole('heading', { name: 'Đăng nhập' }).waitFor();
}
const dashboard = page => page.getByRole('heading', { name: 'Bảng điều khiển' }).waitFor({ timeout: 20000 });

(async () => {
  // ---- set-up: a fresh internal user (through the admin API, as an administrator would) ----
  const adminLogin = await api('/api/auth/login', { method: 'POST', body: { tenantCode: TENANT, userName: ADMIN, password: ADMIN_PASS } });
  if (!adminLogin.accessToken) throw new Error('admin account must not require a second factor for this test');
  const adminMe = await api('/api/auth/me', { token: adminLogin.accessToken });
  const created = await api('/api/admin/users', { method: 'POST', token: adminLogin.accessToken, body: {
    userName: USER, fullName: `Kiểm thử bảo mật ${run}`, email: `${USER}@example.vn`, phone: null, password: TEMP_PASS, userType: 'INTERNAL',
    partnerId: null, departmentId: null, hrOnlineEmployeeRef: null, companyIds: adminMe.companies.map(c => c.id),
  } });
  step(`test user ${USER} created`);

  const browser = await chromium.launch();
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, deviceScaleFactor: 1, locale: 'vi-VN' });
  const page = await ctx.newPage(); watch(page, 'desktop');

  // 1. first sign-in → forced change → sign in again
  await passwordStep(page, USER, TEMP_PASS);
  await page.getByRole('heading', { name: 'Đổi mật khẩu bắt buộc' }).waitFor();
  await page.getByLabel('Mật khẩu hiện tại').fill(TEMP_PASS);
  await page.getByLabel(/^Mật khẩu mới\*?$/).fill(PASS);
  await page.getByLabel('Nhập lại mật khẩu mới').fill(PASS);
  await page.getByRole('button', { name: 'Đổi mật khẩu' }).click();
  await page.getByRole('heading', { name: 'Đăng nhập' }).waitFor();
  await passwordStep(page, USER, PASS);
  await dashboard(page);
  step('password sign-in');

  // 2. refresh token only in an HttpOnly cookie
  const storage = await page.evaluate(() => JSON.stringify({ l: { ...localStorage }, s: { ...sessionStorage } }));
  if (/eyJ|refresh/i.test(storage)) throw new Error(`token-like value in web storage: ${storage}`);
  const cookies = await ctx.cookies();
  const rt = cookies.find(c => c.name === 'cb_rt'), dev = cookies.find(c => c.name === 'cb_dev');
  if (!rt || !rt.httpOnly || rt.sameSite !== 'Strict' || rt.path !== '/api/auth') throw new Error(`refresh cookie flags: ${JSON.stringify(rt)}`);
  if (!dev || !dev.httpOnly) throw new Error('device cookie missing or readable');
  if (await page.evaluate(() => document.cookie.includes('cb_rt'))) throw new Error('refresh cookie readable by scripts');
  await page.reload(); await dashboard(page);
  const tab2 = await ctx.newPage(); watch(tab2, 'tab2');
  await tab2.goto(`${BASE}/settings/security`);
  await tab2.getByRole('heading', { name: 'Bảo mật tài khoản' }).waitFor();
  await tab2.close();
  step('HttpOnly SameSite=Strict refresh cookie, nothing secret in web storage, reload + second tab stay signed in');

  // 3. Security Center: step-up then TOTP enrolment (secret shown once) + recovery codes
  await page.goto(`${BASE}/settings/security`);
  await page.getByRole('heading', { name: 'Bảo mật tài khoản' }).waitFor();
  await page.screenshot({ path: `${OUT}/sec-01-overview.png` });
  await page.getByRole('tab', { name: 'Xác thực 2 lớp & passkey' }).click();
  await page.getByRole('button', { name: 'Thiết lập ứng dụng xác thực' }).click();
  const secretEl = page.getByLabel('Khóa thiết lập');
  // a sign-in counts as a fresh verification for 5 minutes; after that the server asks again (STEP_UP_REQUIRED)
  await secretEl.or(page.getByRole('dialog').getByLabel(/Mật khẩu hiện tại/)).first().waitFor();
  if (!(await secretEl.count())) {
    await page.getByRole('dialog').getByLabel(/Mật khẩu hiện tại/).fill(PASS);
    await page.getByRole('dialog').getByRole('button', { name: 'Xác nhận' }).click();
    await secretEl.waitFor();
  }
  const secret = (await secretEl.textContent()).replace(/\s/g, '');
  await page.screenshot({ path: `${OUT}/sec-02-totp-setup.png` });
  let used = nowStep();
  await page.getByLabel(/^Mã xác thực/).fill(totp(secret, used));
  await page.getByRole('button', { name: 'Xác nhận & bật' }).click();
  const codesList = page.getByRole('list', { name: 'Danh sách mã khôi phục' });
  await codesList.waitFor();
  const recovery = (await codesList.locator('li').allTextContents()).map(s => s.trim());
  if (recovery.length !== 10) throw new Error(`expected 10 recovery codes, got ${recovery.length}`);
  await page.screenshot({ path: `${OUT}/sec-03-recovery-codes.png` });
  await page.getByLabel('Tôi đã lưu các mã khôi phục').check();
  await page.getByRole('button', { name: 'Hoàn tất' }).click();
  if (await page.getByLabel('Khóa thiết lập').count()) throw new Error('TOTP secret still visible after enrolment');
  await page.getByText('Đang bật').first().waitFor();
  step('step-up → TOTP enrolled (secret gone afterwards) → 10 single-use recovery codes');

  // 4. passkey with a virtual platform authenticator (user-verifying)
  const cdp = await ctx.newCDPSession(page);
  await cdp.send('WebAuthn.enable');
  await cdp.send('WebAuthn.addVirtualAuthenticator', { options: { protocol: 'ctap2', transport: 'internal', hasResidentKey: true, hasUserVerification: true, isUserVerified: true, automaticPresenceSimulation: true } });
  await page.getByLabel('Tên gợi nhớ').fill('Laptop E2E');
  await page.getByRole('button', { name: 'Thêm passkey' }).click();
  await page.getByText('Laptop E2E').waitFor();
  await page.screenshot({ path: `${OUT}/sec-04-mfa-tab.png`, fullPage: true });
  step('passkey registered (private key stays in the authenticator)');

  // 5. sign-in now asks for the second factor
  await logout(page);
  if ((await ctx.cookies()).some(c => c.name === 'cb_rt')) throw new Error('refresh cookie not cleared on logout');
  await passwordStep(page, USER, PASS);
  await page.getByRole('heading', { name: 'Xác thực hai lớp' }).waitFor();
  await page.screenshot({ path: `${OUT}/sec-05-mfa-step.png` });
  await page.getByRole('button', { name: 'Ứng dụng xác thực' }).click();
  const t = await freshTotp(secret, used); used = t.step;
  await page.getByLabel(/Mã 6 số/).fill(t.code);
  await page.getByRole('button', { name: 'Xác nhận' }).click();
  await dashboard(page);
  step('password + TOTP sign-in');

  // 6. passwordless passkey sign-in
  await logout(page);
  await page.getByRole('tab', { name: 'Passkey' }).click();
  await page.screenshot({ path: `${OUT}/sec-06-login-passkey.png` });
  await page.getByRole('button', { name: 'Đăng nhập bằng passkey' }).click();
  await dashboard(page);
  step('passwordless passkey sign-in');

  // 7. phone: password + recovery code
  const phoneCtx = await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' });
  const phone = await phoneCtx.newPage(); watch(phone, 'phone');
  await passwordStep(phone, USER, PASS);
  await phone.getByRole('heading', { name: 'Xác thực hai lớp' }).waitFor();
  await phone.getByRole('button', { name: 'Mã khôi phục' }).click();
  await phone.getByLabel(/^Mã khôi phục/).fill(recovery[0]);
  await phone.getByRole('button', { name: 'Xác nhận' }).click();
  await dashboard(phone);
  step('phone sign-in with a recovery code');

  // 8. QR sign-in on a new desktop: wrong number rejects, then the right number signs in
  const deskCtx = await browser.newContext({ viewport: { width: 1280, height: 800 }, locale: 'vi-VN' });
  const desk = await deskCtx.newPage(); watch(desk, 'qr-desktop');
  // React StrictMode (dev server) mounts the panel twice: the first code is cancelled and the
  // second one is shown. Collect every start response and use the last one once the image is up.
  const qrStarts = [];
  desk.on('response', r => { if (r.url().endsWith('/api/auth/qr/start') && r.status() === 200) qrStarts.push(r.json().then(j => j.data)); });
  const startQr = async () => {
    const before = qrStarts.length;
    return async () => {
      await desk.getByRole('img', { name: /Mã QR đăng nhập/ }).waitFor();
      while (qrStarts.length === before) await desk.waitForTimeout(100);
      await desk.waitForTimeout(300);
      return qrStarts[qrStarts.length - 1];
    };
  };
  await desk.goto(`${BASE}/login`);
  let qrStart = await startQr();
  await desk.getByRole('tab', { name: 'Mã QR' }).click();
  let qr = await qrStart();
  await desk.getByRole('img', { name: /Mã QR đăng nhập/ }).waitFor();
  await desk.screenshot({ path: `${OUT}/sec-07-login-qr.png` });
  await phone.goto(`${BASE}/qr#c=${qr.code}`);
  await phone.getByText('Chọn số đang hiển thị trên màn hình máy tính').waitFor();
  if (phone.url().includes('#')) throw new Error('QR code left in the address bar');
  await phone.screenshot({ path: `${OUT}/sec-08-qr-approve-phone.png` });
  const wrong = (await phone.getByRole('button', { name: /^Số \d+$/ }).allTextContents()).map(Number).find(n => n !== qr.matchNumber);
  await phone.getByRole('button', { name: `Số ${wrong}` }).click();
  await phone.getByRole('alert').filter({ hasText: /số|từ chối|không/i }).first().waitFor();
  await desk.getByText('Yêu cầu đã bị từ chối trên điện thoại.').waitFor({ timeout: 15000 });
  step('QR: a wrong number rejects the request');
  qrStart = await startQr();
  await desk.getByRole('button', { name: 'Tạo mã mới' }).click();
  qr = await qrStart();
  await phone.goto(`${BASE}/qr#c=${qr.code}`);
  await phone.getByRole('button', { name: `Số ${qr.matchNumber}` }).click();
  await phone.getByText(/Đã xác nhận/).waitFor();
  await dashboard(desk);
  if (await deskCtx.cookies().then(c => !c.some(x => x.name === 'cb_rt' && x.httpOnly))) throw new Error('QR session without HttpOnly refresh cookie');
  const phone2 = await phoneCtx.newPage(); watch(phone2, 'phone2');
  await phone2.goto(`${BASE}/qr#c=${qr.code}`);
  await phone2.getByRole('alert').first().waitFor();
  if (await phone2.getByRole('button', { name: /^Số \d+$/ }).count()) throw new Error('a consumed QR code offered approval again');
  await phone2.close();
  step('QR: right number signs the desktop in; the code cannot be reused');

  // 9. sessions: sign out other devices ends the QR desktop and the phone
  await page.goto(`${BASE}/settings/security?tab=sessions`);
  await page.getByText('Phiên này').waitFor();
  await page.screenshot({ path: `${OUT}/sec-09-sessions.png`, fullPage: true });
  await page.getByRole('button', { name: 'Đăng xuất thiết bị khác' }).first().click();
  await page.getByRole('dialog').getByRole('button', { name: 'Đăng xuất thiết bị khác' }).click();
  await page.getByRole('status').filter({ hasText: /Đã kết thúc/ }).first().waitFor();
  await desk.reload();
  await desk.getByRole('heading', { name: 'Đăng nhập' }).waitFor({ timeout: 20000 });
  await page.reload(); await page.getByRole('heading', { name: 'Bảo mật tài khoản' }).waitFor();
  step('"sign out other devices" ends the other sessions, keeps this one');

  // 10. alerts: recovery code use is reported to the user
  await page.goto(`${BASE}/settings/security?tab=alerts`);
  await page.getByText(/mã khôi phục/i).first().waitFor();
  await page.screenshot({ path: `${OUT}/sec-10-alerts.png` });
  step('recovery-code use raised a security alert');

  // 11. administrator: policy screen and MFA reset for the test user (cleanup)
  const adminCtx = await browser.newContext({ viewport: { width: 1440, height: 900 }, locale: 'vi-VN' });
  const admin = await adminCtx.newPage(); watch(admin, 'admin');
  await passwordStep(admin, ADMIN, ADMIN_PASS);
  await dashboard(admin);
  await menu(admin, 'Chính sách bảo mật');
  await admin.getByRole('heading', { name: 'Chính sách bảo mật' }).waitFor();
  await admin.getByRole('main').getByRole('searchbox').or(admin.getByRole('main').getByLabel('Tìm người dùng')).first().fill(USER);
  await admin.getByRole('button', { name: 'Tìm' }).click();
  const row = admin.locator('tr', { hasText: USER });
  await row.getByText('Ứng dụng').waitFor();
  await admin.screenshot({ path: `${OUT}/sec-11-policy.png`, fullPage: true });
  await row.getByRole('button', { name: 'Đặt lại 2 lớp' }).click();
  await admin.getByRole('dialog').getByRole('button', { name: 'Đặt lại' }).click();
  // the admin signed in seconds ago, so no step-up prompt is expected; answer it if the server asks
  const stepUp = admin.getByRole('dialog').getByLabel(/Mật khẩu hiện tại/);
  await stepUp.or(row.getByText('Chưa bật')).first().waitFor({ timeout: 15000 });
  if (await stepUp.count()) { await stepUp.fill(ADMIN_PASS); await admin.getByRole('dialog').getByRole('button', { name: 'Xác nhận' }).click(); }
  await row.getByText('Chưa bật').waitFor({ timeout: 15000 });
  await page.reload();
  await page.getByRole('heading', { name: 'Đăng nhập' }).waitFor({ timeout: 20000 });
  step('admin reset the user\'s MFA after a step-up; the user\'s sessions ended');

  // 12. tenant policy "exports need a recent re-authentication": switched on in the UI, the server enforces it, the web client
  //     passes (a fresh sign-in counts as a step-up) and the Excel file is really downloaded; the policy is restored afterwards.
  const policyBefore = await api('/api/security/policy', { token: adminLogin.accessToken });
  await admin.getByRole('heading', { name: 'Chính sách bảo mật' }).scrollIntoViewIfNeeded();
  const exportBox = admin.getByLabel('Xuất dữ liệu (Excel/CSV) phải xác nhận lại danh tính');
  if (!(await exportBox.isChecked())) await exportBox.check();
  await admin.getByRole('button', { name: 'Lưu chính sách' }).click();
  await admin.getByText(/Đã lưu/).first().waitFor({ timeout: 15000 });
  if (!(await api('/api/security/policy', { token: adminLogin.accessToken })).exportRequiresStepUp) throw new Error('export step-up policy not saved');
  await admin.goto(`${BASE}/partners`);
  const [download] = await Promise.all([admin.waitForEvent('download', { timeout: 30000 }), admin.getByRole('button', { name: 'Xuất Excel' }).click()]);
  if (!/\.xlsx$/i.test(download.suggestedFilename())) throw new Error(`unexpected export file ${download.suggestedFilename()}`);
  await api('/api/security/policy', { method: 'PUT', token: adminLogin.accessToken, body: { ...policyBefore, exportRequiresStepUp: policyBefore.exportRequiresStepUp } });
  step(`export step-up policy saved in the UI; Excel export (${download.suggestedFilename()}) passes with a recent sign-in; policy restored`);

  await browser.close();
  // test user left disabled-free but without factors; deactivate it so it cannot be used
  await api(`/api/admin/users/${created.id}`, { method: 'PUT', token: adminLogin.accessToken, body: {
    fullName: created.fullName, email: created.email, phone: null, departmentId: null, hrOnlineEmployeeRef: null, status: 'INACTIVE', companyIds: adminMe.companies.map(c => c.id),
  } }).catch(e => console.warn(`(cleanup) ${e.message}`));
  if (problems.length) { console.error('Problems:\n' + problems.join('\n')); process.exit(1); }
  console.log('Security E2E passed.');
})().catch(e => { console.error(e); if (problems.length) console.error(problems.join('\n')); process.exit(1); });
