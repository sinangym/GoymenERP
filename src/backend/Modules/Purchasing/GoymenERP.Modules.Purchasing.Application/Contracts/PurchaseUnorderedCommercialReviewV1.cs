using System.Text.Json.Serialization;
using GoymenERP.Modules.Purchasing.Domain.Invoices;

namespace GoymenERP.Modules.Purchasing.Application.Contracts;

public enum PurchaseUnorderedCommercialDecisionV1 { Accepted = 1, Refused = 2 }

/// <summary>A single material commercial review of an actual official invoice price, never a fabricated PO price.
/// No payment, stock, journal or payable is created by this command.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record RecordPurchaseUnorderedCommercialReviewV1(Guid ReviewId, string ExpectedVersion, Guid InvoiceId,
    string ExpectedInvoiceVersion, Guid InvoiceLineId, Guid AcceptanceId, Guid AcceptanceLineId,
    string ExpectedAcceptanceVersion, PurchaseUnorderedCommercialDecisionV1 Decision, string Reason);

/// <summary>Actual immutable owner facts shown to the reviewer. Net and tax are the recorded invoice amounts,
/// NOT an ExpectedNet price benchmark or a claim that the PO tolerance check passed.</summary>
public sealed record PurchaseUnorderedCommercialFactsV1(Guid CompanyId, Guid InvoiceId, long InvoiceVersion,
    Guid InvoiceLineId, Guid ProductId, Guid UnitId, string LinePurpose, Guid SupplierPartyId, Guid CompanyAccountId, Guid CurrencyId,
    Guid FunctionalCurrencyId, int MoneyScale, int FunctionalScale, decimal? OfficialRate,
    PurchaseInvoiceSource OfficialSource, PurchaseInvoiceAmounts Amounts, PurchaseInvoiceAmounts? FunctionalAmounts,
    decimal Quantity, PurchaseInvoiceFiscalQuantityProofV1 QuantityProof, string InvoicePreparedBy, PurchaseUnorderedPhysicalReceiptRecordV1 PhysicalReceipt);

public sealed record PurchaseUnorderedCommercialReviewRecordV1(long Version, RecordPurchaseUnorderedCommercialReviewV1 Request,
    PurchaseUnorderedCommercialFactsV1 Facts, string ReviewedBy, DateTimeOffset ReviewedAtUtc);
public sealed record PurchaseUnorderedCommercialReviewWriteV1(PurchaseUnorderedCommercialReviewRecordV1 Record,
    bool IsReplay, string OriginalCorrelationId);
public interface IPurchaseUnorderedCommercialReviewServiceV1
{
    Task<PurchaseUnorderedCommercialReviewWriteV1> RecordAsync(RecordPurchaseUnorderedCommercialReviewV1 request,
        PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default);
}
public static class PurchaseUnorderedCommercialReviewContractV1
{
    public const string Command = "purchasing.unordered-commercial-review.record.v1";
    // Defined only; central registration/proposal and actual grants remain separate human gates.
    public const string Permission = "purchasing.unordered-commercial-review.decide";
    public static bool Valid(RecordPurchaseUnorderedCommercialReviewV1? request) => request is not null
        && request.ReviewId != Guid.Empty && request.ExpectedVersion == "0" && request.InvoiceId != Guid.Empty
        && request.InvoiceLineId != Guid.Empty && request.AcceptanceId != Guid.Empty && request.AcceptanceLineId != Guid.Empty
        && PurchaseInvoiceAcceptanceSelectionContractV1.TryVersion(request.ExpectedInvoiceVersion, out _)
        && PurchaseInvoiceAcceptanceSelectionContractV1.TryVersion(request.ExpectedAcceptanceVersion, out _)
        && Enum.IsDefined(request.Decision) && !string.IsNullOrWhiteSpace(request.Reason)
        && request.Reason == request.Reason.Trim() && request.Reason.Length <= 900;
}
