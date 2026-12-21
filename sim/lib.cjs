/*
 * Mô phỏng toàn luồng – thư viện dùng chung. Mọi thao tác đi qua API thật của Conbase (dev), bằng đúng người dùng có vai trò.
 * DỮ LIỆU MÔ PHỎNG: tên công ty, đối tác, khối lượng, đơn giá là giả lập để kiểm thử – không phải định mức / đơn giá / thuế suất thật.
 *
 *   const sim = require('./lib.cjs');
 *   const st = sim.state();                         // sim/state.json do seed.cjs tạo (công ty, phòng ban, 20 nhân viên, quy trình)
 *   const qs1 = sim.as('qs1');                       // client theo người dùng (tự đăng nhập, tự đăng nhập lại khi hết hạn)
 *   const boq = await qs1.post('/api/boqs', {...});  // trả `data`; lỗi → ném SimError(status, code, message)
 *   await sim.approveAll(instanceId);                // mỗi việc chờ duyệt của instance do đúng người được giao duyệt, tới khi xong
 */
const fs = require('fs');
const path = require('path');

const BASE = process.env.SIM_BASE || 'http://localhost:5080';
const TENANT = process.env.SIM_TENANT || 'DEMO'; // SIM_TENANT: mã doanh nghiệp đích (mặc định DEMO)
// Đuôi miền e-mail của người dùng/đối tác mô phỏng. Máy chủ thật có gửi thư: đặt SIM_MAIL_TLD=invalid (TLD dành riêng, RFC 2606) để không thư nào tới hộp thư có thật.
const MAIL_TLD = process.env.SIM_MAIL_TLD || 'example.vn';
const STATE = process.env.SIM_STATE ? path.resolve(process.env.SIM_STATE) : path.join(__dirname, 'state.json'); // SIM_STATE: chạy lượt mới trên CSDL khác
const LOG_DIR = process.env.SIM_OUT ? path.resolve(process.env.SIM_OUT) : path.join(__dirname, 'out');
fs.mkdirSync(LOG_DIR, { recursive: true });

/** Bản sao body với mọi trường mật khẩu/token/bí mật bị che – không bao giờ để mật khẩu lọt vào log hay bản in lỗi. */
const SENSITIVE = /pass(word)?|token|secret|otp|apikey|key$/i;
function redact(v) {
  if (Array.isArray(v)) return v.map(redact);
  if (v && typeof v === 'object' && !(v instanceof Blob) && !(v instanceof FormData))
    return Object.fromEntries(Object.entries(v).map(([k, x]) => [k, SENSITIVE.test(k) && x != null ? '***' : redact(x)]));
  return v;
}
class SimError extends Error {
  constructor(status, code, message, method, url, body) {
    super(`${method} ${url} → ${status} ${code ?? ''} ${message ?? ''}`.trim());
    Object.assign(this, { status, code, apiMessage: message, method, url });
    // body (đã che) không liệt kê khi node in lỗi chưa bắt (util.inspect bỏ thuộc tính non-enumerable)
    Object.defineProperty(this, 'body', { value: redact(body), enumerable: false });
  }
}
const sleep = ms => new Promise(r => setTimeout(r, ms));
/** Đọc state; thử lại nếu trúng lúc tệp đang được thay (ghi nguyên tử nên hiếm). */
function state() {
  for (let i = 0; ; i++) {
    try { return JSON.parse(fs.readFileSync(STATE, 'utf8')); }
    catch (e) { if (i >= 50) throw e; const until = Date.now() + 20; while (Date.now() < until) { /* chờ ngắn */ } }
  }
}
/** Ghi nguyên tử: tệp tạm rồi đổi tên, người đọc không bao giờ thấy tệp ghi dở. */
const saveState = s => { const tmp = `${STATE}.${process.pid}.${Date.now()}.tmp`; fs.writeFileSync(tmp, JSON.stringify(s, null, 2)); fs.renameSync(tmp, STATE); };

/** Ghi cập nhật vào state.json an toàn khi nhiều tiến trình cùng ghi (khóa thư mục). */
async function updateState(fn) {
  const lock = STATE + '.lock';
  for (let i = 0; ; i++) {
    try { fs.mkdirSync(lock); break; } catch { if (i > 400) throw new Error('state lock timeout'); await sleep(25); }
  }
  try { const s = state(); const r = await fn(s); saveState(s); return r; } finally { fs.rmdirSync(lock); }
}

