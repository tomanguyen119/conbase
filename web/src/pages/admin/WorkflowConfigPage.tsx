import { useMemo, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Edit3, Eye, GitBranch, PlayCircle, Plus, Power } from 'lucide-react';
import { Badge, Button, Card, CardHeader, Checkbox, EmptyState, ErrorState, PageLoader, toast } from '../../design-system';
import { PageHeader } from '../../components/PageHeader';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { workflowConfigApi } from '../../services/platformApi';
import type { DefinitionDto } from '../../types/platform';
import { SimulationDialog } from '../../modules/workflow/SimulationDialog';
import { fmtMoney } from '../../utils/format';
import { approverType, documentType } from '../../utils/labels';

export default function WorkflowConfigPage() {
  const qc = useQueryClient();
  const q = useQuery({ queryKey: ['wf-definitions'], queryFn: workflowConfigApi.definitions });
  const [showOld, setShowOld] = useState(false);
  const navigate = useNavigate();
  const [deactivating, setDeactivating] = useState<DefinitionDto>();
  const [simulate, setSimulate] = useState(false);
  const groups = useMemo(() => {
    const m = new Map<string, DefinitionDto[]>();
    for (const d of (q.data ?? []).filter(x => showOld || x.isActive)) m.set(d.documentType, [...(m.get(d.documentType) ?? []), d]);
    return [...m.entries()].sort((a, b) => (documentType[a[0]] ?? a[0]).localeCompare(documentType[b[0]] ?? b[0], 'vi'));
  }, [q.data, showOld]);
  const scope = (d: DefinitionDto) => (d.projectId ? `Dự án ${d.scopeLabel ?? `#${d.projectId}`}` : d.branchId ? `Chi nhánh ${d.scopeLabel ?? `#${d.branchId}`}` : 'Toàn công ty');
  const shape = (d: DefinitionDto) => {
    if (!d.graph) return null;
    const count = (t: string) => d.graph!.nodes.filter(n => n.type === t).length;
    const c = count('condition'), n = count('notify');
    return `Sơ đồ · ${d.steps.length} bước duyệt${c ? ` · ${c} điều kiện` : ''}${n ? ` · ${n} thông báo` : ''}`;
  };
  const range = (d: DefinitionDto) => (d.minAmount == null && d.maxAmount == null ? 'Mọi giá trị' : `${d.minAmount != null ? `từ ${fmtMoney(d.minAmount)}` : ''}${d.maxAmount != null ? ` đến ${fmtMoney(d.maxAmount)}` : ''}`.trim());
  return (
    <>
      <PageHeader title="Quy trình duyệt" subtitle="Thiết kế sơ đồ duyệt theo loại chứng từ, phạm vi và giá trị (bước duyệt, điều kiện rẽ nhánh, thông báo) – không cần sửa mã nguồn hay cơ sở dữ liệu."
        actions={<>
          <Button variant="secondary" icon={<PlayCircle className="h-4 w-4" />} onClick={() => setSimulate(true)}>Mô phỏng</Button>
          <Button icon={<Plus className="h-4 w-4" />} onClick={() => navigate('/admin/workflows/new')}>Thêm quy trình</Button>
        </>} />
      <div className="mb-3"><Checkbox label="Hiện cả phiên bản cũ / đã tắt" checked={showOld} onChange={setShowOld} /></div>
      {q.isLoading ? <PageLoader /> : q.error ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : groups.length === 0
        ? <Card><EmptyState icon={<GitBranch className="h-6 w-6" />} title="Chưa có quy trình" /></Card> : (
          <div className="space-y-4">
            {groups.map(([type, defs]) => (
              <Card key={type}>
                <CardHeader title={documentType[type] ?? type} subtitle={`${defs.filter(d => d.isActive).length} quy trình đang dùng`} />
                <ul className="divide-y divide-line">
                  {defs.map(d => (
                    <li key={d.id} className="px-4 py-3 sm:px-5">
                      <div className="flex flex-wrap items-center gap-2">
                        <p className="min-w-0 flex-1 font-medium text-ink">{d.workflowName} <span className="text-sm font-normal text-ink-muted">({d.workflowCode} · v{d.versionNo})</span></p>
                        {d.isActive ? <Badge tone="success">Đang dùng</Badge> : <Badge>Đã tắt</Badge>}
                        {d.isActive ? <>
                          <Button size="sm" variant="secondary" icon={<Edit3 className="h-4 w-4" />} aria-label={`Sửa sơ đồ ${d.workflowName}`} onClick={() => navigate(`/admin/workflows/${d.id}`)}>Sửa sơ đồ</Button>
                          <Button size="sm" variant="ghost" icon={<Power className="h-4 w-4" />} onClick={() => setDeactivating(d)}>Tắt</Button>
                        </> : <Button size="sm" variant="ghost" icon={<Eye className="h-4 w-4" />} aria-label={`Xem sơ đồ ${d.workflowName} v${d.versionNo}`} onClick={() => navigate(`/admin/workflows/${d.id}`)}>Xem sơ đồ</Button>}
                      </div>
                      <p className="mt-1 text-sm text-ink-muted">{scope(d)} · {range(d)} · ưu tiên {d.priority}{shape(d) && <> · <span className="text-ink">{shape(d)}</span></>}</p>
                      <ol className="mt-2 flex flex-wrap gap-2 text-sm" aria-label="Các bước">
                        {d.steps.map(s => (
                          <li key={s.id} className="rounded-md bg-slate-50 px-2 py-1 text-ink">
                            {s.stepNo}. {s.stepName} – {s.approverType === 'ROLE' ? s.approverRoleName : s.approverType === 'USER' ? s.approverUserName
                              : s.approverType === 'LINE_MANAGER' ? `Quản lý cấp ${s.managerLevel ?? 1}` : approverType[s.approverType]}
                            {s.approvalMode === 'QUORUM' && <span className="text-ink-muted"> (đủ {s.quorumCount} người)</span>}
                            {s.approvalMode === 'ALL' && <span className="text-ink-muted"> (tất cả)</span>}
                            {s.minAmount != null && <span className="text-ink-muted"> (≥ {fmtMoney(s.minAmount)})</span>}
                            {s.slaHours != null && <span className="text-ink-muted"> · {s.slaHours}h</span>}
                            {s.skipIfApproved && <span className="text-ink-muted"> · bỏ qua nếu đã duyệt</span>}
                            {s.conditionText && <span className="text-ink-muted"> · khi {s.conditionText}</span>}
                            {s.allowReturn === false && <span className="text-ink-muted"> · không trả lại</span>}
                          </li>
                        ))}
                      </ol>
                    </li>
                  ))}
                </ul>
              </Card>
            ))}
          </div>
        )}
      {simulate && <SimulationDialog open onClose={() => setSimulate(false)} />}
      <ConfirmDialog open={!!deactivating} onClose={() => setDeactivating(undefined)} title="Tắt quy trình" confirmLabel="Tắt quy trình" tone="danger"
        message={`Tắt “${deactivating?.workflowName ?? ''}”? Chứng từ mới sẽ dùng quy trình khác còn phù hợp – nếu không còn quy trình nào, loại chứng từ này không trình duyệt được. Chứng từ đang duyệt không bị ảnh hưởng.`}
        onConfirm={async () => { await workflowConfigApi.deactivate(deactivating!.id); toast.success('Đã tắt quy trình.'); void qc.invalidateQueries({ queryKey: ['wf-definitions'] }); }} />
    </>
  );
}
