using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;

namespace GoymenERP.Finance.UnitTests;

/// <summary>AG-080 bridge: the producer's answer less Finance's own acceptances, free of the database (SENTETIK figures).</summary>
public sealed class FinanceSupplierReturnPendingBridgeTests
{
    private static readonly Guid Invoice = Guid.Parse("c0810000-0000-4000-8000-000000000001");
    private static readonly Guid Currency = Guid.Parse("c0810000-0000-4000-8000-000000000002");
    private static readonly Guid First = Guid.Parse("c0810000-0000-4000-8000-000000000003");
    private static readonly Guid Second = Guid.Parse("c0810000-0000-4000-8000-000000000004");

    private static readonly Dictionary<Guid, (Guid DocumentId, Guid InvoiceId, Guid CurrencyId, string AmountText)> None = [];

    [Fact]
    public void Nothing_waiting_is_zero_and_keeps_the_invoice_version()
    {
        var mapped = FinanceSupplierReturnPendingBridgeV1.Map(Answer(FinanceSupplierReturnSourceStatesV1.None, null), None);
        Assert.Equal(new FinanceSupplierReturnPendingV1(Invoice, Currency, "0", "7"), mapped);
    }

    [Theory] // 42,000.00 waits on two documents; each accepted one is taken off once, never below zero.
    [InlineData("42000.00", new string[0], "42000.00")]
    [InlineData("42000.00", new[] { "first:30000.00" }, "12000.00")]
    [InlineData("42000.00", new[] { "first:30000.00", "second:12000.00" }, "0.00")]
    [InlineData("42000.00", new[] { "first:50000.00" }, "0")]
    public void An_amount_is_less_the_accepted_documents_it_still_lists(string pending, string[] accepted, string expected)
    {
        var credits = accepted.Select(Credit).ToDictionary(x => x.DocumentId);
        var mapped = FinanceSupplierReturnPendingBridgeV1.Map(Answer(FinanceSupplierReturnSourceStatesV1.Amount, pending, First, Second, First),
            credits);
        Assert.NotNull(mapped);
        Assert.True(FinanceExactDecimalText.Equal(expected, mapped!.PendingPayable), mapped.PendingPayable);
    }

    [Theory]
    [InlineData(FinanceSupplierReturnSourceStatesV1.AmountUnavailable, null)]
    [InlineData(FinanceSupplierReturnSourceStatesV1.AmountUnavailable, "0")]
    [InlineData("Unknown", "10.00")]
    [InlineData(FinanceSupplierReturnSourceStatesV1.Amount, null)]
    [InlineData(FinanceSupplierReturnSourceStatesV1.Amount, "-1.00")]
    [InlineData(FinanceSupplierReturnSourceStatesV1.Amount, "abc")]
    public void An_unavailable_unknown_or_unreadable_answer_leaves_the_invoice_closed_never_zero(string state, string? pending) =>
        Assert.Null(FinanceSupplierReturnPendingBridgeV1.Map(Answer(state, pending, First), None));

    [Fact]
    public void A_credit_of_another_invoice_or_currency_or_an_unreadable_amount_is_not_understood()
    {
        var answer = Answer(FinanceSupplierReturnSourceStatesV1.Amount, "100.00", First);
        Assert.Null(FinanceSupplierReturnPendingBridgeV1.Map(answer, new Dictionary<Guid, (Guid DocumentId, Guid InvoiceId, Guid CurrencyId, string AmountText)> { [First] = (First, Guid.NewGuid(), Currency, "10.00") }));
        Assert.Null(FinanceSupplierReturnPendingBridgeV1.Map(answer, new Dictionary<Guid, (Guid DocumentId, Guid InvoiceId, Guid CurrencyId, string AmountText)> { [First] = (First, Invoice, Guid.NewGuid(), "10.00") }));
        Assert.Null(FinanceSupplierReturnPendingBridgeV1.Map(answer, new Dictionary<Guid, (Guid DocumentId, Guid InvoiceId, Guid CurrencyId, string AmountText)> { [First] = (First, Invoice, Currency, "x") }));
        Assert.Null(FinanceSupplierReturnPendingBridgeV1.Map(answer with { CurrencyId = null }, None));
        Assert.Null(FinanceSupplierReturnPendingBridgeV1.Map(answer with { InvoiceVersion = null }, None));
    }

    private static FinanceSupplierReturnSourceAnswerV1 Answer(string state, string? pending, params Guid[] documents) =>
        new(Invoice, state, pending, Currency, 7, documents);

    private static (Guid DocumentId, Guid InvoiceId, Guid CurrencyId, string AmountText) Credit(string text)
    {
        var parts = text.Split(':');
        return (parts[0] == "first" ? First : Second, Invoice, Currency, parts[1]);
    }
}
