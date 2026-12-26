using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// FNS-D201 (E-42; FNS-D9, DEC-FIN-015): company credit card — maker-checker card and limit, spends (slip) with document,
/// spender and expense type, the bank's statement and its payment by a linked recorded bank expense payment. SENTETIK /
/// NOT_ENV service evidence; the real-SQL constraints and the migration Down guard are relational.
/// </summary>
public sealed partial class FinanceCompanyCardServiceTests
{
    private static readonly DateOnly SpendDay = new(2026, 12, 3);
    private static readonly DateOnly StatementDay = new(2026, 12, 10);
    private static readonly DateOnly DueDay = new(2026, 12, 20);
    private static readonly DateOnly InvoiceDay = new(2026, 12, 1);

    [Fact]
    public async Task The_card_read_offers_record_candidates_only_to_a_recorder_and_payables_only_with_ledger_amounts()
    {
        // KK-2: the detail read names what the record commands would accept, gated by their permissions.
        await using var run = new Run();
        var card = await run.OpenCardAsync("1000.00");
        var item = await run.SeedPayableAsync("600.00");
        var full = (await run.Recorder.CardAsync(run.RecorderContext, card, CancellationToken.None)).Resource!;
        Assert.Equal(new[] { (run.ExpenseItem, false), (run.StatementItem, true) }.Order(),
            full.ExpenseItems.Select(x => (x.ExpenseItemId, x.IsCardStatementPayment)).Order());
        var offered = Assert.Single(full.PayableItems);
        Assert.Equal((item, "600.00", "1"), (offered.OpenItemId, offered.OutstandingAmount, offered.Version));
        Assert.Empty(full.StatementPayments);
        Assert.False(full.CandidatesTruncated);

        var noAmounts = (await run.RecorderWith(FinanceAction.ReadPartyLedgerAmount).CardAsync(run.RecorderContext, card,
            CancellationToken.None)).Resource!;
        Assert.Empty(noAmounts.PayableItems);
        Assert.Equal(2, noAmounts.ExpenseItems.Count);
        var reader = (await run.RecorderWith(FinanceAction.RecordCompanyCard).CardAsync(run.RecorderContext, card,
            CancellationToken.None)).Resource!;
        Assert.Equal((0, 0, 0), (reader.ExpenseItems.Count, reader.PayableItems.Count, reader.StatementPayments.Count));
        var workspace = (await run.Recorder.WorkspaceAsync(run.RecorderContext, CancellationToken.None)).Resource!;
        Assert.Equal([run.PaymentAccount], workspace.PaymentAccounts.Select(x => x.BankAccountId));
        Assert.Equal([run.Lira], workspace.Currencies.Select(x => x.CurrencyId));
    }

    [Fact]
    public async Task Spends_join_a_statement_whose_linked_bank_payment_brings_the_usage_down_without_a_second_movement()
    {
        await using var run = new Run();
        var card = await run.OpenCardAsync("1000.00");
        var first = await run.Recorder.RecordSpendAsync(run.RecorderContext, new("spend-1"), run.Spend(card, "300.00"), default);
        var second = await run.Recorder.RecordSpendAsync(run.RecorderContext, new("spend-2"), run.Spend(card, "200.00"), default);
        Assert.Equal(("500.00", "500.00"), (second.Card!.UsedAmount, second.Card.RemainingAmount));
        run.Db.ChangeTracker.Clear();
        Assert.Empty(await run.Db.MoneyEvents.ToArrayAsync());
        Assert.Empty(await run.Db.OutgoingMoneyEvents.ToArrayAsync());

        var statement = await run.Recorder.CreateStatementAsync(run.RecorderContext, new("statement"), run.Statement(card), default);
        Assert.Equal(("500.00", "0", "500.00", false), (statement.Statement!.TotalAmount, statement.Statement.PaidAmount,
            statement.Statement.OpenAmount, statement.Statement.IsPaid));
        var cancelOnStatement = await run.Recorder.CancelSpendAsync(run.RecorderContext, new("cancel"), first.Spend!.Id,
            new("2", "SENTETIK"), default);
        Assert.Equal((CommandOutcome.ValidationFailed, FinanceCompanyCardCodesV1.SpendOnStatement), (cancelOnStatement.Outcome, cancelOnStatement.Code));

        var payment = await run.SeedExpensePaymentAsync("500.00");
        var paid = await run.Recorder.PayStatementAsync(run.RecorderContext, new("pay"), new(statement.Statement.Id, "1", payment), default);

        Assert.Equal(CommandOutcome.Succeeded, paid.Outcome);
        Assert.Equal(("500.00", "0.00", true), (paid.Statement!.PaidAmount, paid.Statement.OpenAmount, paid.Statement.IsPaid));
        Assert.Equal(("0.00", "1000.00"), (paid.Card!.UsedAmount, paid.Card.RemainingAmount));
        run.Db.ChangeTracker.Clear();
        Assert.Single(await run.Db.ExpensePayments.ToArrayAsync());
        Assert.Empty(await run.Db.OutgoingMoneyEvents.ToArrayAsync());
        var replay = await run.Recorder.PayStatementAsync(run.RecorderContext, new("pay"), new(statement.Statement.Id, "1", payment), default);
        Assert.True(replay.Replayed);
        var twice = await run.Recorder.PayStatementAsync(run.RecorderContext, new("pay-twice"), new(statement.Statement.Id, "2", payment), default);
        Assert.Equal((CommandOutcome.ValidationFailed, FinanceCompanyCardCodesV1.PaymentAlreadyLinked), (twice.Outcome, twice.Code));
    }

