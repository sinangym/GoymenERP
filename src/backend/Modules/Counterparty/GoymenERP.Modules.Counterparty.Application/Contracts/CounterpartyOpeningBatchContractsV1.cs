using System.Text.Json.Serialization;
using GoymenERP.Modules.Counterparty.Domain.Parties;

namespace GoymenERP.Modules.Counterparty.Application.Contracts;

/// <summary>
/// W5-MIGRASYON/CUTOVER P2-c (YOL-D51, YOL-D54, YOL-D61, DEC-MIG-001, KIM-D60, KIM-D61, KIM-D62, KIM-D65): the
/// <c>counterparties</c> template of contracts/migration/opening-templates-v1.json as a hash-bound batch. The preparer
/// previews and submits the file; a different person approves or rejects the whole batch, and approval opens, links or
/// maps one Cari per tax number group in this company.
/// </summary>
public static class CounterpartyOpeningBatchFormatV1
{
    public const string TemplateKind = "counterparties";

    /// <summary>The exact header of version 1 (the template's column order).</summary>
    public static IReadOnlyList<string> Columns { get; } =
    [
        "sourceSystem", "sourceId", "integrationCode", "partyKind", "legalName", "tradeName", "taxId", "taxOffice",
        "foreignCountryCode", "foreignTaxNumber", "roles", "addressPurpose", "addressLine1", "addressLine2", "district",
        "city", "postalCode", "countryCode", "phone", "email",
    ];

    public const int MaximumFileBytes = 8 * 1024 * 1024;
    public const int MaximumLines = 20_000;

    /// <summary>
    /// The tax number groups one apply call records (each in its own transaction). A larger approved batch stays
    /// incomplete and any approver but the submitter continues it at the approved version.
    /// </summary>
    public const int MaximumGroupsPerApply = 500;

    /// <summary>The reviewer's line page size limit.</summary>
    public const int MaximumLinesPerPage = 500;

    public const string PartyKindCompany = "Company";
    public const string PartyKindPerson = "Person";

    /// <summary>
    /// KIM-D65/KIM-D77: numbers that stand in for a foreign or unregistered buyer on a document. They are never a Cari's tax
    /// number nor its foreign tax number; a foreign Cari carries its country and, when known, its foreign tax number. The
    /// party's own list (<see cref="Party.TaxIdentityPlaceholders"/>).
    /// </summary>
    public static IReadOnlyList<string> TaxIdentityPlaceholders => Party.TaxIdentityPlaceholders;
}

/// <summary>
/// P2-c (YOL-D51) permission name, the Counterparty owner's spelling. The central catalogue (ErpPermissions) registers it;
/// registering grants nothing: no role, seed or user receives it (human gate). Company-wide only; not Critical. Preparing
/// the file stays under <c>counterparty.parties.create</c>; the approver also needs <c>counterparty.parties.read</c>.
/// </summary>
public static class CounterpartyOpeningBatchPermissionsV1
{
    /// <summary>Approve or reject a submitted Cari opening batch, continue its application and exclude blocked lines.</summary>
    public const string Approve = "counterparty.opening-batches.approve";
}

/// <summary>The stable reason codes of a Cari opening batch, its line issues and its line warnings.</summary>
public static class CounterpartyOpeningBatchCodesV1
{
    public const string FileInvalid = "counterparty_opening_batch_file_invalid";
    public const string HeaderInvalid = "counterparty_opening_batch_header_invalid";
    public const string TooLarge = "counterparty_opening_batch_too_large";
    public const string Empty = "counterparty_opening_batch_empty";
    public const string HasIssues = "counterparty_opening_batch_has_issues";
    public const string HashMismatch = "counterparty_opening_batch_hash_mismatch";
    public const string NotFound = "counterparty_opening_batch_not_found";
    public const string VersionConflict = "counterparty_opening_batch_version_conflict";
    public const string AlreadyDecided = "counterparty_opening_batch_already_decided";
    public const string SelfDecision = "counterparty_opening_batch_self_decision";
    public const string ReasonRequired = "counterparty_opening_batch_reason_required";
    public const string IdempotencyConflict = "counterparty_opening_batch_idempotency_conflict";
    public const string PageInvalid = "counterparty_opening_batch_page_invalid";

