/*
 * Phase 14 – Thư viện dự toán, hợp đồng thông minh, hồ sơ mời thầu, ESG / benchmark, cổng chủ đầu tư, Report Studio, trung tâm rủi ro.
 * Nạp dữ liệu demo cho các màn hình còn trống sau phase 00..09. Mọi ghi dữ liệu đi qua API bằng đúng người có vai trò.
 *
 * DỮ LIỆU MÔ PHỎNG: định mức, đơn giá, giá ca máy, đơn giá nhân công, văn bản pháp lý đều là dữ liệu GIẢ LẬP của công ty mô phỏng, mã "SIM-..."
 * ghi rõ "(mô phỏng)" – KHÔNG phải định mức / đơn giá / văn bản pháp luật của Nhà nước. Văn bản pháp lý chỉ là "quyết định nội bộ" của công ty
 * mô phỏng (mã SIM-QĐ-..., loại DECISION, cơ quan ban hành = công ty mô phỏng). Nội dung hợp đồng / hồ sơ mời thầu là bản trích mô phỏng.
 * Phân tích hợp đồng / HSMT: chỉ dùng phần trích xuất văn bản của máy chủ (hệ thống chưa cấu hình AI provider – không gọi dịch vụ ngoài);
 * điều khoản / yêu cầu do người nhập và xác nhận dựa trên trích dẫn nguyên văn trong trang đã đọc.
 *
 * ĐỌC state: company, users, partners, workflows, procurement.materials, projectPlan,
 *   projects[code]: projectId, projectCode, mainContract{id,contractNo,value,advancePercent,retentionPercent,warrantyMonths}, portal{clientUserName,
 *   clientPassword}, carbon{totalKg}, reports{dashboardId}
 * GHI state:
 *   state.p14Lib = {legalDocId, resources{...}, normSetId, priceSetId, buildUps, calcTemplateId, typeConfig, benchmarkRole, esgCompanyTargetId,
 *                   financeDashboardId}  (cấp công ty, tạo một lần)
 *   state.projects[code].p14 = {projectNormSetId, contractDoc, contractAnalysis, clauses, obligations, milestone, events, claim, framework,
 *     tender{tenderId, documentId, analysisId, requirementIds}, esgTargetId, benchmarkComparisonId, portal{docs, pubs, approvalId, threads},
 *     studio{templateId, legacyDashboardId, widgets, roleDashboardId, insights}, intel{refreshed, recommendations, decided}, ceoDashboardRoles}
 *
 *   node sim/run.cjs 14-thuvien-baocao-congthongtin P01
 */
const fs = require('fs');
const path = require('path');
const sim = require('../lib.cjs');

const KEY = '14-thuvien-baocao-congthongtin';
const OUT_DIR = process.env.SIM_OUT ? path.resolve(process.env.SIM_OUT) : path.join(__dirname, '..', 'out');
const STATE_PATH = process.env.SIM_STATE ? path.resolve(process.env.SIM_STATE) : path.join(__dirname, '..', 'state.json');
const FIND = path.join(OUT_DIR, 'findings-p14.jsonl');
const finding = (code, kind, text, extra = {}) =>
  fs.appendFileSync(FIND, JSON.stringify({ t: new Date().toISOString(), code, kind, text, ...extra }) + '\n');
const fmt = n => Number(n).toLocaleString('vi-VN');

/** Khóa thư mục cho phần dùng chung của công ty (nhiều dự án chạy song song). */
async function withLock(name, fn) {
  const lock = `${STATE_PATH}.${name}.lock`;
  for (let i = 0; ; i++) {
    try { fs.mkdirSync(lock); break; } catch { if (i > 2400) throw new Error(`lock ${name} timeout`); await sim.sleep(250); }
  }
  try { return await fn(); } finally { fs.rmdirSync(lock); }
}

// ---------------------------------------------------------------------------------------------------------------- tệp mẫu
/** PDF một trang (chữ ASCII không dấu) – đủ để lưu trữ / công bố; nội dung mô phỏng. */
function makePdf(lines) {
  const esc = s => s.replace(/[\\()]/g, m => '\\' + m).replace(/[^\x20-\x7e]/g, '?');
  const text = ['BT', '/F1 12 Tf', '50 790 Td', '16 TL', ...lines.map(l => `(${esc(l)}) Tj T*`), 'ET'].join('\n');
  const objs = [
    '<< /Type /Catalog /Pages 2 0 R >>',
    '<< /Type /Pages /Kids [3 0 R] /Count 1 >>',
    '<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 4 0 R >> >> /Contents 5 0 R >>',
    '<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>',
    `<< /Length ${Buffer.byteLength(text)} >>\nstream\n${text}\nendstream`,
  ];
  let out = '%PDF-1.4\n';
  const offs = [];
  objs.forEach((o, i) => { offs.push(Buffer.byteLength(out)); out += `${i + 1} 0 obj\n${o}\nendobj\n`; });
  const xref = Buffer.byteLength(out);
  out += `xref\n0 ${objs.length + 1}\n0000000000 65535 f \n${offs.map(o => String(o).padStart(10, '0') + ' 00000 n \n').join('')}`;
  out += `trailer\n<< /Size ${objs.length + 1} /Root 1 0 R >>\nstartxref\n${xref}\n%%EOF\n`;
  return Buffer.from(out, 'latin1');
}

/** .xlsx tối thiểu (zip lưu trữ, không nén) – mẫu báo cáo chi phí cho Report Studio. */
const zlib = require('zlib');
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
const xesc = s => s.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;');
function workbook(cells, merges) {
  const rows = {};
  for (const [ref, v] of Object.entries(cells)) (rows[ref.match(/\d+/)[0]] ??= []).push([ref, v]);
  const sheetRows = Object.keys(rows).sort((a, b) => a - b).map(r => `<row r="${r}">${rows[r].sort((a, b) => a[0].length - b[0].length || a[0].localeCompare(b[0])).map(([ref, v]) =>
    typeof v === 'string' ? `<c r="${ref}" t="inlineStr"><is><t>${xesc(v)}</t></is></c>`
      : Array.isArray(v) ? `<c r="${ref}"><f>${xesc(v[0])}</f><v>${v[1]}</v></c>` : `<c r="${ref}"><v>${v}</v></c>`).join('')}</row>`).join('');
  const S = 'http://schemas.openxmlformats.org', R = `${S}/officeDocument/2006/relationships`;
  return zip({
    '[Content_Types].xml': `<?xml version="1.0" encoding="UTF-8"?><Types xmlns="${S}/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/><Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/></Types>`,
    '_rels/.rels': `<?xml version="1.0" encoding="UTF-8"?><Relationships xmlns="${S}/package/2006/relationships"><Relationship Id="rId1" Type="${R}/officeDocument" Target="xl/workbook.xml"/></Relationships>`,
    'xl/workbook.xml': `<?xml version="1.0" encoding="UTF-8"?><workbook xmlns="${S}/spreadsheetml/2006/main" xmlns:r="${R}"><sheets><sheet name="Báo cáo" sheetId="1" r:id="rId1"/></sheets></workbook>`,
    'xl/_rels/workbook.xml.rels': `<?xml version="1.0" encoding="UTF-8"?><Relationships xmlns="${S}/package/2006/relationships"><Relationship Id="rId1" Type="${R}/worksheet" Target="worksheets/sheet1.xml"/></Relationships>`,
    'xl/worksheets/sheet1.xml': `<?xml version="1.0" encoding="UTF-8"?><worksheet xmlns="${S}/spreadsheetml/2006/main" xmlns:r="${R}"><sheetData>${sheetRows}</sheetData>${merges.length ? `<mergeCells count="${merges.length}">${merges.map(m => `<mergeCell ref="${m}"/>`).join('')}</mergeCells>` : ''}</worksheet>`,
  });
}
const costTemplate = projectCode => workbook({
  A1: `BÁO CÁO CHI PHÍ DỰ ÁN ${projectCode} (mẫu mô phỏng)`,
  A3: 'Chi phí cam kết', B3: 0, A4: 'Ngân sách được duyệt', B4: 0,
  A6: 'Bảng chi tiết theo dự án',
  A7: 'STT', B7: 'Dự án', C7: 'Chi phí', E7: 'Còn lại', F7: 'Ghi chú',
  C8: 'Ngân sách được duyệt', D8: 'Chi phí cam kết',
  A9: 1, B9: 'Dự án mẫu', C9: 100, D9: 60, E9: ['C9-D9', 40],
  B10: 'Tổng cộng', C10: ['SUM(C9:C9)', 100], D10: ['SUM(D9:D9)', 60], E10: ['SUM(E9:E9)', 40],
}, ['C7:D7']);

const file = (buf, name, type) => new File([buf], name, { type });

