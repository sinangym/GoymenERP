using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.AiKnowledge.Domain;
using GoymenERP.Modules.AiKnowledge.Infrastructure.Persistence;
using GoymenERP.Modules.AiKnowledge.Infrastructure.ScheduledTasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace GoymenERP.Api.IntegrationTests;

public sealed class AiScheduledTaskStoppedOutboxSourceTests
{
    [Fact]
    public void Native_event_outbox_position_is_a_database_generated_concurrency_token_with_company_index()
    {
        var company = new CompanyContext(); company.Set(TestCompanyIds.CompanyA);
        using var database = new AiKnowledgeDbContext(new DbContextOptionsBuilder<AiKnowledgeDbContext>()
            .UseSqlServer("Server=unused;Database=unused;Integrated Security=True;TrustServerCertificate=True").Options, company);
        var row = database.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(AiScheduledTaskEventRow))!;
        var position = row.FindProperty(nameof(AiScheduledTaskEventRow.OutboxPosition))!;
        Assert.True(position.IsConcurrencyToken); Assert.Equal(ValueGenerated.OnAddOrUpdate, position.ValueGenerated);
        Assert.Equal(typeof(ulong), position.ClrType); Assert.Equal("rowversion", position.GetColumnType());
        Assert.Contains(row.GetIndexes(), index => index.Properties.Select(x => x.Name).SequenceEqual(new[] { "CompanyId", "OutboxPosition" }));
    }

    [Theory]
    [InlineData("missing-owner")] [InlineData("foreign-owner")] [InlineData("missing-owner-id")]
    [InlineData("future-version")] [InlineData("other-event")] [InlineData("no-position")]
    public void Missing_or_wrong_native_owner_evidence_cannot_become_a_dispatchable_notice(string fault)
    {
        var owner = Owner(); var row = Event(owner);
        if (fault == "foreign-owner") owner.CompanyId = TestCompanyIds.CompanyB;
        if (fault == "missing-owner-id") owner.OwnerActorId = Guid.Empty.ToString();
        if (fault == "future-version") row.Version = 3;
        if (fault == "other-event") row.Kind = "read";
        if (fault == "no-position") row.OutboxPosition = 0;
        Assert.Throws<InvalidOperationException>(() => AiScheduledTaskStoppedOutboxSourceV1.ToEvent(row, fault == "missing-owner" ? null : owner));
    }

    [Fact]
    public void Old_stop_keeps_its_event_identity_when_task_has_later_been_resumed_without_resurrecting_any_state()
    {
        var owner = Owner(); var row = Event(owner); owner.State = (int)AiScheduledTaskStateV1.Active; owner.Version = 3;
        var first = AiScheduledTaskStoppedOutboxSourceV1.ToEvent(row, owner);
        Assert.Equal(first, AiScheduledTaskStoppedOutboxSourceV1.ToEvent(row, owner));
        Assert.Equal(row.EventId, first.EventId); Assert.Equal("00000000000000000007", first.Position);
        Assert.Equal(AiScheduledTaskStoppedEventV1.EventType, first.EventType);
        Assert.Equal((int)AiScheduledTaskStateV1.Active, owner.State); Assert.Equal(3, owner.Version);
    }
    private static AiScheduledTaskRow Owner() => new() { CompanyId = TestCompanyIds.CompanyA, TaskId = Guid.NewGuid(),
        OwnerActorId = Guid.NewGuid().ToString("D"), Version = 2, Purpose = AiScheduledTaskPurposesV1.MorningSummary,
        Effect = (int)AiScheduledTaskEffectV1.Read, State = (int)AiScheduledTaskStateV1.StoppedForAuthority };
    private static AiScheduledTaskEventRow Event(AiScheduledTaskRow owner) => new() { CompanyId = owner.CompanyId, TaskId = owner.TaskId,
        EventId = Guid.NewGuid(), Version = 2, Kind = "stopped-authority", ActorId = AiScheduledTaskSystemExecutionV1.ActorId,
        CorrelationId = "SENTETIK-source", RecordedAtUtc = DateTimeOffset.Parse("2026-11-28T09:00:00Z"), OutboxPosition = 7 };
}
