import type { FiscalPeriodDto } from '../types/platform';

/** Which actions the sequence rule allows (the API enforces the same): close in order, reopen the latest closed one only. */
export function periodActions(periods: FiscalPeriodDto[]) {
  const sorted = [...periods].sort((a, b) => a.startDate.localeCompare(b.startDate));
  const firstOpen = sorted.find(p => !p.isClosed);
  const lastClosed = [...sorted].reverse().find(p => p.isClosed);
  return { canClose: (p: FiscalPeriodDto) => p.id === firstOpen?.id, canReopen: (p: FiscalPeriodDto) => p.id === lastClosed?.id };
}
