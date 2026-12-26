/**
 * AG-038 (DEC-STK-001, URT-D22, YOL-D144): the ready stock chart's figures — the server's whole-report cards, read by id as the
 * server wrote them. Nothing is added: "our stock" and customer / fason / emanet goods stay two sides, units stay apart, and a
 * free card the server withheld (not calculable) stays absent (never 0).
 */
import type { ReportTable } from '../reportingContract'
import { isDecimalText, summaryDecimal } from '../reportChartData'

export const MEASURES = ['Physical', 'Allocated', 'Available', 'Blocked'] as const
export type Measure = (typeof MEASURES)[number]
export const OWN = 'ready'
export const THIRD_PARTY = 'readyThirdParty'
export const SIDES = [OWN, THIRD_PARTY] as const
export type Side = (typeof SIDES)[number]

/** A unit's card suffix: `Kg`, `Pieces` or `Base:<code>` (the code as the server sent it). */
const cardId = (side: Side, measure: Measure, unit: string) => `${side}${measure}${unit}`
const isUnit = (unit: string) => unit === 'Kg' || unit === 'Pieces' || (unit.startsWith('Base:') && unit.length > 'Base:'.length)

/** The units the server lists cards for, in its order (kg, pieces, then each base unit); never a unit it did not list. */
export function readyStockUnits(table: ReportTable): readonly string[] {
  const units: string[] = []
  for (const item of table.summary) {
    for (const side of SIDES) {
      for (const measure of MEASURES) {
        const prefix = `${side}${measure}`
        // "readyThirdParty…" also starts with "ready"; the measure right after the side tells them apart.
        if (!item.id.startsWith(prefix)) continue
        const unit = item.id.slice(prefix.length)
        if (isUnit(unit) && !units.includes(unit)) units.push(unit)
      }
    }
  }
  return units
}

/** The server's card text of one figure, or null when it is not listed (withheld as incomplete, or no such card). */
export const readyCard = (table: ReportTable, side: Side, measure: Measure, unit: string) => summaryDecimal(table, cardId(side, measure, unit)) ?? null

/** The server's count of labels whose free quantity it could not calculate on one side (null when it lists none). */
export const readyIncomplete = (table: ReportTable, side: Side) => summaryDecimal(table, `${side}AvailableIncomplete`) ?? null

/**
 * Readable when every ready card the server listed is a single decimal and the own kilogram cards are there (the server always
 * lists them); the free one may be missing only together with its incomplete count.
 */
export function readyStockReadable(table: ReportTable): boolean {
  const cards = table.summary.filter((item) => item.id.startsWith(OWN))
  if (cards.some((item) => summaryDecimal(table, item.id) === null || !isDecimalText(item.value))) return false
  const ownIncomplete = readyIncomplete(table, OWN) !== null
  return MEASURES.every((measure) => readyCard(table, OWN, measure, 'Kg') !== null || (measure === 'Available' && ownIncomplete))
}
