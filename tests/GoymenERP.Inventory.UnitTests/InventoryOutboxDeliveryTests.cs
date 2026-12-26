using System.Text.RegularExpressions;
using GoymenERP.Modules.Inventory.Application;

namespace GoymenERP.Inventory.UnitTests;

/// <summary>
/// An event type the source does not hand over never reaches another module, and nothing fails. So every outbox write of the
/// module is read from its source, and its type must be delivered or be on the exception list with a reason.
/// </summary>
public sealed partial class InventoryOutboxDeliveryTests
{
    /// <summary>Each write site: file, the expression it gives as event type, and the type it stands for.</summary>
    private static readonly (string File, string Expression, string EventType)[] Writers =
    [
        ("InventoryCustomerReturnParticipant.cs", "InventoryCustomerReturnOutboxV1.EventType", InventoryCustomerReturnOutboxV1.EventType),
        // One write site, two directions: the sending and its cancellation.
        ("InventoryCustomerReturnSendBackParticipant.cs", "eventType", InventoryCustomerReturnSendBackContractV1.RecordedEventType),
        ("InventoryCustomerReturnSendBackParticipant.cs", "eventType", InventoryCustomerReturnSendBackContractV1.CancelledEventType),
        ("InventoryDefiniteShipmentParticipant.WeighingDifference.cs", "InventoryWeighingDifferenceOutboxV1.ValuedEventType",
            InventoryWeighingDifferenceOutboxV1.ValuedEventType),
        ("InventoryDefiniteShipmentParticipant.cs", "InventoryDefiniteShipmentOutboxV1.EventType", InventoryDefiniteShipmentOutboxV1.EventType),
        ("InventoryDefiniteShipmentReversalParticipant.WeighingDifference.cs", "InventoryWeighingDifferenceOutboxV1.ReversedEventType",
            InventoryWeighingDifferenceOutboxV1.ReversedEventType),
        ("InventoryDefiniteShipmentReversalParticipant.cs", "Outbox.EventType", InventoryDefiniteShipmentReversalOutboxV1.EventType),
        ("InventoryFutureAllocationEngine.cs", "InventoryFutureAllocationCreatedOutboxV1.EventType", InventoryFutureAllocationCreatedOutboxV1.EventType),
        ("InventoryFutureAllocationEngine.cs", "InventoryFutureAllocationReleasedOutboxV1.EventType", InventoryFutureAllocationReleasedOutboxV1.EventType),
        ("InventoryGoodsReceiptFutureSupplyConversion.cs", "InventoryFutureAllocationConvertedOutboxV1.EventType",
            InventoryFutureAllocationConvertedOutboxV1.EventType),
        ("InventoryGoodsReceiptReversalParticipant.cs", "Codes.EventType", InventoryGoodsReceiptReversalCodesV1.EventType),
        ("LateDifferencePlacer.cs", "InventoryLateDifferenceOutboxV1.EventType", InventoryLateDifferenceOutboxV1.EventType),
        ("InventoryManufacturingCostGenerationParticipant.cs", "DifferenceEvent", InventoryOutboxContractV1.ManufacturingCostDifferenceProposed),
        ("InventoryProductionCostEvents.cs", "InventoryProductionCostOutboxV1.MaterialRecordedEventType", InventoryProductionCostOutboxV1.MaterialRecordedEventType),
        ("InventoryProductionCostEvents.cs", "InventoryProductionCostOutboxV1.OutputCostRecordedEventType", InventoryProductionCostOutboxV1.OutputCostRecordedEventType),
        ("InventoryPurchaseInvoiceCancellationParticipant.SoldGoods.cs", "InventoryPurchaseInvoiceCostReversedOutboxV1.EventType",
            InventoryPurchaseInvoiceCostReversedOutboxV1.EventType),
        ("InventoryPurchaseInvoiceCancellationParticipant.Waiting.cs", "InventoryArrivingInvoiceCostOutboxV1.ClosedEventType",
            InventoryArrivingInvoiceCostOutboxV1.ClosedEventType),
        ("InventoryPurchaseInvoiceCostStoreV1.ClassShares.cs", "InventoryArrivingInvoiceCostOutboxV1.WaitingEventType",
            InventoryArrivingInvoiceCostOutboxV1.WaitingEventType),
        ("InventoryStore.ArrivingInvoiceCosts.cs", "InventoryArrivingInvoiceCostOutboxV1.DueEventType", InventoryArrivingInvoiceCostOutboxV1.DueEventType),
        ("InventoryPurchaseInvoiceCostStoreV1.cs", "InventoryPurchaseInvoiceCostDifferenceV1.EventType", InventoryPurchaseInvoiceCostDifferenceV1.EventType),
        ("InventoryStore.ShipmentCostCompletion.cs", "InventoryShipmentCostCompletedOutboxV1.EventType", InventoryShipmentCostCompletedOutboxV1.EventType),
        ("InventoryStore.ShipmentCostCompletion.cs", "InventoryWeighingDifferenceOutboxV1.ValuedEventType",
            InventoryWeighingDifferenceOutboxV1.ValuedEventType),
        ("InventoryStore.StockCostClassChanges.cs", "InventoryStockCostClassChangedOutboxV1.EventType", InventoryStockCostClassChangedOutboxV1.EventType),
        ("InventorySubcontractDeliveryParticipant.cs", "EventType", InventorySubcontractDeliveryContractV1.EventType),
        ("InventorySupplierReturnExitParticipant.cs", "InventorySupplierReturnExitOutboxV1.EventType", InventorySupplierReturnExitOutboxV1.EventType),
    ];

