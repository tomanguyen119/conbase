/*
 * Black-box security checks over real HTTP against a running DEVELOPMENT stack (API + built web), no browser.
 *   BASE_URL=http://localhost:5080 TENANT=DEMO ADMIN_USER=admin ADMIN_PASS=... node e2e/security-dast.e2e.cjs
 * Needs Swagger (on in Development) for the route list. Never run against production or someone else's system.
 * RATE_LIMIT_CHECK=1 additionally proves the login limiter (run the API with the default RateLimit settings for that).
 *
 *  1. every API operation (from the OpenAPI document) refuses an anonymous caller, except the 14 reviewed anonymous actions
 *  2. forged tokens: alg "none", wrong signature, expired-looking garbage → 401
 *  3. security headers on SPA pages, API answers and errors; no-store on the API; no server/framework banner
 *  4. CORS: a foreign origin gets no Access-Control-Allow-Origin
 *  5. no configuration, source maps or traversal through the static file server
 *  6. malformed input → 4xx envelope without stack trace or SQL text; oversize JSON body refused
 *  7. TRACE is not answered; login answers do not tell existing from unknown accounts
 */
const BASE = process.env.BASE_URL || 'http://localhost:5080';
const TENANT = process.env.TENANT || 'DEMO';
const ADMIN = process.env.ADMIN_USER || 'admin';
const ADMIN_PASS = process.env.ADMIN_PASS || 'Admin@123456';

const problems = [];
const step = s => console.log(`✔ ${s}`);
const fail = m => problems.push(m);
const req = (p, init = {}) => fetch(`${BASE}${p}`, { redirect: 'manual', ...init });

// Reviewed in ApiSurfaceTests: the only actions reachable without a session.
const ANONYMOUS = new Set([
  'POST /api/auth/login', 'POST /api/auth/refresh', 'POST /api/auth/logout', 'POST /api/auth/mfa/verify', 'POST /api/auth/mfa/email',
  'POST /api/auth/mfa/passkey-options', 'POST /api/auth/passkey/options', 'POST /api/auth/passkey/login', 'POST /api/auth/qr/start',
  'POST /api/auth/qr/poll', 'POST /api/auth/qr/cancel', 'POST /api/auth/password/forgot', 'POST /api/auth/password/reset',
  'POST /api/public/vendor-registrations',
  // V083: name of the enterprise this sign-in link belongs to (name only, no ids), for the sign-in screens
  'GET /api/auth/site',
  // V091: signed download link – the short-lived token in the path IS the credential; any invalid/expired/foreign token answers 404
  'GET /api/files/signed/{token}',
]);
const LEAK = /(at Conbase\.|System\.[A-Z]\w+Exception|Microsoft\.Data\.SqlClient|SELECT\s|INSERT\s|stack ?trace|\bline \d+\b)/i;
const b64url = o => Buffer.from(JSON.stringify(o)).toString('base64url');

function checkHeaders(tag, r, { api }) {
  const h = r.headers;
  const want = { 'x-content-type-options': 'nosniff', 'x-frame-options': 'DENY', 'referrer-policy': 'no-referrer', 'cross-origin-opener-policy': 'same-origin' };
  for (const [k, v] of Object.entries(want)) if (h.get(k) !== v) fail(`${tag}: header ${k}=${h.get(k)}`);
  const csp = h.get('content-security-policy') || '';
  for (const d of ["default-src 'self'", "frame-ancestors 'none'", "object-src 'none'", "base-uri 'self'"]) if (!csp.includes(d)) fail(`${tag}: CSP lacks ${d}`);
  if (/script-src[^;]*'unsafe-(inline|eval)'/.test(csp)) fail(`${tag}: CSP allows unsafe script`);
  if (!h.get('permissions-policy')) fail(`${tag}: no Permissions-Policy`);
  if (api && h.get('cache-control') !== 'no-store') fail(`${tag}: API Cache-Control=${h.get('cache-control')}`);
  if (h.get('x-powered-by') || h.get('x-aspnet-version')) fail(`${tag}: framework banner`);
}

