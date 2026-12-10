/**
 * FX-E transport — the realized exchange difference report and its Excel sheets.
 *
 * | Call | Route |
 * |---|---|
 * | `fetchRealizedExchangeReport` | `GET /finance/realized-exchange-differences?from&to` |
 * | `downloadRealizedExchangeSheet` | `GET /finance/realized-exchange-differences/export?from&to&list` |
 *
 * 200 carries the resource (or the xlsx file). 400 / 403 / 503 are code-less platform problems and become `http`
 * outcomes. A 422 with one of the read's own codes is a stated refusal; any other 422 is malformed. The company is only
 * the verified shell company in `X-Company-Id`.
 */

import { attachmentFileName, saveOrderPdf } from '../sales/orderPdf'
import type { ViewOutcome } from '../shell/uiState'
import { isBoundUuid } from './contract'
import { isDateOnly } from './dateOnly'
import { API_BASE, devHeaders } from './http'
import { decodeRealizedExchangeAnswer, type RealizedExchangeAnswer } from './realizedExchangeContract'

export const REALIZED_EXCHANGE_PATH = '/finance/realized-exchange-differences'
export const REALIZED_EXCHANGE_RANGE_INVALID_CODE = 'finance_realized_exchange_report_range_invalid'
export const REALIZED_EXCHANGE_TOO_MANY_CODE = 'finance_realized_exchange_report_too_many'
const XLSX_MEDIA_TYPE = 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet'

export type RealizedExchangeSheet = 'lines' | 'candidates'

const query = (from: string, to: string) => `from=${encodeURIComponent(from)}&to=${encodeURIComponent(to)}`
export const realizedExchangeUrl = (from: string, to: string) => `${API_BASE}${REALIZED_EXCHANGE_PATH}?${query(from, to)}`
export const realizedExchangeExportUrl = (from: string, to: string, sheet: RealizedExchangeSheet) =>
  `${API_BASE}${REALIZED_EXCHANGE_PATH}/export?${query(from, to)}&list=${sheet}`

const REFUSALS: Readonly<Record<string, unknown>> = {
  [REALIZED_EXCHANGE_RANGE_INVALID_CODE]: { realizedExchangeRefusal: 'RangeInvalid' },
  [REALIZED_EXCHANGE_TOO_MANY_CODE]: { realizedExchangeRefusal: 'TooManyFacts' },
}

export async function fetchRealizedExchangeReport(companyId: string, from: string, to: string,
  signal?: AbortSignal): Promise<ViewOutcome<RealizedExchangeAnswer>> {
  if (!isBoundUuid(companyId) || !isDateOnly(from) || !isDateOnly(to)) return { type: 'malformed' }
  try {
    const response = await fetch(realizedExchangeUrl(from, to), {
      method: 'GET',
      headers: { ...devHeaders(), 'X-Company-Id': companyId, Accept: 'application/json' },
      cache: 'no-store',
      signal,
    })
    if (response.status !== 200 && response.status !== 422) return { type: 'http', status: response.status }
    let body: unknown
    try {
      body = await response.json()
    } catch {
      return signal?.aborted ? { type: 'fence-stale' } : { type: 'malformed' }
    }
    if (response.status === 422) {
      const code = typeof body === 'object' && body !== null ? (body as { readonly code?: unknown }).code : undefined
      if (typeof code !== 'string' || !Object.prototype.hasOwnProperty.call(REFUSALS, code)) return { type: 'malformed' }
      body = REFUSALS[code]
    }
    const decoded = decodeRealizedExchangeAnswer(body, companyId, from, to)
    return decoded.ok ? { type: 'ok-single', data: decoded.value } : { type: 'malformed' }
  } catch {
    return signal?.aborted ? { type: 'fence-stale' } : navigator.onLine ? { type: 'network-error' } : { type: 'offline' }
  }
}

export type SheetOutcome = { readonly type: 'saved'; readonly fileName: string } | { readonly type: 'failed'; readonly status?: number }

/** Saves the sheet under the server's file name; never opened as a page of this application. */
export async function downloadRealizedExchangeSheet(companyId: string, from: string, to: string,
  sheet: RealizedExchangeSheet): Promise<SheetOutcome> {
  if (!isBoundUuid(companyId) || !isDateOnly(from) || !isDateOnly(to)) return { type: 'failed' }
  try {
    const response = await fetch(realizedExchangeExportUrl(from, to, sheet), {
      method: 'GET',
      headers: { ...devHeaders(), 'X-Company-Id': companyId, Accept: XLSX_MEDIA_TYPE },
      cache: 'no-store',
    })
    if (response.status !== 200) return { type: 'failed', status: response.status }
    const mediaType = (response.headers.get('Content-Type') ?? '').split(';')[0].trim().toLowerCase()
    if (mediaType !== XLSX_MEDIA_TYPE) return { type: 'failed' }
    const blob = await response.blob()
    if (blob.size === 0) return { type: 'failed' }
    const fileName = attachmentFileName(response.headers.get('Content-Disposition')) ?? `kur-farki-${from}-${to}.xlsx`
    saveOrderPdf(blob, fileName)
    return { type: 'saved', fileName }
  } catch {
    return { type: 'failed' }
  }
}
