using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Application.Inbox;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>AG-078: an employee advance becomes one draft; a claim without its VAT is held with its lines. SENTETIK data.</summary>
public sealed partial class AccountingFinancePartyMovementInboxConsumerV1Tests
{
    private const string Lira = "9e60dcf0-f4bd-5bca-b464-f9a2db98e31a";
    private static readonly Guid Employee = Guid.Parse("a7800000-0000-4000-8000-0000000000e9");
    private static readonly Guid Claim = Guid.Parse("a7800000-0000-4000-8000-0000000000ea");

    /// <summary>4,200 paid: advance debit, cash credit. Paid back: the opposite.</summary>
    [Theory]
    [InlineData(AccountingEmployeeAdvanceMovementEventV1.PaymentRecorded, "Payment", 1)]
    [InlineData(AccountingEmployeeAdvanceMovementEventV1.RefundRecorded, "Refund", 2)]
    public async Task An_advance_movement_becomes_one_draft_of_its_employee_without_a_party(string type, string kind, int side)
    {
        var rig = new Rig(new AccountingFinanceAccountAnswerV1(3, [Debit, Credit]));

        await Deliver(rig, AdvanceEvent(type, kind));

        Assert.Equal([new("employee-advance", "employee-advance", null, null), new("treasury", "cash", Treasury, null)], rig.Questions);
        var write = Assert.Single(rig.Writes);
        Assert.Equal((AccountingSourceDocumentAdmissionStatusV1.Admitted, Guid.Empty, (Guid?)Employee),
            (write.Status, write.Request.PartyId, write.Request.Finance!.EmployeeId));
        Assert.Equal([("employee-advance", side, 4200m), ("cash", 3 - side, 4200m)], write.Draft!.Lines.Select(line => (line.MappingKey, line.Side, line.Amount)));
    }

    /// <summary>A bank movement uses the bank's own account; a refund of a rejected payment's receivable closes that receivable, not an advance.</summary>
    [Theory]
    [InlineData("Payment", "Bank", null, "employee-advance", "employee-advance", "bank")]
    [InlineData("Refund", "Bank", "EmployeeAdvance", "employee-advance", "employee-advance", "bank")]
    [InlineData("Refund", "Cash", "ClaimPayment", "rejected-expense", "rejected-expense-receivable", "cash")]
    [InlineData("Refund", "Bank", "ExpensePayment", "rejected-expense", "rejected-expense-receivable", "bank")]
    public async Task An_advance_movement_names_its_treasury_and_the_debt_it_closes(string kind, string treasury, string? source, string purpose, string key, string treasuryKey)
    {
        var rig = new Rig(new AccountingFinanceAccountAnswerV1(3, [Debit, Credit]));

        await Deliver(rig, AdvanceWith(kind, treasury, source, source is "ClaimPayment" or "ExpensePayment" ? $"\"{Claim}\"" : "null"));

        Assert.Equal([new(purpose, key, null, null), new("treasury", treasuryKey, Treasury, null)], rig.Questions);
        var side = kind == "Payment" ? 1 : 2;
        Assert.Equal([(key, side, 4200m), (treasuryKey, 3 - side, 4200m)],
            Assert.Single(rig.Writes).Draft!.Lines.Select(line => (line.MappingKey, line.Side, line.Amount)));
    }

    [Theory]
    [InlineData("Payment", "ClaimPayment", true)]
    [InlineData("Refund", "ClaimPayment", false)]
    [InlineData("Refund", "EmployeeAdvance", true)]
    [InlineData("Refund", "SENTETIK", true)]
    public void A_debt_source_that_does_not_fit_the_movement_is_refused(string kind, string source, bool payment) =>
        Assert.Equal("invalid_payload", Assert.Throws<OutboxPermanentFailureException>(() => AccountingEmployeeExpenseInboxConsumerV1.Read(
            AdvanceWith(kind, "Cash", source, payment ? $"\"{Claim}\"" : "null"), Context())).Code);

