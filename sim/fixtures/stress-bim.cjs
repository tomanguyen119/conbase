/*
 * Thử tải BIM lớn (không thuộc luồng nghiệp vụ): (1) phiên bản 2 của mô hình DEV_bimL (bỏ 1 cột) → kiểm mang liên kết sang 22.410 liên kết;
 * (2) mô hình rất lớn ~53.000 cấu kiện (60 tầng, lưới 16×12) trên dự án DEV_bimL. Ghi thời gian vào sim/out/stress-bim.json.
 *   node sim/fixtures/stress-bim.cjs
 */
const fs = require('fs'); const path = require('path');
const sim = require('../lib.cjs'); const { makeIfc } = require('./make-ifc.cjs');
const out = {}; const DIR = path.join(__dirname, 'ifc');
const file = (p, t) => (fs.writeFileSync(p, t), new File([fs.readFileSync(p)], path.basename(p)));
async function wait(c, modelId, no, ms) {
  const t0 = Date.now();
  for (;;) {
    const d = await c.get(`/api/bim/models/${modelId}`); const v = d.versions.find(x => x.versionNo === no);
    if (v?.status === 'READY' || v?.status === 'FAILED') return { v, ms: Date.now() - t0 };
    if (Date.now() - t0 > ms) return { v, ms: Date.now() - t0, timeout: true };
    await sim.sleep(3000);
  }
}
(async () => {
  const prj = sim.state().projects.DEV_bimL; const pm = sim.as('gdda2'), qs3 = sim.as('qs3');
  const modelId = prj.bim.modelId;
  // (1) v2: bỏ cột C-1-0-0
  const g2 = makeIfc({ seed: 'DEV_bimL', projectName: 'Tháp khách sạn 45 tầng (DEV fixture BIM lớn) (mô phỏng)', ...prj.bim.scale, skip: ['C-1-0-0'] });
  let t0 = Date.now();
  const v2 = await pm.upload(`/api/bim/models/${modelId}/versions`, { File: file(path.join(DIR, 'DEV_bimL-v2.ifc'), g2.text), ChangeNote: 'v2 bỏ 1 cột (mô phỏng)' });
  out.v2UploadMs = Date.now() - t0;
  const r2 = await wait(pm, modelId, v2.versionNo, 1_800_000);
  out.v2 = { status: r2.v.status, ms: r2.ms, elements: r2.v.elementCount, expected: g2.manifest.elements, error: r2.v.error, stage: r2.v.jobStage };
  if (r2.v.status === 'READY') {
    t0 = Date.now();
    const cmp = await qs3.get(`/api/bim/models/${modelId}/compare?from=${prj.bim.v1.versionId}&to=${r2.v.id}`);
    out.compare = { ms: Date.now() - t0, added: cmp.added, removed: cmp.removed, changed: cmp.changed, unchanged: cmp.unchanged, mappingsOnRemoved: cmp.mappingsOnRemoved };
    const act = await qs3.get(`/api/projects/${prj.projectId}/bim/mappings?modelId=${modelId}&status=ACTIVE&pageSize=1`);
    const orph = await qs3.get(`/api/bim/models/${modelId}/orphans`);
    out.carry = { active: act.total, orphans: orph.length };
    t0 = Date.now(); const f = await pm.get(`/api/projects/${prj.projectId}/bim/progress?modelId=${modelId}`); out.fourDMs = Date.now() - t0; out.fourDBytes = JSON.stringify(f).length;
    t0 = Date.now(); await pm.get(`/api/projects/${prj.projectId}/bim/cost?modelId=${modelId}&groupBy=ELEMENT`); out.fiveDElementMs = Date.now() - t0;
  }
  console.log(JSON.stringify(out));
  // (2) mô hình ~53k cấu kiện
  const big = makeIfc({ seed: 'DEV_bimXL', projectName: 'Tổ hợp siêu lớn (mô phỏng)', storeys: 60, nx: 16, ny: 12 });
  out.xl = { elements: big.manifest.elements, entities: big.manifest.entities, mb: +(big.manifest.bytes / 1048576).toFixed(1) };
  let m = (await pm.get(`/api/projects/${prj.projectId}/bim/models?pageSize=50`)).items.find(x => x.modelCode === 'XL-DEV');
  m ??= await pm.post(`/api/projects/${prj.projectId}/bim/models`, { modelCode: 'XL-DEV', modelName: 'Tổ hợp siêu lớn 60 tầng (mô phỏng)', discipline: 'COORDINATION', description: 'Thử tải (mô phỏng)' });
  t0 = Date.now();
  const vx = await pm.upload(`/api/bim/models/${m.id}/versions`, { File: file(path.join(DIR, 'DEV_bimXL.ifc'), big.text), ChangeNote: 'thử tải' });
  out.xl.uploadMs = Date.now() - t0;
  const rx = await wait(pm, m.id, vx.versionNo, 2_400_000);
  Object.assign(out.xl, { status: rx.v.status, parseMs: rx.ms, parsed: rx.v.elementCount, error: rx.v.error, timeout: rx.timeout ?? false });
  if (rx.v.status === 'READY') {
    const d = await qs3.get(`/api/bim/models/${m.id}`);
    out.xl.typesOk = Object.entries(big.manifest.byType).every(([t, n]) => d.types.find(x => x.ifcType === t)?.count === n);
    t0 = Date.now(); const e = await qs3.get(`/api/bim/models/${m.id}/elements?ifcType=IFCSLAB&pageSize=200&page=50`); out.xl.pageMs = Date.now() - t0; out.xl.slabTotal = e.total;
    t0 = Date.now(); const fr = await pm.raw('GET', `/api/bim/models/${m.id}/versions/${rx.v.id}/file`); out.xl.downloadMs = Date.now() - t0; out.xl.downloadStatus = fr.status; out.xl.downloadBytes = fr.bin?.length;
  }
  fs.writeFileSync(path.join(__dirname, '..', 'out', 'stress-bim.json'), JSON.stringify(out, null, 2));
  console.log(JSON.stringify(out));
})().catch(e => { console.error(e); process.exit(1); });
