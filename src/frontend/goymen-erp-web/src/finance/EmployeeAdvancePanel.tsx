/**
 * İP-15 3b-2 — Finans > Masraf beyanları > İş avansları (S28.1–S28.4, S34; FNS-D142). Drafts, the approver's check (missing
 * policy, limit figures, overdue warning), approval, cash payment / refund with another person's decision, and the
 * claim's offset and cash payment (`ClaimSettlement`). The server decides every rule; the screen shows its answer.
 * FNS-D258: an advance is paid from / refunded into a cash or a bank account; a bank movement's number is entered and confirmed
 * (by another person) on the bank numbers screen against the movement id shown here, before it is recorded.
 */
import { useState, type FormEvent, type ReactNode } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Button } from '../ui/Button'
import { Field } from '../ui/Field'
import { StateBlock } from '../shell/StateBlock'
import { stateOf } from '../settings/SalesPolicyParts'
import { useCommandAttempt } from '../settings/useCommandAttempt'
import type { CommandOutcome } from '../settings/discountLimitApi'
import styles from '../settings/settings.module.css'
import { fetchCashAccounts } from './expensePaymentHttp'
import { fetchCreditBanks } from './creditMovementApi'
import {
  approveAdvance, decideClaimPayment, decideMovement, fetchAdvances, fetchClaimPayments, fetchApprovalCheck, fetchMovements, offsetClaim, offsetClaimWithReceivable, recordClaimPayment, recordMovement,
  saveAdvance, withdrawAdvance, cancelAdvance,
} from './employeeAdvanceApi'
import { isLivePayment, isPositiveAmount, type Advance, type AdvanceMovement, type AdvancePurpose, type ClaimPayment } from './employeeAdvanceContract'
import { ADVANCE_TEXT as T } from './employeeAdvanceText'

interface Choice { readonly id: string; readonly code: string; readonly name: string }

const today = () => new Date().toISOString().slice(0, 10)

/**
 * What the signed-in user may do here, from the shell's capability answer (the server's authority). `manage` prepares drafts,
 * offsets and records cash; `approve` approves another person's advance; `payApprove` decides recorded cash movements and
 * claim payments. The server still refuses anything else.
 */
export interface AdvanceAuthority { readonly manage: boolean; readonly approve: boolean; readonly payApprove: boolean }

const ALL: AdvanceAuthority = { manage: true, approve: true, payApprove: true }

/** One command button/form: the same key is kept for a retry after an unknown answer; the outcome is said in words. */
function Action({ label, disabled, children, run, done }: {
  readonly label: string
  readonly disabled?: boolean
  readonly children?: ReactNode
  readonly run: (key: string) => Promise<CommandOutcome<true>>
  readonly done: () => void
}) {
  const attempt = useCommandAttempt<true>()
  const [message, setMessage] = useState<string | null>(null)
  const [frozen, setFrozen] = useState(false)
  const busy = attempt.status.kind === 'busy'
  const submit = async (event: FormEvent) => {
    event.preventDefault()
    if (busy) return
    const result = await attempt.run({ label }, run)
    if (result.type === 'unknown') { setFrozen(true); setMessage(T.unknown); return }
    setFrozen(false)
    if (result.type === 'applied') { setMessage(result.replayed ? T.replay : T.saved); done(); return }
    setMessage(result.status === 409 && result.code === null ? T.conflict : T.refused(result.code))
    if (result.status === 409) done()
  }
  return <form className={styles.form} onSubmit={(event) => void submit(event)} aria-busy={busy}>
    <fieldset disabled={busy || frozen}>{children}</fieldset>
    {message !== null && <p role="status">{message}</p>}
    <Button type="submit" disabled={busy || (disabled ?? false)}>{busy ? T.pending : frozen ? T.retry : label}</Button>
  </form>
}

