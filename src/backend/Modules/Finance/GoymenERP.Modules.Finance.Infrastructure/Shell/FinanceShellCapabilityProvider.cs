using GoymenERP.BuildingBlocks.Security;
using GoymenERP.BuildingBlocks.Shell;
using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Modules.Finance.Infrastructure.Shell;

/// <summary>
/// FIN-UI-1: Finance's screens in the shell — F-02 Tahsilat / Ödeme (the manual-receipt drafts) and
/// F-04 Banka Hesapları (the bank-account master), UI catalog / Master §27.11. The ids and paths are
/// the owner's technical mapping (#254 5654539215), on Cari's Turkish-path convention.
/// <para>
/// <b>Screen ids:</b> the registry needs one screen id per route. The catalog's business ids F-02
/// and F-04 name the lists; the other routes carry technical suffixes of the same screen (the Product
/// precedent U-01 / U-01-360 / U-02 / U-02-EDIT): F-02-NEW, F-02-DETAIL, F-04-NEW. The approval is a
/// control and keeps its list's F-04.
/// </para>
/// <para>
/// <b>Published (FIN-UI-1c):</b> every declaration is <c>ImplementationAvailable: true</c>, flipped by its own
/// PR after the FIN-01 browser acceptance on the staged profile (run 35444049175, #332), the S03-c precedent.
/// Nothing else changed: ids, routes, screens, permissions, context and scope are FIN-UI-1a's. The approval
/// is a control of the F-04 list (<c>ParentCapabilityId</c>), not a route. A declaration grants nothing: a
/// screen is published to an actor only with its own narrow Finance name (grants stay a human gate), and
/// each route's service measures its permission afresh.
/// </para>
/// <para>
/// The host registers this provider together with its shell authority (the central writer's); this
/// module does not.
/// </para>
/// <para>
/// <b>FI04:</b> F-03's allocation workspace remains at <c>/finans/dagitimlar</c>. The admitted open-item
/// metadata read adds its own list and detail routes under <c>finance.open-items.read</c>. Amount disclosure
/// stays an endpoint/DTO decision under <c>finance.open-items.amount.read</c>; it is not a shell route gate.
/// </para>
/// <para>
/// <b>1.7 (B-05, KLN-D3, FNS-D14):</b> the party ledger (cari ekstresi + bakiye özeti) opens from two places, both
/// Finance's read of the one open-item sub-ledger under <c>finance.party-ledger.read</c> (no new name): Muhasebe &gt;
/// Cari Hesaplar (catalog M-03, <c>/muhasebe/cari-hesaplar</c>) and Cari &gt; Cari Hesap Takibi (catalog C-04,
/// <c>/cari/hesap-takibi</c>). Neither is a new master; amounts stay the endpoint's separate
/// <c>finance.party-ledger.amount.read</c> decision, not a route gate.
/// </para>
/// <para>
/// <b>1.8 (API-23):</b> the reversal of a recorded payment is two controls of the payment detail (no new route):
/// propose under <c>finance.manual-bank-payment.reverse.propose</c> and approve / reject under
/// <c>finance.manual-bank-payment.reverse.approve</c>. The approver must be another user (service and database).
/// </para>
/// <para>
/// <b>1.9 (FNS-D25, API-25):</b> the payment not tied to a party opens at <c>/finans/masraf-odemeleri</c> under
/// <c>finance.expense-payment.draft.read</c>; preparing, approving (another user) and the final record are controls
/// of that workspace under their own narrow names. The record also needs the Accounting period read, like every
/// Finance record.
/// </para>
/// <para>
/// <b>1.10 (F-018 L1; FNS-D27 / FNS-D27a / FNS-D46; one step, FNS-D56 / FNS-D57(3)):</b> the company accounts'
/// credit limits open at <c>/finans/kredi-limitleri</c> under <c>finance.credit-limits.read</c>. Proposing (FNS-D27a)
/// and approving (a one-step set, change or removal, or the decision of another person's proposal, FNS-D27) are two
/// controls of that route under their own narrow names. The approve name is Critical in the manifest (FNS-D46), which
/// changes no route rule; no role or user receives any of these names here.
/// </para>
/// <para>
/// <b>1.11 (FNS-D24, API-32/34):</b> a transfer between two treasury accounts (same currency, or a currency exchange
/// at one rate recorded as a single transaction) opens at <c>/finans/virman</c> under
/// <c>finance.cash-transfers.read</c>; the commit is a control of that workspace under
/// <c>finance.cash-transfers.commit</c> and, like every Finance record, the Accounting period read. No role or user
/// receives either name here.
/// </para>
/// <para>
/// <b>1.12 (F-018 L2; FNS-D57 / FNS-D31 / FNS-D58, API-85b):</b> the company accounts' customer collaterals open at
/// <c>/finans/teminatlar</c> under <c>finance.collaterals.read</c>; recording, changing and releasing (one step, no
/// approval, FNS-D57) is one control of that route under <c>finance.collaterals.record</c>. Neither name is Critical and no
/// role or user receives either name here (the persona distribution is open).
/// </para>
/// <para>
/// <b>1.13 (FIN-S9; FNS-D23):</b> the cash, bank and party opening balances open at <c>/finans/acilis-bakiyeleri</c>
/// under <c>finance.opening-balances.read</c>; proposing (the specialist) and approving or rejecting (a manager other than
/// the proposer, service and database) are two controls of that route under their own narrow names. The screen shows
/// only a notice while the Settings opening period is not open. No name is Critical and no role or user receives any of
/// these names here.
/// </para>
/// <para>
/// <b>1.18 (WP12; FNS-D13, FNS-D52, FNS-D113):</b> the bank statement workspace opens at <c>/finans/banka-ekstresi</c> under
/// <c>finance.bank-statements.read</c>; importing a statement and confirming/reversing a match are controls under
/// <c>finance.bank-statements.import</c> and <c>finance.bank-statements.match</c>. No role or user receives these names here.
/// </para>
/// <para>1.20 (WP8): the credit proposal decision uses only its native approve authority; staged credit workspace controls remain unchanged.</para>
/// <para>1.34 (P2-f1b; FNS-D134, SINAN-CEVAP 7555933914 item 3): the given (own) cheque / note register opens at
/// <c>/finans/verilen-cek-senetleri</c> under <c>finance.given-instrument.read</c>. Issue, payment and return/cancel are
/// the screen's own narrow permissions, measured by the endpoint; no role or user receives these names here.</para>
/// <para>1.35 (E-18; API-30, FNS-D32, Issue #66 13 November 2026 passivation rules): the cash account (kasa) master
/// opens at <c>/finans/kasa-hesaplari</c> under the existing <c>finance.cash-account.read</c>. Proposing an account,
/// proposing its passivation and proposing its reactivation are three controls of that route under the existing
/// <c>finance.cash-account.propose</c>, <c>finance.cash-account.passivation.propose</c> and
/// <c>finance.cash-account.reactivation.propose</c>. The decisions stay the Work inbox routes above (a different actor,
/// service and database). No new name; no role or user receives any of these names here.</para>
/// <para>1.36 (H-2; FNS-D204): the treasury desk (hazine masası) opens at <c>/finans/hazine-masasi</c> under the existing
/// <c>finance.treasury-balance.read</c>: each bank and cash account with its internal ledger balance in its own currency
/// as of a chosen business date, never summed or converted across currencies (FNS-D6). The account lists stay under their
/// own read names, measured by their endpoints. No new name; no role or user receives any name here.</para>
/// <para>1.37 (E-35; FNS-D207, FNS-D210, FNS-D214): a recorded cash receipt is decided in Onaylarım at
/// <c>/onaylarim/finance.cash-receipt.v1/:approvalId</c> under <c>finance.manual-receipt.approve</c> (registered, not granted;
/// no role or user receives it here).</para>
/// <para>1.38 (FNS-D208, FNS-D210, FNS-D213, FNS-D215): a record-first expense payment is decided after its record in
/// Onaylarım at <c>/onaylarim/finance.recorded-expense-payment.v1/:approvalId</c> under the existing
/// <c>finance.expense-payment.approve</c> (no new name; no role or user receives it here).</para>
/// <para>1.39 (FNS-D208, FNS-D210, FNS-D213, FNS-D215): a recorded virman is decided in Onaylarım at
/// <c>/onaylarim/finance.cash-transfer.v1/:approvalId</c> under the new <c>finance.cash-transfers.approve</c> (registered, not
/// granted; no role or user receives it here). The rejection's reversal is dated by the server; the route sends no date.</para>
/// <para>1.40 (FNS-D142): the expense claim opens at <c>/finans/masraf-beyanlarim</c> under
/// <c>finance.expense-claims.submit-own</c> (the caller's own claims) and at <c>/finans/masraf-beyanlari</c> under
/// <c>finance.expense-claims.manage</c> (finance enters for any active employee). Both names are registered, not granted;
/// no role or user receives them here.</para>
/// <para>1.41: a submitted expense claim is decided in Onaylarım at
/// <c>/onaylarim/finance.expense-claim.v1/:approvalId</c> under <c>finance.expense-claims.approve</c> (registered, not granted;
/// no role or user receives it here). The second step and each step's roles come from the Settings approval matrix.</para>
/// <para>1.42 (İP-15 3b-2; proje kuralı decision (a), 22 Aralık 2026; S28.1): the employee work advance page, one page on
/// three routes because a route needs all its names (no "any of" in the shell): <c>/finans/is-avanslari</c> under
/// <c>finance.expense-claims.manage</c> (drafts, offset, cash movements), <c>/finans/is-avanslari/onay</c> under
/// <c>finance.expense-claims.approve</c> (the independent approver: approves, never drafts or pays) and
/// <c>/finans/is-avanslari/odeme-onayi</c> under <c>finance.expense-payment.draft.read</c> + <c>finance.expense-payment.approve</c>
/// (the cash movement and claim payment approver, as the expense payment workspace's approve control). No new name; no role
/// or user receives any of them here. The server refuses every command the route does not allow.</para>
/// <para>1.43 (FNS-D201): the DBS workspace opens at <c>/finans/dbs</c> under
/// the existing <c>finance.dbs.read</c> with the party-ledger read and amount names its read fence measures. Proposing a line
/// (open, limit change, close), assigning, settling and cancelling are one control under <c>finance.dbs.propose</c>; approving
/// or rejecting another user's proposal is one control under <c>finance.dbs.approve</c>. No new name; no role or user receives
/// any of these names here.</para>
/// <para>1.44 (FNS-D201): the company card workspace opens at
/// <c>/finans/sirket-kartlari</c> under the existing <c>finance.company-cards.read</c>. Proposing a card (open, limit change,
/// close) is one control under <c>finance.company-cards.propose</c>; approving or rejecting another user's proposal one under
/// <c>finance.company-cards.approve</c>; recording slips, statements and statement payments one under
/// <c>finance.company-cards.record</c>. No new name; no role or user receives any of these names here.</para>
/// <para>1.45 (Q-04, YOL-D93): the credit accounts workspace (<c>/finans/krediler</c>) is published. It was staged in
/// tren-1 (#1201) until its own acceptance evidence was reviewed; the account proposal, the independent approval and the
/// opening-balance carry-over now have real-SQL evidence. Publishing grants nothing: the finance.credits.* names stay
/// registered without a grant and approve stays Critical (human gate).</para>
/// <para>1.46 (AG-043; FNS-D144/D157): the supplier advance workspace opens at <c>/finans/tedarikci-avanslari</c> under the
/// party-ledger read and amount names its fences measure. Linking an advance payment to its purchase order is one control
/// under <c>finance.supplier-advances.link</c>; the pending offset list and approving or rejecting an offset are one control
/// under <c>finance.supplier-advance-offsets.approve</c>. Both names are registered only; no role or user receives them.</para>
/// </summary>
public sealed class FinanceShellCapabilityProvider : IShellCapabilityProvider
{
    public const string OwnerId = "CHATGPT-BUSINESS/FINANCE";
    public const string OwnerContractVersion = "1.46";
    public const string BankStatementCapabilityId = "finance.bank-statements.read";
    public const string BankStatementImportCapabilityId = "finance.bank-statements.import";
    public const string BankStatementMatchCapabilityId = "finance.bank-statements.match";
    public const string BankStatementPath = "/finans/banka-ekstresi";
    public const string BankStatementScreenId = "F-13-BANK-STATEMENT";
    public const string ExchangeBookValuePrepareCapabilityId = "finance.cash-exchange-book-values.prepare";
    public const string ExchangeBookValueApproveCapabilityId = "finance.cash-exchange-book-values.approve";
    public const string ExchangeBookValuePreparePath = "/finans/doviz-defter-degeri-hazirla";
    public const string ExchangeBookValueApprovePath = "/finans/doviz-defter-degeri-onaylari";
    public const string PartyBalanceTransferCapabilityId = "finance.party-balance-transfers.record";
    public const string OwnExpenseClaimsCapabilityId = "finance.expense-claims.submit-own";
    public const string OwnExpenseClaimsPath = "/finans/masraf-beyanlarim";
    public const string ExpenseClaimsCapabilityId = "finance.expense-claims.manage";
    public const string ExpenseClaimsPath = "/finans/masraf-beyanlari";
    public const string EmployeeAdvancesCapabilityId = "finance.employee-advances.manage";
    public const string EmployeeAdvancesPath = "/finans/is-avanslari";
    public const string EmployeeAdvanceApprovalCapabilityId = "finance.employee-advances.approve";
    public const string EmployeeAdvanceApprovalPath = "/finans/is-avanslari/onay";
    public const string EmployeeAdvancePaymentApprovalCapabilityId = "finance.employee-advances.payment-approve";
    public const string EmployeeAdvancePaymentApprovalPath = "/finans/is-avanslari/odeme-onayi";
    public const string PartyBalanceTransferPath = "/finans/cari-bakiye-devri";
    public const string OfficialInvoiceRecordCapabilityId = "finance.official-sales-invoices.record";
    public const string OfficialInvoiceApproveCapabilityId = "finance.official-sales-invoices.approve";
    public const string OfficialInvoiceWithdrawCapabilityId = "finance.official-sales-invoices.withdraw";
    public const string OfficialInvoiceRecordPath = "/finans/resmi-satis-faturalari";
    public const string OfficialInvoiceApprovePath = "/finans/resmi-satis-faturasi-onaylari";
    public const string CreditAccountsCapabilityId = "finance.credits.workspace";
    public const string CreditAccountsRouteId = "finance.credits.workspace";
    public const string CreditAccountsRoutePath = "/finans/krediler";
    public const string CreditAccountsScreenId = "F-47-CREDITS";
    public const string CreditAccountsProposeCapabilityId = "finance.credits.propose";
    public const string CreditAccountsApproveCapabilityId = "finance.credits.approve";
    public const string ReceiptListScreenId = "F-02";
    public const string ReceiptDraftScreenId = "F-02-NEW";
    public const string ReceiptDetailScreenId = "F-02-DETAIL";
    public const string ReceiptReversalApprovalScreenId = "F-02-REVERSAL-APPROVAL";
    public const string BankAccountListScreenId = "F-04";
    public const string BankAccountProposeScreenId = "F-04-NEW";

