/**
 * Money amounts as TEXT — the only form a Finance amount takes in this client.
 *
 * Grammar source: Settings `ExactPositiveDecimalV1.Parse` (main@f386a1d, #256), which
 * Finance `PreparationValidator` uses for `money.amount` (#258 @fb482de):
 *   digits, at most one `.` that is neither first nor last; at least one non-zero
 *   digit; no sign, exponent, group separator or whitespace; leading and trailing
 *   zeros are PRESERVED byte-for-byte. Excess scale is `settings_decimal_scale_exceeded`.
 *
 * So, deliberately:
 *
 *  - an amount is NEVER converted to `number` and never re-written. The server keeps
 *    the text byte-for-byte, so the client does too — `"007.10"` stays `"007.10"`;
 *  - the client has NO scale. The approved scale lives in the server-side money profile
 *    (`MoneyProfileV1.Scale`), which no Finance read exposes. Too many fraction digits
 *    is reported by the server as an issue; the client does not guess a limit;
 *  - display formatting only regroups the digits it was given. It never pads, trims or
 *    rounds: "1000" is shown as "1.000", not "1.000,00".
 */

/** The server's lexical grammar, sign-free. */
const WIRE_DECIMAL_RE = /^([0-9]+)(?:\.([0-9]+))?$/

/** A source amount: lexically valid and not zero (spec §2: 0 is not a realised receipt). */
export function isPositiveDecimalText(value: unknown): value is string {
  return typeof value === 'string' && WIRE_DECIMAL_RE.test(value) && /[1-9]/.test(value)
}

/**
 * An UNALLOCATED amount: the same grammar, zero allowed. A fully allocated or reversed
 * source legitimately has nothing left (spec §6: "yeniden dağıtılabilir tutar 0").
 */
export function isNonNegativeDecimalText(value: unknown): value is string {
  return typeof value === 'string' && WIRE_DECIMAL_RE.test(value)
}

export type AmountInputError =
  | 'required'
  /** A `.`, a space, a sign, an exponent or any non-digit other than one comma. */
  | 'format'
  /** Only zeros. A zero amount is not a realised receipt (spec §2). */
  | 'not-positive'

export type AmountInputResult =
  | { readonly ok: true; readonly wire: string }
  | { readonly ok: false; readonly error: AmountInputError }

/**
 * What a person types into the Turkish form → wire text.
 *
 * Input grammar (a reversible UX choice, not money policy): digits with at most ONE
 * comma as the decimal separator — the tr-TR convention. A dot is refused outright
 * instead of being interpreted, because in tr-TR "1.000" means one thousand while on
 * the wire it means one. Refusing is the only reading that can never turn a thousand
 * into a one. Apart from comma → dot, the digits are sent exactly as typed.
 */
export function parseAmountInput(input: string): AmountInputResult {
  const text = input.trim()
  if (text.length === 0) return { ok: false, error: 'required' }
  const match = /^([0-9]+)(?:,([0-9]+))?$/.exec(text)
  if (match === null) return { ok: false, error: 'format' }
  const wire = match[2] === undefined ? match[1] : `${match[1]}.${match[2]}`
  if (!isPositiveDecimalText(wire)) return { ok: false, error: 'not-positive' }
  return { ok: true, wire }
}

/** Fraction digits exactly as written: "1000.10" → 2, "1000" → 0. */
export function fractionDigits(wire: string): number {
  const dot = wire.indexOf('.')
  return dot === -1 ? 0 : wire.length - dot - 1
}

/** Wire text → what the person would type (`.` → `,`), for editing an existing draft. */
export function amountInputFromWire(wire: string): string {
  return wire.replace('.', ',')
}

/**
 * tr-TR display of wire text: `.` groups thousands, `,` separates the fraction.
 * Returns `null` for anything outside the grammar, so a caller cannot accidentally
 * print a malformed value as if it were an amount.
 */
export function formatDecimalTextTr(wire: string): string | null {
  const match = WIRE_DECIMAL_RE.exec(wire)
  if (match === null) return null
  const grouped = match[1].replace(/\B(?=(?:[0-9]{3})+$)/g, '.')
  return match[2] === undefined ? grouped : `${grouped},${match[2]}`
}

/**
 * A POS commission as typed: the same tr-TR grammar as `parseAmountInput`, but zero is a real
 * answer here (a bank that charges no commission), so only the shape is checked (DEC-FIN-014).
 */
export function parseNonNegativeAmountInput(input: string): AmountInputResult {
  const text = input.trim()
  if (text.length === 0) return { ok: false, error: 'required' }
  const match = /^([0-9]+)(?:,([0-9]+))?$/.exec(text)
  if (match === null) return { ok: false, error: 'format' }
  return { ok: true, wire: match[2] === undefined ? match[1] : `${match[1]}.${match[2]}` }
}

function exactOf(wire: string): { readonly unscaled: bigint; readonly scale: number } | null {
  const match = WIRE_DECIMAL_RE.exec(wire)
  if (match === null) return null
  const fraction = match[2] ?? ''
  return { unscaled: BigInt(match[1] + fraction), scale: fraction.length }
}

/**
 * `a − b` as exact wire text at the larger scale, or `null` when either is not wire text or the
 * result would not be positive. BigInt only — never `number`, never rounded. The server derives
 * the POS bank net the same way; the client uses this for a preview and to check the server's
 * three amounts agree, never as the stored value.
 */
export function positiveDifference(a: string, b: string): string | null {
  const left = exactOf(a)
  const right = exactOf(b)
  if (left === null || right === null) return null
  const scale = Math.max(left.scale, right.scale)
  const difference = left.unscaled * 10n ** BigInt(scale - left.scale) - right.unscaled * 10n ** BigInt(scale - right.scale)
  if (difference <= 0n) return null
  const digits = difference.toString().padStart(scale + 1, '0')
  return scale === 0 ? digits : `${digits.slice(0, digits.length - scale)}.${digits.slice(digits.length - scale)}`
}

/** Exact numeric equality of two wire texts ("974.5" equals "974.50"). */
export function sameDecimal(a: string, b: string): boolean {
  const left = exactOf(a)
  const right = exactOf(b)
  if (left === null || right === null) return false
  const scale = Math.max(left.scale, right.scale)
  return left.unscaled * 10n ** BigInt(scale - left.scale) === right.unscaled * 10n ** BigInt(scale - right.scale)
}

/**
 * S10 inceleme (2): the exact sum of non-negative wire texts at the largest scale (BigInt only, never rounded), or `null`
 * when any is not wire text. Display only (the reserved refund requests' total); the server's figure decides.
 */
export function addAmountTexts(values: readonly string[]): string | null {
  const parts = values.map(exactOf)
  if (parts.some((part) => part === null)) return null
  const exact = parts as readonly { readonly unscaled: bigint; readonly scale: number }[]
  const scale = exact.reduce((max, part) => Math.max(max, part.scale), 0)
  const sum = exact.reduce((total, part) => total + part.unscaled * 10n ** BigInt(scale - part.scale), 0n)
  if (sum < 0n) return null
  const digits = sum.toString().padStart(scale + 1, '0')
  return scale === 0 ? digits : `${digits.slice(0, digits.length - scale)}.${digits.slice(digits.length - scale)}`
}
