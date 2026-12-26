using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Application.Inbox;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>FNS-D150: the advance part of a movement goes to 340/159 and an allocation closes it. All data is SENTETIK.</summary>
public sealed partial class AccountingFinancePartyMovementInboxConsumerV1Tests
{
    private static readonly Guid Third = Guid.Parse("a7800000-0000-4000-8000-0000000000d3");

    /// <summary>Side 1 is debit. Lines are "key:side:amount" in the voucher's order; the first is the cash or bank line.</summary>
    [Theory]
    [InlineData(Payment, "supplier-advance", "100000.00", "100000.00", "bank:2:100000.00 supplier-advance:1:100000.00")]
    [InlineData(Payment, "supplier-payment", "100000.00", "40000.00", "bank:2:100000.00 party:1:60000.00 supplier-advance:1:40000.00")]
    [InlineData(Payment, "supplier-payment", "100000.00", "0", "bank:2:100000.00 party:1:100000.00")]
    [InlineData(Payment, "customer-advance-refund", "4000.00", "4000.00", "bank:2:4000.00 customer-advance:1:4000.00")]
    [InlineData(Receipt, "customer-receipt", "10000.00", "10000.00", "cash:1:10000.00 customer-advance:2:10000.00")]
    [InlineData(Receipt, "customer-receipt", "10000.00", "2500.00", "cash:1:10000.00 party:2:7500.00 customer-advance:2:2500.00")]
    public async Task The_advance_part_goes_to_its_own_account_and_the_rest_to_the_party(string type, string purpose, string amount, string advance, string lines)
    {
        var count = lines.Split(' ').Length;
        var rig = new Rig(new AccountingFinanceAccountAnswerV1(3, new Guid?[] { Debit, Credit, Third }[..count]));

        await rig.Consumer.HandleAsync(Advance(type, amount, purpose, advance), CancellationToken.None);

        var write = Assert.Single(rig.Writes);
        Assert.Equal(AccountingSourceDocumentAdmissionStatusV1.Admitted, write.Status);
        Assert.Equal(lines, string.Join(' ', write.Draft!.Lines.Select(line => FormattableString.Invariant($"{line.MappingKey}:{line.Side}:{line.Amount:0.00}"))));
        Assert.All(rig.Questions.Where(question => question.MappingKey is "supplier-advance" or "customer-advance"), question => Assert.Equal("party-advance", question.Purpose));
    }

    [Theory]
    [InlineData(Payment, "unspecified", null, "payment_purpose_pending")]
    [InlineData(Payment, "unspecified", "0", "payment_purpose_pending")]
    [InlineData(Payment, "SENTETIK-new", "0", "payment_purpose_pending")]
    [InlineData(Payment, "customer-receipt", "0", "payment_purpose_pending")]
    [InlineData(Payment, null, "0", "payment_purpose_pending")]
    [InlineData(Receipt, "supplier-payment", "0", "payment_purpose_pending")]
    [InlineData(Receipt, "supplier-advance-refund", "2500.00", "payment_purpose_pending")]
    [InlineData(Receipt, "receipt-under-review", "10000.00", "payment_purpose_pending")]
    [InlineData(Payment, "supplier-advance", null, "advance_amount_pending")]
    [InlineData(Payment, "customer-advance-refund", "40000.00", "advance_amount_pending")]
    public async Task An_unchosen_purpose_or_an_unknown_part_waits_and_makes_no_voucher(string type, string? purpose, string? advance, string reason)
    {
        var rig = new Rig(new AccountingFinanceAccountAnswerV1(3, [Debit, Credit]));

        await rig.Consumer.HandleAsync(Advance(type, "100000.00", purpose, advance), CancellationToken.None);

        var write = Assert.Single(rig.Writes);
        Assert.Equal((AccountingSourceDocumentAdmissionStatusV1.Waiting, reason), (write.Status, write.ReasonCode));
        Assert.Null(write.Draft);
        Assert.Empty(rig.Questions);
        Assert.Equal(write.Request.Finance, AccountingWaitingSourceDocumentV1.Thaw(write.WaitingRequestJson, Company, write.Request.SourceDocumentId)!.Finance);
    }

