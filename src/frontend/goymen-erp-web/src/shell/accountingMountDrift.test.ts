/**
 * The shell mounts exactly the Accounting capability ids and routes that lane declares as ROUTES.
 *
 * Two files, two single writers: `src/accounting/capabilities.ts` belongs to the Accounting lane
 * (FİNANS), `src/shell/capabilities.ts` to the shared-integration owner. A rename on one side alone
 * would make the shell quietly stop mounting a screen the server has granted.
 *
 * The lane declares eleven ids but only nine routes: the approval (Ö4) and the close (Ö5) are controls
 * of the M-07 period list, read with `hasCapability` inside that screen. A control in a route table
 * would mount a screen that does not exist, so this test pins their absence as hard as it pins the
 * routes' presence.
 *
 * WHAT THIS IS NOT: backend parity or availability. The lane's own tests pin its ids to the backend
 * provider; whether an Accounting screen opens is the server's snapshot, and every declaration is
 * staged until the acc01 acceptance.
 */

import { describe, expect, it } from 'vitest'
import { isValidElement } from 'react'
import { matchPath, matchRoutes } from 'react-router'
import { workRoutes } from '../work/workRoutes'
import { shellRoutes } from './router'
import { CapabilityRoute } from './CapabilityRoute'
import { accountingRoutes } from '../accounting/accountingRoutes'
import { WORK_INBOX_KINDS } from '../work/workInboxKinds'
import { CAPABILITY, CAPABILITY_ROUTE, CAPABILITY_NAV_LABEL } from './capabilities'
import { ACCOUNTING_CAPABILITY, ACCOUNTING_ROUTE, journalDetailPath } from '../accounting/capabilities'