    [GeneratedRegex(@"OutboxMessages\s*\.\s*Add(?:Range|Async|RangeAsync)?\s*\(", RegexOptions.CultureInvariant)]
    private static partial Regex OutboxWrite();

    [GeneratedRegex(@"OutboxMessages\s*\.\s*Add\s*\(\s*(?:new\s+InventoryOutboxRow\s*(?:\(\s*\))?\s*\{[^;]*?\bEventType\s*=\s*(?<type>[\w.]+)\s*,"
        + @"|InventoryWeighingDifferenceOutbox\s*\.\s*Row\s*\(\s*\w+\s*,\s*\w+\s*,\s*(?<type>[\w.]+)\s*,)", RegexOptions.CultureInvariant)]
    private static partial Regex ReadableOutboxWrite();

    [GeneratedRegex(@"new\s+InventoryOutboxRow\b|InventoryOutboxRow\s+\w+\s*(?:=|\()|INSERT\s+INTO\s+\[?inventory\]?\.\[?OutboxMessages",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex RowBuiltElsewhere();

    [Fact]
    public void Every_event_type_Inventory_writes_is_delivered_or_listed_with_its_reason()
    {
        var found = new List<(string File, string Expression)>();
        var unreadable = new List<string>();
        foreach (var path in SourceFiles())
        {
            var source = File.ReadAllText(path);
            var file = Path.GetFileName(path);
            var readable = ReadableOutboxWrite().Matches(source);
            found.AddRange(readable.Select(match => (file, match.Groups["type"].Value)));
            // The shared row builder of the weighing difference is the only place that builds a row without adding it.
            var built = RowBuiltElsewhere().Count(source) - (file == "InventoryDefiniteShipmentParticipant.WeighingDifference.cs" ? 1 : 0);
            if (OutboxWrite().Count(source) != readable.Count || built > readable.Count) unreadable.Add(file);
        }

        Assert.True(unreadable.Count == 0, "Outbox writes this test cannot read; write them like the others: " + string.Join(", ", unreadable));
        Assert.Equal(Writers.Select(item => (item.File, item.Expression)).Distinct().Order(), found.Order());

        var delivered = InventoryOutboxContractV1.Publishes.Select(item => item.EventType).ToArray();
        Assert.Equal(Writers.Select(item => item.EventType).Distinct().Order(StringComparer.Ordinal),
            delivered.Concat(InventoryOutboxContractV1.NotDelivered.Keys).Order(StringComparer.Ordinal));
        Assert.All(InventoryOutboxContractV1.NotDelivered.Values, reason => Assert.False(string.IsNullOrWhiteSpace(reason)));
        // The source reads schema version 1 only.
        Assert.All(InventoryOutboxContractV1.Publishes, item => Assert.Equal(1, item.Version));
    }

    [Fact]
    public void The_events_Accounting_waits_for_are_delivered_under_their_fixed_names()
    {
        var delivered = InventoryOutboxContractV1.Publishes.Select(item => item.EventType).ToArray();
        Assert.Contains("inventory.weighing-difference-entry.valued.v1", delivered);
        Assert.Contains("inventory.weighing-difference-entry.reversed.v1", delivered);
        Assert.Contains("inventory.shipment-cost.completed.v1", delivered);
        Assert.Contains("inventory.production-material.recorded.v1", delivered);
        Assert.Contains("inventory.production-output-cost.recorded.v1", delivered);
        Assert.Contains("inventory.customer-return-send-back.recorded.v1", delivered);
        Assert.Contains("inventory.customer-return-send-back.cancelled.v1", delivered);
    }

    private static IEnumerable<string> SourceFiles()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "GoymenERP.slnx"))) directory = directory.Parent;
        Assert.NotNull(directory);
        var separator = Path.DirectorySeparatorChar;
        return Directory.EnumerateFiles(Path.Combine(directory.FullName, "src", "backend", "Modules", "Inventory"), "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{separator}bin{separator}", StringComparison.Ordinal)
                && !path.Contains($"{separator}obj{separator}", StringComparison.Ordinal)
                && !path.Contains($"{separator}Migrations{separator}", StringComparison.Ordinal));
    }
}
