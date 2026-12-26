using System.Text.Json;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;

namespace GoymenERP.Modules.Accounting.Application.Inbox;

/// <summary>
/// FNS-D224/D235/D236/D237: Finance publishes the counter event of another person's rejection of a recorded expense
/// payment (S9b, FNS-D220/D221/D223/D227: also of a same-currency virman and of a currency exchange). Accounting keeps it once and turns it into a journal reversal proposal: at once when the original journal is
/// posted and the rejection day's period is open, otherwise it waits (original not posted: FNS-D236; period closed or
/// missing: FNS-D235). Nothing here posts a journal; the existing reversal approval does, by another person.
/// </summary>
public static class AccountingFinanceRejectionReversalInboxV1
{
    public const string ConsumerName = "accounting.finance-rejection-reversal";
    public const string SourceName = "finance.outbox.v1";
    public const string ExpensePaymentRejectionReversed = "finance.expense-payment.rejection-reversed.v1";
    /// <summary>FNS-D220 (S9b): a rejected same-currency virman's counter event.</summary>
    public const string CashTransferRejectionReversed = "finance.cash-transfer.rejection-reversed.v1";
    /// <summary>FNS-D221/D223 (S9b): a rejected currency exchange's counter event; it may name an approved book value.</summary>
    public const string CashExchangeRejectionReversed = "finance.cash-exchange.rejection-reversed.v1";
    public const int Version = 1;
    public const string ActorId = "inbox." + ConsumerName;
    public const string ExpensePaymentKind = "expense-payment";
    /// <summary>S9b: the rejected same-currency virman; its journal draft carries the transfer id.</summary>
    public const string CashTransferKind = "cash-transfer";
    /// <summary>
    /// S9b: the rejected currency exchange itself (source id = transfer id). Recording an exchange alone is not postable
    /// (<c>NormalJournalSourceKindsV1.IsSupported</c>), so it normally has no journal of its own.
    /// </summary>
    public const string CashExchangeKind = "cash-exchange";
    /// <summary>
    /// S9b / FNS-D223: the approved book value the rejected exchange turned around (source id = book value id). Kept as a
    /// second row of the same Finance event (<c>ParentEventId</c>), so its journal gets its own reversal proposal.
    /// </summary>
    public const string CashExchangeBookValueKind = "cash-exchange-book-value";
    public const int ReasonMaximumLength = 1000;

    /// <summary>
    /// S9p: Finance's reversal of a recorded party payment (cash or bank). Its original is the source voucher Accounting's
    /// party movement consumer admitted for <c>reversesSourceId</c>; only this consumer turns it around (the admission keeps the
    /// reversal itself as <c>finance_reversal_pending</c> without a draft), so one reversal makes one reversal journal.
    /// </summary>
    public const string PartyPaymentReversed = AccountingFinancePartyMovementEventV1.PaymentReversed;

    /// <summary>S9p: the row kind of a party payment reversal; it equals the original's source voucher document kind.</summary>
    public const string PartyPaymentKind = Contracts.AccountingSourceDocumentKindsV1.PartyPayment;

    /// <summary>
    /// S9p part 2: Finance's reversal of a recorded receipt (also FNS-D211's rejected cash receipt). The event's treasury kind
    /// tells the two apart: a cash receipt's original is the source voucher Accounting admitted (kind
    /// <see cref="PartyCashReceiptKind"/>), a bank receipt's original is the person-prepared normal journal draft of the
    /// receipt id (kind <see cref="PartyBankReceiptKind"/>).
    /// </summary>
    public const string PartyReceiptReversed = AccountingFinancePartyMovementEventV1.ReceiptReversed;

    /// <summary>S9p part 2: the row kind of a cash receipt reversal; it equals the original's source voucher document kind.</summary>
    public const string PartyCashReceiptKind = Contracts.AccountingSourceDocumentKindsV1.PartyCashReceipt;

    /// <summary>S9p part 2: the row kind of a bank receipt reversal; its original is a normal journal draft (source id = receipt id).</summary>
    public const string PartyBankReceiptKind = "party-bank-receipt";

