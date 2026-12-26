/**
 * The Finance transport PORT the screens talk to.
 *
 * Why a port and not `fetch` calls: #258 publishes body shapes and module service ports
 * (`IManualReceiptService`, `IFinanceBankAccountReader`) but NO HTTP routes, methods,
 * status mapping or idempotency/replay headers. Writing URLs here would be inventing an
 * API. The screens therefore depend on this interface; the HTTP adapter is written once
 * the Backend publishes the mapping, and nothing above it changes.
 *
 * Contract of every method:
 *  - resolve `{ kind: 'body', body }` when a response body ARRIVED (decoded by the caller
 *    with ./contract.ts — an undecodable body is still "no trustworthy answer");
 *  - resolve `{ kind: 'no-reply' }` (or reject) when nothing trustworthy came back —
 *    network loss, timeout, aborted delivery. For a command that is an UNKNOWN outcome;
 *  - `scope.companyId` is the verified shell company the adapter binds the call to. It is
 *    never put into a request body (company is server-bound, #258 README).
 */

import type {
  BankAccountApprovalBody,
  BankAccountCodeBody,
  BankAccountIbanChangeBody,
  BankAccountProposeRequest,
} from './bankAccountContract'
import type {
  ApproveReversalRequest,
  DraftSaveRequest,
  ProposeReversalRequest,
  RecordRequest,
  RejectReversalRequest,
  ReverseRequest,
} from './contract'
import type {
  CreateCustomerInstrumentAllocationRequest,
  CustomerInstrumentBulkSettleRequest,
  CustomerInstrumentCollectRequest,
  CustomerInstrumentEndorseRequest,
  CustomerInstrumentOverdueEndorsementRequest,
  ReleaseCustomerInstrumentAllocationRequest,
  CustomerInstrumentReceiveRequest,
  CustomerInstrumentRiskRequest,
  CustomerInstrumentStatusChangeRequest,
} from './customerInstrumentContract'
import type {
  GivenInstrumentIssueRequest,
  GivenInstrumentPayRequest,
  GivenInstrumentStatusChangeRequest,
} from './givenInstrumentContract'
import type { DraftContextRequest } from './draftContext'
import type {
  ApprovePaymentReversalRequest,
  ProposePaymentReversalRequest,
  RejectPaymentReversalRequest,
} from './paymentReversalContract'
import type { PartyBalanceRequest, PartyLedgerRequest } from './partyLedgerContract'
import type { HttpReadReply } from './http'
import type {
  ApproveManualBankPaymentRequest,
  ManualBankPaymentDraftSaveRequest,
  RecordManualBankPaymentRequest,
  CancelManualBankPaymentRequest,
  RejectManualBankPaymentRequest,
} from './manualBankPaymentContract'

export type PortReply = { readonly kind: 'body'; readonly body: unknown } | { readonly kind: 'no-reply' }

export interface FinanceScope {
  readonly companyId: string
}