// ================================================================================================================ thư viện dự toán (cấp công ty)
const RES = [
  // key, code, tên, loại, đơn vị
  ['NC35', 'SIM-NC-3.5/7', 'Nhân công bậc 3,5/7 – nhóm I (mô phỏng)', 'LABOR', 'công'],
  ['NC40', 'SIM-NC-4.0/7', 'Nhân công bậc 4,0/7 – nhóm I (mô phỏng)', 'LABOR', 'công'],
  ['DIESEL', 'SIM-NL-DIESEL', 'Dầu diesel (mô phỏng)', 'FUEL', 'lít'],
  ['XM', 'SIM-VL-XM-PCB40', 'Xi măng PCB40 (mô phỏng)', 'MATERIAL', 'kg'],
  ['CAT', 'SIM-VL-CAT-VANG', 'Cát vàng (mô phỏng)', 'MATERIAL', 'm3'],
  ['DA', 'SIM-VL-DA-1X2', 'Đá dăm 1x2 (mô phỏng)', 'MATERIAL', 'm3'],
  ['THEP', 'SIM-VL-THEP-D10', 'Thép tròn D≤10mm (mô phỏng)', 'MATERIAL', 'kg'],
  ['GACH', 'SIM-VL-GACH-DAC', 'Gạch đặc 6,5x10,5x22 (mô phỏng)', 'MATERIAL', 'viên'],
  ['MD', 'SIM-M-DAO-1.25', 'Máy đào bánh xích 1,25 m3 (mô phỏng)', 'EQUIPMENT', 'ca'],
  ['MT', 'SIM-M-TRON-250', 'Máy trộn bê tông 250 lít (mô phỏng)', 'EQUIPMENT', 'ca'],
];
const MAT_PRICE = { XM: 1650, CAT: 420000, DA: 480000, THEP: 18500, GACH: 1300, DIESEL: 21000 }; // giá mô phỏng (VND, chưa VAT)
// định mức mô phỏng: [mã, tên công tác, đơn vị, chương, [[resKey, loại, hao phí, hao hụt%?]]]
const NORMS = [
  ['SIM.AB.25112', 'Đào móng bằng máy đào 1,25 m3, đất cấp II (mô phỏng)', '100m3', 'Chương AB – Công tác đất (mô phỏng)',
    [['MD', 'EQUIPMENT', 0.302], ['NC35', 'LABOR', 3.5]]],
  ['SIM.AF.11113', 'Bê tông lót móng đá 1x2 mác 100 (mô phỏng)', 'm3', 'Chương AF – Bê tông tại chỗ (mô phỏng)',
    [['XM', 'MATERIAL', 218, 1], ['CAT', 'MATERIAL', 0.51, 2], ['DA', 'MATERIAL', 0.91, 1.5], ['NC35', 'LABOR', 1.42], ['MT', 'EQUIPMENT', 0.095]]],
  ['SIM.AF.22234', 'Bê tông cột tiết diện ≤0,1 m2, đá 1x2 mác 250 (mô phỏng)', 'm3', 'Chương AF – Bê tông tại chỗ (mô phỏng)',
    [['XM', 'MATERIAL', 350, 1], ['CAT', 'MATERIAL', 0.48, 2], ['DA', 'MATERIAL', 0.88, 1.5], ['NC40', 'LABOR', 3.04], ['MT', 'EQUIPMENT', 0.095]]],
  ['SIM.AF.61120', 'Gia công lắp dựng cốt thép cột D≤10mm (mô phỏng)', 'tấn', 'Chương AF – Cốt thép (mô phỏng)',
    [['THEP', 'MATERIAL', 1005, 0.5], ['NC40', 'LABOR', 11.3]]],
  ['SIM.AE.22234', 'Xây tường gạch đặc dày ≤33cm, vữa XM mác 75 (mô phỏng)', 'm3', 'Chương AE – Công tác xây (mô phỏng)',
    [['GACH', 'MATERIAL', 550, 1.5], ['XM', 'MATERIAL', 79, 1], ['CAT', 'MATERIAL', 0.32, 2], ['NC35', 'LABOR', 1.97]]],
];

