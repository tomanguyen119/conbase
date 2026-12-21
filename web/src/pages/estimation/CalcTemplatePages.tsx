import { useState } from 'react';
import { useNavigate, useParams } from 'react-router-dom';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query';
import { ArrowDown, ArrowUp, Archive, CheckCircle2, Copy, FlaskConical, Plus, Save, Trash2 } from 'lucide-react';
import { Alert, Badge, Button, Card, CardHeader, Checkbox, EmptyState, ErrorState, Field, IconButton, Input, Modal, PageLoader, Select, Textarea, cx, toast } from '../../design-system';
import { DataTable, type Column } from '../../components/DataTable';
import { PageHeader } from '../../components/PageHeader';
import { SearchBox } from '../../components/SearchBox';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { Can } from '../../components/Can';
import { useCan } from '../../hooks/usePermission';
import { useListState } from '../../hooks/useListState';
import { useCrumb } from '../../stores/breadcrumbStore';
import { calcTemplateApi } from '../../services/estimationApi';
import { estLibraryApi } from '../../services/estLibraryApi';
import { HttpError } from '../../services/http';
import type { CalcTemplateDto, CalcTemplateLineInput, CalcTemplateListItem, CalcTestResult, CalcVariableInput } from '../../types/estimation';
import { P } from '../../types/permissions';
import { fmtDate, fmtNumber, parseNumber } from '../../utils/format';
import { calcTemplateStatus } from '../../utils/labels';
import { usesRate, variableKindLabel } from '../../modules/estimation/EstimateCalcDialogs';

const St = ({ s }: { s: string }) => <Badge tone={calcTemplateStatus[s]?.tone}>{calcTemplateStatus[s]?.label ?? s}</Badge>;
const VARS = 'T (chi phí trực tiếp), VL, NC, M (vật liệu, nhân công, máy từ phân tích đơn giá), K = T − VL − NC − M, RATE (tỷ lệ % của khoản), mã các biến đầu vào khai báo bên dưới, mã các khoản phía trên';

