import { describe, expect, it } from 'vitest';
import { FormulaError, evaluate, formulaVariables, previewTakeoff, takeoffLineResult, TakeoffError, decToString } from '../utils/formula';

/** Same cases as tests/Conbase.Tests/Unit/EstimationEngineTests.cs – the preview must agree with the server. */
describe('takeoff formula (same specification as the server)', () => {
  it.each([
    ['1+2*3', '7'], ['(1+2)*3', '9'], ['10/4', '2.5'], ['0.1+0.2', '0.3'], ['2^3^2', '512'], ['-2^2', '-4'], ['2^-2', '0.25'], ['--3', '3'],
    ['2x3', '6'], ['2 x 3 X 4', '24'], ['2×3', '6'], ['9:3', '3'], ['(1+1)x3', '6'], ['ROUND(2.345, 2)', '2.35'], ['ROUND(-2.5)', '-3'],
    ['ROUND(1234567, -3)', '1235000'], ['ROUND(2.345; 1)', '2.3'], ['MIN(3, 1, 2) + MAX(4, 9)', '10'], ['ABS(-4.5)', '4.5'], ['SQRT(16)', '4'],
    ['IF(2 > 1, 10, 20)', '10'], ['IF(2 <= 1, 10, 20)', '20'], ['(3 <> 3) + (3 = 3)', '1'], ['.5 * 4', '2'], ['ROUND(2.675, 2)', '2.68'], ['ROUND(1/3*3, 6)', '1'],
  ])('%s = %s', (f, expected) => expect(evaluate(f)).toBe(expected));

  it('variables are case-insensitive; PI is exact to 20 places', () => {
    expect(evaluate('d1*D2*d3', { D1: 2, D2: 3, D3: 4 })).toBe('24');
    expect(evaluate('(D1 + D2) * 2 * N', { D1: 2.5, D2: 3.5, N: 5 })).toBe('60');
    expect(evaluate('PI')).toBe('3.14159265358979323846');
    expect(evaluate('ROUND(PI*(D1/2)^2, 6)', { D1: 1 })).toBe('0.785398');
    expect(evaluate('ROUND(SQRT(2), 10)')).toBe('1.4142135624');
    expect(formulaVariables('(d1 + D2) * n + ROUND(D1, 2)')).toEqual(['D1', 'D2', 'N']);
    expect(formulaVariables('1+(')).toEqual([]);
  });

  it.each([
    ['', 'trống'], ['1/0', 'Chia cho 0'], ['1/(D1-D1)', 'Chia cho 0'], ['D2*2', 'Chưa nhập giá trị D2'], ['D9*2', "Không có biến 'D9'"],
    ['(1+2', "Thiếu dấu ')'"], ['1+2)', "Thừa dấu ')'"], ['1+', 'chưa kết thúc'], ['2,5*3', 'Không hiểu'], ['1.2.3', 'Số thập phân không hợp lệ'],
    ['SQRT(-1)', 'căn bậc hai của số âm'], ['2^0.5', 'Số mũ phải là số nguyên'], ['2^21', 'Số mũ phải là số nguyên'], ['ROUND(1, 0.5)', 'Số chữ số làm tròn'],
    ['EXEC(1)', 'Không có hàm EXEC'], ['System.IO.File(1)', 'Ký tự không hợp lệ'], ['1 $ 2', 'Ký tự không hợp lệ'], ['IF(1, 2)', 'Hàm IF cần 3 đối số'],
    ['1 < 2 < 3', 'Không so sánh nối tiếp'], ['99999999999999999999^5', 'giới hạn'],
  ])('%s is refused (%s)', (f, reason) => {
    let err: unknown;
    try { evaluate(f, { D1: 1, D2: null, D3: null, N: null }); } catch (e) { err = e; }
    expect(err).toBeInstanceOf(FormulaError);
    expect((err as Error).message).toContain(reason);
  });

  it('error positions point at the problem', () => {
    try { evaluate('1 + 2 $'); } catch (e) { expect((e as FormulaError).position).toBe(6); }
    try { evaluate('(1+2'); } catch (e) { expect((e as FormulaError).position).toBe(4); }
  });

  it('limits protect the browser too', () => {
    expect(() => evaluate('1'.repeat(501))).toThrow(FormulaError);
    expect(() => evaluate(Array(130).fill('1').join('+'))).toThrow(FormulaError);
    expect(() => evaluate('('.repeat(40) + '1' + ')'.repeat(40))).toThrow(/lồng quá sâu/);
    expect(evaluate('('.repeat(20) + '1' + ')'.repeat(20))).toBe('1');
  });
});

describe('takeoff → item quantity', () => {
  const lines = [
    { d1: 12.5, d2: 0.22, d3: 3.3, count: 2 },                                     // 18.15
    { formula: '(D1+D2)*D3', d1: 4, d2: 6, d3: 0.22 },                            // 2.2
    { formula: 'D1*D2*D3*N', d1: 0.9, d2: 2.1, d3: 0.22, count: 3, isDeduction: true }, // 1.2474
    { count: 4 },                                                                     // 4
  ];

  it('sums lines, subtracts deductions and rounds to the quantity decimals', () => {
    const p = previewTakeoff(lines, 3);
    expect(p.lines.map(l => l.result)).toEqual(['18.15', '2.2', '1.2474', '4']);
    expect(p.quantity).toBe('23.103');
    expect(previewTakeoff(lines, 0).quantity).toBe('23');
    expect(previewTakeoff([], 3).quantity).toBe('0');
    expect(decToString(takeoffLineResult({ d1: '0.1', d2: '0.2', count: 3 }))).toBe('0.06');
  });

  it('shows every bad line at once and never a negative quantity', () => {
    const p = previewTakeoff([{ d1: 1 }, { formula: 'D1-5', d1: 1 }, {}, { formula: 'D1*D2', d1: 1 }], 3);
    expect(p.quantity).toBeNull();
    expect(p.lines[1].error).toContain('dòng trừ');
    expect(p.lines[2].field).toBe('d1');
    expect(p.lines[3]).toMatchObject({ field: 'formula' });
    expect(p.lines[3].error).toContain('D2');
    expect(previewTakeoff([{ d1: 1 }, { d1: 2, isDeduction: true }], 3).error).toContain('âm');
    expect(() => takeoffLineResult({ d1: 1, count: -1 })).toThrow(TakeoffError);
    expect(() => takeoffLineResult({ d1: 'abc' })).toThrow(/không hợp lệ/);
  });
});