    [Fact]
    public async Task AG080_a_card_closes_at_most_the_invoice_payable_less_its_pending_supplier_return()
    {
        await using var run = new Run();
        var card = await run.OpenCardAsync("200000.00");
        var item = await run.SeedPayableAsync("100000.00");
        var seeded = await run.Db.OpenItems.AsNoTracking().SingleAsync(x => x.Id == item);
        var recorder = run.RecorderWithReturns(new CardReturns(seeded.SourceId, seeded.CurrencyId, "60000.00"));

        var over = await recorder.RecordPayableSpendAsync(run.RecorderContext, new("ag080-over"), run.PayableSpend(card, item, "40000.01"), default);
        Assert.Equal((CommandOutcome.ValidationFailed, FinanceSupplierReturnPaymentCap.ExceedsCode), (over.Outcome, over.Code));
        run.Db.ChangeTracker.Clear();
        Assert.Empty(await run.Db.CompanyCardSpends.ToArrayAsync());
        var within = await recorder.RecordPayableSpendAsync(run.RecorderContext, new("ag080-within"), run.PayableSpend(card, item, "40000.00"), default);
        Assert.Equal(CommandOutcome.Succeeded, within.Outcome);
    }

    private sealed class CardReturns(Guid invoice, Guid currency, string amount) : IFinanceSupplierReturnPendingPortV1
    {
        public Task<FinanceSupplierReturnPendingResultV1> ReadAsync(Guid companyId, IReadOnlyCollection<Guid> invoiceIds,
            CancellationToken cancellationToken) =>
            Task.FromResult(new FinanceSupplierReturnPendingResultV1(true, invoiceIds.Select(id =>
                new FinanceSupplierReturnPendingV1(id, currency, id == invoice ? amount : "0", "1")).ToArray()));
    }

    [Fact]
    public async Task A_supplier_invoice_paid_by_card_closes_the_payable_becomes_card_debt_and_a_cancellation_returns_it()
    {
        await using var run = new Run();
        var card = await run.OpenCardAsync("1000.00");
        var item = await run.SeedPayableAsync("600.00");

        var partial = await run.Recorder.RecordPayableSpendAsync(run.RecorderContext, new("pay-1"), run.PayableSpend(card, item, "200.00"), default);
        Assert.Equal(CommandOutcome.Succeeded, partial.Outcome);
        Assert.Equal((item, (Guid?)null, "200.00"), (partial.Spend!.PayableOpenItemId!.Value, partial.Spend.ExpenseItemId, partial.Card!.UsedAmount));
        run.Db.ChangeTracker.Clear();
        var open = await run.Db.OpenItems.SingleAsync(x => x.Id == item);
        Assert.Equal(("400.00", FinanceOpenItemStatuses.Open, 2L), (open.OutstandingAmountText, open.Status, open.Version));
        var rest = await run.Recorder.RecordPayableSpendAsync(run.RecorderContext, new("pay-2"), run.PayableSpend(card, item, "400.00", "2"), default);
        Assert.Equal(("600.00", "400.00"), (rest.Card!.UsedAmount, rest.Card.RemainingAmount));
        run.Db.ChangeTracker.Clear();
        var closed = await run.Db.OpenItems.SingleAsync(x => x.Id == item);
        Assert.Equal(("0.00", FinanceOpenItemStatuses.Closed, 3L), (closed.OutstandingAmountText, closed.Status, closed.Version));
        Assert.Empty(await run.Db.MoneyEvents.ToArrayAsync());
        Assert.Empty(await run.Db.OutgoingMoneyEvents.ToArrayAsync());

        var cancelled = await run.Recorder.CancelSpendAsync(run.RecorderContext, new("undo"), rest.Spend!.Id, new("1", "SENTETIK yanlış kart"), default);
        Assert.Equal(("200.00", FinanceCompanyCardSpendStatusV1.Cancelled), (cancelled.Card!.UsedAmount, cancelled.Spend!.Status));
        run.Db.ChangeTracker.Clear();
        var reopened = await run.Db.OpenItems.SingleAsync(x => x.Id == item);
        Assert.Equal(("400.00", FinanceOpenItemStatuses.Open, 4L), (reopened.OutstandingAmountText, reopened.Status, reopened.Version));
        Assert.Equal(FinanceBusinessDay.DateOf(DateTimeOffset.UtcNow), (await run.Db.CompanyCardSpends.SingleAsync(x => x.Id == rest.Spend.Id)).CancelledOn);

        // The card statement carries the supplier invoice payment like a slip (the bank collects it from the card).
        var statement = await run.Recorder.CreateStatementAsync(run.RecorderContext, new("statement"), run.Statement(card), default);
        Assert.Equal("200.00", statement.Statement!.TotalAmount);
    }

    [Theory]
    [InlineData("receivable")]
    [InlineData("currency")]
    [InlineData("exceeds")]
    [InlineData("stale")]
    [InlineData("missing")]
    [InlineData("foreign")]
    public async Task Only_an_open_payable_in_the_card_currency_at_its_version_within_its_outstanding_is_paid_by_card(string fault)
    {
        await using var run = new Run();
        var card = await run.OpenCardAsync("1000.00");
        var item = fault switch
        {
            "receivable" => await run.SeedPayableAsync("100.00", FinanceOpenItemDirectionCodes.Receivable),
            "currency" => await run.SeedPayableAsync("100.00", currency: Guid.NewGuid()),
            "missing" => Guid.NewGuid(),
            "foreign" => await run.SeedPayableAsync("100.00", bookingRate: "1"),
            _ => await run.SeedPayableAsync("100.00"),
        };
        var request = run.PayableSpend(card, item, fault == "exceeds" ? "100.01" : "100.00", fault == "stale" ? "2" : "1");
        var refused = await run.Recorder.RecordPayableSpendAsync(run.RecorderContext, new("refused"), request, default);
        var expected = fault switch
        {
            "receivable" or "currency" => FinanceCompanyCardCodesV1.PayableNotEligible,
            // KK-1c: a foreign payable closes by card only with its exchange difference; without the rate source it is refused.
            "foreign" => FinanceCompanyCardCodesV1.RateSourceUnavailable,
            "exceeds" => FinanceCompanyCardCodesV1.PayableExceedsOutstanding,
            "stale" => FinanceCompanyCardCodesV1.VersionConflict,
            _ => FinanceCompanyCardCodesV1.PayableNotFound,
        };
        Assert.Equal(expected, refused.Code);
        run.Db.ChangeTracker.Clear();
        Assert.Empty(await run.Db.CompanyCardSpends.ToArrayAsync());
        if (fault != "missing") Assert.Equal(1L, (await run.Db.OpenItems.SingleAsync(x => x.Id == item)).Version);
    }

