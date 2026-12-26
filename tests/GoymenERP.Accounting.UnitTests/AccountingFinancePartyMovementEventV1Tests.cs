using System.Text.Json.Nodes;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Inbox;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>AG-078: Finance's own serialised SENTETIK samples are read field by field; an inconsistent event is never guessed.</summary>
public sealed class AccountingFinancePartyMovementEventV1Tests
{
    private const string Receipt = """{"eventId":"aaaaaaaa-0000-4000-8000-000000000001","companyId":"aaaaaaaa-0000-4000-8000-000000000002","sourceKind":"receipt","sourceId":"aaaaaaaa-0000-4000-8000-000000000010","sourceVersion":"2","partyId":"aaaaaaaa-0000-4000-8000-000000000003","companyAccountId":"aaaaaaaa-0000-4000-8000-000000000004","treasury":{"kind":"Bank","accountId":"aaaaaaaa-0000-4000-8000-000000000005"},"money":{"amount":"1000.00","currencyId":"9e60dcf0-f4bd-5bca-b464-f9a2db98e31a"},"tlEquivalent":{"state":"NotApplicable","amount":"1000.00"},"economicDay":"2026-12-22","recordedAtUtc":"2026-12-22T09:00:00+00:00","recordedBy":"SENTETIK-recorder","profile":{"profileId":"SENTETIK-profile","version":"4"},"reversesSourceId":null,"reversesSourceVersion":null}""";
    private const string Reversal = """{"eventId":"aaaaaaaa-0000-4000-8000-000000000011","companyId":"aaaaaaaa-0000-4000-8000-000000000002","sourceKind":"receipt","sourceId":"aaaaaaaa-0000-4000-8000-000000000012","sourceVersion":"1","partyId":"aaaaaaaa-0000-4000-8000-000000000003","companyAccountId":"aaaaaaaa-0000-4000-8000-000000000004","treasury":{"kind":"Bank","accountId":"aaaaaaaa-0000-4000-8000-000000000005"},"money":{"amount":"1000.00","currencyId":"9e60dcf0-f4bd-5bca-b464-f9a2db98e31a"},"tlEquivalent":{"state":"NotApplicable","amount":"1000.00"},"economicDay":"2026-12-23","recordedAtUtc":"2026-12-23T09:00:00+00:00","recordedBy":"SENTETIK-approver","profile":{"profileId":"SENTETIK-profile","version":"4"},"reversesSourceId":"aaaaaaaa-0000-4000-8000-000000000010","reversesSourceVersion":"2"}""";
    private const string Payment = """{"eventId":"aaaaaaaa-0000-4000-8000-000000000021","companyId":"aaaaaaaa-0000-4000-8000-000000000002","sourceKind":"payment","sourceId":"aaaaaaaa-0000-4000-8000-000000000020","sourceVersion":"3","partyId":"aaaaaaaa-0000-4000-8000-000000000003","companyAccountId":"aaaaaaaa-0000-4000-8000-000000000004","treasury":{"kind":"Cash","accountId":"aaaaaaaa-0000-4000-8000-000000000006"},"money":{"amount":"250.25","currencyId":"aaaaaaaa-0000-4000-8000-000000000099"},"tlEquivalent":{"state":"Pending","amount":null},"economicDay":"2026-12-22","recordedAtUtc":"2026-12-22T09:00:00+00:00","recordedBy":"SENTETIK-recorder","profile":{"profileId":"SENTETIK-profile","version":"4"},"reversesSourceId":null,"reversesSourceVersion":null}""";
    private const string Cheque = """{"eventId":"aaaaaaaa-0000-4000-8000-000000000031","companyId":"aaaaaaaa-0000-4000-8000-000000000002","sourceKind":"customer-instrument","sourceId":"aaaaaaaa-0000-4000-8000-000000000030","sourceVersion":"2","partyId":"aaaaaaaa-0000-4000-8000-000000000003","companyAccountId":"aaaaaaaa-0000-4000-8000-000000000004","treasury":{"kind":"Bank","accountId":"aaaaaaaa-0000-4000-8000-000000000005"},"money":{"amount":"10000.00","currencyId":"9e60dcf0-f4bd-5bca-b464-f9a2db98e31a"},"tlEquivalent":{"state":"NotApplicable","amount":"10000.00"},"economicDay":"2026-12-05","recordedAtUtc":"2026-12-22T09:00:00+00:00","recordedBy":"SENTETIK-recorder","profile":{"profileId":"SENTETIK-cheque-profile","version":"1"},"reversesSourceId":null,"reversesSourceVersion":null,"instrument":{"kind":"Cheque","fromStatus":"InPortfolio","toStatus":"Collected","dueOn":"2026-12-31","collectionSourceId":"aaaaaaaa-0000-4000-8000-000000000032","endorseePartyId":null,"endorseeCompanyAccountId":null}}""";
    private const string Offset = """{"eventId":"aaaaaaaa-0000-4000-8000-000000000041","companyId":"aaaaaaaa-0000-4000-8000-000000000002","sourceKind":"party-offset","sourceId":"aaaaaaaa-0000-4000-8000-000000000040","sourceVersion":"2","partyId":"aaaaaaaa-0000-4000-8000-000000000003","companyAccountId":"aaaaaaaa-0000-4000-8000-000000000004","treasury":null,"money":{"amount":"40.00","currencyId":"aaaaaaaa-0000-4000-8000-000000000099"},"tlEquivalent":{"state":"Pending","amount":null},"economicDay":"2026-12-22","recordedAtUtc":"2026-12-22T09:00:00+00:00","recordedBy":"SENTETIK-approver","profile":null,"reversesSourceId":null,"reversesSourceVersion":null,"offset":{"receivableOpenItemId":"aaaaaaaa-0000-4000-8000-000000000042","payableOpenItemId":"aaaaaaaa-0000-4000-8000-000000000043","realizedExchangeDifferenceIds":["aaaaaaaa-0000-4000-8000-000000000044"]}}""";

