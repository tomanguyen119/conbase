/*
 * Menu & mobile navigation, and signing a computer in by scanning its QR with the phone app. Real stack, no mocks.
 *   BASE_URL=http://localhost:5173 TENANT=DEMO ADMIN_USER=admin ADMIN_PASS=... node e2e/navigation.e2e.cjs
 * Desktop: grouped, collapsible menu → accent-free search → pin → icon rail.
 * Phone: "Menu" opens every function → search → navigate; QR scanner reads the computer's QR from a photo and from the live
 * camera (Chromium fake camera fed with the QR), then the number is picked and the computer is signed in.
 */
const { chromium, devices } = require('playwright');
const { execFileSync } = require('child_process');
const fs = require('fs');
const os = require('os');
const path = require('path');

const BASE = process.env.BASE_URL || 'http://localhost:5173';
const TENANT = process.env.TENANT || 'DEMO';
const ADMIN = process.env.ADMIN_USER || 'admin';
const ADMIN_PASS = process.env.ADMIN_PASS || 'Admin@123456';
const OUT = process.env.SHOTS || path.join(__dirname, 'screenshots');
fs.mkdirSync(OUT, { recursive: true });
const tmp = fs.mkdtempSync(path.join(os.tmpdir(), 'conbase-nav-'));

const problems = [];
function watch(page, tag) {
  page.on('console', m => { if (m.type() === 'error' && !/status of (40[0-4]|422)/.test(m.text())) problems.push(`[${tag}] console: ${m.text()}`); });
  page.on('pageerror', e => problems.push(`[${tag}] pageerror: ${e.message}`));
  page.on('response', r => { if (r.status() >= 500) problems.push(`[${tag}] ${r.status()} ${r.url()}`); });
}
const step = s => console.log(`✔ ${s}`);
const assert = (c, m) => { if (!c) throw new Error(m); };

async function login(page) {
  await page.goto(`${BASE}/login`);
  await page.getByLabel('Mã doanh nghiệp').fill(TENANT);
  await page.getByLabel('Tên đăng nhập').fill(ADMIN);
  await page.getByLabel(/^Mật khẩu\*?$/).fill(ADMIN_PASS);
  await page.getByRole('button', { name: 'Đăng nhập' }).click();
  await page.getByRole('heading', { name: 'Bảng điều khiển' }).first().waitFor({ timeout: 20000 });
}
/** Starts QR sign-in on a fresh computer and returns its page, the match number and a PNG of the QR. */
async function desktopQr(browser, tag) {
  const ctx = await browser.newContext({ viewport: { width: 1280, height: 860 }, locale: 'vi-VN' });
  const page = await ctx.newPage(); watch(page, tag);
  await page.goto(`${BASE}/login`);
  await page.getByRole('tab', { name: 'Mã QR' }).click();
  const img = page.getByRole('img', { name: /Mã QR đăng nhập/ });
  await img.waitFor();
  await page.waitForTimeout(500); // the dev server's StrictMode starts the panel twice: read the number that is on screen
  const match = Number((await page.getByLabel(/^Số xác nhận \d+$/).getAttribute('aria-label')).replace(/\D/g, ''));
  const png = path.join(tmp, `${tag}.png`);
  await img.screenshot({ path: png });
  return { ctx, page, match, png };
}
async function approve(phone, desk) {
  await phone.waitForURL(u => new URL(u).pathname === '/qr', { timeout: 20000 });
  const right = phone.getByRole('button', { name: `Số ${desk.match}` });
  await right.waitFor();
  assert(!phone.url().includes('#'), 'QR code left in the address bar');
  await right.click();
  await phone.getByText('Đã xác nhận').waitFor();
  await desk.page.getByRole('heading', { name: 'Bảng điều khiển' }).first().waitFor({ timeout: 20000 });
}

