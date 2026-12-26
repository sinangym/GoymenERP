import type { ViewOutcome } from '../shell/uiState'
import { isDateOnly } from '../finance/dateOnly'
import { ACCOUNTING_BASE, devHeaders } from './api'
import { exactKeys } from './exactKeys'
import { isForeignLineAmount, type ForeignLineAmount } from './foreignLine'
import { decodeJournalReversalProposal, type JournalReversalProposal } from './journalReversalContract'

export interface SourceVoucher {
  readonly id: string; readonly companyId: string; readonly documentKind: string
  readonly sourceDocumentId: string; readonly invoiceId: string; readonly finalizedVersion: number
  readonly sourceActorId: string; readonly partyId: string | null; readonly employeeId?: string; readonly documentCurrencyId: string
  readonly exchangeRate: string | null; readonly documentDate: string; readonly dueDate: string | null
  readonly status: 'AwaitingApproval' | 'PeriodWaiting' | 'Posted' | 'Cancelled' | 'CancellationReversalPending' | 'CancelledByReversal'
  readonly version: number; readonly mappingVersion: number; readonly periodId: string | null
  readonly journalId: string | null; readonly approvedBy: string | null; readonly approvedAtUtc: string | null
  readonly cancellationReason: string | null; readonly officialInvoiceNo: string | null; readonly functionalPayable: string
  /** Only on an expense claim: who separated its VAT; that person cannot approve it. */
  readonly preparedBy?: string
  /** The payment or receipt did not say whether part of it is an advance; the approver is told to look. */
  readonly advanceUnknown?: true
  /** On the voucher of a released advance allocation: the first day of the offset it takes back. */
  readonly offsetDay?: string
  /** An open draft of a kind that Mikro books now: it stays as history and cannot be approved here. */
  readonly mikroOwned?: true
  /** An open draft whose owner nobody recorded: it waits and cannot be approved here. */
  readonly ownerUnknown?: true
  /** YOL-D264: the month of the document is closed; a person decides the period, nothing moves by itself. */
  readonly periodClosed?: true
  readonly cancellationId?: string | null; readonly reversalProposal?: JournalReversalProposal | null
  readonly lines: readonly { readonly lineNumber: number; readonly mappingKey: string; readonly side: 1 | 2
    readonly accountId: string; readonly functionalAmount: string; readonly sourceLineNumber: number | null
    readonly vatRateCode: string | null; readonly accountCode: string | null; readonly accountName: string | null; readonly foreign?: ForeignLineAmount }[]
}
/** The foreign amount and rate behind a TL line, exactly as recorded; nothing is converted in the browser. */
export type { ForeignLineAmount } from './foreignLine'
/** A source document without a voucher yet; the reason says what is missing. */
export interface WaitingSourceDocument {
  readonly sourceDocumentId: string; readonly documentKind: string; readonly invoiceId: string; readonly finalizedVersion: number
  readonly reasonCode: string; readonly attemptCount: number; readonly firstAttemptedAtUtc: string; readonly lastAttemptedAtUtc: string
  /** Only for a bank receipt taken back: where the voucher of the receipt itself stands. */
  readonly originalVoucher?: string }
export interface SourceVoucherList { readonly items: readonly SourceVoucher[]; readonly waiting: readonly WaitingSourceDocument[]
  /** The server cut the waiting list; older documents are shown first. */
  readonly hasMoreWaiting?: true
  /** M-01: invoices whose voucher Mikro makes, newest first. Absent when there are none. */
  readonly mikroOwned?: readonly WaitingSourceDocument[]
  readonly hasMoreMikroOwned?: true
  /** AG-078: stock events whose voucher rule is not decided, oldest first. Absent when there are none. */
  readonly withoutRule?: readonly WaitingSourceDocument[]
  readonly hasMoreWithoutRule?: true }
/** Kinds this client explains. A kind the server adds later stays readable, is named as unknown and is never decided here. */
export const SOURCE_VOUCHER_KINDS = ['sales-invoice', 'purchase-invoice', 'sales-return-invoice', 'customer-instrument', 'given-instrument',
  'party-offset', 'party-offset-reversal', 'party-cash-receipt', 'party-payment', 'party-bank-receipt',
  'company-card-spend', 'supplier-return-invoice', 'employee-advance', 'expense-claim-offset', 'expense-claim-payment', 'advance-allocation', 'rejected-expense-receivable',
  'weighing-difference', 'weighing-difference-reversal'] as const
