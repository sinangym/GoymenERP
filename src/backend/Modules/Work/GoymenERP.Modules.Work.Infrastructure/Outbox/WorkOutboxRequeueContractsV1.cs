namespace GoymenERP.Modules.Work.Infrastructure.Outbox;

/// <summary>One delivery that ran out of attempts, or waits for its requeued attempt. The event's content is never shown.</summary>
public sealed record WorkOutboxStuckDeliveryV1(
    string SourceName,
    string ConsumerName,
    Guid MessageId,
    string EventType,
    int SchemaVersion,
    string State,
    string Version,
    DateTimeOffset FirstAttemptAtUtc,
    DateTimeOffset LastAttemptAtUtc,
    string? LastErrorCode,
    DateTimeOffset? RequeuedAtUtc);

/// <summary>An event a registered source declares and no registered consumer asks for: the dispatcher passes it by.</summary>
public sealed record WorkOutboxUnsubscribedEventV1(string SourceName, string EventType, int SchemaVersion);

public sealed record WorkOutboxStuckDeliveryPageV1(
    Guid CompanyId,
    int Total,
    int Skip,
    IReadOnlyList<WorkOutboxStuckDeliveryV1> Items,
    IReadOnlyList<WorkOutboxUnsubscribedEventV1> UnsubscribedEvents,
    string DispatcherState);

public static class WorkOutboxDispatcherStatesV1
{
    /// <summary>The setting is off.</summary>
    public const string Off = "Off";

    public const string On = "On";

    /// <summary>The setting is on, but the dispatcher did not start: an event has no registered consumer.</summary>
    public const string BlockedMissingConsumer = "BlockedMissingConsumer";
}

/// <summary><paramref name="ExpectedVersion"/> is the version the list showed (the attempts made so far).</summary>
public sealed record RequeueWorkOutboxDeliveryRequestV1(string ConsumerName, Guid MessageId, string ExpectedVersion, string Reason);

public sealed record WorkOutboxRequeueResultV1(WorkOutboxStuckDeliveryV1 Delivery, bool Replayed, string CorrelationId);

public static class WorkOutboxDeliveryStatesV1
{
    public const string Poisoned = "Poisoned";
    public const string Requeued = "Requeued";
    public const string Failing = "Failing";
    public const string Delivered = "Delivered";
}

public static class WorkOutboxRequeueLimitsV1
{
    public const int DefaultPageSize = 50;
    public const int MaximumPageSize = 200;
    public const int ReasonMaximumLength = 500;
}

public static class WorkOutboxRequeueProblemCodesV1
{
    public const string ValidationFailed = "work_outbox_validation_failed";
    public const string CommandMetadataInvalid = "work_outbox_command_metadata_invalid";
    public const string DeliveryUnknown = "work_outbox_delivery_unknown";
    public const string NotPoisoned = "work_outbox_delivery_not_poisoned";
    public const string VersionConflict = "work_outbox_version_conflict";
    public const string ConcurrentChange = "work_outbox_concurrent_change";
    public const string SameKeyPayloadMismatch = "work_outbox_same_key_payload_mismatch";
}

public sealed class WorkOutboxRequeueException(int status, string code, bool isReplay = false, string? originalCorrelationId = null)
    : Exception(code)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
    public bool IsReplay { get; } = isReplay;
    public string? OriginalCorrelationId { get; } = originalCorrelationId;
}

public interface IWorkOutboxRequeueServiceV1
{
    Task<WorkOutboxStuckDeliveryPageV1> ListAsync(int skip, int pageSize, CancellationToken cancellationToken = default);

    Task<WorkOutboxRequeueResultV1> RequeueAsync(RequeueWorkOutboxDeliveryRequestV1 request, Domain.WorkCommandMetadataV1 metadata,
        CancellationToken cancellationToken = default);
}
