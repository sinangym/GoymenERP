using System.Text.Json;
using GoymenERP.Api.Ai.ScheduledTasks;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.Modules.AiKnowledge.Domain;
using GoymenERP.Modules.Work.Domain;

namespace GoymenERP.Api.IntegrationTests;

public sealed class AiScheduledTaskStoppedNotificationConsumerTests
{
    [Fact]
    public async Task Native_stop_routes_only_the_immutable_owner_without_task_assignment_or_ERP_payload()
    {
        var delivery = new Delivery(); var message = Envelope();
        await new AiScheduledTaskStoppedNotificationConsumerV1(delivery).HandleAsync(message, default);
        var result = Assert.Single(delivery.Commands);
        var payload = JsonSerializer.Deserialize<AiScheduledTaskStoppedPayloadV1>(message.PayloadJson, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.Equal(WorkNotificationKindV1.AiScheduledTaskStopped, result.Kind);
        Assert.Equal(payload.OwnerUserId, result.ScheduledTaskOwnerUserId); Assert.Equal(payload.TaskId, result.SourceEntityId);
        Assert.Equal("2", result.SourceVersion); Assert.Empty(result.Targets); Assert.Null(result.PreparedByUserId);
        Assert.Null(result.PurchaseTarget); Assert.Null(result.CostKind);
        Assert.Equal(WorkInboxNotificationClassV1.Digest, WorkInboxNotificationClassesV1.Of(WorkInboxNotificationKindV1.AiScheduledTaskStopped));
    }

    [Fact]
    public async Task Unknown_company_missing_owner_or_changed_contract_cannot_be_routed_to_any_recipient()
    {
        var delivery = new Delivery(); var consumer = new AiScheduledTaskStoppedNotificationConsumerV1(delivery); var message = Envelope();
        var owner = JsonSerializer.Deserialize<AiScheduledTaskStoppedPayloadV1>(message.PayloadJson, new JsonSerializerOptions(JsonSerializerDefaults.Web))!.OwnerUserId.ToString();
        foreach (var bad in new[] { message with { CompanyId = Guid.NewGuid() }, message with { SourceName = "foreign" },
            message with { Version = 2 }, message with { OccurredAtUtc = message.OccurredAtUtc.AddSeconds(1) },
            message with { PayloadJson = message.PayloadJson.Replace(owner, Guid.Empty.ToString()) },
            message with { PayloadJson = message.PayloadJson[..^1] + ",\"ownerUserId\":\"" + Guid.NewGuid() + "\"}" },
            message with { PayloadJson = message.PayloadJson.Replace("\"taskVersion\":2", "\"taskVersion\":1") },
            message with { PayloadJson = message.PayloadJson.Replace("\"ownerUserId\":", "\"unknown\":") },
            message with { PayloadJson = "{}" } })
            Assert.Equal("notification_scheduled_stop_invalid", (await Assert.ThrowsAsync<OutboxPermanentFailureException>(() => consumer.HandleAsync(bad, default))).Code);
        Assert.Empty(delivery.Commands);
    }
    internal static WorkInboxEventV1 Envelope()
    {
        var at = DateTimeOffset.Parse("2026-11-28T09:00:00Z");
        var payload = new AiScheduledTaskStoppedPayloadV1(TestCompanyIds.CompanyA, Guid.NewGuid(), 2, Guid.NewGuid(),
            AiScheduledTaskStoppedEventV1.ReasonCode, AiScheduledTaskStoppedEventV1.ReasonText, at);
        return new(AiScheduledTaskStoppedEventV1.SourceName, Guid.NewGuid(), payload.CompanyId, AiScheduledTaskStoppedEventV1.EventType,
            1, JsonSerializer.Serialize(payload, new JsonSerializerOptions(JsonSerializerDefaults.Web)), at, "SENTETIK-stopped-task", null);
    }
    private sealed class Delivery : IWorkNotificationDeliveryV1
    {
        internal readonly List<DeliverWorkNotificationV1> Commands = [];
        public Task DeliverAsync(DeliverWorkNotificationV1 command, CancellationToken token = default)
        { Commands.Add(command); return Task.CompletedTask; }
    }
}
