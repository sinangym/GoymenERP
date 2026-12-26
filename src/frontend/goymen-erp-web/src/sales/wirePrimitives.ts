/**
 * Value shapes the Sales draft contract fixes before any DTO is pinned.
 *
 * Source: `docs/features/SALES_ORDER_DRAFT_JIT_SPEC_v1.md` §2 (#254 @ 290624d):
 *  - a business date is date-only `YYYY-MM-DD` and must be a real calendar date;
 *  - a quantity is a positive, finite, LOSSLESS decimal;
 *  - `version` is a lossless string, separate from the commercial revision.
 *
 * Deliberately NOT here: a scale or precision bound. §2 ties money/measure precision
 * to an approved profile that does not exist yet, so a digit limit invented here
 * would be exactly the "teknik limit diye uydurulmuş" value the spec forbids.
 */

const DATE_ONLY_RE = /^(\d{4})-(\d{2})-(\d{2})$/

/** `YYYY-MM-DD` naming a day that exists. 2026-02-29 does not. */
export function isDateOnly(value: unknown): value is string {
  if (typeof value !== 'string') return false
  const match = DATE_ONLY_RE.exec(value)
  if (match === null) return false
  const year = Number(match[1])
  const month = Number(match[2])
  const day = Number(match[3])
  if (year < 1 || month < 1 || month > 12 || day < 1) return false
  // Day 0 of the next month is the last day of this one. UTC, so no local offset can
  // move the answer across midnight.
  return day <= new Date(Date.UTC(year, month, 0)).getUTCDate()
}

/** Canonical wire decimal: no sign, no exponent, no leading zeros, no trailing fraction zeros. */
const CANONICAL_DECIMAL_RE = /^(0|[1-9]\d*)(\.\d*[1-9])?$/

/** A positive decimal in canonical form, as the client sends it. */
export function isPositiveDecimalString(value: unknown): value is string {
  return typeof value === 'string' && CANONICAL_DECIMAL_RE.test(value) && /[1-9]/.test(value)
}

/**
 * The number-input reader is shared by every module (ui/decimalInput.ts): re-exported here unchanged for the Sales callers,
 * so there is one reader and no copy.
 */
export {
  isAmbiguousDecimalInput as hasAmbiguousSeparator, parseDecimalInput, parseQuantityInput, type DecimalInput, type DecimalInputError, type QuantityInput, type QuantityInputError,
} from '../ui/decimalInput'

/**
 * A concurrency version: a lossless positive integer carried as a string.
 *
 * A JSON number is refused on purpose. §2 pins the string form, and a number above
 * 2^53 would already have been rounded by `JSON.parse` before any check could see it.
 */
export function isVersionString(value: unknown): value is string {
  return typeof value === 'string' && /^[1-9][0-9]*$/.test(value)
}

const UUID_RE = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i

/** A non-empty UUID. The all-zero UUID is not a reference to anything. */
export function isReferenceId(value: unknown): value is string {
  return typeof value === 'string' && UUID_RE.test(value) && /[1-9a-f]/i.test(value)
}
