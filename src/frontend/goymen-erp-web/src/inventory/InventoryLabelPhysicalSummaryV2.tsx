import type { ReactNode } from 'react'
import { Link } from 'react-router'
import { productDetailPath } from '../product/capabilities'
import type { InventoryLabelPhysicalV2 } from './labelPhysicalContractV2'
import { LABEL_PHYSICAL_TEXT_V2 as T } from './labelPhysicalTextV2'
import { inventoryLabelDetailPath } from './labelDetailRoute'
import { stockPositionsPath } from './stockRowActions'
import styles from './inventory.module.css'

export function InventoryLabelPhysicalSummaryV2({ detail, canReadProduct, stockSearch, actions }: {
  readonly actions?: ReactNode
  readonly detail: InventoryLabelPhysicalV2
  readonly canReadProduct: boolean
  readonly stockSearch: string | null
}) {
  return <div className={styles.page}>
    {stockSearch !== null ? <nav aria-label="Stok pozisyonu"><Link to={stockPositionsPath(stockSearch)}>{T.back}</Link></nav> : null}
    <header className={styles.header}><h1>{detail.labelCode}</h1></header>
    <dl className={styles.facts}>
      <div><dt>{T.physical}</dt><dd>{detail.physicalQuantity}</dd></div>
      <div><dt>{T.free}</dt><dd>{detail.freePhysicalQuantity}</dd></div>
      <div><dt>{T.blocked}</dt><dd>{detail.blockedPhysicalQuantity}</dd></div>
      <div><dt>{T.version}</dt><dd>{detail.labelVersion}</dd></div>
      <div><dt>{T.product}</dt><dd className={styles.mono}>{detail.productId}{canReadProduct ? <><br /><Link to={productDetailPath(detail.productId)}>{T.productCard}</Link></> : null}</dd></div>
      <div><dt>{T.lot}</dt><dd className={styles.mono}>{detail.lotId}</dd></div>
    </dl>
    <p role="status">{T.actions}</p>{actions}
    {detail.costStatus === 'Known' ? <section aria-label={T.costHeading}><h2>{T.costHeading}</h2><p>{T.costScope}</p>
      {detail.baseUnitCosts?.map(cost => <dl className={styles.facts} key={cost.locationId}>
        <div><dt>{T.location}</dt><dd className={styles.mono}>{cost.locationId}</dd></div>
        <div><dt>{T.costAverage}</dt><dd>{cost.averageCostPerBaseUnit}</dd></div>
        <div><dt>{T.costPool}</dt><dd>{cost.poolQuantity}</dd></div>
        <div><dt>{T.costPoolVersion}</dt><dd>{cost.poolVersion}</dd></div>
        <div><dt>{T.currency}</dt><dd className={styles.mono}>{cost.currencyId}</dd></div>
      </dl>)}</section> : <p>{detail.costStatus === 'Hidden' ? T.costHidden : detail.costStatus === 'Unavailable' ? T.costUnavailable : T.cost}</p>}
    {detail.baseUnitInvoiceShares === undefined ? null : <section aria-label={T.shareHeading}><h2>{T.shareHeading}</h2><p>{T.shareScope}</p>
      {detail.baseUnitInvoiceShares.map(share => <article key={`${share.sourceEventId}:${share.invoiceLineId}:${share.receiptId}`}>
        <h3>{T.shareLine} {share.invoiceLineNo}</h3><dl className={styles.facts}>
          <div><dt>{T.shareMatched}</dt><dd>{share.matchedQuantity}</dd></div>
          <div><dt>{T.shareAccepted}</dt><dd>{share.acceptedQuantity}</dd></div>
          {share.exactInvoiceValue === null ? null : <div><dt>{T.shareValue}</dt><dd>{share.exactInvoiceValue}</dd></div>}
        </dl><details><summary>{T.shareExact}</summary><dl className={styles.facts}>
          <div><dt>{T.shareRatio}</dt><dd>{share.invoiceValue.numerator} / {share.invoiceValue.denominator}</dd></div>
          <div><dt>{T.shareInvoice}</dt><dd className={styles.mono}>{share.invoiceId}</dd></div>
          <div><dt>{T.shareEvent}</dt><dd className={styles.mono}>{share.sourceEventId}</dd></div>
          <div><dt>{T.currency}</dt><dd className={styles.mono}>{share.currencyId}</dd></div>
        </dl></details>
      </article>)}
    </section>}
    <section aria-labelledby="base-label-position-heading"><h2 id="base-label-position-heading">{T.positions}</h2>
      {detail.balances.length === 0 ? <p>{T.noPosition}</p> : <div className={styles.tableWrap}><table aria-labelledby="base-label-position-heading">
        <thead><tr><th scope="col">{T.owner}</th><th scope="col">{T.custodian}</th><th scope="col">{T.location}</th><th scope="col">{T.status}</th><th scope="col">{T.quantity}</th></tr></thead>
        <tbody>{detail.balances.map((row) => <tr key={[row.ownerKind, row.ownerId, row.custodianKind, row.custodianId, row.locationId, row.block].join(':')}>
          <td>{row.ownerKind === 'Company' ? T.ownCompany : T.counterparty}<br /><span className={styles.mono}>{row.ownerId}</span></td>
          <td>{row.custodianKind === 'Company' ? T.ownCompany : T.counterparty}<br /><span className={styles.mono}>{row.custodianId}</span></td>
          <td className={styles.mono}>{row.locationId}</td><td>{row.block === 'Free' ? T.freeState : T.blockedState}</td><td>{row.quantity}</td>
        </tr>)}</tbody></table></div>}
    </section>
    {detail.baseUnitGenealogy === undefined ? null : <section aria-label={T.genealogyHeading}>
      <h2>{T.genealogyHeading}</h2>
      {detail.baseUnitGenealogy.edges.length === 0 ? <p>{T.genealogyEmpty}</p>
        : <div className={styles.tableWrap}><table aria-label={T.genealogyHeading}>
          <thead><tr><th scope="col">{T.genealogyKind}</th><th scope="col">{T.genealogySource}</th><th scope="col">{T.genealogyOutput}</th></tr></thead>
          <tbody>{detail.baseUnitGenealogy.edges.map(edge => <tr key={`${edge.transformationId}:${edge.sourceLabelId}:${edge.outputLabelId}`}>
            <td>{edge.kind === 'Split' ? T.genealogySplit : T.genealogyMerge}</td>
            <td><Link to={inventoryLabelDetailPath(edge.sourceLabelId)}>{edge.sourceCode}</Link><br />
              {edge.baseQuantity?.sourceQuantity} · {T.version} {edge.sourceLabelVersion}</td>
            <td><Link to={inventoryLabelDetailPath(edge.outputLabelId)}>{edge.outputCode}</Link><br />
              {edge.baseQuantity?.outputQuantity} · {T.version} {edge.outputLabelVersion}</td>
          </tr>)}</tbody>
        </table></div>}
      {detail.baseUnitGenealogy.windowFull ? <p>{T.genealogyWindowFull}</p> : null}
    </section>}
    <details><summary>{T.evidence}</summary><dl className={styles.facts}>
      <div><dt>{T.unit}</dt><dd className={styles.mono}>{detail.unitId}</dd></div>
      <div><dt>{T.profile}</dt><dd className={styles.mono}>{detail.unitProfileId}</dd></div>
      <div><dt>{T.profileVersion}</dt><dd>{detail.unitProfileVersion}</dd></div>
    </dl></details>
  </div>
}
