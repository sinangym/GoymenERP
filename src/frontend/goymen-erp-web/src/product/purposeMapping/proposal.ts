import { ROLE_KEYS, purposeRule, type PurchasePurpose, type ProposeRequest } from '../purposeProfile/contract'
import type { MappingRow } from './contract'

/** A card can take a bulk proposal only when it is active, has no pending proposal and every role was evaluated. */
export function proposalFor(row: MappingRow, purpose: PurchasePurpose, reason: string): ProposeRequest | 'notProposable' | 'purposeNotAllowed' {
  if (row.isDraft || row.pending !== null || !ROLE_KEYS.every((key) => typeof row.roles[key] === 'boolean')) return 'notProposable'
  const roles = { purchasable: row.roles.purchasable === true, sellable: row.roles.sellable === true,
    productionInput: row.roles.productionInput === true, productionOutput: row.roles.productionOutput === true }
  const profile = { roles, boughtForResale: row.boughtForResale === true, customerGoodsProcessing: row.customerGoodsProcessing === true,
    defaultPurchasePurpose: purpose, workCenters: row.workCenters }
  const rule = purposeRule(profile)
  if (rule === 'purposeMismatch') return 'purposeNotAllowed'
  if (rule !== null) return 'notProposable'
  return { proposalId: crypto.randomUUID(), expectedProductVersion: row.productVersion, expectedProfileVersion: row.profileVersion, ...profile, reason }
}
