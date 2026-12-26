/**
 * Reading what a person typed into a number field, without guessing.
 *
 * The number never passes through a JS `number`: the text is canonicalized as text (no leading zeros, no trailing fraction
 * zeros), so a 20-digit quantity keeps every digit.
 *
 * Turkish writing: `,` is the decimal separator and `.` groups thousands. A typed `.` is still read as the decimal separator
 * when it cannot be a thousands group (a pasted spreadsheet cell, "1234.5"). What is refused is the one input whose meaning
 * depends on the reader: ONE dot followed by exactly three digits ("12.000", "1.250") is twelve thousand to a Turkish reader
 * and twelve to the wire. A factor-of-1000 error on a steel order or an invoice is not a typo to correct silently, so the
 * person is asked to write it unambiguously. A full Turkish number with a comma decimal ("12.000,50", "1.234.567,8") has no
 * such doubt and is read as written; dots in groups without a comma ("1.234.567") are refused the same way as "12.000".
 *
 * Only the shape is judged here: scale, range and every amount stay the server's, so each field states its own bounds.
 */

export type DecimalInputError = 'required' | 'invalid' | 'ambiguous-separator'

export type DecimalInput =
  | { readonly ok: true; readonly value: string }
  | { readonly ok: false; readonly error: DecimalInputError }

export type QuantityInputError = DecimalInputError | 'not-positive'

export type QuantityInput =
  | { readonly ok: true; readonly value: string }
  | { readonly ok: false; readonly error: QuantityInputError }

/**
 * Dots between groups of three, then a comma and the fraction: the Turkish way of writing 12.000,50. The first group starts
 * with 1-9: a number written with a leading zero ("0.500,5", "012.000,5") is not a thousands group and is refused as invalid.
 */
const GROUPED_WITH_COMMA = /^([1-9][0-9]{0,2}(?:\.[0-9]{3})+),([0-9]+)$/
/**
 * Dots between groups of three and no comma: thousands to a Turkish reader, refused like "12.000". Leading zeros are not
 * counted ("012.000" is read as "12.000"), but a whole part of zero cannot be thousands: "0.125" and "00.125" are decimals.
 */
const GROUPED_WITHOUT_COMMA = /^0*[1-9][0-9]{0,2}(?:\.[0-9]{3})+$/

/** A non-negative decimal as typed, canonicalized as text. Zero is a value here (an explicit zero price is not "no price"). */
export function parseDecimalInput(raw: string): DecimalInput {
  const text = raw.trim()
  if (text.length === 0) return { ok: false, error: 'required' }
  const grouped = GROUPED_WITH_COMMA.exec(text)
  const plain = grouped === null ? text : `${grouped[1].replaceAll('.', '')},${grouped[2]}`
  if (grouped === null && GROUPED_WITHOUT_COMMA.test(text)) return { ok: false, error: 'ambiguous-separator' }
  const match = /^([0-9]+)(?:([.,])([0-9]+))?$/.exec(plain)
  if (match === null) return { ok: false, error: 'invalid' }
  const integer = match[1].replace(/^0+(?=\d)/, '')
  const fraction = (match[3] ?? '').replace(/0+$/, '')
  return { ok: true, value: fraction.length > 0 ? `${integer}.${fraction}` : integer }
}

/** A quantity: the same reading, and it must be above zero. */
export function parseQuantityInput(raw: string): QuantityInput {
  const decimal = parseDecimalInput(raw)
  if (!decimal.ok) return decimal
  if (!/[1-9]/.test(decimal.value)) return { ok: false, error: 'not-positive' }
  return decimal
}

/** True for the one shape refused because a Turkish reader and the wire read it differently ("12.000", "1.234.567"). */
export function isAmbiguousDecimalInput(raw: string): boolean {
  const parsed = parseDecimalInput(raw)
  return !parsed.ok && parsed.error === 'ambiguous-separator'
}

export interface DecimalFieldBounds {
  /** The most integer digits the field's wire accepts. */
  readonly maxIntegerDigits: number
  /** The most fraction digits the field's wire accepts, counted as typed (a typed fourth digit on a scale-3 field is refused). */
  readonly maxFractionDigits: number
  /** Whether zero is a value of this field. */
  readonly allowZero: boolean
}

/** The field's canonical wire text, or null for anything else (empty, malformed, ambiguous, out of the field's bounds). */
export function decimalFieldInput(raw: string, bounds: DecimalFieldBounds): string | null {
  const parsed = parseDecimalInput(raw)
  if (!parsed.ok) return null
  const typedFraction = /[.,]([0-9]+)$/.exec(raw.trim())?.[1] ?? ''
  const integer = parsed.value.split('.')[0]
  if (integer.length > bounds.maxIntegerDigits || typedFraction.length > bounds.maxFractionDigits) return null
  if (!bounds.allowZero && !/[1-9]/.test(parsed.value)) return null
  return parsed.value
}

/**
 * A server value as a number field shows it again, the Turkish way: the decimal point becomes a comma ("1.25" → "1,25",
 * "12.125" → "12,125"), digits untouched. Read back by the same reader it gives the same value, so a prefilled field saved
 * unchanged never turns into an ambiguous "12.125" or into a thousand times more. Anything that is not a plain decimal is
 * returned as it is (the field then shows the reader's own refusal).
 */
export function decimalInputText(wire: string): string {
  return /^-?[0-9]+(\.[0-9]+)?$/.test(wire) ? wire.replace('.', ',') : wire
}
