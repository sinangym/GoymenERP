import { useState } from 'react'
import { BaseUnitSalesAllocationPanel } from './BaseUnitSalesAllocationPanel'
import { useQuery } from '@tanstack/react-query'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { classifyOutcome } from '../shell/uiState'
import type { DraftLine } from './contract'
import {
  createPhysicalAllocation,
  fetchPhysicalAllocations,
  releasePhysicalAllocation,
  type AllocationMutationOutcome,
} from './allocationApi'
import {
  CREATE_ALLOCATION_422_CODES,
  CREATE_ALLOCATION_INSUFFICIENT_FREE_PIECES,
  isGuid,
  isPositiveVersion,
  parseAllocationPieceCount,
  type AllocationScope,
  type CreatePhysicalAllocationBody,
  type PhysicalAllocation,
  type ReleasePhysicalAllocationBody,
} from './allocationContract'
import {
  beginAllocationAttempt,
  finishAllocationAttempt,
  loadAllocationAttempt,
  sameAttemptBody,
  type AllocationAttemptScope,
} from './allocationAttempt'
import { ALLOCATION_TEXT as T } from './allocationText'
import { AllocationLabelPicker } from './AllocationLabelPicker'
import { AllocationSuggestionList, type AllocationSuggestionChoice } from './AllocationSuggestionList'
import styles from './SalesPages.module.css'
import { Button } from '../ui/Button'

export interface SalesDraftAllocationPanelProps {
  readonly actorId?: string | null
  readonly enabled: boolean
  /** SAT-D20 (2): the viewer may open Inventory's label detail; the picker links each row to it only then. */
  readonly canOpenLabelHistory: boolean
  readonly companyId: string
  readonly namespace: string
  readonly routeEntryGeneration: number
  readonly salesOrderId: string
  readonly lines: readonly DraftLine[]
  /** KLN-D117: a label code carried from a stock row; every line's label search starts with it. */
  readonly initialLabelQuery?: string
}

export function SalesDraftAllocationPanel(props: SalesDraftAllocationPanelProps) {
  if (!props.enabled) return null
  return (
    <section className={styles.section} aria-labelledby="sales-allocations-heading" data-testid="sales-allocations">
      <h2 id="sales-allocations-heading">{T.heading}</h2>
      <p className={styles.muted}>{T.note}</p>
      {props.lines.map((line) => <AllocationLine
        key={`${props.namespace}:${props.routeEntryGeneration}:${props.companyId}:${props.salesOrderId}:${line.lineId}:${line.productId}:${line.productVersion}`}
        {...props} line={line} />)}
    </section>
  )
}

/**
 * KLN-D119: what the form knows about the picked label's pieces. A suggestion says it (`tracked` with the unreserved
 * count, or `none` for a kg-only label); a label-search pick carries no piece figure, so it is `unknown` and the
 * server decides (`piece_count_required` / `piece_count_not_tracked`).
 */
type PieceMode = 'none' | 'tracked' | 'unknown'

function pieceModeOf(choice: AllocationSuggestionChoice | null): PieceMode {
  if (choice === null) return 'none'
  if (choice.piecesKnown !== true) return 'unknown'
  return choice.unreservedPieces === undefined ? 'none' : 'tracked'
}

