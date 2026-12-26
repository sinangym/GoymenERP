/**
 * YOL-D259 "Bekleyenleri yeniden gönder": for the finalised invoices already loaded on the list, read each one and, where
 * Finance has not accepted it yet, call the existing `POST /sales/invoices/{id}/finance-admission` once. No new mechanism:
 * the server keeps one open item per admission. An unknown outcome keeps its key, so a second press resends the same command.
 */
import { financeReasonText } from './financeReasonText'
import { fetchSalesInvoice, sendInvoiceFinalization } from './invoiceApi'
import { INVOICE_FINALIZATION_KIND } from './invoiceFinalizationContract'
import { generateOrderAttemptKey } from './orderAttempt'

export interface WaitingCandidate {
  readonly id: string
  readonly documentNo: string
}

export type WaitingResult =
  | { readonly kind: 'admitted' }
  | { readonly kind: 'waiting'; readonly reason: string | null }
  | { readonly kind: 'refused'; readonly status: number }
  | { readonly kind: 'unknown' }
  | { readonly kind: 'unread' }

export interface WaitingLine extends WaitingCandidate {
  readonly result: WaitingResult
}

/** Sends one by one; stops on 401/403 (returned as `denied`) and when the screen is no longer the one that asked. */
export async function resendWaiting(
  candidates: readonly WaitingCandidate[],
  companyId: string,
  unresolvedKeys: Map<string, string>,
  onLine: (line: WaitingLine) => void,
  stillHere: () => boolean,
): Promise<{ readonly denied: number | null }> {
  for (const candidate of candidates) {
    if (!stillHere()) break
    const read = await fetchSalesInvoice(candidate.id, companyId)
    if (!stillHere()) break
    if (read.type === 'http' && (read.status === 401 || read.status === 403)) return { denied: read.status }
    if (read.type !== 'ok-single') {
      onLine({ ...candidate, result: { kind: 'unread' } })
      continue
    }
    const detail = read.data
    if (detail.state !== 'Finalized' || detail.finalization?.financeStatus !== 'waiting') {
      unresolvedKeys.delete(candidate.id)
      continue
    }
    const key = unresolvedKeys.get(candidate.id) ?? generateOrderAttemptKey()
    unresolvedKeys.set(candidate.id, key)
    const outcome = await sendInvoiceFinalization(
      INVOICE_FINALIZATION_KIND.resend,
      { expectedVersion: detail.version },
      { idempotencyKey: key, companyId, invoiceId: candidate.id },
    )
    if (outcome.type === 'succeeded') {
      unresolvedKeys.delete(candidate.id)
      const finalization = outcome.data.finalization
      onLine({ ...candidate, result: finalization?.financeStatus === 'admitted' ? { kind: 'admitted' } : {
        kind: 'waiting',
        reason: financeReasonText(finalization?.lastOutcomeParsed?.reason) ?? finalization?.lastOutcome ?? null,
      } })
    } else if (outcome.type === 'http' && outcome.status < 500) {
      unresolvedKeys.delete(candidate.id)
      if (outcome.status === 401 || outcome.status === 403) return { denied: outcome.status }
      onLine({ ...candidate, result: { kind: 'refused', status: outcome.status } })
    } else {
      onLine({ ...candidate, result: { kind: 'unknown' } })
    }
  }
  return { denied: null }
}