/** The lane's routed ids, paired with the route key that serves each. */
const ROUTED = [
  [CAPABILITY.accountingFiscalClassificationsManage, ACCOUNTING_CAPABILITY.fiscalClassificationsManage, ACCOUNTING_ROUTE.fiscalClassifications],
  [CAPABILITY.accountingInvoicedShipmentPrepare, ACCOUNTING_CAPABILITY.invoicedShipmentPrepare, ACCOUNTING_ROUTE.invoicedShipmentPrepare],
  [CAPABILITY.accountingInvoicedShipmentApprove, ACCOUNTING_CAPABILITY.invoicedShipmentApprove, ACCOUNTING_ROUTE.invoicedShipmentApprove],
  [CAPABILITY.accountingInvoicedShipmentReverse, ACCOUNTING_CAPABILITY.invoicedShipmentReverse, ACCOUNTING_ROUTE.invoicedShipmentReverse],
  [CAPABILITY.accountingInvoicedShipmentReverseApprove, ACCOUNTING_CAPABILITY.invoicedShipmentReverseApprove, ACCOUNTING_ROUTE.invoicedShipmentReverseApprove],
  [CAPABILITY.accountingPurchaseCostPrepare, ACCOUNTING_CAPABILITY.purchaseCostPrepare, ACCOUNTING_ROUTE.purchaseCostPrepare],
  [CAPABILITY.accountingPurchaseCostApprove, ACCOUNTING_CAPABILITY.purchaseCostApprove, ACCOUNTING_ROUTE.purchaseCostApprove],
  [CAPABILITY.accountingPostingMappingsRead, ACCOUNTING_CAPABILITY.postingMappingsRead, ACCOUNTING_ROUTE.postingMappings],
  [CAPABILITY.accountingSourceVouchers, ACCOUNTING_CAPABILITY.sourceVouchers, ACCOUNTING_ROUTE.sourceVouchers],
  [CAPABILITY.accountingInvoiceLineCogsPrepare, ACCOUNTING_CAPABILITY.invoiceLineCogsPrepare, ACCOUNTING_ROUTE.invoiceLineCogsPrepare],
  [CAPABILITY.accountingInvoiceLineCogsApprove, ACCOUNTING_CAPABILITY.invoiceLineCogsApprove, ACCOUNTING_ROUTE.invoiceLineCogsApprove],
  [CAPABILITY.accountingCostDifferencePrepare, ACCOUNTING_CAPABILITY.costDifferencePrepare, ACCOUNTING_ROUTE.costDifferencePrepare],
  [CAPABILITY.accountingCostDifferenceApprove, ACCOUNTING_CAPABILITY.costDifferenceApprove, ACCOUNTING_ROUTE.costDifferenceApprove],
  [CAPABILITY.accountingPeriodsList, ACCOUNTING_CAPABILITY.periodsList, ACCOUNTING_ROUTE.periodsList],
  [CAPABILITY.accountingPeriodsPropose, ACCOUNTING_CAPABILITY.periodsPropose, ACCOUNTING_ROUTE.periodsPropose],
  [CAPABILITY.accountingJournalsList, ACCOUNTING_CAPABILITY.journalsList, ACCOUNTING_ROUTE.journalsList],
  [CAPABILITY.accountingJournalsDetail, ACCOUNTING_CAPABILITY.journalsDetail, ACCOUNTING_ROUTE.journalsDetail],
  [CAPABILITY.accountingNormalDraftCreate, ACCOUNTING_CAPABILITY.normalDraftCreate, ACCOUNTING_ROUTE.normalDraftCreate],
  [CAPABILITY.accountingNormalDraftDetail, ACCOUNTING_CAPABILITY.normalDraftDetail, ACCOUNTING_ROUTE.normalDraftDetail],
  [CAPABILITY.accountingNormalDraftApprove, ACCOUNTING_CAPABILITY.normalDraftApprove, ACCOUNTING_ROUTE.normalDraftApprove],
  [CAPABILITY.accountingJournalReversalWorkDecision, ACCOUNTING_CAPABILITY.journalReversalWorkDecision, ACCOUNTING_ROUTE.journalReversalWorkDecision],
  [CAPABILITY.accountingPeriodOpeningWorkDecision, ACCOUNTING_CAPABILITY.periodOpeningWorkDecision, ACCOUNTING_ROUTE.periodOpeningWorkDecision],
  [CAPABILITY.accountingPeriodReopeningWorkDecision, ACCOUNTING_CAPABILITY.periodReopeningWorkDecision, ACCOUNTING_ROUTE.periodReopeningWorkDecision],
  [CAPABILITY.accountingNormalDraftWorkDecision, ACCOUNTING_CAPABILITY.normalDraftWorkDecision, ACCOUNTING_ROUTE.normalDraftWorkDecision],
  [CAPABILITY.accountingManufacturingCostDifferenceWorkDecision, ACCOUNTING_CAPABILITY.manufacturingCostDifferenceWorkDecision, ACCOUNTING_ROUTE.manufacturingCostDifferenceWorkDecision],
  [CAPABILITY.accountingInvoiceLineCogsCorrectionWorkDecision, ACCOUNTING_CAPABILITY.invoiceLineCogsCorrectionWorkDecision, ACCOUNTING_ROUTE.invoiceLineCogsCorrectionWorkDecision],
  [CAPABILITY.accountingSourceVoucherWorkDecision, ACCOUNTING_CAPABILITY.sourceVoucherWorkDecision, ACCOUNTING_ROUTE.sourceVoucherWorkDecision],
  [CAPABILITY.accountingInventoryCostCancellationWorkDecision, ACCOUNTING_CAPABILITY.inventoryCostCancellationWorkDecision, ACCOUNTING_ROUTE.inventoryCostCancellationWorkDecision],
  [CAPABILITY.accountingInvoicedShipmentCostWorkDecision, ACCOUNTING_CAPABILITY.invoicedShipmentCostWorkDecision, ACCOUNTING_ROUTE.invoicedShipmentCostWorkDecision],
  [CAPABILITY.accountingPurchaseCostDifferenceWorkDecision, ACCOUNTING_CAPABILITY.purchaseCostDifferenceWorkDecision, ACCOUNTING_ROUTE.purchaseCostDifferenceWorkDecision],
  [CAPABILITY.accountingPostingMappingWorkDecision, ACCOUNTING_CAPABILITY.postingMappingWorkDecision, ACCOUNTING_ROUTE.postingMappingWorkDecision],
  [CAPABILITY.accountingApprovedSourceCatalogWorkDecision, ACCOUNTING_CAPABILITY.approvedSourceCatalogWorkDecision, ACCOUNTING_ROUTE.approvedSourceCatalogWorkDecision],
  [CAPABILITY.accountingPostingQueues, ACCOUNTING_CAPABILITY.postingQueues, ACCOUNTING_ROUTE.postingQueues],
  [CAPABILITY.accountingTrialBalance, ACCOUNTING_CAPABILITY.trialBalance, ACCOUNTING_ROUTE.trialBalance],
  [CAPABILITY.accountingFinanceRejectionsList, ACCOUNTING_CAPABILITY.financeRejectionsList, ACCOUNTING_ROUTE.financeRejectionsList],
  [CAPABILITY.accountingJournalReversalGeneralManager, ACCOUNTING_CAPABILITY.journalReversalGeneralManager, ACCOUNTING_ROUTE.journalReversalGeneralManager],
  [CAPABILITY.accountingReconciliation, ACCOUNTING_CAPABILITY.reconciliation, ACCOUNTING_ROUTE.reconciliation],
] as const

