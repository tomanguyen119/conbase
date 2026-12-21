/*
 * Dữ liệu và hàm dùng chung cho phase 02-dutoan-duthau và 04-dutoan-thicong (agent "dutoan").
 * DỮ LIỆU MÔ PHỎNG: danh mục công tác, ĐVT, đơn giá trực tiếp là giả lập hợp lý để kiểm thử – KHÔNG phải định mức / đơn giá công bố.
 * Mã hiệu dùng mã nội bộ "HT.<nhóm>.<số>" (không dùng mã hiệu định mức nhà nước để không ngụ ý có định mức).
 * Mỗi công tác gắn "gói" dự kiến: thầu phụ (SUBCONTRACT) hoặc nhóm vật tư tự mua (MATERIAL) hoặc null (tự thực hiện bằng nhân công/máy công ty).
 */
const sim = require('../lib.cjs');

// gói thầu phụ / nhóm vật tư (code → tên, kind)
const PACKAGES = {
  NM: ['Nền móng – cọc', 'SUBCONTRACT'], KCT: ['Kết cấu thép', 'SUBCONTRACT'], MEP: ['Cơ điện (điện, điều hòa thông gió)', 'SUBCONTRACT'],
  CTN: ['Cấp thoát nước', 'SUBCONTRACT'], PCCC: ['Phòng cháy chữa cháy', 'SUBCONTRACT'], HT: ['Hoàn thiện', 'SUBCONTRACT'],
  NK: ['Nhôm kính – cửa – mặt dựng', 'SUBCONTRACT'], HTKT: ['Hạ tầng kỹ thuật ngoài nhà – giao thông', 'SUBCONTRACT'],
  DUL: ['Dầm cầu bê tông dự ứng lực', 'SUBCONTRACT'], CN: ['Thiết bị công nghệ xử lý nước', 'SUBCONTRACT'],
  THEP: ['Thép xây dựng', 'MATERIAL'], BTTP: ['Bê tông thương phẩm', 'MATERIAL'], XMCD: ['Xi măng – cát – đá', 'MATERIAL'],
  GACH: ['Gạch xây', 'MATERIAL'], TBD: ['Thiết bị điện', 'MATERIAL'],
};

