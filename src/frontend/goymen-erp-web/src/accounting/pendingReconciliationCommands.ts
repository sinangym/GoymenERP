/**
 * The one outstanding control-account command of the reconciliation screen, kept OUTSIDE the component
 * (the `pendingPeriodCommands` pattern).
 *
 * A command whose outcome is unknown may have been stored. Re-sending the frozen attempt — same idempotency key, same
 * body — is answered as the same command; a fresh attempt would be a second one. So the attempt lives here until the
 * server settles it, keyed `goymen.accounting.subledger-control-account.v1:<sessionEpoch>:<actorId>:<companyId>`:
 * it survives a remount and never crosses into another session, actor or company. Memory only: nothing is written to
 * web storage, and a page reload ends it (the list then shows whether the command took effect).
 */

import type { ControlAccountAttempt } from './reconciliationApi'

const store = new Map<string, ControlAccountAttempt>()

export function pendingControlAccountKey(sessionEpoch: number, actorId: string | null, companyId: string | null): string | null {
  if (actorId === null || actorId === '' || companyId === null || companyId === '') return null
  return `goymen.accounting.subledger-control-account.v1:${sessionEpoch}:${actorId}:${companyId}`
}

export function recallPendingControlAccountCommand(key: string | null): ControlAccountAttempt | null {
  return key === null ? null : (store.get(key) ?? null)
}

/** Reserved BEFORE the request leaves, so an unmount mid-flight cannot lose it. */
export function reservePendingControlAccountCommand(key: string | null, attempt: ControlAccountAttempt): void {
  if (key !== null) store.set(key, attempt)
}

/** Releases exactly this attempt, never a newer one holding the slot. */
export function releasePendingControlAccountCommand(key: string | null, idempotencyKey: string): void {
  if (key !== null && store.get(key)?.idempotencyKey === idempotencyKey) store.delete(key)
}

/** Test isolation only. */
export function clearPendingControlAccountCommands(): void {
  store.clear()
}
