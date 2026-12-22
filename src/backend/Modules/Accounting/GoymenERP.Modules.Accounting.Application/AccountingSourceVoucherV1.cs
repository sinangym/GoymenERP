using System.Text.Json.Serialization;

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
}

public sealed record AccountingSourceVoucherLineViewV1(int LineNumber, string MappingKey, int Side,
    Guid AccountId, string FunctionalAmount, int? SourceLineNumber, string? VatRateCode, string? AccountCode = null, string? AccountName = null);
public sealed record AccountingSourceVoucherListV1(Guid CompanyId, IReadOnlyList<AccountingSourceVoucherViewV1> Items,
    IReadOnlyList<AccountingWaitingSourceDocumentViewV1> Waiting)
{
    /// <summary>The oldest documents a list shows at once; the store reads one more to know that others exist.</summary>
    public const int MaximumWaiting = 200;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool HasMoreWaiting { get; init; }
}
/// <summary>AG-078: a source document without a voucher yet. The reason code says what is missing; no amount is guessed here.</summary>
public sealed record AccountingWaitingSourceDocumentViewV1(Guid SourceDocumentId, string DocumentKind, Guid InvoiceId,
    long FinalizedVersion, string ReasonCode, int AttemptCount, DateTimeOffset FirstAttemptedAtUtc, DateTimeOffset LastAttemptedAtUtc)
{
    /// <summary>Only for a bank receipt taken back: where the voucher of the receipt itself stands now.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? OriginalVoucher { get; init; }
}

public static class AccountingOriginalVoucherStatesV1
{
    public const string None = "none";
    public const string Draft = "draft";
    public const string Posted = "posted";
    public const string Reversed = "reversed";

    /// <summary>The held content cannot say which receipt was taken back.</summary>
    public const string Unknown = "unknown";
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ApproveAccountingSourceVoucherV1(long ExpectedVersion);
public sealed record ProposeAccountingSourceVoucherReversalV1(long ExpectedVersion, Guid ProposalId,
    Guid PeriodId, DateOnly TransactionDate, DateOnly AccountingDate, DateOnly? ValueDate, string Reason);

public interface IAccountingSourceVoucherStoreV1
{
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
}
