using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Domain.Journals;
using GoymenERP.Modules.Accounting.Domain.Posting;
using GoymenERP.Modules.Accounting.Infrastructure;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>
/// S26c / FNS-D136 over the real <see cref="AccountingStore"/> and <see cref="NormalJournalDraftServiceV1"/> (in-memory
/// provider, not race proof): the Accounting Manager's approval of a manual normal journal draft (public route, no Finance
/// source purpose) or of the virman journal asks the shared General Manager rule (S26.1 no limit, S26.2 strictly greater, S26.3 non-TRY) and waits instead of posting; the General Manager approves
/// (one journal, the draft's own delivery key) or rejects (no journal, reason kept). Every other normal draft (Finance source
/// drafts, other consumers) posts with the manager alone and never reads the rule. The draft's total debit is 10.
/// </summary>
public sealed partial class NormalJournalDraftApprovalRaceV1Tests
{
    private static readonly Guid GeneralManager = Guid.Parse("f1000000-0000-4000-8000-0000000000b1");

    [Theory]
    [InlineData("10.00", false)]
    [InlineData("9.99", true)]
    [InlineData(null, true)]
    public async Task S26c_a_normal_draft_at_the_limit_posts_with_the_manager_alone_and_above_it_or_without_a_limit_waits(
        string? limit, bool generalManagerRequired)
    {
        var book = await Book.CreateAsync();
        book.GeneralManagerLimits.Limit = limit is null ? null : decimal.Parse(limit, System.Globalization.CultureInfo.InvariantCulture);
        var draft = await book.CreateManualDraftAsync();

        var answer = await book.ApproveAsync(Checker, draft.Id, "s26c-normal-manager");

        Assert.Equal(AccountingApiStatus.Ok, answer.Status);
        if (!generalManagerRequired)
        {
            Assert.Equal("Approved", answer.Resource!.Status);
            await book.AssertPostedOnceAsync(draft, Checker);
            Assert.Equal(0, await book.NormalGeneralManagerStepCountAsync());
            return;
        }

        Assert.Equal(("AwaitingGeneralManager", 2L), (answer.Resource!.Status, answer.Resource.Version));
        Assert.Null(answer.Resource.PostedJournalId);
        Assert.Equal(0, await book.JournalCountAsync());
        var step = await book.NormalGeneralManagerStepAsync(draft.Id);
        Assert.Equal((Checker, book.September, limit is null ? 0L : 1L, true, 10m, (int)AccountingGeneralManagerStepStatusV1.Awaiting),
            (step.ManagerApprovedBy, step.PeriodId, step.LimitVersion, step.JournalIsTurkishLira, step.TotalDebit, step.Status));

        // The manager's second approval is refused; only the General Manager decides now.
        await using (var scope = book.Open(SecondChecker))
        {
            var again = await scope.Lifecycle.ApproveAsync(draft.Id, 2, book.September, "s26c-normal-manager-again");
            Assert.Equal((AccountingApiStatus.Conflict, NormalJournalDraftStoreCodesV1.AwaitingGeneralManager), (again.Status, again.Code));
        }

        // The General Manager list names the draft (kind, the draft id, its preparer, no reason) with the fixed codes.
        var listed = Assert.Single((await book.AwaitingGeneralManagerAsync(GeneralManager)).Items);
        Assert.Equal((AccountingJournalReversalAwaitingGeneralManagerKindsV1.NormalJournalDraft, draft.Id, 2, "10", SyntheticGeneralManagerSettings.Lira,
                (string?)null, Preparer, Checker, (Guid?)null, true, (string?)null),
            (listed.Kind, listed.ProposalId, listed.Version, listed.TotalDebit, listed.CurrencyId, listed.Reason, listed.ProposedBy,
                listed.ManagerApprovedBy, listed.FinanceRejectionEventId, listed.CanDecide, listed.CannotDecideReason));
        Assert.Equal("TRY", listed.CurrencyCode);
        // The preparer and the first approver never decide as the General Manager: a coded 422 naming the excluded role.
        foreach (var (excluded, code) in new[] { (Preparer, "excluded_actor:proposer"), (Checker, "excluded_actor:first_approver") })
        {
            var item = Assert.Single((await book.AwaitingGeneralManagerAsync(excluded)).Items);
            Assert.Equal((false, code), (item.CanDecide, item.CannotDecideReason));
            foreach (var refused in new[]
                     {
                         await book.GeneralManagerApproveAsync(excluded, draft.Id, 2, $"s26c-normal-excluded-{excluded:N}"),
                         await book.GeneralManagerRejectAsync(excluded, draft.Id, 2, "SENTETIK", $"s26c-normal-excluded-r-{excluded:N}"),
                     })
                Assert.Equal((AccountingApiStatus.Unprocessable, NormalJournalDraftStoreCodesV1.GeneralManagerMakerChecker, code),
                    (refused.Status, refused.Code, refused.Field));
        }
        Assert.Equal(0, await book.JournalCountAsync());

        var stale = await book.GeneralManagerApproveAsync(GeneralManager, draft.Id, 1, "s26c-normal-gm-stale");
        Assert.Equal((AccountingApiStatus.Conflict, AccountingApiCodes.VersionConflict), (stale.Status, stale.Code));
        var approved = await book.GeneralManagerApproveAsync(GeneralManager, draft.Id, 2, "s26c-normal-gm");
        Assert.Equal((AccountingApiStatus.Ok, "Approved", 3L, "Approved"),
            (approved.Status, approved.Resource!.Draft.Status, approved.Resource.Draft.Version, approved.Resource.GeneralManagerStep.Status));
        Assert.Equal((GeneralManager, draft.Id, book.September),
            (approved.Resource.Draft.ApprovedByUserId!.Value, approved.Resource.Draft.PostedJournalId!.Value, approved.Resource.Draft.PeriodId!.Value));
        var replay = await book.GeneralManagerApproveAsync(GeneralManager, draft.Id, 2, "s26c-normal-gm");
        Assert.True(replay.IsReplay);
        Assert.Equal(1, await book.JournalCountAsync());
        Assert.Equal(1, await book.DeliveryCountAsync(draft));
        Assert.Empty((await book.AwaitingGeneralManagerAsync(GeneralManager)).Items);
        var late = await book.GeneralManagerApproveAsync(SecondChecker, draft.Id, 3, "s26c-normal-gm-late");
        Assert.Equal((AccountingApiStatus.Conflict, NormalJournalDraftStoreCodesV1.NotAwaitingGeneralManager), (late.Status, late.Code));
        Assert.Equal(1, await book.JournalCountAsync());
    }

