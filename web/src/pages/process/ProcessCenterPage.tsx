import { useMemo, useState } from 'react';
import { Link, useNavigate, useParams, useSearchParams } from 'react-router-dom';
import { useQuery } from '@tanstack/react-query';
import { Background, Controls, ReactFlow, ReactFlowProvider } from '@xyflow/react';
import '@xyflow/react/dist/style.css';
import { ArrowLeft, ArrowRight, ExternalLink } from 'lucide-react';
import { Badge, Card, EmptyState, ErrorState, PageLoader } from '../../design-system';
import { PageHeader } from '../../components/PageHeader';
import { ProjectPicker } from '../../components/EntityPicker';
import { processCenterApi } from '../../services/processCenterApi';
import { useCrumb } from '../../stores/breadcrumbStore';
import { fmtNumber } from '../../utils/format';
import { processCenterUrl, stepEdges, stepNodes } from '../../modules/processCenter/layout';
import { stepNodeTypes } from '../../modules/processCenter/nodes';
import { StepPanel } from '../../modules/processCenter/StepPanel';
import type { ProcessModuleCard } from '../../types/processCenter';

/** Business Process Center: level 1 (value chain) → level 2 (module process, read-only diagram with live counts) → level 3 (step panel). */
export default function ProcessCenterPage() {
  const { module } = useParams();
  const [sp, setSp] = useSearchParams();
  const projectId = Number(sp.get('projectId')) || null;
  const [projectLabel, setProjectLabel] = useState<string | null>(null);
  const setProject = (id: number | null, label: string | null) => {
    setProjectLabel(label);
    setSp(s => { if (id) s.set('projectId', String(id)); else s.delete('projectId'); return s; }, { replace: true });
  };
  const filter = (
    <div className="w-72"><ProjectPicker value={projectId} valueLabel={projectLabel ?? (projectId ? `#${projectId}` : null)} onChange={setProject} placeholder="Tất cả dự án" /></div>
  );
  return module ? <ModuleView moduleKey={module} projectId={projectId} filter={filter} /> : <ValueChain projectId={projectId} filter={filter} />;
}

function ValueChain({ projectId, filter }: { projectId: number | null; filter: React.ReactNode }) {
  const q = useQuery({ queryKey: ['process-map', projectId], queryFn: () => processCenterApi.map(projectId), retry: false });
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const chain = q.data.modules.filter(m => !m.linkOnly);
  const links = q.data.modules.filter(m => m.linkOnly);
  return (
    <>
      <PageHeader title="Trung tâm quy trình nghiệp vụ" subtitle="Chuỗi giá trị của doanh nghiệp; số chứng từ đang chờ xử lý lấy trực tiếp từ dữ liệu, trong phạm vi quyền của bạn." actions={filter} />
      {chain.length === 0 && links.length === 0
        ? <Card><EmptyState title="Bạn chưa được cấp quyền xem quy trình nào" description="Liên hệ quản trị viên để được cấp quyền." /></Card>
        : (
          <ol className="flex flex-wrap items-stretch gap-2" aria-label="Chuỗi giá trị">
            {chain.map((m, i) => (
              <li key={m.key} className="flex items-center gap-2">
                <ModuleCardView m={m} projectId={projectId} />
                {i < chain.length - 1 && <ArrowRight className="h-4 w-4 shrink-0 text-ink-muted" aria-hidden />}
              </li>
            ))}
          </ol>
        )}
      {links.length > 0 && (
        <div className="mt-6">
          <h2 className="mb-2 text-sm font-semibold text-ink-muted">Phân hệ liên quan</h2>
          <div className="flex flex-wrap gap-2">
            {links.map(m => <Link key={m.key} to={m.linkRoute!} className="inline-flex items-center gap-1.5 rounded-card border border-line bg-surface px-3 py-2 text-sm hover:border-primary">
              {m.name} <ExternalLink className="h-3.5 w-3.5" aria-hidden /></Link>)}
          </div>
        </div>
      )}
    </>
  );
}

