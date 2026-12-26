/**
 * F-025 (B-11) exchange rate transport over the shared Settings transport (./discountLimitApi.ts `readJson` / `send`):
 * reads send the selected company only (`X-Company-Id`) with exactly the query the endpoint accepts; commands carry no
 * query string and one caller-owned `Idempotency-Key`, success is exactly the contract's status, a 5xx (including the
 * code-less 503 of a disabled bulletin source) or an off-contract answer is an UNKNOWN outcome (retry with the same key),
 * a refusal is read by its status and stable `code`.
 */

import { noBody, readJson, send, type CommandContext } from './discountLimitApi'
import {
  EXCHANGE_RATE_DUTIES_PATH,
  EXCHANGE_RATE_DUTIES_PEOPLE_PATH,
  EXCHANGE_RATE_DUTIES_PUBLISH_PATH,
  EXCHANGE_RATE_DUTIES_SETUP_DECISION_PATH,
  EXCHANGE_RATE_DUTIES_SETUP_PATH,
  EXCHANGE_RATE_DUTIES_SETUP_PEOPLE_PATH,
  EXCHANGE_RATE_IMPORTS_PATH,
  decodeApprovalDuties,
  decodeDutiesSetup,
  decodeExchangeRateDayList,
  decodeHalfDayEffect,
  decodeImportSummary,
  decodeResolution,
  exchangeRateApprovalPath,
  exchangeRateCorrectionPath,
  exchangeRateHalfDayEffectPath,
  exchangeRateHalfDayMarkPath,
  exchangeRateListPath,
  exchangeRateResolutionPath,
  exchangeRateReverificationPath,
  type ApprovalDutiesView,
  type CorrectRateBody,
  type DecideRateBody,
  type PublishDutiesBody,
  type DecideDutiesSetupBody,
  type DutiesSetupView,
  type StartDutiesSetupBody,
  type ExchangeRateDayList,
  type ExchangeRateImportSummary,
  type ExchangeRateResolution,
  type HalfDayEffect,
  type ImportRatesBody,
  type MarkHalfDayBody,
  type ReverifyDayBody,
} from './exchangeRateContract'
import { LIMIT_INPUT, decodePeople, type PersonList } from './discountLimitContract'
import type { ViewOutcome } from '../shell/uiState'

export function fetchExchangeRateDays(
  companyId: string,
  from: string,
  to: string,
  signal?: AbortSignal,
): Promise<ViewOutcome<ExchangeRateDayList>> {
  return readJson(
    exchangeRateListPath(from, to),
    companyId,
    (raw) => decodeExchangeRateDayList(raw, companyId, from, to),
    signal,
  )
}

/** The one backend calculator's answer (SAT-D188): the screen shows it and never derives a rate of its own. */
export function fetchExchangeRateResolution(
  companyId: string,
  rateDay: string,
  currencyCode: string,
  signal?: AbortSignal,
): Promise<ViewOutcome<ExchangeRateResolution>> {
  return readJson(
    exchangeRateResolutionPath(rateDay, currencyCode),
    companyId,
    (raw) => decodeResolution(raw, rateDay, currencyCode),
    signal,
  )
}

export function correctExchangeRate(context: CommandContext, date: string, body: CorrectRateBody) {
  return send<true>('POST', exchangeRateCorrectionPath(date), context, body, 204, noBody)
}

export function markExchangeRateHalfDay(context: CommandContext, date: string, body: MarkHalfDayBody) {
  return send<true>('POST', exchangeRateHalfDayMarkPath(date), context, body, 204, noBody)
}

export function reverifyExchangeRateDay(context: CommandContext, date: string, body: ReverifyDayBody) {
  return send<true>('POST', exchangeRateReverificationPath(date), context, body, 204, noBody)
}

export function decideExchangeRate(context: CommandContext, date: string, body: DecideRateBody) {
  return send<true>('POST', exchangeRateApprovalPath(date), context, body, 204, noBody)
}

export function fetchHalfDayEffect(companyId: string, date: string, signal?: AbortSignal): Promise<ViewOutcome<HalfDayEffect>> {
  return readJson(exchangeRateHalfDayEffectPath(date), companyId, (raw) => decodeHalfDayEffect(raw, companyId, date), signal)
}

export function fetchApprovalDuties(companyId: string, signal?: AbortSignal): Promise<ViewOutcome<ApprovalDutiesView>> {
  return readJson(EXCHANGE_RATE_DUTIES_PATH, companyId, (raw) => decodeApprovalDuties(raw, companyId), signal)
}

export function fetchApprovalPeople(companyId: string, query: string, signal?: AbortSignal, path: string = EXCHANGE_RATE_DUTIES_PEOPLE_PATH): Promise<ViewOutcome<PersonList>> {
  const trimmed = query.trim().slice(0, LIMIT_INPUT.peopleQueryMaximumLength)
  const search = new URLSearchParams({ limit: String(LIMIT_INPUT.peopleSearchLimit) })
  if (trimmed.length > 0) search.set('q', trimmed)
  return readJson(`${path}?${search.toString()}`, companyId, decodePeople, signal)
}

export function publishApprovalDuties(context: CommandContext, body: PublishDutiesBody) {
  return send<true>('POST', EXCHANGE_RATE_DUTIES_PUBLISH_PATH, context, body, 204, noBody)
}

export function importExchangeRates(context: CommandContext, body: ImportRatesBody) {
  return send<ExchangeRateImportSummary>('POST', EXCHANGE_RATE_IMPORTS_PATH, context, body, 200, (raw) =>
    decodeImportSummary(raw, body.from, body.to),
  )
}

export function fetchDutiesSetup(companyId: string, signal?: AbortSignal): Promise<ViewOutcome<DutiesSetupView>> {
  return readJson(EXCHANGE_RATE_DUTIES_SETUP_PATH, companyId, (raw) => decodeDutiesSetup(raw, companyId), signal)
}

export function fetchDutiesSetupPeople(companyId: string, query: string, signal?: AbortSignal): Promise<ViewOutcome<PersonList>> {
  return fetchApprovalPeople(companyId, query, signal, EXCHANGE_RATE_DUTIES_SETUP_PEOPLE_PATH)
}

export function startDutiesSetup(context: CommandContext, body: StartDutiesSetupBody) {
  return send<true>('POST', EXCHANGE_RATE_DUTIES_SETUP_PATH, context, body, 204, noBody)
}

export function decideDutiesSetup(context: CommandContext, body: DecideDutiesSetupBody) {
  return send<true>('POST', EXCHANGE_RATE_DUTIES_SETUP_DECISION_PATH, context, body, 204, noBody)
}
