/**
 * The first-release party ledger (cari hesap ekstresi) — one party account's RECORDED Finance facts in a date range.
 *
 * - The range lives in the URL (`partyLedgerPath`): picking it pushes ONE history entry, so opening a row's source and
 *   coming back keeps the range, and reopening the address shows the same ledger.
 * - OPEN-018: there is no carry-forward — the running balance starts at zero on the first day and the screen says so.
 * - OPEN-012: each currency is its own table; nothing is converted or added across currencies.
 * - Amounts, totals and balances are shown only as the server disclosed them (`Redacted` shows no digits and no side).
 * - Each row opens its source on the existing detail screens: a receipt or reversal on F-02, a cheque / note on the
 *   portfolio, a payment on its detail. An admitted open item has no screen yet and is shown by reference.
 *
 * The client computes nothing: sides, balances and totals are the server's.
 */

import { useState, type FormEvent } from 'react'
import { Link } from 'react-router'
import { StateBlock } from '../shell/StateBlock'
import {
  givenInstrumentPath,
  manualBankPaymentDetailPath,
  portfolioInstrumentPath,
  receiptDetailPath,
} from './capabilities'
import type { AmountView } from './contract'
import { WithCurrencyCodes, currencyShown, type CurrencyCodes } from './currencyCodes'
import { isDateOnly } from './dateOnly'
import { formatDecimalTextTr } from './decimalText'
import { useFinanceRead } from './financePort'
import {
  decodePartyBalanceAnswer,
  decodePartyLedgerAnswer,
  type PartyLedgerBalance,
  type PartyLedgerCurrency,
  type PartyLedgerEntry,
  type PartyLedgerTryBalance,
} from './partyLedgerContract'
import {
  TRY_CLOSING,
  TRY_COLUMN,
  TRY_CREDIT,
  TRY_DEBIT,
  TRY_OPENING,
  TRY_RATE_DAY,
  TRY_RATE_DAY_HINT,
  TRY_SUMMARY_TITLE,
  TRY_WITHHELD,
  tryRateLine,
  tryUnavailable,
} from './partyLedgerText'
import {
  BALANCE_COLUMN_BALANCE,
  BALANCE_COLUMN_CREDIT,
  BALANCE_COLUMN_CURRENCY,
  BALANCE_COLUMN_DEBIT,
  BALANCE_COLUMN_OPEN_PAYABLE,
  BALANCE_COLUMN_OPEN_RECEIVABLE,
  BALANCE_EMPTY,
  BALANCE_FORBIDDEN,
  BALANCE_NOTICE,
  BALANCE_TITLE,
  BALANCE_TOO_MANY,
  BALANCE_UNAVAILABLE,
  BALANCE_SIDE_HINT,
  BALANCE_SIDE_SUFFIX,
  CLOSING_BALANCE,
  COLUMN_BALANCE,
  COLUMN_CREDIT,
  COLUMN_DATE,
  COLUMN_DEBIT,
  COLUMN_DUE,
  COLUMN_KIND,
  COLUMN_SOURCE,
  KIND_LABEL,
  LEDGER_EMPTY,
  LEDGER_FORBIDDEN,
  LEDGER_FROM,
  LEDGER_NO_CARRY_FORWARD,
  LEDGER_PERIOD_CARRY,
  LEDGER_OPENING_BALANCE,
  LEDGER_CARRY_SOURCE,
  LEDGER_MIKRO_NOTICE,
  LEDGER_NOTICE,
  LEDGER_PER_CURRENCY,
  LEDGER_RANGE_INVALID,
  LEDGER_REFUSED_INVALID,
  LEDGER_SHOW,
  LEDGER_TITLE,
  LEDGER_TO,
  LEDGER_TOO_MANY,
  LEDGER_UNAVAILABLE,
  OPEN_COLLECTION_RECEIPT,
  OPEN_GIVEN_INSTRUMENT,
  OPEN_INSTRUMENT,
  OPEN_ITEM_NO_SCREEN,
  COMPANY_CARD_SPEND_SOURCE,
  OPENING_BALANCE_SOURCE,
  EXPENSE_PAYMENT_SOURCE,
  OPEN_ORIGINAL,
  OPEN_PAYMENT,
  OPEN_REVERSED_PAYMENT,
  OPEN_RECEIPT,
  OPEN_REVERSAL,
  TOTALS,
  accountReference,
  reference,
} from './partyLedgerText'
import { amountShown, amountText } from './sourceView'
import styles from './Finance.module.css'

export interface PartyLedgerRange {
  readonly from: string
  readonly to: string
}

