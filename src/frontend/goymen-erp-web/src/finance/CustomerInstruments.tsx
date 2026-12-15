/**
 * DEC-FIN-016 first release — the customer cheque / promissory note portfolio on F-02.
 *
 * - `CustomerInstrumentReceiveForm`: receive a customer's cheque or note into the portfolio, entered from the same
 *   Cari account link as a receipt draft (party and company account come from the entry; Finance has no picker).
 *   Receiving has NO money effect.
 * - `CustomerInstrumentPortfolio`: the company's instruments, newest received first, and one instrument's detail
 *   with its history and the next steps the SERVER offers (`availableActions`: the state machine intersected with the
 *   actor's fresh grants — the screen invents none). Collection is the one money effect: it records one receipt
 *   source, which F-02 opens and F-03 distributes like any receipt.
 * - P2-f1a (SINAN-CEVAP 7555933914 items 1 and 2): `EndorseForm` endorses an instrument in the portfolio to an active
 *   supplier account (Cari's counterparty list, Supplier role, read by the screen; the server re-checks the role). The
 *   customer's receivable and the supplier's debt close at endorsement with no bank movement; its key is kept in a
 *   session pending store (`customerInstrumentPendingKeys.ts`) until a definite answer.
 *
 * Commands keep their Idempotency-Key until a definite answer arrives, so a retry after "no answer" can never make a
 * second collection; the server answers a replay with the first result. Amounts are shown only as disclosed.
 */

import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useRef, useState, type FormEvent, type ReactNode } from 'react'
import { Link } from 'react-router'
import { fetchCounterparties } from '../cari/api'
import { rolesFromFlags, type CounterpartyListItem } from '../cari/contract'
import { StateBlock } from '../shell/StateBlock'
import { Button } from '../ui/Button'
import { DataTable } from '../ui/DataTable'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { partyLedgerPath, portfolioInstrumentPath, receiptDetailPath } from './capabilities'
import { decodeBankAccountPage, type BankAccountView } from './contract'
import { WithCurrencyCodes, currencyShown, type CurrencyCodes } from './currencyCodes'
import {
  decodeCustomerInstrumentCommandResult,
  decodeCustomerInstrumentDetail,
  decodeCustomerInstrumentPage,
  CUSTOMER_INSTRUMENT_STATUSES,
  NO_LIST_FILTER,
  type CustomerInstrumentAction,
  type CustomerInstrumentCommandResult,
  type CustomerInstrumentDetail,
  type CustomerInstrumentEndorseRequest,
  type CustomerInstrumentKind,
  type CustomerInstrumentListFilter,
  type CustomerInstrumentListTotal,
  type CustomerInstrumentSlipDirection,
  type CustomerInstrumentStatus,
  type CustomerInstrumentView,
} from './customerInstrumentContract'
import {
  SLIP_TOO_LARGE_CODE,
  SLIP_TOO_MANY_LINES_CODE,
  downloadCustomerInstrumentSlip,
  type SlipPdfOutcome,
} from './customerInstrumentSlipPdf'
import { claimEndorseKey, endorseKeyStoreKey, releaseEndorseKey } from './customerInstrumentPendingKeys'
import {
  ACTION_FORM,
  CLOSE_INSTRUMENT,
  COLLECTED_NOTICE,
  COLUMN,
  ENDORSED_BOUNCED_NOTICE,
  ENDORSED_NOTICE,
  ENDORSE_FORM,
  FACT,
  FORM,
  INSTRUMENT_SUBJECT,
  ISSUE_TEXT,
  KIND_LABEL,
  LIST_FILTER,
  LIST_FOOTER,
  LIST_TABLE_LABEL,
  MESSAGE,
  MOVEMENTS_TITLE,
  MOVEMENT_RECEIVED,
  NONE,
  NOT_YET,
  NOT_YET_TITLE,
  OPEN_COLLECTION_SOURCE,
  OPEN_INSTRUMENT,
  PORTFOLIO_EMPTY,
  PORTFOLIO_FILTERED_SUBJECT,
  PORTFOLIO_NOTICE,
  PORTFOLIO_SUBJECT,
  PORTFOLIO_TITLE,
  PORTFOLIO_UNAVAILABLE,
  SLIP,
  STATUS_LABEL,
  actionLabel,
} from './customerInstrumentText'
import { isDateOnly } from './dateOnly'
import { parseAmountInput } from './decimalText'
import { useFinanceBinding, useFinancePort, useFinanceRead } from './financePort'
import { NEXT_PAGE, PREVIOUS_PAGE } from './financeText'
import type { FinanceReceiptPort, FinanceScope, PortReply } from './port'
import { amountShown, amountText } from './sourceView'
import { CustomerInstrumentRiskBlock } from './CustomerInstrumentRisk'
import { EndorsementAllocations, OverdueEndorsementsPanel } from './CustomerInstrumentEndorsements'
import styles from './Finance.module.css'

type Succeeded = Extract<CustomerInstrumentCommandResult, { outcome: 'Succeeded' }>
type Outcome = { readonly kind: 'done'; readonly result: Succeeded } | { readonly kind: 'message'; readonly text: string }
type Send = (port: FinanceReceiptPort, scope: FinanceScope, key: string) => Promise<PortReply>
/** A durable key source (P2-f1a endorsement): claimed before the request leaves, released on a definite answer. */
interface KeySource {
  readonly claim: (binding: { readonly sessionEpoch: number; readonly actorId: string; readonly companyId: string }) => string
  readonly release: (key: string) => void
}

