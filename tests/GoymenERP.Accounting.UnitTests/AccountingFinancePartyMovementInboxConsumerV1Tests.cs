using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Application.Inbox;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>AG-078: a Finance movement event becomes one draft on exactly mapped accounts, or a visible waiting document. All data is SENTETIK.</summary>
public sealed partial class AccountingFinancePartyMovementInboxConsumerV1Tests
{
    private const string Receipt = "finance.party-receipt.recorded.v1";
    private const string Payment = "finance.party-payment.recorded.v1";
    private static readonly Guid Company = Guid.Parse("a7800000-0000-4000-8000-000000000001");
    private static readonly Guid Treasury = Guid.Parse("a7800000-0000-4000-8000-0000000000c1");
    private static readonly Guid Debit = Guid.Parse("a7800000-0000-4000-8000-0000000000d1");
    private static readonly Guid Credit = Guid.Parse("a7800000-0000-4000-8000-0000000000d2");

    /// <summary>1,000 cash receipt: cash debit, party credit. 480,000 bank payment: bank credit, party debit.</summary>
    [Theory]
    [InlineData(Receipt, "receipt", "Cash", "1000.00", "party-cash-receipt", "cash", 1)]
    [InlineData(Payment, "payment", "Bank", "480000.00", "party-payment", "bank", 2)]
    public async Task A_movement_asks_only_for_its_own_accounts_and_books_one_balanced_draft(string type, string source, string treasury,
        string amount, string kind, string key, int side)
    {
        var rig = new Rig(new AccountingFinanceAccountAnswerV1(3, [Debit, Credit]));

        await rig.Consumer.HandleAsync(Event(type, source, treasury, amount), CancellationToken.None);

        Assert.Equal([new("treasury", key, Treasury, null), new(kind, "party", null, null)], rig.Questions);
        var write = Assert.Single(rig.Writes);
        Assert.Equal((kind, AccountingSourceDocumentAdmissionStatusV1.Admitted, 3L, (string?)null),
            (write.Request.DocumentKind, write.Status, write.Draft!.MappingVersion, write.WaitingRequestJson));
        Assert.Equal([(key, side, Debit), ("party", 3 - side, Credit)], write.Draft.Lines.Select(line => (line.MappingKey, line.Side, line.AccountId)));
        Assert.Equal(write.Draft.Lines[0].Amount, write.Draft.Lines[1].Amount);
        Assert.Equal(("SENTETIK-profile", "4"), (write.Request.Finance!.OwnerProfileId, write.Request.Finance.OwnerProfileVersion));
    }

    [Fact]
    public void The_same_movement_under_another_event_id_is_the_same_document_and_content()
    {
        var first = Read(Event(Receipt, "receipt", "Cash", "1000.00"))!;
        var again = Read(Event(Receipt, "receipt", "Cash", "1000.00"))!;

        Assert.NotEqual(first.CausationId, again.CausationId);
        Assert.Equal((first.IdempotencyKey, first.SourceDocumentId, first.Finance), (again.IdempotencyKey, again.SourceDocumentId, again.Finance));
    }

    /// <summary>A missing account, an unknown TL amount and a counter record wait with their frozen content; no draft and no guess.</summary>
    [Theory]
    [InlineData(null, "NotApplicable", "mapping_pending")]
    [InlineData(null, "Pending", "finance_tl_pending")]
    [InlineData("a7800000-0000-4000-8000-0000000000ff", "NotApplicable", "finance_reversal_pending")]
    public async Task What_cannot_be_booked_yet_is_held_with_its_content(string? reverses, string tl, string reason)
    {
        var rig = new Rig(reverses is null ? new AccountingFinanceAccountAnswerV1(3, [Debit, null]) : new AccountingFinanceAccountAnswerV1(3, [Debit, Credit]));

        await rig.Consumer.HandleAsync(Event(reverses is null ? Receipt : "finance.party-receipt.reversed.v1", "receipt", "Cash", "1000.00", tl, reverses),
            CancellationToken.None);

        var write = Assert.Single(rig.Writes);
        Assert.Equal((AccountingSourceDocumentAdmissionStatusV1.Waiting, reason), (write.Status, write.ReasonCode));
        Assert.Null(write.Draft);
        var held = AccountingWaitingSourceDocumentV1.Thaw(write.WaitingRequestJson, Company, write.Request.SourceDocumentId)!;
        Assert.Equal(write.Request.Finance, held.Finance);
    }

