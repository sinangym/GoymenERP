import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { useShellState } from '../shell/shellContext'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome, type RemoteViewState } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { Button } from '../ui/Button'
import styles from '../cari/CariOpeningBatch.module.css'
import type { OpenItemOpeningKeyBinding } from './OpenItemOpeningBatchHttp'
import type { OpeningLateLedgerBatch, OpeningLateLedgerQueue } from './OpeningLateLedgerContract'
import { fetchOpeningLateLedgerQueue } from './OpeningLateLedgerHttp'
import { OpeningLateLedgerPanel } from './OpeningLateLedgerPanel'
import { OPENING_LATE_LEDGER_TEXT as T, openingLateLedgerInstant } from './OpeningLateLedgerText'

export interface OpeningLateLedgerDeskProps {
  readonly binding: OpenItemOpeningKeyBinding
  readonly namespace: string
  /** `finance.opening-balances.propose`: the list itself is this person's; an approver opens the batch from the approval queue. */
  readonly canPropose: boolean
  /** `finance.opening-balances.approve` */
  readonly canDecide: boolean
}

/** FNS-D310: finds the approved opening files that still have a waiting line and opens the late day screen of the chosen one. */
export function OpeningLateLedgerDesk(props: OpeningLateLedgerDeskProps) {
  const shell = useShellState()
  if (!props.canPropose) return null
  return <Desk key={`${props.namespace}|${shell.routeEntryGeneration}`} {...props} generation={shell.routeEntryGeneration} />
}

function Desk({ binding, namespace, canPropose, canDecide, generation }: OpeningLateLedgerDeskProps & { readonly generation: number }) {
  const boundary = useAuthBoundary()
  // The batch stays open after its last proposal, when it is still in the list, and after it has left the list.
  const [chosen, setChosen] = useState<OpeningLateLedgerBatch | null>(null)
  const read = useQuery({
    queryKey: ['opening-late-ledger-queue', namespace, generation],
    retry: false,
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const result = await fetchOpeningLateLedgerQueue(binding.companyId, signal)
      if (result.type === 'http' && (result.status === 401 || result.status === 403)) boundary.report(result.status, snapshot)
      return result
    },
  })
  const state = (read.isPending ? { kind: 'initial-loading' }
    : classifyOutcome(read.data ?? { type: 'malformed' })) as RemoteViewState<OpeningLateLedgerQueue>

  return <section aria-labelledby="opening-late-ledger-batches">
    <h2 id="opening-late-ledger-batches">{T.batchesTitle}</h2>
    {state.kind !== 'ready' ? <StateBlock state={state} subject={T.batchesTitle} onRetry={() => void read.refetch()} />
      : state.data.items.length === 0 ? <p>{T.batchesEmpty}</p>
        : <>
          {state.data.total > state.data.items.length ? <p>{T.batchesMore(state.data.items.length, state.data.total)}</p> : null}
          <div className={styles.tableWrap}>
            <table>
              <caption>{T.batchesTitle}</caption>
              <thead><tr>
                {[T.fileColumn, T.kindColumn, T.waitingCountColumn, T.openProposalsColumn, T.submittedByColumn, T.approvedAtColumn,
                  T.openColumn].map((name) => <th key={name} scope="col">{name}</th>)}
              </tr></thead>
              <tbody>{state.data.items.map((item) => <tr key={item.batchId}>
                <th scope="row">{item.fileName}</th>
                <td>{T.kind[item.batchKind]}</td>
                <td>{item.waitingLines} / {item.lineCount}</td>
                <td>{item.openProposals}</td>
                <td>{item.submittedBy}</td>
                <td>{openingLateLedgerInstant(item.approvedAtUtc)}</td>
                <td><Button type="button" size="sm" aria-pressed={chosen?.batchId === item.batchId}
                  onClick={() => setChosen(item)}>{T.openBatch(item.fileName)}</Button></td>
              </tr>)}</tbody>
            </table>
          </div>
        </>}
    {chosen === null ? null : <OpeningLateLedgerPanel key={chosen.batchId} binding={binding} namespace={namespace}
      batchKind={chosen.batchKind} batchId={chosen.batchId} canPropose={canPropose} canDecide={canDecide}
      onDecided={() => void read.refetch()} onProposed={() => void read.refetch()} />}
  </section>
}