/** KLN-D124/KLN-D129: the kinds whose counterpart is an employee (no party), as the server's owner check pairs them. */
export const EMPLOYEE_SOURCE_VOUCHER_KINDS = ['employee-advance', 'expense-claim-offset', 'expense-claim-payment', 'rejected-expense-receivable'] as const
/** A weighing difference moves stock only: the server names neither a party nor an employee. */
const COUNTERPARTLESS_KINDS: readonly string[] = ['weighing-difference', 'weighing-difference-reversal']
export const isKnownSourceVoucherKind = (kind: string): kind is typeof SOURCE_VOUCHER_KINDS[number] =>
  (SOURCE_VOUCHER_KINDS as readonly string[]).includes(kind)
export interface SourceVoucherAttempt { readonly id: string; readonly key: string; readonly expectedVersion: number
  /** Set when the voucher is sent back instead of approved. */
  readonly returnReason?: string }
export const isExpenseClaimVoucher = (kind: string) => kind === 'expense-claim-offset' || kind === 'expense-claim-payment'
export type SourceVoucherOutcome = { readonly type: 'applied'; readonly value: SourceVoucher }
  | { readonly type: 'refused'; readonly status: number; readonly code: string | null } | { readonly type: 'unknown' }
const rec = (v: unknown): v is Record<string, unknown> => typeof v === 'object' && v !== null && !Array.isArray(v)
const guid = (v: unknown): v is string => typeof v === 'string' && /^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i.test(v)
  && v !== '00000000-0000-0000-0000-000000000000'
const nullableGuid = (v: unknown) => v === null || guid(v)
const positive = (v: unknown): v is number => Number.isSafeInteger(v) && (v as number) > 0
const text = (v: unknown): v is string => typeof v === 'string' && v.trim() !== ''
const nullableText = (v: unknown) => v === null || text(v)
const amount = (v: unknown): v is string => typeof v === 'string' && /^(0|[1-9][0-9]*)(\.[0-9]+)?$/.test(v)
const base = `${ACCOUNTING_BASE}/source-vouchers`
// OpenAPI: AccountingSourceVoucherListV1, AccountingSourceVoucherViewV1 (cancellationId, reversalProposal not in `required`),
// AccountingSourceVoucherLineViewV1 (accountCode, accountName not in `required`).
const LIST_KEYS = ['companyId', 'items', 'waiting'] as const
const LIST_OPTIONAL_KEYS = ['hasMoreWaiting', 'mikroOwned', 'hasMoreMikroOwned', 'withoutRule', 'hasMoreWithoutRule'] as const
const WAITING_KEYS = ['sourceDocumentId', 'documentKind', 'invoiceId', 'finalizedVersion', 'reasonCode', 'attemptCount',
  'firstAttemptedAtUtc', 'lastAttemptedAtUtc'] as const
const WAITING_OPTIONAL_KEYS = ['originalVoucher'] as const
const VOUCHER_KEYS = ['id', 'companyId', 'documentKind', 'sourceDocumentId', 'invoiceId', 'finalizedVersion', 'sourceActorId', 'partyId',
  'documentCurrencyId', 'exchangeRate', 'documentDate', 'dueDate', 'status', 'version', 'mappingVersion', 'periodId', 'journalId',
  'approvedBy', 'approvedAtUtc', 'cancellationReason', 'lines', 'officialInvoiceNo', 'functionalPayable'] as const
const VOUCHER_OPTIONAL_KEYS = ['cancellationId', 'reversalProposal', 'employeeId', 'preparedBy', 'advanceUnknown', 'mikroOwned', 'ownerUnknown', 'periodClosed', 'offsetDay'] as const
const LINE_KEYS = ['lineNumber', 'mappingKey', 'side', 'accountId', 'functionalAmount', 'sourceLineNumber', 'vatRateCode'] as const
const LINE_OPTIONAL_KEYS = ['accountCode', 'accountName', 'foreign'] as const

