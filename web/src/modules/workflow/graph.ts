import type { ConditionField, DefinitionDto, GraphNodeType, StepDto, StepInput, WorkflowGraph } from '../../types/platform';
import { toCondForm, toStepCondition, type CondForm } from './ConditionEditor';

/**
 * Editor model of the approval-workflow designer (V094). Form values are kept as typed (strings) and turned into the API shape by
 * {@link toWorkflowGraph}, which also returns the first problem in words. The server validates again – this is for quick feedback only.
 */
export interface StepForm {
  approvalMode: string; approverType: string; roleId: string; userId: number | null; userName: string | null; sla: string; allowDelegate: boolean;
  escalateRoleId: string; skipIfApproved: boolean; managerLevel: string; quorum: string; allowReturn: boolean; requireCommentOnReject: boolean;
}
export interface BranchForm { id: string; label: string; conditions: CondForm[] }
export interface NotifyForm { toRequester: boolean; roleId: string; userId: number | null; userName: string | null; message: string; email: boolean; push: boolean }
/** A type alias (not an interface) so it satisfies React Flow's Record<string, unknown> node data constraint. */
export type NodeData = { type: GraphNodeType; name: string; step?: StepForm; branches?: BranchForm[]; notify?: NotifyForm };
export interface EditorNode { id: string; x: number; y: number; data: NodeData }
/** sourceHandle: the branch id or "else" for condition nodes, the branch id for parallel nodes, null otherwise. */
export interface EditorEdge { id: string; source: string; sourceHandle: string | null; target: string }
export interface EditorGraph { nodes: EditorNode[]; edges: EditorEdge[] }

export const ELSE = 'else';
export const MAX_NODES = 80;
export const MAX_APPROVALS = 30;
export const MAX_BRANCHES = 10;
export const nodeTypeLabel: Record<GraphNodeType, string> = {
  start: 'Bắt đầu', approval: 'Bước duyệt', condition: 'Điều kiện', notify: 'Gửi thông báo', approved: 'Đã duyệt', rejected: 'Không duyệt',
  parallel: 'Song song', join: 'Gộp nhánh',
};

let seq = 0;
/** Short unique id (letters, digits, "-"), valid for the server pattern ^[A-Za-z0-9_-]{1,40}$. */
export const newId = (prefix: string) => `${prefix}-${Date.now().toString(36)}${(seq++).toString(36)}${Math.random().toString(36).slice(2, 6)}`;
export const edgeId = (source: string, handle: string | null) => `e-${source}-${handle ?? 'out'}`;

export const newStepForm = (): StepForm => ({ approvalMode: 'ANY', approverType: 'LINE_MANAGER', roleId: '', userId: null, userName: null, sla: '24', allowDelegate: true,
  escalateRoleId: '', skipIfApproved: false, managerLevel: '1', quorum: '2', allowReturn: true, requireCommentOnReject: true });
export const newBranch = (n: number): BranchForm => ({ id: newId('b'), label: `Nhánh ${n}`, conditions: [] });

export function newNodeData(type: GraphNodeType, approvals = 0): NodeData {
  switch (type) {
    case 'approval': return { type, name: `Bước duyệt ${approvals + 1}`, step: newStepForm() };
    case 'condition': return { type, name: 'Điều kiện', branches: [newBranch(1)] };
    case 'notify': return { type, name: 'Gửi thông báo', notify: { toRequester: true, roleId: '', userId: null, userName: null, message: '', email: false, push: true } };
    case 'parallel': return { type, name: 'Duyệt song song', branches: [newBranch(1), newBranch(2)] };
    case 'join': return { type, name: 'Gộp nhánh' };
    default: return { type, name: nodeTypeLabel[type] };
  }
}

/** Start → one approval step → approved, top to bottom (x is the centre of a node). */
export function starterGraph(): EditorGraph {
  const s = newId('start'), a = newId('a'), ok = newId('ok');
  return {
    nodes: [{ id: s, x: 0, y: 0, data: newNodeData('start') }, { id: a, x: 0, y: ROW, data: newNodeData('approval') },
      { id: ok, x: 0, y: 2 * ROW, data: newNodeData('approved') }],
    edges: [{ id: edgeId(s, null), source: s, sourceHandle: null, target: a }, { id: edgeId(a, null), source: a, sourceHandle: null, target: ok }],
  };
}

