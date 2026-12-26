/** Who took a line out of an approved opening batch, when and why (`FinanceOpeningLineExclusionV1`); such a line is never recorded. */
export interface OpeningLineExclusion {
  readonly reason: string
  readonly excludedBy: string
  readonly excludedAtUtc: string
}

const FIELDS = ['excludedAtUtc', 'excludedBy', 'reason']
const INSTANT = /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d{1,7})?(?:Z|[+-]\d{2}:\d{2})$/
const FORMAT = new Intl.DateTimeFormat('tr-TR', { timeZone: 'Europe/Istanbul', dateStyle: 'short', timeStyle: 'short' })
const filled = (value: unknown): value is string => typeof value === 'string' && value.trim() !== ''

/** The exclusion of a line in `state`, null when it carries none, or undefined when the answer cannot be read. */
export function decodeOpeningLineExclusion(value: unknown, state: string): OpeningLineExclusion | null | undefined {
  if (value === null) return null
  if (typeof value !== 'object' || value === undefined || Array.isArray(value) || state !== 'Excluded') return undefined
  const { reason, excludedBy, excludedAtUtc, ...rest } = value as Record<string, unknown>
  if (Object.keys(rest).length > 0 || Object.keys(value).length !== FIELDS.length) return undefined
  if (!filled(reason) || !filled(excludedBy) || !filled(excludedAtUtc) || !INSTANT.test(excludedAtUtc) ||
    Number.isNaN(Date.parse(excludedAtUtc))) return undefined
  return { reason, excludedBy, excludedAtUtc }
}

/** "Çıkarıldı: gerekçe, kişi, tarih" on the line; a line taken out before the reason was kept shows its state alone. */
export function openingLineExclusionText(exclusion: OpeningLineExclusion): string {
  return `Çıkarıldı: ${exclusion.reason} (${exclusion.excludedBy}, ${FORMAT.format(new Date(exclusion.excludedAtUtc))})`
}
