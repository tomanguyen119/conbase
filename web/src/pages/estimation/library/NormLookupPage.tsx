import { useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { GitCompare } from 'lucide-react';
import { Alert, Badge, Button, Card, Checkbox, EmptyState, Input, Modal, Spinner } from '../../../design-system';
import { PageHeader } from '../../../components/PageHeader';
import { useDebounce } from '../../../hooks/useDebounce';
import { errText } from '../../../modules/estimation/library/LibraryShared';
import { NormDialog } from '../../../modules/estimation/library/NormDialogs';
import { estLibraryApi } from '../../../services/estLibraryApi';
import type { NormCompareResult, NormHit } from '../../../types/estLibrary';
import { fmtNumber } from '../../../utils/format';
import { componentType, normMatch, normSetStatus, normSource } from '../../../utils/labels';

/**
 * Tra cứu định mức across the visible books: exact code first, then name, then approximate (word fragments + similarity) – the score is shown so the
 * user decides. Compare shows the same code in every visible book side by side.
 */
export default function NormLookupPage() {
  const [text, setText] = useState('');
  const q = useDebounce(text.trim(), 300);
  const [sets, setSets] = useState<number[]>([]);
  const [includeDraft, setIncludeDraft] = useState(false);
  const books = useQuery({ queryKey: ['est-normsets', 'pick-all'], queryFn: () => estLibraryApi.normSets({ pageSize: 200 }) });
  const hits = useQuery({ queryKey: ['est-norm-search', q, sets, includeDraft], enabled: q.length >= 2, queryFn: () => estLibraryApi.search(q, sets, includeDraft, 50) });
  const [view, setView] = useState<NormHit | null>(null);
  const [cmp, setCmp] = useState<{ code: string; data?: NormCompareResult; err?: string } | null>(null);
  const compare = async (code: string) => {
    setCmp({ code });
    try { setCmp({ code, data: await estLibraryApi.compareNorm(code) }); } catch (e) { setCmp({ code, err: errText(e) }); }
  };
  const resKeys = cmp?.data ? [...new Map(cmp.data.sides.flatMap(s => s.components).map(c => [c.resourceId, c])).values()] : [];
  return (
    <>
      <PageHeader title="Tra cứu định mức" subtitle="Tìm theo mã hiệu, tên công tác hoặc gần đúng trên các bộ định mức bạn được xem. Kết quả gần đúng có điểm tương đồng để bạn tự quyết định." />
      <Card className="mb-4 p-4">
        <div className="flex flex-col gap-3 lg:flex-row lg:items-center">
          <Input type="search" aria-label="Từ khóa tra cứu định mức" placeholder="VD: AF.11111 hoặc bê tông lót móng đá 4x6" value={text} onChange={e => setText(e.target.value)} className="lg:w-[28rem]" />
          <Checkbox label="Gồm bộ nháp" checked={includeDraft} onChange={setIncludeDraft} />
          {hits.isFetching && <Spinner className="h-4 w-4" />}
        </div>
        <fieldset className="mt-3">
          <legend className="text-sm text-ink-muted">Chỉ tìm trong bộ (để trống: mọi bộ)</legend>
          <div className="mt-1 flex flex-wrap gap-2">{(books.data?.items ?? []).map(b => {
            const on = sets.includes(b.id);
            return <button key={b.id} type="button" aria-pressed={on} onClick={() => setSets(s => (on ? s.filter(x => x !== b.id) : [...s, b.id]))}
              className={`rounded-full border px-3 py-1 text-xs ${on ? 'border-primary bg-primary-soft text-primary' : 'border-line text-ink'}`}>{b.setCode}</button>;
          })}</div>
        </fieldset>
      </Card>
      <Card>
        {q.length < 2 ? <EmptyState title="Nhập ít nhất 2 ký tự" description="Tìm theo mã hiệu (VD AF.111), tên công tác, hoặc mô tả gần đúng." />
          : hits.error ? <Alert tone="danger" className="m-4">{errText(hits.error)}</Alert>
          : hits.data && hits.data.length === 0 ? <EmptyState title="Không tìm thấy định mức" description="Thử từ khóa ngắn hơn hoặc chọn thêm bộ định mức." />
          : <ul className="divide-y divide-line" aria-live="polite">{(hits.data ?? []).map(h => (
            <li key={h.normId} className="flex flex-col gap-2 px-4 py-3 sm:flex-row sm:items-center">
              <button type="button" className="min-w-0 flex-1 text-left" onClick={() => setView(h)}>
                <p className="font-medium text-primary">{h.normCode} <span className="font-normal text-ink">· {h.uomText}</span></p>
                <p className="text-sm">{h.workName}</p>
                <p className="text-xs text-ink-muted">{h.setCode} – {h.setName}{h.chapter ? ` · ${h.chapter}` : ''}</p>
              </button>
              <div className="flex flex-wrap items-center gap-1">
                <Badge tone={normSource[h.sourceType]?.tone}>{normSource[h.sourceType]?.label}</Badge>
                {h.setStatus !== 'PUBLISHED' && <Badge tone={normSetStatus[h.setStatus]?.tone}>{normSetStatus[h.setStatus]?.label}</Badge>}
                <Badge tone={h.match === 'APPROXIMATE' ? 'warning' : 'success'}>{normMatch[h.match] ?? h.match}{h.match === 'APPROXIMATE' ? ` ${Math.round(h.score * 100)}%` : ''}</Badge>
                <Button size="sm" variant="secondary" icon={<GitCompare className="h-4 w-4" />} onClick={() => compare(h.normCode)}>So sánh các bộ</Button>
              </div>
            </li>))}</ul>}
      </Card>
      {view && <NormDialog open setId={view.normSetId} normId={view.normId} editable={false} onClose={() => setView(null)} onSaved={() => undefined} />}
      <Modal open={!!cmp} onClose={() => setCmp(null)} size="xl" title={`So sánh định mức ${cmp?.code ?? ''} giữa các bộ`} footer={<Button variant="secondary" onClick={() => setCmp(null)}>Đóng</Button>}>
        {cmp?.err ? <Alert tone="danger">{cmp.err}</Alert> : !cmp?.data ? <Spinner className="h-5 w-5" /> : (
          <div className="overflow-x-auto">
            <table className="w-full min-w-[640px] text-sm">
              <caption className="sr-only">Hao phí của định mức {cmp.code} trong từng bộ</caption>
              <thead><tr className="border-b border-line text-left text-ink-muted">
                <th scope="col" className="px-2 py-1 font-medium">Tài nguyên</th>
                {cmp.data.sides.map(s => <th key={s.normId} scope="col" className="px-2 py-1 text-right font-medium">{s.setCode}<br /><span className="text-xs font-normal">{s.uomText}</span></th>)}</tr></thead>
              <tbody>{resKeys.map(r => {
                const vals = cmp.data!.sides.map(s => s.components.find(c => c.resourceId === r.resourceId)?.consumption ?? null);
                const differs = new Set(vals.map(v => v ?? -1)).size > 1;
                return (
                  <tr key={r.resourceId} className={`border-b border-line ${differs ? 'bg-warning-soft' : ''}`}>
                    <th scope="row" className="px-2 py-1 text-left font-normal">{r.resourceCode} – {r.resourceName} <span className="text-xs text-ink-muted">({componentType[r.componentType]}, {r.uomText})</span></th>
                    {vals.map((v, i) => <td key={i} className="px-2 py-1 text-right tabular-nums">{v == null ? '—' : fmtNumber(v)}</td>)}
                  </tr>);
              })}</tbody>
            </table>
            {cmp.data.sides.length < 2 && <p className="mt-2 text-sm text-ink-muted">Mã hiệu này chỉ có trong một bộ bạn được xem.</p>}
          </div>)}
      </Modal>
    </>
  );
}
