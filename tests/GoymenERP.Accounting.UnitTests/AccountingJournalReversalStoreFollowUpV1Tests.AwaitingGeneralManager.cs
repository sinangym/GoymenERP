using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>
/// S26b / FNS-D238 read-only list of the reversal proposals waiting for the General Manager (in-memory provider): the
/// decision's own permission (<c>accounting.journal.gm-approve</c>), company scoped, <c>canDecide</c> answered by the shared
/// <see cref="AccountingGeneralManagerApprovalPolicyV1.MayDecide"/> for the caller.
/// </summary>
public sealed partial class AccountingJournalReversalStoreFollowUpV1Tests
{
    [Fact]
    public async Task The_awaiting_general_manager_list_shows_the_waiting_reversal_with_its_facts_and_can_decide_only_for_an_unrelated_person()
    {
        var book = await Book.CreateAsync();
        book.GeneralManagerLimits.Limit = null;
        var (source, proposalId) = await book.FinanceRejectionProposalAsync("SENTETIK-gm-list");
        var eventId = (await book.RejectionByProposalAsync(proposalId)).EventId;
        Assert.Equal("AwaitingGeneralManager", (await book.ApproveAsync(Checker, proposalId, 1, "gm-list-manager")).Resource!.Status);

        var answer = await book.AwaitingGeneralManagerViaServiceAsync(GeneralManager, AccountingJournalReversalPermissionNamesV1.GeneralManagerApprove);

        Assert.Equal(AccountingApiStatus.Ok, answer.Status);
        Assert.Equal(book.Company, answer.Resource!.CompanyId);
        var item = Assert.Single(answer.Resource.Items);
        var step = await book.GeneralManagerStepAsync(proposalId);
        Assert.Equal((AccountingJournalReversalAwaitingGeneralManagerKindsV1.FinanceRejectionReversal, proposalId, 2, RejectionDay, RejectionDay,
                "100", await book.JournalCurrencyAsync(source.Id), Rejecter, Checker,
                step.ManagerApprovedAtUtc, (Guid?)eventId, true),
            (item.Kind, item.ProposalId, item.Version, item.AccountingDate, item.TransactionDate, item.TotalDebit, item.CurrencyId,
                item.ProposedBy, item.ManagerApprovedBy, item.ManagerApprovedAtUtc, item.FinanceRejectionEventId, item.CanDecide));
        Assert.StartsWith("Finans reddi: ", item.Reason, StringComparison.Ordinal);

        Assert.Equal(((string?)null, (string?)null), (item.CannotDecideReason, item.LockoutReason));
        // S9p lockout: each excluded caller reads a fixed role code (the rejecter is also the proposer: named the rejecter).
        foreach (var (excluded, code) in new[] { (Rejecter, "excluded_actor:rejecter"), (Recorder, "excluded_actor:recorder"),
                     (Checker, "excluded_actor:first_approver") })
        {
            var mine = await book.AwaitingGeneralManagerViaServiceAsync(excluded, AccountingJournalReversalPermissionNamesV1.GeneralManagerApprove);
            var refused = Assert.Single(mine.Resource!.Items);
            Assert.Equal((false, code), (refused.CanDecide, refused.CannotDecideReason));
            Assert.DoesNotContain(excluded.ToString("D"), refused.CannotDecideReason!, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task The_awaiting_general_manager_list_reads_no_eligible_approver_only_when_every_company_wide_holder_is_excluded()
    {
        var book = await Book.CreateAsync();
        book.GeneralManagerLimits.Limit = null;
        var (_, proposalId) = await book.FinanceRejectionProposalAsync("SENTETIK-gm-lockout");
        Assert.Equal("AwaitingGeneralManager", (await book.ApproveAsync(Checker, proposalId, 1, "gm-lockout-manager")).Resource!.Status);
        var permission = AccountingJournalReversalPermissionNamesV1.GeneralManagerApprove;

        // Only excluded people hold the permission: locked, and the code names no one. Nothing is decided or relaxed.
        var locked = Assert.Single((await book.AwaitingGeneralManagerViaServiceAsync(GeneralManager, permission,
            holders: new FixedHolders([Rejecter, Recorder, Checker]))).Resource!.Items);
        Assert.Equal(("no_eligible_approver", true, (string?)null), (locked.LockoutReason, locked.CanDecide, locked.CannotDecideReason));
        var excluded = Assert.Single((await book.AwaitingGeneralManagerViaServiceAsync(Recorder, permission,
            holders: new FixedHolders([Rejecter, Recorder, Checker]))).Resource!.Items);
        Assert.Equal(("no_eligible_approver", false, "excluded_actor:recorder"),
            (excluded.LockoutReason, excluded.CanDecide, excluded.CannotDecideReason));
        Assert.Equal(1, await book.ProposalCountAsync());

        // Another company-wide holder exists, or the holders are unknown: no lockout code.
        Assert.Null(Assert.Single((await book.AwaitingGeneralManagerViaServiceAsync(GeneralManager, permission,
            holders: new FixedHolders([Recorder, GeneralManager]))).Resource!.Items).LockoutReason);
        Assert.Null(Assert.Single((await book.AwaitingGeneralManagerViaServiceAsync(GeneralManager, permission,
            holders: new FixedHolders(null))).Resource!.Items).LockoutReason);
    }

    private sealed class FixedHolders(IReadOnlyList<Guid>? holders) : IAccountingDecisionHolderReadV1
    {
        public Task<IReadOnlyList<Guid>?> CompanyWideHoldersAsync(Guid companyId, string permission, CancellationToken cancellationToken = default) =>
            Task.FromResult(holders);
    }

    [Fact]
    public async Task The_awaiting_general_manager_list_carries_the_settings_currency_code_beside_the_currency_id()
    {
        var book = await Book.CreateAsync();
        book.GeneralManagerLimits.Limit = null;
        var (source, proposalId) = await book.FinanceRejectionProposalAsync("SENTETIK-gm-list-currency");
        Assert.Equal("AwaitingGeneralManager", (await book.ApproveAsync(Checker, proposalId, 1, "gm-list-currency")).Resource!.Status);

        var item = Assert.Single((await List()).Resource!.Items);
        Assert.Equal((await book.JournalCurrencyAsync(source.Id), "TRY"), (item.CurrencyId, item.CurrencyCode));

        // A currency the owner's candidate list does not name has no code; the id stays.
        book.GeneralManagerCurrencies.LiraCurrency = Guid.NewGuid();
        var unnamed = Assert.Single((await List()).Resource!.Items);
        Assert.Equal((item.CurrencyId, (string?)null), (unnamed.CurrencyId, unnamed.CurrencyCode));

        // An unreadable source fails the list closed (503), never a guessed code.
        book.GeneralManagerCurrencies.LiraCurrency = null;
        book.GeneralManagerCurrencies.Refuse = true;
        Assert.Equal(AccountingStoreCodes.ProviderUnavailable,
            (await Assert.ThrowsAsync<AccountingStoreException>(() => book.AwaitingGeneralManagerInCompanyAsync(book.Company, GeneralManager))).Code);
        var refused = await List();
        Assert.Equal((AccountingApiStatus.Unavailable, (AccountingJournalReversalAwaitingGeneralManagerListV1?)null), (refused.Status, refused.Resource));
        book.GeneralManagerCurrencies.Refuse = false;
        Assert.Equal("TRY", Assert.Single((await List()).Resource!.Items).CurrencyCode);

        Task<AccountingApiResult<AccountingJournalReversalAwaitingGeneralManagerListV1>> List() =>
            book.AwaitingGeneralManagerViaServiceAsync(GeneralManager, AccountingJournalReversalPermissionNamesV1.GeneralManagerApprove);
    }

    [Fact]
    public async Task The_empty_awaiting_general_manager_list_does_not_read_settings()
    {
        var book = await Book.CreateAsync();
        await book.FinanceRejectionProposalAsync("SENTETIK-gm-list-no-settings");
        book.GeneralManagerCurrencies.Refuse = true;

        var empty = await book.AwaitingGeneralManagerViaServiceAsync(GeneralManager, AccountingJournalReversalPermissionNamesV1.GeneralManagerApprove);

        Assert.Equal(AccountingApiStatus.Ok, empty.Status);
        Assert.Empty(empty.Resource!.Items);
    }

    [Fact]
    public async Task The_awaiting_general_manager_list_is_empty_without_waiting_proposals_and_denied_without_the_permission_or_company_access()
    {
        var book = await Book.CreateAsync();
        await book.FinanceRejectionProposalAsync("SENTETIK-gm-list-empty");

        var empty = await book.AwaitingGeneralManagerViaServiceAsync(GeneralManager, AccountingJournalReversalPermissionNamesV1.GeneralManagerApprove);
        Assert.Equal(AccountingApiStatus.Ok, empty.Status);
        Assert.Empty(empty.Resource!.Items);

        // Only accounting.journal.gm-approve opens it: the reversal approval or the journal read permission does not.
        foreach (var other in new[] { AccountingJournalReversalPermissionNamesV1.Approve, ErpPermissions.AccountingJournalsRead })
            Assert.Equal(AccountingApiStatus.Denied, (await book.AwaitingGeneralManagerViaServiceAsync(GeneralManager, other)).Status);
        Assert.Equal(AccountingApiStatus.Denied, (await book.AwaitingGeneralManagerViaServiceAsync(GeneralManager,
            AccountingJournalReversalPermissionNamesV1.GeneralManagerApprove, userCompany: Guid.NewGuid())).Status);
    }

    [Fact]
    public async Task Another_company_does_not_see_the_proposals_waiting_for_the_general_manager()
    {
        var book = await Book.CreateAsync();
        book.GeneralManagerLimits.Limit = null;
        var (_, proposalId) = await book.FinanceRejectionProposalAsync("SENTETIK-gm-list-company");
        Assert.Equal("AwaitingGeneralManager", (await book.ApproveAsync(Checker, proposalId, 1, "gm-list-company")).Resource!.Status);

        var other = Guid.NewGuid();
        var list = await book.AwaitingGeneralManagerInCompanyAsync(other, GeneralManager);

        Assert.Equal(other, list.CompanyId);
        Assert.Empty(list.Items);
    }

    [Fact]
    public async Task A_waiting_proposal_whose_step_is_not_waiting_fails_the_list_closed_instead_of_guessing()
    {
        var book = await Book.CreateAsync();
        book.GeneralManagerLimits.Limit = null;
        var (_, proposalId) = await book.FinanceRejectionProposalAsync("SENTETIK-gm-list-broken");
        Assert.Equal("AwaitingGeneralManager", (await book.ApproveAsync(Checker, proposalId, 1, "gm-list-broken")).Resource!.Status);
        await book.DecideStepOnlyAsync(proposalId);

        var answer = await book.AwaitingGeneralManagerViaServiceAsync(GeneralManager, AccountingJournalReversalPermissionNamesV1.GeneralManagerApprove);

        Assert.Equal((AccountingApiStatus.Unavailable, (AccountingJournalReversalAwaitingGeneralManagerListV1?)null), (answer.Status, answer.Resource));
    }

    /// <summary>Grants exactly one permission company-wide and denies every other.</summary>
    private sealed class SinglePermissionAuthority(string allowed) : IErpAuthorityRevalidationService
    {
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(permission == allowed ? Granted() : PermissionScope.Denied);
    }

    private sealed partial class Book
    {
        public async Task<AccountingApiResult<AccountingJournalReversalAwaitingGeneralManagerListV1>> AwaitingGeneralManagerViaServiceAsync(
            Guid actor, string grantedPermission, Guid? userCompany = null, IAccountingDecisionHolderReadV1? holders = null)
        {
            await using var scope = Open(actor);
            var company = new CompanyContext();
            company.Set(Company);
            var service = new AccountingFinanceRejectionServiceV1(scope.Store, scope.Store, new SinglePermissionAuthority(grantedPermission),
                company, new FixedUser(actor, userCompany ?? Company), new FixedCorrelation("SENTETIK-gm-list"), holders);
            return await service.ListAwaitingGeneralManagerAsync();
        }

        /// <summary>The store of another company over the same database (its query filter applies).</summary>
        public async Task<AccountingJournalReversalAwaitingGeneralManagerListV1> AwaitingGeneralManagerInCompanyAsync(Guid companyId, Guid actor)
        {
            var companyContext = new CompanyContext();
            companyContext.Set(companyId);
            var options = new DbContextOptionsBuilder<AccountingDbContext>()
                .UseInMemoryDatabase(database, root)
                .ConfigureWarnings(warnings => warnings.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
                .Options;
            await using var dbContext = new AccountingDbContext(options, companyContext);
            var store = new AccountingStore(dbContext, companyContext, Audit, new FixedTimeProvider(Now),
                new AccountingAmountScaleVerifier(SyntheticSettings.Scale(companyId, 2)),
                generalManagerLimits: GeneralManagerLimits, generalManagerCurrencies: GeneralManagerCurrencies);
            return await store.ListAwaitingGeneralManagerAsync(actor);
        }

        public Task<Guid> JournalCurrencyAsync(Guid journalId) =>
            ReadAsync(dbContext => dbContext.Journals.Where(row => row.Id == journalId).Select(row => row.CurrencyId).SingleAsync());

        /// <summary>Inconsistent facts (only reachable by a defect): the step is decided while the proposal still waits.</summary>
        public async Task DecideStepOnlyAsync(Guid proposalId)
        {
            await using var scope = Open(Maker);
            var step = await scope.Db.JournalReversalGeneralManagerSteps.SingleAsync(row => row.ProposalId == proposalId);
            step.Status = (int)AccountingGeneralManagerStepStatusV1.Rejected;
            step.DecidedBy = GeneralManager;
            step.DecidedAtUtc = Now;
            step.DecisionReason = "SENTETIK tutarsiz";
            await scope.Db.SaveChangesAsync();
        }
    }
}
