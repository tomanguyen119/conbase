import { useState, type ReactNode } from 'react';
import { useSearchParams } from 'react-router-dom';
import { useQuery } from '@tanstack/react-query';
import { Bar, BarChart, CartesianGrid, ResponsiveContainer, Tooltip, XAxis, YAxis } from 'recharts';
import { Ban, CheckCircle2, Clock, Download, FileDown, Stamp } from 'lucide-react';
import { Badge, Button, Card, CardBody, CardHeader, EmptyState, Field, Input, Modal, Select, Skeleton, Tabs, toast } from '../../design-system';
import { PageHeader } from '../../components/PageHeader';
import { StatCard } from '../../components/StatCard';
import { DataTable, type Column } from '../../components/DataTable';
import { HttpError } from '../../services/http';
import { exportSecurityApi } from '../../services/exportSecurityApi';
import { useCan } from '../../hooks/usePermission';
import { P } from '../../types/permissions';
import { fmtDate, fmtDateTime, fmtFileSize, fmtNumber } from '../../utils/format';
import { SERIES } from '../../modules/analytics/spec';
import type { Classification, ExportApprovalRow, ExportAuditFilter, ExportAuditRow, ExportResultCode } from '../../types/exportSecurity';
import { APPROVAL_STATUS, CLASSIFICATION, docTypeLabel, lbl, MODULE, PURPOSE, REASON, RESULT } from './exportLabels';

const TABS = ['log', 'approvals'] as const;
type TabKey = (typeof TABS)[number];
const errText = (e: unknown) => (e instanceof HttpError ? e.message : 'Không xuất được tệp.');

/**
 * Bảo mật → Lịch sử xuất tài liệu: every export attempt recorded by the Export Security Pipeline (successful, denied, failed and waiting for
 * approval) – never the document content. Read with sec.export.audit (server-enforced); the log itself is exported through the pipeline.
 */
export default function ExportAuditPage() {
  const [sp, setSp] = useSearchParams();
  const tab = (TABS as readonly string[]).includes(sp.get('tab') ?? '') ? (sp.get('tab') as TabKey) : 'log';
  return (
    <>
      <PageHeader title="Lịch sử xuất tài liệu"
        subtitle="Ai đã xuất, tải hoặc in tài liệu nào, khi nào, từ đâu, theo chính sách và watermark phiên bản nào. Không lưu nội dung tài liệu." />
      <Tabs idPrefix="exlog" value={tab} onChange={k => setSp({ tab: k }, { replace: true })}
        items={[{ key: 'log', label: 'Nhật ký xuất' }, { key: 'approvals', label: 'Yêu cầu phê duyệt' }]} />
      <div role="tabpanel" id={`exlog-panel-${tab}`} aria-labelledby={`exlog-${tab}`} className="pt-4">
        {tab === 'log' ? <Log /> : <Approvals />}
      </div>
    </>
  );
}

const today = () => new Date(Date.now() + 7 * 3600_000).toISOString().slice(0, 10);
const daysAgo = (n: number) => new Date(Date.now() + 7 * 3600_000 - n * 86400_000).toISOString().slice(0, 10);

