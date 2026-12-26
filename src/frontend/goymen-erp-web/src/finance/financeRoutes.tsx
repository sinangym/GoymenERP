/**
 * The Finance route table, owned by the Finance lane, for the shell router's single writer to
 * spread in — never written into `src/shell/**` from here (SHARED_MOUNT_HANDOFF.md).
 *
 * Each route is behind the shared `CapabilityRoute` gate with the backend provider's id, and inside
 * `FinancePortProvider` with the HTTP adapter. The declarations are PUBLISHED since FIN-UI-1c (after
 * the FIN-01 browser acceptance); a route still opens only for an actor holding its own Finance
 * permission, and otherwise closes onto the neutral not-found block and calls nothing.
 */

import { useState, type ReactNode } from 'react'
import { useNavigate, useParams, useSearchParams, type RouteObject } from 'react-router'
import { CapabilityRoute } from '../shell/CapabilityRoute'
import { CAPABILITY, type CapabilityId } from '../shell/capabilities'
import { StateBlock } from '../shell/StateBlock'
import { useShellState } from '../shell/shellContext'
import { hasCapability } from '../shell/shellState'
import { BankAccountProposePage } from './BankAccountProposePage'
import { BankAccountsPage } from './BankAccountsPage'
import {
  FINANCE_CAPABILITY,
  FINANCE_ROUTE,
  manualBankPaymentDetailPath,
  type FinanceCapabilityId,
} from './capabilities'
import { isBoundUuid, isPositiveInt64Text } from './contract'
import { FinancePortProvider } from './financePort'
import { createHttpFinancePort } from './httpPort'
import { ReceiptDetailPage, ReceiptDraftPage, ReceiptListPage } from './ReceiptPages'
import { ReversalApprovalsPage } from './ReversalApprovalsPage'
import { OfficialInvoiceImportApprovalsPage } from './OfficialInvoiceImportApprovalsPage'
import { OfficialInvoiceImportUploadPage } from './OfficialInvoiceImportUploadPage'
import { OfficialInvoiceImportPanel, type OfficialInvoiceImportSourceSelection } from './OfficialInvoiceImportPanel'
import { useOfficialInvoiceApprovalTransport } from './officialInvoiceImportApprovalClient'
import {
  OFFICIAL_INVOICE_IMPORT_APPROVALS_ROUTE,
  OFFICIAL_INVOICE_IMPORT_UPLOAD_ROUTE,
} from './officialInvoiceImportRoutes'
import { ManualBankPaymentStartPage, type ManualBankPaymentEntryContext } from './ManualBankPaymentStartPage'
import { CustomerInstrumentPortfolioPage } from './CustomerInstrumentPortfolioPage'
import { GivenInstrumentsPage } from './GivenInstrumentsPage'
import { PartyLedgerWorkspacePage } from './PartyLedgerWorkspacePage'
import { PartyBalanceTransferPage } from './PartyBalanceTransferPage'
import { ExpenseClaimPage } from './ExpenseClaimPage'
import { EmployeeAdvancePage } from './EmployeeAdvancePage'
import { BankStatementPage } from './BankStatementPage'
import { WORKSPACE_NEEDS_COMPANY, WORKSPACE_TITLE_ACCOUNTING, WORKSPACE_TITLE_CARI } from './partyLedgerText'
import { AllocationPage } from './AllocationPages'
import { OpenItemDetailPage, OpenItemListPage } from './OpenItemReadPage'
import { ExpensePaymentPage } from './ExpensePaymentPage'
import { CreditLimitPage } from './CreditLimitPage'
import { CreditAccountsPage } from './CreditAccountsPage'
import { OfficialSalesInvoicesPage } from './OfficialSalesInvoicesPage'
import { CollateralPage } from './CollateralPage'
import { OpeningBalancePage } from './OpeningBalancePage'
import { CashAccountsPage } from './CashAccountsPage'
import { TreasuryDeskPage } from './TreasuryDeskPage'
import { DbsPage } from './DbsPage'
import { SupplierAdvancesPage } from './SupplierAdvancesPage'
import { CompanyCardsPage } from './CompanyCardsPage'
import { EXPENSE_PAYMENT_TEXT } from './expensePaymentText'
import { CashTransferPage } from './CashTransferPage'
import { CashExchangeBookValuePage } from './CashExchangeBookValuePage'
import { BOOK_VALUE_TEXT } from './cashExchangeBookValueText'
import { CASH_TRANSFER_TEXT } from './cashTransferText'
import {
  ManualBankPaymentCreatePage,
  ManualBankPaymentDetailPage,
  ManualBankPaymentListPage,
} from './ManualBankPaymentPages'

