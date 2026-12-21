import type { BoqSheet, BoqSheetRow, BoqSheetRowInput } from '../../types/estimation';

/**
 * The estimate sheet in the browser (docs/19 §5.1) – pure functions, no React, so every editing rule is unit-tested.
 * Rows are kept in display order (depth-first, siblings by sort order). Quantities and prices stay text ("12.5") while editing so no value is ever
 * rounded by floating point before the server sees it; the server recomputes amounts and totals.
 */
export interface SheetRow {
  key: string; id: number | null; parentKey: string | null; itemNo: string; itemType: string; workCode: string; description: string;
  specification: string | null; uomId: number | null; uomCode: string; quantity: string; unitPrice: string; quantitySource: string; takeoffLines: number;
  /** MANUAL, or ANALYSIS: the unit price comes from the unit price analysis and is changed there only (V077). */
  priceSource: string; analysisComponents: number;
  note: string; sortOrder: number; materialId: number | null; costCodeId: number | null; wbsItemId: number | null;
}

export type ColKey = 'itemNo' | 'workCode' | 'description' | 'uomCode' | 'quantity' | 'unitPrice' | 'amount' | 'note';
export interface SheetCol { key: ColKey; header: string; width: number; align?: 'right'; readOnly?: boolean }
export const COLS: SheetCol[] = [
  { key: 'itemNo', header: 'STT', width: 84 },
  { key: 'workCode', header: 'Mã hiệu', width: 112 },
  { key: 'description', header: 'Nội dung công việc', width: 380 },
  { key: 'uomCode', header: 'ĐVT', width: 72 },
  { key: 'quantity', header: 'Khối lượng', width: 120, align: 'right' },
  { key: 'unitPrice', header: 'Đơn giá', width: 140, align: 'right' },
  { key: 'amount', header: 'Thành tiền', width: 160, align: 'right', readOnly: true },
  { key: 'note', header: 'Ghi chú', width: 200 },
];
export const isSection = (r: SheetRow) => r.itemType === 'SECTION';

/**
 * Is a cell editable? Sections have no unit, quantity or price; a quantity from takeoff is changed in the takeoff panel only, a unit price from the
 * unit price analysis in the analysis dialog only.
 */
export function cellEditable(r: SheetRow, col: ColKey): boolean {
  if (col === 'amount') return false;
  if (isSection(r) && (col === 'uomCode' || col === 'quantity' || col === 'unitPrice')) return false;
  if (col === 'quantity' && r.quantitySource === 'TAKEOFF') return false;
  if (col === 'unitPrice' && r.priceSource === 'ANALYSIS') return false;
  return true;
}

// ------------------------------------------------------------------ numbers
/**
 * Parses a typed or pasted number to plain decimal text ("1250.5"). Vietnamese format first, as everywhere in Conbase: "1.250.000" and "0,5";
 * a dot followed by groups of exactly three digits is a thousands separator, any other dot is a decimal point ("2.5" from an English Excel);
 * with both signs, the last one is the decimal separator. Returns '' for empty and null for text that is not a number.
 */
export function parseSheetNumber(input: string): string | null {
  let t = input.trim().replace(/[\s\u00a0₫]/g, '');
  if (t === '') return '';
  const neg = t.startsWith('-');
  if (neg || t.startsWith('+')) t = t.slice(1);
  const lastDot = t.lastIndexOf('.'), lastComma = t.lastIndexOf(',');
  let intPart: string, frac = '';
  if (lastDot >= 0 && lastComma >= 0) {
    const dec = lastDot > lastComma ? '.' : ',', thou = dec === '.' ? ',' : '.';
    const [a, b = ''] = t.split(dec);
    if (t.split(dec).length > 2) return null;
    intPart = a.split(thou).join(''); frac = b;
  } else if (lastComma >= 0) {
    if (t.split(',').length > 2) return null;
    [intPart, frac = ''] = t.split(',');
  } else if (lastDot >= 0) {
    if (/^\d{1,3}(\.\d{3})+$/.test(t)) intPart = t.split('.').join('');
    else { if (t.split('.').length > 2) return null; [intPart, frac = ''] = t.split('.'); }
  } else intPart = t;
  if (!/^\d*$/.test(intPart) || !/^\d*$/.test(frac) || (intPart === '' && frac === '')) return null;
  const i = intPart.replace(/^0+(?=\d)/, '') || '0';
  const f = frac.replace(/0+$/, '');
  const out = f ? `${i}.${f}` : i;
  return neg && out !== '0' ? `-${out}` : out;
}

