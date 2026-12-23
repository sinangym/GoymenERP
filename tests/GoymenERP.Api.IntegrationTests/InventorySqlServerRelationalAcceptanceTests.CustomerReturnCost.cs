using System.Globalization;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>The cost of a customer return as Accounting reads it on the day the goods enter the warehouse. SENTETIK.</summary>
public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_customer_return_answers_the_cost_its_shipment_left_with_and_later_receipts_do_not_change_it()
    {
        await using var run = await Run.StartAsync();
        var shipment = await SeedShipmentCostReadAsync(run);
        await CostedLabelAsync(run, shipment.LocationId, 100m, 50m, 10m);
        var request = CustomerReturnOf(shipment.Request, "4");
        var returned = await CommitReturnAsync(run, request, Metadata(run));
        await using var reads = run.Context(CompanyA);
        var reader = CustomerReturnCostReader(reads, CompanyA);

        var answer = await reader.GetAsync(CompanyA, request.CustomerReturnId);
        await CostedLabelAsync(run, shipment.LocationId, 100m, 80m, 10m);
        var again = await reader.GetAsync(CompanyA, request.CustomerReturnId);

        // 10 kg left at 15 TL; 4 kg of them came back: 60 TL, whatever the average has become.
        Assert.Equal(InventoryShipmentCostReadOutcomeV1.Available, answer.Outcome);
        var cost = answer.Return!;
        Assert.Equal((shipment.Request.ShipmentId, shipment.Request.MovementId, returned.InventoryMovementId, 4m, request.OccurredAtUtc),
            (cost.SourceShipmentId, cost.OriginalShipmentMovementId, cost.InventoryMovementId, cost.QuantityKg, cost.ReceivedAtUtc));
        Assert.Equal((InventoryMovementCostStampStatusV1.Known, 15m, 60m), (cost.Tl.Status, cost.Tl.UnitCostPerKg, cost.Tl.Amount));
        Assert.Equal((answer.SourceVersion, cost), (again.SourceVersion, again.Return));

        await using var foreign = run.Context(CompanyB);
        Assert.Equal(InventoryShipmentCostReadOutcomeV1.NotFound,
            (await CustomerReturnCostReader(foreign, CompanyB).GetAsync(CompanyB, request.CustomerReturnId)).Outcome);
        Assert.Equal(InventoryShipmentCostReadOutcomeV1.Unreadable,
            (await CustomerReturnCostReader(foreign, CompanyB).GetAsync(CompanyA, request.CustomerReturnId)).Outcome);
        Assert.Equal(InventoryShipmentCostReadOutcomeV1.NotFound, (await reader.GetAsync(CompanyA, Guid.NewGuid())).Outcome);

        await run.ExecuteAsync("UPDATE inventory.Commands SET ResultJson = REPLACE(ResultJson, '\"quantityKg\":\"4\"', '\"quantityKg\":\"5\"') "
            + "WHERE CommandName = 'inventory.customer-return.stage.v1'");
        Assert.Equal(InventoryShipmentCostReadOutcomeV1.Unreadable, (await reader.GetAsync(CompanyA, request.CustomerReturnId)).Outcome);
    }

    [SqlServerFact]
    public async Task A_customer_return_whose_command_or_event_names_another_record_answers_no_cost()
    {
        await using var run = await Run.StartAsync();
        var shipment = await SeedShipmentCostReadAsync(run);
        var request = CustomerReturnOf(shipment.Request, "4");
        var returned = await CommitReturnAsync(run, request, Metadata(run));
        await using var reads = run.Context(CompanyA);
        var reader = CustomerReturnCostReader(reads, CompanyA);
        var result = ("Commands", "ResultJson", "CommandName = 'inventory.customer-return.stage.v1'");
        var recorded = ("OutboxMessages", "PayloadJson", $"Id = '{returned.OutboxMessageId}'");
        var other = Guid.NewGuid().ToString("D");
        ((string Table, string Column, string Row) Record, string Field, string Value, string Wrong)[] cases =
        [
            (result, "originalShipmentMovementId", $"{shipment.Request.MovementId:D}", other),
            (result, "inventoryMovementId", $"{returned.InventoryMovementId:D}", other),
            (result, "originalLabelId", $"{returned.OriginalLabelId:D}", other),
            (recorded, "originalShipmentMovementId", $"{shipment.Request.MovementId:D}", other),
            (recorded, "inventoryMovementId", $"{returned.InventoryMovementId:D}", other),
            (recorded, "sourceShipmentId", $"{shipment.Request.ShipmentId:D}", other),
            (recorded, "quantityKg", "4", "5"),
        ];
        Assert.Equal(InventoryShipmentCostReadOutcomeV1.Available, (await reader.GetAsync(CompanyA, request.CustomerReturnId)).Outcome);

        foreach (var (record, field, value, wrong) in cases)
        {
            await ReplaceAsync(record, field, value, wrong);
            var answer = await reader.GetAsync(CompanyA, request.CustomerReturnId);
            await ReplaceAsync(record, field, wrong, value);

            Assert.Equal((record.Table, field, InventoryShipmentCostReadOutcomeV1.Unreadable), (record.Table, field, answer.Outcome));
            Assert.Equal((record.Table, field, InventoryShipmentCostReadOutcomeV1.Available),
                (record.Table, field, (await reader.GetAsync(CompanyA, request.CustomerReturnId)).Outcome));
        }

        async Task ReplaceAsync((string Table, string Column, string Row) record, string field, string from, string to) =>
            Assert.Equal(1, await run.ScalarAsync<int>($"UPDATE inventory.{record.Table} SET {record.Column} = REPLACE({record.Column}, "
                + $"'\"{field}\":\"{from}\"', '\"{field}\":\"{to}\"') WHERE {record.Row} AND {record.Column} LIKE '%\"{field}\":\"{from}\"%'; "
                + "SELECT @@ROWCOUNT"));
    }

    [CounterpartySqlServerTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_return_of_goods_sold_without_a_price_has_a_cost_only_when_the_price_came_before_the_goods(bool priceFirst)
    {
        await using var run = await Run.StartAsync();
        await SeedInvoiceCostReceipt(run, 30m, documentsComplete: true);
        var unpriced = await SeedInvoiceCostReceipt(run, null, documentsComplete: true);
        var kg = decimal.Parse(unpriced.QuantityKg, CultureInfo.InvariantCulture);
        var shipped = await ShipReceiptAsync(run, unpriced, kg);
        if (priceFirst) await ApplyInvoiceCostCore(run, InvoiceCostEvent(unpriced, 4m, 40m * kg), new FirstCostPrerequisites());
        await using var reads = run.Context(CompanyA);
        var line = reads.Movements.Single(row => row.Id == shipped.MovementId).SourceLineId!.Value;
        var request = new InventoryCustomerReturnRequestV1(CompanyA, Guid.NewGuid(), shipped.ShipmentId, line, Guid.NewGuid(),
            unpriced.QuantityKg, At.AddHours(3));
        await CommitReturnAsync(run, request, Metadata(run));

        var cost = (await CustomerReturnCostReader(reads, CompanyA).GetAsync(CompanyA, request.CustomerReturnId)).Return!;

        if (priceFirst)
        {
            Assert.Equal((InventoryMovementCostStampStatusV1.Known, 35m), (cost.Tl.Status, cost.Tl.UnitCostPerKg));
            return;
        }

        Assert.Equal((InventoryMovementCostStampStatusV1.Unavailable, null), (cost.Tl.Status, cost.Tl.Amount));
        Assert.False(string.IsNullOrWhiteSpace(cost.Tl.Reason));
        Assert.Equal(InventoryWaitingShipmentCostReasonsV1.ReturnedBeforeCost,
            Assert.Single((await WaitingCostsAsync(reads, CompanyA))!.Items).Reason);
    }

    private static InventoryCustomerReturnRequestV1 CustomerReturnOf(InventoryDefiniteShipmentRequestV1 shipment, string kg) =>
        new(CompanyA, Guid.NewGuid(), shipment.ShipmentId, shipment.LoadingInstructionLineId, Guid.NewGuid(), kg, At.AddHours(3));

    private static InventoryCustomerReturnCostReadPort CustomerReturnCostReader(InventoryDbContext reads, Guid companyId)
    {
        var company = new CompanyContext();
        company.Set(companyId);
        return new(reads, company);
    }
}
