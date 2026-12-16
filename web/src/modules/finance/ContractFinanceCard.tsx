import { useLayoutEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { useQuery } from '@tanstack/react-query';
import { FileCheck2, FileSignature, HandCoins, Printer, RefreshCw, Scale, Send } from 'lucide-react';
import { Alert, Button, Card, CardBody, CardHeader, EmptyState, ErrorState, Field, Input, Modal, PageLoader, Textarea } from '../../design-system';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { LabelBadge } from '../../components/StatusBadge';
import { useCan } from '../../hooks/usePermission';
import { ApprovalCard, today } from '../purchasing/shared';
import { Figures, Money } from './shared';
import { useFinAction } from './hooks';
import { claimApi, payableApi, receivableApi, settlementApi } from '../../services/financeApi';
import type { ContractDetail } from '../../types/procurement';
import { P } from '../../types/permissions';
import { fmtDate, parseNumber } from '../../utils/format';
import { LiquidationDialog } from '../../pages/finance/LiquidationPages';
import { claimStatus, payableStatus, receivableStatus, settlementStatus } from '../../utils/labels';

function AdvanceDialog({ c, open, onClose }: { c: ContractDetail; open: boolean; onClose: () => void }) {
  const max = Math.round(c.currentValue * c.advancePercent / 100);
  const a = useFinAction(onClose);
  const [f, setF] = useState({ amount: '', due: '', desc: '' });
  useLayoutEffect(() => { if (open) { setF({ amount: String(max), due: today(), desc: '' }); a.setErr(undefined); } }, [open]); // eslint-disable-line react-hooks/exhaustive-deps
  const submit = () => {
    const v = parseNumber(f.amount);
    if (v == null || v <= 0 || v > max) return a.setErr(`Tạm ứng phải > 0 và không vượt ${c.advancePercent}% giá trị hợp đồng.`);
    void a.run(() => settlementApi.advance(c.id, { amount: v, dueDate: f.due || null, description: f.desc.trim() || null }),
      c.direction === 'COST' ? 'Đã tạo công nợ tạm ứng phải trả.' : 'Đã tạo công nợ tạm ứng phải thu.');
  };
  return (
    <Modal open={open} onClose={onClose} size="sm" title="Tạm ứng hợp đồng" description="Mỗi hợp đồng tạm ứng một lần; số đã tạm ứng được thu hồi dần qua các hồ sơ thanh toán."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={a.busy} onClick={submit}>Tạo công nợ tạm ứng</Button></>}>
      {a.err && <Alert tone="danger" className="mb-3">{a.err}</Alert>}
      <div className="space-y-4">
        <Field label="Số tiền" required hint={`Tối đa ${new Intl.NumberFormat('vi-VN').format(max)} (${c.advancePercent}%)`}><Input inputMode="decimal" value={f.amount} onChange={e => setF({ ...f, amount: e.target.value })} /></Field>
        <Field label="Hạn thanh toán"><Input type="date" value={f.due} onChange={e => setF({ ...f, due: e.target.value })} /></Field>
        <Field label="Diễn giải"><Textarea value={f.desc} onChange={e => setF({ ...f, desc: e.target.value })} /></Field>
      </div>
    </Modal>
  );
}

interface DebtRow { id: number; no: string; sourceType: string; description: string; openAmount: number; status: string }