// nhóm công tác: key → [tên hạng mục, [[mô tả, ĐVT, đơn giá trực tiếp, gói, thiết bị cung cấp?]]]
const GROUPS = {
  MONG: ['Phần cọc và móng', [
    ['Khoan cọc nhồi D800, bê tông cọc M300', 'M', 3_900_000, 'NM'], ['Đào đất hố móng bằng máy, đất cấp II', 'M3', 95_000, 'NM'],
    ['Bê tông móng, giằng móng M350 (bê tông thương phẩm)', 'M3', 1_850_000, 'BTTP'], ['Cốt thép móng CB400-V', 'TAN', 21_500_000, 'THEP'],
    ['Ván khuôn móng, giằng móng', 'M2', 210_000, null], ['Bê tông lót móng M150 đá 4x6', 'M3', 1_350_000, 'BTTP'],
    ['Ép cọc BTCT 300x300', 'M', 420_000, 'NM'], ['Đắp đất hoàn trả hố móng K95', 'M3', 120_000, 'NM'],
    ['Chống thấm đáy và thành móng', 'M2', 260_000, 'HT']]],
  THAN: ['Kết cấu thân bê tông cốt thép', [
    ['Bê tông dầm sàn M350', 'M3', 1_900_000, 'BTTP'], ['Cốt thép dầm sàn CB400-V', 'TAN', 21_600_000, 'THEP'], ['Ván khuôn dầm sàn', 'M2', 230_000, null],
    ['Bê tông cột M350', 'M3', 1_950_000, 'BTTP'], ['Cốt thép cột CB400-V', 'TAN', 21_800_000, 'THEP'], ['Ván khuôn cột', 'M2', 240_000, null],
    ['Bê tông vách, lõi thang M400', 'M3', 2_050_000, 'BTTP'], ['Cốt thép vách lõi CB400-V', 'TAN', 21_900_000, 'THEP'], ['Ván khuôn vách lõi', 'M2', 250_000, null],
    ['Bê tông cầu thang M300', 'M3', 1_950_000, 'BTTP']]],
  MAI: ['Kết cấu thép – mái', [
    ['Gia công lắp dựng kết cấu thép mái', 'TAN', 38_000_000, 'KCT'], ['Lợp mái tôn cách nhiệt', 'M2', 420_000, 'KCT'],
    ['Sơn chống cháy kết cấu thép', 'M2', 310_000, 'KCT'], ['Xà gồ thép mạ kẽm', 'TAN', 32_000_000, 'KCT']]],
  XAY: ['Xây – trát – láng', [
    ['Xây tường gạch không nung dày 200, vữa M75', 'M3', 1_650_000, 'GACH'], ['Xây tường gạch không nung dày 100, vữa M75', 'M2', 260_000, 'GACH'],
    ['Trát tường trong vữa M75 dày 15', 'M2', 95_000, 'XMCD'], ['Trát tường ngoài vữa M75 dày 20', 'M2', 120_000, 'XMCD'], ['Láng nền vữa M100 dày 30', 'M2', 85_000, 'XMCD']]],
  HOANTHIEN: ['Kiến trúc – hoàn thiện', [
    ['Lát nền gạch granite 600x600', 'M2', 520_000, 'HT'], ['Sơn nước trong nhà 1 lót 2 phủ', 'M2', 75_000, 'HT'], ['Trần thạch cao khung chìm', 'M2', 290_000, 'HT'],
    ['Cửa đi nhôm kính hệ cao cấp', 'M2', 2_600_000, 'NK'], ['Ốp tường gạch ceramic khu vệ sinh', 'M2', 430_000, 'HT'], ['Sơn nước ngoài nhà 1 lót 2 phủ', 'M2', 95_000, 'HT'],
    ['Cửa sổ nhôm kính hộp', 'M2', 2_300_000, 'NK'], ['Vách kính mặt dựng unitized', 'M2', 4_200_000, 'NK'], ['Lan can inox kính cường lực', 'M', 1_850_000, 'HT']]],
  DIEN: ['Hệ thống điện', [
    ['Lắp đặt điện chiếu sáng, ổ cắm (theo m2 sàn)', 'M2', 180_000, 'MEP'], ['Cáp điện CXV/DSTA các loại', 'M', 420_000, 'TBD'],
    ['Tủ điện tổng MSB (cung cấp, lắp đặt)', 'TB', 650_000_000, 'TBD', 'TUDIEN'], ['Đèn LED âm trần (cung cấp, lắp đặt)', 'BO', 650_000, 'TBD', 'DENLED'],
    ['Máng cáp sơn tĩnh điện', 'M', 380_000, 'MEP'], ['Máy phát điện dự phòng 1000kVA (cung cấp, lắp đặt)', 'TB', 3_200_000_000, 'TBD', 'MAYPHAT']]],
  HVAC: ['Điều hòa không khí – thông gió', [
    ['Dàn nóng điều hòa VRV (cung cấp, lắp đặt)', 'BO', 380_000_000, 'MEP', 'DANNONG'], ['Ống gió tôn mạ kẽm bảo ôn', 'M2', 650_000, 'MEP'],
    ['Dàn lạnh âm trần nối ống gió', 'BO', 28_000_000, 'MEP'], ['Ống đồng bảo ôn các loại', 'M', 450_000, 'MEP'], ['Quạt hút thông gió', 'CAI', 12_000_000, 'MEP']]],
  CTN: ['Cấp thoát nước trong nhà', [
    ['Ống cấp nước PPR các loại', 'M', 180_000, 'CTN'], ['Ống thoát nước uPVC các loại', 'M', 220_000, 'CTN'],
    ['Thiết bị vệ sinh (cung cấp, lắp đặt)', 'BO', 9_500_000, 'CTN', 'TBVS'], ['Bơm cấp nước sinh hoạt (cung cấp, lắp đặt)', 'BO', 85_000_000, 'CTN', 'BOMNUOC'],
    ['Bể tự hoại bê tông cốt thép', 'M3', 2_800_000, 'CTN']]],
  PCCC: ['Phòng cháy chữa cháy', [
    ['Hệ thống sprinkler (theo m2 sàn)', 'M2', 210_000, 'PCCC'], ['Ống thép tráng kẽm chữa cháy', 'M', 520_000, 'PCCC'],
    ['Hệ thống báo cháy địa chỉ (theo m2 sàn)', 'M2', 95_000, 'PCCC'], ['Tủ chữa cháy vách tường', 'BO', 6_500_000, 'PCCC'],
    ['Bơm chữa cháy diesel (cung cấp, lắp đặt)', 'BO', 650_000_000, 'PCCC', 'BOMCC']]],
  NGOAINHA: ['Hạ tầng ngoài nhà', [
    ['Đường bê tông nhựa nội bộ', 'M2', 650_000, 'HTKT'], ['Cống thoát nước mưa BTCT D600', 'M', 2_100_000, 'HTKT'], ['Cát san nền', 'M3', 260_000, 'XMCD'],
    ['Bó vỉa bê tông', 'M', 280_000, 'HTKT'], ['Hố ga bê tông cốt thép', 'CAI', 8_500_000, 'HTKT'], ['Trồng cỏ, cây xanh', 'M2', 180_000, 'HTKT'],
    ['Đá dăm cấp phối nền đường', 'M3', 520_000, 'XMCD']]],
  // cầu
  CAU_COC: ['Cọc khoan nhồi mố, trụ cầu', [
    ['Khoan cọc nhồi D1500 trên cạn', 'M', 9_800_000, 'NM'], ['Khoan cọc nhồi D1500 dưới nước', 'M', 12_500_000, 'NM'],
    ['Cốt thép cọc khoan nhồi CB400-V', 'TAN', 21_500_000, 'THEP'], ['Ống vách thép tạm', 'TAN', 26_000_000, 'NM'], ['Siêu âm kiểm tra cọc', 'CAI', 18_000_000, 'NM']]],
  CAU_MOTRU: ['Mố, trụ cầu bê tông cốt thép', [
    ['Bê tông bệ trụ M300', 'M3', 1_950_000, 'BTTP'], ['Bê tông thân trụ, xà mũ M400', 'M3', 2_200_000, 'BTTP'], ['Cốt thép mố trụ CB400-V', 'TAN', 21_700_000, 'THEP'],
    ['Ván khuôn thép mố trụ', 'M2', 380_000, null], ['Vòng vây cọc ván thép', 'TAN', 24_000_000, 'NM']]],
  CAU_DAM: ['Kết cấu nhịp – dầm Super T dự ứng lực', [
    ['Sản xuất dầm Super T L=40m', 'CAI', 980_000_000, 'DUL'], ['Lao lắp dầm Super T', 'CAI', 185_000_000, 'DUL'],
    ['Bê tông bản mặt cầu M350', 'M3', 2_050_000, 'BTTP'], ['Cốt thép bản mặt cầu CB400-V', 'TAN', 21_800_000, 'THEP'], ['Cáp dự ứng lực 12,7mm', 'TAN', 48_000_000, 'DUL']]],
  CAU_MAT: ['Mặt cầu – lan can – thiết bị cầu', [
    ['Bê tông nhựa mặt cầu dày 7cm', 'M2', 420_000, 'HTKT'], ['Lan can thép mạ kẽm', 'M', 3_200_000, 'KCT'], ['Gối cầu cao su bản thép', 'CAI', 28_000_000, 'KCT'],
    ['Khe co giãn răng lược', 'M', 18_500_000, 'KCT'], ['Chiếu sáng cầu (cung cấp, lắp đặt)', 'BO', 42_000_000, 'TBD', 'DENCAU']]],
  CAU_DUONG: ['Đường dẫn đầu cầu', [
    ['Đắp nền đường K95', 'M3', 145_000, 'HTKT'], ['Móng cấp phối đá dăm loại I', 'M3', 560_000, 'XMCD'], ['Bê tông nhựa chặt 12,5', 'M2', 330_000, 'HTKT'],
    ['Tường chắn bê tông cốt thép', 'M3', 2_300_000, 'BTTP'], ['Rọ đá bảo vệ mái taluy', 'M3', 850_000, 'HTKT']]],
  // nhà máy xử lý nước thải
  XL_BE: ['Bể xử lý bê tông cốt thép', [
    ['Bê tông thành, đáy bể M350 chống thấm B8', 'M3', 2_150_000, 'BTTP'], ['Cốt thép bể CB400-V', 'TAN', 21_700_000, 'THEP'], ['Ván khuôn thành bể', 'M2', 260_000, null],
    ['Chống thấm, chống ăn mòn bể', 'M2', 480_000, 'HT'], ['Băng cản nước PVC', 'M', 210_000, 'HT']]],
  XL_CN: ['Thiết bị công nghệ xử lý', [
    ['Máy thổi khí (cung cấp, lắp đặt)', 'BO', 1_250_000_000, 'CN', 'MAYTHOI'], ['Bơm chìm nước thải (cung cấp, lắp đặt)', 'BO', 320_000_000, 'CN', 'BOMCHIM'],
    ['Song chắn rác tự động', 'BO', 850_000_000, 'CN'], ['Đĩa phân phối khí', 'CAI', 1_800_000, 'CN'], ['Máy ép bùn băng tải', 'BO', 2_600_000_000, 'CN']]],
  XL_ONG: ['Đường ống công nghệ', [
    ['Ống HDPE D400 công nghệ', 'M', 1_450_000, 'CTN'], ['Ống thép không gỉ D200', 'M', 3_800_000, 'CTN'], ['Van, phụ kiện đường ống', 'BO', 45_000_000, 'CTN']]],
  XL_DIEN: ['Điện – tự động hóa SCADA', [
    ['Tủ điện điều khiển MCC (cung cấp, lắp đặt)', 'TB', 980_000_000, 'TBD', 'TUMCC'], ['Cáp điện lực, cáp điều khiển', 'M', 380_000, 'TBD'],
    ['Hệ thống SCADA, thiết bị đo', 'HT', 4_500_000_000, 'MEP']]],
  // hạ tầng khu đô thị
  HT_SAN: ['San nền', [['Đào đất không thích hợp', 'M3', 75_000, 'HTKT'], ['Cát san nền K90', 'M3', 255_000, 'XMCD'], ['Đắp đất nền K95', 'M3', 135_000, 'HTKT']]],
  HT_GT: ['Giao thông nội khu', [
    ['Móng cấp phối đá dăm loại I', 'M3', 560_000, 'XMCD'], ['Móng cấp phối đá dăm loại II', 'M3', 480_000, 'XMCD'], ['Bê tông nhựa chặt 12,5 dày 7cm', 'M2', 330_000, 'HTKT'],
    ['Bó vỉa bê tông đúc sẵn', 'M', 290_000, 'HTKT'], ['Lát hè gạch terrazzo', 'M2', 260_000, 'HTKT']]],
  HT_TN: ['Thoát nước mưa – nước thải', [
    ['Cống tròn BTCT D1000', 'M', 3_600_000, 'HTKT'], ['Cống hộp BTCT 2x2m', 'M', 18_000_000, 'HTKT'], ['Ống HDPE thoát nước thải D300', 'M', 950_000, 'CTN'],
    ['Hố ga thu nước BTCT', 'CAI', 12_500_000, 'HTKT']]],
  HT_CN: ['Cấp nước – cấp điện – chiếu sáng', [
    ['Ống cấp nước HDPE D160', 'M', 620_000, 'CTN'], ['Cáp ngầm trung thế 24kV', 'M', 1_850_000, 'TBD'], ['Trạm biến áp 1000kVA (cung cấp, lắp đặt)', 'TB', 1_900_000_000, 'TBD', 'TBA'],
    ['Cột đèn chiếu sáng thép mạ kẽm (cung cấp, lắp đặt)', 'CAI', 16_500_000, 'TBD', 'COTDEN']]],
  HT_CX: ['Cây xanh – công viên', [['Trồng cây bóng mát', 'CAY', 3_800_000, 'HTKT'], ['Trồng cỏ lá gừng', 'M2', 95_000, 'HTKT'], ['Đường dạo lát đá', 'M2', 780_000, 'HTKT']]],
};