const decimals = (s: string) => (s.includes('.') ? s.length - s.indexOf('.') - 1 : 0);
/** Display amount of a line (quantity × price). Display only – the server computes the stored amount exactly. */
export const lineAmount = (r: SheetRow) => (isSection(r) ? 0 : (Number(r.quantity) || 0) * (Number(r.unitPrice) || 0));

// ------------------------------------------------------------------ load
let seq = 0;
export const newKey = () => `n${Date.now().toString(36)}${(++seq).toString(36)}`;
const keyOf = (id: number) => `i${id}`;

/** Pushes into the list of a map key (no array copy per item: grouping 100 000 lines stays linear). */
function push<K, V>(m: Map<K, V[]>, k: K, v: V) { const l = m.get(k); if (l) l.push(v); else m.set(k, [v]); }

/** Lines read per request when the sheet is loaded (the server returns at most 50 000 per read). */
export const SHEET_PAGE = 20_000;

/**
 * D4-02: loads every line of the sheet in pages (an estimate can have 100 000 lines; one read returns at most 50 000). The pages must come from the
 * same content revision – if the sheet changed in between (someone saved), the load starts again so the screen never mixes two states.
 */
export async function loadSheetPages(fetchPage: (offset: number, limit: number) => Promise<BoqSheet>, pageSize = SHEET_PAGE, maxRestarts = 3): Promise<BoqSheet> {
  for (let attempt = 0; ; attempt++) {
    const first = await fetchPage(0, pageSize);
    const rows = first.rows.slice();
    let changed = false;
    while (rows.length < first.total) {
      const page = await fetchPage(rows.length, pageSize);
      if (page.contentRevision !== first.contentRevision || page.total !== first.total) { changed = true; break; }
      if (page.rows.length === 0) break;
      for (const r of page.rows) rows.push(r);
    }
    if (!changed) return { ...first, offset: 0, rows };
    if (attempt >= maxRestarts) throw new Error('Bảng dự toán đang được người khác lưu liên tục – thử tải lại sau ít phút.');
  }
}

export function fromServer(rows: BoqSheetRow[]): SheetRow[] {
  const kids = new Map<number | null, BoqSheetRow[]>();
  const ids = new Set(rows.map(r => r.id));
  for (const r of rows) push(kids, r.parentItemId != null && ids.has(r.parentItemId) ? r.parentItemId : null, r);
  for (const l of kids.values()) l.sort((a, b) => a.sortOrder - b.sortOrder || a.id - b.id);
  const out: SheetRow[] = [];
  const walk = (p: number | null) => {
    for (const r of kids.get(p) ?? []) {
      out.push({
        key: keyOf(r.id), id: r.id, parentKey: r.parentItemId != null && ids.has(r.parentItemId) ? keyOf(r.parentItemId) : null, itemNo: r.itemNo, itemType: r.itemType,
        workCode: r.workCode ?? '', description: r.description, specification: r.specification, uomId: r.uomId, uomCode: r.uomCode ?? '',
        quantity: String(r.quantity), unitPrice: String(r.unitPrice), quantitySource: r.quantitySource, takeoffLines: r.takeoffLines,
        priceSource: r.priceSource ?? 'MANUAL', analysisComponents: r.analysisComponents ?? 0, note: r.note ?? '',
        sortOrder: r.sortOrder, materialId: r.materialId, costCodeId: r.costCodeId, wbsItemId: r.wbsItemId,
      });
      walk(r.id);
    }
  };
  walk(null);
  return out;
}

