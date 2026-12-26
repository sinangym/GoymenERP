using System.Text.Json.Nodes;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Inbox;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>AG-078: SENTETIK employee advance movements; one voucher plan per event, accounts left to the mapping.</summary>
public sealed class AccountingEmployeeAdvanceMovementEventV1Tests
{
    private const string Recorder = "bbbbbbbb-0000-4000-8000-0000000000aa";
    private const string Decider = "bbbbbbbb-0000-4000-8000-0000000000ab";
    private static readonly Guid Company = Guid.Parse("bbbbbbbb-0000-4000-8000-000000000001");
    private static readonly Guid Event = Guid.Parse("bbbbbbbb-0000-4000-8000-000000000002");
    private static readonly Guid Movement = Guid.Parse("bbbbbbbb-0000-4000-8000-000000000003");
    private static readonly Guid Lira = Guid.Parse("bbbbbbbb-0000-4000-8000-000000000004");

    [Theory]
    [InlineData(AccountingEmployeeAdvanceMovementEventV1.PaymentRecorded, "Payment", 1, 2)]
    [InlineData(AccountingEmployeeAdvanceMovementEventV1.RefundRecorded, "Refund", 2, 1)]
    public void A_payment_and_an_approved_refund_are_opposite_and_a_rejected_payment_is_mirrored_on_its_own_day(string type, string kind, int advance, int cash)
    {
        var recorded = Plan(type, Payload(kind));

        Assert.Equal([("employee-advance", advance, 750.5m), ("cash", cash, 750.5m)], recorded.Lines.Select(line => (line.MappingKey, line.Side, line.Amount)));
        var version = kind == "Payment" ? "1" : "2";
        Assert.Equal((AccountingFinanceMovementVoucherPlanV1.DocumentId("employee-advance", Movement, version), Movement, version, new DateOnly(2026, 12, 22), null),
            (recorded.SourceDocumentId, recorded.SourceId, recorded.SourceVersion, recorded.VoucherDate, recorded.ReversesSourceId));
        if (kind != "Payment") return;

        var rejected = Plan(AccountingEmployeeAdvanceMovementEventV1.RejectionReversed, Payload(kind, rejected: true));
        Assert.Equal([("employee-advance", cash, 750.5m), ("cash", advance, 750.5m)], rejected.Lines.Select(line => (line.MappingKey, line.Side, line.Amount)));
        Assert.NotEqual(recorded.SourceDocumentId, rejected.SourceDocumentId);
        Assert.Equal(("2", new DateOnly(2027, 1, 4), Movement), (rejected.SourceVersion, rejected.VoucherDate, rejected.ReversesSourceId!.Value));
    }

    [Fact]
    public void An_advance_in_another_currency_waits_without_lines_and_is_never_booked_as_TL()
    {
        var payload = Payload("Payment");
        payload["movement"]!["currencyId"] = Guid.NewGuid();

        var plan = Plan(AccountingEmployeeAdvanceMovementEventV1.PaymentRecorded, payload);

        Assert.Equal("finance_tl_pending", plan.WaitingReason);
        Assert.Empty(plan.Lines);
    }

    [Theory]
    [InlineData("kind", "Refund")]
    [InlineData("kind", "SENTETIK")]
    [InlineData("sourceKind", "Card")]
    [InlineData("amount", "0")]
    [InlineData("amount", null)]
    [InlineData("version", "2")]
    [InlineData("reversalOn", "2027-01-04")]
    [InlineData("treasuryAccountId", "00000000-0000-0000-0000-000000000000")]
    public void An_inconsistent_payment_is_a_visible_permanent_failure(string key, string? value)
    {
        var payload = Payload("Payment");
        payload["movement"]![key] = value;

        Assert.Equal("invalid_payload", Assert.Throws<OutboxPermanentFailureException>(() =>
            Plan(AccountingEmployeeAdvanceMovementEventV1.PaymentRecorded, payload)).Code);
    }

