/**
 * P2-f1b — the given (own) cheque / promissory note register (FNS-D134; SINAN-CEVAP 7555933914 item 3).
 *
 * - `GivenInstrumentIssueForm`: give an own cheque or note to a supplier, entered from the Cari account link (party
 *   and company account come from the entry; Finance has no picker). The supplier's debt closes with the issue; the
 *   instrument's currency is the chosen own bank account's.
 * - `GivenInstrumentRegister`: the company's given instruments, newest first, and one instrument's detail with its
 *   history and the next steps the SERVER offers (`availableActions`: the decided state machine intersected with the
 *   actor's fresh grants — the screen invents none). Payment is the one bank outflow; return / cancel reopen the debt.
 *
 * Commands keep their Idempotency-Key until a definite answer arrives, so a retry after "no answer" can never pay
 * twice; the server answers a replay with the first result. Amounts are shown only as disclosed.
 */

import { useQueryClient } from '@tanstack/react-query'
import { useRef, useState, type FormEvent, type ReactNode } from 'react'
import { Link } from 'react-router'
import { StateBlock } from '../shell/StateBlock'
import { givenInstrumentPath } from './capabilities'
import { decodeBankAccountPage, type BankAccountView } from './contract'
import { WithCurrencyCodes, currencyShown, type CurrencyCodes } from './currencyCodes'
import { isDateOnly } from './dateOnly'
import { parseAmountInput } from './decimalText'
import { useFinanceBinding, useFinancePort, useFinanceRead } from './financePort'
import { NEXT_PAGE, PREVIOUS_PAGE } from './financeText'
import {
  decodeGivenInstrumentCommandResult,
  decodeGivenInstrumentDetail,
  decodeGivenInstrumentPage,
  type GivenInstrumentAction,
  type GivenInstrumentCommandResult,
  type GivenInstrumentDetail,
  type GivenInstrumentIssueRequest,
  type GivenInstrumentKind,
  type GivenInstrumentView,
} from './givenInstrumentContract'
import {
  ACTION_FORM,
  ACTION_LABEL,
  BANK_UNKNOWN,
  CLOSE_INSTRUMENT,
  COLUMN,
  FACT,
  FORM,
  INSTRUMENT_SUBJECT,
  ISSUE_TEXT,
  KIND_LABEL,
  MESSAGE,
  MOVEMENTS_TITLE,
  MOVEMENT_ISSUED,
  NOT_YET,
  NOT_YET_TITLE,
  OPEN_INSTRUMENT,
  REGISTER_EMPTY,
  REGISTER_NOTICE,
  REGISTER_SUBJECT,
  REGISTER_TITLE,
  REGISTER_UNAVAILABLE,
  STATUS_LABEL,
} from './givenInstrumentText'
import { OUTGOING_PAYMENT_PURPOSES, outgoingPaymentPurposeOf } from './outgoingPaymentPurpose'
import { PURPOSE_FIELD, PURPOSE_LABEL } from './outgoingPaymentPurposeText'
import type { FinanceReceiptPort, FinanceScope, PortReply } from './port'
import { amountShown, amountText } from './sourceView'
import styles from './Finance.module.css'

type Succeeded = Extract<GivenInstrumentCommandResult, { outcome: 'Succeeded' }>
type Outcome = { readonly kind: 'done'; readonly result: Succeeded } | { readonly kind: 'message'; readonly text: string }
type Send = (port: FinanceReceiptPort, scope: FinanceScope, key: string) => Promise<PortReply>

function issueText(result: GivenInstrumentCommandResult): string {
  const texts = result.issues.map((issue) => ISSUE_TEXT[issue.code] ?? issue.code)
  return texts.length === 0 ? MESSAGE.refused : `${MESSAGE.refused}: ${texts.join(' ')}`
}

/**
 * One command at a time with a key that survives an unknown outcome. A definite answer (success or refusal) retires
 * the key, so the next submit is a new attempt; no answer keeps it, so a resend is the same attempt (ADR-011).
 */
