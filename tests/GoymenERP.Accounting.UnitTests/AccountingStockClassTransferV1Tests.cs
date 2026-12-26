using System.Text.Json.Nodes;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using Reasons = GoymenERP.Modules.Accounting.Application.AccountingStockClassTransferReasonsV1;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>FNS-D272/D273: goods whose purpose class changed. The three bodies are what Inventory's own serializer wrote; every value is SENTETIK.</summary>
public sealed class AccountingStockClassTransferV1Tests
{
    private const string PurposeChange = """{"eventId":"c1a2cedb-e2d7-4718-8843-070f5e15699e","companyId":"10000000-0000-0000-0000-000000000001","changeId":"38ed1d19-9058-44ba-a453-1ce3eed1d44a","kind":"PurposeChange","productId":"74000000-0000-0000-0000-000000000001","locationId":"07507eea-1cb3-9a33-8f86-292408dbb5dd","fromAccountClass":"Trade","toAccountClass":"Production","quantityKg":"40","valueOut":{"numerator":"-1200","denominator":"1"},"valueIn":{"numerator":"1200","denominator":"1"},"labelIds":["9d415b22-6020-4fbe-8da5-1c5a570df15e"],"shipments":[],"changedOn":"2026-12-24","changedBy":"321083ea-98b2-44ed-8b2e-3c217a0bc875","correlationId":"SENTETIK"}""";
    private const string Correction = """{"eventId":"c2fb7680-2610-42df-ac55-0975cc3148e8","companyId":"10000000-0000-0000-0000-000000000001","changeId":"84187fd5-6ae3-48cf-b713-ad6d6451a5e7","kind":"Correction","productId":"74000000-0000-0000-0000-000000000001","locationId":"07507eea-1cb3-9a33-8f86-292408dbb5dd","fromAccountClass":"Trade","toAccountClass":"Production","quantityKg":"100","valueOut":{"numerator":"-3750","denominator":"1"},"valueIn":{"numerator":"4000","denominator":"1"},"labelIds":["52193229-81bb-4ce8-bee7-18626ca85455"],"shipments":[{"correctionId":"0bec59f3-93a2-4549-9345-2ab014711d6d","shipmentId":"f6ed7b5b-e1da-43e1-8518-9565c5eff941","movementId":"b3a2dfd2-ab1b-49bf-ace8-03faa27d15c3","saleDate":"2026-09-18","quantityKg":"50","previousUnitCostPerKg":35,"unitCostPerKg":30,"costOfSalesAdjustment":{"numerator":"-250","denominator":"1"},"fromAccountClass":"Trade","toAccountClass":"Trade"}],"changedOn":"2026-12-24","changedBy":"SENTETIK-ikinci-kisi","correlationId":"SENTETIK"}""";
    private const string FirstClass = """{"eventId":"3990e231-f7be-41cb-83e3-8cacfdf9b23f","companyId":"10000000-0000-0000-0000-000000000001","changeId":"e868fa9c-4d73-4059-886a-5e6101a62575","kind":"FirstClass","productId":"7e1d2c3b-4a59-4687-9a0b-1c2d3e4f5a61","locationId":"07507eea-1cb3-9a33-8f86-292408dbb5dd","fromAccountClass":"Unknown","toAccountClass":"SemiFinished","quantityKg":"40","valueOut":{"numerator":"-2000","denominator":"1"},"valueIn":{"numerator":"2000","denominator":"1"},"labelIds":["2b2462b1-ae71-5dda-87df-379cfc22a1f9"],"shipments":[],"changedOn":"2026-12-24","changedBy":"9d3af48a-efaf-487a-a199-2656358e4c49","correlationId":"SENTETIK"}""";

    [Theory]
    [InlineData(PurposeChange, "-1200.00", "1200.00", "0.00", 0, "")]
    [InlineData(Correction, "-3750.00", "4000.00", "-250.00", 1, "")]
    [InlineData(FirstClass, "-2000.00", "2000.00", "0.00", 0, Reasons.ClassUnknown)] // The account it leaves is not known.
    public void Inventorys_own_body_is_read_with_its_quantity_and_amounts(string json, string valueOut, string valueIn, string sales, int parts, string waits)
    {
        var view = View(JsonNode.Parse(json)!.AsObject(), "SENTETIK-sahip");
        Assert.Equal((valueOut, valueIn, sales, "0.00", "0.00", parts), (view.ValueOut, view.ValueIn, view.SalesAdjustment, view.RoundingDifference, view.SoldCostMoved, view.SoldParts));
        Assert.Equal(waits.Length == 0 ? ["SENTETIK-sahip"] : new[] { "SENTETIK-sahip", waits }, view.Reasons);
    }

    [Fact]
    public void An_owner_of_its_own_never_ends_the_wait_for_the_accountant() => Assert.Equal([Reasons.RulePending], View(Payload(PurposeChange)).Reasons);

    /// <summary>40 kg were sold as trade goods at 35 and belong to production: 1,400.00 already written moves with them, whatever the price difference is.</summary>
    [Fact]
    public void Sold_goods_that_change_their_own_class_tell_the_cost_already_written_for_them()
    {
        var payload = Payload(Correction);
        payload["shipments"]![0]!["toAccountClass"] = "FinishedProduced";
        payload["shipments"]![0]!["quantityKg"] = "40";
        Assert.Equal("1400.00", View(payload).SoldCostMoved);
        payload["shipments"]![0]!["previousUnitCostPerKg"] = null;
        var view = View(payload);
        Assert.Null(view.SoldCostMoved);
        Assert.Contains(Reasons.CostPending, view.Reasons);
    }

