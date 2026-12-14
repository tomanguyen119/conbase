import { useState } from 'react';
import { Link } from 'react-router-dom';
import { ExternalLink } from 'lucide-react';
import { Alert, Badge, Button, Field, Modal, Textarea, toast } from '../../design-system';
import { unifiedApi } from '../../services/unifiedApi';
import type { DataKind, RecommendationDto, RiskBand, RiskFactor, RiskLevel } from '../../types/unified';
import { fmtDate, fmtDateTime } from '../../utils/format';
import { bandInfo, decisionLabel, decisionProblem, domainLabel, kindInfo, levelInfo, nextStatuses, recStatusInfo, safeRoute, severityInfo } from './labels';

export function KindBadge({ kind }: { kind: DataKind }) {
  const k = kindInfo[kind] ?? { label: kind, tone: 'neutral' as const, hint: '' };
  return <span title={k.hint}><Badge tone={k.tone}>{k.label}</Badge></span>;
}

export function LevelBadge({ level }: { level: RiskLevel }) {
  const l = levelInfo[level] ?? { label: level, tone: 'neutral' as const };
  return <Badge tone={l.tone} dot>{l.label}</Badge>;
}

export function BandBadge({ band }: { band: RiskBand }) {
  const b = bandInfo[band] ?? { label: band, tone: 'neutral' as const };
  return <Badge tone={b.tone}>{b.label}</Badge>;
}

/** One line of provenance: what the number is, when it was read and which module it comes from. */
export function Provenance({ kind, asOf, source, route }: { kind: DataKind; asOf: string | null; source: string; route?: string | null }) {
  const to = safeRoute(route);
  return (
    <p className="mt-1 flex flex-wrap items-center gap-x-2 gap-y-1 text-xs text-ink-muted">
      <KindBadge kind={kind} />
      {asOf && <span>lúc {fmtDateTime(asOf)}</span>}
      <span>· Nguồn: {to ? <Link to={to} className="text-primary hover:underline">{source}</Link> : source}</span>
    </p>
  );
}

/** Risk factors grouped by domain. Missing data is shown as missing – never as "no risk". */
export function FactorList({ factors }: { factors: RiskFactor[] }) {
  const domains = [...new Set(factors.map(f => f.domain))];
  if (!factors.length) return <p className="px-4 py-3 text-sm text-ink-muted sm:px-5">Chưa có yếu tố nào được đánh giá.</p>;
  return (
    <div className="divide-y divide-line">
      {domains.map(d => (
        <section key={d} aria-label={domainLabel[d] ?? d} className="px-4 py-3 sm:px-5">
          <h3 className="mb-2 text-sm font-semibold text-ink">{domainLabel[d] ?? d}</h3>
          <ul className="space-y-3">
            {factors.filter(f => f.domain === d).map(f => (
              <li key={f.code} data-testid={`factor-${f.code}`}>
                <div className="flex flex-wrap items-center gap-2">
                  <span className="text-sm font-medium text-ink">{f.title}</span>
                  <BandBadge band={f.level} />
                  {f.value && <span className="text-sm tabular-nums text-ink-muted">{f.value}</span>}
                </div>
                <p className="mt-0.5 text-sm text-ink">{f.explanation}</p>
                {f.threshold && <p className="text-xs text-ink-muted">Ngưỡng: {f.threshold}</p>}
                <Provenance kind={f.dataKind} asOf={f.asOf} source={f.source.label} route={f.source.route} />
              </li>
            ))}
          </ul>
        </section>
      ))}
    </div>
  );
}

export function HiddenDomainsNote({ hidden }: { hidden: string[] }) {
  if (!hidden.length) return null;
  return <Alert tone="info">Không gồm các mảng bạn không có quyền xem: {hidden.map(h => domainLabel[h] ?? h).join(', ')}. Mức rủi ro được tính chỉ từ các mảng bạn được xem.</Alert>;
}

