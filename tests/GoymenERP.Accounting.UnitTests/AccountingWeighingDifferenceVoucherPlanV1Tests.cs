using System.Text.Json.Nodes;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Plan = GoymenERP.Modules.Accounting.Application.AccountingWeighingDifferenceVoucherPlanV1;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>SENTETIK: the pure voucher plan of a weighing-difference entry and of its reversal.</summary>
public sealed class AccountingWeighingDifferenceVoucherPlanV1Tests
{
    private static readonly Guid Company = Guid.NewGuid(), EventId = Guid.NewGuid(), Movement = Guid.NewGuid(), Tl = SettingsCurrencyIdentitiesV1.TurkishLira;
    private static readonly DateOnly SaleDay = new(2026, 11, 10), CancelDay = new(2026, 12, 2);

    [Theory]
    [InlineData("4", "30", "1", "120", "1", 120.00)]
    [InlineData("4", "100", "3", "400", "3", 133.33)]
    [InlineData("2", "100", "3", "200", "3", 66.67)]
    public void A_valued_entry_debits_stock_and_credits_its_counter_key_once_rounded(string kg, string unitTop, string unitBottom, string top, string bottom,
        double expected)
    {
        var plan = Plan.From(Valued(kg, unitTop, unitBottom, top, bottom), Tl, 2);

        Assert.Null(plan.WaitingReason);
        Assert.Equal(SaleDay, plan.VoucherDate);
        Assert.Equal([(Plan.StockKey, AccountingSourceDocumentSidesV1.Debit, (decimal)expected), (Plan.CounterKey, AccountingSourceDocumentSidesV1.Credit, (decimal)expected)],
            plan.Lines.Select(line => (line.MappingKey, line.Side, line.Amount)));
        Assert.Equal(new AccountingInventoryCostRatioV1(top, bottom), plan.Rounding!.ExactSignedAmount);
    }

    [Fact]
    public void Another_currency_and_an_amount_below_one_kurus_make_no_line_and_say_why()
    {
        var foreign = Plan.From(Valued("4", "30", "1", "120", "1"), Guid.NewGuid(), 2);
        var tiny = Plan.From(Valued("0.001", "4", "1", "1", "250"), Tl, 2);

        Assert.Equal((AccountingFinanceMovementVoucherPlanV1.TlPending, 0), (foreign.WaitingReason, foreign.Lines.Count));
        Assert.Equal((Plan.RoundedZero, 0), (tiny.WaitingReason, tiny.Lines.Count));
        Assert.Equal("0.004", tiny.Rounding!.ExactSignedResidueText);
    }

    [Fact]
    public void A_reversal_mirrors_the_posted_voucher_with_its_own_amount_on_its_own_day()
    {
        var original = Plan.From(Valued("4", "100", "3", "400", "3"), Tl, 2);

        var plan = Plan.From(Reversed(), new AccountingWeighingDifferenceOriginalV1(original.SourceDocumentId, true, Posted(original)));

        Assert.Null(plan.WaitingReason);
        Assert.Empty(plan.Lines); // Nothing for a mapping to answer: a mapping changed since then cannot move the reversal.
        Assert.Equal((CancelDay, original.SourceDocumentId), (plan.VoucherDate, plan.ReversesSourceDocumentId!.Value));
        Assert.NotEqual(original.SourceDocumentId, plan.SourceDocumentId);
        Assert.Equal([new(StockAccount, AccountingSourceDocumentSidesV1.Credit, 133.33m), new(CounterAccount, AccountingSourceDocumentSidesV1.Debit, 133.33m)],
            plan.ReversalLines);
        Assert.Throws<ArgumentException>(() => Plan.From(Reversed(), new AccountingWeighingDifferenceOriginalV1(original.SourceDocumentId, true,
            [new(Guid.Empty, AccountingSourceDocumentSidesV1.Debit, 133.33m)])));
    }

    private static readonly Guid StockAccount = Guid.NewGuid();
    private static readonly Guid CounterAccount = Guid.NewGuid();

    private static AccountingWeighingDifferencePostedLineV1[] Posted(Plan plan) =>
        [.. plan.Lines.Select(line => new AccountingWeighingDifferencePostedLineV1(line.MappingKey == Plan.StockKey ? StockAccount : CounterAccount, line.Side, line.Amount))];