export function decodeSourceVoucher(body: unknown, company: string): SourceVoucher | null {
  if (!rec(body) || !exactKeys(body, VOUCHER_KEYS, VOUCHER_OPTIONAL_KEYS) || !guid(body.companyId) || body.companyId.toLowerCase() !== company.toLowerCase()
    || !['id', 'sourceDocumentId', 'invoiceId', 'sourceActorId', 'documentCurrencyId'].every(key => guid(body[key]))
    || !(COUNTERPARTLESS_KINDS.includes(body.documentKind as string) ? body.partyId === null && body.employeeId === undefined
      : (EMPLOYEE_SOURCE_VOUCHER_KINDS as readonly string[]).includes(body.documentKind as string) ? body.partyId === null && guid(body.employeeId) : guid(body.partyId) && body.employeeId === undefined)
    || !['finalizedVersion', 'version', 'mappingVersion'].every(key => positive(body[key]))
    || !text(body.documentKind) || body.documentKind.length > 32 || body.preparedBy !== undefined && !guid(body.preparedBy)
    || body.advanceUnknown !== undefined && body.advanceUnknown !== true
    || !['AwaitingApproval', 'PeriodWaiting', 'Posted', 'Cancelled', 'CancellationReversalPending', 'CancelledByReversal'].includes(body.status as string)
    || ['mikroOwned', 'ownerUnknown'].some(key => key in body && (body[key] !== true || !['AwaitingApproval', 'PeriodWaiting'].includes(body.status as string)))
    || body.mikroOwned === true && body.ownerUnknown === true
    || 'periodClosed' in body && (body.periodClosed !== true || body.status !== 'PeriodWaiting')
    || 'offsetDay' in body && (body.documentKind !== 'advance-allocation' || typeof body.offsetDay !== 'string' || !isDateOnly(body.offsetDay))
    || typeof body.documentDate !== 'string' || !isDateOnly(body.documentDate)
    || body.dueDate !== null && (typeof body.dueDate !== 'string' || !isDateOnly(body.dueDate))
    || body.exchangeRate !== null && (!amount(body.exchangeRate) || /^0(\.0+)?$/.test(body.exchangeRate))
    || !['periodId', 'journalId', 'approvedBy'].every(key => nullableGuid(body[key]))
    || !nullableText(body.officialInvoiceNo) || !nullableText(body.cancellationReason) || !amount(body.functionalPayable)
    || !Array.isArray(body.lines) || body.lines.length === 0 || body.lines.some(line => !rec(line) || !exactKeys(line, LINE_KEYS, LINE_OPTIONAL_KEYS)
      || !positive(line.lineNumber) || !text(line.mappingKey) || ![1, 2].includes(line.side as number) || !guid(line.accountId)
      || !amount(line.functionalAmount) || /^0(\.0+)?$/.test(line.functionalAmount)
      || line.sourceLineNumber !== null && !positive(line.sourceLineNumber)
      || !nullableText(line.vatRateCode) || !nullableText(line.accountCode) || !nullableText(line.accountName)
      || line.foreign !== undefined && !isForeignLineAmount(line.foreign))) return null
  if (new Set(body.lines.map(line => line.lineNumber)).size !== body.lines.length) return null
  const posted = ['Posted', 'CancellationReversalPending', 'CancelledByReversal'].includes(body.status as string)
  if (posted ? !guid(body.journalId) || body.journalId.toLowerCase() !== (body.id as string).toLowerCase()
      || !guid(body.approvedBy) || body.approvedBy.toLowerCase() === (body.sourceActorId as string).toLowerCase()
      || !guid(body.periodId) || typeof body.approvedAtUtc !== 'string' || !Number.isFinite(Date.parse(body.approvedAtUtc))
    : body.journalId !== null || body.approvedBy !== null || body.approvedAtUtc !== null) return null
  if (['Cancelled', 'CancellationReversalPending', 'CancelledByReversal'].includes(body.status as string) !== (body.cancellationReason !== null)) return null
  if (body.cancellationId !== undefined && !nullableGuid(body.cancellationId)) return null
  if (body.cancellationId != null && body.cancellationReason === null) return null
  if (body.reversalProposal != null) {
    const proposal = decodeJournalReversalProposal(body.reversalProposal, company)
    if (proposal === null || !guid(body.cancellationId) || !guid(body.journalId)
      || proposal.sourceJournalId.toLowerCase() !== body.journalId.toLowerCase()
      || !['CancellationReversalPending', 'CancelledByReversal'].includes(body.status as string)
      || (proposal.status === 'Approved') !== (body.status === 'CancelledByReversal')) return null
  } else if (body.status === 'CancelledByReversal') return null
  return body as unknown as SourceVoucher
}

