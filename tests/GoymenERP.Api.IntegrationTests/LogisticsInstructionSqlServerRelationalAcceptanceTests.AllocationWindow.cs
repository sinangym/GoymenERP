using System.Net;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain;
using GoymenERP.Modules.Inventory.Domain.Allocations;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class LogisticsInstructionSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public Task The_99th_allocation_of_a_line_ships_once_through_the_real_owner_read() => ShipLaterAllocationAsync(98, false);

    [SqlServerFact]
    public Task The_100th_allocation_of_a_line_ships_once_through_the_real_owner_read() => ShipLaterAllocationAsync(99, false);

    [SqlServerFact]
    public Task The_101st_allocation_of_a_line_ships_once_through_the_real_owner_read() => ShipLaterAllocationAsync(100, false);

    [SqlServerFact]
    public Task The_150th_allocation_of_a_line_ships_once_through_the_real_owner_read() => ShipLaterAllocationAsync(149, false);

    [SqlServerFact]
    public Task One_active_allocation_after_100_closed_ones_ships_once_through_the_real_owner_read() => ShipLaterAllocationAsync(100, true);

    /// <summary>
    /// AG-178: the line already holds <paramref name="earlier"/> older allocations, so the shipped one is number
    /// <paramref name="earlier"/> + 1 in list order; the host uses the real Inventory owner read.
    /// </summary>
    private static async Task ShipLaterAllocationAsync(int earlier, bool earlierClosed)
    {
        await using var run = await Run.StartAsync();
        var fixture = await SeedHostedShipmentAsync(run, "SYN-AG178");
        for (var index = 0; index < earlier; index++)
        {
            await run.ExecuteAsync(
                """
                INSERT INTO inventory.Allocations (Id, CompanyId, QuantityKind, OwnerKind, OwnerId, CustodianKind, CustodianId,
                    LocationId, LabelId, Block, DemandKind, DemandId, DemandLineId, DemandProductId, DemandProductVersion,
                    Reason, AllocatedKg, RemainingKg, Status, Version, CreatedAtUtc, UpdatedAtUtc, ReleasedAtUtc,
                    ReleaseReason, IsSubstitute)
                SELECT NEWID(), CompanyId, QuantityKind, OwnerKind, OwnerId, CustodianKind, CustodianId, LocationId, LabelId,
                    Block, DemandKind, DemandId, DemandLineId, DemandProductId, DemandProductVersion, Reason, 0.001,
                    CASE WHEN @closed = 1 THEN 0 ELSE 0.001 END, CASE WHEN @closed = 1 THEN 3 ELSE 1 END, 1,
                    DATEADD(MINUTE, -@minutes, CreatedAtUtc), UpdatedAtUtc, CASE WHEN @closed = 1 THEN UpdatedAtUtc END,
                    CASE WHEN @closed = 1 THEN 'SYN closed' END, IsSubstitute
                FROM inventory.Allocations WHERE Id = @id
                """,
                ("@closed", earlierClosed ? 1 : 0), ("@minutes", index + 1), ("@id", fixture.AllocationId));
        }

        var grant = await GrantRealizationAsync(run, $"SYN-AG178-{Guid.NewGuid():N}");
        await using var host = HostedShipmentHost(run, fixture, reads: null, grant.Subject);
        using var client = HostedClientFor(host, grant.Subject, CompanyA);

        var stale = CreateHostedShipmentRequest(fixture, expectedAllocationVersion: "2", "ag178-stale");
        var untouched = await HostedEffectsAsync(run, fixture, stale);
        using (var refused = await client.SendAsync(stale.Message))
        {
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        }

        var after = await HostedEffectsAsync(run, fixture, stale);
        Assert.Equal((untouched.AllocationRemainingKg, untouched.BalanceQuantityKg), (after.AllocationRemainingKg, after.BalanceQuantityKg));

        var shipmentId = Guid.NewGuid();
        var movementId = Guid.NewGuid();
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var request = CreateHostedShipmentRequest(fixture, "1", "ag178", shipmentId, movementId,
                correlationId: "SYN-AG178-correlation");
            using var response = await client.SendAsync(request.Message);
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        }

        Assert.Equal((3m, 8m, 1),
            (await run.ScalarAsync<decimal>("SELECT RemainingKg FROM inventory.Allocations WHERE Id = @id",
                    ("@id", fixture.AllocationId)),
                await run.ScalarAsync<decimal>("SELECT QuantityKg FROM inventory.Balances WHERE LabelId = @id",
                    ("@id", fixture.LabelId)),
                await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements WHERE Id = @id",
                    ("@id", movementId))));
    }
}
