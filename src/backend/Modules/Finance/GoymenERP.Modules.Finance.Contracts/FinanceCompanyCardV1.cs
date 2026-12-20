using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Finance.Contracts;

/// <summary>
/// FNS-D201 (E-42; FNS-D9, DEC-FIN-015): company credit card tracking — the card and its limit, each spend (slip), the
/// bank's statement and the statement payment, each its own record. Registration only: no role, seed or grant (human
/// gate). A spend and a statement move no money; the bank outflow is the existing recorded bank expense payment, which a
/// statement payment only links (no second movement).
/// </summary>
public static class FinanceCompanyCardPermissionsV1
{
    public const string Read = "finance.company-cards.read";
    public const string Propose = "finance.company-cards.propose";
    public const string Approve = "finance.company-cards.approve";
    public const string Record = "finance.company-cards.record";
}

[JsonConverter(typeof(JsonStringEnumConverter<FinanceCompanyCardStatusV1>))]
public enum FinanceCompanyCardStatusV1
{
    Active = 1,
    Closed = 2,
}

/// <summary>Opens a card, changes its limit or closes it; another user approves (SINAN-CEVAP #1189 7872683579 item 1).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<FinanceCompanyCardProposalKindV1>))]
public enum FinanceCompanyCardProposalKindV1
{
    Open = 1,
    ChangeLimit = 2,
    Close = 3,
}

[JsonConverter(typeof(JsonStringEnumConverter<FinanceCompanyCardProposalStatusV1>))]
public enum FinanceCompanyCardProposalStatusV1
{
    Proposed = 1,
    Approved = 2,
    Rejected = 3,
}

[JsonConverter(typeof(JsonStringEnumConverter<FinanceCompanyCardSpendStatusV1>))]
public enum FinanceCompanyCardSpendStatusV1
{
    Recorded = 1,
    Cancelled = 2,
}

public static class FinanceCompanyCardCodesV1
{
    public const string RequestInvalid = "finance_company_card_request_invalid";
    public const string BankNotAvailable = "finance_company_card_bank_not_available";
    public const string CardExists = "finance_company_card_exists";
    public const string CardNotFound = "finance_company_card_not_found";
    public const string CardNotActive = "finance_company_card_not_active";
    public const string AlreadyPending = "finance_company_card_proposal_already_pending";
    public const string ProposalNotFound = "finance_company_card_proposal_not_found";
    public const string NotPending = "finance_company_card_proposal_not_pending";
    public const string ApproverIsProposer = "finance_approver_is_proposer";
    public const string CardHasOpenBalance = "finance_company_card_has_open_balance";
    public const string ExpenseItemInvalid = "finance_company_card_expense_item_invalid";
    /// <summary>#1495 review B P2-1: the card statement payment type is the closing of the card debt, never a slip's expense.</summary>
    public const string ExpenseItemIsStatementPayment = "finance_company_card_expense_item_is_statement_payment";
    public const string SpendNotFound = "finance_company_card_spend_not_found";
    public const string SpendNotRecorded = "finance_company_card_spend_not_recorded";
    public const string SpendOnStatement = "finance_company_card_spend_on_statement";
    public const string NoSpendsToStatement = "finance_company_card_no_spends_to_statement";
    public const string DueBeforeStatement = "finance_company_card_due_before_statement";
    public const string StatementNotFound = "finance_company_card_statement_not_found";
    public const string PaymentNotFound = "finance_company_card_payment_not_found";
    public const string PaymentNotBankRecorded = "finance_company_card_payment_not_bank_recorded";
    public const string PaymentCurrencyMismatch = "finance_company_card_payment_currency_mismatch";
    public const string PaymentBeforeStatement = "finance_company_card_payment_before_statement";
    public const string PaymentAlreadyLinked = "finance_company_card_payment_already_linked";
    public const string PaymentExceedsBalance = "finance_company_card_payment_exceeds_balance";
    public const string PaymentBankAccountNotAvailable = "finance_company_card_payment_bank_account_not_available";
    public const string PaymentFromOtherAccount = "finance_company_card_payment_from_other_account";
    public const string PaymentAwaitingApproval = "finance_company_card_payment_awaiting_approval";
    public const string PaymentNotStatementItem = "finance_company_card_payment_not_statement_item";
    public const string PayableNotFound = "finance_company_card_payable_not_found";
    public const string PayableNotEligible = "finance_company_card_payable_not_eligible";
    public const string PayableExceedsOutstanding = "finance_company_card_payable_exceeds_outstanding";
    public const string PayableBusy = "finance_company_card_payable_busy";
    /// <summary>KK-1b: an invoice cancellation or a balance transfer refuses an item a company card payment ever touched.</summary>
    public const string OpenItemHasCardPayment = "finance_open_item_has_card_payment";
    public const string SpendDateInvalid = "finance_company_card_spend_date_invalid";
    /// <summary>KK-1c: a foreign payable is closed by card only with the Settings rate source (its exchange difference is named).</summary>
    public const string RateSourceUnavailable = "finance_company_card_rate_source_unavailable";
    public const string StatementExists = "finance_company_card_statement_exists";
    public const string VersionConflict = "version_conflict";
    public const string Unavailable = "finance_company_card_unavailable";
}