export function EmployeeAdvancePanel({ companyId, scope, employees, currencies, can = ALL }: {
  readonly companyId: string
  readonly scope: readonly unknown[]
  readonly employees: readonly Choice[]
  readonly currencies: readonly Choice[]
  readonly can?: AdvanceAuthority
}) {
  const client = useQueryClient()
  const advances = useQuery({ queryKey: [...scope, 'employee-advances'], queryFn: ({ signal }) => fetchAdvances(companyId, signal) })
  const movements = useQuery({ queryKey: [...scope, 'employee-advance-movements'], queryFn: ({ signal }) => fetchMovements(companyId, signal) })
  const cash = useQuery({ queryKey: [...scope, 'employee-advance-cash'], queryFn: ({ signal }) => fetchCashAccounts(companyId, signal) })
  const banks = useQuery({ queryKey: [...scope, 'employee-advance-banks'], queryFn: ({ signal }) => fetchCreditBanks(companyId, signal) })
  const refresh = () => { void client.invalidateQueries({ queryKey: [...scope] }) }
  const state = stateOf(advances.isPending, advances.data)
  const name = (id: string) => employees.find((item) => item.id === id)?.name ?? id
  const code = (id: string) => currencies.find((item) => item.id === id)?.code ?? ''
  const cashAccounts = cash.data?.type === 'ok-single' ? cash.data.data.items.filter((item) => item.isActive && !item.passivationPending) : []
  const moves = movements.data?.type === 'ok-single' ? movements.data.data : []
  // inceleme: only active accounts the bank account card marks money-movement eligible (the server checks again).
  const bankAccounts = banks.data?.type === 'ok-single'
    ? banks.data.data.items.filter((item) => item.account.isActive && item.card.moneyEligibility === 'Eligible')
        .map((item) => ({ id: item.account.id, displayName: item.account.displayName, currencyId: item.account.currencyId }))
    : []
  const bankState = stateOf(banks.isPending, banks.data)
  return <section aria-label={T.title}>
    <h2>{T.title}</h2>
    <p>{T.bankIntro}</p>
    {can.manage && <NewAdvance companyId={companyId} employees={employees} currencies={currencies} done={refresh} />}
    {state.kind !== 'ready' ? <StateBlock state={state} subject={T.subject} onRetry={() => void advances.refetch()} />
      : state.data.length === 0 ? <p>{T.empty}</p>
      : <ul>{state.data.map(({ advance, overdueDays, stage, offsetTotal, refundTotal, pendingRefundTotal }) => <li key={advance.id}>
          <p>
            <strong>{name(advance.employeeId)}</strong> · {T.amount}: {advance.amount} {code(advance.currencyId)} · {T.remaining}: {advance.remaining}
            {' '}· {advance.receivableSource === null ? T.purposes[advance.purpose] : T.receivableFrom[advance.receivableSource.kind]}
            {' '}· {T.status}: {T.stages[stage]}{advance.dueOn !== null && <> · {T.due}: {advance.dueOn}</>}
            {' '}· {T.offsetTotal}: {offsetTotal} · {T.refundTotal}: {refundTotal}
            {Number(pendingRefundTotal) > 0 && <> · {T.pendingRefundTotal}: {pendingRefundTotal}</>}
            {overdueDays !== null && <strong role="note"> · {T.overdue(overdueDays)}</strong>}
            {advance.cancellation !== null && <> · {T.cancelledBy(advance.cancellation.by, advance.cancellation.reason)}</>}
          </p>
          {advance.status === 'Draft' && <DraftActions companyId={companyId} advance={advance} can={can} done={refresh} />}
          {advance.status === 'Approved' && <MoneyActions can={can} key={`${advance.id}:${advance.version}`} companyId={companyId} advance={advance} cash={cashAccounts} banks={bankAccounts}
            movements={moves.filter((item) => item.advanceId === advance.id)} done={refresh}
            bankList={bankState.kind === 'ready' ? null : <StateBlock state={bankState} subject={T.bankAccountsSubject} onRetry={() => void banks.refetch()} />} />}
          {advance.status === 'Approved' && stage === 'AwaitingPayment' && advance.receivableSource === null && can.approve
            && <CancelAction key={`cancel:${advance.id}:${advance.version}`} companyId={companyId} advance={advance} done={refresh} />}
        </li>)}</ul>}
  </section>
}

