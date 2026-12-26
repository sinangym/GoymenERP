using System.Text.Json;
using System.Text.Json.Nodes;
using GoymenERP.Api.AccountingRuntime;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Stock;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// URT-D128: Inventory's cost event with the purpose class of the goods (<c>costClass</c>). SENTETIK: the key is written into the event text
/// here from Inventory's description; the train proves "Inventory writes → Accounting reads" on Inventory's own output.
/// </summary>
public sealed partial class AccountingPurchaseInvoiceCostSourceTests
{
    [Fact]
    public void Positions_of_one_product_and_warehouse_with_different_classes_are_separate_costs_and_an_unclassed_one_is_read_as_before()
    {
        var envelope = ClassedEvent(Guid.NewGuid(), "Trade", null, "Production", "Packaging");

        var components = AccountingPurchaseInvoiceCostSourceV1.Read(envelope, envelope.CompanyId).Components;

        Assert.Equal(["Trade", null, "Production", "Packaging"], components.Select(component => component.CostClass));
        Assert.Equal(["6", "7", "8", "9"], components.Select(component => component.SignedTlAmount.Numerator));
        var plain = components[1]; var key = AccountingInventoryCostTraceV1.PurchaseComponent(plain.ProductId, plain.LocationId!.Value);
        Assert.Equal([key + ":Trade", key, key + ":Production", key + ":Packaging"], components.Select(component => component.ComponentKey));
        Assert.DoesNotContain("costClass", JsonSerializer.Serialize(plain, new JsonSerializerOptions(JsonSerializerDefaults.Web)), StringComparison.Ordinal);
    }

    /// <summary>6 TL as trade goods and 7 TL as goods bought ready-made, one product in one warehouse: one cost of 13 TL on 153.</summary>
    [Fact]
    public void Goods_bought_ready_made_and_trade_goods_of_one_product_and_warehouse_are_one_cost_on_153()
    {
        var envelope = ClassedEvent(Guid.NewGuid(), "Trade", "FinishedPurchased", "Production");

        var components = AccountingPurchaseInvoiceCostSourceV1.Read(envelope, envelope.CompanyId).Components;

        Assert.Equal([("Trade", "13"), ("Production", "8")], components.Select(component => (component.CostClass, component.SignedTlAmount.Numerator)));
        Assert.Equal(components[0].ComponentKey, AccountingInventoryCostTraceV1.PurchaseComponent(components[0].ProductId, components[0].LocationId!.Value, "FinishedPurchased"));
        Assert.Equal(AccountingProductAccountRolesV1.TradeGoods, AccountingInventoryCostClassV1.Role("FinishedPurchased"));
        Assert.Contains("FinishedPurchased", envelope.PayloadJson, StringComparison.Ordinal);
        Assert.True(AccountingInventoryCostClassV1.Agrees("FinishedPurchased", InvoiceLineCogsClassificationV1.TradeGoods));
        Assert.False(AccountingInventoryCostClassV1.Agrees("FinishedPurchased", InvoiceLineCogsClassificationV1.Manufactured));
    }

    [Fact]
    public void A_receipt_whose_class_has_no_position_or_a_value_that_is_no_class_name_is_a_broken_event()
    {
        foreach (var (list, value) in new[] { ("receipts", "Production"), ("positions", "Production"), ("positions", "Trade:x"), ("receipts", "") })
        {
            var envelope = ClassedEvent(Guid.NewGuid(), "Trade", null);
            var json = JsonNode.Parse(envelope.PayloadJson)!; json[list]![0]!["costClass"] = value;
            Assert.Throws<OutboxPermanentFailureException>(() => AccountingPurchaseInvoiceCostSourceV1.Read(envelope with { PayloadJson = json.ToJsonString() }, envelope.CompanyId));
        }
    }

