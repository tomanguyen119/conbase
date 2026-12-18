import { useEffect, useRef, useState } from 'react';
import { Button, Modal } from '../../design-system';
import { setExportNoticeHandler, type ExportNotice } from '../../services/http';

/**
 * App-wide notice of the Export Security Pipeline, used by every `http.download`: "approval requested" (the server created the
 * request through the workflow engine) and the confirmation of a warned export (e.g. CSV of a confidential document – no watermark).
 */
export function GlobalExportNotice() {
  const [notice, setNotice] = useState<ExportNotice | null>(null);
  const pending = useRef<((ok: boolean) => void) | null>(null);
  useEffect(() => {
    setExportNoticeHandler(n => new Promise<boolean>(resolve => {
      pending.current?.(false);
      pending.current = resolve;
      setNotice(n);
    }));
    return () => { setExportNoticeHandler(null); pending.current?.(false); pending.current = null; };
  }, []);
  const finish = (ok: boolean) => { setNotice(null); const r = pending.current; pending.current = null; r?.(ok); };

  if (notice?.kind === 'warning') {
    return (
      <Modal open size="sm" title="Lưu ý trước khi xuất" onClose={() => finish(false)} initialFocus="dialog"
        footer={<><Button variant="secondary" onClick={() => finish(false)}>Hủy</Button><Button onClick={() => finish(true)}>Vẫn xuất</Button></>}>
        <p className="text-sm text-ink">{notice.message}</p>
      </Modal>
    );
  }
  return (
    <Modal open={notice?.kind === 'approval'} size="sm" title="Đã gửi yêu cầu phê duyệt xuất tài liệu" onClose={() => finish(true)} initialFocus="dialog"
      footer={<Button onClick={() => finish(true)}>Đã hiểu</Button>}>
      {notice?.kind === 'approval' && (
        <div className="space-y-2 text-sm text-ink">
          <p>{notice.message}</p>
          {notice.requestNo && <p>Số yêu cầu: <span className="font-semibold">{notice.requestNo}</span></p>}
          <p className="text-ink-muted">
            Khi được duyệt, bạn nhận thông báo và có thể xuất lại đúng tài liệu này một lần trong thời hạn cho phép. Theo dõi tiến độ ở mục Phê duyệt.
          </p>
        </div>
      )}
    </Modal>
  );
}
