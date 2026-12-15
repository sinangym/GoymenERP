namespace GoymenERP.Modules.Finance.Contracts;

/// <summary>
/// The Finance owner's technical permission names for the manual receipt (FIN-T04b; the backend
/// owner's mapping, Business #254 5654539215). A name here grants nothing: the central registry makes
/// it known, a human assigns it.
/// <para>
/// <see cref="Record"/> (FIN-T05a): Ö4 (Sinan #66 5722637822) answers the "who may record" part of OPEN-009
/// for a realized routine receipt — one narrow authorised operator, no second approval, no amount
/// threshold (card #66 5743678389). The central registry now knows the name, so the port MEASURES it: an
/// actor without it is Denied, not Unavailable. A name is still not a grant — nobody holds it until a human
/// assigns it. Legacy direct Reverse has no name; FIN-T06 uses the separately declared
/// propose/approve permissions and enforces maker≠checker (Ö4).
/// </para>
/// </summary>
public static class FinancePermissionNames
{
    public const string DraftSave = "finance.manual-receipt.draft.save";
    public const string DraftRead = "finance.manual-receipt.draft.read";
    public const string AmountRead = "finance.manual-receipt.amount.read";
    public const string Record = "finance.manual-receipt.record";

    // FIN-T06 / B1: declaration only. Action mapping and central permission
    // registration remain unavailable until the Cari-owned authority tuple lands.
    public const string ReversePropose = "finance.manual-receipt.reverse.propose";

    public const string ReverseApprove = "finance.manual-receipt.reverse.approve";

    // E-35 / FNS-D210: approving or rejecting a recorded receipt (today: a cash receipt, FNS-D207/D211). Shared by bank and
    // cash receipts. Registered only; the grant is a human gate.
    public const string ReceiptApprove = "finance.manual-receipt.approve";

    // R47 / PLAN-48H-20260923-01: owner declarations only. They are deliberately not mapped from
    // FinanceAction until the central permission catalog and authority tuple land together. A name
    // here grants nothing and cannot make an endpoint available.
    public const string ManualBankPaymentDraftSave = "finance.manual-bank-payment.draft.save";
    public const string ManualBankPaymentDraftRead = "finance.manual-bank-payment.draft.read";
    public const string ManualBankPaymentApprove = "finance.manual-bank-payment.approve";
    public const string ManualBankPaymentRecord = "finance.manual-bank-payment.record";

    // FNS-D25 (API-25): the payment not tied to a party. Registration only; a human grants them, and the
    // approver must be a different user from the preparer.
    public const string ExpensePaymentDraftSave = "finance.expense-payment.draft.save";
    public const string ExpensePaymentDraftRead = "finance.expense-payment.draft.read";
    public const string ExpensePaymentApprove = "finance.expense-payment.approve";
    public const string ExpensePaymentRecord = "finance.expense-payment.record";

    // FNS-D24 (API-32/34): the transfer between two treasury accounts. Registration only; a human grants them.
    public const string CashTransferRead = "finance.cash-transfers.read";
    public const string CashTransferCommit = "finance.cash-transfers.commit";

    // FNS-D208 / FNS-D210 / FNS-D221: approving or rejecting a RECORDED virman, same currency or currency exchange (record
    // first, then a different person decides; a rejection writes its own reversal, FNS-D213/D215). Registered only; the
    // grant is a human gate.
    public const string CashTransferApprove = "finance.cash-transfers.approve";

    // API-23: maker-checker reversal of a recorded outgoing payment. Registration only; a human grants them, and the
    // approver must be a different user from the proposer.
    public const string PaymentReversePropose = "finance.manual-bank-payment.reverse.propose";
    public const string PaymentReverseApprove = "finance.manual-bank-payment.reverse.approve";

    // F-03 technical declaration only. Central registration and every real grant remain separate.
    public const string AllocationWrite = "finance.allocation.write";
    // Sinan #66/5916282504: viewing/reopening is independent from create/release.
    public const string AllocationRead = "finance.allocation.read";

    // DEC-FIN-016 first release (customer cheque / note portfolio). Owner declarations: the central registry must know
    // them before the port measures them (until then every portfolio call is Unavailable, 503), and a human grants them.
    // Collect is the only one with a money effect (one recorded receipt source, one money event); it also needs the
    // caller's accounting.periods.read (the occurredOn period rule) and finance.bank-account.read (the bank read).
    public const string CustomerInstrumentRead = "finance.customer-instrument.read";
    public const string CustomerInstrumentAmountRead = "finance.customer-instrument.amount.read";
    public const string CustomerInstrumentReceive = "finance.customer-instrument.receive";
    public const string CustomerInstrumentStatusChange = "finance.customer-instrument.status.change";
    public const string CustomerInstrumentCollect = "finance.customer-instrument.collect";

    // P2-f1a (SINAN-CEVAP 7555933914 items 1 and 2): endorsing a customer instrument to a supplier. One party fact closes
    // the customer's receivable and the supplier's debt (no bank movement); it also needs accounting.periods.read for
    // the endorsement date's period rule. Registered centrally, not granted.
    public const string CustomerInstrumentEndorse = "finance.customer-instrument.endorse";

    // P2-f1b (FNS-D134; SINAN-CEVAP 7555933914 item 3): the given (own) cheque / note register. Owner declarations: the
    // central registry knows them (ErpPermissions); a human grants them. Issue closes the supplier's debt (one party
    // fact), Pay is the one bank outflow (it also needs accounting.periods.read for the period rule), and the status
    // change (return / cancel) reverses the issue's debt effect once.
    public const string GivenInstrumentRead = "finance.given-instrument.read";
    public const string GivenInstrumentAmountRead = "finance.given-instrument.amount.read";
    public const string GivenInstrumentIssue = "finance.given-instrument.issue";
    public const string GivenInstrumentPay = "finance.given-instrument.pay";
    public const string GivenInstrumentStatusChange = "finance.given-instrument.status.change";

    // First-release party ledger (cari hesap ekstresi): a READ only. Its own names because it shows facts no other read
    // shows together (admitted open items have no read of their own) — owner declarations: until the central registry
    // knows them the port answers Unavailable (503), and a human grants them. Every amount, total and balance of the
    // ledger needs the amount read as well.
    public const string PartyLedgerRead = "finance.party-ledger.read";
    public const string PartyLedgerAmountRead = "finance.party-ledger.amount.read";

    // FI04-READ-01 (#66/6140298123): independent open-item metadata and amount disclosure reads.
    // Declarations grant nothing; the central registry and every human role assignment remain separate.
    public const string OpenItemRead = "finance.open-items.read";
    public const string OpenItemAmountRead = "finance.open-items.amount.read";

    // AI-D43 (WP-A3c): the treasury account balance from the internal Finance ledger. Its own narrow read: who may see
    // a kasa/banka balance is not decided by holding an account-master or transfer read. Registered, granted to no role.
    public const string TreasuryBalanceRead = "finance.treasury-balance.read";
}
