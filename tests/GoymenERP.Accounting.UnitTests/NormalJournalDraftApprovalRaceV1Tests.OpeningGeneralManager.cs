using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Domain.Journals;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>
/// kural (FNS-D251/D264, K-114) over the real <see cref="AccountingStore"/> and <see cref="NormalJournalDraftServiceV1"/>
/// (in-memory provider, not race proof): the opening journal (<c>accounting.opening-balance</c>) waits for the General Manager at
/// ANY amount. The Accounting Manager's approval answers Ok with <c>AwaitingGeneralManager</c> and writes no journal; only an
/// authorised General Manager who is neither the preparer nor the first approver posts it, once. The opening gate, stock fence
/// and release lock are synthetic and clear; the amount (10) is far below the synthetic limit (1000000).
/// </summary>
public sealed partial class NormalJournalDraftApprovalRaceV1Tests
{
    [Fact]
    public async Task K114_opening_draft_below_the_limit_waits_and_without_general_manager_authority_nothing_posts()
    {
        var book = await Book.CreateAsync();
        book.GeneralManagerLimits.Limit = 1000000m;
        var draft = await book.CreateOpeningDraftAsync();

        var manager = await book.OpeningManagerApproveAsync(Checker, draft.Id, "k114-manager");
        Assert.Equal((AccountingApiStatus.Ok, nameof(NormalJournalDraftStatusV1.AwaitingGeneralManager), 2L, (Guid?)null),
            (manager.Status, manager.Resource!.Status, manager.Resource.Version, manager.Resource.PostedJournalId));

        var denied = await book.OpeningGeneralManagerApproveAsync(GeneralManager, draft.Id, 2, "k114-gm-denied",
            new WithoutGeneralManagerAuthority());

        Assert.Equal(AccountingApiStatus.Denied, denied.Status);
        Assert.Equal(0, await book.JournalCountAsync());
        var row = await book.DraftRowAsync(draft.Id);
        Assert.Equal(((int)NormalJournalDraftStatusV1.AwaitingGeneralManager, 2L, (Guid?)null),
            (row.Status, row.Version, row.PostedJournalId));
        Assert.Equal((int)AccountingGeneralManagerStepStatusV1.Awaiting, (await book.NormalGeneralManagerStepAsync(draft.Id)).Status);
    }

    [Fact]
    public async Task K114_an_authorised_general_manager_who_did_not_prepare_it_posts_the_opening_journal_exactly_once()
    {
        var book = await Book.CreateAsync();
        book.GeneralManagerLimits.Limit = 1000000m;
        var draft = await book.CreateOpeningDraftAsync();
        Assert.Equal(nameof(NormalJournalDraftStatusV1.AwaitingGeneralManager),
            (await book.OpeningManagerApproveAsync(Checker, draft.Id, "k114-manager")).Resource!.Status);

        var approved = await book.OpeningGeneralManagerApproveAsync(GeneralManager, draft.Id, 2, "k114-gm");
        var replay = await book.OpeningGeneralManagerApproveAsync(GeneralManager, draft.Id, 2, "k114-gm");

        Assert.Equal((AccountingApiStatus.Ok, nameof(NormalJournalDraftStatusV1.Approved), draft.Id),
            (approved.Status, approved.Resource!.Draft.Status, approved.Resource.Draft.PostedJournalId!.Value));
        Assert.Equal((AccountingApiStatus.Ok, true, draft.Id), (replay.Status, replay.IsReplay, replay.Resource!.Draft.PostedJournalId!.Value));
        Assert.Equal(1, await book.JournalCountAsync());
        Assert.Equal(1, await book.DeliveryCountAsync(draft));
        var row = await book.DraftRowAsync(draft.Id);
        Assert.Equal(((int)NormalJournalDraftStatusV1.Approved, 3L, draft.Id, GeneralManager),
            (row.Status, row.Version, row.PostedJournalId!.Value, row.ApprovedByUserId!.Value));
    }

    [Fact]
    public async Task K114_the_preparer_who_is_also_general_manager_cannot_approve_their_own_opening_journal()
    {
        var book = await Book.CreateAsync();
        book.GeneralManagerLimits.Limit = 1000000m;
        var draft = await book.CreateOpeningDraftAsync();
        Assert.Equal(nameof(NormalJournalDraftStatusV1.AwaitingGeneralManager),
            (await book.OpeningManagerApproveAsync(Checker, draft.Id, "k114-manager")).Resource!.Status);

        // The preparer holds every name, the General Manager's included: still refused (FNS-D136 maker != checker, the S9p
        // excluded-actor code), nothing is posted.
        var own = await book.OpeningGeneralManagerApproveAsync(Preparer, draft.Id, 2, "k114-own");
        // The Accounting Manager who approved first is not the General Manager of the same draft either.
        var first = await book.OpeningGeneralManagerApproveAsync(Checker, draft.Id, 2, "k114-first");

        Assert.Equal((AccountingApiStatus.Unprocessable, NormalJournalDraftStoreCodesV1.GeneralManagerMakerChecker, "excluded_actor:proposer"),
            (own.Status, own.Code, own.Field));
        Assert.Equal((AccountingApiStatus.Unprocessable, NormalJournalDraftStoreCodesV1.GeneralManagerMakerChecker, "excluded_actor:first_approver"),
            (first.Status, first.Code, first.Field));
        Assert.Equal(0, await book.JournalCountAsync());
        var row = await book.DraftRowAsync(draft.Id);
        Assert.Equal(((int)NormalJournalDraftStatusV1.AwaitingGeneralManager, 2L, (Guid?)null),
            (row.Status, row.Version, row.PostedJournalId));
    }

