import { WORK_INBOX_KINDS } from '../work/workInboxKinds'
/**
 * The shell mounts exactly the Finance capability ids and routes that lane declares.
 *
 * Two files, two single writers: `src/finance/capabilities.ts` belongs to the Finance lane (FİNANS),
 * `src/shell/capabilities.ts` to the shared-integration owner. A rename on one side alone would make
 * the shell quietly stop mounting a screen the server has granted.
 *
 * WHAT THIS IS NOT: backend parity or availability. The lane pins its ids to the C# provider
 * (`FinanceShellCapabilityProviderTests`); whether a Finance screen opens is the server's published
 * snapshot, and a staged declaration keeps `CapabilityRoute` on the neutral not-found block.
 */

import { describe, expect, it } from 'vitest'
import { matchPath, matchRoutes } from 'react-router'
import { CAPABILITY, CAPABILITY_ROUTE, CAPABILITY_NAV_LABEL, type CapabilityId } from './capabilities'
import {
  FINANCE_WORK_DECISION_CAPABILITIES,
  FINANCE_CAPABILITY,
  FINANCE_ROUTE,
  manualBankPaymentDetailPath,
  openItemDetailPath,
  receiptDetailPath,
  receiptDraftPath,
} from '../finance/capabilities'
import { financeRoutes } from '../finance/financeRoutes'
import { workRoutes } from '../work/workRoutes'
import { shellRoutes } from './router'
import {
  OFFICIAL_INVOICE_IMPORT_APPROVALS_ROUTE,
  OFFICIAL_INVOICE_IMPORT_UPLOAD_ROUTE,
} from '../finance/officialInvoiceImportRoutes'

