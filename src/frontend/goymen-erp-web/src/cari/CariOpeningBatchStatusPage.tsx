import { useQuery } from '@tanstack/react-query'
import { Link, useParams } from 'react-router'
import { useShellState } from '../shell/shellContext'
import { contextKey, contextKeyString } from '../shell/shellState'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome, type RemoteViewState } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { fetchCariOpeningBatch } from './openingBatchApi'
import type { CariOpeningBatchView } from './openingBatchContract'
import { CariOpeningBatchFacts, CariOpeningBatchLinesPanel } from './CariOpeningBatchParts'
import { CARI_OPENING_ROUTE } from './openingBatchRoute'
import { CARI_OPENING_TEXT as T } from './openingBatchText'
import styles from './CariOpeningBatch.module.css'

/** P2-c: the preparer's read of a submitted batch and its lines; the decision itself is the approver's screen. */
export function CariOpeningBatchStatusPage() {
  const shell = useShellState()
  const key = contextKey(shell)
  const namespace = key === null ? null : contextKeyString(key)
  const { batchId } = useParams()
  return <CariOpeningBatchStatus key={`${namespace ?? 'no-context'}::${batchId ?? ''}::${shell.routeEntryGeneration}`} namespace={namespace} />
}

function CariOpeningBatchStatus({ namespace }: { readonly namespace: string | null }) {
  const shell = useShellState()
  const { batchId } = useParams()
  const boundary = useAuthBoundary()
  const companyId = shell.activeContext?.scopeMode === 'single' ? shell.activeContext.companyId : null
  const query = useQuery({
    queryKey: ['cari-opening-batch', namespace, batchId, shell.routeEntryGeneration],
    enabled: namespace !== null && companyId !== null && batchId !== undefined,
    retry: false,
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const result = await fetchCariOpeningBatch(companyId!, batchId!, signal)
      if (result.type === 'http' && (result.status === 401 || result.status === 403)) boundary.report(result.status, snapshot)
      return result
    },
  })
  if (companyId === null || namespace === null) {
    return <div className={styles.page}><StateBlock state={{ kind: 'no-authorized-company' }} subject={T.subjectBatch} /></div>
  }
  const state = (query.isPending ? { kind: 'initial-loading' } : classifyOutcome(query.data ?? { type: 'malformed' })) as RemoteViewState<CariOpeningBatchView>
  return <div className={styles.page}>
    <header className={styles.header}>
      <div><p className={styles.eyebrow}>{T.eyebrow}</p><h1>{T.statusTitle}</h1></div>
      <Link to={CARI_OPENING_ROUTE.home}>{T.homeLink}</Link>
    </header>
    {state.kind === 'ready'
      ? <>
        <CariOpeningBatchFacts batch={state.data} />
        <CariOpeningBatchLinesPanel companyId={companyId} namespace={namespace} batch={state.data} forDecision={false} />
      </>
      : <StateBlock state={state} subject={T.subjectBatch} onRetry={() => void query.refetch()} />}
  </div>
}