    /// <summary>The approval's re-planning no longer matches the stored plan (issues name the lines); nothing changes.</summary>
    public const string Stale = "counterparty_opening_batch_stale";

    /// <summary>Applying the approved batch stopped at a group the store refused; the batch shows the code.</summary>
    public const string ApplyRefused = "counterparty_opening_batch_apply_refused";

    /// <summary>YOL-D55/YOL-D61: lines are excluded only from an approved batch whose application has not completed.</summary>
    public const string NotIncomplete = "counterparty_opening_batch_not_incomplete";

    /// <summary>An exclusion names no line, or a line twice.</summary>
    public const string LinesRequired = "counterparty_opening_batch_lines_required";

    /// <summary>
    /// An exclusion names a line that is not pending, or a pending line that nothing blocks now (YOL-D55: only blocked lines
    /// are excluded); issues name each.
    /// </summary>
    public const string LinesInvalid = "counterparty_opening_batch_lines_invalid";

    public const string Unauthenticated = "counterparty_opening_batch_unauthenticated";
    public const string Forbidden = "counterparty_opening_batch_forbidden";
    public const string PermissionUnregistered = "counterparty_opening_batch_permission_unregistered";

    // Line issues (the line is not stored while any remains).
    public const string Required = "required";
    public const string TooLong = "too_long";

    /// <summary>
    /// The source system's name is stored one byte per character: a letter outside ASCII (such as the Turkish dotted capital I)
    /// would be changed without a word and the same document could then be loaded twice under two names.
    /// </summary>
    public const string SourceSystemNotAscii = "source_system_not_ascii";
    public const string ValueInvalid = "value_invalid";
    public const string Duplicate = "duplicate_in_file";
    public const string SourceAlreadyLoaded = "source_already_loaded";
    public const string TaxIdentityInvalid = "tax_identity_invalid";
    public const string TaxIdentityPlaceholder = "tax_identity_placeholder";
    public const string TaxOfficeRequiresTaxIdentity = "tax_office_requires_tax_identity";
    public const string ForeignIdentityIncomplete = "foreign_identity_incomplete";
    public const string ForeignCountryInvalid = "foreign_country_invalid";

    /// <summary>KIM-D79: the line gives both a VKN/TCKN and a foreign identity; a Cari carries one kind.</summary>
    public const string TaxIdentityKindConflict = "tax_identity_kind_conflict";
    public const string RolesInvalid = "roles_invalid";

    /// <summary>
    /// KIM-D103 (Service removed by KIM-D114): a Tolling line also names the direction of the trade — Customer (we invoice them; Mikro 120)
    /// and/or Supplier (they invoice us; Mikro 320) — so its Mikro code has a field (KIM-D92).
    /// </summary>
    public const string DirectionRoleRequired = "direction_role_required";
    public const string AddressIncomplete = "address_incomplete";
    public const string ContactInvalid = "contact_invalid";
    public const string IntegrationCodeTaken = "integration_code_taken";
    public const string IntegrationCodeConflict = "integration_code_conflict";
    public const string PartyInactive = "party_inactive";
    public const string TaxIdentityAmbiguous = "tax_identity_ambiguous";
    public const string PartyNotVisible = "party_not_visible";
    public const string AccountInactive = "account_inactive";
    public const string LineNotPending = "line_not_pending";

    /// <summary>The issue code of a named pending line that nothing blocks now (it waits for its group).</summary>
    public const string LineNotBlocked = "line_not_blocked";

    /// <summary>An apply-time refusal: a Cari with this tax number appeared after the plan, so a new card is not opened.</summary>
    public const string TaxIdentityRegistered = "tax_identity_registered";

    /// <summary>An apply-time refusal: this company has an account for the planned party since the plan.</summary>
    public const string AccountExists = "account_exists";

