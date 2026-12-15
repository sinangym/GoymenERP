/**
 * H-4 — the customer cheque / note portfolio slip PDF ("Çek Giriş Bordrosu" / "Çek Çıkış Bordrosu").
 *
 *   GET /finance/customer-instruments/slip-pdf?direction=Entry|Exit&from=YYYY-MM-DD&to=YYYY-MM-DD → 200 application/pdf
 *
 * The server decides everything: which recorded movements are on the slip, the owners' names, whether amounts are
 * printed (only under the amount grant), the footer per currency and the file name. A read: nothing is stored. 400 is a
 * malformed request, 403 a missing grant, 422 a stated refusal (too many lines / too large), 503 unavailable. The
 * company is only the verified shell company in `X-Company-Id`.
 */

import { attachmentFileName, saveOrderPdf } from '../sales/orderPdf'
import { isBoundUuid } from './contract'
import type { CustomerInstrumentSlipDirection } from './customerInstrumentContract'
import { isDateOnly } from './dateOnly'
import { API_BASE, devHeaders } from './http'
import { CUSTOMER_INSTRUMENTS_PATH } from './httpPort'

const PDF_MEDIA_TYPE = 'application/pdf'
export const SLIP_TOO_MANY_LINES_CODE = 'finance_customer_instrument_slip_too_many_lines'
export const SLIP_TOO_LARGE_CODE = 'finance_customer_instrument_slip_too_large'

export const customerInstrumentSlipUrl = (direction: CustomerInstrumentSlipDirection, from: string, to: string) =>
  `${API_BASE}${CUSTOMER_INSTRUMENTS_PATH}/slip-pdf?direction=${direction}&from=${encodeURIComponent(from)}&to=${encodeURIComponent(to)}`

export type SlipPdfOutcome =
  | { readonly type: 'saved'; readonly fileName: string }
  | { readonly type: 'refused'; readonly status: number; readonly code: string | null }
  /** No answer, or an answer that is not the PDF it claims to be. */
  | { readonly type: 'failed' }

/** Asks for the slip and saves it under the server's file name; never opened as a page of this application. */
export async function downloadCustomerInstrumentSlip(companyId: string, direction: CustomerInstrumentSlipDirection,
  from: string, to: string): Promise<SlipPdfOutcome> {
  if (!isBoundUuid(companyId) || !isDateOnly(from) || !isDateOnly(to)) return { type: 'failed' }
  let response: Response
  try {
    response = await fetch(customerInstrumentSlipUrl(direction, from, to), {
      method: 'GET',
      headers: { ...devHeaders(), 'X-Company-Id': companyId, Accept: `${PDF_MEDIA_TYPE}, application/problem+json` },
      cache: 'no-store',
    })
  } catch {
    return { type: 'failed' }
  }
  if (response.status !== 200) return { type: 'refused', status: response.status, code: await problemCode(response) }
  const mediaType = (response.headers.get('Content-Type') ?? '').split(';')[0].trim().toLowerCase()
  if (mediaType !== PDF_MEDIA_TYPE) return { type: 'failed' }
  try {
    const blob = await response.blob()
    if (blob.size === 0) return { type: 'failed' }
    const fileName = attachmentFileName(response.headers.get('Content-Disposition'))
      ?? `cek-${direction === 'Entry' ? 'giris' : 'cikis'}-bordrosu-${from}-${to}.pdf`
    saveOrderPdf(blob, fileName)
    return { type: 'saved', fileName }
  } catch {
    return { type: 'failed' }
  }
}

async function problemCode(response: Response): Promise<string | null> {
  try {
    const body: unknown = await response.json()
    if (typeof body === 'object' && body !== null && 'code' in body) {
      const code = (body as { readonly code: unknown }).code
      return typeof code === 'string' ? code : null
    }
  } catch {
    // A code-less problem or an empty body.
  }
  return null
}
