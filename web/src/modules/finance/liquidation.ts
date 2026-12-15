import type { LiquidationDto } from '../../types/finance';

const roleOf: Record<string, [string, string]> = {
  // contract type → (party A role, party B role)
  INVESTOR: ['Chủ đầu tư', 'Nhà thầu'],
  MAIN_CONTRACTOR: ['Tổng thầu', 'Nhà thầu'],
  SUBCONTRACT: ['Nhà thầu chính', 'Nhà thầu phụ'],
  SUPPLY: ['Bên mua', 'Bên bán'],
  SERVICE: ['Bên thuê dịch vụ', 'Bên cung cấp dịch vụ'],
  EQUIPMENT_RENTAL: ['Bên thuê', 'Bên cho thuê'],
};

/**
 * Who is party A / B on the minutes. Party A orders the work: the investor (partner) for a revenue contract, the company for a cost contract.
 * Labels follow the contract type; unknown types fall back to the generic "Bên giao / Bên nhận".
 */
export function liquidationParties(d: Pick<LiquidationDto, 'contractType' | 'companyIsPartyA'>) {
  const [a, b] = roleOf[d.contractType] ?? ['Bên giao', 'Bên nhận'];
  return { partyALabel: a, partyBLabel: b, companySide: d.companyIsPartyA ? `Bên A – ${a}` : `Bên B – ${b}`, partnerSide: d.companyIsPartyA ? `Bên B – ${b}` : `Bên A – ${a}` };
}
