import { useCallback, useEffect, useMemo, useRef, useState, type DragEvent } from 'react';
import { Link, useNavigate, useParams } from 'react-router-dom';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import {
  Background, Controls, MarkerType, ReactFlow, ReactFlowProvider, applyEdgeChanges, applyNodeChanges, useReactFlow,
  type Connection, type Edge, type EdgeChange, type NodeChange,
} from '@xyflow/react';
import '@xyflow/react/dist/style.css';
import { ArrowLeft, Bell, CheckCircle2, GitBranch, GitFork, GitMerge, LayoutGrid, PlayCircle, Plus, Redo2, Trash2, Undo2, UserCheck, XCircle, Eraser, ArrowUp, ArrowDown } from 'lucide-react';
import { Alert, Button, Checkbox, ErrorState, Field, Input, PageLoader, Select, Textarea, toast } from '../../design-system';
import { EntityPicker, ProjectPicker } from '../../components/EntityPicker';
import { HttpError } from '../../services/http';
import { adminApi } from '../../services/api';
import { orgApi, workflowConfigApi } from '../../services/platformApi';
import { useCan } from '../../hooks/usePermission';
import { P } from '../../types/permissions';
import type { DefinitionDto, DefinitionInput, GraphNodeType, SimulationResult } from '../../types/platform';
import { ConditionEditor } from '../../modules/workflow/ConditionEditor';
import { SimulationDialog } from '../../modules/workflow/SimulationDialog';
import {
  autoLayout, checkGraph, COL, edgeId, ELSE, ROW, fromDefinition, MAX_BRANCHES, newBranch, newId, newNodeData, nodeTypeLabel, outputs, starterGraph, stepNumbers,
  toWorkflowGraph, type EditorGraph, type NodeData, type StepForm,
} from '../../modules/workflow/graph';
import { DesignerViewContext, nodeTypes, type DesignerNode } from '../../modules/workflow/designer/nodes';
import { parseNumber } from '../../utils/format';
import { approvalMode, approverType, documentType } from '../../utils/labels';

const pickUsers = async (q: string) => (await workflowConfigApi.candidates(q)).map(u => ({ id: u.id, label: u.fullName, sub: u.userName }));
const DND_TYPE = 'application/x-conbase-wf-node';

interface InfoForm { code: string; name: string; type: string; scope: string; branchId: string; projectId: number | null; projectLabel: string | null; min: string; max: string; priority: string }
const emptyInfo: InfoForm = { code: '', name: '', type: 'PURCHASE_REQUEST', scope: 'COMPANY', branchId: '', projectId: null, projectLabel: null, min: '', max: '', priority: '0' };

const palette: { type: GraphNodeType; icon: typeof UserCheck; hint: string; cls: string }[] = [
  { type: 'approval', icon: UserCheck, hint: 'Một cấp duyệt', cls: 'text-primary' },
  { type: 'condition', icon: GitBranch, hint: 'Rẽ nhánh theo dữ liệu chứng từ', cls: 'text-brand-orange-ink' },
  { type: 'parallel', icon: GitFork, hint: 'Các nhánh duyệt cùng lúc', cls: 'text-violet-700' },
  { type: 'join', icon: GitMerge, hint: 'Chờ mọi nhánh song song xong', cls: 'text-violet-700' },
  { type: 'notify', icon: Bell, hint: 'Báo tin, không chờ duyệt', cls: 'text-primary' },
  { type: 'approved', icon: CheckCircle2, hint: 'Kết thúc – được duyệt', cls: 'text-success' },
  { type: 'rejected', icon: XCircle, hint: 'Kết thúc – không cho trình', cls: 'text-danger' },
];

type Snapshot = { nodes: DesignerNode[]; edges: Edge[] };
const toRfNodes = (g: EditorGraph): DesignerNode[] => g.nodes.map(n => ({
  id: n.id, type: n.data.type, position: { x: n.x, y: n.y }, data: n.data, deletable: n.data.type !== 'start', ariaLabel: `${nodeTypeLabel[n.data.type]}: ${n.data.name}`,
}));
const toRfEdges = (g: EditorGraph): Edge[] => g.edges.map(e => ({ id: e.id, source: e.source, sourceHandle: e.sourceHandle, target: e.target }));
const toEditor = (nodes: DesignerNode[], edges: Edge[]): EditorGraph => ({
  nodes: nodes.map(n => ({ id: n.id, x: n.position.x, y: n.position.y, data: n.data })),
  edges: edges.map(e => ({ id: e.id, source: e.source, sourceHandle: e.sourceHandle ?? null, target: e.target })),
});

export default function WorkflowDesignerPage() {
  const { id } = useParams();
  const isNew = !id || id === 'new';
  const defs = useQuery({ queryKey: ['wf-definitions'], queryFn: workflowConfigApi.definitions, enabled: !isNew });
  const def = isNew ? undefined : defs.data?.find(d => d.id === Number(id));
  if (!isNew && defs.isLoading) return <PageLoader />;
  if (!isNew && defs.error) return <ErrorState error={defs.error} onRetry={() => defs.refetch()} />;
  if (!isNew && !def) return <Alert tone="danger">Không tìm thấy quy trình #{id}. <Link className="underline" to="/admin/workflows">Về danh sách</Link></Alert>;
  return <ReactFlowProvider><Designer key={def?.id ?? 'new'} def={def} /></ReactFlowProvider>;
}

