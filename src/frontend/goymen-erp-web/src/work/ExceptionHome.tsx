import { useQuery } from '@tanstack/react-query'
import { Link } from 'react-router'
import { readJson } from '../settings/discountLimitApi'
import { useShellState } from '../shell/shellContext'
import { capabilityFailClosed, contextKey, contextKeyString } from '../shell/shellState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome, type RemoteViewState } from '../shell/uiState'
import { Button } from '../ui/Button'
import { decodeExceptionHome, type ExceptionHomeSection } from './exceptionHomeContract'
import { inboxPermissionText } from './workInboxText'
import { EXCEPTION_HOME_TEXT as T } from './exceptionHomeText'

export function ExceptionHome() {
  const shell = useShellState(), boundary = useAuthBoundary()
  const context = contextKey(shell)
  const namespace = context === null ? null : contextKeyString(context)
  const companyId = shell.activeContext?.scopeMode === 'single' ? shell.activeContext.companyId : null
  const stamp = JSON.stringify([boundary.capture(), shell.routeEntryGeneration])
  const query = useQuery({
    queryKey: [namespace, stamp, 'work-exception-home'], staleTime: 0, gcTime: 0,
    enabled: namespace !== null && companyId !== null && !capabilityFailClosed(shell),
    queryFn: async ({ signal }) => {
      const captured = boundary.capture()
      const result = await readJson('/work/exception-home', companyId!, raw => decodeExceptionHome(raw, companyId!), signal)
      if (result.type === 'http') boundary.report(result.status, captured)
      return result
    },
  })
  if (companyId === null || capabilityFailClosed(shell)) return null
  const page = query.data?.type === 'ok-single' ? query.data.data : null
  return <section aria-labelledby="work-exception-home-heading">
    <h2 id="work-exception-home-heading">{T.heading}</h2>
    {query.isFetching || page === null ? <StateBlock state={query.isFetching || query.data === undefined
      ? { kind: 'initial-loading' } : classifyOutcome(query.data) as RemoteViewState<unknown>}
      subject={T.subject} onRetry={() => void query.refetch()}/>
      : page.state === 'Disabled' ? <p role="status">{T.disabled}</p>
        : <><ExceptionSection title={T.approvals} section={page.overdueApprovals}/>
          <ExceptionSection title={T.orphans} section={page.orphanedApprovals}/>
          <ExceptionSection title={T.tasks} section={page.overdueTasks}/></>}
    <Button type="button" variant="secondary" disabled={query.isFetching} onClick={() => void query.refetch()}>{T.refresh}</Button>
  </section>
}

export function ExceptionSection({ title, section }: { readonly title: string; readonly section: ExceptionHomeSection }) {
  return <section aria-label={title}><h3>{title}</h3>
    {section.state === 'Forbidden' ? <p role="status">{T.forbidden}</p>
      : section.state === 'Unavailable' ? <p role="status">{T.unavailable}</p>
        : <><p>{T.count} {section.knownCount}</p>
          {section.state === 'Partial' ? <p role="status">{T.partial}</p> : null}
          {(section.timingUnknownCount ?? 0) > 0 ? <p role="status">{T.unknown} {section.timingUnknownCount}</p> : null}
          <ul>{section.items.map(item => <li key={`${item.kind}:${item.itemId}`}>
            <p>{item.title}</p>{item.dueAtUtc ? <p>{T.due}: <time dateTime={item.dueAtUtc}>{item.dueAtUtc}</time></p> : null}
            {item.ruleVersion ? <p>{T.rule}: {item.ruleVersion}</p> : null}
            {item.awaitingPermission ? <p>{T.permission}: {inboxPermissionText(item.awaitingPermission)}</p> : null}
            <Link to={item.link}>{T.next}</Link>
          </li>)}</ul></>}
  </section>
}
