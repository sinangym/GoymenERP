using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.Modules.AiKnowledge.Domain;
using GoymenERP.Modules.Work.Domain;

namespace GoymenERP.Api.Ai.ScheduledTasks;

/// <summary>Routes one existing immutable owner event through Work's native notification inbox/dedup.</summary>
internal sealed class AiScheduledTaskStoppedNotificationConsumerV1(IWorkNotificationDeliveryV1 delivery) : IWorkInboxConsumerV1
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    { PropertyNameCaseInsensitive = false, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };
    private static readonly string[] Fields = ["companyId", "taskId", "taskVersion", "ownerUserId", "reasonCode", "reasonText", "stoppedAtUtc"];
    public async Task HandleAsync(WorkInboxEventV1 message, CancellationToken token)
    {
        AiScheduledTaskStoppedPayloadV1 value;
        try
        {
            using var json = JsonDocument.Parse(message.PayloadJson);
            if (json.RootElement.ValueKind != JsonValueKind.Object) throw new JsonException();
            var fields = json.RootElement.EnumerateObject().Select(x => x.Name).ToArray();
            if (fields.Length != Fields.Length || !fields.ToHashSet(StringComparer.Ordinal).SetEquals(Fields)) throw new JsonException();
            value = JsonSerializer.Deserialize<AiScheduledTaskStoppedPayloadV1>(message.PayloadJson, Json) ?? throw new JsonException();
            if (message.SourceName != AiScheduledTaskStoppedEventV1.SourceName || message.EventType != AiScheduledTaskStoppedEventV1.EventType
                || message.Version != 1 || message.CompanyId == Guid.Empty || message.EventId == Guid.Empty || value.CompanyId != message.CompanyId
                || value.TaskId == Guid.Empty || value.TaskVersion < 2 || value.OwnerUserId == Guid.Empty
                || value.ReasonCode != AiScheduledTaskStoppedEventV1.ReasonCode || value.ReasonText != AiScheduledTaskStoppedEventV1.ReasonText
                || value.StoppedAtUtc == default || value.StoppedAtUtc.Offset != TimeSpan.Zero || value.StoppedAtUtc != message.OccurredAtUtc
                || string.IsNullOrWhiteSpace(message.CorrelationId) || message.CorrelationId.Length > 128 || message.CausationId?.Length > 128) throw new JsonException();
        }
        catch (Exception failure) when (failure is JsonException or ArgumentException)
        { throw new OutboxPermanentFailureException("notification_scheduled_stop_invalid", "Scheduled-task stop evidence is invalid."); }
        await delivery.DeliverAsync(new(message.CompanyId, message.SourceName, message.EventId, message.EventType, message.Version,
            message.PayloadJson, WorkNotificationKindV1.AiScheduledTaskStopped, value.TaskId,
            value.TaskVersion.ToString(CultureInfo.InvariantCulture), value.ReasonCode, value.ReasonText, value.StoppedAtUtc,
            message.CorrelationId, message.CausationId, [], ScheduledTaskOwnerUserId: value.OwnerUserId), token);
    }
}
