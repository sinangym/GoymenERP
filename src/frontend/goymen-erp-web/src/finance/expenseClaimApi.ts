/**
 * İP-15 / FNS-D142 client — reads the claims, the entry choices and one claim; saves a draft, submits or withdraws through
 * the shared transport (`readJson` / `send`). Every command answers the stored claim on 200.
 */

import type { ViewOutcome } from '../shell/uiState'
import { readJson, send, type CommandContext, type CommandOutcome } from '../settings/discountLimitApi'
import {
  EXPENSE_CLAIMS_PATH,
  EXPENSE_CLAIM_CHOICES_PATH,
  EXPENSE_CLAIM_DRAFTS_PATH,
  decodeExpenseClaim,
  decodeExpenseClaimChoices,
  decodeExpenseClaimCommand,
  decodeExpenseClaimDecisionView,
  expenseClaimDecisionViewPath,
  type ExpenseClaimDecisionView,
  decodeExpenseClaimList,
  expenseClaimActionPath,
  type ExpenseClaimAction,
  expenseClaimPath,
  type ChangeExpenseClaimBody,
  type ExpenseClaim,
  type ExpenseClaimChoices,
  type ExpenseClaimSummary,
  type SaveExpenseClaimBody,
} from './expenseClaimContract'

export function fetchExpenseClaims(companyId: string, signal?: AbortSignal): Promise<ViewOutcome<readonly ExpenseClaimSummary[]>> {
  return readJson(EXPENSE_CLAIMS_PATH, companyId, decodeExpenseClaimList, signal)
}

export function fetchExpenseClaimChoices(companyId: string, signal?: AbortSignal): Promise<ViewOutcome<ExpenseClaimChoices>> {
  return readJson(EXPENSE_CLAIM_CHOICES_PATH, companyId, decodeExpenseClaimChoices, signal)
}

export function fetchExpenseClaim(companyId: string, claimId: string, signal?: AbortSignal): Promise<ViewOutcome<ExpenseClaim>> {
  return readJson(expenseClaimPath(claimId), companyId, decodeExpenseClaim, signal)
}

/** The approver's read-only view of a waiting claim (no own or manage name needed; approve only). */
export function fetchExpenseClaimDecisionView(companyId: string, claimId: string, signal?: AbortSignal): Promise<ViewOutcome<ExpenseClaimDecisionView>> {
  return readJson(expenseClaimDecisionViewPath(claimId), companyId, decodeExpenseClaimDecisionView, signal)
}

export function saveExpenseClaimDraft(context: CommandContext, body: SaveExpenseClaimBody, signal?: AbortSignal): Promise<CommandOutcome<ExpenseClaim>> {
  return send<ExpenseClaim>('POST', EXPENSE_CLAIM_DRAFTS_PATH, context, body, 200, decodeExpenseClaimCommand, signal)
}

export function changeExpenseClaim(
  context: CommandContext,
  action: ExpenseClaimAction,
  body: ChangeExpenseClaimBody,
  signal?: AbortSignal,
): Promise<CommandOutcome<ExpenseClaim>> {
  return send<ExpenseClaim>('POST', expenseClaimActionPath(body.claimId, action), context, body, 200, decodeExpenseClaimCommand, signal)
}
