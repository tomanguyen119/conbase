import { describe, expect, it } from 'vitest';
import { fmtCompactMoney, fmtDate, fmtFileSize, initials, parseNumber } from '../utils/format';
import { checkPassword } from '../utils/validation';
import { toQuery } from '../services/http';
import { projectTransitions } from '../utils/labels';

describe('format', () => {
  it('formats DateOnly without timezone shift', () => { expect(fmtDate('2026-01-05')).toBe('05/01/2026'); expect(fmtDate(null)).toBe('—'); });
  it('parses Vietnamese number input', () => {
    expect(parseNumber('1.250.000')).toBe(1250000);
    expect(parseNumber('1250000,5')).toBe(1250000.5);
    expect(parseNumber('')).toBeNull();
    expect(parseNumber('abc')).toBeNull();
  });
  it('compacts money', () => { expect(fmtCompactMoney(12_500_000_000)).toBe('12,5 tỷ'); expect(fmtCompactMoney(850_000_000)).toBe('850 tr'); });
  it('formats file size and initials', () => { expect(fmtFileSize(2048)).toBe('2.0 KB'); expect(initials('Nguyễn Văn An')).toBe('VA'); });
});

describe('password policy mirror', () => {
  it('matches server rules', () => {
    expect(checkPassword('short1!A')).not.toBeNull();
    expect(checkPassword('alllowercase1!')).not.toBeNull();
    expect(checkPassword('NoSpecial12345')).not.toBeNull();
    expect(checkPassword('Valid#Pass123')).toBeNull();
  });
});

describe('query string', () => {
  it('drops empty values and encodes', () => {
    expect(toQuery({ search: 'cầu', status: '', page: 2, desc: false, x: undefined })).toBe('?search=c%E1%BA%A7u&page=2&desc=false');
    expect(toQuery({})).toBe('');
  });
});

describe('project transitions mirror server', () => {
  it('never allows PLANNING → ACTIVE manually (workflow only)', () => { expect(projectTransitions.PLANNING).not.toContain('ACTIVE'); });
  it('closed/cancelled are terminal', () => { expect(projectTransitions.CLOSED).toBeUndefined(); expect(projectTransitions.CANCELLED).toBeUndefined(); });
});
