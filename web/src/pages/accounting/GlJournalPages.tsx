import { useLayoutEffect, useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router-dom';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query';
import { BookOpen, Plus, Trash2, Undo2, Wand2 } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, EmptyState, ErrorState, Field, Input, Modal, PageLoader, Select, toast } from '../../design-system';
import { DataTable, type Column } from '../../components/DataTable';
import { PageHeader } from '../../components/PageHeader';
import { SearchBox } from '../../components/SearchBox';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { LabelBadge } from '../../components/StatusBadge';
import { PartnerPicker } from '../../components/PartnerPicker';
import { ProjectPicker } from '../../components/EntityPicker';
import { Can } from '../../components/Can';
import { useCan } from '../../hooks/usePermission';
import { useListState } from '../../hooks/useListState';
import { Info } from '../../modules/purchasing/shared';
import { useActiveBanks } from '../../modules/finance/hooks';
import { glKind, glSource, glSourcePath, vnToday } from '../../modules/accounting/labels';
import { accountLabel, usePostableAccounts } from '../../modules/accounting/hooks';
import { glApi } from '../../services/accountingApi';
import { HttpError } from '../../services/http';
import { useCrumb } from '../../stores/breadcrumbStore';
import type { GlEntryListItem, GlLineDto, GlLineInput } from '../../types/accounting';
import { P } from '../../types/permissions';
import { fmtDate, fmtDateTime, fmtMoney, parseNumber } from '../../utils/format';
import { fmtFx } from '../../modules/accounting/fx';
import { ProcessMapButton } from '../../modules/processCenter/ProcessButtons';

const errText = (e: unknown) => (e instanceof HttpError ? e.message : String(e));
const paged = <T,>(items: T[]) => ({ items, page: 1, pageSize: Math.max(items.length, 1), total: items.length });

// ------------------------------------------------------------------ entry dialog (manual / opening)
interface LineDraft { accountId: string; debit: string; credit: string; partnerId: number | null; partnerName: string | null; projectId: number | null;
  projectLabel: string | null; bankAccountId: string; description: string; currencyCode: string; fxAmount: string }
const emptyLine = (): LineDraft => ({ accountId: '', debit: '', credit: '', partnerId: null, partnerName: null, projectId: null, projectLabel: null, bankAccountId: '', description: '',
  currencyCode: '', fxAmount: '' });

