using System.Text.Json.Nodes;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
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