async function setupLibrary(log) {
  if (sim.state().p14Lib?.done) return sim.state().p14Lib;
  return withLock('p14lib', async () => {
    const st = sim.state();
    const lib = st.p14Lib ?? {};
    const save = async patch => { Object.assign(lib, patch); await sim.updateState(s => { s.p14Lib = { ...(s.p14Lib ?? {}), ...patch }; }); };
    const qs1 = sim.as('qs1'), gd = sim.as('gd');
    const TODAY = sim.today();

    // 1. văn bản pháp lý nội bộ (quyết định ban hành định mức nội bộ) – qs1 lập, TGĐ xác nhận hiệu lực
    if (!lib.legalDocId) await sim.step(log, 'thư viện: văn bản "Quyết định ban hành định mức nội bộ" (mô phỏng) – qs1 lập, gd xác nhận', async () => {
      const docNo = 'SIM-QĐ-01/2026 (mô phỏng)';
      let doc = (await qs1.get(`/api/est-library/legal-docs?search=${encodeURIComponent('SIM-QĐ-01')}`)).find(d => d.docNo === docNo);
      doc ??= await qs1.post('/api/est-library/legal-docs', { docNo, title: 'Quyết định ban hành bộ định mức và đơn giá nội bộ năm 2026 của Công ty CP Xây dựng Hưng Thịnh (mô phỏng)',
        docKind: 'DECISION', issuer: 'Công ty CP Xây dựng Hưng Thịnh (mô phỏng)', province: null, issuedDate: sim.today(-30), effectiveFrom: sim.today(-30), effectiveTo: null,
        note: 'Văn bản nội bộ của công ty mô phỏng – không phải văn bản quy phạm pháp luật.' });
      if (!doc.isVerified) doc = await gd.post(`/api/est-library/legal-docs/${doc.id}/verify`, { note: 'Đã đối chiếu bản ký – văn bản nội bộ (mô phỏng)', rowVersion: doc.rowVersion });
      await save({ legalDocId: doc.id });
      log.ok(`  văn bản ${doc.docNo} #${doc.id}: ${doc.isVerified ? 'đã xác nhận' : 'chưa xác nhận'} (${doc.validity})`);
    });

    // 2. tài nguyên (nhân công, nhiên liệu, vật liệu, máy)
    if (!lib.resources) await sim.step(log, `thư viện: ${RES.length} tài nguyên SIM-* (mô phỏng)`, async () => {
      const ids = {};
      const find = async code => (await qs1.get(`/api/est-library/resources?search=${encodeURIComponent(code)}&pageSize=20`)).items.find(r => r.resourceCode === code);
      for (const [k, code, name, type, uom] of RES.filter(r => r[3] !== 'EQUIPMENT'))
        ids[k] = (await find(code) ?? await qs1.post('/api/est-library/resources', { resourceCode: code, resourceName: name, resourceType: type, uomText: uom })).id;
      for (const [k, code, name, type, uom] of RES.filter(r => r[3] === 'EQUIPMENT'))
        ids[k] = (await find(code) ?? await qs1.post('/api/est-library/resources', { resourceCode: code, resourceName: name, resourceType: type, uomText: uom,
          specification: '(mô phỏng)', ...(k === 'MD' ? { fuelResourceId: ids.DIESEL, fuelPerShift: 83 } : {}) })).id;
      await save({ resources: ids });
    }, { required: true });

    // 3. bộ định mức doanh nghiệp (kế thừa không có – nhập thủ công) → phát hành
    if (!lib.normSetId) await sim.step(log, `thư viện: bộ định mức nội bộ SIM-DM-DN-2026 (${NORMS.length} mã hiệu, mô phỏng) → phát hành`, async () => {
      const code = 'SIM-DM-DN-2026';
      let set = (await qs1.get(`/api/est-library/norm-sets?search=${code}&pageSize=20`)).items.find(s => s.setCode === code);
      set ??= await qs1.post('/api/est-library/norm-sets', { setCode: code, setName: 'Định mức nội bộ Hưng Thịnh 2026 (mô phỏng)', sourceType: 'ENTERPRISE',
        legalDocumentId: lib.legalDocId ?? null, versionLabel: '2026.1', effectiveFrom: sim.today(-30),
        description: 'Định mức hao phí nội bộ của công ty mô phỏng – số liệu giả lập để demo, không phải định mức Nhà nước.' });
      const have = new Set((await qs1.get(`/api/est-library/norm-sets/${set.id}/norms?pageSize=200`)).items.map(n => n.normCode));
      for (const [normCode, workName, uomText, chapter, comps] of NORMS) {
        if (have.has(normCode)) continue;
        await qs1.post(`/api/est-library/norm-sets/${set.id}/norms`, { normCode, workName, uomText, chapter, workContent: 'Chuẩn bị, thi công, hoàn thiện theo yêu cầu kỹ thuật (mô phỏng).',
          techNote: null, components: comps.map(([rk, t, q, w]) => ({ resourceId: lib.resources[rk], componentType: t, consumption: q, note: null, wastagePct: w ?? null })) });
      }
      set = await qs1.get(`/api/est-library/norm-sets/${set.id}`);
      if (set.status === 'DRAFT') set = await qs1.post(`/api/est-library/norm-sets/${set.id}/publish`, { legalOverrideReason: null, rowVersion: set.rowVersion });
      await save({ normSetId: set.id });
      log.ok(`  bộ ${set.setCode} #${set.id}: ${set.norms} mã hiệu, ${set.components} thành phần, ${set.status}`);
    });

    // 4. bộ giá doanh nghiệp: giá vật liệu + bảng tính đơn giá nhân công, giá ca máy → tính lại → phát hành
    if (!lib.priceSetId) await sim.step(log, 'thư viện: bộ giá SIM-GIA-DN-2026Q4 + bảng tính giá nhân công / ca máy (mô phỏng) → phát hành', async () => {
      const code = 'SIM-GIA-DN-2026Q4';
      let ps = (await qs1.get(`/api/est-library/price-sets?search=${code}&pageSize=20`)).items.find(s => s.setCode === code);
      ps ??= await qs1.post('/api/est-library/price-sets', { setCode: code, setName: 'Bộ giá nội bộ quý IV/2026 (mô phỏng)', sourceType: 'ENTERPRISE_PLANNED',
        province: 'Bình Dương', periodFrom: sim.today(-20), periodTo: sim.today(160), publishedDate: null, legalDocumentId: lib.legalDocId ?? null, currencyCode: 'VND',
        description: 'Giá vật liệu khảo sát nội bộ và giá nhân công / ca máy tính từ số liệu doanh nghiệp – giả lập để demo.' });
      const r = lib.resources;
      if (ps.status === 'DRAFT') {
        await qs1.post(`/api/est-library/price-sets/${ps.id}/prices/batch`, { upserts: Object.entries(MAT_PRICE).map(([k, p]) => ({ resourceId: r[k], unitPrice: p, vatPct: null, note: 'Giá khảo sát (mô phỏng)' })), deletes: [] });
        // đơn giá nhân công (LABOR): lương đầu vào × hệ số cấp bậc × (1 + phụ cấp %) / ngày công – số liệu doanh nghiệp mô phỏng
        await qs1.put(`/api/est-library/price-sets/${ps.id}/build-ups/${r.NC35}`, { kind: 'LABOR', baseWage: 6_500_000, gradeCoef: 2.16, allowancePct: 12, allowanceAmount: 300_000, workingDays: 26, note: 'Số liệu nội bộ (mô phỏng)' });
        await qs1.put(`/api/est-library/price-sets/${ps.id}/build-ups/${r.NC40}`, { kind: 'LABOR', baseWage: 6_500_000, gradeCoef: 2.35, allowancePct: 12, allowanceAmount: 300_000, workingDays: 26, note: 'Số liệu nội bộ (mô phỏng)' });
        // giá ca máy (MACHINE): khấu hao + sửa chữa + nhiên liệu + thợ điều khiển + chi phí khác
        await qs1.put(`/api/est-library/price-sets/${ps.id}/build-ups/${r.MD}`, { kind: 'MACHINE', originalPrice: 3_200_000_000, salvageValue: 320_000_000, depreciationPct: 14,
          repairPct: 5.5, otherPct: 5, shiftsPerYear: 280, fuelAuxCoef: 1.05, crew: [{ laborResourceId: r.NC40, quantity: 1 }], note: 'Máy thuộc đội xe công ty (mô phỏng)' });
        await qs1.put(`/api/est-library/price-sets/${ps.id}/build-ups/${r.MT}`, { kind: 'MACHINE', originalPrice: 45_000_000, salvageValue: 4_500_000, depreciationPct: 20,
          repairPct: 6, otherPct: 5, shiftsPerYear: 220, crew: [{ laborResourceId: r.NC35, quantity: 1 }], note: 'Máy trộn điện (mô phỏng)' });
        await qs1.post(`/api/est-library/price-sets/${ps.id}/build-ups/recompute`);
        ps = await qs1.get(`/api/est-library/price-sets/${ps.id}`);
        ps = await qs1.post(`/api/est-library/price-sets/${ps.id}/publish`, { legalOverrideReason: null, rowVersion: ps.rowVersion });
      }
      const bu = await qs1.get(`/api/est-library/price-sets/${ps.id}/build-ups`);
      await save({ priceSetId: ps.id, buildUps: bu.map(b => ({ code: b.resourceCode, kind: b.kind, unitPrice: b.unitPrice, crew: b.crew.length })) });
      log.ok(`  bộ giá ${ps.setCode} #${ps.id} ${ps.status}, ${ps.prices} đơn giá; bảng tính: ${bu.map(b => `${b.resourceCode} ${b.kind} = ${fmt(b.unitPrice)}`).join('; ')}`);
    });

    // 5. cấu hình loại hồ sơ dự toán (est.EstimateTypeConfig) – qs1 (est.config.manage)
    if (!lib.typeConfig) await sim.step(log, 'thư viện: cấu hình loại hồ sơ dự toán (bật Tổng mức đầu tư, đặt tên hiển thị)', async () => {
      await qs1.put('/api/estimate-files/types/INVESTMENT', { isEnabled: true, displayName: 'Tổng mức đầu tư (sơ bộ)', description: 'Dùng cho tư vấn CĐT lập TMĐT sơ bộ (mô phỏng).', showTakeoff: false, allowVariants: true });
      await qs1.put('/api/estimate-files/types/TENDER', { isEnabled: true, displayName: 'Dự toán dự thầu', description: 'Hồ sơ giá dự thầu – nhiều phương án giá (mô phỏng).', showTakeoff: true, allowVariants: true });
      const types = await qs1.put('/api/estimate-files/types/INTERNAL', { isEnabled: true, displayName: 'Dự toán thi công nội bộ', description: 'Ngân sách thi công theo định mức nội bộ SIM-DM-DN-2026 (mô phỏng).', showTakeoff: true, allowVariants: false });
      await save({ typeConfig: types.filter(t => t.isEnabled).map(t => t.fileType) });
    });

    // 6. mẫu tổng hợp kinh phí có biến đầu vào (est.CalcTemplateVariable) – Tổng mức đầu tư sơ bộ
    if (!lib.calcTemplateId) await sim.step(log, 'thư viện: mẫu tổng hợp "Tổng mức đầu tư sơ bộ" có 4 biến đầu vào (mô phỏng) → kích hoạt', async () => {
      const code = 'SIM-TMDT-01';
      let t = (await qs1.get(`/api/est-calc-templates?search=${code}&pageSize=20`)).items.find(x => x.templateCode === code);
      if (!t) {
        t = await qs1.post('/api/est-calc-templates', { templateCode: code, templateName: 'Tổng mức đầu tư sơ bộ (mô phỏng)', fileType: 'INVESTMENT', legalDocumentId: null,
          defaultRoundDecimals: 0, description: 'Mẫu mô phỏng: tỷ lệ chi phí nhập theo từng hồ sơ, không phải tỷ lệ quy định.',
          variables: [
            { variableCode: 'TB', variableName: 'Chi phí thiết bị', valueKind: 'AMOUNT', isRequired: true, note: 'Nhập theo báo giá thiết bị (mô phỏng)' },
            { variableCode: 'QLDA', variableName: 'Tỷ lệ chi phí quản lý dự án', valueKind: 'PERCENT', isRequired: true, note: null },
            { variableCode: 'TV', variableName: 'Chi phí tư vấn đầu tư xây dựng', valueKind: 'AMOUNT', isRequired: true, note: null },
            { variableCode: 'DP', variableName: 'Tỷ lệ dự phòng', valueKind: 'PERCENT', isRequired: true, note: null },
          ],
          lines: [
            { lineCode: 'GXD', lineName: 'Chi phí xây dựng', formula: 'T' },
            { lineCode: 'GTB', lineName: 'Chi phí thiết bị', formula: 'TB' },
            { lineCode: 'GQL', lineName: 'Chi phí quản lý dự án', formula: '(GXD + GTB) * QLDA / 100' },
            { lineCode: 'GTV', lineName: 'Chi phí tư vấn đầu tư xây dựng', formula: 'TV' },
            { lineCode: 'GDP', lineName: 'Chi phí dự phòng', formula: '(GXD + GTB + GQL + GTV) * DP / 100' },
            { lineCode: 'TMDT', lineName: 'Tổng mức đầu tư', formula: 'GXD + GTB + GQL + GTV + GDP' },
          ] });
      }
      if (t.status !== 'ACTIVE') {
        const full = await qs1.get(`/api/est-calc-templates/${t.id}`);
        t = await qs1.post(`/api/est-calc-templates/${t.id}/activate`, { rowVersion: full.rowVersion });
      }
      const test = await qs1.post(`/api/est-calc-templates/${t.id}/test`, { t: 10_000_000_000, vl: 6_000_000_000, nc: 3_000_000_000, m: 1_000_000_000,
        values: { TB: 2_000_000_000, QLDA: 2.5, TV: 400_000_000, DP: 5 } });
      await save({ calcTemplateId: t.id, calcTest: test.total });
      log.ok(`  mẫu ${code} #${t.id} ${t.status}; thử: TMĐT = ${fmt(test.total)} (T 10 tỷ, TB 2 tỷ, QLDA 2,5%, TV 0,4 tỷ, DP 5% – mô phỏng)`);
    });

    // 7. vai trò bổ sung cho Benchmark: không vai trò mẫu nào có bmk.benchmark.manage / bmk.consent.manage (phase 09 nhận 403) → quản trị cấu hình
    if (!lib.benchmarkRole) await sim.step(log, 'quản trị: vai trò bổ sung HT_BENCHMARK (bmk.benchmark.manage, bmk.consent.manage) cho gd, qs1', async () => {
      const admin = sim.as('admin');
      const probe = await sim.as('gd').raw('PUT', '/api/benchmark/consent', { decisions: [], policyVersion: 'x', note: null });
      const ROLE = 'HT_BENCHMARK', PERMS = ['bmk.benchmark.view', 'bmk.benchmark.manage', 'bmk.consent.manage'], USERS = ['gd', 'qs1'];
      let role = (await admin.get('/api/admin/roles')).find(x => x.roleCode === ROLE);
      role ??= await admin.post('/api/admin/roles', { roleCode: ROLE, roleName: 'Benchmark & chia sẻ dữ liệu (Hưng Thịnh mô phỏng)',
        description: 'Lưu báo cáo so sánh benchmark, quyết định chia sẻ dữ liệu ẩn danh (vai trò bổ sung – mô phỏng)', permissions: PERMS });
      for (const k of USERS) {
        const u = await admin.get(`/api/admin/users/${st.users[k].id}`);
        if (u.roles?.some(x => x.roleId === role.id)) continue;
        await admin.post(`/api/admin/users/${st.users[k].id}/roles`, { roleId: role.id, scopeType: 'COMPANY', companyId: st.company.id, branchId: null, departmentId: null,
          projectId: null, validFrom: null, validTo: null });
      }
      finding('ALL', 'PERMISSION', `Không vai trò mẫu nào có bmk.benchmark.manage / bmk.consent.manage: GĐ đặt chia sẻ dữ liệu → ${probe.status}. Đã tạo vai trò bổ sung ${ROLE}.`);
      await save({ benchmarkRole: { id: role.id, users: USERS, probeConsentStatus: probe.status } });
    });

    // 8. chia sẻ dữ liệu benchmark (bmk.SharingConsent) – TGĐ quyết định theo từng loại dữ liệu
    if (!lib.consent) await sim.step(log, 'benchmark: TGĐ ghi nhận quyết định chia sẻ dữ liệu ẩn danh (chi phí, tiến độ: đồng ý; tài chính: không)', async () => {
      const gdc = sim.as('gd');
      const cur = await gdc.get('/api/benchmark/consent');
      const res = await gdc.put('/api/benchmark/consent', { policyVersion: cur.policyVersion, note: 'Đồng ý chia sẻ ẩn danh chi phí, tiến độ, năng suất; không chia sẻ chất lượng, tài chính (mô phỏng)',
        decisions: cur.categories.map(c => ({ category: c.category, granted: ['COST', 'SCHEDULE', 'PRODUCTIVITY'].includes(c.category) })) });
      await save({ consent: res.categories.map(c => `${c.category}:${c.decision}`) });
      log.ok(`  chia sẻ: ${res.categories.map(c => `${c.category}=${c.decision}`).join(', ')} (pool ${res.poolEnabled ? 'bật' : 'tắt'})`);
    });

    // 9. mục tiêu ESG toàn công ty
    if (!lib.esgCompanyTargetId) await sim.step(log, 'ESG: mục tiêu toàn công ty năm 2030 (cường độ phát thải, mô phỏng)', async () => {
      const esg = sim.as('esg');
      const body = { projectId: null, targetYear: 2030, scope: null, targetType: 'INTENSITY', targetValue: 180, baselineValue: 240, baselineYear: 2026,
        note: 'Giảm 25% cường độ phát thải kg CO2e/m² sàn so với năm cơ sở 2026 (mục tiêu nội bộ mô phỏng)' };
      const r = await esg.raw('POST', '/api/esg/targets', body);
      if (r.status === 403) {
        // lỗi sản phẩm (xem bugs-14-thuvien-baocao-congthongtin.md): mục tiêu "toàn công ty" đòi phạm vi TENANT, vai trò phạm vi COMPANY bị chặn – không lách bằng admin
        finding('ALL', 'BUG', `ESG officer (vai trò phạm vi COMPANY) tạo mục tiêu toàn công ty → 403 ${r.json?.error?.message}`);
        await save({ esgCompanyTargetId: 'FORBIDDEN_COMPANY_SCOPE' });
        log.ok('  bỏ qua: mục tiêu toàn công ty bị chặn với vai trò phạm vi công ty (lỗi sản phẩm đã ghi)');
        return;
      }
      if (r.status >= 300) throw new sim.SimError(r.status, r.json?.error?.code, r.json?.error?.message, 'POST', '/api/esg/targets');
      await save({ esgCompanyTargetId: r.json.data.id });
    });

    // 10. dashboard tài chính gán cho vai trò Kế toán (rpt.DashboardRole) – KTT tạo từ mẫu
    if (!lib.financeDashboardId) await sim.step(log, 'Report Studio: KTT tạo dashboard "Dòng tiền và công nợ" từ mẫu, gán vai trò ACCOUNTANT', async () => {
      const r = await sim.as('ktt').post('/api/studio/dashboards/from-template', { templateCode: 'FINANCE', dashboardName: 'Dòng tiền và công nợ – Hưng Thịnh (mô phỏng)', assignToAudienceRole: true });
      const id = r.dashboard?.header?.id ?? r.dashboard?.id ?? r.id ?? r.dashboardId;
      await save({ financeDashboardId: id ?? true, financeDashboardNotes: r.notes ?? null });
      log.ok(`  dashboard #${id}; ghi chú: ${JSON.stringify(r.notes ?? r.omitted ?? []).slice(0, 200)}`);
    });

    await save({ done: !!(lib.legalDocId && lib.resources && lib.normSetId && lib.priceSetId && lib.typeConfig && lib.calcTemplateId && lib.benchmarkRole && lib.consent
      && lib.esgCompanyTargetId && lib.financeDashboardId) });
    return lib;
  });
}

