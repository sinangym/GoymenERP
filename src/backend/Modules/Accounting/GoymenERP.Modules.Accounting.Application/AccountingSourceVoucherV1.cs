using System.Text.Json.Serialization;
using GoymenERP.Modules.Accounting.Application.Contracts;

namespace GoymenERP.Modules.Accounting.Application;

/// <summary>B-04/KLN-D8..D17: source amounts and accounts are frozen; approval only posts that exact voucher.</summary>
public sealed record AccountingSourceVoucherViewV1(Guid Id, Guid CompanyId, string DocumentKind,
    Guid SourceDocumentId, Guid InvoiceId, long FinalizedVersion, Guid SourceActorId, Guid? PartyId,
    Guid DocumentCurrencyId, string? ExchangeRate, DateOnly DocumentDate, DateOnly? DueDate,
    string Status, long Version, long MappingVersion, Guid? PeriodId, Guid? JournalId,
    Guid? ApprovedBy, DateTimeOffset? ApprovedAtUtc, string? CancellationReason,
    IReadOnlyList<AccountingSourceVoucherLineViewV1> Lines, string? OfficialInvoiceNo, string FunctionalPayable,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    Guid? CancellationId = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    AccountingJournalReversalProposalViewV1? ReversalProposal = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    Guid? EmployeeId = null)
{
    [JsonIgnore] public AccountingSourceVoucherApprovalReceiptV1? ApprovalReceipt { get; init; }

    /// <summary>FNS-D150: this open payment or receipt did not say whether part of it is an advance; the approver must look.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool AdvanceUnknown { get; init; }

    /// <summary>Only in the list and only for an expense claim: who separated its VAT. That person cannot approve the voucher.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public Guid? PreparedBy { get; init; }

    /// <summary>M-01: only in the list and only on an open draft whose kind Mikro books now. The draft stays as history; it is never approved here.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? MikroOwned { get; init; }

    /// <summary>M-01: only in the list and only on an open draft whose owner is not recorded. It waits; no approval is offered.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? OwnerUnknown { get; init; }

    /// <summary>YOL-D264: true while the voucher waits because the period of its document date is closed. Nothing moves it to an open period by itself.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? PeriodClosed { get; init; }

    /// <summary>ASSUMPTION-FNSD291-1: only in the list, on the voucher of a released advance allocation: the first day of the offset it takes back.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public DateOnly? OffsetDay { get; init; }
}

public sealed record AccountingSourceVoucherLineViewV1(int LineNumber, string MappingKey, int Side,
    Guid AccountId, string FunctionalAmount, int? SourceLineNumber, string? VatRateCode, string? AccountCode = null, string? AccountName = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] AccountingForeignAmountViewV1? Foreign = null);

/// <summary>FNS-D267: what a foreign line shows beside its TL amount: the amount, TL for one unit, and the rate's day, type and source.</summary>
public sealed record AccountingForeignAmountViewV1(Guid CurrencyId, string Amount, string Rate, DateOnly RateDate, string RateType, string RateSource);
public sealed record AccountingSourceVoucherListV1(Guid CompanyId, IReadOnlyList<AccountingSourceVoucherViewV1> Items,
    IReadOnlyList<AccountingWaitingSourceDocumentViewV1> Waiting)
{
    /// <summary>The oldest documents a list shows at once; the store reads one more to know that others exist.</summary>
    public const int MaximumWaiting = 200;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool HasMoreWaiting { get; init; }

    /// <summary>M-01: documents whose voucher is made in Mikro, newest first. They wait for nothing here, so they never crowd the waiting list.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<AccountingWaitingSourceDocumentViewV1>? MikroOwned { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool HasMoreMikroOwned { get; init; }

    /// <summary>AG-078: stock events whose voucher rule is not decided, oldest first. Nobody can act on them yet, so they never crowd the waiting list.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<AccountingWaitingSourceDocumentViewV1>? WithoutRule { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool HasMoreWithoutRule { get; init; }
}
/// <summary>AG-078: a source document without a voucher yet. The reason code says what is missing; no amount is guessed here.</summary>
public sealed record AccountingWaitingSourceDocumentViewV1(Guid SourceDocumentId, string DocumentKind, Guid InvoiceId,
    long FinalizedVersion, string ReasonCode, int AttemptCount, DateTimeOffset FirstAttemptedAtUtc, DateTimeOffset LastAttemptedAtUtc)
{
    /// <summary>Only for a bank receipt or an advance taken back: where the voucher of the original itself stands now.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? OriginalVoucher { get; init; }
}

public static class AccountingOriginalVoucherStatesV1
{
    public const string None = "none";
    public const string Draft = "draft";
    public const string Posted = "posted";
    public const string Reversed = "reversed";

    /// <summary>The rejection of an advance closed the open draft; nothing reached the ledger.</summary>
    public const string Closed = "closed";

    /// <summary>The held content cannot say which receipt was taken back.</summary>
    public const string Unknown = "unknown";
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ApproveAccountingSourceVoucherV1(long ExpectedVersion);
public sealed record ProposeAccountingSourceVoucherReversalV1(long ExpectedVersion, Guid ProposalId,
    Guid PeriodId, DateOnly TransactionDate, DateOnly AccountingDate, DateOnly? ValueDate, string Reason);

/// <summary>The approver sends an open voucher back to be prepared again; the reason is shown to the person who prepares it.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ReturnAccountingSourceVoucherV1(long ExpectedVersion, string? Reason);

public static class AccountingSourceVoucherReturnRulesV1
{
    public const int ReasonMaximumLength = 500;
    public const string NotReturnable = "source_voucher_not_returnable";

