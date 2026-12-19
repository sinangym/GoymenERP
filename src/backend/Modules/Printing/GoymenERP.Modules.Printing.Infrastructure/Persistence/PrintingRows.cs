namespace GoymenERP.Modules.Printing.Infrastructure.Persistence;

internal interface IPrintingTenantRow
{
    Guid CompanyId { get; }
}

internal sealed class OrganizationCompanyReference
{
    public Guid Id { get; set; }
}

/// <summary>
/// AG-112: one print job. The only mutable row of the schema: its status moves along
/// <c>PrintJobTransitions</c> under an expected version; it is never deleted. Its history is <see cref="PrintJobEventRow"/>.
/// </summary>
internal sealed class PrintJobRow : IPrintingTenantRow
{
    public Guid CompanyId { get; set; }

    public Guid Id { get; set; }

    /// <summary>Server-assigned, increasing list order (the queue's cursor). Not a business number.</summary>
    public long Number { get; set; }

    public long Version { get; set; }

    public int Status { get; set; }

    public int Origin { get; set; }

    public string Trigger { get; set; } = string.Empty;

    /// <summary>Automatic jobs only: SHA-256 of company + trigger + document; unique per company (one automatic job).</summary>
    public string? TriggerKey { get; set; }

    public string SourceKind { get; set; } = string.Empty;

    public Guid SourceId { get; set; }

    public string SourceVersion { get; set; } = string.Empty;

    public Guid? SourceEventId { get; set; }

    public Guid DocumentId { get; set; }

    public string DocumentVersion { get; set; } = string.Empty;

    public int ContentMode { get; set; }

    public int Copies { get; set; }

    public string? PrinterKey { get; set; }

    public int AttemptCount { get; set; }

    /// <summary>Set when a dispatch attempt claimed the job and cleared when the answer is recorded or a retry re-queues it.</summary>
    public DateTimeOffset? DispatchClaimedAtUtc { get; set; }

    public string? FailureCode { get; set; }

    public Guid? ReprintOfJobId { get; set; }

    public string? ReprintReason { get; set; }

    public string RequestedBy { get; set; } = string.Empty;

    public string RequestedByType { get; set; } = string.Empty;

    public DateTimeOffset QueuedAtUtc { get; set; }

    public DateTimeOffset? SentAtUtc { get; set; }

    public DateTimeOffset? PrintedAtUtc { get; set; }

    public DateTimeOffset? FailedAtUtc { get; set; }

    /// <summary>R8 (4): when a queued, never-dispatched job was stopped because its submission is no longer current.</summary>
    public DateTimeOffset? CancelledAtUtc { get; set; }

    public string CorrelationId { get; set; } = string.Empty;

    public string? CausationId { get; set; }
}

/// <summary>Baskı geçmişi: one append-only row per step of a job (queued, sent, printed, failed, retry, reprint).</summary>
internal sealed class PrintJobEventRow : IPrintingTenantRow
{
    public Guid CompanyId { get; set; }

    public Guid JobId { get; set; }

    public int Sequence { get; set; }

    public int Kind { get; set; }

    public int StatusAfter { get; set; }

    public string ActorType { get; set; } = string.Empty;

    public string ActorId { get; set; } = string.Empty;

    public DateTimeOffset AtUtc { get; set; }

    public string? Detail { get; set; }

    public string CorrelationId { get; set; } = string.Empty;
}

/// <summary>ADR-011 attempt of a human print command: company + command + key hash; the stored answer replays.</summary>
internal sealed class PrintCommandRow : IPrintingTenantRow
{
    public Guid CompanyId { get; set; }

    public string Command { get; set; } = string.Empty;

    public string KeyHash { get; set; } = string.Empty;

    public string ActorId { get; set; } = string.Empty;

    public string PayloadHash { get; set; } = string.Empty;

    public Guid? JobId { get; set; }

    public string ResultJson { get; set; } = string.Empty;

    public DateTimeOffset RecordedAtUtc { get; set; }
}
