/**
 * AG-079 / AG-108 (SAT-D524, K-04): the bağlantı of one sales contract — committed, bound (product determined) and remaining
 * quantity, the bound order lines with their revision history, and the record / bind / revise / withdraw commands.
 *
 * Every number is the server's text; the screen computes nothing. A bind or revision above the bağlantı is the server's refusal and
 * is shown as "ayrı ticari revizyon gerekir". A command of unknown outcome (offline, network error, malformed answer, 502/503/504)
 * keeps its key in memory and is retried only with the same key and body.
 *
 * Mounted inside the contract card of S-11 (Sales shell contract 1.39) under the contract read; writes follow the create control.
 */
import { useId, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { decodeProblem } from './contract'
import { QuantityBucketsTable } from './QuantityBucketsTable'
import { isNonZeroDecimalText } from './contract'
import { compareDecimalText } from './sourcePlan'
import { QUANTITY_BUCKETS_TEXT } from './salesText'
import { formatInstant } from './format'
import { generateOrderAttemptKey, type OrderCommandOutcome } from './orderAttempt'
import { SALES_CONTRACT_INCREASE_APPROVE_CAPABILITY } from './capabilities'
import { SALES_CONTRACT_CAPABILITY } from './salesContract'
import {
  bindSalesContractAllocation,
  decideSalesContractIncrease,
  proposeSalesContractIncrease,
  fetchSalesContractCommitment,
  recordSalesContractCommitment,
  reviseSalesContractAllocation,
  withdrawSalesContractAllocation,
  type BindAllocationBody,
  type DecideIncreaseBody,
  type ProposeIncreaseBody,
  type CommitmentMutation,
  type RecordCommitmentBody,
  type ReviseAllocationBody,
  type SalesContractCommitment,
  type WithdrawAllocationBody,
} from './salesContractCommitment'
import { SALES_CONTRACT_COMMITMENT_TEXT as T } from './salesContractCommitmentText'
import { useShellState } from '../shell/shellContext'
import { contextKey, contextKeyString, hasCapability } from '../shell/shellState'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { Button } from '../ui/Button'
import pages from './SalesPages.module.css'

/** One command in flight or of unknown outcome: retried only with the same key and the same body. */
export type PendingCommitmentAction =
  | { readonly kind: 'record'; readonly key: string; readonly payload: RecordCommitmentBody }
  | { readonly kind: 'bind'; readonly key: string; readonly payload: BindAllocationBody }
  | { readonly kind: 'revise'; readonly key: string; readonly allocationId: string; readonly payload: ReviseAllocationBody }
  | { readonly kind: 'withdraw'; readonly key: string; readonly allocationId: string; readonly payload: WithdrawAllocationBody }
  | { readonly kind: 'propose-increase'; readonly key: string; readonly payload: ProposeIncreaseBody }
  | { readonly kind: 'decide-increase'; readonly key: string; readonly proposalId: string; readonly decision: 'approval' | 'rejection';
      readonly payload: DecideIncreaseBody }

/**
 * R6: the shell control for deciding a bağlantı increase (Sales shell contract 1.39), published beside the contract read to an
 * actor holding sales.contracts.commitment.increase.approve — registered, granted to no role (which role decides is NEEDS-SINAN),
 * so the decision buttons stay hidden for everyone until a grant is decided.
 */
export const SALES_CONTRACT_INCREASE_DECIDE_CAPABILITY = SALES_CONTRACT_INCREASE_APPROVE_CAPABILITY

const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i
const QUANTITY = /^(0|[1-9][0-9]*)(\.[0-9]+)?$/
const UNKNOWN_STATUSES: readonly number[] = [502, 503, 504]

const isPositiveQuantity = (text: string) => QUANTITY.test(text) && /[1-9]/.test(text)

type Notice = { readonly text: string; readonly supportCode: string | null }

/** The container: one bound company, the contract read capability; writes need the contract create capability. */
export function SalesContractCommitmentPanel({ contractId }: { readonly contractId: string }) {
  const shell = useShellState()
  const key = contextKey(shell)
  const namespace = key === null ? null : contextKeyString(key)
  const companyId = shell.activeContext?.scopeMode === 'single' ? shell.activeContext.companyId : null
  const canRead = namespace !== null && companyId !== null && hasCapability(shell, SALES_CONTRACT_CAPABILITY.list)
  const canWrite = canRead && hasCapability(shell, SALES_CONTRACT_CAPABILITY.create)
  const canDecideIncrease = canRead && hasCapability(shell, SALES_CONTRACT_INCREASE_DECIDE_CAPABILITY)
  const boundary = useAuthBoundary()
  const query = useQuery({
    queryKey: [namespace ?? 'no-context', shell.routeEntryGeneration, 'sales-contract-commitment', contractId],
    enabled: canRead,
    gcTime: 0,
    staleTime: 0,
    retry: false,
    refetchOnWindowFocus: false,
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const outcome = await fetchSalesContractCommitment(contractId, companyId as string, signal)
      if (outcome.type === 'http') boundary.report(outcome.status, snapshot)
      return signal.aborted ? { type: 'fence-stale' as const } : outcome
    },
  })

  async function send(action: PendingCommitmentAction): Promise<OrderCommandOutcome<CommitmentMutation>> {
    const snapshot = boundary.capture()
    const context = { idempotencyKey: action.key, companyId: companyId as string }
    const outcome = action.kind === 'record'
      ? await recordSalesContractCommitment(contractId, action.payload, context)
      : action.kind === 'bind'
        ? await bindSalesContractAllocation(contractId, action.payload, context)
        : action.kind === 'revise'
          ? await reviseSalesContractAllocation(contractId, action.allocationId, action.payload, context)
          : action.kind === 'withdraw'
            ? await withdrawSalesContractAllocation(contractId, action.allocationId, action.payload, context)
            : action.kind === 'propose-increase'
              ? await proposeSalesContractIncrease(contractId, action.payload, context)
              : await decideSalesContractIncrease(contractId, action.proposalId, action.decision, action.payload, context)
    if (outcome.type === 'http') boundary.report(outcome.status, snapshot)
    return outcome
  }

  if (!canRead) return null
  const data = query.data
  if (data === undefined || data.type !== 'ok-single') {
    const view = classifyOutcome(data ?? { type: 'loading' })
    return (
      <section className={pages.section} data-testid={`sales-contract-commitment-${contractId}`} aria-busy={data === undefined}>
        <h4>{T.heading}</h4>
        <StateBlock state={view} subject={T.heading} />
      </section>
    )
  }

  return (
    <CommitmentView
      contractId={contractId}
      commitment={data.data}
      canWrite={canWrite}
      canDecideIncrease={canDecideIncrease}
      send={send}
      onRecorded={() => void query.refetch()}
    />
  )
}

