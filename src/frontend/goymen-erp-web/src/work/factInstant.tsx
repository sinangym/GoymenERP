/**
 * Screen review G7 (#1337 review P3s): a decision fact that IS an instant is marked as one where it is read, not
 * guessed from its text, so a free-text value that happens to look like an instant is shown as written. It reads as
 * the rest of Onaylarım ("28 Kas 2026 12:00") and keeps the server's exact value machine-readable in `<time dateTime>`,
 * as the İş kutusu does.
 */
import { formatInstant } from './workText'

export interface FactInstant {
  readonly instant: string
}

/** Marks a nullable server instant; null stays null so the panel shows its own "none" text. */
export function instant(value: string): FactInstant
export function instant(value: string | null): FactInstant | null
export function instant(value: string | null): FactInstant | null {
  return value === null ? null : { instant: value }
}

export function isFactInstant(value: unknown): value is FactInstant {
  return typeof value === 'object' && value !== null && typeof (value as FactInstant).instant === 'string'
}

export function FactInstantText({ value }: { readonly value: FactInstant }) {
  return <time dateTime={value.instant}>{formatInstant(value.instant)}</time>
}

/** For a panel that renders its values directly: the instant as `<time>`, or null for the panel's "none" text. */
export function instantNode(value: string | null) {
  return value === null ? null : <FactInstantText value={{ instant: value }} />
}

/**
 * A field the server contract names as an instant (`…AtUtc`). For panels that render a record by its field names:
 * the name, not the text of the value, decides that it is shown as a date and time.
 */
export function isInstantField(key: string): key is `${string}AtUtc` {
  return key.endsWith('AtUtc')
}
