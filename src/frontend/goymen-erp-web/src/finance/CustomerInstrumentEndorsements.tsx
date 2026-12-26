/**
 * P2-f1c (SINAN-CEVAP 7568133617 maddeler 1 ve 2) — two pieces of the customer cheque / note portfolio:
 *
 * - `OverdueEndorsementsPanel`: the endorsed instruments whose due date is before the chosen day and that are not yet
 *   marked paid, with a bulk "paid" action. The bulk request is only a carrier: the SERVER settles each instrument as its
 *   own status change and answers each one's outcome, which the panel lists one by one (never one shared verdict).
 * - `EndorsementAllocations`: the endorsement as an allocatable source, like a collection — its allocations to the
 *   customer's open invoice items, what is still unallocated (the server's figure, never computed here), a form to
 *   allocate and an explicit release. A dishonour of the endorsed instrument reverses them on the server.
 *   P2-f1d (SINAN-CEVAP 7578572430 madde 1): an item in another currency is allocated like a cross-currency receipt; the
 *   user names the amount and its (foreign) currency, the server converts it at the endorsement day's TCMB forex selling
 *   rate and answers both sides and the rate, which the table shows as given (never converted here).
 *
 * Every command keeps its Idempotency-Key until a definite answer (ADR-011), so a resend after "no answer" is the same
 * attempt; a definite answer retires it.
 */

import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useRef, useState, type FormEvent } from 'react'
import type { AmountView, Decoded } from './contract'
import { WithCurrencyCodes, crossAmountCurrencies, currencyShown } from './currencyCodes'
import {
  decodeCustomerInstrumentAllocationCommandResult,
  decodeCustomerInstrumentAllocationPage,
  decodeCustomerInstrumentBulkSettleResult,
  decodeCustomerInstrumentOverdueEndorsementPage,
  type CustomerInstrumentAllocationCommandResult,
  type CustomerInstrumentAllocationView,
  type CreateCustomerInstrumentAllocationRequest,
  type ReleaseCustomerInstrumentAllocationRequest,
  type CustomerInstrumentBulkSettleRequest,
  type CustomerInstrumentBulkSettleResult,
  type CustomerInstrumentSettlementItem,
  type CustomerInstrumentView,
} from './customerInstrumentContract'
import {
  EMPTY_EVIDENCE,
  SettlementEvidenceFields,
  evidenceOf,
  type EvidenceDraft,
} from './CustomerInstrumentSettlementEvidence'
import {
  ACTION_FORM,
  ALLOCATION,
  COLUMN,
  EVIDENCE,
  ISSUE_TEXT,
  KIND_LABEL,
  MESSAGE,
  OVERDUE,
  RELEASE_KIND_LABEL,
  openItemChoiceLabel,
} from './customerInstrumentText'
import { isDateOnly } from './dateOnly'
import { parseAmountInput } from './decimalText'
import { useFinanceBinding, useFinancePort, useFinanceRead } from './financePort'
import { fetchOpenItem, fetchOpenItems } from './openItemReadHttp'
import type { OpenItem } from './openItemReadContract'
import type { FinanceReceiptPort, FinanceScope, PortReply } from './port'
import { amountShown, amountText } from './sourceView'
import { StateBlock } from '../shell/StateBlock'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import styles from './Finance.module.css'

/** The browser's own calendar day (as the risk view): "today" is the user's today, not the server's UTC day. */
function today(): string {
  const now = new Date()
  const pad = (value: number) => String(value).padStart(2, '0')
  return `${now.getFullYear()}-${pad(now.getMonth() + 1)}-${pad(now.getDate())}`
}

function issuesText(issues: readonly { readonly code: string }[]): string {
  const texts = issues.map((issue) => ISSUE_TEXT[issue.code] ?? issue.code)
  return texts.length === 0 ? MESSAGE.refused : `${MESSAGE.refused}: ${texts.join(' ')}`
}

