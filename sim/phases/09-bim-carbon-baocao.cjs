/*
 * Phase 09 – BIM (Digital Twin 4D/5D), Carbon / ESG, Benchmark, Report Studio, trung tâm thông tin hợp nhất, dòng tiền.
 * DỮ LIỆU MÔ PHỎNG: mô hình IFC sinh bằng sim/fixtures/make-ifc.cjs (kích thước giả lập), hệ số phát thải do người dùng nhập ghi "(mô phỏng)"
 * khi danh mục hệ số của hệ thống trống, số liệu nhiên liệu / điện là giả lập.
 *
 * ĐỌC state.projects[code]: projectId, projectCode, mainContract?, wbs?, constructionBoqId?, warehouseId?
 *   (DEV_*: nếu chưa có projectId thì tự dựng fixture: dự án đã kích hoạt + WBS theo cụm tầng + BOQ thi công 4 dòng kết cấu đã duyệt)
 * GHI state.projects[code]: bim {modelId, versionIds, elements, mapped, quantityCheck, timings…}, carbon {factorIds, activities, totalKg…},
 *   reports {studioReportId, dashboardId, exportJobId, scheduleId, comparison…}
 *
 *   node sim/run.cjs 09-bim-carbon-baocao DEV_bim        (fixture nhỏ ~20 tỷ)
 *   node sim/run.cjs 09-bim-carbon-baocao DEV_bimL       (fixture lớn ~2.000 tỷ, IFC > 10.000 cấu kiện)
 */
const fs = require('fs');
const path = require('path');
const sim = require('../lib.cjs');
const { makeIfc } = require('../fixtures/make-ifc.cjs');

const IFC_DIR = process.env.SIM_IFC_DIR ? path.resolve(process.env.SIM_IFC_DIR) : path.join(__dirname, '..', 'fixtures', 'ifc'); // SIM_IFC_DIR: nơi ghi IFC sinh ra
fs.mkdirSync(IFC_DIR, { recursive: true });
const BUGS = path.join(process.env.SIM_OUT ? path.resolve(process.env.SIM_OUT) : path.join(__dirname, '..', 'out'), 'bugs-bim.md');
const FIND = path.join(process.env.SIM_OUT ? path.resolve(process.env.SIM_OUT) : path.join(__dirname, '..', 'out'), 'findings-bim.jsonl');
fs.mkdirSync(IFC_DIR, { recursive: true });

/** Phát hiện (không phải lỗi script): ghi một dòng JSON để tổng hợp báo cáo. */
const finding = (code, kind, text, extra = {}) =>
  fs.appendFileSync(FIND, JSON.stringify({ t: new Date().toISOString(), code, kind, text, ...extra }) + '\n');
const assert = (c, msg) => { if (!c) throw new Error(`KIỂM TRA SAI: ${msg}`); };
const near = (a, b, tol = 1e-3) => Math.abs(Number(a) - Number(b)) <= tol * Math.max(1, Math.abs(Number(b)));
const fmt = n => Number(n).toLocaleString('vi-VN');

/** Quy mô mô hình theo giá trị dự án (tầng, nhịp X, nhịp Y). */
function scaleOf(value) {
  if (value < 50e9) return { storeys: 3, nx: 3, ny: 2 };
  if (value < 200e9) return { storeys: 9, nx: 4, ny: 3 };
  if (value < 700e9) return { storeys: 25, nx: 6, ny: 4 };
  return { storeys: 45, nx: 8, ny: 6 };
}

/** Kế hoạch dự án: projectPlan (P01..P10) → plan của fixture → suy từ state của phase khác. */
function planOf(st, code) {
  const prj = st.projects[code] ?? {};
  return st.projectPlan.find(p => p.code === code) ?? prj.plan
    ?? { code, name: prj.projectCode ?? code, value: prj.value ?? prj.mainContract?.value ?? 20e9, pm: prj.pm ?? 'gdda1', site: prj.site ?? 'cht1' };
}

// ============================================================================================ fixture DEV_*
const DEV = {
  DEV_bim: { name: 'Nhà điều hành 3 tầng (DEV fixture BIM nhỏ)', value: 20e9, pm: 'gdda1', site: 'cht1' },
  DEV_bimL: { name: 'Tháp khách sạn 45 tầng (DEV fixture BIM lớn)', value: 2000e9, pm: 'gdda2', site: 'cht2' },
};

async function setupFixture(code, log) {
  const st = sim.state();
  const d = DEV[code] ?? DEV.DEV_bim;
  const pm = sim.as(d.pm), qs = sim.as('qs2');
  const scale = scaleOf(d.value);
  const { manifest } = makeIfc({ seed: code, ...scale });
  // tạo dự án: không vai trò nghiệp vụ nào có prj.project.create (dự án sinh từ hợp đồng ở phase 03) → admin dựng fixture
  const project = await sim.step(log, `fixture: tạo dự án ${d.name}`, async () => {
    const types = await sim.as('admin').get('/api/lookups/PROJECT_TYPE');
    const p = await sim.as('admin').post('/api/projects', { projectName: `${d.name} (HT)`, investorPartnerId: st.partners.investors.P01, projectTypeId: types.find(t => t.code === 'CIVIL')?.id ?? null,
      contractValue: d.value, budgetAmount: Math.round(d.value * 0.88), currencyCode: 'VND', startDate: sim.today(-120), plannedEndDate: sim.today(600),
      projectManagerUserId: st.users[d.pm].id, location: 'Bình Dương (mô phỏng)', description: 'DEV fixture cho phase 09 (mô phỏng)' });
    const inst = await pm.post(`/api/projects/${p.id}/submit-activation`);
    await sim.approveAll(typeof inst === 'object' ? inst.id ?? inst.instanceId : inst);
    const after = await pm.get(`/api/projects/${p.id}`);
    assert(after.status === 'ACTIVE', `dự án ACTIVE (nhận ${after.status})`);
    return after;
  }, { required: true });
  await sim.updateState(s => { s.projects[code] = { ...s.projects[code], projectId: project.id, projectCode: project.projectCode, fixture: true, plan: { ...d, code } }; });

  // WBS: mỗi cụm tầng một hạng mục, nối tiếp nhau trong 600 ngày, bắt đầu 120 ngày trước
  const groups = Math.min(scale.storeys, 9);
  const wbs = await sim.step(log, `fixture: WBS ${groups} cụm tầng (GĐ dự án ${d.pm})`, async () => {
    let r;
    const span = Math.floor(600 / groups);
    for (let g = 0; g < groups; g++) {
      const from = Math.floor(g * scale.storeys / groups) + 1, to = Math.floor((g + 1) * scale.storeys / groups);
      r = await pm.post(`/api/projects/${project.id}/wbs`, { wbsCode: `KC${g + 1}`, wbsName: `Kết cấu tầng ${from}–${to}`, weight: 1, sortOrder: g + 1,
        plannedStart: sim.today(-120 + g * span), plannedEnd: sim.today(-120 + (g + 1) * span + 20), responsibleUserId: null, isMilestone: false });
    }
    return r.items.map(i => ({ id: i.id, code: i.wbsCode, name: i.wbsName }));
  }, { required: true });

  // BOQ thi công: 4 dòng theo khối lượng của mô hình (sàn cố ý lệch −8 % để kiểm cảnh báo), đơn giá mô phỏng
  const boq = await sim.step(log, 'fixture: BOQ thi công kết cấu (qs2) + duyệt', async () => {
    const uoms = (await qs.get('/api/materials/catalog')).uoms;
    const U = c => uoms.find(u => u.uomCode === c).id;
    let b = await qs.post('/api/boqs', { boqName: `BOQ thi công kết cấu ${project.projectCode} (mô phỏng)`, boqType: 'CONSTRUCTION', projectId: project.id, currencyCode: 'VND' });
    b = await qs.post(`/api/boqs/${b.id}/items`, { itemNo: 'A', itemType: 'SECTION', description: 'Phần kết cấu khung (mô phỏng)', quantity: 0, unitPrice: 0, sortOrder: 1 });
    const sec = b.items[0].id;
    const lines = [
      ['A.1', 'Bê tông cột B30 (mô phỏng)', 'M3', manifest.volumeByType.IFCCOLUMN, 2_450_000],
      ['A.2', 'Bê tông dầm B30 (mô phỏng)', 'M3', manifest.volumeByType.IFCBEAM, 2_380_000],
      ['A.3', 'Bê tông sàn B30 (mô phỏng)', 'M3', Math.round(manifest.volumeByType.IFCSLAB * 0.92 * 1000) / 1000, 2_350_000],
      ['A.4', 'Xây tường bao gạch không nung (mô phỏng)', 'M2', manifest.areaByType.IFCWALL, 420_000],
    ];
    for (const [i, [no, desc, u, q, p]] of lines.entries())
      b = await qs.post(`/api/boqs/${b.id}/items`, { parentItemId: sec, itemNo: no, itemType: 'WORK', description: desc, uomId: U(u), quantity: q, unitPrice: p, sortOrder: i + 2 });
    const rev = await qs.post(`/api/boqs/${b.id}/submit-review`, { note: 'Trình duyệt BOQ thi công (mô phỏng)' });
    await sim.approveAll(rev.reviewInstanceId);
    return await qs.get(`/api/boqs/${b.id}`);
  }, { required: true });
  log.ok(`fixture BOQ ${boq.boqNo} trạng thái ${boq.status}, tổng ${fmt(boq.totalAmount)} VND`);
  await sim.updateState(s => { Object.assign(s.projects[code], { wbs: { items: wbs }, constructionBoqId: boq.id }); });
}