const ROUTED = [
  [CAPABILITY.financeExchangeBookValuesPrepare, FINANCE_CAPABILITY.exchangeBookValuesPrepare, FINANCE_ROUTE.exchangeBookValuesPrepare],
  [CAPABILITY.financeExchangeBookValuesApprove, FINANCE_CAPABILITY.exchangeBookValuesApprove, FINANCE_ROUTE.exchangeBookValuesApprove],
  [CAPABILITY.financePartyBalanceTransfers, FINANCE_CAPABILITY.partyBalanceTransfers, FINANCE_ROUTE.partyBalanceTransfers],
  [CAPABILITY.financeExpenseClaimsOwn, FINANCE_CAPABILITY.expenseClaimsOwn, FINANCE_ROUTE.expenseClaimsOwn],
  [CAPABILITY.financeExpenseClaims, FINANCE_CAPABILITY.expenseClaims, FINANCE_ROUTE.expenseClaims],
  [CAPABILITY.financeEmployeeAdvances, FINANCE_CAPABILITY.employeeAdvances, FINANCE_ROUTE.employeeAdvances],
  [CAPABILITY.financeEmployeeAdvanceApproval, FINANCE_CAPABILITY.employeeAdvanceApproval, FINANCE_ROUTE.employeeAdvanceApproval],
  [CAPABILITY.financeEmployeeAdvancePaymentApproval, FINANCE_CAPABILITY.employeeAdvancePaymentApproval,
    FINANCE_ROUTE.employeeAdvancePaymentApproval],
  [CAPABILITY.financeBankStatements, FINANCE_CAPABILITY.bankStatements, FINANCE_ROUTE.bankStatements],
  [CAPABILITY.financeCreditsWorkspace, FINANCE_CAPABILITY.creditsWorkspace, FINANCE_ROUTE.creditsWorkspace],
  [CAPABILITY.financeOfficialInvoicesRecord, FINANCE_CAPABILITY.officialInvoicesRecord, FINANCE_ROUTE.officialInvoicesRecord],
  [CAPABILITY.financeOfficialInvoicesApprove, FINANCE_CAPABILITY.officialInvoicesApprove, FINANCE_ROUTE.officialInvoicesApprove],
  [CAPABILITY.financeReceiptsList, FINANCE_CAPABILITY.receiptsList, FINANCE_ROUTE.receiptsList],
  [CAPABILITY.financeReceiptsDraft, FINANCE_CAPABILITY.receiptsDraft, FINANCE_ROUTE.receiptsDraft],
  [CAPABILITY.financeReceiptsDetail, FINANCE_CAPABILITY.receiptsDetail, FINANCE_ROUTE.receiptsDetail],
  [CAPABILITY.financeCustomerInstrumentsList, FINANCE_CAPABILITY.customerInstrumentsList,
    FINANCE_ROUTE.customerInstrumentsList],
  [CAPABILITY.financeGivenInstrumentsList, FINANCE_CAPABILITY.givenInstrumentsList,
    FINANCE_ROUTE.givenInstrumentsList],
  [CAPABILITY.financeOfficialInvoiceImportUpload, FINANCE_CAPABILITY.officialInvoiceImportUpload,
    FINANCE_ROUTE.officialInvoiceImportUpload],
  [CAPABILITY.financeOfficialInvoiceImportApprove, FINANCE_CAPABILITY.officialInvoiceImportApprove,
    FINANCE_ROUTE.officialInvoiceImportApprove],
  [CAPABILITY.financeAllocationsList, FINANCE_CAPABILITY.allocationsList, FINANCE_ROUTE.allocationsList],
  [CAPABILITY.financeOpenItemsList, FINANCE_CAPABILITY.openItemsList, FINANCE_ROUTE.openItemsList],
  [CAPABILITY.financeOpenItemsDetail, FINANCE_CAPABILITY.openItemsDetail, FINANCE_ROUTE.openItemsDetail],
  [CAPABILITY.financePartyLedgerAccounting, FINANCE_CAPABILITY.partyLedgerAccounting, FINANCE_ROUTE.partyLedgerAccounting],
  [CAPABILITY.financePartyLedgerCari, FINANCE_CAPABILITY.partyLedgerCari, FINANCE_ROUTE.partyLedgerCari],
  [
    CAPABILITY.financeReceiptsReverseApprove,
    FINANCE_CAPABILITY.receiptsReverseApprove,
    FINANCE_ROUTE.reversalApprovals,
  ],
  [CAPABILITY.financeBankAccountsList, FINANCE_CAPABILITY.bankAccountsList, FINANCE_ROUTE.bankAccountsList],
  [CAPABILITY.financeBankAccountsPropose, FINANCE_CAPABILITY.bankAccountsPropose, FINANCE_ROUTE.bankAccountsPropose],
  [CAPABILITY.financeManualBankPaymentsList, FINANCE_CAPABILITY.manualBankPaymentsList,
    FINANCE_ROUTE.manualBankPaymentsList],
  [CAPABILITY.financeManualBankPaymentsCreate, FINANCE_CAPABILITY.manualBankPaymentsCreate,
    FINANCE_ROUTE.manualBankPaymentsCreate],
  [CAPABILITY.financeManualBankPaymentsDetail, FINANCE_CAPABILITY.manualBankPaymentsDetail,
    FINANCE_ROUTE.manualBankPaymentsDetail],
  [CAPABILITY.financeExpensePaymentsWorkspace, FINANCE_CAPABILITY.expensePaymentsWorkspace,
    FINANCE_ROUTE.expensePayments],
  [CAPABILITY.financeCashTransfersWorkspace, FINANCE_CAPABILITY.cashTransfersWorkspace, FINANCE_ROUTE.cashTransfers],
  [CAPABILITY.financeCreditLimitsList, FINANCE_CAPABILITY.creditLimitsList, FINANCE_ROUTE.creditLimitsList],
  [CAPABILITY.financeCollateralsList, FINANCE_CAPABILITY.collateralsList, FINANCE_ROUTE.collateralsList],
  [CAPABILITY.financeOpeningBalancesList, FINANCE_CAPABILITY.openingBalancesList, FINANCE_ROUTE.openingBalancesList],
  [CAPABILITY.financeCashAccountsList, FINANCE_CAPABILITY.cashAccountsList, FINANCE_ROUTE.cashAccountsList],
  [CAPABILITY.financeTreasuryDesk, FINANCE_CAPABILITY.treasuryDesk, FINANCE_ROUTE.treasuryDesk],
  [CAPABILITY.financeDbsWorkspace, FINANCE_CAPABILITY.dbsWorkspace, FINANCE_ROUTE.dbsWorkspace],
  [CAPABILITY.financeCompanyCardsWorkspace, FINANCE_CAPABILITY.companyCardsWorkspace, FINANCE_ROUTE.companyCardsWorkspace],
  [CAPABILITY.financeSupplierAdvancesWorkspace, FINANCE_CAPABILITY.supplierAdvancesWorkspace, FINANCE_ROUTE.supplierAdvancesWorkspace],
] as const

/**
 * CONTROLS are capabilities the lane offers INSIDE a screen, never as a screen of their own: the
 * bank-account approval on F-04's list, and the Record of a definitive receipt on F-02's detail
 * (FIN-T05a), and reversal proposal on that recorded receipt (FIN-T06), and the API-23 payment reversal
 * propose/approve controls on the recorded payment's detail. Each is deliberately absent
 * from the shell's table, from `CAPABILITY_ROUTE` and from
 * `CAPABILITY_NAV_LABEL` — a control with a route would be a second entry point to an action that
 * belongs inside its list, and a control with a nav label would be a sidebar link to something that
 * is not a screen. They are listed here rather than excused one by one, so the next control fails
 * this test loudly instead of being quietly appended to a filter.
 */