// loại công trình → nhóm + tỷ trọng giá trị
const TYPES = {
  BUILDING: [['MONG', .14], ['THAN', .30], ['MAI', .04], ['XAY', .07], ['HOANTHIEN', .15], ['DIEN', .09], ['HVAC', .07], ['CTN', .04], ['PCCC', .04], ['NGOAINHA', .03]],
  FACTORY: [['MONG', .15], ['THAN', .18], ['MAI', .22], ['XAY', .07], ['HOANTHIEN', .08], ['DIEN', .12], ['HVAC', .04], ['CTN', .04], ['PCCC', .05], ['NGOAINHA', .02]],
  BRIDGE: [['CAU_COC', .24], ['CAU_MOTRU', .22], ['CAU_DAM', .34], ['CAU_MAT', .08], ['CAU_DUONG', .09]],
  WWTP: [['MONG', .08], ['XL_BE', .30], ['XL_CN', .30], ['XL_ONG', .10], ['XL_DIEN', .10], ['XAY', .03], ['HOANTHIEN', .03], ['NGOAINHA', .03]],
  INFRA: [['HT_SAN', .18], ['HT_GT', .30], ['HT_TN', .22], ['HT_CN', .18], ['HT_CX', .09]],
};
const typeOf = name => /cầu/i.test(name) ? 'BRIDGE' : /nước thải|xử lý/i.test(name) ? 'WWTP' : /hạ tầng|đô thị/i.test(name) ? 'INFRA' : /xưởng/i.test(name) ? 'FACTORY' : 'BUILDING';
const ZONE = { BUILDING: ['Khối A', 'Khối B', 'Khối C', 'Khối D', 'Khối E', 'Khối F', 'Khối G', 'Khối H'], FACTORY: ['Xưởng 1', 'Xưởng 2', 'Xưởng 3', 'Xưởng 4'],
  BRIDGE: ['Nhánh trái', 'Nhánh phải', 'Cầu chính', 'Cầu dẫn'], WWTP: ['Module 1', 'Module 2', 'Module 3', 'Module 4', 'Module 5'], INFRA: ['Phân khu 1', 'Phân khu 2', 'Phân khu 3', 'Phân khu 4', 'Phân khu 5', 'Phân khu 6', 'Phân khu 7'] };
