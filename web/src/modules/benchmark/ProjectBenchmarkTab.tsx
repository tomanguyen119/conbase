import { useState } from 'react';
import { Link } from 'react-router-dom';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { BarChart3, Save } from 'lucide-react';
import { Alert, Button, Card, CardHeader, EmptyState, ErrorState, Field, Input, Modal, PageLoader, toast } from '../../design-system';
import { useCan } from '../../hooks/usePermission';
import { benchmarkApi } from '../../services/benchmarkApi';
import { P } from '../../types/permissions';
import { fmtDate, fmtMoney, fmtNumber, fmtPercent } from '../../utils/format';
import { ComparisonTable, CriteriaSummary, ProfileCard, ProfileDialog } from './BenchmarkViews';

/** Project tab: where this project stands against comparable projects of the company (and the anonymised industry pool when allowed). */
export function ProjectBenchmarkTab({ projectId }: { projectId: number }) {
  const qc = useQueryClient();
  const canEditProfile = useCan(P.prj.update);
  const canManage = useCan(P.bmk.manage);
  const q = useQuery({ queryKey: ['bmk-project', projectId], queryFn: () => benchmarkApi.project(projectId) });
  const cat = useQuery({ queryKey: ['bmk-definitions'], queryFn: benchmarkApi.definitions, staleTime: 5 * 60_000 });
  const [edit, setEdit] = useState(false);
  const [saveOpen, setSaveOpen] = useState(false);
  const [title, setTitle] = useState('');
  const [busy, setBusy] = useState(false);
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const d = q.data;
  const save = async () => {
    if (!title.trim()) { toast.error('Nhập tên báo cáo so sánh.'); return; }
    setBusy(true);
    try {
      const r = await benchmarkApi.saveComparison(title.trim(), { projectId, includeIndustry: true });
      toast.success(`Đã lưu báo cáo ${r.header.comparisonNo}.`);
      qc.invalidateQueries({ queryKey: ['bmk-comparisons'] });
      setSaveOpen(false); setTitle('');
    } catch (err) { toast.error(err); } finally { setBusy(false); }
  };
  return (
    <div className="space-y-4" data-testid="project-benchmark">
      <ProfileCard p={d.profile} catalog={cat.data} canEdit={canEditProfile} onEdit={() => setEdit(true)} />
      {edit && <ProfileDialog open onClose={() => setEdit(false)} p={d.profile} catalog={cat.data} onSaved={() => qc.invalidateQueries({ queryKey: ['bmk-project', projectId] })} />}

      <Card>
        <CardHeader title="So sánh với dự án tương đồng"
          subtitle={d.dataSet ? `Bộ dữ liệu ngày ${fmtDate(d.dataSet.asOfDate)} · ${d.dataSet.projectCount} dự án · ${d.dataSet.validCount} chỉ số hợp lệ` : undefined}
          actions={<>
            <Link to="/benchmark" className="text-sm text-primary hover:underline">Mở Benchmark</Link>
            {canManage && d.comparison && <Button size="sm" variant="secondary" icon={<Save className="h-4 w-4" />} onClick={() => setSaveOpen(true)}>Lưu báo cáo</Button>}
          </>} />
        <div className="space-y-3 px-4 pb-4 sm:px-5">
          {!d.dataSet ? (
            <EmptyState icon={<BarChart3 className="h-6 w-6" />} title="Chưa có bộ dữ liệu benchmark"
              description="Bộ dữ liệu được tính từ chứng từ đã ghi sổ (chi phí, nghiệm thu, nhật ký, QA/QC…) theo lịch tự động hoặc khi người có quyền bấm tính lại ở trang Benchmark." />
          ) : d.notComparableReason ? (
            <Alert tone="warning">{d.notComparableReason}</Alert>
          ) : d.comparison ? (<>
            <CriteriaSummary r={d.comparison} catalog={cat.data} />
            <ComparisonTable r={d.comparison} showSubject />
          </>) : null}
        </div>
      </Card>

      {d.canSeeCost && d.costByCode.length > 0 && (
        <Card>
          <CardHeader title="Chi phí theo nhóm mã chi phí" subtitle="Chi phí thực tế trên m² sàn so với trung vị của các dự án tương đồng đã hoàn thành." />
          <div className="overflow-x-auto">
            <table className="w-full text-sm" data-testid="bmk-costcodes">
              <caption className="sr-only">Chi phí theo mã chi phí gốc</caption>
              <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr>
                {['Mã chi phí', 'Số tiền', 'Tỷ trọng', 'Trên m²', 'Trung vị nhóm /m²', 'Số dự án'].map((h, i) => <th key={h} scope="col" className={i ? 'px-3 py-2 text-right' : 'px-3 py-2 text-left'}>{h}</th>)}
              </tr></thead>
              <tbody className="divide-y divide-line">{d.costByCode.map(c => (
                <tr key={c.costCode}>
                  <th scope="row" className="px-3 py-2 text-left font-normal">{c.costCode} – {c.costName}</th>
                  <td className="px-3 py-2 text-right tabular-nums">{fmtMoney(c.amount)}</td>
                  <td className="px-3 py-2 text-right tabular-nums">{fmtPercent(c.sharePct)}</td>
                  <td className="px-3 py-2 text-right tabular-nums">{c.perM2 == null ? '—' : `${fmtNumber(Math.round(c.perM2))} ₫`}</td>
                  <td className="px-3 py-2 text-right tabular-nums">{c.peerMedianPerM2 == null ? <span className="text-ink-muted">Không đủ mẫu</span> : `${fmtNumber(Math.round(c.peerMedianPerM2))} ₫`}</td>
                  <td className="px-3 py-2 text-right tabular-nums">{c.peerCount}</td>
                </tr>))}</tbody>
            </table>
          </div>
        </Card>)}

      <Modal open={saveOpen} onClose={() => setSaveOpen(false)} title="Lưu báo cáo so sánh"
        description="Báo cáo lưu tiêu chí và bộ dữ liệu đang dùng. Khi mở lại, kết quả được tính theo quyền của người xem."
        footer={<><Button variant="secondary" onClick={() => setSaveOpen(false)}>Hủy</Button><Button onClick={save} loading={busy}>Lưu</Button></>}>
        <Field label="Tên báo cáo" required><Input value={title} maxLength={300} onChange={e => setTitle(e.target.value)} /></Field>
      </Modal>
    </div>
  );
}