const CONTROLS: readonly string[] = [
  FINANCE_CAPABILITY.bankStatementsImport,
  FINANCE_CAPABILITY.bankStatementsMatch,
  FINANCE_CAPABILITY.creditsPropose,
  FINANCE_CAPABILITY.dbsPropose,
  FINANCE_CAPABILITY.dbsApprove,
  FINANCE_CAPABILITY.supplierAdvancesLink,
  FINANCE_CAPABILITY.supplierAdvanceOffsetsApprove,
  FINANCE_CAPABILITY.companyCardsPropose,
  FINANCE_CAPABILITY.companyCardsApprove,
  FINANCE_CAPABILITY.companyCardsRecord,
  FINANCE_CAPABILITY.creditsApprove,
  FINANCE_CAPABILITY.officialInvoicesWithdraw,
  FINANCE_CAPABILITY.bankAccountsApprove,
  FINANCE_CAPABILITY.receiptsRecord,
  FINANCE_CAPABILITY.receiptsReversePropose,
  FINANCE_CAPABILITY.manualBankPaymentsApprove,
  FINANCE_CAPABILITY.manualBankPaymentsRecord,
  FINANCE_CAPABILITY.manualBankPaymentsReversePropose,
  FINANCE_CAPABILITY.manualBankPaymentsReverseApprove,
  FINANCE_CAPABILITY.expensePaymentsDraft,
  FINANCE_CAPABILITY.expensePaymentsApprove,
  FINANCE_CAPABILITY.expensePaymentsRecord,
  FINANCE_CAPABILITY.cashTransfersCommit,
  FINANCE_CAPABILITY.creditLimitsPropose,
  FINANCE_CAPABILITY.creditLimitsApprove,
  FINANCE_CAPABILITY.collateralsRecord,
  FINANCE_CAPABILITY.openingBalancesPropose,
  FINANCE_CAPABILITY.openingBalancesApprove,
  FINANCE_CAPABILITY.allocationsWrite,
  FINANCE_CAPABILITY.cashAccountsPropose,
  FINANCE_CAPABILITY.cashAccountsPassivationPropose,
  FINANCE_CAPABILITY.cashAccountsReactivationPropose,
]