    [Fact]
    public void A_reversal_waits_while_its_original_is_missing_or_not_posted_and_never_takes_back_another_entry()
    {
        var original = Plan.From(Valued("4", "30", "1", "120", "1"), Tl, 2);
        var draft = new AccountingWeighingDifferenceOriginalV1(original.SourceDocumentId, false, Posted(original));

        Assert.All(new[] { Plan.From(Reversed(), null), Plan.From(Reversed(), draft) },
            plan => Assert.Equal((Plan.OriginalPending, 0), (plan.WaitingReason, plan.Lines.Count + plan.ReversalLines.Count)));
        Assert.Throws<ArgumentException>(() => Plan.From(Reversed(), draft with { SourceDocumentId = Guid.NewGuid(), IsPosted = true }));
    }

    [Fact]
    public void One_entry_line_is_one_document_under_a_new_event_or_version_and_another_line_is_another()
    {
        var first = Valued("4", "30", "1", "120", "1");
        var id = Plan.From(first, Tl, 2).SourceDocumentId;

        Assert.Equal(id, Plan.From(first with { EventId = Guid.NewGuid(), EntryVersion = 9 }, Tl, 2).SourceDocumentId);
        Assert.NotEqual(id, Plan.From(first with { EntryMovementLineNumber = 2 }, Tl, 2).SourceDocumentId);
    }

    [Theory]
    [InlineData("amountRatio", "{\"numerator\":\"121\",\"denominator\":\"1\"}")]
    [InlineData("amountRatio", "null")]
    [InlineData("unitCostRatio", "{\"numerator\":\"0\",\"denominator\":\"1\"}")]
    [InlineData("quantityKg", "0")]
    [InlineData("entryMovementLineNumber", "0")]
    [InlineData("entryVersion", "0")]
    [InlineData("saleDate", "\"0001-01-01\"")]
    [InlineData("recordedBy", "\" \"")]
    [InlineData("shipmentId", "\"00000000-0000-0000-0000-000000000000\"")]
    public void An_entry_that_contradicts_itself_or_misses_a_fact_is_refused_for_good(string field, string value)
    {
        var body = ValuedBody("4", "30", "1", "120", "1");
        body[field] = JsonNode.Parse(value);

        Assert.Equal("invalid_payload", Assert.Throws<OutboxPermanentFailureException>(() =>
            AccountingWeighingDifferenceEventsV1.ReadValued(Envelope(AccountingWeighingDifferenceEventsV1.Valued, body), Context(Company))).Code);
    }

    [Fact]
    public void Display_amounts_may_be_missing_but_another_company_or_event_type_is_refused()
    {
        var body = ValuedBody("4", "100", "3", "400", "3");
        body["unitCostTl"] = null;
        body["amountTl"] = null;
        var valued = Envelope(AccountingWeighingDifferenceEventsV1.Valued, body);

        Assert.Equal(4m, AccountingWeighingDifferenceEventsV1.ReadValued(valued, Context(Company)).QuantityKg);
        Assert.Equal("company_context_mismatch", Assert.Throws<OutboxPermanentFailureException>(() =>
            AccountingWeighingDifferenceEventsV1.ReadValued(valued, Context(Guid.NewGuid()))).Code);
        Assert.Equal("unsupported_event", Assert.Throws<OutboxPermanentFailureException>(() =>
            AccountingWeighingDifferenceEventsV1.ReadReversed(valued, Context(Company))).Code);
    }

    [Theory]
    [InlineData("originalEventId")]
    [InlineData("reversalMovementId")]
    public void A_reversal_without_its_original_event_or_movement_is_refused(string field)
    {
        var body = ReversedBody();
        body[field] = Guid.Empty.ToString();

        Assert.Equal("invalid_payload", Assert.Throws<OutboxPermanentFailureException>(() =>
            AccountingWeighingDifferenceEventsV1.ReadReversed(Envelope(AccountingWeighingDifferenceEventsV1.Reversed, body), Context(Company))).Code);
    }

