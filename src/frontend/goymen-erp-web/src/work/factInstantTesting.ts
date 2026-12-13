/** Test-only: how a decision panel must show one expected fact value (screen review G7). */
import { expect } from 'vitest'
import { formatInstant } from './workText'

/** An ISO-8601 instant as the server sends it. Used only to decide what a test expects, never by the panels. */
const ISO_INSTANT = /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}(?::\d{2}(?:\.\d+)?)?(?:Z|[+-]\d{2}:\d{2})$/

/**
 * A plain value appears as written. An instant appears as `<time dateTime="<the exact server value>">` reading as
 * Onaylarım does, and its raw text never appears; matching the exact `dateTime` keeps two instants of the same minute
 * apart.
 */
export function expectFactShown(container: Element, value: string): void {
  if (!ISO_INSTANT.test(value)) {
    expect(container.textContent).toContain(value)
    return
  }
  const time = [...container.querySelectorAll('time')].find((element) => element.getAttribute('datetime') === value)
  expect(time, `no <time dateTime="${value}">`).toBeDefined()
  expect(time?.textContent).toBe(formatInstant(value))
  expect(container.textContent).not.toContain(value)
}
