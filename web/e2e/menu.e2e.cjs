/*
 * "Tùy chỉnh menu": each user arranges their own menu, saved on the server so desktop and phone show the same.
 *   BASE_URL=http://localhost:5173 TENANT=DEMO ADMIN_USER=admin ADMIN_PASS=... node e2e/menu.e2e.cjs
 * 1. A fresh user with a limited role adds a group, moves "Dự toán thi công & BOQ" into it, renames a group, hides a function, saves.
 * 2. The desktop sidebar follows the layout at once; the API returns it; another user's menu is untouched.
 * 3. On a phone (new session, empty storage) the same layout loads from the server.
 * 4. Moving a function the user may not open does not grant it (route and API still check permissions). Reset → default menu.
 * Probes: unknown keys, bad shapes and unauthenticated calls are refused. Fails on console errors, 5xx or mobile overflow.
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
const URL_PREF = '/api/me/preferences/nav.layout';

(async () => {
  const browser = await chromium.launch();
  const token = await loginApi(ADMIN, ADMIN_PASS);
  const adminBefore = (await api(token, 'GET', URL_PREF)).value;

  // a QS (estimator): projects, estimates and documents, no administration
  const roles = await api(token, 'GET', '/api/admin/roles');
  const role = roles.find(r => r.roleCode === 'QS');
  assert(role, 'a project role exists');
  const companies = (await api(token, 'GET', '/api/auth/me')).companies.map(c => c.id);
  const name = `menu${run}`;
  const u = await api(token, 'POST', '/api/admin/users', { userName: name, fullName: 'Người dùng menu E2E', email: `${name}@example.vn`, phone: null, password: 'Temp#Pass12345', userType: 'INTERNAL', partnerId: null, departmentId: null, hrOnlineEmployeeRef: null, companyIds: companies });
  await api(token, 'POST', `/api/admin/users/${u.id}/roles`, { roleId: role.id, scopeType: 'TENANT', companyId: null, branchId: null, departmentId: null, projectId: null, validFrom: null, validTo: null });
  const t0 = await loginApi(name, 'Temp#Pass12345');
  await api(t0, 'POST', '/api/auth/change-password', { currentPassword: 'Temp#Pass12345', newPassword: 'Menu#Layout12345' });
  const PASS = 'Menu#Layout12345';
  const ut = await loginApi(name, PASS);
  const perms = (await api(ut, 'GET', '/api/auth/me')).permissions;
  assert(perms.includes('est.boq.view') && perms.includes('prj.project.view'), `role ${role.roleCode} sees projects and estimates`);
  step(`setup: user ${name} with role ${role.roleCode}`);

  // ---- probes ------------------------------------------------------------------------------------------------------------------
  assert((await call('', 'GET', URL_PREF)).status === 401, 'anonymous read refused');
  assert((await call(ut, 'PUT', '/api/me/preferences/theme', { version: 1, groups: [] })).status === 400, 'unknown key refused');
  assert((await call(ut, 'PUT', URL_PREF, { version: 1, groups: [{ key: 'x', items: ['javascript:alert(1)'] }] })).status === 400, 'bad path refused');
  assert((await call(ut, 'PUT', URL_PREF, [1, 2])).status === 400, 'non-object refused');
  assert((await api(ut, 'GET', URL_PREF)).value === null, 'no layout yet');
  step('probes: 401 anonymous, 400 unknown key / bad path / bad shape');

  // ---- 1. desktop: arrange ------------------------------------------------------------------------------------------------------
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, deviceScaleFactor: 1, locale: 'vi-VN' });
  const page = await ctx.newPage(); watch(page, 'desktop');
  await login(page, name, PASS);
  await page.getByRole('heading', { name: 'Bảng điều khiển' }).waitFor();
  const nav = page.getByRole('navigation', { name: 'Menu chức năng' });
  const sys = nav.getByRole('button', { name: /^Hệ thống/ });
  if (await sys.getAttribute('aria-expanded') !== 'true') await sys.click();
  await nav.getByRole('link', { name: 'Tùy chỉnh menu' }).click();
  await page.waitForURL(`${BASE}/settings/menu`);
  await page.getByRole('heading', { name: 'Tùy chỉnh menu' }).waitFor();
  assert(await page.getByRole('button', { name: 'Lưu menu' }).isDisabled(), 'nothing to save yet');
  await shot(page, 'menu-1-editor');

  await page.getByRole('button', { name: 'Thêm nhóm' }).click();
  const names = page.getByRole('textbox', { name: /^Tên nhóm/ });
  await names.last().fill('Việc hằng ngày');
  await page.getByRole('combobox', { name: 'Nhóm của Dự toán thi công & BOQ' }).selectOption({ label: 'Việc hằng ngày' });
  await page.getByRole('region', { name: 'Nhóm Việc hằng ngày' }).getByText('Dự toán thi công & BOQ').waitFor();
  const firstHidden = 'Tài liệu';
  await page.getByRole('checkbox', { name: new RegExp(firstHidden) }).uncheck();
  // bring the new group to the top
  for (let i = 0; i < 12; i++) {
    const up = page.getByRole('button', { name: 'Đưa nhóm Việc hằng ngày lên' });
    if (await up.isDisabled()) break;
    await up.click();
  }
  const prjName = page.getByRole('region', { name: 'Nhóm Thi công' }).getByRole('textbox');
  await prjName.fill('Công trường');
  await page.getByText('Có thay đổi chưa lưu').waitFor();
  await shot(page, 'menu-2-edited', true);
  await page.getByRole('button', { name: 'Lưu menu' }).click();
  await toastText(page, 'Đã lưu menu của bạn');
  step('editor: new group "Việc hằng ngày" on top with "Dự toán thi công & BOQ", "Tài liệu" hidden, "Thi công" renamed, saved');

  // ---- 2. sidebar follows; API has it -------------------------------------------------------------------------------------------
  const groups = await nav.getByRole('button', { name: /./ }).allInnerTexts();
  assert(/Việc hằng ngày/i.test(groups[0]), `first group is the new one: ${groups[0]}`);
  const mine = nav.getByRole('button', { name: /^Việc hằng ngày/i });
  if (await mine.getAttribute('aria-expanded') !== 'true') await mine.click();
  await nav.getByRole('link', { name: 'Dự toán thi công & BOQ' }).click();
  await page.waitForURL(`${BASE}/boqs`);
  assert(await mine.getAttribute('aria-expanded') === 'true', 'the moved page opens its new group');
  const site = nav.getByRole('button', { name: /^Công trường/ });
  if (await site.getAttribute('aria-expanded') !== 'true') await site.click();
  await nav.getByRole('link', { name: 'Dự án' }).waitFor();
  assert(await nav.getByRole('link', { name: firstHidden }).count() === 0, 'hidden function not in the menu');
  assert(await nav.getByRole('button', { name: /^Thi công/ }).count() === 0, 'renamed group shows its new name');
  await shot(page, 'menu-3-sidebar');
  // hidden ≠ forbidden: the page still opens by its address
  await page.goto(`${BASE}/documents`); await page.getByRole('heading', { name: 'Tài liệu' }).first().waitFor();
  const saved = (await api(ut, 'GET', URL_PREF)).value;
  assert(saved.groups[0].label === 'Việc hằng ngày' && saved.groups[0].items.includes('/boqs'), 'server has the new group');
  assert(saved.hidden.includes('/documents'), 'server has the hidden item');
  assert(saved.groups.find(g => g.key === 'projects').label === 'Công trường', 'server has the renamed group');
  assert(JSON.stringify((await api(token, 'GET', URL_PREF)).value) === JSON.stringify(adminBefore), "admin's own menu is untouched");
  step('sidebar follows the layout (order, name, moved and hidden items); server stores it per user; admin unaffected');

  // ---- 4. a moved function the user cannot open stays forbidden ----------------------------------------------------------------
  const forbidden = ['/admin/users', '/purchase-orders'];
  const sneaky = { ...saved, groups: [{ key: 'custom-9', label: 'Thử quyền', items: forbidden }, ...saved.groups.map(g => ({ ...g, items: g.items.filter(p => !forbidden.includes(p)) }))] };
  await api(ut, 'PUT', URL_PREF, sneaky);
  await page.reload(); await page.getByRole('navigation', { name: 'Menu chức năng' }).waitFor();
  assert(await nav.getByRole('button', { name: /^Thử quyền/ }).count() === 0, 'a group of forbidden functions is not shown');
  assert((await call(ut, 'GET', '/api/admin/users')).status === 403, 'API still refuses');
  await api(ut, 'PUT', URL_PREF, saved);
  step('layout cannot grant access: forbidden items stay hidden and the API answers 403');

  // ---- 3. phone: same layout from the server -----------------------------------------------------------------------------------
  const mc = await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' });
  const mp = await mc.newPage(); watch(mp, 'mobile');
  await login(mp, name, PASS);
  await mp.getByRole('heading', { name: 'Bảng điều khiển' }).waitFor();
  await mp.getByRole('button', { name: 'Menu' }).click();
  const dlg = mp.getByRole('dialog');
  const mg = dlg.getByRole('button', { name: /^Việc hằng ngày/i });
  await mg.waitFor();
  if (await mg.getAttribute('aria-expanded') !== 'true') await mg.click();
  await dlg.getByRole('link', { name: 'Dự toán thi công & BOQ' }).waitFor();
  await shot(mp, 'menu-4-mobile-menu');
  await dlg.getByRole('searchbox', { name: 'Tìm chức năng' }).fill('tuy chinh menu');
  await dlg.getByRole('link', { name: 'Tùy chỉnh menu' }).click();
  await mp.waitForURL(`${BASE}/settings/menu`);
  await mp.getByRole('heading', { name: 'Tùy chỉnh menu' }).waitFor(); await mp.waitForLoadState('networkidle');
  await shot(mp, 'menu-5-mobile-editor', true);
  const overflow = (await mp.evaluate(() => document.documentElement.scrollWidth)) - mp.viewportSize().width;
  if (overflow > 1) problems.push(`/settings/menu mobile horizontal overflow ${overflow}px`);
  step('phone (fresh storage) loads the same layout from the server; editor usable on mobile');

  // ---- reset ----------------------------------------------------------------------------------------------------------------------
  await page.goto(`${BASE}/settings/menu`);
  await page.getByRole('button', { name: 'Khôi phục mặc định' }).click();
  await page.getByRole('dialog').getByRole('button', { name: 'Khôi phục' }).click();
  await toastText(page, 'Đã khôi phục menu mặc định');
  await nav.getByRole('button', { name: /^Thi công/ }).waitFor();
  assert(await nav.getByRole('button', { name: /^Việc hằng ngày/i }).count() === 0, 'own group gone after reset');
  assert((await api(ut, 'GET', URL_PREF)).value === null, 'server row removed');
  step('reset: default menu back, server row removed');

  await browser.close();
  if (problems.length) { console.error('PROBLEMS:\n' + problems.join('\n')); process.exit(1); }
  console.log('MENU E2E PASSED');
})().catch(e => { console.error(e); if (problems.length) console.error('PROBLEMS:\n' + problems.join('\n')); process.exit(1); });
