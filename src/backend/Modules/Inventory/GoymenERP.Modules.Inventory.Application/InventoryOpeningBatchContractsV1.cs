using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Inventory.Application;

/// <summary>
/// W5-MIGRASYON/CUTOVER P2-b (YOL-D51, YOL-D54, DEC-MIG-001): the opening-count file of the
/// <c>stock-opening-count</c> template (contracts/migration/opening-templates-v1.json) as a hash-bound batch. The preparer
/// previews and submits the file under <see cref="InventoryPermissionManifestV1.OpeningStockRecord"/>; a different person
/// approves or rejects the whole batch under <see cref="InventoryPermissionManifestV1.OpeningStockApprove"/>, and approval
/// records one opening count per location through the existing opening-count core. Version 1 accepts kilogram pieces
/// owned by the company; a base-unit quantity or an owner party is refused per line, never ignored.
/// </summary>
public static class InventoryOpeningBatchFormatV1
{
    public const string TemplateKind = "stock-opening-count";

    /// <summary>The exact header of version 1 (the template's column order).</summary>
    public static IReadOnlyList<string> Columns { get; } =
    [
        "sourceSystem", "sourceId", "locationCode", "labelCode", "productLegacyCode", "heatNumber", "coilNumber",
        "quantityKg", "baseQuantity", "ownerPartyCode",
    ];

    public const int MaximumFileBytes = 8 * 1024 * 1024;
    public const int MaximumLines = 20_000;
}

/// <summary>The stable reason codes of an opening batch.</summary>
public static class InventoryOpeningBatchCodesV1
{
    public const string FileInvalid = "inventory_opening_batch_file_invalid";
    public const string HeaderInvalid = "inventory_opening_batch_header_invalid";
    public const string TooLarge = "inventory_opening_batch_too_large";
    public const string Empty = "inventory_opening_batch_empty";
    public const string Required = "required";
    public const string TooLong = "too_long";
    public const string Duplicate = "duplicate_in_file";
    public const string SourceAlreadyLoaded = "source_already_loaded";
    public const string LocationUnknown = "location_unknown";
    public const string LocationInactive = "location_inactive";
    public const string LocationExternal = "location_external";
    public const string ProductUnknown = "product_unknown";
    public const string ProductNotEligible = "product_not_eligible";
    public const string LabelCodeTaken = "label_code_taken";
    public const string QuantityInvalid = "quantity_invalid";
    public const string BaseUnitNotSupported = "base_unit_not_supported";
    public const string OwnerNotSupported = "owner_party_not_supported";
    public const string HasIssues = "inventory_opening_batch_has_issues";
    public const string HashMismatch = "inventory_opening_batch_hash_mismatch";
    public const string NotFound = "inventory_opening_batch_not_found";
    public const string VersionConflict = "inventory_opening_batch_version_conflict";
    public const string AlreadyDecided = "inventory_opening_batch_already_decided";
    public const string SelfDecision = "inventory_opening_batch_self_decision";
    public const string ReasonRequired = "inventory_opening_batch_reason_required";

    /// <summary>The approval's re-validation found lines the stored file can no longer record (issues name them).</summary>
    public const string Stale = "inventory_opening_batch_stale";

    /// <summary>Applying the approved batch stopped at a location the opening-count core refused; the batch shows the code.</summary>
    public const string ApplyRefused = "inventory_opening_batch_apply_refused";
}

/// <summary>One refused cell of the file: its line (1 = header), column and reason code.</summary>
public sealed record InventoryOpeningBatchIssueV1(int LineNumber, string Field, string Code);

/// <summary>Kilograms and pieces per location, the batch's own reconciliation figures.</summary>
public sealed record InventoryOpeningBatchLocationTotalV1(string LocationCode, int Pieces, string TotalKg);

/// <summary>What the file would record; no write happens while any issue remains.</summary>
public sealed record InventoryOpeningBatchPreviewV1(string FileName, string ContentSha256, DateOnly CountedOn, int LineCount,
    string TotalKg, IReadOnlyList<InventoryOpeningBatchLocationTotalV1> Locations, IReadOnlyList<InventoryOpeningBatchIssueV1> Issues);

