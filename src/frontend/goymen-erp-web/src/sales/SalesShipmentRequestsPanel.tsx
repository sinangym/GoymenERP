/**
 * AG-109 (DEC-SAL-003, K-04): the versioned shipment requests of an approved order's lines — per line the server's line /
 * requested / open / still-requestable text, each request with its shipped and open part, and the request / revise / withdraw
 * remainder commands. A request never moves stock. Every number is the server's; nothing is computed here. A command of unknown
 * outcome keeps its key and is retried only with the same key and body.
 */
import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { SALES_DELIVERY_SCHEDULE_WRITE_CAPABILITY, SALES_SHIPMENT_REQUESTS_CAPABILITY } from './capabilities'
import type { DraftDetail } from './contract'
import { formatBusinessDate } from './format'
import { generateOrderAttemptKey, type OrderCommandOutcome } from './orderAttempt'
import {
  createShipmentRequest,
  fetchOrderShipmentRequests,
  reviseShipmentRequest,
  withdrawShipmentRequestRemainder,
  type CreateShipmentRequestBody,
  type LineShipmentRequests,
  type ReviseShipmentRequestBody,
  type ShipmentRequestHold,
  type ShipmentRequestMutation,
  type WithdrawShipmentRequestBody,
} from './salesShipmentRequest'
import { SALES_SHIPMENT_REQUEST_TEXT as T } from './salesShipmentRequestText'
import { useShellState } from '../shell/shellContext'
import { contextKey, contextKeyString, hasCapability } from '../shell/shellState'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { Button } from '../ui/Button'
import { QuantityBucketsTable } from './QuantityBucketsTable'
import type { OrderShipmentRequests } from './salesShipmentRequest'
import { QUANTITY_BUCKETS_TEXT } from './salesText'
import pages from './SalesPages.module.css'

export type PendingShipmentRequestAction =
  | { readonly kind: 'request'; readonly key: string; readonly lineId: string; readonly payload: CreateShipmentRequestBody }
  | { readonly kind: 'revise'; readonly key: string; readonly lineId: string; readonly requestId: string; readonly payload: ReviseShipmentRequestBody }
  | { readonly kind: 'withdraw'; readonly key: string; readonly lineId: string; readonly requestId: string; readonly payload: WithdrawShipmentRequestBody }

/** AG-109: the shell control of this panel (Sales shell contract 1.39), a read section of S-04 on the order read alone. */
export const SALES_SHIPMENT_REQUEST_CAPABILITY = SALES_SHIPMENT_REQUESTS_CAPABILITY

const QUANTITY = /^(0|[1-9][0-9]*)(\.[0-9]+)?$/
const DATE = /^\d{4}-\d{2}-\d{2}$/
const UNKNOWN_STATUSES: readonly number[] = [502, 503, 504]
const isPositiveQuantity = (text: string) => QUANTITY.test(text) && /[1-9]/.test(text)

type Notice = { readonly text: string; readonly supportCode: string | null }