const port = createHttpFinancePort()

/**
 * `CapabilityRoute` types its prop as the shell's `CapabilityId` union, which holds the Finance ids
 * only once the shell owner adds them. The cast widens a compile-time union only: `hasCapability`
 * compares plain strings against the server's list, so an unpublished id still fails closed.
 */
function gate(capability: FinanceCapabilityId, children: ReactNode) {
  return (
    <CapabilityRoute capability={capability as unknown as CapabilityId}>
      <FinancePortProvider port={port}>{children}</FinancePortProvider>
    </CapabilityRoute>
  )
}

function usePaymentContext() {
  const context = useShellState().activeContext
  if (context?.scopeMode !== 'single' || context.companyId === null) return null
  return { ...context, companyId: context.companyId }
}

/**
 * B-05: the party-ledger workspace on one of its two routes; it needs a single active company. M-03's open-account
 * panels (`openAccounts`) are Muhasebe > Cari Hesaplar's.
 */
function PartyLedgerWorkspaceRoute({ base, title, openAccounts = false }: {
  readonly base: string
  readonly title: string
  readonly openAccounts?: boolean
}) {
  const context = usePaymentContext()
  return context === null
    ? <StateBlock state={{ kind: 'not-found' }} subject={WORKSPACE_NEEDS_COMPANY} />
    : <PartyLedgerWorkspacePage companyId={context.companyId} base={base} title={title} openAccounts={openAccounts} />
}

/** F-25 (FNS-D25): the expense-payment workspace; it needs a single active company. Each control has its own gate. */
function ExpensePaymentRoute() {
  const context = usePaymentContext()
  const shell = useShellState()
  if (context === null) return <StateBlock state={{ kind: 'not-found' }} subject={EXPENSE_PAYMENT_TEXT.subject} />
  return <ExpensePaymentPage companyId={context.companyId} actorId={context.userId}
    canDraft={hasCapability(shell, FINANCE_CAPABILITY.expensePaymentsDraft)}
    canApprove={hasCapability(shell, FINANCE_CAPABILITY.expensePaymentsApprove)}
    canRecord={hasCapability(shell, FINANCE_CAPABILITY.expensePaymentsRecord)} />
}

/** F-32 (FNS-D24): transfers and currency exchanges; it needs a single active company. The commit has its own gate. */
function CashTransferRoute() {
  const context = usePaymentContext()
  const shell = useShellState()
  if (context === null) return <StateBlock state={{ kind: 'not-found' }} subject={CASH_TRANSFER_TEXT.subject} />
  return <CashTransferPage companyId={context.companyId} actorId={context.userId}
    canCommit={hasCapability(shell, FINANCE_CAPABILITY.cashTransfersCommit)} />
}

function CashExchangeBookValueRoute() {
  const context = usePaymentContext()
  const shell = useShellState()
  if (context === null) return <StateBlock state={{ kind: 'not-found' }} subject={BOOK_VALUE_TEXT.subject} />
  return <CashExchangeBookValuePage companyId={context.companyId} actorId={context.userId}
    canPrepare={hasCapability(shell, FINANCE_CAPABILITY.exchangeBookValuesPrepare)}
    canApprove={hasCapability(shell, FINANCE_CAPABILITY.exchangeBookValuesApprove)} />
}

/**
 * F-018 L1 (FNS-D27 / FNS-D27a; one step, FNS-D56 / FNS-D57(3)): the credit-limit list. Proposing and deciding are controls of it, each behind its own capability;
 * the screen itself refuses to work without a single active company and the server checks every command anyway.
 */
function CreditLimitRoute() {
  const shell = useShellState()
  return <CreditLimitPage canPropose={hasCapability(shell, FINANCE_CAPABILITY.creditLimitsPropose)}
    canApprove={hasCapability(shell, FINANCE_CAPABILITY.creditLimitsApprove)} />
}

/**
 * F-018 L2 (FNS-D57 / FNS-D31 / FNS-D58): an account's received collaterals. Recording, changing and releasing are one
 * control behind `finance.collaterals.record` (one step, no approval); the server checks every command anyway.
 */
