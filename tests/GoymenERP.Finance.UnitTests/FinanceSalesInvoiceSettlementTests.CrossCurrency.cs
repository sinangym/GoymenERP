using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// FX-D (FNS-D159): a TRY receipt of 350 settles a foreign installment of 10 at a rate of 35. The settlement proof reads
/// the receipt side in TRY and the item side in the item's currency; the official reversal proof does the same for a
/// released cross-currency allocation. SENTETIK.
/// </summary>
public sealed partial class FinanceSalesInvoiceSettlementTests
{
    private static readonly Guid Lira = Guid.Parse("26262626-2626-4262-8262-262626262626");

    [Fact]
    public void A_try_receipt_that_settled_a_foreign_installment_settles_the_invoice_on_its_item_side()
    {
        var proof = CrossCurrency(Proof("0"));
        Assert.Equal(FinanceSalesInvoiceSettlementStatusV1.Settled, Project(proof).Status);

        // The item side, not the receipt side, is what closed the installment.
        proof.Allocations[0].ItemAmountText = "9";
        Assert.Equal(FinanceSalesInvoiceSettlementStatusV1.Unknown, Project(proof).Status);
        proof.Allocations[0].ItemAmountText = "10";
        proof.Allocations[0].ItemCurrencyId = Lira;
        Assert.Equal(FinanceSalesInvoiceSettlementStatusV1.Unknown, Project(proof).Status);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_released_cross_currency_allocation_does_not_block_the_official_reversal(bool inCancellation)
    {
        var proof = CrossCurrency(ReversedProof(releasedAllocation: true, inCancellation));
        proof.States[0].UnallocatedAmountText = "350";
        Assert.Equal(FinanceSalesInvoiceSettlementStatusV1.OfficiallyReversed, Project(proof).Status);

        // The receipt is checked in its own currency and amount.
        proof.States[0].UnallocatedAmountText = "10";
        Assert.Equal(FinanceSalesInvoiceSettlementStatusV1.Unknown, Project(proof).Status);
    }

    /// <summary>Turns the first receipt of <paramref name="proof"/> into a TRY receipt of 350 for the 10 item.</summary>
    private static FinanceSalesInvoiceSettlementReaderV1.Snapshot CrossCurrency(FinanceSalesInvoiceSettlementReaderV1.Snapshot proof)
    {
        var source = proof.Sources[0];
        source.CurrencyId = Lira; source.AmountText = "350";
        var money = proof.Events.Single(x => x.SourceId == source.Id);
        money.CurrencyId = Lira; money.AmountText = "350";
        var state = proof.States.Single(x => x.SourceId == source.Id);
        state.CurrencyId = Lira; state.OriginalAmountText = "350";
        var allocation = proof.Allocations.Single(x => x.SourceId == source.Id);
        allocation.CurrencyId = Lira; allocation.AmountText = "350";
        allocation.ItemCurrencyId = Currency; allocation.ItemAmountText = "10";
        allocation.ExchangeRateText = "35"; allocation.RateDay = new DateOnly(2026, 11, 26);
        return proof;
    }
}
