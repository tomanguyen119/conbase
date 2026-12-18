/**
 * Quantity-takeoff formulas (diễn giải khối lượng) – the same specification as the server's FormulaEvaluator / TakeoffCalculator
 * (src/Conbase.Application/Estimates, docs/19 §5.2). Keep both in step. The server is the source of truth: this copy only gives an instant preview
 * while typing; what is saved is always recomputed on the server.
 *
 * Numbers are exact decimals (BigInt scaled by 10^20), never floating point: 0.1 + 0.2 = 0.3 and 2.675 rounds to 2.68 like on the server.
 * Grammar: compare := additive [ (= | <> | < | <= | > | >=) additive ] · additive := term { (+|-) term } · term := unary { (* | × | x | / | : | ÷) unary }
 *          unary := (-|+) unary | power · power := primary [ ^ unary ] · primary := number | variable | PI | function ( args ) | ( compare )
 * Functions: ROUND(x[, n]), MIN, MAX (1–50 arguments), ABS, SQRT, IF(c, a, b), PI(). Limits: 500 characters, 250 tokens, depth 32.
 */

const SCALE_DIGITS = 20;
const S = 10n ** BigInt(SCALE_DIGITS);
/** The largest C# decimal (≈ 7.9e28): beyond it the server reports an overflow, so the preview does too. */
const DEC_MAX = 79_228_162_514_264_337_593_543_950_335n * S;
const PI = 314_159_265_358_979_323_846n; // π × 10^20
export const MAX_LENGTH = 500;
export const MAX_TOKENS = 250;
export const MAX_DEPTH = 32;

/** A formula that cannot be read or computed; position is the 0-based character index (-1 when not known). */
export class FormulaError extends Error {
  constructor(message: string, public position = -1) { super(message); this.name = 'FormulaError'; }
}

// ------------------------------------------------------------------ exact decimals
type Dec = bigint;
const abs = (a: Dec) => (a < 0n ? -a : a);
const check = (a: Dec): Dec => { if (abs(a) > DEC_MAX) throw new FormulaError('Kết quả vượt quá giới hạn số cho phép.', -1); return a; };
/** a / b rounded half away from zero (BigInt division truncates). */
function divRound(a: bigint, b: bigint): bigint {
  const q = a / b, r = a % b;
  if (r === 0n) return q;
  const neg = (a < 0n) !== (b < 0n);
  return abs(r) * 2n >= abs(b) ? (neg ? q - 1n : q + 1n) : q;
}
const mul = (a: Dec, b: Dec): Dec => check(divRound(a * b, S));
const div = (a: Dec, b: Dec): Dec => check(divRound(a * S, b));

/** Parses "12", "-2.5", "1e-3" (exact for plain decimals). Returns null for an empty value. */
export function toDec(v: number | string | null | undefined): Dec | null {
  if (v == null) return null;
  let s = typeof v === 'number' ? (Number.isFinite(v) ? String(v) : '') : v.trim();
  if (s === '') return null;
  if (/e/i.test(s)) { // exponential notation from Number → String: expand through toFixed of a safe width
    const n = Number(s);
    if (!Number.isFinite(n)) throw new FormulaError('Số không hợp lệ.', 0);
    s = n.toFixed(SCALE_DIGITS).replace(/\.?0+$/, '');
  }
  const m = /^([+-])?(\d*)(?:\.(\d*))?$/.exec(s);
  if (!m || (m[2] === '' && (m[3] ?? '') === '')) throw new FormulaError('Số không hợp lệ.', 0);
  const frac = (m[3] ?? '').slice(0, SCALE_DIGITS).padEnd(SCALE_DIGITS, '0');
  const value = BigInt(m[2] || '0') * S + BigInt(frac || '0');
  return check(m[1] === '-' ? -value : value);
}

/** Exact text of a decimal without trailing zeros ("23.103", "-0.1", "5"). */
export function decToString(a: Dec): string {
  const neg = a < 0n;
  const x = abs(a);
  const int = (x / S).toString();
  const frac = (x % S).toString().padStart(SCALE_DIGITS, '0').replace(/0+$/, '');
  return `${neg ? '-' : ''}${int}${frac ? `.${frac}` : ''}`;
}

