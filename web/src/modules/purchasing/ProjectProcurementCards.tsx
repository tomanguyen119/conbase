import { useState, type ReactNode } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { CheckCircle2, Plus, TriangleAlert } from 'lucide-react';
import { Alert, Button, Card, CardBody, CardHeader, EmptyState, ErrorState, Select, Skeleton } from '../../design-system';
import { DataTable, type Column } from '../../components/DataTable';
import { LabelBadge } from '../../components/StatusBadge';
import { useCan } from '../../hooks/usePermission';
import { contractApi, ledgerApi, poApi, prApi, workPackageApi } from '../../services/procurementApi';
import { P } from '../../types/permissions';
import type { LedgerEntryDto } from '../../types/procurement';
import { fmtDate, fmtMoney, fmtNumber } from '../../utils/format';
import { contractDirection, contractStatus, ledgerCategory, ledgerSource, ledgerStage, poStatus, prStatus, workPackageStatus } from '../../utils/labels';
import { PrFormDialog } from '../../pages/purchasing/PurchaseRequestPages';
import { ContractFormDialog } from '../../pages/contracts/ContractPages';
import { WorkPackageFormDialog } from '../../pages/subcontracts/WorkPackageForm';

// EQUIPMENT entries point at an operating-cost line (no page of its own); the equipment code is shown instead.
const ledgerRoutes: Record<string, string> = {
  PO: '/purchase-orders', CONTRACT: '/contracts', VARIATION: '/variations', STOCK: '/stock-documents', ACCEPTANCE: '/acceptances', AP_INVOICE: '/ap-invoices',
  EXPENSE: '/expense-requests', AR_INVOICE: '/ar-invoices', RECEIPT_VOUCHER: '/receipt-vouchers', CASH_VOUCHER: '/cash-vouchers',
  EQUIPMENT_DEPRECIATION: '/equipment-depreciation', PO_SETTLEMENT: '/purchase-orders',
};

const fx = new Intl.NumberFormat('vi-VN', { maximumFractionDigits: 2 });
const fmtFx = (v: number) => fx.format(v);

interface Row { id: number; to: string; title: ReactNode; sub: ReactNode; amount: number; badge: ReactNode }

function ListCard({ title, subtitle, action, rows, loading, error, retry, empty }: { title: string; subtitle?: string; action?: ReactNode; rows?: Row[]; loading: boolean; error: unknown; retry: () => void; empty: string }) {
  const nav = useNavigate();
  return (
    <Card>
      <CardHeader title={title} subtitle={subtitle} actions={action} />
      {error ? <ErrorState error={error} onRetry={retry} /> : loading ? <div className="space-y-2 p-4"><Skeleton className="h-4 w-2/3" /><Skeleton className="h-4 w-1/2" /></div>
        : !rows?.length ? <EmptyState title={empty} /> : (
          <ul className="divide-y divide-line">{rows.map(r => (
            <li key={r.id}><button type="button" onClick={() => nav(r.to)} className="flex w-full flex-wrap items-center gap-3 px-4 py-3 text-left hover:bg-slate-50">
              <div className="min-w-0 flex-1"><p className="truncate text-sm font-medium">{r.title}</p><p className="text-xs text-ink-muted">{r.sub}</p></div>
              <span className="whitespace-nowrap text-sm tabular-nums">{fmtMoney(r.amount)}</span>{r.badge}
            </button></li>))}</ul>)}
    </Card>
  );
}

