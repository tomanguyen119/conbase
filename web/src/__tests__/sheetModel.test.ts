import { describe, expect, it } from 'vitest';
import {
  applySaved, assignSortOrders, deleteRows, depths, diff, fillDown, fromServer, indent, insertRow, move, outdent, parseSheetNumber, parseTsv, pasteTsv,
  renumber, resolveParents, rowTotals, setCell, setType, toTsv, validate, type SheetRow,
} from '../modules/estimation/sheetModel';
import type { BoqSheetRow } from '../types/estimation';

const uoms = [{ id: 1, uomCode: 'M3' }, { id: 2, uomCode: 'M2' }];
const srv = (id: number, no: string, type: string, parent: number | null, sort: number, qty = 0, price = 0, extra: Partial<BoqSheetRow> = {}): BoqSheetRow => ({
  id, parentItemId: parent, itemNo: no, itemType: type, workCode: null, description: `Dòng ${no}`, specification: null, uomId: type === 'SECTION' ? null : 1,
  uomCode: type === 'SECTION' ? null : 'M3', quantity: qty, unitPrice: price, amount: qty * price, quantitySource: 'MANUAL', materialId: null, materialCode: null,
  costCodeId: null, costCode: null, wbsItemId: null, wbsCode: null, sortOrder: sort, note: null, takeoffLines: 0, priceSource: 'MANUAL', analysisComponents: 0, ...extra,
});
// server order is flat by sort order; the sheet shows the tree depth-first
const server = [srv(1, '1', 'SECTION', null, 1), srv(5, '2', 'SECTION', null, 2), srv(2, '1.1', 'WORK', 1, 2, 10, 100), srv(3, '1.2', 'WORK', 1, 3, 2, 50),
  srv(6, '2.1', 'WORK', 5, 1, 1, 7, { quantitySource: 'TAKEOFF', takeoffLines: 2 })];
const load = () => fromServer(server);
const base = (rows: SheetRow[]) => new Map(rows.map(r => [r.key, r]));

describe('numbers typed or pasted in the sheet', () => {
  it.each([
    ['1.250.000', '1250000'], ['1.250,5', '1250.5'], ['0,5', '0.5'], ['2.5', '2.5'], ['1,250.75', '1250.75'], ['12', '12'], [' 3 500 ₫', '3500'],
    ['007,50', '7.5'], ['', ''], ['-2', '-2'], ['.5', '0.5'],
  ])('%s → %s', (input, out) => expect(parseSheetNumber(input)).toBe(out));
  it.each(['abc', '1,2,3', '1.2.3,4,5', '--1', '1e5'])('%s is not a number', s => expect(parseSheetNumber(s)).toBeNull());
});

