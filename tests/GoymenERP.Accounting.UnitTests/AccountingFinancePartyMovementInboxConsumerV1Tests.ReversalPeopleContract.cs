using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.Modules.Accounting.Application.Inbox;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>
/// FNS-D237 ruling: the optional people Finance adds to party reversal events (<c>reversesRecordedBy</c>,
/// <c>reversesPreparedBy</c>, <c>preparedBy</c>); older events carry none of them. All data is SENTETIK.
/// </summary>
public sealed partial class AccountingFinancePartyMovementInboxConsumerV1Tests
{
    internal static readonly Guid OriginalEntry = Guid.Parse("a7800000-0000-4000-8000-0000000000e1");
    internal static readonly Guid OriginalProposer = Guid.Parse("a7800000-0000-4000-8000-0000000000e2");
    internal static readonly Guid ReversalProposer = Guid.Parse("a7800000-0000-4000-8000-0000000000e3");

    [Fact]
    public void Party_reversal_events_read_the_optional_finance_people_when_sent_and_none_on_older_events()
    {
        var company = CompanyOf(Company);
        foreach (var plain in new[]
        {
            PaymentReversalEvent(Guid.NewGuid(), "Bank", "1000.00"), ReceiptReversalEvent(Guid.NewGuid(), "Bank", "1000.00"),
            ReceiptReversalEvent(Guid.NewGuid(), "Cash", "1000.00"), OffsetReversalEvent(Guid.NewGuid(), "1000.00"),
        })
        {
            var old = AccountingFinanceRejectionReversalInboxConsumerV1.ReadPartyReversal(plain, company);
            Assert.Equal(((Guid?)null, (Guid?)null, (Guid?)null), (old.ReversesRecordedBy, old.ReversesPreparedBy, old.ReversalPreparedBy));
            var sent = AccountingFinanceRejectionReversalInboxConsumerV1.ReadPartyReversal(
                WithPeople(plain, OriginalEntry, OriginalProposer, ReversalProposer), company);
            Assert.Equal(((Guid?)OriginalEntry, (Guid?)OriginalProposer, (Guid?)ReversalProposer),
                (sent.ReversesRecordedBy, sent.ReversesPreparedBy, sent.ReversalPreparedBy));
            Assert.Equal((Reverser, Reverser), (sent.RejectedBy, sent.RecordedBy));
            var empty = AccountingFinanceRejectionReversalInboxConsumerV1.ReadPartyReversal(
                plain with { PayloadJson = plain.PayloadJson.TrimEnd()[..^1] + ",\"reversesRecordedBy\":\"\",\"preparedBy\":null}" }, company);
            Assert.Equal(((Guid?)null, (Guid?)null), (empty.ReversesRecordedBy, empty.ReversalPreparedBy));
            Assert.ThrowsAny<OutboxPermanentFailureException>(() => AccountingFinanceRejectionReversalInboxConsumerV1.ReadPartyReversal(
                plain with { PayloadJson = plain.PayloadJson.TrimEnd()[..^1] + ",\"preparedBy\":\"SENTETIK-kisi\"}" }, company));
        }

        Assert.Equal(("reversesRecordedBy", "reversesPreparedBy", "preparedBy"), (AccountingFinanceRejectionReversalInboxConsumerV1.ReversesRecordedByField,
            AccountingFinanceRejectionReversalInboxConsumerV1.ReversesPreparedByField, AccountingFinanceRejectionReversalInboxConsumerV1.PreparedByField));
    }

    /// <summary>The same event with Finance's optional people added (SENTETIK).</summary>
    internal static WorkInboxEventV1 WithPeople(WorkInboxEventV1 envelope, Guid? reversesRecordedBy, Guid? reversesPreparedBy, Guid? preparedBy)
    {
        var json = envelope.PayloadJson.TrimEnd()[..^1];
        if (reversesRecordedBy is { } a) json += $",\"reversesRecordedBy\":\"{a}\"";
        if (reversesPreparedBy is { } b) json += $",\"reversesPreparedBy\":\"{b}\"";
        if (preparedBy is { } c) json += $",\"preparedBy\":\"{c}\"";
        return envelope with { PayloadJson = json + "}" };
    }
}
