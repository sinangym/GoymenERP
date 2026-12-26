/**
 * The Accounting route table, ready for the shell owner to spread into `shell/router.tsx` as
 * `...accountingRoutes` (see ./SHARED_MOUNT_HANDOFF.md).
 *
 * Every route is wrapped in `<CapabilityRoute>`: while the server keeps the capability staged, the
 * route mounts nothing and renders the same neutral not-found block any unknown path gets. The static
 * `donemler/yeni` is declared before any parameter route. The approval and the close are controls of
 * the period list, not routes.
 */

import type { ReactNode } from 'react'
import type { RouteObject } from 'react-router'
import { CapabilityRoute } from '../shell/CapabilityRoute'
import { useShellState } from '../shell/shellContext'
import { hasCapability } from '../shell/shellState'
import type { CapabilityId } from '../shell/capabilities'
import { ACCOUNTING_CAPABILITY, ACCOUNTING_ROUTE, type AccountingCapabilityId } from './capabilities'
import { PeriodsPage } from './PeriodsPage'
import { PeriodProposePage } from './PeriodProposePage'
import { JournalDetailPage, JournalsPage } from './JournalPages'
import { FiscalClassificationPage } from './FiscalClassificationPage'
import { FiscalCorrectionPanel } from './FiscalCorrectionPanel'
import { PostingQueuesPage } from './PostingQueuesPage'
import { TrialBalancePage } from './TrialBalancePage'
import { AccountPlanPage } from './AccountPlanPage'
import { ManufacturingCostDifferencesPage } from './ManufacturingCostDifferencesPage'
import { InvoiceLineCogsCorrectionPage } from './InvoiceLineCogsCorrectionPage'
import { JournalReversalApprovalPage } from './JournalReversalPages'
import { FinanceRejectionsPage } from './FinanceRejectionsPage'
import { GeneralManagerReversalsPage } from './GeneralManagerReversalsPage'
import { ReconciliationPage } from './ReconciliationPage'
import { SourceVouchersPage } from './SourceVouchersPage'
import { CogsMappingPage } from './CogsMappingPage'
import { InventoryCostProposalsPage } from './InventoryCostProposalsPage'
import {
  NormalJournalDraftCreatePage,
  NormalJournalDraftPage,
} from './NormalJournalDraftPages'

/**
 * `CapabilityRoute` types its prop as the shell's `CapabilityId` union, which does not yet contain the
 * Accounting ids — adding them is the shell owner's edit (the handoff). The cast is confined here (the
 * Manufacturing / Product pattern): it widens a compile-time union and changes NO runtime behaviour,
 * because `hasCapability` compares a plain string against the server's published list, so an
 * unpublished id still fails closed.
 */
function gate(capability: AccountingCapabilityId, children: ReactNode) {
  return <CapabilityRoute capability={capability as CapabilityId}>{children}</CapabilityRoute>
}

