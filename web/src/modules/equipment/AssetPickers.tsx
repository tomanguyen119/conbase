import { useQuery } from '@tanstack/react-query';
import { Select } from '../../design-system';
import { useCan } from '../../hooks/usePermission';
import { contractApi } from '../../services/procurementApi';
import { warehouseApi } from '../../services/operationsApi';
import { P } from '../../types/permissions';
import { contractTypeFor } from './assets';

/** Active warehouses (company and site). Needs the stock-view right to list them; without it the select stays empty with a hint. */
export function useActiveWarehouses(enabled = true) {
  const can = useCan(P.inv.stockView);
  const q = useQuery({ queryKey: ['warehouses', 'active-all'], enabled: enabled && can, staleTime: 60_000,
    queryFn: () => warehouseApi.list({ status: 'ACTIVE', pageSize: 200, sort: 'warehouseCode' }) });
  return { can, items: q.data?.items ?? [], loading: q.isLoading && can };
}

export function WarehouseSelect({ value, onChange, exclude, placeholder = '— Không chọn —', invalid, id, ...rest }: {
  value: string; onChange: (v: string) => void; exclude?: number | null; placeholder?: string; invalid?: boolean; id?: string; 'aria-label'?: string; 'aria-describedby'?: string;
}) {
  const w = useActiveWarehouses();
  return (
    <Select id={id} value={value} invalid={invalid} onChange={e => onChange(e.target.value)} disabled={!w.can} {...rest}>
      <option value="">{w.can ? placeholder : 'Cần quyền xem kho để chọn'}</option>
      {w.items.filter(x => x.id !== exclude).map(x => <option key={x.id} value={x.id}>{x.warehouseCode} – {x.warehouseName}{x.projectCode ? ` (${x.projectCode})` : ''}</option>)}
    </Select>
  );
}

/**
 * Contract an asset belongs to: a supply contract (purchase) for an owned asset, an equipment-rental contract with the same lessor otherwise.
 * Cancelled contracts are left out (the server refuses them too).
 */
export function AssetContractSelect({ ownershipType, partnerId, value, onChange, invalid, id, ...rest }: {
  ownershipType: string; partnerId: number | null; value: string; onChange: (v: string) => void; invalid?: boolean; id?: string; 'aria-describedby'?: string;
}) {
  const can = useCan(P.ctr.view);
  const type = contractTypeFor(ownershipType);
  const needsPartner = ownershipType !== 'OWNED';
  const q = useQuery({ queryKey: ['contracts', 'for-asset', type, partnerId], enabled: can && (!needsPartner || !!partnerId), staleTime: 30_000,
    queryFn: () => contractApi.list({ contractType: type, partnerId: needsPartner ? partnerId ?? undefined : undefined, pageSize: 100, sort: 'contractNo' }) });
  const items = (q.data?.items ?? []).filter(c => c.status !== 'CANCELLED');
  const empty = !can ? 'Cần quyền xem hợp đồng để chọn' : needsPartner && !partnerId ? 'Chọn bên cho thuê trước' : '— Không gắn hợp đồng —';
  return (
    <Select id={id} value={value} invalid={invalid} onChange={e => onChange(e.target.value)} disabled={!can || (needsPartner && !partnerId)} {...rest}>
      <option value="">{empty}</option>
      {items.map(c => <option key={c.id} value={c.id}>{c.contractNo} – {c.contractName} · {c.partnerName}</option>)}
    </Select>
  );
}
