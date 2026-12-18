/*
 * Sinh tệp IFC4 (ISO-10303-21, STEP văn bản) THẬT, hợp lệ cho mô phỏng – không tải gì từ Internet.
 * Kết cấu khung: IfcProject → IfcSite → IfcBuilding → n IfcBuildingStorey; mỗi tầng: cột (lưới nx×ny nhịp), dầm theo 2 phương, sàn theo ô nhịp,
 * tường bao. Hình học: IfcExtrudedAreaSolid trên IfcRectangleProfileDef (trình xem 3D dựng được). Khối lượng: IfcElementQuantity
 * (Qto_*BaseQuantities: Length [đơn vị dài của mô hình = mm], NetArea/NetSideArea [m²], NetVolume [m³]). Vật liệu: IfcRelAssociatesMaterial.
 * DỮ LIỆU MÔ PHỎNG – kích thước giả lập, không phải thiết kế thật.
 *
 *   const { makeIfc } = require('./make-ifc.cjs');
 *   const { text, manifest } = makeIfc({ seed: 'P01', projectName: '...', storeys: 3, nx: 3, ny: 2, skip: ['C-1-0-0'] });   // skip: bỏ cột (phiên bản sửa)
 *   node sim/fixtures/make-ifc.cjs <seed> <storeys> <nx> <ny> <out.ifc>      (ghi tệp + <out>.manifest.json)
 *
 * manifest = { elements, byType: {IFCCOLUMN: n, ...}, byStorey: [{name, elements}], volumeByType: {IFCCOLUMN: m3, ...}, areaByType, storeys, bytes }
 */
const crypto = require('crypto');
const fs = require('fs');

const ALPHA = '0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz_$';
/** IFC GlobalId 22 ký tự (base64 IFC), tất định theo chuỗi; ký tự đầu '0'..'3'. */
function guid(s) {
  let h = BigInt('0x' + crypto.createHash('sha256').update(s).digest('hex').slice(0, 32));
  let out = '';
  for (let i = 0; i < 21; i++) { out += ALPHA[Number(h % 64n)]; h /= 64n; }
  return '1' + out;
}
/** Chuỗi STEP: ký tự ngoài ASCII mã hóa \X2\hhhh\X0\, nháy đơn nhân đôi. */
function esc(s) {
  let o = '';
  for (const ch of s) {
    const c = ch.codePointAt(0);
    if (ch === "'") o += "''"; else if (ch === '\\') o += '\\\\';
    else if (c < 128) o += ch; else o += `\\X2\\${c.toString(16).toUpperCase().padStart(4, '0')}\\X0\\`;
  }
  return o;
}
const f1 = n => (Number.isInteger(n) ? `${n}.` : String(Number(n.toFixed(6))));
const r6 = n => Math.round(n * 1e6) / 1e6;

/**
 * @param {object} o seed (tiền tố GUID), projectName, storeys, nx, ny (số nhịp), bay (mm, mặc định 8000), storeyHeight (mm, 3600),
 *   col (mm cạnh cột, 500), beam [b,h] (300×600), slab (dày 200), wall (dày 200)
 */
