import { useState } from 'react';
import { Copy, Download } from 'lucide-react';
import { Alert, Button, Checkbox, Modal, toast } from '../../design-system';

/** Shows freshly generated recovery codes once. The server keeps only their hashes: they cannot be shown again. */
export function RecoveryCodesDialog({ codes, onClose }: { codes: string[] | null; onClose: () => void }) {
  const [saved, setSaved] = useState(false);
  if (!codes) return null;
  const text = codes.join('\n');
  const copy = async () => {
    try { await navigator.clipboard.writeText(text); toast.success('Đã sao chép mã khôi phục.'); } catch { toast.error('Trình duyệt không cho phép sao chép.'); }
  };
  const download = () => {
    const url = URL.createObjectURL(new Blob([`CONBASE – mã khôi phục (mỗi mã dùng một lần)\n\n${text}\n`], { type: 'text/plain' }));
    const a = Object.assign(document.createElement('a'), { href: url, download: 'conbase-ma-khoi-phuc.txt' });
    document.body.appendChild(a); a.click(); a.remove();
    setTimeout(() => URL.revokeObjectURL(url), 1000);
  };
  const close = () => { setSaved(false); onClose(); };
  return (
    <Modal open onClose={() => { if (saved) close(); }} size="sm" title="Mã khôi phục"
      description="Dùng khi mất thiết bị xác thực. Mỗi mã chỉ dùng được một lần. Các mã cũ (nếu có) đã bị vô hiệu hóa."
      footer={<Button disabled={!saved} onClick={close}>Hoàn tất</Button>}>
      <Alert tone="warning">Mã chỉ hiển thị lần này. Lưu ở nơi an toàn (trình quản lý mật khẩu, bản in cất giữ).</Alert>
      <ol className="mt-4 grid grid-cols-2 gap-2 font-mono text-sm" aria-label="Danh sách mã khôi phục">
        {codes.map(c => <li key={c} className="rounded-md bg-slate-100 px-3 py-2 text-center tracking-wider">{c}</li>)}
      </ol>
      <div className="mt-4 flex flex-wrap gap-2">
        <Button variant="secondary" size="sm" icon={<Copy className="h-4 w-4" />} onClick={copy}>Sao chép</Button>
        <Button variant="secondary" size="sm" icon={<Download className="h-4 w-4" />} onClick={download}>Tải tệp .txt</Button>
      </div>
      <div className="mt-4"><Checkbox label="Tôi đã lưu các mã khôi phục" checked={saved} onChange={setSaved} /></div>
    </Modal>
  );
}
