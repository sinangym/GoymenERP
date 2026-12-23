using System.Net;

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
}
