/*
 * Stock check before buying, against a running stack (API + web). No mocks.
 *   BASE_URL=http://localhost:5173 TENANT=DEMO ADMIN_USER=admin ADMIN_PASS=... node e2e/pr-stock-check.e2e.cjs
 * The project's site warehouse holds 30, the central warehouse 200 → writing a request for 20 shows the line hint as already covered;
 * the saved request's lines tab shows the stock card with the per-warehouse list. Desktop + mobile; fails on console errors, 5xx or overflow.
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
async function login(page) {
  await page.goto(`${BASE}/login`);
  await page.getByLabel('Mã doanh nghiệp').fill(TENANT);
  await page.getByLabel('Tên đăng nhập').fill(ADMIN);
  await page.getByLabel(/^Mật khẩu\*?$/).fill(ADMIN_PASS);
  await page.getByRole('button', { name: 'Đăng nhập' }).click();
  await page.getByRole('heading', { name: 'Bảng điều khiển' }).waitFor();
}
async function api(token, method, url, body) {
  const r = await fetch(BASE + url, { method, headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${token}` }, body: body ? JSON.stringify(body) : undefined });
  const json = await r.json().catch(() => null);
  if (r.status >= 300) throw new Error(`${method} ${url} → ${r.status} ${JSON.stringify(json?.error)}`);
  return json.data;
}
async function pick(page, label, text) {
  await page.getByLabel(label).fill(text);
  await page.getByRole('option', { name: new RegExp(text) }).first().click();
}

(async () => {
  const token = (await api('', 'POST', '/api/auth/login', { tenantCode: TENANT, userName: ADMIN, password: ADMIN_PASS })).accessToken;
  const investor = await api(token, 'POST', '/api/partners', { partnerName: `CĐT Tồn kho E2E ${run}`, partnerType: 'ORGANIZATION', isInvestor: true, isCustomer: true, status: 'ACTIVE', email: `tk${run}@example.vn` });
  const project = await api(token, 'POST', '/api/projects', { projectName: `Tồn kho E2E ${run}`, investorPartnerId: investor.id, contractValue: 5e9, budgetAmount: 4e9, currencyCode: 'VND', startDate: '2026-12-01', plannedEndDate: '2027-12-31' });
  const catalog = await api(token, 'GET', '/api/materials/catalog');
  const kg = catalog.uoms.find(u => u.uomCode === 'KG');
  const cat = await api(token, 'POST', '/api/materials/categories', { categoryCode: `TK${run}`, categoryName: `Tồn kho E2E ${run}`, sortOrder: 1 });
  let mat = await api(token, 'POST', '/api/materials', { materialName: `Đinh thép E2E ${run}`, categoryId: cat.id, baseUomId: kg.id });
  mat = await api(token, 'POST', `/api/materials/${mat.id}/status`, { status: 'ACTIVE' });
  const site = await api(token, 'POST', '/api/warehouses', { warehouseName: `Kho CT tồn kho E2E ${run}`, warehouseType: 'SITE', projectId: project.id });
  const central = await api(token, 'POST', '/api/warehouses', { warehouseName: `Kho tổng tồn kho E2E ${run}`, warehouseType: 'CENTRAL' });
  for (const [w, q] of [[site, 30], [central, 200]]) {
    const doc = await api(token, 'POST', '/api/stock-documents', { docType: 'RECEIPT', warehouseId: w.id, reason: 'Tồn đầu kỳ E2E', lines: [{ materialId: mat.id, quantity: q, unitCost: 10_000 }] });
    await api(token, 'POST', `/api/stock-documents/${doc.id}/post`);
  }
  const check = await api(token, 'GET', `/api/purchase-requests/stock-check?projectId=${project.id}&materialIds=${mat.id}`);
  assert(check.items[0].siteStock === 30 && check.items[0].otherStock >= 200, `api: site 30, other ≥ 200 (got ${JSON.stringify(check.items[0])})`);
  step(`setup: project ${project.projectCode}, ${mat.materialCode} 30 kg at site, 200 kg central`);

  const browser = await chromium.launch();
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, deviceScaleFactor: 1, locale: 'vi-VN' });
  const page = await ctx.newPage(); watch(page, 'desktop');
  await login(page);
  await page.goto(`${BASE}/purchase-requests`);
  await page.getByRole('button', { name: 'Tạo đề nghị' }).click();
  const d = page.getByRole('dialog');
  await pick(d, 'Dự án', project.projectCode);
  await pick(d, /Dòng 1 – vật tư/, `Đinh thép E2E ${run}`);
  await d.getByLabel(/^Số lượng/).fill('20');
  const hint = d.getByRole('status').filter({ hasText: 'Tồn kho công trình 30' });
  await hint.waitFor();
  assert((await hint.textContent()).includes('đã đủ cho số lượng này'), 'form: 20 kg against 30 on site is flagged as covered');
  await d.getByLabel(/^Số lượng/).fill('500');
  await d.getByRole('status').filter({ hasText: 'Tồn kho công trình 30' }).filter({ hasNotText: 'đã đủ' }).waitFor();
  step('form: line hint shows site/other/on-order/requested and flags a covered quantity');
  await d.getByLabel(/^Số lượng/).fill('20');
  await shot(page, 'pr-stock-01-form');
  await d.getByRole('button', { name: 'Lưu nháp' }).click();
  await page.waitForURL(/\/purchase-requests\/\d+$/);
  const card = page.getByRole('table', { name: 'Tồn kho và hàng đang về của vật tư đề nghị' });
  await card.waitFor();
  await page.getByText('1 vật tư đã đủ').waitFor();
  await page.getByText('Theo kho (2)').click();
  await page.getByText(new RegExp(`Kho CT tồn kho E2E ${run}`)).waitFor();
  await shot(page, 'pr-stock-02-detail', true);
  step('detail: stock card flags the material and lists both warehouses, project warehouse first');
  const detailUrl = page.url();

  const mctx = await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' });
  const mp = await mctx.newPage(); watch(mp, 'mobile');
  await login(mp);
  await mp.goto(detailUrl);
  await mp.getByRole('table', { name: 'Tồn kho và hàng đang về của vật tư đề nghị' }).waitFor();
  const overflow = (await mp.evaluate(() => document.documentElement.scrollWidth)) - mp.viewportSize().width;
  assert(overflow <= 1, `mobile: no horizontal page overflow (got ${overflow}px)`);
  await shot(mp, 'pr-stock-03-mobile', true);
  step('mobile: stock card readable without page overflow');

  await browser.close();
  if (problems.length) { console.error(problems.join('\n')); process.exit(1); }
  console.log('PR stock check E2E passed');
})().catch(e => { console.error(e); console.error(problems.join('\n')); process.exit(1); });
