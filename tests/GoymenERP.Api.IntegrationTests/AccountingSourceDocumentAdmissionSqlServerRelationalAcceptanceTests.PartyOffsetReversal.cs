using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using GoymenERP.Modules.Accounting.Infrastructure.WorkInbox;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Net.Http.Json;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// S9p part 3 on real SQL Server: Finance's approved reversal of an approved party offset (envelopes built to the shared reader's
/// contract) turns the posted offset voucher around exactly once through the finance-rejection reversal consumer, while the
/// admission keeps the reversal (<c>party-offset-reversal</c>) as <c>finance_reversal_pending</c> without a draft. SENTETIK.
/// </summary>
public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    private static readonly Guid OffsetGeneralManager = Guid.Parse("a7900000-0000-4000-8000-0000000000f9");
    private static readonly Guid OffsetEntry = Guid.Parse("a7900000-0000-4000-8000-0000000000e1");
    private static readonly Guid OffsetProposer = Guid.Parse("a7900000-0000-4000-8000-0000000000e2");
    private static readonly Guid OffsetReversalProposer = Guid.Parse("a7900000-0000-4000-8000-0000000000e3");

    [SqlServerFact]
    public async Task Party_offset_reversal_of_a_posted_offset_mirrors_every_line_through_the_manager_and_general_manager_steps_excluding_every_named_finance_person()
    {
        await using var run = await Run.StartAsync(withMapping: true); await OpenVoucherPeriod(run);
        await ActivateOffsetMappingAsync(run);
        var (original, journal) = await PostedOriginalOffsetAsync(run);
        var reversal = Guid.NewGuid();
        // Finance names the offset's entry person, its proposer and the reversal's proposer (optional FNS-D237 fields).
        var plain = PartyOffsetReversal(Guid.NewGuid(), original, reversal);
        var envelope = plain with { PayloadJson = plain.PayloadJson.TrimEnd()[..^1] + $",\"reversesRecordedBy\":\"{OffsetEntry}\"," +
            $"\"reversesPreparedBy\":\"{OffsetProposer}\",\"preparedBy\":\"{OffsetReversalProposer}\"}}" };

        await WithAdmissionAsync(run, loseAnswer: false, (admission, company) =>
            new AccountingFinancePartyMovementInboxConsumerV1(admission, company).HandleAsync(envelope, CancellationToken.None));
        await DeliverPartyReversalAsync(run, envelope);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.SourceDocumentAdmissions WHERE CompanyId=@c AND DocumentKind=N'party-offset-reversal' AND InvoiceId=@r " +
            "AND Status=1 AND ReasonCode=N'finance_reversal_pending' AND VoucherDraftId IS NULL", ("@c", CompanyA), ("@r", reversal)));
        var proposal = await run.ScalarAsync<Guid>(
            "SELECT ProposalId FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c AND EventId=@e AND SourceKind=N'party-offset' " +
            "AND SourceId=@o AND OriginalSourceVersion=3 AND ReversalSourceId=@r AND ReversalSourceVersion=2 AND Status=3 AND RejectedBy=@x " +
            "AND OriginalRecordedBy=@by AND ReversalAmount=1000 AND ReversalCurrencyId=@t AND ReversesRecordedBy=@en AND ReversesPreparedBy=@op " +
            "AND ReversalPreparedBy=@rp",
            ("@c", CompanyA), ("@e", envelope.EventId), ("@o", original), ("@r", reversal), ("@x", PartyReverser), ("@by", PartyOriginalRecorder),
            ("@t", Guid.Parse(Try)), ("@en", OffsetEntry), ("@op", OffsetProposer), ("@rp", OffsetReversalProposer));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.JournalReversalProposals WHERE CompanyId=@c AND Id=@p AND SourceJournalId=@j AND AccountingDate=@d AND Status=1",
            ("@c", CompanyA), ("@p", proposal), ("@j", journal), ("@d", PartyReversalDay.ToDateTime(TimeOnly.MinValue))));

        // S9p lockout: each excluded person reads its fixed role code (manager side: the decision read; GM side: the list) and
        // the decision refuses it with the same code; never a name or another person's id.
        var codes = new Dictionary<Guid, string>
        {
            [PartyReverser] = "excluded_actor:rejecter", [PartyOriginalRecorder] = "excluded_actor:original_recorder",
            [OffsetEntry] = "excluded_actor:original_recorder", [OffsetProposer] = "excluded_actor:original_preparer",
            [OffsetReversalProposer] = "excluded_actor:reversal_preparer",
        };
        Guid[] named = [PartyReverser, PartyOriginalRecorder, OffsetEntry, OffsetProposer, OffsetReversalProposer];
        foreach (var excluded in named)
        {
            Assert.Equal(codes[excluded], await ManagerSideExcludedAsAsync(run, proposal, excluded));
            AssertExcludedActor(codes[excluded], await Assert.ThrowsAsync<AccountingJournalReversalPolicyExceptionV1>(
                () => DecideOffsetReversalAsync(run, proposal, excluded, generalManager: false)));
        }
        Assert.Null(await ManagerSideExcludedAsAsync(run, proposal, ReversalChecker));
        var waiting = await DecideOffsetReversalAsync(run, proposal, ReversalChecker, generalManager: false);
        Assert.Equal(AccountingJournalReversalProposalStatusV1.AwaitingGeneralManager, waiting.Status);
        codes[ReversalChecker] = "excluded_actor:first_approver";
        foreach (var excluded in named.Append(ReversalChecker))
        {
            Assert.Equal((false, codes[excluded]), await BankReversalDecisionAsync(run, excluded));
            AssertExcludedActor(codes[excluded], await Assert.ThrowsAsync<AccountingJournalReversalPolicyExceptionV1>(
                () => DecideOffsetReversalAsync(run, proposal, excluded, generalManager: true)));
        }
        Assert.Equal((true, (string?)null), await BankReversalDecisionAsync(run, OffsetGeneralManager));
        var reversed = await DecideOffsetReversalAsync(run, proposal, OffsetGeneralManager, generalManager: true);
        Assert.Equal(AccountingJournalReversalProposalStatusV1.Approved, reversed.Status);

        // The offset voucher has a debit and a credit line; the reversal is their exact mirror: line for line, net zero per account.
        var reversalJournal = reversed.ReversalJournalId!.Value;
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId=@c AND Kind=2 AND LinkedJournalId=@j",
            ("@c", CompanyA), ("@j", journal)));
        Assert.Equal((2, 2), (await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.JournalLines WHERE CompanyId=@c AND JournalId=@j",
            ("@c", CompanyA), ("@j", journal)), await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.JournalLines WHERE CompanyId=@c AND JournalId=@j",
            ("@c", CompanyA), ("@j", reversalJournal))));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.JournalLines o WHERE o.CompanyId=@c AND o.JournalId=@j AND NOT EXISTS (SELECT 1 FROM accounting.JournalLines r " +
            "WHERE r.CompanyId=o.CompanyId AND r.JournalId=@r AND r.AccountId=o.AccountId AND r.Debit=o.Credit AND r.Credit=o.Debit)",
            ("@c", CompanyA), ("@j", journal), ("@r", reversalJournal)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM (SELECT AccountId FROM accounting.JournalLines WHERE CompanyId=@c AND JournalId IN (@j,@r) " +
            "GROUP BY AccountId HAVING SUM(Debit-Credit)<>0) net", ("@c", CompanyA), ("@j", journal), ("@r", reversalJournal)));
        Assert.Equal(2, await run.ScalarAsync<int>(
            "SELECT COUNT(DISTINCT AccountId) FROM accounting.JournalLines WHERE CompanyId=@c AND JournalId=@j AND AccountId IN (@d,@k)",
            ("@c", CompanyA), ("@j", journal), ("@d", Payable320), ("@k", Receivable120)));

        // The read port closes C's real pending row of the reversal; the row itself was never written to.
        var link = Assert.Single(await PartyLinksAsync(run, reversal));
        Assert.Equal((original, 3L, "Approved", (Guid?)reversalJournal), (link.ReversesSourceId, link.ReversesSourceVersion, link.ProposalStatus,
            link.ReversalJournalId));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.SourceDocumentAdmissions WHERE CompanyId=@c AND InvoiceId=@r AND Status=1 " +
            "AND ReasonCode=N'finance_reversal_pending' AND VoucherDraftId IS NULL", ("@c", CompanyA), ("@r", reversal)));
    }

    [SqlServerFact]
    public async Task Party_offset_reversal_is_listed_in_Onaylarim_with_every_finance_person_as_an_excluded_decider_and_an_excluded_holder_is_refused()
    {
        await using var run = await Run.StartAsync(withMapping: true); await OpenVoucherPeriod(run);
        await ActivateOffsetMappingAsync(run);
        var (original, _) = await PostedOriginalOffsetAsync(run);
        // Two holders of the decision permission: the manager, and a person Finance names as the offset's entry person.
        var manager = await run.GrantAsync(TestUsers.CompanyAViewer, AccountingJournalReversalPermissionNamesV1.Approve);
        var financeHolder = await run.GrantAsync(TestUsers.CompanyA, AccountingJournalReversalPermissionNamesV1.Approve);
        var reversal = Guid.NewGuid();
        var plain = PartyOffsetReversal(Guid.NewGuid(), original, reversal);
        var envelope = plain with { PayloadJson = plain.PayloadJson.TrimEnd()[..^1] + $",\"reversesRecordedBy\":\"{financeHolder}\"," +
            $"\"reversesPreparedBy\":\"{OffsetProposer}\",\"preparedBy\":\"{OffsetReversalProposer}\"}}" };
        await WithAdmissionAsync(run, loseAnswer: false, (admission, company) =>
            new AccountingFinancePartyMovementInboxConsumerV1(admission, company).HandleAsync(envelope, CancellationToken.None));
        await DeliverPartyReversalAsync(run, envelope);
        var proposal = await run.ScalarAsync<Guid>(
            "SELECT ProposalId FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c AND EventId=@e AND Status=3 AND RejectedBy=@x " +
            "AND RecordedBy=@x AND OriginalRecordedBy=@by AND ReversesRecordedBy=@en AND ReversesPreparedBy=@op AND ReversalPreparedBy=@rp",
            ("@c", CompanyA), ("@e", envelope.EventId), ("@x", PartyReverser), ("@by", PartyOriginalRecorder), ("@en", financeHolder),
            ("@op", OffsetProposer), ("@rp", OffsetReversalProposer));
        var proposer = await run.ScalarAsync<Guid>(
            "SELECT ProposedByUserId FROM accounting.JournalReversalProposals WHERE CompanyId=@c AND Id=@p AND Status=1",
            ("@c", CompanyA), ("@p", proposal));
        // FNS-D237: the rejecter (= recorder for a party reversal) prepared the proposal; it stays the preparer only.
        Assert.Equal(PartyReverser, proposer);

        await using (var scope = run.Factory.Services.CreateAsyncScope())
        {
            var provider = scope.ServiceProvider;
            var company = provider.GetRequiredService<ICompanyContext>(); company.Set(CompanyA);
            // The host registers exactly this owner source for the kind; it reads the real SQL rows through the host's DbContext.
            Assert.IsType<AccountingJournalReversalWorkInboxSourceV1>(Assert.Single(provider.GetServices<IWorkInboxSourceV1>(),
                source => source.Kind == AccountingJournalReversalWorkInboxSourceV1.KindName));
            var source = new AccountingJournalReversalWorkInboxSourceV1(provider.GetRequiredService<AccountingDbContext>(),
                new AccountingWorkInboxFence(company, new OffsetWorkUser(manager), new OffsetWorkAuthority()));
            var page = await source.ListPendingAsync(new(CompanyA, manager.ToString("D"), "SENTETIK-onaylarim-finance", null), 10, default);

            Assert.Equal(NativeApprovalQueueOutcomeV1.Found, page.Outcome);
            var item = Assert.Single(page.Items!, x => x.ItemId == proposal);
            Assert.Equal(PartyReverser.ToString("D"), item.PreparedBy);
            Assert.Equal(new[] { PartyOriginalRecorder, financeHolder, OffsetProposer, OffsetReversalProposer }
                .Select(person => person.ToString("D")).Order(StringComparer.Ordinal), item.ExcludedDeciders);
            Assert.False(item.Excludes(manager.ToString("D")));
        }

        // Through the host: the manager opens the Onaylarım decision (the owner's detail binds the same excluded people); the
        // Finance-named holder is refused before any owner command, and nothing changed.
        using var managerClient = run.Client(TestUsers.CompanyAViewer);
        var preview = await OnaylarimPreviewAsync(managerClient, proposal);
        Assert.True(preview.GetProperty("pending").GetBoolean());
        using var financeClient = run.Client(TestUsers.CompanyA);
        using (var refused = await financeClient.GetAsync(OnaylarimPath(proposal)))
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        using (var decided = await financeClient.SendAsync(OnaylarimCommand(proposal, Key("onaylarim-finance-holder"), true, null)))
            Assert.Equal(HttpStatusCode.Forbidden, decided.StatusCode);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.JournalReversalProposals WHERE CompanyId=@c AND Id=@p AND Status=1 AND Version=1 " +
            "AND DecidedByUserId IS NULL", ("@c", CompanyA), ("@p", proposal)));
    }

    private sealed class OffsetWorkUser(Guid actor) : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public string? UserId => actor.ToString("D");
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { CompanyA };
        public bool CanAccessCompany(Guid companyId) => companyId == CompanyA;
    }

    private sealed class OffsetWorkAuthority : IErpAuthorityRevalidationService
    {
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken = default)
        {
            Assert.Equal((AccountingJournalReversalPermissionNamesV1.Approve, CompanyA), (permission, companyId));
            return Task.FromResult(new PermissionScope(true, true, new HashSet<string>(), new HashSet<Guid>(), new HashSet<Guid>(),
                new HashSet<Guid>()));
        }
    }

    [SqlServerFact]
    public async Task Party_offset_reversal_waits_before_its_offset_is_posted_proposes_once_on_the_voucher_approval_and_another_version_waits_for_review()
    {
        await using var run = await Run.StartAsync(withMapping: true); await OpenVoucherPeriod(run);
        await ActivateOffsetMappingAsync(run);
        var original = Guid.NewGuid();
        var envelope = PartyOffsetReversal(Guid.NewGuid(), original, Guid.NewGuid());

        await DeliverPartyReversalAsync(run, envelope);
        await DeliverOriginalOffsetAsync(run, original);
        var draft = await run.ScalarAsync<Guid>(
            "SELECT Id FROM accounting.SourceDocumentVoucherDrafts WHERE CompanyId=@c AND DocumentKind=N'party-offset' AND InvoiceId=@o AND Status=1",
            ("@c", CompanyA), ("@o", original));
        var rowVersion = await run.ScalarAsync<byte[]>("SELECT RowVersion FROM accounting.SourceDocumentVoucherDrafts WHERE CompanyId=@c AND Id=@d",
            ("@c", CompanyA), ("@d", draft));
        await DeliverPartyReversalAsync(run, envelope);
        Assert.Equal(rowVersion, await run.ScalarAsync<byte[]>("SELECT RowVersion FROM accounting.SourceDocumentVoucherDrafts WHERE CompanyId=@c AND Id=@d",
            ("@c", CompanyA), ("@d", draft)));
        Assert.Equal(("WaitingOriginal", (Guid?)null), await ListedPartyAsync(run, envelope.EventId, AccountingFinanceRejectionReversalInboxV1.PartyOffsetKind));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.JournalReversalProposals WHERE CompanyId=@c", ("@c", CompanyA)));

        var posted = await ApproveVoucher(run, draft, _ => Task.CompletedTask);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.FinanceRejectionReversals f JOIN accounting.JournalReversalProposals p ON p.CompanyId=f.CompanyId AND p.Id=f.ProposalId " +
            "WHERE f.CompanyId=@c AND f.EventId=@e AND f.Status=3 AND f.OriginalRecordedBy=@by AND p.SourceJournalId=@j AND p.Status=1 AND p.AccountingDate=@d",
            ("@c", CompanyA), ("@e", envelope.EventId), ("@by", PartyOriginalRecorder), ("@j", posted.JournalId!.Value),
            ("@d", PartyReversalDay.ToDateTime(TimeOnly.MinValue))));
        await DeliverPartyReversalAsync(run, envelope);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.JournalReversalProposals WHERE CompanyId=@c", ("@c", CompanyA)));

        // A reversal naming another version of a posted offset is never turned around: it waits for review.
        var (versioned, _) = await PostedOriginalOffsetAsync(run);
        var review = PartyOffsetReversal(Guid.NewGuid(), versioned, Guid.NewGuid(), originalVersion: "2");
        await DeliverPartyReversalAsync(run, review);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c AND EventId=@e AND Status=4 AND ProposalId IS NULL",
            ("@c", CompanyA), ("@e", review.EventId)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.JournalReversalProposals WHERE CompanyId=@c", ("@c", CompanyA)));
    }

    [SqlServerFact]
    public async Task Party_offset_reversal_lost_answers_redeliveries_and_new_event_ids_keep_one_row_and_a_closed_day_waits_for_an_open_period()
    {
        await using var run = await Run.StartAsync(withMapping: true); await OpenVoucherPeriod(run);
        await ActivateOffsetMappingAsync(run);
        var (original, _) = await PostedOriginalOffsetAsync(run);
        var (closedDay, _) = await PostedOriginalOffsetAsync(run);
        var reversal = Guid.NewGuid();
        var first = PartyOffsetReversal(Guid.NewGuid(), original, reversal);

        await Assert.ThrowsAsync<TimeoutException>(() => DeliverPartyReversalAsync(run, first, loseAnswer: true));
        await DeliverPartyReversalAsync(run, first);
        await DeliverPartyReversalAsync(run, PartyOffsetReversal(Guid.NewGuid(), original, reversal));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c AND ReversalSourceId=@r AND Status=3",
            ("@c", CompanyA), ("@r", reversal)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.JournalReversalProposals WHERE CompanyId=@c", ("@c", CompanyA)));

        // A published event never changes: the same event, or the same reversal under a new event id, now naming Finance people
        // is a permanent content conflict (the dispatcher's poison path logs it); the stored row and its one proposal stay.
        var stored = await run.ScalarAsync<string>(
            "SELECT CONCAT(RequestHash, '|', Status, '|', ProposalId, '|', CONVERT(nvarchar(40), UpdatedAtUtc, 127), '|', ISNULL(CONVERT(nvarchar(36), ReversalPreparedBy), N'-')) " +
            "FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c AND ReversalSourceId=@r", ("@c", CompanyA), ("@r", reversal));
        foreach (var republished in new[] { first, PartyOffsetReversal(Guid.NewGuid(), original, reversal) })
        {
            var withPeople = republished with { PayloadJson = republished.PayloadJson.TrimEnd()[..^1] +
                $",\"reversesRecordedBy\":\"{OffsetEntry}\",\"preparedBy\":\"{OffsetReversalProposer}\"}}" };
            Assert.Equal("finance_rejection_conflict", (await Assert.ThrowsAsync<OutboxPermanentFailureException>(
                () => DeliverPartyReversalAsync(run, withPeople))).Code);
        }
        Assert.Equal(stored, await run.ScalarAsync<string>(
            "SELECT CONCAT(RequestHash, '|', Status, '|', ProposalId, '|', CONVERT(nvarchar(40), UpdatedAtUtc, 127), '|', ISNULL(CONVERT(nvarchar(36), ReversalPreparedBy), N'-')) " +
            "FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c AND ReversalSourceId=@r", ("@c", CompanyA), ("@r", reversal)));
        Assert.EndsWith("|-", stored, StringComparison.Ordinal);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c AND ReversalSourceId=@r",
            ("@c", CompanyA), ("@r", reversal)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.JournalReversalProposals WHERE CompanyId=@c", ("@c", CompanyA)));

        Assert.Equal(1, await run.ScalarAsync<int>(
            "UPDATE accounting.Periods SET Status=2, ClosedByUserId=@u, ClosedAtUtc=SYSUTCDATETIME(), Version=Version+1, UpdatedAtUtc=SYSUTCDATETIME() " +
            "WHERE CompanyId=@c AND StartsOn='2026-11-01'; SELECT @@ROWCOUNT;", ("@u", VoucherChecker), ("@c", CompanyA)));
        var waiting = PartyOffsetReversal(Guid.NewGuid(), closedDay, Guid.NewGuid());
        await DeliverPartyReversalAsync(run, waiting);
        Assert.Equal(("WaitingPeriod", (Guid?)null), await ListedPartyAsync(run, waiting.EventId, AccountingFinanceRejectionReversalInboxV1.PartyOffsetKind));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.JournalReversalProposals WHERE CompanyId=@c", ("@c", CompanyA)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId=@c AND Kind=2", ("@c", CompanyA)));
    }

    /// <summary>Maps the offset's two named keys: the payable side is debited and the receivable side credited (SENTETIK accounts).</summary>
    private static async Task ActivateOffsetMappingAsync(Run run)
    {
        using var preparer = run.Client(Preparer);
        using var prepare = Command(HttpMethod.Post, MappingsPath, Key("offset-prepare"));
        prepare.Content = JsonContent.Create(new
        {
            expectedLatestMappingVersion = 1,
            effectiveFrom = "2026-11-01",
            rows = new object[]
            {
                new { purpose = "party-offset", mappingKey = "finance-debit", accountId = Payable320 },
                new { purpose = "party-offset", mappingKey = "finance-credit", accountId = Receivable120 },
            },
        });
        using (var prepared = await preparer.SendAsync(prepare)) Assert.Equal(HttpStatusCode.Created, prepared.StatusCode);
        using var checker = run.Client(Checker);
        using var activate = Command(HttpMethod.Post, $"{MappingsPath}/2/activation", Key("offset-activate"));
        activate.Content = JsonContent.Create(new { expectedVersion = 1, expectedActiveMappingVersion = 1 });
        using var activated = await checker.SendAsync(activate);
        Assert.Equal(HttpStatusCode.OK, activated.StatusCode);
    }

    /// <summary>One approved offset (1,000 TL, version 3) admitted as a draft and approved by the voucher checker: its id and journal.</summary>
    private static async Task<(Guid Original, Guid Journal)> PostedOriginalOffsetAsync(Run run)
    {
        var original = Guid.NewGuid();
        await DeliverOriginalOffsetAsync(run, original);
        var draft = await run.ScalarAsync<Guid>(
            "SELECT Id FROM accounting.SourceDocumentVoucherDrafts WHERE CompanyId=@c AND DocumentKind=N'party-offset' AND InvoiceId=@o AND Status=1",
            ("@c", CompanyA), ("@o", original));
        var posted = await ApproveVoucher(run, draft, _ => Task.CompletedTask);
        return (original, posted.JournalId!.Value);
    }

    private static Task DeliverOriginalOffsetAsync(Run run, Guid original) =>
        WithAdmissionAsync(run, loseAnswer: false, (admission, company) => new AccountingFinancePartyMovementInboxConsumerV1(admission, company).HandleAsync(
            PartyOffsetEvent(Guid.NewGuid(), AccountingFinancePartyMovementEventV1.OffsetApproved, "party-offset", original, "3", null, null,
                new DateOnly(2026, 11, 8), PartyOriginalRecorder), CancellationToken.None));

    private static WorkInboxEventV1 PartyOffsetReversal(Guid eventId, Guid original, Guid reversal, string originalVersion = "3") =>
        PartyOffsetEvent(eventId, AccountingFinancePartyMovementEventV1.OffsetReversalApproved, "party-offset-reversal", reversal, "2", original,
            originalVersion, PartyReversalDay, PartyReverser);

    /// <summary>An offset event exactly as the shared reader reads it: no treasury, no profile, the offset's own amount.</summary>
    private static WorkInboxEventV1 PartyOffsetEvent(Guid eventId, string eventType, string sourceKind, Guid sourceId, string sourceVersion,
        Guid? reverses, string? reversesVersion, DateOnly day, Guid recordedBy)
    {
        var json = $$"""
            {"eventId":"{{eventId}}","companyId":"{{CompanyA}}","sourceKind":"{{sourceKind}}","sourceId":"{{sourceId}}","sourceVersion":"{{sourceVersion}}",
            "partyId":"a7800000-0000-4000-8000-000000000003","companyAccountId":"a7800000-0000-4000-8000-000000000004","treasury":null,
            "money":{"amount":"1000.00","currencyId":"{{Try}}"},"tlEquivalent":{"state":"NotApplicable","amount":"1000.00"},
            "economicDay":"{{day:yyyy-MM-dd}}","recordedAtUtc":"{{day:yyyy-MM-dd}}T09:00:00+00:00","recordedBy":"{{recordedBy}}","profile":null,
            "reversesSourceId":{{(reverses is { } id ? $"\"{id}\"" : "null")}},"reversesSourceVersion":{{(reversesVersion is null ? "null" : $"\"{reversesVersion}\"")}}}
            """;
        return new(AccountingFinancePartyMovementEventV1.SourceName, eventId, CompanyA, eventType, 1, json,
            new DateTimeOffset(day.ToDateTime(new TimeOnly(9, 0)), TimeSpan.Zero), "SENTETIK-party-offset", null);
    }

    /// <summary>The manager step under no recorded GM limit (so the GM step always opens), or the GM decision; TL known.</summary>
    private static async Task<AccountingJournalReversalProposalV1> DecideOffsetReversalAsync(Run run, Guid id, Guid actor, bool generalManager)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope();
        var provider = scope.ServiceProvider;
        var company = provider.GetRequiredService<ICompanyContext>(); company.Set(CompanyA);
        var posting = new AccountingStore(provider.GetRequiredService<AccountingDbContext>(), company,
            provider.GetRequiredService<GoymenERP.Modules.Audit.Application.Contracts.IAuditEventCollector>(), TimeProvider.System,
            new AccountingAmountScaleVerifier(new AccountingSqlServerRelationalAcceptanceTests.SyntheticMoneyProfiles(CompanyA)),
            generalManagerLimits: new SyntheticGmLimit(null), generalManagerCurrencies: new PartyTlCurrencies());
        return generalManager
            ? await posting.ApproveAsGeneralManagerAsync(id, 2, actor, _ => Task.CompletedTask,
                VoucherMetadata(actor) with { PermissionCode = AccountingJournalReversalPermissionNamesV1.GeneralManagerApprove })
            : await posting.ApproveAndReverseAsync(id, 1, actor, _ => Task.CompletedTask,
                VoucherMetadata(actor) with { PermissionCode = AccountingJournalReversalPermissionNamesV1.Approve });
    }
}