describe('shell ↔ Accounting lane capability ids', () => {
  it('declares the same id the lane does for every route', () => {
    for (const [shellId, laneId] of ROUTED) {
      expect(shellId).toBe(laneId)
    }
  })

  it('mounts routed ids without period or source voucher approval controls', () => {
    const shellIds = (Object.values(CAPABILITY) as string[]).filter((id) => id.startsWith('accounting.'))
    expect([...shellIds].sort()).toEqual([...ROUTED.map(([shellId]) => shellId as string)].sort())
    for (const control of [ACCOUNTING_CAPABILITY.periodsApprove, ACCOUNTING_CAPABILITY.periodsClose, ACCOUNTING_CAPABILITY.periodsReopen, ACCOUNTING_CAPABILITY.sourceVouchersApprove,
      ACCOUNTING_CAPABILITY.postingMappingsPrepare, ACCOUNTING_CAPABILITY.postingMappingsActivate, ACCOUNTING_CAPABILITY.financeRejectionsProposeReversal,
      ACCOUNTING_CAPABILITY.reconciliationManage, ACCOUNTING_CAPABILITY.reconciliationApprove]) {
      expect(shellIds).not.toContain(control)
      expect(Object.values(ACCOUNTING_ROUTE) as string[]).not.toContain(control)
    }
  })

  it('agrees with the lane on every route path, value by value', () => {
    for (const [shellId, , path] of ROUTED) {
      expect(CAPABILITY_ROUTE[shellId]).toBe(path)
    }
  })

  it('matches the lane’s own link helper, and no static path is read as a journal or period id', () => {
    const journalId = '7b1c0f2e-0000-4a00-8000-000000000002'
    const match = matchPath(CAPABILITY_ROUTE[CAPABILITY.accountingJournalsDetail], journalDetailPath(journalId))
    expect(match?.params.journalId).toBe(journalId)
    // `donemler/yeni` is its own route, and the journal list must not swallow a detail path.
    expect(
      matchPath(CAPABILITY_ROUTE[CAPABILITY.accountingPeriodsList], ACCOUNTING_ROUTE.periodsPropose),
    ).toBeNull()
    expect(
      matchPath(CAPABILITY_ROUTE[CAPABILITY.accountingJournalsList], journalDetailPath(journalId)),
    ).toBeNull()
  })

  it('gives lists nav labels and the propose screen and detail none', () => {
    expect(CAPABILITY_NAV_LABEL[CAPABILITY.accountingPeriodsList]).toBe('Muhasebe dönemleri')
    expect(CAPABILITY_NAV_LABEL[CAPABILITY.accountingJournalsList]).toBe('Muhasebe fişleri')
    expect(CAPABILITY_NAV_LABEL[CAPABILITY.accountingPostingQueues]).toBe('Muhasebe kontrol')
    expect(CAPABILITY_NAV_LABEL[CAPABILITY.accountingFiscalClassificationsManage]).toBe('Mali sınıflandırma')
    expect(CAPABILITY_NAV_LABEL[CAPABILITY.accountingSourceVouchers]).toBe('Kaynak fişler')
    expect(CAPABILITY_NAV_LABEL[CAPABILITY.accountingPeriodsPropose]).toBe('')
    expect(CAPABILITY_NAV_LABEL[CAPABILITY.accountingJournalsDetail]).toBe('')
    expect(CAPABILITY_NAV_LABEL[CAPABILITY.accountingNormalDraftCreate]).toBe('')
    expect(CAPABILITY_NAV_LABEL[CAPABILITY.accountingNormalDraftDetail]).toBe('')
    expect(CAPABILITY_NAV_LABEL[CAPABILITY.accountingNormalDraftApprove]).toBe('')
    expect(CAPABILITY_NAV_LABEL[CAPABILITY.accountingTrialBalance]).toBe('')
    expect(CAPABILITY_NAV_LABEL[CAPABILITY.accountingFinanceRejectionsList]).toBe('Finans retleri')
    expect(CAPABILITY_NAV_LABEL[CAPABILITY.accountingJournalReversalGeneralManager]).toBe('Ters kayıt onayları — Genel Müdür')
    expect(CAPABILITY_NAV_LABEL[CAPABILITY.accountingReconciliation]).toBe('Mutabakat')
  })
})