/** Half away from zero, like Excel ROUND and the server; negative digits round to tens, hundreds… */
export function roundDec(a: Dec, digits: number): Dec {
  if (digits >= SCALE_DIGITS) return a;
  const unit = 10n ** BigInt(SCALE_DIGITS - digits); // digits may be negative: unit > S
  return divRound(a, unit) * unit;
}

function sqrt(x: Dec): Dec { // integer square root of x·S gives √x scaled by S
  if (x === 0n) return 0n;
  const n = x * S;
  let g = BigInt(Math.floor(Math.sqrt(Number(n)))) || 1n;
  for (;;) { const next = (g + n / g) / 2n; if (abs(next - g) <= 1n) { g = next; break; } g = next; }
  while (g * g > n) g -= 1n;
  while ((g + 1n) * (g + 1n) <= n) g += 1n;
  return g;
}

function pow(b: Dec, e: number, pos: number): Dec {
  if (e === 0) return S;
  if (b === 0n && e < 0) throw new FormulaError('Chia cho 0 (0 mũ âm).', pos);
  let r = S;
  for (let k = 0; k < Math.abs(e); k++) r = mul(r, b);
  return e < 0 ? div(S, r) : r;
}

// ------------------------------------------------------------------ tokens
type Kind = 'num' | 'name' | 'op' | 'lp' | 'rp' | 'sep' | 'end';
interface Token { kind: Kind; text: string; value: Dec; pos: number }
const isDigit = (c: string | undefined) => !!c && c >= '0' && c <= '9';
const isLetter = (c: string | undefined) => !!c && /[A-Za-z_]/.test(c);
const isWord = (c: string | undefined) => !!c && /[A-Za-z0-9_]/.test(c);

function tokenize(s: string): Token[] {
  const tokens: Token[] = [];
  const push = (kind: Kind, text: string, pos: number, value: Dec = 0n) => tokens.push({ kind, text, value, pos });
  let i = 0;
  while (i < s.length) {
    const c = s[i];
    if (/\s/.test(c)) { i++; continue; }
    if (isDigit(c) || (c === '.' && isDigit(s[i + 1]))) {
      const start = i;
      while (isDigit(s[i])) i++;
      if (s[i] === '.') {
        i++;
        if (!isDigit(s[i])) throw new FormulaError('Số thập phân không hợp lệ (dùng dấu chấm, ví dụ 2.5).', start);
        while (isDigit(s[i])) i++;
      }
      if (s[i] === '.') throw new FormulaError('Số thập phân không hợp lệ.', start);
      const text = s.slice(start, i);
      let v: Dec;
      try { v = toDec(text)!; } catch { throw new FormulaError('Số quá lớn.', start); }
      push('num', text, start, v);
    } else if (isLetter(c)) {
      const start = i;
      while (isWord(s[i])) i++;
      const name = s.slice(start, i);
      const last = tokens[tokens.length - 1];
      const afterValue = !!last && (last.kind === 'num' || last.kind === 'rp');
      // "2x3", "2 x 3", "(D1+1)xD2": an x written after a value is the multiplication sign written by hand
      if (name === 'x' || name === 'X') push('op', '*', start);
      else if (afterValue && (name[0] === 'x' || name[0] === 'X')) { push('op', '*', start); i = start + 1; }
      else if (name.length > 30) throw new FormulaError('Tên biến quá dài.', start);
      else push('name', name, start);
    } else {
      const start = i;
      switch (c) {
        case '(': push('lp', '(', i++); break;
        case ')': push('rp', ')', i++); break;
        case ',': case ';': push('sep', ',', i++); break;
        case '+': case '-': case '*': case '/': case '^': case '=': push('op', c, i++); break;
        case '×': push('op', '*', i++); break;
        case ':': case '÷': push('op', '/', i++); break;
        case '<': case '>':
          i++;
          if (s[i] === '=' || (c === '<' && s[i] === '>')) { push('op', c + s[i], start); i++; } else push('op', c, start);
          break;
        default: throw new FormulaError(`Ký tự không hợp lệ: '${c}'.`, i);
      }
    }
    if (tokens.length > MAX_TOKENS) throw new FormulaError(`Công thức quá dài (tối đa ${MAX_TOKENS} thành phần).`, i);
  }
  push('end', '', s.length);
  return tokens;
}