/** Purchase requests and orders of one project. */
export function ProjectPurchasingCard({ projectId, canCreate }: { projectId: number; canCreate: boolean }) {
  const nav = useNavigate();
  const canPr = useCan(P.pur.requestView);
  const canPrCreate = useCan(P.pur.requestCreate);
  const canPo = useCan(P.pur.orderView);
  const params = { projectId, pageSize: 50 };
  const prs = useQuery({ queryKey: ['prs', params], queryFn: () => prApi.list(params), enabled: canPr });
  const pos = useQuery({ queryKey: ['pos', params], queryFn: () => poApi.list(params), enabled: canPo });
  const [open, setOpen] = useState(false);
  return (
    <div className="grid gap-4 xl:grid-cols-2">
      {canPr && <ListCard title="Đề nghị mua hàng" subtitle="Vật tư theo hạng mục BOQ đã duyệt" loading={prs.isLoading} error={prs.error} retry={() => prs.refetch()} empty="Chưa có đề nghị mua hàng"
        action={canPrCreate && canCreate && <Button size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />} onClick={() => setOpen(true)}>Tạo đề nghị</Button>}
        rows={prs.data?.items.map(r => ({ id: r.id, to: `/purchase-requests/${r.id}`, title: r.prNo, sub: `${fmtDate(r.requestDate)} · ${r.requestedByName} · ${r.lines} dòng`, amount: r.estimatedAmount, badge: <LabelBadge map={prStatus} status={r.status} /> }))} />}
      {canPo && <ListCard title="Đơn mua hàng" subtitle="Giá trị trước VAT được ghi cam kết khi PO được duyệt" loading={pos.isLoading} error={pos.error} retry={() => pos.refetch()} empty="Chưa có đơn mua hàng"
        rows={pos.data?.items.map(r => ({ id: r.id, to: `/purchase-orders/${r.id}`, title: `${r.poNo} · ${r.supplierName}`, sub: `${fmtDate(r.orderDate)}${r.rfqNo ? ` · từ ${r.rfqNo}` : ''}`, amount: r.subtotalAmount, badge: <LabelBadge map={poStatus} status={r.status} /> }))} />}
      <PrFormDialog open={open} onClose={() => setOpen(false)} projectId={projectId} onSaved={p => nav(`/purchase-requests/${p.id}`)} />
    </div>
  );
}

/** Contracts and subcontract work packages of one project. */
export function ProjectContractCard({ projectId, canCreate }: { projectId: number; canCreate: boolean }) {
  const nav = useNavigate();
  const canCtr = useCan(P.ctr.view);
  const canCtrManage = useCan(P.ctr.manage);
  const canWp = useCan(P.sub.packageView);
  const canWpManage = useCan(P.sub.packageManage);
  const params = { projectId, pageSize: 50 };
  const ctrs = useQuery({ queryKey: ['contracts', params], queryFn: () => contractApi.list(params), enabled: canCtr });
  const wps = useQuery({ queryKey: ['work-packages', params], queryFn: () => workPackageApi.list(params), enabled: canWp });
  const [dlg, setDlg] = useState<null | 'ctr' | 'wp'>(null);
  return (
    <div className="grid gap-4 xl:grid-cols-2">
      {canCtr && <ListCard title="Hợp đồng" subtitle="Hợp đồng chính (doanh thu), thầu phụ, cung cấp, dịch vụ" loading={ctrs.isLoading} error={ctrs.error} retry={() => ctrs.refetch()} empty="Chưa có hợp đồng"
        action={canCtrManage && canCreate && <Button size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />} onClick={() => setDlg('ctr')}>Tạo hợp đồng</Button>}
        rows={ctrs.data?.items.map(r => ({ id: r.id, to: `/contracts/${r.id}`, title: `${r.contractNo} · ${r.contractName}`, sub: `${contractDirection[r.direction] ?? r.direction} · ${r.partnerName}`, amount: r.currentValue, badge: <LabelBadge map={contractStatus} status={r.status} /> }))} />}
      {canWp && <ListCard title="Gói thầu phụ" loading={wps.isLoading} error={wps.error} retry={() => wps.refetch()} empty="Chưa có gói thầu phụ"
        action={canWpManage && canCreate && <Button size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />} onClick={() => setDlg('wp')}>Tạo gói</Button>}
        rows={wps.data?.items.map(r => ({ id: r.id, to: `/work-packages/${r.id}`, title: `${r.packageCode} · ${r.packageName}`, sub: `${r.items} hạng mục${r.contractNo ? ` · HĐ ${r.contractNo}` : ''}`, amount: r.budgetAmount, badge: <LabelBadge map={workPackageStatus} status={r.status} /> }))} />}
      <ContractFormDialog open={dlg === 'ctr'} onClose={() => setDlg(null)} projectId={projectId} onSaved={c => nav(`/contracts/${c.id}`)} />
      <WorkPackageFormDialog open={dlg === 'wp'} onClose={() => setDlg(null)} projectId={projectId} onSaved={w => nav(`/work-packages/${w.id}`)} />
    </div>
  );
}

