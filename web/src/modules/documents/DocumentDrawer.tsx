import { useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { Download, Upload } from 'lucide-react';
import { Badge, Button, ErrorState, Modal, PageLoader, toast } from '../../design-system';
import { Can } from '../../components/Can';
import { documentApi } from '../../services/api';
import { P } from '../../types/permissions';
import { fmtDateTime, fmtFileSize } from '../../utils/format';
import { confidentiality, documentCategory } from '../../utils/labels';
import { UploadDialog } from './UploadDialog';

export function DocumentDetailDialog({ id, onClose }: { id: number | null; onClose: () => void }) {
  const q = useQuery({ queryKey: ['document', id], queryFn: () => documentApi.get(id!), enabled: !!id });
  const [upload, setUpload] = useState(false);
  const d = q.data;
  return (
    <>
      <Modal open={!!id && !upload} onClose={onClose} size="lg" title={d?.title ?? 'Tài liệu'} description={d ? `${d.documentNo} · ${documentCategory[d.category] ?? d.category}` : undefined}
        footer={d && <>
          <Can perm={[P.doc.upload, P.doc.manage]}><Button variant="secondary" icon={<Upload className="h-4 w-4" />} onClick={() => setUpload(true)}>Phiên bản mới</Button></Can>
          <Button icon={<Download className="h-4 w-4" />} onClick={() => documentApi.download(d.id).catch(toast.error)}>Tải bản hiện hành</Button>
        </>}>
        {q.isLoading && <PageLoader />}
        {q.error && <ErrorState error={q.error} />}
        {d && (
          <div className="space-y-5">
            <dl className="grid grid-cols-2 gap-3 text-sm sm:grid-cols-3">
              <div><dt className="text-ink-muted">Dự án</dt><dd className="font-medium">{d.projectName ?? '—'}</dd></div>
              <div><dt className="text-ink-muted">Bảo mật</dt><dd><Badge tone={confidentiality[d.confidentiality]?.tone ?? 'neutral'}>{confidentiality[d.confidentiality]?.label ?? d.confidentiality}</Badge></dd></div>
              <div><dt className="text-ink-muted">Phiên bản hiện hành</dt><dd className="font-medium">v{d.currentVersionNo}</dd></div>
              {d.description && <div className="col-span-full"><dt className="text-ink-muted">Mô tả</dt><dd className="whitespace-pre-line">{d.description}</dd></div>}
            </dl>
            <div>
              <h3 className="mb-2 text-sm font-semibold">Lịch sử phiên bản</h3>
              <ul className="divide-y divide-line rounded-lg border border-line">
                {d.versions.map(v => (
                  <li key={v.id} className="flex items-center gap-3 px-3 py-2.5">
                    <Badge tone={v.versionNo === d.currentVersionNo ? 'primary' : 'neutral'}>v{v.versionNo}</Badge>
                    <div className="min-w-0 flex-1">
                      <p className="truncate text-sm font-medium">{v.fileName}</p>
                      <p className="truncate text-xs text-ink-muted">{fmtFileSize(v.fileSize)} · {fmtDateTime(v.createdAt)} · {v.createdByName}{v.changeNote ? ` · ${v.changeNote}` : ''}</p>
                      <p className="truncate font-mono text-[11px] text-slate-400" title="SHA-256">SHA-256 {v.sha256.slice(0, 16)}…</p>
                    </div>
                    <Button variant="ghost" size="sm" aria-label={`Tải phiên bản ${v.versionNo}`} onClick={() => documentApi.download(d.id, v.versionNo).catch(toast.error)}><Download className="h-4 w-4" /></Button>
                  </li>
                ))}
              </ul>
            </div>
          </div>
        )}
      </Modal>
      <UploadDialog open={upload} documentId={id} onClose={() => setUpload(false)} />
    </>
  );
}