    private static WorkInboxEventV1 AdvanceWith(string kind, string treasury, string? source, string payment)
    {
        var sent = AdvanceEvent(kind == "Payment" ? AccountingEmployeeAdvanceMovementEventV1.PaymentRecorded : AccountingEmployeeAdvanceMovementEventV1.RefundRecorded, kind);
        var payload = sent.PayloadJson.Replace("\"sourceKind\":\"Cash\"", $"\"sourceKind\":\"{treasury}\"", StringComparison.Ordinal);
        return sent with { PayloadJson = source is null ? payload : payload.Replace("\"movement\":", $$"""
            "receivableSource":{"kind":"{{source}}","paymentId":{{payment}}},"movement":
            """, StringComparison.Ordinal) };
    }

    [Theory]
    [InlineData(Lira, true, "finance_reversal_pending")]
    [InlineData("a7800000-0000-4000-8000-0000000000ff", false, "finance_tl_pending")]
    public async Task A_rejected_or_foreign_advance_is_held_with_its_content(string currency, bool rejected, string reason)
    {
        var rig = new Rig(new AccountingFinanceAccountAnswerV1(3, [Debit, Credit]));

        await Deliver(rig, AdvanceEvent(rejected ? AccountingEmployeeAdvanceMovementEventV1.RejectionReversed
            : AccountingEmployeeAdvanceMovementEventV1.PaymentRecorded, "Payment", rejected, currency));

        Assert.Equal(Employee, HeldFor(rig, reason).Finance!.EmployeeId);
    }

    /// <summary>A 5,000 claim: 4,200 covered by the advance, 800 paid. Both wait with their lines and no account is asked.</summary>
    [Theory]
    [InlineData(AccountingEmployeeExpenseInboxV1.ClaimOffset, "4200", "expense_department_vat_pending")]
    [InlineData(AccountingEmployeeExpenseInboxV1.ClaimPaymentRecorded, "800", "expense_department_vat_pending")]
    [InlineData(AccountingEmployeeExpenseInboxV1.ClaimPaymentRejected, "800", "finance_reversal_pending")]
    public async Task A_claim_is_held_with_its_lines_and_its_gross_amount_is_never_booked(string type, string amount, string reason)
    {
        var rig = new Rig(new AccountingFinanceAccountAnswerV1(3, [Debit, Credit]));

        await Deliver(rig, ClaimEvent(type, amount));

        var held = HeldFor(rig, reason);
        Assert.Equal((Claim, Employee, amount), (held.Finance!.Expense!.ClaimId, held.Finance.EmployeeId!.Value, held.DocumentTotals.Payable));
        Assert.Equal(new AccountingExpenseClaimLineV1(1, Item, Item, new(2026, 12, 21), amount, null, null, null), Assert.Single(held.Finance.Expense.Lines));
        Assert.Empty(rig.Questions);
    }

    /// <summary>The first offer already says everything a person must repair; an unreadable amount is not a wrong total.</summary>
    [Theory]
    [InlineData("4200", true, "expense_vat_pending")]
    [InlineData("4200", false, "expense_department_vat_pending")]
    [InlineData("4199.99", true, "expense_total_mismatch")]
    [InlineData("4199.99", false, "expense_total_mismatch")]
    [InlineData("dört bin", true, "expense_amount_unreadable")]
    [InlineData(null, false, "expense_amount_unreadable")]
    public async Task A_claim_says_its_one_waiting_reason_on_the_first_offer(string? lineAmount, bool department, string reason)
    {
        var rig = new Rig(new AccountingFinanceAccountAnswerV1(3, [Debit, Credit]));
        var request = AccountingEmployeeExpenseInboxConsumerV1.Read(ClaimEvent(AccountingEmployeeExpenseInboxV1.ClaimOffset, "4200"), Context());
        var expense = request.Finance!.Expense!;

        await rig.Service.AdmitAsync(request with { Finance = request.Finance with { Expense = expense with {
            Lines = [expense.Lines[0] with { Amount = lineAmount, DepartmentId = department ? Item : null }] } } });

        HeldFor(rig, reason);
        Assert.Empty(rig.Questions);
    }

