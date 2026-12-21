import { useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Alert, Badge, Button, Card, CardHeader, Checkbox, EmptyState, ErrorState, Field, Input, PageLoader, Select, toast } from '../../design-system';
import { PageHeader } from '../../components/PageHeader';
import { groupApi } from '../../services/groupApi';
import { partnerApi } from '../../services/api';
import { useCan } from '../../hooks/usePermission';
import { P } from '../../types/permissions';
import { fmtMoney } from '../../utils/format';
import { consolidationHolds, excludedReasonLabel, figureColumns, hasEliminations, toggleCompany } from '../../modules/group/model';
import type { GroupCompany, GroupFigures, GroupSummary } from '../../types/group';

function FiguresRow({ label, f, currency, tone }: { label: string; f: GroupFigures; currency: string; tone?: 'muted' | 'strong' }) {
  return (
    <tr className={tone === 'strong' ? 'bg-canvas font-semibold' : tone === 'muted' ? 'text-ink-muted' : undefined}>
      <th scope="row" className="whitespace-nowrap px-3 py-2 text-left font-medium">{label}</th>
      {figureColumns.map(c => <td key={c.key} className="whitespace-nowrap px-3 py-2 text-right tabular-nums">{fmtMoney(f[c.key], currency)}</td>)}
    </tr>
  );
}

function SummaryTable({ s }: { s: GroupSummary }) {
  const cur = s.currencyCode ?? 'VND';
  return (
    <div className="overflow-x-auto">
      <table className="min-w-full divide-y divide-line text-sm">
        <thead>
          <tr className="text-ink-muted">
            <th className="px-3 py-2 text-left font-medium">Công ty</th>
            {figureColumns.map(c => <th key={c.key} className="whitespace-nowrap px-3 py-2 text-right font-medium">{c.label}</th>)}
          </tr>
        </thead>
        <tbody className="divide-y divide-line">
          {s.companies.map(r => (
            <FiguresRow key={r.companyId} label={`${r.companyCode} – ${r.companyName}`} f={r.total} currency={cur} />
          ))}
          <FiguresRow label="Cộng các công ty" f={s.total} currency={cur} tone="strong" />
          <FiguresRow label="Loại trừ giao dịch nội bộ" f={s.eliminated} currency={cur} tone="muted" />
          <FiguresRow label="Hợp nhất (quản trị)" f={s.consolidated} currency={cur} tone="strong" />
        </tbody>
      </table>
    </div>
  );
}

function IntercompanyCard({ companies }: { companies: GroupCompany[] }) {
  const qc = useQueryClient();
  const linked = useQuery({ queryKey: ['group', 'intercompany'], queryFn: groupApi.intercompanyPartners });
  const [search, setSearch] = useState('');
  const found = useQuery({ queryKey: ['group', 'partner-search', search], queryFn: () => partnerApi.list({ search, pageSize: 10 }), enabled: search.trim().length >= 2 });
  const [partnerId, setPartnerId] = useState<number | ''>('');
  const [companyId, setCompanyId] = useState<number | ''>('');
  const save = async (pid: number, cid: number | null) => {
    try {
      await groupApi.link(pid, cid);
      toast.success(cid ? 'Đã đánh dấu đối tác là công ty trong tập đoàn.' : 'Đã bỏ đánh dấu.');
      setPartnerId(''); setCompanyId('');
      await qc.invalidateQueries({ queryKey: ['group'] });
    } catch (e) { toast.error(e); }
  };
  return (
    <Card>
      <CardHeader title="Đối tác là công ty trong tập đoàn" subtitle="Giao dịch với các đối tác này được tách thành cột loại trừ nội bộ khi cả hai công ty cùng trong phạm vi xem. Không sinh bút toán." />
      <div className="space-y-3 p-4 sm:p-5">
        {linked.isLoading ? <PageLoader /> : linked.error ? <ErrorState error={linked.error} onRetry={() => linked.refetch()} /> : (
          linked.data!.length === 0 ? <p className="text-sm text-ink-muted">Chưa có đối tác nào được đánh dấu.</p> : (
            <ul className="divide-y divide-line rounded-lg border border-line">
              {linked.data!.map(p => (
                <li key={p.partnerId} className="flex flex-wrap items-center gap-2 px-3 py-2 text-sm">
                  <span className="font-medium text-ink">{p.partnerName}</span>
                  <span className="text-ink-muted">{p.partnerCode}</span>
                  <Badge tone="info">{p.linkedCompanyCode ?? 'Công ty khác'}</Badge>
                  <Button size="sm" variant="ghost" className="ml-auto" onClick={() => save(p.partnerId, null)}>Bỏ đánh dấu</Button>
                </li>
              ))}
            </ul>
          ))}
        <div className="grid gap-3 sm:grid-cols-3">
          <Field label="Tìm đối tác"><Input value={search} onChange={e => setSearch(e.target.value)} placeholder="Tên, mã số thuế…" /></Field>
          <Field label="Đối tác">
            <Select value={partnerId} onChange={e => setPartnerId(e.target.value ? Number(e.target.value) : '')}>
              <option value="">— Chọn —</option>
              {(found.data?.items ?? []).map(p => <option key={p.id} value={p.id}>{p.partnerName}</option>)}
            </Select>
          </Field>
          <Field label="Là công ty">
            <Select value={companyId} onChange={e => setCompanyId(e.target.value ? Number(e.target.value) : '')}>
              <option value="">— Chọn —</option>
              {companies.map(c => <option key={c.companyId} value={c.companyId}>{c.companyCode} – {c.companyName}</option>)}
            </Select>
          </Field>
        </div>
        <Button disabled={partnerId === '' || companyId === ''} onClick={() => save(Number(partnerId), Number(companyId))}>Đánh dấu</Button>
      </div>
    </Card>
  );
}