    [Fact]
    public async Task A_bank_receipt_is_left_to_its_person_and_a_missing_account_reader_is_retried()
    {
        var rig = new Rig(null);
        await rig.Consumer.HandleAsync(Event(Receipt, "receipt", "Bank", "1000.00"), CancellationToken.None);
        Assert.Empty(rig.Writes);

        var closed = new Rig(null, withReader: false);
        await Assert.ThrowsAsync<AccountingInvoiceJournalRetryException>(() =>
            closed.Consumer.HandleAsync(Event(Receipt, "receipt", "Cash", "1000.00"), CancellationToken.None));
        Assert.Empty(closed.Writes);
    }

    /// <summary>A bank receipt taken back is held even when every account is mapped; its offer cannot pose as the receipt itself or as cash.</summary>
    [Fact]
    public async Task A_bank_receipt_taken_back_is_held_and_never_booked()
    {
        const string original = "a7800000-0000-4000-8000-0000000000ff";
        var rig = new Rig(new AccountingFinanceAccountAnswerV1(3, [Debit, Credit]));
        var reversed = Event("finance.party-receipt.reversed.v1", "receipt", "Bank", "1000.00", reverses: original);

        await rig.Consumer.HandleAsync(reversed, CancellationToken.None);

        var write = Assert.Single(rig.Writes);
        Assert.Equal((AccountingSourceDocumentKindsV1.PartyBankReceipt, AccountingSourceDocumentAdmissionStatusV1.Waiting, "finance_reversal_pending"),
            (write.Request.DocumentKind, write.Status, write.ReasonCode));
        Assert.Null(write.Draft);
        Assert.Empty(rig.Questions);
        Assert.Equal(Guid.Parse(original),
            AccountingWaitingSourceDocumentV1.Thaw(write.WaitingRequestJson, Company, write.Request.SourceDocumentId)!.Finance!.ReversesSourceId);

        var offer = Read(reversed)!;
        foreach (var bad in new[] { offer.Finance! with { ReversesSourceId = null, ReversesSourceVersion = null }, offer.Finance! with { TreasuryKind = "cash" } })
        {
            Assert.Equal(AccountingSourceDocumentAdmissionReasonsV1.RequestInvalid, (await rig.Service.AdmitAsync(offer with { Finance = bad })).Reason);
        }

        Assert.Single(rig.Writes);
    }

    [Fact]
    public async Task A_tampered_offer_is_refused_before_anything_is_stored()
    {
        var rig = new Rig(new AccountingFinanceAccountAnswerV1(3, [Debit, Credit]));
        var offer = Read(Event(Receipt, "receipt", "Cash", "1000.00"))!;
        foreach (var bad in new[]
        {
            offer with { Finance = null },
            offer with { Finance = offer.Finance! with { TreasuryKind = "bank" } },
            offer with { Finance = offer.Finance! with { TreasuryAccountId = null } },
            offer with { FunctionalTotals = new("1000.00", "1", "0", "1001.00") },
            offer with { SourceDocumentId = Guid.NewGuid() },
            offer with { DocumentKind = AccountingSourceDocumentKindsV1.SalesInvoice },
        })
        {
            Assert.Equal(AccountingSourceDocumentAdmissionReasonsV1.RequestInvalid, (await rig.Service.AdmitAsync(bad)).Reason);
        }

        Assert.Empty(rig.Writes);
    }

    private static AccountingSourceDocumentAdmissionRequestV1? Read(WorkInboxEventV1 inboxEvent)
    {
        var company = new CompanyContext();
        company.Set(Company);
        return AccountingFinancePartyMovementInboxConsumerV1.Read(inboxEvent, company);
    }

