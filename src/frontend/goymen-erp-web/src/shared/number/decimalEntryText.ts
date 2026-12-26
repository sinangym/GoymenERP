import { NUMBER_ENTRY_TEXT } from './numberEntryText'

/**
 * YOL-D268 (ASSUMPTION-YOLD268-1), the screen side of the server's `DecimalEntryText`:
 *
 *  - a text of the shape `^[0-9]{1,3}(\.[0-9]{3})+$` ("12.500", "1.250.000") is ambiguous — twelve thousand five
 *    hundred for a Turkish reader, twelve and a half for the system — and is never sent; the screen stops with
 *    `NUMBER_ENTRY_TEXT.ambiguous`;
 *  - what a screen sends is the system form: a parsed value that would read "843.996" gets one trailing "0"
 *    ("843.9960", the same value), so the server, which refuses the shape, never sees it from a machine.
 *
 * Only the opening screens use it; other forms keep their own grammar.
 */
const AMBIGUOUS_RE = /^[0-9]{1,3}(?:\.[0-9]{3})+$/

export function isAmbiguousDecimalText(text: string): boolean {
  return AMBIGUOUS_RE.test(text.trim())
}

/** Canonical wire text → the system form ("843.996" → "843.9960"; anything else unchanged). */
export function toSystemDecimalText(canonical: string): string {
  return AMBIGUOUS_RE.test(canonical) ? `${canonical}0` : canonical
}

/** The sentence, with the fraction reading of a single-dot value: "843.996" → "… 843 virgül 996 için 843,996 yazın." */
export function ambiguousDecimalHint(text: string): string {
  const value = text.trim()
  const parts = value.split('.')
  if (!AMBIGUOUS_RE.test(value) || parts.length !== 2) return NUMBER_ENTRY_TEXT.ambiguous
  return `${NUMBER_ENTRY_TEXT.ambiguous} ${NUMBER_ENTRY_TEXT.fractionExample(parts[0], parts[1])}`
}
