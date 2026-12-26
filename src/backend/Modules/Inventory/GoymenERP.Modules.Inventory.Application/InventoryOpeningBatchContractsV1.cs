using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Inventory.Application;

/// <summary>
/// W5-MIGRASYON/CUTOVER P2-b (YOL-D51, YOL-D54, DEC-MIG-001): the opening-count file of the
/// <c>stock-opening-count</c> template (contracts/migration/opening-templates-v1.json) as a hash-bound batch. The preparer
/// previews and submits the file under <see cref="InventoryPermissionManifestV1.OpeningStockRecord"/>; a different person
/// approves or rejects the whole batch under <see cref="InventoryPermissionManifestV1.OpeningStockApprove"/>, and approval
/// records one opening count per location and owner through the existing opening-count core.
/// <para>
/// B5 (KIM-D90, KIM-D100, KIM-D128, YOL-D82): each label names its ERP product card by <c>productCode</c>; the required
/// <c>mikroStockCode</c> is the Mikro reconciliation and opening-cost key (KIM-D100), never resolved to a card. A long
/// product's label may count its pieces (<c>pieceCount</c>). An unweighed label carries its theoretical kilograms with
/// <c>weightBasis</c> = <c>Theoretical</c> and a <c>note</c> saying so. Stock the company does not own (tolling/consignment) names its owner by <c>ownerPartyCode</c>
/// (an ERP Cari code or the Mikro code): it is recorded under that owner and stays out of the stock value. An external
/// warehouse location is still refused per line (B5b).
/// </para>
/// </summary>
public static class InventoryOpeningBatchFormatV1
{
    public const string TemplateKind = "stock-opening-count";

    /// <summary>The exact header (the template's column order; B5 replaced the first one before any opening was loaded).</summary>
    public static IReadOnlyList<string> Columns { get; } =
    [
        "sourceSystem", "sourceId", "locationCode", "labelCode", "productCode", "mikroStockCode", "heatNumber", "coilNumber",
        "quantityKg", "pieceCount", "weightBasis", "ownerPartyCode", "note", CostClassColumn,
    ];

    /// <summary>
    /// URT-D128: the main account of our own goods, 150, 151, 152 or 153. Empty: nobody chose, and their cost waits. A file made before this
    /// column existed is read as one that leaves it empty.
    /// </summary>
    public const string CostClassColumn = "costClass";

    /// <summary>YOL-D82: the <c>weightBasis</c> of a weighed label.</summary>
    public const string WeightBasisWeighed = "Weighed";

    /// <summary>YOL-D82: the <c>weightBasis</c> of an unweighed label: its kilograms are theoretical and its note says so.</summary>
    public const string WeightBasisTheoretical = "Theoretical";

    /// <summary>The longest note a line keeps.</summary>
    public const int NoteMaximumLength = 500;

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

    /// <summary>
    /// The source system's name is stored one byte per character: a letter outside ASCII (such as the Turkish dotted capital I)
    /// would be changed without a word and the same document could then be loaded twice under two names.
    /// </summary>
    public const string SourceSystemNotAscii = "source_system_not_ascii";

    public const string Duplicate = "duplicate_in_file";
    public const string SourceAlreadyLoaded = "source_already_loaded";
    public const string LocationUnknown = "location_unknown";
    public const string LocationInactive = "location_inactive";
    public const string LocationExternal = "location_external";
    public const string ProductUnknown = "product_unknown";
    public const string ProductNotEligible = "product_not_eligible";
    public const string LabelCodeTaken = "label_code_taken";
    public const string QuantityInvalid = "quantity_invalid";

    /// <summary>
    /// YOL-D268: a kg text of the shape "12.500" (twelve thousand five hundred or twelve and a half?) is refused, never
    /// read; the screen shows <see cref="GoymenERP.BuildingBlocks.Quantities.DecimalEntryText.AmbiguousHint"/>.
    /// </summary>
    public const string QuantityAmbiguous = "quantity_ambiguous";
    /// <summary>KIM-D128: a piece count that is not a positive whole number.</summary>
    public const string PieceCountInvalid = "piece_count_invalid";

    /// <summary>AG-020 (KIM-D66, KIM-D128): the product's family is counted in pieces and the line has no piece count.</summary>
    public const string PieceCountRequired = "piece_count_required";

    /// <summary>YOL-D82: a <c>weightBasis</c> other than Weighed or Theoretical.</summary>
    public const string ValueInvalid = "value_invalid";

    /// <summary>URT-D128: a cost class other than 150, 151, 152 or 153.</summary>
    public const string CostClassInvalid = "cost_class_invalid";

    /// <summary>URT-D128: a class for goods the company does not own.</summary>
    public const string CostClassNotOurs = "cost_class_not_ours";

