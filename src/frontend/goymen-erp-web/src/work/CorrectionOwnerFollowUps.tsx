import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Link } from 'react-router'
import { ACCOUNTING_CAPABILITY } from '../accounting/capabilities'
import { useShellState } from '../shell/shellContext'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { hasCapability } from '../shell/shellState'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome } from '../shell/uiState'
import { Button } from '../ui/Button'
import { fetchCorrectionFollowUps } from './correctionOwnerFollowUpApi'
import { CORRECTION_FOLLOW_UP_TEXT as T } from './correctionOwnerFollowUpText'

interface Scope {
  readonly companyId: string
  readonly namespace: string
  readonly generation: number
}
export function CorrectionOwnerFollowUps(scope: Scope) {
  const shell = useShellState()
  const boundary = useAuthBoundary()
  if (!hasCapability(shell, ACCOUNTING_CAPABILITY.fiscalClassificationsManage)
    || shell.activeContext?.scopeMode !== 'single' || shell.activeContext.companyId !== scope.companyId) return null
  const stamp = JSON.stringify([scope, boundary.capture()])
  return <FollowUps key={stamp} {...scope} stamp={stamp} />
}
function FollowUps({ companyId, namespace, generation, stamp }: Scope & { readonly stamp: string }) {
  const boundary = useAuthBoundary()
  const [offset, setOffset] = useState(0)
  const query = useQuery({
    queryKey: [namespace, generation, stamp, 'accounting-correction-follow-ups', offset],
    retry: false, staleTime: 0, gcTime: 0,
    queryFn: async ({ signal }) => {
      const captured = boundary.capture()
      const result = await fetchCorrectionFollowUps(companyId, offset, signal)
      if (result.type === 'http' && (result.status === 401 || result.status === 403)) boundary.report(result.status, captured)
      return result
    },
  })
  const result = query.isFetching || !query.isFetchedAfterMount ? undefined : query.data
  const page = result?.type === 'ok-single' ? result.data : null
  return <section aria-label={T.heading}>
    <h2>{T.heading}</h2><p>{T.scope}</p>
    {result === undefined ? <StateBlock subject={T.heading} state={{ kind: 'initial-loading' }} />
      : page === null ? <StateBlock subject={T.heading} state={classifyOutcome(result)} />
        : page.items.length === 0 ? <p>{page.nextOffset === null ? T.empty : T.emptyPage}</p>
          : <ul>{page.items.map(item => <li key={item.proposalId}>
            <h3>{item.sourceReference}</h3><p>{T.pending}</p>
            <p>{T.since}: <time dateTime={item.waitingSinceUtc}>{new Date(item.waitingSinceUtc).toLocaleString('tr-TR')}</time></p>
            <Link to={item.link}>{T.open}</Link>
            <details><summary>{T.source}</summary><p>{item.sourceJournalId} · {item.correctionJournalId}</p></details>
          </li>)}</ul>}
    {page?.nextOffset == null ? null : <Button type="button" disabled={query.isFetching}
      onClick={() => setOffset(page.nextOffset!)}>{T.next}</Button>}
    <Button type="button" disabled={query.isFetching} onClick={() => {
      if (offset !== 0) setOffset(0)
      else void query.refetch()
    }}>{T.refresh}</Button>
  </section>
}
