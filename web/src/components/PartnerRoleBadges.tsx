import { Badge } from '../design-system';
import type { PartnerListItem } from '../types/api';
import { partnerRoles } from '../utils/labels';

export const PartnerRoleBadges = ({ p }: { p: Pick<PartnerListItem, 'isCustomer' | 'isInvestor' | 'isSupplier' | 'isSubcontractor' | 'isCompetitor'> }) => (
  <div className="flex flex-wrap gap-1">{partnerRoles.filter(r => p[r.key]).map(r => <Badge key={r.key} tone={r.role === 'COMPETITOR' ? 'warning' : 'primary'}>{r.label}</Badge>)}</div>
);