    // Line warnings (never block; the reviewer sees them).
    public const string LegalNameDiffers = "legal_name_differs";
    public const string PartyKindDiffers = "party_kind_differs";
    public const string TaxOfficeDiffers = "tax_office_differs";
    public const string SimilarLegalName = "similar_legal_name";
    public const string ForeignIdentityDuplicate = "foreign_identity_duplicate";

    /// <summary>KIM-D81: a placeholder foreign number counts as blank; the Cari is created with its country alone.</summary>
    public const string ForeignTaxNumberPlaceholderIgnored = "foreign_tax_number_placeholder_ignored";
    public const string IntegrationCodeNotKept = "integration_code_not_kept";
    public const string ContactNotApplied = "contact_not_applied";
    public const string RolesAdded = "roles_added";
}

/// <summary>Planned actions of a tax number group (KIM-D61).</summary>
public static class CounterpartyOpeningBatchActionsV1
{
    /// <summary>A new Cari card and this company's account.</summary>
    public const string Create = "Create";

    /// <summary>An existing card (same tax number) gets this company's account.</summary>
    public const string Link = "Link";

    /// <summary>The card already has this company's account: the source records and integration code map to it.</summary>
    public const string Map = "Map";
}

/// <summary>Batch statuses as the API names them.</summary>
public static class CounterpartyOpeningBatchStatusesV1
{
    public const string Submitted = "Submitted";
    public const string Approved = "Approved";
    public const string Rejected = "Rejected";
}

/// <summary>Line states in the reviewer's list.</summary>
public static class CounterpartyOpeningBatchLineStatesV1
{
    public const string Pending = "Pending";
    public const string Applied = "Applied";
    public const string Excluded = "Excluded";
}

/// <summary>One refused cell of the file: its line (1 = header), column and reason code.</summary>
public sealed record CounterpartyOpeningBatchIssueV1(int LineNumber, string Field, string Code);

/// <summary>
/// One warning of the file: its line, column, code and, where an existing card is involved, that card's code (shown only
/// when the reader may see the card).
/// </summary>
public sealed record CounterpartyOpeningBatchWarningV1(int LineNumber, string Field, string Code, string? PartyCode);

/// <summary>What the file would record; no write happens while any issue remains.</summary>
public sealed record CounterpartyOpeningBatchPreviewV1(string FileName, string ContentSha256, int LineCount, int GroupCount,
    int CreateCount, int LinkCount, int MapCount, IReadOnlyList<CounterpartyOpeningBatchIssueV1> Issues,
    IReadOnlyList<CounterpartyOpeningBatchWarningV1> Warnings);

/// <summary>
/// A stored batch as read back. <paramref name="AppliedLines"/> counts the lines whose source record is mapped (derived,
/// never stored); <paramref name="ExcludedLines"/> counts lines an approver excluded with a reason; the application is
/// complete when both together reach <paramref name="LineCount"/>.
/// </summary>
public sealed record CounterpartyOpeningBatchViewV1(Guid BatchId, string Status, string FileName, string ContentSha256,
    int LineCount, int GroupCount, int CreateCount, int LinkCount, int MapCount, int WarningCount, string SubmittedBy,
    DateTimeOffset SubmittedAtUtc, string? DecidedBy, DateTimeOffset? DecidedAtUtc, string? DecisionReason, long Version,
    int AppliedLines, int ExcludedLines, string? ApplyFailureCode);

/// <summary>A stored line as the reviewer sees it: what the approval does with it and its warnings.</summary>
public sealed record CounterpartyOpeningBatchLineV1(int LineNumber, string SourceSystem, string SourceId,
    string? IntegrationCode, string PartyKind, string LegalName, string? TaxIdentityNumber, string? ForeignCountryCode,
    IReadOnlyList<string> Roles, string Action, string? PartyCode, string State, IReadOnlyList<string> Warnings);

/// <summary>A page of stored lines in line order.</summary>
public sealed record CounterpartyOpeningBatchLinesV1(Guid BatchId, long Version, int Total, int Offset,
    IReadOnlyList<CounterpartyOpeningBatchLineV1> Items);

/// <summary>The approver's queue: batches waiting for a decision and approved ones not complete, newest first.</summary>
public sealed record CounterpartyOpeningBatchQueueV1(IReadOnlyList<CounterpartyOpeningBatchViewV1> Items)
{
    public const int MaximumItems = 50;
}

