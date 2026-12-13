import { useState } from 'react';
import { Button, Field, Modal, Textarea } from '../design-system';

interface Props {
  open: boolean; title: string; message: string; confirmLabel: string; tone?: 'primary' | 'danger' | 'success';
  requireReason?: boolean; reasonLabel?: string; onClose: () => void; onConfirm: (reason: string) => Promise<unknown>;
}
/** Confirmation with optional mandatory reason (used for reject/return/cancel — the server also enforces the comment). */
export function ConfirmDialog({ open, title, message, confirmLabel, tone = 'primary', requireReason, reasonLabel = 'Lý do', onClose, onConfirm }: Props) {
  const [reason, setReason] = useState('');
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState<string>();
  const close = () => { if (!busy) { setReason(''); setErr(undefined); onClose(); } };
  const submit = async () => {
    if (requireReason && !reason.trim()) { setErr('Vui lòng nhập lý do.'); return; }
    setBusy(true);
    try { await onConfirm(reason.trim()); setReason(''); setErr(undefined); onClose(); }
    catch (e) { setErr(e instanceof Error ? e.message : String(e)); }
    finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={close} title={title} size="sm"
      footer={<><Button variant="secondary" onClick={close} disabled={busy}>Hủy bỏ</Button><Button variant={tone} loading={busy} onClick={submit}>{confirmLabel}</Button></>}>
      <p className="text-sm text-ink">{message}</p>
      {(requireReason !== undefined) && (
        <Field label={reasonLabel} required={requireReason} error={err} className="mt-4">
          <Textarea value={reason} onChange={e => setReason(e.target.value)} maxLength={1000} />
        </Field>
      )}
      {requireReason === undefined && err && <p role="alert" className="mt-3 text-sm text-danger">{err}</p>}
    </Modal>
  );
}
