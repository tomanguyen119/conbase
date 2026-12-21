import { describe, expect, it } from 'vitest';
import { assignSortOrders, depths, diff, fillDown, fromServer, loadSheetPages, pasteTsv, rowTotals, validate } from '../modules/estimation/sheetModel';
import type { BoqSheet, BoqSheetRow } from '../types/estimation';

/** D4-02: one construction estimate can have 100 000 work lines – the sheet model must stay linear (a quadratic step froze the browser). */
const SECTIONS = 20, PER = 4999;
const srv = (id: number, no: string, type: string, parent: number | null, sort: number, qty = 0, price = 0): BoqSheetRow => ({
  id, parentItemId: parent, itemNo: no, itemType: type, workCode: null, description: `Dòng ${no}`, specification: null, uomId: type === 'SECTION' ? null : 1,
  uomCode: type === 'SECTION' ? null : 'M3', quantity: qty, unitPrice: price, amount: qty * price, quantitySource: 'MANUAL', materialId: null, materialCode: null,
  costCodeId: null, costCode: null, wbsItemId: null, wbsCode: null, sortOrder: sort, note: null, takeoffLines: 0, priceSource: 'MANUAL', analysisComponents: 0,
});
function bigServer(): BoqSheetRow[] {
  const rows: BoqSheetRow[] = [];
  let id = 1;
  for (let s = 0; s < SECTIONS; s++) {
    const sec = id++;
    rows.push(srv(sec, `${s + 1}`, 'SECTION', null, s * 10_000));
    for (let i = 1; i <= PER; i++) rows.push(srv(id++, `${s + 1}.${i}`, 'WORK', sec, s * 10_000 + i, 1 + (i % 97) / 10, 10_000 + (i % 13) * 1000));
  }
  return rows;
}
const sheetOf = (rows: BoqSheetRow[], revision = 7): Omit<BoqSheet, 'rows' | 'offset'> => ({
  boqId: 1, boqNo: 'BOQ', boqName: 'Lớn', boqType: 'CONTRACT', versionNo: 1, status: 'DRAFT', editable: true, contentRevision: revision, quantityDecimals: 3,
  totalAmount: rows.reduce((s, r) => s + r.amount, 0), currencyCode: 'VND', total: rows.length,
});

describe('100 000-line estimate sheet', () => {
  it('loads every page of the same revision and restarts when the sheet changed in between', async () => {
    const all = bigServer();
    const calls: [number, number][] = [];
    const fetchPage = async (offset: number, limit: number): Promise<BoqSheet> => {
      calls.push([offset, limit]);
      return { ...sheetOf(all), offset, rows: all.slice(offset, offset + limit) };
    };
    const sheet = await loadSheetPages(fetchPage, 20_000);
    expect(sheet.rows.length).toBe(100_000);
    expect(new Set(sheet.rows.map(r => r.id)).size).toBe(100_000);
    expect(calls.map(c => c[0])).toEqual([0, 20_000, 40_000, 60_000, 80_000]);

    // a save between two pages: the load starts again from the new revision, never mixing two states
    let revision = 1, n = 0;
    const changing = async (offset: number, limit: number): Promise<BoqSheet> => {
      if (++n === 2) revision = 2;
      return { ...sheetOf(all, revision), offset, rows: all.slice(offset, offset + limit) };
    };
    const again = await loadSheetPages(changing, 50_000);
    expect(again.contentRevision).toBe(2);
    expect(again.rows.length).toBe(100_000);
    // a sheet that never stops changing is refused after a few attempts instead of looping
    let rev = 0;
    await expect(loadSheetPages(async (offset, limit) => ({ ...sheetOf(all, rev++), offset, rows: all.slice(offset, offset + limit) }), 50_000, 2))
      .rejects.toThrow(/tải lại/);
  });

  it('builds, validates, totals and diffs 100 000 lines in linear time', () => {
    const server = bigServer();
    const t0 = performance.now();
    const rows = fromServer(server);
    const errors = validate(rows);
    const totals = rowTotals(rows);
    const d = depths(rows);
    const ordered = assignSortOrders(rows);
    const batches = diff(new Map(rows.map(r => [r.key, r])), rows);
    const ms = performance.now() - t0;
    expect(rows.length).toBe(100_000);
    expect(errors.size).toBe(0);
    expect(batches.length).toBe(0);
    expect(ordered).toHaveLength(100_000);
    expect(d[1]).toBe(1);
    const expected = server.reduce((s, r) => s + r.amount, 0);
    expect(rows.reduce((s, r, i) => (r.parentKey == null ? s + totals[i] : s), 0)).toBeCloseTo(expected, 2);
    // quadratic steps took minutes here; linear ones well under a few seconds even on a busy machine
    expect(ms).toBeLessThan(5_000);
  });

  it('fills down and pastes 5 000 cells with one copy of the sheet', () => {
    const rows = fromServer(bigServer());
    const t0 = performance.now();
    const filled = fillDown(rows, 1, 4_999, ['unitPrice'], [{ id: 1, uomCode: 'M3' }]);
    const tsv = Array.from({ length: 4_999 }, (_, i) => String(i + 1)).join('\n');
    const pasted = pasteTsv(rows, 1, 4, tsv, [{ id: 1, uomCode: 'M3' }]);
    const ms = performance.now() - t0;
    expect(filled.error).toBeUndefined();
    expect(filled.rows[4_999].unitPrice).toBe(rows[1].unitPrice);
    expect(pasted.errors).toEqual([]);
    expect(pasted.rows[4_999].quantity).toBe('4999');
    expect(ms).toBeLessThan(5_000);
    // 5 000 changed lines = one save batch
    expect(diff(new Map(rows.map(r => [r.key, r])), pasted.rows).length).toBe(1);
  });
});
