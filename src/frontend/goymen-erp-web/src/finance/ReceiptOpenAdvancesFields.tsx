/**
 * FNS-D263: the supplier account's open advances beside a receipt's purpose. Nothing is chosen for the person: without a
 * purpose the possible overlap waits for review; "Müşteri tahsilatı" shows the open advances and asks for a separate
 * confirmation of exactly that total; "Tedarikçi avans iadesi" offers the advances to pay back; "Mal iadesi karşılığı"
 * (FNS-D312) offers the supplier returns still to be paid.
 */
import type { ReactNode } from 'react'
import { StateBlock } from '../shell/StateBlock'
import { decodeReceiptOpenAdvances, type AmountView } from './contract'
import { formatDecimalTextTr } from './decimalText'
import { useFinanceRead } from './financePort'
import { RECEIPT_ADVANCE, financeRef } from './financeText'
import type { ManualReceiptFields } from './manualReceiptForm'
import styles from './Finance.module.css'

export function ReceiptOpenAdvancesFields({ partyId, companyAccountId, currencyId, currencyCode, fields, frozen, onConfirm, renderChoice }: {
  readonly partyId: string
  readonly companyAccountId: string
  readonly currencyId: string
  readonly currencyCode: string
  readonly fields: ManualReceiptFields
  readonly frozen: boolean
  readonly onConfirm: (total: string) => void
  readonly renderChoice: (field: 'refundsAdvanceId' | 'refundsReturnId', options: readonly { readonly id: string; readonly label: string }[]) => ReactNode
}) {
  const advances = useFinanceRead('receipt-open-advances', [partyId, companyAccountId, currencyId],
    (port, scope, signal) => port.receiptOpenAdvances(scope, { partyId, companyAccountId, currencyId }, signal),
    decodeReceiptOpenAdvances(companyAccountId, currencyId))
  if (advances.state.kind !== 'ready') {
    return <StateBlock state={advances.state} subject={RECEIPT_ADVANCE.subject} onRetry={advances.refetch} />
  }

  const { total, items, returns } = advances.state.data
  const shown = (amount: AmountView) =>
    amount.disclosure === 'Visible' ? `${formatDecimalTextTr(amount.money.amount) ?? amount.money.amount} ${currencyCode}` : null
  if (fields.purpose === 'SupplierReturnRefund') {
    return returns.length === 0
      ? <p className={styles.notice} role="status">{RECEIPT_ADVANCE.noReturn}</p>
      : <>{renderChoice('refundsReturnId', returns.map((item) => {
        const left = shown(item.left)
        return { id: item.returnId, label: [item.businessDate, financeRef(item.documentId),
          left === null ? null : RECEIPT_ADVANCE.left(left)].filter(Boolean).join(' · ') }
      }))}</>
  }
  if (fields.purpose === 'SupplierAdvanceRefund') {
    return items.length === 0
      ? <p className={styles.notice} role="status">{RECEIPT_ADVANCE.none}</p>
      : <>{renderChoice('refundsAdvanceId', items.map((item) => {
        const left = shown(item.left)
        return { id: item.paymentId, label: [item.occurredOn, item.bankReference ?? item.description,
          left === null ? null : RECEIPT_ADVANCE.left(left), item.orderLinked ? RECEIPT_ADVANCE.orderLinked : null].filter(Boolean).join(' · ') }
      }))}</>
  }
  if (items.length === 0) return null
  const open = shown(total)
  if (total.disclosure !== 'Visible' || open === null) return <p className={styles.notice} role="note">{RECEIPT_ADVANCE.hidden}</p>
  if (fields.purpose === '') return <p className={styles.notice} role="note">{RECEIPT_ADVANCE.unmarked(open)}</p>
  const amount = total.money.amount
  return (
    <div className={styles.field}>
      <label>
        <input type="checkbox" disabled={frozen} checked={fields.confirmedOpenAdvance === amount}
          onChange={(event) => onConfirm(event.target.checked ? amount : '')} />{' '}
        {RECEIPT_ADVANCE.confirm(open)}
      </label>
    </div>
  )
}