function isRange(range: PartyLedgerRange): boolean {
  return isDateOnly(range.from) && isDateOnly(range.to) && range.from <= range.to
}

/** A date-only value shown the Turkish way (gg.aa.yyyy); the wire text is never parsed into a Date. */
function dayText(value: string): string {
  const [year, month, day] = value.split('-')
  return `${day}.${month}.${year}`
}

function amountCell(view: AmountView) {
  const shown = amountShown(view)
  return <td data-amount-kind={shown.kind}>{amountText(shown)}</td>
}

function balanceText(balance: PartyLedgerBalance): string {
  const shown = amountText(amountShown(balance.amount))
  return balance.side === null ? shown : `${shown}${BALANCE_SIDE_SUFFIX[balance.side]}`
}

function SourceLinks({ entry }: { readonly entry: PartyLedgerEntry }) {
  switch (entry.kind) {
    case 'ManualReceipt':
      return <Link to={receiptDetailPath(entry.sourceId)}>{`${OPEN_RECEIPT} · ${reference(entry.sourceId)}`}</Link>
    case 'ManualReceiptReversal':
      return (
        <>
          <Link to={receiptDetailPath(entry.sourceId)}>{`${OPEN_REVERSAL} · ${reference(entry.sourceId)}`}</Link>
          {entry.reversesSourceId === null ? null : (
            <>
              {' '}
              <Link to={receiptDetailPath(entry.reversesSourceId)}>
                {`${OPEN_ORIGINAL} · ${reference(entry.reversesSourceId)}`}
              </Link>
            </>
          )}
        </>
      )
    case 'CustomerInstrumentCollection':
      return (
        <>
          {entry.instrumentId === null ? null : (
            <>
              <Link to={portfolioInstrumentPath(entry.instrumentId)}>
                {`${OPEN_INSTRUMENT} · ${reference(entry.instrumentId)}`}
              </Link>{' '}
            </>
          )}
          <Link to={receiptDetailPath(entry.sourceId)}>{`${OPEN_COLLECTION_RECEIPT} · ${reference(entry.sourceId)}`}</Link>
        </>
      )
    case 'CustomerInstrumentEndorsement':
    case 'EndorsedInstrumentToSupplier':
    case 'CustomerInstrumentEndorsementReversal':
    case 'EndorsedInstrumentToSupplierReversal':
    case 'OpeningInstrumentReceivable':
    case 'OpeningInstrumentClosure':
    case 'OpeningInstrumentReopened':
      // P2-f1a: both sides open the endorsed customer instrument in the portfolio (P2-f2: an opening one too).
      return (
        <Link to={portfolioInstrumentPath(entry.sourceId)}>{`${OPEN_INSTRUMENT} · ${reference(entry.sourceId)}`}</Link>
      )
    case 'GivenInstrumentIssue':
    case 'GivenInstrumentReversal':
    case 'OpeningGivenInstrumentDebt':
      return (
        <Link to={givenInstrumentPath(entry.sourceId)}>{`${OPEN_GIVEN_INSTRUMENT} · ${reference(entry.sourceId)}`}</Link>
      )
    case 'ManualBankPayment':
      return <Link to={manualBankPaymentDetailPath(entry.sourceId)}>{`${OPEN_PAYMENT} · ${reference(entry.sourceId)}`}</Link>
    case 'ManualBankPaymentReversal':
      // The reversal's own source is its proposal (no screen of its own); the reversed payment carries the panel.
      return entry.reversesSourceId === null ? null : (
        <Link to={manualBankPaymentDetailPath(entry.reversesSourceId)}>
          {`${OPEN_REVERSED_PAYMENT} · ${reference(entry.reversesSourceId)}`}
        </Link>
      )
    case 'OpenItem':
    case 'PayableOpenItem':
    case 'OpenItemCancellation':
    case 'PayableOpenItemCancellation':
      return <span>{`${OPEN_ITEM_NO_SCREEN} · ${reference(entry.documentId ?? entry.sourceId)}`}</span>
    case 'OpeningBalanceDebit':
    case 'OpeningBalanceCredit':
    case 'OpeningBalanceDebitReversal':
    case 'OpeningBalanceCreditReversal':
      return <span>{`${OPENING_BALANCE_SOURCE} · ${reference(entry.sourceId)}`}</span>
    case 'ExpensePaymentReceivable':
      return <span>{`${EXPENSE_PAYMENT_SOURCE} · ${reference(entry.sourceId)}`}</span>
    case 'CompanyCardPayment':
    case 'CompanyCardPaymentCancellation':
      // KK-1b: the card spend has no screen of its own yet (the company card screen is KK-2).
      return <span>{`${COMPANY_CARD_SPEND_SOURCE} · ${reference(entry.sourceId)}`}</span>
  }
}

