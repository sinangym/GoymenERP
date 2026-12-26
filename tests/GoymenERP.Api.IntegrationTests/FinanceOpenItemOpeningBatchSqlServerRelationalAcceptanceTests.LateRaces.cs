using GoymenERP.Api.FinanceRuntime;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// FNS-D310 on real SQL with two people at the same time: the approval of a late day against the exclusion of a line, two
/// approvers of one proposal, the closing month against a late line, and the whole Down of the migration. Every order is
/// forced (a held transaction, not a delay); every code, amount and date is SENTETIK.
/// </summary>
public sealed partial class FinanceOpenItemOpeningBatchSqlServerRelationalAcceptanceTests
{
    private const string Exclude = "SENTETIK acilista vardi";

    private const string LineFacts =
        "SELECT STRING_AGG(CONCAT(l.LineNumber, '|', CAST(l.Released AS int), '|', "
        + "IIF(i.Id IS NULL, 0, 1)), ';') WITHIN GROUP (ORDER BY l.LineNumber) "
        + "FROM finance.OpenItemOpeningBatchLines l LEFT JOIN finance.OpenItems i ON i.Id = l.OpenItemId";

    [SqlServerFact]
    public async Task An_approver_decides_only_the_line_that_was_read_when_a_second_approver_takes_lines_out_first()
    {
        await using var run = await Run.StartAsync();
        var batch = await ThreeWaitingLinesAsync(run, "981");
        await using var preparer = run.Open(CompanyA, Preparer);
        await using var approver = run.Open(CompanyA, Approver);
        await using var second = run.Open(CompanyA, SecondApprover);
        var line2 = (await Propose(preparer, batch, LateDay, "line2")).Decision;
        var line3 = (await Propose(preparer, batch, LateDay, "line3", line: 3)).Decision;

        // The second approver's exclusion of lines 3 and 4 has written the batch and not committed: both approvals wait for it.
        var hold = await HoldAsync(run, "SELECT TOP (0) 1 FROM audit.AuditEvents WITH (TABLOCKX, HOLDLOCK)");
        Task<Exception?> excluding;
        Task<(int Status, string Code)> goneLine;
        await using (hold)
        {
            excluding = Record.ExceptionAsync(() => ExcludeAsync(second, batch, "take-out", 3, 4));
            await SqlRace.BlockedSessionsAsync(run.Factory.DatabaseConnectionString, 1, excluding);
            goneLine = Refused(() => Decide(approver, line3, "gone"));
            await SqlRace.BlockedSessionsAsync(run.Factory.DatabaseConnectionString, 2, excluding, goneLine);
        }

        // Line 2 still waits, so the exclusion itself answers the batch's remaining stop.
        Assert.Equal([(2, FinanceOpeningLedgerDayCodesV1.DecisionRequired)],
            Assert.IsType<FinanceOpenItemOpeningBatchException>(await excluding).Issues.Select(issue => (issue.LineNumber, issue.Code)));
        // The approver read line 3 before it was taken out: its day is not approved.
        Assert.Equal((409, FinanceOpeningLateLedgerCodesV1.BatchChanged), await goneLine);
        Assert.Equal("2|0|0;3|1|0;4|1|0", await run.ScalarAsync<string>(LineFacts));

        // Line 2 is what was read: same content, same line. The moved batch version changes nothing in it, and nothing else is approved.
        var approved = (await Decide(approver, line2, "kept")).Decision;
        Assert.Equal((2, batch.ContentSha256, batch.Version, LateDay), (approved.LineNumber, approved.ContentSha256, approved.BatchVersion, approved.LedgerOn));
        var now = await approver.Service.ReadAsync(batch.BatchId, forDecision: true, default);
        Assert.True(now.Version > batch.Version);
        Assert.Equal(1, (await run.ContinueAsync(approver, now, "kept")).AppliedLines);
        Assert.Equal("2|0|1;3|1|0;4|1|0", await run.ScalarAsync<string>(LineFacts));
        Assert.Equal("10|2026-11-20|2027-01-05|2026-12-31|", await run.ScalarAsync<string>(ItemDays));
        Assert.Equal("2|2;3|1", await run.ScalarAsync<string>(DecisionFacts));
    }

