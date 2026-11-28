import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { useShellState } from '../shell/shellContext'
import { capabilityFailClosed, contextKey, contextKeyString, hasCapability } from '../shell/shellState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome } from '../shell/uiState'
import { useScopedCommandAttempt } from '../settings/useCommandAttempt'
import { AI_PANEL_CAPABILITY } from './aiCapabilities'
import {
  canonicalScheduledSlot,
  fetchScheduledTasks,
  isScheduledCommand,
  sendScheduledCommand,
  type ScheduledCommand,
  type ScheduledReceipt,
} from './scheduledTaskApi'
import { SCHEDULED_TASK_TEXT as T } from './scheduledTaskText'
import { ScheduledTaskSummary } from './ScheduledTaskSummary'
import type { WorkMorningSummary } from '../work/workMorningSummaryApi'
export function ScheduledTasks({ source }: {
  readonly source: WorkMorningSummary | null
}) {
  const shell = useShellState()
  const context = contextKey(shell)
  if (context === null || capabilityFailClosed(shell) || shell.activeContext?.scopeMode !== 'single' || !hasCapability(shell, AI_PANEL_CAPABILITY))
    return null
  const namespace = contextKeyString(context)
  const company = shell.activeContext.companyId!
  return <OwnTasks key={`${namespace}:${shell.routeEntryGeneration}`} namespace={namespace} generation={shell.routeEntryGeneration} company={company} actor={context[0]} source={source?.companyId.toLowerCase() === company.toLowerCase() ? source : null} />
}
function OwnTasks({ namespace, generation, company, actor, source }: {
  readonly namespace: string
  readonly generation: number
  readonly company: string
  readonly actor: string
  readonly source: WorkMorningSummary | null
}) {
  const boundary = useAuthBoundary()
  const [offset, setOffset] = useState(0)
  const query = useQuery({
    queryKey: [namespace, generation, 'ai-own-scheduled-tasks', offset], retry: false, staleTime: 0, gcTime: 0, queryFn: async ({ signal }) => {
      const captured = boundary.capture()
      const result = await fetchScheduledTasks(company, actor, offset, signal)
      if (result.type === 'http' && (result.status === 401 || result.status === 403))
        boundary.report(result.status, captured)
      return result
    }
  })
  const attempt = useScopedCommandAttempt<ScheduledCommand, ScheduledReceipt>('ai-own-scheduled-tasks', (body, key) => {
    const captured = boundary.capture()
    return sendScheduledCommand(company, actor, body, key, status => boundary.report(status, captured))
  }, isScheduledCommand)
  const frozen = attempt.status.kind === 'busy' || attempt.hasPendingRetry
  const result = query.isFetching || !query.isFetchedAfterMount ? undefined : query.data
  const page = result?.type === 'ok-single' ? result.data : null
  const slot = source === null ? null : canonicalScheduledSlot(source.slotUtc)
  const submit = async (body: ScheduledCommand) => {
    if (frozen)
      return
    const result = await attempt.run(body)
    if (result.type === 'applied')
      void query.refetch()
  }
  const retry = async () => {
    const result = await attempt.retry()
    if (result.type === 'applied')
      void query.refetch()
  }
  return (
    <section aria-label={T.heading}>
      <h3>{T.heading}</h3>
      <p>{T.intro}</p>
      {result === undefined ? (
        <StateBlock state={{ kind: 'initial-loading' }} subject={T.heading} />
      ) : page === null ? (
        result.type === 'http' && [403, 503].includes(result.status)
          ? <p role="status">{T.unavailable}</p>
          : <StateBlock state={classifyOutcome(result)} subject={T.heading} />
      ) : (
        <>
          {source === null || slot === null ? <p>{T.sourceMissing}</p> : (
            <button type="button" disabled={frozen} onClick={() => void submit({
              action: 'create',
              taskId: crypto.randomUUID(),
              scheduleVersion: source.scheduleVersion,
            })}>
              {T.create}
            </button>
          )}
          {source !== null && slot !== null ? (
            <button type="button" disabled={frozen} onClick={() => void submit({
              action: 'create', effect: 2, taskId: crypto.randomUUID(), scheduleVersion: source.scheduleVersion,
            })}>{T.createSummary}</button>
          ) : null}
          {page.items.length === 0 ? <p>{T.empty}</p> : (
            <ul>
              {page.items.map(task => (
                <li key={task.taskId}>
                  <p>{T.task}: {T.states[task.state]} · {task.effect === 2 ? T.produceEffect : T.readEffect}</p>
                  {task.effect === 2 ? <ScheduledTaskSummary namespace={namespace} generation={generation} company={company} actor={actor} task={task} /> : null}
                  <details>
                    <summary>{T.source}</summary>
                    <p>{task.taskId} · {T.version}: {task.version} · {task.scheduleVersion}</p>
                  </details>
                  {task.state === 1 && source !== null && slot !== null && task.scheduleVersion === source.scheduleVersion ? (
                    <button type="button" disabled={frozen} onClick={() => void submit({
                      action: 'run-current',
                      taskId: task.taskId,
                      expectedVersion: task.version,
                      slotUtc: slot,
                      scheduleVersion: source.scheduleVersion,
                    })}>
                      {T.run}
                    </button>
                  ) : null}
                  {task.state !== 3 && source !== null && slot !== null && (task.state !== 1 || task.scheduleVersion !== source.scheduleVersion) ? (
                    <button type="button" disabled={frozen} onClick={() => void submit({
                      action: 'resume', effect: task.effect,
                      taskId: task.taskId,
                      expectedVersion: task.version,
                      scheduleVersion: source.scheduleVersion,
                    })}>
                      {T.resume}
                    </button>
                  ) : null}
                  {task.state === 1 ? (
                    <button type="button" disabled={frozen} onClick={() => void submit({
                      action: 'pause', taskId: task.taskId, expectedVersion: task.version,
                    })}>
                      {T.pause}
                    </button>
                  ) : null}
                  {task.state !== 3 ? (
                    <button type="button" disabled={frozen} onClick={() => void submit({
                      action: 'close', taskId: task.taskId, expectedVersion: task.version,
                    })}>
                      {T.close}
                    </button>
                  ) : null}
                </li>
              ))}
            </ul>
          )}
          <button type="button" disabled={frozen || offset === 0} onClick={() => setOffset(value => Math.max(0, value - 20))}>
            {T.previous}
          </button>
          <button type="button" disabled={frozen || !page.hasMore} onClick={() => setOffset(value => value + 20)}>
            {T.next}
          </button>
        </>
      )}
      <button type="button" disabled={query.isFetching || frozen} onClick={() => void query.refetch()}>
        {T.refresh}
      </button>
      {attempt.status.kind === 'unknown' ? (
        <div role="alert">
          <p>{T.unknown}</p>
          <button type="button" onClick={() => void retry()}>{T.retry}</button>
        </div>
      ) : null}
      {attempt.status.kind === 'refused' ? <p role="alert">{T.refused} ({attempt.status.status})</p> : null}
      {attempt.status.kind === 'applied' ? <p role="status">{T.done}</p> : null}
    </section>
  )
}
