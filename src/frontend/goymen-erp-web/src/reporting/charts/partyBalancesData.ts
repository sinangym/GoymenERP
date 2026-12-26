/**
 * AG-016 (YOL-D143): the party balance chart's rows — each row with a figure, read as the server wrote it (never summed or
 * converted). Null when a needed column is missing or a figure row is malformed (the chart then draws nothing).
 */
import { columnIndex, isDecimalText } from '../reportChartData'
import type { ReportTable } from '../reportingContract'

export const SIDES = ['Debit', 'Credit', 'Zero'] as const
export type Side = (typeof SIDES)[number]
const COLUMNS = ['partyCode', 'partyName', 'currencyId', 'balance', 'balanceSide'] as const

export interface BalanceRow { readonly key: string; readonly party: string; readonly currency: string; readonly balance: string; readonly side: Side }

/** The rows with a figure, in the table's order. */
export function partyBalanceRows(table: ReportTable): readonly BalanceRow[] | null {
  const at = Object.fromEntries(COLUMNS.map((id) => [id, columnIndex(table, id)])) as Record<(typeof COLUMNS)[number], number>
  if (Object.values(at).some((index) => index < 0)) return null
  const rows: BalanceRow[] = []
  for (const [index, row] of table.rows.entries()) {
    const currency = row[at.currencyId]
    if (currency === null) continue
    const balance = row[at.balance]
    const side = row[at.balanceSide]
    const party = row[at.partyCode]
    if (!isDecimalText(balance) || !SIDES.includes(side as Side) || party === null) return null
    rows.push({ key: `${index}`, party: row[at.partyName] === null ? party : `${party} — ${row[at.partyName]}`, currency, balance, side: side as Side })
  }
  return rows
}