describe('shell ↔ Finance lane capability ids', () => {
  it('mounts the official sales invoice purpose once without replacing native general-read/record routes', () => {
    const capabilityId=CAPABILITY.financeOfficialSalesInvoiceWorkDecision,routePath='/onaylarim/finance.official-sales-invoice.v1/:approvalId'
    expect(capabilityId).toBe('finance.official-sales-invoice.work-decision')
    expect(FINANCE_WORK_DECISION_CAPABILITIES).toContainEqual([capabilityId,routePath])
    expect(CAPABILITY_ROUTE[capabilityId]).toBe(routePath);expect(CAPABILITY_NAV_LABEL[capabilityId]).toBe('')
    const mounted=workRoutes.filter(route=>route.path===routePath.slice(1));expect(mounted).toHaveLength(1)
    expect(matchRoutes(shellRoutes,routePath.replace(':approvalId','cccccccc-0000-4000-8000-0000000000f1'))?.at(-1)?.route).toBe(mounted[0])
    expect(WORK_INBOX_KINDS.filter(row=>row.kind==='finance.official-sales-invoice.v1')).toEqual([{kind:'finance.official-sales-invoice.v1',module:'finance',capability:capabilityId}])
    expect(FINANCE_CAPABILITY.officialInvoicesApprove).toBe('finance.official-sales-invoices.approve')
    expect(FINANCE_ROUTE.officialInvoicesApprove).toBe('/finans/resmi-satis-faturasi-onaylari')
  })

  it('mounts the exact official import purpose ahead of the legacy generic detail', () => {
    const capabilityId=CAPABILITY.financeOfficialInvoiceImportWorkDecision,routePath='/onaylarim/finance.official-invoice-import.v1/:approvalId'
    expect(capabilityId).toBe('finance.official-invoice-import.work-decision')
    expect(FINANCE_WORK_DECISION_CAPABILITIES).toContainEqual([capabilityId,routePath])
    expect(CAPABILITY_ROUTE[capabilityId]).toBe(routePath);expect(CAPABILITY_NAV_LABEL[capabilityId]).toBe('')
    const mounted=workRoutes.filter(route=>route.path===routePath.slice(1));expect(mounted).toHaveLength(1)
    expect(matchRoutes(shellRoutes,routePath.replace(':approvalId','cccccccc-0000-4000-8000-0000000000f1'))?.at(-1)?.route).toBe(mounted[0])
    expect(WORK_INBOX_KINDS.filter(row=>row.kind==='finance.official-invoice-import.v1')).toEqual([{kind:'finance.official-invoice-import.v1',module:'finance',capability:capabilityId}])
    expect(FINANCE_CAPABILITY.officialInvoiceImportApprove).toBe('finance.official-invoice-import.approve')
    expect(FINANCE_CAPABILITY.officialInvoiceImportUpload).toBe('finance.official-invoice-import.upload')
  })

  it('mounts the party credit limit purpose under its own capability without changing native F18 access', () => {
    const capabilityId=CAPABILITY.financePartyCreditLimitWorkDecision,routePath='/onaylarim/finance.party-credit-limit.v1/:approvalId'
    expect(capabilityId).toBe('finance.party-credit-limit.work-decision')
    expect(FINANCE_WORK_DECISION_CAPABILITIES).toContainEqual([capabilityId,routePath])
    expect(CAPABILITY_ROUTE[capabilityId]).toBe(routePath);expect(CAPABILITY_NAV_LABEL[capabilityId]).toBe('')
    expect(workRoutes.filter(route => route.path === routePath.slice(1))).toHaveLength(1)
    expect(WORK_INBOX_KINDS.filter(row => row.kind === 'finance.party-credit-limit.v1')).toEqual([{kind:'finance.party-credit-limit.v1',module:'finance',capability:capabilityId}])
    expect(FINANCE_CAPABILITY.creditLimitsList).toBe('finance.credit-limits.list')
    expect(FINANCE_CAPABILITY.creditLimitsApprove).toBe('finance.credit-limits.approve')
  })

  it('mounts the official-invoice uploader and checker once under their own authority boundaries', () => {
    expect(financeRoutes.filter((route) => route.path === OFFICIAL_INVOICE_IMPORT_UPLOAD_ROUTE.slice(1)))
      .toHaveLength(1)
    expect(financeRoutes.filter((route) => route.path === OFFICIAL_INVOICE_IMPORT_APPROVALS_ROUTE.slice(1)))
      .toHaveLength(1)
  })

  it.each(FINANCE_WORK_DECISION_CAPABILITIES)('mounts the Finance purpose %s once under its own capability with static kind precedence', (id, path) => {
    expect(Object.values(CAPABILITY)).toContain(id)
    expect(CAPABILITY_ROUTE[id]).toBe(path)
    expect(CAPABILITY_NAV_LABEL[id]).toBe('')
    const mounted=workRoutes.filter(route=>route.path===path.slice(1))
    expect(mounted).toHaveLength(1)
    expect(matchRoutes(shellRoutes,path.replace(':approvalId','cccccccc-0000-4000-8000-0000000000f1'))?.at(-1)?.route).toBe(mounted[0])
  })

  it('classifies every lane id as either routed or a control', () => {
    // Without this, an unclassified id still fails — but as a phantom MISSING MOUNT in the next
    // case, which is how finance.receipts.record read at f3800f3c: "expected 5 to equal 6", sending
    // the reader to the shell's table to add something that must never be there. Here the id is
    // printed as unclassified, with the two places it can go.
    const classified = [...ROUTED.map(([, laneId]) => laneId as string), ...CONTROLS]
    expect(
      (Object.values(FINANCE_CAPABILITY) as string[]).sort(),
      'a lane id is either a screen (add it to ROUTED with its shell id and route) or a control (add it to CONTROLS)',
    ).toEqual([...classified].sort())
  })

  it('declares the lane’s twelve route ids with the lane’s values and routes', () => {
    for (const [shellId, laneId, route] of ROUTED) {
      expect(shellId).toBe(laneId)
      expect(CAPABILITY_ROUTE[shellId]).toBe(route)
    }
  })

  it('mounts every routed Finance id and nothing else under finance.; a control is no route', () => {
    const shellFinanceIds = (Object.values(CAPABILITY) as string[]).filter((id) => id.startsWith('finance.'))
    const laneRoutedIds = (Object.values(FINANCE_CAPABILITY) as string[]).filter(
      (id) => !CONTROLS.includes(id),
    )
    expect([...shellFinanceIds].sort()).toEqual([...laneRoutedIds, ...FINANCE_WORK_DECISION_CAPABILITIES.map(([id]) => id)].sort())
    for (const control of CONTROLS) {
      expect(Object.keys(CAPABILITY_ROUTE), `${control} is a control, so it must have no route`).not.toContain(control)
      expect(
        Object.keys(CAPABILITY_NAV_LABEL),
        `${control} is a control, so it must have no nav label`,
      ).not.toContain(control)
    }
    // A filter that excused everything would make the comparison above meaningless, so pin that the
    // lane still declares screens as well as controls.
    expect(laneRoutedIds.length).toBeGreaterThan(0)
  })

  it('matches the lane’s own link helpers, and the static routes are never a source id', () => {
    const sourceId = '7b1c0f2e-0000-4a00-8000-000000000004'
    const detail = matchPath(CAPABILITY_ROUTE[CAPABILITY.financeReceiptsDetail], receiptDetailPath(sourceId))
    expect(detail?.params.sourceId).toBe(sourceId)
    const entry = new URL(receiptDraftPath('p', 'a'), 'http://shell.invalid')
    expect(matchPath(CAPABILITY_ROUTE[CAPABILITY.financeReceiptsDraft], entry.pathname)).not.toBeNull()
    expect(matchPath(CAPABILITY_ROUTE[CAPABILITY.financeReceiptsList], FINANCE_ROUTE.receiptsDraft)).toBeNull()
    expect(matchPath(CAPABILITY_ROUTE[CAPABILITY.financeBankAccountsList], FINANCE_ROUTE.bankAccountsPropose)).toBeNull()
    const paymentId = '7b1c0f2e-0000-4a00-8000-000000000005'
    expect(matchPath(CAPABILITY_ROUTE[CAPABILITY.financeManualBankPaymentsDetail],
      manualBankPaymentDetailPath(paymentId))?.params.paymentId).toBe(paymentId)
    expect(matchPath(CAPABILITY_ROUTE[CAPABILITY.financeManualBankPaymentsList],
      FINANCE_ROUTE.manualBankPaymentsCreate)).toBeNull()
    const openItemId = '7b1c0f2e-0000-4a00-8000-000000000006'
    expect(matchPath(CAPABILITY_ROUTE[CAPABILITY.financeOpenItemsDetail],
      openItemDetailPath(openItemId))?.params.openItemId).toBe(openItemId)
    expect(matchPath(CAPABILITY_ROUTE[CAPABILITY.financeOpenItemsList], openItemDetailPath(openItemId))).toBeNull()
  })

  it('mounts the FI04 open-item list and detail once each, and the amount authority is no capability', () => {
    expect(financeRoutes.filter((route) => route.path === FINANCE_ROUTE.openItemsList.slice(1))).toHaveLength(1)
    expect(financeRoutes.filter((route) => route.path === FINANCE_ROUTE.openItemsDetail.slice(1))).toHaveLength(1)
    const ids = [...(Object.values(CAPABILITY) as string[]), ...(Object.values(FINANCE_CAPABILITY) as string[])]
    expect(ids.filter((id) => id.startsWith('finance.open-items.')).sort()).toEqual([
      'finance.open-items.detail', 'finance.open-items.detail', 'finance.open-items.list', 'finance.open-items.list',
    ])
    expect(ids).not.toContain('finance.open-items.amount.read')
  })

  it('gives the Finance work lists and import actions nav entries and the other finance routes none', () => {
    const labels: Record<string, string> = {}
    for (const [shellId] of ROUTED) labels[shellId] = CAPABILITY_NAV_LABEL[shellId as CapabilityId]
    expect(labels).toEqual({
      'finance.cash-exchange-book-values.prepare': 'Döviz defter değeri hazırla',
      'finance.cash-exchange-book-values.approve': 'Döviz defter değeri onayları',
      'finance.party-balance-transfers.record': 'Cari bakiye devri',
      'finance.expense-claims.submit-own': 'Masraf beyanlarım',
      'finance.expense-claims.manage': 'Masraf beyanları',
      'finance.employee-advances.manage': 'İş avansları',
      'finance.employee-advances.approve': '',
      'finance.employee-advances.payment-approve': '',
      'finance.bank-statements.read': 'Banka ekstresi',
      'finance.credits.workspace': 'Krediler',
      'finance.official-sales-invoices.record': 'Resmî satış faturaları',
      'finance.official-sales-invoices.approve': 'Resmî satış faturası onayları',
      'finance.receipts.list': 'Tahsilat taslakları',
      'finance.receipts.draft': '',
      'finance.receipts.detail': '',
      'finance.customer-instruments.list': 'Müşteri çekleri ve senetleri',
      'finance.given-instruments.list': 'Verilen çek ve senetler',
      'finance.official-invoice-import.upload': 'Onaylı fatura taksit kaynağı yükle',
      'finance.official-invoice-import.approve': 'Resmî fatura aktarım onayları',
      'finance.allocations.list': 'Finansal dağıtımlar',
      'finance.open-items.list': 'Açık kalemler',
      'finance.open-items.detail': '',
      'finance.party-ledger.accounting': 'Cari hesaplar',
      'finance.party-ledger.cari': 'Cari hesap takibi',
      'finance.receipts.reverse.approve': 'Ters kayıt onayları',
      'finance.bank-accounts.list': 'Banka hesapları',
      'finance.bank-accounts.propose': '',
      'finance.manual-bank-payments.list': 'Giden ödemeler',
      'finance.manual-bank-payments.create': '',
      'finance.manual-bank-payments.detail': '',
      'finance.expense-payments.workspace': 'Masraf ödemeleri',
      'finance.cash-transfers.workspace': 'Virman ve döviz bozdurma',
      'finance.credit-limits.list': 'Kredi limitleri',
      'finance.collaterals.list': 'Müşteri teminatları',
      'finance.opening-balances.list': 'Açılış bakiyeleri',
      'finance.cash-accounts.list': 'Kasa hesapları',
      'finance.treasury-desk.view': 'Hazine masası',
      'finance.dbs.workspace': 'DBS hatları',
      'finance.company-cards.workspace': 'Şirket kartları',
      'finance.supplier-advances.workspace': 'Tedarikçi avansları',
    })
  })
})


