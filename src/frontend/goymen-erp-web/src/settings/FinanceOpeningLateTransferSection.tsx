/**
 * ASSUMPTION-GECDEVIR-1 (YOL-D152) — the "Geç devir son günü" section of `/ayarlar/finans-acilis-donemi`
 * (`settings.finance-opening-period.manage`, the same permission as the opening period; no new one). Never recorded: the
 * decided default 15.01.2027 (version 0); the editor never preselects a value. Each new version is one command with the
 * expected version, a reason and an Idempotency-Key; an unknown outcome keeps the same key and payload for the retry. It reads
 * on its own: its failure never hides the opening period. Copied from `WorkDigestScheduleSection`.
 */

import { useState, type FormEvent } from 'react'
import { Button } from '../ui/Button'
import { Field } from '../ui/Field'
import { StateBlock } from '../shell/StateBlock'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { stateOf, useBoundaryRead } from './SalesPolicyParts'
import { useCommandAttempt } from './useCommandAttempt'
import { EditedAttemptNotice } from './EditedAttemptNotice'
import { fetchFinanceOpeningLateTransfer, recordFinanceOpeningLateTransfer } from './financeOpeningLateTransferApi'
import {
  FINANCE_OPENING_LATE_TRANSFER_RANGE, isLastDay, type FinanceOpeningLateTransfer, type RecordFinanceOpeningLateTransferBody,
} from './financeOpeningLateTransferContract'
import { FINANCE_OPENING_LATE_TRANSFER_TEXT as T } from './financeOpeningLateTransferText'
import { formatDate } from './taxMasterText'
import styles from './settings.module.css'

const instantText = (value: string) => {
  const parsed = new Date(value)
  return Number.isNaN(parsed.getTime()) ? value : parsed.toLocaleString('tr-TR', { dateStyle: 'medium', timeStyle: 'short' })
}

export function FinanceOpeningLateTransferSection({ companyId, namespace, routeEntryGeneration }: {
  readonly companyId: string
  readonly namespace: string | null
  readonly routeEntryGeneration: number
}) {
  const query = useBoundaryRead([namespace, routeEntryGeneration, 'finance-opening-late-transfer-last-day'], namespace !== null,
    (signal) => fetchFinanceOpeningLateTransfer(companyId, signal))
  const state = stateOf<FinanceOpeningLateTransfer>(query.isPending, query.data)
  return <section aria-labelledby="finance-opening-late-transfer-heading" data-testid="finance-opening-late-transfer">
    <h2 id="finance-opening-late-transfer-heading">{T.heading}</h2>
    <p className={styles.muted}>{T.intro}</p>
    {state.kind === 'ready'
      ? <LastDay data={state.data} changed={() => void query.refetch()} />
      : <StateBlock state={state} subject={T.subject} onRetry={() => void query.refetch()} />}
  </section>
}

function LastDay({ data, changed }: { readonly data: FinanceOpeningLateTransfer; readonly changed: () => void }) {
  const [editing, setEditing] = useState(false)
  const [notice, setNotice] = useState<string | null>(null)
  return <section aria-label={T.current}>
    <p role="status">{notice}</p>
    <p>{T.current}: {formatDate(data.lastDay)}{data.version === '0' ? ` (${T.decidedDefault})` : null}</p>
    {data.versions.length === 0 ? <p>{T.empty}</p> : <table className={styles.table}>
      <caption>{T.history}</caption>
      <thead><tr><th scope="col">{T.version}</th><th scope="col">{T.value}</th><th scope="col">{T.who}</th><th scope="col">{T.when}</th><th scope="col">{T.reason}</th></tr></thead>
      <tbody>{data.versions.map((item) => <tr key={item.version}>
        <td>{item.version}</td><td>{formatDate(item.lastDay)}</td><td>{item.recordedBy}</td>
        <td><time dateTime={item.recordedAtUtc}>{instantText(item.recordedAtUtc)}</time></td><td>{item.reason}</td>
      </tr>)}</tbody>
    </table>}
    {editing
      ? <Editor data={data} finish={(message) => { setEditing(false); setNotice(message); if (message !== null) changed() }} />
      : <Button type="button" onClick={() => setEditing(true)}>{T.edit}</Button>}
  </section>
}

function Editor({ data, finish }: { readonly data: FinanceOpeningLateTransfer; readonly finish: (message: string | null) => void }) {
  const [value, setValue] = useState('')
  const [reason, setReason] = useState('')
  const [frozen, setFrozen] = useState<RecordFinanceOpeningLateTransferBody | null>(null)
  const attempt = useCommandAttempt<true>()
  const boundary = useAuthBoundary()
  const busy = attempt.status.kind === 'busy'
  const day = isLastDay(value) ? value : null
  const valid = reason.trim().length > 0 && day !== null
  const submit = async (event: FormEvent) => {
    event.preventDefault()
    if (busy || (!valid && frozen === null)) return
    const payload = frozen ?? { expectedVersion: data.version, lastDay: day as string, reason: reason.trim() }
    const snapshot = boundary.capture()
    const result = await attempt.run(payload, (idempotencyKey) =>
      recordFinanceOpeningLateTransfer({ companyId: data.companyId, idempotencyKey }, payload))
    if (result.type === 'unknown') { setFrozen(payload); return }
    setFrozen(null)
    if (result.type === 'applied') { finish(result.replayed ? T.replay : T.saved); return }
    if (result.status === 401 || result.status === 403) boundary.report(result.status, snapshot)
    if (result.status === 409 && result.code === 'settings_company_policy_version_conflict') finish(T.conflict)
  }
  return <form className={styles.form} onSubmit={(event) => void submit(event)} aria-busy={busy}>
    <fieldset disabled={busy || frozen !== null}>
      <Field label={T.newValue}>{(control) =>
        <input {...control} type="date" required min={FINANCE_OPENING_LATE_TRANSFER_RANGE.minimum} max={FINANCE_OPENING_LATE_TRANSFER_RANGE.maximum}
          value={value} onChange={(event) => setValue(event.target.value)} />}</Field>
      <section aria-label={T.preview}>
        <h3>{T.preview}</h3>
        <p>{formatDate(data.lastDay)} → {day === null ? T.choose : formatDate(day)}</p>
        <p>{T.effect}</p>
      </section>
      <Field label={T.reason}>{(control) => <textarea {...control} required maxLength={4000} value={reason} onChange={(event) => setReason(event.target.value)} />}</Field>
    </fieldset>
    {attempt.status.kind === 'unknown' && <p role="alert">{T.unknown}</p>}
    <EditedAttemptNotice status={attempt.status} />
    {attempt.status.kind === 'refused' && <p role="alert">{T.refused}</p>}
    <Button type="submit" variant="primary" disabled={busy || (!valid && frozen === null)}>{busy ? T.pending : frozen !== null ? T.retry : T.save}</Button>
    <Button type="button" disabled={busy || frozen !== null} onClick={() => finish(null)}>{T.cancel}</Button>
  </form>
}
