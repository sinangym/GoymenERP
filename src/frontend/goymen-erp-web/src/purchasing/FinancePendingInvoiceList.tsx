/** YOL-D259: finalised invoices Finance has not taken yet, offered again one after the other. Nothing is shown while none waits. */
import { useEffect, useRef, useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from 'react-router'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { Button } from '../ui/Button'
import { fetchFinancePendingInvoices, submitInvoiceCommand } from './incomingInvoiceApi'
import type { IncomingInvoice, InvoiceCommand, InvoiceCommandResponse } from './incomingInvoiceContract'
import { FINANCE_PENDING_TEXT as T, INCOMING_INVOICE_TEXT, incomingInvoiceFinanceText } from './incomingInvoiceText'
import type { AdjustmentOutcome } from './receiptAdjustmentApi'
import { useReceiptAdjustmentAttempt } from './useReceiptAdjustmentAttempt'

interface Props { readonly company: string; readonly namespace: string; readonly entry: number; readonly canSend: boolean }
/** The invoices of one press of the button, and how many of them have an answer. */
interface Round { readonly items: readonly IncomingInvoice[]; readonly done: number }
const nothing = () => {}
function resultText(outcome: AdjustmentOutcome<InvoiceCommandResponse>): string {
  if (outcome.type === 'applied') return incomingInvoiceFinanceText(outcome.response.financeOutcome, outcome.response.financeReason) ?? T.admitted
  return outcome.type === 'unknown' ? T.unknown : outcome.status === 409 ? T.changed : T.failed
}
function PendingRow({ company, namespace, invoice, turn, onAnswer }: { readonly company: string; readonly namespace: string;
  readonly invoice: IncomingInvoice; readonly turn: boolean; readonly onAnswer: () => void }) {
  // The invoice page keeps its command under the same scope: an answer that never came is asked again with its own key, here or there.
  const attempt = useReceiptAdjustmentAttempt<InvoiceCommand, InvoiceCommandResponse>(JSON.stringify([namespace, 'invoice-command', invoice.id]),
    namespace, (command, key) => submitInvoiceCommand(company, invoice.id, command, key), nothing)
  const started = useRef(false)
  useEffect(() => {
    if (!turn) return
    if (!started.current) {
      started.current = true
      if (attempt.snapshot !== null) attempt.retry()
      else attempt.submit({ action: 'finance-admission', request: { expectedVersion: invoice.version } })
    } else if (!attempt.sending && attempt.outcome !== null) { started.current = false; onAnswer() }
  }, [turn, attempt, invoice.version, onAnswer])
  return <li><Link to={`/satinalma/faturalar/${encodeURIComponent(invoice.id)}`}>{invoice.officialNumber}</Link>
    {attempt.sending ? <p>{T.sending}</p> : attempt.outcome === null ? null : <p>{resultText(attempt.outcome)}</p>}</li>
}
export function FinancePendingInvoiceList({ company, namespace, entry, canSend }: Props) {
  const boundary = useAuthBoundary(), client = useQueryClient()
  const [page, setPage] = useState(0), [round, setRound] = useState<Round | null>(null)
  const read = useQuery({ queryKey: [namespace, 'incoming-invoices', entry, 'finance-pending', page], retry: false,
    queryFn: async ({ signal }) => {
      const fence = boundary.capture(), answer = await fetchFinancePendingInvoices(company, page, signal)
      if (answer.type === 'http' && (answer.status === 401 || answer.status === 403)) boundary.report(answer.status, fence)
      return answer
    } })
  const running = round !== null && round.done < round.items.length
  const refresh = () => void client.invalidateQueries({ queryKey: [namespace, 'incoming-invoices'] })
  function answered() {
    if (round === null) return
    setRound({ ...round, done: round.done + 1 })
    if (round.done + 1 === round.items.length) refresh()
  }
  const data = read.data?.type === 'ok-single' ? read.data.data : null
  if (round === null && (read.isFetching || read.data === undefined || data?.items.length === 0 && page === 0)) return null
  const items = round?.items ?? data?.items
  return <section aria-labelledby="finance-pending-heading" data-testid="finance-pending">
    <h2 id="finance-pending-heading">{T.heading}</h2>
    {items === undefined ? read.data === undefined ? null
      : <StateBlock subject={T.heading} state={classifyOutcome(read.data)} onRetry={() => void read.refetch()} />
      : <><ul>{items.map((invoice, index) => <PendingRow key={invoice.id} company={company} namespace={namespace} invoice={invoice}
        turn={round !== null && round.done === index} onAnswer={answered} />)}</ul>
      {round === null ? null : <p role="status">{T.progress(round.done, round.items.length)}</p>}
      {canSend && round === null && items.length > 0 ? <><p>{T.hint}</p>
        <Button type="button" onClick={() => setRound({ items, done: 0 })}>{T.resend}</Button></> : null}
      {round !== null && !running ? <Button type="button" onClick={() => { setPage(0); setRound(null); refresh() }}>{T.reload}</Button> : null}
      {round !== null || page === 0 && data?.hasNext !== true ? null : <>
        <Button type="button" disabled={page === 0} onClick={() => setPage(page - 1)}>{INCOMING_INVOICE_TEXT.previous}</Button>
        <Button type="button" disabled={data?.hasNext !== true} onClick={() => setPage(page + 1)}>{INCOMING_INVOICE_TEXT.next}</Button></>}</>}
  </section>
}
