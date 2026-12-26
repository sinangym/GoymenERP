import { parseQuantityInput } from '../sales/wirePrimitives'
import { OUTPUT_WIDTH_TEXT } from './outputWidthText'

/** URT-D124: a measured width as the command carries it — nothing typed is none, never zero; at most 3 decimals. */
export function parseMeasuredWidth(text: string):
  | { readonly ok: true; readonly value: string | null }
  | { readonly ok: false; readonly error: string } {
  if (text.trim() === '') return { ok: true, value: null }
  const parsed = parseQuantityInput(text)
  if (!parsed.ok) {
    return { ok: false, error: parsed.error === 'ambiguous-separator' ? OUTPUT_WIDTH_TEXT.widthAmbiguous : OUTPUT_WIDTH_TEXT.widthFormat }
  }
  return /\.\d{4,}$/.test(parsed.value) ? { ok: false, error: OUTPUT_WIDTH_TEXT.widthFormat } : { ok: true, value: parsed.value }
}
