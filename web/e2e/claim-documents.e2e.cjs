/*
 * Payment claim document checklist + contract reconciliation (V045) against a running stack (API + web). No mocks.
 *   BASE_URL=http://localhost:5173 TENANT=DEMO ADMIN_USER=admin ADMIN_PASS=... node e2e/claim-documents.e2e.cjs
 * Setup (API): active project, investor contract 30 m3 × 1,500,000 (VAT 10 %), two approved acceptances (20 m3, 5 m3), a draft claim for the first.
 * UI: the claim shows the 7-item checklist with the acceptance minutes satisfied → the request letter made required → submitting is refused
 * (missing document) → the letter ticked as received and linked to an uploaded document → a custom item added then removed → submitted.
 * After approval / certification (API) and an invoice below the accepted value (API), the reconciliation page opened from the contract shows the
 * figures, the invoice-amount difference and the unclaimed acceptance. Desktop + mobile; fails on console errors, unexpected 4xx, 5xx or overflow.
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
const NEW_PASS = 'Chungtu#E2E123456';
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
async function upload(token, title, projectId) {
  const fd = new FormData();
  fd.append('File', new Blob([Buffer.from('%PDF-1.4\n1 0 obj<<>>endobj\ntrailer<<>>\n%%EOF\n')], { type: 'application/pdf' }), 'de-nghi.pdf');
  fd.append('Title', title);
  fd.append('Category', 'OTHER');
  fd.append('ProjectId', String(projectId));
  const r = await fetch(`${BASE}/api/documents`, { method: 'POST', headers: { Authorization: `Bearer ${token}` }, body: fd });
  const j = await r.json().catch(() => null);
  if (!r.ok) throw new Error(`upload ${title} → ${r.status} ${JSON.stringify(j?.error)}`);
  return j.data;
}
const LETTER = 'Văn bản đề nghị thanh toán gửi chủ đầu tư';
const checklistItem = (page, title) => page.getByRole('list', { name: 'Danh mục chứng từ' }).getByRole('listitem').filter({ hasText: title });

(async () => {
  // ---- setup through the API (flows covered by the finance / AR invoice E2E) ------------------------------------------------
  const token = await loginApi(ADMIN, ADMIN_PASS);
  const roles = await api(token, 'GET', '/api/admin/roles');
  const me = await api(token, 'GET', '/api/auth/me');
  const companies = me.companies.map(c => c.id);
  const dir = await user(token, `gdct${run}`, 'Giám đốc E2E chứng từ', 'DIRECTOR', roles, companies);
  const acc = await user(token, `ktct${run}`, 'Kế toán E2E chứng từ', 'ACCOUNTANT', roles, companies);
  const investor = await api(token, 'POST', '/api/partners', { partnerName: `CĐT Chứng từ E2E ${run}`, partnerType: 'ORGANIZATION', taxCode: `04${run}99`, isInvestor: true, isCustomer: true, status: 'ACTIVE', email: `ct${run}@example.vn` });
  let project = await api(token, 'POST', '/api/projects', { projectName: `Hồ sơ chứng từ E2E ${run}`, investorPartnerId: investor.id, contractValue: 5e9, budgetAmount: 4e9, currencyCode: 'VND', startDate: '2026-12-01', plannedEndDate: '2027-12-31', projectManagerUserId: me.userId });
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
    contractType: 'INVESTOR', projectId: project.id, partnerId: investor.id, contractName: `Thi công móng – chứng từ E2E ${run}`, signedDate: '2026-11-10', currencyCode: 'VND',
    originalValue: 0, vatRate: 10, advancePercent: 0, retentionPercent: 0, warrantyMonths: 12, pricingType: 'UNIT_PRICE',
    lines: [{ boqItemId: a1.id, quantity: 30, unitPrice: 1_500_000 }],
    paymentTerms: [{ description: 'Thanh toán theo khối lượng nghiệm thu', termType: 'PROGRESS', percent: 100, dueDays: 30 }],
  });
  contract = await api(token, 'POST', `/api/contracts/${contract.id}/submit`);
  await approve(dir, contract.workflowInstanceId);
  const accepted = [];
  for (const qty of [20, 5]) {
    let a = await api(token, 'POST', '/api/acceptances', { acceptanceType: 'INVESTOR', projectId: project.id, contractId: contract.id, lines: [{ boqItemId: a1.id, quantity: qty, note: null }] });
    a = await api(token, 'POST', `/api/acceptances/${a.id}/submit`);
    await approve(dir, a.workflowInstanceId);
    accepted.push(a);
  }
  const claim = await api(token, 'POST', '/api/payment-claims', { contractId: contract.id, acceptanceIds: [accepted[0].id] });
  assert(claim.documents.length === 7 && claim.documentsMissing === 0, `claim seeded with 7 documents (got ${claim.documents.length})`);
  const doc = await upload(token, `Công văn đề nghị thanh toán đợt 1 E2E ${run}`, project.id);
  step(`setup: contract ${contract.contractNo}, claim ${claim.claimNo} (draft, 30,000,000), document ${doc.documentNo}`);

  const browser = await chromium.launch();
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, locale: 'vi-VN' });
  const page = await ctx.newPage(); watch(page, 'desktop');
  await login(page);

  // ---- checklist on the claim ------------------------------------------------------------------------------------------------
  await page.goto(`${BASE}/payment-claims/${claim.id}`);
  await page.getByRole('heading', { name: `Hồ sơ thanh toán ${claim.claimNo}` }).waitFor();
  const list = page.getByRole('list', { name: 'Danh mục chứng từ' });
  await list.waitFor();
  assert(await list.getByRole('listitem').count() === 7, 'checklist shows 7 items');
  await checklistItem(page, 'Biên bản nghiệm thu khối lượng hoàn thành').getByText(/Tự xác nhận: /).waitFor();
  await page.getByText('Đủ 1/7 chứng từ').waitFor();
  await checklistItem(page, LETTER).getByRole('button', { name: 'Đặt bắt buộc' }).click();
  await page.getByText(`Còn thiếu 1 chứng từ bắt buộc: ${LETTER}`).waitFor();
  await shot(page, 'cd-01-checklist', true);
  step('checklist: 7 items, acceptance minutes satisfied from the claim, request letter made required');

  expected.push(`POST /api/payment-claims/${claim.id}/submit 422`);
  await page.getByRole('button', { name: 'Trình duyệt' }).click();
  const confirm = page.getByRole('dialog', { name: 'Trình duyệt hồ sơ' });
  await confirm.getByText('còn thiếu 1 chứng từ bắt buộc').waitFor();
  await confirm.getByRole('button', { name: 'Trình duyệt' }).click();
  await confirm.getByRole('alert').filter({ hasText: 'Thiếu chứng từ bắt buộc' }).waitFor();
  await confirm.getByRole('button', { name: 'Hủy' }).click();
  assert((await api(token, 'GET', `/api/payment-claims/${claim.id}`)).status === 'DRAFT', 'claim still draft');
  step('submission refused while a required document is missing');

  await checklistItem(page, LETTER).getByRole('button', { name: 'Đã nhận' }).click();
  const recv = page.getByRole('dialog', { name: LETTER });
  await recv.getByRole('combobox', { name: 'Tài liệu lưu trữ' }).fill(doc.documentNo);
  await page.getByRole('option', { name: new RegExp(doc.documentNo) }).first().click();
  await recv.getByLabel('Ghi chú').fill('Bản gốc lưu phòng kế toán');
  await recv.getByRole('button', { name: 'Lưu' }).click();
  await recv.waitFor({ state: 'hidden' });
  await checklistItem(page, LETTER).getByRole('link', { name: doc.documentNo }).waitFor();
  await page.getByText('Đủ 2/7 chứng từ').waitFor();
  step(`request letter ticked as received and linked to ${doc.documentNo}`);

  await page.getByRole('button', { name: 'Thêm chứng từ' }).click();
  const add = page.getByRole('dialog', { name: 'Thêm chứng từ' });
  await add.getByLabel(/Tên chứng từ/).fill('Xác nhận khối lượng của tư vấn giám sát');
  await add.getByRole('button', { name: 'Thêm' }).click();
  await add.waitFor({ state: 'hidden' });
  await page.getByText('Còn thiếu 1 chứng từ bắt buộc: Xác nhận khối lượng của tư vấn giám sát').waitFor();
  await checklistItem(page, 'Xác nhận khối lượng của tư vấn giám sát').getByRole('button', { name: 'Bỏ Xác nhận khối lượng của tư vấn giám sát khỏi danh mục' }).click();
  await page.getByRole('dialog', { name: 'Bỏ chứng từ khỏi danh mục' }).getByRole('button', { name: 'Bỏ', exact: true }).click();
  await page.getByText('Đủ 2/7 chứng từ').waitFor();
  step('custom document added (required) then removed from the draft checklist');

  await page.getByRole('button', { name: 'Trình duyệt' }).click();
  await page.getByRole('dialog', { name: 'Trình duyệt hồ sơ' }).getByRole('button', { name: 'Trình duyệt' }).click();
  await page.getByRole('dialog', { name: 'Trình duyệt hồ sơ' }).waitFor({ state: 'hidden' });
  let c = await api(token, 'GET', `/api/payment-claims/${claim.id}`);
  assert(c.status === 'PENDING_APPROVAL', `claim submitted (got ${c.status})`);
  await page.getByRole('button', { name: 'Đặt bắt buộc' }).waitFor({ state: 'detached' });
  assert(await page.getByRole('button', { name: 'Thêm chứng từ' }).count() === 0, 'list frozen after submission');
  step('submitted once the required documents are in; the list is frozen afterwards');

  // ---- certification + an invoice below the accepted value (API) --------------------------------------------------------------
  await approve(dir, c.workflowInstanceId);
  c = await api(acc, 'POST', `/api/payment-claims/${claim.id}/certify`, { certifiedAmount: 33_000_000, certifiedDate: null });
  const invNo = `${run}1`.slice(-7);
  const inv = await api(acc, 'POST', '/api/ar-invoices', { projectId: project.id, partnerId: investor.id, contractId: contract.id, paymentClaimId: claim.id, invoiceSeries: '1C26TAA', invoiceNo: invNo, invoiceDate: new Date().toISOString().slice(0, 10), subtotalAmount: 27_000_000, vatAmount: 2_700_000, dueDate: null, description: 'Đợt 1 (E2E)' });
  await api(acc, 'POST', `/api/ar-invoices/${inv.id}/post`);
  step(`claim certified, invoice 1C26TAA/${invNo} posted at 27,000,000 (accepted 30,000,000)`);

  // ---- reconciliation from the contract --------------------------------------------------------------------------------------
  await page.goto(`${BASE}/contracts/${contract.id}`);
  await page.getByRole('heading', { level: 1 }).first().waitFor();
  await page.getByRole('tab', { name: /Thanh toán & quyết toán/ }).click();
  await page.getByRole('link', { name: 'Đối chiếu HĐ – nghiệm thu – hóa đơn' }).click();
  await page.getByRole('heading', { name: `Đối chiếu hợp đồng ${contract.contractNo}` }).waitFor();
  const issues = page.getByRole('list', { name: 'Danh sách chênh lệch' });
  await issues.getByText(`hóa đơn trước thuế 27.000.000 khác giá trị nghiệm thu 30.000.000`).waitFor();
  await issues.getByText('1 biên bản nghiệm thu đã duyệt chưa đưa vào hồ sơ thanh toán.').waitFor();
  const row = page.getByRole('table').getByRole('row').filter({ hasText: claim.claimNo });
  await row.getByText(`1C26TAA/${invNo}`).or(row.getByText(invNo)).first().waitFor();
  await row.getByText('-3.000.000').waitFor();
  await shot(page, 'cd-02-reconciliation', true);
  step('reconciliation: invoice-amount difference (−3,000,000), VAT difference and the unclaimed acceptance shown');

  await page.goto(`${BASE}/payment-claims/${claim.id}`);
  await checklistItem(page, 'Hóa đơn GTGT xuất cho chủ đầu tư').getByText(/Tự xác nhận: /).waitFor();
  step('the invoice item of the checklist is satisfied by the posted invoice');

  // ---- mobile --------------------------------------------------------------------------------------------------------------
  const mctx = await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' });
  const mp = await mctx.newPage(); watch(mp, 'mobile');
  await login(mp);
  for (const url of [`/payment-claims/${claim.id}`, `/contracts/${contract.id}/reconciliation`]) {
    await mp.goto(BASE + url);
    await mp.getByRole('heading', { level: 1 }).first().waitFor();
    await mp.waitForLoadState('networkidle');
    const overflow = (await mp.evaluate(() => document.documentElement.scrollWidth)) - mp.viewportSize().width;
    assert(overflow <= 1, `mobile ${url}: no horizontal overflow (got ${overflow}px)`);
  }
  await shot(mp, 'cd-03-mobile', true);
  step('mobile: claim and reconciliation without page overflow');

  await browser.close();
  if (expected.length) problems.push(`expected refusals not seen: ${expected.join(', ')}`);
  if (problems.length) { console.error(problems.join('\n')); process.exit(1); }
  console.log('CLAIM DOCUMENTS E2E PASSED');
})().catch(e => { console.error(e); console.error(problems.join('\n')); process.exit(1); });
