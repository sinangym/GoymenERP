import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { useShellState } from '../shell/shellContext'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome } from '../shell/uiState'
import { useScopedCommandAttempt } from '../settings/useCommandAttempt'
import { closeManagedScheduledTask, fetchManagedScheduledTasks, isManagedClose,
  type CloseManagedScheduledTask, type ManagedCloseReceipt } from './scheduledTaskManagementApi'
import { MANAGED_SCHEDULED_TASK_TEXT as T } from './scheduledTaskManagementText'
import { SCHEDULED_TASK_TEXT } from './scheduledTaskText'

export function ScheduledTaskManagement({ company, namespace }: { readonly company: string; readonly namespace: string }) {
  const shell = useShellState()
  const boundary = useAuthBoundary()
  const [offset, setOffset] = useState(0)
  const query = useQuery({
    queryKey: [namespace, shell.routeEntryGeneration, 'ai-company-task-metadata', offset], retry: false, staleTime: 0, gcTime: 0,
    queryFn: async ({ signal }) => {
      const captured = boundary.capture()
      const result = await fetchManagedScheduledTasks(company, offset, signal)
      if (result.type === 'http' && (result.status === 401 || result.status === 403)) boundary.report(result.status, captured)
      return result
    },
  })
  const attempt = useScopedCommandAttempt<CloseManagedScheduledTask, ManagedCloseReceipt>('ai-company-task-close', (body, key) => {
    const captured = boundary.capture()
    return closeManagedScheduledTask(company, body, key, status => boundary.report(status, captured))
  }, isManagedClose)
  const frozen = attempt.status.kind === 'busy' || attempt.hasPendingRetry
  const outcome = query.isFetching || !query.isFetchedAfterMount ? undefined : query.data
  const page = outcome?.type === 'ok-single' ? outcome.data : null
  const close = async (body: CloseManagedScheduledTask) => {
    if (frozen) return
    const result = await attempt.run(body)
    if (result.type === 'applied') void query.refetch()
  }
  return <section aria-label={T.heading}>
    <h2>{T.heading}</h2><p>{T.intro}</p>
    {outcome === undefined ? <StateBlock state={{ kind: 'initial-loading' }} subject={T.heading} />
      : page === null ? outcome.type === 'http' && outcome.status === 503 ? <p role="status">{T.unavailable}</p>
        : <StateBlock state={classifyOutcome(outcome)} subject={T.heading} />
      : <>
        {page.items.length === 0 ? <p>{T.empty}</p> : <table aria-label={T.heading}><thead><tr>
          <th scope="col">{T.owner}</th><th scope="col">{T.state}</th><th scope="col">{T.schedule}</th><th scope="col">{T.lastSlot}</th><th scope="col">{T.lastRun}</th><th scope="col">{T.reason}</th><th scope="col">{T.close}</th>
        </tr></thead><tbody>{page.items.map(item => <tr key={item.task.taskId}>
          <td>{item.task.ownerActorId}</td><td>{SCHEDULED_TASK_TEXT.states[item.task.state]}</td><td>{item.task.scheduleVersion}</td>
          <td>{item.lastRunSlotUtc ?? T.unknown}</td><td>{item.lastRunAtUtc ?? T.unknown}</td><td>{item.stopReason === 'stopped-authority' ? T.stoppedAuthority : T.unknown}</td>
          <td>{item.task.state !== 3 ? <button type="button" disabled={frozen} onClick={() => void close({
            taskId: item.task.taskId, ownerActorId: item.task.ownerActorId, expectedVersion: item.task.version,
          })}>{T.close}</button> : null}</td>
        </tr>)}</tbody></table>}
        <button type="button" disabled={frozen || offset === 0} onClick={() => setOffset(value => Math.max(0, value - 20))}>{T.previous}</button>
        <button type="button" disabled={frozen || !page.hasMore} onClick={() => setOffset(value => value + 20)}>{T.next}</button>
      </>}
    <button type="button" disabled={frozen || query.isFetching} onClick={() => void query.refetch()}>{T.refresh}</button>
    {attempt.hasPendingRetry ? <div role="alert"><p>{T.pending}</p><button type="button" onClick={() => void attempt.retry().then(result => {
      if (result.type === 'applied') void query.refetch()
    })}>{T.retry}</button></div> : null}
    {attempt.status.kind === 'refused' ? <p role="alert">{SCHEDULED_TASK_TEXT.refused}</p> : null}
    {attempt.status.kind === 'applied' ? <p role="status">{T.closed}</p> : null}
  </section>
}
