import { useEffect, useMemo, useState } from 'react';
import { useNavigate, useParams } from 'react-router-dom';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query';
import { Clock, Lock, Send, ShieldCheck, ThumbsDown } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, EmptyState, ErrorState, Field, Input, PageLoader, Textarea, toast } from '../../design-system';
import { DataTable, type Column } from '../../components/DataTable';
import { PageHeader } from '../../components/PageHeader';
import { SearchBox } from '../../components/SearchBox';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { useListState } from '../../hooks/useListState';
import { portalApi } from '../../services/commercialApi';
import { portalProcurementApi } from '../../services/procurementApi';
import { HttpError } from '../../services/http';
import { useAuth } from '../../stores/authStore';
import type { PortalRfqDetail, PortalRfqListItem } from '../../types/commercial';
import { fmtDate, fmtDateTime, fmtMoney, fmtNumber, parseNumber } from '../../utils/format';
import { invitationStatus, portalResult, quotationStatus, rfqStatus } from '../../utils/labels';
import { LegalDocsCard, ProfileCard } from '../../modules/vendors/VendorPanels';
import { ChangePasswordForm, SecurityLinkCard } from '../account/MePage';

function Countdown({ deadline }: { deadline: string }) {
  const ms = new Date(deadline).getTime() - Date.now();
  if (ms <= 0) return <Badge tone="danger">Đã hết hạn</Badge>;
  const h = Math.floor(ms / 3_600_000);
  return <Badge tone={h < 24 ? 'warning' : 'info'}><Clock className="h-3.5 w-3.5" aria-hidden />{h >= 48 ? `Còn ${Math.floor(h / 24)} ngày` : `Còn ${h} giờ`}</Badge>;
}

export function PortalRfqListPage() {
  const nav = useNavigate();
  const me = useAuth(s => s.me);
  const { params, update } = useListState();
  const q = useQuery({ queryKey: ['portal-rfqs', params], queryFn: () => portalApi.rfqs(params), placeholderData: keepPreviousData });
  const columns: Column<PortalRfqListItem>[] = [
    { key: 'no', header: 'Số', cell: r => <span className="font-medium text-primary">{r.rfqNo}</span> },
    { key: 'title', header: 'Yêu cầu', cell: r => <div className="max-w-md"><p className="truncate font-medium">{r.title}</p><p className="truncate text-xs text-ink-muted">{r.companyName} · {r.projectName}</p></div> },
    { key: 'deadline', header: 'Hạn nộp', cell: r => <div><p>{fmtDateTime(r.deadlineAt)}</p>{r.rfqStatus === 'OPEN' && <Countdown deadline={r.deadlineAt} />}</div> },
    { key: 'mine', header: 'Báo giá của tôi', align: 'right', cell: r => r.myTotal != null ? <div><p>{fmtMoney(r.myTotal)}</p><p className="text-xs text-ink-muted">{fmtDateTime(r.lastSubmittedAt)}</p></div> : '—' },
    { key: 'status', header: 'Trạng thái', cell: r => <div className="flex flex-col items-start gap-1"><Badge tone={rfqStatus[r.rfqStatus]?.tone}>{r.rfqStatus === 'OPEN' ? 'Đang nhận báo giá' : r.rfqStatus === 'AWARDED' ? 'Đã có kết quả' : rfqStatus[r.rfqStatus]?.label}</Badge><Badge tone={invitationStatus[r.invitationStatus]?.tone}>{invitationStatus[r.invitationStatus]?.label}</Badge></div> },
  ];
  return (
    <>
      <PageHeader title={`Xin chào, ${me?.fullName ?? ''}`} subtitle="Các yêu cầu báo giá bạn được mời. Báo giá của bạn được niêm phong – bên mua chỉ mở sau hạn nộp và không đơn vị nào khác xem được." />
      <Card>
        <div className="border-b border-line p-4"><SearchBox value={(params.search as string) ?? ''} onChange={v => update({ search: v })} placeholder="Tìm theo số, tiêu đề…" label="Tìm yêu cầu báo giá" /></div>
        <DataTable caption="Yêu cầu báo giá được mời" columns={columns} data={q.data} loading={q.isFetching} error={q.error} onRetry={() => q.refetch()} rowKey={r => r.id}
          onRowClick={r => nav(`/portal/rfqs/${r.id}`)} onPage={p => update({ page: p }, false)} onPageSize={s => update({ pageSize: s })}
          empty={<EmptyState title="Chưa có lời mời báo giá" description="Khi bên mua mời, yêu cầu sẽ xuất hiện tại đây và bạn nhận email thông báo." />}
          mobileCard={r => (
            <div>
              <div className="flex justify-between gap-2"><p className="truncate font-medium">{r.title}</p>{r.rfqStatus === 'OPEN' && <Countdown deadline={r.deadlineAt} />}</div>
              <p className="text-xs text-ink-muted">{r.rfqNo} · {r.companyName} · hạn {fmtDateTime(r.deadlineAt)}</p>
              <p className="mt-1 text-xs"><Badge tone={invitationStatus[r.invitationStatus]?.tone}>{invitationStatus[r.invitationStatus]?.label}</Badge>{r.myTotal != null && <span className="ml-2 tabular-nums">{fmtMoney(r.myTotal)}</span>}</p>
            </div>
          )} />
      </Card>
    </>
  );
}