/// <summary>
/// Open: every card field and the limit (no expected version); ChangeLimit: the new limit and the card's expected version;
/// Close: the expected version. The payment bank account is our approved, money-movement-eligible treasury bank account in
/// the card's currency from which the bank collects the statement; only a recorded bank expense payment from that account
/// pays a statement. Only the last four digits of the card number are ever stored (never the full number).
/// The limit is the bank's figure, exact positive decimal text in the card's currency.
/// </summary>
public sealed record ProposeFinanceCompanyCardV1(
    Guid ProposalId,
    FinanceCompanyCardProposalKindV1 Kind,
    Guid CardId,
    string? CardExpectedVersion,
    Guid? BankPartyId,
    Guid? BankCompanyAccountId,
    Guid? PaymentBankAccountId,
    string? Label,
    string? LastFour,
    Guid? CurrencyId,
    string? LimitAmount,
    string Reason);

public sealed record DecideFinanceCompanyCardProposalV1(string ExpectedVersion, string? Reason);

/// <summary>
/// One spend (slip) on an active card: its document, the spender (a user id) and the expense type are mandatory
/// (FNS-D9). It moves no money; above the card limit it is recorded and the answer says so (DBS analogy, #1189 7872288211).
/// </summary>
public sealed record RecordFinanceCompanyCardSpendV1(Guid SpendId, Guid CardId, DateOnly SpentOn, string Amount,
    string DocumentReference, string SpenderUserId, Guid ExpenseItemId, string? Description);

/// <summary>
/// KK-1b (SINAN-CEVAP Issue #1189 7872683579 item 2): a supplier invoice paid by the company card. The supplier's payable open
/// item (at its expected version, in the card's currency, open, never transferred, without a live DBS assignment and without a
/// booking exchange rate) closes by the amount
/// and the amount becomes card debt; no money moves until the bank's statement is paid. The expense stays on the invoice.
/// </summary>
public sealed record RecordFinanceCompanyCardPayableSpendV1(Guid SpendId, Guid CardId, DateOnly SpentOn, string Amount,
    string DocumentReference, string SpenderUserId, Guid PayableOpenItemId, string PayableExpectedVersion, string? Description);

/// <summary>Cancels a spend that is not on a statement yet; the reason is stated.</summary>
public sealed record CancelFinanceCompanyCardSpendV1(string ExpectedVersion, string Reason);

/// <summary>
/// The bank's statement as the user reads it from the bank (statement and due dates, reference): every recorded spend of
/// the card up to the statement date not yet on a statement joins it; the total is the backend's sum. No cut-off, due or
/// late-payment rule is chosen here (NEEDS-SINAN).
/// </summary>
public sealed record CreateFinanceCompanyCardStatementV1(Guid StatementId, Guid CardId, string CardExpectedVersion,
    DateOnly StatementDate, DateOnly DueDate, string? Reference);

/// <summary>
/// Links one recorded bank expense payment (the bank outflow) to the statement, made after the statement, in the card's
/// currency, for no more than the statement's open balance; one payment links once. Partial payment is allowed.
/// </summary>
public sealed record PayFinanceCompanyCardStatementV1(Guid StatementId, string StatementExpectedVersion, Guid ExpensePaymentId);

