/**
 * KT-16 — goods that physically came back (approved return entry) while the customer's account has not been credited. Read only,
 * loaded on demand; whether a return is credited is Sales's answer, and "unknown" is shown as unknown, never as done.
 */

import { useState } from 'react'
import { CustomerReturnSendBacks } from './CustomerReturnSendBacks'
import { fetchUncreditedReturns, type UncreditedReturns } from './uncreditedReturnsApi'
import { formatInstant } from './format'
import { UNCREDITED_RETURNS_TEXT as T } from './logisticsText'
import styles from './LogisticsPages.module.css'

type State = { readonly phase: 'idle' | 'loading' | 'failed' | 'forbidden' } | { readonly phase: 'ready'; readonly data: UncreditedReturns }

export function UncreditedReturnsPanel({ companyId }: { readonly companyId: string }) {
  const [state, setState] = useState<State>({ phase: 'idle' })

  async function load() {
    setState({ phase: 'loading' })
    const outcome = await fetchUncreditedReturns(companyId)
    setState(outcome.type === 'ok' ? { phase: 'ready', data: outcome.data } : { phase: outcome.type })
  }

  return (
    <section className={styles.section} aria-labelledby="logistics-uncredited-heading">
      <h2 id="logistics-uncredited-heading">{T.heading}</h2>
      <p className={styles.muted}>{T.note}</p>
      <div className={styles.actions}>
        <button type="button" className={styles.secondaryButton} disabled={state.phase === 'loading'}
          onClick={() => void load()} data-testid="logistics-uncredited-load">
          {T.load}
        </button>
      </div>
      {state.phase === 'loading' ? <p role="status">{T.loading}</p> : null}
      {state.phase === 'failed' ? <p role="alert">{T.failed}</p> : null}
      {state.phase === 'forbidden' ? <p role="alert">{T.forbidden}</p> : null}
      {state.phase !== 'ready' ? null : state.data.items.length === 0 ? (
        <p role="status">{T.empty}</p>
      ) : (
        <div className={styles.tableWrap}>
          <table className={styles.table}>
            <caption className={styles.caption}>{T.heading}</caption>
            <thead>
              <tr>
                <th scope="col">{T.entry}</th>
                <th scope="col">{T.customer}</th>
                <th scope="col">{T.product}</th>
                <th scope="col" className={styles.numeric}>{T.quantity}</th>
                <th scope="col">{T.enteredAt}</th>
                <th scope="col">{T.status}</th>
              </tr>
            </thead>
            <tbody>
              {state.data.items.map((item) => (
                <tr key={item.customerReturnId} data-testid={`logistics-uncredited-${item.customerReturnId}`}>
                  <th scope="row" className={styles.identifier}>{item.customerReturnId}</th>
                  <td className={styles.identifier}>{item.customerPartyId}</td>
                  <td className={styles.identifier}>{item.productId}</td>
                  <td className={styles.numeric}>{item.quantity} {item.unit === 'Kilogram' ? T.kilogram : T.piece}</td>
                  <td>{formatInstant(item.enteredAtUtc)}</td>
                  <td>{T.statuses[item.salesReturnStatus]}</td>
                </tr>
              ))}
            </tbody>
          </table>
          {state.data.hasMore ? <p className={styles.muted}>{T.hasMore}</p> : null}
        </div>
      )}
      {state.phase !== 'ready' || state.data.held.length === 0 ? null : (
        <div className={styles.tableWrap}>
          <table className={styles.table}>
            <caption className={styles.caption}>{T.heldHeading}</caption>
            <thead>
              <tr>
                <th scope="col">{T.entry}</th>
                <th scope="col">{T.customer}</th>
                <th scope="col">{T.product}</th>
                <th scope="col" className={styles.numeric}>{T.quantity}</th>
                <th scope="col">{T.heldStatus}</th>
                <th scope="col">{T.location}</th>
                <th scope="col">{T.reason}</th>
                <th scope="col">{T.responsible}</th>
                <th scope="col" className={styles.numeric}>{T.waitingDays}</th>
                <th scope="col">{T.sendBack}</th>
              </tr>
            </thead>
            <tbody>
              {state.data.held.map((item) => (
                <tr key={item.customerReturnId} data-testid={`logistics-held-${item.customerReturnId}`}>
                  <th scope="row" className={styles.identifier}>{item.customerReturnId}</th>
                  <td className={styles.identifier}>{item.customerPartyId}</td>
                  <td className={styles.identifier}>{item.productId}</td>
                  <td className={styles.numeric}>{item.quantity} {item.unit === 'Kilogram' ? T.kilogram : T.piece}</td>
                  <td>{T.heldStatuses[item.status]}</td>
                  <td>{item.heldLocation ?? T.notEntered}</td>
                  <td>{item.rejectionReason ?? T.notEntered}</td>
                  <td>{item.heldResponsible ?? T.notEntered}</td>
                  <td className={styles.numeric}>{item.waitingDays}</td>
                  <td>{item.status === 'Rejected' ? <CustomerReturnSendBacks companyId={companyId} customerReturnId={item.customerReturnId} /> : null}</td>
                </tr>
              ))}
            </tbody>
          </table>
          {state.data.heldHasMore ? <p className={styles.muted}>{T.hasMore}</p> : null}
        </div>
      )}
    </section>
  )
}
