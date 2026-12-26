import { useQuery } from '@tanstack/react-query'
import { useShellState } from '../shell/shellContext'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { fetchOpeningLateTransfer } from './OpenItemOpeningBatchHttp'
import { LATE_TRANSFER_OUTCOME_TEXT, LATE_TRANSFER_TEXT as L } from './OpeningLateTransferText'
import styles from '../cari/CariOpeningBatch.module.css'

/**
 * kural + YOL-D152 + YOL-D264: the late (ek) batch notice of both opening batch panels — shown once the opening journal is
 * posted: the reason is mandatory, the Settings last day (inclusive), after it each line needs its own authorized decision,
 * and with the opening journal's period closed nothing is recorded. A normal opening shows nothing; an unreadable state is a
 * warning (the server refuses the command anyway). Every value is the server's.
 */
export function OpeningLateTransferNotice({ companyId, namespace, forDecision }: {
  readonly companyId: string; readonly namespace: string; readonly forDecision: boolean
}) {
  const shell = useShellState()
  const boundary = useAuthBoundary()
  const query = useQuery({
    queryKey: ['opening-late-transfer', namespace, forDecision, shell.routeEntryGeneration],
    retry: false,
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const result = await fetchOpeningLateTransfer(companyId, forDecision, signal)
      if (result.type === 'http' && (result.status === 401 || result.status === 403)) boundary.report(result.status, snapshot)
      return result
    },
  })
  if (query.isPending) return null
  const result = query.data
  if (result === undefined || result.type !== 'ok-single') {
    return <div className={styles.warningCard} role="status" data-part="late-transfer"><p>{L.gateUnavailable}</p></div>
  }
  const view = result.data
  if (view.outcome === 'NotLate') return null
  if (view.outcome === 'GateUnavailable') {
    return <div className={styles.warningCard} role="status" data-part="late-transfer"><p>{L.gateUnavailable}</p></div>
  }
  return <div className={styles.warningCard} role="status" aria-label={L.noticeTitle} data-part="late-transfer">
    <h3>{`${L.noticeTitle}: ${LATE_TRANSFER_OUTCOME_TEXT[view.outcome]}`}</h3>
    <p>{L.lateNotice}</p>
    <p>{view.lastDay === null ? L.lastDayMissing : L.lastDay(view.lastDay)}</p>
    {view.outcome === 'LateAfterLastDay' ? <p>{L.afterLastDay}</p> : null}
    {view.outcome === 'LateAwaitingPeriodDecision' ? <p>{L.periodClosed}</p> : null}
  </div>
}
