/*
 * Hồ sơ dự toán (docs/19, giai đoạn 2). Real stack, no mocks.
 *   BASE_URL=http://localhost:5173 TENANT=DEMO ADMIN_USER=admin ADMIN_PASS=... node e2e/estimation.e2e.cjs
 * Menu → hồ sơ dự toán → bảng dự toán kiểu Excel (dán từ Excel, sửa ô, lưu, hoàn tác) → diễn giải khối lượng
 * (công thức, xem trước, lưu, khối lượng bị khóa theo diễn giải) → phương án B sao chép → so sánh → cài đặt loại hồ sơ.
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

async function api(token, method, url, body) {
  const r = await fetch(BASE + url, { method, headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${token}` }, body: body ? JSON.stringify(body) : undefined });
  const text = await r.text();
  if (!r.ok) throw new Error(`${method} ${url} → ${r.status} ${text}`);
  return text ? JSON.parse(text).data : null;
}
async function login(page) {
  await page.goto(`${BASE}/login`);
  await page.getByLabel('Mã doanh nghiệp').fill(TENANT);
  await page.getByLabel('Tên đăng nhập').fill(ADMIN);
  await page.getByLabel(/^Mật khẩu\*?$/).fill(ADMIN_PASS);
  await page.getByRole('button', { name: 'Đăng nhập' }).click();
  await page.getByRole('heading', { name: 'Bảng điều khiển' }).first().waitFor({ timeout: 20000 });
}
/** Sends a paste event with TSV, as Excel puts it on the clipboard. */
const paste = (locator, text) => locator.evaluate((el, t) => {
  const dt = new DataTransfer(); dt.setData('text/plain', t);
  el.dispatchEvent(new ClipboardEvent('paste', { clipboardData: dt, bubbles: true, cancelable: true }));
}, text);
const cell = (page, row, col) => page.locator(`[role=row][aria-rowindex="${row + 1}"] [role=gridcell][aria-colindex="${col + 1}"]`);

