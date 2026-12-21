import { useMemo, useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Copy, Download, FileSpreadsheet, GitCompare, Hash, History, ListTree, Save, Trash2, Upload } from 'lucide-react';
import { Alert, Badge, Button, EmptyState, ErrorState, Field, IconButton, Input, Modal, Select, Skeleton, Textarea, toast } from '../../design-system';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { useCan } from '../../hooks/usePermission';
import { projectApi } from '../../services/api';
import { boqApi } from '../../services/commercialApi';
import { wbsApi } from '../../services/operationsApi';
import { HttpError } from '../../services/http';
import type { WbsCompareResult, WbsImportResult, WbsItemDto, WbsMoveItem } from '../../types/operations';
import { P } from '../../types/permissions';
import { fmtDate, fmtDateTime, fmtNumber, fmtPercent } from '../../utils/format';
import { baselineStatus } from '../projects/lifecycle';

// WBS Builder (V062): the tools around the project WBS – move, copy, BOQ, Excel, templates, versions. Every action is checked again by the server.

const errMsg = (e: unknown) => (e instanceof HttpError ? e.message : String(e));
export const MAX_WBS_LEVELS = 10;

/** Ids of an item and everything below it. */
export function subtreeIds(items: WbsItemDto[], id: number): Set<number> {
  const out = new Set<number>([id]);
  let grew = true;
  while (grew) { grew = false; for (const x of items) if (x.parentId != null && out.has(x.parentId) && !out.has(x.id)) { out.add(x.id); grew = true; } }
  return out;
}

/** Levels below an item (0 for a leaf). */
export function subtreeDepth(items: WbsItemDto[], id: number): number {
  const kids = items.filter(x => x.parentId === id);
  return kids.length === 0 ? 0 : 1 + Math.max(...kids.map(k => subtreeDepth(items, k.id)));
}

/** Swaps an item with its previous / next sibling (keyboard / button alternative to drag and drop). Returns the move batch, or null at the edge. */
export function reorderBatch(items: WbsItemDto[], item: WbsItemDto, dir: -1 | 1): WbsMoveItem[] | null {
  const siblings = items.filter(x => x.parentId === item.parentId).sort((a, b) => a.sortOrder - b.sortOrder || a.wbsCode.localeCompare(b.wbsCode));
  const i = siblings.findIndex(x => x.id === item.id);
  const j = i + dir;
  if (i < 0 || j < 0 || j >= siblings.length) return null;
  const order = siblings.map(x => x.id);
  [order[i], order[j]] = [order[j], order[i]];
  return order.map((id, k) => ({ id, parentId: item.parentId, sortOrder: (k + 1) * 10 }));
}

/** Parents an item may move under: not itself or below it, active, without progress reports, depth ≤ 10 after the move. */
export function moveTargets(items: WbsItemDto[], item: WbsItemDto): WbsItemDto[] {
  const banned = subtreeIds(items, item.id);
  const depth = subtreeDepth(items, item.id);
  return items.filter(x => !banned.has(x.id) && x.status === 'ACTIVE' && x.verifiedEntries === 0 && x.pendingEntries === 0 && x.level + 1 + depth <= MAX_WBS_LEVELS);
}

/**
 * Drag and drop (V069): dropping an item on another makes it the last child of that item; dropping on the root zone (null) makes it a top-level item.
 * Returns the move batch, or null when the drop is not allowed (onto itself / its own branch, a stopped item, an item with progress, too deep, no change).
 */
export function dropBatch(items: WbsItemDto[], dragged: WbsItemDto, targetId: number | null): WbsMoveItem[] | null {
  if (targetId === dragged.parentId) return null;
  if (targetId != null && !moveTargets(items, dragged).some(t => t.id === targetId)) return null;
  const last = Math.max(0, ...items.filter(x => x.parentId === targetId).map(x => x.sortOrder));
  return [{ id: dragged.id, parentId: targetId, sortOrder: last + 10 }];
}