public sealed record FinanceCompanyCardViewV1(
    Guid Id,
    Guid CompanyId,
    Guid BankPartyId,
    Guid BankCompanyAccountId,
    Guid PaymentBankAccountId,
    string Label,
    string LastFour,
    Guid CurrencyId,
    string LimitAmount,
    string UsedAmount,
    string RemainingAmount,
    bool ExceedsLimit,
    FinanceCompanyCardStatusV1 Status,
    string Version);

public sealed record FinanceCompanyCardProposalViewV1(
    Guid Id,
    Guid CompanyId,
    Guid CardId,
    FinanceCompanyCardProposalKindV1 Kind,
    Guid BankPartyId,
    Guid BankCompanyAccountId,
    Guid PaymentBankAccountId,
    string Label,
    string LastFour,
    Guid CurrencyId,
    string? LimitAmount,
    string? CardExpectedVersion,
    string Reason,
    FinanceCompanyCardProposalStatusV1 Status,
    bool IsOwnProposal,
    DateTimeOffset ProposedAtUtc,
    DateTimeOffset? DecidedAtUtc,
    string? DecisionReason,
    string Version);

public sealed record FinanceCompanyCardSpendViewV1(
    Guid Id,
    Guid CompanyId,
    Guid CardId,
    DateOnly SpentOn,
    string Amount,
    string DocumentReference,
    string SpenderUserId,
    Guid? ExpenseItemId,
    Guid? PayableOpenItemId,
    string? Description,
    Guid? StatementId,
    FinanceCompanyCardSpendStatusV1 Status,
    string? CancelReason,
    string Version);

public sealed record FinanceCompanyCardStatementPaymentViewV1(Guid ExpensePaymentId, string Amount, bool Effective,
    DateTimeOffset LinkedAtUtc);

public sealed record FinanceCompanyCardStatementViewV1(
    Guid Id,
    Guid CompanyId,
    Guid CardId,
    DateOnly StatementDate,
    DateOnly DueDate,
    string? Reference,
    string TotalAmount,
    string PaidAmount,
    string OpenAmount,
    bool IsPaid,
    IReadOnlyList<FinanceCompanyCardStatementPaymentViewV1> Payments,
    string Version);

public sealed record FinanceCompanyCardCommandResultV1(
    CommandOutcome Outcome,
    string? Code,
    FinanceCompanyCardProposalViewV1? Proposal = null,
    FinanceCompanyCardViewV1? Card = null,
    FinanceCompanyCardSpendViewV1? Spend = null,
    FinanceCompanyCardStatementViewV1? Statement = null,
    bool Replayed = false,
    string? OriginalCorrelationId = null);

/// <remarks>KK-2: <see cref="Currencies"/> is the bank-credit money candidate list a proposal is checked against;
/// <see cref="PaymentAccounts"/> names the payment accounts the listed cards and proposals use and, for a caller who may propose,
/// every approved money-movement-eligible bank account; <see cref="PartyDisplays"/> is the Cari owner's presentation of the
/// issuing banks (a party Cari does not answer is absent).</remarks>
public sealed record FinanceCompanyCardWorkspaceV1(IReadOnlyList<FinanceCompanyCardViewV1> Cards,
    IReadOnlyList<FinanceCompanyCardProposalViewV1> PendingProposals, IReadOnlyList<FinanceCompanyCardCurrencyV1> Currencies,
    IReadOnlyList<FinanceCompanyCardPaymentAccountV1> PaymentAccounts, IReadOnlyList<FinanceCompanyCardPartyDisplayV1> PartyDisplays);