function Log() {
  const [f, setF] = useState<Required<ExportAuditFilter>>({ from: daysAgo(30), to: today(), module: '', documentType: '', format: '', classification: '', result: '', purpose: '', search: '' });
  const [page, setPage] = useState(1);
  const [detail, setDetail] = useState<ExportAuditRow | null>(null);
  const [busy, setBusy] = useState<'xlsx' | 'csv' | null>(null);
  const catalog = useQuery({ queryKey: ['export-sec', 'catalog'], queryFn: exportSecurityApi.catalog, staleTime: 300_000 });
  const filter: ExportAuditFilter = Object.fromEntries(Object.entries(f).filter(([, v]) => v)) as ExportAuditFilter;
  const q = useQuery({ queryKey: ['export-sec', 'audit', filter, page], queryFn: () => exportSecurityApi.audit({ ...filter, page, pageSize: 25 }) });
  const stats = useQuery({ queryKey: ['export-sec', 'stats', filter], queryFn: () => exportSecurityApi.stats(filter) });
  const set = (k: keyof ExportAuditFilter, v: string) => { setF(x => ({ ...x, [k]: v, ...(k === 'module' ? { documentType: '' } : {}) })); setPage(1); };
  const docTypes = catalog.data?.modules.find(m => m.module === f.module)?.documentTypes ?? [];

  const exportLog = async (format: 'xlsx' | 'csv') => {
    setBusy(format);
    try { await exportSecurityApi.exportAudit(filter, format); } catch (e) { toast.error(errText(e)); } finally { setBusy(null); }
  };

  const s = stats.data;
  const chart = [...(s?.byDay ?? [])].reverse().map(d => ({ name: fmtDate(d.key).slice(0, 5), 'Lượt xuất': d.count }));
  const cols: Column<ExportAuditRow>[] = [
    { key: 'at', header: 'Thời điểm', cell: r => <span className="whitespace-nowrap">{fmtDateTime(r.createdAt)}</span> },
    { key: 'user', header: 'Người xuất', cell: r => <Actor r={r} /> },
    { key: 'doc', header: 'Tài liệu', cell: r => (
      <div className="min-w-0">
        <div className="max-w-[22rem] truncate font-medium" title={r.fileName}>{r.fileName}</div>
        <div className="text-xs text-ink-muted">{lbl(MODULE, r.module)} · {r.documentType}{r.documentCode ? ` · ${r.documentCode}` : ''}</div>
      </div>) },
    { key: 'fmt', header: 'Định dạng', cell: r => <span className="font-mono text-xs">{r.exportFormat}</span>, hideBelow: 'md' },
    { key: 'cls', header: 'Phân loại', cell: r => <ClassBadge c={r.classification} />, hideBelow: 'lg' },
    { key: 'wm', header: 'Watermark', cell: r => (r.watermarked ? <Badge tone="primary">Có{r.watermarkPolicyVersion ? ` · v${r.watermarkPolicyVersion}` : ''}</Badge> : <span className="text-ink-muted">Không</span>), hideBelow: 'xl' },
    { key: 'res', header: 'Kết quả', cell: r => <ResultCell r={r} /> },
    { key: 'ip', header: 'IP', cell: r => <span className="font-mono text-xs">{r.ipAddress ?? '—'}</span>, hideBelow: 'xl' },
  ];

  return (
    <div className="space-y-4">
      <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4 xl:grid-cols-8">
        <Field label="Từ ngày"><Input type="date" value={f.from} max={f.to || undefined} onChange={e => set('from', e.target.value)} /></Field>
        <Field label="Đến ngày"><Input type="date" value={f.to} min={f.from || undefined} onChange={e => set('to', e.target.value)} /></Field>
        <Field label="Phân hệ"><Select value={f.module} onChange={e => set('module', e.target.value)}>
          <option value="">Tất cả</option>{catalog.data?.modules.map(m => <option key={m.module} value={m.module}>{lbl(MODULE, m.module)}</option>)}
        </Select></Field>
        <Field label="Loại tài liệu"><Select value={f.documentType} disabled={!docTypes.length} onChange={e => set('documentType', e.target.value)}>
          <option value="">Tất cả</option>{docTypes.map(d => <option key={d} value={d}>{docTypeLabel(catalog.data?.points, f.module, d)}</option>)}
        </Select></Field>
        <Field label="Định dạng"><Select value={f.format} onChange={e => set('format', e.target.value)}>
          <option value="">Tất cả</option>{catalog.data?.formats.map(x => <option key={x} value={x}>{x}</option>)}
        </Select></Field>
        <Field label="Phân loại"><Select value={f.classification} onChange={e => set('classification', e.target.value)}>
          <option value="">Tất cả</option>{Object.entries(CLASSIFICATION).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}
        </Select></Field>
        <Field label="Kết quả"><Select value={f.result} onChange={e => set('result', e.target.value)}>
          <option value="">Tất cả</option>{Object.entries(RESULT).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}
        </Select></Field>
        <Field label="Tìm kiếm"><Input type="search" value={f.search} onChange={e => set('search', e.target.value)} placeholder="Tệp, mã, người, IP…" /></Field>
      </div>

      {!s ? (stats.isError ? null : <Skeleton className="h-24" />) : (
        <div className="grid grid-cols-2 gap-3 lg:grid-cols-5">
          <StatCard label="Lượt xuất" value={fmtNumber(s.total)} hint={fmtFileSize(s.totalBytes)} icon={<FileDown className="h-5 w-5" />} />
          <StatCard label="Thành công" value={fmtNumber(s.success)} icon={<CheckCircle2 className="h-5 w-5" />} tone="success" />
          <StatCard label="Bị từ chối / lỗi" value={`${fmtNumber(s.denied)} / ${fmtNumber(s.failed)}`} icon={<Ban className="h-5 w-5" />} tone={s.denied ? 'danger' : 'success'} />
          <StatCard label="Chờ phê duyệt" value={fmtNumber(s.pendingApproval)} icon={<Clock className="h-5 w-5" />} tone="info" />
          <StatCard label="Có watermark" value={fmtNumber(s.watermarked)} icon={<Stamp className="h-5 w-5" />} tone="warning" />
        </div>
      )}

      {s && s.total > 0 && (
        <div className="grid gap-4 xl:grid-cols-3">
          <Card className="xl:col-span-2">
            <CardHeader title="Lượt xuất theo ngày" subtitle="Mọi kết quả, theo bộ lọc hiện tại (giờ Việt Nam)" />
            <CardBody>
              <figure aria-label="Biểu đồ lượt xuất theo ngày" className="h-56">
                <ResponsiveContainer width="100%" height="100%">
                  <BarChart data={chart} margin={{ left: -16, right: 8 }}>
                    <CartesianGrid strokeDasharray="3 3" vertical={false} />
                    <XAxis dataKey="name" tick={{ fontSize: 11 }} /><YAxis allowDecimals={false} tick={{ fontSize: 11 }} />
                    <Tooltip /><Bar dataKey="Lượt xuất" fill={SERIES[0]} radius={[3, 3, 0, 0]} />
                  </BarChart>
                </ResponsiveContainer>
              </figure>
            </CardBody>
          </Card>
          <Card>
            <CardHeader title="Phân bố" />
            <CardBody className="space-y-3 text-sm">
              <Buckets title="Theo phân hệ" items={s.byModule.map(b => [lbl(MODULE, b.key), b.count])} />
              <Buckets title="Theo phân loại" items={s.byClassification.map(b => [CLASSIFICATION[b.key as Classification]?.label ?? b.key, b.count])} />
              <Buckets title="Người xuất nhiều nhất" items={s.topUsers.map(b => [b.key, b.count])} />
            </CardBody>
          </Card>
        </div>
      )}

      <Card>
        <div className="flex flex-wrap items-center justify-between gap-2 border-b border-line px-4 py-3">
          <p className="text-sm text-ink-muted">{q.data ? `${fmtNumber(q.data.total)} lượt` : ' '}</p>
          <div className="flex flex-wrap gap-2">
            <Button size="sm" variant="secondary" icon={<Download className="h-4 w-4" />} loading={busy === 'xlsx'} disabled={!!busy} onClick={() => exportLog('xlsx')}>Xuất Excel</Button>
            <Button size="sm" variant="secondary" icon={<Download className="h-4 w-4" />} loading={busy === 'csv'} disabled={!!busy} onClick={() => exportLog('csv')}>Xuất CSV</Button>
          </div>
        </div>
        <DataTable caption="Lịch sử xuất tài liệu" columns={cols} data={q.data} loading={q.isLoading} error={q.error} onRetry={() => q.refetch()} rowKey={r => r.id}
          onPage={setPage} onRowClick={setDetail}
          empty={<EmptyState title="Chưa có lượt xuất" description="Không có lượt xuất nào khớp bộ lọc." />}
          mobileCard={r => (
            <button type="button" className="block w-full space-y-1 text-left" onClick={() => setDetail(r)}>
              <div className="flex items-start justify-between gap-2"><span className="min-w-0 break-all font-medium">{r.fileName}</span><ResultCell r={r} /></div>
              <div className="text-xs text-ink-muted">{fmtDateTime(r.createdAt)} · {r.fullName ?? r.userName ?? (r.actorType === 'SYSTEM' ? 'Hệ thống' : '—')}</div>
              <div className="flex flex-wrap items-center gap-1.5 text-xs"><ClassBadge c={r.classification} /><span className="font-mono">{r.exportFormat}</span>{r.watermarked && <Badge tone="primary">Watermark</Badge>}</div>
            </button>)} />
      </Card>
      <AuditDetail row={detail} onClose={() => setDetail(null)} />
    </div>
  );
}