function issueText(result: CustomerInstrumentCommandResult): string {
  const texts = result.issues.map((issue) => ISSUE_TEXT[issue.code] ?? issue.code)
  return texts.length === 0 ? MESSAGE.refused : `${MESSAGE.refused}: ${texts.join(' ')}`
}

/**
 * One command at a time with a key that survives an unknown outcome. A definite answer (success or refusal) retires
 * the key, so the next submit is a new attempt; no answer keeps it, so a resend is the same attempt (ADR-011).
 */
function useInstrumentCommand() {
  const port = useFinancePort()
  const bound = useFinanceBinding()
  const queryClient = useQueryClient()
  const key = useRef<string | null>(null)
  const [busy, setBusy] = useState(false)

  const send = async (call: Send, keys?: KeySource): Promise<Outcome> => {
    if (port === null || bound === null) return { kind: 'message', text: MESSAGE.unavailable }
    const companyId = bound.binding.companyId
    const sentKey = keys === undefined ? (key.current ??= globalThis.crypto.randomUUID()) : keys.claim(bound.binding)
    setBusy(true)
    let reply: PortReply
    try {
      reply = await call(port, { companyId }, sentKey)
    } catch {
      reply = { kind: 'no-reply' }
    } finally {
      setBusy(false)
    }
    if (reply.kind === 'no-reply') return { kind: 'message', text: MESSAGE.unknown }
    const decoded = decodeCustomerInstrumentCommandResult(reply.body, companyId)
    if (!decoded.ok) return { kind: 'message', text: MESSAGE.unknown }
    if (keys === undefined) key.current = null
    else keys.release(sentKey)
    const result = decoded.value
    await queryClient.invalidateQueries({
      // P2-f1c: the overdue list and the endorsement allocations follow the instrument too.
      predicate: (query) => query.queryKey[1] === 'finance' && typeof query.queryKey[2] === 'string'
        && query.queryKey[2].startsWith('customer-instrument'),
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

function usableBanks(banks: readonly BankAccountView[], currencyId: string | null): readonly BankAccountView[] {
  return banks.filter((bank) => bank.isActive && bank.isUsableForReceipt
    && (currencyId === null || bank.currencyId === currencyId))
}

function Field({ id, label, children }: { readonly id: string; readonly label: string; readonly children: ReactNode }) {
  return (
    <div className={styles.field}>
      <label htmlFor={id}>{label}</label>
      {children}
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

function InstrumentFacts({ instrument, codes }: { readonly instrument: CustomerInstrumentView; readonly codes: CurrencyCodes }) {
  const amount = amountShown(instrument.amount)
  const bank = [instrument.bankName, instrument.branchName].filter((part) => part !== null).join(' / ')
  return (
    <dl className={styles.facts}>
      <Fact term={FACT.kind}>{KIND_LABEL[instrument.kind]}</Fact>
      <Fact term={FACT.serial}>{instrument.serialNumber}</Fact>
      <Fact term={FACT.drawer}>{instrument.drawer}</Fact>
      <Fact term={FACT.bank}>{bank === '' ? NONE : bank}</Fact>
      <Fact term={FACT.dueOn}>{instrument.dueOn}</Fact>
      <Fact term={FACT.receivedOn}>{instrument.receivedOn}</Fact>
      <div>
        <dt>{FACT.amount}</dt>
        <dd data-amount-kind={amount.kind}>{amountText(amount)}</dd>
      </div>
      <Fact term={FACT.currency}>{currencyShown(instrument.currencyId, codes)}</Fact>
      <Fact term={FACT.status}>{STATUS_LABEL[instrument.status]}</Fact>
      <Fact term={FACT.statusChangedOn}>{instrument.statusChangedOn}</Fact>
      {instrument.description === null ? null : <Fact term={FACT.description}>{instrument.description}</Fact>}
      {instrument.endorseePartyId === null || instrument.endorseeCompanyAccountId === null ? null : (
        <Fact term={FACT.endorsee}>
          <Link to={partyLedgerPath(instrument.endorseePartyId, instrument.endorseeCompanyAccountId)}>{ENDORSE_FORM.openSupplier}</Link>
        </Fact>
      )}
    </dl>
  )
}

// ---------------------------------------------------------------------------------
// Receive
// ---------------------------------------------------------------------------------

export function CustomerInstrumentReceiveForm({
  party,
}: {
  readonly party: { readonly partyId: string; readonly companyAccountId: string }
}) {
  const command = useInstrumentCommand()
  const banks = useBankAccounts()
  const [kind, setKind] = useState<CustomerInstrumentKind>('Cheque')
  const [serial, setSerial] = useState('')
  const [drawer, setDrawer] = useState('')
  const [bankName, setBankName] = useState('')
  const [branchName, setBranchName] = useState('')
  const [dueOn, setDueOn] = useState('')
  const [receivedOn, setReceivedOn] = useState('')
  const [amount, setAmount] = useState('')
  const [currencyId, setCurrencyId] = useState('')
  const [description, setDescription] = useState('')
  const [message, setMessage] = useState<string | null>(null)
  const [saved, setSaved] = useState<CustomerInstrumentView | null>(null)

  const currencies = banks.state.kind === 'ready'
    ? [...new Set(usableBanks(banks.state.data.items, null).map((bank) => bank.currencyId))]
    : []

  const submit = async (event: FormEvent) => {
    event.preventDefault()
    if (command.busy) return
    const parsed = parseAmountInput(amount)
    const optional = (value: string) => (value.trim() === '' ? null : value.trim())
    if (!parsed.ok || serial.trim() === '' || drawer.trim() === '' || (kind === 'Cheque' && bankName.trim() === '')
      || !isDateOnly(dueOn) || !isDateOnly(receivedOn) || currencyId === '') {
      setMessage(MESSAGE.invalid)
      return
    }
    const request = {
      kind,
      partyId: party.partyId,
      companyAccountId: party.companyAccountId,
      serialNumber: serial.trim(),
      drawer: drawer.trim(),
      bankName: optional(bankName),
      branchName: optional(branchName),
      dueOn,
      receivedOn,
      money: { amount: parsed.wire, currencyId },
      description: optional(description),
    }
    const outcome = await command.send((port, scope, key) => port.receiveCustomerInstrument(scope, key, request))
    if (outcome.kind === 'done') {
      setSaved(outcome.result.resource)
      setMessage(null)
    } else {
      setMessage(outcome.text)
    }
  }

  if (saved !== null) {
    return (
      <section aria-labelledby="finance-instrument-saved-title" className={styles.form}>
        <h2 id="finance-instrument-saved-title">{FORM.title}</h2>
        <p role="status">{FORM.saved}</p>
        <WithCurrencyCodes>{(codes) => <InstrumentFacts instrument={saved} codes={codes} />}</WithCurrencyCodes>
        <p>
          <Link to={portfolioInstrumentPath(saved.id)}>{FORM.openSaved}</Link>
        </p>
      </section>
    )
  }

  return (
    <section aria-labelledby="finance-instrument-form-title">
      <h2 id="finance-instrument-form-title">{FORM.title}</h2>
      <p className={styles.notice}>{FORM.notice}</p>
      <form className={styles.form} onSubmit={(event) => void submit(event)} noValidate>
        <Field id="instrument-kind" label={FORM.kind}>
          <select id="instrument-kind" value={kind}
            onChange={(event) => setKind(event.target.value === 'PromissoryNote' ? 'PromissoryNote' : 'Cheque')}>
            <option value="Cheque">{KIND_LABEL.Cheque}</option>
            <option value="PromissoryNote">{KIND_LABEL.PromissoryNote}</option>
          </select>
        </Field>
        <TextField id="instrument-serial" label={FORM.serial} value={serial} onChange={setSerial} />
        <TextField id="instrument-drawer" label={FORM.drawer} value={drawer} onChange={setDrawer} />
        <TextField id="instrument-bank" label={kind === 'Cheque' ? FORM.bankName : FORM.bankNameNote}
          value={bankName} onChange={setBankName} />
        <TextField id="instrument-branch" label={FORM.branchName} value={branchName} onChange={setBranchName} />
        <TextField id="instrument-due" label={FORM.dueOn} value={dueOn} onChange={setDueOn} type="date" />
        <TextField id="instrument-received" label={FORM.receivedOn} value={receivedOn} onChange={setReceivedOn} type="date" />
        <TextField id="instrument-amount" label={FORM.amount} value={amount} onChange={setAmount} />
        <WithCurrencyCodes>
          {(codes) => (
            <Field id="instrument-currency" label={FORM.currency}>
              <select id="instrument-currency" value={currencyId} onChange={(event) => setCurrencyId(event.target.value)}
                disabled={currencies.length === 0}>
                <option value="">{FORM.currencyPlaceholder}</option>
                {currencies.map((id) => <option key={id} value={id}>{currencyShown(id, codes)}</option>)}
              </select>
              {banks.state.kind === 'ready' && currencies.length === 0
                ? <p className={styles.hint}>{FORM.noCurrency}</p>
                : null}
            </Field>
          )}
        </WithCurrencyCodes>
        <TextField id="instrument-description" label={FORM.description} value={description} onChange={setDescription} />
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
// Portfolio
// ---------------------------------------------------------------------------------

export function CustomerInstrumentPortfolio({
  selectedId,
  onSelect,
}: {
  readonly selectedId: string | null
  readonly onSelect: (instrumentId: string | null) => void
}) {
  const [filter, setFilter] = useState<CustomerInstrumentListFilter>(NO_LIST_FILTER)
  const [cursors, setCursors] = useState<readonly (string | null)[]>([null])
  const cursor = cursors[cursors.length - 1]
  // H-4: the filter travels to the server, which filters and totals; the screen only shows what it is sent.
  const list = useFinanceRead('customer-instruments',
    [cursor, filter.dueFrom, filter.dueTo, filter.status, filter.bankName],
    (port, scope, signal) => port.listCustomerInstruments(scope, { cursor, filter }, signal), decodeCustomerInstrumentPage)
  const filtered = isFilterActive(filter)

  // An actor without the portfolio grant sees no portfolio at all (the receipts above are theirs to use).
  if (list.state.kind === 'forbidden') return null

  const applyFilter = (next: CustomerInstrumentListFilter) => {
    setFilter(next)
    setCursors([null])
  }

  const body = (() => {
    if (list.state.kind === 'service-unavailable') return <p role="status">{PORTFOLIO_UNAVAILABLE}</p>
    if (list.state.kind !== 'ready') {
      return <StateBlock state={list.state} subject={PORTFOLIO_SUBJECT} onRetry={list.refetch} />
    }
    const page = list.state.data
    if (page.items.length === 0 && cursors.length === 1) {
      return filtered
        ? <StateBlock state={{ kind: 'empty-filtered' }} subject={PORTFOLIO_FILTERED_SUBJECT} />
        : <p role="status">{PORTFOLIO_EMPTY}</p>
    }
    return (
      <WithCurrencyCodes>
        {(codes) => (
          <div className={styles.list}>
            <DataTable
              label={LIST_TABLE_LABEL}
              rows={page.items}
              rowKey={(item) => item.id}
              rowAttributes={(item) => ({ 'data-instrument-status': item.status })}
              columns={[
                { key: 'serial', header: COLUMN.serial, cell: (item) => item.serialNumber, pin: 'start' },
                { key: 'kind', header: COLUMN.kind, cell: (item) => KIND_LABEL[item.kind] },
                { key: 'drawer', header: COLUMN.drawer, cell: (item) => item.drawer },
                { key: 'bank', header: COLUMN.bank, cell: (item) => bankText(item) },
                { key: 'due', header: COLUMN.dueOn, cell: (item) => item.dueOn },
                {
                  key: 'amount',
                  header: COLUMN.amount,
                  align: 'end',
                  cell: (item) => {
                    const amount = amountShown(item.amount)
                    return <span data-amount-kind={amount.kind}>{amountText(amount)}</span>
                  },
                },
                { key: 'currency', header: COLUMN.currency, cell: (item) => currencyShown(item.currencyId, codes) },
                { key: 'status', header: COLUMN.status, cell: (item) => STATUS_LABEL[item.status] },
                {
                  key: 'actions',
                  header: COLUMN.actions,
                  pin: 'end',
                  cell: (item) => (
                    <Button type="button" variant="ghost" size="sm" onClick={() => onSelect(item.id)}
                      aria-label={`${OPEN_INSTRUMENT}: ${item.serialNumber}`}>
                      {OPEN_INSTRUMENT}
                    </Button>
                  ),
                },
              ]}
            />
            <ListFooter totals={page.totals} codes={codes} />
            <div className={styles.actions}>
              {cursors.length > 1 ? (
                <Button type="button" onClick={() => setCursors((trail) => trail.slice(0, -1))}>{PREVIOUS_PAGE}</Button>
              ) : null}
              {page.nextCursor !== null ? (
                <Button type="button" onClick={() => setCursors((trail) => [...trail, page.nextCursor])}>{NEXT_PAGE}</Button>
              ) : null}
            </div>
          </div>
        )}
      </WithCurrencyCodes>
    )
  })()

  return (
    <section aria-labelledby="finance-portfolio-title">
      <h2 id="finance-portfolio-title">{PORTFOLIO_TITLE}</h2>
      <p className={styles.notice}>{PORTFOLIO_NOTICE}</p>
      <ListFilterForm current={filter} onApply={applyFilter} />
      {body}
      <SlipPrint />
      {/* User decision 2026-09-27: the debt closes at collection; the risk is tracked separately (company view). */}
      <CustomerInstrumentRiskBlock party={null} />
      {/* P2-f1c (SINAN-CEVAP 7568133617 madde 1): overdue endorsed instruments, marked paid one command each. */}
      <OverdueEndorsementsPanel />
      {selectedId === null ? null : (
        <CustomerInstrumentDetailPanel key={selectedId} instrumentId={selectedId} onClose={() => onSelect(null)} />
      )}
    </section>
  )
}

function isFilterActive(filter: CustomerInstrumentListFilter): boolean {
  return filter.dueFrom !== null || filter.dueTo !== null || filter.status !== null || filter.bankName !== null
}

function bankText(item: CustomerInstrumentView): string {
  const bank = [item.bankName, item.branchName].filter((part) => part !== null).join(' / ')
  return bank === '' ? NONE : bank
}

/** H-4: the filter form. Only checks what it can say without the server (complete dates, the range's order). */
function ListFilterForm({
  current,
  onApply,
}: {
  readonly current: CustomerInstrumentListFilter
  readonly onApply: (filter: CustomerInstrumentListFilter) => void
}) {
  const [dueFrom, setDueFrom] = useState(current.dueFrom ?? '')
  const [dueTo, setDueTo] = useState(current.dueTo ?? '')
  const [status, setStatus] = useState<CustomerInstrumentStatus | ''>(current.status ?? '')
  const [bank, setBank] = useState(current.bankName ?? '')
  const [message, setMessage] = useState<string | null>(null)

  const submit = (event: FormEvent) => {
    event.preventDefault()
    if ((dueFrom !== '' && !isDateOnly(dueFrom)) || (dueTo !== '' && !isDateOnly(dueTo))) {
      setMessage(LIST_FILTER.invalidDate)
      return
    }
    // ISO dates of the same form order as text; this only stops a request the server would refuse.
    if (dueFrom !== '' && dueTo !== '' && dueFrom > dueTo) {
      setMessage(LIST_FILTER.invalidRange)
      return
    }
    setMessage(null)
    const trimmed = bank.trim()
    onApply({
      dueFrom: dueFrom === '' ? null : dueFrom,
      dueTo: dueTo === '' ? null : dueTo,
      status: status === '' ? null : status,
      bankName: trimmed === '' ? null : trimmed,
    })
  }

  const clear = () => {
    setDueFrom('')
    setDueTo('')
    setStatus('')
    setBank('')
    setMessage(null)
    onApply(NO_LIST_FILTER)
  }

  return (
    <form className={styles.form} aria-label={LIST_FILTER.title} onSubmit={submit} noValidate>
      <TextField id="instrument-filter-due-from" label={LIST_FILTER.dueFrom} value={dueFrom} onChange={setDueFrom} type="date" />
      <TextField id="instrument-filter-due-to" label={LIST_FILTER.dueTo} value={dueTo} onChange={setDueTo} type="date" />
      <Field id="instrument-filter-status" label={LIST_FILTER.status}>
        <select id="instrument-filter-status" value={status}
          onChange={(event) => setStatus(statusOf(event.target.value))}>
          <option value="">{LIST_FILTER.statusAll}</option>
          {CUSTOMER_INSTRUMENT_STATUSES.map((value) => <option key={value} value={value}>{STATUS_LABEL[value]}</option>)}
        </select>
      </Field>
      <TextField id="instrument-filter-bank" label={LIST_FILTER.bank} value={bank} onChange={setBank} />
      {message === null ? null : <p role="alert" className={styles.error}>{message}</p>}
      <div className={styles.actions}>
        <Button type="submit" variant="primary">{LIST_FILTER.apply}</Button>
        {isFilterActive(current) ? <Button type="button" variant="ghost" onClick={clear}>{LIST_FILTER.clear}</Button> : null}
      </div>
      {isFilterActive(current) ? <p className={styles.hint}>{LIST_FILTER.active}</p> : null}
    </form>
  )
}

function statusOf(value: string): CustomerInstrumentStatus | '' {
  return (CUSTOMER_INSTRUMENT_STATUSES as readonly string[]).includes(value) ? value as CustomerInstrumentStatus : ''
}

/** H-4: the server's footer, per currency; the screen adds nothing (AGENTS.md: no total computed in the screen). */
function ListFooter({
  totals,
  codes,
}: {
  readonly totals: readonly CustomerInstrumentListTotal[]
  readonly codes: CurrencyCodes
}) {
  if (totals.length === 0) return null
  return (
    <section aria-label={LIST_FOOTER.title} data-list-footer="">
      <h3>{LIST_FOOTER.title}</h3>
      <DataTable
        label={LIST_FOOTER.label}
        rows={totals}
        rowKey={(total) => total.currencyId}
        columns={[
          { key: 'currency', header: LIST_FOOTER.currency, cell: (total) => currencyShown(total.currencyId, codes) },
          { key: 'count', header: LIST_FOOTER.count, align: 'end', cell: (total) => String(total.count) },
          {
            key: 'amount',
            header: LIST_FOOTER.amount,
            align: 'end',
            cell: (total) => {
              const amount = amountShown(total.amount)
              return <span data-amount-kind={amount.kind}>{amountText(amount)}</span>
            },
          },
          {
            key: 'remaining',
            header: LIST_FOOTER.remaining,
            align: 'end',
            cell: (total) => {
              const remaining = amountShown(total.remaining)
              return <span data-amount-kind={remaining.kind} data-footer-remaining="">{amountText(remaining)}</span>
            },
          },
        ]}
      />
      <p className={styles.hint}>{LIST_FOOTER.notice}</p>
    </section>
  )
}

/** H-4: the entry / exit slip PDFs over a movement date range; the server builds and names the file. */
function SlipPrint() {
  const bound = useFinanceBinding()
  const boundary = useAuthBoundary()
  const [from, setFrom] = useState('')
  const [to, setTo] = useState('')
  const [busy, setBusy] = useState(false)
  const [message, setMessage] = useState<{ readonly text: string; readonly alert: boolean } | null>(null)

  const print = async (direction: CustomerInstrumentSlipDirection) => {
    if (busy || bound === null) return
    if (!isDateOnly(from) || !isDateOnly(to) || from > to) {
      setMessage({ text: SLIP.invalid, alert: true })
      return
    }
    setBusy(true)
    setMessage({ text: SLIP.busy, alert: false })
    const snapshot = boundary.capture()
    const outcome = await downloadCustomerInstrumentSlip(bound.binding.companyId, direction, from, to)
    setBusy(false)
    // #1377 review P3-3: a 401 / 403 is the shell's to decide (session, authority), as for the list reads.
    if (outcome.type === 'refused' && (outcome.status === 401 || outcome.status === 403)) {
      boundary.report(outcome.status, snapshot)
    }
    setMessage(slipMessage(outcome))
  }

  return (
    <section aria-labelledby="finance-instrument-slip-title" className={styles.form}>
      <h3 id="finance-instrument-slip-title">{SLIP.title}</h3>
      <p className={styles.notice}>{SLIP.notice}</p>
      <TextField id="instrument-slip-from" label={SLIP.from} value={from} onChange={setFrom} type="date" />
      <TextField id="instrument-slip-to" label={SLIP.to} value={to} onChange={setTo} type="date" />
      <div className={styles.actions}>
        <Button type="button" disabled={busy || bound === null} onClick={() => void print('Entry')}>{SLIP.entry}</Button>
        <Button type="button" disabled={busy || bound === null} onClick={() => void print('Exit')}>{SLIP.exit}</Button>
      </div>
      {message === null ? null : (
        <p role={message.alert ? 'alert' : 'status'} className={message.alert ? styles.error : undefined}>{message.text}</p>
      )}
    </section>
  )
}

function slipMessage(outcome: SlipPdfOutcome): { readonly text: string; readonly alert: boolean } {
  switch (outcome.type) {
    case 'saved':
      return { text: SLIP.saved(outcome.fileName), alert: false }
    case 'failed':
      return { text: SLIP.failed, alert: true }
    case 'refused':
      if (outcome.status === 401) return { text: SLIP.unauthenticated, alert: true }
      if (outcome.status === 403) return { text: SLIP.denied, alert: true }
      if (outcome.status === 400) return { text: SLIP.invalid, alert: true }
      if (outcome.status === 422 && (outcome.code === SLIP_TOO_MANY_LINES_CODE || outcome.code === SLIP_TOO_LARGE_CODE)) {
        return { text: SLIP.tooMany, alert: true }
      }
      return { text: SLIP.unavailable, alert: true }
  }
}

function CustomerInstrumentDetailPanel({
  instrumentId,
  onClose,
}: {
  readonly instrumentId: string
  readonly onClose: () => void
}) {
  const detail = useFinanceRead('customer-instrument', [instrumentId],
    (port, scope, signal) => port.customerInstrumentDetail(scope, instrumentId, signal),
    (resource, companyId) => {
      const decoded = decodeCustomerInstrumentDetail(resource, companyId)
      return decoded.ok && decoded.value.instrument.id !== instrumentId ? { ok: false } : decoded
    })

  if (detail.state.kind !== 'ready') {
    return <StateBlock state={detail.state} subject={INSTRUMENT_SUBJECT} onRetry={detail.refetch} />
  }
  const { instrument } = detail.state.data
  const title = `${KIND_LABEL[instrument.kind]} · ${instrument.serialNumber}`
  return (
    <section aria-label={title} className={styles.detail} data-instrument-status={instrument.status}>
      <h3>{title}</h3>
      <WithCurrencyCodes>{(codes) => <InstrumentFacts instrument={instrument} codes={codes} />}</WithCurrencyCodes>
      {instrument.status === 'Endorsed' || instrument.status === 'EndorsementSettled'
        ? <p role="note">{ENDORSED_NOTICE}</p>
        : null}
      {instrument.endorseePartyId !== null && instrument.status !== 'Endorsed' && instrument.status !== 'EndorsementSettled'
        ? <p role="note">{ENDORSED_BOUNCED_NOTICE}</p>
        : null}
      {instrument.collectionSourceId === null ? null : (
        <>
          <p role="note">{COLLECTED_NOTICE}</p>
          <p>
            <Link to={receiptDetailPath(instrument.collectionSourceId)}>{OPEN_COLLECTION_SOURCE}</Link>
          </p>
        </>
      )}
      <Movements detail={detail.state.data} />
      {/* P2-f1c (madde 2): an endorsement is distributed to the customer's invoices like a collection. */}
      {instrument.endorseePartyId === null ? null : <EndorsementAllocations instrument={instrument} />}
      <InstrumentActions detail={detail.state.data} />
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

function Movements({ detail }: { readonly detail: CustomerInstrumentDetail }) {
  return (
    <>
      <h4>{MOVEMENTS_TITLE}</h4>
      <ol aria-label={MOVEMENTS_TITLE}>
        {detail.movements.map((movement) => (
          <li key={movement.version}>
            {movement.occurredOn}
            {' — '}
            {movement.fromStatus === null
              ? MOVEMENT_RECEIVED
              : `${STATUS_LABEL[movement.fromStatus]} → ${STATUS_LABEL[movement.toStatus]}`}
            {movement.note === null ? null : ` (${movement.note})`}
          </li>
        ))}
      </ol>
    </>
  )
}

function InstrumentActions({ detail }: { readonly detail: CustomerInstrumentDetail }) {
  const [open, setOpen] = useState<CustomerInstrumentAction | null>(null)
  const [message, setMessage] = useState<string | null>(null)
  const { instrument, availableActions } = detail
  if (availableActions.length === 0 && message === null) return null
  return (
    <div className={styles.command}>
      <div className={styles.actions}>
        {availableActions.map((action) => (
          <button key={action} type="button" aria-pressed={open === action}
            onClick={() => { setOpen(action); setMessage(null) }}>
            {actionLabel(action, instrument.kind)}
          </button>
        ))}
      </div>
      {open === null || !availableActions.includes(open) ? null : open === 'Endorse' ? (
        <EndorseForm key={`${open}-${instrument.version}`} instrument={instrument}
          onDone={(text) => { setOpen(null); setMessage(text) }} onCancel={() => setOpen(null)} />
      ) : (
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
  readonly action: Exclude<CustomerInstrumentAction, 'Endorse'>
  readonly instrument: CustomerInstrumentView
  readonly onDone: (message: string) => void
  readonly onCancel: () => void
}) {
  const command = useInstrumentCommand()
  const banks = useBankAccounts()
  const needsBank = action === 'DepositForCollection' || action === 'Collect'
  // A cheque at the bank is collected into THAT bank account; the server refuses any other.
  const lockedBank = action === 'Collect' ? instrument.treasuryAccountId : null
  const [date, setDate] = useState('')
  const [valueOn, setValueOn] = useState('')
  const [bank, setBank] = useState(lockedBank ?? '')
  const [note, setNote] = useState('')
  const [message, setMessage] = useState<string | null>(null)
  const options = banks.state.kind === 'ready' ? usableBanks(banks.state.data.items, instrument.currencyId) : []

  const submit = async (event: FormEvent) => {
    event.preventDefault()
    if (command.busy) return
    if (!isDateOnly(date) || (needsBank && bank === '') || (valueOn !== '' && !isDateOnly(valueOn))) {
      setMessage(MESSAGE.invalid)
      return
    }
    const outcome = action === 'Collect'
      ? await command.send((port, scope, key) => port.collectCustomerInstrument(scope, key, {
          instrumentId: instrument.id,
          expectedVersion: instrument.version,
          treasuryAccountId: bank,
          collectedOn: date,
          valueOn: valueOn === '' ? null : valueOn,
        }))
      : await command.send((port, scope, key) => port.changeCustomerInstrumentStatus(scope, key, {
          instrumentId: instrument.id,
          expectedVersion: instrument.version,
          transition: action,
          occurredOn: date,
          treasuryAccountId: action === 'DepositForCollection' ? bank : null,
          note: note.trim() === '' ? null : note.trim(),
        }))
    if (outcome.kind === 'done') onDone(`${actionLabel(action, instrument.kind)}: ${MESSAGE.done}`)
    else setMessage(outcome.text)
  }

  return (
    <form className={styles.form} onSubmit={(event) => void submit(event)} noValidate
      aria-label={actionLabel(action, instrument.kind)}>
      <TextField id="instrument-action-date" label={action === 'Collect' ? ACTION_FORM.collectedOn : ACTION_FORM.date}
        value={date} onChange={setDate} type="date" />
      {needsBank ? (
        <Field id="instrument-action-bank" label={ACTION_FORM.bank}>
          <select id="instrument-action-bank" value={bank} disabled={lockedBank !== null}
            onChange={(event) => setBank(event.target.value)}>
            <option value="">{ACTION_FORM.bankPlaceholder}</option>
            {options.map((account) => <option key={account.id} value={account.id}>{account.displayName}</option>)}
          </select>
        </Field>
      ) : null}
      {action === 'Collect' ? (
        <TextField id="instrument-action-value" label={ACTION_FORM.valueOn} value={valueOn} onChange={setValueOn} type="date" />
      ) : (
        <TextField id="instrument-action-note" label={ACTION_FORM.note} value={note} onChange={setNote} />
      )}
      <div className={styles.actions}>
        <button type="submit" disabled={command.busy || !command.ready}>{ACTION_FORM.confirm}</button>
        <button type="button" onClick={onCancel}>{ACTION_FORM.cancel}</button>
      </div>
      {message === null ? null : <p role="status">{message}</p>}
    </form>
  )
}

// ---------------------------------------------------------------------------------
// Endorse (P2-f1a)
// ---------------------------------------------------------------------------------

interface SupplierOption {
  readonly key: string
  readonly partyId: string
  readonly companyAccountId: string
  readonly label: string
}

type SupplierList =
  | { readonly kind: 'loading' }
  | { readonly kind: 'ready'; readonly options: readonly SupplierOption[]; readonly partial: boolean }
  | { readonly kind: 'forbidden' }
  | { readonly kind: 'unavailable' }

const SUPPLIER_PAGE_SIZE = 100

/**
 * The active supplier accounts of the active company (Cari's list, Supplier role, active party and account), never the
 * instrument's own account. The server measures the role again; this list only spares the user a refused request.
 */
function useSuppliers(companyId: string | null, search: string, excludedAccountId: string): SupplierList & { readonly retry: () => void } {
  const boundary = useAuthBoundary()
  const query = useQuery({
    queryKey: ['finance', companyId, 'customer-instrument-endorsees', search],
    enabled: companyId !== null,
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const outcome = await fetchCounterparties({ mode: 'single', companyId }, {
        role: ['Supplier'], partyState: 'active', accountState: 'active', sort: 'legalName', direction: 'asc',
        pageSize: SUPPLIER_PAGE_SIZE, q: search === '' ? undefined : search,
      }, signal)
      if (outcome.type === 'http' && (outcome.status === 401 || outcome.status === 403)) boundary.report(outcome.status, snapshot)
      return outcome
    },
  })
  const retry = () => { void query.refetch() }
  if (query.isPending) return { kind: 'loading', retry }
  const outcome = query.data
  if (outcome?.type === 'http' && (outcome.status === 401 || outcome.status === 403)) return { kind: 'forbidden', retry }
  if (outcome?.type !== 'ok-single') return { kind: 'unavailable', retry }
  return {
    kind: 'ready',
    options: supplierOptions(outcome.data.items, excludedAccountId),
    partial: outcome.data.hasMore,
    retry,
  }
}

function supplierOptions(items: readonly CounterpartyListItem[], excludedAccountId: string): SupplierOption[] {
  return items.filter((item) => item.isActive).flatMap((item) => item.companyAccounts
    .filter((account) => account.isActive && rolesFromFlags(account.roles).includes('Supplier')
      && account.id !== excludedAccountId)
    .map((account) => ({
      key: `${item.id}:${account.id}`,
      partyId: item.id,
      companyAccountId: account.id,
      label: item.tradeName === null ? `${item.code} - ${item.legalName}` : `${item.code} - ${item.legalName} (${item.tradeName})`,
    })))
}

function EndorseForm({
  instrument,
  onDone,
  onCancel,
}: {
  readonly instrument: CustomerInstrumentView
  readonly onDone: (message: string) => void
  readonly onCancel: () => void
}) {
  const command = useInstrumentCommand()
  const bound = useFinanceBinding()
  const [search, setSearch] = useState('')
  const [supplier, setSupplier] = useState('')
  const [date, setDate] = useState('')
  const [note, setNote] = useState('')
  const [message, setMessage] = useState<string | null>(null)
  const suppliers = useSuppliers(bound?.binding.companyId ?? null, search.trim(), instrument.companyAccountId)
  const options = suppliers.kind === 'ready' ? suppliers.options : []
  const label = actionLabel('Endorse', instrument.kind)

  const submit = async (event: FormEvent) => {
    event.preventDefault()
    if (command.busy) return
    const chosen = options.find((option) => option.key === supplier)
    if (chosen === undefined || !isDateOnly(date)) {
      setMessage(MESSAGE.invalid)
      return
    }
    const request: CustomerInstrumentEndorseRequest = {
      instrumentId: instrument.id,
      expectedVersion: instrument.version,
      endorseePartyId: chosen.partyId,
      endorseeCompanyAccountId: chosen.companyAccountId,
      endorsedOn: date,
      note: note.trim() === '' ? null : note.trim(),
    }
    const fingerprint = JSON.stringify(request)
    const outcome = await command.send((port, scope, key) => port.endorseCustomerInstrument(scope, key, request), {
      claim: (binding) => claimEndorseKey(endorseKeyStoreKey(binding, instrument.id), fingerprint),
      release: (key) => {
        if (bound !== null) releaseEndorseKey(endorseKeyStoreKey(bound.binding, instrument.id), key)
      },
    })
    if (outcome.kind === 'done') onDone(`${label}: ${MESSAGE.done}`)
    else setMessage(outcome.text)
  }

  const supplierState = (() => {
    switch (suppliers.kind) {
      case 'loading':
        return <p role="status">{ENDORSE_FORM.suppliersLoading}</p>
      case 'forbidden':
        return <p role="status">{ENDORSE_FORM.suppliersForbidden}</p>
      case 'unavailable':
        return (
          <p role="status">
            {ENDORSE_FORM.suppliersUnavailable}{' '}
            <button type="button" onClick={suppliers.retry}>{ENDORSE_FORM.retry}</button>
          </p>
        )
      default:
        if (suppliers.options.length === 0) return <p role="status">{ENDORSE_FORM.suppliersEmpty}</p>
        return suppliers.partial ? <p role="status">{ENDORSE_FORM.suppliersPartial}</p> : null
    }
  })()

  return (
    <form className={styles.form} onSubmit={(event) => void submit(event)} noValidate aria-label={label}>
      <p className={styles.notice}>{ENDORSE_FORM.currency}</p>
      <TextField id="instrument-endorse-search" label={ENDORSE_FORM.search} value={search} onChange={setSearch} />
      <Field id="instrument-endorse-supplier" label={ENDORSE_FORM.supplier}>
        <select id="instrument-endorse-supplier" value={options.some((option) => option.key === supplier) ? supplier : ''}
          disabled={options.length === 0} onChange={(event) => setSupplier(event.target.value)}>
          <option value="">{ENDORSE_FORM.supplierPlaceholder}</option>
          {options.map((option) => <option key={option.key} value={option.key}>{option.label}</option>)}
        </select>
      </Field>
      {supplierState}
      <TextField id="instrument-endorse-date" label={ENDORSE_FORM.date} value={date} onChange={setDate} type="date" />
      <TextField id="instrument-endorse-note" label={ACTION_FORM.note} value={note} onChange={setNote} />
      <div className={styles.actions}>
        <button type="submit" disabled={command.busy || !command.ready}>{ACTION_FORM.confirm}</button>
        <button type="button" onClick={onCancel}>{ACTION_FORM.cancel}</button>
      </div>
      {message === null ? null : <p role="status">{message}</p>}
    </form>
  )
}
