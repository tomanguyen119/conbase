import { useEffect, useState } from 'react';
import { Link, useParams } from 'react-router-dom';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Alert, Badge, Button, Card, CardBody, CardHeader, EmptyState, ErrorState, Field, Input, PageLoader, Select, toast } from '../../design-system';
import { PageHeader } from '../../components/PageHeader';
import { useCan } from '../../hooks/usePermission';
import { boqSheetApi } from '../../services/estimationApi';
import { HttpError } from '../../services/http';
import { useCrumb } from '../../stores/breadcrumbStore';
import type { ContractMargin, MarginRow } from '../../types/estimation';
import { P } from '../../types/permissions';
import { fmtMoney, fmtNumber, fmtPercent, parseNumber } from '../../utils/format';
import { boqStatus } from '../../utils/labels';

const KIND: Record<MarginRow['kind'], { label: string; tone: 'neutral' | 'warning' | 'danger' | 'info' }> = {
  MATCHED: { label: 'Theo HĐ', tone: 'neutral' }, ADDED: { label: 'Phát sinh nội bộ', tone: 'info' }, MISSING: { label: 'Chưa có nội bộ', tone: 'warning' },
};
const num = 'whitespace-nowrap px-2 py-1.5 text-right tabular-nums';
const signed = (v: number) => (v < 0 ? 'text-danger' : '');

