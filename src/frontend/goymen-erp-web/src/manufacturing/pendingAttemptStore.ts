/**
 * One outstanding command per screen slot, kept OUTSIDE the component: an attempt whose outcome is unknown outlives a remount,
 * so only its same frozen snapshot can be sent again. Memory only; a page reload ends it.
 */
export interface PendingAttempt {
  readonly snapshot: { readonly idempotencyKey: string }
}

export function createPendingAttemptStore<T extends PendingAttempt>() {
  const store = new Map<string, T>()
  return {
    recall: (key: string | null): T | null => (key === null ? null : (store.get(key) ?? null)),
    /** Reserved BEFORE the request leaves, so an unmount mid-flight cannot lose it. */
    reserve: (key: string | null, pending: T): void => {
      if (key !== null) store.set(key, pending)
    },
    /** Releases exactly this snapshot, never whatever newer one holds the slot. */
    release: (key: string | null, idempotencyKey: string): void => {
      if (key !== null && store.get(key)?.snapshot.idempotencyKey === idempotencyKey) store.delete(key)
    },
    /** Test isolation only. */
    clear: (): void => store.clear(),
  }
}