    /// <summary>A bank receipt or a cheque known to carry an advance is held, never booked wholly to the party; without one it goes on as before.</summary>
    [Theory]
    [InlineData("receipt", "2500.00", "advance_rule_pending")]
    [InlineData("receipt", "0", null)]
    [InlineData("receipt", null, null)]
    [InlineData("given-instrument", "40000.00", "advance_rule_pending")]
    [InlineData("given-instrument", "0", "admitted")]
    [InlineData("given-instrument", null, "admitted")]
    [InlineData("customer-instrument", "40000.00", "advance_rule_pending")]
    public async Task A_known_advance_without_a_written_rule_is_held_and_never_booked_to_the_party(string source, string? advance, string? reason)
    {
        var rig = new Rig(new AccountingFinanceAccountAnswerV1(3, [Debit, Credit]));
        var receipt = source == "receipt";
        var sent = Event(receipt ? Receipt : $"finance.{source}.moved.v1", source, "Bank", "100000.00");
        var json = sent.PayloadJson.TrimEnd()[..^1] + (advance is null ? "" : $",\"advanceAmount\":\"{advance}\"")
            + (receipt ? "" : ",\"instrument\":{\"fromStatus\":null,\"toStatus\":\"SENTETIK-step\"}") + "}";
        if (!receipt) json = json.Replace($"\"treasury\":{{\"kind\":\"Bank\",\"accountId\":\"{Treasury}\"}}", "\"treasury\":null", StringComparison.Ordinal);

        await rig.Consumer.HandleAsync(sent with
        {
            EventType = receipt ? Receipt : source == "given-instrument" ? AccountingFinancePartyMovementEventV1.GivenInstrumentMoved
                : AccountingFinancePartyMovementEventV1.CustomerInstrumentMoved, PayloadJson = json,
        }, CancellationToken.None);

        Assert.Equal(reason is null ? [] : new[] { reason }, rig.Writes.Select(write => write.ReasonCode));
        Assert.All(rig.Writes, write => Assert.Equal(reason == "admitted", write.Draft is not null));
    }

    private static readonly Guid Foreign = Guid.Parse("a7800000-0000-4000-8000-0000000000e1");
    private static readonly AccountingFinanceRateV1 SellingRate = new("35.0000", new(2026, 11, 7), "tcmb-forex-selling", AccountingFinanceRateV1.SettingsRate);

    /// <summary>FNS-D267: every line states the foreign amount and the rate exactly as Finance gave them; nothing is computed from them.</summary>
    [Fact]
    public async Task A_foreign_payment_with_its_rate_puts_the_foreign_amount_on_every_line()
    {
        var rig = new Rig(new AccountingFinanceAccountAnswerV1(3, [Debit, Credit]));

        await rig.Service.AdmitAsync(ForeignPayment(SellingRate));

        var draft = Assert.IsType<AccountingSourceDocumentVoucherDraftV1>(Assert.Single(rig.Writes).Draft);
        Assert.Equal(2, draft.Lines.Count);
        Assert.All(draft.Lines, line => Assert.Equal((35000m, new AccountingForeignAmountV1(Foreign, 1000m, 35m, new(2026, 11, 7),
            "tcmb-forex-selling", "settings-rate")), (line.Amount, line.Foreign)));
    }

    /// <summary>1,000 at 35 is 35,000 TL. Finance's TL is never corrected here: another figure waits instead of a draft nobody could approve.</summary>
    [Fact]
    public async Task A_foreign_payment_whose_TL_is_not_amount_times_rate_waits_without_a_draft()
    {
        var rig = new Rig(new AccountingFinanceAccountAnswerV1(3, [Debit, Credit]));

        await rig.Service.AdmitAsync(ForeignPayment(SellingRate with { Rate = "35.00002" }));

        var write = Assert.Single(rig.Writes);
        Assert.Equal((AccountingSourceDocumentAdmissionReasonsV1.FinanceRatePending, null), (write.ReasonCode, write.Draft));
    }

