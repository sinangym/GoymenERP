/**
 * FX-E (FNS-D158, FNS-D162): the realized exchange difference report on Muhasebe > Cari Hesaplar.
 *
 * The report is read only when asked (a range and "Raporu göster"), and is recomputed by the server on every read, so a
 * late entry can change a past range. Lines, pending and reversed lines and the invoice candidates are shown exactly as
 * the server computed them; nothing is added, netted, converted or rounded here. The two Excel sheets are the server's
 * files. Candidates are informational: no invoice is issued and the VAT treatment is not decided (OPEN), which the
 * panel says.
 * A 401/403 is reported to the shared auth boundary, which decides what it means.
 */

import { useQuery } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome, type RemoteViewState, type ViewOutcome } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { WithCurrencyCodes, currencyShown, type CurrencyCodes } from './currencyCodes'
import { isDateOnly } from './dateOnly'
import { formatDecimalTextTr } from './decimalText'
import { accountReference } from './partyLedgerText'
import type { RealizedExchangeAnswer, RealizedExchangeCandidate, RealizedExchangeLine } from './realizedExchangeContract'
import {
  downloadRealizedExchangeSheet,
  fetchRealizedExchangeReport,
  type RealizedExchangeSheet,
} from './realizedExchangeHttp'
import {
  COLUMN_ACCOUNT,
  COLUMN_AMOUNT,
  COLUMN_BASE_TRY,
  COLUMN_DAY,
  COLUMN_DIFFERENCE,
  COLUMN_EFFECT,
  COLUMN_GAIN,
  COLUMN_INVOICE_RATE,
  COLUMN_LINE_COUNT,
  COLUMN_LOSS,
  COLUMN_NET,
  COLUMN_REVERSED_ON,
  COLUMN_SETTLED_TRY,
  COLUMN_SETTLEMENT_RATE,
  COLUMN_SOURCE,
  COLUMN_STATUS,
  COMPLETED_MARK,
  EFFECT_LABEL,
  EXCHANGE_CANDIDATES_TITLE,
  EXCHANGE_DOWNLOAD_CANDIDATES,
  EXCHANGE_DOWNLOAD_FAILED,
  EXCHANGE_DOWNLOAD_LINES,
  EXCHANGE_EMPTY,
  EXCHANGE_FORBIDDEN,
  EXCHANGE_FROM,
  EXCHANGE_LATE_ENTRY_NOTE,
  EXCHANGE_LINES_TITLE,
  EXCHANGE_LOADING,
  EXCHANGE_NOTICE,
  EXCHANGE_PENDING_NOTE,
  EXCHANGE_PENDING_TITLE,
  EXCHANGE_RANGE_INVALID,
  EXCHANGE_REFUSED_RANGE,
  EXCHANGE_REFUSED_TOO_MANY,
  EXCHANGE_REVERSED_TITLE,
  EXCHANGE_SHOW,
  EXCHANGE_SUBJECT,
  EXCHANGE_TITLE,
  EXCHANGE_TO,
  EXCHANGE_TOTAL_GAIN,
  EXCHANGE_TOTAL_LOSS,
  EXCHANGE_VAT_NOTE,
  NOT_GIVEN,
  SOURCE_LABEL,
  STATUS_LABEL,
  exchangeDownloaded,
} from './realizedExchangeText'
import styles from './Finance.module.css'

interface ExchangeRange {
  readonly from: string
  readonly to: string
}

/** A date-only value shown the Turkish way (gg.aa.yyyy); the wire text is never parsed into a Date. */
function dayText(value: string): string {
  const [year, month, day] = value.split('-')
  return `${day}.${month}.${year}`
}

/** Wire decimal text in tr-TR form, or the dash when the server gave none. */
function figure(value: string | null): string {
  return value === null ? NOT_GIVEN : formatDecimalTextTr(value) ?? NOT_GIVEN
}

function defaultRange(now: Date = new Date()): ExchangeRange {
  const pad = (value: number) => String(value).padStart(2, '0')
  const month = `${now.getFullYear()}-${pad(now.getMonth() + 1)}`
  return { from: `${month}-01`, to: `${month}-${pad(now.getDate())}` }
}

function accountKey(partyId: string, companyAccountId: string): string {
  return `${partyId}:${companyAccountId}`
}