it('publishes the exact standalone normal-draft decision without changing native approval and read routes',()=>{
 const capability=CAPABILITY.accountingNormalDraftWorkDecision,path='/onaylarim/accounting.normal-journal-draft.v1/:approvalId'
 expect(capability).toBe('accounting.normal-journal-draft.work-decision');expect(CAPABILITY_ROUTE[capability]).toBe(path);expect(CAPABILITY_NAV_LABEL[capability]).toBe('')
 expect(WORK_INBOX_KINDS.filter(row=>row.kind==='accounting.normal-journal-draft.v1')).toEqual([{kind:'accounting.normal-journal-draft.v1',module:'accounting',capability}])
 const mounted=workRoutes.filter(route=>route.path===path.slice(1));expect(mounted).toHaveLength(1)
 expect(matchRoutes(shellRoutes,path.replace(':approvalId','cccccccc-0000-4000-8000-0000000000f1'))?.at(-1)?.route).toBe(mounted[0])
 expect(ACCOUNTING_CAPABILITY.normalDraftApprove).toBe('accounting.normal-journal-drafts.approve')
 expect(ACCOUNTING_ROUTE.normalDraftApprove).toBe('/muhasebe/normal-fis-onay/:draftId')
 expect(ACCOUNTING_ROUTE.normalDraftDetail).toBe('/muhasebe/normal-fisler/:draftId')
})

it.each([
 ['accounting.period-opening.v1',CAPABILITY.accountingPeriodOpeningWorkDecision,'accounting.period-opening.work-decision'],
 ['accounting.period-reopening.v1',CAPABILITY.accountingPeriodReopeningWorkDecision,'accounting.period-reopening.work-decision'],
] as const)('publishes only the exact standalone period route: %s',(kind,capability,expected)=>{
 const path=`/onaylarim/${kind}/:approvalId`
 expect(capability).toBe(expected);expect(CAPABILITY_ROUTE[capability]).toBe(path);expect(CAPABILITY_NAV_LABEL[capability]).toBe('')
 expect(WORK_INBOX_KINDS.filter(row=>row.kind===kind)).toEqual([{kind,module:'accounting',capability}])
 const mounted=workRoutes.filter(route=>route.path===path.slice(1));expect(mounted).toHaveLength(1)
 expect(matchRoutes(shellRoutes,path.replace(':approvalId','cccccccc-0000-4000-8000-0000000000f1'))?.at(-1)?.route).toBe(mounted[0])
 expect(ACCOUNTING_ROUTE.periodsList).toBe('/muhasebe/donemler')
 expect(ACCOUNTING_CAPABILITY.periodsApprove).toBe('accounting.periods.approve');expect(ACCOUNTING_CAPABILITY.periodsReopen).toBe('accounting.periods.reopen')
})

