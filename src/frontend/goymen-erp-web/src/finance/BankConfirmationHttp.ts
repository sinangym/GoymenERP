import type { ViewOutcome } from '../shell/uiState'
import { API_BASE, devHeaders } from './http'
import { decodeConfirmationList, decodeConfirmationResult, decodeReconciliation, type BankConfirmation, type BankDirection,
  type BankSource, type ConfirmationResult, type Reconciliation } from './BankConfirmationContract'
import type { Reply } from './BankStatementHttp'

const base = `${API_BASE}/finance/bank-confirmations`
const ACTOR_EXCLUDED = 'finance_bank_confirmation_actor_excluded'
/** S02 final head: 422 carries a validation refusal, or the two-person rule's refusal (Denied, actor_excluded); 403 is a missing permission. */
const refusal422 = (result: ConfirmationResult) =>
  result.outcome === 'ValidationFailed' || (result.outcome === 'Denied' && result.code === ACTOR_EXCLUDED)
const headers = (companyId: string) => ({ ...devHeaders(), 'X-Company-Id': companyId, Accept: 'application/json' })

async function read<T>(url: string, companyId: string, decode: (body: unknown) => T | null, signal?: AbortSignal): Promise<ViewOutcome<T>> {
  try {
    const response = await fetch(url, { headers: headers(companyId), cache: 'no-store', signal })
    if (response.status !== 200) return { type: 'http', status: response.status }
    let body: unknown
    try { body = await response.json() } catch { return { type: 'malformed' } }
    if (signal?.aborted) return { type: 'fence-stale' }
    const data = decode(body)
    return data === null ? { type: 'malformed' } : { type: 'ok-single', data }
  } catch { return signal?.aborted ? { type: 'fence-stale' } : navigator.onLine ? { type: 'network-error' } : { type: 'offline' } }
}

async function post(url: string, companyId: string, key: string, body: unknown): Promise<Reply<ConfirmationResult>> {
  try {
    const response = await fetch(url, { method: 'POST', cache: 'no-store', body: JSON.stringify(body),
      headers: { ...headers(companyId), 'Content-Type': 'application/json', 'Idempotency-Key': key } })
    if ([400, 401, 403, 404, 415].includes(response.status)) return { kind: 'refused', status: response.status }
    if (![200, 409, 422].includes(response.status)) return { kind: 'unknown' }
    const result = decodeConfirmationResult(await response.json())
    if (result === null || result.replayed !== (response.headers.get('Idempotency-Replayed') === 'true')
      || (response.status === 200) !== (result.outcome === 'Succeeded')
      || (response.status === 422) !== refusal422(result)) return { kind: 'unknown' }
    return { kind: 'answered', result }
  } catch { return { kind: 'unknown' } }
}

export const fetchConfirmations = (companyId: string, signal?: AbortSignal): Promise<ViewOutcome<readonly BankConfirmation[]>> =>
  read(base, companyId, decodeConfirmationList, signal)

export const fetchReconciliation = (companyId: string, bankAccountId: string, from: string, to: string, signal?: AbortSignal): Promise<ViewOutcome<Reconciliation>> =>
  read(`${base}/reconciliation?bankAccountId=${encodeURIComponent(bankAccountId)}&from=${encodeURIComponent(from)}&to=${encodeURIComponent(to)}`,
    companyId, (body) => decodeReconciliation(body, bankAccountId), signal)

export interface RecordConfirmationRequest {
  readonly confirmationId: string; readonly sourceKind: BankSource; readonly sourceId: string; readonly bankAccountId: string
  readonly referenceNo: string; readonly lineNo: number | null; readonly transactionOn: string; readonly requestReuse: boolean
  readonly amount: string | null; readonly direction: BankDirection | null
  /** FNS-D291: required by the server only for another line of the number or a look-alike with the same amount and direction. */
  readonly similarReason: string | null
}
export const recordConfirmation = (companyId: string, key: string, request: RecordConfirmationRequest) => post(base, companyId, key, request)
export const decideConfirmation = (companyId: string, key: string, request: { readonly confirmationId: string; readonly expectedVersion: string;
  readonly confirm: boolean; readonly reason: string | null }) =>
  post(`${base}/${encodeURIComponent(request.confirmationId)}/decision`, companyId, key, request)
export const openReuse = (companyId: string, key: string, request: { readonly confirmationId: string; readonly expectedVersion: string; readonly reason: string }) =>
  post(`${base}/${encodeURIComponent(request.confirmationId)}/reuse-opening`, companyId, key, request)
/** inceleme: revoke a confirmed number whose source took no bank effect (another person than its recorder, with a reason). */
export const revokeConfirmation = (companyId: string, key: string, request: { readonly confirmationId: string; readonly expectedVersion: string; readonly reason: string }) =>
  post(`${base}/${encodeURIComponent(request.confirmationId)}/revocation`, companyId, key, request)