function Kpi({ label, value, hint }: { label: string; value: number; hint?: string }) {
  return (
    <div className="rounded-lg border border-line p-3">
      <p className="text-xs text-ink-muted">{label}</p>
      <p className={`mt-1 text-lg font-semibold tabular-nums ${value < 0 ? 'text-danger' : ''}`}>{fmtMoney(value)}</p>
      {hint && <p className="text-xs text-ink-muted">{hint}</p>}
    </div>
  );
}

/** Project cost ledger: budget vs committed, reconciliation with source documents, and the append-only entries. */
export function ProjectCostCard({ projectId }: { projectId: number }) {
  const s = useQuery({ queryKey: ['cost-summary', projectId], queryFn: () => ledgerApi.summary(projectId) });
  const [f, setF] = useState({ stage: '', sourceType: '', page: 1, pageSize: 20 });
  const params = { ...f, stage: f.stage || undefined, sourceType: f.sourceType || undefined };
  const e = useQuery({ queryKey: ['ledger', projectId, params], queryFn: () => ledgerApi.entries(projectId, params), placeholderData: keepPreviousData });
  const cols: Column<LedgerEntryDto>[] = [
    { key: 'date', header: 'Ngày', cell: r => fmtDate(r.entryDate) },
    { key: 'src', header: 'Chứng từ', cell: r => { const to = ledgerRoutes[r.sourceType]; const label = `${ledgerSource[r.sourceType] ?? r.sourceType} ${r.sourceNo ?? ''}`; return to ? <Link to={`${to}/${r.sourceId}`} onClick={ev => ev.stopPropagation()} className="text-primary hover:underline">{label}</Link> : label; } },
    { key: 'desc', header: 'Diễn giải', hideBelow: 'lg', cell: r => <span className="line-clamp-1">{r.description}{r.reversalOfId ? ' (bút toán đảo)' : ''}</span> },
    { key: 'partner', header: 'Đối tác', hideBelow: 'md', cell: r => r.partnerName ?? '—' },
    { key: 'stage', header: 'Giai đoạn', hideBelow: 'md', cell: r => `${ledgerCategory[r.category] ?? r.category} · ${ledgerStage[r.stage] ?? r.stage}` },
    { key: 'amt', header: 'Số tiền', align: 'right', cell: r => (
      <span className="inline-flex flex-col items-end">
        <span className={`whitespace-nowrap tabular-nums ${r.amount < 0 ? 'text-danger' : ''}`}>{fmtMoney(r.amount)}</span>
        {r.fxCurrencyCode && r.fxAmount != null && r.fxRate != null && (
          <span className="whitespace-nowrap text-xs text-ink-muted tabular-nums">{fmtFx(r.fxAmount)} {r.fxCurrencyCode} × {fmtFx(r.fxRate)}</span>
        )}
      </span>
    ) },
  ];
  return (
    <div className="space-y-4">
      <Card>
        <CardHeader title="Chi phí dự án" subtitle="Sổ cái chỉ ghi thêm; điều chỉnh bằng bút toán đảo. Số liệu chưa gồm VAT." />
        <CardBody>
          {s.error ? <ErrorState error={s.error} onRetry={() => s.refetch()} /> : !s.data ? <Skeleton className="h-24 w-full" /> : (
            <>
              <div className="grid gap-3 sm:grid-cols-2 xl:grid-cols-5">
                <Kpi label="Ngân sách (BOQ đã duyệt)" value={s.data.budgetAmount} />
                <Kpi label="Chi phí cam kết" value={s.data.committedCost} hint="PO + HĐ chi phí đã duyệt" />
                <Kpi label="Chi phí phát sinh" value={s.data.incurredCost} hint="Vật tư xuất dùng + chi phí thiết bị" />
                <Kpi label="Ngân sách còn lại" value={s.data.budgetRemaining} />
                <Kpi label="Doanh thu cam kết" value={s.data.committedRevenue} hint="HĐ chính đã duyệt" />
              </div>
              <div className="mt-4 grid gap-3 lg:grid-cols-2">
                <Reconcile ok={s.data.poReconciled} label="Đơn mua hàng" byDocument ledger={s.data.poCommittedLedger} docs={s.data.poCommittedDocuments} />
                <Reconcile ok={s.data.contractReconciled} label="Hợp đồng & phát sinh" byDocument ledger={s.data.contractCommittedLedger} docs={s.data.contractCommittedDocuments} />
                <Reconcile ok={s.data.stockReconciled} label="Vật tư xuất dùng" ledger={s.data.stockIncurredLedger} docs={s.data.stockIncurredDocuments} />
                <Reconcile ok={s.data.equipmentReconciled} label="Chi phí thiết bị" ledger={s.data.equipmentIncurredLedger} docs={s.data.equipmentIncurredDocuments} />
              </div>
              {s.data.budgetRemaining < 0 && <Alert tone="warning" className="mt-4">Chi phí cam kết vượt ngân sách {fmtMoney(-s.data.budgetRemaining)}.</Alert>}
              <p className="mt-3 text-xs text-ink-muted">Chi phí phát sinh gồm vật tư xuất dùng (theo giá bình quân kho) và chi phí vận hành thiết bị. Giai đoạn “Đã thanh toán” được ghi khi có thanh toán (giai đoạn triển khai sau).</p>
            </>)}
        </CardBody>
      </Card>
      <Card>
        <CardHeader title="Bút toán" />
        <div className="flex flex-col gap-3 border-b border-line p-4 sm:flex-row">
          <Select aria-label="Lọc giai đoạn" value={f.stage} onChange={ev => setF({ ...f, stage: ev.target.value, page: 1 })} className="sm:w-48">
            <option value="">Mọi giai đoạn</option>{Object.entries(ledgerStage).map(([k, v]) => <option key={k} value={k}>{v}</option>)}
          </Select>
          <Select aria-label="Lọc nguồn" value={f.sourceType} onChange={ev => setF({ ...f, sourceType: ev.target.value, page: 1 })} className="sm:w-48">
            <option value="">Mọi nguồn</option>{Object.entries(ledgerSource).map(([k, v]) => <option key={k} value={k}>{v}</option>)}
          </Select>
        </div>
        <DataTable caption="Bút toán sổ chi phí dự án" columns={cols} data={e.data} loading={e.isFetching} error={e.error} onRetry={() => e.refetch()} rowKey={r => r.id}
          onPage={p => setF({ ...f, page: p })} onPageSize={ps => setF({ ...f, pageSize: ps, page: 1 })}
          mobileCard={r => (
            <div className="flex justify-between gap-2">
              <div className="min-w-0"><p className="truncate font-medium">{ledgerSource[r.sourceType] ?? r.sourceType} {r.sourceNo}</p><p className="text-xs text-ink-muted">{fmtDate(r.entryDate)} · {ledgerStage[r.stage] ?? r.stage}</p></div>
              <span className={`tabular-nums ${r.amount < 0 ? 'text-danger' : ''}`}>{fmtMoney(r.amount)}</span>
            </div>
          )} />
      </Card>
    </div>
  );
}

