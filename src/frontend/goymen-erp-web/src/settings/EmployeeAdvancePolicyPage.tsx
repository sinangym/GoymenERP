import { EditedAttemptNotice } from './EditedAttemptNotice'
import { useState, type FormEvent } from 'react'
import { Button } from '../ui/Button'
import { Field } from '../ui/Field'
import { StateBlock } from '../shell/StateBlock'
import { useShellState } from '../shell/shellContext'
import { contextKey, contextKeyString, hasCapability } from '../shell/shellState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { SETTINGS_CAPABILITY } from './capabilities'
import { Frame, stateOf, useBoundaryRead } from './SalesPolicyParts'
import { useCommandAttempt } from './useCommandAttempt'
import { fetchAdvancePolicy, recordAdvancePolicy } from './employeeAdvancePolicyApi'
import { ADVANCE_MAX_OPEN_DAYS, isAdvanceAmount, type AdvancePolicy, type RecordAdvancePolicyBody } from './employeeAdvancePolicyContract'
import { ADVANCE_POLICY_TEXT as T } from './employeeAdvancePolicyText'
import styles from './settings.module.css'

/** İP-15 3b-1 (S28.2): Ayarlar > Çalışan avansı. Values come only from recorded versions; nothing is preselected. */
export function EmployeeAdvancePolicyPage() {
  const shell = useShellState()
  const key = contextKey(shell)
  const namespace = key === null ? null : contextKeyString(key)
  return <Screen key={`${namespace}::${shell.routeEntryGeneration}`} namespace={namespace} />
}

function Screen({ namespace }: { readonly namespace: string | null }) {
  const shell = useShellState()
  const company = shell.activeContext?.companyId ?? null
  const single = shell.activeContext?.scopeMode === 'single' && company !== null
  const ready = namespace !== null && single && hasCapability(shell, SETTINGS_CAPABILITY.employeeAdvancePolicy)
  const query = useBoundaryRead([namespace, shell.routeEntryGeneration, 'employee-advance'], ready, (signal) => fetchAdvancePolicy(company ?? '', signal))
  const state = stateOf<AdvancePolicy>(query.isPending, query.data)
  const content = !single ? <StateBlock state={{ kind: 'no-authorized-company' }} subject={T.subject} /> : !ready ? <StateBlock state={{ kind: 'not-found' }} subject={T.subject} />
    : state.kind === 'ready' ? <Policy data={state.data} changed={() => void query.refetch()} /> : <StateBlock state={state} subject={T.subject} onRetry={() => void query.refetch()} />
  return <Frame title={T.title} intro={T.intro}>{content}</Frame>
}

const currencyLabel = (data: AdvancePolicy, id: string) => data.currencies.find((item) => item.currencyId.toLowerCase() === id.toLowerCase())?.code ?? T.unknownCurrency

function Policy({ data, changed }: { readonly data: AdvancePolicy; readonly changed: () => void }) {
  const [editing, setEditing] = useState(false)
  const [notice, setNotice] = useState<string | null>(null)
  return <section><p role="status">{notice}</p>
    {data.version === '0' || data.currencyId === null ? <p>{T.missing}</p>
      : <dl><dt>{T.currency}</dt><dd>{currencyLabel(data, data.currencyId)}</dd><dt>{T.limit}</dt><dd>{data.limit}</dd><dt>{T.openDays}</dt><dd>{data.openDays} {T.days}</dd></dl>}
    {data.history.length > 0 && <table className={styles.table}><caption>{T.history}</caption><thead><tr><th scope="col">{T.version}</th><th scope="col">{T.currency}</th><th scope="col">{T.limit}</th><th scope="col">{T.openDays}</th><th scope="col">{T.who}</th><th scope="col">{T.when}</th><th scope="col">{T.reason}</th></tr></thead>
      <tbody>{data.history.map((item) => <tr key={item.version}><td>{item.version}</td><td>{currencyLabel(data, item.currencyId)}</td><td>{item.limit}</td><td>{item.openDays} {T.days}</td><td>{item.recordedBy}</td><td>{item.recordedAtUtc}</td><td>{item.reason}</td></tr>)}</tbody></table>}
    {editing ? <Editor data={data} finish={(message) => { setEditing(false); setNotice(message); if (message !== null) changed() }} /> : <Button type="button" onClick={() => setEditing(true)}>{T.edit}</Button>}
  </section>
}

