/*
 * Security monitoring & incident response end-to-end against a running stack (API + web). No mocks.
 *   BASE_URL=http://localhost:5080 TENANT=DEMO ADMIN_USER=admin ADMIN_PASS=... node e2e/security-monitor.e2e.cjs
 * Real failed sign-ins (made-up account names, so no real account is locked) from this machine raise a PASSWORD_SPRAY alert →
 * the administrator sees it on the dashboard → opens an incident from the alert → contains (note) → resolves (the alert closes
 * with it) → closes with root cause and lessons learned → the timeline shows every step. Nothing is blocked automatically.
 * Run it against a development stack only: the failed sign-ins and the incident are real records of the tenant.
 */
const { chromium } = require('playwright');
const fs = require('fs');
const path = require('path');

const BASE = process.env.BASE_URL || 'http://localhost:5080';
const TENANT = process.env.TENANT || 'DEMO';
const ADMIN = process.env.ADMIN_USER || 'admin';
const ADMIN_PASS = process.env.ADMIN_PASS || 'Admin@123456';
const OUT = process.env.SHOTS || path.join(__dirname, 'screenshots');
const run = Date.now().toString().slice(-6);
fs.mkdirSync(OUT, { recursive: true });

const problems = [];
function watch(page, tag) {
  page.on('console', m => {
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

async function call(pathname, { method = 'GET', body, token } = {}) {
  const res = await fetch(`${BASE}${pathname}`, { method, headers: { 'Content-Type': 'application/json', ...(token ? { Authorization: `Bearer ${token}` } : {}) }, body: body ? JSON.stringify(body) : undefined });
  const text = await res.text();
  return { status: res.status, env: text ? JSON.parse(text) : null };
}
async function api(pathname, opts) {
  const { status, env } = await call(pathname, opts);
  if (!env?.success) throw new Error(`${opts?.method ?? 'GET'} ${pathname}: ${status} ${JSON.stringify(env?.error)}`);
  return env.data;
}

(async () => {
  // ---- server-side checks first: no anonymous access ----
  const anon = await call('/api/security/monitor/summary');
  if (anon.status !== 401) throw new Error(`anonymous summary should be 401, got ${anon.status}`);

  const started = new Date(Date.now() - 5000).toISOString();
  // ---- real failed sign-ins: 6 made-up accounts from one address within the window ----
  for (let i = 0; i < 6; i++) {
    const r = await call('/api/auth/login', { method: 'POST', body: { tenantCode: TENANT, userName: `spray${run}x${i}`, password: 'Wrong#Pass12345' } });
    if (r.status < 400) throw new Error('a made-up account signed in');
  }
  const admin = await api('/api/auth/login', { method: 'POST', body: { tenantCode: TENANT, userName: ADMIN, password: ADMIN_PASS } });
  if (!admin.accessToken) throw new Error('admin account must not require a second factor for this test');
  const token = admin.accessToken;
  const alerts = await api('/api/security/monitor/alerts?status=ACTIVE&severity=HIGH&pageSize=100', { token });
  const spray = alerts.items.find(a => a.alertType === 'PASSWORD_SPRAY' && a.incidentId == null);
  if (!spray) throw new Error(`no open PASSWORD_SPRAY alert after the failed sign-ins: ${JSON.stringify(alerts.items.map(a => a.alertType))}`);
  const evts = await api(`/api/security/monitor/events?eventType=LOGIN_FAILED&from=${encodeURIComponent(started)}&pageSize=50`, { token });
  if (evts.total < 6) throw new Error(`expected 6 failed sign-in events for the run, got ${evts.total}`);
  if (JSON.stringify(evts).includes('Wrong#Pass12345')) throw new Error('a password reached the security events');
  step(`6 failed sign-ins recorded (no password in the log), alert "${spray.title}" raised (x${spray.occurrences})`);

  // ---- the dashboard ----
  const browser = await chromium.launch();
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, deviceScaleFactor: 1, locale: 'vi-VN' });
  const page = await ctx.newPage(); watch(page, 'admin');
  await page.goto(`${BASE}/login`);
  await page.getByLabel('Mã doanh nghiệp').fill(TENANT);
  await page.getByLabel('Tên đăng nhập').fill(ADMIN);
  await page.getByLabel(/^Mật khẩu\*?$/).fill(ADMIN_PASS);
  await page.getByRole('button', { name: 'Đăng nhập' }).click();
  await page.getByRole('heading', { name: 'Bảng điều khiển' }).waitFor({ timeout: 20000 });

  await menu(page, 'Giám sát bảo mật');
  await page.getByRole('heading', { name: 'Giám sát bảo mật' }).waitFor();
  await page.getByText('Cảnh báo cần xử lý').waitFor();
  await page.getByRole('figure', { name: 'Biểu đồ đăng nhập theo ngày' }).waitFor();
  await page.screenshot({ path: `${OUT}/secmon-01-overview.png`, fullPage: true });
  step('overview: totals, daily chart, top IPs and accounts');

  // ---- events tab filtered by the run ----
  await page.getByRole('tab', { name: 'Sự kiện' }).click();
  await page.getByLabel('Loại sự kiện').selectOption('LOGIN_FAILED');
  await page.getByRole('tabpanel').locator('tbody tr').first().waitFor();
  await page.screenshot({ path: `${OUT}/secmon-02-events.png` });
  step('events tab lists the failed sign-ins');

  // ---- the alert → incident ----
  await page.getByRole('tab', { name: 'Cảnh báo' }).click();
  await page.getByLabel('Mức độ').selectOption('HIGH');
  await page.getByText(spray.title).first().click();
  let dlg = page.getByRole('dialog');
  await dlg.getByText('Hệ thống chỉ cảnh báo, không tự khóa hay thu hồi gì.', { exact: false }).waitFor();
  await page.screenshot({ path: `${OUT}/secmon-03-alert.png` });
  await dlg.getByRole('button', { name: 'Tạo sự cố' }).click();
  const form = page.getByRole('dialog', { name: 'Tạo sự cố bảo mật' });
  await form.getByLabel(/^Tiêu đề/).fill(`Dò mật khẩu hàng loạt (E2E ${run})`);
  await form.getByLabel(/^Phân loại/).selectOption('BRUTE_FORCE');
  await form.getByLabel('Mô tả ban đầu').fill('6 tài khoản không tồn tại đăng nhập sai từ cùng một địa chỉ trong vài giây.');
  await form.getByRole('button', { name: 'Tạo sự cố' }).click();
  await form.waitFor({ state: 'detached' });
  step('incident opened from the alert');

  await page.getByRole('tab', { name: 'Sự cố' }).click();
  await page.getByText(`Dò mật khẩu hàng loạt (E2E ${run})`).first().click();
  dlg = page.getByRole('dialog');
  await dlg.getByRole('heading', { name: 'Dòng thời gian' }).waitFor();
  const incidentNo = (await dlg.getByRole('heading').first().textContent()).split(' · ')[0].trim();
  if (!/^SC-\d{4}-\d{4}$/.test(incidentNo)) throw new Error(`unexpected incident number ${incidentNo}`);

  const move = async (button, fill) => {
    await page.getByRole('dialog').getByRole('button', { name: button, exact: true }).first().click();
    const t = page.getByRole('dialog', { name: new RegExp(`^${button} · `) });
    await t.waitFor();
    for (const [lbl, val] of fill) await t.getByLabel(lbl).fill(val);
    await t.getByRole('button', { name: 'Xác nhận' }).click();
    await t.waitFor({ state: 'detached' });
  };
  // a CONTAINED step with an empty note is refused by the server, not only by the form
  await page.getByRole('dialog').getByRole('button', { name: 'Đã ngăn chặn', exact: true }).click();
  const empty = page.getByRole('dialog', { name: /^Đã ngăn chặn · / });
  await empty.getByRole('button', { name: 'Xác nhận' }).click();
  await empty.getByRole('alert').first().waitFor();
  await empty.getByRole('button', { name: 'Hủy' }).click();
  await move('Đã ngăn chặn', [[/^Biện pháp ngăn chặn đã thực hiện/, 'Chặn địa chỉ IP ở tường lửa; không tài khoản thật nào bị ảnh hưởng.']]);
  await move('Đã xử lý xong', [[/^Kết quả xử lý/, 'Không có tài khoản bị xâm nhập; IP bị chặn.']]);
  await move('Đóng sự cố', [[/^Nguyên nhân gốc/, 'Công cụ dò mật khẩu tự động nhắm vào tên đăng nhập phổ biến.'],
    [/^Bài học kinh nghiệm/, 'Bật xác thực hai lớp bắt buộc cho toàn bộ tài khoản quản trị.']]);
  dlg = page.getByRole('dialog');
  await dlg.getByText('Bật xác thực hai lớp bắt buộc', { exact: false }).first().waitFor();
  await page.screenshot({ path: `${OUT}/secmon-04-incident-closed.png`, fullPage: true });

  // ---- verify on the server ----
  const list = await api(`/api/security/monitor/incidents?search=${encodeURIComponent(`E2E ${run}`)}&pageSize=10`, { token });
  const inc = list.items.find(i => i.incidentNo === incidentNo);
  if (!inc || inc.status !== 'CLOSED') throw new Error(`incident not closed on the server: ${JSON.stringify(inc)}`);
  const detail = await api(`/api/security/monitor/incidents/${inc.id}`, { token });
  const statuses = detail.timeline.filter(l => l.action === 'STATUS').map(l => l.toStatus);
  if (statuses.join(',') !== 'CONTAINED,RESOLVED,CLOSED') throw new Error(`timeline statuses: ${statuses}`);
  if (detail.alerts.length !== 1 || detail.alerts[0].status !== 'RESOLVED') throw new Error(`linked alert should be resolved: ${JSON.stringify(detail.alerts)}`);
  if (detail.allowedTransitions.length) throw new Error('a closed incident must not move again');
  step(`${incidentNo}: OPEN → CONTAINED → RESOLVED (alert closed) → CLOSED with root cause and lessons; timeline complete`);

  await browser.close();
  if (problems.length) { console.error(problems.join('\n')); process.exit(1); }
  console.log('security monitoring e2e passed');
})().catch(e => { console.error(e); process.exit(1); });
