/*
 * Export Security Pipeline end-to-end (docs/27-export-inventory.md) against a running stack (API + web):
 *   BASE_URL=http://localhost:5173 ADMIN_USER=admin ADMIN_PASS=... node e2e/export-pipeline.e2e.cjs
 * Desktop: the admin downloads real files through the UI – partners Excel, projects Excel, a PDF document from the document library and a
 * report as CSV and Excel – and each downloaded file is opened (XLSX unzipped and its sheet read, PDF signature checked, CSV read back).
 * Every file response must carry the pipeline headers (X-Export-Audit-Id, X-Export-Watermarked) and Cache-Control private, no-store.
 * The IFC model (seeded through the API and processed by the background job) is fetched and must come back byte-identical (structure untouched).
 * Mobile: the document library downloads the same PDF from the card list without horizontal overflow.
 * Fails on console errors, unexpected 4xx/5xx or mobile overflow; screenshots to e2e/screenshots/.
 */
const { chromium, devices } = require('playwright');
const fs = require('fs');
const path = require('path');
const { unzipSync, strFromU8 } = require('fflate');

const BASE = process.env.BASE_URL || 'http://localhost:5173';
const TENANT = process.env.TENANT || 'DEMO';
const ADMIN = process.env.ADMIN_USER || 'admin';
const ADMIN_PASS = process.env.ADMIN_PASS || 'Admin@123456';
const OUT = process.env.SHOTS || path.join(__dirname, 'screenshots');
const IFC = path.join(__dirname, '..', '..', 'tests', 'fixtures', 'bim', 'building-v1.ifc');
const run = Date.now().toString().slice(-6);
fs.mkdirSync(OUT, { recursive: true });

const problems = [];
function watch(page, tag) {
  page.on('console', m => {
    if (m.type() !== 'error' || /status of 4\d\d/.test(m.text())) return;
    problems.push(`[${tag}] console: ${m.text()}`);
  });
  page.on('response', r => {
    if (r.status() === 401 && r.url().endsWith('/api/auth/refresh') && new URL(page.url()).pathname === '/login') return;
    if (r.status() >= 400 && r.url().includes('/api/')) problems.push(`[${tag}] unexpected ${r.status()} ${r.request().method()} ${r.url()}`);
  });
  page.on('pageerror', e => problems.push(`[${tag}] pageerror: ${e.message}`));
}
const step = s => console.log(`✔ ${s}`);
const shot = (p, name) => p.screenshot({ path: `${OUT}/${name}.png` });
const assert = (c, msg) => { if (!c) throw new Error(`ASSERT: ${msg}`); };
const sleep = ms => new Promise(r => setTimeout(r, ms));

async function call(token, method, url, body, tries = 0) {
  const isForm = body instanceof FormData;
  const r = await fetch(BASE + url, {
    method, headers: { ...(isForm ? {} : { 'Content-Type': 'application/json' }), Authorization: `Bearer ${token}` },
    body: body ? (isForm ? body : JSON.stringify(body)) : undefined,
  });
  if (r.status === 429 && tries < 3) { await sleep(Number(r.headers.get('retry-after') || 30) * 1000); return call(token, method, url, body, tries + 1); }
  return r;
}
async function api(token, method, url, body) {
  const r = await call(token, method, url, body);
  const json = await r.json().catch(() => null);
  if (r.status >= 300) throw new Error(`${method} ${url} → ${r.status} ${JSON.stringify(json?.error)}`);
  return json.data;
}

async function login(page, user, pass) {
  await page.goto(`${BASE}/login`);
  await page.getByLabel('Tên đăng nhập').fill(user);
  await page.getByLabel(/^Mật khẩu\*?$/).fill(pass);
  await page.getByRole('button', { name: 'Đăng nhập' }).click();
  await page.getByRole('heading', { name: 'Bảng điều khiển' }).locator('visible=true').first().waitFor();
}

function checkHeaders(res, what) {
  const h = res.headers();
  assert(res.status() === 200, `${what}: HTTP 200 (got ${res.status()})`);
  assert('x-export-audit-id' in h, `${what}: X-Export-Audit-Id header present`);
  assert(['true', 'false'].includes(h['x-export-watermarked']), `${what}: X-Export-Watermarked header (got ${h['x-export-watermarked']})`);
  assert(/no-store/.test(h['cache-control'] || '') && /private/.test(h['cache-control'] || ''), `${what}: Cache-Control private, no-store (got ${h['cache-control']})`);
  assert(h['x-content-type-options'] === 'nosniff', `${what}: nosniff`);
  assert(/attachment/.test(h['content-disposition'] || ''), `${what}: Content-Disposition attachment`);
}