it('mounts only the safe bank approval purpose while preserving the native F04 card/list paths and IBAN approval kind',()=>{
 const capability=CAPABILITY.financeBankAccountWorkDecision
 expect(capability).toBe('finance.bank-account.work-decision');expect(CAPABILITY_ROUTE[capability]).toBe('/onaylarim/finance.bank-account.v1/:approvalId')
 expect(CAPABILITY_NAV_LABEL[capability]).toBe('')
 expect(matchRoutes(workRoutes,'/onaylarim/finance.bank-account.v1/cccccccc-0000-4000-8000-000000000001')?.at(-1)?.route.path).toBe('onaylarim/finance.bank-account.v1/:approvalId')
 expect(WORK_INBOX_KINDS.filter(row=>row.kind==='finance.bank-account.v1')).toEqual([{kind:'finance.bank-account.v1',module:'finance',capability}])
 expect(WORK_INBOX_KINDS.find(row=>row.kind==='finance.bank-account-iban-change.v1')?.capability).toBe(CAPABILITY.financeBankAccountIbanChangeWorkDecision)
 expect(CAPABILITY_ROUTE[CAPABILITY.financeBankAccountsList]).toBe(FINANCE_ROUTE.bankAccountsList)
 expect(matchRoutes(financeRoutes,FINANCE_ROUTE.bankAccountsList)?.at(-1)?.route.path).toBe(FINANCE_ROUTE.bankAccountsList.slice(1))
})