function Buckets({ title, items }: { title: string; items: [string, number][] }) {
  if (!items.length) return null;
  return (
    <div>
      <div className="mb-1 text-xs font-semibold uppercase tracking-wide text-ink-muted">{title}</div>
      <ul className="space-y-0.5">{items.slice(0, 5).map(([k, n]) => <li key={k} className="flex justify-between gap-2"><span className="truncate">{k}</span><span className="tabular-nums">{fmtNumber(n)}</span></li>)}</ul>
    </div>
  );
}

const ClassBadge = ({ c }: { c: Classification }) => <Badge tone={CLASSIFICATION[c]?.tone ?? 'neutral'}>{CLASSIFICATION[c]?.label ?? c}</Badge>;
function ResultCell({ r }: { r: ExportAuditRow }) {
  const v = RESULT[r.result as ExportResultCode];
  return (
    <div className="flex flex-col items-start gap-0.5">
      <Badge tone={v?.tone ?? 'neutral'}>{v?.label ?? r.result}</Badge>
      {r.reasonCode && r.result !== 'SUCCESS' && <span className="text-xs text-ink-muted">{lbl(REASON, r.reasonCode)}</span>}
    </div>
  );
}
function Actor({ r }: { r: ExportAuditRow }) {
  if (r.actorType === 'SYSTEM') return <div><div className="font-medium">Hệ thống</div><div className="max-w-[14rem] truncate text-xs text-ink-muted" title={r.actorDetail ?? ''}>{r.actorDetail ?? '—'}</div></div>;
  return <div><div className="font-medium">{r.fullName ?? '—'}</div><div className="text-xs text-ink-muted">{r.userName ?? ''}</div></div>;
}