    [Fact]
    public async Task S26c_a_normal_draft_not_in_turkish_lira_waits_for_the_general_manager_whatever_the_limit()
    {
        var book = await Book.CreateAsync();
        var draft = await book.CreateManualDraftAsync(currencyId: Guid.Parse("7e000000-0000-4000-8000-0000000000e1"));

        var answer = await book.ApproveAsync(Checker, draft.Id, "s26c-normal-foreign");

        Assert.Equal("AwaitingGeneralManager", answer.Resource!.Status);
        Assert.False((await book.NormalGeneralManagerStepAsync(draft.Id)).JournalIsTurkishLira);
        Assert.Equal(0, await book.JournalCountAsync());
    }

    [Fact]
    public async Task S26c_the_virman_journal_draft_waits_as_a_cash_transfer_journal_and_the_general_manager_posts_it_once()
    {
        var book = await Book.CreateAsync();
        book.GeneralManagerLimits.Limit = 9.99m;
        var draft = await book.CreateDraftAsync(purpose: "finance.cash-transfer");
        // A virman draft needs its received Finance source (its recorder, FNS-D248); without it the decision fails closed.
        await book.SeedVirmanSourceAsync(draft.Request.Source.SourceId, Guid.NewGuid().ToString("D"));

        Assert.Equal("AwaitingGeneralManager", (await book.ApproveAsync(Checker, draft.Id, "s26c-virman-manager")).Resource!.Status);
        Assert.Equal(AccountingJournalReversalAwaitingGeneralManagerKindsV1.CashTransferJournal,
            Assert.Single((await book.AwaitingGeneralManagerAsync(GeneralManager)).Items).Kind);
        Assert.Equal(0, await book.JournalCountAsync());

        var approved = await book.GeneralManagerApproveAsync(GeneralManager, draft.Id, 2, "s26c-virman-gm");
        Assert.Equal(("Approved", draft.Id), (approved.Resource!.Draft.Status, approved.Resource.Draft.PostedJournalId!.Value));
        Assert.True((await book.GeneralManagerApproveAsync(GeneralManager, draft.Id, 2, "s26c-virman-gm")).IsReplay);
        Assert.Equal(1, await book.JournalCountAsync());
        Assert.Equal(1, await book.DeliveryCountAsync(draft));
    }