/** The code a pattern gives to the first items of levels 1–3 (preview in the settings dialog; the server suggests the real next code). */
export function patternExample(pattern: string, projectCode = 'DA001'): string[] {
  const tokens = [...pattern.matchAll(/\{(PROJECT|L(\d+)(?::(0+))?)\}/g)];
  const out: string[] = [];
  let code = '';
  let cursor = 0;
  for (const t of tokens) {
    const literal = pattern.slice(cursor, t.index);
    cursor = (t.index ?? 0) + t[0].length;
    if (t[1] === 'PROJECT') { code += literal + projectCode; continue; }
    code += literal + '1'.padStart(t[3]?.length ?? 2, '0');
    out.push(code);
  }
  return out.slice(0, 3);
}

function useRefresh(projectId: number) {
  const qc = useQueryClient();
  return () => { qc.invalidateQueries({ queryKey: ['progress', projectId] }); qc.invalidateQueries({ queryKey: ['project', projectId] }); qc.invalidateQueries({ queryKey: ['wbs-baselines', projectId] }); };
}

function ParentSelect({ items, value, onChange, label = 'Đặt dưới hạng mục', id }: { items: WbsItemDto[]; value: string; onChange: (v: string) => void; label?: string; id?: string }) {
  return (
    <Field label={label} hint="Để trống = cấp gốc của dự án">
      <Select id={id} value={value} onChange={e => onChange(e.target.value)}>
        <option value="">— Gốc dự án —</option>
        {items.filter(x => x.status === 'ACTIVE').map(x => <option key={x.id} value={x.id}>{' '.repeat((x.level - 1) * 3)}{x.wbsCode} – {x.wbsName}</option>)}
      </Select>
    </Field>
  );
}

// ---- move ---------------------------------------------------------------------------------------------------------------------

export function WbsMoveDialog({ projectId, item, items, onClose }: { projectId: number; item: WbsItemDto; items: WbsItemDto[]; onClose: () => void }) {
  const refresh = useRefresh(projectId);
  const targets = useMemo(() => moveTargets(items, item), [items, item]);
  const [parent, setParent] = useState(item.parentId ? String(item.parentId) : '');
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const save = async () => {
    const parentId = parent ? Number(parent) : null;
    if (parentId === item.parentId) { onClose(); return; }
    const last = Math.max(0, ...items.filter(x => x.parentId === parentId).map(x => x.sortOrder));
    setBusy(true);
    try { await wbsApi.move(projectId, [{ id: item.id, parentId, sortOrder: last + 10 }]); toast.success(`Đã chuyển ${item.wbsCode} cùng các hạng mục con.`); refresh(); onClose(); }
    catch (e) { setErr(errMsg(e)); } finally { setBusy(false); }
  };
  return (
    <Modal open onClose={onClose} title={`Chuyển ${item.wbsCode}`} description="Cả nhánh con đi theo; cấp được tính lại. Không chọn được hạng mục đã có báo cáo tiến độ, đang ngừng dùng hoặc làm cây vượt 10 cấp."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Chuyển</Button></>}>
      {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
      <ParentSelect items={targets} value={parent} onChange={setParent} label="Hạng mục cha mới" />
    </Modal>
  );
}

// ---- copy (project / template) and from BOQ ---------------------------------------------------------------------------------------

