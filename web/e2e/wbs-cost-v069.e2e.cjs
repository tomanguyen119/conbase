/*
 * V069 against a running stack (API + web). No mocks.
 *   BASE_URL=http://localhost:5173 TENANT=DEMO ADMIN_USER=admin ADMIN_PASS=... node e2e/wbs-cost-v069.e2e.cjs
 * WBS tab: a group set to "does not receive cost" (badge, allocation to it refused) → drag and drop moves a branch → company code pattern with a live
 * example (the previous setting is restored) → finance tab: overheads spread by direct cost (preview 75 / 25 %, applied with a reason) → phone fits.
 * Test data stays (allocations are history).
 */
const { chromium, devices } = require('playwright');
const fs = require('fs');
const path = require('path');

const BASE = process.env.BASE_URL || 'http://localhost:5173';
const TENANT = process.env.TENANT || 'DEMO';
const ADMIN = process.env.ADMIN_USER || 'admin';
const ADMIN_PASS = process.env.ADMIN_PASS || 'Admin@123456';
const NEW_PASS = 'E2e#Strong-Pass-2026';
const OUT = process.env.SHOTS || path.join(__dirname, 'screenshots');
const run = Date.now().toString().slice(-6);
fs.mkdirSync(OUT, { recursive: true });

const problems = [];
const expected = [];
function watch(page, tag) {
  page.on('console', m => { if (m.type() === 'error' && !/status of 4\d\d/.test(m.text())) problems.push(`[${tag}] console: ${m.text()}`); });
  page.on('pageerror', e => problems.push(`[${tag}] pageerror: ${e.message}`));
  page.on('response', r => {
    if (r.status() >= 500) problems.push(`[${tag}] ${r.status()} ${r.url()}`);
    else if (r.status() >= 400 && r.url().includes('/api/')) {
      const key = `${r.request().method()} ${new URL(r.url()).pathname} ${r.status()}`;
      const i = expected.indexOf(key);
      if (i >= 0) expected.splice(i, 1); else problems.push(`[${tag}] unexpected ${key}`);
    }
  });
}
const step = s => console.log(`✔ ${s}`);
const shot = (p, name, full = false) => p.screenshot({ path: `${OUT}/${name}.png`, fullPage: full });
const assert = (c, msg) => { if (!c) throw new Error(`ASSERT: ${msg}`); };
async function login(page) {
  await page.goto(`${BASE}/login`);
  await page.getByLabel('Mã doanh nghiệp').fill(TENANT);
  await page.getByLabel('Tên đăng nhập').fill(ADMIN);
  await page.getByLabel(/^Mật khẩu\*?$/).fill(ADMIN_PASS);
  await page.getByRole('button', { name: 'Đăng nhập' }).click();
  await page.getByRole('heading', { name: 'Bảng điều khiển' }).waitFor();
}
async function toastText(page, text) { await page.getByRole('status').filter({ hasText: text }).first().waitFor({ timeout: 15000 }); }
async function call(token, method, url, body) {
  const r = await fetch(BASE + url, { method, headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${token}` }, body: body ? JSON.stringify(body) : undefined });
  return { status: r.status, json: await r.json().catch(() => null) };
}
async function api(token, method, url, body) {
  const { status, json } = await call(token, method, url, body);
  if (status >= 300) throw new Error(`${method} ${url} → ${status} ${JSON.stringify(json?.error)}`);
  return json.data;
}
const loginApi = async (user, pass) => (await api('', 'POST', '/api/auth/login', { tenantCode: TENANT, userName: user, password: pass })).accessToken;
async function act(dirToken, instanceId, action = 'APPROVE') {
  const tasks = await api(dirToken, 'GET', '/api/workflow/tasks?pageSize=200');
  const t = tasks.items.find(x => x.instanceId === instanceId);
  assert(t, `director has a task for instance ${instanceId}`);
  return call(dirToken, 'POST', `/api/workflow/tasks/${t.taskId}/act`, { action, comment: 'Ý kiến (E2E)' });
}
async function approve(dirToken, instanceId) {
  const r = await act(dirToken, instanceId);
  if (r.status >= 300) throw new Error(`approve ${instanceId} → ${r.status} ${JSON.stringify(r.json?.error)}`);
}
async function user(token, name, fullName, roleCode, roles, companies) {
  const u = await api(token, 'POST', '/api/admin/users', { userName: name, fullName, email: `${name}@example.vn`, phone: null, password: 'Temp#Pass12345', userType: 'INTERNAL', partnerId: null, departmentId: null, hrOnlineEmployeeRef: null, companyIds: companies });
  await api(token, 'POST', `/api/admin/users/${u.id}/roles`, { roleId: roles.find(r => r.roleCode === roleCode).id, scopeType: 'TENANT', companyId: null, branchId: null, departmentId: null, projectId: null, validFrom: null, validTo: null });
  const t = await loginApi(name, 'Temp#Pass12345');
  await api(t, 'POST', '/api/auth/change-password', { currentPassword: 'Temp#Pass12345', newPassword: NEW_PASS });
  return { ...u, token: await loginApi(name, NEW_PASS) };
}
async function vendor(token, name) {
  const tax = '0' + String(Math.floor(100_000_000 + Math.random() * 899_999_999));
  await api('', 'POST', '/api/public/vendor-registrations', { tenantCode: TENANT, companyName: name, taxCode: tax, email: `${tax}@example.vn`, vendorType: 'SUPPLIER', phone: '0900000000' });
  const reg = (await api(token, 'GET', `/api/vendors/registrations?search=${tax}`)).items[0];
  const ok = await api(token, 'POST', `/api/vendors/registrations/${reg.id}/approve`, { createPortalUser: true });
  return { partnerId: ok.partnerId };
}


(async () => {
  // ---- Setup through the API: project, WBS 01 (01.01) / 02 / 03, two direct invoices on 01.01 and 02, two overheads without WBS -----------------------
  const token = await loginApi(ADMIN, ADMIN_PASS);
  const meInfo = await api(token, 'GET', '/api/auth/me');
  const companies = meInfo.companies.map(c => c.id);
  const roles = await api(token, 'GET', '/api/admin/roles');
  const dir = await user(token, `gdpb${run}`, 'Giám đốc phân bổ E2E', 'DIRECTOR', roles, companies);
  const investor = await api(token, 'POST', '/api/partners', { partnerName: `CĐT phân bổ E2E ${run}`, partnerType: 'ORGANIZATION', isInvestor: true, isCustomer: true, status: 'ACTIVE', email: `cdtpb${run}@example.vn` });
  const project = await api(token, 'POST', '/api/projects', { projectName: `Phân bổ chung E2E ${run}`, investorPartnerId: investor.id, contractValue: 50e9, budgetAmount: 40e9,
    currencyCode: 'VND', startDate: '2026-01-01', plannedEndDate: '2027-12-31', projectManagerUserId: meInfo.userId });
  await approve(dir.token, await api(token, 'POST', `/api/projects/${project.id}/submit-activation`));
  const wbs = async (code, name, parentId = null) =>
    (await api(token, 'POST', `/api/projects/${project.id}/wbs`, { parentId, wbsCode: code, wbsName: name, weight: 1 })).items.find(i => i.wbsCode === code);
  const w1 = await wbs('01', 'Phần ngầm');
  const w11 = await wbs('01.01', 'Móng', w1.id);
  const w2 = await wbs('02', 'Phần thân');
  const w3 = await wbs('03', 'Hoàn thiện');
  const supplier = await vendor(token, `NCC phân bổ E2E ${run}`);
  const invoice = async (amount, text) => {
    const inv = await api(token, 'POST', '/api/ap-invoices', { partnerId: supplier.partnerId, projectId: project.id, poId: null, invoiceNo: `HD${run}${Math.floor(amount / 1000)}`,
      invoiceDate: new Date().toISOString().slice(0, 10), subtotalAmount: amount, vatAmount: 0, description: text });
    return api(token, 'POST', `/api/ap-invoices/${inv.id}/post`);
  };
  const split = (inv, wbsId) => api(token, 'POST', `/api/projects/${project.id}/cost-allocation`, { sourceType: 'AP_INVOICE', sourceId: inv.id, method: 'RATIO',
    reason: null, expectedVersionNo: null, lines: [{ wbsItemId: wbsId, costCodeId: null, basisValue: 100, note: null }] });
  await split(await invoice(6_000_000, 'Thi công móng'), w11.id);
  await split(await invoice(2_000_000, 'Thi công thân'), w2.id);
  const overhead = await invoice(1_000_000, 'Điện nước lán trại');
  await invoice(400_000, 'Bảo vệ công trường');
  const before = await api(token, 'GET', '/api/wbs-templates/settings');
  step(`setup: ${project.projectCode} WBS 01/01.01/02/03, chi phí trực tiếp 01.01 = 6tr, 02 = 2tr, 2 chi phí chung chưa phân bổ (1,4tr)`);

  const browser = await chromium.launch();
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, locale: 'vi-VN', deviceScaleFactor: 2 });
  const page = await ctx.newPage(); watch(page, 'desktop');
  await login(page);
  try {
    // ---- 1. WBS tab: "01" is a group that receives no cost ---------------------------------------------------------------------
    await page.goto(`${BASE}/projects/${project.id}?tab=progress`);
    await page.getByText('01.01 · Móng').waitFor();
    await page.getByRole('button', { name: 'Đặt 01 không nhận chi phí (nhóm)' }).click();
    await toastText(page, 'không nhận chi phí');
    await page.getByText('Không nhận chi phí').first().waitFor();
    await page.getByRole('button', { name: 'Cho 01 nhận chi phí' }).waitFor();
    step('WBS: đặt 01 không nhận chi phí → nhãn "Không nhận chi phí"');
    // allocation to the group is refused by the server
    const refused = await call(token, 'POST', `/api/projects/${project.id}/cost-allocation`, { sourceType: 'AP_INVOICE', sourceId: overhead.id, method: 'RATIO', reason: null,
      expectedVersionNo: null, lines: [{ wbsItemId: w1.id, costCodeId: null, basisValue: 100, note: null }] });
    assert(refused.status === 400, `allocation to a group refused (${refused.status})`);

    // ---- 2. drag and drop: 03 onto 02 → 03 becomes a child of 02 -----------------------------------------------------------------
    const row = code => page.locator('li', { hasText: `${code} · ` }).first();
    await row('03').dragTo(row('02'));
    await toastText(page, 'Đã chuyển 03 vào 02');
    const tree = await api(token, 'GET', `/api/projects/${project.id}/wbs`);
    const moved = tree.items.find(i => i.id === w3.id);
    assert(moved.parentId === w2.id && moved.level === 2, `03 is under 02 (${moved.parentId}, level ${moved.level})`);
    // and again under a leaf without progress reports
    await row('03').dragTo(row('01.01'));                    // 01.01 is a leaf without progress: allowed
    await toastText(page, 'Đã chuyển 03 vào 01.01');
    await shot(page, 'v069-wbs-dnd');
    // back to the top level through the drop zone shown below the tree while dragging
    await row('03').hover();
    await page.mouse.down();
    await page.mouse.move(400, 300, { steps: 5 });
    const zone = page.getByText('Thả vào đây để đưa 03 lên cấp gốc');
    await zone.waitFor();
    await zone.hover();
    await page.mouse.up();
    await toastText(page, 'Đã chuyển 03 lên cấp gốc');
    const back = (await api(token, 'GET', `/api/projects/${project.id}/wbs`)).items.find(i => i.id === w3.id);
    assert(back.parentId === null && back.level === 1, `03 back at the top (${back.parentId})`);
    step('kéo thả: 03 → dưới 02 → dưới 01.01 → về cấp gốc (cả nhánh, cấp tính lại)');

    // ---- 3. company code pattern ---------------------------------------------------------------------------------------------------
    await page.getByRole('toolbar', { name: 'Công cụ lập WBS' }).getByRole('button', { name: 'Mẫu mã' }).click();
    const dlg = page.getByRole('dialog', { name: 'Mẫu mã WBS của công ty' });
    await dlg.getByLabel('Mẫu mã').fill('{PROJECT}-GD{L1:00}-{L2:000}');
    await dlg.getByText('DA001-GD01-001').waitFor();
    await shot(page, 'v069-wbs-pattern');
    await dlg.getByRole('button', { name: 'Lưu' }).click();
    await toastText(page, 'Đã lưu mẫu mã WBS');
    const next = await api(token, 'GET', `/api/projects/${project.id}/wbs/next-code`);
    assert(next.code === `${project.projectCode}-GD01`, `next code by pattern (${next.code})`);
    // restore the company setting as it was
    const now = await api(token, 'GET', '/api/wbs-templates/settings');
    await api(token, 'PUT', '/api/wbs-templates/settings', { codePattern: before.codePattern, rowVersion: now.rowVersion });
    step(`mẫu mã công ty: gợi ý ${next.code}; đã trả lại cài đặt cũ`);

    // ---- 4. finance tab: spread the overheads by direct cost ----------------------------------------------------------------------
    await page.goto(`${BASE}/projects/${project.id}?tab=finance`);
    await page.getByRole('button', { name: 'Phân bổ chi phí chung' }).click();
    const sp = page.getByRole('dialog', { name: 'Phân bổ chi phí chung' });
    await sp.getByLabel('Cơ sở phân bổ').selectOption('DIRECT_COST');
    await sp.getByRole('button', { name: 'Xem trước' }).click();
    await sp.getByText('01.01 – Móng').waitFor();
    await sp.getByText('75%').waitFor();
    await sp.getByText('25%').waitFor();
    assert(await sp.getByText('Sẽ phân bổ').count() === 2, 'two overheads in the preview');
    await shot(page, 'v069-spread-preview');
    await sp.getByLabel(/Lý do/).fill('Chi phí chung tháng (E2E)');
    await sp.getByRole('button', { name: 'Phân bổ', exact: true }).click();
    await toastText(page, 'Đã phân bổ chi phí chung');
    await sp.getByText('Đã phân bổ 2 chứng từ.').waitFor();
    const bd = await api(token, 'GET', `/api/projects/${project.id}/cost-allocation/breakdown`);
    const at = id => bd.rows.filter(r => r.wbsItemId === id).reduce((s, r) => s + r.incurred, 0);
    assert(at(w11.id) === 7_050_000 && at(w2.id) === 2_350_000 && bd.unallocatedIncurred === 0, `spread 75/25 (${at(w11.id)}, ${at(w2.id)}, ${bd.unallocatedIncurred})`);
    await sp.getByRole('button', { name: 'Đóng' }).last().click();
    step('phân bổ chi phí chung theo chi phí trực tiếp: 1.050.000 → 01.01, 350.000 → 02; không còn chưa phân bổ');

    // ---- 5. phone: the spread dialog fits ---------------------------------------------------------------------------------------------
    const m = await browser.newPage({ ...devices['iPhone 13'], locale: 'vi-VN' }); watch(m, 'phone');
    await login(m);
    await m.goto(`${BASE}/projects/${project.id}?tab=finance`);
    await m.getByRole('button', { name: 'Phân bổ chi phí chung' }).click();
    const md = m.getByRole('dialog', { name: 'Phân bổ chi phí chung' });
    await md.getByLabel('Cơ sở phân bổ').selectOption('DIRECT_COST');
    await md.getByRole('button', { name: 'Xem trước' }).click();
    await m.getByText(/Không có chứng từ chi phí chưa phân bổ/).waitFor();
    const overflow = await m.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
    assert(overflow <= 1, `no horizontal scroll on the phone (${overflow}px)`);
    await shot(m, 'v069-phone-spread');
    step('điện thoại: hộp thoại phân bổ chi phí chung không tràn ngang');
  } finally {
    await browser.close();
  }
  if (problems.length) { console.error(problems.join('\n')); process.exit(1); }
  console.log('PASS');
})().catch(e => { console.error(e); process.exit(1); });
