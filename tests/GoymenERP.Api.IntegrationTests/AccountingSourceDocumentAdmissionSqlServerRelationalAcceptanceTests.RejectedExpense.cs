using GoymenERP.Api.AccountingRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Accounting.Domain;
using GoymenERP.Modules.Accounting.Domain.Journals;
using GoymenERP.Modules.Accounting.Domain.Posting;
using GoymenERP.Modules.Accounting.Infrastructure;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using GoymenERP.Modules.Work.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>FNS-D249: a claim payment is rejected and its cash is still with the employee. Every value is SENTETIK.</summary>
public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    private static readonly Guid RejectingPerson = Guid.Parse("a7800000-0000-4000-8000-0000000000d4");
    private static readonly Guid GeneralManagerPerson = Guid.Parse("a7800000-0000-4000-8000-0000000000d5");

    /// <summary>
    /// The 1,200 claim payment (1,000 expense, 200 VAT) must be posted before its rejection makes a draft. The receivable voucher then closes
    /// both to zero, leaves the cash as it was, names the employee, is made once and is not approved by the person who rejected the payment.
    /// </summary>
    [SqlServerFact]
    public async Task A_rejected_claim_payment_whose_cash_is_still_out_waits_for_its_expense_voucher_and_then_closes_it_once()
    {
        await using var run = await Run.StartAsync(withMapping: true);
        await OpenVoucherPeriod(run);
        await ActivateClaimMappingAsync(run, receivable: true);
        await DeliverClaimAsync(run, AccountingEmployeeExpenseInboxV1.ClaimPaymentRecorded, "1200", department: true);
        var payment = await run.ScalarAsync<Guid>("SELECT SourceDocumentId FROM accounting.SourceDocumentAdmissions");
        var drafted = await SplitClaimAsync(run, payment, VoucherSplitter, "rejected", ("20", "200"));
        var original = drafted.Resource!.VoucherDraftId!.Value;

        await DeliverRejectedClaimAsync(run, "1200");
        var held = Assert.Single(await Waiting(run, CompanyA));
        Assert.Equal((AccountingSourceDocumentKindsV1.RejectedExpenseReceivable, AccountingSourceDocumentAdmissionReasonsV1.RejectedExpenseOriginalPending),
            (held.DocumentKind, held.ReasonCode));

        await ApproveVoucher(run, original, _ => Task.CompletedTask);
        // Two standing vouchers of one payment: neither is chosen, the document waits with its reason until one is left.
        await CopyPostedVoucherAsync(run, original);
        await DeliverRejectedClaimAsync(run, "1200");
        Assert.Equal(AccountingSourceDocumentAdmissionReasonsV1.RejectedExpenseOriginalPending, Assert.Single(await Waiting(run, CompanyA)).ReasonCode);
        // One of the two is reversed, so the other is the only standing one and is closed.
        var reversal = "INSERT INTO accounting.JournalReversalProposals (Id, CompanyId, SourceJournalId, PeriodId, TransactionDate, AccountingDate, Reason, "
            + "ProposedByUserId, ProposedAtUtc, Status, Version, ReversalJournalId, DecidedByUserId, DecidedAtUtc) SELECT NEWID(), CompanyId, Id, PeriodId, '2026-11-10', "
            + $"'2026-11-10', N'SENTETIK reversal', '{RejectingPerson}', SYSDATETIMEOFFSET(), 2, 2, Id, '{VoucherSplitter}', SYSDATETIMEOFFSET() "
            + $"FROM accounting.Journals WHERE Id = '{CopiedVoucher}'";
        await run.ExecuteAsync(reversal);
        await DeliverRejectedClaimAsync(run, "1200");
        Assert.Empty(await Waiting(run, CompanyA));
        await run.ExecuteAsync("DELETE FROM accounting.JournalReversalProposals; "
            + $"DELETE FROM accounting.SourceDocumentVoucherDrafts WHERE Id = '{CopiedVoucher}'; DELETE FROM accounting.Journals WHERE Id = '{CopiedVoucher}'");
        for (var attempt = 0; attempt < 2; attempt++) await DeliverRejectedClaimAsync(run, "1200");

        Assert.Empty(await Waiting(run, CompanyA));
        var id = await run.ScalarAsync<Guid>("SELECT Id FROM accounting.SourceDocumentVoucherDrafts WHERE DocumentKind = N'rejected-expense-receivable' "
            + $"AND EmployeeId = '{Employee}' AND PartyId IS NULL AND SourceActorId = '{RejectingPerson}' AND FunctionalPayable = 1200 AND FunctionalVat = 0");
        await using (var owner = new VoucherApprovalScope(run))
        {
            owner.User.Actor = RejectingPerson;
            Assert.Equal("source_voucher_approval_refused", (await owner.Service.ApproveAsync(id, 1, Key("rejected-own"))).Code);
        }

        // The expense voucher is being reversed: its expense would be taken back twice, so the approval stops and books nothing.
        var proposal = $"INSERT INTO accounting.JournalReversalProposals (Id, CompanyId, SourceJournalId, PeriodId, TransactionDate, AccountingDate, "
            + "Reason, ProposedByUserId, ProposedAtUtc, Status, Version) SELECT NEWID(), CompanyId, Id, PeriodId, '2026-11-10', '2026-11-10', "
            + $"N'SENTETIK reversal', '{RejectingPerson}', SYSDATETIMEOFFSET(), 1, 1 FROM accounting.Journals WHERE Id = '{original}'";
        await run.ExecuteAsync(proposal);
        await using (var owner = new VoucherApprovalScope(run))
        {
            var refused = await owner.Service.ApproveAsync(id, 1, Key("rejected-reversing"));
            Assert.Equal((AccountingApiStatus.Unprocessable, "source_voucher_original_not_standing"), (refused.Status, refused.Code));
        }

        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals"));
        // The reversal is declined by another person, so the expense voucher stands again.
        await run.ExecuteAsync($"UPDATE accounting.JournalReversalProposals SET Status = 3, DecidedByUserId = '{VoucherSplitter}', "
            + "DecidedAtUtc = SYSDATETIMEOFFSET(), DecisionReason = N'SENTETIK', Version = 2");
        await ApproveVoucher(run, id, _ => Task.CompletedTask);
        Assert.Equal((2, 6), (await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals"), await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.JournalLines")));
        Assert.Equal((0m, 0m, -1200m, 1200m), (await Balance(Expense770), await Balance(VatInput191), await Balance(Export601), await Balance(Payable320)));
        Assert.Equal(new Counts(0, 0, 0, 0), await run.CountsAsync(CompanyB));

        Task<decimal> Balance(Guid account) => run.ScalarAsync<decimal>($"SELECT CAST(SUM(Debit - Credit) AS decimal(18, 2)) FROM accounting.JournalLines WHERE AccountId = '{account}'");
    }

    /// <summary>The same posted voucher and journal under another document, as a second version of the payment would leave them.</summary>
    private static async Task CopyPostedVoucherAsync(Run run, Guid voucher)
    {
        foreach (var (table, own) in new[] { ("Journals", "N'Id', N'SourceId'"), ("SourceDocumentVoucherDrafts", "N'Id', N'SourceDocumentId', N'JournalId'") })
        {
            var columns = await run.ScalarAsync<string>("SELECT STRING_AGG(CAST(QUOTENAME(name) AS nvarchar(max)), ',') FROM sys.columns "
                + $"WHERE object_id = OBJECT_ID(N'accounting.{table}') AND name NOT IN ({own}) AND TYPE_NAME(system_type_id) <> N'timestamp'");
            var names = own.Replace("N'", "[", StringComparison.Ordinal).Replace("'", "]", StringComparison.Ordinal);
            var copies = string.Join(", ", Enumerable.Repeat($"'{CopiedVoucher}'", own.Split(',').Length));
            await run.ExecuteAsync($"INSERT INTO accounting.{table} ({names}, {columns}) SELECT {copies}, {columns} FROM accounting.{table} WHERE [Id] = '{voucher}'");
        }
    }

    private static readonly Guid CopiedVoucher = Guid.Parse("a7800000-0000-4000-8000-0000000000d9");

    /// <summary>
    /// One expense is undone once: either the receivable closes it or its journal is reversed. Both start together and take one lock; the
    /// first wins and the other sees it.
    /// </summary>
    [SqlServerFact]
    public async Task A_reversal_and_a_receivable_of_one_claim_payment_that_start_together_never_both_stand()
    {
        await using var run = await Run.StartAsync(withMapping: true);
        await OpenVoucherPeriod(run);
        await ActivateClaimMappingAsync(run, receivable: true);
        await DeliverClaimAsync(run, AccountingEmployeeExpenseInboxV1.ClaimPaymentRecorded, "800", department: true);
        var payment = await run.ScalarAsync<Guid>("SELECT SourceDocumentId FROM accounting.SourceDocumentAdmissions");
        var original = (await SplitClaimAsync(run, payment, VoucherSplitter, "race")).Resource!.VoucherDraftId!.Value;
        await ApproveVoucher(run, original, _ => Task.CompletedTask);
        var target = await OpenReversalTarget(run);
        await using (var scope = run.Factory.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
            var guard = scope.ServiceProvider.GetRequiredService<IAccountingRejectedExpenseReceivableGuardV1>();
            await Assert.ThrowsAsync<InvalidOperationException>(() => guard.IsClosedByReceivableAsync(CompanyA, original));
            Assert.Equal(AccountingStoreCodes.CompanyContextMismatch, (await Assert.ThrowsAsync<AccountingStoreException>(() => guard.IsClosedByReceivableAsync(CompanyB, original))).Code);
        }

        // The reversal is first: it holds the lock while the event arrives, so no draft is made and the document waits.
        var asked = new TaskCompletionSource(); var release = new TaskCompletionSource();
        var first = ProposeAsync(async () => { asked.SetResult(); await release.Task; });
        await asked.Task;
        var delivery = DeliverRejectedClaimAsync(run, "800");
        Assert.NotSame(delivery, await Task.WhenAny(delivery, Task.Delay(TimeSpan.FromSeconds(3))));
        release.SetResult();
        Assert.True(await first); await delivery;
        Assert.Equal((1, 0), await Standing());
        Assert.Equal(AccountingSourceDocumentAdmissionReasonsV1.RejectedExpenseOriginalPending, Assert.Single(await Waiting(run, CompanyA)).ReasonCode);

        for (var round = 0; round < 3; round++)
        {
            await run.ExecuteAsync("DELETE FROM accounting.JournalReversalProposals; DELETE FROM accounting.SourceDocumentVoucherDraftLines WHERE DraftId IN (SELECT Id "
                + "FROM accounting.SourceDocumentVoucherDrafts WHERE DocumentKind = N'rejected-expense-receivable'); DELETE FROM accounting.SourceDocumentVoucherDrafts "
                + "WHERE DocumentKind = N'rejected-expense-receivable'; DELETE FROM accounting.SourceDocumentAdmissions WHERE DocumentKind = N'rejected-expense-receivable'");
            var reversal = Task.Run(() => ProposeAsync(() => Task.CompletedTask));
            await Task.WhenAll(reversal, Task.Run(() => DeliverRejectedClaimAsync(run, "800")));
            Assert.Equal(await reversal ? (1, 0) : (0, 1), await Standing());
        }

        // A posted receivable closes the expense as well; once it is reversed itself, the expense voucher may be reversed.
        await run.ExecuteAsync("DELETE FROM accounting.JournalReversalProposals");
        if (await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.SourceDocumentVoucherDrafts WHERE DocumentKind = N'rejected-expense-receivable'") == 0)
            await DeliverRejectedClaimAsync(run, "800");
        var receivable = await run.ScalarAsync<Guid>("SELECT Id FROM accounting.SourceDocumentVoucherDrafts WHERE DocumentKind = N'rejected-expense-receivable'");
        Assert.False(await ProposeAsync(() => Task.CompletedTask));
        await ApproveVoucher(run, receivable, _ => Task.CompletedTask);
        Assert.False(await ProposeAsync(() => Task.CompletedTask));
        Assert.True(await ProposeAsync(() => Task.CompletedTask, receivable));

        async Task<(int Reversals, int Receivables)> Standing() => (await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.JournalReversalProposals"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.SourceDocumentVoucherDrafts WHERE DocumentKind = N'rejected-expense-receivable'"));

        // The real command; its last authority check runs after the question and before the save.
        Task<bool> ProposeAsync(Func<Task> afterAnswer, Guid? journal = null) => TryProposeReversalAsync(run, journal ?? original, target, afterAnswer);
    }

    /// <summary>
    /// The real approval asks again: an open proposal from before the commands asked never becomes a journal beside a receivable, also when both
    /// approvals start together. While it is open neither side books anything; once it is closed the receivable goes on, and stays the only one.
    /// </summary>
    [SqlServerFact]
    public async Task The_approval_of_a_reversal_asks_again_and_never_stands_beside_a_receivable_of_the_same_expense()
    {
        await using var run = await Run.StartAsync(withMapping: true);
        await OpenVoucherPeriod(run);
        await ActivateClaimMappingAsync(run, receivable: true);
        await DeliverClaimAsync(run, AccountingEmployeeExpenseInboxV1.ClaimPaymentRecorded, "800", department: true);
        var payment = await run.ScalarAsync<Guid>("SELECT SourceDocumentId FROM accounting.SourceDocumentAdmissions");
        var original = (await SplitClaimAsync(run, payment, VoucherSplitter, "approval-race")).Resource!.VoucherDraftId!.Value;
        await ApproveVoucher(run, original, _ => Task.CompletedTask);
        var target = await OpenReversalTarget(run);
        await DeliverRejectedClaimAsync(run, "800");
        var receivable = await run.ScalarAsync<Guid>("SELECT Id FROM accounting.SourceDocumentVoucherDrafts WHERE DocumentKind = N'rejected-expense-receivable'");

        // An older proposal, as one written before the commands asked.
        var older = Guid.NewGuid();
        await run.ExecuteAsync("INSERT INTO accounting.JournalReversalProposals (Id, CompanyId, SourceJournalId, PeriodId, TransactionDate, AccountingDate, "
            + $"Reason, ProposedByUserId, ProposedAtUtc, Status, Version) SELECT '{older:D}', CompanyId, Id, '{target:D}', '2026-12-02', '2026-12-03', "
            + $"N'SENTETIK reversal', '{RejectingPerson:D}', SYSDATETIMEOFFSET(), 1, 1 FROM accounting.Journals WHERE Id = '{original:D}'");
        var refused = await Assert.ThrowsAsync<AccountingStoreException>(() => ApproveSourceReversal(run, older, ReversalChecker));
        Assert.Equal(AccountingJournalReversalStoreCodesV1.ClosedByReceivable, refused.Code);
        Assert.Equal(0, await Reversals());
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.JournalReversalProposals WHERE Status = 1 AND ReversalJournalId IS NULL"));

        // Both approvals start together: each sees the other and names it, and nothing is booked.
        var answers = await Task.WhenAll(
            Record.ExceptionAsync(() => Task.Run(() => ApproveSourceReversal(run, older, ReversalChecker))),
            Record.ExceptionAsync(() => Task.Run(() => ApproveVoucher(run, receivable, _ => Task.CompletedTask))));
        Assert.Equal([AccountingJournalReversalStoreCodesV1.ClosedByReceivable, AccountingRejectedExpenseReceivableV1.OriginalNotStanding],
            answers.Select(answer => Assert.IsType<AccountingStoreException>(answer).Code));
        Assert.Equal((0, 0), (await Reversals(), await Posted()));

        // A manager approved the reversal and it waits for the General Manager (FNS-D238): it is still open, so the receivable books nothing,
        // and the General Manager's approval asks the same question.
        await run.ExecuteAsync($"UPDATE accounting.JournalReversalProposals SET Status = 4, Version = 2 WHERE Id = '{older:D}'; "
            + "INSERT INTO accounting.JournalReversalGeneralManagerSteps (CompanyId, ProposalId, ManagerApprovedBy, ManagerApprovedAtUtc, LimitTl, "
            + "LimitVersion, JournalIsTurkishLira, TotalDebit, Status) SELECT CompanyId, Id, "
            + $"'{ReversalChecker:D}', SYSDATETIMEOFFSET(), NULL, 0, 1, 800, 1 FROM accounting.JournalReversalProposals WHERE Id = '{older:D}'");
        Assert.Equal(AccountingRejectedExpenseReceivableV1.OriginalNotStanding, (await Assert.ThrowsAsync<AccountingStoreException>(
            () => ApproveVoucher(run, receivable, _ => Task.CompletedTask))).Code);
        Assert.Equal(AccountingJournalReversalStoreCodesV1.ClosedByReceivable, (await Assert.ThrowsAsync<AccountingStoreException>(() => LedgerAsync(run,
            posting => posting.ApproveAsGeneralManagerAsync(older, 2, GeneralManagerPerson, _ => Task.CompletedTask, LedgerMetadata(GeneralManagerPerson))))).Code);
        Assert.Equal((0, 0), (await Reversals(), await Posted()));
        await run.ExecuteAsync("DELETE FROM accounting.JournalReversalGeneralManagerSteps");

        await run.ExecuteAsync("UPDATE accounting.JournalReversalProposals SET Status = 3, Version = 3, DecidedByUserId = "
            + $"'{ReversalChecker:D}', DecidedAtUtc = SYSDATETIMEOFFSET(), DecisionReason = N'SENTETIK' WHERE Id = '{older:D}'");
        await ApproveVoucher(run, receivable, _ => Task.CompletedTask);
        Assert.False(await TryProposeReversalAsync(run, original, target, () => Task.CompletedTask));
        Assert.Equal((0, 1), (await Reversals(), await Posted()));

        Task<int> Posted() => run.ScalarAsync<int>($"SELECT COUNT(*) FROM accounting.Journals WHERE Id = '{receivable:D}'");
        Task<int> Reversals() => run.ScalarAsync<int>($"SELECT COUNT(*) FROM accounting.Journals WHERE LinkedJournalId = '{original:D}'");
    }

    /// <summary>
    /// A person books a single expense payment of 1,200 as a normal draft. While it is a draft its rejection waits and changes nothing; the
    /// approval and a rejection that start together never make a wrong or second voucher; afterwards the receivable closes the posted lines
    /// once, a repeated rejection adds nothing, and the reversal of the expense journal is refused.
    /// </summary>
    [SqlServerFact]
    public async Task A_rejected_single_payment_waits_for_its_normal_draft_and_then_closes_it_once()
    {
        await using var run = await Run.StartAsync(withMapping: true);
        await OpenVoucherPeriod(run);
        await ActivateClaimMappingAsync(run, receivable: true);
        var target = await OpenReversalTarget(run);
        var period = await run.ScalarAsync<Guid>("SELECT Id FROM accounting.Periods WHERE StartsOn = '2026-11-01'");
        await DeliverRejectedPaymentAsync(run, "1200");
        Assert.Equal(AccountingSourceDocumentAdmissionReasonsV1.RejectedExpenseOriginalPending, Assert.Single(await Waiting(run, CompanyA)).ReasonCode);

        await SeedExpensePaymentSourceAsync(run);
        var original = await PrepareExpensePaymentDraftAsync(run, 1200m);
        await DeliverRejectedPaymentAsync(run, "1200");
        Assert.Equal(AccountingSourceDocumentAdmissionReasonsV1.RejectedExpenseOriginalPending, Assert.Single(await Waiting(run, CompanyA)).ReasonCode);
        Assert.Equal((1, 0, 0), (await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.NormalJournalDrafts WHERE Status = 1"), await Receivables(), await Journals()));

        await Task.WhenAll(
            Task.Run(() => LedgerAsync(run, posting => posting.ApproveAndPostNormalDraftAsync(original, 1, period, VoucherChecker, _ => Task.CompletedTask, LedgerMetadata(VoucherChecker)))),
            Task.Run(() => Record.ExceptionAsync(() => DeliverRejectedPaymentAsync(run, "1200"))));
        Assert.Equal(1, await Journals());
        for (var attempt = 0; attempt < 2; attempt++) await DeliverRejectedPaymentAsync(run, "1200");
        Assert.Empty(await Waiting(run, CompanyA));
        Assert.Equal(1, await Receivables());

        Assert.False(await TryProposeReversalAsync(run, original, target, () => Task.CompletedTask));
        await ApproveVoucher(run, await run.ScalarAsync<Guid>("SELECT Id FROM accounting.SourceDocumentVoucherDrafts WHERE DocumentKind = N'rejected-expense-receivable'"), _ => Task.CompletedTask);
        Assert.False(await TryProposeReversalAsync(run, original, target, () => Task.CompletedTask));
        Assert.Equal((2, 0m, -1200m, 1200m), (await Journals(), await Balance(Expense770), await Balance(Export601), await Balance(Payable320)));

        Task<int> Journals() => run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals");
        Task<int> Receivables() => run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.SourceDocumentVoucherDrafts WHERE DocumentKind = N'rejected-expense-receivable'");
        Task<decimal> Balance(Guid account) => run.ScalarAsync<decimal>($"SELECT CAST(SUM(Debit - Credit) AS decimal(18, 2)) FROM accounting.JournalLines WHERE AccountId = '{account}'");
    }

    /// <summary>The reversal of the person's voucher is first: nothing is left to close, so the rejection waits and opens no receivable.</summary>
    [SqlServerFact]
    public async Task A_rejected_single_payment_whose_journal_is_being_reversed_opens_no_receivable()
    {
        await using var run = await Run.StartAsync(withMapping: true);
        await OpenVoucherPeriod(run);
        await ActivateClaimMappingAsync(run, receivable: true);
        var target = await OpenReversalTarget(run);
        var period = await run.ScalarAsync<Guid>("SELECT Id FROM accounting.Periods WHERE StartsOn = '2026-11-01'");
        await SeedExpensePaymentSourceAsync(run);
        var original = await PrepareExpensePaymentDraftAsync(run, 1200m);
        await LedgerAsync(run, posting => posting.ApproveAndPostNormalDraftAsync(original, 1, period, VoucherChecker, _ => Task.CompletedTask, LedgerMetadata(VoucherChecker)));

        var asked = new TaskCompletionSource(); var release = new TaskCompletionSource();
        var reversal = TryProposeReversalAsync(run, original, target, async () => { asked.SetResult(); await release.Task; });
        await asked.Task;
        var delivery = DeliverRejectedPaymentAsync(run, "1200");
        Assert.NotSame(delivery, await Task.WhenAny(delivery, Task.Delay(TimeSpan.FromSeconds(3))));
        release.SetResult();
        Assert.True(await reversal); await delivery;

        Assert.Equal(AccountingSourceDocumentAdmissionReasonsV1.RejectedExpenseOriginalPending, Assert.Single(await Waiting(run, CompanyA)).ReasonCode);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.SourceDocumentVoucherDrafts"));
    }

    /// <summary>
    /// The TL amount is known, so the first delivery makes the draft; its answer is lost after the commit. The same event and the same
    /// rejection under another event id leave one draft with one amount.
    /// </summary>
    [SqlServerFact]
    public async Task A_rejected_single_payment_whose_answer_is_lost_after_its_draft_is_made_keeps_one_draft_and_one_amount()
    {
        await using var run = await Run.StartAsync(withMapping: true);
        await OpenVoucherPeriod(run);
        await ActivateClaimMappingAsync(run, receivable: true);
        var period = await run.ScalarAsync<Guid>("SELECT Id FROM accounting.Periods WHERE StartsOn = '2026-11-01'");
        await SeedExpensePaymentSourceAsync(run);
        var original = await PrepareExpensePaymentDraftAsync(run, 1200m);
        await LedgerAsync(run, posting => posting.ApproveAndPostNormalDraftAsync(original, 1, period, VoucherChecker, _ => Task.CompletedTask, LedgerMetadata(VoucherChecker)));

        var id = Guid.NewGuid();
        await Assert.ThrowsAsync<TimeoutException>(() => DeliverRejectedPaymentAsync(run, "1200", id, loseAnswer: true));
        Assert.Equal((1200m, 1200m), await RejectedAmountsAsync(run));
        await DeliverRejectedPaymentAsync(run, "1200", id);
        await DeliverRejectedPaymentAsync(run, "1200");

        Assert.Equal((1200m, 1200m), await RejectedAmountsAsync(run));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.SourceDocumentVoucherDrafts"));
        Assert.Empty(await Waiting(run, CompanyA));
    }

    /// <summary>The booked total of every rejected-expense draft, and its debit lines.</summary>
    private static async Task<(decimal Payable, decimal Debit)> RejectedAmountsAsync(Run run) => (
        await run.ScalarAsync<decimal>("SELECT SUM(FunctionalPayable) FROM accounting.SourceDocumentVoucherDrafts WHERE DocumentKind = N'rejected-expense-receivable'"),
        await run.ScalarAsync<decimal>("SELECT SUM(l.Amount) FROM accounting.SourceDocumentVoucherDraftLines l JOIN accounting.SourceDocumentVoucherDrafts d "
            + "ON d.Id = l.DraftId WHERE d.DocumentKind = N'rejected-expense-receivable' AND l.Side = 1"));

    private static readonly Guid SinglePayment = Guid.Parse("a7800000-0000-4000-8000-0000000000da");

    /// <summary>Finance's recorded payment as the source list keeps it.</summary>
    private static async Task SeedExpensePaymentSourceAsync(Run run)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
        var db = scope.ServiceProvider.GetRequiredService<AccountingDbContext>();
        db.FinanceJournalSources.Add(new()
        {
            Id = Guid.NewGuid(), CompanyId = CompanyA, SourceId = SinglePayment, SourceKind = NormalJournalSourceKindsV1.RecordedExpensePayment, SourceVersion = "3",
            CurrencyId = SettingsCurrencyIdentitiesV1.TurkishLira, AmountText = "1200", OwnerProfileId = "SENTETIK", OwnerProfileVersion = "1", OccurredOn = new(2026, 11, 8),
            RecordedAtUtc = LedgerAt, ReceivedAtUtc = LedgerAt, SourceHash = new string('A', 64), SourceJson = "{}",
        });
        await db.SaveChangesAsync();
    }

    /// <summary>The draft a person prepares with an approved package's rule; its keys are longer than a voucher line's.</summary>
    private static async Task<Guid> PrepareExpensePaymentDraftAsync(Run run, decimal amount)
    {
        const string expense = "SENTETIK.expense-payment.expense-account", cash = "SENTETIK.expense-payment.treasury-account", purpose = "finance.expense-payment";
        await using var scope = run.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
        var day = new DateOnly(2026, 11, 8);
        var accounts = (await scope.ServiceProvider.GetRequiredService<IFinanceNormalJournalAccountReaderV1>().ReadAsync(CompanyA, day,
            [new("cash", PostingSide.Credit, "treasury", "cash", MovementCash)], default))!;
        var rule = new NormalJournalPostingRuleV1(accounts.Mirror, purpose, "SENTETIK/1", VoucherSplitter, LedgerAt,
            [new(expense, PostingSide.Debit, new(CompanyA, Expense770)), new(cash, PostingSide.Credit, new(CompanyA, Export601))]);
        var id = Guid.NewGuid();
        var request = new PostingRequest("accounting.public-normal-journal.v1", id.ToString("D"), id, new(CompanyA, SinglePayment, purpose), rule.Version,
            SettingsCurrencyIdentitiesV1.TurkishLira, new(day, day, null, LedgerAt), [.. rule.Mappings.Select(line => new ProposedLine(line.MappingKey, line.Account, line.Side, amount))]);
        var draft = NormalJournalDraftV1.Prepare(JournalKind.Original, request, 1, VoucherSplitter, rule.Mirror, rule).Draft!;
        await LedgerAsync(run, posting => posting.CreateNormalDraftAsync(draft, _ => Task.CompletedTask, LedgerMetadata(VoucherSplitter)));
        return id;
    }

    private static Task DeliverRejectedPaymentAsync(Run run, string amount, Guid? eventId = null, bool loseAnswer = false)
    {
        var id = eventId ?? Guid.NewGuid();
        return WithAdmissionAsync(run, loseAnswer, (admission, company) => new AccountingEmployeeExpenseInboxConsumerV1(admission, company).HandleAsync(
            new(AccountingFinancePartyMovementEventV1.SourceName, id, CompanyA, AccountingEmployeeExpenseInboxV1.ExpensePaymentRejectedToReceivable, 1, $$"""
                {"eventId":"{{id}}","companyId":"{{CompanyA}}","paymentId":"{{SinglePayment}}","paymentVersion":"4",
                "payee":{"kind":"Employee","employeeId":"{{Employee}}","partyId":null,"partyAccountId":null},"receivableAdvanceId":"{{AdvanceMovement}}",
                "currencyId":"9e60dcf0-f4bd-5bca-b464-f9a2db98e31a","amount":"{{amount}}","tlEquivalent":{"state":"NotApplicable","amount":"{{amount}}"},
                "rejectedOn":"2026-11-10","rejectedBy":"{{RejectingPerson}}","reason":"SENTETIK ret","originalTreasury":{"sourceKind":"Cash","accountId":"{{MovementCash}}"},
                "expenseItemId":null}
                """, DateTimeOffset.UnixEpoch, "SENTETIK-single", null), CancellationToken.None));
    }

    private static async Task<bool> TryProposeReversalAsync(Run run, Guid journal, Guid period, Func<Task> afterAnswer)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope();
        var proposal = new AccountingJournalReversalProposalV1(Guid.NewGuid(), CompanyA, journal, null, period, new(2026, 12, 2), new(2026, 12, 3), null,
            "SENTETIK reversal", RejectingPerson, DateTimeOffset.UtcNow, AccountingJournalReversalProposalStatusV1.Pending, null, null, null, 1);
        try
        {
            await ReversalPosting(scope.ServiceProvider).CreateAsync(proposal, async _ => await afterAnswer(),
                LedgerMetadata(RejectingPerson) with { PermissionCode = AccountingJournalReversalPermissionNamesV1.Propose });
            return true;
        }
        catch (AccountingStoreException exception) when (exception.Code == AccountingJournalReversalStoreCodesV1.ClosedByReceivable) { return false; }
    }

    /// <summary>Another amount than the posted one is never shared out, and a missing account row is named as such.</summary>
    [SqlServerFact]
    public async Task A_rejected_claim_payment_with_another_amount_or_without_its_account_row_makes_no_draft()
    {
        await using var run = await Run.StartAsync(withMapping: true);
        await OpenVoucherPeriod(run);
        await ActivateClaimMappingAsync(run);
        await DeliverClaimAsync(run, AccountingEmployeeExpenseInboxV1.ClaimPaymentRecorded, "800", department: true);
        var payment = await run.ScalarAsync<Guid>("SELECT SourceDocumentId FROM accounting.SourceDocumentAdmissions");
        await ApproveVoucher(run, (await SplitClaimAsync(run, payment, VoucherSplitter, "amount")).Resource!.VoucherDraftId!.Value, _ => Task.CompletedTask);

        await DeliverRejectedClaimAsync(run, "800");
        Assert.Equal(AccountingSourceDocumentAdmissionReasonsV1.MappingPending, Assert.Single(await Waiting(run, CompanyA)).ReasonCode);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.SourceDocumentVoucherDrafts"));

        await using var other = await Run.StartAsync(withMapping: true);
        await OpenVoucherPeriod(other);
        await ActivateClaimMappingAsync(other, receivable: true);
        await DeliverClaimAsync(other, AccountingEmployeeExpenseInboxV1.ClaimPaymentRecorded, "800", department: true);
        await ApproveVoucher(other, (await SplitClaimAsync(other, payment, VoucherSplitter, "amount")).Resource!.VoucherDraftId!.Value, _ => Task.CompletedTask);
        await DeliverRejectedClaimAsync(other, "799.99");
        Assert.Equal(AccountingSourceDocumentAdmissionReasonsV1.RejectedExpenseOriginalMismatch, Assert.Single(await Waiting(other, CompanyA)).ReasonCode);
    }

    [SqlServerFact]
    public async Task The_rejected_expense_migrations_Down_passes_with_a_posted_claim_and_refuses_while_a_receivable_or_its_mapping_exists()
    {
        await using var run = await Run.StartAsync(withMapping: true);
        await ActivateClaimMappingAsync(run);
        await DeliverClaimAsync(run, AccountingEmployeeExpenseInboxV1.ClaimPaymentRecorded, "800", department: true);
        var guard = Assert.IsType<SqlOperation>(new AddRejectedExpenseReceivable().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);

        await DeliverRejectedClaimAsync(run, "800");
        Assert.Equal(52742, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.SourceDocumentAdmissions WHERE DocumentKind = N'rejected-expense-receivable'"));

        await using var mapped = await Run.StartAsync(withMapping: true);
        await ActivateClaimMappingAsync(mapped, receivable: true);
        Assert.Equal(52742, (await Assert.ThrowsAsync<SqlException>(() => mapped.ExecuteAsync(guard))).Number);
    }

    /// <summary>
    /// The host's own subscription brings the event from Finance's outbox once. An answer lost after the commit fails that delivery only: the
    /// same event, and the same payment under another event id, add nothing.
    /// </summary>
    [SqlServerFact]
    public async Task The_host_delivers_a_rejected_claim_payment_from_the_outbox_once_and_a_lost_answer_makes_no_second_receivable()
    {
        await using var run = await Run.StartAsync(withMapping: true);
        await using (var scope = run.Factory.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
            await scope.ServiceProvider.GetRequiredService<FinanceDbContext>().Database.MigrateAsync();
            await scope.ServiceProvider.GetRequiredService<WorkDbContext>().Database.MigrateAsync();
        }

        await PostClaimAsync(run);
        run.Factory.Services.GetRequiredService<IOptionsMonitor<AccountingInvoiceJournalHostOptions>>().CurrentValue.InboxAdmissionEnabled = true;
        var id = Guid.NewGuid();
        await run.ExecuteAsync("INSERT INTO finance.OutboxMessages (CompanyId, Id, EventType, SchemaVersion, AggregateId, AggregateVersion, PayloadJson, "
            + $"CorrelationId, OccurredAtUtc) VALUES ('{CompanyA}', '{id}', N'{AccountingEmployeeExpenseInboxV1.ClaimPaymentRejectedToReceivable}', 1, "
            + $"'{MovementCash}', 2, N'{RejectedClaimPayload(id, "800")}', N'SENTETIK-rejected-host', SYSDATETIMEOFFSET())");
        var dispatcher = SalesDispatcher(run);

        var round = await dispatcher.RunOnceAsync(default);
        Assert.Equal((1, 0, 0), (round.Delivered, round.Retrying, round.Poisoned));
        Assert.Equal(0, (await dispatcher.RunOnceAsync(default)).Delivered);
        await DeliverRejectedClaimAsync(run, "800");
        Assert.Equal(1, await Receivables(run));

        await using var lost = await Run.StartAsync(withMapping: true);
        await PostClaimAsync(lost);
        await Assert.ThrowsAsync<TimeoutException>(() => DeliverRejectedClaimAsync(lost, "800", id, loseAnswer: true));
        Assert.Equal(1, await Receivables(lost));
        await DeliverRejectedClaimAsync(lost, "800", id);
        await DeliverRejectedClaimAsync(lost, "800");
        Assert.Equal((1, 2), (await Receivables(lost), await lost.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.SourceDocumentAdmissions")));
        Assert.Equal((800m, 800m), await RejectedAmountsAsync(lost));

        static Task<int> Receivables(Run target) =>
            target.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.SourceDocumentVoucherDrafts WHERE DocumentKind = N'rejected-expense-receivable'");

        static async Task PostClaimAsync(Run target)
        {
            await OpenVoucherPeriod(target);
            await ActivateClaimMappingAsync(target, receivable: true);
            await DeliverClaimAsync(target, AccountingEmployeeExpenseInboxV1.ClaimPaymentRecorded, "800", department: true);
            var payment = await target.ScalarAsync<Guid>("SELECT SourceDocumentId FROM accounting.SourceDocumentAdmissions");
            await ApproveVoucher(target, (await SplitClaimAsync(target, payment, VoucherSplitter, "host")).Resource!.VoucherDraftId!.Value, _ => Task.CompletedTask);
        }
    }

    private static Task DeliverRejectedClaimAsync(Run run, string amount, Guid? eventId = null, bool loseAnswer = false)
    {
        var id = eventId ?? Guid.NewGuid();
        return WithAdmissionAsync(run, loseAnswer, (admission, company) => new AccountingEmployeeExpenseInboxConsumerV1(admission, company).HandleAsync(
            new(AccountingFinancePartyMovementEventV1.SourceName, id, CompanyA, AccountingEmployeeExpenseInboxV1.ClaimPaymentRejectedToReceivable, 1,
                RejectedClaimPayload(id, amount), DateTimeOffset.UnixEpoch, "SENTETIK-employee", null), CancellationToken.None));
    }

    private static string RejectedClaimPayload(Guid id, string amount) => $$"""
            {"eventId":"{{id}}","companyId":"{{CompanyA}}","paymentId":"{{MovementCash}}","paymentVersion":"1","claimId":"{{MovementBank}}",
            "employeeId":"{{Employee}}","receivableAdvanceId":"{{AdvanceMovement}}","currencyId":"9e60dcf0-f4bd-5bca-b464-f9a2db98e31a","amount":"{{amount}}",
            "tlEquivalent":{"state":"NotApplicable","amount":"{{amount}}"},"rejectedOn":"2026-11-10","rejectedBy":"{{RejectingPerson}}",
            "reason":"SENTETIK ret","originalTreasury":{"sourceKind":"Cash","accountId":"{{MovementCash}}"},"lines":[{"lineNo":1,"expenseItemId":"{{MovementBank}}",
            "costCenterId":"{{MovementBank}}","spentOn":"2026-11-07","amount":"{{amount}}","receiptDocumentId":null,"departmentId":null,"departmentKind":null}]}
            """;
}