/// <summary>
/// What blocks a pending line now; an empty list means it waits for its group or a passing condition. YOL-D55: the
/// conflicting Cari card, when the reader may see it, for <c>tax_identity_registered</c> and <c>account_exists</c> (the card
/// now carrying the tax number), <c>integration_code_taken</c> (the card whose account in this company holds the code) and
/// <c>source_already_loaded</c> (the card the source record is recorded on); both null otherwise (another batch's line holds
/// it, or the card is not visible).
/// </summary>
public sealed record CounterpartyOpeningBatchLineBlockV1(string Field, string Code, Guid? ConflictPartyId, string? ConflictPartyCode);

/// <summary>A pending line of an approved, incomplete batch with what blocks it now.</summary>
public sealed record CounterpartyOpeningBatchPendingLineV1(int LineNumber, string SourceSystem, string SourceId,
    string LegalName, string? TaxIdentityNumber, string Action, IReadOnlyList<CounterpartyOpeningBatchLineBlockV1> Blocks);

/// <summary>The pending lines of an approved, incomplete batch, re-checked now, at the batch version read.</summary>
public sealed record CounterpartyOpeningBatchPendingLinesV1(Guid BatchId, long Version,
    IReadOnlyList<CounterpartyOpeningBatchPendingLineV1> Items);

/// <summary>The Cari opening file to preview: its name and bytes (base64 in JSON).</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PreviewCounterpartyOpeningBatchV1(
    [property: JsonRequired] string FileName,
    [property: JsonRequired] byte[] Content);

/// <summary>The same file to submit, bound to the content hash its preview showed.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SubmitCounterpartyOpeningBatchV1(
    [property: JsonRequired] string FileName,
    [property: JsonRequired] byte[] Content,
    [property: JsonRequired] string ExpectedContentSha256);

/// <summary>The approver's decision on the whole batch, bound to the version and content hash it saw.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record DecideCounterpartyOpeningBatchV1(
    [property: JsonRequired] bool Approve,
    [property: JsonRequired] long ExpectedVersion,
    [property: JsonRequired] string ContentSha256,
    string? Reason);

/// <summary>
/// YOL-D55/YOL-D61: an approver (never the submitter) excludes pending lines of an approved, incomplete batch with a
/// reason at the version and hash shown; the excluded lines release their source records and the rest is applied.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ExcludeCounterpartyOpeningBatchLinesV1(
    [property: JsonRequired] long ExpectedVersion,
    [property: JsonRequired] string ContentSha256,
    [property: JsonRequired] IReadOnlyList<int> LineNumbers,
    [property: JsonRequired] string Reason);

/// <summary>
/// The decision's answer: the batch and how many of its lines are applied after it, of the lines to apply (the file's
/// lines less the excluded ones). A large batch applies <see cref="CounterpartyOpeningBatchFormatV1.MaximumGroupsPerApply"/>
/// groups per call and stays incomplete until continued.
/// </summary>
public sealed record CounterpartyOpeningBatchDecisionResultV1(CounterpartyOpeningBatchViewV1 Batch, int AppliedLines,
    int TotalLines);

/// <summary>A decision answer with the replay facts the route turns into <c>Idempotency-Replayed</c> headers.</summary>
public sealed record CounterpartyOpeningBatchDecisionOutcomeV1(CounterpartyOpeningBatchDecisionResultV1 Result, bool Replayed,
    string? OriginalCorrelationId);

/// <summary>A submit answer with the replay facts the route turns into a 200 with <c>Idempotency-Replayed</c> headers.</summary>
public sealed record CounterpartyOpeningBatchSubmitResultV1(CounterpartyOpeningBatchViewV1 View, bool Replayed,
    string? OriginalCorrelationId);

/// <summary>A refusal of the opening batch command with its HTTP status, stable code and per-line issues.</summary>
public sealed class CounterpartyOpeningBatchException(int status, string code,
    IReadOnlyList<CounterpartyOpeningBatchIssueV1>? issues = null, Exception? innerException = null)
    : Exception(code, innerException)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
    public IReadOnlyList<CounterpartyOpeningBatchIssueV1> Issues { get; } = issues ?? [];
}

