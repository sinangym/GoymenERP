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
/// FNS-D208, FNS-D213, FNS-D215 on real SQL Server: a virman recorded first and rejected by another person writes its reversal
/// on the rejection day inside the SERIALIZABLE treasury transaction, under the real internal ledger guard; a reversal the
/// target account can no longer cover is refused; a permission lost before the commit rolls the whole rejection back; the
/// database refuses a decider who is the recorder and a second decision; the migration's Down refuses while data exists.
/// Permission, period and settings ports are synthetic; the ledger, the transaction and the constraints are real.
/// </summary>
public sealed partial class FinanceExpensePaymentSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_rejected_virman_reverses_both_legs_on_the_rejection_day_and_a_target_that_already_paid_out_refuses()
    {
        await using var run = await Run.StartAsync();
        var first = await run.ApprovedBankAccountAsync(CompanyA, "SENTETIK virman A");
        var second = await run.ApprovedBankAccountAsync(CompanyA, "SENTETIK virman B");
        await run.FundBankAsync(first, "1000");
        var forward = await run.RecordVirmanAsync(first, second, "100.00", "virman-forward");
        var back = await run.RecordVirmanAsync(second, first, "100.00", "virman-back");

        // B received 100 and paid it back: rejecting the forward virman would take 100 out of B, which holds nothing.
        await using (var checker = run.OpenTransferApprovals(Approver))
        {
            var refused = await checker.Service.RejectAsync(checker.Context, Key("reject-forward-1"),
                new(forward.Id, forward.Version, "SENTETIK"), CancellationToken.None);
            Assert.Equal((CommandOutcome.ValidationFailed, "targetMoney.amount", TreasuryBalanceAnswer.InsufficientCode),
                (refused.Outcome, Assert.Single(refused.Issues).Field, refused.Issues[0].Code));
        }
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CashTransferDecisions"));

        // Rejecting the way back first returns B's 100; then the forward virman can be rejected as well.
        await using (var checker = run.OpenTransferApprovals(Approver))
        {
            var backRejected = await checker.Service.RejectAsync(checker.Context, Key("reject-back"),
                new(back.Id, back.Version, "SENTETIK"), CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, backRejected.Outcome);
        }
        await using (var checker = run.OpenTransferApprovals(Approver))
        {
            var forwardRejected = await checker.Service.RejectAsync(checker.Context, Key("reject-forward-2"),
                new(forward.Id, forward.Version, "SENTETIK"), CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, forwardRejected.Outcome);
            Assert.True(FinanceBusinessDayProbe.Today(out var today));
            Assert.Equal(today, forwardRejected.Resource!.Approval!.ReversalOccurredOn);
        }

        Assert.Equal(2, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.CashTransferDecisions WHERE Decision = 3 AND ReversalOccurredOn IS NOT NULL"));
        // The transfers stay on their own day. FNS-D220: each kept its recorded event (version 1) and each rejection added its
        // counter event (version 2) in the save that booked the reversal; the refused first attempt added none.
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CashTransfers WHERE OccurredOn = @day",
            ("@day", OccurredOn.ToDateTime(TimeOnly.MinValue))));
        Assert.Equal(2, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OutboxMessages WHERE EventType = N'finance.cash-transfer.recorded.v1' AND AggregateVersion = 1"));
        Assert.Equal(2, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OutboxMessages WHERE EventType = N'finance.cash-transfer.rejection-reversed.v1' AND AggregateVersion = 2"));
        // A holds its funded 1000 again and B nothing: B cannot pay one kurus.
        await using var probe = run.OpenTransferApprovals(Approver);
        Assert.Equal(TreasuryBalanceOutcome.Sufficient, await probe.CheckAsync(first, "1000"));
        Assert.Equal(TreasuryBalanceOutcome.Insufficient, await probe.CheckAsync(first, "1000.01"));
        Assert.Equal(TreasuryBalanceOutcome.Insufficient, await probe.CheckAsync(second, "0.01"));
    }

    [SqlServerFact]
    public async Task A_rejected_currency_exchange_mirrors_both_legs_at_the_recorded_rate_and_counters_its_approved_book_value()
    {
        // FNS-D221/D223: the exchange waits as well; its rejection turns the recorded legs, rate and TL references around
        // exactly (no exchange difference), writes the counter record of its approved book value (the original stays) and
        // publishes one counter event naming that book value.
        await using var run = await Run.StartAsync();
        var recorded = await run.RecordBookValueExchangeAsync();
        Assert.Equal(CashTransferApprovalStatusV1.Pending, recorded.Approval!.Status);
        var source = recorded.Preparation.SourceAccountId;
        var target = recorded.Preparation.TargetAccountId;
        Assert.Equal(TreasuryBalanceOutcome.Insufficient, (await run.ExchangeBalanceAsync(source, ExchangeUsd, "50.01")).Outcome);
        CashExchangeBookValueViewV1 approved;
        await using (var maker = run.OpenBookValue("SENTETIK-book-maker"))
            approved = (await maker.Service.ProposeAsync(maker.Context, Key("reject-book"), BookRequest(recorded), default)).Resource!;
        await using (var bookChecker = run.OpenBookValue("SENTETIK-book-checker"))
            approved = (await bookChecker.Service.DecideAsync(bookChecker.Context, Key("reject-book-approve"),
                new(approved.Id, "1", true, null), default)).Resource!;
        Assert.Equal(CashExchangeBookValueStatusV1.Approved, approved.Status);

        CashTransferView rejected;
        await using (var checker = run.OpenTransferApprovals(Approver))
        {
            var result = await checker.Service.RejectAsync(checker.Context, Key("exchange-reject"),
                new(recorded.Id, recorded.Version, "SENTETIK yanlış kur"), CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, result.Outcome);
            rejected = result.Resource!;
        }
        Assert.Equal((CashTransferApprovalStatusV1.Rejected, recorded.Version, recorded.Exchange, recorded.Preparation),
            (rejected.Approval!.Status, rejected.Version, rejected.Exchange, rejected.Preparation));

        // The source holds its 150 USD again and the target its 0 TRY.
        Assert.Equal(TreasuryBalanceOutcome.Sufficient, (await run.ExchangeBalanceAsync(source, ExchangeUsd, "150")).Outcome);
        Assert.Equal(TreasuryBalanceOutcome.Insufficient, (await run.ExchangeBalanceAsync(target, ExchangeTry, "0.01")).Outcome);
        // The approved book value stays; its counter record names it and the rejection.
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.CashExchangeBookValueDecisions WHERE ProposalId = @id AND Approved = 1", ("@id", approved.Id)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.CashExchangeBookValueReversals r JOIN finance.CashTransferDecisions d "
            + "ON d.Id = r.TransferDecisionId AND d.TransferId = r.TransferId WHERE r.ProposalId = @id AND d.Decision = 3 "
            + "AND r.ReversalOccurredOn = d.ReversalOccurredOn AND r.ReversedBy = d.DecidedBy", ("@id", approved.Id)));
        var owner = new CompanyContext(); owner.Set(CompanyA);
        await using var verify = OutboxDatabase(run, owner);
        var events = await verify.OutboxMessages.Where(row => row.AggregateId == recorded.Id)
            .OrderBy(row => row.AggregateVersion).ToListAsync();
        Assert.Equal([(FinanceFinancialMovementEventsV1.CashExchangeRecorded, 1L),
                (FinanceFinancialMovementEventsV1.CashExchangeRejectionReversed, 2L)],
            events.Select(row => (row.EventType, row.AggregateVersion)));
        var counter = System.Text.Json.JsonSerializer.Deserialize<FinanceCashExchangeRejectionReversedV1>(events[1].PayloadJson,
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))!;
        Assert.Equal(recorded.Exchange, counter.Source.Exchange);
        Assert.Equal(recorded.Preparation, counter.Source.Preparation);
        Assert.Equal(approved, counter.ReversedBookValue);
    }

    [SqlServerFact]
    public async Task A_rejected_currency_exchange_closes_its_pending_book_value_proposal_and_takes_no_new_one()
    {
        // FNS-D226: the pending proposal closes in the rejection's save ("işlem reddedildi"), cannot be approved, and the
        // rejected exchange takes no new proposal. The workspace shows the rejection.
        await using var run = await Run.StartAsync();
        var recorded = await run.RecordBookValueExchangeAsync();
        CashExchangeBookValueViewV1 pending;
        await using (var maker = run.OpenBookValue("SENTETIK-book-maker"))
            pending = (await maker.Service.ProposeAsync(maker.Context, Key("closed-book"), BookRequest(recorded), default)).Resource!;

        await using (var checker = run.OpenTransferApprovals(Approver))
            Assert.Equal(CommandOutcome.Succeeded, (await checker.Service.RejectAsync(checker.Context, Key("closed-reject"),
                new(recorded.Id, recorded.Version, "SENTETIK yanlış kur"), CancellationToken.None)).Outcome);

        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.CashExchangeBookValueDecisions WHERE ProposalId = @id AND Approved = 0 "
            + "AND Reason = N'işlem reddedildi' AND DecidedBy = @rejecter", ("@id", pending.Id), ("@rejecter", Approver)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.CashExchangeBookValueReversals WHERE ProposalId = @id AND BookValueApproved = 0",
            ("@id", pending.Id)));
        await using (var bookChecker = run.OpenBookValue("SENTETIK-book-checker"))
        {
            var approve = await bookChecker.Service.DecideAsync(bookChecker.Context, Key("closed-approve"),
                new(pending.Id, "1", true, null), default);
            Assert.Equal((CommandOutcome.VersionConflict, "cash_exchange_book_value_decided"), (approve.Outcome, approve.Code));
            var workspace = (await bookChecker.Service.GetAsync(bookChecker.Context, recorded.Id, default)).Resource!;
            Assert.Equal(CashTransferApprovalStatusV1.Rejected, workspace.Transfer.Approval!.Status);
            Assert.Equal((CashExchangeBookValueStatusV1.Rejected, "işlem reddedildi"),
                (Assert.Single(workspace.Proposals).Status, workspace.Proposals[0].DecisionReason));
        }
        await using (var maker = run.OpenBookValue("SENTETIK-book-maker"))
        {
            var again = await maker.Service.ProposeAsync(maker.Context, Key("closed-again"), BookRequest(recorded), default);
            Assert.Equal((CommandOutcome.VersionConflict, CashExchangeBookValueServiceV1.TransferRejectedCode), (again.Outcome, again.Code));
        }
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OutboxMessages WHERE EventType = N'finance.cash-exchange.book-value-approved.v1'"));
    }

    [SqlServerFact]
    public async Task The_database_ties_book_value_closures_and_counter_records_to_a_rejection_and_the_book_value_outcome()
    {
        // #1441 review: the relaxed book value checker and the composite keys, written straight to the database.
        await using var run = await Run.StartAsync();
        const string transferDecision = """
            INSERT INTO finance.CashTransferDecisions
                (Id, CompanyId, TransferId, Decision, RecordedBy, DecidedBy, DecidedAtUtc, ReversalOccurredOn, Reason, CorrelationId,
                 TransferRequiresApproval)
            SELECT @id, CompanyId, Id, @decision, RecordedBy, @decider, SYSUTCDATETIME(),
                CASE WHEN @decision = 3 THEN CAST(SYSUTCDATETIME() AS date) END, CASE WHEN @decision = 3 THEN N'SENTETIK' END,
                N'SENTETIK', 1
            FROM finance.CashTransfers WHERE Id = @transfer
            """;
        const string counter = """
            INSERT INTO finance.CashExchangeBookValueReversals
                (CompanyId, ProposalId, TransferId, TransferDecisionId, TransferDecision, BookValueApproved, ReversalOccurredOn,
                 ReversedBy, ReversedAtUtc, CorrelationId)
            VALUES (@company, @proposal, @transfer, @decision, 3, @approved, CAST(SYSUTCDATETIME() AS date), N'SENTETIK',
                SYSUTCDATETIME(), N'SENTETIK')
            """;
        const string preparerDecision = """
            INSERT INTO finance.CashExchangeBookValueDecisions
                (CompanyId, ProposalId, TransferId, Approved, PreparedBy, DecidedBy, DecidedAtUtc, Reason)
            SELECT CompanyId, Id, TransferId, @approved, PreparedBy, PreparedBy, SYSUTCDATETIME(),
                CASE WHEN @approved = 1 THEN NULL ELSE @reason END
            FROM finance.CashExchangeBookValueProposals WHERE Id = @proposal
            """;
        async Task Refused(string constraint, string sql, params (string Name, object Value)[] parameters)
        {
            var error = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(sql, parameters));
            Assert.Equal(547, error.Number);
            Assert.Contains(constraint, error.Message, StringComparison.Ordinal);
        }

        // An approved exchange: its approved book value cannot be countered by an approval decision.
        var approvedExchange = await run.RecordBookValueExchangeAsync("ties-approved");
        CashExchangeBookValueViewV1 approvedBook;
        await using (var maker = run.OpenBookValue("SENTETIK-book-maker"))
            approvedBook = (await maker.Service.ProposeAsync(maker.Context, Key("ties-book-1"), BookRequest(approvedExchange), default)).Resource!;
        await using (var bookChecker = run.OpenBookValue("SENTETIK-book-checker"))
            Assert.Equal(CommandOutcome.Succeeded, (await bookChecker.Service.DecideAsync(bookChecker.Context, Key("ties-book-1-ok"),
                new(approvedBook.Id, "1", true, null), default)).Outcome);
        var approval = Guid.NewGuid();
        await run.ExecuteAsync(transferDecision, ("@id", approval), ("@decision", 2), ("@decider", Approver),
            ("@transfer", approvedExchange.Id));
        await Refused("FK_CashExchangeBookValueReversals_TransferRejection", counter, ("@company", CompanyA),
            ("@proposal", approvedBook.Id), ("@transfer", approvedExchange.Id), ("@decision", approval), ("@approved", true));

        // A transfer recorded before the rule (RequiresApproval = 0) takes no decision.
        var legacy = Guid.NewGuid();
        await run.ExecuteAsync("""
            SELECT * INTO #legacy FROM finance.CashTransfers WHERE Id = @transfer;
            UPDATE #legacy SET Id = @legacy, RequiresApproval = 0, DocumentNumber = NULL, DocumentNumberFormatVersion = NULL;
            INSERT INTO finance.CashTransfers SELECT * FROM #legacy;
            """, ("@transfer", approvedExchange.Id), ("@legacy", legacy));
        await Refused("FK_CashTransferDecisions_CashTransfers_Transfer", transferDecision, ("@id", Guid.NewGuid()),
            ("@decision", 2), ("@decider", Approver), ("@transfer", legacy));

        // A rejected exchange with a pending proposal: only the exact closure may carry its preparer.
        var rejectedExchange = await run.RecordBookValueExchangeAsync("ties-rejected");
        CashExchangeBookValueViewV1 pending;
        await using (var maker = run.OpenBookValue("SENTETIK-book-maker"))
            pending = (await maker.Service.ProposeAsync(maker.Context, Key("ties-book-2"), BookRequest(rejectedExchange), default)).Resource!;
        foreach (var (approved, reason) in new[] { (true, "işlem reddedildi"), (false, "İşlem reddedildi"),
                     (false, "işlem reddedildi "), (false, "SENTETIK başka gerekçe") })
            await Refused("CK_CashExchangeBookValueDecisions_Checker", preparerDecision, ("@proposal", pending.Id),
                ("@approved", approved), ("@reason", reason));
        await run.ExecuteAsync(preparerDecision, ("@proposal", pending.Id), ("@approved", false), ("@reason", "işlem reddedildi"));
        var rejection = Guid.NewGuid();
        await run.ExecuteAsync(transferDecision, ("@id", rejection), ("@decision", 3), ("@decider", Approver),
            ("@transfer", rejectedExchange.Id));
        // The counter row must name the book value decision's own outcome (closed, not approved).
        await Refused("FK_CashExchangeBookValueReversals_BookValueDecision", counter, ("@company", CompanyA),
            ("@proposal", pending.Id), ("@transfer", rejectedExchange.Id), ("@decision", rejection), ("@approved", true));
        await run.ExecuteAsync(counter, ("@company", CompanyA), ("@proposal", pending.Id), ("@transfer", rejectedExchange.Id),
            ("@decision", rejection), ("@approved", false));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CashExchangeBookValueReversals"));
    }

    [SqlServerFact]
    public async Task A_permission_lost_during_the_virman_rejection_save_rolls_back_the_reversal_and_the_stored_answer()
    {
        await using var run = await Run.StartAsync();
        var first = await run.ApprovedBankAccountAsync(CompanyA, "SENTETIK virman A");
        var second = await run.ApprovedBankAccountAsync(CompanyA, "SENTETIK virman B");
        await run.FundBankAsync(first, "1000");
        var virman = await run.RecordVirmanAsync(first, second, "100.00", "virman-late");

        var permissions = new LateLossPermissions();
        await using (var checker = run.OpenTransferApprovals(Approver, permissions))
        {
            // The fence before the save passes; the one before the commit (canCommit) is refused.
            permissions.DenyWhen = () => checker.Db.ChangeTracker.Entries<CashTransferDecisionRow>()
                .Any(entry => entry.State == EntityState.Unchanged);
            var reject = await checker.Service.RejectAsync(checker.Context, Key("reject-late"),
                new(virman.Id, virman.Version, "SENTETIK"), CancellationToken.None);
            Assert.Equal(CommandOutcome.Denied, reject.Outcome);
        }

        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CashTransferDecisions"));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.CashTransferCommands WHERE CommandName = N'finance.cash-transfer.reject'"));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType = N'finance.cash-transfer.rejected.v1'"));
        // The counter event rolls back with the reversal (FNS-D220); the recorded event stays.
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OutboxMessages WHERE EventType = N'finance.cash-transfer.rejection-reversed.v1'"));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OutboxMessages WHERE EventType = N'finance.cash-transfer.recorded.v1'"));
    }

    [SqlServerFact]
    public async Task The_database_refuses_a_recorder_decision_and_a_second_decision_and_the_Down_guard_refuses_while_a_virman_waits()
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddCashTransferApprovals().DownOperations[0]).Sql;
        // An empty store rolls back freely: the guard passes.
        await run.ExecuteAsync(guard);

        var first = await run.ApprovedBankAccountAsync(CompanyA, "SENTETIK virman A");
        var second = await run.ApprovedBankAccountAsync(CompanyA, "SENTETIK virman B");
        await run.FundBankAsync(first, "1000");
        var virman = await run.RecordVirmanAsync(first, second, "100.00", "virman-db");
        var waiting = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard));
        Assert.Equal(52590, waiting.Number);

        const string insert = """
            INSERT INTO finance.CashTransferDecisions
                (Id, CompanyId, TransferId, Decision, RecordedBy, DecidedBy, DecidedAtUtc, ReversalOccurredOn, Reason, CorrelationId,
                 TransferRequiresApproval)
            VALUES (NEWID(), @company, @transfer, 2, @recorder, @decider, SYSUTCDATETIME(), NULL, NULL, N'SENTETIK', 1)
            """;
        // FNS-D204: the recorder cannot decide (binary comparison).
        var self = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(insert, ("@company", CompanyA),
            ("@transfer", virman.Id), ("@recorder", Recorder), ("@decider", Recorder)));
        Assert.Equal(547, self.Number);
        // #1441 review: the recorder copy is the transfer's own, so naming someone else as recorder does not let the real
        // recorder decide.
        var copy = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(insert, ("@company", CompanyA),
            ("@transfer", virman.Id), ("@recorder", SecondApprover), ("@decider", Recorder)));
        Assert.Equal(547, copy.Number);
        await run.ExecuteAsync(insert, ("@company", CompanyA), ("@transfer", virman.Id), ("@recorder", Recorder),
            ("@decider", Approver));
        var twice = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(insert, ("@company", CompanyA),
            ("@transfer", virman.Id), ("@recorder", Recorder), ("@decider", SecondApprover)));
        Assert.Contains(twice.Number, new[] { 2601, 2627 });
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CashTransferDecisions"));
        Assert.Equal(52590, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
    }

    private sealed partial class Run
    {
        public async Task<CashTransferView> RecordVirmanAsync(Guid from, Guid to, string amount, string key, string recorder = Recorder)
        {
            var company = new CompanyContext(); company.Set(CompanyA);
            var audit = new AuditEventCollector();
            await using var database = TransferDatabase(company, audit);
            var service = new CashTransferService(database, company, new FixedCurrentUser(recorder, CompanyA),
                new SyntheticPermissions(), new InternalLedgerTreasuryBalanceGuard(database, company),
                new UnavailableCurrencyExchangeRateRule(), new SyntheticSettings(CompanyA), new SyntheticOpenPeriod(), audit,
                new(FinanceMoneyOperations.ManualBankPaymentV1),
                new(Envelope(FinancePermissionNames.CashTransferCommit)), TimeProvider.System,
                documentNumbers: new SyntheticFinanceRecordNumbers(), bankEvidence: new SyntheticFinanceBankEvidence());
            var answer = await service.CommitAsync(new(CompanyA, recorder, Correlation, null), Key(key),
                new CommitCashTransferRequest(new(CashTransferKind.SameCurrency,
                    CashTransferAccountKind.Bank, from, new(amount, Currency), new(Profile.ToString("D"), "1"),
                    CashTransferAccountKind.Bank, to, new(amount, Currency), new(Profile.ToString("D"), "1"),
                    null, OccurredOn, null, "SENTETIK virman", null), true), CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, answer.Outcome);
            Assert.Equal(CashTransferApprovalStatusV1.Pending, answer.Resource!.Approval!.Status);
            return answer.Resource;
        }

        /// <summary>The real approval service; <paramref name="clock"/> fixes the decision instant (default: the system clock).</summary>
        public TransferApprovalScope OpenTransferApprovals(string actor, IFinancePermissionPort? permissions = null,
            TimeProvider? clock = null)
        {
            var company = new CompanyContext(); company.Set(CompanyA);
            var audit = new AuditEventCollector();
            var database = TransferDatabase(company, audit);
            var guard = new InternalLedgerTreasuryBalanceGuard(database, company);
            var service = new CashTransferApprovalService(database, company, new FixedCurrentUser(actor, CompanyA),
                permissions ?? new SyntheticPermissions(), guard, new SyntheticOpenPeriod(), audit,
                Envelope(FinancePermissionNames.CashTransferApprove), clock ?? TimeProvider.System);
            return new TransferApprovalScope(database, service, guard, new FinanceContext(CompanyA, actor, Correlation, null));
        }

        /// <summary>YOL-D259: the approved opening cut-off the virman commands are judged against.</summary>
        public DateOnly TransferCutoff { get; set; } = SyntheticFinanceOpeningCutoffDate.DefaultCutoff;

        private FinanceDbContext TransferDatabase(CompanyContext company, AuditEventCollector audit) => new(
            new DbContextOptionsBuilder<FinanceDbContext>().UseSqlServer(Factory.DatabaseConnectionString,
                    sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", FinanceDbContext.Schema))
                .AddInterceptors(SyntheticFinanceOpeningCutoffGuard.On(company, TransferCutoff), new AuditSaveChangesInterceptor(audit, company)).Options, company);
    }

    private sealed class TransferApprovalScope(FinanceDbContext db, ICashTransferApprovalService service,
        InternalLedgerTreasuryBalanceGuard guard, FinanceContext context) : IAsyncDisposable
    {
        public ICashTransferApprovalService Service => service;
        public FinanceContext Context => context;
        public FinanceDbContext Db => db;

        /// <summary>The real ledger guard inside its own SERIALIZABLE read (nothing is written).</summary>
        public async Task<TreasuryBalanceOutcome> CheckAsync(Guid bank, string amount)
        {
            await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
            var answer = await guard.CheckOutgoingAsync(context, ExpensePaymentSourceKind.Bank, bank, new(amount, Currency),
                CancellationToken.None);
            await transaction.RollbackAsync();
            return answer.Outcome;
        }

        public ValueTask DisposeAsync() => db.DisposeAsync();
    }

    /// <summary>SENTETIK: every Finance action is allowed until <see cref="DenyWhen"/> holds.</summary>
    private sealed class LateLossPermissions : IFinancePermissionPort
    {
        public Func<bool>? DenyWhen { get; set; }

        public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, Guid? sourceId,
            CancellationToken cancellationToken) =>
            Task.FromResult(DenyWhen?.Invoke() == true ? PermissionDecision.Denied : PermissionDecision.Allowed);
    }

    /// <summary>The company business day the owner uses (Europe/Istanbul), read the same way, for the assertion only.</summary>
    private static class FinanceBusinessDayProbe
    {
        public static bool Today(out DateOnly day)
        {
            try
            {
                var zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul");
                day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, zone).DateTime);
                return true;
            }
            catch (TimeZoneNotFoundException)
            {
                day = default;
                return false;
            }
        }
    }
}