it('mounts manual bank payment as an approve-only Work purpose while keeping native prepare, detail and record controls',()=>{
 const capability=CAPABILITY.financeManualBankPaymentWorkDecision
 expect(capability).toBe('finance.manual-bank-payment.work-decision');expect(CAPABILITY_ROUTE[capability]).toBe('/onaylarim/finance.manual-bank-payment.v1/:approvalId')
 expect(CAPABILITY_NAV_LABEL[capability]).toBe('')
 expect(matchRoutes(workRoutes,'/onaylarim/finance.manual-bank-payment.v1/cccccccc-0000-4000-8000-000000000001')?.at(-1)?.route.path).toBe('onaylarim/finance.manual-bank-payment.v1/:approvalId')
 expect(WORK_INBOX_KINDS.filter(row=>row.kind==='finance.manual-bank-payment.v1')).toEqual([{kind:'finance.manual-bank-payment.v1',module:'finance',capability}])
 expect(CAPABILITY_ROUTE[CAPABILITY.financeManualBankPaymentsList]).toBe(FINANCE_ROUTE.manualBankPaymentsList)
 expect(CAPABILITY_ROUTE[CAPABILITY.financeManualBankPaymentsDetail]).toBe(FINANCE_ROUTE.manualBankPaymentsDetail)
 expect(FINANCE_CAPABILITY.manualBankPaymentsApprove).toBe('finance.manual-bank-payments.approve')
 expect(FINANCE_CAPABILITY.manualBankPaymentsRecord).toBe('finance.manual-bank-payments.record')
 expect(matchRoutes(financeRoutes,manualBankPaymentDetailPath('cccccccc-0000-4000-8000-000000000001'))?.at(-1)?.route.path).toBe(FINANCE_ROUTE.manualBankPaymentsDetail.slice(1))
})


it('mounts the separate IBAN human purpose with its exact capability and preserves native bank browse',()=>{
 const capability=CAPABILITY.financeBankAccountIbanChangeWorkDecision
 expect(capability).toBe('finance.bank-account-iban-change.work-decision')
 expect(CAPABILITY_ROUTE[capability]).toBe('/onaylarim/finance.bank-account-iban-change.v1/:approvalId')
 expect(CAPABILITY_NAV_LABEL[capability]).toBe('')
 expect(matchRoutes(workRoutes,'/onaylarim/finance.bank-account-iban-change.v1/cccccccc-0000-4000-8000-000000000001')?.at(-1)?.route.path).toBe('onaylarim/finance.bank-account-iban-change.v1/:approvalId')
 expect(WORK_INBOX_KINDS.filter(row=>row.kind==='finance.bank-account-iban-change.v1')).toEqual([{kind:'finance.bank-account-iban-change.v1',module:'finance',capability}])
 expect(matchRoutes(financeRoutes,FINANCE_ROUTE.bankAccountsList)?.at(-1)?.route.path).toBe(FINANCE_ROUTE.bankAccountsList.slice(1))
 expect(FINANCE_CAPABILITY.bankAccountsApprove).toBe('finance.bank-accounts.approve')
})

