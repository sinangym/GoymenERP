/**
 * UI-63 / S-09 "Satış faturaları": the company's Sales invoices, pinned to `GET /api/v1/sales/invoices?pageSize&cursor` (API-32,
 * `sales.invoices.read` only; Sales shell 1.20 `sales.invoices.list`). The server orders the list
 * (newest first) and offers no filter and no sort; paging follows the owner's cursor and the client never sorts, filters or
 * counts (LF-01).
 *
 * SAT-D238 (EK48): a user without `sales.orders.price.read` sees the list with the amounts WITHHELD by the server
 * (`amountDisclosure: Withheld`, both amounts null); each such cell says "Gizli" — never 0, never "—".
 *
 * A row's document number opens the existing invoice detail — `SalesInvoiceFinalizationPanel` (API-36, the same read under the
 * same two names) — below the list, addressed by `?fatura=<id>` so the selection survives a reload and the back button. The
 * panel's controls follow the Sales shell 1.27 invoice controls (`sales.invoices.write` / `approve` / `match` / `finalize`),
 * exactly as on the order's "Faturalar" tab; the server re-measures every command. A `fatura` value that is not a reference id
 * is ignored.
 *
 * The detail read needs the price name too, so a WITHHELD row's document number is plain text with a hint and opens nothing. The
 * disclosure is decided per caller, not per row: once the loaded rows show the amounts withheld from this user, ANY `fatura`
 * value — a loaded row, an id beyond the loaded pages, a random id — shows the same hint instead of the panel (no read that the
 * server would refuse with 403, which would also cost the user the shell's authority). The panel therefore waits for the first
 * page, and an empty list opens nothing: with no row the disclosure is unknown, and the company has no invoice to show.
 *
 * The document currency is its own column (D list finding): the currency code from the create form's currency reference (read
 * only with `sales.drafts.create`, as on the order screens), otherwise the currency's identity — never a guessed symbol.
 */

import { useContext } from 'react'
import { Link, useSearchParams } from 'react-router'
import { fetchSalesInvoicePage } from './invoiceListApi'
import type { SalesInvoiceSummary } from './invoiceListContract'
import { INVOICE_LIST_TEXT } from './invoiceListText'
import { INVOICE_STATE_TEXT } from './invoiceText'
import { SalesInvoiceFinalizationPanel } from './SalesInvoiceFinalization'
import { SalesInvoiceWaitingResend } from './SalesInvoiceWaitingResend'
import {
  SALES_CAPABILITY,
  SALES_ROUTE,
  SALES_INVOICE_APPROVE_CAPABILITY,
  SALES_INVOICE_FINALIZE_CAPABILITY,
  SALES_INVOICE_MATCH_CAPABILITY,
  SALES_INVOICE_WRITE_CAPABILITY,
} from './capabilities'
import { istanbulToday } from './orderDraftForm'
import { SalesCurrencySourceContext } from './referenceSource'
import { PoolContinuation, PoolPartyCell, rowParty } from './SalesPoolShared'
import { usePoolPages } from './usePoolPages'
import { formatBusinessDate, formatInstant } from './format'
import { isReferenceId } from './wirePrimitives'
import { useShellState } from '../shell/shellContext'
import { contextKey, contextKeyString, hasCapability } from '../shell/shellState'
import { CUSTOMER_RETURN_INVOICE_PARAM } from './customerReturnText'
import { StateBlock } from '../shell/StateBlock'
import { Button } from '../ui/Button'
import { DataTable, type DataTableColumn } from '../ui/DataTable'
import { SalesListExport } from './SalesListExport'
import styles from './SalesPool.module.css'

const T = INVOICE_LIST_TEXT
const SELECTED_PARAM = 'fatura'

export function SalesInvoiceListPage() {
  const shell = useShellState()
  const key = contextKey(shell)
  const namespace = key === null ? null : contextKeyString(key)
  return <InvoiceList key={namespace ?? 'no-context'} namespace={namespace} />
}