const DISCRETE = new Set(['TB', 'BO', 'CAI', 'CAY', 'HT']);

/** Thông tin dự án: từ projectPlan (P01..P10) hoặc fixture DEV (state.projects[code].dev). */
function planOf(code) {
  const st = sim.state();
  const p = st.projectPlan.find(x => x.code === code);
  if (p) return p;
  const d = st.projects[code]?.dev;
  if (!d) throw new Error(`không có kế hoạch cho ${code}`);
  return { code, ...d };
}

function rng(seedText) {
  let h = 2166136261;
  for (const ch of seedText) { h ^= ch.charCodeAt(0); h = Math.imul(h, 16777619); }
  return () => { h ^= h << 13; h ^= h >>> 17; h ^= h << 5; return ((h >>> 0) % 100000) / 100000; };
}

/**
 * Sinh cấu trúc BOQ (mô phỏng) cho một dự án: số dòng công tác ≈ 30 × √(giá trị / 20 tỷ) (20 tỷ ≈ 30 dòng, 2.000 tỷ ≈ 300 dòng).
 * Trả về { type, zones, rows: [{key, parentKey, itemNo, itemType, description, uom, qty, price, pkg, equip, group, zone, workCode}] } với tổng ≈ direct × 0,97
 * (phần còn lại để dòng "hạng mục chung" khớp tổng).
 */
