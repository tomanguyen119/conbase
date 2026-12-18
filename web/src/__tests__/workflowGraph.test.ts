import { describe, expect, it } from 'vitest';
import {
  autoLayout, checkGraph, COL, ROW, ELSE, fromLinear, newNodeData, outputs, starterGraph, stepNumbers, toWorkflowGraph, topoOrder, type EditorGraph,
} from '../modules/workflow/graph';
import type { ConditionField, StepDto } from '../types/platform';

// V094 – approval workflow designer: the editor model, conversion of linear workflows, numbering and checks before saving.
const fields: ConditionField[] = [
  { field: 'amount', label: 'Giá trị chứng từ', type: 'number', options: null },
  { field: 'estimateType', label: 'Loại dự toán', type: 'enum', options: [{ value: 'TENDER', label: 'Dự thầu' }, { value: 'BUDGET', label: 'Ngân sách' }] },
];

const step = (stepNo: number, extra: Partial<StepDto> = {}): StepDto => ({
  id: stepNo, stepNo, stepName: `Bước ${stepNo}`, approvalMode: 'ANY', approverType: 'DEPARTMENT_HEAD', approverRoleId: null, approverRoleName: null,
  approverUserId: null, approverUserName: null, minAmount: null, slaHours: 24, allowDelegate: true, escalateToRoleId: null, skipIfApproved: false,
  managerLevel: null, quorumCount: null, conditions: [], conditionText: null, allowReturn: true, requireCommentOnReject: true, ...extra,
});

/** s → c (b1: Ngân sách → a1 | else → a2) ; a1 → ok ; a2 → ok */
const branching = (): EditorGraph => {
  const c = { id: 'c', x: 200, y: 0, data: { ...newNodeData('condition'), branches: [{ id: 'b1', label: 'Ngân sách', conditions: [{ field: 'estimateType', operator: 'eq', values: ['BUDGET'], labels: {} }] }] } };
  return {
    nodes: [{ id: 's', x: 0, y: 0, data: newNodeData('start') }, c, { id: 'a1', x: 400, y: 0, data: { ...newNodeData('approval'), name: 'Kế toán trưởng' } },
      { id: 'a2', x: 400, y: 200, data: { ...newNodeData('approval'), name: 'Trưởng phòng' } }, { id: 'ok', x: 700, y: 0, data: newNodeData('approved') }],
    edges: [{ id: '1', source: 's', sourceHandle: null, target: 'c' }, { id: '2', source: 'c', sourceHandle: 'b1', target: 'a1' },
      { id: '3', source: 'c', sourceHandle: ELSE, target: 'a2' }, { id: '4', source: 'a1', sourceHandle: null, target: 'ok' }, { id: '5', source: 'a2', sourceHandle: null, target: 'ok' }],
  };
};

