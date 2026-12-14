import { useMemo, useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { CalendarCheck, CalendarPlus, Lock, LockOpen } from 'lucide-react';
import { Alert, Badge, Button, Card, CardHeader, EmptyState, ErrorState, Field, Input, Modal, PageLoader, Select, toast } from '../../design-system';
import { PageHeader } from '../../components/PageHeader';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { HttpError } from '../../services/http';
import { periodApi } from '../../services/platformApi';
import { useCan } from '../../hooks/usePermission';
import { P } from '../../types/permissions';
import type { FiscalPeriodDto } from '../../types/platform';
import { fmtDate, fmtDateTime } from '../../utils/format';
import { periodActions } from '../../utils/periods';

const yearOf = (p: FiscalPeriodDto) => Number(p.startDate.slice(0, 4));

function AddPeriodDialog({ open, onClose }: { open: boolean; onClose: () => void }) {
  const qc = useQueryClient();
  const [f, setF] = useState({ code: '', start: '', end: '' });
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  const save = async () => {
    if (!f.code.trim() || !f.start || !f.end) return setErr('Nhập mã kỳ, ngày bắt đầu và ngày kết thúc.');
    setBusy(true); setErr(undefined);
    try {
      await periodApi.create({ periodCode: f.code.trim(), startDate: f.start, endDate: f.end });
      toast.success('Đã tạo kỳ.'); void qc.invalidateQueries({ queryKey: ['periods'] }); setF({ code: '', start: '', end: '' }); onClose();
    } catch (e) { setErr(e instanceof HttpError ? e.message : String(e)); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} title="Thêm kỳ lẻ" description="Dùng cho kỳ điều chỉnh/khóa sổ đặc biệt. Kỳ không được chồng lấn kỳ khác."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Tạo kỳ</Button></>}>
      {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
      <div className="grid gap-4 sm:grid-cols-3">
        <Field label="Mã kỳ" required><Input value={f.code} maxLength={20} placeholder="2027-13" onChange={e => setF({ ...f, code: e.target.value })} /></Field>
        <Field label="Từ ngày" required><Input type="date" value={f.start} onChange={e => setF({ ...f, start: e.target.value })} /></Field>
        <Field label="Đến ngày" required><Input type="date" value={f.end} onChange={e => setF({ ...f, end: e.target.value })} /></Field>
      </div>
    </Modal>
  );
}

export default function PeriodsPage() {
  const qc = useQueryClient();
  const canReopen = useCan(P.core.periodReopen);
  const q = useQuery({ queryKey: ['periods'], queryFn: periodApi.list });
  const thisYear = new Date().getFullYear();
  const years = useMemo(() => [...new Set([thisYear, thisYear + 1, ...(q.data ?? []).map(yearOf)])].sort((a, b) => b - a), [q.data, thisYear]);
  const [year, setYear] = useState(thisYear);
  const [generating, setGenerating] = useState(false);
  const [adding, setAdding] = useState(false);
  const [closing, setClosing] = useState<FiscalPeriodDto>();
  const [reopening, setReopening] = useState<FiscalPeriodDto>();
  const list = useMemo(() => (q.data ?? []).filter(p => yearOf(p) === year).sort((a, b) => a.startDate.localeCompare(b.startDate)), [q.data, year]);
  const rules = periodActions(list);
  const refresh = () => { void qc.invalidateQueries({ queryKey: ['periods'] }); void qc.invalidateQueries({ queryKey: ['fin-periods'] }); };
  const generate = async () => {
    setGenerating(true);
    try { const r = await periodApi.generate(year); toast.success(r.length ? `Đã tạo ${r.length} kỳ của năm ${year}.` : `Năm ${year} đã đủ kỳ.`); refresh(); }
    catch (e) { toast.error(e); } finally { setGenerating(false); }
  };
  return (
    <>
      <PageHeader title="Kỳ kế toán" subtitle="Khóa sổ chặn mọi bút toán, chứng từ có ngày thuộc kỳ. Mở lại cần quyền riêng và phải ghi lý do (lưu nhật ký)."
        actions={<>
          <Button variant="secondary" icon={<CalendarPlus className="h-4 w-4" />} onClick={() => setAdding(true)}>Thêm kỳ lẻ</Button>
          <Button icon={<CalendarCheck className="h-4 w-4" />} loading={generating} onClick={generate}>Tạo 12 kỳ năm {year}</Button>
        </>} />
      <Card>
        <CardHeader title={`Năm ${year}`} subtitle="Trong một năm, kỳ được khóa theo thứ tự và mở lại từ kỳ khóa gần nhất."
          actions={<Field label="Năm" className="w-32"><Select value={year} onChange={e => setYear(Number(e.target.value))}>{years.map(y => <option key={y} value={y}>{y}</option>)}</Select></Field>} />
        {q.isLoading ? <PageLoader /> : q.error ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : list.length === 0
          ? <EmptyState icon={<CalendarCheck className="h-6 w-6" />} title={`Chưa có kỳ nào của năm ${year}`} description="Bấm “Tạo 12 kỳ” để tạo các kỳ theo tháng." /> : (
            <ul className="divide-y divide-line">
              {list.map(p => (
                <li key={p.id} className="flex flex-wrap items-center gap-3 px-4 py-3 sm:px-5">
                  <div className="min-w-0 flex-1">
                    <p className="font-medium text-ink">Kỳ {p.periodCode}</p>
                    <p className="text-sm text-ink-muted">{fmtDate(p.startDate)} – {fmtDate(p.endDate)}{p.closedAt ? ` · khóa lúc ${fmtDateTime(p.closedAt)}` : ''}</p>
                  </div>
                  {p.isClosed ? <Badge tone="neutral"><Lock className="h-3 w-3" aria-hidden />Đã khóa sổ</Badge> : <Badge tone="success">Đang mở</Badge>}
                  {!p.isClosed && rules.canClose(p) && <Button size="sm" variant="secondary" icon={<Lock className="h-4 w-4" />} onClick={() => setClosing(p)}>Khóa sổ</Button>}
                  {p.isClosed && rules.canReopen(p) && canReopen && <Button size="sm" variant="ghost" icon={<LockOpen className="h-4 w-4" />} onClick={() => setReopening(p)}>Mở lại</Button>}
                </li>
              ))}
            </ul>
          )}
      </Card>
      <AddPeriodDialog open={adding} onClose={() => setAdding(false)} />
      <ConfirmDialog open={!!closing} onClose={() => setClosing(undefined)} title={`Khóa sổ kỳ ${closing?.periodCode ?? ''}`} confirmLabel="Khóa sổ" requireReason={false} reasonLabel="Ghi chú"
        message="Sau khi khóa, không thể ghi nhận, sửa hay hủy chứng từ có ngày thuộc kỳ này (công nợ, thanh toán, chi phí, ngân sách)."
        onConfirm={async r => { await periodApi.close(closing!.id, r || null); toast.success('Đã khóa sổ.'); refresh(); }} />
      <ConfirmDialog open={!!reopening} onClose={() => setReopening(undefined)} title={`Mở lại kỳ ${reopening?.periodCode ?? ''}`} confirmLabel="Mở lại" tone="danger" requireReason
        message="Mở lại kỳ đã khóa cho phép điều chỉnh số liệu đã chốt. Lý do được ghi vào nhật ký hệ thống."
        onConfirm={async r => { await periodApi.reopen(reopening!.id, r); toast.success('Đã mở lại kỳ.'); refresh(); }} />
    </>
  );
}