    /// <summary>
    /// S9p part 3: Finance's approved reversal of an approved party offset (FX-F3). It names the offset at its current version;
    /// its original is the source voucher the admission made for the approved offset (kind <see cref="PartyOffsetKind"/>). The
    /// admission holds the reversal itself (<c>party-offset-reversal</c>) as <c>finance_reversal_pending</c> without a draft.
    /// </summary>
    public const string PartyOffsetReversalApproved = AccountingFinancePartyMovementEventV1.OffsetReversalApproved;

    /// <summary>S9p part 3: the row kind of an offset reversal; it equals the original's source voucher document kind.</summary>
    public const string PartyOffsetKind = Contracts.AccountingSourceDocumentKindsV1.PartyOffset;

    /// <summary>
    /// AG-078: Finance's rejection of a recorded employee advance movement. It carries the movement's own id, so its row has no reversal
    /// movement; its original is the source voucher Accounting's admission made for that movement.
    /// </summary>
    public const string EmployeeAdvanceRejectionReversed = AccountingEmployeeAdvanceMovementEventV1.RejectionReversed;

    /// <summary>AG-078: the row kind of a rejected advance; it equals the original's source voucher document kind.</summary>
    public const string EmployeeAdvanceKind = AccountingEmployeeAdvanceRejectionReaderV1.Kind;

    /// <summary>The S9b rejection counter events (and the list the S9b one-time re-read reads; it is not widened).</summary>
    public static IReadOnlyList<WorkInboxSubscriptionV1> RejectionSubscriptions { get; } =
    [
        new(SourceName, ExpensePaymentRejectionReversed, Version),
        new(SourceName, CashTransferRejectionReversed, Version),
        new(SourceName, CashExchangeRejectionReversed, Version),
    ];

    public static IReadOnlyList<WorkInboxSubscriptionV1> Subscriptions { get; } =
    [
        .. RejectionSubscriptions,
        new(SourceName, PartyPaymentReversed, AccountingFinancePartyMovementEventV1.Version),
        new(SourceName, PartyReceiptReversed, AccountingFinancePartyMovementEventV1.Version),
        new(SourceName, PartyOffsetReversalApproved, AccountingFinancePartyMovementEventV1.Version),
        new(SourceName, EmployeeAdvanceRejectionReversed, Version),
    ];

    /// <summary>Whether the event type and version is one this consumer reads.</summary>
    public static bool Reads(string sourceName, string eventType, int version) =>
        Subscriptions.Any(x => x.SourceName == sourceName && x.EventType == eventType && x.Version == version);

    /// <summary>The S9b one-time re-read's list: the rejection counter events only (FNS-D227: no re-read for party reversals).</summary>
    public static bool ReReads(string sourceName, string eventType, int version) =>
        RejectionSubscriptions.Any(x => x.SourceName == sourceName && x.EventType == eventType && x.Version == version);

    /// <summary>S9p: the row kinds of Finance party movement reversals (their row carries the reversal movement's identity).</summary>
    public static bool IsPartyKind(string sourceKind) => sourceKind is PartyPaymentKind or PartyCashReceiptKind or PartyBankReceiptKind or PartyOffsetKind;

    /// <summary>The row kinds whose original is a source voucher (or, for a bank receipt, a person's draft), not a Finance journal draft.</summary>
    public static bool HasSourceVoucherOriginal(string sourceKind) => IsPartyKind(sourceKind) || sourceKind == EmployeeAdvanceKind;

    /// <summary>S9p: whether the event type is a Finance party movement reversal this consumer turns around.</summary>
    public static bool IsPartyReversal(string eventType) => eventType is PartyPaymentReversed or PartyReceiptReversed or PartyOffsetReversalApproved;
}

