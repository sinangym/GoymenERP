using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// FNS-D208, FNS-D213, FNS-D215, FNS-D224 (Sinan, 14 December 2026) against a REAL SQL Server: a record-first expense payment is
/// recorded (the money leaves the bank on the internal ledger), then decided by another person. The approval moves no money
/// and publishes nothing; the rejection writes its own reversal on the rejection day and the counter event in the same save.
/// The decision keeps the recorded version Accounting received (#1441's rule). The database itself refuses a recorder or a
/// preparer as the approver and a recorder as the rejecter; the migration's Down refuses while record-first data exists.
/// <para>
/// These scopes do NOT add <see cref="LegacyExpensePaymentDraftsInterceptor"/>: their drafts keep the record-first marker.
/// The clock is fixed per scope so the rejection day is deterministic; the ledger balance guard and the transaction are real,
/// permission, period, settings and bank evidence are the class's synthetic ports. SENTETIK / NOT_ENV.
/// </para>
/// </summary>
public sealed partial class FinanceExpensePaymentSqlServerRelationalAcceptanceTests
{
    // 12:00 Istanbul on 14 and 15 December 2026; the payment occurred on OccurredOn (10 November 2026).
    private static readonly DateTimeOffset RecordFirstRecordedAt = new(2026, 12, 14, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset RecordFirstDecidedAt = new(2026, 12, 15, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly RecordFirstRejectionDay = new(2026, 12, 15);
    private const int RejectionDownGuardNumber = 52596;
    private const int RecordFirstDownGuardNumber = 52597;
    private const int CheckConstraintViolation = 547;
    private const int ReceivableDownGuardNumber = 52722;

    [SqlServerFact]
    public async Task A_record_first_payment_moves_the_ledger_at_its_record_and_another_persons_approval_keeps_its_version_and_event()
    {
        await using var run = await Run.StartAsync();
        var bank = await run.ApprovedBankAccountAsync(CompanyA, "SENTETIK record-first bank");
        await run.FundBankAsync(bank, "2000");
        var recorded = await run.RecordFirstRecordedAsync(bank, "rf-approve");
        Assert.Equal((ExpensePaymentStatus.Recorded, ExpensePaymentRecordApprovalStatusV1.Pending, null, Recorder),
            (recorded.Status, recorded.RecordApproval!.Status, recorded.ApprovedBy, recorded.RecordedBy));
        Assert.Equal(TreasuryBalanceOutcome.Sufficient, (await run.ProtectedBalanceAsync(bank, "749.50")).Outcome);
        Assert.Equal(TreasuryBalanceOutcome.Insufficient, (await run.ProtectedBalanceAsync(bank, "749.51")).Outcome);

        ExpensePaymentCommandResult approved;
        await using (var checker = run.OpenRecordFirst(CompanyA, Approver, RecordFirstDecidedAt))
        {
            approved = await checker.Payments.ApproveRecordedAsync(checker.Context, Key("rf-approve-a"),
                new ApproveRecordedExpensePaymentRequest(recorded.Id, recorded.Version), CancellationToken.None);
        }

        Assert.Equal((CommandOutcome.Succeeded, ExpensePaymentRecordApprovalStatusV1.Approved, Approver, recorded.Version),
            (approved.Outcome, approved.Resource!.RecordApproval!.Status, approved.Resource.ApprovedBy, approved.Resource.Version));
        Assert.Equal(ExpensePaymentRecordApprovals.Approved, await run.ScalarAsync<int>(
            "SELECT RecordApproval FROM finance.ExpensePayments WHERE Id=@id", ("@id", recorded.Id)));
        Assert.Equal(long.Parse(recorded.Version, System.Globalization.CultureInfo.InvariantCulture), await run.ScalarAsync<long>(
            "SELECT Version FROM finance.ExpensePayments WHERE Id=@id", ("@id", recorded.Id)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.ExpensePayments WHERE Id=@id AND ApprovedBy=@a AND RecordedBy=@r AND PreparedBy=@p",
            ("@id", recorded.Id), ("@a", Approver), ("@r", Recorder), ("@p", Preparer)));
        // The approval moves no money: the balance is the record's.
        Assert.Equal(TreasuryBalanceOutcome.Sufficient, (await run.ProtectedBalanceAsync(bank, "749.50")).Outcome);
        Assert.Equal(TreasuryBalanceOutcome.Insufficient, (await run.ProtectedBalanceAsync(bank, "749.51")).Outcome);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ExpensePaymentRejections"));

        // FNS-D224: one event, the record's, naming the recorded (pending) source and the version the payment still has.
        var company = new CompanyContext(); company.Set(CompanyA);
        await using var database = OutboxDatabase(run, company);
        Assert.Equal(1, await database.OutboxMessages.CountAsync(item => item.AggregateId == recorded.Id));
        var delivered = Assert.Single(await new FinanceCreditOutboxEventSourceV1(database, company)
            .ReadAfterAsync(null, 50, CancellationToken.None), item => item.EventType == FinanceFinancialMovementEventsV1.ExpensePaymentRecorded);
        var payload = JsonSerializer.Deserialize<FinanceExpensePaymentRecordedV1>(delivered.PayloadJson,
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.Equal((ExpensePaymentRecordApprovalStatusV1.Pending, null, recorded.Version),
            (payload.Source.RecordApproval!.Status, payload.Source.ApprovedBy, payload.Source.Version));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ExpensePaymentCommands WHERE CommandName=@n",
            ("@n", ExpensePaymentService.ApproveRecordedCommand)));
    }

    [SqlServerFact]
    public async Task A_record_first_rejection_makes_the_employee_payee_owe_the_amount_once_and_brings_nothing_back()
    {
        // FNS-D249 (2a): the rejection books no reversal — the bank balance stays as recorded and the employee payee owes the
        // amount from the rejection day; the save publishes the receivable event and never the earlier counter event.
        await using var run = await Run.StartAsync();
        var bank = await run.ApprovedBankAccountAsync(CompanyA, "SENTETIK record-first bank");
        await run.FundBankAsync(bank, "2000");
        var recorded = await run.RecordFirstRecordedAsync(bank, "rf-reject");
        var request = new RejectRecordedExpensePaymentRequest(recorded.Id, recorded.Version, "SENTETIK yanlis kayit");

        ExpensePaymentCommandResult rejected;
        await using (var checker = run.OpenRecordFirst(CompanyA, Approver, RecordFirstDecidedAt,
                         real => new RejectionDayAnswer(real, TreasuryBalanceOutcome.Unavailable)))
        {
            // No money moves, so even an unreadable rejection-day book does not stop it (no balance is asked).
            rejected = await checker.Payments.RejectRecordedAsync(checker.Context, Key("rf-reject-r"), request, CancellationToken.None);
        }

        Assert.Equal((CommandOutcome.Succeeded, ExpensePaymentRecordApprovalStatusV1.Rejected, (DateOnly?)null,
                (DateOnly?)RecordFirstRejectionDay, null, recorded.Version),
            (rejected.Outcome, rejected.Resource!.RecordApproval!.Status, rejected.Resource.RecordApproval.ReversalOn,
                rejected.Resource.RecordApproval.ReceivableOn, rejected.Resource.ApprovedBy, rejected.Resource.Version));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.ExpensePaymentRejections r JOIN finance.EmployeeAdvances a ON a.Id = r.ReceivableAdvanceId "
            + "JOIN finance.EmployeeAdvanceMovements m ON m.AdvanceId = a.Id "
            + "WHERE r.PaymentId=@id AND r.Disposition=2 AND r.TreasuryAccountId=@bank AND r.AmountText=@amount AND r.OccurredOn=@day "
            + "AND r.RecordedBy=@r AND r.RejectedBy=@a AND a.EmployeeId=@employee AND a.AmountText=@amount AND a.RemainingText=@amount "
            + "AND a.ReceivableSourceKind=2 AND a.ReceivableSourceId=@id AND a.Status=1 AND a.DueOn IS NULL AND a.ApprovedOn=@day "
            + "AND m.Kind=3 AND m.Status=2 AND m.AmountText=@amount AND m.OccurredOn=@day",
            ("@id", recorded.Id), ("@bank", bank), ("@amount", Amount), ("@day", RecordFirstRejectionDay.ToDateTime(TimeOnly.MinValue)),
            ("@r", Recorder), ("@a", Approver), ("@employee", SyntheticExpensePayees.EmployeeId)));
        // Nothing comes back: the balance is the record's.
        Assert.Equal(TreasuryBalanceOutcome.Sufficient, (await run.ProtectedBalanceAsync(bank, "749.50")).Outcome);
        Assert.Equal(TreasuryBalanceOutcome.Insufficient, (await run.ProtectedBalanceAsync(bank, "749.51")).Outcome);