    [Fact]
    public async Task Closing_a_payable_by_card_needs_the_card_approval_permission_too()
    {
        // KK-1c: the record permission alone does not close a payable.
        await using var run = new Run();
        var card = await run.OpenCardAsync("1000.00");
        var item = await run.SeedPayableAsync("100.00");
        var refused = await run.RecorderWith(FinanceAction.ApproveCompanyCard).RecordPayableSpendAsync(run.RecorderContext,
            new("no-approval"), run.PayableSpend(card, item, "100.00", "1"), default);
        Assert.Equal(CommandOutcome.Denied, refused.Outcome);
        run.Db.ChangeTracker.Clear();
        Assert.Empty(await run.Db.CompanyCardSpends.ToArrayAsync());
        Assert.Equal(1L, (await run.Db.OpenItems.SingleAsync(x => x.Id == item)).Version);
        var reader = (await run.RecorderWith(FinanceAction.ApproveCompanyCard).CardAsync(run.RecorderContext, card, default)).Resource!;
        Assert.Empty(reader.PayableItems);
        Assert.NotEmpty(reader.ExpenseItems);
    }

    [Fact]
    public async Task A_slip_never_uses_the_card_statement_payment_type_even_through_the_api()
    {
        // #1495 inceleme: the marked type closes card debt; it is not a slip's expense.
        await using var run = new Run();
        var card = await run.OpenCardAsync("1000.00");
        var refused = await run.Recorder.RecordSpendAsync(run.RecorderContext, new("marked"),
            run.Spend(card, "100.00") with { ExpenseItemId = run.StatementItem }, default);
        Assert.Equal((CommandOutcome.ValidationFailed, FinanceCompanyCardCodesV1.ExpenseItemIsStatementPayment), (refused.Outcome, refused.Code));
        run.Db.ChangeTracker.Clear();
        Assert.Empty(await run.Db.CompanyCardSpends.ToArrayAsync());
    }

