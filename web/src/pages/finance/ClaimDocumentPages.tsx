import { useLayoutEffect, useState } from 'react';
import { Link, useParams } from 'react-router-dom';
import { useQuery } from '@tanstack/react-query';
import { AlertTriangle, CheckCircle2, CircleAlert, Info as InfoIcon, ListChecks, Paperclip, Plus, Scale, Trash2 } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, EmptyState, ErrorState, Field, Input, Modal, PageLoader, Textarea } from '../../design-system';
import { PageHeader } from '../../components/PageHeader';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { LabelBadge } from '../../components/StatusBadge';
import { StatCard } from '../../components/StatCard';
import { DocumentPicker } from '../../components/EntityPicker';
import { Money } from '../../modules/finance/shared';
import { useFinAction } from '../../modules/finance/hooks';
import { checklistProgress, checklistTickable, invoiceGap, sortIssues } from '../../modules/finance/claimDocuments';
import { claimApi } from '../../services/financeApi';
import { useCrumb } from '../../stores/breadcrumbStore';
import type { ClaimDetail, ClaimDocumentDto, ReconIssue } from '../../types/finance';
import { fmtDate, fmtMoney } from '../../utils/format';
import { acceptanceStatus, claimStatus } from '../../utils/labels';

/** Tick / link the stored document / note of one checklist item. */
function ReceiveDialog({ claim, item, onClose }: { claim: ClaimDetail; item: ClaimDocumentDto | null; onClose: () => void }) {
  const a = useFinAction(onClose);
  const [f, setF] = useState({ received: true, docId: null as number | null, docLabel: null as string | null, note: '' });
  useLayoutEffect(() => {
    if (item) setF({ received: true, docId: item.documentId, docLabel: item.documentNo ? `${item.documentNo} – ${item.documentTitle ?? ''}` : null, note: item.note ?? '' });
    a.setErr(undefined);
  }, [item]); // eslint-disable-line react-hooks/exhaustive-deps
  if (!item) return null;
  const save = () => void a.run(() => claimApi.updateDocument(claim.id, item.id, { isReceived: f.received, documentId: f.docId, note: f.note.trim() || null }), 'Đã cập nhật chứng từ.');
  return (
    <Modal open onClose={onClose} size="sm" title={item.title} description="Đánh dấu đã nhận bản gốc / bản ký và gắn tài liệu đã lưu trong Conbase (nếu có)."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={a.busy} onClick={save}>Lưu</Button></>}>
      {a.err && <Alert tone="danger" className="mb-3">{a.err}</Alert>}
      <div className="space-y-4">
        <label className="flex items-center gap-2 text-sm"><input type="checkbox" className="h-4 w-4" checked={f.received} onChange={e => setF({ ...f, received: e.target.checked })} />Đã nhận chứng từ</label>
        <Field label="Tài liệu lưu trữ" hint="Tìm theo số hoặc tiêu đề tài liệu đã tải lên mục Tài liệu."><DocumentPicker projectId={claim.projectId} value={f.docId} valueLabel={f.docLabel}
          onChange={(id, label) => setF({ ...f, docId: id, docLabel: label })} /></Field>
        <Field label="Ghi chú"><Textarea maxLength={500} value={f.note} onChange={e => setF({ ...f, note: e.target.value })} /></Field>
      </div>
    </Modal>
  );
}

