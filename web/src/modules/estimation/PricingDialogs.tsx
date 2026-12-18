import { useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { ArrowDown, ArrowUp, Plus, Trash2 } from 'lucide-react';
import { Alert, Badge, Button, IconButton, Modal, PageLoader, Select, cx, toast } from '../../design-system';
import { analysisApi } from '../../services/estimationApi';
import { estLibraryApi } from '../../services/estLibraryApi';
import { HttpError } from '../../services/http';
import type { BoqPriceSourceDto, RepriceResult } from '../../types/estimation';
import { fmtDate, fmtNumber } from '../../utils/format';
import { priceSetSource } from '../../utils/labels';

const MAX_SOURCES = 10;
interface Src { priceSetId: number; setCode: string; setName: string; sourceType: string; periodFrom: string | null; periodTo: string | null; prices: number }

/**
 * Bộ giá áp dụng cho BOQ (docs/19 §5.6): published price books in priority order – a resource takes its price from the first book that has it.
 * Changing the list changes no price already in an analysis: "Cập nhật giá" reprices with a preview first.
 */
export function PriceSourcesDialog({ boqId, open, readOnly, currencyCode, onClose, onSaved }: {
  boqId: number; open: boolean; readOnly: boolean; currencyCode: string; onClose: () => void; onSaved: (list: BoqPriceSourceDto[]) => void;
}) {
  const q = useQuery({ queryKey: ['boq-price-sources', boqId], queryFn: () => analysisApi.priceSources(boqId), enabled: open, gcTime: 0 });
  const sets = useQuery({ queryKey: ['price-sets-published', currencyCode], queryFn: () => estLibraryApi.priceSets({ status: 'PUBLISHED', pageSize: 200 }), enabled: open && !readOnly });
  const [list, setList] = useState<Src[] | null>(null);
  const [loadedFor, setLoadedFor] = useState<unknown>(null);
  const [pick, setPick] = useState('');
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  if (q.data && loadedFor !== q.data) { setLoadedFor(q.data); setList([...q.data].sort((a, b) => a.priority - b.priority)); setErrs({}); }
  const candidates = (sets.data?.items ?? []).filter(s => s.status === 'PUBLISHED' && s.currencyCode === currencyCode && !list?.some(l => l.priceSetId === s.id));
  const add = () => {
    const s = candidates.find(c => String(c.id) === pick);
    if (!s || !list) return;
    setList([...list, { priceSetId: s.id, setCode: s.setCode, setName: s.setName, sourceType: s.sourceType, periodFrom: s.periodFrom, periodTo: s.periodTo, prices: s.prices }]);
    setPick('');
  };
  const move = (i: number, d: -1 | 1) => setList(l => { const n = [...l!]; const j = i + d; if (j < 0 || j >= n.length) return n; [n[i], n[j]] = [n[j], n[i]]; return n; });
  const save = async () => {
    if (!list) return;
    setBusy(true); setErrs({});
    try {
      const r = await analysisApi.setPriceSources(boqId, list.map(l => l.priceSetId));
      onSaved(r); toast.success('Đã lưu bộ giá áp dụng. Giá trong các phân tích chỉ đổi khi “Cập nhật giá”.'); onClose();
    } catch (e) { if (e instanceof HttpError) setErrs({ ...e.fieldErrors, _: e.message }); else toast.error(e); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} size="lg" title="Bộ giá áp dụng cho BOQ"
      description="Tài nguyên lấy giá ở bộ giá đầu tiên (theo thứ tự) có giá của nó. Chỉ chọn bộ giá đã phát hành, cùng loại tiền với BOQ; tối đa 10 bộ."
      footer={<><Button variant="secondary" onClick={onClose}>{readOnly ? 'Đóng' : 'Hủy'}</Button>{!readOnly && <Button loading={busy} disabled={!list} onClick={save}>Lưu thứ tự</Button>}</>}>
      {q.isLoading || !list ? <PageLoader /> : (
        <>
          {errs._ && <Alert tone="danger" className="mb-3">{errs._}</Alert>}
          {list.length === 0 && <p className="py-3 text-center text-sm text-ink-muted">Chưa áp dụng bộ giá nào – mọi giá trong phân tích phải nhập tay.</p>}
          <ol className="divide-y divide-line rounded border border-line" aria-label="Bộ giá theo thứ tự ưu tiên">
            {list.map((s, i) => (
              <li key={s.priceSetId} className={cx('flex flex-wrap items-center gap-2 px-3 py-2 text-sm', errs[`priceSetIds[${i}]`] && 'bg-rose-50')}>
                <span className="w-6 text-ink-muted">{i + 1}.</span>
                <span className="font-mono text-xs">{s.setCode}</span><span className="min-w-0 flex-1 truncate">{s.setName}</span>
                <Badge tone={priceSetSource[s.sourceType]?.tone}>{priceSetSource[s.sourceType]?.label ?? s.sourceType}</Badge>
                <span className="text-xs text-ink-muted">{s.periodFrom ? `${fmtDate(s.periodFrom)} – ${fmtDate(s.periodTo)}` : ''} · {fmtNumber(s.prices)} giá</span>
                {errs[`priceSetIds[${i}]`] && <p className="w-full text-xs text-danger" role="alert">{errs[`priceSetIds[${i}]`]}</p>}
                {!readOnly && <span className="flex">
                  <IconButton label={`Đưa ${s.setCode} lên`} disabled={i === 0} onClick={() => move(i, -1)}><ArrowUp className="h-4 w-4" /></IconButton>
                  <IconButton label={`Đưa ${s.setCode} xuống`} disabled={i === list.length - 1} onClick={() => move(i, 1)}><ArrowDown className="h-4 w-4" /></IconButton>
                  <IconButton label={`Bỏ ${s.setCode}`} onClick={() => setList(list.filter((_, k) => k !== i))}><Trash2 className="h-4 w-4" /></IconButton>
                </span>}
              </li>))}
          </ol>
          {errs.priceSetIds && <p className="mt-2 text-sm text-danger" role="alert">{errs.priceSetIds}</p>}
          {!readOnly && list.length < MAX_SOURCES && <div className="mt-3 flex gap-2">
            <Select aria-label="Chọn bộ giá để thêm" value={pick} onChange={e => setPick(e.target.value)}>
              <option value="">— Thêm bộ giá đã phát hành —</option>
              {candidates.map(s => <option key={s.id} value={s.id}>{s.setCode} – {s.setName}</option>)}
            </Select>
            <Button variant="secondary" icon={<Plus className="h-4 w-4" />} disabled={!pick} onClick={add}>Thêm</Button>
          </div>}
        </>
      )}
    </Modal>
  );
}

/** Cập nhật giá: re-reads the prices of every analysed line from the BOQ's price books – preview first, then apply with the previewed revision. */
export function RepriceDialog({ boqId, open, currencyCode, onClose, onApplied }: {
  boqId: number; open: boolean; currencyCode: string; onClose: () => void; onApplied: (r: RepriceResult) => void;
}) {
  const q = useQuery({ queryKey: ['reprice-preview', boqId], queryFn: () => analysisApi.repricePreview(boqId), enabled: open, gcTime: 0 });
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState<string | null>(null);
  const p = q.data;
  const changed = p?.rows.filter(r => r.changed > 0 || r.oldUnitPrice !== r.newUnitPrice) ?? [];
  const apply = async () => {
    if (!p) return;
    setBusy(true); setErr(null);
    try {
      const r = await analysisApi.reprice(boqId, p.baseRevision, null);
      onApplied(r);
      toast.success(`Đã cập nhật giá ${r.components} hao phí trên ${r.items} dòng.${r.missingPrices ? ` ${r.missingPrices} hao phí không có giá – giữ giá cũ.` : ''}`);
      onClose();
    } catch (e) {
      if (e instanceof HttpError && e.status === 409) setErr('Bảng dự toán vừa thay đổi sau khi xem trước – xem trước lại rồi áp dụng.');
      else setErr(e instanceof Error ? e.message : String(e));
    } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} size="xl" title="Cập nhật giá từ bộ giá"
      description="Xem trước: giá của các hao phí lấy từ bộ giá được đọc lại theo thứ tự ưu tiên hiện tại. Giá nhập tay giữ nguyên; tài nguyên không còn giá giữ giá cũ."
      footer={<>
        {p && <span className="mr-auto text-sm">Tổng: <span className="tabular-nums">{fmtNumber(p.oldTotal)}</span> → <b className="tabular-nums">{fmtNumber(p.newTotal)}</b> {currencyCode}</span>}
        <Button variant="secondary" onClick={onClose}>Đóng</Button>
        {err && <Button variant="secondary" onClick={() => { setErr(null); void q.refetch(); }}>Xem trước lại</Button>}
        <Button loading={busy} disabled={!p || p.changedItems === 0} onClick={apply}>Áp dụng</Button>
      </>}>
      {q.isLoading || !p ? <PageLoader /> : (
        <>
          {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
          <p className="mb-3 text-sm">{fmtNumber(p.items)} dòng có phân tích · <b>{fmtNumber(p.changedItems)}</b> dòng đổi giá{p.missingPrices > 0 && <> · <span className="text-amber-700">{fmtNumber(p.missingPrices)} hao phí không có giá trong bộ giá</span></>}</p>
          {changed.length === 0 ? <p className="py-4 text-center text-sm text-ink-muted">Không có giá nào thay đổi.</p> : (
            <div className="max-h-[50vh] overflow-auto">
              <table className="w-full min-w-[760px] text-left text-sm">
                <caption className="sr-only">Các dòng đổi giá</caption>
                <thead className="sticky top-0 bg-slate-50 text-xs uppercase text-ink-muted"><tr>
                  <th className="px-2 py-2">STT</th><th className="px-2 py-2">Nội dung</th><th className="px-2 py-2 text-right">Đơn giá cũ</th><th className="px-2 py-2 text-right">Đơn giá mới</th>
                  <th className="px-2 py-2 text-right">Thành tiền mới</th><th className="px-2 py-2 text-right">Chênh lệch</th></tr></thead>
                <tbody className="divide-y divide-line">{changed.map(r => (
                  <tr key={r.boqItemId}>
                    <td className="px-2 py-1 font-mono text-xs">{r.itemNo}</td><td className="px-2 py-1">{r.description}{r.missing > 0 && <span className="ml-1 text-xs text-amber-700">({r.missing} không có giá)</span>}</td>
                    <td className="px-2 py-1 text-right tabular-nums">{fmtNumber(r.oldUnitPrice)}</td><td className="px-2 py-1 text-right tabular-nums">{fmtNumber(r.newUnitPrice)}</td>
                    <td className="px-2 py-1 text-right tabular-nums">{fmtNumber(r.newAmount)}</td>
                    <td className={cx('px-2 py-1 text-right tabular-nums', r.newAmount > r.oldAmount ? 'text-danger' : r.newAmount < r.oldAmount ? 'text-emerald-700' : '')}>{fmtNumber(r.newAmount - r.oldAmount)}</td>
                  </tr>))}</tbody>
              </table>
            </div>)}
        </>
      )}
    </Modal>
  );
}