    public const string ReceiptListCapabilityId = "finance.receipts.list";
    public const string ReceiptListRouteId = "finance.receipts";
    public const string ReceiptListRoutePath = "/finans/tahsilatlar";
    public const string ReceiptDraftCapabilityId = "finance.receipts.draft";
    public const string ReceiptDraftRouteId = "finance.receipts.new";
    public const string ReceiptDraftRoutePath = "/finans/tahsilatlar/yeni";
    public const string ReceiptDetailCapabilityId = "finance.receipts.detail";
    public const string ReceiptRecordCapabilityId = "finance.receipts.record";
    public const string ReceiptReverseProposeCapabilityId = "finance.receipts.reverse.propose";
    public const string ReceiptReverseApproveCapabilityId = "finance.receipts.reverse.approve";
    public const string ReceiptDetailRouteId = "finance.receipts.detail";
    public const string ReceiptDetailRoutePath = "/finans/tahsilatlar/:sourceId";
    public const string ReceiptReversalApprovalRouteId = "finance.receipts.reversal-approvals";
    public const string ReceiptReversalApprovalRoutePath = "/finans/ters-kayit-onaylari";

    public const string CustomerInstrumentListScreenId = "F-02-INSTRUMENTS";
    public const string CustomerInstrumentListCapabilityId = "finance.customer-instruments.list";
    public const string CustomerInstrumentListRouteId = "finance.customer-instruments.list";
    public const string CustomerInstrumentListRoutePath = "/finans/musteri-cek-senetleri";
    public const string GivenInstrumentListScreenId = "F-02-GIVEN-INSTRUMENTS";
    public const string GivenInstrumentListCapabilityId = "finance.given-instruments.list";
    public const string GivenInstrumentListRouteId = "finance.given-instruments.list";
    public const string GivenInstrumentListRoutePath = "/finans/verilen-cek-senetleri";
    public const string OfficialInvoiceImportUploadScreenId = "F-02-OFFICIAL-INVOICE-UPLOAD";
    public const string OfficialInvoiceImportApprovalScreenId = "F-02-OFFICIAL-INVOICE-APPROVALS";
    public const string OfficialInvoiceImportUploadCapabilityId = "finance.official-invoice-import.upload";
    public const string OfficialInvoiceImportUploadRouteId = "finance.official-invoice-import.upload";
    public const string OfficialInvoiceImportUploadRoutePath = "/finans/onayli-fatura-taksit-kaynagi-yukle";
    public const string OfficialInvoiceImportApprovalCapabilityId = "finance.official-invoice-import.approve";
    public const string OfficialInvoiceImportApprovalRouteId = "finance.official-invoice-import.approve";
    public const string OfficialInvoiceImportApprovalRoutePath = "/finans/resmi-fatura-aktarim-onaylari";