/// <summary>Where a received rejection stands. Stored as its integer; the names are the API words.</summary>
public enum AccountingFinanceRejectionReversalStatusV1
{
    /// <summary>FNS-D236: the original journal is not posted yet (draft or not prepared).</summary>
    WaitingOriginal = 1,
    /// <summary>FNS-D235: the rejection day's period is closed or missing; an accountant chooses an open date.</summary>
    WaitingPeriod = 2,
    /// <summary>A reversal proposal exists and waits for another person's approval.</summary>
    Proposed = 3,
    /// <summary>
    /// The system does not pick (S9a review P2-1/P3-1): the source has more than one posted journal, the journal is
    /// already bound to another rejection, or a correction journal is linked to it. Visible in the list; an accountant
    /// chooses the journal, period and date with the proposal command.
    /// </summary>
    WaitingReview = 4,
    /// <summary>
    /// FNS-D238 (S26b): the General Manager rejected the reversal proposal; no reversal journal was written. The rejection
    /// stays unresolved and keeps the rejected proposal's id until an accountant opens a new proposal with the S9a-2
    /// command (the rejected proposal row stays as it was decided).
    /// </summary>
    ReversalRejected = 5,
    /// <summary>
    /// S9b / FNS-D226: a rejected currency exchange whose own source has no journal draft at all. Recording an exchange
    /// alone is not postable, so there is nothing of it to turn around (its approved book value, if any, is its own row).
    /// Nothing is proposed. Should a journal of this source ever be posted, the row moves to <see cref="WaitingReview"/>
    /// (fail-closed); it is never treated as resolved silently.
    /// </summary>
    NoOriginalJournal = 6,
}

/// <summary>
/// The rejection as Accounting keeps it. Actor ids are the Finance user ids (FNS-D237 excludes both).
/// <see cref="ReversedBookValueId"/> is set only for a rejected exchange whose approved book value Finance turned around
/// in the same save (FNS-D223); it becomes a second row of the same event.
/// </summary>
public sealed record AccountingFinanceRejectionV1(
    Guid CompanyId,
    Guid EventId,
    string SourceKind,
    Guid SourceId,
    Guid RejectedBy,
    Guid RecordedBy,
    DateTimeOffset RejectedAtUtc,
    DateOnly ReversalOn,
    string Reason,
    string CorrelationId,
    string CausationId,
    Guid? ReversedBookValueId = null,
    Guid? ReversalSourceId = null,
    long? ReversalSourceVersion = null,
    long? OriginalSourceVersion = null,
    decimal? ReversalAmount = null,
    Guid? ReversalCurrencyId = null,
    Guid? ReversesRecordedBy = null,
    Guid? ReversesPreparedBy = null,
    Guid? ReversalPreparedBy = null);

public interface IAccountingFinanceRejectionReversalStoreV1
{
    /// <summary>Keeps the rejection once (event id) and advances it as far as the current books allow.</summary>
    Task<AccountingFinanceRejectionReversalStatusV1> AcceptAsync(AccountingFinanceRejectionV1 rejection,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Only the fields Accounting needs are read from the Finance payload (unknown fields are ignored); the Finance
/// contract assembly is not referenced, as for the sales cancellation consumer.
/// </summary>
public sealed record AccountingFinanceExpensePaymentRejectionEventV1(Guid EventId, AccountingFinanceExpensePaymentSourceV1? Source);
public sealed record AccountingFinanceExpensePaymentSourceV1(Guid Id, Guid CompanyId, string? RecordedBy,
    AccountingFinanceRecordApprovalV1? RecordApproval);
public sealed record AccountingFinanceRecordApprovalV1(string? DecidedBy, DateTimeOffset? DecidedAtUtc, string? RejectionReason,
    DateOnly? ReversalOn);

/// <summary>S9b: the fields of <c>finance.cash-transfer.rejection-reversed.v1</c> / <c>finance.cash-exchange.rejection-reversed.v1</c>.</summary>
public sealed record AccountingFinanceCashTransferRejectionEventV1(Guid EventId, AccountingFinanceCashTransferSourceV1? Source,
    AccountingFinanceCashExchangeBookValueV1? ReversedBookValue);
public sealed record AccountingFinanceCashTransferSourceV1(Guid Id, Guid CompanyId, string? RecordedBy, bool TransferConfirmed,
    AccountingFinanceCashTransferPreparationV1? Preparation, AccountingFinanceCashTransferApprovalV1? Approval);
public sealed record AccountingFinanceCashTransferPreparationV1(string? Kind);
public sealed record AccountingFinanceCashTransferApprovalV1(string? Status, string? DecidedBy, DateTimeOffset? DecidedAtUtc,
    string? RejectionReason, DateOnly? ReversalOccurredOn);
public sealed record AccountingFinanceCashExchangeBookValueV1(Guid Id, Guid CompanyId, Guid TransferId, string? Status);

public sealed class AccountingFinanceRejectionReversalInboxConsumerV1(IAccountingFinanceRejectionReversalStoreV1 store,
    ICompanyContext company) : IWorkInboxConsumerV1
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task HandleAsync(WorkInboxEventV1 envelope, CancellationToken cancellationToken)
    {
        var rejection = AccountingFinanceRejectionReversalInboxV1.IsPartyReversal(envelope.EventType)
            ? ReadPartyReversal(envelope, company)
            : AccountingEmployeeAdvanceRejectionReaderV1.Reads(envelope.EventType)
            ? AccountingEmployeeAdvanceRejectionReaderV1.Read(envelope, company) : Read(envelope, company);
        await store.AcceptAsync(rejection, cancellationToken);
        if (!company.IsResolved || company.CompanyId != rejection.CompanyId)
            throw new AccountingInvoiceJournalRetryException("company_context_mismatch",
                "Muhasebe ret kabulü sırasında şirket bağlamı değişti.");
    }

    public static AccountingFinanceRejectionV1 Read(WorkInboxEventV1 envelope, ICompanyContext company)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (envelope.SourceName != AccountingFinanceRejectionReversalInboxV1.SourceName
            || !AccountingFinanceRejectionReversalInboxV1.Reads(envelope.SourceName, envelope.EventType, envelope.Version)
            || envelope.EventId == Guid.Empty || !company.IsResolved || envelope.CompanyId != company.CompanyId)
            throw Invalid("finance_rejection_envelope_invalid", "Finans ret zarfı uyuşmuyor.");
        return envelope.EventType == AccountingFinanceRejectionReversalInboxV1.ExpensePaymentRejectionReversed
            ? ReadExpense(envelope) : ReadTransfer(envelope);
    }

