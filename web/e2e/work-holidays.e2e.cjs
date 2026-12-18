/*
 * Tenant working calendar (V092) end-to-end flow against a running stack (API + web):
 *   BASE_URL=http://localhost:5173 ADMIN_USER=admin ADMIN_PASS=... node e2e/work-holidays.e2e.cjs
 * The administrator (desktop) adds a day off in this week in Quản lý công việc → Quy trình → Lịch làm việc (screen) and imports a second day off
 * from a CSV file (check → import); the workload and the engineer's timesheet week capacity drop by the day off, the calendar shows it, and a
 * recurring rule with "Dời sang ngày làm việc kế tiếp" created on the second day off lands on the next working day ("Tạo ngay"; a second run creates
 * nothing). Phone: the engineer's timesheet and the administrator's settings / calendar / workload without horizontal overflow.
 * The calendar days are test values entered by the script (no holiday is pre-filled by Conbase). Fails on console errors, unexpected 4xx/5xx.
 */
const { chromium, devices } = require('playwright');
const fs = require('fs');
const os = require('os');
const path = require('path');

const BASE = process.env.BASE_URL || 'http://localhost:5173';
const TENANT = process.env.TENANT || 'DEMO';
const ADMIN = process.env.ADMIN_USER || 'admin';
const ADMIN_PASS = process.env.ADMIN_PASS || 'Admin@123456';
const OUT = process.env.SHOTS || path.join(__dirname, 'screenshots');
const run = Date.now().toString().slice(-6);
const NEW_PASS = 'Wm#Hol2026x';
fs.mkdirSync(OUT, { recursive: true });

const problems = [];
function watch(page, tag) {
  page.on('console', m => {
    if (m.type() !== 'error' || /status of 4\d\d/.test(m.text())) return;
    problems.push(`[${tag}] console: ${m.text()}`);
  });
  page.on('response', r => {
    if (r.status() === 401 && r.url().endsWith('/api/auth/refresh') && new URL(page.url()).pathname === '/login') return;
    if (r.status() >= 400 && r.status() < 500 && r.url().includes('/api/')) problems.push(`[${tag}] unexpected ${r.status()} ${r.request().method()} ${r.url()}`);
    if (r.status() >= 500) problems.push(`[${tag}] ${r.status()} ${r.url()}`);
  });
  page.on('pageerror', e => problems.push(`[${tag}] pageerror: ${e.message}`));
}
const step = s => console.log(`✔ ${s}`);
const shot = (p, name, full = false) => p.screenshot({ path: `${OUT}/${name}.png`, fullPage: full });
const assert = (c, msg) => { if (!c) throw new Error(`ASSERT: ${msg}`); };
const sleep = ms => new Promise(r => setTimeout(r, ms));

async function login(page, user, pass) {
  await page.context().clearCookies();
  await page.goto(`${BASE}/login`);
  await page.getByLabel('Tên đăng nhập').fill(user);
  await page.getByLabel(/^Mật khẩu\*?$/).fill(pass);
  await page.getByRole('button', { name: 'Đăng nhập' }).click();
  await page.getByRole('heading', { name: 'Bảng điều khiển' }).locator('visible=true').first().waitFor();
}
async function toastText(page, text) { await page.getByRole('status').filter({ hasText: text }).first().waitFor({ timeout: 15000 }); }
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
  await api(token, 'POST', `/api/admin/users/${u.id}/roles`, { roleId: roles.find(r => r.roleCode === roleCode).id, scopeType: projectId ? 'PROJECT' : 'TENANT', companyId: null, branchId: null, departmentId: null, projectId: projectId ?? null, validFrom: null, validTo: null });
  const t = await loginApi(name, 'Temp#Pass12345');
  await api(t, 'POST', '/api/auth/change-password', { currentPassword: 'Temp#Pass12345', newPassword: NEW_PASS });
  return { id: u.id, token: await loginApi(name, NEW_PASS) };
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
async function pick(scope, label, text) {
  const box = scope.getByRole('combobox', { name: label, exact: true });
  await box.click();
  await box.fill(text);
  await scope.page().getByRole('option', { name: new RegExp(text) }).first().click();
}
const addDays = (iso, n) => new Date(Date.parse(`${iso}T00:00:00Z`) + n * 86400000).toISOString().slice(0, 10);
const weekday = iso => { const d = new Date(`${iso}T00:00:00Z`).getUTCDay(); return d >= 1 && d <= 5; };
const vn = iso => `${iso.slice(8, 10)}/${iso.slice(5, 7)}/${iso.slice(0, 4)}`;
const ctxOpts = { locale: 'vi-VN', timezoneId: 'Asia/Ho_Chi_Minh' };