    /// <summary>The two example payloads Inventory gave for its events: kg and ratios are text, the user id has no promised format.</summary>
    [Fact]
    public void The_examples_of_the_Inventory_owner_are_read_as_one_entry_and_its_reversal()
    {
        const string entry = """
            "companyId":"aaaaaaaa-0000-4000-8000-000000000001","entryMovementId":"22222222-0000-4000-8000-000000000001","entryMovementLineNumber":1,
            "entryVersion":1,"shipmentId":"33333333-0000-4000-8000-000000000001","quantityKg":"40","currencyId":"44444444-0000-4000-8000-0000000000ff",
            "amountRatio":{"numerator":"1200","denominator":"1"},"amountTl":1200,
            """;
        var company = Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001");
        var valued = AccountingWeighingDifferenceEventsV1.ReadValued(Example(AccountingWeighingDifferenceEventsV1.Valued, 1, entry + """
            "eventId":"11111111-0000-4000-8000-000000000001","productId":"44444444-0000-4000-8000-000000000001","labelId":"55555555-0000-4000-8000-000000000001",
            "unitCostRatio":{"numerator":"30","denominator":"1"},"unitCostTl":30.0000,"averageAsOf":"2026-12-23T08:00:00+00:00","averageLedgerVersion":1,
            "saleDate":"2026-12-23","completionId":null,"recordedBy":"SENTETIK-user-1","completedBy":null
            """), Context(company));
        var reversed = AccountingWeighingDifferenceEventsV1.ReadReversed(Example(AccountingWeighingDifferenceEventsV1.Reversed, 2, entry + """
            "eventId":"11111111-0000-4000-8000-000000000002","originalEventId":"11111111-0000-4000-8000-000000000001",
            "reversalMovementId":"22222222-0000-4000-8000-000000000002","reversedOn":"2026-12-23","reversedBy":"SENTETIK-user-2"
            """), Context(company));

        var plan = Plan.From(valued, valued.CurrencyId, 2);
        Assert.Equal([1200m, 1200m], plan.Lines.Select(line => line.Amount));
        Assert.Equal(plan.SourceDocumentId, Plan.From(reversed, new(plan.SourceDocumentId, true, Posted(plan))).ReversesSourceDocumentId);

        WorkInboxEventV1 Example(string type, int number, string body) => new(AccountingWeighingDifferenceEventsV1.SourceName,
            Guid.Parse($"11111111-0000-4000-8000-{number:D12}"), company, type, 1, "{" + body + "}", new DateTimeOffset(2026, 12, 23, 9, 0, 0, TimeSpan.Zero), "SENTETIK", null);
    }

    [Fact]
    public void A_held_entry_keeps_the_identity_of_its_later_voucher_and_its_own_day()
    {
        var entry = Envelope(AccountingWeighingDifferenceEventsV1.Valued, ValuedBody("4", "30", "1", "120", "1"));
        var back = Envelope(AccountingWeighingDifferenceEventsV1.Reversed, ReversedBody());
        var (held, taken) = (AccountingStockEventHoldV1.Read(entry, Context(Company)), AccountingStockEventHoldV1.Read(back, Context(Company)));
        Assert.Equal(Plan.From(Valued("4", "30", "1", "120", "1"), Tl, 2).SourceDocumentId, held.SourceDocumentId);
        Assert.Equal(Plan.From(Reversed(), null).SourceDocumentId, taken.SourceDocumentId);

        var json = AccountingStockEventHoldV1.Freeze(entry);
        Assert.Equal(new DateOnly(2026, 11, 10), AccountingPeriodWaitsRulesV1.Day(held.DocumentKind, json, Company, held.SourceDocumentId));
        Assert.Equal(new DateOnly(2026, 12, 2), AccountingPeriodWaitsRulesV1.Day(taken.DocumentKind, AccountingStockEventHoldV1.Freeze(back), Company, taken.SourceDocumentId));
        Assert.Null(AccountingPeriodWaitsRulesV1.Day(held.DocumentKind, json, Guid.NewGuid(), held.SourceDocumentId));
        Assert.Null(AccountingPeriodWaitsRulesV1.Day(held.DocumentKind, json, Company, taken.SourceDocumentId));
        foreach (var broken in new[] { null, "", "{", "{}", "null" })
            Assert.Null(AccountingPeriodWaitsRulesV1.Day(held.DocumentKind, broken, Company, held.SourceDocumentId));
    }

    [Fact]
    public void A_recorder_that_is_no_user_is_written_as_not_stated_and_never_as_a_person()
    {
        var body = ValuedBody("4", "30", "1", "120", "1");
        body["recordedBy"] = "SENTETIK-user-1";
        Assert.Equal(AccountingStockEventHoldV1.RecorderNotStated,
            AccountingStockEventHoldV1.Read(Envelope(AccountingWeighingDifferenceEventsV1.Valued, body), Context(Company)).RecordedBy);
    }

