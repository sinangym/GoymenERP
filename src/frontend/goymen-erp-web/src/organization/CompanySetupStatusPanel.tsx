import { useEffect, useState } from 'react'
import { Button } from '../ui/Button'
import { StateBlock } from '../shell/StateBlock'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import type { RemoteViewState } from '../shell/uiState'
import { readSetupStatus } from './companySetupApi'
import type { SetupStatus } from './companySetupContract'
import { COMPANY_SETUP_TEXT as T } from './companySetupText'
import styles from './CompanySetupPage.module.css'

export function CompanySetupStatusPanel({ companyId }: { readonly companyId?: string }) {
  return <SetupStatusBody key={companyId ?? 'group'} companyId={companyId} />
}

function SetupStatusBody({ companyId }: { readonly companyId?: string }) {
  const boundary = useAuthBoundary(), [page, setPage] = useState(0), [reload, setReload] = useState(0)
  const [state, setState] = useState<RemoteViewState<SetupStatus>>({ kind: 'initial-loading' })
  useEffect(() => {
    const controller = new AbortController(), snapshot = boundary.capture()
    void readSetupStatus(page, companyId, controller.signal).then(value => {
      if (controller.signal.aborted) return
      if (value.kind === 'unauthenticated') boundary.report(401, snapshot)
      if (value.kind === 'forbidden') boundary.report(403, snapshot)
      setState(value.kind === 'ready' && value.data.pageIndex !== page ? { kind: 'malformed-response' } : value)
    })
    return () => controller.abort()
  }, [page, reload, companyId, boundary])
  const flag = (value: boolean | null) => value === null ? T.unknown : value ? T.enabled : T.disabled
  return <section className={styles.section} aria-label={T.status}><h2>{T.status}</h2><p>{T.statusScope}</p>
    {state.kind !== 'ready' ? <StateBlock state={state} subject={T.status} onRetry={() => { setState({ kind: 'initial-loading' }); setReload(value => value + 1) }} /> : <>
      <h3>{T.hostStatus}</h3><dl>
        <dt>{T.productRuntime}</dt><dd>{flag(state.data.host.productRuntimeEnabled)}</dd>
        <dt>{T.outbox}</dt><dd>{flag(state.data.host.outboxDispatcherEnabled)}</dd>
        <dt>{T.accountingAdmission}</dt><dd>{flag(state.data.host.accountingAdmissionEnabled)}</dd>
      </dl>
      {state.data.items.length === 0 ? <StateBlock state={{ kind: 'empty-no-data' }} subject={T.status} /> : state.data.items.map(row => <section key={row.companyId}>
        <h3>{row.code} — {row.legalName}</h3><p>{row.lifecycleState === 'Active' ? T.active : T.setupPending}</p>
        <p>{T.holidayCalendar} ({row.calendarYear}): {row.holidayCalendar === 'Defined' ? T.calendarDefined : row.holidayCalendar === 'Undefined' ? T.calendarUndefined
          : row.holidayCalendar === 'ContextUnavailable' ? T.calendarContext : T.calendarUnavailable}</p>
      </section>)}
      {page > 0 && <Button type="button" onClick={() => { setState({ kind: 'initial-loading' }); setPage(value => value - 1) }}>{T.statusPrevious}</Button>}
      {state.data.hasMore && <Button type="button" onClick={() => { setState({ kind: 'initial-loading' }); setPage(value => value + 1) }}>{T.statusNext}</Button>}
    </>}
  </section>
}
