import { useState } from 'react';
import { Link, useParams, useSearchParams } from 'react-router-dom';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Award, Ban, Edit3, FileSignature, ShoppingCart, Lock, LockOpen, Send, Square, Trophy, UserPlus, X } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, EmptyState, ErrorState, Field, IconButton, Input, Modal, PageLoader, Tabs, Textarea, cx, toast } from '../../design-system';
import { PageHeader } from '../../components/PageHeader';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { PartnerPicker } from '../../components/PartnerPicker';
import { useCan } from '../../hooks/usePermission';
import { useAuth } from '../../stores/authStore';
import { rfqApi } from '../../services/commercialApi';
import { workflowApi } from '../../services/api';
import { HttpError } from '../../services/http';
import { useCrumb } from '../../stores/breadcrumbStore';
import type { ComparisonDto, ComparisonSupplier, RfqDetail } from '../../types/commercial';
import { P } from '../../types/permissions';
import { InstanceTimeline } from '../../modules/workflow/InstanceTimeline';
import { fmtDate, fmtDateTime, fmtMoney, fmtNumber } from '../../utils/format';
import { awardStatus, invitationStatus, quotationStatus, rfqType } from '../../utils/labels';
import { RfqFormDialog } from './RfqFormDialog';
import { RfqStatusBadge } from './RfqListPage';
import { PoFromAwardDialog } from '../purchasing/PurchaseOrderPages';
import { ContractFromAwardDialog } from '../contracts/ContractPages';
import { DocumentTraceButton } from '../../modules/processCenter/ProcessButtons';

function InviteDialog({ rfq, open, onClose, onSaved }: { rfq: RfqDetail; open: boolean; onClose: () => void; onSaved: (r: RfqDetail) => void }) {
  const [picked, setPicked] = useState<{ id: number; name: string }[]>([]);
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  const invited = new Set(rfq.invitations.map(i => i.partnerId));
  const sub = rfq.rfqType === 'SUBCONTRACT';
  const save = async () => {
    if (!picked.length) { setErr('Chọn ít nhất một nhà cung cấp.'); return; }
    setBusy(true); setErr(undefined);
    try { onSaved(await rfqApi.invite(rfq.id, picked.map(p => p.id))); toast.success(`Đã thêm ${picked.length} nhà cung cấp.`); setPicked([]); onClose(); }
    catch (e) { setErr(e instanceof HttpError ? e.message : String(e)); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} title={sub ? 'Mời thầu phụ' : 'Mời nhà cung cấp'} size="md" description={`Chỉ mời được ${sub ? 'thầu phụ' : 'nhà cung cấp'} đang hoạt động, hồ sơ đã phê duyệt và có email nhận lời mời.`}
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Mời</Button></>}>
      {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
      <Field label={sub ? 'Tìm thầu phụ' : 'Tìm nhà cung cấp'}><PartnerPicker role={sub ? 'SUBCONTRACTOR' : 'SUPPLIER'} value={null} onChange={(id, name) => {
        if (id && name && !invited.has(id) && !picked.some(p => p.id === id)) setPicked(ps => [...ps, { id, name }]);
      }} /></Field>
      <ul className="mt-3 space-y-2">{picked.map(p => (
        <li key={p.id} className="flex items-center justify-between rounded-lg bg-slate-50 px-3 py-2 text-sm">{p.name}
          <IconButton label={`Bỏ ${p.name}`} onClick={() => setPicked(ps => ps.filter(x => x.id !== p.id))}><X className="h-4 w-4" /></IconButton></li>))}</ul>
    </Modal>
  );
}

