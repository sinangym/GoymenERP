using GoymenERP.Modules.Accounting.Application.Contracts;

namespace GoymenERP.Modules.Accounting.Application;

/// <summary>B-04b: where an admission stands. Waiting is Accounting's own configuration gap ("eşleme bekliyor"); Admitted and Refused are final for the key.</summary>
public enum AccountingSourceDocumentAdmissionStatusV1
{
    Waiting = 1,
    Admitted = 2,
    Refused = 3,
}

/// <summary>Store-level codes of the admission store (not an HTTP surface).</summary>
public static class AccountingSourceDocumentStoreCodesV1
{
    /// <summary>The stored admission of the key holds other document content. Nothing was stored.</summary>
    public const string ContentConflict = "accounting_source_document_content_conflict";
}

/// <summary>
/// The stored admission of one source document (the attempt record and, once final, the terminal refusal record).
/// <paramref name="HoldsRequest"/> is true only when the row durably stores the frozen request, so it can be retried without its event.
/// </summary>
public sealed record AccountingSourceDocumentAdmissionRecordV1(
    Guid SourceDocumentId,
    string DocumentKind,
    Guid InvoiceId,
    long FinalizedVersion,
    string IdempotencyKeyHash,
    string RequestHash,
    AccountingSourceDocumentAdmissionStatusV1 Status,
    string ReasonCode,
    Guid? VoucherDraftId,
    int AttemptCount,
    long Version,
    string CorrelationId,
    bool HoldsRequest = false);

/// <summary>One draft voucher line. Side 1 = debit, 2 = credit; the amount is positive and in the functional currency.</summary>
public sealed record AccountingSourceDocumentVoucherLineV1(
    int LineNumber,
    string MappingKey,
    int Side,
    Guid AccountId,
    decimal Amount,
    int? SourceLineNumber,
    string? VatRateCode,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    AccountingForeignAmountV1? Foreign = null);

/// <summary>FNS-D267: the foreign amount and rate behind one TL line, stored as given; the TL amount is never computed from them, only checked.</summary>
public sealed record AccountingForeignAmountV1(Guid CurrencyId, decimal Amount, decimal Rate, DateOnly RateDate, string RateType, string RateSource)
{
    private const int StoredScale = 4;

    /// <summary>Kuruş, half away from zero: the rounding Finance and the opening records use for a TL amount made with a rate.</summary>
    public const int TlScale = 2;

    /// <summary>
    /// Whether <paramref name="tl"/> is this amount × rate, rounded once. <paramref name="roundedParts"/> above one is only for an opening
    /// line that sums several items, each rounded by itself: the sum may differ from the product by half a kuruş for each of them.
    /// </summary>
    public bool Gives(decimal tl, int roundedParts = 1)
    {
        var exact = Amount * Rate;
        return decimal.Round(tl, TlScale) == tl && (roundedParts <= 1
            ? decimal.Round(exact, TlScale, MidpointRounding.AwayFromZero) == tl
            : Math.Abs(exact - tl) <= 0.005m * roundedParts);
    }

    /// <summary>Null when the document's foreign amount cannot be stored exactly.</summary>
    internal static AccountingForeignAmountV1? Of(Contracts.AccountingSourceDocumentAdmissionRequestV1 request, Contracts.AccountingFinanceRateV1 stated,
        decimal rate) => AccountingSourceDocumentAmountsV1.TryParse(request.DocumentTotals.Payable, out var amount) && amount > 0m
            && decimal.Round(amount, StoredScale) == amount
            ? new(request.CurrencyId, amount, rate, stated.RateDate, stated.RateType!, stated.RateSource!) : null;

    /// <summary>
    /// The foreign part of each line: the document's own on lines that carry its whole TL amount, none on a TL document. Null when a line
    /// carries another amount: its foreign part would be a guess.
    /// </summary>
    internal static IReadOnlyList<AccountingForeignAmountV1?>? ForLines(AccountingForeignAmountV1? document, decimal documentTl, IEnumerable<decimal> lineTl)
    {
        var lines = lineTl.ToArray();
        return document is not null && lines.Any(line => line != documentTl) ? null : [.. lines.Select(_ => document)];
    }
}

/// <summary>The draft voucher Accounting derived; <paramref name="MappingVersion"/> is the one mapping version every account came from.</summary>
public sealed record AccountingSourceDocumentVoucherDraftV1(
    Guid DraftId,
    long MappingVersion,
    IReadOnlyList<AccountingSourceDocumentVoucherLineV1> Lines,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyDictionary<Guid, long>? FiscalClassificationVersions = null);

/// <summary>
/// One write of the admission store: ONE transaction, ONE save of the admission row (insert at
/// <paramref name="ExpectedVersion"/> 0, else update of exactly that version), the optional draft with its lines and the audit event.
/// <paramref name="ReplacedRequestHash"/> is set only when a return that waited without lines is offered again with them (AG-067).
/// <paramref name="WaitingRequestJson"/> is the frozen request of a waiting document (<see cref="AccountingWaitingSourceDocumentV1"/>).
/// <paramref name="Preparation"/> names the person who completed the document for its draft; it is stored only together with that draft.
/// </summary>
public sealed record AccountingSourceDocumentAdmissionWriteV1(
    AccountingCommandMetadata Metadata,
    AccountingSourceDocumentAdmissionRequestV1 Request,
    string RequestHash,
    string KeyHash,
    AccountingSourceDocumentAdmissionStatusV1 Status,
    string ReasonCode,
    long ExpectedVersion,
    AccountingSourceDocumentVoucherDraftV1? Draft,
    string? ReplacedRequestHash = null,
    string? WaitingRequestJson = null,
    AccountingSourceDocumentPreparationV1? Preparation = null);

/// <summary>AG-078: the person behind a draft that needed one, what they entered, and the command records that prove it.</summary>
public sealed record AccountingSourceDocumentPreparationV1(AccountingCommandMetadata Person, string EventType, string Operation, string Reason,
    string ContentJson, IReadOnlyList<AccountingCommandRecord> Commands);

public interface IAccountingSourceDocumentAdmissionStoreV1
{
    /// <summary>The admission of the server-resolved company found by key hash, else by (kind, invoice, finalized version).</summary>
    Task<AccountingSourceDocumentAdmissionRecordV1?> FindAdmissionAsync(
        string keyHash,
        string documentKind,
        Guid invoiceId,
        long finalizedVersion,
        CancellationToken cancellationToken = default);

    /// <exception cref="AccountingStoreException"><see cref="AccountingStoreCodes.ConcurrentChange"/>,
    /// <see cref="AccountingStoreCodes.CompanyContextMismatch"/> or <see cref="AccountingSourceDocumentStoreCodesV1.ContentConflict"/>.</exception>
    Task<AccountingSourceDocumentAdmissionRecordV1> WriteAsync(
        AccountingSourceDocumentAdmissionWriteV1 write,
        CancellationToken cancellationToken = default);
}