    /// <summary>A missing or unstorable rate part: no voucher, and the held content stays what the event said.</summary>
    [Theory]
    [InlineData(null, "tcmb-forex-selling", "settings-rate")]
    [InlineData("0", "tcmb-forex-selling", "settings-rate")]
    [InlineData("35.123456789", "tcmb-forex-selling", "settings-rate")]
    [InlineData("35", " ", "settings-rate")]
    [InlineData("35", "SENTETIK-a-rate-type-name-that-is-longer-than-the-column", "settings-rate")]
    [InlineData("35", "tcmb-forex-selling", "manual")]
    [InlineData("35", "tcmb-forex-selling", null)]
    public async Task A_foreign_payment_without_a_whole_rate_waits_and_keeps_its_held_content(string? rate, string? type, string? source)
    {
        var rig = new Rig(new AccountingFinanceAccountAnswerV1(3, [Debit, Credit]));

        await rig.Service.AdmitAsync(ForeignPayment(new(rate, new(2026, 11, 7), type, source)));
        await rig.Service.AdmitAsync(ForeignPayment(null));

        Assert.All(rig.Writes, write =>
        {
            Assert.Equal((AccountingSourceDocumentAdmissionReasonsV1.FinanceRatePending, "", null), (write.ReasonCode, write.Request.FunctionalTotals.Payable, write.Request.Finance!.Rate));
            Assert.Null(write.Draft);
        });
    }

    [Fact]
    public async Task A_rate_on_a_TL_payment_is_refused()
    {
        var rig = new Rig(new AccountingFinanceAccountAnswerV1(3, [Debit, Credit]));
        var offer = Read(Advance(Payment, "1000.00", "supplier-payment", "0"))!;

        var answer = await rig.Service.AdmitAsync(offer with { Finance = offer.Finance! with { Rate = SellingRate } });

        Assert.Equal(AccountingSourceDocumentAdmissionOutcomeV1.Refused, answer.Outcome);
        Assert.Empty(rig.Writes);
    }