function NewAdvance({ companyId, employees, currencies, done }: {
  readonly companyId: string; readonly employees: readonly Choice[]; readonly currencies: readonly Choice[]; readonly done: () => void
}) {
  const [employee, setEmployee] = useState('')
  const [currency, setCurrency] = useState('')
  const [amount, setAmount] = useState('')
  const [description, setDescription] = useState('')
  const [purpose, setPurpose] = useState<AdvancePurpose>('Business')
  const [id] = useState(() => crypto.randomUUID())
  const valid = employee !== '' && currency !== '' && isPositiveAmount(amount) && description.trim().length > 0
  return <details><summary>{T.newAdvance}</summary>
    <Action label={T.save} disabled={!valid} done={done} run={(key) => saveAdvance({ companyId, idempotencyKey: key },
      { advanceId: id, expectedVersion: null, employeeId: employee, currencyId: currency, amount, description: description.trim(), purpose })}>
      <Field label={T.employee}>{(control) => <select {...control} value={employee} onChange={(event) => setEmployee(event.target.value)}>
        <option value="">{T.choose}</option>{employees.map((item) => <option key={item.id} value={item.id}>{item.code} — {item.name}</option>)}</select>}</Field>
      <Field label={T.currency}>{(control) => <select {...control} value={currency} onChange={(event) => setCurrency(event.target.value)}>
        <option value="">{T.choose}</option>{currencies.map((item) => <option key={item.id} value={item.id}>{item.code}</option>)}</select>}</Field>
      <Field label={T.amount}>{(control) => <input {...control} inputMode="decimal" value={amount} onChange={(event) => setAmount(event.target.value.trim())} />}</Field>
      <Field label={T.description}>{(control) => <input {...control} value={description} maxLength={500} onChange={(event) => setDescription(event.target.value)} />}</Field>
      <Field label={T.purpose}>{(control) => <select {...control} value={purpose} onChange={(event) => setPurpose(event.target.value as AdvancePurpose)}>
        <option value="Business">{T.purposes.Business}</option><option value="Travel">{T.purposes.Travel}</option></select>}</Field>
    </Action>
  </details>
}

function DraftActions({ companyId, advance, can, done }: {
  readonly companyId: string; readonly advance: Advance; readonly can: AdvanceAuthority; readonly done: () => void
}) {
  const [reason, setReason] = useState('')
  const check = useQuery({ queryKey: ['employee-advance-check', companyId, advance.id, advance.version],
    queryFn: ({ signal }) => fetchApprovalCheck(companyId, advance.id, signal), enabled: can.approve })
  const data = check.data?.type === 'ok-single' ? check.data.data : null
  return <div aria-label={T.check}>
    {data !== null && <>
      {data.missingSettings.length > 0 && <p role="alert">{T.missing(data.missingSettings)}</p>}
      {data.policyCurrencyMismatch && <p role="alert">{T.mismatch}</p>}
      {data.limit !== null && <p>{T.limitLine(data.limit.openBalance, data.limit.amount, data.limit.limit)}</p>}
      {data.limitExceeded && data.limit !== null && <p role="alert">{T.limitExceeded(data.limit.excess)}</p>}
      {data.overdueDays !== null && <p role="note">{T.overdueWarning(data.overdueBalance, data.overdueDays)}</p>}
    </>}
    {can.approve && <Action label={T.approve} done={done} run={(key) => approveAdvance({ companyId, idempotencyKey: key },
      { advanceId: advance.id, expectedVersion: advance.version })} />}
    {can.manage && <Action label={T.withdraw} disabled={reason.trim().length === 0} done={done} run={(key) => withdrawAdvance(
      { companyId, idempotencyKey: key }, { advanceId: advance.id, expectedVersion: advance.version, reason: reason.trim() })}>
      <Field label={T.reason}>{(control) => <input {...control} value={reason} maxLength={1000} onChange={(event) => setReason(event.target.value)} />}</Field>
    </Action>}
  </div>
}