/// <remarks>KK-2: the record candidates are filled only for a caller who may record card slips: <see cref="ExpenseItems"/>
/// (Settings' expense types, the statement payment type marked), <see cref="StatementPayments"/> (recorded, approved bank
/// expense payments of the statement payment type from the card's payment account, in its currency, not yet linked) and,
/// when the caller may also read party ledger amounts, <see cref="PayableItems"/> (open native-currency payables in the card
/// currency the payable spend command would accept). Each list is capped at
/// <see cref="FinanceCompanyCardDetailLimitsV1.MaximumCandidates"/>; the commands check every rule again.</remarks>
public sealed record FinanceCompanyCardDetailV1(FinanceCompanyCardViewV1 Card, IReadOnlyList<FinanceCompanyCardSpendViewV1> Spends,
    IReadOnlyList<FinanceCompanyCardStatementViewV1> Statements, IReadOnlyList<FinanceCompanyCardProposalViewV1> Proposals,
    IReadOnlyList<FinanceCompanyCardExpenseItemV1> ExpenseItems, IReadOnlyList<FinanceCompanyCardPayableItemV1> PayableItems,
    IReadOnlyList<FinanceCompanyCardStatementPaymentCandidateV1> StatementPayments, bool CandidatesTruncated,
    IReadOnlyList<FinanceCompanyCardPartyDisplayV1> PartyDisplays);

public static class FinanceCompanyCardDetailLimitsV1
{
    /// <summary>The most candidates of each kind one detail read returns (a screen bound, not a business rule).</summary>
    public const int MaximumCandidates = 200;
}

public sealed record FinanceCompanyCardCurrencyV1(Guid CurrencyId, string Code, string DisplayLabel);

public sealed record FinanceCompanyCardPaymentAccountV1(Guid BankAccountId, Guid CurrencyId, string DisplayName);

public sealed record FinanceCompanyCardPartyDisplayV1(Guid PartyId, string Code, string LegalName, string? TradeName);

public sealed record FinanceCompanyCardExpenseItemV1(Guid ExpenseItemId, string Code, string? DisplayName, bool IsCardStatementPayment);

public sealed record FinanceCompanyCardPayableItemV1(Guid OpenItemId, Guid PartyId, Guid CompanyAccountId, string OutstandingAmount,
    DateOnly EconomicDate, DateOnly? DueOn, string Version);

public sealed record FinanceCompanyCardStatementPaymentCandidateV1(Guid ExpensePaymentId, string Amount, DateOnly OccurredOn,
    DateTimeOffset RecordedAtUtc, string? Reference);

public interface IFinanceCompanyCardServiceV1
{
    Task<ReadResult<FinanceCompanyCardWorkspaceV1>> WorkspaceAsync(FinanceContext context, CancellationToken cancellationToken);

    Task<ReadResult<FinanceCompanyCardDetailV1>> CardAsync(FinanceContext context, Guid cardId, CancellationToken cancellationToken);

    Task<FinanceCompanyCardCommandResultV1> ProposeAsync(FinanceContext context, CommandMetadata metadata,
        ProposeFinanceCompanyCardV1 request, CancellationToken cancellationToken);

    Task<FinanceCompanyCardCommandResultV1> ApproveAsync(FinanceContext context, CommandMetadata metadata, Guid proposalId,
        DecideFinanceCompanyCardProposalV1 request, CancellationToken cancellationToken);

    Task<FinanceCompanyCardCommandResultV1> RejectAsync(FinanceContext context, CommandMetadata metadata, Guid proposalId,
        DecideFinanceCompanyCardProposalV1 request, CancellationToken cancellationToken);

    Task<FinanceCompanyCardCommandResultV1> RecordSpendAsync(FinanceContext context, CommandMetadata metadata,
        RecordFinanceCompanyCardSpendV1 request, CancellationToken cancellationToken);

    Task<FinanceCompanyCardCommandResultV1> RecordPayableSpendAsync(FinanceContext context, CommandMetadata metadata,
        RecordFinanceCompanyCardPayableSpendV1 request, CancellationToken cancellationToken);

    Task<FinanceCompanyCardCommandResultV1> CancelSpendAsync(FinanceContext context, CommandMetadata metadata, Guid spendId,
        CancelFinanceCompanyCardSpendV1 request, CancellationToken cancellationToken);

    Task<FinanceCompanyCardCommandResultV1> CreateStatementAsync(FinanceContext context, CommandMetadata metadata,
        CreateFinanceCompanyCardStatementV1 request, CancellationToken cancellationToken);

    Task<FinanceCompanyCardCommandResultV1> PayStatementAsync(FinanceContext context, CommandMetadata metadata,
        PayFinanceCompanyCardStatementV1 request, CancellationToken cancellationToken);
}
