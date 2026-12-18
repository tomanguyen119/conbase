/*
 * Contract liquidation minutes + tender results history (V046) against a running stack (API + web). No mocks.
 *   BASE_URL=http://localhost:5173 TENANT=DEMO ADMIN_USER=admin ADMIN_PASS=... node e2e/liquidation-tenders.e2e.cjs
 * Setup (API): active project, approved subcontract, draft final settlement; two tender packages with approved prices, one won, one lost to a competitor.
 * UI: contract → "Thanh toán & quyết toán" → "Biên bản thanh lý": place + representatives + terms → numbered; print page shows both parties (company = party A
 * on a subcontract), figures and signatures. Tenders → "Lịch sử kết quả": win rate 50 %, the lost package with the winner and the price gap, competitor stats;
 * a package shows its status history. Desktop + mobile; fails on console errors, unexpected 4xx, 5xx or overflow.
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
const NEW_PASS = 'Thanhly#E2E123456';
fs.mkdirSync(OUT, { recursive: true });

const problems = [];
/** 4xx answers the test provokes on purpose ("METHOD path status"), each allowed once; any other 4xx/5xx fails the run. */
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

(async () => {
  const token = await loginApi(ADMIN, ADMIN_PASS);
  const roles = await api(token, 'GET', '/api/admin/roles');
  const me = await api(token, 'GET', '/api/auth/me');
  const companies = me.companies.map(c => c.id);
  const dir = await user(token, `gdtl${run}`, 'Giám đốc E2E thanh lý', 'DIRECTOR', roles, companies);
  const investor = await api(token, 'POST', '/api/partners', { partnerName: `CĐT Thanh lý E2E ${run}`, partnerType: 'ORGANIZATION', taxCode: `05${run}99`, isInvestor: true, isCustomer: true, status: 'ACTIVE', email: `tl${run}@example.vn` });
  const sub = await api(token, 'POST', '/api/partners', { partnerName: `Thầu phụ Thanh lý E2E ${run}`, partnerType: 'ORGANIZATION', taxCode: `06${run}99`, isSubcontractor: true, status: 'ACTIVE', email: `tp${run}@example.vn`, address: '12 Lê Lợi, Q.1, TP.HCM', legalRepresentative: 'Trần Văn Bình' });
  let project = await api(token, 'POST', '/api/projects', { projectName: `Thanh lý E2E ${run}`, investorPartnerId: investor.id, contractValue: 5e9, budgetAmount: 4e9, currencyCode: 'VND', startDate: '2026-12-01', plannedEndDate: '2027-12-31', projectManagerUserId: me.userId });
  await approve(dir, await api(token, 'POST', `/api/projects/${project.id}/submit-activation`));
  project = await api(token, 'GET', `/api/projects/${project.id}`);
  const m3 = (await api(token, 'GET', '/api/materials/catalog')).uoms.find(u => u.uomCode === 'M3');
  let boq = await api(token, 'POST', '/api/boqs', { boqName: 'BOQ hợp đồng', boqType: 'CONTRACT', projectId: project.id, currencyCode: 'VND' });
  boq = await api(token, 'POST', `/api/boqs/${boq.id}/items`, { itemNo: 'A', itemType: 'SECTION', description: 'Phần móng', quantity: 0, unitPrice: 0, sortOrder: 1 });
  boq = await api(token, 'POST', `/api/boqs/${boq.id}/items`, { parentItemId: boq.items[0].id, itemNo: 'A.1', itemType: 'WORK', description: 'Bê tông móng M300', uomId: m3.id, quantity: 100, unitPrice: 2_000_000, sortOrder: 2 });
  await approve(dir, (await api(token, 'POST', `/api/boqs/${boq.id}/submit-review`, { note: null })).reviewInstanceId);
  boq = await api(token, 'GET', `/api/boqs/${boq.id}`);
  const a1 = boq.items.find(i => i.itemNo === 'A.1');
  let contract = await api(token, 'POST', '/api/contracts', {
    contractType: 'SUBCONTRACT', projectId: project.id, partnerId: sub.id, contractName: `Thi công móng – thầu phụ E2E ${run}`, signedDate: '2026-11-10', currencyCode: 'VND',
    originalValue: 0, vatRate: 10, advancePercent: 0, retentionPercent: 5, warrantyMonths: 12, pricingType: 'UNIT_PRICE',
    lines: [{ boqItemId: a1.id, quantity: 30, unitPrice: 1_200_000 }],
    paymentTerms: [{ description: 'Thanh toán theo khối lượng nghiệm thu', termType: 'PROGRESS', percent: 100, dueDays: 30 }],
  });
  contract = await api(token, 'POST', `/api/contracts/${contract.id}/submit`);
  await approve(dir, contract.workflowInstanceId);
  const settlement = await api(token, 'POST', `/api/contracts/${contract.id}/settlement`, { note: 'Quyết toán thầu phụ E2E' });
  step(`setup: subcontract ${contract.contractNo} with draft settlement`);

  // tenders: one won, one lost to "Nhà thầu Z" at a lower price
  const competitor = `Nhà thầu Z E2E ${run}`;
  const tenders = [];
  for (const [result, price] of [['WON', 9_000_000_000], ['LOST', 11_000_000_000]]) {
    let t = await api(token, 'POST', '/api/tenders', { packageName: `Gói thầu ${result === 'WON' ? 'trúng' : 'trượt'} E2E ${run}`, investorPartnerId: investor.id, estimatedValue: 12e9, plannedBudget: 0, bidSecurityAmount: 0, contractType: 'LUMP_SUM' });
    t = await api(token, 'POST', `/api/tenders/${t.id}/price-revisions`, { estimateId: null, bidPrice: price, discountPct: 0, reason: null });
    await approve(dir, t.revisions[0].workflowInstanceId);
    await api(token, 'POST', `/api/tenders/${t.id}/submit`);
    await api(token, 'POST', `/api/tenders/${t.id}/competitors`, { partnerId: null, competitorName: competitor, bidPrice: 10_000_000_000, technicalScore: null, rank: null, isWinner: result === 'LOST', note: null });
    t = await api(token, 'POST', `/api/tenders/${t.id}/result`, { result, resultDate: '2026-12-10', resultNote: result === 'LOST' ? 'Giá cao hơn đơn vị trúng' : null });
    tenders.push(t);
  }
  step(`setup: tenders ${tenders[0].packageCode} (won) and ${tenders[1].packageCode} (lost to ${competitor})`);

  const browser = await chromium.launch();
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, locale: 'vi-VN' });
  const page = await ctx.newPage(); watch(page, 'desktop');
  await login(page);

  // ---- liquidation minutes ---------------------------------------------------------------------------------------------------
  await page.goto(`${BASE}/contracts/${contract.id}`);
  await page.getByRole('heading', { level: 1 }).first().waitFor();
  await page.getByRole('tab', { name: /Thanh toán & quyết toán/ }).click();
  await page.getByRole('button', { name: 'Biên bản thanh lý', exact: true }).click();
  const dlg = page.getByRole('dialog', { name: 'Biên bản thanh lý hợp đồng' });
  const ours = dlg.getByRole('group', { name: /Bên A – Nhà thầu chính/ });
  const theirs = dlg.getByRole('group', { name: /Bên B – Nhà thầu phụ/ });
  await theirs.getByLabel('Họ tên').waitFor();
  assert(await theirs.getByLabel('Họ tên').inputValue() === 'Trần Văn Bình', 'partner representative prefilled from the partner record');
  await dlg.getByLabel('Địa điểm ký').fill('Văn phòng công trường');
  await ours.getByLabel('Họ tên').fill('Nguyễn Văn An');
  await ours.getByLabel('Chức vụ').fill('Giám đốc');
  await theirs.getByLabel('Chức vụ').fill('Giám đốc');
  await dlg.getByLabel('Nội dung thỏa thuận khác').fill('Bên B bàn giao hồ sơ hoàn công trong 15 ngày.');
  await shot(page, 'lt-01-dialog');
  await dlg.getByRole('button', { name: 'Lưu' }).click();
  await dlg.waitFor({ state: 'hidden' });
  const saved = await api(token, 'GET', `/api/settlements/${settlement.id}/liquidation`);
  assert(saved.liquidationNo && saved.ownerRepName === 'Nguyễn Văn An', `minutes numbered and saved (got ${saved.liquidationNo})`);
  step(`liquidation minutes ${saved.liquidationNo}: place, representatives and terms saved`);

  const [print] = await Promise.all([ctx.waitForEvent('page'), page.getByRole('button', { name: 'In biên bản thanh lý' }).click()]);
  watch(print, 'print');
  await print.getByRole('heading', { name: 'Biên bản thanh lý hợp đồng' }).waitFor();
  await print.getByText(`Số: ${saved.liquidationNo}`).waitFor();
  await print.getByText('BÊN A (Nhà thầu chính):').waitFor();
  await print.getByText(`BÊN B (Nhà thầu phụ):`).waitFor();
  await print.getByText('Bên B bàn giao hồ sơ hoàn công trong 15 ngày.').waitFor();
  await print.getByText('(dự thảo – quyết toán chưa được duyệt)').waitFor();
  await print.getByText('12 Lê Lợi, Q.1, TP.HCM').first().waitFor();
  await shot(print, 'lt-02-print', true);
  await print.close();
  step('print: parties (company = party A on a subcontract), figures, terms and draft mark');

  // ---- tender results ---------------------------------------------------------------------------------------------------------
  await page.goto(`${BASE}/tenders`);
  await page.getByRole('link', { name: 'Lịch sử kết quả' }).click();
  await page.getByRole('heading', { name: 'Lịch sử kết quả đấu thầu' }).waitFor();
  await page.getByLabel('Chủ đầu tư / bên mời thầu').fill(`CĐT Thanh lý E2E ${run}`);
  await page.getByRole('option', { name: new RegExp(`CĐT Thanh lý E2E ${run}`) }).first().click();
  await page.getByRole('button', { name: 'Xem' }).click();
  const table = page.getByRole('table', { name: 'Kết quả các gói thầu' });
  await table.getByRole('row').filter({ hasText: tenders[1].packageCode }).getByText('Cao hơn 10% so với đơn vị trúng').waitFor();
  await table.getByRole('row').filter({ hasText: tenders[0].packageCode }).getByText('Công ty').waitFor();
  await page.getByText('1 trúng / 2 có kết quả').waitFor();
  const comp = page.getByRole('table', { name: 'Thống kê đối thủ' }).getByRole('row').filter({ hasText: competitor });
  await comp.waitFor();
  await shot(page, 'lt-03-results', true);
  step('results history: 1 won / 2, lost package +10 % above the winner, competitor statistics');

  await table.getByRole('link', { name: tenders[1].packageCode }).click();
  const hist = page.getByRole('list', { name: 'Diễn biến gói thầu' });
  await hist.getByText('Tạo gói thầu').waitFor();
  await hist.getByText('Đã nộp thầu → Trượt thầu').waitFor();
  await hist.getByText('Giá cao hơn đơn vị trúng').waitFor();
  assert(await hist.getByRole('listitem').count() === 5, 'five status changes');
  step('package history: created → price approval → price approved → bid submitted → lost');

  // ---- mobile --------------------------------------------------------------------------------------------------------------
  const mctx = await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' });
  const mp = await mctx.newPage(); watch(mp, 'mobile');
  await login(mp);
  for (const url of ['/tenders/results', `/tenders/${tenders[1].id}`]) {
    await mp.goto(BASE + url);
    await mp.getByRole('heading', { level: 1 }).first().waitFor();
    await mp.waitForLoadState('networkidle');
    // a mobile layout viewport widens to fit wide content (innerWidth grows), so compare with the device width
    const overflow = await mp.evaluate(() => document.documentElement.scrollWidth) - mp.viewportSize().width;
    assert(overflow <= 1, `mobile ${url}: no horizontal overflow (got ${overflow}px)`);
  }
  await shot(mp, 'lt-04-mobile', true);
  step('mobile: results and package without page overflow');

  await browser.close();
  if (expected.length) problems.push(`expected refusals not seen: ${expected.join(', ')}`);
  if (problems.length) { console.error(problems.join('\n')); process.exit(1); }
  console.log('LIQUIDATION & TENDER RESULTS E2E PASSED');
})().catch(e => { console.error(e); console.error(problems.join('\n')); process.exit(1); });
