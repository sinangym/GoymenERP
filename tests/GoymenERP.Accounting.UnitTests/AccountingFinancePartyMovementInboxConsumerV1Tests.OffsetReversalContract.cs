using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Application.Inbox;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>
/// S9p part 3 contract for <c>finance.party-offset.reversal-approved.v1</c>: the admission holds the reversal
/// (<c>party-offset-reversal</c>) as <c>finance_reversal_pending</c> without a draft, and the reversal consumer's row names
/// exactly the <c>party-offset</c> document the admission stores for the approved offset. All data is SENTETIK.
/// </summary>
public sealed partial class AccountingFinancePartyMovementInboxConsumerV1Tests
{
    private static readonly Guid ApprovedOffset = Guid.Parse("a7800000-0000-4000-8000-000000000040");
    private static readonly Guid OffsetReversal = Guid.Parse("a7800000-0000-4000-8000-000000000041");

    [Fact]
    public async Task An_offset_reversal_is_held_pending_by_the_admission_and_its_reversal_row_names_the_admitted_offset_at_the_same_amount()
    {
        var rig = new Rig(new AccountingFinanceAccountAnswerV1(3, [Debit, Credit]));
        var reversal = OffsetReversalEvent(Guid.NewGuid(), "1000.00");

        await rig.Consumer.HandleAsync(reversal, CancellationToken.None);

        var held = Assert.Single(rig.Writes);
        Assert.Equal((AccountingSourceDocumentKindsV1.PartyOffsetReversal, AccountingSourceDocumentAdmissionReasonsV1.FinanceReversalPending,
            OffsetReversal, (Guid?)ApprovedOffset), (held.Request.DocumentKind, held.ReasonCode, held.Request.InvoiceId, held.Request.Finance!.ReversesSourceId));
        Assert.Null(held.Draft);

        var original = Read(OffsetEvent(AccountingFinancePartyMovementEventV1.OffsetApproved, "party-offset", Guid.NewGuid(), ApprovedOffset, "3",
            null, null, "1000.00"))!;
        var row = AccountingFinanceRejectionReversalInboxConsumerV1.ReadPartyReversal(reversal, CompanyOf(Company));

        Assert.Equal((original.DocumentKind, original.InvoiceId, original.FinalizedVersion), (row.SourceKind, row.SourceId, row.OriginalSourceVersion!.Value));
        Assert.Equal(AccountingFinanceMovementVoucherPlanV1.DocumentId(AccountingSourceDocumentKindsV1.PartyOffset, row.SourceId, "3"), original.SourceDocumentId);
        Assert.Equal((OffsetReversal, 2L, Reverser, Reverser), (row.ReversalSourceId!.Value, row.ReversalSourceVersion!.Value, row.RejectedBy, row.RecordedBy));
        // Full by construction: Finance names the offset's own amount; the guard compares it with the original voucher's.
        Assert.Equal((decimal.Parse(original.DocumentTotals.Payable, System.Globalization.CultureInfo.InvariantCulture), (Guid?)original.CurrencyId),
            (row.ReversalAmount!.Value, row.ReversalCurrencyId));
        Assert.Equal(AccountingFinanceRejectionReversalInboxConsumerV1.PartyOffsetReversalReason, row.Reason);
        Assert.Contains(AccountingFinanceRejectionReversalInboxV1.Subscriptions,
            x => x.EventType == AccountingFinancePartyMovementEventV1.OffsetReversalApproved && x.Version == 1);
        Assert.False(AccountingFinanceRejectionReversalInboxV1.ReReads(AccountingFinanceRejectionReversalInboxV1.SourceName,
            AccountingFinancePartyMovementEventV1.OffsetReversalApproved, 1));
        Assert.ThrowsAny<OutboxPermanentFailureException>(() => AccountingFinanceRejectionReversalInboxConsumerV1.ReadPartyReversal(
            reversal with { PayloadJson = reversal.PayloadJson.Replace("\"profile\":null", "\"profile\":{\"profileId\":\"SENTETIK\",\"version\":\"1\"}",
                StringComparison.Ordinal) }, CompanyOf(Company)));
    }

    internal static WorkInboxEventV1 OffsetReversalEvent(Guid eventId, string amount, Guid? company = null, Guid? original = null,
        Guid? reversal = null, string originalVersion = "3", string day = "2026-12-23", Guid? reverser = null) =>
        OffsetEvent(AccountingFinancePartyMovementEventV1.OffsetReversalApproved, "party-offset-reversal", eventId, reversal ?? OffsetReversal, "2",
            original ?? ApprovedOffset, originalVersion, amount, company, day, reverser);

    private static WorkInboxEventV1 OffsetEvent(string eventType, string sourceKind, Guid eventId, Guid sourceId, string sourceVersion,
        Guid? reverses, string? reversesVersion, string amount, Guid? company = null, string day = "2026-12-23", Guid? recordedBy = null)
    {
        var companyId = company ?? Company;
        var json = $$"""
            {"eventId":"{{eventId}}","companyId":"{{companyId}}","sourceKind":"{{sourceKind}}","sourceId":"{{sourceId}}","sourceVersion":"{{sourceVersion}}",
            "partyId":"a7800000-0000-4000-8000-000000000003","companyAccountId":"a7800000-0000-4000-8000-000000000004","treasury":null,
            "money":{"amount":"{{amount}}","currencyId":"{{TryCurrency}}"},"tlEquivalent":{"state":"NotApplicable","amount":"{{amount}}"},
            "economicDay":"{{day}}","recordedAtUtc":"{{day}}T09:00:00+00:00","recordedBy":"{{recordedBy ?? Reverser}}","profile":null,
            "reversesSourceId":{{(reverses is { } id ? $"\"{id}\"" : "null")}},"reversesSourceVersion":{{(reversesVersion is null ? "null" : $"\"{reversesVersion}\"")}},
            "offset":{"receivableOpenItemId":"a7800000-0000-4000-8000-000000000051","payableOpenItemId":"a7800000-0000-4000-8000-000000000052","realizedExchangeDifferenceIds":[]} }
            """;
        return new(AccountingFinancePartyMovementEventV1.SourceName, eventId, companyId, eventType, 1, json,
            DateTimeOffset.Parse(day + "T09:00:00Z", System.Globalization.CultureInfo.InvariantCulture), "SENTETIK-offset", null);
    }
}