    /// <summary>Every name but the General Manager's approval.</summary>
    private sealed class WithoutGeneralManagerAuthority : IErpAuthorityRevalidationService
    {
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(permission == AccountingJournalReversalPermissionNamesV1.GeneralManagerApprove
                ? PermissionScope.Denied
                : Granted());
    }

    /// <summary>A synthetic opening gate that is always clear: no refusal, no difference, no stock line.</summary>
    private sealed class ClearOpeningGate : IAccountingOpeningJournalGateV1
    {
        public Task<IReadOnlyList<AccountingSubledgerReconciliationLineV1>> CompareAfterPostingAsync(Guid companyId,
            AccountingOpeningJournalPostedRowV1 posted, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<AccountingOpeningJournalCheckV1> CheckAsync(Guid companyId, NormalJournalDraftRecordV1 draft,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new AccountingOpeningJournalCheckV1(draft.Id, draft.Version, draft.Request.Source.SourceId,
                draft.Request.CurrencyId, draft.Request.Dates.AccountingDate, true, [], null,
                new AccountingOpeningStockMovementAnswerV1(AccountingOpeningStockMovementStatusesV1.None, 0, null, null), [], [], [], [],
                DateTimeOffset.UnixEpoch, [], [], []));
    }

    /// <summary>A synthetic stock fence that is held, with no movement and no stock value.</summary>
    private sealed class HeldStockFence : IAccountingOpeningStockFencePortV1, IAccountingOpeningStockFenceV1
    {
        public AccountingOpeningStockFenceAnswerV1 Answer { get; } = new(AccountingOpeningStockFenceStatusesV1.Held, 0, []);

        public Task<IAccountingOpeningStockFenceV1> EnterAsync(Guid companyId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IAccountingOpeningStockFenceV1>(this);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class GrantedReleaseLock : IAccountingOpeningReleaseLockV1
    {
        public Task<bool> HoldAsync(Guid companyId, CancellationToken cancellationToken = default) => Task.FromResult(true);
    }

    private sealed partial class Book
    {
        /// <summary>A manual opening draft (public route, no supporting document, with the preparer's reason).</summary>
        public Task<NormalJournalDraftV1> CreateOpeningDraftAsync() =>
            CreateDraftAsync(purpose: AccountingOpeningJournalV1.PostingPurpose, consumer: NormalJournalDraftPublicServiceV1.Consumer,
                support: SyntheticSupport);

        public async Task<AccountingApiResult<NormalJournalDraftViewV1>> OpeningManagerApproveAsync(Guid actor, Guid draftId,
            string key)
        {
            await using var scope = Open(actor);
            return await OpeningService(scope, actor, new SyntheticNormalApprovalProtocolPort(scope.Store), new FixedAuthority())
                .ApproveAsync(draftId, 1, September, key);
        }

        public async Task<AccountingApiResult<NormalJournalDraftGeneralManagerDecisionViewV1>> OpeningGeneralManagerApproveAsync(
            Guid actor, Guid draftId, long expectedVersion, string key, IErpAuthorityRevalidationService? authority = null)
        {
            await using var scope = Open(actor);
            return await OpeningService(scope, actor, scope.Store, authority ?? new FixedAuthority())
                .ApproveAsGeneralManagerAsync(draftId, new(expectedVersion), key);
        }

        private NormalJournalDraftServiceV1 OpeningService(RequestScope scope, Guid actor, IAccountingNormalJournalDraftStore drafts,
            IErpAuthorityRevalidationService grants)
        {
            var companyContext = new CompanyContext();
            companyContext.Set(Company);
            var user = new FixedUser(actor, Company);
            var binding = new NormalJournalPermissionBindingV1();
            return new NormalJournalDraftServiceV1(drafts, scope.Store,
                new NormalJournalDraftApprovalPolicyV1(binding, grants, companyContext, user), binding, grants, companyContext, user,
                new FixedCorrelation(Guid.NewGuid().ToString("N")), Sources, new ClearOpeningGate(), new HeldStockFence(),
                new GrantedReleaseLock());
        }
    }
}