it('publishes one exact Work reversal purpose before the legacy reader without changing native routes',()=>{
 const kind='accounting.journal-reversal.v1',capability=CAPABILITY.accountingJournalReversalWorkDecision,path=`/onaylarim/${kind}/:approvalId`
 expect(capability).toBe('accounting.journal-reversal.work-decision');expect(CAPABILITY_ROUTE[capability]).toBe(path);expect(CAPABILITY_NAV_LABEL[capability]).toBe('')
 expect(WORK_INBOX_KINDS.filter(row=>row.kind===kind)).toEqual([{kind,module:'accounting',capability}])
 const mounted=workRoutes.filter(route=>route.path===path.slice(1));expect(mounted).toHaveLength(1)
 expect(matchRoutes(shellRoutes,path.replace(':approvalId','cccccccc-0000-4000-8000-0000000000f1'))?.at(-1)?.route).toBe(mounted[0])
 expect(ACCOUNTING_ROUTE.journalReversalApprove).toBe('/muhasebe/ters-kayit-onay/:proposalId')
 expect(ACCOUNTING_CAPABILITY.journalReversalApprove).toBe('accounting.journal-reversals.approve')
 expect(ACCOUNTING_ROUTE.journalsDetail).toBe('/muhasebe/fisler/:journalId')
})

it('mounts only the catalog Work purpose without publishing another account-plan or mapping reader',()=>{
 const kind='accounting.approved-source-catalog.v1',capability=CAPABILITY.accountingApprovedSourceCatalogWorkDecision
 const path=`/onaylarim/${kind}/:approvalId`
 expect(capability).toBe('accounting.approved-source-catalog.work-decision')
 expect(ACCOUNTING_CAPABILITY.approvedSourceCatalogWorkDecision).toBe(capability)
 expect(ACCOUNTING_ROUTE.approvedSourceCatalogWorkDecision).toBe(path)
 expect(CAPABILITY_ROUTE[capability]).toBe(path);expect(CAPABILITY_NAV_LABEL[capability]).toBe('')
 expect(WORK_INBOX_KINDS.filter(row=>row.kind===kind)).toEqual([{kind,module:'accounting',capability}])
 const mounted=workRoutes.filter(route=>route.path===path.slice(1));expect(mounted).toHaveLength(1)
 expect(matchRoutes(shellRoutes,path.replace(':approvalId','cccccccc-0000-4000-8000-000000000051'))?.at(-1)?.route).toBe(mounted[0])
 expect(ACCOUNTING_ROUTE.accountPlan).toBe('/muhasebe/hesap-plani')
 expect(ACCOUNTING_CAPABILITY.postingMappingsRead).toBe('accounting.posting-mappings.read')
})

it('mounts only the mapping Work purpose without publishing another account-plan or mapping reader',()=>{
 const kind='accounting.posting-mapping.v1',capability=CAPABILITY.accountingPostingMappingWorkDecision
 const path=`/onaylarim/${kind}/:approvalId`
 expect(capability).toBe('accounting.posting-mapping.work-decision')
 expect(ACCOUNTING_CAPABILITY.postingMappingWorkDecision).toBe(capability)
 expect(ACCOUNTING_ROUTE.postingMappingWorkDecision).toBe(path)
 expect(CAPABILITY_ROUTE[capability]).toBe(path);expect(CAPABILITY_NAV_LABEL[capability]).toBe('')
 expect(WORK_INBOX_KINDS.filter(row=>row.kind===kind)).toEqual([{kind,module:'accounting',capability}])
 const mounted=workRoutes.filter(route=>route.path===path.slice(1));expect(mounted).toHaveLength(1)
 expect(matchRoutes(shellRoutes,path.replace(':approvalId','cccccccc-0000-4000-8000-000000000052'))?.at(-1)?.route).toBe(mounted[0])
 expect(ACCOUNTING_ROUTE.accountPlan).toBe('/muhasebe/hesap-plani')
 expect(ACCOUNTING_CAPABILITY.postingMappingsRead).toBe('accounting.posting-mappings.read')
})


