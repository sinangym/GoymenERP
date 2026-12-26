using System.Data;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// FNS-D310 on real SQL for the cheque and note opening batch: the file is stated as of the approved cut-off, an instrument
/// left after the opening voucher is opened on its approved late day, and its opening is reversed on that same day.
/// The gate, the months and the deadline are SENTETIK switches; every code, amount and date is SENTETIK.
/// </summary>
public sealed partial class FinanceInstrumentOpeningBatchSqlServerRelationalAcceptanceTests
{
    private const string LateReceived = "MIKRO,G-1,Received,Cheque,InPortfolio,SNT-C-951,SENTETIK Keşideci,SENTETIK Banka,,CAR-000951,"
        + "2026-11-20,2026-12-31,2027-01-25,TRY,100,,,,,";
    private const string LateGiven = "MIKRO,G-2,Given,Cheque,Issued,SNT-V-952,,,,CAR-000952,2026-12-10,2026-12-31,2027-02-10,TRY,70,,,,,SNT-BNK-TL-95";

    private const string OpeningDays =
        "SELECT STRING_AGG(T.Line, ';') WITHIN GROUP (ORDER BY T.Line) FROM (SELECT CONCAT('C|', CONVERT(char(10), i.ReceivedOn, 23), '|', "
        + "CONVERT(char(10), i.OpeningOn, 23), '|', CONVERT(char(10), i.StatusChangedOn, 23), '|', CONVERT(char(10), m.OccurredOn, 23), '|', m.Version) "
        + "AS Line FROM finance.CustomerInstruments i JOIN finance.CustomerInstrumentMovements m ON m.InstrumentId = i.Id UNION ALL "
        + "SELECT CONCAT('G|', CONVERT(char(10), i.IssuedOn, 23), '|', CONVERT(char(10), i.OpeningOn, 23), '|', "
        + "CONVERT(char(10), i.StatusChangedOn, 23), '|', CONVERT(char(10), m.OccurredOn, 23), '|', m.Version) "
        + "FROM finance.GivenInstruments i JOIN finance.GivenInstrumentMovements m ON m.InstrumentId = i.Id) T";

    [SqlServerFact]
    public async Task A_file_that_is_not_stated_as_of_the_approved_cutoff_is_refused_and_an_unreadable_cutoff_is_unavailable()
    {
        await using var run = await Run.StartAsync();
        run.Party("CAR-000951", "SENTETIK KESIM", isCustomer: true);
        run.Cutoff = SyntheticFinanceOpeningCutoffDate.Found(new DateOnly(2026, 11, 30));
        await using (var scope = run.Open(Preparer))
        {
            var preview = await scope.Service.PreviewAsync("SENTETIK-kesim.csv", Csv(LateReceived), default);
            var issue = Assert.Single(preview.Issues);
            Assert.Equal((2, "asOfDate", FinanceInstrumentOpeningBatchCodesV1.AsOfDateNotCutoff), (issue.LineNumber, issue.Field, issue.Code));
        }

        run.Cutoff = SyntheticFinanceOpeningCutoffDate.Answer(FinanceOpeningCutoffDateStatusV1.NotConfigured);
        await using var unread = run.Open(Preparer);
        Assert.Equal(503, (await Assert.ThrowsAsync<FinanceInstrumentOpeningBatchException>(
            () => unread.Service.PreviewAsync("SENTETIK-kesim.csv", Csv(LateReceived), default))).Status);
    }