function outcomeText(outcome: string, issues: readonly { readonly code: string }[]): string {
  switch (outcome) {
    case 'Denied':
      return MESSAGE.denied
    case 'Unavailable':
      return MESSAGE.unavailable
    case 'VersionConflict':
    case 'IdempotencyConflict':
      return issues.length === 0 ? MESSAGE.conflict : issuesText(issues)
    default:
      return issuesText(issues)
  }
}

type Answer<T> = { readonly kind: 'answer'; readonly value: T } | { readonly kind: 'unknown' } | { readonly kind: 'unbound' }

/**
 * One command at a time with a key that survives an unknown outcome; a definite (decodable) answer retires it. The
 * portfolio's reads are refreshed after every definite answer.
 */
function useKeyedCommand<T>(decode: (body: unknown, companyId: string) => Decoded<T>) {
  const port = useFinancePort()
  const bound = useFinanceBinding()
  const queryClient = useQueryClient()
  const key = useRef<string | null>(null)
  const [busy, setBusy] = useState(false)

  const send = async (call: (port: FinanceReceiptPort, scope: FinanceScope, key: string) => Promise<PortReply>)
    : Promise<Answer<T>> => {
    if (port === null || bound === null) return { kind: 'unbound' }
    const companyId = bound.binding.companyId
    const sentKey = (key.current ??= globalThis.crypto.randomUUID())
    setBusy(true)
    let reply: PortReply
    try {
      reply = await call(port, { companyId }, sentKey)
    } catch {
      reply = { kind: 'no-reply' }
    } finally {
      setBusy(false)
    }
    if (reply.kind === 'no-reply') return { kind: 'unknown' }
    const decoded = decode(reply.body, companyId)
    if (!decoded.ok) return { kind: 'unknown' }
    key.current = null
    await queryClient.invalidateQueries({
      predicate: (query) => query.queryKey[1] === 'finance' && typeof query.queryKey[2] === 'string'
        && query.queryKey[2].startsWith('customer-instrument'),
    })
    return { kind: 'answer', value: decoded.value }
  }

  return { send, busy, ready: port !== null && bound !== null }
}

// ---------------------------------------------------------------------------------
// Overdue endorsed instruments (madde 1)
// ---------------------------------------------------------------------------------

/**
 * #1292 review A P2-2: a definite bulk answer refreshes the list, settled rows leave it and the form remounts (its key is
 * the listed versions) or disappears; the answer is therefore kept HERE, outside the form, with the serials it named.
 */
type BulkAnswer =
  | { readonly kind: 'result'; readonly result: CustomerInstrumentBulkSettleResult; readonly serials: ReadonlyMap<string, string> }
  | { readonly kind: 'refused'; readonly message: string }

export function OverdueEndorsementsPanel() {
  const [asOf, setAsOf] = useState(today)
  const [answer, setAnswer] = useState<BulkAnswer | null>(null)
  const valid = isDateOnly(asOf)
  const list = useFinanceRead('customer-instrument-overdue', [valid ? asOf : null],
    (port, scope, signal) => port.overdueEndorsements(scope, { asOf }, signal),
    (resource, companyId) => decodeCustomerInstrumentOverdueEndorsementPage(resource, companyId, asOf))

  // Without the portfolio grant there is no list at all (as the portfolio itself).
  if (list.state.kind === 'forbidden') return null

  const body = (() => {
    if (!valid) return null
    if (list.state.kind !== 'ready') return <StateBlock state={list.state} subject={OVERDUE.subject} onRetry={list.refetch} />
    const page = list.state.data
    if (page.items.length === 0) return <p role="status">{OVERDUE.empty}</p>
    return <OverdueSettlementForm key={`${page.asOf}-${page.items.map((item) => item.version).join('.')}`} items={page.items}
      windowFull={page.windowFull} defaultDate={page.asOf} onAnswer={setAnswer} />
  })()

  return (
    <section aria-label={OVERDUE.title} className={styles.detail}>
      <h2>{OVERDUE.title}</h2>
      <p className={styles.notice}>{OVERDUE.notice}</p>
      <div className={styles.field}>
        <label htmlFor="overdue-endorsements-as-of">{OVERDUE.asOf}</label>
        <input id="overdue-endorsements-as-of" type="date" value={asOf} onChange={(event) => {
          // #1292 review A P3: a bulk answer belongs to the list it was made from; another day clears it.
          setAsOf(event.target.value)
          setAnswer(null)
        }} />
      </div>
      {answer === null ? null : answer.kind === 'refused' ? <p role="status">{answer.message}</p> : (
        <div role="status" aria-label={OVERDUE.resultTitle}>
          <h3>{OVERDUE.resultTitle}</h3>
          <ul>
            {answer.result.items.map((item) => (
              <li key={item.instrumentId} data-outcome={item.outcome}>
                {answer.serials.get(item.instrumentId) ?? item.instrumentId}
                {': '}
                {item.outcome === 'Succeeded'
                  ? (item.isReplay ? OVERDUE.replayed : OVERDUE.succeeded)
                  : outcomeText(item.outcome, item.issues)}
              </li>
            ))}
          </ul>
        </div>
      )}
      {body}
    </section>
  )
}