function httpRefusalText(status: number, code: string | null): string {
  // KLN-D119: fewer unreserved pieces than asked; the list was re-read like every other 409.
  if (status === 409 && code === CREATE_ALLOCATION_INSUFFICIENT_FREE_PIECES) return T.insufficientFreePieces
  if (status === 409) return T.conflict
  if (status === 401 || status === 403) return T.forbidden
  // Definite refusal: the label's Free position is not both owned and held by the company.
  if (status === 422 && code === CREATE_ALLOCATION_422_CODES.ownerNotCompany) return T.ownerNotCompany
  // KLN-D39/D70: the server did not accept the "muadil" label as similar (or no Settings tolerance exists).
  if (status === 422 && code === CREATE_ALLOCATION_422_CODES.substituteNotSimilar) return T.substituteNotSimilar
  // KLN-D66 (3): no central kilogram conversion for the order unit yet; the server refused instead of guessing a factor.
  if (status === 422 && code === CREATE_ALLOCATION_422_CODES.unitConversionUnavailable) return T.unitConversionUnavailable
  if (status === 422 && code === CREATE_ALLOCATION_422_CODES.pieceCountRequired) return T.pieceCountRequired
  if (status === 422 && code === CREATE_ALLOCATION_422_CODES.pieceCountNotTracked) return T.pieceCountNotTracked
  if (status === 422 && code === CREATE_ALLOCATION_422_CODES.pieceCountInvalid) return T.pieceCountInvalid
  return T.failed
}

