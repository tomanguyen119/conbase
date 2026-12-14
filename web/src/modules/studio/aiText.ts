import type { AiLineage } from '../../types/studio';

/** One line of “where the number comes from”, built by the server from the semantic model (never by the AI). */
export function lineageText(l: AiLineage): string {
  if (l.kind === 'CALCULATION' || (l.expression && !l.source)) return `Công thức: ${l.expression ?? ''}`;
  const agg = l.aggregate ? `${l.aggregate} ` : '';
  return `${agg}${l.field ?? ''} – nguồn “${l.source ?? '?'}”${l.version ? ` · phiên bản ${l.version}` : ''}`;
}
