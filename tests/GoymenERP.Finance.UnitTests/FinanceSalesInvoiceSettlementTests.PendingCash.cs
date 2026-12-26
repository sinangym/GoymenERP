using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// 2A v3.1: an invoice closed by a
/// cash receipt still waiting for its second person (FNS-D207) is Open, not Settled; it settles once the receipt is approved.
/// The official reversal proof reads the same snapshot unchanged: an active allocation of such a receipt still blocks it.
/// </summary>
public sealed partial class FinanceSalesInvoiceSettlementTests
{
    [Theory]
    [InlineData(ReceiptApprovalStatuses.Pending, FinanceSalesInvoiceSettlementStatusV1.Open)]
    [InlineData(ReceiptApprovalStatuses.Rejected, FinanceSalesInvoiceSettlementStatusV1.Open)]
    [InlineData(ReceiptApprovalStatuses.Approved, FinanceSalesInvoiceSettlementStatusV1.Settled)]
    public void An_invoice_closed_by_a_cash_receipt_settles_only_once_the_receipt_is_approved(int approval,
        FinanceSalesInvoiceSettlementStatusV1 expected)
    {
        var proof = Proof("0", "0");
        // One of the two closing receipts is a cash receipt in the given FNS-D207 state; the other is a bank receipt.
        AsCash(proof.Sources[0], approval);

        var result = Project(proof);

        Assert.Equal(expected, result.Status);
        Assert.Equal((Batch, "invoice:v4"), (result.ScopeId, result.SourceVersion));
    }

    [Fact]
    public void The_official_reversal_proof_is_unchanged_by_a_pending_cash_receipt()
    {
        // Released by the cancellation (FNS-D14): the reversal is complete whatever the receipt's approval state.
        var released = ReversedProof(releasedAllocation: true);
        AsCash(released.Sources[0], ReceiptApprovalStatuses.Pending);
        Assert.Equal(FinanceSalesInvoiceSettlementStatusV1.OfficiallyReversed, Project(released).Status);

        // Still active: no reversal proof, exactly as for a bank receipt — the pending allocation stays binding.
        var active = ReversedProof(releasedAllocation: true);
        AsCash(active.Sources[0], ReceiptApprovalStatuses.Pending);
        active.Allocations[0].Status = FinanceAllocationStatuses.Active;
        var result = Project(active);
        Assert.Equal(FinanceSalesInvoiceSettlementStatusV1.Unknown, result.Status);
        Assert.Null(result.ScopeId);
    }

    private static void AsCash(ReceiptDraftRow source, int approval)
    {
        source.TreasuryKind = TreasuryKinds.Cash;
        source.ApprovalStatus = approval;
        source.ApprovedBy = approval == ReceiptApprovalStatuses.Approved ? "SENTETIK-checker" : null;
        source.ApprovedAtUtc = approval == ReceiptApprovalStatuses.Approved ? Now : null;
    }
}
