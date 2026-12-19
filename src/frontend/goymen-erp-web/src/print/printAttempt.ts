import type { PrintCommand } from './printApi'

/**
 * A print command whose outcome is unknown keeps the SAME Idempotency-Key and payload for its retry (ERP-000E), bound to
 * actor/session/company, across route unmounts. Settled (applied or definitely refused) → released.
 */
export interface PrintAttempt {
  readonly key: string
  readonly command: PrintCommand
  readonly sending: boolean
  readonly unresolved: boolean
}

const entries = new Map<string, PrintAttempt>()
const listeners = new Set<() => void>()
const notify = () => listeners.forEach((listener) => listener())

export const printAttempt = (binding: string): PrintAttempt | null => entries.get(binding) ?? null
export function subscribePrintAttempt(listener: () => void) {
  listeners.add(listener)
  return () => { listeners.delete(listener) }
}

/** Starts a new attempt unless one is pending for this binding (then that one must be resolved first). */
export function startPrintAttempt(binding: string, command: PrintCommand): PrintAttempt | null {
  if (entries.has(binding)) return null
  const attempt = { key: crypto.randomUUID(), command, sending: false, unresolved: false }
  entries.set(binding, attempt)
  notify()
  return attempt
}

export function beginPrintFlight(binding: string): PrintAttempt | null {
  const current = entries.get(binding)
  if (current === undefined || current.sending) return null
  const next = { ...current, sending: true }
  entries.set(binding, next)
  notify()
  return next
}

export function endPrintFlight(binding: string, settled: boolean) {
  const current = entries.get(binding)
  if (current === undefined) return
  if (settled) entries.delete(binding)
  else entries.set(binding, { ...current, sending: false, unresolved: true })
  notify()
}

/** After an unknown send, a 401/403 or a code-less 400/404/415 says nothing about that send: keep the key. */
export function refusalSettlesPrintAttempt(attempt: PrintAttempt, status: number, code: string | null): boolean {
  if (!attempt.unresolved) return true
  if (status === 401 || status === 403) return false
  return !([400, 404, 415].includes(status) && code === null)
}

/** Test seam only. */
export function clearPrintAttempts() {
  entries.clear()
  notify()
}
