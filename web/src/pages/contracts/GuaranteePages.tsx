import { useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router-dom';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query';
import { AlarmClock, CalendarPlus, CheckCircle2, Landmark, ShieldAlert, ShieldCheck, TimerOff } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, EmptyState, ErrorState, Field, Input, Modal, PageLoader, Select, Textarea, toast } from '../../design-system';
import { DataTable, type Column } from '../../components/DataTable';
import { PageHeader } from '../../components/PageHeader';
import { SearchBox } from '../../components/SearchBox';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { LabelBadge } from '../../components/StatusBadge';
import { StatCard } from '../../components/StatCard';
import { useListState } from '../../hooks/useListState';
import { Info, today } from '../../modules/purchasing/shared';
import { bidBondErrors, CLOSED_TENDER, expiryHint, extendFormErrors, guaranteeDirection, guaranteeOwner, WARN_DAYS, type BidBondForm, type ExtendForm } from '../../modules/contracts/guarantees';
import { tenderApi } from '../../services/commercialApi';
import { useCan } from '../../hooks/usePermission';
import { P } from '../../types/permissions';
import { guaranteeApi } from '../../services/procurementApi';
import { HttpError } from '../../services/http';
import { useCrumb } from '../../stores/breadcrumbStore';
import type { GuaranteeDetail, GuaranteeListItem } from '../../types/procurement';
import { fmtCompactMoney, fmtDate, fmtDateTime, fmtMoney, parseNumber } from '../../utils/format';
import { guaranteeStatus, guaranteeType } from '../../utils/labels';

/** What happened on StatusDate (not the expiry date). */
const closedVerb: Record<string, string> = { RELEASED: 'Giải tỏa', CLAIMED: 'Ghi nhận yêu cầu ngân hàng thanh toán', EXPIRED: 'Đánh dấu hết hạn' };

const Hint = ({ g }: { g: GuaranteeListItem }) => {
  const h = expiryHint(g);
  return h ? <Badge tone={h.tone}>{h.text}</Badge> : null;
};

