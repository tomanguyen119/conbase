import { useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { BadgeCheck, Pencil, Plus, Trash2 } from 'lucide-react';
import { Alert, Badge, Button, Card, EmptyState, Field, IconButton, Input, Modal, Select, Textarea, toast } from '../../../design-system';
import { DataTable, type Column } from '../../../components/DataTable';
import { PageHeader } from '../../../components/PageHeader';
import { SearchBox } from '../../../components/SearchBox';
import { ConfirmDialog } from '../../../components/ConfirmDialog';
import { Can } from '../../../components/Can';
import { useCan } from '../../../hooks/usePermission';
import { errText, toNull, ValidityBadge } from '../../../modules/estimation/library/LibraryShared';
import { estLibraryApi } from '../../../services/estLibraryApi';
import { HttpError } from '../../../services/http';
import type { LegalDocDto, LegalDocInput } from '../../../types/estLibrary';
import { P } from '../../../types/permissions';
import { fmtDate } from '../../../utils/format';
import { legalDocKind } from '../../../utils/labels';

const blank = { docNo: '', title: '', docKind: 'CIRCULAR', issuer: '', province: '', issuedDate: '', effectiveFrom: '', effectiveTo: '', replacedById: '', amendsId: '', note: '' };

/**
 * Văn bản pháp lý (decision 4): validity is computed from the effective / expiry dates and the documents that replace or amend it, as of a chosen day.
 * Only a holder of est.legal.verify confirms a document; any change to its dates or links clears the confirmation.
 */
export default function LegalDocsPage() {
  const qc = useQueryClient();
  const canVerify = useCan(P.est.legalVerify);
  const canManage = useCan(P.est.libraryManage);
  const [search, setSearch] = useState('');
  const [kind, setKind] = useState('');
  const [asOf, setAsOf] = useState('');
  const q = useQuery({ queryKey: ['est-legal', 'list', search, kind, asOf], queryFn: () => estLibraryApi.legalDocs({ search: search || undefined, docKind: kind || undefined, asOf: asOf || undefined }) });
  const all = useQuery({ queryKey: ['est-legal', 'all'], queryFn: () => estLibraryApi.legalDocs({}) });
  const [edit, setEdit] = useState<LegalDocDto | 'new' | null>(null);
  const [f, setF] = useState(blank);
  const [fe, setFe] = useState<Record<string, string>>({});
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  const [verify, setVerify] = useState<LegalDocDto | null>(null);
  const [del, setDel] = useState<LegalDocDto | null>(null);
  const refresh = () => qc.invalidateQueries({ queryKey: ['est-legal'] });
  const open = (d: LegalDocDto | 'new') => {
    setEdit(d); setFe({}); setErr(undefined);
    setF(d === 'new' ? blank : {
      docNo: d.docNo, title: d.title, docKind: d.docKind, issuer: d.issuer ?? '', province: d.province ?? '', issuedDate: d.issuedDate ?? '', effectiveFrom: d.effectiveFrom ?? '',
      effectiveTo: d.effectiveTo ?? '', replacedById: d.replacedById ? String(d.replacedById) : '', amendsId: d.amendsId ? String(d.amendsId) : '', note: d.note ?? '',
    });
  };
  const save = async () => {
    if (!edit) return;
    const input: LegalDocInput = {
      docNo: f.docNo.trim(), title: f.title.trim(), docKind: f.docKind, issuer: toNull(f.issuer), province: toNull(f.province), issuedDate: toNull(f.issuedDate),
      effectiveFrom: toNull(f.effectiveFrom), effectiveTo: toNull(f.effectiveTo), replacedById: f.replacedById ? Number(f.replacedById) : null,
      amendsId: f.amendsId ? Number(f.amendsId) : null, documentId: edit === 'new' ? null : edit.documentId, note: toNull(f.note), rowVersion: edit === 'new' ? null : edit.rowVersion,
    };
    setBusy(true); setErr(undefined); setFe({});
    try {
      if (edit === 'new') await estLibraryApi.createLegal(input); else await estLibraryApi.updateLegal(edit.id, input);
      toast.success('Đã lưu văn bản pháp lý.'); setEdit(null); refresh();
    } catch (e) { if (e instanceof HttpError) setFe(e.fieldErrors); setErr(errText(e)); } finally { setBusy(false); }
  };
  const rows = q.data ?? [];
  const others = (all.data ?? []).filter(d => edit === 'new' || d.id !== edit?.id);
  const columns: Column<LegalDocDto>[] = [
    { key: 'no', header: 'Số hiệu', cell: r => <span className="whitespace-nowrap font-medium">{r.docNo}</span> },
    { key: 'title', header: 'Trích yếu', cell: r => <div className="max-w-md"><p className="truncate">{r.title}</p>
      <p className="text-xs text-ink-muted">{legalDocKind[r.docKind] ?? r.docKind}{r.issuer ? ` · ${r.issuer}` : ''}{r.province ? ` · ${r.province}` : ''}</p></div> },
    { key: 'eff', header: 'Hiệu lực', cell: r => <span className="whitespace-nowrap">{fmtDate(r.effectiveFrom)}{r.effectiveTo ? ` → ${fmtDate(r.effectiveTo)}` : ''}</span>, hideBelow: 'md' },
    { key: 'links', header: 'Thay thế / sửa đổi', hideBelow: 'xl', cell: r => <span className="text-xs">{r.replacedByNo ? `Thay bởi ${r.replacedByNo}` : ''}{r.amendsNo ? ` Sửa đổi ${r.amendsNo}` : ''}{r.amendedBy.length ? ` Bị sửa bởi ${r.amendedBy.join(', ')}` : ''}</span> },
    { key: 'v', header: 'Tình trạng', cell: r => <div className="flex flex-wrap gap-1"><ValidityBadge validity={r.validity} />
      <Badge tone={r.isVerified ? 'success' : 'warning'}>{r.isVerified ? 'Đã xác nhận' : 'Chưa xác nhận'}</Badge></div> },
    { key: 'used', header: 'Đang dùng', align: 'right', hideBelow: 'lg', cell: r => <span className="tabular-nums">{r.usedBy}</span> },
    { key: 'act', header: 'Thao tác', align: 'right', cell: r => (
      <div className="flex justify-end gap-1">
        {canVerify && <IconButton label={`Xác nhận hiệu lực ${r.docNo}`} onClick={() => setVerify(r)}><BadgeCheck className="h-4 w-4" /></IconButton>}
        {canManage && <IconButton label={`Sửa ${r.docNo}`} onClick={() => open(r)}><Pencil className="h-4 w-4" /></IconButton>}
        {canManage && r.usedBy === 0 && <IconButton label={`Xóa ${r.docNo}`} onClick={() => setDel(r)}><Trash2 className="h-4 w-4" /></IconButton>}
      </div>) },
  ];
  return (
    <>
      <PageHeader title="Văn bản pháp lý" subtitle="Căn cứ công bố định mức, đơn giá. Tình trạng hiệu lực tính theo ngày hiệu lực, hết hiệu lực và văn bản thay thế – không nhập tay."
        actions={<Can perm={P.est.libraryManage}><Button icon={<Plus className="h-4 w-4" />} onClick={() => open('new')}>Thêm văn bản</Button></Can>} />
      <Card>
        <div className="flex flex-col gap-3 border-b border-line p-4 lg:flex-row lg:items-center">
          <SearchBox value={search} onChange={setSearch} placeholder="Tìm theo số hiệu, trích yếu…" label="Tìm văn bản" />
          <Select aria-label="Lọc theo loại văn bản" value={kind} onChange={e => setKind(e.target.value)} className="lg:w-52">
            <option value="">Mọi loại</option>{Object.entries(legalDocKind).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select>
          <label className="flex items-center gap-2 text-sm">Hiệu lực tại ngày <Input type="date" value={asOf} onChange={e => setAsOf(e.target.value)} className="w-44" /></label>
        </div>
        <DataTable caption="Danh sách văn bản pháp lý" columns={columns} data={q.data ? { items: rows, page: 1, pageSize: Math.max(rows.length, 1), total: rows.length } : undefined}
          loading={q.isFetching} error={q.error} onRetry={() => q.refetch()} rowKey={r => r.id}
          empty={<EmptyState title="Chưa có văn bản pháp lý" description="Thêm thông tư, quyết định công bố định mức / đơn giá làm căn cứ cho các bộ của Nhà nước, địa phương." />}
          mobileCard={r => (
            <div>
              <div className="flex justify-between gap-2"><p className="truncate font-medium">{r.docNo}</p><ValidityBadge validity={r.validity} /></div>
              <p className="truncate text-sm">{r.title}</p>
              <p className="text-xs text-ink-muted">{fmtDate(r.effectiveFrom)} · {r.isVerified ? 'Đã xác nhận' : 'Chưa xác nhận'}</p>
              <div className="mt-1 flex gap-2">
                {canVerify && <Button size="sm" variant="secondary" onClick={() => setVerify(r)}>Xác nhận</Button>}
                {canManage && <Button size="sm" variant="secondary" onClick={() => open(r)}>Sửa</Button>}
              </div>
            </div>
          )} />
      </Card>

      <Modal open={!!edit} onClose={() => !busy && setEdit(null)} size="lg" title={edit === 'new' ? 'Thêm văn bản pháp lý' : `Sửa văn bản ${edit ? (edit as LegalDocDto).docNo : ''}`}
        footer={<><Button variant="secondary" onClick={() => setEdit(null)} disabled={busy}>Hủy</Button><Button loading={busy} onClick={save}>Lưu</Button></>}>
        {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
        {edit !== 'new' && edit?.isVerified && <Alert tone="info" className="mb-3">Sửa ngày hiệu lực hoặc văn bản thay thế sẽ bỏ xác nhận – cần người có quyền xác nhận lại.</Alert>}
        <div className="grid gap-4 sm:grid-cols-2">
          <Field label="Số hiệu" required error={fe.docNo}><Input value={f.docNo} maxLength={100} onChange={e => setF({ ...f, docNo: e.target.value })} /></Field>
          <Field label="Loại văn bản" required error={fe.docKind}><Select value={f.docKind} onChange={e => setF({ ...f, docKind: e.target.value })}>
            {Object.entries(legalDocKind).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field>
          <Field label="Trích yếu" required error={fe.title} className="sm:col-span-2"><Input value={f.title} maxLength={500} onChange={e => setF({ ...f, title: e.target.value })} /></Field>
          <Field label="Cơ quan ban hành" error={fe.issuer}><Input value={f.issuer} maxLength={200} onChange={e => setF({ ...f, issuer: e.target.value })} /></Field>
          <Field label="Tỉnh / thành (văn bản địa phương)" error={fe.province}><Input value={f.province} maxLength={100} onChange={e => setF({ ...f, province: e.target.value })} /></Field>
          <Field label="Ngày ban hành" error={fe.issuedDate}><Input type="date" value={f.issuedDate} onChange={e => setF({ ...f, issuedDate: e.target.value })} /></Field>
          <Field label="Ngày có hiệu lực" error={fe.effectiveFrom} hint="Bắt buộc trước khi xác nhận."><Input type="date" value={f.effectiveFrom} onChange={e => setF({ ...f, effectiveFrom: e.target.value })} /></Field>
          <Field label="Ngày hết hiệu lực" error={fe.effectiveTo}><Input type="date" value={f.effectiveTo} onChange={e => setF({ ...f, effectiveTo: e.target.value })} /></Field>
          <Field label="Bị thay thế bởi" error={fe.replacedById}><Select value={f.replacedById} onChange={e => setF({ ...f, replacedById: e.target.value })}>
            <option value="">—</option>{others.map(d => <option key={d.id} value={d.id}>{d.docNo}</option>)}</Select></Field>
          <Field label="Sửa đổi, bổ sung văn bản" error={fe.amendsId}><Select value={f.amendsId} onChange={e => setF({ ...f, amendsId: e.target.value })}>
            <option value="">—</option>{others.map(d => <option key={d.id} value={d.id}>{d.docNo}</option>)}</Select></Field>
          <Field label="Ghi chú" error={fe.note} className="sm:col-span-2"><Textarea value={f.note} maxLength={1000} onChange={e => setF({ ...f, note: e.target.value })} /></Field>
        </div>
      </Modal>

      <ConfirmDialog open={!!verify} title={`Xác nhận hiệu lực ${verify?.docNo ?? ''}`} confirmLabel="Xác nhận" tone="success" requireReason={false} reasonLabel="Ghi chú xác nhận"
        message={verify ? `Tôi đã đối chiếu văn bản gốc: có hiệu lực từ ${fmtDate(verify.effectiveFrom)}${verify.effectiveTo ? ` đến ${fmtDate(verify.effectiveTo)}` : ''}.` : ''}
        onClose={() => setVerify(null)} onConfirm={async note => { await estLibraryApi.verifyLegal(verify!.id, note || null, verify!.rowVersion); toast.success('Đã xác nhận hiệu lực.'); refresh(); }} />
      <ConfirmDialog open={!!del} title="Xóa văn bản" tone="danger" confirmLabel="Xóa" message={`Xóa văn bản ${del?.docNo ?? ''}? Văn bản đang được bộ định mức / bộ giá dùng thì không xóa được.`}
        onClose={() => setDel(null)} onConfirm={async () => { await estLibraryApi.deleteLegal(del!.id); toast.success('Đã xóa.'); refresh(); }} />
    </>
  );
}
