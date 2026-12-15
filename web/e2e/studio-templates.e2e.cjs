/*
 * Report Studio phase 5 (Excel & image templates) end-to-end against a running stack (API + web). The .xlsx template is written by this script
 * (a plain zip of SpreadsheetML parts: title, KPI pair, a table with a merged two-level header, formula columns, a total row and a bar chart) – its
 * numbers are deliberately wrong (123 456 / 999 999) to show they are never used. The picture template is read by a local deterministic
 * OpenAI-compatible model on 127.0.0.1:LLM_PORT (default 5099) that answers through describe_layout; only the model is simulated.
 * No sample data: the run creates an active project with an approved budget of 100M and approved POs of 121.5M through the business APIs.
 *   BASE_URL=http://localhost:5173 TENANT=DEMO ADMIN_USER=admin ADMIN_PASS=... node e2e/studio-templates.e2e.cjs
 * Project manager: uploads the workbook → sees every column's mapping with its confidence, the warnings (column without data, medium-confidence
 * reading), the formula turned into a calculation; changes one mapping and redrafts; the preview shows 121 500 000 / 100 000 000 from the
 * documents with the PM's rights → opens the draft in the builder and saves it. A macro workbook is refused (UI and API). A picture: the AI's
 * labels are mapped; payables (not the PM's) stay unmapped. Site engineer: 403. Phone: no horizontal overflow. Fails on console errors or
 * unexpected 4xx/5xx.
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
const NEW_PASS = 'Studio#P4-2026';
fs.mkdirSync(OUT, { recursive: true });

const problems = [];
function watch(page, tag, allow = []) {
  page.on('console', m => {
    if (m.type() !== 'error' || allow.some(a => typeof a === 'string' && m.text().includes(a))) return;
    if (/status of 4\d\d/.test(m.text())) return;
    problems.push(`[${tag}] console: ${m.text()}`);
  });
  page.on('response', r => {
    const sig = `${r.status()} ${r.request().method()} ${new URL(r.url()).pathname}`;
    if (r.status() >= 400 && r.status() < 500 && r.url().includes('/api/') && !allow.some(a => (a instanceof RegExp ? a.test(sig) : String(r.status()) === a)))
      problems.push(`[${tag}] unexpected ${r.status()} ${r.request().method()} ${r.url()}`);
    if (r.status() >= 500) problems.push(`[${tag}] ${r.status()} ${r.url()}`);
  });
  page.on('pageerror', e => problems.push(`[${tag}] pageerror: ${e.message}`));
}
const step = s => console.log(`✔ ${s}`);
const shot = (p, name, full = false) => p.screenshot({ path: `${OUT}/${name}.png`, fullPage: full });
const assert = (c, msg) => { if (!c) throw new Error(`ASSERT: ${msg}`); };
const sleep = ms => new Promise(r => setTimeout(r, ms));

async function login(page, user, pass) {
  await page.goto(`${BASE}/login`);
  await page.getByLabel('Mã doanh nghiệp').fill(TENANT);
  await page.getByLabel('Tên đăng nhập').fill(user);
  await page.getByLabel(/^Mật khẩu\*?$/).fill(pass);
  await page.getByRole('button', { name: 'Đăng nhập' }).click();
  await page.getByRole('heading', { name: 'Bảng điều khiển' }).locator('visible=true').first().waitFor();
}
async function toastText(page, text) { await page.getByRole('status').filter({ hasText: text }).first().waitFor({ timeout: 20000 }); }
async function call(token, method, url, body, tries = 0) {
  const r = await fetch(BASE + url, { method, headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${token}` }, body: body ? JSON.stringify(body) : undefined });
  if (r.status === 429 && tries < 3) { await sleep(Number(r.headers.get('retry-after') || 30) * 1000); return call(token, method, url, body, tries + 1); }
  return { status: r.status, json: await r.json().catch(() => null) };
}
async function api(token, method, url, body) {
  const { status, json } = await call(token, method, url, body);
  if (status >= 300) throw new Error(`${method} ${url} → ${status} ${JSON.stringify(json?.error)}`);
  return json.data;
}
const loginApi = async (user, pass) => (await api('', 'POST', '/api/auth/login', { tenantCode: TENANT, userName: user, password: pass })).accessToken;
async function user(token, name, fullName, roleCode, projectId, roles, companies) {
  const u = await api(token, 'POST', '/api/admin/users', { userName: name, fullName, email: `${name}@example.vn`, phone: null, password: 'Temp#Pass12345', userType: 'INTERNAL', partnerId: null, departmentId: null, hrOnlineEmployeeRef: null, companyIds: companies });
  await api(token, 'POST', `/api/admin/users/${u.id}/roles`, { roleId: roles.find(r => r.roleCode === roleCode).id, scopeType: projectId ? 'PROJECT' : 'TENANT', companyId: null, branchId: null, departmentId: null, projectId, validFrom: null, validTo: null });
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
async function noOverflow(p, where) {
  const overflow = (await p.evaluate(() => document.documentElement.scrollWidth)) - p.viewportSize().width;
  assert(overflow <= 1, `${where}: no horizontal overflow on mobile (got ${overflow}px)`);
}
const zlib = require('zlib');

// ---- minimal .xlsx writer (stored zip, UTF-8 names) ------------------------------------------------------------------------------
function zip(files) {
  const locals = [], centrals = [];
  let offset = 0;
  for (const [name, text] of Object.entries(files)) {
    const data = Buffer.from(text, 'utf8'), nameBuf = Buffer.from(name, 'utf8'), crc = zlib.crc32(data);
    const lh = Buffer.alloc(30);
    lh.writeUInt32LE(0x04034b50, 0); lh.writeUInt16LE(20, 4); lh.writeUInt16LE(0x0800, 6); lh.writeUInt16LE(0, 8); lh.writeUInt16LE(0, 10); lh.writeUInt16LE(0x21, 12);
    lh.writeUInt32LE(crc, 14); lh.writeUInt32LE(data.length, 18); lh.writeUInt32LE(data.length, 22); lh.writeUInt16LE(nameBuf.length, 26); lh.writeUInt16LE(0, 28);
    const ch = Buffer.alloc(46);
    ch.writeUInt32LE(0x02014b50, 0); ch.writeUInt16LE(20, 4); ch.writeUInt16LE(20, 6); ch.writeUInt16LE(0x0800, 8); ch.writeUInt16LE(0, 10); ch.writeUInt16LE(0, 12);
    ch.writeUInt16LE(0x21, 14); ch.writeUInt32LE(crc, 16); ch.writeUInt32LE(data.length, 20); ch.writeUInt32LE(data.length, 24); ch.writeUInt16LE(nameBuf.length, 28);
    ch.writeUInt32LE(offset, 42);
    locals.push(lh, nameBuf, data); centrals.push(ch, nameBuf);
    offset += 30 + nameBuf.length + data.length;
  }
  const cd = Buffer.concat(centrals), end = Buffer.alloc(22);
  end.writeUInt32LE(0x06054b50, 0); end.writeUInt16LE(Object.keys(files).length, 8); end.writeUInt16LE(Object.keys(files).length, 10);
  end.writeUInt32LE(cd.length, 12); end.writeUInt32LE(offset, 16);
  return Buffer.concat([...locals, cd, end]);
}
const esc = s => s.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;');
function workbook(cells, merges, { macro = false } = {}) {
  const rows = {};
  for (const [ref, v] of Object.entries(cells)) (rows[ref.match(/\d+/)[0]] ??= []).push([ref, v]);
  const sheetRows = Object.keys(rows).sort((a, b) => a - b).map(r => `<row r="${r}">${rows[r].sort((a, b) => a[0].length - b[0].length || a[0].localeCompare(b[0])).map(([ref, v]) =>
    typeof v === 'string' ? `<c r="${ref}" t="inlineStr"><is><t>${esc(v)}</t></is></c>`
      : Array.isArray(v) ? `<c r="${ref}"><f>${esc(v[0])}</f><v>${v[1]}</v></c>` : `<c r="${ref}"><v>${v}</v></c>`).join('')}</row>`).join('');
  const S = 'http://schemas.openxmlformats.org', R = `${S}/officeDocument/2006/relationships`;
  const files = {
    '[Content_Types].xml': `<?xml version="1.0" encoding="UTF-8"?><Types xmlns="${S}/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/><Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/><Override PartName="/xl/drawings/drawing1.xml" ContentType="application/vnd.openxmlformats-officedocument.drawing+xml"/><Override PartName="/xl/charts/chart1.xml" ContentType="application/vnd.openxmlformats-officedocument.drawingml.chart+xml"/></Types>`,
    '_rels/.rels': `<?xml version="1.0" encoding="UTF-8"?><Relationships xmlns="${S}/package/2006/relationships"><Relationship Id="rId1" Type="${R}/officeDocument" Target="xl/workbook.xml"/></Relationships>`,
    'xl/workbook.xml': `<?xml version="1.0" encoding="UTF-8"?><workbook xmlns="${S}/spreadsheetml/2006/main" xmlns:r="${R}"><sheets><sheet name="Báo cáo" sheetId="1" r:id="rId1"/></sheets></workbook>`,
    'xl/_rels/workbook.xml.rels': `<?xml version="1.0" encoding="UTF-8"?><Relationships xmlns="${S}/package/2006/relationships"><Relationship Id="rId1" Type="${R}/worksheet" Target="worksheets/sheet1.xml"/></Relationships>`,
    'xl/worksheets/sheet1.xml': `<?xml version="1.0" encoding="UTF-8"?><worksheet xmlns="${S}/spreadsheetml/2006/main" xmlns:r="${R}"><sheetData>${sheetRows}</sheetData>${merges.length ? `<mergeCells count="${merges.length}">${merges.map(m => `<mergeCell ref="${m}"/>`).join('')}</mergeCells>` : ''}<drawing r:id="rId1"/></worksheet>`,
    'xl/worksheets/_rels/sheet1.xml.rels': `<?xml version="1.0" encoding="UTF-8"?><Relationships xmlns="${S}/package/2006/relationships"><Relationship Id="rId1" Type="${R}/drawing" Target="../drawings/drawing1.xml"/></Relationships>`,
    'xl/drawings/drawing1.xml': `<?xml version="1.0" encoding="UTF-8"?><xdr:wsDr xmlns:xdr="${S}/drawingml/2006/spreadsheetDrawing"/>`,
    'xl/drawings/_rels/drawing1.xml.rels': `<?xml version="1.0" encoding="UTF-8"?><Relationships xmlns="${S}/package/2006/relationships"><Relationship Id="rId1" Type="${R}/chart" Target="../charts/chart1.xml"/></Relationships>`,
    'xl/charts/chart1.xml': `<?xml version="1.0" encoding="UTF-8"?><c:chartSpace xmlns:c="${S}/drawingml/2006/chart" xmlns:a="${S}/drawingml/2006/main"><c:chart><c:title><c:tx><c:rich><a:bodyPr/><a:p><a:r><a:t>Chi phí theo dự án</a:t></a:r></a:p></c:rich></c:tx></c:title><c:plotArea><c:layout/><c:barChart><c:barDir val="col"/><c:grouping val="clustered"/><c:ser><c:idx val="0"/><c:order val="0"/><c:tx><c:strRef><c:f>'Báo cáo'!$D$8</c:f><c:strCache><c:ptCount val="1"/><c:pt idx="0"><c:v>Chi phí cam kết</c:v></c:pt></c:strCache></c:strRef></c:tx><c:cat><c:strRef><c:f>'Báo cáo'!$B$9:$B$10</c:f></c:strRef></c:cat><c:val><c:numRef><c:f>'Báo cáo'!$D$9:$D$10</c:f></c:numRef></c:val></c:ser><c:axId val="1"/><c:axId val="2"/></c:barChart></c:plotArea></c:chart></c:chartSpace>`,
  };
  if (macro) files['xl/vbaProject.bin'] = 'VBA';
  return zip(files);
}
const costTemplate = opts => workbook({
  A1: 'BÁO CÁO CHI PHÍ DỰ ÁN',
  A3: 'Chi phí cam kết', B3: 123456, A4: 'Ngân sách được duyệt', B4: 999999,
  A6: 'Bảng chi tiết theo dự án',
  A7: 'STT', B7: 'Dự án', C7: 'Chi phí', E7: 'Còn lại', F7: 'Tỷ lệ (%)', G7: 'Lãi vay', H7: 'Ghi chú',
  C8: 'Ngân sách được duyệt', D8: 'Chi phí cam kết',
  A9: 1, B9: 'Dự án mẫu 1', C9: 500, D9: 300, E9: ['C9-D9', 200], F9: ['D9/C9*100', 60], G9: 7,
  A10: 2, B10: 'Dự án mẫu 2', C10: 400, D10: 100, E10: ['C10-D10', 300], F10: ['D10/C10*100', 25], G10: 3,
  B11: 'Tổng cộng', C11: ['SUM(C9:C10)', 900], D11: ['SUM(D9:D10)', 400], E11: ['SUM(E9:E10)', 500],
}, ['C7:D7'], opts);
const PNG = Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==', 'base64');
async function upload(token, name, buffer, type) {
  const fd = new FormData();
  fd.append('file', new Blob([buffer], { type }), name);
  const r = await fetch(`${BASE}/api/studio/templates`, { method: 'POST', headers: { Authorization: `Bearer ${token}` }, body: fd });
  return { status: r.status, json: await r.json().catch(() => null) };
}

const http = require('http');
const LLM_PORT = Number(process.env.LLM_PORT || 5099);
const llm = { requests: [] };
const server = http.createServer((req, res) => {
  let body = '';
  req.on('data', c => { body += c; });
  req.on('end', () => {
    const json = JSON.parse(body || '{}');
    llm.requests.push(json);
    const out = !(json.tools ?? []).some(t => t.function?.name === 'describe_layout')
      ? { id: 'c', object: 'chat.completion', choices: [{ index: 0, message: { role: 'assistant', content: 'OK' }, finish_reason: 'stop' }], usage: { prompt_tokens: 10, completion_tokens: 1 } }
      : { id: 'c', object: 'chat.completion', usage: { prompt_tokens: 1500, completion_tokens: 200 }, choices: [{ index: 0, finish_reason: 'tool_calls', message: { role: 'assistant', content: null, tool_calls: [{ id: 'v1', type: 'function', function: { name: 'describe_layout', arguments: JSON.stringify({
        blocks: [
          { kind: 'KPI', title: 'Tổng quan', columns: [{ header: 'Chi phí cam kết', kind: 'NUMBER' }, { header: 'Ngân sách được duyệt', kind: 'NUMBER' }] },
          { kind: 'TABLE', title: 'Theo dự án', columns: [{ header: 'Dự án', kind: 'TEXT' }, { header: 'Chi phí cam kết', kind: 'NUMBER' }, { header: 'Công nợ phải trả còn lại', kind: 'NUMBER' }], hasTotalRow: true },
        ],
      }) } }] } }],
    };
    res.writeHead(200, { 'Content-Type': 'application/json' });
    res.end(JSON.stringify(out));
  });
});

(async () => {
  await new Promise(r => server.listen(LLM_PORT, '127.0.0.1', r));
  const browser = await chromium.launch();
  const os = require('os');
  const tmp = fs.mkdtempSync(path.join(os.tmpdir(), 'studio-tpl-'));
  const xlsxPath = path.join(tmp, `Mau bao cao chi phi ${run}.xlsx`);
  fs.writeFileSync(xlsxPath, costTemplate());
  const pngPath = path.join(tmp, `mau-anh-${run}.png`);
  fs.writeFileSync(pngPath, PNG);
  const xlsmPath = path.join(tmp, `co-macro-${run}.xlsm`);
  fs.writeFileSync(xlsmPath, costTemplate({ macro: true }));
  // ---- setup through the business APIs (flows covered by earlier E2E) ---------------------------------------------------------------
  const token = await loginApi(ADMIN, ADMIN_PASS);
  const me = await api(token, 'GET', '/api/auth/me');
  const roles = await api(token, 'GET', '/api/admin/roles');
  const companies = me.companies.map(c => c.id);
  const dir = await user(token, `gdtp${run}`, 'Giám đốc Studio E2E', 'DIRECTOR', null, roles, companies);
  const investor = await api(token, 'POST', '/api/partners', { partnerName: `CĐT Studio E2E ${run}`, partnerType: 'ORGANIZATION', isInvestor: true, isCustomer: true, status: 'ACTIVE', email: `cdttp${run}@example.vn` });
  let project = await api(token, 'POST', '/api/projects', { projectName: `Nhà xưởng Studio E2E ${run}`, investorPartnerId: investor.id, contractValue: 3e9, budgetAmount: 2e9, currencyCode: 'VND', startDate: '2026-12-01', plannedEndDate: '2027-12-31', projectManagerUserId: me.userId });
  await approve(dir, await api(token, 'POST', `/api/projects/${project.id}/submit-activation`));
  project = await api(token, 'GET', `/api/projects/${project.id}`);
  const cc = await api(token, 'POST', '/api/boqs/cost-codes', { costCode: `TP${run}`, costName: `Kết cấu thép ${run}`, costElement: 'MATERIAL' });
  let budget = await api(token, 'POST', `/api/projects/${project.id}/budgets`);
  budget = await api(token, 'PUT', `/api/budgets/${budget.id}`, { lines: [{ costCodeId: cc.id, wbsItemId: null, description: 'Kết cấu thép', amount: 100_000_000 }], rowVersion: budget.rowVersion });
  budget = await api(token, 'POST', `/api/budgets/${budget.id}/submit`);
  await approve(dir, budget.workflowInstanceId);
  const tax = '0' + String(Math.floor(100_000_000 + Math.random() * 899_999_999));
  await api('', 'POST', '/api/public/vendor-registrations', { tenantCode: TENANT, companyName: `NCC Thép Studio ${run}`, taxCode: tax, email: `${tax}@example.vn`, vendorType: 'SUPPLIER', phone: '0900000000' });
  const reg = (await api(token, 'GET', `/api/vendors/registrations?search=${tax}`)).items[0];
  const supplierId = (await api(token, 'POST', `/api/vendors/registrations/${reg.id}/approve`, { createPortalUser: false })).partnerId;
  const catalog = await api(token, 'GET', '/api/materials/catalog');
  const kg = catalog.uoms.find(u => u.uomCode === 'KG');
  const cat = await api(token, 'POST', '/api/materials/categories', { categoryCode: `TP${run}`, categoryName: `Thép Studio ${run}`, sortOrder: 1 });
  let mat = await api(token, 'POST', '/api/materials', { materialName: `Thép hình Studio ${run}`, categoryId: cat.id, baseUomId: kg.id, specification: 'SS400' });
  mat = await api(token, 'POST', `/api/materials/${mat.id}/status`, { status: 'ACTIVE' });
  for (const line of [{ quantity: 8_000, costCodeId: cc.id }, { quantity: 100, costCodeId: null }]) {
    let po = await api(token, 'POST', '/api/purchase-orders', { projectId: project.id, supplierPartnerId: supplierId, currencyCode: 'VND', lines: [{ materialId: mat.id, unitPrice: 15_000, vatRate: 10, ...line }] });
    po = await api(token, 'POST', `/api/purchase-orders/${po.id}/submit`);
    await approve(dir, po.workflowInstanceId);
  }
  const pmName = `pmtp${run}`, engName = `kstp${run}`;
  const pm = await user(token, pmName, 'Giám đốc dự án Studio', 'PROJECT_MANAGER', project.id, roles, companies);
  const eng = await user(token, engName, 'Kỹ sư Studio', 'SITE_ENGINEER', project.id, roles, companies);
  step(`setup: ${project.projectCode} – budget 100M on ${cc.costCode}, POs 120M (coded) + 1.5M (no cost code), PM and engineer on the project`);


  await api(token, 'POST', '/api/ai/admin/providers', { providerCode: 'COMPATIBLE', displayName: `Mô hình mẫu E2E ${run}`, baseUrl: `http://127.0.0.1:${LLM_PORT}/v1`,
    apiKey: `sk-e2e-tpl-${run}`, defaultModel: 'local-vision', isActive: true, inputCostPerMTok: 1, outputCostPerMTok: 2 });
  const period = new Date(Date.now() + 7 * 3600e3).toISOString().slice(0, 7);
  await api(token, 'PUT', `/api/ai/admin/budgets/${period}`, { tokenLimit: 50_000_000, costLimit: 10_000 });
  step('AI provider (local deterministic model) and monthly budget configured');

  // ---- 1. PM: Excel template → mapping → draft → builder → saved report ----------------------------------------------------------
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 950 }, locale: 'vi-VN' });
  const page = await ctx.newPage();
  watch(page, 'pm');
  await login(page, pmName, NEW_PASS);
  await page.goto(`${BASE}/studio/reports`);
  await page.getByRole('button', { name: 'Từ mẫu Excel / ảnh' }).click();
  await page.getByRole('heading', { name: 'Báo cáo từ mẫu Excel / ảnh' }).waitFor();
  await page.getByLabel(/File mẫu/).setInputFiles(xlsmPath);
  await page.getByText('File Excel có macro không được nhận').waitFor();
  assert(await page.getByRole('button', { name: 'Phân tích mẫu' }).isDisabled(), 'a macro workbook cannot be sent from the page');
  await page.getByLabel(/File mẫu/).setInputFiles(xlsxPath);
  await page.getByRole('button', { name: 'Phân tích mẫu' }).click();
  await toastText(page, 'Đã đọc bố cục mẫu');
  const box = page.getByTestId('template-analysis');
  await box.getByRole('cell', { name: 'Chi phí – Ngân sách được duyệt' }).waitFor();
  const warn = await page.getByTestId('template-warnings').innerText();
  assert(warn.includes('Lãi vay') && warn.includes('trung bình'), `warnings name the column without data and the medium-confidence reading (got ${warn})`);
  const preview = page.getByTestId('template-preview');
  const kpi = preview.locator('[data-testid^="kpi-"]').first();
  await kpi.waitFor({ timeout: 30000 });
  const kpiText = await kpi.innerText();
  for (const v of ['121.500.000', '100.000.000']) assert(kpiText.includes(v), `preview KPI shows ${v} from the documents (got ${kpiText.replace(/\n/g, ' | ')})`);
  assert(!(await box.innerText()).includes('123.456') && !(await box.innerText()).includes('999.999'), 'the template numbers are not used');
  assert((await page.getByTestId('template-lineage').innerText()).includes('Còn lại'), 'the translated formula is listed with its source');
  await shot(page, 'studio-tpl-01-analysis', true);
  step('workbook read: KPI, two-level header, formulas → calculations, chart; warnings shown; preview 121 500 000 / 100 000 000 (template numbers ignored)');

  await box.getByLabel('Dữ liệu cho cột “Tỷ lệ (%)”').selectOption('IGNORE');
  await page.getByRole('button', { name: /Tạo lại bản nháp \(1 thay đổi\)/ }).click();
  await toastText(page, 'Đã tạo lại bản nháp');
  await box.getByText('Bạn chọn').first().waitFor();
  await page.getByRole('button', { name: 'Mở trong trình dựng' }).click();
  await page.getByRole('heading', { name: 'Báo cáo mới' }).waitFor();
  await toastText(page, 'Đã mở bản nháp từ mẫu');
  assert((await page.getByLabel('Tên báo cáo').inputValue()).startsWith('Mau bao cao chi phi'), 'the file name fills the report name');
  await page.locator('[data-testid^="kpi-"]').first().getByText('121.500.000').waitFor({ timeout: 30000 });
  await page.getByRole('button', { name: 'Lưu báo cáo' }).click();
  await toastText(page, 'Đã tạo báo cáo.');
  await page.getByTestId('studio-report').waitFor({ timeout: 30000 });
  await page.locator('[data-testid^="kpi-"]').first().getByText('121.500.000').waitFor({ timeout: 30000 });
  step('mapping changed (Tỷ lệ → bỏ qua), redrafted, opened in the builder and saved by the user');

  // ---- 2. macro package disguised as .xlsx; picture via the AI ------------------------------------------------------------------
  const mac = await upload(pm, `an-macro-${run}.xlsx`, costTemplate({ macro: true }), 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet');
  assert(mac.status === 400 && /macro/i.test(mac.json?.error?.message ?? ''), `a macro package is refused by the API (got ${mac.status})`);
  await page.goto(`${BASE}/studio/templates`);
  await page.getByLabel(/File mẫu/).setInputFiles(pngPath);
  const before = llm.requests.length;
  await page.getByRole('button', { name: 'Phân tích mẫu' }).click();
  await toastText(page, 'Đã đọc bố cục mẫu');
  const req = llm.requests[before];
  const userMsg = req.messages.find(m => m.role === 'user');
  assert(Array.isArray(userMsg.content) && userMsg.content.some(p => p.type === 'image_url' && p.image_url.url.startsWith('data:image/png;base64,')), 'the picture went to the model as an image part');
  const payRow = page.getByTestId('template-analysis').getByRole('row').filter({ hasText: 'Công nợ phải trả còn lại' });
  await payRow.getByText('Không khớp').waitFor();
  await page.getByTestId('template-preview').locator('[data-testid^="kpi-"]').first().getByText('121.500.000').waitFor({ timeout: 30000 });
  await shot(page, 'studio-tpl-02-image', true);
  step('macro package refused by the API; picture: labels from the model mapped, payables (not the PM\'s) left unmapped, preview from the documents');

  // ---- 3. engineer + phone ---------------------------------------------------------------------------------------------------
  const er = await upload(eng, 'mau.xlsx', costTemplate(), 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet');
  assert(er.status === 403, `engineer refused by the API (got ${er.status})`);
  step('site engineer: upload refused by the API (403)');
  const mctx = await browser.newContext({ ...devices['iPhone 13'], locale: 'vi-VN' });
  const mpage = await mctx.newPage();
  watch(mpage, 'mobile');
  await login(mpage, pmName, NEW_PASS);
  await mpage.goto(`${BASE}/studio/templates`);
  await mpage.getByRole('button', { name: /Mau bao cao chi phi/ }).first().click();
  await mpage.getByTestId('template-analysis').waitFor({ timeout: 30000 });
  await noOverflow(mpage, 'template page');
  await shot(mpage, 'studio-tpl-03-mobile');
  step('phone: the template page fits the screen (mapping tables scroll inside their card)');

  await browser.close();
  server.close();
  fs.rmSync(tmp, { recursive: true, force: true });
  if (problems.length) { console.error(problems.join('\n')); process.exit(1); }
  console.log('Studio templates E2E passed');
})().catch(e => { console.error(e); console.error(problems.join('\n')); server.close(); process.exit(1); });
