import { Link } from 'react-router-dom';
import { useQuery } from '@tanstack/react-query';
import { X } from 'lucide-react';
import { Badge, ErrorState, Spinner } from '../../design-system';
import { processCenterApi } from '../../services/processCenterApi';
import { approvalMode, approverType } from '../../utils/labels';
import { fmtMoney, fmtNumber } from '../../utils/format';
import { stepListLink } from './layout';

function Section({ title, children }: { title: string; children: React.ReactNode }) {
  return <section className="border-t border-line px-4 py-3"><h3 className="mb-1.5 text-xs font-semibold uppercase tracking-wide text-ink-muted">{title}</h3>{children}</section>;
}
const List = ({ items, empty = '—' }: { items: string[]; empty?: string }) =>
  items.length === 0 ? <p className="text-sm text-ink-muted">{empty}</p> : <ul className="list-disc space-y-0.5 pl-5 text-sm">{items.map(i => <li key={i}>{i}</li>)}</ul>;

/** Level 3: what the step is for, who does it, documents in and out, control rules the server enforces, the tenant's approval workflow, live counts. */
export function StepPanel({ stepKey, projectId, onClose }: { stepKey: string; projectId: number | null; onClose: () => void }) {
  const q = useQuery({ queryKey: ['process-step', stepKey, projectId], queryFn: () => processCenterApi.step(stepKey, projectId), retry: false });
  const s = q.data;
  const list = s ? stepListLink(s, projectId) : null;
  return (
    <aside aria-label="Chi tiết bước quy trình" className="flex max-h-[calc(100vh-12rem)] w-full flex-col overflow-hidden rounded-card border border-line bg-surface shadow-card lg:w-96">
      <div className="flex items-start justify-between gap-2 px-4 py-3">
        <div className="min-w-0">
          <p className="text-xs text-ink-muted">{s?.moduleName ?? 'Bước quy trình'}</p>
          <h2 className="text-base font-semibold text-ink">{s?.name ?? '…'}</h2>
        </div>
        <button type="button" onClick={onClose} className="rounded p-1 text-ink-muted hover:bg-slate-100" aria-label="Đóng"><X className="h-4 w-4" /></button>
      </div>
      <div className="overflow-y-auto">
        {q.isLoading && <div className="flex justify-center py-8"><Spinner /></div>}
        {q.error && <ErrorState error={q.error} onRetry={() => q.refetch()} />}
        {s && (
          <>
            <div className="px-4 pb-3 text-sm">
              <p>{s.purpose}</p>
              {!s.supported && <Badge tone="neutral" className="mt-2">Chưa hỗ trợ – hệ thống chưa có chứng từ cho bước này</Badge>}
            </div>
            {s.supported && (
              <Section title={`Chứng từ theo trạng thái${s.projectFiltered ? '' : ' (toàn công ty)'}`}>
                <ul className="space-y-0.5 text-sm">
                  {s.counts.map(c => <li key={c.status} className="flex justify-between gap-2"><span>{c.label}{c.pending && <span className="ml-1 text-xs text-amber-700">(chờ xử lý)</span>}</span><span className="tabular-nums">{fmtNumber(c.count)}</span></li>)}
                  <li className="flex justify-between gap-2 border-t border-line pt-1 font-medium"><span>Tổng</span><span className="tabular-nums">{fmtNumber(s.total ?? 0)}</span></li>
                </ul>
                {list ? <Link to={list} className="mt-2 inline-block text-sm text-primary hover:underline">Mở danh sách chứng từ →</Link>
                  : s.listRoute?.includes('{projectId}') && <p className="mt-2 text-xs text-ink-muted">Chọn một dự án để mở danh sách.</p>}
              </Section>
            )}
            <Section title="Vai trò thực hiện"><List items={s.roles} /></Section>
            {s.tenantRoles.length > 0 && <Section title="Vai trò đang có quyền (cấu hình của doanh nghiệp)"><List items={s.tenantRoles} /></Section>}
            <Section title="Chứng từ đầu vào"><List items={s.inputs} /></Section>
            <Section title="Chứng từ đầu ra"><List items={s.outputs} /></Section>
            <Section title="Kiểm soát do hệ thống chặn">
              {s.rules.length === 0 ? <p className="text-sm text-ink-muted">—</p> : (
                <ul className="space-y-1 text-sm">{s.rules.map(r => <li key={r.code}><code className="mr-1 rounded bg-slate-100 px-1 text-xs">{r.code}</code>{r.text}</li>)}</ul>
              )}
            </Section>
            {s.docType && (
              <Section title={`Quy trình duyệt (${s.docType})`}>
                {s.workflows.length === 0 ? <p className="text-sm text-ink-muted">Chưa cấu hình quy trình duyệt đang hiệu lực cho loại chứng từ này.</p> : s.workflows.map(w => (
                  <div key={w.id} className="mb-2 rounded border border-line p-2 text-sm">
                    <p className="font-medium">{w.workflowName} <span className="text-xs text-ink-muted">({w.workflowCode} · v{w.versionNo}{w.scopeLabel ? ` · ${w.scopeLabel}` : ''})</span></p>
                    {(w.minAmount != null || w.maxAmount != null) && <p className="text-xs text-ink-muted">Giá trị {w.minAmount != null ? `từ ${fmtMoney(w.minAmount)}` : ''} {w.maxAmount != null ? `đến ${fmtMoney(w.maxAmount)}` : ''}</p>}
                    <ol className="mt-1 list-decimal space-y-0.5 pl-5 text-xs">
                      {w.steps.map(x => <li key={x.stepNo}>{x.stepName} – {x.approverRoleName ?? approverType[x.approverType] ?? x.approverType}; {approvalMode[x.approvalMode] ?? x.approvalMode}
                        {x.slaHours != null && `; hạn ${x.slaHours} giờ`}{x.conditionText && `; khi ${x.conditionText}`}</li>)}
                    </ol>
                  </div>
                ))}
              </Section>
            )}
          </>
        )}
      </div>
    </aside>
  );
}
