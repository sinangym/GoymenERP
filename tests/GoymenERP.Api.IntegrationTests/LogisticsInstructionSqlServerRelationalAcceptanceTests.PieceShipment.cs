using System.Net.Http.Json;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using GoymenERP.Api.Endpoints;
using GoymenERP.Api.LogisticsRuntime;
using GoymenERP.Api.Security;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Quantities;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Identity.Domain.Assignments;
using GoymenERP.Modules.Identity.Domain.Roles;
using GoymenERP.Modules.Identity.Domain.Users;
using GoymenERP.Modules.Identity.Infrastructure.Persistence;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Allocations;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Logistics.Domain.Loading;
using GoymenERP.Modules.Logistics.Domain;
using GoymenERP.Modules.Logistics.Infrastructure.Persistence.Migrations;
using GoymenERP.Modules.Logistics.Infrastructure.Persistence;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.DependencyInjection;
using Quantity = GoymenERP.BuildingBlocks.Quantities.Quantity<GoymenERP.Modules.Logistics.Domain.Quantities.LogisticsQuantityRefusals>;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>KIM-D66 on real SQL over HTTP: a kg line whose stock is tracked in pieces ships and returns kg with pieces. SENTETIK.</summary>
public sealed partial class LogisticsInstructionSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_kilogram_line_tracked_in_pieces_ships_and_returns_both_and_refuses_a_missing_or_wrong_count()
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddKilogramLineShipmentPieceCount().DownOperations[0]).Sql;
        var fixture = await SeedHostedShipmentAsync(run, "SYN-KG-PIECES", pieces: 5);
        var requester = await run.GrantAsync("SYN-KG-PIECES-REQUESTER", CompanyA, LogisticsPermissionManifestV1.ShipmentsRecord,
            LogisticsPermissionManifestV1.DeliveriesRecord, LogisticsPermissionManifestV1.CustomerReturnsRequest,
            ErpPermissions.InventoryPhysicalAllocationWrite);
        var decider = await run.GrantAsync("SYN-KG-PIECES-DECIDER", CompanyA,
            LogisticsPermissionManifestV1.CustomerReturnsDecision, ErpPermissions.InventoryPhysicalAllocationWrite);
        var inspector = await run.GrantAsync("SYN-KG-PIECES-INSPECTOR", CompanyA, ErpPermissions.InventoryStockCountApprove,
            ErpPermissions.InventoryBalancesRead);
        await using var host = HostedShipmentHost(run, fixture, new HostedAllocationReads(fixture), requester)
            .WithWebHostBuilder(builder =>
            {
                builder.UseSetting("BootstrapIdentity:Users:8:UserId", decider);
                builder.UseSetting("BootstrapIdentity:Users:8:DisplayName", "Synthetic piece return decider");
                builder.UseSetting("BootstrapIdentity:Users:9:UserId", inspector);
                builder.UseSetting("BootstrapIdentity:Users:9:DisplayName", "Synthetic returned goods inspector");
            });
        using var client = HostedClientFor(host, requester, CompanyA);
        await run.ExecuteAsync(guard);

        // 2 of 5 kg: no count, more pieces than held, and all pieces with kg left are each the pieceCount field's refusal.
        foreach (var (count, code, suffix) in new (int?, string, string)[]
        {
            (null, LogisticsRuleCodes.PieceCountRequiredOnShipment, "none"),
            (6, LogisticsRuleCodes.PieceCountInvalidOnShipment, "over"),
            (5, LogisticsRuleCodes.PieceCountInvalidOnShipment, "all-pieces"),
        })
        {
            var bad = CreateHostedShipmentRequest(fixture, "1", $"kg-pieces-{suffix}", pieceCount: count);
            var before = await HostedEffectsAsync(run, fixture, bad);
            using var refused = await client.SendAsync(bad.Message);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
            var body = await refused.Content.ReadAsStringAsync();
            Assert.Contains("pieceCount", body, StringComparison.Ordinal);
            Assert.Contains(code, body, StringComparison.Ordinal);
            var after = await HostedEffectsAsync(run, fixture, bad);
            Assert.Equal(before, after with { ShipmentAttemptCount = before.ShipmentAttemptCount });
        }

        var shipment = CreateHostedShipmentRequest(fixture, "1", "kg-pieces-ship", pieceCount: 2);
        using var shippedResponse = await client.SendAsync(shipment.Message);
        Assert.True(shippedResponse.StatusCode == HttpStatusCode.OK, await shippedResponse.Content.ReadAsStringAsync());
        var shipped = Assert.IsType<LoadingInstructionResponse>(
            await shippedResponse.Content.ReadFromJsonAsync<LoadingInstructionResponse>(LogisticsJson.Options));
        Assert.Equal(2, Assert.Single(shipped.Detail.Shares, share => share.ShareId == shipment.ShipmentId).PieceCount);
        Assert.Equal(3m, await run.ScalarAsync<decimal>("SELECT RemainingKg FROM inventory.Allocations WHERE Id = @id",
            ("@id", fixture.AllocationId)));
        Assert.Equal(3, await run.ScalarAsync<int>("SELECT RemainingPieces FROM inventory.Allocations WHERE Id = @id",
            ("@id", fixture.AllocationId)));
        Assert.Equal(8, await run.ScalarAsync<int>("SELECT PieceCount FROM inventory.Balances WHERE LabelId = @id",
            ("@id", fixture.LabelId)));

        var deliveryId = Guid.NewGuid();
        using var deliveredResponse = await SendCommandAsync(client,
            $"{LogisticsEndpoints.InstructionsPath}/{fixture.InstructionId:D}/lines/{fixture.LineId:D}/deliveries", "SYN-KG-PIECES-DELIVERY",
            new RecordDeliveryRequest(shipped.Detail.Instruction.Version.ToString(), deliveryId, shipment.ShipmentId, "2", T0.AddMinutes(11)));
        Assert.Equal(HttpStatusCode.OK, deliveredResponse.StatusCode);
        var delivered = Assert.IsType<LoadingInstructionResponse>(
            await deliveredResponse.Content.ReadFromJsonAsync<LoadingInstructionResponse>(LogisticsJson.Options));
        var returns = $"/api/v1/logistics/instructions/{fixture.InstructionId:D}/lines/{fixture.LineId:D}/customer-returns";
        var version = delivered.Detail.Instruction.Version.ToString();

        using (var missing = await SendCommandAsync(client, returns, "SYN-KG-PIECES-RETURN-NONE",
            new RequestCustomerReturnV1(Guid.NewGuid(), deliveryId, version, "1", "Sentetik iade.", T0.AddMinutes(12))))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, missing.StatusCode);
            Assert.Contains(LogisticsRuleCodes.PieceCountRequiredOnShipment, await missing.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        var returnId = Guid.NewGuid();
        using (var requested = await SendCommandAsync(client, returns, "SYN-KG-PIECES-RETURN",
            new RequestCustomerReturnV1(returnId, deliveryId, version, "1", "Sentetik iade.", T0.AddMinutes(12), PieceCount: 1)))
        {
            Assert.True(requested.StatusCode == HttpStatusCode.Created, await requested.Content.ReadAsStringAsync());
        }

        using var decisionClient = HostedClientFor(host, decider, CompanyA);
        using var approved = await SendCommandAsync(decisionClient, $"/api/v1/logistics/customer-returns/{returnId:D}/approve",
            "SYN-KG-PIECES-APPROVE", new ApproveCustomerReturnV1("1", Guid.NewGuid()));
        Assert.True(approved.StatusCode == HttpStatusCode.OK, await approved.Content.ReadAsStringAsync());
        var view = (await approved.Content.ReadFromJsonAsync<CustomerReturnResponseV1>(LogisticsJson.Options))!.Return;
        Assert.Equal(1, view.PieceCount);
        Assert.Equal(9, await run.ScalarAsync<int>("SELECT SUM(PieceCount) FROM inventory.Balances WHERE LabelId = @id",
            ("@id", fixture.LabelId)));

        // SAT-D546: a second person rejects the blocked piece, and it goes back to the customer once.
        Task<decimal> Blocked() => run.ScalarAsync<decimal>(
            "SELECT COALESCE(SUM(QuantityKg), 0) FROM inventory.Balances WHERE LabelId = @id AND Block = @block",
            ("@id", fixture.LabelId), ("@block", (int)BlockState.Blocked));
        Task<long> MoneyRows() => run.ScalarAsync<long>("""
            SELECT COALESCE(SUM(p.rows), 0) FROM sys.partitions p JOIN sys.tables t ON t.object_id = p.object_id
            WHERE p.index_id IN (0, 1) AND SCHEMA_NAME(t.schema_id) IN (N'finance', N'sales')
            """);
        Assert.Equal(1m, await Blocked());
        var money = await MoneyRows();
        using var inspectorClient = HostedClientFor(host, inspector, CompanyA);
        using (var rejected = await SendCommandAsync(inspectorClient,
            InventoryCustomerReturnStockApiV1.DecisionPath.Replace("{customerReturnId:guid}", returnId.ToString("D"), StringComparison.Ordinal),
            "SYN-KG-PIECES-INSPECT", new DecideInventoryCustomerReturnStockV1(Guid.NewGuid(), "1", "0", "1", "Sentetik muayene.", 0, 1)))
        {
            Assert.True(rejected.StatusCode == HttpStatusCode.Created, await rejected.Content.ReadAsStringAsync());
        }

        Assert.Equal(1m, await Blocked());
        var sendBack = new RecordCustomerReturnSendBackV1(Guid.NewGuid(), "1", "Sentetik geri gonderme.", T0.AddMinutes(13), 1);
        var sendBackPath = $"/api/v1/logistics/customer-returns/{returnId:D}/send-backs";
        using (var sent = await SendCommandAsync(decisionClient, sendBackPath, "SYN-KG-PIECES-SEND-BACK", sendBack))
        {
            Assert.True(sent.StatusCode == HttpStatusCode.Created, await sent.Content.ReadAsStringAsync());
        }

        const string movements = "SELECT COUNT(*) FROM inventory.Movements";
        var afterSend = await run.ScalarAsync<int>(movements);
        Assert.Equal(0m, await Blocked());
        Assert.Equal(8, await run.ScalarAsync<int>("SELECT SUM(PieceCount) FROM inventory.Balances WHERE LabelId = @id",
            ("@id", fixture.LabelId)));
        using (var replay = await SendCommandAsync(decisionClient, sendBackPath, "SYN-KG-PIECES-SEND-BACK", sendBack))
        {
            Assert.True(replay.IsSuccessStatusCode, await replay.Content.ReadAsStringAsync());
        }

        Assert.Equal((afterSend, 0m, money), (await run.ScalarAsync<int>(movements), await Blocked(), await MoneyRows()));

        var protectedRows = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard));
        Assert.Equal(52650, protectedRows.Number);
    }

    [SqlServerFact]
    public async Task A_kilogram_line_that_does_not_track_pieces_refuses_a_piece_count()
    {
        await using var run = await Run.StartAsync();
        var fixture = await SeedHostedShipmentAsync(run, "SYN-KG-NO-PIECES");
        var grant = await GrantRealizationAsync(run, $"SYN-KG-NO-PIECES-{Guid.NewGuid():N}");
        await using var host = HostedShipmentHost(run, fixture, new HostedAllocationReads(fixture), grant.Subject);
        using var client = HostedClientFor(host, grant.Subject, CompanyA);

        using var refused = await client.SendAsync(CreateHostedShipmentRequest(fixture, "1", "kg-untracked", pieceCount: 1).Message);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
        Assert.Contains(LogisticsRuleCodes.PieceCountNotTrackedOnShipment, await refused.Content.ReadAsStringAsync(),
            StringComparison.Ordinal);
    }
}