/** Mẫu tổng hợp kinh phí (docs/19 §5.7): versioned, a draft is edited, an active one is read-only (new version to change), the compatible one is the system's. */
export function CalcTemplateListPage() {
  const nav = useNavigate();
  const { params, update, toggleSort } = useListState();
  const [all, setAll] = useState(false);
  const q = useQuery({ queryKey: ['calc-templates', params, all], queryFn: () => calcTemplateApi.list({ ...params, latestOnly: !all }), placeholderData: keepPreviousData });
  const [open, setOpen] = useState(false);
  const columns: Column<CalcTemplateListItem>[] = [
    { key: 'code', header: 'Mã mẫu', sortKey: 'templateCode', cell: r => <span className="whitespace-nowrap font-medium text-primary">{r.templateCode} <span className="text-xs text-ink-muted">v{r.versionNo}</span></span> },
    { key: 'name', header: 'Tên mẫu', sortKey: 'templateName', cell: r => <div className="max-w-md"><p className="truncate">{r.templateName}</p>
      {r.isCompat && <p className="text-xs text-ink-muted">Công thức cũ – hệ thống tạo, chỉ đọc</p>}</div> },
    { key: 'legal', header: 'Văn bản', hideBelow: 'lg', cell: r => r.legalDocNo ?? '—' },
    { key: 'lines', header: 'Khoản', align: 'right', hideBelow: 'md', cell: r => <span className="tabular-nums">{r.lines}</span> },
    { key: 'used', header: 'Đã dùng', align: 'right', hideBelow: 'md', cell: r => <span className="tabular-nums">{fmtNumber(r.usedBy)}</span> },
    { key: 'st', header: 'Trạng thái', sortKey: 'status', cell: r => <St s={r.status} /> },
  ];
  return (
    <>
      <PageHeader title="Mẫu tổng hợp kinh phí" subtitle="Cấu trúc bảng tổng hợp chi phí của dự toán: các khoản, công thức theo T, VL, NC, M, tỷ lệ và làm tròn. Tỷ lệ theo văn bản pháp lý do người lập nhập – hệ thống không tự đặt."
        actions={<Can perm={P.est.templateManage}><Button icon={<Plus className="h-4 w-4" />} onClick={() => setOpen(true)}>Tạo mẫu</Button></Can>} />
      <Card>
        <div className="flex flex-col gap-3 border-b border-line p-4 lg:flex-row lg:items-center">
          <SearchBox value={(params.search as string) ?? ''} onChange={v => update({ search: v })} placeholder="Tìm theo mã, tên mẫu…" label="Tìm mẫu" />
          <Select aria-label="Lọc theo trạng thái" value={(params.status as string) ?? ''} onChange={e => update({ status: e.target.value || undefined })} className="lg:w-44">
            <option value="">Mọi trạng thái</option>{Object.entries(calcTemplateStatus).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}</Select>
          <Checkbox label="Hiện mọi phiên bản" checked={all} onChange={setAll} />
        </div>
        <DataTable caption="Danh sách mẫu tổng hợp kinh phí" columns={columns} data={q.data} loading={q.isFetching} error={q.error} onRetry={() => q.refetch()} rowKey={r => r.id}
          onRowClick={r => nav(`/est-calc-templates/${r.id}`)} sort={params.sort as string} desc={params.desc as boolean} onSort={toggleSort}
          onPage={p => update({ page: p }, false)} onPageSize={s => update({ pageSize: s })}
          empty={<EmptyState title="Chưa có mẫu" description="Tạo mẫu từ cấu trúc thường dùng rồi nhập tỷ lệ theo văn bản áp dụng." />}
          mobileCard={r => (
            <div>
              <div className="flex justify-between gap-2"><p className="truncate font-medium">{r.templateCode} v{r.versionNo} · {r.templateName}</p><St s={r.status} /></div>
              <p className="text-xs text-ink-muted">{r.lines} khoản · đã dùng {fmtNumber(r.usedBy)}{r.legalDocNo ? ` · ${r.legalDocNo}` : ''}</p>
            </div>
          )} />
      </Card>
      {open && <CreateTemplateDialog onClose={() => setOpen(false)} onCreated={t => nav(`/est-calc-templates/${t.id}`)} />}
    </>
  );
}

function CreateTemplateDialog({ onClose, onCreated }: { onClose: () => void; onCreated: (t: CalcTemplateDto) => void }) {
  const [f, setF] = useState({ code: '', name: '', skeleton: true });
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  const save = async () => {
    setBusy(true); setErrs({});
    try {
      const t = await calcTemplateApi.create({ templateCode: f.code, templateName: f.name, fileType: null, legalDocumentId: null, defaultRoundDecimals: 0, description: null,
        lines: f.skeleton ? null : [{ lineCode: 'TT', lineName: 'Chi phí trực tiếp', formula: 'T', ratePct: null, roundDecimals: null, isVisible: true, note: null }],
        fromSkeleton: f.skeleton, rowVersion: null });
      toast.success('Đã tạo mẫu nháp.'); onCreated(t);
    } catch (e) { if (e instanceof HttpError) setErrs({ ...e.fieldErrors, _: e.message }); else toast.error(e); } finally { setBusy(false); }
  };
  return (
    <Modal open onClose={onClose} size="md" title="Tạo mẫu tổng hợp kinh phí"
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Tạo</Button></>}>
      {errs._ && <Alert tone="danger" className="mb-3">{errs._}</Alert>}
      <div className="grid gap-3">
        <Field label="Mã mẫu" required error={errs.templateCode}><Input value={f.code} onChange={e => setF({ ...f, code: e.target.value })} /></Field>
        <Field label="Tên mẫu" required error={errs.templateName}><Input value={f.name} onChange={e => setF({ ...f, name: e.target.value })} /></Field>
        <Checkbox label="Bắt đầu từ cấu trúc thường dùng (TT, C, TL, G, GTGT, GXD) – mọi tỷ lệ để trống" checked={f.skeleton} onChange={v => setF({ ...f, skeleton: v })} />
      </div>
    </Modal>
  );
}