function InvoiceList({ namespace }: { readonly namespace: string | null }) {
  const shell = useShellState()
  const companyId = shell.activeContext?.scopeMode === 'single' ? shell.activeContext.companyId : null
  const list = usePoolPages(namespace, 'sales-invoices', fetchSalesInvoicePage, null)
  // The currencies reference is the create form's read (sales.drafts.create): without it a currency's identity is shown.
  const useCurrencies = useContext(SalesCurrencySourceContext)
  const currencies = useCurrencies(
    companyId !== null && hasCapability(shell, SALES_CAPABILITY.draftsCreate) ? companyId : '', istanbulToday())
  const currencyName = (currencyId: string) => (currencies.status === 'ready'
    ? currencies.data.find((candidate) => candidate.currencyId.toLowerCase() === currencyId.toLowerCase())?.code
    : undefined) ?? currencyId
  const [params, setParams] = useSearchParams()
  const requested = params.get(SELECTED_PARAM)
  const selectedId = isReferenceId(requested) ? requested : null
  const amountsWithheld = (list.rows ?? []).some((row) => row.amountDisclosure === 'Withheld')
  const selectedWithheld = selectedId !== null && amountsWithheld
  const detailReadable = list.rows !== null && list.rows.length > 0 && !amountsWithheld

  const select = (invoiceId: string | null) =>
    setParams(
      (current) => {
        const next = new URLSearchParams(current)
        if (invoiceId === null) next.delete(SELECTED_PARAM)
        else next.set(SELECTED_PARAM, invoiceId)
        return next
      },
      { replace: false },
    )

  const header = (
    <header className={styles.header}>
      <div className={styles.titleRow}>
        <h1 id="sales-invoices-heading" className={styles.title}>
          {T.heading}
        </h1>
        {hasCapability(shell, SALES_CAPABILITY.customerReturnsList) ? (
          <Link className={styles.link} to={SALES_ROUTE.customerReturns} data-testid="sales-invoices-customer-returns">
            {T.customerReturns}
          </Link>
        ) : null}
      </div>
      <p className={styles.muted}>{T.intro}</p>
    </header>
  )

  const detail = selectedWithheld ? (
    <section className={styles.section} aria-label={T.detailHeading} data-testid="sales-invoices-detail-withheld">
      <p className={styles.muted}>{T.detailWithheld}</p>
      <div className={styles.actions}>
        <Button type="button" variant="secondary" onClick={() => select(null)}>
          {T.close}
        </Button>
      </div>
    </section>
  ) : selectedId !== null && detailReadable && namespace !== null && companyId !== null ? (
      <section className={styles.section} aria-label={T.detailHeading} data-testid="sales-invoices-detail">
        <div className={styles.actions}>
          <Button type="button" variant="secondary" onClick={() => select(null)}>
            {T.close}
          </Button>
          {/* KLN-D126: a return is started and seen from its own invoice (reversible placement until the open question
              on the company-wide list is answered). Each link shows only with its own capability. */}
          {hasCapability(shell, SALES_CAPABILITY.customerReturnsCreate) ? (
            <Link className={styles.link} data-testid="sales-invoices-start-return"
              to={`${SALES_ROUTE.customerReturnCreate}?${CUSTOMER_RETURN_INVOICE_PARAM}=${encodeURIComponent(selectedId)}`}>
              {T.startReturn}
            </Link>
          ) : null}
          {hasCapability(shell, SALES_CAPABILITY.customerReturnsList) ? (
            <Link className={styles.link} data-testid="sales-invoices-invoice-returns"
              to={`${SALES_ROUTE.customerReturns}?${CUSTOMER_RETURN_INVOICE_PARAM}=${encodeURIComponent(selectedId)}`}>
              {T.invoiceReturns}
            </Link>
          ) : null}
        </div>
        <SalesInvoiceFinalizationPanel
          key={`invoice:${namespace}:${shell.routeEntryGeneration}:${selectedId}`}
          invoiceId={selectedId}
          companyId={companyId}
          namespace={namespace}
          entryGeneration={shell.routeEntryGeneration}
          canControl={hasCapability(shell, SALES_INVOICE_FINALIZE_CAPABILITY)}
          canWrite={hasCapability(shell, SALES_INVOICE_WRITE_CAPABILITY)}
          canApprove={hasCapability(shell, SALES_INVOICE_APPROVE_CAPABILITY)}
          canMatch={hasCapability(shell, SALES_INVOICE_MATCH_CAPABILITY)}
          canApproveDifference={
            hasCapability(shell, SALES_INVOICE_MATCH_CAPABILITY) && hasCapability(shell, SALES_INVOICE_APPROVE_CAPABILITY)
          }
          onRecorded={list.retryFirst}
        />
      </section>
    ) : null

  if (list.rows === null || list.rows.length === 0) {
    return (
      <section className={styles.page} aria-labelledby="sales-invoices-heading">
        {header}
        <StateBlock
          state={list.rows === null ? (list.firstState ?? { kind: 'initial-loading' }) : { kind: 'empty-no-data' }}
          subject={T.subject}
          onRetry={list.retryFirst}
        />
        {detail}
      </section>
    )
  }

  const columns: readonly DataTableColumn<SalesInvoiceSummary>[] = [
    {
      key: 'documentNo',
      header: T.documentNo,
      pin: 'start',
      cell: (row) =>
        row.amountDisclosure === 'Withheld' ? (
          <span data-testid={`sales-invoices-document-withheld-${row.id}`} title={T.detailWithheld}>
            {row.documentNo}
          </span>
        ) : (
          <Button
            type="button"
            variant="ghost"
            size="sm"
            aria-label={T.openLabel(row.documentNo)}
            aria-pressed={selectedId === row.id}
            onClick={() => select(selectedId === row.id ? null : row.id)}
          >
            {row.documentNo}
          </Button>
        ),
    },
    {
      key: 'state',
      header: T.state,
      cell: (row) => <span data-testid={`sales-invoices-state-${row.id}`}>{INVOICE_STATE_TEXT[row.state]}</span>,
    },
    { key: 'businessDate', header: T.businessDate, cell: (row) => formatBusinessDate(row.businessDate) },
    { key: 'customer', header: T.customer, cell: (row) => <PoolPartyCell partyId={row.partyId} party={rowParty(row)} /> },
    {
      key: 'currency',
      header: T.currency,
      cell: (row) => <span data-testid={`sales-invoices-currency-${row.id}`}>{currencyName(row.currencyId)}</span>,
    },
    {
      key: 'payable',
      header: T.payable,
      align: 'end',
      cell: (row) => (row.amountDisclosure === 'Withheld' ? <WithheldAmount id={`sales-invoices-payable-withheld-${row.id}`} /> : (
        <span className={styles.numeric}>{row.payableAmount}</span>
      )),
    },
    {
      key: 'functionalPayable',
      header: T.functionalPayable,
      align: 'end',
      cell: (row) => (row.amountDisclosure === 'Withheld' ? <WithheldAmount id={`sales-invoices-functional-withheld-${row.id}`} /> : (
        <span className={styles.numeric}>{row.functionalPayableAmount ?? T.none}</span>
      )),
    },
    { key: 'lineCount', header: T.lineCount, align: 'end', cell: (row) => <span className={styles.numeric}>{row.lineCount}</span> },
    { key: 'createdAt', header: T.createdAt, cell: (row) => formatInstant(row.createdAtUtc) },
  ]

  return (
    <section className={styles.page} aria-labelledby="sales-invoices-heading">
      {header}
      <SalesListExport list="invoices" filter={null} />
      <DataTable
        label={T.caption}
        columns={columns}
        rows={list.rows}
        rowKey={(row) => row.id}
        rowAttributes={(row) => ({ 'data-invoice-id': row.id })}
      />
      <PoolContinuation list={list} />
      {detailReadable && companyId !== null && hasCapability(shell, SALES_INVOICE_FINALIZE_CAPABILITY) ? (
        <SalesInvoiceWaitingResend key={`waiting:${namespace}`} companyId={companyId} onDone={list.retryFirst}
          candidates={list.rows.filter((row) => row.state === 'Finalized')} />
      ) : null}
      {detail}
    </section>
  )
}

/** SAT-D238: the server withheld this amount from the user; it is "Gizli", not a value. */
function WithheldAmount({ id }: { readonly id: string }) {
  return (
    <span data-testid={id} aria-label={INVOICE_LIST_TEXT.withheldLabel} title={INVOICE_LIST_TEXT.withheldLabel}>
      {INVOICE_LIST_TEXT.withheld}
    </span>
  )
}