export function WbsCopyDialog({ projectId, items, onClose }: { projectId: number; items: WbsItemDto[]; onClose: () => void }) {
  const refresh = useRefresh(projectId);
  const canTemplates = useCan(P.ops.wbsManage);
  const [mode, setMode] = useState<'project' | 'template'>('project');
  const [source, setSource] = useState('');
  const [prefix, setPrefix] = useState('');
  const [parent, setParent] = useState('');
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const [delTpl, setDelTpl] = useState<{ id: number; name: string }>();
  const projects = useQuery({ queryKey: ['projects', 'wbs-copy'], queryFn: () => projectApi.list({ pageSize: 200 }), enabled: mode === 'project' });
  const templates = useQuery({ queryKey: ['wbs-templates'], queryFn: () => wbsApi.templates(), enabled: mode === 'template' && canTemplates });
  const save = async () => {
    if (!source) { setErr(mode === 'project' ? 'Chọn dự án nguồn.' : 'Chọn mẫu WBS.'); return; }
    setBusy(true); setErr('');
    try {
      const r = await wbsApi.copy(projectId, { sourceProjectId: mode === 'project' ? Number(source) : null, templateId: mode === 'template' ? Number(source) : null, codePrefix: prefix.trim() || null, targetParentId: parent ? Number(parent) : null });
      toast.success(`Đã tạo ${r.created} hạng mục.`); refresh(); onClose();
    } catch (e) { setErr(errMsg(e)); } finally { setBusy(false); }
  };
  return (
    <Modal open onClose={onClose} title="Sao chép WBS" size="lg" description="Chỉ chép cấu trúc (mã, tên, loại nút, trọng số, mốc). Ngày, tiến độ, người phụ trách và chứng từ không được chép."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Sao chép</Button></>}>
      {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="Nguồn"><Select value={mode} onChange={e => { setMode(e.target.value as 'project' | 'template'); setSource(''); }}>
          <option value="project">Dự án khác</option><option value="template">Mẫu WBS của công ty</option></Select></Field>
        {mode === 'project'
          ? <Field label="Dự án nguồn" required>{projects.isLoading ? <Skeleton className="h-10" /> : <Select value={source} onChange={e => setSource(e.target.value)}>
              <option value="">— Chọn —</option>{projects.data?.items.filter(p => p.id !== projectId).map(p => <option key={p.id} value={p.id}>{p.projectCode} – {p.projectName}</option>)}</Select>}</Field>
          : <Field label="Mẫu WBS" required>{templates.isLoading ? <Skeleton className="h-10" /> : <Select value={source} onChange={e => setSource(e.target.value)}>
              <option value="">— Chọn —</option>{templates.data?.map(t => <option key={t.id} value={t.id}>{t.templateCode} – {t.templateName} ({t.itemCount})</option>)}</Select>}</Field>}
        <Field label="Tiền tố mã" hint="Thêm vào trước mọi mã để tránh trùng, vd. TP-"><Input value={prefix} maxLength={20} onChange={e => setPrefix(e.target.value)} /></Field>
        <ParentSelect items={items} value={parent} onChange={setParent} />
      </div>
      {mode === 'template' && (templates.data?.length ?? 0) > 0 && (
        <div className="mt-4">
          <p className="mb-1 text-sm font-medium">Mẫu hiện có</p>
          <ul className="divide-y divide-line rounded-lg border border-line">{templates.data!.map(t => (
            <li key={t.id} className="flex items-center gap-3 px-3 py-2 text-sm">
              <span className="min-w-0 flex-1">{t.templateCode} – {t.templateName} <span className="text-ink-muted">· {t.itemCount} hạng mục · {fmtDate(t.createdAt)}{t.createdByName ? ` · ${t.createdByName}` : ''}</span></span>
              <IconButton label={`Xóa mẫu ${t.templateCode}`} onClick={() => setDelTpl({ id: t.id, name: t.templateCode })}><Trash2 className="h-4 w-4" /></IconButton>
            </li>))}</ul>
        </div>)}
      <ConfirmDialog open={!!delTpl} onClose={() => setDelTpl(undefined)} title={`Xóa mẫu ${delTpl?.name ?? ''}`} tone="danger" confirmLabel="Xóa" message="Các dự án đã chép từ mẫu không bị ảnh hưởng."
        onConfirm={async () => { await wbsApi.deleteTemplate(delTpl!.id); toast.success('Đã xóa mẫu.'); if (source === String(delTpl!.id)) setSource(''); await templates.refetch(); }} />
    </Modal>
  );
}