    [SqlServerFact]
    public async Task A_late_day_approved_while_its_line_is_being_taken_out_leaves_the_line_recorded_once_and_not_taken_out()
    {
        await using var run = await Run.StartAsync();
        var batch = await ThreeWaitingLinesAsync(run, "982");
        await using var preparer = run.Open(CompanyA, Preparer);
        var proposal = (await Propose(preparer, batch, LateDay, "both")).Decision;

        // The approval has read the waiting line and has not committed; the exclusion has judged the same line as waiting.
        var read = new TaskCompletionSource();
        var release = new TaskCompletionSource();
        run.PeriodsFor = (_, _, _) => new AfterPeriodRead(run.Periods, async () =>
        {
            read.TrySetResult();
            await release.Task;
        });
        await using var approver = run.Open(CompanyA, Approver);
        run.PeriodsFor = null;
        await using var second = run.Open(CompanyA, SecondApprover);
        var approving = Decide(approver, proposal, "both");
        await Task.WhenAny(read.Task, approving);
        var excluding = Record.ExceptionAsync(() => ExcludeAsync(second, batch, "both-out", 2));
        await SqlRace.BlockedSessionsAsync(run.Factory.DatabaseConnectionString, 1, excluding);
        release.SetResult();

        Assert.Equal(FinanceOpeningLateLedgerFormatV1.Approved, (await approving).Decision.Status);
        // The day is approved: the line does not wait any more, so it is read again and recorded, not taken out.
        Assert.Equal((409, FinanceOpenItemOpeningBatchCodesV1.VersionConflict),
            Refusal(Assert.IsType<FinanceOpenItemOpeningBatchException>(await excluding)));
        var now = await second.Service.ReadAsync(batch.BatchId, forDecision: true, default);
        await Assert.ThrowsAsync<FinanceOpenItemOpeningBatchException>(() => run.ContinueAsync(second, now, "both"));
        Assert.Equal("2|0|1;3|0|0;4|0|0", await run.ScalarAsync<string>(LineFacts));
    }