function CollateralRoute() {
  const shell = useShellState()
  return <CollateralPage canRecord={hasCapability(shell, FINANCE_CAPABILITY.collateralsRecord)} />
}

/**
 * FIN-S9 (FNS-D23): opening balances while the Settings opening period is open. Proposing and deciding are controls; the
 * server checks every command and refuses a proposer's own decision anyway.
 */
function OpeningBalanceRoute() {
  const shell = useShellState()
  return <OpeningBalancePage
    canPropose={hasCapability(shell, FINANCE_CAPABILITY.openingBalancesPropose)}
    canApprove={hasCapability(shell, FINANCE_CAPABILITY.openingBalancesApprove)} />
}

/**
 * E-18 (API-30): the cash account master. The three proposals are controls; the decisions stay in the Work inbox, whose
 * link is offered only where its decision capability would open it. The server checks every command anyway.
 */
function CashAccountsRoute() {
  const shell = useShellState()
  return <CashAccountsPage
    canPropose={hasCapability(shell, FINANCE_CAPABILITY.cashAccountsPropose)}
    canProposePassivation={hasCapability(shell, FINANCE_CAPABILITY.cashAccountsPassivationPropose)}
    canProposeReactivation={hasCapability(shell, FINANCE_CAPABILITY.cashAccountsReactivationPropose)}
    canDecideOpening={hasCapability(shell, CAPABILITY.financeCashAccountWorkDecision)}
    canDecidePassivation={hasCapability(shell, CAPABILITY.financeCashAccountPassivationWorkDecision)}
    canDecideReactivation={hasCapability(shell, CAPABILITY.financeCashAccountReactivationWorkDecision)} />
}

/** H-2 (FNS-D204): the treasury desk; each account list is read only under its own list capability. */
function TreasuryDeskRoute() {
  const shell = useShellState()
  return <TreasuryDeskPage
    canReadBankAccounts={hasCapability(shell, FINANCE_CAPABILITY.bankAccountsList)}
    canReadCashAccounts={hasCapability(shell, FINANCE_CAPABILITY.cashAccountsList)}
    canReadCurrencyCandidates={hasCapability(shell, FINANCE_CAPABILITY.cashAccountsPropose)} />
}

function ManualBankPaymentListRoute() {
  const context = usePaymentContext()
  const shell = useShellState()
  const navigate = useNavigate()
  return context === null
    ? <StateBlock state={{ kind: 'not-found' }} subject="giden ödeme listesi" />
    : <ManualBankPaymentListPage companyId={context.companyId}
        onCreate={hasCapability(shell, FINANCE_CAPABILITY.manualBankPaymentsCreate)
          ? () => navigate(FINANCE_ROUTE.manualBankPaymentsCreate)
          : undefined}
        onOpen={(paymentId) => navigate(manualBankPaymentDetailPath(paymentId))} />
}