export const stepToForm = (s: Pick<StepDto, 'approvalMode' | 'approverType' | 'approverRoleId' | 'approverUserId' | 'slaHours' | 'allowDelegate' | 'escalateToRoleId'
  | 'skipIfApproved' | 'managerLevel' | 'quorumCount' | 'allowReturn' | 'requireCommentOnReject'>, userName: string | null): StepForm => ({
  approvalMode: s.approvalMode, approverType: s.approverType, roleId: s.approverRoleId?.toString() ?? '', userId: s.approverUserId, userName,
  sla: s.slaHours?.toString() ?? '', allowDelegate: s.allowDelegate, escalateRoleId: s.escalateToRoleId?.toString() ?? '', skipIfApproved: s.skipIfApproved ?? false,
  managerLevel: s.managerLevel?.toString() ?? '1', quorum: s.quorumCount?.toString() ?? '2', allowReturn: s.allowReturn ?? true, requireCommentOnReject: s.requireCommentOnReject ?? true,
});

/** A saved diagram, with names of picked people taken from the definition's steps (the graph stores ids only). */
export function fromDefinition(def: DefinitionDto, userNames: (id: number) => string | null = () => null): EditorGraph {
  if (!def.graph) return fromLinear(def);
  const stepByNode = new Map(def.steps.filter(s => s.nodeId).map(s => [s.nodeId!, s]));
  return {
    nodes: def.graph.nodes.map(n => {
      const data: NodeData = { type: n.type, name: n.name ?? nodeTypeLabel[n.type] };
      if (n.type === 'approval' && n.step) {
        const saved = stepByNode.get(n.id);
        data.step = stepToForm(n.step as StepInput, saved?.approverUserName ?? (n.step.approverUserId ? userNames(n.step.approverUserId) : null));
      }
      if (n.type === 'condition' || n.type === 'parallel')
        data.branches = (n.branches ?? []).map(b => ({ id: b.id, label: b.label, conditions: (b.conditions ?? []).map(toCondForm) }));
      if (n.type === 'notify' && n.notify) data.notify = { toRequester: n.notify.toRequester, roleId: n.notify.roleId?.toString() ?? '', userId: n.notify.userId,
        userName: n.notify.userId ? userNames(n.notify.userId) : null, message: n.notify.message ?? '', email: n.notify.email ?? false, push: n.notify.push ?? false };
      return { id: n.id, x: n.x, y: n.y, data };
    }),
    edges: def.graph.edges.map(e => ({ id: edgeId(e.source, e.sourceHandle), source: e.source, sourceHandle: e.sourceHandle, target: e.target })),
  };
}

/**
 * A linear definition (saved before the designer) as an equivalent diagram: each step with a condition or a value threshold becomes
 * "condition → step", its "else" skipping to what follows – the same path for every document.
 */
export function fromLinear(def: Pick<DefinitionDto, 'steps'>): EditorGraph {
  const nodes: EditorNode[] = [], edges: EditorEdge[] = [];
  const start = newId('start');
  nodes.push({ id: start, x: 0, y: 0, data: newNodeData('start') });
  let pending: { source: string; handle: string | null }[] = [{ source: start, handle: null }];
  const link = (target: string) => { for (const p of pending) edges.push({ id: edgeId(p.source, p.handle), source: p.source, sourceHandle: p.handle, target }); };
  for (const s of [...def.steps].sort((a, b) => a.stepNo - b.stepNo)) {
    const a = newId('a');
    const conds = [...s.conditions.map(toCondForm), ...(s.minAmount != null ? [toCondForm({ field: 'amount', operator: 'ge', values: [String(s.minAmount)] })] : [])];
    if (conds.length > 0) {
      const c = newId('c');
      const branch: BranchForm = { id: newId('b'), label: s.conditionText ?? 'Thỏa điều kiện', conditions: conds };
      nodes.push({ id: c, x: 0, y: 0, data: { type: 'condition', name: `Điều kiện – ${s.stepName}`, branches: [branch] } });
      link(c);
      edges.push({ id: edgeId(c, branch.id), source: c, sourceHandle: branch.id, target: a });
      pending = [{ source: a, handle: null }, { source: c, handle: ELSE }];
    } else {
      link(a);
      pending = [{ source: a, handle: null }];
    }
    nodes.push({ id: a, x: 0, y: 0, data: { type: 'approval', name: s.stepName, step: stepToForm(s, s.approverUserName) } });
  }
  const ok = newId('ok');
  nodes.push({ id: ok, x: 0, y: 0, data: newNodeData('approved') });
  link(ok);
  return autoLayout({ nodes, edges });
}