export function WbsFromBoqDialog({ projectId, items, onClose }: { projectId: number; items: WbsItemDto[]; onClose: () => void }) {
  const refresh = useRefresh(projectId);
  const boqs = useQuery({ queryKey: ['boqs', 'project', projectId], queryFn: () => boqApi.list({ projectId, pageSize: 50 }) });
  const [boqId, setBoqId] = useState('');
  const [prefix, setPrefix] = useState('');
  const [parent, setParent] = useState('');
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const save = async () => {
    if (!boqId) { setErr('Chọn BOQ.'); return; }
    setBusy(true); setErr('');
    try { const r = await wbsApi.fromBoq(projectId, { boqId: Number(boqId), codePrefix: prefix.trim() || null, targetParentId: parent ? Number(parent) : null }); toast.success(`Đã tạo ${r.created} hạng mục từ BOQ.`); refresh(); onClose(); }
    catch (e) { setErr(errMsg(e)); } finally { setBusy(false); }
  };
  return (
    <Modal open onClose={onClose} title="Tạo WBS từ BOQ" size="lg" description="Mỗi phần (SECTION) thành một hạng mục, mỗi công tác (WORK) thành một công việc; mã WBS = số hiệu dòng BOQ. BOQ không bị thay đổi."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Tạo</Button></>}>
      {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="BOQ của dự án" required className="sm:col-span-2">{boqs.isLoading ? <Skeleton className="h-10" /> : <Select value={boqId} onChange={e => setBoqId(e.target.value)}>
          <option value="">— Chọn —</option>{boqs.data?.items.map(b => <option key={b.id} value={b.id}>{b.boqNo} – {b.boqName}</option>)}</Select>}</Field>
        <Field label="Tiền tố mã" hint="vd. BOQ-"><Input value={prefix} maxLength={20} onChange={e => setPrefix(e.target.value)} /></Field>
        <ParentSelect items={items} value={parent} onChange={setParent} />
      </div>
    </Modal>
  );
}

// ---- Excel ---------------------------------------------------------------------------------------------------------------------

export function WbsImportDialog({ projectId, onClose }: { projectId: number; onClose: () => void }) {
  const refresh = useRefresh(projectId);
  const [file, setFile] = useState<File | null>(null);
  const [preview, setPreview] = useState<WbsImportResult | null>(null);
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const run = async (apply: boolean) => {
    if (!file) { setErr('Chọn tệp Excel hoặc CSV.'); return; }
    setBusy(true); setErr('');
    try {
      const r = await wbsApi.importExcel(projectId, file, apply);
      if (r.applied) { toast.success(`Đã nhập: ${r.created} mới, ${r.updated} cập nhật.`); refresh(); onClose(); } else setPreview(r);
    } catch (e) { setErr(errMsg(e)); } finally { setBusy(false); }
  };
  const ok = preview && preview.errors.length === 0;
  return (
    <Modal open onClose={onClose} title="Nhập WBS từ Excel" size="lg"
      description="Dùng tệp xuất Excel làm mẫu. Mã mới → thêm hạng mục; mã đã có → cập nhật tên, loại, mô tả, thứ tự, trọng số, ngày kế hoạch, mốc (không đổi mã cha – dùng Chuyển). Có lỗi thì không ghi dòng nào."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button>
        {ok ? <Button loading={busy} onClick={() => run(true)}>Ghi vào WBS</Button> : <Button loading={busy} onClick={() => run(false)}>Kiểm tra tệp</Button>}</>}>
      {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
      <Field label="Tệp (.xlsx, .xls, .csv – tối đa 3.000 dòng)" required>
        <Input type="file" accept=".xlsx,.xls,.csv" onChange={e => { setFile(e.target.files?.[0] ?? null); setPreview(null); }} />
      </Field>
      {preview && (
        <div className="mt-4 space-y-3" aria-live="polite">
          <p className="text-sm">Kết quả kiểm tra: <strong>{preview.created}</strong> hạng mục mới · <strong>{preview.updated}</strong> cập nhật · {preview.unchanged} không đổi.</p>
          {preview.errors.length > 0
            ? <Alert tone="danger">Có {preview.errors.length} lỗi – sửa tệp rồi kiểm tra lại.
                <ul className="mt-2 max-h-56 list-disc space-y-0.5 overflow-y-auto pl-5">{preview.errors.map((e, i) => <li key={i}>Dòng {e.row}: {e.message}</li>)}</ul></Alert>
            : <Alert tone="success">Tệp hợp lệ – bấm “Ghi vào WBS” để lưu.</Alert>}
        </div>)}
    </Modal>
  );
}

