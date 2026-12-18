/*
 * Chạy phase mô phỏng.
 *   node sim/run.cjs <phaseKey> <code>            một phase, một dự án (vd. node sim/run.cjs 06-vattu-muahang-kho P03)
 *   node sim/run.cjs all <code,code,...|all>       mọi phase theo thứ tự cho các dự án (dự án chạy song song, phase tuần tự)
 */
const fs = require('fs');
const path = require('path');
const sim = require('./lib.cjs');

const dir = path.join(__dirname, 'phases');
const phases = () => fs.readdirSync(dir).filter(f => /^\d\d-.*\.cjs$/.test(f)).sort().map(f => require(path.join(dir, f)));

async function runOne(phase, code) {
  const log = sim.logger(`${phase.key}-${code}`);
  const t0 = Date.now();
  try { await phase.run(code, log); console.log(`== ${phase.key} ${code} xong (${((Date.now() - t0) / 1000).toFixed(1)}s)`); return true; }
  catch (e) { log.fail(`PHASE ${phase.key} dừng`, e); console.log(`== ${phase.key} ${code} DỪNG: ${e.message}`); return false; }
}

(async () => {
  const [, , key, codesArg] = process.argv;
  if (!key || !codesArg) { console.log('node sim/run.cjs <phaseKey|all> <code|all>'); process.exit(2); }
  const st = sim.state();
  const codes = codesArg === 'all' ? st.projectPlan.map(p => p.code) : codesArg.split(',');
  for (const c of codes) await sim.updateState(s => { s.projects[c] ??= {}; });
  if (key === 'all') {
    const results = await Promise.all(codes.map(async c => {
      for (const ph of phases()) if (!(await runOne(ph, c))) return { c, stoppedAt: ph.key };
      return { c, stoppedAt: null };
    }));
    console.table(results);
  } else {
    const ph = phases().find(p => p.key === key);
    if (!ph) { console.log(`không có phase ${key}`); process.exit(2); }
    for (const c of codes) await runOne(ph, c);
  }
})().catch(e => { console.error(e); process.exit(1); });