function MoneyActions({ companyId, advance, cash, banks, movements, can, done, bankList }: {
  readonly companyId: string; readonly can: AdvanceAuthority; readonly advance: Advance; readonly cash: readonly { id: string; displayName: string; currencyId: string }[]
  readonly banks: readonly { id: string; displayName: string; currencyId: string }[]
  /** inceleme: the bank list's loading / error / forbidden state, shown in place of the account choice. */
  readonly bankList: ReactNode
  readonly movements: readonly AdvanceMovement[]; readonly done: () => void
}) {
  const [source, setSource] = useState<'Cash' | 'Bank'>('Cash')
  const accounts = (source === 'Bank' ? banks : cash).filter((item) => item.currencyId === advance.currencyId)
  const [account, setAccount] = useState('')
  const [refundAmount, setRefundAmount] = useState('')
  const [day, setDay] = useState(today)
  // One id per form (kept for a retry after an unknown answer); a new advance version remounts the form.
  const [paymentId] = useState(() => crypto.randomUUID())
  const [refundId] = useState(() => crypto.randomUUID())
  // FNS-D249: a receivable's opening stands where a paid advance's payment does (no payment; refunded like a paid advance).
  // FNS-D284: a payment rejected with its money kept stays the live payment (no second payment; refund allowed).
  const live = movements.find(isLivePayment)
  // FNS-D284: after a payment rejected with its money kept, a refund (e.g. "para verilmedi") carries its reason.
  const [refundReason, setRefundReason] = useState('')
  const reasonNeeded = live?.moneyKept != null
  const record = (kind: 'Payment' | 'Refund', amount: string) => (key: string) => recordMovement({ companyId, idempotencyKey: key }, {
    movementId: kind === 'Payment' ? paymentId : refundId, advanceId: advance.id, expectedAdvanceVersion: advance.version, kind, sourceKind: source,
    treasuryAccountId: account, amount, occurredOn: day,
    ...(kind === 'Refund' && refundReason.trim().length > 0 ? { reason: refundReason.trim() } : {}) })
  const accountField = <>
    <Field label={T.source}>{(control) => <select {...control} value={source} onChange={(event) => { setSource(event.target.value as 'Cash' | 'Bank'); setAccount('') }}>
      <option value="Cash">{T.sources.Cash}</option><option value="Bank">{T.sources.Bank}</option></select>}</Field>
    {source === 'Bank' && <p role="note">{T.bankNumberFirst} <code>{live === undefined ? paymentId : refundId}</code></p>}
    {source === 'Bank' && bankList !== null ? bankList : <Field label={source === 'Bank' ? T.bankAccount : T.cashAccount}>{(control) => <select {...control} value={account} onChange={(event) => setAccount(event.target.value)}>
      <option value="">{T.choose}</option>{accounts.map((item) => <option key={item.id} value={item.id}>{item.displayName}</option>)}</select>}</Field>}
    <Field label={T.occurredOn}>{(control) => <input {...control} type="date" value={day} onChange={(event) => setDay(event.target.value)} />}</Field>
  </>
  return <div>
    {!can.manage ? null : live === undefined
      ? <Action label={`${T.pay} (${advance.amount})`} disabled={account === ''} done={done} run={record('Payment', advance.amount)}>{accountField}</Action>
      : (live.status === 'Approved' || live.moneyKept !== null) && advance.remaining !== '0'
        ? <Action label={T.refund} disabled={account === '' || !isPositiveAmount(refundAmount) || (reasonNeeded && refundReason.trim().length === 0)}
            done={done} run={record('Refund', refundAmount)}>
            <p role="note">{T.refundOnApprovalNote}</p>
            {accountField}
            <Field label={T.movementAmount}>{(control) => <input {...control} inputMode="decimal" value={refundAmount} onChange={(event) => setRefundAmount(event.target.value.trim())} />}</Field>
            <Field label={reasonNeeded ? T.refundReasonRequired : T.refundReason}>{(control) => <input {...control} value={refundReason} maxLength={1000}
              onChange={(event) => setRefundReason(event.target.value)} />}</Field>
          </Action>
        : null}
    {movements.length > 0 && <table className={styles.table}><caption>{T.movements}</caption><tbody>
      {movements.map((item) => <tr key={item.id}>
        <td>{T.movementKinds[item.kind]}</td><td>{item.amount}</td><td>{item.occurredOn}</td><td>{item.documentNumber}
          {item.bankReferenceNo !== null && <> · {T.bankNumber(item.bankReferenceNo, item.bankLineNo)}</>}</td>
        <td>{T.movementStatuses[item.status]}{item.accountingPending && <> · {T.accountingPending}</>}</td>
        <td>{item.status === 'Pending' && can.payApprove && <MovementDecision companyId={companyId} movement={item} done={done} />}
          {item.reversal !== null && <> {T.reversedBy(item.reversal.by, item.reversal.reason)}</>}
          {item.moneyKept !== null && <> {T.moneyKept(item.moneyKept.basis, item.moneyKept.on)}</>}
          {item.recordReason !== null && <> {T.recordReason(item.recordReason)}</>}</td>
      </tr>)}
    </tbody></table>}
  </div>
}

/** FNS-D252: a second person (never the preparer, a reviser or the employee) cancels an approved, unpaid advance with a reason. */
function CancelAction({ companyId, advance, done }: { readonly companyId: string; readonly advance: Advance; readonly done: () => void }) {
  const [reason, setReason] = useState('')
  return <Action label={T.cancel} disabled={reason.trim().length === 0} done={done} run={(key) => cancelAdvance(
    { companyId, idempotencyKey: key }, { advanceId: advance.id, expectedVersion: advance.version, reason: reason.trim() })}>
    <p role="note">{T.cancelNote}</p>
    <Field label={T.cancelReason}>{(control) => <input {...control} value={reason} maxLength={1000} onChange={(event) => setReason(event.target.value)} />}</Field>
  </Action>
}

