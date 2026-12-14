/**
 * H-11 (hubvogal): today's approved USD/TRY and EUR/TRY selling rates — a read-only chip in the top bar and a card on
 * the home page. Every number is the server's resolution text (`useTodayRates`); a currency the server could not
 * resolve shows "—", never an older or default rate. Drawn only for an actor holding `settings.exchange-rates.read`.
 */
import { Link } from 'react-router'
import { StateBlock } from './StateBlock'
import type { ViewOutcome } from './uiState'
import { TODAY_RATE_CURRENCIES, useTodayRates } from './useTodayRates'
import { TODAY_RATES_TEXT as T } from './todayRatesText'
import { CAPABILITY, CAPABILITY_ROUTE } from './capabilities'
import { formatDate } from '../settings/exchangeRateText'
import { formatDecimalTextTr } from '../finance/decimalText'
import type { ExchangeRateResolution } from '../settings/exchangeRateContract'
import styles from './TodayRates.module.css'

/** The rates screen the chip and the card open (the read's own route). */
const RATES_ROUTE = CAPABILITY_ROUTE[CAPABILITY.settingsExchangeRates]

type Resolved = Extract<ExchangeRateResolution, { state: 'Resolved' }>

function resolved(outcome: ViewOutcome<ExchangeRateResolution> | undefined): Resolved | null {
  return outcome?.type === 'ok-single' && outcome.data.state === 'Resolved' ? outcome.data : null
}

function rateText(answer: Resolved | null): string {
  return answer === null ? T.unavailable : formatDecimalTextTr(answer.sellingRate) ?? answer.sellingRate
}

/** The bulletin day the server resolved today's rates to (the first resolved currency's). */
function bulletinDay(outcomes: readonly ViewOutcome<ExchangeRateResolution>[]): string | null {
  return outcomes.map(resolved).find((answer) => answer !== null)?.bulletinDate ?? null
}

function refused(outcomes: readonly ViewOutcome<ExchangeRateResolution>[] | undefined): boolean {
  return outcomes?.some((outcome) => outcome.type === 'http' && outcome.status === 403) ?? false
}

/** The top-bar chip: a link to the rates screen, quiet while loading, gone when the actor may not read rates. */
export function TodayRatesChip() {
  const { allowed, query } = useTodayRates()
  if (!allowed || query.data === undefined || refused(query.data.outcomes)) return null
  const { rateDay, outcomes } = query.data
  const day = bulletinDay(outcomes)
  return (
    <Link to={RATES_ROUTE} className={styles.chip} title={T.chipTitle(formatDate(rateDay))}
      aria-label={`${T.chipLabel}${day === null ? '' : ` (${T.bulletinOf(formatDate(day))})`}: ${TODAY_RATE_CURRENCIES.map((code, index) => `${T.rateLabel(code)} ${rateText(resolved(outcomes[index]))}`).join(', ')}`}
      data-testid="today-rates-chip">
      {day === null ? null
        : <span className={styles.chipDay} data-testid="today-rates-chip-day">{T.chipDay(formatDate(day))}</span>}
      {TODAY_RATE_CURRENCIES.map((code, index) => (
        <span key={code} className={styles.chipRate} data-currency={code}>
          <span className={styles.chipCode}>{code}</span>{rateText(resolved(outcomes[index]))}
        </span>
      ))}
    </Link>
  )
}

/** The home card: the same answers with their bulletin day and the half-day note. */
export function TodayRatesCard() {
  const { allowed, query } = useTodayRates()
  if (!allowed || refused(query.data?.outcomes)) return null
  const heading = <h2 id="today-rates-heading">{T.cardTitle}</h2>
  if (query.data === undefined) {
    return <section className={styles.card} aria-labelledby="today-rates-heading" data-testid="today-rates-card">
      {heading}
      {query.isError ? <p className={styles.rateNote} data-testid="today-rates-none">{T.none}</p>
        : <StateBlock state={{ kind: 'initial-loading' }} subject={T.cardSubject} />}
    </section>
  }
  const { rateDay, outcomes } = query.data
  return (
    <section className={styles.card} aria-labelledby="today-rates-heading" data-testid="today-rates-card">
      {heading}
      <p>{T.cardIntro(formatDate(rateDay))}</p>
      <dl className={styles.rates}>
          {TODAY_RATE_CURRENCIES.map((code, index) => {
            const answer = resolved(outcomes[index])
            return (
              <div key={code} className={styles.rate} data-currency={code}>
                <dt>{T.rateLabel(code)}</dt>
                <dd>{rateText(answer)}</dd>
                <dd className={styles.rateNote}>
                  {answer === null ? T.none : T.bulletinOf(formatDate(answer.bulletinDate))}
                  {answer?.halfDayRuleApplied ? <> · {T.halfDay}</> : null}
                </dd>
              </div>
            )
          })}
      </dl>
      <p><Link to={RATES_ROUTE}>{T.openRates}</Link></p>
    </section>
  )
}