    public const string BankAccountListCapabilityId = "finance.bank-accounts.list";
    public const string BankAccountListRouteId = "finance.bank-accounts";
    public const string BankAccountListRoutePath = "/finans/banka-hesaplari";
    public const string BankAccountProposeCapabilityId = "finance.bank-accounts.propose";
    public const string BankAccountProposeRouteId = "finance.bank-accounts.new";
    public const string BankAccountProposeRoutePath = "/finans/banka-hesaplari/yeni";
    public const string ManualBankPaymentWorkDecisionCapabilityId = "finance.manual-bank-payment.work-decision";
    public const string BankAccountIbanChangeWorkDecisionCapabilityId = "finance.bank-account-iban-change.work-decision";
    public const string BankAccountWorkDecisionCapabilityId = "finance.bank-account.work-decision";
    public const string PartyCreditLimitWorkDecisionCapabilityId = "finance.party-credit-limit.work-decision";
    public const string OfficialInvoiceImportWorkDecisionCapabilityId = "finance.official-invoice-import.work-decision";
    public const string OfficialSalesInvoiceWorkDecisionCapabilityId = "finance.official-sales-invoice.work-decision";
    public const string ManualBankPaymentReversalWorkDecisionCapabilityId = "finance.manual-bank-payment-reversal.work-decision";
    public const string CreditMovementWorkDecisionCapabilityId = "finance.credit-movement.work-decision";
    public const string CashExchangeBookValueWorkDecisionCapabilityId = "finance.cash-exchange-book-value.work-decision";
    public const string BankCreditLimitWorkDecisionCapabilityId = "finance.bank-credit-limit.work-decision";
    public const string OpeningBalanceWorkDecisionCapabilityId = "finance.opening-balance.work-decision";
    public const string OpeningBalanceReversalWorkDecisionCapabilityId = "finance.opening-balance-reversal.work-decision";
    public const string ExpensePaymentWorkDecisionCapabilityId = "finance.expense-payment.work-decision";
    public const string ManualReceiptReversalWorkDecisionCapabilityId = "finance.manual-receipt-reversal.work-decision";
    public const string CashReceiptWorkDecisionCapabilityId = "finance.cash-receipt.work-decision";
    public const string ExpenseClaimWorkDecisionCapabilityId = "finance.expense-claim.work-decision";
    public const string RecordedExpensePaymentWorkDecisionCapabilityId = "finance.recorded-expense-payment.work-decision";
    public const string CashTransferWorkDecisionCapabilityId = "finance.cash-transfer.work-decision";
    public const string BankAccountApproveCapabilityId = "finance.bank-accounts.approve";

    public const string ManualBankPaymentListScreenId = "F-02-PAYMENTS";
    public const string ManualBankPaymentCreateScreenId = "F-02-PAYMENT-NEW";
    public const string ManualBankPaymentDetailScreenId = "F-02-PAYMENT-DETAIL";
    public const string ManualBankPaymentListCapabilityId = "finance.manual-bank-payments.list";
    public const string ManualBankPaymentListRouteId = "finance.manual-bank-payments.list";
    public const string ManualBankPaymentListRoutePath = "/finans/odemeler";
    public const string ManualBankPaymentCreateCapabilityId = "finance.manual-bank-payments.create";
    public const string ManualBankPaymentCreateRouteId = "finance.manual-bank-payments.create";
    public const string ManualBankPaymentCreateRoutePath = "/finans/odemeler/yeni";
    public const string ManualBankPaymentDetailCapabilityId = "finance.manual-bank-payments.detail";
    public const string ManualBankPaymentDetailRouteId = "finance.manual-bank-payments.detail";
    public const string ManualBankPaymentDetailRoutePath = "/finans/odemeler/:paymentId";
    public const string ManualBankPaymentApproveCapabilityId = "finance.manual-bank-payments.approve";
    public const string ManualBankPaymentRecordCapabilityId = "finance.manual-bank-payments.record";
    public const string ManualBankPaymentReverseProposeCapabilityId = "finance.manual-bank-payments.reverse.propose";
    public const string ManualBankPaymentReverseApproveCapabilityId = "finance.manual-bank-payments.reverse.approve";
    public const string ExpensePaymentWorkspaceScreenId = "F-25-EXPENSE-PAYMENTS";
    public const string ExpensePaymentWorkspaceCapabilityId = "finance.expense-payments.workspace";
    public const string ExpensePaymentWorkspaceRouteId = "finance.expense-payments.workspace";
    public const string ExpensePaymentWorkspaceRoutePath = "/finans/masraf-odemeleri";
    public const string ExpensePaymentDraftCapabilityId = "finance.expense-payments.draft";
    public const string ExpensePaymentApproveCapabilityId = "finance.expense-payments.approve";
    public const string ExpensePaymentRecordCapabilityId = "finance.expense-payments.record";
    public const string AllocationListScreenId = "F-03";
    public const string AllocationListCapabilityId = "finance.allocations.list";
    public const string AllocationListRouteId = "finance.allocations.list";
    public const string AllocationListRoutePath = "/finans/dagitimlar";
    public const string AllocationWriteCapabilityId = "finance.allocations.write";
    public const string OpenItemListScreenId = "F-03-OPEN-ITEMS";
    public const string OpenItemDetailScreenId = "F-03-OPEN-ITEM-DETAIL";
    public const string OpenItemListCapabilityId = "finance.open-items.list";
    public const string OpenItemListRouteId = "finance.open-items.list";
    public const string OpenItemListRoutePath = "/finans/acik-kalemler";
    public const string OpenItemDetailCapabilityId = "finance.open-items.detail";
    public const string OpenItemDetailRouteId = "finance.open-items.detail";
    public const string OpenItemDetailRoutePath = "/finans/acik-kalemler/:openItemId";