(async () => {
  const browser = await chromium.launch();
  const ctxs = [];
  try {
    // ---- setup through the API (flows covered by earlier E2E) ------------------------------------------------------------------
    const token = await loginApi(ADMIN, ADMIN_PASS);
    const me = await api(token, 'GET', '/api/auth/me');
    const roles = await api(token, 'GET', '/api/admin/roles');
    const companies = me.companies.map(c => c.id);
    const dir = (await user(token, `gdhl${run}`, 'Giám đốc Lịch nghỉ E2E', 'DIRECTOR', null, roles, companies)).token;
    const investor = await api(token, 'POST', '/api/partners', { partnerName: `CĐT Lịch nghỉ E2E ${run}`, partnerType: 'ORGANIZATION', isInvestor: true, isCustomer: true, status: 'ACTIVE', email: `cdthl${run}@example.vn` });
    let project = await api(token, 'POST', '/api/projects', { projectName: `Lịch nghỉ E2E ${run}`, investorPartnerId: investor.id, contractValue: 1e9, budgetAmount: 8e8, currencyCode: 'VND', startDate: '2026-01-01', plannedEndDate: '2028-12-31', projectManagerUserId: me.userId });
    await approve(dir, await api(token, 'POST', `/api/projects/${project.id}/submit-activation`));
    project = await api(token, 'GET', `/api/projects/${project.id}`);
    assert(project.status === 'ACTIVE', 'project active');
    const engName = `kshl${run}`; const engFull = `Kỹ sư Lịch nghỉ ${run}`;
    const eng = await user(token, engName, engFull, 'SITE_ENGINEER', project.id, roles, companies);
    // standard week 8 h Mon–Fri (a configuration value of the tenant, set by the script)
    const cap = await api(token, 'GET', '/api/work/capacity');
    if (cap.hoursPerDay !== 8 || cap.workingDays.join() !== '1,2,3,4,5') await api(token, 'PUT', '/api/work/capacity', { hoursPerDay: 8, workingDays: [1, 2, 3, 4, 5], rowVersion: cap.rowVersion });
    const week0 = await api(eng.token, 'GET', '/api/work/time/week');
    const today = week0.today; const mon = week0.days[0];
    // day off 1: a weekday of this week (past or today – the timesheet shows only weeks up to now); day off 2: the next weekday after tomorrow
    const off1 = week0.days.slice(0, 5).find(d => d <= today) ?? mon;
    let off2 = addDays(today, 2); while (!weekday(off2) || off2 === off1) off2 = addDays(off2, 1);
    let shiftTo = addDays(off2, 1); while (!weekday(shiftTo)) shiftTo = addDays(shiftTo, 1);
    // a rerun of the script: remove the days it added before
    for (const y of [...new Set([off1.slice(0, 4), off2.slice(0, 4)])]) {
      const yr = await api(token, 'GET', `/api/work/calendar-days?year=${y}`);
      for (const d of yr.days.filter(x => [off1, off2, shiftTo].includes(x.calendarDate) || x.calendarDate.slice(0, 10) >= mon && x.calendarDate <= addDays(mon, 6)))
        await api(token, 'DELETE', `/api/work/calendar-days/${d.id}?rowVersion=${encodeURIComponent(d.rowVersion)}`);
    }
    const base = await api(eng.token, 'GET', '/api/work/time/week');
    assert(base.weekCapacity === 40, `standard week capacity 40 h before (got ${base.weekCapacity})`);
    const T = (await api(token, 'POST', '/api/work/tasks', { projectId: project.id, parentTaskId: null, title: 'Lắp đặt điện tầng 3', description: null, priority: 'MEDIUM',
      assigneeUserId: eng.id, wbsItemId: null, startDate: mon, dueDate: week0.days[4], estimatedHours: 24, reminderAt: null, requiresApproval: false, isMilestone: false })).task;
    const tplName = `Kiểm tra máy E2E ${run}`;
    await api(token, 'POST', '/api/work/templates', { templateName: tplName, description: null, isActive: true, items: [{ key: 'a', parentKey: null, title: `Bảo dưỡng máy ${run}`,
      description: null, priority: 'MEDIUM', estimatedHours: 2, startOffsetDays: 0, dueOffsetDays: 0, requiresApproval: false, checklist: [] }] });
    const wl0 = await api(token, 'GET', `/api/work/workload?from=${mon}&to=${addDays(mon, 6)}&granularity=week&projectId=${project.id}`);
    assert(wl0.people.find(p => p.userId === eng.id).totalCapacity === 40, 'workload capacity 40 h before');
    step(`setup: project ${project.projectCode}, week ${mon}, today ${today}, day off ${off1} (screen) and ${off2} (file) → shift to ${shiftTo}; task ${T.taskNo}`);

    // ---- 1. Administrator adds a day off on the settings screen ----------------------------------------------------------------
    const dctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, ...ctxOpts });
    ctxs.push(dctx);
    const a = await dctx.newPage();
    watch(a, 'admin');
    await login(a, ADMIN, ADMIN_PASS);
    await a.goto(`${BASE}/work-management?view=settings`);
    const card = a.locator('#lich-lam-viec');
    await card.getByRole('heading', { name: /Năm \d{4}/ }).waitFor();
    const vnYear = Number((await card.getByRole('heading', { name: /Năm \d{4}/ }).textContent()).replace(/\D/g, ''));
    for (let y = vnYear; y < Number(off1.slice(0, 4)); y++) await card.getByRole('button', { name: 'Năm sau' }).click();
    for (let y = vnYear; y > Number(off1.slice(0, 4)); y--) await card.getByRole('button', { name: 'Năm trước' }).click();
    await card.getByRole('button', { name: 'Thêm ngày' }).click();
    let d = a.getByRole('dialog', { name: 'Thêm ngày nghỉ / ngày làm bù' });
    await d.getByLabel(/^Ngày/).fill(off1);
    await d.getByLabel(/^Tên ngày/).fill(`Nghỉ kiểm thử ${run}`);
    await d.getByRole('button', { name: 'Lưu' }).click();
    await toastText(a, 'Đã thêm ngày vào lịch làm việc');
    await card.getByText(`${vn(off1)} – Nghỉ kiểm thử ${run}`).waitFor();
    // the same date again is refused by the server (409, shown in the dialog)
    step('admin added a day off on the Lịch làm việc screen');

    // ---- 2. Second day off from a CSV file: check, then import -------------------------------------------------------------------
    for (let y = Number(off1.slice(0, 4)); y < Number(off2.slice(0, 4)); y++) await card.getByRole('button', { name: 'Năm sau' }).click();
    const csv = path.join(os.tmpdir(), `lich-nghi-${run}.csv`);
    fs.writeFileSync(csv, `\uFEFFNgày,Tên ngày,Loại,Số giờ làm,Chỉ công ty hiện tại,Ghi chú\r\n${vn(off2)},Nghỉ tệp ${run},Nghỉ,,Không,E2E\r\n`);
    await card.getByRole('button', { name: 'Nhập từ tệp' }).click();
    d = a.getByRole('dialog', { name: /Nhập ngày nghỉ/ });
    await d.getByLabel('Tệp (.xlsx, .csv)').setInputFiles(csv);
    await d.getByRole('button', { name: 'Kiểm tra tệp' }).click();
    await d.getByText(/1 dòng hợp lệ/).waitFor();
    await shot(a, 'wh-01-import-check-desktop');
    await d.getByRole('button', { name: 'Nhập', exact: true }).click();
    await toastText(a, 'Đã nhập 1 ngày');
    await card.getByText(`${vn(off2)} – Nghỉ tệp ${run}`).waitFor();
    fs.rmSync(csv, { force: true });
    await shot(a, 'wh-02-settings-desktop', true);
    step('second day off imported from a CSV file (check → import)');

    // ---- 3. Workload and timesheet capacity drop -----------------------------------------------------------------------------
    const offsInWeek = [off1, off2].filter(x => x >= mon && x <= addDays(mon, 6) && weekday(x)).length;
    const expected = 40 - 8 * offsInWeek;
    const sheet = await api(eng.token, 'GET', '/api/work/time/week');
    assert(sheet.weekCapacity === expected, `timesheet week capacity ${expected} (got ${sheet.weekCapacity})`);
    await a.goto(`${BASE}/work-management?view=workload`);
    await a.getByText(/Đã trừ ngày nghỉ lễ/).waitFor();
    await a.getByText(/Chưa trừ ngày nghỉ phép cá nhân/).waitFor();
    await a.getByText(new RegExp(`Nghỉ: Nghỉ kiểm thử ${run}`)).waitFor();
    const row = a.getByRole('row').filter({ has: a.getByRole('rowheader', { name: new RegExp(engFull) }) });
    await row.getByText(`/${expected}`, { exact: true }).first().waitFor();
    const wl = await api(token, 'GET', `/api/work/workload?from=${mon}&to=${addDays(mon, 6)}&granularity=week&projectId=${project.id}`);
    assert(wl.people.find(p => p.userId === eng.id).totalCapacity === expected, `workload capacity ${expected}`);
    await shot(a, 'wh-03-workload-desktop', true);
    step(`workload: capacity of the week ${expected} h (was 40), the day off named, leave still not deducted`);

    // ---- 4. Calendar shows the day off -------------------------------------------------------------------------------------------
    await a.goto(`${BASE}/work-management?view=calendar`);
    await a.getByRole('button', { name: 'Tuần', exact: true }).click();
    const grid = a.getByRole('grid', { name: 'Lịch công việc' });
    await grid.getByRole('gridcell', { name: new RegExp(`${vn(off1)}.*Nghỉ: Nghỉ kiểm thử ${run}`) }).waitFor();
    await shot(a, 'wh-04-calendar-desktop');
    step('calendar (week) marks the day off');

    // ---- 5. Recurring rule "dời" lands on the next working day -------------------------------------------------------------------
    await a.goto(`${BASE}/work-management?view=recurring`);
    await a.getByRole('button', { name: 'Thêm lịch lặp' }).click();
    d = a.getByRole('dialog', { name: 'Thêm lịch lặp' });
    const ruleName = `Bảo dưỡng ${run}`;
    await d.getByLabel(/^Tên lịch lặp/).fill(ruleName);
    await pick(d, 'Dự án', project.projectCode);
    await d.getByLabel('Mẫu công việc').selectOption({ label: tplName });
    await d.getByLabel('Kiểu lặp').selectOption('DAILY');
    await d.getByLabel(/^Ngày bắt đầu/).fill(off2);
    await d.getByLabel(/^Số lần tối đa/).fill('1');
    await d.getByLabel(/^Tạo trước/).fill('14');
    await d.getByLabel('Nếu rơi vào ngày nghỉ').selectOption({ label: 'Dời sang ngày làm việc kế tiếp' });
    await shot(a, 'wh-05-rule-desktop');
    await d.getByRole('button', { name: 'Lưu lịch lặp' }).click();
    await toastText(a, 'Đã tạo lịch lặp');
    await a.getByRole('button', { name: `Tạo ngay các lần đến hạn của ${ruleName}` }).click();
    await toastText(a, 'Đã tạo 1 công việc');
    await a.getByText('Rơi vào ngày nghỉ: Dời sang ngày làm việc kế tiếp').first().waitFor();
    const rules = await api(token, 'GET', `/api/work/recurrences?projectId=${project.id}`);
    const rule = rules.find(r => r.ruleName === ruleName);
    let detail = await api(token, 'GET', `/api/work/recurrences/${rule.id}`);
    assert(detail.occurrences.length === 1 && detail.occurrences[0].occurrenceDate === off2 && detail.occurrences[0].taskDate === shiftTo,
      `occurrence ${off2} created for ${shiftTo} (got ${JSON.stringify(detail.occurrences)})`);
    const run2 = await call(token, 'POST', `/api/work/recurrences/${rule.id}/run`, {});
    detail = await api(token, 'GET', `/api/work/recurrences/${rule.id}`);
    assert(detail.occurrences.length === 1, `a second run creates nothing (${JSON.stringify(run2).slice(0, 120)})`);
    const tasks = await api(token, 'GET', `/api/work/tasks?projectId=${project.id}&search=${encodeURIComponent(`Bảo dưỡng máy ${run}`)}&pageSize=50`);
    assert(tasks.items.length === 1 && tasks.items[0].dueDate === shiftTo, `one task due ${shiftTo} (got ${JSON.stringify(tasks.items.map(t => t.dueDate))})`);
    await a.reload();
    await a.getByRole('button', { name: `Chi tiết ${ruleName}` }).click();
    d = a.getByRole('dialog', { name: ruleName });
    await d.getByText('(đã dời)').waitFor();
    await d.getByText(vn(shiftTo)).first().waitFor();
    await shot(a, 'wh-06-rule-detail-desktop');
    await d.getByRole('button', { name: 'Đóng' }).first().click();
    step(`recurring rule with "dời": occurrence ${off2} created once, its task due ${shiftTo}`);

    // ---- 6. Phone: engineer timesheet; administrator settings, calendar, workload -----------------------------------------------
    const mctx = await browser.newContext({ ...devices['iPhone 13'], ...ctxOpts });
    ctxs.push(mctx);
    const m = await mctx.newPage();
    watch(m, 'engineer');
    await login(m, engName, NEW_PASS);
    await m.goto(`${BASE}/work-management?view=timesheet`);
    const capLine = m.getByTestId('week-capacity');
    await capLine.getByText(`${expected} giờ`).waitFor();
    assert((await capLine.textContent()).includes(`Nghỉ kiểm thử ${run}`), 'timesheet names the day off');
    await noOverflow(m, 'timesheet');
    await shot(m, 'wh-07-timesheet-mobile', true);
    step(`engineer (phone): timesheet week capacity ${expected} h with the day off named; no overflow`);

    const actx = await browser.newContext({ ...devices['iPhone 13'], ...ctxOpts });
    ctxs.push(actx);
    const p = await actx.newPage();
    watch(p, 'admin-phone');
    await login(p, ADMIN, ADMIN_PASS);
    await p.goto(`${BASE}/work-management?view=settings`);
    await p.locator('#lich-lam-viec').getByRole('heading', { name: /Năm \d{4}/ }).waitFor();
    await p.locator('#lich-lam-viec').scrollIntoViewIfNeeded();
    await noOverflow(p, 'settings');
    await shot(p, 'wh-08-settings-mobile', true);
    await p.goto(`${BASE}/work-management?view=calendar`);
    await p.getByRole('list', { name: 'Lịch trình công việc' }).getByText(new RegExp(`Nghỉ: Nghỉ (kiểm thử|tệp) ${run}`)).first().waitFor();
    await noOverflow(p, 'calendar');
    await shot(p, 'wh-09-calendar-mobile', true);
    await p.goto(`${BASE}/work-management?view=workload`);
    await p.getByText(/Đã trừ ngày nghỉ lễ/).waitFor();
    await noOverflow(p, 'workload');
    await shot(p, 'wh-10-workload-mobile', true);
    step('administrator (phone): settings, calendar agenda with the day off, workload – no overflow');

    if (problems.length) throw new Error(`Problems:\n${problems.join('\n')}`);
    console.log('\nE2E work-holidays: PASSED');
  } catch (e) {
    console.error(`\nE2E work-holidays: FAILED\n${e.stack || e}`);
    if (problems.length) console.error(problems.join('\n'));
    process.exitCode = 1;
  } finally {
    for (const c of ctxs) await c.close().catch(() => {});
    await browser.close();
  }
})();
