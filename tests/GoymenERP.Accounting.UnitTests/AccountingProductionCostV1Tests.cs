using System.Globalization;
using System.Text.Json.Nodes;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Inbox;
using Flow = GoymenERP.Modules.Accounting.Application.AccountingManufacturingCostFlowV1;
using Kind = GoymenERP.Modules.Accounting.Application.ManufacturingCostMovementKindV1;
using Role = GoymenERP.Modules.Accounting.Application.ManufacturingCostRoleV1;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>Inventory's production cost events as Accounting reads them. Every figure is SENTETIK.</summary>
public sealed class AccountingProductionCostV1Tests
{
    private static readonly Guid Company = Id(1), Order = Id(2), Other = Id(3), Owner = Id(4);

    [Fact]
    public void A_closed_order_gives_the_lines_of_the_target_model_and_leaves_what_was_not_used()
    {
        var ledger = Ledger([Material(10, "400", "12000"), Material(11, "100", "3000", ("direction", "Return"), ("sourceMovementId", Id(10))), Material(12, "200", "6000")],
            [Close(20, "9000.00", [(10, "400"), (11, "100")], [Output(30, "9000.00")])]);

        Assert.Empty(ledger.Pending);
        Assert.Equal((500m, 15000m, 9000m, 6000m, 0m), (ledger.Orders[0].IssuedKg, ledger.Orders[0].Material, ledger.Orders[0].Closed, ledger.Orders[0].Left, ledger.Orders[0].Rounding));
        var day = new DateOnly(2026, 12, 24);
        var model = Flow.From([new(Id(9), Kind.Entry, day, Id(8), 600m, 18000m, ManufacturingStockClassV1.Production), new(Id(10), Kind.Issue, day, Id(8), 500m, 15000m, OrderId: Order),
            new(Id(20), Kind.Output, day, Id(7), 480m, 9000m, OrderId: Order)], [], []);
        foreach (var role in Enum.GetValues<Role>()) Assert.Equal(model.Balance(role), Balance(ledger, role));
        Assert.Equal((6000m, 9000m, -15000m), (Balance(ledger, Role.WorkInProgress), Balance(ledger, Role.FinishedGoods), Balance(ledger, Role.ProductionStock)));
    }

    [Fact]
    public void Semi_finished_steel_stays_in_progress_until_the_order_that_used_it_is_closed()
    {
        var first = Material(10, "600", "18000");
        var made = Close(20, "18000.00", [(10, "600")], [Output(30, "18000.00", "SemiFinished")]);
        var ledger = Ledger([first], [made]);
        Assert.Equal((0m, 18000m, 18000m, 0m), (ledger.LeftInOrders, ledger.SemiFinished, Balance(ledger, Role.WorkInProgress), Balance(ledger, Role.FinishedGoods)));

        var used = Material(11, "600", "18000", ("accountClass", "SemiFinished"), ("orderId", Other));
        ledger = Ledger([first, used], [made]);
        Assert.Equal((18000m, 0m, 18000m), (ledger.LeftInOrders, ledger.SemiFinished, Balance(ledger, Role.WorkInProgress)));

        ledger = Ledger([first, used], [made, Close(21, "18000.00", [(11, "600")], [Output(31, "18000.00")], ("orderId", Other))]);
        Assert.Equal((0m, 0m, 0m, 18000m), (ledger.LeftInOrders, ledger.SemiFinished, Balance(ledger, Role.WorkInProgress), Balance(ledger, Role.FinishedGoods)));
        Assert.Empty(ledger.Pending);
    }

