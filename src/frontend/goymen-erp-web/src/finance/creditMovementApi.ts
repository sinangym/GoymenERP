import { API_BASE, devHeaders } from './http'
import { COMMAND_RESULT_FIELDS, hasExactKeys, replayHeadersAgree } from './wireShape'
import { isBoundUuid, isInstant, isOpaqueVersion, isPositiveInt64Text } from './contract'
import { isDateOnly } from './dateOnly'
import { isNonNegativeDecimalText, isPositiveDecimalText } from './decimalText'
import type { ViewOutcome } from '../shell/uiState'
import { decodeBankAccountMasterPage } from './bankAccountContract'

export type CreditMovementKind = 'Drawdown' | 'Repayment' | 'InterestAccrual' | 'OpeningBalance' | 'NonCashCompensation' | 'NonCashRepayment'
export interface CreditNonCashActual {
  readonly occurrenceReference: string
  readonly funding: 'BankOwnFunds' | 'CompanyDirectDebit' | null
  readonly originalDebt: { readonly compensationMovementId: string; readonly expectedCompensationVersion: string } | null
  readonly principalSettledAtCompensation: string | null
}
export type CreditComponentKind = 'principal' | 'interest' | 'bsmv' | 'kkdf' | 'commission' | 'fee' | 'vat'
export interface CreditMovementInput {
  readonly creditAccountId: string; readonly expectedCreditVersion: string; readonly kind: CreditMovementKind
  readonly sourceDocument: { readonly reference: string; readonly documentDate: string; readonly revision: string }
  readonly transactionDate: string; readonly accountingDate: string
  readonly components: readonly { readonly kind: CreditComponentKind; readonly amount: string; readonly functionalAmount: string | null }[]
  readonly bankEffect: { readonly bankAccountId: string; readonly amount: string; readonly sourceReference: string } | null
  readonly replacesOpeningMovementId: string | null; readonly expectedOpeningMovementVersion: string | null; readonly reason: string
  readonly nonCashActual?: CreditNonCashActual | null
}
export interface CreditMovement {
  readonly id: string; readonly companyId: string; readonly version: string; readonly status: 'Proposed' | 'Approved' | 'Rejected'
  readonly source: CreditMovementInput; readonly currencyId: string; readonly isOwnProposal: boolean; readonly proposedAtUtc: string
  readonly decidedAtUtc: string | null; readonly rejectionReason: string | null; readonly reversedByMovementId: string | null
  readonly openingPeriodVersion: string | null
  readonly moneyProfile: { readonly profileId: string; readonly profileVersion: number; readonly currencyScale: number; readonly smallestCurrencyUnit: string }
}
export type MovementAttempt = { readonly key: string; readonly operation: 'propose'; readonly request: CreditMovementInput }
  | { readonly key: string; readonly operation: 'decide'; readonly id: string; readonly request: { readonly expectedVersion: string; readonly approve: boolean; readonly reason: string | null } }
export type MovementOutcome = { readonly type: 'applied'; readonly value: CreditMovement } | { readonly type: 'unknown' }
  | { readonly type: 'refused'; readonly status: number; readonly codes: readonly string[] }
const record = (value: unknown): value is Record<string, unknown> => value !== null && typeof value === 'object' && !Array.isArray(value)
const text = (value: unknown): value is string => typeof value === 'string' && value.trim() !== ''
const nullableId = (value: unknown) => value === null || isBoundUuid(value)
const canonical = (value: unknown): unknown => Array.isArray(value) ? value.map(canonical) : record(value)
  ? Object.fromEntries(Object.keys(value).sort().map(key => [key, canonical(value[key])])) : value
// Exact OpenAPI property sets — K3 P2-3.
const MOVEMENT_FIELDS = ['companyId', 'currencyId', 'decidedAtUtc', 'id', 'isOwnProposal', 'moneyProfile', 'openingPeriodVersion',
  'proposedAtUtc', 'rejectionReason', 'reversedByMovementId', 'source', 'status', 'version']
const SOURCE_FIELDS = ['accountingDate', 'bankEffect', 'components', 'creditAccountId', 'expectedCreditVersion',
  'expectedOpeningMovementVersion', 'kind', 'reason', 'replacesOpeningMovementId', 'sourceDocument', 'transactionDate']
const DOCUMENT_FIELDS = ['documentDate', 'reference', 'revision']
const COMPONENT_FIELDS = ['amount', 'functionalAmount', 'kind']
const BANK_EFFECT_FIELDS = ['amount', 'bankAccountId', 'sourceReference']
const PROFILE_FIELDS = ['currencyScale', 'profileId', 'profileVersion', 'smallestCurrencyUnit']
const PAGE_FIELDS = ['companyId', 'items']
const ISSUE_FIELDS = ['code', 'field']
const nonCashAmount = (value: unknown): value is string => typeof value === 'string' && value.length <= 128
  && value === value.trim() && /^[0-9]+(?:\.[0-9]+)?$/.test(value)
