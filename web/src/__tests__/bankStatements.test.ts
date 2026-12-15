import { describe, expect, it } from 'vitest';
import { columnLetter, columnOptions, mapErrors, signedAmount } from '../modules/finance/bankStatements';
import type { StatementColumnMap } from '../types/finance';

const base: StatementColumnMap = {
  headerRow: 3, dateColumn: 0, creditColumn: 3, debitColumn: 2, amountColumn: null, referenceColumn: 1, descriptionColumn: 5,
  counterpartyNameColumn: null, counterpartyAccountColumn: null,
};

describe('bank statement column map', () => {
  it('names columns like Excel', () => {
    expect([0, 1, 25, 26, 27, 51, 52].map(columnLetter)).toEqual(['A', 'B', 'Z', 'AA', 'AB', 'AZ', 'BA']);
  });

  it('labels column choices with their header, or the letter when empty', () => {
    expect(columnOptions(['Ngày', '', 'Số tiền'])).toEqual([
      { value: 0, label: 'A – Ngày' }, { value: 1, label: 'Cột B' }, { value: 2, label: 'C – Số tiền' },
    ]);
    expect(columnOptions([], 2).map(o => o.label)).toEqual(['Cột A', 'Cột B']);
  });

  it('accepts credit/debit columns or one signed amount column', () => {
    expect(mapErrors(base)).toEqual({});
    expect(mapErrors({ ...base, creditColumn: null, debitColumn: null, amountColumn: 4 })).toEqual({});
    expect(mapErrors({ ...base, creditColumn: null })).toEqual({});
  });

  it('rejects maps the server would reject', () => {
    expect(mapErrors({ ...base, creditColumn: null, debitColumn: null }).money).toMatch(/Chọn cột tiền vào/);
    expect(mapErrors({ ...base, amountColumn: 4 }).money).toMatch(/không chọn cả hai/);
    expect(mapErrors({ ...base, descriptionColumn: 3 }).money).toMatch(/một mục/);
    expect(mapErrors({ ...base, headerRow: 0 }).headerRow).toBeDefined();
  });

  it('signs amounts by direction', () => {
    expect(signedAmount('IN', 5)).toBe(5);
    expect(signedAmount('OUT', 5)).toBe(-5);
  });
});