function AllocationLine({ companyId, namespace, routeEntryGeneration, salesOrderId, line, canOpenLabelHistory, initialLabelQuery, actorId = null, enabled }: SalesDraftAllocationPanelProps & {
  readonly line: DraftLine
}) {
  const boundary = useAuthBoundary()
  const scope: AllocationScope = {
    companyId,
    salesOrderId,
    salesOrderLineId: line.lineId,
    productId: line.productId,
    productVersion: line.productVersion,
  }
  const queryKey = [namespace, routeEntryGeneration, 'physical-allocations', salesOrderId, line.lineId,
    line.productId, line.productVersion] as const
  const query = useQuery({
    queryKey,
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const outcome = await fetchPhysicalAllocations(scope, signal)
      if (outcome.type === 'http') boundary.report(outcome.status, snapshot)
      return outcome
    },
  })
  const [selectedLabel, setSelectedLabelState] = useState<AllocationSuggestionChoice | null>(null)
  const [pieceCount, setPieceCount] = useState('')
  // A piece count belongs to the label it was typed for: another pick starts empty.
  const setSelectedLabel = (choice: AllocationSuggestionChoice | null) => {
    setSelectedLabelState(choice)
    setPieceCount('')
  }
  const pieceMode = pieceModeOf(selectedLabel)
  // A recorded allocation or a version conflict makes the picked label's version stale: the picker is
  // remounted empty so the next allocation starts from a fresh Inventory read.
  const [pickerGeneration, setPickerGeneration] = useState(0)
  const [quantityKg, setQuantityKg] = useState('')
  const [reason, setReason] = useState('')
  const [releaseReason, setReleaseReason] = useState('')
  const [busy, setBusy] = useState(false)
  const [notice, setNotice] = useState<{ readonly tone: 'success' | 'unknown' | 'error'; readonly text: string } | null>(null)
  const [attemptRevision, setAttemptRevision] = useState(0)
  const [recordedAllocations, setRecordedAllocations] = useState<readonly PhysicalAllocation[]>([])
  const createScope: AllocationAttemptScope = { companyId, salesOrderId, salesOrderLineId: line.lineId, kind: 'create' }
  const pendingCreate = loadAllocationAttempt<CreatePhysicalAllocationBody>(createScope)

  const refresh = async () => {
    return query.refetch()
  }

  const showRecordedAllocation = (allocation: PhysicalAllocation, refreshed: typeof query.data) => {
    if (refreshed?.type !== 'ok-single') return
    const exists = refreshed.data.items.some((candidate) => candidate.allocation.allocationId === allocation.allocationId)
    setRecordedAllocations((current) => exists
      ? current.filter((candidate) => candidate.allocationId !== allocation.allocationId)
      : [...current.filter((candidate) => candidate.allocationId !== allocation.allocationId), allocation])
  }

  const settle = async (outcome: AllocationMutationOutcome, attemptScope: AllocationAttemptScope, key: string,
    authSnapshot: ReturnType<typeof boundary.capture>, success: string) => {
    if (outcome.type === 'recorded') {
      finishAllocationAttempt(attemptScope, key)
      setAttemptRevision((value) => value + 1)
      setNotice({ tone: 'success', text: outcome.replayed ? T.replayed : success })
      const refreshed = await refresh()
      showRecordedAllocation(outcome.allocation, refreshed.data)
      return
    }
    if (outcome.type === 'http') {
      finishAllocationAttempt(attemptScope, key)
      setAttemptRevision((value) => value + 1)
      boundary.report(outcome.status, authSnapshot)
      if (outcome.status === 409) await refresh()
      setNotice({ tone: 'error', text: httpRefusalText(outcome.status, outcome.code) })
      return
    }
    if (outcome.type === 'unknown') setNotice({ tone: 'unknown', text: T.unknown })
  }

  const sendCreate = async (body?: CreatePhysicalAllocationBody) => {
    // KLN-D119: a tracked label needs a whole piece count within its unreserved pieces; a kg-only label sends none.
    let pieces: number | null = null
    if (body === undefined && pieceMode !== 'none') {
      const typed = pieceCount.trim()
      if (typed.length === 0) {
        if (pieceMode === 'tracked') {
          setNotice({ tone: 'error', text: T.pieceCountMissing })
          return
        }
      } else {
        pieces = parseAllocationPieceCount(typed)
        if (pieces === null) {
          setNotice({ tone: 'error', text: T.pieceCountValidation })
          return
        }
        const unreserved = selectedLabel?.unreservedPieces
        if (unreserved !== undefined && pieces > unreserved) {
          setNotice({ tone: 'error', text: T.pieceCountExceeds(unreserved) })
          return
        }
      }
    }
    const candidate = body ?? {
      allocationId: globalThis.crypto.randomUUID(),
      salesOrderId,
      salesOrderLineId: line.lineId,
      labelId: selectedLabel?.labelId ?? '',
      expectedLabelVersion: selectedLabel?.labelVersion ?? '',
      quantityKg: quantityKg.trim(),
      reason: reason.trim(),
      reservedUntilUtc: null,
      // Only a confirmed similar-product suggestion carries the flag; a plain create keeps its original body.
      ...(selectedLabel?.isSubstitute === true ? { isSubstitute: true as const } : {}),
      ...(pieces === null ? {} : { pieceCount: pieces }),
    }
    if (!isGuid(candidate.labelId) || !isPositiveVersion(candidate.expectedLabelVersion)
      || candidate.quantityKg.length === 0 || candidate.reason.length === 0) {
      setNotice({ tone: 'error', text: T.validation })
      return
    }
    const existing = loadAllocationAttempt<CreatePhysicalAllocationBody>(createScope)
    if (existing !== null && !sameAttemptBody(existing.body, candidate)) {
      setNotice({ tone: 'error', text: T.pendingMismatch })
      return
    }
    const attempt = beginAllocationAttempt(createScope, candidate)
    const authSnapshot = boundary.capture()
    setBusy(true)
    try {
      const outcome = await createPhysicalAllocation(scope, attempt)
      await settle(outcome, createScope, attempt.idempotencyKey, authSnapshot, T.saved)
      if (outcome.type === 'recorded' || (outcome.type === 'http' && outcome.status === 409)) {
        setSelectedLabel(null)
        setPickerGeneration((value) => value + 1)
      }
    } finally {
      setBusy(false)
    }
  }

  const sendRelease = async (allocation: PhysicalAllocation, body?: ReleasePhysicalAllocationBody) => {
    const attemptScope: AllocationAttemptScope = {
      companyId,
      salesOrderId,
      salesOrderLineId: line.lineId,
      kind: 'release',
      allocationId: allocation.allocationId,
    }
    const candidate = body ?? { expectedAllocationVersion: allocation.version, reason: releaseReason.trim() }
    if (candidate.reason.length === 0) {
      setNotice({ tone: 'error', text: T.validation })
      return
    }
    const existing = loadAllocationAttempt<ReleasePhysicalAllocationBody>(attemptScope)
    if (existing !== null && !sameAttemptBody(existing.body, candidate)) {
      setNotice({ tone: 'error', text: T.pendingMismatch })
      return
    }
    const attempt = beginAllocationAttempt(attemptScope, candidate)
    const authSnapshot = boundary.capture()
    setBusy(true)
    try {
      await settle(await releasePhysicalAllocation(scope, allocation.allocationId, attempt), attemptScope,
        attempt.idempotencyKey, authSnapshot, T.releasedNotice)
    } finally {
      setBusy(false)
    }
  }

  const outcome = query.data
  const state = outcome === undefined ? { kind: 'initial-loading' as const } : classifyOutcome(outcome)
  const page = outcome?.type === 'ok-single' ? outcome.data : null
  const allocations = page === null ? [] : [
    ...page.items.map((item) => item.allocation),
    ...recordedAllocations.filter((recorded) => !page.items.some((item) => item.allocation.allocationId === recorded.allocationId)),
  ]
  return (
    <article className={styles.line} data-testid={`sales-allocation-line-${line.lineId}`} data-attempt-revision={attemptRevision}>
      <h3 className={styles.lineTitle}>{T.lineTitle(line.lineNo, line.productName)}</h3>
      <BaseUnitSalesAllocationPanel source={{ companyId, salesOrderId, salesOrderLineId: line.lineId, productId: line.productId, productVersion: line.productVersion, orderUnitId: line.orderUnitId }}
        namespace={namespace} entry={routeEntryGeneration} actor={actorId} enabled={enabled} />
      {state.kind === 'initial-loading' ? <p>{T.loading}</p> : null}
      {state.kind !== 'initial-loading' && state.kind !== 'ready' ? (
        <div className={styles.notice} data-tone="error">
          {state.kind === 'malformed-response' ? T.malformed : T.unavailable}{' '}
          <Button type="button" variant="ghost" className={styles.linkButton} onClick={() => void refresh()}>{T.retry}</Button>
        </div>
      ) : null}
      {state.kind === 'ready' && page !== null ? (
        <>
          {page.searchWindowFull ? <p className={styles.notice} data-tone="unknown">{T.fullWindow}</p> : null}
          {allocations.length === 0 ? <p data-testid="sales-allocation-empty">{T.empty}</p> : (
            <div className={styles.tableWrap}>
              <table className={styles.table}>
                <thead><tr><th>{T.column.label}</th><th>{T.column.state}</th><th>{T.column.allocatedKg}</th><th>{T.column.remainingKg}</th><th>{T.column.version}</th><th>{T.column.action}</th></tr></thead>
                <tbody>{allocations.map((allocation) => {
                  const releaseScope: AllocationAttemptScope = { companyId, salesOrderId, salesOrderLineId: line.lineId,
                    kind: 'release', allocationId: allocation.allocationId }
                  const pendingRelease = loadAllocationAttempt<ReleasePhysicalAllocationBody>(releaseScope)
                  return (
                    <tr key={allocation.allocationId} data-testid={`sales-allocation-${allocation.allocationId}`}>
                      <td className={styles.identifier}>
                        {allocation.labelId}
                        {allocation.isSubstitute ? <>{' '}<span className={styles.badge}>{T.substituteBadge}</span></> : null}
                      </td>
                      <td>{allocation.status === 'Active' ? T.active : allocation.status === 'Consumed' ? T.consumed : T.released}</td>
                      <td>
                        {allocation.allocatedKg}
                        {allocation.allocatedPieces === undefined ? null : (
                          <>{' · '}<span data-testid={`sales-allocation-allocated-pieces-${allocation.allocationId}`}>{T.pieces(allocation.allocatedPieces)}</span></>
                        )}
                      </td>
                      <td>
                        {allocation.remainingKg}
                        {allocation.remainingPieces === undefined ? null : (
                          <>{' · '}<span data-testid={`sales-allocation-remaining-pieces-${allocation.allocationId}`}>{T.pieces(allocation.remainingPieces)}</span></>
                        )}
                      </td>
                      <td>{allocation.version}</td>
                      <td>{allocation.status !== 'Active' ? null : pendingRelease !== null ? (
                        <Button type="button" variant="secondary" disabled={busy}
                          onClick={() => void sendRelease(allocation, pendingRelease.body)}>{T.retryRelease}</Button>
                      ) : (
                        <Button type="button" variant="secondary" disabled={busy}
                          onClick={() => void sendRelease(allocation)}>{T.release}</Button>
                      )}</td>
                    </tr>
                  )
                })}</tbody>
              </table>
            </div>
          )}
          {pendingCreate === null ? (
            <AllocationSuggestionList key={`suggestions-${pickerGeneration}`} scope={scope} lineId={line.lineId}
              lineProductText={`${line.productCode} — ${line.productName}`} disabled={busy || page.searchWindowFull}
              requestedKg={quantityKg} selected={selectedLabel} onSelect={setSelectedLabel} />
          ) : null}
          {pendingCreate === null && selectedLabel?.isSubstitute === true ? (
            <p className={styles.notice} data-tone="unknown" data-testid={`sales-allocation-substitute-${line.lineId}`}>
              {T.substituteSelected(selectedLabel.productText ?? T.suggestionProductUnknown)}
            </p>
          ) : null}
          {pendingCreate === null ? (
            <AllocationLabelPicker key={pickerGeneration} companyId={companyId} productId={line.productId}
              lineId={line.lineId} disabled={busy} canOpenLabelHistory={canOpenLabelHistory}
              selected={selectedLabel} onSelect={setSelectedLabel} initialQuery={initialLabelQuery} />
          ) : null}
          <div className={styles.grid}>
            <label htmlFor={`allocation-quantity-${line.lineId}`}>{T.quantity}</label>
            <input id={`allocation-quantity-${line.lineId}`} inputMode="decimal" value={quantityKg} onChange={(event) => setQuantityKg(event.target.value)} />
            {pendingCreate === null && pieceMode !== 'none' ? (
              <>
                <label htmlFor={`allocation-piece-count-${line.lineId}`}>{T.pieceCount}</label>
                <div>
                  <input id={`allocation-piece-count-${line.lineId}`} type="text" inputMode="numeric" autoComplete="off"
                    value={pieceCount} required={pieceMode === 'tracked'} aria-required={pieceMode === 'tracked'}
                    aria-describedby={`allocation-piece-count-hint-${line.lineId}`}
                    onChange={(event) => setPieceCount(event.target.value)} />
                  <p id={`allocation-piece-count-hint-${line.lineId}`} className={styles.muted}>
                    {pieceMode === 'tracked' && selectedLabel?.unreservedPieces !== undefined
                      ? T.pieceCountRequiredHint(selectedLabel.unreservedPieces) : T.pieceCountUnknownHint}
                  </p>
                </div>
              </>
            ) : null}
            <label htmlFor={`allocation-reason-${line.lineId}`}>{T.reason}</label>
            <input id={`allocation-reason-${line.lineId}`} value={reason} onChange={(event) => setReason(event.target.value)} />
            <label htmlFor={`allocation-release-reason-${line.lineId}`}>{T.releaseReason}</label>
            <input id={`allocation-release-reason-${line.lineId}`} value={releaseReason} onChange={(event) => setReleaseReason(event.target.value)} />
          </div>
          <div className={styles.actions}>
            {pendingCreate === null ? (
              <Button type="button" variant="primary" disabled={busy || page.searchWindowFull}
                onClick={() => void sendCreate()}>{T.create}</Button>
            ) : (
              <Button type="button" variant="primary" disabled={busy}
                onClick={() => void sendCreate(pendingCreate.body)}>{T.retryCreate}</Button>
            )}
          </div>
        </>
      ) : null}
      {notice === null ? null : <p className={styles.notice} data-tone={notice.tone} data-testid="sales-allocation-notice">{notice.text}</p>}
    </article>
  )
}