function useGivenInstrumentCommand() {
  const port = useFinancePort()
  const bound = useFinanceBinding()
  const queryClient = useQueryClient()
  const key = useRef<string | null>(null)
  const [busy, setBusy] = useState(false)

  const send = async (call: Send): Promise<Outcome> => {
    if (port === null || bound === null) return { kind: 'message', text: MESSAGE.unavailable }
    const companyId = bound.binding.companyId
    key.current ??= globalThis.crypto.randomUUID()
    setBusy(true)
    let reply: PortReply
    try {
      reply = await call(port, { companyId }, key.current)
    } catch {
      reply = { kind: 'no-reply' }
    } finally {
      setBusy(false)
    }
    if (reply.kind === 'no-reply') return { kind: 'message', text: MESSAGE.unknown }
    const decoded = decodeGivenInstrumentCommandResult(reply.body, companyId)
    if (!decoded.ok) return { kind: 'message', text: MESSAGE.unknown }
    key.current = null
    const result = decoded.value
    await queryClient.invalidateQueries({
      predicate: (query) => query.queryKey[1] === 'finance'
        && (query.queryKey[2] === 'given-instruments' || query.queryKey[2] === 'given-instrument'),
    })
    switch (result.outcome) {
      case 'Succeeded':
        return { kind: 'done', result }
      case 'Denied':
        return { kind: 'message', text: MESSAGE.denied }
      case 'Unavailable':
        return { kind: 'message', text: MESSAGE.unavailable }
      case 'VersionConflict':
      case 'IdempotencyConflict':
        return { kind: 'message', text: MESSAGE.conflict }
      default:
        return { kind: 'message', text: issueText(result) }
    }
  }

  return { send, busy, ready: port !== null && bound !== null }
}

function useBankAccounts() {
  return useFinanceRead('bank-accounts', [], (port, scope, signal) => port.listBankAccounts(scope, signal),
    decodeBankAccountPage)
}

function usableBanks(banks: readonly BankAccountView[]): readonly BankAccountView[] {
  return banks.filter((bank) => bank.isActive && bank.isUsableForReceipt)
}

function Field({
  id,
  label,
  error = null,
  children,
}: {
  readonly id: string
  readonly label: string
  /** A field error shown under the control; the control points at it with `aria-describedby` (`${id}-error`). */
  readonly error?: string | null
  readonly children: ReactNode
}) {
  return (
    <div className={styles.field}>
      <label htmlFor={id}>{label}</label>
      {children}
      {error === null ? null : <p id={`${id}-error`} className={styles.error} role="alert">{error}</p>}
    </div>
  )
}

function TextField({
  id,
  label,
  value,
  onChange,
  type = 'text',
}: {
  readonly id: string
  readonly label: string
  readonly value: string
  readonly onChange: (value: string) => void
  readonly type?: 'text' | 'date'
}) {
  return (
    <Field id={id} label={label}>
      <input id={id} type={type} value={value} onChange={(event) => onChange(event.target.value)} />
    </Field>
  )
}

function Fact({ term, children }: { readonly term: string; readonly children: ReactNode }) {
  return (
    <div>
      <dt>{term}</dt>
      <dd>{children}</dd>
    </div>
  )
}

function InstrumentFacts({
  instrument,
  codes,
  bankName,
}: {
  readonly instrument: GivenInstrumentView
  readonly codes: CurrencyCodes
  readonly bankName: string
}) {
  const amount = amountShown(instrument.amount)
  return (
    <dl className={styles.facts}>
      <Fact term={FACT.kind}>{KIND_LABEL[instrument.kind]}</Fact>
      <Fact term={FACT.serial}>{instrument.serialNumber}</Fact>
      <Fact term={FACT.bank}>{bankName}</Fact>
      <Fact term={FACT.dueOn}>{instrument.dueOn}</Fact>
      <Fact term={FACT.issuedOn}>{instrument.issuedOn}</Fact>
      <div>
        <dt>{FACT.amount}</dt>
        <dd data-amount-kind={amount.kind}>{amountText(amount)}</dd>
      </div>
      <Fact term={FACT.currency}>{currencyShown(instrument.currencyId, codes)}</Fact>
      <Fact term={FACT.status}>{STATUS_LABEL[instrument.status]}</Fact>
      <Fact term={FACT.statusChangedOn}>{instrument.statusChangedOn}</Fact>
      {instrument.description === null ? null : <Fact term={FACT.description}>{instrument.description}</Fact>}
    </dl>
  )
}