// ---- template ------------------------------------------------------------------------------------------------------------------

export function WbsSaveTemplateDialog({ projectId, onClose }: { projectId: number; onClose: () => void }) {
  const qc = useQueryClient();
  const [f, setF] = useState({ code: '', name: '', description: '' });
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  const save = async () => {
    const fe: Record<string, string> = {};
    if (!f.code.trim()) fe.templateCode = 'Nhập mã mẫu.';
    if (!f.name.trim()) fe.templateName = 'Nhập tên mẫu.';
    setErrs(fe); if (Object.keys(fe).length) return;
    setBusy(true);
    try {
      const t = await wbsApi.saveTemplate(projectId, { templateCode: f.code.trim(), templateName: f.name.trim(), description: f.description.trim() || null });
      qc.invalidateQueries({ queryKey: ['wbs-templates'] }); toast.success(`Đã lưu mẫu ${t.template.templateCode} (${t.template.itemCount} hạng mục).`); onClose();
    } catch (e) { if (e instanceof HttpError) setErrs({ ...e.fieldErrors, _: e.message }); else toast.error(e); } finally { setBusy(false); }
  };
  return (
    <Modal open onClose={onClose} title="Lưu WBS thành mẫu" description="Mẫu dùng chung trong công ty. Nhánh đang ngừng sử dụng không được đưa vào mẫu."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu mẫu</Button></>}>
      {errs._ && <Alert tone="danger" className="mb-3">{errs._}</Alert>}
      <div className="grid gap-4">
        <Field label="Mã mẫu" required error={errs.templateCode}><Input value={f.code} maxLength={50} onChange={e => setF({ ...f, code: e.target.value })} /></Field>
        <Field label="Tên mẫu" required error={errs.templateName}><Input value={f.name} maxLength={255} onChange={e => setF({ ...f, name: e.target.value })} /></Field>
        <Field label="Mô tả" error={errs.description}><Textarea value={f.description} maxLength={1000} onChange={e => setF({ ...f, description: e.target.value })} /></Field>
      </div>
    </Modal>
  );
}

// ---- baselines -----------------------------------------------------------------------------------------------------------------

const changeLabel: Record<string, { label: string; tone: 'success' | 'danger' | 'warning' | 'neutral' }> = {
  ADDED: { label: 'Thêm mới', tone: 'success' }, REMOVED: { label: 'Đã xóa', tone: 'danger' }, CHANGED: { label: 'Thay đổi', tone: 'warning' }, SAME: { label: 'Không đổi', tone: 'neutral' },
};
export const compareField: Record<string, string> = {
  wbsCode: 'mã', wbsName: 'tên', parentId: 'hạng mục cha', nodeType: 'loại nút', sortOrder: 'thứ tự', plannedStart: 'bắt đầu KH', plannedEnd: 'kết thúc KH',
  weight: 'trọng số', status: 'trạng thái', isMilestone: 'mốc', progressPercent: 'tiến độ',
};

