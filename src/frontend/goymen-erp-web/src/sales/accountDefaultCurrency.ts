import { useCallback, useContext, useEffect, useRef, useState } from 'react'
import type { AccountDefaultCurrencySource } from './contract'
import { SalesAccountDefaultCurrencySourceContext } from './referenceSource'

/**
 * #1189 7657376509 item 7 (order and quote currency): when a customer account is chosen, the currency starts as the
 * server's suggestion for that account — the customer's credit-limit currency, else the company's functional currency.
 * The person may change it: once they pick a currency by hand (or the form already held one when it opened, e.g. a
 * recalled attempt), no suggestion ever overwrites it. A suggestion is applied only when the currency list offers it; a
 * failed or unusable read leaves no suggestion behind: when the account changes while the select still shows the previous
 * account's applied suggestion, the select is emptied first, so another customer never keeps a currency nobody chose for
 * it (#1327 review P2-1). Never a blocking error.
 */
export interface AccountCurrencyDefault {
  /** Where the shown currency came from, while it is still the applied suggestion; null otherwise. */
  readonly source: AccountDefaultCurrencySource | null
  /** Call when the person changes the currency select by hand. */
  readonly markManual: () => void
  /** True while the shown currency is the applied suggestion (not a choice of the person). */
  readonly suggested: boolean
}

type Applied = { readonly key: string; readonly currencyId: string; readonly source: AccountDefaultCurrencySource }

export function useAccountCurrencyDefault(input: {
  readonly companyId: string
  readonly partyId: string
  readonly companyAccountId: string
  readonly currencyId: string
  readonly offered: readonly { readonly currencyId: string }[]
  readonly apply: (currencyId: string) => void
}): AccountCurrencyDefault {
  const { companyId, partyId, companyAccountId, currencyId, offered, apply } = input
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
    if (manual) return
    if (applied !== null && applied.key !== key) {
      // The account changed: a currency that is still the previous account's suggestion is taken back.
      if (applied.currencyId === currencyId) applyRef.current('')
      setApplied(null)
      return
    }
    if (read.status !== 'ready' || applied?.key === key) return
    const suggested = read.data.currencyId
    if (!offered.some((option) => option.currencyId === suggested)) return
    applyRef.current(suggested)
    setApplied({ key, currencyId: suggested, source: read.data.source })
  }, [manual, read, applied, key, offered, currencyId])

  const markManual = useCallback(() => setManual(true), [])
  const source =
    !manual && applied !== null && applied.key === key && applied.currencyId === currencyId ? applied.source : null
  return { source, markManual, suggested: source !== null }
}
