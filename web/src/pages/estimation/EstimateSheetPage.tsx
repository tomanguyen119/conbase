import { useCallback, useEffect, useLayoutEffect, useMemo, useRef, useState, type ClipboardEvent, type KeyboardEvent, type ReactNode } from 'react';
import { Link, useParams } from 'react-router-dom';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import {
  ArrowDown, ArrowUp, BookOpen, Calculator, ClipboardCheck, Download, FlaskConical, RefreshCw, IndentDecrease, IndentIncrease, ListOrdered, Plus, Redo2, Save, Sigma, Trash2, Undo2, FolderPlus,
} from 'lucide-react';
import { Alert, Badge, Button, ErrorState, IconButton, PageLoader, Select, cx, toast } from '../../design-system';
import { PageHeader } from '../../components/PageHeader';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { useCan } from '../../hooks/usePermission';
import { useUnsavedChanges } from '../../hooks/useUnsavedChanges';
import { materialApi } from '../../services/commercialApi';
import { boqSheetApi } from '../../services/estimationApi';
import { HttpError } from '../../services/http';
import { useCrumb } from '../../stores/breadcrumbStore';
import { P } from '../../types/permissions';
import { fmtMoney, fmtNumber } from '../../utils/format';
import { boqItemType, boqStatus, boqType } from '../../utils/labels';
import {
  COLS, applySaved, cellEditable, cellText, deleteRows, depths, diff, fillDown, fromServer, indent, insertRow, isSection, move, outdent, pasteTsv,
  patchRow, renameKeys, renumber, resolveParents, rowTotals, setCell, setType, toTsv, validate, type ColKey, type SheetRow,
} from '../../modules/estimation/sheetModel';
import { TakeoffPanel } from '../../modules/estimation/TakeoffPanel';
import { AnalysisDialog } from '../../modules/estimation/AnalysisDialog';
import { PriceSourcesDialog, RepriceDialog } from '../../modules/estimation/PricingDialogs';
import { QsReviewDialog } from '../../modules/estimation/EstimateReview';

const ROW_H = 32;
const OVERSCAN = 12;
const HISTORY = 100;
const AUTOSAVE_MS = 2500;
const SERVER_FIELD: Record<string, ColKey> = {
  itemNo: 'itemNo', description: 'description', uomId: 'uomCode', quantity: 'quantity', unitPrice: 'unitPrice', workCode: 'workCode', note: 'note',
  parentItemId: 'itemNo', parentKey: 'itemNo', itemType: 'itemNo', amount: 'unitPrice', sortOrder: 'itemNo',
};
type Status = 'saved' | 'dirty' | 'saving' | 'error' | 'conflict';
interface Pos { r: number; c: number }

/**
 * Bảng dự toán (docs/19 §5.1): an Excel-like sheet of one BOQ version – thousands of lines, rendered by window (only visible rows are in the DOM).
 * Keyboard: arrows/Tab/Enter move, typing or F2 edits, Esc cancels, Shift+arrows select, Ctrl+C/Ctrl+V copy and paste with Excel (TSV), Ctrl+D fill down,
 * Delete clears, Ctrl+Z/Ctrl+Y undo/redo, Insert adds a line, Ctrl+Delete removes lines, Alt+→/← indent/outdent, Alt+↑/↓ move, Ctrl+S saves.
 * Changes are saved automatically in batches with the content revision the screen showed: a change made elsewhere meanwhile is refused (409), never overwritten.
 */