export function RealizedExchangeReport({
  companyId,
  labels,
}: {
  readonly companyId: string
  readonly labels: ReadonlyMap<string, string>
}) {
  const [draft, setDraft] = useState<ExchangeRange>(() => defaultRange())
  const [applied, setApplied] = useState<ExchangeRange | null>(null)
  const [invalid, setInvalid] = useState(false)
  const [download, setDownload] = useState<string | null>(null)
  const boundary = useAuthBoundary()
  const query = useQuery({
    queryKey: ['finance', companyId, 'realized-exchange', applied?.from, applied?.to],
    enabled: applied !== null,
    // Recomputed on every open: a late entry can change a past range (FX-B/FX-E answer).
    staleTime: 0,
    queryFn: async ({ signal }): Promise<ViewOutcome<RealizedExchangeAnswer>> => {
      const snapshot = boundary.capture()
      const range = applied as ExchangeRange
      const outcome = await fetchRealizedExchangeReport(companyId, range.from, range.to, signal)
      if (outcome.type === 'http' && (outcome.status === 401 || outcome.status === 403)) {
        boundary.report(outcome.status, snapshot)
      }
      return outcome
    },
  })

  const submit = (event: FormEvent) => {
    event.preventDefault()
    setDownload(null)
    if (!isDateOnly(draft.from) || !isDateOnly(draft.to) || draft.to < draft.from) {
      setInvalid(true)
      return
    }
    setInvalid(false)
    if (applied !== null && applied.from === draft.from && applied.to === draft.to) void query.refetch()
    else setApplied(draft)
  }

  const save = async (sheet: RealizedExchangeSheet) => {
    if (applied === null) return
    setDownload(null)
    const outcome = await downloadRealizedExchangeSheet(companyId, applied.from, applied.to, sheet)
    setDownload(outcome.type === 'saved' ? exchangeDownloaded(outcome.fileName) : EXCHANGE_DOWNLOAD_FAILED)
  }

  const label = (partyId: string, companyAccountId: string) =>
    labels.get(accountKey(partyId, companyAccountId)) ?? accountReference(partyId, companyAccountId)

  let body = null
  if (applied !== null) {
    const state = (query.isPending
      ? { kind: 'initial-loading' }
      : classifyOutcome(query.data ?? { type: 'malformed' })) as RemoteViewState<RealizedExchangeAnswer>
    if (state.kind === 'initial-loading' || query.isFetching) body = <p role="status">{EXCHANGE_LOADING}</p>
    else if (state.kind === 'forbidden') body = <p role="status">{EXCHANGE_FORBIDDEN}</p>
    else if (state.kind !== 'ready') {
      body = <StateBlock state={state} subject={EXCHANGE_SUBJECT} onRetry={() => { void query.refetch() }} />
    } else if (state.data.kind === 'refused') {
      body = <p role="alert">{state.data.refusal === 'RangeInvalid' ? EXCHANGE_REFUSED_RANGE : EXCHANGE_REFUSED_TOO_MANY}</p>
    } else {
      const report = state.data.report
      const empty = report.lines.length === 0 && report.pending.length === 0 && report.reversed.length === 0
      body = empty ? <p role="status">{EXCHANGE_EMPTY}</p> : (
        <WithCurrencyCodes>
          {(codes) => (
            <>
              <dl data-exchange-totals>
                <dt>{EXCHANGE_TOTAL_GAIN}</dt>
                <dd data-exchange-gain>{figure(report.gainTry)}</dd>
                <dt>{EXCHANGE_TOTAL_LOSS}</dt>
                <dd data-exchange-loss>{figure(report.lossTry)}</dd>
              </dl>
              <p>
                <button type="button" onClick={() => { void save('lines') }}>{EXCHANGE_DOWNLOAD_LINES}</button>{' '}
                <button type="button" onClick={() => { void save('candidates') }}>{EXCHANGE_DOWNLOAD_CANDIDATES}</button>
              </p>
              {download !== null ? <p role="status">{download}</p> : null}
              {report.lines.length > 0 ? (
                <LineTable caption={EXCHANGE_LINES_TITLE} lines={report.lines} codes={codes} label={label} kind="lines" />
              ) : null}
              {report.pending.length > 0 ? (
                <>
                  <p className={styles.hint}>{EXCHANGE_PENDING_NOTE}</p>
                  <LineTable caption={EXCHANGE_PENDING_TITLE} lines={report.pending} codes={codes} label={label}
                    kind="pending" />
                </>
              ) : null}
              {report.reversed.length > 0 ? (
                <LineTable caption={EXCHANGE_REVERSED_TITLE} lines={report.reversed} codes={codes} label={label}
                  kind="reversed" />
              ) : null}
              {report.candidates.length > 0 ? (
                <CandidateTable candidates={report.candidates} label={label} />
              ) : null}
            </>
          )}
        </WithCurrencyCodes>
      )
    }
  }

  return (
    <section aria-labelledby="finance-realized-exchange-title" data-realized-exchange>
      <h2 id="finance-realized-exchange-title">{EXCHANGE_TITLE}</h2>
      <p className={styles.notice}>{EXCHANGE_NOTICE}</p>
      <p className={styles.hint}>{EXCHANGE_LATE_ENTRY_NOTE}</p>
      <p className={styles.hint}>{EXCHANGE_VAT_NOTE}</p>
      <form onSubmit={submit} noValidate>
        <label htmlFor="realized-exchange-from">{EXCHANGE_FROM}</label>{' '}
        <input id="realized-exchange-from" type="date" value={draft.from}
          onChange={(event) => setDraft({ ...draft, from: event.target.value })} />{' '}
        <label htmlFor="realized-exchange-to">{EXCHANGE_TO}</label>{' '}
        <input id="realized-exchange-to" type="date" value={draft.to}
          onChange={(event) => setDraft({ ...draft, to: event.target.value })} />{' '}
        <button type="submit">{EXCHANGE_SHOW}</button>
      </form>
      {invalid ? <p role="alert">{EXCHANGE_RANGE_INVALID}</p> : null}
      {body}
    </section>
  )
}