function buildBoq(code, name, direct) {
  const type = typeOf(name);
  const groups = TYPES[type];
  const totalItems = groups.reduce((s, [g]) => s + GROUPS[g][1].length, 0);
  const target = Math.round(30 * Math.sqrt(direct / 20e9 * 1.2651));
  const zones = Math.max(1, Math.min(ZONE[type].length, Math.ceil(target / totalItems)));
  const f = Math.min(1, target / (zones * totalItems));
  const r = rng(code + name);
  const rows = [];
  let sort = 0;
  groups.forEach(([g, w], gi) => {
    const [gname, items] = GROUPS[g];
    const take = items.slice(0, Math.max(2, Math.round(items.length * f)));
    const gNo = String(gi + 1);
    rows.push({ key: `g${gi}`, parentKey: null, itemNo: gNo, itemType: 'SECTION', description: gname, sort: ++sort, group: g });
    for (let z = 0; z < zones; z++) {
      const zNo = zones > 1 ? `${gNo}.${z + 1}` : gNo;
      const parentKey = zones > 1 ? `g${gi}z${z}` : `g${gi}`;
      if (zones > 1) rows.push({ key: parentKey, parentKey: `g${gi}`, itemNo: zNo, itemType: 'SECTION', description: `${gname} – ${ZONE[type][z]}`, sort: ++sort, group: g, zone: z });
      const zoneAmount = direct * 0.97 * w / zones;
      const ws = take.map(() => 0.7 + r() * 0.6);
      const wsum = ws.reduce((a, b) => a + b, 0);
      take.forEach(([desc, uom, price, pkg, equip], ii) => {
        const p = Math.round(price * (0.95 + r() * 0.1) / 1000) * 1000;
        const amt = zoneAmount * ws[ii] / wsum;
        let qty = amt / p;
        qty = DISCRETE.has(uom) ? Math.max(1, Math.round(qty)) : Math.max(0.5, Math.round(qty * 100) / 100);
        rows.push({ key: `${parentKey}i${ii}`, parentKey, itemNo: `${zNo}.${ii + 1}`, itemType: 'WORK', description: `${desc}${zones > 1 ? ` – ${ZONE[type][z]}` : ''}`,
          uom, qty, price: p, pkg, equip: equip ?? null, group: g, zone: z, workCode: `HT.${g}.${String(ii + 1).padStart(2, '0')}`, sort: ++sort });
      });
    }
  });
  return { type, zones, rows };
}

