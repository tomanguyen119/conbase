/*
 * Báo cáo dự toán: tổng hợp kinh phí, dự toán chi tiết, tổng hợp tài nguyên, xuất Excel / PDF từ máy chủ (docs/19, giai đoạn 5). Real stack, no mocks.
 * All data created here is test data marked "E2E" – not real norms, prices or legal rates.
 *   BASE_URL=http://localhost:5173 TENANT=DEMO ADMIN_USER=admin ADMIN_PASS=... node e2e/estimate-report.e2e.cjs
 */
const { chromium } = require('playwright');
const fs = require('fs');
const path = require('path');

const BASE = process.env.BASE_URL || 'http://localhost:5173';
const TENANT = process.env.TENANT || 'DEMO';
const ADMIN = process.env.ADMIN_USER || 'admin';
const ADMIN_PASS = process.env.ADMIN_PASS || 'Admin@123456';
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
async function login(page) {
  await page.goto(`${BASE}/login`);
  await page.getByLabel('Mã doanh nghiệp').fill(TENANT);
  await page.getByLabel('Tên đăng nhập').fill(ADMIN);
  await page.getByLabel(/^Mật khẩu\*?$/).fill(ADMIN_PASS);
  await page.getByRole('button', { name: 'Đăng nhập' }).click();
  await page.getByRole('heading', { name: 'Bảng điều khiển' }).first().waitFor({ timeout: 20000 });
}
const cell = (page, row, col) => page.locator(`[role=row][aria-rowindex="${row + 1}"] [role=gridcell][aria-colindex="${col + 1}"]`);