function OverdueSettlementForm({
  items,
  windowFull,
  defaultDate,
  onAnswer,
}: {
  readonly items: readonly CustomerInstrumentView[]
  readonly windowFull: boolean
  readonly defaultDate: string
  readonly onAnswer: (answer: BulkAnswer | null) => void
}) {
  const [selected, setSelected] = useState<ReadonlySet<string>>(new Set())
  const [date, setDate] = useState(defaultDate)
  const [note, setNote] = useState('')
  const [message, setMessage] = useState<string | null>(null)
  // FNS-D276: every selected instrument carries its own document (the same document never verifies two).
  const [drafts, setDrafts] = useState<ReadonlyMap<string, EvidenceDraft>>(new Map())
  // #1292 review A/B P3-1: an unknown outcome keeps the FIRST request (selection, versions, date, note) with its key, so
  // the resend is the same request and replays instead of a request-level conflict; the inputs stay frozen meanwhile.
  const [pending, setPending] = useState<CustomerInstrumentBulkSettleRequest | null>(null)
  const requested = useRef<readonly string[]>([])
  const command = useKeyedCommand((body, companyId) =>
    decodeCustomerInstrumentBulkSettleResult(body, companyId, requested.current))
  const serials = new Map(items.map((item) => [item.id, item.serialNumber]))

  const toggle = (id: string) => setSelected((current) => {
    const next = new Set(current)
    if (next.has(id)) next.delete(id)
    else next.add(id)
    return next
  })

  const submit = async (event: FormEvent) => {
    event.preventDefault()
    if (command.busy) return
    let request = pending
    if (request === null) {
      const chosen = items.filter((item) => selected.has(item.id))
      if (chosen.length === 0) {
        setMessage(OVERDUE.nothingSelected)
        return
      }
      if (!isDateOnly(date)) {
        setMessage(MESSAGE.invalid)
        return
      }
      const settlementItems: CustomerInstrumentSettlementItem[] = []
      for (const item of chosen) {
        const evidence = evidenceOf(drafts.get(item.id) ?? EMPTY_EVIDENCE)
        if (!evidence.ok) {
          setMessage(`${item.serialNumber}: ${evidence.message}`)
          return
        }
        settlementItems.push({ instrumentId: item.id, expectedVersion: item.version, evidence: evidence.evidence })
      }
      request = {
        occurredOn: date,
        items: settlementItems,
        note: note.trim() === '' ? null : note.trim(),
      }
    }
    const sent = request
    requested.current = sent.items.map((item) => item.instrumentId)
    onAnswer(null)
    const answer = await command.send((port, scope, key) => port.settleEndorsements(scope, key, sent))
    setPending(answer.kind === 'unknown' ? sent : null)
    if (answer.kind === 'unbound') setMessage(MESSAGE.unavailable)
    else if (answer.kind === 'unknown') setMessage(MESSAGE.unknown)
    else {
      setMessage(null)
      onAnswer(answer.value.outcome !== 'Succeeded'
        ? { kind: 'refused', message: outcomeText(answer.value.outcome, answer.value.issues) }
        : { kind: 'result', result: answer.value, serials })
    }
  }

  const locked = pending !== null
  return (
    <>
      <form className={styles.form} onSubmit={(event) => void submit(event)} noValidate aria-label={OVERDUE.submit}>
        <WithCurrencyCodes>
          {(codes) => (
            <table>
              <caption>{OVERDUE.caption}</caption>
              <thead>
                <tr>
                  <th scope="col">
                    <input type="checkbox" aria-label={OVERDUE.selectAll} checked={selected.size === items.length} disabled={locked}
                      onChange={(event) => setSelected(event.target.checked ? new Set(items.map((item) => item.id)) : new Set())} />
                  </th>
                  <th scope="col">{COLUMN.serial}</th>
                  <th scope="col">{COLUMN.kind}</th>
                  <th scope="col">{COLUMN.drawer}</th>
                  <th scope="col">{COLUMN.dueOn}</th>
                  <th scope="col">{COLUMN.amount}</th>
                  <th scope="col">{COLUMN.currency}</th>
                </tr>
              </thead>
              <tbody>
                {items.map((item) => {
                  const amount = amountShown(item.amount)
                  return (
                    <tr key={item.id}>
                      <td>
                        <input type="checkbox" aria-label={`${OVERDUE.select}: ${item.serialNumber}`}
                          checked={selected.has(item.id)} disabled={locked} onChange={() => toggle(item.id)} />
                      </td>
                      <th scope="row">{item.serialNumber}</th>
                      <td>{KIND_LABEL[item.kind]}</td>
                      <td>{item.drawer}</td>
                      <td>{item.dueOn}</td>
                      <td data-amount-kind={amount.kind}>{amountText(amount)}</td>
                      <td>{currencyShown(item.currencyId, codes)}</td>
                    </tr>
                  )
                })}
              </tbody>
            </table>
          )}
        </WithCurrencyCodes>
        {windowFull ? <p role="note">{OVERDUE.windowFull}</p> : null}
        {selected.size === 0 ? null : <p className={styles.notice}>{EVIDENCE.notice}</p>}
        {items.filter((item) => selected.has(item.id)).map((item) => (
          <SettlementEvidenceFields key={item.id} idPrefix={`overdue-evidence-${item.id}`}
            legend={EVIDENCE.itemLegend(item.serialNumber)} draft={drafts.get(item.id) ?? EMPTY_EVIDENCE} readOnly={locked}
            onChange={(draft) => setDrafts((current) => new Map(current).set(item.id, draft))} />
        ))}
        <div className={styles.field}>
          <label htmlFor="overdue-endorsements-date">{OVERDUE.occurredOn}</label>
          <input id="overdue-endorsements-date" type="date" value={date} readOnly={locked}
            onChange={(event) => setDate(event.target.value)} />
        </div>
        <div className={styles.field}>
          <label htmlFor="overdue-endorsements-note">{OVERDUE.note}</label>
          <input id="overdue-endorsements-note" value={note} readOnly={locked} onChange={(event) => setNote(event.target.value)} />
        </div>
        <div className={styles.actions}>
          <button type="submit" disabled={command.busy || !command.ready}>
            {command.busy ? OVERDUE.submitting : OVERDUE.submit}
          </button>
        </div>
        {message === null ? null : <p role="status">{message}</p>}
      </form>
    </>
  )
}