const uomCache = {};
async function uoms(client) {
  if (!uomCache.list) uomCache.list = (await client.get('/api/materials/catalog')).uoms;
  return uomCache.list;
}
async function uomId(client, code) {
  const u = (await uoms(client)).find(x => x.uomCode.toUpperCase() === code);
  if (!u) throw new Error(`thiếu ĐVT ${code} trong danh mục`);
  return u.id;
}

/** Dòng nhập theo lô (BoqSheetRowInput). */
const rowInput = (r, uomIdOf, extra = {}) => ({ id: null, key: r.key, parentItemId: null, parentKey: r.parentKey, itemNo: r.itemNo, itemType: r.itemType,
  description: r.description, specification: r.itemType === 'WORK' ? '(mô phỏng)' : null, uomId: r.itemType === 'WORK' ? uomIdOf[r.uom] : null,
  quantity: r.itemType === 'WORK' ? r.qty : 0, unitPrice: r.itemType === 'WORK' ? r.price : 0, materialId: null, costCodeId: null, sortOrder: r.sort,
  wbsItemId: null, workCode: r.workCode ?? null, note: r.itemType === 'WORK' ? 'Đơn giá trực tiếp mô phỏng' : null, ...extra });

/** Sheet row → BoqSheetRowInput để sửa (giữ nguyên các trường, ghi đè `patch`). */
const editRow = (row, patch = {}) => ({ id: row.id, key: null, parentItemId: row.parentItemId, parentKey: null, itemNo: row.itemNo, itemType: row.itemType,
  description: row.description, specification: row.specification, uomId: row.uomId, quantity: row.quantity, unitPrice: row.unitPrice, materialId: row.materialId,
  costCodeId: row.costCodeId, sortOrder: row.sortOrder, wbsItemId: row.wbsItemId, workCode: row.workCode, note: row.note, ...patch });