function EvaluateDialog({ rfqId, s, onClose, onSaved }: { rfqId: number; s: ComparisonSupplier | null; onClose: () => void; onSaved: (c: ComparisonDto) => void }) {
  const keys = [['capabilityScore', 'Năng lực (15%)'], ['experienceScore', 'Kinh nghiệm (10%)'], ['scheduleScore', 'Tiến độ giao hàng (15%)'], ['qualityScore', 'Chất lượng (10%)'], ['historyScore', 'Lịch sử hợp tác (10%)']] as const;
  const [f, setF] = useState<Record<string, string>>({});
  const [note, setNote] = useState('');
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  const save = async () => {
    if (!s) return;
    setBusy(true); setErrs({});
    try {
      const n = (k: string) => Number(f[k] ?? 0);
      onSaved(await rfqApi.evaluate(rfqId, { quotationId: s.quotationId, capabilityScore: n('capabilityScore'), experienceScore: n('experienceScore'), scheduleScore: n('scheduleScore'), qualityScore: n('qualityScore'), historyScore: n('historyScore'), note: note.trim() || null }));
      toast.success('Đã lưu chấm điểm.'); setF({}); setNote(''); onClose();
    } catch (e) { if (e instanceof HttpError) setErrs({ ...e.fieldErrors, _: e.message }); else toast.error(e); } finally { setBusy(false); }
  };
  return (
    <Modal open={!!s} onClose={onClose} size="md" title={`Chấm điểm ${s?.partnerName ?? ''}`} description={`Điểm giá (40%) do hệ thống tính: ${s ? fmtNumber(s.priceScore) : ''}/100. Các tiêu chí khác chấm 0–100.`}
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu</Button></>}>
      {errs._ && <Alert tone="danger" className="mb-3">{errs._}</Alert>}
      <div className="grid gap-4 sm:grid-cols-2">
        {keys.map(([k, l]) => <Field key={k} label={l} error={errs[k]}><Input type="number" min={0} max={100} value={f[k] ?? ''} onChange={e => setF({ ...f, [k]: e.target.value })} /></Field>)}
        <Field label="Nhận xét" className="sm:col-span-2"><Textarea value={note} onChange={e => setNote(e.target.value)} /></Field>
      </div>
    </Modal>
  );
}

