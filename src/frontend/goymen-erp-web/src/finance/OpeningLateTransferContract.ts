/**
 * kural + YOL-D152 + YOL-D264: the strict decoder of `GET /api/v1/finance/opening-late-transfer[/review]` — whether a new
 * opening batch is a late (ek) one, the Settings last day and the opening journal's period. Exact keys; fails closed (null).
 */

import { isDateOnly } from './dateOnly'

export type OpeningLateTransferOutcome =
  | 'NotLate' | 'Late' | 'LateAfterLastDay' | 'LateAwaitingPeriodDecision' | 'GateUnavailable' | 'LastDayUnavailable'

export interface OpeningLateTransferView {
  readonly outcome: OpeningLateTransferOutcome
  readonly late: boolean
  readonly lastDay: string | null
  readonly periodOpen: boolean | null
  readonly openingDate: string | null
}

const OUTCOMES: readonly OpeningLateTransferOutcome[] =
  ['NotLate', 'Late', 'LateAfterLastDay', 'LateAwaitingPeriodDecision', 'GateUnavailable', 'LastDayUnavailable']
const LATE: readonly OpeningLateTransferOutcome[] = ['Late', 'LateAfterLastDay', 'LateAwaitingPeriodDecision']
const FIELDS = ['outcome', 'late', 'lastDay', 'periodOpen', 'openingDate'] as const

export function decodeOpeningLateTransfer(value: unknown): OpeningLateTransferView | null {
  if (typeof value !== 'object' || value === null || Array.isArray(value)) return null
  const source = value as Record<string, unknown>
  const keys = Object.keys(source)
  if (keys.length !== FIELDS.length || !FIELDS.every((field) => keys.includes(field))) return null
  const outcome = source.outcome
  if (typeof outcome !== 'string' || !OUTCOMES.includes(outcome as OpeningLateTransferOutcome)) return null
  const typed = outcome as OpeningLateTransferOutcome
  if (typeof source.late !== 'boolean' || source.late !== LATE.includes(typed)) return null
  if (source.lastDay !== null && !(typeof source.lastDay === 'string' && isDateOnly(source.lastDay))) return null
  if (source.openingDate !== null && !(typeof source.openingDate === 'string' && isDateOnly(source.openingDate))) return null
  if (source.periodOpen !== null && typeof source.periodOpen !== 'boolean') return null
  // A late outcome names the posted opening journal's date; a not-posted gate names neither the date nor the period.
  if (source.late && source.openingDate === null) return null
  if (typed === 'NotLate' && (source.openingDate !== null || source.periodOpen !== null)) return null
  return {
    outcome: typed, late: source.late, lastDay: source.lastDay as string | null, periodOpen: source.periodOpen as boolean | null,
    openingDate: source.openingDate as string | null,
  }
}