function LineTable({
  caption,
  lines,
  codes,
  label,
  kind,
}: {
  readonly caption: string
  readonly lines: readonly RealizedExchangeLine[]
  readonly codes: CurrencyCodes
  readonly label: (partyId: string, companyAccountId: string) => string
  readonly kind: 'lines' | 'pending' | 'reversed'
}) {
  return (
    <table data-exchange-table={kind}>
      <caption>{caption}</caption>
      <thead>
        <tr>
          <th scope="col">{COLUMN_ACCOUNT}</th>
          <th scope="col">{COLUMN_SOURCE}</th>
          <th scope="col">{COLUMN_DAY}</th>
          <th scope="col">{COLUMN_AMOUNT}</th>
          <th scope="col">{COLUMN_INVOICE_RATE}</th>
          <th scope="col">{COLUMN_SETTLEMENT_RATE}</th>
          <th scope="col">{COLUMN_BASE_TRY}</th>
          <th scope="col">{COLUMN_SETTLED_TRY}</th>
          <th scope="col">{COLUMN_EFFECT}</th>
          <th scope="col">{COLUMN_DIFFERENCE}</th>
          <th scope="col">{COLUMN_STATUS}</th>
          {kind === 'reversed' ? <th scope="col">{COLUMN_REVERSED_ON}</th> : null}
        </tr>
      </thead>
      <tbody>
        {lines.map((line) => (
          <tr key={line.allocationId}>
            <th scope="row">{label(line.partyId, line.companyAccountId)}</th>
            <td>{SOURCE_LABEL[line.source]}</td>
            <td>{dayText(line.settlementDay)}</td>
            <td>{figure(line.amount)} {currencyShown(line.currencyId, codes)}</td>
            <td>{figure(line.invoiceRate)}</td>
            <td>{figure(line.settlementRate)}</td>
            <td>{figure(line.baseTry)}</td>
            <td>{figure(line.settledTry)}</td>
            <td>{line.effect === null ? NOT_GIVEN : EFFECT_LABEL[line.effect]}</td>
            <td>{figure(line.difference)}</td>
            <td>{STATUS_LABEL[line.status]}{line.completed ? COMPLETED_MARK : ''}</td>
            {kind === 'reversed' ? <td>{line.reversedOn === null ? NOT_GIVEN : dayText(line.reversedOn)}</td> : null}
          </tr>
        ))}
      </tbody>
    </table>
  )
}

function CandidateTable({
  candidates,
  label,
}: {
  readonly candidates: readonly RealizedExchangeCandidate[]
  readonly label: (partyId: string, companyAccountId: string) => string
}) {
  return (
    <table data-exchange-table="candidates">
      <caption>{EXCHANGE_CANDIDATES_TITLE}</caption>
      <thead>
        <tr>
          <th scope="col">{COLUMN_ACCOUNT}</th>
          <th scope="col">{COLUMN_SOURCE}</th>
          <th scope="col">{COLUMN_GAIN}</th>
          <th scope="col">{COLUMN_LOSS}</th>
          <th scope="col">{COLUMN_EFFECT}</th>
          <th scope="col">{COLUMN_NET}</th>
          <th scope="col">{COLUMN_LINE_COUNT}</th>
        </tr>
      </thead>
      <tbody>
        {candidates.map((candidate) => (
          <tr key={`${candidate.partyId}:${candidate.companyAccountId}:${candidate.source}`}>
            <th scope="row">{label(candidate.partyId, candidate.companyAccountId)}</th>
            <td>{SOURCE_LABEL[candidate.source]}</td>
            <td>{figure(candidate.gainTry)}</td>
            <td>{figure(candidate.lossTry)}</td>
            <td>{EFFECT_LABEL[candidate.netEffect]}</td>
            <td>{figure(candidate.netTry)}</td>
            <td>{candidate.lines}</td>
          </tr>
        ))}
      </tbody>
    </table>
  )
}