interface LineForm { k: number; lineCode: string; lineName: string; formula: string; ratePct: string; roundDecimals: string; isVisible: boolean; note: string }
let lk = 0;
const toForm = (t: CalcTemplateDto): LineForm[] => t.lines.map(l => ({
  k: ++lk, lineCode: l.lineCode, lineName: l.lineName, formula: l.formula, ratePct: l.ratePct == null ? '' : String(l.ratePct).replace('.', ','),
  roundDecimals: l.roundDecimals == null ? '' : String(l.roundDecimals), isVisible: l.isVisible, note: l.note ?? '',
}));
const toInput = (lines: LineForm[]): CalcTemplateLineInput[] => lines.map(l => ({
  lineCode: l.lineCode.trim(), lineName: l.lineName.trim(), formula: l.formula.trim(), ratePct: l.ratePct.trim() ? parseNumber(l.ratePct) : null,
  roundDecimals: l.roundDecimals.trim() ? Number(l.roundDecimals) : null, isVisible: l.isVisible, note: l.note.trim() || null,
}));

/** D4-01: an input the enterprise declares (chi phí thiết bị, QLDA, tư vấn, khác, chỉ số giá…) – its value is entered when the estimate is made. */
export interface VariableForm { k: number; variableCode: string; variableName: string; valueKind: string; isRequired: boolean; note: string }
export const toVariableForm = (t: CalcTemplateDto): VariableForm[] => (t.variables ?? []).map(v => ({
  k: ++lk, variableCode: v.variableCode, variableName: v.variableName, valueKind: v.valueKind, isRequired: v.isRequired, note: v.note ?? '',
}));
export const toVariableInput = (vars: VariableForm[]): CalcVariableInput[] => vars.map(v => ({
  variableCode: v.variableCode.trim().toUpperCase(), variableName: v.variableName.trim(), valueKind: v.valueKind,
  isRequired: v.valueKind === 'INDEX' ? true : v.isRequired, note: v.note.trim() || null,
}));