/** Vertical spacing of the layered layout (one row per distance from start) and horizontal spacing of nodes in a row. */
export const ROW = 170;
export const COL = 290;

/** Layered layout top → bottom: row = longest distance from start; branches of a condition fan out left to right in their order. */
export function autoLayout(g: EditorGraph, colWidth = COL, rowHeight = ROW): EditorGraph {
  const depth = new Map<string, number>();
  const start = g.nodes.find(n => n.data.type === 'start');
  if (!start) return g;
  const order = topoOrder(g);
  if (!order) return g; // a cycle: leave the drawing as it is
  depth.set(start.id, 0);
  for (const id of order) {
    const d = depth.get(id);
    if (d == null) continue;
    for (const e of g.edges.filter(x => x.source === id)) depth.set(e.target, Math.max(depth.get(e.target) ?? 0, d + 1));
  }
  // x: the mean of where the parents point – under a condition each branch fans out to its own side (first branch left, "else" right) –
  // then nodes of a row are pushed apart to at least one column. Rows are placed in order, so a parent is placed before its children.
  const byId = new Map(g.nodes.map(n => [n.id, n]));
  const x = new Map<string, number>([[start.id, 0]]);
  const rows = new Map<number, string[]>();
  for (const id of order) { const d = depth.get(id) ?? 0; rows.set(d, [...(rows.get(d) ?? []), id]); }
  for (const d of [...rows.keys()].sort((a, b) => a - b)) {
    const list = rows.get(d)!;
    const want = new Map<string, number>();
    for (const id of list) {
      const from = g.edges.filter(e => e.target === id && x.has(e.source)).map(e => {
        const outs = outputs(byId.get(e.source)!);
        const k = outs.length > 1 ? outs.indexOf(e.sourceHandle) - (outs.length - 1) / 2 : 0;
        return x.get(e.source)! + k * colWidth;
      });
      want.set(id, from.length ? from.reduce((a, b) => a + b, 0) / from.length : x.get(id) ?? 0);
    }
    list.sort((a, b) => want.get(a)! - want.get(b)! || byId.get(a)!.x - byId.get(b)!.x);
    let prev = -Infinity;
    for (const id of list) { const v = Math.max(want.get(id)!, prev + colWidth); x.set(id, v); prev = v; }
  }
  const pos = new Map<string, { x: number; y: number }>();
  for (const n of g.nodes) if (x.has(n.id)) pos.set(n.id, { x: x.get(n.id)!, y: (depth.get(n.id) ?? 0) * rowHeight });
  // nodes not yet on a path from start: a row of their own below the diagram, so they never cover it
  const loose = g.nodes.filter(n => !x.has(n.id));
  const bottom = (Math.max(0, ...[...depth.values()]) + 1) * rowHeight;
  loose.forEach((n, i) => pos.set(n.id, { x: (i - (loose.length - 1) / 2) * colWidth, y: bottom }));
  return { ...g, nodes: g.nodes.map(n => ({ ...n, ...pos.get(n.id)! })) };
}

/** Kahn's order from start, ties by x, then y, then id – the server numbers approval steps the same way. Null when there is a cycle. */
export function topoOrder(g: EditorGraph): string[] | null {
  const indeg = new Map(g.nodes.map(n => [n.id, new Set(g.edges.filter(e => e.target === n.id).map(e => e.source)).size]));
  const byId = new Map(g.nodes.map(n => [n.id, n]));
  const ready = g.nodes.filter(n => n.data.type === 'start');
  const order: string[] = [];
  while (ready.length > 0) {
    ready.sort((a, b) => a.x - b.x || a.y - b.y || (a.id < b.id ? -1 : a.id > b.id ? 1 : 0));
    const next = ready.shift()!;
    order.push(next.id);
    for (const t of new Set(g.edges.filter(e => e.source === next.id).map(e => e.target))) {
      const left = (indeg.get(t) ?? 0) - 1;
      indeg.set(t, left);
      if (left === 0 && byId.has(t)) ready.push(byId.get(t)!);
    }
  }
  const reachable = reachableFromStart(g);
  return order.length === reachable.size ? order : null;
}

export function reachableFromStart(g: EditorGraph): Set<string> {
  const start = g.nodes.find(n => n.data.type === 'start');
  const seen = new Set<string>(start ? [start.id] : []);
  const queue = start ? [start.id] : [];
  while (queue.length > 0) {
    const id = queue.shift()!;
    for (const e of g.edges.filter(x => x.source === id)) if (!seen.has(e.target)) { seen.add(e.target); queue.push(e.target); }
  }
  return seen;
}