function Designer({ def }: { def?: DefinitionDto }) {
  const qc = useQueryClient();
  const navigate = useNavigate();
  const rf = useReactFlow<DesignerNode, Edge>();
  const readOnly = !!def && !def.isActive;
  const canSeeRoles = useCan(P.core.roleView);
  const roles = useQuery({ queryKey: ['roles'], queryFn: adminApi.roles, enabled: canSeeRoles, retry: false });
  const types = useQuery({ queryKey: ['wf-doc-types'], queryFn: workflowConfigApi.documentTypes, staleTime: 3_600_000 });
  const branchList = useQuery({ queryKey: ['org-branches'], queryFn: orgApi.branches, retry: false });

  const initial = useMemo(() => (def ? fromDefinition(def) : starterGraph()), [def]);
  const [nodes, setNodes] = useState<DesignerNode[]>(() => toRfNodes(initial));
  const [edges, setEdges] = useState<Edge[]>(() => toRfEdges(initial));
  const [info, setInfo] = useState<InfoForm>(() => (def ? {
    code: def.workflowCode, name: def.workflowName, type: def.documentType, scope: def.projectId ? 'PROJECT' : def.branchId ? 'BRANCH' : 'COMPANY',
    branchId: def.branchId?.toString() ?? '', projectId: def.projectId, projectLabel: def.projectId ? def.scopeLabel ?? `#${def.projectId}` : null,
    min: def.minAmount?.toString() ?? '', max: def.maxAmount?.toString() ?? '', priority: String(def.priority),
  } : emptyInfo));
  const fields = useQuery({ queryKey: ['wf-cond-fields', info.type], queryFn: () => workflowConfigApi.conditionFields(info.type), retry: false });
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  const [dirty, setDirty] = useState(false);
  const [simDraft, setSimDraft] = useState<DefinitionInput | null>(null);
  const [route, setRoute] = useState<{ nodes: Set<string>; edges: Set<string>; outcome: string | null } | null>(null);

  // ---- undo / redo: snapshots taken before each change; typing into one field within a second counts as one change
  const past = useRef<Snapshot[]>([]);
  const future = useRef<Snapshot[]>([]);
  const lastKey = useRef<{ key: string; at: number } | null>(null);
  const [, bump] = useState(0);
  const latest = useRef<Snapshot>({ nodes, edges });
  latest.current = { nodes, edges };
  const commit = useCallback((key?: string) => {
    const now = Date.now();
    if (key && lastKey.current?.key === key && now - lastKey.current.at < 1000) { lastKey.current.at = now; return; }
    lastKey.current = key ? { key, at: now } : null;
    past.current = [...past.current.slice(-49), latest.current];
    future.current = [];
    setDirty(true); setRoute(null); bump(x => x + 1);
  }, []);
  const undo = () => {
    const prev = past.current.pop(); if (!prev) return;
    future.current.push(latest.current); setNodes(prev.nodes); setEdges(prev.edges); lastKey.current = null; setRoute(null); bump(x => x + 1);
  };
  const redo = () => {
    const next = future.current.pop(); if (!next) return;
    past.current.push(latest.current); setNodes(next.nodes); setEdges(next.edges); lastKey.current = null; setRoute(null); bump(x => x + 1);
  };

  useEffect(() => {
    if (!dirty) return;
    const h = (e: BeforeUnloadEvent) => { e.preventDefault(); };
    window.addEventListener('beforeunload', h);
    return () => window.removeEventListener('beforeunload', h);
  }, [dirty]);

  const graph = useMemo(() => toEditor(nodes, edges), [nodes, edges]);
  const issues = useMemo(() => checkGraph(graph), [graph]);
  const stepNo = useMemo(() => stepNumbers(graph), [graph]);
  const roleName = useCallback((rid: string) => roles.data?.find(r => String(r.id) === rid)?.roleName, [roles.data]);
  const view = useMemo(() => ({ stepNo, problems: new Set(issues.map(i => i.nodeId).filter((x): x is string => !!x)), route: route?.nodes ?? null, roleName }),
    [stepNo, issues, route, roleName]);
  const selectedNode = nodes.find(n => n.selected);
  const selectedEdge = selectedNode ? undefined : edges.find(e => e.selected);
  const nodeName = (nid: string) => { const n = nodes.find(x => x.id === nid); return n ? (n.data.name || nodeTypeLabel[n.data.type]) : nid; };

  // ---- React Flow callbacks
  const onNodesChange = useCallback((changes: NodeChange<DesignerNode>[]) => {
    setNodes(ns => applyNodeChanges(changes.filter(c => c.type !== 'remove'), ns));
  }, []);
  const onEdgesChange = useCallback((changes: EdgeChange[]) => setEdges(es => applyEdgeChanges(changes.filter(c => c.type !== 'remove'), es)), []);
  /** Deleting (Delete key or panel button): never the start node; one undo step for the node and its lines. */
  const removeElements = useCallback((nodeIds: string[], edgeIds: string[]) => {
    const drop = new Set(nodeIds.filter(nid => latest.current.nodes.find(n => n.id === nid)?.data.type !== 'start'));
    const dropEdges = new Set(edgeIds);
    if (drop.size === 0 && dropEdges.size === 0) return;
    commit();
    setNodes(ns => ns.filter(n => !drop.has(n.id)));
    setEdges(es => es.filter(e => !dropEdges.has(e.id) && !drop.has(e.source) && !drop.has(e.target)));
  }, [commit]);
  const onBeforeDelete = useCallback(async ({ nodes: ns, edges: es }: { nodes: DesignerNode[]; edges: Edge[] }) => {
    removeElements(ns.map(n => n.id), es.map(e => e.id));
    return false; // handled above
  }, [removeElements]);
  /** One line per output: connecting an output again moves its line. */
  const connect = useCallback((source: string, handle: string | null, target: string | null) => {
    commit();
    setEdges(es => {
      const rest = es.filter(e => !(e.source === source && (e.sourceHandle ?? null) === handle));
      return target ? [...rest, { id: edgeId(source, handle), source, sourceHandle: handle, target }] : rest;
    });
  }, [commit]);
  const isValidConnection = useCallback((c: Connection | Edge) => c.source !== c.target
    && latest.current.nodes.find(n => n.id === c.target)?.data.type !== 'start', []);
  const onConnect = useCallback((c: Connection) => { if (isValidConnection(c)) connect(c.source, c.sourceHandle ?? null, c.target); }, [connect, isValidConnection]);

  // ---- adding nodes
  const addNode = useCallback((type: GraphNodeType, at?: { x: number; y: number }) => {
    const cur = latest.current;
    const from = at ? undefined : cur.nodes.find(n => n.selected);
    const approvals = cur.nodes.filter(n => n.data.type === 'approval').length;
    let position = at;
    if (!position) {
      if (from) {
        // below the selected node; under a condition, below the branch that will get the new node
        const outs = outputs({ id: from.id, x: 0, y: 0, data: from.data });
        const free = outs.findIndex(h => h !== ELSE && !cur.edges.some(e => e.source === from.id && (e.sourceHandle ?? null) === h));
        const k = (from.data.type === 'condition' || from.data.type === 'parallel') && free > 0 ? free - (outs.length - 1) / 2 : 0;
        position = { x: from.position.x + k * COL, y: from.position.y + ROW };
      } else {
        const maxY = Math.max(0, ...cur.nodes.map(n => n.position.y));
        position = { x: 0, y: maxY + ROW };
      }
    }
    const nid = newId({ approval: 'a', condition: 'c', notify: 'n', approved: 'ok', rejected: 'no', parallel: 'p', join: 'j', start: 's' }[type]);
    commit();
    const data0 = newNodeData(type, approvals);
    const node: DesignerNode = { id: nid, type, position, data: data0, selected: true, ariaLabel: `${nodeTypeLabel[type]}: ${data0.name}` };
    setNodes(ns => [...ns.map(n => (n.selected ? { ...n, selected: false } : n)), node]);
    if (from) {
      // a free output of the selected node gets the new node; otherwise the new node is inserted into its first line (from → new → old target)
      const outs = outputs({ id: from.id, x: 0, y: 0, data: from.data });
      const free = outs.find(h => h !== ELSE && !cur.edges.some(e => e.source === from.id && (e.sourceHandle ?? null) === h));
      const taken = free === undefined ? cur.edges.find(e => e.source === from.id && (e.sourceHandle ?? null) === outs[0]) : undefined;
      const firstOut = outputs({ id: nid, x: 0, y: 0, data: node.data })[0];
      if (free !== undefined) setEdges(es => [...es, { id: edgeId(from.id, free), source: from.id, sourceHandle: free, target: nid }]);
      else if (taken) {
        setEdges(es => [...es.filter(e => e.id !== taken.id), { id: edgeId(from.id, taken.sourceHandle ?? null), source: from.id, sourceHandle: taken.sourceHandle ?? null, target: nid },
          ...(firstOut !== undefined ? [{ id: edgeId(nid, firstOut), source: nid, sourceHandle: firstOut, target: taken.target }] : [])]);
        // make room: shift what follows to the right
        const after = new Set<string>([taken.target]);
        const queue = [taken.target];
        while (queue.length) { const x = queue.shift()!; for (const e of cur.edges) if (e.source === x && !after.has(e.target)) { after.add(e.target); queue.push(e.target); } }
        setNodes(ns => ns.map(n => (after.has(n.id) && n.position.y >= position!.y - 1 ? { ...n, position: { x: n.position.x, y: n.position.y + ROW } } : n)));
      }
    }
    if (!at) window.setTimeout(() => void rf.fitView({ padding: 0.2, maxZoom: 1, duration: 200 }), 30); // keep the new node in sight
  }, [commit, rf]);
  const onDrop = (e: DragEvent) => {
    e.preventDefault();
    const type = e.dataTransfer.getData(DND_TYPE) as GraphNodeType;
    if (!type || readOnly) return;
    addNode(type, rf.screenToFlowPosition({ x: e.clientX, y: e.clientY }));
  };

  const setData = (nid: string, patch: Partial<NodeData>, key?: string) => {
    commit(key ? `${nid}:${key}` : undefined);
    setNodes(ns => ns.map(n => {
      if (n.id !== nid) return n;
      const data = { ...n.data, ...patch };
      return { ...n, data, ariaLabel: `${nodeTypeLabel[data.type]}: ${data.name}` };
    }));
  };
  const relayout = () => {
    commit();
    const g = autoLayout(toEditor(nodes, edges));
    const pos = new Map(g.nodes.map(n => [n.id, { x: n.x, y: n.y }]));
    setNodes(ns => ns.map(n => ({ ...n, position: pos.get(n.id) ?? n.position })));
    window.setTimeout(() => void rf.fitView({ padding: 0.2, duration: 300 }), 50);
  };

  // ---- save / simulate
  const build = (): DefinitionInput | string => {
    if (!info.code.trim() || !info.name.trim()) return 'Nhập mã và tên quy trình (bảng “Thông tin chung” – bấm vào nền trống của sơ đồ).';
    if (info.scope === 'BRANCH' && !info.branchId) return 'Chọn chi nhánh áp dụng.';
    if (info.scope === 'PROJECT' && !info.projectId) return 'Chọn dự án áp dụng.';
    const g = toWorkflowGraph(graph, fields.data ?? []);
    if (typeof g === 'string') return g;
    return {
      workflowCode: info.code.trim(), workflowName: info.name.trim(), documentType: info.type, companyId: null,
      branchId: info.scope === 'BRANCH' ? Number(info.branchId) : null, projectId: info.scope === 'PROJECT' ? info.projectId : null,
      minAmount: info.min ? parseNumber(info.min) : null, maxAmount: info.max ? parseNumber(info.max) : null, priority: Number(info.priority) || 0, isActive: true,
      steps: [], graph: g,
    };
  };
  const simulate = () => { const d = build(); if (typeof d === 'string') return setErr(d); setErr(undefined); setSimDraft(d); };
  const showRoute = (r: SimulationResult) => {
    if (!r.route) return setRoute(null);
    const ids = r.route.map(x => x.nodeId);
    const es = new Set<string>();
    for (let i = 1; i < ids.length; i++) { const e = edges.find(x => x.source === ids[i - 1] && x.target === ids[i]); if (e) es.add(e.id); }
    setRoute({ nodes: new Set(ids), edges: es, outcome: r.outcome ?? null });
  };
  const save = async () => {
    const input = build();
    if (typeof input === 'string') return setErr(input);
    setBusy(true); setErr(undefined);
    try {
      await workflowConfigApi.save(input);
      setDirty(false);
      toast.success(def ? 'Đã lưu phiên bản mới.' : 'Đã tạo quy trình.');
      await qc.invalidateQueries({ queryKey: ['wf-definitions'] });
      navigate('/admin/workflows');
    } catch (e) { setErr(e instanceof HttpError ? e.message : String(e)); } finally { setBusy(false); }
  };
  const leave = (e: React.MouseEvent) => { if (dirty && !window.confirm('Sơ đồ có thay đổi chưa lưu. Rời trang?')) e.preventDefault(); };

  const displayEdges = useMemo(() => edges.map(e => {
    const src = nodes.find(n => n.id === e.source);
    const label = src?.data.type === 'condition' || src?.data.type === 'parallel'
      ? (e.sourceHandle === ELSE ? 'Trường hợp khác' : src.data.branches?.find(b => b.id === e.sourceHandle)?.label) : undefined;
    const on = route?.edges.has(e.id);
    const dim = route != null && !on;
    const color = e.selected ? '#0B3D91' : on ? '#FF8A00' : '#94A3B8';
    return {
      ...e, type: 'smoothstep', label, markerEnd: { type: MarkerType.ArrowClosed, color, width: 18, height: 18 },
      style: { stroke: color, strokeWidth: on || e.selected ? 2.5 : 1.75, opacity: dim ? 0.3 : 1 },
      labelStyle: { fontSize: 11, fill: '#172033' }, labelBgStyle: { fill: '#FFFFFF' }, labelBgPadding: [4, 2] as [number, number], ariaLabel: `Nối ${nodeName(e.source)}${label ? ` (${label})` : ''} tới ${nodeName(e.target)}`,
    };
  }), [edges, nodes, route]); // eslint-disable-line react-hooks/exhaustive-deps

  const roleOptions = roles.data?.map(r => <option key={r.id} value={r.id}>{r.roleName}</option>);
  const targetsFor = (src: string) => nodes.filter(n => n.id !== src && n.data.type !== 'start');

  return (
    <div className="flex flex-col gap-3">
      <div className="flex flex-wrap items-center gap-2">
        <Link to="/admin/workflows" onClick={leave} className="inline-flex min-h-[40px] items-center gap-1 rounded-md px-2 text-sm font-medium text-primary hover:bg-primary-soft">
          <ArrowLeft className="h-4 w-4" aria-hidden /> Quy trình duyệt
        </Link>
        <h1 className="min-w-0 flex-1 truncate text-lg font-semibold text-ink">
          {def ? `${def.workflowName} (${def.workflowCode} · v${def.versionNo})` : 'Thiết kế quy trình mới'}
          {readOnly && <span className="ml-2 text-sm font-normal text-ink-muted">– phiên bản đã tắt, chỉ xem</span>}
        </h1>
        {!readOnly && <>
          <Button size="sm" variant="ghost" icon={<Undo2 className="h-4 w-4" />} disabled={past.current.length === 0} onClick={undo}>Hoàn tác</Button>
          <Button size="sm" variant="ghost" icon={<Redo2 className="h-4 w-4" />} disabled={future.current.length === 0} onClick={redo}>Làm lại</Button>
          <Button size="sm" variant="secondary" icon={<LayoutGrid className="h-4 w-4" />} onClick={relayout}>Sắp xếp tự động</Button>
        </>}
        <Button size="sm" variant="secondary" icon={<PlayCircle className="h-4 w-4" />} onClick={simulate}>Mô phỏng</Button>
        {!readOnly && <Button size="sm" loading={busy} onClick={save}>{def ? 'Lưu phiên bản mới' : 'Tạo quy trình'}</Button>}
      </div>
      {err && <Alert tone="danger">{err}</Alert>}
      {route && (
        <Alert tone={route.outcome === 'APPROVED' ? 'success' : 'warning'}>
          <span className="flex flex-wrap items-center gap-2">
            Đường đi mô phỏng được tô màu cam{route.outcome === 'REJECTED' ? ' – kết thúc ở nút Không duyệt' : route.outcome === 'NO_BRANCH' ? ' – dừng ở điều kiện không có nhánh phù hợp' : ''}.
            <Button size="sm" variant="ghost" icon={<Eraser className="h-4 w-4" />} onClick={() => setRoute(null)}>Bỏ tô</Button>
          </span>
        </Alert>
      )}

      <div className="grid gap-3 lg:grid-cols-[180px_minmax(0,1fr)_360px]">
        {/* palette */}
        <aside aria-label="Thành phần sơ đồ" className="rounded-lg border border-line bg-surface p-2">
          <h2 className="px-1 pb-1 text-xs font-semibold uppercase tracking-wide text-ink-muted">Thêm nút</h2>
          <ul className="grid grid-cols-2 gap-1 sm:grid-cols-5 lg:grid-cols-1">
            {palette.map(p => (
              <li key={p.type}>
                <button type="button" disabled={readOnly} draggable={!readOnly} title={p.hint}
                  onDragStart={e => { e.dataTransfer.setData(DND_TYPE, p.type); e.dataTransfer.effectAllowed = 'move'; }}
                  onClick={() => addNode(p.type)}
                  className="flex min-h-[44px] w-full cursor-grab items-center gap-2 rounded-md border border-line px-2 py-1.5 text-left text-sm text-ink hover:border-primary hover:bg-primary-soft disabled:cursor-not-allowed disabled:opacity-50">
                  <p.icon className={`h-4 w-4 shrink-0 ${p.cls}`} aria-hidden />
                  <span><span className="block font-medium">{nodeTypeLabel[p.type]}</span><span className="block text-xs text-ink-muted">{p.hint}</span></span>
                </button>
              </li>
            ))}
          </ul>
          <p className="mt-2 px-1 text-xs text-ink-muted">Kéo vào sơ đồ, hoặc bấm để thêm sau nút đang chọn. Nối dây từ chấm dưới của nút này tới chấm trên của nút sau. Phím Delete xóa nút / dây đang chọn.</p>
        </aside>

        {/* canvas */}
        <section aria-label="Sơ đồ quy trình" className="h-[60vh] min-h-[480px] overflow-hidden rounded-lg border border-line bg-brand-mist lg:h-[calc(100vh-12rem)]"
          onDragOver={e => { e.preventDefault(); e.dataTransfer.dropEffect = 'move'; }} onDrop={onDrop}>
          <DesignerViewContext.Provider value={view}>
            <ReactFlow<DesignerNode, Edge> nodes={nodes} edges={displayEdges} nodeTypes={nodeTypes}
              onNodesChange={onNodesChange} onEdgesChange={onEdgesChange} onConnect={onConnect} isValidConnection={isValidConnection}
              onBeforeDelete={onBeforeDelete} onNodeDragStart={() => commit()} deleteKeyCode={readOnly ? null : ['Delete', 'Backspace']}
              nodesDraggable={!readOnly} nodesConnectable={!readOnly} edgesReconnectable={false} fitView fitViewOptions={{ padding: 0.2 }}
              nodeOrigin={[0.5, 0]} minZoom={0.2} maxZoom={1.75} proOptions={{ hideAttribution: true }}
              ariaLabelConfig={{ 'node.a11yDescription.default': 'Nhấn Enter hoặc Space để chọn nút; mũi tên để di chuyển.' }}>
              <Background gap={20} color="#CBD5E1" />
              <Controls showInteractive={false} aria-label="Phóng to, thu nhỏ" />
            </ReactFlow>
          </DesignerViewContext.Provider>
        </section>

        {/* properties */}
        <aside aria-label="Thuộc tính" className="max-h-none overflow-y-auto rounded-lg border border-line bg-surface p-4 lg:max-h-[calc(100vh-12rem)]">
          <fieldset disabled={readOnly} className="min-w-0 space-y-4">
            {selectedNode ? (
              <NodePanel key={selectedNode.id} node={selectedNode} stepNo={stepNo.get(selectedNode.id)} fields={fields.data ?? []} roleOptions={roleOptions} canSeeRoles={canSeeRoles}
                setData={(patch, key) => setData(selectedNode.id, patch, key)}
                outputsUi={outputs({ id: selectedNode.id, x: 0, y: 0, data: selectedNode.data }).map(h => {
                  const cur = edges.find(e => e.source === selectedNode.id && (e.sourceHandle ?? null) === h);
                  const label = h == null ? 'Bước tiếp theo' : h === ELSE ? 'Trường hợp khác → tới' : `Nhánh “${selectedNode.data.branches?.find(b => b.id === h)?.label ?? ''}” → tới`;
                  return (
                    <Field key={h ?? 'out'} label={label} hint={h === ELSE ? 'Bỏ trống: chứng từ không khớp nhánh nào sẽ không trình được.' : undefined}>
                      <Select value={cur?.target ?? ''} onChange={e => connect(selectedNode.id, h, e.target.value || null)}>
                        <option value="">— Chưa nối —</option>
                        {targetsFor(selectedNode.id).map(n => <option key={n.id} value={n.id}>{stepNo.has(n.id) ? `#${stepNo.get(n.id)} ` : ''}{n.data.name || nodeTypeLabel[n.data.type]}</option>)}
                      </Select>
                    </Field>
                  );
                })}
                onDelete={() => removeElements([selectedNode.id], [])} />
            ) : selectedEdge ? (
              <div className="space-y-3">
                <h2 className="text-base font-semibold text-ink">Đường nối</h2>
                <p className="text-sm text-ink">{nodeName(selectedEdge.source)} → {nodeName(selectedEdge.target)}</p>
                <Button variant="danger" size="sm" icon={<Trash2 className="h-4 w-4" />} onClick={() => removeElements([], [selectedEdge.id])}>Xóa đường nối</Button>
              </div>
            ) : (
              <>
                <h2 className="text-base font-semibold text-ink">Thông tin chung</h2>
                <p className="text-xs text-ink-muted">Lưu tạo phiên bản mới; chứng từ đang duyệt tiếp tục theo phiên bản cũ. Người trình không bao giờ tự duyệt chứng từ của mình.</p>
                {!canSeeRoles && <Alert tone="warning">Bạn không có quyền xem vai trò – chỉ cấu hình được bước theo người cụ thể / quản lý.</Alert>}
                <Field label="Mã quy trình" required hint={def ? 'Giữ nguyên mã để tạo phiên bản mới' : undefined}>
                  <Input value={info.code} maxLength={50} disabled={!!def} onChange={e => { setInfo({ ...info, code: e.target.value }); setDirty(true); }} /></Field>
                <Field label="Tên quy trình" required><Input value={info.name} maxLength={255} onChange={e => { setInfo({ ...info, name: e.target.value }); setDirty(true); }} /></Field>
                <Field label="Loại chứng từ" required hint="Đổi loại chứng từ sẽ xóa điều kiện của các nhánh (trường dữ liệu khác nhau).">
                  <Select value={info.type} onChange={e => {
                    commit(); setInfo({ ...info, type: e.target.value });
                    setNodes(ns => ns.map(n => (n.data.type === 'condition' ? { ...n, data: { ...n.data, branches: (n.data.branches ?? []).map(b => ({ ...b, conditions: [] })) } } : n)));
                  }}>{(types.data ?? [info.type]).map(t => <option key={t} value={t}>{documentType[t] ?? t}</option>)}</Select></Field>
                <Field label="Phạm vi áp dụng"><Select value={info.scope} onChange={e => { setInfo({ ...info, scope: e.target.value }); setDirty(true); }}>
                  <option value="COMPANY">Toàn công ty</option><option value="BRANCH">Một chi nhánh</option><option value="PROJECT">Một dự án</option></Select></Field>
                {info.scope === 'BRANCH' && <Field label="Chi nhánh" required><Select value={info.branchId} onChange={e => { setInfo({ ...info, branchId: e.target.value }); setDirty(true); }}>
                  <option value="">— Chọn —</option>{branchList.data?.map(b => <option key={b.id} value={b.id}>{b.branchName}</option>)}</Select></Field>}
                {info.scope === 'PROJECT' && <Field label="Dự án" required><ProjectPicker value={info.projectId} valueLabel={info.projectLabel}
                  onChange={(pid, label) => { setInfo({ ...info, projectId: pid, projectLabel: label }); setDirty(true); }} /></Field>}
                <Field label="Ưu tiên" hint="0–1000; số lớn được chọn trước khi nhiều quy trình cùng khớp"><Input inputMode="numeric" value={info.priority} onChange={e => { setInfo({ ...info, priority: e.target.value }); setDirty(true); }} /></Field>
                <div className="grid grid-cols-2 gap-3">
                  <Field label="Giá trị từ (VND)"><Input inputMode="decimal" value={info.min} onChange={e => { setInfo({ ...info, min: e.target.value }); setDirty(true); }} /></Field>
                  <Field label="Giá trị đến (VND)"><Input inputMode="decimal" value={info.max} onChange={e => { setInfo({ ...info, max: e.target.value }); setDirty(true); }} /></Field>
                </div>
                <section aria-label="Kiểm tra sơ đồ">
                  <h3 className="mb-1 text-sm font-semibold text-ink">Kiểm tra sơ đồ</h3>
                  {issues.length === 0 ? <p className="text-sm text-success">Sơ đồ hợp lệ về cấu trúc.</p> : (
                    <ul className="space-y-1 text-sm">
                      {issues.map((i, k) => (
                        <li key={k}>
                          {i.nodeId
                            ? <button type="button" className="text-left text-danger underline-offset-2 hover:underline" onClick={() => {
                              setNodes(ns => ns.map(n => ({ ...n, selected: n.id === i.nodeId })));
                              const n = nodes.find(x => x.id === i.nodeId); if (n) void rf.setCenter(n.position.x, n.position.y + 40, { zoom: 1, duration: 300 });
                            }}>{i.message}</button>
                            : <span className="text-danger">{i.message}</span>}
                        </li>
                      ))}
                    </ul>
                  )}
                </section>
              </>
            )}
          </fieldset>
        </aside>
      </div>
      {simDraft && <SimulationDialog open draft={simDraft} onResult={showRoute} onClose={() => setSimDraft(null)} />}
    </div>
  );
}

