import { useQuery } from '@tanstack/react-query';
import { Link } from 'react-router-dom';
import { AlertTriangle, Bell, Briefcase, CheckSquare, Clock, Wallet } from 'lucide-react';
import { Bar, BarChart, CartesianGrid, ResponsiveContainer, Tooltip, XAxis, YAxis } from 'recharts';
import { Card, CardBody, CardHeader, EmptyState, ErrorState, ProgressBar, Skeleton } from '../design-system';
import { PageHeader } from '../components/PageHeader';
import { StatCard } from '../components/StatCard';
import { dashboardApi } from '../services/api';
import { useAuth } from '../stores/authStore';
import { fmtCompactMoney, fmtDate, fmtMoney, fmtPercent } from '../utils/format';
import { projectStatus } from '../utils/labels';

export default function DashboardPage() {
  const me = useAuth(s => s.me);
  const q = useQuery({ queryKey: ['dashboard'], queryFn: dashboardApi.summary });
  const d = q.data;
  const hour = new Date().getHours();
  const greet = hour < 11 ? 'Chào buổi sáng' : hour < 14 ? 'Chào buổi trưa' : hour < 18 ? 'Chào buổi chiều' : 'Chào buổi tối';

  if (q.error) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const chart = (d?.projectsByStatus ?? []).map(s => ({ name: projectStatus[s.status]?.label ?? s.status, 'Số dự án': s.count, 'Giá trị HĐ (tỷ)': +(s.contractValue / 1e9).toFixed(2) }));

  return (
    <>
      <PageHeader title="Bảng điều khiển" subtitle={`${greet}, ${me?.fullName ?? ''}. Số liệu được tính trực tiếp từ dữ liệu giao dịch trong phạm vi quyền của bạn.`} />

      <section aria-label="Chỉ số chính" className="grid grid-cols-2 gap-3 sm:gap-4 xl:grid-cols-4">
        {!d ? Array.from({ length: 4 }).map((_, i) => <Skeleton key={i} className="h-[92px] rounded-card" />) : <>
          <StatCard label="Chờ tôi duyệt" value={d.myPendingApprovals} icon={<CheckSquare className="h-5 w-5" />} tone={d.myOverdueApprovals ? 'danger' : 'primary'}
            hint={d.myOverdueApprovals ? `${d.myOverdueApprovals} quá hạn SLA` : 'Không có việc quá hạn'} to="/approvals" />
          {d.canViewProjects ? <>
            <StatCard label="Dự án đang thi công" value={d.activeProjects} hint={`/${d.projectCount} dự án trong phạm vi`} icon={<Briefcase className="h-5 w-5" />} tone="info" to="/projects?status=ACTIVE" />
            <StatCard label="Tổng giá trị hợp đồng" value={fmtCompactMoney(d.totalContractValue)} hint={`Ngân sách: ${fmtCompactMoney(d.totalBudget)}`} icon={<Wallet className="h-5 w-5" />} tone="success" />
            <StatCard label="Dự án chậm tiến độ" value={d.delayedProjects} hint="Quá ngày hoàn thành kế hoạch" icon={<AlertTriangle className="h-5 w-5" />} tone={d.delayedProjects ? 'warning' : 'success'} />
          </> : <StatCard label="Thông báo chưa đọc" value={d.unreadNotifications} icon={<Bell className="h-5 w-5" />} tone="info" to="/notifications" />}
        </>}
      </section>

      {d?.canViewProjects && (
        <div className="mt-4 grid gap-4 sm:mt-6 xl:grid-cols-5">
          <Card className="xl:col-span-3">
            <CardHeader title="Dự án theo trạng thái" subtitle="Số lượng và giá trị hợp đồng (tỷ đồng)" />
            <CardBody>
              {chart.length === 0 ? <EmptyState title="Chưa có dự án" description="Dự án được tạo sẽ hiển thị tại đây." /> : (
                <div className="h-72" role="img" aria-label={`Biểu đồ: ${chart.map(c => `${c.name} ${c['Số dự án']} dự án`).join(', ')}`}>
                  <ResponsiveContainer width="100%" height="100%">
                    <BarChart data={chart} margin={{ top: 8, right: 8, left: -16, bottom: 0 }}>
                      <CartesianGrid strokeDasharray="3 3" stroke="#E2E8F0" vertical={false} />
                      <XAxis dataKey="name" tick={{ fontSize: 12, fill: '#64748B' }} axisLine={false} tickLine={false} />
                      <YAxis yAxisId="l" allowDecimals={false} tick={{ fontSize: 12, fill: '#64748B' }} axisLine={false} tickLine={false} />
                      <YAxis yAxisId="r" orientation="right" tick={{ fontSize: 12, fill: '#64748B' }} axisLine={false} tickLine={false} />
                      <Tooltip cursor={{ fill: '#F1F5F9' }} contentStyle={{ borderRadius: 8, borderColor: '#E2E8F0', fontSize: 13 }} />
                      <Bar yAxisId="l" dataKey="Số dự án" fill="#2563EB" radius={[4, 4, 0, 0]} maxBarSize={36} />
                      <Bar yAxisId="r" dataKey="Giá trị HĐ (tỷ)" fill="#93C5FD" radius={[4, 4, 0, 0]} maxBarSize={36} />
                    </BarChart>
                  </ResponsiveContainer>
                </div>
              )}
            </CardBody>
          </Card>

          <Card className="xl:col-span-2">
            <CardHeader title="Cần chú ý" subtitle="Dự án chậm tiến độ hoặc sắp tới hạn" actions={<Link to="/projects" className="text-sm font-medium text-primary hover:underline">Tất cả</Link>} />
            {d.needsAttention.length === 0
              ? <EmptyState icon={<CheckSquare className="h-6 w-6" />} title="Không có dự án cần chú ý" />
              : (
                <ul className="divide-y divide-line">
                  {d.needsAttention.map(p => (
                    <li key={p.id}>
                      <Link to={`/projects/${p.id}`} className="block px-4 py-3 hover:bg-slate-50 sm:px-5">
                        <div className="flex items-start justify-between gap-3">
                          <div className="min-w-0">
                            <p className="truncate text-sm font-medium text-ink">{p.projectName}</p>
                            <p className="text-xs text-ink-muted">{p.projectCode} · Hạn {fmtDate(p.plannedEndDate)}</p>
                          </div>
                          <span className={`inline-flex shrink-0 items-center gap-1 text-xs font-medium ${p.reason === 'DELAYED' ? 'text-danger' : 'text-warning'}`}>
                            <Clock className="h-3.5 w-3.5" aria-hidden />{p.reason === 'DELAYED' ? 'Quá hạn' : 'Sắp tới hạn'}
                          </span>
                        </div>
                        <div className="mt-2 flex items-center gap-2"><ProgressBar value={p.progressPercent} tone={p.reason === 'DELAYED' ? 'danger' : 'primary'} /><span className="w-12 text-right text-xs tabular-nums text-ink-muted">{fmtPercent(p.progressPercent)}</span></div>
                      </Link>
                    </li>
                  ))}
                </ul>
              )}
          </Card>
        </div>
      )}

      {d?.canViewProjects && d.projectsByStatus.length > 0 && (
        <Card className="mt-4 sm:mt-6">
          <CardHeader title="Giá trị theo trạng thái" />
          <div className="overflow-x-auto">
            <table className="w-full text-sm">
              <caption className="sr-only">Giá trị hợp đồng và ngân sách theo trạng thái dự án</caption>
              <thead className="bg-slate-50 text-left text-xs uppercase text-ink-muted"><tr><th className="px-4 py-2.5">Trạng thái</th><th className="px-4 py-2.5 text-right">Số dự án</th><th className="px-4 py-2.5 text-right">Giá trị hợp đồng</th><th className="px-4 py-2.5 text-right">Ngân sách</th></tr></thead>
              <tbody className="divide-y divide-line">
                {d.projectsByStatus.map(s => (
                  <tr key={s.status}><td className="px-4 py-2.5"><Link className="text-primary hover:underline" to={`/projects?status=${s.status}`}>{projectStatus[s.status]?.label ?? s.status}</Link></td>
                    <td className="px-4 py-2.5 text-right tabular-nums">{s.count}</td><td className="px-4 py-2.5 text-right tabular-nums">{fmtMoney(s.contractValue)}</td><td className="px-4 py-2.5 text-right tabular-nums">{fmtMoney(s.budgetAmount)}</td></tr>
                ))}
              </tbody>
            </table>
          </div>
        </Card>
      )}
    </>
  );
}
