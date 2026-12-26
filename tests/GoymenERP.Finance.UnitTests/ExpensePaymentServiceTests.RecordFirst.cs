using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// FNS-D208, FNS-D210, FNS-D213, FNS-D215, FNS-D216 (Sinan, 14 December 2026): an expense payment prepared from now on is
/// recorded first and decided afterwards by another person; a rejection writes its own reversal on the server's rejection day.
/// Drafts prepared before the order keep the approve-then-record order. SENTETIK / NOT_ENV; not SQL or browser evidence.
/// </summary>
public sealed partial class ExpensePaymentServiceTests
{
    // 12:00 Istanbul on 15 December 2026: the business day is 2026-12-15.
    private static readonly DateTimeOffset DecisionNoon = new(2026, 12, 15, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly DecisionDay = new(2026, 12, 15);

    [Fact]
    public async Task Fns_d208_d224_new_draft_is_recorded_first_publishes_its_accounting_event_and_waits_for_another_person()
    {
        await using var run = await Run.StartAsync(recordFirst: true);
        var recorded = await DraftAndRecordAsync(run);

        Assert.Equal((ExpensePaymentStatus.Recorded, ExpensePaymentRecordApprovalStatusV1.Pending, null, "maker"),
            (recorded.Status, recorded.RecordApproval!.Status, recorded.ApprovedBy, recorded.RecordedBy));
        await using var verify = run.Context();
        Assert.Equal(ExpensePaymentRecordApprovals.Pending, (await verify.ExpensePayments.SingleAsync()).RecordApproval);
        // FNS-D224: the accounting event is published at the record, as before the order changed; the source is pending.
        var published = Assert.Single(await verify.OutboxMessages.ToListAsync());
        Assert.Equal((FinanceFinancialMovementEventsV1.ExpensePaymentRecorded, recorded.RecordedAtUtc),
            (published.EventType, (DateTimeOffset?)published.OccurredAtUtc));
        var source = System.Text.Json.JsonSerializer.Deserialize<FinanceExpensePaymentRecordedV1>(published.PayloadJson,
            FinanceJson.CreateOptions())!.Source;
        Assert.Equal((ExpensePaymentRecordApprovalStatusV1.Pending, null, recorded.Version),
            (source.RecordApproval!.Status, source.ApprovedBy, source.Version));

        // The approve-then-record command refuses a record-first payment: its approval comes after the record.
        await using var checker = run.Scope("checker", new AllowAll(), new FixedBalance(TreasuryBalanceOutcome.Sufficient));
        var legacy = await checker.Service.ApproveAsync(checker.Context, Key("approve-legacy"),
            new ApproveExpensePaymentRequest(recorded.Id, recorded.Version), CancellationToken.None);
        Assert.Equal((CommandOutcome.ValidationFailed, ExpensePaymentService.RecordsFirstCode),
            (legacy.Outcome, Assert.Single(legacy.Issues).Code));
    }

    [Fact]
    public async Task Fns_d208_new_draft_cannot_be_approved_before_its_record()
    {
        await using var run = await Run.StartAsync(recordFirst: true);
        ExpensePaymentCommandResult draft;
        await using (var maker = run.Scope("maker", new AllowAll(), new UnavailableTreasuryBalanceGuard()))
        {
            draft = await maker.Service.DraftSaveAsync(maker.Context, Key("draft-1"), Draft(), CancellationToken.None);
        }

        Assert.Equal(ExpensePaymentRecordApprovalStatusV1.AwaitingRecord, draft.Resource!.RecordApproval!.Status);
        await using var checker = run.Scope("checker", new AllowAll(), new UnavailableTreasuryBalanceGuard());
        var approve = await checker.Service.ApproveAsync(checker.Context, Key("approve-1"),
            new ApproveExpensePaymentRequest(draft.Resource.Id, draft.Resource.Version), CancellationToken.None);
        var afterRecord = await RecordedApprovals(checker).ApproveRecordedAsync(checker.Context, Key("approve-2"),
            new ApproveRecordedExpensePaymentRequest(draft.Resource.Id, draft.Resource.Version), CancellationToken.None);

        Assert.Equal(ExpensePaymentService.RecordsFirstCode, Assert.Single(approve.Issues).Code);
        Assert.Equal((CommandOutcome.ValidationFailed, ExpensePaymentService.NotPendingCode),
            (afterRecord.Outcome, Assert.Single(afterRecord.Issues).Code));
    }

    [Fact]
    public async Task Fns_d208_recorder_and_preparer_cannot_decide_and_a_third_person_approves_with_the_accounting_event()
    {
        await using var run = await Run.StartAsync(recordFirst: true);
        var recorded = await DraftAndRecordAsync(run, recorder: "recorder");

        await using (var self = run.Scope("recorder", new AllowAll(), new FixedBalance(TreasuryBalanceOutcome.Sufficient)))
        {
            var approve = await RecordedApprovals(self).ApproveRecordedAsync(self.Context, Key("approve-self"),
                new ApproveRecordedExpensePaymentRequest(recorded.Id, recorded.Version), CancellationToken.None);
            var reject = await RecordedApprovals(self).RejectRecordedAsync(self.Context, Key("reject-self"),
                new RejectRecordedExpensePaymentRequest(recorded.Id, recorded.Version, "SENTETIK ret"), CancellationToken.None);
            Assert.Equal(ExpensePaymentService.DeciderIsRecorderCode, Assert.Single(approve.Issues).Code);
            Assert.Equal(ExpensePaymentService.DeciderIsRecorderCode, Assert.Single(reject.Issues).Code);
        }

        await using (var preparer = run.Scope("maker", new AllowAll(), new FixedBalance(TreasuryBalanceOutcome.Sufficient)))
        {
            var approve = await RecordedApprovals(preparer).ApproveRecordedAsync(preparer.Context, Key("approve-maker"),
                new ApproveRecordedExpensePaymentRequest(recorded.Id, recorded.Version), CancellationToken.None);
            Assert.Equal("payment_approval_invalid", Assert.Single(approve.Issues).Code);
        }

        ExpensePaymentCommandResult approved;
        await using (var checker = run.Scope("checker", new AllowAll(), new FixedBalance(TreasuryBalanceOutcome.Sufficient)))
        {
            approved = await RecordedApprovals(checker).ApproveRecordedAsync(checker.Context, Key("approve-checker"),
                new ApproveRecordedExpensePaymentRequest(recorded.Id, recorded.Version), CancellationToken.None);
        }

        Assert.Equal((CommandOutcome.Succeeded, ExpensePaymentRecordApprovalStatusV1.Approved, "checker", "checker"),
            (approved.Outcome, approved.Resource!.RecordApproval!.Status, approved.Resource.RecordApproval.DecidedBy,
                approved.Resource.ApprovedBy));
        await using var verify = run.Context();
        var row = await verify.ExpensePayments.SingleAsync();
        Assert.Equal((ExpensePaymentRecordApprovals.Approved, "checker", "recorder", "maker"),
            (row.RecordApproval, row.ApprovedBy, row.RecordedBy, row.PreparedBy));
        // FNS-D224: only the record's event; the approval publishes nothing new.
        var published = Assert.Single(await verify.OutboxMessages.ToListAsync());
        Assert.Equal(FinanceFinancialMovementEventsV1.ExpensePaymentRecorded, published.EventType);
        Assert.Empty(await verify.ExpensePaymentRejections.ToListAsync());
        // The approval keeps the recorded version the event (and the Accounting binding) names (#1441's rule).
        Assert.Equal((recorded.Version, recorded.Version),
            (approved.Resource.Version, row.Version.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        Assert.Equal(published.AggregateVersion, row.Version);
    }

    [Fact]
    public async Task Fns_d249_rejection_makes_the_employee_payee_owe_the_amount_on_the_server_day_once_and_replays_the_same_answer()
    {
        await using var run = await Run.StartAsync(recordFirst: true);
        var recorded = await DraftAndRecordAsync(run);
        var request = new RejectRecordedExpensePaymentRequest(recorded.Id, recorded.Version, "  SENTETIK yanlis kayit  ");
        var guard = new DayBalance(TreasuryBalanceOutcome.Sufficient);

        ExpensePaymentCommandResult rejected;
        await using (var checker = run.Scope("checker", new AllowAll(), guard, time: new FixedClock(DecisionNoon)))
        {
            rejected = await RecordedApprovals(checker).RejectRecordedAsync(checker.Context, Key("reject-1"), request,
                CancellationToken.None);
        }

        // FNS-D249: no reversal — the amount became the payee's receivable on the rejection day.
        Assert.Equal((CommandOutcome.Succeeded, ExpensePaymentRecordApprovalStatusV1.Rejected, (DateOnly?)null, (DateOnly?)DecisionDay,
                "SENTETIK yanlis kayit", null),
            (rejected.Outcome, rejected.Resource!.RecordApproval!.Status, rejected.Resource.RecordApproval.ReversalOn,
                rejected.Resource.RecordApproval.ReceivableOn, rejected.Resource.RecordApproval.RejectionReason,
                rejected.Resource.ApprovedBy));
        // No money moves, so no treasury balance is asked.
        Assert.Equal((null, null), (guard.Day, guard.Amount));

        await using (var replayActor = run.Scope("checker", new AllowAll(), new DayBalance(TreasuryBalanceOutcome.Sufficient),
                         time: new FixedClock(DecisionNoon.AddHours(2))))
        {
            var replay = await RecordedApprovals(replayActor).RejectRecordedAsync(replayActor.Context, Key("reject-1"),
                request, CancellationToken.None);
            Assert.Equal((CommandOutcome.Succeeded, true, rejected.OriginalCorrelationId),
                (replay.Outcome, replay.IsReplay, replay.OriginalCorrelationId));
        }

        // The same key on a later business day is another request (its day is part of the payload), never a second receivable.
        await using (var nextDay = run.Scope("checker", new AllowAll(), new DayBalance(TreasuryBalanceOutcome.Sufficient),
                         time: new FixedClock(DecisionNoon.AddDays(1))))
        {
            var conflict = await RecordedApprovals(nextDay).RejectRecordedAsync(nextDay.Context, Key("reject-1"), request,
                CancellationToken.None);
            Assert.Equal(CommandOutcome.IdempotencyConflict, conflict.Outcome);
        }

        await using var verify = run.Context();
        var rejection = await verify.ExpensePaymentRejections.SingleAsync();
        Assert.Equal((DecisionDay, "maker", "checker", "1250.50", Bank, ExpensePaymentSourceKinds.Bank,
                ExpensePaymentRejectionDispositions.Receivable),
            (rejection.OccurredOn, rejection.RecordedBy, rejection.RejectedBy, rejection.AmountText,
                rejection.TreasuryAccountId, rejection.SourceKind, rejection.Disposition));
        var receivable = await verify.EmployeeAdvances.SingleAsync();
        Assert.Equal((rejection.ReceivableAdvanceId, SyntheticPayees.EmployeeId, (Guid?)SyntheticPayees.EmployeeUserId, "1250.50",
                "1250.50", FinanceEmployeeAdvanceStatuses.Approved, (int?)FinanceEmployeeReceivableSources.ExpensePayment,
                (Guid?)recorded.Id, (DateOnly?)DecisionDay, (DateOnly?)null),
            ((Guid?)receivable.Id, receivable.EmployeeId, receivable.EmployeeUserId, receivable.AmountText, receivable.RemainingText,
                receivable.Status, receivable.ReceivableSourceKind, receivable.ReceivableSourceId, receivable.ApprovedOn,
                receivable.DueOn));
        var opening = await verify.EmployeeAdvanceMovements.SingleAsync();
        Assert.Equal((receivable.Id, FinanceEmployeeAdvanceMovementKinds.Receivable, FinanceEmployeeAdvanceMovementStatuses.Approved,
                "1250.50", DecisionDay, recorded.DocumentNumber!.Number),
            (opening.AdvanceId, opening.Kind, opening.Status, opening.AmountText, opening.OccurredOn, opening.DocumentNumber));
        var row = await verify.ExpensePayments.SingleAsync();
        Assert.Equal((ExpensePaymentRecordApprovals.Rejected, null, ExpensePaymentStatuses.Recorded),
            (row.RecordApproval, row.ApprovedBy, row.Status));
        // FNS-D249: the record's event plus, in the rejection's save, the receivable event by the rejecter — never the
        // earlier reversal counter event.
        var events = await verify.OutboxMessages.ToListAsync();
        Assert.Equal(2, events.Count);
        Assert.DoesNotContain(events, item => item.EventType == FinanceFinancialMovementEventsV1.ExpensePaymentRejectionReversed);
        var counter = Assert.Single(events,
            item => item.EventType == FinanceFinancialMovementEventsV1.ExpensePaymentRejectedToReceivable);
        Assert.Equal(DecisionNoon, counter.OccurredAtUtc);
        var payload = System.Text.Json.JsonSerializer.Deserialize<FinanceExpensePaymentRejectedToReceivableV1>(counter.PayloadJson,
            FinanceJson.CreateOptions())!;
        Assert.Equal((counter.Id, row.CompanyId, recorded.Id, recorded.Version, SyntheticPayees.Employee, (Guid?)receivable.Id,
                "1250.50", DecisionDay, "checker", "SENTETIK yanlis kayit", ExpensePaymentSourceKind.Bank, Bank,
                SingleExpenseItemCatalog.GeneralExpenseId),
            (payload.EventId, payload.CompanyId, payload.PaymentId, payload.PaymentVersion, payload.Payee, payload.ReceivableAdvanceId,
                payload.Amount, payload.RejectedOn, payload.RejectedBy, payload.Reason, payload.OriginalTreasury.SourceKind,
                payload.OriginalTreasury.AccountId, payload.ExpenseItemId));
        // A foreign-currency or TL payment: TL is its own amount only for TL; otherwise Accounting waits (no rate is chosen).
        Assert.Equal(payload.CurrencyId == GoymenERP.Modules.Settings.Application.Contracts.V1.SettingsCurrencyIdentitiesV1.TurkishLira
                ? new FinanceReceivableTlEquivalentV1(FinanceReceivableTlEquivalentV1.NotApplicable, "1250.50")
                : new FinanceReceivableTlEquivalentV1(FinanceReceivableTlEquivalentV1.Missing, null),
            payload.TlEquivalent);
        // The rejection keeps the recorded version: the record's event, the Accounting binding and the receivable name the same one.
        Assert.Equal(recorded.Version, row.Version.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [Theory]
    [InlineData(TreasuryBalanceOutcome.Insufficient)]
    [InlineData(TreasuryBalanceOutcome.Unavailable)]
    public async Task Fns_d249_rejection_asks_no_treasury_balance_because_no_money_comes_back(TreasuryBalanceOutcome answer)
    {
        await using var run = await Run.StartAsync(recordFirst: true);
        var recorded = await DraftAndRecordAsync(run);
        var guard = new DayBalance(answer);

        await using (var checker = run.Scope("checker", new AllowAll(), guard, time: new FixedClock(DecisionNoon)))
        {
            var rejected = await RecordedApprovals(checker).RejectRecordedAsync(checker.Context, Key("reject-1"),
                new RejectRecordedExpensePaymentRequest(recorded.Id, recorded.Version, "SENTETIK ret"), CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, rejected.Outcome);
        }

        Assert.Null(guard.Day);
        await using var verify = run.Context();
        Assert.Equal(ExpensePaymentRejectionDispositions.Receivable, (await verify.ExpensePaymentRejections.SingleAsync()).Disposition);
    }

    [Fact]
    public async Task Fns_d249_party_payee_rejection_opens_no_employee_receivable_and_names_the_party_in_its_event()
    {
        await using var run = await Run.StartAsync(recordFirst: true);
        var recorded = await DraftAndRecordAsync(run, Draft() with
        {
            Preparation = Draft().Preparation with { Payee = SyntheticPayees.Party },
        });

        await using (var checker = run.Scope("checker", new AllowAll(), new DayBalance(TreasuryBalanceOutcome.Sufficient),
                         time: new FixedClock(DecisionNoon)))
        {
            var rejected = await RecordedApprovals(checker).RejectRecordedAsync(checker.Context, Key("reject-1"),
                new RejectRecordedExpensePaymentRequest(recorded.Id, recorded.Version, "SENTETIK ret"), CancellationToken.None);
            Assert.Equal((CommandOutcome.Succeeded, SyntheticPayees.Party), (rejected.Outcome, rejected.Resource!.Preparation.Payee));
        }

        await using var verify = run.Context();
        var rejection = await verify.ExpensePaymentRejections.SingleAsync();
        Assert.Equal((ExpensePaymentRejectionDispositions.Receivable, (Guid?)null), (rejection.Disposition, rejection.ReceivableAdvanceId));
        Assert.Empty(await verify.EmployeeAdvances.ToListAsync());
        var counter = Assert.Single(await verify.OutboxMessages.ToListAsync(),
            item => item.EventType == FinanceFinancialMovementEventsV1.ExpensePaymentRejectedToReceivable);
        var payload = System.Text.Json.JsonSerializer.Deserialize<FinanceExpensePaymentRejectedToReceivableV1>(counter.PayloadJson,
            FinanceJson.CreateOptions())!;
        Assert.Equal((SyntheticPayees.Party, (Guid?)null), (payload.Payee, payload.ReceivableAdvanceId));
    }

    [Fact]
    public async Task Fns_d249_payment_recorded_without_a_payee_before_fns_d249_waits_and_its_rejection_is_refused()
    {
        await using var run = await Run.StartAsync(recordFirst: true);
        var recorded = await DraftAndRecordAsync(run);
        var legacyId = Guid.NewGuid();
        await using (var legacy = run.Context())
        {
            // As the migration left a payment recorded (pending its decision) before FNS-D249: the same facts, no payee.
            var stored = await legacy.ExpensePayments.AsNoTracking().SingleAsync();
            stored.Id = legacyId;
            stored.DocumentNumber = stored.DocumentNumber + "-L";
            stored.PayeeKind = null;
            stored.PayeeEmployeeId = null;
            legacy.ExpensePayments.Add(stored);
            await legacy.SaveChangesAsync();
        }

        await using (var checker = run.Scope("checker", new AllowAll(), new DayBalance(TreasuryBalanceOutcome.Sufficient),
                         time: new FixedClock(DecisionNoon)))
        {
            var refused = await RecordedApprovals(checker).RejectRecordedAsync(checker.Context, Key("reject-1"),
                new RejectRecordedExpensePaymentRequest(legacyId, recorded.Version, "SENTETIK ret"), CancellationToken.None);
            Assert.Equal((CommandOutcome.ValidationFailed, ExpensePaymentService.PayeeRequiredCode),
                (refused.Outcome, Assert.Single(refused.Issues).Code));
        }

        await using var verify = run.Context();
        Assert.Empty(await verify.ExpensePaymentRejections.ToListAsync());
        Assert.Empty(await verify.EmployeeAdvances.ToListAsync());
        Assert.Equal(ExpensePaymentRecordApprovals.Pending,
            (await verify.ExpensePayments.SingleAsync(row => row.Id == legacyId)).RecordApproval);
    }

    [Theory]
    [InlineData("missing", ExpensePaymentService.PayeeRequiredCode, CommandOutcome.ValidationFailed)]
    [InlineData("unknown-employee", ExpensePaymentService.PayeeInvalidCode, CommandOutcome.ValidationFailed)]
    [InlineData("unknown-party", ExpensePaymentService.PayeeInvalidCode, CommandOutcome.ValidationFailed)]
    [InlineData("mixed", ExpensePaymentService.PayeeInvalidCode, CommandOutcome.ValidationFailed)]
    [InlineData("party-without-account", ExpensePaymentService.PayeeInvalidCode, CommandOutcome.ValidationFailed)]
    public async Task Fns_d249_draft_names_exactly_one_known_payee(string payee, string code, CommandOutcome outcome)
    {
        await using var run = await Run.StartAsync(recordFirst: true);
        ExpensePaymentPayeeV1? named = payee switch
        {
            "missing" => null,
            "unknown-employee" => new(ExpensePaymentPayeeKindV1.Employee, Guid.NewGuid(), null, null),
            "unknown-party" => new(ExpensePaymentPayeeKindV1.Party, null, Guid.NewGuid(), Guid.NewGuid()),
            "mixed" => new(ExpensePaymentPayeeKindV1.Employee, SyntheticPayees.EmployeeId, SyntheticPayees.PartyId, null),
            _ => new(ExpensePaymentPayeeKindV1.Party, null, SyntheticPayees.PartyId, null),
        };

        await using var maker = run.Scope("maker", new AllowAll(), new UnavailableTreasuryBalanceGuard());
        var refused = await maker.Service.DraftSaveAsync(maker.Context, Key("draft-1"),
            Draft() with { Preparation = Draft().Preparation with { Payee = named } }, CancellationToken.None);

        Assert.Equal((outcome, code), (refused.Outcome, Assert.Single(refused.Issues).Code));
        await using var verify = run.Context();
        Assert.Empty(await verify.ExpensePayments.ToListAsync());
    }

    [Fact]
    public async Task Fns_d215_rejection_before_the_payment_date_is_refused()
    {
        await using var run = await Run.StartAsync(recordFirst: true);
        var recorded = await DraftAndRecordAsync(run, Draft() with
        {
            Preparation = Draft().Preparation with { OccurredOn = DecisionDay.AddDays(3) },
        });

        await using var checker = run.Scope("checker", new AllowAll(), new DayBalance(TreasuryBalanceOutcome.Sufficient),
            time: new FixedClock(DecisionNoon));
        var refused = await RecordedApprovals(checker).RejectRecordedAsync(checker.Context, Key("reject-1"),
            new RejectRecordedExpensePaymentRequest(recorded.Id, recorded.Version, "SENTETIK ret"), CancellationToken.None);

        Assert.Equal(ExpensePaymentService.ReversalBeforePaymentCode, Assert.Single(refused.Issues).Code);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Fns_d208_authority_lost_before_the_save_writes_no_decision(bool rejecting)
    {
        await using var run = await Run.StartAsync(recordFirst: true);
        var recorded = await DraftAndRecordAsync(run);
        var permission = new LosesAuthority();

        await using (var checker = run.Scope("checker", permission, new DayBalance(TreasuryBalanceOutcome.Sufficient),
                         time: new FixedClock(DecisionNoon)))
        {
            // The authority is lost once the decision is staged, before its save (the last fence that can prevent the write).
            permission.Staged = checker.Db;
            var result = rejecting
                ? await RecordedApprovals(checker).RejectRecordedAsync(checker.Context, Key("decide-1"),
                    new RejectRecordedExpensePaymentRequest(recorded.Id, recorded.Version, "SENTETIK ret"), CancellationToken.None)
                : await RecordedApprovals(checker).ApproveRecordedAsync(checker.Context, Key("decide-1"),
                    new ApproveRecordedExpensePaymentRequest(recorded.Id, recorded.Version), CancellationToken.None);
            Assert.Equal(CommandOutcome.Denied, result.Outcome);
        }

        await using var verify = run.Context();
        var row = await verify.ExpensePayments.SingleAsync();
        Assert.Equal((ExpensePaymentRecordApprovals.Pending, null), (row.RecordApproval, row.ApprovedBy));
        Assert.Empty(await verify.ExpensePaymentRejections.ToListAsync());
        // Only the record's event: the refused decision staged nothing.
        Assert.Equal(FinanceFinancialMovementEventsV1.ExpensePaymentRecorded,
            Assert.Single(await verify.OutboxMessages.ToListAsync()).EventType);
        Assert.DoesNotContain(await verify.ExpensePaymentCommands.ToListAsync(),
            command => command.CommandName is ExpensePaymentService.ApproveRecordedCommand
                or ExpensePaymentService.RejectRecordedCommand);
    }

    [Fact]
    public async Task Fns_d216_future_dated_cash_payment_is_refused_at_draft_and_at_record()
    {
        await using var run = await Run.StartAsync(recordFirst: true);
        var future = CashDraft() with { Preparation = CashDraft().Preparation with { OccurredOn = DecisionDay.AddDays(1) } };
        await using (var maker = run.Scope("maker", new AllowAll(), new FixedBalance(TreasuryBalanceOutcome.Sufficient),
                         time: new FixedClock(DecisionNoon)))
        {
            var refused = await maker.Service.DraftSaveAsync(maker.Context, Key("draft-future"), future, CancellationToken.None);
            Assert.Equal((CommandOutcome.ValidationFailed, "cash_movement_future_dated"),
                (refused.Outcome, Assert.Single(refused.Issues).Code));
            // A bank payment of the same date is not a cash book movement.
            var bank = await maker.Service.DraftSaveAsync(maker.Context, Key("draft-bank"),
                Draft() with { Preparation = Draft().Preparation with { OccurredOn = DecisionDay.AddDays(1) } },
                CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, bank.Outcome);
        }

        // Saved on the next day (then not in the future), recorded on a clock where it is again tomorrow: refused.
        ExpensePaymentCommandResult draft;
        await using (var maker = run.Scope("maker", new AllowAll(), new FixedBalance(TreasuryBalanceOutcome.Sufficient),
                         time: new FixedClock(DecisionNoon.AddDays(1))))
        {
            draft = await maker.Service.DraftSaveAsync(maker.Context, Key("draft-1"), future, CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, draft.Outcome);
        }

        await using var recorder = run.Scope("maker", new AllowAll(), new FixedBalance(TreasuryBalanceOutcome.Sufficient),
            time: new FixedClock(DecisionNoon));
        var record = await recorder.Service.RecordAsync(recorder.Context, Key("record-1"),
            new RecordExpensePaymentRequest(draft.Resource!.Id, draft.Resource.Version, PaymentConfirmed: true),
            CancellationToken.None);
        Assert.Equal((CommandOutcome.ValidationFailed, "cash_movement_future_dated"),
            (record.Outcome, Assert.Single(record.Issues).Code));
    }

    [Fact]
    public async Task Fns_d208_draft_prepared_before_the_order_keeps_approve_then_record_and_is_not_an_after_record_item()
    {
        // The default store keeps every draft without the record-first marker, as the migration found the drafts of today.
        await using var run = await Run.StartAsync();
        ExpensePaymentCommandResult draft;
        await using (var maker = run.Scope("maker", new AllowAll(), new UnavailableTreasuryBalanceGuard()))
        {
            draft = await maker.Service.DraftSaveAsync(maker.Context, Key("draft-1"), Draft(), CancellationToken.None);
        }

        await using (var checker = run.Scope("checker", new AllowAll(), new FixedBalance(TreasuryBalanceOutcome.Sufficient)))
        {
            // Recording the legacy draft before its approval stays refused, and it is not an after-record decision.
            var early = await checker.Service.RecordAsync(checker.Context, Key("record-early"),
                new RecordExpensePaymentRequest(draft.Resource!.Id, draft.Resource.Version, PaymentConfirmed: true),
                CancellationToken.None);
            Assert.Equal(CommandOutcome.ValidationFailed, early.Outcome);
            var notPending = await RecordedApprovals(checker).ApproveRecordedAsync(checker.Context, Key("approve-after"),
                new ApproveRecordedExpensePaymentRequest(draft.Resource.Id, draft.Resource.Version), CancellationToken.None);
            Assert.Equal(ExpensePaymentService.NotPendingCode, Assert.Single(notPending.Issues).Code);

            var approved = await checker.Service.ApproveAsync(checker.Context, Key("approve-1"),
                new ApproveExpensePaymentRequest(draft.Resource.Id, draft.Resource.Version), CancellationToken.None);
            Assert.Equal((CommandOutcome.Succeeded, null), (approved.Outcome, approved.Resource!.RecordApproval));
            var recorded = await checker.Service.RecordAsync(checker.Context, Key("record-1"),
                new RecordExpensePaymentRequest(approved.Resource.Id, approved.Resource.Version, PaymentConfirmed: true),
                CancellationToken.None);
            Assert.Equal((CommandOutcome.Succeeded, ExpensePaymentStatus.Recorded, null),
                (recorded.Outcome, recorded.Resource!.Status, recorded.Resource.RecordApproval));
        }

        await using var verify = run.Context();
        Assert.Null((await verify.ExpensePayments.SingleAsync()).RecordApproval);
        Assert.Single(await verify.OutboxMessages.ToListAsync());
    }

    private static async Task<ExpensePaymentView> DraftAndRecordAsync(Run run,
        ExpensePaymentDraftSaveRequest? draftRequest = null, string recorder = "maker")
    {
        ExpensePaymentCommandResult draft;
        await using (var maker = run.Scope("maker", new AllowAll(), new UnavailableTreasuryBalanceGuard()))
        {
            draft = await maker.Service.DraftSaveAsync(maker.Context, Key("draft-1"), draftRequest ?? Draft(),
                CancellationToken.None);
        }

        Assert.Equal(CommandOutcome.Succeeded, draft.Outcome);
        await using var scope = run.Scope(recorder, new AllowAll(), new FixedBalance(TreasuryBalanceOutcome.Sufficient));
        var recorded = await scope.Service.RecordAsync(scope.Context, Key("record-1"),
            new RecordExpensePaymentRequest(draft.Resource!.Id, draft.Resource.Version, PaymentConfirmed: true),
            CancellationToken.None);
        Assert.Equal((CommandOutcome.Succeeded, ExpensePaymentStatus.Recorded), (recorded.Outcome, recorded.Resource!.Status));
        return recorded.Resource;
    }

    private static IExpensePaymentRecordApprovalService RecordedApprovals(Scope scope) =>
        (IExpensePaymentRecordApprovalService)scope.Service;

    /// <summary>Stores a new draft as a draft prepared before FNS-D208 (no record-first marker), as the migration left them.</summary>
    private sealed class LegacyExpensePaymentDrafts : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            foreach (var entry in eventData.Context!.ChangeTracker.Entries<ExpensePaymentRow>()
                         .Where(entry => entry.State == EntityState.Added))
                entry.Entity.RecordApproval = null;
            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    /// <summary>Answers the dated question and records what it was asked.</summary>
    private sealed class DayBalance(TreasuryBalanceOutcome outcome) : IFinanceTreasuryBalanceGuard
    {
        public DateOnly? Day { get; private set; }
        public string? Amount { get; private set; }

        public Task<TreasuryBalanceAnswer> CheckOutgoingAsync(FinanceContext context, ExpensePaymentSourceKind sourceKind,
            Guid treasuryAccountId, MoneyText money, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The rejection asks the dated balance only.");

        public Task<TreasuryBalanceAnswer> CheckOutgoingOnAsync(FinanceContext context, ExpensePaymentSourceKind sourceKind,
            Guid treasuryAccountId, MoneyText money, DateOnly day, CancellationToken cancellationToken)
        {
            Day = day;
            Amount = money.Amount;
            return Task.FromResult(new TreasuryBalanceAnswer(outcome, outcome switch
            {
                TreasuryBalanceOutcome.Insufficient => TreasuryBalanceAnswer.InsufficientCode,
                TreasuryBalanceOutcome.Unavailable => TreasuryBalanceAnswer.UnavailableCode,
                _ => null,
            }));
        }
    }

    /// <summary>Allows every check until the payment's decision is staged in <see cref="Staged"/>, then denies.</summary>
    private sealed class LosesAuthority : IFinancePermissionPort
    {
        public FinanceDbContext? Staged { get; set; }

        public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, Guid? sourceId,
            CancellationToken cancellationToken) =>
            Task.FromResult(Staged?.ChangeTracker.Entries<ExpensePaymentRow>().Any(entry => entry.State == EntityState.Modified) == true
                ? PermissionDecision.Denied : PermissionDecision.Allowed);
    }
}
