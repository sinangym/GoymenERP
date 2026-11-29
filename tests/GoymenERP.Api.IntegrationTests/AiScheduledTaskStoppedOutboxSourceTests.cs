using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.AiKnowledge.Domain;
using GoymenERP.Modules.AiKnowledge.Infrastructure.Persistence;
using GoymenERP.Modules.AiKnowledge.Infrastructure.ScheduledTasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using GoymenERP.Modules.AiKnowledge.Infrastructure.Persistence.Migrations;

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

    [Fact]
    public void Stop_outbox_migration_adds_only_native_cursor_metadata_and_first_locks_retained_stop_history()
    {
        var migration = new AddAiScheduledTaskStopOutboxPosition();
        Assert.Empty(migration.UpOperations.OfType<SqlOperation>());
        var column = Assert.Single(migration.UpOperations.OfType<AddColumnOperation>());
        Assert.Equal(("ai", "ScheduledTaskEvents", "OutboxPosition", "rowversion"), (column.Schema, column.Table, column.Name, column.ColumnType));
        Assert.True(column.IsRowVersion); Assert.False(column.IsNullable);
        Assert.Single(migration.UpOperations.OfType<CreateIndexOperation>());
        Assert.Empty(migration.UpOperations.OfType<DropColumnOperation>());
        Assert.Empty(migration.UpOperations.OfType<DropTableOperation>());
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql;
        Assert.Contains("[ai].[ScheduledTaskEvents]", guard, StringComparison.Ordinal);
        Assert.Contains("WITH (UPDLOCK, HOLDLOCK)", guard, StringComparison.Ordinal);
        Assert.Contains("stopped-authority", guard, StringComparison.Ordinal);
        Assert.Contains("THROW 52369", guard, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
        Assert.Equal("OutboxPosition", Assert.Single(migration.DownOperations.OfType<DropColumnOperation>()).Name);
        Assert.Single(migration.DownOperations.OfType<DropIndexOperation>());
    }

    [Theory]
    [InlineData("missing-owner")] [InlineData("foreign-owner")] [InlineData("missing-owner-id")]
    [InlineData("future-version")] [InlineData("other-event")] [InlineData("no-position")]
    [InlineData("unsupported-effect")]
    public void Missing_or_wrong_native_owner_evidence_cannot_become_a_dispatchable_notice(string fault)
    {
        var owner = Owner(); var row = Event(owner);
        if (fault == "foreign-owner") owner.CompanyId = TestCompanyIds.CompanyB;
        if (fault == "missing-owner-id") owner.OwnerActorId = Guid.Empty.ToString();
        if (fault == "future-version") row.Version = 3;
        if (fault == "other-event") row.Kind = "read";
        if (fault == "no-position") row.OutboxPosition = 0;
        if (fault == "unsupported-effect") owner.Effect = (int)AiScheduledTaskEffectV1.ChangeBusinessRecord;
        Assert.Throws<InvalidOperationException>(() => AiScheduledTaskStoppedOutboxSourceV1.ToEvent(row, fault == "missing-owner" ? null : owner));
    }

    [Theory]
    [InlineData(AiScheduledTaskEffectV1.Read)]
    [InlineData(AiScheduledTaskEffectV1.ProduceSummaryDraftOrNotification)]
    public void Old_stop_keeps_its_event_identity_when_task_has_later_been_resumed_without_resurrecting_any_state(
        AiScheduledTaskEffectV1 effect)
    {
        var owner = Owner(); owner.Effect = (int)effect;
        var row = Event(owner); owner.State = (int)AiScheduledTaskStateV1.Active; owner.Version = 3;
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