/// <summary>
/// A stored batch as read back. <paramref name="AppliedPieces"/> counts the lines whose opening count is recorded (derived
/// from the recorded counts, never stored); <paramref name="ApplyFailureCode"/> is the core's refusal code when applying an
/// approved batch stopped.
/// </summary>
public sealed record InventoryOpeningBatchViewV1(Guid BatchId, string Status, string FileName, string ContentSha256,
    DateOnly CountedOn, int LineCount, string TotalKg, string SubmittedBy, DateTimeOffset SubmittedAtUtc, string? DecidedBy,
    DateTimeOffset? DecidedAtUtc, string? DecisionReason, long Version, int AppliedPieces, string? ApplyFailureCode);

/// <summary>
/// The approver's queue: batches still waiting for a decision and approved ones whose application has not completed,
/// newest first (at most <see cref="MaximumItems"/>).
/// </summary>
public sealed record InventoryOpeningBatchQueueV1(IReadOnlyList<InventoryOpeningBatchViewV1> Items)
{
    public const int MaximumItems = 50;
}

/// <summary>The approver's decision on the whole batch, bound to the version and content hash it saw.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record DecideInventoryOpeningBatchV1(
    [property: JsonRequired] bool Approve,
    [property: JsonRequired] long ExpectedVersion,
    [property: JsonRequired] string ContentSha256,
    string? Reason);

/// <summary>A location of the counting company as the code resolution port found it.</summary>
public sealed record InventoryOpeningLocationCodeV1(string Code, Guid LocationId, bool IsActive, bool IsExternal);

/// <summary>A product card an old code names, at its current version.</summary>
public sealed record InventoryOpeningProductCodeV1(string LegacyCode, Guid ProductId, string ProductVersion);

/// <summary>
/// The host adapter that turns template codes into identities through the Organization and Product owners (P2-b). A code
/// with no owner record is absent from the answer; an unavailable owner throws
/// <see cref="InventoryOpeningServiceException"/> 503.
/// </summary>
public interface IInventoryOpeningCodeResolutionPortV1
{
    Task<IReadOnlyList<InventoryOpeningLocationCodeV1>> ResolveLocationsAsync(Guid companyId, IReadOnlyCollection<string> codes,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<InventoryOpeningProductCodeV1>> ResolveProductsAsync(IReadOnlyCollection<string> legacyCodes,
        CancellationToken cancellationToken);
}

/// <summary>A refusal of the opening batch command with its HTTP status, stable code and per-line issues.</summary>
public sealed class InventoryOpeningBatchException(int status, string code, IReadOnlyList<InventoryOpeningBatchIssueV1>? issues = null,
    Exception? innerException = null) : Exception(code, innerException)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
    public IReadOnlyList<InventoryOpeningBatchIssueV1> Issues { get; } = issues ?? [];
}

/// <summary>Batch statuses as the API names them.</summary>
public static class InventoryOpeningBatchStatusesV1
{
    public const string Submitted = "Submitted";
    public const string Approved = "Approved";
    public const string Rejected = "Rejected";
}

/// <summary>The opening-count file to preview: its name, the counted-on business date and its bytes (base64 in JSON).</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PreviewInventoryOpeningBatchV1(
    [property: JsonRequired] string FileName,
    [property: JsonRequired] DateOnly CountedOn,
    [property: JsonRequired] byte[] Content);

/// <summary>The same file to submit, bound to the content hash its preview showed.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SubmitInventoryOpeningBatchV1(
    [property: JsonRequired] string FileName,
    [property: JsonRequired] DateOnly CountedOn,
    [property: JsonRequired] byte[] Content,
    [property: JsonRequired] string ExpectedContentSha256);

