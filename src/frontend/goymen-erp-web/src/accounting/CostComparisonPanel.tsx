import { useEffect, useRef, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { amountInputFromWire, formatDecimalTextTr, parseNonNegativeAmountInput } from '../finance/decimalText'
import { UnresolvedExitGuard } from '../product/UnresolvedExitGuard'
import { StateBlock } from '../shell/StateBlock'
import { useShellDispatch } from '../shell/shellContext'
import { classifyOutcome, type RemoteViewState } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { DataTable, type DataTableColumn } from '../ui/DataTable'
import { Field } from '../ui/Field'
import { shortRef } from './accountingText'
import { formatInstant } from '../work/workText'
import styles from './Accounting.module.css'
import { COST_ROLES, REASON_KINDS, fetchCostComparison, sendCostComparison, type CostAct, type CostAttempt, type CostComparison, type CostNote, type CostOutcome, type CostRole, type CostRow } from './costComparisonApi'
import { COST_COMPARISON_TEXT as T } from './costComparisonText'

interface Reason { readonly id: string; readonly kind: string; readonly amount: string; readonly text: string }
type Form = Readonly<Record<CostRole, { readonly amount: string; readonly reasons: readonly Reason[] }>>
const DIRTY_SCOPE = 'accounting.cost-comparison'
const signed = (wire: string) => wire.startsWith('-') ? `-${formatDecimalTextTr(wire.slice(1)) ?? wire.slice(1)}` : formatDecimalTextTr(wire) ?? wire
const typed = (wire: string) => wire.startsWith('-') ? `-${amountInputFromWire(wire.slice(1))}` : amountInputFromWire(wire)
/** A Mikro balance can be negative; the digits follow the finance input rule and stay text. */
function readAmount(input: string): string | null {
  const text = input.trim(); const minus = text.startsWith('-'); const amount = parseNonNegativeAmountInput(minus ? text.slice(1) : text)
  return amount.ok && /^[0-9]{1,15}(\.[0-9]{1,2})?$/.test(amount.wire) ? `${minus ? '-' : ''}${amount.wire}` : null
}
const badReason = (reason: Reason) => { const amount = readAmount(reason.amount); return amount === null || /^-?0+(\.0+)?$/.test(amount) || reason.text.trim() === '' }
const noteText = (note: CostNote) => `${note.count === null ? '' : `${note.count} `}${Object.hasOwn(T.noteText, note.code) ? T.noteText[note.code] : note.code}${note.amount === null ? '' : ` (${signed(note.amount)} TL)`}`
const formOf = (view: CostComparison) => Object.fromEntries(view.rows.map(row => [row.role, { amount: row.mikro === null ? '' : typed(row.mikro),
  reasons: row.reasons.map(reason => ({ id: crypto.randomUUID(), kind: reason.kind, amount: typed(reason.amount), text: reason.text })) }])) as unknown as Form

const COLUMNS: readonly DataTableColumn<CostRow>[] = [
  { key: 'account', header: T.account, cell: row => T.accounts[row.role], pin: 'start' },
  { key: 'erp', header: T.erp, cell: row => row.erp === null ? T.none : signed(row.erp), align: 'end' },
  { key: 'mikro', header: T.mikro, cell: row => row.mikro === null ? T.notEntered : signed(row.mikro), align: 'end' },
  { key: 'difference', header: T.difference, cell: row => row.difference === null ? T.none : signed(row.difference), align: 'end' },
  { key: 'explained', header: T.explained, cell: row => signed(row.explained), align: 'end' },
  { key: 'unexplained', header: T.unexplained, cell: row => row.unexplained === null ? T.none : signed(row.unexplained), align: 'end' },
  { key: 'state', header: T.state, cell: row => T.states[row.state] },
  { key: 'notes', header: T.notes, cell: row => [...row.notes.map(noteText), ...row.reasons.map(reason => `${T.reasonKinds[reason.kind]}: ${signed(reason.amount)} TL, ${reason.text}`)].join(' ') || T.none },
]

/** YOL-D258. The figures and every difference come from the server; this screen calculates none. */
export function CostComparisonPanel({ company, actor, namespace, canEnter, canControl }: { readonly company: string; readonly actor: string; readonly namespace: string
  readonly canEnter: boolean; readonly canControl: boolean }) {
  const [from, setFrom] = useState(''); const [to, setTo] = useState(''); const [range, setRange] = useState<{ readonly from: string; readonly to: string } | null>(null)
  const [form, setForm] = useState<Form | null>(null); const [invalid, setInvalid] = useState(false); const [note, setNote] = useState('')
  const [attempt, setAttempt] = useState<CostAttempt | null>(null); const [outcome, setOutcome] = useState<CostOutcome | null>(null); const [sending, setSending] = useState(false)
  const boundary = useAuthBoundary(); const inFlight = useRef(false); const mounted = useRef(true)
  useEffect(() => { mounted.current = true; return () => { mounted.current = false } }, [])
  const unresolved = form !== null || outcome?.type === 'unknown'; const frozen = sending || outcome?.type === 'unknown'
  const query = useQuery({ queryKey: [namespace, 'accounting-cost-comparison', range?.from, range?.to], enabled: range !== null, queryFn: async ({ signal }) => {
    const security = boundary.capture(); const answer = await fetchCostComparison(company, range!.from, range!.to, signal)
    if (answer.type === 'http' && (answer.status === 401 || answer.status === 403)) boundary.report(answer.status, security)
    return answer
  } })
  const state = (query.isPending ? { kind: 'initial-loading' } : classifyOutcome(query.data ?? { type: 'malformed' })) as RemoteViewState<CostComparison>
  const send = async (next: CostAttempt, retry = false) => {
    if (inFlight.current || outcome?.type === 'unknown' && !retry) return
    inFlight.current = true; setSending(true); setAttempt(next); setOutcome(null)
    try {
      const security = boundary.capture(); const answer = await sendCostComparison(company, next)
      if (answer.type === 'refused' && (answer.status === 401 || answer.status === 403)) boundary.report(answer.status, security)
      if (!mounted.current) return
      setOutcome(answer)
      // A refused entry keeps what was typed; only a stored one closes the form.
      if (answer.type === 'applied') { setForm(null); setNote('') }
      if (answer.type !== 'unknown') void query.refetch()
    } finally { inFlight.current = false; if (mounted.current) setSending(false) }
  }
  const save = (view: CostComparison) => {
    if (form === null) return
    const wrong = COST_ROLES.some(role => form[role].amount.trim() !== '' && readAmount(form[role].amount) === null || form[role].reasons.some(badReason))
    setInvalid(wrong); if (wrong) return
    void send({ key: crypto.randomUUID(), command: 'entry', body: { fromMonth: view.fromMonth, toMonth: view.toMonth, expectedSequence: view.sequence, note: null,
      lines: COST_ROLES.map(role => ({ role, amount: form[role].amount.trim() === '' ? null : readAmount(form[role].amount),
        reasons: form[role].amount.trim() === '' ? [] : form[role].reasons.map(reason => ({ kind: reason.kind, amount: readAmount(reason.amount), text: reason.text.trim() })) })) } })
  }
  const wrongRange = from !== '' && to !== '' && to < from
  const now = new Date(); const thisMonth = `${now.getFullYear()}-${String(now.getMonth() + 1).padStart(2, '0')}-01`
  return <section aria-labelledby="cost-comparison-title"><h2 id="cost-comparison-title">{T.title}</h2><p>{T.note}</p>
    <div className={styles.form}>
      <Field label={T.from}>{control => <input {...control} type="month" value={from} disabled={unresolved} onChange={event => { setFrom(event.target.value); if (to === '') setTo(event.target.value) }} />}</Field>
      <Field label={T.to} error={wrongRange ? T.range : undefined}>{control => <input {...control} type="month" value={to} disabled={unresolved} onChange={event => setTo(event.target.value)} />}</Field>
      <button type="button" disabled={unresolved || from === '' || to === '' || wrongRange} onClick={() => { setOutcome(null)
        if (range?.from === `${from}-01` && range.to === `${to}-01`) void query.refetch(); else setRange({ from: `${from}-01`, to: `${to}-01` }) }}>{range === null ? T.show : T.refresh}</button></div>
    {range === null ? null : state.kind !== 'ready' ? <StateBlock state={state} subject={T.subject} onRetry={() => void query.refetch()} /> : <>
      <DataTable label={T.title} columns={COLUMNS} rows={state.data.rows} rowKey={row => row.role} />
      <Act label={T.enteredBy} act={state.data.entered} /><Act label={T.controlledBy} act={state.data.controlled} />
      {state.data.toMonth >= thisMonth ? <p role="note">{T.notOver}</p> : <>
        {canEnter && form === null ? <button type="button" disabled={frozen} onClick={() => { setInvalid(false); setOutcome(null); setForm(formOf(state.data)) }}>{T.entry}</button> : null}
        {form === null ? null : <fieldset disabled={frozen}><legend>{T.entry}</legend><p>{T.entryNote}</p>
          {COST_ROLES.map(role => <Entry key={role} role={role} value={form[role]} invalid={invalid} onChange={value => setForm({ ...form, [role]: value })} />)}
          <button type="button" onClick={() => save(state.data)}>{T.save}</button> <button type="button" onClick={() => { setForm(null); setOutcome(null) }}>{T.cancel}</button></fieldset>}
        {!canControl || form !== null || state.data.entered === null || state.data.controlled !== null ? null
          : state.data.entered.actorUserId.toLowerCase() === actor.toLowerCase() ? <p>{T.own}</p> : <div className={styles.form}>
            <Field label={T.controlNote}>{control => <input {...control} value={note} maxLength={500} disabled={frozen} onChange={event => setNote(event.target.value)} />}</Field>
            <button type="button" disabled={frozen} onClick={() => void send({ key: crypto.randomUUID(), command: 'control', body: { fromMonth: state.data.fromMonth, toMonth: state.data.toMonth,
              expectedSequence: state.data.sequence, erpFingerprint: state.data.erpFingerprint, note: note.trim() === '' ? null : note.trim() } })}>{T.control}</button></div>}</>}</>}
    {outcome?.type === 'unknown' ? <div role="alert"><p>{T.unknown}</p><button type="button" disabled={sending || attempt === null} onClick={() => attempt !== null && void send(attempt, true)}>{T.retry}</button></div> : null}
    {outcome?.type === 'refused' ? <p role="alert">{Object.hasOwn(T.codes, outcome.code) ? T.codes[outcome.code] : T.refused} ({outcome.status})</p> : null}
    {outcome?.type === 'applied' ? <p role="status">{T.done}</p> : null}
    {unresolved ? <Unsaved /> : null}
  </section>
}

/** While it is on the screen, a company switch and a way out both ask first. */
function Unsaved() {
  const dispatch = useShellDispatch()
  useEffect(() => { dispatch({ type: 'DIRTY_SET', scope: DIRTY_SCOPE }); return () => dispatch({ type: 'DIRTY_CLEAR', scope: DIRTY_SCOPE }) }, [dispatch])
  return <UnresolvedExitGuard active title={T.unsavedTitle} detail={T.unsavedDetail} stayLabel={T.stay} leaveLabel={T.leave} />
}

function Act({ label, act }: { readonly label: string; readonly act: CostAct | null }) {
  return act === null ? null : <p>{label}: <span className={styles.mono} title={act.actorUserId}>{shortRef(act.actorUserId)}</span> · {formatInstant(act.atUtc)}{act.note === null ? '' : ` · ${act.note}`}</p>
}

function Entry({ role, value, invalid, onChange }: { readonly role: CostRole; readonly value: Form[CostRole]; readonly invalid: boolean; readonly onChange: (value: Form[CostRole]) => void }) {
  const change = (id: string, patch: Partial<Reason>) => onChange({ ...value, reasons: value.reasons.map(reason => reason.id === id ? { ...reason, ...patch } : reason) })
  return <div><Field label={T.amount(role)} error={invalid && value.amount.trim() !== '' && readAmount(value.amount) === null ? T.invalidAmount : undefined}>
    {control => <input {...control} inputMode="decimal" value={value.amount} onChange={event => onChange({ ...value, amount: event.target.value })} />}</Field>
    {value.reasons.map(reason => <div key={reason.id} className={styles.form}>
      <Field label={T.reasonKind}>{control => <select {...control} value={reason.kind} onChange={event => change(reason.id, { kind: event.target.value })}>
        {REASON_KINDS.map(kind => <option key={kind} value={kind}>{T.reasonKinds[kind]}</option>)}</select>}</Field>
      <Field label={T.reasonAmount} error={invalid && badReason(reason) ? T.invalidReason : undefined}>{control => <input {...control} inputMode="decimal" value={reason.amount} onChange={event => change(reason.id, { amount: event.target.value })} />}</Field>
      <Field label={T.reasonText}>{control => <input {...control} value={reason.text} maxLength={500} onChange={event => change(reason.id, { text: event.target.value })} />}</Field>
      <button type="button" onClick={() => onChange({ ...value, reasons: value.reasons.filter(other => other.id !== reason.id) })}>{T.removeReason}</button></div>)}
    {value.amount.trim() === '' || value.reasons.length >= 10 ? null : <button type="button" onClick={() => onChange({ ...value, reasons: [...value.reasons, { id: crypto.randomUUID(), kind: REASON_KINDS[0], amount: '', text: '' }] })}>{T.addReason(role)}</button>}</div>
}