(async () => {
  const token = (await api('', 'POST', '/api/auth/login', { tenantCode: TENANT, userName: ADMIN, password: ADMIN_PASS })).accessToken;
  const types = await api(token, 'GET', '/api/estimate-files/types');
  assert(types.find(t => t.fileType === 'INVESTMENT')?.isEnabled === false, 'Tổng mức đầu tư phải tắt mặc định');
  const type = types.find(t => t.isEnabled && t.fileType !== 'TENDER');
  const projects = await api(token, 'GET', '/api/projects?pageSize=20');
  const project = projects.items.find(p => p.status === 'ACTIVE') ?? projects.items[0];
  const stamp = Date.now().toString().slice(-6);
  const file = await api(token, 'POST', '/api/estimate-files', { fileName: `E2E dự toán ${stamp}`, fileType: type.fileType, projectId: project.id, tenderPackageId: null, quantityDecimals: 3, workItemName: 'Nhà điều hành' });
  const boqA = file.versions[0].boqId;
  step(`API: hồ sơ ${file.fileNo} (${type.displayName}), phương án A = BOQ ${boqA}`);

  const browser = await chromium.launch();
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, locale: 'vi-VN' });
  const page = await ctx.newPage(); watch(page, 'desktop');
  await login(page);

  // menu: the new item sits in "Thi công" next to the BOQ list
  await page.goto(`${BASE}/estimate-files`);
  await page.getByRole('heading', { name: 'Hồ sơ dự toán' }).first().waitFor();
  await page.getByRole('link', { name: 'Hồ sơ dự toán' }).first().waitFor();
  await page.getByPlaceholder(/Tìm theo số/).fill(file.fileNo);
  await page.getByRole('row', { name: new RegExp(file.fileNo) }).first().click();
  await page.getByText('Nhà điều hành').first().waitFor();
  await page.screenshot({ path: path.join(OUT, 'est-01-dossier.png') });
  step('Danh sách → chi tiết hồ sơ');

  await page.getByRole('button', { name: 'Lập dự toán' }).first().click();
  await page.waitForURL(u => u.pathname === `/boqs/${boqA}/sheet`);
  const zone = page.getByLabel('Vùng dán dữ liệu từ Excel');
  await zone.waitFor();
  // pasted straight from Excel: Vietnamese numbers, an unknown unit on the last line
  await paste(zone, [
    '1\tAB.11111\tĐào móng băng\tM3\t12,5\t150.000\tđất cấp II',
    '2\tAF.11111\tBê tông lót móng\tM3\t3,2\t1.250.000,5\t',
    '3\tAF.22222\tVán khuôn móng\tXYZ\t10\t90.000\t',
  ].join('\n'));
  const grid = page.getByRole('grid');
  await grid.waitFor();
  const status = page.getByRole('status').filter({ hasText: /lưu|Xung đột/ });
  assert((await page.getByRole('alert').allInnerTexts()).join(' ').includes('Dòng 3, ĐVT') || await status.innerText().then(t => t.includes('chưa lưu')), 'lỗi ĐVT dòng 3 không được báo');
  // fix the unit of line 3 by typing
  await cell(page, 3, 4).click();
  await page.keyboard.type('M2');
  await page.keyboard.press('Enter');
  await page.keyboard.press('Control+s');
  await status.filter({ hasText: 'Đã lưu' }).waitFor({ timeout: 15000 });
  let sheet = await api(token, 'GET', `/api/boqs/${boqA}/sheet`);
  assert(sheet.rows.length === 3, `cần 3 dòng, có ${sheet.rows.length}`);
  const r2 = sheet.rows.find(r => r.workCode === 'AF.11111');
  assert(r2.quantity === 3.2 && r2.unitPrice === 1250000.5, `số kiểu Việt Nam đọc sai: ${r2.quantity} × ${r2.unitPrice}`);
  assert(sheet.rows.find(r => r.workCode === 'AF.22222').uomCode === 'M2', 'ĐVT dòng 3 chưa sửa');
  step(`Dán 3 dòng từ Excel, sửa ĐVT, Ctrl+S → tổng ${sheet.totalAmount.toLocaleString('vi-VN')}`);

  // edit + undo/redo: quantity of line 1 → 20, undo, redo, autosave
  await cell(page, 1, 5).click();
  await page.keyboard.type('20');
  await page.keyboard.press('Enter');
  await page.keyboard.press('Control+z');
  assert((await cell(page, 1, 5).innerText()).includes('12,5'), 'Ctrl+Z không hoàn tác');
  await page.keyboard.press('Control+y');
  assert((await cell(page, 1, 5).innerText()).trim() === '20', 'Ctrl+Y không làm lại');
  await status.filter({ hasText: 'Đã lưu' }).waitFor({ timeout: 15000 }); // autosave
  sheet = await api(token, 'GET', `/api/boqs/${boqA}/sheet`);
  assert(sheet.rows.find(r => r.workCode === 'AB.11111').quantity === 20, 'tự lưu không ghi khối lượng mới');
  step('Sửa ô, Ctrl+Z / Ctrl+Y, tự lưu');

  // takeoff on line 2: 2 lines, one with a formula, one deduction
  await cell(page, 2, 3).click();
  await page.getByRole('button', { name: 'Diễn giải KL' }).click();
  const dlg = page.getByRole('dialog', { name: /Diễn giải khối lượng/ });
  await dlg.waitFor();
  if (await dlg.getByLabel('Diễn giải dòng 1', { exact: true }).count() === 0) await dlg.getByRole('button', { name: 'Thêm dòng', exact: true }).click();
  await dlg.getByLabel('Diễn giải dòng 1', { exact: true }).fill('Móng M1');
  await dlg.getByLabel('Tầng dòng 1', { exact: true }).fill('Móng');
  await dlg.getByLabel('D1 dòng 1', { exact: true }).fill('2');
  await dlg.getByLabel('D2 dòng 1', { exact: true }).fill('3');
  await dlg.getByLabel('D3 dòng 1', { exact: true }).fill('0,1');
  await dlg.getByLabel('N dòng 1', { exact: true }).fill('4');
  await dlg.getByRole('button', { name: 'Thêm dòng', exact: true }).click();
  await dlg.getByLabel('Diễn giải dòng 2', { exact: true }).fill('Móng M2');
  await dlg.getByLabel('Công thức dòng 2', { exact: true }).fill('(1.2+0.8)*2*0.1/0');
  await dlg.getByText(/chia cho 0/i).first().waitFor(); // live preview catches it before saving
  await dlg.getByLabel('Công thức dòng 2', { exact: true }).fill('(1.2+0.8)*2*0.1');
  await dlg.getByRole('button', { name: 'Thêm dòng trừ' }).click();
  await dlg.getByLabel('D1 dòng 3', { exact: true }).fill('0,2');
  await page.screenshot({ path: path.join(OUT, 'est-02-takeoff.png') });
  await dlg.getByRole('button', { name: 'Lưu diễn giải' }).click();
  await dlg.waitFor({ state: 'hidden', timeout: 15000 }).catch(async e => { throw new Error(`${e.message}\n${(await dlg.getByRole('alert').allInnerTexts()).join(' / ')}`); });
  sheet = await api(token, 'GET', `/api/boqs/${boqA}/sheet`);
  const t2 = sheet.rows.find(r => r.workCode === 'AF.11111');
  // 2×3×0.1×4 = 2.4 ; (1.2+0.8)×2×0.1 = 0.4 ; − 0.2 → 2.6
  assert(t2.quantitySource === 'TAKEOFF' && t2.quantity === 2.6, `khối lượng diễn giải sai: ${t2.quantitySource} ${t2.quantity}`);
  assert((await cell(page, 2, 5).innerText()).includes('2,6'), 'ô khối lượng chưa cập nhật từ diễn giải');
  await cell(page, 2, 5).click();
  await page.keyboard.type('9');
  assert(await page.getByLabel('Khối lượng dòng 2').count() === 0, 'khối lượng từ diễn giải phải khóa');
  await page.keyboard.press('Escape');
  await page.screenshot({ path: path.join(OUT, 'est-03-sheet.png') });
  step('Diễn giải KL: xem trước lỗi chia 0, lưu 3 dòng (có dòng trừ) → 2,6 và ô khối lượng bị khóa');

  // variant B copied from A, one price changed, then compared in the UI
  const withB = await api(token, 'POST', `/api/estimate-files/${file.id}/variants`, { variantCode: 'B', variantName: 'Phương án B', copyFromBoqId: boqA });
  const boqB = withB.versions.find(v => v.variantCode === 'B').boqId;
  const sb = await api(token, 'GET', `/api/boqs/${boqB}/sheet`);
  const row = sb.rows.find(r => r.workCode === 'AB.11111');
  await api(token, 'POST', `/api/boqs/${boqB}/items/batch`, { baseRevision: sb.contentRevision, deletes: [], upserts: [{ ...row, key: null, parentKey: null, unitPrice: 165000 }] });
  await page.goto(`${BASE}/estimate-files/${file.id}`);
  await page.getByRole('button', { name: 'So sánh', exact: true }).waitFor();
  await page.goto(`${BASE}/boqs/${boqA}/compare/${boqB}`);
  await page.getByRole('heading', { name: 'So sánh dự toán' }).waitFor();
  await page.getByText('Đào móng băng').first().waitFor();
  await page.getByLabel('Lọc theo kết quả so sánh').selectOption('CHANGED');
  const shown = await page.getByRole('table', { name: 'So sánh từng dòng giữa hai bản dự toán' }).locator('tbody tr').count();
  assert(shown === 1, `lọc "thay đổi" phải còn 1 dòng, có ${shown}`);
  await page.screenshot({ path: path.join(OUT, 'est-04-compare.png') });
  step('Phương án B sao chép từ A, đổi 1 đơn giá → so sánh lọc đúng 1 dòng thay đổi');

  // settings: INVESTMENT is listed and off
  await page.goto(`${BASE}/estimate-files/settings`);
  await page.getByText('Tổng mức đầu tư').first().waitFor();
  step('Cài đặt loại hồ sơ hiển thị, Tổng mức đầu tư đang tắt');

  // phone: the sheet still opens and scrolls
  const phone = await browser.newContext({ viewport: { width: 390, height: 844 }, locale: 'vi-VN', isMobile: true, hasTouch: true });
  const pp = await phone.newPage(); watch(pp, 'phone');
  await login(pp);
  await pp.goto(`${BASE}/boqs/${boqA}/sheet`);
  await pp.getByRole('grid').waitFor();
  await pp.screenshot({ path: path.join(OUT, 'est-05-phone.png') });
  step('Điện thoại: bảng dự toán mở được');

  await browser.close();
  if (problems.length) { console.error(problems.join('\n')); process.exit(1); }
  console.log('E2E estimation: OK');
})().catch(e => { console.error('✘', e.message); if (problems.length) console.error(problems.join('\n')); process.exit(1); });