    /// <summary>01:30 in Istanbul on the 23rd is still the 22nd in UTC: the offset belongs to the 23rd.</summary>
    [Fact]
    public void An_offset_takes_the_Istanbul_day_it_was_recorded_on() =>
        Assert.Equal(new DateOnly(2026, 12, 23), AccountingEmployeeExpenseInboxConsumerV1.Read(
            ClaimEvent(AccountingEmployeeExpenseInboxV1.ClaimOffset, "4200"), Context()).DocumentDate);

    /// <summary>
    /// Offset on 30 December, recorded on 2 January: the voucher and the held content belong to December. Without the key, or with it null,
    /// the recording day stays (23 December in Istanbul).
    /// </summary>
    [Theory]
    [InlineData("\"offsetOn\":\"2026-12-30\",", "2027-01-02T08:00:00+00:00", "2026-12-30")]
    [InlineData("\"offsetOn\":null,", "2026-12-22T22:30:00+00:00", "2026-12-23")]
    [InlineData("", "2026-12-22T22:30:00+00:00", "2026-12-23")]
    public async Task An_offset_is_dated_by_its_own_business_day_and_waits_with_that_day(string offsetOn, string recordedAt, string day)
    {
        var rig = new Rig(new AccountingFinanceAccountAnswerV1(3, [Debit, Credit]));

        await Deliver(rig, OffsetWith(offsetOn, recordedAt));

        Assert.Equal(DateOnly.Parse(day, System.Globalization.CultureInfo.InvariantCulture), HeldFor(rig, "expense_department_vat_pending").DocumentDate);
    }

    [Theory]
    [InlineData("\"offsetOn\":\"\",")]
    [InlineData("\"offsetOn\":\"2026-13-01\",")]
    [InlineData("\"offsetOn\":\"0001-01-01\",")]
    public void An_unreadable_offset_day_is_refused_and_never_replaced_by_the_recording_day(string offsetOn) =>
        Assert.Equal("invalid_payload", Assert.Throws<OutboxPermanentFailureException>(() =>
            AccountingEmployeeExpenseInboxConsumerV1.Read(OffsetWith(offsetOn, "2027-01-02T08:00:00+00:00"), Context())).Code);

    private static WorkInboxEventV1 OffsetWith(string offsetOn, string recordedAt)
    {
        var sent = ClaimEvent(AccountingEmployeeExpenseInboxV1.ClaimOffset, "4200");
        return sent with { PayloadJson = sent.PayloadJson.Replace("\"recordedAtUtc\":\"2026-12-22T22:30:00+00:00\"", offsetOn + "\"recordedAtUtc\":\"" + recordedAt + "\"", StringComparison.Ordinal) };
    }

    [Theory]
    [InlineData(AccountingEmployeeExpenseInboxV1.ClaimOffset, "\"offset\":\"4200\"", "\"offset\":\"5000\"")]
    [InlineData(AccountingEmployeeExpenseInboxV1.ClaimOffset, "\"parts\":[", "\"parts\":[],\"other\":[")]
    [InlineData(AccountingEmployeeExpenseInboxV1.ClaimPaymentRecorded, "\"lines\":[", "\"lines\":[],\"other\":[")]
    [InlineData(AccountingEmployeeExpenseInboxV1.ClaimPaymentRecorded, "\"version\":\"1\"", "\"version\":\"2\"")]
    [InlineData(AccountingEmployeeExpenseInboxV1.ClaimPaymentRejected, "\"reversalOn\":\"2026-12-24\"", "\"reversalOn\":null")]
    public void A_claim_event_that_does_not_add_up_is_refused(string type, string from, string to)
    {
        var sent = ClaimEvent(type, type == AccountingEmployeeExpenseInboxV1.ClaimOffset ? "4200" : "800");
        Assert.Contains(from, sent.PayloadJson, StringComparison.Ordinal);
        Assert.Equal("invalid_payload", Assert.Throws<OutboxPermanentFailureException>(() => AccountingEmployeeExpenseInboxConsumerV1.Read(
            sent with { PayloadJson = sent.PayloadJson.Replace(from, to, StringComparison.Ordinal) }, Context())).Code);
    }

