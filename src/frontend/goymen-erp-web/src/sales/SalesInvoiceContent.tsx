/**
 * E-04: the content of one sales invoice as `GET /sales/invoices/{id}` answered it — the lines, the VAT groups, the totals (and
 * their functional-currency equivalent when the server sends one) and the exchange rate. Every number is the server's text, in
 * the server's order: the screen never adds, splits, rounds or re-derives an amount (AGENTS.md: "Fiyat/formül/toleransı ekran
 * içinde yeniden yazma").
 */
import type { InvoiceAmounts, InvoiceLine, InvoiceRate, InvoiceVatGroup } from './invoiceFinalizationContract'
import { formatBusinessDate } from './format'
import { INVOICE_CONTENT_TEXT as T } from './invoiceText'
import styles from './SalesPages.module.css'

function AmountFacts({ amounts, label, testId }: { readonly amounts: InvoiceAmounts; readonly label: string; readonly testId: string }) {
  return (
    <dl className={styles.facts} aria-label={label} data-testid={testId}>
      <div><dt>{T.netAmount}</dt><dd className={styles.numericValue} data-testid={`${testId}-net`}>{amounts.netAmount}</dd></div>
      <div><dt>{T.vatAmount}</dt><dd className={styles.numericValue} data-testid={`${testId}-vat`}>{amounts.vatAmount}</dd></div>
      <div><dt>{T.withheldVatAmount}</dt><dd className={styles.numericValue} data-testid={`${testId}-withheld`}>{amounts.withheldVatAmount}</dd></div>
      <div><dt>{T.grossAmount}</dt><dd className={styles.numericValue} data-testid={`${testId}-gross`}>{amounts.grossAmount}</dd></div>
      <div><dt>{T.payableAmount}</dt><dd className={styles.numericValue} data-testid={`${testId}-payable`}>{amounts.payableAmount}</dd></div>
    </dl>
  )
}

export function InvoiceLinesTable({ lines }: { readonly lines: readonly InvoiceLine[] }) {
  return (
    <>
      <h4>{T.linesHeading}</h4>
      {lines.length === 0 ? (
        <p className={styles.muted} data-testid="sales-invoice-lines-empty">{T.linesEmpty}</p>
      ) : (
        <div className={styles.tableWrap}>
          <table className={styles.table} data-testid="sales-invoice-lines">
            <caption className={styles.caption}>{T.linesCaption}</caption>
            <thead><tr>
              <th scope="col">{T.lineNo}</th><th scope="col">{T.dispatchNote}</th><th scope="col">{T.quantity}</th>
              <th scope="col">{T.netUnitPrice}</th><th scope="col">{T.vatPercent}</th><th scope="col">{T.netAmount}</th>
              <th scope="col">{T.vatAmount}</th><th scope="col">{T.withheldVatAmount}</th><th scope="col">{T.grossAmount}</th>
            </tr></thead>
            <tbody>{lines.map((line) => (
              <tr key={line.lineId} data-testid={`sales-invoice-line-${line.lineNo}`}>
                <th scope="row">{line.lineNo}</th>
                <td>{line.dispatchNoteNumber ?? T.serviceLine}</td>
                <td className={styles.numericValue}>{line.quantity}</td>
                <td className={styles.numericValue}>{line.netUnitPrice}</td>
                <td className={styles.numericValue}>{line.vatPercent}</td>
                <td className={styles.numericValue}>{line.amounts.netAmount}</td>
                <td className={styles.numericValue}>{line.amounts.vatAmount}</td>
                <td className={styles.numericValue}>{line.amounts.withheldVatAmount}</td>
                <td className={styles.numericValue}>{line.amounts.grossAmount}</td>
              </tr>
            ))}</tbody>
          </table>
        </div>
      )}
    </>
  )
}

export function InvoiceVatGroupsTable({ groups }: { readonly groups: readonly InvoiceVatGroup[] }) {
  return (
    <>
      <h4>{T.vatGroupsHeading}</h4>
      {groups.length === 0 ? (
        <p className={styles.muted} data-testid="sales-invoice-vat-groups-empty">{T.vatGroupsEmpty}</p>
      ) : (
        <div className={styles.tableWrap}>
          <table className={styles.table} data-testid="sales-invoice-vat-groups">
            <caption className={styles.caption}>{T.vatGroupsCaption}</caption>
            <thead><tr>
              <th scope="col">{T.vatPercent}</th><th scope="col">{T.vatGroupLineCount}</th><th scope="col">{T.netAmount}</th>
              <th scope="col">{T.vatAmount}</th><th scope="col">{T.withheldVatAmount}</th><th scope="col">{T.grossAmount}</th>
            </tr></thead>
            <tbody>{groups.map((group, index) => (
              // The server sends one group per VAT rate; its position is the stable key of the answer as given.
              <tr key={`${index}:${group.vatPercent}`} data-testid={`sales-invoice-vat-group-${index + 1}`}>
                <th scope="row">{group.vatPercent}</th>
                <td className={styles.numericValue}>{group.lineCount}</td>
                <td className={styles.numericValue}>{group.amounts.netAmount}</td>
                <td className={styles.numericValue}>{group.amounts.vatAmount}</td>
                <td className={styles.numericValue}>{group.amounts.withheldVatAmount}</td>
                <td className={styles.numericValue}>{group.amounts.grossAmount}</td>
              </tr>
            ))}</tbody>
          </table>
        </div>
      )}
    </>
  )
}

export function InvoiceTotals({
  totals,
  functionalTotals,
  exchangeRate,
}: {
  readonly totals: InvoiceAmounts
  readonly functionalTotals: InvoiceAmounts | null
  readonly exchangeRate: InvoiceRate | null
}) {
  return (
    <>
      <h4>{T.totalsHeading}</h4>
      <AmountFacts amounts={totals} label={T.totals} testId="sales-invoice-totals" />
      {functionalTotals === null ? null : (
        <AmountFacts amounts={functionalTotals} label={T.functionalTotals} testId="sales-invoice-functional-totals" />
      )}
      <h4>{T.rateHeading}</h4>
      {exchangeRate === null ? (
        // The server writes no rate (and no functional totals) for a TL invoice; any other shape is said neutrally.
        <p className={styles.muted} data-testid="sales-invoice-rate-missing">
          {functionalTotals === null ? T.rateNotApplicable : T.rateMissing}
        </p>
      ) : (
        <dl className={styles.facts} aria-label={T.rateHeading} data-testid="sales-invoice-rate">
          <div><dt>{T.rate}</dt><dd className={styles.numericValue} data-testid="sales-invoice-rate-value">{exchangeRate.rate}</dd></div>
          <div><dt>{T.rateDay}</dt><dd>{formatBusinessDate(exchangeRate.rateDay)}</dd></div>
          <div><dt>{T.bulletinDate}</dt><dd>{formatBusinessDate(exchangeRate.bulletinDate)}</dd></div>
        </dl>
      )}
    </>
  )
}
