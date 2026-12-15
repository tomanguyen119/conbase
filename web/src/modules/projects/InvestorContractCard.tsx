import { useMemo, useState } from 'react';
import { Link } from 'react-router-dom';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { FilePlus2, Link2, Unlink } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, Field, Select, toast } from '../../design-system';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { ContractFormDialog, type ContractPreset } from '../../pages/contracts/ContractPages';
import { useCan } from '../../hooks/usePermission';
import { projectApi } from '../../services/api';
import { contractApi } from '../../services/procurementApi';
import type { ProjectDetail } from '../../types/api';
import { P } from '../../types/permissions';
import { fmtDate, fmtMoney } from '../../utils/format';
import { contractStatus } from '../../utils/labels';

const REVENUE_TYPES = ['INVESTOR', 'MAIN_CONTRACTOR'];
const typeLabel: Record<string, string> = { INVESTOR: 'HĐ với chủ đầu tư', MAIN_CONTRACTOR: 'HĐ với tổng thầu' };

/** The party a revenue contract of this project must be signed with (same rule as the server). */
export function expectedPartnerId(p: Pick<ProjectDetail, 'investorPartnerId' | 'mainContractorPartnerId'>, contractType: string) {
  return contractType === 'INVESTOR' ? p.investorPartnerId : p.mainContractorPartnerId ?? p.investorPartnerId;
}

/**
 * "Hợp đồng chủ đầu tư" of a project: which revenue contract is the project's contract with the investor (or the main contractor).
 * The project's contract value follows the chosen contract. Choosing, changing and clearing are checked again on the server.
 */
