/**
 * İP-17 K1c — the outstanding Mikro aktarım command of a slot, kept OUTSIDE the component (memory only).
 *
 * An unknown outcome (no answer, 5xx, unreadable) may have been stored; the only safe retry re-sends the SAME frozen
 * request under the SAME key (ADR-011). The slot is keyed `goymen.accounting.mikro-export.<action>.v1:<epoch>:<actor>:
 * <company>[:<journal>]`, so it never crosses a session, actor or company, survives a remount and ends on reload.
 */

export type MikroPendingAction = 'prepare' | 'batch' | 'reevaluate'

export interface MikroPendingCommand<T> {
  readonly idempotencyKey: string
  readonly request: T
}

const store = new Map<string, MikroPendingCommand<unknown>>()

export function mikroPendingKey(action: MikroPendingAction, sessionEpoch: number, actorId: string | null, companyId: string | null,
  journalId?: string): string | null {
  if (actorId === null || companyId === null) return null
  const base = `goymen.accounting.mikro-export.${action}.v1:${sessionEpoch}:${actorId}:${companyId}`
  return journalId === undefined ? base : `${base}:${journalId}`
}

export function recallMikroPending<T>(key: string | null): MikroPendingCommand<T> | null {
  return key === null ? null : ((store.get(key) as MikroPendingCommand<T> | undefined) ?? null)
}

/** Reserved BEFORE the request leaves, so an unmount mid-flight cannot lose it. */
export function reserveMikroPending<T>(key: string | null, pending: MikroPendingCommand<T>): void {
  if (key !== null) store.set(key, pending)
}

/** Releases exactly this key's request (a settled answer: applied or a definite refusal). */
export function releaseMikroPending(key: string | null, idempotencyKey: string): void {
  if (key !== null && store.get(key)?.idempotencyKey === idempotencyKey) store.delete(key)
}

/** Test isolation only. */
export function clearMikroPending(): void {
  store.clear()
}