/** byDocument: amounts are the documents' own figures (original currency for foreign-currency POs / contracts, V059), so no ₫ sign. */
function Reconcile({ ok, label, ledger, docs, byDocument }: { ok: boolean; label: string; ledger: number; docs: number; byDocument?: boolean }) {
  const fmt = byDocument ? fmtNumber : fmtMoney;
  return (
    <div className={`flex items-start gap-3 rounded-lg border p-3 ${ok ? 'border-success/30 bg-success-soft' : 'border-danger/30 bg-danger-soft'}`}>
      {ok ? <CheckCircle2 className="mt-0.5 h-5 w-5 shrink-0 text-success" aria-hidden /> : <TriangleAlert className="mt-0.5 h-5 w-5 shrink-0 text-danger" aria-hidden />}
      <div className="text-sm">
        <p className="font-medium">{label}: {ok ? 'sổ cam kết khớp chứng từ' : 'sổ cam kết KHÔNG khớp chứng từ'}</p>
        <p className="text-ink-muted">Sổ cái <span className="tabular-nums">{fmt(ledger)}</span> · Chứng từ <span className="tabular-nums">{fmt(docs)}</span></p>
        {byDocument && <p className="text-xs text-ink-muted">So theo số tiền trên chứng từ (nguyên tệ với chứng từ ngoại tệ).</p>}
      </div>
    </div>
  );
}
