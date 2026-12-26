import { SALES_CUSTOMER_RETURN_WORK_KIND, SALES_CUSTOMER_RETURN_WORK_CAPABILITY, salesCustomerReturnWorkCommand, validSalesCustomerReturnReason } from './workSalesCustomerReturnDecision'
import { SALES_CUSTOMER_RETURN_WORK_TEXT as SALES_RETURN } from './workSalesCustomerReturnText'
import { WorkSalesCustomerReturnFacts } from './WorkSalesCustomerReturnFacts'
import { SALES_CONTRACT_DISCOUNT_WORK_KIND, SALES_CONTRACT_DISCOUNT_WORK_CAPABILITY, salesContractDiscountWorkCommand, validSalesContractDiscountReason } from './workSalesContractDiscountDecision'
import { WorkSalesContractDiscountFacts } from './WorkSalesContractDiscountFacts'
import { SALES_CONTRACT_DISCOUNT_WORK_TEXT as CONTRACT_DISCOUNT } from './workSalesContractDiscountText'
import { SALES_REMAINDER_CHANGE_WORK_KIND, SALES_REMAINDER_CHANGE_WORK_CAPABILITY, salesRemainderChangeWorkCommand, validSalesRemainderReason } from './workSalesRemainderChangeDecision'
import { SALES_REMAINDER_CHANGE_WORK_TEXT as REMAINDER } from './workSalesRemainderChangeText'
import { WorkSalesRemainderChangeFacts } from './WorkSalesRemainderChangeFacts'
import { SALES_RISK_EXCEPTION_WORK_KIND, SALES_RISK_EXCEPTION_WORK_CAPABILITY, salesRiskExceptionWorkCommand } from './workSalesRiskExceptionDecision'
import { SALES_RISK_EXCEPTION_WORK_TEXT as RISK } from './workSalesRiskExceptionText'
import { WorkSalesRiskExceptionFacts } from './WorkSalesRiskExceptionFacts'
import { SALES_OVER_DELIVERY_REQUEST_WORK_KIND, SALES_OVER_DELIVERY_REQUEST_WORK_CAPABILITY, salesOverDeliveryRequestWorkCommand } from './workSalesOverDeliveryRequestDecision'
import { SALES_OVER_DELIVERY_REQUEST_WORK_TEXT as OVER_DELIVERY } from './workSalesOverDeliveryRequestText'
import { WorkSalesOverDeliveryRequestFacts } from './WorkSalesOverDeliveryRequestFacts'
import { SALES_DISCOUNT_WORK_KIND, SALES_DISCOUNT_WORK_CAPABILITY, salesDiscountWorkCommand } from './workSalesDiscountDecision'
import { SALES_DISCOUNT_WORK_TEXT as DISCOUNT } from './workSalesDiscountText'
import { WorkSalesDiscountFacts } from './WorkSalesDiscountFacts'
import { SALES_PRICE_FLOOR_WORK_KIND, SALES_PRICE_FLOOR_WORK_CAPABILITY, salesPriceFloorWorkCommand } from './workSalesPriceFloorDecision'
import { SALES_PRICE_FLOOR_WORK_TEXT as FLOOR } from './workSalesPriceFloorText'
import { WorkSalesPriceFloorFacts } from './WorkSalesPriceFloorFacts'
import { SALES_QUOTE_CONVERSION_WORK_KIND, SALES_QUOTE_CONVERSION_WORK_CAPABILITY, salesQuoteConversionWorkCommand } from './workSalesQuoteConversionDecision'
import { SALES_QUOTE_CONVERSION_WORK_TEXT as QUOTE_CONVERSION } from './workSalesQuoteConversionText'
import { WorkSalesQuoteConversionFacts } from './WorkSalesQuoteConversionFacts'
import { IDENTITY_ACCESS_GRANT_WORK_KIND, IDENTITY_ACCESS_GRANT_WORK_CAPABILITY, identityAccessGrantWorkCommand, validAccessGrantDecisionReason } from './workIdentityAccessGrantDecision'
import { IDENTITY_ACCESS_GRANT_WORK_TEXT as ACCESS_GRANT } from './workIdentityAccessGrantText'
import { WorkIdentityAccessGrantFacts } from './WorkIdentityAccessGrantFacts'
import { SALES_REQUEST_WORK_KIND, SALES_REQUEST_WORK_CAPABILITY, salesRequestWorkCommand, salesRequestIncrementable, validSalesRequestReason } from './workSalesRequestDecision'
import { SALES_REQUEST_WORK_TEXT as SALES_REQUEST } from './workSalesRequestText'
import { WorkSalesRequestFacts } from './WorkSalesRequestFacts'
import { ORGANIZATION_COMPANY_TAX_ID_WORK_KIND, ORGANIZATION_COMPANY_TAX_ID_WORK_CAPABILITY, ORGANIZATION_COMPANY_TAX_ID_WORK_TEXT as COMPANY_TAX_ID, organizationCompanyTaxIdDecisionRequest, validCompanyTaxIdDecisionNote } from './workOrganizationCompanyTaxIdDecision'
import { WorkOrganizationCompanyTaxIdFacts } from './WorkOrganizationCompanyTaxIdFacts'
import { SOURCE_VOUCHER_WORK_KIND, SOURCE_VOUCHER_WORK_CAPABILITY, SOURCE_VOUCHER_WORK_TEXT as SOURCE_VOUCHER } from './workSourceVoucherDecision'
import { WorkSourceVoucherFacts } from './WorkSourceVoucherFacts'
import { INVENTORY_COST_CANCELLATION_WORK_KIND, INVENTORY_COST_CANCELLATION_WORK_TEXT as COST_CANCELLATION, INVENTORY_COST_CANCELLATION_WORK_CAPABILITY, inventoryCostCancellationRequest } from './workInventoryCostCancellationDecision'
import { WorkInventoryCostCancellationFacts } from './WorkInventoryCostCancellationFacts'
import { isInventoryCostWorkKind, INVENTORY_COST_WORK_PURPOSES, inventoryCostWorkIncrementable } from './workInventoryCostDecision'
import { WorkInventoryCostFacts } from './WorkInventoryCostFacts'
import { INVOICE_LINE_COGS_WORK_KIND, STAGED_INVOICE_LINE_COGS_PURPOSE } from './workInvoiceLineCogsDecision'
import { WorkInvoiceLineCogsFacts } from './WorkInvoiceLineCogsFacts'
import { MANUFACTURING_COST_WORK_KIND, MANUFACTURING_COST_WORK_PURPOSE, costDecisionIncrementable } from './workManufacturingCostDifferenceDecision'
import { WorkManufacturingCostDifferenceFacts } from './WorkManufacturingCostDifferenceFacts'
import { POSTING_MAPPING_KIND, POSTING_MAPPING_PURPOSE, mappingIncrementable, mappingVersion } from './workPostingAccountMappingDecision'
import { WorkPostingAccountMappingFacts } from './WorkPostingAccountMappingFacts'
import { WORK_MAPPING_TEXT as MAPPING } from './workPostingAccountMappingText'
import { APPROVED_SOURCE_CATALOG_KIND, APPROVED_SOURCE_CATALOG_PURPOSE, catalogIncrementable } from './workApprovedSourceCatalogDecision'
import { WorkApprovedSourceCatalogFacts } from './WorkApprovedSourceCatalogFacts'
import { WORK_CATALOG_TEXT as CATALOG } from './workApprovedSourceCatalogText'
import { JOURNAL_REVERSAL_WORK_KIND, JOURNAL_REVERSAL_WORK_CAPABILITY } from './workJournalReversalDecision'
import { WorkJournalReversalFacts } from './WorkJournalReversalFacts'
import { ACCOUNTING_PERIOD_WORK_CAPABILITY, isAccountingPeriodWorkKind } from './workAccountingPeriodDecision'
import { WorkAccountingPeriodFacts } from './WorkAccountingPeriodFacts'
import { NORMAL_JOURNAL_WORK_CAPABILITY } from './workNormalJournalDecision'
import { WorkNormalJournalFacts } from './WorkNormalJournalFacts'
import { NormalJournalApprovalPeriod } from '../accounting/NormalJournalApprovalPeriod'
import { ACCOUNTING_CAPABILITY } from '../accounting/capabilities'
import { WorkMovementBookFacts } from './WorkMovementBookFacts'
import { isNativeFinanceDecisionKind, NATIVE_FINANCE_WORK_CAPABILITY } from './workNativeFinanceDecision'
import { formatDecimalTextTr } from '../finance/decimalText'
import { CASH_RECEIPT_WORK_KIND, OPEN_ADVANCE_ROLE } from './workCashReceiptDecision'
import { EXPENSE_CLAIM_WORK_KIND } from './workExpenseClaimDecision'
import { expenseClaimRefusalHint } from './workExpenseClaimDecisionText'
import { ExpenseClaimDecisionLines } from '../finance/ExpenseClaimDecisionLines'
import { RECORDED_EXPENSE_PAYMENT_WORK_KIND } from './workRecordedExpensePaymentDecision'
import { CASH_TRANSFER_WORK_KIND } from './workCashTransferDecision'
import { WorkNativeFinanceFacts } from './WorkNativeFinanceFacts'
import { EXPENSE_PAYMENT_TEXT as EXPENSE, SOURCE_KIND_LABEL as EXPENSE_SOURCE, STATUS_LABEL as EXPENSE_STATUS } from '../finance/expensePaymentText'
import { FinanceDocumentNumberFacts } from '../finance/FinanceDocumentNumberFacts'
import { OFFICIAL_AMOUNT_FIELDS } from '../finance/officialSalesInvoiceApi'
import { OFFICIAL_SALES_INVOICE_TEXT as OFFICIAL } from '../finance/officialSalesInvoiceText'
import { PRICE_LIST_TEXT as PRICE } from '../product/priceLists/priceListText'
import { CREDIT_LIMIT_TEXT as CREDIT_LIMIT } from '../finance/CreditLimitText'
import { AI_PANEL_CAPABILITY } from '../ai/aiCapabilities'
import { WorkSalesSummary, WorkPurchasingSummary } from './WorkSalesSummary'
import { WorkApprovalEvidenceSummary } from './WorkApprovalEvidenceSummary'
import { AiWorkRecordPublication } from '../ai/AiWorkRecordContext'
import { customerReturnText as CUSTOMER_RETURN } from '../logistics/customerReturnText'
import { DISPATCH_NOTE_TEXT as DISPATCH } from '../logistics/logisticsText'
import { BANK_COLUMN, BANK_MASTER_NOTICE, IBAN_CHANGE_NEW, IBAN_CHANGE_REASON, currencyFallback } from '../finance/bankAccountText'
import { SUPPLIER_RETURN_TEXT as SUPPLIER_RETURN, SUPPLIER_RETURN_SOURCE_BLOCK_TEXT } from '../purchasing/supplierReturnText'
import { KIND_LABEL, TAX_IDENTITY_TEXT } from '../cari/taxIdentity'
import { LEGAL_NAME_TEXT } from '../cari/legalName'
import { DISPATCH_KG_TEXT as WEIGHING } from '../logistics/dispatchKilogramsText'
import { PLAN_EXCESS_TEXT as PLAN_EXCESS } from '../logistics/planExcessText'
import { useState } from 'react'
import { OfficialInvoiceTaxWarningList } from '../finance/OfficialInvoiceImportPanel'
import { Link, useParams } from 'react-router'
import { useInfiniteQuery, useQuery, type InfiniteData } from '@tanstack/react-query'
import { useShellState } from '../shell/shellContext'
import { contextKey, contextKeyString, capabilityFailClosed, hasCapability } from '../shell/shellState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome, type RemoteViewState } from '../shell/uiState'
import { useScopedCommandAttempt } from '../settings/useCommandAttempt'
import { Button } from '../ui/Button'
import { WORK_INBOX_TEXT as INBOX, inboxKindText, inboxRoleText, inboxRuleText, formatWithUnit } from './workInboxText'
import { WORK_DECISION_SAME_ACTOR, isPurchaseOrderLineWorkKind, hasDelegatedPostCommitRelease, isWorkReversalKind, fetchWorkDecision, sendWorkDecision, workDecisionLocalUtc, isWorkDecisionRequest, isSalesWorkDecisionKind, isCounterpartyWorkDecisionKind, isWorkTransferOverageReason, isWorkStockCountReason, isWorkSupplierReturnReason, isWorkSupplierReturnVersion, workDecisionReasonLimit, isWorkPackageEffectiveDate, type WorkDecisionKind, type WorkDecisionRequest, type WorkDecisionResult } from './workDecisionApi'
import { fetchDelegations, type DelegationPage } from './workDelegationApi'
import { delegationPersonLabel } from './delegationPersonLabel'
import type { ViewOutcome } from '../shell/uiState'
import { WORK_DECISION_TEXT as T } from './workDecisionText'
import styles from './Work.module.css'

const officialDifferenceLabels: Readonly<Record<string,string>> = {officialNo:OFFICIAL.officialNo,ettn:OFFICIAL.ettn,customerPartyId:OFFICIAL.customer,currencyId:OFFICIAL.currency,invoiceDate:OFFICIAL.date,payableAmount:OFFICIAL.payableAmount,payableFunctionalAmount:OFFICIAL.payableFunctionalAmount,taxBaseFunctionalAmount:OFFICIAL.taxBaseFunctionalAmount,vatFunctionalAmount:OFFICIAL.vatFunctionalAmount,withholdingFunctionalAmount:OFFICIAL.withholdingFunctionalAmount}

class DelegationReadFailure extends Error {
  readonly outcome: ViewOutcome<unknown>
  constructor(outcome: ViewOutcome<unknown>) { super('delegation-read-failed'); this.outcome = outcome }
}