function makeIfc(o) {
  const { seed, projectName = 'Công trình mô phỏng', buildingName = 'Khối nhà chính', storeys = 3, nx = 3, ny = 2 } = o;
  const bay = o.bay ?? 8000, H = o.storeyHeight ?? 3600, col = o.col ?? 500, [bb, bh] = o.beam ?? [300, 600], ts = o.slab ?? 200, tw = o.wall ?? 200;
  const lines = [];
  let n = 0;
  const add = t => { lines.push(`#${++n}=${t};`); return `#${n}`; };
  const G = s => guid(`${seed}|${s}`);

  const person = add("IFCPERSON($,'Mo phong',$,$,$,$,$,$)");
  const org = add(`IFCORGANIZATION($,'${esc('Hưng Thịnh SIM (mô phỏng)')}',$,$,$)`);
  const po = add(`IFCPERSONANDORGANIZATION(${person},${org},$)`);
  const app = add(`IFCAPPLICATION(${org},'1.0','Conbase sim make-ifc','CBSIM')`);
  const oh = add(`IFCOWNERHISTORY(${po},${app},$,.ADDED.,$,$,$,1797552000)`);
  const units = add(`IFCUNITASSIGNMENT((${[
    add('IFCSIUNIT(*,.LENGTHUNIT.,.MILLI.,.METRE.)'), add('IFCSIUNIT(*,.AREAUNIT.,$,.SQUARE_METRE.)'), add('IFCSIUNIT(*,.VOLUMEUNIT.,$,.CUBIC_METRE.)'),
    add('IFCSIUNIT(*,.PLANEANGLEUNIT.,$,.RADIAN.)'), add('IFCSIUNIT(*,.MASSUNIT.,.KILO.,.GRAM.)')].join(',')}))`);
  const origin = add('IFCCARTESIANPOINT((0.,0.,0.))');
  const dz = add('IFCDIRECTION((0.,0.,1.))');
  const dx = add('IFCDIRECTION((1.,0.,0.))');
  const world = add(`IFCAXIS2PLACEMENT3D(${origin},${dz},${dx})`);
  const ctx = add(`IFCGEOMETRICREPRESENTATIONCONTEXT($,'Model',3,1.E-05,${world},$)`);
  const body = add(`IFCGEOMETRICREPRESENTATIONSUBCONTEXT('Body','Model',*,*,*,*,${ctx},$,.MODEL_VIEW.,$)`);
  const project = add(`IFCPROJECT('${G('project')}',${oh},'${esc(projectName)}',$,$,$,$,(${ctx}),${units})`);
  const sitePl = add(`IFCLOCALPLACEMENT($,${world})`);
  const site = add(`IFCSITE('${G('site')}',${oh},'${esc('Khu đất (mô phỏng)')}',$,$,${sitePl},$,$,.ELEMENT.,$,$,$,$,$)`);
  const bldPl = add(`IFCLOCALPLACEMENT(${sitePl},${world})`);
  const bld = add(`IFCBUILDING('${G('building')}',${oh},'${esc(buildingName)}',$,$,${bldPl},$,$,.ELEMENT.,$,$,$)`);
  add(`IFCRELAGGREGATES('${G('agg-p')}',${oh},$,$,${project},(${site}))`);
  add(`IFCRELAGGREGATES('${G('agg-s')}',${oh},$,$,${site},(${bld}))`);
  const concrete = add(`IFCMATERIAL('${esc('Bê tông B30 (mô phỏng)')}',$,$)`);
  const masonry = add(`IFCMATERIAL('${esc('Gạch xây không nung (mô phỏng)')}',$,$)`);

  // dx/dy: kích thước theo X/Y; h: chiều cao đùn (mm); profile đặt từ góc (x,y,z) cục bộ của tầng
  const box = (parentPl, x, y, z, ddx, ddy, h) => {
    const a = add(`IFCAXIS2PLACEMENT3D(${add(`IFCCARTESIANPOINT((${f1(x)},${f1(y)},${f1(z)}))`)},${dz},${dx})`);
    const pl = add(`IFCLOCALPLACEMENT(${parentPl},${a})`);
    const a2 = add(`IFCAXIS2PLACEMENT2D(${add(`IFCCARTESIANPOINT((${f1(ddx / 2)},${f1(ddy / 2)}))`)},$)`);
    const prof = add(`IFCRECTANGLEPROFILEDEF(.AREA.,$,${a2},${f1(ddx)},${f1(ddy)})`);
    const solid = add(`IFCEXTRUDEDAREASOLID(${prof},${world},${dz},${f1(h)})`);
    const rep = add(`IFCSHAPEREPRESENTATION(${body},'Body','SweptSolid',(${solid}))`);
    return { pl, shape: add(`IFCPRODUCTDEFINITIONSHAPE($,$,(${rep}))`) };
  };

  const manifest = { elements: 0, byType: {}, byStorey: [], volumeByType: {}, areaByType: {}, lengthByType: {}, storeys, nx, ny, perStoreyByType: {} };
  const bump = (t, vol, area, len) => {
    manifest.elements++; manifest.byType[t] = (manifest.byType[t] ?? 0) + 1;
    manifest.volumeByType[t] = r6((manifest.volumeByType[t] ?? 0) + vol);
    if (area != null) manifest.areaByType[t] = r6((manifest.areaByType[t] ?? 0) + area);
    if (len != null) manifest.lengthByType[t] = r6((manifest.lengthByType[t] ?? 0) + len);
  };
  const skip = new Set(o.skip ?? []);
  const storeyIds = [], rels = [];
  const matConcrete = [], matMasonry = [];
  const Lx = nx * bay, Ly = ny * bay;

  for (let s = 0; s < storeys; s++) {
    const lv = s + 1, elev = s * H;
    const pl = add(`IFCLOCALPLACEMENT(${bldPl},${add(`IFCAXIS2PLACEMENT3D(${add(`IFCCARTESIANPOINT((0.,0.,${f1(elev)}))`)},${dz},${dx})`)})`);
    const name = `Tầng ${lv}`;
    const st = add(`IFCBUILDINGSTOREY('${G(`storey-${lv}`)}',${oh},'${esc(name)}',$,$,${pl},$,$,.ELEMENT.,${f1(elev)})`);
    storeyIds.push(st);
    const els = [];
    const before = manifest.elements;
    const qto = (setName, key, el, qs) => {
      const q = add(`IFCELEMENTQUANTITY('${G(`qto-${key}`)}',${oh},'${setName}',$,$,(${qs.join(',')}))`);
      rels.push([q, el, key]);
    };
    // cột: (nx+1)(ny+1) điểm lưới, cao H - bh (đến đáy dầm)
    const hc = H - bh;
    for (let i = 0; i <= nx; i++) for (let j = 0; j <= ny; j++) {
      const key = `C-${lv}-${i}-${j}`, tag = `C${lv}.${String.fromCharCode(65 + j)}${i + 1}`;
      if (skip.has(key)) continue;
      const b = box(pl, i * bay - col / 2, j * bay - col / 2, 0, col, col, hc);
      const e = add(`IFCCOLUMN('${G(key)}',${oh},'${esc(`Cột ${tag}`)}',$,'Column:${col}x${col}',${b.pl},${b.shape},'${tag}',.COLUMN.)`);
      const vol = (col / 1000) * (col / 1000) * (hc / 1000);
      qto('Qto_ColumnBaseQuantities', key, e, [add(`IFCQUANTITYLENGTH('Length',$,$,${f1(hc)},$)`), add(`IFCQUANTITYVOLUME('NetVolume',$,$,${f1(r6(vol))},$)`)]);
      els.push(e); matConcrete.push(e); bump('IFCCOLUMN', vol, null, hc / 1000);
    }
    // dầm: theo X (ny+1 trục × nx nhịp) và theo Y (nx+1 trục × ny nhịp), chiều dài thông thủy giữa mép cột
    const lb = bay - col;
    for (let j = 0; j <= ny; j++) for (let i = 0; i < nx; i++) {
      const key = `BX-${lv}-${i}-${j}`, tag = `D${lv}.X${j + 1}-${i + 1}`;
      const b = box(pl, i * bay + col / 2, j * bay - bb / 2, H - bh, lb, bb, bh);
      const e = add(`IFCBEAM('${G(key)}',${oh},'${esc(`Dầm ${tag}`)}',$,'Beam:${bb}x${bh}',${b.pl},${b.shape},'${tag}',.BEAM.)`);
      const vol = (lb / 1000) * (bb / 1000) * (bh / 1000);
      qto('Qto_BeamBaseQuantities', key, e, [add(`IFCQUANTITYLENGTH('Length',$,$,${f1(lb)},$)`), add(`IFCQUANTITYVOLUME('NetVolume',$,$,${f1(r6(vol))},$)`)]);
      els.push(e); matConcrete.push(e); bump('IFCBEAM', vol, null, lb / 1000);
    }
    for (let i = 0; i <= nx; i++) for (let j = 0; j < ny; j++) {
      const key = `BY-${lv}-${i}-${j}`, tag = `D${lv}.Y${i + 1}-${j + 1}`;
      const b = box(pl, i * bay - bb / 2, j * bay + col / 2, H - bh, bb, lb, bh);
      const e = add(`IFCBEAM('${G(key)}',${oh},'${esc(`Dầm ${tag}`)}',$,'Beam:${bb}x${bh}',${b.pl},${b.shape},'${tag}',.BEAM.)`);
      const vol = (lb / 1000) * (bb / 1000) * (bh / 1000);
      qto('Qto_BeamBaseQuantities', key, e, [add(`IFCQUANTITYLENGTH('Length',$,$,${f1(lb)},$)`), add(`IFCQUANTITYVOLUME('NetVolume',$,$,${f1(r6(vol))},$)`)]);
      els.push(e); matConcrete.push(e); bump('IFCBEAM', vol, null, lb / 1000);
    }
    // sàn: mỗi ô nhịp một tấm, nằm trên đỉnh tầng (cao độ H - ts)
    for (let i = 0; i < nx; i++) for (let j = 0; j < ny; j++) {
      const key = `S-${lv}-${i}-${j}`, tag = `S${lv}.${i + 1}${j + 1}`;
      const b = box(pl, i * bay, j * bay, H - ts, bay, bay, ts);
      const e = add(`IFCSLAB('${G(key)}',${oh},'${esc(`Sàn ${tag}`)}',$,'Floor:${ts}mm',${b.pl},${b.shape},'${tag}',.FLOOR.)`);
      const area = (bay / 1000) ** 2, vol = area * ts / 1000;
      qto('Qto_SlabBaseQuantities', key, e, [add(`IFCQUANTITYAREA('NetArea',$,$,${f1(r6(area))},$)`), add(`IFCQUANTITYVOLUME('NetVolume',$,$,${f1(r6(vol))},$)`)]);
      els.push(e); matConcrete.push(e); bump('IFCSLAB', vol, area, null);
    }
    // tường bao: mỗi nhịp biên một đoạn, cao H - bh
    const walls = [];
    for (let i = 0; i < nx; i++) { walls.push([`WS-${lv}-${i}`, i * bay + col / 2, -tw / 2, lb, tw]); walls.push([`WN-${lv}-${i}`, i * bay + col / 2, Ly - tw / 2, lb, tw]); }
    for (let j = 0; j < ny; j++) { walls.push([`WW-${lv}-${j}`, -tw / 2, j * bay + col / 2, tw, lb]); walls.push([`WE-${lv}-${j}`, Lx - tw / 2, j * bay + col / 2, tw, lb]); }
    for (const [key, x, y, ddx, ddy] of walls) {
      const tag = `T${lv}.${key.split('-')[0].slice(1)}${key.split('-')[2]}`;
      const b = box(pl, x, y, 0, ddx, ddy, hc);
      const e = add(`IFCWALL('${G(key)}',${oh},'${esc(`Tường ${tag}`)}',$,'Basic Wall:${tw}mm',${b.pl},${b.shape},'${tag}',.STANDARD.)`);
      const len = Math.max(ddx, ddy) / 1000, side = len * hc / 1000, vol = side * tw / 1000;
      qto('Qto_WallBaseQuantities', key, e, [add(`IFCQUANTITYLENGTH('Length',$,$,${f1(len * 1000)},$)`), add(`IFCQUANTITYAREA('NetSideArea',$,$,${f1(r6(side))},$)`),
        add(`IFCQUANTITYVOLUME('NetVolume',$,$,${f1(r6(vol))},$)`)]);
      const p1 = add("IFCPROPERTYSINGLEVALUE('IsExternal',$,IFCBOOLEAN(.T.),$)");
      const p2 = add("IFCPROPERTYSINGLEVALUE('FireRating',$,IFCLABEL('REI 120'),$)");
      rels.push([add(`IFCPROPERTYSET('${G(`pset-${key}`)}',${oh},'Pset_WallCommon',$,(${p1},${p2}))`), e, `ps-${key}`]);
      els.push(e); matMasonry.push(e); bump('IFCWALL', vol, side, len);
    }
    add(`IFCRELCONTAINEDINSPATIALSTRUCTURE('${G(`contain-${lv}`)}',${oh},$,$,(${els.join(',')}),${st})`);
    manifest.byStorey.push({ name, elements: manifest.elements - before });
  }
  add(`IFCRELAGGREGATES('${G('agg-b')}',${oh},$,$,${bld},(${storeyIds.join(',')}))`);
  for (const [def, el, key] of rels) add(`IFCRELDEFINESBYPROPERTIES('${G(`def-${key}`)}',${oh},$,$,(${el}),${def})`);
  // vật liệu: chia lô 5000 phần tử / quan hệ cho dòng không quá dài
  const matRel = (m, els, tag) => { for (let i = 0; i < els.length; i += 5000) add(`IFCRELASSOCIATESMATERIAL('${G(`mat-${tag}-${i}`)}',${oh},$,$,(${els.slice(i, i + 5000).join(',')}),${m})`); };
  matRel(concrete, matConcrete, 'c'); matRel(masonry, matMasonry, 'm');

  const header = ['ISO-10303-21;', 'HEADER;', "FILE_DESCRIPTION(('ViewDefinition [ReferenceView]'),'2;1');",
    `FILE_NAME('${esc(seed)}.ifc','2026-12-18T00:00:00',('Conbase sim'),('${esc('Hưng Thịnh SIM (mô phỏng)')}'),'make-ifc.cjs','Conbase sim','');`,
    "FILE_SCHEMA(('IFC4'));", 'ENDSEC;', 'DATA;'];
  const text = [...header, ...lines, 'ENDSEC;', 'END-ISO-10303-21;', ''].join('\n');
  manifest.entities = n;
  manifest.bytes = Buffer.byteLength(text, 'utf8');
  manifest.perStoreyByType = Object.fromEntries(Object.entries(manifest.byType).map(([k, v]) => [k, v / storeys]));
  return { text, manifest };
}

module.exports = { makeIfc, guid };

if (require.main === module) {
  const [, , seed = 'DEMO', st = '3', nx = '3', ny = '2', out = `${seed}.ifc`] = process.argv;
  const { text, manifest } = makeIfc({ seed, storeys: +st, nx: +nx, ny: +ny });
  fs.writeFileSync(out, text);
  fs.writeFileSync(out + '.manifest.json', JSON.stringify(manifest, null, 2));
  console.log(JSON.stringify({ out, ...manifest, byStorey: undefined }, null, 0));
}
