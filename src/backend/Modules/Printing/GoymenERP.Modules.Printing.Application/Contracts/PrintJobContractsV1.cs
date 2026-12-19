using System.Text.Json.Serialization;
using GoymenERP.Modules.Printing.Domain;

namespace GoymenERP.Modules.Printing.Application.Contracts;

/// <summary>One print job as the queue and the history screen show it. Every row belongs to one company.</summary>
public sealed record PrintJobViewV1(
    Guid Id,
    Guid CompanyId,
    [property: JsonConverter(typeof(JsonStringEnumConverter<PrintJobStatus>))] PrintJobStatus Status,
    [property: JsonConverter(typeof(JsonStringEnumConverter<PrintJobOrigin>))] PrintJobOrigin Origin,
    string Trigger,
    string SourceKind,
    Guid SourceId,
    Guid DocumentId,
    string DocumentVersion,
    string? PrinterKey,
    int AttemptCount,
    bool DispatchPending,
    string? FailureCode,
    Guid? ReprintOfJobId,
    string? ReprintReason,
    string RequestedBy,
    DateTimeOffset QueuedAtUtc,
    DateTimeOffset? SentAtUtc,
    DateTimeOffset? PrintedAtUtc,
    DateTimeOffset? FailedAtUtc,
    DateTimeOffset? CancelledAtUtc,
    string Version);

/// <summary>One append-only history step.</summary>
public sealed record PrintJobEventViewV1(
    int Sequence,
    [property: JsonConverter(typeof(JsonStringEnumConverter<PrintJobEventKind>))] PrintJobEventKind Kind,
    [property: JsonConverter(typeof(JsonStringEnumConverter<PrintJobStatus>))] PrintJobStatus StatusAfter,
    string ActorType,
    string ActorId,
    DateTimeOffset AtUtc,
    string? Detail);

public sealed record PrintJobDetailV1(PrintJobViewV1 Job, IReadOnlyList<PrintJobEventViewV1> History);

public sealed record PrintJobPageV1(Guid CompanyId, IReadOnlyList<PrintJobViewV1> Items, string? NextCursor);

public sealed record RetryPrintJobRequestV1(Guid JobId, string ExpectedVersion);

/// <summary>A reprint names the job it repeats, its current version and why (required).</summary>
public sealed record ReprintPrintJobRequestV1(Guid JobId, string ExpectedVersion, string Reason);

/// <summary>
/// R8 (5) "Belgeyi bas": the first print of an original document version that was linked and verified after its record's
/// submission. Names the record it belongs to (an allowed Finance record kind), the vault document and version, and why.
/// </summary>
public sealed record ManualFirstPrintRequestV1(string SourceKind, Guid SourceId, Guid DocumentId, string DocumentVersion,
    string Reason);

/// <summary>What was seen at the printer for a sent job: printed, or not printed.</summary>
public sealed record RecordPhysicalOutcomeRequestV1(Guid JobId, string ExpectedVersion, bool Printed);

public sealed record PrintCommandMetadataV1(string IdempotencyKey, string CorrelationId, string? CausationId);

public enum PrintCommandOutcomeV1
{
    Succeeded = 1,
    Denied = 2,
    NotFound = 3,
    ValidationFailed = 4,
    VersionConflict = 5,
    IdempotencyConflict = 6,
    Unavailable = 7,
}

/// <summary>A command's answer: the outcome, the job after it (when there is one), whether it is a replay, and a code.</summary>
public sealed record PrintCommandResultV1(
    [property: JsonConverter(typeof(JsonStringEnumConverter<PrintCommandOutcomeV1>))] PrintCommandOutcomeV1 Outcome,
    PrintJobViewV1? Job,
    bool IsReplay,
    string OriginalCorrelationId,
    string? Code);

public enum PrintReadOutcomeV1
{
    Found = 1,
    Denied = 2,
    NotFound = 3,
    Unavailable = 4,
}

public sealed record PrintReadResultV1<T>(PrintReadOutcomeV1 Outcome, T? Resource)
    where T : class;

/// <summary>Stable refusal codes of the print commands.</summary>
public static class PrintCommandCodesV1
{
    public const string IdempotencyKeyInvalid = "idempotency_key_invalid";
    public const string RequestInvalid = "print_request_invalid";
    public const string ReasonRequired = "print_reprint_reason_required";
    public const string NotRetryable = "print_job_not_retryable";
    public const string NotSent = "print_job_not_sent";
    public const string VersionConflict = "version_conflict";
    public const string ConcurrentChange = "concurrent_change";

    /// <summary>R8 (5): a job of the same document is queued or sent without a physical outcome; resolve it first.</summary>
    public const string DocumentPending = "print_document_pending";

    /// <summary>R8 (5): the document already has a job; a further print is a reprint, not a first print.</summary>
    public const string DocumentAlreadyPrinted = "print_document_already_printed";