/// <summary>The closed problem codes of the opening batch routes, per HTTP status (the OpenAPI lists exactly these).</summary>
public static class InventoryOpeningBatchHttpCodesV1
{
    public const string Path = "/api/v1/inventory/opening-batches";

    public static IReadOnlyList<string> Status400Codes { get; } =
    [
        InventoryOpeningBatchCodesV1.Empty, InventoryOpeningBatchCodesV1.FileInvalid, InventoryOpeningBatchCodesV1.HeaderInvalid,
        InventoryOpeningBatchCodesV1.ReasonRequired, InventoryOpeningBatchCodesV1.TooLarge, InventoryOpeningCodesV1.ValidationFailed,
    ];

    public static IReadOnlyList<string> Status404Codes { get; } = [InventoryOpeningBatchCodesV1.NotFound];

    public static IReadOnlyList<string> Status409Codes { get; } =
    [
        InventoryOpeningBatchCodesV1.AlreadyDecided, InventoryOpeningBatchCodesV1.ApplyRefused,
        InventoryOpeningBatchCodesV1.HashMismatch, InventoryOpeningBatchCodesV1.SelfDecision,
        InventoryOpeningBatchCodesV1.SourceAlreadyLoaded, InventoryOpeningBatchCodesV1.Stale,
        InventoryOpeningBatchCodesV1.VersionConflict, InventoryOpeningCodesV1.IdempotencyConflict,
    ];

    public static IReadOnlyList<string> Status422Codes { get; } = [InventoryOpeningBatchCodesV1.HasIssues];

    public static IReadOnlyList<string> Status503Codes { get; } =
    [
        InventoryOpeningCodesV1.LocationUnavailable, InventoryOpeningCodesV1.PermissionUnregistered,
        InventoryOpeningCodesV1.ProductEligibilityUnavailable,
    ];
}

/// <summary>
/// The decision's answer: the batch and how many of its pieces are recorded after it (all of them once an approval completes;
/// 0 on a rejection).
/// </summary>
public sealed record InventoryOpeningBatchDecisionResultV1(InventoryOpeningBatchViewV1 Batch, int RecordedPieces, int TotalPieces);

/// <summary>A decision answer with the replay facts the route turns into <c>Idempotency-Replayed</c> headers.</summary>
public sealed record InventoryOpeningBatchDecisionOutcomeV1(InventoryOpeningBatchDecisionResultV1 Result, bool Replayed,
    string? OriginalCorrelationId);

/// <summary>A submit answer with the replay facts the route turns into a 200 with <c>Idempotency-Replayed</c> headers.</summary>
public sealed record InventoryOpeningBatchSubmitResultV1(InventoryOpeningBatchViewV1 View, bool Replayed, string? OriginalCorrelationId);

/// <summary>
/// P2-b (YOL-D51, YOL-D54): the opening batch owner's commands and reads as the routes call them. Preview, submit and the
/// preparer's read measure <see cref="InventoryPermissionManifestV1.OpeningStockRecord"/>; the queue, the review read and
/// the decision measure <see cref="InventoryPermissionManifestV1.OpeningStockApprove"/>.
/// </summary>
public interface IInventoryOpeningBatchServiceV1
{
    Task<InventoryOpeningBatchPreviewV1> PreviewAsync(string fileName, byte[] content, DateOnly countedOn, CancellationToken cancellationToken);

    Task<InventoryOpeningBatchSubmitResultV1> SubmitAsync(string fileName, byte[] content, DateOnly countedOn, string expectedContentSha256,
        InventoryCommandMetadata metadata, CancellationToken cancellationToken);

    Task<InventoryOpeningBatchDecisionOutcomeV1> DecideAsync(Guid batchId, DecideInventoryOpeningBatchV1 request,
        InventoryCommandMetadata metadata, CancellationToken cancellationToken);

    Task<InventoryOpeningBatchViewV1> ReadAsync(Guid batchId, bool forDecision, CancellationToken cancellationToken);

    Task<InventoryOpeningBatchQueueV1> ListForDecisionAsync(CancellationToken cancellationToken);
}