/** Planned margin of an internal estimate against the contract estimate it was made from (docs/19 §5.8, V079). Read-only except the target cost. */
export default function ContractMarginPage() {
  const id = Number(useParams().id);
  const qc = useQueryClient();
  const canManage = useCan(P.est.boqManage);
  const q = useQuery({ queryKey: ['contract-margin', id], queryFn: () => boqSheetApi.contractMargin(id), enabled: id > 0, retry: false });
  const m = q.data;
  useCrumb(`/boqs/${id}`, m?.boqNo);
  const [filter, setFilter] = useState<'ALL' | MarginRow['kind'] | 'LOSS'>('ALL');
  if (q.isLoading) return <PageLoader />;
  if (q.error instanceof HttpError && q.error.error.code === 'NOT_FROM_CONTRACT')
    return <EmptyState title="Dự toán này không lập từ dự toán hợp đồng"
      description="Lãi kế hoạch chỉ tính cho phương án dự toán nội bộ tạo bằng “Sao chép từ → Dự toán hợp đồng cùng dự án” trong hồ sơ dự toán nội bộ." />;
  if (q.error || !m) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const show = (r: MarginRow) => filter === 'ALL' || (filter === 'LOSS' ? r.margin < 0 : r.kind === filter);
  const sections = m.sections.map(s => ({ ...s, rows: s.rows.filter(show) })).filter(s => s.rows.length > 0);
  const st = boqStatus[m.status];
  return (
    <>
      <PageHeader title={`Lãi kế hoạch – ${m.boqNo} v${m.versionNo}`}
        meta={<><Badge tone={st?.tone ?? 'neutral'}>{st?.label ?? m.status}</Badge><Badge tone="neutral">{m.currencyCode}</Badge></>}
        subtitle={<>So với dự toán hợp đồng <Link className="text-primary hover:underline" to={`/boqs/${m.contractBoqId}`}>{m.contractBoqNo} v{m.contractVersionNo}</Link>
          {m.contractStatus && ` (${boqStatus[m.contractStatus]?.label ?? m.contractStatus})`} · chi phí trực tiếp hai bên · <Link className="text-primary hover:underline" to={`/boqs/${m.boqId}/sheet`}>Mở bảng dự toán nội bộ</Link></>} />
      <div className="mb-4 grid gap-3 sm:grid-cols-2 xl:grid-cols-4">
        <Tile label="Giá trị theo hợp đồng" value={fmtMoney(m.contractAmount, m.currencyCode)} />
        <Tile label="Chi phí dự toán nội bộ" value={fmtMoney(m.amount, m.currencyCode)} />
        <Tile label="Lãi kế hoạch" value={fmtMoney(m.margin, m.currencyCode)} tone={m.margin < 0 ? 'danger' : undefined} />
        <Tile label="Tỷ lệ lãi / giá trị HĐ" value={m.marginPct != null ? fmtPercent(m.marginPct) : '—'} tone={m.margin < 0 ? 'danger' : undefined} />
      </div>
      <div className="mb-4 grid gap-4 xl:grid-cols-3">
        <TargetCard m={m} canEdit={canManage && m.status === 'DRAFT'} onSaved={() => qc.invalidateQueries({ queryKey: ['contract-margin', id] })} />
        <Card className="xl:col-span-2">
          <CardHeader title="Đối chiếu dòng" subtitle={`${m.matched} dòng theo hợp đồng · ${m.added} dòng phát sinh nội bộ · ${m.missing} dòng hợp đồng chưa có trong nội bộ`} />
          {m.notes.length > 0 && <CardBody><ul className="list-disc space-y-1 pl-5 text-sm text-ink-muted">{m.notes.map((n, i) => <li key={i}>{n}</li>)}</ul></CardBody>}
        </Card>
      </div>
      <Card>
        <CardHeader title="Chi tiết theo hạng mục"
          actions={<Field label="Lọc" className="w-56"><Select value={filter} onChange={e => setFilter(e.target.value as typeof filter)}>
            <option value="ALL">Tất cả dòng</option><option value="LOSS">Dòng lỗ (chi phí &gt; HĐ)</option>
            <option value="ADDED">Phát sinh nội bộ</option><option value="MISSING">Chưa có trong nội bộ</option><option value="MATCHED">Theo hợp đồng</option></Select></Field>} />
        {sections.length === 0 ? <CardBody><p className="text-sm text-ink-muted">Không có dòng phù hợp.</p></CardBody> : (
          <div className="overflow-x-auto">
            <table className="w-full min-w-[1100px] text-left text-sm">
              <caption className="sr-only">Lãi kế hoạch từng dòng: khối lượng, đơn giá, thành tiền nội bộ và hợp đồng</caption>
              <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr>
                <th className="px-2 py-2">STT</th><th className="px-2 py-2">Nội dung</th><th className="px-2 py-2">ĐVT</th>
                <th className="px-2 py-2 text-right">KL HĐ</th><th className="px-2 py-2 text-right">Đơn giá HĐ</th><th className="px-2 py-2 text-right">Thành tiền HĐ</th>
                <th className="px-2 py-2 text-right">KL nội bộ</th><th className="px-2 py-2 text-right">Đơn giá nội bộ</th><th className="px-2 py-2 text-right">Thành tiền nội bộ</th>
                <th className="px-2 py-2 text-right">Lãi</th><th className="px-2 py-2 text-right">%</th></tr></thead>
              {sections.map((s, si) => (
                <tbody key={si} className="divide-y divide-line border-t border-line">
                  {(s.sectionNo || s.sectionName) && <tr className="bg-slate-50/60 font-semibold">
                    <td className="px-2 py-1.5">{s.sectionNo}</td><td className="px-2 py-1.5" colSpan={4}>{s.sectionName}</td>
                    <td className={num}>{fmtNumber(s.contractAmount)}</td><td colSpan={2} /><td className={num}>{fmtNumber(s.amount)}</td>
                    <td className={`${num} ${signed(s.margin)}`}>{fmtNumber(s.margin)}</td><td className={num}>{s.marginPct != null ? fmtPercent(s.marginPct) : '—'}</td></tr>}
                  {s.rows.map((r, ri) => (
                    <tr key={`${r.itemId ?? 'c'}-${r.contractItemId ?? 'n'}-${ri}`}>
                      <td className="whitespace-nowrap px-2 py-1.5">{r.itemNo}</td>
                      <td className="px-2 py-1.5"><span>{r.description}</span>
                        {r.kind !== 'MATCHED' && <Badge tone={KIND[r.kind].tone} className="ml-2">{KIND[r.kind].label}</Badge>}
                        {r.quantityDiffers && <Badge tone="warning" className="ml-2">KL khác HĐ</Badge>}</td>
                      <td className="px-2 py-1.5">{r.uomText ?? ''}</td>
                      <td className={num}>{r.contractQuantity != null ? fmtNumber(r.contractQuantity) : '—'}</td>
                      <td className={num}>{r.contractUnitPrice != null ? fmtNumber(r.contractUnitPrice) : '—'}</td>
                      <td className={num}>{fmtNumber(r.contractAmount)}</td>
                      <td className={num}>{r.quantity != null ? fmtNumber(r.quantity) : '—'}</td>
                      <td className={num}>{r.unitPrice != null ? fmtNumber(r.unitPrice) : '—'}</td>
                      <td className={num}>{fmtNumber(r.amount)}</td>
                      <td className={`${num} ${signed(r.margin)}`}>{fmtNumber(r.margin)}</td>
                      <td className={num}>{r.marginPct != null ? fmtPercent(r.marginPct) : '—'}</td>
                    </tr>))}
                </tbody>))}
              <tfoot className="border-t-2 border-line font-semibold"><tr>
                <td className="px-2 py-2" colSpan={5}>Tổng cộng</td><td className={num}>{fmtNumber(m.contractAmount)}</td><td colSpan={2} />
                <td className={num}>{fmtNumber(m.amount)}</td><td className={`${num} ${signed(m.margin)}`}>{fmtNumber(m.margin)}</td>
                <td className={num}>{m.marginPct != null ? fmtPercent(m.marginPct) : '—'}</td></tr></tfoot>
            </table>
          </div>)}
      </Card>
    </>
  );
}

