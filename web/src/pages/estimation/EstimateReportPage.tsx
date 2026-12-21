import { useState } from 'react';
import { Link, useParams } from 'react-router-dom';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { FileDown, FileSpreadsheet, ShieldAlert, ShieldCheck } from 'lucide-react';
import { Alert, Badge, Button, Card, CardHeader, Checkbox, EmptyState, ErrorState, Field, PageLoader, Select, Tabs, cx, toast } from '../../design-system';
import { PageHeader } from '../../components/PageHeader';
import { estimateApi } from '../../services/commercialApi';
import { useCrumb } from '../../stores/breadcrumbStore';
import type { EstimateReport, EstimateReportCode, ResourceSummaryGroup, ResourceType } from '../../types/estimation';
import { fmtDateTime, fmtMoney, fmtNumber } from '../../utils/format';
import { estimateStatus, estimateType } from '../../utils/labels';

export const RESOURCE_TYPES: { key: ResourceType; label: string }[] = [
  { key: 'MATERIAL', label: 'Vật liệu' }, { key: 'LABOR', label: 'Nhân công' }, { key: 'EQUIPMENT', label: 'Máy thi công' },
  { key: 'FUEL', label: 'Nhiên liệu' }, { key: 'SUPPLY', label: 'Vật tư phụ' }, { key: 'OTHER', label: 'Khác' },
];
const ELEMENT: Record<string, string> = { MATERIAL: 'Vật liệu', LABOR: 'Nhân công', EQUIPMENT: 'Máy thi công', SUBCONTRACT: 'Thầu phụ', OTHER: 'Khác' };
export const REPORTS: { key: EstimateReportCode; label: string }[] = [
  { key: 'FULL', label: 'Hồ sơ đầy đủ' }, { key: 'SUMMARY', label: 'Bảng tổng hợp kinh phí' }, { key: 'DETAIL', label: 'Bảng dự toán chi tiết' },
  { key: 'RESOURCES', label: 'Bảng tổng hợp tài nguyên' },
];

const th = 'px-2 py-2';
const td = 'px-2 py-1';
const num = 'px-2 py-1 text-right tabular-nums';
const errText = (e: unknown) => (e instanceof Error ? e.message : String(e));

/**
 * Reports of one estimate (docs/19 §5.10, V078): every number is read from the snapshot saved with the estimate – nothing is recalculated. Excel and PDF
 * are made on the server and carry the estimate number, version, status and the snapshot hash.
 */