function CompareView({ result }: { result: WbsCompareResult }) {
  const [all, setAll] = useState(false);
  const lines = all ? result.lines : result.lines.filter(l => l.change !== 'SAME');
  return (
    <div className="space-y-3">
      <p className="text-sm">So với <strong>phiên bản {result.baseline.baselineNo}</strong> ({fmtDateTime(result.baseline.createdAt)}): {result.added} thêm · {result.removed} xóa · {result.changed} thay đổi.</p>
      <label className="flex items-center gap-2 text-sm"><input type="checkbox" className="h-4 w-4 rounded border-line" checked={all} onChange={e => setAll(e.target.checked)} />Hiện cả hạng mục không đổi</label>
      {lines.length === 0 ? <EmptyState title="Không có khác biệt" /> : (
        <div className="max-h-96 overflow-auto rounded-lg border border-line">
          <table className="w-full text-sm">
            <caption className="sr-only">So sánh WBS với phiên bản {result.baseline.baselineNo}</caption>
            <thead className="sticky top-0 bg-surface-muted text-left text-xs text-ink-muted"><tr><th scope="col" className="px-3 py-2">Mã</th><th scope="col" className="px-3 py-2">Tên</th><th scope="col" className="px-3 py-2">Thay đổi</th><th scope="col" className="px-3 py-2">Chi tiết</th></tr></thead>
            <tbody className="divide-y divide-line">{lines.map(l => (
              <tr key={`${l.change}-${l.wbsItemId}`}>
                <td className="px-3 py-2 whitespace-nowrap">{l.wbsCode}</td>
                <td className="px-3 py-2">{l.wbsName}</td>
                <td className="px-3 py-2"><Badge tone={changeLabel[l.change].tone}>{changeLabel[l.change].label}</Badge></td>
                <td className="px-3 py-2 text-xs text-ink-muted">{l.change === 'CHANGED' ? l.fields.map(f => {
                  const b = l.baseline!, c = l.current!;
                  if (f === 'wbsName') return `tên: “${b.wbsName}” → “${c.wbsName}”`;
                  if (f === 'weight') return `trọng số: ${fmtNumber(b.weight)} → ${fmtNumber(c.weight)}`;
                  if (f === 'progressPercent') return `tiến độ: ${fmtPercent(b.progressPercent)} → ${fmtPercent(c.progressPercent)}`;
                  if (f === 'plannedStart') return `bắt đầu KH: ${fmtDate(b.plannedStart)} → ${fmtDate(c.plannedStart)}`;
                  if (f === 'plannedEnd') return `kết thúc KH: ${fmtDate(b.plannedEnd)} → ${fmtDate(c.plannedEnd)}`;
                  return compareField[f] ?? f;
                }).join('; ') : ''}</td>
              </tr>))}</tbody>
          </table>
        </div>)}
    </div>
  );
}

