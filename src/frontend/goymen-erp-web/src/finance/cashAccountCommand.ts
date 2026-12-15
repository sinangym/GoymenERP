/**
 * E-18 command attempts: one Idempotency-Key per attempt, kept while the outcome is UNKNOWN (as
 * ./OpeningBalanceCommand.ts).
 *
 * - The key is reserved in `sessionStorage` under
 *   `goymen.finance.cash-account.<operation>.v1:<sessionBinding>:<actorId>:<companyId>:<target>` BEFORE the request
 *   leaves, together with the exact command it was minted for. The target is `CASH_ACCOUNT_PROPOSAL_TARGET` for a new
 *   account (one proposal form per screen) and the account for a passivation or reactivation. While `sessionBinding`
 *   is null nothing is persisted.
 * - An unknown outcome keeps the key: "resend" sends the SAME command with the SAME key, so the server answers the first
 *   attempt. While an attempt is unknown, a DIFFERENT command for the same target is not sent.
 * - Abandoning is safe: a change proposal names the account's version and the server keeps one change at a time, and a
 *   second proposal with the same live name is refused (`cash_account_name_taken`), never recorded twice.
 * - A definite answer (a decoded result or a status-only refusal) releases the key.
 */

import { useCallback, useState } from 'react'
import { generateAttemptKey } from './receiptCommand'
import type { CashAccountCommandResult } from './cashAccountContract'
import {
  sendCashAccountCommand,
  type CashAccountCommand,
  type CashAccountOperation,
  type CashAccountUnknownReason,
} from './cashAccountHttp'

export const CASH_ACCOUNT_PROPOSAL_TARGET = 'proposal'

export type CashAccountAttemptState =
  | { readonly phase: 'idle' }
  | { readonly phase: 'submitting' }
  | { readonly phase: 'unknown'; readonly reason: CashAccountUnknownReason | 'recalled' }
  | { readonly phase: 'answered'; readonly result: CashAccountCommandResult }
  | { readonly phase: 'refused'; readonly status: number }

export interface PendingCashAccountAttempt {
  readonly key: string
  readonly command: CashAccountCommand
}

const KEY_RE = /^[0-9a-f]{32}$/

export interface CashAccountAttemptBinding {
  readonly sessionBinding: string | null
  readonly actorId: string
  readonly companyId: string
}

/** `null` while the server gave no session binding: nothing is persisted then. */
export function cashAccountAttemptStoreKey(binding: CashAccountAttemptBinding, operation: CashAccountOperation,
  target: string): string | null {
  if (binding.sessionBinding === null || binding.sessionBinding.length === 0) return null
  return `goymen.finance.cash-account.${operation}.v1:${binding.sessionBinding}:${binding.actorId}:` +
    `${binding.companyId}:${target}`
}

function decodePending(value: unknown, operation: CashAccountOperation, target: string): PendingCashAccountAttempt | null {
  if (typeof value !== 'object' || value === null || Array.isArray(value)) return null
  const candidate = value as { key?: unknown; command?: unknown }
  if (typeof candidate.key !== 'string' || !KEY_RE.test(candidate.key)) return null
  const command = candidate.command as { operation?: unknown; body?: unknown; accountId?: unknown } | null | undefined
  if (typeof command !== 'object' || command === null || command.operation !== operation) return null
  if (typeof command.body !== 'object' || command.body === null || Array.isArray(command.body)) return null
  const named = operation === 'propose' ? CASH_ACCOUNT_PROPOSAL_TARGET : command.accountId
  if (named !== target) return null
  return { key: candidate.key, command: command as CashAccountCommand }
}

export function recallCashAccountAttempt(storeKey: string, operation: CashAccountOperation,
  target: string): PendingCashAccountAttempt | null {
  try {
    const raw = sessionStorage.getItem(storeKey)
    return raw === null ? null : decodePending(JSON.parse(raw), operation, target)
  } catch {
    return null
  }
}

function reserve(storeKey: string | null, attempt: PendingCashAccountAttempt): void {
  if (storeKey === null) return
  try {
    sessionStorage.setItem(storeKey, JSON.stringify(attempt))
  } catch {
    // Storage refused: the attempt still lives in the component's state for this screen.
  }
}

function release(storeKey: string | null, operation: CashAccountOperation, target: string, key: string): void {
  if (storeKey === null) return
  try {
    const current = recallCashAccountAttempt(storeKey, operation, target)
    if (current === null || current.key === key) sessionStorage.removeItem(storeKey)
  } catch {
    // Nothing to release.
  }
}

const sameCommand = (a: CashAccountCommand, b: CashAccountCommand) => JSON.stringify(a) === JSON.stringify(b)

export type CashAccountSubmitResult = 'started' | 'blocked'

export interface CashAccountAttempt {
  readonly state: CashAccountAttemptState
  /** The command an unknown attempt holds (recalled or sent), shown so the person knows what a resend repeats. */
  readonly pending: PendingCashAccountAttempt | null
  readonly submit: (command: CashAccountCommand) => Promise<CashAccountSubmitResult>
  readonly resend: () => Promise<void>
  readonly abandon: () => void
  readonly reset: () => void
}

export function useCashAccountAttempt(binding: CashAccountAttemptBinding | null, operation: CashAccountOperation,
  target: string, onSettled?: (result: CashAccountCommandResult) => void): CashAccountAttempt {
  const companyId = binding?.companyId ?? null
  const storeKey = binding === null ? null : cashAccountAttemptStoreKey(binding, operation, target)
  const [pending, setPending] = useState<PendingCashAccountAttempt | null>(() =>
    storeKey === null ? null : recallCashAccountAttempt(storeKey, operation, target))
  const [state, setState] = useState<CashAccountAttemptState>(() =>
    pending === null ? { phase: 'idle' } : { phase: 'unknown', reason: 'recalled' })

  const run = useCallback(async (attempt: PendingCashAccountAttempt) => {
    if (companyId === null) return
    reserve(storeKey, attempt)
    setPending(attempt)
    setState({ phase: 'submitting' })
    const reply = await sendCashAccountCommand(companyId, attempt.command, attempt.key)
    if (reply.kind === 'unknown') {
      setState({ phase: 'unknown', reason: reply.reason })
      return
    }
    release(storeKey, operation, target, attempt.key)
    setPending(null)
    if (reply.kind === 'refused') {
      setState({ phase: 'refused', status: reply.status })
      return
    }
    setState({ phase: 'answered', result: reply.result })
    onSettled?.(reply.result)
  }, [companyId, onSettled, operation, storeKey, target])

  const submit = useCallback(async (command: CashAccountCommand): Promise<CashAccountSubmitResult> => {
    if (companyId === null || state.phase === 'submitting') return 'blocked'
    if (pending !== null) {
      if (!sameCommand(pending.command, command)) return 'blocked'
      await run(pending)
      return 'started'
    }
    await run({ key: generateAttemptKey(), command })
    return 'started'
  }, [companyId, pending, run, state.phase])

  const resend = useCallback(async () => {
    if (pending !== null && state.phase !== 'submitting') await run(pending)
  }, [pending, run, state.phase])

  const abandon = useCallback(() => {
    if (pending !== null) release(storeKey, operation, target, pending.key)
    setPending(null)
    setState({ phase: 'idle' })
  }, [operation, pending, storeKey, target])

  const reset = useCallback(() => {
    if (pending === null) setState({ phase: 'idle' })
  }, [pending])

  return { state, pending, submit, resend, abandon, reset }
}
