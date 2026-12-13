/**
 * Pure helpers of the home charts. Nothing here adds money: the inbox helper counts received records, and a bar length is
 * the server's decimal text drawn as a length (never printed, never summed).
 */
import { DURATION_DEFINED, type WorkInbox } from '../work/workInboxContract'

export const RECEIVABLE_AGING_REPORT_ID = 'receivable-aging-summary'
export const AGING_BUCKETS = ['notDue', 'overdue0To30', 'overdue31To60', 'overdue61To90', 'overdue90Plus', 'dueUnknown'] as const

export interface KindCounts { readonly kind: string; readonly overdue: number; readonly notOverdue: number; readonly unknown: number }

/** Counts of the received inbox items per kind and due state, in the order the kinds first appear. */
export function countInbox(inbox: WorkInbox): readonly KindCounts[] {
  const counts = new Map<string, { overdue: number; notOverdue: number; unknown: number }>()
  for (const item of inbox.items) {
    const entry = counts.get(item.kind) ?? { overdue: 0, notOverdue: 0, unknown: 0 }
    if (item.duration.state !== DURATION_DEFINED) entry.unknown++
    else if (item.duration.isOverdue) entry.overdue++
    else entry.notOverdue++
    counts.set(item.kind, entry)
  }
  return [...counts.entries()].map(([kind, entry]) => ({ kind, ...entry }))
}

/** A bar's drawn length only: the server's invariant decimal text as a number (null draws nothing). */
export const barLength = (wire: string | null): number => (wire === null ? 0 : Number(wire))