// ---------------------------------------------------------------------------------
// Endorsement allocations (madde 2)
// ---------------------------------------------------------------------------------

export function EndorsementAllocations({ instrument }: { readonly instrument: CustomerInstrumentView }) {
  const page = useFinanceRead('customer-instrument-allocations', [instrument.id, instrument.version],
    (port, scope, signal) => port.customerInstrumentAllocations(scope, instrument.id, signal),
    (resource, companyId) => decodeCustomerInstrumentAllocationPage(resource, companyId, instrument.id))
  const [message, setMessage] = useState<string | null>(null)

  // Without the allocation read grant the section is not shown (the endorsement itself is the portfolio's).
  if (page.state.kind === 'forbidden') return null
  if (page.state.kind !== 'ready') {
    return <StateBlock state={page.state} subject={ALLOCATION.subject} onRetry={page.refetch} />
  }
  const data = page.state.data
  const allocatable = data.instrumentStatus === 'Endorsed' || data.instrumentStatus === 'EndorsementSettled'
  // #1292 review A P2-1: every amount as disclosed by the server (the instrument amount grant), never computed here.
  const shown = (view: AmountView) => amountText(amountShown(view))
  const unallocated = data.unallocatedAmount
  const left = unallocated.disclosure !== 'Visible' || /[1-9]/.test(unallocated.money.amount)
  return (
    <section aria-label={ALLOCATION.title}>
      <h4>{ALLOCATION.title}</h4>
      <p className={styles.notice}>{ALLOCATION.notice}</p>
      <dl className={styles.facts}>
        <div>
          <dt>{ALLOCATION.original}</dt>
          <dd data-amount-kind={amountShown(data.originalAmount).kind}>{shown(data.originalAmount)}</dd>
        </div>
        <div>
          <dt>{ALLOCATION.unallocated}</dt>
          <dd data-unallocated={unallocated.disclosure === 'Visible' ? unallocated.money.amount : unallocated.disclosure}>
            {shown(unallocated)}
          </dd>
        </div>
      </dl>
      {data.items.length === 0 ? <p role="status">{ALLOCATION.empty}</p> : (
        <WithCurrencyCodes>
          {(codes) => (
            <table>
              <caption>{ALLOCATION.caption}</caption>
              <thead>
                <tr>
                  <th scope="col">{ALLOCATION.columnOpenItem}</th>
                  <th scope="col">{ALLOCATION.columnDate}</th>
                  <th scope="col">{ALLOCATION.columnAmount}</th>
                  <th scope="col">{ALLOCATION.columnItemSide}</th>
                  <th scope="col">{ALLOCATION.columnStatus}</th>
                  <th scope="col">{ALLOCATION.columnAction}</th>
                </tr>
              </thead>
              <tbody>
                {data.items.map((allocation) => (
                  <AllocationRow key={allocation.id} allocation={allocation} amount={shown(allocation.amount)}
                    itemSide={allocation.itemCurrencyId === null || allocation.itemAmount === null
                      ? '—'
                      : `${shown(allocation.itemAmount)} ${currencyShown(allocation.itemCurrencyId, codes)} · `
                        + ALLOCATION.rate(allocation.exchangeRate ?? '', allocation.rateDay ?? '')}
                    onDone={setMessage} />
                ))}
              </tbody>
            </table>
          )}
        </WithCurrencyCodes>
      )}
      {allocatable && left
        ? <AllocateForm key={`${data.instrumentVersion}-${data.items.length}`} instrument={instrument}
            instrumentVersion={data.instrumentVersion} onDone={setMessage} />
        : null}
      {message === null ? null : <p role="status">{message}</p>}
    </section>
  )
}