// ============================================================================================ BIM
async function waitVersion(client, modelId, versionNo, timeoutMs) {
  const t0 = Date.now();
  let last;
  while (Date.now() - t0 < timeoutMs) {
    const d = await client.get(`/api/bim/models/${modelId}`);
    const v = d.versions.find(x => x.versionNo === versionNo);
    last = v;
    if (v?.status === 'READY') return { detail: d, version: v, ms: Date.now() - t0 };
    if (v?.status === 'FAILED') throw new Error(`phiên bản ${versionNo} FAILED: ${v.error}`);
    await sim.sleep(versionNo && timeoutMs > 300000 ? 5000 : 2000);
  }
  throw new Error(`phiên bản ${versionNo} chưa xử lý xong sau ${timeoutMs / 1000}s (trạng thái ${last?.status}/${last?.jobStatus}/${last?.jobStage})`);
}

// FormData cần tên tệp: lib.upload dùng f.append(k, v) → Blob không có tên → bọc lại bằng File
function ifcFile(file) { return new File([fs.readFileSync(file)], path.basename(file)); }

async function allElements(client, modelId, ifcType, versionId) {
  const out = [];
  for (let page = 1; ; page++) {
    const r = await client.get(`/api/bim/models/${modelId}/elements?ifcType=${ifcType}&versionId=${versionId}&pageSize=200&page=${page}`);
    out.push(...r.items);
    if (out.length >= r.total || r.items.length === 0) return { items: out, total: r.total };
  }
}

