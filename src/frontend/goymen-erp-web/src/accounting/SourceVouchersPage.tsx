import { useEffect, useRef, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { StateBlock } from '../shell/StateBlock'
import { useShellState } from '../shell/shellContext'
import { contextKey, contextKeyString, hasCapability } from '../shell/shellState'
import { classifyOutcome, type RemoteViewState } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { EXPENSE_VAT_TEXT, foreignLineText, SOURCE_VOUCHER_TEXT as T, originalVoucherLabel, retryRefusedLabel, sourceVoucherKindLabel, waitingKindLabel, waitingReasonLabel } from './sourceVoucherText'
import { approveSourceVoucher, fetchSourceVouchers, isExpenseClaimVoucher, isKnownSourceVoucherKind, retryWaitingDocument, type SourceVoucher, type SourceVoucherAttempt, type SourceVoucherList, type SourceVoucherOutcome, type WaitingRetryAttempt, type WaitingRetryOutcome, type WaitingSourceDocument } from './sourceVoucherApi'
import { formatInstant } from '../work/workText'
import { ACCOUNTING_CAPABILITY } from './capabilities'
import { shortRef } from './accountingText'
import styles from './Accounting.module.css'
import { ExpenseVatPanel } from './ExpenseVatPanel'
import { SourceVoucherReversalPanel } from './SourceVoucherReversalPanel'
import { CostComparisonPanel } from './CostComparisonPanel'
import { ProductionCostPanel } from './ProductionCostPanel'
import { StockClassTransferPanel } from './StockClassTransferPanel'
import { PurchaseCostReversalPanel } from './PurchaseCostReversalPanel'

/** Trying again cannot help these: they wait for a rule or for the reversal route, not for an answer that may change. */
const WITHOUT_RETRY: readonly string[] = ['finance_reversal_pending']

/** Documents nobody can act on here; they are only shown. */
function DocumentsApart({ id, title, note, rows, more }: { readonly id: string; readonly title: string; readonly note: string
  readonly rows: readonly WaitingSourceDocument[] | undefined; readonly more: ((count: number) => string) | null }) {
  if (rows === undefined || rows.length === 0) return null
  return <section aria-labelledby={id}><h2 id={id}>{title}</h2><p>{note}</p>
    {more === null ? null : <p role="note">{more(rows.length)}</p>}
    <div className={styles.tableWrap}><table aria-labelledby={id} className={styles.table}>
      <thead><tr><th scope="col">{T.source}</th><th scope="col">{T.waitingRecord}</th><th scope="col">{T.status}</th><th scope="col">{T.mikroSince}</th></tr></thead>
      <tbody>{rows.map(item => <tr key={item.sourceDocumentId}><td>{waitingKindLabel(item.documentKind, item.reasonCode)}</td>
        <td className={styles.mono} title={item.invoiceId}>{shortRef(item.invoiceId)}</td><td>{waitingReasonLabel(item.reasonCode)}</td>
        <td>{formatInstant(item.firstAttemptedAtUtc)}</td></tr>)}</tbody></table></div></section>
}

export function SourceVouchersPage({ mode }: { readonly mode: 'read' | 'approve' }) {
  const shell = useShellState(); const context = contextKey(shell)
  const namespace = context === null ? null : contextKeyString(context)
  return <Page key={`${namespace}:${shell.routeEntryGeneration}:${mode}`} namespace={namespace} mode={mode} />
}
const isHeld = (row: SourceVoucher) => row.mikroOwned === true || row.ownerUnknown === true
const statusText = (row: SourceVoucher) => row.mikroOwned ? T.mikroDraft : row.ownerUnknown ? T.ownerUnknown : row.periodClosed ? T.periodClosed : T.statuses[row.status]

function Page({ namespace, mode }: { readonly namespace: string | null; readonly mode: 'read' | 'approve' }) {
  const shell = useShellState(); const boundary = useAuthBoundary()
  const company = shell.activeContext?.companyId ?? ''; const actor = shell.activeContext?.userId ?? ''
  const single = namespace !== null && company !== '' && shell.activeContext?.scopeMode === 'single'
  const [selected, setSelected] = useState<string | null>(null)
  const [attempt, setAttempt] = useState<SourceVoucherAttempt | null>(null)
  const [outcome, setOutcome] = useState<SourceVoucherOutcome | null>(null)
  const [sending, setSending] = useState(false); const inFlight = useRef(false); const mounted = useRef(true)
  const [reversalFrozen, setReversalFrozen] = useState(false)
  const [splitting, setSplitting] = useState<{ readonly id: string; readonly turn: number } | null>(null); const [returnReason, setReturnReason] = useState(''); const [splitFrozen, setSplitFrozen] = useState(false)
  const [retryAttempt, setRetryAttempt] = useState<WaitingRetryAttempt | null>(null)
  const [retryOutcome, setRetryOutcome] = useState<WaitingRetryOutcome | null>(null)
  const canRetry = hasCapability(shell, ACCOUNTING_CAPABILITY.normalDraftCreate)
  useEffect(() => { mounted.current = true; return () => { mounted.current = false } }, [])
  const query = useQuery({ queryKey: [namespace, shell.routeEntryGeneration, 'accounting-source-vouchers'], enabled: single,
    queryFn: async ({ signal }) => { const security = boundary.capture(); const answer = await fetchSourceVouchers(company, signal)
      if (answer.type === 'http' && [401, 403].includes(answer.status)) boundary.report(answer.status as 401 | 403, security)
      return answer } })
  const frozen = sending || outcome?.type === 'unknown' || reversalFrozen || splitFrozen || retryOutcome?.type === 'unknown'
  const send = async (next: SourceVoucherAttempt, retry = false) => {
    if (!single || mode !== 'approve' || inFlight.current || outcome?.type === 'unknown' && !retry) return
    inFlight.current = true; setSending(true); setAttempt(next); setOutcome(null)
    try { const security = boundary.capture(); const answer = await approveSourceVoucher(company, next)
      if (answer.type === 'refused' && [401, 403].includes(answer.status)) boundary.report(answer.status as 401 | 403, security)
      if (mounted.current) { setOutcome(answer)
        if (answer.type === 'applied' || answer.type === 'refused' && answer.status === 409) void query.refetch() }
    } finally { inFlight.current = false; if (mounted.current) setSending(false) }
  }
  const retryWaiting = async (next: WaitingRetryAttempt) => {
    if (!single || !canRetry || inFlight.current) return
    inFlight.current = true; setSending(true); setRetryAttempt(next); setRetryOutcome(null)
    try { const security = boundary.capture(); const answer = await retryWaitingDocument(company, next)
      if (answer.type === 'refused' && [401, 403].includes(answer.status)) boundary.report(answer.status as 401 | 403, security)
      if (mounted.current) { setRetryOutcome(answer)
        if (answer.type !== 'unknown') void query.refetch() }
    } finally { inFlight.current = false; if (mounted.current) setSending(false) }
  }
  const state = (query.isPending ? { kind: 'initial-loading' } : classifyOutcome(query.data ?? { type: 'malformed' })) as RemoteViewState<SourceVoucherList>
  const row = state.kind === 'ready' ? state.data.items.find(item => item.id === selected) : undefined
  return <section className={styles.page} aria-labelledby="source-voucher-title"><h1 id="source-voucher-title">{T.title}</h1><p>{T.intro}</p>
    {!single ? <StateBlock state={{ kind: 'no-authorized-company' }} subject={T.subject} />
      : state.kind !== 'ready' ? <StateBlock state={state} subject={T.subject} onRetry={() => void query.refetch()} /> : <>
        <button type="button" disabled={frozen} onClick={() => void query.refetch()}>{T.refresh}</button>
        {state.data.items.length === 0 ? <p>{T.empty}</p> : <div className={styles.tableWrap}><table aria-labelledby="source-voucher-title" className={styles.table}>
          <thead><tr><th scope="col">{T.source}</th><th scope="col">{T.invoice}</th><th scope="col">{T.date}</th><th scope="col">{T.amount}</th><th scope="col">{T.status}</th><th scope="col">{T.select}</th></tr></thead>
          <tbody>{state.data.items.map(item => <tr key={item.id}><td>{sourceVoucherKindLabel(item.documentKind)}</td>
            <td>{item.officialInvoiceNo ?? T.missingNumber}</td><td>{item.documentDate}</td><td>{item.functionalPayable}</td><td>{statusText(item)}</td>
            <td><button type="button" disabled={frozen} onClick={() => { setSelected(item.id); setOutcome(null); setAttempt(null); setReturnReason('') }}>{T.select}</button></td></tr>)}</tbody>
        </table></div>}
        <section aria-labelledby="source-voucher-waiting-title"><h2 id="source-voucher-waiting-title">{T.waitingTitle}</h2>
          {state.data.waiting.length === 0 ? <p>{T.waitingEmpty}</p> : <><p>{T.waitingNote}</p>{state.data.hasMoreWaiting ? <p role="note">{T.waitingMore(state.data.waiting.length)}</p> : null}<div className={styles.tableWrap}>
            <table aria-labelledby="source-voucher-waiting-title" className={styles.table}><thead><tr><th scope="col">{T.source}</th><th scope="col">{T.waitingRecord}</th>
              <th scope="col">{T.waitingReason}</th><th scope="col">{T.waitingSince}</th><th scope="col">{T.waitingLast}</th>{canRetry ? <th scope="col">{T.retryAction}</th> : null}</tr></thead>
              <tbody>{state.data.waiting.map(item => <tr key={item.sourceDocumentId}><td>{waitingKindLabel(item.documentKind, item.reasonCode)}</td>
                <td className={styles.mono} title={item.invoiceId}>{shortRef(item.invoiceId)}</td><td>{waitingReasonLabel(item.reasonCode)}
                  {item.originalVoucher === undefined ? null : <p>{originalVoucherLabel(item.originalVoucher, item.documentKind)}</p>}</td>
                <td>{formatInstant(item.firstAttemptedAtUtc)}</td><td>{formatInstant(item.lastAttemptedAtUtc)}</td>
                {canRetry ? <td>{WITHOUT_RETRY.includes(item.reasonCode) ? null : item.reasonCode === 'expense_vat_pending' ? <button type="button" disabled={frozen}
                  aria-label={`${EXPENSE_VAT_TEXT.open}: ${waitingKindLabel(item.documentKind, item.reasonCode)} ${shortRef(item.invoiceId)}`}
                  onClick={() => setSplitting(current => ({ id: item.sourceDocumentId, turn: (current?.turn ?? 0) + 1 }))}>{EXPENSE_VAT_TEXT.open}</button> : <button type="button" disabled={frozen}
                  aria-label={`${T.retry}: ${waitingKindLabel(item.documentKind, item.reasonCode)} ${shortRef(item.invoiceId)}`}
                  onClick={() => void retryWaiting({ sourceDocumentId: item.sourceDocumentId, key: crypto.randomUUID() })}>
                  {sending && retryAttempt?.sourceDocumentId === item.sourceDocumentId ? T.retrying : T.retry}</button>}</td> : null}</tr>)}</tbody></table></div></>}
          {canRetry && splitting !== null && namespace !== null ? <ExpenseVatPanel key={splitting.turn} company={company} namespace={namespace}
            sourceDocumentId={splitting.id} onFrozenChange={setSplitFrozen} onChanged={() => void query.refetch()} /> : null}
          {retryOutcome?.type === 'drafted' ? <p role="status">{T.retryDrafted}</p> : null}
          {retryOutcome?.type === 'cost-proposed' ? <p role="status">{T.retryCostProposed}</p> : null}
          {retryOutcome?.type === 'waiting' ? <p role="status">{T.retryWaiting} {waitingReasonLabel(retryOutcome.reasonCode)}</p> : null}
          {retryOutcome?.type === 'refused' ? <p role="alert">{retryRefusedLabel(retryOutcome.status)}</p> : null}
          {retryOutcome?.type === 'unknown' ? <div role="alert"><p>{T.retryUnknown}</p><button type="button" disabled={sending || retryAttempt === null}
            onClick={() => retryAttempt !== null && void retryWaiting(retryAttempt)}>{T.retryResend}</button></div> : null}
        </section>
        {namespace === null ? null : <ProductionCostPanel company={company} namespace={namespace} />}
        {namespace === null ? null : <StockClassTransferPanel company={company} namespace={namespace} />}
        {namespace === null ? null : <PurchaseCostReversalPanel company={company} namespace={namespace} />}
        {namespace === null ? null : <CostComparisonPanel company={company} actor={actor} namespace={namespace} canEnter={canRetry}
          canControl={hasCapability(shell, ACCOUNTING_CAPABILITY.normalDraftApprove)} />}
        <DocumentsApart id="source-voucher-rule-title" title={T.withoutRuleTitle} note={T.withoutRuleNote} rows={state.data.withoutRule}
          more={state.data.hasMoreWithoutRule ? T.withoutRuleMore : null} />
        <DocumentsApart id="source-voucher-mikro-title" title={T.mikroTitle} note={T.mikroNote} rows={state.data.mikroOwned}
          more={state.data.hasMoreMikroOwned ? T.mikroMore : null} />
        {selected !== null && row === undefined ? <StateBlock state={{ kind: 'not-found' }} subject={T.subject} /> : null}
        {row === undefined ? null : <><h2>{row.officialInvoiceNo ?? T.missingNumber}</h2><p>{statusText(row)}</p>
          <div className={styles.tableWrap}><table aria-label={`${T.title} · ${row.officialInvoiceNo ?? T.missingNumber}`} className={styles.table}><thead><tr><th scope="col">{T.account}</th><th scope="col">{T.side}</th><th scope="col">{T.lineAmount}</th></tr></thead>
            <tbody>{row.lines.map(line => <tr key={line.lineNumber}><td>{line.accountCode === null ? T.accountMissing : `${line.accountCode} · ${line.accountName}`}</td>
              <td>{line.side === 1 ? T.debit : T.credit}</td><td>{line.functionalAmount}{line.foreign === undefined ? null : <p>{foreignLineText(line.foreign)}</p>}</td></tr>)}</tbody></table></div>
          {isKnownSourceVoucherKind(row.documentKind) ? null : <p role="note">{T.unknownKindNote}</p>}
          {row.offsetDay === undefined ? null : <p role="note">{T.offsetDay(row.offsetDay)}</p>}
          {row.advanceUnknown === true ? <p role="note">{T.advanceUnknown}</p> : null}
          {row.mikroOwned ? <p role="note">{T.mikroDraftNote}</p> : null}
          {row.ownerUnknown ? <p role="note">{T.ownerUnknownNote}</p> : null}
          {row.periodClosed && !isHeld(row) ? <p role="note">{T.periodClosedNote}</p> : null}
          {row.status === 'PeriodWaiting' && !isHeld(row) && !row.periodClosed ? <p role="note">{T.period}</p> : null}
          {row.cancellationReason !== null ? <p>{row.cancellationReason}</p> : null}
          {['CancellationReversalPending', 'CancelledByReversal'].includes(row.status) && namespace !== null
            ? <SourceVoucherReversalPanel key={row.id} row={row} namespace={namespace}
              onFrozenChange={setReversalFrozen} onChanged={() => void query.refetch()} /> : null}
          {mode === 'approve' && row.status === 'AwaitingApproval' && !isHeld(row) && isKnownSourceVoucherKind(row.documentKind) ? row.sourceActorId.toLowerCase() === actor.toLowerCase()
            ? <p>{T.own}</p> : row.preparedBy?.toLowerCase() === actor.toLowerCase() ? <p>{T.ownSplit}</p> : <button type="button" disabled={frozen} onClick={() => void send({ id: row.id, key: crypto.randomUUID(), expectedVersion: row.version })}>{T.approve}</button> : null}
          {mode === 'approve' && ['AwaitingApproval', 'PeriodWaiting'].includes(row.status) && isExpenseClaimVoucher(row.documentKind)
            && row.sourceActorId.toLowerCase() !== actor.toLowerCase() && row.preparedBy?.toLowerCase() !== actor.toLowerCase()
            ? <fieldset disabled={frozen}><legend>{T.returnTitle}</legend><p>{T.returnNote}</p>
              <label className={styles.control}>{T.returnReason}<input value={returnReason} maxLength={500} onChange={event => setReturnReason(event.target.value)} /></label>
              <button type="button" disabled={returnReason.trim() === ''} onClick={() => void send({ id: row.id, key: crypto.randomUUID(), expectedVersion: row.version,
                returnReason: returnReason.trim() })}>{T.returnAction}</button></fieldset> : null}
        </>}
      </>}
    {outcome?.type === 'unknown' ? <div role="alert"><p>{T.unknown}</p><button type="button" disabled={sending || attempt === null}
      onClick={() => attempt !== null && void send(attempt, true)}>{T.resend}</button></div> : null}
    {outcome?.type === 'refused' ? <p role="alert">{outcome.code === 'source_voucher_owner_not_erp' ? T.ownerNotErp
      : `${outcome.code === 'source_voucher_original_not_standing' ? T.originalNotStanding : T.refused} (${outcome.status})`}</p> : null}
    {outcome?.type === 'applied' ? <p role="status">{attempt?.returnReason === undefined ? T.done : T.returnDone}</p> : null}
  </section>
}
