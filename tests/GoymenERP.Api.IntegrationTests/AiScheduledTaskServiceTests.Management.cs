using GoymenERP.BuildingBlocks.Multitenancy;
using System.Text.Json;
using GoymenERP.Modules.AiKnowledge.Domain;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class AiScheduledTaskServiceTests
{
    [Fact]
    public async Task Oversight_reads_audited_metadata_and_closes_native_other_owner_task_without_reading_summary()
    {
        var f = new Fixture(); var summary = new SummaryPort(); f.Summary = summary;
        var id = Guid.NewGuid();
        await f.Service.CreateAsync(id, Definition with { Effect = AiScheduledTaskEffectV1.ProduceSummaryDraftOrNotification }, Meta("create"));
        await f.Service.RunCurrentAsync(id, new(1, At, "settings-1"), Meta("run"));
        f.User.Actor = "SENTETIK-manager";
        var before = f.Store.Writes;
        var page = await f.Service.ReadManagementPageAsync(0, 20, Meta("metadata"));
        var item = Assert.Single(page.Items);
        Assert.Equal(id, item.Task.TaskId);
        Assert.Equal("SENTETIK-owner", item.Task.OwnerActorId);
        Assert.Equal(At, item.LastRunSlotUtc);
        Assert.Equal(f.Store.StoredRun!.RecordedAtUtc, item.LastRunAtUtc);
        Assert.Null(item.StopReason);
        Assert.Equal(before + 1, f.Store.Writes);
        Assert.Equal("viewed", f.Store.Events.Last());
        var json = JsonSerializer.Serialize(page);
        Assert.DoesNotContain("SENTETIK kaynaklı", json, StringComparison.Ordinal);
        Assert.DoesNotContain("SourceSha256", json, StringComparison.Ordinal);
        Assert.Equal(1, summary.Composes);
        Assert.Equal(403, (await Assert.ThrowsAsync<AiScheduledTaskException>(() => f.Service.ReadOwnLatestSummaryAsync(id))).Status);
        var closed = await f.Service.CloseForManagerAsync(id, "SENTETIK-owner", item.Task.Version, Meta("close"));
        Assert.Equal(AiScheduledTaskStateV1.Closed, closed.Task!.State);
        Assert.Null(closed.Run);
        Assert.Equal("SENTETIK-manager", f.Store.Commands.Last().ActorId);
        Assert.Equal(1, summary.Composes);
    }

    [Theory]
    [InlineData("actor")]
    [InlineData("company")]
    [InlineData("permission")]
    public async Task Oversight_discovery_scope_loss_never_releases_another_owner_page(string fault)
    {
        var f = new Fixture(); var id = Guid.NewGuid();
        await f.Service.CreateAsync(id, Definition, Meta("create"));
        f.User.Actor = "SENTETIK-manager";
        var beforeWrites = f.Store.Writes;
        var beforeCommands = f.Store.Commands.Count;
        f.Store.AfterPage = () =>
        {
            if (fault == "actor") f.User.Actor = "SENTETIK-other";
            if (fault == "company") f.Company.Set(TestCompanyIds.CompanyB);
            if (fault == "permission") f.Ports.Allowed = false;
        };
        Assert.Equal(403, (await Assert.ThrowsAsync<AiScheduledTaskException>(() =>
            f.Service.ReadManagementPageAsync(0, 20, Meta("metadata")))).Status);
        Assert.DoesNotContain("viewed", f.Store.Events);
        Assert.Equal(beforeWrites, f.Store.Writes);
        Assert.Equal(beforeCommands, f.Store.Commands.Count);
        Assert.Equal("SENTETIK-owner", f.Store.StoredTask!.OwnerActorId);
        Assert.Equal(0, f.Ports.Reads);
    }
}