function MovementDecision({ companyId, movement, done }: {
  readonly companyId: string; readonly movement: AdvanceMovement | ClaimPayment; readonly done: () => void
}) {
  const [reason, setReason] = useState('')
  const decide = 'claimId' in movement ? decideClaimPayment : decideMovement
  return <>
    {/* kural FNS-D282 (3): who may not decide is said before anyone tries; the server decides. */}
    {!('claimId' in movement) && movement.kind === 'Refund' && <p role="note">{T.refundDeciderNote}</p>}
    <Action label={T.approve} done={done} run={(key) => decide({ companyId, idempotencyKey: key },
      { movementId: movement.id, expectedVersion: movement.version, approve: true, reason: null })} />
    <Action label={T.reject} disabled={reason.trim().length === 0} done={done} run={(key) => decide({ companyId, idempotencyKey: key },
      { movementId: movement.id, expectedVersion: movement.version, approve: false, reason: reason.trim() })}>
      {'claimId' in movement && <p role="note">{T.claimPaymentRejectNote}</p>}
      {!('claimId' in movement) && movement.kind === 'Payment' && <p role="note">{T.paymentRejectNote}</p>}
      <Field label={T.reason}>{(control) => <input {...control} value={reason} maxLength={1000} onChange={(event) => setReason(event.target.value)} />}</Field>
    </Action>
  </>
}

/**
 * The payment approver's queue: cash advance payments/refunds and claim cash payments another person recorded, each decided
 * here (approve, or reject with a reason). The recorder and the employee are refused by the server.
 */
export function PendingDecisions({ companyId, scope }: { readonly companyId: string; readonly scope: readonly unknown[] }) {
  const client = useQueryClient()
  const movements = useQuery({ queryKey: [...scope, 'pending-movements'], queryFn: ({ signal }) => fetchMovements(companyId, signal) })
  const payments = useQuery({ queryKey: [...scope, 'pending-claim-payments'], queryFn: ({ signal }) => fetchClaimPayments(companyId, signal) })
  const refresh = () => { void client.invalidateQueries({ queryKey: [...scope] }) }
  const movementState = stateOf(movements.isPending, movements.data)
  const paymentState = stateOf(payments.isPending, payments.data)
  const row = (item: AdvanceMovement | ClaimPayment, label: string) => <tr key={item.id}>
    <td>{label}</td><td>{item.amount}</td><td>{item.occurredOn}</td><td>{item.documentNumber}
      {'bankReferenceNo' in item && item.bankReferenceNo !== null && <> · {T.bankNumber(item.bankReferenceNo, item.bankLineNo)}</>}</td>
    <td>{T.movementStatuses[item.status]}{item.accountingPending && <> · {T.accountingPending}</>}</td>
    <td><MovementDecision companyId={companyId} movement={item} done={refresh} /></td>
  </tr>
  return <section aria-label={T.pendingMovements}>
    <h2>{T.pendingMovements}</h2>
    {movementState.kind !== 'ready' ? <StateBlock state={movementState} subject={T.subject} onRetry={() => void movements.refetch()} />
      : movementState.data.filter((item) => item.status === 'Pending').length === 0 ? <p>{T.noPending}</p>
      : <table className={styles.table}><caption>{T.pendingMovements}</caption><tbody>
          {movementState.data.filter((item) => item.status === 'Pending').map((item) => row(item, T.movementKinds[item.kind]))}
        </tbody></table>}
    <h2>{T.pendingClaimPayments}</h2>
    {paymentState.kind !== 'ready' ? <StateBlock state={paymentState} subject={T.claimPaymentSubject} onRetry={() => void payments.refetch()} />
      : paymentState.data.filter((item) => item.status === 'Pending').length === 0 ? <p>{T.noPending}</p>
      : <table className={styles.table}><caption>{T.pendingClaimPayments}</caption><tbody>
          {paymentState.data.filter((item) => item.status === 'Pending').map((item) => row(item, T.claimPaymentSubject))}
        </tbody></table>}
  </section>
}

