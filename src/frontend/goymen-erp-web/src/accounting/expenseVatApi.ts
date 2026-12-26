import { isDateOnly } from '../finance/dateOnly'
import { isPositiveDecimalText } from '../finance/decimalText'
import type { ViewOutcome } from '../shell/uiState'
import { ACCOUNTING_BASE, devHeaders } from './api'
import { exactKeys } from './exactKeys'
import { decodeWaitingAnswer, type WaitingRetryOutcome } from './sourceVoucherApi'

/** `fullVat` is the server's VAT inside the whole line at this rate; it is only compared here, never calculated. */
export interface ExpenseVatRate { readonly code: string; readonly name: string; readonly fullVat: string }
export interface ExpenseVatLine {
  readonly lineNo: number; readonly expenseItemId: string; readonly spentOn: string; readonly amount: string
  readonly hasDepartment: boolean; readonly receiptDocumentId: string | null; readonly vatRates: readonly ExpenseVatRate[]
}
export interface ExpenseVatClaim {
  readonly companyId: string; readonly sourceDocumentId: string; readonly documentKind: string; readonly documentDate: string
  /** The server's limit for warning about a typed VAT. */
  readonly amount: string; readonly vatWarningTolerance: string; readonly lines: readonly ExpenseVatLine[]
}
export interface ExpenseVatPart { readonly vatRateCode: string; readonly amount: string }
export interface ExpenseVatAttempt { readonly sourceDocumentId: string; readonly key: string
  readonly lines: readonly { readonly lineNo: number; readonly vat: readonly ExpenseVatPart[] }[] }

const rec = (v: unknown): v is Record<string, unknown> => typeof v === 'object' && v !== null && !Array.isArray(v)
const guid = (v: unknown): v is string => typeof v === 'string' && /^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i.test(v)
const text = (v: unknown): v is string => typeof v === 'string' && v.trim() !== ''
const day = (v: unknown): v is string => typeof v === 'string' && isDateOnly(v)
const path = (id: string) => `${ACCOUNTING_BASE}/source-vouchers/waiting/${encodeURIComponent(id)}/expense-vat`
// OpenAPI: AccountingExpenseClaimVatViewV1, AccountingExpenseClaimVatLineViewV1, AccountingExpenseClaimVatRateViewV1.
const CLAIM_KEYS = ['companyId', 'sourceDocumentId', 'documentKind', 'documentDate', 'amount', 'vatWarningTolerance', 'lines'] as const
const LINE_KEYS = ['lineNo', 'expenseItemId', 'spentOn', 'amount', 'hasDepartment', 'receiptDocumentId', 'vatRates'] as const

export function decodeExpenseVatClaim(body: unknown, company: string, id: string): ExpenseVatClaim | null {
  if (!rec(body) || !exactKeys(body, CLAIM_KEYS, []) || !guid(body.companyId) || body.companyId.toLowerCase() !== company.toLowerCase()
    || !guid(body.sourceDocumentId) || body.sourceDocumentId.toLowerCase() !== id.toLowerCase() || !text(body.documentKind)
    || !day(body.documentDate) || !isPositiveDecimalText(body.amount) || !isPositiveDecimalText(body.vatWarningTolerance) || !Array.isArray(body.lines) || body.lines.length === 0) return null
  const valid = body.lines.every(line => rec(line) && exactKeys(line, LINE_KEYS, []) && Number.isSafeInteger(line.lineNo) && (line.lineNo as number) > 0
    && guid(line.expenseItemId) && day(line.spentOn) && isPositiveDecimalText(line.amount) && typeof line.hasDepartment === 'boolean'
    && (line.receiptDocumentId === null || guid(line.receiptDocumentId)) && Array.isArray(line.vatRates)
    && line.vatRates.every(rate => rec(rate) && exactKeys(rate, ['code', 'name', 'fullVat'], []) && text(rate.code) && text(rate.name)
      && typeof rate.fullVat === 'string' && /^\d+(\.\d+)?$/.test(rate.fullVat))
    && new Set(line.vatRates.map(rate => (rate as Record<string, unknown>).code)).size === line.vatRates.length)
  return valid && new Set(body.lines.map(line => line.lineNo)).size === body.lines.length ? body as unknown as ExpenseVatClaim : null
}

export async function fetchExpenseVatClaim(company: string, id: string, signal?: AbortSignal): Promise<ViewOutcome<ExpenseVatClaim>> {
  try {
    const response = await fetch(path(id), { headers: { ...devHeaders(), 'X-Company-Id': company }, signal })
    const body: unknown = await response.json().catch(() => null)
    if (response.status !== 200) return { type: 'http', status: response.status, body }
    const claim = decodeExpenseVatClaim(body, company, id)
    return claim === null ? { type: 'malformed' } : { type: 'ok-single', data: claim }
  } catch { return signal?.aborted ? { type: 'fence-stale' } : navigator.onLine ? { type: 'network-error' } : { type: 'offline' } }
}

/** 503 or no answer keeps the attempt, so the same key and content are sent again. */
export async function splitExpenseVat(company: string, attempt: ExpenseVatAttempt): Promise<WaitingRetryOutcome> {
  try {
    const response = await fetch(path(attempt.sourceDocumentId), { method: 'POST',
      headers: { ...devHeaders(), 'X-Company-Id': company, 'Content-Type': 'application/json', 'Idempotency-Key': attempt.key },
      body: JSON.stringify({ lines: attempt.lines }) })
    const body: unknown = await response.json().catch(() => null)
    if (response.status === 200) return decodeWaitingAnswer(body, attempt.sourceDocumentId)
    return [400, 401, 403, 404, 409, 422].includes(response.status) ? { type: 'refused', status: response.status } : { type: 'unknown' }
  } catch { return { type: 'unknown' } }
}