/** AG-029: a server TL figure as shown; the wire text is formatted, never computed here. */
function tlText(wire: string): string {
  return `${formatDecimalTextTr(wire) ?? wire} TL`
}

function tryBalanceText(balance: PartyLedgerTryBalance): string {
  return balance.side === 'Zero' ? tlText('0') : `${tlText(balance.amount)}${BALANCE_SIDE_SUFFIX[balance.side]}`
}

/** AG-029: the block's informational TL summary (or why there is none). Nothing is converted or added here. */
function TrySummary({ currency }: { readonly currency: PartyLedgerCurrency }) {
  const summary = currency.tryEquivalent
  if (summary === undefined || (summary.state === 'Calculated' && summary.rate === null)) return null
  if (summary.state === 'Withheld') return <p className={styles.hint} data-ledger-try="Withheld">{TRY_WITHHELD}</p>
  if (summary.state === 'Unavailable') {
    return <p role="status" className={styles.notice} data-ledger-try="Unavailable">
      {tryUnavailable(summary.rateDay === null ? null : dayText(summary.rateDay))}
    </p>
  }
  return (
    <dl className={styles.notice} data-ledger-try="Calculated" aria-label={TRY_SUMMARY_TITLE}>
      <dt>{TRY_SUMMARY_TITLE}</dt>
      <dd>{tryRateLine(dayText(summary.rateDay!), formatDecimalTextTr(summary.rate!) ?? summary.rate!)}</dd>
      {summary.openingBalance ? <><dt>{TRY_OPENING}</dt><dd data-ledger-try-opening>{tryBalanceText(summary.openingBalance)}</dd></> : null}
      <dt>{TRY_DEBIT}</dt><dd data-ledger-try-debit>{tlText(summary.debitTotal!)}</dd>
      <dt>{TRY_CREDIT}</dt><dd data-ledger-try-credit>{tlText(summary.creditTotal!)}</dd>
      <dt>{TRY_CLOSING}</dt><dd data-ledger-try-closing>{tryBalanceText(summary.closingBalance!)}</dd>
    </dl>
  )
}

function CurrencyTable({ currency, codes }: { readonly currency: PartyLedgerCurrency; readonly codes: CurrencyCodes }) {
  const code = currencyShown(currency.currencyId, codes)
  // AG-029: the TL column appears only for a foreign currency whose day rate was found.
  const tl = currency.tryEquivalent?.state === 'Calculated' && currency.tryEquivalent.rate !== null
  return (
    <>
    <table data-ledger-currency={currency.currencyId}>
      <caption>{`${LEDGER_TITLE} — ${code}`}</caption>
      <thead>
        <tr>
          <th scope="col">{COLUMN_DATE}</th>
          <th scope="col">{COLUMN_KIND}</th>
          <th scope="col">{COLUMN_SOURCE}</th>
          <th scope="col">{COLUMN_DUE}</th>
          <th scope="col">{COLUMN_DEBIT}</th>
          <th scope="col">{COLUMN_CREDIT}</th>
          <th scope="col">{COLUMN_BALANCE}</th>
          {tl ? <th scope="col">{TRY_COLUMN}</th> : null}
        </tr>
      </thead>
      <tbody>
        {currency.openingBalance ? <tr data-ledger-opening>
          <th scope="row" colSpan={6}>{LEDGER_OPENING_BALANCE}</th>
          <td data-amount-kind={amountShown(currency.openingBalance.amount).kind}>{balanceText(currency.openingBalance)}</td>
          {tl ? <td /> : null}
        </tr> : null}
        {currency.entries.map((entry) => (
          <tr key={`${entry.kind}:${entry.entryId}`} data-ledger-entry={entry.entryId} data-ledger-kind={entry.kind}>
            <td>{dayText(entry.occurredOn)}</td>
            <th scope="row">{KIND_LABEL[entry.kind]}</th>
            <td><SourceLinks entry={entry} /></td>
            <td>{entry.dueOn === null ? '' : dayText(entry.dueOn)}</td>
            {entry.side === 'Debit' ? amountCell(entry.amount) : <td />}
            {entry.side === 'Credit' ? amountCell(entry.amount) : <td />}
            <td data-ledger-balance data-amount-kind={amountShown(entry.runningBalance.amount).kind}>
              {balanceText(entry.runningBalance)}
            </td>
            {tl ? <td data-ledger-try-amount>{entry.tryAmount === undefined ? '' : tlText(entry.tryAmount)}</td> : null}
          </tr>
        ))}
      </tbody>
      <tfoot>
        <tr data-ledger-totals>
          <th scope="row" colSpan={4}>{TOTALS}</th>
          {amountCell(currency.debitTotal)}
          {amountCell(currency.creditTotal)}
          <td />
          {tl ? <td /> : null}
        </tr>
        <tr data-ledger-closing>
          <th scope="row" colSpan={6}>{CLOSING_BALANCE}</th>
          <td data-amount-kind={amountShown(currency.closingBalance.amount).kind}>{balanceText(currency.closingBalance)}</td>
          {tl ? <td /> : null}
        </tr>
      </tfoot>
    </table>
    <TrySummary currency={currency} />
    </>
  )
}

