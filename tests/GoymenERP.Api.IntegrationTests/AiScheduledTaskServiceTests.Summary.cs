using GoymenERP.Modules.AiKnowledge.Domain;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class AiScheduledTaskServiceTests
{
    [Fact]
    public async Task Distinct_summary_effect_records_one_native_run_and_revalidates_retained_result_without_recomposing()
    {
        var f = new Fixture(); var summary = new SummaryPort(); f.Summary = summary;
        var id = Guid.NewGuid();
        await f.Service.CreateAsync(id, Definition with { Effect = AiScheduledTaskEffectV1.ProduceSummaryDraftOrNotification }, Meta("create-summary"));
        var first = await f.Service.RunCurrentAsync(id, new(1, At, "settings-1"), Meta("summarize"));
        Assert.Equal("summarized", first.Run!.Outcome);
        Assert.True(first.Run.Summary!.IsBoundTo(first.Run));
        Assert.Equal(1, summary.Composes);
        Assert.Equal(0, f.Ports.Reads); // Effect2 is not reported as the old metadata-only read.
        var replay = await f.Service.RunCurrentAsync(id, new(1, At, "settings-1"), Meta("summarize"));
        Assert.True(replay.IsReplay);
        Assert.Equal(1, summary.Composes);
        Assert.Equal(first.Run, await f.Service.ReadOwnLatestSummaryAsync(id));
        summary.Valid = false;
        Assert.Null(await f.Service.ReadOwnLatestSummaryAsync(id));
        Assert.Equal(503, (await Assert.ThrowsAsync<AiScheduledTaskException>(() =>
            f.Service.RunCurrentAsync(id, new(1, At, "settings-1"), Meta("summarize")))).Status);
        Assert.Equal(1, summary.Composes);
    }

    [Fact]
    public async Task Unknown_summary_is_not_a_completed_run_and_late_owner_revocation_stops_instead_of_releasing_text()
    {
        var f = new Fixture(); var summary = new SummaryPort { Missing = true }; f.Summary = summary;
        var id = Guid.NewGuid();
        await f.Service.CreateAsync(id, Definition with { Effect = AiScheduledTaskEffectV1.ProduceSummaryDraftOrNotification }, Meta("create-summary"));
        Assert.Equal(503, (await Assert.ThrowsAsync<AiScheduledTaskException>(() =>
            f.Service.RunCurrentAsync(id, new(1, At, "settings-1"), Meta("summarize")))).Status);
        Assert.Null(f.Store.StoredRun);
        Assert.Equal(new[] { "created" }, f.Store.Events);
        summary.Missing = false;
        summary.AfterCompose = () => f.Ports.Allowed = false;
        var stopped = await f.Service.RunCurrentAsync(id, new(1, At, "settings-1"), Meta("summarize"));
        Assert.Equal(403, stopped.Status);
        Assert.Null(stopped.Run);
        Assert.Null(f.Store.StoredRun);
        Assert.Equal(AiScheduledTaskStateV1.StoppedForAuthority, f.Store.StoredTask!.State);
    }

    private sealed class SummaryPort : IAiScheduledTaskSummaryComposerV1
    {
        internal int Composes; internal bool Valid = true, Missing; internal Action? AfterCompose;
        public async Task<AiScheduledTaskSummaryV1?> ComposeAsync(AiScheduledTaskSummaryRequestV1 request,
            Func<CancellationToken, Task> fence, CancellationToken token = default)
        {
            await fence(token); Composes++; AfterCompose?.Invoke(); await fence(token);
            return Missing ? null : new("SENTETIK kaynaklı özet [1]", new string('a', 64),
                new("work.scheduled-morning-summary", "v1", "work.digest", Guid.Parse("7211a1a1-1111-4111-8111-000000000001"),
                    "Sabah iş özeti", new string('a', 64), request.SlotUtc), "ai.gateway-policy:1");
        }
        public async Task<bool> ValidateAsync(AiScheduledTaskSummaryRequestV1 request, AiScheduledTaskSummaryV1 summary,
            Func<CancellationToken, Task> fence, CancellationToken token = default)
        { await fence(token); return Valid; }
    }
}