// ------------------------------------------------------------------ tree helpers
export function depths(rows: SheetRow[]): number[] {
  const d = new Map<string, number>();
  return rows.map(r => { const v = r.parentKey ? (d.get(r.parentKey) ?? 0) + 1 : 0; d.set(r.key, v); return v; });
}
/** Index just after the subtree that starts at i. */
export function subtreeEnd(rows: SheetRow[], i: number): number {
  const inside = new Set([rows[i].key]);
  let j = i + 1;
  while (j < rows.length && rows[j].parentKey && inside.has(rows[j].parentKey!)) { inside.add(rows[j].key); j++; }
  return j;
}
/** Section totals = sum of their descendants; a line's total is its amount. */
export function rowTotals(rows: SheetRow[]): number[] {
  const totals = rows.map(r => lineAmount(r));
  const idx = new Map(rows.map((r, i) => [r.key, i]));
  for (let i = rows.length - 1; i >= 0; i--) { const p = rows[i].parentKey; if (p != null && idx.has(p)) totals[idx.get(p)!] += totals[i]; }
  return totals;
}

// ------------------------------------------------------------------ editing
export interface Uom { id: number; uomCode: string }
export type CellResult = { rows: SheetRow[]; error?: string };

/** The line with text written into a cell (or the error); null when the cell cannot be written. */
function cellPatch(r: SheetRow | undefined, col: ColKey, text: string, uoms: Uom[]): { row: SheetRow } | { error: string } | null {
  if (!r || !cellEditable(r, col)) return null;
  let patch: Partial<SheetRow>;
  switch (col) {
    case 'quantity': case 'unitPrice': {
      const v = parseSheetNumber(text);
      if (v === null) return { error: `“${text}” không phải là số.` };
      if (v.startsWith('-')) return { error: col === 'quantity' ? 'Khối lượng không được âm.' : 'Đơn giá không được âm.' };
      if (decimals(v) > (col === 'quantity' ? 6 : 4)) return { error: col === 'quantity' ? 'Khối lượng tối đa 6 chữ số thập phân.' : 'Đơn giá tối đa 4 chữ số thập phân.' };
      patch = { [col]: v === '' ? '0' : v };
      break;
    }
    case 'uomCode': {
      const t = text.trim();
      if (t === '') { patch = { uomCode: '', uomId: null }; break; }
      const u = uoms.find(x => x.uomCode.toLowerCase() === t.toLowerCase());
      if (!u) return { error: `Không có đơn vị tính “${t}” trong danh mục.` };
      patch = { uomCode: u.uomCode, uomId: u.id };
      break;
    }
    case 'workCode': patch = { workCode: text.trim().toUpperCase() }; break;
    default: patch = { [col]: col === 'description' ? text.replace(/\s+/g, ' ').trim() : text.trim() };
  }
  return { row: { ...r, ...patch } };
}

/** Writes text into a cell; numbers are normalized, the unit is matched to the catalogue (case-insensitive). */
export function setCell(rows: SheetRow[], i: number, col: ColKey, text: string, uoms: Uom[]): CellResult {
  const p = cellPatch(rows[i], col, text, uoms);
  if (!p) return { rows };
  if ('error' in p) return { rows, error: p.error };
  const next = rows.slice();
  next[i] = p.row;
  return { rows: next };
}

/** Inserts a new line: inside a section as its first child, otherwise after the line's subtree as a sibling. */
export function insertRow(rows: SheetRow[], at: number, itemType = 'WORK'): { rows: SheetRow[]; index: number } {
  const anchor = rows[at];
  const row: SheetRow = {
    key: newKey(), id: null, parentKey: null, itemNo: '', itemType, workCode: '', description: '', specification: null, uomId: null, uomCode: '',
    quantity: '0', unitPrice: '0', quantitySource: 'MANUAL', takeoffLines: 0, priceSource: 'MANUAL', analysisComponents: 0, note: '', sortOrder: 0, materialId: null, costCodeId: null, wbsItemId: null,
  };
  if (!anchor) return { rows: [...rows, row], index: rows.length };
  let pos: number;
  if (isSection(anchor) && itemType !== 'SECTION') { row.parentKey = anchor.key; pos = at + 1; } else { row.parentKey = anchor.parentKey; pos = subtreeEnd(rows, at); }
  const next = rows.slice();
  next.splice(pos, 0, row);
  return { rows: next, index: pos };
}

