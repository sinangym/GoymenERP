/**
 * WP13 (DALGA_PLANI_v2 1.14) — the purchase order PDF transport.
 *
 *   GET /api/v1/purchasing/orders/{id}/pdf → 200 application/pdf attachment (rendered on request, stored nowhere)
 *
 * The server decides everything: the order read (403 without it, 404 for another company), whether prices and totals are
 * printed (only under `purchasing.orders.price.read`), the file name and the content. A code-less 409 means the order
 * changed between the server's reads; asking again is safe (a read, nothing is stored). 422
 * `purchase_order_pdf_too_large` is final for this order. `X-Company-Id` is the committed shell company — request context,
 * never a choice here. The file name parsing and the save are the shared ones of the Sales order PDF (`sales/orderPdf`).
 */

import { developmentIdentityHeaderEnabled } from '../shell/authMode'
import { attachmentFileName } from '../sales/orderPdf'

const API_BASE = (import.meta.env.VITE_API_BASE_URL as string | undefined) ?? '/api/v1'
const DEV_USER = (import.meta.env.VITE_DEV_USER as string | undefined) ?? 'company-a-user'
const PDF_MEDIA_TYPE = 'application/pdf'

export const purchaseOrderPdfPath = (orderId: string) => `/purchasing/orders/${encodeURIComponent(orderId)}/pdf`

/** The server's stable code of an order too long for one PDF (422): a retry gives the same answer. */
export const PURCHASE_ORDER_PDF_TOO_LARGE = 'purchase_order_pdf_too_large'

export type PurchaseOrderPdfOutcome =
  | { readonly type: 'ok'; readonly blob: Blob; readonly fileName: string | null }
  | { readonly type: 'refused'; readonly status: number; readonly code: string | null }
  /** No answer (offline, unreachable) or an answer that is not the PDF it claims to be. */
  | { readonly type: 'failed' }
  | { readonly type: 'aborted' }

export async function downloadPurchaseOrderPdf(orderId: string, companyId: string, signal?: AbortSignal): Promise<PurchaseOrderPdfOutcome> {
  let response: Response
  try {
    response = await fetch(`${API_BASE}${purchaseOrderPdfPath(orderId)}`, {
      headers: {
        ...(developmentIdentityHeaderEnabled() ? { 'X-Development-User': DEV_USER } : {}),
        'X-Company-Id': companyId,
        Accept: `${PDF_MEDIA_TYPE}, application/problem+json`,
      },
      signal,
    })
  } catch {
    return signal?.aborted ? { type: 'aborted' } : { type: 'failed' }
  }
  if (response.status !== 200) {
    return { type: 'refused', status: response.status, code: await problemCode(response) }
  }
  const mediaType = (response.headers.get('Content-Type') ?? '').split(';')[0].trim().toLowerCase()
  if (mediaType !== PDF_MEDIA_TYPE) return { type: 'failed' }
  try {
    const blob = await response.blob()
    return blob.size === 0 ? { type: 'failed' } : { type: 'ok', blob, fileName: attachmentFileName(response.headers.get('Content-Disposition')) }
  } catch {
    return signal?.aborted ? { type: 'aborted' } : { type: 'failed' }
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
    // A code-less problem (404, 403, 409, 503) or an empty body.
  }
  return null
}