    /// <summary>YOL-D82: an unweighed label (theoretical kilograms) without the note that says so.</summary>
    public const string NoteRequired = "note_required";

    /// <summary>The owner Cari code names no Cari with an account in this company.</summary>
    public const string OwnerUnknown = "owner_party_unknown";

    /// <summary>The owner Cari code names more than one Cari account.</summary>
    public const string OwnerAmbiguous = "owner_party_ambiguous";

    /// <summary>The owner Cari or its account in this company is passive.</summary>
    public const string OwnerInactive = "owner_party_inactive";

    /// <summary>The owner's account is neither a customer nor a supplier (SINAN-CEVAP 7547327950).</summary>
    public const string OwnerRoleMissing = "owner_party_role_missing";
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

    /// <summary>Lines are excluded only from an approved batch whose application has not completed.</summary>
    public const string NotIncomplete = "inventory_opening_batch_not_incomplete";

    /// <summary>An exclusion names no line, or a line twice.</summary>
    public const string LinesRequired = "inventory_opening_batch_lines_required";

    /// <summary>
    /// An exclusion names a line that is not pending (already recorded, already excluded or unknown) or a pending line that
    /// nothing blocks now (YOL-D55: only blocked lines are excluded); issues name each.
    /// </summary>
    public const string LinesInvalid = "inventory_opening_batch_lines_invalid";

    /// <summary>The issue code of a named line that is not pending.</summary>
    public const string LineNotPending = "line_not_pending";

    /// <summary>The issue code of a named pending line that nothing blocks now (it waits for its location's count).</summary>
    public const string LineNotBlocked = "line_not_blocked";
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
/// from the recorded counts, never stored); <paramref name="ExcludedPieces"/> counts the lines an approver excluded from an
/// approved batch with a reason (0 otherwise); the application is complete when the two together reach
/// <paramref name="LineCount"/>. <paramref name="ApplyFailureCode"/> is the core's refusal code when applying an approved
/// batch stopped.
/// </summary>
public sealed record InventoryOpeningBatchViewV1(Guid BatchId, string Status, string FileName, string ContentSha256,
    DateOnly CountedOn, int LineCount, string TotalKg, string SubmittedBy, DateTimeOffset SubmittedAtUtc, string? DecidedBy,
    DateTimeOffset? DecidedAtUtc, string? DecisionReason, long Version, int AppliedPieces, int ExcludedPieces, string? ApplyFailureCode);

/// <summary>
/// Sinan 7357891411 (YOL-D55): an approver (never the submitter) excludes pending lines of an approved batch whose
/// application stopped, with a reason, at the version and hash shown. The excluded lines release their source records and
/// label codes (a corrected file carries them again) and the remaining lines are applied at once.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ExcludeInventoryOpeningBatchLinesV1(
    [property: JsonRequired] long ExpectedVersion,
    [property: JsonRequired] string ContentSha256,
    [property: JsonRequired] IReadOnlyList<int> LineNumbers,
    [property: JsonRequired] string Reason);

/// <summary>
/// What blocks a pending line now: the field, the reason code and, for a label code another label holds, that label (so the
/// approver opens it). An empty list means the line waits for another line of its location or for a passing condition.
/// </summary>
public sealed record InventoryOpeningBatchLineBlockV1(string Field, string Code, Guid? ConflictLabelId);

/// <summary>A pending line of an approved batch (its opening count not recorded, not excluded) with what blocks it now.</summary>
public sealed record InventoryOpeningBatchPendingLineV1(int LineNumber, string SourceSystem, string SourceId, Guid LocationId,
    string LabelCode, Guid ProductId, string QuantityKg, IReadOnlyList<InventoryOpeningBatchLineBlockV1> Blocks);

/// <summary>
/// The pending lines of an approved batch whose application has not completed, re-checked now (location, product
/// eligibility at the stored version, label codes), at the batch version the answer was read from.
/// </summary>
public sealed record InventoryOpeningBatchPendingLinesV1(Guid BatchId, long Version, IReadOnlyList<InventoryOpeningBatchPendingLineV1> Items);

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

/// <summary>B5 (KIM-D90): the product card an ERP product code currently names, at its current version.</summary>
public sealed record InventoryOpeningProductCodeV1(string ProductCode, Guid ProductId, string ProductVersion);

/// <summary>
/// B5 (YOL-D82): a Cari an owner code names, with this company's account, whether both are active and the account's customer
/// and supplier roles; the opening-count core requires one of them of an owner (SINAN-CEVAP 7547327950).
/// </summary>
public sealed record InventoryOpeningOwnerCodeV1(string Code, Guid PartyId, Guid CompanyAccountId, bool IsActive,
    bool HasCustomerRole = true, bool HasSupplierRole = false);