/** Removes the lines and everything under them; returns the removed rows too (to know which saved ids to delete). */
export function deleteRows(rows: SheetRow[], indexes: number[]): { rows: SheetRow[]; removed: SheetRow[] } {
  const gone = new Set<string>();
  for (const i of indexes) if (rows[i]) gone.add(rows[i].key);
  const removed: SheetRow[] = [];
  const next = rows.filter(r => {
    if (gone.has(r.key) || (r.parentKey && gone.has(r.parentKey))) { gone.add(r.key); removed.push(r); return false; }
    return true;
  });
  return { rows: next, removed };
}

/** Indent: the line goes under the section just above it (same level). Only a section holds lines. */
export function indent(rows: SheetRow[], i: number): CellResult {
  const r = rows[i];
  if (!r) return { rows };
  let j = i - 1;
  while (j >= 0 && rows[j].parentKey !== r.parentKey) j--;
  if (j < 0) return { rows, error: 'Không có hạng mục ở trên để đưa vào.' };
  if (!isSection(rows[j])) return { rows, error: 'Chỉ đưa được vào trong một hạng mục (dòng loại Hạng mục).' };
  const next = rows.slice();
  next[i] = { ...r, parentKey: rows[j].key };
  return { rows: next };
}

/** Outdent: the line (with its subtree) goes up one level, placed right after its former section. */
export function outdent(rows: SheetRow[], i: number): CellResult {
  const r = rows[i];
  if (!r?.parentKey) return { rows, error: r ? 'Dòng đã ở cấp ngoài cùng.' : undefined };
  const pi = rows.findIndex(x => x.key === r.parentKey);
  const end = subtreeEnd(rows, i);
  const block = rows.slice(i, end);
  block[0] = { ...r, parentKey: rows[pi].parentKey };
  const rest = [...rows.slice(0, i), ...rows.slice(end)];
  const at = subtreeEnd(rest, rest.findIndex(x => x.key === rows[pi].key));
  rest.splice(at, 0, ...block);
  return { rows: rest };
}

/** Moves a line (with its subtree) one place up or down among its siblings. */
export function move(rows: SheetRow[], i: number, dir: -1 | 1): { rows: SheetRow[]; index: number } {
  const r = rows[i];
  if (!r) return { rows, index: i };
  const siblings = rows.map((x, k) => [x, k] as const).filter(([x]) => x.parentKey === r.parentKey).map(([, k]) => k);
  const pos = siblings.indexOf(i);
  const other = siblings[pos + dir];
  if (other === undefined) return { rows, index: i };
  const [first, second] = dir === -1 ? [other, i] : [i, other];
  const a = rows.slice(first, subtreeEnd(rows, first)), b = rows.slice(second, subtreeEnd(rows, second));
  const next = [...rows.slice(0, first), ...b, ...a, ...rows.slice(first + a.length + b.length)];
  return { rows: next, index: dir === -1 ? first : first + b.length };
}

/** Changes the type of a line. A section loses unit, quantity and price; a line with children cannot stop being a section. */
export function setType(rows: SheetRow[], i: number, itemType: string): CellResult {
  const r = rows[i];
  if (!r || r.itemType === itemType) return { rows };
  if (isSection(r) && rows.some(x => x.parentKey === r.key)) return { rows, error: 'Hạng mục còn dòng con – chuyển các dòng con ra trước.' };
  if (itemType === 'SECTION' && r.quantitySource === 'TAKEOFF') return { rows, error: 'Dòng có diễn giải khối lượng không đổi thành hạng mục được.' };
  if (itemType === 'SECTION' && r.priceSource === 'ANALYSIS') return { rows, error: 'Dòng có phân tích đơn giá không đổi thành hạng mục được – bỏ phân tích trước.' };
  const next = rows.slice();
  next[i] = itemType === 'SECTION' ? { ...r, itemType, uomId: null, uomCode: '', quantity: '0', unitPrice: '0' } : { ...r, itemType };
  return { rows: next };
}