// Only native shape/syntax is checked. Remaining debt and settlement/component limits stay with Finance.
export function validCreditNonCashSource(kind: unknown, actual: unknown, bank: unknown): boolean {
  if (kind !== 'NonCashCompensation' && kind !== 'NonCashRepayment') return actual === undefined || actual === null
  if (!record(actual) || !hasExactKeys(actual, ['occurrenceReference', 'funding', 'originalDebt', 'principalSettledAtCompensation'])
    || !text(actual.occurrenceReference) || actual.occurrenceReference.length > 200 || actual.occurrenceReference !== actual.occurrenceReference.trim()) return false
  if (kind === 'NonCashRepayment') return actual.funding === null && actual.principalSettledAtCompensation === null && bank !== null
    && record(actual.originalDebt) && hasExactKeys(actual.originalDebt, ['compensationMovementId', 'expectedCompensationVersion'])
    && isBoundUuid(actual.originalDebt.compensationMovementId) && isPositiveInt64Text(actual.originalDebt.expectedCompensationVersion)
  return actual.originalDebt === null && (actual.funding === 'BankOwnFunds' ? bank === null && actual.principalSettledAtCompensation === null
    : actual.funding === 'CompanyDirectDebit' && bank !== null && nonCashAmount(actual.principalSettledAtCompensation))
}
export function decodeCreditMovement(value: unknown, company: string, accountId: string, dateValidator: (value: string) => boolean = isDateOnly): CreditMovement | null {
  const date = (value: unknown): value is string => typeof value === 'string' && dateValidator(value)
  if (!record(value) || !hasExactKeys(value, MOVEMENT_FIELDS) || !isBoundUuid(value.id) || value.companyId !== company || !isOpaqueVersion(value.version)
    || !['Proposed', 'Approved', 'Rejected'].includes(value.status as string) || !isBoundUuid(value.currencyId)
    || typeof value.isOwnProposal !== 'boolean' || !isInstant(value.proposedAtUtc)
    || value.decidedAtUtc !== null && !isInstant(value.decidedAtUtc) || value.rejectionReason !== null && !text(value.rejectionReason)
    || !nullableId(value.reversedByMovementId) || value.openingPeriodVersion !== null && !isOpaqueVersion(value.openingPeriodVersion)) return null
  if (value.status === 'Proposed' ? value.decidedAtUtc !== null || value.rejectionReason !== null
    : value.decidedAtUtc === null || value.status === 'Rejected' && !text(value.rejectionReason)) return null
  const source = value.source
  if (!record(source) || !hasExactKeys(source, SOURCE_FIELDS, ['nonCashActual']) || source.creditAccountId !== accountId || !isOpaqueVersion(source.expectedCreditVersion)
    || !['Drawdown', 'Repayment', 'InterestAccrual', 'OpeningBalance', 'NonCashCompensation', 'NonCashRepayment'].includes(source.kind as string)
    || !record(source.sourceDocument) || !hasExactKeys(source.sourceDocument, DOCUMENT_FIELDS) || !text(source.sourceDocument.reference) || !date(source.sourceDocument.documentDate)
    || !text(source.sourceDocument.revision) || !date(source.transactionDate) || !date(source.accountingDate) || !text(source.reason)
    || !nullableId(source.replacesOpeningMovementId) || source.expectedOpeningMovementVersion !== null && !isOpaqueVersion(source.expectedOpeningMovementVersion)
    || !Array.isArray(source.components) || source.components.length === 0 || source.components.length > 7
    || source.components.some(x => !record(x) || !hasExactKeys(x, COMPONENT_FIELDS) || !['principal', 'interest', 'bsmv', 'kkdf', 'commission', 'fee', 'vat'].includes(x.kind as string)
      || !isNonNegativeDecimalText(x.amount) || x.functionalAmount !== null && !isNonNegativeDecimalText(x.functionalAmount))
    || new Set(source.components.map(x => x.kind)).size !== source.components.length) return null
  if (source.bankEffect !== null && (!record(source.bankEffect) || !hasExactKeys(source.bankEffect, BANK_EFFECT_FIELDS) || !isBoundUuid(source.bankEffect.bankAccountId)
    || !isPositiveDecimalText(source.bankEffect.amount) || !text(source.bankEffect.sourceReference)
    || !['Drawdown', 'Repayment', 'NonCashCompensation', 'NonCashRepayment'].includes(source.kind as string))) return null
  if (!validCreditNonCashSource(source.kind, source.nonCashActual, source.bankEffect)
    || source.kind === 'NonCashCompensation' && !source.components.some(x => x.kind === 'principal' && isPositiveDecimalText(x.amount))
    || source.kind === 'NonCashRepayment' && record(source.nonCashActual) && record(source.nonCashActual.originalDebt)
      && source.nonCashActual.originalDebt.compensationMovementId === value.id
    || (source.kind === 'NonCashCompensation' || source.kind === 'NonCashRepayment') && source.replacesOpeningMovementId !== null) return null
  const profile = value.moneyProfile
  if (!record(profile) || !hasExactKeys(profile, PROFILE_FIELDS) || !isBoundUuid(profile.profileId) || !Number.isSafeInteger(profile.profileVersion) || (profile.profileVersion as number) < 1
    || !Number.isInteger(profile.currencyScale) || (profile.currencyScale as number) < 0 || (profile.currencyScale as number) > 28
    || !isPositiveDecimalText(profile.smallestCurrencyUnit)) return null
  return value as unknown as CreditMovement
}
async function read<T>(company: string, path: string, decoder: (body: unknown) => T | null, signal?: AbortSignal): Promise<ViewOutcome<T>> {
  try { const response = await fetch(API_BASE + path, { headers: { ...devHeaders(), 'X-Company-Id': company }, cache: 'no-store', signal })
    const body: unknown = await response.json().catch(() => null)
    if (response.status !== 200) return { type: 'http', status: response.status, body }
    const data = decoder(body); return data === null ? { type: 'malformed' } : { type: 'ok-single', data }
  } catch { return signal?.aborted ? { type: 'fence-stale' } : navigator.onLine ? { type: 'network-error' } : { type: 'offline' } }
}
export const fetchCreditMovements = (company: string, accountId: string, signal?: AbortSignal) =>
  read(company, `/finance/credit-movements?${new URLSearchParams({ creditAccountId: accountId })}`, body => {
    if (!record(body) || !hasExactKeys(body, PAGE_FIELDS) || body.companyId !== company || !Array.isArray(body.items)) return null
    const rows = body.items.map(x => decodeCreditMovement(x, company, accountId))
    return rows.some(x => x === null) || new Set(rows.map(x => x?.id)).size !== rows.length ? null : rows as CreditMovement[]
  }, signal)