    [Fact]
    public void A_rounding_is_told_and_more_than_a_rounding_waits()
    {
        var payload = Payload(PurposeChange);
        payload["valueOut"] = Ratio("-999999", "10000"); // 99.9999 is 100.00 in the ledger.
        payload["valueIn"] = Ratio("100", "1");
        Assert.Equal(("-100.00", "0.00"), (View(payload).ValueOut, View(payload).RoundingDifference));
        payload["valueOut"] = Ratio("-99994", "1000");
        Assert.Equal(("0.01", 1), (View(payload).RoundingDifference, View(payload).Reasons.Count));
        payload["valueOut"] = Ratio("-9998", "100");
        Assert.Equal(("0.02", Reasons.Unbalanced), (View(payload).RoundingDifference, View(payload).Reasons[^1]));
    }

    [Fact]
    public void What_this_version_does_not_know_is_kept_and_named()
    {
        var payload = Payload(Correction);
        payload["kind"] = "SENTETIKtur";
        payload["toAccountClass"] = "SENTETIKsinif";
        payload["valueIn"] = null;
        var view = View(payload, isOpen: day => day.Month == 12);
        Assert.Equal((null, null), (view.ValueIn, view.RoundingDifference));
        Assert.Equal([Reasons.RulePending, Reasons.ClassUnknown, Reasons.KindUnknown, Reasons.CostPending, Reasons.SalePeriodClosed], view.Reasons);
    }

    [Theory]
    [InlineData("eventId", "\"b5440000-0000-4000-8000-000000000099\"")]
    [InlineData("companyId", "\"b5440000-0000-4000-8000-000000000099\"")]
    [InlineData("changeId", "\"00000000-0000-0000-0000-000000000000\"")]
    [InlineData("productId", "\"00000000-0000-0000-0000-000000000000\"")]
    [InlineData("changedOn", "\"0001-01-01\"")]
    [InlineData("changedBy", "\" \"")]
    [InlineData("quantityKg", "\"0\"")]
    [InlineData("quantityKg", "\"-5\"")]
    [InlineData("fromAccountClass", "null")]
    [InlineData("kind", "\"\"")]
    [InlineData("valueOut", "{\"numerator\":\"-1\",\"denominator\":\"0\"}")]
    [InlineData("valueIn", "{\"numerator\":\"99999999999999999999\",\"denominator\":\"1\"}")]
    [InlineData("shipments", "null")]
    [InlineData("shipments", "[null]")]
    public void A_record_that_cannot_be_read_is_refused_for_good(string field, string value)
    {
        var payload = Payload(Correction);
        payload[field] = JsonNode.Parse(value);
        Assert.Equal("invalid_payload", Assert.Throws<OutboxPermanentFailureException>(() => View(payload)).Code);
    }

    [Fact]
    public void Another_event_version_company_or_body_is_refused()
    {
        var good = Envelope(Payload(PurposeChange));
        Assert.Equal("unsupported_event", Code(good with { Version = 2 }));
        Assert.Equal("unsupported_event", Code(good with { EventType = "inventory.other.v1" }));
        Assert.Equal("company_context_mismatch", Code(good with { CompanyId = Guid.NewGuid() }));
        Assert.Equal("invalid_envelope", Code(good with { CorrelationId = "" }));
        Assert.Equal("invalid_payload", Code(good with { PayloadJson = "{" }));

        static string Code(WorkInboxEventV1 envelope) =>
            Assert.Throws<OutboxPermanentFailureException>(() => AccountingStockClassTransferRulesV1.Read(envelope, new CompanyOf(Company))).Code;
    }

    private static readonly Guid Company = Guid.Parse("10000000-0000-0000-0000-000000000001");

    private static AccountingStockClassTransferViewV1 View(JsonObject payload, string? hold = null, Func<DateOnly, bool>? isOpen = null)
    {
        _ = AccountingStockClassTransferRulesV1.Read(Envelope(payload), new CompanyOf(Company));
        return AccountingStockClassTransferRulesV1.View(payload.ToJsonString(), hold, isOpen ?? (_ => true));
    }

    private static JsonObject Payload(string json) => JsonNode.Parse(json)!.AsObject();
    private static JsonObject Ratio(string numerator, string denominator) => new() { ["numerator"] = numerator, ["denominator"] = denominator };

    /// <summary>The envelope keeps the event id the body was written with.</summary>
    private static WorkInboxEventV1 Envelope(JsonObject payload) => new(AccountingStockClassTransferInboxV1.SourceName, payload["kind"]?.ToString() switch
        {
            "PurposeChange" => Guid.Parse("c1a2cedb-e2d7-4718-8843-070f5e15699e"),
            "FirstClass" => Guid.Parse("3990e231-f7be-41cb-83e3-8cacfdf9b23f"),
            _ => Guid.Parse("c2fb7680-2610-42df-ac55-0975cc3148e8"),
        }, Company, AccountingStockClassTransferInboxV1.EventType, 1, payload.ToJsonString(), new(2026, 12, 24, 9, 0, 0, TimeSpan.Zero), "SENTETIK", null);

    private sealed class CompanyOf(Guid id) : ICompanyContext
    {
        public Guid CompanyId { get; private set; } = id;
        public bool IsResolved => CompanyId != Guid.Empty;
        public void Set(Guid companyId) => CompanyId = companyId;
    }
}