it('pairs only the manufacturing cost Work decision with its native approval permission route',()=>{
 const kind='accounting.manufacturing-cost-difference.v1',capability=CAPABILITY.accountingManufacturingCostDifferenceWorkDecision
 const path=`/onaylarim/${kind}/:approvalId`
 expect(capability).toBe('accounting.manufacturing-cost-difference.work-decision')
 expect(ACCOUNTING_CAPABILITY.manufacturingCostDifferenceWorkDecision).toBe(capability)
 expect(ACCOUNTING_ROUTE.manufacturingCostDifferenceWorkDecision).toBe(path)
 expect(CAPABILITY_ROUTE[capability]).toBe(path);expect(CAPABILITY_NAV_LABEL[capability]).toBe('')
 expect(WORK_INBOX_KINDS.filter(row=>row.kind===kind)).toEqual([{kind,module:'accounting',capability}])
 const mounted=workRoutes.filter(route=>route.path===path.slice(1));expect(mounted).toHaveLength(1)
 expect(matchRoutes(shellRoutes,path.replace(':approvalId','cccccccc-0000-4000-8000-000000000053'))?.at(-1)?.route).toBe(mounted[0])
 expect(ACCOUNTING_ROUTE.accountPlan).toBe('/muhasebe/hesap-plani')
 expect(ACCOUNTING_CAPABILITY.postingMappingsRead).toBe('accounting.posting-mappings.read')
})

it('pairs only the invoice line cost Work decision with its native approval permission route',()=>{
 const kind='accounting.invoice-line-cogs-correction.v1',capability=CAPABILITY.accountingInvoiceLineCogsCorrectionWorkDecision
 const path=`/onaylarim/${kind}/:approvalId`
 expect(capability).toBe('accounting.invoice-line-cogs-correction.work-decision')
 expect(ACCOUNTING_CAPABILITY.invoiceLineCogsCorrectionWorkDecision).toBe(capability)
 expect(ACCOUNTING_ROUTE.invoiceLineCogsCorrectionWorkDecision).toBe(path)
 expect(CAPABILITY_ROUTE[capability]).toBe(path);expect(CAPABILITY_NAV_LABEL[capability]).toBe('')
 expect(WORK_INBOX_KINDS.filter(row=>row.kind===kind)).toEqual([{kind,module:'accounting',capability}])
 const mounted=workRoutes.filter(route=>route.path===path.slice(1));expect(mounted).toHaveLength(1)
 expect(matchRoutes(shellRoutes,path.replace(':approvalId','cccccccc-0000-4000-8000-000000000054'))?.at(-1)?.route).toBe(mounted[0])
 expect(ACCOUNTING_ROUTE.accountPlan).toBe('/muhasebe/hesap-plani')
 expect(ACCOUNTING_CAPABILITY.postingMappingsRead).toBe('accounting.posting-mappings.read')
})