async function raw(method, url, { token, companyId, body, form } = {}) {
  const headers = {};
  if (token) headers.Authorization = `Bearer ${token}`;
  if (companyId) headers['X-Company-Id'] = String(companyId);
  let payload;
  if (form) payload = form; else if (body !== undefined) { headers['Content-Type'] = 'application/json'; payload = JSON.stringify(body); }
  const t0 = Date.now();
  for (let attempt = 0; ; attempt++) {
    let r;
    try { r = await fetch(BASE + url, { method, headers, body: payload }); }
    catch (e) { if (attempt < 4) { await sleep(500 * (attempt + 1)); continue; } throw e; }
    // 429: giới hạn tần suất của máy chủ (đăng nhập RateLimit:AuthPerMinute lần/phút/IP, mặc định 20) – không nới giới hạn mà chờ rồi thử lại,
    // tối đa 5 phút; độ trễ ngẫu nhiên để các dự án chạy song song không cùng thử lại một lúc
    if (r.status === 429 && Date.now() - t0 < 300_000) { await sleep((Number(r.headers.get('retry-after') || 5) + Math.random() * 10) * 1000); continue; }
    const ct = r.headers.get('content-type') || '';
    const json = ct.includes('json') ? await r.json().catch(() => null) : null;
    // 503 DB_DEADLOCK: SQL Server chọn yêu cầu này làm nạn nhân deadlock và đã hủy giao dịch → gửi lại (tối đa 3 lần).
    // DB_DEADLOCK_AFTER_SAVE: thao tác ĐÃ lưu, chỉ bước đọc lại bị hủy → không gửi lại (sẽ lặp thao tác), trả lỗi cho pha xử lý.
    if (r.status === 503 && json?.error?.code === 'DB_DEADLOCK' && attempt < 3) { await sleep((Number(r.headers.get('retry-after') || 1) + attempt) * 1000); continue; }
    const bin = !ct.includes('json') ? Buffer.from(await r.arrayBuffer()) : null;
    return { status: r.status, json, bin, headers: r.headers };
  }
}

const clients = new Map();
/** Client của một người dùng mô phỏng (key trong state.users, ví dụ 'gd', 'qs1') hoặc 'admin'. */
function as(key) {
  if (clients.has(key)) return clients.get(key);
  const st = state();
  const u = key === 'admin' ? { userName: process.env.ADMIN_USER || 'admin', password: process.env.ADMIN_PASS || 'Admin@123456' } : st.users[key];
  if (!u) throw new Error(`unknown sim user ${key}`);
  let token = null;
  const cid = () => state().company?.id; // đọc lúc gửi: công ty có thể vừa được tạo
  const login = async () => {
    const r = await raw('POST', '/api/auth/login', { body: { tenantCode: TENANT, userName: u.userName, password: u.password } });
    if (r.status !== 200) throw new SimError(r.status, r.json?.error?.code, r.json?.error?.message, 'POST', '/api/auth/login');
    token = r.json.data.accessToken;
  };
  const req = async (method, url, body, opts = {}) => {
    if (!token) await login();
    let r = await raw(method, url, { token, companyId: opts.companyId ?? cid(), body, form: opts.form });
    if (r.status === 401) { await login(); r = await raw(method, url, { token, companyId: opts.companyId ?? cid(), body, form: opts.form }); }
    if (opts.raw) return r;
    if (r.status >= 300) throw new SimError(r.status, r.json?.error?.code, r.json?.error?.message, method, url, body);
    return r.json ? r.json.data : r.bin;
  };
  const c = {
    key, user: u, id: u.id,
    get: (url, opts) => req('GET', url, undefined, opts),
    post: (url, body, opts) => req('POST', url, body ?? {}, opts),
    put: (url, body, opts) => req('PUT', url, body, opts),
    del: (url, opts) => req('DELETE', url, undefined, opts),
    raw: (method, url, body, opts = {}) => req(method, url, body, { ...opts, raw: true }),
    upload: (url, fields, opts) => { const f = new FormData(); for (const [k, v] of Object.entries(fields)) f.append(k, v); return req('POST', url, undefined, { ...opts, form: f }); },
  };
  clients.set(key, c);
  return c;
}

/** Người dùng mô phỏng theo id (để biết ai đang được giao việc). */
function keyOfUserId(id) {
  const st = state();
  return Object.entries(st.users).find(([, u]) => u.id === id)?.[0] ?? null;
}

/**
 * Duyệt hết một instance: lặp lấy việc PENDING của instance, mỗi việc do đúng người được giao (phải là người dùng mô phỏng) phê duyệt.
 * Trả chi tiết instance cuối. `act` cho phép thay hành động theo việc: ({task, stepName, key}) => {action, comment} | null (bỏ qua).
 */