    [Fact]
    public async Task Above_the_limit_a_spend_is_recorded_with_a_warning()
    {
        await using var run = new Run();
        var card = await run.OpenCardAsync("100.00");
        var spend = await run.Recorder.RecordSpendAsync(run.RecorderContext, new("over"), run.Spend(card, "150.00"), default);
        Assert.Equal(CommandOutcome.Succeeded, spend.Outcome);
        Assert.Equal(("150.00", "-50.00", true), (spend.Card!.UsedAmount, spend.Card.RemainingAmount, spend.Card.ExceedsLimit));
        Assert.Contains("aşıldı", run.Audit.Events.Last().Reason, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("cash")]
    [InlineData("draft")]
    [InlineData("rejected")]
    [InlineData("currency")]
    [InlineData("before")]
    [InlineData("exceeds")]
    [InlineData("missing")]
    [InlineData("other-account")]
    [InlineData("awaiting-approval")]
    [InlineData("not-statement-item")]
    public async Task Only_a_later_recorded_bank_expense_payment_in_the_card_currency_within_the_open_balance_pays_a_statement(string fault)
    {
        await using var run = new Run();
        var card = await run.OpenCardAsync("1000.00");
        await run.Recorder.RecordSpendAsync(run.RecorderContext, new("spend"), run.Spend(card, "100.00"), default);
        var statement = await run.Recorder.CreateStatementAsync(run.RecorderContext, new("statement"), run.Statement(card), default);
        var payment = fault switch
        {
            "cash" => await run.SeedExpensePaymentAsync("100.00", sourceKind: ExpensePaymentSourceKind.Cash),
            "draft" => await run.SeedExpensePaymentAsync("100.00", status: ExpensePaymentStatuses.Approved),
            "rejected" => await run.SeedExpensePaymentAsync("100.00", rejected: true),
            "currency" => await run.SeedExpensePaymentAsync("100.00", currency: Guid.NewGuid()),
            "before" => await run.SeedExpensePaymentAsync("100.00", before: true),
            "exceeds" => await run.SeedExpensePaymentAsync("100.01"),
            "other-account" => await run.SeedExpensePaymentAsync("100.00", account: Guid.NewGuid()),
            "awaiting-approval" => await run.SeedExpensePaymentAsync("100.00", recordApproval: ExpensePaymentRecordApprovals.Pending),
            "not-statement-item" => await run.SeedExpensePaymentAsync("100.00", item: run.ExpenseItem),
            _ => Guid.NewGuid(),
        };
        var expected = fault switch
        {
            "cash" or "draft" or "rejected" => FinanceCompanyCardCodesV1.PaymentNotBankRecorded,
            "currency" => FinanceCompanyCardCodesV1.PaymentCurrencyMismatch,
            "before" => FinanceCompanyCardCodesV1.PaymentBeforeStatement,
            "exceeds" => FinanceCompanyCardCodesV1.PaymentExceedsBalance,
            "other-account" => FinanceCompanyCardCodesV1.PaymentFromOtherAccount,
            "awaiting-approval" => FinanceCompanyCardCodesV1.PaymentAwaitingApproval,
            "not-statement-item" => FinanceCompanyCardCodesV1.PaymentNotStatementItem,
            _ => FinanceCompanyCardCodesV1.PaymentNotFound,
        };

        var refused = await run.Recorder.PayStatementAsync(run.RecorderContext, new("pay"), new(statement.Statement!.Id, "1", payment), default);

        Assert.Equal((CommandOutcome.ValidationFailed, expected), (refused.Outcome, refused.Code));
        run.Db.ChangeTracker.Clear();
        Assert.Empty(await run.Db.CompanyCardStatementPayments.ToArrayAsync());
    }

    [Fact]
    public async Task A_payment_rejected_after_linking_no_longer_counts_and_the_card_does_not_close_with_an_open_balance()
    {
        await using var run = new Run();
        var card = await run.OpenCardAsync("1000.00");
        await run.Recorder.RecordSpendAsync(run.RecorderContext, new("spend"), run.Spend(card, "100.00"), default);
        var statement = await run.Recorder.CreateStatementAsync(run.RecorderContext, new("statement"), run.Statement(card), default);
        var payment = await run.SeedExpensePaymentAsync("100.00");
        await run.Recorder.PayStatementAsync(run.RecorderContext, new("pay"), new(statement.Statement!.Id, "1", payment), default);
        await run.RejectExpensePaymentAsync(payment);

        var detail = await run.Approver.CardAsync(run.ApproverContext, card, default);
        var view = Assert.Single(detail.Resource!.Statements);
        Assert.Equal(("0", "100.00", false), (view.PaidAmount, view.OpenAmount, Assert.Single(view.Payments).Effective));
        Assert.Equal("100.00", detail.Resource.Card.UsedAmount);
        var close = await run.Proposer.ProposeAsync(run.ProposerContext, new("close"), run.Close(card, "1"), default);
        var blocked = await run.Approver.ApproveAsync(run.ApproverContext, new("close-ok"), close.Proposal!.Id, new("1", null), default);
        Assert.Equal((CommandOutcome.ValidationFailed, FinanceCompanyCardCodesV1.CardHasOpenBalance), (blocked.Outcome, blocked.Code));
    }

    [Fact]
    public async Task The_proposer_cannot_approve_a_card_and_a_limit_change_is_approved_at_the_card_version()
    {
        await using var run = new Run();
        var proposed = await run.Proposer.ProposeAsync(run.ProposerContext, new("open"), run.OpenRequest("500.00"), default);
        var self = await run.Proposer.ApproveAsync(run.ProposerContext, new("self"), proposed.Proposal!.Id, new("1", null), default);
        Assert.Equal((CommandOutcome.Denied, FinanceCompanyCardCodesV1.ApproverIsProposer), (self.Outcome, self.Code));
        var approved = await run.Approver.ApproveAsync(run.ApproverContext, new("ok"), proposed.Proposal.Id, new("1", null), default);
        var card = approved.Card!.Id;
        Assert.Equal(("1234", "500.00"), (approved.Card.LastFour, approved.Card.LimitAmount));

        var change = await run.Proposer.ProposeAsync(run.ProposerContext, new("change"), run.Change(card, "1", "800.00"), default);
        var changed = await run.Approver.ApproveAsync(run.ApproverContext, new("change-ok"), change.Proposal!.Id, new("1", null), default);
        Assert.Equal(("800.00", "2"), (changed.Card!.LimitAmount, changed.Card.Version));
        var stale = await run.Proposer.ProposeAsync(run.ProposerContext, new("stale"), run.Change(card, "1", "900.00"), default);
        Assert.Equal((CommandOutcome.VersionConflict, FinanceCompanyCardCodesV1.VersionConflict), (stale.Outcome, stale.Code));
        var rejected = await run.Approver.RejectAsync(run.ApproverContext, new("bare"),
            (await run.Proposer.ProposeAsync(run.ProposerContext, new("change-2"), run.Change(card, "2", "900.00"), default)).Proposal!.Id,
            new("1", null), default);
        Assert.Equal((CommandOutcome.ValidationFailed, FinanceCompanyCardCodesV1.RequestInvalid), (rejected.Outcome, rejected.Code));
    }

    [Theory]
    [InlineData("SENTETIK 4111 1111 1111 1111", false)]
    [InlineData("SENTETIK 4111-1111-1111-1111", false)]
    [InlineData("SENTETIK e-fatura ABC2026000000123", true)]
    [InlineData("SENTETIK provizyon 123456", true)]
    public async Task A_free_text_never_carries_a_whole_card_number(string label, bool accepted)
    {
        await using var run = new Run();
        var result = await run.Proposer.ProposeAsync(run.ProposerContext, new("label"), run.OpenRequest("10.00") with { Label = label }, default);
        Assert.Equal(accepted ? CommandOutcome.Succeeded : CommandOutcome.ValidationFailed, result.Outcome);
    }

    [Fact]
    public async Task A_numeric_idempotency_key_is_not_a_free_text_and_is_accepted()
    {
        await using var run = new Run();
        var card = await run.OpenCardAsync("10.00");
        var spend = await run.Recorder.RecordSpendAsync(run.RecorderContext, new("4111111111111111"), run.Spend(card, "1.00"), default);
        Assert.Equal(CommandOutcome.Succeeded, spend.Outcome);
    }

    [Theory]
    [InlineData("12345")]
    [InlineData("12a4")]
    [InlineData("")]
    public async Task Only_four_digits_of_the_card_number_are_accepted(string lastFour)
    {
        await using var run = new Run();
        var refused = await run.Proposer.ProposeAsync(run.ProposerContext, new("pan"), run.OpenRequest("10.00") with { LastFour = lastFour }, default);
        Assert.Equal((CommandOutcome.ValidationFailed, FinanceCompanyCardCodesV1.RequestInvalid), (refused.Outcome, refused.Code));
    }

    [Fact]
    public async Task A_spend_needs_a_known_expense_type_and_an_active_card_and_a_statement_needs_unstated_spends()
    {
        await using var run = new Run();
        var card = await run.OpenCardAsync("100.00");
        var unknown = await run.Recorder.RecordSpendAsync(run.RecorderContext, new("unknown"),
            run.Spend(card, "10.00") with { ExpenseItemId = Guid.NewGuid() }, default);
        Assert.Equal((CommandOutcome.ValidationFailed, FinanceCompanyCardCodesV1.ExpenseItemInvalid), (unknown.Outcome, unknown.Code));
        var empty = await run.Recorder.CreateStatementAsync(run.RecorderContext, new("empty"), run.Statement(card), default);
        Assert.Equal((CommandOutcome.ValidationFailed, FinanceCompanyCardCodesV1.NoSpendsToStatement), (empty.Outcome, empty.Code));
        var later = await run.Recorder.RecordSpendAsync(run.RecorderContext, new("later"),
            run.Spend(card, "10.00") with { SpentOn = StatementDay.AddDays(1) }, default);
        var stillEmpty = await run.Recorder.CreateStatementAsync(run.RecorderContext, new("still-empty"), run.Statement(card), default);
        Assert.Equal(FinanceCompanyCardCodesV1.NoSpendsToStatement, stillEmpty.Code);
        var cancelled = await run.Recorder.CancelSpendAsync(run.RecorderContext, new("cancel"), later.Spend!.Id, new("1", "SENTETIK yanlış kart"), default);
        Assert.Equal((FinanceCompanyCardSpendStatusV1.Cancelled, "0"), (cancelled.Spend!.Status, cancelled.Card!.UsedAmount));
        var due = await run.Recorder.CreateStatementAsync(run.RecorderContext, new("due"),
            run.Statement(card) with { DueDate = StatementDay.AddDays(-1) }, default);
        Assert.Equal((CommandOutcome.ValidationFailed, FinanceCompanyCardCodesV1.DueBeforeStatement), (due.Outcome, due.Code));
    }

    [Fact]
    public async Task After_Istanbul_midnight_a_slip_of_the_new_day_is_recorded_tomorrows_is_refused_and_a_cancellation_is_dated_the_new_day()
    {
        // 31 January 22.30 UTC = 1 February 01.30 in Istanbul.
        await using var run = new Run(new NightClock(new DateTimeOffset(2027, 1, 31, 22, 30, 0, TimeSpan.Zero)));
        var card = await run.OpenCardAsync("100.00");
        var tomorrow = await run.Recorder.RecordSpendAsync(run.RecorderContext, new("tomorrow"),
            run.Spend(card, "1.00") with { SpentOn = new DateOnly(2027, 2, 2) }, default);
        Assert.Equal((CommandOutcome.ValidationFailed, FinanceCompanyCardCodesV1.SpendDateInvalid), (tomorrow.Outcome, tomorrow.Code));
        var today = await run.Recorder.RecordSpendAsync(run.RecorderContext, new("today"),
            run.Spend(card, "1.00") with { SpentOn = new DateOnly(2027, 2, 1) }, default);
        Assert.Equal(CommandOutcome.Succeeded, today.Outcome);

        // The cancellation day is kept for a slip that paid a supplier's payable: the payable returns from that day.
        var item = await run.SeedPayableAsync("60.00");
        var late = await run.Recorder.RecordPayableSpendAsync(run.RecorderContext, new("pay-tomorrow"),
            run.PayableSpend(card, item, "10.00") with { SpentOn = new DateOnly(2027, 2, 2) }, default);
        Assert.Equal((CommandOutcome.ValidationFailed, FinanceCompanyCardCodesV1.SpendDateInvalid), (late.Outcome, late.Code));
        var paid = await run.Recorder.RecordPayableSpendAsync(run.RecorderContext, new("pay-today"),
            run.PayableSpend(card, item, "10.00") with { SpentOn = new DateOnly(2027, 2, 1) }, default);
        Assert.Equal(CommandOutcome.Succeeded, paid.Outcome);
        var cancelled = await run.Recorder.CancelSpendAsync(run.RecorderContext, new("undo"), paid.Spend!.Id,
            new("1", "SENTETIK yanlış fiş"), default);
        Assert.Equal(CommandOutcome.Succeeded, cancelled.Outcome);
        run.Db.ChangeTracker.Clear();
        Assert.Equal(new DateOnly(2027, 2, 1), (await run.Db.CompanyCardSpends.SingleAsync(x => x.Id == paid.Spend.Id)).CancelledOn);
    }

    [Fact]
    public async Task A_card_is_paid_from_our_approved_account_in_its_currency_a_slip_is_never_future_dated_and_a_statement_date_is_used_once()
    {
        await using var run = new Run();
        var foreign = await run.Proposer.ProposeAsync(run.ProposerContext, new("foreign-account"),
            run.OpenRequest("10.00") with { PaymentBankAccountId = Guid.NewGuid() }, default);
        Assert.Equal((CommandOutcome.ValidationFailed, FinanceCompanyCardCodesV1.PaymentBankAccountNotAvailable), (foreign.Outcome, foreign.Code));
        var card = await run.OpenCardAsync("100.00");
        var future = await run.Recorder.RecordSpendAsync(run.RecorderContext, new("future"),
            run.Spend(card, "1.00") with { SpentOn = FinanceBusinessDay.DateOf(DateTimeOffset.UtcNow).AddDays(2) }, default);
        Assert.Equal((CommandOutcome.ValidationFailed, FinanceCompanyCardCodesV1.SpendDateInvalid), (future.Outcome, future.Code));
        await run.Recorder.RecordSpendAsync(run.RecorderContext, new("s1"), run.Spend(card, "1.00"), default);
        await run.Recorder.CreateStatementAsync(run.RecorderContext, new("st1"), run.Statement(card), default);
        await run.Recorder.RecordSpendAsync(run.RecorderContext, new("s2"), run.Spend(card, "2.00"), default);
        var again = await run.Recorder.CreateStatementAsync(run.RecorderContext, new("st2"), run.Statement(card), default);
        Assert.Equal((CommandOutcome.ValidationFailed, FinanceCompanyCardCodesV1.StatementExists), (again.Outcome, again.Code));
    }

    [Fact]
    public async Task A_statements_figures_and_a_joined_spends_figures_never_change()
    {
        await using var run = new Run();
        var card = await run.OpenCardAsync("100.00");
        await run.Recorder.RecordSpendAsync(run.RecorderContext, new("s"), run.Spend(card, "10.00"), default);
        await run.Recorder.CreateStatementAsync(run.RecorderContext, new("st"), run.Statement(card), default);
        run.Db.ChangeTracker.Clear();
        var statement = await run.Db.CompanyCardStatements.SingleAsync();
        statement.TotalAmountText = "1.00";
        statement.LastPaymentBy = Run.RecorderId;
        statement.LastPaymentAtUtc = DateTimeOffset.UtcNow;
        statement.Version++;
        await Assert.ThrowsAsync<InvalidOperationException>(() => run.Db.SaveChangesAsync());
        run.Db.ChangeTracker.Clear();
        var spend = await run.Db.CompanyCardSpends.SingleAsync();
        spend.AmountText = "1.00";
        spend.Version++;
        await Assert.ThrowsAsync<InvalidOperationException>(() => run.Db.SaveChangesAsync());
    }

    [Fact]
    public async Task Decided_proposals_closed_spends_and_links_never_change_and_nothing_is_deleted()
    {
        await using var run = new Run();
        var card = await run.OpenCardAsync("100.00");
        var spend = await run.Recorder.RecordSpendAsync(run.RecorderContext, new("s"), run.Spend(card, "10.00"), default);
        await run.Recorder.CancelSpendAsync(run.RecorderContext, new("c"), spend.Spend!.Id, new("1", "SENTETIK"), default);
        run.Db.ChangeTracker.Clear();

        var proposal = await run.Db.CompanyCardProposals.SingleAsync();
        proposal.Status = FinanceCompanyCardStates.Rejected;
        proposal.DecisionReason = "SENTETIK";
        proposal.Version++;
        await Assert.ThrowsAsync<InvalidOperationException>(() => run.Db.SaveChangesAsync());
        run.Db.ChangeTracker.Clear();
        var row = await run.Db.CompanyCardSpends.SingleAsync();
        row.Status = FinanceCompanyCardStates.SpendRecorded;
        row.Version++;
        await Assert.ThrowsAsync<InvalidOperationException>(() => run.Db.SaveChangesAsync());
        run.Db.ChangeTracker.Clear();
        run.Db.CompanyCards.Remove(await run.Db.CompanyCards.SingleAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() => run.Db.SaveChangesAsync());
    }

    [Theory]
    [InlineData(FinanceAction.ReadCompanyCards)]
    [InlineData(FinanceAction.RecordCompanyCard)]
    public async Task Without_the_card_permissions_nothing_is_recorded(FinanceAction denied)
    {
        await using var run = new Run();
        var card = await run.OpenCardAsync("100.00");
        var refused = await run.RecorderWith(denied).RecordSpendAsync(run.RecorderContext, new("denied"), run.Spend(card, "10.00"), default);
        Assert.Equal(CommandOutcome.Denied, refused.Outcome);
        run.Db.ChangeTracker.Clear();
        Assert.Empty(await run.Db.CompanyCardSpends.ToArrayAsync());
    }

    [Fact]
    public async Task Another_companys_card_is_not_found_and_not_listed()
    {
        await using var run = new Run();
        var card = await run.OpenCardAsync("10.00");
        var (other, context) = run.InOtherCompany();
        Assert.Equal(ReadOutcome.NotFound, (await other.CardAsync(context, card, default)).Outcome);
        Assert.Empty((await other.WorkspaceAsync(context, default)).Resource!.Cards);
        var spend = await other.RecordSpendAsync(context, new("foreign"), run.Spend(card, "1.00"), default);
        Assert.Equal((CommandOutcome.ValidationFailed, FinanceCompanyCardCodesV1.CardNotFound), (spend.Outcome, spend.Code));
    }

    [Fact]
    public void The_finance_names_match_the_central_catalogue_and_map_to_their_own_actions()
    {
        Assert.Equal(ErpPermissions.FinanceCompanyCardsRead, FinanceCompanyCardPermissionsV1.Read);
        Assert.Equal(ErpPermissions.FinanceCompanyCardsPropose, FinanceCompanyCardPermissionsV1.Propose);
        Assert.Equal(ErpPermissions.FinanceCompanyCardsApprove, FinanceCompanyCardPermissionsV1.Approve);
        Assert.Equal(ErpPermissions.FinanceCompanyCardsRecord, FinanceCompanyCardPermissionsV1.Record);
        Assert.Equal(FinanceCompanyCardPermissionsV1.Read, FinancePermissionPort.NameOf(FinanceAction.ReadCompanyCards));
        Assert.Equal(FinanceCompanyCardPermissionsV1.Propose, FinancePermissionPort.NameOf(FinanceAction.ProposeCompanyCard));
        Assert.Equal(FinanceCompanyCardPermissionsV1.Approve, FinancePermissionPort.NameOf(FinanceAction.ApproveCompanyCard));
        Assert.Equal(FinanceCompanyCardPermissionsV1.Record, FinancePermissionPort.NameOf(FinanceAction.RecordCompanyCard));
    }

    private sealed class NightClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class Run : IAsyncDisposable
    {
        public const string ProposerId = "SENTETIK-hazirlayan";
        public const string ApproverId = "SENTETIK-onaylayan";
        public const string RecorderId = "SENTETIK-kaydeden";
        public Guid Company { get; } = Guid.NewGuid();
        public Guid Bank { get; } = Guid.NewGuid();
        public Guid BankAccount { get; } = Guid.NewGuid();
        public Guid Lira { get; } = SettingsCurrencyIdentitiesV1.TurkishLira;
        public Guid ExpenseItem { get; } = Guid.NewGuid();
        public Guid PaymentAccount { get; } = Guid.NewGuid();
        public Guid StatementItem { get; } = Guid.NewGuid();
        public FinanceDbContext Db { get; }
        public FinanceContext ProposerContext { get; }
        public FinanceContext ApproverContext { get; }
        public FinanceContext RecorderContext { get; }
        public FinanceCompanyCardServiceV1 Proposer { get; }
        public FinanceCompanyCardServiceV1 Approver { get; }
        public FinanceCompanyCardServiceV1 Recorder { get; }
        public Collector Audit { get; } = new();
        public string DatabaseName { get; } = Guid.NewGuid().ToString();

        private TimeProvider Clock { get; }

        public Run(TimeProvider? clock = null)
        {
            Clock = clock ?? TimeProvider.System;
            var company = new CompanyContext(); company.Set(Company);
            Db = new(new DbContextOptionsBuilder<FinanceDbContext>().UseInMemoryDatabase(DatabaseName).Options, company);
            ProposerContext = new(Company, ProposerId, "SENTETIK-correlation-1", null);
            ApproverContext = new(Company, ApproverId, "SENTETIK-correlation-2", null);
            RecorderContext = new(Company, RecorderId, "SENTETIK-correlation-3", null);
            Proposer = Service(Db, company, Company, ProposerId, null);
            Approver = Service(Db, company, Company, ApproverId, null);
            Recorder = Service(Db, company, Company, RecorderId, null);
            Db.BankAccounts.Add(new BankAccountRow { Id = PaymentAccount, CompanyId = Company, CurrencyId = Lira,
                DisplayName = "SENTETIK kart ödeme hesabı", MoneyMovementEligible = true, Status = 2, Version = 2 });
            Db.SaveChanges(); Db.ChangeTracker.Clear();
        }

        private FinanceCompanyCardServiceV1 Service(FinanceDbContext db, CompanyContext company, Guid companyId, string actor,
            FinanceAction? denied) =>
            new(db, company, new User(companyId, actor), new Permissions(denied), new Currencies(Lira), new PartyPort(),
                new ExpenseItems(ExpenseItem, StatementItem), Audit,
                new(new(FinanceCompanyCardPermissionsV1.Propose, ["SENTETIK-YETKI"], "Web"),
                    new(FinanceCompanyCardPermissionsV1.Approve, ["SENTETIK-YETKI"], "Web"),
                    new(FinanceCompanyCardPermissionsV1.Record, ["SENTETIK-YETKI"], "Web")), Clock, null, new Period());

        /// <summary>AG-080: the recorder with Purchasing's pending return read composed.</summary>
        public FinanceCompanyCardServiceV1 RecorderWithReturns(IFinanceSupplierReturnPendingPortV1 returns)
        {
            var company = new CompanyContext(); company.Set(Company);
            return new(Db, company, new User(Company, RecorderId), new Permissions(null), new Currencies(Lira), new PartyPort(),
                new ExpenseItems(ExpenseItem, StatementItem), Audit,
                new(new(FinanceCompanyCardPermissionsV1.Propose, ["SENTETIK-YETKI"], "Web"),
                    new(FinanceCompanyCardPermissionsV1.Approve, ["SENTETIK-YETKI"], "Web"),
                    new(FinanceCompanyCardPermissionsV1.Record, ["SENTETIK-YETKI"], "Web")), Clock, null, new Period(),
                null, returns);
        }

        public FinanceCompanyCardServiceV1 RecorderWith(FinanceAction denied)
        {
            var company = new CompanyContext(); company.Set(Company);
            return Service(Db, company, Company, RecorderId, denied);
        }

        public (FinanceCompanyCardServiceV1 Service, FinanceContext Context) InOtherCompany()
        {
            var otherCompany = Guid.NewGuid();
            var company = new CompanyContext(); company.Set(otherCompany);
            var db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>().UseInMemoryDatabase(DatabaseName).Options, company);
            return (Service(db, company, otherCompany, RecorderId, null), new FinanceContext(otherCompany, RecorderId, "SENTETIK-correlation-4", null));
        }

        public ProposeFinanceCompanyCardV1 OpenRequest(string limit) => new(Guid.NewGuid(), FinanceCompanyCardProposalKindV1.Open,
            Guid.NewGuid(), null, Bank, BankAccount, PaymentAccount, "SENTETIK şirket kartı", "1234", Lira, limit, "SENTETIK kart açılışı");

        public ProposeFinanceCompanyCardV1 Change(Guid card, string version, string limit) => new(Guid.NewGuid(),
            FinanceCompanyCardProposalKindV1.ChangeLimit, card, version, null, null, null, null, null, null, limit, "SENTETIK limit");

        public ProposeFinanceCompanyCardV1 Close(Guid card, string version) => new(Guid.NewGuid(),
            FinanceCompanyCardProposalKindV1.Close, card, version, null, null, null, null, null, null, null, "SENTETIK kapanış");

        public async Task<Guid> OpenCardAsync(string limit)
        {
            var proposed = await Proposer.ProposeAsync(ProposerContext, new("open-" + Guid.NewGuid().ToString("N")), OpenRequest(limit), default);
            var approved = await Approver.ApproveAsync(ApproverContext, new("open-ok-" + Guid.NewGuid().ToString("N")),
                proposed.Proposal!.Id, new("1", null), default);
            Assert.Equal(CommandOutcome.Succeeded, approved.Outcome);
            return approved.Card!.Id;
        }

        public RecordFinanceCompanyCardSpendV1 Spend(Guid card, string amount) => new(Guid.NewGuid(), card, SpendDay, amount,
            "SENTETIK-FIS-1", "SENTETIK-harcayan", ExpenseItem, null);

        public CreateFinanceCompanyCardStatementV1 Statement(Guid card) => new(Guid.NewGuid(), card, "1", StatementDay, DueDay, "SENTETIK-EKSTRE");

        public async Task<Guid> SeedExpensePaymentAsync(string amount, ExpensePaymentSourceKind sourceKind = ExpensePaymentSourceKind.Bank,
            int status = ExpensePaymentStatuses.Recorded, Guid? currency = null, bool before = false, bool rejected = false,
            Guid? account = null, int? recordApproval = null, Guid? item = null)
        {
            var id = Guid.NewGuid();
            var at = before ? DateTimeOffset.UnixEpoch : DateTimeOffset.UtcNow.AddMinutes(1);
            Db.ExpensePayments.Add(new()
            {
                Id = id, CompanyId = Company, Version = 3, SourceKind = (int)sourceKind, TreasuryAccountId = account ?? PaymentAccount,
                ExpenseItemId = item ?? StatementItem, CurrencyId = currency ?? Lira, AmountText = amount, ProfileId = "SENTETIK",
                ProfileVersion = "1", OccurredOn = DueDay, Description = "SENTETIK kart ekstresi ödemesi", Status = status,
                PreparedBy = RecorderId, PreparedAtUtc = at, RecordedBy = status == ExpensePaymentStatuses.Recorded ? RecorderId : null,
                RecordedAtUtc = status == ExpensePaymentStatuses.Recorded ? at : null, PaymentConfirmed = true, RecordApproval = recordApproval,
            });
            await Db.SaveChangesAsync(); Db.ChangeTracker.Clear();
            if (rejected) await RejectExpensePaymentAsync(id);
            return id;
        }

        public async Task RejectExpensePaymentAsync(Guid payment)
        {
            var row = await Db.ExpensePayments.AsNoTracking().SingleAsync(x => x.Id == payment);
            Db.ExpensePaymentRejections.Add(new()
            {
                Id = Guid.NewGuid(), CompanyId = Company, PaymentId = payment, SourceKind = row.SourceKind, TreasuryAccountId = row.TreasuryAccountId,
                CurrencyId = row.CurrencyId, AmountText = row.AmountText, OccurredOn = DueDay, Reason = "SENTETIK", RecordedBy = RecorderId,
                RejectedBy = ApproverId, RejectedAtUtc = DateTimeOffset.UtcNow, CorrelationId = "SENTETIK",
            });
            await Db.SaveChangesAsync(); Db.ChangeTracker.Clear();
        }

        public Guid Supplier { get; } = Guid.NewGuid();
        public Guid SupplierAccount { get; } = Guid.NewGuid();

        /// <summary>SENTETIK: an open supplier invoice installment (payable) of the card's currency, admitted on InvoiceDay.</summary>
        public async Task<Guid> SeedPayableAsync(string amount, int direction = FinanceOpenItemDirectionCodes.Payable, Guid? currency = null,
            string? bookingRate = null)
        {
            var id = Guid.NewGuid();
            Db.OpenItems.Add(new()
            {
                Id = id, CompanyId = Company, Direction = direction,
                SourceKind = direction == FinanceOpenItemDirectionCodes.Receivable
                    ? FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment
                    : FinanceOpenItemSourceKinds.ApprovedOfficialIncomingInvoiceInstallment,
                SourceId = Guid.NewGuid(), SourceLineId = Guid.NewGuid(), SourceVersion = "1", SourceBatchId = Guid.NewGuid(),
                SourceBatchVersion = "1", SourceBatchChecksum = new string('a', 64), PartyId = Supplier,
                CompanyAccountId = SupplierAccount, CurrencyId = currency ?? Lira, OriginalAmountText = amount,
                OutstandingAmountText = amount, Status = FinanceOpenItemStatuses.Open, Version = 1, EconomicDate = InvoiceDay,
                ExchangeRateText = bookingRate, FunctionalAmountText = bookingRate is null ? null : amount,
                CreatedBy = RecorderId, UpdatedBy = RecorderId, CreatedAtUtc = DateTimeOffset.UnixEpoch, UpdatedAtUtc = DateTimeOffset.UnixEpoch,
            });
            await Db.SaveChangesAsync(); Db.ChangeTracker.Clear(); return id;
        }

        public RecordFinanceCompanyCardPayableSpendV1 PayableSpend(Guid card, Guid item, string amount, string version = "1") =>
            new(Guid.NewGuid(), card, SpendDay, amount, "SENTETIK-FATURA-1", "SENTETIK-harcayan", item, version, null);

        public ValueTask DisposeAsync() => Db.DisposeAsync();
    }