export interface FinanceReceiptPort {
  listManualBankPayments(
    scope: FinanceScope,
    request: { readonly cursor: string | null },
    signal: AbortSignal,
  ): Promise<PortReply>
  manualBankPaymentDetail(scope: FinanceScope, paymentId: string, signal: AbortSignal): Promise<PortReply>
  saveManualBankPaymentDraft(
    scope: FinanceScope,
    idempotencyKey: string,
    request: ManualBankPaymentDraftSaveRequest,
  ): Promise<PortReply>
  approveManualBankPayment(
    scope: FinanceScope,
    idempotencyKey: string,
    request: ApproveManualBankPaymentRequest,
  ): Promise<PortReply>
  recordManualBankPayment(
    scope: FinanceScope,
    idempotencyKey: string,
    request: RecordManualBankPaymentRequest,
  ): Promise<PortReply>
  /** Refund cancel/reject slice: `POST /finance/manual-bank-payments/{paymentId}/cancellation` (preparer). */
  cancelManualBankPayment?(
    scope: FinanceScope,
    idempotencyKey: string,
    request: CancelManualBankPaymentRequest,
  ): Promise<PortReply>
  /** Refund cancel/reject slice: `POST /finance/manual-bank-payments/{paymentId}/rejection` (another person, reason required). */
  rejectManualBankPayment?(
    scope: FinanceScope,
    idempotencyKey: string,
    request: RejectManualBankPaymentRequest,
  ): Promise<PortReply>
  /** API-23: `POST /finance/manual-bank-payments/{paymentId}/reversal-proposals` → `PaymentReversalProposalCommandResult`. */
  proposePaymentReversal(scope: FinanceScope, idempotencyKey: string, request: ProposePaymentReversalRequest): Promise<PortReply>
  /** API-23: approval by another person creates the counter money event (never the original payment changed). */
  approvePaymentReversal(scope: FinanceScope, idempotencyKey: string, request: ApprovePaymentReversalRequest): Promise<PortReply>
  rejectPaymentReversal(scope: FinanceScope, idempotencyKey: string, request: RejectPaymentReversalRequest): Promise<PortReply>
  /** API-23: `GET /finance/manual-bank-payments/reversal-proposals/pending` → `PaymentReversalProposalPage`. */
  pendingPaymentReversals(scope: FinanceScope, signal: AbortSignal): Promise<PortReply>
  paymentReversalProposal(scope: FinanceScope, proposalId: string, signal: AbortSignal): Promise<PortReply>

  /** DEC-FIN-016: `GET /finance/customer-instruments?cursor=` → `ReadResult<CustomerInstrumentPage>`. */
  listCustomerInstruments(
    scope: FinanceScope,
    request: { readonly cursor: string | null },
    signal: AbortSignal,
  ): Promise<PortReply>
  /** DEC-FIN-016: `GET /finance/customer-instruments/{id}` → `ReadResult<CustomerInstrumentDetail>`. */
  customerInstrumentDetail(scope: FinanceScope, instrumentId: string, signal: AbortSignal): Promise<PortReply>
  /** DEC-FIN-016 risk (read-only): `GET /finance/customer-instruments/risk?asOf=` → `ReadResult<CustomerInstrumentRiskView>`. */
  customerInstrumentRisk(scope: FinanceScope, request: CustomerInstrumentRiskRequest, signal: AbortSignal): Promise<PortReply>
  /** DEC-FIN-016: receive into the portfolio → `CustomerInstrumentCommandResult`. No money effect. */
  receiveCustomerInstrument(
    scope: FinanceScope,
    idempotencyKey: string,
    request: CustomerInstrumentReceiveRequest,
  ): Promise<PortReply>
  /** DEC-FIN-016: a status change without a money effect → `CustomerInstrumentCommandResult`. */
  changeCustomerInstrumentStatus(
    scope: FinanceScope,
    idempotencyKey: string,
    request: CustomerInstrumentStatusChangeRequest,
  ): Promise<PortReply>
  /** DEC-FIN-016: the collection — the portfolio's ONE money effect → `CustomerInstrumentCommandResult`. */
  collectCustomerInstrument(
    scope: FinanceScope,
    idempotencyKey: string,
    request: CustomerInstrumentCollectRequest,
  ): Promise<PortReply>
  /**
   * P2-f1a: endorse to a supplier — the customer's receivable and the supplier's debt close, no bank movement →
   * `CustomerInstrumentCommandResult`.
   */
  endorseCustomerInstrument(
    scope: FinanceScope,
    idempotencyKey: string,
    request: CustomerInstrumentEndorseRequest,
  ): Promise<PortReply>
  /**
   * P2-f1c: `GET /finance/customer-instruments/overdue-endorsements?asOf=` →
   * `ReadResult<CustomerInstrumentOverdueEndorsementPage>` (endorsed, not settled, due before the day).
   */
  overdueEndorsements(
    scope: FinanceScope,
    request: CustomerInstrumentOverdueEndorsementRequest,
    signal: AbortSignal,
  ): Promise<PortReply>
  /** P2-f1c: `POST …/endorsement-settlements` → `CustomerInstrumentBulkSettleResult` (one command per item). */
  settleEndorsements(
    scope: FinanceScope,
    idempotencyKey: string,
    request: CustomerInstrumentBulkSettleRequest,
  ): Promise<PortReply>
  /**
   * FNS-D276: `GET /finance/customer-instruments/settlement-reviews` → `ReadResult<CustomerInstrumentSettlementReviewPage>`
   * (the open reviews of revoked endorsement settlements, read-only).
   */
  customerInstrumentSettlementReviews(scope: FinanceScope, signal: AbortSignal): Promise<PortReply>
  /** P2-f1c: `GET …/{id}/allocations` → `ReadResult<CustomerInstrumentAllocationPage>`. */
  customerInstrumentAllocations(scope: FinanceScope, instrumentId: string, signal: AbortSignal): Promise<PortReply>
  /** P2-f1c: `POST …/{id}/allocations` → `CustomerInstrumentAllocationCommandResult` (F-03, no money event). */
  allocateCustomerInstrument(
    scope: FinanceScope,
    idempotencyKey: string,
    request: CreateCustomerInstrumentAllocationRequest,
  ): Promise<PortReply>
  /** P2-f1c: `POST …/allocations/{allocationId}/release` → `CustomerInstrumentAllocationCommandResult`. */
  releaseCustomerInstrumentAllocation(
    scope: FinanceScope,
    idempotencyKey: string,
    request: ReleaseCustomerInstrumentAllocationRequest,
  ): Promise<PortReply>

