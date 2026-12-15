import { describe, expect, it } from 'vitest';
import { columnLetter, columnOptions, connectionErrors, isMt940Name, mapErrors, origin, signedAmount, STATEMENT_ACCEPT, statementFormatLabel, webhookUrl, type ConnectionForm } from '../modules/finance/bankStatements';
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

describe('statement formats', () => {
  it('accepts Excel, CSV and MT940 files and tells MT940 by its extension', () => {
    expect(STATEMENT_ACCEPT.split(',')).toEqual(['.xlsx', '.xls', '.csv', '.sta', '.mt940', '.940', '.txt']);
    expect(['VCB.STA', 'a.mt940', 'b.940', 'c.txt'].every(isMt940Name)).toBe(true);
    expect(['saoke.xlsx', 'saoke.xls', 'saoke.csv'].some(isMt940Name)).toBe(false);
    expect(statementFormatLabel.API).toBe('API ngân hàng');
    expect(statementFormatLabel.WEBHOOK).toBe('Webhook SePay');
  });
});

describe('bank connection form', () => {
  const p = { needsBaseUrl: true, needsSecret: true };
  const form = (x: Partial<ConnectionForm> = {}): ConnectionForm => ({
    providerCode: 'CONBASE_JSON', baseUrl: 'https://bank.example.vn/v1', clientId: '', secret: 'k', syncIntervalMinutes: '', lookbackDays: '3', isActive: true, ...x,
  });
  const saved = { providerCode: 'CONBASE_JSON', baseUrl: 'https://bank.example.vn/v1', hasSecret: true };

  it('needs a provider, an https address and a secret on first save', () => {
    expect(connectionErrors(form(), p, null)).toEqual({});
    expect(connectionErrors(form(), undefined, null).providerCode).toBeDefined();
    expect(connectionErrors(form({ baseUrl: 'http://bank.example.vn' }), p, null).baseUrl).toMatch(/https/);
    expect(connectionErrors(form({ baseUrl: '' }), p, null).baseUrl).toBeDefined();
    expect(connectionErrors(form({ secret: '' }), p, null).secret).toBeDefined();
  });

  it('keeps the stored secret unless the server changes', () => {
    expect(connectionErrors(form({ secret: '' }), p, saved)).toEqual({});
    expect(connectionErrors(form({ secret: '', baseUrl: 'https://bank.example.vn/v2' }), p, saved)).toEqual({});
    expect(connectionErrors(form({ secret: '', baseUrl: 'https://other.example.vn/v1' }), p, saved).secret).toMatch(/nhập lại/);
    expect(origin('https://Bank.Example.vn:443/x')).toBe('https://bank.example.vn');
  });

  it('checks the schedule and look-back ranges', () => {
    expect(connectionErrors(form({ syncIntervalMinutes: '30' }), p, null).syncIntervalMinutes).toBeDefined();
    expect(connectionErrors(form({ syncIntervalMinutes: '60' }), p, null)).toEqual({});
    expect(connectionErrors(form({ syncIntervalMinutes: '10081' }), p, null).syncIntervalMinutes).toBeDefined();
    expect(connectionErrors(form({ lookbackDays: '32' }), p, null).lookbackDays).toBeDefined();
    expect(connectionErrors(form({ lookbackDays: '' }), p, null).lookbackDays).toBeDefined();
  });
});

describe('webhookUrl', () => {
  it('puts the site origin in front of the webhook path', () => {
    expect(webhookUrl(undefined, 'https://conbase.hronline.vn')).toBe('https://conbase.hronline.vn/api/integrations/sepay/webhook');
    expect(webhookUrl('/api/integrations/sepay/webhook', 'https://erp.example.vn/')).toBe('https://erp.example.vn/api/integrations/sepay/webhook');
  });
});
