import { useEffect, useRef, useState, type FormEvent } from 'react'
import { useQuery } from '@tanstack/react-query'
import { downloadDocument } from '../documents/api'
import { formatDecimalTextTr, parseAmountInput, positiveDifference } from '../finance/decimalText'
import { fetchExpenseItems } from '../finance/expensePaymentHttp'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome, type RemoteViewState } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { shortRef } from './accountingText'
import { fetchExpenseVatClaim, splitExpenseVat, type ExpenseVatAttempt, type ExpenseVatClaim, type ExpenseVatLine, type ExpenseVatPart } from './expenseVatApi'
import type { WaitingRetryOutcome } from './sourceVoucherApi'
import { EXPENSE_VAT_TEXT as T, waitingReasonLabel } from './sourceVoucherText'
import styles from './Accounting.module.css'

const NONE = 'none'
/** `rate` is empty until the accountant decides; `none` says that this line has no deductible VAT. */
interface Part { readonly rate: string; readonly amount: string }
type Form = Readonly<Record<number, readonly Part[]>>
// A remount must not replace an unresolved request with other content or another key.
const pending = new Map<string, ExpenseVatAttempt>()

/** The VAT parts of one line and what stays expense; null while the line is undecided or does not fit its receipt. */
function readLine(line: ExpenseVatLine, parts: readonly Part[]): { readonly vat: readonly ExpenseVatPart[]; readonly expense: string } | null {
  if (parts.length === 1 && parts[0].rate === NONE) return { vat: [], expense: line.amount }
  const vat: ExpenseVatPart[] = []; let expense = line.amount
  for (const part of parts) {
    const amount = parseAmountInput(part.amount)
    if (part.rate === '' || part.rate === NONE || !amount.ok || vat.some(other => other.vatRateCode === part.rate)) return null
    const rest = positiveDifference(expense, amount.wire); if (rest === null) return null
    expense = rest; vat.push({ vatRateCode: part.rate.slice(1), amount: amount.wire })
  }
  return new Set(vat.map(part => part.vatRateCode)).size === vat.length ? { vat, expense } : null
}
/** Further than the server's tolerance from its VAT of the whole line. Receipts with several rates are not compared. */
function unusualVat(line: ExpenseVatLine, vat: readonly ExpenseVatPart[], tolerance: string): string | null {
  const full = vat.length === 1 ? line.vatRates.find(rate => rate.code === vat[0].vatRateCode)?.fullVat : undefined
  if (full === undefined) return null
  const difference = positiveDifference(vat[0].amount, full) ?? positiveDifference(full, vat[0].amount)
  return difference !== null && positiveDifference(difference, tolerance) !== null ? full : null
}
const shown = (wire: string) => formatDecimalTextTr(wire) ?? wire