export default function EstimateReportPage() {
  const id = Number(useParams().id);
  const [tab, setTab] = useState('summary');
  const q = useQuery({ queryKey: ['estimate-report', id], queryFn: () => estimateApi.report(id), enabled: id > 0 });
  const r = q.data;
  useCrumb(`/estimates/${id}`, r ? r.head.estimateNo : undefined);
  if (q.isLoading) return <PageLoader />;
  if (q.error || !r) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const h = r.head;
  const st = estimateStatus[h.status];
  return (
    <>
      <PageHeader title={`Dự toán ${h.estimateNo}`}
        meta={<><Badge tone={st?.tone ?? 'neutral'}>{st?.label ?? h.status}</Badge><Badge tone="neutral">{estimateType[h.estimateType] ?? h.estimateType}</Badge>
          <Badge tone="neutral">Phiên bản {h.versionNo}</Badge>{h.isStale && <Badge tone="warning">BOQ đã thay đổi</Badge>}
          {r.hasSnapshot && (r.snapshotVerified ? <Badge tone="success">Số liệu khớp mã kiểm tra</Badge> : <Badge tone="danger">Số liệu không khớp mã kiểm tra</Badge>)}</>}
        subtitle={<>BOQ <Link className="text-primary hover:underline" to={`/boqs/${h.boqId}`}>{h.boqNo}</Link> – {h.boqName}
          {h.projectCode && <> · Dự án {h.projectCode}</>}{h.packageCode && <> · Gói thầu {h.packageCode}</>}
          {' · '}Mẫu: {h.templateName ?? 'Mặc định (tương thích)'}{h.templateVersion != null && ` v${h.templateVersion}`} · Lập {fmtDateTime(h.createdAt)}{h.createdByName && ` bởi ${h.createdByName}`}</>}
        actions={r.hasSnapshot && r.snapshotVerified && <ExportButtons id={id} />} />
      {!r.hasSnapshot && <Alert tone="info" className="mb-3">Dự toán lập trước khi hệ thống lưu ảnh chụp số liệu: chỉ có bảng tổng hợp kinh phí, không có chi tiết và tài nguyên, không xuất được file có mã kiểm tra. Lập lại dự toán trên BOQ hiện tại để có đủ báo cáo.</Alert>}
      {r.hasSnapshot && !r.snapshotVerified && <Alert tone="danger" className="mb-3"><ShieldAlert className="mr-1 inline h-4 w-4 align-text-bottom" aria-hidden />Số liệu đã lưu của dự toán không còn khớp mã kiểm tra – có thể đã bị sửa ngoài ứng dụng. Không xuất file; báo quản trị hệ thống kiểm tra.</Alert>}
      {h.isStale && <Alert tone="warning" className="mb-3">BOQ đã thay đổi sau khi lập dự toán này. Báo cáo vẫn là số liệu lúc lập; dự toán không duyệt được – lập lại nếu cần số mới.</Alert>}
      {r.hasSnapshot && r.snapshotVerified && h.snapshotHash && <p className="mb-3 flex items-center gap-1.5 break-all text-xs text-ink-muted"><ShieldCheck className="h-4 w-4 shrink-0 text-emerald-700" aria-hidden />Mã kiểm tra số liệu (SHA-256): <span className="font-mono">{h.snapshotHash}</span></p>}
      <div className="mb-4">
        <Tabs idPrefix="er" value={tab} onChange={setTab} label="Báo cáo dự toán"
          items={[{ key: 'summary', label: 'Tổng hợp kinh phí' }, ...(r.hasSnapshot ? [{ key: 'detail', label: 'Dự toán chi tiết' }, { key: 'resources', label: 'Tổng hợp tài nguyên' }] : []),
            { key: 'exports', label: 'Lịch sử xuất file' }]} />
      </div>
      <div role="tabpanel" id={`er-panel-${tab}`} aria-labelledby={`er-${tab}`}>
        {tab === 'summary' && <SummaryTab r={r} />}
        {tab === 'detail' && r.hasSnapshot && <DetailTab r={r} />}
        {tab === 'resources' && r.hasSnapshot && <ResourcesTab id={id} currency={h.currencyCode} />}
        {tab === 'exports' && <ExportsTab id={id} />}
      </div>
    </>
  );
}

function ExportButtons({ id }: { id: number }) {
  const qc = useQueryClient();
  const [report, setReport] = useState<EstimateReportCode>('FULL');
  const [busy, setBusy] = useState<'' | 'xlsx' | 'pdf'>('');
  const run = async (format: 'xlsx' | 'pdf') => {
    setBusy(format);
    try {
      await estimateApi.exportFile(id, format, report);
      qc.invalidateQueries({ queryKey: ['estimate-exports', id] });
      toast.success('Đã xuất file – mã kiểm tra được ghi vào lịch sử xuất.');
    } catch (e) { toast.error(errText(e)); } finally { setBusy(''); }
  };
  return (
    <div className="flex flex-wrap items-end gap-2">
      <Field label="Báo cáo" className="min-w-[13rem]"><Select value={report} onChange={e => setReport(e.target.value as EstimateReportCode)}>
        {REPORTS.map(x => <option key={x.key} value={x.key}>{x.label}</option>)}</Select></Field>
      <Button variant="secondary" icon={<FileSpreadsheet className="h-4 w-4" />} loading={busy === 'xlsx'} disabled={!!busy} onClick={() => run('xlsx')}>Xuất Excel</Button>
      <Button variant="secondary" icon={<FileDown className="h-4 w-4" />} loading={busy === 'pdf'} disabled={!!busy} onClick={() => run('pdf')}>Xuất PDF</Button>
    </div>
  );
}

