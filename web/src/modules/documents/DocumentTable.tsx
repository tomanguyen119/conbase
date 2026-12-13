import { useQuery, keepPreviousData } from '@tanstack/react-query';
import { Download, FileText } from 'lucide-react';
import { Badge, IconButton, toast } from '../../design-system';
import { DataTable, type Column } from '../../components/DataTable';
import { documentApi } from '../../services/api';
import type { DocumentListItem, ListParams } from '../../types/api';
import { fmtDateTime, fmtFileSize } from '../../utils/format';
import { confidentiality, documentCategory } from '../../utils/labels';

export function DocumentTable({ params, onSort, onPage, onPageSize, onOpen, showProject = true }: {
  params: ListParams; onSort?: (k: string) => void; onPage?: (p: number) => void; onPageSize?: (s: number) => void; onOpen?: (d: DocumentListItem) => void; showProject?: boolean;
}) {
  const q = useQuery({ queryKey: ['documents', params], queryFn: () => documentApi.list(params), placeholderData: keepPreviousData });
  const dl = (d: DocumentListItem) => documentApi.download(d.id).catch(toast.error);
  const conf = (c: string) => <Badge tone={confidentiality[c]?.tone ?? 'neutral'}>{confidentiality[c]?.label ?? c}</Badge>;
  const columns: Column<DocumentListItem>[] = [
    { key: 'no', header: 'Số hiệu', sortKey: 'documentNo', cell: r => <span className="font-medium text-primary">{r.documentNo}</span> },
    { key: 'title', header: 'Tiêu đề', sortKey: 'title', cell: r => <div className="max-w-sm"><p className="truncate font-medium">{r.title}</p><p className="truncate text-xs text-ink-muted">{r.fileName} · {fmtFileSize(r.fileSize)} · v{r.currentVersionNo}</p></div> },
    { key: 'cat', header: 'Loại', sortKey: 'category', cell: r => documentCategory[r.category] ?? r.category },
    ...(showProject ? [{ key: 'prj', header: 'Dự án', cell: (r: DocumentListItem) => r.projectName ?? '—', hideBelow: 'xl' as const }] : []),
    { key: 'conf', header: 'Bảo mật', cell: r => conf(r.confidentiality) },
    { key: 'upd', header: 'Cập nhật', sortKey: 'updatedAt', cell: r => <div className="text-xs"><p>{fmtDateTime(r.updatedAt)}</p><p className="text-ink-muted">{r.createdByName}</p></div>, hideBelow: 'xl' },
    { key: 'dl', header: '', align: 'right', cell: r => <IconButton label={`Tải xuống ${r.title}`} onClick={e => { e.stopPropagation(); dl(r); }}><Download className="h-4 w-4" /></IconButton> },
  ];
  return (
    <DataTable caption="Danh sách tài liệu" columns={columns} data={q.data} loading={q.isFetching} error={q.error} onRetry={() => q.refetch()} rowKey={r => r.id}
      onRowClick={onOpen} sort={params.sort as string} desc={params.desc as boolean} onSort={onSort} onPage={onPage} onPageSize={onPageSize}
      mobileCard={r => (
        <div className="flex items-start gap-3">
          <div className="rounded-lg bg-primary-soft p-2 text-primary" aria-hidden><FileText className="h-5 w-5" /></div>
          <div className="min-w-0 flex-1">
            <p className="truncate font-medium">{r.title}</p>
            <p className="truncate text-xs text-ink-muted">{r.documentNo} · {documentCategory[r.category] ?? r.category} · v{r.currentVersionNo} · {fmtFileSize(r.fileSize)}</p>
            <div className="mt-1.5">{conf(r.confidentiality)}</div>
          </div>
        </div>
      )} />
  );
}