    /// <summary>FNS-D249: a rejected payment is owed by exactly one of an employee and a party; both or neither is refused, not held.</summary>
    [Theory]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, true, false)]
    [InlineData(false, false, false)]
    public async Task A_rejected_expense_is_owed_by_exactly_one_debtor(bool employee, bool party, bool accepted)
    {
        const string kind = AccountingSourceDocumentKindsV1.RejectedExpenseReceivable;
        var rig = new Rig(new AccountingFinanceAccountAnswerV1(3, [Debit, Credit]));
        var offer = Read(Advance(Payment, "1000.00", "supplier-payment", "0"))!;

        var answer = await rig.Service.AdmitAsync(offer with
        {
            DocumentKind = kind, FinalizedVersion = 1, PartyId = party ? offer.PartyId : Guid.Empty,
            SourceDocumentId = AccountingFinanceMovementVoucherPlanV1.DocumentId(kind, offer.InvoiceId, "1"),
            IdempotencyKey = AccountingSourceDocumentKindsV1.FinanceMovementKey(kind, offer.InvoiceId, 1),
            Finance = new(null, null, null, null, null, null, null, EmployeeId: employee ? Third : null,
                RejectedPayment: new(offer.InvoiceId, "1", null, null, null, "Bank", Treasury, "SENTETIK")),
        });

        Assert.Equal(accepted, answer.Reason != AccountingSourceDocumentAdmissionReasonsV1.RequestInvalid);
        Assert.Equal(accepted ? 1 : 0, rig.Writes.Count);
    }

    /// <summary>A claim document without its claim, or with a claim of no lines, is refused with its reason; it never fails on a missing value.</summary>
    [Theory]
    [InlineData(AccountingSourceDocumentKindsV1.ExpenseClaimPayment, false)]
    [InlineData(AccountingSourceDocumentKindsV1.ExpenseClaimPayment, true)]
    [InlineData(AccountingSourceDocumentKindsV1.ExpenseClaimOffset, false)]
    public async Task A_claim_document_without_its_claim_is_refused(string kind, bool emptyClaim)
    {
        var rig = new Rig(new AccountingFinanceAccountAnswerV1(3, [Debit, Credit]));
        var offer = Read(Advance(Payment, "1000.00", "supplier-payment", "0"))!;
        var paid = kind == AccountingSourceDocumentKindsV1.ExpenseClaimPayment;

        var answer = await rig.Service.AdmitAsync(offer with
        {
            DocumentKind = kind, PartyId = Guid.Empty,
            SourceDocumentId = AccountingFinanceMovementVoucherPlanV1.DocumentId(kind, offer.InvoiceId, FormattableString.Invariant($"{offer.FinalizedVersion}")),
            IdempotencyKey = AccountingSourceDocumentKindsV1.FinanceMovementKey(kind, offer.InvoiceId, offer.FinalizedVersion),
            Finance = new(paid ? "cash" : null, paid ? Treasury : null, null, null, null, null, null, EmployeeId: Third,
                Expense: emptyClaim ? new(Third, []) : null),
        });

        Assert.Equal((AccountingSourceDocumentAdmissionOutcomeV1.Refused, AccountingSourceDocumentAdmissionReasonsV1.RequestInvalid), (answer.Outcome, answer.Reason));
        Assert.Empty(rig.Writes);
    }

    private static AccountingSourceDocumentAdmissionRequestV1 ForeignPayment(AccountingFinanceRateV1? rate)
    {
        var offer = Read(Advance(Payment, "1000.00", "supplier-payment", "0"))!;
        return offer with { CurrencyId = Foreign, FunctionalTotals = new("35000.00", "0", "0", "35000.00"), Finance = offer.Finance! with { Rate = rate } };
    }

    /// <summary>A foreign payment with a known TL amount: its part has no TL of its own, a whole advance has.</summary>
    [Theory]
    [InlineData("400.00", "finance_advance_tl_pending")]
    [InlineData("1000.00", "admitted")]
    [InlineData("0", "admitted")]
    public async Task A_partial_foreign_advance_waits_for_its_own_TL_amount(string advance, string reason)
    {
        var rig = new Rig(new AccountingFinanceAccountAnswerV1(3, [Debit, Credit]));
        var offer = Read(Advance(Payment, "1000.00", "supplier-payment", advance))! with
        {
            CurrencyId = Foreign, FunctionalTotals = new("35000.00", "0", "0", "35000.00"),
        };
        offer = offer with { Finance = offer.Finance! with { Rate = SellingRate } };

        await rig.Service.AdmitAsync(offer);

        var write = Assert.Single(rig.Writes);
        Assert.Equal(reason, write.ReasonCode);
        Assert.Equal(reason == "admitted", write.Draft is not null);
        Assert.All(write.Draft?.Lines ?? [], line => Assert.Equal(35000m, line.Amount));
    }

    /// <summary>1.000 foreign = 35.000 TL split as 14.000 and 21.000: neither line may carry the document's 1.000.</summary>
    [Fact]
    public void Lines_that_split_a_foreign_document_get_no_foreign_amount_and_TL_lines_need_none()
    {
        var document = new AccountingForeignAmountV1(Foreign, 1000m, 35m, new(2026, 11, 7), "tcmb-forex-selling", "settings-rate");

        Assert.Null(AccountingForeignAmountV1.ForLines(document, 35000m, [35000m, 14000m, 21000m]));
        Assert.Equal([document, document], AccountingForeignAmountV1.ForLines(document, 35000m, [35000m, 35000m]));
        Assert.Equal([null, null, null], AccountingForeignAmountV1.ForLines(null, 35000m, [35000m, 14000m, 21000m]));
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("100000.01")]
    [InlineData("SENTETIK")]
    public void An_impossible_advance_part_is_refused_for_good(string advance) => Assert.Equal("invalid_payload",
        Assert.Throws<OutboxPermanentFailureException>(() => Read(Advance(Payment, "100000.00", "supplier-advance", advance))).Code);

    [Fact]
    public void An_event_from_before_the_purpose_existed_keeps_its_content_and_hash()
    {
        var old = Read(Event(Payment, "payment", "Bank", "480000.00"))!;

        var json = System.Text.Json.JsonSerializer.Serialize(old.Finance);
        Assert.DoesNotContain("Advance", json, StringComparison.Ordinal);
        Assert.DoesNotContain("PaymentPurpose", json, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("customer-advance", true, "customer-advance", "customer-receivable")]
    [InlineData("customer-advance", false, "customer-receivable", "customer-advance")]
    [InlineData("supplier-advance", true, "supplier-payable", "supplier-advance")]
    [InlineData("supplier-advance", false, "supplier-advance", "supplier-payable")]
    public async Task An_allocation_closes_the_advance_and_its_release_is_the_exact_opposite(string direction, bool applied, string debit, string credit)
    {
        var rig = new Rig(new AccountingFinanceAccountAnswerV1(3, [Debit, Credit]));

        await rig.Consumer.HandleAsync(Allocation(direction, applied), CancellationToken.None);

        var write = Assert.Single(rig.Writes);
        Assert.Equal(("advance-allocation", AccountingSourceDocumentAdmissionStatusV1.Admitted), (write.Request.DocumentKind, write.Status));
        Assert.Equal([(debit, 1, 2500m), (credit, 2, 2500m)], write.Draft!.Lines.Select(line => (line.MappingKey, line.Side, line.Amount)));
        Assert.Equal([new("party-advance", debit, null, null), new("party-advance", credit, null, null)], rig.Questions);
    }

    /// <summary>The advance itself was never booked to 340/159: closing it would turn that account's balance around.</summary>
    [Fact]
    public async Task An_allocation_of_an_advance_without_its_own_voucher_waits()
    {
        var rig = new Rig(new AccountingFinanceAccountAnswerV1(3, [Debit, Credit])) { SourceHasAdvance = false };

        await rig.Consumer.HandleAsync(Allocation("customer-advance", true), CancellationToken.None);

        var write = Assert.Single(rig.Writes);
        Assert.Equal((AccountingSourceDocumentAdmissionStatusV1.Waiting, "advance_source_pending"), (write.Status, write.ReasonCode));
        Assert.Null(write.Draft);
    }

    /// <summary>FNS-D263: the extra of a returned supplier advance never entered 340, so it closes nothing there; an unknown direction is not taken for a known one.</summary>
    [Theory]
    [InlineData("advance-refund-excess", true, "advance_refund_excess_pending")]
    [InlineData("advance-refund-excess", false, "advance_refund_excess_pending")]
    [InlineData("SENTETIK-new", true, "advance_direction_pending")]
    [InlineData("customer-advance-applied", true, "advance_direction_pending")]
    public async Task An_allocation_without_a_rule_waits_in_sight_and_asks_no_account(string direction, bool applied, string reason)
    {
        var rig = new Rig(new AccountingFinanceAccountAnswerV1(3, [Debit, Credit]));

        await rig.Consumer.HandleAsync(Allocation(direction, applied), CancellationToken.None);

        var write = Assert.Single(rig.Writes);
        Assert.Equal((AccountingSourceDocumentAdmissionStatusV1.Waiting, reason), (write.Status, write.ReasonCode));
        Assert.Null(write.Draft);
        Assert.Empty(rig.Questions);
    }

    [Fact]
    public async Task An_allocation_without_an_approved_account_waits_for_the_mapping()
    {
        var rig = new Rig(new AccountingFinanceAccountAnswerV1(3, [Debit, null]));

        await rig.Consumer.HandleAsync(Allocation("supplier-advance", true), CancellationToken.None);

        Assert.Equal("mapping_pending", Assert.Single(rig.Writes).ReasonCode);
    }

    [Theory]
    [InlineData("\"direction\":\"customer-advance\"", "\"direction\":\" \"")]
    [InlineData("\"kind\":\"receipt\"", "\"kind\":\"\"")]
    [InlineData("\"amount\":\"2500.00\"", "\"amount\":\"0\"")]
    [InlineData("\"economicDay\":\"2026-12-22\"", "\"economicDay\":\"0001-01-01\"")]
    public void An_incomplete_allocation_is_refused_for_good(string from, string to)
    {
        var sent = Allocation("customer-advance", true);

        Assert.Contains(from, sent.PayloadJson, StringComparison.Ordinal);
        Assert.Equal("invalid_payload", Assert.Throws<OutboxPermanentFailureException>(() =>
            Read(sent with { PayloadJson = sent.PayloadJson.Replace(from, to, StringComparison.Ordinal) })).Code);
    }

    /// <summary>120x320 is booked here; an advance on one side is booked by its allocation; two advances have no rule.</summary>
    [Theory]
    [InlineData(null, "admitted")]
    [InlineData("receivable", null)]
    [InlineData("payable", null)]
    [InlineData("both", "advance_offset_pending")]
    public async Task An_offset_is_booked_once_whoever_books_it(string? side, string? reason)
    {
        var rig = new Rig(new AccountingFinanceAccountAnswerV1(3, [Debit, Credit]));
        var id = Guid.NewGuid();
        var json = $$"""
            {"eventId":"{{id}}","companyId":"{{Company}}","sourceKind":"party-offset","sourceId":"a7800000-0000-4000-8000-000000000011","sourceVersion":"1",
            "partyId":"a7800000-0000-4000-8000-000000000003","companyAccountId":"a7800000-0000-4000-8000-000000000004","treasury":null,
            "money":{"amount":"700.00","currencyId":"9e60dcf0-f4bd-5bca-b464-f9a2db98e31a"},"tlEquivalent":{"state":"NotApplicable","amount":"700.00"},
            "economicDay":"2026-12-22","recordedAtUtc":"2026-12-22T09:00:00+00:00","recordedBy":"a7800000-0000-4000-8000-0000000000aa",
            "profile":null{{(side is null ? "" : $",\"advanceSide\":\"{side}\"")}}}
            """;

        await rig.Consumer.HandleAsync(new(AccountingFinancePartyMovementEventV1.SourceName, id, Company, "finance.party-offset.approved.v1", 1, json,
            DateTimeOffset.UnixEpoch, "SENTETIK-corr", null), CancellationToken.None);

        Assert.Equal(reason is null ? [] : new[] { reason }, rig.Writes.Select(write => write.ReasonCode));
    }

    /// <summary>ASSUMPTION-FNSD291-1: the release is booked on its own day; an event without that day, on its economic day; an application never has one.</summary>
    [Theory]
    [InlineData(false, "\"2027-01-05\"", "2027-01-05")]
    [InlineData(false, "null", "2026-12-22")]
    [InlineData(false, null, "2026-12-22")]
    [InlineData(false, "\"0001-01-01\"", null)]
    [InlineData(true, "\"2027-01-05\"", null)]
    public async Task A_release_is_booked_on_the_day_it_was_reversed(bool applied, string? releasedOn, string? booked)
    {
        var rig = new Rig(new AccountingFinanceAccountAnswerV1(3, [Debit, Credit]));
        var sent = Allocation("customer-advance", applied);
        if (releasedOn is not null) sent = sent with { PayloadJson = sent.PayloadJson.TrimEnd()[..^1] + $",\"releasedOn\":{releasedOn}}}" };

        if (booked is null)
        {
            Assert.Equal("invalid_payload", (await Assert.ThrowsAsync<OutboxPermanentFailureException>(() => rig.Consumer.HandleAsync(sent, CancellationToken.None))).Code);
            Assert.Empty(rig.Writes);
            return;
        }

        await rig.Consumer.HandleAsync(sent, CancellationToken.None);
        Assert.Equal(DateOnly.Parse(booked, System.Globalization.CultureInfo.InvariantCulture), Assert.Single(rig.Writes).Request.DocumentDate);
    }

    private static WorkInboxEventV1 Advance(string type, string amount, string? purpose, string? advance)
    {
        var receipt = type == Receipt;
        var sent = Event(type, receipt ? "receipt" : "payment", receipt ? "Cash" : "Bank", amount);
        var added = (purpose is null ? "" : $",\"purpose\":\"{purpose}\"") + (advance is null ? "" : $",\"advanceAmount\":\"{advance}\"");
        return sent with { PayloadJson = sent.PayloadJson.TrimEnd()[..^1] + added + "}" };
    }

    private static WorkInboxEventV1 Allocation(string direction, bool applied)
    {
        var id = Guid.NewGuid();
        var json = $$"""
            {"eventId":"{{id}}","companyId":"{{Company}}","allocationId":"a7800000-0000-4000-8000-000000000021","allocationVersion":{{(applied ? 1 : 2)}},
            "source":{"kind":"receipt","id":"a7800000-0000-4000-8000-000000000010","version":2},"direction":"{{direction}}",
            "openItemId":"a7800000-0000-4000-8000-000000000022","invoiceId":null,"partyId":"a7800000-0000-4000-8000-000000000003",
            "companyAccountId":"a7800000-0000-4000-8000-000000000004","money":{"amount":"2500.00","currencyId":"9e60dcf0-f4bd-5bca-b464-f9a2db98e31a"},
            "tlEquivalent":{"state":"NotApplicable","amount":"2500.00"},"economicDay":"2026-12-22","recordedAtUtc":"2026-12-22T09:00:00+00:00",
            "recordedBy":"a7800000-0000-4000-8000-0000000000aa","reason":null,
            "releasesAllocationId":{{(applied ? "null" : "\"a7800000-0000-4000-8000-000000000021\"")}}}
            """;
        return new(AccountingFinancePartyMovementEventV1.SourceName, id, Company,
            applied ? AccountingAdvanceAllocationEventV1.Applied : AccountingAdvanceAllocationEventV1.Released, 1, json, DateTimeOffset.UnixEpoch, "SENTETIK-corr", null);
    }
}