function Comparison({ rfq, onAwarded }: { rfq: RfqDetail; onAwarded: (r: RfqDetail) => void }) {
  const qc = useQueryClient();
  const canManage = useCan(P.rfq.manage);
  const q = useQuery({ queryKey: ['rfq-comparison', rfq.id], queryFn: () => rfqApi.comparison(rfq.id) });
  const [evalFor, setEvalFor] = useState<ComparisonSupplier | null>(null);
  const [awardFor, setAwardFor] = useState<ComparisonSupplier | null>(null);
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const c = q.data;
  if (!c.suppliers.length) return <EmptyState title="Không có báo giá hợp lệ" description="Không nhà cung cấp nào gửi báo giá trước hạn." />;
  const canAward = canManage && rfq.status === 'OPENED' && !rfq.awards.some(a => a.status === 'PENDING_APPROVAL' || a.status === 'APPROVED');
  return (
    <div className="space-y-4">
      <Card>
        <CardHeader title="Tổng hợp nhà cung cấp" subtitle="Điểm tổng = Giá 40% + Năng lực 15% + Kinh nghiệm 10% + Tiến độ 15% + Chất lượng 10% + Lịch sử 10%." />
        <div className="overflow-x-auto"><table className="w-full text-left text-sm">
          <caption className="sr-only">So sánh tổng hợp nhà cung cấp</caption>
          <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr>
            <th className="px-4 py-2">Hạng</th><th className="px-4 py-2">Nhà cung cấp</th><th className="px-4 py-2 text-right">Tổng giá trị</th><th className="px-4 py-2 text-right">Giao (ngày)</th>
            <th className="px-4 py-2">Thanh toán / bảo hành</th><th className="px-4 py-2 text-right">Điểm giá</th><th className="px-4 py-2 text-right">Điểm tổng</th><th className="px-4 py-2"><span className="sr-only">Thao tác</span></th></tr></thead>
          <tbody className="divide-y divide-line">{c.suppliers.map(s => (
            <tr key={s.quotationId} className={cx(s.isLowestTotal && 'bg-success-soft/40')}>
              <td className="px-4 py-2">{s.rank != null ? <Badge tone={s.rank === 1 ? 'success' : 'neutral'}>{s.rank === 1 && <Trophy className="h-3.5 w-3.5" aria-hidden />}#{s.rank}</Badge> : '—'}</td>
              <td className="px-4 py-2"><p className="font-medium">{s.partnerName}</p><p className="text-xs text-ink-muted">Bản {s.revisionNo} · {s.quotedLines}/{c.lines.length} dòng · hiệu lực đến {fmtDate(s.validUntil)}</p></td>
              <td className="px-4 py-2 text-right tabular-nums"><p className="whitespace-nowrap font-medium">{fmtMoney(s.totalAmount, c.currencyCode)}</p>{s.isLowestTotal && <Badge tone="success">Thấp nhất</Badge>}</td>
              <td className="px-4 py-2 text-right">{s.deliveryDays ?? '—'}</td>
              <td className="px-4 py-2 text-xs">{s.paymentTerms ?? '—'}{s.warrantyMonths != null && ` · BH ${s.warrantyMonths} tháng`}</td>
              <td className="px-4 py-2 text-right tabular-nums">{fmtNumber(s.priceScore)}</td>
              <td className="px-4 py-2 text-right tabular-nums">{s.averageScore != null ? <span className="font-semibold">{fmtNumber(s.averageScore)}</span> : <span className="text-xs text-ink-muted">Chưa chấm</span>}{s.evaluations > 0 && <p className="text-xs text-ink-muted">{s.evaluations} người chấm</p>}</td>
              <td className="whitespace-nowrap px-4 py-2 text-right">
                {canManage && rfq.status === 'OPENED' && <Button size="sm" variant="ghost" onClick={() => setEvalFor(s)}>Chấm điểm</Button>}
                {canAward && <Button size="sm" variant="secondary" icon={<Award className="h-4 w-4" />} onClick={() => setAwardFor(s)}>Đề xuất chọn</Button>}
              </td>
            </tr>))}</tbody>
        </table></div>
      </Card>
      <Card>
        <CardHeader title="So sánh đơn giá theo dòng" subtitle="Ô xanh: đơn giá thấp nhất của dòng." />
        <div className="overflow-x-auto"><table className="w-full text-left text-sm">
          <caption className="sr-only">So sánh đơn giá theo dòng hàng</caption>
          <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr>
            <th className="sticky left-0 bg-slate-50 px-4 py-2">Dòng</th><th className="px-4 py-2 text-right">SL</th>
            {c.suppliers.map(s => <th key={s.quotationId} className="min-w-[140px] px-4 py-2 text-right">{s.partnerName}</th>)}</tr></thead>
          <tbody className="divide-y divide-line">{c.lines.map(l => (
            <tr key={l.rfqLineId}>
              <td className="sticky left-0 bg-surface px-4 py-2"><p className="font-medium">{l.lineNo}. {l.description}</p>{l.referencePrice != null && <p className="text-xs text-ink-muted">Giá tham chiếu {fmtMoney(l.referencePrice)}</p>}</td>
              <td className="px-4 py-2 text-right tabular-nums">{fmtNumber(l.quantity)} {l.uomCode}</td>
              {c.suppliers.map(s => {
                const cell = l.cells.find(x => x.quotationId === s.quotationId);
                return <td key={s.quotationId} className={cx('px-4 py-2 text-right tabular-nums', cell?.isLowest && 'bg-success-soft font-semibold text-ink')}>
                  {cell?.unitPrice != null ? <>{fmtMoney(cell.unitPrice, c.currencyCode)}<p className="text-xs font-normal text-ink-muted">{[cell.brandOffered, cell.origin].filter(Boolean).join(' · ')}</p></> : <span className="text-xs text-ink-muted">Không chào</span>}
                </td>;
              })}
            </tr>))}</tbody>
        </table></div>
      </Card>
      <EvaluateDialog rfqId={rfq.id} s={evalFor} onClose={() => setEvalFor(null)} onSaved={d => qc.setQueryData(['rfq-comparison', rfq.id], d)} />
      <ConfirmDialog open={!!awardFor} onClose={() => setAwardFor(null)} title={`Đề xuất chọn ${awardFor?.partnerName ?? ''}`} confirmLabel="Trình duyệt" requireReason reasonLabel="Lý do lựa chọn"
        message={`Giá trị ${awardFor ? fmtMoney(awardFor.totalAmount, c.currencyCode) : ''}. Đề xuất được trình phê duyệt "Chọn nhà cung cấp"; kết quả chỉ có hiệu lực sau khi được duyệt.`}
        onConfirm={async r => { onAwarded(await rfqApi.award(rfq.id, awardFor!.quotationId, r)); toast.success('Đã trình duyệt kết quả chọn nhà cung cấp.'); }} />
    </div>
  );
}

function AwardTimeline({ instanceId }: { instanceId: number }) {
  const q = useQuery({ queryKey: ['wf-instance', instanceId], queryFn: () => workflowApi.instance(instanceId) });
  return q.data ? <InstanceTimeline instance={q.data} /> : q.error ? <ErrorState error={q.error} /> : <PageLoader />;
}

export default function RfqDetailPage() {
  const id = Number(useParams().id);
  const qc = useQueryClient();
  const [sp, setSp] = useSearchParams();
  const canManage = useCan(P.rfq.manage);
  const canOpen = useCan(P.rfq.open);
  const meId = useAuth(s => s.me?.userId);
  const q = useQuery({ queryKey: ['rfq', id], queryFn: () => rfqApi.get(id) });
  const [edit, setEdit] = useState(false);
  const [invite, setInvite] = useState(false);
  const [fromAward, setFromAward] = useState<null | { kind: 'po' | 'ctr'; id: number }>(null);
  const canPo = useCan(P.pur.orderManage);
  const canCtr = useCan(P.ctr.manage);
  const [confirm, setConfirm] = useState<null | 'issue' | 'close' | 'open' | 'cancel'>(null);
  useCrumb(`/rfqs/${id}`, q.data?.rfqNo);
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const r = q.data;
  const set = (d: RfqDetail) => { qc.setQueryData(['rfq', id], d); qc.invalidateQueries({ queryKey: ['rfqs'] }); qc.invalidateQueries({ queryKey: ['rfq-comparison', id] }); };
  const showCompare = r.status === 'OPENED' || r.status === 'AWARDED';
  const tab = sp.get('tab') ?? (showCompare ? 'compare' : 'lines');
  const tabs = [
    { key: 'lines', label: 'Danh mục hàng', count: r.lines.length }, { key: 'vendors', label: 'Nhà cung cấp', count: r.invitations.length },
    { key: 'quotes', label: 'Báo giá', count: r.quotations.filter(x => x.status === 'SUBMITTED').length },
    ...(showCompare ? [{ key: 'compare', label: 'So sánh & chọn' }] : []), ...(r.awards.length ? [{ key: 'award', label: 'Phê duyệt' }] : []),
  ];
  const pastDeadline = new Date(r.deadlineAt) <= new Date();
  const allAnswered = r.invitations.length > 0 && r.invitations.every(i => i.status === 'SUBMITTED' || i.status === 'DECLINED');
  const confirmCfg = {
    issue: { title: 'Gửi lời mời báo giá', msg: `Gửi email mời ${r.invitations.length} nhà cung cấp. Sau khi gửi không sửa được danh mục hàng.`, label: 'Gửi mời', run: () => rfqApi.issue(id) },
    close: { title: 'Đóng nhận báo giá', msg: 'Nhà cung cấp không thể gửi hoặc sửa báo giá sau khi đóng.', label: 'Đóng', run: () => rfqApi.close(id) },
    open: { title: 'Mở niêm phong', msg: 'Mở niêm phong để xem giá của tất cả nhà cung cấp. Thao tác được ghi nhật ký kiểm toán và không thể hoàn tác.', label: 'Mở niêm phong', run: () => rfqApi.open(id) },
    cancel: { title: 'Hủy phiên báo giá', msg: 'Nhà cung cấp được mời sẽ thấy phiên đã hủy.', label: 'Hủy phiên', run: () => Promise.reject() },
  } as const;
  return (
    <>
      <PageHeader title={r.title} meta={<><Badge>{r.rfqNo}</Badge><RfqStatusBadge status={r.status} /><Badge tone="neutral">{rfqType[r.rfqType] ?? r.rfqType}</Badge></>}
        subtitle={<>Dự án <Link to={`/projects/${r.projectId}`} className="font-medium text-primary hover:underline">{r.projectCode} – {r.projectName}</Link> · Hạn nộp {fmtDateTime(r.deadlineAt)}
          {r.purchaseRequestId && <> · Từ đề nghị <Link to={`/purchase-requests/${r.purchaseRequestId}`} className="font-medium text-primary hover:underline">{r.prNo}</Link></>}
          {r.workPackageId && <> · Gói thầu phụ <Link to={`/work-packages/${r.workPackageId}`} className="font-medium text-primary hover:underline">{r.workPackageCode}</Link></>}</>}
        actions={<><DocumentTraceButton type="RFQ" id={id} />{<>
          {canManage && r.status === 'DRAFT' && <><Button variant="secondary" icon={<Edit3 className="h-4 w-4" />} onClick={() => setEdit(true)}>Sửa</Button>
            <Button icon={<Send className="h-4 w-4" />} disabled={!r.invitations.length} onClick={() => setConfirm('issue')}>Gửi mời</Button></>}
          {canManage && r.status === 'OPEN' && <Button variant="secondary" icon={<Square className="h-4 w-4" />} disabled={!pastDeadline && !allAnswered} title={!pastDeadline && !allAnswered ? 'Chỉ đóng khi đã qua hạn hoặc mọi NCC đã phản hồi' : undefined} onClick={() => setConfirm('close')}>Đóng nhận báo giá</Button>}
          {canOpen && r.createdBy !== meId && (r.status === 'CLOSED' || (r.status === 'OPEN' && pastDeadline)) && <Button icon={<LockOpen className="h-4 w-4" />} onClick={() => setConfirm('open')}>Mở niêm phong</Button>}
          {canManage && ['DRAFT', 'OPEN', 'CLOSED', 'OPENED'].includes(r.status) && <Button variant="ghost" icon={<Ban className="h-4 w-4" />} onClick={() => setConfirm('cancel')}>Hủy phiên</Button>}
        </>}</>} />
      {!r.pricesVisible && r.status !== 'DRAFT' && r.status !== 'CANCELLED' && (
        <Alert tone="info" className="mb-4"><span className="inline-flex items-center gap-1.5"><Lock className="h-4 w-4" aria-hidden />Giá đang được niêm phong. Bạn chỉ thấy ai đã nộp, lúc nào – không thấy số tiền cho đến khi mở niêm phong.</span></Alert>
      )}
      {canOpen && r.createdBy === meId && r.status === 'CLOSED' && <Alert tone="info" className="mb-4">Bạn là người lập phiên này nên không tự mở niêm phong (nguyên tắc bốn mắt) – cần người khác có quyền mở niêm phong.</Alert>}
      {r.openedAt && <Alert tone="success" className="mb-4">Mở niêm phong lúc {fmtDateTime(r.openedAt)} bởi {r.openedByName}.</Alert>}
      <Tabs idPrefix="rfq" value={tab} onChange={k => setSp(s => { s.set('tab', k); return s; }, { replace: true })} items={tabs} />
      <div role="tabpanel" id={`rfq-panel-${tab}`} aria-labelledby={`rfq-${tab}`} className="mt-4">
        {tab === 'lines' && (
          <Card>
            {(r.deliveryLocation || r.terms) && <CardBody className="border-b border-line text-sm">{r.deliveryLocation && <p><span className="text-ink-muted">Giao tại:</span> {r.deliveryLocation}</p>}{r.terms && <p className="mt-1 whitespace-pre-line">{r.terms}</p>}</CardBody>}
            <div className="overflow-x-auto"><table className="w-full text-left text-sm">
              <caption className="sr-only">Danh mục hàng</caption>
              <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr><th className="px-4 py-2">#</th><th className="px-4 py-2">Mô tả</th><th className="px-4 py-2">Quy cách</th><th className="px-4 py-2 text-right">Số lượng</th><th className="px-4 py-2">ĐVT</th></tr></thead>
              <tbody className="divide-y divide-line">{r.lines.map(l => (
                <tr key={l.id}><td className="px-4 py-2">{l.lineNo}</td><td className="px-4 py-2">{l.materialId ? <Link to={`/materials/${l.materialId}`} className="hover:text-primary"><span className="font-mono text-xs">{l.materialCode}</span> {l.description}</Link> : l.description}</td>
                  <td className="px-4 py-2">{l.specification ?? '—'}</td><td className="px-4 py-2 text-right tabular-nums">{fmtNumber(l.quantity)}</td><td className="px-4 py-2">{l.uomCode}</td></tr>))}</tbody>
            </table></div>
          </Card>
        )}
        {tab === 'vendors' && (
          <Card>
            <CardHeader title="Nhà cung cấp được mời" actions={canManage && (r.status === 'DRAFT' || r.status === 'OPEN') && <Button size="sm" variant="secondary" icon={<UserPlus className="h-4 w-4" />} onClick={() => setInvite(true)}>Mời thêm</Button>} />
            {r.invitations.length === 0 ? <EmptyState title="Chưa mời nhà cung cấp nào" /> : (
              <ul className="divide-y divide-line">{r.invitations.map(i => (
                <li key={i.id} className="flex flex-wrap items-center gap-3 px-4 py-3">
                  <div className="min-w-0 flex-1"><Link to={`/vendors/${i.partnerId}`} className="font-medium hover:text-primary">{i.partnerName}</Link>
                    <p className="text-xs text-ink-muted">{i.contactEmail} · mời {fmtDateTime(i.invitedAt)}{i.firstViewedAt ? ` · xem ${fmtDateTime(i.firstViewedAt)}` : ''}{i.lastSubmittedAt ? ` · nộp ${fmtDateTime(i.lastSubmittedAt)} (${i.revisions} lần)` : ''}</p></div>
                  <Badge tone={invitationStatus[i.status]?.tone}>{invitationStatus[i.status]?.label ?? i.status}</Badge>
                  {canManage && r.status === 'DRAFT' && <IconButton label={`Gỡ ${i.partnerName}`} onClick={() => rfqApi.uninvite(id, i.id).then(set, toast.error)}><X className="h-4 w-4" /></IconButton>}
                </li>))}</ul>
            )}
          </Card>
        )}
        {tab === 'quotes' && (
          <Card>
            {r.quotations.length === 0 ? <EmptyState title="Chưa có báo giá" /> : (
              <div className="overflow-x-auto"><table className="w-full text-left text-sm">
                <caption className="sr-only">Báo giá đã nhận</caption>
                <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr><th className="px-4 py-2">Nhà cung cấp</th><th className="px-4 py-2">Bản</th><th className="px-4 py-2">Thời điểm nộp</th><th className="px-4 py-2 text-right">Tổng giá trị</th><th className="px-4 py-2">Trạng thái</th></tr></thead>
                <tbody className="divide-y divide-line">{r.quotations.map(x => (
                  <tr key={x.id}><td className="px-4 py-2 font-medium">{x.partnerName}</td><td className="px-4 py-2">{x.revisionNo}</td><td className="px-4 py-2">{fmtDateTime(x.submittedAt)}<p className="text-xs text-ink-muted">{x.submittedByName}</p></td>
                    <td className="whitespace-nowrap px-4 py-2 text-right tabular-nums">{x.totalAmount != null ? fmtMoney(x.totalAmount, r.currencyCode) : <span className="inline-flex items-center gap-1 text-ink-muted"><Lock className="h-3.5 w-3.5" aria-hidden />Niêm phong</span>}</td>
                    <td className="px-4 py-2"><Badge tone={quotationStatus[x.status]?.tone}>{quotationStatus[x.status]?.label ?? x.status}</Badge></td></tr>))}</tbody>
              </table></div>
            )}
          </Card>
        )}
        {tab === 'compare' && showCompare && <Comparison rfq={r} onAwarded={d => { set(d); setSp(s => { s.set('tab', 'award'); return s; }, { replace: true }); }} />}
        {tab === 'award' && (
          <div className="space-y-4">{r.awards.map(a => (
            <Card key={a.id}>
              <CardHeader title={<span className="inline-flex items-center gap-2"><Award className="h-5 w-5 text-primary" aria-hidden />{a.partnerName}</span>}
                subtitle={`${fmtMoney(a.awardedAmount, r.currencyCode)} · đề xuất ${fmtDateTime(a.createdAt)}${a.reason ? ` · ${a.reason}` : ''}`}
                actions={<Badge tone={awardStatus[a.status]?.tone}>{awardStatus[a.status]?.label ?? a.status}</Badge>} />
              {a.status === 'APPROVED' && (canPo || canCtr) && (
                <CardBody className="flex flex-wrap items-center gap-2 border-b border-line bg-success-soft">
                  <span className="mr-auto text-sm">Kết quả đã được duyệt. Lập {r.rfqType === 'SUBCONTRACT' ? 'hợp đồng thầu phụ' : 'đơn mua hàng hoặc hợp đồng cung cấp'} theo đúng giá đã chọn.</span>
                  {canPo && r.rfqType !== 'SUBCONTRACT' && <Button size="sm" icon={<ShoppingCart className="h-4 w-4" />} onClick={() => setFromAward({ kind: 'po', id: a.id })}>Tạo đơn mua hàng</Button>}
                  {canCtr && <Button size="sm" variant={r.rfqType === 'SUBCONTRACT' ? 'primary' : 'secondary'} icon={<FileSignature className="h-4 w-4" />} onClick={() => setFromAward({ kind: 'ctr', id: a.id })}>Tạo hợp đồng</Button>}
                </CardBody>)}
              <CardBody>{a.workflowInstanceId ? <AwardTimeline instanceId={a.workflowInstanceId} /> : <EmptyState title="Chưa trình duyệt" />}</CardBody>
            </Card>))}</div>
        )}
      </div>
      <RfqFormDialog open={edit} onClose={() => setEdit(false)} rfq={r} onSaved={set} />
      <InviteDialog rfq={r} open={invite} onClose={() => setInvite(false)} onSaved={set} />
      {fromAward && <PoFromAwardDialog awardId={fromAward.id} open={fromAward.kind === 'po'} onClose={() => setFromAward(null)} />}
      {fromAward && <ContractFromAwardDialog awardId={fromAward.id} open={fromAward.kind === 'ctr'} onClose={() => setFromAward(null)} />}
      {confirm && confirm !== 'cancel' && <ConfirmDialog open onClose={() => setConfirm(null)} title={confirmCfg[confirm].title} message={confirmCfg[confirm].msg} confirmLabel={confirmCfg[confirm].label}
        onConfirm={async () => { const was = confirm; set(await confirmCfg[confirm].run()); toast.success('Đã cập nhật.'); if (was === 'open') setSp(s => { s.set('tab', 'compare'); return s; }, { replace: true }); }} />}
      <ConfirmDialog open={confirm === 'cancel'} onClose={() => setConfirm(null)} title="Hủy phiên báo giá" message={confirmCfg.cancel.msg} confirmLabel="Hủy phiên" tone="danger" requireReason
        onConfirm={async reason => { set(await rfqApi.cancel(id, reason)); toast.success('Đã hủy phiên.'); }} />
    </>
  );
}
