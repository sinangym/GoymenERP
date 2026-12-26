/**
 * FNS-D241 (S02 condition 6): the party account's recorded cash receipts still waiting for the second person's approval,
 * shown apart on the party card (Cari 360 finance tab) and on Muhasebe > Cari Hesaplar. They are already in the balance
 * (FNS-D207) but create no credit limit or shipment right until approved; the server decides both, this only shows them.
 * Nothing is shown when there is none.
 */
import type { ReactNode } from 'react'
import { amountText } from './sourceView'
import { currencyShown } from './currencyCodes'
import type { PartyAccountPendingReceipt } from './partyAccountsContract'
import {
  PENDING_RECEIPTS_COLUMN_AMOUNT,
  PENDING_RECEIPTS_COLUMN_DATE,
  PENDING_RECEIPTS_COLUMN_NUMBER,
  PENDING_RECEIPTS_NO_NUMBER,
  PENDING_RECEIPTS_NOTICE,
  PENDING_RECEIPTS_STATUS,
  PENDING_RECEIPTS_TITLE,
  PENDING_RECEIPTS_TRUNCATED,
} from './partyAccountsText'

type Codes = Parameters<typeof currencyShown>[1]

function dayText(value: string): string {
  const [year, month, day] = value.split('-')
  return `${day}.${month}.${year}`
}

export function PartyAccountPendingReceipts({ receipts, truncated = false, codes, tableClassName, noteClassName, wrap }: {
  readonly receipts: readonly PartyAccountPendingReceipt[]
  readonly truncated?: boolean
  readonly codes: Codes
  readonly tableClassName?: string
  readonly noteClassName?: string
  readonly wrap?: (table: ReactNode) => ReactNode
}) {
  if (receipts.length === 0) return null
  const table = (
    <table className={tableClassName} data-party-account-pending-receipts>
      <caption>{PENDING_RECEIPTS_TITLE}</caption>
      <thead>
        <tr>
          <th scope="col">{PENDING_RECEIPTS_COLUMN_DATE}</th>
          <th scope="col">{PENDING_RECEIPTS_COLUMN_NUMBER}</th>
          <th scope="col">{PENDING_RECEIPTS_COLUMN_AMOUNT}</th>
          <th scope="col">{PENDING_RECEIPTS_STATUS}</th>
        </tr>
      </thead>
      <tbody>
        {receipts.map((receipt) => (
          <tr key={receipt.sourceId} data-pending-receipt={receipt.sourceId}>
            <td>{dayText(receipt.occurredOn)}</td>
            <td>{receipt.documentNumber ?? PENDING_RECEIPTS_NO_NUMBER}</td>
            <td data-amount-kind="visible">
              {`${amountText({ kind: 'visible', amount: receipt.amount.amount })} ${currencyShown(receipt.amount.currencyId, codes)}`}
            </td>
            <td>{PENDING_RECEIPTS_STATUS}</td>
          </tr>
        ))}
      </tbody>
    </table>
  )
  return (
    <>
      <p className={noteClassName} role="note">{PENDING_RECEIPTS_NOTICE}</p>
      {wrap ? wrap(table) : table}
      {truncated ? <p className={noteClassName} role="status">{PENDING_RECEIPTS_TRUNCATED}</p> : null}
    </>
  )
}
