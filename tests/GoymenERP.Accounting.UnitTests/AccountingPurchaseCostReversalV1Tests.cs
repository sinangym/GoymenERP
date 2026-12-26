using System.Text.Json;
using System.Text.Json.Nodes;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>SAT-D544: a cancelled purchase invoice whose goods were sold. Every value is SENTETIK.</summary>
public sealed class AccountingPurchaseCostReversalV1Tests
{
    private static readonly Guid Company = Guid.Parse("b5440000-0000-4000-8000-000000000001"), Event = Guid.Parse("b5440000-0000-4000-8000-000000000002");

    [Fact]
    public void The_difference_and_the_sold_parts_are_different_amounts_and_add_up_once()
    {
        var view = View(Payload(), originalPosted: true, _ => true);
        Assert.Equal(("-129600.00", "-302400.00", "-432000.00", 2), (view.ReversedDifference, view.SalesAdjustment, view.Total, view.SoldParts));
        Assert.Equal((new DateOnly(2026, 11, 28), new DateOnly(2026, 12, 5)), (view.FirstSaleDay!.Value, view.LastSaleDay!.Value));
        Assert.Equal([AccountingPurchaseCostReversalReasonsV1.OwnerUndecided], view.Reasons);
    }

    [Fact]
    public void Every_reason_is_named_and_the_owner_reason_never_goes_away()
    {
        var payload = Payload();
        payload["shipments"]![0]!["unitCostPerKg"] = null;
        var view = View(payload, originalPosted: false, day => day.Month == 12);
        Assert.Equal([AccountingPurchaseCostReversalReasonsV1.OwnerUndecided, AccountingPurchaseCostReversalReasonsV1.CostPending,
            AccountingPurchaseCostReversalReasonsV1.SalePeriodClosed, AccountingPurchaseCostReversalReasonsV1.OriginalNotPosted], view.Reasons);
    }

    [Fact]
    public void The_total_is_rounded_once_from_the_exact_amounts()
    {
        var payload = Payload();
        payload["reversedCostDifferenceEffect"] = Ratio("-1", "3");
        payload["shipments"]![0]!["costOfSalesAdjustment"] = Ratio("-1", "3");
        payload["shipments"]![1]!["costOfSalesAdjustment"] = Ratio("-1", "3");
        var view = View(payload, null, _ => true);
        Assert.Equal(("-0.33", "-0.67", "-1.00"), (view.ReversedDifference, view.SalesAdjustment, view.Total));

        payload["reversedCostDifferenceEffect"] = Ratio("1", "200");
        payload["shipments"] = new JsonArray();
        view = View(payload, null, _ => true);
        Assert.Equal(("0.01", "0.00", "0.01", null as DateOnly?), (view.ReversedDifference, view.SalesAdjustment, view.Total, view.FirstSaleDay));
        payload["reversedCostDifferenceEffect"] = Ratio("-1", "1000");
        Assert.Equal("0.00", View(payload, null, _ => true).Total);
    }

    [Theory]
    [InlineData("eventId", "\"b5440000-0000-4000-8000-000000000099\"")]
    [InlineData("companyId", "\"b5440000-0000-4000-8000-000000000099\"")]
    [InlineData("cancellationId", "\"00000000-0000-0000-0000-000000000000\"")]
    [InlineData("invoiceId", "\"00000000-0000-0000-0000-000000000000\"")]
    [InlineData("cancelledBy", "\" \"")]
    [InlineData("cancelledOn", "\"0001-01-01\"")]
    [InlineData("reversedCostDifferenceEventId", "null")] // An amount that takes nothing back.
    [InlineData("reversedCostDifferenceEffect", "{\"numerator\":\"-1\",\"denominator\":\"0\"}")]
    [InlineData("stockValueEffect", "null")]
    [InlineData("shipments", "null")]
    [InlineData("shipments", "[null]")]
    public void A_record_that_cannot_be_trusted_is_refused_for_good(string field, string value)
    {
        var payload = Payload();
        payload[field] = JsonNode.Parse(value);
        Assert.Equal("invalid_payload", Assert.Throws<OutboxPermanentFailureException>(() => Read(payload)).Code);
    }

