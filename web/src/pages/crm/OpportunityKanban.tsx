import { useState } from 'react';
import { Link } from 'react-router-dom';
import { useQueries, useQuery, useQueryClient } from '@tanstack/react-query';
import { Alert, Badge, Modal, Button, Field, Select, Skeleton, Textarea, toast } from '../../design-system';
import { ProjectPicker } from '../../components/EntityPicker';
import { crmApi } from '../../services/commercialApi';
import { HttpError } from '../../services/http';
import type { OpportunityListItem } from '../../types/commercial';
import { fmtCompactMoney, fmtDate, fmtPercent } from '../../utils/format';
import { openStages, opportunityStage } from '../../utils/labels';

/** Columns of the board: the open stages, then the two outcomes (cancelled opportunities stay in the list view). */
export const kanbanStages = [...openStages, 'WON', 'LOST'];
/** Cards loaded per column (largest expected revenue first); the column header shows the full count. */
export const KANBAN_LIMIT = 50;
const closingStages = ['WON', 'LOST', 'CANCELLED'];

/** Where a card may move: any other stage, unless the opportunity is already won / lost / cancelled (final – same rule as the server). */
export const stageTargets = (stage: string) => (closingStages.includes(stage) ? [] : Object.keys(opportunityStage).filter(s => s !== stage));

