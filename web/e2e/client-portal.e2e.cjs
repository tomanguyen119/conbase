/*
 * S8 end-to-end flow (Client Portal – Cổng thông tin chủ đầu tư) against a running stack (API + web). No sample data is seeded: the run creates
 * its own investor, project, WBS, verified progress and document; every figure the investor sees is computed by the server.
 *   BASE_URL=http://localhost:5173 TENANT=DEMO ADMIN_USER=admin ADMIN_PASS=... node e2e/client-portal.e2e.cjs
 * Contractor (admin, UI, project tab "Cổng CĐT"): turns the portal on → creates an APPROVER account (temporary password shown once) →
 * publishes a design document → submits it for approval. Investor (UI): first login forces a password change and lands on /client →
 * overview shows confirmed vs planned progress and 1 approval → internal URLs redirect back, internal APIs answer 403 CLIENT_PORTAL_ONLY,
 * another project's id answers 404 → downloads the published version → wrong password refuses the decision, the right one approves it
 * with "Đã xác thực lại" in the history → assistant answers from published data only → asks a clarification that the contractor answers in
 * the UI. A VIEWER account cannot decide (403). Phone layout without horizontal overflow. Fails on console errors or unexpected 4xx/5xx.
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
const NEW_PASS = 'S8#Investor2026';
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
const iso = d => d.toISOString().slice(0, 10);
const addDays = n => { const d = new Date(); d.setUTCDate(d.getUTCDate() + n); return iso(d); };

async function fillLogin(page, user, pass) {
  await page.goto(`${BASE}/login`);
  await page.getByLabel('Mã doanh nghiệp').fill(TENANT);
  await page.getByLabel('Tên đăng nhập').fill(user);
  await page.getByLabel(/^Mật khẩu\*?$/).fill(pass);
  await page.getByRole('button', { name: 'Đăng nhập' }).click();
}
async function login(page, user, pass) {
  await fillLogin(page, user, pass);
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
async function activate(name, temp) {
  const t = await loginApi(name, temp);
  await api(t, 'POST', '/api/auth/change-password', { currentPassword: temp, newPassword: NEW_PASS });
  return loginApi(name, NEW_PASS);
}
async function user(token, name, fullName, roleCode, roles, companies) {
  const u = await api(token, 'POST', '/api/admin/users', { userName: name, fullName, email: `${name}@example.vn`, phone: null, password: 'Temp#Pass12345', userType: 'INTERNAL', partnerId: null, departmentId: null, hrOnlineEmployeeRef: null, companyIds: companies });
  await api(token, 'POST', `/api/admin/users/${u.id}/roles`, { roleId: roles.find(r => r.roleCode === roleCode).id, scopeType: 'TENANT', companyId: null, branchId: null, departmentId: null, projectId: null, validFrom: null, validTo: null });
  return activate(name, 'Temp#Pass12345');
}
async function approve(dirToken, instanceId) {
  const tasks = await api(dirToken, 'GET', '/api/workflow/tasks?pageSize=200');
  const t = tasks.items.find(x => x.instanceId === instanceId);
  assert(t, `director has a task for instance ${instanceId}`);
  await api(dirToken, 'POST', `/api/workflow/tasks/${t.taskId}/act`, { action: 'APPROVE', comment: 'Đồng ý (E2E)' });
}
async function uploadPdf(token, title, projectId) {
  const fd = new FormData();
  fd.append('File', new Blob([Buffer.from('%PDF-1.4\n1 0 obj<<>>endobj\ntrailer<<>>\n%%EOF\n')], { type: 'application/pdf' }), `${title}.pdf`);
  fd.append('Title', title);
  fd.append('Category', 'OTHER');
  if (projectId) fd.append('ProjectId', String(projectId));
  const r = await fetch(`${BASE}/api/documents`, { method: 'POST', headers: { Authorization: `Bearer ${token}` }, body: fd });
  const j = await r.json().catch(() => null);
  if (!r.ok) throw new Error(`upload ${title} → ${r.status} ${JSON.stringify(j?.error)}`);
  return j.data;
}
async function activeProject(token, dir, name, investorId, pm) {
  let p = await api(token, 'POST', '/api/projects', { projectName: name, investorPartnerId: investorId, contractValue: 40e9, budgetAmount: 32e9, currencyCode: 'VND', startDate: addDays(-30), plannedEndDate: addDays(300), projectManagerUserId: pm });
  await approve(dir, await api(token, 'POST', `/api/projects/${p.id}/submit-activation`));
  p = await api(token, 'GET', `/api/projects/${p.id}`);
  assert(p.status === 'ACTIVE', `${name} active`);
  return p;
}
async function noOverflow(p, where) {
  const overflow = (await p.evaluate(() => document.documentElement.scrollWidth)) - p.viewportSize().width;
  assert(overflow <= 1, `${where}: no horizontal overflow on mobile (got ${overflow}px)`);
}

(async () => {
  const browser = await chromium.launch();
  // ---- setup through the API (project activation, WBS and verified progress are covered by earlier E2E) ----------------------------
  const token = await loginApi(ADMIN, ADMIN_PASS);
  const me = await api(token, 'GET', '/api/auth/me');
  const roles = await api(token, 'GET', '/api/admin/roles');
  const companies = me.companies.map(c => c.id);
  const dir = await user(token, `gds8${run}`, 'Giám đốc S8 E2E', 'DIRECTOR', roles, companies);
  const eng = await user(token, `kts8${run}`, 'Kỹ sư S8 E2E', 'SITE_ENGINEER', roles, companies);
  const investor = await api(token, 'POST', '/api/partners', { partnerName: `CĐT S8 E2E ${run}`, partnerType: 'ORGANIZATION', isInvestor: true, isCustomer: true, status: 'ACTIVE', email: `cdts8${run}@example.vn` });
  const project = await activeProject(token, dir, `Trường học S8 E2E ${run}`, investor.id, me.userId);
  const other = await activeProject(token, dir, `Dự án khác S8 E2E ${run}`, investor.id, me.userId);
  // two leaf items: one 60 days long that started 30 days ago (planned ≈ 50 % today), one starting next month
  await api(token, 'POST', `/api/projects/${project.id}/wbs`, { parentId: null, wbsCode: 'A', wbsName: 'Phần móng', sortOrder: 1, plannedStart: addDays(-30), plannedEnd: addDays(29), weight: 1, responsibleUserId: null, isMilestone: false });
  await api(token, 'POST', `/api/projects/${project.id}/wbs`, { parentId: null, wbsCode: 'B', wbsName: 'Phần thân', sortOrder: 2, plannedStart: addDays(30), plannedEnd: addDays(120), weight: 1, responsibleUserId: null, isMilestone: false });
  const wbs = await api(token, 'GET', `/api/projects/${project.id}/wbs`);
  const a = wbs.items.find(i => i.wbsCode === 'A');
  const entry = await api(eng, 'POST', `/api/projects/${project.id}/progress`, { wbsItemId: a.id, progressPercent: 20, note: 'Đào đất hố móng (E2E)' });
  await api(eng, 'POST', `/api/progress-entries/${entry.id}/submit`);
  await api(token, 'POST', `/api/progress-entries/${entry.id}/verify`);
  const doc = await uploadPdf(token, `Ban ve kien truc S8 ${run}`, project.id);
  step(`setup: ${project.projectCode} (WBS A 20 % verified, B not started), other project ${other.projectCode}, document ${doc.documentNo}`);

  // ---- contractor: portal setting, investor account, publication, approval request (UI) -----------------------------------------
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, locale: 'vi-VN' });
  const page = await ctx.newPage();
  watch(page, 'contractor');
  await login(page, ADMIN, ADMIN_PASS);
  await page.goto(`${BASE}/projects/${project.id}?tab=client-portal`);
  await page.getByTestId('project-client-portal').waitFor();
  await page.getByText(/Cổng chủ đầu tư của dự án đang tắt/).waitFor();
  await page.getByLabel('Mở cổng thông tin cho chủ đầu tư').check();
  await page.getByRole('button', { name: 'Lưu cấu hình' }).click();
  await toastText(page, 'Đã lưu cấu hình cổng chủ đầu tư.');

  const clientUser = `cdt${run}`;
  await page.getByRole('button', { name: 'Tạo tài khoản' }).click();
  let d = page.getByRole('dialog');
  await d.getByLabel(/Tên đăng nhập/).fill(clientUser);
  await d.getByLabel(/Họ tên/).fill(`Đại diện CĐT ${run}`);
  await d.getByLabel(/Email/).fill(`${clientUser}@example.vn`);
  await d.getByLabel('Vai trò').selectOption('APPROVER');
  await d.getByRole('button', { name: 'Lưu' }).click();
  const tempBox = page.getByTestId('cpt-temp-password');
  await tempBox.waitFor();
  const temp = (await tempBox.getByLabel('Mật khẩu tạm thời').innerText()).trim();
  assert(temp.length >= 10, 'temporary password shown');
  await shot(page, 's8-1-account-created');
  await page.getByRole('button', { name: 'Đã ghi nhận' }).click();
  await page.getByTestId('cpt-accesses').getByText(clientUser).waitFor();
  step(`portal enabled; APPROVER account ${clientUser} created in the UI, temporary password shown once`);

  // a second, read-only account of the same investor (API)
  const viewerCreated = await api(token, 'POST', `/api/projects/${project.id}/client-portal/users`, { userName: `xem${clientUser}`, fullName: 'Người xem CĐT', email: `xem${clientUser}@example.vn`, accessRole: 'VIEWER', canViewFinance: false });
  const viewer = await activate(viewerCreated.userName, viewerCreated.temporaryPassword);

  const portalTab = page.getByTestId('project-client-portal');
  await portalTab.getByRole('tab', { name: /Nội dung công bố/ }).click();
  await page.getByRole('button', { name: 'Công bố' }).click();
  d = page.getByRole('dialog');
  await d.getByLabel('Tìm').fill(doc.documentNo);
  await d.getByTestId('cpt-candidates').getByText(doc.documentNo, { exact: false }).first().click();
  await d.getByLabel(/Nhóm tài liệu trên cổng/).selectOption('DESIGN');
  await d.getByLabel(/Tiêu đề hiển thị/).fill(`Bản vẽ kiến trúc ${run}`);
  await d.getByRole('button', { name: 'Công bố' }).click();
  await toastText(page, 'Đã công bố cho chủ đầu tư.');
  await page.getByTestId('cpt-publications').getByText(`Bản vẽ kiến trúc ${run}`).waitFor();
  const pub = (await api(token, 'GET', `/api/projects/${project.id}/client-portal/publications?itemType=DOCUMENT`)).items[0];
  assert(pub && pub.latestVersionNo === 1, 'publication pinned to version 1');

  await portalTab.getByRole('tab', { name: /^Phê duyệt/ }).click();
  await page.getByRole('button', { name: 'Trình phê duyệt' }).click();
  d = page.getByRole('dialog');
  await d.getByLabel(/Tiêu đề/).fill(`Phê duyệt bản vẽ kiến trúc ${run}`);
  await d.getByLabel('Hạn phản hồi').fill(addDays(7));
  await d.getByRole('button', { name: 'Trình' }).click();
  await d.getByText('Chọn ít nhất một tài liệu đã công bố.').waitFor();
  await d.getByLabel(new RegExp(`Bản vẽ kiến trúc ${run}`)).check();
  await d.getByRole('button', { name: 'Trình' }).click();
  await toastText(page, 'Đã trình chủ đầu tư phê duyệt.');
  const approval = (await api(token, 'GET', `/api/projects/${project.id}/client-portal/approvals`))[0];
  assert(approval.status === 'PENDING' && approval.documents === 1, 'approval pending with 1 document');
  await shot(page, 's8-2-contractor-approvals', true);
  step(`document published to the portal (version 1) and submitted for approval ${approval.approvalNo} – refused first without a document`);

  // ---- investor: first login, isolation ----------------------------------------------------------------------------------------
  const cctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, locale: 'vi-VN', acceptDownloads: true });
  const cp = await cctx.newPage();
  watch(cp, 'investor', ['403', '404', '422']);
  await fillLogin(cp, clientUser, temp);
  await cp.getByLabel('Mật khẩu hiện tại').fill(temp);
  await cp.getByLabel(/^Mật khẩu mới\*?$/).fill(NEW_PASS);
  await cp.getByLabel('Nhập lại mật khẩu mới').fill(NEW_PASS);
  await cp.getByRole('button', { name: /Đổi mật khẩu/ }).click();
  await toastText(cp, 'Đã đổi mật khẩu.');
  await cp.waitForURL(`${BASE}/login`);
  await fillLogin(cp, clientUser, NEW_PASS); // every session is revoked by the change: log in again with the new password
  await cp.waitForURL(new RegExp(`/client/projects/${project.id}$`), { timeout: 30000 });
  await cp.getByTestId('cpt-overview').waitFor();
  const actual = await cp.getByTestId('cpt-kpi-actual').innerText();
  const planned = await cp.getByTestId('cpt-kpi-planned').innerText();
  assert(/10\s*%/.test(actual), `confirmed progress = 20 % of A (weight 1 of 2) = 10 % (got ${actual})`);
  assert(/Chậm/.test(planned), `planned ahead of actual → "Chậm" (got ${planned})`);
  assert((await cp.getByTestId('cpt-kpi-approvals').innerText()).includes('1'), 'one approval waiting');
  await shot(cp, 's8-3-investor-overview', true);
  step(`investor: forced password change, login again → /client/projects/${project.id}; overview ${actual.replace(/\s+/g, ' ')} / ${planned.replace(/\s+/g, ' ')}; 1 approval waiting`);

  await cp.goto(`${BASE}/projects`);
  await cp.waitForURL(`${BASE}/client`);
  const ctoken = await loginApi(clientUser, NEW_PASS);
  const internal = await call(ctoken, 'GET', '/api/projects');
  assert(internal.status === 403 && internal.json?.error?.code === 'CLIENT_PORTAL_ONLY', `internal API refused (got ${internal.status} ${internal.json?.error?.code})`);
  const tamper = await call(ctoken, 'GET', `/api/client-portal/projects/${other.id}/overview`);
  assert(tamper.status === 404, `another project of the same investor, not granted → 404 (got ${tamper.status})`);
  const tamperDocs = await call(ctoken, 'GET', `/api/client-portal/projects/${other.id}/documents`);
  assert(tamperDocs.status === 404, `documents of a project not granted → 404 (got ${tamperDocs.status})`);
  await cp.goto(`${BASE}/client/projects/${other.id}`);
  await cp.getByText(/Không tìm thấy|không tồn tại/i).first().waitFor();
  step('isolation: internal URL redirects to /client, internal API 403 CLIENT_PORTAL_ONLY, other project id 404 (API and UI)');

  // ---- progress (Gantt) + document download ------------------------------------------------------------------------------------
  await cp.goto(`${BASE}/client/projects/${project.id}/progress`);
  const gantt = cp.getByTestId('cpt-gantt');
  await gantt.getByRole('img', { name: /A Phần móng: .*thực tế 20%/ }).waitFor();
  await gantt.getByRole('img', { name: /B Phần thân: .*Chưa bắt đầu/ }).waitFor();
  await gantt.getByRole('button', { name: 'Xem dạng bảng' }).click();
  await cp.getByTestId('cpt-progress-table').getByText('Phần móng').waitFor();
  await shot(cp, 's8-4-investor-progress', true);

  await cp.goto(`${BASE}/client/projects/${project.id}/documents`);
  const docs = cp.getByTestId('cpt-documents');
  await docs.getByText(`Bản vẽ kiến trúc ${run}`).waitFor();
  const [download] = await Promise.all([cp.waitForEvent('download'), docs.getByRole('button', { name: new RegExp(`Tải Bản vẽ kiến trúc ${run} phiên bản 1`) }).click()]);
  assert((await download.suggestedFilename()).endsWith('.pdf'), 'published PDF downloaded');
  step('progress Gantt shows confirmed vs planned per item (table view too); published version downloaded');

  // ---- approval with re-authentication -----------------------------------------------------------------------------------------
  const viewerTry = await call(viewer, 'POST', `/api/client-portal/projects/${project.id}/approvals/${approval.id}/decision`, { action: 'APPROVE', password: NEW_PASS });
  assert(viewerTry.status === 403, `VIEWER cannot decide (got ${viewerTry.status})`);
  await cp.goto(`${BASE}/client/projects/${project.id}/approvals`);
  await cp.getByTestId('cpt-approvals').getByText(`Phê duyệt bản vẽ kiến trúc ${run}`).click();
  await cp.getByRole('button', { name: 'Ra quyết định' }).click();
  d = cp.getByRole('dialog', { name: 'Quyết định phê duyệt' });
  await d.getByLabel(/Mật khẩu của bạn/).fill('Sai#Mat-khau-1');
  await d.getByRole('button', { name: 'Phê duyệt' }).click();
  await d.getByRole('alert').getByText('Mật khẩu không đúng. Quyết định chưa được ghi nhận.').waitFor();
  assert((await api(token, 'GET', `/api/projects/${project.id}/client-portal/approvals/${approval.id}`)).header.status === 'PENDING', 'still pending after a wrong password');
  await d.getByLabel(/Ý kiến/).fill('Đồng ý phương án kiến trúc (E2E).');
  await d.getByLabel(/Mật khẩu của bạn/).fill(NEW_PASS);
  await d.getByRole('button', { name: 'Phê duyệt' }).click();
  await toastText(cp, 'Đã ghi nhận quyết định: Đã phê duyệt.');
  const hist = cp.getByTestId('cpt-approval-history');
  await hist.getByText('Đã xác thực lại').waitFor();
  await shot(cp, 's8-5-investor-approved', true);
  await cp.keyboard.press('Escape');
  const decided = await api(token, 'GET', `/api/projects/${project.id}/client-portal/approvals/${approval.id}`);
  assert(decided.header.status === 'APPROVED' && decided.history.some(h => h.action === 'APPROVE' && h.reauthenticated), 'approved with re-authentication in the history');
  const audit = (await api(token, 'GET', `/api/admin/audit-logs?entityName=cpt.Approval&entityId=${approval.id}&pageSize=100`)).items.map(x => x.action);
  assert(audit.includes('CLIENT_REAUTH_FAILED') && audit.includes('CLIENT_APPROVE'), `audit has the failed re-auth and the approval (got ${audit.join(', ')})`);
  step('VIEWER refused (403); wrong password refused (still PENDING); approved with password → history "Đã xác thực lại", audit CLIENT_REAUTH_FAILED + CLIENT_APPROVE');

  // ---- assistant + clarification thread -------------------------------------------------------------------------------------------
  await cp.goto(`${BASE}/client/projects/${project.id}/assistant`);
  await cp.getByRole('button', { name: 'Hạng mục nào đang chậm?' }).click();
  const ans = cp.getByTestId('cpt-answer').first();
  await ans.getByText(/Phần móng/).first().waitFor();
  await cp.getByRole('textbox', { name: 'Câu hỏi' }).fill('Lợi nhuận và giá vốn của dự án là bao nhiêu?');
  await cp.getByRole('button', { name: 'Hỏi', exact: true }).click();
  const refused = cp.getByTestId('cpt-answer').first();
  await refused.getByText('Lợi nhuận và giá vốn của dự án là bao nhiêu?').waitFor();
  const refusedText = await refused.innerText();
  assert(refusedText.includes('Tôi có thể trả lời') && !/\d{1,3}(\.\d{3})+/.test(refusedText) && !/₫/.test(refusedText), `cost/profit question is outside the assistant's scope, no amounts (got ${refusedText})`);
  await shot(cp, 's8-6-investor-assistant', true);
  step('assistant: delayed item answered from published progress; cost/profit question gets no internal figures');

  await cp.goto(`${BASE}/client/projects/${project.id}/threads`);
  await cp.getByRole('button', { name: 'Tạo trao đổi' }).click();
  d = cp.getByRole('dialog');
  await d.getByLabel('Loại').selectOption('CLARIFICATION');
  await d.getByLabel(/Tiêu đề/).fill(`Làm rõ cao độ móng ${run}`);
  await d.getByLabel(/Nội dung/).fill('Đề nghị nhà thầu làm rõ cao độ đáy móng trục A.');
  await d.getByRole('button', { name: 'Gửi' }).click();
  await toastText(cp, 'Đã gửi cho nhà thầu.');
  await cp.getByTestId('cpt-thread').getByText('Chờ nhà thầu trả lời').waitFor();
  await cp.keyboard.press('Escape');

  await page.goto(`${BASE}/projects/${project.id}?tab=client-portal`);
  await page.getByTestId('project-client-portal').getByRole('tab', { name: /^Trao đổi/ }).click();
  await page.getByTestId('cpt-adm-threads').getByText(`Làm rõ cao độ móng ${run}`).click();
  d = page.getByRole('dialog');
  await d.getByLabel('Trả lời').fill('Cao độ đáy móng trục A là -1,800 theo bản vẽ KC-02.');
  await d.getByRole('button', { name: 'Gửi' }).click();
  await d.getByText('Đã trả lời').waitFor();
  await page.keyboard.press('Escape');
  await page.getByTestId('project-client-portal').getByRole('tab', { name: /^Lịch sử/ }).click();
  await page.getByTestId('cpt-activity').getByText('Phê duyệt').first().waitFor();

  await cp.reload();
  await cp.getByTestId('cpt-threads').getByText('Đã trả lời').waitFor();
  step('clarification from the investor answered by the contractor in the UI; activity log shows the approval');

  // ---- phone layout -----------------------------------------------------------------------------------------------------------
  const mctx = await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' });
  const mp = await mctx.newPage(); watch(mp, 'investor-mobile', ['403', '404']);
  await fillLogin(mp, clientUser, NEW_PASS);
  await mp.waitForURL(new RegExp(`/client/projects/${project.id}$`));
  await mp.getByTestId('cpt-overview').waitFor();
  await noOverflow(mp, 'client overview');
  await shot(mp, 's8-m1-investor-overview', true);
  await mp.goto(`${BASE}/client/projects/${project.id}/progress`);
  await mp.getByTestId('cpt-gantt').waitFor();
  await noOverflow(mp, 'client progress');
  await shot(mp, 's8-m2-investor-progress', true);
  step('phone: overview and Gantt without horizontal overflow');

  await browser.close();
  if (problems.length) { console.error('Problems:\n' + problems.join('\n')); process.exit(1); }
  console.log('S8 client portal E2E: all checks passed');
})().catch(async e => { console.error(e); if (problems.length) console.error('Problems:\n' + problems.join('\n')); process.exit(1); });