/** Contract tab: advance, payment claims, debts and the final settlement / liquidation of the contract. */
export function ContractFinanceCard({ c }: { c: ContractDetail }) {
  const cost = c.direction === 'COST';
  const canClaims = useCan(P.acp.claimView);
  const canDebts = useCan(cost ? P.fin.payableView : P.fin.receivableView);
  const canAdvance = useCan(cost ? P.fin.payableManage : P.fin.receivableManage);
  const canSettle = useCan(P.ctr.manage);
  const claims = useQuery({ queryKey: ['claims', 'contract', c.id], enabled: canClaims, queryFn: () => claimApi.list({ contractId: c.id, pageSize: 100 }) });
  const debts = useQuery({ queryKey: [cost ? 'payables' : 'receivables', 'contract', c.id], enabled: canDebts,
    queryFn: async (): Promise<DebtRow[]> => cost
      ? (await payableApi.list({ contractId: c.id, pageSize: 100 })).items.map(d => ({ id: d.id, no: d.payableNo, sourceType: d.sourceType, description: d.description, openAmount: d.openAmount, status: d.status }))
      : (await receivableApi.list({ contractId: c.id, pageSize: 100 })).items.map(d => ({ id: d.id, no: d.receivableNo, sourceType: d.sourceType, description: d.description, openAmount: d.openAmount, status: d.status })) });
  const settlement = useQuery({ queryKey: ['settlement', c.id], queryFn: () => settlementApi.byContract(c.id) });
  const [dlg, setDlg] = useState<null | 'advance' | 'prepare' | 'submit' | 'liquidation'>(null);
  const act = useFinAction();
  const s = settlement.data;
  const hasAdvance = (debts.data ?? []).some(d => d.sourceType === 'ADVANCE' && d.status !== 'CANCELLED');
  return (
    <div className="grid grid-cols-1 gap-4 xl:grid-cols-2">
      <div className="space-y-4">
        {act.err && <Alert tone="danger">{act.err}</Alert>}
        <Card>
          <CardHeader title="Hồ sơ thanh toán" actions={<div className="flex flex-wrap gap-2">
            {canClaims && canDebts && <Link to={`/contracts/${c.id}/reconciliation`} className="inline-flex items-center gap-1.5 rounded-lg border border-line px-3 py-1.5 text-sm font-medium text-primary hover:bg-surface-muted">
              <Scale className="h-4 w-4" aria-hidden />Đối chiếu HĐ – nghiệm thu – hóa đơn</Link>}
            {canAdvance && c.status === 'ACTIVE' && c.advancePercent > 0 && !hasAdvance &&
            <Button size="sm" variant="secondary" icon={<HandCoins className="h-4 w-4" />} onClick={() => setDlg('advance')}>Tạm ứng</Button>}</div>} />
          {!canClaims ? <EmptyState title="Bạn không có quyền xem hồ sơ thanh toán" /> : claims.isLoading ? <PageLoader /> : (claims.data?.items ?? []).length === 0 ? <EmptyState title="Chưa có hồ sơ thanh toán" /> : (
            <ul className="divide-y divide-line">{claims.data!.items.map(x => (
              <li key={x.id} className="flex items-center justify-between gap-2 px-4 py-2 text-sm">
                <span><Link to={`/payment-claims/${x.id}`} className="font-medium text-primary hover:underline">{x.claimNo}</Link> · đợt {x.periodNo} · {fmtDate(x.claimDate)}</span>
                <span className="flex items-center gap-2"><Money v={x.certifiedAmount ?? x.netAmount} /><LabelBadge map={claimStatus} status={x.status} /></span>
              </li>))}</ul>)}
        </Card>
        {canDebts && (
          <Card><CardHeader title={cost ? 'Công nợ phải trả' : 'Công nợ phải thu'} />
            {debts.isLoading ? <PageLoader /> : (debts.data ?? []).length === 0 ? <EmptyState title="Chưa phát sinh công nợ" /> : (
              <ul className="divide-y divide-line">{debts.data!.map(d => {
                const no = d.no;
                return (
                  <li key={d.id} className="flex items-center justify-between gap-2 px-4 py-2 text-sm">
                    <span><Link to={`/${cost ? 'payables' : 'receivables'}/${d.id}`} className="font-medium text-primary hover:underline">{no}</Link> · {d.description}</span>
                    <span className="flex items-center gap-2">còn <Money v={d.openAmount} /><LabelBadge map={cost ? payableStatus : receivableStatus} status={d.status} /></span>
                  </li>);
              })}</ul>)}
          </Card>)}
      </div>
      <div className="space-y-4">
        <Card>
          <CardHeader title="Quyết toán & thanh lý" actions={canSettle && (!s || s.status === 'DRAFT') && ['ACTIVE', 'COMPLETED'].includes(c.status) && <div className="flex gap-2">
            <Button size="sm" variant="secondary" icon={s ? <RefreshCw className="h-4 w-4" /> : <FileCheck2 className="h-4 w-4" />} onClick={() => setDlg('prepare')}>{s ? 'Cập nhật số liệu' : 'Lập quyết toán'}</Button>
            {s && <Button size="sm" icon={<Send className="h-4 w-4" />} onClick={() => setDlg('submit')}>Trình duyệt</Button>}</div>} />
          <CardBody>
            {settlement.isLoading ? <PageLoader /> : settlement.error ? <ErrorState error={settlement.error} onRetry={() => settlement.refetch()} /> : !s ? (
              <p className="text-sm text-ink-muted">Quyết toán lập khi mọi biên bản nghiệm thu đã vào hồ sơ thanh toán, các hồ sơ đã thanh toán đủ, tạm ứng đã thu hồi hết và không còn phát sinh chờ duyệt.</p>
            ) : (
              <>
                <div className="mb-3 flex items-center justify-between"><span className="text-sm text-ink-muted">Ngày {fmtDate(s.settlementDate)}</span><LabelBadge map={settlementStatus} status={s.status} dot /></div>
                <Figures rows={[
                  { label: 'Giá trị hợp đồng gốc', value: s.contractValue },
                  { label: 'Phát sinh đã duyệt', value: s.variationValue },
                  { label: 'Giá trị nghiệm thu (quyết toán)', value: s.acceptedValue, strong: true },
                  { label: cost ? 'Đã thanh toán' : 'Đã thu', value: s.paidValue },
                  { label: 'Giữ lại bảo hành', value: s.retentionValue },
                ]} />
                <div className="mt-3 flex flex-wrap gap-2">
                  {canSettle && <Button size="sm" variant="secondary" icon={<FileSignature className="h-4 w-4" />} onClick={() => setDlg('liquidation')}>Biên bản thanh lý</Button>}
                  <Button size="sm" variant="secondary" icon={<Printer className="h-4 w-4" />} onClick={() => window.open(`/print/settlements/${s.id}/liquidation`, '_blank', 'noopener')}>In biên bản thanh lý</Button>
                </div>
                {s.status === 'APPROVED' && <Alert tone="success" className="mt-3">Hợp đồng đã thanh lý. Sổ cam kết được điều chỉnh về giá trị quyết toán.
                  {s.retentionDebtId && <> Khoản giữ lại: <Link to={`/${cost ? 'payables' : 'receivables'}/${s.retentionDebtId}`} className="font-medium text-primary hover:underline">{s.retentionDebtNo}</Link> (đến hạn sau bảo hành).</>}</Alert>}
              </>)}
          </CardBody>
        </Card>
        {s?.workflowInstanceId && <ApprovalCard type="FINAL_SETTLEMENT" id={s.id} title="Phê duyệt quyết toán" />}
      </div>
      <AdvanceDialog c={c} open={dlg === 'advance'} onClose={() => setDlg(null)} />
      {s && <LiquidationDialog settlementId={s.id} open={dlg === 'liquidation'} onClose={() => setDlg(null)} />}
      <ConfirmDialog open={dlg === 'prepare'} title={s ? 'Cập nhật số liệu quyết toán' : 'Lập quyết toán hợp đồng'} confirmLabel={s ? 'Cập nhật' : 'Lập'} onClose={() => setDlg(null)}
        message="Số liệu được lấy từ biên bản nghiệm thu, hồ sơ thanh toán và công nợ đã ghi nhận – không nhập tay."
        onConfirm={() => settlementApi.prepare(c.id, { settlementDate: null, note: null }).then(() => act.run(async () => null, 'Đã cập nhật quyết toán.'))} />
      <ConfirmDialog open={dlg === 'submit' && !!s} title="Trình duyệt quyết toán" confirmLabel="Trình duyệt" onClose={() => setDlg(null)}
        message="Khi được duyệt: hợp đồng chuyển sang Đã thanh lý, sổ cam kết điều chỉnh về giá trị nghiệm thu, khoản giữ lại thành công nợ đến hạn sau bảo hành."
        onConfirm={() => settlementApi.submit(s!.id).then(() => act.run(async () => null, 'Đã trình duyệt quyết toán.'))} />
    </div>
  );
}