async function bimPart(code, log) {
  const st = sim.state(); const prj = st.projects[code];
  const plan = planOf(st, code);
  const pmKey = plan.pm ?? 'gdda1', siteKey = plan.site ?? 'cht1';
  const pm = sim.as(pmKey), qs3 = sim.as('qs3');
  const pid = prj.projectId;
  const scale = scaleOf(plan.value);
  const out = { ...(prj.bim ?? {}), scale, timings: { ...(prj.bim?.timings ?? {}) } };

  // ---- 1. sinh IFC thật
  const file = path.join(IFC_DIR, `${code}-v1.ifc`);
  const gen = makeIfc({ seed: code, projectName: `${plan.name} (mô phỏng)`, ...scale });
  fs.writeFileSync(file, gen.text);
  fs.writeFileSync(file + '.manifest.json', JSON.stringify(gen.manifest, null, 2));
  const man = gen.manifest;
  log.ok(`IFC4 sinh ${path.basename(file)}: ${fmt(man.elements)} cấu kiện, ${man.storeys} tầng, ${fmt(man.entities)} thực thể, ${(man.bytes / 1048576).toFixed(2)} MB`);

  // ---- 2. mô hình: QS-BIM (qs3) thử tạo → (nếu 403) GĐ dự án tạo
  let modelId = out.modelId;
  if (!modelId) {
    modelId = await sim.step(log, 'tạo mô hình BIM', async () => {
      const body = { modelCode: `KC-${code}`.slice(0, 30), modelName: `Kết cấu khung ${plan.name} (mô phỏng)`, discipline: 'STRUCTURE', description: 'Sinh bằng make-ifc.cjs (mô phỏng)' };
      const r = await qs3.raw('POST', `/api/projects/${pid}/bim/models`, body);
      if (r.status === 403) {
        finding(code, 'ROLE', 'qs3 (QS – "Kỹ sư dự toán – BIM") không tạo/tải được mô hình BIM: vai trò QS chỉ có bim.model.view + bim.mapping.manage, bim.model.manage chỉ có ở PROJECT_MANAGER → GĐ dự án phải tải IFC thay.');
        log.ok('qs3 (QS) bị từ chối tạo mô hình (403, thiếu bim.model.manage) → GĐ dự án tạo');
        return (await pm.post(`/api/projects/${pid}/bim/models`, body)).id;
      }
      if (r.status >= 300) throw new sim.SimError(r.status, r.json?.error?.code, r.json?.error?.message, 'POST', 'bim/models');
      return r.json.data.id;
    }, { required: true });
    out.modelId = modelId;
  }

  // ---- 3. tải v1 và chờ job
  if (!out.v1) {
    const up = await sim.step(log, `tải IFC v1 (${(man.bytes / 1048576).toFixed(2)} MB) – ${pmKey}`, async () => {
      const t0 = Date.now();
      const v = await pm.upload(`/api/bim/models/${modelId}/versions`, { File: ifcFile(file), ChangeNote: 'Phiên bản 1 (mô phỏng)' });
      return { v, ms: Date.now() - t0 };
    }, { required: true });
    out.timings.uploadV1Ms = up.ms;
    assert(up.v.status === 'PENDING' || up.v.status === 'PROCESSING' || up.v.status === 'READY', `upload trả PENDING (nhận ${up.v.status})`);
    const ready = await sim.step(log, 'chờ job phân tích IFC v1', () => waitVersion(pm, modelId, up.v.versionNo, man.elements > 5000 ? 1_800_000 : 300_000), { required: true });
    out.timings.parseV1Ms = ready.ms;
    out.v1 = { versionId: ready.version.id, versionNo: ready.version.versionNo };
    log.ok(`v1 READY sau ${(ready.ms / 1000).toFixed(1)}s (upload ${up.ms} ms): ${ready.version.elementCount} cấu kiện, ${ready.version.storeyCount} tầng, ${ready.version.entityCount} thực thể, ${ready.version.propertyCount} thuộc tính, đơn vị ${ready.version.lengthUnit}`);
    out.v1.parsed = { elements: ready.version.elementCount, storeys: ready.version.storeyCount, entities: ready.version.entityCount, properties: ready.version.propertyCount, warnings: ready.version.warnings };
  }

  // ---- 4. đối chiếu số phần tử / tầng / loại với tệp sinh ra
  await sim.step(log, 'đối chiếu số cấu kiện, tầng, loại IFC với tệp đã sinh', async () => {
    const d = await qs3.get(`/api/bim/models/${modelId}`);
    const v = d.versions.find(x => x.id === out.v1.versionId);
    assert(v.elementCount === man.elements, `số cấu kiện ${v.elementCount} = ${man.elements}`);
    assert(v.storeyCount === man.storeys, `số tầng ${v.storeyCount} = ${man.storeys}`);
    assert(v.entityCount === man.entities, `số thực thể ${v.entityCount} = ${man.entities}`);
    assert(v.ifcSchema === 'IFC4', `schema IFC4 (nhận ${v.ifcSchema})`);
    if (d.model.currentVersionId === out.v1.versionId) {
      for (const [t, n] of Object.entries(man.byType)) assert(d.types.find(x => x.ifcType === t)?.count === n, `${t}: ${d.types.find(x => x.ifcType === t)?.count} = ${n}`);
      assert(d.storeys.every((s, i) => s.elementCount === man.byStorey[i].elements), 'số cấu kiện từng tầng khớp');
    }
  });

  // ---- 5. khối lượng từng cấu kiện (đơn vị mm → m), lấy danh sách GlobalId theo loại
  const els = {};
  await sim.step(log, `đọc toàn bộ cấu kiện theo loại (trang 200) – đối chiếu khối lượng`, async () => {
    const t0 = Date.now();
    for (const t of Object.keys(man.byType)) {
      const r = await allElements(qs3, modelId, t, out.v1.versionId);
      els[t] = r.items;
      assert(r.total === man.byType[t], `${t}: ${r.total} = ${man.byType[t]}`);
      const vol = r.items.reduce((a, e) => a + Number(e.volume ?? 0), 0);
      assert(near(vol, man.volumeByType[t], 1e-6), `${t}: tổng thể tích ${vol} ≈ ${man.volumeByType[t]} m³`);
      if (man.areaByType[t] != null) { const a = r.items.reduce((s, e) => s + Number(e.area ?? 0), 0); assert(near(a, man.areaByType[t], 1e-6), `${t}: diện tích ${a} ≈ ${man.areaByType[t]}`); }
      if (man.lengthByType[t] != null) { const l = r.items.reduce((s, e) => s + Number(e.length ?? 0), 0); assert(near(l, man.lengthByType[t], 1e-6), `${t}: chiều dài ${l} m ≈ ${man.lengthByType[t]} m (mm→m)`); }
      if (r.items.some(e => !e.material)) finding(code, 'DATA', `${t}: có cấu kiện không đọc ra vật liệu`);
    }
    out.timings.readElementsMs = Date.now() - t0;
  }, { required: true });

  // ---- 6. ánh xạ cấu kiện ↔ dòng BOQ (theo loại) và ↔ WBS (theo tầng) – qs3 (bim.mapping.manage)
  const boqId = prj.constructionBoqId;
  let boq = null;
  const typeLine = {};
  if (boqId) {
    boq = await sim.step(log, 'đọc BOQ thi công', () => qs3.get(`/api/boqs/${boqId}`));
    const work = (boq?.items ?? []).filter(i => i.itemType === 'WORK');
    const pick = (re, uoms) => work.find(i => re.test(i.description) && uoms.includes((i.uomCode ?? '').toUpperCase()));
    typeLine.IFCCOLUMN = pick(/cột/i, ['M3']); typeLine.IFCBEAM = pick(/dầm/i, ['M3']); typeLine.IFCSLAB = pick(/sàn/i, ['M3', 'M2']);
    typeLine.IFCWALL = pick(/tường|xây/i, ['M2', 'M3']);
    for (const [t, l] of Object.entries(typeLine)) if (!l) finding(code, 'DATA', `BOQ thi công không có dòng phù hợp cho ${t} – không ánh xạ được`);
  } else finding(code, 'STATE', 'state thiếu constructionBoqId (phase 04) – bỏ ánh xạ BOQ');

  const mapAll = async (globalIds, targetType, targetId, note) => {
    let created = 0, already = 0;
    for (let i = 0; i < globalIds.length; i += 5000) {
      const r = await qs3.post('/api/bim/elements/mappings', { modelId, globalIds: globalIds.slice(i, i + 5000), targetType, targetId, note });
      created += r.created; already += r.alreadyMapped;
    }
    return { created, already };
  };
  if (!out.mapped) {
    out.mapped = { boq: 0, wbs: 0 };
    const t0 = Date.now();
    for (const [t, line] of Object.entries(typeLine)) {
      if (!line || !els[t]) continue;
      const r = await sim.step(log, `ánh xạ ${els[t].length} ${t} → BOQ ${line.itemNo}`, () => mapAll(els[t].map(e => e.globalId), 'BOQ_ITEM', line.id, `${t} → ${line.itemNo} (mô phỏng)`));
      if (r) { out.mapped.boq += r.created; assert(r.created + r.already === els[t].length, `${t}: tạo ${r.created} + đã có ${r.already} = ${els[t].length}`); }
    }
    // WBS: tầng s → hạng mục lá theo thứ tự
    const wbsAll = await sim.step(log, 'đọc WBS', () => pm.get(`/api/projects/${pid}/wbs`));
    const leaves = (wbsAll?.items ?? []).filter(i => i.isLeaf && i.status !== 'CANCELLED').sort((a, b) => a.sortOrder - b.sortOrder || a.wbsCode.localeCompare(b.wbsCode));
    if (leaves.length) {
      const detail = await qs3.get(`/api/bim/models/${modelId}`);
      const storeyIdx = new Map(detail.storeys.map((s, i) => [s.id, i]));
      const byLeaf = new Map();
      for (const list of Object.values(els)) for (const e of list) {
        const leaf = leaves[Math.min(leaves.length - 1, Math.floor(storeyIdx.get(e.storeyId) * leaves.length / man.storeys))];
        if (!byLeaf.has(leaf.id)) byLeaf.set(leaf.id, { leaf, ids: [] });
        byLeaf.get(leaf.id).ids.push(e.globalId);
      }
      for (const { leaf, ids } of byLeaf.values()) {
        const r = await sim.step(log, `ánh xạ ${ids.length} cấu kiện → WBS ${leaf.wbsCode}`, () => mapAll(ids, 'WBS', leaf.id, 'Theo tầng (mô phỏng)'));
        if (r) out.mapped.wbs += r.created;
      }
      out.wbsLeaves = leaves.map(l => ({ id: l.id, code: l.wbsCode }));
    } else finding(code, 'STATE', 'dự án chưa có WBS lá – bỏ 4D');
    out.timings.mappingMs = Date.now() - t0;
    log.ok(`ánh xạ: ${out.mapped.boq} liên kết BOQ, ${out.mapped.wbs} liên kết WBS trong ${(out.timings.mappingMs / 1000).toFixed(1)}s`);
    // ánh xạ lại cùng phần tử không tạo trùng
    const c0 = els.IFCCOLUMN?.[0];
    if (c0 && typeLine.IFCCOLUMN) await sim.step(log, 'ánh xạ lại một cấu kiện đã liên kết → không tạo trùng', async () => {
      const r = await qs3.post('/api/bim/elements/mappings', { modelId, globalIds: [c0.globalId], targetType: 'BOQ_ITEM', targetId: typeLine.IFCCOLUMN.id, note: null });
      assert(r.created === 0 && r.alreadyMapped === 1, `created 0 / already 1 (nhận ${r.created}/${r.alreadyMapped})`);
    });
  }

  // ---- 6b. thẻ cấu kiện: thuộc tính IFC, liên kết, tiến độ, giá trị BOQ
  if (els.IFCCOLUMN?.length && typeLine.IFCCOLUMN) await sim.step(log, 'thẻ cấu kiện (cột đầu tiên): thuộc tính + liên kết WBS/BOQ + chi phí', async () => {
    const c = els.IFCCOLUMN[els.IFCCOLUMN.length - 1];
    const d = await pm.get(`/api/bim/elements/${encodeURIComponent(c.globalId)}?modelId=${modelId}&versionId=${out.v1.versionId}`);
    assert(d.properties.some(p => p.setName === 'Qto_ColumnBaseQuantities' && p.name === 'NetVolume'), 'có Qto_ColumnBaseQuantities.NetVolume');
    assert(d.mappings.some(m => m.targetType === 'BOQ_ITEM' && m.targetId === typeLine.IFCCOLUMN.id), 'liên kết BOQ hiển thị');
    if (out.wbsLeaves?.length || out.mapped?.wbs) assert(d.schedule.length >= 1, 'có tiến độ WBS');
    out.inspector = { props: d.properties.length, mappings: d.mappings.length, fourD: d.fourDStatus, cost: d.cost };
  });

  // phiên bản hiện hành (có thể đã có v2 – kiểm theo v1 chỉ khi v1 còn là hiện hành)
  const cur = await qs3.get(`/api/bim/models/${modelId}`);
  const v1Current = cur.model.currentVersionId === out.v1.versionId;

  // ---- 7. kiểm khối lượng mô hình ↔ BOQ
  if (boq) await sim.step(log, 'kiểm khối lượng mô hình ↔ BOQ (quantity-check)', async () => {
    const qc = await qs3.get(`/api/bim/models/${modelId}/quantity-check`);
    out.quantityCheck = qc.lines.map(l => ({ itemNo: l.itemNo, uom: l.uom, boq: l.boqQuantity, model: l.modelQuantity, diffPct: l.differencePct, flag: l.flag, elements: l.elementCount }));
    // một dòng BOQ có thể nhận nhiều loại cấu kiện (vd. "Bê tông dầm sàn" ← dầm + sàn): KL / số cấu kiện kỳ vọng = tổng các loại gắn vào dòng
    const typesOf = id => Object.entries(typeLine).filter(([, x]) => x?.id === id).map(([t]) => t);
    const sumOf = (ts, f) => ts.some(t => f[t] == null) ? null : ts.reduce((a, t) => a + f[t], 0);
    for (const line of [...new Map(Object.values(typeLine).filter(Boolean).map(x => [x.id, x])).values()]) {
      if (!v1Current) continue; // sau v2 (bỏ 1 cột) số liệu đã khác tệp v1 – kiểm v2 ở bước 10
      const ts = typesOf(line.id);
      const l = qc.lines.find(x => x.boqItemId === line.id);
      assert(l, `có dòng kiểm cho ${line.itemNo}`);
      const expect = sumOf(ts, (line.uomCode ?? '').toUpperCase() === 'M2' ? man.areaByType : man.volumeByType);
      const n = ts.reduce((a, t) => a + (man.byType[t] ?? 0), 0);
      assert(l.elementCount === n, `${line.itemNo} (${ts.join('+')}): ${l.elementCount} cấu kiện = ${n}`);
      if (expect != null) assert(near(l.modelQuantity, expect, 1e-6), `${line.itemNo}: KL mô hình ${l.modelQuantity} ≈ ${expect} (tệp sinh)`);
      const diff = (expect - Number(line.quantity)) / Number(line.quantity) * 100;
      const wantFlag = Math.abs(diff) <= 5 ? 'OK' : diff > 0 ? 'MODEL_MORE' : 'MODEL_LESS';
      assert(l.flag === wantFlag, `${line.itemNo}: cờ ${l.flag} = ${wantFlag} (chênh ${diff.toFixed(2)} %)`);
    }
    log.ok(`quantity-check: ${out.quantityCheck.map(x => `${x.itemNo} ${x.model}/${x.boq} ${x.uom} ${x.flag}`).join('; ')}`);
  });

  // ---- 8. 4D: tiến độ xác nhận (chỉ tiến độ đã VERIFIED mới tính)
  if (out.wbsLeaves?.length) {
    const leaf = out.wbsLeaves[0];
    if (prj.fixture && !out.progressEntryId) await sim.step(log, `4D: ${siteKey} báo tiến độ ${leaf.code} 40 % → ${pmKey} xác nhận`, async () => {
      const e = await sim.as(siteKey).post(`/api/projects/${pid}/progress`, { wbsItemId: leaf.id, progressPercent: 40, note: 'Hoàn thành cột, dầm tầng 1 (mô phỏng)' });
      await sim.as(siteKey).post(`/api/progress-entries/${e.id}/submit`);
      const mid = await pm.get(`/api/projects/${pid}/bim/progress?modelId=${modelId}`);
      assert(mid.wbs.find(w => w.id === leaf.id).actualPct === 0, 'tiến độ chưa xác nhận không tính');
      await pm.post(`/api/progress-entries/${e.id}/verify`);
      out.progressEntryId = e.id;
    });
    await sim.step(log, '4D: trạng thái cấu kiện theo tiến độ', async () => {
      const t0 = Date.now();
      const f = await pm.get(`/api/projects/${pid}/bim/progress?modelId=${modelId}`);
      out.timings.fourDMs = Date.now() - t0;
      out.fourD = { summary: f.summary, unmapped: f.unmappedElements, wbs: f.wbs.map(w => ({ code: w.wbsCode, planned: w.plannedPct, actual: w.actualPct, status: w.status, elements: w.elementCount })) };
      const total = Object.values(f.summary).reduce((a, b) => a + b, 0);
      const curCount = cur.model.elementCount, mappedNow = cur.mappedElements;
      assert(total + f.unmappedElements === curCount, `4D phủ đủ cấu kiện (${total} + ${f.unmappedElements} chưa gắn = ${curCount})`);
      assert(f.wbs.reduce((a, w) => a + w.elementCount, 0) === mappedNow, `tổng cấu kiện theo WBS ${f.wbs.reduce((a, w) => a + w.elementCount, 0)} = ${mappedNow}`);
      if (prj.fixture) assert(f.wbs.find(w => w.id === leaf.id).actualPct === 40, '4D: tiến độ xác nhận 40 %');
      log.ok(`4D (${out.timings.fourDMs} ms): ${JSON.stringify(f.summary)}; chưa gắn ${f.unmappedElements}`);
    });
  }

  // ---- 9. 5D: chi phí trên mô hình
  if (boq) await sim.step(log, '5D: chi phí theo loại IFC / tầng', async () => {
    const t0 = Date.now();
    const c = await pm.get(`/api/projects/${pid}/bim/cost?modelId=${modelId}&groupBy=IFC_TYPE`);
    out.timings.fiveDMs = Date.now() - t0;
    const mappedValue = [...new Map(Object.values(typeLine).filter(Boolean).map(l => [l.id, l])).values()].reduce((a, l) => a + Number(l.amount), 0); // mỗi dòng một lần
    out.fiveD = { allocatedBoq: c.allocated.boqValue, unallocatedBoq: c.unallocated.boqValue, projectBoq: c.projectTotal.boqValue, budget: c.projectTotal.budget,
      committed: c.projectTotal.committed, actual: c.projectTotal.actual, mappedLinesValue: mappedValue, rows: c.rows.map(r => [r.key, r.elementCount, r.boqValue]) };
    if (boq.status === 'APPROVED' || boq.isLocked) {
      // phân bổ = dòng gắn trực tiếp cấu kiện + dòng của BOQ tham chiếu đi qua WBS (cấu kiện gắn WBS theo tầng) → kiểm cân khớp tổng và phần gắn trực tiếp
      assert(near(c.allocated.boqValue + c.unallocated.boqValue, c.projectTotal.boqValue, 1e-9), `5D cân khớp: phân bổ ${c.allocated.boqValue} + chưa phân bổ ${c.unallocated.boqValue} = tổng BOQ ${c.projectTotal.boqValue}`);
      assert(c.allocated.boqValue + 0.01 >= mappedValue, `5D: phân bổ ${c.allocated.boqValue} ≥ dòng gắn trực tiếp ${mappedValue}`);
    } else finding(code, 'DATA', `BOQ thi công trạng thái ${boq.status} – 5D chỉ lấy BOQ đã duyệt`);
    const s = await pm.get(`/api/projects/${pid}/bim/cost?modelId=${modelId}&groupBy=STOREY`);
    assert(s.rows.reduce((a, r) => a + r.elementCount, 0) <= man.elements, '5D theo tầng không vượt số cấu kiện');
    log.ok(`5D (${out.timings.fiveDMs} ms): phân bổ ${fmt(c.allocated.boqValue)} / tổng BOQ dự án ${fmt(c.projectTotal.boqValue)} VND`);
  });

  // ---- 10. góc nhìn + phiên bản 2 (bỏ 1 cột, thêm 1 tầng) – chỉ mô hình ≤ 5000 cấu kiện để tiết kiệm thời gian
  await sim.step(log, 'lưu góc nhìn (qs3)', async () => {
    if (out.viewpointId) return;
    const vp = await qs3.post(`/api/bim/models/${modelId}/viewpoints`, { versionId: out.v1.versionId, name: 'Tổng thể khung (mô phỏng)',
      camera: JSON.stringify({ position: [60, -40, 50], target: [12, 8, 5], up: [0, 0, 1] }), state: null });
    out.viewpointId = vp.id;
  });
  if (man.elements <= 5000 && !out.v2) {
    const file2 = path.join(IFC_DIR, `${code}-v2.ifc`);
    const gen2 = makeIfc({ seed: code, projectName: `${plan.name} (mô phỏng)`, ...scale, storeys: scale.storeys + 1, skip: ['C-1-0-0'] });
    fs.writeFileSync(file2, gen2.text);
    const up2 = await sim.step(log, 'tải IFC v2 (bỏ cột C1.A1, thêm 1 tầng)', () => pm.upload(`/api/bim/models/${modelId}/versions`, { File: ifcFile(file2), ChangeNote: 'v2: bỏ cột C1.A1, thêm tầng mái (mô phỏng)' }));
    if (up2) {
      const r2 = await sim.step(log, 'chờ job phân tích IFC v2', () => waitVersion(pm, modelId, up2.versionNo, 300_000));
      if (r2) {
        out.v2 = { versionId: r2.version.id, versionNo: r2.version.versionNo, elements: r2.version.elementCount };
        await sim.step(log, 'v2: so sánh phiên bản + liên kết bị mất giữ lại (ORPHANED)', async () => {
          assert(r2.version.elementCount === gen2.manifest.elements, `v2 ${r2.version.elementCount} = ${gen2.manifest.elements}`);
          const cmp = await qs3.get(`/api/bim/models/${modelId}/compare?from=${out.v1.versionId}&to=${out.v2.versionId}`);
          const added = gen2.manifest.elements - man.elements + 1;
          out.v2.compare = { added: cmp.added, removed: cmp.removed, changed: cmp.changed, unchanged: cmp.unchanged, mappingsOnRemoved: cmp.mappingsOnRemoved };
          assert(cmp.removed === 1 && cmp.added === added, `so sánh: thêm ${cmp.added} (= ${added}), xóa ${cmp.removed} (= 1)`);
          const orph = await qs3.get(`/api/bim/models/${modelId}/orphans`);
          const lost = orph.filter(o => o.mapping.globalId === els.IFCCOLUMN.find(e => e.tag === 'C1.A1')?.globalId);
          assert(lost.length >= 1 && lost.every(o => o.mapping.status === 'ORPHANED'), `liên kết của C1.A1 thành ORPHANED (nhận ${lost.length})`);
          out.v2.orphans = orph.length;
          // cột mới tầng 4 (thêm) chưa ánh xạ → quantity-check v2: cột giảm 1 cấu kiện
          const qc = await qs3.get(`/api/bim/models/${modelId}/quantity-check`);
          const col = typeLine.IFCCOLUMN && qc.lines.find(l => l.boqItemId === typeLine.IFCCOLUMN.id);
          if (col) assert(col.elementCount === man.byType.IFCCOLUMN - 1, `v2: cột đã ánh xạ còn ${col.elementCount} (= ${man.byType.IFCCOLUMN - 1})`);
          log.ok(`v2: +${cmp.added} / −${cmp.removed} / đổi ${cmp.changed}; ${orph.length} liên kết mất được giữ (không tự gán lại)`);
        });
      }
    }
  }

  // ---- 11. quyền
  await sim.step(log, 'quyền BIM: chỉ huy trưởng / ESG-VIEWER không ánh xạ, không tải IFC; tệp .rvt bị từ chối', async () => {
    const g = els.IFCBEAM?.[0]?.globalId;
    const tgt = typeLine.IFCBEAM?.id;
    const res = {};
    if (g && tgt) {
      res.siteMap = (await sim.as(siteKey).raw('POST', '/api/bim/elements/mappings', { modelId, globalIds: [g], targetType: 'BOQ_ITEM', targetId: tgt, note: null })).status;
      res.esgMap = (await sim.as('esg').raw('POST', '/api/bim/elements/mappings', { modelId, globalIds: [g], targetType: 'BOQ_ITEM', targetId: tgt, note: null })).status;
    }
    const tiny = path.join(IFC_DIR, `${code}-v1.ifc`);
    res.esgUpload = (await sim.as('esg').raw('POST', `/api/bim/models/${modelId}/versions`, undefined, { form: (() => { const f = new FormData(); f.append('File', ifcFile(tiny)); return f; })() })).status;
    res.rvt = (await pm.raw('POST', `/api/bim/models/${modelId}/versions`, undefined, { form: (() => { const f = new FormData(); f.append('File', new File([Buffer.from('not ifc')], 'model.rvt')); return f; })() })).status;
    res.esgView = (await sim.as('esg').raw('GET', `/api/bim/models/${modelId}`)).status;
    out.permissions = res;
    // lần chạy lại không có danh sách cấu kiện (els) → không thử ánh xạ; chỉ kiểm các thao tác đã đo
    assert(['siteMap', 'esgMap', 'esgUpload'].every(k => res[k] === undefined || res[k] === 403), `403 cho chỉ huy trưởng / ESG (nhận ${JSON.stringify(res)})`);
    assert(res.rvt === 400, `.rvt bị từ chối 400 (nhận ${res.rvt})`);
  });

  await sim.updateState(s => { s.projects[code].bim = out; });
  return out;
}

