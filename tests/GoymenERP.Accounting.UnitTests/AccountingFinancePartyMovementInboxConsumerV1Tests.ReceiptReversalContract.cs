using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Application.Inbox;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>
/// S9p part 2 contract for <c>finance.party-receipt.reversed.v1</c>: the treasury kind tells a cash receipt reversal (its
/// original is the source voucher the admission makes for the recorded cash receipt) from a bank receipt reversal (its
/// original is the person-prepared normal draft of the receipt id; the admission prepares nothing for a bank receipt). The
/// row's source is always the reversed receipt, never the reversal movement. All data is SENTETIK.
/// </summary>
public sealed partial class AccountingFinancePartyMovementInboxConsumerV1Tests
{
    private static readonly Guid RecordedReceipt = Guid.Parse("a7800000-0000-4000-8000-000000000010");
    private static readonly Guid ReceiptReversal = Guid.Parse("a7800000-0000-4000-8000-000000000031");

    [Fact]
    public async Task A_cash_receipt_reversal_is_held_pending_by_the_admission_and_its_reversal_row_names_the_admitted_cash_receipt()
    {
        var rig = new Rig(new AccountingFinanceAccountAnswerV1(3, [Debit, Credit]));
        var reversal = ReceiptReversalEvent(Guid.NewGuid(), "Cash", "1000.00", original: RecordedReceipt, reversal: ReceiptReversal,
            originalVersion: "2");

        await rig.Consumer.HandleAsync(reversal, CancellationToken.None);

        var held = Assert.Single(rig.Writes);
        Assert.Equal((AccountingSourceDocumentKindsV1.PartyCashReceipt, AccountingSourceDocumentAdmissionReasonsV1.FinanceReversalPending, ReceiptReversal),
            (held.Request.DocumentKind, held.ReasonCode, held.Request.InvoiceId));
        Assert.Null(held.Draft);

        var original = Read(Event(Receipt, "receipt", "Cash", "1000.00"))!;
        var row = AccountingFinanceRejectionReversalInboxConsumerV1.ReadPartyReversal(reversal, CompanyOf(Company));

        Assert.Equal((original.DocumentKind, original.InvoiceId, original.FinalizedVersion), (row.SourceKind, row.SourceId, row.OriginalSourceVersion!.Value));
        Assert.Equal(AccountingFinanceMovementVoucherPlanV1.DocumentId(AccountingSourceDocumentKindsV1.PartyCashReceipt, row.SourceId, "2"),
            original.SourceDocumentId);
        Assert.Equal((ReceiptReversal, held.Request.FinalizedVersion), (row.ReversalSourceId!.Value, row.ReversalSourceVersion!.Value));
        // The amount guard compares the reversal's own money with the original voucher's document amount and currency.
        Assert.Equal((1000m, (Guid?)original.CurrencyId), (row.ReversalAmount!.Value, row.ReversalCurrencyId));
        Assert.Equal(AccountingFinanceRejectionReversalInboxConsumerV1.PartyCashReceiptReversalReason, row.Reason);
    }

    [Fact]
    public void A_bank_receipt_reversal_is_not_admitted_here_and_its_row_names_the_reversed_receipt_not_the_reversal_movement()
    {
        var reversal = ReceiptReversalEvent(Guid.NewGuid(), "Bank", "1000.00", original: RecordedReceipt, reversal: ReceiptReversal,
            originalVersion: "2", reverser: Reverser);

        // C (eeb8b7cd) holds the reversal itself in sight as a party-bank-receipt document naming the receipt it takes back; it never
        // drafts a voucher for it. The reversal consumer's row has the same kind and names the receipt, not the reversal movement.
        var held = Read(reversal)!;
        Assert.Equal((AccountingSourceDocumentKindsV1.PartyBankReceipt, ReceiptReversal, 1L, (Guid?)RecordedReceipt),
            (held.DocumentKind, held.InvoiceId, held.FinalizedVersion, held.Finance!.ReversesSourceId));
        var row = AccountingFinanceRejectionReversalInboxConsumerV1.ReadPartyReversal(reversal, CompanyOf(Company));

        Assert.Equal((AccountingFinanceRejectionReversalInboxV1.PartyBankReceiptKind, RecordedReceipt, 2L, ReceiptReversal, 1L),
            (row.SourceKind, row.SourceId, row.OriginalSourceVersion!.Value, row.ReversalSourceId!.Value, row.ReversalSourceVersion!.Value));
        Assert.Equal((Reverser, Reverser, new DateOnly(2026, 12, 23)), (row.RejectedBy, row.RecordedBy, row.ReversalOn));
        Assert.Equal(AccountingFinanceRejectionReversalInboxConsumerV1.PartyBankReceiptReversalReason, row.Reason);
        Assert.True(AccountingFinanceRejectionReversalInboxV1.IsPartyKind(row.SourceKind));

        // A receipt reversal without a cash or bank treasury, or without a positive amount, is refused permanently.
        foreach (var bad in new[]
        {
            reversal with { PayloadJson = reversal.PayloadJson.Replace("\"kind\":\"Bank\"", "\"kind\":\"Card\"", StringComparison.Ordinal) },
            reversal with { PayloadJson = reversal.PayloadJson.Replace("\"amount\":\"1000.00\",\"currencyId\"", "\"amount\":\"-1\",\"currencyId\"", StringComparison.Ordinal) },
        })
            Assert.ThrowsAny<OutboxPermanentFailureException>(() => AccountingFinanceRejectionReversalInboxConsumerV1.ReadPartyReversal(bad, CompanyOf(Company)));
    }

    private static CompanyContext CompanyOf(Guid companyId)
    {
        var company = new CompanyContext();
        company.Set(companyId);
        return company;
    }
}
