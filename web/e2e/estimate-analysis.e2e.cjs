/*
 * Phân tích đơn giá, bộ giá áp dụng, cập nhật giá, mẫu tổng hợp kinh phí, lập dự toán theo mẫu (docs/19, giai đoạn 4). Real stack, no mocks.
 * All data created here is test data marked "E2E" – not real norms, prices or legal rates.
 *   BASE_URL=http://localhost:5173 TENANT=DEMO ADMIN_USER=admin ADMIN_PASS=... node e2e/estimate-analysis.e2e.cjs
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
  await page.getByLabel('Tên đăng nhập').fill(ADMIN);
  await page.getByLabel(/^Mật khẩu\*?$/).fill(ADMIN_PASS);
  await page.getByRole('button', { name: 'Đăng nhập' }).click();
  await page.getByRole('heading', { name: 'Bảng điều khiển' }).first().waitFor({ timeout: 20000 });
}
const cell = (page, row, col) => page.locator(`[role=row][aria-rowindex="${row + 1}"] [role=gridcell][aria-colindex="${col + 1}"]`);

(async () => {
  const token = (await api('', 'POST', '/api/auth/login', { tenantCode: TENANT, userName: ADMIN, password: ADMIN_PASS })).accessToken;
  const s = Date.now().toString().slice(-6);
  // library: two resources, an enterprise norm book with one norm, a published price book with both prices (test values)
  const vl = await api(token, 'POST', '/api/est-library/resources', { resourceCode: `E2EAVL${s}`, resourceName: 'Xi măng thử nghiệm PA', resourceType: 'MATERIAL', uomText: 'kg' });
  const nc = await api(token, 'POST', '/api/est-library/resources', { resourceCode: `E2EANC${s}`, resourceName: 'Nhân công thử nghiệm PA', resourceType: 'LABOR', uomText: 'công' });
  const ns = await api(token, 'POST', '/api/est-library/norm-sets', { setCode: `E2E-PA-DM-${s}`, setName: 'Định mức thử nghiệm phân tích E2E', sourceType: 'ENTERPRISE' });
  await api(token, 'POST', `/api/est-library/norm-sets/${ns.id}/norms`, { normCode: `E2EPA.${s}`, workName: 'Bê tông thử nghiệm phân tích', uomText: 'm3',
    components: [{ resourceId: vl.id, componentType: 'MATERIAL', consumption: 230 }, { resourceId: nc.id, componentType: 'LABOR', consumption: 1.42 }] });
  const nsNow = await api(token, 'GET', `/api/est-library/norm-sets/${ns.id}`);
  await api(token, 'POST', `/api/est-library/norm-sets/${ns.id}/publish`, { rowVersion: nsNow.rowVersion, legalOverrideReason: null });
  const ps = await api(token, 'POST', '/api/est-library/price-sets', { setCode: `E2E-PA-GIA-${s}`, setName: 'Bảng giá thử nghiệm phân tích', sourceType: 'MARKET_SURVEY', currencyCode: 'VND' });
  await api(token, 'POST', `/api/est-library/price-sets/${ps.id}/prices/batch`, { upserts: [{ resourceId: vl.id, unitPrice: 1650 }, { resourceId: nc.id, unitPrice: 300000 }], deletes: [] });
  const psNow = await api(token, 'GET', `/api/est-library/price-sets/${ps.id}`);
  await api(token, 'POST', `/api/est-library/price-sets/${ps.id}/publish`, { rowVersion: psNow.rowVersion, legalOverrideReason: null });
  // dossier + one work line
  const types = await api(token, 'GET', '/api/estimate-files/types');
  const type = types.find(t => t.isEnabled && t.fileType !== 'TENDER');
  const projects = await api(token, 'GET', '/api/projects?pageSize=20');
  const project = projects.items.find(p => p.status === 'ACTIVE') ?? projects.items[0];
  const file = await api(token, 'POST', '/api/estimate-files', { fileName: `E2E phân tích ${s}`, fileType: type.fileType, projectId: project.id, tenderPackageId: null, quantityDecimals: 3, workItemName: 'Móng' });
  const boq = file.versions[0].boqId;
  const uom = (await api(token, 'GET', '/api/materials/catalog')).uoms.find(u => u.uomCode.toUpperCase() === 'M3');
  const sh0 = await api(token, 'GET', `/api/boqs/${boq}/sheet`);
  await api(token, 'POST', `/api/boqs/${boq}/items/batch`, { baseRevision: sh0.contentRevision, deletes: [], upserts: [{ id: null, key: 'k1', parentItemId: null, parentKey: null,
    itemNo: '1', itemType: 'WORK', description: 'Bê tông móng thử nghiệm', specification: null, uomId: uom?.id ?? null, quantity: 10, unitPrice: 0, materialId: null,
    costCodeId: null, sortOrder: 1, wbsItemId: null, workCode: `E2EPA.${s}`, note: null }] });
  step(`API: định mức ${`E2EPA.${s}`} (VL 230 kg, NC 1,42 công), bộ giá ${ps.setCode} (1.650 / 300.000), BOQ ${boq} 10 m3`);

  const browser = await chromium.launch();
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, locale: 'vi-VN' });
  const page = await ctx.newPage(); watch(page, 'desktop');
  await login(page);

  // 1. price books of the BOQ
  await page.goto(`${BASE}/boqs/${boq}/sheet`);
  await page.getByRole('grid').waitFor();
  await page.getByRole('button', { name: 'Bộ giá' }).click();
  let dlg = page.getByRole('dialog');
  await dlg.getByText('Chưa áp dụng bộ giá nào').waitFor();
  const opt = await dlg.getByLabel('Chọn bộ giá để thêm').locator('option', { hasText: ps.setCode }).getAttribute('value');
  await dlg.getByLabel('Chọn bộ giá để thêm').selectOption(opt);
  await dlg.getByRole('button', { name: 'Thêm' }).click();
  await dlg.getByRole('button', { name: 'Lưu thứ tự' }).click();
  await dlg.waitFor({ state: 'hidden' });
  assert((await api(token, 'GET', `/api/boqs/${boq}/price-sources`)).length === 1, 'bộ giá chưa được lưu');
  step('Bộ giá áp dụng cho BOQ: thêm bộ đã phát hành, lưu thứ tự');

  // 2. analysis from the norm: 230 × 1650 + 1,42 × 300000 = 379.500 + 426.000 = 805.500
  await cell(page, 1, 2).click();
  await page.getByRole('button', { name: 'Phân tích đơn giá' }).click();
  dlg = page.getByRole('dialog');
  await dlg.getByText('Chưa có hao phí').waitFor();
  await dlg.getByPlaceholder('VD: AF.11111 hoặc bê tông móng').fill(`E2EPA.${s}`);
  await dlg.getByRole('button', { name: 'Tìm' }).first().click();
  await dlg.getByRole('button', { name: new RegExp(`E2EPA\\.${s}`) }).click();
  await dlg.getByText('805.500').first().waitFor();
  // labour consumption changed from the norm without a reason is refused before sending
  await dlg.getByLabel('Hao phí Nhân công thử nghiệm PA', { exact: true }).fill('1,5');
  await dlg.getByRole('button', { name: 'Lưu phân tích' }).click();
  await dlg.getByText(/khác định mức/).first().waitFor();
  await dlg.getByLabel('Lý do điều chỉnh hao phí Nhân công thử nghiệm PA').fill('Thi công trong hố móng sâu');
  await page.screenshot({ path: path.join(OUT, 'est4-analysis.png') });
  await dlg.getByRole('button', { name: 'Lưu phân tích' }).click();
  await dlg.waitFor({ state: 'hidden' });
  let sheet = await api(token, 'GET', `/api/boqs/${boq}/sheet`);
  let row = sheet.rows[0];
  assert(row.priceSource === 'ANALYSIS' && row.unitPrice === 829500, `đơn giá phân tích sai: ${row.priceSource} ${row.unitPrice}`);
  assert(sheet.totalAmount === 8295000, `tổng BOQ sai: ${sheet.totalAmount}`);
  step('Phân tích từ định mức: giá lấy từ bộ giá, sửa hao phí NC cần lý do → đơn giá 829.500, thành tiền 8.295.000');

  // the unit price cell is locked: typing opens the analysis instead of editing
  await cell(page, 1, 6).click();
  await page.keyboard.press('Enter');
  await page.getByRole('dialog').getByText('Đơn giá đang lấy từ phân tích').waitFor();
  await page.getByRole('dialog').getByRole('button', { name: 'Hủy' }).click();
  const direct = await call(token, 'POST', `/api/boqs/${boq}/items/batch`, { baseRevision: sheet.contentRevision, deletes: [], upserts: [{ id: row.id, key: null, parentItemId: null, parentKey: null,
    itemNo: '1', itemType: 'WORK', description: row.description, specification: null, uomId: row.uomId, quantity: 10, unitPrice: 1, materialId: null, costCodeId: null, sortOrder: 1,
    wbsItemId: null, workCode: row.workCode, note: null }] });
  assert(direct.status === 400, `sửa đơn giá dòng phân tích qua API phải bị chặn: ${direct.status}`);
  step('Ô đơn giá dòng phân tích bị khóa trên bảng và bị chặn ở máy chủ');

  // 3. price book changes → reprice with preview
  const ps2 = await api(token, 'GET', `/api/est-library/price-sets/${ps.id}`);
  void ps2; // published books are read-only: a new book with the new price goes first in the order
  const psB = await api(token, 'POST', '/api/est-library/price-sets', { setCode: `E2E-PA-GIA2-${s}`, setName: 'Bảng giá thử nghiệm phân tích quý sau', sourceType: 'MARKET_SURVEY', currencyCode: 'VND' });
  await api(token, 'POST', `/api/est-library/price-sets/${psB.id}/prices/batch`, { upserts: [{ resourceId: vl.id, unitPrice: 1700 }], deletes: [] });
  const psBNow = await api(token, 'GET', `/api/est-library/price-sets/${psB.id}`);
  await api(token, 'POST', `/api/est-library/price-sets/${psB.id}/publish`, { rowVersion: psBNow.rowVersion, legalOverrideReason: null });
  await api(token, 'PUT', `/api/boqs/${boq}/price-sources`, { priceSetIds: [psB.id, ps.id] });
  await page.getByRole('button', { name: 'Cập nhật giá' }).click();
  dlg = page.getByRole('dialog');
  await dlg.getByText('841.000').first().waitFor(); // 230 × 1700 + 1,5 × 300000
  await page.screenshot({ path: path.join(OUT, 'est4-reprice.png') });
  await dlg.getByRole('button', { name: 'Áp dụng' }).click();
  await dlg.waitFor({ state: 'hidden' });
  sheet = await api(token, 'GET', `/api/boqs/${boq}/sheet`);
  assert(sheet.rows[0].unitPrice === 841000, `cập nhật giá sai: ${sheet.rows[0].unitPrice}`);
  step('Bộ giá mới đứng trước → xem trước cập nhật giá → áp dụng: 829.500 → 841.000');

  // 4. cost summary template: skeleton, rates typed by the estimator, test, activate
  await page.goto(`${BASE}/est-calc-templates`);
  await page.getByRole('heading', { name: 'Mẫu tổng hợp kinh phí' }).waitFor();
  await page.getByRole('button', { name: 'Tạo mẫu' }).click();
  dlg = page.getByRole('dialog');
  await dlg.getByLabel(/^Mã mẫu/).fill(`E2E-MAU-${s}`);
  await dlg.getByLabel(/^Tên mẫu/).fill('Mẫu tổng hợp thử nghiệm E2E');
  await dlg.getByRole('button', { name: 'Tạo' }).click();
  await page.getByRole('heading', { name: 'Mẫu tổng hợp thử nghiệm E2E' }).waitFor();
  await page.getByLabel('Tỷ lệ khoản 2').fill('6,5');
  await page.getByLabel('Tỷ lệ khoản 3').fill('5,5');
  await page.getByLabel('Tỷ lệ khoản 5').fill('8');
  await page.getByRole('button', { name: 'Chạy thử' }).click();
  await page.getByRole('table', { name: 'Kết quả chạy thử' }).waitFor();
  await page.getByRole('button', { name: 'Lưu', exact: true }).click();
  await page.getByText('Đã lưu mẫu.').waitFor();
  await page.getByRole('button', { name: 'Áp dụng' }).click();
  await page.getByRole('dialog').getByRole('button', { name: 'Áp dụng' }).click();
  await page.getByText('Đang áp dụng').first().waitFor();
  await page.screenshot({ path: path.join(OUT, 'est4-template.png') });
  const tplId = Number(page.url().split('/').pop());
  const tpl = await api(token, 'GET', `/api/est-calc-templates/${tplId}`);
  const edit = await call(token, 'PUT', `/api/est-calc-templates/${tplId}`, { templateCode: tpl.templateCode, templateName: 'đổi', lines: tpl.lines, rowVersion: tpl.rowVersion });
  assert(edit.status === 422, `mẫu đã áp dụng phải chỉ đọc: ${edit.status}`);
  step('Mẫu tổng hợp: tạo từ cấu trúc thường dùng, nhập tỷ lệ, chạy thử, áp dụng → chỉ đọc');

  // 5. estimate with the template, preview, cost lines, compare with a compatible estimate
  await page.goto(`${BASE}/boqs/${boq}`);
  // Q5 (Đợt 2): there is no "compatible" estimate with pre-filled rates any more – an earlier estimate on the same template (its own
  // rates 6,5 / 5,5 / 8) is made through the API as the comparison base, then the estimate under test is made in the dialog
  const base = await api(token, 'POST', '/api/estimates', { boqId: boq, estimateType: 'BUDGET', overheadPct: 0, profitPct: 0, vatPct: 0, calcTemplateId: tplId, rates: {} });
  await page.reload();
  // the dialog refuses an estimate without a template
  await page.getByRole('button', { name: 'Lập dự toán' }).click();
  dlg = page.getByRole('dialog');
  await dlg.getByRole('button', { name: 'Lập dự toán' }).click();
  await dlg.getByText(/mẫu tổng hợp/i).first().waitFor();
  await dlg.getByRole('button', { name: 'Hủy' }).click();
  await dlg.waitFor({ state: 'hidden' });
  await page.getByRole('button', { name: 'Lập dự toán' }).click();
  dlg = page.getByRole('dialog');
  const tv = await dlg.getByLabel('Mẫu tổng hợp kinh phí').locator('option', { hasText: `E2E-MAU-${s}` }).getAttribute('value');
  await dlg.getByLabel('Mẫu tổng hợp kinh phí').selectOption(tv);
  await dlg.getByRole('button', { name: 'Xem trước' }).click();
  await dlg.getByRole('table', { name: 'Bảng tổng hợp kinh phí xem trước' }).waitFor();
  await page.screenshot({ path: path.join(OUT, 'est4-calc-preview.png') });
  await dlg.getByRole('button', { name: 'Lập dự toán' }).click();
  await dlg.waitFor({ state: 'hidden' });
  const detail = await api(token, 'GET', `/api/boqs/${boq}`);
  const byTpl = [...detail.estimates].sort((a, b) => b.id - a.id)[0];
  const compat = detail.estimates.find(e => e.id === base.id);
  assert(byTpl.id !== base.id && byTpl.calcTemplateId === tplId && compat.calcTemplateId === tplId, 'dự toán chưa gắn đúng mẫu');
  // T = 8.410.000; C 6,5% = 546.650; TL 5,5% × 8.956.650 = 492.615,75; G = 9.449.265,75; GTGT 8% = 755.941,26; GXD = 10.205.207,01 → rounded 0 = 10.205.207
  assert(byTpl.totalAmount === 10205207, `tổng theo mẫu sai: ${byTpl.totalAmount}`);
  // same template and rates through the API: same total (regression: "6.5" was once read as 65 %)
  assert(compat.totalAmount === byTpl.totalAmount, `dự toán gốc sai: ${compat.totalAmount}`);
  await page.getByRole('button', { name: byTpl.estimateNo }).click();
  dlg = page.getByRole('dialog');
  await dlg.getByRole('table', { name: 'Các khoản chi phí của dự toán' }).waitFor();
  await dlg.getByLabel('So sánh với dự toán').selectOption(String(compat.id));
  await dlg.getByRole('table', { name: 'So sánh hai dự toán theo khoản' }).waitFor();
  await page.screenshot({ path: path.join(OUT, 'est4-compare.png') });
  step(`Không lập được dự toán khi chưa chọn mẫu; dự toán gốc (API) và theo mẫu (${byTpl.totalAmount.toLocaleString('vi-VN')}), xem khoản và so sánh`);

  await ctx.close();
  // mobile: the template list renders as cards
  const m = await browser.newContext({ viewport: { width: 390, height: 844 } });
  const mp = await m.newPage(); watch(mp, 'mobile');
  await login(mp);
  await mp.goto(`${BASE}/est-calc-templates`);
  await mp.getByText(new RegExp(`E2E-MAU-${s} v1 ·`)).first().waitFor();
  await mp.screenshot({ path: path.join(OUT, 'est4-templates-mobile.png'), fullPage: true });
  step('Mobile: danh sách mẫu hiển thị dạng thẻ');
  await m.close();
  await browser.close();
  if (problems.length) { console.error(problems.join('\n')); process.exit(1); }
  console.log('E2E phân tích đơn giá & mẫu tổng hợp: OK');
})().catch(e => { console.error(e); if (problems.length) console.error(problems.join('\n')); process.exit(1); });