// ============================================================================================ Carbon / ESG
async function carbonPart(code, log) {
  const st = sim.state(); const prj = st.projects[code];
  const plan = planOf(st, code);
  const pid = prj.projectId;
  const esg = sim.as('esg'), siteKey = plan.site ?? 'cht1', kho = sim.as('kho2');
  const out = { ...(prj.carbon ?? {}) };
  out.factorIds ??= {};
  const factor = await sim.step(log, 'danh mục hệ số phát thải có sẵn', () => esg.get('/api/esg/emission-factors'));
  const catalog = await esg.get('/api/esg/catalog');
  const active = (factor ?? []).filter(f => f.status === 'ACTIVE');
  if (!active.some(f => !f.factorCode.startsWith('SIM-'))) {
    finding(code, 'CATALOG', `Danh mục hệ số phát thải của công ty trống (0 hệ số hệ thống, catalog.subTypes = ${catalog.subTypes.length}) – hệ thống không cài sẵn hệ số; dùng hệ số do esg nhập ghi "(mô phỏng)"`);
  }
  const base = { gasBasis: 'CO2E', sourceYear: 2026, versionLabel: 'SIM-2026', region: 'VN', validFrom: '2026-01-01', validTo: null, supersedesId: null };
  const ensureFactor = async (fc, body) => {
    const ex = (await esg.get('/api/esg/emission-factors')).find(f => f.factorCode === fc && f.status === 'ACTIVE');
    if (ex) return ex.id;
    const r = await esg.raw('POST', '/api/esg/emission-factors', { factorCode: fc, ...base, ...body,
      source: '(mô phỏng) Hệ số giả lập cho kiểm thử – KHÔNG phải hệ số công bố', method: body.method ?? 'Dữ liệu hoạt động × hệ số (mô phỏng)', note: '(mô phỏng)' });
    // dự án khác chạy song song vừa tạo cùng mã (vật tư dùng chung) → dùng hệ số đó
    if (r.status === 409 && ['ESG_FACTOR_CODE_EXISTS', 'ESG_FACTOR_OVERLAP'].includes(r.json?.error?.code)) {
      const again = (await esg.get('/api/esg/emission-factors')).find(f => f.factorCode === fc && f.status === 'ACTIVE');
      if (again) return again.id;
    }
    if (r.status >= 300) throw new sim.SimError(r.status, r.json?.error?.code, r.json?.error?.message, 'POST', '/api/esg/emission-factors');
    const d = r.json?.data;
    return d?.factor?.id ?? d?.id;
  };
  await sim.step(log, 'esg nhập hệ số (mô phỏng): điện lưới, diesel', async () => {
    out.factorIds.elec = await ensureFactor('SIM-EF-DIEN', { name: 'Điện lưới (mô phỏng)', activityType: 'ELECTRICITY', subType: 'LUOI_DIEN_SIM', unit: 'KWH', value: 0.68, boundary: 'GRID_AVERAGE' });
    out.factorIds.diesel = await ensureFactor('SIM-EF-DIESEL', { name: 'Dầu diesel đốt tại nguồn (mô phỏng)', activityType: 'FUEL', fuelType: 'DIESEL', unit: 'L', value: 2.7, boundary: 'COMBUSTION' });
  });

  // máy thi công: thủ kho công trường (WAREHOUSE có eqp.equipment.manage) tạo, đặt nhiên liệu, điều về dự án, ghi giờ máy + lít dầu
  if (!out.equipmentId) await sim.step(log, 'máy đào (kho2): tạo, nhiên liệu DIESEL, điều về dự án', async () => {
    const e = await kho.post('/api/equipment', { equipmentCode: null, equipmentName: `Máy đào 1,2 m³ ${prj.projectCode} (mô phỏng)`, equipmentType: 'MACHINE', model: 'SIM-EX120', serialNo: null, plateNo: null,
      ownershipType: 'OWNED', ownerPartnerId: null, purchaseDate: '2025-06-01', purchaseCost: 2_800_000_000, usefulLifeMonths: 96, residualValue: 200_000_000 });
    out.equipmentId = e.id;
    const r = await esg.raw('PUT', `/api/esg/equipment/${e.id}/fuel-type`, { fuelType: 'DIESEL' });
    if (r.status === 403) {
      finding(code, 'ROLE', 'esg (ESG_OFFICER) không khai báo được loại nhiên liệu của máy (PUT /api/esg/equipment/{id}/fuel-type cần eqp.equipment.manage) – thủ kho làm thay');
      await kho.put(`/api/esg/equipment/${e.id}/fuel-type`, { fuelType: 'DIESEL' });
    } else if (r.status >= 300) throw new Error(`fuel-type ${r.status}`);
    await kho.post(`/api/equipment/${e.id}/assign`, { projectId: pid, fromDate: sim.today(-60), dailyRate: 3_500_000, responsibleUserId: st.users[siteKey].id });
  });
  if (out.equipmentId && !out.usageLogged) await sim.step(log, `nhật ký máy: ${siteKey} thử ghi → kho2 ghi 6 ngày (giờ máy + lít dầu)`, async () => {
    const r = await sim.as(siteKey).raw('POST', `/api/equipment/${out.equipmentId}/usage`, { usageDate: sim.today(-30), hours: 8, fuelLiters: 120, operatorName: 'Thợ máy (mô phỏng)', note: null });
    if (r.status === 403) finding(code, 'ROLE', `${siteKey} (SITE_ENGINEER) không ghi được nhật ký giờ máy/nhiên liệu (cần eqp.equipment.manage) – thủ kho ghi thay`);
    let liters = r.status < 300 ? 120 : 0;
    for (let i = 0; i < 6; i++) { await kho.post(`/api/equipment/${out.equipmentId}/usage`, { usageDate: sim.today(-25 + i * 4), hours: 7 + i % 3, fuelLiters: 95 + i * 7, operatorName: 'Thợ máy (mô phỏng)', note: '(mô phỏng)' }); liters += 95 + i * 7; }
    out.usageLogged = true; out.fuelLiters = liters;
  });

  // điện công trường: chỉ huy trưởng nhập theo tháng (ước tính, không cần chứng từ)
  if (!out.elecIds) await sim.step(log, `điện công trường 3 tháng (${siteKey}, ước tính)`, async () => {
    out.elecIds = [];
    const kwh = Math.round(4000 + plan.value / 1e9 * 30);
    for (let m = 3; m >= 1; m--) {
      const r = await sim.as(siteKey).post(`/api/projects/${pid}/carbon-activities`, { activityType: 'ELECTRICITY', scopeHint: 'S2_SITE_ELECTRICITY', activityDate: sim.today(-30 * m + 25),
        periodFrom: sim.today(-30 * m), periodTo: sim.today(-30 * m + 29), quantity: kwh + m * 150, unit: 'KWH', subType: 'LUOI_DIEN_SIM', dataQuality: 'ESTIMATED',
        description: `Điện công trường tháng −${m} (mô phỏng)`, location: 'Công trường' });
      out.elecIds.push(r.activity?.id ?? r.id);
    }
  });

  // đồng bộ chứng từ ERP (xuất kho, giao thẳng, nhật ký máy)
  const sync = await sim.step(log, 'đồng bộ chứng từ ERP → hoạt động carbon (esg)', () => esg.post(`/api/projects/${pid}/carbon-sync`));
  if (sync) { out.sync = sync; log.ok(`sync: +${sync.added} / sửa ${sync.updated} / hủy ${sync.voided}; tính ${sync.calculated}, chưa tính ${sync.notCalculated}`); }

  // vật tư thiếu hệ số → esg nhập hệ số (mô phỏng) theo vật tư rồi tính lại
  await sim.step(log, 'vật tư thiếu hệ số → esg nhập hệ số vật tư (mô phỏng)', async () => {
    const d = await esg.get(`/api/projects/${pid}/sustainability-dashboard`);
    const miss = (d.missingFactors ?? []).filter(m => m.activityType === 'MATERIAL');
    out.missingMaterialGroups = miss.length;
    // giá trị (mô phỏng) theo kg rồi đổi theo đơn vị của vật tư
    const perKg = name => (/thép|sắt|steel/i.test(name) ? 1.9 : /xi măng|cement/i.test(name) ? 0.9 : /gạch/i.test(name) ? 0.24 : /cát|đá/i.test(name) ? 0.005 : /cáp|dây điện/i.test(name) ? 3.5 : 0.5);
    const val = (name, unit) => unit === 'KG' ? perKg(name) : unit === 'TAN' ? perKg(name) * 1000
      : unit === 'M3' ? (/bê tông|concrete/i.test(name) ? 320 : /cát|đá/i.test(name) ? 8 : 100) : unit === 'M' ? (/cáp|dây/i.test(name) ? 0.3 : 5) : 1;
    out.materialFactors ??= {};
    for (const m of miss) {
      const mid = Number(String(m.key).split(':').pop());
      if (!Number.isFinite(mid)) { finding(code, 'DATA', `khóa nhóm thiếu hệ số không nhận ra: ${m.key}`); continue; }
      out.materialFactors[mid] = await ensureFactor(`SIM-EF-M${mid}`, { name: `${m.keyName} (mô phỏng)`.slice(0, 200), activityType: 'MATERIAL', materialId: mid, unit: m.unit,
        value: val(m.keyName, m.unit), boundary: 'CRADLE_TO_GATE' });
    }
    if (miss.length) {
      const after = await esg.get(`/api/projects/${pid}/sustainability-dashboard`);
      const left = (after.missingFactors ?? []).filter(m => m.activityType === 'MATERIAL');
      assert(left.length === 0, `sau khi nhập hệ số vẫn thiếu ${left.length} nhóm: ${left.map(l => l.keyName).join('; ')}`);
      log.ok(`nhập ${miss.length} hệ số vật tư (mô phỏng) → bản ghi vật tư được tính lại`);
    }
    if (!miss.length && !(sync?.added)) finding(code, 'DATA', 'Không có hoạt động vật tư nào từ xuất kho / giao thẳng cho dự án (phase 06 chưa có dữ liệu cho dự án này)');
  });

  // xác minh: bản ghi đo đếm cần chứng từ → chỉ huy trưởng đính kèm biên bản chốt công tơ, esg (không phải người lập) xác minh;
  // hệ số: người nhập không tự xác minh (công ty chỉ có 1 ESG_OFFICER)
  await sim.step(log, 'xác minh: chứng từ công tơ (chỉ huy trưởng) → esg xác minh bản ghi; esg không tự xác minh hệ số', async () => {
    const self = await esg.raw('POST', `/api/esg/emission-factors/${out.factorIds.elec}/verify`, { documentId: null, note: '(mô phỏng)' });
    out.selfVerify = { status: self.status, code: self.json?.error?.code };
    if (self.status === 422 && self.json?.error?.code === 'ESG_SELF_VERIFY')
      finding(code, 'ROLE', 'Hệ số do esg nhập không ai xác minh được: esg.data.verify chỉ có ở ESG_OFFICER và công ty chỉ có 1 người ESG → hệ số mãi "Chưa xác minh"');
    if (out.verifiedIds?.length) return;
    const cht = sim.as(siteKey);
    const id = out.elecIds[0];
    const det = await cht.get(`/api/carbon-activities/${id}`);
    const a = det.activity;
    if (!a.documentId) {
      const f = new FormData();
      f.append('File', new File([Buffer.from('%PDF-1.4\n1 0 obj<<>>endobj\ntrailer<<>>\n%%EOF\n')], `Bien-ban-chot-cong-to-${code}.pdf`, { type: 'application/pdf' }));
      f.append('Title', `Biên bản chốt chỉ số công tơ ${prj.projectCode} (mô phỏng)`); f.append('Category', 'OTHER'); f.append('ProjectId', String(pid));
      const doc = await cht.post('/api/documents', undefined, { form: f });
      await cht.put(`/api/carbon-activities/${id}`, { activityType: a.activityType, scopeHint: 'S2_SITE_ELECTRICITY', activityDate: a.activityDate, periodFrom: a.periodFrom, periodTo: a.periodTo,
        quantity: a.quantity, unit: a.unit, hours: null, equipmentId: null, partnerId: null, fuelType: null, subType: a.subType, wbsItemId: null, location: a.location,
        description: a.description, documentId: doc.id, dataQuality: 'MEASURED' });
    }
    const rec = await esg.raw('POST', `/api/carbon-activities/${id}/verify`, { note: 'Đối chiếu biên bản chốt công tơ (mô phỏng)' });
    out.activityVerify = { status: rec.status, code: rec.json?.error?.code };
    if (rec.status >= 300) throw new Error(`esg xác minh bản ghi do ${siteKey} lập → ${rec.status} ${rec.json?.error?.code} ${rec.json?.error?.message}`);
    out.verifiedIds = [id];
    const after = await esg.get(`/api/carbon-activities/${id}`);
    assert(after.activity.verificationStatus === 'VERIFIED', 'bản ghi VERIFIED');
    const edit = await cht.raw('PUT', `/api/carbon-activities/${id}`, { activityType: 'ELECTRICITY', activityDate: a.activityDate, quantity: 1, unit: 'KWH', subType: a.subType, dataQuality: 'ESTIMATED' });
    assert(edit.status === 409 || edit.status === 422, `bản ghi đã xác minh không sửa được (nhận ${edit.status})`);
  });

  // dashboard: tổng phát thải = tổng các bản ghi đã tính
  await sim.step(log, 'dashboard phát thải dự án = tổng bản ghi', async () => {
    // bộ tính định kỳ có thể tính thêm bản ghi giữa hai lần đọc → đọc dashboard trước và sau danh sách, chỉ so khi hai lần như nhau
    let acts, d;
    for (let attempt = 0; attempt < 5; attempt++) {
      const before = await esg.get(`/api/projects/${pid}/sustainability-dashboard`);
      acts = [];
      for (let page = 1; ; page++) { const r = await esg.get(`/api/projects/${pid}/carbon-activities?pageSize=200&page=${page}`); acts.push(...r.items); if (acts.length >= r.total || !r.items.length) break; }
      d = await esg.get(`/api/projects/${pid}/sustainability-dashboard`);
      if (before.totalKg === d.totalKg) break;
      await new Promise(res => setTimeout(res, 2000));
    }
    const calc = acts.filter(a => a.status !== 'VOIDED' && a.calcStatus === 'CALCULATED');
    const sum = calc.reduce((a, x) => a + Number(x.emissionKg), 0);
    out.activities = acts.length; out.calculated = calc.length; out.totalKg = d.totalKg;
    out.byScope = d.byScope; out.bySource = Object.entries(acts.reduce((m, a) => (m[a.sourceType] = (m[a.sourceType] ?? 0) + 1, m), {}));
    assert(near(d.totalKg, sum, 1e-6), `tổng dashboard ${d.totalKg} = Σ bản ghi đã tính ${sum}`);
    // mỗi bản ghi: phát thải = khối lượng × hệ số (khi cùng đơn vị với hệ số)
    const factors = new Map((await esg.get('/api/esg/emission-factors')).map(f => [f.id, f]));
    let checked = 0;
    for (const a of calc) {
      const f = factors.get(a.factorId);
      if (!f || f.unit !== a.unit) continue;
      assert(near(a.emissionKg, a.quantity * f.value, 1e-6), `${a.recordNo}: ${a.emissionKg} = ${a.quantity} ${a.unit} × ${f.value}`);
      checked++;
    }
    out.checkedRecords = checked;
    const fuel = calc.filter(a => a.activityType === 'FUEL').reduce((a, x) => a + Number(x.quantity), 0);
    if (out.fuelLiters) assert(near(fuel, out.fuelLiters, 1e-9), `lít dầu đã tính ${fuel} = nhật ký máy ${out.fuelLiters}`);
    const fuelKg = calc.filter(a => a.activityType === 'FUEL').reduce((a, x) => a + Number(x.emissionKg), 0);
    if (fuel) assert(near(fuelKg, fuel * 2.7, 1e-6), `phát thải dầu ${fuelKg} = ${fuel} L × 2,7`);
    log.ok(`phát thải dự án: ${fmt(d.totalKg)} kg CO2e từ ${calc.length}/${acts.length} bản ghi; nguồn ${JSON.stringify(out.bySource)}`);
  });
  await sim.step(log, 'dashboard ESG công ty + báo cáo ESG nháp (esg)', async () => {
    const all = await esg.get('/api/esg/dashboard');
    const mine = all.byProject?.find(p => p.id === pid);
    assert(!mine || near(mine.emissionKg, out.totalKg, 1e-6), `dashboard công ty dự án ${mine?.emissionKg} = ${out.totalKg}`);
    if (!out.reportId) {
      const r = await esg.post('/api/esg/reports', { title: `Báo cáo phát thải ${prj.projectCode} 2026 (mô phỏng)`, projectId: pid, periodFrom: '2026-01-01', periodTo: '2026-12-31' });
      out.reportId = r.header?.id ?? r.id;
    }
    const rep = await esg.get(`/api/esg/reports/${out.reportId}`);
    assert(/NHÁP|nháp|DRAFT/i.test(JSON.stringify(rep.content.status) + rep.content.disclaimer), 'báo cáo ghi rõ bản nháp');
  });
  await sim.step(log, 'quyền ESG: VIEWER-ESG không sửa dữ liệu ngoài ESG; chỉ huy trưởng không nhập hệ số', async () => {
    const r = {
      cht_factor: (await sim.as(siteKey).raw('POST', '/api/esg/emission-factors', { factorCode: 'X-NOPE', name: 'x', activityType: 'ELECTRICITY', subType: 'X', unit: 'KWH', value: 1, ...base, source: 'x', method: 'x', boundary: 'OTHER' })).status,
      gd_activity: (await sim.as('gd').raw('POST', `/api/projects/${pid}/carbon-activities`, { activityType: 'ELECTRICITY', activityDate: sim.today(-1), quantity: 1, unit: 'KWH', subType: 'LUOI_DIEN_SIM', dataQuality: 'ESTIMATED' })).status,
    };
    out.permissions = r;
    assert(r.cht_factor === 403 && r.gd_activity === 403, `403 (nhận ${JSON.stringify(r)})`);
  });
  await sim.updateState(s => { s.projects[code].carbon = out; });
  return out;
}