  /** P2-f1b: `GET /finance/given-instruments?cursor=` → `ReadResult<GivenInstrumentPage>`. */
  listGivenInstruments(
    scope: FinanceScope,
    request: { readonly cursor: string | null },
    signal: AbortSignal,
  ): Promise<PortReply>
  /** P2-f1b: `GET /finance/given-instruments/{id}` → `ReadResult<GivenInstrumentDetail>`. */
  givenInstrumentDetail(scope: FinanceScope, instrumentId: string, signal: AbortSignal): Promise<PortReply>
  /** P2-f1b: give an own cheque / note to a supplier (its debt closes) → `GivenInstrumentCommandResult`. */
  issueGivenInstrument(scope: FinanceScope, idempotencyKey: string, request: GivenInstrumentIssueRequest): Promise<PortReply>
  /** P2-f1b: the payment at maturity — the ONE bank outflow → `GivenInstrumentCommandResult`. */
  payGivenInstrument(scope: FinanceScope, idempotencyKey: string, request: GivenInstrumentPayRequest): Promise<PortReply>
  /** P2-f1b: return / cancel (the supplier's debt reopens) → `GivenInstrumentCommandResult`. */
  changeGivenInstrumentStatus(
    scope: FinanceScope,
    idempotencyKey: string,
    request: GivenInstrumentStatusChangeRequest,
  ): Promise<PortReply>

  /**
   * First-release party ledger (read-only): `GET /finance/party-ledger?partyId&companyAccountId&from&to` →
   * `ReadResult<PartyLedgerView>`, or the refusal marker `{ partyLedgerRefusal }` for 400 / 422 (partyLedgerContract.ts).
   */
  partyLedger(scope: FinanceScope, request: PartyLedgerRequest, signal: AbortSignal): Promise<PortReply>

  /** F1b / API-04 (read-only): `GET /finance/party-balance?partyId&companyAccountId` → `ReadResult<PartyBalanceView>`. */
  partyBalance(scope: FinanceScope, request: PartyBalanceRequest, signal: AbortSignal): Promise<PortReply>