/** Step number of each approval node (diagram order, as the server stores them). */
export function stepNumbers(g: EditorGraph): Map<string, number> {
  const order = topoOrder(g) ?? [];
  const types = new Map(g.nodes.map(n => [n.id, n.data.type]));
  const m = new Map<string, number>();
  for (const id of order) if (types.get(id) === 'approval') m.set(id, m.size + 1);
  return m;
}

/** Output handles of a node: one per branch + "else" for conditions, one per branch for parallel nodes, one (null) for start / approval / notify / join,
 * none for ends. */
export function outputs(n: EditorNode): (string | null)[] {
  if (n.data.type === 'condition') return [...(n.data.branches ?? []).map(b => b.id), ELSE];
  if (n.data.type === 'parallel') return (n.data.branches ?? []).map(b => b.id);
  if (n.data.type === 'approved' || n.data.type === 'rejected') return [];
  return [null];
}

export interface Issue { nodeId?: string; message: string }

/** Problems that keep the diagram from being saved, in words (structure only – approver and condition details are checked by toWorkflowGraph). */
export function checkGraph(g: EditorGraph): Issue[] {
  const issues: Issue[] = [];
  const label = (n: EditorNode) => n.data.name.trim() || nodeTypeLabel[n.data.type];
  const starts = g.nodes.filter(n => n.data.type === 'start');
  if (starts.length !== 1) issues.push({ message: 'Sơ đồ cần đúng một nút Bắt đầu.' });
  if (!g.nodes.some(n => n.data.type === 'approved')) issues.push({ message: 'Sơ đồ cần ít nhất một nút Đã duyệt.' });
  const approvals = g.nodes.filter(n => n.data.type === 'approval').length;
  if (approvals === 0) issues.push({ message: 'Sơ đồ cần ít nhất một bước duyệt.' });
  if (approvals > MAX_APPROVALS) issues.push({ message: `Tối đa ${MAX_APPROVALS} bước duyệt.` });
  if (g.nodes.length > MAX_NODES) issues.push({ message: `Tối đa ${MAX_NODES} nút.` });
  for (const n of g.nodes.filter(x => x.data.type === 'parallel'))
    if ((n.data.branches ?? []).length < 2) issues.push({ nodeId: n.id, message: `“${label(n)}” cần ít nhất hai nhánh song song.` });
  const parallels = g.nodes.filter(n => n.data.type === 'parallel').length, joins = g.nodes.filter(n => n.data.type === 'join').length;
  if (parallels !== joins) issues.push({ message: 'Mỗi nút Song song cần đúng một nút Gộp nhánh nơi các nhánh gặp lại nhau.' });
  for (const n of g.nodes) {
    for (const h of outputs(n)) {
      if (h === ELSE) continue; // optional
      if (!g.edges.some(e => e.source === n.id && e.sourceHandle === h)) {
        const branch = n.data.branches?.find(b => b.id === h);
        issues.push({ nodeId: n.id, message: branch ? `Nhánh “${branch.label}” của “${label(n)}” chưa nối tới bước tiếp theo.` : `“${label(n)}” chưa nối tới bước tiếp theo.` });
      }
    }
  }
  if (starts.length === 1) {
    const reach = reachableFromStart(g);
    for (const n of g.nodes) if (!reach.has(n.id)) issues.push({ nodeId: n.id, message: `“${label(n)}” không nằm trên đường đi nào từ nút Bắt đầu.` });
    if (issues.length === 0 && topoOrder(g) == null) issues.push({ message: 'Sơ đồ có vòng lặp – các đường nối phải đi theo một chiều tới nút kết thúc.' });
  }
  return issues;
}