export interface SourceVoucherReversalAttempt {
  readonly id: string; readonly key: string
  readonly request: { readonly expectedVersion: number; readonly proposalId: string; readonly periodId: string
    readonly transactionDate: string; readonly accountingDate: string; readonly valueDate: string | null; readonly reason: string }
}
export async function proposeSourceVoucherReversal(company: string, attempt: SourceVoucherReversalAttempt): Promise<SourceVoucherOutcome> {
  try {
    const response = await fetch(`${base}/${encodeURIComponent(attempt.id)}/cancellation-reversal-proposals`, {
      method: 'POST', headers: { ...devHeaders(), 'X-Company-Id': company, 'Content-Type': 'application/json', 'Idempotency-Key': attempt.key },
      body: JSON.stringify(attempt.request) })
    const body: unknown = await response.json().catch(() => null)
    if (response.status === 200) {
      const value = decodeSourceVoucher(body, company); const proposal = value?.reversalProposal
      return value !== null && value.id.toLowerCase() === attempt.id.toLowerCase() && value.status === 'CancellationReversalPending'
        && value.version === attempt.request.expectedVersion + 1 && proposal?.status === 'Pending'
        && proposal.proposalId.toLowerCase() === attempt.request.proposalId.toLowerCase()
        && proposal.periodId.toLowerCase() === attempt.request.periodId.toLowerCase()
        && proposal.transactionDate === attempt.request.transactionDate && proposal.accountingDate === attempt.request.accountingDate
        && proposal.valueDate === attempt.request.valueDate && proposal.reason === attempt.request.reason.trim()
        ? { type: 'applied', value } : { type: 'unknown' }
    }
    const code = rec(body) && typeof body.code === 'string' ? body.code : null
    const refusal = code !== null && (codes.has(code) || ['source_voucher_reversal_not_proposable',
      'source_voucher_reversal_period_not_open', 'source_voucher_source_conflict',
      'accounting_journal_reversal_proposal_content_conflict', 'accounting_journal_reversal_source_journal_not_found',
      'accounting_journal_reversal_period_not_found'].includes(code))
    return [400, 401, 403, 404, 415].includes(response.status) || [409, 422].includes(response.status) && refusal
      ? { type: 'refused', status: response.status, code } : { type: 'unknown' }
  } catch { return { type: 'unknown' } }
}

const instant = (v: unknown): v is string => typeof v === 'string' && Number.isFinite(Date.parse(v))
const isWaiting = (v: unknown): v is WaitingSourceDocument => rec(v) && exactKeys(v, WAITING_KEYS, WAITING_OPTIONAL_KEYS) && guid(v.sourceDocumentId)
  && guid(v.invoiceId) && text(v.documentKind) && text(v.reasonCode) && positive(v.finalizedVersion) && positive(v.attemptCount)
  && instant(v.firstAttemptedAtUtc) && instant(v.lastAttemptedAtUtc) && (!('originalVoucher' in v) || text(v.originalVoucher))
/** A list the server sends apart from the waiting one: absent or complete, each document once. */
const apart = (body: Record<string, unknown>, list: string, more: string) => (!(more in body) || body[more] === true)
  && (!(list in body) || Array.isArray(body[list]) && body[list].every(isWaiting) && new Set(body[list].map(item => item.sourceDocumentId.toLowerCase())).size === body[list].length)

export async function fetchSourceVouchers(company: string, signal?: AbortSignal): Promise<ViewOutcome<SourceVoucherList>> {
  try {
    const response = await fetch(base, { headers: { ...devHeaders(), 'X-Company-Id': company }, signal })
    const body: unknown = await response.json().catch(() => null)
    if (response.status !== 200) return { type: 'http', status: response.status, body }
    if (!rec(body) || !exactKeys(body, LIST_KEYS, LIST_OPTIONAL_KEYS) || 'hasMoreWaiting' in body && body.hasMoreWaiting !== true || typeof body.companyId !== 'string' || body.companyId.toLowerCase() !== company.toLowerCase() || !Array.isArray(body.items)
      || !Array.isArray(body.waiting) || !body.waiting.every(isWaiting)
      || new Set(body.waiting.map(item => item.sourceDocumentId.toLowerCase())).size !== body.waiting.length
      || !apart(body, 'mikroOwned', 'hasMoreMikroOwned') || !apart(body, 'withoutRule', 'hasMoreWithoutRule')) return { type: 'malformed' }
    const items = body.items.map(item => decodeSourceVoucher(item, company))
    if (items.some(item => item === null) || new Set(items.map(item => item?.id.toLowerCase())).size !== items.length) return { type: 'malformed' }
    return { type: 'ok-single', data: { items: items as SourceVoucher[], waiting: body.waiting, ...'hasMoreWaiting' in body ? { hasMoreWaiting: true as const } : {},
      ...Array.isArray(body.mikroOwned) ? { mikroOwned: body.mikroOwned as WaitingSourceDocument[] } : {}, ...'hasMoreMikroOwned' in body ? { hasMoreMikroOwned: true as const } : {},
      ...Array.isArray(body.withoutRule) ? { withoutRule: body.withoutRule as WaitingSourceDocument[] } : {}, ...'hasMoreWithoutRule' in body ? { hasMoreWithoutRule: true as const } : {} } }
  } catch { return signal?.aborted ? { type: 'fence-stale' } : navigator.onLine ? { type: 'network-error' } : { type: 'offline' } }
}

