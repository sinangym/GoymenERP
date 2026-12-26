/**
 * UI-70b S-10 — the notice of a customer return attempt: the shared Sales attempt sentences (./poolAttempt.ts), with the
 * S-10 reason appended to a refusal that carries an S-10 code (the shared codes already carry their own reason there).
 *
 * A finalization refused with 503 `sales_customer_return_finance_port_unavailable` stays an unresolved attempt — the
 * house rule for every 5xx: the key is kept and only the same send may follow — but it says WHY (SAT-D294: no Finance
 * port is registered, so the return did not finalize).
 *
 * A rejection or cancellation refused with 422 `sales_approval_reason_too_long` says the reason was too long (the shared Sales
 * sentence speaks of a rejection only).
 */
import type { CustomerReturnMutation } from './customerReturnApi'
import { SALES_PROBLEM_CODE } from './contract'
import { CUSTOMER_RETURN_PROBLEM_CODE, CUSTOMER_RETURN_TEXT, customerReturnOwnProblemText } from './customerReturnText'
import type { OrderAttemptState } from './orderAttempt'
import { poolNotice, type PoolNotice } from './poolAttempt'

export function customerReturnNotice<P>(
  state: OrderAttemptState<P, CustomerReturnMutation>,
  options: {
    readonly noun: string
    readonly onRecord: boolean
    readonly blockedChange: boolean
    readonly completed: (result: CustomerReturnMutation) => string
    /** The problem code of the last 5xx answer, which the attempt machine does not keep. */
    readonly serviceCode: string | null
  },
): PoolNotice | null {
  if (
    state.phase === 'unknown'
    && state.reason === 'service-unavailable'
    && !options.blockedChange
    && options.serviceCode === CUSTOMER_RETURN_PROBLEM_CODE.financePortUnavailable
  ) {
    return { message: CUSTOMER_RETURN_TEXT.detail.financePortUnavailable, role: 'alert', offerRetry: true }
  }
  // SAT-D554: the warehouse's accepted quantity could not be read, so the approval was not recorded; say that, not only "unknown".
  if (
    state.phase === 'unknown'
    && state.reason === 'service-unavailable'
    && !options.blockedChange
    && options.serviceCode === CUSTOMER_RETURN_PROBLEM_CODE.acceptedUnreadable
  ) {
    return { message: customerReturnOwnProblemText(options.serviceCode)!, role: 'alert', offerRetry: true }
  }
  const base = poolNotice(state, options)
  if (base === null || state.phase !== 'failed' || state.unresolvedSince !== undefined) return base
  // 422 `sales_approval_reason_too_long` on a rejection or a cancellation: the shared sentence names a rejection only.
  if (state.problem?.code === SALES_PROBLEM_CODE.approvalReasonTooLong) {
    return { ...base, message: CUSTOMER_RETURN_TEXT.detail.reasonTooLongServer }
  }
  const reason = customerReturnOwnProblemText(state.problem?.code ?? null)
  return reason === null ? base : { ...base, message: `${base.message} ${reason}` }
}