/** Clicks, waits for the file response AND the browser download; returns the saved bytes + suggested name. */
async function download(page, urlPart, click, what) {
  const [res, dl] = await Promise.all([
    page.waitForResponse(r => r.url().includes(urlPart) && r.request().method() === 'GET', { timeout: 30000 }),
    page.waitForEvent('download', { timeout: 30000 }),
    click(),
  ]);
  checkHeaders(res, what);
  const file = path.join(OUT, `dl-${run}-${dl.suggestedFilename()}`);
  await dl.saveAs(file);
  return { bytes: fs.readFileSync(file), name: dl.suggestedFilename(), file };
}

function readXlsx(bytes, what) {
  assert(bytes[0] === 0x50 && bytes[1] === 0x4b, `${what}: XLSX is a zip`);
  const z = unzipSync(new Uint8Array(bytes));
  assert(z['xl/workbook.xml'] && z['[Content_Types].xml'], `${what}: XLSX has a workbook`);
  const sheet = Object.keys(z).find(k => /^xl\/worksheets\/sheet\d+\.xml$/.test(k));
  assert(sheet, `${what}: XLSX has a worksheet`);
  const xml = strFromU8(z[sheet]);
  // text cells are either shared strings or inline strings, depending on the writer
  const strings = (z['xl/sharedStrings.xml'] ? strFromU8(z['xl/sharedStrings.xml']) : '') + xml;
  const rows = (xml.match(/<(x:)?row[ >]/g) || []).length;
  return { strings, rows };
}