function AllocationRow({
  allocation,
  amount,
  itemSide,
  onDone,
}: {
  readonly allocation: CustomerInstrumentAllocationView
  readonly amount: string
  readonly itemSide: string
  readonly onDone: (message: string) => void
}) {
  const [open, setOpen] = useState(false)
  return (
    <tr data-allocation-status={allocation.status}>
      <th scope="row">{`…${allocation.openItemId.slice(-8)}`}</th>
      <td>{allocation.economicDate}</td>
      <td>{amount}</td>
      <td data-item-currency={allocation.itemCurrencyId ?? ''}>{itemSide}</td>
      <td>
        {allocation.status === 'Active' ? ALLOCATION.active
          : `${RELEASE_KIND_LABEL[allocation.releaseKind ?? 'Command']} (${allocation.releaseEconomicDate ?? ''})`}
      </td>
      <td>
        {allocation.status !== 'Active' ? null : open
          ? <ReleaseForm allocation={allocation} onDone={(text) => { setOpen(false); onDone(text) }}
              onCancel={() => setOpen(false)} />
          : <button type="button" onClick={() => setOpen(true)}>{ALLOCATION.release}</button>}
      </td>
    </tr>
  )
}

function ReleaseForm({
  allocation,
  onDone,
  onCancel,
}: {
  readonly allocation: CustomerInstrumentAllocationView
  readonly onDone: (message: string) => void
  readonly onCancel: () => void
}) {
  const command = useKeyedCommand(decodeCustomerInstrumentAllocationCommandResult)
  const bound = useFinanceBinding()
  const [reason, setReason] = useState('')
  const [date, setDate] = useState('')
  const [message, setMessage] = useState<string | null>(null)
  // #1292 review B P3-2: an unknown outcome keeps the FIRST payload (the item version included) with its key, so the
  // resend is the same request and replays; the inputs stay frozen until a definite answer.
  const [pending, setPending] = useState<ReleaseCustomerInstrumentAllocationRequest | null>(null)

  const submit = async (event: FormEvent) => {
    event.preventDefault()
    if (command.busy || bound === null) return
    let request = pending
    if (request === null) {
      if (reason.trim() === '' || !isDateOnly(date)) {
        setMessage(MESSAGE.invalid)
        return
      }
      // The item's current version is the server's: read it right before the first request (never guessed here).
      const item = await fetchOpenItemVersion(bound.binding.companyId, allocation.openItemId)
      if (item === null) {
        setMessage(ALLOCATION.openItemsUnavailable)
        return
      }
      request = {
        allocationId: allocation.id,
        expectedAllocationVersion: allocation.version,
        expectedOpenItemVersion: item,
        reason: reason.trim(),
        economicDate: date,
      }
    }
    const sent = request
    const answer = await command.send((port, scope, key) => port.releaseCustomerInstrumentAllocation(scope, key, sent))
    setPending(answer.kind === 'unknown' ? sent : null)
    settle(answer, ALLOCATION.released, onDone, setMessage)
  }

  return (
    <form className={styles.form} onSubmit={(event) => void submit(event)} noValidate aria-label={ALLOCATION.release}>
      <div className={styles.field}>
        <label htmlFor={`release-reason-${allocation.id}`}>{ALLOCATION.releaseReason}</label>
        <input id={`release-reason-${allocation.id}`} value={reason} readOnly={pending !== null}
          onChange={(event) => setReason(event.target.value)} />
      </div>
      <div className={styles.field}>
        <label htmlFor={`release-date-${allocation.id}`}>{ALLOCATION.releaseDate}</label>
        <input id={`release-date-${allocation.id}`} type="date" value={date} readOnly={pending !== null}
          onChange={(event) => setDate(event.target.value)} />
      </div>
      <div className={styles.actions}>
        <button type="submit" disabled={command.busy || !command.ready}>{ACTION_FORM.confirm}</button>
        <button type="button" onClick={onCancel}>{ACTION_FORM.cancel}</button>
      </div>
      {message === null ? null : <p role="status">{message}</p>}
    </form>
  )
}