    [Fact]
    public void A_higher_revision_replaces_the_earlier_one_in_any_order_and_a_reversed_close_counts_nothing()
    {
        var waiting = Material(10, "600", null); var known = Material(10, "600", "18000", ("revision", 2));
        var closed = Close(20, "18000.00", [(10, "600")], [Output(30, "18000.00")]);
        foreach (var facts in new[] { new[] { waiting, known }, [known, waiting] })
            Assert.Equal((18000m, 0), (Ledger(facts, []).Orders[0].Material, Ledger(facts, []).Pending.Count));

        var ledger = Ledger([waiting], [closed]);
        Assert.Equal([Flow.CostPending, Flow.MaterialCostPending], ledger.Orders[0].Reasons.Take(2));
        Assert.Contains(ProductionCostLedgerV1.LeftUnexplained, ledger.Orders[0].Reasons);
        Assert.Empty(ledger.Entries);

        ledger = Ledger([known], [closed, Close(20, "18000.00", [(10, "600")], [Output(30, "18000.00")], ("revision", 2), ("state", "Reversed"))]);
        Assert.Equal((18000m, 0m, 18000m), (ledger.LeftInOrders, Balance(ledger, Role.FinishedGoods), Balance(ledger, Role.WorkInProgress)));
    }

    /// <summary>A cost or a class that was known and is taken back is not silently unknown again: it waits as withdrawn, in any order of arrival.</summary>
    [Fact]
    public void A_known_cost_or_class_that_is_taken_back_waits_under_its_own_reason()
    {
        var known = Material(10, "600", "18000"); var closed = Close(20, "18000.00", [(10, "600")], [Output(30, "18000.00")]);
        foreach (var (back, reason) in new[] { (Material(10, "600", null, ("revision", 2)), ProductionCostLedgerV1.CostWithdrawn),
            (Material(10, "600", "18000", ("revision", 2), ("accountClass", "Unknown")), ProductionCostLedgerV1.ClassWithdrawn) })
        {
            foreach (var facts in new[] { new[] { known, back }, [back, known] })
            {
                var ledger = Ledger(facts, [closed]);
                Assert.Equal([reason, Flow.MaterialCostPending], ledger.Pending.Select(item => item.Reason));
                Assert.Empty(ledger.Entries);
            }
        }

        var cost = Material(10, "600", null, ("revision", 2));
        Assert.True(AccountingProductionCostRulesV1.Overview(Company, [known.ToJsonString(), cost.ToJsonString()], []).HasUnknownCost);
        var again = Ledger([known, cost, Material(10, "600", "17000", ("revision", 3))], []);
        Assert.Empty(again.Pending); Assert.Equal(17000m, again.Orders[0].Material);
    }

    [Theory]
    [InlineData("Trade", Flow.TransferNeeded)]
    [InlineData("FinishedPurchased", Flow.TransferNeeded)]
    [InlineData("Unknown", Flow.ClassUnknown)]
    [InlineData("FinishedProduced", Flow.ClassUnknown)]
    public void Steel_of_another_class_names_its_reason_and_gives_no_line_while_its_TL_stays_visible(string accountClass, string reason)
    {
        var ledger = Ledger([Material(10, "600", "18000", ("accountClass", accountClass))], [Close(20, "18000.00", [(10, "600")], [Output(30, "18000.00")])]);
        Assert.Empty(ledger.Entries);
        Assert.Equal([reason, Flow.MaterialCostPending], ledger.Pending.Select(item => item.Reason));
        Assert.Equal(18000m, ledger.Orders[0].Material);
    }