it.each([
 ['accounting.invoiced-shipment-cost.v1', CAPABILITY.accountingInvoicedShipmentCostWorkDecision, ACCOUNTING_CAPABILITY.invoicedShipmentCostWorkDecision, ACCOUNTING_ROUTE.invoicedShipmentCostWorkDecision],
 ['accounting.purchase-cost-difference.v1', CAPABILITY.accountingPurchaseCostDifferenceWorkDecision, ACCOUNTING_CAPABILITY.purchaseCostDifferenceWorkDecision, ACCOUNTING_ROUTE.purchaseCostDifferenceWorkDecision],
] as const)('pairs one exact inventory cost purpose and preserves native screens: %s',(kind,capability,ownerCap,ownerPath)=>{
 const path=`/onaylarim/${kind}/:approvalId`
 expect(capability).toBe(kind.replace('.v1','.work-decision'));expect(ownerCap).toBe(capability);expect(ownerPath).toBe(path)
 expect(CAPABILITY_ROUTE[capability]).toBe(path);expect(CAPABILITY_NAV_LABEL[capability]).toBe('')
 expect(WORK_INBOX_KINDS.filter(row=>row.kind===kind)).toEqual([{kind,module:'accounting',capability}])
 expect(WORK_INBOX_KINDS.filter(row=>row.module==='accounting')).toHaveLength(15)
 expect(WORK_INBOX_KINDS).toHaveLength(84);expect(new Set(WORK_INBOX_KINDS.map(row=>row.kind)).size).toBe(84)
 const mounted=workRoutes.filter(route=>route.path===path.slice(1));expect(mounted).toHaveLength(1)
 expect(matchRoutes(shellRoutes,path.replace(':approvalId','cccccccc-0000-4000-8000-000000000055'))?.at(-1)?.route).toBe(mounted[0])
 expect(ACCOUNTING_ROUTE.invoicedShipmentApprove).toBe('/muhasebe/sevk-smm-onay')
 expect(ACCOUNTING_ROUTE.purchaseCostApprove).toBe('/muhasebe/alis-maliyet-farki-onay')
 expect(CAPABILITY_ROUTE[CAPABILITY.accountingInvoicedShipmentApprove]).toBe(ACCOUNTING_ROUTE.invoicedShipmentApprove)
 expect(CAPABILITY_ROUTE[CAPABILITY.accountingPurchaseCostApprove]).toBe(ACCOUNTING_ROUTE.purchaseCostApprove)
})

it('pairs exactly one cancellation purpose without publishing another native approval screen or inbox row',()=>{
 const kind='accounting.inventory-cost-cancellation.v1',capability=CAPABILITY.accountingInventoryCostCancellationWorkDecision,path=`/onaylarim/${kind}/:approvalId`
 expect(capability).toBe('accounting.inventory-cost-cancellation.work-decision')
 expect(ACCOUNTING_ROUTE.inventoryCostCancellationWorkDecision).toBe(path);expect(CAPABILITY_ROUTE[capability]).toBe(path);expect(CAPABILITY_NAV_LABEL[capability]).toBe('')
 expect(WORK_INBOX_KINDS.filter(row=>row.kind===kind)).toEqual([{kind,module:'accounting',capability}])
 expect(WORK_INBOX_KINDS.filter(row=>row.module==='accounting')).toHaveLength(15);expect(WORK_INBOX_KINDS).toHaveLength(84);expect(new Set(WORK_INBOX_KINDS.map(row=>row.kind)).size).toBe(84)
 const mounted=workRoutes.filter(route=>route.path===path.slice(1));expect(mounted).toHaveLength(1)
 expect(matchRoutes(shellRoutes,path.replace(':approvalId','cccccccc-0000-4000-8000-000000000056'))?.at(-1)?.route).toBe(mounted[0])
 expect(ACCOUNTING_ROUTE.invoicedShipmentReverseApprove).toBe('/muhasebe/sevk-smm-ters-kayit-onay')
 expect(CAPABILITY_ROUTE[CAPABILITY.accountingInvoicedShipmentReverseApprove]).toBe(ACCOUNTING_ROUTE.invoicedShipmentReverseApprove)
})


