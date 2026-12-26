using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// Peşin müşteri kuralı, Adım 1
/// without a database: the working terms model (live and revision indexes, payload and decision checks, the fence token), the
/// forward-fix Down (52654), the write guard, and the real service in memory: no default (NotSelected), one step by an
/// approver, a proposal decided by another person, Credit → Cash refused while a live limit or a pending proposal exists, a
/// limit written only on a Credit account (bumping the fence), the panel's working terms. SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class FinancePartyCreditLimitTests
{
    private const string TermsReason = "SENTETIK çalışma şekli";

    [Fact]
    public void Working_terms_are_a_company_history_row_with_a_fenced_effective_record_and_a_forward_fix_Down()
    {
        using var context = Context();
        var design = context.GetService<IDesignTimeModel>().Model;
        var terms = design.FindEntityType(typeof(PartyWorkingTermsRow))!;
        Assert.Equal((FinanceDbContext.Schema, "PartyWorkingTerms"), (terms.GetSchema(), terms.GetTableName()));
        Assert.Single(context.Model.FindEntityType(typeof(PartyWorkingTermsRow))!.GetDeclaredQueryFilters());
        Assert.True(terms.FindProperty(nameof(PartyWorkingTermsRow.Version))!.IsConcurrencyToken);
        Assert.True(terms.FindProperty(nameof(PartyWorkingTermsRow.LimitFence))!.IsConcurrencyToken);
        Assert.Equal(FinanceDbContext.PartyWorkingTermsPayloadCheck,
            Assert.Single(terms.GetCheckConstraints(), check => check.Name == "CK_PartyWorkingTerms_Payload").Sql);
        Assert.Contains("[Terms] IN (1, 2)", FinanceDbContext.PartyWorkingTermsPayloadCheck, StringComparison.Ordinal);
        Assert.Equal(FinanceDbContext.PartyWorkingTermsDecisionCheck,
            Assert.Single(terms.GetCheckConstraints(), check => check.Name == "CK_PartyWorkingTerms_Decision").Sql);
        var live = Assert.Single(terms.GetIndexes(), index => index.GetDatabaseName() == FinanceDbContext.PartyWorkingTermsLiveIndex);
        Assert.True(live.IsUnique);
        Assert.Equal("[Status] IN (1, 2)", live.GetFilter());
        var revisions = Assert.Single(terms.GetIndexes(), index => index.GetDatabaseName() == "UX_PartyWorkingTerms_Revision");
        Assert.True(revisions.IsUnique);
        Assert.Equal([nameof(PartyWorkingTermsRow.CompanyId), nameof(PartyWorkingTermsRow.CompanyAccountId),
            nameof(PartyWorkingTermsRow.AccountRevision)], revisions.Properties.Select(property => property.Name));
        Assert.False(context.Database.HasPendingModelChanges());

        var migration = new AddPartyWorkingTerms();
        Assert.DoesNotContain(migration.UpOperations, operation => operation is SqlOperation);
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]);
        Assert.Single(migration.DownOperations, operation => operation is SqlOperation);
        Assert.Contains("THROW 52654", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[finance].[PartyWorkingTerms]", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[finance].[PartyWorkingTermsCommands]", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("20261222210243_AddPartyWorkingTerms", context.Database.GetMigrations());
    }

    [Fact]
    public async Task An_account_without_a_record_is_not_selected_and_no_limit_is_written_on_it()
    {
        await using var run = new Run { WorkingTerms = null };
        var view = await run.TermsViewAsync(Approver);
        Assert.Equal((ReadOutcome.Found, PartyWorkingTerms.NotSelected, "0", (PartyWorkingTermsRecordView?)null),
            (view.Outcome, view.Resource!.Terms, view.Resource.Revision, view.Resource.Effective));

        var set = await run.SetAsync(Approver, new PartyCreditLimitSetRequest(Party, Account, Currency, "100", "0"));
        AssertIssue(set, CommandOutcome.ValidationFailed, "companyAccountId", PartyWorkingTermsCodesV1.LimitWorkingTermsNotSelected);
        var proposed = await run.ProposeAsync(Proposer,
            new PartyCreditLimitProposeRequest(Party, Account, PartyCreditLimitKind.Set, Currency, "100", "0"));
        AssertIssue(proposed, CommandOutcome.ValidationFailed, "companyAccountId", PartyWorkingTermsCodesV1.LimitWorkingTermsNotSelected);
        Assert.Empty(await run.AllRowsAsync());
        Assert.Empty(await run.CommandsAsync());
    }

    [Fact]
    public async Task A_cash_account_gets_no_limit_and_a_credit_limit_write_moves_the_fence()
    {
        await using (var cash = new Run { WorkingTerms = FinancePartyWorkingTermsStore.Cash })
        {
            var set = await cash.SetAsync(Approver, new PartyCreditLimitSetRequest(Party, Account, Currency, "100", "0"));
            AssertIssue(set, CommandOutcome.ValidationFailed, "companyAccountId", PartyWorkingTermsCodesV1.LimitWorkingTermsCash);
        }

        await using var run = new Run();
        Assert.Equal(CommandOutcome.Succeeded,
            (await run.SetAsync(Approver, new PartyCreditLimitSetRequest(Party, Account, Currency, "100", "0"))).Outcome);
        Assert.Equal(1L, Assert.Single(await run.TermsRowsAsync()).LimitFence);
        // A removal is not a limit write: the fence stays.
        Assert.Equal(CommandOutcome.Succeeded,
            (await run.RemoveAsync(Approver, new PartyCreditLimitRemoveRequest(Party, Account, "1"))).Outcome);
        Assert.Equal(1L, Assert.Single(await run.TermsRowsAsync()).LimitFence);
    }

    [Fact]
    public async Task An_approver_changes_the_terms_in_one_step_and_credit_to_cash_waits_for_the_limit_to_go()
    {
        await using var run = new Run();
        Assert.Equal(CommandOutcome.Succeeded,
            (await run.SetAsync(Approver, new PartyCreditLimitSetRequest(Party, Account, Currency, "100", "0"))).Outcome);
        var refused = await run.TermsAsync(Approver, (service, context, metadata) => service.SetAsync(context, metadata,
            new PartyWorkingTermsSetRequest(Party, Account, PartyWorkingTerms.Cash, TermsReason, "1"), CancellationToken.None));
        Assert.Equal((CommandOutcome.ValidationFailed, PartyWorkingTermsCodesV1.CashHasCreditLimit),
            (refused.Outcome, Assert.Single(refused.Issues).Code));

        Assert.Equal(CommandOutcome.Succeeded,
            (await run.RemoveAsync(Approver, new PartyCreditLimitRemoveRequest(Party, Account, "1"))).Outcome);
        var unchanged = await run.TermsAsync(Approver, (service, context, metadata) => service.SetAsync(context, metadata,
            new PartyWorkingTermsSetRequest(Party, Account, PartyWorkingTerms.Credit, TermsReason, "1"), CancellationToken.None));
        Assert.Equal(PartyWorkingTermsCodesV1.Unchanged, Assert.Single(unchanged.Issues).Code);
        var cash = await run.TermsAsync(Approver, (service, context, metadata) => service.SetAsync(context, metadata,
            new PartyWorkingTermsSetRequest(Party, Account, PartyWorkingTerms.Cash, TermsReason, "1"), CancellationToken.None));
        Assert.Equal((CommandOutcome.Succeeded, PartyWorkingTerms.Cash, PartyWorkingTermsSource.Direct, "2"),
            (cash.Outcome, cash.Resource!.Terms, cash.Resource.Source, cash.Resource.Revision));
        Assert.Equal([(FinancePartyWorkingTermsStore.Credit, FinancePartyWorkingTermsStore.Superseded),
                (FinancePartyWorkingTermsStore.Cash, FinancePartyWorkingTermsStore.Approved)],
            (await run.TermsRowsAsync()).Select(row => (row.Terms, row.Status)));
        var audit = Assert.Single(await run.AuditsAsync(cash.Resource.Id));
        Assert.Equal(("finance.working-terms.set.v1", "Finance.PartyWorkingTerms"), (audit.EventType, audit.EntityType));
        Assert.Contains(TermsReason, audit.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_proposer_proposes_the_terms_and_only_another_approver_decides_with_the_cash_rule_checked_again()
    {
        await using var run = new Run { WorkingTerms = null };
        var denied = await run.TermsAsync(Proposer, (service, context, metadata) => service.SetAsync(context, metadata,
            new PartyWorkingTermsSetRequest(Party, Account, PartyWorkingTerms.Credit, TermsReason, "0"), CancellationToken.None),
            new ProposerPermission());
        Assert.Equal(CommandOutcome.Denied, denied.Outcome);
        var proposed = await run.TermsAsync(Proposer, (service, context, metadata) => service.ProposeAsync(context, metadata,
            new PartyWorkingTermsProposeRequest(Party, Account, PartyWorkingTerms.Credit, TermsReason, "0"), CancellationToken.None),
            new ProposerPermission());
        Assert.Equal((CommandOutcome.Succeeded, PartyWorkingTermsStatus.Proposed), (proposed.Outcome, proposed.Resource!.Status));
        var second = await run.TermsAsync(Proposer, (service, context, metadata) => service.ProposeAsync(context, metadata,
            new PartyWorkingTermsProposeRequest(Party, Account, PartyWorkingTerms.Cash, TermsReason, "0"), CancellationToken.None),
            new ProposerPermission());
        Assert.Equal(PartyWorkingTermsCodesV1.ProposalPending, Assert.Single(second.Issues).Code);

        var self = await run.TermsAsync(Proposer, (service, context, metadata) => service.ApproveAsync(context, metadata,
            new PartyWorkingTermsApproveRequest(proposed.Resource.Id, proposed.Resource.Version), CancellationToken.None));
        Assert.Equal(CommandOutcome.Denied, self.Outcome);
        var approved = await run.TermsAsync(Approver, (service, context, metadata) => service.ApproveAsync(context, metadata,
            new PartyWorkingTermsApproveRequest(proposed.Resource.Id, proposed.Resource.Version), CancellationToken.None));
        Assert.Equal((CommandOutcome.Succeeded, PartyWorkingTermsSource.Proposal, "1"),
            (approved.Outcome, approved.Resource!.Source, approved.Resource.Revision));

        // A Cash proposal made while there is no limit is refused at approval once a limit exists.
        var toCash = await run.TermsAsync(Proposer, (service, context, metadata) => service.ProposeAsync(context, metadata,
            new PartyWorkingTermsProposeRequest(Party, Account, PartyWorkingTerms.Cash, TermsReason, "1"), CancellationToken.None),
            new ProposerPermission());
        Assert.Equal(CommandOutcome.Succeeded, toCash.Outcome);
        Assert.Equal(CommandOutcome.Succeeded,
            (await run.SetAsync(Approver, new PartyCreditLimitSetRequest(Party, Account, Currency, "100", "0"))).Outcome);
        var late = await run.TermsAsync(Approver, (service, context, metadata) => service.ApproveAsync(context, metadata,
            new PartyWorkingTermsApproveRequest(toCash.Resource!.Id, toCash.Resource.Version), CancellationToken.None));
        Assert.Equal((CommandOutcome.ValidationFailed, PartyWorkingTermsCodesV1.CashHasCreditLimit),
            (late.Outcome, Assert.Single(late.Issues).Code));
        var rejected = await run.TermsAsync(Approver, (service, context, metadata) => service.RejectAsync(context, metadata,
            new PartyWorkingTermsRejectRequest(toCash.Resource!.Id, toCash.Resource.Version, "SENTETIK limit var"), CancellationToken.None));
        Assert.Equal(PartyWorkingTermsStatus.Rejected, rejected.Resource!.Status);
    }

    [Fact]
    public void The_write_guard_admits_only_a_decision_a_supersession_or_a_one_step_fence_bump()
    {
        using var context = Memory();
        var row = new PartyWorkingTermsRow
        {
            Id = Guid.NewGuid(), CompanyId = CompanyA, PartyId = Party, CompanyAccountId = Account,
            Terms = FinancePartyWorkingTermsStore.Credit, Status = FinancePartyWorkingTermsStore.Approved,
            Source = FinancePartyWorkingTermsStore.SourceDirect, Reason = TermsReason, AccountRevision = 1, Version = 1,
            ProposedBy = Approver, ProposedAtUtc = At, DecidedBy = Approver, DecidedAtUtc = At, UpdatedAtUtc = At,
        };
        context.PartyWorkingTerms.Add(row);
        context.SaveChanges();

        row.LimitFence = 1;
        context.SaveChanges();
        row.LimitFence = 3;
        Assert.Throws<InvalidOperationException>(() => context.SaveChanges());
        row.LimitFence = 1;
        row.Terms = FinancePartyWorkingTermsStore.Cash;
        row.Version = 2;
        Assert.Throws<InvalidOperationException>(() => context.SaveChanges());
    }

    private static FinanceDbContext Memory()
    {
        var company = new GoymenERP.BuildingBlocks.Multitenancy.CompanyContext();
        company.Set(CompanyA);
        return new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
            .UseInMemoryDatabase($"finance-working-terms-{Guid.NewGuid():N}").Options, company);
    }
}
