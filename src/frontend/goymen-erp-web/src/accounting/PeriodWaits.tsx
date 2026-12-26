import { useQuery } from '@tanstack/react-query'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome, type RemoteViewState } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { PERIOD_WAITS_TEXT as T } from './accountingText'
import { fetchPeriodWaits, type PeriodWaits as Waits } from './periodWaitsApi'

/** What still waits in the period that is about to be closed. It informs; the close button does not depend on it. */
export function PeriodWaits({ company, namespace, period }: { readonly company: string; readonly namespace: string; readonly period: string }) {
  const boundary = useAuthBoundary()
  // Asked again at every opening: an old count next to a close button would mislead.
  const query = useQuery({ queryKey: [namespace, 'accounting-period-waits', period], staleTime: 0, gcTime: 0, queryFn: async ({ signal }) => {
    const security = boundary.capture()
    const answer = await fetchPeriodWaits(company, period, signal)
    if (answer.type === 'http' && (answer.status === 401 || answer.status === 403)) boundary.report(answer.status, security)
    return answer
  } })
  const state = (query.isPending ? { kind: 'initial-loading' } : classifyOutcome(query.data ?? { type: 'malformed' })) as RemoteViewState<Waits>
  if (state.kind !== 'ready') return <StateBlock state={state} subject={T.subject} onRetry={() => void query.refetch()} />
  const waits = state.data
  const rows: ReadonlyArray<readonly [string, number | null]> = [[T.documents, waits.documentsWithoutVoucher], [T.vouchers, waits.vouchersAwaitingApproval],
    [T.drafts, waits.draftsAwaitingApproval], [T.costs, waits.costsAwaitingVoucher],
    [T.differences, waits.invoicesAwaitingDifference], [T.receipts, waits.receiptsWithoutClass]]
  const clear = waits.documentsWithoutDay === 0 && rows.every(([, value]) => value === 0)
  return <div role="note"><p>{clear ? T.none : T.intro}</p>
    {clear ? null : <ul>{rows.map(([label, value]) => <li key={label}>{label}: {value ?? T.unread}</li>)}
      {waits.documentsWithoutDay === 0 ? null : <li>{T.undated}: {waits.documentsWithoutDay}</li>}</ul>}</div>
}
