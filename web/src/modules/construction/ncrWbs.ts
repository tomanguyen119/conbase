// BAD-019: an NCR carries a WBS item of the project (optional). Raised from an inspection, it defaults to the inspection's WBS (the server does the same
// when none is sent). An open NCR with a WBS is weighed by the quality → acceptance rule of the project (OFF / WARN / BLOCK).
import type { InspectionDto, NcrDto, WbsItemDto } from '../../types/operations';

/** WBS items an NCR can be put on: those in use (any level – an NCR on a parent covers the acceptances of its children). */
export const ncrWbsOptions = (items: WbsItemDto[]) => items.filter(w => w.status === 'ACTIVE');

/** The WBS preselected in the NCR form: the inspection's, if any. */
export const ncrDefaultWbs = (inspection?: Pick<InspectionDto, 'wbsItemId'>) => (inspection?.wbsItemId ? String(inspection.wbsItemId) : '');

/** Label of the NCR's WBS in the list (null when it has none). */
export const ncrWbsLabel = (n: Pick<NcrDto, 'wbsCode'>) => (n.wbsCode ? `WBS ${n.wbsCode}` : null);
