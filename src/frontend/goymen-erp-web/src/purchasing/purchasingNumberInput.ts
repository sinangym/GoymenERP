/**
 * The purchasing screens' number fields, each with its own wire bounds, all read by the one shared reader
 * (ui/decimalInput.ts): Turkish "12.000,5" is read as written; an ambiguous "12.000" is refused and never read as 12.
 */
import { decimalFieldInput } from '../ui/decimalInput'

/** A manual cost of a receipt adjustment or a supplier return: above zero, 14 integer and 4 fraction digits at most. */
export function receiptCostInput(value: string): string | null {
  return decimalFieldInput(value, { maxIntegerDigits: 14, maxFractionDigits: 4, allowZero: false })
}

/** Weighed kilograms of a batch receipt label: above zero, 15 integer and 3 fraction digits at most. */
export function batchKgInput(value: string): string | null {
  return decimalFieldInput(value, { maxIntegerDigits: 15, maxFractionDigits: 3, allowZero: false })
}

/** Kilograms a supplier return takes from one source: zero is a value (nothing from that source), 3 fraction digits at most. */
export function returnSourceKgInput(value: string): string | null {
  return decimalFieldInput(value, { maxIntegerDigits: 15, maxFractionDigits: 3, allowZero: true })
}