export function WbsBaselinesDialog({ projectId, canManage, onClose }: { projectId: number; canManage: boolean; onClose: () => void }) {
  const refresh = useRefresh(projectId);
  const list = useQuery({ queryKey: ['wbs-baselines', projectId], queryFn: () => wbsApi.baselines(projectId) });
  const [name, setName] = useState('');
  const [note, setNote] = useState('');
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const [cmpId, setCmpId] = useState<number | null>(null);
  const cmp = useQuery({ queryKey: ['wbs-compare', projectId, cmpId], queryFn: () => wbsApi.compare(projectId, cmpId!), enabled: cmpId != null });
  const create = async () => {
    if (!name.trim()) { setErr('Nhập tên phiên bản.'); return; }
    setBusy(true); setErr('');
    try { const b = await wbsApi.createBaseline(projectId, { baselineName: name.trim(), note: note.trim() || null }); toast.success(`Đã chốt phiên bản ${b.baselineNo}.`); setName(''); setNote(''); refresh(); }
    catch (e) { setErr(errMsg(e)); } finally { setBusy(false); }
  };
  return (
    <Modal open onClose={onClose} title="Phiên bản WBS (baseline)" size="xl" description="Phiên bản là ảnh chụp cố định của WBS; WBS hiện hành vẫn sửa được và có thể so sánh với bất kỳ phiên bản nào."
      footer={<Button variant="secondary" onClick={onClose}>Đóng</Button>}>
      {canManage && (
        <div className="mb-4 grid gap-3 rounded-lg border border-line p-3 sm:grid-cols-[1fr_1fr_auto] sm:items-end">
          <Field label="Tên phiên bản mới" required><Input value={name} maxLength={255} onChange={e => setName(e.target.value)} placeholder="vd. Kế hoạch ký hợp đồng" /></Field>
          <Field label="Ghi chú"><Input value={note} maxLength={1000} onChange={e => setNote(e.target.value)} /></Field>
          <Button loading={busy} icon={<Save className="h-4 w-4" />} onClick={create}>Chốt phiên bản</Button>
          {err && <Alert tone="danger" className="sm:col-span-3">{err}</Alert>}
        </div>)}
      {list.isLoading ? <Skeleton className="h-24" /> : list.error ? <ErrorState error={list.error} onRetry={() => list.refetch()} /> : list.data!.length === 0 ? <EmptyState title="Chưa có phiên bản" description="Chốt phiên bản khi duyệt kế hoạch để theo dõi thay đổi về sau." /> : (
        <ul className="divide-y divide-line rounded-lg border border-line">{list.data!.map(b => (
          <li key={b.id} className="flex flex-wrap items-center gap-3 px-3 py-2 text-sm">
            <span className="min-w-0 flex-1"><strong>V{b.baselineNo}</strong> · {b.baselineName} <Badge tone={b.status === 'APPROVED' ? 'success' : b.status === 'PENDING' ? 'warning' : 'neutral'}>{baselineStatus[b.status]?.label ?? b.status}{b.isCurrent ? ' · hiện hành' : ''}</Badge> <span className="text-ink-muted">· {b.itemCount} hạng mục · tiến độ {fmtPercent(b.progressPercent)} · {fmtDateTime(b.createdAt)}{b.createdByName ? ` · ${b.createdByName}` : ''}{b.note ? ` · ${b.note}` : ''}</span></span>
            <Button size="sm" variant={cmpId === b.id ? 'primary' : 'secondary'} icon={<GitCompare className="h-4 w-4" />} onClick={() => setCmpId(b.id)}>So sánh với hiện tại</Button>
          </li>))}</ul>)}
      {cmpId != null && <div className="mt-4">{cmp.isLoading ? <Skeleton className="h-32" /> : cmp.error ? <ErrorState error={cmp.error} onRetry={() => cmp.refetch()} /> : cmp.data && <CompareView result={cmp.data} />}</div>}
    </Modal>
  );
}

// ---- company code pattern (V069) ----------------------------------------------------------------------------------------------

export function WbsSettingsDialog({ onClose }: { onClose: () => void }) {
  const q = useQuery({ queryKey: ['wbs-settings'], queryFn: () => wbsApi.settings() });
  const [pattern, setPattern] = useState<string | null>(null);
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const value = pattern ?? q.data?.codePattern ?? '';
  const save = async () => {
    setBusy(true); setErr('');
    try {
      await wbsApi.saveSettings({ codePattern: value.trim() || null, rowVersion: q.data?.rowVersion ?? null });
      toast.success(value.trim() ? 'Đã lưu mẫu mã WBS.' : 'Đã bỏ mẫu mã – dùng mã cha + .NN.'); await q.refetch(); onClose();
    } catch (e) { setErr(errMsg(e)); } finally { setBusy(false); }
  };
  const example = value.trim() ? patternExample(value.trim()) : [];
  return (
    <Modal open onClose={onClose} title="Mẫu mã WBS của công ty" size="lg"
      description="Dùng để gợi ý mã khi thêm hạng mục ở mọi dự án của công ty. Mã đã có không bị đổi; người dùng vẫn gõ được mã khác."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} disabled={q.isLoading} onClick={save}>Lưu</Button></>}>
      {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
      {q.error ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : (
        <div className="space-y-3">
          <Field label="Mẫu mã" hint="{PROJECT} = mã dự án (chỉ trước {L1}); {L1}…{L10} = số thứ tự từng cấp, :000 = số chữ số. Giữa các cấp cần ký tự phân cách (. - _ /). Để trống = mã cha + .NN.">
            <Input value={value} maxLength={100} placeholder="{PROJECT}-GD{L1:00}-{L2:00}-{L3:000}" onChange={e => setPattern(e.target.value)} /></Field>
          {example.length > 0 && <p className="text-sm" aria-live="polite">Ví dụ: {example.map((c, i) => <span key={i}>{i > 0 && ' → '}<code className="rounded bg-surface-muted px-1">{c}</code></span>)}</p>}
          {q.data?.updatedAt && <p className="text-xs text-ink-muted">Cập nhật {fmtDateTime(q.data.updatedAt)}{q.data.updatedByName ? ` · ${q.data.updatedByName}` : ''}</p>}
        </div>)}
    </Modal>
  );
}

