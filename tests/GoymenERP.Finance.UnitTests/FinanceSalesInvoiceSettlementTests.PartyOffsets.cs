using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;

namespace GoymenERP.Finance.UnitTests;

/// <summary>FX-F (review B P2): the Sales-read settlement proof counts an approved party offset on the receivable item.</summary>
public sealed partial class FinanceSalesInvoiceSettlementTests
{
    [Theory]
    [InlineData("10", "0", FinanceSalesInvoiceSettlementStatusV1.Settled)]
    [InlineData("4", "6", FinanceSalesInvoiceSettlementStatusV1.Open)]
    public void An_approved_offset_settles_the_receivable_item_like_a_collection(string offset, string outstanding,
        FinanceSalesInvoiceSettlementStatusV1 expected)
    {
        var proof = OffsetProof(outstanding, Offset(offset));
        Assert.Equal(expected, Project(proof).Status);
    }

    [Theory]
    [InlineData("account")]
    [InlineData("currency")]
    [InlineData("amount")]
    [InlineData("missing")]
    [InlineData("pending")]
    public void An_offset_that_does_not_explain_the_outstanding_makes_the_settlement_unknown(string fault)
    {
        var offset = Offset("4");
        var offsets = fault switch
        {
            "account" => new[] { Mutate(offset, x => x.CompanyAccountId = Guid.NewGuid()) },
            "currency" => [Mutate(offset, x => x.CurrencyId = Guid.NewGuid())],
            "amount" => [Mutate(offset, x => x.AmountText = "3")],
            "missing" => [],
            _ => [Mutate(offset, x => x.Status = FinancePartyOffsetStatuses.Proposed)],
        };
        Assert.Equal(FinanceSalesInvoiceSettlementStatusV1.Unknown, Project(OffsetProof("6", offsets)).Status);
    }

    [Fact]
    public void A_reversed_offset_no_longer_settles_the_item_and_a_stray_reversal_makes_it_unknown()
    {
        // FX-F3: the approved reversal restored the outstanding; the offset no longer counts as applied.
        var offset = Offset("4");
        var reversal = Reversal(offset.Id);
        Assert.Equal(FinanceSalesInvoiceSettlementStatusV1.Open,
            Project(OffsetProof("10", offset) with { OffsetReversals = [reversal] }).Status);
        Assert.Equal(FinanceSalesInvoiceSettlementStatusV1.Unknown,
            Project(OffsetProof("6", offset) with { OffsetReversals = [reversal] }).Status);
        Assert.Equal(FinanceSalesInvoiceSettlementStatusV1.Unknown,
            Project(OffsetProof("10", offset) with { OffsetReversals = [Mutate(Reversal(offset.Id), x => x.Status = FinancePartyOffsetStatuses.Proposed)] }).Status);
    }

    private static FinancePartyOffsetReversalRow Reversal(Guid offsetId) => new()
    {
        Id = Guid.NewGuid(), CompanyId = Company, OffsetId = offsetId, OccurredOn = new DateOnly(2026, 11, 25),
        Reason = "SENTETIK", Status = FinancePartyOffsetStatuses.Approved, ProposedBy = "SENTETIK-a", ProposedAtUtc = Now,
        DecidedBy = "SENTETIK-b", DecidedAtUtc = Now, Version = 2,
    };

    private static FinancePartyOffsetReversalRow Mutate(FinancePartyOffsetReversalRow row, Action<FinancePartyOffsetReversalRow> change)
    {
        change(row);
        return row;
    }

    private static FinancePartyOffsetRow Offset(string amount) => new()
    {
        Id = Guid.NewGuid(), CompanyId = Company, PartyId = Party, CompanyAccountId = Account, CurrencyId = Currency,
        ReceivableOpenItemId = Guid.Empty, PayableOpenItemId = Guid.NewGuid(), AmountText = amount,
        OccurredOn = new DateOnly(2026, 11, 20), Reason = "SENTETIK", Status = FinancePartyOffsetStatuses.Approved,
        ProposedBy = "SENTETIK-a", ProposedAtUtc = Now, DecidedBy = "SENTETIK-b", DecidedAtUtc = Now, Version = 2,
    };

    private static FinancePartyOffsetRow Mutate(FinancePartyOffsetRow row, Action<FinancePartyOffsetRow> change)
    {
        change(row);
        return row;
    }

    /// <summary>One receivable installment of 10 lowered only by the given offsets (no collection).</summary>
    private static FinanceSalesInvoiceSettlementReaderV1.Snapshot OffsetProof(string outstanding, params FinancePartyOffsetRow[] offsets)
    {
        var proof = Proof("10");
        var item = proof.Items[0];
        item.OutstandingAmountText = outstanding;
        item.Status = outstanding == "0" ? FinanceOpenItemStatuses.Closed : FinanceOpenItemStatuses.Open;
        foreach (var offset in offsets) offset.ReceivableOpenItemId = item.Id;
        // The reader loads approved offsets only; a pending one in the proof stands for a corrupt read.
        return proof with { Offsets = offsets };
    }
}
