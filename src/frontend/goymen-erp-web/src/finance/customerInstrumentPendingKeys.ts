/**
 * P2-f1a — the endorsement's pending Idempotency-Key store. An unknown outcome (no answer, an undecodable answer) keeps the
 * key across a reload of the same session, so a retry of the same endorsement can never close the receivable twice: the
 * server answers it with the first result. A definite answer (applied or refused) releases the key.
 *
 * Store key: `goymen.finance.customer-instrument.endorse.v1:<sessionEpoch>:<actorId>:<companyId>:<instrumentId>`; the
 * stored value is the key and the fingerprint of the request it was reserved for (another request gets a new key).
 */

const KEY_RE = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i

export interface EndorseKeyBinding {
  readonly sessionEpoch: number
  readonly actorId: string
  readonly companyId: string
}

export function endorseKeyStoreKey(binding: EndorseKeyBinding, instrumentId: string): string {
  return `goymen.finance.customer-instrument.endorse.v1:${binding.sessionEpoch}:${binding.actorId}:${binding.companyId}:`
    + instrumentId.toLowerCase()
}

interface PendingKey { readonly key: string; readonly fingerprint: string }

function recall(storeKey: string): PendingKey | null {
  try {
    const raw = sessionStorage.getItem(storeKey)
    if (raw === null) return null
    const value = JSON.parse(raw) as unknown
    if (typeof value !== 'object' || value === null || Array.isArray(value)) return null
    const candidate = value as Record<string, unknown>
    return typeof candidate.key === 'string' && KEY_RE.test(candidate.key) && typeof candidate.fingerprint === 'string'
      ? { key: candidate.key, fingerprint: candidate.fingerprint } : null
  } catch {
    return null
  }
}

/** The reserved key while the SAME request is pending; otherwise a new key reserved before the request leaves. */
export function claimEndorseKey(storeKey: string, fingerprint: string): string {
  const pending = recall(storeKey)
  if (pending !== null && pending.fingerprint === fingerprint) return pending.key
  const key = globalThis.crypto.randomUUID()
  try { sessionStorage.setItem(storeKey, JSON.stringify({ key, fingerprint })) } catch { /* the caller keeps the key */ }
  return key
}

/** A definite answer releases the key it was sent with (never another request's key). */
export function releaseEndorseKey(storeKey: string, key: string): void {
  try {
    const pending = recall(storeKey)
    if (pending === null || pending.key === key) sessionStorage.removeItem(storeKey)
  } catch { /* nothing to release */ }
}
