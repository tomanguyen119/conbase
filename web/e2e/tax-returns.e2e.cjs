/*
 * Tax returns (V055) against a running stack (API + web). No mocks.
 *   BASE_URL=http://localhost:5173 TENANT=DEMO ADMIN_USER=admin ADMIN_PASS=... node e2e/tax-returns.e2e.cjs
 * UI: list → new 01/GTGT draft for the quarter that ended last → type [22]/[39a], save (recomputed, "Nhập tay") → invalid figure refused →
 * registers, CSV, print (draft banner) → finalize (read-only) → supplement keeps the typed figures → cancel both with a reason →
 * provisional CIT sheet → phone. Every return made is cancelled at the end (kept, never deleted), so later runs start clean.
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


(async () => {
  const token = await loginApi(ADMIN, ADMIN_PASS);
  const t = new Date(Date.now() + 7 * 3600_000);
  const m = t.getUTCMonth() + 1;
  const q = Math.ceil(m / 3);
  const vatYear = q === 1 ? t.getUTCFullYear() - 1 : t.getUTCFullYear();
  const vatQ = q === 1 ? 4 : q - 1;
  // leftovers of an earlier run for the same periods are cancelled first (never deleted)
  for (const r of await api(token, 'GET', `/api/gl/tax-returns?year=${vatYear}`))
    if (r.status !== 'CANCELLED' && r.periodKind === 'Q' && r.periodNo === vatQ) {
      for (const x of (await api(token, 'GET', `/api/gl/tax-returns?year=${vatYear}`)).filter(y => y.formCode === r.formCode && y.periodNo === vatQ && y.status !== 'CANCELLED').sort((a, b) => b.supplementNo - a.supplementNo))
        await call(token, 'POST', `/api/gl/tax-returns/${x.id}/cancel`, { reason: 'Dọn dữ liệu E2E cũ' });
    }
  step(`setup: VAT return for Q${vatQ}/${vatYear}`);

  const browser = await chromium.launch();
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, deviceScaleFactor: 1, locale: 'vi-VN', acceptDownloads: true });
  const page = await ctx.newPage(); watch(page, 'desktop');
  const made = [];
  try {
    await login(page);

    // ---- menu → list → new VAT draft for the quarter that ended last
    await page.goto(`${BASE}/gl/tax-returns`);
    await page.getByRole('heading', { name: 'Tờ khai thuế', exact: true }).waitFor();
    await page.getByLabel('Loại tờ khai').selectOption('01/GTGT');
    await page.getByLabel('Kê khai').selectOption('Q');
    assert(await page.getByLabel('Quý').inputValue() === String(vatQ), 'default quarter is the last one that ended');
    await shot(page, 'tax-01-list', true);
    await page.getByRole('button', { name: 'Lập bản nháp' }).click();
    await page.getByRole('heading', { name: /Tờ khai thuế giá trị gia tăng \(mẫu 01\/GTGT\)/ }).waitFor();
    const id = Number(page.url().split('/').pop());
    made.push(id);
    await page.getByRole('rowheader', { name: 'Thuế GTGT còn phải nộp trong kỳ' }).waitFor();
    assert(await page.getByText('Bản nháp: số liệu tính lại').count() === 1, 'draft is live');
    step(`VAT draft #${id} created and computed`);

    // ---- type [22] and [39a], save → recomputed, marked as typed
    await page.getByLabel(/^\[22\]/).fill('1.000.000');
    await page.getByLabel(/^\[39a\]/).fill('0');
    await page.getByText('Có thay đổi chưa lưu').waitFor();
    await page.getByRole('button', { name: 'Lưu và tính lại' }).click();
    await page.getByText('Đã lưu và tính lại tờ khai.').waitFor();
    assert(await page.getByText('Nhập tay', { exact: true }).count() === 2, 'two typed indicators');
    const d1 = await api(token, 'GET', `/api/gl/tax-returns/${id}`);
    assert(d1.lines.find(l => l.code === '22').amount === 1000000, '[22] saved');
    await page.getByLabel(/^\[42\]/).fill('1,5');
    await page.getByRole('button', { name: 'Lưu và tính lại' }).click();
    await page.getByText('Chỉ tiêu [42]: nhập số đồng nguyên không âm').waitFor();
    await page.getByLabel(/^\[42\]/).fill('');
    await shot(page, 'tax-02-vat-draft', true);
    step('typed indicators saved; invalid figure refused in the browser');

    // ---- registers, CSV, print
    await page.getByRole('heading', { name: 'Bán ra theo thuế suất' }).waitFor();
    await page.getByRole('heading', { name: /Chứng từ có thuế GTGT đầu vào/ }).waitFor();
    const [dl] = await Promise.all([page.waitForEvent('download'), page.getByRole('button', { name: 'Tải CSV' }).click()]);
    assert(/^01-GTGT_\d{8}-\d{8}\.csv$/.test(dl.suggestedFilename()), `csv name ${dl.suggestedFilename()}`);
    const [print] = await Promise.all([ctx.waitForEvent('page'), page.getByRole('link', { name: /^In/ }).click()]);
    watch(print, 'print');
    await print.getByRole('heading', { name: /TỜ KHAI THUẾ GIÁ TRỊ GIA TĂNG/i }).waitFor();
    await print.getByText('BẢN NHÁP – CHƯA CHỐT').waitFor();
    await shot(print, 'tax-03-print', true);
    await print.close();
    step(`registers shown; CSV ${dl.suggestedFilename()}; print page`);

    // ---- finalize → frozen; supplement; cancel both
    await page.getByLabel(/^\[42\]/).fill('');
    await page.reload();
    await page.getByRole('button', { name: 'Chốt tờ khai' }).click();
    await page.getByRole('dialog').getByRole('button', { name: 'Chốt tờ khai' }).click();
    await page.getByText('Đã chốt tờ khai.').waitFor({ timeout: 60000 });
    await page.getByRole('button', { name: 'Lập tờ khai bổ sung' }).waitFor();
    assert(await page.getByRole('button', { name: 'Lưu và tính lại' }).count() === 0, 'finalized return is read-only');
    await shot(page, 'tax-04-final', true);
    await page.getByRole('button', { name: 'Lập tờ khai bổ sung' }).click();
    await page.getByRole('heading', { name: /bổ sung lần 1/ }).waitFor();
    const sup = Number(page.url().split('/').pop());
    made.push(sup);
    assert((await api(token, 'GET', `/api/gl/tax-returns/${sup}`)).lines.find(l => l.code === '22').isManual, 'supplement keeps the typed figures');
    await page.getByRole('heading', { name: 'Giải trình khai bổ sung (01/KHBS)' }).waitFor();
    await page.getByText('Tiền chậm nộp ước tính', { exact: false }).first().waitFor();
    await shot(page, 'tax-05-khbs', true);
    await page.getByRole('button', { name: 'Hủy bản nháp' }).click();
    let dlg = page.getByRole('dialog');
    await dlg.getByLabel(/Lý do hủy/).fill('Kiểm thử E2E');
    await dlg.getByRole('button', { name: 'Hủy tờ khai' }).click();
    await page.getByText('Đã hủy tờ khai.').waitFor();
    await page.goto(`${BASE}/gl/tax-returns/${id}`);
    await page.getByRole('button', { name: 'Hủy tờ khai đã chốt' }).click();
    dlg = page.getByRole('dialog');
    await dlg.getByLabel(/Lý do hủy/).fill('Kiểm thử E2E');
    await dlg.getByRole('button', { name: 'Hủy tờ khai' }).click();
    await page.getByText('Đã hủy tờ khai.').waitFor();
    step('finalized (read-only) → supplement keeps typed figures → both cancelled with a reason');

    // ---- provisional CIT sheet from the UI
    await page.goto(`${BASE}/gl/tax-returns`);
    await page.getByLabel('Loại tờ khai').selectOption('TNDN_Q');
    await page.getByLabel(/Thuế suất/).fill('20');
    await page.getByRole('button', { name: 'Lập bản nháp' }).click();
    await page.getByRole('heading', { name: 'Bảng tính thuế TNDN tạm nộp quý' }).waitFor();
    made.push(Number(page.url().split('/').pop()));
    await page.getByRole('rowheader', { name: 'Số thuế TNDN tạm nộp quý này' }).waitFor();
    await shot(page, 'tax-05-cit-quarter', true);
    step('provisional CIT sheet computed from B02');

    // ---- phone
    const phone = await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' });
    const mp = await phone.newPage(); watch(mp, 'mobile');
    await login(mp);
    await mp.goto(`${BASE}/gl/tax-returns/${id}`);
    await mp.getByRole('rowheader', { name: 'Thuế GTGT còn phải nộp trong kỳ' }).waitFor();
    await shot(mp, 'tax-06-mobile');
    await phone.close();
    step('return on a phone');
  } catch (e) {
    await shot(page, 'tax-error', true).catch(() => {});
    problems.push(String(e && e.stack || e));
  } finally {
    for (const id of made) {
      const d = await call(token, 'GET', `/api/gl/tax-returns/${id}`);
      if (d.json?.data?.return?.status && d.json.data.return.status !== 'CANCELLED') await call(token, 'POST', `/api/gl/tax-returns/${id}/cancel`, { reason: 'Dọn dữ liệu E2E' });
    }
    await browser.close();
  }
  if (expected.length) problems.push(`expected errors not seen: ${expected.join(', ')}`);
  if (problems.length) { console.error('✘ problems:\n' + problems.join('\n')); process.exit(1); }
  console.log('✔ tax returns E2E passed');
})().catch(e => { console.error(e); process.exit(1); });
