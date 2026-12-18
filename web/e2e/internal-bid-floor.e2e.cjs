/*
 * Dự toán nội bộ từ dự toán hợp đồng (lãi kế hoạch, chi phí mục tiêu) và giá sàn nội bộ / chiết khấu thương mại của kịch bản dự thầu (docs/19, giai đoạn 6).
 * Real stack, no mocks. All data created here is test data marked "E2E" – not real norms, prices or legal rates.
 *   BASE_URL=http://localhost:5173 TENANT=DEMO ADMIN_USER=admin ADMIN_PASS=... node e2e/internal-bid-floor.e2e.cjs
 */
const { chromium } = require('playwright');
const fs = require('fs');
const path = require('path');

const BASE = process.env.BASE_URL || 'http://localhost:5173';
const TENANT = process.env.TENANT || 'DEMO';
const ADMIN = process.env.ADMIN_USER || 'admin';
const ADMIN_PASS = process.env.ADMIN_PASS || 'Admin@123456';
const NEW_PASS = 'GiaSan#E2E12345';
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

async function approve(dirToken, instanceId) {
  const tasks = await api(dirToken, 'GET', '/api/workflow/tasks?pageSize=200');
  const t = tasks.items.find(x => x.instanceId === instanceId);
  assert(t, `director has a task for instance ${instanceId}`);
  await api(dirToken, 'POST', `/api/workflow/tasks/${t.taskId}/act`, { action: 'APPROVE', comment: 'Đồng ý (E2E)' });
}
(async () => {
  const token = await loginApi(ADMIN, ADMIN_PASS);
  const s = Date.now().toString().slice(-6);
  const me = await api(token, 'GET', '/api/auth/me');
  const projects = await api(token, 'GET', '/api/projects?pageSize=50');
  const project = projects.items.find(p => p.status === 'ACTIVE') ?? projects.items[0];
  const uom = (await api(token, 'GET', '/api/materials/catalog')).uoms.find(u => u.uomCode.toUpperCase() === 'M3');
  const line = (key, no, type, desc, qty, price, sort, parentKey = null) => ({ id: null, key, parentItemId: null, parentKey, itemNo: no, itemType: type, description: desc,
    specification: null, uomId: type === 'WORK' ? uom.id : null, quantity: qty, unitPrice: price, materialId: null, costCodeId: null, sortOrder: sort, wbsItemId: null, workCode: null, note: null });

  // ---- contract estimate (2 lines = 130.000.000) and an internal dossier --------------------------------------------------------
  const contract = await api(token, 'POST', '/api/estimate-files', { fileName: `E2E dự toán hợp đồng ${s}`, fileType: 'CONTRACT', projectId: project.id, tenderPackageId: null, currencyCode: 'VND' });
  const cBoq = contract.versions[0].boqId;
  const sh = await api(token, 'GET', `/api/boqs/${cBoq}/sheet`);
  await api(token, 'POST', `/api/boqs/${cBoq}/items/batch`, { baseRevision: sh.contentRevision, deletes: [], upserts: [
    line('s1', '1', 'SECTION', 'Phần móng E2E', 0, 0, 1), line('w1', '1.1', 'WORK', 'Bê tông móng E2E', 100, 1_000_000, 2, 's1'),
    line('w2', '1.2', 'WORK', 'Xây tường E2E', 60, 500_000, 3, 's1')] });
  const internal = await api(token, 'POST', '/api/estimate-files', { fileName: `E2E dự toán nội bộ ${s}`, fileType: 'INTERNAL', projectId: project.id, tenderPackageId: null, currencyCode: 'VND' });
  step(`API: dự toán hợp đồng ${contract.fileNo} (130.000.000), hồ sơ nội bộ ${internal.fileNo}`);

  const browser = await chromium.launch();
  const ctx = await browser.newContext({ viewport: { width: 1366, height: 900 }, locale: 'vi-VN' });
  const page = await ctx.newPage();
  watch(page, 'desktop');
  try {
    await login(page);

    // ---- internal estimate from the contract estimate ---------------------------------------------------------------------------
    await page.goto(`${BASE}/estimate-files/${internal.id}`);
    await page.getByRole('button', { name: 'Thêm phương án' }).click();
    const dlg = page.getByRole('dialog', { name: 'Thêm phương án' });
    const from = dlg.getByLabel('Sao chép từ');
    await from.locator(`option[value="c:${cBoq}"]`).waitFor({ state: 'attached' });
    await from.selectOption(`c:${cBoq}`);
    await dlg.getByText(/Dự toán hợp đồng không bị thay đổi/).waitFor();
    await page.screenshot({ path: path.join(OUT, 'internal-01-from-contract.png') });
    await dlg.getByRole('button', { name: 'Tạo phương án' }).click();
    await dlg.waitFor({ state: 'hidden' });
    const file = await api(token, 'GET', `/api/estimate-files/${internal.id}`);
    const nb = file.versions.find(v => v.variantCode === 'B');
    assert(nb && nb.totalAmount === 130_000_000, `variant B copied from the contract (${nb?.totalAmount})`);
    step('UI: thêm phương án B sao chép từ dự toán hợp đồng');

    // internal re-pricing: concrete 900.000 → margin 10.000.000
    const own = await api(token, 'GET', `/api/boqs/${nb.boqId}/sheet`);
    const concrete = own.rows.find(r => r.itemNo === '1.1');
    await api(token, 'POST', `/api/boqs/${nb.boqId}/items/batch`, { baseRevision: own.contentRevision, deletes: [], upserts: [
      { ...line(null, '1.1', 'WORK', concrete.description, 100, 900_000, concrete.sortOrder), id: concrete.id, parentItemId: concrete.parentItemId }] });
    await page.reload();
    await page.getByRole('button', { name: 'Lãi kế hoạch' }).last().click();
    await page.getByRole('heading', { name: new RegExp(`^Lãi kế hoạch – ${nb.boqNo}`) }).waitFor();
    await page.getByText('10.000.000').first().waitFor();
    assert(await page.getByText('7,7%').count() > 0, 'margin % = 10 / 130');
    const crumbs = page.getByRole('navigation', { name: 'Breadcrumb' });
    assert((await crumbs.textContent()).includes('Lãi kế hoạch'), 'breadcrumb shows the page');
    await page.getByLabel('Chi phí mục tiêu').fill('115000000');
    await page.getByRole('button', { name: 'Lưu' }).click();
    await page.getByText(/vượt mục tiêu 5.000.000/).waitFor();
    await page.getByLabel('Chi phí mục tiêu').fill('125000000');
    await page.getByRole('button', { name: 'Lưu' }).click();
    await page.getByText(/Dự toán nội bộ trong mục tiêu \(còn 5.000.000/).waitFor();
    await page.screenshot({ path: path.join(OUT, 'internal-02-margin.png'), fullPage: true });
    const cAfter = await api(token, 'GET', `/api/boqs/${cBoq}/sheet`);
    assert(cAfter.totalAmount === 130_000_000, 'the contract estimate is unchanged');
    step('UI: lãi kế hoạch 10.000.000 (7,7%), mục tiêu 115 tr → cảnh báo vượt 5 tr; mục tiêu 125 tr → trong mục tiêu; dự toán HĐ không đổi');

    // ---- tender: scenario with a commercial discount; floor requested by QS, approved by the admin ---------------------------------
    const investor = await api(token, 'POST', '/api/partners', { partnerName: `CĐT giá sàn E2E ${s}`, partnerType: 'ORGANIZATION', isInvestor: true, isCustomer: true, status: 'ACTIVE', email: `cdtgs${s}@example.vn` });
    const tender = await api(token, 'POST', '/api/tenders', { packageName: `Gói thầu giá sàn E2E ${s}`, investorPartnerId: investor.id, estimatedValue: 5_000_000_000, plannedBudget: 0,
      bidSecurityAmount: 0, submissionDeadline: new Date(Date.now() + 20 * 86_400_000).toISOString(), contractType: 'LUMP_SUM' });
    const sc = await api(token, 'POST', `/api/tenders/${tender.id}/pricing-scenarios`, { scenarioName: 'Cạnh tranh E2E', scenarioType: 'COMPETITIVE', estimateId: null,
      lines: [{ component: 'MATERIAL', amount: 4_000_000_000, note: 'Số liệu thử nghiệm' }], companyOverheadPct: 0, contingencyPct: 0, insurancePct: 0, profitPct: 10, vatPct: 8,
      commercialDiscountPct: 3, note: null });
    assert(sc.figures.bidPrice === 4_609_440_000, `bid price after 3% discount (${sc.figures.bidPrice})`);
    const roles = await api(token, 'GET', '/api/admin/roles');
    const qsName = `qsgs${s}`;
    const qsUser = await api(token, 'POST', '/api/admin/users', { userName: qsName, fullName: 'QS giá sàn E2E', email: `${qsName}@example.vn`, phone: null, password: 'Temp#Pass12345',
      userType: 'INTERNAL', partnerId: null, departmentId: null, hrOnlineEmployeeRef: null, companyIds: me.companies.map(c => c.id) });
    await api(token, 'POST', `/api/admin/users/${qsUser.id}/roles`, { roleId: roles.find(r => r.roleCode === 'QS').id, scopeType: 'TENANT', companyId: null, branchId: null,
      departmentId: null, projectId: null, validFrom: null, validTo: null });
    await api(await loginApi(qsName, 'Temp#Pass12345'), 'POST', '/api/auth/change-password', { currentPassword: 'Temp#Pass12345', newPassword: NEW_PASS });
    const qs = await loginApi(qsName, NEW_PASS);
    // the approver must exist when the request is submitted: the workflow assigns its tasks at that moment
    const dirName = `gdgs${s}`;
    const dirUser = await api(token, 'POST', '/api/admin/users', { userName: dirName, fullName: 'Giám đốc giá sàn E2E', email: `${dirName}@example.vn`, phone: null, password: 'Temp#Pass12345',
      userType: 'INTERNAL', partnerId: null, departmentId: null, hrOnlineEmployeeRef: null, companyIds: me.companies.map(c => c.id) });
    await api(token, 'POST', `/api/admin/users/${dirUser.id}/roles`, { roleId: roles.find(r => r.roleCode === 'DIRECTOR').id, scopeType: 'TENANT', companyId: null, branchId: null,
      departmentId: null, projectId: null, validFrom: null, validTo: null });
    await api(await loginApi(dirName, 'Temp#Pass12345'), 'POST', '/api/auth/change-password', { currentPassword: 'Temp#Pass12345', newPassword: NEW_PASS });
    const dir = await loginApi(dirName, NEW_PASS);
    const floorReq = await api(qs, 'POST', `/api/tenders/${tender.id}/bid-floor`, { amount: 4_700_000_000, basis: 'Giá thành nội bộ + chi phí chung tối thiểu (thử nghiệm)', scenarioId: sc.id });
    // V081: no direct approval endpoint – the floor goes through the BID_FLOOR approval workflow
    const direct = await call(qs, 'POST', `/api/bid-floors/${floorReq.pending.id}/approve`, { note: null, rowVersion: floorReq.pending.rowVersion });
    assert(direct.status === 404, `no direct approval endpoint (${direct.status})`);
    assert(floorReq.pending.workflowInstanceId, 'the floor request has an approval workflow');

    await page.goto(`${BASE}/tenders/${tender.id}`);
    await page.getByRole('tab', { name: 'Kịch bản giá' }).click();
    const floorCard = page.getByTestId('bid-floor');
    await floorCard.getByText('Chờ duyệt').first().waitFor();
    await page.getByText('Chiết khấu thương mại 3%').waitFor();
    await floorCard.getByText(/Đang chờ duyệt theo quy trình phê duyệt/).waitFor();
    assert(await floorCard.getByRole('button', { name: 'Duyệt' }).count() === 0, 'no approve button on the tender page');
    await approve(dir, floorReq.pending.workflowInstanceId);
    await page.reload();
    await page.getByRole('tab', { name: 'Kịch bản giá' }).click();
    await floorCard.getByText('Đã duyệt').first().waitFor();
    await page.getByText(/không trình được nếu chưa có ngoại lệ/).waitFor();
    await page.screenshot({ path: path.join(OUT, 'internal-03-bid-floor.png'), fullPage: true });
    const refused = await call(token, 'POST', `/api/pricing-scenarios/${sc.id}/propose-price`, { discountPct: 0, reason: null });
    assert(refused.status === 422 && refused.body.error.code === 'BID_BELOW_FLOOR', `propose below the floor refused (${refused.status})`);
    step('UI: QS đề xuất giá sàn 4.700.000.000, giám đốc duyệt trong quy trình BID_FLOOR; kịch bản 4.609.440.000 (chiết khấu 3%) bị cảnh báo đỏ, trình giá bị chặn BID_BELOW_FLOOR');

    // admin asks for an exception: own request cannot be approved by the same person
    await floorCard.getByRole('button', { name: 'Đề nghị ngoại lệ' }).click();
    const ex = page.getByRole('dialog', { name: 'Đề nghị ngoại lệ giá sàn' });
    await ex.getByLabel(/Giá thấp nhất được phép/).fill('4600000000');
    await ex.getByLabel(/Lý do ngoại lệ/).fill('Chủ đầu tư chiến lược (thử nghiệm E2E)');
    await ex.getByRole('button', { name: 'Gửi đề xuất' }).click();
    await ex.waitFor({ state: 'hidden' });
    await floorCard.getByText(/Đang chờ duyệt theo quy trình phê duyệt/).waitFor();
    assert(await floorCard.getByRole('button', { name: 'Duyệt' }).count() === 0, 'the requester sees no approve button');
    await floorCard.getByRole('button', { name: 'Hủy đề xuất' }).waitFor();
    step('UI: admin đề nghị ngoại lệ 4.600.000.000 – chờ quy trình, không tự duyệt được, chỉ hủy được');

    // ---- mobile ------------------------------------------------------------------------------------------------------------------
    const m = await browser.newContext({ viewport: { width: 390, height: 844 }, locale: 'vi-VN', isMobile: true, hasTouch: true });
    const mp = await m.newPage();
    watch(mp, 'mobile');
    await mp.goto(`${BASE}/login`);
    await mp.getByLabel('Mã doanh nghiệp').fill(TENANT);
    await mp.getByLabel('Tên đăng nhập').fill(ADMIN);
    await mp.getByLabel(/^Mật khẩu\*?$/).fill(ADMIN_PASS);
    await mp.getByRole('button', { name: 'Đăng nhập' }).click();
    await mp.getByRole('heading', { name: 'Bảng điều khiển' }).first().waitFor({ timeout: 20000 });
    await mp.goto(`${BASE}/boqs/${nb.boqId}/contract-margin`);
    await mp.getByRole('heading', { name: new RegExp('^Lãi kế hoạch') }).waitFor();
    await noOverflow(mp, 'margin page (mobile)');
    await mp.goto(`${BASE}/tenders/${tender.id}`);
    await mp.getByRole('tab', { name: 'Kịch bản giá' }).click();
    await mp.getByTestId('bid-floor').waitFor();
    await noOverflow(mp, 'pricing tab (mobile)');
    await mp.screenshot({ path: path.join(OUT, 'internal-04-mobile.png'), fullPage: true });
    await m.close();
    step('mobile: trang lãi kế hoạch và tab kịch bản giá không tràn ngang');

    assert(problems.length === 0, `browser problems:\n${problems.join('\n')}`);
    console.log('\nE2E internal estimate / bid floor: OK');
  } catch (e) {
    await page.screenshot({ path: path.join(OUT, 'internal-FAIL.png'), fullPage: true }).catch(() => {});
    console.error(e);
    if (problems.length) console.error(problems.join('\n'));
    process.exitCode = 1;
  } finally {
    await browser.close();
  }
})();