// ---- toolbar -------------------------------------------------------------------------------------------------------------------

type Tool = 'copy' | 'boq' | 'import' | 'template' | 'baselines' | 'settings';

/** The WBS Builder buttons shown above the WBS tree. */
export function WbsBuilderToolbar({ projectId, items, editable }: { projectId: number; items: WbsItemDto[]; editable: boolean }) {
  const canWbs = useCan(P.ops.wbsManage), canBoq = useCan(P.est.boqView);
  const [tool, setTool] = useState<Tool | null>(null);
  const [exporting, setExporting] = useState(false);
  const manage = canWbs && editable;
  const exportExcel = async () => { setExporting(true); try { await wbsApi.exportExcel(projectId); } catch (e) { toast.error(errMsg(e)); } finally { setExporting(false); } };
  const close = () => setTool(null);
  return (
    <div className="flex flex-wrap gap-2 border-b border-line px-4 py-2" role="toolbar" aria-label="Công cụ lập WBS">
      {manage && <Button size="sm" variant="ghost" icon={<Copy className="h-4 w-4" />} onClick={() => setTool('copy')}>Sao chép</Button>}
      {manage && canBoq && <Button size="sm" variant="ghost" icon={<ListTree className="h-4 w-4" />} onClick={() => setTool('boq')}>Từ BOQ</Button>}
      {manage && <Button size="sm" variant="ghost" icon={<Upload className="h-4 w-4" />} onClick={() => setTool('import')}>Nhập Excel</Button>}
      {items.length > 0 && <Button size="sm" variant="ghost" loading={exporting} icon={<Download className="h-4 w-4" />} onClick={exportExcel}>Xuất Excel</Button>}
      {canWbs && items.length > 0 && <Button size="sm" variant="ghost" icon={<FileSpreadsheet className="h-4 w-4" />} onClick={() => setTool('template')}>Lưu thành mẫu</Button>}
      <Button size="sm" variant="ghost" icon={<History className="h-4 w-4" />} onClick={() => setTool('baselines')}>Phiên bản</Button>
      {canWbs && <Button size="sm" variant="ghost" icon={<Hash className="h-4 w-4" />} onClick={() => setTool('settings')}>Mẫu mã</Button>}
      {tool === 'copy' && <WbsCopyDialog projectId={projectId} items={items} onClose={close} />}
      {tool === 'boq' && <WbsFromBoqDialog projectId={projectId} items={items} onClose={close} />}
      {tool === 'import' && <WbsImportDialog projectId={projectId} onClose={close} />}
      {tool === 'template' && <WbsSaveTemplateDialog projectId={projectId} onClose={close} />}
      {tool === 'baselines' && <WbsBaselinesDialog projectId={projectId} canManage={canWbs} onClose={close} />}
      {tool === 'settings' && <WbsSettingsDialog onClose={close} />}
    </div>
  );
}
