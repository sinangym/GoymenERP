using System.Text.Json;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Accounting.UnitTests;

public sealed class CreditMovementProposalV1Tests
{
    private static readonly Guid Company = Guid.Parse("c0710000-0000-4000-8000-000000000001");
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    [Fact]
    public void Actual_source_keeps_bank_and_components_distinct_and_unknown_functional_amount_is_not_zero()
    {
        var value = Source();
        var source = CreditMovementProposalInboxConsumerV1.Read(Envelope(value), Context());
        Assert.Null(source.Components[0].FunctionalAmount);
        Assert.Equal("100.00", source.Components[0].Amount);
        Assert.Equal("98.50", source.BankEffect!.Amount);
    }
    [Fact]
    public void Reversal_is_explicit_and_other_company_or_event_forgery_cannot_enter_the_inbox()
    {
        var source = Source() with { Kind = "OpeningBalance", BankEffect = null };
        source = source with { ReversesMovementId = source.MovementId };
        Assert.Equal(source.ReversesMovementId, CreditMovementProposalInboxConsumerV1.Read(Envelope(source), Context()).ReversesMovementId);
        Assert.Throws<OutboxPermanentFailureException>(() => CreditMovementProposalInboxConsumerV1.Read(Envelope(source) with { EventId = Guid.NewGuid() }, Context()));
        Assert.Throws<OutboxPermanentFailureException>(() => CreditMovementProposalInboxConsumerV1.Read(Envelope(source) with { CompanyId = Guid.NewGuid() }, Context()));
        Assert.Throws<OutboxPermanentFailureException>(() => CreditMovementProposalInboxConsumerV1.Read(Envelope(source with { ReversesMovementId = Guid.NewGuid() }), Context()));
    }
    [Fact]
    public void Numeric_JSON_money_unknown_component_and_missing_source_proof_are_refused()
    {
        var source = Source();
        Assert.Throws<OutboxPermanentFailureException>(() => CreditMovementProposalInboxConsumerV1.Read(Envelope(source) with
            { PayloadJson = JsonSerializer.Serialize(source, Json).Replace("\"amount\":\"100.00\"", "\"amount\":100.00", StringComparison.Ordinal) }, Context()));
        Assert.Throws<OutboxPermanentFailureException>(() => CreditMovementProposalInboxConsumerV1.Read(Envelope(source with { Components = [new("computed-tax", "100.00", null)] }), Context()));
        Assert.Throws<OutboxPermanentFailureException>(() => CreditMovementProposalInboxConsumerV1.Read(Envelope(source with { SourceDocument = source.SourceDocument with { Reference = "" } }), Context()));
    }
    [Theory]
    [InlineData("Drawdown")] [InlineData("Repayment")] [InlineData("InterestAccrual")] [InlineData("OpeningBalance")]
    public void Legacy_four_kind_wire_has_no_new_null_field_and_cannot_borrow_non_cash_carrier(string kind)
    {
        var value = Source() with { Kind = kind, BankEffect = kind is "Drawdown" or "Repayment" ? Source().BankEffect : null,
            Components = kind == "InterestAccrual" ? [new("interest", "1", null)] : Source().Components };
        var oldShape = new { value.EventId, value.CompanyId, value.MovementId, value.CreditAccountId, value.CurrencyId, value.Kind,
            value.SourceDocument, value.TransactionDate, value.AccountingDate, value.Components, value.BankEffect,
            value.ReversesMovementId, value.ApprovedBy, value.Reason };
        Assert.Equal(JsonSerializer.Serialize(oldShape, Json), JsonSerializer.Serialize(value, Json));
        Assert.Null(CreditMovementProposalInboxConsumerV1.Read(Envelope(value), Context()).NonCashActual);
        Assert.Throws<OutboxPermanentFailureException>(() => CreditMovementProposalInboxConsumerV1.Read(
            Envelope(value with { NonCashActual = NonCash().NonCashActual }), Context()));
    }
    [Theory]
    [InlineData("BankOwnFunds")] [InlineData("CompanyDirectDebit")]
    public void Compensation_keeps_actual_funding_bank_and_explicit_settlement_separate(string funding)
    {
        var value = NonCash(funding: funding); var answer = CreditMovementProposalInboxConsumerV1.Read(Envelope(value), Context());
        Assert.Equal(funding, answer.NonCashActual!.Funding); Assert.Null(answer.NonCashActual.OriginalDebt);
        if (funding == "BankOwnFunds") { Assert.Null(answer.BankEffect); Assert.Null(answer.NonCashActual.PrincipalSettledAtCompensation); }
        else { Assert.Equal("30", answer.BankEffect!.Amount); Assert.Equal("30", answer.NonCashActual.PrincipalSettledAtCompensation); Assert.Equal("100.00", answer.Components[0].Amount); }
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Repayment_retains_exact_original_debt_and_allows_actual_fee_only_payment(bool feeOnly)
    {
        var value = NonCash("NonCashRepayment");
        if (feeOnly) value = value with { Components = [new("interest", "3", null), new("fee", "2", null)], BankEffect = value.BankEffect! with { Amount = "5" } };
        var answer = CreditMovementProposalInboxConsumerV1.Read(Envelope(value), Context());
        Assert.Equal(value.NonCashActual!.OriginalDebt, answer.NonCashActual!.OriginalDebt);
        Assert.Null(answer.NonCashActual.Funding); Assert.Null(answer.NonCashActual.PrincipalSettledAtCompensation);
        Assert.Equal(value.BankEffect!.Amount, answer.BankEffect!.Amount);
        if (feeOnly) Assert.DoesNotContain(answer.Components, x => x.Kind == "principal");
    }
    [Theory]
    [InlineData("missing")] [InlineData("occurrence")] [InlineData("funding")] [InlineData("own-bank")] [InlineData("own-settled")]
    [InlineData("direct-no-bank")] [InlineData("direct-no-settled")] [InlineData("direct-negative")] [InlineData("direct-excess")]
    [InlineData("direct-bank-excess")] [InlineData("comp-zero-principal")]
    [InlineData("comp-debt")] [InlineData("comp-no-principal")] [InlineData("rep-no-bank")] [InlineData("rep-funding")]
    [InlineData("rep-settled")] [InlineData("rep-debt")] [InlineData("rep-id")] [InlineData("rep-self")] [InlineData("rep-version")]
    [InlineData("reversal")]
    public void Missing_foreign_or_malformed_non_cash_source_shape_is_permanent_refusal(string fault)
    {
        var value = fault.StartsWith("rep-", StringComparison.Ordinal) ? NonCash("NonCashRepayment") : NonCash(); var a = value.NonCashActual!;
        value = fault switch
        {
            "missing" => value with { NonCashActual = null }, "occurrence" => value with { NonCashActual = a with { OccurrenceReference = " " } },
            "funding" => value with { NonCashActual = a with { Funding = "Drawdown" } },
            "own-bank" => value with { BankEffect = Source().BankEffect }, "own-settled" => value with { NonCashActual = a with { PrincipalSettledAtCompensation = "0" } },
            "direct-no-bank" => NonCash(funding: "CompanyDirectDebit") with { BankEffect = null },
            "direct-no-settled" => NonCash(funding: "CompanyDirectDebit") with { NonCashActual = a with { Funding = "CompanyDirectDebit" } },
            "direct-negative" => NonCash(funding: "CompanyDirectDebit") with { NonCashActual = a with { Funding = "CompanyDirectDebit", PrincipalSettledAtCompensation = "-1" } },
            "direct-excess" => NonCash(funding: "CompanyDirectDebit") with { NonCashActual = a with { Funding = "CompanyDirectDebit", PrincipalSettledAtCompensation = "100.01" } },
            "direct-bank-excess" => NonCash(funding: "CompanyDirectDebit") with { NonCashActual = a with { Funding = "CompanyDirectDebit", PrincipalSettledAtCompensation = "30.01" } },
            "comp-zero-principal" => value with { Components = [new("principal", "0.00", null), new("fee", "1", null)] },
            "comp-debt" => value with { NonCashActual = a with { OriginalDebt = new(Guid.NewGuid(), "2") } },
            "comp-no-principal" => value with { Components = [new("fee", "1", null)] },
            "rep-no-bank" => value with { BankEffect = null }, "rep-funding" => value with { NonCashActual = a with { Funding = "BankOwnFunds" } },
            "rep-settled" => value with { NonCashActual = a with { PrincipalSettledAtCompensation = "0" } },
            "rep-debt" => value with { NonCashActual = a with { OriginalDebt = null } },
            "rep-id" => value with { NonCashActual = a with { OriginalDebt = new(Guid.Empty, "2") } },
            "rep-self" => value with { NonCashActual = a with { OriginalDebt = new(value.MovementId, "2") } },
            "rep-version" => value with { NonCashActual = a with { OriginalDebt = new(Guid.NewGuid(), "02") } },
            _ => value with { ReversesMovementId = value.MovementId }
        };
        Assert.Throws<OutboxPermanentFailureException>(() => CreditMovementProposalInboxConsumerV1.Read(Envelope(value), Context()));
    }
    [Theory]
    [InlineData("0")] [InlineData("100.00")]
    public void Explicit_direct_settled_principal_may_be_zero_or_exact_documented_principal(string settled)
    {
        var value = NonCash(funding: "CompanyDirectDebit"); value = value with
        {
            NonCashActual = value.NonCashActual! with { PrincipalSettledAtCompensation = settled },
            BankEffect = value.BankEffect! with { Amount = settled == "0" ? "30" : settled },
            Components = settled == "0" ? [new("principal", "100.00", null), new("fee", "30", null)] : value.Components,
        };
        Assert.Equal(settled, CreditMovementProposalInboxConsumerV1.Read(Envelope(value), Context()).NonCashActual!.PrincipalSettledAtCompensation);
    }
    [Theory]
    [InlineData("99999999999999999999999999999999999999", "99999999999999999999999999999999999998", true)]
    [InlineData("0.1234567890123456789012345678901", "0.1234567890123456789012345678900", true)]
    [InlineData("0.1234567890123456789012345678901", "0.1234567890123456789012345678902", false)]
    [InlineData("00030.00", "30", true)]
    public void Direct_settlement_comparison_keeps_source_precision_without_rounding(string bank, string settled, bool valid)
    {
        var value = NonCash(funding: "CompanyDirectDebit");
        value = value with { Components = [new("principal", bank, null)], BankEffect = value.BankEffect! with { Amount = bank },
            NonCashActual = value.NonCashActual! with { PrincipalSettledAtCompensation = settled } };
        if (valid) Assert.Equal(settled, CreditMovementProposalInboxConsumerV1.Read(Envelope(value), Context()).NonCashActual!.PrincipalSettledAtCompensation);
        else Assert.Throws<OutboxPermanentFailureException>(() => CreditMovementProposalInboxConsumerV1.Read(Envelope(value), Context()));
    }
    [Fact]
    public void New_carrier_closed_JSON_and_foreign_company_cannot_enter_source()
    {
        var value = NonCash(); var envelope = Envelope(value);
        Assert.Throws<OutboxPermanentFailureException>(() => CreditMovementProposalInboxConsumerV1.Read(envelope with { CompanyId = Guid.NewGuid() }, Context()));
        Assert.Throws<OutboxPermanentFailureException>(() => CreditMovementProposalInboxConsumerV1.Read(envelope with
            { PayloadJson = envelope.PayloadJson.Replace("\"funding\":\"BankOwnFunds\"", "\"funding\":1", StringComparison.Ordinal) }, Context()));
        Assert.Throws<OutboxPermanentFailureException>(() => CreditMovementProposalInboxConsumerV1.Read(envelope with
            { PayloadJson = envelope.PayloadJson.Replace("\"occurrenceReference\":", "\"inventedDebt\":true,\"occurrenceReference\":", StringComparison.Ordinal) }, Context()));
    }
    [Theory]
    [InlineData("NonCashCompensation", "BankOwnFunds")]
    [InlineData("NonCashCompensation", "CompanyDirectDebit")]
    [InlineData("NonCashRepayment", null)]
    public void Independent_accounting_projection_roundtrips_exact_native_event_contract(string kind, string? funding)
    {
        var source = NonCash(kind, funding); var json = JsonSerializer.Serialize(source, Json);
        var native = JsonSerializer.Deserialize<FinanceCreditMovementRecordedV1>(json, FinanceJson.CreateOptions())!;
        Assert.Equal(json, JsonSerializer.Serialize(native, FinanceJson.CreateOptions()));
        Assert.Equal(source, CreditMovementProposalInboxConsumerV1.Read(Envelope(source), Context()) with { Components = source.Components });
    }
    internal static CreditMovementSourceV1 NonCash(string kind = "NonCashCompensation", string? funding = "BankOwnFunds")
    {
        var source = Source(); var repayment = kind == "NonCashRepayment";
        return source with { Kind = kind, BankEffect = repayment || funding == "CompanyDirectDebit" ? new(Guid.NewGuid(), "30", "SENTETIK actual bank debit") : null,
            Components = repayment ? [new("principal", "30", null)] : source.Components,
            NonCashActual = new("SENTETIK occurrence", repayment ? null : funding, repayment ? new(Guid.NewGuid(), "2") : null,
                !repayment && funding == "CompanyDirectDebit" ? "30" : null) };
    }
    private static CreditMovementSourceV1 Source() => new(Guid.NewGuid(), Company, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "Drawdown",
        new("SENTETIK bank source", new(2026, 11, 17), "1"), new(2026, 11, 17), new(2026, 11, 17), [new("principal", "100.00", null)],
        new(Guid.NewGuid(), "98.50", "SENTETIK bank credit"), null, "SENTETIK checker", "SENTETIK document");
    private static WorkInboxEventV1 Envelope(CreditMovementSourceV1 value) => new(CreditMovementProposalInboxV1.SourceName, value.EventId,
        Company, CreditMovementProposalInboxV1.EventType, 1, JsonSerializer.Serialize(value, Json), new(2026, 11, 17, 9, 0, 0, TimeSpan.Zero), "SENTETIK", null);
    private static CompanyContext Context() { var company = new CompanyContext(); company.Set(Company); return company; }
}
