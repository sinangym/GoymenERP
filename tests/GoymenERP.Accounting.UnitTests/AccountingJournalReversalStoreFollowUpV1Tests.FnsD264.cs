using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using GoymenERP.Modules.Accounting.Domain.Journals;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>
/// FNS-D264 A1/B over the real <see cref="AccountingStore"/> (in-memory provider, not race proof): a reversal a person proposes
/// without its source document being cancelled always waits for the General Manager, whatever the amount; the automatic
/// reversals (a cancelled invoice's journal, a Finance rejection) keep the amount limit only. The book's default synthetic
/// limit is far above the 100 source journal, so "small" here means below the limit.
/// </summary>
public sealed partial class AccountingJournalReversalStoreFollowUpV1Tests
{
    [Fact]
    public async Task FnsD264_a_manual_reversal_below_the_limit_waits_for_the_general_manager_and_its_proposer_never_approves()
    {
        var book = await Book.CreateAsync();
        var source = await book.PostSourceAsync("SENTETIK-d264-manual");
        var proposalId = Guid.NewGuid();
        await book.ProposeAsync(Maker, Proposal(proposalId, source.Id, book.September), "d264-manual-propose");

        // FNS-D264 C: the preparer (proposer) cannot approve their own reversal (the existing maker/checker, code-less 403).
        Assert.Equal(AccountingApiStatus.Denied, (await book.ApproveAsync(Maker, proposalId, 1, "d264-manual-self")).Status);
        await book.AssertUndecidedAsync(proposalId);

        var waiting = await book.ApproveAsync(Checker, proposalId, 1, "d264-manual-manager");

        Assert.Equal((AccountingApiStatus.Ok, "AwaitingGeneralManager"), (waiting.Status, waiting.Resource!.Status));
        Assert.Empty(await book.ReversalsOfAsync(source.Id));
        var step = await book.GeneralManagerStepAsync(proposalId);
        Assert.Equal((book.GeneralManagerLimits.Limit, 100m, (int)AccountingGeneralManagerStepStatusV1.Awaiting),
            (step.LimitTl, step.TotalDebit, step.Status));
        Assert.True(step.TotalDebit < step.LimitTl);
        // The proposer and the first approver are excluded from the General Manager decision too.
        AssertExcludedActor(await book.GeneralManagerApproveAsync(Maker, proposalId, 2, "d264-manual-gm-self"), "excluded_actor:proposer");
        AssertExcludedActor(await book.GeneralManagerApproveAsync(Checker, proposalId, 2, "d264-manual-gm-first"),
            "excluded_actor:first_approver");

        var approved = await book.GeneralManagerApproveAsync(GeneralManager, proposalId, 2, "d264-manual-gm");
        Assert.Equal((AccountingApiStatus.Ok, "Approved"), (approved.Status, approved.Resource!.Status));
        Assert.Single(await book.ReversalsOfAsync(source.Id));
    }

    [Fact]
    public async Task FnsD264_the_automatic_reversal_of_a_cancelled_invoice_voucher_below_the_limit_posts_on_the_manager_approval()
    {
        var book = await Book.CreateAsync();
        var source = await book.PostSourceAsync("SENTETIK-d264-invoice-voucher");
        await book.SeedCancelledInvoiceVoucherAsync(source.Id);
        var proposalId = Guid.NewGuid();
        await book.ProposeAsync(Maker, Proposal(proposalId, source.Id, book.September), "d264-invoice-voucher-propose");

        var approved = await book.ApproveAsync(Checker, proposalId, 1, "d264-invoice-voucher-manager");

        Assert.Equal((AccountingApiStatus.Ok, "Approved", Checker), (approved.Status, approved.Resource!.Status, approved.Resource.DecidedBy!.Value));
        Assert.Single(await book.ReversalsOfAsync(source.Id));
        Assert.Equal(0, await book.GeneralManagerStepCountAsync());
    }

