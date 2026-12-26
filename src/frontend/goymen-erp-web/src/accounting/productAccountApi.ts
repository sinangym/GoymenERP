import type { ViewOutcome } from '../shell/uiState'
import { isDateOnly } from '../finance/dateOnly'
import { ACCOUNTING_BASE, devHeaders } from './api'
import { exactKeys } from './exactKeys'

interface Decision {
  readonly id: string; readonly reason: string; readonly status: 'Proposed' | 'Approved' | 'Rejected' | 'Superseded'; readonly version: number
  readonly proposedByUserId: string; readonly proposedAtUtc: string; readonly decidedByUserId: string | null; readonly decidedAtUtc: string | null
  readonly decisionNote: string | null
}
export interface ProductAccountRule extends Decision {
  readonly productId: string; readonly role: '150' | '151' | '152' | '153'; readonly locationId: string | null; readonly branchId: string | null
  readonly effect: 'Account' | 'NotApplicable' | 'Ended'; readonly accountId: string | null; readonly accountCode: string | null
  readonly validFrom: string; readonly accountVerified: boolean | null
}
export interface AccountPostingMark extends Decision { readonly accountId: string; readonly accountCode: string; readonly isClosed: boolean }
export type RuleSubject = 'product-accounts' | 'account-posting-marks'
export type RuleAttempt = { readonly key: string; readonly path: string; readonly status: 200 | 201; readonly body: unknown; readonly ids: readonly string[] | null }
export type RuleOutcome = { readonly type: 'applied' } | { readonly type: 'refused'; readonly status: number; readonly code: string } | { readonly type: 'unknown' }

const rec = (value: unknown): value is Record<string, unknown> => typeof value === 'object' && value !== null && !Array.isArray(value)
const guid = (value: unknown): value is string => typeof value === 'string' && /^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i.test(value)
const text = (value: unknown): value is string => typeof value === 'string' && value.trim() !== ''
const instant = (value: unknown) => typeof value === 'string' && Number.isFinite(Date.parse(value))
const orNull = (value: unknown, check: (value: unknown) => boolean) => value === null || check(value)
// OpenAPI: AccountingProductAccountRuleViewV1, AccountingAccountPostingMarkViewV1.
const DECISION_KEYS = ['id', 'reason', 'status', 'version', 'proposedByUserId', 'proposedAtUtc', 'decidedByUserId', 'decidedAtUtc', 'decisionNote'] as const
const RULE_KEYS = [...DECISION_KEYS, 'productId', 'role', 'locationId', 'branchId', 'effect', 'accountId', 'accountCode', 'validFrom', 'accountVerified'] as const
const MARK_KEYS = [...DECISION_KEYS, 'accountId', 'accountCode', 'isClosed'] as const

const isDecision = (row: Record<string, unknown>) => guid(row.id) && text(row.reason) && ['Proposed', 'Approved', 'Rejected', 'Superseded'].includes(row.status as string)
  && Number.isSafeInteger(row.version) && (row.version as number) >= 1 && guid(row.proposedByUserId) && instant(row.proposedAtUtc) && orNull(row.decisionNote, text)
  && (row.status === 'Proposed' ? row.decidedByUserId === null && row.decidedAtUtc === null
    : guid(row.decidedByUserId) && row.decidedByUserId.toLowerCase() !== row.proposedByUserId.toLowerCase() && instant(row.decidedAtUtc))
const isRule = (row: unknown) => rec(row) && exactKeys(row, RULE_KEYS) && isDecision(row) && guid(row.productId) && ['150', '151', '152', '153'].includes(row.role as string)
  && orNull(row.locationId, guid) && orNull(row.branchId, guid) && (row.locationId === null || row.branchId === null) && text(row.validFrom) && isDateOnly(row.validFrom)
  && (row.effect === 'Account' ? guid(row.accountId) && text(row.accountCode) && typeof row.accountVerified === 'boolean'
    : (row.effect === 'NotApplicable' || row.effect === 'Ended') && row.accountId === null && row.accountCode === null && row.accountVerified === null)
const isMark = (row: unknown) => rec(row) && exactKeys(row, MARK_KEYS) && isDecision(row) && guid(row.accountId) && text(row.accountCode) && typeof row.isClosed === 'boolean'

function decode<T extends Decision>(body: unknown, name: string, check: (row: unknown) => boolean): readonly T[] | null {
  if (!rec(body) || !exactKeys(body, [name]) || !Array.isArray(body[name]) || !(body[name] as unknown[]).every(check)) return null
  const rows = body[name] as unknown as readonly T[]
  return new Set(rows.map(row => row.id.toLowerCase())).size === rows.length ? rows : null
}
export const decodeProductAccountRules = (body: unknown) => decode<ProductAccountRule>(body, 'rules', isRule)
export const decodeAccountPostingMarks = (body: unknown) => decode<AccountPostingMark>(body, 'marks', isMark)
const decoderOf = (path: string) => path.startsWith('/product-accounts') ? decodeProductAccountRules : decodeAccountPostingMarks

async function read<T>(company: string, path: string, decoder: (body: unknown) => T | null, signal?: AbortSignal): Promise<ViewOutcome<T>> {
  try {
    const response = await fetch(`${ACCOUNTING_BASE}${path}`, { headers: { ...devHeaders(), 'X-Company-Id': company }, signal })
    const body: unknown = await response.json().catch(() => null)
    if (response.status !== 200) return { type: 'http', status: response.status, body }
    const data = decoder(body)
    return data === null ? { type: 'malformed' } : { type: 'ok-single', data }
  } catch { return signal?.aborted ? { type: 'fence-stale' } : navigator.onLine ? { type: 'network-error' } : { type: 'offline' } }
}
export const fetchPendingProductAccounts = (company: string, signal?: AbortSignal) => read(company, '/product-accounts/pending', decodeProductAccountRules, signal)
export const fetchAccountPostingMarks = (company: string, signal?: AbortSignal) => read(company, '/account-posting-marks', decodeAccountPostingMarks, signal)

/** One recorded command; the same attempt can be sent again, and an answer that cannot be trusted is "unknown", never "done". */
export async function sendRuleCommand(company: string, attempt: RuleAttempt): Promise<RuleOutcome> {
  try {
    const response = await fetch(`${ACCOUNTING_BASE}${attempt.path}`, { method: 'POST',
      headers: { ...devHeaders(), 'X-Company-Id': company, 'Content-Type': 'application/json', 'Idempotency-Key': attempt.key }, body: JSON.stringify(attempt.body) })
    const body: unknown = await response.json().catch(() => null)
    if (response.status === attempt.status) {
      const rows = decoderOf(attempt.path)(body) as readonly Decision[] | null
      return rows !== null && (attempt.ids === null || rows.length === attempt.ids.length && rows.every(row => attempt.ids?.includes(row.id))) ? { type: 'applied' } : { type: 'unknown' }
    }
    const code = rec(body) && typeof body.code === 'string' ? body.code : ''
    return [400, 401, 403, 404, 415].includes(response.status) || [409, 422].includes(response.status) && code.startsWith('accounting_')
      ? { type: 'refused', status: response.status, code } : { type: 'unknown' }
  } catch { return { type: 'unknown' } }
}
