using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Application.Inbox;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>
/// S9p contract between the two Accounting consumers of <c>finance.party-payment.reversed.v1</c>: the admission holds the
/// reversal as <c>finance_reversal_pending</c> without a draft, and the reversal consumer's row names exactly the original
/// document the admission stores for the original payment. All data is SENTETIK.
/// </summary>
public sealed partial class AccountingFinancePartyMovementInboxConsumerV1Tests
{
    private static readonly Guid OriginalPayment = Guid.Parse("a7800000-0000-4000-8000-000000000020");
    private static readonly Guid ReversalPayment = Guid.Parse("a7800000-0000-4000-8000-000000000021");
    private static readonly Guid Reverser = Guid.Parse("a7800000-0000-4000-8000-0000000000ab");

    [Theory]
    [InlineData("Cash")]
    [InlineData("Bank")]
    public async Task A_payment_reversal_is_held_pending_by_the_admission_and_its_reversal_row_names_the_admitted_original(string treasury)
    {
        var rig = new Rig(new AccountingFinanceAccountAnswerV1(3, [Debit, Credit]));
        var reversal = PaymentReversalEvent(Guid.NewGuid(), treasury, "1000.00");

        await rig.Consumer.HandleAsync(reversal, CancellationToken.None);

        var held = Assert.Single(rig.Writes);
        Assert.Equal((AccountingSourceDocumentAdmissionStatusV1.Waiting, AccountingSourceDocumentAdmissionReasonsV1.FinanceReversalPending),
            (held.Status, held.ReasonCode));
        Assert.Null(held.Draft);
        Assert.Empty(held.Request.Lines);
        Assert.Equal((OriginalPayment, "1"), (held.Request.Finance!.ReversesSourceId, held.Request.Finance.ReversesSourceVersion));
        Assert.Equal(AccountingFinanceMovementVoucherPlanV1.DocumentId(AccountingSourceDocumentKindsV1.PartyPayment, ReversalPayment, "1"),
            held.Request.SourceDocumentId);

        var original = Read(PaymentRecordedEvent(treasury))!;
        var company = new CompanyContext();
        company.Set(Company);
        var row = AccountingFinanceRejectionReversalInboxConsumerV1.ReadPartyReversal(reversal, company);

        Assert.Equal(AccountingFinanceMovementVoucherPlanV1.DocumentId(AccountingSourceDocumentKindsV1.PartyPayment, row.SourceId,
            row.OriginalSourceVersion!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)), original.SourceDocumentId);
        Assert.Equal((original.DocumentKind, original.InvoiceId, original.FinalizedVersion), (row.SourceKind, row.SourceId, row.OriginalSourceVersion!.Value));
        Assert.Equal(ReversalPayment, row.ReversalSourceId);
        Assert.Equal(held.Request.InvoiceId, row.ReversalSourceId);
        Assert.Equal(held.Request.FinalizedVersion, row.ReversalSourceVersion);
        Assert.Equal((Reverser, Reverser, new DateOnly(2026, 12, 23)), (row.RejectedBy, row.RecordedBy, row.ReversalOn));
        Assert.Equal((Guid?)null, row.ReversedBookValueId);
    }

    [Fact]
    public void The_reversal_consumer_subscribes_the_payment_and_receipt_reversals_of_the_party_events_and_refuses_what_the_shared_reader_refuses()
    {
        Assert.Equal(7, AccountingFinanceRejectionReversalInboxV1.Subscriptions.Count);
        // AG-078: a rejected employee advance takes the same path; the one-time re-read list stays as it was.
        Assert.Contains(AccountingFinanceRejectionReversalInboxV1.Subscriptions,
            x => x.EventType == AccountingEmployeeAdvanceMovementEventV1.RejectionReversed && x.Version == 1);
        Assert.False(AccountingFinanceRejectionReversalInboxV1.ReReads(AccountingFinanceRejectionReversalInboxV1.SourceName,
            AccountingEmployeeAdvanceMovementEventV1.RejectionReversed, 1));
        Assert.Contains(AccountingFinanceRejectionReversalInboxV1.Subscriptions,
            x => x.EventType == AccountingFinancePartyMovementEventV1.PaymentReversed && x.Version == 1);
        Assert.Contains(AccountingFinanceRejectionReversalInboxV1.Subscriptions,
            x => x.EventType == AccountingFinancePartyMovementEventV1.ReceiptReversed && x.Version == 1);
        Assert.Contains(AccountingFinanceRejectionReversalInboxV1.Subscriptions,
            x => x.EventType == AccountingFinancePartyMovementEventV1.OffsetReversalApproved && x.Version == 1);
        foreach (var party in new[] { AccountingFinancePartyMovementEventV1.PaymentReversed, AccountingFinancePartyMovementEventV1.ReceiptReversed,
            AccountingFinancePartyMovementEventV1.OffsetReversalApproved })
            Assert.False(AccountingFinanceRejectionReversalInboxV1.ReReads(AccountingFinanceRejectionReversalInboxV1.SourceName, party, 1));

        var company = new CompanyContext();
        company.Set(Company);
        var good = PaymentReversalEvent(Guid.NewGuid(), "Bank", "1000.00");
        foreach (var bad in new[]
        {
            good with { PayloadJson = good.PayloadJson.Replace("\"reversesSourceId\":\"" + OriginalPayment + "\"", "\"reversesSourceId\":null", StringComparison.Ordinal) },
            good with { PayloadJson = good.PayloadJson.Replace("\"recordedBy\":\"" + Reverser + "\"", "\"recordedBy\":\"SENTETIK-bad\"", StringComparison.Ordinal) },
            good with { EventType = AccountingFinancePartyMovementEventV1.PaymentRecorded },
            good with { PayloadJson = good.PayloadJson.Replace("\"money\":{\"amount\":\"1000.00\"", "\"money\":{\"amount\":\"0\"", StringComparison.Ordinal) },
        })
            Assert.ThrowsAny<OutboxPermanentFailureException>(() => AccountingFinanceRejectionReversalInboxConsumerV1.ReadPartyReversal(bad, company));
        var foreign = new CompanyContext();
        foreign.Set(Guid.NewGuid());
        Assert.ThrowsAny<OutboxPermanentFailureException>(() => AccountingFinanceRejectionReversalInboxConsumerV1.ReadPartyReversal(good, foreign));
    }

    internal const string TryCurrency = "9e60dcf0-f4bd-5bca-b464-f9a2db98e31a";

    internal static WorkInboxEventV1 PaymentReversalEvent(Guid eventId, string treasury, string amount, Guid? company = null,
        Guid? original = null, Guid? reversal = null, string originalVersion = "1", string day = "2026-12-23", Guid? reverser = null,
        string currency = TryCurrency) =>
        PartyReversalEvent(AccountingFinancePartyMovementEventV1.PaymentReversed, "payment", eventId, treasury, amount, company,
            original ?? OriginalPayment, reversal ?? ReversalPayment, originalVersion, day, reverser, currency);

    /// <summary>S9p part 2: a receipt reversal (cash or bank by its treasury kind); SENTETIK.</summary>
    internal static WorkInboxEventV1 ReceiptReversalEvent(Guid eventId, string treasury, string amount, Guid? company = null,
        Guid? original = null, Guid? reversal = null, string originalVersion = "1", string day = "2026-12-23", Guid? reverser = null,
        string currency = TryCurrency) =>
        PartyReversalEvent(AccountingFinancePartyMovementEventV1.ReceiptReversed, "receipt", eventId, treasury, amount, company,
            original ?? OriginalPayment, reversal ?? ReversalPayment, originalVersion, day, reverser, currency);

    private static WorkInboxEventV1 PartyReversalEvent(string eventType, string sourceKind, Guid eventId, string treasury, string amount,
        Guid? company, Guid original, Guid reversal, string originalVersion, string day, Guid? reverser, string currency)
    {
        var companyId = company ?? Company;
        var tl = currency == TryCurrency ? $$"""{"state":"NotApplicable","amount":"{{amount}}"}""" : """{"state":"Pending","amount":null}""";
        var json = $$"""
            {"eventId":"{{eventId}}","companyId":"{{companyId}}","sourceKind":"{{sourceKind}}","sourceId":"{{reversal}}","sourceVersion":"1",
            "partyId":"a7800000-0000-4000-8000-000000000003","companyAccountId":"a7800000-0000-4000-8000-000000000004",
            "treasury":{"kind":"{{treasury}}","accountId":"{{Treasury}}"},"money":{"amount":"{{amount}}","currencyId":"{{currency}}"},
            "tlEquivalent":{{tl}},"economicDay":"{{day}}","recordedAtUtc":"{{day}}T09:00:00+00:00",
            "recordedBy":"{{reverser ?? Reverser}}","profile":{"profileId":"SENTETIK-profile","version":"4"},
            "reversesSourceId":"{{original}}","reversesSourceVersion":"{{originalVersion}}"}
            """;
        return new(AccountingFinancePartyMovementEventV1.SourceName, eventId, companyId, eventType, 1,
            json, DateTimeOffset.Parse(day + "T09:00:00Z", System.Globalization.CultureInfo.InvariantCulture), "SENTETIK-reversal", null);
    }

    private static WorkInboxEventV1 PaymentRecordedEvent(string treasury)
    {
        var id = Guid.NewGuid();
        var json = $$"""
            {"eventId":"{{id}}","companyId":"{{Company}}","sourceKind":"payment","sourceId":"{{OriginalPayment}}","sourceVersion":"1",
            "partyId":"a7800000-0000-4000-8000-000000000003","companyAccountId":"a7800000-0000-4000-8000-000000000004",
            "treasury":{"kind":"{{treasury}}","accountId":"{{Treasury}}"},"money":{"amount":"1000.00","currencyId":"9e60dcf0-f4bd-5bca-b464-f9a2db98e31a"},
            "tlEquivalent":{"state":"NotApplicable","amount":"1000.00"},"economicDay":"2026-12-22","recordedAtUtc":"2026-12-22T09:00:00+00:00",
            "recordedBy":"a7800000-0000-4000-8000-0000000000aa","profile":{"profileId":"SENTETIK-profile","version":"4"},
            "reversesSourceId":null,"reversesSourceVersion":null}
            """;
        return new(AccountingFinancePartyMovementEventV1.SourceName, id, Company, AccountingFinancePartyMovementEventV1.PaymentRecorded, 1, json,
            DateTimeOffset.UnixEpoch, "SENTETIK-corr", null);
    }
}
