/**
 * AG-032 (Q-05): pure helpers of the report charts. Nothing here adds, converts or derives a figure: a summary value is the
 * server's text, read by its id; a bar's length is that text drawn as a length (`barLength`), never printed or summed.
 */
import type { ReportTable } from './reportingContract'

const DECIMAL = /^-?\d+(?:\.\d+)?$/

/** A canonical invariant decimal as the server writes it (`12.5`, `-3`, `0`). */
export const isDecimalText = (value: string | null | undefined): value is string => typeof value === 'string' && DECIMAL.test(value)

/**
 * The server's value of one summary item: `undefined` when the server did not list it, `null` when it is listed but is not a
 * decimal or is listed twice (a malformed answer is never drawn), otherwise the server's text unchanged.
 */
export function summaryDecimal(table: ReportTable, id: string): string | null | undefined {
  const items = table.summary.filter((item) => item.id === id)
  if (items.length === 0) return undefined
  return items.length === 1 && isDecimalText(items[0].value) ? items[0].value : null
}

/** The server's values of summary items that must all be present; null when one is missing or malformed. */
export function requiredSummary(table: ReportTable, ids: readonly string[]): Readonly<Record<string, string>> | null {
  const values: Record<string, string> = {}
  for (const id of ids) {
    const value = summaryDecimal(table, id)
    if (value === undefined || value === null) return null
    values[id] = value
  }
  return values
}

/** A column's position in the table, or -1 (a chart that needs it treats the answer as malformed). */
export const columnIndex = (table: ReportTable, id: string) => table.columns.indexOf(id)