    public const string PartyLedgerAccountingScreenId = "M-03";
    public const string PartyLedgerAccountingCapabilityId = "finance.party-ledger.accounting";
    public const string PartyLedgerAccountingRouteId = "finance.party-ledger.accounting";
    public const string PartyLedgerAccountingRoutePath = "/muhasebe/cari-hesaplar";
    public const string PartyLedgerCariScreenId = "C-04";
    public const string PartyLedgerCariCapabilityId = "finance.party-ledger.cari";
    public const string PartyLedgerCariRouteId = "finance.party-ledger.cari";
    public const string PartyLedgerCariRoutePath = "/cari/hesap-takibi";
    public const string CreditLimitListScreenId = "F-18-CREDIT-LIMITS";
    public const string CreditLimitListCapabilityId = "finance.credit-limits.list";
    public const string CreditLimitListRouteId = "finance.credit-limits.list";
    public const string CreditLimitListRoutePath = "/finans/kredi-limitleri";
    public const string CreditLimitProposeCapabilityId = "finance.credit-limits.propose";
    public const string CreditLimitApproveCapabilityId = "finance.credit-limits.approve";
    public const string CollateralListScreenId = "F-18-COLLATERALS";
    public const string CollateralListCapabilityId = "finance.collaterals.list";
    public const string CollateralListRouteId = "finance.collaterals.list";
    public const string CollateralListRoutePath = "/finans/teminatlar";
    public const string CollateralRecordCapabilityId = "finance.collaterals.record";
    public const string OpeningBalanceListScreenId = "F-23-OPENING-BALANCES";
    public const string OpeningBalanceListCapabilityId = "finance.opening-balances.list";
    public const string OpeningBalanceListRouteId = "finance.opening-balances.list";
    public const string OpeningBalanceListRoutePath = "/finans/acilis-bakiyeleri";
    public const string OpeningBalanceProposeCapabilityId = "finance.opening-balances.propose";
    public const string OpeningBalanceApproveCapabilityId = "finance.opening-balances.approve";
    public const string CashTransferWorkspaceScreenId = "F-32-CASH-TRANSFERS";
    public const string CashTransferWorkspaceCapabilityId = "finance.cash-transfers.workspace";
    public const string CashTransferWorkspaceRouteId = "finance.cash-transfers.workspace";
    public const string CashTransferWorkspaceRoutePath = "/finans/virman";
    public const string CashTransferCommitCapabilityId = "finance.cash-transfers.commit";
    public const string CashAccountListScreenId = "F-30-CASH-ACCOUNTS";
    public const string CashAccountListCapabilityId = "finance.cash-accounts.list";
    public const string CashAccountListRouteId = "finance.cash-accounts.list";
    public const string CashAccountListRoutePath = "/finans/kasa-hesaplari";
    public const string CashAccountProposeCapabilityId = "finance.cash-accounts.propose";
    public const string CashAccountPassivationProposeCapabilityId = "finance.cash-accounts.passivation.propose";
    public const string CashAccountReactivationProposeCapabilityId = "finance.cash-accounts.reactivation.propose";
    public const string TreasuryDeskScreenId = "F-05-TREASURY-DESK";
    public const string TreasuryDeskCapabilityId = "finance.treasury-desk.view";
    public const string DbsCapabilityId = "finance.dbs.workspace";
    public const string DbsProposeCapabilityId = "finance.dbs.propose";
    public const string DbsApproveCapabilityId = "finance.dbs.approve";
    public const string DbsPath = "/finans/dbs";
    public const string CompanyCardCapabilityId = "finance.company-cards.workspace";
    public const string CompanyCardProposeCapabilityId = "finance.company-cards.propose";
    public const string CompanyCardApproveCapabilityId = "finance.company-cards.approve";
    public const string CompanyCardRecordCapabilityId = "finance.company-cards.record";
    public const string CompanyCardPath = "/finans/sirket-kartlari";
    public const string SupplierAdvanceCapabilityId = "finance.supplier-advances.workspace";
    public const string SupplierAdvanceLinkCapabilityId = "finance.supplier-advances.link";
    public const string SupplierAdvanceApproveCapabilityId = "finance.supplier-advance-offsets.approve";
    public const string SupplierAdvancePath = "/finans/tedarikci-avanslari";
    public const string TreasuryDeskRouteId = "finance.treasury-desk.view";
    public const string TreasuryDeskRoutePath = "/finans/hazine-masasi";

    public string Owner => OwnerId;

    public string ContractVersion => OwnerContractVersion;

