/**
 * A currency CODE only from a real read (Business 5745076917: no technical id as final presentation).
 *
 * The one read that labels a currency by its code is Settings' currency candidates
 * (`GET …/bank-accounts/currency-candidates`), and that read is the bank-account PROPOSE permission's
 * (the F-04 rule, BankAccountsPage). So a caller who may propose gets the code; anyone else gets the
 * existing honest reference (`currencyFallback`: "Para birimi ref. …xxxxxxxx"), never a guessed or default
 * code. No new read, no new permission, no policy.
 */

import type { ReactNode } from 'react'
import { useShellState } from '../shell/shellContext'
import { hasCapability } from '../shell/shellState'
import { decodeCurrencyCandidates } from './bankAccountContract'
import { currencyFallback } from './bankAccountText'
import { FINANCE_CAPABILITY } from './capabilities'
import { useFinanceRead } from './financePort'

export type CurrencyCodes = ReadonlyMap<string, string> | null

/**
 * The Turkish lira's published, versioned currency identity (`SettingsCurrencyIdentitiesV1.TurkishLira`, the identity the
 * server's TRY rate source names). Used only to tell which side of a TRY / foreign pair is the foreign one; the server
 * checks the pair again on every command.
 */
export const TURKISH_LIRA_CURRENCY_ID = '9e60dcf0-f4bd-5bca-b464-f9a2db98e31a'

/**
 * P2-f1d (FNS-D159): the currency a cross-currency amount is entered in — the foreign side of a TRY / foreign pair. Two
 * foreign currencies (which the server refuses) keep both sides so the refusal stays the server's.
 */
export function crossAmountCurrencies(sourceCurrencyId: string, itemCurrencyId: string): readonly string[] {
  const source = sourceCurrencyId.toLowerCase()
  const item = itemCurrencyId.toLowerCase()
  if (source === TURKISH_LIRA_CURRENCY_ID) return [itemCurrencyId]
  if (item === TURKISH_LIRA_CURRENCY_ID) return [sourceCurrencyId]
  return [sourceCurrencyId, itemCurrencyId]
}

/** The code when a real read gave it, otherwise the labelled reference. */
export function currencyShown(currencyId: string, codes: CurrencyCodes): string {
  return codes?.get(currencyId) ?? currencyFallback(currencyId)
}

/** Renders `children` with the candidate codes for a caller who may read them, and with `null` for anyone else. */
export function WithCurrencyCodes({ children }: { readonly children: (codes: CurrencyCodes) => ReactNode }) {
  const shell = useShellState()
  return hasCapability(shell, FINANCE_CAPABILITY.bankAccountsPropose) ? (
    <CandidateCodes>{children}</CandidateCodes>
  ) : (
    <>{children(null)}</>
  )
}

/** Only mounted for a caller who may propose: the candidate read is that permission's. */
function CandidateCodes({ children }: { readonly children: (codes: CurrencyCodes) => ReactNode }) {
  const candidates = useFinanceRead(
    'bank-account-currency-candidates',
    [],
    (port, scope, signal) => port.bankAccountCurrencyCandidates(scope, signal),
    decodeCurrencyCandidates,
  )
  const codes =
    candidates.state.kind === 'ready'
      ? new Map(candidates.state.data.items.map((item) => [item.currencyId, item.code]))
      : null
  return <>{children(codes)}</>
}