function AuditDetail({ row: r, onClose }: { row: ExportAuditRow | null; onClose: () => void }) {
  const items: [string, ReactNode][] = r ? [
    ['Thời điểm', fmtDateTime(r.createdAt)], ['Người xuất', r.actorType === 'SYSTEM' ? `Hệ thống – ${r.actorDetail ?? ''}` : `${r.fullName ?? '—'} (${r.userName ?? '—'})`],
    ['Ghi chú người thực hiện', r.actorType === 'USER' ? r.actorDetail ?? '—' : '—'],
    ['Phân hệ', lbl(MODULE, r.module)], ['Loại tài liệu', r.documentType], ['Tên tệp', <span key="f" className="break-all">{r.fileName}</span>],
    ['Mã tài liệu', r.documentCode ?? '—'], ['Đối tượng', r.entityName ? `${r.entityName} #${r.entityId ?? ''}` : '—'],
    ['Định dạng', r.exportFormat], ['Mục đích', lbl(PURPOSE, r.purpose)], ['Phân loại', <ClassBadge key="c" c={r.classification} />],
    ['Kết quả', <ResultCell key="r" r={r} />], ['Mã lý do', r.reasonCode ?? '—'],
    ['Chính sách xuất', r.exportPolicyId ? `#${r.exportPolicyId} · phiên bản ${r.exportPolicyVersion ?? '—'}` : 'Mặc định (cho phép)'],
    ['Watermark', r.watermarked ? `Có · chính sách #${r.watermarkPolicyId ?? '—'} phiên bản ${r.watermarkPolicyVersion ?? '—'}` : 'Không'],
    ['Số dòng', fmtNumber(r.rowCountValue)], ['Dung lượng', r.fileSize == null ? '—' : fmtFileSize(r.fileSize)],
    ['SHA-256', r.fileSha256 ? <span key="h" className="break-all font-mono text-xs">{r.fileSha256}</span> : '—'],
    ['Yêu cầu phê duyệt', r.approvalRequestId ? `#${r.approvalRequestId}` : '—'],
    ['Địa chỉ IP', r.ipAddress ?? '—'], ['Thiết bị', r.deviceName ?? '—'], ['Trình duyệt', <span key="ua" className="break-all text-xs">{r.userAgent ?? '—'}</span>],
    ['Ghi chú', r.notes ?? '—'],
  ] : [];
  return (
    <Modal open={!!r} onClose={onClose} size="lg" title="Chi tiết lượt xuất" description={r ? `#${r.id}` : undefined} initialFocus="dialog">
      <dl className="grid gap-x-6 gap-y-2 text-sm sm:grid-cols-2">
        {items.map(([k, v]) => <div key={k} className="min-w-0"><dt className="text-xs text-ink-muted">{k}</dt><dd className="min-w-0">{v}</dd></div>)}
      </dl>
    </Modal>
  );
}