    [Theory]
    [InlineData("finance.party-receipt.recorded.v1", Receipt, "1000.00", "1000.00", "2026-12-22")]
    [InlineData("finance.party-receipt.reversed.v1", Reversal, "1000.00", "1000.00", "2026-12-23")]
    [InlineData("finance.party-payment.recorded.v1", Payment, "250.25", null, "2026-12-22")]
    [InlineData("finance.customer-instrument.moved.v1", Cheque, "10000.00", "10000.00", "2026-12-05")]
    [InlineData("finance.party-offset.approved.v1", Offset, "40.00", null, "2026-12-22")]
    public void Each_published_sample_is_read_and_a_pending_TL_amount_is_never_estimated(string type, string json, string amount,
        string? postable, string day)
    {
        var movement = Read(type, json);

        Assert.Equal((amount, postable, DateOnly.Parse(day, System.Globalization.CultureInfo.InvariantCulture)),
            (movement.Money!.Amount, movement.PostableTlAmount, movement.EconomicDay));
    }

    [Fact]
    public void The_status_step_profile_and_reversed_source_are_kept()
    {
        var cheque = Read("finance.customer-instrument.moved.v1", Cheque);
        var reversal = Read("finance.party-receipt.reversed.v1", Reversal);

        Assert.Equal(("InPortfolio", "Collected", "SENTETIK-cheque-profile"),
            (cheque.Instrument!.FromStatus, cheque.Instrument.ToStatus, cheque.Profile!.ProfileId));
        Assert.Equal((Guid.Parse("aaaaaaaa-0000-4000-8000-000000000010"), "2"), (reversal.ReversesSourceId, reversal.ReversesSourceVersion));
    }