/** The container: mounted by the order detail beside the delivery progress (an approved order of the bound company). */
export function SalesShipmentRequestsPanel({ detail }: { readonly detail: DraftDetail }) {
  const shell = useShellState()
  const key = contextKey(shell)
  const namespace = key === null ? null : contextKeyString(key)
  const companyId = shell.activeContext?.scopeMode === 'single' ? shell.activeContext.companyId : null
  const canRead = namespace !== null && companyId !== null && hasCapability(shell, SALES_SHIPMENT_REQUEST_CAPABILITY)
  const canWrite = canRead && hasCapability(shell, SALES_DELIVERY_SCHEDULE_WRITE_CAPABILITY)
  const boundary = useAuthBoundary()
  const draftId = detail.draft.id
  const query = useQuery({
    queryKey: [namespace ?? 'no-context', shell.routeEntryGeneration, 'sales-shipment-requests', draftId],
    enabled: canRead,
    gcTime: 0,
    staleTime: 0,
    retry: false,
    refetchOnWindowFocus: false,
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const outcome = await fetchOrderShipmentRequests(draftId, companyId as string, signal)
      if (outcome.type === 'http') boundary.report(outcome.status, snapshot)
      return signal.aborted ? { type: 'fence-stale' as const } : outcome
    },
  })

  async function send(action: PendingShipmentRequestAction): Promise<OrderCommandOutcome<ShipmentRequestMutation>> {
    const snapshot = boundary.capture()
    const context = { idempotencyKey: action.key, companyId: companyId as string }
    const outcome = action.kind === 'request'
      ? await createShipmentRequest(draftId, action.lineId, action.payload, context)
      : action.kind === 'revise'
        ? await reviseShipmentRequest(draftId, action.lineId, action.requestId, action.payload, context)
        : await withdrawShipmentRequestRemainder(draftId, action.lineId, action.requestId, action.payload, context)
    if (outcome.type === 'http') boundary.report(outcome.status, snapshot)
    return outcome
  }

  if (!canRead) return null
  const data = query.data
  if (data === undefined || data.type !== 'ok-single') {
    return (
      <section className={pages.section} data-testid="sales-shipment-requests" aria-busy={data === undefined}>
        <h3>{T.heading}</h3>
        <StateBlock state={classifyOutcome(data ?? { type: 'loading' })} subject={T.heading} />
      </section>
    )
  }
  return (
    <ShipmentRequestsView
      lines={detail.lines.map((line) => ({ lineId: line.lineId, lineNo: line.lineNo, product: line.productCode, unitCode: line.orderUnitCode }))}
      requests={data.data.lines}
      holds={data.data.holds}
      buckets={data.data.quantityBuckets}
      canWrite={canWrite}
      send={send}
      onRecorded={() => void query.refetch()}
    />
  )
}