/** Đợt 7 – hợp nhất số liệu tập đoàn (chỉ đọc). Which companies are in view is decided by the server (assignment + grp.consolidation.view per company). */
export default function GroupConsolidationPage() {
  const canView = useCan(P.grp.consolidationView);
  const canLink = useCan(P.grp.intercompanyManage);
  const [selected, setSelected] = useState<number[]>([]);
  const companies = useQuery({ queryKey: ['group', 'companies'], queryFn: groupApi.companies, enabled: canView });
  const summary = useQuery({ queryKey: ['group', 'summary', selected], queryFn: () => groupApi.summary(selected), enabled: canView });
  const projects = useQuery({ queryKey: ['group', 'projects', selected], queryFn: () => groupApi.projects(selected), enabled: canView });
  const mine = companies.data ?? [];
  const cur = summary.data?.currencyCode ?? 'VND';

  return (
    <>
      <PageHeader title="Hợp nhất tập đoàn" subtitle="Số liệu quản trị cộng theo từng công ty bạn được gán và có quyền xem; giao dịch nội bộ hiển thị riêng." />
      <div className="space-y-4 sm:space-y-6">
        {canView && (
          <Card>
            <CardHeader title="Phạm vi xem" subtitle="Để trống = mọi công ty bạn có quyền xem. Công ty không có quyền được liệt kê, không có số liệu." />
            <div className="flex flex-wrap gap-x-6 gap-y-1 p-4 sm:p-5">
              {companies.isLoading ? <PageLoader /> : companies.error ? <ErrorState error={companies.error} /> : mine.map(c => (
                c.excludedReason === 'NO_PERMISSION'
                  ? <span key={c.companyId} className="inline-flex min-h-[40px] items-center gap-2 text-sm text-ink-muted">{c.companyCode} – {c.companyName} <Badge tone="neutral">{excludedReasonLabel.NO_PERMISSION}</Badge></span>
                  : <Checkbox key={c.companyId} label={`${c.companyCode} – ${c.companyName} (${c.currencyCode})`} checked={selected.includes(c.companyId)} onChange={() => setSelected(s => toggleCompany(s, c.companyId))} />
              ))}
            </div>
          </Card>
        )}
        {canView && (
          <Card>
            <CardHeader title="Tổng hợp theo công ty" subtitle={summary.data ? `Tiền hạch toán: ${cur}` : undefined} />
            {summary.isLoading ? <PageLoader /> : summary.error ? <div className="p-4"><ErrorState error={summary.error} onRetry={() => summary.refetch()} /></div> : summary.data!.companies.length === 0
              ? <EmptyState title="Không có công ty nào trong phạm vi xem" />
              : (
                <div className="space-y-3 pb-4">
                  <SummaryTable s={summary.data!} />
                  <div className="space-y-2 px-4 sm:px-5">
                    {!hasEliminations(summary.data!) && <p className="text-sm text-ink-muted">Không có giao dịch nội bộ giữa các công ty đang xem.</p>}
                    {!consolidationHolds(summary.data!) && <Alert tone="danger">Số hợp nhất không khớp tổng trừ loại trừ – báo quản trị hệ thống.</Alert>}
                    {summary.data!.foreignCurrencyCash.length > 0 && (
                      <Alert tone="info">Tiền ở tài khoản ngoại tệ (không quy đổi, không cộng vào cột tiền): {summary.data!.foreignCurrencyCash.map(x => `${x.companyCode}: ${fmtMoney(x.balance, x.currencyCode)}`).join('; ')}</Alert>
                    )}
                    <Alert tone="warning">{summary.data!.note}</Alert>
                  </div>
                </div>
              )}
          </Card>
        )}
        {canView && projects.data && projects.data.projects.length > 0 && (
          <Card>
            <CardHeader title="Danh mục dự án" subtitle="Mỗi dòng có công ty để truy ngược về báo cáo của công ty đó." />
            <div className="overflow-x-auto">
              <table className="min-w-full divide-y divide-line text-sm">
                <thead><tr className="text-ink-muted">
                  {['Công ty', 'Dự án', 'Doanh thu cam kết', 'Doanh thu thực hiện', 'Chi phí cam kết', 'Chi phí thực hiện', 'Nội bộ (DT / CP thực hiện)'].map(h =>
                    <th key={h} className="whitespace-nowrap px-3 py-2 text-left font-medium">{h}</th>)}
                </tr></thead>
                <tbody className="divide-y divide-line">
                  {projects.data.projects.map(p => (
                    <tr key={p.projectId}>
                      <td className="px-3 py-2">{p.companyCode}</td>
                      <td className="px-3 py-2"><span className="font-medium">{p.projectCode}</span> {p.projectName}</td>
                      <td className="px-3 py-2 text-right tabular-nums">{fmtMoney(p.revenueCommitted, cur)}</td>
                      <td className="px-3 py-2 text-right tabular-nums">{fmtMoney(p.revenueIncurred, cur)}</td>
                      <td className="px-3 py-2 text-right tabular-nums">{fmtMoney(p.costCommitted, cur)}</td>
                      <td className="px-3 py-2 text-right tabular-nums">{fmtMoney(p.costIncurred, cur)}</td>
                      <td className="px-3 py-2 text-right tabular-nums">{fmtMoney(p.intercompanyRevenue, cur)} / {fmtMoney(p.intercompanyCost, cur)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </Card>
        )}
        {canLink && <IntercompanyCard companies={mine.length ? mine : []} />}
      </div>
    </>
  );
}
