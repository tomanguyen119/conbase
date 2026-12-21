import { useEffect, useRef, useState } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import { useQuery } from '@tanstack/react-query';
import { Sparkles } from 'lucide-react';
import { Alert, Button, IconButton, Input, Modal } from '../../design-system';
import { useCan } from '../../hooks/usePermission';
import { unifiedApi } from '../../services/unifiedApi';
import { P } from '../../types/permissions';
import type { CommandResult } from '../../types/unified';
import { safeRoute } from './labels';
import { Provenance } from './UnifiedViews';

/**
 * Global AI command (Ctrl+J): understands a few business questions, answers from the reader's own data with source and time, and opens the
 * matching screen. It never writes anything and never runs text as a query.
 */
export function CommandBox({ shortcut = false }: { shortcut?: boolean }) {
  const can = useCan(P.intel.view);
  const [open, setOpen] = useState(false);
  useEffect(() => {
    if (!can || !shortcut) return;
    const k = (e: KeyboardEvent) => { if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'j') { e.preventDefault(); setOpen(true); } };
    document.addEventListener('keydown', k); return () => document.removeEventListener('keydown', k);
  }, [can, shortcut]);
  if (!can) return null;
  return (
    <>
      <IconButton label="Hỏi Conbase (Ctrl+J)" onClick={() => setOpen(true)}><Sparkles className="h-5 w-5" /></IconButton>
      {open && <CommandDialog onClose={() => setOpen(false)} />}
    </>
  );
}

export function CommandDialog({ onClose }: { onClose: () => void }) {
  const nav = useNavigate();
  const [text, setText] = useState('');
  const [busy, setBusy] = useState(false);
  const [result, setResult] = useState<CommandResult | null>(null);
  const [error, setError] = useState<string | null>(null);
  const input = useRef<HTMLInputElement>(null);
  const examples = useQuery({ queryKey: ['intel-examples'], queryFn: unifiedApi.examples, staleTime: Infinity });
  useEffect(() => { input.current?.focus(); }, []);
  const go = (to: string | null) => { const r = safeRoute(to); if (r) { onClose(); nav(r); } };
  const run = async (t: string, projectId?: number) => {
    const v = t.trim();
    if (v.length < 3) { setError('Nhập câu hỏi từ 3 ký tự.'); return; }
    setBusy(true); setError(null);
    try {
      const r = await unifiedApi.command(v, projectId);
      setResult(r);
      if (r.outcome === 'NAVIGATED' && r.route) go(r.route);
    } catch (e) { setError(e instanceof Error ? e.message : String(e)); } finally { setBusy(false); }
  };
  return (
    <Modal open onClose={onClose} size="lg" title="Hỏi Conbase" description="Hỏi về dự án, lợi nhuận, hợp đồng, dòng tiền… Câu trả lời chỉ dùng dữ liệu bạn được xem.">
      <form onSubmit={e => { e.preventDefault(); void run(text); }} className="flex gap-2">
        <Input ref={input} value={text} onChange={e => setText(e.target.value)} maxLength={500} aria-label="Câu hỏi" placeholder="Ví dụ: Dự án nào có nguy cơ thiếu tiền trong 30 ngày tới?" className="min-w-0 flex-1" />
        <Button type="submit" loading={busy} className="shrink-0">Hỏi</Button>
      </form>
      {error && <Alert tone="danger" className="mt-3">{error}</Alert>}
      {!result && !!examples.data?.length && (
        <div className="mt-3"><p className="text-xs font-semibold uppercase text-ink-muted">Gợi ý</p>
          <ul className="mt-1 space-y-1">{examples.data.map(x => <li key={x}><button type="button" className="text-left text-sm text-primary hover:underline" onClick={() => setText(x.replace(/<[^>]+>/g, '').trim() + ' ')}>{x}</button></li>)}</ul>
        </div>)}
      {result && (
        <div className="mt-4 space-y-2" data-testid="command-result" aria-live="polite">
          <p className="text-sm"><span className="font-semibold">{result.intentLabel}</span>{result.projectCode && ` · ${result.projectCode}`}</p>
          <p className="text-sm">{result.message}</p>
          {result.lines.map((l, i) => (
            <div key={i} className="rounded-lg border border-line p-2">
              <p className="text-sm text-ink">{l.text}</p>
              <Provenance kind={l.dataKind} asOf={l.asOf} source={l.sourceLabel} route={l.route} />
            </div>))}
          {result.candidates.length > 0 && (
            <div><p className="text-sm text-ink-muted">Chọn dự án:</p>
              <ul className="mt-1 flex flex-wrap gap-2">{result.candidates.map(c => (
                <li key={c.projectId}><Button size="sm" variant="secondary" onClick={() => run(text, c.projectId)}>{c.projectCode} · {c.projectName}</Button></li>))}</ul>
            </div>)}
          {result.suggestions.length > 0 && <ul className="list-disc pl-5 text-sm text-ink-muted">{result.suggestions.map(s => <li key={s}>{s}</li>)}</ul>}
          {safeRoute(result.route) && <Link to={safeRoute(result.route)!} onClick={onClose} className="inline-block text-sm font-medium text-primary hover:underline">Mở màn hình dữ liệu</Link>}
        </div>)}
    </Modal>
  );
}
