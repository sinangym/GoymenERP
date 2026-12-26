using System.Data.Common;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using GoymenERP.Modules.Accounting.Infrastructure.WorkInbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class AccountingSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Journal_reversal_pending_bulk_actor_query_preserves_company_page_and_native_KLN_D17_exclusion()
    {
        await using var run = await Run.StartAsync(); var period = await run.OpenSeptemberAsync(CompanyA);
        var proposals = new List<Guid>(); var journals = new List<Guid>();
        for (var i = 0; i < 3; i++)
        {
            await using var seed = run.Store(CompanyA); var id = Guid.NewGuid(); proposals.Add(id);
            var journal = (await seed.Postings.ReceiveAsync(Request(CompanyA, "pending-bulk-" + id.ToString("N"), Guid.NewGuid(), Accounts(CompanyA)), period, Metadata(run))).Journal!;
            journals.Add(journal.Id);
            var proposal = AccountingJournalReversalPolicyV1.Propose(CompanyA, run.Preparer,
                new(id, journal.Id, period, InSeptember.TransactionDate, InSeptember.AccountingDate, InSeptember.ValueDate, "SENTETIK bulk source"), RecordedAt.AddMinutes(i));
            await ((IAccountingJournalReversalProposalStoreV1)seed.Postings).CreateAsync(proposal, _ => Task.CompletedTask, Metadata(run));
        }
        // Schema-valid retained owner facts isolate the SQL reader. This is not a Sales cancellation E2E fixture.
        var first = PendingSourceVoucher(journals[0]); var second = PendingSourceVoucher(journals[1]);
        await SeedPendingSourceFacts(CompanyA, db =>
        {
            db.SourceDocumentVoucherDrafts.AddRange(first, second);
            db.SourceInvoiceCancellations.Add(Cancellation(first, CompanyA));
        });
        await SeedPendingSourceFacts(CompanyB, db => db.SourceInvoiceCancellations.Add(Cancellation(second, CompanyB)));
        var probe = new PendingSourceQueryProbe(); await using var scope = new ReversalApprovalScope(run, extra: probe);
        var source = new AccountingJournalReversalWorkInboxSourceV1(scope.Db, new(scope.Company, scope.User, scope.Authority));
        var context = new WorkInboxSourceContextV1(CompanyA, run.Actor.ToString("D"), run.Correlation, null);
        var result = await source.ListPendingAsync(context, 2, default);
        Assert.Equal(NativeApprovalQueueOutcomeV1.Found, result.Outcome); Assert.Equal(CompanyA, result.CompanyId);
        Assert.True(result.HasMore); Assert.Equal(proposals.Take(2), result.Items!.Select(x => x.ItemId));
        Assert.Equal(run.Actor.ToString("D"), Assert.Single(result.Items![0].ExcludedDeciders!)); Assert.True(result.Items[0].Excludes(run.Actor.ToString("D")));
        Assert.Null(result.Items[1].ExcludedDeciders); // Another company's cancellation is not this company's KLN-D17 source.
        // One bulk read each: the page, the KLN-D17 actors and the page's Finance rejection links (never N+1).
        Assert.Equal(3, probe.Commands.Count);
        Assert.Single(probe.Commands, x => x.Contains("JournalReversalProposals", StringComparison.Ordinal));
        Assert.Single(probe.Commands, x => x.Contains("FinanceRejectionReversals", StringComparison.Ordinal));
        Assert.Single(probe.Commands, x => x.Contains("SourceDocumentVoucherDrafts", StringComparison.Ordinal) && x.Contains("SourceInvoiceCancellations", StringComparison.Ordinal));
        scope.AssertClean();
        probe.Commands.Clear(); scope.Authority.Read = () => probe.Commands.Count < 2;
        var denied = await source.ListPendingAsync(context, 2, default);
        Assert.Equal(NativeApprovalQueueOutcomeV1.Denied, denied.Outcome); Assert.Null(denied.Items); Assert.Equal(2, probe.Commands.Count);
        scope.AssertClean();

        AccountingSourceDocumentVoucherDraftRow PendingSourceVoucher(Guid journal) => new()
        {
            CompanyId = CompanyA, Id = journal, DocumentKind = "sales-invoice", SourceDocumentId = Guid.NewGuid(), InvoiceId = Guid.NewGuid(),
            FinalizedVersion = 1, SourceActorId = run.Actor, PartyId = Guid.NewGuid(), CurrencyId = Currency, DocumentDate = InSeptember.TransactionDate,
            PeriodId = period, MappingVersion = 1, Status = 2, JournalId = journal, ApprovedBy = run.Preparer,
            ApprovedAtUtc = RecordedAt, Version = 2, CreatedAtUtc = RecordedAt, UpdatedAtUtc = RecordedAt,
        };
        AccountingSourceInvoiceCancellationRow Cancellation(AccountingSourceDocumentVoucherDraftRow voucher, Guid company) => new()
        {
            CompanyId = company, CancellationId = Guid.NewGuid(), DocumentKind = voucher.DocumentKind, SourceDocumentId = voucher.SourceDocumentId,
            InvoiceId = voucher.InvoiceId, FinalizedVersion = voucher.FinalizedVersion, CancelledBy = run.Preparer, CancelledAtUtc = RecordedAt,
            Reason = "SENTETIK", RequestHash = new string('A', 64), CorrelationId = run.Correlation, RecordedAtUtc = RecordedAt,
        };
        async Task SeedPendingSourceFacts(Guid company, Action<AccountingDbContext> seed)
        {
            var binding = new CompanyContext(); binding.Set(company);
            await using var db = new AccountingDbContext(new DbContextOptionsBuilder<AccountingDbContext>().UseSqlServer(run.Factory.DatabaseConnectionString,
                sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", AccountingDbContext.Schema)).Options, binding);
            seed(db); await db.SaveChangesAsync();
        }
    }
    // WRK-03 (YOL-D17, YOL-D28, YOL-D33, D10): over real SQL the follow-up lists the pending proposal exactly as the screen
    // does (proposer, KLN-D17 cancellation actor) under the resolved company only, and after the manager's approval reads the
    // decision at the DecidedAtUtc the owner stored.
    [SqlServerFact]
    public async Task Journal_reversal_follow_up_lists_the_screen_item_and_reads_the_stored_manager_decision_time()
    {
        await using var run = await Run.StartAsync(); var id = await ReversalSafetyPrepare(run);
        var journal = await run.ScalarAsync<Guid>("SELECT SourceJournalId FROM accounting.JournalReversalProposals WHERE Id=@id", ("@id", id));
        var period = await run.ScalarAsync<Guid>("SELECT PeriodId FROM accounting.JournalReversalProposals WHERE Id=@id", ("@id", id));
        var cancellationActor = Guid.NewGuid();
        var voucher = new AccountingSourceDocumentVoucherDraftRow
        {
            CompanyId = CompanyA, Id = journal, DocumentKind = "sales-invoice", SourceDocumentId = Guid.NewGuid(), InvoiceId = Guid.NewGuid(),
            FinalizedVersion = 1, SourceActorId = cancellationActor, PartyId = Guid.NewGuid(), CurrencyId = Currency, DocumentDate = InSeptember.TransactionDate,
            PeriodId = period, MappingVersion = 1, Status = 2, JournalId = journal, ApprovedBy = run.Preparer,
            ApprovedAtUtc = RecordedAt, Version = 2, CreatedAtUtc = RecordedAt, UpdatedAtUtc = RecordedAt,
        };
        var binding = new CompanyContext(); binding.Set(CompanyA);
        await using (var seed = new AccountingDbContext(new DbContextOptionsBuilder<AccountingDbContext>().UseSqlServer(run.Factory.DatabaseConnectionString,
            sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", AccountingDbContext.Schema)).Options, binding))
        {
            seed.SourceDocumentVoucherDrafts.Add(voucher);
            seed.SourceInvoiceCancellations.Add(new AccountingSourceInvoiceCancellationRow
            {
                CompanyId = CompanyA, CancellationId = Guid.NewGuid(), DocumentKind = voucher.DocumentKind, SourceDocumentId = voucher.SourceDocumentId,
                InvoiceId = voucher.InvoiceId, FinalizedVersion = voucher.FinalizedVersion, CancelledBy = run.Preparer, CancelledAtUtc = RecordedAt,
                Reason = "SENTETIK", RequestHash = new string('A', 64), CorrelationId = run.Correlation, RecordedAtUtc = RecordedAt,
            });
            await seed.SaveChangesAsync();
        }

        DateTimeOffset since;
        await using (var scope = new ReversalApprovalScope(run))
        {
            var source = new AccountingJournalReversalWorkInboxSourceV1(scope.Db, new(scope.Company, scope.User, scope.Authority));
            var shown = Assert.Single((await source.ListPendingAsync(new(CompanyA, run.Actor.ToString("D"), run.Correlation, null), 10, default)).Items!);
            var listed = await source.ListPendingForFollowUpAsync(CompanyA, 10, default);
            Assert.Equal((NativeApprovalQueueOutcomeV1.Found, CompanyA, false), (listed.Outcome, listed.CompanyId, listed.HasMore));
            var followed = Assert.Single(listed.Items!);
            Assert.Equal((shown.ItemId, shown.PreparedBy, shown.WaitingSinceUtc, shown.Link, shown.DocumentLabel),
                (followed.ItemId, followed.PreparedBy, followed.WaitingSinceUtc, followed.Link, followed.DocumentLabel));
            Assert.Equal((id, run.Preparer.ToString("D")), (followed.ItemId, followed.PreparedBy));
            Assert.Equal(shown.ExcludedDeciders, followed.ExcludedDeciders);
            Assert.Equal(cancellationActor.ToString("D"), Assert.Single(followed.ExcludedDeciders!));
            since = followed.WaitingSinceUtc;
            Assert.Equal(WorkInboxDecisionAnswerV1.StillPending(), await source.ReadDecisionAsync(CompanyA, id, since, default));
            Assert.Equal(NativeApprovalQueueOutcomeV1.Denied, (await source.ListPendingForFollowUpAsync(CompanyB, 10, default)).Outcome);
            scope.AssertClean();

            Assert.Equal(AccountingApiStatus.Ok, (await scope.Approve(id, "reversal-follow-up")).Status);
        }

        var decidedAt = await run.ScalarAsync<DateTimeOffset>("SELECT DecidedAtUtc FROM accounting.JournalReversalProposals WHERE Id=@id", ("@id", id));
        await using (var scope = new ReversalApprovalScope(run))
        {
            var source = new AccountingJournalReversalWorkInboxSourceV1(scope.Db, new(scope.Company, scope.User, scope.Authority));
            Assert.Empty((await source.ListPendingForFollowUpAsync(CompanyA, 10, default)).Items!);
            var answer = await source.ReadDecisionAsync(CompanyA, id, since, default);
            Assert.Equal(WorkInboxDecisionAnswerV1.Decided(decidedAt, WorkInboxDecisionsV1.Approved), answer);
            Assert.True(WorkInboxDecisionsV1.IsValid(answer, since));
            Assert.Equal(WorkInboxDecisionAnswerV1.Unavailable(), await source.ReadDecisionAsync(CompanyB, id, since, default));
            scope.AssertClean();
        }
    }

    private sealed class PendingSourceQueryProbe : DbCommandInterceptor
    {
        public List<string> Commands { get; } = [];
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result, CancellationToken token = default)
        { Commands.Add(command.CommandText); return ValueTask.FromResult(result); }
    }
}