    [SqlServerFact]
    public async Task Instruments_left_after_the_voucher_open_on_the_approved_late_day_and_are_reversed_on_it_only_while_its_month_is_open()
    {
        await using var run = await Run.StartAsync();
        run.Clock = new SyntheticFinanceClock(new DateTimeOffset(2027, 1, 10, 9, 0, 0, TimeSpan.Zero));
        run.Party("CAR-000951", "SENTETIK GEC CEK", isCustomer: true);
        run.Party("CAR-000952", "SENTETIK GEC BORC", isSupplier: true);
        await run.SeedBankAsync("SNT-BNK-TL-95", Try);
        run.Release.State = _ => FinanceOpeningReleaseStateV1.Released;
        // The cut-off guard is on for the whole journey: only the line's own approved late day lets an instrument in, also after
        // the last day was shortened behind the approval.
        await using var guard = new ServiceCollection().AddSingleton<TimeProvider>(run.Clock).AddSingleton(run.Cutoff)
            .AddSingleton<IFinanceOpeningReleaseReadPortV1>(run.Release).AddSingleton<IFinanceOpeningLateTransferDeadlineReadPortV1>(run.Deadline)
            .BuildServiceProvider();
        run.GuardServices = guard;

        FinanceInstrumentOpeningBatchViewV1 batch;
        var file = Csv(LateReceived, LateGiven);
        await using var preparer = run.Open(Preparer);
        await using var approver = run.Open(Approver);
        var preview = await preparer.Service.PreviewAsync("SENTETIK-gec.csv", file, default);
        Assert.Empty(preview.Issues);
        batch = (await preparer.Service.SubmitAsync("SENTETIK-gec.csv", file, preview.ContentSha256, preparer.Context, Key("late"), default)).View;
        var stopped = await Assert.ThrowsAsync<FinanceInstrumentOpeningBatchException>(() => Approve(approver, batch, "late-approve", "SENTETIK gec evrak"));
        Assert.Equal([(2, FinanceOpeningLedgerDayCodesV1.DecisionRequired), (3, FinanceOpeningLedgerDayCodesV1.DecisionRequired)],
            stopped.Issues.Select(issue => (issue.LineNumber, issue.Code)));
        Assert.Equal(["SNT-C-951|100", "SNT-V-952|70"], await PendingAsync(run));

        batch = await approver.Service.ReadAsync(batch.BatchId, forDecision: true, default);
        var waiting = await preparer.Late.ListAsync(FinanceOpeningLateLedgerFormatV1.Instruments, batch.BatchId, false, default);
        Assert.Equal([(2, "SNT-C-951", "100"), (3, "SNT-V-952", "70")],
            waiting.WaitingLines.Select(line => (line.LineNumber, line.DocumentNumber, line.Amount)));
        // One decision per line. kural: behind the approval the last day is shortened; the approved decisions let them pass.
        var proposals = new Dictionary<int, Guid>();
        foreach (var line in new[] { 2, 3 })
            proposals[line] = (await preparer.Late.ProposeAsync(new ProposeFinanceOpeningLateLedgerV1(FinanceOpeningLateLedgerFormatV1.Instruments,
                batch.BatchId, batch.Version, batch.ContentSha256, line, new DateOnly(2027, 1, 5), "SENTETIK gec evrak", true),
                preparer.Context, Key("late-propose" + line), default)).Decision.Id;
        run.Late.Posted();
        run.Late.Deadline = new FinanceOpeningLateTransferDeadlineAnswerV1(FinanceOpeningLateTransferDeadlineStatusV1.Found, new DateOnly(2027, 1, 2), null);
        var late = await Assert.ThrowsAsync<FinanceInstrumentOpeningBatchException>(() => Approve(approver, batch, "late-early"));
        Assert.All(late.Issues, issue => Assert.Equal(FinanceOpeningLateTransferCodesV1.AfterLastDay, issue.Code));
        foreach (var (line, proposal) in proposals)
            await approver.Late.DecideAsync(proposal, new DecideFinanceOpeningLateLedgerV1(true, 1, null), approver.Context,
                Key("late-decide" + line), default);

        var applied = (await Approve(approver, batch, "late-continue")).Batch;
        Assert.Equal(2, applied.AppliedLines);
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.InstrumentOpeningBatchLines L JOIN "
            + "finance.OpeningLateLedgerDecisions D ON D.BatchId = L.BatchId AND D.LineNumber = L.LineNumber AND L.LateAcceptedBy = D.DecidedBy AND L.LateAcceptedAtUtc = D.DecidedAtUtc"));
        Assert.Equal("C|2026-11-20|2027-01-05|2027-01-05|2027-01-05|1;G|2026-12-10|2027-01-05|2027-01-05|2027-01-05|1",
            await run.ScalarAsync<string>(OpeningDays));
        Assert.Empty(await PendingAsync(run));

        run.Periods.Closed.Add((2027, 1));
        var request = new ReverseFinanceInstrumentOpeningLinesV1(applied.Version, applied.ContentSha256, [2, 3], "SENTETIK yanlış yüklendi");
        var closed = await Assert.ThrowsAsync<FinanceInstrumentOpeningBatchException>(
            () => approver.Service.ReverseLinesAsync(applied.BatchId, request, approver.Context, Key("late-reverse-closed"), default));
        Assert.Equal((422, FinanceInstrumentOpeningBatchCodesV1.LinesInvalid), (closed.Status, closed.Code));
        Assert.Equal([(2, FinanceOpeningLedgerDayCodesV1.PeriodNotOpen), (3, FinanceOpeningLedgerDayCodesV1.PeriodNotOpen)],
            closed.Issues.Select(issue => (issue.LineNumber, issue.Code)));
        run.Periods.Closed.Clear();
        await approver.Service.ReverseLinesAsync(applied.BatchId, request, approver.Context, Key("late-reverse"), default);
        Assert.Equal("2027-01-05|2027-01-05|2027-01-05|2027-01-05", await run.ScalarAsync<string>(
            "SELECT STRING_AGG(CONVERT(char(10), T.OccurredOn, 23), '|') FROM (SELECT OccurredOn FROM finance.CustomerInstrumentMovements "
            + "UNION ALL SELECT OccurredOn FROM finance.GivenInstrumentMovements) T"));
    }

    [SqlServerFact]
    public async Task A_waiting_instrument_line_is_listed_for_the_preparer_and_may_be_taken_out_by_the_approver_with_a_reason()
    {
        await using var run = await Run.StartAsync();
        run.Clock = new SyntheticFinanceClock(new DateTimeOffset(2027, 1, 10, 9, 0, 0, TimeSpan.Zero));
        run.Party("CAR-000951", "SENTETIK CIKARILAN CEK", isCustomer: true);
        run.Release.State = _ => FinanceOpeningReleaseStateV1.Released;
        await using var preparer = run.Open(Preparer);
        await using var approver = run.Open(Approver);
        var file = Csv(LateReceived);
        var preview = await preparer.Service.PreviewAsync("SENTETIK-cikan.csv", file, default);
        Assert.Empty(preview.Issues);
        var batch = (await preparer.Service.SubmitAsync("SENTETIK-cikan.csv", file, preview.ContentSha256, preparer.Context, Key("out"), default)).View;
        await Assert.ThrowsAsync<FinanceInstrumentOpeningBatchException>(() => Approve(approver, batch, "out-approve"));
        batch = await approver.Service.ReadAsync(batch.BatchId, forDecision: true, default);
        var listed = Assert.Single((await preparer.Late.ListWaitingBatchesAsync(default)).Items);
        Assert.Equal((FinanceOpeningLateLedgerFormatV1.Instruments, batch.BatchId, 1, 0),
            (listed.BatchKind, listed.BatchId, listed.WaitingLines, listed.OpenProposals));
        Assert.Equal([(2, "ledgerOn", FinanceOpeningLedgerDayCodesV1.DecisionRequired)],
            (await approver.Service.ReadPendingLinesAsync(batch.BatchId, default)).Items
                .SelectMany(line => line.Blocks.Select(block => (line.LineNumber, block.Field, block.Code))));

        var done = await approver.Service.ExcludeLinesAsync(batch.BatchId, new ExcludeFinanceInstrumentOpeningLinesV1(batch.Version,
            batch.ContentSha256, [2], "SENTETIK acilista vardi"), approver.Context, Key("out-exclude"), default);
        Assert.Equal((0, 1), (done.Result.Batch.AppliedLines, done.Result.Batch.ExcludedLines));
        var line = Assert.Single((await preparer.Service.ReadLinesAsync(batch.BatchId, forDecision: false, 0, 10, default)).Items);
        Assert.Equal((FinanceInstrumentOpeningLineStatesV1.Excluded,
                new FinanceOpeningLineExclusionV1("SENTETIK acilista vardi", Approver, new DateTimeOffset(2027, 1, 10, 9, 0, 0, TimeSpan.Zero))),
            (line.State, line.Exclusion));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CustomerInstruments"));
        Assert.Empty((await preparer.Late.ListWaitingBatchesAsync(default)).Items);
        var down = Assert.IsType<SqlOperation>(new AddOpeningLedgerDay().DownOperations[0]).Sql;
        Assert.Equal(52790, (await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(down + " SELECT 1;"))).Number);
    }

    [SqlServerFact]
    public async Task An_instrument_late_day_approved_while_its_line_is_being_taken_out_opens_the_instrument_and_refuses_the_exclusion()
    {
        await using var run = await Run.StartAsync();
        run.Clock = new SyntheticFinanceClock(new DateTimeOffset(2027, 1, 10, 9, 0, 0, TimeSpan.Zero));
        run.Party("CAR-000951", "SENTETIK YARISAN CEK", isCustomer: true);
        run.Release.State = _ => FinanceOpeningReleaseStateV1.Released;
        await using var preparer = run.Open(Preparer);
        // The approval has read the waiting line and has not committed; the exclusion has judged the same line as waiting.
        var read = new TaskCompletionSource();
        var release = new TaskCompletionSource();
        run.PeriodsFor = (_, _, _) => new AfterPeriodRead(run.Periods, async () =>
        {
            read.TrySetResult();
            await release.Task;
        });
        await using var approver = run.Open(Approver);
        run.PeriodsFor = null;
        await using var second = run.Open(SecondApprover);
        var file = Csv(LateReceived);
        var preview = await preparer.Service.PreviewAsync("SENTETIK-yaris.csv", file, default);
        var batch = (await preparer.Service.SubmitAsync("SENTETIK-yaris.csv", file, preview.ContentSha256, preparer.Context, Key("both"), default)).View;
        await Assert.ThrowsAsync<FinanceInstrumentOpeningBatchException>(() => Approve(second, batch, "both-approve"));
        batch = await second.Service.ReadAsync(batch.BatchId, forDecision: true, default);
        var proposal = (await preparer.Late.ProposeAsync(new ProposeFinanceOpeningLateLedgerV1(FinanceOpeningLateLedgerFormatV1.Instruments,
            batch.BatchId, batch.Version, batch.ContentSha256, 2, new DateOnly(2027, 1, 5), "SENTETIK gec evrak", true), preparer.Context,
            Key("both-propose"), default)).Decision;

        var approving = approver.Late.DecideAsync(proposal.Id, new DecideFinanceOpeningLateLedgerV1(true, proposal.Version, null),
            approver.Context, Key("both-decide"), default);
        await Task.WhenAny(read.Task, approving);
        var excluding = Record.ExceptionAsync(() => second.Service.ExcludeLinesAsync(batch.BatchId, new ExcludeFinanceInstrumentOpeningLinesV1(
            batch.Version, batch.ContentSha256, [2], "SENTETIK acilista vardi"), second.Context, Key("both-out"), default));
        await SqlRace.BlockedSessionsAsync(run.Factory.DatabaseConnectionString, 1, excluding);
        release.SetResult();

        Assert.Equal(FinanceOpeningLateLedgerFormatV1.Approved, (await approving).Decision.Status);
        var refused = Assert.IsType<FinanceInstrumentOpeningBatchException>(await excluding);
        Assert.Equal((409, FinanceInstrumentOpeningBatchCodesV1.VersionConflict), (refused.Status, refused.Code));
        var written = (await Approve(second, batch, "both-continue")).Batch;
        Assert.Equal((1, 0), (written.AppliedLines, written.ExcludedLines));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CustomerInstruments"));
    }

    [SqlServerFact]
    public async Task The_voucher_source_gives_each_instrument_opened_on_the_cutoff_day_with_its_own_rate_and_tl_value()
    {
        await using var run = await Run.StartAsync();
        run.Party("CAR-000951", "SENTETIK DOVIZLI CEK", isCustomer: true);
        run.Party("CAR-000952", "SENTETIK TL BORC", isSupplier: true);
        await run.SeedBankAsync("SNT-BNK-TL-95", Try);
        await using var preparer = run.Open(Preparer);
        await using var approver = run.Open(Approver);
        var file = Csv(LateReceived, LateReceived.Replace("G-1", "G-3").Replace("SNT-C-951", "SNT-C-953").Replace("TRY,100,,,", "EUR,100,40.5,4049,"), LateGiven);
        var preview = await preparer.Service.PreviewAsync("SENTETIK-doviz.csv", file, default);
        Assert.Empty(preview.Issues);
        var batch = (await preparer.Service.SubmitAsync("SENTETIK-doviz.csv", file, preview.ContentSha256, preparer.Context, Key("fx"), default)).View;
        Assert.Empty((await ReadAsync(IsolationLevel.Serializable, OpeningDay)).Instruments);
        var applied = (await Approve(approver, batch, "fx-approve")).Batch;

        var answer = await ReadAsync(IsolationLevel.Serializable, OpeningDay);
        Assert.Equal((FinanceOpeningVoucherSourceStatusV1.Read, OpeningDay), (answer.Status, answer.CutoffDate));
        // The ERP's own TL value (100 x 40,5), never the one the file brought from Mikro (4049).
        Assert.Equal(["Given|Issued|70||70", "Received|InPortfolio|100|40.5|4050.00", "Received|InPortfolio|100||100"],
            answer.Instruments.Select(item => $"{item.Direction}|{item.Status}|{item.Amount}|{item.ExchangeRate}|{item.LocalAmount}").Order(StringComparer.Ordinal));
        Assert.Empty((await ReadAsync(IsolationLevel.Serializable, OpeningDay.AddDays(1))).Instruments);
        Assert.Equal(FinanceOpeningVoucherSourceStatusV1.Unavailable, (await ReadAsync(IsolationLevel.ReadCommitted, OpeningDay)).Status);

        // A reversed opening is no opening.
        await approver.Service.ReverseLinesAsync(applied.BatchId, new ReverseFinanceInstrumentOpeningLinesV1(applied.Version, applied.ContentSha256,
            [2, 4], "SENTETIK yanlış yüklendi"), approver.Context, Key("fx-reverse"), default);
        Assert.Equal("4050.00", Assert.Single((await ReadAsync(IsolationLevel.Serializable, OpeningDay)).Instruments).LocalAmount);

        async Task<FinanceOpeningInstrumentAmountsAnswerV1> ReadAsync(IsolationLevel level, DateOnly day)
        {
            await using var connection = new SqlConnection(run.Factory.DatabaseConnectionString);
            await connection.OpenAsync();
            await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(level);
            return await new FinanceOpeningVoucherSourceReadPortV1(approver.Company)
                .ReadInstrumentAmountsAsync(connection, transaction, CompanyA, day);
        }
    }

    private static async Task<FinanceInstrumentOpeningDecisionResultV1> Approve(Scope scope, FinanceInstrumentOpeningBatchViewV1 batch, string key,
        string? reason = null) =>
        (await scope.Service.DecideAsync(batch.BatchId, new DecideFinanceInstrumentOpeningBatchV1(true, batch.Version, batch.ContentSha256, reason),
            scope.Context, Key(key), default)).Result;

    private static async Task<string[]> PendingAsync(Run run)
    {
        await using var scope = run.Open(Approver);
        await using var connection = new SqlConnection(run.Factory.DatabaseConnectionString);
        await connection.OpenAsync();
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.Serializable);
        var pending = await new FinanceOpeningVoucherSourceReadPortV1(scope.Company).ReadPendingLinesAsync(connection, transaction, CompanyA);
        Assert.Equal(FinanceOpeningVoucherSourceStatusV1.Read, pending.Status);
        Assert.All(pending.Lines, line => Assert.Equal(FinanceOpeningLateLedgerFormatV1.Instruments, line.BatchKind));
        return [.. pending.Lines.Select(line => $"{line.DocumentNumber}|{line.Amount}")];
    }
}
