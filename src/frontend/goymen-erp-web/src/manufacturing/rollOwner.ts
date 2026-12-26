/**
 * Whose material each parent roll of an order is, read from the label detail Inventory answers. One order may take in rolls of
 * different owners; the screen then names the owner of the chosen roll and asks once before an output or a process loss is sent.
 * This only shows a fact; the command and the server's owner rule are unchanged.
 */
import type { InventoryLabelDetailWithMovementTimeline } from '../inventory/labelDetailContract'

export interface RollOwner {
  readonly kind: 'Company' | 'Counterparty'
  readonly id: string
}

export type OrderRollOwners =
  /** One roll, one owner, or a form that does not need the owner. */
  | { readonly kind: 'single' }
  | { readonly kind: 'loading' }
  | { readonly kind: 'mixed' }
  /** The readable rolls name one owner, but at least one roll could not be read. */
  | { readonly kind: 'unreadable' }

/** The one owner of the roll: from this order's issue of it, before the issue from its stock. Null when it is not exactly one. */
export function rollOwnerOf(detail: InventoryLabelDetailWithMovementTimeline, orderId: string): RollOwner | null {
  const issued = detail.movementTimeline.entries
    .filter((entry) => entry.kind === 'Issue' && entry.sourceKind === 'manufacturing.input-issue'
      && entry.sourceId.toLowerCase() === orderId.toLowerCase())
    .flatMap((entry) => entry.lines.filter((line) => line.direction === 'Out'))
  const owners = new Map<string, RollOwner>()
  for (const position of issued.length > 0 ? issued : detail.balances.positions) {
    if (position.ownerKind !== 'Company' && position.ownerKind !== 'Counterparty') return null
    owners.set(ownerKey({ kind: position.ownerKind, id: position.ownerId }), { kind: position.ownerKind, id: position.ownerId })
  }
  return owners.size === 1 ? [...owners.values()][0] : null
}

/** `undefined` = still being read, `null` = could not be read. */
export function orderRollOwners(owners: readonly (RollOwner | null | undefined)[]): OrderRollOwners {
  if (owners.length < 2) return { kind: 'single' }
  if (new Set(owners.filter((owner) => owner != null).map(ownerKey)).size > 1) return { kind: 'mixed' }
  if (owners.includes(undefined)) return { kind: 'loading' }
  return owners.includes(null) ? { kind: 'unreadable' } : { kind: 'single' }
}

function ownerKey(owner: RollOwner): string {
  return `${owner.kind}:${owner.id.toLowerCase()}`
}
