import { Link } from 'react-router-dom';
import { useQuery } from '@tanstack/react-query';
import { BarChart3, BookOpenCheck, Compass, FileSpreadsheet, FileStack, LayoutDashboard, LayoutGrid, type LucideIcon, CalendarClock, Download, TrendingUp } from 'lucide-react';
import { Badge, Card, CardBody, CardHeader, EmptyState } from '../../design-system';
import { PageHeader } from '../../components/PageHeader';
import { useCan } from '../../hooks/usePermission';
import { studioApi } from '../../services/studioApi';
import { P } from '../../types/permissions';
import { fmtDateTime } from '../../utils/format';

interface Entry { to: string; title: string; text: string; icon: LucideIcon; perms: string[] }

/** Report Studio home: only entries that work today (no placeholders); each one is still permission-checked by its own page and API. */
export default function StudioHomePage() {
  const model = useQuery({ queryKey: ['studio-model'], queryFn: studioApi.model, staleTime: 60_000 });
  const log = useQuery({ queryKey: ['studio-log', { page: 1, pageSize: 5 }], queryFn: () => studioApi.queryLog({ page: 1, pageSize: 5 }) });
  const canReports = useCan(P.rpt.view, P.rpt.manage);
  const canBoards = useCan(P.rpt.view, P.rpt.dashboardManage);
  const canBuild = useCan(P.rpt.manage);
  const canStudioBoards = useCan(P.rpt.view, P.rpt.manage, P.rpt.dashboardManage);
  const entries: Entry[] = [
    { to: '/studio/explore', title: 'Khám phá số liệu', text: 'Chọn chỉ số, phân tích theo dự án, thời gian, mã chi phí… kèm nguồn gốc từng con số.', icon: Compass, perms: [] },
    { to: '/studio/model', title: 'Mô hình dữ liệu & chỉ số', text: 'Danh mục KPI và công thức có phiên bản, chiều phân tích, nguồn dữ liệu và mức nhạy cảm.', icon: BookOpenCheck, perms: [] },
    ...(canReports ? [{ to: '/studio/reports', title: 'Báo cáo Studio', text: 'Báo cáo nhiều phần: KPI, bảng, ma trận, biểu đồ, tham số, trường tính, lịch sử phiên bản.', icon: FileStack, perms: [] }] : []),
    ...(canBuild ? [{ to: '/studio/templates', title: 'Báo cáo từ mẫu Excel / ảnh', text: 'Tải mẫu đang dùng: hệ thống đọc bố cục, ánh xạ cột vào mô hình dữ liệu và dựng bản nháp.', icon: FileSpreadsheet, perms: [] }] : []),
    ...(canBuild ? [{ to: '/studio/schedules', title: 'Lịch gửi báo cáo', text: 'Gửi báo cáo định kỳ (Excel, PDF, CSV, theo mẫu); mỗi người nhận một tệp theo quyền của chính họ.', icon: CalendarClock, perms: [] }] : []),
    ...(canReports ? [{ to: '/studio/exports', title: 'Tệp xuất của tôi', text: 'Tệp báo cáo bạn đã xuất hoặc nhận theo lịch – chỉ bạn tải được.', icon: Download, perms: [] }] : []),
    ...(canReports ? [{ to: '/reports', title: 'Báo cáo theo nguồn', text: 'Báo cáo một nguồn dữ liệu đã lưu, chia sẻ và xuất Excel/CSV.', icon: BarChart3, perms: [] }] : []),
    ...(canStudioBoards ? [{ to: '/studio/insights', title: 'Phân tích nâng cao', text: 'Dự báo, bất thường (vd. giá mua cao bất thường), biến động giữa hai kỳ, cảnh báo liên phân hệ kèm khuyến nghị có căn cứ.', icon: TrendingUp, perms: [] }] : []),
    ...(canStudioBoards ? [{ to: '/studio/dashboards', title: 'Dashboard Studio', text: 'Bộ lọc chung, lọc chéo, đi sâu theo cấp, mẫu theo vai trò – tính theo quyền của người xem.', icon: LayoutDashboard, perms: [] }] : []),
    ...(canBoards ? [{ to: '/dashboards', title: 'Bảng điều khiển theo nguồn', text: 'Bảng điều khiển widget một nguồn dữ liệu.', icon: LayoutGrid, perms: [] }] : []),
  ];
  const m = model.data;
  const accessible = m ? m.measures.filter(x => x.accessible && x.status === 'ACTIVE').length : null;
  return (
    <>
      <PageHeader title="Report Studio" subtitle="Báo cáo và phân tích trên một lớp dữ liệu ngữ nghĩa thống nhất – số liệu thật, đúng quyền, giải thích được." />
      <div className="grid gap-3 sm:grid-cols-2 xl:grid-cols-3">
        {entries.map(e => (
          <Link key={e.to} to={e.to} className="group rounded-xl focus-visible:outline focus-visible:outline-2 focus-visible:outline-primary">
            <Card className="h-full transition group-hover:shadow-md">
              <CardBody>
                <e.icon className="h-6 w-6 text-primary" aria-hidden />
                <p className="mt-3 font-semibold text-ink">{e.title}</p>
                <p className="mt-1 text-sm text-ink-muted">{e.text}</p>
              </CardBody>
            </Card>
          </Link>
        ))}
      </div>
      <div className="mt-4 grid gap-4 lg:grid-cols-2">
        <Card>
          <CardHeader title="Mô hình của bạn" />
          <CardBody>
            {m ? (
              <dl className="grid grid-cols-3 gap-3 text-center">
                <div><dt className="text-xs text-ink-muted">Chỉ số dùng được</dt><dd className="text-2xl font-semibold tabular-nums text-ink">{accessible}</dd></div>
                <div><dt className="text-xs text-ink-muted">Chiều phân tích</dt><dd className="text-2xl font-semibold tabular-nums text-ink">{m.dimensions.filter(d => d.isActive).length}</dd></div>
                <div><dt className="text-xs text-ink-muted">Nguồn được xem</dt><dd className="text-2xl font-semibold tabular-nums text-ink">{m.sources.filter(s => s.accessible).length}/{m.sources.length}</dd></div>
              </dl>
            ) : <p className="text-sm text-ink-muted">Đang tải…</p>}
          </CardBody>
        </Card>
        <Card>
          <CardHeader title="Lượt phân tích gần đây" />
          <CardBody>
            {log.data && log.data.items.length > 0 ? (
              <ul className="divide-y divide-line text-sm">
                {log.data.items.map(r => (
                  <li key={r.id} className="flex items-center justify-between gap-2 py-2">
                    <span className="min-w-0"><span className="block truncate font-mono text-xs">{r.measures}</span><span className="text-xs text-ink-muted">{fmtDateTime(r.createdAt)} · {r.userName}</span></span>
                    <Badge tone={r.outcome === 'OK' ? 'success' : r.outcome === 'DENIED' ? 'danger' : 'warning'}>{r.outcome === 'OK' ? 'Thành công' : r.outcome === 'DENIED' ? 'Bị từ chối' : r.outcome}</Badge>
                  </li>
                ))}
              </ul>
            ) : <EmptyState title="Chưa có lượt phân tích" description="Mở Khám phá số liệu để chạy phân tích đầu tiên." />}
          </CardBody>
        </Card>
      </div>
    </>
  );
}