const codes = new Set(['idempotency_conflict', 'accounting_version_conflict', 'accounting_concurrent_change',
  'source_voucher_not_approvable', 'source_voucher_not_returnable', 'source_voucher_posting_conflict', 'source_voucher_period_waiting',
  'source_voucher_account_plan_missing', 'source_voucher_account_not_in_plan', 'source_voucher_account_closed', 'source_voucher_amount_unaccepted', 'source_voucher_posting_refused',
  'source_voucher_original_not_standing', 'source_voucher_owner_not_erp'])
export async function approveSourceVoucher(company: string, attempt: SourceVoucherAttempt): Promise<SourceVoucherOutcome> {
  const back = attempt.returnReason !== undefined
  try {
    const response = await fetch(`${base}/${encodeURIComponent(attempt.id)}/${back ? 'return' : 'approval'}`, { method: 'POST',
      headers: { ...devHeaders(), 'X-Company-Id': company, 'Content-Type': 'application/json', 'Idempotency-Key': attempt.key },
      body: JSON.stringify(back ? { expectedVersion: attempt.expectedVersion, reason: attempt.returnReason } : { expectedVersion: attempt.expectedVersion }) })
    const body: unknown = await response.json().catch(() => null)
    if (response.status === 200) {
      const value = decodeSourceVoucher(body, company)
      return value !== null && value.id.toLowerCase() === attempt.id.toLowerCase() && value.status === (back ? 'Cancelled' : 'Posted')
        && value.version === attempt.expectedVersion + 1 ? { type: 'applied', value } : { type: 'unknown' }
    }
    const code = rec(body) && typeof body.code === 'string' ? body.code : null
    return [400, 401, 403, 404, 415].includes(response.status) || [409, 422].includes(response.status) && code !== null && codes.has(code)
      ? { type: 'refused', status: response.status, code } : { type: 'unknown' }
  } catch { return { type: 'unknown' } }
}

export interface WaitingRetryAttempt { readonly sourceDocumentId: string; readonly key: string }
export type WaitingRetryOutcome = { readonly type: 'drafted' | 'cost-proposed' } | { readonly type: 'waiting'; readonly reasonCode: string }
  | { readonly type: 'refused'; readonly status: number } | { readonly type: 'unknown' }
const RETRY_KEYS = ['sourceDocumentId', 'outcome', 'reasonCode', 'voucherDraftId'] as const
export function decodeWaitingAnswer(body: unknown, sourceDocumentId: string): WaitingRetryOutcome {
  if (!rec(body) || !exactKeys(body, RETRY_KEYS) || !guid(body.sourceDocumentId) || !text(body.reasonCode)
    || body.sourceDocumentId.toLowerCase() !== sourceDocumentId.toLowerCase()) return { type: 'unknown' }
  if (body.outcome === 'drafted' && guid(body.voucherDraftId)) return { type: 'drafted' }
  if (body.outcome === 'cost-proposed' && body.voucherDraftId === null) return { type: 'cost-proposed' }
  return body.outcome === 'waiting' && body.voucherDraftId === null ? { type: 'waiting', reasonCode: body.reasonCode } : { type: 'unknown' }
}
/** Offers one waiting document again; 503 (gate closed or no connection to the store) keeps the attempt, so the same key is sent again. */
export async function retryWaitingDocument(company: string, attempt: WaitingRetryAttempt): Promise<WaitingRetryOutcome> {
  try {
    const response = await fetch(`${base}/waiting/${encodeURIComponent(attempt.sourceDocumentId)}/retry`, { method: 'POST',
      headers: { ...devHeaders(), 'X-Company-Id': company, 'Idempotency-Key': attempt.key } })
    const body: unknown = await response.json().catch(() => null)
    if (response.status === 200) return decodeWaitingAnswer(body, attempt.sourceDocumentId)
    return [400, 401, 403, 404, 409, 503].includes(response.status) ? { type: 'refused', status: response.status } : { type: 'unknown' }
  } catch { return { type: 'unknown' } }
}