/** The presentational half (tested without the shell). */
export function ShipmentRequestsView({
  lines, requests, holds = [], buckets = [], canWrite, send, onRecorded,
}: {
  readonly lines: readonly { readonly lineId: string; readonly lineNo: number; readonly product: string; readonly unitCode?: string }[]
  /** AG-049: the server's four buckets per active line (shown as they are; nothing is recomputed). */
  readonly buckets?: OrderShipmentRequests['quantityBuckets']
  readonly requests: readonly LineShipmentRequests[]
  /** AG-110 Option 3: the server's hold per line; a held line shows why and offers no new request. */
  readonly holds?: readonly { readonly orderLineId: string; readonly hold: ShipmentRequestHold }[]
  readonly canWrite: boolean
  readonly send: (action: PendingShipmentRequestAction) => Promise<OrderCommandOutcome<ShipmentRequestMutation>>
  readonly onRecorded: () => void
}) {
  const [pending, setPending] = useState<PendingShipmentRequestAction | null>(null)
  const [busy, setBusy] = useState(false)
  const [notice, setNotice] = useState<Notice | null>(null)
  const [forms, setForms] = useState<Readonly<Record<string, { quantity: string; date: string; address: string; reason: string }>>>({})
  const locked = busy || pending !== null

  const formOf = (key: string) => forms[key] ?? { quantity: '', date: '', address: '', reason: '' }
  const setForm = (key: string, patch: Partial<{ quantity: string; date: string; address: string; reason: string }>) =>
    setForms((current) => ({ ...current, [key]: { ...formOf(key), ...patch } }))

  async function run(action: PendingShipmentRequestAction) {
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
      setPending(null)
      setNotice(failureNotice(outcome))
      return
    }
    setNotice({ text: T.pending, supportCode: null })
  }

  function valid(form: { quantity: string; date: string }): boolean {
    if (!isPositiveQuantity(form.quantity.trim())) { setNotice({ text: T.invalidQuantity, supportCode: null }); return false }
    if (!DATE.test(form.date.trim())) { setNotice({ text: T.invalidDate, supportCode: null }); return false }
    return true
  }

  return (
    <section className={pages.section} data-testid="sales-shipment-requests">
      <h3>{T.heading}</h3>
      <p className={pages.muted}>{T.note}</p>
      {buckets.length === 0 ? null : (
        <QuantityBucketsTable label={QUANTITY_BUCKETS_TEXT.heading} testId="sales-order-quantity-buckets" of="orderLine"
          rows={buckets.map((item) => {
            const line = lines.find((candidate) => candidate.lineId.toLowerCase() === item.orderLineId.toLowerCase())
            return { key: item.orderLineId, label: line === undefined ? item.orderLineId : QUANTITY_BUCKETS_TEXT.orderLineRow(line.lineNo),
              unit: line?.unitCode ?? '', buckets: item.buckets }
          })} />
      )}
      {lines.map((line) => {
        const ledger = requests.find((item) => item.orderLineId.toLowerCase() === line.lineId.toLowerCase()) ?? null
        const version = ledger?.version ?? '0'
        const form = formOf(line.lineId)
        const id = `sales-shipment-requests-${line.lineNo}`
        const hold = holds.find((item) => item.orderLineId.toLowerCase() === line.lineId.toLowerCase())?.hold ?? 'None'
        return (
          <article key={line.lineId} className={pages.line} data-testid={id}>
            <h4 className={pages.lineTitle}>{T.lineHeading(line.lineNo, line.product)}</h4>
            {hold === 'None' ? null : <p role="note" data-testid={`${id}-hold`}>{T.hold[hold]}</p>}
            {ledger === null ? <p data-testid={`${id}-none`}>{T.none}</p> : (
              <>
                <p data-testid={`${id}-numbers`}>
                  {T.numbers(ledger.lineQuantity, ledger.requestedQuantity, ledger.openRequestedQuantity, ledger.availableToRequest)}
                </p>
                {ledger.shippedKnown ? null : <p className={pages.muted} role="note">{T.shippedUnknown}</p>}
                {ledger.hasUnlinkedLegacyShipment
                  ? <p className={pages.muted} role="note" data-testid={`${id}-legacy-note`}>{T.legacyUnlinkedShipment}</p>
                  : null}
                <div className={pages.tableWrap}>
                  <table className={pages.table} aria-label={T.tableLabel}>
                    <thead>
                      <tr>
                        <th scope="col" className={pages.numeric}>{T.column.quantity}</th>
                        <th scope="col" className={pages.numeric}>{T.column.shipped}</th>
                        <th scope="col" className={pages.numeric}>{T.column.open}</th>
                        <th scope="col">{T.column.date}</th>
                        <th scope="col">{T.column.address}</th>
                        <th scope="col">{T.column.revision}</th>
                        {canWrite ? <th scope="col">{T.column.actions}</th> : null}
                      </tr>
                    </thead>
                    <tbody>
                      {ledger.requests.map((item) => {
                        const draft = formOf(item.requestId)
                        const last = item.revisions[item.revisions.length - 1]
                        return (
                          <tr key={item.requestId} data-testid={`${id}-request-${item.requestId}`}>
                            <td className={pages.numeric}>{item.quantity}</td>
                            <td className={pages.numeric}>{item.shippedQuantity}</td>
                            <td className={pages.numeric}>{item.openQuantity}</td>
                            <td>{formatBusinessDate(item.requestedDate)}</td>
                            <td>{item.deliveryAddress ?? '—'}</td>
                            <td>{item.revision}{last === undefined ? null : ` · ${T.change[last.change]}`}</td>
                            {canWrite ? (
                              <td>
                                <label htmlFor={`${id}-${item.requestId}-quantity`}>{T.quantity}</label>
                                <input id={`${id}-${item.requestId}-quantity`} inputMode="decimal" value={draft.quantity} disabled={locked}
                                  onChange={(event) => setForm(item.requestId, { quantity: event.target.value })} />
                                <label htmlFor={`${id}-${item.requestId}-date`}>{T.date}</label>
                                <input id={`${id}-${item.requestId}-date`} type="date" value={draft.date} disabled={locked}
                                  onChange={(event) => setForm(item.requestId, { date: event.target.value })} />
                                <label htmlFor={`${id}-${item.requestId}-reason`}>{T.reason}</label>
                                <input id={`${id}-${item.requestId}-reason`} value={draft.reason} disabled={locked}
                                  onChange={(event) => setForm(item.requestId, { reason: event.target.value })} />
                                <Button type="button" variant="secondary" disabled={locked} onClick={() => {
                                  if (!valid(draft)) return
                                  void run({ kind: 'revise', key: generateOrderAttemptKey(), lineId: line.lineId, requestId: item.requestId,
                                    payload: { expectedVersion: version, quantity: draft.quantity.trim(), requestedDate: draft.date.trim(),
                                      deliveryAddress: item.deliveryAddress, reason: draft.reason.trim() === '' ? null : draft.reason.trim() } })
                                }}>{T.revise}</Button>
                                {item.openQuantity !== '0' ? (
                                  <Button type="button" variant="secondary" disabled={locked} onClick={() => {
                                    if (draft.reason.trim() === '') { setNotice({ text: T.reasonRequired, supportCode: null }); return }
                                    void run({ kind: 'withdraw', key: generateOrderAttemptKey(), lineId: line.lineId,
                                      requestId: item.requestId, payload: { expectedVersion: version, reason: draft.reason.trim() } })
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
              </>
            )}
            {canWrite && hold === 'None' ? (
              <form className={pages.actions} data-testid={`${id}-form`} onSubmit={(event) => {
                event.preventDefault()
                if (!valid(form)) return
                void run({ kind: 'request', key: generateOrderAttemptKey(), lineId: line.lineId, payload: {
                  expectedVersion: version, quantity: form.quantity.trim(), requestedDate: form.date.trim(),
                  deliveryAddress: form.address.trim() === '' ? null : form.address.trim() } })
              }}>
                <label htmlFor={`${id}-quantity`}>{T.quantity}</label>
                <input id={`${id}-quantity`} inputMode="decimal" value={form.quantity} disabled={locked}
                  onChange={(event) => setForm(line.lineId, { quantity: event.target.value })} />
                <label htmlFor={`${id}-date`}>{T.date}</label>
                <input id={`${id}-date`} type="date" value={form.date} disabled={locked}
                  onChange={(event) => setForm(line.lineId, { date: event.target.value })} />
                <label htmlFor={`${id}-address`}>{T.address}</label>
                <input id={`${id}-address`} value={form.address} disabled={locked}
                  onChange={(event) => setForm(line.lineId, { address: event.target.value })} />
                <Button type="submit" variant="primary" disabled={locked}>{T.request}</Button>
              </form>
            ) : null}
          </article>
        )
      })}
      {pending !== null && !busy ? (
        <Button type="button" variant="secondary" onClick={() => void run(pending)} data-testid="sales-shipment-requests-retry">{T.retry}</Button>
      ) : null}
      {notice === null ? null : (
        <p role="status" data-testid="sales-shipment-requests-notice">
          {notice.text}{notice.supportCode === null ? null : ` · ${T.supportCode(notice.supportCode)}`}
        </p>
      )}
    </section>
  )
}

function failureNotice(outcome: Extract<OrderCommandOutcome<ShipmentRequestMutation>, { type: 'http' }>): Notice {
  const supportCode = outcome.problem?.correlationId ?? null
  const code = outcome.problem?.code ?? null
  if (outcome.status === 401) return { text: T.unauthenticated, supportCode }
  if (outcome.status === 403) return { text: T.noAuthority, supportCode }
  if (outcome.status === 404) return { text: T.notFound, supportCode }
  if (code !== null && T.problem[code] !== undefined) return { text: T.problem[code], supportCode }
  if (outcome.status === 409) return { text: T.conflict, supportCode }
  if (outcome.status >= 500) return { text: T.serviceUnavailable, supportCode }
  return { text: code === null ? T.failed : T.failedWithCode(code), supportCode }
}
