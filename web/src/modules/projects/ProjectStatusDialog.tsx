import { useState } from 'react';
import { Link } from 'react-router-dom';
import { Alert, Button, Field, Modal, Textarea } from '../../design-system';
import { projectOpenItems, type OpenItemGroup } from './openItems';

interface Props {
  open: boolean; projectId: number; title: string; message: string; tone?: 'primary' | 'danger'; requireReason: boolean;
  onClose: () => void; onConfirm: (reason: string) => Promise<unknown>;
}

/**
 * Change of project status. When the server refuses COMPLETED / CLOSED because documents are still open (PROJECT_HAS_OPEN_ITEMS, Q1),
 * the documents are listed with links so the user can finish them, instead of a single error line.
 */
export function ProjectStatusDialog({ open, projectId, title, message, tone = 'primary', requireReason, onClose, onConfirm }: Props) {
  const [reason, setReason] = useState('');
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState<string>();
  const [openItems, setOpenItems] = useState<OpenItemGroup[] | null>(null);
  const reset = () => { setReason(''); setErr(undefined); setOpenItems(null); };
  const close = () => { if (!busy) { reset(); onClose(); } };
  const submit = async () => {
    if (requireReason && !reason.trim()) { setErr('Vui lòng nhập lý do.'); return; }
    setBusy(true); setErr(undefined); setOpenItems(null);
    try { await onConfirm(reason.trim()); reset(); onClose(); }
    catch (e) {
      const groups = projectOpenItems(e, projectId);
      setErr(e instanceof Error ? e.message : String(e));
      setOpenItems(groups);
    } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={close} title={title} size={openItems ? 'md' : 'sm'}
      footer={<><Button variant="secondary" onClick={close} disabled={busy}>{openItems ? 'Đóng' : 'Hủy bỏ'}</Button>
        {!openItems && <Button variant={tone} loading={busy} onClick={submit}>Xác nhận</Button>}</>}>
      <p className="text-sm text-ink">{message}</p>
      {!openItems && (
        <Field label="Lý do" required={requireReason} error={err} className="mt-4">
          <Textarea value={reason} onChange={e => setReason(e.target.value)} maxLength={1000} />
        </Field>
      )}
      {openItems ? (
        <div className="mt-4 space-y-3">
          <Alert tone="danger">{err}</Alert>
          <p className="text-sm text-ink-muted">Hoàn tất (duyệt / đóng) các chứng từ dưới đây rồi chuyển trạng thái lại.</p>
          {openItems.map(g => (
            <section key={g.kind} aria-label={g.title}>
              <h3 className="text-sm font-semibold">{g.title} ({g.items.length})</h3>
              <ul className="mt-1 divide-y divide-line rounded-lg border border-line">{g.items.map(i => (
                <li key={`${g.kind}-${i.id}`} className="flex items-center justify-between gap-3 px-3 py-1.5 text-sm">
                  <Link className="font-medium text-primary hover:underline" to={i.href} onClick={close}>{i.docNo}</Link>
                  <span className="text-ink-muted">{i.statusLabel}</span>
                </li>))}</ul>
            </section>))}
        </div>
      ) : null}
    </Modal>
  );
}
