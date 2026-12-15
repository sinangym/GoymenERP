import { useCallback } from 'react'
import { useQuery } from '@tanstack/react-query'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { classifyOutcome, type RemoteViewState, type ViewOutcome } from '../shell/uiState'
import { fetchCashAccounts } from './expensePaymentHttp'
import { useFinanceBinding } from './financePort'

/** One cash account the server would also take for a receipt or payment. */
export interface CashTreasuryOption {
  readonly id: string
  readonly displayName: string
  readonly currencyId: string
}

/**
 * E-35 (FNS-D206): the existing cash-account list, reduced to approved, active accounts whose passivation is not waiting
 * (FNS-D50). Read only when the person chose Kasa. The server re-checks every one in the draft context.
 */
export function useCashTreasuryAccounts(enabled: boolean): {
  readonly state: RemoteViewState<readonly CashTreasuryOption[]>
  readonly refetch: () => void
} {
  const bound = useFinanceBinding()
  const boundary = useAuthBoundary()
  const companyId = bound?.binding.companyId ?? null
  const query = useQuery({
    queryKey: [bound?.namespace ?? 'unbound', 'finance', 'cash-treasury-accounts', companyId],
    enabled: enabled && companyId !== null,
    gcTime: 0,
    queryFn: async ({ signal }): Promise<ViewOutcome<readonly CashTreasuryOption[]>> => {
      if (companyId === null) return { type: 'no-authorized-company' }
      const snapshot = boundary.capture()
      const outcome = await fetchCashAccounts(companyId, signal)
      if (outcome.type === 'http' && (outcome.status === 401 || outcome.status === 403)) boundary.report(outcome.status, snapshot)
      if (outcome.type !== 'ok-single') return outcome.type === 'ok' ? { type: 'malformed' } : outcome
      return {
        type: 'ok-single',
        data: outcome.data.items
          .filter((item) => item.status === 'Approved' && item.isActive && !item.passivationPending)
          .map((item) => ({ id: item.id, displayName: item.displayName, currencyId: item.currencyId })),
      }
    },
  })
  const refetch = useCallback(() => void query.refetch(), [query])
  const state: RemoteViewState<readonly CashTreasuryOption[]> = companyId === null
    ? { kind: 'no-authorized-company' }
    : query.data === undefined
      ? { kind: 'initial-loading' }
      : classifyOutcome(query.data) as RemoteViewState<readonly CashTreasuryOption[]>
  return { state, refetch }
}
