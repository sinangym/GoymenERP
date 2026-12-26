using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Finance.Contracts;

/// <summary>
/// AG-078 extension: publication of an already recorded company
/// card fact on the Finance outbox, in the same save as the fact, once per fact (the outbox key is company, event type, spend id
/// and spend version). A cancellation publishes its own counter event; nothing is updated or deleted. Like
/// <see cref="FinancePartyMovementEventsV1"/> it carries no account code, no debit / credit side and no journal instruction:
/// Accounting owns its approved mapping. The card statement's payment is a recorded bank expense payment and has its own
/// Accounting source (finance.expense-payment.recorded.v1); it is not published here.
/// </summary>
public static class FinanceCompanyCardEventsV1
{
    public const int SchemaVersion = 1;

    /// <summary>An expense slip paid by the company card (the card debt grows; no money moves).</summary>
    public const string SpendRecorded = "finance.company-card.spend-recorded.v1";

    /// <summary>KK-1b: a supplier invoice paid by the card — the supplier's payable closes by the amount and becomes card debt.</summary>
    public const string PayableSpendRecorded = "finance.company-card.payable-spend-recorded.v1";

    /// <summary>The counter of either spend before it reached a statement (a payable spend returns the supplier's payable).</summary>
    public const string SpendCancelled = "finance.company-card.spend-cancelled.v1";

    public const string SpendSourceKind = "company-card-spend";
}

/// <summary>What a card spend paid.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<FinanceCompanyCardSpendKindV1>))]
public enum FinanceCompanyCardSpendKindV1
{
    /// <summary>An expense slip of a Settings expense type.</summary>
    Expense = 1,

    /// <summary>A supplier's payable open item (KK-1b).</summary>
    SupplierPayable = 2,
}

/// <summary>
/// KK-1b: the supplier payable a card spend closed — the open item, its owner source (the purchase invoice), the supplier and
/// account, and the item version after the spend (or after the cancellation that returned it).
/// </summary>
public sealed record FinanceCompanyCardPayableV1(
    Guid OpenItemId,
    string OpenItemSourceKind,
    Guid OpenItemSourceId,
    Guid PartyId,
    Guid CompanyAccountId,
    string OpenItemVersion);

/// <summary>
/// One recorded company card fact. <see cref="SpendId"/> / <see cref="SpendVersion"/> name the exact spend (version 1 when
/// recorded, the next version when cancelled); a cancellation names the version it cancelled in
/// <see cref="CancelsSpendVersion"/> and its own day in <see cref="EconomicDay"/>. The card is named with the bank (a Cari
/// party) and the bank's company account it owes. <see cref="Money"/> is in the card's currency; its TL equivalent follows
/// <see cref="FinancePartyMovementTlEquivalentV1"/> (no guessed figure).
/// </summary>
public sealed record FinanceCompanyCardSpendEventV1(
    Guid EventId,
    Guid CompanyId,
    string SourceKind,
    Guid SpendId,
    string SpendVersion,
    Guid CardId,
    Guid CardBankPartyId,
    Guid CardBankCompanyAccountId,
    FinanceCompanyCardSpendKindV1 Kind,
    Guid? ExpenseItemId,
    FinanceCompanyCardPayableV1? Payable,
    MoneyText Money,
    FinancePartyMovementTlEquivalentV1 TlEquivalent,
    DateOnly EconomicDay,
    DateTimeOffset RecordedAtUtc,
    string RecordedBy,
    string? CancelsSpendVersion);