    /// <summary>A refund counts only when a second person approved it; a refund that was rejected never entered, so nothing is taken back.</summary>
    [Theory]
    [InlineData("version", "1")]
    [InlineData("status", "Recorded")]
    [InlineData("status", null)]
    [InlineData("decidedBy", null)]
    [InlineData("decidedBy", "SENTETIK")]
    [InlineData("decidedBy", Recorder)]
    [InlineData("reversalOn", "2027-01-04")]
    public void A_refund_nobody_else_approved_is_refused(string key, string? value)
    {
        var payload = Payload("Refund");
        payload["movement"]![key] = value;

        Assert.Equal("invalid_payload", Assert.Throws<OutboxPermanentFailureException>(() =>
            Plan(AccountingEmployeeAdvanceMovementEventV1.RefundRecorded, payload)).Code);
        Assert.Equal("invalid_payload", Assert.Throws<OutboxPermanentFailureException>(() =>
            Plan(AccountingEmployeeAdvanceMovementEventV1.RejectionReversed, Payload("Refund", rejected: true))).Code);
    }

    [Fact]
    public void A_rejection_without_its_day_another_company_and_an_unknown_event_are_refused()
    {
        var undated = Payload("Payment", rejected: true);
        undated["movement"]!["reversalOn"] = null;

        Assert.Equal("invalid_payload", Assert.Throws<OutboxPermanentFailureException>(() =>
            Plan(AccountingEmployeeAdvanceMovementEventV1.RejectionReversed, undated)).Code);
        Assert.Equal("company_context_mismatch", Assert.Throws<OutboxPermanentFailureException>(() =>
            Plan(AccountingEmployeeAdvanceMovementEventV1.PaymentRecorded, Payload("Payment"), Guid.NewGuid())).Code);
        Assert.Equal("unsupported_event", Assert.Throws<OutboxPermanentFailureException>(() =>
            Plan("finance.employee-advance.offset-recorded.v1", Payload("Payment"))).Code);
    }

    [Theory]
    [InlineData("0.00")]
    [InlineData("-5")]
    [InlineData(null)]
    public void An_advance_without_an_amount_above_zero_makes_no_line_and_waits(string? amount)
    {
        var currency = Guid.NewGuid();
        var movement = new AccountingEmployeeAdvanceMovementV1(Guid.NewGuid(), Guid.NewGuid(), 1, AccountingEmployeeAdvanceMovementEventV1.Payment, "Cash",
            Guid.NewGuid(), currency, amount, new(2026, 11, 10), null);

        var plan = AccountingFinanceMovementVoucherPlanV1.From(new AccountingEmployeeAdvanceMovementEventV1(Guid.NewGuid(), Guid.NewGuid(), movement), currency);

        Assert.Equal((AccountingFinanceMovementVoucherPlanV1.TlPending, 0), (plan.WaitingReason, plan.Lines.Count));
    }

    private static JsonObject Payload(string kind, bool rejected = false) => new()
    {
        ["eventId"] = Event,
        ["employeeId"] = Guid.NewGuid(),
        ["movement"] = new JsonObject
        {
            ["id"] = Movement, ["advanceId"] = Guid.NewGuid(), ["version"] = rejected || kind == "Refund" ? 2 : 1, ["kind"] = kind, ["sourceKind"] = "Cash",
            ["treasuryAccountId"] = Guid.NewGuid(), ["currencyId"] = Lira, ["amount"] = "750.50", ["occurredOn"] = "2026-12-22",
            ["reversalOn"] = rejected ? "2027-01-04" : null, ["accountingPending"] = true, ["recordedBy"] = Recorder,
            ["status"] = rejected ? "Rejected" : kind == "Refund" ? "Approved" : "Recorded", ["decidedBy"] = rejected || kind == "Refund" ? Decider : null,
        },
    };

    private static AccountingFinanceMovementVoucherPlanV1 Plan(string type, JsonObject payload, Guid? eventCompany = null)
    {
        var company = new CompanyContext();
        company.Set(Company);
        return AccountingFinanceMovementVoucherPlanV1.From(AccountingEmployeeAdvanceMovementEventV1.Read(new WorkInboxEventV1(
            AccountingFinancePartyMovementEventV1.SourceName, Event, eventCompany ?? Company, type, 1, payload.ToJsonString(),
            DateTimeOffset.UnixEpoch, "SENTETIK", null), company), Lira);
    }
}