/** The presentational half (tested without the shell): the numbers, the history and the forms. */
export function CommitmentView({
  contractId, commitment, canWrite, canDecideIncrease = false, send, onRecorded,
}: {
  readonly contractId: string
  readonly commitment: SalesContractCommitment | null
  readonly canWrite: boolean
  readonly canDecideIncrease?: boolean
  readonly send: (action: PendingCommitmentAction) => Promise<OrderCommandOutcome<CommitmentMutation>>
  readonly onRecorded: () => void
}) {
  const formId = useId()
  const [pending, setPending] = useState<PendingCommitmentAction | null>(null)
  const [busy, setBusy] = useState(false)
  const [notice, setNotice] = useState<Notice | null>(null)
  const [unitId, setUnitId] = useState('')
  const [quantity, setQuantity] = useState('')
  const [orderId, setOrderId] = useState('')
  const [orderLineId, setOrderLineId] = useState('')
  const [bindQuantity, setBindQuantity] = useState('')
  const [increase, setIncrease] = useState({ quantity: '', reason: '' })
  const [decisionReason, setDecisionReason] = useState('')
  const [revision, setRevision] = useState<Readonly<Record<string, { quantity: string; reason: string }>>>({})
  const id = `sales-contract-commitment-${contractId}`

  async function run(action: PendingCommitmentAction) {
    setBusy(true)
    setPending(action)
    setNotice(null)
    const outcome = await send(action)
    setBusy(false)
    if (outcome.type === 'succeeded') {
      setPending(null)
      setNotice({ text: outcome.data.isReplay ? T.replayed : T.succeeded, supportCode: null })
      onRecorded()
      return
    }
    if (outcome.type === 'aborted') return
    if (outcome.type === 'http' && !UNKNOWN_STATUSES.includes(outcome.status)) {
      // A definite refusal: nothing was recorded, the key is dropped.
      setPending(null)
      setNotice(failureNotice(outcome))
      return
    }
    setNotice({ text: T.pending, supportCode: null })
  }

  function revisionOf(allocationId: string) {
    return revision[allocationId] ?? { quantity: '', reason: '' }
  }

  const locked = busy || pending !== null
  return (
    <section className={pages.section} data-testid={id} aria-labelledby={`${formId}-heading`}>
      <h4 id={`${formId}-heading`}>{T.heading}</h4>
      <p className={pages.muted}>{T.note}</p>
      {commitment === null ? <p data-testid={`${id}-none`}>{T.none}</p> : (
        <>
          <p data-testid={`${id}-numbers`}>
            {T.committed(commitment.committedQuantity)} · {T.allocated(commitment.allocatedQuantity)}
            {commitment.shippedQuantity === null ? null : ` · ${T.shipped(commitment.shippedQuantity)}`}
          </p>
          <ul data-testid={`${id}-figures`}>
            <li>{T.productUndetermined(commitment.productUndeterminedQuantity)}</li>
            {commitment.determinedNotShippedQuantity === null || commitment.notShippedQuantity === null
              ? <li role="note">{T.shippedUnknown}</li>
              : (
                <>
                  <li>{T.determinedNotShipped(commitment.determinedNotShippedQuantity)}</li>
                  <li>{T.notShipped(commitment.notShippedQuantity)}</li>
                </>
              )}
          </ul>
          {commitment.openShipmentRequestQuantity === null ? null
            : <p className={pages.muted} data-testid={`${id}-open-requests`}>{T.openRequests(commitment.openShipmentRequestQuantity)}</p>}
          {commitment.quantityBuckets === null ? null : (
            <QuantityBucketsTable label={QUANTITY_BUCKETS_TEXT.heading} testId={`${id}-buckets`} of="commitment"
              rows={[{ key: 'commitment', label: QUANTITY_BUCKETS_TEXT.commitmentRow, unit: '', buckets: commitment.quantityBuckets }]} />
          )}
          <p className={pages.muted}>{T.unitFact(commitment.unitId)} · {T.versionFact(commitment.version)}</p>
          {commitment.allocations.length === 0 ? null : (
            <div className={pages.tableWrap}>
              <table className={pages.table} data-testid={`${id}-allocations`}>
                <caption className={pages.caption}>{T.allocationsCaption}</caption>
                <thead>
                  <tr>
                    <th scope="col">{T.column.order}</th>
                    <th scope="col">{T.column.line}</th>
                    <th scope="col" className={pages.numeric}>{T.column.quantity}</th>
                    <th scope="col">{T.column.revision}</th>
                    <th scope="col">{T.column.state}</th>
                    {canWrite ? <th scope="col">{T.column.actions}</th> : null}
                  </tr>
                </thead>
                <tbody>
                  {commitment.allocations.map((allocation) => {
                    const draft = revisionOf(allocation.allocationId)
                    const last = allocation.revisions[allocation.revisions.length - 1]
                    return (
                      <tr key={allocation.allocationId} data-testid={`${id}-allocation-${allocation.allocationId}`}>
                        <td>{allocation.orderId}</td>
                        <td>{allocation.orderLineId}</td>
                        <td className={pages.numeric}>{allocation.quantity}</td>
                        <td title={last === undefined ? undefined : formatInstant(last.recordedAtUtc)}>
                          {allocation.revision}{last === undefined ? null : ` · ${T.change[last.change]}`}
                        </td>
                        <td>{allocation.isActive ? T.active : T.inactive}</td>
                        {canWrite ? (
                          <td>
                            <label htmlFor={`${id}-${allocation.allocationId}-quantity`}>{T.newQuantity}</label>
                            <input id={`${id}-${allocation.allocationId}-quantity`} inputMode="decimal" value={draft.quantity}
                              disabled={locked}
                              onChange={(event) => setRevision({ ...revision, [allocation.allocationId]: { ...draft, quantity: event.target.value } })} />
                            <label htmlFor={`${id}-${allocation.allocationId}-reason`}>{T.reason}</label>
                            <input id={`${id}-${allocation.allocationId}-reason`} value={draft.reason} disabled={locked}
                              onChange={(event) => setRevision({ ...revision, [allocation.allocationId]: { ...draft, reason: event.target.value } })} />
                            <Button type="button" variant="secondary" disabled={locked} onClick={() => {
                              if (!isPositiveQuantity(draft.quantity.trim())) { setNotice({ text: T.invalidQuantity, supportCode: null }); return }
                              const waiting = commitment.quantityBuckets?.shareCorrectionWaiting ?? '0'
                              if (draft.reason.trim() === '' && isNonZeroDecimalText(waiting)
                                && compareDecimalText(draft.quantity.trim(), allocation.quantity) < 0) {
                                setNotice({ text: T.correctionReasonRequired, supportCode: null })
                                return
                              }
                              void run({ kind: 'revise', key: generateOrderAttemptKey(), allocationId: allocation.allocationId, payload: {
                                expectedVersion: commitment.version, quantity: draft.quantity.trim(),
                                reason: draft.reason.trim() === '' ? null : draft.reason.trim() } })
                            }}>{T.revise}</Button>
                            {allocation.isActive ? (
                              <Button type="button" variant="secondary" disabled={locked} onClick={() => {
                                if (draft.reason.trim() === '') { setNotice({ text: T.reasonRequired, supportCode: null }); return }
                                void run({ kind: 'withdraw', key: generateOrderAttemptKey(), allocationId: allocation.allocationId,
                                  payload: { expectedVersion: commitment.version, reason: draft.reason.trim() } })
                              }}>{T.withdraw}</Button>
                            ) : null}
                          </td>
                        ) : null}
                      </tr>
                    )
                  })}
                </tbody>
              </table>
            </div>
          )}
        </>
      )}
      {commitment === null ? null : (
        <div data-testid={`${id}-increases`}>
          <h5>{T.increaseHeading}</h5>
          {commitment.increaseProposals.length === 0 ? <p className={pages.muted}>{T.noIncrease}</p> : (
            <ul>
              {commitment.increaseProposals.map((proposal) => (
                <li key={proposal.proposalId} data-testid={`${id}-increase-${proposal.proposalNo}`}>
                  {T.increaseFact(proposal.fromQuantity, proposal.toQuantity, T.increaseState[proposal.state], proposal.proposedBy)}
                  {proposal.decisionReason === null ? null : ` · ${proposal.decisionReason}`}
                  {proposal.state === 'Pending' && canDecideIncrease ? (
                    <span className={pages.actions}>
                      <label htmlFor={`${id}-increase-reason`}>{T.reason}</label>
                      <input id={`${id}-increase-reason`} value={decisionReason} disabled={locked}
                        onChange={(event) => setDecisionReason(event.target.value)} />
                      <Button type="button" variant="primary" disabled={locked} onClick={() => void run({
                        kind: 'decide-increase', key: generateOrderAttemptKey(), proposalId: proposal.proposalId, decision: 'approval',
                        payload: { expectedVersion: commitment.version, reason: null } })}>{T.approveIncrease}</Button>
                      <Button type="button" variant="secondary" disabled={locked} onClick={() => {
                        if (decisionReason.trim() === '') { setNotice({ text: T.reasonRequired, supportCode: null }); return }
                        void run({ kind: 'decide-increase', key: generateOrderAttemptKey(), proposalId: proposal.proposalId,
                          decision: 'rejection', payload: { expectedVersion: commitment.version, reason: decisionReason.trim() } })
                      }}>{T.rejectIncrease}</Button>
                    </span>
                  ) : null}
                </li>
              ))}
            </ul>
          )}
          {canWrite && commitment.increaseProposals.every((proposal) => proposal.state !== 'Pending') ? (
            <form className={pages.actions} data-testid={`${id}-propose-increase`} onSubmit={(event) => {
              event.preventDefault()
              if (!isPositiveQuantity(increase.quantity.trim())) { setNotice({ text: T.invalidQuantity, supportCode: null }); return }
              void run({ kind: 'propose-increase', key: generateOrderAttemptKey(), payload: {
                expectedVersion: commitment.version, quantity: increase.quantity.trim(),
                reason: increase.reason.trim() === '' ? null : increase.reason.trim() } })
            }}>
              <label htmlFor={`${formId}-increase-quantity`}>{T.increaseQuantity}</label>
              <input id={`${formId}-increase-quantity`} inputMode="decimal" value={increase.quantity} disabled={locked}
                onChange={(event) => setIncrease({ ...increase, quantity: event.target.value })} />
              <label htmlFor={`${formId}-increase-note`}>{T.reason}</label>
              <input id={`${formId}-increase-note`} value={increase.reason} disabled={locked}
                onChange={(event) => setIncrease({ ...increase, reason: event.target.value })} />
              <Button type="submit" variant="secondary" disabled={locked}>{T.proposeIncrease}</Button>
            </form>
          ) : null}
          <p className={pages.muted}>{T.noAutomaticLine}</p>
        </div>
      )}
      {canWrite && commitment === null ? (
        <form className={pages.actions} data-testid={`${id}-record`} onSubmit={(event) => {
          event.preventDefault()
          if (!GUID.test(unitId.trim())) { setNotice({ text: T.invalidReference, supportCode: null }); return }
          if (!isPositiveQuantity(quantity.trim())) { setNotice({ text: T.invalidQuantity, supportCode: null }); return }
          void run({ kind: 'record', key: generateOrderAttemptKey(), payload: { unitId: unitId.trim(), quantity: quantity.trim() } })
        }}>
          <h5>{T.recordHeading}</h5>
          <label htmlFor={`${formId}-unit`}>{T.unitId}</label>
          <input id={`${formId}-unit`} value={unitId} disabled={locked} onChange={(event) => setUnitId(event.target.value)} />
          <label htmlFor={`${formId}-quantity`}>{T.quantity}</label>
          <input id={`${formId}-quantity`} inputMode="decimal" value={quantity} disabled={locked}
            onChange={(event) => setQuantity(event.target.value)} />
          <Button type="submit" variant="primary" disabled={locked}>{T.record}</Button>
        </form>
      ) : null}
      {canWrite && commitment !== null ? (
        <form className={pages.actions} data-testid={`${id}-bind`} onSubmit={(event) => {
          event.preventDefault()
          if (!GUID.test(orderId.trim()) || !GUID.test(orderLineId.trim())) { setNotice({ text: T.invalidReference, supportCode: null }); return }
          if (!isPositiveQuantity(bindQuantity.trim())) { setNotice({ text: T.invalidQuantity, supportCode: null }); return }
          void run({ kind: 'bind', key: generateOrderAttemptKey(), payload: {
            expectedVersion: commitment.version, orderId: orderId.trim(), orderLineId: orderLineId.trim(), quantity: bindQuantity.trim() } })
        }}>
          <h5>{T.bindHeading}</h5>
          <label htmlFor={`${formId}-order`}>{T.orderId}</label>
          <input id={`${formId}-order`} value={orderId} disabled={locked} onChange={(event) => setOrderId(event.target.value)} />
          <label htmlFor={`${formId}-line`}>{T.orderLineId}</label>
          <input id={`${formId}-line`} value={orderLineId} disabled={locked} onChange={(event) => setOrderLineId(event.target.value)} />
          <label htmlFor={`${formId}-bind-quantity`}>{T.quantity}</label>
          <input id={`${formId}-bind-quantity`} inputMode="decimal" value={bindQuantity} disabled={locked}
            onChange={(event) => setBindQuantity(event.target.value)} />
          <Button type="submit" variant="primary" disabled={locked}>{T.bind}</Button>
        </form>
      ) : null}
      {pending !== null && !busy ? (
        <Button type="button" variant="secondary" onClick={() => void run(pending)} data-testid={`${id}-retry`}>{T.retry}</Button>
      ) : null}
      {notice === null ? null : (
        <p role="status" data-testid={`${id}-notice`}>
          {notice.text}{notice.supportCode === null ? null : ` · ${T.supportCode(notice.supportCode)}`}
        </p>
      )}
    </section>
  )
}

const REASON_REQUIRED = 'sales_contract_reason_required'

function failureNotice(outcome: Extract<OrderCommandOutcome<CommitmentMutation>, { type: 'http' }>): Notice {
  const supportCode = outcome.problem?.correlationId ?? null
  const code = outcome.problem?.code ?? null
  if (outcome.status === 401) return { text: T.unauthenticated, supportCode }
  if (outcome.status === 403) return { text: T.noAuthority, supportCode }
  if (outcome.status === 404) return { text: T.notFound, supportCode }
  // A missing reason is an input fault: the code is on its field (SAT-D561).
  if (outcome.problem?.errors.some((error) => error.code === REASON_REQUIRED)) return { text: T.problem[REASON_REQUIRED], supportCode }
  if (code !== null && T.problem[code] !== undefined) return { text: T.problem[code], supportCode }
  if (outcome.status === 409) return { text: T.conflict, supportCode }
  if (outcome.status >= 500) return { text: T.serviceUnavailable, supportCode }
  return { text: code === null ? T.failed : T.failedWithCode(code), supportCode }
}

/** Re-exported for tests that decode a raw problem the same way the transport does. */
export const decodeCommitmentProblem = decodeProblem