    [Fact]
    public async Task S26c_a_general_manager_rejection_of_a_normal_draft_writes_no_journal_and_keeps_the_reason()
    {
        var book = await Book.CreateAsync();
        book.GeneralManagerLimits.Limit = 1m;
        var draft = await book.CreateManualDraftAsync();
        Assert.Equal("AwaitingGeneralManager", (await book.ApproveAsync(Checker, draft.Id, "s26c-normal-reject-manager")).Resource!.Status);

        var rejected = await book.GeneralManagerRejectAsync(GeneralManager, draft.Id, 2, "  SENTETIK tutar yüksek  ", "s26c-normal-reject");
        var replay = await book.GeneralManagerRejectAsync(GeneralManager, draft.Id, 2, "  SENTETIK tutar yüksek  ", "s26c-normal-reject");

        Assert.Equal((AccountingApiStatus.Ok, "Rejected", "Rejected", "SENTETIK tutar yüksek", GeneralManager),
            (rejected.Status, rejected.Resource!.Draft.Status, rejected.Resource.GeneralManagerStep.Status,
                rejected.Resource.GeneralManagerStep.DecisionReason, rejected.Resource.GeneralManagerStep.DecidedBy!.Value));
        Assert.True(replay.IsReplay);
        Assert.Null(rejected.Resource.Draft.PostedJournalId);
        Assert.Equal(0, await book.JournalCountAsync());
        var row = await book.DraftRowAsync(draft.Id);
        Assert.Equal(((int)NormalJournalDraftStatusV1.Rejected, 3L), (row.Status, row.Version));
        Assert.Equal("SENTETIK tutar yüksek", (await book.NormalGeneralManagerStepAsync(draft.Id)).DecisionReason);
        var after = await book.GeneralManagerApproveAsync(GeneralManager, draft.Id, 3, "s26c-normal-reject-then-approve");
        Assert.Equal((AccountingApiStatus.Conflict, NormalJournalDraftStoreCodesV1.NotAwaitingGeneralManager), (after.Status, after.Code));
    }

    [Fact]
    public async Task S26c_when_settings_cannot_answer_the_rule_a_normal_draft_approval_is_unavailable_and_nothing_changes()
    {
        var book = await Book.CreateAsync();
        var draft = await book.CreateManualDraftAsync();
        book.GeneralManagerLimits.Refuse = true;

        var answer = await book.ApproveAsync(Checker, draft.Id, "s26c-normal-unavailable");

        Assert.Equal(AccountingApiStatus.Unavailable, answer.Status);
        Assert.Equal(0, await book.JournalCountAsync());
        Assert.Equal(0, await book.NormalGeneralManagerStepCountAsync());
        Assert.Equal(((int)NormalJournalDraftStatusV1.Draft, 1L), ((await book.DraftRowAsync(draft.Id)).Status, (await book.DraftRowAsync(draft.Id)).Version));
        Assert.Equal(0, await book.ApprovalCommandCountAsync());
        book.GeneralManagerLimits.Refuse = false;
        Assert.Equal("Approved", (await book.ApproveAsync(Checker, draft.Id, "s26c-normal-unavailable")).Resource!.Status);
    }