/** The bank account's own name when the bank read knows it; the neutral word otherwise (never an id). */
function useBankName(bankAccountId: string): string {
  const banks = useBankAccounts()
  if (banks.state.kind !== 'ready') return BANK_UNKNOWN
  return banks.state.data.items.find((bank) => bank.id === bankAccountId)?.displayName ?? BANK_UNKNOWN
}

// ---------------------------------------------------------------------------------
// Issue
// ---------------------------------------------------------------------------------

export function GivenInstrumentIssueForm({
  party,
}: {
  readonly party: { readonly partyId: string; readonly companyAccountId: string }
}) {
  const command = useGivenInstrumentCommand()
  const banks = useBankAccounts()
  const [kind, setKind] = useState<GivenInstrumentKind>('Cheque')
  const [serial, setSerial] = useState('')
  const [bankId, setBankId] = useState('')
  const [dueOn, setDueOn] = useState('')
  const [issuedOn, setIssuedOn] = useState('')
  const [amount, setAmount] = useState('')
  const [description, setDescription] = useState('')
  const [purpose, setPurpose] = useState('')
  const [purposeError, setPurposeError] = useState<string | null>(null)
  const [message, setMessage] = useState<string | null>(null)
  const [saved, setSaved] = useState<GivenInstrumentView | null>(null)
  const options = banks.state.kind === 'ready' ? usableBanks(banks.state.data.items) : []

  const submit = async (event: FormEvent) => {
    event.preventDefault()
    if (command.busy) return
    const parsed = parseAmountInput(amount)
    const bank = options.find((candidate) => candidate.id === bankId)
    // FNS-D166: the purpose is required and never preselected; nothing leaves until the user chooses one.
    const chosenPurpose = outgoingPaymentPurposeOf(purpose)
    setPurposeError(chosenPurpose === null ? PURPOSE_FIELD.required : null)
    if (!parsed.ok || serial.trim() === '' || bank === undefined || !isDateOnly(dueOn) || !isDateOnly(issuedOn)
      || chosenPurpose === null) {
      setMessage(MESSAGE.invalid)
      return
    }
    const request: GivenInstrumentIssueRequest = {
      kind,
      partyId: party.partyId,
      companyAccountId: party.companyAccountId,
      bankAccountId: bank.id,
      serialNumber: serial.trim(),
      dueOn,
      issuedOn,
      // The instrument is paid from this account: its currency is the account's (the server refuses another).
      money: { amount: parsed.wire, currencyId: bank.currencyId },
      description: description.trim() === '' ? null : description.trim(),
      purpose: chosenPurpose,
    }
    const outcome = await command.send((port, scope, key) => port.issueGivenInstrument(scope, key, request))
    if (outcome.kind === 'done') {
      setSaved(outcome.result.resource)
      setMessage(null)
    } else {
      setMessage(outcome.text)
    }
  }

  if (saved !== null) {
    return (
      <section aria-labelledby="finance-given-saved-title" className={styles.form}>
        <h2 id="finance-given-saved-title">{FORM.title}</h2>
        <p role="status">{FORM.saved}</p>
        <WithCurrencyCodes>
          {(codes) => (
            <InstrumentFacts instrument={saved} codes={codes}
              bankName={options.find((bank) => bank.id === saved.bankAccountId)?.displayName ?? BANK_UNKNOWN} />
          )}
        </WithCurrencyCodes>
        <p>
          <Link to={givenInstrumentPath(saved.id)}>{FORM.openSaved}</Link>
        </p>
      </section>
    )
  }

  return (
    <section aria-labelledby="finance-given-form-title">
      <h2 id="finance-given-form-title">{FORM.title}</h2>
      <p className={styles.notice}>{FORM.notice}</p>
      <form className={styles.form} onSubmit={(event) => void submit(event)} noValidate>
        <Field id="given-kind" label={FORM.kind}>
          <select id="given-kind" value={kind}
            onChange={(event) => setKind(event.target.value === 'PromissoryNote' ? 'PromissoryNote' : 'Cheque')}>
            <option value="Cheque">{KIND_LABEL.Cheque}</option>
            <option value="PromissoryNote">{KIND_LABEL.PromissoryNote}</option>
          </select>
        </Field>
        <TextField id="given-serial" label={FORM.serial} value={serial} onChange={setSerial} />
        <Field id="given-bank" label={FORM.bank}>
          <select id="given-bank" value={bankId} onChange={(event) => setBankId(event.target.value)}
            disabled={options.length === 0}>
            <option value="">{FORM.bankPlaceholder}</option>
            {options.map((bank) => <option key={bank.id} value={bank.id}>{bank.displayName}</option>)}
          </select>
          {banks.state.kind === 'ready' && options.length === 0 ? <p className={styles.hint}>{FORM.noBank}</p> : null}
        </Field>
        <TextField id="given-due" label={FORM.dueOn} value={dueOn} onChange={setDueOn} type="date" />
        <TextField id="given-issued" label={FORM.issuedOn} value={issuedOn} onChange={setIssuedOn} type="date" />
        <TextField id="given-amount" label={FORM.amount} value={amount} onChange={setAmount} />
        <TextField id="given-description" label={FORM.description} value={description} onChange={setDescription} />
        <Field id="given-purpose" label={PURPOSE_FIELD.label} error={purposeError}>
          <select id="given-purpose" value={purpose} aria-required="true"
            aria-invalid={purposeError === null ? undefined : true}
            aria-describedby={purposeError === null ? undefined : 'given-purpose-error'}
            onChange={(event) => {
              setPurpose(event.target.value)
              if (outgoingPaymentPurposeOf(event.target.value) !== null) setPurposeError(null)
            }}>
            <option value="">{PURPOSE_FIELD.placeholder}</option>
            {OUTGOING_PAYMENT_PURPOSES.map((value) => <option key={value} value={value}>{PURPOSE_LABEL[value]}</option>)}
          </select>
        </Field>
        <div className={styles.actions}>
          <button type="submit" disabled={command.busy || !command.ready}>
            {command.busy ? FORM.submitting : FORM.submit}
          </button>
        </div>
      </form>
      {message === null ? null : <p role="status">{message}</p>}
    </section>
  )
}