(async () => {
  // ---------- seed through the API (the UI flows below are what is under test)
  const token = (await api('', 'POST', '/api/auth/login', { tenantCode: TENANT, userName: ADMIN, password: ADMIN_PASS })).accessToken;
  const pdf = Buffer.from(`%PDF-1.4\n1 0 obj<</Type/Catalog/Pages 2 0 R>>endobj\n2 0 obj<</Type/Pages/Kids[]/Count 0>>endobj\ntrailer<</Root 1 0 R>>\n%%EOF\n`);
  const title = `Biên bản E2E xuất ${run}`;
  const form = new FormData();
  form.append('file', new Blob([pdf], { type: 'application/pdf' }), `bien-ban-${run}.pdf`);
  form.append('title', title);
  form.append('category', 'CONTRACT');
  form.append('confidentiality', 'CONFIDENTIAL');
  const doc = await api(token, 'POST', '/api/documents', form);
  const investor = await api(token, 'POST', '/api/partners', { partnerName: `Chủ đầu tư E2E ${run}`, partnerType: 'ORGANIZATION', isInvestor: true, isCustomer: true, status: 'ACTIVE' });
  await api(token, 'POST', '/api/projects', { projectName: `Dự án E2E xuất ${run}`, investorPartnerId: investor.id, contractValue: 1250000000, budgetAmount: 1100000000,
    currencyCode: 'VND', startDate: '2026-01-01', plannedEndDate: '2026-12-31', projectManagerUserId: null, location: 'TP. Hồ Chí Minh' });
  const projects = await api(token, 'GET', '/api/projects?pageSize=5');
  const report = await api(token, 'POST', '/api/reports', {
    reportName: `Danh sách dự án E2E ${run}`, sourceCode: 'PROJECT', isShared: false,
    query: { columns: [{ field: 'projectCode' }, { field: 'projectName' }], filters: [], sort: [], limit: null },
  });
  step(`seeded document ${doc.documentNo} and report #${report.id}`);

  const browser = await chromium.launch();
  try {
    // ---------- desktop
    const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, acceptDownloads: true });
    const page = await ctx.newPage();
    watch(page, 'desktop');
    await login(page, ADMIN, ADMIN_PASS);

    await page.goto(`${BASE}/partners`);
    await page.getByRole('heading', { name: 'Chủ đầu tư & đối tác' }).waitFor();
    const partners = await download(page, '/api/partners/export', () => page.getByRole('button', { name: 'Xuất Excel' }).click(), 'partners xlsx');
    const px = readXlsx(partners.bytes, 'partners xlsx');
    assert(px.strings.includes('Tên đối tác') && px.strings.includes(`Chủ đầu tư E2E ${run}`) && px.rows >= 2, 'partners xlsx: header row readable');
    assert(/^DoiTac_\d{12}\.xlsx$/.test(partners.name), `partners xlsx: server file name kept (got ${partners.name})`);
    step(`partners Excel downloaded and opened (${px.rows} rows)`);

    await page.goto(`${BASE}/projects`);
    await page.getByRole('heading', { name: 'Dự án', exact: true }).waitFor();
    const prj = await download(page, '/api/projects/export', () => page.getByRole('button', { name: 'Xuất Excel' }).click(), 'projects xlsx');
    const pj = readXlsx(prj.bytes, 'projects xlsx');
    assert(pj.strings.includes('Mã dự án') && pj.rows === projects.total + 1, `projects xlsx: ${projects.total} projects + header (got ${pj.rows} rows)`);
    await shot(page, 'export-desktop-projects');
    step('projects Excel downloaded and opened');

    await page.goto(`${BASE}/documents`);
    await page.getByRole('button', { name: `Tải xuống ${title}` }).waitFor();
    const d = await download(page, `/api/documents/${doc.id}/download`, () => page.getByRole('button', { name: `Tải xuống ${title}` }).click(), 'document pdf');
    assert(d.bytes.subarray(0, 5).toString() === '%PDF-' && d.bytes.includes(Buffer.from('%%EOF')), 'document pdf: a PDF file');
    assert(Buffer.compare(d.bytes, pdf) === 0, 'document pdf: byte-identical to the uploaded file (pass-through)');
    assert(d.name === `bien-ban-${run}.pdf`, `document pdf: original file name (got ${d.name})`);
    await shot(page, 'export-desktop-documents');
    step('document PDF downloaded, opened, identical');

    await page.goto(`${BASE}/reports/${report.id}`);
    await page.getByRole('heading', { name: report.reportName }).waitFor();
    await page.getByRole('button', { name: 'CSV', exact: true }).waitFor().catch(async e => { await shot(page, 'export-desktop-report-fail'); throw e; });
    const csv = await download(page, `/api/reports/${report.id}/export`, () => page.getByRole('button', { name: 'CSV', exact: true }).click(), 'report csv');
    const text = csv.bytes.toString('utf8').replace(/^\uFEFF/, '');
    const lines = text.trim().split(/\r?\n/);
    assert(lines.length >= 2 && !/watermark|CONFIDENTIAL|INTERNAL/i.test(lines[0]), 'report csv: first line is the column header (no watermark line)');
    const xlsx = await download(page, `/api/reports/${report.id}/export`, () => page.getByRole('button', { name: 'Excel', exact: true }).click(), 'report xlsx');
    readXlsx(xlsx.bytes, 'report xlsx');
    await shot(page, 'export-desktop-report');
    step(`report CSV (${lines.length - 1} rows) and Excel downloaded and opened`);

    // ---------- IFC: seeded model, original bytes come back through the pipeline
    const ifc = fs.readFileSync(IFC);
    const pid = projects.items[0]?.id;
    if (pid) {
      const model = await api(token, 'POST', `/api/projects/${pid}/bim/models`, { modelCode: `E2E${run}`, modelName: `Mô hình E2E ${run}`, discipline: 'STRUCTURE', description: null });
      const up = new FormData();
      up.append('file', new Blob([ifc]), `e2e-${run}.ifc`);
      const v = await api(token, 'POST', `/api/bim/models/${model.id}/versions`, up);
      let status = v.status;
      for (let i = 0; i < 60 && status !== 'READY' && status !== 'FAILED'; i++) {
        await sleep(2000);
        status = (await api(token, 'GET', `/api/bim/models/${model.id}`)).versions.find(x => x.id === v.id)?.status;
      }
      assert(status === 'READY', `IFC processed by the background job (status ${status})`);
      const r = await call(token, 'GET', `/api/bim/models/${model.id}/versions/${v.id}/file`);
      assert(r.status === 200 && r.headers.has('x-export-audit-id') && r.headers.has('x-export-watermarked'), 'IFC: pipeline headers');
      const back = Buffer.from(await r.arrayBuffer());
      assert(Buffer.compare(back, ifc) === 0, 'IFC: byte-identical (structure untouched)');
      step('IFC model fetched through the pipeline, unchanged');
    } else console.log('… no project in this tenant: IFC part skipped');

    // ---------- mobile: same document from the card list
    const m = await browser.newContext({ ...devices['iPhone 13'], acceptDownloads: true });
    const mp = await m.newPage();
    watch(mp, 'mobile');
    await login(mp, ADMIN, ADMIN_PASS);
    await mp.goto(`${BASE}/documents`);
    await mp.getByText(title).locator('visible=true').first().waitFor();
    const overflow = (await mp.evaluate(() => document.documentElement.scrollWidth)) - mp.viewportSize().width;
    assert(overflow <= 1, `mobile documents: no horizontal overflow (got ${overflow}px)`);
    await mp.getByText(title).locator('visible=true').first().click();
    const md = await download(mp, `/api/documents/${doc.id}/download`, () => mp.getByRole('button', { name: 'Tải bản hiện hành' }).click(), 'mobile document');
    assert(Buffer.compare(md.bytes, pdf) === 0, 'mobile document: identical');
    await shot(mp, 'export-mobile-document');
    step('mobile: document downloaded from the drawer');

    if (problems.length) throw new Error('Problems:\n' + problems.join('\n'));
    console.log('\nE2E export pipeline: PASS');
  } finally {
    await browser.close();
  }
})().catch(e => { console.error(e); process.exit(1); });