export function WorkDecisionPage({ kind }: { readonly kind: WorkDecisionKind }) {
  const shell = useShellState(); const context = contextKey(shell); const { approvalId = '' } = useParams()
  return <Decision key={`${context === null ? 'none' : contextKeyString(context)}:${shell.routeEntryGeneration}:${kind}:${approvalId}`} kind={kind} id={approvalId} />
}
function Decision({ kind, id }: { readonly kind: WorkDecisionKind; readonly id: string }) {
  const shell = useShellState(); const context = contextKey(shell); const boundary = useAuthBoundary()
  const company = shell.activeContext?.scopeMode === 'single' ? shell.activeContext.companyId : null
  const namespace = context === null ? null : contextKeyString(context)
  const [selectedLabels, setSelectedLabels] = useState<readonly string[]>([])
  const [selectionVersion, setSelectionVersion] = useState<string | null>(null)
  const [decisionTime, setDecisionTime] = useState('')
  const [lossTimeBinding, setLossTimeBinding] = useState<string | null>(null)
  const [supplierOrderVersion, setSupplierOrderVersion] = useState('')
  const [supplierVersionBinding, setSupplierVersionBinding] = useState<string | null>(null)
  const [reason, setReason] = useState('')
  const [contractReasonBinding,setContractReasonBinding] = useState<string|null>(null)
  const [riskReasonBinding, setRiskReasonBinding] = useState<string | null>(null)
  const [remainderReasonBinding, setRemainderReasonBinding] = useState<string | null>(null)
  const [overDeliveryReasonBinding, setOverDeliveryReasonBinding] = useState<string | null>(null)
  const [discountReasons, setDiscountReasons] = useState<Readonly<Record<string,string>>>({})
  const [discountReasonBinding, setDiscountReasonBinding] = useState<string | null>(null)
  const [floorReasons, setFloorReasons] = useState<Readonly<Record<string,string>>>({})
  const [floorReasonBinding, setFloorReasonBinding] = useState<string | null>(null)
  const [periodReadRevision, setPeriodReadRevision] = useState(0)
  const [journalPeriod, setJournalPeriod] = useState('')
  const [journalPeriodVersion, setJournalPeriodVersion] = useState<string | null>(null)
  const [packageDate, setPackageDate] = useState('')
  const [packageDateVersion, setPackageDateVersion] = useState<string | null>(null)
  const [useDelegation, setUseDelegation] = useState(false); const [delegationId, setDelegationId] = useState('')
  const delegations = useInfiniteQuery<DelegationPage,DelegationReadFailure,InfiniteData<DelegationPage>,readonly unknown[],number>({ queryKey: [namespace, shell.routeEntryGeneration, 'work-decision-delegations'],
    initialPageParam: 0, retry: false,
    getNextPageParam: last => last.hasMore ? last.page + 1 : undefined,
    enabled: useDelegation && company !== null && namespace !== null && !capabilityFailClosed(shell), queryFn: async ({ signal, pageParam }) => {
      const captured = boundary.capture(); const answer = await fetchDelegations(company!, false, pageParam, signal)
      if (answer.type === 'http') boundary.report(answer.status, captured)
      if (answer.type !== 'ok-single') throw new DelegationReadFailure(answer)
      return answer.data
    } })
  const pages = delegations.data?.pages ?? []
  const candidates = [...new Map(pages.flatMap(page => page.items).map(row => [row.id,row])).values()].filter(row => row.kind === kind
    && row.delegateUserId === shell.activeContext?.userId && row.revokedAtUtc === null)
  const people = pages.flatMap(page => page.people)
  const attempt = useScopedCommandAttempt<WorkDecisionRequest, WorkDecisionResult>(`work-decision:${kind}:${id}`,
    (payload, key) => { const captured=boundary.capture(); return sendWorkDecision(company!, kind, id, payload, key, status=>boundary.report(status,captured)) }, payload => isWorkDecisionRequest(payload, kind))
  // A validated historical command resolves through its native receipt, not a newer maker's preview.
  const priceList = kind === 'product.price-list-version.v1'
  const ibanChange = kind === 'finance.bank-account-iban-change.v1'
  const partyCreditLimit = kind === 'finance.party-credit-limit.v1'
  const officialImport = kind === 'finance.official-invoice-import.v1'
  const officialSales = kind === 'finance.official-sales-invoice.v1'
  const nativeFinance = isNativeFinanceDecisionKind(kind)
  const identityAccessGrant = kind === IDENTITY_ACCESS_GRANT_WORK_KIND
  const identityAccessGrantAllowed = !identityAccessGrant || hasCapability(shell,IDENTITY_ACCESS_GRANT_WORK_CAPABILITY)
  const salesContractDiscount = kind === SALES_CONTRACT_DISCOUNT_WORK_KIND
  const salesContractDiscountAllowed = !salesContractDiscount || hasCapability(shell,SALES_CONTRACT_DISCOUNT_WORK_CAPABILITY)
  const salesCustomerReturn = kind === SALES_CUSTOMER_RETURN_WORK_KIND
  const salesCustomerReturnAllowed = !salesCustomerReturn || hasCapability(shell,SALES_CUSTOMER_RETURN_WORK_CAPABILITY)
  const salesRemainderChange = kind === SALES_REMAINDER_CHANGE_WORK_KIND
  const salesRemainderChangeAllowed = !salesRemainderChange || hasCapability(shell,SALES_REMAINDER_CHANGE_WORK_CAPABILITY)
  const salesRiskException = kind === SALES_RISK_EXCEPTION_WORK_KIND
  const salesRiskExceptionAllowed = !salesRiskException || hasCapability(shell,SALES_RISK_EXCEPTION_WORK_CAPABILITY)
  const salesOverDeliveryRequest = kind === SALES_OVER_DELIVERY_REQUEST_WORK_KIND
  const salesOverDeliveryRequestAllowed = !salesOverDeliveryRequest || hasCapability(shell,SALES_OVER_DELIVERY_REQUEST_WORK_CAPABILITY)
  const salesDiscount = kind === SALES_DISCOUNT_WORK_KIND
  const salesDiscountAllowed = !salesDiscount || hasCapability(shell,SALES_DISCOUNT_WORK_CAPABILITY)
  const salesPriceFloor = kind === SALES_PRICE_FLOOR_WORK_KIND
  const salesPriceFloorAllowed = !salesPriceFloor || hasCapability(shell,SALES_PRICE_FLOOR_WORK_CAPABILITY)
  const salesQuoteConversion = kind === SALES_QUOTE_CONVERSION_WORK_KIND
  const salesQuoteConversionAllowed = !salesQuoteConversion || hasCapability(shell,SALES_QUOTE_CONVERSION_WORK_CAPABILITY)
  const salesRequest = kind === SALES_REQUEST_WORK_KIND
  const salesRequestAllowed = !salesRequest || hasCapability(shell,SALES_REQUEST_WORK_CAPABILITY)
  const organizationCompanyTaxId = kind === ORGANIZATION_COMPANY_TAX_ID_WORK_KIND
  const organizationCompanyTaxIdAllowed = !organizationCompanyTaxId || hasCapability(shell,ORGANIZATION_COMPANY_TAX_ID_WORK_CAPABILITY)
  const sourceVoucher = kind === SOURCE_VOUCHER_WORK_KIND
  const sourceVoucherAllowed = !sourceVoucher || hasCapability(shell,SOURCE_VOUCHER_WORK_CAPABILITY)
  const inventoryCostCancellation = kind === INVENTORY_COST_CANCELLATION_WORK_KIND
  const inventoryCostCancellationAllowed = !inventoryCostCancellation || hasCapability(shell,INVENTORY_COST_CANCELLATION_WORK_CAPABILITY)
  const inventoryCost = isInventoryCostWorkKind(kind)
  const inventoryCostAllowed = !inventoryCost || hasCapability(shell,INVENTORY_COST_WORK_PURPOSES[kind].capabilityId)
  const invoiceLineCogs = kind === INVOICE_LINE_COGS_WORK_KIND
  const invoiceLineCogsAllowed = !invoiceLineCogs || hasCapability(shell,STAGED_INVOICE_LINE_COGS_PURPOSE.capabilityId)
  const manufacturingCost = kind === MANUFACTURING_COST_WORK_KIND
  const manufacturingCostAllowed = !manufacturingCost || hasCapability(shell,MANUFACTURING_COST_WORK_PURPOSE.capabilityId)
  const mapping = kind === POSTING_MAPPING_KIND
  const mappingAllowed = !mapping || hasCapability(shell,POSTING_MAPPING_PURPOSE.capabilityId)
  const catalog = kind === APPROVED_SOURCE_CATALOG_KIND
  const catalogAllowed = !catalog || hasCapability(shell,APPROVED_SOURCE_CATALOG_PURPOSE.capabilityId)
  const journalReversal = kind === JOURNAL_REVERSAL_WORK_KIND
  const journalReversalAllowed = !journalReversal || hasCapability(shell,JOURNAL_REVERSAL_WORK_CAPABILITY)
  const accountingPeriod = isAccountingPeriodWorkKind(kind)
  const accountingPeriodAllowed = !accountingPeriod || hasCapability(shell,ACCOUNTING_PERIOD_WORK_CAPABILITY[kind])
  const normalJournal = kind === 'accounting.normal-journal-draft.v1'
  const normalJournalAllowed = !normalJournal || hasCapability(shell,NORMAL_JOURNAL_WORK_CAPABILITY)
  const nativeFinanceAllowed = !nativeFinance || hasCapability(shell,NATIVE_FINANCE_WORK_CAPABILITY[kind])
  const expensePayment = kind === 'finance.expense-payment.v1'
  const reversal = isWorkReversalKind(kind)
  const delegatedReleaseReceipt = hasDelegatedPostCommitRelease(kind)
    && typeof attempt.pendingPayload?.delegationId === 'string'
  const receiptRetryKind = delegatedReleaseReceipt || salesCustomerReturn || salesContractDiscount || salesRemainderChange || salesRiskException || salesOverDeliveryRequest || salesDiscount || salesPriceFloor || identityAccessGrant || salesQuoteConversion || salesRequest || organizationCompanyTaxId || sourceVoucher || inventoryCostCancellation || inventoryCost || invoiceLineCogs || manufacturingCost || mapping || catalog || journalReversal || accountingPeriod || normalJournal || nativeFinance || expensePayment || reversal || officialSales || officialImport || partyCreditLimit || priceList || ibanChange || kind === 'inventory.transfer-loss.v1' || kind === 'inventory.transfer-overage.v1'
  const historicalRetry = receiptRetryKind && attempt.hasPendingRetry
  const [reconcilingHistorical, setReconcilingHistorical] = useState(historicalRetry)
  // A fresh Floor/Discount/over-delivery refusal releases the frozen attempt; re-enabling owns the single refresh.
  const query = useQuery({ queryKey: [namespace, shell.routeEntryGeneration, 'work-decision', kind, id], ...(salesCustomerReturn || salesContractDiscount || salesRemainderChange || salesRiskException || salesOverDeliveryRequest || salesPriceFloor || salesDiscount ? {staleTime:0} : {}),
    enabled: company !== null && namespace !== null && !capabilityFailClosed(shell) && nativeFinanceAllowed && normalJournalAllowed && accountingPeriodAllowed && journalReversalAllowed && catalogAllowed && mappingAllowed && manufacturingCostAllowed && invoiceLineCogsAllowed && inventoryCostAllowed && inventoryCostCancellationAllowed && sourceVoucherAllowed && organizationCompanyTaxIdAllowed && salesRequestAllowed && salesCustomerReturnAllowed && salesContractDiscountAllowed && salesRemainderChangeAllowed && salesRiskExceptionAllowed && salesOverDeliveryRequestAllowed && salesDiscountAllowed && salesPriceFloorAllowed && salesQuoteConversionAllowed && identityAccessGrantAllowed && !historicalRetry && !reconcilingHistorical, queryFn: async ({ signal }) => {
      const captured = boundary.capture(); const result = await fetchWorkDecision(company!, kind, id, signal)
      if (result.type === 'http') boundary.report(result.status, captured)
      return result
    } })
  if (company === null || capabilityFailClosed(shell)) return <StateBlock state={{ kind: 'no-authorized-company' }} subject={T.title} />
  if (!salesCustomerReturnAllowed || !salesContractDiscountAllowed || !salesRemainderChangeAllowed || !salesRiskExceptionAllowed || !salesOverDeliveryRequestAllowed || !salesDiscountAllowed || !salesPriceFloorAllowed || !salesQuoteConversionAllowed || !identityAccessGrantAllowed || !salesRequestAllowed || !organizationCompanyTaxIdAllowed || !sourceVoucherAllowed || !inventoryCostCancellationAllowed || !inventoryCostAllowed || !invoiceLineCogsAllowed || !manufacturingCostAllowed || !nativeFinanceAllowed || !normalJournalAllowed || !accountingPeriodAllowed || !journalReversalAllowed || !catalogAllowed || !mappingAllowed) return <StateBlock state={{kind:'not-found'}} subject={T.title} />
  // Disabling a query does not erase cached data or a refetch already in flight.
  // A receipt retry must never display current proposal/revision facts as its original human evidence.
  const suppressReceiptPreview = (delegatedReleaseReceipt || salesCustomerReturn || salesContractDiscount || salesRemainderChange || salesRiskException || salesOverDeliveryRequest || salesDiscount || salesPriceFloor || identityAccessGrant || salesQuoteConversion || salesRequest || organizationCompanyTaxId || sourceVoucher || inventoryCostCancellation || inventoryCost || invoiceLineCogs || manufacturingCost || mapping || catalog || journalReversal || accountingPeriod || normalJournal || nativeFinance || expensePayment || reversal || officialSales || officialImport || partyCreditLimit || priceList || ibanChange) && (attempt.hasPendingRetry || reconcilingHistorical || attempt.status.kind === 'applied')
  const preview = !suppressReceiptPreview && query.data?.type === 'ok-single' ? query.data.data : null
  const frozen = attempt.status.kind === 'busy' || attempt.hasPendingRetry
  const reconciledHistorical = reconcilingHistorical && !attempt.hasPendingRetry && (attempt.status.kind === 'applied' || attempt.status.kind === 'refused')
  const options = preview?.manufacturingPlanReapproval?.parentRollIds
  const selected = frozen ? attempt.pendingPayload?.manufacturingPlanReapproval?.selectedLabelIds ?? [] : selectionVersion === preview?.sourceVersion ? selectedLabels : []
  const selectionInvalid = options !== undefined && (selectionVersion !== preview?.sourceVersion || selectedLabels.length !== options.length
    || selectedLabels.some(id => !options.includes(id)))
  const packageStandard = kind === 'product.package-standard-version.v1'
  const displayedPackageDate = frozen ? attempt.pendingPayload?.productPackageStandard?.effectiveFrom ?? '' : packageDateVersion === preview?.sourceVersion ? packageDate : ''
  const selectedJournalPeriod = frozen ? attempt.pendingPayload?.normalJournalDraft?.periodId ?? '' : journalPeriodVersion === preview?.sourceVersion ? journalPeriod : ''
  const cancellationCommand = preview?.inventoryCostCancellation === undefined ? null : inventoryCostCancellationRequest(preview.inventoryCostCancellation,preview.pending,useDelegation ? delegationId : null)
  // The native fresh action is available only while its current invoice period is open; retained retries use the original command below.
  const currentContractBinding = preview?.salesContractDiscount === undefined ? null : JSON.stringify(preview.salesContractDiscount)
  const currentContractReason = currentContractBinding !== null && contractReasonBinding === currentContractBinding ? reason : ''
  const canonicalContractReason = currentContractReason.trim()
  const invalidContractVersion = salesContractDiscount && !salesRequestIncrementable(preview?.salesContractDiscount?.contract.version)
  const currentRemainderBinding = preview?.salesRemainderChange === undefined ? null : JSON.stringify(preview.salesRemainderChange)
  const currentRemainderReason = remainderReasonBinding === currentRemainderBinding ? reason : ''
  const invalidRemainderVersion = salesRemainderChange && !salesRequestIncrementable(preview?.salesRemainderChange?.version)
  const currentRiskBinding = preview?.salesRiskException === undefined ? null : JSON.stringify(preview.salesRiskException)
  const currentRiskReason = riskReasonBinding === currentRiskBinding ? reason : ''
  const invalidRiskVersion = salesRiskException && !salesRequestIncrementable(preview?.salesRiskException?.exception.version)
  const currentOverDeliveryBinding = preview?.salesOverDeliveryRequest === undefined ? null : JSON.stringify(preview.salesOverDeliveryRequest)
  const currentOverDeliveryReason = overDeliveryReasonBinding === currentOverDeliveryBinding ? reason : ''
  const invalidOverDeliveryVersion = salesOverDeliveryRequest && !salesRequestIncrementable(preview?.salesOverDeliveryRequest?.request.version)
  const currentDiscountBinding = preview?.salesDiscount === undefined ? null : JSON.stringify(preview.salesDiscount)
  const currentDiscountReasons = discountReasonBinding === currentDiscountBinding ? discountReasons : {}
  const discountCommand = preview?.salesDiscount === undefined ? null : salesDiscountWorkCommand(preview.salesDiscount,currentDiscountReasons,useDelegation?delegationId:null)
  const invalidDiscountCommand = salesDiscount && discountCommand === null
  const currentFloorBinding = preview?.salesPriceFloor === undefined ? null : JSON.stringify(preview.salesPriceFloor)
  const currentFloorReasons = floorReasonBinding === currentFloorBinding ? floorReasons : {}
  const floorCommand = preview?.salesPriceFloor === undefined ? null : salesPriceFloorWorkCommand(preview.salesPriceFloor,currentFloorReasons,useDelegation?delegationId:null)
  const invalidFloorCommand = salesPriceFloor && floorCommand === null
  const invalidAccessGrantVersion = identityAccessGrant && !catalogIncrementable(preview?.sourceVersion)
  const invalidQuoteApprovalVersion = salesQuoteConversion && !salesRequestIncrementable(preview?.salesQuoteConversion?.quote.quote.version)
  const invalidQuoteRejectionVersion = salesQuoteConversion && !salesRequestIncrementable(preview?.salesQuoteConversion?.request.version)
  const invalidSalesRequestVersion = salesRequest && !salesRequestIncrementable(preview?.sourceVersion)
  const invalidSourceVoucherDecision = sourceVoucher && (preview === null || preview.sourceVersion !== '1' || preview.sourceVoucher === undefined || !preview.sourceVoucher.periodOpen || preview.sourceVoucher.sourceCancelled)
  const invalidInventoryCostCancellationVersion = inventoryCostCancellation && cancellationCommand === null
  const invalidInventoryCostVersion = inventoryCost && !inventoryCostWorkIncrementable(preview?.sourceVersion)
  const invalidManufacturingCostVersion = manufacturingCost && !costDecisionIncrementable(preview?.sourceVersion)
  const invalidMappingVersions = mapping && (!mappingIncrementable(preview?.sourceVersion) || !mappingVersion(preview?.postingAccountMapping?.expectedActiveMappingVersion,false))
  const invalidCatalogVersions = catalog && (!catalogIncrementable(preview?.sourceVersion) || !catalogIncrementable(preview?.approvedSourceCatalog?.expectedActiveCatalogVersion,false))
  const invalidJournalReversalVersion = journalReversal && !isWorkDecisionRequest({expectedVersion:preview?.sourceVersion,approve:true,reason:null,delegationId:null},kind)
  const invalidJournalPeriod = normalJournal && (!hasCapability(shell,ACCOUNTING_CAPABILITY.periodsList) || selectedJournalPeriod === '')
  const invalidPackageDate = packageStandard && !isWorkPackageEffectiveDate(displayedPackageDate)
  const customerReturn=kind === 'logistics.customer-return.v1'
  const loss = kind === 'inventory.transfer-loss.v1'
  const overage = kind === 'inventory.transfer-overage.v1'
  const timedTransfer = loss || overage
  const transferRequest = overage ? preview?.inventoryTransferOverage : preview?.inventoryTransferLoss
  const frozenTransferRequest = overage ? attempt.pendingPayload?.inventoryTransferOverage : attempt.pendingPayload?.inventoryTransferLoss
  const lossRequest = frozen ? frozenTransferRequest?.requestNumber : transferRequest?.requestNumber
  const lossReason = (salesCustomerReturn || salesContractDiscount || salesRemainderChange || salesRiskException || salesOverDeliveryRequest || salesDiscount || salesPriceFloor || identityAccessGrant || salesQuoteConversion || salesRequest || nativeFinance || reversal || officialSales || packageStandard || customerReturn || timedTransfer || kind === 'inventory.stock-scrap.v1' || kind === 'inventory.stock-count.v1' || kind === 'purchasing.supplier-return-cost-exception.v1') && frozen ? attempt.pendingPayload?.reason ?? '' : salesContractDiscount ? currentContractReason : salesRemainderChange ? currentRemainderReason : salesRiskException ? currentRiskReason : salesOverDeliveryRequest ? currentOverDeliveryReason : reason
  const currentLossBinding = transferRequest === undefined ? null : `${preview?.sourceVersion}:${transferRequest.requestNumber}`
  const selectedUtc = workDecisionLocalUtc(decisionTime)
  const invalidLossTime = timedTransfer && (currentLossBinding === null || lossTimeBinding !== currentLossBinding || selectedUtc === null
    || overage && transferRequest !== undefined && selectedUtc !== null && Date.parse(selectedUtc) < Date.parse(transferRequest.requestedAtUtc))
  const supplierReturn = kind === 'purchasing.supplier-return-cost-exception.v1'
  const supplierProof = preview?.supplierReturnCostException
  const measuredSupplierReturn = supplierProof !== undefined && supplierProof.recordedExpectedPurchaseOrderVersion !== null
  const currentSupplierBinding = supplierProof === undefined ? null : `${preview?.sourceVersion}:${supplierProof.currentPurchaseOrderVersion}`
  const displayedSupplierVersion = frozen ? attempt.pendingPayload?.supplierReturnCostException?.expectedPurchaseOrderVersion ?? ''
    : supplierVersionBinding === currentSupplierBinding ? supplierOrderVersion : ''
  const invalidSupplierVersion = measuredSupplierReturn && (supplierVersionBinding !== currentSupplierBinding || !isWorkSupplierReturnVersion(supplierOrderVersion))
  const reasonLimit = workDecisionReasonLimit(kind) ?? 500
  const batch = kind === 'purchasing.goods-receipt-batch.v1'
  const counterparty = isCounterpartyWorkDecisionKind(kind)
  const reasonRequired = (approve: boolean) => preview?.approvalReasonRequired || !approve && !salesCustomerReturn && !salesRemainderChange && !organizationCompanyTaxId && !isSalesWorkDecisionKind(kind) && !counterparty && !customerReturn
  const invalidReason = (approve: boolean) => salesCustomerReturn ? !validSalesCustomerReturnReason(approve,approve?null:reason) : salesContractDiscount ? !validSalesContractDiscountReason(approve,approve?null:canonicalContractReason) : salesRemainderChange ? !validSalesRemainderReason(approve,approve?null:currentRemainderReason) : identityAccessGrant ? !validAccessGrantDecisionReason(approve,approve?null:reason) : salesRiskException || salesOverDeliveryRequest || salesRequest || salesQuoteConversion ? !validSalesRequestReason(approve,approve?null:salesRiskException?currentRiskReason:salesOverDeliveryRequest?currentOverDeliveryReason:reason) : organizationCompanyTaxId ? !validCompanyTaxIdDecisionNote(reason) : !customerReturn && ((kind === 'inventory.stock-count.v1' || kind === 'inventory.stock-scrap.v1') && !isWorkStockCountReason(reason.trim()) || supplierReturn && !approve && !isWorkSupplierReturnReason(reason.trim()) || overage && !isWorkTransferOverageReason(reason) || reasonRequired(approve) && reason.trim() === '' || (preview?.approvalReasonRequired || !approve || batch || counterparty) && (batch ? reason.length : reason.trim().length) > reasonLimit)
  const submit = async (approve: boolean) => {
    const contractCommand = salesContractDiscount && preview?.salesContractDiscount ? salesContractDiscountWorkCommand(preview.salesContractDiscount,approve,currentContractReason,useDelegation?delegationId:null) : null
    const returnCommand = salesCustomerReturn && preview?.salesCustomerReturn ? salesCustomerReturnWorkCommand(preview.salesCustomerReturn,approve,reason,useDelegation?delegationId:null) : null
    const remainderCommand = salesRemainderChange && preview?.salesRemainderChange ? salesRemainderChangeWorkCommand(preview.salesRemainderChange,approve,currentRemainderReason,useDelegation?delegationId:null) : null
    const accessGrantCommand = identityAccessGrant && preview?.identityAccessGrant ? identityAccessGrantWorkCommand(preview.identityAccessGrant,approve,reason,useDelegation?delegationId:null) : null
    const riskCommand = salesRiskException && preview?.salesRiskException ? salesRiskExceptionWorkCommand(preview.salesRiskException,approve,currentRiskReason,useDelegation?delegationId:null) : null
    const overDeliveryCommand = salesOverDeliveryRequest && preview?.salesOverDeliveryRequest ? salesOverDeliveryRequestWorkCommand(preview.salesOverDeliveryRequest,approve,currentOverDeliveryReason,useDelegation?delegationId:null) : null
    const quoteCommand = salesQuoteConversion && preview?.salesQuoteConversion ? salesQuoteConversionWorkCommand(preview.salesQuoteConversion,approve,reason,useDelegation?delegationId:null) : null
    const requestCommand = salesRequest && preview?.salesRequest ? salesRequestWorkCommand(preview.salesRequest,approve,reason,useDelegation?delegationId:null) : null
    const companyTaxIdCommand = organizationCompanyTaxId && preview?.organizationCompanyTaxId ? organizationCompanyTaxIdDecisionRequest(preview.organizationCompanyTaxId,preview.pending,approve,reason,useDelegation ? delegationId : null) : null
    if (preview === null || salesCustomerReturn && returnCommand === null || salesContractDiscount && contractCommand === null || salesRemainderChange && remainderCommand === null || salesRiskException && riskCommand === null || salesOverDeliveryRequest && overDeliveryCommand === null || salesDiscount && discountCommand === null || salesPriceFloor && floorCommand === null || salesQuoteConversion && quoteCommand === null || identityAccessGrant && accessGrantCommand === null || salesRequest && requestCommand === null || organizationCompanyTaxId && companyTaxIdCommand === null || approve && preview.approvalSupported === false || !approve && preview.rejectionSupported === false || frozen || approve && (selectionInvalid || invalidSupplierVersion || invalidPackageDate || invalidJournalPeriod || invalidJournalReversalVersion || invalidCatalogVersions || invalidMappingVersions || invalidSourceVoucherDecision || invalidInventoryCostCancellationVersion || invalidInventoryCostVersion || invalidManufacturingCostVersion) || invalidLossTime || invalidReason(approve) || useDelegation && !delegationId) return
    const answer = await attempt.run({
      ...(salesDiscount ? {salesDiscount:discountCommand!.salesDiscount} : {}),
      ...(salesPriceFloor ? {salesPriceFloor:floorCommand!.salesPriceFloor} : {}),
      ...(salesQuoteConversion ? {salesQuoteConversion:quoteCommand!.salesQuoteConversion} : {}),
      ...(identityAccessGrant ? {identityAccessGrant:accessGrantCommand!.identityAccessGrant} : {}),
      ...(inventoryCostCancellation ? {inventoryCostCancellation:cancellationCommand!.inventoryCostCancellation} : {}), expectedVersion: contractCommand?.expectedVersion ?? remainderCommand?.expectedVersion ?? riskCommand?.expectedVersion ?? overDeliveryCommand?.expectedVersion ?? quoteCommand?.expectedVersion ?? companyTaxIdCommand?.expectedVersion ?? preview.sourceVersion, approve,
      reason: salesCustomerReturn ? returnCommand!.reason : salesContractDiscount ? contractCommand!.reason : salesRemainderChange ? remainderCommand!.reason : salesRiskException ? riskCommand!.reason : salesOverDeliveryRequest ? overDeliveryCommand!.reason : salesDiscount || salesPriceFloor ? null : salesQuoteConversion ? quoteCommand!.reason : identityAccessGrant ? accessGrantCommand!.reason : salesRequest ? requestCommand!.reason : organizationCompanyTaxId ? companyTaxIdCommand!.reason : batch ? reason === '' ? null : reason : preview.approvalReasonRequired || !approve || counterparty || customerReturn ? reason.trim() || null : null, delegationId: useDelegation ? delegationId : null,
      ...(mapping && approve ? {postingAccountMappingSelection:{expectedActiveMappingVersion:preview.postingAccountMapping!.expectedActiveMappingVersion}} : {}),
      ...(catalog && approve ? {approvedSourceCatalogSelection:{expectedActiveCatalogVersion:preview.approvedSourceCatalog!.expectedActiveCatalogVersion}} : {}),
      ...(kind === 'accounting.period-reopening.v1' && approve ? {accountingPeriodReopening:{expectedPeriodVersion:preview.accountingPeriodReopening!.closure.closedPeriodVersion}} : {}),
      ...(normalJournal && approve ? {normalJournalDraft:{periodId:selectedJournalPeriod}} : {}),
      ...(packageStandard && approve ? { productPackageStandard: { effectiveFrom: displayedPackageDate } } : {}),
      ...(customerReturn && approve ? {logisticsCustomerReturn:{inventoryMovementId:crypto.randomUUID()}} : {}),
      ...(supplierReturn && approve && measuredSupplierReturn ? { supplierReturnCostException: { expectedPurchaseOrderVersion: supplierOrderVersion } } : {}),
      ...(kind === 'logistics.plan-excess.v1' ? { logisticsPlanExcess: { expectedInstructionVersion: preview.logisticsPlanExcess!.instructionVersion } } : {}),
      ...(overage ? { inventoryTransferOverage: { requestNumber: preview.inventoryTransferOverage!.requestNumber, decidedAtUtc: workDecisionLocalUtc(decisionTime)! } } : {}),
      ...(loss ? { inventoryTransferLoss: { requestNumber: preview.inventoryTransferLoss!.requestNumber, decidedAtUtc: workDecisionLocalUtc(decisionTime)! } } : {}),
      ...(kind === 'manufacturing.plan.v1' && options !== undefined ? { manufacturingPlanReapproval: { selectedLabelIds: [...selectedLabels] } } : {}) })
    if (salesContractDiscount && answer.type === 'refused') { setReason(''); setContractReasonBinding(null) }
    if (salesRiskException && answer.type === 'refused') { setReason(''); setRiskReasonBinding(null) }
    if (salesRemainderChange && answer.type === 'refused') { setReason(''); setRemainderReasonBinding(null) }
    if (salesOverDeliveryRequest && answer.type === 'refused') { setReason(''); setOverDeliveryReasonBinding(null) }
    if (salesDiscount && answer.type === 'refused') { setDiscountReasons({}); setDiscountReasonBinding(null) }
    if (salesPriceFloor && answer.type === 'refused') { setFloorReasons({}); setFloorReasonBinding(null) }
    if (normalJournal && answer.type === 'refused') { setJournalPeriod('');setJournalPeriodVersion(null);setPeriodReadRevision(value=>value+1) }
    if (answer.type === 'applied') {
      if (salesCustomerReturn || salesContractDiscount || salesRemainderChange || salesRiskException || salesOverDeliveryRequest || salesDiscount || salesPriceFloor || identityAccessGrant || salesQuoteConversion || salesRequest || organizationCompanyTaxId || sourceVoucher || inventoryCostCancellation || inventoryCost || invoiceLineCogs || manufacturingCost || mapping || catalog || journalReversal || accountingPeriod || normalJournal || nativeFinance || expensePayment || reversal || officialSales || officialImport || partyCreditLimit || ibanChange || priceList) setReconcilingHistorical(true)
      else void query.refetch()
    }
  }
  const retry = async () => {
    if (receiptRetryKind && attempt.hasPendingRetry) setReconcilingHistorical(true)
    const answer = await attempt.retry()
    if (answer.type === 'applied' && !receiptRetryKind) void query.refetch()
  }
  const stockProof = preview?.inventoryStockCount ?? preview?.inventoryStockScrap
  const stockScrap = kind === 'inventory.stock-scrap.v1'
  const cost = preview?.rules.find(rule => rule.ruleCode === 'inventory.opening-cost-unit-cost')?.actual
  return <section className={styles.page} aria-labelledby="work-decision-heading"><h1 id="work-decision-heading">{T.title}</h1><p>{T.intro}</p>
    <Link className={styles.decisionBack} to="/onaylarim/kuyruk">{T.back}</Link>
    {preview !== null && !query.isFetching && !frozen && !reconciledHistorical
      ? <AiWorkRecordPublication companyId={preview.companyId} kind={kind} itemId={preview.itemId} sourceVersion={preview.sourceVersion} /> : null}
    {preview !== null && kind === EXPENSE_CLAIM_WORK_KIND && preview.pending
      ? <ExpenseClaimDecisionLines companyId={preview.companyId} claimId={preview.itemId} /> : null}
    {preview === null ? reconciledHistorical ? <p>{T.priorDecisionResolved}</p> : historicalRetry ? <div><p>{T.priorDecisionPending}</p>
      <p>{inventoryCostCancellation ? COST_CANCELLATION.cancellationVersion : T.version}: {attempt.pendingPayload?.expectedVersion}</p>
      {salesCustomerReturn ? <p>{SALES_RETURN.retained}</p> : salesContractDiscount ? <p>{CONTRACT_DISCOUNT.retained}</p> : salesRemainderChange ? <p>{REMAINDER.retained}</p> : salesRiskException ? <p>{RISK.retained}</p> : salesOverDeliveryRequest ? <p>{OVER_DELIVERY.retained}</p> : salesDiscount ? <p>{DISCOUNT.retained}</p> : salesPriceFloor ? <p>{FLOOR.retained}</p> : identityAccessGrant ? <p>{ACCESS_GRANT.retained}</p> : salesQuoteConversion ? <p>{QUOTE_CONVERSION.retained}</p> : salesRequest ? <p>{SALES_REQUEST.retained}</p> : organizationCompanyTaxId ? <p>{COMPANY_TAX_ID.retained}</p> : sourceVoucher ? <p>{SOURCE_VOUCHER.retained}</p> : inventoryCostCancellation ? <><p>{COST_CANCELLATION.retained}</p><p>{COST_CANCELLATION.originalVersion}: {attempt.pendingPayload?.inventoryCostCancellation?.expectedProposalVersion}</p></> : inventoryCost ? <p>{T.inventoryCostRetained}</p> : invoiceLineCogs ? <p>{T.invoiceLineCogsRetained}</p> : manufacturingCost ? <p>{T.manufacturingCostRetained}</p> : mapping ? <><p>{MAPPING.retained}</p><p>{MAPPING.activeVersion}: {attempt.pendingPayload?.postingAccountMappingSelection?.expectedActiveMappingVersion}</p></> : catalog ? <><p>{CATALOG.retained}</p><p>{CATALOG.expectedActiveVersion}: {attempt.pendingPayload?.approvedSourceCatalogSelection?.expectedActiveCatalogVersion}</p></> : journalReversal ? <p>{T.journalReversalRetained}</p> : accountingPeriod ? <p>{T.accountingPeriodRetained}</p> : normalJournal ? <p>{T.normalJournalRetained}</p> : nativeFinance ? <p>{T.nativeFinanceRetained}</p> : expensePayment ? <p>{T.expenseRetained}</p> : reversal ? <p>{T.reversalRetained}</p> : officialSales ? <p>{T.officialSalesRetained}</p> : officialImport ? <p>{T.importRetained}</p> : partyCreditLimit ? <p>{T.creditLimitRetained}</p> : priceList ? <p>{T.priceListRetained}</p> : ibanChange ? <p>{T.ibanRetained}</p> : delegatedReleaseReceipt ? null : <><p>{overage ? T.overageRequestNumber : T.lossRequestNumber}: {frozenTransferRequest?.requestNumber}</p>
      <p>{T.lossFrozenTime}: {frozenTransferRequest?.decidedAtUtc}</p></>}
    </div> : <StateBlock state={query.data === undefined ? { kind: 'initial-loading' } : classifyOutcome(query.data) as RemoteViewState<unknown>}
      subject={T.title} onRetry={() => void query.refetch()} /> : <>
      <h2>{salesCustomerReturn ? SALES_RETURN.title : salesContractDiscount ? CONTRACT_DISCOUNT.title : salesRemainderChange ? REMAINDER.title : salesRiskException ? RISK.title : salesOverDeliveryRequest ? OVER_DELIVERY.title : salesDiscount ? DISCOUNT.title : salesPriceFloor ? FLOOR.title : identityAccessGrant ? ACCESS_GRANT.title : salesQuoteConversion ? QUOTE_CONVERSION.title : salesRequest ? SALES_REQUEST.title : organizationCompanyTaxId ? COMPANY_TAX_ID.title : sourceVoucher ? SOURCE_VOUCHER.title : inventoryCostCancellation ? COST_CANCELLATION.title : inventoryCost ? T.inventoryCostTitle : invoiceLineCogs ? T.invoiceLineCogsTitle : manufacturingCost ? T.manufacturingCostTitle : mapping ? MAPPING.title : catalog ? CATALOG.title : inboxKindText(kind)} · {preview.documentLabel}</h2><p>{T.version}: {(salesCustomerReturn || salesContractDiscount || salesRemainderChange || salesRiskException || salesOverDeliveryRequest || salesDiscount || salesPriceFloor || identityAccessGrant || salesQuoteConversion || salesRequest || organizationCompanyTaxId || nativeFinance || expensePayment || reversal || officialSales || priceList || packageStandard || ibanChange || customerReturn || supplierReturn || kind === 'logistics.dispatch-note.v1' || kind === 'finance.manual-bank-payment.v1' || kind === 'finance.bank-account.v1' || kind === 'inventory.stock-scrap.v1' || kind === 'inventory.stock-count.v1' || kind === 'logistics.plan-excess.v1' || overage) && frozen ? attempt.pendingPayload?.expectedVersion : preview.sourceVersion}</p>
      <section aria-label={INBOX.rulesHeading}><h3>{INBOX.rulesHeading}</h3>
        {preview.rules.length === 0 ? <p>{T.rulesUnavailable}</p> : <ul>{preview.rules.map((rule, index) => <li key={`${rule.ruleCode}:${index}`}>
          <p>{sourceVoucher ? T.sourceVoucherRule : inventoryCostCancellation ? T.inventoryCostCancellationRule : inventoryCost ? T.inventoryCostRule : invoiceLineCogs ? T.invoiceLineCogsRule : manufacturingCost ? T.manufacturingCostRule : mapping ? MAPPING.rule : catalog ? CATALOG.activationRule : rule.ruleCode === 'purchasing.order-rejected-lines' && rule.actual !== null ? T.purchaseOrderRejectedLines(rule.actual) : inboxRuleText(rule.ruleCode) ?? <>{INBOX.ruleUnknown} <code>{rule.ruleCode}</code></>}</p>
          {rule.threshold !== null || rule.actual !== null || rule.deviation !== null ? <dl className={styles.facts}>
            {rule.threshold !== null ? <><dt>{INBOX.threshold}</dt><dd>{formatWithUnit(rule.threshold, rule.unit)}</dd></> : null}
            {rule.actual !== null ? <><dt>{INBOX.actual}</dt><dd>{formatWithUnit(rule.actual, rule.unit)}</dd></> : null}
            {rule.deviation !== null ? <><dt>{INBOX.deviation}</dt><dd>{formatWithUnit(rule.deviation, rule.unit)}</dd></> : null}
          </dl> : null}
        </li>)}</ul>}
      </section>
      {kind === 'inventory.opening-cost.v1' ? <p>{cost == null ? T.hiddenCost : `${T.cost}: ${cost}`}</p> : null}
      {preview.logisticsCustomerReturn?<section aria-label={T.customerReturnProposal}><h3>{T.customerReturnProposal}</h3><dl className={styles.facts}>
        <dt>{T.customerReturnInstruction}</dt><dd>{preview.logisticsCustomerReturn.loadingInstructionId}</dd>
        <dt>{T.customerReturnLine}</dt><dd>{preview.logisticsCustomerReturn.loadingInstructionLineId}</dd>
        <dt>{T.customerReturnDelivery}</dt><dd>{preview.logisticsCustomerReturn.sourceDeliveryId}</dd>
        <dt>{T.customerReturnShipment}</dt><dd>{preview.logisticsCustomerReturn.sourceShipmentId}</dd>
        <dt>{T.customerReturnOrder}</dt><dd>{preview.logisticsCustomerReturn.sourceOrderId}</dd>
        <dt>{T.customerReturnOrderLine}</dt><dd>{preview.logisticsCustomerReturn.sourceOrderLineId}</dd>
        <dt>{T.customerReturnUnit}</dt><dd>{preview.logisticsCustomerReturn.unitId}</dd>
        <dt>{T.customerReturnUnitKind}</dt><dd>{T.customerReturnUnits[preview.logisticsCustomerReturn.quantityUnit]}</dd>
        <dt>{T.customerReturnQuantity}</dt><dd>{preview.logisticsCustomerReturn.quantity}</dd>
        <dt>{T.customerReturnDelivered}</dt><dd>{preview.logisticsCustomerReturn.sourceDeliveredQuantity}</dd>
        <dt>{CUSTOMER_RETURN.reason}</dt><dd>{preview.logisticsCustomerReturn.reason}</dd>
        <dt>{T.customerReturnRequestedBy}</dt><dd>{preview.logisticsCustomerReturn.requestedBy}</dd>
        <dt>{T.customerReturnOccurredAt}</dt><dd>{preview.logisticsCustomerReturn.occurredAtUtc}</dd>
        <dt>{T.customerReturnRequestedAt}</dt><dd>{preview.logisticsCustomerReturn.requestedAtUtc}</dd>
        <dt>{T.customerReturnStatus}</dt><dd>{({Pending:CUSTOMER_RETURN.pending,Approved:CUSTOMER_RETURN.approved,Rejected:CUSTOMER_RETURN.rejected})[preview.logisticsCustomerReturn.status]}</dd>
      </dl>{preview.logisticsCustomerReturn.weighing?<section aria-label={T.customerReturnWeighing}><h4>{T.customerReturnWeighing}</h4><dl className={styles.facts}>
        <dt>{T.customerReturnWeighingId}</dt><dd>{preview.logisticsCustomerReturn.weighing.weighingId}</dd>
        <dt>{T.customerReturnWeighingDirection}</dt><dd>{T.customerReturnDirections[preview.logisticsCustomerReturn.weighing.direction]}</dd>
        <dt>{T.customerReturnFirstKg}</dt><dd>{preview.logisticsCustomerReturn.weighing.firstWeighingKg}</dd>
        <dt>{T.customerReturnSecondKg}</dt><dd>{preview.logisticsCustomerReturn.weighing.secondWeighingKg}</dd>
        <dt>{T.customerReturnNetKg}</dt><dd>{preview.logisticsCustomerReturn.weighing.netKg}</dd>
        <dt>{T.customerReturnWeighedBy}</dt><dd>{preview.logisticsCustomerReturn.weighing.recordedBy}</dd>
        <dt>{T.customerReturnWeighedAt}</dt><dd>{preview.logisticsCustomerReturn.weighing.recordedAtUtc}</dd>
      </dl></section>:null}</section>:null}
      {preview.logisticsDispatchNote ? <section aria-label={T.dispatchProposal}><h3>{T.dispatchProposal}</h3><dl className={styles.facts}>
        <dt>{T.dispatchInstruction}</dt><dd>{preview.logisticsDispatchNote.instructionId}</dd>
        <dt>{DISPATCH.reference}</dt><dd>{preview.logisticsDispatchNote.dispatchNoteId}</dd>
        <dt>{T.dispatchCustomer}</dt><dd>{preview.logisticsDispatchNote.customerPartyId}</dd>
        <dt>{T.dispatchAccount}</dt><dd>{preview.logisticsDispatchNote.companyAccountId}</dd>
        <dt>{T.dispatchEffectiveOn}</dt><dd>{preview.logisticsDispatchNote.effectiveOn}</dd>
        <dt>{T.dispatchStatus}</dt><dd>{({Draft:DISPATCH.draft,Approved:DISPATCH.approved,Cancelled:DISPATCH.cancelled})[preview.logisticsDispatchNote.status]}</dd>
        <dt>{DISPATCH.number}</dt><dd>{preview.logisticsDispatchNote.number ?? T.dispatchNoNumber}</dd>
        <dt>{DISPATCH.eDispatchNumber}</dt><dd>{preview.logisticsDispatchNote.eDispatchNumber ?? T.dispatchNoNumber}</dd>
        <dt>{DISPATCH.createdBy}</dt><dd>{preview.logisticsDispatchNote.createdBy}</dd>
        <dt>{DISPATCH.createdAt}</dt><dd>{preview.logisticsDispatchNote.createdAtUtc}</dd>
      </dl><table><caption>{DISPATCH.caption}</caption><thead><tr>
        {[DISPATCH.lineNo,DISPATCH.shipment,DISPATCH.instructionLine,DISPATCH.order,T.dispatchProduct,T.dispatchUnit,DISPATCH.quantity,T.dispatchKg].map(label => <th key={label} scope="col">{label}</th>)}
      </tr></thead><tbody>{preview.logisticsDispatchNote.lines.map(line => <tr key={line.shipmentId}>
        <td>{line.lineNo}</td><td>{line.shipmentId}</td><td>{line.instructionLineId}</td><td>{line.sourceOrderId} / {line.sourceOrderLineId}</td>
        <td>{line.productId}</td><td>{line.unitId}</td><td>{line.quantity}</td><td>{line.quantityKg ?? T.dispatchNoKg}</td>
      </tr>)}</tbody></table></section> : null}
      {preview.productPriceList ? <section aria-label={PRICE.listHeading}><h3>{PRICE.listHeading}</h3><dl className={styles.facts}>
        <dt>{T.packageVersionId}</dt><dd>{preview.productPriceList.versionId}</dd><dt>{T.version}</dt><dd>{preview.productPriceList.versionNo}</dd>
        <dt>{PRICE.name}</dt><dd>{preview.productPriceList.name}</dd><dt>{PRICE.currency}</dt><dd>{preview.productPriceList.currencyCode}</dd>
        <dt>{PRICE.channel}</dt><dd>{PRICE.channelSales}</dd><dt>{PRICE.vatBasis}</dt><dd>{PRICE.vatExcluded}</dd>
        <dt>{PRICE.validFrom}</dt><dd>{preview.productPriceList.validFrom}</dd><dt>{PRICE.validThrough}</dt><dd>{preview.productPriceList.validThrough ?? PRICE.none}</dd>
        <dt>{PRICE.columns.scope}</dt><dd>{preview.productPriceList.scope.kind === 'Company' ? PRICE.scopeCompany : PRICE.scopeCustomer}</dd>
        <dt>{T.priceListRecord}</dt><dd>{preview.productPriceList.priceListId}</dd>
        {preview.productPriceList.scope.kind === 'Customer' ? <><dt>{T.packageCustomer}</dt><dd>{preview.productPriceList.scope.partyId} / {preview.productPriceList.scope.companyAccountId}</dd></> : null}
      </dl><table><caption>{PRICE.linesHeading}</caption><thead><tr>{[T.priceLineNumber,PRICE.product,PRICE.priceUnit,PRICE.unitPrice,PRICE.floorUnitPrice,PRICE.lowerQuantity,PRICE.upperQuantity].map(label=><th scope="col" key={label}>{label}</th>)}</tr></thead>
        <tbody>{preview.productPriceList.lines.map(line=><tr key={line.lineId}><td>{line.lineNo}</td><td>{line.productCode ?? PRICE.none} · {line.productName ?? PRICE.none} · {line.productId}<small>{line.lineId}</small></td>
          <td>{line.priceUnitId}</td><td>{line.unitPrice}</td><td>{line.floorUnitPrice ?? PRICE.none}</td><td>{line.lowerQuantity}</td><td>{line.upperQuantity ?? PRICE.none}</td></tr>)}</tbody></table>
      </section> : null}
      {preview.productPackageStandard ? <section aria-label={T.packageProposal}><h3>{T.packageProposal}</h3><dl className={styles.facts}>
        <dt>{T.packageVersionId}</dt><dd>{preview.itemId}</dd>
        <dt>{T.packageSourceKind}</dt><dd>{T.packageSourceKinds[preview.productPackageStandard.sourceKind]}</dd>
        <dt>{T.packageSourceLabel}</dt><dd>{preview.productPackageStandard.sourceLabel ?? T.packageAbsent}</dd>
        <dt>{T.packageFileName}</dt><dd>{preview.productPackageStandard.fileName ?? T.packageAbsent}</dd>
        <dt>{T.packageRecordReason}</dt><dd>{preview.productPackageStandard.reason}</dd>
        <dt>{T.packagePreparedBy}</dt><dd>{preview.productPackageStandard.preparedBy}</dd>
        <dt>{T.packagePreparedAt}</dt><dd>{preview.productPackageStandard.preparedAtUtc}</dd>
        <dt>{T.packageEntryCount}</dt><dd>{preview.productPackageStandard.entryCount}</dd>
        <dt>{T.packageCustomerEntryCount}</dt><dd>{preview.productPackageStandard.customerEntryCount}</dd>
      </dl><table><caption>{T.packageEntries}</caption><thead><tr><th scope="col">{T.packageProduct}</th><th scope="col">{T.packageCustomer}</th><th scope="col">{T.packagePieces}</th></tr></thead>
      <tbody>{preview.productPackageStandard.entries.map(entry => <tr key={`${entry.productId}:${entry.customerId ?? ''}`}>
        <td>{entry.productId}</td><td>{entry.customerId ?? T.packageDefault}</td><td>{entry.piecesPerPackage}</td>
      </tr>)}</tbody></table></section> : null}
      {preview.officialSalesInvoice ? <section aria-label={T.officialSalesProposal}><h3>{T.officialSalesProposal}</h3><dl className={styles.facts}>
        <dt>{T.officialSalesId}</dt><dd>{preview.officialSalesInvoice.invoiceId}</dd><dt>{T.importCompany}</dt><dd>{preview.officialSalesInvoice.companyId}</dd>
        <dt>{OFFICIAL.officialNo}</dt><dd>{preview.officialSalesInvoice.officialNo}</dd><dt>{OFFICIAL.ettn}</dt><dd>{preview.officialSalesInvoice.ettn}</dd>
        <dt>{OFFICIAL.customer}</dt><dd>{preview.officialSalesInvoice.customerPartyId}</dd><dt>{OFFICIAL.currency}</dt><dd>{preview.officialSalesInvoice.currencyId}</dd>
        {OFFICIAL_AMOUNT_FIELDS.map(field=><div key={field}><dt>{OFFICIAL[field]}</dt><dd>{preview.officialSalesInvoice![field]}</dd></div>)}
        <dt>{OFFICIAL.date}</dt><dd>{preview.officialSalesInvoice.invoiceDate ?? OFFICIAL.sourceDateMissing}</dd>
        <dt>{T.officialSalesPdfId}</dt><dd>{preview.officialSalesInvoice.pdfDocumentId}</dd><dt>{OFFICIAL.pinnedPdf}</dt><dd>{preview.officialSalesInvoice.pdfDocumentVersionNo}</dd>
        <dt>{T.officialSalesPdfHash}</dt><dd>{preview.officialSalesInvoice.pdfSha256}</dd><dt>{OFFICIAL.status}</dt><dd>{OFFICIAL.statuses[preview.officialSalesInvoice.status]}</dd>
        <dt>{T.version}</dt><dd>{preview.officialSalesInvoice.version}</dd><dt>{T.officialSalesRecordedBy}</dt><dd>{preview.officialSalesInvoice.recordedBy}</dd>
        <dt>{T.officialSalesRecordedAt}</dt><dd>{preview.officialSalesInvoice.recordedAtUtc}</dd><dt>{T.importApprovedBy}</dt><dd>{preview.officialSalesInvoice.approvedBy ?? T.officialSalesAbsent}</dd>
        <dt>{T.importApprovedAt}</dt><dd>{preview.officialSalesInvoice.approvedAtUtc ?? T.officialSalesAbsent}</dd><dt>{T.officialSalesRejectedBy}</dt><dd>{preview.officialSalesInvoice.rejectedBy ?? T.officialSalesAbsent}</dd>
        <dt>{T.officialSalesRejectedAt}</dt><dd>{preview.officialSalesInvoice.rejectedAtUtc ?? T.officialSalesAbsent}</dd><dt>{OFFICIAL.reason}</dt><dd>{preview.officialSalesInvoice.rejectionReason ?? T.officialSalesAbsent}</dd>
        <dt>{T.officialSalesWithdrawnBy}</dt><dd>{preview.officialSalesInvoice.withdrawnBy ?? T.officialSalesAbsent}</dd><dt>{T.officialSalesWithdrawnAt}</dt><dd>{preview.officialSalesInvoice.withdrawnAtUtc ?? T.officialSalesAbsent}</dd>
      </dl><section aria-label={OFFICIAL.differences}><h4>{OFFICIAL.differences}</h4>
        {preview.officialSalesInvoice.sourceDifferences?.length ? <ul>{preview.officialSalesInvoice.sourceDifferences.map((difference,index)=><li key={`${difference.importBatchId}:${index}`}><dl className={styles.facts}>
          <dt>{T.importBatch}</dt><dd>{difference.importBatchId}</dd><dt>{T.importDocument}</dt><dd>{difference.sourceDocumentId}</dd><dt>{OFFICIAL.officialNo}</dt><dd>{difference.officialNo}</dd><dt>{OFFICIAL.ettn}</dt><dd>{difference.ettn}</dd>
          <dt>{OFFICIAL.sourceDifference}</dt><dd>{difference.fields.map(field=>officialDifferenceLabels[field] ?? OFFICIAL.sourceDifference).join(', ')}</dd>
          <dt>{OFFICIAL.date}</dt><dd>{difference.invoiceDate ?? OFFICIAL.sourceUnknown}</dd><dt>{OFFICIAL.payableFunctionalAmount}</dt><dd>{difference.payableFunctionalAmount ?? OFFICIAL.sourceUnknown}</dd><dt>{T.officialSalesWinner}</dt><dd>{difference.winner === 'manual' ? T.officialSalesManualWinner : T.officialSalesImportedWinner}</dd>
        </dl></li>)}</ul> : <p>{T.officialSalesNoDifferences}</p>}
      </section><OfficialInvoiceTaxWarningList warnings={preview.officialSalesInvoice.taxWarning ? [preview.officialSalesInvoice.taxWarning] : []} /></section> : null}
      {preview.officialInvoiceImport ? <section aria-label={T.importProposal}><h3>{T.importProposal}</h3>
        <dl className={styles.facts}>
          <dt>{T.importBatch}</dt><dd>{preview.officialInvoiceImport.batch.batchId}</dd>
          <dt>{T.importCompany}</dt><dd>{preview.officialInvoiceImport.batch.companyId}</dd>
          <dt>{T.importBatchVersion}</dt><dd>{preview.officialInvoiceImport.batch.batchVersion}</dd>
          <dt>{T.importChecksum}</dt><dd>{preview.officialInvoiceImport.batch.batchChecksum}</dd>
          <dt>{T.importTemplate}</dt><dd>{preview.officialInvoiceImport.batch.templateVersion}</dd>
          <dt>{T.importStatus}</dt><dd>{preview.officialInvoiceImport.batch.status === 'Pending' ? T.importPending : T.importApproved}</dd>
          <dt>{T.version}</dt><dd>{preview.officialInvoiceImport.batch.version}</dd>
          <dt>{T.importRowCount}</dt><dd>{preview.officialInvoiceImport.batch.rowCount}</dd>
          <dt>{T.importUploadedBy}</dt><dd>{preview.officialInvoiceImport.batch.uploadedBy}</dd>
          <dt>{T.importUploadedAt}</dt><dd>{preview.officialInvoiceImport.batch.uploadedAtUtc}</dd>
          <dt>{T.importApprovedBy}</dt><dd>{preview.officialInvoiceImport.batch.approvedBy ?? T.importNotApproved}</dd>
          <dt>{T.importApprovedAt}</dt><dd>{preview.officialInvoiceImport.batch.approvedAtUtc ?? T.importNotApproved}</dd>
        </dl>
        <div className={styles.tableWrap} role="region" aria-label={T.importRows} tabIndex={0}><table className={styles.table}>
          <caption>{T.importRows}</caption><thead><tr>
            <th scope="col">{T.importOpenItem}</th><th scope="col">{T.importDocument}</th><th scope="col">{T.importInstallment}</th>
            <th scope="col">{T.importSourceVersion}</th><th scope="col">{T.importDocumentKind}</th><th scope="col">{T.importParty}</th>
            <th scope="col">{T.importCompanyAccount}</th><th scope="col">{T.importCurrency}</th><th scope="col">{T.importAmount}</th><th scope="col">{T.importDue}</th>
          </tr></thead><tbody>{preview.officialInvoiceImport.preview.batch.rows.map(row => <tr key={row.openItemId}>
            <td>{row.openItemId}</td><td>{row.sourceDocumentId}</td><td>{row.sourceInstallmentId}</td><td>{row.sourceVersion}</td>
            <td>{T.importDocumentKindValue}</td><td>{row.partyId}</td><td>{row.companyAccountId}</td><td>{row.currencyId}</td>
            <td>{row.amount}</td><td>{row.dueOn ?? T.importNoDue}</td>
          </tr>)}</tbody></table></div>
        <OfficialInvoiceTaxWarningList warnings={preview.officialInvoiceImport.preview.taxWarnings ?? []} />
      </section> : null}
      {preview.partyCreditLimit ? <section aria-label={T.creditLimitProposal}><h3>{T.creditLimitProposal}</h3><dl className={styles.facts}>
        <dt>{CREDIT_LIMIT.partyId}</dt><dd>{preview.partyCreditLimit.partyId}</dd>
        <dt>{CREDIT_LIMIT.companyAccountId}</dt><dd>{preview.partyCreditLimit.companyAccountId}</dd>
        <dt>{CREDIT_LIMIT.proposeKind}</dt><dd>{preview.partyCreditLimit.kind === 'Set' ? CREDIT_LIMIT.proposeKindSet : CREDIT_LIMIT.proposeKindRemove}</dd>
        <dt>{CREDIT_LIMIT.currency}</dt><dd>{preview.partyCreditLimit.currencyId ?? T.creditLimitAbsent}</dd>
        <dt>{CREDIT_LIMIT.amount}</dt><dd>{preview.partyCreditLimit.amount ?? CREDIT_LIMIT.noLimit}</dd>
        <dt>{T.creditLimitBaseRevision}</dt><dd>{preview.partyCreditLimit.baseRevision}</dd>
        <dt>{T.creditLimitCurrentRevision}</dt><dd>{preview.partyCreditLimit.currentRevision}</dd>
        <dt>{T.creditLimitProposedBy}</dt><dd>{preview.partyCreditLimit.proposedBy}</dd>
        <dt>{CREDIT_LIMIT.column.proposedAt}</dt><dd>{preview.partyCreditLimit.proposedAtUtc}</dd>
      </dl><p>{T.creditLimitDecisionHelp}</p></section> : null}
      {preview.bankAccountIbanChange ? <section aria-label={T.ibanProposal}><h3>{T.ibanProposal}</h3><dl className={styles.facts}>
        <dt>{T.ibanHolder}</dt><dd>{preview.bankAccountIbanChange.companyLegalName}</dd>
        <dt>{T.bankAccountId}</dt><dd>{preview.bankAccountIbanChange.accountId}</dd>
        <dt>{T.bankCompany}</dt><dd>{preview.bankAccountIbanChange.companyId}</dd>
        <dt>{T.ibanCurrent}</dt><dd>{preview.bankAccountIbanChange.currentIban === null ? T.ibanAbsent : preview.bankAccountIbanChange.currentIban}</dd>
        <dt>{IBAN_CHANGE_NEW}</dt><dd>{preview.bankAccountIbanChange.proposedIban}</dd>
        <dt>{IBAN_CHANGE_REASON}</dt><dd>{preview.bankAccountIbanChange.reason}</dd>
        <dt>{T.bankProposedBy}</dt><dd>{preview.bankAccountIbanChange.proposedBy}</dd>
        <dt>{T.bankProposedAt}</dt><dd>{preview.bankAccountIbanChange.proposedAtUtc}</dd>
      </dl><p>{T.ibanApprovalOnly}</p></section> : null}
      {preview.bankAccount ? <section aria-label={T.bankProposal}><h3>{T.bankProposal}</h3><dl className={styles.facts}>
        <dt>{BANK_COLUMN.name}</dt><dd>{preview.bankAccount.account.displayName}</dd>
        <dt>{BANK_COLUMN.currency}</dt><dd>{currencyFallback(preview.bankAccount.account.currencyId)}</dd>
        <dt>{T.bankAccountId}</dt><dd>{preview.bankAccount.account.id}</dd>
        <dt>{T.bankCompany}</dt><dd>{preview.bankAccount.account.companyId}</dd>
        <dt>{T.bankActive}</dt><dd>{preview.bankAccount.account.isActive ? T.bankYes : T.bankNo}</dd>
        <dt>{T.bankReceiptUsable}</dt><dd>{preview.bankAccount.account.isUsableForReceipt ? T.bankYes : T.bankNo}</dd>
        <dt>{T.bankCurrentVersion}</dt><dd>{preview.bankAccount.account.version}</dd>
        <dt>{T.bankProposedBy}</dt><dd>{preview.bankAccount.proposedBy}</dd>
        <dt>{T.bankProposedAt}</dt><dd>{preview.bankAccount.proposedAtUtc}</dd>
      </dl><p>{BANK_MASTER_NOTICE}</p></section> : null}
      {preview?.inventoryBaseUnitStockScrap ? <section aria-label={T.scrapProposal}><h3>{T.scrapProposal}</h3><dl className={styles.facts}>
        <dt>{T.countLabel}</dt><dd>{preview.inventoryBaseUnitStockScrap.labelId}</dd>
        <dt>{T.scrapLabelVersion}</dt><dd>{preview.inventoryBaseUnitStockScrap.labelVersion}</dd>
        <dt>{T.countOwnerKind}</dt><dd>{T.countPartyKinds[preview.inventoryBaseUnitStockScrap.ownerKind]}</dd>
        <dt>{T.countOwner}</dt><dd>{preview.inventoryBaseUnitStockScrap.ownerId}</dd>
        <dt>{T.countCustodianKind}</dt><dd>{T.countPartyKinds[preview.inventoryBaseUnitStockScrap.custodianKind]}</dd>
        <dt>{T.countCustodian}</dt><dd>{preview.inventoryBaseUnitStockScrap.custodianId}</dd>
        <dt>{T.countLocation}</dt><dd>{preview.inventoryBaseUnitStockScrap.locationId}</dd>
        <dt>{T.countProduct}</dt><dd>{preview.inventoryBaseUnitStockScrap.productId}</dd>
        <dt>{T.countBlock}</dt><dd>{T.countBlocks[preview.inventoryBaseUnitStockScrap.block]}</dd>
        <dt>{T.scrapBaseUnit}</dt><dd>{preview.inventoryBaseUnitStockScrap.unitId}</dd>
        <dt>{T.scrapBaseProfile}</dt><dd>{preview.inventoryBaseUnitStockScrap.unitProfileId}</dd>
        <dt>{T.scrapBaseProfileVersion}</dt><dd>{preview.inventoryBaseUnitStockScrap.unitProfileVersion}</dd>
        <dt>{T.scrapBaseBook}</dt><dd>{preview.inventoryBaseUnitStockScrap.bookQuantity}</dd>
        <dt>{T.scrapBaseQuantity}</dt><dd>{preview.inventoryBaseUnitStockScrap.scrapQuantity}</dd>
        <dt>{T.scrapBaseRemaining}</dt><dd>{preview.inventoryBaseUnitStockScrap.remainingQuantity}</dd>
        <dt>{T.scrapAt}</dt><dd>{preview.inventoryBaseUnitStockScrap.scrappedAtUtc}</dd>
        <dt>{T.scrapReason}</dt><dd>{preview.inventoryBaseUnitStockScrap.reason}</dd>
        <dt>{T.scrapRecordedBy}</dt><dd>{preview.inventoryBaseUnitStockScrap.recordedBy}</dd>
        <dt>{T.countRecordedAt}</dt><dd>{preview.inventoryBaseUnitStockScrap.recordedAtUtc}</dd>
      </dl><p>{T.scrapReadOnly}</p></section> : null}
      {stockProof ? <section aria-label={stockScrap ? T.scrapProposal : T.countProposal}><h3>{stockScrap ? T.scrapProposal : T.countProposal}</h3><dl className={styles.facts}>
        <dt>{T.countLabel}</dt><dd>{stockProof.labelId}</dd><dt>{stockScrap ? T.scrapLabelVersion : T.countLabelVersion}</dt><dd>{stockProof.labelVersion}</dd>
        <dt>{T.countOwnerKind}</dt><dd>{T.countPartyKinds[stockProof.ownerKind]}</dd><dt>{T.countOwner}</dt><dd>{stockProof.ownerId}</dd>
        <dt>{T.countCustodianKind}</dt><dd>{T.countPartyKinds[stockProof.custodianKind]}</dd><dt>{T.countCustodian}</dt><dd>{stockProof.custodianId}</dd>
        <dt>{T.countLocation}</dt><dd>{stockProof.locationId}</dd><dt>{T.countProduct}</dt><dd>{stockProof.productId}</dd>
        <dt>{T.countBlock}</dt><dd>{T.countBlocks[stockProof.block]}</dd>
        <dt>{T.countBook}</dt><dd>{stockProof.bookKg}</dd><dt>{stockScrap ? T.scrapQuantity : T.countActual}</dt><dd>{preview.inventoryStockScrap?.scrapKg ?? preview.inventoryStockCount?.countedKg}</dd><dt>{stockScrap ? T.scrapRemaining : T.countDifference}</dt><dd>{preview.inventoryStockScrap?.remainingKg ?? preview.inventoryStockCount?.differenceKg}</dd>
        <dt>{stockScrap ? T.scrapAt : T.countAt}</dt><dd>{preview.inventoryStockScrap?.scrappedAtUtc ?? preview.inventoryStockCount?.countedAtUtc}</dd><dt>{stockScrap ? T.scrapReason : T.countReason}</dt><dd>{stockProof.reason}</dd>
        <dt>{stockScrap ? T.scrapRecordedBy : T.countRecordedBy}</dt><dd>{stockProof.recordedBy}</dd><dt>{T.countRecordedAt}</dt><dd>{stockProof.recordedAtUtc}</dd>
        <dt>{T.countBookPieces}</dt><dd>{stockProof.bookPieceCount ?? T.countNoPieces}</dd><dt>{stockScrap ? T.scrapPieces : T.countActualPieces}</dt><dd>{(stockScrap ? preview.inventoryStockScrap?.scrapPieceCount : preview.inventoryStockCount?.countedPieceCount) ?? T.countNoPieces}</dd>
      </dl><p>{stockScrap ? T.scrapReadOnly : T.countReadOnly}</p></section> : null}
      {supplierProof ? <section aria-label={T.supplierReturnProposal}><h3>{T.supplierReturnProposal}</h3><dl className={styles.facts}>
        <dt>{T.supplierReturnOrder}</dt><dd>{supplierProof.purchaseOrderId}</dd>
        <dt>{T.supplierReturnLine}</dt><dd>{supplierProof.purchaseOrderLineId}</dd>
        <dt>{T.supplierReturnAcceptance}</dt><dd>{supplierProof.goodsAcceptanceId}</dd>
        <dt>{T.supplierReturnMovement}</dt><dd>{supplierProof.inventoryMovementId}</dd>
        <dt>{SUPPLIER_RETURN.sourceBlock}</dt><dd>{SUPPLIER_RETURN_SOURCE_BLOCK_TEXT[supplierProof.sourceBlock]}</dd>
        <dt>{SUPPLIER_RETURN.quantityKg}</dt><dd>{supplierProof.quantityKg}</dd>
        <dt>{SUPPLIER_RETURN.costBasis}</dt><dd>{T.supplierReturnManualCost}</dd>
        <dt>{SUPPLIER_RETURN.unitCost}</dt><dd>{supplierProof.priceDisclosure === 'Visible' ? supplierProof.unitCostTryPerKg : SUPPLIER_RETURN.priceWithheld}</dd>
        <dt>{SUPPLIER_RETURN.reason}</dt><dd>{supplierProof.reason}</dd>
        <dt>{SUPPLIER_RETURN.occurredAtUtc}</dt><dd>{supplierProof.occurredAtUtc}</dd>
        <dt>{SUPPLIER_RETURN.requestedBy}</dt><dd>{supplierProof.requestedBy}</dd>
        <dt>{SUPPLIER_RETURN.requestedAtUtc}</dt><dd>{supplierProof.requestedAtUtc}</dd>
        <dt>{T.supplierReturnReplacement}</dt><dd>{supplierProof.replacementExpected ? SUPPLIER_RETURN.replacementExpected : SUPPLIER_RETURN.definitiveReturn}</dd>
        {measuredSupplierReturn ? <><dt>{SUPPLIER_RETURN.expectedOrderVersion}</dt><dd>{supplierProof.recordedExpectedPurchaseOrderVersion}</dd>
          <dt>{T.supplierReturnCurrentOrderVersion}</dt><dd>{supplierProof.currentPurchaseOrderVersion}</dd>
          <dt>{SUPPLIER_RETURN.undoQuantity}</dt><dd>{supplierProof.undoQuantity}</dd></> : null}
      </dl><p>{T.supplierReturnReadOnly}</p>
      </section> : null}
      {preview.logisticsWeighingDifference ? <section aria-label={T.weighingEvaluation}><h3>{T.weighingEvaluation}</h3><dl className={styles.facts}>
        <dt>{T.weighingNote}</dt><dd>{preview.documentLabel}</dd>
        <dt>{PLAN_EXCESS.instruction}</dt><dd>{preview.logisticsWeighingDifference.instructionId}</dd>
        <dt>{T.weighingTheoretical}</dt><dd>{preview.logisticsWeighingDifference.theoreticalKg}</dd>
        <dt>{WEIGHING.total}</dt><dd>{preview.logisticsWeighingDifference.scaleKg}</dd>
        <dt>{WEIGHING.difference}</dt><dd>{preview.logisticsWeighingDifference.differenceKg}</dd>
        <dt>{T.weighingBand}</dt><dd>{T.weighingBands[preview.logisticsWeighingDifference.bandLevel]}</dd>
        <dt>{T.weighingWarningBand}</dt><dd>{preview.logisticsWeighingDifference.warningBandPercent ?? T.weighingUnavailable}</dd>
        <dt>{T.weighingApprovalBand}</dt><dd>{preview.logisticsWeighingDifference.approvalBandPercent ?? T.weighingUnavailable}</dd>
        <dt>{T.weighingBlockBand}</dt><dd>{preview.logisticsWeighingDifference.blockBandPercent ?? T.weighingUnavailable}</dd>
        <dt>{T.weighingExcess}</dt><dd>{preview.logisticsWeighingDifference.totalExcessKg}</dd>
        <dt>{T.weighingRate}</dt><dd>{preview.logisticsWeighingDifference.approvalRatePercent ?? T.weighingUnavailable}</dd>
        <dt>{T.weighingDecision}</dt><dd>{T.weighingDecisions[preview.logisticsWeighingDifference.decision]}</dd>
        <dt>{T.weighingEnteredBy}</dt><dd>{preview.logisticsWeighingDifference.enteredBy.join(', ')}</dd>
        <dt>{T.weighingRecordedBy}</dt><dd>{preview.logisticsWeighingDifference.recordedBy}</dd>
        <dt>{T.weighingRecordedAt}</dt><dd>{preview.logisticsWeighingDifference.recordedAtUtc}</dd>
      </dl><p>{T.weighingEnteredComplete}</p><p>{T.weighingReadOnly}</p>
      <div className={styles.tableWrap} role="region" aria-label={T.weighingProducts} tabIndex={0}><table className={styles.table}><caption>{T.weighingProducts}</caption><thead><tr>
        <th scope="col">{T.weighingProduct}</th><th scope="col">{T.weighingNoteKg}</th><th scope="col">{WEIGHING.scale}</th><th scope="col">{WEIGHING.difference}</th>
        <th scope="col">{T.weighingRemaining}</th><th scope="col">{T.weighingCovered}</th><th scope="col">{T.weighingExcess}</th><th scope="col">{T.weighingTarget}</th>
      </tr></thead><tbody>{preview.logisticsWeighingDifference.products.map(product => <tr key={product.productId}>
        <th scope="row">{product.productId}</th><td>{product.noteKg}</td><td>{product.scaleKg}</td><td>{product.differenceKg}</td>
        <td>{product.remainingPhysicalKg}</td><td>{product.physicallyCoveredKg}</td><td>{product.excessKg}</td><td>{product.targetLineNo ?? T.weighingUnavailable}</td>
      </tr>)}</tbody></table></div></section> : null}
      {preview.inventoryTransferOverage ? <section aria-label={T.overageProposal}><h3>{T.overageProposal}</h3><dl>
        <dt>{T.overageTransfer}</dt><dd>{preview.inventoryTransferOverage.transferId}</dd>
        <dt>{T.overageLine}</dt><dd>{preview.inventoryTransferOverage.lineId}</dd>
        <dt>{T.overageKilograms}</dt><dd>{preview.inventoryTransferOverage.kilograms}</dd>
        <dt>{T.overagePieces}</dt><dd>{preview.inventoryTransferOverage.pieceCount === null ? T.overageNoPieces : preview.inventoryTransferOverage.pieceCount}</dd>
        <dt>{T.overageProposalReason}</dt><dd>{preview.inventoryTransferOverage.reason}</dd>
        <dt>{T.overageRequestedBy}</dt><dd>{preview.inventoryTransferOverage.requestedBy}</dd>
        <dt>{T.overageReceivedBy}</dt><dd>{preview.inventoryTransferOverage.receivedBy}</dd>
      </dl></section> : null}
      {preview.logisticsPlanExcess ? <section aria-label={T.planExcessProposal}><h3>{T.planExcessProposal}</h3><dl>
        <dt>{PLAN_EXCESS.instruction}</dt><dd>{preview.logisticsPlanExcess.instructionId}</dd>
        <dt>{PLAN_EXCESS.line}</dt><dd>{preview.logisticsPlanExcess.lineId}</dd>
        <dt>{T.instructionVersion}</dt><dd>{frozen ? attempt.pendingPayload?.logisticsPlanExcess?.expectedInstructionVersion : preview.logisticsPlanExcess.instructionVersion}</dd>
        <dt>{PLAN_EXCESS.quantity}</dt><dd>{preview.logisticsPlanExcess.quantity}</dd>
        <dt>{PLAN_EXCESS.reason}</dt><dd>{preview.logisticsPlanExcess.reason}</dd>
        <dt>{PLAN_EXCESS.proposer}</dt><dd>{preview.logisticsPlanExcess.proposedBy}</dd>
        <dt>{PLAN_EXCESS.proposedAt}</dt><dd>{preview.logisticsPlanExcess.proposedAtUtc}</dd>
      </dl><p>{PLAN_EXCESS.warning}</p></section> : null}
      {preview.counterpartyTaxIdentityChange ? <section aria-label={T.identityProof}><h3>{T.identityProof}</h3><dl>
        <dt>{TAX_IDENTITY_TEXT.pendingCurrent}</dt><dd>{preview.counterpartyTaxIdentityChange.currentTaxIdentityNumber}</dd>
        <dt>{TAX_IDENTITY_TEXT.pendingProposed}</dt><dd>{preview.counterpartyTaxIdentityChange.proposedTaxIdentityNumber} ({KIND_LABEL[preview.counterpartyTaxIdentityChange.proposedKind]})</dd>
        <dt>{TAX_IDENTITY_TEXT.reasonLabel}</dt><dd>{preview.counterpartyTaxIdentityChange.reason}</dd>
      </dl></section> : null}
      {preview.counterpartyLegalNameChange ? <section aria-label={T.identityProof}><h3>{T.identityProof}</h3><dl>
        <dt>{LEGAL_NAME_TEXT.pendingCurrent}</dt><dd>{preview.counterpartyLegalNameChange.currentLegalName}</dd>
        <dt>{LEGAL_NAME_TEXT.proposedLabel}</dt><dd>{preview.counterpartyLegalNameChange.proposedLegalName}</dd>
        <dt>{LEGAL_NAME_TEXT.reasonLabel}</dt><dd>{preview.counterpartyLegalNameChange.reason}</dd>
      </dl></section> : null}
      {preview.manualBankPaymentReversal || preview.manualReceiptReversal ? <section aria-label={T.reversalProposal}><h3>{T.reversalProposal}</h3><p>{T.reversalReadOnly}</p>
        <dl className={styles.facts}>{Object.entries(preview.manualBankPaymentReversal ?? preview.manualReceiptReversal!).filter(([key]) => key !== 'proposal' && key !== 'originalReceipt' && key !== 'recordedFactsDigest').map(([key,value]) => <div key={key}><dt>{T.reversalFields[key as keyof typeof T.reversalFields]}</dt><dd>{typeof value === 'string' ? value : T.reversalAbsent}</dd></div>)}</dl>
        <h4>{T.reversalRequest}</h4><dl className={styles.facts}>{Object.entries((preview.manualBankPaymentReversal ?? preview.manualReceiptReversal!).proposal).map(([key,value]) => <div key={key}><dt>{T.reversalFields[key as keyof typeof T.reversalFields]}</dt><dd>{key === 'status' ? T.reversalStatuses[value as keyof typeof T.reversalStatuses] : value ?? T.reversalAbsent}</dd></div>)}</dl>
        {preview.manualReceiptReversal ? <><h4>{T.reversalOriginal}</h4><dl className={styles.facts}>{Object.entries(preview.manualReceiptReversal.originalReceipt).map(([key,value]) => <div key={key}><dt>{T.reversalFields[key as keyof typeof T.reversalFields]}</dt><dd>{key === 'posCommissionBearer' && value !== null ? T.reversalBearers[value as keyof typeof T.reversalBearers] : value ?? T.reversalAbsent}</dd></div>)}</dl></> : null}
      </section> : null}
      {preview.accountingJournalReversal ? <WorkJournalReversalFacts human={preview.accountingJournalReversal} /> : null}
      {preview.identityAccessGrant ? <WorkIdentityAccessGrantFacts human={preview.identityAccessGrant}/> : null}
      {preview.salesContractDiscount ? <WorkSalesContractDiscountFacts human={preview.salesContractDiscount}/> : null}
      {preview.salesRiskException ? <WorkSalesRiskExceptionFacts human={preview.salesRiskException}/> : null}
      {preview.salesCustomerReturn ? <WorkSalesCustomerReturnFacts human={preview.salesCustomerReturn}/> : null}
      {preview.salesRemainderChange ? <WorkSalesRemainderChangeFacts human={preview.salesRemainderChange}/> : null}
      {preview.salesOverDeliveryRequest ? <WorkSalesOverDeliveryRequestFacts human={preview.salesOverDeliveryRequest}/> : null}
      {preview.salesDiscount ? <WorkSalesDiscountFacts human={preview.salesDiscount}/> : null}
      {preview.salesPriceFloor ? <WorkSalesPriceFloorFacts human={preview.salesPriceFloor}/> : null}
      {preview.salesQuoteConversion ? <WorkSalesQuoteConversionFacts human={preview.salesQuoteConversion} /> : null}
      {preview.salesRequest ? <WorkSalesRequestFacts human={preview.salesRequest}/> : null}
      {preview.organizationCompanyTaxId ? <WorkOrganizationCompanyTaxIdFacts human={preview.organizationCompanyTaxId} /> : null}
      {preview.sourceVoucher ? <WorkSourceVoucherFacts human={preview.sourceVoucher} /> : null}
      {preview.inventoryCostCancellation ? <WorkInventoryCostCancellationFacts human={preview.inventoryCostCancellation} /> : null}
      {preview.inventoryCost ? <WorkInventoryCostFacts human={preview.inventoryCost} /> : null}
      {preview.invoiceLineCogs ? <WorkInvoiceLineCogsFacts human={preview.invoiceLineCogs} /> : null}
      {preview.manufacturingCostDifference ? <WorkManufacturingCostDifferenceFacts human={preview.manufacturingCostDifference} /> : null}
      {preview.postingAccountMapping ? <WorkPostingAccountMappingFacts human={preview.postingAccountMapping} /> : null}
      {preview.approvedSourceCatalog ? <WorkApprovedSourceCatalogFacts human={preview.approvedSourceCatalog} /> : null}
      {preview.accountingPeriodOpening || preview.accountingPeriodReopening ? <WorkAccountingPeriodFacts opening={preview.accountingPeriodOpening} reopening={preview.accountingPeriodReopening} /> : null}
      {preview.normalJournalDraft ? <WorkNormalJournalFacts human={preview.normalJournalDraft} /> : null}
      {preview.creditMovement || preview.cashExchangeBookValue ? <WorkMovementBookFacts movement={preview.creditMovement} book={preview.cashExchangeBookValue} /> : null}
      {preview.bankCreditLimit || preview.openingBalance ? <WorkNativeFinanceFacts bank={preview.bankCreditLimit} opening={preview.openingBalance} reversal={kind === 'finance.opening-balance-reversal.v1'} /> : null}
      {preview.expensePayment ? <section aria-label={T.expenseProposal}><h3>{T.expenseProposal}</h3><p>{T.expenseApprovalOnly}</p><dl className={styles.facts}>
        <dt>{T.expensePaymentId}</dt><dd>{preview.expensePayment.payment.id}</dd><dt>{T.importCompany}</dt><dd>{preview.expensePayment.payment.companyId}</dd>
        <dt>{EXPENSE.columnStatus}</dt><dd>{EXPENSE_STATUS[preview.expensePayment.payment.status]}</dd><dt>{T.version}</dt><dd>{preview.expensePayment.payment.version}</dd>
        <dt>{EXPENSE.sourceKind}</dt><dd>{EXPENSE_SOURCE[preview.expensePayment.payment.preparation.sourceKind]}</dd>
        <dt>{EXPENSE.account}</dt><dd>{preview.expensePayment.treasuryAccountLabel}</dd><dt>{T.bankAccountId}</dt><dd>{preview.expensePayment.payment.preparation.treasuryAccountId}</dd>
        <dt>{EXPENSE.expenseItem}</dt><dd>{preview.expensePayment.payment.preparation.expenseItemId}</dd>
        <dt>{EXPENSE.amount}</dt><dd>{preview.expensePayment.payment.preparation.money.amount}</dd><dt>{EXPENSE.currency}</dt><dd>{preview.expensePayment.payment.preparation.money.currencyId}</dd>
        <dt>{T.expenseProfile}</dt><dd>{preview.expensePayment.payment.preparation.profile.profileId}</dd><dt>{T.expenseProfileVersion}</dt><dd>{preview.expensePayment.payment.preparation.profile.version}</dd>
        <dt>{EXPENSE.occurredOn}</dt><dd>{preview.expensePayment.payment.preparation.occurredOn}</dd><dt>{EXPENSE.valueOn}</dt><dd>{preview.expensePayment.payment.preparation.valueOn ?? EXPENSE.noValue}</dd>
        <dt>{EXPENSE.reference}</dt><dd>{preview.expensePayment.payment.preparation.reference ?? EXPENSE.noValue}</dd><dt>{EXPENSE.description}</dt><dd>{preview.expensePayment.payment.preparation.description}</dd>
        <dt>{EXPENSE.preparedBy}</dt><dd>{preview.expensePayment.payment.preparedBy}</dd><dt>{EXPENSE.preparedAt}</dt><dd>{preview.expensePayment.payment.preparedAtUtc}</dd>
        <dt>{T.expenseRevisers}</dt><dd>{preview.expensePayment.revisers.length ? <ul>{preview.expensePayment.revisers.map(actor=><li key={actor}>{actor}</li>)}</ul> : EXPENSE.noValue}</dd>
        <dt>{EXPENSE.approvedBy}</dt><dd>{preview.expensePayment.payment.approvedBy ?? EXPENSE.noValue}</dd><dt>{EXPENSE.approvedAt}</dt><dd>{preview.expensePayment.payment.approvedAtUtc ?? EXPENSE.noValue}</dd>
        <dt>{EXPENSE.recordedBy}</dt><dd>{preview.expensePayment.payment.recordedBy ?? EXPENSE.noValue}</dd><dt>{EXPENSE.recordedAt}</dt><dd>{preview.expensePayment.payment.recordedAtUtc ?? EXPENSE.noValue}</dd>
        <dt>{T.expenseConfirmed}</dt><dd>{preview.expensePayment.payment.paymentConfirmed ? T.bankYes : T.bankNo}</dd>
        <FinanceDocumentNumberFacts number={preview.expensePayment.payment.documentNumber} kind="voucher" recorded={preview.expensePayment.payment.status==='Recorded'} />
      </dl></section> : null}
      <section aria-label={T.reference}><h3>{T.reference}</h3>{preview.references.length === 0 ? <p>{INBOX.noReferences}</p>
        : <ul>{preview.references.map((ref, i) => <li key={i}>{inboxRoleText(ref.role) ?? T.reference}: {ref.role === OPEN_ADVANCE_ROLE ? formatDecimalTextTr(ref.label) ?? ref.label : ref.label}</li>)}</ul>}</section>
      {measuredSupplierReturn && (preview.pending || frozen) ? <label>{T.supplierReturnSelectedOrderVersion}<input type="text" inputMode="numeric" autoComplete="off" disabled={frozen}
        value={displayedSupplierVersion} onChange={event => { setSupplierOrderVersion(event.target.value); setSupplierVersionBinding(currentSupplierBinding) }} /></label> : null}
      {measuredSupplierReturn && (preview.pending || frozen) ? <p>{T.supplierReturnVersionHelp}</p> : null}
      {(options !== undefined || frozen && selected.length > 0) ? <fieldset disabled={frozen}><legend>{T.reapprovalLabels}</legend><p>{T.reapprovalHelp}</p>
        {(frozen ? selected : options ?? []).map(labelId => <label key={labelId}><input type="checkbox" disabled={frozen} checked={selected.includes(labelId)}
          onChange={event => {
            setSelectionVersion(preview.sourceVersion)
            setSelectedLabels(event.target.checked ? [...selected, labelId] : selected.filter(id => id !== labelId))
          }} />{labelId}</label>)}
        <Button type="button" onClick={() => { setSelectedLabels([]); setSelectionVersion(null) }}>{T.clearLabels}</Button>
      </fieldset> : null}
      {timedTransfer ? <div><p>{overage ? T.overageRequestNumber : T.lossRequestNumber}: {lossRequest}</p>
        {frozen && frozenTransferRequest ? <p>{T.lossFrozenTime}: {frozenTransferRequest.decidedAtUtc}</p>
          : <p>{T.lossRequestedAt}: {transferRequest?.requestedAtUtc}</p>}
      </div> : null}
      {kind === 'sales.order-draft.v1' && hasCapability(shell, AI_PANEL_CAPABILITY) && hasCapability(shell, 'sales.drafts.detail')
        ? <WorkSalesSummary companyId={preview.companyId} draftId={preview.itemId} expectedVersion={preview.sourceVersion} /> : null}
      {kind === 'purchasing.order.v1' && hasCapability(shell, AI_PANEL_CAPABILITY) && hasCapability(shell, 'purchasing.orders.detail')
        ? <WorkPurchasingSummary companyId={preview.companyId} orderId={preview.itemId} expectedVersion={preview.sourceVersion} /> : null}
      {kind !== 'sales.order-draft.v1' && kind !== 'purchasing.order.v1' && !reconciledHistorical
        ? <WorkApprovalEvidenceSummary companyId={preview.companyId} kind={kind} itemId={preview.itemId} expectedVersion={preview.sourceVersion} /> : null}
      {(preview.pending || (salesRequest || salesQuoteConversion) && preview.rejectionSupported === true) && !reconciledHistorical ? <fieldset className={styles.decisionForm} disabled={frozen}>
        {salesDiscount && preview.salesDiscount ? <><p>{DISCOUNT.reasonHelp}</p>{preview.salesDiscount.lines.filter(line=>line.discountCheck?.requiresApproval===true&&line.discountCheck.approvedBy===null).map(line=><label key={line.lineId}>{DISCOUNT.lineReason(line.lineNo)}<textarea value={currentDiscountReasons[line.lineId]??''} onChange={event=>{setDiscountReasons({...currentDiscountReasons,[line.lineId]:event.target.value});setDiscountReasonBinding(currentDiscountBinding)}} /></label>)}</> : null}
        {salesPriceFloor && preview.salesPriceFloor ? <><p>{FLOOR.reasonHelp}</p>{preview.salesPriceFloor.lines.filter(line=>line.floorException!==null&&line.floorException.approvedBy===null).map(line=><label key={line.lineId}>{FLOOR.lineReason(line.lineNo)}<textarea value={currentFloorReasons[line.lineId]??''} onChange={event=>{setFloorReasons({...currentFloorReasons,[line.lineId]:event.target.value});setFloorReasonBinding(currentFloorBinding)}} /></label>)}</> : null}
        {mapping ? <p>{MAPPING.versions}</p> : null}
        {catalog ? <p>{CATALOG.versions}</p> : null}
        {normalJournal && preview.normalJournalDraft && !frozen ? <NormalJournalApprovalPeriod key={periodReadRevision} namespace={namespace!} companyId={company} accountingDate={preview.normalJournalDraft.draft.accountingDate} value={selectedJournalPeriod} disabled={frozen} reloadToken={periodReadRevision} autoSelect={false} onChange={period => {setJournalPeriod(period);setJournalPeriodVersion(preview.sourceVersion)}} /> : null}{preview.rejectionSupported === false ? <p>{manufacturingCost ? T.manufacturingCostApprovalOnly : expensePayment ? T.expenseApprovalOnly : officialImport ? T.importApprovalOnly : kind === 'logistics.dispatch-note.v1' ? T.dispatchApprovalOnly : kind === 'finance.bank-account.v1' ? T.bankApprovalOnly : kind === 'logistics.weighing-difference.v1' ? T.weighingApprovalOnly : kind === 'logistics.plan-excess.v1' ? T.planExcessApprovalOnly : kind === 'manufacturing.plan.v1' ? T.manufacturingReapprovalOnly : kind === 'purchasing.incoming-invoice-variance.v1' ? T.varianceApprovalOnly : T.approvalOnly}</p> : null}
        {identityAccessGrant ? <><label>{ACCESS_GRANT.reasonCode}<input value={lossReason} maxLength={64} onChange={event => setReason(event.target.value)}/></label><p>{ACCESS_GRANT.reasonCodeHelp}</p></> : preview.rejectionSupported !== false || preview.approvalReasonRequired ? <label>{salesRemainderChange ? REMAINDER.optionalReason : customerReturn ? CUSTOMER_RETURN.note : organizationCompanyTaxId || counterparty ? T.optionalNote : kind === 'manufacturing.plan.v1' ? T.manufacturingRejectReason : T.reason}<textarea value={lossReason} maxLength={customerReturn||salesCustomerReturn?undefined:reasonLimit} onBlur={()=>{if(salesContractDiscount)setReason(canonicalContractReason)}} onChange={event => {setReason(event.target.value);if(salesContractDiscount)setContractReasonBinding(currentContractBinding);if(salesRemainderChange)setRemainderReasonBinding(currentRemainderBinding);if(salesRiskException)setRiskReasonBinding(currentRiskBinding);if(salesOverDeliveryRequest)setOverDeliveryReasonBinding(currentOverDeliveryBinding)}} /></label> : null}
        {salesContractDiscount ? <><p>{CONTRACT_DISCOUNT.canonicalReason}</p><p aria-label={CONTRACT_DISCOUNT.preparedReason} style={{whiteSpace:'pre-wrap'}}>{canonicalContractReason}</p></> : null}
        {packageStandard ? <><label>{T.packageEffectiveFrom}<input type="date" value={displayedPackageDate}
          onChange={event => { setPackageDate(event.target.value); setPackageDateVersion(preview.sourceVersion) }} /></label><p>{T.packageDecisionHelp}</p></> : null}
        {kind === 'inventory.stock-count.v1' || stockScrap ? <p>{T.countReasonHelp}</p> : null}
        {salesCustomerReturn ? <p>{SALES_RETURN.optionalReason}</p> : null}
        {kind === 'purchasing.service-order.v1' || kind === 'purchasing.incoming-invoice-variance.v1' ? <p>{T.approvalReasonRequired(reasonLimit)}</p> : null}
        {kind === 'manufacturing.plan.v1' && preview.rejectionSupported ? <p>{T.manufacturingRejectHelp}</p> : null}
        {kind === 'purchasing.request.v1' || kind === 'purchasing.order.v1' || isPurchaseOrderLineWorkKind(kind) || kind === CASH_RECEIPT_WORK_KIND || kind === EXPENSE_CLAIM_WORK_KIND || kind === RECORDED_EXPENSE_PAYMENT_WORK_KIND || kind === CASH_TRANSFER_WORK_KIND || supplierReturn ? <p>{T.rejectionReasonRequired(reasonLimit)}</p> : null}
        {kind === CASH_RECEIPT_WORK_KIND ? <p>{T.cashReceiptRejectionDay}</p> : null}
        {kind === RECORDED_EXPENSE_PAYMENT_WORK_KIND ? <p>{preview.references.some(ref => ref.role === 'bank-account') ? T.recordedExpensePaymentRejectionDayBank : T.recordedExpensePaymentRejectionDay}</p> : null}
        {kind === CASH_TRANSFER_WORK_KIND ? <p>{T.cashTransferRejectionDay}</p> : null}
        {counterparty ? <p>{T.optionalNoteHelp}</p> : null}
        {customerReturn?<><p>{T.customerReturnNoteHelp}</p>{preview.approvalSupported===false?<p role="status">{T.customerReturnPieceUnavailable}</p>:null}</>:null}
        {timedTransfer ? <><label>{T.lossDecisionTime}<input type="datetime-local" step="1" disabled={frozen} value={decisionTime} onChange={event => { setDecisionTime(event.target.value); setLossTimeBinding(currentLossBinding) }} /></label><p>{overage ? T.overageReasonHelp : T.lossReason}</p></> : null}
        {batch ? <p>{T.batchReason(reasonLimit)}</p> : null}
        {/* E-35: the cash receipt purpose offers no delegation lease (the server answers 503), so no delegation is offered. */}
        {kind === CASH_RECEIPT_WORK_KIND || kind === EXPENSE_CLAIM_WORK_KIND ? null : <label><input type="checkbox" checked={useDelegation} onChange={event => { setUseDelegation(event.target.checked); setDelegationId('') }} />{T.delegation}</label>}
        {useDelegation ? <><label>{T.delegationChoice}<select value={delegationId} onChange={event => setDelegationId(event.target.value)}><option value="">{T.choose}</option>
          {candidates.map(row => <option key={row.id} value={row.id}>{delegationPersonLabel(people,row.delegatorUserId)} · {new Date(row.startsAtUtc).toLocaleString('tr-TR')} – {new Date(row.endsAtUtc).toLocaleString('tr-TR')} · {row.reason}</option>)}</select></label>
          {delegations.isPending ? <StateBlock state={{kind:'initial-loading'}} subject={T.delegationChoice} />
            : delegations.error instanceof DelegationReadFailure ? <StateBlock state={classifyOutcome(delegations.error.outcome) as RemoteViewState<unknown>} subject={T.delegationChoice}
              onRetry={() => void (pages.length === 0 ? delegations.refetch() : delegations.fetchNextPage())} />
            : candidates.length === 0 ? <p>{delegations.hasNextPage ? T.delegationNoMatchesYet : T.delegationEmpty}</p> : null}
          {delegations.hasNextPage ? <><p>{T.delegationMoreAvailable}</p><Button type="button" disabled={delegations.isFetchingNextPage}
            onClick={() => void delegations.fetchNextPage()}>{T.delegationMore}</Button></> : null}</> : null}
        <div className={styles.actions}><Button type="button" disabled={invalidContractVersion || invalidRiskVersion || invalidRemainderVersion || invalidOverDeliveryVersion || invalidDiscountCommand || invalidFloorCommand || invalidQuoteApprovalVersion || invalidAccessGrantVersion || invalidSalesRequestVersion || invalidSourceVoucherDecision || invalidInventoryCostCancellationVersion || invalidInventoryCostVersion || invalidManufacturingCostVersion || invalidMappingVersions || invalidCatalogVersions || invalidJournalReversalVersion || invalidJournalPeriod || invalidPackageDate || preview.approvalSupported===false || invalidLossTime || selectionInvalid || invalidSupplierVersion || useDelegation && !delegationId || invalidReason(true)} onClick={() => void submit(true)}>{T.approve}</Button>
          {customerReturn && preview.logisticsCustomerReturn ? <Link to={`/lojistik/yukleme-talimatlari/${preview.logisticsCustomerReturn.loadingInstructionId}`}>{T.customerReturnRejectOnScreen}</Link>
          : preview.rejectionSupported !== false ? <Button type="button" variant="secondary" disabled={invalidContractVersion || invalidRiskVersion || invalidRemainderVersion || invalidOverDeliveryVersion || invalidQuoteRejectionVersion || invalidAccessGrantVersion || invalidSalesRequestVersion || invalidLossTime || useDelegation && !delegationId || invalidReason(false)} onClick={() => void submit(false)}>{T.reject}</Button> : null}</div></fieldset> : <p>{reconciledHistorical ? T.priorDecisionResolved : T.closed}</p>}
    </>}
    {attempt.status.kind === 'unknown' ? <div role="alert"><p>{T.unknown}</p><Button type="button" onClick={() => void retry()}>{T.retry}</Button></div> : null}
    {attempt.status.kind === 'refused' ? <p role="alert">{attempt.status.code === WORK_DECISION_SAME_ACTOR ? T.sameActor : attempt.status.detail ?? `${T.refused} (${attempt.status.status})`}</p> : null}
    {attempt.status.kind === 'refused' && kind === EXPENSE_CLAIM_WORK_KIND && expenseClaimRefusalHint(attempt.status.status) !== null
      ? <p>{expenseClaimRefusalHint(attempt.status.status)}</p> : null}
    {attempt.status.kind === 'applied' ? <p role="status">{T.done}</p> : null}
  </section>
}