function LedgerBody({
  partyId,
  companyAccountId,
  range,
  rateDay,
}: {
  readonly partyId: string
  readonly companyAccountId: string
  readonly range: PartyLedgerRange
  readonly rateDay?: string
}) {
  const ledger = useFinanceRead('party-ledger', [partyId, companyAccountId, range.from, range.to, rateDay ?? ''],
    (port, scope, signal) => port.partyLedger(scope, {
      partyId, companyAccountId, from: range.from, to: range.to, ...(rateDay === undefined ? {} : { rateDay }),
    }, signal),
    decodePartyLedgerAnswer)

  if (ledger.state.kind === 'forbidden') return <p role="status">{LEDGER_FORBIDDEN}</p>
  if (ledger.state.kind === 'service-unavailable') return <p role="status">{LEDGER_UNAVAILABLE}</p>
  if (ledger.state.kind !== 'ready') return <StateBlock state={ledger.state} subject={LEDGER_TITLE} onRetry={ledger.refetch} />
  const answer = ledger.state.data
  if (answer.kind === 'refused') {
    return <p role="alert">{answer.refusal === 'TooManyEntries' ? LEDGER_TOO_MANY : LEDGER_REFUSED_INVALID}</p>
  }
  return (
    <WithCurrencyCodes>
      {(codes) => (
        <div className={styles.ledger}>
          <p className={styles.notice} data-ledger-carry-forward={answer.ledger.carryForward}>
            <strong>{answer.ledger.periodCarry ? LEDGER_PERIOD_CARRY : LEDGER_NO_CARRY_FORWARD}</strong>
            {answer.ledger.periodCarry ? <span>{` ${LEDGER_CARRY_SOURCE} · ${dayText(answer.ledger.periodCarry.sourceEndsOn)} · ${reference(answer.ledger.periodCarry.voucherId)}`}</span> : null}
          </p>
          {answer.ledger.currencies.length === 0 ? <p role="status">{LEDGER_EMPTY}</p> : null}
          {answer.ledger.currencies.map((currency) => (
            <CurrencyTable key={currency.currencyId} currency={currency} codes={codes} />
          ))}
          <p className={styles.hint}>{BALANCE_SIDE_HINT}</p>
        </div>
      )}
    </WithCurrencyCodes>
  )
}

/**
 * F1b / API-04: the account's all-time balance summary, one row per currency — the server's totals, balance and the
 * still-open receivable / payable; nothing is computed here and no currency is converted or added.
 */