    [Theory]
    [InlineData("sourceKind", "payment")]
    [InlineData("eventId", "aaaaaaaa-0000-4000-8000-0000000000ff")]
    [InlineData("companyId", "aaaaaaaa-0000-4000-8000-0000000000ff")]
    [InlineData("sourceVersion", "0")]
    [InlineData("reversesSourceId", "aaaaaaaa-0000-4000-8000-0000000000ff")]
    [InlineData("profile", null)]
    [InlineData("money", null)]
    [InlineData("tlEquivalent", null)]
    public void An_inconsistent_receipt_is_a_visible_permanent_failure(string key, string? value)
    {
        var node = JsonNode.Parse(Receipt)!.AsObject();
        node[key] = value;

        Assert.Equal("invalid_payload", Assert.Throws<OutboxPermanentFailureException>(() =>
            Read("finance.party-receipt.recorded.v1", node.ToJsonString())).Code);
    }

    [Fact]
    public void A_TL_amount_that_differs_from_the_money_and_an_unknown_event_type_are_refused()
    {
        var node = JsonNode.Parse(Receipt)!;
        node["tlEquivalent"]!["amount"] = "900.00";

        Assert.Equal("invalid_payload", Assert.Throws<OutboxPermanentFailureException>(() =>
            Read("finance.party-receipt.recorded.v1", node.ToJsonString())).Code);
        Assert.Equal("unsupported_event", Assert.Throws<OutboxPermanentFailureException>(() =>
            Read("finance.party-receipt.recorded.v2", Receipt)).Code);
    }

    [Fact]
    public void A_collected_cheque_is_one_document_on_its_own_day_and_its_receipt_event_plans_nothing()
    {
        var plan = AccountingFinanceMovementVoucherPlanV1.From(Read("finance.customer-instrument.moved.v1", Cheque))!;
        var again = AccountingFinanceMovementVoucherPlanV1.From(Read("finance.customer-instrument.moved.v1", Cheque))!;

        Assert.Equal((null, AccountingFinanceMovementVoucherPlanV1.DocumentId("customer-instrument", plan.SourceId, "2"), "2", new DateOnly(2026, 12, 5), "customer-instrument"),
            (plan.WaitingReason, plan.SourceDocumentId, plan.SourceVersion, plan.VoucherDate, plan.Purpose));
        Assert.Equal([("finance-debit", 1, 10000m, "InPortfolio-Collected"), ("finance-credit", 2, 10000m, "InPortfolio-Collected")],
            plan.Lines.Select(line => (line.MappingKey, line.Side, line.Amount, line.LinePurpose!)));
        Assert.All(plan.Lines, line => Assert.True(AccountingPostingAccountMappingPayloadV1.IsSelector(line.LinePurpose)));
        Assert.Equal(plan.SourceDocumentId, again.SourceDocumentId);
        Assert.Null(AccountingFinanceMovementVoucherPlanV1.From(Read("finance.party-receipt.recorded.v1", Receipt)));
    }

    /// <summary>1,000 cash receipt: cash debit, party credit. 480,000 bank payment: party debit, bank credit. A reversal mirrors on its day.</summary>
    [Theory]
    [InlineData("receipt", "Cash", "1000.00", "cash", 1, "party-cash-receipt")]
    [InlineData("payment", "Bank", "480000.00", "bank", 2, "party-payment")]
    [InlineData("payment", "Cash", "250.25", "cash", 2, "party-payment")]
    public void A_cash_receipt_and_a_party_payment_are_booked_and_their_reversal_mirrors_them_on_its_own_day(string kind, string treasury,
        string amount, string key, int side, string purpose)
    {
        var node = JsonNode.Parse(Receipt)!;
        node["sourceKind"] = kind;
        node["treasury"]!["kind"] = treasury;
        node["money"]!["amount"] = amount;
        node["tlEquivalent"]!["amount"] = amount;
        var booked = AccountingFinanceMovementVoucherPlanV1.From(Read($"finance.party-{kind}.recorded.v1", node.ToJsonString()))!;
        node["reversesSourceId"] = node["sourceId"]!.DeepClone();
        node["reversesSourceVersion"] = node["sourceVersion"]!.DeepClone();
        node["sourceId"] = "aaaaaaaa-0000-4000-8000-0000000000aa";
        node["economicDay"] = "2027-01-04";
        var reversed = AccountingFinanceMovementVoucherPlanV1.From(Read($"finance.party-{kind}.reversed.v1", node.ToJsonString()))!;
        var value = decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture);