    /// <summary>R8 (5): the original could not be verified now (owner, company, version, scan, access).</summary>
    public const string DocumentNotVerified = "print_document_not_verified";
}

/// <summary>AG-112: the queue, the history and the human commands. Every method fences company and authority afresh.</summary>
public interface IPrintJobServiceV1
{
    Task<PrintReadResultV1<PrintJobPageV1>> ListAsync(PrintJobStatus? status, string? cursor, CancellationToken cancellationToken);

    Task<PrintReadResultV1<PrintJobDetailV1>> DetailAsync(Guid jobId, CancellationToken cancellationToken);

    Task<PrintCommandResultV1> RetryAsync(PrintCommandMetadataV1 metadata, RetryPrintJobRequestV1 request,
        CancellationToken cancellationToken);

    Task<PrintCommandResultV1> ReprintAsync(PrintCommandMetadataV1 metadata, ReprintPrintJobRequestV1 request,
        CancellationToken cancellationToken);

    Task<PrintCommandResultV1> RecordPhysicalOutcomeAsync(PrintCommandMetadataV1 metadata,
        RecordPhysicalOutcomeRequestV1 request, CancellationToken cancellationToken);

    /// <summary>R8 (5) "Belgeyi bas" (<see cref="PrintingPermissionNamesV1.DocumentsPrintFirst"/>).</summary>
    Task<PrintCommandResultV1> PrintDocumentFirstAsync(PrintCommandMetadataV1 metadata, ManualFirstPrintRequestV1 request,
        CancellationToken cancellationToken);
}

public enum PrintDocumentVerificationV1
{
    Verified = 1,
    NotFound = 2,
    Denied = 3,
    NotVerified = 4,
    Unavailable = 5,
}

/// <summary>
/// R8 (4)/(5): verifies, for the CURRENT actor and context company, that a vault document version is the current, clean,
/// downloadable original (PDF/PNG/JPEG) the actor may read. Implemented by the host over the vault's own read; the print
/// module never reads document tables.
/// </summary>
public interface IPrintDocumentVerificationPortV1
{
    Task<PrintDocumentVerificationV1> VerifyOriginalAsync(Guid documentId, string documentVersion,
        CancellationToken cancellationToken);
}

/// <summary>
/// R8 (4): the submission the automatic job belonged to is no longer current (the draft or its document changed). Only a
/// queued job whose dispatch was never claimed is stopped; claimed, sent, printed and failed jobs keep their trace.
/// </summary>
public sealed record CancelQueuedPrintRequestV1(
    Guid CompanyId,
    string SourceKind,
    Guid SourceId,
    Guid SourceEventId,
    string CorrelationId,
    string? CausationId);

public sealed record CancelQueuedPrintResultV1(int Cancelled, int KeptUncertain);

/// <summary>
/// AG-113: the automatic intake. Called only by the module's own inbox consumer, in the event's company context, as the
/// system. It writes at most one job per (company, trigger, document): a second call answers <c>AlreadyQueued</c> with
/// the existing job and changes nothing.
/// </summary>
public sealed record AutomaticPrintRequestV1(
    Guid CompanyId,
    string Trigger,
    string SourceKind,
    Guid SourceId,
    string SourceVersion,
    Guid DocumentId,
    string DocumentVersion,
    string RequestedBy,
    Guid SourceEventId,
    string CorrelationId,
    string? CausationId);

public enum AutomaticPrintIntakeOutcomeV1
{
    Queued = 1,
    AlreadyQueued = 2,

    /// <summary>R8 (5): another job of the document is open (queued or sent without outcome); no automatic job is added.</summary>
    DocumentBusy = 3,

    /// <summary>
    /// R9: the document already has a job that is not a stopped one (e.g. a completed manual first print); a late
    /// automatic event adds no job and no second physical copy.
    /// </summary>
    DocumentAlreadyPrinted = 4,
}

public sealed record AutomaticPrintIntakeResultV1(AutomaticPrintIntakeOutcomeV1 Outcome, Guid JobId);

public interface IAutomaticPrintIntakeV1
{
    Task<AutomaticPrintIntakeResultV1> EnqueueAsync(AutomaticPrintRequestV1 request, CancellationToken cancellationToken);

    /// <summary>
    /// Sends one queued, unclaimed job to the printer port once. A failure is recorded on the job (visible, retryable);
    /// nothing is thrown for a printer answer. Returns false when the job was not dispatchable (already claimed, sent…).
    /// </summary>
    Task<bool> DispatchIfQueuedAsync(Guid jobId, string actorId, string correlationId, string? causationId,
        CancellationToken cancellationToken);

    /// <summary>R8 (4): stops the record's queued, unclaimed automatic jobs. Called by the system; idempotent.</summary>
    Task<CancelQueuedPrintResultV1> CancelQueuedForSourceAsync(CancelQueuedPrintRequestV1 request,
        CancellationToken cancellationToken);
}
