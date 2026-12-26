using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>S9a / FNS-D224, D235–D237 on real SQL Server: constraints, the draft-row fence and the forward-fix Down guard.</summary>
public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    private static readonly Guid FinanceRejecter = Guid.Parse("e0420000-0000-4000-8000-0000000000f1");
    private static readonly Guid FinanceRecorder = Guid.Parse("e0420000-0000-4000-8000-0000000000f2");

    [SqlServerFact]
    public async Task Finance_rejection_proposes_on_the_rejection_day_refuses_rejecter_and_recorder_and_its_Down_guard_keeps_it()
    {
        await using var run = await Run.StartAsync(true); await OpenVoucherPeriod(run);
        var guard = Assert.IsType<SqlOperation>(
            new GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations.AddFinanceRejectionReversals().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);

        var admitted = await run.AdmitAsync(CompanyA, Request(CompanyA));
        var posted = await ApproveVoucher(run, admitted.VoucherDraftId!.Value, _ => Task.CompletedTask);
        var journal = posted.JournalId!.Value;
        var day = await run.ScalarAsync<DateTime>("SELECT AccountingDate FROM accounting.Journals WHERE CompanyId=@c AND Id=@j",
            ("@c", CompanyA), ("@j", journal));
        var payment = Guid.NewGuid();
        await SeedPostedNormalDraft(run, payment, journal, posted.PeriodId!.Value);

        var rejection = FinanceRejection(payment, DateOnly.FromDateTime(day));
        Assert.Equal(AccountingFinanceRejectionReversalStatusV1.Proposed, await AcceptFinanceRejection(run, rejection));
        Assert.Equal(AccountingFinanceRejectionReversalStatusV1.Proposed, await AcceptFinanceRejection(run, rejection));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c",
            ("@c", CompanyA)));
        var proposal = await run.ScalarAsync<Guid>("SELECT ProposalId FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c AND EventId=@e",
            ("@c", CompanyA), ("@e", rejection.EventId));
        Assert.Equal(FinanceRejecter, await run.ScalarAsync<Guid>(
            "SELECT ProposedByUserId FROM accounting.JournalReversalProposals WHERE CompanyId=@c AND Id=@p AND SourceJournalId=@j AND AccountingDate=@d AND Status=1",
            ("@c", CompanyA), ("@p", proposal), ("@j", journal), ("@d", day)));

        foreach (var excluded in new[] { FinanceRecorder, FinanceRejecter })
        {
            var refused = await Assert.ThrowsAsync<AccountingJournalReversalPolicyExceptionV1>(() => ApproveSourceReversal(run, proposal, excluded));
            Assert.Equal(AccountingJournalReversalPolicyCodesV1.MakerCheckerRequired, refused.Code);
        }
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId=@c", ("@c", CompanyA)));
        var reversed = await ApproveSourceReversal(run, proposal, ReversalChecker);
        Assert.Equal(AccountingJournalReversalProposalStatusV1.Approved, reversed.Status);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.JournalLines a JOIN accounting.JournalLines b ON a.CompanyId=b.CompanyId AND a.LineNumber=b.LineNumber WHERE a.CompanyId=@c AND a.JournalId=@s AND b.JournalId=@r AND (a.AccountId<>b.AccountId OR a.Debit<>b.Credit OR a.Credit<>b.Debit)",
            ("@c", CompanyA), ("@s", journal), ("@r", reversed.ReversalJournalId!.Value)));

        // The database itself refuses a rejection that names one person as both rejecter and recorder.
        var same = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "INSERT INTO accounting.FinanceRejectionReversals (CompanyId, EventId, SourceKind, SourceId, RejectedBy, RecordedBy, RejectedAtUtc, ReversalOn, Reason, RequestHash, CorrelationId, ReceivedAtUtc, Status, ProposalId, UpdatedAtUtc) "
            + "VALUES ('" + CompanyA.ToString("D") + "', NEWID(), 'expense-payment', NEWID(), '" + FinanceRejecter.ToString("D") + "', '"
            + FinanceRejecter.ToString("D") + "', SYSUTCDATETIME(), '2026-11-10', N'SENTETIK', REPLICATE('A',64), N'c', SYSUTCDATETIME(), 1, NULL, SYSUTCDATETIME())"));
        Assert.Equal(547, same.Number);

        var kept = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard));
        Assert.Equal(52618, kept.Number);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c",
            ("@c", CompanyA)));
    }

    [SqlServerFact]
    public async Task Finance_rejection_of_an_unposted_draft_waits_and_moves_only_the_draft_row_version()
    {
        await using var run = await Run.StartAsync(true); await OpenVoucherPeriod(run);
        var payment = Guid.NewGuid();
        var draft = await SeedDraftOnly(run, payment);
        var before = await run.ScalarAsync<byte[]>("SELECT RowVersion FROM accounting.NormalJournalDrafts WHERE CompanyId=@c AND Id=@i",
            ("@c", CompanyA), ("@i", draft));

        Assert.Equal(AccountingFinanceRejectionReversalStatusV1.WaitingOriginal,
            await AcceptFinanceRejection(run, FinanceRejection(payment, new DateOnly(2026, 11, 10))));

        Assert.NotEqual(before, await run.ScalarAsync<byte[]>("SELECT RowVersion FROM accounting.NormalJournalDrafts WHERE CompanyId=@c AND Id=@i",
            ("@c", CompanyA), ("@i", draft)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.NormalJournalDrafts WHERE CompanyId=@c AND Id=@i AND Status=1 AND Version=1 AND PostedJournalId IS NULL",
            ("@c", CompanyA), ("@i", draft)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.JournalReversalProposals WHERE CompanyId=@c", ("@c", CompanyA)));
    }

    [SqlServerFact]
    public async Task Finance_rejection_of_a_source_with_two_posted_journals_waits_for_review_and_the_status_check_keeps_review_without_a_proposal()
    {
        // S9a review P2-1 on real SQL: the system does not pick one of two posted journals; status 4 never carries a proposal.
        // The choice list labels each journal's currency from Settings (the voucher currency is synthetic TRY here).
        await using var run = await Run.StartAsync(true, JournalCurrency("TRY")); await OpenVoucherPeriod(run);
        var payment = Guid.NewGuid();
        foreach (var n in new[] { 1, 2 })
        {
            var invoice = n == 1 ? Invoice : Guid.NewGuid();
            var admitted = await run.AdmitAsync(CompanyA, Request(CompanyA) with
            {
                InvoiceId = invoice, SourceDocumentId = n == 1 ? SourceDocument : Guid.NewGuid(),
                IdempotencyKey = AccountingSourceDocumentKindsV1.SalesInvoiceKey(invoice, 1),
            });
            var posted = await ApproveVoucher(run, admitted.VoucherDraftId!.Value, _ => Task.CompletedTask);
            await SeedPostedNormalDraft(run, payment, posted.JournalId!.Value, posted.PeriodId!.Value);
        }

        var rejection = FinanceRejection(payment, new DateOnly(2026, 11, 10));
        Assert.Equal(AccountingFinanceRejectionReversalStatusV1.WaitingReview, await AcceptFinanceRejection(run, rejection));
        Assert.Equal(AccountingFinanceRejectionReversalStatusV1.WaitingReview, await AcceptFinanceRejection(run, rejection));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c AND EventId=@e AND Status=4 AND ProposalId IS NULL",
            ("@c", CompanyA), ("@e", rejection.EventId)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.JournalReversalProposals WHERE CompanyId=@c", ("@c", CompanyA)));

        // The read-only choice list translates on SQL Server: both posted journals, totals from their lines, none standing.
        await using (var scope = run.Factory.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
            var candidates = await scope.ServiceProvider.GetRequiredService<IAccountingFinanceRejectionStoreV1>()
                .ListFinanceRejectionReversalCandidatesAsync(rejection.EventId);
            Assert.Equal(2, candidates!.Items.Count);
            Assert.All(candidates.Items, x => Assert.False(x.AlreadyReversedOrProposed));
            Assert.All(candidates.Items, x => Assert.Equal("1440", x.TotalDebit));
            Assert.All(candidates.Items, x => Assert.Equal("TRY", x.CurrencyCode));
        }

        var withProposal = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "UPDATE accounting.FinanceRejectionReversals SET ProposalId=NEWID() WHERE CompanyId='" + CompanyA.ToString("D") + "'"));
        Assert.Equal(547, withProposal.Number);
    }

    [SqlServerFact]
    public async Task Finance_rejection_of_an_original_with_a_linked_correction_waits_for_review_with_no_proposal_and_no_reversal()
    {
        // The original journal and a linked correction of 300: the system writes neither the original's amount nor the
        // original minus the correction (no amount rule); the rejection waits for an accountant without a proposal.
        await using var run = await Run.StartAsync(true); await OpenVoucherPeriod(run);
        var (journal, period, day) = await PostedSourceOnSql(run, 1);
        var correction = await CorrectOnSql(run, journal, period, day, 300m);
        var payment = Guid.NewGuid();
        await SeedPostedNormalDraft(run, payment, journal, period);

        var rejection = FinanceRejection(payment, day);
        Assert.Equal(AccountingFinanceRejectionReversalStatusV1.WaitingReview, await AcceptFinanceRejection(run, rejection));

        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c AND EventId=@e AND Status=4 AND ProposalId IS NULL",
            ("@c", CompanyA), ("@e", rejection.EventId)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.JournalReversalProposals WHERE CompanyId=@c", ("@c", CompanyA)));
        await AssertNoReversalOnSql(run, journal, correction);
    }

    [SqlServerFact]
    public async Task A_reversed_correction_no_longer_blocks_and_the_accountants_proposal_reverses_the_original_so_all_four_journals_net_to_zero()
    {
        // Q1: only an effective correction blocks. Original 1440 + correction 300 -> review; the
        // accountant reverses the correction through the general reversal (proposed and approved by two people), then the
        // S9a-2 proposal for the original is accepted, approved and posted.
        await using var run = await Run.StartAsync(true); await OpenVoucherPeriod(run);
        var (journal, period, day) = await PostedSourceOnSql(run, 1);
        Assert.Equal(1440m, await run.ScalarAsync<decimal>(
            "SELECT SUM(Debit) FROM accounting.JournalLines WHERE CompanyId=@c AND JournalId=@j", ("@c", CompanyA), ("@j", journal)));
        var correction = await CorrectOnSql(run, journal, period, day, 300m);
        var payment = Guid.NewGuid();
        await SeedPostedNormalDraft(run, payment, journal, period);
        var rejection = FinanceRejection(payment, day);
        Assert.Equal(AccountingFinanceRejectionReversalStatusV1.WaitingReview, await AcceptFinanceRejection(run, rejection));
        await AssertNoReversalOnSql(run, journal, correction);

        // A pending general reversal of the correction does not lift the block: the S9a-2 proposal is still closed at approval.
        var correctionReversal = Guid.NewGuid();
        await ProposeGeneralReversalOnSql(run, correctionReversal, correction, period, day);
        var blocked = await ProposeFinanceRejectionOnSql(run, CompanyA, rejection.EventId, null, period, day);
        Assert.Equal(AccountingJournalReversalProposalStatusV1.Rejected,
            (await ApproveSourceReversal(run, blocked.ProposalId!.Value, ReversalChecker)).Status);
        await AssertClosedForCorrectionOnSql(run, blocked.ProposalId!.Value, rejection.EventId, ReversalChecker);

        // The correction's own reversal, approved by another person than its proposer, is posted. FNS-D264 A1: it is a manual
        // reversal (no cancelled source document), so after the manager's approval a synthetic General Manager posts it.
        Assert.Equal(AccountingJournalReversalProposalStatusV1.AwaitingGeneralManager,
            (await ApproveSourceReversal(run, correctionReversal, ReversalChecker)).Status);
        var reversedCorrection = await DecideAsGeneralManagerOnSql(run, correctionReversal, GeneralManagerActor, null);
        Assert.Equal(AccountingJournalReversalProposalStatusV1.Approved, reversedCorrection.Status);

        var view = await ProposeFinanceRejectionOnSql(run, CompanyA, rejection.EventId, null, period, day);
        Assert.Equal("Proposed", view.Status);
        var reversed = await ApproveSourceReversal(run, view.ProposalId!.Value, ReversalChecker);
        Assert.Equal(AccountingJournalReversalProposalStatusV1.Approved, reversed.Status);

        Assert.Equal(1440m, await run.ScalarAsync<decimal>(
            "SELECT SUM(l.Debit) FROM accounting.JournalLines l JOIN accounting.Journals j ON j.CompanyId=l.CompanyId AND j.Id=l.JournalId " +
            "WHERE l.CompanyId=@c AND j.Kind=2 AND j.LinkedJournalId=@j", ("@c", CompanyA), ("@j", journal)));
        Assert.Equal(300m, await run.ScalarAsync<decimal>(
            "SELECT SUM(l.Debit) FROM accounting.JournalLines l JOIN accounting.Journals j ON j.CompanyId=l.CompanyId AND j.Id=l.JournalId " +
            "WHERE l.CompanyId=@c AND j.Kind=2 AND j.LinkedJournalId=@x", ("@c", CompanyA), ("@x", correction)));
        var four = new[] { journal, correction, reversedCorrection.ReversalJournalId!.Value, reversed.ReversalJournalId!.Value };
        Assert.Equal(4, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId=@c AND Id IN (@a,@b,@d,@e)",
            ("@c", CompanyA), ("@a", four[0]), ("@b", four[1]), ("@d", four[2]), ("@e", four[3])));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM (SELECT AccountId FROM accounting.JournalLines WHERE CompanyId=@c AND JournalId IN (@a,@b,@d,@e) " +
            "GROUP BY AccountId HAVING SUM(Debit-Credit)<>0) net",
            ("@c", CompanyA), ("@a", four[0]), ("@b", four[1]), ("@d", four[2]), ("@e", four[3])));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c AND EventId=@e AND Status=3 AND ProposalId=@p",
            ("@c", CompanyA), ("@e", rejection.EventId), ("@p", view.ProposalId!.Value)));
    }

    [SqlServerFact]
    public async Task Correction_linked_after_the_proposal_closes_it_at_the_manager_approval_and_the_rejection_returns_to_review()
    {
        await using var run = await Run.StartAsync(true); await OpenVoucherPeriod(run);
        var (journal, proposal, eventId) = await FinanceRejectionProposalOnSql(run);
        var (period, day) = await JournalPeriodAndDayOnSql(run, journal);
        var correction = await CorrectOnSql(run, journal, period, day, 300m);

        var closed = await ApproveSourceReversal(run, proposal, ReversalChecker);

        Assert.Equal((AccountingJournalReversalProposalStatusV1.Rejected, 2, (Guid?)null),
            (closed.Status, closed.Version, closed.ReversalJournalId));
        await AssertClosedForCorrectionOnSql(run, proposal, eventId, ReversalChecker);
        await AssertNoReversalOnSql(run, journal, correction);
        // The closed proposal is not approvable any more.
        await Assert.ThrowsAsync<AccountingVersionConflictException>(() => ApproveSourceReversal(run, proposal, VoucherChecker));
        await AssertNoReversalOnSql(run, journal, correction);
    }

    [SqlServerFact]
    public async Task Finance_rejection_and_correction_racing_in_both_orders_never_post_a_reversal_that_ignores_the_correction()
    {
        await using var run = await Run.StartAsync(true); await OpenVoucherPeriod(run);
        foreach (var (n, correctionFirst) in new[] { (1, true), (2, false) })
        {
            var (journal, period, day) = await PostedSourceOnSql(run, n);
            var payment = Guid.NewGuid();
            await SeedPostedNormalDraft(run, payment, journal, period);
            var rejection = FinanceRejection(payment, day);

            Task<Guid> correcting = null!;
            Task<AccountingFinanceRejectionReversalStatusV1> rejecting = null!;
            if (correctionFirst)
            {
                correcting = Task.Run(() => CorrectRetryingOnSql(run, journal, period, day, 300m));
                rejecting = Task.Run(() => AcceptFinanceRejectionRetrying(run, rejection));
            }
            else
            {
                rejecting = Task.Run(() => AcceptFinanceRejectionRetrying(run, rejection));
                correcting = Task.Run(() => CorrectRetryingOnSql(run, journal, period, day, 300m));
            }
            await Task.WhenAll(correcting, rejecting);
            var correction = correcting.Result;

            // Either the rejection saw the correction (review, no proposal) or it became a proposal first; then the
            // approval refuses it. Never a posted reversal of the uncorrected journal.
            var status = rejecting.Result;
            Assert.Contains(status, new[] { AccountingFinanceRejectionReversalStatusV1.WaitingReview, AccountingFinanceRejectionReversalStatusV1.Proposed });
            if (status == AccountingFinanceRejectionReversalStatusV1.Proposed)
            {
                var proposal = await run.ScalarAsync<Guid>(
                    "SELECT ProposalId FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c AND EventId=@e", ("@c", CompanyA), ("@e", rejection.EventId));
                Assert.Equal(AccountingJournalReversalProposalStatusV1.Rejected, (await ApproveSourceReversal(run, proposal, ReversalChecker)).Status);
                await AssertClosedForCorrectionOnSql(run, proposal, rejection.EventId, ReversalChecker);
            }
            else
            {
                Assert.Equal(1, await run.ScalarAsync<int>(
                    "SELECT COUNT(*) FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c AND EventId=@e AND Status=4 AND ProposalId IS NULL",
                    ("@c", CompanyA), ("@e", rejection.EventId)));
            }

            await AssertNoReversalOnSql(run, journal, correction);
        }
    }

    [SqlServerFact]
    public async Task The_same_finance_event_delivered_twice_concurrently_keeps_one_rejection_and_one_proposal()
    {
        await using var run = await Run.StartAsync(true); await OpenVoucherPeriod(run);
        var (journal, period, day) = await PostedSourceOnSql(run, 1);
        var payment = Guid.NewGuid();
        await SeedPostedNormalDraft(run, payment, journal, period);
        var rejection = FinanceRejection(payment, day);

        var answers = await Task.WhenAll(
            Task.Run(() => AcceptFinanceRejectionRetrying(run, rejection)),
            Task.Run(() => AcceptFinanceRejectionRetrying(run, rejection)));

        Assert.All(answers, x => Assert.Equal(AccountingFinanceRejectionReversalStatusV1.Proposed, x));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c", ("@c", CompanyA)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.JournalReversalProposals WHERE CompanyId=@c AND SourceJournalId=@j", ("@c", CompanyA), ("@j", journal)));
        Assert.Equal(AccountingFinanceRejectionReversalStatusV1.Proposed, await AcceptFinanceRejection(run, rejection));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.JournalReversalProposals WHERE CompanyId=@c", ("@c", CompanyA)));
    }

    [SqlServerFact]
    public async Task The_accountant_names_the_journal_another_source_or_another_company_is_refused_and_the_right_one_is_proposed()
    {
        await using var run = await Run.StartAsync(true); await OpenVoucherPeriod(run);
        var payment = Guid.NewGuid();
        var (first, period, day) = await PostedSourceOnSql(run, 1);
        var (second, _, _) = await PostedSourceOnSql(run, 2);
        var (otherSource, _, _) = await PostedSourceOnSql(run, 3);
        await SeedPostedNormalDraft(run, payment, first, period);
        await SeedPostedNormalDraft(run, payment, second, period);
        await SeedPostedNormalDraft(run, Guid.NewGuid(), otherSource, period);
        var rejection = FinanceRejection(payment, day);
        Assert.Equal(AccountingFinanceRejectionReversalStatusV1.WaitingReview, await AcceptFinanceRejection(run, rejection));

        // Not one of the source's posted journals: another source's journal, an unknown id, or no name with two journals.
        foreach (var named in new Guid?[] { otherSource, Guid.NewGuid(), null })
        {
            var refused = await Assert.ThrowsAsync<AccountingStoreException>(() =>
                ProposeFinanceRejectionOnSql(run, CompanyA, rejection.EventId, named, period, day));
            Assert.Equal(AccountingFinanceRejectionCodesV1.OriginalUnavailable, refused.Code);
        }
        // Another company sees no such rejection (its query filter), even with the right journal named.
        var foreign = await Assert.ThrowsAsync<AccountingStoreException>(() =>
            ProposeFinanceRejectionOnSql(run, CompanyB, rejection.EventId, second, period, day));
        Assert.Equal(AccountingFinanceRejectionCodesV1.NotFound, foreign.Code);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.JournalReversalProposals WHERE CompanyId=@c", ("@c", CompanyA)));

        var view = await ProposeFinanceRejectionOnSql(run, CompanyA, rejection.EventId, second, period, day);
        Assert.Equal("Proposed", view.Status);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.JournalReversalProposals WHERE CompanyId=@c AND Id=@p AND SourceJournalId=@j AND Status=1",
            ("@c", CompanyA), ("@p", view.ProposalId!.Value), ("@j", second)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c AND EventId=@e AND Status=3 AND ProposalId=@p",
            ("@c", CompanyA), ("@e", rejection.EventId), ("@p", view.ProposalId.Value)));
    }

    [SqlServerFact]
    public async Task Finance_rejection_on_a_closed_period_day_waits_for_a_period_and_the_accountants_open_period_choice_proposes()
    {
        await using var run = await Run.StartAsync(true); await OpenVoucherPeriod(run);
        var (journal, november, day) = await PostedSourceOnSql(run, 1);
        var payment = Guid.NewGuid();
        await SeedPostedNormalDraft(run, payment, journal, november);
        // Seeded as already closed (the cross-owner close/carry has its own SQL facts).
        Assert.Equal(1, await run.ScalarAsync<int>(
            "UPDATE accounting.Periods SET Status=2, ClosedByUserId=@u, ClosedAtUtc=SYSUTCDATETIME(), Version=Version+1, UpdatedAtUtc=SYSUTCDATETIME() " +
            "WHERE CompanyId=@c AND Id=@p; SELECT @@ROWCOUNT;", ("@u", VoucherChecker), ("@c", CompanyA), ("@p", november)));

        var rejection = FinanceRejection(payment, day);
        Assert.Equal(AccountingFinanceRejectionReversalStatusV1.WaitingPeriod, await AcceptFinanceRejection(run, rejection));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.JournalReversalProposals WHERE CompanyId=@c", ("@c", CompanyA)));

        var december = Guid.NewGuid();
        await using (var scope = run.Factory.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
            var periods = scope.ServiceProvider.GetRequiredService<IAccountingPeriodStore>();
            var maker = Request(CompanyA).SourceActorId;
            var (created, _) = await periods.ProposePeriodAsync(december, new(2026, 12, 1), new(2026, 12, 31), maker, VoucherMetadata(maker));
            await periods.ApprovePeriodAsync(december, created.Version, VoucherChecker, VoucherMetadata(VoucherChecker));
        }
        var closedChoice = await Assert.ThrowsAsync<AccountingStoreException>(() =>
            ProposeFinanceRejectionOnSql(run, CompanyA, rejection.EventId, null, november, day));
        Assert.Equal(AccountingFinanceRejectionCodesV1.PeriodNotOpen, closedChoice.Code);

        var chosen = new DateOnly(2026, 12, 3);
        var view = await ProposeFinanceRejectionOnSql(run, CompanyA, rejection.EventId, null, december, chosen);
        Assert.Equal("Proposed", view.Status);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.JournalReversalProposals WHERE CompanyId=@c AND Id=@p AND SourceJournalId=@j AND PeriodId=@d AND AccountingDate=@a AND Status=1",
            ("@c", CompanyA), ("@p", view.ProposalId!.Value), ("@j", journal), ("@d", december), ("@a", chosen.ToDateTime(TimeOnly.MinValue))));
    }

    private static AccountingFinanceRejectionV1 FinanceRejection(Guid payment, DateOnly day) => new(CompanyA, Guid.NewGuid(),
        AccountingFinanceRejectionReversalInboxV1.ExpensePaymentKind, payment, FinanceRejecter, FinanceRecorder,
        DateTimeOffset.Parse("2026-11-10T09:00:00Z"), day, "SENTETIK yanlış kasa", "SENTETIK-rejection", "SENTETIK-cause");

    private static async Task<AccountingFinanceRejectionReversalStatusV1> AcceptFinanceRejection(Run run, AccountingFinanceRejectionV1 rejection)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
        return await scope.ServiceProvider.GetRequiredService<IAccountingFinanceRejectionReversalStoreV1>().AcceptAsync(rejection);
    }

    /// <summary>The inbox retries a rejection that lost a serializable race (deadlock or unique index); so does this helper.</summary>
    private static async Task<AccountingFinanceRejectionReversalStatusV1> AcceptFinanceRejectionRetrying(Run run, AccountingFinanceRejectionV1 rejection)
    {
        for (var attempt = 1; ; attempt++)
        {
            try { return await AcceptFinanceRejection(run, rejection); }
            catch (AccountingInvoiceJournalRetryException) when (attempt < 20) { await Task.Delay(25 * attempt); }
        }
    }

    /// <summary>The n-th posted sales voucher journal of this run (n = 1 is the default request), its period and day.</summary>
    private static async Task<(Guid Journal, Guid Period, DateOnly Day)> PostedSourceOnSql(Run run, int n)
    {
        var invoice = n == 1 ? Invoice : Guid.NewGuid();
        var admitted = await run.AdmitAsync(CompanyA, Request(CompanyA) with
        {
            InvoiceId = invoice, SourceDocumentId = n == 1 ? SourceDocument : Guid.NewGuid(),
            IdempotencyKey = AccountingSourceDocumentKindsV1.SalesInvoiceKey(invoice, 1),
        });
        var posted = await ApproveVoucher(run, admitted.VoucherDraftId!.Value, _ => Task.CompletedTask);
        var (period, day) = await JournalPeriodAndDayOnSql(run, posted.JournalId!.Value);
        return (posted.JournalId!.Value, period, day);
    }

    private static async Task<(Guid Period, DateOnly Day)> JournalPeriodAndDayOnSql(Run run, Guid journal) =>
        (await run.ScalarAsync<Guid>("SELECT PeriodId FROM accounting.Journals WHERE CompanyId=@c AND Id=@j", ("@c", CompanyA), ("@j", journal)),
            DateOnly.FromDateTime(await run.ScalarAsync<DateTime>("SELECT AccountingDate FROM accounting.Journals WHERE CompanyId=@c AND Id=@j",
                ("@c", CompanyA), ("@j", journal))));

    /// <summary>A real correction journal (the store's correction path) linked to the journal: one debit/credit pair.</summary>
    private static async Task<Guid> CorrectOnSql(Run run, Guid journal, Guid period, DateOnly day, decimal amount)
    {
        var debit = await run.ScalarAsync<Guid>("SELECT TOP(1) AccountId FROM accounting.JournalLines WHERE CompanyId=@c AND JournalId=@j AND Debit>0 ORDER BY LineNumber",
            ("@c", CompanyA), ("@j", journal));
        var credit = await run.ScalarAsync<Guid>("SELECT TOP(1) AccountId FROM accounting.JournalLines WHERE CompanyId=@c AND JournalId=@j AND Credit>0 ORDER BY LineNumber",
            ("@c", CompanyA), ("@j", journal));
        var id = Guid.NewGuid();
        await using var scope = run.Factory.Services.CreateAsyncScope();
        var store = ReversalPosting(scope.ServiceProvider);
        var outcome = await store.CorrectAsync("SENTETIK-correction", "SENTETIK-" + id.ToString("N"), Guid.NewGuid(), journal, id,
            "SENTETIK-correction-rule", new GoymenERP.Modules.Accounting.Domain.Journals.PostingDates(day, day, null, DateTimeOffset.UtcNow),
            [new(new(CompanyA, credit), amount, 0m), new(new(CompanyA, debit), 0m, amount)], period, VoucherMetadata(VoucherChecker));
        Assert.Equal(GoymenERP.Modules.Accounting.Domain.Posting.PostingOutcomeKind.Posted, outcome.Kind);
        return id;
    }

    private static async Task<Guid> CorrectRetryingOnSql(Run run, Guid journal, Guid period, DateOnly day, decimal amount)
    {
        for (var attempt = 1; ; attempt++)
        {
            try { return await CorrectOnSql(run, journal, period, day, amount); }
            catch (AccountingStoreException exception) when (exception.Code == AccountingStoreCodes.ConcurrentChange && attempt < 20)
            {
                await Task.Delay(25 * attempt);
            }
        }
    }

    /// <summary>No reversal of the journal exists and the only other journal linked to it is the one correction.</summary>
    private static async Task AssertNoReversalOnSql(Run run, Guid journal, Guid correction)
    {
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId=@c AND Kind=2", ("@c", CompanyA)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId=@c AND LinkedJournalId=@j", ("@c", CompanyA), ("@j", journal)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId=@c AND Id=@x AND Kind=3 AND LinkedJournalId=@j",
            ("@c", CompanyA), ("@x", correction), ("@j", journal)));
    }

    /// <summary>The proposal is closed by the system (Rejected, fixed reason) and the rejection waits for review with no proposal.</summary>
    private static async Task AssertClosedForCorrectionOnSql(Run run, Guid proposal, Guid eventId, Guid decidedBy)
    {
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.JournalReversalProposals WHERE CompanyId=@c AND Id=@p AND Status=3 AND ReversalJournalId IS NULL " +
            "AND DecidedByUserId=@d AND DecisionReason=@r",
            ("@c", CompanyA), ("@p", proposal), ("@d", decidedBy), ("@r", AccountingStore.FinanceRejectionCorrectionLinkedReason)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c AND EventId=@e AND Status=4 AND ProposalId IS NULL",
            ("@c", CompanyA), ("@e", eventId)));
    }

    private static async Task<AccountingFinanceRejectionViewV1> ProposeFinanceRejectionOnSql(Run run, Guid company, Guid eventId,
        Guid? journal, Guid period, DateOnly day)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope();
        var provider = scope.ServiceProvider;
        var context = provider.GetRequiredService<ICompanyContext>(); context.Set(company);
        var store = new AccountingStore(provider.GetRequiredService<AccountingDbContext>(), context,
            provider.GetRequiredService<GoymenERP.Modules.Audit.Application.Contracts.IAuditEventCollector>(), TimeProvider.System,
            new AccountingAmountScaleVerifier(new AccountingSqlServerRelationalAcceptanceTests.SyntheticMoneyProfiles(company)),
            generalManagerLimits: new SyntheticGmLimit(9_999_999_999m), generalManagerCurrencies: new VoucherCurrencies());
        return await store.ProposeFinanceRejectionReversalAsync(eventId, new(Guid.NewGuid(), period, day, day, null, "SENTETIK muhasebe secimi")
            { JournalId = journal }, VoucherChecker, _ => Task.CompletedTask,
            VoucherMetadata(VoucherChecker) with { PermissionCode = AccountingJournalReversalPermissionNamesV1.Propose });
    }

    /// <summary>A general (non-Finance) journal reversal proposal by the voucher checker, through the store's proposal path.</summary>
    private static async Task ProposeGeneralReversalOnSql(Run run, Guid proposalId, Guid journal, Guid period, DateOnly day)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope();
        var store = ReversalPosting(scope.ServiceProvider);
        var proposal = AccountingJournalReversalPolicyV1.Propose(CompanyA, VoucherChecker,
            new(proposalId, journal, period, day, day, null, "SENTETIK duzeltme fisini ters kayitla kapat"), DateTimeOffset.UtcNow);
        await store.CreateAsync(proposal, _ => Task.CompletedTask,
            VoucherMetadata(VoucherChecker) with { PermissionCode = AccountingJournalReversalPermissionNamesV1.Propose });
    }

    private static Task SeedPostedNormalDraft(Run run, Guid sourceId, Guid journalId, Guid periodId) =>
        SeedNormalDraft(run, sourceId, journalId, periodId);

    private static async Task<Guid> SeedDraftOnly(Run run, Guid sourceId)
    {
        var id = Guid.NewGuid();
        await SeedNormalDraft(run, sourceId, id, null);
        return id;
    }

    /// <summary>A synthetic Finance normal draft (posted when a period is given: its id is the posted journal's).</summary>
    private static async Task SeedNormalDraft(Run run, Guid sourceId, Guid id, Guid? periodId)
    {
        var currency = await run.ScalarAsync<Guid>("SELECT TOP(1) CurrencyId FROM accounting.Journals WHERE CompanyId=@c " +
            "UNION ALL SELECT NEWID() WHERE NOT EXISTS (SELECT 1 FROM accounting.Journals WHERE CompanyId=@c)", ("@c", CompanyA));
        var posted = periodId is not null;
        Assert.Equal(1, await run.ScalarAsync<int>(
            "INSERT INTO accounting.NormalJournalDrafts (Id, CompanyId, Status, Version, ContentHash, PreparedByUserId, PreparedAtUtc, " +
            "ApprovedByUserId, ApprovedAtUtc, PeriodId, PostedJournalId, Consumer, MessageId, SourceId, PostingPurpose, PostingRuleVersion, " +
            "CurrencyId, TransactionDate, AccountingDate, ValueDate, RecordedAtUtc, AccountPlanSourceVersion, AccountPlanSourceSha256, " +
            "AccountPlanApprovedByUserId, AccountPlanApprovedAtUtc, PostingRuleApprovedByUserId, PostingRuleApprovedAtUtc, CreatedAtUtc, UpdatedAtUtc) " +
            "VALUES (@id, @c, @status, 1, REPLICATE('A',64), @maker, SYSUTCDATETIME(), @approver, @approvedAt, @period, @journal, N'SENTETIK', " +
            "@message, @source, N'SENTETIK-expense', N'1', @currency, '2026-11-05', '2026-11-05', NULL, SYSUTCDATETIME(), N'1', REPLICATE('B',64), " +
            "@maker, SYSUTCDATETIME(), @maker, SYSUTCDATETIME(), SYSUTCDATETIME(), SYSUTCDATETIME()); SELECT @@ROWCOUNT;",
            ("@id", id), ("@c", CompanyA), ("@status", posted ? 2 : 1), ("@maker", VoucherChecker),
            ("@approver", posted ? (object)ReversalChecker : DBNull.Value), ("@approvedAt", posted ? (object)DateTimeOffset.Parse("2026-11-10T08:00:00Z") : DBNull.Value),
            ("@period", periodId is { } p ? (object)p : DBNull.Value), ("@journal", posted ? (object)id : DBNull.Value),
            ("@message", "SENTETIK-" + id.ToString("N")), ("@source", sourceId), ("@currency", currency)));
    }
}