it.each([
 {kind:'finance.manual-bank-payment-reversal.v1',capability:CAPABILITY.financeManualBankPaymentReversalWorkDecision,native:FINANCE_CAPABILITY.manualBankPaymentsReverseApprove,nativeGate:CAPABILITY.financeManualBankPaymentsDetail,nativePath:FINANCE_ROUTE.manualBankPaymentsDetail},
 {kind:'finance.manual-receipt-reversal.v1',capability:CAPABILITY.financeManualReceiptReversalWorkDecision,native:FINANCE_CAPABILITY.receiptsReverseApprove,nativeGate:CAPABILITY.financeReceiptsReverseApprove,nativePath:FINANCE_ROUTE.reversalApprovals},
])('publishes only the standalone reversal purpose while preserving native read/decision routes: $kind',({kind,capability,native,nativeGate,nativePath})=>{
 const path=`/onaylarim/${kind}/:approvalId`
 expect(capability).toBe(kind.replace('.v1','.work-decision'));expect(CAPABILITY_ROUTE[capability]).toBe(path);expect(CAPABILITY_NAV_LABEL[capability]).toBe('')
 expect(FINANCE_WORK_DECISION_CAPABILITIES).toContainEqual([capability,path]);expect(WORK_INBOX_KINDS.filter(row=>row.kind===kind)).toEqual([{kind,module:'finance',capability}])
 const mounted=workRoutes.filter(route=>route.path===path.slice(1));expect(mounted).toHaveLength(1)
 expect(matchRoutes(shellRoutes,path.replace(':approvalId','cccccccc-0000-4000-8000-0000000000f1'))?.at(-1)?.route).toBe(mounted[0])
 expect(native).not.toBe(capability);expect(CAPABILITY_ROUTE[nativeGate]).toBe(nativePath);expect(nativePath).not.toBe(path)
 expect(financeRoutes.filter(route=>route.path===nativePath.slice(1))).toHaveLength(1)
})

it('mounts one cash receipt approval purpose without opening a native cash receipt approval route',()=>{
 const capability=CAPABILITY.financeCashReceiptWorkDecision,path='/onaylarim/finance.cash-receipt.v1/:approvalId'
 expect(capability).toBe('finance.cash-receipt.work-decision');expect(CAPABILITY_ROUTE[capability]).toBe(path);expect(CAPABILITY_NAV_LABEL[capability]).toBe('')
 expect(FINANCE_WORK_DECISION_CAPABILITIES).toContainEqual([capability,path])
 expect(WORK_INBOX_KINDS.filter(row=>row.kind==='finance.cash-receipt.v1')).toEqual([{kind:'finance.cash-receipt.v1',module:'finance',capability}])
 const mounted=workRoutes.filter(route=>route.path===path.slice(1));expect(mounted).toHaveLength(1)
 expect(matchRoutes(shellRoutes,path.replace(':approvalId','cccccccc-0000-4000-8000-0000000000f1'))?.at(-1)?.route).toBe(mounted[0])
})

it('mounts one recorded expense payment approval purpose beside the legacy expense approval purpose',()=>{
 const capability=CAPABILITY.financeRecordedExpensePaymentWorkDecision,path='/onaylarim/finance.recorded-expense-payment.v1/:approvalId'
 expect(capability).toBe('finance.recorded-expense-payment.work-decision');expect(CAPABILITY_ROUTE[capability]).toBe(path);expect(CAPABILITY_NAV_LABEL[capability]).toBe('')
 expect(FINANCE_WORK_DECISION_CAPABILITIES).toContainEqual([capability,path])
 expect(WORK_INBOX_KINDS.filter(row=>row.kind==='finance.recorded-expense-payment.v1')).toEqual([{kind:'finance.recorded-expense-payment.v1',module:'finance',capability}])
 const mounted=workRoutes.filter(route=>route.path===path.slice(1));expect(mounted).toHaveLength(1)
 expect(matchRoutes(shellRoutes,path.replace(':approvalId','cccccccc-0000-4000-8000-0000000000f2'))?.at(-1)?.route).toBe(mounted[0])
})

it('mounts one virman approval purpose beside the virman workspace (FNS-D208/D210)',()=>{
 const capability=CAPABILITY.financeCashTransferWorkDecision,path='/onaylarim/finance.cash-transfer.v1/:approvalId'
 expect(capability).toBe('finance.cash-transfer.work-decision');expect(CAPABILITY_ROUTE[capability]).toBe(path);expect(CAPABILITY_NAV_LABEL[capability]).toBe('')
 expect(FINANCE_WORK_DECISION_CAPABILITIES).toContainEqual([capability,path])
 expect(WORK_INBOX_KINDS.filter(row=>row.kind==='finance.cash-transfer.v1')).toEqual([{kind:'finance.cash-transfer.v1',module:'finance',capability}])
 const mounted=workRoutes.filter(route=>route.path===path.slice(1));expect(mounted).toHaveLength(1)
 expect(matchRoutes(shellRoutes,path.replace(':approvalId','cccccccc-0000-4000-8000-0000000000f2'))?.at(-1)?.route).toBe(mounted[0])
})