export function ExpenseVatPanel({ company, namespace, sourceDocumentId, onFrozenChange, onChanged }: {
  readonly company: string; readonly namespace: string; readonly sourceDocumentId: string
  readonly onFrozenChange: (value: boolean) => void; readonly onChanged: () => void
}) {
  const boundary = useAuthBoundary(); const slot = `${namespace}:${sourceDocumentId}`; const held = pending.get(slot) ?? null
  const [form, setForm] = useState<Form>({}); const [attempt, setAttempt] = useState<ExpenseVatAttempt | null>(held)
  const [outcome, setOutcome] = useState<WaitingRetryOutcome | null>(held === null ? null : { type: 'unknown' })
  const [sending, setSending] = useState(false); const [invalid, setInvalid] = useState(false); const [receiptFailed, setReceiptFailed] = useState(false)
  const inFlight = useRef(false); const mounted = useRef(true)
  const frozen = sending || outcome?.type === 'unknown'
  useEffect(() => { onFrozenChange(frozen) }, [frozen, onFrozenChange])
  useEffect(() => { mounted.current = true; return () => { mounted.current = false; onFrozenChange(false) } }, [onFrozenChange])
  const query = useQuery({ queryKey: [namespace, 'accounting-expense-vat', sourceDocumentId], enabled: outcome?.type !== 'drafted', retry: false,
    queryFn: async ({ signal }) => { const security = boundary.capture(); const answer = await fetchExpenseVatClaim(company, sourceDocumentId, signal)
      if (answer.type === 'http' && answer.status === 401) boundary.report(401, security)
      return answer } })
  const names = useQuery({ queryKey: [namespace, 'accounting-expense-vat-items'], retry: false, queryFn: async ({ signal }) => {
    const answer = await fetchExpenseItems(company, signal); return answer.type === 'ok-single' ? answer.data.items : null } })
  const state = (query.isPending ? { kind: 'initial-loading' } : classifyOutcome(query.data ?? { type: 'malformed' })) as RemoteViewState<ExpenseVatClaim>

  const send = async (next: ExpenseVatAttempt) => {
    if (inFlight.current) return
    const again = attempt?.key === next.key
    inFlight.current = true; pending.set(slot, next); setAttempt(next); setSending(true); setOutcome(null)
    try { const security = boundary.capture(); const answer = await splitExpenseVat(company, next)
      if (answer.type === 'refused' && answer.status === 401) boundary.report(401, security)
      // Losing the permission on a repeat does not tell whether the first request was stored.
      const resolved = again && answer.type === 'refused' && [401, 403].includes(answer.status) ? { type: 'unknown' as const } : answer
      if (resolved.type !== 'unknown') pending.delete(slot)
      if (mounted.current) { setOutcome(resolved)
        if (resolved.type === 'drafted' || resolved.type === 'refused' && [404, 409].includes(resolved.status)) onChanged() }
    } finally { inFlight.current = false; if (mounted.current) setSending(false) }
  }
  const submit = (event: FormEvent, claim: ExpenseVatClaim) => {
    event.preventDefault(); if (frozen || claim.lines.some(line => line.vatRates.length === 0)) return
    const lines = claim.lines.map(line => ({ lineNo: line.lineNo, read: readLine(line, form[line.lineNo] ?? [{ rate: '', amount: '' }]) }))
    if (lines.some(line => line.read === null)) { setInvalid(true); return }
    setInvalid(false)
    void send({ sourceDocumentId, key: crypto.randomUUID(), lines: lines.map(line => ({ lineNo: line.lineNo, vat: line.read!.vat })) })
  }
  const openReceipt = async (id: string) => {
    setReceiptFailed(false); const answer = await downloadDocument(id, company)
    if (answer.type !== 'ok') { if (mounted.current) setReceiptFailed(true); return }
    const url = URL.createObjectURL(answer.blob); const anchor = document.createElement('a')
    anchor.href = url; anchor.download = T.receiptFile(shortRef(id)); anchor.rel = 'noopener'
    document.body.append(anchor); anchor.click(); anchor.remove(); setTimeout(() => URL.revokeObjectURL(url), 0)
  }

  return <section aria-labelledby="expense-vat-title"><h3 id="expense-vat-title">{T.title}</h3><p>{T.intro}</p>
    {outcome?.type === 'drafted' ? <p role="status">{T.drafted}</p> : null}
    {outcome?.type === 'waiting' ? <p role="alert">{T.waiting} {waitingReasonLabel(outcome.reasonCode)}</p> : null}
    {outcome?.type === 'refused' ? <p role="alert">{T.refused[outcome.status] ?? T.refusedOther}</p> : null}
    {outcome?.type === 'unknown' ? <div role="alert"><p>{T.unknown}</p><button type="button" disabled={sending || attempt === null}
      onClick={() => attempt !== null && void send(attempt)}>{T.resend}</button></div> : null}
    {outcome?.type === 'drafted' ? null : state.kind !== 'ready' ? <StateBlock state={state} subject={T.subject} onRetry={() => void query.refetch()} />
      : <form onSubmit={event => submit(event, state.data)}><p>{T.total}: {shown(state.data.amount)} TL · {state.data.documentDate}</p>
        {state.data.lines.map(line => {
          const parts = form[line.lineNo] ?? [{ rate: '', amount: '' }]; const read = readLine(line, parts); const usual = read === null ? null : unusualVat(line, read.vat, state.data.vatWarningTolerance)
          const change = (next: readonly Part[]) => { setForm(current => ({ ...current, [line.lineNo]: next })); setInvalid(false) }
          const receipt = line.receiptDocumentId; const item = names.data?.find(entry => entry.id.toLowerCase() === line.expenseItemId.toLowerCase())
          return <fieldset key={line.lineNo} disabled={frozen}><legend>{T.line(line.lineNo, item?.displayName ?? item?.code ?? shortRef(line.expenseItemId))}</legend>
            <p>{line.spentOn} · {shown(line.amount)} TL {T.gross}</p>
            {line.hasDepartment ? null : <p role="note">{T.noDepartment}</p>}
            {receipt === null ? <p>{T.noReceipt}</p> : <button type="button" onClick={() => void openReceipt(receipt)}>{T.openReceipt}</button>}
            {line.vatRates.length === 0 ? <p role="note">{T.noRates}</p> : null}
            {parts.map((part, index) => <div key={index} className={styles.form}>
              <label className={styles.control}>{T.rate}<select value={part.rate} onChange={event => { const rate = event.target.value
                change(rate === NONE ? [{ rate, amount: '' }] : parts.map((old, at) => at === index ? { ...old, rate } : old)) }}>
                <option value="">{T.choose}</option><option value={NONE}>{T.none}</option>
                {/* The prefix keeps a rate whose code is the word "none" apart from the choice above. */}
                {line.vatRates.map(rate => <option key={rate.code} value={`=${rate.code}`}>{rate.name}</option>)}</select></label>
              {part.rate === '' || part.rate === NONE ? null : <label className={styles.control}>{T.amount}<input inputMode="decimal" value={part.amount}
                onChange={event => change(parts.map((old, at) => at === index ? { ...old, amount: event.target.value } : old))} /></label>}
              {parts.length > 1 ? <button type="button" onClick={() => change(parts.filter((_, at) => at !== index))}>{T.removeRate}</button> : null}</div>)}
            {parts.length < line.vatRates.length && parts.every(part => part.rate !== '' && part.rate !== NONE)
              ? <button type="button" onClick={() => change([...parts, { rate: '', amount: '' }])}>{T.addRate}</button> : null}
            <p>{read === null ? T.undecided : `${T.expense}: ${shown(read.expense)} TL`}</p>{usual === null ? null : <p role="alert">{T.unusualVat(shown(usual))}</p>}</fieldset> })}
        {invalid ? <p role="alert" className={styles.error}>{T.invalid}</p> : null}{receiptFailed ? <p role="alert">{T.receiptFailed}</p> : null}
        <p role="note">{T.finalNote}</p><button type="submit" disabled={frozen || state.data.lines.some(line => line.vatRates.length === 0)}>{sending ? T.sending : T.submit}</button></form>}
  </section>
}