    // SENTETIK: 100 kg at 30 TL, 40 kg set aside for production, invoice 3,200 TL; all 60 kg of trade goods were sold.
    [Fact]
    public void One_acceptance_divided_between_two_classes_keeps_a_separate_difference_for_each_class()
    {
        var source = Source(); var receipt = source.Receipts[0] with { MatchedQuantity = 100m, AcceptedQuantity = 100m }; var position = source.Positions[0];
        source = source with
        {
            Receipts = [receipt with { InvoicedKg = new("60", "1"), PreviouslyRecognizedTlValue = new("1800", "1"), SourceDifference = new("120", "1"), InvoiceTlValue = new("1920", "1") },
                receipt with { InvoicedKg = new("40", "1"), PreviouslyRecognizedTlValue = new("1200", "1"), SourceDifference = new("80", "1"), InvoiceTlValue = new("1280", "1") }],
            Positions = [position with { SourceDifference = new("120", "1"), AbsorbedDifference = new("0", "1"), UnabsorbedDifference = new("120", "1"), RecordedPoolValueEffect = new("0", "1") },
                position with { SourceDifference = new("80", "1"), AbsorbedDifference = new("80", "1"), UnabsorbedDifference = new("0", "1"), RecordedPoolValueEffect = new("80", "1") }],
            UnabsorbedTlDifference = new("120", "1"),
        };
        WorkInboxEventV1 With(InventoryPurchaseInvoiceCostApplicationResultV1 value, string? first, string? second)
        {
            var json = JsonNode.Parse(Envelope(value).PayloadJson)!;
            foreach (var list in new[] { "receipts", "positions" })
                foreach (var (costClass, index) in new[] { (first, 0), (second, 1) })
                    if (costClass is not null) json[list]![index]!["costClass"] = costClass;
            return Envelope(value) with { PayloadJson = json.ToJsonString() };
        }

        var component = Assert.Single(AccountingPurchaseInvoiceCostSourceV1.Read(With(source, "Trade", "Production"), source.CompanyId).Components);

        Assert.Equal(("Trade", "120", "1"), (component.CostClass, component.SignedTlAmount.Numerator, component.SignedTlAmount.Denominator));
        Assert.Throws<OutboxPermanentFailureException>(() => AccountingPurchaseInvoiceCostSourceV1.Read(With(source, "Trade", "Trade"), source.CompanyId));
        var other = source with { Receipts = [source.Receipts[0], source.Receipts[1] with { AcceptedQuantity = 101m }] };
        Assert.Throws<OutboxPermanentFailureException>(() => AccountingPurchaseInvoiceCostSourceV1.Read(With(other, "Trade", "Production"), source.CompanyId));
        // The same acceptance twice in two warehouses, but nobody chose a class: refused as before.
        var location = Guid.NewGuid();
        var plain = source with { Receipts = [source.Receipts[0], source.Receipts[1] with { LocationId = location }], Positions = [source.Positions[0], source.Positions[1] with { LocationId = location }] };
        Assert.Throws<OutboxPermanentFailureException>(() => AccountingPurchaseInvoiceCostSourceV1.Read(With(plain, null, null), source.CompanyId));
    }