// ------------------------------------------------------------------ register
export default function GuaranteeListPage() {
  const nav = useNavigate();
  const { params, update, toggleSort } = useListState();
  const q = useQuery({ queryKey: ['guarantees', params], queryFn: () => guaranteeApi.list(params), placeholderData: keepPreviousData });
  const sum = useQuery({ queryKey: ['guarantees', 'summary'], queryFn: guaranteeApi.summary });
  const attention = params.attention === 'true';
  const columns: Column<GuaranteeListItem>[] = [
    { key: 'no', header: 'Số bảo lãnh', sortKey: 'guaranteeNo', cell: r => <div><p className="font-medium text-primary">{r.guaranteeNo}</p><p className="text-xs text-ink-muted">{guaranteeType[r.guaranteeType] ?? r.guaranteeType} · {guaranteeDirection[r.direction]}</p></div> },
    { key: 'ctr', header: 'Hợp đồng / gói thầu', sortKey: 'contractNo', cell: r => <div className="max-w-xs"><p className="truncate">{guaranteeOwner(r).label}{r.partnerName ? ` · ${r.partnerName}` : ''}</p><p className="truncate text-xs text-ink-muted">{r.projectCode ? `${r.projectCode} – ${r.projectName}` : r.tenderPackageName ?? ''}</p></div> },
    { key: 'bank', header: 'Ngân hàng', cell: r => <span className="block max-w-[12rem] truncate">{r.issuingBank}</span>, hideBelow: 'lg' },
    { key: 'amt', header: 'Giá trị', sortKey: 'amount', align: 'right', cell: r => <span className="whitespace-nowrap tabular-nums">{fmtMoney(r.amount)}</span> },
    { key: 'exp', header: 'Hết hạn', sortKey: 'expiryDate', cell: r => <div className="whitespace-nowrap"><p>{fmtDate(r.expiryDate)}</p><Hint g={r} /></div> },
    { key: 'st', header: 'Trạng thái', sortKey: 'status', cell: r => <LabelBadge map={guaranteeStatus} status={r.status} dot />, hideBelow: 'md' },
  ];
  const s = sum.data;
  return (
    <>
      <PageHeader title="Chứng thư bảo lãnh"
        subtitle={`Bảo lãnh dự thầu của các gói thầu và bảo lãnh thực hiện hợp đồng, tạm ứng, bảo hành: bảo lãnh công ty phát hành cho chủ đầu tư và bảo lãnh nhận từ nhà cung cấp, thầu phụ. Người phụ trách được nhắc trước ${WARN_DAYS} ngày, 7 ngày và khi quá hạn. Thêm bảo lãnh dự thầu trong gói thầu, bảo lãnh hợp đồng trong hợp đồng (tab Bảo lãnh).`} />
      {s && (
        <div className="mb-4 grid grid-cols-2 gap-3 lg:grid-cols-4">
          <StatCard label="Đang hiệu lực" value={s.activeCount.toLocaleString('vi-VN')} icon={<ShieldCheck className="h-5 w-5" />} />
          <StatCard label="Công ty phát hành" value={fmtCompactMoney(s.issuedAmount)} hint={`${fmtMoney(s.issuedAmount)} đang hiệu lực`} icon={<Landmark className="h-5 w-5" />} tone="info" />
          <StatCard label="Nhận từ đối tác" value={fmtCompactMoney(s.receivedAmount)} hint={`${fmtMoney(s.receivedAmount)} đang hiệu lực`} icon={<Landmark className="h-5 w-5" />} tone="info" />
          <StatCard label={`Hết hạn trong ${WARN_DAYS} ngày / đã quá hạn`} value={`${s.expiringCount} / ${s.overdueCount}`}
            icon={<AlarmClock className="h-5 w-5" />} tone={s.overdueCount ? 'danger' : s.expiringCount ? 'warning' : 'success'} to="/guarantees?attention=true" />
        </div>
      )}
      <Card>
        <div className="flex flex-col gap-3 border-b border-line p-4 lg:flex-row lg:flex-wrap lg:items-center">
          <SearchBox value={(params.search as string) ?? ''} onChange={v => update({ search: v })} placeholder="Tìm số bảo lãnh, ngân hàng, hợp đồng, gói thầu, đối tác, dự án…" label="Tìm bảo lãnh" />
          <Select aria-label="Lọc theo chiều bảo lãnh" value={(params.direction as string) ?? ''} onChange={e => update({ direction: e.target.value })} className="lg:w-44">
            <option value="">Mọi chiều</option>{Object.entries(guaranteeDirection).map(([k, v]) => <option key={k} value={k}>{v}</option>)}
          </Select>
          <Select aria-label="Lọc theo loại bảo lãnh" value={(params.guaranteeType as string) ?? ''} onChange={e => update({ guaranteeType: e.target.value })} className="lg:w-40">
            <option value="">Mọi loại</option>{Object.entries(guaranteeType).map(([k, v]) => <option key={k} value={k}>{v}</option>)}
          </Select>
          <Select aria-label="Lọc theo trạng thái" value={(params.status as string) ?? ''} onChange={e => update({ status: e.target.value })} className="lg:w-40">
            <option value="">Mọi trạng thái</option>{Object.entries(guaranteeStatus).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}
          </Select>
          <label className="flex min-h-11 items-center gap-2 text-sm">
            <input type="checkbox" className="h-4 w-4" checked={attention} onChange={e => update({ attention: e.target.checked ? 'true' : null })} />
            Cần xử lý ({`≤ ${WARN_DAYS} ngày hoặc quá hạn`})
          </label>
          {q.data && <p className="text-sm text-ink-muted lg:ml-auto">{q.data.total.toLocaleString('vi-VN')} bảo lãnh</p>}
        </div>
        <DataTable caption="Danh sách chứng thư bảo lãnh" columns={columns} data={q.data} loading={q.isFetching} error={q.error} onRetry={() => q.refetch()} rowKey={r => r.id}
          onRowClick={r => nav(`/guarantees/${r.id}`)} sort={params.sort as string} desc={params.desc as boolean} onSort={toggleSort}
          onPage={p => update({ page: p }, false)} onPageSize={x => update({ pageSize: x })}
          empty={<EmptyState icon={<ShieldCheck className="h-6 w-6" />} title={attention ? 'Không có bảo lãnh cần xử lý' : 'Chưa có bảo lãnh'}
            description="Bảo lãnh được ghi trong gói thầu (bảo lãnh dự thầu) hoặc hợp đồng (tab Bảo lãnh) và hiện ở đây." />}
          mobileCard={r => (
            <div>
              <div className="flex justify-between gap-2"><p className="font-medium">{r.guaranteeNo}</p><LabelBadge map={guaranteeStatus} status={r.status} /></div>
              <p className="truncate text-sm">{guaranteeType[r.guaranteeType]} · {guaranteeOwner(r).label}{r.partnerName ? ` · ${r.partnerName}` : ''}</p>
              <p className="truncate text-xs text-ink-muted">{guaranteeDirection[r.direction]} · {r.issuingBank}</p>
              <div className="mt-1 flex flex-wrap items-center gap-2 text-sm"><span className="tabular-nums">{fmtMoney(r.amount)}</span><span className="text-ink-muted">hết hạn {fmtDate(r.expiryDate)}</span><Hint g={r} /></div>
            </div>
          )} />
      </Card>
    </>
  );
}

