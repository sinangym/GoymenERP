import { ACCOUNTING_CAPABILITY } from '../../accounting/capabilities'
import type { WorkInboxKind } from './types'

/** WP5: the Accounting approvals in the one inbox, each with the owner's existing approve control or route. */
export const ACCOUNTING_INBOX_KINDS: readonly WorkInboxKind[] = [
  // CORRECTION-MIN is outside the historical 64 T2 flows; decisions stay on the native approve-only Accounting route.
  { kind: 'accounting.fiscal-correction.v1', module: 'accounting', capability: ACCOUNTING_CAPABILITY.normalDraftApprove },
  { kind: 'accounting.manufacturing-cost-difference.v1', module: 'accounting', capability: ACCOUNTING_CAPABILITY.manufacturingCostDifferenceWorkDecision },
  { kind: 'accounting.posting-mapping.v1', module: 'accounting', capability: ACCOUNTING_CAPABILITY.postingMappingWorkDecision },
  { kind: 'accounting.approved-source-catalog.v1', module: 'accounting', capability: ACCOUNTING_CAPABILITY.approvedSourceCatalogWorkDecision },
  { kind: 'accounting.period-opening.v1', module: 'accounting', capability: ACCOUNTING_CAPABILITY.periodOpeningWorkDecision },
  // ROL-D12: the reopening approval has its own name.
  { kind: 'accounting.period-reopening.v1', module: 'accounting', capability: ACCOUNTING_CAPABILITY.periodReopeningWorkDecision },
  { kind: 'accounting.normal-journal-draft.v1', module: 'accounting', capability: ACCOUNTING_CAPABILITY.normalDraftWorkDecision },
  { kind: 'accounting.journal-reversal.v1', module: 'accounting', capability: ACCOUNTING_CAPABILITY.journalReversalWorkDecision },
  { kind: 'accounting.invoice-line-cogs-correction.v1', module: 'accounting', capability: ACCOUNTING_CAPABILITY.invoiceLineCogsCorrectionWorkDecision },
  { kind: 'accounting.invoiced-shipment-cost.v1', module: 'accounting', capability: ACCOUNTING_CAPABILITY.invoicedShipmentCostWorkDecision },
  { kind: 'accounting.purchase-cost-difference.v1', module: 'accounting', capability: ACCOUNTING_CAPABILITY.purchaseCostDifferenceWorkDecision },
  { kind: 'accounting.inventory-cost-cancellation.v1', module: 'accounting', capability: ACCOUNTING_CAPABILITY.inventoryCostCancellationWorkDecision },
  { kind: 'accounting.source-voucher.v1', module: 'accounting', capability: ACCOUNTING_CAPABILITY.sourceVoucherWorkDecision },
]
