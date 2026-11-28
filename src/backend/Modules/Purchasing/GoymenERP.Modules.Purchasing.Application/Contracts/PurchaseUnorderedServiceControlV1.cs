using System.Text.Json.Serialization;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using GoymenERP.Modules.Purchasing.Domain.Services;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Modules.Purchasing.Application.Contracts;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PurchaseUnorderedServiceControlSubjectV1(Guid AcceptanceId, Guid AcceptanceLineId, string ExpectedAcceptanceVersion, PurchaseServiceOrderKind Kind);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record RecordPurchaseUnorderedServiceControlV1(Guid ControlId, string ExpectedVersion,
    PurchaseUnorderedServiceControlSubjectV1 Subject, PurchaseUnorderedCommercialDecisionV1 Decision, string Reason);

/// <summary>Genuine immutable service occurrence and approved unit profile. No PO, product,
/// expected price, physical stock receipt, cost allocation or payment authority is fabricated.</summary>
public sealed record PurchaseUnorderedServiceControlFactsV1(PurchaseUnorderedAcceptanceRecordV1 Occurrence, UnitProfileV1 UnitProfile, decimal Quantity);
public sealed record PurchaseUnorderedServiceControlRecordV1(long Version, RecordPurchaseUnorderedServiceControlV1 Request,
    PurchaseUnorderedServiceControlFactsV1 Facts, string ControlledBy, DateTimeOffset ControlledAtUtc);
public sealed record PurchaseUnorderedServiceControlWriteV1(PurchaseUnorderedServiceControlRecordV1 Record,
    bool IsReplay, string OriginalCorrelationId);

public interface IPurchaseUnorderedServiceControlV1
{
    Task<PurchaseUnorderedServiceControlRecordV1?> ReadRecordedAsync(Guid acceptanceId, Guid acceptanceLineId,
        CancellationToken cancellationToken = default) => throw new PurchasingServiceException(503, "purchasing_unordered_service_source_unavailable");
    Task<PurchaseUnorderedServiceControlFactsV1> ReadPreviewAsync(PurchaseUnorderedServiceControlSubjectV1 subject,
        CancellationToken cancellationToken = default);
    Task<PurchaseUnorderedServiceControlWriteV1> RecordAsync(RecordPurchaseUnorderedServiceControlV1 request,
        PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default);
}

public static class PurchaseUnorderedServiceControlContractV1
{
    public const string Permission = PurchasingPermissionManifestV1.UnorderedServiceControlDecide;
    public const string Command = "purchasing.unordered-service-control.record.v1";
    public static bool Valid(PurchaseUnorderedServiceControlSubjectV1? subject) => subject is not null
        && subject.AcceptanceId != Guid.Empty
        && subject.AcceptanceLineId != Guid.Empty && Enum.IsDefined(subject.Kind)
        && PurchaseInvoiceAcceptanceSelectionContractV1.TryVersion(subject.ExpectedAcceptanceVersion, out _);
    public static bool Valid(RecordPurchaseUnorderedServiceControlV1? request) => request is not null
        && request.ControlId != Guid.Empty && request.ExpectedVersion == "0" && Valid(request.Subject)
        && Enum.IsDefined(request.Decision) && !string.IsNullOrWhiteSpace(request.Reason)
        && request.Reason == request.Reason.Trim() && request.Reason.Length <= 900;
}
