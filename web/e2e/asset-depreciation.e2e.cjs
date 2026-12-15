/*
 * V051 against a running stack (API + web). No mocks.
 *   BASE_URL=http://localhost:5173 TENANT=DEMO ADMIN_USER=admin ADMIN_PASS=... node e2e/asset-depreciation.e2e.cjs
 * Setup (API): two warehouses, a buyer, a bank account, two owned machines (24.000.000 over 24 months from 2026-01-01).
 * UI: periodic depreciation of the latest ended open period (client check, preview with catch-up, run, history on the asset, cancel with a reason;
 * a second run and a disposal inside the period refused by the API); disposal with suggested entries, a partial receipt and the full cost payment
 * through linked vouchers, over-payment refused; asset count difference resolved by transfer; output VAT register CSV. Desktop + mobile; fails on
 * console errors, unexpected 4xx, 5xx or overflow. Leaves the depreciation run cancelled, so it can run again.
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
const vnToday = () => new Date(Date.now() + 7 * 3600e3).toISOString().slice(0, 10);
const money = n => `${new Intl.NumberFormat('vi-VN').format(n)} ₫`;


(async () => {
  const token = await loginApi(ADMIN, ADMIN_PASS);
  const today = vnToday();
  const wh1 = await api(token, 'POST', '/api/warehouses', { warehouseName: `Kho KH E2E ${run}`, warehouseType: 'CENTRAL', projectId: null });
  const wh2 = await api(token, 'POST', '/api/warehouses', { warehouseName: `Bãi KH E2E ${run}`, warehouseType: 'CENTRAL', projectId: null });
  const buyer = await api(token, 'POST', '/api/partners', { partnerName: `Bên mua KH E2E ${run}`, partnerType: 'ORGANIZATION', taxCode: `05${run}77`, isCustomer: true, status: 'ACTIVE', email: `kh${run}@example.vn` });
  const bank = await api(token, 'POST', '/api/bank-accounts', {
    accountType: 'BANK', accountCode: `KHB${run}`, bankName: 'Vietcombank', bankBranch: null, accountNo: `0081${run}`, accountName: 'Công ty E2E', currencyCode: 'VND',
    openingBalance: 50_000_000, openingDate: '2026-01-01', minimumBalance: 0,
  });
  const mkAsset = name => api(token, 'POST', '/api/equipment', {
    equipmentCode: null, equipmentName: name, equipmentType: 'MACHINE', model: null, serialNo: null, plateNo: null, ownershipType: 'OWNED', ownerPartnerId: null,
    purchaseDate: '2026-01-01', purchaseCost: 24_000_000, usefulLifeMonths: 24, residualValue: 0, warehouseId: wh1.id,
  });
  const sold = await mkAsset(`Máy đầm KH E2E ${run}`);
  const moved = await mkAsset(`Máy cắt KH E2E ${run}`);
  step(`setup: warehouses ${wh1.warehouseCode} / ${wh2.warehouseCode}, bank ${bank.accountCode}, assets ${sold.equipmentCode} / ${moved.equipmentCode} (24.000.000, 24 tháng)`);

  const browser = await chromium.launch();
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, locale: 'vi-VN', acceptDownloads: true });
  const page = await ctx.newPage(); watch(page, 'desktop');
  await login(page);

  // ---- periodic depreciation: preview, run, history on the asset, cancel ----------------------------------------------------------
  const periods = await api(token, 'GET', '/api/equipment-depreciation/periods');
  const period = periods.filter(p => !p.isClosed && p.endDate < today).sort((a, b) => b.endDate.localeCompare(a.endDate))[0];
  assert(period, 'an open, ended fiscal period exists');
  await page.goto(`${BASE}/equipment-depreciation`);
  await page.getByRole('heading', { name: 'Trích khấu hao thiết bị' }).waitFor();
  await page.getByRole('button', { name: 'Trích khấu hao' }).click();
  const rd = page.getByRole('dialog', { name: 'Trích khấu hao theo kỳ' });
  await rd.getByRole('button', { name: 'Xem trước' }).click();
  await rd.getByText('Chọn kỳ kế toán.').waitFor();
  await rd.getByLabel('Kỳ kế toán').selectOption(String(period.id));
  await rd.getByRole('button', { name: 'Xem trước' }).click();
  const months = (Number(period.endDate.slice(0, 4)) - 2026) * 12 + Number(period.endDate.slice(5, 7)) - 1; // full months from 1 January to the period end
  const row = rd.getByRole('row', { name: new RegExp(sold.equipmentCode) });
  await row.waitFor();
  assert((await row.innerText()).includes(money(months * 1_000_000).replace(' ₫', '')), `preview catches up ${months} months of 1.000.000`);
  await shot(page, 'kh-01-preview');
  await rd.getByRole('button', { name: 'Trích khấu hao' }).click();
  await page.getByRole('heading', { name: `Khấu hao kỳ ${period.periodCode}` }).waitFor();
  const runId = Number(page.url().match(/equipment-depreciation\/(\d+)/)[1]);
  await page.getByRole('row', { name: new RegExp(moved.equipmentCode) }).waitFor();
  await shot(page, 'kh-02-run', true);
  await page.goto(`${BASE}/equipment/${sold.id}`);
  await page.getByRole('heading', { name: 'Khấu hao đã trích theo kỳ' }).waitFor();
  await page.getByRole('link', { name: period.periodCode }).waitFor();
  step(`depreciation ${period.periodCode}: client check, preview (${months} months catch-up), run, shown on the asset`);
  // a second run of the same period is refused by the server
  const again = await call(token, 'POST', '/api/equipment-depreciation', { fiscalPeriodId: period.id, postToProjects: true, note: null });
  assert(again.status === 409 && again.json?.error?.code === 'DEPRECIATION_EXISTS', `same period twice → 409 (got ${again.status})`);
  // disposal dated inside a depreciated period is refused while the run stands
  const early = await call(token, 'POST', `/api/equipment/${sold.id}/dispose`, { reason: 'x', disposalDate: period.endDate, method: 'SCRAP' });
  assert(early.status === 400, `disposal inside a depreciated period → 400 (got ${early.status})`);
  await page.goto(`${BASE}/equipment-depreciation/${runId}`);
  await page.getByRole('button', { name: 'Hủy lần trích' }).click();
  const cdlg = page.getByRole('dialog', { name: 'Hủy lần trích khấu hao' });
  await cdlg.getByLabel(/Lý do/).fill('Trích thử E2E');
  await cdlg.getByRole('button', { name: 'Hủy lần trích' }).click();
  await page.getByText(/Đã hủy bởi/).waitFor();
  step('second run refused (409), disposal inside the period refused (400); run cancelled with a reason');

  // ---- disposal: suggested entries, receipt and payment vouchers linked to it ------------------------------------------------------
  const disp = await api(token, 'POST', `/api/equipment/${sold.id}/dispose`, {
    reason: 'Bán thanh lý E2E', disposalDate: today, method: 'SALE', buyerPartnerId: buyer.id, proceeds: 15_000_000, disposalCost: 2_000_000, members: null,
  });
  await page.goto(`${BASE}/equipment/${sold.id}`);
  const dno = disp.disposal.disposalNo;
  await page.getByRole('heading', { name: `Biên bản thanh lý ${dno}` }).waitFor();
  const entries = page.getByRole('table', { name: /Định khoản gợi ý/ });
  await entries.waitFor();
  assert(await entries.locator('tbody tr').count() === 4, 'four suggested entries (accumulated, book value, proceeds, cost)');
  await entries.getByRole('cell', { name: '711' }).waitFor();
  await page.getByText(`Còn phải thu ${money(15_000_000)}`).waitFor();
  await page.getByRole('button', { name: 'Lập phiếu thu tiền thanh lý' }).click();
  const vin = page.getByRole('dialog', { name: `Thu tiền thanh lý – biên bản ${dno}` });
  assert(await vin.getByLabel('Loại chứng từ').isDisabled() && await vin.getByLabel('Nội dung').isDisabled(), 'direction and category are fixed');
  assert(await vin.getByLabel('Số tiền').inputValue() === '15000000', 'amount prefilled with what is outstanding');
  await vin.getByLabel('Số tiền').fill('10000000');
  await vin.getByLabel('Tài khoản / quỹ nhận tiền').selectOption(String(bank.id));
  await shot(page, 'kh-03-voucher');
  await vin.getByRole('button', { name: 'Ghi sổ' }).click();
  await vin.waitFor({ state: 'hidden' });
  await page.getByText(`Còn phải thu ${money(5_000_000)}`).waitFor();
  await page.getByRole('button', { name: 'Lập phiếu chi phí thanh lý' }).click();
  const vout = page.getByRole('dialog', { name: `Chi phí thanh lý – biên bản ${dno}` });
  await vout.getByLabel('Tài khoản / quỹ chi tiền').selectOption(String(bank.id));
  const over = await call(token, 'POST', '/api/cash-vouchers', { direction: 'OUT', category: 'OTHER_OUT', bankAccountId: bank.id, targetAccountId: null, voucherDate: today, amount: 2_000_001,
    partnerId: null, personName: null, reference: null, description: 'Quá số còn phải chi', originalDocs: null, equipmentDisposalId: disp.disposal.id });
  assert(over.status === 400, `paying more than the disposal cost → 400 (got ${over.status})`);
  await vout.getByRole('button', { name: 'Ghi sổ' }).click();
  await vout.waitFor({ state: 'hidden' });
  await page.getByRole('button', { name: 'Lập phiếu chi phí thanh lý' }).waitFor({ state: 'detached' }); // cost fully paid → no more payment button
  const after = (await api(token, 'GET', `/api/equipment/${sold.id}`)).disposal;
  assert(after.collected === 10_000_000 && after.paid === 2_000_000 && after.proceedsOutstanding === 5_000_000, `collected / paid tracked (got ${JSON.stringify({ c: after.collected, p: after.paid })})`);
  await shot(page, 'kh-04-disposal', true);
  const vouchers = await api(token, 'GET', `/api/cash-vouchers?bankAccountId=${bank.id}&pageSize=10`);
  const rec = vouchers.items.find(v => v.direction === 'IN');
  await page.goto(`${BASE}/cash-vouchers/${rec.id}`);
  await page.getByText(new RegExp(`thanh lý theo biên bản ${dno}`)).waitFor();
  await page.getByRole('link', { name: sold.equipmentCode }).waitFor();
  step(`disposal ${dno}: suggested entries, receipt 10.000.000 (partial), payment 2.000.000 (full), over-payment refused, voucher links back`);

  // ---- asset count difference resolved line by line --------------------------------------------------------------------------------
  let count = await api(token, 'POST', '/api/asset-counts', { countDate: today, warehouseId: wh1.id, projectId: null, members: null, note: null });
  const ln = count.lines.find(l => l.equipmentId === moved.id);
  assert(count.lines.length === 1 && ln, 'the disposed asset is not counted');
  count = await api(token, 'PUT', `/api/asset-counts/${count.id}/lines/${ln.id}`, { result: 'ELSEWHERE', actualCondition: 'BROKEN', note: `Đang ở ${wh2.warehouseName}` });
  count = await api(token, 'POST', `/api/asset-counts/${count.id}/complete`, { conclusion: 'Chuyển sổ về bãi', rowVersion: count.rowVersion });
  await page.goto(`${BASE}/asset-counts`);
  await page.getByRole('table').getByRole('row', { name: new RegExp(count.countNo) }).waitFor();
  await page.goto(`${BASE}/asset-counts/${count.id}`);
  await page.getByText(/Còn 1 chênh lệch chưa xử lý/).waitFor();
  await page.getByRole('button', { name: `Xử lý chênh lệch ${moved.equipmentCode}` }).click();
  const xd = page.getByRole('dialog', { name: `Xử lý chênh lệch – ${moved.equipmentCode}` });
  const opts = await xd.getByLabel('Cách xử lý').locator('option').allInnerTexts();
  assert(opts.length === 4 && !opts.some(o => o.includes('Thanh lý')), `transfer / condition / no action offered, not disposal (got ${opts})`);
  await xd.getByLabel('Cách xử lý').selectOption('TRANSFER');
  await xd.getByRole('button', { name: 'Xác nhận xử lý' }).click();
  await xd.getByText('Chọn kho đang giữ tài sản.').waitFor();
  await xd.getByLabel('Kho đang giữ tài sản').selectOption(String(wh2.id));
  await shot(page, 'kh-05-resolve');
  await xd.getByRole('button', { name: 'Xác nhận xử lý' }).click();
  await xd.waitFor({ state: 'hidden' });
  await page.getByText('Mọi chênh lệch của biên bản đã được xử lý.').waitFor();
  await page.getByText(/Đã xử lý: Chuyển kho/).waitFor();
  const m = await api(token, 'GET', `/api/equipment/${moved.id}`);
  assert(m.currentWarehouseId === wh2.id && m.condition === 'BROKEN', `asset moved to ${wh2.warehouseCode} and marked broken (got ${m.currentWarehouseId} ${m.condition})`);
  await shot(page, 'kh-06-resolved', true);
  step(`count ${count.countNo}: difference resolved by transfer (+ condition), no disposal offered for a found asset`);

  // ---- output VAT register CSV ----------------------------------------------------------------------------------------------------
  await page.goto(`${BASE}/ar-invoices/vat-register`);
  await page.getByRole('heading', { name: 'Bảng kê thuế GTGT đầu ra' }).waitFor();
  const [dl] = await Promise.all([page.waitForEvent('download'), page.getByRole('button', { name: 'Tải CSV' }).click()]);
  const csv = fs.readFileSync(await dl.path(), 'utf8');
  assert(dl.suggestedFilename().startsWith('bang-ke-gtgt-dau-ra-') && csv.startsWith('﻿') && csv.includes('Doanh thu chưa thuế'), 'VAT register CSV downloaded');
  step('output VAT register downloads as CSV');

  // ---- mobile --------------------------------------------------------------------------------------------------------------
  const mctx = await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' });
  const mp = await mctx.newPage(); watch(mp, 'mobile');
  await login(mp);
  for (const url of ['/equipment-depreciation', `/equipment-depreciation/${runId}`, `/equipment/${sold.id}`, `/asset-counts/${count.id}`]) {
    await mp.goto(`${BASE}${url}`);
    await mp.getByRole('heading', { level: 1 }).first().waitFor();
    await mp.waitForLoadState('networkidle');
    const overflow = await mp.evaluate(() => document.documentElement.scrollWidth) - mp.viewportSize().width;
    assert(overflow <= 1, `mobile ${url}: no horizontal overflow (got ${overflow}px)`);
  }
  await shot(mp, 'kh-07-mobile', true);
  step('mobile: depreciation list / run, disposed asset, resolved count without page overflow');

  await browser.close();
  if (expected.length) problems.push(`expected refusals not seen: ${expected.join(', ')}`);
  if (problems.length) { console.error(problems.join('\n')); process.exit(1); }
  console.log('Depreciation / disposal / count resolution E2E passed.');
})().catch(e => { console.error(e); console.error(problems.join('\n')); process.exit(1); });