    [Fact]
    public void A_close_waits_for_the_class_of_its_output_a_scrap_account_and_an_input_that_did_not_arrive()
    {
        var steel = Material(10, "600", "18000");
        foreach (var accountClass in new[] { "Unknown", "Trade", "FinishedPurchased", "Production" })
            Assert.Equal(Flow.ClassUnknown, Only(Close(20, "18000.00", [(10, "600")], [Output(30, "18000.00", accountClass)])));
        foreach (var kind in new[] { "Stock", "SeparateExpense" })
            Assert.Equal(ProductionCostLedgerV1.ScrapAccountPending, Only(Close(20, "18000.00", [(10, "600")], [Output(30, "17000.00")], ("scrap", Scrap(kind, "1000.00")))));
        Assert.Equal(ProductionCostLedgerV1.InputMissing, Only(Close(20, "18000.00", [(10, "600"), (12, "5")], [Output(30, "18000.00")])));
        Assert.Equal(ProductionCostLedgerV1.InputMissing, Only(Close(20, "18000.00", [(10, "599")], [Output(30, "18000.00")])));
        // Two lines explain one kuruş of rounding and not two.
        Assert.Equal(ProductionCostLedgerV1.InputDifference, Only(Close(20, "17999.98", [(10, "600")], [Output(30, "17999.98")])));
        Assert.Empty(Ledger([steel], [Close(20, "17999.99", [(10, "600")], [Output(30, "17999.99")])]).Pending);
        Assert.Empty(Ledger([steel], [Close(20, "18000.00", [(10, "600")], [Output(30, "18000.00")], ("scrap", Scrap("LossOnly", null)))]).Pending);

        string Only(JsonObject close)
        {
            var ledger = Ledger([steel], [close]);
            Assert.Equal((2, 18000m), (ledger.Entries.Count, Balance(ledger, Role.WorkInProgress)));
            return Assert.Single(ledger.Pending).Reason;
        }
    }

    [Fact]
    public void The_customers_steel_has_kilos_and_no_value_and_kurus_roundings_are_shown_apart()
    {
        var customer = Material(12, "250", null, ("ownerKind", "Counterparty"), ("tlStatus", "NotOurs"));
        // 100/3 and 200/3 round to 33.33 and 66.67; the close gives out exactly 99.99.
        var ledger = Ledger([customer, Material(10, "1", "100", ("denominator", "3")), Material(11, "2", "200", ("denominator", "3"))],
            [Close(20, "99.99", [(10, "1"), (11, "2"), (12, "250")], [Output(30, "99.99")])]);
        Assert.Empty(ledger.Pending);
        Assert.Equal((3m, 250m, 100.00m, 0.01m, 0.01m), (ledger.Orders[0].IssuedKg, ledger.Orders[0].CustomerKg, ledger.Orders[0].Material, ledger.Orders[0].Rounding, ledger.Orders[0].Left));
        Assert.Equal((0.01m, -0.01m, 0.02m, -1.24m), (Kurus("1", "200"), -Kurus("1", "200"), Kurus("3", "200"), -Kurus("12351", "10000") - 0.00m));
    }

    [Fact]
    public void A_return_without_its_issue_waits_and_takes_the_class_of_that_issue_when_it_arrives()
    {
        var back = Material(11, "100", "3000", ("direction", "Return"), ("sourceMovementId", Id(10)), ("accountClass", "Unknown"));
        Assert.Equal(Flow.OriginalMissing, Assert.Single(Ledger([back], []).Pending).Reason);
        var ledger = Ledger([back, Material(10, "600", "18000")], []);
        Assert.Empty(ledger.Pending);
        Assert.Equal((15000m, -15000m), (Balance(ledger, Role.WorkInProgress), Balance(ledger, Role.ProductionStock)));
    }

    [Fact]
    public void The_day_is_the_working_day_and_otherwise_the_Istanbul_day()
    {
        var late = Material(10, "1", "10", ("occurredAtUtc", "2026-12-31T21:30:00Z"));
        Assert.Equal(new DateOnly(2027, 1, 1), Ledger([late], []).Entries[0].Day);
        late["businessDate"] = "2026-12-31";
        Assert.Equal(new DateOnly(2026, 12, 31), Ledger([late], []).Entries[0].Day);
    }

