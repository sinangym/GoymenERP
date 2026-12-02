using GoymenERP.Api.Ai.ScheduledTasks;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.AiKnowledge.Domain;
using GoymenERP.Modules.AiKnowledge.Infrastructure.Persistence;
using GoymenERP.Modules.AiKnowledge.Infrastructure.ScheduledTasks;
using GoymenERP.Modules.Work.Domain;
using GoymenERP.Modules.Work.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class AiKnowledgeSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Persisted_native_stop_outbox_survives_restart_and_Work_delivers_one_owner_notice_on_replay()
    {
        await WithDatabaseAsync(async connection =>
        {
            await using var workProvider = WorkOutboxDispatchSqlServerRelationalAcceptanceTests.NotificationServices(connection);
            await using var scope = workProvider.CreateAsyncScope(); scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(TestCompanyIds.CompanyA);
            var work = scope.ServiceProvider.GetRequiredService<WorkDbContext>(); await work.Database.MigrateAsync();
            var aiDown = Assert.IsType<SqlOperation>(new GoymenERP.Modules.AiKnowledge.Infrastructure.Persistence.Migrations.AddAiScheduledTaskStopOutboxPosition().DownOperations[0]).Sql;
            var workDown = Assert.IsType<SqlOperation>(new GoymenERP.Modules.Work.Infrastructure.Persistence.Migrations.AddWorkScheduledTaskStoppedNotification().DownOperations[0]).Sql;
            await ExecAsync(connection, aiDown); await ExecAsync(connection, workDown); // Empty stores allow either rollback guard.
            var ownerId = Guid.Parse(scope.ServiceProvider.GetRequiredService<ICurrentUser>().UserId!);
            var taskId = await CreateNativeStop(connection, ownerId);
            Assert.Equal(52369, (await Assert.ThrowsAsync<SqlException>(() => ExecAsync(connection, aiDown))).Number);
            await ExecAsync(connection, workDown); // A retained AI event is not itself a Work delivery.
            var company = new CompanyContext(); company.Set(TestCompanyIds.CompanyA);
            WorkOutboxEventV1 stopped;
            await using (var first = Db(connection, TestCompanyIds.CompanyA))
            {
                stopped = Assert.Single(await new AiScheduledTaskStoppedOutboxSourceV1(first, company).ReadAfterAsync(null, 20, default));
                var metadata = Assert.Single(await first.ScheduledTaskEvents.AsNoTracking().Where(x => x.Kind == "stopped-authority").ToArrayAsync());
                Assert.NotEqual(0UL, metadata.OutboxPosition);
                Assert.Equal(metadata.OutboxPosition.ToString("D20"), stopped.Position); Assert.Equal(metadata.EventId, stopped.EventId);
            }
            var consumer = new AiScheduledTaskStoppedNotificationConsumerV1(scope.ServiceProvider.GetRequiredService<IWorkNotificationDeliveryV1>());
            static WorkInboxEventV1 Envelope(WorkOutboxEventV1 e) => new(AiScheduledTaskStoppedEventV1.SourceName,
                e.EventId, e.CompanyId, e.EventType, e.Version, e.PayloadJson, e.OccurredAtUtc, e.CorrelationId, e.CausationId);
            await consumer.HandleAsync(Envelope(stopped), default); await consumer.HandleAsync(Envelope(stopped), default);
            Assert.Equal(52368, (await Assert.ThrowsAsync<SqlException>(() => ExecAsync(connection, workDown))).Number);
            await using (var restarted = Db(connection, TestCompanyIds.CompanyA))
            {
                var source = new AiScheduledTaskStoppedOutboxSourceV1(restarted, company);
                Assert.Empty(await source.ReadAfterAsync(stopped.Position, 20, default));
                var replay = Assert.Single(await source.ReadAfterAsync(null, 20, default));
                Assert.Equal(stopped, replay); await consumer.HandleAsync(Envelope(replay), default);
                var tracked = await restarted.ScheduledTaskEvents.SingleAsync(x => x.EventId == stopped.EventId);
                tracked.Kind = "read";
                await Assert.ThrowsAsync<InvalidOperationException>(() => restarted.SaveChangesAsync());
                Assert.Equal(EntityState.Modified, restarted.Entry(tracked).State);
            }
            var notice = Assert.Single(await work.InboxNotifications.AsNoTracking().ToArrayAsync());
            Assert.Equal(ownerId, notice.RecipientUserId); Assert.Equal(taskId, notice.SourceEntityId); Assert.Equal((11, 2), (notice.Kind, notice.Class));
            Assert.Null(notice.ActorUserId); Assert.Null(notice.RecordId); Assert.Null(notice.CostKind);
            Assert.Single(await work.NotificationInbox.AsNoTracking().ToArrayAsync());
            var own = Assert.Single((await scope.ServiceProvider.GetRequiredService<IWorkNotificationReadV1>().ListMineAsync(false)).Items);
            Assert.Equal("ai-scheduled-task-stopped", own.Kind); Assert.Equal(taskId, own.SourceEntityId);
            // The request company is write-once: another company is its own request context, never a mutated one.
            await using var foreign = Db(connection, TestCompanyIds.CompanyB);
            var foreignCompany = new CompanyContext(); foreignCompany.Set(TestCompanyIds.CompanyB);
            Assert.Empty(await new AiScheduledTaskStoppedOutboxSourceV1(foreign, foreignCompany).ReadAfterAsync(null, 20, default));
            Assert.Empty(await work.InboxNotifications.AsNoTracking().Where(x => x.CompanyId == TestCompanyIds.CompanyB).ToArrayAsync());
        });
    }

    [SqlServerFact]
    public async Task Scheduled_stop_cursor_does_not_skip_earlier_uncommitted_metadata_when_later_event_commits()
    {
        await WithDatabaseAsync(async connection =>
        {
            await CreateNativeStop(connection, Guid.NewGuid());
            var company = new CompanyContext(); company.Set(TestCompanyIds.CompanyA);
            await using var database = Db(connection, TestCompanyIds.CompanyA);
            var source = new AiScheduledTaskStoppedOutboxSourceV1(database, company);
            var original = Assert.Single(await source.ReadAfterAsync(null, 10, default));
            await using var lower = new SqlConnection(connection); await lower.OpenAsync();
            await using var pending = (SqlTransaction)await lower.BeginTransactionAsync();
            const string clone = "INSERT INTO [ai].[ScheduledTaskEvents] ([CompanyId],[EventId],[TaskId],[ActorId],[Kind],[Version],[CorrelationId],[RecordedAtUtc]) SELECT [CompanyId],NEWID(),[TaskId],[ActorId],[Kind],[Version],[CorrelationId],[RecordedAtUtc] FROM [ai].[ScheduledTaskEvents] WHERE [EventId]=@original";
            // Only cursor metadata is synthetic here; native task stop/owner and Work delivery are proved above.
            await using (var insert = new SqlCommand(clone, lower, pending))
            { insert.Parameters.AddWithValue("@original", original.EventId); Assert.Equal(1, await insert.ExecuteNonQueryAsync()); }
            await using (var higher = new SqlConnection(connection))
            {
                await higher.OpenAsync(); await using var insert = new SqlCommand(clone, higher);
                insert.Parameters.AddWithValue("@original", original.EventId); Assert.Equal(1, await insert.ExecuteNonQueryAsync());
            }
            Assert.Empty(await source.ReadAfterAsync(original.Position, 10, default));
            await pending.CommitAsync();
            var released = await source.ReadAfterAsync(original.Position, 10, default);
            Assert.Equal(2, released.Count); Assert.True(string.CompareOrdinal(released[0].Position, released[1].Position) < 0);
            Assert.Empty(await source.ReadAfterAsync(released[1].Position, 10, default));
        });
    }

    private static async Task<Guid> CreateNativeStop(string connection, Guid ownerId)
    {
        await using var provider = ScheduledServices(connection); var ports = new ScheduledPorts(); var id = Guid.NewGuid();
        await using var owner = new ScheduledScope(provider, connection, ports); owner.User.Actor = ownerId.ToString("D");
        await owner.Service.CreateAsync(id, ScheduledDefinition, ScheduledMeta("stop-create"));
        ports.AfterAuthority = () => false;
        var request = new AiScheduledTaskRunRequestV1(1, ScheduledAt, "settings-1");
        var stopped = await owner.Service.RunCurrentAsync(id, request, ScheduledMeta("stop-run"));
        Assert.Equal(403, stopped.Status); Assert.Equal("ai_scheduled_task_owner_authority_revoked", stopped.Code);
        Assert.True((await owner.Service.RunCurrentAsync(id, request, ScheduledMeta("stop-run"))).IsReplay);
        Assert.Empty(await owner.Database.ScheduledTaskRuns.ToArrayAsync());
        Assert.Single(await owner.Database.ScheduledTaskEvents.Where(x => x.Kind == "stopped-authority").ToArrayAsync());
        return id;
    }
}
