/*
 * Watermark (V090) end-to-end flow against a running stack (API + web):
 *   BASE_URL=http://localhost:5285 TENANT=DEMO ADMIN_USER=admin ADMIN_PASS=... node e2e/watermark-settings.e2e.cjs
 * Admin, through the UI (Cài đặt → Bảo mật → Watermark): turns the watermark and the screen watermark on → designs a template with the live
 * preview → asks the server for a preview drawn by the real appliers (PNG + PDF) → adds a role rule (CSV off for administrators) → picks the
 * screens → saves a new version with a change note → the screen overlay appears (aria-hidden, click-through, the page stays usable) →
 * the version history lists it. A viewer is refused the settings API (403) but gets their own screen watermark (their name, rendered by the
 * server); on a phone the overlay is shown on a module screen without horizontal overflow. Finally the watermark is turned off again
 * through the API (a new version) and the overlay endpoint returns nothing. Fails on console errors or unexpected 4xx/5xx.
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
const NEW_PASS = 'Wm#E2e2026x';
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
  const token = await loginApi(ADMIN, ADMIN_PASS);
  const me = await api(token, 'GET', '/api/auth/me');
  const roles = await api(token, 'GET', '/api/admin/roles');
  const viewer = await user(token, `xemwm${run}`, `Người xem WM ${run}`, 'VIEWER', roles, me.companies.map(c => c.id));
  step('setup: viewer user');

  // ---- admin designs and saves a policy through the UI ----------------------------------------------------------------------------
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, locale: 'vi-VN' });
  const page = await ctx.newPage();
  watch(page, 'admin', ['400']);
  await login(page, ADMIN, ADMIN_PASS);
  await page.goto(`${BASE}/settings/security/watermark`);
  await page.getByRole('heading', { name: 'Watermark' }).first().waitFor();
  await page.getByRole('tab', { name: 'Bật / tắt' }).waitFor();
  await page.getByLabel('Bật Watermark', { exact: true }).selectOption('on');
  await page.getByLabel('Watermark trên giao diện', { exact: true }).selectOption('on');
  await page.getByLabel('Watermark file xuất', { exact: true }).selectOption('on');
  await shot(page, 'wm-1-toggles', true);
  step('toggles: watermark, screen watermark and export watermark on for the tenant');

  await page.getByRole('tab', { name: /Mẫu & thiết kế/ }).click();
  await page.getByRole('button', { name: 'Thêm mẫu' }).click();
  const text = `CONBASE E2E ${run} – {USER_NAME} – {COMPANY_NAME}`;
  await page.getByLabel(/^Nội dung watermark/).fill(text);
  await page.getByLabel(/^Tên mẫu/).fill(`Mẫu E2E ${run}`);
  await page.getByLabel(/^Mã mẫu/).fill(`E2E_${run}`);
  await page.getByLabel(/^Đầu trang/).fill('TÀI LIỆU NỘI BỘ');
  const live = page.getByTestId('wm-live-preview');
  await live.waitFor();
  const liveLabel = await live.getAttribute('aria-label');
  assert(liveLabel.includes(`CONBASE E2E ${run} – Nguyễn Văn A`), `live preview uses sample values (got ${liveLabel})`);
  const liveBg = await live.locator('div[aria-hidden]').last().evaluate(e => getComputedStyle(e).backgroundImage);
  assert(liveBg.includes('data:image/svg+xml'), 'live preview draws the SVG tile');
  step('designer: live preview redrawn with sample values');

  await page.getByRole('button', { name: 'Xem trước bằng máy chủ' }).click();
  const sp = page.getByTestId('wm-server-preview');
  await sp.waitFor({ timeout: 30000 });
  await sp.getByText('Có watermark').waitFor();
  await sp.getByText(`CONBASE E2E ${run}`).waitFor();
  const img = sp.getByRole('img');
  await img.waitFor();
  const w = await img.evaluate(i => i.naturalWidth);
  assert(w > 100, `server preview PNG decoded (width ${w})`);
  assert(await sp.getByRole('link', { name: /Tải PDF mẫu/ }).count() === 1, 'server preview offers the PDF');
  await shot(page, 'wm-2-designer', true);
  step('server preview: PNG and PDF drawn by the real appliers for the draft (not saved yet)');

  await page.getByRole('tab', { name: /Phạm vi áp dụng/ }).click();
  await page.getByRole('button', { name: 'Thêm quy tắc' }).click();
  const rule = page.getByTestId('wm-rule').last();
  await pickOption(rule.getByLabel('Vai trò'), 'Quản trị doanh nghiệp');
  await rule.getByLabel('Định dạng').selectOption('CSV');
  await rule.getByLabel('Watermark file xuất').selectOption('off');
  await rule.getByLabel('Ghi chú').fill('Quản trị không cần README cho CSV');
  step('rules: administrators – CSV export watermark off');

  await page.getByRole('tab', { name: /Giao diện & quyền riêng tư/ }).click();
  await page.getByLabel('Tất cả màn hình').check();
  await pickOption(page.getByLabel('Mẫu dùng cho giao diện'), `Mẫu E2E ${run}`);
  await page.getByLabel('Ghi chú thay đổi').fill(`E2E ${run}: bật watermark`);
  await page.getByRole('button', { name: 'Lưu phiên bản mới' }).click();
  await toastText(page, 'Đã lưu phiên bản');
  step('saved a new policy version');

  const overlay = page.getByTestId('ui-watermark');
  await overlay.waitFor({ state: 'attached', timeout: 20000 });
  const o = await overlay.evaluate(e => ({ pe: getComputedStyle(e).pointerEvents, bg: getComputedStyle(e).backgroundImage, hidden: e.getAttribute('aria-hidden') }));
  assert(o.pe === 'none' && o.hidden === 'true', 'overlay is click-through and hidden from assistive technology');
  assert(decodeURIComponent(o.bg).includes(`CONBASE E2E ${run}`), 'overlay tile carries the server-rendered text');
  assert(decodeURIComponent(o.bg).includes(me.fullName), 'overlay shows the signed-in user name (dynamic watermark)');
  await page.getByRole('tab', { name: /Lịch sử phiên bản/ }).click(); // controls under the overlay still work
  const versions = page.getByTestId('wm-versions');
  await versions.getByText(`E2E ${run}: bật watermark`).waitFor();
  await versions.getByText('Đang áp dụng').waitFor();
  await shot(page, 'wm-3-history-overlay', true);
  await page.goto(`${BASE}/projects`);
  await page.getByTestId('ui-watermark').waitFor({ state: 'attached' });
  await shot(page, 'wm-4-projects-overlay');
  step('overlay: visible on every screen, aria-hidden, pointer-events none; history shows the new current version');

  // ---- API checks -----------------------------------------------------------------------------------------------------------------
  const s = await api(token, 'GET', '/api/security/watermark');
  const ui = await api(token, 'GET', '/api/security/watermark/ui');
  assert(ui && ui.text.includes(`CONBASE E2E ${run}`), 'admin UI watermark from the server');
  const csv = await api(token, 'GET', '/api/security/watermark/effective?format=CSV&purpose=EXPORT');
  const pdf = await api(token, 'GET', '/api/security/watermark/effective?format=PDF&purpose=EXPORT');
  assert(!csv.apply && pdf.apply && pdf.policyVersion === s.policy.versionNo, `role rule: CSV off, PDF on with version ${s.policy.versionNo}`);
  const denied = await call(viewer, 'GET', '/api/security/watermark');
  assert(denied.status === 403, `viewer refused the settings (got ${denied.status})`);
  const vui = await api(viewer, 'GET', '/api/security/watermark/ui');
  assert(vui && vui.text.includes(`Người xem WM ${run}`), 'viewer gets their own watermark');
  step(`API: effective PDF on (v${s.policy.versionNo}) / CSV off for admins; viewer 403 on settings, own UI watermark`);

  // ---- viewer on a phone ----------------------------------------------------------------------------------------------------------
  const mctx = await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' });
  const mp = await mctx.newPage();
  watch(mp, 'viewer-mobile');
  await login(mp, `xemwm${run}`, NEW_PASS);
  await mp.goto(`${BASE}/projects`);
  const mo = mp.getByTestId('ui-watermark');
  await mo.waitFor({ state: 'attached', timeout: 20000 });
  const mbg = decodeURIComponent(await mo.evaluate(e => getComputedStyle(e).backgroundImage));
  assert(mbg.includes(`Người xem WM ${run}`), 'phone overlay shows the viewer');
  await noOverflow(mp, 'projects with overlay');
  await mp.getByRole('navigation', { name: 'Điều hướng nhanh' }).getByRole('link').first().click(); // bottom nav works under the overlay
  await shot(mp, 'wm-m1-viewer-overlay');
  await mp.goto(`${BASE}/settings/security/watermark`);
  await mp.getByText(/không có quyền|Không có quyền/).first().waitFor();
  await noOverflow(mp, 'watermark page (no permission)');
  step('phone: viewer sees the overlay, bottom navigation clickable, no overflow; settings page refused');

  // admin on a phone-sized viewport (same session)
  await page.setViewportSize({ width: 390, height: 844 });
  const ap = page;
  await ap.goto(`${BASE}/settings/security/watermark`);
  await ap.getByRole('tab', { name: 'Bật / tắt' }).waitFor();
  await noOverflow(ap, 'watermark settings (phone)');
  await ap.getByRole('tab', { name: /Mẫu & thiết kế/ }).click();
  await ap.getByTestId('wm-live-preview').waitFor();
  await noOverflow(ap, 'designer (phone)');
  await shot(ap, 'wm-m2-designer', true);
  step('phone: settings and designer without horizontal overflow');

  // ---- turn it off again (new version) ----------------------------------------------------------------------------------------------
  const cur = await api(token, 'GET', '/api/security/watermark');
  // the run's own template and rule are removed too, so repeated runs stay within the limits
  const templates = cur.policy.templates.filter(t => !t.templateKey.startsWith('E2E_'));
  const rules = cur.policy.rules.filter(r => r.note !== 'Quản trị không cần README cho CSV')
    .map(r => ({ ...r, templateKey: r.templateKey?.startsWith('E2E_') ? null : r.templateKey, ...(r.scopeType === 'TENANT' && !r.format && !r.purpose ? { enableWatermark: false } : {}) }));
  const settings = { ...cur.policy.settings, uiTemplateKey: cur.policy.settings.uiTemplateKey?.startsWith('E2E_') ? null : cur.policy.settings.uiTemplateKey };
  const off = await api(token, 'PUT', '/api/security/watermark', { settings, templates, rules, changeNote: `E2E ${run}: tắt`, rowVersion: cur.rowVersion });
  assert(off.policy.versionNo === cur.policy.versionNo + 1, 'turning off is a new version');
  assert((await api(token, 'GET', '/api/security/watermark/ui')) === null, 'no screen watermark once turned off');
  const pdfOff = await api(token, 'GET', '/api/security/watermark/effective?format=PDF&purpose=EXPORT');
  assert(!pdfOff.apply, 'exports unchanged once turned off');
  step(`turned off again: v${off.policy.versionNo}, overlay endpoint empty, exports unchanged`);

  await browser.close();
  if (problems.length) { console.error(problems.join('\n')); process.exit(1); }
  console.log('Watermark E2E passed');
})().catch(e => { console.error(e); console.error(problems.join('\n')); process.exit(1); });