        // The same key replays the same answer; another key finds nothing pending. Still one rejection and one receivable.
        await using (var checker = run.OpenRecordFirst(CompanyA, Approver, RecordFirstDecidedAt.AddHours(1)))
        {
            var replay = await checker.Payments.RejectRecordedAsync(checker.Context, Key("rf-reject-r"), request, CancellationToken.None);
            Assert.True(replay.IsReplay);
            var again = await checker.Payments.RejectRecordedAsync(checker.Context, Key("rf-reject-r2"), request, CancellationToken.None);
            Assert.Equal((CommandOutcome.ValidationFailed, ExpensePaymentService.NotPendingCode),
                (again.Outcome, Assert.Single(again.Issues).Code));
        }

        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ExpensePaymentRejections WHERE PaymentId=@id",
            ("@id", recorded.Id)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.EmployeeAdvances WHERE ReceivableSourceId=@id",
            ("@id", recorded.Id)));
        // The database holds one receivable per rejected payment, whoever writes it.
        var twice = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "INSERT INTO finance.EmployeeAdvances (Id, CompanyId, Version, EmployeeId, CurrencyId, AmountText, RemainingText, Description, "
            + "Purpose, Status, PreparedBy, PreparedAtUtc, LastSavedBy, LastSavedAtUtc, ApprovedBy, ApprovedAtUtc, ApprovedOn, "
            + "ReceivableSourceKind, ReceivableSourceId) SELECT NEWID(), CompanyId, 1, EmployeeId, CurrencyId, AmountText, RemainingText, "
            + "Description, 1, 1, PreparedBy, PreparedAtUtc, LastSavedBy, LastSavedAtUtc, ApprovedBy, ApprovedAtUtc, ApprovedOn, "
            + "ReceivableSourceKind, ReceivableSourceId FROM finance.EmployeeAdvances WHERE ReceivableSourceId=@id", ("@id", recorded.Id)));
        Assert.Equal(2601, twice.Number);
        Assert.Equal(ExpensePaymentRecordApprovals.Rejected, await run.ScalarAsync<int>(
            "SELECT RecordApproval FROM finance.ExpensePayments WHERE Id=@id", ("@id", recorded.Id)));

        // The record's event and the receivable event, both on the recorded version, both readable by the outbox source the
        // dispatcher reads; never the earlier counter event.
        var company = new CompanyContext(); company.Set(CompanyA);
        await using var database = OutboxDatabase(run, company);
        var events = (await new FinanceCreditOutboxEventSourceV1(database, company).ReadAfterAsync(null, 50, CancellationToken.None))
            .Where(item => item.EventType.StartsWith("finance.expense-payment.", StringComparison.Ordinal)).ToList();
        Assert.Equal(2, events.Count);
        Assert.Equal(2, await database.OutboxMessages.CountAsync(item => item.AggregateId == recorded.Id));
        Assert.Single(events, item => item.EventType == FinanceFinancialMovementEventsV1.ExpensePaymentRecorded);
        Assert.DoesNotContain(events, item => item.EventType == FinanceFinancialMovementEventsV1.ExpensePaymentRejectionReversed);
        var counter = Assert.Single(events, item => item.EventType == FinanceFinancialMovementEventsV1.ExpensePaymentRejectedToReceivable);
        var receivable = JsonSerializer.Deserialize<FinanceExpensePaymentRejectedToReceivableV1>(counter.PayloadJson,
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.Equal((counter.EventId, CompanyA, recorded.Id, recorded.Version, SyntheticExpensePayees.Employee, Amount,
                RecordFirstRejectionDay, Approver, "SENTETIK yanlis kayit", ExpensePaymentSourceKind.Bank, bank),
            (receivable.EventId, receivable.CompanyId, receivable.PaymentId, receivable.PaymentVersion, receivable.Payee,
                receivable.Amount, receivable.RejectedOn, receivable.RejectedBy, receivable.Reason,
                receivable.OriginalTreasury.SourceKind, receivable.OriginalTreasury.AccountId));
        Assert.Equal(await run.ScalarAsync<Guid>("SELECT ReceivableAdvanceId FROM finance.ExpensePaymentRejections WHERE PaymentId=@id",
            ("@id", recorded.Id)), receivable.ReceivableAdvanceId);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ExpensePaymentCommands WHERE CommandName=@n",
            ("@n", ExpensePaymentService.RejectRecordedCommand)));
    }

    [SqlServerFact]
    public async Task A_record_first_payment_to_a_party_rejected_after_its_record_is_a_debit_on_its_party_ledger_and_moves_no_cash()
    {
        // FNS-D249 (2a): a party payee owes the amount: the party ledger reads the rejection as its debit row on the rejection
        // day; no employee receivable is opened and the bank balance stays as recorded.
        await using var run = await Run.StartAsync();
        var bank = await run.ApprovedBankAccountAsync(CompanyA, "SENTETIK record-first bank");
        await run.FundBankAsync(bank, "2000");
        ExpensePaymentView draft;
        await using (var maker = run.OpenRecordFirst(CompanyA, Preparer, RecordFirstRecordedAt))
            draft = (await maker.Payments.DraftSaveAsync(maker.Context, Key("rf-party-d"), Draft(bank) with
            {
                Preparation = Draft(bank).Preparation with { Payee = SyntheticExpensePayees.Party },
            }, CancellationToken.None)).Resource!;
        ExpensePaymentView recorded;
        await using (var recorder = run.OpenRecordFirst(CompanyA, Recorder, RecordFirstRecordedAt))
            recorded = (await recorder.Payments.RecordAsync(recorder.Context, Key("rf-party-r"),
                new RecordExpensePaymentRequest(draft.Id, draft.Version, PaymentConfirmed: true), CancellationToken.None)).Resource!;
        await using (var checker = run.OpenRecordFirst(CompanyA, Approver, RecordFirstDecidedAt))
        {
            var rejected = await checker.Payments.RejectRecordedAsync(checker.Context, Key("rf-party-n"),
                new RejectRecordedExpensePaymentRequest(recorded.Id, recorded.Version, "SENTETIK ret"), CancellationToken.None);
            Assert.Equal((CommandOutcome.Succeeded, SyntheticExpensePayees.Party), (rejected.Outcome, rejected.Resource!.Preparation.Payee));
        }

        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.ExpensePaymentRejections r JOIN finance.ExpensePayments p ON p.Id = r.PaymentId "
            + "WHERE r.PaymentId=@id AND r.Disposition=2 AND r.ReceivableAdvanceId IS NULL AND p.PayeeKind=2 AND p.PayeePartyId=@party "
            + "AND p.PayeePartyAccountId=@account AND p.PayeeEmployeeId IS NULL",
            ("@id", recorded.Id), ("@party", SyntheticExpensePayees.PartyId), ("@account", SyntheticExpensePayees.PartyAccountId)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.EmployeeAdvances"));
        Assert.Equal(TreasuryBalanceOutcome.Insufficient, (await run.ProtectedBalanceAsync(bank, "749.51")).Outcome);
        // The party ledger's own fact query (the payee's party and account) finds exactly this rejection.
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.ExpensePaymentRejections r JOIN finance.ExpensePayments p ON r.PaymentId = p.Id "
            + "WHERE r.Disposition = 2 AND p.PayeeKind = 2 AND p.PayeePartyId=@party AND p.PayeePartyAccountId=@account",
            ("@party", SyntheticExpensePayees.PartyId), ("@account", SyntheticExpensePayees.PartyAccountId)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutboxMessages WHERE AggregateId=@id AND EventType=@t "
            + "AND JSON_VALUE(PayloadJson, '$.payee.kind') = N'Party' AND JSON_VALUE(PayloadJson, '$.receivableAdvanceId') IS NULL",
            ("@id", recorded.Id), ("@t", FinanceFinancialMovementEventsV1.ExpensePaymentRejectedToReceivable)));

        // inceleme: the party ledger itself (a dated range, through the service on real SQL) lists the rejection as one debit
        // row of its day and counts it in the balance; outside the range it is not listed.
        await using (var reader = run.OpenRecordFirst(CompanyA, Approver, RecordFirstDecidedAt))
        {
            var company = new CompanyContext(); company.Set(CompanyA);
            var service = new PartyLedgerService(reader.Db, company, new FixedCurrentUser(Approver, CompanyA), new SyntheticPermissions());
            var rejectedOn = await run.ScalarAsync<DateTime>("SELECT CONVERT(datetime2, OccurredOn) FROM finance.ExpensePaymentRejections WHERE PaymentId=@id",
                ("@id", recorded.Id));
            var day = DateOnly.FromDateTime(rejectedOn);
            var ledger = await service.ReadAuthorizedAsync(reader.Context, new PartyLedgerRequest(SyntheticExpensePayees.PartyId,
                SyntheticExpensePayees.PartyAccountId, day.AddDays(-30), day.AddDays(30)), CancellationToken.None);
            Assert.Equal(PartyLedgerOutcome.Found, ledger.Outcome);
            var entry = Assert.Single(Assert.Single(ledger.Ledger!.Currencies).Entries);
            Assert.Equal((PartyLedgerEntryKind.ExpensePaymentReceivable, day), (entry.Kind, entry.OccurredOn));
            var outside = await service.ReadAuthorizedAsync(reader.Context, new PartyLedgerRequest(SyntheticExpensePayees.PartyId,
                SyntheticExpensePayees.PartyAccountId, day.AddDays(1), day.AddDays(30)), CancellationToken.None);
            Assert.Equal(PartyLedgerOutcome.Found, outside.Outcome);
            Assert.DoesNotContain(outside.Ledger!.Currencies.SelectMany(x => x.Entries), x => x.Kind == PartyLedgerEntryKind.ExpensePaymentReceivable);
        }

        // The database refuses a payee that names both sides or misses its account.
        var mixed = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "UPDATE finance.ExpensePayments SET PayeeEmployeeId = NEWID() WHERE Id=@id", ("@id", recorded.Id)));
        Assert.Contains("CK_ExpensePayments_Payee", mixed.Message, StringComparison.Ordinal);
    }

    [SqlServerFact]
    public async Task A_payment_recorded_before_fns_d249_without_a_payee_waits_and_its_rejection_writes_nothing()
    {
        // FNS-D249 (2a): no payee was named before FNS-D249; whom the amount would be owed by is not guessed — the rejection
        // waits (refused, nothing written), and a new draft or record without a payee is refused too.
        await using var run = await Run.StartAsync();
        var bank = await run.ApprovedBankAccountAsync(CompanyA, "SENTETIK record-first bank");
        await run.FundBankAsync(bank, "2000");
        var recorded = await run.RecordFirstRecordedAsync(bank, "rf-legacy");
        await run.ExecuteAsync("UPDATE finance.ExpensePayments SET PayeeKind = NULL, PayeeEmployeeId = NULL WHERE Id=@id", ("@id", recorded.Id));
        var events = await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutboxMessages");

        await using (var checker = run.OpenRecordFirst(CompanyA, Approver, RecordFirstDecidedAt))
        {
            var refused = await checker.Payments.RejectRecordedAsync(checker.Context, Key("rf-legacy-n"),
                new RejectRecordedExpensePaymentRequest(recorded.Id, recorded.Version, "SENTETIK ret"), CancellationToken.None);
            Assert.Equal((CommandOutcome.ValidationFailed, ExpensePaymentService.PayeeRequiredCode),
                (refused.Outcome, Assert.Single(refused.Issues).Code));
        }
        await using (var maker = run.OpenRecordFirst(CompanyA, Preparer, RecordFirstRecordedAt))
        {
            var noPayee = await maker.Payments.DraftSaveAsync(maker.Context, Key("rf-legacy-nopayee"), Draft(bank) with
            {
                Preparation = Draft(bank).Preparation with { Payee = null },
            }, CancellationToken.None);
            Assert.Equal((CommandOutcome.ValidationFailed, ExpensePaymentService.PayeeRequiredCode),
                (noPayee.Outcome, string.Join(",", noPayee.Issues.Select(issue => issue.Code))));
        }

        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ExpensePaymentRejections"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.EmployeeAdvances"));
        Assert.Equal(ExpensePaymentRecordApprovals.Pending, await run.ScalarAsync<int>(
            "SELECT RecordApproval FROM finance.ExpensePayments WHERE Id=@id", ("@id", recorded.Id)));
        Assert.Equal(events, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutboxMessages"));
    }

    [SqlServerFact]
    public async Task The_receivable_migration_down_refuses_while_a_payee_or_a_receivable_exists()
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddExpensePaymentRejectionReceivables().DownOperations[0]).Sql;
        var bank = await run.ApprovedBankAccountAsync(CompanyA, "SENTETIK record-first bank");
        await run.FundBankAsync(bank, "2000");
        await run.ExecuteAsync(guard);

        var recorded = await run.RecordFirstRecordedAsync(bank, "rf-d249-down");
        var payee = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard));
        Assert.Equal(ReceivableDownGuardNumber, payee.Number);
        await using (var checker = run.OpenRecordFirst(CompanyA, Approver, RecordFirstDecidedAt))
            Assert.Equal(CommandOutcome.Succeeded, (await checker.Payments.RejectRecordedAsync(checker.Context, Key("rf-d249-down-n"),
                new RejectRecordedExpensePaymentRequest(recorded.Id, recorded.Version, "SENTETIK ret"), CancellationToken.None)).Outcome);
        // Without the payee the receivable, its row and its opening still hold the guard.
        await run.ExecuteAsync("UPDATE finance.ExpensePayments SET PayeeKind = NULL, PayeeEmployeeId = NULL WHERE Id=@id", ("@id", recorded.Id));
        Assert.Equal(ReceivableDownGuardNumber, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ExpensePaymentRejections WHERE Disposition = 2"));
    }

    [SqlServerFact]
    public async Task The_recorder_and_the_preparer_cannot_decide_a_record_first_payment_in_the_service_or_the_database()
    {
        await using var run = await Run.StartAsync();
        var bank = await run.ApprovedBankAccountAsync(CompanyA, "SENTETIK record-first bank");
        await run.FundBankAsync(bank, "2000");
        var recorded = await run.RecordFirstRecordedAsync(bank, "rf-self");

        await using (var self = run.OpenRecordFirst(CompanyA, Recorder, RecordFirstDecidedAt))
        {
            var approve = await self.Payments.ApproveRecordedAsync(self.Context, Key("rf-self-a"),
                new ApproveRecordedExpensePaymentRequest(recorded.Id, recorded.Version), CancellationToken.None);
            var reject = await self.Payments.RejectRecordedAsync(self.Context, Key("rf-self-r"),
                new RejectRecordedExpensePaymentRequest(recorded.Id, recorded.Version, "SENTETIK ret"), CancellationToken.None);
            Assert.Equal(ExpensePaymentService.DeciderIsRecorderCode, Assert.Single(approve.Issues).Code);
            Assert.Equal(ExpensePaymentService.DeciderIsRecorderCode, Assert.Single(reject.Issues).Code);
        }

        await using (var preparer = run.OpenRecordFirst(CompanyA, Preparer, RecordFirstDecidedAt))
        {
            var approve = await preparer.Payments.ApproveRecordedAsync(preparer.Context, Key("rf-preparer-a"),
                new ApproveRecordedExpensePaymentRequest(recorded.Id, recorded.Version), CancellationToken.None);
            Assert.Equal("payment_approval_invalid", Assert.Single(approve.Issues).Code);
        }

        // A writer going around the service: CK_ExpensePayments_Status refuses the recorder or the preparer as the approver.
        foreach (var column in new[] { "RecordedBy", "PreparedBy" })
        {
            var error = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
                $"UPDATE finance.ExpensePayments SET RecordApproval=2, ApprovedBy={column}, ApprovedAtUtc=SYSDATETIMEOFFSET() WHERE Id=@id",
                ("@id", recorded.Id)));
            Assert.Equal(CheckConstraintViolation, error.Number);
            Assert.Contains("CK_ExpensePayments_Status", error.Message, StringComparison.Ordinal);
        }

        // CK_ExpensePaymentRejections_Shape refuses the recorder as the rejecter (BIN2). The preparer as the rejecter has no
        // database column to compare; the service refuses it (FNS-D204/FNS-D118 reviser rule).
        var shape = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "INSERT INTO finance.ExpensePaymentRejections (Id, CompanyId, PaymentId, SourceKind, TreasuryAccountId, CurrencyId, "
            + "AmountText, OccurredOn, Reason, RecordedBy, RejectedBy, RejectedAtUtc, CorrelationId) "
            + "SELECT NEWID(), CompanyId, Id, SourceKind, TreasuryAccountId, CurrencyId, AmountText, @day, N'SENTETIK ret', "
            + "RecordedBy, RecordedBy, SYSDATETIMEOFFSET(), N'SENTETIK-correlation' FROM finance.ExpensePayments WHERE Id=@id",
            ("@id", recorded.Id), ("@day", RecordFirstRejectionDay.ToDateTime(TimeOnly.MinValue))));
        Assert.Equal(CheckConstraintViolation, shape.Number);
        Assert.Contains("CK_ExpensePaymentRejections_Shape", shape.Message, StringComparison.Ordinal);

        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.ExpensePayments WHERE Id=@id AND RecordApproval=1 AND ApprovedBy IS NULL",
            ("@id", recorded.Id)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ExpensePaymentRejections"));
    }

    [SqlServerFact]
    public async Task The_preparer_and_a_reviser_of_the_draft_cannot_reject_and_the_reviser_cannot_approve_and_no_reversal_is_written()
    {
        // #1505 review (ExpensePaymentService.RecordApproval.cs, FNS-D231/FNS-D233/FNS-D118): everyone on the preparer's side of
        // the draft is excluded from the after-record decision, the rejection too. Only a different person's rejection reverses.
        const string Reviser = "SENTETIK-record-first-reviser";
        await using var run = await Run.StartAsync();
        var bank = await run.ApprovedBankAccountAsync(CompanyA, "SENTETIK record-first bank");
        await run.FundBankAsync(bank, "2000");
        ExpensePaymentView draft;
        await using (var maker = run.OpenRecordFirst(CompanyA, Preparer, RecordFirstRecordedAt))
            draft = (await maker.Payments.DraftSaveAsync(maker.Context, Key("rf-rev-d"), Draft(bank), CancellationToken.None)).Resource!;
        await using (var editor = run.OpenRecordFirst(CompanyA, Reviser, RecordFirstRecordedAt))
        {
            var revised = await editor.Payments.DraftSaveAsync(editor.Context, Key("rf-rev-e"),
                Draft(bank, "SENTETIK duzeltme") with { PaymentId = draft.Id, ExpectedVersion = draft.Version }, CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, revised.Outcome);
            draft = revised.Resource!;
        }
        ExpensePaymentView recorded;
        await using (var recorder = run.OpenRecordFirst(CompanyA, Recorder, RecordFirstRecordedAt))
        {
            var result = await recorder.Payments.RecordAsync(recorder.Context, Key("rf-rev-r"),
                new RecordExpensePaymentRequest(draft.Id, draft.Version, PaymentConfirmed: true), CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, result.Outcome);
            recorded = result.Resource!;
        }
        var events = await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutboxMessages");

        foreach (var actor in new[] { Preparer, Reviser })
        {
            await using var scope = run.OpenRecordFirst(CompanyA, actor, RecordFirstDecidedAt);
            var reject = await scope.Payments.RejectRecordedAsync(scope.Context, Key($"rf-rev-{actor}-n"),
                new RejectRecordedExpensePaymentRequest(recorded.Id, recorded.Version, "SENTETIK ret"), CancellationToken.None);
            Assert.Equal((CommandOutcome.ValidationFailed, "payment_approval_invalid"), (reject.Outcome, Assert.Single(reject.Issues).Code));
        }
        await using (var reviser = run.OpenRecordFirst(CompanyA, Reviser, RecordFirstDecidedAt))
        {
            var approve = await reviser.Payments.ApproveRecordedAsync(reviser.Context, Key("rf-rev-reviser-a"),
                new ApproveRecordedExpensePaymentRequest(recorded.Id, recorded.Version), CancellationToken.None);
            Assert.Equal((CommandOutcome.ValidationFailed, "payment_approval_invalid"), (approve.Outcome, Assert.Single(approve.Issues).Code));
        }
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.ExpensePayments WHERE Id=@id AND RecordApproval=1 AND ApprovedBy IS NULL", ("@id", recorded.Id)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ExpensePaymentRejections"));
        Assert.Equal(events, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutboxMessages"));

        // A different person rejects it: exactly one reversal, so the refusals above were the people rule.
        await using (var other = run.OpenRecordFirst(CompanyA, Approver, RecordFirstDecidedAt))
            Assert.Equal(CommandOutcome.Succeeded, (await other.Payments.RejectRecordedAsync(other.Context, Key("rf-rev-other-n"),
                new RejectRecordedExpensePaymentRequest(recorded.Id, recorded.Version, "SENTETIK ret"), CancellationToken.None)).Outcome);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ExpensePaymentRejections"));
    }

    [SqlServerFact]
    public async Task The_record_approval_down_refuses_while_a_record_first_payment_or_a_rejection_exists()
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddExpensePaymentRecordApproval().DownOperations[0]).Sql;
        var bank = await run.ApprovedBankAccountAsync(CompanyA, "SENTETIK record-first bank");
        await run.FundBankAsync(bank, "2000");

        // An empty store and a legacy (approve-then-record) draft pass the guard: nothing record-first would be lost.
        await run.ExecuteAsync(guard);
        await run.DraftAsync(CompanyA, bank, "rf-down-legacy");
        await run.ExecuteAsync(guard);

        var recorded = await run.RecordFirstRecordedAsync(bank, "rf-down");
        var pending = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard));
        Assert.Equal(RecordFirstDownGuardNumber, pending.Number);

        await using (var checker = run.OpenRecordFirst(CompanyA, Approver, RecordFirstDecidedAt))
        {
            var rejected = await checker.Payments.RejectRecordedAsync(checker.Context, Key("rf-down-r"),
                new RejectRecordedExpensePaymentRequest(recorded.Id, recorded.Version, "SENTETIK ret"), CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, rejected.Outcome);
        }

        var rejection = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard));
        Assert.Equal(RejectionDownGuardNumber, rejection.Number);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ExpensePaymentRejections"));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.ExpensePayments WHERE RecordApproval IS NOT NULL"));
    }

    /// <summary>Forwards the record's check to the real ledger guard and answers the rejection day's check with a fixed outcome.</summary>
    private sealed class RejectionDayAnswer(IFinanceTreasuryBalanceGuard real, TreasuryBalanceOutcome outcome)
        : IFinanceTreasuryBalanceGuard
    {
        public Task<TreasuryBalanceAnswer> CheckOutgoingAsync(FinanceContext context, ExpensePaymentSourceKind kind,
            Guid accountId, MoneyText money, CancellationToken cancellationToken) =>
            real.CheckOutgoingAsync(context, kind, accountId, money, cancellationToken);

        public Task<TreasuryBalanceAnswer> CheckOutgoingOnAsync(FinanceContext context, ExpensePaymentSourceKind kind,
            Guid accountId, MoneyText money, DateOnly day, CancellationToken cancellationToken) =>
            Task.FromResult(new TreasuryBalanceAnswer(outcome, outcome == TreasuryBalanceOutcome.Insufficient
                ? TreasuryBalanceAnswer.InsufficientCode : TreasuryBalanceAnswer.UnavailableCode));
    }

    private sealed class FixedRecordFirstClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed partial class Run
    {
        /// <summary>
        /// The record-first scope: the real internal ledger guard, Audit's real save interceptor and NO legacy-drafts
        /// interceptor, so a new draft keeps the record-first marker. The clock is fixed for the scope.
        /// </summary>
        public Scope OpenRecordFirst(Guid company, string actor, DateTimeOffset now,
            Func<IFinanceTreasuryBalanceGuard, IFinanceTreasuryBalanceGuard>? decorate = null)
        {
            var companyContext = new CompanyContext(); companyContext.Set(company);
            var collector = new AuditEventCollector();
            var db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
                .UseSqlServer(Factory.DatabaseConnectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", FinanceDbContext.Schema))
                .AddInterceptors(new AuditSaveChangesInterceptor(collector, companyContext)).Options, companyContext);
            IFinanceTreasuryBalanceGuard guard = new InternalLedgerTreasuryBalanceGuard(db, companyContext);
            var service = new ExpensePaymentService(db, companyContext, new FixedCurrentUser(actor, company), new SyntheticPermissions(),
                new SingleExpenseItemCatalog(), decorate?.Invoke(guard) ?? guard, new SyntheticSettings(company),
                new SyntheticOpenPeriod(), collector, new ExpensePaymentBinding(FinanceMoneyOperations.ExpensePaymentV1),
                new ExpensePaymentAuditEnvelopes(Envelope(FinancePermissionNames.ExpensePaymentDraftSave),
                    Envelope(FinancePermissionNames.ExpensePaymentApprove), Envelope(FinancePermissionNames.ExpensePaymentRecord)),
                new FixedRecordFirstClock(now), documentNumbers: new SyntheticFinanceRecordNumbers(),
                bankEvidence: new SyntheticFinanceBankEvidence(), payeeParties: SyntheticExpensePayees.Instance, payeeEmployees: SyntheticExpensePayees.Instance);
            return new Scope(db, service, new FinanceContext(company, actor, Correlation, null));
        }

        /// <summary>The preparer saves a record-first draft and the recorder records it (FNS-D11 on the real ledger).</summary>
        public async Task<ExpensePaymentView> RecordFirstRecordedAsync(Guid bank, string key)
        {
            ExpensePaymentView draft;
            await using (var maker = OpenRecordFirst(CompanyA, Preparer, RecordFirstRecordedAt))
            {
                var saved = await maker.Payments.DraftSaveAsync(maker.Context, Key(key + "-d"), Draft(bank), CancellationToken.None);
                Assert.Equal(CommandOutcome.Succeeded, saved.Outcome);
                draft = saved.Resource!;
            }

            Assert.Equal(ExpensePaymentRecordApprovalStatusV1.AwaitingRecord, draft.RecordApproval!.Status);
            Assert.Equal(ExpensePaymentRecordApprovals.AwaitingRecord, await ScalarAsync<int>(
                "SELECT RecordApproval FROM finance.ExpensePayments WHERE Id=@id", ("@id", draft.Id)));
            await using var recorder = OpenRecordFirst(CompanyA, Recorder, RecordFirstRecordedAt);
            var recorded = await recorder.Payments.RecordAsync(recorder.Context, Key(key + "-r"),
                new RecordExpensePaymentRequest(draft.Id, draft.Version, PaymentConfirmed: true), CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, recorded.Outcome);
            return recorded.Resource!;
        }
    }
}