  /** FS0 — `IFinanceBankAccountReader.ListAuthorizedAsync` → `ReadResult<BankAccountPage>`. */
  listBankAccounts(scope: FinanceScope, signal: AbortSignal): Promise<PortReply>
  /** FNS-D263: `GET /finance/manual-receipts/open-advances?partyId&companyAccountId&currencyId` → `ReadResult<ReceiptOpenAdvances>`. */
  receiptOpenAdvances(scope: FinanceScope, request: { readonly partyId: string; readonly companyAccountId: string; readonly currencyId: string }, signal: AbortSignal): Promise<PortReply>
  /** `ListAuthorizedAsync(SourceListRequest)` → `ReadResult<SourcePage>`. */
  listSources(scope: FinanceScope, request: { readonly cursor: string | null }, signal: AbortSignal): Promise<PortReply>
  /**
   * PUBLISHED (#261): `GET /finance/manual-receipts/draft-context`. Outcome is the HTTP status,
   * not a body envelope — `http.ts#fetchDraftContext` is the production implementation.
   */
  draftContext(scope: FinanceScope, request: DraftContextRequest, signal: AbortSignal): Promise<HttpReadReply>
  /** `DetailAuthorizedAsync(SourceDetailRequest)` → `ReadResult<SourceDetail>`. */
  sourceDetail(scope: FinanceScope, request: { readonly sourceId: string }, signal: AbortSignal): Promise<PortReply>
  /** → `CommandResult`. A `Succeeded` Draft is draft persistence only, never money. */
  draftSave(scope: FinanceScope, idempotencyKey: string, request: DraftSaveRequest): Promise<PortReply>
  /** → `CommandResult`. The only command that records money. */
  record(scope: FinanceScope, idempotencyKey: string, request: RecordRequest): Promise<PortReply>
  /** → `CommandResult`. Original amount/currency/account are resolved server-side. */
  reverse(scope: FinanceScope, idempotencyKey: string, request: ReverseRequest): Promise<PortReply>
  proposeReversal(scope: FinanceScope, idempotencyKey: string, request: ProposeReversalRequest): Promise<PortReply>
  approveReversal(scope: FinanceScope, idempotencyKey: string, request: ApproveReversalRequest): Promise<PortReply>
  rejectReversal(scope: FinanceScope, idempotencyKey: string, request: RejectReversalRequest): Promise<PortReply>
  pendingReversals(scope: FinanceScope, signal: AbortSignal): Promise<PortReply>
  reversalProposal(scope: FinanceScope, proposalId: string, signal: AbortSignal): Promise<PortReply>

  /** FIN-UI-1a: `GET /finance/bank-accounts/master` → `ReadResult<BankAccountMasterPage>` (F-04's list). */
  listBankAccountMaster(scope: FinanceScope, signal: AbortSignal): Promise<PortReply>
  /** FIN-UI-1a: `GET /finance/bank-accounts/currency-candidates` → `ReadResult<BankAccountCurrencyCandidates>`. */
  bankAccountCurrencyCandidates(scope: FinanceScope, signal: AbortSignal): Promise<PortReply>
  /** FIN-UI-1a: `POST /finance/bank-accounts` → `BankAccountCommandResult`. Never a money effect. */
  proposeBankAccount(scope: FinanceScope, idempotencyKey: string, request: BankAccountProposeRequest): Promise<PortReply>
  /** FIN-UI-1a: `POST /finance/bank-accounts/{accountId}/approval` → `BankAccountCommandResult` (Ö4 server-side). */
  approveBankAccount(
    scope: FinanceScope,
    idempotencyKey: string,
    accountId: string,
    body: BankAccountApprovalBody,
  ): Promise<PortReply>

  /** D4: `POST /finance/bank-accounts/{accountId}/iban-change` → `BankAccountCommandResult`. The value waits. */
  proposeBankAccountIbanChange(
    scope: FinanceScope,
    idempotencyKey: string,
    accountId: string,
    body: BankAccountIbanChangeBody,
  ): Promise<PortReply>
  /** D4: `POST …/iban-change/approval` → `BankAccountCommandResult`. Ö4 against the CHANGE's proposer. */
  approveBankAccountIbanChange(
    scope: FinanceScope,
    idempotencyKey: string,
    accountId: string,
    body: BankAccountApprovalBody,
  ): Promise<PortReply>
  /** YOL-D118: `POST /finance/bank-accounts/{accountId}/code` → `BankAccountCommandResult`. One step, no Ö4. */
  setBankAccountCode(
    scope: FinanceScope,
    idempotencyKey: string,
    accountId: string,
    body: BankAccountCodeBody,
  ): Promise<PortReply>
}
