import { ServiceOwnerFollowUps } from './ServiceOwnerFollowUps'
import { CorrectionOwnerFollowUps } from './CorrectionOwnerFollowUps'
import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Link } from 'react-router'
import { useShellState } from '../shell/shellContext'
import { capabilityFailClosed, contextKey, contextKeyString, hasCapability } from '../shell/shellState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome } from '../shell/uiState'
import { Button } from '../ui/Button'
import { PURCHASING_CAPABILITY } from '../purchasing/capabilities'
import { fetchOwnerFollowUps } from './ownerFollowUpApi'
import { OWNER_FOLLOW_UP_TEXT as T } from './ownerFollowUpText'
import styles from './Work.module.css'

export function OwnerFollowUpsSection() {
  const shell = useShellState()
  const context = contextKey(shell)
  if (context === null || capabilityFailClosed(shell) || shell.activeContext?.scopeMode !== 'single') return null
  const namespace = contextKeyString(context)
  return <><OwnerFollowUps key={`${namespace}:${shell.routeEntryGeneration}`} namespace={namespace}
    generation={shell.routeEntryGeneration} companyId={shell.activeContext.companyId!} />
    <ServiceOwnerFollowUps key={`service:${namespace}:${shell.routeEntryGeneration}`} namespace={namespace}
      generation={shell.routeEntryGeneration} companyId={shell.activeContext.companyId!} />
    <CorrectionOwnerFollowUps namespace={namespace} generation={shell.routeEntryGeneration}
      companyId={shell.activeContext.companyId!} /></>
}
function OwnerFollowUps({ namespace, generation, companyId }: {
  readonly namespace: string; readonly generation: number; readonly companyId: string
}) {
  const shell = useShellState()
  const boundary = useAuthBoundary()
  const [cursor, setCursor] = useState<string | null>(null)
  const query = useQuery({
    queryKey: [namespace, generation, 'work-owner-follow-ups', cursor], retry: false, staleTime: 0, gcTime: 0,
    queryFn: async ({ signal }) => {
      const captured = boundary.capture()
      const result = await fetchOwnerFollowUps(companyId, cursor, signal)
      // This optional owner permission may be absent while normal Work remains fully usable.
      if (result.type === 'http' && result.status === 401) boundary.report(result.status, captured)
      return result
    },
  })
  const result = query.isFetching || !query.isFetchedAfterMount ? undefined : query.data
  if (result?.type === 'http' && result.status === 403) return null
  const page = result?.type === 'ok-single' ? result.data : null
  const refresh = () => { if (cursor !== null) setCursor(null); else void query.refetch() }
  return <section className={styles.section} aria-label={T.heading}>
    <h2>{T.heading}</h2><p>{T.scope}</p>
    {result === undefined ? <StateBlock state={{ kind: 'initial-loading' }} subject={T.heading} />
      : page === null ? <StateBlock state={classifyOutcome(result)} subject={T.heading} />
        : page.items.length === 0 ? <p>{page.nextCursor === null ? T.empty : T.emptyPage}</p>
          : <ul className={styles.cards}>{page.items.map(item => <li key={`${item.invoiceId}:${item.invoiceLineId}:${item.acceptanceId}:${item.acceptanceLineId}`}>
            <h3>{item.invoiceNumber} · {T.line} {item.invoiceLineNumber}</h3>
            <p>{T.pending}</p><p>{T.recorded}: <time dateTime={item.recordedAtUtc}>{new Date(item.recordedAtUtc).toLocaleString('tr-TR')}</time></p>
            {hasCapability(shell, PURCHASING_CAPABILITY.invoiceDetail)
              ? <Link to={`/satinalma/faturalar/${encodeURIComponent(item.invoiceId)}`}>{T.open}</Link>
              : <p>{T.noInvoiceAccess}</p>}
            <details><summary>{T.source}</summary>
              <p>{item.invoiceId} · {item.invoiceLineId} · {T.invoiceVersion}: {item.invoiceVersion}</p>
              <p>{item.acceptanceId} · {item.acceptanceLineId} · {T.acceptanceVersion}: {item.acceptanceVersion}</p>
            </details>
          </li>)}</ul>}
    {page?.nextCursor == null ? null : <Button type="button" variant="secondary" disabled={query.isFetching}
      onClick={() => setCursor(page.nextCursor)}>{T.next}</Button>}
    <Button type="button" variant="secondary" disabled={query.isFetching} onClick={refresh}>{T.refresh}</Button>
  </section>
}