    /// <summary>Only a person prepares the voucher of an expense claim; every other voucher would come back with the same lines.</summary>
    public static void RequireReturnable(int status, string documentKind)
    {
        if (status != AccountingSourceVoucherDraftStatusV1.Draft || !AccountingSourceDocumentKindsV1.IsExpenseClaim(documentKind))
            throw new AccountingStoreException(NotReturnable, "Yalnız onay bekleyen masraf fişi geri gönderilir.");
    }
}

public interface IAccountingSourceVoucherStoreV1
{
    Task<AccountingSourceVoucherViewV1> ReturnAsync(Guid id, long expectedVersion, string reason, Guid actorId,
        Func<CancellationToken, Task> freshAuthorityFence, AccountingCommandMetadata metadata, CancellationToken cancellationToken = default) =>
        Task.FromException<AccountingSourceVoucherViewV1>(new AccountingStoreException(
            "source_voucher_source_unavailable", "Kaynak fiş geri gönderilemiyor."));

    // Whole approval only; a legacy provider cannot claim transaction/audit ownership.
    Task<AccountingApiResult<AccountingSourceVoucherViewV1>> RunApprovalAsync(
        Func<bool, Task<AccountingApiResult<AccountingSourceVoucherViewV1>>> attempt,
        Func<CancellationToken, Task> freshFence, CancellationToken token = default) =>
        Task.FromResult(new AccountingApiResult<AccountingSourceVoucherViewV1>(AccountingApiStatus.Unavailable, null, false, null));
    Task RecordApprovalAttemptAsync(AccountingCommandRecord record, Func<CancellationToken, Task> freshFence,
        CancellationToken token = default) => Task.FromException(new AccountingStoreException(
            "source_voucher_source_unavailable", "Kaynak fiş onay sınırı kullanılamıyor."));

    Task<IReadOnlyList<AccountingSourceVoucherViewV1>> ListAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AccountingWaitingSourceDocumentViewV1>> ListWaitingAsync(CancellationToken cancellationToken = default) =>
        Task.FromException<IReadOnlyList<AccountingWaitingSourceDocumentViewV1>>(new AccountingStoreException(
            "source_voucher_source_unavailable", "Bekleyen kaynak belgeler okunamıyor."));

    /// <summary>M-01: the documents whose voucher Mikro makes; one more than the list shows, so that a cut is known.</summary>
    Task<IReadOnlyList<AccountingWaitingSourceDocumentViewV1>> ListMikroOwnedAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<AccountingWaitingSourceDocumentViewV1>>([]);

    /// <summary>AG-078: the stock events without a voucher rule; one more than the list shows, so that a cut is known.</summary>
    Task<IReadOnlyList<AccountingWaitingSourceDocumentViewV1>> ListWithoutRuleAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<AccountingWaitingSourceDocumentViewV1>>([]);
    Task<AccountingSourceVoucherViewV1?> FindAsync(Guid id, CancellationToken cancellationToken = default);
    Task<AccountingSourceVoucherViewV1> ApproveAsync(Guid id, long expectedVersion, Guid actorId,
        Func<CancellationToken, Task> freshAuthorityFence, AccountingCommandMetadata metadata,
        CancellationToken cancellationToken = default);
    Task<AccountingSourceVoucherViewV1> ProposeCancellationReversalAsync(Guid id,
        ProposeAccountingSourceVoucherReversalV1 request, Guid actorId,
        Func<CancellationToken, Task> freshAuthorityFence, AccountingCommandMetadata metadata,
        CancellationToken cancellationToken = default);
}

public static class AccountingSourceVoucherRulesV1
{
    public static void RequireApproval(int status, Guid sourceActorId, Guid actorId, bool sourceCancelled)
    {
        if (actorId == Guid.Empty || sourceActorId == Guid.Empty || sourceActorId == actorId)
            throw new AccountingStoreException("source_voucher_approval_refused", "Kaynak faturayı kesinleştiren kişi fişini onaylayamaz.");
        if (status != 1 || sourceCancelled)
            throw new AccountingStoreException("source_voucher_not_approvable", "Kaynak fiş onaya açık değil.");
    }

    /// <summary>
    /// FNS-D259: a TL draft, or a foreign-currency draft whose TL equivalent was recorded with an exchange rate. A foreign draft with
    /// no rate carries foreign amounts and is never posted as a TL journal. FNS-D267: a Finance movement states its rate on each line and
    /// none on the draft, so every line must state one in the draft's own currency.
    /// </summary>
    public static bool HasTlEquivalent(Guid draftCurrencyId, Guid functionalCurrencyId, string? exchangeRate,
        IReadOnlyCollection<AccountingForeignAmountV1?>? lines = null) =>
        draftCurrencyId != Guid.Empty && functionalCurrencyId != Guid.Empty
        && (draftCurrencyId == functionalCurrencyId || !string.IsNullOrWhiteSpace(exchangeRate)
            || lines is { Count: > 0 } && lines.All(line => line is not null && line.CurrencyId == draftCurrencyId));
}
