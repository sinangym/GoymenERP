/**
 * YOL-D268 (ASSUMPTION-YOLD268-1): the one direction sentence for a "12.500"-shaped number. The server constant
 * (`DecimalEntryText.AmbiguousHint`) and the opening converter carry the same text; a converter test pins all three.
 */
export const NUMBER_ENTRY_TEXT = {
  ambiguous: 'On iki bin beş yüz için 12500, on iki buçuk için 12,5 yazın.',
  /** A direct command takes the canonical text; its comma refusal is not the screen sentence above. */
  commandComma: 'Komutta ondalık ayırıcı nokta olmalı: 12.5',
  fractionExample: (integer: string, fraction: string): string =>
    `${integer} virgül ${fraction} için ${integer},${fraction} yazın.`,
} as const