const COMPARE = new Set(['=', '<>', '<', '<=', '>', '>=']);
const FUNCTIONS = new Set(['ROUND', 'MIN', 'MAX', 'ABS', 'SQRT', 'IF', 'PI']);

class Parser {
  private i = 0;
  private depth = 0;
  constructor(private tokens: Token[], private vars: Map<string, Dec | null>) {}
  private get peek() { return this.tokens[this.i]; }
  private next() { return this.tokens[this.i++]; }
  private enter(pos: number) { if (++this.depth > MAX_DEPTH) throw new FormulaError(`Công thức lồng quá sâu (tối đa ${MAX_DEPTH} cấp).`, pos); }

  expectEnd() {
    const t = this.peek;
    if (t.kind === 'rp') throw new FormulaError("Thừa dấu ')'.", t.pos);
    if (t.kind !== 'end') throw new FormulaError(`Không hiểu '${t.text}' ở vị trí ${t.pos + 1}.`, t.pos);
  }

  compare(): Dec {
    const left = this.additive();
    const t = this.peek;
    if (t.kind === 'op' && COMPARE.has(t.text)) {
      this.i++;
      const right = this.additive();
      const r = t.text === '=' ? left === right : t.text === '<>' ? left !== right : t.text === '<' ? left < right
        : t.text === '<=' ? left <= right : t.text === '>' ? left > right : left >= right;
      if (this.peek.kind === 'op' && COMPARE.has(this.peek.text)) throw new FormulaError('Không so sánh nối tiếp; dùng IF lồng nhau.', this.peek.pos);
      return r ? S : 0n;
    }
    return left;
  }

  private additive(): Dec {
    let v = this.term();
    while (this.peek.kind === 'op' && (this.peek.text === '+' || this.peek.text === '-')) {
      const op = this.next();
      const r = this.term();
      v = check(op.text === '+' ? v + r : v - r);
    }
    return v;
  }

  private term(): Dec {
    let v = this.unary();
    while (this.peek.kind === 'op' && (this.peek.text === '*' || this.peek.text === '/')) {
      const op = this.next();
      const r = this.unary();
      if (op.text === '*') v = mul(v, r);
      else { if (r === 0n) throw new FormulaError('Chia cho 0.', op.pos); v = div(v, r); }
    }
    return v;
  }

  private unary(): Dec {
    const t = this.peek;
    if (t.kind === 'op' && (t.text === '-' || t.text === '+')) {
      this.i++;
      this.enter(t.pos);
      const v = this.unary();
      this.depth--;
      return t.text === '-' ? -v : v;
    }
    return this.power();
  }

  private power(): Dec {
    const b = this.primary();
    if (this.peek.kind === 'op' && this.peek.text === '^') {
      const op = this.next();
      this.enter(op.pos);
      const e = this.unary();
      this.depth--;
      if (e % S !== 0n || e < -20n * S || e > 20n * S) throw new FormulaError('Số mũ phải là số nguyên từ -20 đến 20 (căn bậc hai dùng SQRT).', op.pos);
      return pow(b, Number(e / S), op.pos);
    }
    return b;
  }

  private primary(): Dec {
    const t = this.next();
    switch (t.kind) {
      case 'num': return t.value;
      case 'lp': {
        this.enter(t.pos);
        const v = this.compare();
        if (this.peek.kind !== 'rp') throw new FormulaError("Thiếu dấu ')'.", this.peek.pos);
        this.i++;
        this.depth--;
        return v;
      }
      case 'name': {
        const up = t.text.toUpperCase();
        if (this.peek.kind === 'lp') return this.call(up, t);
        if (up === 'PI') return PI;
        if (!this.vars.has(up)) throw new FormulaError(`Không có biến '${t.text}' (dùng D1, D2, D3, N).`, t.pos);
        const v = this.vars.get(up);
        if (v == null) throw new FormulaError(`Chưa nhập giá trị ${up}.`, t.pos);
        return v;
      }
      case 'end': throw new FormulaError('Công thức chưa kết thúc.', t.pos);
      case 'rp': throw new FormulaError("Thừa dấu ')' hoặc thiếu số trước ')'.", t.pos);
      default: throw new FormulaError(`Không hiểu '${t.text}' ở vị trí ${t.pos + 1}.`, t.pos);
    }
  }

