import { useMemo } from 'react';
import { Link, useNavigate, useParams } from 'react-router-dom';
import { useQuery } from '@tanstack/react-query';
import { Background, Controls, ReactFlow, ReactFlowProvider } from '@xyflow/react';
import '@xyflow/react/dist/style.css';
import { Alert, Card, ErrorState, PageLoader } from '../../design-system';
import { PageHeader } from '../../components/PageHeader';
import { processCenterApi } from '../../services/processCenterApi';
import { traceEdges, traceNodes } from '../../modules/processCenter/layout';
import { traceNodeTypes } from '../../modules/processCenter/nodes';
import { fmtMoney } from '../../utils/format';

/** Level 4: the real chain of documents around one document (before it on the left, after it on the right). */
export default function DocumentTracePage() {
  const { docType = '', id } = useParams();
  const navigate = useNavigate();
  const q = useQuery({ queryKey: ['process-trace', docType, id], queryFn: () => processCenterApi.trace(docType, Number(id)), retry: false });
  const nodes = useMemo(() => (q.data ? traceNodes(q.data) : []), [q.data]);
  const edges = useMemo(() => (q.data ? traceEdges(q.data) : []), [q.data]);
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const t = q.data;
  const start = t.nodes.find(n => n.isStart);
  return (
    <>
      <PageHeader title={`Chuỗi chứng từ: ${start?.title ?? ''}`}
        subtitle={`Chứng từ trước (bên trái) và sau (bên phải) theo liên kết thực tế, tối đa ${t.maxDepth} bước mỗi phía. Bấm một chứng từ để mở.`}
        actions={<button type="button" onClick={() => navigate(-1)} className="inline-flex h-10 items-center rounded-md px-3 text-sm ring-1 ring-inset ring-line hover:bg-slate-50">Quay lại</button>} />
      {t.truncated && <Alert tone="warning" className="mb-3">Chuỗi dài hơn giới hạn hiển thị ({t.maxDepth} bước mỗi phía, {t.maxNodes} chứng từ): một phần chưa được vẽ.</Alert>}
      <Card className="h-[32rem] overflow-hidden" aria-label="Sơ đồ chuỗi chứng từ">
        <ReactFlowProvider>
          <ReactFlow nodes={nodes} edges={edges} nodeTypes={traceNodeTypes} fitView fitViewOptions={{ padding: 0.15 }} minZoom={0.2} maxZoom={1.5}
            nodesDraggable={false} nodesConnectable={false} edgesFocusable={false} proOptions={{ hideAttribution: true }}
            onNodeClick={(_, n) => { const r = t.nodes.find(x => x.key === n.id)?.route; if (r) navigate(r); }}>
            <Background gap={20} />
            <Controls showInteractive={false} />
          </ReactFlow>
        </ReactFlowProvider>
      </Card>
      <Card className="mt-4 overflow-x-auto">
        <table className="min-w-full text-sm">
          <caption className="sr-only">Danh sách chứng từ trong chuỗi</caption>
          <thead className="bg-slate-50 text-left text-xs text-ink-muted"><tr><th className="px-4 py-2">Vị trí</th><th className="px-4 py-2">Chứng từ</th><th className="px-4 py-2">Trạng thái</th><th className="px-4 py-2 text-right">Giá trị</th></tr></thead>
          <tbody>
            {t.nodes.map(n => (
              <tr key={n.key} className="border-t border-line">
                <td className="px-4 py-2 text-xs text-ink-muted">{n.depth === 0 ? 'Chứng từ đang xem' : n.depth < 0 ? `Trước ${-n.depth} bước` : `Sau ${n.depth} bước`}</td>
                <td className="px-4 py-2">{n.visible && n.route ? <Link to={n.route} className="text-primary hover:underline">{n.title}</Link> : <span className="text-ink-muted">{n.title}</span>}</td>
                <td className="px-4 py-2">{n.status ?? '—'}</td>
                <td className="px-4 py-2 text-right tabular-nums">{n.amount != null ? fmtMoney(n.amount, n.currencyCode ?? 'VND') : '—'}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </Card>
    </>
  );
}