    /// <summary>
    /// S9p: a party payment reversal, decoded by the same reader as Accounting's party movement admission (one identity for
    /// both): the row's source is the original movement (<c>reversesSourceId</c>/<c>reversesSourceVersion</c>), the reversal
    /// movement is kept beside it, the day is the reversal's own economic day (FNS-D223) and the reverser is the preparer
    /// (FNS-D237). Anything the reader refuses is refused permanently here too.
    /// </summary>
    public static AccountingFinanceRejectionV1 ReadPartyReversal(WorkInboxEventV1 envelope, ICompanyContext company)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (!AccountingFinanceRejectionReversalInboxV1.IsPartyReversal(envelope.EventType) || envelope.EventId == Guid.Empty)
            throw Invalid("finance_rejection_envelope_invalid", "Finans ret zarfı uyuşmuyor.");
        var movement = AccountingFinancePartyMovementEventV1.Read(envelope, company);
        if (movement.ReversesSourceId is not { } original || original == Guid.Empty || original == movement.SourceId
            || !long.TryParse(movement.ReversesSourceVersion, System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out var originalVersion) || originalVersion <= 0
            || !long.TryParse(movement.SourceVersion, System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out var reversalVersion) || reversalVersion <= 0
            || !Guid.TryParse(movement.RecordedBy, out var reverser) || reverser == Guid.Empty
            || string.IsNullOrWhiteSpace(envelope.CorrelationId))
            throw Invalid("finance_rejection_payload_invalid", "Finans cari ters kaydının kimliği veya kaydedeni eksik.");
        // The amount the reversal takes back, in its own currency; it is compared with the original's before any full reversal.
        if (movement.Money is not { } money || money.CurrencyId == Guid.Empty
            || !AccountingSourceDocumentAmountsV1.TryParse(money.Amount, out var amount) || amount <= 0m)
            throw Invalid("finance_rejection_payload_invalid", "Finans cari ters kaydı tutarını ve para birimini taşımalıdır.");
        var (kind, reason) = envelope.EventType == AccountingFinanceRejectionReversalInboxV1.PartyPaymentReversed
            ? (AccountingFinanceRejectionReversalInboxV1.PartyPaymentKind, PartyPaymentReversalReason)
            : envelope.EventType == AccountingFinanceRejectionReversalInboxV1.PartyOffsetReversalApproved
            ? (AccountingFinanceRejectionReversalInboxV1.PartyOffsetKind, PartyOffsetReversalReason)
            : movement.Treasury?.Kind switch
            {
                "Cash" => (AccountingFinanceRejectionReversalInboxV1.PartyCashReceiptKind, PartyCashReceiptReversalReason),
                "Bank" => (AccountingFinanceRejectionReversalInboxV1.PartyBankReceiptKind, PartyBankReceiptReversalReason),
                _ => throw Invalid("finance_rejection_payload_invalid", "Finans tahsilat ters kaydı kasa ya da banka hesabını taşımalıdır."),
            };
        var (reversesRecordedBy, reversesPreparedBy, preparedBy) = ReadPartyPeople(envelope.PayloadJson);
        return new AccountingFinanceRejectionV1(envelope.CompanyId, envelope.EventId, kind,
            original, reverser, reverser, envelope.OccurredAtUtc.ToUniversalTime(), movement.EconomicDay, reason,
            envelope.CorrelationId.Trim(), envelope.CausationId ?? envelope.EventId.ToString("D"), null, movement.SourceId, reversalVersion,
            originalVersion, amount, money.CurrencyId, reversesRecordedBy, reversesPreparedBy, preparedBy);
    }

    /// <summary>JSON names of the optional FNS-D237 people Finance adds to its party reversal events (absent on older events).</summary>
    public const string ReversesRecordedByField = "reversesRecordedBy";
    public const string ReversesPreparedByField = "reversesPreparedBy";
    public const string PreparedByField = "preparedBy";

    /// <summary>
    /// FNS-D237 (S9p part 2b ruling): the optional people of a party reversal event. <c>reversesRecordedBy</c> = the original
    /// movement's recorder (entry person), <c>reversesPreparedBy</c> = the original's preparer/proposer, <c>preparedBy</c> = the
    /// reversal's preparer/proposer; the event's <c>recordedBy</c> stays the reverser/approver. Missing, null or empty means
    /// "not sent"; any other value that is not a non-empty id is refused permanently (never guessed).
    /// </summary>
    private static (Guid? ReversesRecordedBy, Guid? ReversesPreparedBy, Guid? PreparedBy) ReadPartyPeople(string payloadJson)
    {
        try
        {
            using var document = System.Text.Json.JsonDocument.Parse(payloadJson);
            return (Person(document.RootElement, ReversesRecordedByField), Person(document.RootElement, ReversesPreparedByField),
                Person(document.RootElement, PreparedByField));
        }
        catch (System.Text.Json.JsonException)
        {
            throw Invalid("finance_rejection_payload_invalid", "Finans cari ters kaydının içeriği okunamadı.");
        }

        static Guid? Person(System.Text.Json.JsonElement root, string name)
        {
            if (root.ValueKind != System.Text.Json.JsonValueKind.Object || !root.TryGetProperty(name, out var value)
                || value.ValueKind == System.Text.Json.JsonValueKind.Null
                || value.ValueKind == System.Text.Json.JsonValueKind.String && value.GetString() is "")
                return null;
            if (value.ValueKind == System.Text.Json.JsonValueKind.String && Guid.TryParse(value.GetString(), out var id) && id != Guid.Empty)
                return id;
            throw Invalid("finance_rejection_payload_invalid", "Finans cari ters kaydındaki kişi alanı geçerli bir kimlik değil.");
        }
    }

    /// <summary>Finance's reversal event carries no free text; the fixed reason names what is turned around.</summary>
    public const string PartyPaymentReversalReason = "Finans cari ödeme ters kaydı (asıl ödeme Finans'ta terslendi).";

    public const string PartyCashReceiptReversalReason = "Finans kasa tahsilatı ters kaydı (asıl tahsilat Finans'ta terslendi).";

    public const string PartyBankReceiptReversalReason = "Finans banka tahsilatı ters kaydı (asıl tahsilat Finans'ta terslendi).";

    public const string PartyOffsetReversalReason = "Finans cari mahsup ters kaydı (onaylı mahsup Finans'ta onaylı ters kayıtla geri alındı).";

    private static AccountingFinanceRejectionV1 ReadExpense(WorkInboxEventV1 envelope)
    {
        AccountingFinanceExpensePaymentRejectionEventV1? payload;
        try { payload = JsonSerializer.Deserialize<AccountingFinanceExpensePaymentRejectionEventV1>(envelope.PayloadJson, Json); }
        catch (JsonException) { throw Invalid("finance_rejection_payload_invalid", "Finans ret olayı okunamadı."); }
        if (payload?.Source is not { } source || payload.EventId != envelope.EventId || source.CompanyId != envelope.CompanyId
            || source.Id == Guid.Empty || source.RecordApproval is not { } decision)
            throw Invalid("finance_rejection_payload_invalid", "Finans ret olayının kimliği uyuşmuyor.");
        return Finish(envelope, AccountingFinanceRejectionReversalInboxV1.ExpensePaymentKind, source.Id, decision.DecidedBy,
            source.RecordedBy, decision.DecidedAtUtc, decision.ReversalOn, decision.RejectionReason, null);
    }

    /// <summary>
    /// S9b / FNS-D220/D221/D223: a rejected virman or exchange. The kind must match the event (same currency for the virman,
    /// currency exchange for the exchange); only an exchange may name a book value, which must be this company's approved
    /// book value of the same transfer. Anything else is refused permanently: nothing is guessed.
    /// </summary>
    private static AccountingFinanceRejectionV1 ReadTransfer(WorkInboxEventV1 envelope)
    {
        AccountingFinanceCashTransferRejectionEventV1? payload;
        try { payload = JsonSerializer.Deserialize<AccountingFinanceCashTransferRejectionEventV1>(envelope.PayloadJson, Json); }
        catch (JsonException) { throw Invalid("finance_rejection_payload_invalid", "Finans ret olayı okunamadı."); }
        var exchange = envelope.EventType == AccountingFinanceRejectionReversalInboxV1.CashExchangeRejectionReversed;
        if (payload?.Source is not { } source || payload.EventId != envelope.EventId || source.CompanyId != envelope.CompanyId
            || source.Id == Guid.Empty || !source.TransferConfirmed
            || source.Preparation?.Kind != (exchange ? "CurrencyExchange" : "SameCurrency")
            || source.Approval is not { Status: "Rejected" } decision)
            throw Invalid("finance_rejection_payload_invalid", "Finans ret olayının kimliği uyuşmuyor.");
        Guid? bookValueId = null;
        if (payload.ReversedBookValue is { } bookValue)
        {
            if (!exchange || bookValue.Id == Guid.Empty || bookValue.Id == source.Id || bookValue.CompanyId != envelope.CompanyId
                || bookValue.TransferId != source.Id || bookValue.Status != "Approved")
                throw Invalid("finance_rejection_payload_invalid", "Finans ret olayındaki defter değeri bu işlemin onaylı değeri değil.");
            bookValueId = bookValue.Id;
        }

        return Finish(envelope, exchange ? AccountingFinanceRejectionReversalInboxV1.CashExchangeKind
                : AccountingFinanceRejectionReversalInboxV1.CashTransferKind, source.Id, decision.DecidedBy, source.RecordedBy,
            decision.DecidedAtUtc, decision.ReversalOccurredOn, decision.RejectionReason, bookValueId);
    }

    private static AccountingFinanceRejectionV1 Finish(WorkInboxEventV1 envelope, string kind, Guid sourceId, string? decidedBy,
        string? recordedByText, DateTimeOffset? decidedAt, DateOnly? reversalDay, string? reason, Guid? bookValueId)
    {
        // FNS-D237 needs both people as real user ids; an unreadable id must never let anyone through.
        if (!Guid.TryParse(decidedBy, out var rejectedBy) || rejectedBy == Guid.Empty
            || !Guid.TryParse(recordedByText, out var recordedBy) || recordedBy == Guid.Empty || recordedBy == rejectedBy
            || decidedAt is not { } rejectedAt || reversalDay is not { } reversalOn
            || string.IsNullOrWhiteSpace(reason)
            || reason.Trim().Length > AccountingFinanceRejectionReversalInboxV1.ReasonMaximumLength)
            throw Invalid("finance_rejection_payload_invalid", "Finans ret olayında ret kanıtı eksik.");
        return new AccountingFinanceRejectionV1(envelope.CompanyId, envelope.EventId, kind, sourceId, rejectedBy, recordedBy,
            rejectedAt.ToUniversalTime(), reversalOn, reason.Trim(), envelope.CorrelationId,
            envelope.CausationId ?? envelope.EventId.ToString("D"), bookValueId);
    }

    private static OutboxPermanentFailureException Invalid(string code, string message) => new(code, message);
}
