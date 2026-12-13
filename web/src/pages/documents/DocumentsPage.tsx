import { useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import { Upload } from 'lucide-react';
import { Button, Card, Select } from '../../design-system';
import { PageHeader } from '../../components/PageHeader';
import { SearchBox } from '../../components/SearchBox';
import { Can } from '../../components/Can';
import { DocumentTable } from '../../modules/documents/DocumentTable';
import { DocumentDetailDialog } from '../../modules/documents/DocumentDrawer';
import { UploadDialog } from '../../modules/documents/UploadDialog';
import { useListState } from '../../hooks/useListState';
import { P } from '../../types/permissions';
import { documentCategory } from '../../utils/labels';

export default function DocumentsPage() {
  const { params, update, toggleSort } = useListState();
  const [sp] = useSearchParams();
  const [upload, setUpload] = useState(sp.get('upload') === '1');
  const [openId, setOpenId] = useState<number | null>(null);
  const { upload: _u, ...query } = params;
  void _u;
  return (
    <>
      <PageHeader title="Tài liệu" subtitle="Kho tài liệu có phiên bản, mã băm SHA-256 và phân quyền theo dự án / mức bảo mật."
        actions={<Can perm={P.doc.upload}><Button icon={<Upload className="h-4 w-4" />} onClick={() => setUpload(true)}>Tải lên</Button></Can>} />
      <Card>
        <div className="flex flex-col gap-3 border-b border-line p-4 sm:flex-row">
          <SearchBox value={(params.search as string) ?? ''} onChange={v => update({ search: v })} placeholder="Tìm theo số hiệu, tiêu đề, tên tệp…" label="Tìm tài liệu" />
          <Select aria-label="Lọc theo loại" value={(params.category as string) ?? ''} onChange={e => update({ category: e.target.value })} className="sm:w-48">
            <option value="">Mọi loại</option>{Object.entries(documentCategory).map(([k, v]) => <option key={k} value={k}>{v}</option>)}
          </Select>
        </div>
        <DocumentTable params={query} onOpen={d => setOpenId(d.id)} onSort={toggleSort} onPage={p => update({ page: p }, false)} onPageSize={s => update({ pageSize: s })} />
      </Card>
      <UploadDialog open={upload} onClose={() => { setUpload(false); if (sp.has('upload')) update({ upload: undefined }); }} defaultCategory="OTHER" />
      <DocumentDetailDialog id={openId} onClose={() => setOpenId(null)} />
    </>
  );
}