// ---------------------------------------------------------------------------------
// Register
// ---------------------------------------------------------------------------------

export function GivenInstrumentRegister({
  selectedId,
  onSelect,
}: {
  readonly selectedId: string | null
  readonly onSelect: (instrumentId: string | null) => void
}) {
  const [cursors, setCursors] = useState<readonly (string | null)[]>([null])
  const cursor = cursors[cursors.length - 1]
  const list = useFinanceRead('given-instruments', [cursor],
    (port, scope, signal) => port.listGivenInstruments(scope, { cursor }, signal), decodeGivenInstrumentPage)

  const body = (() => {
    if (list.state.kind === 'service-unavailable') return <p role="status">{REGISTER_UNAVAILABLE}</p>
    if (list.state.kind !== 'ready') {
      return <StateBlock state={list.state} subject={REGISTER_SUBJECT} onRetry={list.refetch} />
    }
    const page = list.state.data
    if (page.items.length === 0 && cursors.length === 1) return <p role="status">{REGISTER_EMPTY}</p>
    return (
      <WithCurrencyCodes>
        {(codes) => (
          <div className={styles.list}>
            <table>
              <caption>{REGISTER_TITLE}</caption>
              <thead>
                <tr>
                  <th scope="col">{COLUMN.serial}</th>
                  <th scope="col">{COLUMN.kind}</th>
                  <th scope="col">{COLUMN.dueOn}</th>
                  <th scope="col">{COLUMN.amount}</th>
                  <th scope="col">{COLUMN.currency}</th>
                  <th scope="col">{COLUMN.status}</th>
                  <th scope="col">{COLUMN.actions}</th>
                </tr>
              </thead>
              <tbody>
                {page.items.map((item) => {
                  const amount = amountShown(item.amount)
                  return (
                    <tr key={item.id} data-instrument-status={item.status}>
                      <th scope="row">{item.serialNumber}</th>
                      <td>{KIND_LABEL[item.kind]}</td>
                      <td>{item.dueOn}</td>
                      <td data-amount-kind={amount.kind}>{amountText(amount)}</td>
                      <td>{currencyShown(item.currencyId, codes)}</td>
                      <td>{STATUS_LABEL[item.status]}</td>
                      <td>
                        <button type="button" onClick={() => onSelect(item.id)}
                          aria-label={`${OPEN_INSTRUMENT}: ${item.serialNumber}`}>
                          {OPEN_INSTRUMENT}
                        </button>
                      </td>
                    </tr>
                  )
                })}
              </tbody>
            </table>
            <div className={styles.actions}>
              {cursors.length > 1 ? (
                <button type="button" onClick={() => setCursors((trail) => trail.slice(0, -1))}>{PREVIOUS_PAGE}</button>
              ) : null}
              {page.nextCursor !== null ? (
                <button type="button" onClick={() => setCursors((trail) => [...trail, page.nextCursor])}>{NEXT_PAGE}</button>
              ) : null}
            </div>
          </div>
        )}
      </WithCurrencyCodes>
    )
  })()

  return (
    <section aria-labelledby="finance-given-register-title">
      <h2 id="finance-given-register-title">{REGISTER_TITLE}</h2>
      <p className={styles.notice}>{REGISTER_NOTICE}</p>
      {body}
      {selectedId === null ? null : (
        <GivenInstrumentDetailPanel key={selectedId} instrumentId={selectedId} onClose={() => onSelect(null)} />
      )}
    </section>
  )
}

