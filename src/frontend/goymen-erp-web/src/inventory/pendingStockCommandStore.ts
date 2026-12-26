import { isGuid } from './labelTransformationContract'
import type { RecordedByViewerKind } from './recordedByViewerStore'

/** What every count and scrap command that was sent keeps until its outcome is known. */
interface PendingStockCommand { readonly kind: 'record' | 'decide'; readonly idempotencyKey: string; readonly payload: object }

/**
 * One count or scrap command whose outcome is not known yet, remembered per actor, company and label. No session is in the key: a person whose
 * session ended before the answer came signs in again and resends exactly the same key and payload. Another person never sees it.
 */
export function pendingStockCommandKey(kind: RecordedByViewerKind, actorId: string | null, companyId: string, labelId: string): string | null {
  return actorId === null || actorId.length === 0 ? null : `goymen.inventory.pending-command.v1:${kind}:${actorId}:${companyId}:${labelId}`
}

/** `idMember` names the record's own id: the payload's of a record, the command's of a decision. */
export function recallPendingStockCommand<T extends PendingStockCommand>(key: string | null, idMember: 'countId' | 'scrapId'): T | null {
  if (key === null) return null
  try {
    const value: unknown = JSON.parse(sessionStorage.getItem(key) ?? 'null')
    if (typeof value !== 'object' || value === null) return null
    const { kind, idempotencyKey, payload } = value as Partial<PendingStockCommand>
    if (!isGuid(idempotencyKey) || typeof payload !== 'object' || payload === null) return null
    const owner: object = kind === 'record' ? payload : value
    return (kind === 'record' || kind === 'decide') && isGuid((owner as Record<string, unknown>)[idMember]) ? value as T : null
  } catch { return null }
}

export function reservePendingStockCommand(key: string | null, value: PendingStockCommand): void {
  if (key === null) return
  try { sessionStorage.setItem(key, JSON.stringify(value)) } catch { /* the open panel still holds it */ }
}

export function releasePendingStockCommand(key: string | null): void {
  if (key === null) return
  try { sessionStorage.removeItem(key) } catch { /* no-op */ }
}
