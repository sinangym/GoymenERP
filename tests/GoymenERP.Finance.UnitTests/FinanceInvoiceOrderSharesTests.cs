using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;

namespace GoymenERP.Finance.UnitTests;

/// <summary>FNS-D277 / FNS-D290 (kural): the certain open minimum per order. SENTETIK figures; A = 300, B = 200 of one 500 invoice.</summary>
public sealed class FinanceInvoiceOrderSharesTests
{
    private static readonly Guid A = Guid.Parse("7d277000-0000-4000-8000-00000000000a");
    private static readonly Guid B = Guid.Parse("7d277000-0000-4000-8000-00000000000b");

    [Theory]
    // closed by A's advances, by B's, without an order -> certain A, certain B
    [InlineData("0", "0", "0", "300", "200")]
    [InlineData("0", "0", "150", "150", "50")]
    [InlineData("150", "0", "0", "150", "200")]
    [InlineData("0", "150", "0", "300", "50")]
    [InlineData("90", "60", "0", "210", "140")]
    [InlineData("300", "200", "0", "0", "0")]
    [InlineData("0", "0", "500", "0", "0")]
    public void FNS_D290_money_without_an_order_leaves_only_the_certain_minimum_and_linked_money_only_its_own_order(string byA,
        string byB, string without, string certainA, string certainB)
    {
        var open = 500m - D(byA) - D(byB) - D(without);
        var certain = Measure(open, byA, byB)!;
        Assert.Equal((D(certainA), D(certainB)), (D(certain.Of(A).Text), D(certain.Of(B).Text)));
    }

    [Fact]
    public void A_proven_return_lowers_its_own_order_alone_before_and_after_Finance_accepts_it()
    {
        var pending = Measure(500m, returnedA: "100", pending: "100")!;
        var accepted = Measure(400m, returnedA: "100", accepted: "100")!;
        foreach (var certain in new[] { pending, accepted })
            Assert.Equal((200m, 200m), (D(certain.Of(A).Text), D(certain.Of(B).Text)));
    }

    [Fact]
    public void An_unproven_return_is_held_back_from_every_order_and_names_its_own_reason()
    {
        var certain = Measure(500m, unproven: "50", pending: "50")!;
        Assert.Equal((250m, 150m), (D(certain.Of(A).Text), D(certain.Of(B).Text)));
        Assert.Null(certain.Refusal(B, Exact("150")));
        Assert.Equal(FinanceSupplierAdvanceCodesV1.ReturnShareUnproven, certain.Refusal(B, Exact("200")));
        Assert.Equal(FinanceSupplierAdvanceCodesV1.ExceedsOrderShare, certain.Refusal(B, Exact("200.01")));
        Assert.Equal(FinanceSupplierAdvanceCodesV1.ExceedsOrderShare, certain.Refusal(Guid.NewGuid(), Exact("0.01")));
    }

    [Fact]
    public void An_accepted_credit_the_producer_did_not_name_and_an_advance_beyond_its_share_are_money_of_unknown_order()
    {
        // 100 accepted, but the producer names no returned goods: nobody's part is certain.
        var unnamed = Measure(400m, accepted: "100")!;
        Assert.Equal((200m, 100m), (D(unnamed.Of(A).Text), D(unnamed.Of(B).Text)));
        // A's freed advance closed 350: 300 its own, 50 of the rest.
        var beyond = Measure(150m, byA: "350")!;
        Assert.Equal((0m, 150m), (D(beyond.Of(A).Text), D(beyond.Of(B).Text)));
    }

    [Fact]
    public void Shares_that_pass_the_invoice_repeat_an_order_or_cannot_be_read_make_nothing_certain()
    {
        foreach (var orders in new FinanceInvoiceOrderShareV1[][] { [new(A, "300"), new(B, "200.01")], [new(A, "100"), new(A, "100")],
                     [new(A, "x")], [new(A, "1", "x")], [new(Guid.Empty, "1")] })
            Assert.Null(FinanceInvoiceOrderShares.Measure(orders, Exact("500"), Exact("500"),
                new Dictionary<Guid, FinanceExactDecimalText>(), Exact("0"), Exact("0"), Exact("0")));
    }

    private static FinanceInvoiceOrderShares.Certain? Measure(decimal open, string byA = "0", string byB = "0", string returnedA = "0",
        string unproven = "0", string accepted = "0", string pending = "0") => FinanceInvoiceOrderShares.Measure(
        [new(A, "300", returnedA), new(B, "200")], Exact("500"), Exact(open.ToString(System.Globalization.CultureInfo.InvariantCulture)),
        new Dictionary<Guid, FinanceExactDecimalText> { [A] = Exact(byA), [B] = Exact(byB) }, Exact(unproven), Exact(accepted), Exact(pending));

    private static FinanceExactDecimalText Exact(string text) =>
        FinanceExactDecimalText.TryParseNonNegative(text, out var value) ? value : throw new FormatException(text);

    private static decimal D(string text) => decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
}
