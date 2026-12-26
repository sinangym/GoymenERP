using System.Text.Json.Nodes;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Rule = GoymenERP.Modules.Accounting.Application.Inbox.AccountingRejectedExpenseReceivableV1;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>FNS-D249: a rejected expense payment whose money is still out becomes a debt of its receiver. Every value is SENTETIK.</summary>
public sealed class AccountingRejectedExpenseReceivableV1Tests
{
    private const int Debit = AccountingSourceDocumentSidesV1.Debit, Credit = AccountingSourceDocumentSidesV1.Credit;
    private static readonly Guid Company = Id(1), Event = Id(2), Expense = Id(11), OtherExpense = Id(12), Vat = Id(13), Cash = Id(14), Receivable = Id(15);

    [Fact]
    public void The_receivable_takes_the_whole_amount_and_every_posted_expense_and_VAT_line_closes_exactly()
    {
        var (lines, reason) = Rule.Lines(1200.01m, Posted(), Receivable);

        Assert.Null(reason);
        Assert.Equal([(Debit, Receivable, 1200.01m), (Credit, Expense, 600.01m), (Credit, OtherExpense, 400m), (Credit, Vat, 200m)],
            lines.Select(line => (line.Side, line.AccountId, line.Amount)));
        // Posted once and rejected once, the expense and the VAT are zero and no money moved a second time.
        var net = Posted().Concat(lines).GroupBy(line => line.AccountId).ToDictionary(group => group.Key, group => group.Sum(line => line.Side == Debit ? line.Amount : -line.Amount));
        Assert.Equal((0m, 0m, 0m, -1200.01m, 1200.01m), (net[Expense], net[OtherExpense], net[Vat], net[Cash], net[Receivable]));
    }

    [Fact]
    public void Without_a_posted_original_a_mapping_or_a_TL_amount_it_waits_with_its_own_reason_and_no_lines()
    {
        Assert.Equal(Rule.OriginalPending, Waits(Rule.Lines(1200.01m, null, Receivable)));
        Assert.Equal(AccountingSourceDocumentAdmissionReasonsV1.MappingPending, Waits(Rule.Lines(1200.01m, Posted(), null)));
        Assert.Equal(AccountingSourceDocumentAdmissionReasonsV1.MappingAccountsNotDistinct, Waits(Rule.Lines(1200.01m, Posted(), Expense)));
        Assert.Equal(Rule.OriginalMismatch, Waits(Rule.Lines(1200.01m, Posted()[1..], Receivable)));
        Assert.Equal(Rule.OriginalMismatch, Waits(Rule.Lines(1200.01m, [], Receivable)));

        var foreign = Claim();
        foreign["currencyId"] = Id(9);
        foreign["tlEquivalent"] = new JsonObject { ["state"] = "Missing", ["amount"] = null };
        Assert.Equal("", Rule.ReadOffer(Envelope(foreign, Rule.ClaimPaymentRejected), new Tenant(Company)).FunctionalTotals.Payable);
    }

    [Fact]
    public void An_approval_goes_on_only_while_the_original_still_gives_exactly_the_prepared_lines()
    {
        var prepared = Rule.Lines(1200.01m, Posted(), Receivable).Lines;

        Assert.True(Rule.StillCloses(prepared, Posted()));
        Assert.False(Rule.StillCloses(prepared, null));
        Assert.False(Rule.StillCloses(prepared, Posted()[1..]));
        Assert.False(Rule.StillCloses(prepared, [.. Posted().Select(line => line.AccountId == Vat ? line with { AccountId = Id(16) } : line)]));
        Assert.False(Rule.StillCloses([], Posted()));
    }

    [Theory]
    [InlineData("Employee")]
    [InlineData("Party")]
    public void An_expense_payment_names_an_employee_with_an_advance_or_a_party_with_its_account(string kind)
    {
        var payment = Payment(kind);
        Assert.Equal(kind, Read(payment, Rule.ExpensePaymentRejected).Payee!.Kind);

        payment["receivableAdvanceId"] = kind == "Party" ? Id(7) : null;
        Assert.Equal("invalid_payload", Refused(payment, Rule.ExpensePaymentRejected));
    }