export function EntryDialog({ open, kind, onClose, onSaved }: { open: boolean; kind: 'MANUAL' | 'OPENING'; onClose: () => void; onSaved: (id: number) => void }) {
  const accounts = usePostableAccounts(open);
  const banks = useActiveBanks(open);
  const [date, setDate] = useState(vnToday());
  const [description, setDescription] = useState('');
  const [lines, setLines] = useState<LineDraft[]>([emptyLine(), emptyLine()]);
  const [err, setErr] = useState<string>();
  const [note, setNote] = useState<string>();
  const [busy, setBusy] = useState(false);
  useLayoutEffect(() => {
    if (!open) return;
    setDate(vnToday()); setDescription(kind === 'OPENING' ? 'Số dư đầu kỳ' : ''); setLines([emptyLine(), emptyLine()]); setErr(undefined); setNote(undefined);
  }, [open, kind]);
  const num = (s: string) => parseNumber(s) ?? 0;
  const totalDebit = lines.reduce((s, l) => s + num(l.debit), 0);
  const totalCredit = lines.reduce((s, l) => s + num(l.credit), 0);
  const set = (i: number, p: Partial<LineDraft>) => setLines(ls => ls.map((l, j) => (j === i ? { ...l, ...p } : l)));
  const suggest = async () => {
    setBusy(true); setErr(undefined);
    try {
      const s = await glApi.openingSuggestion();
      const byId = new Map(accounts.postable.map(a => [a.id, a]));
      setLines(s.lines.map(l => ({ ...emptyLine(), accountId: String(l.accountId), debit: l.debit ? String(l.debit) : '', credit: l.credit ? String(l.credit) : '',
        bankAccountId: l.bankAccountId ? String(l.bankAccountId) : '', description: l.description ?? '',
        currencyCode: l.currencyCode ?? '', fxAmount: l.fxAmount ? String(l.fxAmount) : '' })));
      setNote(`Gợi ý theo số liệu đến ngày ${fmtDate(s.asOf)}. ${s.note}` + (s.lines.some(l => !byId.has(l.accountId)) ? ' (Có tài khoản chưa tải xong – tải lại danh mục.)' : ''));
    } catch (x) { setErr(errText(x)); } finally { setBusy(false); }
  };
  const save = async () => {
    setErr(undefined);
    const filled = lines.filter(l => l.accountId || l.debit || l.credit);
    if (filled.length < 2) { setErr('Bút toán cần ít nhất 2 dòng.'); return; }
    if (filled.some(l => !l.accountId)) { setErr('Chọn tài khoản cho mọi dòng.'); return; }
    if (totalDebit !== totalCredit || totalDebit <= 0) { setErr('Tổng Nợ phải bằng tổng Có và lớn hơn 0.'); return; }
    if (filled.some(l => !!l.currencyCode.trim() !== !!l.fxAmount.trim())) { setErr('Dòng ngoại tệ cần cả mã ngoại tệ và số nguyên tệ.'); return; }
    const input: GlLineInput[] = filled.map(l => ({ accountId: Number(l.accountId), debit: num(l.debit), credit: num(l.credit), partnerId: l.partnerId,
      projectId: l.projectId, bankAccountId: l.bankAccountId ? Number(l.bankAccountId) : null, description: l.description.trim() || null,
      currencyCode: l.currencyCode.trim().toUpperCase() || null, fxAmount: l.fxAmount.trim() ? parseNumber(l.fxAmount) : null }));
    setBusy(true);
    try {
      const e = await glApi.createEntry({ entryDate: kind === 'MANUAL' ? date : null, kind, description: description.trim(), lines: input });
      toast.success(`Đã ghi bút toán ${e.entryNo}.`); onSaved(e.id);
    } catch (x) { setErr(errText(x)); } finally { setBusy(false); }
  };
  const title = kind === 'OPENING' ? 'Bút toán số dư đầu kỳ' : 'Lập bút toán thủ công';
  return (
    <Modal open={open} onClose={onClose} size="xl" title={title}
      description={kind === 'OPENING'
        ? 'Ghi vào ngày trước ngày bắt đầu ghi sổ. Số dư đầu kỳ của tài khoản tiền và kho có thể lấy theo gợi ý; công nợ, tài sản, vốn… nhập theo sổ sách cũ.'
        : 'Dùng cho nghiệp vụ không có chứng từ trong hệ thống (kết chuyển, điều chỉnh, ngoại tệ…). Chỉ tài khoản chi tiết; mỗi dòng một bên Nợ hoặc Có; số tiền đồng chẵn.'}
      footer={<><Button variant="secondary" onClick={onClose}>Đóng</Button><Button loading={busy} onClick={save}>Ghi sổ</Button></>}>
      {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
      {note && <Alert tone="info" className="mb-3">{note}</Alert>}
      {accounts.error && <Alert tone="danger" className="mb-3">{errText(accounts.error)}</Alert>}
      <div className="grid gap-4 sm:grid-cols-3">
        {kind === 'MANUAL' && <Field label="Ngày ghi sổ" required><Input type="date" value={date} onChange={e => setDate(e.target.value)} /></Field>}
        <Field label="Diễn giải" required className={kind === 'MANUAL' ? 'sm:col-span-2' : 'sm:col-span-3'}>
          <Input maxLength={500} value={description} onChange={e => setDescription(e.target.value)} />
        </Field>
      </div>
      {kind === 'OPENING' && <div className="mt-3"><Button variant="secondary" size="sm" icon={<Wand2 className="h-4 w-4" />} loading={busy} onClick={suggest}>Lấy gợi ý tiền và kho</Button></div>}
      <div className="mt-4 space-y-3">
        {lines.map((l, i) => {
          const acc = accounts.postable.find(a => String(a.id) === l.accountId);
          return (
            <fieldset key={i} className="rounded-lg border border-line p-3">
              <legend className="px-1 text-sm font-medium">Dòng {i + 1}</legend>
              <div className="grid gap-3 md:grid-cols-6">
                <Field label="Tài khoản" required className="md:col-span-2">
                  <Select value={l.accountId} onChange={e => set(i, { accountId: e.target.value })}>
                    <option value="">Chọn tài khoản…</option>{accounts.postable.map(a => <option key={a.id} value={a.id}>{accountLabel(a)}</option>)}
                  </Select>
                </Field>
                <Field label="Nợ"><Input inputMode="numeric" value={l.debit} onChange={e => set(i, { debit: e.target.value, credit: e.target.value ? '' : l.credit })} /></Field>
                <Field label="Có"><Input inputMode="numeric" value={l.credit} onChange={e => set(i, { credit: e.target.value, debit: e.target.value ? '' : l.debit })} /></Field>
                <Field label="Diễn giải dòng" className="md:col-span-2"><Input maxLength={500} value={l.description} onChange={e => set(i, { description: e.target.value })} /></Field>
                <Field label={acc?.trackPartner ? 'Đối tượng (bắt buộc theo dõi)' : 'Đối tượng'} className="md:col-span-2">
                  <PartnerPicker value={l.partnerId} valueLabel={l.partnerName} onChange={(id, name) => set(i, { partnerId: id, partnerName: name })} />
                </Field>
                <Field label="Dự án" className="md:col-span-2">
                  <ProjectPicker value={l.projectId} valueLabel={l.projectLabel} onChange={(id, label) => set(i, { projectId: id, projectLabel: label })} />
                </Field>
                <Field label="Tài khoản ngân hàng / quỹ">
                  <Select value={l.bankAccountId} onChange={e => set(i, { bankAccountId: e.target.value })}>
                    <option value="">—</option>{(banks.data ?? []).map(b => <option key={b.id} value={b.id}>{b.accountCode}</option>)}
                  </Select>
                </Field>
                <Field label="Mã ngoại tệ" hint="Để trống nếu là VND">
                  <Input maxLength={3} value={l.currencyCode} placeholder="USD" onChange={e => set(i, { currencyCode: e.target.value.toUpperCase() })} />
                </Field>
                <Field label="Số nguyên tệ"><Input inputMode="decimal" value={l.fxAmount} onChange={e => set(i, { fxAmount: e.target.value })} /></Field>
                <div className="flex items-end">
                  <Button variant="ghost" size="sm" icon={<Trash2 className="h-4 w-4" />} disabled={lines.length <= 2} aria-label={`Xóa dòng ${i + 1}`}
                    onClick={() => setLines(ls => ls.filter((_, j) => j !== i))}>Xóa</Button>
                </div>
              </div>
            </fieldset>
          );
        })}
      </div>
      <div className="mt-3 flex flex-wrap items-center gap-3">
        <Button variant="secondary" size="sm" icon={<Plus className="h-4 w-4" />} disabled={lines.length >= 200} onClick={() => setLines(ls => [...ls, emptyLine()])}>Thêm dòng</Button>
        <p className="text-sm tabular-nums" aria-live="polite">Tổng Nợ {fmtMoney(totalDebit)} · Tổng Có {fmtMoney(totalCredit)}{' '}
          {totalDebit === totalCredit && totalDebit > 0 ? <Badge tone="success">Cân</Badge> : <Badge tone="warning">Lệch {fmtMoney(Math.abs(totalDebit - totalCredit))}</Badge>}</p>
      </div>
    </Modal>
  );
}

// ------------------------------------------------------------------ journal
export default function GlJournalPage() {
  const nav = useNavigate();
  const qc = useQueryClient();
  const { params, update, toggleSort } = useListState({ sort: 'entryDate', desc: true });
  const q = useQuery({ queryKey: ['gl-entries', params], queryFn: () => glApi.entries(params), placeholderData: keepPreviousData });
  const setting = useQuery({ queryKey: ['gl-setting'], queryFn: glApi.setting });
  const accounts = usePostableAccounts();
  const all = useQuery({ queryKey: ['gl-accounts'], queryFn: glApi.accounts, staleTime: 60_000 });
  const [creating, setCreating] = useState<null | 'MANUAL' | 'OPENING'>(null);
  const columns: Column<GlEntryListItem>[] = [
    { key: 'no', header: 'Số bút toán', sortKey: 'entryNo', cell: r => <div><p className="font-medium text-primary">{r.entryNo}</p><p className="text-xs text-ink-muted">{fmtDate(r.entryDate)}</p></div> },
    { key: 'desc', header: 'Diễn giải', cell: r => <div className="max-w-md"><p className="truncate">{r.description}</p>
      <p className="truncate text-xs text-ink-muted">{r.sourceType ? `${glSource[r.sourceType] ?? r.sourceType}${r.sourceNo ? ` ${r.sourceNo}` : ''}` : ''}</p></div> },
    { key: 'acc', header: 'Tài khoản', hideBelow: 'lg', cell: r => <span className="text-xs">{r.accounts}</span> },
    { key: 'amt', header: 'Số tiền', sortKey: 'totalAmount', align: 'right', cell: r => <span className="tabular-nums">{fmtMoney(r.totalAmount)}</span> },
    { key: 'kind', header: 'Loại', sortKey: 'kind', cell: r => <span className="flex flex-wrap gap-1"><LabelBadge map={glKind} status={r.kind} />{r.reversed && <Badge tone="neutral">Đã đảo</Badge>}</span> },
  ];
  const s = setting.data;
  return (
    <>
      <PageHeader title="Sổ nhật ký chung" subtitle="Mọi bút toán theo thứ tự thời gian: định khoản tự động từ chứng từ, bút toán số dư đầu kỳ và bút toán thủ công (chế độ kế toán TT99/2025)."
        actions={<><ProcessMapButton module="accounting" />{<Can perm={P.fin.glManage}>
          <Button variant="secondary" icon={<BookOpen className="h-4 w-4" />} disabled={!s?.startDate} onClick={() => setCreating('OPENING')}>Số dư đầu kỳ</Button>
          <Button icon={<Plus className="h-4 w-4" />} onClick={() => setCreating('MANUAL')}>Lập bút toán</Button>
        </Can>}</>} />
      {s && !s.enabled && <Alert tone="info" className="mb-4">Định khoản tự động chưa bật. {s.canSetup ? <Link to="/gl/setup" className="text-primary underline">Mở Thiết lập kế toán</Link> : 'Liên hệ kế toán trưởng để thiết lập.'}</Alert>}
      {s && s.issueCount > 0 && <Alert tone="warning" className="mb-4">{s.issueCount} chứng từ chưa định khoản được. <Link to="/gl/setup?tab=issues" className="text-primary underline">Xem lý do</Link></Alert>}
      <Card>
        <div className="flex flex-col gap-3 border-b border-line p-4 lg:flex-row lg:flex-wrap lg:items-center">
          <SearchBox value={(params.search as string) ?? ''} onChange={v => update({ search: v })} placeholder="Số bút toán, số chứng từ, diễn giải…" label="Tìm bút toán" />
          <Select aria-label="Lọc theo loại" value={(params.kind as string) ?? ''} onChange={e => update({ kind: e.target.value })} className="lg:w-40">
            <option value="">Mọi loại</option>{Object.entries(glKind).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}
          </Select>
          <Select aria-label="Lọc theo chứng từ gốc" value={(params.sourceType as string) ?? ''} onChange={e => update({ sourceType: e.target.value })} className="lg:w-48">
            <option value="">Mọi chứng từ</option>{Object.entries(glSource).map(([k, v]) => <option key={k} value={k}>{v}</option>)}
          </Select>
          <Select aria-label="Lọc theo tài khoản" value={(params.accountId as string) ?? ''} onChange={e => update({ accountId: e.target.value })} className="lg:w-56">
            <option value="">Mọi tài khoản</option>{(all.data ?? []).filter(a => a.isActive).map(a => <option key={a.id} value={a.id}>{accountLabel(a)}</option>)}
          </Select>
          <div className="flex items-center gap-2">
            <Input type="date" aria-label="Từ ngày" value={(params.from as string) ?? ''} onChange={e => update({ from: e.target.value })} className="lg:w-40" />
            <span className="text-ink-muted" aria-hidden>–</span>
            <Input type="date" aria-label="Đến ngày" value={(params.to as string) ?? ''} min={(params.from as string) || undefined} onChange={e => update({ to: e.target.value })} className="lg:w-40" />
          </div>
          {q.data && <p className="text-sm text-ink-muted lg:ml-auto">{q.data.total.toLocaleString('vi-VN')} bút toán</p>}
        </div>
        <DataTable caption="Sổ nhật ký chung" columns={columns} data={q.data} loading={q.isFetching} error={q.error} onRetry={() => q.refetch()} rowKey={r => r.id}
          onRowClick={r => nav(`/gl/journal/${r.id}`)} sort={params.sort as string} desc={params.desc as boolean} onSort={toggleSort}
          onPage={p => update({ page: p }, false)} onPageSize={x => update({ pageSize: x })}
          empty={<EmptyState icon={<BookOpen className="h-6 w-6" />} title="Chưa có bút toán" description="Bật định khoản tự động trong Thiết lập kế toán hoặc lập bút toán thủ công." />}
          mobileCard={r => <div><div className="flex justify-between gap-2"><p className="font-medium">{r.entryNo}</p><LabelBadge map={glKind} status={r.kind} /></div>
            <p className="truncate text-sm">{r.description}</p><p className="text-xs text-ink-muted">{fmtDate(r.entryDate)} · {fmtMoney(r.totalAmount)}</p></div>} />
      </Card>
      {accounts.error && <Alert tone="danger" className="mt-4">{errText(accounts.error)}</Alert>}
      <EntryDialog open={creating !== null} kind={creating ?? 'MANUAL'} onClose={() => setCreating(null)}
        onSaved={id => { setCreating(null); qc.invalidateQueries({ queryKey: ['gl-entries'] }); qc.invalidateQueries({ queryKey: ['gl-setting'] }); nav(`/gl/journal/${id}`); }} />
    </>
  );
}

// ------------------------------------------------------------------ entry detail
export function GlEntryDetailPage() {
  const id = Number(useParams().id);
  const qc = useQueryClient();
  const q = useQuery({ queryKey: ['gl-entry', id], queryFn: () => glApi.entry(id), enabled: Number.isFinite(id) });
  const canManage = useCan(P.fin.glManage);
  const [reversing, setReversing] = useState(false);
  useCrumb(`/gl/journal/${id}`, q.data?.entryNo);
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const e = q.data;
  const src = glSourcePath(e.sourceType, e.sourceId);
  const columns: Column<GlLineDto>[] = [
    { key: 'acc', header: 'Tài khoản', cell: l => <div><p className="font-medium">{l.accountCode}</p><p className="text-xs text-ink-muted">{l.accountName}</p></div> },
    { key: 'dr', header: 'Nợ', align: 'right', cell: l => <span className="tabular-nums">{l.debit ? fmtMoney(l.debit) : ''}</span> },
    { key: 'cr', header: 'Có', align: 'right', cell: l => <span className="tabular-nums">{l.credit ? fmtMoney(l.credit) : ''}</span> },
    { key: 'fx', header: 'Nguyên tệ', align: 'right', hideBelow: 'md', cell: l => (l.currencyCode
      ? <span className="tabular-nums">{fmtFx(l.fxAmount)} {l.currencyCode}</span> : null) },
    { key: 'obj', header: 'Đối tượng', hideBelow: 'md', cell: l => <div className="text-sm">
      {l.partnerId ? <Link to={`/partners/${l.partnerId}`} onClick={x => x.stopPropagation()} className="text-primary hover:underline">{l.partnerName}</Link> : null}
      {l.projectId ? <p><Link to={`/projects/${l.projectId}`} onClick={x => x.stopPropagation()} className="text-primary hover:underline">{l.projectCode}</Link></p> : null}
      {l.bankAccountId ? <p className="text-xs text-ink-muted">{l.bankAccountCode}</p> : null}</div> },
    { key: 'd', header: 'Diễn giải', hideBelow: 'lg', cell: l => <span className="text-sm">{l.description}</span> },
  ];
  return (
    <>
      <PageHeader title={`Bút toán ${e.entryNo}`} subtitle={e.description}
        meta={<><LabelBadge map={glKind} status={e.kind} dot />{e.reversedById && <Badge tone="neutral">Đã đảo</Badge>}</>}
        actions={canManage && e.canReverse && <Button variant="secondary" icon={<Undo2 className="h-4 w-4" />} onClick={() => setReversing(true)}>Đảo bút toán</Button>} />
      {e.kind === 'AUTO' && !e.reversedById && <Alert tone="info" className="mb-4">Bút toán tự động chỉ thay đổi theo chứng từ gốc: hủy chứng từ thì hệ thống tự ghi bút toán đảo.</Alert>}
      <Card className="mb-4"><CardHeader title="Thông tin" /><CardBody><dl className="grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
        <Info label="Ngày ghi sổ">{fmtDate(e.entryDate)}</Info>
        <Info label="Số tiền"><span className="tabular-nums">{fmtMoney(e.totalAmount)}</span></Info>
        <Info label="Chứng từ gốc">{e.sourceType ? <>{glSource[e.sourceType] ?? e.sourceType}{' '}
          {src ? <Link to={src} className="text-primary hover:underline">{e.sourceNo}</Link> : e.sourceNo}</> : '—'}</Info>
        <Info label="Người ghi">{e.createdByName ?? 'Hệ thống'} · {fmtDateTime(e.createdAt)}</Info>
        {e.reversesId && <Info label="Đảo của"><Link to={`/gl/journal/${e.reversesId}`} className="text-primary hover:underline">{e.reversesNo}</Link></Info>}
        {e.reversedById && <Info label="Bị đảo bởi"><Link to={`/gl/journal/${e.reversedById}`} className="text-primary hover:underline">{e.reversedByNo}</Link></Info>}
      </dl></CardBody></Card>
      <Card><DataTable caption={`Dòng bút toán ${e.entryNo}`} columns={columns} data={paged(e.lines)} rowKey={l => l.id}
        mobileCard={l => <div className="flex justify-between gap-2"><p className="font-medium">{l.accountCode}</p>
          <span className="tabular-nums">{l.debit ? `Nợ ${fmtMoney(l.debit)}` : `Có ${fmtMoney(l.credit)}`}</span></div>} /></Card>
      <ConfirmDialog open={reversing} onClose={() => setReversing(false)} title="Đảo bút toán" tone="danger" confirmLabel="Ghi bút toán đảo" requireReason
        message="Hệ thống ghi một bút toán ngược bên Nợ/Có vào ngày hôm nay; bút toán gốc giữ nguyên để tra soát."
        onConfirm={async reason => {
          const r = await glApi.reverse(id, reason!, null);
          qc.invalidateQueries({ queryKey: ['gl-entry', id] }); qc.invalidateQueries({ queryKey: ['gl-entries'] });
          toast.success(`Đã ghi bút toán đảo ${r.entryNo}.`);
        }} />
    </>
  );
}