function AddDialog({ claim, open, onClose }: { claim: ClaimDetail; open: boolean; onClose: () => void }) {
  const a = useFinAction(onClose);
  const [f, setF] = useState({ title: '', required: true });
  useLayoutEffect(() => { if (open) { setF({ title: '', required: true }); a.setErr(undefined); } }, [open]); // eslint-disable-line react-hooks/exhaustive-deps
  const save = () => {
    if (!f.title.trim()) return a.setErr('Nhập tên chứng từ.');
    void a.run(() => claimApi.addDocument(claim.id, { title: f.title.trim(), isRequired: f.required }), 'Đã thêm chứng từ vào danh mục.');
  };
  return (
    <Modal open={open} onClose={onClose} size="sm" title="Thêm chứng từ" description="Chứng từ riêng hợp đồng yêu cầu (ví dụ: xác nhận khối lượng của tư vấn giám sát)."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={a.busy} onClick={save}>Thêm</Button></>}>
      {a.err && <Alert tone="danger" className="mb-3">{a.err}</Alert>}
      <div className="space-y-4">
        <Field label="Tên chứng từ" required><Input maxLength={255} value={f.title} onChange={e => setF({ ...f, title: e.target.value })} /></Field>
        <label className="flex items-center gap-2 text-sm"><input type="checkbox" className="h-4 w-4" checked={f.required} onChange={e => setF({ ...f, required: e.target.checked })} />Bắt buộc trước khi trình duyệt</label>
      </div>
    </Modal>
  );
}

/** Document checklist of a payment claim (V045): required items block submission; acceptance minutes and posted invoices are satisfied from Conbase data. */
export function ClaimChecklistCard({ claim, canManage }: { claim: ClaimDetail; canManage: boolean }) {
  const act = useFinAction();
  const [receive, setReceive] = useState<ClaimDocumentDto | null>(null);
  const [adding, setAdding] = useState(false);
  const [removing, setRemoving] = useState<ClaimDocumentDto | null>(null);
  const items = claim.documents ?? [];
  const p = checklistProgress(items);
  const draft = claim.status === 'DRAFT';
  const tickable = canManage && checklistTickable(claim.status);
  const toggleRequired = (i: ClaimDocumentDto) => void act.run(() => claimApi.updateDocument(claim.id, i.id, { isRequired: !i.isRequired, documentId: i.documentId, note: i.note }),
    i.isRequired ? 'Đã chuyển thành không bắt buộc.' : 'Đã chuyển thành bắt buộc.');
  const unreceive = (i: ClaimDocumentDto) => void act.run(() => claimApi.updateDocument(claim.id, i.id, { isReceived: false, documentId: i.documentId, note: i.note }), 'Đã bỏ đánh dấu đã nhận.');
  return (
    <Card>
      <CardHeader title="Chứng từ hồ sơ" subtitle={items.length ? `Đủ ${p.satisfied}/${p.total} chứng từ` : undefined}
        actions={tickable && draft && items.length > 0 && <Button size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />} onClick={() => setAdding(true)}>Thêm chứng từ</Button>} />
      {act.err && <Alert tone="danger" className="mx-4 mt-3">{act.err}</Alert>}
      {items.length === 0 ? (
        <CardBody>
          <EmptyState icon={<ListChecks className="h-6 w-6" />} title="Hồ sơ chưa có danh mục chứng từ" description="Hồ sơ lập trước khi có danh mục chứng từ. Tạo danh mục theo mẫu để theo dõi chứng từ đã nhận."
            action={tickable && <Button size="sm" loading={act.busy} onClick={() => void act.run(() => claimApi.initDocuments(claim.id), 'Đã tạo danh mục chứng từ.')}>Tạo danh mục chứng từ</Button>} />
        </CardBody>
      ) : (
        <>
          {p.missing.length > 0 && <Alert tone="warning" className="mx-4 mt-3">Còn thiếu {p.missing.length} chứng từ bắt buộc: {p.missing.join('; ')}.{draft && ' Hồ sơ chưa trình duyệt được.'}</Alert>}
          <ul className="divide-y divide-line" aria-label="Danh mục chứng từ">
            {items.map(i => (
              <li key={i.id} className="flex flex-col gap-2 px-4 py-3 text-sm sm:flex-row sm:items-start sm:justify-between">
                <div className="flex min-w-0 gap-2">
                  {i.satisfied ? <CheckCircle2 className="mt-0.5 h-4 w-4 shrink-0 text-success" aria-hidden /> : <CircleAlert className={`mt-0.5 h-4 w-4 shrink-0 ${i.isRequired ? 'text-amber-700' : 'text-ink-muted'}`} aria-hidden />}
                  <div className="min-w-0">
                    <p className="font-medium">{i.title} <span className="sr-only">{i.satisfied ? '(đã đủ)' : '(chưa có)'}</span>
                      {i.isRequired && <Badge tone="warning" className="ml-1">Bắt buộc</Badge>}</p>
                    {i.autoSource && <p className="text-xs text-ink-muted">Tự xác nhận: {i.autoSource}</p>}
                    {i.isReceived && <p className="text-xs text-ink-muted">Đã nhận {fmtDate(i.receivedAt)}{i.receivedByName ? ` · ${i.receivedByName}` : ''}</p>}
                    {i.documentId && <p className="text-xs"><Paperclip className="mr-1 inline h-3 w-3" aria-hidden /><Link to={`/documents?search=${encodeURIComponent(i.documentNo ?? '')}`} className="text-primary hover:underline">{i.documentNo}</Link> – {i.documentTitle}</p>}
                    {i.note && <p className="text-xs text-ink-muted">{i.note}</p>}
                  </div>
                </div>
                {tickable && <div className="flex shrink-0 flex-wrap gap-2">
                  {i.isReceived
                    ? <><Button size="sm" variant="secondary" onClick={() => setReceive(i)}>Sửa</Button><Button size="sm" variant="ghost" onClick={() => unreceive(i)}>Bỏ đã nhận</Button></>
                    : i.docType !== 'ACCEPTANCE' && <Button size="sm" variant="secondary" onClick={() => setReceive(i)}>Đã nhận</Button>}
                  {draft && i.docType !== 'ACCEPTANCE' && <Button size="sm" variant="ghost" onClick={() => toggleRequired(i)}>{i.isRequired ? 'Bỏ bắt buộc' : 'Đặt bắt buộc'}</Button>}
                  {draft && i.docType !== 'ACCEPTANCE' && <Button size="sm" variant="ghost" aria-label={`Bỏ ${i.title} khỏi danh mục`} icon={<Trash2 className="h-4 w-4" />} onClick={() => setRemoving(i)} />}
                </div>}
              </li>))}
          </ul>
        </>)}
      <ReceiveDialog claim={claim} item={receive} onClose={() => setReceive(null)} />
      <AddDialog claim={claim} open={adding} onClose={() => setAdding(false)} />
      <ConfirmDialog open={!!removing} title="Bỏ chứng từ khỏi danh mục" tone="danger" confirmLabel="Bỏ" onClose={() => setRemoving(null)}
        message={`Bỏ "${removing?.title}" khỏi danh mục chứng từ của hồ sơ này?`}
        onConfirm={() => claimApi.removeDocument(claim.id, removing!.id).then(() => act.run(async () => null, 'Đã bỏ chứng từ.'))} />
    </Card>
  );
}

