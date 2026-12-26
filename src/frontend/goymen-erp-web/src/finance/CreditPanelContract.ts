/**
 * F018 plan §L3 — the wire shape of the Cari card's Finance panel (`GET /finance/party-credit-panel/…`; FNS-D27 (2),
 * FNS-D31 (4), FNS-D58), decoded strictly like ./CollateralContract.ts: exact member sets, the verified shell company,
 * the asked party and account, decimals as TEXT. An answer that does not decode is never shown as data.
 *
 * Source: `PartyCreditPanelV1.cs` (Finance.Contracts). The wire is camelCase; the figure state is its enum name; a
 * `DateOnly` is `YYYY-MM-DD`.
 *
 * Every figure is the server's, per currency, never added across currencies and never recomputed here:
 * - `Available`: the amounts are complete (an empty list is a recorded zero), no reason.
 * - `Unavailable` ("hesaplanamadı"), `NotSet` (only the credit limit: no approved limit) or `Withheld` (the caller may
 *   not read it): no amount, a stable reason code.
 * - `pendingCashReceipts` (2A): what the account's cash receipts still waiting for their second person would have given;
 *   the server already left it out of the limit calculation. Shown as information, never subtracted here.
 * The gross risk and the limit headroom are not in this answer (they are the Sales risk calculator's).
 */

import { isBoundUuid, type Decoded } from './contract'
import { isDateOnly } from './dateOnly'
import { isNonNegativeDecimalText } from './decimalText'

export type CreditPanelFigureState = 'Available' | 'Unavailable' | 'NotSet' | 'Withheld'

export interface CreditPanelAmount {
  readonly currencyId: string
  readonly amount: string
}

export type CreditPanelFigure =
  | { readonly state: 'Available'; readonly amounts: readonly CreditPanelAmount[]; readonly reasonCode: null }
  | { readonly state: 'Unavailable' | 'NotSet' | 'Withheld'; readonly amounts: readonly []; readonly reasonCode: string }

export const CREDIT_PANEL_FIGURES = [
  'creditLimit',
  'openReceivables',
  'heldCollateral',
  'weightedCollateral',
  'collateralUtilization',
  'documentaryRisk',
  // 2A: onay bekleyen kasa tahsilatı; limit hesabına girmez.
  'pendingCashReceipts',
] as const

export type CreditPanelFigureName = (typeof CREDIT_PANEL_FIGURES)[number]

/**
 * Peşin müşteri kuralı: the account's working terms ("çalışma şekli") beside its limit.
 * `Available`: `NotSelected` (no default — never shown as Vadeli), `Credit` (Vadeli) or `Cash` (Peşin) with the account's
 * working terms revision. `Withheld`: no value, a reason code.
 */
export type CreditPanelWorkingTermsValue = 'NotSelected' | 'Credit' | 'Cash'

export type CreditPanelWorkingTerms =
  | { readonly state: 'Available'; readonly terms: CreditPanelWorkingTermsValue; readonly revision: string; readonly reasonCode: null }
  | { readonly state: 'Withheld'; readonly terms: null; readonly revision: null; readonly reasonCode: string }

export type CreditPanelView = {
  readonly companyId: string
  readonly partyId: string
  readonly companyAccountId: string
  readonly asOf: string
  readonly workingTerms: CreditPanelWorkingTerms
} & { readonly [K in CreditPanelFigureName]: CreditPanelFigure }

const FAIL = { ok: false } as const

// Birleşim (A2 sırası): …, documentaryRisk, workingTerms, pendingCashReceipts — PartyCreditPanelView ve OpenAPI ile aynı.
export const CREDIT_PANEL_VIEW_FIELDS = [
  'companyId', 'partyId', 'companyAccountId', 'asOf', 'creditLimit', 'openReceivables', 'heldCollateral',
  'weightedCollateral', 'collateralUtilization', 'documentaryRisk', 'workingTerms', 'pendingCashReceipts',
] as const satisfies readonly ('companyId' | 'partyId' | 'companyAccountId' | 'asOf' | 'workingTerms' | CreditPanelFigureName)[]
const VIEW_FIELDS = CREDIT_PANEL_VIEW_FIELDS
const WORKING_TERMS_FIELDS = ['state', 'terms', 'revision', 'reasonCode'] as const
const WORKING_TERMS_VALUES: readonly string[] = ['NotSelected', 'Credit', 'Cash']
const REVISION = /^(0|[1-9]\d*)$/
const FIGURE_FIELDS = ['state', 'amounts', 'reasonCode'] as const
const AMOUNT_FIELDS = ['currencyId', 'amount'] as const
const NOT_AVAILABLE_STATES: readonly string[] = ['Unavailable', 'NotSet', 'Withheld']

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value)
}