function NodePanel({ node, stepNo, fields, roleOptions, canSeeRoles, setData, outputsUi, onDelete }: {
  node: DesignerNode; stepNo?: number; fields: Parameters<typeof ConditionEditor>[0]['fields']; roleOptions?: JSX.Element[]; canSeeRoles: boolean;
  setData: (patch: Partial<NodeData>, key?: string) => void; outputsUi: JSX.Element[]; onDelete: () => void;
}) {
  const d = node.data;
  const t = d.type;
  const setStep = (patch: Partial<StepForm>, key?: string) => setData({ step: { ...d.step!, ...patch } }, key);
  const branches = d.branches ?? [];
  const setBranches = (b: typeof branches, key?: string) => setData({ branches: b }, key);
  return (
    <>
      <div className="flex items-center gap-2">
        <h2 className="min-w-0 flex-1 text-base font-semibold text-ink">{nodeTypeLabel[t]}{stepNo != null && <span className="ml-1 text-ink-muted">#{stepNo}</span>}</h2>
        {t !== 'start' && <Button size="sm" variant="ghost" icon={<Trash2 className="h-4 w-4" />} onClick={onDelete}>Xóa nút</Button>}
      </div>
      {t !== 'start' && (
        <Field label={t === 'approval' ? 'Tên bước' : 'Tên hiển thị'} required={t === 'approval'}>
          <Input value={d.name} maxLength={255} placeholder={t === 'approval' ? 'Ví dụ: Trưởng phòng duyệt' : undefined} onChange={e => setData({ name: e.target.value }, 'name')} />
        </Field>
      )}
      {t === 'start' && <p className="text-sm text-ink-muted">Điểm bắt đầu khi chứng từ được trình duyệt. Nối tới bước đầu tiên hoặc một điều kiện.</p>}
      {t === 'approval' && d.step && <>
        {!canSeeRoles && d.step.approverType === 'ROLE' && <Alert tone="warning">Không xem được danh sách vai trò.</Alert>}
        <Field label="Người duyệt"><Select value={d.step.approverType} onChange={e => setStep({ approverType: e.target.value })}>
          {Object.entries(approverType).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field>
        {d.step.approverType === 'ROLE' && <Field label="Vai trò" required><Select value={d.step.roleId} onChange={e => setStep({ roleId: e.target.value })}><option value="">— Chọn —</option>{roleOptions}</Select></Field>}
        {d.step.approverType === 'LINE_MANAGER' && <Field label="Cấp quản lý" hint="1 = quản lý trực tiếp; 2 = quản lý của người đó…"><Select value={d.step.managerLevel} onChange={e => setStep({ managerLevel: e.target.value })}>
          {[1, 2, 3, 4, 5].map(n => <option key={n} value={n}>Cấp {n}</option>)}</Select></Field>}
        {d.step.approverType === 'USER' && <Field label="Người cụ thể" required><EntityPicker queryKey="wf-step-user" search={pickUsers} value={d.step.userId} valueLabel={d.step.userName}
          onChange={(uid, label) => setStep({ userId: uid, userName: label })} /></Field>}
        <Field label="Cách duyệt"><Select value={d.step.approvalMode} onChange={e => setStep({ approvalMode: e.target.value })}>
          {Object.entries(approvalMode).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field>
        {d.step.approvalMode === 'QUORUM' && <Field label="Số người cần duyệt" hint="Trong số người có vai trò ở bước này"><Input inputMode="numeric" value={d.step.quorum} onChange={e => setStep({ quorum: e.target.value }, 'quorum')} /></Field>}
        <Field label="Thời hạn SLA (giờ)"><Input inputMode="numeric" value={d.step.sla} onChange={e => setStep({ sla: e.target.value }, 'sla')} /></Field>
        <Field label="Leo thang tới vai trò" hint="Báo khi quá 2 lần SLA"><Select value={d.step.escalateRoleId} onChange={e => setStep({ escalateRoleId: e.target.value })}>
          <option value="">— Không leo thang —</option>{roleOptions}</Select></Field>
        <div className="flex flex-col">
          <Checkbox label="Cho phép ủy quyền" checked={d.step.allowDelegate} onChange={v => setStep({ allowDelegate: v })} />
          <Checkbox label="Tự bỏ qua nếu người duyệt đã duyệt ở bước trước" checked={d.step.skipIfApproved} onChange={v => setStep({ skipIfApproved: v })} />
          <Checkbox label="Cho phép trả lại người trình" checked={d.step.allowReturn} onChange={v => setStep({ allowReturn: v })} />
          <Checkbox label="Bắt buộc ghi lý do khi từ chối" checked={d.step.requireCommentOnReject} onChange={v => setStep({ requireCommentOnReject: v })} />
        </div>
        <p className="text-xs text-ink-muted">Duyệt: đi tiếp theo đường nối. Từ chối hoặc trả lại người trình: yêu cầu kết thúc tại bước này. “Cho phép trả lại” cũng cho phép trả về bước duyệt trước (không qua nút song song / gộp nhánh).</p>
      </>}
      {t === 'condition' && <>
        <p className="text-xs text-ink-muted">Các nhánh được xét từ trên xuống; chứng từ đi theo nhánh đầu tiên thỏa <b>mọi</b> điều kiện của nhánh. Không khớp nhánh nào thì đi “Trường hợp khác”.</p>
        <ol className="space-y-3">
          {branches.map((b, i) => (
            <li key={b.id} className="rounded-md border border-line p-3">
              <div className="mb-2 flex items-center gap-1">
                <Input aria-label={`Tên nhánh ${i + 1}`} value={b.label} maxLength={100} onChange={e => setBranches(branches.map(x => (x.id === b.id ? { ...x, label: e.target.value } : x)), `${b.id}:label`)} />
                <Button size="sm" variant="ghost" aria-label={`Đưa nhánh ${i + 1} lên`} disabled={i === 0} icon={<ArrowUp className="h-4 w-4" />}
                  onClick={() => { const n = [...branches]; [n[i - 1], n[i]] = [n[i]!, n[i - 1]!]; setBranches(n); }} />
                <Button size="sm" variant="ghost" aria-label={`Đưa nhánh ${i + 1} xuống`} disabled={i === branches.length - 1} icon={<ArrowDown className="h-4 w-4" />}
                  onClick={() => { const n = [...branches]; [n[i + 1], n[i]] = [n[i]!, n[i + 1]!]; setBranches(n); }} />
                <Button size="sm" variant="ghost" aria-label={`Xóa nhánh ${i + 1}`} disabled={branches.length === 1} icon={<Trash2 className="h-4 w-4" />}
                  onClick={() => setBranches(branches.filter(x => x.id !== b.id))} />
              </div>
              <ConditionEditor compact fields={fields} value={b.conditions} subject={`nhánh ${i + 1}`} emptyText="Chưa có điều kiện – thêm ít nhất một."
                onChange={v => setBranches(branches.map(x => (x.id === b.id ? { ...x, conditions: v } : x)), `${b.id}:cond`)} />
            </li>
          ))}
        </ol>
        <Button size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />} disabled={branches.length >= MAX_BRANCHES}
          onClick={() => setBranches([...branches, newBranch(branches.length + 1)])}>Thêm nhánh</Button>
      </>}
      {t === 'parallel' && <>
        <p className="text-xs text-ink-muted">Mọi nhánh bắt đầu cùng lúc. Các nhánh phải gặp lại nhau ở <b>một</b> nút Gộp nhánh; chứng từ đi tiếp khi mọi nhánh đã duyệt xong. Trong nhánh có thể đặt bước duyệt, điều kiện, thông báo.</p>
        <ol className="space-y-2">
          {branches.map((b, i) => (
            <li key={b.id} className="flex items-center gap-1">
              <Input aria-label={`Tên nhánh song song ${i + 1}`} value={b.label} maxLength={100} onChange={e => setBranches(branches.map(x => (x.id === b.id ? { ...x, label: e.target.value } : x)), `${b.id}:label`)} />
              <Button size="sm" variant="ghost" aria-label={`Xóa nhánh song song ${i + 1}`} disabled={branches.length <= 2} icon={<Trash2 className="h-4 w-4" />}
                onClick={() => setBranches(branches.filter(x => x.id !== b.id))} />
            </li>
          ))}
        </ol>
        <Button size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />} disabled={branches.length >= MAX_BRANCHES}
          onClick={() => setBranches([...branches, newBranch(branches.length + 1)])}>Thêm nhánh</Button>
      </>}
      {t === 'join' && <p className="text-sm text-ink-muted">Chờ tới khi mọi nhánh của nút Song song (các nhánh thực sự đi qua) đã xong rồi mới đi tiếp. Nối các nhánh vào đây và nối một đường ra.</p>}
      {t === 'notify' && d.notify && <>
        <Checkbox label="Gửi cho người trình" checked={d.notify.toRequester} onChange={v => setData({ notify: { ...d.notify!, toRequester: v } })} />
        <Field label="Gửi cho vai trò" hint="Người có vai trò trong phạm vi của chứng từ"><Select value={d.notify.roleId} onChange={e => setData({ notify: { ...d.notify!, roleId: e.target.value } })}>
          <option value="">— Không —</option>{roleOptions}</Select></Field>
        <Field label="Gửi cho người cụ thể"><EntityPicker queryKey="wf-notify-user" search={pickUsers} value={d.notify.userId} valueLabel={d.notify.userName}
          onChange={(uid, label) => setData({ notify: { ...d.notify!, userId: uid, userName: label } })} /></Field>
        <Field label="Nội dung" hint="Trống = dùng tên nút. Tiêu đề chứng từ được thêm vào sau."><Textarea value={d.notify.message} maxLength={200} rows={2}
          onChange={e => setData({ notify: { ...d.notify!, message: e.target.value } }, 'msg')} /></Field>
        <div className="flex flex-col">
          <Checkbox label="Gửi email" checked={d.notify.email} onChange={v => setData({ notify: { ...d.notify!, email: v } })} />
          <Checkbox label="Gửi thông báo đẩy (trên thiết bị đã bật)" checked={d.notify.push} onChange={v => setData({ notify: { ...d.notify!, push: v } })} />
        </div>
        <p className="text-xs text-ink-muted">Luôn có thông báo trong ứng dụng; email gửi tới người nhận có địa chỉ email, thông báo đẩy tới thiết bị họ đã bật trong “Tài khoản của tôi”. Gửi khi chứng từ đi qua nút này rồi đi tiếp ngay (không chờ).</p>
      </>}
      {t === 'approved' && <p className="text-sm text-ink-muted">Khi tới nút này chứng từ được duyệt xong.</p>}
      {t === 'rejected' && <p className="text-sm text-ink-muted">Chứng từ đi tới nút này sẽ không được trình duyệt (hệ thống báo lý do cho người trình).</p>}
      {outputsUi.length > 0 && <div className="space-y-3 border-t border-line pt-3">{outputsUi}</div>}
    </>
  );
}
