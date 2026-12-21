/*
 * Phase 13 – Danh mục vật tư, kho, đối tác, tổ chức. DỮ LIỆU MÔ PHỎNG: tên hãng, thương hiệu, số tài khoản, số giấy phép,
 * mã NCC, hệ số quy đổi đóng bao, tồn tối thiểu… là giả lập để demo – không phải dữ liệu thật.
 *
 * CẤP CÔNG TY (chạy một lần, có khóa riêng `state.json.p13lock` + kiểm tra tồn tại qua API trước khi tạo):
 *   mh2 (PROCUREMENT, mat.material.manage): nhà sản xuất, thương hiệu, nhóm vật tư, quy đổi đơn vị, mã vật tư (công ty / NCC / NSX / quốc tế),
 *        gắn nhóm + thương hiệu cho vật tư đang dùng, 2 vật tư mới (quản lý theo lô / theo serial);
 *        hồ sơ NCC/thầu phụ: người liên hệ, tài khoản ngân hàng, hồ sơ pháp lý, vật tư cung ứng, chuyên ngành thầu phụ, trường tùy biến đối tác.
 *   gd (DIRECTOR): xác minh mã quốc tế (mat.code.verify – bốn mắt: người gắn ≠ người xác minh) và hồ sơ pháp lý (sup.vendor.approve).
 *   kho1 (thủ kho trung tâm): phiếu nhập kho trung tâm vật tư có lô / serial (inv.Lot, inv.Serial, inv.StockDocumentLineSerial), tồn tối thiểu kho trung tâm.
 *   admin (thiết lập hệ thống – không vai trò nghiệp vụ nào có core.company.manage / core.customfield.manage): chi nhánh, định nghĩa trường tùy biến.
 * THEO DỰ ÁN:
 *   kd1 (SALES): người liên hệ + tài khoản ngân hàng của chủ đầu tư; trường tùy biến của chủ đầu tư.
 *   kho2 (thủ kho công trường): tồn tối thiểu kho công trường.  kho1: điều chuyển phụ gia (theo lô) + máy đầm (theo serial) kho trung tâm → công trường.
 *   plan.pm (gdda1/gdda2): trường tùy biến của dự án và HĐ chủ đầu tư.  mh2: trường tùy biến của đơn mua hàng đầu tiên.
 *
 * ĐỌC: state.company, users, partners (investors/suppliers/subcontractors), procurement.{categories, materials, centralWarehouseId},
 *       projectPlan, projects[code].{projectId, projectCode, warehouseId, mainContract, purchaseOrders}
 * GHI: state.danhmuc13 = {manufacturers, brands, groups, conversions, codes, lotMaterialId, serialMaterialId, lots, serials, receiptId, branches,
 *        customFields, vendors, done}
 *      state.projects[code].danhmuc13 = {investorContact, investorBank, minLevels, transfer: {outId, outNo, inId, inNo}, customValues}
 *
 * KHÔNG CÓ API GHI (bỏ qua, ghi trong báo cáo): mat.Certificate, core.PartnerEvaluation, core.UserGroup / UserGroupMember,
 *   crm.CapabilityProfile, doc.Folder, doc.DocumentAccess.
 */
const fs = require('fs');
const path = require('path');
const sim = require('../lib.cjs');

const KEY = '13-danhmuc-doitac';
const MAIL = sim.MAIL_TLD;
const STATE_FILE = process.env.SIM_STATE ? path.resolve(process.env.SIM_STATE) : path.join(__dirname, '..', 'state.json');

/** Khóa thư mục riêng cho phần cấp công ty (giữ lâu – không dùng khóa state vốn chỉ chờ ~10 giây). */
async function companyLock(fn) {
  const lock = STATE_FILE + '.p13lock';
  for (let i = 0; ; i++) {
    try { fs.mkdirSync(lock); break; } catch {
      // khóa mồ côi (tiến trình trước chết giữa chừng) quá 15 phút thì bỏ
      try { if (Date.now() - fs.statSync(lock).mtimeMs > 15 * 60e3) { fs.rmdirSync(lock); continue; } } catch { /* đã bị xóa */ }
      if (i > 2400) throw new Error('p13 company lock timeout'); await sim.sleep(500);
    }
  }
  try { return await fn(); } finally { try { fs.rmdirSync(lock); } catch { /* */ } }
}
const C = () => sim.state().danhmuc13 ?? {};
const saveC = patch => sim.updateState(s => { s.danhmuc13 = { ...(s.danhmuc13 ?? {}), ...patch }; });

