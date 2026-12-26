using System.Net;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Identity.Infrastructure.Persistence;
using GoymenERP.Modules.Inventory.Application;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>Over HTTP on real SQL: a shipment SQL Server rolls back in a real lock cycle answers "retry", never a database error. SENTETIK.</summary>
public sealed partial class LogisticsInstructionSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_shipment_chosen_as_the_deadlock_victim_answers_409_without_effect_and_the_same_key_applies_once()
    {
        await using var run = await Run.StartAsync();
        var fixture = await SeedHostedShipmentAsync(run, "SYN-HTTP-VICTIM");
        var grant = await GrantRealizationAsync(run, $"SYN-HTTP-VICTIM-{Guid.NewGuid():N}");
        await using var host = HostedShipmentHost(run, fixture, new HostedAllocationReads(fixture), grant.Subject);
        using var client = HostedClientFor(host, grant.Subject, CompanyA);
        var first = CreateHostedShipmentRequest(fixture, "1", "http-victim");
        HostedShipmentRequest Again() => CreateHostedShipmentRequest(fixture, "1", "http-victim", first.ShipmentId, first.MovementId,
            correlationId: first.CorrelationId);
        var before = await HostedEffectsAsync(run, fixture, first);

        using (var refused = await SqlLockRace.AsVictimAsync(run.Factory.DatabaseConnectionString, CompanyA, fixture.LabelId,
            () => client.SendAsync(first.Message)))
        {
            var body = await refused.Content.ReadAsStringAsync();
            Assert.True(refused.StatusCode == HttpStatusCode.Conflict, body);
            Assert.Contains("concurrent_change", body, StringComparison.Ordinal);
            Assert.DoesNotContain("deadlock", body, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Equal(before, await HostedEffectsAsync(run, fixture, first));

        using (var applied = await client.SendAsync(Again().Message))
            Assert.True(applied.StatusCode == HttpStatusCode.OK, await applied.Content.ReadAsStringAsync());
        var after = await HostedEffectsAsync(run, fixture, first);
        using (var replayed = await client.SendAsync(Again().Message))
        {
            Assert.Equal(HttpStatusCode.OK, replayed.StatusCode);
            Assert.Equal("true", Assert.Single(replayed.Headers.GetValues("Idempotency-Replayed")));
        }

        Assert.Equal(after, await HostedEffectsAsync(run, fixture, first));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements WHERE Id = @id", ("@id", first.MovementId)));
    }

    /// <summary>A stock command that maps no deadlock itself: the platform answers one retryable 503 for it.</summary>
    [SqlServerFact]
    public async Task A_label_classification_chosen_as_the_deadlock_victim_answers_a_retryable_503_and_the_same_key_applies_once()
    {
        await using var run = await Run.StartAsync();
        var fixture = await SeedHostedShipmentAsync(run, "SYN-HTTP-TRANSIENT");
        var grant = await GrantRealizationAsync(run, $"SYN-HTTP-TRANSIENT-{Guid.NewGuid():N}");
        await using (var scope = run.Factory.Services.CreateAsyncScope())
        {
            var identity = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            var role = await identity.Roles.Include(value => value.Permissions).SingleAsync(value => value.Id == grant.RoleId);
            role.AddPermission(ErpPermissions.InventoryLabelClassificationWrite);
            await identity.SaveChangesAsync();
        }

        await using var host = HostedShipmentHost(run, fixture, new HostedAllocationReads(fixture), grant.Subject);
        using var client = HostedClientFor(host, grant.Subject, CompanyA);
        Task<HttpResponseMessage> ClassifyAsync() => SendCommandAsync(client,
            $"/api/v1/inventory/labels/{fixture.LabelId:D}/classification", "SYN-HTTP-TRANSIENT",
            new { expectedLabelVersion = "1", classification = nameof(InventoryLabelClassificationV1.SecondQuality) });
        Task<int> LabelsAsync() => run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Labels WHERE Id = @id AND Version = 2 "
            + "AND Classification IS NOT NULL", ("@id", fixture.LabelId));
        Task<int> CommandsAsync() => run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Commands WHERE TargetId = @id",
            ("@id", fixture.LabelId));

        // The save inserts its command record, then waits for the label; the other session then wants the whole command table.
        using (var refused = await SqlLockRace.AsVictimAsync(run.Factory.DatabaseConnectionString,
            "UPDATE inventory.Labels SET UpdatedAtUtc = UpdatedAtUtc WHERE Id = @id", fixture.LabelId,
            "SELECT COUNT(*) FROM inventory.Commands WITH (TABLOCKX, HOLDLOCK) WHERE TargetId <> @id", fixture.LabelId, ClassifyAsync))
        {
            var body = await refused.Content.ReadAsStringAsync();
            Assert.True(refused.StatusCode == HttpStatusCode.ServiceUnavailable, body);
            Assert.Contains("\"erp_transient_conflict\"", body, StringComparison.Ordinal);
            Assert.DoesNotContain("deadlock", body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("inventory.", body, StringComparison.OrdinalIgnoreCase);
            Assert.NotNull(refused.Headers.RetryAfter);
        }

        Assert.Equal((0, 0), (await LabelsAsync(), await CommandsAsync()));
        using (var applied = await ClassifyAsync())
            Assert.True(applied.StatusCode == HttpStatusCode.Created, await applied.Content.ReadAsStringAsync());
        using (var replayed = await ClassifyAsync()) Assert.Equal(HttpStatusCode.OK, replayed.StatusCode);
        Assert.Equal((1, 1), (await LabelsAsync(), await CommandsAsync()));
    }
}
