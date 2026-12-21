/**
 * Q5 (Đợt 2): POST /api/estimates needs a cost summary template the company declared (ESTIMATE_CALC_TEMPLATE_REQUIRED otherwise).
 * E2E scripts share one template of their own (rates are passed per estimate – test figures, not legal rates), found by code or
 * created and activated once. `api(token, method, url, body)` is the calling script's JSON helper (returns `data`).
 */
const CODE = 'E2E-THKP-01';
async function calcTemplateId(api, token) {
  const found = ((await api(token, 'GET', `/api/est-calc-templates?search=${CODE}&pageSize=50`))?.items ?? [])
    .filter(x => x.templateCode === CODE && x.status === 'ACTIVE').sort((a, b) => b.versionNo - a.versionNo)[0];
  if (found) return found.id;
  const t = await api(token, 'POST', '/api/est-calc-templates', { templateCode: CODE, templateName: 'Tổng hợp kinh phí (E2E)', lines: [
    { lineCode: 'TT', lineName: 'Chi phí trực tiếp', formula: 'T' },
    { lineCode: 'C', lineName: 'Chi phí chung', formula: 'TT * RATE / 100' },
    { lineCode: 'TL', lineName: 'Thu nhập chịu thuế tính trước', formula: '(TT + C) * RATE / 100' },
    { lineCode: 'G', lineName: 'Giá trị trước thuế', formula: 'TT + C + TL' },
    { lineCode: 'GTGT', lineName: 'Thuế GTGT', formula: 'G * RATE / 100' },
    { lineCode: 'GXD', lineName: 'Tổng giá trị sau thuế', formula: 'G + GTGT' },
  ] });
  return (await api(token, 'POST', `/api/est-calc-templates/${t.id}/activate`, { rowVersion: t.rowVersion })).id;
}

/** Body of POST /api/estimates on the E2E template with the given overhead / profit / VAT %. */
async function estimateBody(api, token, boqId, estimateType, overheadPct, profitPct, vatPct) {
  return { boqId, estimateType, overheadPct: 0, profitPct: 0, vatPct: 0, calcTemplateId: await calcTemplateId(api, token),
    rates: { C: overheadPct, TL: profitPct, GTGT: vatPct } };
}

module.exports = { calcTemplateId, estimateBody };
