import { useQuery } from '@tanstack/react-query'
import { Link, useParams } from 'react-router'
import { useShellState } from '../shell/shellContext'
import { contextKey, contextKeyString } from '../shell/shellState'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome, type RemoteViewState } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { INVENTORY_OPENING_ROUTE } from './capabilities'
import { fetchOpeningBatch } from './openingBatchApi'
import type { OpeningBatchView } from './openingBatchContract'
import { OpeningBatchFacts } from './OpeningBatchFacts'
import { OPENING_BATCH_TEXT as T } from './openingBatchText'
import styles from './inventory.module.css'

/** P2-b: the preparer's read of a submitted batch (record name); the decision itself is the approver's screen. */
export function InventoryOpeningBatchStatusPage() {
  const shell = useShellState()
  const key = contextKey(shell)
  const namespace = key === null ? null : contextKeyString(key)
  const { batchId } = useParams()
  return <OpeningBatchStatus key={`${namespace ?? 'no-context'}::${batchId ?? ''}::${shell.routeEntryGeneration}`} namespace={namespace} />
}

function OpeningBatchStatus({ namespace }: { readonly namespace: string | null }) {
  const shell = useShellState()
  const { batchId } = useParams()
  const boundary = useAuthBoundary()
  const companyId = shell.activeContext?.scopeMode === 'single' ? shell.activeContext.companyId : null
  const query = useQuery({
    queryKey: ['inventory-opening-batch', namespace, batchId, shell.routeEntryGeneration],
    enabled: namespace !== null && companyId !== null && batchId !== undefined,
    retry: false,
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const result = await fetchOpeningBatch(companyId!, batchId!, signal)
      if (result.type === 'http' && (result.status === 401 || result.status === 403)) boundary.report(result.status, snapshot)
      return result
    },
  })
  if (companyId === null || namespace === null) {
    return <main className={styles.page}><StateBlock state={{ kind: 'no-authorized-company' }} subject="açılış partisi" /></main>
  }
  const state = (query.isPending ? { kind: 'initial-loading' } : classifyOutcome(query.data ?? { type: 'malformed' })) as RemoteViewState<OpeningBatchView>
  return <main className={styles.page}>
    <header className={styles.header}>
      <div><p className={styles.eyebrow}>{T.eyebrow}</p><h1>{T.statusTitle}</h1></div>
      <Link to={INVENTORY_OPENING_ROUTE.home}>{T.homeLink}</Link>
    </header>
    {state.kind === 'ready'
      ? <OpeningBatchFacts batch={state.data} />
      : <StateBlock state={state} subject="açılış partisi" onRetry={() => void query.refetch()} />}
  </main>
}
