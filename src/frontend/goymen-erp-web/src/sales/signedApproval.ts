import { decodeProblem, salesDraftDetailPath, REPLAY_HEADER, ORIGINAL_CORRELATION_HEADER } from './contract'
import { isReferenceId, isVersionString } from './wirePrimitives'
import { developmentIdentityHeaderEnabled } from '../shell/authMode'
import type { OrderCommandOutcome, OrderAttemptSnapshot } from './orderAttempt'
import type { ViewOutcome } from '../shell/uiState'

export interface SignedApproval {
  readonly id: string; readonly orderId: string; readonly orderRevision: string
  readonly documentId: string; readonly documentVersionNo: number; readonly documentSha256: string
  readonly state: 'Active' | 'Passive'; readonly version: string; readonly recordedBy: string; readonly recordedAtUtc: string
  readonly deactivationKind: 'Withdrawn' | 'Superseded' | null; readonly deactivatedBy: string | null
  readonly deactivatedAtUtc: string | null; readonly deactivationReason: string | null; readonly supersededById: string | null
}
export interface SignedApprovals {
  readonly orderId: string; readonly orderVersion: string; readonly orderRevision: string
  readonly signedApprovalReceived: boolean; readonly active: SignedApproval | null
  readonly items: readonly SignedApproval[]; readonly customerAccepted: boolean
}
export type SignedApprovalCommand = {
  readonly documentId: string; readonly expectedOrderVersion: string
  readonly expectedDocumentVersionNo: number; readonly expectedDocumentSha256: string
} | { readonly expectedVersion: string; readonly reason: string }
export const signedApprovalsPath = (id: string) => `${salesDraftDetailPath(id)}/signed-approvals`
const object = (v: unknown): v is Record<string, unknown> => typeof v === 'object' && v !== null && !Array.isArray(v)
const exact = (v: Record<string, unknown>, keys: string[]) => Object.keys(v).length === keys.length && keys.every(k => Object.hasOwn(v, k))
const revision = (v: unknown): v is string => typeof v === 'string' && /^Rev\.(?:0|[1-9][0-9]*)$/.test(v)
const text = (v: unknown): v is string => typeof v === 'string' && v.trim().length > 0
const utc = (v: unknown): v is string => typeof v === 'string' && /^\d{4}-\d{2}-\d{2}T.+(?:Z|\+00:00)$/.test(v) && Number.isFinite(Date.parse(v))
function item(v: unknown, orderId: string): v is SignedApproval {
  if (!object(v) || !exact(v, ['id','orderId','orderRevision','documentId','documentVersionNo','documentSha256','state','version','recordedBy','recordedAtUtc','deactivationKind','deactivatedBy','deactivatedAtUtc','deactivationReason','supersededById'])) return false
  if (!isReferenceId(v.id) || v.orderId !== orderId || !revision(v.orderRevision) || !isReferenceId(v.documentId)
    || !Number.isInteger(v.documentVersionNo) || (v.documentVersionNo as number) < 1 || (v.documentVersionNo as number) > 2147483647
    || typeof v.documentSha256 !== 'string' || !/^[a-f0-9]{64}$/.test(v.documentSha256)
    || !isVersionString(v.version) || !text(v.recordedBy) || !utc(v.recordedAtUtc)) return false
  if (v.state === 'Active') return v.deactivationKind === null && v.deactivatedBy === null && v.deactivatedAtUtc === null && v.deactivationReason === null && v.supersededById === null
  return v.state === 'Passive' && text(v.deactivatedBy) && utc(v.deactivatedAtUtc) && (
    v.deactivationKind === 'Withdrawn' && text(v.deactivationReason) && v.supersededById === null
    || v.deactivationKind === 'Superseded' && v.deactivationReason === null && isReferenceId(v.supersededById))
}
export function decodeSignedApprovals(v: unknown, orderId: string): SignedApprovals | null {
  if (!object(v) || !exact(v, ['orderId','orderVersion','orderRevision','signedApprovalReceived','active','items','customerAccepted'])
    || v.orderId !== orderId || !isReferenceId(v.orderId) || !isVersionString(v.orderVersion) || !revision(v.orderRevision)
    || typeof v.signedApprovalReceived !== 'boolean' || typeof v.customerAccepted !== 'boolean'
    || !Array.isArray(v.items) || v.items.length > 50 || !v.items.every(x => item(x, orderId))) return null
  const items = v.items as SignedApproval[]
  if (new Set(items.map(x => x.id)).size !== items.length) return null
  const activeItems = items.filter(x => x.state === 'Active')
  if (v.active === null) {
    if (activeItems.length !== 0 || v.signedApprovalReceived) return null
  } else {
    const active = v.active
    if (!item(active, orderId) || active.state !== 'Active' || activeItems.length !== 1
      || Object.keys(active).some(key => (active as unknown as Record<string, unknown>)[key] !== (activeItems[0] as unknown as Record<string, unknown>)[key])
      || v.signedApprovalReceived && active.orderRevision !== v.orderRevision) return null
  }
  return v as unknown as SignedApprovals
}
const API_BASE = (import.meta.env.VITE_API_BASE_URL as string | undefined) ?? '/api/v1'
function headers(company: string): Record<string, string> {
  return { 'X-Company-Id': company, Accept: 'application/json', ...(developmentIdentityHeaderEnabled()
    ? { 'X-Development-User': (import.meta.env.VITE_DEV_USER as string | undefined) ?? 'company-a-user' } : {}) }
}
async function readBody(response: Response): Promise<unknown> { try { return await response.json() } catch { return null } }
export async function fetchSignedApprovals(orderId: string, company: string, signal: AbortSignal): Promise<ViewOutcome<SignedApprovals>> {
  try {
    const response = await fetch(`${API_BASE}${signedApprovalsPath(orderId)}`, { headers: headers(company), signal })
    const body = await readBody(response)
    if (response.status !== 200) return { type: 'http', status: response.status }
    const data = decodeSignedApprovals(body, orderId)
    return data === null ? { type: 'malformed' } : { type: 'ok-single', data }
  } catch { return signal.aborted ? { type: 'fence-stale' } : { type: navigator.onLine ? 'network-error' : 'offline' } }
}
export async function sendSignedApproval(orderId: string, snapshot: OrderAttemptSnapshot<SignedApprovalCommand>, signal: AbortSignal): Promise<OrderCommandOutcome<SignedApprovals>> {
  try {
    const response = await fetch(`${API_BASE}${snapshot.path}`, { method: 'POST', signal,
      headers: { ...headers(snapshot.companyId), 'Content-Type': 'application/json', 'Idempotency-Key': snapshot.key, 'X-Correlation-Id': snapshot.key },
      body: JSON.stringify(snapshot.payload) })
    const body = await readBody(response)
    const successStatus = 'documentId' in snapshot.payload ? 201 : 200
    if (response.status !== successStatus) return { type: 'http', status: response.status, problem: decodeProblem(body, response.status) }
    const replay = response.headers.get(REPLAY_HEADER)
    if (replay !== null && replay !== 'true' && replay !== 'false' || replay === 'true' && !text(response.headers.get(ORIGINAL_CORRELATION_HEADER))) return { type: 'malformed' }
    const data = decodeSignedApprovals(body, orderId)
    if (data === null) return { type: 'malformed' }
    const payload = snapshot.payload
    if ('documentId' in payload && !data.items.some(x => x.documentId === payload.documentId
      && x.documentVersionNo === payload.expectedDocumentVersionNo && x.documentSha256 === payload.expectedDocumentSha256)) return { type: 'malformed' }
    if ('expectedVersion' in payload) {
      const id = snapshot.path.split('/').at(-2)
      if (!data.items.some(x => x.id === id && x.state === 'Passive' && x.deactivationKind === 'Withdrawn' && x.deactivationReason === payload.reason)) return { type: 'malformed' }
    }
    return { type: 'succeeded', data }
  } catch { return { type: signal.aborted ? 'aborted' : navigator.onLine ? 'network-error' : 'offline' } }
}