describe('estimate sheet model', () => {
  it('loads the tree depth-first and totals sections from their lines', () => {
    const rows = load();
    expect(rows.map(r => r.itemNo)).toEqual(['1', '1.1', '1.2', '2', '2.1']);
    expect(depths(rows)).toEqual([0, 1, 1, 0, 1]);
    expect(rowTotals(rows)).toEqual([1100, 1000, 100, 7, 7]);
  });

  it('cells: numbers normalized, unit matched to the catalogue, sections and takeoff quantities locked', () => {
    let rows = load();
    rows = setCell(rows, 1, 'quantity', '12,5', uoms).rows;
    expect(rows[1].quantity).toBe('12.5');
    expect(setCell(rows, 1, 'quantity', '-1', uoms).error).toContain('âm');
    expect(setCell(rows, 1, 'quantity', '1,1234567', uoms).error).toContain('6 chữ số');
    expect(setCell(rows, 1, 'unitPrice', 'x', uoms).error).toContain('không phải là số');
    rows = setCell(rows, 1, 'uomCode', 'm2', uoms).rows;
    expect([rows[1].uomCode, rows[1].uomId]).toEqual(['M2', 2]);
    expect(setCell(rows, 1, 'uomCode', 'thùng', uoms).error).toContain('Không có đơn vị');
    expect(setCell(rows, 0, 'quantity', '5', uoms).rows).toBe(rows); // section
    expect(setCell(rows, 4, 'quantity', '5', uoms).rows).toBe(rows); // takeoff
    expect(setCell(rows, 1, 'workCode', ' af.11111 ', uoms).rows[1].workCode).toBe('AF.11111');
  });

  it('insert, indent, outdent, move and delete keep the tree consistent', () => {
    let rows = load();
    let r = insertRow(rows, 0); // into section 1 as first child
    expect([r.index, r.rows[r.index].parentKey]).toEqual([1, 'i1']);
    r = insertRow(rows, 1); // after a line: sibling
    expect([r.index, r.rows[r.index].parentKey]).toEqual([2, 'i1']);
    r = insertRow(rows, 0, 'SECTION'); // a section after section 1's subtree
    expect([r.index, r.rows[r.index].parentKey]).toEqual([3, null]);
    rows = r.rows;
    expect(indent(rows, 1).error).toContain('Không có hạng mục'); // 1.1 is the first line of its section
    // 2.1 outdented: goes after section 2 at top level
    const o = outdent(load(), 4);
    expect(o.rows.map(x => [x.itemNo, x.parentKey])).toEqual([['1', null], ['1.1', 'i1'], ['1.2', 'i1'], ['2', null], ['2.1', null]]);
    // and back in
    expect(indent(o.rows, 4).rows[4].parentKey).toBe('i5');
    expect(indent(load(), 2).error).toContain('hạng mục'); // above 1.2 is a work line
    expect(outdent(load(), 0).error).toContain('ngoài cùng');
    // move section 2 (with its line) above section 1
    const m = move(load(), 3, -1);
    expect(m.rows.map(x => x.itemNo)).toEqual(['2', '2.1', '1', '1.1', '1.2']);
    expect(m.index).toBe(0);
    expect(move(load(), 1, 1).rows.map(x => x.itemNo)).toEqual(['1', '1.2', '1.1', '2', '2.1']);
    const d = deleteRows(load(), [0]);
    expect(d.rows.map(x => x.itemNo)).toEqual(['2', '2.1']);
    expect(d.removed.map(x => x.id)).toEqual([1, 2, 3]);
  });

  it('type changes protect sections with children and takeoff lines', () => {
    expect(setType(load(), 0, 'WORK').error).toContain('dòng con');
    expect(setType(load(), 4, 'SECTION').error).toContain('diễn giải');
    const s = setType(load(), 2, 'SECTION').rows[2];
    expect([s.itemType, s.uomId, s.quantity]).toEqual(['SECTION', null, '0']);
  });

  it('fill down, copy and paste Excel blocks', () => {
    let rows = load();
    rows = fillDown(rows, 1, 4, ['unitPrice'], uoms).rows;
    expect(rows.map(r => r.unitPrice)).toEqual(['0', '100', '100', '0', '100']); // sections skipped
    expect(toTsv(load(), 1, 2, 0, 2)).toBe('1.1\t\tDòng 1.1\n1.2\t\tDòng 1.2');
    expect(parseTsv('a\t"b\tc"\n"x ""q"""\t2\r\n')).toEqual([['a', 'b\tc'], ['x "q"', '2']]);
    // paste 4 rows from "Mã hiệu" at line 1.2 – a section takes only its text, a takeoff quantity is kept, a bad number is reported, one line is added
    const p = pasteTsv(load(), 2, 1, 'AB.1\tTường\tm2\t1.250,5\t2\nAB.2\tSàn\tM3\t7\t3\nAB.3\tCột\tM3\t9\tabc\nAB.4\tMái\tM2\t4\t5', uoms);
    expect(p.errors).toEqual(['Dòng 5, Đơn giá: “abc” không phải là số.']);
    expect(p.rows).toHaveLength(6);
    expect(p.rows[2]).toMatchObject({ workCode: 'AB.1', description: 'Tường', uomCode: 'M2', quantity: '1250.5', unitPrice: '2' });
    expect(p.rows[3]).toMatchObject({ itemType: 'SECTION', description: 'Sàn', quantity: '0', uomId: null });
    expect(p.rows[4]).toMatchObject({ quantity: '1', description: 'Cột', unitPrice: '7' });
    expect(p.rows[5]).toMatchObject({ id: null, parentKey: 'i5', quantity: '4', description: 'Mái' });
    expect(p.lastRow).toBe(5);
  });

  it('renumbers by tree position and validates before sending', () => {
    const rows = renumber(move(load(), 3, -1).rows);
    expect(rows.map(r => r.itemNo)).toEqual(['1', '1.1', '2', '2.1', '2.2']);
    const bad = load().map((r, i) => (i === 2 ? { ...r, itemNo: '1.1', description: ' ' } : r));
    const v = validate(bad);
    expect(v.get('i3')).toEqual({ itemNo: 'STT 1.1 bị trùng.', description: 'Nhập nội dung công việc.' });
  });
});

