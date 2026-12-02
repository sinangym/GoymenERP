namespace GoymenERP.Modules.Work.Domain;

public sealed record WorkMorningSummaryCountV1(string Kind, int Count);

/// <summary>Deterministic counts of an existing released morning digest, not a model-generated report.
/// DigestId is the existing company/recipient/slot dedup identity. No record text, money or personnel name is copied.</summary>
public sealed record WorkMorningSummaryV1(Guid CompanyId, Guid DigestId, DateTimeOffset SlotUtc,
    string ScheduleVersion, IReadOnlyList<WorkMorningSummaryCountV1> Counts);

public interface IWorkMorningSummaryReadV1
{
    /// <summary>Server company/current actor only. Null means no released digest at the current scheduled morning slot.
    /// AI-D33: implements read and deterministic generation; record change and external send have no entry point here.
    /// Unreadable, unavailable or truncated source never produces partial counts. Does not create a scheduled task.</summary>
    Task<WorkMorningSummaryV1?> ReadAsync(CancellationToken cancellationToken = default);
}

/// <summary>Optional post-digest work. Called by the existing Work cycle; no independent timer or HTTP principal.</summary>
public interface IWorkPostDigestCycleV1
{
    Task RunAsync(CancellationToken cancellationToken = default);
}

public sealed record WorkScheduledMorningReadRequestV1(Guid CompanyId, Guid OwnerUserId,
    DateTimeOffset SlotUtc, string ScheduleVersion);
public sealed record WorkScheduledMorningReceiptV1(Guid CompanyId, Guid OwnerUserId, Guid DigestId,
    DateTimeOffset SlotUtc, string ScheduleVersion);

/// <summary>System-only content-free evidence of an existing recipient digest; no counts or record contents.</summary>
public interface IWorkScheduledMorningReceiptReadV1
{
    Task<WorkScheduledMorningReceiptV1?> ReadAsync(WorkScheduledMorningReadRequestV1 request, CancellationToken token = default);
}

/// <summary>System owner checks through Identity's current target-user permission measurements, never an HTTP impersonation.</summary>
public interface IWorkScheduledReadAuthorityV1
{
    Task<WorkPersonOutcomeV1> CheckOwnerAsync(Guid companyId, Guid ownerUserId, CancellationToken token = default);
    Task<WorkRecordAccessOutcomeV1> CheckRecordAsync(Guid companyId, Guid ownerUserId, WorkRecordRefV1 record,
        CancellationToken token = default);
}

/// <summary>Actual released recipient digest counts, under current target-owner grants. No HTTP impersonation.</summary>
public interface IWorkScheduledMorningGroundingReadV1
{
    Task<WorkMorningSummaryV1?> ReadGroundingAsync(WorkScheduledMorningReadRequestV1 request, CancellationToken token = default);
}