function ModuleCardView({ m, projectId }: { m: ProcessModuleCard; projectId: number | null }) {
  return (
    <Link to={processCenterUrl(m.key, projectId)} className="block w-48 rounded-card border border-line bg-surface p-3 shadow-card hover:border-primary focus:outline-none focus-visible:ring-2 focus-visible:ring-primary"
      data-testid={`module-${m.key}`}>
      <p className="font-semibold text-ink">{m.name}</p>
      <p className="mt-1 line-clamp-3 text-xs text-ink-muted">{m.description}</p>
      <p className="mt-2 flex flex-wrap items-center gap-1.5 text-xs">
        {(m.pendingCount ?? 0) > 0 ? <Badge tone="warning">{fmtNumber(m.pendingCount)} chờ xử lý</Badge> : <Badge tone="success">Không có chứng từ chờ</Badge>}
        {m.unsupportedSteps > 0 && <span className="text-ink-muted">{m.unsupportedSteps}/{m.steps} bước chưa hỗ trợ</span>}
      </p>
    </Link>
  );
}

function ModuleView({ moduleKey, projectId, filter }: { moduleKey: string; projectId: number | null; filter: React.ReactNode }) {
  const [sp, setSp] = useSearchParams();
  const navigate = useNavigate();
  const selected = sp.get('step');
  const q = useQuery({ queryKey: ['process-module', moduleKey, projectId], queryFn: () => processCenterApi.module(moduleKey, projectId), retry: false });
  useCrumb(`/process-center/${moduleKey}`, q.data?.name);
  const nodes = useMemo(() => (q.data ? stepNodes(q.data, selected) : []), [q.data, selected]);
  const edges = useMemo(() => (q.data ? stepEdges(q.data) : []), [q.data]);
  const select = (key: string | null) => setSp(s => { if (key) s.set('step', key); else s.delete('step'); return s; }, { replace: true });
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const v = q.data;
  return (
    <>
      <PageHeader title={`Quy trình: ${v.name}`} subtitle={v.description}
        actions={<>{filter}<button type="button" onClick={() => navigate(processCenterUrl(null, projectId))}
          className="inline-flex h-10 items-center gap-1.5 rounded-md px-3 text-sm ring-1 ring-inset ring-line hover:bg-slate-50"><ArrowLeft className="h-4 w-4" aria-hidden /> Chuỗi giá trị</button></>} />
      <div className="flex flex-col gap-4 lg:flex-row">
        <Card className="h-[32rem] min-w-0 flex-1 overflow-hidden" aria-label="Sơ đồ quy trình">
          <ReactFlowProvider>
            <ReactFlow nodes={nodes} edges={edges} nodeTypes={stepNodeTypes} fitView fitViewOptions={{ padding: 0.15 }} minZoom={0.3} maxZoom={1.5}
              nodesDraggable={false} nodesConnectable={false} elementsSelectable edgesFocusable={false} proOptions={{ hideAttribution: true }}
              onNodeClick={(_, n) => select(n.id)}>
              <Background gap={20} />
              <Controls showInteractive={false} />
            </ReactFlow>
          </ReactFlowProvider>
        </Card>
        {selected && <StepPanel stepKey={selected} projectId={projectId} onClose={() => select(null)} />}
      </div>
      <p className="mt-2 text-xs text-ink-muted">Bấm vào một bước để xem mục đích, vai trò, chứng từ vào/ra, kiểm soát và quy trình duyệt. Bước nét đứt: hệ thống chưa hỗ trợ.</p>
      {/* the same steps as a list, for keyboard and screen-reader users */}
      <ul className="sr-only">{v.steps.map(s => <li key={s.key}><button type="button" onClick={() => select(s.key)}>{s.name}{s.supported ? `: ${s.total ?? 0} chứng từ` : ' (chưa hỗ trợ)'}</button></li>)}</ul>
    </>
  );
}
