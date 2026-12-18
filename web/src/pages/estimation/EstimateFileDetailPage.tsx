import { useMemo, useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router-dom';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Archive, ArchiveRestore, Copy, Edit3, FileInput, GitCompare, Layers, Plus, Table2, TrendingUp } from 'lucide-react';
import { Alert, Badge, Button, Card, CardHeader, ErrorState, Field, Modal, PageLoader, Select, Textarea, toast } from '../../design-system';
import { PageHeader } from '../../components/PageHeader';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { useCan } from '../../hooks/usePermission';
import { AttachDialog, EstimateFileDialog, VariantDialog, useEstimateTypes } from '../../modules/estimation/EstimateFileDialogs';
import { boqSheetApi, estimateFileApi } from '../../services/estimationApi';
import { HttpError } from '../../services/http';
import { useCrumb } from '../../stores/breadcrumbStore';
import type { EstimateVersionDto } from '../../types/estimation';
import { P } from '../../types/permissions';
import { fmtDate, fmtDateTime, fmtMoney } from '../../utils/format';
import { boqStatus, estimateFileStatus, estimateFileType } from '../../utils/labels';

function NewVersionDialog({ version, onClose, onDone }: { version: EstimateVersionDto | null; onClose: () => void; onDone: (id: number) => void }) {
  const [note, setNote] = useState('');
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  const run = async () => {
    if (!version) return;
    setBusy(true); setErr(undefined);
    try { const r = await boqSheetApi.newVersion(version.boqId, note.trim() || null); toast.success('Đã tạo phiên bản mới (Nháp).'); setNote(''); onDone(r.id); }
    catch (e) { setErr(e instanceof HttpError ? e.message : String(e)); } finally { setBusy(false); }
  };
  return (
    <Modal open={!!version} onClose={onClose} size="md" title={version ? `Phiên bản mới của phương án ${version.variantCode}` : ''}
      description="Sao chép toàn bộ dòng và diễn giải khối lượng sang phiên bản mới (Nháp); phiên bản hiện tại chuyển sang “Đã thay thế” và giữ nguyên để đối chiếu."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={run}>Tạo phiên bản</Button></>}>
      {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
      <Field label="Lý do điều chỉnh" hint="Ví dụ: cập nhật theo bản vẽ rev.B; điều chỉnh đơn giá quý IV."><Textarea value={note} maxLength={1000} onChange={e => setNote(e.target.value)} /></Field>
    </Modal>
  );
}

/** One estimate dossier: its information, variants and their versions, comparison of any two versions. */
export default function EstimateFileDetailPage() {
  const id = Number(useParams().id);
  const nav = useNavigate();
  const qc = useQueryClient();
  const canManage = useCan(P.est.boqManage);
  const types = useEstimateTypes();
  const q = useQuery({ queryKey: ['estimate-file', id], queryFn: () => estimateFileApi.get(id) });
  const [dlg, setDlg] = useState<null | 'edit' | 'variant' | 'attach' | 'archive'>(null);
  const [newVersion, setNewVersion] = useState<EstimateVersionDto | null>(null);
  const [cmp, setCmp] = useState<{ a: string; b: string } | null>(null);
  useCrumb(`/estimate-files/${id}`, q.data?.fileNo);
  const variants = useMemo(() => {
    const m = new Map<string, EstimateVersionDto[]>();
    for (const v of q.data?.versions ?? []) m.set(v.variantCode, [...(m.get(v.variantCode) ?? []), v]);
    for (const l of m.values()) l.sort((x, y) => y.versionNo - x.versionNo);
    return [...m.entries()].sort(([a], [b]) => a.localeCompare(b));
  }, [q.data]);
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const f = q.data;
  const type = types.data?.find(t => t.fileType === f.fileType);
  const active = f.status === 'ACTIVE';
  const all = [...f.versions].sort((a, b) => a.variantCode.localeCompare(b.variantCode) || b.versionNo - a.versionNo);
  const pair = cmp ?? { a: String(all[1]?.boqId ?? ''), b: String(all[0]?.boqId ?? '') };
  const label = (v: EstimateVersionDto) => `${v.variantCode} v${v.versionNo} · ${boqStatus[v.status]?.label ?? v.status}`;
  const info: [string, string | null][] = [
    ['Công trình / hạng mục', f.workItemName], ['Chủ đầu tư', f.investorPartnerName ?? f.investorName], ['Địa điểm', f.location], ['Nguồn vốn', f.fundingSource],
    ['Loại công trình', f.workType], ['Cấp công trình', f.workGrade], ['Người lập', f.preparedBy], ['Người kiểm tra', f.checkedBy],
    ['Ngày lập', f.preparedDate ? fmtDate(f.preparedDate) : null], ['Ghi chú', f.description],
  ];
  const archive = async () => {
    const r = active ? await estimateFileApi.archive(id) : await estimateFileApi.restore(id);
    qc.setQueryData(['estimate-file', id], r); qc.invalidateQueries({ queryKey: ['estimate-files'] });
    toast.success(active ? 'Đã lưu trữ hồ sơ.' : 'Đã khôi phục hồ sơ.');
  };
  return (
    <>
      <PageHeader title={f.fileName}
        meta={<><Badge>{f.fileNo}</Badge><Badge tone="neutral">{type?.displayName ?? estimateFileType[f.fileType] ?? f.fileType}</Badge>
          <Badge tone={estimateFileStatus[f.status]?.tone}>{estimateFileStatus[f.status]?.label ?? f.status}</Badge></>}
        subtitle={f.projectId
          ? <>Dự án <Link className="font-medium text-primary hover:underline" to={`/projects/${f.projectId}`}>{f.projectCode} – {f.projectName}</Link></>
          : <>Gói thầu <Link className="font-medium text-primary hover:underline" to={`/tenders/${f.tenderPackageId}`}>{f.packageCode} – {f.packageName}</Link></>}
        actions={canManage && <>
          {active && <Button variant="secondary" icon={<Edit3 className="h-4 w-4" />} onClick={() => setDlg('edit')}>Sửa thông tin</Button>}
          {active && (type?.allowVariants ?? true) && <Button icon={<Plus className="h-4 w-4" />} onClick={() => setDlg('variant')}>Thêm phương án</Button>}
          {active && <Button variant="ghost" icon={<FileInput className="h-4 w-4" />} onClick={() => setDlg('attach')}>Đưa BOQ đã có vào</Button>}
          <Button variant="ghost" icon={active ? <Archive className="h-4 w-4" /> : <ArchiveRestore className="h-4 w-4" />} onClick={() => setDlg('archive')}>{active ? 'Lưu trữ' : 'Khôi phục'}</Button>
        </>} />
      {!active && <Alert tone="info" className="mb-4">Hồ sơ đã lưu trữ – không thêm phương án mới. Các phiên bản vẫn xem và so sánh được.</Alert>}
      <div className="grid gap-4 xl:grid-cols-3">
        <div className="space-y-4 xl:col-span-2">
          {variants.map(([code, versions]) => (
            <Card key={code}>
              <CardHeader title={<span className="inline-flex items-center gap-2"><Layers className="h-4 w-4 text-primary" aria-hidden />Phương án {code}{versions[0].variantName ? ` · ${versions[0].variantName}` : ''}</span>}
                subtitle={`${versions.length} phiên bản`} />
              <div className="overflow-x-auto"><table className="w-full text-left text-sm">
                <caption className="sr-only">Các phiên bản của phương án {code}</caption>
                <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr>
                  <th className="px-3 py-2">Phiên bản</th><th className="px-3 py-2">Trạng thái</th><th className="px-3 py-2 text-right">Giá trị</th><th className="px-3 py-2 text-right">Số dòng</th>
                  <th className="px-3 py-2">Lý do / người lập</th><th className="px-3 py-2"><span className="sr-only">Thao tác</span></th></tr></thead>
                <tbody className="divide-y divide-line">{versions.map(v => (
                  <tr key={v.boqId}>
                    <td className="whitespace-nowrap px-3 py-2"><Link to={`/boqs/${v.boqId}`} className="font-medium text-primary hover:underline">v{v.versionNo}</Link>
                      <p className="text-xs text-ink-muted">{v.boqNo}</p></td>
                    <td className="px-3 py-2"><Badge tone={boqStatus[v.status]?.tone}>{boqStatus[v.status]?.label ?? v.status}</Badge></td>
                    <td className="whitespace-nowrap px-3 py-2 text-right tabular-nums">{fmtMoney(v.totalAmount, f.currencyCode)}</td>
                    <td className="px-3 py-2 text-right tabular-nums">{v.items.toLocaleString('vi-VN')}</td>
                    <td className="max-w-xs px-3 py-2"><p className="truncate" title={v.revisionNote ?? undefined}>{v.revisionNote ?? '—'}</p>
                      <p className="text-xs text-ink-muted">{v.createdByName} · {fmtDateTime(v.createdAt)}</p></td>
                    <td className="whitespace-nowrap px-3 py-2 text-right">
                      <Button size="sm" variant={v.status === 'DRAFT' ? 'primary' : 'secondary'} icon={<Table2 className="h-4 w-4" />} onClick={() => nav(`/boqs/${v.boqId}/sheet`)}>
                        {v.status === 'DRAFT' && canManage ? 'Lập dự toán' : 'Xem bảng'}</Button>
                      {f.fileType === 'INTERNAL' && <Button size="sm" variant="ghost" className="ml-1" icon={<TrendingUp className="h-4 w-4" />}
                        onClick={() => nav(`/boqs/${v.boqId}/contract-margin`)}>Lãi kế hoạch</Button>}
                      {canManage && active && (v.status === 'APPROVED' || v.status === 'LOCKED') && v === versions[0] &&
                        <Button size="sm" variant="ghost" className="ml-1" icon={<Copy className="h-4 w-4" />} onClick={() => setNewVersion(v)}>Phiên bản mới</Button>}
                    </td>
                  </tr>))}</tbody>
              </table></div>
            </Card>
          ))}
        </div>
        <div className="space-y-4">
          {all.length >= 2 && <Card>
            <CardHeader title="So sánh phiên bản / phương án" subtitle="Ghép dòng theo nguồn sao chép rồi theo STT; thấy dòng thêm, bỏ, thay đổi và chênh lệch giá trị." />
            <div className="grid gap-3 p-4">
              <Field label="Bản gốc (A)"><Select value={pair.a} onChange={e => setCmp({ ...pair, a: e.target.value })}>{all.map(v => <option key={v.boqId} value={v.boqId}>{label(v)}</option>)}</Select></Field>
              <Field label="Bản so sánh (B)"><Select value={pair.b} onChange={e => setCmp({ ...pair, b: e.target.value })}>{all.map(v => <option key={v.boqId} value={v.boqId}>{label(v)}</option>)}</Select></Field>
              <Button icon={<GitCompare className="h-4 w-4" />} disabled={!pair.a || !pair.b || pair.a === pair.b} onClick={() => nav(`/boqs/${pair.a}/compare/${pair.b}`)}>So sánh</Button>
            </div>
          </Card>}
          <Card>
            <CardHeader title="Thông tin hồ sơ" />
            <dl className="grid grid-cols-[auto,1fr] gap-x-4 gap-y-2 p-4 text-sm">
              {info.map(([k, v]) => <div key={k} className="contents"><dt className="text-ink-muted">{k}</dt><dd className="break-words">{v || '—'}</dd></div>)}
            </dl>
          </Card>
        </div>
      </div>
      <EstimateFileDialog open={dlg === 'edit'} onClose={() => setDlg(null)} file={f} />
      <VariantDialog open={dlg === 'variant'} onClose={() => setDlg(null)} file={f} />
      <AttachDialog open={dlg === 'attach'} onClose={() => setDlg(null)} file={f} />
      <ConfirmDialog open={dlg === 'archive'} onClose={() => setDlg(null)} title={active ? 'Lưu trữ hồ sơ' : 'Khôi phục hồ sơ'}
        message={active ? 'Hồ sơ lưu trữ không thêm phương án mới; dữ liệu giữ nguyên.' : 'Hồ sơ trở lại danh sách đang dùng.'} confirmLabel={active ? 'Lưu trữ' : 'Khôi phục'} onConfirm={archive} />
      <NewVersionDialog version={newVersion} onClose={() => setNewVersion(null)}
        onDone={boqId => { setNewVersion(null); qc.invalidateQueries({ queryKey: ['estimate-file', id] }); nav(`/boqs/${boqId}/sheet`); }} />
    </>
  );
}