interface LineState { unitPrice: string; vatRate: string; brandOffered: string; origin: string; deliveryDays: string; note: string }

function QuotationForm({ rfq, onSubmitted }: { rfq: PortalRfqDetail; onSubmitted: (d: PortalRfqDetail) => void }) {
  const last = rfq.myQuotations.find(q => q.status === 'SUBMITTED');
  const [head, setHead] = useState({ validUntil: '', deliveryDays: '', paymentTerms: '', warrantyMonths: '', shippingCost: '0', otherCost: '0', discountAmount: '0', note: '' });
  const [lines, setLines] = useState<Record<number, LineState>>({});
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [confirm, setConfirm] = useState(false);
  useEffect(() => {
    // Start a revision from the previous submission so the supplier only changes what differs.
    setHead({
      validUntil: last?.validUntil ?? '', deliveryDays: last?.deliveryDays?.toString() ?? '', paymentTerms: last?.paymentTerms ?? '', warrantyMonths: last?.warrantyMonths?.toString() ?? '',
      shippingCost: String(last?.shippingCost ?? 0), otherCost: String(last?.otherCost ?? 0), discountAmount: String(last?.discountAmount ?? 0), note: last?.note ?? '',
    });
    setLines(Object.fromEntries(rfq.lines.map(l => {
      const p = last?.lines.find(x => x.rfqLineId === l.id);
      return [l.id, { unitPrice: p ? String(p.unitPrice) : '', vatRate: String(p?.vatRate ?? 10), brandOffered: p?.brandOffered ?? '', origin: p?.origin ?? '', deliveryDays: p?.deliveryDays?.toString() ?? '', note: p?.note ?? '' }];
    })));
  }, [rfq, last]);
  const totals = useMemo(() => {
    let sub = 0, vat = 0;
    for (const l of rfq.lines) {
      const s = lines[l.id]; const p = s ? parseNumber(s.unitPrice) : null;
      if (p == null) continue;
      const amt = p * l.quantity; sub += amt; vat += amt * (parseNumber(s.vatRate) ?? 0) / 100;
    }
    const total = sub + vat + (parseNumber(head.shippingCost) ?? 0) + (parseNumber(head.otherCost) ?? 0) - (parseNumber(head.discountAmount) ?? 0);
    return { sub, vat, total };
  }, [lines, head, rfq.lines]);
  const set = (id: number, patch: Partial<LineState>) => setLines(s => ({ ...s, [id]: { ...s[id], ...patch } }));

  const build = () => ({
    validUntil: head.validUntil || null, deliveryDays: head.deliveryDays ? Number(head.deliveryDays) : null, paymentTerms: head.paymentTerms.trim() || null,
    warrantyMonths: head.warrantyMonths ? Number(head.warrantyMonths) : null, shippingCost: parseNumber(head.shippingCost) ?? 0, otherCost: parseNumber(head.otherCost) ?? 0,
    discountAmount: parseNumber(head.discountAmount) ?? 0, note: head.note.trim() || null,
    lines: rfq.lines.filter(l => parseNumber(lines[l.id]?.unitPrice ?? '') != null).map(l => {
      const s = lines[l.id];
      return { rfqLineId: l.id, unitPrice: parseNumber(s.unitPrice)!, vatRate: parseNumber(s.vatRate) ?? 0, brandOffered: s.brandOffered.trim() || null, origin: s.origin.trim() || null, deliveryDays: s.deliveryDays ? Number(s.deliveryDays) : null, note: s.note.trim() || null };
    }),
  });
  const check = () => {
    const b = build();
    if (!b.lines.length) { setErrs({ _: 'Nhập đơn giá cho ít nhất một dòng hàng.' }); return; }
    setErrs({}); setConfirm(true);
  };
  return (
    <Card>
      <CardHeader title={last ? `Gửi báo giá điều chỉnh (bản ${last.revisionNo + 1})` : 'Gửi báo giá'} subtitle="Thành tiền do hệ thống tính từ số lượng yêu cầu. Bỏ trống đơn giá nếu không chào dòng đó. Mỗi lần gửi tạo bản mới; bản cũ được lưu lại." />
      <CardBody className="space-y-4">
        {errs._ && <Alert tone="danger">{errs._}</Alert>}
        <div className="overflow-x-auto"><table className="w-full min-w-[860px] text-left text-sm">
          <caption className="sr-only">Đơn giá chào theo dòng hàng</caption>
          <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr><th className="px-3 py-2">Dòng hàng</th><th className="px-3 py-2 text-right">SL</th><th className="px-3 py-2">Đơn giá</th><th className="px-3 py-2">VAT %</th><th className="px-3 py-2">Nhãn hiệu</th><th className="px-3 py-2">Xuất xứ</th><th className="px-3 py-2 text-right">Thành tiền</th></tr></thead>
          <tbody className="divide-y divide-line">{rfq.lines.map((l, i) => {
            const s = lines[l.id]; const p = s ? parseNumber(s.unitPrice) : null;
            return (
              <tr key={l.id} className="align-top">
                <td className="px-3 py-2"><p className="font-medium">{l.lineNo}. {l.description}</p>{l.specification && <p className="text-xs text-ink-muted">{l.specification}</p>}</td>
                <td className="whitespace-nowrap px-3 py-2 text-right tabular-nums">{fmtNumber(l.quantity)} {l.uomCode}</td>
                <td className="px-3 py-2"><Input aria-label={`Đơn giá dòng ${l.lineNo}`} inputMode="decimal" className="w-36" value={s?.unitPrice ?? ''} invalid={!!errs[`lines[${i}].unitPrice`]} onChange={e => set(l.id, { unitPrice: e.target.value })} /></td>
                <td className="px-3 py-2"><Input aria-label={`VAT dòng ${l.lineNo}`} inputMode="decimal" className="w-20" value={s?.vatRate ?? ''} onChange={e => set(l.id, { vatRate: e.target.value })} /></td>
                <td className="px-3 py-2"><Input aria-label={`Nhãn hiệu dòng ${l.lineNo}`} className="w-32" value={s?.brandOffered ?? ''} onChange={e => set(l.id, { brandOffered: e.target.value })} /></td>
                <td className="px-3 py-2"><Input aria-label={`Xuất xứ dòng ${l.lineNo}`} className="w-28" value={s?.origin ?? ''} onChange={e => set(l.id, { origin: e.target.value })} /></td>
                <td className="whitespace-nowrap px-3 py-2 text-right tabular-nums">{p != null ? fmtMoney(p * l.quantity, rfq.currencyCode) : '—'}</td>
              </tr>);
          })}</tbody>
        </table></div>
        <div className="grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
          <Field label="Hiệu lực báo giá đến" error={errs.validUntil}><Input type="date" value={head.validUntil} onChange={e => setHead({ ...head, validUntil: e.target.value })} /></Field>
          <Field label="Thời gian giao (ngày)" error={errs.deliveryDays}><Input inputMode="numeric" value={head.deliveryDays} onChange={e => setHead({ ...head, deliveryDays: e.target.value })} /></Field>
          <Field label="Bảo hành (tháng)" error={errs.warrantyMonths}><Input inputMode="numeric" value={head.warrantyMonths} onChange={e => setHead({ ...head, warrantyMonths: e.target.value })} /></Field>
          <Field label="Điều kiện thanh toán" error={errs.paymentTerms}><Input value={head.paymentTerms} onChange={e => setHead({ ...head, paymentTerms: e.target.value })} /></Field>
          <Field label="Phí vận chuyển" error={errs.shippingCost}><Input inputMode="decimal" value={head.shippingCost} onChange={e => setHead({ ...head, shippingCost: e.target.value })} /></Field>
          <Field label="Chi phí khác" error={errs.otherCost}><Input inputMode="decimal" value={head.otherCost} onChange={e => setHead({ ...head, otherCost: e.target.value })} /></Field>
          <Field label="Chiết khấu" error={errs.discountAmount}><Input inputMode="decimal" value={head.discountAmount} onChange={e => setHead({ ...head, discountAmount: e.target.value })} /></Field>
          <Field label="Ghi chú" className="sm:col-span-2 lg:col-span-4" error={errs.note}><Textarea value={head.note} onChange={e => setHead({ ...head, note: e.target.value })} /></Field>
        </div>
        <dl className="ml-auto grid max-w-sm grid-cols-2 gap-1 text-sm">
          <dt className="text-ink-muted">Cộng tiền hàng</dt><dd className="text-right tabular-nums">{fmtMoney(totals.sub, rfq.currencyCode)}</dd>
          <dt className="text-ink-muted">Thuế VAT</dt><dd className="text-right tabular-nums">{fmtMoney(totals.vat, rfq.currencyCode)}</dd>
          <dt className="font-semibold">Tổng (ước tính)</dt><dd className="text-right font-semibold tabular-nums">{fmtMoney(totals.total, rfq.currencyCode)}</dd>
        </dl>
        <div className="flex justify-end"><Button icon={<Send className="h-4 w-4" />} onClick={check}>Gửi báo giá</Button></div>
      </CardBody>
      <ConfirmDialog open={confirm} onClose={() => setConfirm(false)} title="Xác nhận gửi báo giá" confirmLabel="Gửi"
        message={`Tổng ước tính ${fmtMoney(totals.total, rfq.currencyCode)}. Báo giá được niêm phong đến khi bên mua mở thầu sau ${fmtDateTime(rfq.deadlineAt)}.`}
        onConfirm={async () => {
          try { onSubmitted(await portalApi.submit(rfq.id, build())); toast.success('Đã gửi báo giá.'); }
          catch (e) { if (e instanceof HttpError) setErrs({ ...e.fieldErrors, _: e.message }); throw e; }
        }} />
    </Card>
  );
}