    [SqlServerFact]
    public async Task Two_approvers_of_one_late_day_make_one_decision_and_one_open_item_and_an_approval_and_a_rejection_never_both_hold()
    {
        await using var run = await Run.StartAsync();
        var batch = await ThreeWaitingLinesAsync(run, "983");
        await using var preparer = run.Open(CompanyA, Preparer);
        var line2 = (await Propose(preparer, batch, LateDay, "race2")).Decision;
        var line3 = (await Propose(preparer, batch, LateDay, "race3", line: 3)).Decision;

        // Both approvers have read the open proposal before either one writes.
        var meeting = new Meeting(2);
        run.PeriodsFor = (_, _, _) => new AfterPeriodRead(run.Periods, meeting.ArriveAsync);
        var answers = await BothAsync(scope => Decide(scope, line2, "race2-" + scope.Context.ActorId));
        Assert.True(meeting.Complete);
        var won = Assert.Single(answers, answer => answer.Error is null);
        var lost = Assert.IsType<FinanceOpeningLateLedgerException>(Assert.Single(answers, answer => answer.Error is not null).Error);
        Assert.Equal((409, FinanceOpeningLateLedgerCodesV1.AlreadyDecided), (lost.Status, lost.Code));
        Assert.Equal(won.Result!.Decision.DecidedBy, await run.ScalarAsync<string>(
            "SELECT DecidedBy FROM finance.OpeningLateLedgerDecisions WHERE LineNumber = 2"));

        // One approves line 3 while the other one rejects it: one of the two answers holds, whichever it is.
        run.PeriodsFor = null;
        var mixed = await BothAsync(scope => scope.Late.DecideAsync(line3.Id, new DecideFinanceOpeningLateLedgerV1(
            scope.Context.ActorId == Approver, line3.Version, "SENTETIK karar"), scope.Context, Key("race3-" + scope.Context.ActorId), default));
        var decided = Assert.Single(mixed, answer => answer.Error is null).Result!.Decision;
        Assert.Equal(FinanceOpeningLateLedgerCodesV1.AlreadyDecided,
            Assert.IsType<FinanceOpeningLateLedgerException>(Assert.Single(mixed, answer => answer.Error is not null).Error).Code);
        Assert.Equal(decided.DecidedBy == Approver ? FinanceOpeningLateLedgerFormatV1.Approved : FinanceOpeningLateLedgerFormatV1.Rejected, decided.Status);
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents "
            + "WHERE EventType IN (N'finance.opening-late-ledger.approved.v1', N'finance.opening-late-ledger.rejected.v1')"));

        // Both continue the batch at once: every approved line is written once, with one audit event, on the approved day.
        // The first one stands after its period read until the other one waits for the document's lock.
        var (reads, otherWaited) = (0, false);
        run.PeriodsFor = (_, _, _) => new AfterPeriodRead(run.Periods, async () =>
        {
            if (Interlocked.Increment(ref reads) != 1) return;
            for (var round = 0; round < 100 && !otherWaited; round++)
            {
                otherWaited = await run.ScalarAsync<int>("SELECT COUNT(*) FROM sys.dm_tran_locks WHERE resource_type = N'APPLICATION' "
                    + "AND request_status = N'WAIT' AND resource_database_id = DB_ID()") > 0;
                if (!otherWaited) await Task.Delay(100);
            }
        });
        var written = await BothAsync(scope => run.ContinueAsync(scope, batch, "race-write-" + scope.Context.ActorId));
        Assert.True(otherWaited);
        Assert.All(written, answer => Assert.Equal(FinanceOpenItemOpeningBatchCodesV1.ApplyRefused,
            Assert.IsType<FinanceOpenItemOpeningBatchException>(answer.Error).Code));
        var approvedLines = decided.Status == FinanceOpeningLateLedgerFormatV1.Approved ? 2 : 1;
        Assert.Equal(approvedLines == 2 ? "2|0|1;3|0|1;4|0|0" : "2|0|1;3|0|0;4|0|0", await run.ScalarAsync<string>(LineFacts));
        Assert.Equal(approvedLines, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpenItems WHERE LedgerOn = '2027-01-05'"));
        Assert.Equal(approvedLines, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType = N'finance.open-item.opening-batch-applied.v1'"));

        async Task<(T? Result, Exception? Error)[]> BothAsync<T>(Func<Scope, Task<T>> work) where T : class
        {
            await using var first = run.Open(CompanyA, Approver);
            await using var other = run.Open(CompanyA, SecondApprover);
            return await Task.WhenAll(OneAsync(first), OneAsync(other));

            async Task<(T?, Exception?)> OneAsync(Scope scope)
            {
                try
                {
                    return (await Task.Run(() => work(scope)), null);
                }
                catch (Exception exception)
                {
                    return (null, exception);
                }
            }
        }
    }

    [SqlServerFact]
    public async Task The_real_accounting_month_of_a_late_day_cannot_close_during_its_approval_or_its_writing_and_once_closed_takes_no_line()
    {
        await using var run = await Run.StartAsync();
        run.Clock = new SyntheticFinanceClock(LateNow);
        run.Cutoff = SyntheticFinanceOpeningCutoffDate.Found(new DateOnly(2026, 10, 31));
        run.Release.State = _ => FinanceOpeningReleaseStateV1.Released;
        run.Party("CAR-000984", "SENTETIK AY YARISI", salesCode: "120.01.SNT984", isCustomer: true);
        var day = new DateOnly(2026, 11, 10);
        var period = await OpenNovemberAsync(run);
        var submitted = await run.SubmitAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, Csv(
            "MIKRO,L-1,120.01.SNT984,Fatura,F-L1,2026-10-20,,TRY,10,10,,", "MIKRO,L-2,120.01.SNT984,Fatura,F-L2,2026-10-21,,TRY,20,20,,",
            "MIKRO,L-3,120.01.SNT984,Fatura,F-L3,2026-10-22,,TRY,30,30,,"), "month");
        await using (var approver = run.Open(CompanyA, Approver))
            await Assert.ThrowsAsync<FinanceOpenItemOpeningBatchException>(() => run.ContinueAsync(approver, submitted, "month-approve"));
        var batch = await ReadAsync();
        FinanceOpeningLateLedgerDecisionV1 first, second, third;
        await using (var preparer = run.Open(CompanyA, Preparer))
        {
            first = (await Propose(preparer, batch, day, "month-2")).Decision;
            second = (await Propose(preparer, batch, day, "month-3", line: 3)).Decision;
            third = (await Propose(preparer, batch, day, "month-4", line: 4)).Decision;
        }

        // The day's month is read by the real port and held: neither the approval nor the writing lets the month close.
        var tries = 0;
        run.PeriodsFor = (database, company, user) => new AfterPeriodRead(
            new FinanceOpeningLedgerPeriodPortV1(database, company, user, new OpeningApprovalAuthority()), async () =>
        {
            tries++;
            var blocked = await Record.ExceptionAsync(() => CloseAsync(run, period, failFast: true));
            Assert.Equal(1222, Assert.IsType<SqlException>(blocked?.GetBaseException()).Number);
        });
        await using (var approver = run.Open(CompanyA, Approver)) await Decide(approver, first, "month-2");
        Assert.Equal(1, tries);
        await using (var approver = run.Open(CompanyA, Approver))
            await Assert.ThrowsAsync<FinanceOpenItemOpeningBatchException>(() => run.ContinueAsync(approver, batch, "month-write"));
        Assert.True(tries >= 2);
        Assert.Equal("2|0|1;3|0|0;4|0|0", await run.ScalarAsync<string>(LineFacts));

        // Line 3 is approved in the open month; then the month closes before it is written.
        run.PeriodsFor = (database, company, user) => new FinanceOpeningLedgerPeriodPortV1(database, company, user, new OpeningApprovalAuthority());
        await using (var approver = run.Open(CompanyA, Approver)) await Decide(approver, second, "month-3");
        await CloseAsync(run, period, failFast: false);
        await using (var approver = run.Open(CompanyA, Approver))
        {
            var stopped = await Assert.ThrowsAsync<FinanceOpenItemOpeningBatchException>(() => run.ContinueAsync(approver, batch, "month-closed"));
            Assert.Equal([(3, FinanceOpeningLedgerDayCodesV1.PeriodNotOpen), (4, FinanceOpeningLedgerDayCodesV1.DecisionRequired)],
                stopped.Issues.Select(issue => (issue.LineNumber, issue.Code)));
            // A day whose month closed after the proposal is not approved any more.
            Assert.Equal((409, FinanceOpeningLateLedgerCodesV1.PeriodNotOpen), await Refused(() => Decide(approver, third, "month-4")));
        }

        Assert.Equal("10|2026-10-20|2026-11-10|2026-10-31|", await run.ScalarAsync<string>(ItemDays));
        Assert.Equal("2|2;3|2;4|1", await run.ScalarAsync<string>(DecisionFacts));

        async Task<FinanceOpenItemOpeningBatchViewV1> ReadAsync()
        {
            await using var approver = run.Open(CompanyA, Approver);
            return await approver.Service.ReadAsync(submitted.BatchId, forDecision: true, default);
        }
    }

    [SqlServerFact]
    public async Task The_whole_Down_of_the_ledger_day_migration_goes_and_comes_back_without_records_and_changes_nothing_while_one_exists()
    {
        const string columns = "SELECT COUNT(*) FROM sys.columns WHERE name IN (N'LedgerOn', N'OpeningCutoffOn', N'ExcludedReason', N'ExcludedBy', "
            + "N'ExcludedAtUtc') AND object_id IN (OBJECT_ID(N'finance.OpenItems'), OBJECT_ID(N'finance.OpenItemOpeningBatchLines'), "
            + "OBJECT_ID(N'finance.InstrumentOpeningBatchLines'))";
        const string objects = "SELECT COUNT(*) FROM sys.objects WHERE name IN (N'OpeningLateLedgerDecisions', N'CK_OpenItems_LedgerDay', "
            + "N'CK_OpenItemOpeningBatchLines_Exclusion', N'CK_InstrumentOpeningBatchLines_Exclusion')";
        await using var run = await Run.StartAsync();
        string latest, previous;
        await using (var scope = run.Open(CompanyA, Approver))
        {
            var names = scope.Db.Database.GetMigrations().ToArray();
            var index = Array.FindIndex(names, name => name.EndsWith("_" + nameof(AddOpeningLedgerDay), StringComparison.Ordinal));
            (latest, previous) = (names[index], names[index - 1]);
        }

        var history = $"SELECT COUNT(*) FROM finance.__EFMigrationsHistory WHERE MigrationId = N'{latest}'";
        Assert.Equal((8, 4, 1), await SchemaAsync());

        // A waiting line of an approved file has no ledger day and no reason yet: the whole Down goes, and the Up comes back.
        var batch = await ThreeWaitingLinesAsync(run, "985");
        await MigrateAsync(previous);
        Assert.Equal((0, 0, 0), await SchemaAsync());
        Assert.Equal(3, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpenItemOpeningBatchLines WHERE Released = 0"));
        await MigrateAsync(latest);
        Assert.Equal((8, 4, 1), await SchemaAsync());
        await MigrateAsync(null);

        // One stored fact of each kind stops the whole Down before anything is dropped.
        await using (var preparer = run.Open(CompanyA, Preparer)) await Propose(preparer, batch, LateDay, "down");
        await StaysAsync();
        await run.ExecuteAsync("DELETE FROM finance.OpeningLateLedgerDecisions");
        await using (var approver = run.Open(CompanyA, Approver))
            await Assert.ThrowsAsync<FinanceOpenItemOpeningBatchException>(() => ExcludeAsync(approver, batch, "down-out", 4));
        await StaysAsync();
        Assert.Equal(Exclude, await run.ScalarAsync<string>("SELECT ExcludedReason FROM finance.OpenItemOpeningBatchLines WHERE LineNumber = 4"));
        await run.ExecuteAsync("UPDATE finance.OpenItemOpeningBatchLines SET ExcludedReason = NULL, ExcludedBy = NULL, ExcludedAtUtc = NULL");
        run.Release.State = _ => FinanceOpeningReleaseStateV1.NotReleased;
        await using (var approver = run.Open(CompanyA, Approver))
        {
            var now = await approver.Service.ReadAsync(batch.BatchId, forDecision: true, default);
            Assert.Equal(2, (await run.ContinueAsync(approver, now, "down-write")).AppliedLines);
        }

        await StaysAsync();
        Assert.Equal("10|2026-11-20|2026-12-31|2026-12-31|;20|2026-11-21|2026-12-31|2026-12-31|", await run.ScalarAsync<string>(ItemDays));

        async Task<(int Columns, int Objects, int History)> SchemaAsync() => (await run.ScalarAsync<int>(columns),
            await run.ScalarAsync<int>(objects), await run.ScalarAsync<int>(history));

        async Task StaysAsync()
        {
            Assert.Equal(52790, (await Assert.ThrowsAsync<SqlException>(() => MigrateAsync(previous))).Number);
            Assert.Equal((8, 4, 1), await SchemaAsync());
            // Later migrations without records went down before the refusal; the service below reads their columns too.
            await MigrateAsync(null);
        }

        async Task MigrateAsync(string? target)
        {
            await using var scope = run.Open(CompanyA, Approver);
            await scope.Db.GetService<IMigrator>().MigrateAsync(target);
        }
    }

    // ---- helpers -------------------------------------------------------------------------------------------------------

    private const string DecisionFacts =
        "SELECT STRING_AGG(CONCAT(LineNumber, '|', Status), ';') WITHIN GROUP (ORDER BY LineNumber) FROM finance.OpeningLateLedgerDecisions";

    /// <summary>An approved file whose lines 2, 3 and 4 (10, 20 and 30 TRY) wait because the opening voucher is approved.</summary>
    private static async Task<FinanceOpenItemOpeningBatchViewV1> ThreeWaitingLinesAsync(Run run, string code)
    {
        run.Clock = new SyntheticFinanceClock(LateNow);
        run.Release.State = _ => FinanceOpeningReleaseStateV1.Released;
        run.Party($"CAR-000{code}", $"SENTETIK YARIS {code}", salesCode: $"120.01.SNT{code}", isCustomer: true);
        var submitted = await run.SubmitAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, Csv(
            $"MIKRO,L-1,120.01.SNT{code},Fatura,F-L1,2026-11-20,,TRY,10,10,,", $"MIKRO,L-2,120.01.SNT{code},Fatura,F-L2,2026-11-21,,TRY,20,20,,",
            $"MIKRO,L-3,120.01.SNT{code},Fatura,F-L3,2026-11-22,,TRY,30,30,,"), "race-" + code);
        await using var approver = run.Open(CompanyA, Approver);
        await Assert.ThrowsAsync<FinanceOpenItemOpeningBatchException>(() => run.ContinueAsync(approver, submitted, $"race-{code}-approve"));
        return await approver.Service.ReadAsync(submitted.BatchId, forDecision: true, default);
    }

    private static Task<FinanceOpenItemOpeningDecisionOutcomeV1> ExcludeAsync(Scope scope, FinanceOpenItemOpeningBatchViewV1 batch, string key,
        params int[] numbers) => scope.Service.ExcludeLinesAsync(batch.BatchId,
        new ExcludeFinanceOpenItemOpeningLinesV1(batch.Version, batch.ContentSha256, numbers, Exclude), scope.Context, Key(key), default);

    private static async Task<Held> HoldAsync(Run run, string sql)
    {
        var connection = new SqlConnection(run.Factory.DatabaseConnectionString);
        await connection.OpenAsync();
        var transaction = (SqlTransaction)await connection.BeginTransactionAsync();
        await using var command = new SqlCommand(sql, connection, transaction);
        await command.ExecuteNonQueryAsync();
        return new Held(connection, transaction);
    }

    private sealed class Held(SqlConnection connection, SqlTransaction transaction) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            await transaction.RollbackAsync();
            await connection.DisposeAsync();
        }
    }

    /// <summary>Lets the first <paramref name="people"/> arrivals go on together; later ones (a repeated attempt) pass.</summary>
    private sealed class Meeting(int people)
    {
        private readonly TaskCompletionSource all = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int arrived;

        public bool Complete => all.Task.IsCompletedSuccessfully;

        public Task ArriveAsync()
        {
            if (Interlocked.Increment(ref arrived) >= people) all.TrySetResult();
            return all.Task.WaitAsync(TimeSpan.FromSeconds(60));
        }
    }
}