export function InvestorContractCard({ p }: { p: ProjectDetail }) {
  const qc = useQueryClient();
  const canView = useCan(P.ctr.view);
  const canLink = useCan(P.prj.update) && canView;
  const canCreate = useCan(P.ctr.manage);
  const open = ['PLANNING', 'ACTIVE'].includes(p.status);
  const editable = !['CLOSED', 'CANCELLED'].includes(p.status);
  const [choice, setChoice] = useState('');
  const [changing, setChanging] = useState(false);
  const [busy, setBusy] = useState(false);
  const [confirmUnlink, setConfirmUnlink] = useState(false);
  const [creating, setCreating] = useState(false);
  const linked = p.investorContract;

  const contracts = useQuery({
    queryKey: ['contracts', { projectId: p.id, direction: 'REVENUE' }],
    queryFn: () => contractApi.list({ projectId: p.id, direction: 'REVENUE', pageSize: 100 }),
    enabled: canView && (!linked || changing),
  });
  const candidates = (contracts.data?.items ?? []).filter(c =>
    REVENUE_TYPES.includes(c.contractType) && c.status !== 'CANCELLED' && c.id !== linked?.id && c.partnerId === expectedPartnerId(p, c.contractType));

  const mainFirst = !!p.mainContractorPartnerId;
  const types = useMemo(() => (mainFirst ? ['MAIN_CONTRACTOR', 'INVESTOR'] : ['INVESTOR', 'MAIN_CONTRACTOR']), [mainFirst]);
  const preset = useMemo<ContractPreset>(() => ({
    projectLabel: `${p.projectCode} – ${p.projectName}`,
    partnerId: mainFirst ? p.mainContractorPartnerId! : p.investorPartnerId,
    partnerLabel: mainFirst ? p.mainContractorName ?? undefined : p.investorName,
    contractName: `Hợp đồng thi công ${p.projectName}`,
    originalValue: p.contractValue > 0 ? p.contractValue : null,
  }), [p.projectCode, p.projectName, mainFirst, p.mainContractorPartnerId, p.mainContractorName, p.investorPartnerId, p.investorName, p.contractValue]);

  const refresh = (d: ProjectDetail) => { qc.setQueryData(['project', p.id], d); qc.invalidateQueries({ queryKey: ['projects'] }); };
  const save = async (contractId: number | null) => {
    setBusy(true);
    try {
      refresh(await projectApi.setInvestorContract(p.id, contractId));
      toast.success(contractId ? 'Đã chọn hợp đồng chủ đầu tư; giá trị hợp đồng của dự án lấy theo hợp đồng này.' : 'Đã bỏ liên kết hợp đồng chủ đầu tư.');
      setChanging(false); setChoice('');
    } catch (e) { toast.error(e); } finally { setBusy(false); }
  };

  return (
    <Card role="region" aria-label="Hợp đồng chủ đầu tư">
      <CardHeader title="Hợp đồng chủ đầu tư" subtitle="Giá trị hợp đồng của dự án lấy theo hợp đồng này (gồm phát sinh đã duyệt)." />
      <CardBody className="space-y-3">
        {linked ? (
          <dl className="space-y-1 text-sm">
            <div className="flex flex-wrap items-center gap-2">
              <dt className="sr-only">Số hợp đồng</dt>
              <dd>{canView ? <Link className="font-semibold text-primary hover:underline" to={`/contracts/${linked.id}`}>{linked.contractNo}</Link> : <span className="font-semibold">{linked.contractNo}</span>}</dd>
              <dd><Badge tone={contractStatus[linked.status]?.tone}>{contractStatus[linked.status]?.label ?? linked.status}</Badge></dd>
            </div>
            <dd className="text-ink">{linked.contractName}</dd>
            <dd className="text-ink-muted">{typeLabel[linked.contractType] ?? linked.contractType} · {linked.partnerName}{linked.signedDate ? ` · ký ${fmtDate(linked.signedDate)}` : ''}</dd>
            <dd className="font-medium tabular-nums">{fmtMoney(linked.currentValue, p.currencyCode)}</dd>
          </dl>
        ) : (
          <Alert tone="warning">Chưa chọn hợp đồng chủ đầu tư – giá trị hợp đồng của dự án đang là số nhập tay.</Alert>
        )}

        {canLink && editable && (!linked || changing) && (
          contracts.isLoading ? <p className="text-sm text-ink-muted">Đang tải hợp đồng…</p> : candidates.length > 0 ? (
            <div className="flex flex-wrap items-end gap-2">
              <Field label={linked ? 'Đổi sang hợp đồng' : 'Chọn hợp đồng của dự án'} className="min-w-[12rem] flex-1">
                <Select value={choice} onChange={e => setChoice(e.target.value)}>
                  <option value="">— Chọn —</option>
                  {candidates.map(c => <option key={c.id} value={c.id}>{c.contractNo} · {c.partnerName} · {fmtMoney(c.currentValue, c.currencyCode)}</option>)}
                </Select>
              </Field>
              <Button icon={<Link2 className="h-4 w-4" />} disabled={!choice} loading={busy} onClick={() => save(Number(choice))}>Chọn</Button>
              {changing && <Button variant="ghost" onClick={() => { setChanging(false); setChoice(''); }}>Hủy</Button>}
            </div>
          ) : (
            <p className="text-sm text-ink-muted">
              {linked ? 'Không còn hợp đồng doanh thu nào khác ký với chủ đầu tư/tổng thầu của dự án.' : 'Dự án chưa có hợp đồng doanh thu ký với chủ đầu tư/tổng thầu.'}
            </p>
          )
        )}

        <div className="flex flex-wrap gap-2">
          {canCreate && open && !linked && <Button variant="secondary" size="sm" icon={<FilePlus2 className="h-4 w-4" />} onClick={() => setCreating(true)}>Lập HĐ chủ đầu tư</Button>}
          {canLink && editable && linked && !changing && <Button variant="secondary" size="sm" icon={<Link2 className="h-4 w-4" />} onClick={() => setChanging(true)}>Đổi hợp đồng</Button>}
          {canLink && editable && linked && <Button variant="ghost" size="sm" icon={<Unlink className="h-4 w-4" />} onClick={() => setConfirmUnlink(true)}>Bỏ liên kết</Button>}
        </div>
      </CardBody>
      <ConfirmDialog open={confirmUnlink} onClose={() => setConfirmUnlink(false)} title="Bỏ liên kết hợp đồng chủ đầu tư"
        message={`Dự án giữ giá trị hiện tại (${fmtMoney(p.contractValue, p.currencyCode)}) và không còn cập nhật theo hợp đồng ${linked?.contractNo ?? ''}.`}
        confirmLabel="Bỏ liên kết" onConfirm={async () => { await save(null); setConfirmUnlink(false); }} />
      {canCreate && <ContractFormDialog open={creating} onClose={() => setCreating(false)} projectId={p.id} types={types} preset={preset}
        onSaved={() => { qc.invalidateQueries({ queryKey: ['project', p.id] }); qc.invalidateQueries({ queryKey: ['contracts'] }); }} />}
    </Card>
  );
}