function SummaryTab({ r }: { r: EstimateReport }) {
  return (
    <div className="space-y-4">
      <Card>
        <CardHeader title="Bảng tổng hợp kinh phí" subtitle="Các khoản như đã tính lúc lập dự toán." />
        <div className="overflow-x-auto">
          <table className="w-full min-w-[640px] text-left text-sm">
            <caption className="sr-only">Bảng tổng hợp kinh phí</caption>
            <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr><th className={th}>Khoản mục</th><th className={th}>Cách tính</th><th className={cx(th, 'text-right')}>Tỷ lệ</th><th className={cx(th, 'text-right')}>Giá trị</th></tr></thead>
            <tbody className="divide-y divide-line">{r.costLines.filter(l => l.isVisible).map(l => (
              <tr key={l.lineCode}><td className={td}><span className="font-mono text-xs">{l.lineCode}</span> {l.lineName}</td><td className={cx(td, 'font-mono text-xs')}>{l.formula}</td>
                <td className={num}>{l.ratePct == null ? '' : `${fmtNumber(l.ratePct)}%`}</td><td className={num}>{fmtNumber(l.amount)}</td></tr>))}</tbody>
            <tfoot><tr className="border-t-2 border-line font-semibold"><td colSpan={3} className="px-2 py-2 text-right">Tổng dự toán</td><td className="px-2 py-2 text-right tabular-nums">{fmtMoney(r.costTotal, r.head.currencyCode)}</td></tr></tfoot>
          </table>
        </div>
      </Card>
      {r.hasSnapshot && <Card>
        <CardHeader title="Chi phí trực tiếp theo thành phần" />
        <div className="overflow-x-auto">
          <table className="w-full text-left text-sm">
            <caption className="sr-only">Chi phí trực tiếp theo thành phần</caption>
            <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr><th className={th}>Thành phần</th><th className={cx(th, 'text-right')}>Giá trị</th></tr></thead>
            <tbody className="divide-y divide-line">{r.elements.map(e => <tr key={e.costElement}><td className={td}>{ELEMENT[e.costElement] ?? e.costElement}</td><td className={num}>{fmtNumber(e.amount)}</td></tr>)}</tbody>
            <tfoot><tr className="border-t-2 border-line font-semibold"><td className="px-2 py-2 text-right">Tổng chi phí trực tiếp</td><td className="px-2 py-2 text-right tabular-nums">{fmtNumber(r.directTotal)}</td></tr></tfoot>
          </table>
        </div>
      </Card>}
    </div>
  );
}

function DetailTab({ r }: { r: EstimateReport }) {
  return (
    <Card>
      <CardHeader title="Bảng dự toán chi tiết" subtitle="Đơn giá tách vật liệu / nhân công / máy cho dòng có phân tích đơn giá; dòng nhập giá trực tiếp ghi ở cột Khác." />
      <div className="overflow-x-auto">
        <table className="w-full min-w-[1080px] text-left text-sm">
          <caption className="sr-only">Bảng dự toán chi tiết theo hạng mục</caption>
          <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr>
            <th className={th}>STT</th><th className={th}>Nội dung công việc</th><th className={th}>ĐVT</th><th className={cx(th, 'text-right')}>Khối lượng</th>
            <th className={cx(th, 'text-right')}>Vật liệu</th><th className={cx(th, 'text-right')}>Nhân công</th><th className={cx(th, 'text-right')}>Máy</th>
            <th className={cx(th, 'text-right')}>Khác</th><th className={cx(th, 'text-right')}>Đơn giá</th><th className={cx(th, 'text-right')}>Thành tiền</th></tr></thead>
          {r.sections.map((s, i) => (
            <tbody key={s.sectionItemId ?? `none-${i}`} className="divide-y divide-line">
              {s.sectionItemId != null && <tr className="bg-slate-50 font-semibold"><td className={td}>{s.sectionNo}</td><td colSpan={8} className={td}>{s.sectionName}</td><td className={num}>{fmtNumber(s.amount)}</td></tr>}
              {s.rows.map(x => (
                <tr key={x.boqItemId}><td className={cx(td, 'whitespace-nowrap')}>{x.itemNo}</td><td className={td}>{x.description}{x.priceSource === 'ANALYSIS' && <Badge tone="info" className="ml-1.5">Phân tích</Badge>}</td>
                  <td className={td}>{x.uomText}</td><td className={num}>{fmtNumber(x.quantity)}</td><td className={num}>{x.material ? fmtNumber(x.material) : ''}</td>
                  <td className={num}>{x.labor ? fmtNumber(x.labor) : ''}</td><td className={num}>{x.equipment ? fmtNumber(x.equipment) : ''}</td>
                  <td className={num}>{x.other ? fmtNumber(x.other) : ''}</td><td className={num}>{fmtNumber(x.unitPrice)}</td><td className={num}>{fmtNumber(x.amount)}</td></tr>))}
            </tbody>))}
          <tfoot><tr className="border-t-2 border-line font-semibold"><td colSpan={9} className="px-2 py-2 text-right">Tổng chi phí trực tiếp</td><td className="px-2 py-2 text-right tabular-nums">{fmtNumber(r.directTotal)}</td></tr></tfoot>
        </table>
      </div>
    </Card>
  );
}