function hasExactKeys(value: Record<string, unknown>, keys: readonly string[]): boolean {
  const own = Object.keys(value)
  return own.length === keys.length && keys.every((key) => Object.prototype.hasOwnProperty.call(value, key))
}

/** Only the credit limit can be "not set"; every other figure is either answered, unavailable or withheld. */
function decodeFigure(value: unknown, mayBeNotSet: boolean): CreditPanelFigure | null {
  if (!isRecord(value) || !hasExactKeys(value, FIGURE_FIELDS)) return null
  const { state, amounts, reasonCode } = value
  if (typeof state !== 'string' || !Array.isArray(amounts)) return null
  if (state !== 'Available') {
    if (!NOT_AVAILABLE_STATES.includes(state) || (state === 'NotSet' && !mayBeNotSet)) return null
    // A figure that cannot be shown carries its reason and no amount.
    if (amounts.length > 0 || typeof reasonCode !== 'string' || reasonCode.length === 0) return null
    return { state: state as 'Unavailable' | 'NotSet' | 'Withheld', amounts: [], reasonCode }
  }
  if (reasonCode !== null) return null
  const decoded: CreditPanelAmount[] = []
  const seen = new Set<string>()
  for (const raw of amounts) {
    if (!isRecord(raw) || !hasExactKeys(raw, AMOUNT_FIELDS)) return null
    // One line per currency, never negative.
    if (!isBoundUuid(raw.currencyId) || seen.has(raw.currencyId) || !isNonNegativeDecimalText(raw.amount)) return null
    seen.add(raw.currencyId)
    decoded.push({ currencyId: raw.currencyId, amount: raw.amount })
  }
  return { state: 'Available', amounts: decoded, reasonCode: null }
}

/** The working terms: a known value with a canonical revision, or withheld with a reason and nothing else. */
function decodeWorkingTerms(value: unknown): CreditPanelWorkingTerms | null {
  if (!isRecord(value) || !hasExactKeys(value, WORKING_TERMS_FIELDS)) return null
  const { state, terms, revision, reasonCode } = value
  if (state === 'Available') {
    if (typeof terms !== 'string' || !WORKING_TERMS_VALUES.includes(terms) || reasonCode !== null) return null
    if (typeof revision !== 'string' || !REVISION.test(revision) || revision.length > 19) return null
    return { state, terms: terms as CreditPanelWorkingTermsValue, revision, reasonCode: null }
  }
  if (state !== 'Withheld' || terms !== null || revision !== null) return null
  if (typeof reasonCode !== 'string' || reasonCode.length === 0) return null
  return { state, terms: null, revision: null, reasonCode }
}

/** The panel of the account that was asked for, in the verified shell company. */
export function decodeCreditPanel(value: unknown, companyId: string, partyId: string,
  companyAccountId: string): Decoded<CreditPanelView> {
  if (!isRecord(value) || !hasExactKeys(value, VIEW_FIELDS)) return FAIL
  if (value.companyId !== companyId || value.partyId !== partyId || value.companyAccountId !== companyAccountId) {
    return FAIL
  }
  const { asOf } = value
  if (typeof asOf !== 'string' || !isDateOnly(asOf)) return FAIL
  const figures = {} as Record<CreditPanelFigureName, CreditPanelFigure>
  for (const name of CREDIT_PANEL_FIGURES) {
    const figure = decodeFigure(value[name], name === 'creditLimit')
    if (figure === null) return FAIL
    figures[name] = figure
  }
  const workingTerms = decodeWorkingTerms(value.workingTerms)
  if (workingTerms === null) return FAIL
  return { ok: true, value: { companyId, partyId, companyAccountId, asOf, workingTerms, ...figures } }
}
