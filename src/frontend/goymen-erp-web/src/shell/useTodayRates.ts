/**
 * H-11 (hubvogal): today's approved selling rate for USD and EUR, from the one backend calculator
 * (`GET /settings/exchange-rates/resolution`, SAT-D188): the half-day rule and the bulletin date are the server's, and
 * nothing falls back to an older or default rate. No live market call. Read only for an actor who already holds
 * `settings.exchange-rates.read`; no new permission.
 */
import { useQuery } from '@tanstack/react-query'
import { useShellState } from './shellContext'
import { contextKey, contextKeyString, hasCapability } from './shellState'
import { useAuthBoundary } from './useAuthBoundary'
import type { ViewOutcome } from './uiState'
import { CAPABILITY } from './capabilities'
import { fetchExchangeRateResolution } from '../settings/exchangeRateApi'
import { todayInIstanbul, type ExchangeRateResolution } from '../settings/exchangeRateContract'

/** The currencies the top bar shows (H-11: USD/TRY and EUR/TRY). */
export const TODAY_RATE_CURRENCIES = ['USD', 'EUR'] as const

export interface TodayRates {
  readonly rateDay: string
  readonly outcomes: readonly ViewOutcome<ExchangeRateResolution>[]
}

export function useTodayRates() {
  const shell = useShellState()
  const boundary = useAuthBoundary()
  const context = contextKey(shell)
  const namespace = context === null ? null : contextKeyString(context)
  const companyId = shell.activeContext?.scopeMode === 'single' ? shell.activeContext.companyId : null
  // A rate is a single company's read: in a group scope there is no company to ask, so nothing is drawn (#1363 review).
  const allowed = companyId !== null && hasCapability(shell, CAPABILITY.settingsExchangeRates)
  const rateDay = todayInIstanbul()
  const query = useQuery({
    queryKey: [namespace, shell.routeEntryGeneration, 'today-rates', rateDay],
    enabled: allowed && namespace !== null,
    queryFn: async ({ signal }): Promise<TodayRates> => {
      const outcomes: ViewOutcome<ExchangeRateResolution>[] = []
      for (const code of TODAY_RATE_CURRENCIES) {
        const snapshot = boundary.capture()
        const outcome = await fetchExchangeRateResolution(companyId as string, rateDay, code, signal)
        if (outcome.type === 'http') boundary.report(outcome.status, snapshot)
        outcomes.push(outcome)
      }
      return { rateDay, outcomes }
    },
  })
  return { allowed, query }
}