    [Theory]
    [InlineData("correctionId", "\"b5440000-0000-4000-8000-000000000012\"")] // The other part's own identity.
    [InlineData("sequence", "0")]
    [InlineData("quantityKg", "\"0\"")]
    [InlineData("quantityKg", "\"-5\"")]
    [InlineData("unitCostPerKg", "-1")]
    [InlineData("costOfSalesAdjustment", "{\"numerator\":\"1.5\",\"denominator\":\"1\"}")]
    [InlineData("saleDate", "\"0001-01-01\"")]
    public void A_sold_part_that_cannot_be_trusted_is_refused_for_good(string field, string value)
    {
        var payload = Payload();
        payload["shipments"]![0]![field] = JsonNode.Parse(value);
        Assert.Equal("invalid_payload", Assert.Throws<OutboxPermanentFailureException>(() => Read(payload)).Code);
    }

    [Fact]
    public void Another_event_another_company_or_nothing_sold_is_refused()
    {
        var good = Envelope(Payload());
        Assert.Equal("unsupported_event", Code(good with { Version = 2 }));
        Assert.Equal("unsupported_event", Code(good with { EventType = "inventory.other.v1" }));
        Assert.Equal("company_context_mismatch", Code(good with { CompanyId = Guid.NewGuid() }));
        Assert.Equal("invalid_envelope", Code(good with { CorrelationId = "" }));
        Assert.Equal("invalid_payload", Code(good with { PayloadJson = "{" }));
        var nothing = Payload();
        nothing["shipments"] = new JsonArray();
        nothing["reversedCostDifferenceEventId"] = null;
        nothing["reversedCostDifferenceEffect"] = Ratio("0", "1");
        Assert.Equal("invalid_payload", Code(Envelope(nothing)));

        static string Code(WorkInboxEventV1 envelope) =>
            Assert.Throws<OutboxPermanentFailureException>(() => AccountingPurchaseCostReversalRulesV1.Read(envelope, new CompanyOf(Company))).Code;
    }

    private static AccountingPurchaseCostReversalViewV1 View(JsonObject payload, bool? originalPosted, Func<DateOnly, bool> isOpen)
    {
        _ = Read(payload);
        return AccountingPurchaseCostReversalRulesV1.View(payload.ToJsonString(), originalPosted, isOpen);
    }

    private static PurchaseCostReversedV1 Read(JsonObject payload) => AccountingPurchaseCostReversalRulesV1.Read(Envelope(payload), new CompanyOf(Company));

    private static WorkInboxEventV1 Envelope(JsonObject payload) => new(AccountingPurchaseCostReversalInboxV1.SourceName, Event, Company,
        AccountingPurchaseCostReversalInboxV1.EventType, 1, payload.ToJsonString(), new(2026, 12, 24, 9, 0, 0, TimeSpan.Zero), "SENTETIK", null);

    private static JsonObject Payload() => new()
    {
        ["eventId"] = Event, ["companyId"] = Company, ["cancellationId"] = "b5440000-0000-4000-8000-000000000003", ["invoiceId"] = "b5440000-0000-4000-8000-000000000004",
        ["invoiceCostEventId"] = "b5440000-0000-4000-8000-000000000005", ["cancelledOn"] = "2026-12-24", ["cancelledBy"] = "SENTETIK", ["stockValueEffect"] = Ratio("-48000", "1"),
        ["reversedCostDifferenceEventId"] = "b5440000-0000-4000-8000-000000000006", ["reversedCostDifferenceEffect"] = Ratio("-129600", "1"),
        ["shipments"] = new JsonArray(Part("11", "2026-12-05", "-201600"), Part("12", "2026-11-28", "-100800")),
    };

    private static JsonObject Part(string id, string day, string amount) => new()
    {
        ["correctionId"] = $"b5440000-0000-4000-8000-0000000000{id}", ["shipmentId"] = "b5440000-0000-4000-8000-000000000021", ["movementId"] = "b5440000-0000-4000-8000-000000000022",
        ["sequence"] = 1, ["productId"] = "b5440000-0000-4000-8000-000000000023", ["saleDate"] = day, ["quantityKg"] = "1000.5", ["previousUnitCostPerKg"] = 30.25m,
        ["unitCostPerKg"] = 28m, ["costOfSalesAdjustment"] = Ratio(amount, "1"),
    };

    private static JsonObject Ratio(string numerator, string denominator) => new() { ["numerator"] = numerator, ["denominator"] = denominator };

    private sealed class CompanyOf(Guid id) : ICompanyContext
    {
        public Guid CompanyId { get; private set; } = id;
        public bool IsResolved => CompanyId != Guid.Empty;
        public void Set(Guid companyId) => CompanyId = companyId;
    }
}