    [Fact]
    public void An_event_that_contradicts_itself_is_refused_and_unknown_fields_are_not()
    {
        var material = Material(10, "600", "18000"); material["recordedBy"] = Id(5).ToString();
        Assert.NotNull(Read(material).Material);
        (string, JsonNode?)[] badMaterial = [("companyId", Id(9)), ("revision", 0), ("direction", "Move"), ("direction", "Return"), ("sourceMovementId", Id(3)), ("quantityKg", "0"),
            ("quantityKg", "1.2345"), ("quantityKg", "-1"), ("quantityKg", "1,5"), ("tlStatus", "Waiting"), ("tlStatus", "NotOurs"), ("tlAmount", null), ("tlAmountRounded", "18000.0002"),
            ("tlAmountRounded", null), ("ownerKind", "Counterparty"), ("accountClass", "Steel"), ("origin", "Guess"), ("productId", Guid.Empty), ("occurredAtUtc", "2026-12-24T10:00:00+03:00")];
        foreach (var (key, value) in badMaterial) Refused(Material(10, "600", "18000", (key, value)));
        Refused(Material(10, "600", "18000", ("denominator", "0")));

        var close = Close(20, "18000.00", [(10, "600")], [Output(30, "18000.00")]);
        Assert.NotNull(Read(close).Output);
        (string, JsonNode?)[] badClose = [("inputTotalTl", "18000.01"), ("inputTotalTl", "18000.001"), ("costScope", "Full"), ("state", "Open"), ("inputs", new JsonArray()),
            ("outputs", new JsonArray()), ("outputs", new JsonArray(Output(30, "9000.00"), Output(30, "9000.00"))), ("scrap", null), ("scrap", Scrap("Stock", null)), ("scrap", Scrap("LossOnly", "0.00"))];
        foreach (var (key, value) in badClose) Refused(Close(20, "18000.00", [(10, "600")], [Output(30, "18000.00")], (key, value)));

        static void Refused(JsonObject body) => Assert.Equal("invalid_payload", Assert.Throws<OutboxPermanentFailureException>(() => Read(body)).Code);
    }

    [Fact]
    public void The_overview_puts_open_orders_first_and_its_totals_cover_the_ones_it_does_not_show()
    {
        var materials = Enumerable.Range(0, AccountingProductionCostRulesV1.MaxOrders + 1).Select(index => Material(1000 + index, "1", "10", ("orderId", Id(5000 + index)))).ToList();
        materials.Add(Material(10, "1", "10", ("occurredAtUtc", "2026-12-30T10:00:00Z")));
        var view = AccountingProductionCostRulesV1.Overview(Company, materials.Select(item => item.ToJsonString()), [Close(20, "10.00", [(10, "1")], [Output(30, "10.00")]).ToJsonString()]);
        Assert.Equal((AccountingProductionCostRulesV1.MaxOrders, true, "2010.00", false), (view.Orders.Count, view.HasMoreOrders, view.WorkInProgress, view.HasUnknownCost));
        Assert.DoesNotContain(view.Orders, order => order.OrderId == Order);
        Assert.True(AccountingProductionCostRulesV1.Overview(Company, [Material(10, "1", null).ToJsonString()], []).HasUnknownCost);
    }

    [Fact]
    public void A_revision_may_fill_in_the_cost_and_the_class_and_nothing_that_physically_happened()
    {
        var before = Material(10, "600", null, ("accountClass", "Unknown")).ToJsonString();
        Assert.True(Same(Material(10, "600.0", "18000", ("revision", 2))));
        foreach (var (key, value) in new (string, JsonNode?)[] { ("quantityKg", "601"), ("productId", Id(77)), ("labelId", Id(77)), ("ownerId", Id(77)) })
            Assert.False(Same(Material(10, "600", "18000", ("revision", 2), (key, value))));
        Assert.False(AccountingProductionCostRulesV1.SamePhysicalMovement(Material(10, "600", "18000").ToJsonString(), Read(Material(10, "600", "18000", ("accountClass", "Trade"))).Material!));
        bool Same(JsonObject after) => AccountingProductionCostRulesV1.SamePhysicalMovement(before, Read(after).Material!);
    }

    private static decimal Kurus(string numerator, string denominator) => ProductionCostLedgerV1.Kurus(new(numerator, denominator));

    private static decimal Balance(ProductionCostLedgerV1 ledger, Role role) =>
        ledger.Entries.Sum(entry => (entry.Debit == role ? entry.Amount : 0m) - (entry.Credit == role ? entry.Amount : 0m));

    private static ProductionCostLedgerV1 Ledger(JsonObject[] materials, JsonObject[] closes) =>
        ProductionCostLedgerV1.From(materials.Select(item => Read(item).Material!), closes.Select(item => Read(item).Output!));

