import type { InventoryLabelDetailWithMovementTimeline } from '../inventory/labelDetailContract'
import { OUTPUT_INVENTORY_TEXT } from './manufacturingText'

export interface OutputOwnershipSnapshot {
  readonly ownerKind: 'Company' | 'Counterparty'
  readonly ownerId: string
  readonly custodianKind: 'Company' | 'Counterparty'
  readonly custodianId: string
}

/**
 * The output's owner/custodian, derived from this order's own immutable input-issue trace, or why it cannot be:
 * the timeline was truncated (`windowFull`), so the trace cannot be proved complete; or the trace is missing or
 * names more than one full position. Only `ready` lets an output be sent.
 */
export type IssuedOwnership =
  | { readonly kind: 'ready'; readonly snapshot: OutputOwnershipSnapshot }
  | { readonly kind: 'truncated' }
  | { readonly kind: 'unresolved' }

export function issuedOutputOwnership(
  detail: InventoryLabelDetailWithMovementTimeline,
  orderId: string,
): IssuedOwnership {
  if (detail.movementTimeline.windowFull) return { kind: 'truncated' }
  const positions = detail.movementTimeline.entries
    .filter((entry) =>
      entry.kind === 'Issue' && entry.sourceKind === 'manufacturing.input-issue' &&
      entry.sourceId === orderId && entry.sourceGrain === 'Line' && entry.sourceLineId !== null)
    .flatMap((entry) => entry.lines.filter((line) => line.direction === 'Out'))
  if (positions.length === 0) return { kind: 'unresolved' }
  const distinct = new Map<string, (typeof positions)[number]>()
  for (const position of positions) {
    const key = JSON.stringify([
      position.ownerKind, position.ownerId, position.custodianKind, position.custodianId,
      position.locationId, position.productId, position.block,
    ])
    distinct.set(key, position)
  }
  if (distinct.size !== 1) return { kind: 'unresolved' }
  const [position] = distinct.values()
  return {
    kind: 'ready',
    snapshot: {
      ownerKind: position.ownerKind,
      ownerId: position.ownerId,
      custodianKind: position.custodianKind,
      custodianId: position.custodianId,
    },
  }
}

/** Why an output cannot be sent yet, in the user's words; a truncated trace is named as truncated. */
export function ownershipRefusal(ownership: IssuedOwnership | null): string {
  return ownership?.kind === 'truncated'
    ? OUTPUT_INVENTORY_TEXT.issuedOwnershipTruncated
    : OUTPUT_INVENTORY_TEXT.issuedOwnershipRequired
}
