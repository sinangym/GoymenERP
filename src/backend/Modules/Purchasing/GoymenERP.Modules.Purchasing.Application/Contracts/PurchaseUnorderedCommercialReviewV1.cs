using System.Text.Json.Serialization;
using GoymenERP.Modules.Purchasing.Domain.Invoices;

namespace GoymenERP.Modules.Purchasing.Application.Contracts;

/// <summary>Trusted owner read identity only. It contains no decision, price, reason or review identity.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PurchaseUnorderedCommercialReviewSubjectV1(Guid InvoiceId, string ExpectedInvoiceVersion,
    Guid InvoiceLineId, Guid AcceptanceId, Guid AcceptanceLineId, string ExpectedAcceptanceVersion,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? MatchedQuantity = null);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PurchaseUnorderedCommercialCandidateRequestV1(Guid InvoiceId, Guid InvoiceLineId,
    string ExpectedInvoiceVersion, int PageIndex = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? MatchedQuantity = null);
public sealed record PurchaseUnorderedCommercialCandidatesV1(Guid CompanyId, Guid InvoiceId, Guid InvoiceLineId,
    string InvoiceVersion, int PageIndex, bool HasNext, IReadOnlyList<PurchaseUnorderedCommercialFactsV1> Items);

public enum PurchaseUnorderedCommercialDecisionV1 { Accepted = 1, Refused = 2 }

/// <summary>A single material commercial review of an actual official invoice price, never a fabricated PO price.
/// No payment, stock, journal or payable is created by this command.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record RecordPurchaseUnorderedCommercialReviewV1(Guid ReviewId, string ExpectedVersion, Guid InvoiceId,
    string ExpectedInvoiceVersion, Guid InvoiceLineId, Guid AcceptanceId, Guid AcceptanceLineId,
    string ExpectedAcceptanceVersion, PurchaseUnorderedCommercialDecisionV1 Decision, string Reason,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? MatchedQuantity = null);

/// <summary>Actual immutable owner facts shown to the reviewer. Net and tax are the recorded invoice amounts,
/// NOT an ExpectedNet price benchmark or a claim that the PO tolerance check passed.</summary>
public sealed record PurchaseUnorderedCommercialFactsV1(Guid CompanyId, Guid InvoiceId, long InvoiceVersion,
    Guid InvoiceLineId, Guid ProductId, Guid UnitId, string LinePurpose, Guid SupplierPartyId, Guid CompanyAccountId, Guid CurrencyId,
    Guid FunctionalCurrencyId, int MoneyScale, int FunctionalScale, decimal? OfficialRate,
    PurchaseInvoiceSource OfficialSource, PurchaseInvoiceAmounts Amounts, PurchaseInvoiceAmounts? FunctionalAmounts,
    decimal Quantity, PurchaseInvoiceFiscalQuantityProofV1 QuantityProof, string InvoicePreparedBy, PurchaseUnorderedPhysicalReceiptRecordV1 PhysicalReceipt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PurchaseUnorderedCommercialShareV1? Share = null);
public sealed record PurchaseUnorderedCommercialShareV1(decimal AcceptedQuantity, decimal MatchedQuantity);

public sealed record PurchaseUnorderedCommercialReviewRecordV1(long Version, RecordPurchaseUnorderedCommercialReviewV1 Request,
    PurchaseUnorderedCommercialFactsV1 Facts, string ReviewedBy, DateTimeOffset ReviewedAtUtc);
public sealed record PurchaseUnorderedCommercialReviewWriteV1(PurchaseUnorderedCommercialReviewRecordV1 Record,
    bool IsReplay, string OriginalCorrelationId);
public interface IPurchaseUnorderedCommercialReviewServiceV1
{
    Task<PurchaseUnorderedCommercialCandidatesV1> ReadCandidatesAsync(PurchaseUnorderedCommercialCandidateRequestV1 request,
        CancellationToken cancellationToken = default) => throw new PurchasingServiceException(503, "purchasing_unordered_commercial_source_unavailable");
    Task<PurchaseUnorderedCommercialFactsV1> ReadPreviewAsync(PurchaseUnorderedCommercialReviewSubjectV1 subject,
        CancellationToken cancellationToken = default);
    Task<PurchaseUnorderedCommercialReviewWriteV1> RecordAsync(RecordPurchaseUnorderedCommercialReviewV1 request,
        PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default);
}
public static class PurchaseUnorderedCommercialReviewContractV1
{
    public const string Command = "purchasing.unordered-commercial-review.record.v1";
    // Defined only; central registration/proposal and actual grants remain separate human gates.
    public const string Permission = "purchasing.unordered-commercial-review.decide";
    public static PurchaseUnorderedCommercialReviewSubjectV1 Subject(RecordPurchaseUnorderedCommercialReviewV1 request) =>
        new(request.InvoiceId, request.ExpectedInvoiceVersion, request.InvoiceLineId, request.AcceptanceId,
            request.AcceptanceLineId, request.ExpectedAcceptanceVersion, request.MatchedQuantity);
    public static bool Valid(PurchaseUnorderedCommercialCandidateRequestV1? request) => request is not null
        && request.InvoiceId != Guid.Empty && request.InvoiceLineId != Guid.Empty
        && PurchaseInvoiceAcceptanceSelectionContractV1.TryVersion(request.ExpectedInvoiceVersion, out _)
        && request.PageIndex is >= 0 and <= 10000
        && (request.MatchedQuantity is null || PurchaseInvoiceAcceptanceSelectionContractV1.TryQuantity(request.MatchedQuantity, false, out _));
    public static bool TryNativeVersion(string? text, out long version) =>
        PurchaseInvoiceAcceptanceSelectionContractV1.TryVersion(text, out version);
    public static bool TryCandidateQuantity(string? text, out decimal quantity) =>
        PurchaseInvoiceAcceptanceSelectionContractV1.TryQuantity(text, false, out quantity);
    public static bool Valid(PurchaseUnorderedCommercialReviewSubjectV1? subject) => subject is not null
        && subject.InvoiceId != Guid.Empty && subject.InvoiceLineId != Guid.Empty && subject.AcceptanceId != Guid.Empty
        && subject.AcceptanceLineId != Guid.Empty && PurchaseInvoiceAcceptanceSelectionContractV1.TryVersion(subject.ExpectedInvoiceVersion, out _)
        && PurchaseInvoiceAcceptanceSelectionContractV1.TryVersion(subject.ExpectedAcceptanceVersion, out _)
        && (subject.MatchedQuantity is null || PurchaseInvoiceAcceptanceSelectionContractV1.TryQuantity(subject.MatchedQuantity, false, out _));
    public static bool Valid(RecordPurchaseUnorderedCommercialReviewV1? request) => request is not null
        && request.ReviewId != Guid.Empty && request.ExpectedVersion == "0" && request.InvoiceId != Guid.Empty
        && request.InvoiceLineId != Guid.Empty && request.AcceptanceId != Guid.Empty && request.AcceptanceLineId != Guid.Empty
        && PurchaseInvoiceAcceptanceSelectionContractV1.TryVersion(request.ExpectedInvoiceVersion, out _)
        && PurchaseInvoiceAcceptanceSelectionContractV1.TryVersion(request.ExpectedAcceptanceVersion, out _)
        && Enum.IsDefined(request.Decision) && !string.IsNullOrWhiteSpace(request.Reason)
        && request.Reason == request.Reason.Trim() && request.Reason.Length <= 900
        && (request.MatchedQuantity is null || PurchaseInvoiceAcceptanceSelectionContractV1.TryQuantity(request.MatchedQuantity, false, out _));
}