function Approvals() {
  const canAll = useCan(P.sec.exportAudit);
  const [box, setBox] = useState<'mine' | 'all'>(canAll ? 'all' : 'mine');
  const [page, setPage] = useState(1);
  const q = useQuery({ queryKey: ['export-sec', 'approvals', box, page], queryFn: () => exportSecurityApi.approvals(box, { page, pageSize: 25 }) });
  const cols: Column<ExportApprovalRow>[] = [
    { key: 'no', header: 'Số yêu cầu', cell: r => <span className="font-medium">{r.requestNo}</span> },
    { key: 'at', header: 'Ngày gửi', cell: r => fmtDateTime(r.createdAt) },
    { key: 'by', header: 'Người yêu cầu', cell: r => r.requestedByName ?? '—', hideBelow: 'md' },
    { key: 'doc', header: 'Tài liệu', cell: r => <div><div className="max-w-[20rem] truncate" title={r.fileName}>{r.fileName}</div><div className="text-xs text-ink-muted">{lbl(MODULE, r.module)} · {r.documentType} · {r.exportFormat}</div></div> },
    { key: 'cls', header: 'Phân loại', cell: r => <ClassBadge c={r.classification} />, hideBelow: 'lg' },
    { key: 'st', header: 'Trạng thái', cell: r => <ApprovalState r={r} /> },
  ];
  return (
    <div className="space-y-3">
      {canAll && (
        <Field label="Phạm vi" className="w-56"><Select value={box} onChange={e => { setBox(e.target.value as 'mine' | 'all'); setPage(1); }}>
          <option value="all">Tất cả yêu cầu</option><option value="mine">Yêu cầu của tôi</option>
        </Select></Field>
      )}
      <p className="text-xs text-ink-muted">Yêu cầu được duyệt trong mục Phê duyệt (quy trình “Phê duyệt xuất tài liệu”). Khi được duyệt, người yêu cầu xuất lại đúng tài liệu đó một lần trước hạn.</p>
      <Card>
        <DataTable caption="Yêu cầu phê duyệt xuất tài liệu" columns={cols} data={q.data} loading={q.isLoading} error={q.error} onRetry={() => q.refetch()} rowKey={r => r.id}
          onPage={setPage} empty={<EmptyState title="Chưa có yêu cầu" description="Chưa có yêu cầu phê duyệt xuất tài liệu nào." />}
          mobileCard={r => (
            <div className="space-y-1">
              <div className="flex items-center justify-between gap-2"><span className="font-medium">{r.requestNo}</span><ApprovalState r={r} /></div>
              <div className="break-all text-sm">{r.fileName}</div>
              <div className="text-xs text-ink-muted">{fmtDateTime(r.createdAt)} · {r.requestedByName ?? '—'}</div>
            </div>)} />
      </Card>
    </div>
  );
}

function ApprovalState({ r }: { r: ExportApprovalRow }) {
  const v = APPROVAL_STATUS[r.status];
  const expired = r.status === 'APPROVED' && !r.usedAt && r.expiresAt && new Date(r.expiresAt) < new Date();
  return (
    <div className="flex flex-col items-start gap-0.5">
      <Badge tone={expired ? 'neutral' : v?.tone ?? 'neutral'}>{expired ? 'Hết hạn' : v?.label ?? r.status}</Badge>
      {r.status === 'APPROVED' && <span className="text-xs text-ink-muted">{r.usedAt ? `Đã dùng ${fmtDateTime(r.usedAt)}` : r.expiresAt ? `Hạn ${fmtDateTime(r.expiresAt)}` : ''}</span>}
    </div>
  );
}