/** An approved claim: offset against paid advances first, then pay the rest in cash (FNS-D142). */
export function ClaimSettlement({ companyId, claimId, version, currencyId, employeeId, done }: {
  readonly companyId: string; readonly claimId: string; readonly version: string; readonly currencyId: string
  readonly employeeId: string; readonly done: () => void
}) {
  const cash = useQuery({ queryKey: ['claim-settlement-cash', companyId], queryFn: ({ signal }) => fetchCashAccounts(companyId, signal) })
  // inceleme: a warning only (no block). An advance payment of this employee still waiting for its decision is not yet an
  // open advance, so the server lets the claim be paid; the screen says so before anyone pays.
  const advances = useQuery({ queryKey: ['claim-settlement-advances', companyId], queryFn: ({ signal }) => fetchAdvances(companyId, signal) })
  const moves = useQuery({ queryKey: ['claim-settlement-movements', companyId], queryFn: ({ signal }) => fetchMovements(companyId, signal) })
  // FNS-D285: the open receivable that this claim's own rejected payment opened (same employee).
  const claimPayments = useQuery({ queryKey: ['claim-settlement-payments', companyId], queryFn: ({ signal }) => fetchClaimPayments(companyId, signal) })
  const ownPayments = new Set(claimPayments.data?.type === 'ok-single'
    ? claimPayments.data.data.filter((item) => item.claimId === claimId).map((item) => item.id) : [])
  const ownReceivables = advances.data?.type === 'ok-single' ? advances.data.data.filter((item) => item.advance.employeeId === employeeId
    && item.advance.receivableSource?.kind === 'ClaimPayment' && ownPayments.has(item.advance.receivableSource.paymentId)
    && item.advance.remaining !== '0') : []
  const own = new Set(advances.data?.type === 'ok-single'
    ? advances.data.data.filter((item) => item.advance.employeeId === employeeId).map((item) => item.advance.id) : [])
  const pendingAdvancePayment = moves.data?.type === 'ok-single'
    && moves.data.data.some((item) => item.kind === 'Payment' && item.status === 'Pending' && own.has(item.advanceId))
  // inceleme: an advance list or movement list that cannot be read is said, never silently taken as "no waiting payment".
  const warningUnread = (!advances.isPending && advances.data?.type !== 'ok-single') || (!moves.isPending && moves.data?.type !== 'ok-single')
  const accounts = cash.data?.type === 'ok-single' ? cash.data.data.items.filter((item) => item.isActive && !item.passivationPending
    && item.currencyId === currencyId) : []
  const [account, setAccount] = useState('')
  const [amount, setAmount] = useState('')
  const [day, setDay] = useState(today)
  const [paymentId] = useState(() => crypto.randomUUID())
  return <section aria-label={T.claimSettle}><h3>{T.claimSettle}</h3><p>{T.bankClosed}</p>
    {pendingAdvancePayment && <p role="note">{T.pendingAdvancePayment}</p>}
    {warningUnread && <p role="alert">{T.pendingAdvanceUnread}</p>}
    <Action label={T.offset} done={done} run={(key) => offsetClaim({ companyId, idempotencyKey: key }, { claimId, expectedClaimVersion: version })} />
    {ownReceivables.map((item) => <Action key={item.advance.id} label={T.receivableOffset(item.advance.remaining)} done={done}
      run={(key) => offsetClaimWithReceivable({ companyId, idempotencyKey: key }, { claimId, expectedClaimVersion: version,
        receivableId: item.advance.id, expectedReceivableVersion: item.advance.version })}>
      <p role="note">{T.receivableOffsetNote}</p>
    </Action>)}
    <Action label={T.claimPay} disabled={account === '' || !isPositiveAmount(amount)} done={done} run={(key) => recordClaimPayment(
      { companyId, idempotencyKey: key }, { paymentId, claimId, expectedClaimVersion: version, sourceKind: 'Cash',
        treasuryAccountId: account, amount, occurredOn: day })}>
      <Field label={T.claimCash}>{(control) => <select {...control} value={account} onChange={(event) => setAccount(event.target.value)}>
        <option value="">{T.choose}</option>{accounts.map((item) => <option key={item.id} value={item.id}>{item.displayName}</option>)}</select>}</Field>
      <Field label={T.claimPayAmount}>{(control) => <input {...control} inputMode="decimal" value={amount} onChange={(event) => setAmount(event.target.value.trim())} />}</Field>
      <Field label={T.claimDay}>{(control) => <input {...control} type="date" value={day} onChange={(event) => setDay(event.target.value)} />}</Field>
    </Action>
  </section>
}
