using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Transfers;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>URT-D17 on real SQL: 5.000 kg for a subcontractor stay until the dispatch names the order. SENTETIK.</summary>
public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Goods_for_a_subcontractor_stay_without_an_order_and_leave_with_the_order_kept_on_the_dispatch()
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddTransferSubcontractOrder().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);
        var source = await SeedFreePhysicalSourceAsync(run, CompanyA, "SYN-SUBCONTRACT", 5000m);
        var plan = TransferPlan(source, await run.LocationOfAsync(CompanyA), await TransferLocationAsync(run, CompanyA, offset: 1), "5000")
            with { DestinationCustodianKind = "Counterparty", DestinationCustodianId = Guid.NewGuid() };
        await using (var scope = run.Store(CompanyA)) await scope.Store.PlanAsync(plan, Metadata(run), Authorized);
        var request = TransferDispatch();

        var refused = await Assert.ThrowsAsync<InventoryTransferException>(() => DispatchAsync(request));
        Assert.Equal((422, InventoryTransferSubcontractCodesV1.OrderRequired), (refused.Status, refused.Code));
        Assert.Equal(5000m, await TransferLabelKgAsync(run, source.LabelId));

        var order = Guid.NewGuid();
        Assert.Equal("InTransit", (await DispatchAsync(request with { SubcontractOrderId = order })).Transfer.Status);
        Assert.Equal((0m, order), (await TransferLabelKgAsync(run, source.LabelId), await run.ScalarAsync<Guid>(
            "SELECT SubcontractOrderId FROM inventory.TransferDispatches WHERE TransferId = @id", ("@id", plan.TransferId))));
        // The same dispatch on another order is another request.
        var other = await Assert.ThrowsAsync<InventoryTransferException>(
            () => DispatchAsync(request with { SubcontractOrderId = Guid.NewGuid() }));
        Assert.Equal((409, InventoryTransferCodesV1.TransferStateConflict), (other.Status, other.Code));
        Assert.Equal(52681, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);

        async Task<InventoryTransferResultV1> DispatchAsync(DispatchInventoryTransferV1 dispatch)
        {
            await using var scope = run.Store(CompanyA);
            return await scope.Store.DispatchAsync(plan.TransferId, dispatch, EffectiveOutgoing(plan, dispatch),
                InventoryTransferSourceScaleSetting.Off, Metadata(run), Authorized);
        }
    }
}