    /// <summary>FNS-D285: the claim's advance offset and its offset against one receivable are two documents; the same one offered again is one.</summary>
    [Fact]
    public void An_offset_against_a_receivable_is_its_own_document_and_says_what_it_closes()
    {
        var advance = Read(null);
        var receivable = Read("{\"kind\":\"ClaimPayment\",\"paymentId\":\"" + Item + "\"}");

        Assert.Equal((advance.Finance!.Expense!.ClaimId, (string?)null, advance.Finance.Expense.ClaimId), (advance.InvoiceId, advance.Finance.Expense.ReceivableAmount, receivable.Finance!.Expense!.ClaimId));
        // Finance always names the debt: an ordinary advance is the same document as the older event without the key.
        var named = Read("{\"kind\":\"EmployeeAdvance\",\"paymentId\":null}");
        Assert.Equal((advance.InvoiceId, advance.SourceDocumentId, (string?)null), (named.InvoiceId, named.SourceDocumentId, named.Finance!.Expense!.ReceivableAmount));
        Assert.NotEqual(advance.InvoiceId, receivable.InvoiceId);
        Assert.Equal("4200", receivable.Finance.Expense.ReceivableAmount);
        Assert.Equal(receivable.SourceDocumentId, Read("{\"kind\":\"ClaimPayment\",\"paymentId\":\"" + Item + "\"}").SourceDocumentId);
        foreach (var unknown in new[] { "{\"kind\":\"Other\",\"paymentId\":\"" + Item + "\"}", "{\"kind\":\"ClaimPayment\",\"paymentId\":\"" + Guid.Empty + "\"}",
            "{\"kind\":\"ClaimPayment\",\"paymentId\":null}", "{\"kind\":\"EmployeeAdvance\",\"paymentId\":\"" + Item + "\"}" })
            Assert.Equal("invalid_payload", Assert.Throws<OutboxPermanentFailureException>(() => Read(unknown)).Code);

        static AccountingSourceDocumentAdmissionRequestV1 Read(string? source)
        {
            var sent = ClaimEvent(AccountingEmployeeExpenseInboxV1.ClaimOffset, "4200");
            const string part = "\"remainingAfter\":\"0\"}]";
            Assert.Contains(part, sent.PayloadJson, StringComparison.Ordinal);
            return AccountingEmployeeExpenseInboxConsumerV1.Read(source is null ? sent : sent with { PayloadJson = sent.PayloadJson.Replace(part,
                "\"remainingAfter\":\"0\",\"receivableSource\":" + source + "}]", StringComparison.Ordinal) }, Context());
        }
    }

    [Fact]
    public async Task An_employee_offer_cannot_name_a_party_and_a_party_offer_cannot_name_an_employee()
    {
        var rig = new Rig(new AccountingFinanceAccountAnswerV1(3, [Debit, Credit]));
        var advance = AccountingEmployeeExpenseInboxConsumerV1.Read(AdvanceEvent(AccountingEmployeeAdvanceMovementEventV1.PaymentRecorded, "Payment"), Context());
        var claim = AccountingEmployeeExpenseInboxConsumerV1.Read(ClaimEvent(AccountingEmployeeExpenseInboxV1.ClaimPaymentRecorded, "800"), Context());
        var party = Read(Event(Receipt, "receipt", "Cash", "1000.00"))!;
        foreach (var bad in new[]
        {
            advance with { PartyId = Item },
            advance with { Finance = advance.Finance! with { EmployeeId = null } },
            advance with { Finance = advance.Finance! with { Step = null } },
            advance with { Finance = advance.Finance! with { TreasuryKind = "card" } },
            advance with { Finance = advance.Finance! with { RefundedReceivableOf = Item } },
            claim with { Finance = claim.Finance! with { TreasuryKind = "bank" } },
            claim with { Finance = claim.Finance! with { Expense = null } },
            party with { Finance = party.Finance! with { EmployeeId = Employee } },
        })
        {
            Assert.Equal(AccountingSourceDocumentAdmissionReasonsV1.RequestInvalid, (await rig.Service.AdmitAsync(bad)).Reason);
        }

        Assert.Empty(rig.Writes);
    }