export const fetchCreditBanks = (company: string, signal?: AbortSignal) => read(company, '/finance/bank-accounts/master', body => {
  const decoded = decodeBankAccountMasterPage(body, company); return decoded.ok ? decoded.value : null
}, signal)
export async function sendCreditMovement(company: string, accountId: string, attempt: MovementAttempt): Promise<MovementOutcome> {
  try { const response = await fetch(`${API_BASE}/finance/credit-movements${attempt.operation === 'decide' ? `/${encodeURIComponent(attempt.id)}/decision` : ''}`, {
    method: 'POST', headers: { ...devHeaders(), 'X-Company-Id': company, 'Content-Type': 'application/json', 'Idempotency-Key': attempt.key }, body: JSON.stringify(attempt.request),
  }); const body: unknown = await response.json().catch(() => null)
    if (response.status === 200) {
      const value = record(body) ? decodeCreditMovement(body.resource, company, accountId) : null
      const expectedStatus = attempt.operation === 'propose' ? 'Proposed' : attempt.request.approve ? 'Approved' : 'Rejected'
      return record(body) && hasExactKeys(body, COMMAND_RESULT_FIELDS) && body.outcome === 'Succeeded' && typeof body.isReplay === 'boolean'
        && text(body.originalCorrelationId) && replayHeadersAgree(response.headers, body.isReplay, body.originalCorrelationId)
        && Array.isArray(body.issues) && body.issues.length === 0 && value !== null && value.status === expectedStatus
        && (attempt.operation === 'propose' ? JSON.stringify(canonical(value.source)) === JSON.stringify(canonical(attempt.request)) : value.id === attempt.id)
        ? { type: 'applied', value } : { type: 'unknown' }
    }
    if ([400, 401, 403, 404, 415].includes(response.status)) return { type: 'refused', status: response.status, codes: [] }
    if ([409, 422].includes(response.status) && record(body) && hasExactKeys(body, COMMAND_RESULT_FIELDS) && body.resource === null && Array.isArray(body.issues)
      && body.issues.every(x => record(x) && hasExactKeys(x, ISSUE_FIELDS) && text(x.code) && text(x.field)) && (response.status === 422 ? body.outcome === 'ValidationFailed'
        : body.outcome === 'VersionConflict' || body.outcome === 'IdempotencyConflict'))
      return { type: 'refused', status: response.status, codes: body.issues.map(x => x.code as string) }
    return { type: 'unknown' }
  } catch { return { type: 'unknown' } }
}