  private call(name: string, at: Token): Dec {
    if (!FUNCTIONS.has(name)) throw new FormulaError(`Không có hàm ${name} (dùng ROUND, MIN, MAX, ABS, SQRT, IF).`, at.pos);
    const open = this.next();
    this.enter(open.pos);
    const args: Dec[] = [];
    if (this.peek.kind !== 'rp') {
      args.push(this.compare());
      while (this.peek.kind === 'sep') { this.i++; args.push(this.compare()); }
    }
    if (this.peek.kind !== 'rp') throw new FormulaError(`Thiếu dấu ')' của hàm ${name}.`, this.peek.pos);
    this.i++;
    this.depth--;
    const arity = (min: number, max: number) => {
      if (args.length < min || args.length > max)
        throw new FormulaError(min === max ? `Hàm ${name} cần ${min} đối số.` : `Hàm ${name} cần từ ${min} đến ${max} đối số.`, at.pos);
    };
    switch (name) {
      case 'PI': arity(0, 0); return PI;
      case 'ABS': arity(1, 1); return abs(args[0]);
      case 'MIN': arity(1, 50); return args.reduce((a, b) => (b < a ? b : a));
      case 'MAX': arity(1, 50); return args.reduce((a, b) => (b > a ? b : a));
      case 'IF': arity(3, 3); return args[0] !== 0n ? args[1] : args[2];
      case 'SQRT':
        arity(1, 1);
        if (args[0] < 0n) throw new FormulaError('Không lấy căn bậc hai của số âm.', at.pos);
        return sqrt(args[0]);
      default: { // ROUND
        arity(1, 2);
        const digits = args.length === 2 ? args[1] : 0n;
        if (digits % S !== 0n || digits < -10n * S || digits > 10n * S) throw new FormulaError('Số chữ số làm tròn phải là số nguyên từ -10 đến 10.', at.pos);
        return roundDec(args[0], Number(digits / S));
      }
    }
  }
}

export type FormulaVars = Record<string, number | string | null | undefined>;

/** Exact value of a formula as a decimal (BigInt × 10^20). Throws FormulaError. */
export function evaluateDec(formula: string | null | undefined, variables: FormulaVars = {}): Dec {
  if (!formula || !formula.trim()) throw new FormulaError('Công thức trống.', 0);
  if (formula.length > MAX_LENGTH) throw new FormulaError(`Công thức tối đa ${MAX_LENGTH} ký tự.`, MAX_LENGTH);
  const vars = new Map<string, Dec | null>();
  for (const [k, v] of Object.entries(variables)) vars.set(k.toUpperCase(), toDec(v));
  const p = new Parser(tokenize(formula), vars);
  const value = p.compare();
  p.expectEnd();
  return value;
}

/** Value of a formula as text (exact) – e.g. evaluate('0.1+0.2') === '0.3'. */
export const evaluate = (formula: string | null | undefined, variables: FormulaVars = {}) => decToString(evaluateDec(formula, variables));

/** Variables a formula refers to, upper case, in order of first use (functions and PI excluded). Never throws on a bad formula. */
export function formulaVariables(formula: string | null | undefined): string[] {
  if (!formula || !formula.trim()) return [];
  let tokens: Token[];
  try { tokens = tokenize(formula); } catch { return []; }
  const names: string[] = [];
  tokens.forEach((t, i) => {
    if (t.kind !== 'name') return;
    const up = t.text.toUpperCase();
    if (tokens[i + 1]?.kind === 'lp' || up === 'PI') return;
    if (!names.includes(up)) names.push(up);
  });
  return names;
}