    private sealed class Period : IFinanceRecordPeriodRule
    {
        public Task<RecordPeriodAnswer> CheckAsync(FinanceContext context, DateOnly occurredOn, DateOnly? valueOn,
            DateTimeOffset recordedAtUtc, CancellationToken token) => Task.FromResult(new RecordPeriodAnswer(RecordPeriodOutcome.Open, null));
    }

    private sealed class ExpenseItems(Guid item, Guid statementItem) : IFinanceExpenseItemCatalog
    {
        public IReadOnlyList<ExpenseItemView> Items { get; } =
            [new(item, "SENTETIK-KART"), new(statementItem, "SENTETIK-EKSTRE") { IsCardStatementPayment = true }];
    }

    private sealed class PartyPort : IFinanceCreditLenderPortV1
    {
        public Task<FinanceCreditLenderAnswerV1> ReadAsync(Guid companyId, Guid partyId, Guid companyPartyAccountId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new FinanceCreditLenderAnswerV1(companyId, partyId, companyPartyAccountId,
                FinanceCreditLenderStatusV1.Available, "SENTETIK Banka", 1, 1));
    }

    private sealed class Currencies(Guid lira) : ISettingsMoneyCandidateReaderV2
    {
        public Task<IReadOnlyList<MoneyCurrencyCandidateV1>> GetMoneyCurrencyCandidatesAsync(string operation,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<MoneyCurrencyCandidateV1>>([new(lira, "TRY", "Türk lirası")]);
    }

    private sealed class User(Guid company, string userId) : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public string UserId => userId;
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { company };
        public bool CanAccessCompany(Guid id) => id == company;
    }

    private sealed class Permissions(FinanceAction? denied) : IFinancePermissionPort
    {
        public Task<FinanceOpenItemReadAuthorityV1?> CheckOpenItemReadAsync(FinanceContext context, Guid? sourceId, CancellationToken token) =>
            Task.FromResult<FinanceOpenItemReadAuthorityV1?>(new(context.CompanyId, context.ActorId,
                PermissionDecision.Allowed, PermissionDecision.Allowed));

        public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, Guid? id, CancellationToken token) =>
            Task.FromResult(action == denied ? PermissionDecision.Denied : PermissionDecision.Allowed);
    }

    private sealed class Collector : IAuditEventCollector
    {
        public List<AuditEventDraft> Events { get; } = [];
        public void Enqueue(AuditEventDraft item) => Events.Add(item);
    }
}