function GivenInstrumentDetailPanel({
  instrumentId,
  onClose,
}: {
  readonly instrumentId: string
  readonly onClose: () => void
}) {
  const detail = useFinanceRead('given-instrument', [instrumentId],
    (port, scope, signal) => port.givenInstrumentDetail(scope, instrumentId, signal),
    (resource, companyId) => {
      const decoded = decodeGivenInstrumentDetail(resource, companyId)
      return decoded.ok && decoded.value.instrument.id !== instrumentId ? { ok: false } : decoded
    })

  if (detail.state.kind !== 'ready') {
    return <StateBlock state={detail.state} subject={INSTRUMENT_SUBJECT} onRetry={detail.refetch} />
  }
  return <DetailBody detail={detail.state.data} onClose={onClose} />
}

function DetailBody({ detail, onClose }: { readonly detail: GivenInstrumentDetail; readonly onClose: () => void }) {
  const { instrument } = detail
  const bankName = useBankName(instrument.bankAccountId)
  const title = `${KIND_LABEL[instrument.kind]} · ${instrument.serialNumber}`
  return (
    <section aria-label={title} className={styles.detail} data-instrument-status={instrument.status}>
      <h3>{title}</h3>
      <WithCurrencyCodes>
        {(codes) => <InstrumentFacts instrument={instrument} codes={codes} bankName={bankName} />}
      </WithCurrencyCodes>
      <h4>{MOVEMENTS_TITLE}</h4>
      <ol aria-label={MOVEMENTS_TITLE}>
        {detail.movements.map((movement) => (
          <li key={movement.version}>
            {movement.occurredOn}
            {' — '}
            {movement.fromStatus === null
              ? MOVEMENT_ISSUED
              : `${STATUS_LABEL[movement.fromStatus]} → ${STATUS_LABEL[movement.toStatus]}`}
            {movement.note === null ? null : ` (${movement.note})`}
          </li>
        ))}
      </ol>
      <InstrumentActions detail={detail} />
      <details>
        <summary>{NOT_YET_TITLE}</summary>
        <ul>
          {NOT_YET.map((line) => <li key={line}>{line}</li>)}
        </ul>
      </details>
      <div className={styles.actions}>
        <button type="button" onClick={onClose}>{CLOSE_INSTRUMENT}</button>
      </div>
    </section>
  )
}