/** Lưu theo lô, chia nhỏ (mỗi lô ≤ size dòng), tự lấy contentRevision mới. Trả kết quả lô cuối + map key → id. */
async function saveBatches(client, boqId, upserts, size = 150) {
  const keys = {};
  let last = null;
  for (let i = 0; i < upserts.length; i += size) {
    const sh = await client.get(`/api/boqs/${boqId}/sheet?limit=1`);
    // dòng cha mới ở lô trước đã có id → đổi parentKey thành parentItemId
    const chunk = upserts.slice(i, i + size).map(u => (u.parentKey && keys[u.parentKey] ? { ...u, parentKey: null, parentItemId: keys[u.parentKey] } : u));
    last = await client.post(`/api/boqs/${boqId}/items/batch`, { baseRevision: sh.contentRevision, deletes: [], upserts: chunk });
    Object.assign(keys, last.keys ?? {});
  }
  return { last, keys };
}

/** Thư viện giá dùng chung của công ty mô phỏng: tài nguyên thiết bị + bộ giá báo giá NCC (mô phỏng), tạo một lần, ghi state.estLib. */
const EQUIP = {
  TUDIEN: ['Tủ điện tổng MSB 2500A', 'tủ', 640_000_000], DENLED: ['Đèn LED âm trần 18W', 'bộ', 640_000], MAYPHAT: ['Máy phát điện diesel 1000kVA', 'máy', 3_150_000_000],
  DANNONG: ['Dàn nóng VRV 20HP', 'bộ', 375_000_000], TBVS: ['Bộ thiết bị vệ sinh tiêu chuẩn', 'bộ', 9_300_000], BOMNUOC: ['Cụm bơm cấp nước sinh hoạt', 'bộ', 83_000_000],
  BOMCC: ['Cụm bơm chữa cháy diesel', 'bộ', 640_000_000], DENCAU: ['Cột đèn chiếu sáng cầu', 'bộ', 41_000_000], MAYTHOI: ['Máy thổi khí roots 75kW', 'bộ', 1_230_000_000],
  BOMCHIM: ['Bơm chìm nước thải 30kW', 'bộ', 315_000_000], TUMCC: ['Tủ điện MCC điều khiển', 'tủ', 960_000_000], TBA: ['Trạm biến áp kiosk 1000kVA', 'trạm', 1_870_000_000],
  COTDEN: ['Cột đèn thép mạ kẽm 10m kèm đèn LED', 'cột', 16_200_000],
};
// thư viện dùng chung của công ty: 10 dự án chạy song song trong cùng tiến trình → chỉ một lượt tạo (các dự án khác chờ kết quả)
let libraryOnce = null;
function ensureLibrary(log) {
  libraryOnce ??= ensureLibraryCore(log).catch(e => { libraryOnce = null; throw e; });
  return libraryOnce;
}

async function ensureLibraryCore(log) {
  let st = sim.state();
  if (st.estLib?.priceSetId && st.estLib?.published) return st.estLib;
  const qs1 = sim.as('qs1');
  const lib = st.estLib ?? { resources: {} };
  for (const [k, [name, uom]] of Object.entries(EQUIP)) {
    if (lib.resources[k]) continue;
    const codeR = `XDHT-TB-${k}`;
    const found = (await qs1.get(`/api/est-library/resources?search=${encodeURIComponent(codeR)}`)).items.find(x => x.resourceCode === codeR);
    const r = found ?? await qs1.post('/api/est-library/resources', { resourceCode: codeR, resourceName: `${name} (mô phỏng)`, resourceType: 'MATERIAL', uomText: uom });
    lib.resources[k] = r.id;
  }
  if (!lib.priceSetId) {
    const setCode = 'XDHT-BG-TB-2026Q4';
    const found = (await qs1.get(`/api/est-library/price-sets?search=${setCode}`)).items.find(x => x.setCode === setCode);
    const ps = found ?? await qs1.post('/api/est-library/price-sets', { setCode, setName: 'Báo giá thiết bị cơ điện – công nghệ Q4/2026 (mô phỏng)', sourceType: 'SUPPLIER_QUOTE',
      currencyCode: 'VND', periodFrom: '2026-10-01', periodTo: '2027-03-31', description: 'Giá cung cấp & lắp đặt theo báo giá NCC – dữ liệu mô phỏng để kiểm thử' });
    lib.priceSetId = ps.id;
    if (ps.status !== 'PUBLISHED') {
      await qs1.post(`/api/est-library/price-sets/${ps.id}/prices/batch`, { upserts: Object.entries(EQUIP).map(([k, [, , price]]) => ({ resourceId: lib.resources[k], unitPrice: price })), deletes: [] });
      const now = await qs1.get(`/api/est-library/price-sets/${ps.id}`);
      await qs1.post(`/api/est-library/price-sets/${ps.id}/publish`, { rowVersion: now.rowVersion, legalOverrideReason: null });
    }
  }
  lib.published = true;
  await sim.updateState(s => { s.estLib = lib; });
  log?.ok(`thư viện giá: ${Object.keys(lib.resources).length} tài nguyên thiết bị, bộ giá #${lib.priceSetId} (đã phát hành)`);
  return lib;
}

