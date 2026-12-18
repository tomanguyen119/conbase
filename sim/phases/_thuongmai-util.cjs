/*
 * Tiện ích riêng của phase 01/03 (agent "thuongmai") – không phải phase (run.cjs chỉ nạp file NN-*.cjs).
 * Lý do: sim/lib.cjs đọc state.json không khóa (sim.state(), cid() trong mỗi request, keyOfUserId) trong khi saveState ghi đè không nguyên tử;
 * khi nhiều agent chạy song song, đọc trúng lúc file đang ghi dở → "Unexpected end of JSON input". Ở đây: đọc state dưới cùng khóa với
 * updateState, và bọc sim.step để thử lại lỗi đọc state (lỗi xảy ra trước khi request được gửi nên thử lại an toàn).
 */
const fs = require('fs');
const path = require('path');
const sim = require('../lib.cjs');

const STATE = process.env.SIM_STATE ? path.resolve(process.env.SIM_STATE) : path.join(__dirname, '..', 'state.json');
const LOCK = STATE + '.lock';
const syncSleep = ms => Atomics.wait(new Int32Array(new SharedArrayBuffer(4)), 0, 0, ms);
const isStateRace = e => !e?.status && /Unexpected end of JSON input|in JSON at position|Unexpected token|Unterminated string/.test(String(e?.message ?? e));

/** Đọc state.json dưới khóa thư mục (giống updateState), thử lại nếu vẫn đọc trúng lúc ghi dở. */
function readState() {
  for (let i = 0; ; i++) {
    let locked = false;
    try { fs.mkdirSync(LOCK); locked = true; } catch { if (i < 400) { syncSleep(25); continue; } }
    try { return JSON.parse(fs.readFileSync(STATE, 'utf8')); }
    catch (e) { if (!isStateRace(e) || i >= 400) throw e; }
    finally { if (locked) fs.rmdirSync(LOCK); }
    syncSleep(25);
  }
}

async function retry(fn) {
  for (let i = 0; ; i++) {
    try { return await fn(); }
    catch (e) { if (!isStateRace(e) || i >= 6) throw e; await sim.sleep(150 * (i + 1)); }
  }
}

/** sim.step + thử lại lỗi đọc state. */
const step = (log, name, fn, opts) => sim.step(log, name, () => retry(fn), opts);

/** Client sim.as(key) với mọi lời gọi được thử lại khi đọc state trượt (lỗi xảy ra trước khi gửi request). */
const as = key => {
  let c;
  for (let i = 0; ; i++) { try { c = sim.as(key); break; } catch (e) { if (!isStateRace(e) || i >= 40) throw e; syncSleep(50); } }
  const w = {};
  for (const m of ['get', 'post', 'put', 'del', 'raw', 'upload']) w[m] = (...a) => retry(() => c[m](...a));
  return { ...c, ...w };
};

module.exports = { readState, step, retry, isStateRace, as };