    [Theory]
    [InlineData("Trade", "Trade", "Trade")]
    [InlineData("Trade", "FinishedPurchased", "Trade")]
    [InlineData("Trade", "Production", AccountingInventoryCostClassV1.Mixed)]
    [InlineData("Trade", null, AccountingInventoryCostClassV1.Mixed)]
    [InlineData(null, null, null)]
    public void A_first_cost_line_takes_the_class_of_the_labels_its_goods_left_from(string? first, string? second, string? expected)
    {
        // Half of each receipt left; the other halves lie in one warehouse, one position for each class.
        var source = FirstSource(.02m); var line = source.InitialRecognitions![0]; var location = Guid.NewGuid();
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var receipts = line.Receipts.Select((receipt, index) =>
        {
            var physical = JsonSerializer.Deserialize<InventoryPurchaseFirstCostPhysicalSourceV1>(receipt.PhysicalSourceJson, json)!;
            physical = physical with
            {
                RemainingRootQuantityKg = new("1", "2"), NetShippedRootQuantityKg = new("1", "2"),
                Labels = [physical.Labels[0] with { Positions = [new(StockPartyKind.Company, source.CompanyId, StockPartyKind.Company, source.CompanyId, location, BlockState.Free, .5m)] }],
                Shipments = [physical.Shipments[0] with { PhysicalQuantityKg = .5m, NetRootQuantityKg = new("1", "2") }],
            };
            var node = JsonNode.Parse(JsonSerializer.Serialize(physical, json))!;
            if ((index == 0 ? first : second) is { } value) node["labels"]![0]!["costClass"] = value;
            var proof = node.ToJsonString(json);
            return receipt with { ConsumedQuantityKg = new("1", "2"), ConsumedExactTlAmount = new("1", "200"), PhysicalSourceJson = proof,
                PhysicalSourceSha256 = AccountingInventoryCostSourceValidationV1.Sha256(proof) };
        }).ToArray();
        var one = first == second;
        var position = new InventoryPurchaseFirstCostPositionV1(location, "SENTETIK", one ? new("1", "1") : new("1", "2"), one ? new("1", "100") : new("1", "200"),
            one ? new("1", "100") : new("1", "200"), new("0", "1"), 1, true);
        source = source with { UnabsorbedTlDifference = new("1", "100"), InitialRecognitions = [line with { Receipts = receipts, Positions = one ? [position] : [position, position],
            ConsumedQuantityKg = new("1", "1"), ConsumedTlAmount = .01m, ConsumedExactTlAmount = new("1", "100"), ConsumedRoundingResidue = new("0", "1") }] };
        var envelope = Envelope(source); var sent = JsonNode.Parse(envelope.PayloadJson)!; var positions = sent["initialRecognitions"]![0]!["positions"]!;
        if (first is not null) positions[0]!["costClass"] = first;
        if (!one && second is not null) positions[1]!["costClass"] = second;

        var component = Assert.Single(AccountingPurchaseInvoiceCostSourceV1.Read(envelope with { PayloadJson = sent.ToJsonString() }, source.CompanyId).Components);

        Assert.Equal((expected, "1", "100"), (component.CostClass, component.SignedTlAmount.Numerator, component.SignedTlAmount.Denominator));
        if (!one) Assert.Throws<OutboxPermanentFailureException>(() => AccountingPurchaseInvoiceCostSourceV1.Read(envelope, source.CompanyId));
    }

    /// <summary>One product in one warehouse: a separate receipt and position for each class, with an unabsorbed 6, 7, 8 … TL.</summary>
    internal static WorkInboxEventV1 ClassedEvent(Guid companyId, params string?[] classes)
    {
        var source = Source(); var receipt = source.Receipts[0]; var position = source.Positions[0];
        source = source with
        {
            CompanyId = companyId,
            Receipts = [.. classes.Select((_, index) => receipt with { InvoiceLineId = Guid.NewGuid(), InvoiceLineNo = index + 1, AcceptanceId = Guid.NewGuid(), LabelId = Guid.NewGuid() })],
            Positions = [.. classes.Select((_, index) => position with { AbsorbedDifference = new((4 - index).ToString(System.Globalization.CultureInfo.InvariantCulture), "1"),
                UnabsorbedDifference = new((6 + index).ToString(System.Globalization.CultureInfo.InvariantCulture), "1"),
                RecordedPoolValueEffect = new((4 - index).ToString(System.Globalization.CultureInfo.InvariantCulture), "1") })],
            UnabsorbedTlDifference = new(classes.Select((_, index) => 6 + index).Sum().ToString(System.Globalization.CultureInfo.InvariantCulture), "1"),
        };
        var envelope = Envelope(source); var json = JsonNode.Parse(envelope.PayloadJson)!;
        for (var index = 0; index < classes.Length; index++)
            if (classes[index] is { } value) { json["receipts"]![index]!["costClass"] = value; json["positions"]![index]!["costClass"] = value; }
        return envelope with { PayloadJson = json.ToJsonString() };
    }
}