    private static WorkInboxEventV1 Event(string type, string source, string treasury, string amount, string tl = "NotApplicable", string? reverses = null)
    {
        var id = Guid.NewGuid();
        var known = tl == "NotApplicable" ? $"\"{amount}\"" : "null";
        var json = $$"""
            {"eventId":"{{id}}","companyId":"{{Company}}","sourceKind":"{{source}}","sourceId":"a7800000-0000-4000-8000-000000000010","sourceVersion":"2",
            "partyId":"a7800000-0000-4000-8000-000000000003","companyAccountId":"a7800000-0000-4000-8000-000000000004",
            "treasury":{"kind":"{{treasury}}","accountId":"{{Treasury}}"},"money":{"amount":"{{amount}}","currencyId":"9e60dcf0-f4bd-5bca-b464-f9a2db98e31a"},
            "tlEquivalent":{"state":"{{tl}}","amount":{{known}}},"economicDay":"2026-12-22","recordedAtUtc":"2026-12-22T09:00:00+00:00",
            "recordedBy":"a7800000-0000-4000-8000-0000000000aa","profile":{"profileId":"SENTETIK-profile","version":"4"},
            "reversesSourceId":{{(reverses is null ? "null" : $"\"{reverses}\"")}},"reversesSourceVersion":{{(reverses is null ? "null" : "\"1\"")}}}
            """;
        return new(AccountingFinancePartyMovementEventV1.SourceName, id, Company, type, 1, json, DateTimeOffset.UnixEpoch, "SENTETIK-corr", null);
    }

    private sealed class Rig : IAccountingSourceDocumentAdmissionStoreV1, IAccountingFinanceDocumentAccountReaderV1,
        IAccountingSourceDocumentAdmissionAuthorityV1, IAccountingPostingAccountMappingResolverV1
    {
        private readonly AccountingFinanceAccountAnswerV1? accounts;

        public Rig(AccountingFinanceAccountAnswerV1? accounts, bool withReader = true)
        {
            this.accounts = accounts;
            var company = new CompanyContext();
            company.Set(Company);
            Service = new(this, this, this, company, new CorrelationContext(), financeAccounts: withReader ? this : null);
            Consumer = new(Service, company);
        }

        public AccountingSourceDocumentAdmissionServiceV1 Service { get; }

        public AccountingFinancePartyMovementInboxConsumerV1 Consumer { get; }

        public List<AccountingSourceDocumentAdmissionWriteV1> Writes { get; } = [];

        public List<AccountingFinanceAccountQuestionV1> Questions { get; } = [];

        public Task<AccountingFinanceAccountAnswerV1?> ReadAccountsAsync(Guid companyId, DateOnly businessDate,
            IReadOnlyList<AccountingFinanceAccountQuestionV1> questions, CancellationToken cancellationToken)
        {
            Questions.AddRange(questions);
            return Task.FromResult(accounts);
        }

        public Task<AccountingSourceDocumentAdmissionRecordV1?> FindAdmissionAsync(string keyHash, string documentKind, Guid invoiceId,
            long finalizedVersion, CancellationToken cancellationToken = default) => Task.FromResult<AccountingSourceDocumentAdmissionRecordV1?>(null);

        public Task<AccountingSourceDocumentAdmissionRecordV1> WriteAsync(AccountingSourceDocumentAdmissionWriteV1 write,
            CancellationToken cancellationToken = default)
        {
            Writes.Add(write);
            return Task.FromResult(new AccountingSourceDocumentAdmissionRecordV1(write.Request.SourceDocumentId, write.Request.DocumentKind,
                write.Request.InvoiceId, write.Request.FinalizedVersion, write.KeyHash, write.RequestHash, write.Status, write.ReasonCode,
                write.Draft?.DraftId, 1, 1, write.Metadata.CorrelationId, write.WaitingRequestJson is not null));
        }

        public Task<AccountingSourceDocumentAuthorityAnswerV1> CheckAsync(Guid companyId, string actorId, string documentKind,
            Guid sourceDocumentId, CancellationToken cancellationToken) =>
            Task.FromResult(new AccountingSourceDocumentAuthorityAnswerV1(AccountingSourceDocumentAuthorityDecisionV1.Allowed, "SENTETIK", []));

        public Task<AccountingPostingAccountMappingResolutionV1> ResolveAsync(Guid companyId, string purpose, DateOnly businessDate,
            string mappingKey, string? itemType, string? linePurpose, bool? isExport, string? vatRateCode,
            CancellationToken cancellationToken = default) => throw new InvalidOperationException("The invoice mapping never answers a Finance movement.");

        public Task<AccountingPostingAccountMappingResolutionV1> ResolveForLinePurposeAsync(Guid companyId, string purpose, DateOnly businessDate,
            string mappingKey, string linePurpose, string? itemType, bool? isExport, string? vatRateCode,
            CancellationToken cancellationToken = default) => throw new InvalidOperationException("The invoice mapping never answers a Finance movement.");
    }
}
