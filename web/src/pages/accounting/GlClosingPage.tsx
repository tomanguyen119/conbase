import { useState } from 'react';
import { Link } from 'react-router-dom';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { CheckCircle2, Eye, Undo2 } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, Checkbox, ErrorState, Field, Input, PageLoader, Select, Textarea, toast } from '../../design-system';
import { DataTable, type Column } from '../../components/DataTable';
import { PageHeader } from '../../components/PageHeader';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { LabelBadge } from '../../components/StatusBadge';
import { useCan } from '../../hooks/usePermission';
import { glClosingStatus, glClosingStep, isFiscalYearEnd, vnToday } from '../../modules/accounting/labels';
import { glApi } from '../../services/accountingApi';
import { HttpError } from '../../services/http';
import type { GlClosingDto, GlClosingInput, GlClosingPreview } from '../../types/accounting';
import { P } from '../../types/permissions';
import { fmtDate, fmtDateTime, fmtMoney, fmtNumber, parseNumber } from '../../utils/format';

const errText = (e: unknown) => (e instanceof HttpError ? e.message : String(e));
const paged = <T,>(items: T[]) => ({ items, page: 1, pageSize: Math.max(items.length, 1), total: items.length });
/** The last day of the previous month: the usual closing date. */
const lastMonthEnd = () => { const t = vnToday(); return new Date(Date.UTC(Number(t.slice(0, 4)), Number(t.slice(5, 7)) - 1, 0)).toISOString().slice(0, 10); };

interface Form { from: string; to: string; cogsBasis: 'WIP' | 'RATIO'; vatOffset: boolean; revalue: boolean; citMode: 'suggest' | 'manual'; cit: string; carryForward: boolean; note: string }

function History({ items, onCancel }: { items: GlClosingDto[]; onCancel: (c: GlClosingDto) => void }) {
  const columns: Column<GlClosingDto>[] = [
    { key: 'period', header: 'Kỳ', cell: c => <span className="whitespace-nowrap">{fmtDate(c.periodFrom)} – {fmtDate(c.periodTo)}</span> },
    { key: 'cogs', header: 'Giá vốn', align: 'right', hideBelow: 'md', cell: c => <span className="tabular-nums">{fmtMoney(c.cogsAmount)}</span> },
    { key: 'pbt', header: 'LN trước thuế', align: 'right', cell: c => <span className="tabular-nums">{fmtMoney(c.profitBeforeTax)}</span> },
    { key: 'cit', header: 'Thuế TNDN', align: 'right', hideBelow: 'md', cell: c => <span className="tabular-nums">{fmtMoney(c.citAmount)}</span> },
    { key: 'np', header: 'LN sau thuế', align: 'right', cell: c => <span className="tabular-nums">{fmtMoney(c.netProfit)}</span> },
    { key: 'n', header: 'Bút toán', align: 'right', hideBelow: 'lg', cell: c => <span className="tabular-nums">{c.entryCount}{c.carryForward ? ' · chuyển lũy kế' : ''}</span> },
    { key: 'by', header: 'Người ghi', hideBelow: 'lg', cell: c => <div><p>{c.createdByName ?? '—'}</p><p className="text-xs text-ink-muted">{fmtDateTime(c.createdAt)}</p></div> },
    { key: 'st', header: 'Trạng thái', cell: c => <div><LabelBadge map={glClosingStatus} status={c.status} dot />
      {c.cancelReason && <p className="text-xs text-ink-muted">Hủy: {c.cancelReason}{c.cancelledByName ? ` (${c.cancelledByName})` : ''}</p>}
      {c.note && <p className="text-xs text-ink-muted">{c.note}</p>}</div> },
    { key: 'act', header: 'Thao tác', cell: c => c.canCancel
      ? <Button size="sm" variant="secondary" icon={<Undo2 className="h-4 w-4" />} onClick={() => onCancel(c)} aria-label={`Hủy kết chuyển đến ${fmtDate(c.periodTo)}`}>Hủy</Button> : null },
  ];
  return <DataTable caption="Các lần kết chuyển cuối kỳ" columns={columns} data={paged(items)} rowKey={c => c.id}
    empty={<p className="py-6 text-center text-sm text-ink-muted">Chưa kết chuyển kỳ nào.</p>}
    mobileCard={c => <div><p>{fmtDate(c.periodFrom)} – {fmtDate(c.periodTo)} · <LabelBadge map={glClosingStatus} status={c.status} /></p>
      <p className="text-xs text-ink-muted">LN sau thuế {fmtMoney(c.netProfit)}</p>
      {c.canCancel && <Button size="sm" variant="secondary" className="mt-1" onClick={() => onCancel(c)}>Hủy</Button>}</div>} />;
}