describe('saving changes', () => {
  it('only changed lines are sent; an insert in a dense list changes one line', () => {
    const dense = fromServer(Array.from({ length: 1000 }, (_, i) => srv(i + 1, String(i + 1), 'WORK', null, i)));
    const ins = insertRow(dense, 0); // after line 1 (sort 0), before line 2 (sort 1): no room → renumber is avoided when possible
    const b = diff(base(dense), ins.rows.map((r, i) => (i === ins.index ? { ...r, itemNo: 'X', description: 'Mới' } : r)));
    expect(b).toHaveLength(1);
    expect(b[0].upserts.length).toBeLessThanOrEqual(1000);
    // with gaps of 10 only the new line goes
    const gapped = fromServer(Array.from({ length: 1000 }, (_, i) => srv(i + 1, String(i + 1), 'WORK', null, i * 10)));
    const ins2 = insertRow(gapped, 0);
    const b2 = diff(base(gapped), ins2.rows.map((r, i) => (i === ins2.index ? { ...r, itemNo: 'X', description: 'Mới' } : r)));
    expect(b2[0].upserts).toHaveLength(1);
    expect(b2[0].upserts[0].input).toMatchObject({ id: null, itemNo: 'X', sortOrder: 5 });
    expect(diff(base(gapped), gapped)).toEqual([]);
  });

  it('sort orders follow the display order and stay within the server limit', () => {
    const m = assignSortOrders(move(load(), 3, -1).rows);
    const top = m.filter(r => r.parentKey === null).map(r => r.sortOrder);
    expect(top[0]).toBeLessThan(top[1]);
    const big = assignSortOrders([...load(), ...load().map(r => ({ ...r, key: `n${r.key}`, id: null, parentKey: null }))]);
    expect(Math.max(...big.map(r => r.sortOrder))).toBeLessThanOrEqual(1_000_000);
  });

  it('new parents and children, deletes, batches chained by key and the saved state applied', () => {
    let rows = load();
    const s = insertRow(rows, 4, 'SECTION'); rows = s.rows;
    rows[s.index] = { ...rows[s.index], itemNo: '3', description: 'Hạng mục 3' };
    const w = insertRow(rows, s.index); rows = w.rows;
    rows[w.index] = { ...rows[w.index], itemNo: '3.1', description: 'Mới', quantity: '2', unitPrice: '5' };
    rows = deleteRows(rows, [2]).rows; // 1.2 removed
    const secKey = rows.find(r => r.itemNo === '3')!.key;
    const batches = diff(base(load()), rows, 1);
    expect(batches[0].deletes).toEqual([3]);
    expect(batches.map(x => x.upserts.map(u => u.input.itemNo))).toEqual([['3'], ['3.1']]);
    expect(batches[1].upserts[0].input.parentKey).toBe(secKey);
    const resolved = resolveParents(batches[1], { [secKey]: 99 });
    expect(resolved.upserts[0].input).toMatchObject({ parentItemId: 99, parentKey: null });
    // first batch saved: the section is now line 99, the base follows, the unsaved child points at it
    const after = applySaved(rows, base(load()), batches[0].upserts.map(u => u.row), [3], { [secKey]: 99 });
    expect(after.rows.find(r => r.itemNo === '3')).toMatchObject({ id: 99, key: 'i99' });
    expect(after.rows.find(r => r.itemNo === '3.1')?.parentKey).toBe('i99');
    expect(after.base.has('i3')).toBe(false);
    expect(after.base.get('i99')?.description).toBe('Hạng mục 3');
    expect(diff(after.base, after.rows).flatMap(x => x.upserts.map(u => u.input.itemNo))).toEqual(['3.1']);
  });
});