/// <summary>The closed problem codes of the opening batch routes, per HTTP status (the OpenAPI lists exactly these).</summary>
public static class CounterpartyOpeningBatchHttpCodesV1
{
    public static IReadOnlyList<string> Status400Codes { get; } =
    [
        CounterpartyOpeningBatchCodesV1.Empty, CounterpartyOpeningBatchCodesV1.FileInvalid,
        CounterpartyOpeningBatchCodesV1.HeaderInvalid, CounterpartyOpeningBatchCodesV1.LinesRequired,
        CounterpartyOpeningBatchCodesV1.PageInvalid, CounterpartyOpeningBatchCodesV1.ReasonRequired,
        CounterpartyOpeningBatchCodesV1.TooLarge,
    ];

    public static IReadOnlyList<string> Status404Codes { get; } = [CounterpartyOpeningBatchCodesV1.NotFound];

    public static IReadOnlyList<string> Status409Codes { get; } =
    [
        CounterpartyOpeningBatchCodesV1.AlreadyDecided, CounterpartyOpeningBatchCodesV1.ApplyRefused,
        CounterpartyOpeningBatchCodesV1.HashMismatch, CounterpartyOpeningBatchCodesV1.IdempotencyConflict,
        CounterpartyOpeningBatchCodesV1.NotIncomplete, CounterpartyOpeningBatchCodesV1.SelfDecision,
        CounterpartyOpeningBatchCodesV1.SourceAlreadyLoaded, CounterpartyOpeningBatchCodesV1.Stale,
        CounterpartyOpeningBatchCodesV1.VersionConflict,
    ];

    public static IReadOnlyList<string> Status422Codes { get; } =
        [CounterpartyOpeningBatchCodesV1.HasIssues, CounterpartyOpeningBatchCodesV1.LinesInvalid];

    public static IReadOnlyList<string> Status503Codes { get; } = [CounterpartyOpeningBatchCodesV1.PermissionUnregistered];
}

/// <summary>
/// P2-c: the Cari opening batch owner's commands and reads as the routes call them. Preview, submit and the preparer's
/// reads measure <c>counterparty.parties.create</c> with <c>counterparty.parties.read</c>; the queue, the review reads,
/// the decision, the pending-line read and the exclusion measure <c>counterparty.opening-batches.approve</c> with
/// <c>counterparty.parties.read</c>.
/// </summary>
public interface ICounterpartyOpeningBatchServiceV1
{
    Task<CounterpartyOpeningBatchPreviewV1> PreviewAsync(string fileName, byte[] content, CancellationToken cancellationToken);

    Task<CounterpartyOpeningBatchSubmitResultV1> SubmitAsync(string fileName, byte[] content, string expectedContentSha256,
        CounterpartyCommandMetadata metadata, CancellationToken cancellationToken);

    Task<CounterpartyOpeningBatchDecisionOutcomeV1> DecideAsync(Guid batchId, DecideCounterpartyOpeningBatchV1 request,
        CounterpartyCommandMetadata metadata, CancellationToken cancellationToken);

    Task<CounterpartyOpeningBatchViewV1> ReadAsync(Guid batchId, bool forDecision, CancellationToken cancellationToken);

    Task<CounterpartyOpeningBatchLinesV1> ReadLinesAsync(Guid batchId, bool forDecision, int offset, int limit,
        CancellationToken cancellationToken);

    Task<CounterpartyOpeningBatchQueueV1> ListForDecisionAsync(CancellationToken cancellationToken);

    Task<CounterpartyOpeningBatchPendingLinesV1> ReadPendingLinesAsync(Guid batchId, CancellationToken cancellationToken);

    Task<CounterpartyOpeningBatchDecisionOutcomeV1> ExcludeLinesAsync(Guid batchId, ExcludeCounterpartyOpeningBatchLinesV1 request,
        CounterpartyCommandMetadata metadata, CancellationToken cancellationToken);
}
