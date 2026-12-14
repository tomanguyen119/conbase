import type { TemplateMapping, TemplateMappingOverride } from '../../types/studio';

/** Select value of a mapping: IGNORE · NONE · CALCULATION · M:CODE · D:CODE[:BUCKET] */
export function mappingValue(m: Pick<TemplateMapping, 'target' | 'code' | 'bucket'>): string {
  if (m.target === 'MEASURE') return `M:${m.code}`;
  if (m.target === 'DIMENSION') return m.bucket ? `D:${m.code}:${m.bucket}` : `D:${m.code}`;
  return m.target;
}
export function parseMappingValue(blockId: string, column: number, v: string): TemplateMappingOverride {
  const [t, code, bucket] = v.split(':');
  if (t === 'M') return { blockId, column, target: 'MEASURE', code };
  if (t === 'D') return { blockId, column, target: 'DIMENSION', code, bucket: bucket ?? null };
  return { blockId, column, target: t as TemplateMappingOverride['target'] };
}
