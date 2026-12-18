import { useMemo, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { Plus, Trash2 } from 'lucide-react';
import { Alert, Button, IconButton, Modal, PageLoader, cx, toast } from '../../design-system';
import { boqSheetApi } from '../../services/estimationApi';
import { HttpError } from '../../services/http';
import type { TakeoffLineInput, TakeoffSaveResult } from '../../types/estimation';
import { fmtNumber } from '../../utils/format';
import { formulaVariables, previewTakeoff } from '../../utils/formula';
import { parseSheetNumber } from './sheetModel';

interface Line { k: number; description: string; formula: string; d1: string; d2: string; d3: string; count: string; isDeduction: boolean;
  floor: string; zone: string; subZone: string; componentType: string; drawingRef: string; note: string }
let lk = 0;
const blank = (): Line => ({ k: ++lk, description: '', formula: '', d1: '', d2: '', d3: '', count: '', isDeduction: false, floor: '', zone: '', subZone: '', componentType: '', drawingRef: '', note: '' });
const num = (s: string) => { const v = parseSheetNumber(s); return v === null || v === '' ? null : v; };
const txt = (v: number | null) => (v == null ? '' : String(v).replace('.', ','));
const opt = (s: string) => s.trim() || null;

/**
 * Diễn giải khối lượng of one line (docs/19 §5.2): dimensions D1·D2·D3, count N, an optional formula over them, deduction lines, where it is
 * (tầng, khu vực, cấu kiện, bản vẽ). The result shows while typing (same rules as the server); the server recomputes when saving and the line's
 * quantity becomes the total. Empty takeoff → the line goes back to a typed quantity.
 */
export function TakeoffPanel({ boqId, itemId, open, baseRevision, readOnly, onClose, onSaved }: {
  boqId: number; itemId: number | null; open: boolean; baseRevision: number; readOnly: boolean; onClose: () => void; onSaved: (r: TakeoffSaveResult) => void;
}) {
  const q = useQuery({ queryKey: ['takeoff', boqId, itemId], queryFn: () => boqSheetApi.takeoff(boqId, itemId!), enabled: open && itemId != null, gcTime: 0 });
  const [lines, setLines] = useState<Line[] | null>(null);
  const [loadedFor, setLoadedFor] = useState<unknown>(null);
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  if (q.data && loadedFor !== q.data) { // render-phase sync when the takeoff (re)loads
    setLoadedFor(q.data);
    setErrs({});
    setLines(q.data.lines.map(l => ({ k: ++lk, description: l.description ?? '', formula: l.formula ?? '', d1: txt(l.d1), d2: txt(l.d2), d3: txt(l.d3), count: txt(l.count),
      isDeduction: l.isDeduction, floor: l.floor ?? '', zone: l.zone ?? '', subZone: l.subZone ?? '', componentType: l.componentType ?? '', drawingRef: l.drawingRef ?? '', note: l.note ?? '' })));
  }
  const editable = !readOnly && !!q.data?.editable;
  const decimals = q.data?.quantityDecimals ?? 3;
  const preview = useMemo(() => previewTakeoff((lines ?? []).map(l => ({
    formula: l.formula, d1: num(l.d1) ?? undefined, d2: num(l.d2) ?? undefined, d3: num(l.d3) ?? undefined, count: num(l.count) ?? undefined, isDeduction: l.isDeduction,
  })), decimals), [lines, decimals]);
  const set = (i: number, patch: Partial<Line>) => setLines(ls => ls!.map((l, k) => (k === i ? { ...l, ...patch } : l)));
  const save = async () => {
    if (!lines || itemId == null) return;
    const bad = lines.findIndex(l => [l.d1, l.d2, l.d3, l.count].some(v => v.trim() !== '' && parseSheetNumber(v) === null));
    if (bad >= 0) { setErrs({ _: `Dòng ${bad + 1}: kích thước hoặc số lượng không phải là số.` }); return; }
    setBusy(true); setErrs({});
    try {
      const body: TakeoffLineInput[] = lines.map(l => ({
        description: opt(l.description), formula: opt(l.formula), d1: num(l.d1) == null ? null : Number(num(l.d1)), d2: num(l.d2) == null ? null : Number(num(l.d2)),
        d3: num(l.d3) == null ? null : Number(num(l.d3)), count: num(l.count) == null ? null : Number(num(l.count)), isDeduction: l.isDeduction,
        floor: opt(l.floor), zone: opt(l.zone), subZone: opt(l.subZone), componentType: opt(l.componentType), drawingRef: opt(l.drawingRef), note: opt(l.note),
      }));
      const r = await boqSheetApi.saveTakeoff(boqId, itemId, baseRevision, body);
      onSaved(r);
      toast.success(r.takeoff.lines.length ? `Đã lưu diễn giải – khối lượng ${fmtNumber(r.row.quantity)}.` : 'Đã bỏ diễn giải – khối lượng nhập tay.');
      onClose();
    } catch (e) {
      if (e instanceof HttpError) setErrs({ ...e.fieldErrors, _: e.status === 409 ? 'Bảng dự toán vừa được người khác thay đổi – đóng lại và tải lại bảng trước khi lưu.' : e.message });
      else toast.error(e);
    } finally { setBusy(false); }
  };
  const cell = 'h-8 w-full rounded border border-line bg-surface px-1.5 text-sm outline-none focus:border-primary focus:ring-2 focus:ring-primary/30 disabled:bg-slate-50';
  const lineErr = (i: number, f: string) => errs[`lines[${i}].${f}`];
  return (
    <Modal open={open} onClose={onClose} size="xl" title={q.data ? `Diễn giải khối lượng · ${q.data.itemNo} ${q.data.description}` : 'Diễn giải khối lượng'}
      description="Kết quả dòng = công thức theo D1, D2, D3, N; không có công thức thì nhân các giá trị đã nhập. Dòng “Trừ” được trừ khỏi tổng. Số thập phân dùng dấu phẩy (0,22) trong ô số, dấu chấm trong công thức."
      footer={<>
        <span className="mr-auto text-sm" aria-live="polite">{preview.quantity != null
          ? <>Khối lượng: <b className="tabular-nums">{fmtNumber(Number(preview.quantity))}</b> {q.data?.uomCode}</>
          : <span className="text-danger">{preview.error ?? 'Còn dòng chưa hợp lệ'}</span>}</span>
        <Button variant="secondary" onClick={onClose}>{editable ? 'Hủy' : 'Đóng'}</Button>
        {editable && <Button loading={busy} onClick={save} disabled={!lines}>Lưu diễn giải</Button>}
      </>}>
      {q.isLoading || !lines ? <PageLoader /> : (
        <>
          {errs._ && <Alert tone="danger" className="mb-3">{errs._}</Alert>}
          {!editable && <Alert tone="info" className="mb-3">Phiên bản đã duyệt/khóa – chỉ xem.</Alert>}
          <div className="overflow-x-auto">
            <table className="w-full min-w-[900px] text-left text-sm">
              <caption className="sr-only">Các dòng diễn giải khối lượng</caption>
              <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr>
                <th className="px-1 py-2">#</th><th className="px-1 py-2">Diễn giải</th><th className="px-1 py-2">Tầng</th><th className="px-1 py-2">Khu vực</th>
                <th className="px-1 py-2">Cấu kiện</th><th className="px-1 py-2">Bản vẽ</th><th className="px-1 py-2">Công thức</th>
                <th className="px-1 py-2 text-right">D1</th><th className="px-1 py-2 text-right">D2</th><th className="px-1 py-2 text-right">D3</th><th className="px-1 py-2 text-right">N</th>
                <th className="px-1 py-2 text-center">Trừ</th><th className="px-1 py-2 text-right">Kết quả</th>{editable && <th className="px-1 py-2"><span className="sr-only">Xóa</span></th>}
              </tr></thead>
              <tbody className="divide-y divide-line">{lines.map((l, i) => {
                const p = preview.lines[i];
                const vars = formulaVariables(l.formula);
                const inp = (f: keyof Line, label: string, w: string, extra?: string) => (
                  <td className={cx('px-1 py-1', w)}>
                    <input aria-label={`${label} dòng ${i + 1}`} disabled={!editable} value={l[f] as string} onChange={e => set(i, { [f]: e.target.value })}
                      aria-invalid={!!lineErr(i, f.toLowerCase()) || (p?.field === f) || undefined}
                      className={cx(cell, extra, (lineErr(i, f.toLowerCase()) || p?.field === f) && 'border-danger', f === 'formula' || ['d1', 'd2', 'd3', 'count'].includes(f) ? 'tabular-nums' : '')}
                      inputMode={['d1', 'd2', 'd3', 'count'].includes(f) ? 'decimal' : undefined} />
                  </td>);
                return (
                  <tr key={l.k} className={cx(l.isDeduction && 'bg-rose-50/60')}>
                    <td className="px-1 py-1 text-xs text-ink-muted">{i + 1}</td>
                    {inp('description', 'Diễn giải', 'min-w-[150px]')}{inp('floor', 'Tầng', 'w-16')}{inp('zone', 'Khu vực', 'w-20')}
                    {inp('componentType', 'Cấu kiện', 'w-20')}{inp('drawingRef', 'Bản vẽ', 'w-20')}{inp('formula', 'Công thức', 'min-w-[140px]', 'font-mono')}
                    {inp('d1', 'D1', 'w-16', 'text-right')}{inp('d2', 'D2', 'w-16', 'text-right')}{inp('d3', 'D3', 'w-16', 'text-right')}{inp('count', 'N', 'w-14', 'text-right')}
                    <td className="px-1 py-1 text-center"><input type="checkbox" aria-label={`Dòng trừ ${i + 1}`} disabled={!editable} checked={l.isDeduction}
                      onChange={e => set(i, { isDeduction: e.target.checked })} className="h-4 w-4 accent-primary" /></td>
                    <td className="whitespace-nowrap px-1 py-1 text-right tabular-nums">
                      {p?.result != null ? <span className={cx(l.isDeduction && 'text-danger')}>{l.isDeduction ? '−' : ''}{fmtNumber(Number(p.result))}</span>
                        : <span className="text-xs text-danger" role="alert">{p?.error}</span>}
                      {(lineErr(i, 'formula') || lineErr(i, 'd1') || lineErr(i, 'count')) && <p className="text-xs text-danger" role="alert">{lineErr(i, 'formula') ?? lineErr(i, 'd1') ?? lineErr(i, 'count')}</p>}
                      {vars.length > 0 && p?.result != null && <p className="text-[11px] text-ink-muted">{vars.join(' · ')}</p>}
                    </td>
                    {editable && <td className="px-1 py-1"><IconButton label={`Xóa dòng diễn giải ${i + 1}`} onClick={() => setLines(ls => ls!.filter((_, k) => k !== i))}><Trash2 className="h-4 w-4" /></IconButton></td>}
                  </tr>);
              })}</tbody>
            </table>
          </div>
          {lines.length === 0 && <p className="py-4 text-center text-sm text-ink-muted">Chưa có dòng diễn giải – khối lượng đang nhập tay.</p>}
          {editable && <div className="mt-3 flex flex-wrap items-center gap-2">
            <Button size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />} onClick={() => setLines(ls => [...ls!, blank()])}>Thêm dòng</Button>
            <Button size="sm" variant="ghost" onClick={() => setLines(ls => [...ls!, { ...blank(), isDeduction: true, description: 'Trừ ' }])}>Thêm dòng trừ</Button>
            <span className="text-xs text-ink-muted">Hàm: ROUND, MIN, MAX, ABS, SQRT, IF, PI · ví dụ <code className="font-mono">(D1+D2)/2*D3*N</code></span>
          </div>}
        </>
      )}
    </Modal>
  );
}
