import type { ViewOutcome } from '../shell/uiState'
import { readJson, send, type CommandContext, type CommandOutcome } from '../settings/discountLimitApi'
import {
  ADVANCE_DRAFTS_PATH, ADVANCE_MOVEMENTS_PATH, CLAIM_PAYMENTS_PATH, claimPaymentDecisionPath, decodeClaimPaymentList, ADVANCES_PATH, advancePath, claimOffsetPath, claimReceivableOffsetPath, claimPaymentPath, decodeAdvanceList,
  decodeApprovalCheck, decodeCommandApplied, decodeMovementList, movementDecisionPath,
  type AdvanceApprovalCheck, type ClaimPayment, type DecideClaimPaymentBody, type AdvanceListItem, type AdvanceMovement, type ApproveAdvanceBody, type DecideMovementBody,
  type OffsetClaimBody, type RecordClaimPaymentBody, type RecordMovementBody, type SaveAdvanceBody, type WithdrawAdvanceBody,
  type CancelAdvanceBody, type OffsetClaimWithReceivableBody,
} from './employeeAdvanceContract'

export const fetchAdvances = (companyId: string, signal?: AbortSignal): Promise<ViewOutcome<readonly AdvanceListItem[]>> =>
  readJson(ADVANCES_PATH, companyId, decodeAdvanceList, signal)
export const fetchApprovalCheck = (companyId: string, advanceId: string, signal?: AbortSignal): Promise<ViewOutcome<AdvanceApprovalCheck>> =>
  readJson(`${advancePath(advanceId)}/approval-check`, companyId, decodeApprovalCheck, signal)
export const fetchMovements = (companyId: string, signal?: AbortSignal): Promise<ViewOutcome<readonly AdvanceMovement[]>> =>
  readJson(ADVANCE_MOVEMENTS_PATH, companyId, decodeMovementList, signal)
export const fetchClaimPayments = (companyId: string, signal?: AbortSignal): Promise<ViewOutcome<readonly ClaimPayment[]>> =>
  readJson(CLAIM_PAYMENTS_PATH, companyId, decodeClaimPaymentList, signal)

const post = (path: string, context: CommandContext, body: object): Promise<CommandOutcome<true>> =>
  send('POST', path, context, body, 200, decodeCommandApplied)
export const saveAdvance = (context: CommandContext, body: SaveAdvanceBody) => post(ADVANCE_DRAFTS_PATH, context, body)
export const approveAdvance = (context: CommandContext, body: ApproveAdvanceBody) => post(`${advancePath(body.advanceId)}/approve`, context, body)
export const withdrawAdvance = (context: CommandContext, body: WithdrawAdvanceBody) => post(`${advancePath(body.advanceId)}/withdraw`, context, body)
/** FNS-D252: a second person cancels an approved, unpaid advance; reverses an approved cash payment from the wrong account. */
export const cancelAdvance = (context: CommandContext, body: CancelAdvanceBody) => post(`${advancePath(body.advanceId)}/cancel`, context, body)
export const recordMovement = (context: CommandContext, body: RecordMovementBody) => post(`${advancePath(body.advanceId)}/movements`, context, body)
export const decideMovement = (context: CommandContext, body: DecideMovementBody) => post(movementDecisionPath(body.movementId), context, body)
export const offsetClaim = (context: CommandContext, body: OffsetClaimBody) => post(claimOffsetPath(body.claimId), context, body)
export const offsetClaimWithReceivable = (context: CommandContext, body: OffsetClaimWithReceivableBody) =>
  post(claimReceivableOffsetPath(body.claimId), context, body)
export const recordClaimPayment = (context: CommandContext, body: RecordClaimPaymentBody) => post(claimPaymentPath(body.claimId), context, body)
export const decideClaimPayment = (context: CommandContext, body: DecideClaimPaymentBody) => post(claimPaymentDecisionPath(body.movementId), context, body)