it('mounts one expense approval purpose without opening its native workspace or Record control',()=>{
 const capability=CAPABILITY.financeExpensePaymentWorkDecision,path='/onaylarim/finance.expense-payment.v1/:approvalId'
 expect(capability).toBe('finance.expense-payment.work-decision');expect(CAPABILITY_ROUTE[capability]).toBe(path);expect(CAPABILITY_NAV_LABEL[capability]).toBe('')
 expect(FINANCE_WORK_DECISION_CAPABILITIES).toContainEqual([capability,path])
 expect(WORK_INBOX_KINDS.filter(row=>row.kind==='finance.expense-payment.v1')).toEqual([{kind:'finance.expense-payment.v1',module:'finance',capability}])
 const mounted=workRoutes.filter(route=>route.path===path.slice(1));expect(mounted).toHaveLength(1)
 expect(matchRoutes(shellRoutes,path.replace(':approvalId','cccccccc-0000-4000-8000-0000000000f1'))?.at(-1)?.route).toBe(mounted[0])
 expect(FINANCE_CAPABILITY.expensePaymentsApprove).toBe('finance.expense-payments.approve')
 expect(financeRoutes.some(route=>route.path===FINANCE_ROUTE.expensePayments.slice(1))).toBe(true)
})


it.each([
 [CAPABILITY.financeBankCreditLimitWorkDecision,'finance.bank-credit-limit.v1'],
 [CAPABILITY.financeOpeningBalanceWorkDecision,'finance.opening-balance.v1'],
 [CAPABILITY.financeOpeningBalanceReversalWorkDecision,'finance.opening-balance-reversal.v1'],
] as const)('mounts the native Finance purpose %s without changing native Finance routes', (capability,kind)=>{
 const path=`/onaylarim/${kind}/:approvalId`
 expect(capability).toBe(kind.replace('.v1','.work-decision'));expect(CAPABILITY_ROUTE[capability]).toBe(path);expect(CAPABILITY_NAV_LABEL[capability]).toBe('')
 expect(FINANCE_WORK_DECISION_CAPABILITIES.filter(([id])=>id===capability)).toEqual([[capability,path]])
 expect(WORK_INBOX_KINDS.filter(row=>row.kind===kind)).toEqual([{kind,module:'finance',capability}])
 const mounted=workRoutes.filter(route=>route.path===path.slice(1));expect(mounted).toHaveLength(1)
 expect(matchRoutes(shellRoutes,path.replace(':approvalId','cccccccc-0000-4000-8000-0000000000f1'))?.at(-1)?.route).toBe(mounted[0])
 expect(FINANCE_CAPABILITY.creditsApprove).toBe('finance.credits.approve');expect(FINANCE_CAPABILITY.openingBalancesApprove).toBe('finance.opening-balances.approve')
 expect(financeRoutes.some(route=>route.path===FINANCE_ROUTE.creditsWorkspace.slice(1))).toBe(true)
 expect(financeRoutes.some(route=>route.path===FINANCE_ROUTE.openingBalancesList.slice(1))).toBe(true)
})


it.each([
 [CAPABILITY.financeCreditMovementWorkDecision,'finance.credit-movement.v1','finance.credit-movement.work-decision'],
 [CAPABILITY.financeCashExchangeBookValueWorkDecision,'finance.cash-exchange-book-value.v1','finance.cash-exchange-book-value.work-decision'],
] as const)('publishes %s as a standalone Work purpose without changing native workspace routes',(capability,kind,actual)=>{
 const path=`/onaylarim/${kind}/:approvalId`
 expect(capability).toBe(actual);expect(CAPABILITY_ROUTE[capability]).toBe(path);expect(CAPABILITY_NAV_LABEL[capability]).toBe('')
 expect(FINANCE_WORK_DECISION_CAPABILITIES.filter(([id])=>id===capability)).toEqual([[actual,path]])
 expect(WORK_INBOX_KINDS.filter(row=>row.kind===kind)).toEqual([{kind,module:'finance',capability:actual}])
 const mounted=workRoutes.filter(route=>route.path===path.slice(1));expect(mounted).toHaveLength(1)
 expect(matchRoutes(shellRoutes,path.replace(':approvalId','cccccccc-0000-4000-8000-0000000000f1'))?.at(-1)?.route).toBe(mounted[0])
 expect(financeRoutes.some(route=>route.path===FINANCE_ROUTE.creditsWorkspace.slice(1))).toBe(true)
 expect(financeRoutes.some(route=>route.path===FINANCE_ROUTE.exchangeBookValuesApprove.slice(1))).toBe(true)
 expect(FINANCE_CAPABILITY.creditsApprove).toBe('finance.credits.approve');expect(FINANCE_CAPABILITY.exchangeBookValuesApprove).toBe('finance.cash-exchange-book-values.approve')
})