(async () => {
  // ---- 1. anonymous access to every operation ----
  const spec = await (await req('/swagger/v1/swagger.json')).json();
  let ops = 0, anonOk = 0, anonHealth = false;
  for (const [path, item] of Object.entries(spec.paths)) {
    for (const method of Object.keys(item)) {
      const m = method.toUpperCase(), key = `${m} ${path}`;
      const op = item[method];
      const uuidParams = new Set((op.parameters ?? []).filter(x => x.schema?.format === 'uuid').map(x => x.name));
      const url = path.replace(/\{([^}]+)\}/g, (_, n) => (uuidParams.has(n) ? '00000000-0000-0000-0000-000000000001' : '1'));
      const multipart = !!op.requestBody?.content?.['multipart/form-data'];
      const body = ['GET', 'DELETE'].includes(m) ? undefined : multipart ? (() => { const f = new FormData(); f.append('file', new Blob(['x']), 'x.txt'); return f; })() : '{}';
      const r = await req(url, { method: m, headers: multipart || !body ? {} : { 'Content-Type': 'application/json' }, body });
      ops++;
      if (key === 'GET /health') {
        const t = await r.text();
        if (r.status !== 200 || !/^\{"status":"healthy","time":"[^"]+"\}$/.test(t)) fail(`/health reveals more than liveness: ${t.slice(0, 200)}`);
        anonHealth = true; continue;
      }
      if (ANONYMOUS.has(key)) { anonOk++; if (r.status === 500) fail(`${key}: 500 on empty input`); continue; }
      if (r.status !== 401) fail(`${key}: anonymous answer ${r.status} (expected 401)`);
    }
  }
  if (!anonHealth) fail('GET /health missing from the OpenAPI document');
  if (anonOk !== ANONYMOUS.size) fail(`reviewed anonymous actions found ${anonOk}/${ANONYMOUS.size} in the OpenAPI document`);
  step(`${ops} operations: all refuse an anonymous caller except the ${ANONYMOUS.size} reviewed sign-in/registration actions and a liveness-only /health`);

  // ---- 2. forged tokens ----
  const login = await (await req('/api/auth/login', { method: 'POST', headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ tenantCode: TENANT, userName: ADMIN, password: ADMIN_PASS }) })).json();
  const token = login.data?.accessToken;
  if (!token) throw new Error('admin sign-in failed (admin must not need a second factor for this check)');
  const [h, p] = token.split('.');
  const claims = JSON.parse(Buffer.from(p, 'base64url'));
  const forged = {
    'alg none': `${b64url({ alg: 'none', typ: 'JWT' })}.${p}.`,
    'tampered claims (other tenant)': `${h}.${b64url({ ...claims, tenant_id: '999999', tid: '999999' })}.${token.split('.')[2]}`,
    'bad signature': `${h}.${p}.${Buffer.alloc(32, 7).toString('base64url')}`,
    'HS256 signed with empty key': (() => { const c = require('crypto'); const hp = `${b64url({ alg: 'HS256', typ: 'JWT' })}.${p}`; return `${hp}.${c.createHmac('sha256', '').update(hp).digest('base64url')}`; })(),
    garbage: 'eyJhbGciOi.not-a-token',
  };
  const good = await req('/api/auth/me', { headers: { Authorization: `Bearer ${token}` } });
  if (good.status !== 200) fail(`genuine token: ${good.status}`);
  for (const [name, t] of Object.entries(forged)) {
    const r = await req('/api/auth/me', { headers: { Authorization: `Bearer ${t}` } });
    if (r.status !== 401) fail(`forged token (${name}): ${r.status}`);
  }
  const viaQuery = await req(`/api/auth/me?access_token=${token}`);
  if (viaQuery.status !== 401) fail(`token accepted from the query string: ${viaQuery.status}`);
  step('forged tokens (alg none, tampered tenant claim, bad/empty-key signature, garbage) and query-string tokens → 401');

  // ---- 3. headers ----
  checkHeaders('SPA /', await req('/'), { api: false });
  checkHeaders('SPA deep link', await req('/admin/security-monitor'), { api: false });
  checkHeaders('API 200', good, { api: true });
  checkHeaders('API 401', await req('/api/projects'), { api: true });
  checkHeaders('API 404', await req('/api/projects/999999999', { headers: { Authorization: `Bearer ${token}` } }), { api: true });
  step('CSP (no unsafe script), nosniff, DENY framing, no-referrer, COOP, Permissions-Policy on pages and API (200/401/404); API no-store; no banner');

  // ---- 4. CORS ----
  const pre = await req('/api/projects', { method: 'OPTIONS', headers: { Origin: 'https://evil.example', 'Access-Control-Request-Method': 'GET', 'Access-Control-Request-Headers': 'authorization' } });
  const simple = await req('/api/auth/me', { headers: { Origin: 'https://evil.example', Authorization: `Bearer ${token}` } });
  for (const r of [pre, simple]) if (r.headers.get('access-control-allow-origin')) fail(`CORS allows a foreign origin: ${r.headers.get('access-control-allow-origin')}`);
  step('a foreign origin gets no CORS grant (pre-flight and simple request)');

  // ---- 5. static files ----
  for (const p of ['/appsettings.json', '/appsettings.Development.json', '/Conbase.Api.dll', '/web.config', '/.env', '/storage/',
    '/..%2fappsettings.json', '/%2e%2e/%2e%2e/etc/passwd', '/assets/..%2f..%2fappsettings.json', '/api/documents/1/download?path=../../appsettings.json']) {
    const r = await req(p, p.startsWith('/api') ? { headers: { Authorization: `Bearer ${token}` } } : {});
    const body = await r.text();
    if (/"ConnectionString"|"SigningKey"|root:x:0:0|MZ\x90/.test(body)) fail(`${p}: sensitive content served`);
  }
  const html = await (await req('/')).text();
  const assets = [...html.matchAll(/\/assets\/[^"']+\.js/g)].map(m => m[0]);
  for (const a of assets.slice(0, 5)) {
    const js = await (await req(a)).text();
    if (/sourceMappingURL=/.test(js)) fail(`${a}: references a source map`);
    if ((await req(`${a}.map`)).headers.get('content-type')?.includes('json')) fail(`${a}.map is served`);
  }
  step('no configuration, binaries or traversal through static files; bundles without source maps');

  // ---- 6. malformed input ----
  const auth = { Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' };
  const bad = [
    ['POST', '/api/auth/login', '{"tenantCode":'],
    ['POST', '/api/projects', '{"code":123,"name":["x"]}'],
    ['GET', "/api/projects?search=' OR 1=1--&sort=name;DROP TABLE x&page=-5", null],
    ['GET', '/api/projects?pageSize=100000000&page=99999999999', null],
    ['GET', '/api/security/monitor/events?from=not-a-date', null],
  ];
  for (const [m, p, body] of bad) {
    const r = await req(p, { method: m, headers: auth, body: body ?? undefined });
    const t = await r.text();
    if (r.status >= 500) fail(`${m} ${p}: ${r.status}`);
    if (LEAK.test(t)) fail(`${m} ${p}: response leaks internals: ${t.slice(0, 200)}`);
  }
  const big = await req('/api/projects', { method: 'POST', headers: auth, body: JSON.stringify({ name: 'x'.repeat(40 * 1024 * 1024) }) }).catch(e => ({ status: 'reset', e }));
  if (!(big.status === 413 || big.status === 400 || big.status === 'reset')) fail(`40 MB JSON body: ${big.status}`);
  step('malformed JSON, type confusion, SQL-looking search/sort, absurd paging → 4xx without stack trace or SQL; 40 MB body refused');

  // ---- 7. methods and account enumeration ----
  const trace = await req('/api/projects', { method: 'TRACE' }).catch(() => ({ status: 'refused' }));
  if (trace.status === 200) fail('TRACE answered 200');
  const answer = async u => { const r = await req('/api/auth/login', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ tenantCode: TENANT, userName: u, password: 'Wrong#Pass12345' }) }); return `${r.status} ${JSON.stringify((await r.json()).error)}`; };
  const known = await answer(ADMIN), unknown = await answer(`nobody${Date.now()}`);
  if (known !== unknown) fail(`login answers differ for existing/unknown accounts: ${known} vs ${unknown}`);
  step('TRACE not answered; wrong password for an existing and an unknown account get the same answer');

  if (process.env.RATE_LIMIT_CHECK === '1') {
    let limited = false;
    for (let i = 0; i < 80 && !limited; i++) limited = (await req('/api/auth/login', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: '{}' })).status === 429;
    if (!limited) fail('sign-in is not rate-limited after 80 attempts in a minute');
    else step('sign-in rate limiter answers 429');
  }

  if (problems.length) { console.error(problems.join('\n')); process.exit(1); }
  console.log('security dast checks passed');
})().catch(e => { console.error(e); process.exit(1); });