/** Ctrl+D: copies the first cell of the range down to the other rows (only editable cells change). One copy of the sheet, not one per cell. */
export function fillDown(rows: SheetRow[], r1: number, r2: number, cols: ColKey[], uoms: Uom[]): CellResult {
  let next: SheetRow[] | null = null;
  for (const c of cols) {
    const src = rows[r1];
    if (!src || c === 'amount') continue;
    const text = cellText(src, c);
    for (let i = r1 + 1; i <= r2; i++) {
      const p = cellPatch((next ?? rows)[i], c, text, uoms);
      if (!p) continue;
      if ('error' in p) return { rows, error: p.error };
      next ??= rows.slice();
      next[i] = p.row;
    }
  }
  return { rows: next ?? rows };
}

/** Raw text of a cell (numbers with '.', no grouping) – what is copied and what the editor starts from. */
export function cellText(r: SheetRow, c: ColKey): string {
  if (c === 'amount') return isSection(r) ? '' : String(lineAmount(r));
  if (isSection(r) && (c === 'quantity' || c === 'unitPrice')) return '';
  return String(r[c] ?? '');
}

/** TSV (Excel clipboard) → cells; quoted fields may hold tabs, new lines and doubled quotes. */
export function parseTsv(text: string): string[][] {
  const rows: string[][] = [];
  let row: string[] = [], cell = '', i = 0, quoted = false;
  const s = text.replace(/\r\n?/g, '\n');
  while (i < s.length) {
    const c = s[i];
    if (quoted) {
      if (c === '"' && s[i + 1] === '"') { cell += '"'; i += 2; continue; }
      if (c === '"') { quoted = false; i++; continue; }
      cell += c; i++; continue;
    }
    if (c === '"' && cell === '') { quoted = true; i++; continue; }
    if (c === '\t') { row.push(cell); cell = ''; i++; continue; }
    if (c === '\n') { row.push(cell); rows.push(row); row = []; cell = ''; i++; continue; }
    cell += c; i++;
  }
  if (cell !== '' || row.length) { row.push(cell); rows.push(row); }
  return rows;
}