function Editor({ data, finish }: { readonly data: AdvancePolicy; readonly finish: (message: string | null) => void }) {
  const [currency, setCurrency] = useState('')
  const [limit, setLimit] = useState('')
  const [days, setDays] = useState('')
  const [reason, setReason] = useState('')
  const [frozen, setFrozen] = useState<RecordAdvancePolicyBody | null>(null)
  const [invalid, setInvalid] = useState(false)
  const attempt = useCommandAttempt<true>()
  const boundary = useAuthBoundary()
  const busy = attempt.status.kind === 'busy'
  const validDays = /^[1-9]\d{0,2}$/.test(days) && Number(days) <= ADVANCE_MAX_OPEN_DAYS
  const valid = reason.trim().length > 0 && data.currencies.some((item) => item.currencyId === currency) && isAdvanceAmount(limit) && validDays
  const submit = async (event: FormEvent) => {
    event.preventDefault()
    if (busy || (!valid && frozen === null)) return
    const payload = frozen ?? { expectedVersion: data.version, currencyId: currency, limit, openDays: Number(days), reason: reason.trim() }
    const snapshot = boundary.capture()
    setInvalid(false)
    const result = await attempt.run(payload, (idempotencyKey) => recordAdvancePolicy({ companyId: data.companyId, idempotencyKey }, payload))
    if (result.type === 'unknown') { setFrozen(payload); return }
    setFrozen(null)
    if (result.type === 'applied') { finish(result.replayed ? T.replay : T.saved); return }
    if (result.status === 401 || result.status === 403) boundary.report(result.status, snapshot)
    if (result.status === 400) setInvalid(true)
    if (result.status === 409 && result.code === 'settings_company_policy_version_conflict') finish(T.conflict)
  }
  return <form className={styles.form} onSubmit={(event) => void submit(event)} aria-busy={busy}><fieldset disabled={busy || frozen !== null}>
    <Field label={T.currency}>{(control) => <select {...control} required value={currency} onChange={(event) => setCurrency(event.target.value)}><option value="">{T.choose}</option>
      {data.currencies.map((item) => <option key={item.currencyId} value={item.currencyId}>{item.code} — {item.displayLabel}</option>)}</select>}</Field>
    <Field label={T.limit} help={T.limitHint}>{(control) => <input {...control} required inputMode="decimal" value={limit} onChange={(event) => setLimit(event.target.value.trim())} />}</Field>
    <Field label={T.openDays} help={T.daysHint}>{(control) => <input {...control} required inputMode="numeric" value={days} onChange={(event) => setDays(event.target.value.trim())} />}</Field>
    <section aria-label={T.preview}><h3>{T.preview}</h3><p>{valid ? `${currencyLabel(data, currency)} ${limit} · ${days} ${T.days}` : T.choose}</p><p>{T.effect}</p></section>
    <Field label={T.reason}>{(control) => <textarea {...control} required maxLength={4000} value={reason} onChange={(event) => setReason(event.target.value)} />}</Field>
    </fieldset>{attempt.status.kind === 'unknown' && <p role="alert">{T.unknown}</p>}<EditedAttemptNotice status={attempt.status} />
    {invalid ? <p role="alert">{T.invalid}</p> : attempt.status.kind === 'refused' && <p role="alert">{T.refused}</p>}
    <Button type="submit" variant="primary" disabled={busy || (!valid && frozen === null)}>{busy ? T.pending : frozen !== null ? T.retry : T.save}</Button><Button type="button" disabled={busy || frozen !== null} onClick={() => finish(null)}>{T.cancel}</Button>
  </form>
}