    private static (ProductionMaterialRecordedV1? Material, ProductionOutputCostRecordedV1? Output) Read(JsonObject body)
    {
        var context = new CompanyContext(); context.Set(Company);
        return AccountingProductionCostInboxConsumerV1.Read(new(AccountingProductionCostInboxV1.SourceName, Guid.NewGuid(), Company,
            body.ContainsKey("movementId") ? AccountingProductionCostInboxV1.MaterialEventType : AccountingProductionCostInboxV1.OutputEventType, 1, body.ToJsonString(),
            new DateTimeOffset(2026, 12, 24, 10, 0, 0, TimeSpan.Zero), "SENTETIK", null), context);
    }

    private static JsonObject Material(int movement, string kg, string? tl, params (string Key, JsonNode? Value)[] changes)
    {
        var denominator = changes.FirstOrDefault(change => change.Key == "denominator").Value?.GetValue<string>() ?? "1";
        var rounded = tl is null || denominator == "0" ? null : (decimal.Parse(tl, CultureInfo.InvariantCulture) / decimal.Parse(denominator, CultureInfo.InvariantCulture)).ToString("0.0000", CultureInfo.InvariantCulture);
        var body = new JsonObject
        {
            ["companyId"] = Company, ["orderId"] = Order, ["movementId"] = Id(movement), ["revision"] = 1, ["direction"] = "Issue", ["sourceMovementId"] = null,
            ["labelId"] = Id(movement + 100000), ["productId"] = Id(8), ["locationId"] = Id(6), ["ownerKind"] = "Company", ["ownerId"] = Owner, ["quantityKg"] = kg,
            ["tlStatus"] = tl is null ? "Waiting" : "Known", ["tlAmount"] = tl is null ? null : new JsonObject { ["numerator"] = tl, ["denominator"] = denominator },
            ["tlAmountRounded"] = rounded ?? (tl is null ? null : "0.0000"), ["accountClass"] = "Production", ["origin"] = "Period",
            ["occurredAtUtc"] = "2026-12-24T10:00:00Z", ["correlationId"] = "SENTETIK",
        };
        return Apply(body, changes);
    }

    private static JsonObject Close(int generation, string total, (int Movement, string Kg)[] inputs, JsonObject[] outputs, params (string Key, JsonNode? Value)[] changes) => Apply(new JsonObject
    {
        ["companyId"] = Company, ["orderId"] = Order, ["generationId"] = Id(generation), ["revision"] = 1, ["state"] = "Recognized", ["costScope"] = "MaterialOnly", ["inputTotalTl"] = total,
        ["inputs"] = new JsonArray([.. inputs.Select(input => new JsonObject { ["movementId"] = Id(input.Movement), ["direction"] = "Issue", ["quantityKg"] = input.Kg })]),
        ["outputs"] = new JsonArray([.. outputs]), ["scrap"] = new JsonArray(), ["consumedTlDifference"] = "0.00", ["occurredAtUtc"] = "2026-12-24T12:00:00Z", ["correlationId"] = "SENTETIK",
    }, changes);

    private static JsonObject Output(int id, string tl, string accountClass = "FinishedProduced") => new()
    {
        ["outputId"] = Id(id), ["movementId"] = Id(id + 1000), ["labelId"] = Id(id + 2000), ["productId"] = Id(7), ["accountClass"] = accountClass, ["quantityKg"] = "480", ["tlAmount"] = tl,
    };

    private static JsonArray Scrap(string kind, string? tl) => new(new JsonObject { ["kind"] = kind, ["quantityKg"] = "20", ["tlAmount"] = tl });

    private static JsonObject Apply(JsonObject body, (string Key, JsonNode? Value)[] changes)
    {
        foreach (var (key, value) in changes.Where(change => change.Key != "denominator")) body[key] = value?.DeepClone();
        return body;
    }

    private static Guid Id(int value) => new(value, 0x5272, 0x4000, 0x80, 0, 0, 0, 0, 0, 0, 1);
}
