using System.Text.Json;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.Modules.Accounting.Application;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>SENTETIK: the frozen event of a sale that waits for its stock cost and the event that completes it.</summary>
public sealed class AccountingWaitingInventoryCostV1Tests
{
    private static readonly Guid Company = Guid.NewGuid(), EventId = Guid.NewGuid(), Shipment = Guid.NewGuid(), Movement = Guid.NewGuid();

    [Fact]
    public void A_held_sale_comes_back_unchanged_and_never_for_another_company_or_event_type()
    {
        var sale = Envelope(AccountingInventoryCostInboxV1.SalesSourceName, AccountingInventoryCostInboxV1.SalesEventType, "{\"net\":100.10}");

        Assert.Equal(sale, AccountingWaitingInventoryCostV1.Thaw(AccountingWaitingInventoryCostV1.Freeze(sale), Company));
        Assert.Null(AccountingWaitingInventoryCostV1.Thaw(AccountingWaitingInventoryCostV1.Freeze(sale), Guid.NewGuid()));
        Assert.Null(AccountingWaitingInventoryCostV1.Thaw(AccountingWaitingInventoryCostV1.Freeze(sale with { EventType = "sales.other.v1" }), Company));
        Assert.All(new[] { null, "", "{", "null" }, json => Assert.Null(AccountingWaitingInventoryCostV1.Thaw(json, Company)));
    }

    [Fact]
    public void The_completion_event_names_its_shipment_and_a_broken_or_foreign_one_is_refused_for_good()
    {
        var completed = AccountingWaitingInventoryCostV1.ReadCompleted(Completed(Company, Shipment), Company);

        Assert.Equal((EventId, Shipment, Movement), (completed.EventId, completed.ShipmentId, completed.MovementId));
        Assert.Equal("shipment_cost_completed_invalid", Refusal(Completed(Company, Guid.Empty), Company));
        Assert.Equal("shipment_cost_completed_invalid", Refusal(Completed(Guid.NewGuid(), Shipment), Company));
        Assert.Equal("company_context_mismatch", Refusal(Completed(Company, Shipment), Guid.NewGuid()));
        Assert.Equal("unsupported_event", Refusal(Completed(Company, Shipment) with { Version = 2 }, Company));
    }

    private static string Refusal(WorkInboxEventV1 envelope, Guid company) =>
        Assert.Throws<OutboxPermanentFailureException>(() => AccountingWaitingInventoryCostV1.ReadCompleted(envelope, company)).Code;

    private static WorkInboxEventV1 Completed(Guid company, Guid shipment) => Envelope(AccountingInventoryCostInboxV1.InventorySourceName,
        AccountingWaitingInventoryCostV1.ShipmentCostCompletedEventType,
        JsonSerializer.Serialize(new { eventId = EventId, companyId = company, shipmentId = shipment, movementId = Movement, completionId = Guid.NewGuid() }));

    private static WorkInboxEventV1 Envelope(string source, string type, string payload) =>
        new(source, EventId, Company, type, 1, payload, new DateTimeOffset(2026, 12, 2, 9, 0, 0, TimeSpan.Zero), "SENTETIK-correlation", null);
}