function ResourcesTab({ id, currency }: { id: number; currency: string }) {
  const [type, setType] = useState<ResourceType>('MATERIAL');
  const [groupBy, setGroupBy] = useState<'all' | 'section'>('all');
  const [convert, setConvert] = useState(true);
  const q = useQuery({
    queryKey: ['estimate-resources', id, type, groupBy, convert],
    queryFn: () => estimateApi.resources(id, { type, groupBy, uom: convert ? 'base' : undefined }),
  });
  const s = q.data;
  const counts = new Map(s?.types.map(t => [t.resourceType, t.resources]) ?? []);
  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-end gap-3">
        <Tabs idPrefix="ert" variant="pill" value={type} onChange={k => setType(k as ResourceType)} label="Loại tài nguyên" panelId={() => 'ert-panel'}
          items={RESOURCE_TYPES.map(t => ({ key: t.key, label: t.label, count: counts.get(t.key) }))} />
        <Field label="Gom theo" className="min-w-[12rem]"><Select value={groupBy} onChange={e => setGroupBy(e.target.value as 'all' | 'section')}>
          <option value="all">Toàn công trình</option><option value="section">Theo hạng mục</option></Select></Field>
        <Checkbox label="Quy đổi về đơn vị cơ sở của vật tư" checked={convert} onChange={setConvert} />
      </div>
      <div id="ert-panel" role="tabpanel" aria-labelledby={`ert-${type}`}>
        {q.isLoading ? <PageLoader /> : q.error || !s ? <ErrorState error={q.error} onRetry={() => q.refetch()} />
          : s.groups.every(g => g.rows.length === 0) ? <EmptyState title="Không có tài nguyên loại này" description="Chỉ các dòng có phân tích đơn giá mới có tài nguyên." />
          : s.groups.map((g, i) => <ResourceGroup key={g.sectionItemId ?? `all-${i}`} g={g} convert={convert} currency={currency} />)}
      </div>
      {s && <Card>
        <CardHeader title="Đối chiếu với phân tích đơn giá" subtitle="Tài nguyên tính theo giá tài nguyên; phân tích đơn giá đã nhân hệ số điều chỉnh và làm tròn theo từng đơn giá – chênh lệch là phần hệ số và làm tròn." />
        <div className="overflow-x-auto">
          <table className="w-full min-w-[560px] text-left text-sm">
            <caption className="sr-only">Đối chiếu tài nguyên với phân tích đơn giá</caption>
            <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr><th className={th}>Thành phần</th><th className={cx(th, 'text-right')}>Theo tài nguyên</th>
              <th className={cx(th, 'text-right')}>Theo phân tích đơn giá</th><th className={cx(th, 'text-right')}>Chênh lệch</th></tr></thead>
            <tbody className="divide-y divide-line">{s.reconciliation.map(x => (
              <tr key={x.componentType}><td className={td}>{ELEMENT[x.componentType]}</td><td className={num}>{fmtNumber(x.resourceAmount)}</td>
                <td className={num}>{fmtNumber(x.analysisAmount)}</td><td className={num}>{fmtNumber(x.difference)}</td></tr>))}</tbody>
          </table>
        </div>
        {s.manualLinesAmount > 0 && <p className="px-4 pb-4 text-sm text-ink-muted">Ngoài ra {fmtMoney(s.manualLinesAmount, currency)} là các dòng nhập đơn giá trực tiếp (không có tài nguyên).</p>}
      </Card>}
    </div>
  );
}