export function toTsv(rows: SheetRow[], r1: number, r2: number, c1: number, c2: number): string {
  const q = (v: string) => (/[\t\n"]/.test(v) ? `"${v.replace(/"/g, '""')}"` : v);
  const out: string[] = [];
  for (let i = r1; i <= r2; i++) out.push(COLS.slice(c1, c2 + 1).map(c => q(cellText(rows[i], c.key))).join('\t'));
  return out.join('\n');
}

/**
 * Pastes a TSV block at (r, c). Rows missing at the bottom are added as lines next to the last one. Cells that cannot be written (sections,
 * takeoff quantities, Thành tiền) are skipped; every invalid value is reported with its line so nothing is half-understood silently.
 */
export function pasteTsv(rows: SheetRow[], r: number, c: number, text: string, uoms: Uom[]): { rows: SheetRow[]; errors: string[]; lastRow: number } {
  const data = parseTsv(text);
  let next = rows;
  let owned = false;
  const errors: string[] = [];
  for (let k = 0; k < data.length; k++) {
    let i = r + k;
    if (i >= next.length) {
      const res = insertRow(next, next.length - 1, 'WORK');
      next = res.rows; i = res.index; owned = true;
    }
    data[k].forEach((v, m) => {
      const col = COLS[c + m];
      if (!col || col.readOnly) return;
      const p = cellPatch(next[i], col.key, v, uoms);
      if (!p) return;
      if ('error' in p) { errors.push(`Dòng ${i + 1}, ${col.header}: ${p.error}`); return; }
      if (!owned) { next = next.slice(); owned = true; } // one copy for the whole paste, not one per cell
      next[i] = p.row;
    });
  }
  return { rows: next, errors, lastRow: Math.min(next.length - 1, r + data.length - 1) };
}

/** Numbers every line by its place in the tree: 1, 1.1, 1.2, 1.2.1, 2 … */
export function renumber(rows: SheetRow[]): SheetRow[] {
  const counters = new Map<string | null, number>();
  const nos = new Map<string, string>();
  return rows.map(r => {
    const n = (counters.get(r.parentKey) ?? 0) + 1;
    counters.set(r.parentKey, n);
    const no = r.parentKey ? `${nos.get(r.parentKey)}.${n}` : String(n);
    nos.set(r.key, no);
    return no === r.itemNo ? r : { ...r, itemNo: no };
  });
}

// ------------------------------------------------------------------ save
/** Light checks before sending (the server repeats all of them): number, description, unique number. Keyed by row key. */
export function validate(rows: SheetRow[]): Map<string, Partial<Record<ColKey, string>>> {
  const errs = new Map<string, Partial<Record<ColKey, string>>>();
  const add = (k: string, c: ColKey, m: string) => errs.set(k, { ...errs.get(k), [c]: m });
  const seen = new Map<string, string>();
  const sections = new Set(rows.filter(isSection).map(r => r.key)); // a lookup, not a scan per line (quadratic at 100 000 lines)
  for (const r of rows) {
    const no = r.itemNo.trim();
    if (!no) add(r.key, 'itemNo', 'Nhập số thứ tự (STT).');
    else if (seen.has(no.toLowerCase())) add(r.key, 'itemNo', `STT ${no} bị trùng.`);
    else seen.set(no.toLowerCase(), r.key);
    if (!r.description.trim()) add(r.key, 'description', 'Nhập nội dung công việc.');
    if (r.parentKey && !sections.has(r.parentKey)) add(r.key, 'itemNo', 'Dòng cha phải là hạng mục.');
  }
  return errs;
}

export const MAX_SORT_ORDER = 1_000_000;
/**
 * Sort orders that make the server keep the display order (siblings are ordered by sort order). Saved lines keep their value while it still
 * increases and leaves room for the new lines before them; new or moved lines are spread in the gaps – so inserting one line in a 10 000-line
 * sheet changes one line, not all of them. Only when no room is left is the group renumbered by tens.
 */
export function assignSortOrders(rows: SheetRow[]): SheetRow[] {
  const groups = new Map<string | null, number[]>();
  rows.forEach((r, i) => push(groups, r.parentKey, i));
  const so = rows.map(r => r.sortOrder);
  for (const idxs of groups.values()) {
    let prev = -1;
    let pending: number[] = [];
    for (const i of idxs) {
      const r = rows[i];
      if (r.id != null && r.sortOrder > prev + pending.length) {
        const step = (r.sortOrder - prev) / (pending.length + 1);
        pending.forEach((k, n) => { so[k] = Math.floor(prev + step * (n + 1)); });
        prev = r.sortOrder; pending = [];
      } else pending.push(i);
    }
    pending.forEach((k, n) => { so[k] = prev + 10 * (n + 1); });
    if (idxs.some(i => so[i] > MAX_SORT_ORDER)) idxs.forEach((i, n) => { so[i] = 10 * (n + 1); });
  }
  return rows.map((r, i) => (so[i] === r.sortOrder ? r : { ...r, sortOrder: so[i] }));
}

const same = (a: SheetRow, b: SheetRow) =>
  a.parentKey === b.parentKey && a.itemNo === b.itemNo && a.itemType === b.itemType && a.workCode === b.workCode && a.description === b.description &&
  a.uomId === b.uomId && a.quantity === b.quantity && a.unitPrice === b.unitPrice && a.note === b.note && a.sortOrder === b.sortOrder;

export interface PendingBatch { upserts: { row: SheetRow; input: BoqSheetRowInput }[]; deletes: number[] }

/**
 * Changes since the last save, split in batches of at most `size` lines (the server takes 5 000). New lines come after their new parent, and a later
 * batch refers to a parent saved in an earlier one by key – the caller swaps keys for ids with the previous result (see resolveParents).
 */
export function diff(base: Map<string, SheetRow>, rows: SheetRow[], size = 5000): PendingBatch[] {
  const ordered = assignSortOrders(rows);
  const present = new Set(ordered.map(r => r.key));
  const deletes = [...base.values()].filter(r => r.id != null && !present.has(r.key)).map(r => r.id!);
  const changed = ordered.filter(r => { const b = base.get(r.key); return !b || !same(b, r); });
  const batches: PendingBatch[] = [];
  const idOf = (k: string | null) => (k && k.startsWith('i') ? Number(k.slice(1)) : null);
  for (let i = 0; i < Math.max(1, changed.length); i += size) {
    const part = changed.slice(i, i + size);
    batches.push({
      deletes: i === 0 ? deletes : [],
      upserts: part.map(r => ({
        row: r,
        input: {
          id: r.id, key: r.id == null ? r.key : null, parentItemId: idOf(r.parentKey), parentKey: r.parentKey && !r.parentKey.startsWith('i') ? r.parentKey : null,
          itemNo: r.itemNo.trim(), itemType: r.itemType, description: r.description.trim(), specification: r.specification, uomId: isSection(r) ? null : r.uomId,
          quantity: isSection(r) ? 0 : Number(r.quantity), unitPrice: isSection(r) ? 0 : Number(r.unitPrice), materialId: r.materialId, costCodeId: r.costCodeId,
          sortOrder: r.sortOrder, wbsItemId: r.wbsItemId, workCode: r.workCode.trim() || null, note: r.note.trim() || null,
        },
      })),
    });
  }
  return batches.filter(b => b.upserts.length || b.deletes.length);
}

/** Lines of a later batch whose new parent was saved by an earlier one get the parent's id. */
export function resolveParents(batch: PendingBatch, keys: Record<string, number>): PendingBatch {
  return {
    ...batch,
    upserts: batch.upserts.map(u => (u.input.parentKey && keys[u.input.parentKey] != null
      ? { ...u, input: { ...u.input, parentItemId: keys[u.input.parentKey], parentKey: null } } : u)),
  };
}

/**
 * After one saved batch: new lines get their ids (key `i<id>`), the saved values become the base, deleted lines leave it. Lines edited while the
 * save was running keep the edit (only their identity and sort order change), so typing never stops while autosave runs.
 */
export function applySaved(rows: SheetRow[], base: Map<string, SheetRow>, saved: SheetRow[], deleted: number[], keys: Record<string, number>)
  : { rows: SheetRow[]; base: Map<string, SheetRow> } {
  const rename = new Map(Object.entries(keys).map(([k, id]) => [k, `i${id}`]));
  const fix = (r: SheetRow): SheetRow => {
    const key = rename.get(r.key) ?? r.key, parentKey = r.parentKey ? rename.get(r.parentKey) ?? r.parentKey : null;
    const id = key.startsWith('i') ? Number(key.slice(1)) : null;
    return key === r.key && parentKey === r.parentKey && id === r.id ? r : { ...r, key, parentKey, id };
  };
  const gone = new Set(deleted.map(id => `i${id}`));
  const next = new Map<string, SheetRow>();
  for (const [k, r] of base) if (!gone.has(k)) next.set(k, r);
  const savedOrder = new Map<string, number>();
  for (const s of saved) { const f = fix(s); next.delete(s.key); next.set(f.key, f); savedOrder.set(s.key, s.sortOrder); }
  return {
    rows: rows.map(r => { const so = savedOrder.get(r.key); return fix(so !== undefined && so !== r.sortOrder ? { ...r, sortOrder: so } : r); }),
    base: next,
  };
}

/** Gives saved lines their ids in an older snapshot too (undo/redo history), so undoing after a save edits the saved line, never re-creates it. */
export function renameKeys(rows: SheetRow[], keys: Record<string, number>): SheetRow[] {
  if (!Object.keys(keys).length) return rows;
  const rename = new Map(Object.entries(keys).map(([k, id]) => [k, `i${id}`]));
  let changed = false;
  const out = rows.map(r => {
    const key = rename.get(r.key), parentKey = r.parentKey ? rename.get(r.parentKey) : undefined;
    if (!key && !parentKey) return r;
    changed = true;
    return { ...r, key: key ?? r.key, id: key ? Number(key.slice(1)) : r.id, parentKey: parentKey ?? r.parentKey };
  });
  return changed ? out : rows;
}

/** Applies server-owned facts of one line (quantity from takeoff) to a snapshot – current rows, the saved base and the undo history alike. */
export function patchRow(rows: SheetRow[], key: string, patch: Partial<SheetRow>): SheetRow[] {
  const i = rows.findIndex(r => r.key === key);
  if (i < 0) return rows;
  const next = rows.slice();
  next[i] = { ...rows[i], ...patch };
  return next;
}