async function approveAll(instanceId, { act, maxRounds = 20, comment = 'Đồng ý (mô phỏng)' } = {}) {
  const admin = as('admin');
  for (let round = 0; round < maxRounds; round++) {
    const inst = await admin.get(`/api/workflow/instances/${instanceId}`);
    if (inst.status !== 'PENDING') return inst;
    const pending = inst.tasks.filter(t => t.status === 'PENDING' && !t.isSuperseded);
    if (pending.length === 0) throw new Error(`instance ${instanceId} PENDING nhưng không có việc chờ`);
    for (const t of pending) {
      const key = keyOfUserId(t.assigneeUserId);
      if (!key) throw new Error(`instance ${instanceId}: việc ${t.id} giao cho người ngoài mô phỏng (${t.assigneeName})`);
      const a = act ? await act({ task: t, stepName: t.stepName, key }) : { action: 'APPROVE', comment };
      if (!a) continue;
      const r = await as(key).raw('POST', `/api/workflow/tasks/${t.id}/act`, a);
      if (r.status === 409) continue; // đã có người khác cùng bước duyệt
      if (r.status >= 300) throw new SimError(r.status, r.json?.error?.code, r.json?.error?.message, 'POST', `/api/workflow/tasks/${t.id}/act`, a);
    }
  }
  throw new Error(`instance ${instanceId} chưa xong sau ${maxRounds} vòng`);
}

/** Nhật ký chạy: một dòng JSON mỗi sự kiện vào sim/out/<file>.jsonl, đồng thời in ra màn hình. */
function logger(file) {
  const p = path.join(LOG_DIR, `${file}.jsonl`);
  return {
    ok: (step, extra = {}) => { fs.appendFileSync(p, JSON.stringify({ t: new Date().toISOString(), ok: true, step, ...extra }) + '\n'); console.log(`✔ ${step}`); },
    fail: (step, err, extra = {}) => {
      fs.appendFileSync(p, JSON.stringify({ t: new Date().toISOString(), ok: false, step, error: String(err?.message ?? err), status: err?.status, code: err?.code, ...extra }) + '\n');
      console.log(`✘ ${step}: ${err?.message ?? err}`);
    },
  };
}

/** Chạy một bước; lỗi được ghi lại và trả null (không dừng cả luồng) trừ khi `required`. */
async function step(log, name, fn, { required = false } = {}) {
  try { const r = await fn(); log.ok(name); return r; }
  catch (e) { log.fail(name, e); if (required) throw e; return null; }
}

const vnd = n => Math.round(n);
// Mốc "hôm nay" của dữ liệu mô phỏng: 18/12/2026, hoặc ngày thật (giờ Việt Nam) nếu muộn hơn – máy chủ chặn một số ngày "trước hôm nay"
// (vd. ngày giao dự kiến), nên mốc không được sớm hơn ngày của máy chủ. Mọi ngày khác tính tương đối từ mốc này.
const BASE_DAY = (() => {
  const vn = new Date(Date.now() + 7 * 3600e3); const real = Date.UTC(vn.getUTCFullYear(), vn.getUTCMonth(), vn.getUTCDate());
  return Math.max(Date.UTC(2026, 11, 18), real);
})();
const today = (offsetDays = 0) => { const d = new Date(BASE_DAY); d.setUTCDate(d.getUTCDate() + offsetDays); return d.toISOString().slice(0, 10); };

/**
 * Mật khẩu của tài khoản mô phỏng: KHÔNG viết cứng trong mã. Lấy từ biến môi trường SIM_SECRET_<TÊN> nếu có, không thì sinh ngẫu nhiên
 * một lần và lưu trong sim/state.json (tệp không đưa vào git). Đồng bộ – dùng được ở cấp module.
 */
function secret(name) {
  const env = process.env[`SIM_SECRET_${name.toUpperCase()}`];
  if (env) return env;
  const s = fs.existsSync(STATE) ? state() : {};
  if (s.secrets?.[name]) return s.secrets[name];
  const v = `S${require('crypto').randomBytes(12).toString('base64url')}#9a`;
  const lock = STATE + '.lock';
  for (let i = 0; ; i++) { try { fs.mkdirSync(lock); break; } catch { if (i > 400) throw new Error('state lock timeout'); const t = Date.now() + 25; while (Date.now() < t) { /* chờ */ } } }
  try { const cur = fs.existsSync(STATE) ? state() : {}; cur.secrets ??= {}; cur.secrets[name] ??= v; saveState(cur); return cur.secrets[name]; } finally { fs.rmdirSync(lock); }
}

module.exports = { secret, BASE, TENANT, MAIL_TLD, SimError, state, saveState, updateState, as, keyOfUserId, approveAll, logger, step, sleep, vnd, today, raw };