export function PortalRfqDetailPage() {
  const id = Number(useParams().id);
  const qc = useQueryClient();
  const q = useQuery({ queryKey: ['portal-rfq', id], queryFn: () => portalApi.rfq(id) });
  const [decline, setDecline] = useState(false);
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const r = q.data;
  const set = (d: PortalRfqDetail) => { qc.setQueryData(['portal-rfq', id], d); qc.invalidateQueries({ queryKey: ['portal-rfqs'] }); };
  const res = r.result ? portalResult[r.result] : null;
  return (
    <>
      <PageHeader title={r.title} subtitle={`${r.companyName} · ${r.projectName}`}
        meta={<><Badge>{r.rfqNo}</Badge><Badge tone={invitationStatus[r.invitationStatus]?.tone}>{invitationStatus[r.invitationStatus]?.label}</Badge>{r.rfqStatus === 'OPEN' && <Countdown deadline={r.deadlineAt} />}{res && <Badge tone={res.tone}>{res.label}</Badge>}</>}
        actions={r.canSubmit && r.invitationStatus !== 'SUBMITTED' && <Button variant="ghost" icon={<ThumbsDown className="h-4 w-4" />} onClick={() => setDecline(true)}>Từ chối tham gia</Button>} />
      <Alert tone="info" className="mb-4"><span className="inline-flex items-start gap-1.5"><ShieldCheck className="mt-0.5 h-4 w-4 shrink-0" aria-hidden />Bạn chỉ thấy báo giá của chính mình. Giá của các nhà cung cấp khác không bao giờ hiển thị trên cổng.</span></Alert>
      {!r.canSubmit && r.rfqStatus !== 'AWARDED' && r.rfqStatus !== 'CANCELLED' && r.invitationStatus !== 'DECLINED' && <Alert tone="warning" className="mb-4">Đã hết hạn nộp – không thể gửi hoặc sửa báo giá.</Alert>}
      <div className="grid gap-4 lg:grid-cols-3">
        <Card className="lg:col-span-1">
          <CardHeader title="Thông tin yêu cầu" />
          <CardBody><dl className="space-y-3 text-sm">
            <div><dt className="text-ink-muted">Hạn nộp</dt><dd className="font-medium">{fmtDateTime(r.deadlineAt)}</dd></div>
            <div><dt className="text-ink-muted">Địa điểm giao</dt><dd>{r.deliveryLocation ?? '—'}</dd></div>
            <div><dt className="text-ink-muted">Tiền tệ</dt><dd>{r.currencyCode}</dd></div>
            {r.terms && <div><dt className="text-ink-muted">Điều kiện</dt><dd className="whitespace-pre-line">{r.terms}</dd></div>}
          </dl></CardBody>
        </Card>
        <Card className="lg:col-span-2">
          <CardHeader title="Báo giá đã gửi" subtitle={<span className="inline-flex items-center gap-1"><Lock className="h-3.5 w-3.5" aria-hidden />Chỉ bạn và bên mua (sau khi mở thầu) xem được.</span>} />
          {r.myQuotations.length === 0 ? <EmptyState title="Chưa gửi báo giá" /> : (
            <ul className="divide-y divide-line">{r.myQuotations.map(x => (
              <li key={x.id} className="flex flex-wrap items-center gap-3 px-4 py-3 text-sm">
                <div className="min-w-0 flex-1"><p className="font-medium">Bản {x.revisionNo} · {fmtDateTime(x.submittedAt)}</p>
                  <p className="text-xs text-ink-muted">{x.submittedByName} · {x.lines.length} dòng{x.deliveryDays != null ? ` · giao ${x.deliveryDays} ngày` : ''}{x.validUntil ? ` · hiệu lực đến ${fmtDate(x.validUntil)}` : ''}</p></div>
                <span className="font-semibold tabular-nums">{fmtMoney(x.totalAmount, r.currencyCode)}</span>
                <Badge tone={quotationStatus[x.status]?.tone}>{quotationStatus[x.status]?.label ?? x.status}</Badge>
              </li>))}</ul>
          )}
        </Card>
        <div className="lg:col-span-3">{r.canSubmit ? <QuotationForm rfq={r} onSubmitted={set} /> : (
          <Card><CardHeader title="Danh mục hàng" /><ul className="divide-y divide-line">{r.lines.map(l => (
            <li key={l.id} className="flex justify-between gap-3 px-4 py-2 text-sm"><span>{l.lineNo}. {l.description}{l.specification ? ` – ${l.specification}` : ''}</span><span className="tabular-nums">{fmtNumber(l.quantity)} {l.uomCode}</span></li>))}</ul></Card>
        )}</div>
      </div>
      <ConfirmDialog open={decline} onClose={() => setDecline(false)} title="Từ chối tham gia" message="Bạn sẽ không gửi báo giá cho yêu cầu này." confirmLabel="Từ chối" tone="danger"
        onConfirm={async () => { set(await portalApi.decline(id)); toast.success('Đã gửi phản hồi.'); }} />
    </>
  );
}

