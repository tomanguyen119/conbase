/*
 * Thư viện dự toán (docs/19, giai đoạn 3). Real stack, no mocks. All data created here is test data marked "E2E" – not real norms or prices.
 *   BASE_URL=http://localhost:5173 TENANT=DEMO ADMIN_USER=admin ADMIN_PASS=... node e2e/estimate-library.e2e.cjs
 * Menu → văn bản pháp lý (xác nhận) → bộ định mức Nhà nước: nhập tệp (xem trước lỗi → sửa → nhập) → phát hành → chỉ xem
 * → bộ doanh nghiệp kế thừa → tra cứu (mã, gần đúng) → so sánh giữa các bộ → bộ giá: thêm giá, so sánh.
 */
const { chromium } = require('playwright');
const fs = require('fs');
const os = require('os');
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
async function apiStatus(token, method, url, body) {
  const r = await fetch(BASE + url, { method, headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${token}` }, body: body ? JSON.stringify(body) : undefined });
  return { status: r.status, body: await r.json().catch(() => null) };
}
async function login(page) {
  await page.goto(`${BASE}/login`);
  await page.getByLabel('Mã doanh nghiệp').fill(TENANT);
  await page.getByLabel('Tên đăng nhập').fill(ADMIN);
  await page.getByLabel(/^Mật khẩu\*?$/).fill(ADMIN_PASS);
  await page.getByRole('button', { name: 'Đăng nhập' }).click();
  await page.getByRole('heading', { name: 'Bảng điều khiển' }).first().waitFor({ timeout: 20000 });
}
const csv = rows => rows.map(r => r.map(v => `"${String(v).replace(/"/g, '""')}"`).join(',')).join('\r\n');

(async () => {
  const token = (await api('', 'POST', '/api/auth/login', { tenantCode: TENANT, userName: ADMIN, password: ADMIN_PASS })).accessToken;
  const s = Date.now().toString().slice(-6);
  const doc = await api(token, 'POST', '/api/est-library/legal-docs', { docNo: `E2E-${s}/TT`, title: 'Văn bản thử nghiệm E2E', docKind: 'CIRCULAR', effectiveFrom: '2024-01-01' });
  const gov = await api(token, 'POST', '/api/est-library/norm-sets', { setCode: `E2E-GOV-${s}`, setName: 'Bộ định mức thử nghiệm E2E', sourceType: 'GOVERNMENT', legalDocumentId: doc.id, effectiveFrom: '2024-06-01' });
  step(`API: văn bản ${doc.docNo} (chưa xác nhận), bộ ${gov.setCode} (nháp)`);

  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'estlib-'));
  const head = ['Chương', 'Mã hiệu', 'Tên công tác', 'Đơn vị', 'Thành phần công việc', 'Loại', 'Mã tài nguyên', 'Tên tài nguyên', 'Đơn vị tài nguyên', 'Hao phí'];
  const good = [head,
    ['E2E chương 1', `E2E.${s}1`, 'Bê tông lót móng thử nghiệm đá 4x6', 'm3', '', 'Vật liệu', `E2EVL${s}`, 'Xi măng thử nghiệm', 'kg', '230'],
    ['E2E chương 1', `E2E.${s}1`, 'Bê tông lót móng thử nghiệm đá 4x6', 'm3', '', 'Nhân công', `E2ENC${s}`, 'Nhân công thử nghiệm 3/7', 'công', '1,42'],
    ['E2E chương 1', `E2E.${s}2`, 'Xây tường gạch thử nghiệm', 'm3', '', 'Vật liệu', `E2EVL${s}`, 'Xi măng thử nghiệm', 'kg', '55'],
  ];
  const bad = good.map((r, i) => (i === 3 ? [...r.slice(0, 9), 'abc'] : r));
  const badFile = path.join(dir, 'dinh-muc-loi.csv'); fs.writeFileSync(badFile, '\ufeff' + csv(bad));
  const goodFile = path.join(dir, 'dinh-muc.csv'); fs.writeFileSync(goodFile, '\ufeff' + csv(good));

  const browser = await chromium.launch();
  for (const vp of [{ name: 'desktop', width: 1440, height: 900 }, { name: 'mobile', width: 390, height: 844 }]) {
    const ctx = await browser.newContext({ viewport: { width: vp.width, height: vp.height }, deviceScaleFactor: 1 });
    const page = await ctx.newPage(); watch(page, vp.name);
    await login(page);
    if (vp.name === 'mobile') {
      await page.goto(`${BASE}/est-library/norm-lookup`);
      await page.getByRole('heading', { name: 'Tra cứu định mức' }).waitFor();
      await page.getByLabel('Từ khóa tra cứu định mức').fill(`E2E.${s}`);
      await page.getByText('Bê tông lót móng thử nghiệm đá 4x6').first().waitFor({ timeout: 15000 });
      await page.screenshot({ path: path.join(OUT, 'estlib-lookup-mobile.png'), fullPage: true });
      step('Mobile: tra cứu theo mã hiển thị đúng');
      await ctx.close(); continue;
    }

    // menu group
    await page.getByRole('button', { name: /Thư viện dự toán/ }).first().click().catch(() => {});
    await page.getByRole('link', { name: 'Bộ định mức' }).first().click();
    await page.getByRole('heading', { name: 'Bộ định mức' }).waitFor();
    await page.goto(`${BASE}/est-library/norm-sets/${gov.id}`);
    await page.getByRole('heading', { name: new RegExp(gov.setCode) }).waitFor();
    await page.getByRole('button', { name: 'Nhập tệp' }).click();
    const dlg = page.getByRole('dialog');
    await dlg.locator('input[type=file]').setInputFiles(badFile);
    await dlg.getByRole('button', { name: 'Xem trước' }).click();
    await dlg.getByText(/Dòng 4:/).waitFor();
    assert(await dlg.getByRole('button', { name: 'Nhập', exact: true }).isDisabled(), 'Có lỗi thì không được nhập');
    step('Nhập tệp: lỗi hao phí dòng 4 được báo, nút Nhập bị khóa');
    await dlg.locator('input[type=file]').setInputFiles(goodFile);
    await dlg.getByRole('button', { name: 'Xem trước' }).click();
    await dlg.getByText('Tệp hợp lệ', { exact: false }).waitFor();
    await page.screenshot({ path: path.join(OUT, 'estlib-import-preview.png') });
    await dlg.getByRole('button', { name: 'Nhập', exact: true }).click();
    await page.getByRole('row', { name: new RegExp(`E2E.${s}1`) }).waitFor();
    step('Nhập tệp: 2 định mức, tài nguyên mới được tạo');

    const cur = await api(token, 'GET', `/api/est-library/norm-sets/${gov.id}`);
    const early = await apiStatus(token, 'POST', `/api/est-library/norm-sets/${gov.id}/publish`, { rowVersion: cur.rowVersion });
    assert(early.status === 422 && early.body?.error?.code === 'LEGAL_NOT_VERIFIED', `Phát hành khi văn bản chưa xác nhận phải bị chặn: ${early.status} ${early.body?.error?.code}`);
    step('API: chưa xác nhận văn bản → không phát hành được (LEGAL_NOT_VERIFIED)');
    await page.goto(`${BASE}/est-library/legal-docs`);
    await page.getByRole('heading', { name: 'Văn bản pháp lý' }).waitFor();
    await page.getByRole('button', { name: `Xác nhận hiệu lực ${doc.docNo}` }).click();
    await page.getByRole('dialog').getByRole('button', { name: 'Xác nhận' }).click();
    await page.getByRole('row', { name: new RegExp(doc.docNo) }).getByText('Đã xác nhận').waitFor();
    step('Văn bản pháp lý: xác nhận hiệu lực từ giao diện');
    await page.goto(`${BASE}/est-library/norm-sets/${gov.id}`);
    await page.getByRole('heading', { name: new RegExp(gov.setCode) }).waitFor();

    await page.getByRole('button', { name: 'Phát hành' }).click();
    await page.getByRole('dialog').getByRole('button', { name: 'Phát hành' }).click();
    await page.getByText(/chỉ xem/).first().waitFor();
    assert(await page.getByRole('button', { name: 'Thêm định mức' }).count() === 0, 'Bộ Nhà nước đã phát hành không được thêm định mức');
    await page.getByRole('row', { name: new RegExp(`E2E.${s}1`) }).click();
    await page.getByRole('dialog').getByText(`E2ENC${s}`, { exact: false }).waitFor();
    assert(await page.getByRole('dialog').getByRole('button', { name: 'Lưu' }).count() === 0, 'Định mức bộ Nhà nước phải chỉ xem');
    await page.screenshot({ path: path.join(OUT, 'estlib-norm-readonly.png') });
    await page.getByRole('dialog').getByText('Đóng', { exact: true }).click();
    const n1 = (await api(token, 'GET', `/api/est-library/norm-sets/${gov.id}/norms?search=E2E.${s}1`)).items[0];
    const locked = await apiStatus(token, 'PUT', `/api/est-library/norms/${n1.id}`, { normCode: n1.normCode, workName: 'sửa', uomText: 'm3', components: [] });
    assert(locked.status === 422, `Sửa định mức bộ đã phát hành phải bị chặn ở server: ${locked.status}`);
    step('Phát hành: bộ Nhà nước chỉ xem trên giao diện và bị chặn ở server');

    // enterprise book inheriting the official one, then change one consumption
    await page.goto(`${BASE}/est-library/norm-sets`);
    await page.getByRole('button', { name: 'Tạo bộ định mức' }).click();
    const nd = page.getByRole('dialog');
    await nd.getByLabel(/^Mã bộ/).fill(`E2E-DN-${s}`);
    await nd.getByLabel(/^Tên bộ định mức/).fill('Bộ định mức doanh nghiệp thử nghiệm E2E');
    await nd.getByLabel(/^Sao chép định mức từ bộ/).selectOption({ label: new RegExp(`E2E-GOV-${s}`) }).catch(async () => {
      const v = await nd.getByLabel(/^Sao chép định mức từ bộ/).locator('option', { hasText: `E2E-GOV-${s}` }).getAttribute('value');
      await nd.getByLabel(/^Sao chép định mức từ bộ/).selectOption(v);
    });
    await nd.getByRole('button', { name: 'Lưu' }).click();
    await page.getByRole('heading', { name: new RegExp(`E2E-DN-${s}`) }).waitFor();
    await page.getByRole('row', { name: new RegExp(`E2E.${s}1`) }).click();
    const q = page.getByRole('dialog').getByLabel('Hao phí dòng 1');
    await q.fill('240');
    await page.getByRole('dialog').getByRole('button', { name: 'Lưu' }).click();
    await page.getByRole('row', { name: new RegExp(`E2E.${s}1`) }).getByText('Đã thay đổi').waitFor();
    step('Bộ doanh nghiệp: kế thừa bộ Nhà nước, sửa hao phí → đánh dấu “Đã thay đổi”');

    await page.goto(`${BASE}/est-library/norm-lookup`);
    await page.getByLabel('Từ khóa tra cứu định mức').fill('be tong lot mong thu nghiem');
    const hit = page.getByRole('listitem').filter({ hasText: `E2E.${s}1` }).first();
    await hit.waitFor({ timeout: 15000 });
    await hit.getByRole('button', { name: 'So sánh các bộ' }).click();
    const cd = page.getByRole('dialog');
    await cd.getByRole('columnheader', { name: new RegExp(`E2E-DN-${s}`) }).waitFor();
    assert(await cd.getByText('240').count() > 0 && await cd.getByText('230').count() > 0, 'So sánh phải thấy 230 và 240');
    await page.screenshot({ path: path.join(OUT, 'estlib-compare.png') });
    await cd.getByText('Đóng', { exact: true }).click();
    step('Tra cứu không dấu tìm được định mức; so sánh hiển thị 230 ↔ 240');

    // price books
    const res = (await api(token, 'GET', `/api/est-library/resources?search=E2EVL${s}`)).items[0];
    const pa = await api(token, 'POST', '/api/est-library/price-sets', { setCode: `E2E-GIA-A-${s}`, setName: 'Bảng giá thử nghiệm A', sourceType: 'MARKET_SURVEY', currencyCode: 'VND' });
    const pb = await api(token, 'POST', '/api/est-library/price-sets', { setCode: `E2E-GIA-B-${s}`, setName: 'Bảng giá thử nghiệm B', sourceType: 'MARKET_SURVEY', currencyCode: 'VND' });
    await api(token, 'POST', `/api/est-library/price-sets/${pb.id}/prices/batch`, { upserts: [{ resourceId: res.id, unitPrice: 1800 }], deletes: [] });
    await page.goto(`${BASE}/est-library/price-sets/${pa.id}`);
    await page.getByRole('button', { name: 'Thêm đơn giá' }).click();
    const pd = page.getByRole('dialog');
    await pd.getByRole('combobox').fill(`E2EVL${s}`);
    await page.getByRole('option', { name: new RegExp(`E2EVL${s}`) }).click();
    await pd.getByLabel(/^Đơn giá/).fill('1650');
    await pd.getByRole('button', { name: 'Lưu' }).click();
    await page.getByRole('row', { name: new RegExp(`E2EVL${s}`) }).waitFor();
    await page.getByRole('button', { name: 'So sánh' }).click();
    const sd = page.getByRole('dialog');
    const v = await sd.getByLabel('So với bộ giá').locator('option', { hasText: `E2E-GIA-B-${s}` }).getAttribute('value');
    await sd.getByLabel('So với bộ giá').selectOption(v);
    await sd.getByRole('button', { name: 'So sánh', exact: true }).click();
    await sd.getByText('+150').waitFor();
    await page.screenshot({ path: path.join(OUT, 'estlib-price-compare.png') });
    step('Bộ giá: thêm đơn giá 1.650, so sánh với bộ B (1.800) → chênh +150');
    await ctx.close();
  }
  await browser.close();
  fs.rmSync(dir, { recursive: true, force: true });
  if (problems.length) { console.error(problems.join('\n')); process.exit(1); }
  console.log('E2E thư viện dự toán: OK');
})().catch(e => { console.error(e); if (problems.length) console.error(problems.join('\n')); process.exit(1); });
