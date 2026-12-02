using GoymenERP.Modules.AiKnowledge.Domain;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Api.IntegrationTests;

// Real owner SQL/Audit/slot/replay; the grounded production port is controlled SENTETIK evidence.
// Separate adapter tests use the real gateway reservation/settlement and Work tests use actual digest owner rows.
public sealed partial class AiKnowledgeSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Scheduled_summary_native_result_survives_restart_and_replays_without_a_second_dispatch_or_old_grant_release()
    {
        await WithDatabaseAsync(async connection =>
        {
            await using var provider = ScheduledServices(connection);
            var production = new ScheduledSummaryPort(); var ports = new ScheduledPorts(); var id = Guid.NewGuid();
            await using (var owner = new ScheduledScope(provider, connection, ports, summaries: production))
            {
                var guard = Assert.IsType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>(
                    new GoymenERP.Modules.AiKnowledge.Infrastructure.Persistence.Migrations.AddAiScheduledGeneratedSummaryEffect().DownOperations[0]).Sql;
                await owner.Database.Database.ExecuteSqlRawAsync(guard);
                await owner.Service.CreateAsync(id, ScheduledDefinition with { Effect = AiScheduledTaskEffectV1.ProduceSummaryDraftOrNotification }, ScheduledMeta("create-summary"));
                Assert.Equal(52375, (await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(
                    () => owner.Database.Database.ExecuteSqlRawAsync(guard))).Number);
                var result = await owner.Service.RunCurrentAsync(id, new(1, ScheduledAt, "settings-1"), ScheduledMeta("produce-summary"));
                Assert.True(result.Run!.Summary!.IsBoundTo(result.Run));
                Assert.Equal(1, production.Composes);
                // Evidence reads stay untracked: the native reads below require a clean change tracker (IsCleanEntry).
                Assert.Single(await owner.Database.ScheduledTaskRuns.AsNoTracking().ToArrayAsync());
                owner.User.Actor = "SENTETIK-manager";
                var metadata = Assert.Single((await owner.Service.ReadManagementPageAsync(0, 20, ScheduledMeta("summary-metadata"))).Items);
                Assert.NotNull(metadata.LastRunAtUtc);
                Assert.Equal(await owner.Database.ScheduledTaskEvents.Where(x => x.TaskId == id && x.Kind == "summarized")
                    .Select(x => (DateTimeOffset?)x.RecordedAtUtc).SingleAsync(), metadata.LastRunAtUtc);
            }
            await using (var restarted = new ScheduledScope(provider, connection, ports, summaries: production))
            {
                var retained = await restarted.Service.ReadOwnLatestSummaryAsync(id);
                Assert.Equal("SENTETIK kaynaklı özet [1]", retained!.Summary!.Text);
                var replay = await restarted.Service.RunCurrentAsync(id, new(1, ScheduledAt, "settings-1"), ScheduledMeta("produce-summary"));
                Assert.True(replay.IsReplay);
                Assert.Equal(1, production.Composes);
                Assert.Equal(3, await restarted.Database.ScheduledTaskCommands.CountAsync());
                Assert.Single(await restarted.Database.ScheduledTaskRuns.AsNoTracking().ToArrayAsync());
                production.Valid = false;
                Assert.Null(await restarted.Service.ReadOwnLatestSummaryAsync(id));
                Assert.Equal(503, (await Assert.ThrowsAsync<AiScheduledTaskException>(() => restarted.Service.RunCurrentAsync(
                    id, new(1, ScheduledAt, "settings-1"), ScheduledMeta("produce-summary")))).Status);
                Assert.Equal(1, production.Composes);
                Assert.Single(await restarted.Database.ScheduledTaskRuns.AsNoTracking().ToArrayAsync());
            }
        });
    }

    [SqlServerFact]
    public async Task Scheduled_summary_same_slot_dual_writers_claim_native_task_before_dispatch()
    {
        await WithDatabaseAsync(async connection =>
        {
            await using var provider = ScheduledServices(connection);
            var production = new ScheduledSummaryPort { Block = true }; var id = Guid.NewGuid();
            await using (var creator = new ScheduledScope(provider, connection, new ScheduledPorts(), summaries: production))
                await creator.Service.CreateAsync(id, ScheduledDefinition with { Effect = AiScheduledTaskEffectV1.ProduceSummaryDraftOrNotification }, ScheduledMeta("create-summary"));
            await using var left = new ScheduledScope(provider, connection, new ScheduledPorts(), summaries: production);
            await using var right = new ScheduledScope(provider, connection, new ScheduledPorts(), summaries: production);
            var first = left.Service.RunCurrentAsync(id, new(1, ScheduledAt, "settings-1"), ScheduledMeta("same-slot"));
            await production.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
            var second = right.Service.RunCurrentAsync(id, new(1, ScheduledAt, "settings-1"), ScheduledMeta("same-slot"));
            production.Release.TrySetResult();
            var results = await Task.WhenAll(first, second);
            Assert.All(results, result => Assert.Equal(200, result.Status));
            Assert.Single(results, result => result.IsReplay);
            Assert.Equal(1, production.Composes);
            Assert.Single(await left.Database.ScheduledTaskRuns.ToArrayAsync());
            Assert.Equal(2, await left.Database.ScheduledTaskCommands.CountAsync());
        });
    }

    private sealed class ScheduledSummaryPort : IAiScheduledTaskSummaryComposerV1
    {
        internal int Composes; internal bool Valid = true, Block;
        internal readonly TaskCompletionSource Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<AiScheduledTaskSummaryV1?> ComposeAsync(AiScheduledTaskSummaryRequestV1 request,
            Func<CancellationToken, Task> fence, CancellationToken token = default)
        {
            await fence(token); Interlocked.Increment(ref Composes); Entered.TrySetResult();
            if (Block) await Release.Task.WaitAsync(token);
            await fence(token);
            return new("SENTETIK kaynaklı özet [1]", new string('a', 64),
                new("work.scheduled-morning-summary", "v1", "work.digest", Guid.Parse("6111a1a1-1111-4111-8111-000000000001"),
                    "Sabah iş özeti", new string('a', 64), request.SlotUtc), "ai.gateway-policy:1");
        }
        public async Task<bool> ValidateAsync(AiScheduledTaskSummaryRequestV1 request, AiScheduledTaskSummaryV1 summary,
            Func<CancellationToken, Task> fence, CancellationToken token = default)
        { await fence(token); return Valid; }
    }
}
