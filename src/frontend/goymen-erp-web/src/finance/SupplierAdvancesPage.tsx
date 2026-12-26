import { useEffect, useRef, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { StateBlock } from '../shell/StateBlock'
import { useShellState } from '../shell/shellContext'
import { contextKey, contextKeyString, hasCapability } from '../shell/shellState'
import { classifyOutcome, type RemoteViewState } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { currencyFallback } from './bankAccountText'
import { FINANCE_CAPABILITY } from './capabilities'
import { isBoundUuid } from './contract'
import { isPositiveDecimalText } from './decimalText'
import type { SupplierAdvanceOffset } from './supplierAdvanceContract'
import { fetchSupplierAdvancePending, sendSupplierAdvance, type SupplierAdvanceAttempt,
  type SupplierAdvanceCommandOutcome } from './supplierAdvanceHttp'
import { SUPPLIER_ADVANCE_TEXT as T } from './supplierAdvanceText'
import styles from './Finance.module.css'

/**
 * AG-043 (FNS-D144/D157): the supplier advance workspace. Link a supplier payment to its purchase order, and decide the
 * offsets the server proposed when the invoice was admitted — approve fully or partly, or reject with a reason. Every
 * amount and every refusal (foreign-currency item, stale proposal, return cap, maker-checker) is the server's; the screen
 * sends the user's choice with an idempotency key and shows the answer. An unknown outcome keeps its key for the retry.
 */
const unresolved = new Map<string, SupplierAdvanceAttempt>()

export function SupplierAdvancesPage() {
  const shell = useShellState(); const context = contextKey(shell)
  const namespace = context === null ? null : contextKeyString(context)
  return <Workspace key={`${namespace}:${shell.routeEntryGeneration}`} namespace={namespace} />
}

function useCommand(namespace: string | null, company: string, onSettled: () => void) {
  const boundary = useAuthBoundary()
  const [attempt, setAttempt] = useState<SupplierAdvanceAttempt | null>(() => namespace === null ? null : unresolved.get(namespace) ?? null)
  const [outcome, setOutcome] = useState<SupplierAdvanceCommandOutcome | null>(
    () => namespace !== null && unresolved.has(namespace) ? { type: 'unknown' } : null)
  const [sending, setSending] = useState(false)
  const mounted = useRef(true); const inFlight = useRef(false)
  useEffect(() => { mounted.current = true; return () => { mounted.current = false } }, [])
  const send = async (next: SupplierAdvanceAttempt, retry = false) => {
    if (namespace === null || inFlight.current || (outcome?.type === 'unknown' && !retry)) return
    inFlight.current = true; setSending(true); setAttempt(next); setOutcome(null); unresolved.set(namespace, next)
    try {
      const stamp = boundary.capture(); const result = await sendSupplierAdvance(company, next)
      if (result.type === 'refused' && (result.status === 401 || result.status === 403)) boundary.report(result.status, stamp)
      if (result.type !== 'unknown') unresolved.delete(namespace)
      if (mounted.current) { setOutcome(result); if (result.type !== 'unknown') onSettled() }
    } finally { inFlight.current = false; if (mounted.current) setSending(false) }
  }
  return { attempt, outcome, sending, frozen: sending || outcome?.type === 'unknown', send }
}

function Workspace({ namespace }: { readonly namespace: string | null }) {
  const shell = useShellState(); const boundary = useAuthBoundary()
  const company = shell.activeContext?.companyId ?? ''
  const single = namespace !== null && company !== '' && shell.activeContext?.scopeMode === 'single'
  const canLink = hasCapability(shell, FINANCE_CAPABILITY.supplierAdvancesLink)
  const canApprove = hasCapability(shell, FINANCE_CAPABILITY.supplierAdvanceOffsetsApprove)
  const [epoch, setEpoch] = useState(0)
  const query = useQuery({ queryKey: [namespace, shell.routeEntryGeneration, 'finance-supplier-advances', epoch], enabled: single && canApprove,
    queryFn: async ({ signal }) => { const stamp = boundary.capture(); const answer = await fetchSupplierAdvancePending(company, signal)
      if (answer.type === 'http' && (answer.status === 401 || answer.status === 403)) boundary.report(answer.status, stamp)
      return answer } })
  const command = useCommand(namespace, company, () => setEpoch(value => value + 1))
  const state = (query.isPending ? { kind: 'initial-loading' } : classifyOutcome(query.data ?? { type: 'malformed' })) as RemoteViewState<readonly SupplierAdvanceOffset[]>
  return <section className={styles.page} aria-labelledby="supplier-advances-title"><h1 id="supplier-advances-title">{T.title}</h1><p>{T.intro}</p>
    {!single ? <StateBlock state={{ kind: 'no-authorized-company' }} subject={T.subject} /> : <>
      {canLink ? <LinkForm frozen={command.frozen} send={attempt => void command.send(attempt)} /> : <><h2>{T.linkTitle}</h2><p>{T.noLink}</p></>}
      <h2>{T.pending}</h2>
      {!canApprove ? <p>{T.noApprove}</p>
        : state.kind !== 'ready' ? <StateBlock state={state} subject={T.subject} onRetry={() => void query.refetch()} /> : <>
          <button type="button" disabled={command.frozen} onClick={() => void query.refetch()}>{T.refresh}</button>
          <Pending items={state.data} frozen={command.frozen} send={attempt => void command.send(attempt)} />
        </>}
    </>}
    <Outcome outcome={command.outcome} sending={command.sending}
      retry={command.attempt === null ? null : () => void command.send(command.attempt!, true)} />
  </section>
}

function LinkForm({ frozen, send }: { readonly frozen: boolean; readonly send: (attempt: SupplierAdvanceAttempt) => void }) {
  const [paymentId, setPaymentId] = useState(''); const [orderId, setOrderId] = useState('')
  const payment = paymentId.trim(); const order = orderId.trim()
  const invalid = (payment !== '' && !isBoundUuid(payment)) || (order !== '' && !isBoundUuid(order))
  return <fieldset disabled={frozen}><legend>{T.linkTitle}</legend><p>{T.linkHint}</p><p role="note">{T.cancelledOrderNote}</p>
    <label>{T.paymentId}<input value={paymentId} onChange={event => setPaymentId(event.target.value)} /></label>
    <label>{T.purchaseOrderId}<input value={orderId} onChange={event => setOrderId(event.target.value)} /></label>
    {invalid ? <p role="alert">{T.invalidId}</p> : null}
    <button type="button" disabled={!isBoundUuid(payment) || !isBoundUuid(order)} onClick={() => send({ operation: 'link',
      key: crypto.randomUUID(), request: { paymentId: payment, purchaseOrderId: order } })}>{T.link}</button>
  </fieldset>
}

function Pending({ items, frozen, send }: { readonly items: readonly SupplierAdvanceOffset[]; readonly frozen: boolean
  readonly send: (attempt: SupplierAdvanceAttempt) => void }) {
  const [amounts, setAmounts] = useState<Readonly<Record<string, string>>>({})
  const [reasons, setReasons] = useState<Readonly<Record<string, string>>>({})
  if (items.length === 0) return <p>{T.noPending}</p>
  return <div className={styles.tableWrap}><table className={styles.table}><caption>{T.pending}</caption><thead><tr>
    <th scope="col">{T.payment}</th><th scope="col">{T.invoice}</th><th scope="col">{T.order}</th><th scope="col">{T.account}</th>
    <th scope="col">{T.currency}</th><th scope="col">{T.proposedAmount}</th><th scope="col">{T.proposedBy}</th>
    <th scope="col">{T.proposedAt}</th><th scope="col">{T.decision}</th></tr></thead>
    <tbody>{items.map(item => {
      const amount = (amounts[item.id] ?? item.proposedAmount).trim(); const reason = (reasons[item.id] ?? '').trim()
      return <tr key={item.id}><td>{T.ref(item.paymentId)}</td><td>{T.ref(item.invoiceId)}</td><td>{T.ref(item.purchaseOrderId)}</td>
        <td>{T.ref(item.companyAccountId)}</td><td>{currencyFallback(item.currencyId)}</td><td>{item.proposedAmount}</td>
        <td>{item.proposedBy}</td><td>{item.proposedAtUtc}</td>
        <td><fieldset disabled={frozen}>
          <label>{T.amount}<input inputMode="decimal" value={amounts[item.id] ?? item.proposedAmount} aria-describedby={`amount-hint-${item.id}`}
            onChange={event => setAmounts(previous => ({ ...previous, [item.id]: event.target.value }))} /></label>
          <small id={`amount-hint-${item.id}`}>{T.amountHint}</small>
          {!isPositiveDecimalText(amount) ? <p role="alert">{T.invalidAmount}</p> : null}
          <button type="button" disabled={!isPositiveDecimalText(amount)} onClick={() => send({ operation: 'approve', key: crypto.randomUUID(),
            proposalId: item.id, request: { expectedVersion: item.version, amount } })}>{T.approve}</button>
          <label>{T.rejectReason}<textarea maxLength={1000} value={reasons[item.id] ?? ''}
            onChange={event => setReasons(previous => ({ ...previous, [item.id]: event.target.value }))} /></label>
          <button type="button" disabled={reason === ''} onClick={() => send({ operation: 'reject', key: crypto.randomUUID(),
            proposalId: item.id, request: { expectedVersion: item.version, reason } })}>{T.reject}</button>
        </fieldset></td></tr>
    })}</tbody></table></div>
}

function Outcome({ outcome, sending, retry }: { readonly outcome: SupplierAdvanceCommandOutcome | null; readonly sending: boolean
  readonly retry: (() => void) | null }) {
  if (outcome === null) return null
  if (outcome.type === 'unknown') return <div role="alert"><p>{T.unknown}</p>
    <button type="button" disabled={sending || retry === null} onClick={() => retry?.()}>{T.resend}</button></div>
  if (outcome.type === 'applied') return <p role="status">{outcome.replay ? T.replayed
    : outcome.result.link !== null ? T.linked : T.done}</p>
  const message = outcome.code !== null ? T.codes[outcome.code] ?? T.refused
    : outcome.status === 409 ? T.idempotencyConflict : outcome.status === 403 ? T.status403 : outcome.status === 404 ? T.status404 : T.status400
  return <div role="alert"><p>{T.refused} {message}</p></div>
}
