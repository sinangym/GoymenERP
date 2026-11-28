import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome } from '../shell/uiState'
import { fetchScheduledSummary, type ScheduledTask } from './scheduledTaskApi'
import { SCHEDULED_TASK_TEXT as T } from './scheduledTaskText'

export function ScheduledTaskSummary({ namespace, generation, company, actor, task }: {
  readonly namespace: string
  readonly generation: number
  readonly company: string
  readonly actor: string
  readonly task: ScheduledTask
}) {
  const [requested, setRequested] = useState(false)
  const boundary = useAuthBoundary()
  const query = useQuery({
    queryKey: [namespace, generation, 'ai-own-scheduled-summary', task.taskId, task.version],
    enabled: requested, retry: false, staleTime: 0, gcTime: 0,
    queryFn: async ({ signal }) => {
      const captured = boundary.capture()
      const result = await fetchScheduledSummary(company, actor, task.taskId, signal)
      if (result.type === 'http' && (result.status === 401 || result.status === 403)) boundary.report(result.status, captured)
      return result
    },
  })
  const result = requested && !query.isFetching && query.isFetchedAfterMount ? query.data : undefined
  return <section aria-label={T.produceEffect}>
    <button type="button" disabled={query.isFetching} onClick={() => {
      if (requested) void query.refetch()
      else setRequested(true)
    }}>{T.showSummary}</button>
    {requested && result === undefined ? <StateBlock state={{ kind: 'initial-loading' }} subject={T.produceEffect} /> : null}
    {result?.type === 'ok-single' ? <>
      <p>{result.data.summary.text}</p>
      <details><summary>{T.summarySource}</summary>
        <p>{result.data.summary.citation.title}</p>
        <p>{result.data.summary.citation.targetId} · {result.data.summary.citation.sourceVersion}</p>
        <time dateTime={result.data.slotUtc}>{result.data.slotUtc}</time>
      </details>
    </> : result?.type === 'http' && result.status === 204 ? <p role="status">{T.summaryMissing}</p>
      : result !== undefined ? <StateBlock state={classifyOutcome(result)} subject={T.produceEffect} /> : null}
  </section>
}