/** The diagram in the API shape, or the first problem in words. */
export function toWorkflowGraph(g: EditorGraph, fields: ConditionField[]): WorkflowGraph | string {
  const issues = checkGraph(g);
  if (issues.length > 0) return issues[0]!.message;
  const nodes = [];
  for (const n of g.nodes) {
    const name = n.data.name.trim();
    const label = name || nodeTypeLabel[n.data.type];
    const base = { id: n.id, type: n.data.type, x: Math.round(n.x), y: Math.round(n.y), name: name || null };
    if (n.data.type === 'approval') {
      const s = n.data.step ?? newStepForm();
      if (!name) return 'Mỗi bước duyệt cần có tên.';
      if (s.approverType === 'ROLE' && !s.roleId) return `“${label}”: chọn vai trò duyệt.`;
      if (s.approverType === 'USER' && !s.userId) return `“${label}”: chọn người duyệt.`;
      if (s.escalateRoleId && !s.sla) return `“${label}”: cần thời hạn SLA để leo thang.`;
      if (s.approvalMode === 'QUORUM' && s.approverType !== 'ROLE') return `“${label}”: duyệt đủ n người chỉ dùng với bước theo vai trò.`;
      const quorum = Number(s.quorum);
      if (s.approvalMode === 'QUORUM' && !(Number.isInteger(quorum) && quorum >= 1 && quorum <= 50)) return `“${label}”: số người cần duyệt từ 1 đến 50.`;
      const sla = s.sla ? Number(s.sla) : null;
      if (sla != null && !(Number.isInteger(sla) && sla >= 1)) return `“${label}”: SLA là số giờ nguyên ≥ 1.`;
      const step: StepInput = {
        stepNo: 0, stepName: name, approvalMode: s.approvalMode, approverType: s.approverType,
        approverRoleId: s.approverType === 'ROLE' ? Number(s.roleId) : null, approverUserId: s.approverType === 'USER' ? s.userId : null,
        minAmount: null, slaHours: sla, allowDelegate: s.allowDelegate, escalateToRoleId: s.escalateRoleId ? Number(s.escalateRoleId) : null,
        skipIfApproved: s.skipIfApproved, managerLevel: s.approverType === 'LINE_MANAGER' ? Number(s.managerLevel) : null,
        quorumCount: s.approvalMode === 'QUORUM' ? quorum : null, conditions: [], allowReturn: s.allowReturn, requireCommentOnReject: s.requireCommentOnReject,
      };
      nodes.push({ ...base, step });
      continue;
    }
    if (n.data.type === 'condition') {
      const branches = [];
      const list = n.data.branches ?? [];
      if (list.length === 0) return `“${label}”: cần ít nhất một nhánh.`;
      for (const b of list) {
        if (!b.label.trim()) return `“${label}”: mỗi nhánh cần tên.`;
        if (b.conditions.length === 0) return `Nhánh “${b.label}” của “${label}” chưa có điều kiện.`;
        const conditions = [];
        for (const c of b.conditions) {
          const r = toStepCondition(c, fields);
          if (typeof r === 'string') return `Nhánh “${b.label}”: ${r}.`;
          conditions.push(r);
        }
        branches.push({ id: b.id, label: b.label.trim(), conditions });
      }
      nodes.push({ ...base, branches });
      continue;
    }
    if (n.data.type === 'parallel') {
      const list = n.data.branches ?? [];
      if (list.some(b => !b.label.trim())) return `“${label}”: mỗi nhánh cần tên.`;
      nodes.push({ ...base, branches: list.map(b => ({ id: b.id, label: b.label.trim(), conditions: [] })) });
      continue;
    }
    if (n.data.type === 'notify') {
      const t = n.data.notify!;
      if (!t.toRequester && !t.roleId && !t.userId) return `“${label}”: chọn người nhận thông báo.`;
      nodes.push({ ...base, notify: { toRequester: t.toRequester, roleId: t.roleId ? Number(t.roleId) : null, userId: t.userId, message: t.message.trim() || null,
        email: t.email, push: t.push } });
      continue;
    }
    nodes.push(base);
  }
  return { nodes, edges: g.edges.map(e => ({ source: e.source, sourceHandle: e.sourceHandle, target: e.target })) };
}

/** Readable summary of an approval step for the node card. */
export function approverSummary(s: StepForm, roleName: (id: string) => string | undefined, approverLabels: Record<string, string>): string {
  const who = s.approverType === 'ROLE' ? roleName(s.roleId) ?? 'Chưa chọn vai trò'
    : s.approverType === 'USER' ? s.userName ?? (s.userId ? `#${s.userId}` : 'Chưa chọn người duyệt')
      : s.approverType === 'LINE_MANAGER' ? `Quản lý trực tiếp cấp ${s.managerLevel}` : approverLabels[s.approverType] ?? s.approverType;
  const mode = s.approvalMode === 'ALL' ? ' · tất cả' : s.approvalMode === 'QUORUM' ? ` · đủ ${s.quorum} người` : '';
  return `${who}${mode}${s.sla ? ` · ${s.sla}h` : ''}`;
}