it('pairs one source voucher purpose while retaining the native read route and the same unique inbox rows',()=>{
 const kind='accounting.source-voucher.v1',cap=CAPABILITY.accountingSourceVoucherWorkDecision,path=`/onaylarim/${kind}/:approvalId`
 expect(cap).toBe('accounting.source-voucher.work-decision');expect(ACCOUNTING_ROUTE.sourceVoucherWorkDecision).toBe(path)
 expect(CAPABILITY_ROUTE[cap]).toBe(path);expect(CAPABILITY_NAV_LABEL[cap]).toBe('')
 expect(WORK_INBOX_KINDS.filter(row=>row.kind===kind)).toEqual([{kind,module:'accounting',capability:cap}])
 expect(WORK_INBOX_KINDS.filter(row=>row.module==='accounting')).toHaveLength(15);expect(WORK_INBOX_KINDS).toHaveLength(84)
 expect(new Set(WORK_INBOX_KINDS.map(row=>row.kind)).size).toBe(84)
 const mounted=workRoutes.filter(route=>route.path===path.slice(1));expect(mounted).toHaveLength(1)
 expect(matchRoutes(shellRoutes,path.replace(':approvalId','ac570000-0000-4000-8000-000000000001'))?.at(-1)?.route).toBe(mounted[0])
 expect(ACCOUNTING_ROUTE.sourceVouchers).toBe('/muhasebe/kaynak-fisler');expect(CAPABILITY_ROUTE[CAPABILITY.accountingSourceVouchers]).toBe(ACCOUNTING_ROUTE.sourceVouchers)
})


it('mounts the added fiscal-correction kind only on its existing native Accounting approval route', () => {
  const kind = 'accounting.fiscal-correction.v1'
  const path = '/muhasebe/mali-duzeltme-onay'
  const correctionId = 'cccccccc-0000-4000-8000-000000000057'
  expect(WORK_INBOX_KINDS.filter(row => row.kind === kind)).toEqual([
    { kind, module: 'accounting', capability: ACCOUNTING_CAPABILITY.normalDraftApprove },
  ])
  expect(WORK_INBOX_KINDS.filter(row => row.module === 'accounting')).toHaveLength(15)
  expect(WORK_INBOX_KINDS).toHaveLength(84)
  expect(new Set(WORK_INBOX_KINDS.map(row => row.kind)).size).toBe(84)
  expect(workRoutes.filter(route => route.path === `onaylarim/${kind}/:approvalId`)).toHaveLength(0)
  const native = accountingRoutes.filter(route => route.path === path.slice(1))
  expect(native).toHaveLength(1)
  expect(matchRoutes(shellRoutes, `${path}?duzeltme=${correctionId}`)?.at(-1)?.route).toBe(native[0])
  const element = native[0].element
  if (!isValidElement<{ capability: string }>(element)) throw new Error('The native route must retain its capability gate.')
  expect(element.type).toBe(CapabilityRoute)
  expect(element.props.capability).toBe(ACCOUNTING_CAPABILITY.normalDraftApprove)
  expect(CAPABILITY_ROUTE[CAPABILITY.accountingNormalDraftApprove]).toBe(ACCOUNTING_ROUTE.normalDraftApprove)
})

// WRK-03 (KLN-D129): the menu route stays; the same capability now also opens the two General Manager Onaylarım kinds.
it('mounts the General Manager reversal approvals as a menu route and opens only the two General Manager Onaylarım kinds', () => {
  const capability = CAPABILITY.accountingJournalReversalGeneralManager
  expect(capability).toBe('accounting.journal-reversals.general-manager')
  expect(CAPABILITY_ROUTE[capability]).toBe('/muhasebe/genel-mudur-ters-kayit-onaylari')
  expect(WORK_INBOX_KINDS.filter((row) => row.capability === capability).map((row) => row.kind))
    .toEqual(['accounting.journal-reversal-general-manager.v1', 'accounting.normal-journal-draft-general-manager.v1'])
  // deneme (GEÇİCİ, C + G): only Accounting's own General Manager kinds are measured; Purchasing's order-line GM kind has its own route.
  expect(workRoutes.filter((route) => route.path?.includes('general-manager') && route.path.includes('accounting.'))).toEqual([])
  const native = accountingRoutes.filter((route) => route.path === ACCOUNTING_ROUTE.journalReversalGeneralManager.slice(1))
  expect(native).toHaveLength(1)
  const element = native[0]!.element
  if (!isValidElement<{ capability: string }>(element)) throw new Error('The route must keep its capability gate.')
  expect(element.type).toBe(CapabilityRoute)
  expect(element.props.capability).toBe(ACCOUNTING_CAPABILITY.journalReversalGeneralManager)
})