// ------------------------------------------------------------------ amendment
const emptyExtend = (): ExtendForm => ({ amendmentNo: '', amendmentDate: today(), newExpiryDate: '', newAmount: '', note: '' });

function ExtendDialog({ g, open, onClose, onSaved }: { g: GuaranteeListItem; open: boolean; onClose: () => void; onSaved: (d: GuaranteeDetail) => void }) {
  const [f, setF] = useState<ExtendForm>(emptyExtend);
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  const set = (p: Partial<ExtendForm>) => { setF(x => ({ ...x, ...p })); setErrs(e => Object.fromEntries(Object.entries(e).filter(([k]) => !(k in p) && k !== '_'))); };
  const close = () => { if (!busy) { setF(emptyExtend()); setErrs({}); onClose(); } };
  const save = async () => {
    const fe = extendFormErrors(f, g, today());
    setErrs(fe);
    if (Object.keys(fe).length) return;
    setBusy(true);
    try {
      onSaved(await guaranteeApi.extend(g.id, {
        amendmentNo: f.amendmentNo.trim() || null, amendmentDate: f.amendmentDate || null, newExpiryDate: f.newExpiryDate || null,
        newAmount: f.newAmount.trim() ? parseNumber(f.newAmount) : null, note: f.note.trim() || null,
      }));
      toast.success('Đã ghi nhận sửa đổi bảo lãnh.');
      setF(emptyExtend()); onClose();
    } catch (e) { if (e instanceof HttpError) setErrs({ ...e.fieldErrors, _: e.message }); else toast.error(e); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={close} size="md" title="Gia hạn / sửa đổi bảo lãnh"
      description={`Theo văn bản sửa đổi của ngân hàng. Hiện tại: ${fmtMoney(g.amount)}, hết hạn ${fmtDate(g.expiryDate)}. Để trống ô nào thì giữ nguyên.`}
      footer={<><Button variant="secondary" onClick={close} disabled={busy}>Hủy bỏ</Button><Button loading={busy} onClick={save}>Lưu sửa đổi</Button></>}>
      {errs._ && <Alert tone="danger" className="mb-3">{errs._}</Alert>}
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="Số văn bản sửa đổi" error={errs.amendmentNo}><Input value={f.amendmentNo} maxLength={100} onChange={e => set({ amendmentNo: e.target.value })} /></Field>
        <Field label="Ngày sửa đổi" error={errs.amendmentDate}><Input type="date" value={f.amendmentDate} max={today()} onChange={e => set({ amendmentDate: e.target.value })} /></Field>
        <Field label="Ngày hết hạn mới" error={errs.newExpiryDate}><Input type="date" value={f.newExpiryDate} min={g.expiryDate} onChange={e => set({ newExpiryDate: e.target.value })} /></Field>
        <Field label="Giá trị mới" error={errs.newAmount} hint="VD: bảo lãnh tạm ứng giảm theo phần đã thu hồi"><Input inputMode="numeric" value={f.newAmount} onChange={e => set({ newAmount: e.target.value })} /></Field>
        <Field label="Ghi chú" error={errs.note} className="sm:col-span-2"><Textarea value={f.note} maxLength={500} onChange={e => set({ note: e.target.value })} /></Field>
      </div>
    </Modal>
  );
}

// ------------------------------------------------------------------ detail
export function GuaranteeDetailPage() {
  const id = Number(useParams().id);
  const qc = useQueryClient();
  const q = useQuery({ queryKey: ['guarantee', id], queryFn: () => guaranteeApi.get(id) });
  const [dlg, setDlg] = useState<null | 'extend' | 'release' | 'claim' | 'expire'>(null);
  useCrumb(`/guarantees/${id}`, q.data?.guarantee.guaranteeNo);
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const { guarantee: g, extensions, canManage } = q.data;
  const set = (d: GuaranteeDetail) => { qc.setQueryData(['guarantee', id], d); qc.invalidateQueries({ queryKey: ['guarantees'] }); if (g.contractId != null) qc.invalidateQueries({ queryKey: ['contract', g.contractId] }); if (g.tenderPackageId != null) qc.invalidateQueries({ queryKey: ['guarantees', 'tender', g.tenderPackageId] }); };
  const active = g.status === 'ACTIVE';
  const overdue = active && g.daysToExpiry < 0;
  const ours = g.direction === 'REVENUE';
  const bid = g.contractId == null && g.tenderPackageId != null;
  const tenderClosed = bid && CLOSED_TENDER.includes(g.tenderStatus ?? '');
  const hint = expiryHint(g);
  return (
    <>
      <PageHeader title={`Bảo lãnh ${g.guaranteeNo}`}
        subtitle={<span className="flex flex-wrap items-center gap-2"><LabelBadge map={guaranteeStatus} status={g.status} dot />{guaranteeType[g.guaranteeType]} · {guaranteeDirection[g.direction]}{hint && <Badge tone={hint.tone}>{hint.text}</Badge>}</span>}
        actions={canManage && active && <>
          {!overdue && !(bid && g.tenderStatus !== 'WON' && tenderClosed) && <Button variant="secondary" icon={<CalendarPlus className="h-4 w-4" />} onClick={() => setDlg('extend')}>Gia hạn / sửa đổi</Button>}
          <Button variant="secondary" icon={<CheckCircle2 className="h-4 w-4" />} onClick={() => setDlg('release')}>Giải tỏa</Button>
          {!overdue && <Button variant="ghost" icon={<ShieldAlert className="h-4 w-4" />} onClick={() => setDlg('claim')}>{ours ? 'Ghi nhận bị yêu cầu thanh toán' : 'Yêu cầu ngân hàng thanh toán'}</Button>}
          {overdue && <Button variant="ghost" icon={<TimerOff className="h-4 w-4" />} onClick={() => setDlg('expire')}>Đánh dấu hết hạn</Button>}
        </>} />
      {overdue && (
        <Alert tone="danger" className="mb-4">
          Bảo lãnh đã hết hạn ngày {fmtDate(g.expiryDate)} nhưng chưa đóng. {ours
            ? 'Nếu chủ đầu tư đã trả lại thư bảo lãnh, bấm Giải tỏa; nếu không, Đánh dấu hết hạn.'
            : 'Không gia hạn hay yêu cầu ngân hàng thanh toán được nữa. Nếu hợp đồng còn nghĩa vụ, yêu cầu đối tác phát hành bảo lãnh mới.'}
        </Alert>
      )}
      {active && tenderClosed && (
        <Alert tone="warning" className="mb-4">
          Gói thầu {g.tenderPackageCode} đã {g.tenderStatus === 'WON' ? 'trúng thầu' : g.tenderStatus === 'LOST' ? 'có kết quả (không trúng)' : 'hủy'}: nhận lại thư bảo lãnh dự thầu từ bên mời thầu rồi bấm Giải tỏa.
          {g.tenderStatus === 'WON' && ' Bảo lãnh thực hiện hợp đồng ghi trong hợp đồng chủ đầu tư.'}
        </Alert>
      )}
      {active && !overdue && hint && !tenderClosed && (
        <Alert tone="warning" className="mb-4">
          {bid ? 'Bảo lãnh dự thầu sắp hết hạn: nếu bên mời thầu kéo dài thời gian đánh giá, gia hạn bảo lãnh tại ngân hàng theo yêu cầu của họ.'
            : ours ? 'Bảo lãnh của công ty sắp hết hạn: liên hệ chủ đầu tư để nhận lại thư bảo lãnh (giải tỏa) hoặc gia hạn tại ngân hàng nếu hợp đồng còn yêu cầu.'
            : `Bảo lãnh của ${g.partnerName} sắp hết hạn: yêu cầu đối tác gia hạn; nếu phải yêu cầu ngân hàng thanh toán thì cần gửi trước ngày ${fmtDate(g.expiryDate)}.`}
        </Alert>
      )}
      {!active && g.statusDate && (
        <Alert tone="info" className="mb-4">{closedVerb[g.status] ?? guaranteeStatus[g.status]?.label} ngày {fmtDate(g.statusDate)}{g.statusNote ? `: ${g.statusNote}` : '.'}</Alert>
      )}
      <Card className="mb-4"><CardBody>
        <dl className="grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
          {bid
            ? <Info label="Gói thầu"><Link to={`/tenders/${g.tenderPackageId}`} className="text-primary underline">{g.tenderPackageCode}</Link><span className="block text-xs text-ink-muted">{g.tenderPackageName}</span></Info>
            : <Info label="Hợp đồng"><Link to={`/contracts/${g.contractId}?tab=guarantees`} className="text-primary underline">{g.contractNo}</Link><span className="block text-xs text-ink-muted">{g.contractName}</span></Info>}
          <Info label={bid ? 'Bên mời thầu' : ours ? 'Bên nhận bảo lãnh' : 'Bên được bảo lãnh'}>{g.partnerName ?? '—'}</Info>
          <Info label="Dự án">{g.projectId != null
            ? <><Link to={`/projects/${g.projectId}`} className="text-primary underline">{g.projectCode}</Link><span className="block text-xs text-ink-muted">{g.projectName}</span></>
            : '—'}</Info>
          <Info label="Ngân hàng phát hành">{g.issuingBank}</Info>
          <Info label="Giá trị"><span className="font-semibold tabular-nums">{fmtMoney(g.amount)}</span></Info>
          <Info label="Ngày phát hành">{fmtDate(g.issueDate)}</Info>
          <Info label="Ngày hết hạn">{fmtDate(g.expiryDate)}</Info>
          <Info label="Số lần sửa đổi">{g.extensionCount}</Info>
        </dl>
      </CardBody></Card>
      <Card>
        <CardHeader title="Lịch sử sửa đổi" subtitle="Mỗi lần gia hạn hoặc đổi giá trị theo văn bản của ngân hàng; không sửa, không xóa." />
        {extensions.length === 0 ? <CardBody><p className="text-sm text-ink-muted">Chưa có sửa đổi.</p></CardBody> : (
          <ul className="divide-y divide-line">{extensions.map(x => (
            <li key={x.id} className="px-4 py-3 text-sm sm:px-6">
              <p className="font-medium">{x.amendmentNo ?? 'Sửa đổi'} · ngày {fmtDate(x.amendmentDate)}</p>
              <p className="text-ink-muted">
                {x.newExpiryDate !== x.oldExpiryDate && <>Hết hạn {fmtDate(x.oldExpiryDate)} → <span className="text-ink">{fmtDate(x.newExpiryDate)}</span>. </>}
                {x.newAmount !== x.oldAmount && <>Giá trị <span className="tabular-nums">{fmtMoney(x.oldAmount)}</span> → <span className="tabular-nums text-ink">{fmtMoney(x.newAmount)}</span>. </>}
                {x.note}
              </p>
              <p className="text-xs text-ink-muted">{x.createdByName} · {fmtDateTime(x.createdAt)}</p>
            </li>
          ))}</ul>
        )}
      </Card>
      <ExtendDialog g={g} open={dlg === 'extend'} onClose={() => setDlg(null)} onSaved={set} />
      <ConfirmDialog open={dlg === 'release'} onClose={() => setDlg(null)} title="Giải tỏa bảo lãnh" confirmLabel="Giải tỏa" requireReason={false} reasonLabel="Ghi chú"
        message={ours ? 'Chủ đầu tư đã trả lại thư bảo lãnh / đồng ý giải tỏa. Bảo lãnh chuyển sang Đã giải tỏa và không còn được nhắc hạn.'
          : 'Công ty trả lại thư bảo lãnh cho đối tác (đối tác đã hoàn thành nghĩa vụ). Bảo lãnh chuyển sang Đã giải tỏa.'}
        onConfirm={async x => { set(await guaranteeApi.release(id, x || null)); toast.success('Đã giải tỏa bảo lãnh.'); }} />
      <ConfirmDialog open={dlg === 'claim'} onClose={() => setDlg(null)} tone="danger" requireReason reasonLabel="Lý do"
        title={ours ? 'Ghi nhận bảo lãnh bị yêu cầu thanh toán' : 'Yêu cầu ngân hàng thanh toán bảo lãnh'}
        confirmLabel="Ghi nhận"
        message={ours ? `Chủ đầu tư đã yêu cầu ngân hàng thanh toán ${fmtMoney(g.amount)} theo bảo lãnh này. Ghi rõ lý do để theo dõi.`
          : `Ghi nhận công ty đã gửi yêu cầu ngân hàng thanh toán bảo lãnh ${fmtMoney(g.amount)} (đối tác vi phạm nghĩa vụ). Việc gửi văn bản cho ngân hàng làm ngoài hệ thống, trước ngày ${fmtDate(g.expiryDate)}.`}
        onConfirm={async x => { set(await guaranteeApi.claim(id, x)); toast.success('Đã ghi nhận.'); }} />
      <ConfirmDialog open={dlg === 'expire'} onClose={() => setDlg(null)} title="Đánh dấu hết hạn" confirmLabel="Đánh dấu hết hạn" requireReason={false} reasonLabel="Ghi chú"
        message="Bảo lãnh đã quá ngày hết hạn mà không giải tỏa hay yêu cầu thanh toán. Đánh dấu Hết hạn để không còn nhắc."
        onConfirm={async x => { set(await guaranteeApi.expire(id, x || null)); toast.success('Đã đánh dấu hết hạn.'); }} />
    </>
  );
}


// ------------------------------------------------------------------ bid bonds of a tender package
const emptyBond = (): BidBondForm => ({ issuingBank: '', guaranteeNo: '', amount: '', issueDate: today(), expiryDate: '' });

/** Bid bonds (bảo lãnh dự thầu) of one tender package: listed from the guarantee register, recorded here, released from the register. */
export function TenderBidBondsCard({ tender }: { tender: { id: number; status: string; bidSecurityAmount: number; submissionDeadline: string | null } }) {
  const canManage = useCan(P.tnd.manage);
  const qc = useQueryClient();
  const nav = useNavigate();
  const key = ['guarantees', 'tender', tender.id];
  const q = useQuery({ queryKey: key, queryFn: () => guaranteeApi.list({ tenderPackageId: tender.id, pageSize: 50, sort: 'expiryDate' }) });
  const [open, setOpen] = useState(false);
  const [f, setF] = useState<BidBondForm>(emptyBond);
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  const closed = CLOSED_TENDER.includes(tender.status);
  const items = q.data?.items ?? [];
  const activeLeft = items.filter(g => g.status === 'ACTIVE').length;
  const set = (p: Partial<BidBondForm>) => { setF(x => ({ ...x, ...p })); setErrs(e => Object.fromEntries(Object.entries(e).filter(([k]) => !(k in p) && k !== '_'))); };
  const close = () => { if (!busy) { setF(emptyBond()); setErrs({}); setOpen(false); } };
  const save = async () => {
    const fe = bidBondErrors(f, tender, today());
    setErrs(fe);
    if (Object.keys(fe).length) return;
    setBusy(true);
    try {
      const d = await tenderApi.addBidBond(tender.id, {
        issuingBank: f.issuingBank.trim(), guaranteeNo: f.guaranteeNo.trim(), amount: f.amount.trim() ? parseNumber(f.amount) : null,
        issueDate: f.issueDate || null, expiryDate: f.expiryDate || null,
      });
      qc.invalidateQueries({ queryKey: ['guarantees'] });
      toast.success(`Đã ghi nhận bảo lãnh dự thầu ${d.guarantee.guaranteeNo}.`);
      setF(emptyBond()); setOpen(false);
    } catch (e) { if (e instanceof HttpError) setErrs({ ...e.fieldErrors, _: e.message }); else toast.error(e); } finally { setBusy(false); }
  };
  return (
    <Card>
      <CardHeader title="Bảo lãnh dự thầu" subtitle={tender.bidSecurityAmount > 0 ? `Mức bảo đảm yêu cầu ${fmtMoney(tender.bidSecurityAmount)}` : undefined}
        actions={canManage && !closed && <Button size="sm" variant="secondary" icon={<ShieldCheck className="h-4 w-4" />} onClick={() => setOpen(true)}>Thêm</Button>} />
      <CardBody>
        {closed && activeLeft > 0 && (
          <Alert tone="warning" className="mb-3">Gói thầu đã {tender.status === 'CANCELLED' ? 'hủy' : 'có kết quả'}: còn {activeLeft} bảo lãnh dự thầu chưa giải tỏa. Nhận lại thư bảo lãnh từ bên mời thầu rồi giải tỏa trong sổ bảo lãnh.</Alert>
        )}
        {q.isLoading ? <p className="text-sm text-ink-muted">Đang tải…</p> : q.error ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : items.length === 0
          ? <p className="text-sm text-ink-muted">{closed ? 'Không có bảo lãnh dự thầu.' : 'Chưa ghi bảo lãnh dự thầu. Ghi lại khi ngân hàng phát hành để được nhắc hạn và nhớ thu hồi sau khi có kết quả.'}</p>
          : <ul className="divide-y divide-line">{items.map(g => (
            <li key={g.id}>
              <button type="button" onClick={() => nav(`/guarantees/${g.id}`)} className="flex min-h-11 w-full flex-wrap items-center justify-between gap-2 py-2 text-left text-sm hover:bg-surface-muted focus-visible:outline focus-visible:outline-2 focus-visible:outline-primary">
                <span><span className="font-medium text-primary">{g.guaranteeNo}</span><span className="block text-xs text-ink-muted">{g.issuingBank} · hết hạn {fmtDate(g.expiryDate)}</span></span>
                <span className="flex items-center gap-2"><span className="tabular-nums">{fmtMoney(g.amount)}</span><Hint g={g} /><LabelBadge map={guaranteeStatus} status={g.status} /></span>
              </button>
            </li>
          ))}</ul>}
      </CardBody>
      <Modal open={open} onClose={close} size="md" title="Ghi nhận bảo lãnh dự thầu"
        description={`Thư bảo lãnh ngân hàng phát hành cho bên mời thầu. Phải còn hiệu lực sau thời điểm đóng thầu${tender.submissionDeadline ? ` (${fmtDate(tender.submissionDeadline)})` : ''}.`}
        footer={<><Button variant="secondary" onClick={close} disabled={busy}>Hủy bỏ</Button><Button loading={busy} onClick={save}>Lưu</Button></>}>
        {errs._ && <Alert tone="danger" className="mb-3">{errs._}</Alert>}
        <div className="grid gap-4 sm:grid-cols-2">
          <Field label="Ngân hàng phát hành" required error={errs.issuingBank}><Input value={f.issuingBank} maxLength={150} onChange={e => set({ issuingBank: e.target.value })} /></Field>
          <Field label="Số bảo lãnh" required error={errs.guaranteeNo}><Input value={f.guaranteeNo} maxLength={100} onChange={e => set({ guaranteeNo: e.target.value })} /></Field>
          <Field label="Giá trị" error={errs.amount} hint={tender.bidSecurityAmount > 0 ? `Để trống = ${fmtMoney(tender.bidSecurityAmount)}` : undefined}>
            <Input inputMode="numeric" value={f.amount} onChange={e => set({ amount: e.target.value })} /></Field>
          <Field label="Ngày phát hành" required error={errs.issueDate}><Input type="date" value={f.issueDate} max={today()} onChange={e => set({ issueDate: e.target.value })} /></Field>
          <Field label="Ngày hết hạn" required error={errs.expiryDate}><Input type="date" value={f.expiryDate} min={tender.submissionDeadline?.slice(0, 10) ?? f.issueDate} onChange={e => set({ expiryDate: e.target.value })} /></Field>
        </div>
      </Modal>
    </Card>
  );
}