const fmt = n => Math.round(n).toLocaleString('vi-VN');
const instOf = x => (typeof x === 'object' && x !== null ? x.reviewInstanceId ?? x.workflowInstanceId ?? x.instanceId ?? x.id : x);

/**
 * Q5 (Đợt 2): a new estimate needs a cost summary template declared by the company. The simulation uses one template of its own (rates given per
 * calculation – simulated figures, not legal rates), found by code or created and activated once.
 */
const SIM_CALC_TEMPLATE = 'SIM-THKP-01';
// projects run concurrently in one process: share one lookup/creation, so only the first creates the template
let calcTemplatePromise = null;
function calcTemplateId(client) {
  calcTemplatePromise ??= calcTemplateIdOnce(client).catch(e => { calcTemplatePromise = null; throw e; });
  return calcTemplatePromise;
}
async function findCalcTemplate(client) {
  return (await client.get(`/api/est-calc-templates?search=${SIM_CALC_TEMPLATE}&pageSize=50`)).items
    .filter(x => x.templateCode === SIM_CALC_TEMPLATE && x.status === 'ACTIVE').sort((a, b) => b.versionNo - a.versionNo)[0];
}
async function calcTemplateIdOnce(client) {
  const found = await findCalcTemplate(client);
  if (found) return found.id;
  const t = await client.post('/api/est-calc-templates', { templateCode: SIM_CALC_TEMPLATE, templateName: 'Tổng hợp kinh phí (mô phỏng)', lines: [
    { lineCode: 'TT', lineName: 'Chi phí trực tiếp', formula: 'T' },
    { lineCode: 'C', lineName: 'Chi phí chung', formula: 'TT * RATE / 100' },
    { lineCode: 'TL', lineName: 'Thu nhập chịu thuế tính trước', formula: '(TT + C) * RATE / 100' },
    { lineCode: 'G', lineName: 'Giá trị trước thuế', formula: 'TT + C + TL' },
    { lineCode: 'GTGT', lineName: 'Thuế GTGT', formula: 'G * RATE / 100' },
    { lineCode: 'GXD', lineName: 'Tổng giá trị sau thuế', formula: 'G + GTGT' },
  ] });
  return (await client.post(`/api/est-calc-templates/${t.id}/activate`, { rowVersion: t.rowVersion })).id;
}

/** Body of POST /api/estimates on the simulation's template with the given overhead / profit / VAT %. */
async function estimateBody(client, boqId, estimateType, overheadPct, profitPct, vatPct) {
  return { boqId, estimateType, overheadPct: 0, profitPct: 0, vatPct: 0, calcTemplateId: await calcTemplateId(client), rates: { C: overheadPct, TL: profitPct, GTGT: vatPct } };
}

module.exports = { PACKAGES, GROUPS, TYPES, EQUIP, typeOf, planOf, buildBoq, uomId, uoms, rowInput, editRow, saveBatches, ensureLibrary, fmt, instOf, rng,
  calcTemplateId, estimateBody };