function ResourceGroup({ g, convert, currency }: { g: ResourceSummaryGroup; convert: boolean; currency: string }) {
  if (g.rows.length === 0) return null;
  const derived = g.rows.some(r => r.derived);
  const wastage = g.rows.some(r => (r.wastageQuantity ?? 0) !== 0);
  return (
    <Card className="mb-4">
      {g.sectionItemId != null && <CardHeader title={`${g.sectionNo ?? ''} ${g.sectionName ?? ''}`.trim()} />}
      <div className="overflow-x-auto">
        <table className="w-full min-w-[860px] text-left text-sm">
          <caption className="sr-only">{g.sectionName ? `Tài nguyên của hạng mục ${g.sectionName}` : 'Tài nguyên toàn công trình'}</caption>
          <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr><th className={th}>Mã</th><th className={th}>Tên tài nguyên</th><th className={th}>ĐVT</th>
            <th className={cx(th, 'text-right')}>Khối lượng</th>{wastage && <th className={cx(th, 'text-right')} title="Phần khối lượng do tỷ lệ hao hụt vật liệu (đã gồm trong khối lượng)">Trong đó hao hụt</th>}
            <th className={cx(th, 'text-right')}>Đơn giá</th><th className={cx(th, 'text-right')}>Thành tiền</th>
            {convert && <th className={th}>Quy đổi</th>}</tr></thead>
          <tbody className="divide-y divide-line">{g.rows.map(x => (
            <tr key={`${x.resourceCode}-${x.uomText}-${x.derived}`}>
              <td className={cx(td, 'font-mono text-xs')}>{x.resourceCode}</td>
              <td className={td}>{x.resourceName}{x.derived && <span className="block text-xs text-ink-muted">Từ ca máy × nhiên liệu/ca – chi phí đã nằm trong giá ca máy</span>}</td>
              <td className={td}>{x.uomText}</td><td className={num}>{fmtNumber(x.quantity)}</td>
              {wastage && <td className={num}>{x.wastageQuantity ? fmtNumber(x.wastageQuantity) : ''}</td>}
              <td className={num}>{x.derived ? '' : x.unitPrice == null ? <span className="text-xs text-ink-muted" title="Nhiều đơn giá khác nhau giữa các công tác">nhiều giá</span> : fmtNumber(x.unitPrice)}</td>
              <td className={num}>{x.derived ? '' : fmtNumber(x.amount)}</td>
              {convert && <td className={cx(td, 'text-xs')}>{x.baseQuantity != null && x.baseUomCode && x.baseUomCode !== x.uomText ? `${fmtNumber(x.baseQuantity)} ${x.baseUomCode}`
                : x.convertNote ? <span className="text-ink-muted">{x.convertNote}</span> : ''}</td>}
            </tr>))}</tbody>
          {!derived && <tfoot><tr className="border-t-2 border-line font-semibold"><td colSpan={wastage ? 6 : 5} className="px-2 py-2 text-right">Cộng</td>
            <td className="px-2 py-2 text-right tabular-nums">{fmtMoney(g.amount, currency)}</td>{convert && <td />}</tr></tfoot>}
        </table>
      </div>
    </Card>
  );
}

function ExportsTab({ id }: { id: number }) {
  const q = useQuery({ queryKey: ['estimate-exports', id], queryFn: () => estimateApi.exports(id) });
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  if (q.data.length === 0) return <EmptyState title="Chưa xuất file nào" description="Mỗi lần xuất Excel / PDF được ghi lại với mã kiểm tra của file." />;
  return (
    <Card>
      <div className="overflow-x-auto">
        <table className="w-full min-w-[860px] text-left text-sm">
          <caption className="sr-only">Lịch sử xuất file của dự toán</caption>
          <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr><th className={th}>Thời điểm</th><th className={th}>Người xuất</th><th className={th}>Báo cáo</th>
            <th className={th}>Tệp</th><th className={th}>Trạng thái lúc xuất</th><th className={th}>SHA-256 của tệp</th></tr></thead>
          <tbody className="divide-y divide-line">{q.data.map(x => (
            <tr key={x.id}><td className={cx(td, 'whitespace-nowrap')}>{fmtDateTime(x.createdAt)}</td><td className={td}>{x.createdByName ?? '—'}</td>
              <td className={td}>{REPORTS.find(r => r.key === x.reportCode)?.label ?? x.reportCode} <Badge tone="neutral">{x.format}</Badge></td>
              <td className={cx(td, 'break-all text-xs')}>{x.fileName} <span className="text-ink-muted">({fmtNumber(Math.ceil(x.byteSize / 1024))} KB)</span></td>
              <td className={td}>{estimateStatus[x.estimateStatus]?.label ?? x.estimateStatus}</td>
              <td className={cx(td, 'break-all font-mono text-xs')}>{x.fileSha256}</td></tr>))}</tbody>
        </table>
      </div>
    </Card>
  );
}