describe('workflow diagram editor model', () => {
  it('starts with start → one approval step → approved, ready to save once an approver is set', () => {
    const g = starterGraph();
    expect(g.nodes.map(n => n.data.type)).toEqual(['start', 'approval', 'approved']);
    expect(checkGraph(g)).toEqual([]);
    const out = toWorkflowGraph(g, fields);
    expect(typeof out).toBe('object');
    if (typeof out === 'string') return;
    expect(out.nodes[1]!.step).toMatchObject({ approverType: 'LINE_MANAGER', managerLevel: 1, slaHours: 24, minAmount: null, conditions: [] });
  });

  it('numbers approval steps in diagram order like the server (left → right, then top → bottom)', () => {
    expect([...stepNumbers(branching()).entries()]).toEqual([['a1', 1], ['a2', 2]]);
    expect(topoOrder(branching())).toEqual(['s', 'c', 'a1', 'a2', 'ok']);
  });

  it('a condition node has one output per branch plus "else"; else may stay unconnected', () => {
    const g = branching();
    expect(outputs(g.nodes[1]!)).toEqual(['b1', ELSE]);
    const noElse = { ...g, edges: g.edges.filter(e => e.sourceHandle !== ELSE && e.source !== 'a2'), nodes: g.nodes.filter(n => n.id !== 'a2') };
    expect(checkGraph(noElse)).toEqual([]);
  });

  it('reports what keeps the diagram from saving, in words', () => {
    const g = branching();
    expect(checkGraph({ ...g, edges: g.edges.filter(e => e.id !== '2') }).map(i => i.message)).toContain('Nhánh “Ngân sách” của “Điều kiện” chưa nối tới bước tiếp theo.');
    expect(checkGraph({ ...g, edges: g.edges.filter(e => e.id !== '3') }).map(i => i.message)).toContain('“Trưởng phòng” không nằm trên đường đi nào từ nút Bắt đầu.');
    expect(checkGraph({ ...g, edges: [...g.edges.filter(e => e.id !== '4'), { id: 'x', source: 'a1', sourceHandle: null, target: 'c' }] }).map(i => i.message))
      .toContain('Sơ đồ có vòng lặp – các đường nối phải đi theo một chiều tới nút kết thúc.');
    expect(checkGraph({ ...g, nodes: g.nodes.filter(n => n.id !== 'ok'), edges: g.edges.filter(e => e.target !== 'ok') }).map(i => i.message))
      .toContain('Sơ đồ cần ít nhất một nút Đã duyệt.');
  });

  it('checks approvers and branch clauses before sending', () => {
    const g = branching();
    g.nodes[2]!.data.step = { ...g.nodes[2]!.data.step!, approverType: 'ROLE', roleId: '' };
    expect(toWorkflowGraph(g, fields)).toBe('“Kế toán trưởng”: chọn vai trò duyệt.');
    g.nodes[2]!.data.step = { ...g.nodes[2]!.data.step!, approverType: 'LINE_MANAGER' };
    g.nodes[1]!.data.branches = [{ id: 'b1', label: 'Ngân sách', conditions: [] }];
    expect(toWorkflowGraph(g, fields)).toBe('Nhánh “Ngân sách” của “Điều kiện” chưa có điều kiện.');
    g.nodes[1]!.data.branches = [{ id: 'b1', label: 'Lớn', conditions: [{ field: 'amount', operator: 'ge', values: ['50.000.000'], labels: {} }] }];
    const out = toWorkflowGraph(g, fields);
    if (typeof out === 'string') throw new Error(out);
    expect(out.nodes[1]!.branches![0]!.conditions[0]).toEqual({ field: 'amount', operator: 'ge', values: ['50000000'] });
    expect(out.edges).toContainEqual({ source: 'c', sourceHandle: ELSE, target: 'a2' });
  });

  it('turns a linear workflow into the same path: a conditional step becomes condition → step with "else" skipping it', () => {
    const g = fromLinear({ steps: [step(1), step(2, { minAmount: 1_000_000, conditionText: null }), step(3, { conditions: [{ field: 'estimateType', operator: 'eq', values: ['BUDGET'] }], conditionText: 'Loại dự toán = Ngân sách' })] });
    expect(g.nodes.map(n => n.data.type)).toEqual(['start', 'approval', 'condition', 'approval', 'condition', 'approval', 'approved']);
    expect(checkGraph(g)).toEqual([]);
    const [, a1, c2, a2, c3, a3, ok] = g.nodes.map(n => n.id);
    const to = (source: string, handle: string | null) => g.edges.find(e => e.source === source && e.sourceHandle === handle)?.target;
    expect([to(a1!, null), to(c2!, ELSE), to(a2!, null)]).toEqual([c2, c3, c3]);
    expect([to(c3!, ELSE), to(a3!, null)]).toEqual([ok, ok]);
    expect(g.nodes[2]!.data.branches![0]!.conditions[0]).toMatchObject({ field: 'amount', operator: 'ge', values: ['1000000'] });
    expect(g.nodes[4]!.data.branches![0]!.label).toBe('Loại dự toán = Ngân sách');
    expect([...stepNumbers(g).values()]).toEqual([1, 2, 3]);
  });

  it('lays nodes out top to bottom in rows by distance from start', () => {
    const g = autoLayout(branching());
    const y = Object.fromEntries(g.nodes.map(n => [n.id, n.y]));
    expect([y.s, y.c, y.a1, y.a2, y.ok]).toEqual([0, ROW, 2 * ROW, 2 * ROW, 3 * ROW]);
    const x = Object.fromEntries(g.nodes.map(n => [n.id, n.x]));
    expect(x.s).toBe(0);
    expect(x.a1! + x.a2!).toBe(0); // a row is centred
    expect(x.a2! - x.a1!).toBe(COL);
  });

  it('fans the branches of a condition out and keeps unconnected nodes below the diagram', () => {
    const g0 = branching();
    g0.nodes.push({ id: 'n', x: 0, y: 0, data: newNodeData('notify') });
    const g = autoLayout(g0);
    const at = Object.fromEntries(g.nodes.map(n => [n.id, n]));
    expect(at.a1!.x).toBeLessThan(at.c!.x); // first branch to the left
    expect(at.a2!.x).toBeGreaterThan(at.c!.x); // "else" to the right
    expect(at.n!.y).toBe(4 * ROW);
  });
});
