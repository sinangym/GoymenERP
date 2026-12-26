import { useLayoutEffect, useRef, useState } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import { overdeliverySubmissions, overdeliverySubmissionScope, receiptIdentity, type PendingCommand } from './goodsReceiptAttempt'
import { submitGoodsReceiptBatch } from './goodsReceiptBatchApi'
import type { GoodsReceiptBatch, SubmitGoodsReceiptBatchRequest } from './goodsReceiptBatchContract'
import type { GoodsReceiptRequest, ReceiptLineUnitKind } from './goodsReceiptContract'
import { useAuthBoundary } from '../shell/useAuthBoundary'

export type OverdeliverySubmissionPhase =
  | { readonly kind: 'idle' }
  | { readonly kind: 'sending' }
  | { readonly kind: 'unknown' }
  | { readonly kind: 'done'; readonly batch: GoodsReceiptBatch }
  | { readonly kind: 'failed'; readonly status: number; readonly code: string | null }

/**
 * AG-177: the delivery the single receipt refused, as a one-label bulk receipt — the same location, label and time, new
 * identities. A kilogram line is received by its weighed kg, with its counted pieces when it has them (KIM-D128); a piece line
 * also carries its piece count.
 */
export function overdeliveryBatchRequest(refused: GoodsReceiptRequest, unit: Exclude<ReceiptLineUnitKind, 'Measure'>,
  varianceAcknowledged: boolean): SubmitGoodsReceiptBatchRequest {
  return {
    expectedPurchaseOrderVersion: refused.expectedPurchaseOrderVersion, expectedProductVersion: refused.expectedProductVersion,
    batchId: receiptIdentity(), locationId: refused.locationId, occurredAtUtc: refused.occurredAtUtc, varianceAcknowledged,
    labels: [{ acceptanceId: receiptIdentity(), lotId: receiptIdentity(), labelId: receiptIdentity(), movementId: receiptIdentity(),
      supplierLabelNumber: null, labelCode: refused.labelCode, measuredQuantityKg: refused.measuredQuantityKg,
      heatNumber: refused.heatNumber, coilNumber: refused.coilNumber,
      ...(unit === 'Piece' ? { acceptedQuantity: refused.acceptedQuantity } : {}),
      ...(refused.pieceCount === undefined ? {} : { pieceCount: refused.pieceCount }),
      ...(refused.costClass === undefined ? {} : { costClass: refused.costClass }) }],
    ...(refused.deliverySliceId === undefined ? {}
      : { deliverySliceId: refused.deliverySliceId, deliveryScheduleVersion: refused.deliveryScheduleVersion }),
  }
}

/** Sends the delivery on for approval once: one request in flight, an unknown answer is resent with the same key and body. */
export function useOverdeliverySubmission({ attemptBinding, companyId, orderId, lineId, onSettled }: {
  readonly attemptBinding: string
  readonly companyId: string
  readonly orderId: string
  readonly lineId: string
  readonly onSettled: () => void
}) {
  const boundary = useAuthBoundary()
  const client = useQueryClient()
  const scope = overdeliverySubmissionScope(attemptBinding, orderId, lineId)
  const [pending, setPending] = useState<PendingCommand<SubmitGoodsReceiptBatchRequest> | null>(() => overdeliverySubmissions.recall(scope))
  const [phase, setPhase] = useState<OverdeliverySubmissionPhase>({ kind: pending === null ? 'idle' : 'unknown' })
  const inFlight = useRef(false)
  const generation = useRef(0)
  useLayoutEffect(() => {
    generation.current += 1
    return () => { generation.current += 1 }
  }, [scope])

  async function dispatch(attempt: PendingCommand<SubmitGoodsReceiptBatchRequest>, wasUnknown: boolean) {
    if (inFlight.current || attempt.binding !== scope) return
    inFlight.current = true
    const live = generation.current
    const security = boundary.capture()
    overdeliverySubmissions.reserve(attempt)
    setPending(attempt)
    setPhase({ kind: 'sending' })
    const outcome = await submitGoodsReceiptBatch(companyId, orderId, lineId, attempt.payload, attempt.key)
    if (generation.current !== live) return
    inFlight.current = false
    if (outcome.type === 'failed') boundary.report(outcome.status, security)
    // After an unknown answer even a refusal does not prove the first request was refused.
    if (outcome.type === 'unknown' || (outcome.type === 'failed' && wasUnknown)) { setPhase({ kind: 'unknown' }); return }
    overdeliverySubmissions.settle(attempt)
    setPending(null)
    setPhase(outcome.type === 'applied' ? { kind: 'done', batch: outcome.response.batch }
      : { kind: 'failed', status: outcome.status, code: outcome.code })
    if (outcome.type === 'applied') {
      void client.invalidateQueries({ predicate: (query) => query.queryKey[1] === 'purchase-order-goods-receipt-batches' && query.queryKey[2] === orderId })
    }
    if (outcome.type === 'applied' || outcome.status === 409) onSettled()
  }

  return {
    phase,
    blocked: pending !== null,
    send: (payload: SubmitGoodsReceiptBatchRequest) => { if (pending === null) void dispatch({ binding: scope, key: receiptIdentity(), payload }, false) },
    retry: () => { if (pending !== null) void dispatch(pending, true) },
    reset: () => { if (pending === null) setPhase({ kind: 'idle' }) },
  }
}