// ============================================================================================ Benchmark + Report Studio + intelligence + cashflow
async function reportsPart(code, log, bim) {
  const st = sim.state(); const prj = st.projects[code];
  const plan = planOf(st, code);
  const pid = prj.projectId, pcode = prj.projectCode;
  const gd = sim.as('gd'), pm = sim.as(plan.pm ?? 'gdda1'), esg = sim.as('esg');
  const out = { ...(prj.reports ?? {}) };

  // ---- benchmark
  await sim.step(log, 'benchmark: GĐ dự án cập nhật hồ sơ so sánh (diện tích sàn từ mô hình)', async () => {
    const gfa = bim?.scale ? Math.round((bim.scale.nx * 8) * (bim.scale.ny * 8) * bim.scale.storeys) : null;
    await pm.put(`/api/projects/${pid}/benchmark-profile`, { grossFloorArea: gfa, floorsAbove: bim?.scale?.storeys ?? null, floorsBelow: 0, region: 'SOUTH', province: 'Bình Dương',
      deliveryMethod: 'GENERAL_CONTRACTOR', benchmarkExcluded: false, benchmarkExcludedReason: null });
    const p = await gd.get(`/api/projects/${pid}/benchmark-profile`);
    out.benchmarkProfile = { gfa: p.project.grossFloorArea, floors: p.project.floorsAbove, areaBand: p.areaBand, valueBand: p.valueBand, comparable: p.comparable, missing: p.missing };
    assert(p.comparable, `hồ sơ đủ để so sánh (thiếu: ${p.missing})`);
  });
  await sim.step(log, 'benchmark: đồng ý chia sẻ dữ liệu (TGĐ)', async () => {
    const c = await gd.get('/api/benchmark/consent');
    const r = await gd.raw('PUT', '/api/benchmark/consent', { decisions: [{ category: 'COST', granted: true }], policyVersion: c.policyVersion, note: 'Đồng ý chia sẻ ẩn danh (mô phỏng)', acceptPolicy: true });
    out.consent = { status: r.status, before: c.categories?.map(x => `${x.category}:${x.decision}`) };
    if (r.status === 403) finding(code, 'ROLE', 'Không vai trò nghiệp vụ nào có bmk.consent.manage / bmk.benchmark.manage: TGĐ (gd) không ghi nhận được đồng ý chia sẻ benchmark, không lưu được báo cáo so sánh, không tính lại bộ dữ liệu – chỉ admin làm được');
    else if (r.status >= 300) throw new Error(`consent ${r.status} ${r.json?.error?.code} ${r.json?.error?.message}`);
  });
  await sim.step(log, 'benchmark: tính bộ dữ liệu (TGĐ → nếu 403: admin thiết lập)', async () => {
    const r = await gd.raw('POST', '/api/benchmark/datasets');
    out.datasetByGd = r.status;
    if (r.status === 403) {
      finding(code, 'ROLE', 'TGĐ không tính được bộ dữ liệu benchmark (POST /api/benchmark/datasets cần bmk.benchmark.manage, không vai trò nào có) → so sánh dự án báo "Chưa có bộ dữ liệu benchmark của doanh nghiệp" cho tới khi admin tính');
      const d = await sim.as('admin').post('/api/benchmark/datasets');
      out.datasetId = d.id ?? d.dataSet?.id;
      log.ok('admin tính bộ dữ liệu benchmark (thiết lập hệ thống)');
    } else if (r.status >= 300) throw new Error(`datasets ${r.status} ${r.json?.error?.message}`);
  });
  await sim.step(log, 'benchmark: so sánh dự án (TGĐ) + lưu báo cáo so sánh', async () => {
    const b = await gd.get(`/api/projects/${pid}/benchmark`);
    const rows = b.comparison?.metrics ?? b.comparison?.rows ?? [];
    out.benchmark = { comparable: !!b.comparison, reason: b.notComparableReason, metrics: rows.length,
      insufficient: rows.filter(r => r.sufficient === false).length, industryNoConsent: rows.filter(r => r.industry?.status === 'NO_CONSENT').length,
      candidates: b.comparison?.candidateProjects, canSeeCost: b.canSeeCost };
    assert(b.comparison, `có kết quả so sánh (lý do: ${b.notComparableReason})`);
    const prof = await gd.get(`/api/projects/${pid}/benchmark-profile`);
    const crit = await gd.post('/api/benchmark/compare', { projectId: null, projectTypeCode: prof.project.projectTypeCode, areaBand: prof.areaBand, valueBand: null, region: 'SOUTH', metrics: null });
    out.benchmark.criteria = { candidates: crit.candidateProjects, metrics: crit.metrics?.length };
    const gdProfile = await gd.raw('PUT', `/api/projects/${pid}/benchmark-profile`, { grossFloorArea: 1, floorsAbove: null, floorsBelow: null, region: null, province: null, deliveryMethod: null, benchmarkExcluded: false, benchmarkExcludedReason: null });
    out.benchmark.gdProfileStatus = gdProfile.status;
    const risk = await gd.get('/api/benchmark/cost-risk');
    out.benchmark.costRisk = { checked: risk.checkedProjects ?? risk.projects?.length ?? null };
    const s = await gd.raw('POST', '/api/benchmark/comparisons', { title: `So sánh ${pcode} (mô phỏng)`, criteria: { projectId: pid } });
    out.benchmark.saveStatus = s.status;
    const v = await esg.raw('POST', '/api/benchmark/comparisons', { title: 'x', criteria: { projectId: pid } });
    assert(v.status === 403, `esg/VIEWER không lưu so sánh (nhận ${v.status})`);
    log.ok(`benchmark ${rows.length} chỉ số (${out.benchmark.insufficient} không đủ mẫu); lưu so sánh TGĐ → ${s.status}`);
  });

  // ---- Report Studio: báo cáo + dashboard cho TGĐ
  if (!out.studioReportId) await sim.step(log, 'Report Studio: TGĐ tạo báo cáo điều hành', async () => {
    const r = await gd.post('/api/studio/reports', { reportName: `Báo cáo điều hành dự án ${pcode} (mô phỏng)`, description: 'Doanh thu HĐ, cam kết, thực chi, lãi gộp theo dự án', definition: {
      sections: [
        { id: 'k', type: 'KPI', title: 'Tổng quan', measures: ['CONTRACT_REVENUE_VALUE', 'COST_COMMITTED', 'COST_ACTUAL', 'BUDGET_APPROVED'] },
        { id: 't', type: 'TABLE', title: 'Theo dự án', measures: ['CONTRACT_REVENUE_VALUE', 'BUDGET_APPROVED', 'COST_COMMITTED', 'COST_ACTUAL'], dimensions: [{ dimension: 'PROJECT' }], showTotals: true },
      ],
      filters: [{ dimension: 'PROJECT', op: 'IN', values: [pcode] }],
    } });
    out.studioReportId = r.id;
  });
  if (out.studioReportId) await sim.step(log, 'Report Studio: chạy báo cáo', async () => {
    const r = await gd.post(`/api/studio/reports/${out.studioReportId}/run`, {});
    const txt = JSON.stringify(r);
    out.reportRun = { sections: (r.sections ?? []).length, denied: (r.sections ?? []).filter(s => s.denied).length };
    assert(txt.includes(pcode), 'kết quả có mã dự án');
  });
  if (!out.dashboardId) await sim.step(log, 'dashboard CEO từ mẫu (TGĐ)', async () => {
    const r = await gd.post('/api/studio/dashboards/from-template', { templateCode: 'CEO', dashboardName: `Điều hành CEO – Hưng Thịnh ${code} (mô phỏng)` });
    out.dashboardId = r.dashboard.id; out.dashboardOmitted = r.omitted;
  });
  if (out.dashboardId) await sim.step(log, 'chạy dashboard CEO', async () => {
    const r = await gd.post(`/api/studio/dashboards/${out.dashboardId}/run`, {});
    out.dashboardRun = r.widgets.map(w => ({ id: w.id, type: w.type, error: w.error, denied: w.denied }));
    const bad = r.widgets.filter(w => w.error);
    assert(!bad.length, `widget lỗi: ${bad.map(w => `${w.title}: ${w.error}`).join('; ')}`);
  });

  // ---- xuất Excel (job nền)
  await sim.step(log, 'xuất Excel báo cáo (job nền) + tải về', async () => {
    const j = await gd.post(`/api/studio/reports/${out.studioReportId}/exports`, { format: 'XLSX' });
    let job = j;
    for (let i = 0; i < 90 && !['DONE', 'FAILED', 'DENIED'].includes(job.status); i++) { await sim.sleep(2000); job = await gd.get(`/api/studio/exports/${j.id}`); }
    assert(job.status === 'DONE', `xuất ${job.status} ${job.message ?? ''}`);
    const r = await gd.raw('GET', `/api/studio/exports/${j.id}/download`);
    assert(r.status === 200 && r.bin && r.bin.subarray(0, 2).toString() === 'PK', `tải tệp xlsx (nhận ${r.status}, ${r.bin?.length} B)`);
    const f = path.join(process.env.SIM_OUT ? path.resolve(process.env.SIM_OUT) : path.join(__dirname, '..', 'out'), `09-${code}-bao-cao.xlsx`);
    fs.writeFileSync(f, r.bin);
    out.exportJobId = j.id; out.exportBytes = r.bin.length;
    const other = await esg.raw('GET', `/api/studio/exports/${j.id}/download`);
    assert(other.status === 404 || other.status === 403, `người khác không tải được tệp của TGĐ (nhận ${other.status})`);
  });

  // ---- lịch gửi
  await sim.step(log, 'lịch gửi báo cáo hằng tuần (TGĐ → TGĐ, Phó TGĐ, KTT) + gửi ngay', async () => {
    const U = k => st.users[k].id;
    if (!out.shared) {
      await gd.put(`/api/studio/reports/${out.studioReportId}/shares`, ['pgd', 'ktt'].map(k => ({ userId: U(k), roleId: null, canEdit: false })));
      out.shared = ['pgd', 'ktt'];
    }
    if (!out.scheduleId) {
      const s = await gd.post('/api/studio/schedules', { reportId: out.studioReportId, scheduleName: `Giao ban thứ Hai ${pcode} (mô phỏng)`, format: 'XLSX', templateId: null, parameters: null,
        frequency: 'WEEKLY', timeOfDay: '07:15', dayOfWeek: 1, dayOfMonth: null, recipientUserIds: [U('gd'), U('pgd'), U('ktt')], deliverEmail: false, isActive: true });
      out.scheduleId = s.id;
    }
    await gd.post(`/api/studio/schedules/${out.scheduleId}/run`);
    let runs = [];
    for (let i = 0; i < 75; i++) { runs = await gd.get(`/api/studio/schedules/${out.scheduleId}/runs`); if (runs[0] && runs[0].status !== 'RUNNING' && runs[0].status !== 'QUEUED') break; await sim.sleep(2000); }
    out.scheduleRun = runs[0] && { status: runs[0].status, delivered: runs[0].delivered, denied: runs[0].denied, failed: runs[0].failed, jobs: runs[0].jobs.map(j => `${j.fullName}:${j.status}`) };
    assert(runs[0] && runs[0].failed === 0 && runs[0].delivered + runs[0].denied === 3, `lượt gửi: ${JSON.stringify(out.scheduleRun)}`);
    if (runs[0].denied) finding(code, 'ROLE', `Lịch gửi: ${runs[0].denied} người nhận bị DENIED (không có quyền xem báo cáo/dữ liệu): ${out.scheduleRun.jobs.join(', ')}`);
  });

  // ---- trung tâm thông tin hợp nhất
  await sim.step(log, 'trung tâm thông tin hợp nhất: CEO 360, tổng quan + rủi ro dự án, câu lệnh', async () => {
    const ceo = await gd.get('/api/intelligence/ceo');
    await pm.post(`/api/intelligence/projects/${pid}/risk/refresh`);
    const ov = await gd.get(`/api/intelligence/projects/${pid}/overview`);
    const risk = await gd.get(`/api/intelligence/projects/${pid}/risk`);
    const cmd = await gd.post('/api/intelligence/command', { text: `Tình hình dự án ${pcode}`, projectId: null });
    out.intelligence = { ceoSections: ceo.sections?.length, risk: risk.overallLevel, factors: risk.factors?.length, command: { intent: cmd.intent, outcome: cmd.outcome } };
    assert(cmd.outcome !== 'ERROR', `câu lệnh không lỗi (${cmd.outcome}: ${cmd.message})`);
    assert(risk.factors.every(f => f.source && f.asOf), 'mỗi yếu tố rủi ro có nguồn và thời điểm');
  });

  // ---- dòng tiền
  await sim.step(log, 'dòng tiền: dự báo 90 ngày công ty + dự án; KT nhập khoản chi dự kiến (nếu chưa có)', async () => {
    const items = await sim.as('kt1').get(`/api/cashflow/items?projectId=${pid}&pageSize=50`);
    if (!items.total) await sim.as('kt1').post('/api/cashflow/items', { projectId: pid, direction: 'OUT', category: 'EQUIPMENT', description: `Thuê cẩu tháp ${pcode} (mô phỏng)`,
      amount: Math.round(plan.value * 0.0008), startDate: sim.today(10), recurrence: 'MONTHLY', endDate: sim.today(190) });
    const cf = await gd.get('/api/cashflow?horizonDays=90');
    const pcf = await gd.get(`/api/projects/${pid}/cashflow?horizonDays=90`);
    out.cashflow = { companyLines: cf.lines?.length, gaps: cf.dataGaps?.length, projectLines: pcf.lines?.length };
    const denied = await esg.raw('POST', '/api/cashflow/items', { projectId: pid, direction: 'OUT', category: 'TAX', description: 'x', amount: 1, startDate: sim.today(3) });
    assert(denied.status === 403, `esg không nhập dòng tiền (nhận ${denied.status})`);
  });

  // ---- quyền esg/VIEWER trên báo cáo
  await sim.step(log, 'quyền esg (ESG_OFFICER+VIEWER): không tạo báo cáo/dashboard, không sửa báo cáo của TGĐ', async () => {
    const r = {
      createReport: (await esg.raw('POST', '/api/studio/reports', { reportName: 'x', definition: { sections: [{ id: 'k', type: 'KPI', measures: ['COST_COMMITTED'] }] } })).status,
      createDashboard: (await esg.raw('POST', '/api/studio/dashboards/from-template', { templateCode: 'CEO' })).status,
      getReport: (await esg.raw('GET', `/api/studio/reports/${out.studioReportId}`)).status,
      runReport: (await esg.raw('POST', `/api/studio/reports/${out.studioReportId}/run`, {})).status,
      ceo: (await esg.raw('GET', '/api/intelligence/ceo')).status,
      sensitiveQuery: (await esg.raw('POST', '/api/studio/query', { measures: ['GROSS_PROFIT'] })).status,
    };
    out.esgPermissions = r;
    assert(r.createReport === 403 && r.createDashboard === 403, `esg không tạo được (nhận ${JSON.stringify(r)})`);
    assert(r.getReport === 404 || r.getReport === 403, `esg không mở báo cáo chưa chia sẻ (nhận ${r.getReport})`);
    if (r.sensitiveQuery < 300) finding(code, 'ROLE', 'esg (do có vai trò VIEWER) truy vấn được lãi gộp (GROSS_PROFIT) và dữ liệu nhạy cảm: VIEWER có rpt.sensitive.view, fin.profit.view, fin.gl.view, pay.bank.view – rộng hơn nhu cầu của cán bộ ESG');
  });
  await sim.updateState(s => { s.projects[code].reports = out; });
  return out;
}

module.exports = {
  key: '09-bim-carbon-baocao',
  needs: ['04-dutoan-thicong', '06-vattu-muahang-kho', '07-thicong-nghiemthu'],
  async run(code, log) {
    let prj = sim.state().projects[code] ?? {};
    if (!prj.projectId && code.startsWith('DEV_')) await setupFixture(code, log);
    prj = sim.state().projects[code];
    if (!prj.projectId) throw new Error(`state.projects.${code}.projectId chưa có (phase 03)`);
    const parts = (process.env.SIM09_PARTS || 'bim,carbon,reports').split(',');
    let bim = prj.bim;
    if (parts.includes('bim')) bim = await sim.step(log, '== BIM', () => bimPart(code, log)) ?? sim.state().projects[code].bim;
    if (parts.includes('carbon')) await sim.step(log, '== Carbon', () => carbonPart(code, log));
    if (parts.includes('reports')) await sim.step(log, '== Báo cáo', () => reportsPart(code, log, bim));
  },
};