    [Fact]
    public async Task FnsD264_the_automatic_reversal_of_a_cancelled_invoice_cogs_journal_below_the_limit_posts_on_the_manager_approval()
    {
        var book = await Book.CreateAsync();
        var posted = await book.PostSourceAsync("SENTETIK-d264-invoice-cogs");
        var cogs = await book.SeedCancelledInvoiceCogsJournalAsync(posted.Id, finalizedVersion: 2);
        var proposalId = Guid.NewGuid();
        await book.ProposeAsync(Maker, Proposal(proposalId, cogs, book.September), "d264-invoice-cogs-propose");

        var approved = await book.ApproveAsync(Checker, proposalId, 1, "d264-invoice-cogs-manager");

        Assert.Equal((AccountingApiStatus.Ok, "Approved"), (approved.Status, approved.Resource!.Status));
        Assert.Single(await book.ReversalsOfAsync(cogs));
        Assert.Equal(0, await book.GeneralManagerStepCountAsync());
    }

    /// <summary>The inventory cost cancellation reverses the latest real line correction (the replacement correction journal,
    /// which keeps the COGS source and purpose): that reversal is automatic too.</summary>
    [Fact]
    public async Task FnsD264_the_automatic_reversal_of_a_cancelled_invoice_cogs_replacement_correction_posts_on_the_manager_approval()
    {
        var book = await Book.CreateAsync();
        var posted = await book.PostSourceAsync("SENTETIK-d264-invoice-cogs-correction");
        var correction = await book.SeedCancelledInvoiceCogsJournalAsync(posted.Id, finalizedVersion: 2, asReplacementCorrection: true);
        var proposalId = Guid.NewGuid();
        await book.ProposeAsync(Maker, Proposal(proposalId, correction, book.September), "d264-invoice-cogs-correction-propose");

        var approved = await book.ApproveAsync(Checker, proposalId, 1, "d264-invoice-cogs-correction-manager");

        Assert.Equal((AccountingApiStatus.Ok, "Approved"), (approved.Status, approved.Resource!.Status));
        Assert.Single(await book.ReversalsOfAsync(correction));
        Assert.Equal(0, await book.GeneralManagerStepCountAsync());
    }

    [Fact]
    public async Task FnsD264_a_cogs_journal_of_another_finalized_version_than_the_cancelled_one_is_a_manual_reversal()
    {
        var book = await Book.CreateAsync();
        var posted = await book.PostSourceAsync("SENTETIK-d264-invoice-cogs-other");
        var cogs = await book.SeedCancelledInvoiceCogsJournalAsync(posted.Id, finalizedVersion: 2, cancelledVersion: 3);
        var proposalId = Guid.NewGuid();
        await book.ProposeAsync(Maker, Proposal(proposalId, cogs, book.September), "d264-invoice-cogs-other-propose");

        Assert.Equal("AwaitingGeneralManager", (await book.ApproveAsync(Checker, proposalId, 1, "d264-cogs-other")).Resource!.Status);
        Assert.Empty(await book.ReversalsOfAsync(cogs));
    }

    [Fact]
    public async Task FnsD264_the_automatic_reversal_of_a_finance_rejection_below_the_limit_posts_on_the_manager_approval()
    {
        var book = await Book.CreateAsync();
        var (source, proposalId) = await book.FinanceRejectionProposalAsync("SENTETIK-d264-finance-rejection");

        var approved = await book.ApproveAsync(Checker, proposalId, 1, "d264-finance-rejection-manager");

        Assert.Equal((AccountingApiStatus.Ok, "Approved"), (approved.Status, approved.Resource!.Status));
        Assert.Single(await book.ReversalsOfAsync(source.Id));
        Assert.Equal(0, await book.GeneralManagerStepCountAsync());
    }

    [Theory]
    [InlineData("100", false)]
    [InlineData("99.99", true)]
    public async Task FnsD264_the_automatic_reversals_keep_the_amount_limit_exactly_at_the_limit_no_step_one_kurus_above_a_step(
        string limit, bool generalManagerRequired)
    {
        var book = await Book.CreateAsync();
        book.GeneralManagerLimits.Limit = decimal.Parse(limit, System.Globalization.CultureInfo.InvariantCulture);
        var source = await book.PostSourceAsync("SENTETIK-d264-invoice-limit-" + limit);
        await book.SeedCancelledInvoiceVoucherAsync(source.Id);
        var proposalId = Guid.NewGuid();
        await book.ProposeAsync(Maker, Proposal(proposalId, source.Id, book.September), "d264-invoice-limit-propose-" + limit);

        var answer = await book.ApproveAsync(Checker, proposalId, 1, "d264-invoice-limit-" + limit);

        Assert.Equal(generalManagerRequired ? "AwaitingGeneralManager" : "Approved", answer.Resource!.Status);
        Assert.Equal(generalManagerRequired ? 1 : 0, await book.GeneralManagerStepCountAsync());
    }