function InstrumentActions({ detail }: { readonly detail: GivenInstrumentDetail }) {
  const [open, setOpen] = useState<GivenInstrumentAction | null>(null)
  const [message, setMessage] = useState<string | null>(null)
  const { instrument, availableActions } = detail
  if (availableActions.length === 0 && message === null) return null
  return (
    <div className={styles.command}>
      <div className={styles.actions}>
        {availableActions.map((action) => (
          <button key={action} type="button" aria-pressed={open === action}
            onClick={() => { setOpen(action); setMessage(null) }}>
            {ACTION_LABEL[action]}
          </button>
        ))}
      </div>
      {open === null || !availableActions.includes(open) ? null : (
        <ActionForm key={`${open}-${instrument.version}`} action={open} instrument={instrument}
          onDone={(text) => { setOpen(null); setMessage(text) }} onCancel={() => setOpen(null)} />
      )}
      {message === null ? null : <p role="status">{message}</p>}
    </div>
  )
}

function ActionForm({
  action,
  instrument,
  onDone,
  onCancel,
}: {
  readonly action: GivenInstrumentAction
  readonly instrument: GivenInstrumentView
  readonly onDone: (message: string) => void
  readonly onCancel: () => void
}) {
  const command = useGivenInstrumentCommand()
  const [date, setDate] = useState('')
  const [valueOn, setValueOn] = useState('')
  const [note, setNote] = useState('')
  const [message, setMessage] = useState<string | null>(null)

  const submit = async (event: FormEvent) => {
    event.preventDefault()
    if (command.busy) return
    if (!isDateOnly(date) || (valueOn !== '' && !isDateOnly(valueOn))) {
      setMessage(MESSAGE.invalid)
      return
    }
    const outcome = action === 'Pay'
      ? await command.send((port, scope, key) => port.payGivenInstrument(scope, key, {
          instrumentId: instrument.id,
          expectedVersion: instrument.version,
          paidOn: date,
          valueOn: valueOn === '' ? null : valueOn,
        }))
      : await command.send((port, scope, key) => port.changeGivenInstrumentStatus(scope, key, {
          instrumentId: instrument.id,
          expectedVersion: instrument.version,
          transition: action,
          occurredOn: date,
          note: note.trim() === '' ? null : note.trim(),
        }))
    if (outcome.kind === 'done') onDone(`${ACTION_LABEL[action]}: ${MESSAGE.done}`)
    else setMessage(outcome.text)
  }

  return (
    <form className={styles.form} onSubmit={(event) => void submit(event)} noValidate aria-label={ACTION_LABEL[action]}>
      <TextField id="given-action-date" label={action === 'Pay' ? ACTION_FORM.paidOn : ACTION_FORM.date}
        value={date} onChange={setDate} type="date" />
      {action === 'Pay' ? (
        <TextField id="given-action-value" label={ACTION_FORM.valueOn} value={valueOn} onChange={setValueOn} type="date" />
      ) : (
        <TextField id="given-action-note" label={ACTION_FORM.note} value={note} onChange={setNote} />
      )}
      <div className={styles.actions}>
        <button type="submit" disabled={command.busy || !command.ready}>{ACTION_FORM.confirm}</button>
        <button type="button" onClick={onCancel}>{ACTION_FORM.cancel}</button>
      </div>
      {message === null ? null : <p role="status">{message}</p>}
    </form>
  )
}