// ------------------------------------------------------------------------------------------------ dữ liệu danh mục (mô phỏng)
const MANUFACTURERS = [
  { k: 'THEP', name: 'Nhà máy Thép Phương Nam – Bà Rịa (mô phỏng)', country: 'VN', partner: 11, website: 'https://thep-phuongnam.invalid' },
  { k: 'XM', name: 'Nhà máy Xi măng Hà Tiên Mới (mô phỏng)', country: 'VN', partner: 12, website: null },
  { k: 'GACH', name: 'Nhà máy Gạch tuynel Đồng Tâm Việt (mô phỏng)', country: 'VN', partner: 14, website: null },
  { k: 'PG', name: 'Công ty Hóa phụ gia Xây dựng Đông Phương (mô phỏng)', country: 'VN', partner: null, website: null },
  { k: 'MAY', name: 'Bình Minh Machinery Co., Ltd (mô phỏng)', country: 'JP', partner: null, website: null },
  { k: 'CAP', name: 'Nhà máy Dây cáp điện Phú Thành (mô phỏng)', country: 'VN', partner: 16, website: null },
];
const BRANDS = [
  { k: 'PNS', name: 'PNSteel (mô phỏng)', mfr: 'THEP' },
  { k: 'HTM', name: 'Hà Tiên Mới PCB (mô phỏng)', mfr: 'XM' },
  { k: 'DTV', name: 'ĐTV Tuynel (mô phỏng)', mfr: 'GACH' },
  { k: 'DPP', name: 'ĐôngPhương Plast (mô phỏng)', mfr: 'PG' },
  { k: 'BMV', name: 'BM-Vibro (mô phỏng)', mfr: 'MAY' },
  { k: 'PTC', name: 'PTCable (mô phỏng)', mfr: 'CAP' },
];
const GROUPS = [
  { k: 'THEPCB', cat: 'THEP', code: 'HT-THEP-CB', name: 'Thép cốt bê tông' },
  { k: 'BTTP', cat: 'BETONG', code: 'HT-BT-TP', name: 'Bê tông thương phẩm' },
  { k: 'PGBT', cat: 'BETONG', code: 'HT-BT-PG', name: 'Phụ gia bê tông' },
  { k: 'XM', cat: 'XAYTRAT', code: 'HT-XT-XM', name: 'Xi măng' },
  { k: 'CL', cat: 'XAYTRAT', code: 'HT-XT-CL', name: 'Cốt liệu (cát, đá)' },
  { k: 'GX', cat: 'XAYTRAT', code: 'HT-XT-GX', name: 'Gạch xây' },
  { k: 'CAPD', cat: 'DIEN', code: 'HT-DIEN-CAP', name: 'Dây & cáp điện' },
  { k: 'ONG', cat: 'DIEN', code: 'HT-DIEN-ONG', name: 'Ống & phụ kiện' },
  { k: 'MMTB', cat: 'TONGHOP', code: 'HT-TH-MMTB', name: 'Máy & dụng cụ thi công' },
];
/** Vật tư đang dùng → nhóm / thương hiệu / NSX. */
const CLASSIFY = { THEP_NHO: ['THEPCB', 'PNS'], THEP_LON: ['THEPCB', 'PNS'], BT_B25: ['BTTP', null], BT_B30: ['BTTP', null], XIMANG: ['XM', 'HTM'],
  CAT: ['CL', null], DA: ['CL', null], GACH: ['GX', 'DTV'], CAP: ['CAPD', 'PTC'], ONG: ['ONG', null] };
/** Mã quốc tế (định dạng theo hệ phân loại; mã cụ thể là mô phỏng – cần chuyên viên đối chiếu trước khi dùng thật). */
const INTL = [
  ['THEP_NHO', 'MASTERFORMAT', '03 21 00'], ['THEP_LON', 'MASTERFORMAT', '03 21 00'], ['BT_B25', 'MASTERFORMAT', '03 31 00'], ['BT_B30', 'MASTERFORMAT', '03 31 00'],
  ['XIMANG', 'UNSPSC', '30111601'], ['GACH', 'MASTERFORMAT', '04 21 13'], ['CAP', 'MASTERFORMAT', '26 05 19'],
];
const SUPPLIER_CODES = [['THEP_NHO', 11, 'PN-CB400-D10-18'], ['THEP_LON', 11, 'PN-CB500-D20-32'], ['XIMANG', 12, 'HTM-PCB40-50KG'], ['BT_B25', 13, 'SGBT-B25-S12'],
  ['GACH', 14, 'DTV-2L-80180'], ['CAT', 15, 'BD-CV-M2'], ['CAP', 16, 'PT-CUPVC-2x2.5']];
const VENDOR_MATERIALS = { 11: [['THEP_NHO', 7, 5000], ['THEP_LON', 7, 5000]], 12: [['XIMANG', 3, 10]], 13: [['BT_B25', 1, 6], ['BT_B30', 1, 6], ['LOT', 5, 200]],
  14: [['GACH', 5, 10000]], 15: [['CAT', 2, 20], ['DA', 2, 20]], 16: [['CAP', 10, 500], ['ONG', 10, 100], ['SERIAL', 21, 1]] };
const VENDOR_TRADES = { 17: [['ELECTRICAL', 12, 80e9], ['HVAC', 10, 60e9]], 18: [['ROUGH', 15, 120e9], ['STRUCTURE', 15, 150e9]], 19: [['FINISHING', 9, 50e9], ['INTERIOR', 9, 40e9]],
  20: [['FIRE', 8, 30e9]], 21: [['STRUCTURE', 11, 90e9], ['FACADE', 6, 40e9]], 22: [['PLUMBING', 10, 35e9]] };