function DecisionDialog({ rec, to, onClose, onDone }: { rec: RecommendationDto; to: 'OPEN' | 'ACKNOWLEDGED' | 'DISMISSED'; onClose: () => void; onDone: (r: RecommendationDto) => void }) {
  const [note, setNote] = useState('');
  const [busy, setBusy] = useState(false);
  const [tried, setTried] = useState(false);
  const problem = decisionProblem(to, note);
  const save = async () => {
    setTried(true);
    if (problem) return;
    setBusy(true);
    try {
      const r = await unifiedApi.decide(rec.id, { status: to, note: note.trim() || null, rowVersion: rec.rowVersion });
      toast.success(`Đã cập nhật: ${recStatusInfo[r.status]?.label ?? r.status}.`);
      onDone(r);
    } catch (err) { toast.error(err); } finally { setBusy(false); }
  };
  return (
    <Modal open onClose={onClose} title={`${decisionLabel[to]} khuyến nghị`} description={rec.title}
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>{decisionLabel[to]}</Button></>}>
      <Field label={to === 'DISMISSED' ? 'Lý do bỏ qua' : 'Ghi chú'} required={to === 'DISMISSED'} error={tried ? problem ?? undefined : undefined}>
        <Textarea value={note} onChange={e => setNote(e.target.value)} maxLength={1000} rows={3} />
      </Field>
      <p className="mt-2 text-xs text-ink-muted">Khuyến nghị chỉ gợi ý hành động. Việc lập, duyệt hay gửi chứng từ vẫn thực hiện ở màn hình nghiệp vụ, theo quyền và quy trình phê duyệt.</p>
    </Modal>
  );
}

/** Cross-module recommendations with their evidence; people acknowledge or dismiss them – the system never acts on them by itself. */
export function RecommendationList({ items, canDecide, showProject, onChanged }: { items: RecommendationDto[]; canDecide: boolean; showProject?: boolean; onChanged?: () => void }) {
  const [decide, setDecide] = useState<{ rec: RecommendationDto; to: 'OPEN' | 'ACKNOWLEDGED' | 'DISMISSED' } | null>(null);
  if (!items.length) return <p className="px-4 py-3 text-sm text-ink-muted sm:px-5">Không có khuyến nghị nào.</p>;
  return (
    <>
      <ul className="divide-y divide-line">
        {items.map(r => {
          const action = safeRoute(r.actionRoute);
          return (
            <li key={r.id} className="px-4 py-3 sm:px-5" data-testid={`rec-${r.ruleCode}`}>
              <div className="flex flex-wrap items-center gap-2">
                <Badge tone={severityInfo[r.severity]?.tone ?? 'neutral'}>{severityInfo[r.severity]?.label ?? r.severity}</Badge>
                <Badge tone={recStatusInfo[r.status]?.tone ?? 'neutral'}>{recStatusInfo[r.status]?.label ?? r.status}</Badge>
                <span className="font-medium text-ink">{r.title}</span>
              </div>
              {showProject && <p className="mt-0.5 text-sm"><Link to={`/projects/${r.projectId}?tab=intel`} className="text-primary hover:underline">{r.projectCode}</Link> <span className="text-ink-muted">· {r.projectName}</span></p>}
              <p className="mt-1 text-sm text-ink">{r.explanation}</p>
              <p className="mt-1 text-sm"><span className="font-medium">Đề xuất: </span>{r.actionText}</p>
              <details className="mt-1">
                <summary className="cursor-pointer text-xs text-primary">Căn cứ ({r.evidence.length}) · {r.domains.map(d => domainLabel[d] ?? d).join(', ')}</summary>
                <ul className="mt-1 space-y-1">
                  {r.evidence.map(e => (
                    <li key={e.factorCode} className="text-xs">
                      <span className="font-medium">{e.title}</span>: <BandBadge band={e.level} /> {e.value}
                      <Provenance kind={e.dataKind} asOf={e.asOf} source={e.sourceLabel} route={e.route} />
                    </li>))}
                </ul>
              </details>
              <p className="mt-1 text-xs text-ink-muted">
                Phát hiện {fmtDate(r.firstDetectedAt)} · cập nhật {fmtDateTime(r.lastDetectedAt)}
                {r.decidedByName && ` · ${recStatusInfo[r.status]?.label ?? r.status} bởi ${r.decidedByName}`}{r.decisionNote && `: “${r.decisionNote}”`}
              </p>
              <div className="mt-2 flex flex-wrap gap-2">
                {action && <Link to={action} className="inline-flex items-center gap-1 text-sm font-medium text-primary hover:underline">Mở màn hình liên quan <ExternalLink className="h-3.5 w-3.5" aria-hidden /></Link>}
                {canDecide && nextStatuses(r.status).map(to => (
                  <Button key={to} size="sm" variant="secondary" onClick={() => setDecide({ rec: r, to })}>{decisionLabel[to]}</Button>))}
              </div>
            </li>);
        })}
      </ul>
      {decide && <DecisionDialog rec={decide.rec} to={decide.to} onClose={() => setDecide(null)} onDone={() => { setDecide(null); onChanged?.(); }} />}
    </>
  );
}