function Tile({ label, value, tone }: { label: string; value: string; tone?: 'danger' }) {
  return (
    <Card><CardBody><p className="text-xs text-ink-muted">{label}</p>
      <p className={`whitespace-nowrap text-lg font-semibold tabular-nums ${tone === 'danger' ? 'text-danger' : ''}`}>{value}</p></CardBody></Card>
  );
}

function TargetCard({ m, canEdit, onSaved }: { m: ContractMargin; canEdit: boolean; onSaved: () => void }) {
  const [v, setV] = useState('');
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  useEffect(() => { setV(m.targetCost != null ? String(m.targetCost) : ''); }, [m.targetCost]);
  const save = async () => {
    const n = v.trim() ? parseNumber(v) : null;
    if (v.trim() && n == null) { setErr('Số không hợp lệ.'); return; }
    setBusy(true); setErr(undefined);
    try { await boqSheetApi.setTargetCost(m.boqId, n); toast.success('Đã lưu chi phí mục tiêu.'); onSaved(); }
    catch (e) { setErr(e instanceof HttpError ? (e.fieldErrors.targetCost ?? e.message) : String(e)); } finally { setBusy(false); }
  };
  return (
    <Card>
      <CardHeader title="Chi phí mục tiêu" subtitle="Mức chi phí trực tiếp ban điều hành giao cho dự án (không gồm VAT)." />
      <CardBody className="space-y-3 text-sm">
        {canEdit ? (
          <div className="flex items-end gap-2">
            <Field label="Chi phí mục tiêu" className="flex-1" error={err}><Input inputMode="numeric" value={v} onChange={e => setV(e.target.value)} placeholder="Chưa đặt" /></Field>
            <Button loading={busy} onClick={save}>Lưu</Button>
          </div>
        ) : <p className="font-semibold tabular-nums">{m.targetCost != null ? fmtMoney(m.targetCost, m.currencyCode) : 'Chưa đặt'}</p>}
        {m.targetCost != null && m.targetGap != null && <>
          {m.targetGap > 0
            ? <Alert tone="warning">Dự toán nội bộ vượt mục tiêu {fmtMoney(m.targetGap, m.currencyCode)} – cần tối ưu biện pháp hoặc giá trước khi duyệt.</Alert>
            : <Alert tone="success">Dự toán nội bộ trong mục tiêu (còn {fmtMoney(-m.targetGap, m.currencyCode)}).</Alert>}
          <p>Lãi nếu đạt mục tiêu: <span className="font-semibold tabular-nums">{m.marginAtTarget != null ? fmtMoney(m.marginAtTarget, m.currencyCode) : '—'}</span>
            {m.marginPctAtTarget != null && ` (${fmtPercent(m.marginPctAtTarget)})`}</p>
        </>}
        {!canEdit && <p className="text-xs text-ink-muted">Chỉ sửa được khi phương án đang soạn thảo và bạn có quyền lập dự toán.</p>}
      </CardBody>
    </Card>
  );
}