const BANKS = ['Ngân hàng TMCP Ngoại thương Việt Nam', 'Ngân hàng TMCP Đầu tư và Phát triển Việt Nam', 'Ngân hàng TMCP Công thương Việt Nam', 'Ngân hàng TMCP Á Châu'];
const SURNAMES = ['Nguyễn Văn', 'Trần Thị', 'Lê Minh', 'Phạm Quốc', 'Hoàng Thị', 'Võ Thanh', 'Đặng Văn', 'Bùi Thị', 'Đỗ Hữu', 'Huỳnh Ngọc'];
const GIVEN = ['An', 'Bình', 'Chi', 'Dũng', 'Hà', 'Khánh', 'Lan', 'Minh', 'Nga', 'Phúc', 'Quân', 'Sơn', 'Thảo', 'Vy'];
const person = n => `${SURNAMES[n % SURNAMES.length]} ${GIVEN[(n * 7) % GIVEN.length]}`;
const phone = n => `09${String(10000000 + ((n * 7919) % 89999999)).padStart(8, '0')}`;
const acct = n => `99${String(100000000 + ((n * 104729) % 899999999))}`;
const CUSTOM_FIELDS = [
  { entityType: 'PROJECT', fieldCode: 'SO_GPXD', label: 'Số giấy phép xây dựng', dataType: 'TEXT', maxLength: 100, sortOrder: 1 },
  { entityType: 'PROJECT', fieldCode: 'LOAI_CONG_TRINH', label: 'Loại công trình', dataType: 'LOOKUP', lookupTypeCode: 'PROJECT_TYPE', sortOrder: 2 },
  { entityType: 'PROJECT', fieldCode: 'NGAY_BAN_GIAO_MB', label: 'Ngày nhận bàn giao mặt bằng', dataType: 'DATE', sortOrder: 3 },
  { entityType: 'CONTRACT', fieldCode: 'DA_MUA_BH_CT', label: 'Đã mua bảo hiểm công trình', dataType: 'BOOL', sortOrder: 1 },
  { entityType: 'CONTRACT', fieldCode: 'SO_HS_LUU_TRU', label: 'Số hồ sơ lưu trữ', dataType: 'TEXT', maxLength: 50, sortOrder: 2 },
  { entityType: 'PARTNER', fieldCode: 'HAN_MUC_CONG_NO', label: 'Hạn mức công nợ nội bộ (VND)', dataType: 'NUMBER', sortOrder: 1 },
  { entityType: 'PARTNER', fieldCode: 'XEP_HANG_NOI_BO', label: 'Xếp hạng nội bộ', dataType: 'TEXT', maxLength: 20, sortOrder: 2 },
  { entityType: 'PURCHASE_ORDER', fieldCode: 'DIA_DIEM_GIAO', label: 'Địa điểm giao hàng', dataType: 'TEXT', maxLength: 255, sortOrder: 1 },
];
const PROJECT_TYPE = { P01: 'CIVIL', P02: 'INDUSTRIAL', P03: 'CIVIL', P04: 'CIVIL', P05: 'TRANSPORT', P06: 'CIVIL', P07: 'CIVIL', P08: 'INFRASTRUCTURE', P09: 'CIVIL', P10: 'CIVIL' };
const LOT_NOS = ['PG-2612-A', 'PG-2612-B'];
const SERIAL_NOS = Array.from({ length: 12 }, (_, i) => `BMV-DD15-${String(i + 1).padStart(3, '0')}`);