(async () => {
  const token = (await api('', 'POST', '/api/auth/login', { tenantCode: TENANT, userName: ADMIN, password: ADMIN_PASS })).accessToken;
  const s = Date.now().toString().slice(-6);
  // test library: material + labour, one norm (VL 230 kg, NC 1,42 công), a published price book 1.650 / 300.000
  const vl = await api(token, 'POST', '/api/est-library/resources', { resourceCode: `E2ERVL${s}`, resourceName: 'Xi măng thử nghiệm BC', resourceType: 'MATERIAL', uomText: 'kg' });
  const nc = await api(token, 'POST', '/api/est-library/resources', { resourceCode: `E2ERNC${s}`, resourceName: 'Nhân công thử nghiệm BC', resourceType: 'LABOR', uomText: 'công' });
  const ns = await api(token, 'POST', '/api/est-library/norm-sets', { setCode: `E2E-BC-DM-${s}`, setName: 'Định mức thử nghiệm báo cáo E2E', sourceType: 'ENTERPRISE' });
  const norm = await api(token, 'POST', `/api/est-library/norm-sets/${ns.id}/norms`, { normCode: `E2EBC.${s}`, workName: 'Bê tông thử nghiệm báo cáo', uomText: 'm3',
    components: [{ resourceId: vl.id, componentType: 'MATERIAL', consumption: 230 }, { resourceId: nc.id, componentType: 'LABOR', consumption: 1.42 }] });
  const nsNow = await api(token, 'GET', `/api/est-library/norm-sets/${ns.id}`);
  await api(token, 'POST', `/api/est-library/norm-sets/${ns.id}/publish`, { rowVersion: nsNow.rowVersion, legalOverrideReason: null });
  const ps = await api(token, 'POST', '/api/est-library/price-sets', { setCode: `E2E-BC-GIA-${s}`, setName: 'Bảng giá thử nghiệm báo cáo', sourceType: 'MARKET_SURVEY', currencyCode: 'VND' });
  await api(token, 'POST', `/api/est-library/price-sets/${ps.id}/prices/batch`, { upserts: [{ resourceId: vl.id, unitPrice: 1650 }, { resourceId: nc.id, unitPrice: 300000 }], deletes: [] });
  const psNow = await api(token, 'GET', `/api/est-library/price-sets/${ps.id}`);
  await api(token, 'POST', `/api/est-library/price-sets/${ps.id}/publish`, { rowVersion: psNow.rowVersion, legalOverrideReason: null });
  const types = await api(token, 'GET', '/api/estimate-files/types');
  const type = types.find(t => t.isEnabled && t.fileType !== 'TENDER');
  const projects = await api(token, 'GET', '/api/projects?pageSize=20');
  const project = projects.items.find(p => p.status === 'ACTIVE') ?? projects.items[0];
  const file = await api(token, 'POST', '/api/estimate-files', { fileName: `E2E báo cáo ${s}`, fileType: type.fileType, projectId: project.id, tenderPackageId: null, quantityDecimals: 3, workItemName: 'Móng' });
  const boq = file.versions[0].boqId;
  const uom = (await api(token, 'GET', '/api/materials/catalog')).uoms.find(u => u.uomCode.toUpperCase() === 'M3');
  await api(token, 'PUT', `/api/boqs/${boq}/price-sources`, { priceSetIds: [ps.id] });
  const sh0 = await api(token, 'GET', `/api/boqs/${boq}/sheet`);
  const line = (key, no, desc, qty, price, sort, workCode) => ({ id: null, key, parentItemId: null, parentKey: null, itemNo: no, itemType: 'WORK', description: desc,
    specification: null, uomId: uom?.id ?? null, quantity: qty, unitPrice: price, materialId: null, costCodeId: null, sortOrder: sort, wbsItemId: null, workCode, note: null });
  const saved = await api(token, 'POST', `/api/boqs/${boq}/items/batch`, { baseRevision: sh0.contentRevision, deletes: [],
    upserts: [line('k1', '1', 'Bê tông móng thử nghiệm', 10, 0, 1, `E2EBC.${s}`), line('k2', '2', 'Công tác nhập giá tay', 2, 50000, 2, null)] });
  const itemId = saved.keys.k1;
  const draft = await api(token, 'POST', `/api/boqs/${boq}/items/${itemId}/analysis/from-norm`, { normId: norm.id });
  await api(token, 'PUT', `/api/boqs/${boq}/items/${itemId}/analysis`, { baseRevision: saved.contentRevision, normId: norm.id, coefMaterial: 1, coefLabor: 1, coefEquipment: 1,
    components: draft.components.map(d => ({ resourceId: d.resourceId, componentType: d.componentType, consumption: d.consumption, normConsumption: d.normConsumption, priceMode: 'PRICESET' })) });
  const est = await api(token, 'POST', '/api/estimates', { boqId: boq, estimateType: 'BUDGET', overheadPct: 6.5, profitPct: 5.5, vatPct: 8 });
  // direct cost: 10 × (230 × 1.650 + 1,42 × 300.000) + 2 × 50.000 = 8.055.000 + 100.000 = 8.155.000
  step(`API: BOQ ${boq} (1 dòng phân tích 10 m3 + 1 dòng giá tay), dự toán ${est.estimateNo}`);

  const browser = await chromium.launch();
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, locale: 'vi-VN', acceptDownloads: true });
  const page = await ctx.newPage(); watch(page, 'desktop');
  await login(page);

  // 1. from the BOQ: estimate cost dialog → report page
  await page.goto(`${BASE}/boqs/${boq}`);
  await page.getByRole('button', { name: est.estimateNo }).click();
  await page.getByRole('dialog').getByRole('link', { name: /Báo cáo, tài nguyên/ }).click();
  await page.getByRole('heading', { name: `Dự toán ${est.estimateNo}` }).waitFor();
  assert(new URL(page.url()).pathname === `/estimates/${est.id}`, `sai đường dẫn: ${page.url()}`);
  await page.getByText('Số liệu khớp mã kiểm tra').first().waitFor();
  await page.getByRole('table', { name: 'Bảng tổng hợp kinh phí' }).waitFor();
  await page.getByText('8.155.000').first().waitFor();
  await page.screenshot({ path: path.join(OUT, 'est5-summary.png') });
  step('Trang báo cáo mở từ dự toán của BOQ, bản chụp đã kiểm tra, chi phí trực tiếp 8.155.000');

  // 2. detail: analysed line split into VL / NC, hand line under Khác
  await page.getByRole('tab', { name: 'Dự toán chi tiết' }).click();
  const detail = page.getByRole('table', { name: 'Bảng dự toán chi tiết theo hạng mục' });
  await detail.waitFor();
  await detail.getByText('379.500').first().waitFor(); // 230 × 1.650
  await detail.getByText('426.000').first().waitFor(); // 1,42 × 300.000
  await detail.getByText('Công tác nhập giá tay').waitFor();
  await page.screenshot({ path: path.join(OUT, 'est5-detail.png') });
  step('Dự toán chi tiết: đơn giá tách VL 379.500 / NC 426.000, dòng giá tay ở cột Khác');

  // 3. resources: material 2.300 kg, labour 14,2 công
  await page.getByRole('tab', { name: 'Tổng hợp tài nguyên' }).click();
  await page.getByText(`E2ERVL${s}`).waitFor();
  await page.getByText('2.300').first().waitFor();
  await page.getByRole('tab', { name: /Nhân công/ }).click();
  await page.getByText(`E2ERNC${s}`).waitFor();
  await page.getByText('14,2').first().waitFor();
  await page.getByText('Đối chiếu với phân tích đơn giá').waitFor();
  await page.screenshot({ path: path.join(OUT, 'est5-resources.png') });
  step('Tổng hợp tài nguyên: VL 2.300 kg, NC 14,2 công, đối chiếu với phân tích đơn giá');

  // 4. exports from the server: xlsx + pdf, then the history
  await page.getByLabel('Báo cáo', { exact: true }).selectOption('FULL');
  let dl = page.waitForEvent('download');
  await page.getByRole('button', { name: 'Xuất Excel' }).click();
  const x = await dl;
  assert(/_FULL_.*\.xlsx$/.test(x.suggestedFilename()), `tên file Excel sai: ${x.suggestedFilename()}`);
  const xb = fs.readFileSync(await x.path());
  assert(xb.subarray(0, 2).toString() === 'PK', 'file Excel không hợp lệ');
  dl = page.waitForEvent('download');
  await page.getByRole('button', { name: 'Xuất PDF' }).click();
  const p = await dl;
  const pb = fs.readFileSync(await p.path());
  assert(pb.subarray(0, 5).toString() === '%PDF-', 'file PDF không hợp lệ');
  await page.getByRole('tab', { name: 'Lịch sử xuất file' }).click();
  await page.getByText(x.suggestedFilename()).waitFor();
  await page.getByText(p.suggestedFilename()).waitFor();
  const log = await api(token, 'GET', `/api/estimates/${est.id}/exports`);
  assert(log.length === 2 && log.every(e => /^[0-9a-f]{64}$/.test(e.fileSha256)), 'lịch sử xuất chưa đúng');
  await page.screenshot({ path: path.join(OUT, 'est5-exports.png') });
  step(`Xuất Excel (${xb.length} B) và PDF (${pb.length} B) từ máy chủ, ghi lịch sử kèm SHA-256`);
  await ctx.close();

  // mobile: the report page renders without overflow
  const m = await browser.newContext({ viewport: { width: 390, height: 844 } });
  const mp = await m.newPage(); watch(mp, 'mobile');
  await login(mp);
  await mp.goto(`${BASE}/estimates/${est.id}`);
  await mp.getByRole('heading', { name: `Dự toán ${est.estimateNo}` }).waitFor();
  const overflow = await mp.evaluate(() => document.documentElement.scrollWidth - window.innerWidth);
  assert(overflow <= 1, `trang tràn ngang trên mobile: ${overflow}px`);
  await mp.screenshot({ path: path.join(OUT, 'est5-mobile.png'), fullPage: true });
  step('Mobile: trang báo cáo không tràn ngang');
  await m.close();
  await browser.close();
  if (problems.length) { console.error(problems.join('\n')); process.exit(1); }
  console.log('E2E báo cáo dự toán: OK');
})().catch(e => { console.error(e); if (problems.length) console.error(problems.join('\n')); process.exit(1); });