function settle(answer: Answer<CustomerInstrumentAllocationCommandResult>, done: string,
  onDone: (message: string) => void, setMessage: (message: string) => void) {
  if (answer.kind === 'unbound') setMessage(MESSAGE.unavailable)
  else if (answer.kind === 'unknown') setMessage(MESSAGE.unknown)
  else if (answer.value.outcome === 'Succeeded') onDone(done)
  else setMessage(outcomeText(answer.value.outcome, answer.value.issues))
}

async function fetchOpenItemVersion(companyId: string, openItemId: string): Promise<string | null> {
  const outcome = await fetchOpenItem(companyId, openItemId)
  return outcome.type === 'ok-single' ? outcome.data.version : null
}

/**
 * The customer's open receivable items (P2-f1d: in any currency — another currency is a cross-currency allocation), one
 * server page at a time (newest first). The screen only filters what the server listed; the allocation command checks
 * every rule again (a pair of two foreign currencies, for example, is refused there).
 */
function useCustomerOpenItems(companyId: string | null, instrument: CustomerInstrumentView, cursor: string | null) {
  const boundary = useAuthBoundary()
  return useQuery({
    queryKey: ['finance', companyId, 'customer-instrument-open-items', instrument.id, cursor],
    enabled: companyId !== null,
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const outcome = await fetchOpenItems(companyId ?? '', cursor, signal)
      if (outcome.type === 'http' && (outcome.status === 401 || outcome.status === 403)) boundary.report(outcome.status, snapshot)
      return outcome
    },
  })
}