// ------------------------------------------------------------------------------------------------ cấp công ty
async function companyPart(baseLog) {
  let failed = 0; // phần cấp công ty chỉ đánh dấu xong khi mọi bước ok – lần chạy sau làm lại bước lỗi (các bước đều kiểm tra tồn tại)
  const log = { ok: baseLog.ok, fail: (...a) => { failed++; baseLog.fail(...a); } };
  const st = sim.state();
  const P = st.procurement;
  const M = P.materials;
  const mh2 = sim.as('mh2'), gd = sim.as('gd'), kho1 = sim.as('kho1'), admin = sim.as('admin');
  let catalog = await mh2.get('/api/materials/catalog');
  const uom = code => catalog.uoms.find(u => u.uomCode === code).id;
  const country = code => catalog.countries.find(c => c.countryCode === code)?.id ?? null;

  // 1. nhà sản xuất, thương hiệu, nhóm vật tư
  const manufacturers = await sim.step(log, 'nhà sản xuất (mh2)', async () => {
    const out = { ...(C().manufacturers ?? {}) };
    for (const m of MANUFACTURERS) {
      if (out[m.k]) continue;
      const ex = catalog.manufacturers.find(x => x.manufacturerName === m.name);
      out[m.k] = (ex ?? await mh2.post('/api/materials/manufacturers', { manufacturerName: m.name, countryId: country(m.country), partnerId: m.partner, website: m.website })).id;
    }
    await saveC({ manufacturers: out });
    return out;
  }) ?? C().manufacturers ?? {};
  catalog = await mh2.get('/api/materials/catalog');
  const brands = await sim.step(log, 'thương hiệu (mh2)', async () => {
    const out = { ...(C().brands ?? {}) };
    for (const b of BRANDS) {
      if (out[b.k]) continue;
      const ex = catalog.brands.find(x => x.brandName === b.name);
      out[b.k] = (ex ?? await mh2.post('/api/materials/brands', { brandName: b.name, manufacturerId: manufacturers[b.mfr] ?? null })).id;
    }
    await saveC({ brands: out });
    return out;
  }) ?? C().brands ?? {};
  const groups = await sim.step(log, 'nhóm vật tư (mh2)', async () => {
    const out = { ...(C().groups ?? {}) };
    for (const g of GROUPS) {
      if (out[g.k]) continue;
      const catId = P.categories[g.cat];
      const ex = catalog.groups.find(x => x.groupCode === g.code && x.categoryId === catId);
      out[g.k] = (ex ?? await mh2.post('/api/materials/groups', { categoryId: catId, groupCode: g.code, groupName: `${g.name} (mô phỏng)`, englishName: null })).id;
    }
    await saveC({ groups: out });
    return out;
  }) ?? C().groups ?? {};

  // 2. gắn nhóm / thương hiệu / NSX cho vật tư đang dùng
  await sim.step(log, 'phân loại vật tư đang dùng: nhóm, thương hiệu, NSX (mh2)', async () => {
    let n = 0;
    for (const [k, [gk, bk]] of Object.entries(CLASSIFY)) {
      const m = await mh2.get(`/api/materials/${M[k].id}`);
      const groupId = groups[gk] ?? null, brandId = bk ? brands[bk] ?? null : null;
      const manufacturerId = bk ? manufacturers[BRANDS.find(b => b.k === bk).mfr] ?? null : null;
      if (m.groupId === groupId && m.brandId === brandId) continue;
      await mh2.put(`/api/materials/${m.id}`, { materialCode: m.materialCode, materialName: m.materialName, englishName: m.englishName, categoryId: m.categoryId, groupId,
        specification: m.specification, brandId, manufacturerId, originCountryId: m.originCountryId ?? country('VN'), baseUomId: m.baseUomId,
        standardDescription: m.standardDescription, technicalSpecification: m.technicalSpecification, isStockItem: m.isStockItem, trackLot: m.trackLot,
        trackSerial: m.trackSerial, rowVersion: m.rowVersion });
      n++;
    }
    log.ok(`  cập nhật ${n} vật tư`);
  });

  // 3. vật tư mới quản lý theo lô / theo serial
  const newMaterial = async (stateKey, body) => {
    if (C()[stateKey]) return C()[stateKey];
    const found = (await mh2.get(`/api/materials?search=${encodeURIComponent(body.materialName)}&pageSize=10`)).items.find(x => x.materialName === body.materialName);
    let m = found ?? await mh2.post('/api/materials', body);
    if (m.status !== 'ACTIVE') m = await mh2.post(`/api/materials/${m.id}/status`, { status: 'ACTIVE' });
    await saveC({ [stateKey]: m.id });
    return m.id;
  };
  const lotMaterialId = await sim.step(log, 'vật tư quản lý theo lô: phụ gia siêu dẻo (mh2)', () => newMaterial('lotMaterialId', {
    materialName: 'Phụ gia siêu dẻo gốc PCE cho bê tông (HT mô phỏng)', englishName: 'PCE superplasticizer', categoryId: P.categories.BETONG, groupId: groups.PGBT ?? null,
    specification: 'Can 200 L – hạn dùng 12 tháng (mô phỏng)', brandId: brands.DPP ?? null, manufacturerId: manufacturers.PG ?? null, originCountryId: country('VN'),
    baseUomId: uom('L'), standardDescription: 'Phụ gia giảm nước bậc cao, quản lý theo lô sản xuất (mô phỏng)', technicalSpecification: null,
    isStockItem: true, trackLot: true, trackSerial: false })) ?? C().lotMaterialId;
  const serialMaterialId = await sim.step(log, 'vật tư quản lý theo serial: máy đầm dùi (mh2)', () => newMaterial('serialMaterialId', {
    materialName: 'Máy đầm dùi bê tông 1,5 kW (HT mô phỏng)', englishName: 'Internal concrete vibrator 1.5 kW', categoryId: P.categories.TONGHOP, groupId: groups.MMTB ?? null,
    specification: 'Dây dùi 6 m, đầu dùi D45 (mô phỏng)', brandId: brands.BMV ?? null, manufacturerId: manufacturers.MAY ?? null, originCountryId: country('JP'),
    baseUomId: uom('CAI'), standardDescription: 'Thiết bị cầm tay – theo dõi từng máy theo số serial (mô phỏng)', technicalSpecification: null,
    isStockItem: true, trackLot: false, trackSerial: true })) ?? C().serialMaterialId;
  const matId = k => k === 'LOT' ? lotMaterialId : k === 'SERIAL' ? serialMaterialId : M[k]?.id;

  // 4. quy đổi đơn vị (chung + theo vật tư)
  await sim.step(log, 'quy đổi đơn vị tính (mh2)', async () => {
    const existing = await mh2.get('/api/materials/uom-conversions');
    const want = [
      { materialId: null, from: 'TAN', to: 'KG', factor: 1000 },
      { materialId: null, from: 'M', to: 'MM', factor: 1000 },
      { materialId: null, from: 'KM', to: 'M', factor: 1000 },
      { materialId: M.XIMANG.id, from: 'TAN', to: 'BAO', factor: 20 },       // bao 50 kg (mô phỏng)
      { materialId: M.THEP_NHO.id, from: 'CAY', to: 'KG', factor: 7.215 },   // cây 11,7 m D14 (mô phỏng)
      { materialId: lotMaterialId, from: 'CAI', to: 'L', factor: 200 },       // can 200 L (mô phỏng)
    ];
    const out = [];
    for (const w of want) {
      const f = uom(w.from), t = uom(w.to);
      const ex = existing.find(c => (c.materialId ?? null) === w.materialId && ((c.fromUomId === f && c.toUomId === t) || (c.fromUomId === t && c.toUomId === f)))
        ?? (w.materialId ? (await mh2.get(`/api/materials/uom-conversions?materialId=${w.materialId}`)).find(c => c.materialId === w.materialId && ((c.fromUomId === f && c.toUomId === t) || (c.fromUomId === t && c.toUomId === f))) : null);
      out.push((ex ?? await mh2.post('/api/materials/uom-conversions', { materialId: w.materialId, fromUomId: f, toUomId: t, factor: w.factor })).id);
    }
    await saveC({ conversions: out });
  });

  // 5. mã vật tư: công ty / NCC / NSX / quốc tế (mh2 gắn, gd xác minh mã quốc tế)
  await sim.step(log, 'mã vật tư công ty / NCC / NSX / quốc tế (mh2) + xác minh mã quốc tế (gd)', async () => {
    const sys = code => catalog.classificationSystems.find(s => s.systemCode === code)?.id;
    const want = [];
    for (const [k, s, code] of INTL) want.push({ k, codeType: 'INTERNATIONAL', code, classificationSystemId: sys(s), note: `${s} – mã tham chiếu (mô phỏng)` });
    for (const [k, pid, code] of SUPPLIER_CODES) want.push({ k, codeType: 'SUPPLIER', code, partnerId: pid, note: 'Mã hàng trên báo giá NCC (mô phỏng)' });
    for (const [k, [, bk]] of Object.entries(CLASSIFY)) if (bk) {
      const mk = BRANDS.find(b => b.k === bk).mfr;
      want.push({ k, codeType: 'MANUFACTURER', code: `${bk}-${M[k].code.split('-').pop()}`, manufacturerId: manufacturers[mk], note: 'Mã catalogue nhà sản xuất (mô phỏng)' });
    }
    for (const k of ['THEP_NHO', 'XIMANG', 'BT_B25', 'CAT', 'GACH']) want.push({ k, codeType: 'COMPANY', code: `XDHT-${M[k].code.replace(/^HT\d*/, '')}`, note: 'Mã nội bộ kế toán kho (mô phỏng)' });
    want.push({ k: 'LOT', codeType: 'COMPANY', code: 'XDHT-PG-PCE200', note: 'Mã nội bộ (mô phỏng)' });
    want.push({ k: 'SERIAL', codeType: 'COMPANY', code: 'XDHT-MMTB-DD15', note: 'Mã nội bộ (mô phỏng)' });
    let added = 0, verified = 0;
    for (const w of want) {
      const id = matId(w.k);
      let det = await mh2.get(`/api/materials/${id}`);
      if (!det.codes.some(c => c.codeType === w.codeType && c.code === w.code)) {
        det = await mh2.post(`/api/materials/${id}/codes`, { codeType: w.codeType, code: w.code, partnerId: w.partnerId ?? null, manufacturerId: w.manufacturerId ?? null,
          classificationSystemId: w.classificationSystemId ?? null, note: w.note });
        added++;
      }
      const c = det.codes.find(x => x.codeType === w.codeType && x.code === w.code);
      if (w.codeType === 'INTERNATIONAL' && c && !c.isVerified) { await gd.post(`/api/materials/${id}/codes/${c.id}/verify`); verified++; }
    }
    await saveC({ codes: true });
    log.ok(`  gắn ${added} mã, xác minh ${verified} mã quốc tế`);
  });

  // 6. nhập kho trung tâm vật tư có lô / serial (kho1)
  await sim.step(log, 'nhập kho trung tâm phụ gia (theo lô) + máy đầm (theo serial) (kho1)', async () => {
    if (C().receiptId) return;
    const d = await kho1.post('/api/stock-documents', { docType: 'RECEIPT', warehouseId: P.centralWarehouseId, counterWarehouseId: null, projectId: null, poId: null, wbsItemId: null,
      docDate: sim.today(), reason: 'Nhập kho trung tâm phụ gia theo lô và máy đầm theo serial (mô phỏng)', lines: [
        { materialId: lotMaterialId, quantity: 600, unitCost: 45000, lotId: null, lotNo: LOT_NOS[0], lotExpiryDate: sim.today(365), poLineId: null, boqItemId: null, costCodeId: null, note: 'Lô sản xuất A (mô phỏng)' },
        { materialId: lotMaterialId, quantity: 600, unitCost: 45500, lotId: null, lotNo: LOT_NOS[1], lotExpiryDate: sim.today(395), poLineId: null, boqItemId: null, costCodeId: null, note: 'Lô sản xuất B (mô phỏng)' },
        { materialId: serialMaterialId, quantity: SERIAL_NOS.length, unitCost: 8500000, lotId: null, lotNo: null, lotExpiryDate: null, poLineId: null, boqItemId: null, costCodeId: null,
          note: 'Máy mới, bảo hành 12 tháng (mô phỏng)', serialNos: SERIAL_NOS },
      ] });
    const posted = await kho1.post(`/api/stock-documents/${d.id}/post`);
    const lots = Object.fromEntries(posted.lines.filter(l => l.lotId).map(l => [l.lotNo, l.lotId]));
    await saveC({ receiptId: posted.id, receiptNo: posted.docNo, lots });
    log.ok(`  ${posted.docNo} ${posted.status} – lô ${Object.keys(lots).join(', ')}; ${SERIAL_NOS.length} serial`);
  });

  // 7. tồn tối thiểu kho trung tâm (kho1)
  await sim.step(log, 'tồn tối thiểu kho trung tâm (kho1)', async () => {
    for (const [mid, min, re] of [[M.XIMANG.id, 20, 50], [M.THEP_NHO.id, 5000, 20000], [M.CAT.id, 30, 100], [lotMaterialId, 200, 600], [serialMaterialId, 4, 6]])
      await kho1.put(`/api/warehouses/${P.centralWarehouseId}/min-levels`, { materialId: mid, minQuantity: min, reorderQuantity: re });
  });

  // 8. hồ sơ NCC / thầu phụ: liên hệ, ngân hàng, pháp lý, vật tư cung ứng, chuyên ngành (mh2), xác minh pháp lý (gd)
  const vendors = [...st.partners.suppliers, ...st.partners.subcontractors];
  let n = 0;
  for (const v of vendors) {
    n++;
    await sim.step(log, `NCC/thầu phụ ${v.id}: liên hệ + tài khoản ngân hàng (mh2)`, async () => {
      let p = await mh2.get(`/api/partners/${v.id}`);
      const contacts = [
        { fullName: person(v.id * 3), position: v.id <= 16 ? 'Trưởng phòng kinh doanh' : 'Giám đốc dự án', isPrimary: true },
        { fullName: person(v.id * 3 + 1), position: 'Kế toán công nợ', isPrimary: false },
      ];
      for (const [i, c] of contacts.entries()) if (!p.contacts.some(x => x.fullName === c.fullName))
        p = await mh2.post(`/api/partners/${v.id}/contacts`, { ...c, phone: phone(v.id * 10 + i), email: `lienhe${i + 1}.dt${v.id}@ht-doitac.${MAIL}` });
      const no = acct(v.id);
      if (!p.bankAccounts.some(b => b.accountNo === no))
        await mh2.post(`/api/partners/${v.id}/bank-accounts`, { bankName: BANKS[v.id % BANKS.length], bankBranch: 'Chi nhánh TP. Hồ Chí Minh', accountNo: no, accountName: v.name.replace(/ \(mô phỏng\)$/, '').toUpperCase(), isDefault: true });
    });
    await sim.step(log, `NCC/thầu phụ ${v.id}: hồ sơ pháp lý (mh2) + xác minh (gd)`, async () => {
      let d = await mh2.get(`/api/vendors/${v.id}`);
      const docs = [
        { docType: 'BUSINESS_LICENSE', docNo: `03000000${v.id}-ĐKKD (mô phỏng)`, issueDate: '2015-03-1' + (v.id % 9), expiryDate: null },
        { docType: 'TAX_REGISTRATION', docNo: `MST 03000000${v.id} (mô phỏng)`, issueDate: '2015-03-2' + (v.id % 9), expiryDate: null },
        { docType: 'ISO', docNo: `ISO 9001:2015 – QMS-${v.id}26 (mô phỏng)`, issueDate: '2024-06-01', expiryDate: sim.today(v.id % 4 === 0 ? 20 : 540) },
      ];
      if (v.id > 16) docs.push({ docType: 'INSURANCE', docNo: `BH-TNNN-${v.id}/2026 (mô phỏng)`, issueDate: sim.today(-340), expiryDate: sim.today(v.id % 2 ? 25 : 200) });
      for (const doc of docs) if (!d.legalDocuments.some(x => x.docType === doc.docType)) d = await mh2.post(`/api/vendors/${v.id}/legal-documents`, { ...doc, documentId: null });
      for (const x of d.legalDocuments.filter(x => ['BUSINESS_LICENSE', 'TAX_REGISTRATION'].includes(x.docType) && !x.verifiedAt))
        await gd.post(`/api/vendors/${v.id}/legal-documents/${x.id}/verify`);
    });
    if (VENDOR_MATERIALS[v.id]) await sim.step(log, `NCC ${v.id}: vật tư cung ứng (mh2)`, async () => {
      const d = await mh2.get(`/api/vendors/${v.id}`);
      for (const [k, lead, moq] of VENDOR_MATERIALS[v.id]) {
        const id = matId(k);
        if (!id || d.materials.some(x => x.materialId === id)) continue;
        await mh2.post(`/api/vendors/${v.id}/materials`, { materialId: id, vendorMaterialCode: SUPPLIER_CODES.find(s => s[0] === k && s[1] === v.id)?.[2] ?? null, leadTimeDays: lead, minOrderQty: moq });
      }
    });
    if (VENDOR_TRADES[v.id]) await sim.step(log, `thầu phụ ${v.id}: chuyên ngành (mh2)`, async () => {
      const lookup = await tradeIds();
      for (const [code, years, max] of VENDOR_TRADES[v.id])
        await mh2.post(`/api/vendors/${v.id}/trades`, { tradeId: lookup[code], experienceYears: years, maxContractValue: max });
    });
  }

  // 9. chi nhánh (admin – thiết lập hệ thống)
  await sim.step(log, 'chi nhánh công ty (admin – thiết lập)', async () => {
    const list = await admin.get('/api/admin/branches');
    const out = {};
    for (const b of [{ branchCode: 'HT-CN-HN', branchName: 'Chi nhánh Hà Nội – Hưng Thịnh (mô phỏng)', address: 'Quận Cầu Giấy, Hà Nội (mô phỏng)' },
      { branchCode: 'HT-CN-DN', branchName: 'Chi nhánh Đà Nẵng – Hưng Thịnh (mô phỏng)', address: 'Quận Hải Châu, Đà Nẵng (mô phỏng)' },
      { branchCode: 'HT-CN-CT', branchName: 'Văn phòng đại diện Cần Thơ – Hưng Thịnh (mô phỏng)', address: 'Quận Ninh Kiều, Cần Thơ (mô phỏng)' }]) {
      const ex = list.find(x => x.branchCode === b.branchCode);
      out[b.branchCode] = (ex ?? await admin.post('/api/admin/branches', { ...b, status: 'ACTIVE' })).id;
    }
    await saveC({ branches: out });
  });

  // 10. định nghĩa trường tùy biến (admin – thiết lập; không bắt buộc để không chặn chứng từ của các phase khác)
  await sim.step(log, 'định nghĩa trường tùy biến (admin – thiết lập)', async () => {
    const existing = await admin.get('/api/custom-fields/definitions?includeInactive=true');
    const out = {};
    for (const f of CUSTOM_FIELDS) {
      const ex = existing.find(x => x.entityType === f.entityType && x.fieldCode === f.fieldCode);
      out[`${f.entityType}.${f.fieldCode}`] = (ex ?? await admin.post('/api/custom-fields/definitions', { isRequired: false, lookupTypeCode: null, maxLength: null, ...f })).id;
    }
    await saveC({ customFields: out });
  });

  // 11. trường tùy biến của NCC / thầu phụ (mh2)
  await sim.step(log, 'trường tùy biến NCC/thầu phụ (mh2)', async () => {
    for (const v of vendors)
      await mh2.put(`/api/custom-fields/values/PARTNER/${v.id}`, { values: [
        { fieldCode: 'HAN_MUC_CONG_NO', number: (v.id % 3 + 1) * 5e9 },
        { fieldCode: 'XEP_HANG_NOI_BO', text: ['A', 'B+', 'A-'][v.id % 3] + ' (mô phỏng)' }] });
  });
  if (!failed) await saveC({ done: true });
}