export const accountingRoutes: RouteObject[] = [
  { path: 'muhasebe/mali-duzeltme-onay', element: gate(ACCOUNTING_CAPABILITY.normalDraftApprove, <FiscalCorrectionPanel />) },
  { path: ACCOUNTING_ROUTE.fiscalClassifications.slice(1), element: gate(ACCOUNTING_CAPABILITY.fiscalClassificationsManage, <FiscalClassificationPage />) },
  { path: ACCOUNTING_ROUTE.invoicedShipmentPrepare.slice(1), element: gate(ACCOUNTING_CAPABILITY.invoicedShipmentPrepare, <InventoryCostWorkspace kind={1} />) },
  { path: ACCOUNTING_ROUTE.invoicedShipmentApprove.slice(1), element: gate(ACCOUNTING_CAPABILITY.invoicedShipmentApprove, <InventoryCostWorkspace kind={1} />) },
  { path: ACCOUNTING_ROUTE.invoicedShipmentReverse.slice(1), element: gate(ACCOUNTING_CAPABILITY.invoicedShipmentReverse, <InventoryCostWorkspace kind={1} />) },
  { path: ACCOUNTING_ROUTE.invoicedShipmentReverseApprove.slice(1), element: gate(ACCOUNTING_CAPABILITY.invoicedShipmentReverseApprove, <InventoryCostWorkspace kind={1} />) },
  { path: ACCOUNTING_ROUTE.purchaseCostPrepare.slice(1), element: gate(ACCOUNTING_CAPABILITY.purchaseCostPrepare, <InventoryCostWorkspace kind={2} />) },
  { path: ACCOUNTING_ROUTE.purchaseCostApprove.slice(1), element: gate(ACCOUNTING_CAPABILITY.purchaseCostApprove, <InventoryCostWorkspace kind={2} />) },
  { path: ACCOUNTING_ROUTE.postingMappings.slice(1), element: gate(ACCOUNTING_CAPABILITY.postingMappingsRead, <PostingMappingWorkspace />) },
  { path: ACCOUNTING_ROUTE.sourceVouchers.slice(1), element: gate(ACCOUNTING_CAPABILITY.sourceVouchers, <SourceVoucherWorkspace />) },
  { path: ACCOUNTING_ROUTE.invoiceLineCogsPrepare.slice(1), element: gate(ACCOUNTING_CAPABILITY.invoiceLineCogsPrepare, <InvoiceLineCogsCorrectionPage mode="prepare" />) },
  { path: ACCOUNTING_ROUTE.invoiceLineCogsApprove.slice(1), element: gate(ACCOUNTING_CAPABILITY.invoiceLineCogsApprove, <InvoiceLineCogsCorrectionPage mode="approve" />) },
  { path: ACCOUNTING_ROUTE.costDifferencePrepare.slice(1), element: gate(ACCOUNTING_CAPABILITY.costDifferencePrepare, <ManufacturingCostDifferencesPage mode="prepare" />) },
  { path: ACCOUNTING_ROUTE.costDifferenceApprove.slice(1), element: gate(ACCOUNTING_CAPABILITY.costDifferenceApprove, <ManufacturingCostDifferencesPage mode="approve" />) },
  {
    path: ACCOUNTING_ROUTE.normalDraftCreate.slice(1),
    element: gate(ACCOUNTING_CAPABILITY.normalDraftCreate, <NormalJournalDraftCreatePage />),
  },
  {
    path: ACCOUNTING_ROUTE.normalDraftDetail.slice(1),
    element: gate(ACCOUNTING_CAPABILITY.normalDraftDetail, <NormalJournalDraftPage mode="own" />),
  },
  {
    path: ACCOUNTING_ROUTE.normalDraftApprove.slice(1),
    element: gate(ACCOUNTING_CAPABILITY.normalDraftApprove, <NormalJournalDraftPage mode="approve" />),
  },
  { path: ACCOUNTING_ROUTE.periodsPropose.slice(1), element: gate(ACCOUNTING_CAPABILITY.periodsPropose, <PeriodProposePage />) },
  { path: ACCOUNTING_ROUTE.periodsList.slice(1), element: gate(ACCOUNTING_CAPABILITY.periodsList, <PeriodsPage />) },
  { path: ACCOUNTING_ROUTE.journalsList.slice(1), element: gate(ACCOUNTING_CAPABILITY.journalsList, <JournalsPage />) },
  // S9a: the provider's own menu route (permission `accounting.journals.read`, the list endpoint's own).
  { path: ACCOUNTING_ROUTE.financeRejectionsList.slice(1), element: gate(ACCOUNTING_CAPABILITY.financeRejectionsList, <FinanceRejectionsPage />) },
  {
    path: ACCOUNTING_ROUTE.journalsDetail.slice(1),
    element: gate(ACCOUNTING_CAPABILITY.journalsDetail, <JournalDetailPage />),
  },
  {
    path: ACCOUNTING_ROUTE.postingQueues.slice(1),
    element: gate(ACCOUNTING_CAPABILITY.postingQueues, <PostingQueuesPage />),
  },
  {
    path: ACCOUNTING_ROUTE.trialBalance.slice(1),
    element: gate(ACCOUNTING_CAPABILITY.trialBalance, <TrialBalancePage />),
  },
  {
    path: ACCOUNTING_ROUTE.accountPlan.slice(1),
    element: gate(ACCOUNTING_CAPABILITY.accountPlan, <AccountPlanPage />),
  },
  // S26b: a menu route (not an Onaylarım item).
  {
    path: ACCOUNTING_ROUTE.journalReversalGeneralManager.slice(1),
    element: gate(ACCOUNTING_CAPABILITY.journalReversalGeneralManager, <GeneralManagerReversalsPage />),
  },
  {
    path: ACCOUNTING_ROUTE.journalReversalApprove.slice(1),
    element: gate(ACCOUNTING_CAPABILITY.journalReversalApprove, <JournalReversalApprovalPage />),
  },
  { path: ACCOUNTING_ROUTE.reconciliation.slice(1), element: gate(ACCOUNTING_CAPABILITY.reconciliation, <ReconciliationWorkspace />) },
]

function ReconciliationWorkspace() {
  const shell = useShellState()
  return <ReconciliationPage canManage={hasCapability(shell, ACCOUNTING_CAPABILITY.reconciliationManage)}
    canApprove={hasCapability(shell, ACCOUNTING_CAPABILITY.reconciliationApprove)} />
}

function SourceVoucherWorkspace() {
  const shell = useShellState()
  return <SourceVouchersPage mode={hasCapability(shell, ACCOUNTING_CAPABILITY.sourceVouchersApprove) ? 'approve' : 'read'} />
}

function PostingMappingWorkspace() {
  const shell = useShellState()
  return <CogsMappingPage canPrepare={hasCapability(shell, ACCOUNTING_CAPABILITY.postingMappingsPrepare)}
    canActivate={hasCapability(shell, ACCOUNTING_CAPABILITY.postingMappingsActivate)} />
}

function InventoryCostWorkspace({ kind }: { readonly kind: 1 | 2 }) {
  const shell = useShellState()
  return <InventoryCostProposalsPage kind={kind}
    canPrepare={hasCapability(shell, kind === 1 ? ACCOUNTING_CAPABILITY.invoicedShipmentPrepare : ACCOUNTING_CAPABILITY.purchaseCostPrepare)}
    canApprove={hasCapability(shell, kind === 1 ? ACCOUNTING_CAPABILITY.invoicedShipmentApprove : ACCOUNTING_CAPABILITY.purchaseCostApprove)}
    canProposeReversal={hasCapability(shell, ACCOUNTING_CAPABILITY.invoicedShipmentReverse)}
    canApproveCancellation={hasCapability(shell, ACCOUNTING_CAPABILITY.invoicedShipmentReverseApprove)} />
}