function MoveDialog({ move, onClose, onDone }: { move: { o: OpportunityListItem; stage: string } | null; onClose: () => void; onDone: () => void }) {
  const [reason, setReason] = useState('');
  const [project, setProject] = useState<{ id: number | null; label: string | null }>({ id: null, label: null });
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  const stage = move?.stage;
  const needReason = stage === 'LOST' || stage === 'CANCELLED';
  const close = () => { setReason(''); setProject({ id: null, label: null }); setErr(undefined); onClose(); };
  const save = async () => {
    if (!move) return;
    if (needReason && !reason.trim()) { setErr('Vui lòng nhập lý do.'); return; }
    setBusy(true); setErr(undefined);
    try {
      await crmApi.stage(move.o.id, move.stage, reason.trim() || null, project.id);
      toast.success(`Đã chuyển ${move.o.opportunityCode} sang "${opportunityStage[move.stage]?.label}".`);
      onDone(); close();
    } catch (e) { setErr(e instanceof HttpError ? e.message : String(e)); } finally { setBusy(false); }
  };
  return (
    <Modal open={!!move} onClose={close} size="sm" title={`Chuyển ${move?.o.opportunityCode ?? ''} sang "${stage ? opportunityStage[stage]?.label : ''}"`}
      description="Giai đoạn kết thúc là cuối cùng – không thể mở lại cơ hội."
      footer={<><Button variant="secondary" onClick={close}>Hủy</Button>
        <Button loading={busy} variant={needReason ? 'danger' : 'primary'} onClick={save}>Xác nhận</Button></>}>
      {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
      {needReason && <Field label="Lý do" required><Textarea value={reason} onChange={e => setReason(e.target.value)} /></Field>}
      {stage === 'WON' && <Field label="Dự án đã tạo (nếu có)"><ProjectPicker value={project.id} valueLabel={project.label} onChange={(id, l) => setProject({ id, label: l })} /></Field>}
    </Modal>
  );
}

function Card({ o, canManage, busy, onMove, onDragStart }: {
  o: OpportunityListItem; canManage: boolean; busy: boolean; onMove: (stage: string) => void; onDragStart: () => void;
}) {
  const targets = canManage ? stageTargets(o.stage) : [];
  return (
    <li draggable={targets.length > 0 && !busy} onDragStart={e => { e.dataTransfer.setData('text/plain', String(o.id)); e.dataTransfer.effectAllowed = 'move'; onDragStart(); }}
      className={`rounded-lg border border-line bg-surface p-3 shadow-sm ${targets.length > 0 ? 'cursor-grab active:cursor-grabbing' : ''} ${busy ? 'opacity-50' : ''}`}>
      <Link to={`/crm/${o.id}`} draggable={false} className="block rounded focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary">
        <p className="text-xs text-ink-muted">{o.opportunityCode}</p>
        <p className="line-clamp-2 text-sm font-medium">{o.opportunityName}</p>
        <p className="truncate text-xs text-ink-muted">{o.customerName}</p>
      </Link>
      <div className="mt-2 flex items-center justify-between gap-2 text-xs">
        <span className="font-medium tabular-nums">{fmtCompactMoney(o.estimatedValue)}</span>
        <span className="tabular-nums text-ink-muted">{fmtPercent(o.winProbability)}</span>
      </div>
      <div className="mt-1 flex items-center justify-between gap-2 text-xs text-ink-muted">
        <span className="truncate">{o.ownerName}</span>
        {o.expectedAwardDate && <span className="shrink-0">{fmtDate(o.expectedAwardDate)}</span>}
      </div>
      {o.openActivities > 0 && <p className="mt-1 text-xs text-ink-muted">{o.openActivities} việc mở</p>}
      {/* Single-pointer / keyboard alternative to dragging (WCAG 2.2 – 2.5.7). */}
      {targets.length > 0 && (
        <Select aria-label={`Chuyển giai đoạn ${o.opportunityCode}`} value="" disabled={busy} className="mt-2 h-8 text-xs"
          onChange={e => e.target.value && onMove(e.target.value)}>
          <option value="">Chuyển giai đoạn…</option>
          {targets.map(s => <option key={s} value={s}>{opportunityStage[s]?.label ?? s}</option>)}
        </Select>
      )}
    </li>
  );
}

/** Kanban board of opportunities by stage. Moving a card calls the same stage-change API as the detail page (checked again on the server). */
export function OpportunityKanban({ search, canManage }: { search: string; canManage: boolean }) {
  const qc = useQueryClient();
  const cols = useQueries({
    queries: kanbanStages.map(stage => ({
      queryKey: ['opportunities', 'kanban', stage, search],
      queryFn: () => crmApi.list({ stage, search: search || undefined, page: 1, pageSize: KANBAN_LIMIT, sort: 'expectedRevenue', desc: true }),
    })),
  });
  // Column totals come from the pipeline summary (every opportunity of the stage, not only the cards loaded); with a search, from the cards shown.
  const pipeline = useQuery({ queryKey: ['pipeline'], queryFn: crmApi.pipeline });
  const [dragging, setDragging] = useState<OpportunityListItem | null>(null);
  const [over, setOver] = useState<string | null>(null);
  const [moving, setMoving] = useState<number | null>(null);
  const [dialog, setDialog] = useState<{ o: OpportunityListItem; stage: string } | null>(null);
  const refresh = () => { qc.invalidateQueries({ queryKey: ['opportunities'] }); qc.invalidateQueries({ queryKey: ['pipeline'] }); };

  const move = async (o: OpportunityListItem, stage: string) => {
    if (stage === o.stage || !stageTargets(o.stage).includes(stage)) return;
    if (closingStages.includes(stage)) { setDialog({ o, stage }); return; }
    setMoving(o.id);
    try {
      await crmApi.stage(o.id, stage, null, null);
      toast.success(`Đã chuyển ${o.opportunityCode} sang "${opportunityStage[stage]?.label}".`);
      refresh();
    } catch (e) { toast.error(e instanceof HttpError ? e.message : String(e)); } finally { setMoving(null); }
  };

  return (
    <>
      <div className="overflow-x-auto pb-2" role="region" aria-label="Bảng Kanban cơ hội theo giai đoạn" tabIndex={0}>
        <div className="flex min-w-max gap-3">
          {kanbanStages.map((stage, i) => {
            const q = cols[i];
            const items = q.data?.items ?? [];
            const total = q.data?.total ?? 0;
            const value = !search && pipeline.data ? pipeline.data.find(p => p.stage === stage)?.estimatedValue ?? 0
              : total <= items.length ? items.reduce((a, o) => a + o.estimatedValue, 0) : null;
            const droppable = !!dragging && stageTargets(dragging.stage).includes(stage);
            return (
              <section key={stage} aria-label={opportunityStage[stage]?.label}
                onDragOver={e => { if (droppable) { e.preventDefault(); e.dataTransfer.dropEffect = 'move'; setOver(stage); } }}
                onDragLeave={() => setOver(o => (o === stage ? null : o))}
                onDrop={e => { e.preventDefault(); setOver(null); const o = dragging; setDragging(null); if (o && droppable) void move(o, stage); }}
                className={`flex w-72 shrink-0 flex-col rounded-xl border bg-slate-50 ${over === stage ? 'border-primary ring-2 ring-primary/30' : 'border-line'}`}>
                <header className="flex items-center justify-between gap-2 border-b border-line px-3 py-2">
                  <Badge tone={opportunityStage[stage]?.tone} dot>{opportunityStage[stage]?.label}</Badge>
                  <span className="text-xs tabular-nums text-ink-muted">{total}{total > 0 && value != null ? ` · ${fmtCompactMoney(value)}` : ''}</span>
                </header>
                {q.isLoading ? <div className="space-y-2 p-2">{[0, 1].map(k => <Skeleton key={k} className="h-24" />)}</div>
                  : q.error ? <p className="p-3 text-sm text-danger">Không tải được.</p>
                  : items.length === 0 ? <p className="p-3 text-sm text-ink-muted">Chưa có cơ hội.</p>
                  : (
                    <ul className="max-h-[70vh] space-y-2 overflow-y-auto p-2" onDragEnd={() => { setDragging(null); setOver(null); }}>
                      {items.map(o => <Card key={o.id} o={o} canManage={canManage} busy={moving === o.id} onMove={s => void move(o, s)} onDragStart={() => setDragging(o)} />)}
                    </ul>
                  )}
                {total > items.length && <p className="border-t border-line px-3 py-2 text-xs text-ink-muted">Hiển thị {items.length}/{total} cơ hội có doanh thu kỳ vọng lớn nhất – xem đủ ở dạng danh sách.</p>}
              </section>
            );
          })}
        </div>
      </div>
      <MoveDialog move={dialog} onClose={() => setDialog(null)} onDone={refresh} />
    </>
  );
}