export default function EstimateSheetPage() {
  const id = Number(useParams().id);
  const qc = useQueryClient();
  const canManage = useCan(P.est.boqManage);
  const q = useQuery({ queryKey: ['boq-sheet', id], queryFn: () => boqSheetApi.sheetAll(id), gcTime: 0, refetchOnWindowFocus: false });
  const cat = useQuery({ queryKey: ['material-catalog'], queryFn: materialApi.catalog, staleTime: 300_000 });
  const uoms = useMemo(() => cat.data?.uoms ?? [], [cat.data]);

  const [rows, setRowsState] = useState<SheetRow[]>([]);
  const rowsRef = useRef<SheetRow[]>([]);
  const baseRef = useRef(new Map<string, SheetRow>());
  const revRef = useRef(0);
  const hist = useRef<{ past: SheetRow[][]; future: SheetRow[][] }>({ past: [], future: [] });
  const [, bump] = useState(0);
  const [loadedFor, setLoadedFor] = useState<unknown>(null);
  const [status, setStatus] = useState<Status>('saved');
  const [serverTotal, setServerTotal] = useState(0);
  const [serverErrors, setServerErrors] = useState<Map<string, Partial<Record<ColKey, string>>>>(new Map());
  const [message, setMessage] = useState<string | null>(null);
  const [active, setActive] = useState<Pos>({ r: 0, c: 2 });
  const [anchor, setAnchor] = useState<Pos | null>(null);
  const [edit, setEdit] = useState<string | null>(null);
  const [takeoffFor, setTakeoffFor] = useState<number | null>(null);
  const [analysisFor, setAnalysisFor] = useState<number | null>(null);
  const [pricing, setPricing] = useState<null | 'sources' | 'reprice'>(null);
  const [qsOpen, setQsOpen] = useState(false);
  const [confirmReload, setConfirmReload] = useState(false);
  const saving = useRef(false);
  const editing = useRef<{ original: string } | null>(null);
  const grid = useRef<HTMLDivElement>(null);
  const editor = useRef<HTMLInputElement>(null);
  const [scroll, setScroll] = useState({ top: 0, height: 600 });

  const sheet = q.data;
  if (sheet && loadedFor !== sheet) { // (re)load: render-phase sync
    setLoadedFor(sheet);
    const loaded = fromServer(sheet.rows);
    rowsRef.current = loaded;
    setRowsState(loaded);
    baseRef.current = new Map(loaded.map(r => [r.key, r]));
    revRef.current = sheet.contentRevision;
    hist.current = { past: [], future: [] };
    setServerTotal(sheet.totalAmount);
    setStatus('saved'); setServerErrors(new Map()); setMessage(null);
  }
  useCrumb(`/boqs/${id}/sheet`, sheet ? `Bảng dự toán ${sheet.boqNo} v${sheet.versionNo}` : undefined);
  const editable = !!sheet?.editable && canManage && status !== 'conflict';
  const dirty = status === 'dirty' || status === 'saving' || status === 'error';
  const blocker = useUnsavedChanges(dirty);

  const clientErrors = useMemo(() => validate(rows), [rows]);
  const totals = useMemo(() => rowTotals(rows), [rows]);
  const depth = useMemo(() => depths(rows), [rows]);
  const grandTotal = useMemo(() => rows.reduce((s, r, i) => (r.parentKey == null ? s + totals[i] : s), 0), [rows, totals]);

  /** Every change goes through here: history for undo, dirty flag for autosave. */
  const commit = useCallback((next: SheetRow[], keepFuture = false) => {
    if (next === rowsRef.current) return;
    const h = hist.current;
    h.past.push(rowsRef.current);
    if (h.past.length > HISTORY) h.past.shift();
    if (!keepFuture) h.future = [];
    rowsRef.current = next;
    setRowsState(next);
    setStatus(s => (s === 'conflict' ? s : 'dirty'));
  }, []);
  const undo = () => { const h = hist.current; const prev = h.past.pop(); if (!prev) return; h.future.push(rowsRef.current); rowsRef.current = prev; setRowsState(prev); setStatus('dirty'); bump(x => x + 1); };
  const redo = () => { const h = hist.current; const nxt = h.future.pop(); if (!nxt) return; h.past.push(rowsRef.current); rowsRef.current = nxt; setRowsState(nxt); setStatus('dirty'); bump(x => x + 1); };

  // ---------------------------------------------------------------- save (batches of ≤ 5 000 lines, chained by revision and keys)
  const save = useCallback(async () => {
    if (saving.current || !sheet) return;
    const snapshot = rowsRef.current;
    if (validate(snapshot).size) { setStatus('error'); setMessage('Còn ô chưa hợp lệ (tô đỏ) – sửa rồi lưu lại.'); return; }
    const batches = diff(baseRef.current, snapshot);
    if (!batches.length) { setStatus('saved'); return; }
    saving.current = true; setStatus('saving'); setMessage(null);
    let keys: Record<string, number> = {};
    try {
      for (const b of batches) {
        const part = resolveParents(b, keys);
        try {
          const res = await boqSheetApi.saveBatch(id, { baseRevision: revRef.current, upserts: part.upserts.map(u => u.input), deletes: part.deletes });
          revRef.current = res.contentRevision;
          keys = { ...keys, ...res.keys };
          const applied = applySaved(rowsRef.current, baseRef.current, part.upserts.map(u => u.row), res.deleted, res.keys);
          baseRef.current = applied.base;
          rowsRef.current = applied.rows;
          hist.current = { past: hist.current.past.map(s => renameKeys(s, res.keys)), future: hist.current.future.map(s => renameKeys(s, res.keys)) };
          setRowsState(applied.rows);
          setServerTotal(res.totalAmount);
        } catch (e) {
          if (e instanceof HttpError && e.status === 400) {
            const errs = new Map<string, Partial<Record<ColKey, string>>>();
            for (const [k, msg] of Object.entries(e.fieldErrors)) {
              const m = /^rows\[(\d+)\]\.(\w+)$/.exec(k);
              const row = m && part.upserts[Number(m[1])]?.row;
              if (row) errs.set(keys[row.key] != null ? `i${keys[row.key]}` : row.key, { ...errs.get(row.key), [SERVER_FIELD[m[2]] ?? 'itemNo']: msg });
            }
            setServerErrors(errs);
          }
          throw e;
        }
      }
      setServerErrors(new Map());
      const still = diff(baseRef.current, rowsRef.current).length > 0;
      setStatus(still ? 'dirty' : 'saved');
      qc.invalidateQueries({ queryKey: ['boq', id] });
      qc.invalidateQueries({ queryKey: ['estimate-file'] });
    } catch (e) {
      if (e instanceof HttpError && e.status === 409) {
        setStatus('conflict');
        setMessage('Bảng dự toán vừa được thay đổi ở nơi khác (người khác hoặc tab khác). Các thay đổi của bạn chưa được lưu và không ghi đè lên dữ liệu mới. Tải lại bảng để tiếp tục.');
      } else {
        setStatus('error');
        setMessage(e instanceof Error ? e.message : String(e));
      }
    } finally { saving.current = false; }
  }, [id, sheet, qc]);

  useEffect(() => { // autosave after a pause in typing
    if (status !== 'dirty' || !editable || clientErrors.size) return;
    const t = setTimeout(() => { void save(); }, AUTOSAVE_MS);
    return () => clearTimeout(t);
  }, [rows, status, editable, clientErrors, save]);

  // ---------------------------------------------------------------- selection & editing
  const sel = useMemo(() => {
    const a = anchor ?? active;
    return { r1: Math.min(a.r, active.r), r2: Math.max(a.r, active.r), c1: Math.min(a.c, active.c), c2: Math.max(a.c, active.c) };
  }, [anchor, active]);
  const inSel = (r: number, c: number) => r >= sel.r1 && r <= sel.r2 && c >= sel.c1 && c <= sel.c2;
  const go = (r: number, c: number, extend = false) => {
    const nr = Math.max(0, Math.min(rowsRef.current.length - 1, r)), nc = Math.max(0, Math.min(COLS.length - 1, c));
    if (extend) setAnchor(a => a ?? active); else setAnchor(null);
    setActive({ r: nr, c: nc });
  };
  const fail = (msg?: string) => { if (msg) toast.error(msg); };
  const commitEdit = (value: string) => {
    const session = editing.current;
    editing.current = null;
    setEdit(null);
    if (!session || value === session.original) return true; // closed already (blur after Enter) or nothing changed
    const res = setCell(rowsRef.current, active.r, COLS[active.c].key, value, uoms);
    if (res.error) { fail(res.error); return false; }
    commit(res.rows);
    return true;
  };
  const startEdit = (initial?: string) => {
    const row = rowsRef.current[active.r];
    if (!editable || !row) return;
    const col = COLS[active.c].key;
    if (col === 'quantity' && row.quantitySource === 'TAKEOFF') { void openTakeoff(row); return; }
    if (col === 'unitPrice' && row.priceSource === 'ANALYSIS') { void openAnalysis(row); return; }
    if (!cellEditable(row, col)) return;
    const original = (col === 'quantity' || col === 'unitPrice') ? cellText(row, col).replace('.', ',') : cellText(row, col);
    editing.current = { original };
    setEdit(initial ?? original);
  };
  /** Takeoff is saved on its own (with the revision); unsaved sheet changes are saved first so nothing is out of step. */
  const openTakeoff = async (row: SheetRow | undefined) => {
    if (!row || isSection(row)) return;
    if (status !== 'saved') {
      await save();
      if (diff(baseRef.current, rowsRef.current).length) { toast.error('Lưu bảng dự toán trước khi diễn giải khối lượng.'); return; }
    }
    const saved = rowsRef.current.find(r => r.key === row.key) ?? row;
    if (saved.id == null) { toast.error('Dòng mới chưa được lưu.'); return; }
    setTakeoffFor(saved.id);
  };
  /** Same rule for the unit price analysis: saved on its own with the revision, so unsaved sheet changes are saved first. */
  const flush = async () => {
    if (status !== 'saved') {
      await save();
      if (diff(baseRef.current, rowsRef.current).length) { toast.error('Lưu bảng dự toán trước.'); return false; }
    }
    return true;
  };
  const openAnalysis = async (row: SheetRow | undefined) => {
    if (!row || isSection(row)) return;
    if (!(await flush())) return;
    const saved = rowsRef.current.find(r => r.key === row.key) ?? row;
    if (saved.id == null) { toast.error('Dòng mới chưa được lưu.'); return; }
    setAnalysisFor(saved.id);
  };
  const openPricing = async (which: 'sources' | 'reprice') => { if (which === 'sources' || await flush()) setPricing(which); };
  useLayoutEffect(() => { if (edit !== null) editor.current?.focus(); }, [edit === null]); // eslint-disable-line react-hooks/exhaustive-deps

  const insert = (type = 'WORK') => {
    if (!editable) return;
    const res = insertRow(rowsRef.current, rowsRef.current.length ? active.r : -1, type);
    commit(res.rows); setActive({ r: res.index, c: type === 'SECTION' ? 2 : 0 }); setAnchor(null);
  };
  const removeSel = () => {
    if (!editable || !rowsRef.current.length) return;
    const idx = Array.from({ length: sel.r2 - sel.r1 + 1 }, (_, k) => sel.r1 + k);
    const res = deleteRows(rowsRef.current, idx);
    commit(res.rows); go(Math.min(sel.r1, res.rows.length - 1), active.c);
    toast.success(`Đã xóa ${res.removed.length} dòng – Ctrl+Z để hoàn tác.`);
  };
  const structural = (res: { rows: SheetRow[]; error?: string; index?: number }) => {
    if (res.error) { fail(res.error); return; }
    commit(res.rows);
    if (res.index !== undefined) setActive(a => ({ ...a, r: res.index! }));
  };
  const clearSel = () => {
    let next = rowsRef.current;
    for (let r = sel.r1; r <= sel.r2; r++) for (let c = sel.c1; c <= sel.c2; c++) {
      const key = COLS[c].key;
      if (key === 'description' || key === 'itemNo') continue; // required – cleared only by typing
      const res = setCell(next, r, key, key === 'quantity' || key === 'unitPrice' ? '0' : '', uoms);
      if (!res.error) next = res.rows;
    }
    commit(next);
  };

  const onKeyDown = (e: KeyboardEvent<HTMLDivElement>) => {
    if (edit !== null) return; // the editor handles its own keys
    const ctrl = e.ctrlKey || e.metaKey;
    const k = e.key;
    const page = Math.max(1, Math.floor(scroll.height / ROW_H) - 1);
    const handled = () => { e.preventDefault(); e.stopPropagation(); };
    if (ctrl && k.toLowerCase() === 's') { handled(); void save(); return; }
    if (ctrl && k.toLowerCase() === 'z') { handled(); if (e.shiftKey) redo(); else undo(); return; }
    if (ctrl && k.toLowerCase() === 'y') { handled(); redo(); return; }
    if (ctrl && k.toLowerCase() === 'd') { handled(); if (editable) structural(fillDown(rowsRef.current, sel.r1, sel.r2, COLS.slice(sel.c1, sel.c2 + 1).map(c => c.key), uoms)); return; }
    if (ctrl && k === 'Delete') { handled(); removeSel(); return; }
    if (e.altKey && k === 'ArrowRight') { handled(); if (editable) structural(indent(rowsRef.current, active.r)); return; }
    if (e.altKey && k === 'ArrowLeft') { handled(); if (editable) structural(outdent(rowsRef.current, active.r)); return; }
    if (e.altKey && (k === 'ArrowUp' || k === 'ArrowDown')) { handled(); if (editable) structural(move(rowsRef.current, active.r, k === 'ArrowUp' ? -1 : 1)); return; }
    switch (k) {
      case 'ArrowUp': handled(); go(active.r - 1, active.c, e.shiftKey); return;
      case 'ArrowDown': handled(); go(active.r + 1, active.c, e.shiftKey); return;
      case 'ArrowLeft': handled(); go(active.r, active.c - 1, e.shiftKey); return;
      case 'ArrowRight': handled(); go(active.r, active.c + 1, e.shiftKey); return;
      case 'Tab': handled(); go(active.r, active.c + (e.shiftKey ? -1 : 1)); return;
      case 'PageDown': handled(); go(active.r + page, active.c, e.shiftKey); return;
      case 'PageUp': handled(); go(active.r - page, active.c, e.shiftKey); return;
      case 'Home': handled(); go(ctrl ? 0 : active.r, 0, e.shiftKey); return;
      case 'End': handled(); go(ctrl ? rowsRef.current.length - 1 : active.r, COLS.length - 1, e.shiftKey); return;
      case 'Enter': case 'F2': handled(); startEdit(); return;
      case 'Insert': handled(); insert(); return;
      case 'Delete': case 'Backspace': handled(); if (editable) clearSel(); return;
      case 'Escape': setAnchor(null); return;
    }
    if (!ctrl && !e.altKey && k.length === 1) { handled(); startEdit(k); }
  };
  const onEditorKey = (e: KeyboardEvent<HTMLInputElement>) => {
    if (e.key === 'Escape') { e.preventDefault(); editing.current = null; setEdit(null); grid.current?.focus(); return; }
    if (e.key === 'Enter' || e.key === 'Tab') {
      e.preventDefault();
      if (commitEdit(e.currentTarget.value)) {
        if (e.key === 'Enter') go(active.r + (e.shiftKey ? -1 : 1), active.c); else go(active.r, active.c + (e.shiftKey ? -1 : 1));
      }
      grid.current?.focus();
    }
  };
  const onCopy = (e: ClipboardEvent<HTMLDivElement>) => {
    if (edit !== null || !rowsRef.current.length) return;
    e.preventDefault();
    e.clipboardData.setData('text/plain', toTsv(rowsRef.current, sel.r1, sel.r2, sel.c1, sel.c2));
    toast.success(`Đã sao chép ${sel.r2 - sel.r1 + 1} dòng.`);
  };
  const onPaste = (e: ClipboardEvent<HTMLDivElement>) => {
    if (edit !== null || !editable) return;
    e.preventDefault();
    const text = e.clipboardData.getData('text/plain');
    if (!text) return;
    // an empty sheet takes the block as copied from Excel, from the STT column; otherwise it lands on the active cell
    const empty = rowsRef.current.length === 0;
    const at = empty ? { r: 0, c: 0 } : active;
    const res = pasteTsv(empty ? insertRow([], -1).rows : rowsRef.current, at.r, at.c, text, uoms);
    commit(res.rows);
    setAnchor(at); setActive({ r: res.lastRow, c: at.c });
    if (res.errors.length) toast.error(`${res.errors.length} ô không dán được: ${res.errors.slice(0, 3).join(' · ')}${res.errors.length > 3 ? '…' : ''}`);
  };

  // keep the active cell visible
  useEffect(() => {
    const g = grid.current;
    if (!g) return;
    const top = active.r * ROW_H, bottom = top + ROW_H + ROW_H; // + header
    if (top < g.scrollTop) g.scrollTop = top;
    else if (bottom > g.scrollTop + g.clientHeight) g.scrollTop = bottom - g.clientHeight;
  }, [active.r]);
  useLayoutEffect(() => {
    const g = grid.current;
    if (!g) return;
    const ro = new ResizeObserver(() => setScroll(s => ({ ...s, height: g.clientHeight })));
    ro.observe(g);
    return () => ro.disconnect();
  }, [sheet]);

  const reload = async () => { setConfirmReload(false); setLoadedFor(null); await q.refetch(); };

  if (q.isLoading) return <PageLoader label="Đang tải bảng dự toán…" />;
  if (q.error || !sheet) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;

  const first = Math.max(0, Math.floor(scroll.top / ROW_H) - OVERSCAN);
  const last = Math.min(rows.length, Math.ceil((scroll.top + scroll.height) / ROW_H) + OVERSCAN);
  const template = `48px ${COLS.map(c => `${c.width}px`).join(' ')}`;
  const width = 48 + COLS.reduce((s, c) => s + c.width, 0);
  const activeRow = rows[active.r];
  const cellId = (r: number, c: number) => `sheet-${id}-${r}-${c}`;
  const errOf = (r: SheetRow, c: ColKey) => serverErrors.get(r.key)?.[c] ?? clientErrors.get(r.key)?.[c];
  const statusText: Record<Status, string> = { saved: 'Đã lưu', dirty: 'Có thay đổi chưa lưu', saving: 'Đang lưu…', error: 'Chưa lưu được', conflict: 'Xung đột – cần tải lại' };
  const tb = 'shrink-0';

  return (
    <>
      <PageHeader title={`Bảng dự toán · ${sheet.boqName}`}
        meta={<><Badge>{sheet.boqNo}</Badge><Badge tone="neutral">Phiên bản {sheet.versionNo}</Badge><Badge tone={boqStatus[sheet.status]?.tone}>{boqStatus[sheet.status]?.label ?? sheet.status}</Badge>
          <Badge tone="neutral">{boqType[sheet.boqType] ?? sheet.boqType}</Badge></>}
        subtitle={<><Link className="text-primary hover:underline" to={`/boqs/${id}`}>Thông tin BOQ, duyệt & dự toán chi phí</Link> · {rows.length.toLocaleString('vi-VN')} dòng · khối lượng làm tròn {sheet.quantityDecimals} chữ số</>}
        actions={<div className="text-right">
          <p className="text-xs text-ink-muted">Tổng chi phí trực tiếp{dirty ? ' (tạm tính)' : ''}</p>
          <p className="text-lg font-semibold tabular-nums">{fmtMoney(dirty ? grandTotal : serverTotal, sheet.currencyCode)}</p>
        </div>} />
      {!sheet.editable && <Alert tone="info" className="mb-3">Phiên bản {boqStatus[sheet.status]?.label?.toLowerCase() ?? sheet.status} – chỉ xem. Muốn điều chỉnh, tạo phiên bản mới từ trang BOQ.</Alert>}
      {message && <Alert tone={status === 'conflict' ? 'warning' : 'danger'} className="mb-3">
        <span>{message}</span>{status === 'conflict' && <Button size="sm" variant="secondary" className="ml-3" onClick={() => setConfirmReload(true)}>Tải lại bảng</Button>}
      </Alert>}

      <div role="toolbar" aria-label="Thao tác bảng dự toán" className="sticky top-0 z-10 mb-2 flex flex-wrap items-center gap-1 rounded-lg border border-line bg-surface p-2">
        {editable && <>
          <Button size="sm" className={tb} icon={<Save className="h-4 w-4" />} loading={status === 'saving'} disabled={!dirty} onClick={() => void save()} title="Ctrl+S">Lưu</Button>
          <IconButton label="Hoàn tác (Ctrl+Z)" disabled={!hist.current.past.length} onClick={undo}><Undo2 className="h-4 w-4" /></IconButton>
          <IconButton label="Làm lại (Ctrl+Y)" disabled={!hist.current.future.length} onClick={redo}><Redo2 className="h-4 w-4" /></IconButton>
          <span className="mx-1 h-6 w-px bg-line" aria-hidden />
          <Button size="sm" variant="secondary" className={tb} icon={<Plus className="h-4 w-4" />} onClick={() => insert()} title="Insert">Dòng</Button>
          <Button size="sm" variant="secondary" className={tb} icon={<FolderPlus className="h-4 w-4" />} onClick={() => insert('SECTION')}>Hạng mục</Button>
          <IconButton label="Xóa dòng đang chọn (Ctrl+Delete)" onClick={removeSel}><Trash2 className="h-4 w-4" /></IconButton>
          <IconButton label="Đưa vào hạng mục ở trên (Alt+→)" onClick={() => structural(indent(rowsRef.current, active.r))}><IndentIncrease className="h-4 w-4" /></IconButton>
          <IconButton label="Đưa ra ngoài một cấp (Alt+←)" onClick={() => structural(outdent(rowsRef.current, active.r))}><IndentDecrease className="h-4 w-4" /></IconButton>
          <IconButton label="Chuyển lên (Alt+↑)" onClick={() => structural(move(rowsRef.current, active.r, -1))}><ArrowUp className="h-4 w-4" /></IconButton>
          <IconButton label="Chuyển xuống (Alt+↓)" onClick={() => structural(move(rowsRef.current, active.r, 1))}><ArrowDown className="h-4 w-4" /></IconButton>
          <IconButton label="Đánh số thứ tự theo cây" onClick={() => commit(renumber(rowsRef.current))}><ListOrdered className="h-4 w-4" /></IconButton>
          {activeRow && <div className="w-36 shrink-0"><Select aria-label="Loại dòng đang chọn" className="h-8 text-sm" value={activeRow.itemType}
            onChange={e => structural(setType(rowsRef.current, active.r, e.target.value))}>
            {Object.entries(boqItemType).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></div>}
        </>}
        <Button size="sm" variant="secondary" className={tb} icon={<Sigma className="h-4 w-4" />} disabled={!activeRow || isSection(activeRow) || status === 'conflict'}
          onClick={() => void openTakeoff(activeRow)}>Diễn giải KL</Button>
        <Button size="sm" variant="secondary" className={tb} icon={<FlaskConical className="h-4 w-4" />} disabled={!activeRow || isSection(activeRow) || status === 'conflict'}
          onClick={() => void openAnalysis(activeRow)}>Phân tích đơn giá</Button>
        <Button size="sm" variant="ghost" className={tb} icon={<BookOpen className="h-4 w-4" />} onClick={() => void openPricing('sources')}>Bộ giá</Button>
        {editable && <Button size="sm" variant="ghost" className={tb} icon={<RefreshCw className="h-4 w-4" />} onClick={() => void openPricing('reprice')}>Cập nhật giá</Button>}
        <Button size="sm" variant="ghost" className={tb} icon={<ClipboardCheck className="h-4 w-4" />} onClick={() => setQsOpen(true)}>Kiểm tra QS</Button>
        <Button size="sm" variant="ghost" className={tb} icon={<Download className="h-4 w-4" />} onClick={() => void boqSheetApi.exportXlsx(id).catch(toast.error)}>Xuất Excel</Button>
        <span className={cx('ml-auto text-sm', status === 'saved' ? 'text-ink-muted' : status === 'saving' ? 'text-ink' : 'font-medium text-amber-700')} role="status" aria-live="polite">
          {statusText[status]}{clientErrors.size > 0 && ` · ${clientErrors.size} dòng cần sửa`}
        </span>
      </div>

      {rows.length === 0 ? (
        <div className="rounded-lg border border-dashed border-line p-8 text-center text-sm text-ink-muted">
          <Calculator className="mx-auto mb-2 h-8 w-8" aria-hidden />
          <p>Bảng trống. {editable ? 'Thêm hạng mục, thêm dòng, hoặc dán (Ctrl+V) một vùng từ Excel vào bảng.' : ''}</p>
          {editable && <div className="mt-3 flex justify-center gap-2"><Button size="sm" onClick={() => insert('SECTION')}>Thêm hạng mục</Button><Button size="sm" variant="secondary" onClick={() => insert()}>Thêm dòng</Button></div>}
          {editable && <div tabIndex={0} onPaste={onPaste} className="mx-auto mt-3 max-w-sm rounded border border-line p-2 focus:outline-none focus:ring-2 focus:ring-primary/40" aria-label="Vùng dán dữ liệu từ Excel">Bấm vào đây rồi Ctrl+V để dán từ Excel</div>}
        </div>
      ) : (
        <div ref={grid} role="grid" aria-label={`Bảng dự toán ${sheet.boqNo}`} aria-rowcount={rows.length + 1} aria-colcount={COLS.length + 1} aria-readonly={!editable || undefined}
          aria-multiselectable="true" aria-activedescendant={edit === null ? cellId(active.r, active.c) : undefined} tabIndex={0}
          onKeyDown={onKeyDown} onCopy={onCopy} onPaste={onPaste} onScroll={e => setScroll({ top: e.currentTarget.scrollTop, height: e.currentTarget.clientHeight })}
          className="relative h-[calc(100vh-16rem)] min-h-[360px] overflow-auto rounded-lg border border-line bg-surface text-sm focus:outline-none focus-visible:ring-2 focus-visible:ring-primary/40">
          <div style={{ width, height: (rows.length + 1) * ROW_H }} className="relative">
            <div role="row" aria-rowindex={1} className="sticky top-0 z-[2] grid border-b border-line bg-slate-100 text-xs font-semibold uppercase text-ink-muted" style={{ gridTemplateColumns: template, height: ROW_H }}>
              <div role="columnheader" aria-colindex={1} className="sticky left-0 flex items-center justify-center bg-slate-100"><span className="sr-only">Dòng</span>#</div>
              {COLS.map((c, ci) => <div key={c.key} role="columnheader" aria-colindex={ci + 2} className={cx('flex items-center border-l border-line px-2', c.align === 'right' && 'justify-end')}>{c.header}</div>)}
            </div>
            {rows.slice(first, last).map((r, k) => {
              const i = first + k;
              const sec = isSection(r);
              return (
                <div key={r.key} role="row" aria-rowindex={i + 2} aria-level={depth[i] + 1} className={cx('absolute left-0 grid border-b border-line/70', sec ? 'bg-slate-50 font-semibold' : 'bg-surface')}
                  style={{ top: (i + 1) * ROW_H, height: ROW_H, gridTemplateColumns: template, width }}>
                  <div role="rowheader" aria-colindex={1} className="sticky left-0 flex items-center justify-center bg-inherit text-[11px] text-ink-muted">{i + 1}</div>
                  {COLS.map((c, ci) => {
                    const isActive = active.r === i && active.c === ci;
                    const err = errOf(r, c.key);
                    const ro = !editable || !cellEditable(r, c.key);
                    let content: ReactNode;
                    if (c.key === 'amount') content = fmtNumber(totals[i]);
                    else if (c.key === 'quantity') content = sec ? '' : <>{r.quantitySource === 'TAKEOFF' && <Sigma className="mr-1 inline h-3 w-3 text-primary" aria-label="Từ diễn giải" />}{fmtNumber(Number(r.quantity))}</>;
                    else if (c.key === 'unitPrice') content = sec ? '' : <>{r.priceSource === 'ANALYSIS' && <FlaskConical className="mr-1 inline h-3 w-3 text-primary" aria-label="Từ phân tích đơn giá" />}{fmtNumber(Number(r.unitPrice))}</>;
                    else content = cellText(r, c.key);
                    return (
                      <div key={c.key} id={cellId(i, ci)} role="gridcell" aria-colindex={ci + 2} aria-selected={inSel(i, ci)} aria-readonly={ro || undefined}
                        aria-invalid={err ? true : undefined} title={err ?? (c.key === 'quantity' && r.quantitySource === 'TAKEOFF' ? 'Khối lượng từ diễn giải – Enter để mở'
                          : c.key === 'unitPrice' && r.priceSource === 'ANALYSIS' ? 'Đơn giá từ phân tích đơn giá – Enter để mở' : undefined)}
                        onMouseDown={e => { if (isActive && edit !== null) return; if (editing.current) commitEdit(editor.current?.value ?? ''); go(i, ci, e.shiftKey); }}
                        onDoubleClick={() => startEdit()}
                        className={cx('relative flex items-center overflow-hidden border-l border-line/70 px-2 whitespace-nowrap',
                          c.align === 'right' && 'justify-end tabular-nums', inSel(i, ci) && 'bg-primary-soft/60', isActive && 'outline outline-2 -outline-offset-2 outline-primary',
                          err && 'bg-rose-50 outline outline-1 -outline-offset-1 outline-danger', ro && c.key !== 'amount' && !sec && 'text-ink-muted', c.key === 'itemNo' && 'font-mono text-xs')}
                        style={c.key === 'description' ? { paddingLeft: 8 + depth[i] * 16 } : undefined}>
                        {isActive && edit !== null
                          ? <input ref={editor} aria-label={`${c.header} dòng ${i + 1}`} value={edit} onChange={e => setEdit(e.target.value)} onKeyDown={onEditorKey}
                              onBlur={e => { if (editing.current) commitEdit(e.target.value); }} className={cx('absolute inset-0 h-full w-full border-0 bg-white px-2 text-sm outline outline-2 outline-primary', c.align === 'right' && 'text-right')}
                              inputMode={c.key === 'quantity' || c.key === 'unitPrice' ? 'decimal' : undefined} />
                          : <span className="truncate">{content}</span>}
                      </div>);
                  })}
                </div>);
            })}
          </div>
        </div>
      )}
      <p className="mt-2 text-xs text-ink-muted">
        Phím tắt: mũi tên/Tab/Enter di chuyển · gõ hoặc F2 để sửa · Shift+mũi tên chọn vùng · Ctrl+C/Ctrl+V với Excel · Ctrl+D điền xuống · Delete xóa ô ·
        Insert thêm dòng · Ctrl+Delete xóa dòng · Alt+→/← vào/ra hạng mục · Alt+↑/↓ chuyển dòng · Ctrl+Z/Ctrl+Y hoàn tác/làm lại · Ctrl+S lưu. Tự lưu sau {AUTOSAVE_MS / 1000} giây.
      </p>

      <TakeoffPanel boqId={id} itemId={takeoffFor} open={takeoffFor != null} baseRevision={revRef.current} readOnly={!editable}
        onClose={() => { setTakeoffFor(null); grid.current?.focus(); }}
        onSaved={r => {
          revRef.current = r.contentRevision;
          const key = `i${r.row.id}`;
          const patch = { quantity: String(r.row.quantity), quantitySource: r.row.quantitySource, takeoffLines: r.row.takeoffLines };
          rowsRef.current = patchRow(rowsRef.current, key, patch);
          setRowsState(rowsRef.current);
          const b = baseRef.current.get(key);
          if (b) baseRef.current.set(key, { ...b, ...patch });
          hist.current = { past: hist.current.past.map(s => patchRow(s, key, patch)), future: hist.current.future.map(s => patchRow(s, key, patch)) };
          setServerTotal(r.totalAmount);
          qc.invalidateQueries({ queryKey: ['boq', id] });
        }} />
      <AnalysisDialog boqId={id} itemId={analysisFor} open={analysisFor != null} baseRevision={revRef.current} readOnly={!editable} currencyCode={sheet.currencyCode}
        onClose={() => { setAnalysisFor(null); grid.current?.focus(); }}
        onSaved={r => {
          revRef.current = r.contentRevision;
          const key = `i${r.row.id}`;
          const patch = { unitPrice: String(r.row.unitPrice), priceSource: r.row.priceSource, analysisComponents: r.row.analysisComponents };
          rowsRef.current = patchRow(rowsRef.current, key, patch);
          setRowsState(rowsRef.current);
          const b = baseRef.current.get(key);
          if (b) baseRef.current.set(key, { ...b, ...patch });
          hist.current = { past: hist.current.past.map(s => patchRow(s, key, patch)), future: hist.current.future.map(s => patchRow(s, key, patch)) };
          setServerTotal(r.totalAmount);
          qc.invalidateQueries({ queryKey: ['boq', id] });
        }} />
      <QsReviewDialog boqId={id} open={qsOpen} onClose={() => setQsOpen(false)} />
      <PriceSourcesDialog boqId={id} open={pricing === 'sources'} readOnly={!editable} currencyCode={sheet.currencyCode} onClose={() => setPricing(null)} onSaved={() => undefined} />
      <RepriceDialog boqId={id} open={pricing === 'reprice'} currencyCode={sheet.currencyCode} onClose={() => setPricing(null)}
        onApplied={() => { setLoadedFor(null); void q.refetch(); qc.invalidateQueries({ queryKey: ['boq', id] }); }} />
      <ConfirmDialog open={confirmReload} onClose={() => setConfirmReload(false)} title="Tải lại bảng dự toán"
        message="Bảng sẽ hiển thị dữ liệu mới nhất trên máy chủ. Các thay đổi chưa lưu trên màn hình này sẽ bị bỏ." confirmLabel="Tải lại" tone="danger" onConfirm={reload} />
      <ConfirmDialog open={blocker.state === 'blocked'} onClose={() => blocker.reset?.()} title="Rời trang khi chưa lưu?"
        message="Bảng dự toán còn thay đổi chưa lưu. Rời trang sẽ bỏ các thay đổi đó." confirmLabel="Rời trang" tone="danger" onConfirm={async () => blocker.proceed?.()} />
    </>
  );
}
