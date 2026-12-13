/**
 * Screen review G4: a party as the finance screens label it, "code - legal name (trade name)", never an id
 * fragment. A blank trade name is no trade name, so the label never ends in empty brackets.
 */
export interface FinancePartyName {
  readonly code: string
  readonly legalName: string
  readonly tradeName: string | null
}

export function financePartyLabel({ code, legalName, tradeName }: FinancePartyName): string {
  return tradeName === null || tradeName.trim() === '' ? `${code} - ${legalName}` : `${code} - ${legalName} (${tradeName})`
}