    private sealed partial class Book
    {
        /// <summary>The journal becomes the posted source voucher of a sales invoice that was officially cancelled (KLN-D17 shape).</summary>
        public async Task SeedCancelledInvoiceVoucherAsync(Guid journalId)
        {
            await using var scope = Open(Maker);
            var sourceDocument = Guid.NewGuid();
            var invoice = Guid.NewGuid();
            scope.Db.SourceDocumentVoucherDrafts.Add(new AccountingSourceDocumentVoucherDraftRow
            {
                CompanyId = Company, Id = Guid.NewGuid(), DocumentKind = AccountingSourceDocumentKindsV1.SalesInvoice,
                SourceDocumentId = sourceDocument, InvoiceId = invoice, FinalizedVersion = 1, SourceActorId = Guid.NewGuid(),
                CurrencyId = World.Currency, DocumentDate = new DateOnly(2026, 9, 10), Status = 2, JournalId = journalId,
            });
            AddCancellation(scope.Db, sourceDocument, invoice, 1);
            await scope.Db.SaveChangesAsync();
        }

        /// <summary>A copy of the posted journal (header and lines; journals are append-only) as the Sales invoice line COGS
        /// journal of <paramref name="finalizedVersion"/> of an invoice whose finalized version <paramref name="cancelledVersion"/>
        /// (default: the same) was officially cancelled. Answers the copy's id.</summary>
        public async Task<Guid> SeedCancelledInvoiceCogsJournalAsync(Guid postedJournalId, long finalizedVersion, long? cancelledVersion = null,
            bool asReplacementCorrection = false)
        {
            await using var scope = Open(Maker);
            var original = await scope.Db.Journals.AsNoTracking().SingleAsync(row => row.Id == postedJournalId);
            var lines = await scope.Db.JournalLines.AsNoTracking().Where(row => row.JournalId == postedJournalId).ToListAsync();
            var id = Guid.NewGuid();
            var invoice = Guid.NewGuid();
            scope.Db.Journals.Add(new JournalRow
            {
                Id = id, CompanyId = Company, Kind = asReplacementCorrection ? (int)JournalKind.Correction : original.Kind, SourceId = invoice,
                LinkedJournalId = asReplacementCorrection ? postedJournalId : null, CorrectionId = asReplacementCorrection ? Guid.NewGuid() : null,
                PostingPurpose = InvoiceLineCogsPostingTraceV1.For(Guid.NewGuid(), finalizedVersion),
                PostingRuleVersion = original.PostingRuleVersion, CurrencyId = original.CurrencyId,
                TransactionDate = original.TransactionDate, AccountingDate = original.AccountingDate, RecordedAtUtc = Now,
                PeriodId = original.PeriodId, StoredAtUtc = Now, StoredBy = "SENTETIK", CorrelationId = "SENTETIK",
            });
            foreach (var line in lines)
                scope.Db.JournalLines.Add(new JournalLineRow
                {
                    CompanyId = Company, JournalId = id, LineNumber = line.LineNumber, AccountId = line.AccountId, Debit = line.Debit,
                    Credit = line.Credit,
                });
            AddCancellation(scope.Db, Guid.NewGuid(), invoice, cancelledVersion ?? finalizedVersion);
            await scope.Db.SaveChangesAsync();
            return id;
        }

        private void AddCancellation(AccountingDbContext db, Guid sourceDocument, Guid invoice, long finalizedVersion) =>
            db.SourceInvoiceCancellations.Add(new AccountingSourceInvoiceCancellationRow
            {
                CompanyId = Company, CancellationId = Guid.NewGuid(), DocumentKind = AccountingSourceDocumentKindsV1.SalesInvoice,
                SourceDocumentId = sourceDocument, InvoiceId = invoice, FinalizedVersion = finalizedVersion, CancelledBy = Guid.NewGuid(),
                CancelledAtUtc = Now, Reason = "SENTETIK iptal", RequestHash = new string('B', 64), CorrelationId = "SENTETIK",
                RecordedAtUtc = Now,
            });
    }
}