    public IReadOnlyCollection<ShellCapabilityDeclaration> GetDeclarations()
    {
        var receiptDetail = Declaration(ReceiptDetailCapabilityId, ReceiptDetailRouteId, ReceiptDetailRoutePath,
            ReceiptDetailScreenId, ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, [FinancePermissionNames.DraftRead]);
        var bankAccounts = Declaration(BankAccountListCapabilityId, BankAccountListRouteId, BankAccountListRoutePath,
            BankAccountListScreenId, ShellCapabilityRoutePrecedence.Static, [ErpPermissions.FinanceBankAccountRead]);
        var manualBankPaymentDetail = Declaration(ManualBankPaymentDetailCapabilityId,
            ManualBankPaymentDetailRouteId, ManualBankPaymentDetailRoutePath, ManualBankPaymentDetailScreenId,
            ShellCapabilityRoutePrecedence.ParameterizedAfterStatic,
            [FinancePermissionNames.ManualBankPaymentDraftRead]);
        var expensePayments = Declaration(ExpensePaymentWorkspaceCapabilityId, ExpensePaymentWorkspaceRouteId,
            ExpensePaymentWorkspaceRoutePath, ExpensePaymentWorkspaceScreenId, ShellCapabilityRoutePrecedence.Static,
            [FinancePermissionNames.ExpensePaymentDraftRead]);
        var cashTransfers = Declaration(CashTransferWorkspaceCapabilityId, CashTransferWorkspaceRouteId,
            CashTransferWorkspaceRoutePath, CashTransferWorkspaceScreenId, ShellCapabilityRoutePrecedence.Static,
            [FinancePermissionNames.CashTransferRead]);
        var cashAccounts = Declaration(CashAccountListCapabilityId, CashAccountListRouteId, CashAccountListRoutePath,
            CashAccountListScreenId, ShellCapabilityRoutePrecedence.Static, [ErpPermissions.FinanceCashAccountRead]);
        var creditLimits = Declaration(CreditLimitListCapabilityId, CreditLimitListRouteId, CreditLimitListRoutePath,
            CreditLimitListScreenId, ShellCapabilityRoutePrecedence.Static, [ErpPermissions.FinanceCreditLimitsRead]);
        var collaterals = Declaration(CollateralListCapabilityId, CollateralListRouteId, CollateralListRoutePath,
            CollateralListScreenId, ShellCapabilityRoutePrecedence.Static, [ErpPermissions.FinanceCollateralsRead]);
        var openingBalances = Declaration(OpeningBalanceListCapabilityId, OpeningBalanceListRouteId,
            OpeningBalanceListRoutePath, OpeningBalanceListScreenId, ShellCapabilityRoutePrecedence.Static,
            [ErpPermissions.FinanceOpeningBalancesRead]);
        var credits = Declaration(CreditAccountsCapabilityId, CreditAccountsRouteId, CreditAccountsRoutePath,
            CreditAccountsScreenId, ShellCapabilityRoutePrecedence.Static, [ErpPermissions.FinanceCreditsRead]);
        // 1.18 (WP12; FNS-D13/D52/D113): the bank statement workspace; import and match are its controls.
        var bankStatements = Declaration(BankStatementCapabilityId, BankStatementCapabilityId, BankStatementPath,
            BankStatementScreenId, ShellCapabilityRoutePrecedence.Static, [FinanceBankStatementPermissionsV1.Read]);
        var officialRecord = Declaration(OfficialInvoiceRecordCapabilityId, OfficialInvoiceRecordCapabilityId,
            OfficialInvoiceRecordPath, "F-005-OFFICIAL", ShellCapabilityRoutePrecedence.Static,
            [FinanceOfficialSalesInvoicePermissionNamesV1.Record]) with { ImplementationAvailable = false };
        var dbs = Declaration(DbsCapabilityId, DbsCapabilityId, DbsPath, "F-41-DBS", ShellCapabilityRoutePrecedence.Static,
            [ErpPermissions.FinanceDbsRead, FinancePermissionNames.PartyLedgerRead, FinancePermissionNames.PartyLedgerAmountRead]);
        var cards = Declaration(CompanyCardCapabilityId, CompanyCardCapabilityId, CompanyCardPath, "F-42-COMPANY-CARDS",
            ShellCapabilityRoutePrecedence.Static, [FinanceCompanyCardPermissionsV1.Read]);
        var advances = Declaration(SupplierAdvanceCapabilityId, SupplierAdvanceCapabilityId, SupplierAdvancePath,
            "F-43-SUPPLIER-ADVANCES", ShellCapabilityRoutePrecedence.Static,
            [FinancePermissionNames.PartyLedgerRead, FinancePermissionNames.PartyLedgerAmountRead]);
        return
        [
            advances,
            advances with { CapabilityId = SupplierAdvanceLinkCapabilityId, ParentCapabilityId = SupplierAdvanceCapabilityId,
                RequiredPermissions = [FinancePermissionNames.PartyLedgerRead, FinancePermissionNames.PartyLedgerAmountRead,
                    FinanceSupplierAdvancePermissionsV1.Link] },
            advances with { CapabilityId = SupplierAdvanceApproveCapabilityId, ParentCapabilityId = SupplierAdvanceCapabilityId,
                RequiredPermissions = [FinancePermissionNames.PartyLedgerRead, FinancePermissionNames.PartyLedgerAmountRead,
                    FinanceSupplierAdvancePermissionsV1.ApproveOffset] },
            cards,
            cards with { CapabilityId = CompanyCardProposeCapabilityId, ParentCapabilityId = CompanyCardCapabilityId,
                RequiredPermissions = [FinanceCompanyCardPermissionsV1.Read, FinanceCompanyCardPermissionsV1.Propose] },
            cards with { CapabilityId = CompanyCardApproveCapabilityId, ParentCapabilityId = CompanyCardCapabilityId,
                RequiredPermissions = [FinanceCompanyCardPermissionsV1.Read, FinanceCompanyCardPermissionsV1.Approve] },
            cards with { CapabilityId = CompanyCardRecordCapabilityId, ParentCapabilityId = CompanyCardCapabilityId,
                RequiredPermissions = [FinanceCompanyCardPermissionsV1.Read, FinanceCompanyCardPermissionsV1.Record] },
            dbs,
            dbs with { CapabilityId = DbsProposeCapabilityId, ParentCapabilityId = DbsCapabilityId,
                RequiredPermissions = [ErpPermissions.FinanceDbsRead, FinancePermissionNames.PartyLedgerRead,
                    FinancePermissionNames.PartyLedgerAmountRead, ErpPermissions.FinanceDbsPropose] },
            dbs with { CapabilityId = DbsApproveCapabilityId, ParentCapabilityId = DbsCapabilityId,
                RequiredPermissions = [ErpPermissions.FinanceDbsRead, FinancePermissionNames.PartyLedgerRead,
                    FinancePermissionNames.PartyLedgerAmountRead, ErpPermissions.FinanceDbsApprove] },
            // Separate entries express either existing Accounting purpose without adding a Finance read grant.
            // Their staged status is retained until their own acceptance evidence is reviewed.
            Declaration(ExchangeBookValuePrepareCapabilityId, ExchangeBookValuePrepareCapabilityId,
                ExchangeBookValuePreparePath, "F-32-EXCHANGE-BOOK-PREPARE", ShellCapabilityRoutePrecedence.Static,
                [ErpPermissions.AccountingNormalJournalDraftCreate]) with { ImplementationAvailable = false },
            Declaration(ExchangeBookValueApproveCapabilityId, ExchangeBookValueApproveCapabilityId,
                ExchangeBookValueApprovePath, "F-32-EXCHANGE-BOOK-APPROVE", ShellCapabilityRoutePrecedence.Static,
                [ErpPermissions.AccountingNormalJournalDraftApprove]) with { ImplementationAvailable = false },
            bankStatements,
            bankStatements with { CapabilityId = BankStatementImportCapabilityId, ParentCapabilityId = BankStatementCapabilityId,
                RequiredPermissions = [FinanceBankStatementPermissionsV1.Read, FinanceBankStatementPermissionsV1.Import] },
            bankStatements with { CapabilityId = BankStatementMatchCapabilityId, ParentCapabilityId = BankStatementCapabilityId,
                RequiredPermissions = [FinanceBankStatementPermissionsV1.Read, FinanceBankStatementPermissionsV1.Match] },
            Declaration(OwnExpenseClaimsCapabilityId, OwnExpenseClaimsCapabilityId, OwnExpenseClaimsPath,
                "F-IP15-EXPENSE-CLAIMS-OWN", ShellCapabilityRoutePrecedence.Static, [FinanceExpenseClaimPermissionsV1.SubmitOwn]),
            Declaration(ExpenseClaimsCapabilityId, ExpenseClaimsCapabilityId, ExpenseClaimsPath,
                "F-IP15-EXPENSE-CLAIMS", ShellCapabilityRoutePrecedence.Static, [FinanceExpenseClaimPermissionsV1.Manage]),
            Declaration(EmployeeAdvancesCapabilityId, EmployeeAdvancesCapabilityId, EmployeeAdvancesPath,
                "F-IP15-EMPLOYEE-ADVANCES", ShellCapabilityRoutePrecedence.Static, [FinanceExpenseClaimPermissionsV1.Manage]),
            Declaration(EmployeeAdvanceApprovalCapabilityId, EmployeeAdvanceApprovalCapabilityId, EmployeeAdvanceApprovalPath,
                "F-IP15-EMPLOYEE-ADVANCES-APPROVAL", ShellCapabilityRoutePrecedence.Static, [FinanceExpenseClaimPermissionsV1.Approve]),
            Declaration(EmployeeAdvancePaymentApprovalCapabilityId, EmployeeAdvancePaymentApprovalCapabilityId,
                EmployeeAdvancePaymentApprovalPath, "F-IP15-EMPLOYEE-ADVANCES-PAYMENT-APPROVAL", ShellCapabilityRoutePrecedence.Static,
                [FinancePermissionNames.ExpensePaymentDraftRead, FinancePermissionNames.ExpensePaymentApprove]),
            Declaration(PartyBalanceTransferCapabilityId, PartyBalanceTransferCapabilityId, PartyBalanceTransferPath,
                "F-32-PARTY-BALANCE-TRANSFER", ShellCapabilityRoutePrecedence.Static,
                [FinancePartyBalanceTransferPermissionsV1.Record, FinancePermissionNames.PartyLedgerRead,
                    FinancePermissionNames.PartyLedgerAmountRead]) with { ImplementationAvailable = false },
            officialRecord,
            Declaration(OfficialInvoiceApproveCapabilityId, OfficialInvoiceApproveCapabilityId, OfficialInvoiceApprovePath,
                "F-005-OFFICIAL-APPROVAL", ShellCapabilityRoutePrecedence.Static,
                [FinanceOfficialSalesInvoicePermissionNamesV1.Approve]) with { ImplementationAvailable = false },
            officialRecord with { CapabilityId = OfficialInvoiceWithdrawCapabilityId, ParentCapabilityId = OfficialInvoiceRecordCapabilityId,
                RequiredPermissions = [FinanceOfficialSalesInvoicePermissionNamesV1.Record, FinanceOfficialSalesInvoicePermissionNamesV1.Withdraw] },
            credits,
            credits with { CapabilityId = CreditAccountsProposeCapabilityId, ParentCapabilityId = CreditAccountsCapabilityId,
                RequiredPermissions = [ErpPermissions.FinanceCreditsRead, ErpPermissions.FinanceCreditsPropose] },
            credits with { CapabilityId = CreditAccountsApproveCapabilityId, ParentCapabilityId = CreditAccountsCapabilityId,
                RequiredPermissions = [ErpPermissions.FinanceCreditsRead, ErpPermissions.FinanceCreditsApprove] },
            Declaration(ReceiptListCapabilityId, ReceiptListRouteId, ReceiptListRoutePath, ReceiptListScreenId,
                ShellCapabilityRoutePrecedence.Static, [FinancePermissionNames.DraftRead]),
            Declaration(ReceiptDraftCapabilityId, ReceiptDraftRouteId, ReceiptDraftRoutePath, ReceiptDraftScreenId,
                ShellCapabilityRoutePrecedence.Static,
                [FinancePermissionNames.DraftSave, ErpPermissions.FinanceBankAccountRead]),
            receiptDetail,
            // FIN-T05 + D1: Record is a control of a readable detail. Its money permission does not
            // imply the caller's narrow Accounting period read, and neither permission alone opens it.
            receiptDetail with
            {
                CapabilityId = ReceiptRecordCapabilityId,
                ParentCapabilityId = ReceiptDetailCapabilityId,
                RequiredPermissions =
                    [FinancePermissionNames.DraftRead, FinancePermissionNames.Record, ErpPermissions.AccountingPeriodsRead],
            },
            receiptDetail with
            {
                CapabilityId = ReceiptReverseProposeCapabilityId,
                ParentCapabilityId = ReceiptDetailCapabilityId,
                RequiredPermissions = [FinancePermissionNames.DraftRead, FinancePermissionNames.ReversePropose],
            },
            Declaration(ReceiptReverseApproveCapabilityId, ReceiptReversalApprovalRouteId,
                ReceiptReversalApprovalRoutePath, ReceiptReversalApprovalScreenId,
                ShellCapabilityRoutePrecedence.Static, [FinancePermissionNames.ReverseApprove]),
            Declaration(CustomerInstrumentListCapabilityId, CustomerInstrumentListRouteId,
                CustomerInstrumentListRoutePath, CustomerInstrumentListScreenId,
                ShellCapabilityRoutePrecedence.Static, [ErpPermissions.FinanceCustomerInstrumentRead]),
            Declaration(GivenInstrumentListCapabilityId, GivenInstrumentListRouteId,
                GivenInstrumentListRoutePath, GivenInstrumentListScreenId,
                ShellCapabilityRoutePrecedence.Static, [ErpPermissions.FinanceGivenInstrumentRead]),
            Declaration(OfficialInvoiceImportUploadCapabilityId, OfficialInvoiceImportUploadRouteId,
                OfficialInvoiceImportUploadRoutePath, OfficialInvoiceImportUploadScreenId,
                ShellCapabilityRoutePrecedence.Static, [FinanceOfficialInvoiceImportPermissionNamesV1.Upload]),
            Declaration(OfficialInvoiceImportApprovalCapabilityId, OfficialInvoiceImportApprovalRouteId,
                OfficialInvoiceImportApprovalRoutePath, OfficialInvoiceImportApprovalScreenId,
                ShellCapabilityRoutePrecedence.Static, [FinanceOfficialInvoiceImportPermissionNamesV1.Approve]),
            Declaration(BankAccountIbanChangeWorkDecisionCapabilityId, "finance-bank-account-iban-change-work-decision",
                "/onaylarim/finance.bank-account-iban-change.v1/:approvalId", "F-BANK-ACCOUNT-IBAN-CHANGE-WORK-DECISION",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, [ErpPermissions.FinanceBankAccountApprove]),
            Declaration(BankAccountWorkDecisionCapabilityId, "finance-bank-account-work-decision",
                "/onaylarim/finance.bank-account.v1/:approvalId", "F-BANK-ACCOUNT-WORK-DECISION",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, [ErpPermissions.FinanceBankAccountApprove]),
            Declaration(PartyCreditLimitWorkDecisionCapabilityId, "finance-party-credit-limit-work-decision",
                "/onaylarim/finance.party-credit-limit.v1/:approvalId", "F-PARTY-CREDIT-LIMIT-WORK-DECISION",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, [ErpPermissions.FinanceCreditLimitsApprove]),
            Declaration(OfficialInvoiceImportWorkDecisionCapabilityId, "finance-official-invoice-import-work-decision",
                "/onaylarim/finance.official-invoice-import.v1/:approvalId", "F-OFFICIAL-INVOICE-IMPORT-WORK-DECISION",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, [FinanceOfficialInvoiceImportPermissionNamesV1.Approve]),
            Declaration(OfficialSalesInvoiceWorkDecisionCapabilityId, "finance-official-sales-invoice-work-decision",
                "/onaylarim/finance.official-sales-invoice.v1/:approvalId", "F-OFFICIAL-SALES-INVOICE-WORK-DECISION",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, [FinanceOfficialSalesInvoicePermissionNamesV1.Approve]),
            Declaration(ManualBankPaymentWorkDecisionCapabilityId, "finance-manual-bank-payment-work-decision",
                "/onaylarim/finance.manual-bank-payment.v1/:approvalId", "F-MANUAL-BANK-PAYMENT-WORK-DECISION",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, [FinancePermissionNames.ManualBankPaymentApprove]),
            Declaration(ManualBankPaymentReversalWorkDecisionCapabilityId, "finance-manual-bank-payment-reversal-work-decision",
                "/onaylarim/finance.manual-bank-payment-reversal.v1/:approvalId", "F-MANUAL-BANK-PAYMENT-REVERSAL-WORK-DECISION",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, [FinancePermissionNames.PaymentReverseApprove]),
            Declaration(ManualReceiptReversalWorkDecisionCapabilityId, "finance-manual-receipt-reversal-work-decision",
                "/onaylarim/finance.manual-receipt-reversal.v1/:approvalId", "F-MANUAL-RECEIPT-REVERSAL-WORK-DECISION",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, [FinancePermissionNames.ReverseApprove]),
            Declaration(CashReceiptWorkDecisionCapabilityId, "finance-cash-receipt-work-decision",
                "/onaylarim/finance.cash-receipt.v1/:approvalId", "F-CASH-RECEIPT-WORK-DECISION",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, [FinancePermissionNames.ReceiptApprove]),
            Declaration(ExpenseClaimWorkDecisionCapabilityId, "finance-expense-claim-work-decision",
                "/onaylarim/finance.expense-claim.v1/:approvalId", "F-EXPENSE-CLAIM-WORK-DECISION",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, [FinanceExpenseClaimPermissionsV1.Approve]),
            Declaration(RecordedExpensePaymentWorkDecisionCapabilityId, "finance-recorded-expense-payment-work-decision",
                "/onaylarim/finance.recorded-expense-payment.v1/:approvalId", "F-RECORDED-EXPENSE-PAYMENT-WORK-DECISION",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, [FinancePermissionNames.ExpensePaymentApprove]),
            Declaration(CashTransferWorkDecisionCapabilityId, "finance-cash-transfer-work-decision",
                "/onaylarim/finance.cash-transfer.v1/:approvalId", "F-CASH-TRANSFER-WORK-DECISION",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, [FinancePermissionNames.CashTransferApprove]),
            Declaration(CreditMovementWorkDecisionCapabilityId, "finance-credit-movement-work-decision",
                "/onaylarim/finance.credit-movement.v1/:approvalId", "F-CREDIT-MOVEMENT-WORK-DECISION",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, [ErpPermissions.FinanceCreditsApprove]),
            Declaration(CashExchangeBookValueWorkDecisionCapabilityId, "finance-cash-exchange-book-value-work-decision",
                "/onaylarim/finance.cash-exchange-book-value.v1/:approvalId", "F-CASH-EXCHANGE-BOOK-VALUE-WORK-DECISION",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, [CashExchangeBookValuePermissionsV1.Approve]),
            Declaration(BankCreditLimitWorkDecisionCapabilityId, "finance-bank-credit-limit-work-decision",
                "/onaylarim/finance.bank-credit-limit.v1/:approvalId", "F-BANK-CREDIT-LIMIT-WORK-DECISION",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, [ErpPermissions.FinanceCreditsApprove]),
            Declaration(OpeningBalanceWorkDecisionCapabilityId, "finance-opening-balance-work-decision",
                "/onaylarim/finance.opening-balance.v1/:approvalId", "F-OPENING-BALANCE-WORK-DECISION",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, [ErpPermissions.FinanceOpeningBalancesApprove]),
            Declaration(OpeningBalanceReversalWorkDecisionCapabilityId, "finance-opening-balance-reversal-work-decision",
                "/onaylarim/finance.opening-balance-reversal.v1/:approvalId", "F-OPENING-BALANCE-REVERSAL-WORK-DECISION",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, [ErpPermissions.FinanceOpeningBalancesApprove]),
            Declaration(ExpensePaymentWorkDecisionCapabilityId, "finance-expense-payment-work-decision",
                "/onaylarim/finance.expense-payment.v1/:approvalId", "F-EXPENSE-PAYMENT-WORK-DECISION",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, [FinancePermissionNames.ExpensePaymentApprove]),
            bankAccounts,
            Declaration(BankAccountProposeCapabilityId, BankAccountProposeRouteId, BankAccountProposeRoutePath,
                BankAccountProposeScreenId, ShellCapabilityRoutePrecedence.Static, [ErpPermissions.FinanceBankAccountPropose]),
            // The approval is a control on the list: the list's route and access, plus the approve name.
            bankAccounts with
            {
                CapabilityId = BankAccountApproveCapabilityId,
                ParentCapabilityId = BankAccountListCapabilityId,
                RequiredPermissions = [ErpPermissions.FinanceBankAccountRead, ErpPermissions.FinanceBankAccountApprove],
            },
            Declaration(ManualBankPaymentListCapabilityId, ManualBankPaymentListRouteId,
                ManualBankPaymentListRoutePath, ManualBankPaymentListScreenId,
                ShellCapabilityRoutePrecedence.Static, [FinancePermissionNames.ManualBankPaymentDraftRead]),
            Declaration(ManualBankPaymentCreateCapabilityId, ManualBankPaymentCreateRouteId,
                ManualBankPaymentCreateRoutePath, ManualBankPaymentCreateScreenId,
                ShellCapabilityRoutePrecedence.Static, [FinancePermissionNames.ManualBankPaymentDraftSave]),
            manualBankPaymentDetail,
            manualBankPaymentDetail with
            {
                CapabilityId = ManualBankPaymentApproveCapabilityId,
                ParentCapabilityId = ManualBankPaymentDetailCapabilityId,
                RequiredPermissions =
                    [FinancePermissionNames.ManualBankPaymentDraftRead, FinancePermissionNames.ManualBankPaymentApprove],
            },
            manualBankPaymentDetail with
            {
                CapabilityId = ManualBankPaymentRecordCapabilityId,
                ParentCapabilityId = ManualBankPaymentDetailCapabilityId,
                RequiredPermissions =
                [
                    FinancePermissionNames.ManualBankPaymentDraftRead,
                    FinancePermissionNames.ManualBankPaymentRecord,
                    ErpPermissions.AccountingPeriodsRead,
                ],
            },
            manualBankPaymentDetail with
            {
                CapabilityId = ManualBankPaymentReverseProposeCapabilityId,
                ParentCapabilityId = ManualBankPaymentDetailCapabilityId,
                RequiredPermissions =
                    [FinancePermissionNames.ManualBankPaymentDraftRead, FinancePermissionNames.PaymentReversePropose],
            },
            manualBankPaymentDetail with
            {
                CapabilityId = ManualBankPaymentReverseApproveCapabilityId,
                ParentCapabilityId = ManualBankPaymentDetailCapabilityId,
                RequiredPermissions =
                [
                    FinancePermissionNames.ManualBankPaymentDraftRead,
                    FinancePermissionNames.PaymentReverseApprove,
                    ErpPermissions.AccountingPeriodsRead,
                ],
            },
            // FNS-D25: the workspace lists; each command is a control of it under its own narrow name.
            expensePayments,
            expensePayments with
            {
                CapabilityId = ExpensePaymentDraftCapabilityId,
                ParentCapabilityId = ExpensePaymentWorkspaceCapabilityId,
                RequiredPermissions =
                    [FinancePermissionNames.ExpensePaymentDraftRead, FinancePermissionNames.ExpensePaymentDraftSave],
            },
            expensePayments with
            {
                CapabilityId = ExpensePaymentApproveCapabilityId,
                ParentCapabilityId = ExpensePaymentWorkspaceCapabilityId,
                RequiredPermissions =
                    [FinancePermissionNames.ExpensePaymentDraftRead, FinancePermissionNames.ExpensePaymentApprove],
            },
            expensePayments with
            {
                CapabilityId = ExpensePaymentRecordCapabilityId,
                ParentCapabilityId = ExpensePaymentWorkspaceCapabilityId,
                RequiredPermissions =
                [
                    FinancePermissionNames.ExpensePaymentDraftRead,
                    FinancePermissionNames.ExpensePaymentRecord,
                    ErpPermissions.AccountingPeriodsRead,
                ],
            },
            Declaration(AllocationListCapabilityId, AllocationListRouteId, AllocationListRoutePath,
                AllocationListScreenId, ShellCapabilityRoutePrecedence.Static,
                [FinancePermissionNames.AllocationRead]),
            Declaration(AllocationListCapabilityId, AllocationListRouteId, AllocationListRoutePath,
                AllocationListScreenId, ShellCapabilityRoutePrecedence.Static,
                [FinancePermissionNames.AllocationRead]) with
            {
                CapabilityId = AllocationWriteCapabilityId,
                ParentCapabilityId = AllocationListCapabilityId,
                RequiredPermissions = [FinancePermissionNames.AllocationRead, FinancePermissionNames.AllocationWrite],
            },
            // FI04: route visibility is metadata-read only. Amount disclosure remains the endpoint's separate
            // finance.open-items.amount.read decision and must not become a shell/navigation gate.
            Declaration(OpenItemListCapabilityId, OpenItemListRouteId, OpenItemListRoutePath,
                OpenItemListScreenId, ShellCapabilityRoutePrecedence.Static,
                [FinancePermissionNames.OpenItemRead]),
            Declaration(OpenItemDetailCapabilityId, OpenItemDetailRouteId, OpenItemDetailRoutePath,
                OpenItemDetailScreenId, ShellCapabilityRoutePrecedence.ParameterizedAfterStatic,
                [FinancePermissionNames.OpenItemRead]),
            // B-05 (KLN-D3): the same party-ledger read from Muhasebe and from Cari; amounts are the endpoint's call.
            Declaration(PartyLedgerAccountingCapabilityId, PartyLedgerAccountingRouteId, PartyLedgerAccountingRoutePath,
                PartyLedgerAccountingScreenId, ShellCapabilityRoutePrecedence.Static,
                [FinancePermissionNames.PartyLedgerRead]),
            Declaration(PartyLedgerCariCapabilityId, PartyLedgerCariRouteId, PartyLedgerCariRoutePath,
                PartyLedgerCariScreenId, ShellCapabilityRoutePrecedence.Static,
                [FinancePermissionNames.PartyLedgerRead]),
            // 1.10 (FNS-D27 / FNS-D27a; one step, FNS-D56 / FNS-D57(3)): an approver changes a limit in one step or
            // decides another person's proposal (the server and the database refuse a self-decision of a proposal).
            creditLimits,
            creditLimits with
            {
                CapabilityId = CreditLimitProposeCapabilityId,
                ParentCapabilityId = CreditLimitListCapabilityId,
                RequiredPermissions = [ErpPermissions.FinanceCreditLimitsRead, ErpPermissions.FinanceCreditLimitsPropose],
            },
            creditLimits with
            {
                CapabilityId = CreditLimitApproveCapabilityId,
                ParentCapabilityId = CreditLimitListCapabilityId,
                RequiredPermissions = [ErpPermissions.FinanceCreditLimitsRead, ErpPermissions.FinanceCreditLimitsApprove],
            },
            // 1.12 (FNS-D57): one step; recording, changing and releasing are one control under the record name.
            collaterals,
            collaterals with
            {
                CapabilityId = CollateralRecordCapabilityId,
                ParentCapabilityId = CollateralListCapabilityId,
                RequiredPermissions = [ErpPermissions.FinanceCollateralsRead, ErpPermissions.FinanceCollateralsRecord],
            },
            // 1.13 (FNS-D23): the specialist proposes; a manager other than the proposer approves or rejects.
            openingBalances,
            openingBalances with
            {
                CapabilityId = OpeningBalanceProposeCapabilityId,
                ParentCapabilityId = OpeningBalanceListCapabilityId,
                RequiredPermissions =
                    [ErpPermissions.FinanceOpeningBalancesRead, ErpPermissions.FinanceOpeningBalancesPropose],
            },
            openingBalances with
            {
                CapabilityId = OpeningBalanceApproveCapabilityId,
                ParentCapabilityId = OpeningBalanceListCapabilityId,
                RequiredPermissions =
                    [ErpPermissions.FinanceOpeningBalancesRead, ErpPermissions.FinanceOpeningBalancesApprove],
            },
            // 1.11 (FNS-D24): one transaction per transfer; the commit also needs the Accounting period read.
            cashTransfers,
            cashTransfers with
            {
                CapabilityId = CashTransferCommitCapabilityId,
                ParentCapabilityId = CashTransferWorkspaceCapabilityId,
                RequiredPermissions =
                [
                    FinancePermissionNames.CashTransferRead,
                    FinancePermissionNames.CashTransferCommit,
                    ErpPermissions.AccountingPeriodsRead,
                ],
            },
            // 1.35 (E-18; API-30): the cash account master; each proposal is a control of the list under its own
            // existing narrow name. Approval and rejection stay the Work inbox decision routes below.
            cashAccounts,
            cashAccounts with
            {
                CapabilityId = CashAccountProposeCapabilityId,
                ParentCapabilityId = CashAccountListCapabilityId,
                RequiredPermissions = [ErpPermissions.FinanceCashAccountRead, ErpPermissions.FinanceCashAccountPropose],
            },
            cashAccounts with
            {
                CapabilityId = CashAccountPassivationProposeCapabilityId,
                ParentCapabilityId = CashAccountListCapabilityId,
                RequiredPermissions =
                    [ErpPermissions.FinanceCashAccountRead, ErpPermissions.FinanceCashAccountPassivationPropose],
            },
            cashAccounts with
            {
                CapabilityId = CashAccountReactivationProposeCapabilityId,
                ParentCapabilityId = CashAccountListCapabilityId,
                RequiredPermissions =
                    [ErpPermissions.FinanceCashAccountRead, ErpPermissions.FinanceCashAccountReactivationPropose],
            },
            // 1.36 (H-2; FNS-D204): the treasury desk under the existing treasury ledger balance read.
            Declaration(TreasuryDeskCapabilityId, TreasuryDeskRouteId, TreasuryDeskRoutePath, TreasuryDeskScreenId,
                ShellCapabilityRoutePrecedence.Static, [ErpPermissions.FinanceTreasuryBalanceRead]),
            Declaration("finance.credit-account.work-decision", "finance.credit-account-work-decision",
                "/onaylarim/finance.credit-account.v1/:approvalId", "W-FIN-CREDIT-ACCOUNT-01",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, [ErpPermissions.FinanceCreditsApprove]),
            Declaration("finance.cash-account.work-decision", "finance.cash-account-work-decision",
                "/onaylarim/finance.cash-account.v1/:approvalId", "W-FIN-CASH-ACCOUNT-01",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, [ErpPermissions.FinanceCashAccountApprove]),
            Declaration("finance.cash-account-passivation.work-decision", "finance.cash-account-passivation-work-decision",
                "/onaylarim/finance.cash-account-passivation.v1/:approvalId", "W-FIN-CASH-ACCOUNT-PASSIVATION-01",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, [ErpPermissions.FinanceCashAccountPassivationApprove]),
            Declaration("finance.cash-account-reactivation.work-decision", "finance.cash-account-reactivation-work-decision",
                "/onaylarim/finance.cash-account-reactivation.v1/:approvalId", "W-FIN-CASH-ACCOUNT-REACTIVATION-01",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, [ErpPermissions.FinanceCashAccountReactivationApprove]),
        ];
    }

    // Finance records are one company's and have no site dimension: a single company, company-wide.
    private static ShellCapabilityDeclaration Declaration(string capabilityId, string routeId, string routePath,
        string screenId, ShellCapabilityRoutePrecedence precedence, IReadOnlyCollection<string> permissions) =>
        new ShellCapabilityDeclaration(capabilityId, routeId, routePath, screenId, precedence,
            ShellCapabilityContextRequirement.SingleCompany, ShellCapabilityScopeRequirement.CompanyWide, permissions,
            ImplementationAvailable: true);
}
