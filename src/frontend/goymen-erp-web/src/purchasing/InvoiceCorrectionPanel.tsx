import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Link } from 'react-router'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome } from '../shell/uiState'
import { Button } from '../ui/Button'
import { Field } from '../ui/Field'
import { DataTable } from '../ui/DataTable'
import { currencyShown, WithCurrencyCodes } from '../finance/currencyCodes'
import { fetchInvoiceCorrection } from './incomingInvoiceApi'
import type { IncomingInvoice, InvoiceCommand } from './incomingInvoiceContract'
import type { InvoiceCorrection, InvoiceCorrectionReceipt } from './invoiceCorrectionContract'
import { INCOMING_INVOICE_PROBLEM_TEXT, INCOMING_INVOICE_STATUS as STATUS, INCOMING_INVOICE_TEXT as IT } from './incomingInvoiceText'
import { INVOICE_CORRECTION_PROBLEM, INVOICE_CORRECTION_TEXT as T } from './invoiceCorrectionText'
import styles from './IncomingInvoicePages.module.css'

interface Props { readonly company: string; readonly namespace: string; readonly entry: number; readonly invoice: IncomingInvoice; readonly locked: boolean
  readonly canLink: boolean; readonly canSettle: boolean; readonly pathOf: (id: string) => string; readonly submit: (command: InvoiceCommand) => void }
const shownQuantity = (value: string) => value.replace('.', ',')

/** ALS-D168: received, returned and left; the expected amount apart from the confirmed debt; the document that ends the wait. */
export function InvoiceCorrectionPanel(props: Props) {
  const { company, namespace, entry, invoice } = props, boundary = useAuthBoundary()
  const read = useQuery({ queryKey: [namespace, 'incoming-invoices', entry, 'correction', invoice.id, invoice.version], retry: false, queryFn: async ({ signal }) => {
    const fence = boundary.capture(), answer = await fetchInvoiceCorrection(company, invoice, signal)
    if (answer.type === 'http' && (answer.status === 401 || answer.status === 403)) boundary.report(answer.status, fence)
    return answer
  } })
  const data = read.data
  return <section aria-labelledby="invoice-correction-heading" data-testid="invoice-correction">
    <h3 id="invoice-correction-heading">{T.heading}</h3><p>{T.intro}</p>
    {read.isFetching || data === undefined ? <StateBlock subject={T.subject} state={{ kind: 'initial-loading' }} />
      : data.type !== 'ok-single' ? <StateBlock subject={T.subject} state={classifyOutcome(data)} onRetry={() => void read.refetch()} /> : <Body {...props} view={data.data} />}
  </section>
}
function Body({ view, invoice, locked, canLink, canSettle, pathOf, submit }: Props & { readonly view: InvoiceCorrection }) {
  const [reason, setReason] = useState(''), [invalid, setInvalid] = useState(false)
  const linked = view.documents.find((item) => item.linked), ready = linked?.status === 'FinancePending' || linked?.status === 'FinanceAccepted'
  function settle() {
    if (linked === undefined) return
    setInvalid(!reason.trim())
    if (reason.trim()) submit({ action: 'correction-settlement', request: { expectedVersion: invoice.version, correctedInvoiceId: linked.invoiceId, reason: reason.trim() } })
  }
  return <WithCurrencyCodes>{(codes) => {
    const money = (value: string | null, missing: string) => value === null ? missing : `${value} ${currencyShown(view.currencyId, codes)}`
    return <>
      <DataTable<InvoiceCorrectionReceipt> label={T.receipts} rows={view.receipts} rowKey={(item) => item.goodsAcceptanceId} columns={[
        { key: 'order', header: T.columns.order, cell: (item) => `${item.purchaseOrderNumber ?? IT.orderUnavailable} / ${item.orderLineNo}` },
        { key: 'accepted', header: T.columns.accepted, align: 'end', cell: (item) => shownQuantity(item.acceptedQuantity) },
        { key: 'returned', header: T.columns.returned, align: 'end', cell: (item) => shownQuantity(item.returnedQuantity) },
        { key: 'remaining', header: T.columns.remaining, align: 'end', cell: (item) => shownQuantity(item.remainingQuantity) },
        { key: 'invoiced', header: T.columns.invoiced, align: 'end', cell: (item) => shownQuantity(item.invoicedQuantity) },
        { key: 'expected', header: T.columns.expected, align: 'end', cell: (item) => money(item.expectedNet, T.unknown) }]} />
      <p>{T.unit}</p>
      <dl className={styles.amounts}><dt>{T.expected}</dt><dd>{money(view.expectedNet, T.unknown)}</dd>
        <dt>{T.confirmed}</dt><dd>{money(view.confirmedPayable, T.none)}</dd></dl>
      <section aria-label={T.documents}><h4>{T.documents}</h4>
        {view.documents.length === 0 ? <p>{T.noDocuments}</p> : null}
        {view.documents.map((item) => <article key={item.invoiceId} className={styles.card}>
          <p><Link to={pathOf(item.invoiceId)}>{item.officialNumber}</Link> — {item.invoiceDate} — {STATUS[item.status]}</p>
          <p>{T.net}: {money(item.net, T.unknown)}; {T.payable}: {money(item.payable, T.unknown)}</p>
          {item.linked ? <p>{T.linked}</p> : item.blockedCode !== undefined ? <p role="note">{INVOICE_CORRECTION_PROBLEM[item.blockedCode]
            ?? INCOMING_INVOICE_PROBLEM_TEXT[item.blockedCode] ?? IT.blockedReceipt}</p>
            : canLink ? <Button type="button" disabled={locked} aria-label={T.linkOf(item.officialNumber, linked === undefined ? T.link : T.relink)}
              onClick={() => submit({ action: 'correction-link', request: { expectedVersion: invoice.version, correctedInvoiceId: item.invoiceId } })}>
              {linked === undefined ? T.link : T.relink}</Button> : null}
        </article>)}
        {linked === undefined ? <p>{T.next}</p> : null}
      </section>
      {linked === undefined ? null : <fieldset disabled={locked}><legend>{T.settleHeading}</legend>
        <p>{T.settleHint}</p><p>{T.notReopened}</p><p>{T.notOfficial}</p>
        {!ready ? <p role="note">{T.settleWaits}</p> : !canSettle ? null : <>
          <Field label={T.settleReason}>{(field) => <textarea {...field} maxLength={2000} value={reason} onChange={(event) => setReason(event.target.value)} />}</Field>
          {invalid ? <p role="alert">{T.invalidReason}</p> : null}
          <Button type="button" onClick={settle}>{T.settle}</Button></>}
      </fieldset>}
    </>
  }}</WithCurrencyCodes>
}
