/**
 * B2c-3: the service (HZM) line choice of S-08, kept apart from the components so they export components only. A line is
 * chosen with a quantity the person typed (proposed: the server's remaining quantity); the text is canonicalised as text
 * (./wirePrimitives.ts `parseQuantityInput`), never through a JS number, and no cap is computed here — the server answers a
 * larger quantity with 409 `service_line_over_invoiced`.
 */
import type { InvoiceServiceLineCandidate, InvoiceServiceLineChoice } from './invoiceServiceLineContract'
import { parseQuantityInput, type QuantityInputError } from './wirePrimitives'

/** One line's input: chosen or not, and the quantity text as typed. */
export interface ServiceLineDraft {
  readonly chosen: boolean
  readonly quantity: string
}

/** The inputs keyed by order line id; a line without an entry is not chosen and proposes its remaining quantity. */
export type ServiceLineDrafts = Readonly<Record<string, ServiceLineDraft>>

export const draftOf = (drafts: ServiceLineDrafts, line: InvoiceServiceLineCandidate): ServiceLineDraft =>
  drafts[line.salesOrderLineId] ?? { chosen: false, quantity: line.remaining }

export type ServiceLineSelection =
  | { readonly ok: true; readonly choices: readonly InvoiceServiceLineChoice[] }
  | { readonly ok: false; readonly errors: Readonly<Record<string, QuantityInputError>> }

/** The chosen lines in the list's order with their canonical quantities, or the input error of every chosen line that has one. */
export function serviceLineSelection(
  lines: readonly InvoiceServiceLineCandidate[],
  drafts: ServiceLineDrafts,
): ServiceLineSelection {
  const choices: InvoiceServiceLineChoice[] = []
  const errors: Record<string, QuantityInputError> = {}
  for (const line of lines) {
    const draft = draftOf(drafts, line)
    if (!draft.chosen) continue
    const parsed = parseQuantityInput(draft.quantity)
    if (parsed.ok) {
      choices.push({ salesOrderId: line.salesOrderId, salesOrderLineId: line.salesOrderLineId, quantity: parsed.value })
    } else {
      errors[line.salesOrderLineId] = parsed.error
    }
  }
  return Object.keys(errors).length > 0 ? { ok: false, errors } : { ok: true, choices }
}
