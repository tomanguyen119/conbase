import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query';
import { Link } from 'react-router-dom';
import { Bell, CheckCheck } from 'lucide-react';
import { Button, Card, EmptyState, ErrorState, PageLoader, Tabs, cx } from '../design-system';
import { Pagination } from '../components/DataTable';
import { PageHeader } from '../components/PageHeader';
import { useListState } from '../hooks/useListState';
import { notificationApi } from '../services/api';
import type { NotificationItem } from '../types/api';
import { fmtDateTime } from '../utils/format';

const entityLink = (n: NotificationItem) => {
  if (!n.entityName || !n.entityId) return null;
  if (n.entityName.startsWith('wf.')) return '/approvals';
  if (n.entityName === 'PROJECT_ACTIVATION' || n.entityName === 'prj.Project') return `/projects/${n.entityId}`;
  if (n.entityName === 'rpt.ExportJob') return `/studio/exports?job=${n.entityId}`;
  if (n.entityName === 'rpt.ReportSchedule') return '/studio/schedules';
  // storekeeper notices about an approved / sent order open the receiving inbox (keepers may not see purchase orders)
  if (n.entityName === 'pur.PurchaseOrder') return n.category === 'INVENTORY' ? '/pending-receipts' : `/purchase-orders/${n.entityId}`;
  const routes: Record<string, string> = {
    'pur.PurchasePlan': '/purchase-plans', 'pur.PurchaseRequest': '/purchase-requests', 'ctr.Contract': '/contracts', 'acp.Acceptance': '/acceptances', 'acp.PaymentClaim': '/payment-claims',
    'inv.ReceiptDiscrepancy': '/receipt-discrepancies', 'fin.SupplierPaymentRequest': '/supplier-payments', 'ctr.Appendix': '/contract-appendices', 'fin.ExpenseRequest': '/expense-requests', 'ctr.Guarantee': '/guarantees',
  };
  return routes[n.entityName] ? `${routes[n.entityName]}/${n.entityId}` : null;
};

export default function NotificationsPage() {
  const { params, update } = useListState();
  const unreadOnly = params.filter === 'unread';
  const qc = useQueryClient();
  const q = useQuery({ queryKey: ['notifications', params], queryFn: () => notificationApi.list({ page: params.page, pageSize: params.pageSize, unreadOnly }), placeholderData: keepPreviousData });
  const refresh = () => { qc.invalidateQueries({ queryKey: ['notifications'] }); qc.invalidateQueries({ queryKey: ['notif-unread'] }); qc.invalidateQueries({ queryKey: ['dashboard'] }); };
  const read = async (n: NotificationItem) => { if (!n.isRead) { await notificationApi.markRead(n.id); refresh(); } };
  return (
    <>
      <PageHeader title="Thông báo & công việc" subtitle="Nhắc việc phê duyệt, cảnh báo quá hạn SLA và thông báo hệ thống."
        actions={<Button variant="secondary" icon={<CheckCheck className="h-4 w-4" />} onClick={async () => { await notificationApi.markAllRead(); refresh(); }}>Đánh dấu tất cả đã đọc</Button>} />
      <Card>
        <div className="px-4 pt-2"><Tabs idPrefix="nt" value={unreadOnly ? 'unread' : 'all'} onChange={k => update({ filter: k === 'unread' ? 'unread' : undefined })} items={[{ key: 'all', label: 'Tất cả' }, { key: 'unread', label: 'Chưa đọc' }]} /></div>
        {q.isLoading ? <PageLoader /> : q.error ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : q.data!.items.length === 0 ? <EmptyState icon={<Bell className="h-6 w-6" />} title="Không có thông báo" /> : (
          <>
            <ul className="divide-y divide-line">
              {q.data!.items.map(n => {
                const to = entityLink(n);
                const body = (
                  <div className="flex gap-3 px-4 py-3 sm:px-5">
                    <span className={cx('mt-1.5 h-2 w-2 shrink-0 rounded-full', n.isRead ? 'bg-transparent' : 'bg-primary')} aria-label={n.isRead ? undefined : 'Chưa đọc'} />
                    <div className="min-w-0 flex-1">
                      <p className={cx('text-sm', !n.isRead && 'font-semibold')}>{n.title}</p>
                      {n.body && <p className="mt-0.5 text-sm text-ink-muted">{n.body}</p>}
                      <p className="mt-1 text-xs text-slate-400">{fmtDateTime(n.createdAt)}</p>
                    </div>
                  </div>
                );
                return <li key={n.id}>{to ? <Link to={to} onClick={() => read(n)} className="block hover:bg-slate-50">{body}</Link> : <button type="button" onClick={() => read(n)} className="block w-full text-left hover:bg-slate-50">{body}</button>}</li>;
              })}
            </ul>
            <Pagination data={q.data!} onPage={p => update({ page: p }, false)} />
          </>
        )}
      </Card>
    </>
  );
}