(async () => {
  const browser = await chromium.launch();
  try {
    // ---- 1. Desktop menu ----------------------------------------------------------------------------------------------------
    const dctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, locale: 'vi-VN' });
    const page = await dctx.newPage(); watch(page, 'desktop');
    await login(page);
    const side = page.getByRole('complementary', { name: 'Điều hướng chính' });
    const group = name => side.getByRole('button', { name: new RegExp(`^${name}`) });
    assert(await group('Tổng quan').getAttribute('aria-expanded') === 'true', 'Tổng quan opens by default');
    assert(await group('Hệ thống').getAttribute('aria-expanded') === 'false', 'admin group starts closed');
    assert(await side.getByRole('link', { name: 'Người dùng', exact: true }).count() === 0, 'closed group hides its items');
    await page.screenshot({ path: `${OUT}/nav-01-desktop.png` });
    await group('Hệ thống').click();
    await side.getByRole('link', { name: 'Người dùng', exact: true }).click();
    await page.getByRole('heading', { name: 'Người dùng', level: 1 }).waitFor();
    step('desktop: grouped menu, closed groups, open on demand');

    await page.reload();
    await group('Hệ thống').waitFor();
    assert(await group('Hệ thống').getAttribute('aria-expanded') === 'true', 'open groups are remembered');
    await page.keyboard.press('/');
    assert(await side.getByRole('searchbox', { name: 'Tìm chức năng' }).evaluate(e => e === document.activeElement), '"/" focuses the menu search');
    await page.keyboard.type('uy nhiem chi');
    await side.getByRole('region', { name: 'Kết quả tìm chức năng' }).getByRole('link', { name: 'Lệnh chi', exact: true }).waitFor();
    await page.screenshot({ path: `${OUT}/nav-02-desktop-search.png` });
    await page.keyboard.press('Enter');
    await page.getByRole('heading', { name: 'Lệnh chi', level: 1 }).waitFor();
    step('desktop: accent-free search, Enter opens the first result');

    await group('Kế toán & tài chính').waitFor();
    const row = name => side.locator('li').filter({ has: page.getByRole('link', { name, exact: true }) });
    await row('Lệnh chi').getByRole('button', { name: 'Ghim vào Truy cập nhanh' }).click();
    await side.getByRole('list', { name: 'Truy cập nhanh' }).getByRole('link', { name: 'Lệnh chi' }).waitFor();
    await page.screenshot({ path: `${OUT}/nav-03-desktop-pinned.png` });
    await page.getByRole('button', { name: 'Thu gọn thanh bên' }).click();
    await side.getByRole('list', { name: 'Truy cập nhanh' }).getByRole('link', { name: 'Lệnh chi' }).waitFor();
    await page.screenshot({ path: `${OUT}/nav-04-desktop-rail.png` });
    await side.getByRole('button', { name: 'Mở nhóm Kho công trình' }).click();
    await side.getByRole('link', { name: 'Kiểm kê', exact: true }).click();
    await page.getByRole('heading', { name: 'Kiểm kê', level: 1 }).waitFor();
    await row('Lệnh chi').first().getByRole('button', { name: 'Bỏ ghim khỏi Truy cập nhanh' }).click(); // leave the shared dev account as it was
    step('desktop: pin to "Truy cập nhanh", icon rail opens a group');

    // ---- 1b. Contracts by kind, each in its own module ------------------------------------------------------------------------
    if (await page.getByRole('button', { name: 'Mở rộng thanh bên' }).count()) await page.getByRole('button', { name: 'Mở rộng thanh bên' }).click();
    for (const [grp, name] of [['Kinh doanh', 'Hợp đồng chủ đầu tư'], ['Thi công', 'Hợp đồng thầu phụ'], ['Mua hàng', 'Hợp đồng nhà cung cấp'],
      ['Mua hàng', 'Hợp đồng dịch vụ'], ['Tài sản', 'Hợp đồng thuê thiết bị']]) {
      if (await group(grp).getAttribute('aria-expanded') === 'false') await group(grp).click();
      await side.getByRole('link', { name, exact: true }).click();
      await page.getByRole('heading', { name, level: 1 }).waitFor();
    }
    await page.getByRole('navigation', { name: 'Chức năng liên quan' }).getByRole('link', { name: 'Danh sách tài sản' }).waitFor();
    await page.screenshot({ path: `${OUT}/nav-09-contracts-rental.png` });
    await side.getByRole('link', { name: 'Hợp đồng thầu phụ', exact: true }).click();
    await page.getByRole('heading', { name: 'Hợp đồng thầu phụ', level: 1 }).waitFor();
    await page.waitForLoadState('networkidle');
    assert(await page.getByLabel('Lọc theo loại').count() === 0, 'one-type page has no type filter');
    const types = await page.getByRole('table').getByRole('row').count();
    if (types > 1) {
      await page.getByRole('table').getByRole('row').nth(1).click();
      await page.waitForURL(/\/contracts\/\d+$/);
      await page.getByRole('main').getByRole('link', { name: 'Hợp đồng thầu phụ' }).click(); // back to its own list
      await page.getByRole('heading', { name: 'Hợp đồng thầu phụ', level: 1 }).waitFor();
    }
    await page.getByRole('button', { name: 'Tạo hợp đồng thầu phụ' }).click();
    const opts = await page.getByRole('dialog').getByLabel(/^Loại hợp đồng/).locator('option').allTextContents();
    assert(opts.length === 1 && opts[0] === 'Thầu phụ', `subcontract page creates subcontracts only (${opts})`);
    await page.keyboard.press('Escape');
    await page.getByRole('link', { name: 'Xem tất cả hợp đồng' }).click();
    await page.getByRole('heading', { name: 'Tất cả hợp đồng', level: 1 }).waitFor();
    await page.screenshot({ path: `${OUT}/nav-10-contracts-all.png` });
    step('contracts: each kind in its module, own list/filters/related screens, detail links back');

    // ---- 2. Phone menu ------------------------------------------------------------------------------------------------------
    const mctx = await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' });
    const phone = await mctx.newPage(); watch(phone, 'phone');
    await login(phone);
    await phone.getByRole('button', { name: 'Menu', exact: true }).click();
    const menu = phone.getByRole('dialog', { name: 'Menu' });
    await menu.getByRole('searchbox', { name: 'Tìm chức năng' }).waitFor();
    await phone.screenshot({ path: `${OUT}/nav-05-phone-menu.png` });
    await menu.getByRole('button', { name: /^Phân tích & AI/ }).click();
    await menu.getByRole('link', { name: 'Báo cáo', exact: true }).waitFor();
    await phone.screenshot({ path: `${OUT}/nav-06-phone-menu-group.png` });
    await menu.getByRole('searchbox', { name: 'Tìm chức năng' }).fill('kho');
    await menu.getByRole('link', { name: 'Chứng từ kho', exact: true }).click();
    await phone.getByRole('heading', { name: 'Chứng từ kho', level: 1 }).waitFor();
    assert(await phone.getByRole('dialog').count() === 0, 'menu closes after choosing a function');
    const overflow = (await phone.evaluate(() => document.documentElement.scrollWidth)) - phone.viewportSize().width;
    assert(overflow <= 1, `phone horizontal overflow ${overflow}px`);
    step('phone: Menu (top left) offers every function, search and navigate');

    // ---- 3. QR from a photo ---------------------------------------------------------------------------------------------------
    await phone.getByRole('button', { name: 'Tài khoản' }).click();
    await phone.getByRole('dialog', { name: 'Tài khoản' }).getByRole('link', { name: 'Quét QR đăng nhập máy tính' }).click();
    await phone.getByRole('heading', { name: 'Quét QR đăng nhập máy tính' }).waitFor();
    await phone.screenshot({ path: `${OUT}/nav-07-phone-scan-nocamera.png` });
    const d1 = await desktopQr(browser, 'qr-photo');
    await phone.getByLabel('Ảnh chụp mã QR').setInputFiles(d1.png);
    await approve(phone, d1);
    step('QR: photo of the computer\'s QR → pick the number → computer signed in');

    // a QR of another site is refused and nothing is sent
    const evil = path.join(tmp, 'evil.png');
    const ep = await mctx.newPage();
    await ep.setContent('<div id="q"></div>');
    const dataUrl = await (async () => {
      const qrgen = fs.readFileSync(require.resolve('qrcode-generator'), 'utf8');
      await ep.addScriptTag({ content: qrgen });
      return ep.evaluate(() => { const q = window.qrcode(0, 'M'); q.addData('https://evil.example/qr#c=' + 'A'.repeat(43)); q.make(); return q.createDataURL(8, 16); });
    })();
    fs.writeFileSync(evil, Buffer.from(dataUrl.split(',')[1], 'base64'));
    await ep.close();
    await phone.goto(`${BASE}/qr/scan`);
    let scanned = false;
    phone.on('request', r => { if (r.url().includes('/api/security/qr/')) scanned = true; });
    await phone.getByLabel('Ảnh chụp mã QR').setInputFiles(evil);
    await phone.getByText(/Mã QR này thuộc địa chỉ khác \(evil\.example\)/).waitFor();
    assert(!scanned && new URL(phone.url()).pathname === '/qr/scan', 'a foreign QR must not reach the server');
    step('QR: a code of another site is refused on the phone');

    // ---- 4. QR from the live camera -------------------------------------------------------------------------------------------
    const d2 = await desktopQr(browser, 'qr-camera');
    const y4m = path.join(tmp, 'qr.y4m');
    execFileSync('ffmpeg', ['-y', '-loglevel', 'error', '-loop', '1', '-i', d2.png, '-vf', 'pad=640:480:(ow-iw)/2:(oh-ih)/2:white,format=yuv420p', '-t', '2', '-r', '10', y4m]);
    const cam = await chromium.launch({ args: ['--use-fake-ui-for-media-stream', '--use-fake-device-for-media-stream', `--use-file-for-fake-video-capture=${y4m}`] });
    try {
      const cctx = await cam.newContext({ ...devices['Pixel 7'], locale: 'vi-VN', permissions: ['camera'] });
      const cp = await cctx.newPage(); watch(cp, 'phone-camera');
      await login(cp);
      await cp.getByRole('button', { name: 'Tài khoản' }).click(); // avatar at the top right opens the full-screen account menu
      await cp.getByRole('dialog', { name: 'Tài khoản' }).getByRole('link', { name: 'Quét QR đăng nhập máy tính' }).click();
      await approve(cp, d2);
      await cp.screenshot({ path: `${OUT}/nav-08-phone-qr-approved.png` });
    } finally { await cam.close(); }
    step('QR: live camera reads the computer\'s QR → number → computer signed in');
  } finally {
    await browser.close();
    fs.rmSync(tmp, { recursive: true, force: true });
  }
  if (problems.length) { console.error('Problems:\n' + problems.join('\n')); process.exit(1); }
  console.log('navigation E2E passed');
})().catch(e => { console.error(e); process.exit(1); });
