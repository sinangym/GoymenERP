using System.Net;
using System.Net.Http.Json;
using GoymenERP.Api.Endpoints;
using GoymenERP.Api.LogisticsRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Logistics.Domain;
using GoymenERP.Modules.Logistics.Domain.Loading;
using GoymenERP.Modules.Logistics.Infrastructure.Persistence.Migrations;
using GoymenERP.Modules.Sales.Application.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>AG-081 on real SQL over HTTP: request, a different decider, one reversing stock entry. SENTETIK.</summary>
public sealed partial class LogisticsInstructionSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_definite_shipment_is_cancelled_once_by_a_different_decider_after_the_goods_return_is_verified()
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddShipmentCancellation().DownOperations[0]).Sql;
        var fixture = await SeedHostedShipmentAsync(run, "SYN-CANCEL");
        var requester = await run.GrantAsync("SYN-CANCEL-REQUESTER", CompanyA, LogisticsPermissionManifestV1.ShipmentsRecord,
            LogisticsPermissionManifestV1.InstructionsRead, LogisticsPermissionManifestV1.ShipmentCancellationsRequest,
            LogisticsPermissionManifestV1.ShipmentCancellationsDecision, ErpPermissions.InventoryPhysicalAllocationWrite);
        var decider = await run.GrantAsync("SYN-CANCEL-DECIDER", CompanyA, LogisticsPermissionManifestV1.InstructionsRead,
            LogisticsPermissionManifestV1.ShipmentCancellationsDecision, ErpPermissions.InventoryPhysicalAllocationWrite);
        var outsider = await run.GrantAsync("SYN-CANCEL-OUTSIDER", CompanyA, LogisticsPermissionManifestV1.InstructionsRead);
        var other = await run.GrantAsync("SYN-CANCEL-OTHER-COMPANY", CompanyB, LogisticsPermissionManifestV1.InstructionsRead,
            LogisticsPermissionManifestV1.ShipmentCancellationsDecision, ErpPermissions.InventoryPhysicalAllocationWrite);
        await using var host = HostedShipmentHost(run, fixture, new HostedAllocationReads(fixture), requester)
            .WithWebHostBuilder(builder =>
            {
                builder.UseSetting("BootstrapIdentity:Users:8:UserId", decider);
                builder.UseSetting("BootstrapIdentity:Users:8:DisplayName", "Synthetic cancellation decider");
                builder.UseSetting("BootstrapIdentity:Users:9:UserId", outsider);
                builder.UseSetting("BootstrapIdentity:Users:9:DisplayName", "Synthetic reader without the permission");
                builder.UseSetting("BootstrapIdentity:Users:10:UserId", other);
                builder.UseSetting("BootstrapIdentity:Users:10:DisplayName", "Synthetic other company decider");
            });
        using var client = HostedClientFor(host, requester, CompanyA);
        using var decisionClient = HostedClientFor(host, decider, CompanyA);
        await run.ExecuteAsync(guard);
        var shipment = CreateHostedShipmentRequest(fixture, "1", "cancel-ship");
        using var shippedResponse = await client.SendAsync(shipment.Message);
        Assert.True(shippedResponse.StatusCode == HttpStatusCode.OK, await shippedResponse.Content.ReadAsStringAsync());
        var shipped = (await shippedResponse.Content.ReadFromJsonAsync<LoadingInstructionResponse>(LogisticsJson.Options))!;
        var version = shipped.Detail.Instruction.Version.ToString();
        async Task<decimal> FreeKgAsync() => await run.ScalarAsync<decimal>(
            "SELECT SUM(QuantityKg) FROM inventory.Balances WHERE LabelId = @id", ("@id", fixture.LabelId));
        async Task<decimal> AllocationKgAsync() => await run.ScalarAsync<decimal>(
            "SELECT RemainingKg FROM inventory.Allocations WHERE Id = @id", ("@id", fixture.AllocationId));
        var shippedKg = await FreeKgAsync();
        var shippedAllocation = await AllocationKgAsync();

        // What Sales subtracts from the ordered quantity: the owner's definitely shipped total of the order line.
        async Task<decimal> ShippedOfOrderAsync()
        {
            using var scope = host.Services.CreateScope();
            scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
            var answer = await scope.ServiceProvider.GetRequiredService<ISalesOrderDeliveryReadPortV1>()
                .ReadOrderDeliveriesAsync(fixture.Owners.Order);
            return answer.Lines.Where(line => line.OrderLineId == fixture.OrderLineId).Sum(line => line.ShippedQuantity);
        }

        Assert.Equal(2m, await ShippedOfOrderAsync());

        var path = LogisticsShipmentCancellationEndpoints.Path;
        var cancellationId = Guid.NewGuid();
        using (var requested = await SendCommandAsync(client, $"{path}/{fixture.InstructionId:D}", "SYN-CANCEL-REQUEST",
            new RequestShipmentCancellationV1(cancellationId, shipment.ShipmentId, version, "Sentetik iptal.")))
        {
            Assert.True(requested.StatusCode == HttpStatusCode.OK, await requested.Content.ReadAsStringAsync());
            var view = (await requested.Content.ReadFromJsonAsync<ShipmentCancellationViewV1>(LogisticsJson.Options))!;
            Assert.Equal(("Pending", false), (view.Status, view.OfficialDocumentRequired));
        }

        var back = new ShipmentReturnEvidenceV1(DateOnly.FromDateTime(DateTime.UtcNow), "SENTETIK-GIRIS-1");
        var approve = $"{path}/{cancellationId:D}/approve";
        using (var own = await SendCommandAsync(client, approve, "SYN-CANCEL-OWN",
            new ApproveShipmentCancellationV1("1", Guid.NewGuid(), back)))
        {
            Assert.Equal(HttpStatusCode.Conflict, own.StatusCode);
            Assert.Contains(LogisticsRuleCodes.ShipmentCancelOwnDecision, await own.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        using (var unverified = await SendCommandAsync(decisionClient, approve, "SYN-CANCEL-NO-RETURN",
            new ApproveShipmentCancellationV1("1", Guid.NewGuid())))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, unverified.StatusCode);
            Assert.Contains(LogisticsRuleCodes.ShipmentCancelReturnNotVerified, await unverified.Content.ReadAsStringAsync(),
                StringComparison.Ordinal);
        }

        using var outsiderClient = HostedClientFor(host, outsider, CompanyA);
        using var otherClient = HostedClientFor(host, other, CompanyB);
        using (var forbidden = await SendCommandAsync(outsiderClient, approve, "SYN-CANCEL-OUTSIDER",
            new ApproveShipmentCancellationV1("1", Guid.NewGuid(), back)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        }

        using (var hidden = await SendCommandAsync(otherClient, approve, "SYN-CANCEL-OTHER-COMPANY",
            new ApproveShipmentCancellationV1("1", Guid.NewGuid(), back)))
        {
            Assert.True(hidden.StatusCode == HttpStatusCode.NotFound, await hidden.Content.ReadAsStringAsync());
        }

        // Neither refusal left a stock entry behind.
        Assert.Equal((shippedKg, shippedAllocation), (await FreeKgAsync(), await AllocationKgAsync()));
        var body = new ApproveShipmentCancellationV1("1", Guid.NewGuid(), back);
        using (var approved = await SendCommandAsync(decisionClient, approve, "SYN-CANCEL-APPROVE", body))
        {
            Assert.True(approved.StatusCode == HttpStatusCode.OK, await approved.Content.ReadAsStringAsync());
            var view = (await approved.Content.ReadFromJsonAsync<ShipmentCancellationViewV1>(LogisticsJson.Options))!;
            Assert.Equal(("Approved", false), (view.Status, view.IsReplay));
        }

        using (var replayed = await SendCommandAsync(decisionClient, approve, "SYN-CANCEL-APPROVE", body))
        {
            Assert.True(replayed.StatusCode == HttpStatusCode.OK, await replayed.Content.ReadAsStringAsync());
            Assert.True((await replayed.Content.ReadFromJsonAsync<ShipmentCancellationViewV1>(LogisticsJson.Options))!.IsReplay);
        }

        using (var second = await SendCommandAsync(decisionClient, approve, "SYN-CANCEL-SECOND",
            new ApproveShipmentCancellationV1("2", Guid.NewGuid(), back)))
        {
            Assert.True(second.StatusCode == HttpStatusCode.Conflict, await second.Content.ReadAsStringAsync());
        }

        // The whole shipment is open again, and the second approval changed nothing.
        Assert.Equal(0m, await ShippedOfOrderAsync());
        Assert.True(await FreeKgAsync() > shippedKg);
        Assert.Equal(await FreeKgAsync() - shippedKg, await AllocationKgAsync() - shippedAllocation);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements WHERE Kind = @kind",
            ("@kind", (int)StockMovementKind.DefiniteShipmentReversal)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM logistics.OutboxMessages WHERE EventType = 'logistics.definite-shipment.cancelled.v1'"));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM logistics.LoadingShares WHERE Kind = @kind",
            ("@kind", (int)LoadingShareKind.ShipmentCancelled)));

        // The invoice's commit-time read sees the cancellation, and only for that shipment.
        await using (var connection = new SqlConnection(run.Factory.DatabaseConnectionString))
        {
            await connection.OpenAsync();
            await using var transaction = await connection.BeginTransactionAsync();
            var reader = new SalesInvoiceShipmentCommitReadHost();
            Assert.True(await reader.AnyCancelledAsync(connection, transaction, CompanyA, [shipment.ShipmentId]));
            Assert.False(await reader.AnyCancelledAsync(connection, transaction, CompanyA, [Guid.NewGuid()]));
        }

        // The stored instruction is rebuilt with the cancelled share, without the shipment.
        using var read = await client.GetAsync($"{LogisticsEndpoints.InstructionsPath}/{fixture.InstructionId:D}");
        Assert.True(read.StatusCode == HttpStatusCode.OK, await read.Content.ReadAsStringAsync());
        var after = (await read.Content.ReadFromJsonAsync<LoadingInstructionDetailView>(LogisticsJson.Options))!;
        Assert.DoesNotContain(after.Shares, share => share.ShareId == shipment.ShipmentId && share.Kind == "Shipped");
        Assert.Contains(after.Shares, share => share.ShareId == shipment.ShipmentId && share.Kind == "ShipmentCancelled");

        var protectedRows = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard));
        Assert.Equal(52632, protectedRows.Number);
    }

    [SqlServerFact]
    public async Task A_cancelled_piece_tracked_shipment_returns_the_kilograms_and_the_pieces_to_stock_and_allocation()
    {
        await using var run = await Run.StartAsync();
        var fixture = await SeedHostedShipmentAsync(run, "SYN-CANCEL-PIECES", pieces: 5);
        var requester = await run.GrantAsync("SYN-CANCEL-PIECES-REQUESTER", CompanyA, LogisticsPermissionManifestV1.ShipmentsRecord,
            LogisticsPermissionManifestV1.ShipmentCancellationsRequest, ErpPermissions.InventoryPhysicalAllocationWrite);
        var decider = await run.GrantAsync("SYN-CANCEL-PIECES-DECIDER", CompanyA,
            LogisticsPermissionManifestV1.ShipmentCancellationsDecision, ErpPermissions.InventoryPhysicalAllocationWrite);
        await using var host = HostedShipmentHost(run, fixture, new HostedAllocationReads(fixture), requester)
            .WithWebHostBuilder(builder =>
            {
                builder.UseSetting("BootstrapIdentity:Users:8:UserId", decider);
                builder.UseSetting("BootstrapIdentity:Users:8:DisplayName", "Synthetic cancellation decider");
            });
        using var client = HostedClientFor(host, requester, CompanyA);
        using var decisionClient = HostedClientFor(host, decider, CompanyA);
        async Task<(int Balance, int Allocation)> PiecesAsync() => (
            await run.ScalarAsync<int>("SELECT SUM(PieceCount) FROM inventory.Balances WHERE LabelId = @id", ("@id", fixture.LabelId)),
            await run.ScalarAsync<int>("SELECT RemainingPieces FROM inventory.Allocations WHERE Id = @id", ("@id", fixture.AllocationId)));
        var shipment = CreateHostedShipmentRequest(fixture, "1", "cancel-pieces-ship", pieceCount: 2);
        using var shippedResponse = await client.SendAsync(shipment.Message);
        Assert.True(shippedResponse.StatusCode == HttpStatusCode.OK, await shippedResponse.Content.ReadAsStringAsync());
        var shipped = (await shippedResponse.Content.ReadFromJsonAsync<LoadingInstructionResponse>(LogisticsJson.Options))!;
        var before = await PiecesAsync();

        var path = LogisticsShipmentCancellationEndpoints.Path;
        var cancellationId = Guid.NewGuid();
        using (var requested = await SendCommandAsync(client, $"{path}/{fixture.InstructionId:D}", "SYN-CANCEL-PIECES-REQUEST",
            new RequestShipmentCancellationV1(cancellationId, shipment.ShipmentId, shipped.Detail.Instruction.Version.ToString(),
                "Sentetik iptal.")))
        {
            Assert.True(requested.StatusCode == HttpStatusCode.OK, await requested.Content.ReadAsStringAsync());
        }

        using var approved = await SendCommandAsync(decisionClient, $"{path}/{cancellationId:D}/approve", "SYN-CANCEL-PIECES-APPROVE",
            new ApproveShipmentCancellationV1("1", Guid.NewGuid(),
                new ShipmentReturnEvidenceV1(DateOnly.FromDateTime(DateTime.UtcNow), "SENTETIK-GIRIS-2")));
        Assert.True(approved.StatusCode == HttpStatusCode.OK, await approved.Content.ReadAsStringAsync());

        Assert.Equal((before.Balance + 2, before.Allocation + 2), await PiecesAsync());
    }
}
