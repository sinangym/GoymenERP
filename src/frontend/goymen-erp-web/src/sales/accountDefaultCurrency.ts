import { useCallback, useContext, useEffect, useRef, useState } from 'react'
import type { AccountDefaultCurrencySource } from './contract'
import { SalesAccountDefaultCurrencySourceContext } from './referenceSource'

/**
 * #1189 7657376509 item 7 (order and quote currency): when a customer account is chosen, the currency starts as the
 * server's suggestion for that account — the customer's credit-limit currency, else the company's functional currency.
 * The person may change it: once they pick a currency by hand (or the form already held one when it opened, e.g. a
 * recalled attempt), no suggestion ever overwrites it. A suggestion is applied only when the currency list offers it; a
 * failed or unusable read leaves the select as it is (the person chooses), never a blocking error.
 */
export interface AccountCurrencyDefault {
  /** Where the shown currency came from, while it is still the applied suggestion; null otherwise. */
  readonly source: AccountDefaultCurrencySource | null
  /** Call when the person changes the currency select by hand. */
  readonly markManual: () => void
}

type Applied = { readonly key: string; readonly currencyId: string; readonly source: AccountDefaultCurrencySource }

export function useAccountCurrencyDefault(input: {
  readonly companyId: string
  readonly partyId: string
  readonly companyAccountId: string
  readonly currencyId: string
  readonly offered: readonly { readonly currencyId: string }[]
  readonly apply: (currencyId: string) => void
  readonly disabled?: boolean
}): AccountCurrencyDefault {
  const { companyId, partyId, companyAccountId, currencyId, offered, apply, disabled = false } = input
  const useDefault = useContext(SalesAccountDefaultCurrencySourceContext)
  const read = useDefault(companyId, partyId, companyAccountId)
  const [manual, setManual] = useState(() => currencyId !== '')
  const [applied, setApplied] = useState<Applied | null>(null)
  const applyRef = useRef(apply)
  useEffect(() => {
    applyRef.current = apply
  })
  const key = `${companyId}|${partyId}|${companyAccountId}`

  useEffect(() => {
    if (disabled || manual || read.status !== 'ready' || applied?.key === key) return
    const suggested = read.data.currencyId
    if (!offered.some((option) => option.currencyId === suggested)) return
    applyRef.current(suggested)
    setApplied({ key, currencyId: suggested, source: read.data.source })
  }, [disabled, manual, read, applied, key, offered])

  const markManual = useCallback(() => setManual(true), [])
  const source =
    !manual && applied !== null && applied.key === key && applied.currencyId === currencyId ? applied.source : null
  return { source, markManual }
}