const issueTone: Record<ReconIssue['severity'], { tone: 'danger' | 'warning' | 'info'; icon: typeof AlertTriangle; label: string }> = {
  danger: { tone: 'danger', icon: AlertTriangle, label: 'Sai lệch' },
  warning: { tone: 'warning', icon: CircleAlert, label: 'Cần xử lý' },
  info: { tone: 'info', icon: InfoIcon, label: 'Lưu ý' },
};

/** Contract – acceptance – claim – invoice on one screen (V045). */
export function ContractReconciliationPage() {
  const id = Number(useParams().id);
  const q = useQuery({ queryKey: ['contract', id, 'reconciliation'], queryFn: () => claimApi.reconciliation(id) });
  useCrumb(`/contracts/${id}`, q.data?.contractNo);
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const r = q.data;
  const revenue = r.direction === 'REVENUE';
  const { sorted, counts } = sortIssues(r.issues);
  return (
    <>
      <PageHeader title={`Đối chiếu hợp đồng ${r.contractNo}`}
        subtitle={<>{r.contractName} – {r.partnerName} · Dự án <Link to={`/projects/${r.projectId}`} className="text-primary hover:underline">{r.projectCode}</Link></>}
        actions={<Link to={`/contracts/${r.contractId}`} className="text-sm font-medium text-primary hover:underline">Về hợp đồng</Link>} />
      <div className="mb-4 grid gap-3 sm:grid-cols-2 lg:grid-cols-3">
        <StatCard label="Giá trị hợp đồng (gồm phát sinh)" value={<Money v={r.currentValue} />} hint={r.variationValue ? `Phát sinh ${fmtMoney(r.variationValue)}` : undefined} icon={<Scale className="h-5 w-5" />} />
        <StatCard label="Nghiệm thu đã duyệt" value={<Money v={r.acceptedApproved} />} hint={r.acceptedPending ? `Chờ duyệt ${fmtMoney(r.acceptedPending)}` : undefined} icon={<CheckCircle2 className="h-5 w-5" />} tone="success" />
        <StatCard label="Đã đề nghị (trước thuế)" value={<Money v={r.claimed} />} hint={`Được xác nhận ${fmtMoney(r.certified)}`} icon={<ListChecks className="h-5 w-5" />} tone="info" />
        <StatCard label={revenue ? 'Hóa đơn đã xuất (trước thuế)' : 'Hóa đơn đã nhận (trước thuế)'} value={<Money v={r.invoicedSubtotal} />} hint={`VAT ${fmtMoney(r.invoicedVat)}`} icon={<Paperclip className="h-5 w-5" />} tone="info" />
        <StatCard label={revenue ? 'Đã thu' : 'Đã trả'} value={<Money v={r.settled} />} icon={<CheckCircle2 className="h-5 w-5" />} tone={r.settled > 0 ? 'success' : 'primary'} />
      </div>
      <Card className="mb-4">
        <CardHeader title="Kết quả đối chiếu" subtitle={r.issues.length ? `${counts.danger} sai lệch · ${counts.warning} cần xử lý · ${counts.info} lưu ý` : undefined} />
        {sorted.length === 0 ? <CardBody><Alert tone="success">Khớp: giá trị nghiệm thu, hồ sơ thanh toán và hóa đơn không có chênh lệch.</Alert></CardBody> : (
          <ul className="divide-y divide-line" aria-label="Danh sách chênh lệch">{sorted.map((x, i) => {
            const t = issueTone[x.severity]; const Icon = t.icon;
            return (
              <li key={i} className="flex items-start gap-2 px-4 py-2 text-sm">
                <Icon className={`mt-0.5 h-4 w-4 shrink-0 ${t.tone === 'danger' ? 'text-danger' : t.tone === 'warning' ? 'text-amber-700' : 'text-info'}`} aria-hidden />
                <span><Badge tone={t.tone} className="mr-2">{t.label}</Badge>{x.message}
                  {x.claimId && <> · <Link to={`/payment-claims/${x.claimId}`} className="text-primary hover:underline">xem hồ sơ</Link></>}</span>
              </li>);
          })}</ul>)}
      </Card>
      <Card className="mb-4">
        <CardHeader title="Hồ sơ thanh toán và hóa đơn" />
        {r.claims.length === 0 ? <CardBody><p className="text-sm text-ink-muted">Chưa có hồ sơ thanh toán.</p></CardBody> : (
          <div className="overflow-x-auto"><table className="w-full text-sm">
            <caption className="sr-only">Hồ sơ thanh toán, giá trị xác nhận và hóa đơn của hợp đồng</caption>
            <thead className="bg-surface-muted text-left text-xs text-ink-muted"><tr>
              <th scope="col" className="px-3 py-2">Hồ sơ</th><th scope="col" className="px-3 py-2">Nghiệm thu</th>
              <th scope="col" className="px-3 py-2 text-right">Giá trị nghiệm thu</th><th scope="col" className="px-3 py-2 text-right">Xác nhận</th>
              <th scope="col" className="px-3 py-2">Hóa đơn</th><th scope="col" className="px-3 py-2 text-right">Tiền hàng HĐ</th><th scope="col" className="px-3 py-2 text-right">Chênh lệch</th>
              <th scope="col" className="px-3 py-2 text-right">{revenue ? 'Đã thu' : 'Đã trả'}</th></tr></thead>
            <tbody className="divide-y divide-line">{r.claims.map(c => {
              const gap = invoiceGap(c);
              return (
                <tr key={c.claimId}>
                  <td className="px-3 py-2"><Link to={`/payment-claims/${c.claimId}`} className="font-medium text-primary hover:underline">{c.claimNo}</Link>
                    <div className="text-xs text-ink-muted">đợt {c.periodNo} · {fmtDate(c.claimDate)}</div><LabelBadge map={claimStatus} status={c.status} /></td>
                  <td className="px-3 py-2 text-xs">{c.acceptanceNos ?? '–'}</td>
                  <td className="px-3 py-2 text-right"><Money v={c.grossAmount} /></td>
                  <td className="px-3 py-2 text-right">{c.certifiedAmount != null ? <Money v={c.certifiedAmount} /> : '–'}</td>
                  <td className="px-3 py-2 text-xs">{c.invoiceNos ?? <span className="text-ink-muted">Chưa có</span>}</td>
                  <td className="px-3 py-2 text-right">{c.invoiceCount ? <Money v={c.invoiceSubtotal} /> : '–'}</td>
                  <td className={`px-3 py-2 text-right ${gap ? 'font-medium text-danger' : ''}`}>{gap == null ? '–' : fmtMoney(gap)}</td>
                  <td className="px-3 py-2 text-right">{c.debtSettled != null ? <Money v={c.debtSettled} /> : '–'}</td>
                </tr>);
            })}</tbody>
          </table></div>)}
      </Card>
      <div className="grid gap-4 lg:grid-cols-2">
        <Card><CardHeader title="Biên bản nghiệm thu" />
          {r.acceptances.length === 0 ? <CardBody><p className="text-sm text-ink-muted">Chưa có biên bản nghiệm thu.</p></CardBody> : (
            <ul className="divide-y divide-line">{r.acceptances.map(a => (
              <li key={a.id} className="flex items-center justify-between gap-2 px-4 py-2 text-sm">
                <span><Link to={`/acceptances/${a.id}`} className="font-medium text-primary hover:underline">{a.acceptanceNo}</Link> · {fmtDate(a.acceptanceDate)}</span>
                <span className="flex items-center gap-2"><Money v={a.totalAmount} /><LabelBadge map={acceptanceStatus} status={a.status} /></span>
              </li>))}</ul>)}
        </Card>
        <Card><CardHeader title={revenue ? 'Hóa đơn bán ra' : 'Hóa đơn mua vào'} />
          {r.invoices.length === 0 ? <CardBody><p className="text-sm text-ink-muted">Chưa có hóa đơn đã ghi sổ.</p></CardBody> : (
            <ul className="divide-y divide-line">{r.invoices.map(i => (
              <li key={i.id} className="flex items-center justify-between gap-2 px-4 py-2 text-sm">
                <span><Link to={`/${revenue ? 'ar-invoices' : 'ap-invoices'}/${i.id}`} className="font-medium text-primary hover:underline">{i.invoiceNo}</Link> · {fmtDate(i.invoiceDate)}
                  {i.claimNo ? <span className="text-ink-muted"> · {i.claimNo}</span> : <Badge tone="info" className="ml-2">Chưa gắn hồ sơ</Badge>}</span>
                <Money v={i.subtotalAmount + i.vatAmount} />
              </li>))}</ul>)}
        </Card>
      </div>
    </>
  );
}