/// <summary>
/// The host adapter that turns template codes into identities through the Organization and Product owners (P2-b). A code
/// with no owner record is absent from the answer; an unavailable owner throws
/// <see cref="InventoryOpeningServiceException"/> 503.
/// </summary>
public interface IInventoryOpeningCodeResolutionPortV1
{
    Task<IReadOnlyList<InventoryOpeningLocationCodeV1>> ResolveLocationsAsync(Guid companyId, IReadOnlyCollection<string> codes,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<InventoryOpeningProductCodeV1>> ResolveProductsAsync(IReadOnlyCollection<string> productCodes,
        CancellationToken cancellationToken);

    /// <summary>B5: the owner Cari codes (ERP Cari code or Mikro code); a code may answer more than one account.</summary>
    Task<IReadOnlyList<InventoryOpeningOwnerCodeV1>> ResolveOwnersAsync(IReadOnlyCollection<string> codes,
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
        InventoryOpeningBatchCodesV1.LinesRequired, InventoryOpeningBatchCodesV1.ReasonRequired, InventoryOpeningBatchCodesV1.TooLarge,
        InventoryOpeningCodesV1.ValidationFailed,
    ];

    public static IReadOnlyList<string> Status404Codes { get; } = [InventoryOpeningBatchCodesV1.NotFound];

    public static IReadOnlyList<string> Status409Codes { get; } =
    [
        InventoryOpeningBatchCodesV1.AlreadyDecided, InventoryOpeningBatchCodesV1.ApplyRefused,
        InventoryOpeningBatchCodesV1.HashMismatch, InventoryOpeningBatchCodesV1.NotIncomplete, InventoryOpeningBatchCodesV1.SelfDecision,
        InventoryOpeningBatchCodesV1.SourceAlreadyLoaded, InventoryOpeningBatchCodesV1.Stale,
        InventoryOpeningBatchCodesV1.VersionConflict, InventoryOpeningCodesV1.IdempotencyConflict, InventoryOpeningCodesV1.PeriodClosed,
    ];

    public static IReadOnlyList<string> Status422Codes { get; } = [InventoryOpeningBatchCodesV1.HasIssues, InventoryOpeningBatchCodesV1.LinesInvalid];

    public static IReadOnlyList<string> Status503Codes { get; } =
    [
        InventoryOpeningCodesV1.LocationUnavailable, InventoryOpeningCodesV1.PermissionUnregistered,
        InventoryOpeningCodesV1.ProductEligibilityUnavailable, InventoryOpeningCodesV1.PeriodUnavailable,
    ];
}

/// <summary>
/// The decision's answer: the batch and how many of its pieces are recorded after it (all of them once an approval completes;
/// 0 on a rejection). <paramref name="TotalPieces"/> is the lines to record: the file's lines less the excluded ones.
/// </summary>
public sealed record InventoryOpeningBatchDecisionResultV1(InventoryOpeningBatchViewV1 Batch, int RecordedPieces, int TotalPieces);

/// <summary>A decision answer with the replay facts the route turns into <c>Idempotency-Replayed</c> headers.</summary>
public sealed record InventoryOpeningBatchDecisionOutcomeV1(InventoryOpeningBatchDecisionResultV1 Result, bool Replayed,
    string? OriginalCorrelationId);

/// <summary>A submit answer with the replay facts the route turns into a 200 with <c>Idempotency-Replayed</c> headers.</summary>
public sealed record InventoryOpeningBatchSubmitResultV1(InventoryOpeningBatchViewV1 View, bool Replayed, string? OriginalCorrelationId);

/// <summary>
/// P2-b (YOL-D51, YOL-D54, YOL-D55): the opening batch owner's commands and reads as the routes call them. Preview, submit
/// and the preparer's read measure <see cref="InventoryPermissionManifestV1.OpeningStockRecord"/>; the queue, the review
/// read, the decision, the pending-line read and the exclusion measure
/// <see cref="InventoryPermissionManifestV1.OpeningStockApprove"/>.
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

    /// <summary>YOL-D55: the pending lines of an approved, incomplete batch and what blocks each now (approve name).</summary>
    Task<InventoryOpeningBatchPendingLinesV1> ReadPendingLinesAsync(Guid batchId, CancellationToken cancellationToken);

    /// <summary>YOL-D55: excludes pending lines with a reason and applies the rest (approve name, never the submitter).</summary>
    Task<InventoryOpeningBatchDecisionOutcomeV1> ExcludeLinesAsync(Guid batchId, ExcludeInventoryOpeningBatchLinesV1 request,
        InventoryCommandMetadata metadata, CancellationToken cancellationToken);
}
