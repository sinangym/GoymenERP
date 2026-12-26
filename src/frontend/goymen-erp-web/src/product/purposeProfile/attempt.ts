import type { ShellState } from '../../shell/shellState'
import { PURPOSE_API_BASE, type PurposeCommandOutcome } from './api'
import type { DecideRequest, PurposeMutation, ProposeRequest } from './contract'

/** A proposal or a decision; one attempt per card at a time. */
export type PurposeCommandRequest =
  | { readonly kind: 'propose'; readonly body: ProposeRequest }
  | { readonly kind: 'decide'; readonly proposalId: string; readonly body: DecideRequest }

export interface PurposeSnapshot {
  readonly binding: string; readonly companyId: string; readonly productId: string
  readonly request: PurposeCommandRequest; readonly fingerprint: string; readonly key: string
}
export type PurposeAttempt =
  | { readonly phase: 'idle' }
  | { readonly phase: 'sending'; readonly snapshot: PurposeSnapshot; readonly unresolved: boolean }
  | { readonly phase: 'unknown'; readonly snapshot: PurposeSnapshot; readonly reason: Extract<PurposeCommandOutcome, { type: 'unknown' }>['reason'] }
  | { readonly phase: 'failed'; readonly snapshot: PurposeSnapshot; readonly status: number; readonly code: string | null; readonly unresolved: boolean }
  | { readonly phase: 'completed'; readonly snapshot: PurposeSnapshot; readonly result: PurposeMutation }
const idle: PurposeAttempt = Object.freeze({ phase: 'idle' })
const records = new Map<string, PurposeAttempt>()
const listeners = new Map<string, Set<() => void>>()
export function purposeBinding(shell: ShellState, productId: string): string | null {
  const context = shell.activeContext
  return context?.scopeMode === 'single' && context.companyId !== null && !shell.sessionInvalid
    ? JSON.stringify([PURPOSE_API_BASE, shell.sessionEpoch, context.userId, context.companyId.toLowerCase(), productId.toLowerCase(), 'purpose-profile']) : null
}
export function purposeAttempt(binding: string | null): PurposeAttempt { return binding === null ? idle : records.get(binding) ?? idle }
export function subscribePurposeAttempt(binding: string | null, listener: () => void): () => void {
  if (binding === null) return () => {}
  const set = listeners.get(binding) ?? new Set<() => void>()
  set.add(listener); listeners.set(binding, set)
  return () => { set.delete(listener); if (set.size === 0) listeners.delete(binding) }
}
function publish(binding: string, value: PurposeAttempt) { records.set(binding, value); listeners.get(binding)?.forEach((listener) => listener()) }
export function purposeAttemptFrozen(value: PurposeAttempt): boolean {
  return value.phase === 'sending' || value.phase === 'unknown' || (value.phase === 'failed' && value.unresolved)
}
export function beginPurposeAttempt(binding: string | null, companyId: string, productId: string, request: PurposeCommandRequest,
  newKey: () => string = () => `purpose-${crypto.randomUUID()}`): PurposeSnapshot | null {
  if (binding === null) return null
  const current = purposeAttempt(binding)
  if (current.phase === 'sending') return null
  const fingerprint = JSON.stringify(request)
  if (purposeAttemptFrozen(current) && current.phase !== 'idle') {
    if (current.snapshot.fingerprint !== fingerprint || current.snapshot.companyId.toLowerCase() !== companyId.toLowerCase()
      || current.snapshot.productId.toLowerCase() !== productId.toLowerCase()) return null
    publish(binding, { phase: 'sending', snapshot: current.snapshot, unresolved: true })
    return current.snapshot
  }
  const snapshot = Object.freeze({ binding, companyId, productId, request: Object.freeze({ ...request }), fingerprint, key: newKey() })
  publish(binding, { phase: 'sending', snapshot, unresolved: false })
  return snapshot
}
export function finishPurposeAttempt(snapshot: PurposeSnapshot, outcome: PurposeCommandOutcome) {
  const current = purposeAttempt(snapshot.binding)
  if (current.phase === 'idle' || current.phase === 'completed' || current.snapshot.key !== snapshot.key
    || (current.phase === 'failed' && !current.unresolved)) return
  const unresolved = current.phase === 'unknown' || current.unresolved
  if (outcome.type === 'applied') publish(snapshot.binding, { phase: 'completed', snapshot, result: outcome.data })
  else if (outcome.type === 'unknown') publish(snapshot.binding, { phase: 'unknown', snapshot, reason: outcome.reason })
  else publish(snapshot.binding, { phase: 'failed', snapshot, status: outcome.status, code: outcome.code, unresolved: unresolved && !outcome.terminalReplay })
}
export function leavePurposeAttempt(binding: string | null) {
  const current = purposeAttempt(binding)
  if (binding !== null && current.phase === 'sending') publish(binding, { phase: 'unknown', snapshot: current.snapshot, reason: 'network-error' })
}
export function resetPurposeAttemptsForTests() { records.clear(); listeners.clear() }