export function CalcTemplateDetailPage() {
  const id = Number(useParams().id);
  const nav = useNavigate();
  const qc = useQueryClient();
  const canManage = useCan(P.est.templateManage);
  const q = useQuery({ queryKey: ['calc-template', id], queryFn: () => calcTemplateApi.get(id), gcTime: 0 });
  const legal = useQuery({ queryKey: ['legal-docs-all'], queryFn: () => estLibraryApi.legalDocs({}), enabled: canManage });
  const [loadedFor, setLoadedFor] = useState<unknown>(null);
  const [head, setHead] = useState({ code: '', name: '', fileType: '', legal: '', round: '', description: '' });
  const [lines, setLines] = useState<LineForm[]>([]);
  const [vars, setVars] = useState<VariableForm[]>([]);
  const [sampleValues, setSampleValues] = useState<Record<string, string>>({});
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  const [confirm, setConfirm] = useState<null | 'activate' | 'retire' | 'version' | 'delete'>(null);
  const [sample, setSample] = useState({ t: '1000000000', vl: '600000000', nc: '250000000', m: '100000000' });
  const [test, setTest] = useState<CalcTestResult | null>(null);
  const t = q.data;
  if (t && loadedFor !== t) {
    setLoadedFor(t);
    setHead({ code: t.templateCode, name: t.templateName, fileType: t.fileType ?? '', legal: t.legalDocumentId ? String(t.legalDocumentId) : '',
      round: t.defaultRoundDecimals == null ? '' : String(t.defaultRoundDecimals), description: t.description ?? '' });
    setLines(toForm(t)); setVars(toVariableForm(t)); setErrs({}); setTest(null);
  }
  useCrumb(`/est-calc-templates/${id}`, t ? `${t.templateCode} v${t.versionNo}` : undefined);
  if (q.isLoading) return <PageLoader />;
  if (q.error || !t) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const editable = canManage && t.editable;
  const set = (i: number, patch: Partial<LineForm>) => { setLines(ls => ls.map((l, k) => (k === i ? { ...l, ...patch } : l))); setTest(null); };
  const setVar = (i: number, patch: Partial<VariableForm>) => { setVars(vs => vs.map((v, k) => (k === i ? { ...v, ...patch } : v))); setTest(null); };
  const move = (i: number, d: -1 | 1) => setLines(ls => { const n = [...ls]; const j = i + d; if (j < 0 || j >= n.length) return n; [n[i], n[j]] = [n[j], n[i]]; return n; });
  const fail = (e: unknown) => { if (e instanceof HttpError) setErrs({ ...e.fieldErrors, _: e.message }); else toast.error(e); };
  const reload = (d: CalcTemplateDto) => { qc.setQueryData(['calc-template', d.id], d); qc.invalidateQueries({ queryKey: ['calc-templates'] }); qc.invalidateQueries({ queryKey: ['calc-templates-active'] }); };

  const save = async () => {
    setBusy(true); setErrs({});
    try {
      const d = await calcTemplateApi.update(id, { templateCode: head.code, templateName: head.name, fileType: head.fileType || null, legalDocumentId: head.legal ? Number(head.legal) : null,
        defaultRoundDecimals: head.round.trim() ? Number(head.round) : null, description: head.description || null, lines: toInput(lines), fromSkeleton: false, rowVersion: t.rowVersion,
        variables: toVariableInput(vars) });
      reload(d); toast.success('Đã lưu mẫu.');
    } catch (e) { fail(e); } finally { setBusy(false); }
  };
  const runTest = async () => {
    setErrs({});
    const v = (s: string) => parseNumber(s) ?? 0;
    try {
      const values: Record<string, number> = {};
      for (const x of vars) { const s = (sampleValues[x.variableCode.trim().toUpperCase()] ?? '').trim(); if (s) values[x.variableCode.trim().toUpperCase()] = parseNumber(s) ?? 0; }
      setTest(await calcTemplateApi.test(null, { t: v(sample.t), vl: v(sample.vl), nc: v(sample.nc), m: v(sample.m), rates: null, lines: toInput(lines),
        defaultRoundDecimals: head.round.trim() ? Number(head.round) : null, values, variables: toVariableInput(vars) }));
    } catch (e) { fail(e); }
  };
  const actions = {
    activate: { title: 'Áp dụng mẫu', msg: 'Mẫu đã áp dụng là chỉ đọc và dùng được để lập dự toán. Muốn sửa phải tạo phiên bản mới.', label: 'Áp dụng',
      run: async () => { reload(await calcTemplateApi.activate(id, t.rowVersion)); toast.success('Đã áp dụng mẫu.'); } },
    retire: { title: 'Ngừng áp dụng', msg: 'Dự toán đã lập theo mẫu giữ nguyên; không lập dự toán mới theo mẫu này được nữa.', label: 'Ngừng áp dụng',
      run: async () => { reload(await calcTemplateApi.retire(id, t.rowVersion)); toast.success('Đã ngừng áp dụng.'); } },
    version: { title: 'Tạo phiên bản mới', msg: 'Sao chép mẫu thành phiên bản nháp mới để điều chỉnh. Phiên bản hiện tại giữ nguyên.', label: 'Tạo phiên bản',
      run: async () => { const d = await calcTemplateApi.newVersion(id); qc.invalidateQueries({ queryKey: ['calc-templates'] }); toast.success('Đã tạo phiên bản mới.'); nav(`/est-calc-templates/${d.id}`); } },
    delete: { title: 'Xóa mẫu nháp', msg: 'Xóa mẫu nháp chưa được dùng. Không hoàn tác được.', label: 'Xóa',
      run: async () => { await calcTemplateApi.remove(id, t.rowVersion); qc.invalidateQueries({ queryKey: ['calc-templates'] }); toast.success('Đã xóa mẫu.'); nav('/est-calc-templates'); } },
  } as const;
  const varErr = (i: number) => errs[`variables[${i}]`];
  const lineErr = (i: number) => errs[`rows[${i}].formula`] ?? errs[`rows[${i}].ratePct`] ?? errs[`rows[${i}].lineCode`] ?? errs[`rows[${i}].lineName`];
  const cell = 'h-8 w-full rounded border border-line bg-surface px-1.5 text-sm outline-none focus:border-primary focus:ring-2 focus:ring-primary/30 disabled:bg-slate-50';
  return (
    <>
      <PageHeader title={t.templateName}
        meta={<><Badge>{t.templateCode}</Badge><Badge tone="neutral">Phiên bản {t.versionNo}</Badge><St s={t.status} />{t.isCompat && <Badge tone="info">Tương thích</Badge>}
          {t.hasNewerVersion && <Badge tone="warning">Đã có phiên bản mới hơn</Badge>}</>}
        subtitle={<>Đã dùng cho {fmtNumber(t.usedBy)} dự toán · tạo {fmtDate(t.createdAt)}{t.legalDocNo && <> · căn cứ {t.legalDocNo}</>}</>}
        actions={canManage && !t.isCompat && <>
          {editable && <Button icon={<Save className="h-4 w-4" />} loading={busy} onClick={save}>Lưu</Button>}
          {t.status === 'DRAFT' && <Button variant="success" icon={<CheckCircle2 className="h-4 w-4" />} onClick={() => setConfirm('activate')}>Áp dụng</Button>}
          {t.status === 'ACTIVE' && <Button variant="secondary" icon={<Archive className="h-4 w-4" />} onClick={() => setConfirm('retire')}>Ngừng áp dụng</Button>}
          {t.status !== 'DRAFT' && !t.hasNewerVersion && <Button variant="secondary" icon={<Copy className="h-4 w-4" />} onClick={() => setConfirm('version')}>Phiên bản mới</Button>}
          {t.status === 'DRAFT' && t.usedBy === 0 && <Button variant="ghost" icon={<Trash2 className="h-4 w-4" />} onClick={() => setConfirm('delete')}>Xóa</Button>}
        </>} />
      {errs._ && <Alert tone="danger" className="mb-3">{errs._}</Alert>}
      {!editable && <Alert tone="info" className="mb-3">{t.isCompat ? 'Mẫu tương thích do hệ thống tạo, tái hiện công thức cũ – chỉ đọc.' : t.status === 'DRAFT' ? 'Bạn chỉ có quyền xem.' : 'Mẫu đã áp dụng/ngừng áp dụng là chỉ đọc – tạo phiên bản mới để điều chỉnh.'}</Alert>}
      <div className="space-y-4">
        <Card>
          <div className="grid gap-3 p-4 sm:grid-cols-6">
            <Field label="Mã mẫu" className="sm:col-span-2" error={errs.templateCode}><Input value={head.code} disabled={!editable} onChange={e => setHead({ ...head, code: e.target.value })} /></Field>
            <Field label="Tên mẫu" className="sm:col-span-4" error={errs.templateName}><Input value={head.name} disabled={!editable} onChange={e => setHead({ ...head, name: e.target.value })} /></Field>
            <Field label="Văn bản căn cứ" className="sm:col-span-3" error={errs.legalDocumentId}>
              <Select value={head.legal} disabled={!editable} onChange={e => setHead({ ...head, legal: e.target.value })}>
                <option value="">—</option>
                {t.legalDocumentId && !legal.data?.some(d => d.id === t.legalDocumentId) && <option value={t.legalDocumentId}>{t.legalDocNo}</option>}
                {legal.data?.map(d => <option key={d.id} value={d.id}>{d.docNo} – {d.title}</option>)}</Select></Field>
            <Field label="Loại hồ sơ" className="sm:col-span-1" error={errs.fileType}><Input value={head.fileType} disabled={!editable} onChange={e => setHead({ ...head, fileType: e.target.value })} /></Field>
            <Field label="Làm tròn mặc định" hint="Số chữ số thập phân" className="sm:col-span-2" error={errs.defaultRoundDecimals}>
              <Input inputMode="numeric" value={head.round} disabled={!editable} onChange={e => setHead({ ...head, round: e.target.value })} /></Field>
            <Field label="Mô tả" className="sm:col-span-6" error={errs.description}><Textarea rows={2} value={head.description} disabled={!editable} onChange={e => setHead({ ...head, description: e.target.value })} /></Field>
          </div>
        </Card>
        <Card>
          <CardHeader title="Biến đầu vào" subtitle="Các giá trị doanh nghiệp nhập khi lập dự toán / tổng mức đầu tư (chi phí thiết bị, quản lý dự án, tư vấn, chi phí khác, chỉ số giá…). Mã biến dùng được trong công thức. Hệ thống không đặt sẵn giá trị." />
          {vars.length > 0 && <div className="overflow-x-auto">
            <table className="w-full min-w-[760px] text-left text-sm">
              <caption className="sr-only">Biến đầu vào của mẫu</caption>
              <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr>
                <th className="px-2 py-2">Mã</th><th className="px-2 py-2">Tên</th><th className="px-2 py-2">Loại</th><th className="px-2 py-2 text-center">Bắt buộc</th><th className="px-2 py-2">Ghi chú</th>
                {editable && <th className="px-2 py-2"><span className="sr-only">Thao tác</span></th>}</tr></thead>
              <tbody className="divide-y divide-line">{vars.map((v, i) => (
                <tr key={v.k} className={cx(varErr(i) && 'bg-rose-50')}>
                  <td className="w-28 px-2 py-1"><input aria-label={`Mã biến ${i + 1}`} disabled={!editable} value={v.variableCode} onChange={e => setVar(i, { variableCode: e.target.value.toUpperCase() })} className={cx(cell, 'font-mono')} />
                    {varErr(i) && <p className="text-xs text-danger" role="alert">{varErr(i)}</p>}</td>
                  <td className="px-2 py-1"><input aria-label={`Tên biến ${i + 1}`} disabled={!editable} value={v.variableName} onChange={e => setVar(i, { variableName: e.target.value })} className={cell} /></td>
                  <td className="w-36 px-2 py-1"><select aria-label={`Loại biến ${i + 1}`} disabled={!editable} value={v.valueKind} onChange={e => setVar(i, { valueKind: e.target.value })} className={cell}>
                    {Object.entries(variableKindLabel).map(([k, l]) => <option key={k} value={k}>{l}</option>)}</select></td>
                  <td className="px-2 py-1 text-center"><input type="checkbox" aria-label={`Biến ${i + 1} bắt buộc`} disabled={!editable || v.valueKind === 'INDEX'}
                    checked={v.valueKind === 'INDEX' || v.isRequired} onChange={e => setVar(i, { isRequired: e.target.checked })} className="h-4 w-4 accent-primary" /></td>
                  <td className="px-2 py-1"><input aria-label={`Ghi chú biến ${i + 1}`} disabled={!editable} value={v.note} onChange={e => setVar(i, { note: e.target.value })} className={cell} /></td>
                  {editable && <td className="px-2 py-1"><IconButton label={`Xóa biến ${i + 1}`} onClick={() => setVars(vs => vs.filter((_, k) => k !== i))}><Trash2 className="h-4 w-4" /></IconButton></td>}
                </tr>))}</tbody>
            </table>
          </div>}
          {vars.length === 0 && <p className="px-4 py-3 text-sm text-ink-muted">Mẫu không có biến đầu vào – chỉ tính từ T, VL, NC, M.</p>}
          {errs.variables && <p className="px-4 py-2 text-sm text-danger" role="alert">{errs.variables}</p>}
          {editable && <div className="p-3"><Button size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />}
            onClick={() => setVars(vs => [...vs, { k: ++lk, variableCode: '', variableName: '', valueKind: 'AMOUNT', isRequired: true, note: '' }])}>Thêm biến</Button></div>}
        </Card>
        <Card>
          <CardHeader title="Các khoản chi phí" subtitle={`Công thức dùng: ${VARS}. Hàm ROUND, MIN, MAX, ABS, IF. Khoản cuối cùng là tổng dự toán.`} />
          <div className="overflow-x-auto">
            <table className="w-full min-w-[980px] text-left text-sm">
              <caption className="sr-only">Các khoản của mẫu</caption>
              <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr>
                <th className="px-2 py-2">#</th><th className="px-2 py-2">Mã</th><th className="px-2 py-2">Tên khoản</th><th className="px-2 py-2">Công thức</th>
                <th className="px-2 py-2 text-right">Tỷ lệ %</th><th className="px-2 py-2 text-right">Làm tròn</th><th className="px-2 py-2 text-center">Hiện</th><th className="px-2 py-2">Ghi chú</th>
                {editable && <th className="px-2 py-2"><span className="sr-only">Thao tác</span></th>}</tr></thead>
              <tbody className="divide-y divide-line">{lines.map((l, i) => (
                <tr key={l.k} className={cx(lineErr(i) && 'bg-rose-50')}>
                  <td className="px-2 py-1 text-xs text-ink-muted">{i + 1}</td>
                  <td className="w-24 px-2 py-1"><input aria-label={`Mã khoản ${i + 1}`} disabled={!editable} value={l.lineCode} onChange={e => set(i, { lineCode: e.target.value.toUpperCase() })} className={cx(cell, 'font-mono')} /></td>
                  <td className="px-2 py-1"><input aria-label={`Tên khoản ${i + 1}`} disabled={!editable} value={l.lineName} onChange={e => set(i, { lineName: e.target.value })} className={cell} /></td>
                  <td className="min-w-[200px] px-2 py-1"><input aria-label={`Công thức khoản ${i + 1}`} disabled={!editable} value={l.formula} onChange={e => set(i, { formula: e.target.value })} className={cx(cell, 'font-mono')} />
                    {lineErr(i) && <p className="text-xs text-danger" role="alert">{lineErr(i)}</p>}</td>
                  <td className="w-24 px-2 py-1"><input aria-label={`Tỷ lệ khoản ${i + 1}`} disabled={!editable || !usesRate(l.formula)} value={l.ratePct} inputMode="decimal"
                    placeholder={usesRate(l.formula) ? 'nhập khi lập' : ''} onChange={e => set(i, { ratePct: e.target.value })} className={cx(cell, 'text-right tabular-nums')} /></td>
                  <td className="w-20 px-2 py-1"><input aria-label={`Làm tròn khoản ${i + 1}`} disabled={!editable} value={l.roundDecimals} inputMode="numeric" onChange={e => set(i, { roundDecimals: e.target.value })} className={cx(cell, 'text-right')} /></td>
                  <td className="px-2 py-1 text-center"><input type="checkbox" aria-label={`Hiện khoản ${i + 1}`} disabled={!editable} checked={l.isVisible} onChange={e => set(i, { isVisible: e.target.checked })} className="h-4 w-4 accent-primary" /></td>
                  <td className="px-2 py-1"><input aria-label={`Ghi chú khoản ${i + 1}`} disabled={!editable} value={l.note} onChange={e => set(i, { note: e.target.value })} className={cell} /></td>
                  {editable && <td className="whitespace-nowrap px-2 py-1">
                    <IconButton label={`Chuyển khoản ${i + 1} lên`} disabled={i === 0} onClick={() => move(i, -1)}><ArrowUp className="h-4 w-4" /></IconButton>
                    <IconButton label={`Chuyển khoản ${i + 1} xuống`} disabled={i === lines.length - 1} onClick={() => move(i, 1)}><ArrowDown className="h-4 w-4" /></IconButton>
                    <IconButton label={`Xóa khoản ${i + 1}`} onClick={() => setLines(ls => ls.filter((_, k) => k !== i))}><Trash2 className="h-4 w-4" /></IconButton></td>}
                </tr>))}</tbody>
            </table>
          </div>
          {errs.lines && <p className="px-4 py-2 text-sm text-danger" role="alert">{errs.lines}</p>}
          {editable && <div className="p-3"><Button size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />}
            onClick={() => setLines(ls => [...ls, { k: ++lk, lineCode: '', lineName: '', formula: '', ratePct: '', roundDecimals: '', isVisible: true, note: '' }])}>Thêm khoản</Button></div>}
        </Card>
        <Card>
          <CardHeader title="Chạy thử" subtitle="Tính mẫu (kể cả thay đổi chưa lưu) trên số liệu mẫu – không ghi dữ liệu. Khoản có RATE chưa có tỷ lệ sẽ báo thiếu." />
          <div className="grid gap-3 p-4 sm:grid-cols-5">
            {(['t', 'vl', 'nc', 'm'] as const).map(k => <Field key={k} label={k.toUpperCase()}><Input inputMode="decimal" value={sample[k]} onChange={e => { setSample({ ...sample, [k]: e.target.value }); setTest(null); }} /></Field>)}
            {vars.filter(v => v.variableCode.trim()).map(v => { const c = v.variableCode.trim().toUpperCase(); return <Field key={`v-${v.k}`} label={c}>
              <Input inputMode="decimal" aria-label={`Giá trị thử ${c}`} value={sampleValues[c] ?? ''} onChange={e => { setSampleValues({ ...sampleValues, [c]: e.target.value }); setTest(null); }} /></Field>; })}
            <div className="flex items-end"><Button variant="secondary" icon={<FlaskConical className="h-4 w-4" />} onClick={runTest}>Chạy thử</Button></div>
          </div>
          {test && <div className="px-4 pb-4">
            {!test.ok && <Alert tone="warning" className="mb-2">{test.error}{test.errorLine ? ` (khoản ${test.errorLine})` : ''}</Alert>}
            {test.problems.length > 0 && <ul className="mb-2 list-disc pl-5 text-sm text-amber-800">{test.problems.map(p => <li key={p}>{p}</li>)}</ul>}
            {test.lines.length > 0 && <table className="w-full text-left text-sm">
              <caption className="sr-only">Kết quả chạy thử</caption>
              <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr><th className="px-2 py-2">Khoản</th><th className="px-2 py-2 text-right">Tỷ lệ</th><th className="px-2 py-2 text-right">Giá trị</th></tr></thead>
              <tbody className="divide-y divide-line">{test.lines.map(l => <tr key={l.lineCode} className={cx(!l.isVisible && 'text-ink-muted')}>
                <td className="px-2 py-1"><span className="font-mono text-xs">{l.lineCode}</span> {l.lineName}</td><td className="px-2 py-1 text-right tabular-nums">{l.ratePct == null ? '' : `${fmtNumber(l.ratePct)}%`}</td>
                <td className="px-2 py-1 text-right tabular-nums">{fmtNumber(l.amount)}</td></tr>)}</tbody>
              {test.total != null && <tfoot><tr className="border-t-2 border-line font-semibold"><td colSpan={2} className="px-2 py-2 text-right">Tổng</td><td className="px-2 py-2 text-right tabular-nums">{fmtNumber(test.total)}</td></tr></tfoot>}
            </table>}
          </div>}
        </Card>
      </div>
      {confirm && <ConfirmDialog open onClose={() => setConfirm(null)} title={actions[confirm].title} message={actions[confirm].msg} confirmLabel={actions[confirm].label}
        tone={confirm === 'delete' || confirm === 'retire' ? 'danger' : 'primary'} onConfirm={actions[confirm].run} />}
    </>
  );
}