function matches(item: OpenItem, instrument: CustomerInstrumentView): boolean {
  return item.direction === 'Receivable' && item.status === 'Open' && item.partyId === instrument.partyId
    && item.companyAccountId === instrument.companyAccountId
}

function AllocateForm({
  instrument,
  instrumentVersion,
  onDone,
}: {
  readonly instrument: CustomerInstrumentView
  readonly instrumentVersion: string
  readonly onDone: (message: string) => void
}) {
  const bound = useFinanceBinding()
  const command = useKeyedCommand(decodeCustomerInstrumentAllocationCommandResult)
  const [cursor, setCursor] = useState<string | null>(null)
  const [openItemId, setOpenItemId] = useState('')
  const [amount, setAmount] = useState('')
  const [date, setDate] = useState('')
  const [reason, setReason] = useState('')
  const [amountCurrencyId, setAmountCurrencyId] = useState('')
  const [message, setMessage] = useState<string | null>(null)
  // #1292 review B P3-2: an unknown outcome keeps the first payload (its allocation id and item version) with its key.
  const [pending, setPending] = useState<CreateCustomerInstrumentAllocationRequest | null>(null)
  const items = useCustomerOpenItems(bound?.binding.companyId ?? null, instrument, cursor)
  const outcome = items.data
  const options = outcome?.type === 'ok-single' ? outcome.data.items.filter((item) => matches(item, instrument)) : []
  const nextCursor = outcome?.type === 'ok-single' ? outcome.data.nextCursor : null
  const selectedItem = options.find((item) => item.id === openItemId)
  // P2-f1d: another currency than the instrument's is a cross-currency pair; the user names which side the amount is in.
  const crossCurrency = selectedItem !== undefined && selectedItem.currencyId !== instrument.currencyId
  // #1306 review P3: only the foreign side of a TRY / foreign pair is offered (the server refuses the TRY side).
  const amountCurrencies = selectedItem === undefined ? [] : crossAmountCurrencies(instrument.currencyId, selectedItem.currencyId)

  const submit = async (event: FormEvent) => {
    event.preventDefault()
    if (command.busy) return
    let request = pending
    if (request === null) {
      const chosen = options.find((item) => item.id === openItemId)
      const parsed = parseAmountInput(amount)
      const cross = chosen !== undefined && chosen.currencyId !== instrument.currencyId
      if (chosen === undefined || !parsed.ok || !isDateOnly(date) || reason.trim() === ''
        || (cross && !crossAmountCurrencies(instrument.currencyId, chosen.currencyId).includes(amountCurrencyId))) {
        setMessage(MESSAGE.invalid)
        return
      }
      request = {
        allocationId: globalThis.crypto.randomUUID(),
        instrumentId: instrument.id,
        expectedInstrumentVersion: instrumentVersion,
        openItemId: chosen.id,
        expectedOpenItemVersion: chosen.version,
        amount: parsed.wire,
        reason: reason.trim(),
        economicDate: date,
        ...(cross ? { amountCurrencyId } : {}),
      }
    }
    const sent = request
    const answer = await command.send((port, scope, key) => port.allocateCustomerInstrument(scope, key, sent))
    setPending(answer.kind === 'unknown' ? sent : null)
    settle(answer, ALLOCATION.done, onDone, setMessage)
  }

  const listState = (() => {
    if (items.isPending) return <p role="status">{ALLOCATION.openItemsLoading}</p>
    if (outcome?.type !== 'ok-single') return <p role="status">{ALLOCATION.openItemsUnavailable}</p>
    return options.length === 0 ? <p role="status">{ALLOCATION.openItemsEmpty}</p> : null
  })()

  return (
    <WithCurrencyCodes>
      {(codes) => (
        <form className={styles.form} onSubmit={(event) => void submit(event)} noValidate aria-label={ALLOCATION.submit}>
          <div className={styles.field}>
            <label htmlFor="endorsement-allocation-item">{ALLOCATION.openItem}</label>
            <select id="endorsement-allocation-item" value={options.some((item) => item.id === openItemId) ? openItemId : ''}
              disabled={options.length === 0 || pending !== null} onChange={(event) => setOpenItemId(event.target.value)}>
              <option value="">{ALLOCATION.openItemPlaceholder}</option>
              {options.map((item) => {
                const outstanding = amountShown(item.outstandingAmount)
                return (
                  <option key={item.id} value={item.id}>
                    {openItemChoiceLabel(item.dueOn, `${amountText(outstanding)} ${currencyShown(item.currencyId, codes)}`)}
                  </option>
                )
              })}
            </select>
          </div>
          {!crossCurrency || selectedItem === undefined ? null : (
            <div className={styles.field}>
              <label htmlFor="endorsement-allocation-amount-currency">{ALLOCATION.amountCurrency}</label>
              <select id="endorsement-allocation-amount-currency" value={amountCurrencyId} disabled={pending !== null}
                aria-describedby="endorsement-allocation-amount-currency-hint"
                onChange={(event) => setAmountCurrencyId(event.target.value)}>
                <option value="">{ALLOCATION.amountCurrency}</option>
                {amountCurrencies.map((currencyId) => (
                  <option key={currencyId} value={currencyId}>{currencyShown(currencyId, codes)}</option>
                ))}
              </select>
              <p id="endorsement-allocation-amount-currency-hint" className={styles.notice}>{ALLOCATION.amountCurrencyHint}</p>
            </div>
          )}
          {listState}
          {nextCursor === null ? null : (
            <button type="button" onClick={() => setCursor(nextCursor)}>{ALLOCATION.openItemsMore}</button>
          )}
          <div className={styles.field}>
            <label htmlFor="endorsement-allocation-amount">{ALLOCATION.amount}</label>
            <input id="endorsement-allocation-amount" value={amount} readOnly={pending !== null} onChange={(event) => setAmount(event.target.value)} />
          </div>
          <div className={styles.field}>
            <label htmlFor="endorsement-allocation-date">{ALLOCATION.date}</label>
            <input id="endorsement-allocation-date" type="date" value={date} readOnly={pending !== null} onChange={(event) => setDate(event.target.value)} />
          </div>
          <div className={styles.field}>
            <label htmlFor="endorsement-allocation-reason">{ALLOCATION.reason}</label>
            <input id="endorsement-allocation-reason" value={reason} readOnly={pending !== null} onChange={(event) => setReason(event.target.value)} />
          </div>
          <div className={styles.actions}>
            <button type="submit" disabled={command.busy || !command.ready}>{ALLOCATION.submit}</button>
          </div>
          {message === null ? null : <p role="status">{message}</p>}
        </form>
      )}
    </WithCurrencyCodes>
  )
}