    private static Task Deliver(Rig rig, WorkInboxEventV1 inboxEvent) =>
        new AccountingEmployeeExpenseInboxConsumerV1(rig.Service, Context()).HandleAsync(inboxEvent, CancellationToken.None);

    private static AccountingSourceDocumentAdmissionRequestV1 HeldFor(Rig rig, string reason)
    {
        var write = Assert.Single(rig.Writes);
        Assert.Equal((AccountingSourceDocumentAdmissionStatusV1.Waiting, reason), (write.Status, write.ReasonCode));
        Assert.Null(write.Draft);
        return AccountingWaitingSourceDocumentV1.Thaw(write.WaitingRequestJson, Company, write.Request.SourceDocumentId)!;
    }

    private static WorkInboxEventV1 AdvanceEvent(string type, string kind, bool rejected = false, string currency = Lira)
    {
        var id = Guid.NewGuid();
        var approved = kind == "Refund"; // Finance sends a refund only once a second person approved it.
        return Sent(type, id, $$"""
            {"eventId":"{{id}}","employeeId":"{{Employee}}","movement":{"id":"a7800000-0000-4000-8000-000000000040","advanceId":"{{Item}}",
            "version":"{{(rejected || approved ? 2 : 1)}}","kind":"{{kind}}","sourceKind":"Cash","treasuryAccountId":"{{Treasury}}","currencyId":"{{currency}}",
            "amount":"4200","occurredOn":"2026-12-22","documentNumber":"SENTETIK-1","status":"{{(rejected ? "Rejected" : approved ? "Approved" : "Pending")}}",
            "recordedBy":"a7800000-0000-4000-8000-0000000000aa","recordedAtUtc":"2026-12-22T09:00:00+00:00",
            "decidedBy":{{(approved ? "\"a7800000-0000-4000-8000-0000000000ab\"" : "null")}},"decidedAtUtc":null,
            "rejectionReason":null,"reversalOn":{{(rejected ? "\"2026-12-24\"" : "null")}},"accountingPending":true}
            }
            """);
    }

    private static WorkInboxEventV1 ClaimEvent(string type, string amount)
    {
        var id = Guid.NewGuid();
        var rejected = type == AccountingEmployeeExpenseInboxV1.ClaimPaymentRejected;
        var lines = $$"""
            "lines":[{"lineNo":1,"expenseItemId":"{{Item}}","costCenterId":"{{Item}}","spentOn":"2026-12-21","amount":"{{amount}}","receiptDocumentId":null}]
            """;
        return Sent(type, id, type == AccountingEmployeeExpenseInboxV1.ClaimOffset
            ? $$"""
            {"eventId":"{{id}}","offset":{"claimId":"{{Claim}}","employeeId":"{{Employee}}","currencyId":"{{Lira}}","claimTotal":"5000","offset":"{{amount}}",
            "unoffset":"800","parts":[{"advanceId":"{{Item}}","amount":"{{amount}}","remainingAfter":"0"}],
            "recordedBy":"a7800000-0000-4000-8000-0000000000aa","recordedAtUtc":"2026-12-22T22:30:00+00:00","accountingPending":true,{{lines}}
            }
            }
            """
            : $$"""
            {"eventId":"{{id}}","payment":{"id":"a7800000-0000-4000-8000-000000000041","claimId":"{{Claim}}","employeeId":"{{Employee}}",
            "version":"{{(rejected ? 2 : 1)}}","treasuryAccountId":"{{Treasury}}","currencyId":"{{Lira}}","amount":"{{amount}}","occurredOn":"2026-12-22",
            "recordedBy":"a7800000-0000-4000-8000-0000000000aa","reversalOn":{{(rejected ? "\"2026-12-24\"" : "null")}},{{lines}}
            }
            }
            """);
    }

    private static WorkInboxEventV1 Sent(string type, Guid id, string json) =>
        new(AccountingFinancePartyMovementEventV1.SourceName, id, Company, type, 1, json, DateTimeOffset.UnixEpoch, "SENTETIK-corr", null);
}
