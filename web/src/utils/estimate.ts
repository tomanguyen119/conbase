/** Same formula as EstimateService.EstimateTotal (the server is authoritative; this is only a preview). */
export function estimateTotal(direct: number, overheadPct: number, profitPct: number, vatPct: number): number {
  const overhead = direct * overheadPct / 100;
  const profit = (direct + overhead) * profitPct / 100;
  return Math.round((direct + overhead + profit) * (1 + vatPct / 100) * 10_000) / 10_000;
}