function BalanceSummary({ partyId, companyAccountId }: { readonly partyId: string; readonly companyAccountId: string }) {
  const summary = useFinanceRead('party-balance', [partyId, companyAccountId],
    (port, scope, signal) => port.partyBalance(scope, { partyId, companyAccountId }, signal), decodePartyBalanceAnswer)

  let body
  if (summary.state.kind === 'forbidden') body = <p role="status">{BALANCE_FORBIDDEN}</p>
  else if (summary.state.kind === 'service-unavailable') body = <p role="status">{BALANCE_UNAVAILABLE}</p>
  else if (summary.state.kind !== 'ready') {
    body = <StateBlock state={summary.state} subject={BALANCE_TITLE} onRetry={summary.refetch} />
  } else if (summary.state.data.kind === 'refused') body = <p role="alert">{BALANCE_TOO_MANY}</p>
  else if (summary.state.data.balance.currencies.length === 0) body = <p role="status">{BALANCE_EMPTY}</p>
  else {
    const currencies = summary.state.data.balance.currencies
    body = (
      <WithCurrencyCodes>
        {(codes) => (
          <table data-party-balance>
            <caption>{BALANCE_TITLE}</caption>
            <thead>
              <tr>
                <th scope="col">{BALANCE_COLUMN_CURRENCY}</th>
                <th scope="col">{BALANCE_COLUMN_DEBIT}</th>
                <th scope="col">{BALANCE_COLUMN_CREDIT}</th>
                <th scope="col">{BALANCE_COLUMN_BALANCE}</th>
                <th scope="col">{BALANCE_COLUMN_OPEN_RECEIVABLE}</th>
                <th scope="col">{BALANCE_COLUMN_OPEN_PAYABLE}</th>
              </tr>
            </thead>
            <tbody>
              {currencies.map((currency) => (
                <tr key={currency.currencyId} data-balance-currency={currency.currencyId}>
                  <th scope="row">{currencyShown(currency.currencyId, codes)}</th>
                  {amountCell(currency.debitTotal)}
                  {amountCell(currency.creditTotal)}
                  <td data-amount-kind={amountShown(currency.balance.amount).kind}>{balanceText(currency.balance)}</td>
                  {amountCell(currency.openReceivable)}
                  {amountCell(currency.openPayable)}
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </WithCurrencyCodes>
    )
  }
  return (
    <section aria-labelledby="finance-party-balance-title" className={styles.ledger}>
      <h2 id="finance-party-balance-title">{BALANCE_TITLE}</h2>
      <p className={styles.hint}>{BALANCE_NOTICE}</p>
      {body}
    </section>
  )
}

/**
 * The ledger of one party account. `range` is the URL's; `onRange` writes a new one (one history entry). The range
 * form only asks when the chosen dates are a valid range.
 */
export function PartyLedger({
  partyId,
  companyAccountId,
  range,
  onRange,
}: {
  readonly partyId: string
  readonly companyAccountId: string
  readonly range: PartyLedgerRange
  readonly onRange: (range: PartyLedgerRange) => void
}) {
  const [from, setFrom] = useState(range.from)
  const [to, setTo] = useState(range.to)
  const [invalid, setInvalid] = useState(false)
  // AG-029: the TL equivalents' rate day; empty is the server's business day.
  const [rateDayInput, setRateDayInput] = useState('')
  const [rateDay, setRateDay] = useState<string | undefined>(undefined)
  // The URL is the truth: when it changes (back / forward), the form shows it again.
  const [shown, setShown] = useState(range)
  if (shown.from !== range.from || shown.to !== range.to) {
    setShown(range)
    setFrom(range.from)
    setTo(range.to)
    setInvalid(false)
  }

  const submit = (event: FormEvent) => {
    event.preventDefault()
    const next = { from, to }
    if (!isRange(next) || (rateDayInput !== '' && !isDateOnly(rateDayInput))) {
      setInvalid(true)
      return
    }
    setInvalid(false)
    setRateDay(rateDayInput === '' ? undefined : rateDayInput)
    if (next.from !== range.from || next.to !== range.to) onRange(next)
  }

  return (
    <section aria-labelledby="finance-party-ledger-title" className={styles.detail}>
      <h1 id="finance-party-ledger-title">{LEDGER_TITLE}</h1>
      <p className={styles.hint}>{accountReference(partyId, companyAccountId)}</p>
      <BalanceSummary partyId={partyId} companyAccountId={companyAccountId} />
      <p className={styles.notice}>{LEDGER_NOTICE}</p>
      <p className={styles.notice} role="note">{LEDGER_MIKRO_NOTICE}</p>
      <p className={styles.notice}>{LEDGER_PER_CURRENCY}</p>
      <form className={styles.actions} aria-label={LEDGER_TITLE} onSubmit={submit}>
        <div className={styles.field}>
          <label htmlFor="party-ledger-from">{LEDGER_FROM}</label>
          <input id="party-ledger-from" type="date" value={from} onChange={(event) => setFrom(event.target.value)} />
        </div>
        <div className={styles.field}>
          <label htmlFor="party-ledger-to">{LEDGER_TO}</label>
          <input id="party-ledger-to" type="date" value={to} onChange={(event) => setTo(event.target.value)} />
        </div>
        <div className={styles.field}>
          <label htmlFor="party-ledger-rate-day">{TRY_RATE_DAY}</label>
          <input id="party-ledger-rate-day" type="date" value={rateDayInput} aria-describedby="party-ledger-rate-day-hint"
            onChange={(event) => setRateDayInput(event.target.value)} />
        </div>
        <button type="submit">{LEDGER_SHOW}</button>
      </form>
      <p id="party-ledger-rate-day-hint" className={styles.hint}>{TRY_RATE_DAY_HINT}</p>
      {invalid ? <p role="alert" className={styles.error}>{LEDGER_RANGE_INVALID}</p> : null}
      {isRange(range)
        ? <LedgerBody partyId={partyId} companyAccountId={companyAccountId} range={range} rateDay={rateDay} />
        : <p role="status">{LEDGER_RANGE_INVALID}</p>}
    </section>
  )
}