// ------------------------------------------------------------------ takeoff
export interface TakeoffLineValues {
  formula?: string | null; d1?: number | string | null; d2?: number | string | null; d3?: number | string | null; count?: number | string | null; isDeduction?: boolean;
}
export class TakeoffError extends Error {
  constructor(public line: number, public field: string, message: string) { super(message); this.name = 'TakeoffError'; }
}
export const TAKEOFF_MAX_LINES = 2000;
const MAX_VALUE = 9_999_999_999_999n * S;

/** Result of one takeoff line: the formula over D1, D2, D3, N, or the product of the values entered. Never negative (use a deduction line). */
export function takeoffLineResult(line: TakeoffLineValues, index = 0): Dec {
  const vals: [string, Dec | null][] = [];
  for (const [name, raw] of [['d1', line.d1], ['d2', line.d2], ['d3', line.d3], ['count', line.count]] as const) {
    let v: Dec | null;
    try { v = toDec(raw); } catch { throw new TakeoffError(index, name, 'Số không hợp lệ.'); }
    if (v != null && abs(v) > MAX_VALUE) throw new TakeoffError(index, name, 'Giá trị quá lớn.');
    vals.push([name, v]);
  }
  const [d1, d2, d3, n] = vals.map(v => v[1]);
  if (n != null && n < 0n) throw new TakeoffError(index, 'count', 'Số lượng (N) không được âm.');
  let result: Dec;
  if (line.formula && line.formula.trim()) {
    try {
      result = evaluateDec(line.formula, { D1: d1 == null ? null : decToString(d1), D2: d2 == null ? null : decToString(d2), D3: d3 == null ? null : decToString(d3), N: n == null ? null : decToString(n) });
    } catch (e) { throw new TakeoffError(index, 'formula', e instanceof Error ? e.message : String(e)); }
  } else {
    const factors = [d1, d2, d3, n].filter((v): v is Dec => v != null);
    if (factors.length === 0) throw new TakeoffError(index, 'd1', 'Nhập kích thước (D1, D2, D3), số lượng N hoặc công thức.');
    try { result = factors.reduce((a, b) => mul(a, b), S); } catch { throw new TakeoffError(index, 'd1', 'Kết quả quá lớn.'); }
  }
  result = roundDec(result, 6);
  if (result < 0n) throw new TakeoffError(index, 'formula', 'Kết quả âm – dùng dòng trừ (đánh dấu “Trừ”) thay cho số âm.');
  if (result > MAX_VALUE) throw new TakeoffError(index, 'formula', 'Kết quả quá lớn.');
  return result;
}

export interface TakeoffPreview {
  /** per line: exact result text, or the error of that line */
  lines: { result: string | null; error: string | null; field: string | null }[];
  /** item quantity (rounded to the quantity decimals) when every line is valid */
  quantity: string | null;
  error: string | null;
}

/** Preview of a whole takeoff: every line is evaluated on its own so all errors show at once. */
export function previewTakeoff(lines: TakeoffLineValues[], decimals: number): TakeoffPreview {
  let plus = 0n, minus = 0n, failed = false;
  const out = lines.map((l, i) => {
    try {
      const r = takeoffLineResult(l, i);
      if (l.isDeduction) minus += r; else plus += r;
      return { result: decToString(r), error: null, field: null };
    } catch (e) {
      failed = true;
      return e instanceof TakeoffError ? { result: null, error: e.message, field: e.field } : { result: null, error: String(e), field: null };
    }
  });
  if (lines.length > TAKEOFF_MAX_LINES) return { lines: out, quantity: null, error: `Tối đa ${TAKEOFF_MAX_LINES.toLocaleString('vi-VN')} dòng diễn giải cho một công tác.` };
  if (failed) return { lines: out, quantity: null, error: null };
  const qty = roundDec(plus - minus, decimals);
  if (qty < 0n) return { lines: out, quantity: null, error: 'Tổng khối lượng trừ lớn hơn khối lượng cộng – khối lượng công tác bị âm.' };
  return { lines: out, quantity: decToString(qty), error: null };
}