// ================================================================================================================ phase
module.exports = {
  key: KEY,
  needs: ['09-bim-carbon-baocao'],
  async run(code, log) {
    const st = sim.state();
    const plan = st.projectPlan.find(p => p.code === code);
    const prj0 = st.projects[code];
    if (!prj0?.projectId || !prj0.mainContract?.id) throw new Error(`${code}: thiếu projectId / mainContract (cần phase 03)`);
    const { projectId, projectCode } = prj0;
    const main = prj0.mainContract;
    const n = Number(code.replace(/\D/g, '')) || 1;
    const pmKey = plan?.pm ?? 'gdda1';
    const pm = sim.as(pmKey), ktt = sim.as('ktt'), mh2 = sim.as('mh2'), esg = sim.as('esg'), qs1 = sim.as('qs1');
    const kdKey = n % 2 === 1 ? 'kd1' : 'kd2', kd = sim.as(kdKey);
    const qsKey = n % 2 === 1 ? 'qs2' : 'qs3', qs = sim.as(qsKey);
    const p14 = () => sim.state().projects[code].p14 ?? {};
    const save = fn => sim.updateState(s => { s.projects[code].p14 ??= {}; fn(s.projects[code].p14); });
    const memo = async (k, fn) => { if (p14()[k] !== undefined && p14()[k] !== null) return p14()[k]; const r = await fn(); await save(p => { p[k] = r; }); return r; };
    const TODAY = sim.today();

    // ------------------------------------------------------------------------------------------- 0. thư viện dùng chung
    const lib = await setupLibrary(log);

    // ------------------------------------------------------------------------------------------- 1. bộ định mức dự án (kế thừa bộ nội bộ)
    if (lib?.normSetId) await sim.step(log, `${qsKey}: bộ định mức dự án kế thừa SIM-DM-DN-2026, điều chỉnh hao phí theo điều kiện công trường (mô phỏng)`, () => memo('projectNormSetId', async () => {
      const setCode = `SIM-DM-${projectCode}`;
      let set = (await qs.get(`/api/est-library/norm-sets?search=${setCode}&pageSize=20`)).items.find(s => s.setCode === setCode);
      set ??= await qs.post('/api/est-library/norm-sets', { setCode, setName: `Định mức áp dụng dự án ${projectCode} (mô phỏng)`, sourceType: 'PROJECT', projectId,
        effectiveFrom: TODAY, copyFromSetId: lib.normSetId, description: 'Kế thừa định mức nội bộ, điều chỉnh hao phí nhân công theo điều kiện thi công thực tế (mô phỏng).' });
      const n1 = (await qs.get(`/api/est-library/norm-sets/${set.id}/norms?search=SIM.AF.22234&pageSize=5`)).items[0];
      if (n1 && !n1.changed) {
        const full = await qs.get(`/api/est-library/norms/${n1.id}`);
        await qs.put(`/api/est-library/norms/${n1.id}`, { normCode: full.normCode, workName: full.workName, uomText: full.uomText, chapter: full.chapter, workContent: full.workContent,
          techNote: 'Thi công trên cao > 6m – tăng hao phí nhân công 8% (mô phỏng)',
          components: full.components.map(c => ({ resourceId: c.resourceId, componentType: c.componentType, consumption: c.componentType === 'LABOR' ? Math.round(c.consumption * 1.08 * 1000) / 1000 : c.consumption,
            note: c.note, wastagePct: c.wastagePct })) });
      }
      return set.id;
    }));

    // ------------------------------------------------------------------------------------------- 2. hợp đồng thông minh (HĐ chính với CĐT)
    const contractText = () => [
      `HỢP ĐỒNG THI CÔNG XÂY DỰNG SỐ ${main.contractNo} – BẢN TRÍCH CÁC ĐIỀU KHOẢN CHÍNH (mô phỏng)`,
      `Công trình: ${plan?.name ?? projectCode}. Bên giao thầu: ${plan?.investor ?? 'Chủ đầu tư'}. Bên nhận thầu: Công ty CP Xây dựng Hưng Thịnh (mô phỏng).`,
      '',
      `Điều 3.1. Thời gian thực hiện hợp đồng: Nhà thầu hoàn thành toàn bộ công việc trong vòng 360 ngày kể từ ngày khởi công.`,
      '',
      `Điều 4.2. Tạm ứng: Chủ đầu tư tạm ứng cho Nhà thầu ${main.advancePercent ?? 10}% giá trị hợp đồng sau khi nhận được bảo lãnh tạm ứng.`,
      '',
      `Điều 4.5. Giữ lại bảo hành: Chủ đầu tư giữ lại ${main.retentionPercent ?? 5}% giá trị mỗi lần thanh toán cho đến khi Nhà thầu nộp bảo lãnh bảo hành.`,
      '',
      'Điều 5.1. Thời hạn thanh toán: Chủ đầu tư thanh toán cho Nhà thầu trong vòng 30 ngày kể từ ngày nhận đủ hồ sơ thanh toán hợp lệ.',
      '',
      'Điều 7.2. Thông báo sự kiện: Khi xảy ra sự kiện có thể dẫn tới gia hạn thời gian hoặc phát sinh chi phí, Nhà thầu phải thông báo bằng văn bản cho Chủ đầu tư trong vòng 14 ngày kể từ ngày xảy ra sự kiện.',
      '',
      'Điều 8.3. Phạt chậm tiến độ: Nhà thầu chịu phạt 0,1% giá trị phần việc chậm cho mỗi ngày chậm, tổng mức phạt không vượt quá 12% giá trị phần hợp đồng bị vi phạm.',
      '',
      `Điều 9.1. Bảo hành: Thời gian bảo hành công trình là ${main.warrantyMonths ?? 24} tháng kể từ ngày nghiệm thu bàn giao đưa vào sử dụng.`,
      '',
      'Điều 11.4. Giải quyết tranh chấp: Các bên ưu tiên thương lượng; nếu không thành, tranh chấp được giải quyết tại Trung tâm Trọng tài Thương mại theo quy tắc tố tụng của Trung tâm.',
    ].join('\n');

    const cdoc = await sim.step(log, `${pmKey}: tải bản trích hợp đồng ${main.contractNo} (.txt) lên hợp đồng`, () => memo('contractDoc', async () => {
      const d = await pm.upload('/api/documents', { file: file(Buffer.from('\ufeff' + contractText(), 'utf8'), `ban-trich-hop-dong-${projectCode}.txt`, 'text/plain'),
        title: `Hợp đồng ${main.contractNo} – bản trích điều khoản (mô phỏng)`, category: 'CONTRACT', confidentiality: 'INTERNAL', projectId: String(projectId),
        entityName: 'ctr.Contract', entityId: String(main.id) });
      return { id: d.id, documentNo: d.documentNo };
    }));

    const analysis = cdoc && await sim.step(log, `${pmKey}: đọc văn bản hợp đồng (trích xuất từng trang – không dùng AI)`, () => memo('contractAnalysis', async () => {
      const a = await pm.post(`/api/contracts/${main.id}/analyses`, { documentId: cdoc.id });
      if (a.status !== 'ANALYZED') finding(code, 'INFO', `Đọc hợp đồng: trạng thái ${a.status} – ${a.message ?? ''}`.slice(0, 400));
      return { id: a.id, status: a.status, pageCount: a.pageCount, textSource: a.textSource, message: a.message };
    }));

    const CLAUSES = [
      ['PAYMENT_TERM', 'Thời hạn thanh toán 30 ngày', 'Điều 5.1', 'Chủ đầu tư thanh toán cho Nhà thầu trong vòng 30 ngày kể từ ngày nhận đủ hồ sơ thanh toán hợp lệ.', 30, 'DAYS'],
      ['NOTICE_PERIOD', 'Thời hạn thông báo sự kiện 14 ngày', 'Điều 7.2', 'Nhà thầu phải thông báo bằng văn bản cho Chủ đầu tư trong vòng 14 ngày kể từ ngày xảy ra sự kiện.', 14, 'DAYS'],
      ['DELAY_PENALTY', 'Phạt chậm tiến độ 0,1%/ngày', 'Điều 8.3', 'Nhà thầu chịu phạt 0,1% giá trị phần việc chậm cho mỗi ngày chậm', 0.1, 'PERCENT'],
      ['WARRANTY', `Bảo hành ${main.warrantyMonths ?? 24} tháng`, 'Điều 9.1', `Thời gian bảo hành công trình là ${main.warrantyMonths ?? 24} tháng kể từ ngày nghiệm thu bàn giao đưa vào sử dụng.`, main.warrantyMonths ?? 24, 'MONTHS'],
      ['ADVANCE', `Tạm ứng ${main.advancePercent ?? 10}%`, 'Điều 4.2', `Chủ đầu tư tạm ứng cho Nhà thầu ${main.advancePercent ?? 10}% giá trị hợp đồng sau khi nhận được bảo lãnh tạm ứng.`, main.advancePercent ?? 10, 'PERCENT'],
      ['DISPUTE', 'Giải quyết tranh chấp bằng trọng tài', 'Điều 11.4', 'tranh chấp được giải quyết tại Trung tâm Trọng tài Thương mại theo quy tắc tố tụng của Trung tâm.', null, null],
    ];
    const clauses = analysis && await sim.step(log, `${pmKey}: nhập & xác nhận ${CLAUSES.length} điều khoản có trích dẫn nguyên văn từ trang đã đọc`, () => memo('clauses', async () => {
      const intel = await pm.get(`/api/contracts/${main.id}/intelligence`);
      const out = {};
      for (const [type, title, ref, quote, value, unit] of CLAUSES) {
        const ex = intel.clauses.find(c => c.clauseRef === ref && c.clauseType === type);
        const c = ex ?? await pm.post(`/api/contracts/${main.id}/clauses`, { clauseType: type, title, clauseRef: ref, quote, summary: `${title} (theo ${ref}, mô phỏng)`,
          valueNumber: value, valueUnit: unit, analysisId: analysis.id, pageNo: 1 });
        out[type] = c.id;
      }
      return out;
    }));

    if (clauses) await sim.step(log, `${pmKey}: nghĩa vụ hợp đồng (3) + mốc hợp đồng`, () => memo('obligations', async () => {
      const U = k => st.users[k].id;
      const o1 = await pm.post(`/api/contracts/${main.id}/obligations`, { title: 'Nộp hồ sơ thanh toán đợt kế tiếp kèm biên bản nghiệm thu', description: 'Theo Điều 5.1 – hồ sơ đủ để CĐT thanh toán trong 30 ngày (mô phỏng).',
        party: 'OURS', dueDate: sim.today(10), responsibleUserId: U('kt1'), clauseId: clauses.PAYMENT_TERM });
      const o2 = await pm.post(`/api/contracts/${main.id}/obligations`, { title: 'Chủ đầu tư thanh toán hồ sơ đã nộp trong 30 ngày', description: 'Theo dõi hạn thanh toán của CĐT (mô phỏng).',
        party: 'COUNTERPARTY', dueDate: sim.today(25), responsibleUserId: U('ktt'), clauseId: clauses.PAYMENT_TERM });
      const o3 = await pm.post(`/api/contracts/${main.id}/obligations`, { title: 'Duy trì bảo lãnh tạm ứng đến khi thu hồi hết tạm ứng', description: 'Theo Điều 4.2 (mô phỏng).',
        party: 'OURS', dueDate: sim.today(-2), responsibleUserId: U('ktt'), clauseId: clauses.ADVANCE });
      await pm.post(`/api/obligations/${o3.id}/status`, { status: 'DONE', note: 'Đã gia hạn bảo lãnh tạm ứng với ngân hàng (mô phỏng)', rowVersion: o3.rowVersion });
      let ms = null;
      try {
        ms = await pm.post(`/api/contracts/${main.id}/milestones`, { milestoneName: 'Nghiệm thu hoàn thành bàn giao công trình', milestoneType: 'HANDOVER', plannedDate: sim.today(120),
          clauseId: null, note: '(mô phỏng)' });
      } catch (e) { log.fail('  mốc hợp đồng', e); }
      return { ids: [o1.id, o2.id, o3.id], milestoneId: ms?.id ?? null };
    }));

    // sự kiện + khiếu nại: E1 đã thông báo → hồ sơ khiếu nại gia hạn (duyệt nội bộ → gửi → CĐT quyết định); E2 mới, sắp đến hạn thông báo (cảnh báo rủi ro)
    const events = clauses && await sim.step(log, `${pmKey}: ghi 2 sự kiện hợp đồng (bàn giao mặt bằng chậm – đã thông báo; thay đổi thiết kế – chờ thông báo)`, () => memo('events', async () => {
      const intel = await pm.get(`/api/contracts/${main.id}/intelligence`);
      let e1 = intel.events.find(e => e.eventType === 'SITE_ACCESS');
      e1 ??= await pm.post(`/api/contracts/${main.id}/events`, { eventType: 'SITE_ACCESS', title: 'Chủ đầu tư bàn giao mặt bằng khu vực phụ trợ chậm',
        description: 'Mặt bằng khu phụ trợ (bể nước ngầm, trạm điện) bàn giao chậm so với tiến độ được duyệt, tổ đội phải chờ việc (mô phỏng).',
        eventDate: sim.today(-12), impactDays: 6 + (n % 3), impactAmount: null, fieldIssueId: null });
      if (e1.status === 'RECORDED')
        e1 = await pm.post(`/api/contract-events/${e1.id}/notice`, { notifiedOn: sim.today(-8), reference: `CV-${projectCode}-${String(n).padStart(2, '0')}/TB (mô phỏng)`, rowVersion: e1.rowVersion });
      let e2 = intel.events.find(e => e.eventType === 'DESIGN_CHANGE');
      e2 ??= await pm.post(`/api/contracts/${main.id}/events`, { eventType: 'DESIGN_CHANGE', title: 'CĐT thay đổi thiết kế hệ mái / kết cấu phụ',
        description: 'Văn bản điều chỉnh thiết kế của CĐT làm tăng khối lượng và thời gian thi công một số hạng mục (mô phỏng).',
        eventDate: sim.today(-9), impactDays: 4, impactAmount: Math.round(main.value * 0.002 / 1e6) * 1e6, fieldIssueId: null });
      return { e1: { id: e1.id, no: e1.eventNo, status: e1.status, noticeDue: e1.noticeDueDate }, e2: { id: e2.id, no: e2.eventNo, status: e2.status, noticeDue: e2.noticeDueDate } };
    }));

    if (events) await sim.step(log, `${pmKey}: hồ sơ khiếu nại gia hạn (căn cứ: điều khoản + sự kiện + văn bản HĐ) → ktt duyệt → ghi nhận đã gửi${n % 2 ? ' → CĐT chấp nhận một phần' : ''}`, () => memo('claim', async () => {
      const intel = await pm.get(`/api/contracts/${main.id}/intelligence`);
      let claim = intel.claims[0] ? await pm.get(`/api/contract-claims/${intel.claims[0].id}`) : null;
      const days = 6 + (n % 3);
      claim ??= await pm.post(`/api/contracts/${main.id}/claims`, { claimType: 'TIME', title: `Yêu cầu gia hạn ${days} ngày do bàn giao mặt bằng chậm`,
        basis: `Theo Điều 7.2, Nhà thầu đã thông báo đúng hạn sự kiện ${events.e1.no}; mặt bằng bàn giao chậm làm kéo dài đường găng. Đề nghị gia hạn ${days} ngày (mô phỏng).`,
        claimedAmount: null, claimedDays: days,
        evidence: [{ evidenceType: 'CLAUSE', refId: clauses.NOTICE_PERIOD, note: 'Điều 7.2' }, { evidenceType: 'EVENT', refId: events.e1.id, note: null },
          ...(cdoc ? [{ evidenceType: 'DOCUMENT', refId: cdoc.id, note: 'Bản trích hợp đồng' }] : [])] });
      if (claim.status === 'DRAFT') claim = await pm.post(`/api/contract-claims/${claim.id}/submit`);
      if (claim.status === 'PENDING_APPROVAL') { await sim.approveAll(claim.workflowInstanceId); claim = await pm.get(`/api/contract-claims/${claim.id}`); }
      if (claim.status === 'APPROVED')
        claim = await pm.post(`/api/contract-claims/${claim.id}/sent`, { submittedOn: TODAY, reference: `CV-${projectCode}-${String(n).padStart(2, '0')}/KN (mô phỏng)`, rowVersion: claim.rowVersion });
      if (claim.status === 'SUBMITTED' && n % 2 === 1)
        claim = await pm.post(`/api/contract-claims/${claim.id}/decision`, { status: 'PARTIALLY_ACCEPTED', awardedAmount: null, awardedDays: days - 2, decidedOn: TODAY,
          note: `CĐT chấp thuận gia hạn ${days - 2} ngày theo văn bản trả lời (mô phỏng)`, rowVersion: claim.rowVersion });
      return { id: claim.id, claimNo: claim.claimNo, status: claim.status, evidence: claim.evidence.length };
    }));

    // ------------------------------------------------------------------------------------------- 3. hợp đồng nguyên tắc + phụ lục giá (ctr.ContractPriceItem, ctr.AppendixPriceItem)
    await sim.step(log, 'mh2: hợp đồng nguyên tắc cung cấp vật liệu xây (bảng giá) → duyệt → phụ lục điều chỉnh giá → duyệt', () => memo('framework', async () => {
      const M = st.procurement.materials;
      const keys = ['XIMANG', 'CAT', 'DA', 'GACH'];
      const sup = st.partners.suppliers[(n + 1) % st.partners.suppliers.length];
      const VAT = 8; // thuế suất GTGT vật liệu mô phỏng – cùng giả định phase 06 (hệ thống không có danh mục thuế suất)
      const qty = { XIMANG: 40 * n, CAT: 120 * n, DA: 150 * n, GACH: 60000 * n };
      const ceiling = Math.round(keys.reduce((t, k) => t + qty[k] * M[k].price, 0) * 1.1 / 1e6) * 1e6;
      let c = p14().frameworkWip?.contractId ? await mh2.get(`/api/contracts/${p14().frameworkWip.contractId}`) : null;
      if (!c) c = await mh2.post('/api/contracts', { contractType: 'SUPPLY', projectId, partnerId: sup.id, contractName: `HĐ nguyên tắc cung cấp vật liệu xây – ${projectCode} (mô phỏng)`, contractNo: null,
        signedDate: sim.today(-5), effectiveDate: sim.today(-5), expiryDate: sim.today(365), currencyCode: 'VND', originalValue: 0, vatRate: VAT, advancePercent: 0, retentionPercent: 0,
        warrantyMonths: 0, pricingType: 'UNIT_PRICE', boqId: null, rfqAwardId: null, workPackageId: null, tenderPackageId: null, ownerUserId: st.users.mh1.id, note: '(mô phỏng)',
        lines: null, paymentTerms: null, isFramework: true, frameworkCeiling: ceiling,
        priceItems: keys.map(k => ({ materialId: M[k].id, unitPrice: Math.round(M[k].price * 0.97), vatRate: VAT, maxQuantity: qty[k], note: 'Giá mô phỏng' })) });
      await save(p => { p.frameworkWip = { contractId: c.id }; });
      if (c.status === 'DRAFT') c = await mh2.post(`/api/contracts/${c.id}/submit`);
      if (c.status === 'PENDING_APPROVAL') { await sim.approveAll(c.workflowInstanceId); c = await mh2.get(`/api/contracts/${c.id}`); }
      const up = ['XIMANG', 'CAT']; // chỉ dòng thay đổi giá (máy chủ từ chối dòng không đổi)
      let apx = await mh2.post(`/api/price-appendices/contract/${c.id}`, { signedDate: sim.today(-1), effectiveDate: sim.today(-1), newExpiryDate: null, newCeiling: Math.round(ceiling * 1.05 / 1e6) * 1e6,
        description: 'Điều chỉnh đơn giá xi măng, cát theo thông báo giá nhà cung cấp tháng 12/2026 (mô phỏng)',
        items: up.map(k => ({ materialId: M[k].id, unitPrice: Math.round(M[k].price * 0.97 * 1.04), vatRate: VAT, maxQuantity: qty[k], note: '+4% (mô phỏng)' })) });
      apx = await mh2.post(`/api/price-appendices/${apx.id}/submit`);
      await sim.approveAll(apx.workflowInstanceId);
      apx = await mh2.get(`/api/price-appendices/${apx.id}`);
      return { contractId: c.id, contractNo: c.contractNo, supplierId: sup.id, ceiling, appendixId: apx.id, appendixNo: apx.appendixNo, appendixStatus: apx.status };
    }));

    // ------------------------------------------------------------------------------------------- 4. gói thầu mới (giai đoạn 2) – đọc HSMT (tnd.DocumentAnalysis / DocumentPage)
    // gói thầu của dự án đã TRÚNG (WON) nên không đọc thêm tài liệu được → kinh doanh theo đuổi gói thầu giai đoạn 2 cùng CĐT
    await sim.step(log, `${kdKey}: gói thầu giai đoạn 2 cùng CĐT → tải HSMT (.txt) → đọc trang → 5 yêu cầu có trích dẫn`, () => memo('tender', async () => {
      const investorId = st.partners.investors[code];
      const est = Math.round((plan?.value ?? 20e9) * 0.25 / 1e6) * 1e6;
      let t = p14().tenderWip ?? null;
      if (!t) {
        const tp = await kd.post('/api/tenders', { packageCode: null, packageName: `Gói thầu giai đoạn 2 (mở rộng) – ${plan?.name ?? projectCode} (mô phỏng)`, projectId: null, opportunityId: null,
          investorPartnerId: investorId, estimatedValue: est, plannedBudget: Math.round(est * 0.004 / 1e6) * 1e6, bidSecurityAmount: Math.round(est * 0.015 / 1e6) * 1e6,
          issueDate: sim.today(-2), submissionDeadline: `${sim.today(30)}T02:00:00Z`, openingDate: `${sim.today(30)}T03:00:00Z`, ownerUserId: st.users[kdKey].id,
          contractType: 'LUMP_SUM' });
        t = { tenderId: tp.id, packageCode: tp.packageCode };
        await save(p => { p.tenderWip = t; });
      }
      const hsmt = [
        `HỒ SƠ MỜI THẦU – GÓI THẦU GIAI ĐOẠN 2 (MỞ RỘNG) – ${plan?.name ?? projectCode} – BẢN TRÍCH (mô phỏng)`,
        '',
        'Chương III. Tiêu chuẩn đánh giá hồ sơ dự thầu.',
        `Mục 1. Năng lực tài chính: Doanh thu bình quân 3 năm gần nhất tối thiểu ${fmt(Math.round(est * 1.5 / 1e9))} tỷ đồng.`,
        '',
        'Mục 2. Kinh nghiệm: Nhà thầu đã hoàn thành tối thiểu 02 hợp đồng tương tự với vai trò nhà thầu chính trong 05 năm gần đây.',
        '',
        'Mục 3. Nhân sự chủ chốt: Chỉ huy trưởng công trường có tối thiểu 07 năm kinh nghiệm và chứng chỉ hành nghề phù hợp.',
        '',
        `Mục 4. Bảo đảm dự thầu: Giá trị bảo đảm dự thầu là ${fmt(Math.round(est * 0.015 / 1e6) * 1e6)} đồng, hiệu lực tối thiểu 120 ngày kể từ thời điểm đóng thầu.`,
        '',
        'Mục 5. Tiến độ: Thời gian thực hiện gói thầu không quá 240 ngày.',
      ].join('\n');
      if (!t.documentId) {
        const d = await kd.upload('/api/documents', { file: file(Buffer.from('\ufeff' + hsmt, 'utf8'), `hsmt-giai-doan-2-${projectCode}.txt`, 'text/plain'),
          title: `HSMT giai đoạn 2 – ${projectCode} (mô phỏng)`, category: 'TENDER', confidentiality: 'INTERNAL', entityName: 'tnd.TenderPackage', entityId: String(t.tenderId) });
        t = { ...t, documentId: d.id };
        await save(p => { p.tenderWip = t; });
      }
      if (!t.analysisId) {
        const a = await kd.post(`/api/tenders/${t.tenderId}/analyses`, { documentId: t.documentId });
        t = { ...t, analysisId: a.id, analysisStatus: a.status, pages: a.pageCount };
        await save(p => { p.tenderWip = t; });
      }
      if (!t.requirementIds) {
        const ids = [];
        const have = ((await kd.get(`/api/tenders/${t.tenderId}/intelligence`)).requirements ?? []).map(r => [r.title, r.id]);
        for (const [category, title, quote, value, unit, mandatory] of [
          ['QUALIFICATION', 'Doanh thu bình quân 3 năm', `Doanh thu bình quân 3 năm gần nhất tối thiểu ${fmt(Math.round(est * 1.5 / 1e9))} tỷ đồng.`, Math.round(est * 1.5 / 1e9) * 1e9, 'AMOUNT', true],
          ['QUALIFICATION', '02 hợp đồng tương tự trong 05 năm', 'Nhà thầu đã hoàn thành tối thiểu 02 hợp đồng tương tự với vai trò nhà thầu chính trong 05 năm gần đây.', 2, 'COUNT', true],
          ['PERSONNEL', 'Chỉ huy trưởng ≥ 07 năm kinh nghiệm', 'Chỉ huy trưởng công trường có tối thiểu 07 năm kinh nghiệm và chứng chỉ hành nghề phù hợp.', 7, 'YEARS', true],
          ['BID_SECURITY', 'Bảo đảm dự thầu', `Giá trị bảo đảm dự thầu là ${fmt(Math.round(est * 0.015 / 1e6) * 1e6)} đồng, hiệu lực tối thiểu 120 ngày kể từ thời điểm đóng thầu.`, Math.round(est * 0.015 / 1e6) * 1e6, 'AMOUNT', true],
          ['DURATION', 'Thời gian thực hiện ≤ 240 ngày', 'Thời gian thực hiện gói thầu không quá 240 ngày.', 240, 'DAYS', true],
        ]) {
          const ex = have.find(([ti]) => ti === title);
          if (ex) { ids.push(ex[1]); continue; }
          const r = await kd.raw('POST', `/api/tenders/${t.tenderId}/requirements`, { category, title, quote, summary: '(mô phỏng)', value, unit, isMandatory: mandatory });
          if (r.status < 300) ids.push(r.json.data.id); else throw new sim.SimError(r.status, r.json?.error?.code, r.json?.error?.message, 'POST', `requirements ${category}`);
        }
        t = { ...t, requirementIds: ids };
      }
      return t;
    }));

    // ------------------------------------------------------------------------------------------- 5. ESG: mục tiêu dự án
    await sim.step(log, 'esg: mục tiêu phát thải tuyệt đối năm 2027 của dự án (mô phỏng)', () => memo('esgTargetId', async () => {
      const baseT = Math.max(1, Math.round((sim.state().projects[code].carbon?.totalKg ?? 20000) / 1000 * 10) / 10);
      const t = await esg.post('/api/esg/targets', { projectId, targetYear: 2027, scope: null, targetType: 'ABSOLUTE', targetValue: Math.round(baseT * 0.85 * 10) / 10,
        baselineValue: baseT, baselineYear: 2026, note: `Giảm 15% phát thải (t CO2e) so với lũy kế 2026 của dự án ${projectCode} (mục tiêu nội bộ mô phỏng)` });
      return t.id;
    }));

    // ------------------------------------------------------------------------------------------- 6. benchmark: lưu báo cáo so sánh (bmk.Comparison)
    if (lib?.benchmarkRole) await sim.step(log, 'qs1: lưu báo cáo so sánh benchmark của dự án', () => memo('benchmarkComparisonId', async () => {
      const c = await qs1.post('/api/benchmark/comparisons', { title: `So sánh suất chi phí – tiến độ dự án ${projectCode} với danh mục công ty (mô phỏng)`, criteria: { projectId } });
      const id = c.header?.id ?? c.id;
      log.ok(`  báo cáo ${c.header?.comparisonNo ?? id}: ${c.result?.metrics?.length ?? '?'} chỉ số`);
      return id;
    }));

    // ------------------------------------------------------------------------------------------- 7. cổng chủ đầu tư: tài liệu + phiên bản, phê duyệt, trao đổi
    const portal = sim.state().projects[code].portal;
    if (!portal?.clientUserName) log.fail('cổng CĐT', new Error('chưa có tài khoản CĐT (phase 07 bước cổng CĐT)'));
    else {
      let clientToken = null;
      const client = async (method, url, body) => {
        if (!clientToken) {
          const l = await sim.raw('POST', '/api/auth/login', { body: { tenantCode: sim.TENANT, userName: portal.clientUserName, password: portal.clientPassword } });
          if (l.status !== 200) throw new sim.SimError(l.status, l.json?.error?.code, l.json?.error?.message, 'POST', '/api/auth/login (CĐT)');
          clientToken = l.json.data.accessToken;
        }
        const r = await sim.raw(method, url, { token: clientToken, body });
        if (r.status >= 300) throw new sim.SimError(r.status, r.json?.error?.code, r.json?.error?.message, method, url);
        return r.json?.data;
      };
      const base = `/api/projects/${projectId}/client-portal`;

      const docs = await sim.step(log, `${pmKey}: tải 2 tài liệu PDF (bản vẽ kiến trúc, hồ sơ nghiệm thu) và công bố lên cổng CĐT (phiên bản 1)`, () => memo('portalDocs', async () => {
        const out = [];
        for (const [cat, pcat, title, lines] of [
          ['DESIGN', 'DRAWING', `Bản vẽ kiến trúc mặt bằng tầng điển hình – ${projectCode} (mô phỏng)`, [`Ban ve kien truc mat bang tang dien hinh - ${projectCode}`, 'Phien ban 1 - phat hanh de CDT phe duyet', '(du lieu mo phong)']],
          ['ACCEPTANCE', 'ACCEPTANCE', `Hồ sơ nghiệm thu giai đoạn phần thân – ${projectCode} (mô phỏng)`, [`Ho so nghiem thu giai doan phan than - ${projectCode}`, 'Bien ban, nhat ky, ket qua thi nghiem', '(du lieu mo phong)']],
        ]) {
          const d = await pm.upload('/api/documents', { file: file(makePdf(lines), `${cat.toLowerCase()}-${projectCode}.pdf`, 'application/pdf'), title, category: cat,
            confidentiality: 'INTERNAL', projectId: String(projectId) });
          const pub = await pm.post(`${base}/publications`, { itemType: 'DOCUMENT', sourceId: d.id, category: pcat, title, note: 'Phát hành cho CĐT (mô phỏng)' });
          out.push({ docId: d.id, pubId: pub.id, title, cat });
        }
        return out;
      }));

      // bản vẽ cập nhật phiên bản 2 → công bố phiên bản mới
      if (docs) await sim.step(log, `${pmKey}: cập nhật bản vẽ lên phiên bản 2 và công bố phiên bản mới cho CĐT`, () => memo('portalV2', async () => {
        const d = docs[0];
        await pm.upload(`/api/documents/${d.docId}/versions`, { file: file(makePdf([`Ban ve kien truc - ${projectCode}`, 'Phien ban 2 - cap nhat theo y kien CDT', '(du lieu mo phong)']), `design-${projectCode}-v2.pdf`, 'application/pdf'),
          changeNote: 'Cập nhật vị trí cửa thoát hiểm theo góp ý CĐT (mô phỏng)' });
        const p = await pm.post(`${base}/publications/${d.pubId}/versions`, { note: 'Phiên bản 2 – cập nhật theo góp ý (mô phỏng)' });
        return { pubId: d.pubId, latestVersionNo: p.latestVersionNo };
      }));

      if (docs) await sim.step(log, `${pmKey}: trình CĐT phê duyệt bản vẽ + hồ sơ nghiệm thu → CĐT ${n % 2 ? 'phê duyệt (xác thực lại mật khẩu)' : 'yêu cầu bổ sung → trình lại → phê duyệt'}`, () => memo('portalApproval', async () => {
        let a = p14().portalApprovalWip;
        if (!a) {
          const r = await pm.post(`${base}/approvals`, { requestType: 'DESIGN', title: `Phê duyệt bản vẽ kiến trúc và hồ sơ nghiệm thu phần thân – ${projectCode}`,
            description: 'Kính đề nghị Quý CĐT xem xét, phê duyệt (mô phỏng).', milestoneId: null, dueDate: sim.today(7), publicationIds: docs.map(d => d.pubId) });
          a = { id: r.header?.id ?? r.id, approvalNo: r.header?.approvalNo };
          await save(p => { p.portalApprovalWip = a; });
        }
        let cur = await pm.get(`${base}/approvals/${a.id}`);
        if (n % 2 === 0 && cur.header.status === 'PENDING' && cur.header.round === 1) {
          await client('POST', `/api/client-portal/projects/${projectId}/approvals/${a.id}/decision`, { action: 'REQUEST_INFO',
            comment: 'Đề nghị bổ sung kết quả thí nghiệm nén mẫu bê tông cột tầng 2 (mô phỏng).', password: portal.clientPassword });
          cur = await pm.get(`${base}/approvals/${a.id}`);
        }
        if (cur.header.status !== 'PENDING' && cur.header.status !== 'APPROVED' && cur.header.status !== 'REJECTED') {
          await pm.post(`${base}/approvals/${a.id}/resubmit`, { comment: 'Đã bổ sung kết quả thí nghiệm nén mẫu (mô phỏng).', publicationIds: docs.map(d => d.pubId) });
          cur = await pm.get(`${base}/approvals/${a.id}`);
        }
        if (cur.header.status === 'PENDING') {
          await client('POST', `/api/client-portal/projects/${projectId}/approvals/${a.id}/decision`, { action: 'APPROVE', comment: 'Đồng ý phê duyệt (mô phỏng).', password: portal.clientPassword });
          cur = await pm.get(`${base}/approvals/${a.id}`);
        }
        return { id: a.id, approvalNo: cur.header.approvalNo, status: cur.header.status, round: cur.header.round, items: cur.items.length, history: cur.history.map(h => h.action) };
      }));

      await sim.step(log, `cổng CĐT: CĐT gửi yêu cầu làm rõ → ${pmKey} trả lời → đóng; ${pmKey} gửi thông báo → CĐT phản hồi`, () => memo('portalThreads', async () => {
        const t1 = await client('POST', `/api/client-portal/projects/${projectId}/threads`, { kind: 'CLARIFICATION', subject: 'Làm rõ cao độ hoàn thiện sàn tầng 1',
          body: 'Đề nghị nhà thầu làm rõ cao độ hoàn thiện sàn tầng 1 so với cốt sân (mô phỏng).', targetType: 'PROJECT', targetId: null });
        const t1id = t1.header?.id ?? t1.id;
        await pm.post(`${base}/threads/${t1id}/messages`, { body: 'Cao độ hoàn thiện sàn tầng 1 là +0,450 so với cốt sân hoàn thiện ±0,000 theo bản vẽ KT-03 (mô phỏng).' });
        await client('POST', `/api/client-portal/projects/${projectId}/threads/${t1id}/messages`, { body: 'Đã rõ, cảm ơn nhà thầu (mô phỏng).' });
        await client('POST', `/api/client-portal/projects/${projectId}/threads/${t1id}/close`);
        const t2 = await pm.post(`${base}/threads`, { kind: 'COMMENT', subject: 'Thông báo kế hoạch đổ bê tông sàn mái',
          body: `Nhà thầu dự kiến đổ bê tông sàn mái ngày ${sim.today(5)}; kính mời CĐT cử giám sát tham gia (mô phỏng).`, targetType: 'PROJECT', targetId: null });
        const t2id = t2.header?.id ?? t2.id;
        await client('POST', `/api/client-portal/projects/${projectId}/threads/${t2id}/messages`, { body: 'CĐT sẽ cử cán bộ giám sát tham gia (mô phỏng).' });
        return [t1id, t2id];
      }));
    }

    // ------------------------------------------------------------------------------------------- 8. Report Studio: mẫu Excel, dashboard cổ điển + widget, dashboard theo vai trò, phân tích
    await sim.step(log, `${pmKey}: tải mẫu báo cáo Excel (rpt.ReportTemplate) – hệ thống đọc bố cục (không dùng AI)`, () => memo('studioTemplateId', async () => {
      const r = await pm.upload('/api/studio/templates', { file: file(costTemplate(projectCode), `Mau bao cao chi phi ${projectCode}.xlsx`, 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet') });
      log.ok(`  mẫu #${r.id}: ${r.status}, ${r.layout?.blocks?.length ?? '?'} khối, ${r.mappings?.length ?? 0} ánh xạ${r.message ? ' – ' + r.message : ''}`);
      return r.id;
    }));

    await sim.step(log, `${pmKey}: bảng điều khiển động của dự án với 3 widget (rpt.Widget)`, () => memo('legacyDashboard', async () => {
      let b = p14().legacyDashboardWip;
      if (!b) { const d = await pm.post('/api/dashboards', { dashboardName: `Theo dõi hợp đồng & mua hàng – ${projectCode} (mô phỏng)`, description: 'Bảng theo dõi nhanh của GĐDA (mô phỏng)', isShared: false }); b = { id: d.id ?? d.header?.id }; await save(p => { p.legacyDashboardWip = b; }); }
      const f = [{ field: 'projectCode', op: 'EQ', value: projectCode }];
      const ws = [
        { title: 'Tổng giá trị hợp đồng hiện hành', widgetType: 'KPI', sourceCode: 'CONTRACT', query: { columns: [{ field: 'currentValue', aggregate: 'SUM' }], filters: f }, visual: null, width: 4, height: 3 },
        { title: 'Hợp đồng theo loại', widgetType: 'BAR', sourceCode: 'CONTRACT', query: { columns: [{ field: 'contractType' }, { field: 'currentValue', aggregate: 'SUM' }], filters: f }, visual: { type: 'BAR', labelColumn: 0, valueColumns: [1] }, width: 8, height: 3 },
        { title: 'Đơn mua hàng theo trạng thái', widgetType: 'PIE', sourceCode: 'PURCHASE_ORDER', query: { columns: [{ field: 'status' }, { field: 'totalAmount', aggregate: 'SUM' }], filters: f }, visual: { type: 'PIE', labelColumn: 0, valueColumns: [1] }, width: 6, height: 3 },
      ];
      let detail = await pm.get(`/api/dashboards/${b.id}`);
      for (const w of ws) if (!detail.widgets.some(x => x.title === w.title)) detail = await pm.post(`/api/dashboards/${b.id}/widgets`, w);
      const data = await pm.get(`/api/dashboards/${b.id}/widgets/${detail.widgets[0].id}/data`);
      return { id: b.id, widgets: detail.widgets.map(w => w.id), firstValue: data.result?.rows?.[0]?.[0] ?? null };
    }));

    await sim.step(log, `${pmKey}: dashboard "Kiểm soát dự án" từ mẫu, gán vai trò PROJECT_MANAGER (rpt.DashboardRole)`, () => memo('roleDashboard', async () => {
      const r = await pm.post('/api/studio/dashboards/from-template', { templateCode: 'PROJECT_CONTROL', dashboardName: `Kiểm soát dự án ${projectCode} (mô phỏng)`, assignToAudienceRole: true });
      return { id: r.dashboard?.header?.id ?? r.dashboard?.id ?? r.id ?? null, notes: r.notes ?? null };
    }));

    const ceoDash = prj0.reports?.dashboardId;
    if (ceoDash) await sim.step(log, `gd: gán dashboard điều hành CEO #${ceoDash} cho vai trò DIRECTOR`, () => memo('ceoDashboardRoles', async () => {
      const gdc = sim.as('gd');
      const roles = await gdc.get('/api/admin/roles');
      const dir = roles.find(r => r.roleCode === 'DIRECTOR');
      const d = await gdc.put(`/api/studio/dashboards/${ceoDash}/roles`, { roleIds: [dir.id] });
      return (d.roles ?? d.header?.roles ?? [dir.id]).map(x => x.roleCode ?? x.id ?? x);
    }));

    await sim.step(log, `${pmKey}: phân tích dữ liệu (rpt.InsightRun) – liên phân hệ + dự báo chi phí của dự án`, () => memo('insights', async () => {
      const f = [{ dimension: 'PROJECT', op: 'IN', values: [projectCode] }];
      const out = [];
      for (const req of [{ kind: 'CROSS_MODULE', filters: f }, { kind: 'FORECAST', measure: 'COST_ACTUAL', months: 6, horizon: 3, filters: f }, { kind: 'ANOMALY', measure: 'COST_ACTUAL', dimension: 'TIME', months: 6, filters: f }]) {
        const r = await pm.raw('POST', '/api/studio/insights/analyze', req);
        if (r.status < 300) out.push({ kind: req.kind, runId: r.json.data.runId, status: r.json.data.status });
        else log.fail(`  phân tích ${req.kind}`, new sim.SimError(r.status, r.json?.error?.code, r.json?.error?.message, 'POST', '/api/studio/insights/analyze'));
      }
      if (!out.length) throw new Error('không phân tích nào chạy được');
      return out;
    }));

    // ------------------------------------------------------------------------------------------- 9. trung tâm rủi ro: đánh giá lại → khuyến nghị → GĐDA ghi nhận
    await sim.step(log, `${pmKey}: đánh giá lại rủi ro dự án → khuyến nghị liên phân hệ → ghi nhận`, () => memo('intel', async () => {
      const risk = await pm.post(`/api/intelligence/projects/${projectId}/risk/refresh`);
      const recs = (await pm.get(`/api/intelligence/recommendations?projectId=${projectId}&pageSize=50`)).items;
      let decided = null;
      const open = recs.find(r => r.status === 'OPEN' && r.severity === 'HIGH') ?? recs.find(r => r.status === 'OPEN');
      if (open) {
        const d = await pm.post(`/api/intelligence/recommendations/${open.id}/decision`, { status: 'ACKNOWLEDGED', note: 'Đã giao kỹ sư hợp đồng xử lý trong tuần (mô phỏng)', rowVersion: open.rowVersion });
        decided = { id: d.id, rule: d.ruleCode, status: d.status };
      } else finding(code, 'INFO', `Đánh giá rủi ro không sinh khuyến nghị nào (mức ${risk.overallLevel ?? risk.assessment?.overallLevel ?? '?'})`);
      return { level: risk.overallLevel ?? risk.assessment?.overallLevel ?? null, recommendations: recs.map(r => `${r.ruleCode}:${r.severity}`), decided };
    }));

    const fin = p14();
    log.ok(`TỔNG ${code}: HĐ ${fin.clauses ? Object.keys(fin.clauses).length : 0} điều khoản, ${fin.obligations?.ids?.length ?? 0} nghĩa vụ, khiếu nại ${fin.claim?.claimNo ?? '-'} ${fin.claim?.status ?? ''}; `
      + `HĐ nguyên tắc ${fin.framework?.contractNo ?? '-'} + ${fin.framework?.appendixNo ?? '-'}; gói thầu ${fin.tender?.packageCode ?? '-'}; phê duyệt CĐT ${fin.portalApproval?.status ?? '-'}; `
      + `khuyến nghị ${fin.intel?.recommendations?.length ?? 0}`);
  },
};