export function PortalProfilePage() {
  const qc = useQueryClient();
  const q = useQuery({ queryKey: ['portal-profile'], queryFn: portalApi.profile });
  const files = useQuery({ queryKey: ['portal-files', { pageSize: 200 }], queryFn: () => portalProcurementApi.files({ pageSize: 200 }) });
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const v = q.data;
  const set = (d: typeof v) => qc.setQueryData(['portal-profile'], d);
  return (
    <>
      <PageHeader title={v.partnerName} subtitle={`${v.partnerCode}${v.taxCode ? ` · MST ${v.taxCode}` : ''} · Cập nhật hồ sơ năng lực và giấy tờ pháp lý; bên mua xác minh và phê duyệt.`} />
      <div className="grid gap-4 lg:grid-cols-2">
        <ProfileCard v={v} onSave={async i => set(await portalApi.saveProfile(i))} />
        <LegalDocsCard docs={v.legalDocuments} onAdd={async i => set(await portalApi.addLegal(i))}
          attachments={files.data?.items.map(f => ({ id: f.id, label: `${f.title} (${f.fileName})` })) ?? []} />
        <Card className="lg:col-span-2">
          <CardHeader title="Mặt hàng đã đăng ký" subtitle="Bên mua cập nhật danh mục mặt hàng của bạn." />
          {v.materials.length === 0 ? <EmptyState title="Chưa có mặt hàng" /> : (
            <ul className="divide-y divide-line">{v.materials.map(m => <li key={m.id} className="px-4 py-2 text-sm"><span className="font-mono text-xs">{m.materialCode}</span> {m.materialName} <span className="text-ink-muted">({m.baseUomCode})</span></li>)}</ul>
          )}
        </Card>
      </div>
    </>
  );
}

export function PortalAccountPage() {
  const me = useAuth(s => s.me);
  return (
    <>
      <PageHeader title="Tài khoản" subtitle={`${me?.userName} · ${me?.email}`} />
      <Card><CardHeader title="Đổi mật khẩu" /><CardBody><ChangePasswordForm /></CardBody></Card>
      <SecurityLinkCard to="/portal/security" className="mt-4" />
    </>
  );
}