function PreviewView({ p, cogs, setCogs }: { p: GlClosingPreview; cogs: Record<number, string>; setCogs: (id: number, v: string) => void }) {
  const kv: [string, number][] = [...(p.fxDifference ? [['Chênh lệch tỷ giá (lãi +, lỗ −)', p.fxDifference] as [string, number]] : []), ['Giá vốn kết chuyển', p.cogs], ['Thuế GTGT đầu vào', p.vatIn], ['Thuế GTGT đầu ra', p.vatOut], ['Khấu trừ GTGT', p.vatOffset],
    ['Lợi nhuận trước thuế', p.profitBeforeTax], ['Thuế TNDN gợi ý (20%)', p.suggestedCit], ['Thuế TNDN ghi sổ', p.cit], ['Lợi nhuận sau thuế', p.netProfit]];
  return (
    <div className="space-y-4">
      <p className="text-sm">Kỳ kết chuyển: <strong>{fmtDate(p.from)} – {fmtDate(p.to)}</strong>{p.lastClosingTo && <> · lần kết chuyển gần nhất đến {fmtDate(p.lastClosingTo)}</>}</p>
      {p.blockers.map((b, i) => <Alert key={`b${i}`} tone="danger">{b}</Alert>)}
      {p.warnings.map((w, i) => <Alert key={`w${i}`} tone="warning">{w}</Alert>)}
      <dl className="grid gap-3 sm:grid-cols-4">
        {kv.map(([k, v]) => <div key={k} className="rounded-lg border border-line p-3"><dt className="text-xs text-ink-muted">{k}</dt><dd className="font-semibold tabular-nums">{fmtMoney(v)}</dd></div>)}
      </dl>
      {p.projects.length > 0 && (
        <div>
          <h3 className="mb-1 font-semibold">Giá vốn công trình theo dự án</h3>
          <p className="mb-2 text-sm text-ink-muted">Gợi ý theo cách đã chọn ở trên. Nhập giá vốn tương ứng khối lượng đã nghiệm thu; phần còn lại giữ ở 154. Đổi số rồi bấm “Xem trước” lại.</p>
          <div className="overflow-x-auto">
            <table className="w-full min-w-[720px] text-sm">
              <caption className="sr-only">Giá vốn công trình theo dự án</caption>
              <thead className="bg-slate-50 text-left text-xs text-ink-muted"><tr>
                <th scope="col" className="px-3 py-2">Dự án</th><th scope="col" className="px-3 py-2 text-right">Dở dang (154)</th>
                <th scope="col" className="px-3 py-2 text-right">Doanh thu trong kỳ</th><th scope="col" className="px-3 py-2 text-right">Gợi ý</th>
                <th scope="col" className="px-3 py-2 text-right">Giá vốn kết chuyển</th></tr></thead>
              <tbody>
                {p.projects.map(r => (
                  <tr key={r.projectId} className="border-t border-line">
                    <th scope="row" className="px-3 py-1.5 text-left font-normal"><Link to={`/projects/${r.projectId}`} className="text-primary hover:underline">{r.projectCode}</Link>
                      <span className="ml-2 text-ink-muted">{r.projectName}</span></th>
                    <td className="px-3 py-1.5 text-right tabular-nums">{fmtNumber(r.wipBalance)}</td>
                    <td className="px-3 py-1.5 text-right tabular-nums">{fmtNumber(r.revenueInPeriod)}</td>
                    <td className="px-3 py-1.5 text-right tabular-nums">{fmtNumber(r.suggested)}
                      {r.costRatio != null && <span className="block text-xs text-ink-muted">tỷ lệ {(r.costRatio * 100).toLocaleString('vi-VN', { maximumFractionDigits: 2 })}%</span>}</td>
                    <td className="px-3 py-1.5"><Input aria-label={`Giá vốn kết chuyển của ${r.projectCode}`} inputMode="numeric" className="text-right"
                      value={cogs[r.projectId] ?? String(r.amount)} onChange={e => setCogs(r.projectId, e.target.value)} /></td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      )}
      <div>
        <h3 className="mb-2 font-semibold">Bút toán sẽ ghi ({p.entries.length})</h3>
        {p.entries.length === 0 && <p className="text-sm text-ink-muted">Không có bút toán.</p>}
        <div className="space-y-3">
          {p.entries.map(e => (
            <div key={e.step} className="rounded-lg border border-line">
              <p className="border-b border-line bg-slate-50 px-3 py-2 text-sm"><Badge tone="primary">{glClosingStep[e.step] ?? e.step}</Badge>
                <span className="ml-2">{fmtDate(e.entryDate)} · {e.description}</span><span className="float-right tabular-nums">{fmtMoney(e.total)}</span></p>
              <table className="w-full text-sm">
                <caption className="sr-only">{e.description}</caption>
                <thead className="text-left text-xs text-ink-muted"><tr><th scope="col" className="px-3 py-1">Tài khoản</th><th scope="col" className="px-3 py-1">Dự án / diễn giải</th>
                  <th scope="col" className="px-3 py-1 text-right">Nợ</th><th scope="col" className="px-3 py-1 text-right">Có</th></tr></thead>
                <tbody>
                  {e.lines.map((l, i) => (
                    <tr key={i} className="border-t border-line">
                      <td className="px-3 py-1">{l.accountCode} <span className="text-ink-muted">{l.accountName}</span></td>
                      <td className="px-3 py-1 text-xs text-ink-muted">{[l.projectCode, l.description].filter(Boolean).join(' · ')}</td>
                      <td className="px-3 py-1 text-right tabular-nums">{l.debit ? fmtNumber(l.debit) : ''}</td>
                      <td className="px-3 py-1 text-right tabular-nums">{l.credit ? fmtNumber(l.credit) : ''}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          ))}
        </div>
      </div>
    </div>
  );
}

export default function GlClosingPage() {
  const qc = useQueryClient();
  const canManage = useCan(P.fin.glManage);
  const list = useQuery({ queryKey: ['gl-closings'], queryFn: glApi.closings });
  const setting = useQuery({ queryKey: ['gl-setting'], queryFn: glApi.setting });
  const fyStart = setting.data?.fiscalYearStartMonth ?? 1;
  const isYearEnd = (d: string) => isFiscalYearEnd(d, fyStart);
  const [f, setF] = useState<Form>({ from: '', to: lastMonthEnd(), cogsBasis: 'WIP', vatOffset: true, revalue: true, citMode: 'suggest', cit: '', carryForward: false, note: '' });
  const [cogs, setCogsState] = useState<Record<number, string>>({});
  const [preview, setPreview] = useState<GlClosingPreview>();
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  const [confirm, setConfirm] = useState(false);
  const [cancelling, setCancelling] = useState<GlClosingDto>();

  // Any change after the preview makes it stale: posting needs a fresh preview of exactly what is posted.
  const set = (patch: Partial<Form>) => { setF(x => ({ ...x, ...patch })); setPreview(undefined); };
  const setCogs = (id: number, v: string) => { setCogsState(c => ({ ...c, [id]: v })); setPreview(p => p && { ...p, blockers: [...p.blockers.filter(b => b !== STALE), STALE] }); };

  const input = (): GlClosingInput | string => {
    const cit = f.citMode === 'manual' ? parseNumber(f.cit) : null;
    if (f.citMode === 'manual' && (cit == null || cit < 0 || !Number.isInteger(cit))) return 'Nhập thuế TNDN là số đồng nguyên không âm.';
    const entries = Object.entries(cogs);
    const rows: { projectId: number; amount: number }[] = [];
    for (const [id, v] of entries) {
      const a = parseNumber(v);
      if (a == null || a < 0 || !Number.isInteger(a)) return 'Giá vốn dự án phải là số đồng nguyên không âm.';
      rows.push({ projectId: Number(id), amount: a });
    }
    // Projects not edited keep the amount the server proposed in the last preview.
    const shown = preview?.projects ?? [];
    for (const p of shown) if (!(p.projectId in cogs)) rows.push({ projectId: p.projectId, amount: p.amount });
    return {
      from: f.from || null, to: f.to, cogsBasis: f.cogsBasis, vatOffset: f.vatOffset, revalue: f.revalue, citAmount: cit, carryForward: f.carryForward && isYearEnd(f.to), note: f.note.trim() || null,
      cogs: entries.length > 0 || shown.length > 0 ? rows.filter(r => r.amount > 0) : null,
    };
  };

  const doPreview = async () => {
    const i = input();
    if (typeof i === 'string') { setErr(i); return; }
    setBusy(true); setErr(undefined);
    try { setPreview(await glApi.previewClosing(i)); setCogsState({}); }
    catch (x) { setErr(errText(x)); setPreview(undefined); } finally { setBusy(false); }
  };

  if (list.isLoading) return <PageLoader />;
  if (list.error) return <ErrorState error={list.error} onRetry={() => list.refetch()} />;
  const ready = !!preview && preview.blockers.length === 0 && preview.entries.length > 0;

  return (
    <>
      <PageHeader title="Kết chuyển cuối kỳ" subtitle="Giá vốn công trình, khấu trừ thuế GTGT, thuế TNDN và kết chuyển doanh thu, chi phí xác định kết quả kinh doanh (911 → 421)." />
      {canManage && (
        <Card className="mb-4">
          <CardHeader title="Lập kết chuyển" />
          <CardBody>
            <div className="grid gap-3 md:grid-cols-2 xl:grid-cols-5">
              <Field label="Ngày kết chuyển (cuối kỳ)" required><Input type="date" value={f.to} max={vnToday()} onChange={e => e.target.value && set({ to: e.target.value })} /></Field>
              <Field label="Từ ngày" hint="Để trống: tiếp sau lần kết chuyển trước, hoặc ngày đầu năm tài chính."><Input type="date" value={f.from} max={f.to} onChange={e => set({ from: e.target.value })} /></Field>
              <Field label="Gợi ý giá vốn" hint={f.cogsBasis === 'RATIO' ? 'Doanh thu trong kỳ × (ngân sách chi phí ÷ giá trị hợp đồng), tối đa bằng chi phí dở dang.' : 'Toàn bộ chi phí dở dang của dự án có doanh thu trong kỳ.'}>
                <Select value={f.cogsBasis} onChange={e => { setCogsState({}); set({ cogsBasis: e.target.value as Form['cogsBasis'] }); }}>
                  <option value="WIP">Toàn bộ chi phí dở dang</option><option value="RATIO">Theo khối lượng nghiệm thu (tỷ lệ chi phí kế hoạch)</option>
                </Select>
              </Field>
              <Field label="Thuế TNDN">
                <div className="flex gap-2">
                  <Select aria-label="Cách tính thuế TNDN" className="w-36 shrink-0" value={f.citMode} onChange={e => set({ citMode: e.target.value as Form['citMode'] })}>
                    <option value="suggest">Gợi ý 20%</option><option value="manual">Tự nhập</option>
                  </Select>
                  {f.citMode === 'manual' && <Input aria-label="Số thuế TNDN" inputMode="numeric" value={f.cit} onChange={e => set({ cit: e.target.value })} placeholder="0 = không ghi" />}
                </div>
              </Field>
              <div className="flex flex-col justify-end gap-2 pb-1">
                <Checkbox label="Khấu trừ thuế GTGT đầu vào với đầu ra" checked={f.vatOffset} onChange={v => set({ vatOffset: v })} />
                <Checkbox label="Đánh giá lại số dư ngoại tệ theo tỷ giá ngày kết chuyển" checked={f.revalue} onChange={v => set({ revalue: v })} />
                <Checkbox label="Chuyển lợi nhuận năm nay sang lũy kế (ngày đầu năm tài chính sau)" checked={f.carryForward && isYearEnd(f.to)} disabled={!isYearEnd(f.to)}
                  onChange={v => set({ carryForward: v })} />
              </div>
            </div>
            <Field label="Ghi chú" className="mt-3"><Textarea rows={2} maxLength={500} value={f.note} onChange={e => setF(x => ({ ...x, note: e.target.value }))} /></Field>
            {err && <Alert tone="danger" className="mt-3">{err}</Alert>}
            <div className="mt-3 flex flex-wrap justify-end gap-2">
              <Button variant="secondary" icon={<Eye className="h-4 w-4" />} loading={busy} onClick={doPreview}>Xem trước</Button>
              <Button icon={<CheckCircle2 className="h-4 w-4" />} disabled={!ready || busy} onClick={() => setConfirm(true)}>Ghi kết chuyển</Button>
            </div>
            {preview && <div className="mt-4 border-t border-line pt-4"><PreviewView p={preview} cogs={cogs} setCogs={setCogs} /></div>}
          </CardBody>
        </Card>
      )}
      <Card>
        <CardHeader title="Lịch sử kết chuyển" />
        <CardBody>
          <p className="mb-3 text-sm text-ink-muted">Kết chuyển theo thứ tự thời gian. Chỉ hủy được lần mới nhất; hủy bằng bút toán đảo cùng ngày, kỳ kế toán phải chưa khóa sổ.
            Xem bút toán tại <Link className="text-primary hover:underline" to="/gl/journal?sourceType=GL_CLOSING">Sổ nhật ký chung</Link>.</p>
          <History items={list.data ?? []} onCancel={setCancelling} />
        </CardBody>
      </Card>

      <ConfirmDialog open={confirm} title="Ghi kết chuyển cuối kỳ" confirmLabel="Ghi kết chuyển" tone="success"
        message={preview ? `Ghi ${preview.entries.length} bút toán kết chuyển kỳ ${fmtDate(preview.from)} – ${fmtDate(preview.to)}, lợi nhuận sau thuế ${fmtMoney(preview.netProfit)}. Chứng từ mới được định khoản trước khi ghi.` : ''}
        onClose={() => setConfirm(false)}
        onConfirm={async () => {
          const i = input();
          if (typeof i === 'string') throw new Error(i);
          const c = await glApi.close(i);
          toast.success(`Đã kết chuyển đến ${fmtDate(c.periodTo)} (${c.entryCount} bút toán).`);
          setPreview(undefined); setCogsState({});
          ['gl-closings', 'gl-entries', 'gl-statement', 'gl-trial'].forEach(k => qc.invalidateQueries({ queryKey: [k] }));
        }} />
      <ConfirmDialog open={!!cancelling} title="Hủy kết chuyển" confirmLabel="Hủy kết chuyển" tone="danger" requireReason reasonLabel="Lý do hủy"
        message={cancelling ? `Ghi bút toán đảo cho ${cancelling.entryCount} bút toán kết chuyển kỳ ${fmtDate(cancelling.periodFrom)} – ${fmtDate(cancelling.periodTo)}.` : ''}
        onClose={() => setCancelling(undefined)}
        onConfirm={async reason => {
          await glApi.cancelClosing(cancelling!.id, reason);
          toast.success('Đã hủy kết chuyển.');
          ['gl-closings', 'gl-entries', 'gl-statement', 'gl-trial'].forEach(k => qc.invalidateQueries({ queryKey: [k] }));
        }} />
    </>
  );
}

const STALE = 'Đã sửa giá vốn: bấm “Xem trước” lại trước khi ghi.';
