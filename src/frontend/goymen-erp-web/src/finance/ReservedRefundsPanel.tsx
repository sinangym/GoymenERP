import { useEffect, useState } from 'react'
import { fetchPartyUnrecordedPayments, type PartyPaymentsRead } from '../cari/partyIbanApi'
import { addAmountTexts } from './decimalText'
import { MANUAL_BANK_PAYMENT_RESERVED_TEXT as TEXT, MANUAL_BANK_PAYMENT_STATUS_LABEL } from './manualBankPaymentText'
import type { ManualBankPaymentView } from './manualBankPaymentContract'

/**
 * S10 inceleme (2), FNS-D270: a customer refund request reserves its money from its draft save until it is recorded,
 * cancelled or rejected (no automatic expiry). Beside a customer refund the screen lists the party's refund requests not yet
 * recorded (Finance's existing unrecorded-for-party read) with who asked for it and when, and their total in the refund's
 * currency, so an abandoned draft is visible and its preparer can cancel it. Read only; the server's figure decides.
 */
export function ReservedRefundsPanel({ companyId, payment }: {
  readonly companyId: string
  readonly payment: ManualBankPaymentView
}) {
  const partyId = payment.preparation.partyId
  const [read, setRead] = useState<{ readonly partyId: string; readonly result: PartyPaymentsRead } | null>(null)

  useEffect(() => {
    const controller = new AbortController()
    void fetchPartyUnrecordedPayments(partyId, companyId, controller.signal).then((result) => {
      if (!controller.signal.aborted) setRead({ partyId, result })
    })
    return () => controller.abort()
  }, [companyId, partyId])

  if (read === null || read.partyId !== partyId) return <p role="status">{TEXT.loading}</p>
  const result = read.result
  if (result.type === 'aborted') return null
  if (result.type !== 'ok') return <p role="alert">{TEXT.unavailable}</p>
  const currencyId = payment.preparation.money.currencyId
  const reserved = result.data.items.filter((item) => item.preparation.purpose !== 'SupplierPayment'
    && item.preparation.companyAccountId === payment.preparation.companyAccountId
    && item.preparation.money.currencyId === currencyId)
  if (reserved.length === 0) return <p>{TEXT.empty}</p>
  const total = addAmountTexts(reserved.map((item) => item.preparation.money.amount))
  return (
    <section aria-label={TEXT.title}>
      <h3>{TEXT.title}</h3>
      <p>{TEXT.explanation}</p>
      <table aria-label={TEXT.title}>
        <thead>
          <tr>
            <th scope="col">{TEXT.column.amount}</th>
            <th scope="col">{TEXT.column.status}</th>
            <th scope="col">{TEXT.column.preparedBy}</th>
            <th scope="col">{TEXT.column.preparedAt}</th>
          </tr>
        </thead>
        <tbody>
          {reserved.map((item) => (
            <tr key={item.id} aria-current={item.id === payment.id ? 'true' : undefined}>
              <td>{item.preparation.money.amount}</td>
              <td>{MANUAL_BANK_PAYMENT_STATUS_LABEL[item.status]}</td>
              <td>{item.preparedBy}</td>
              <td>{item.preparedAtUtc}</td>
            </tr>
          ))}
        </tbody>
      </table>
      <p>{TEXT.total}: {total ?? TEXT.unavailable}{result.data.nextCursor === null ? '' : ` ${TEXT.more}`}</p>
    </section>
  )
}