    [Theory]
    [InlineData("eventId")]
    [InlineData("companyId")]
    [InlineData("paymentId")]
    [InlineData("paymentVersion")]
    [InlineData("claimId")]
    [InlineData("employeeId")]
    [InlineData("receivableAdvanceId")]
    [InlineData("currencyId")]
    [InlineData("amount")]
    [InlineData("tlEquivalent")]
    [InlineData("rejectedOn")]
    [InlineData("rejectedBy")]
    [InlineData("reason")]
    [InlineData("originalTreasury")]
    public void A_missing_fact_is_refused_and_never_guessed(string key)
    {
        var claim = Claim();
        claim.Remove(key);

        Assert.Equal("invalid_payload", Refused(claim, Rule.ClaimPaymentRejected));
    }

    [Fact]
    public void A_TL_amount_that_differs_a_foreign_payment_with_a_TL_amount_and_another_company_or_event_are_refused()
    {
        var differs = Claim();
        differs["tlEquivalent"]!["amount"] = "1200";
        Assert.Equal("invalid_payload", Refused(differs, Rule.ClaimPaymentRejected));

        var foreign = Claim();
        foreign["currencyId"] = Id(9);
        Assert.Equal("invalid_payload", Refused(foreign, Rule.ClaimPaymentRejected));

        Assert.Equal("company_context_mismatch", Assert.Throws<OutboxPermanentFailureException>(() => Rule.Read(Envelope(Claim(), Rule.ClaimPaymentRejected), new Tenant(Id(8)))).Code);
        Assert.Equal("unsupported_event", Refused(Claim(), "finance.expense-claim.payment-rejection-reversed.v1"));
    }

    private static string? Waits((IReadOnlyList<AccountingPostedExpenseLineV1> Lines, string? Reason) answer)
    {
        Assert.Empty(answer.Lines);
        return answer.Reason;
    }

    private static AccountingPostedExpenseLineV1[] Posted() =>
        [new("expense", Debit, Expense, 600.01m), new("expense", Debit, OtherExpense, 400m), new("vat-input", Debit, Vat, 200m), new("cash", Credit, Cash, 1200.01m)];

    private static AccountingRejectedExpenseEventV1 Read(JsonObject payload, string type = Rule.ClaimPaymentRejected) => Rule.Read(Envelope(payload, type), new Tenant(Company));

    private static string Refused(JsonObject payload, string type) => Assert.Throws<OutboxPermanentFailureException>(() => Read(payload, type)).Code;

    private static WorkInboxEventV1 Envelope(JsonObject payload, string type) =>
        new(AccountingFinancePartyMovementEventV1.SourceName, Event, Company, type, 1, payload.ToJsonString(), DateTimeOffset.UnixEpoch, "SENTETIK-correlation", null);

    private static JsonObject Claim()
    {
        var value = Common();
        value["paymentVersion"] = "1";
        value["claimId"] = Id(4);
        value["employeeId"] = Id(5);
        value["receivableAdvanceId"] = Id(6);
        value["originalTreasury"] = new JsonObject { ["sourceKind"] = "Cash", ["accountId"] = Id(16) };
        value["lines"] = new JsonArray();
        return value;
    }

    private static JsonObject Payment(string kind)
    {
        var value = Common();
        var party = kind == "Party";
        value["payee"] = new JsonObject { ["kind"] = kind, ["employeeId"] = party ? null : Id(5), ["partyId"] = party ? Id(17) : null, ["partyAccountId"] = party ? Id(18) : null };
        value["receivableAdvanceId"] = party ? null : Id(6);
        value["originalTreasury"] = new JsonObject { ["sourceKind"] = "Bank", ["accountId"] = Id(16) };
        value["expenseItemId"] = null;
        return value;
    }

    private static JsonObject Common() => new()
    {
        ["eventId"] = Event, ["companyId"] = Company, ["paymentId"] = Id(3), ["paymentVersion"] = "3", ["currencyId"] = SettingsCurrencyIdentitiesV1.TurkishLira,
        ["amount"] = "1200.01", ["tlEquivalent"] = new JsonObject { ["state"] = "NotApplicable", ["amount"] = "1200.01" },
        ["rejectedOn"] = "2026-12-23", ["rejectedBy"] = Id(10), ["reason"] = "SENTETIK ret",
    };

    private static Guid Id(int number) => Guid.Parse($"d2490000-0000-4000-8000-{number:D12}");

    private sealed class Tenant(Guid company) : ICompanyContext
    {
        public Guid CompanyId => company;
        public bool IsResolved => true;
        public void Set(Guid companyId) => throw new NotSupportedException();
    }
}
