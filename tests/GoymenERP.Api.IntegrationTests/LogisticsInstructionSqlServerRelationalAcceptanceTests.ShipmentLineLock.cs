using System.Net;
using System.Net.Http.Json;
using GoymenERP.Api.Endpoints;
using GoymenERP.Api.LogisticsRuntime;
using GoymenERP.BuildingBlocks.Concurrency;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Logistics.Domain;
using GoymenERP.Modules.Logistics.Domain.Loading;
using GoymenERP.Modules.Logistics.Infrastructure.Persistence.Migrations;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>P1: a definite shipment and an order end of the same sales order line never interleave.</summary>
public sealed partial class LogisticsInstructionSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_definite_shipment_waits_for_the_sales_order_line_lock_and_writes_nothing_while_it_is_refused()
    {
        await using var run = await Run.StartAsync();
        var fixture = await SeedHostedShipmentAsync(run, "SYN-LINE-LOCK");
        var requester = await run.GrantAsync("SYN-LINE-LOCK-REQUESTER", CompanyA, LogisticsPermissionManifestV1.ShipmentsRecord,
            ErpPermissions.InventoryPhysicalAllocationWrite);
        await using var host = HostedShipmentHost(run, fixture, new HostedAllocationReads(fixture), requester);
        using var client = HostedClientFor(host, requester, CompanyA);
        Task<int> MovementsAsync() => run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.MovementLines WHERE LabelId = @id",
            ("@id", fixture.LabelId));
        var before = await MovementsAsync();
        var shipment = CreateHostedShipmentRequest(fixture, "1", "line-lock-ship");
        var body = await shipment.Message.Content!.ReadAsByteArrayAsync();
        HttpRequestMessage Again()
        {
            var copy = new HttpRequestMessage(shipment.Message.Method, shipment.Message.RequestUri)
            {
                Content = new ByteArrayContent(body),
            };
            foreach (var header in shipment.Message.Headers) copy.Headers.TryAddWithoutValidation(header.Key, header.Value);
            copy.Content.Headers.ContentType = shipment.Message.Content.Headers.ContentType;
            return copy;
        }
        var later = Again();

        await using (var holder = new SqlConnection(run.Factory.DatabaseConnectionString))
        {
            await holder.OpenAsync();
            await using var held = (SqlTransaction)await holder.BeginTransactionAsync();
            await using (var take = holder.CreateCommand())
            {
                take.Transaction = held;
                take.CommandText = "EXEC sp_getapplock @Resource = @name, @LockMode = 'Exclusive', @LockOwner = 'Transaction';";
                take.Parameters.AddWithValue("@name",
                    SalesOrderLineSerializationLockContractV1.ResourceName(CompanyA, fixture.OrderLineId));
                await take.ExecuteNonQueryAsync();
            }

            using var refused = await client.SendAsync(shipment.Message);
            var text = await refused.Content.ReadAsStringAsync();
            Assert.True(refused.StatusCode == HttpStatusCode.Conflict, text);
            Assert.Contains(SalesOrderLineSerializationLockContractV1.BusyCode, text);
            Assert.Equal(before, await MovementsAsync());
        }

        // The refusal was not recorded under the key: the same command ships once the line is free.
        using var shipped = await client.SendAsync(later);
        Assert.True(shipped.StatusCode == HttpStatusCode.OK, await shipped.Content.ReadAsStringAsync());
        Assert.Equal(before + 1, await MovementsAsync());
    }
}