    [Theory]
    [InlineData(FinanceNormalJournalRulePlanV1.ExpensePaymentPurpose, true)]
    [InlineData(FinanceNormalJournalRulePlanV1.BankReceiptPurpose, true)]
    [InlineData(CashExchangeJournalAmountsV1.PostingPurpose, true)]
    [InlineData("finance.credit.drawdown", true)]
    [InlineData("synthetic-purpose", false)]
    [InlineData(ManufacturingCostDifferenceInboxV1.PostingPurpose, false)]
    public async Task S26c_a_finance_source_or_other_draft_above_the_limit_without_a_limit_or_with_settings_unreadable_posts_with_the_manager_alone(
        string purpose, bool publicRoute)
    {
        var book = await Book.CreateAsync();
        var consumer = publicRoute ? NormalJournalDraftPublicServiceV1.Consumer : "synthetic-normal-draft-consumer";
        foreach (var (limit, refuse) in new (decimal?, bool)[] { (1m, false), (null, false), (null, true) })
        {
            book.GeneralManagerLimits.Limit = limit;
            book.GeneralManagerLimits.Refuse = refuse;
            var reads = book.GeneralManagerLimits.Reads;
            var draft = await book.CreateDraftAsync(purpose: purpose, consumer: consumer);
            Assert.False(AccountingStore.NormalDraftRequiresGeneralManagerScope(await book.DraftRowAsync(draft.Id)));

            var answer = await book.ApproveAsync(Checker, draft.Id, $"s26c-out-of-scope-{Guid.NewGuid():N}");

            Assert.Equal((AccountingApiStatus.Ok, "Approved", 2L), (answer.Status, answer.Resource!.Status, answer.Resource.Version));
            Assert.Equal((draft.Id, Checker), (answer.Resource.PostedJournalId!.Value, answer.Resource.ApprovedByUserId!.Value));
            Assert.Equal(1, await book.DeliveryCountAsync(draft));
            Assert.Equal(reads, book.GeneralManagerLimits.Reads);
            Assert.Equal(0, await book.NormalGeneralManagerStepCountAsync());
            Assert.Empty((await book.AwaitingGeneralManagerAsync(GeneralManager)).Items);
            // Never status 4, so the General Manager routes refuse it as not awaiting.
            var approve = await book.GeneralManagerApproveAsync(GeneralManager, draft.Id, 2, $"s26c-out-of-scope-gm-{Guid.NewGuid():N}");
            var reject = await book.GeneralManagerRejectAsync(GeneralManager, draft.Id, 2, "SENTETIK", $"s26c-out-of-scope-gmr-{Guid.NewGuid():N}");
            Assert.Equal((AccountingApiStatus.Conflict, NormalJournalDraftStoreCodesV1.NotAwaitingGeneralManager), (approve.Status, approve.Code));
            Assert.Equal((AccountingApiStatus.Conflict, NormalJournalDraftStoreCodesV1.NotAwaitingGeneralManager), (reject.Status, reject.Code));
        }
        Assert.Equal(3, await book.JournalCountAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task S26c_a_manual_draft_and_the_virman_journal_above_the_limit_still_read_the_rule_and_wait(bool virman)
    {
        var book = await Book.CreateAsync();
        book.GeneralManagerLimits.Limit = 9.99m;
        var draft = virman
            ? await book.CreateDraftAsync(purpose: FinanceNormalJournalRulePlanV1.CashTransferPurpose,
                consumer: NormalJournalDraftPublicServiceV1.Consumer)
            : await book.CreateManualDraftAsync();
        if (virman) await book.SeedVirmanSourceAsync(draft.Request.Source.SourceId, Guid.NewGuid().ToString("D"));
        Assert.True(AccountingStore.NormalDraftRequiresGeneralManagerScope(await book.DraftRowAsync(draft.Id)));

        var answer = await book.ApproveAsync(Checker, draft.Id, "s26c-in-scope-manager");

        Assert.Equal(("AwaitingGeneralManager", 1), (answer.Resource!.Status, book.GeneralManagerLimits.Reads));
        Assert.Equal(0, await book.JournalCountAsync());
        Assert.Equal(virman ? AccountingJournalReversalAwaitingGeneralManagerKindsV1.CashTransferJournal
                : AccountingJournalReversalAwaitingGeneralManagerKindsV1.NormalJournalDraft,
            Assert.Single((await book.AwaitingGeneralManagerAsync(GeneralManager)).Items).Kind);
    }

    [Fact]
    public void S26c_every_finance_source_posting_purpose_is_in_the_finance_namespace_the_scope_predicate_reads()
    {
        foreach (var purpose in new[]
                 {
                     FinanceNormalJournalRulePlanV1.BankReceiptPurpose, FinanceNormalJournalRulePlanV1.ExpensePaymentPurpose,
                     FinanceNormalJournalRulePlanV1.CashTransferPurpose, CashExchangeJournalAmountsV1.PostingPurpose,
                     CreditMovementJournalComponentsV1.Purpose("Drawdown"), CreditMovementJournalComponentsV1.Purpose("Repayment"),
                     CreditMovementJournalComponentsV1.Purpose("InterestAccrual"),
                 })
            Assert.True(FinanceNormalJournalRulePlanV1.IsFinanceSourcePurpose(purpose), purpose);
        Assert.False(FinanceNormalJournalRulePlanV1.IsFinanceSourcePurpose(ManufacturingCostDifferenceInboxV1.PostingPurpose));
        Assert.False(FinanceNormalJournalRulePlanV1.IsFinanceSourcePurpose("synthetic-purpose"));
        Assert.False(FinanceNormalJournalRulePlanV1.IsFinanceSourcePurpose(null));
    }

    /// <summary>The company's FNS-D136 limit for the book (defaults far above every amount); <c>Refuse</c> makes Settings unreadable.</summary>
    private sealed class SwitchableGeneralManagerLimits : ISettingsAccountingJournalGmApprovalLimitProviderV1
    {
        public decimal? Limit { get; set; } = 999_999_999_999m;
        public bool Refuse { get; set; }

        /// <summary>How many times the store asked for the limit (S26c: never for a draft out of scope).</summary>
        public int Reads { get; private set; }

        public Task<SettingsAccountingJournalGmApprovalLimitV1> GetJournalGmApprovalLimitAsync(Guid companyId,
            CancellationToken cancellationToken = default)
        {
            Reads++;
            return Refuse
                ? throw new SettingsPrerequisiteException("settings_provider_unavailable")
                : Task.FromResult(new SettingsAccountingJournalGmApprovalLimitV1(companyId, Limit, Limit is null ? 0 : 1));
        }
    }

    /// <summary>
    /// The source each synthetic draft names, checked at each approval of a public-route draft: a known one stands, an unknown one is
    /// unavailable.
    /// </summary>
    private sealed class SyntheticDraftSources : INormalJournalDraftSourceHoldPortV1
    {
        private readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, Guid> sources = new();

        public void Add(Guid sourceId, Guid company) => sources[sourceId] = company;

        public Task<INormalJournalDraftSourceHoldV1> HoldAsync(NormalJournalDraftRecordV1 draft, CancellationToken cancellationToken = default) =>
            Task.FromResult<INormalJournalDraftSourceHoldV1>(new SyntheticSourceHold(
                sources.TryGetValue(draft.Request.Source.SourceId, out var company) && company == draft.CompanyId
                    ? NormalJournalDraftSourceStateV1.Stands : NormalJournalDraftSourceStateV1.Unavailable));
    }

    private sealed partial class Book
    {
        public SwitchableGeneralManagerLimits GeneralManagerLimits { get; } = new();

        public SyntheticDraftSources Sources { get; } = new();

        /// <summary>
        /// A manual draft: entered by a person through the public route, its purpose no Finance source's (S26c scope). By default
        /// it carries a synthetic supporting document (FNS-D264 A4), so the amount rule alone decides; without one it always
        /// waits for the General Manager.
        /// </summary>
        public Task<NormalJournalDraftV1> CreateManualDraftAsync(Guid? currencyId = null, bool withSupport = true,
            NormalJournalSupportingDocumentV1? support = null, string? reason = SyntheticReason) =>
            CreateDraftAsync(currencyId, consumer: NormalJournalDraftPublicServiceV1.Consumer,
                support: support ?? (withSupport ? SyntheticSupport : null), reason: reason);

        public static readonly NormalJournalSupportingDocumentV1 SyntheticSupport =
            new("SENTETIK fatura", "SENTETIK-0001", new DateOnly(2026, 9, 20), null);

        public async Task<AccountingApiResult<NormalJournalDraftGeneralManagerDecisionViewV1>> GeneralManagerApproveAsync(
            Guid actor, Guid draftId, long expectedVersion, string key)
        {
            await using var scope = Open(actor);
            return await GeneralManagerService(scope, actor).ApproveAsGeneralManagerAsync(draftId, new(expectedVersion), key);
        }

        public async Task<AccountingApiResult<NormalJournalDraftGeneralManagerDecisionViewV1>> GeneralManagerRejectAsync(
            Guid actor, Guid draftId, long expectedVersion, string reason, string key)
        {
            await using var scope = Open(actor);
            return await GeneralManagerService(scope, actor).RejectAsGeneralManagerAsync(draftId, new(expectedVersion, reason), key);
        }

        internal Task<AccountingNormalJournalDraftGeneralManagerStepRow> NormalGeneralManagerStepAsync(Guid draftId) =>
            ReadAsync(dbContext => dbContext.NormalJournalDraftGeneralManagerSteps.SingleAsync(row => row.DraftId == draftId));

        public async Task<AccountingJournalReversalAwaitingGeneralManagerListV1> AwaitingGeneralManagerAsync(Guid actor)
        {
            await using var scope = Open(actor);
            return await scope.Store.ListAwaitingGeneralManagerAsync(actor);
        }

        public Task<int> NormalGeneralManagerStepCountAsync() =>
            ReadAsync(dbContext => dbContext.NormalJournalDraftGeneralManagerSteps.CountAsync());

        public Task<int> DeliveryCountAsync(NormalJournalDraftV1 draft) => ReadAsync(dbContext => dbContext.Deliveries
            .CountAsync(row => row.Consumer == draft.Request.Consumer && row.MessageId == draft.Request.MessageId));

        // The General Manager command talks to the store itself (no owned approval boundary).
        private NormalJournalDraftServiceV1 GeneralManagerService(RequestScope scope, Guid actor)
        {
            var companyContext = new GoymenERP.BuildingBlocks.Multitenancy.CompanyContext();
            companyContext.Set(Company);
            var user = new FixedUser(actor, Company);
            var binding = new NormalJournalPermissionBindingV1();
            var grants = new FixedAuthority();
            return new NormalJournalDraftServiceV1(scope.Store, scope.Store,
                new NormalJournalDraftApprovalPolicyV1(binding, grants, companyContext, user), binding, grants, companyContext, user,
                new FixedCorrelation(Guid.NewGuid().ToString("N")), Sources);
        }
    }
}