function ManualBankPaymentCreateRoute() {
  const context = usePaymentContext()
  const navigate = useNavigate()
  const [query] = useSearchParams()
  const one = (name: string) => query.getAll(name).length === 1 ? query.get(name) : null
  const partyId = one('partyId')
  const companyAccountId = one('companyAccountId')
  const treasuryAccountId = one('treasuryAccountId')
  const currencyId = one('currencyId')
  const profileId = one('profileId')
  const profileVersion = one('profileVersion')
  // E-35: only a cash payment names its book in the entry query; a bank entry query is unchanged.
  const treasuryKind = one('treasuryKind')
  if (context === null) {
    return <StateBlock state={{ kind: 'not-found' }} subject="giden ödeme başlangıç bağlamı" />
  }
  const names = ['partyId', 'companyAccountId', 'treasuryAccountId', 'currencyId', 'profileId', 'profileVersion', 'treasuryKind']
  const hasEntryQuery = names.some((name) => query.has(name))
  // The Cari card opens the start page for one account (`manualBankPaymentStartPath`): only the party pair is named.
  const partyOnly = names.slice(2).every((name) => !query.has(name)) && query.has('partyId') && query.has('companyAccountId')
  if (!hasEntryQuery || partyOnly) {
    if (partyOnly && (!isBoundUuid(partyId) || !isBoundUuid(companyAccountId))) {
      return <StateBlock state={{ kind: 'not-found' }} subject="giden ödeme başlangıç bağlamı" />
    }
    const continueWith = (entry: ManualBankPaymentEntryContext) => {
      const params = new URLSearchParams({
        partyId: entry.partyId,
        companyAccountId: entry.companyAccountId,
        treasuryAccountId: entry.treasuryAccountId,
        currencyId: entry.currencyId,
        profileId: entry.profileId,
        profileVersion: entry.profileVersion,
        ...(entry.treasuryKind === 'Cash' ? { treasuryKind: 'Cash' } : {}),
      })
      navigate(`${FINANCE_ROUTE.manualBankPaymentsCreate}?${params.toString()}`)
    }
    return <ManualBankPaymentStartPage key={query.toString()} companyId={context.companyId} onContinue={continueWith}
      initialParty={partyOnly && isBoundUuid(partyId) && isBoundUuid(companyAccountId) ? { partyId, companyAccountId } : null} />
  }
  if (!isBoundUuid(partyId) || !isBoundUuid(companyAccountId)
    || !isBoundUuid(treasuryAccountId) || !isBoundUuid(currencyId) || !isBoundUuid(profileId)
    || !isPositiveInt64Text(profileVersion) || (query.has('treasuryKind') && treasuryKind !== 'Cash')) {
    return <StateBlock state={{ kind: 'not-found' }} subject="giden ödeme başlangıç bağlamı" />
  }
  return <ManualBankPaymentCreatePage companyId={context.companyId}
    entry={{ partyId, companyAccountId, treasuryAccountId, currencyId,
      profile: { profileId, version: profileVersion }, ...(treasuryKind === 'Cash' ? { treasuryKind: 'Cash' as const } : {}) }}
    onOpen={(paymentId) => navigate(manualBankPaymentDetailPath(paymentId))} />
}

function ManualBankPaymentDetailRoute() {
  const shell = useShellState()
  const context = usePaymentContext()
  const navigate = useNavigate()
  const { paymentId } = useParams<{ paymentId: string }>()
  if (context === null || !isBoundUuid(paymentId)) {
    return <StateBlock state={{ kind: 'not-found' }} subject="giden ödeme" />
  }
  return <ManualBankPaymentDetailPage companyId={context.companyId} actorId={context.userId}
    paymentId={paymentId}
    canEdit={hasCapability(shell, FINANCE_CAPABILITY.manualBankPaymentsCreate)}
    canApprove={hasCapability(shell, FINANCE_CAPABILITY.manualBankPaymentsApprove)}
    canRecord={hasCapability(shell, FINANCE_CAPABILITY.manualBankPaymentsRecord)}
    canReversePropose={hasCapability(shell, FINANCE_CAPABILITY.manualBankPaymentsReversePropose)}
    canReverseApprove={hasCapability(shell, FINANCE_CAPABILITY.manualBankPaymentsReverseApprove)}
    canReadAllocations={hasCapability(shell, FINANCE_CAPABILITY.allocationsList)}
    canWriteAllocations={hasCapability(shell, FINANCE_CAPABILITY.allocationsWrite)}
    onOpen={(id) => navigate(manualBankPaymentDetailPath(id))} />
}

function OfficialInvoiceImportApprovalsRoute() {
  const transport = useOfficialInvoiceApprovalTransport()
  const [source, setSource] = useState<OfficialInvoiceImportSourceSelection | null>(null)
  return transport === null
    ? <StateBlock state={{ kind: 'not-found' }} subject="resmi fatura aktarım onayları" />
    : source === null
      ? <OfficialInvoiceImportApprovalsPage client={transport.client} context={transport.context}
          onApprovedSource={(batch) => setSource({
            batchId: batch.batchId,
            batchVersion: batch.batchVersion,
            displayName: `Resmî fatura ${batch.batchId}`,
          })} />
      : <OfficialInvoiceImportPanel source={source} client={transport.applicationClient}
          attemptContext={transport.context} />
}

function PartyBalanceTransferRoute() {
  const shell = useShellState()
  return <PartyBalanceTransferPage canRecord={hasCapability(shell, FINANCE_CAPABILITY.partyBalanceTransfers)} />
}