let tradeCache = null;
/** Chuyên ngành thầu phụ = danh mục tra cứu TRADE (GET /api/lookups/TRADE, người mua hàng đọc được). */
async function tradeIds() {
  if (tradeCache) return tradeCache;
  const vals = await sim.as('mh2').get('/api/lookups/TRADE');
  tradeCache = Object.fromEntries(vals.map(v => [v.code, v.id]));
  return tradeCache;
}

// ------------------------------------------------------------------------------------------------ theo dự án
module.exports = {
  key: KEY,
  needs: ['06-vattu-muahang-kho'],
  async run(code, log) {
    const st0 = sim.state();
    if (!st0.danhmuc13?.done) await companyLock(async () => { if (!sim.state().danhmuc13?.done) await companyPart(log); });
    const st = sim.state();
    const plan = st.projectPlan.find(p => p.code === code);
    const prj = st.projects[code];
    if (!prj?.projectId) throw new Error(`${code}: chưa có projectId (phase 03)`);
    const D = () => sim.state().projects[code].danhmuc13 ?? {};
    const saveD = patch => sim.updateState(s => { s.projects[code].danhmuc13 = { ...(s.projects[code].danhmuc13 ?? {}), ...patch }; });
    const c = st.danhmuc13 ?? {};
    const P = st.procurement, M = P.materials;
    const idx = Number(code.slice(1)) - 1;
    const investorId = st.partners.investors[code];
    const kd1 = sim.as('kd1'), kho1 = sim.as('kho1'), kho2 = sim.as('kho2'), pm = sim.as(plan.pm), mh2 = sim.as('mh2');

    // 1. chủ đầu tư: người liên hệ + tài khoản ngân hàng (kd1)
    await sim.step(log, `chủ đầu tư ${investorId}: người liên hệ + tài khoản ngân hàng (kd1)`, async () => {
      let p = await kd1.get(`/api/partners/${investorId}`);
      const contacts = [
        { fullName: person(investorId * 5 + 2), position: 'Phó Giám đốc Ban QLDA', isPrimary: true },
        { fullName: person(investorId * 5 + 3), position: 'Cán bộ kỹ thuật giám sát', isPrimary: false },
        { fullName: person(investorId * 5 + 4), position: 'Kế toán dự án', isPrimary: false },
      ];
      for (const [i, ct] of contacts.entries()) if (!p.contacts.some(x => x.fullName === ct.fullName))
        p = await kd1.post(`/api/partners/${investorId}/contacts`, { ...ct, phone: phone(investorId * 100 + i), email: `cdt${investorId}.lh${i + 1}@ht-chudautu.${MAIL}` });
      const no = acct(1000 + investorId);
      if (!p.bankAccounts.some(b => b.accountNo === no))
        p = await kd1.post(`/api/partners/${investorId}/bank-accounts`, { bankName: BANKS[(investorId + 1) % BANKS.length], bankBranch: 'Chi nhánh tỉnh (mô phỏng)', accountNo: no,
          accountName: p.partnerName.replace(/ \(mô phỏng\)$/, '').toUpperCase(), isDefault: true });
      await kd1.put(`/api/custom-fields/values/PARTNER/${investorId}`, { values: [{ fieldCode: 'XEP_HANG_NOI_BO', text: 'CĐT-A (mô phỏng)' }] });
      await saveD({ investorContacts: p.contacts.length, investorBanks: p.bankAccounts.length });
    });

    // 2. tồn tối thiểu kho công trường (thủ kho công trường)
    await sim.step(log, 'tồn tối thiểu kho công trường (kho2)', async () => {
      const wh = await kho2.get(`/api/warehouses/${prj.warehouseId}`);
      const keeper = sim.keyOfUserId(wh.keeperUserId) ?? 'kho2';
      const k = sim.as(keeper);
      const scale = [1, 2, 3, 4, 6][idx] ?? 2;
      const levels = [[M.XIMANG.id, 10 * scale, 30 * scale], [M.THEP_NHO.id, 2000 * scale, 8000 * scale], [M.CAT.id, 15 * scale, 50 * scale], [M.DA.id, 15 * scale, 50 * scale]];
      if (c.lotMaterialId) levels.push([c.lotMaterialId, 40, 120]);
      if (c.serialMaterialId) levels.push([c.serialMaterialId, 1, 2]);
      for (const [mid, min, re] of levels) await k.put(`/api/warehouses/${prj.warehouseId}/min-levels`, { materialId: mid, minQuantity: min, reorderQuantity: re });
      await saveD({ minLevels: levels.length, keeper });
    });

    // 3. điều chuyển phụ gia (theo lô) + máy đầm (theo serial) kho trung tâm → công trường (kho1)
    await sim.step(log, 'điều chuyển phụ gia theo lô + máy đầm theo serial sang kho công trường (kho1)', async () => {
      if (D().transfer) return;
      const lotNo = LOT_NOS[idx % 2];
      const lotId = c.lots?.[lotNo];
      if (!lotId || !c.serialMaterialId) throw new Error('chưa có phiếu nhập lô/serial cấp công ty');
      const serials = SERIAL_NOS.slice(idx * 2, idx * 2 + 2);
      const d = await kho1.post('/api/stock-documents', { docType: 'TRANSFER_OUT', warehouseId: P.centralWarehouseId, counterWarehouseId: prj.warehouseId, projectId: prj.projectId,
        poId: null, wbsItemId: null, docDate: sim.today(), reason: `Cấp phụ gia và máy đầm cho ${prj.projectCode} (mô phỏng)`, lines: [
          { materialId: c.lotMaterialId, quantity: 80, unitCost: null, lotId, lotNo: null, lotExpiryDate: null, poLineId: null, boqItemId: null, costCodeId: null, note: `Lô ${lotNo} (mô phỏng)` },
          { materialId: c.serialMaterialId, quantity: serials.length, unitCost: null, lotId: null, lotNo: null, lotExpiryDate: null, poLineId: null, boqItemId: null, costCodeId: null,
            note: 'Máy đầm cấp cho công trường (mô phỏng)', serialNos: serials },
        ] });
      const posted = await kho1.post(`/api/stock-documents/${d.id}/post`);
      const inDoc = posted.transferPairId ? await kho1.get(`/api/stock-documents/${posted.transferPairId}`).catch(() => null) : null;
      await saveD({ transfer: { outId: posted.id, outNo: posted.docNo, inId: inDoc?.id ?? posted.transferPairId ?? null, inNo: inDoc?.docNo ?? null, inStatus: inDoc?.status ?? null, lotNo, serials } });
      log.ok(`  ${posted.docNo} → ${inDoc?.docNo ?? '?'} (${inDoc?.status ?? '?'}) lô ${lotNo}, serial ${serials.join(', ')}`);
    });

    // 4. trường tùy biến: dự án, HĐ chủ đầu tư (GĐ dự án), đơn mua hàng (mh2)
    await sim.step(log, `trường tùy biến dự án + HĐ chủ đầu tư (${plan.pm})`, async () => {
      const def = c.customFields?.['PROJECT.LOAI_CONG_TRINH'];
      const opts = def ? await pm.get(`/api/custom-fields/definitions/${def}/options`) : [];
      const typeId = opts.find(o => o.valueCode === PROJECT_TYPE[code])?.id ?? null;
      await pm.put(`/api/custom-fields/values/PROJECT/${prj.projectId}`, { values: [
        { fieldCode: 'SO_GPXD', text: `GPXD-${String(idx + 11).padStart(3, '0')}/2026 (mô phỏng)` },
        ...(typeId ? [{ fieldCode: 'LOAI_CONG_TRINH', lookupValueId: typeId }] : []),
        { fieldCode: 'NGAY_BAN_GIAO_MB', date: sim.today(-60 - idx * 7) }] });
      if (prj.mainContract?.id)
        await pm.put(`/api/custom-fields/values/CONTRACT/${prj.mainContract.id}`, { values: [
          { fieldCode: 'DA_MUA_BH_CT', bool: true }, { fieldCode: 'SO_HS_LUU_TRU', text: `LT-HĐ-${prj.projectCode} (mô phỏng)` }] });
    });
    await sim.step(log, 'trường tùy biến đơn mua hàng (mh2)', async () => {
      const po = prj.purchaseOrders?.[0];
      if (!po) return;
      await mh2.put(`/api/custom-fields/values/PURCHASE_ORDER/${po.id}`, { values: [{ fieldCode: 'DIA_DIEM_GIAO', text: `Kho công trường ${prj.projectCode} – giao giờ hành chính (mô phỏng)` }] });
      await saveD({ customValues: true });
    });
  },
};
