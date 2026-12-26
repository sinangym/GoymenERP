import { isAmbiguousDecimalInput } from './decimalInput'
import { DECIMAL_INPUT_TEXT } from './decimalInputText'

/**
 * Shown as soon as one of a form's number fields holds an ambiguous thousands dot ("12.000"), so the person sees why the
 * value is not taken before submitting. Nothing is converted; the field keeps what was typed.
 */
export function DecimalInputNote({ values }: { readonly values: readonly string[] }) {
  if (!values.some(isAmbiguousDecimalInput)) return null
  // A polite live note while typing; the submit-time refusal stays the form's own alert.
  return <p role="status" data-testid="decimal-input-ambiguous">{DECIMAL_INPUT_TEXT.ambiguous}</p>
}