    [Fact]
    public void A_return_sent_back_and_its_cancellation_are_two_documents_on_their_own_company_day()
    {
        var sent = AccountingStockEventHoldV1.Read(Envelope(AccountingStockEventHoldInboxV1.SentBack, SendBackBody(null)), Context(Company));
        var undone = AccountingStockEventHoldV1.Read(Envelope(AccountingStockEventHoldInboxV1.SendingCancelled, SendBackBody(Guid.NewGuid())), Context(Company));
        Assert.Equal((Movement, Movement, 1L), (sent.SourceId, undone.SourceId, undone.SourceVersion));
        Assert.NotEqual(sent.SourceDocumentId, undone.SourceDocumentId);
        // 31 December 22:30 UTC is already 1 January in the company's day.
        Assert.Equal((new DateOnly(2027, 1, 1), AccountingStockEventHoldV1.RecorderNotStated), (sent.Day, sent.RecordedBy));
        Assert.Equal(AccountingStockEventHoldInboxV1.Subscriptions.Count, AccountingStockEventHoldInboxV1.Subscriptions.Distinct().Count());

        var other = SendBackBody(null); other["quantityKg"] = "0";
        foreach (var (type, body) in new[] { (AccountingStockEventHoldInboxV1.SentBack, SendBackBody(Guid.NewGuid())),
            (AccountingStockEventHoldInboxV1.SendingCancelled, SendBackBody(null)), (AccountingStockEventHoldInboxV1.SentBack, other) })
            Assert.Equal("invalid_payload", Assert.Throws<OutboxPermanentFailureException>(() => AccountingStockEventHoldV1.Read(Envelope(type, body), Context(Company))).Code);
        Assert.Equal("company_context_mismatch", Assert.Throws<OutboxPermanentFailureException>(() =>
            AccountingStockEventHoldV1.Read(Envelope(AccountingStockEventHoldInboxV1.SentBack, SendBackBody(null)), Context(Guid.NewGuid()))).Code);
    }

    private static JsonObject SendBackBody(Guid? cancelled) => new()
    {
        ["companyId"] = Company, ["sendBackId"] = Movement, ["customerReturnId"] = Guid.NewGuid(), ["sourceShipmentId"] = Guid.NewGuid(),
        ["inventoryMovementId"] = Guid.NewGuid(), ["returnMovementId"] = Guid.NewGuid(), ["cancelledMovementId"] = cancelled, ["quantityKg"] = "40",
        ["tlUnitCostPerKg"] = null, ["tlAmount"] = null, ["occurredAtUtc"] = "2026-12-31T22:30:00+00:00", ["correlationId"] = "SENTETIK",
    };

    private static AccountingWeighingDifferenceValuedEventV1 Valued(string kg, string unitTop, string unitBottom, string top, string bottom) =>
        AccountingWeighingDifferenceEventsV1.ReadValued(
            Envelope(AccountingWeighingDifferenceEventsV1.Valued, ValuedBody(kg, unitTop, unitBottom, top, bottom)), Context(Company));

    private static AccountingWeighingDifferenceReversedEventV1 Reversed() => AccountingWeighingDifferenceEventsV1.ReadReversed(
        Envelope(AccountingWeighingDifferenceEventsV1.Reversed, ReversedBody()), Context(Company));

    private static JsonObject ValuedBody(string kg, string unitTop, string unitBottom, string top, string bottom) => new()
    {
        ["eventId"] = EventId, ["companyId"] = Company, ["entryMovementId"] = Movement, ["entryMovementLineNumber"] = 1, ["entryVersion"] = 1,
        ["shipmentId"] = Guid.NewGuid(), ["productId"] = Guid.NewGuid(), ["labelId"] = Guid.NewGuid(), ["quantityKg"] = JsonNode.Parse(kg),
        ["unitCostRatio"] = new JsonObject { ["numerator"] = unitTop, ["denominator"] = unitBottom },
        ["amountRatio"] = new JsonObject { ["numerator"] = top, ["denominator"] = bottom },
        ["currencyId"] = Tl, ["saleDate"] = "2026-11-10", ["recordedBy"] = Guid.NewGuid().ToString("D"),
    };

    private static JsonObject ReversedBody() => new()
    {
        ["eventId"] = EventId, ["companyId"] = Company, ["entryMovementId"] = Movement, ["entryMovementLineNumber"] = 1, ["entryVersion"] = 2,
        ["originalEventId"] = Guid.NewGuid(), ["reversalMovementId"] = Guid.NewGuid(), ["shipmentId"] = Guid.NewGuid(), ["quantityKg"] = 4,
        ["currencyId"] = Tl, ["reversedOn"] = "2026-12-02", ["reversedBy"] = Guid.NewGuid().ToString("D"),
    };

    private static WorkInboxEventV1 Envelope(string type, JsonObject body) => new(AccountingWeighingDifferenceEventsV1.SourceName, EventId, Company, type, 1,
        body.ToJsonString(), new DateTimeOffset(2026, 12, 2, 9, 0, 0, TimeSpan.Zero), "SENTETIK-correlation", null);

    private static CompanyContext Context(Guid company)
    {
        var context = new CompanyContext();
        context.Set(company);
        return context;
    }
}