        Assert.Equal([(key, side, value), ("party", 3 - side, value)], booked.Lines.Select(line => (line.MappingKey, line.Side, line.Amount)));
        Assert.Equal([(key, 3 - side, value), ("party", side, value)], reversed.Lines.Select(line => (line.MappingKey, line.Side, line.Amount)));
        Assert.Equal((purpose, purpose, booked.SourceId, new DateOnly(2027, 1, 4)),
            (booked.Purpose, reversed.Purpose, reversed.ReversesSourceId!.Value, reversed.VoucherDate));
        Assert.Equal((Guid.Parse("aaaaaaaa-0000-4000-8000-000000000005"), booked.TreasuryAccountId), (booked.TreasuryAccountId!.Value, reversed.TreasuryAccountId));
        Assert.NotEqual(booked.SourceDocumentId, reversed.SourceDocumentId);
    }

    /// <summary>A bank receipt is prepared by a person from Finance's record; booking its event too would post it twice. Its reversal is not dropped.</summary>
    [Fact]
    public void A_bank_receipt_stays_on_the_prepared_path_its_reversal_names_it_and_a_movement_without_its_account_is_refused()
    {
        Assert.Null(AccountingFinanceMovementVoucherPlanV1.From(Read("finance.party-receipt.recorded.v1", Receipt)));
        var reversal = Read("finance.party-receipt.reversed.v1", Reversal);
        var held = AccountingFinanceMovementVoucherPlanV1.From(reversal)!;
        Assert.NotNull(reversal.ReversesSourceId);
        Assert.Equal(("party-bank-receipt", reversal.ReversesSourceId), (held.Purpose, held.ReversesSourceId));

        var receipt = Read("finance.party-receipt.recorded.v1", Receipt);
        Assert.Throws<OutboxPermanentFailureException>(() => AccountingFinanceMovementVoucherPlanV1.From(receipt with { Treasury = null }));
        Assert.Throws<OutboxPermanentFailureException>(() =>
            AccountingFinanceMovementVoucherPlanV1.From(receipt with { Treasury = new("Card", Guid.NewGuid()) }));
        var pending = AccountingFinanceMovementVoucherPlanV1.From(receipt with
        {
            Treasury = new("Cash", Guid.NewGuid()), TlEquivalent = new("Pending", null),
        })!;
        Assert.Equal("finance_tl_pending", pending.WaitingReason);
        Assert.Empty(pending.Lines);
    }

    [Fact]
    public void A_movement_published_again_under_a_new_event_id_stays_one_document_and_another_version_or_source_does_not()
    {
        var cheque = Read("finance.customer-instrument.moved.v1", Cheque);
        Guid Document(AccountingFinancePartyMovementEventV1 movement) => AccountingFinanceMovementVoucherPlanV1.From(movement)!.SourceDocumentId;

        Assert.Equal(Document(cheque), Document(cheque with { EventId = Guid.NewGuid() }));
        Assert.Equal(Document(cheque), Document(cheque with { SourceVersion = "02" }));
        Assert.Equal(4, new[]
        {
            Document(cheque), Document(cheque with { SourceVersion = "3" }), Document(cheque with { SourceId = Guid.NewGuid() }),
            Document(cheque with { SourceKind = "given-instrument" }),
        }.Distinct().Count());
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    public void An_instrument_without_its_new_status_is_refused_by_the_plan_too(string? status)
    {
        var cheque = Read("finance.customer-instrument.moved.v1", Cheque);

        Assert.Equal("invalid_payload", Assert.Throws<OutboxPermanentFailureException>(() => AccountingFinanceMovementVoucherPlanV1.From(
            cheque with { Instrument = cheque.Instrument! with { ToStatus = status } })).Code);
        Assert.Throws<OutboxPermanentFailureException>(() => AccountingFinanceMovementVoucherPlanV1.From(cheque with { Instrument = null }));
    }

    [Fact]
    public void Each_status_step_selects_its_own_mapping_and_the_first_one_starts_from_new()
    {
        string Purpose(string? from, string to)
        {
            var node = JsonNode.Parse(Cheque)!;
            node["instrument"]!["fromStatus"] = from;
            node["instrument"]!["toStatus"] = to;
            return AccountingFinanceMovementVoucherPlanV1.From(Read("finance.customer-instrument.moved.v1", node.ToJsonString()))!
                .Lines[0].LinePurpose!;
        }

        Assert.Equal(["New-InPortfolio", "InPortfolio-Endorsed", "Endorsed-Bounced"],
            new[] { Purpose(null, "InPortfolio"), Purpose("InPortfolio", "Endorsed"), Purpose("Endorsed", "Bounced") });
    }

    [Fact]
    public void An_offset_reversal_mirrors_the_offset_on_its_own_day_and_a_pending_TL_amount_waits_without_lines()
    {
        var node = JsonNode.Parse(Offset)!;
        node["tlEquivalent"] = new JsonObject { ["state"] = "NotApplicable", ["amount"] = "40.00" };
        // FNS-D259: NotApplicable is accepted only for a TL movement; the sample's own currency is foreign.
        node["money"]!["currencyId"] = "9e60dcf0-f4bd-5bca-b464-f9a2db98e31a";
        var offset = AccountingFinanceMovementVoucherPlanV1.From(Read("finance.party-offset.approved.v1", node.ToJsonString()))!;
        node["sourceKind"] = "party-offset-reversal";
        node["economicDay"] = "2027-01-04";
        node["reversesSourceId"] = "aaaaaaaa-0000-4000-8000-000000000040";
        node["reversesSourceVersion"] = "2";
        var reversal = AccountingFinanceMovementVoucherPlanV1.From(Read("finance.party-offset.reversal-approved.v1", node.ToJsonString()))!;

        Assert.Equal([("finance-debit", 1, 40m), ("finance-credit", 2, 40m)],
            offset.Lines.Select(line => (line.MappingKey, line.Side, line.Amount)));
        Assert.Equal([("finance-debit", 2, 40m), ("finance-credit", 1, 40m)],
            reversal.Lines.Select(line => (line.MappingKey, line.Side, line.Amount)));
        Assert.Equal((offset.Purpose, new DateOnly(2027, 1, 4), offset.SourceId),
            (reversal.Purpose, reversal.VoucherDate, reversal.ReversesSourceId!.Value));

        var foreign = AccountingFinanceMovementVoucherPlanV1.From(Read("finance.party-offset.approved.v1", Offset))!;
        Assert.Equal("finance_tl_pending", foreign.WaitingReason);
        Assert.Empty(foreign.Lines);
    }

    /// <summary>One of the published SENTETIK samples by name, for the FNS-D259 foreign-currency cases.</summary>
    internal static string Sample(string name) => name switch
    {
        "Receipt" => Receipt, "Reversal" => Reversal, "Payment" => Payment, "Cheque" => Cheque, "Offset" => Offset,
        _ => throw new ArgumentOutOfRangeException(nameof(name)),
    };

    internal static AccountingFinancePartyMovementEventV1 ReadSample(string type, string json) => Read(type, json);

    private static AccountingFinancePartyMovementEventV1 Read(string type, string json)
    {
        var company = new CompanyContext();
        company.Set(Guid.Parse("aaaaaaaa-0000-4000-8000-000000000002"));
        var id = json.Contains("000000000011", StringComparison.Ordinal) ? "11" : json.Contains("000000000021", StringComparison.Ordinal) ? "21"
            : json.Contains("000000000031", StringComparison.Ordinal) ? "31" : json.Contains("000000000041", StringComparison.Ordinal) ? "41" : "01";
        return AccountingFinancePartyMovementEventV1.Read(new WorkInboxEventV1(AccountingFinancePartyMovementEventV1.SourceName,
            Guid.Parse($"aaaaaaaa-0000-4000-8000-0000000000{id}"), company.CompanyId, type, 1, json, DateTimeOffset.UnixEpoch, "SENTETIK", null),
            company);
    }
}
