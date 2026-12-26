import { useId } from 'react'
import { useQuery } from '@tanstack/react-query'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { fetchLabelLotTrace } from './labelLotTraceApi'
import { LABEL_LOT_TRACE_TEXT as T } from './labelLotTraceText'

/** ALS-D174: where the goods of this label were made and what their supplier declared, back through slitting and production. */
export function LabelLotTracePanel({ labelId, labelVersion, companyId, namespace }: {
  readonly labelId: string
  readonly labelVersion: string
  readonly companyId: string
  readonly namespace: string
}) {
  const boundary = useAuthBoundary()
  const id = useId()
  const query = useQuery({
    queryKey: ['inventory-label-lot-trace', namespace, companyId, labelId, labelVersion],
    retry: false,
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const outcome = await fetchLabelLotTrace(companyId, labelId, signal)
      if (outcome.type === 'http') boundary.report(outcome.status, snapshot)
      return outcome
    },
  })
  const trace = query.data?.type === 'ok-single' ? query.data.data : null
  return <section aria-labelledby={id}>
    <h2 id={id}>{T.heading}</h2>
    {trace === null
      ? <StateBlock state={query.isPending ? { kind: 'initial-loading' } : classifyOutcome(query.data ?? { type: 'malformed' })}
        subject={T.subject} onRetry={() => void query.refetch()} />
      : trace.sources.length === 0
        ? <p>{trace.complete ? T.noSource : T.tooMany}</p>
        : <table>
          <caption>{T.heading}</caption>
          <thead><tr>{[T.source, T.heat, T.coil, T.origin, T.declared, T.state].map((name) => <th key={name} scope="col">{name}</th>)}</tr></thead>
          <tbody>{trace.sources.map((source) => <tr key={source.labelId}>
            <th scope="row">{source.labelCode}</th>
            <td>{source.heatNumber ?? T.none}</td>
            <td>{source.coilNumber ?? T.none}</td>
            <td>{source.originCountryCode === null ? T.unknown : T.country(source.originCountryCode)}</td>
            <td>{source.declaredQuality ?? T.unknown}</td>
            <td>{source.traceHold === null ? T.usable : T.hold(source.traceHold)}</td>
          </tr>)}</tbody>
        </table>}
  </section>
}