export const financeRoutes: RouteObject[] = [
  { path: FINANCE_ROUTE.partyBalanceTransfers.slice(1), element: gate(FINANCE_CAPABILITY.partyBalanceTransfers, <PartyBalanceTransferRoute />) },
  { path: FINANCE_ROUTE.expenseClaimsOwn.slice(1), element: gate(FINANCE_CAPABILITY.expenseClaimsOwn, <ExpenseClaimPage mode="own" />) },
  { path: FINANCE_ROUTE.expenseClaims.slice(1), element: gate(FINANCE_CAPABILITY.expenseClaims, <ExpenseClaimPage mode="manage" />) },
  // İP-15 3b-2: one page; the menu's address opens for any of its three capabilities, each direct address for its own.
  {
    path: FINANCE_ROUTE.employeeAdvances.slice(1),
    element: (
      <CapabilityRoute capability={[FINANCE_CAPABILITY.employeeAdvances, FINANCE_CAPABILITY.employeeAdvanceApproval,
        FINANCE_CAPABILITY.employeeAdvancePaymentApproval]}>
        <FinancePortProvider port={port}><EmployeeAdvancePage /></FinancePortProvider>
      </CapabilityRoute>
    ),
  },
  { path: FINANCE_ROUTE.employeeAdvanceApproval.slice(1), element: gate(FINANCE_CAPABILITY.employeeAdvanceApproval, <EmployeeAdvancePage />) },
  {
    path: FINANCE_ROUTE.employeeAdvancePaymentApproval.slice(1),
    element: gate(FINANCE_CAPABILITY.employeeAdvancePaymentApproval, <EmployeeAdvancePage />),
  },
  { path: FINANCE_ROUTE.bankStatements.slice(1), element: gate(FINANCE_CAPABILITY.bankStatements, <BankStatementPage />) },
  { path: FINANCE_ROUTE.creditsWorkspace.slice(1), element: gate(FINANCE_CAPABILITY.creditsWorkspace, <CreditAccountsPage />) },
  { path: FINANCE_ROUTE.officialInvoicesRecord.slice(1), element: gate(FINANCE_CAPABILITY.officialInvoicesRecord, <OfficialSalesInvoicesPage />) },
  { path: FINANCE_ROUTE.officialInvoicesApprove.slice(1), element: gate(FINANCE_CAPABILITY.officialInvoicesApprove, <OfficialSalesInvoicesPage />) },
  {
    path: FINANCE_ROUTE.customerInstrumentsList.slice(1),
    element: gate(FINANCE_CAPABILITY.customerInstrumentsList, <CustomerInstrumentPortfolioPage />),
  },
  {
    path: FINANCE_ROUTE.givenInstrumentsList.slice(1),
    element: gate(FINANCE_CAPABILITY.givenInstrumentsList, <GivenInstrumentsPage />),
  },
  { path: FINANCE_ROUTE.receiptsList.slice(1), element: gate(FINANCE_CAPABILITY.receiptsList, <ReceiptListPage />) },
  {
    path: OFFICIAL_INVOICE_IMPORT_UPLOAD_ROUTE.slice(1),
    element: gate(FINANCE_CAPABILITY.officialInvoiceImportUpload, <OfficialInvoiceImportUploadPage />),
  },
  {
    path: OFFICIAL_INVOICE_IMPORT_APPROVALS_ROUTE.slice(1),
    element: gate(FINANCE_CAPABILITY.officialInvoiceImportApprove, <OfficialInvoiceImportApprovalsRoute />),
  },
  // Static `yeni` before `:sourceId`, so it is never read as a source id.
  { path: FINANCE_ROUTE.receiptsDraft.slice(1), element: gate(FINANCE_CAPABILITY.receiptsDraft, <ReceiptDraftPage />) },
  { path: FINANCE_ROUTE.receiptsDetail.slice(1), element: gate(FINANCE_CAPABILITY.receiptsDetail, <ReceiptDetailPage />) },
  {
    path: FINANCE_ROUTE.reversalApprovals.slice(1),
    element: gate(FINANCE_CAPABILITY.receiptsReverseApprove, <ReversalApprovalsPage />),
  },
  { path: FINANCE_ROUTE.bankAccountsList.slice(1), element: gate(FINANCE_CAPABILITY.bankAccountsList, <BankAccountsPage />) },
  {
    path: FINANCE_ROUTE.bankAccountsPropose.slice(1),
    element: gate(FINANCE_CAPABILITY.bankAccountsPropose, <BankAccountProposePage />),
  },
  {
    path: FINANCE_ROUTE.manualBankPaymentsList.slice(1),
    element: gate(FINANCE_CAPABILITY.manualBankPaymentsList, <ManualBankPaymentListRoute />),
  },
  // Static create before the parameter route: `yeni` is never a payment id.
  {
    path: FINANCE_ROUTE.manualBankPaymentsCreate.slice(1),
    element: gate(FINANCE_CAPABILITY.manualBankPaymentsCreate, <ManualBankPaymentCreateRoute />),
  },
  {
    path: FINANCE_ROUTE.manualBankPaymentsDetail.slice(1),
    element: gate(FINANCE_CAPABILITY.manualBankPaymentsDetail, <ManualBankPaymentDetailRoute />),
  },
  {
    path: FINANCE_ROUTE.allocationsList.slice(1),
    element: gate(FINANCE_CAPABILITY.allocationsList, <AllocationPage />),
  },
  {
    path: FINANCE_ROUTE.expensePayments.slice(1),
    element: gate(FINANCE_CAPABILITY.expensePaymentsWorkspace, <ExpensePaymentRoute />),
  },
  {
    path: FINANCE_ROUTE.cashTransfers.slice(1),
    element: gate(FINANCE_CAPABILITY.cashTransfersWorkspace, <CashTransferRoute />),
  },
  {
    path: FINANCE_ROUTE.exchangeBookValuesPrepare.slice(1),
    element: gate(FINANCE_CAPABILITY.exchangeBookValuesPrepare, <CashExchangeBookValueRoute />),
  },
  {
    path: FINANCE_ROUTE.exchangeBookValuesApprove.slice(1),
    element: gate(FINANCE_CAPABILITY.exchangeBookValuesApprove, <CashExchangeBookValueRoute />),
  },
  {
    path: FINANCE_ROUTE.creditLimitsList.slice(1),
    element: gate(FINANCE_CAPABILITY.creditLimitsList, <CreditLimitRoute />),
  },
  {
    path: FINANCE_ROUTE.collateralsList.slice(1),
    element: gate(FINANCE_CAPABILITY.collateralsList, <CollateralRoute />),
  },
  {
    path: FINANCE_ROUTE.openingBalancesList.slice(1),
    element: gate(FINANCE_CAPABILITY.openingBalancesList, <OpeningBalanceRoute />),
  },
  {
    path: FINANCE_ROUTE.cashAccountsList.slice(1),
    element: gate(FINANCE_CAPABILITY.cashAccountsList, <CashAccountsRoute />),
  },
  {
    path: FINANCE_ROUTE.treasuryDesk.slice(1),
    element: gate(FINANCE_CAPABILITY.treasuryDesk, <TreasuryDeskRoute />),
  },
  /** DBS-2 (FNS-D201): the DBS workspace; propose and approve are controls the page reads from the shell. */
  { path: FINANCE_ROUTE.dbsWorkspace.slice(1), element: gate(FINANCE_CAPABILITY.dbsWorkspace, <DbsPage />) },
  { path: FINANCE_ROUTE.supplierAdvancesWorkspace.slice(1), element: gate(FINANCE_CAPABILITY.supplierAdvancesWorkspace, <SupplierAdvancesPage />) },
  /** KK-2 (FNS-D201): the company card workspace; propose, approve and record are controls the page reads from the shell. */
  { path: FINANCE_ROUTE.companyCardsWorkspace.slice(1), element: gate(FINANCE_CAPABILITY.companyCardsWorkspace, <CompanyCardsPage />) },
  { path: FINANCE_ROUTE.openItemsList.slice(1), element: gate(FINANCE_CAPABILITY.openItemsList, <OpenItemListPage />) },
  {
    path: FINANCE_ROUTE.openItemsDetail.slice(1),
    element: gate(FINANCE_CAPABILITY.openItemsDetail, <OpenItemDetailPage />),
  },
  // B-05 (KLN-D3): the party ledger from Muhasebe (M-03) and from Cari (C-04), both under finance.party-ledger.read.
  {
    path: FINANCE_ROUTE.partyLedgerAccounting.slice(1),
    element: gate(FINANCE_CAPABILITY.partyLedgerAccounting,
      <PartyLedgerWorkspaceRoute base={FINANCE_ROUTE.partyLedgerAccounting} title={WORKSPACE_TITLE_ACCOUNTING}
        openAccounts />),
  },
  {
    path: FINANCE_ROUTE.partyLedgerCari.slice(1),
    element: gate(FINANCE_CAPABILITY.partyLedgerCari,
      <PartyLedgerWorkspaceRoute base={FINANCE_ROUTE.partyLedgerCari} title={WORKSPACE_TITLE_CARI} />),
  },
]
