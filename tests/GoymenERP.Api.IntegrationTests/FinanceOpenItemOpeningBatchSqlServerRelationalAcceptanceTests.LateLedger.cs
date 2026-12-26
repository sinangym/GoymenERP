using System.Data;
using GoymenERP.Api.FinanceRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// FNS-D310 on real SQL: an opening line is dated in the party ledger on the cut-off day; after the opening
/// voucher or the month is closed it waits for a proposed and approved late day. The release gate, the deadline and, where
/// not said otherwise, the months are SENTETIK switches; every code, amount and date is SENTETIK.
/// </summary>
public sealed partial class FinanceOpenItemOpeningBatchSqlServerRelationalAcceptanceTests
{
    private static readonly DateOnly LateDay = new(2027, 1, 5);
    private static readonly DateTimeOffset LateNow = new(2027, 1, 10, 9, 0, 0, TimeSpan.Zero);

    private const string ItemDays =
        "SELECT STRING_AGG(CONCAT(OriginalAmountText, '|', CONVERT(char(10), EconomicDate, 23), '|', CONVERT(char(10), LedgerOn, 23), '|', "
        + "CONVERT(char(10), OpeningCutoffOn, 23), '|', CONVERT(char(10), DueOn, 23)), ';') WITHIN GROUP (ORDER BY OriginalAmountText) "
        + "FROM finance.OpenItems";

    [SqlServerFact]
    public async Task An_opening_line_keeps_its_document_day_and_is_dated_in_the_party_ledger_on_the_cutoff_day()
    {
        await using var run = await Run.StartAsync();
        var customer = run.Party("CAR-000951", "SENTETIK DEFTER GUNU", salesCode: "120.01.SNT951", isCustomer: true);
        await run.SubmitAndApproveAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind,
            Csv("MIKRO,L-1,120.01.SNT951,Fatura,F-L1,2026-11-20,2027-02-01,TRY,150,100,,"), "ledger-day", _ => { });

        Assert.Equal("100|2026-11-20|2026-12-31|2026-12-31|2027-02-01", await run.ScalarAsync<string>(ItemDays));
        Assert.Equal([OpeningCutoff], await run.LedgerDaysAsync(customer, new(2026, 1, 1), new(2027, 12, 31)));
        Assert.Empty(await run.LedgerDaysAsync(customer, new(2026, 1, 1), new(2026, 12, 30)));
        Assert.Empty(await run.LedgerDaysAsync(customer, new(2027, 1, 1), new(2027, 12, 31)));
    }

    [SqlServerFact]
    public async Task A_line_left_after_the_voucher_waits_and_is_recorded_once_on_the_approved_late_day_not_on_the_approval_day()
    {
        await using var run = await Run.StartAsync();
        run.Clock = new SyntheticFinanceClock(LateNow);
        var customer = run.Party("CAR-000952", "SENTETIK GEC SATIR", salesCode: "120.01.SNT952", isCustomer: true);
        // The voucher is approved between the first and the second line: only the first one is in the opening.
        var reads = 0;
        run.Release.State = _ => ++reads == 1 ? FinanceOpeningReleaseStateV1.NotReleased : FinanceOpeningReleaseStateV1.Released;
        var batch = await run.StoppedAsync(Csv(
            "MIKRO,L-1,120.01.SNT952,Fatura,F-L1,2026-11-20,,TRY,100000,100000,,",
            "MIKRO,L-2,120.01.SNT952,Fatura,F-L2,2026-11-25,,TRY,20000,20000,,"), "late", (3, FinanceOpeningLedgerDayCodesV1.DecisionRequired));

        // S7: Accounting's voucher sees the 20.000 that is not recorded, and only the 100.000 that is.
        var (pending, amounts) = await run.VoucherSourceAsync(OpeningCutoff);
        Assert.Equal((FinanceOpeningVoucherSourceStatusV1.Read, FinanceOpeningVoucherSourceStatusV1.Read), (pending.Status, amounts.Status));
        var left = Assert.Single(pending.Lines);
        Assert.Equal((FinanceOpeningLateLedgerFormatV1.OpenItems, batch.BatchId, 3, "F-L2", "20000", Try, "TRY",
                FinanceOpeningLedgerDayCodesV1.DecisionRequired),
            (left.BatchKind, left.BatchId, left.LineNumber, left.DocumentNumber, left.Amount, left.CurrencyId, left.CurrencyCode, left.ReasonCode));
        var group = Assert.Single(amounts.Amounts);
        Assert.Equal((customer.CompanyAccountId, 1, "100000", "100000"),
            (group.CompanyAccountId, group.Items, group.Amount, group.LocalAmount));

        await using (var preparer = run.Open(CompanyA, Preparer))
        {
            Assert.Equal((400, FinanceOpeningLateLedgerCodesV1.StatementRequired),
                await Refused(() => Propose(preparer, batch, LateDay, "no-statement", notInOpening: false, line: 3)));
            Assert.Equal((400, FinanceOpeningLateLedgerCodesV1.ReasonRequired),
                await Refused(() => Propose(preparer, batch, LateDay, "no-reason", reason: " ", line: 3)));
            Assert.Equal((422, FinanceOpeningLateLedgerCodesV1.DayInvalid),
                await Refused(() => Propose(preparer, batch, OpeningCutoff, "on-cutoff", line: 3)));
            Assert.Equal((422, FinanceOpeningLateLedgerCodesV1.DayInvalid),
                await Refused(() => Propose(preparer, batch, new DateOnly(2027, 1, 11), "future", line: 3)));
            Assert.Equal((409, FinanceOpeningLateLedgerCodesV1.VersionConflict),
                await Refused(() => Propose(preparer, batch with { Version = batch.Version + 7 }, LateDay, "version", line: 3)));
            Assert.Equal((409, FinanceOpeningLateLedgerCodesV1.VersionConflict),
                await Refused(() => Propose(preparer, batch with { ContentSha256 = new string('a', 64) }, LateDay, "content", line: 3)));
            // Line 2 is recorded, line 4 does not exist, no line is no request.
            Assert.Equal((422, FinanceOpeningLateLedgerCodesV1.LinesInvalid),
                await Refused(() => Propose(preparer, batch, LateDay, "recorded", line: 2)));
            Assert.Equal((422, FinanceOpeningLateLedgerCodesV1.LinesInvalid),
                await Refused(() => Propose(preparer, batch, LateDay, "unknown", line: 4)));
            Assert.Equal((400, FinanceOpeningLateLedgerCodesV1.ValidationFailed),
                await Refused(() => Propose(preparer, batch, LateDay, "no-line", line: 0)));
            var proposed = await Propose(preparer, batch, LateDay, "propose", line: 3);
            var replay = await Propose(preparer, batch, LateDay, "propose", line: 3);
            Assert.Equal((false, true), (proposed.Replayed, replay.Replayed));
            Assert.Equivalent(proposed.Decision, replay.Decision, strict: true);
            Assert.Equal((409, FinanceOpeningLateLedgerCodesV1.IdempotencyConflict),
                await Refused(() => Propose(preparer, batch, LateDay.AddDays(1), "propose", line: 3)));
            Assert.Equal((409, FinanceOpeningLateLedgerCodesV1.AlreadyProposed),
                await Refused(() => Propose(preparer, batch, LateDay, "second", line: 3)));
            // The preparer also holds the approval name here, and still cannot decide the own proposal.
            Assert.Equal((409, FinanceOpeningLateLedgerCodesV1.SelfDecision),
                await Refused(() => Decide(preparer, proposed.Decision, "self")));
        }

        await using var approver = run.Open(CompanyA, Approver);
        // A proposal is not a decision: the line still waits.
        Assert.Equal((3, FinanceOpeningLedgerDayCodesV1.DecisionRequired), await run.BlockedAsync(approver, batch, "still"));
        var open = Assert.Single((await approver.Late.ListAsync(FinanceOpeningLateLedgerFormatV1.OpenItems, batch.BatchId, true, default)).Items);
        Assert.True(open is { NotInOpening: true, Status: FinanceOpeningLateLedgerFormatV1.Proposed, ProposedBy: Preparer });
        var approved = await Decide(approver, open, "approve");
        Assert.Equal((FinanceOpeningLateLedgerFormatV1.Approved, Approver, LateDay),
            (approved.Decision.Status, approved.Decision.DecidedBy, approved.Decision.LedgerOn));
        Assert.True((await Decide(approver, open, "approve")).Replayed);
        Assert.Equal((409, FinanceOpeningLateLedgerCodesV1.AlreadyDecided), await Refused(() => Decide(approver, open, "again")));

        Assert.Equal(2, (await run.ContinueAsync(approver, batch, "continue")).AppliedLines);
        Assert.Equal("100000|2026-11-20|2026-12-31|2026-12-31|;20000|2026-11-25|2027-01-05|2026-12-31|",
            await run.ScalarAsync<string>(ItemDays));
        Assert.Equal([OpeningCutoff, LateDay], await run.LedgerDaysAsync(customer, new(2026, 1, 1), new(2027, 12, 31)));
        (pending, amounts) = await run.VoucherSourceAsync(OpeningCutoff);
        Assert.Empty(pending.Lines);
        // The late item is never part of the approved opening voucher.
        Assert.Equal("100000", Assert.Single(amounts.Amounts).LocalAmount);
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType LIKE N'finance.opening-late-ledger.%'"));
        Assert.Equal(2, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType = N'finance.open-item.opening-batch-applied.v1'"));
    }

    [SqlServerFact]
    public async Task A_late_day_covers_only_its_lines_of_the_batch_it_was_read_from_and_the_batch_preparer_never_decides_it()
    {
        await using var run = await Run.StartAsync();
        run.Clock = new SyntheticFinanceClock(LateNow);
        run.Party("CAR-000971", "SENTETIK KAPSAM", salesCode: "120.01.SNT971", isCustomer: true);
        var other = run.Party("CAR-000972", "SENTETIK KAPSAM IKI", salesCode: "120.01.SNT972", isCustomer: true);
        run.Release.State = _ => FinanceOpeningReleaseStateV1.Released;
        var submitted = await run.SubmitAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, Csv(
            "MIKRO,L-1,120.01.SNT971,Fatura,F-L1,2026-11-20,,TRY,10,10,,", "MIKRO,L-2,120.01.SNT971,Fatura,F-L2,2026-11-21,,TRY,20,20,,",
            "MIKRO,L-3,120.01.SNT972,Fatura,F-L3,2026-11-22,,TRY,30,30,,"), "scope");
        await using var approver = run.Open(CompanyA, Approver);
        await Assert.ThrowsAsync<FinanceOpenItemOpeningBatchException>(() => run.ContinueAsync(approver, submitted, "scope-approve"));
        var batch = await approver.Service.ReadAsync(submitted.BatchId, forDecision: true, default);

        // What the screen needs is in one read: the waiting lines with their code, and whether the last day has passed.
        await using var preparer = run.Open(CompanyA, Preparer);
        var before = await ReadAsync();
        Assert.Equal((batch.Version, batch.ContentSha256, FinanceOpeningLateLedgerDeadlineStatesV1.Open, new DateOnly(2027, 1, 15), 3),
            (before.BatchVersion, before.ContentSha256, before.DeadlineState, before.LastDay, before.WaitingTotal));
        Assert.Equal([(2, "F-L1", "CAR-000971", "10"), (3, "F-L2", "CAR-000971", "20"), (4, "F-L3", "CAR-000972", "30")],
            before.WaitingLines.Select(line => (line.LineNumber, line.DocumentNumber, line.PartyCode, line.Amount)));
        Assert.All(before.WaitingLines, line => Assert.Equal(FinanceOpeningLedgerDayCodesV1.DecisionRequired, line.ReasonCode));

        // Another person proposes; the batch's own preparer still cannot decide.
        await using var proposer = run.Open(CompanyA, OtherPreparer);
        var first = (await Propose(proposer, batch, LateDay, "scope-first", line: 3)).Decision;
        Assert.Equal((batch.Version, batch.ContentSha256), (first.BatchVersion, first.ContentSha256));
        Assert.Equal(3, first.LineNumber);
        Assert.Equal((409, FinanceOpeningLateLedgerCodesV1.PreparerDecision), await Refused(() => Decide(preparer, first, "scope-preparer")));
        Assert.Equal((409, FinanceOpeningLateLedgerCodesV1.SelfDecision), await Refused(() => Decide(proposer, first, "scope-self")));
        await Decide(approver, first, "scope-first");

        // Only line 3 is written; lines 2 and 4 of the same batch still wait for their own decision.
        var stopped = await Assert.ThrowsAsync<FinanceOpenItemOpeningBatchException>(() => run.ContinueAsync(approver, batch, "scope-continue"));
        Assert.Equal([(2, FinanceOpeningLedgerDayCodesV1.DecisionRequired), (4, FinanceOpeningLedgerDayCodesV1.DecisionRequired)],
            stopped.Issues.Select(issue => (issue.LineNumber, issue.Code)));
        Assert.Equal("20|2026-11-21|2027-01-05|2026-12-31|", await run.ScalarAsync<string>(ItemDays));
        Assert.Equal([2, 4], (await ReadAsync()).WaitingLines.Select(line => line.LineNumber));

        // Each line has its own open proposal. Line 4 is taken out of the batch after its proposal: only a rejection is left.
        var third = (await Propose(proposer, batch, LateDay, "scope-third")).Decision;
        var second = (await Propose(proposer, batch, LateDay, "scope-second", line: 4)).Decision;
        Assert.Equal((2, 4, 1, 1), (third.LineNumber, second.LineNumber, third.Sequence, second.Sequence));
        await run.SeedPartyOpeningBalanceAsync(other, Try);
        await Assert.ThrowsAsync<FinanceOpenItemOpeningBatchException>(() => approver.Service.ExcludeLinesAsync(batch.BatchId, new ExcludeFinanceOpenItemOpeningLinesV1(
            batch.Version, batch.ContentSha256, [4], "SENTETIK tek tutarla acildi"), approver.Context, Key("scope-exclude"), default));
        var moved = await approver.Service.ReadAsync(batch.BatchId, forDecision: true, default);
        Assert.Equal((batch.Version + 1, 1), (moved.Version, moved.ExcludedLines));
        Assert.Equal((409, FinanceOpeningLateLedgerCodesV1.BatchChanged), await Refused(() => Decide(approver, second, "scope-moved")));
        Assert.Equal(FinanceOpeningLateLedgerFormatV1.Rejected, (await approver.Late.DecideAsync(second.Id,
            new DecideFinanceOpeningLateLedgerV1(false, second.Version, "SENTETIK dosya değişti"), approver.Context, Key("late-scope-reject"),
            default)).Decision.Status);
        // The batch version moved, the content and line 2 did not: its proposal stands.
        await Decide(approver, third, "scope-third");
        Assert.Equal(2, (await run.ContinueAsync(approver, moved, "scope-last")).AppliedLines);

        // The current last day is told as it is, also when nothing waits; the pinned one stays on each decision.
        run.Deadline.LastDay = new DateOnly(2027, 1, 9);
        var after = await ReadAsync();
        Assert.Equal((FinanceOpeningLateLedgerDeadlineStatesV1.Passed, new DateOnly(2027, 1, 9), 0, 3),
            (after.DeadlineState, after.LastDay, after.WaitingTotal, after.Items.Count));
        Assert.Equal([2, 3, 4], after.Items.Select(item => item.LineNumber));
        Assert.All(after.Items, item => Assert.Equal(new DateOnly(2027, 1, 15), item.AppliedLastDay));
        run.Deadline.LastDay = null;
        Assert.Equal((FinanceOpeningLateLedgerDeadlineStatesV1.NotConfigured, null), ((await ReadAsync()).DeadlineState, (await ReadAsync()).LastDay));

        // The schema holds the second rule too.
        Assert.Equal(547, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "UPDATE finance.OpeningLateLedgerDecisions SET BatchPreparedBy = DecidedBy"))).Number);

        Task<FinanceOpeningLateLedgerDecisionsV1> ReadAsync() =>
            preparer.Late.ListAsync(FinanceOpeningLateLedgerFormatV1.OpenItems, batch.BatchId, false, default);
    }

    [SqlServerFact]
    public async Task A_month_that_closes_after_the_approval_needs_a_new_decision_and_the_old_one_stays()
    {
        await using var run = await Run.StartAsync();
        run.Clock = new SyntheticFinanceClock(LateNow.AddMonths(1));
        run.Deadline.LastDay = new DateOnly(2027, 2, 28);
        run.Party("CAR-000953", "SENTETIK AY KAPANDI", salesCode: "120.01.SNT953", isCustomer: true);
        // The cut-off month itself is closed before the voucher: the line does not move to another day by itself.
        run.Periods.Closed.Add((2026, 12));
        var batch = await run.StoppedAsync(Csv("MIKRO,L-1,120.01.SNT953,Avans,AV-L1,2026-11-20,,TRY,10,10,,"), "closed",
            (2, FinanceOpeningLedgerDayCodesV1.PeriodNotOpen));

        await using var preparer = run.Open(CompanyA, Preparer);
        await using var approver = run.Open(CompanyA, Approver);
        var first = (await Propose(preparer, batch, LateDay, "first")).Decision;
        await Decide(approver, first, "first-approve");
        run.Periods.Closed.Add((2027, 1));
        Assert.Equal((2, FinanceOpeningLedgerDayCodesV1.PeriodNotOpen), await run.BlockedAsync(approver, batch, "january"));
        Assert.Equal((409, FinanceOpeningLateLedgerCodesV1.PeriodNotOpen), await Refused(() => Propose(preparer, batch, LateDay, "same-month")));

        var second = (await Propose(preparer, batch, new DateOnly(2027, 2, 3), "second")).Decision;
        // The day in the open proposal is checked again at its approval.
        run.Periods.Closed.Add((2027, 2));
        Assert.Equal((409, FinanceOpeningLateLedgerCodesV1.PeriodNotOpen), await Refused(() => Decide(approver, second, "february")));
        run.Periods.Closed.Remove((2027, 2));
        await Decide(approver, second, "second-approve");
        Assert.Equal(1, (await run.ContinueAsync(approver, batch, "recorded")).AppliedLines);

        Assert.Equal("1|2|2027-01-05;2|2|2027-02-03", await run.ScalarAsync<string>(
            "SELECT STRING_AGG(CONCAT(Sequence, '|', Status, '|', CONVERT(char(10), LedgerOn, 23)), ';') WITHIN GROUP (ORDER BY Sequence) "
            + "FROM finance.OpeningLateLedgerDecisions"));
        Assert.Equal("10|2026-11-20|2027-02-03|2026-12-31|", await run.ScalarAsync<string>(ItemDays));
        // The line is recorded: it is no pending line of the batch any more, so nothing more can be proposed for it.
        Assert.Equal((422, FinanceOpeningLateLedgerCodesV1.LinesInvalid),
            await Refused(() => Propose(preparer, batch, new DateOnly(2027, 2, 4), "third")));
    }

    [SqlServerFact]
    public async Task A_proposal_is_refused_when_nothing_waits_and_when_the_last_day_is_not_configured_or_not_readable()
    {
        await using var run = await Run.StartAsync();
        run.Clock = new SyntheticFinanceClock(LateNow);
        run.Party("CAR-000954", "SENTETIK SON GUN", salesCode: "120.01.SNT954", isCustomer: true);
        run.Release.State = _ => FinanceOpeningReleaseStateV1.Released;
        var batch = await run.StoppedAsync(Csv("MIKRO,L-1,120.01.SNT954,Fatura,F-L1,2026-11-20,,TRY,10,10,,"), "deadline",
            (2, FinanceOpeningLedgerDayCodesV1.DecisionRequired));
        await using var preparer = run.Open(CompanyA, Preparer);
        run.Deadline.LastDay = null;
        Assert.Equal((409, FinanceOpeningLateLedgerCodesV1.DeadlineNotConfigured), await Refused(() => Propose(preparer, batch, LateDay, "none")));
        run.Deadline.LastDay = new DateOnly(2027, 1, 15);
        // A last day whose setting version is unknown cannot be pinned on the proposal.
        run.Deadline.Version = null;
        Assert.Equal((503, FinanceOpeningLateLedgerCodesV1.OwnerUnavailable), await Refused(() => Propose(preparer, batch, LateDay, "no-version")));
        run.Deadline.Version = 7;
        run.Release.State = _ => FinanceOpeningReleaseStateV1.NotReleased;
        Assert.Equal((409, FinanceOpeningLateLedgerCodesV1.NotNeeded), await Refused(() => Propose(preparer, batch, LateDay, "normal")));
        run.Release.State = _ => FinanceOpeningReleaseStateV1.Unavailable;
        Assert.Equal((503, FinanceOpeningLateLedgerCodesV1.OwnerUnavailable), await Refused(() => Propose(preparer, batch, LateDay, "gate")));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpeningLateLedgerDecisions"));
    }

    [SqlServerFact]
    public async Task After_the_last_day_each_late_document_still_needs_and_can_get_its_own_decision_also_in_a_batch_approved_after_it()
    {
        await using var run = await Run.StartAsync();
        run.Clock = new SyntheticFinanceClock(LateNow.AddDays(10));
        run.Party("CAR-000973", "SENTETIK SON GUNDEN SONRA", salesCode: "120.01.SNT973", isCustomer: true);
        run.Release.State = _ => FinanceOpeningReleaseStateV1.Released;
        run.Guard(FinanceOpeningReleaseStateV1.Released, run.Deadline);
        // The last day is 15 January; the batch itself is submitted and approved on 20 January.
        var submitted = await run.SubmitAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, Csv(
            "MIKRO,L-1,120.01.SNT973,Fatura,F-L1,2026-11-20,,TRY,10,10,,", "MIKRO,L-2,120.01.SNT973,Fatura,F-L2,2026-11-21,,TRY,20,20,,"), "after");
        await using var approver = run.Open(CompanyA, Approver);
        await Assert.ThrowsAsync<FinanceOpenItemOpeningBatchException>(() => run.ContinueAsync(approver, submitted, "after-approve"));
        var batch = await approver.Service.ReadAsync(submitted.BatchId, forDecision: true, default);
        await using var preparer = run.Open(CompanyA, Preparer);
        var view = await preparer.Late.ListAsync(FinanceOpeningLateLedgerFormatV1.OpenItems, batch.BatchId, false, default);
        Assert.Equal((FinanceOpeningLateLedgerDeadlineStatesV1.Passed, new DateOnly(2027, 1, 15), 2), (view.DeadlineState, view.LastDay, view.WaitingTotal));

        await using var proposer = run.Open(CompanyA, OtherPreparer);
        var first = (await Propose(proposer, batch, LateDay, "after-first")).Decision;
        // The last day is not moved: the decision shows both days.
        Assert.Equal((new DateOnly(2027, 1, 15), 7L, new DateOnly(2027, 1, 20)),
            (first.AppliedLastDay, first.AppliedLastDayVersion, DateOnly.FromDateTime(first.ProposedAtUtc.UtcDateTime)));
        // The three people stay three.
        Assert.Equal((409, FinanceOpeningLateLedgerCodesV1.SelfDecision), await Refused(() => Decide(proposer, first, "after-self")));
        Assert.Equal((409, FinanceOpeningLateLedgerCodesV1.PreparerDecision), await Refused(() => Decide(preparer, first, "after-preparer")));
        await Decide(approver, first, "after-first");
        // The decision of line 2 writes line 2 only; line 3 has none and no batch-wide permission exists.
        Assert.Equal((3, FinanceOpeningLedgerDayCodesV1.DecisionRequired), await run.BlockedAsync(approver, batch, "after-continue"));
        Assert.Equal("10|2026-11-20|2027-01-05|2026-12-31|", await run.ScalarAsync<string>(ItemDays));

        // An approved decision of other content is no decision: neither the rule nor the cut-off guard lets the line pass.
        await Decide(approver, (await Propose(proposer, batch, LateDay, "after-second", line: 3)).Decision, "after-second");
        await run.ExecuteAsync("UPDATE finance.OpeningLateLedgerDecisions SET ContentSha256 = REPLICATE('a', 64) WHERE LineNumber = 3");
        Assert.Equal((3, FinanceOpeningLedgerDayCodesV1.DecisionRequired), await run.BlockedAsync(approver, batch, "after-content"));
        await Decide(approver, (await Propose(proposer, batch, LateDay, "after-third", line: 3)).Decision, "after-third");
        Assert.Equal(2, (await run.ContinueAsync(approver, batch, "after-last")).AppliedLines);
        Assert.Equal("2|1;3|1;3|2", await run.ScalarAsync<string>(
            "SELECT STRING_AGG(CONCAT(LineNumber, '|', Sequence), ';') WITHIN GROUP (ORDER BY LineNumber, Sequence) FROM finance.OpeningLateLedgerDecisions"));
        // No line, no decision.
        Assert.Equal(547, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "UPDATE finance.OpeningLateLedgerDecisions SET LineNumber = 0 WHERE LineNumber = 2"))).Number);
    }

    [SqlServerFact]
    public async Task The_preparer_finds_a_waiting_batch_and_the_approver_may_take_its_waiting_line_out_with_a_reason_which_completes_it()
    {
        await using var run = await Run.StartAsync();
        run.Clock = new SyntheticFinanceClock(LateNow);
        var customer = run.Party("CAR-000974", "SENTETIK CIKARMA", salesCode: "120.01.SNT974", isCustomer: true);
        run.Release.State = _ => FinanceOpeningReleaseStateV1.Released;
        const string second = "MIKRO,L-2,120.01.SNT974,Fatura,F-L2,2026-11-21,,TRY,20,20,,";
        var submitted = await run.SubmitAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind,
            Csv("MIKRO,L-1,120.01.SNT974,Fatura,F-L1,2026-11-20,,TRY,10,10,,", second), "out");
        await using var preparer = run.Open(CompanyA, Preparer);
        await using var approver = run.Open(CompanyA, Approver);
        Assert.Equal(0, (await preparer.Late.ListWaitingBatchesAsync(default)).Total);
        await Assert.ThrowsAsync<FinanceOpenItemOpeningBatchException>(() => run.ContinueAsync(approver, submitted, "out-approve"));
        var batch = await approver.Service.ReadAsync(submitted.BatchId, forDecision: true, default);

        var first = (await Propose(preparer, batch, LateDay, "out-first")).Decision;
        var queue = await preparer.Late.ListWaitingBatchesAsync(default);
        Assert.Equal(1, queue.Total);
        Assert.Equal(new FinanceOpeningLateLedgerQueueItemV1(FinanceOpeningLateLedgerFormatV1.OpenItems, batch.BatchId, batch.FileName, 2, 2, 1,
            Preparer, batch.SubmittedAtUtc, batch.DecidedAtUtc!.Value), Assert.Single(queue.Items));
        await Decide(approver, first, "out-first");

        // A line whose late day is approved does not wait any more: it is recorded, not taken out.
        Assert.Equal([(3, "ledgerOn", FinanceOpeningLedgerDayCodesV1.DecisionRequired)], await BlocksAsync());
        var approved = await Assert.ThrowsAsync<FinanceOpenItemOpeningBatchException>(() => ExcludeAsync(approver, "out-approved", 2, 3));
        Assert.Equal([(2, FinanceOpenItemOpeningBatchCodesV1.LineNotBlocked)], approved.Issues.Select(issue => (issue.LineNumber, issue.Code)));
        // The preparer holds the approval name here and still cannot take a line of the own batch out.
        Assert.Equal((409, FinanceOpenItemOpeningBatchCodesV1.SelfDecision),
            Refusal(await Assert.ThrowsAsync<FinanceOpenItemOpeningBatchException>(() => ExcludeAsync(preparer, "out-self", 3))));
        // What cannot be read is not taken for a waiting line.
        run.Release.State = _ => FinanceOpeningReleaseStateV1.Unavailable;
        Assert.Equal((503, FinanceOpenItemOpeningBatchCodesV1.OwnerUnavailable),
            Refusal(await Assert.ThrowsAsync<FinanceOpenItemOpeningBatchException>(() => ExcludeAsync(approver, "out-unread", 3))));
        run.Release.State = _ => FinanceOpeningReleaseStateV1.Released;

        var done = await ExcludeAsync(approver, "out", 3);
        Assert.Equal((1, 1, (string?)null), (done.Result.Batch.AppliedLines, done.Result.Batch.ExcludedLines, done.Result.Batch.ApplyFailureCode));
        Assert.True((await ExcludeAsync(approver, "out", 3)).Replayed);
        var lines = (await preparer.Service.ReadLinesAsync(batch.BatchId, forDecision: false, 0, 10, default)).Items;
        Assert.Equal([(2, FinanceOpenItemOpeningLineStatesV1.Applied, null),
            (3, FinanceOpenItemOpeningLineStatesV1.Excluded, new FinanceOpeningLineExclusionV1("SENTETIK acilista vardi", Approver, LateNow))],
            lines.Select(line => (line.LineNumber, line.State, line.Exclusion)));
        Assert.Equal("10|2026-11-20|2027-01-05|2026-12-31|", await run.ScalarAsync<string>(ItemDays));
        Assert.Equal([LateDay], await run.LedgerDaysAsync(customer, new(2026, 1, 1), new(2027, 12, 31)));
        Assert.Equal(0, (await preparer.Late.ListWaitingBatchesAsync(default)).Total);

        // Reason, person and instant stay together, only on a line that was taken out.
        foreach (var change in new[] { "ExcludedBy = NULL", "ExcludedAtUtc = NULL", "ExcludedReason = N' '", "Released = 0" })
            Assert.Equal(547, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
                $"UPDATE finance.OpenItemOpeningBatchLines SET {change} WHERE LineNumber = 3"))).Number);

        async Task<IEnumerable<(int, string, string)>> BlocksAsync() =>
            (await approver.Service.ReadPendingLinesAsync(batch.BatchId, default)).Items
                .SelectMany(line => line.Blocks.Select(block => (line.LineNumber, block.Field, block.Code)));

        Task<FinanceOpenItemOpeningDecisionOutcomeV1> ExcludeAsync(Scope scope, string key, params int[] numbers) =>
            scope.Service.ExcludeLinesAsync(batch.BatchId, new ExcludeFinanceOpenItemOpeningLinesV1(batch.Version, batch.ContentSha256, numbers,
                "SENTETIK acilista vardi"), scope.Context, Key(key), default);
    }

    [SqlServerFact]
    public async Task The_last_day_is_pinned_at_the_proposal_and_a_later_setting_changes_no_decision()
    {
        await using var run = await Run.StartAsync();
        run.Clock = new SyntheticFinanceClock(LateNow);
        run.Party("CAR-000960", "SENTETIK SABIT GUN", salesCode: "120.01.SNT960", isCustomer: true);
        run.Release.State = _ => FinanceOpeningReleaseStateV1.Released;
        var batch = await run.StoppedAsync(Csv("MIKRO,L-1,120.01.SNT960,Fatura,F-L1,2026-11-20,,TRY,10,10,,"), "pinned",
            (2, FinanceOpeningLedgerDayCodesV1.DecisionRequired));
        await using var preparer = run.Open(CompanyA, Preparer);
        // Nobody changed the setting: the agreed 15 January is answered with version 0, which is a version and not a missing one.
        run.Deadline.Version = 0;
        var proposed = (await Propose(preparer, batch, LateDay, "pinned")).Decision;
        Assert.Equal((new DateOnly(2027, 1, 15), 0L), (proposed.AppliedLastDay, proposed.AppliedLastDayVersion));

        // The setting is shortened to a day already passed, and the clock passes the pinned day too: the proposal was in time.
        run.Deadline.LastDay = new DateOnly(2027, 1, 2);
        run.Deadline.Version = 8;
        run.Clock = new SyntheticFinanceClock(LateNow.AddDays(10));
        run.Guard(FinanceOpeningReleaseStateV1.Released, run.Deadline);
        await using var approver = run.Open(CompanyA, Approver);
        var seen = Assert.Single((await approver.Late.ListAsync(FinanceOpeningLateLedgerFormatV1.OpenItems, batch.BatchId, true, default)).Items);
        Assert.Equal((new DateOnly(2027, 1, 15), 0L), (seen.AppliedLastDay, seen.AppliedLastDayVersion));
        await Decide(approver, seen, "pinned-approve");
        // The cut-off guard judges the line by the pinned day as well, not by today's setting.
        Assert.Equal(1, (await run.ContinueAsync(approver, batch, "pinned-recorded")).AppliedLines);
        Assert.Equal("2027-01-15|0", await run.ScalarAsync<string>(
            "SELECT CONCAT(CONVERT(char(10), AppliedLastDay, 23), '|', AppliedLastDayVersion) FROM finance.OpeningLateLedgerDecisions"));

        // Half a pin cannot be stored.
        var half = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(
            "UPDATE finance.OpeningLateLedgerDecisions SET AppliedLastDayVersion = NULL; SELECT 1;"));
        Assert.Equal(515, half.Number);
        var empty = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(
            "UPDATE finance.OpeningLateLedgerDecisions SET AppliedLastDayVersion = -1; SELECT 1;"));
        Assert.Equal(547, empty.Number);
    }

    [SqlServerFact]
    public async Task An_unreadable_cutoff_gate_or_period_records_no_line_of_any_kind()
    {
        await using var run = await Run.StartAsync();
        run.Party("CAR-000955", "SENTETIK OKUNAMADI", salesCode: "120.01.SNT955", isCustomer: true);
        // An advance: before FNS-D310 only invoices read the cut-off.
        var batch = await run.SubmitAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind,
            Csv("MIKRO,L-1,120.01.SNT955,Avans,AV-L1,2026-11-20,,TRY,10,10,,"), "unreadable");
        var cutoff = run.Cutoff;
        foreach (var fault in new[] { "cutoff", "gate", "period" })
        {
            run.Cutoff = fault == "cutoff" ? SyntheticFinanceOpeningCutoffDate.Answer(FinanceOpeningCutoffDateStatusV1.NotConfigured) : cutoff;
            run.Release.State = _ => fault == "gate" ? FinanceOpeningReleaseStateV1.Unavailable : FinanceOpeningReleaseStateV1.NotReleased;
            run.Periods.Unreadable = fault == "period";
            await using var scope = run.Open(CompanyA, Approver);
            var refused = await Assert.ThrowsAsync<FinanceOpenItemOpeningBatchException>(() => run.ContinueAsync(scope, batch, "f-" + fault));
            Assert.Equal((503, FinanceOpenItemOpeningBatchCodesV1.OwnerUnavailable), Refusal(refused));
            Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpenItems"));
            // The first decision was stored before its lines were tried; the application continues at that approved version.
            batch = batch with { Version = await run.ScalarAsync<long>("SELECT Version FROM finance.OpenItemOpeningBatches") };
            Assert.Equal(2, batch.Version);
        }

        run.Periods.Unreadable = false;
        await using var retry = run.Open(CompanyA, Approver);
        Assert.Equal(1, (await run.ContinueAsync(retry, batch, "retry")).AppliedLines);
    }

    [SqlServerFact]
    public async Task A_line_chosen_as_deadlock_victim_is_read_again_and_recorded_once_with_one_audit_event()
    {
        await using var run = await Run.StartAsync();
        run.Party("CAR-000956", "SENTETIK KILIT", salesCode: "120.01.SNT956", isCustomer: true);
        await run.ExecuteAsync("CREATE TABLE dbo.SentetikDeadlock (Id int PRIMARY KEY, V int NOT NULL); INSERT dbo.SentetikDeadlock VALUES (1, 0), (2, 0);");
        var reads = 0;
        run.Release.Before = async (connection, transaction) =>
        {
            if (++reads != 1) return;
            await using var other = new SqlConnection(run.Factory.DatabaseConnectionString);
            await other.OpenAsync();
            await using var held = (SqlTransaction)await other.BeginTransactionAsync();
            await Execute(other, held, "SET DEADLOCK_PRIORITY HIGH; UPDATE dbo.SentetikDeadlock SET V = 1 WHERE Id = 2");
            await Execute((SqlConnection)connection, (SqlTransaction)transaction,
                "SET DEADLOCK_PRIORITY LOW; UPDATE dbo.SentetikDeadlock SET V = 1 WHERE Id = 1");
            var crossing = Execute(other, held, "UPDATE dbo.SentetikDeadlock SET V = 2 WHERE Id = 1");
            var victim = await Assert.ThrowsAsync<SqlException>(() => Execute((SqlConnection)connection, (SqlTransaction)transaction,
                "UPDATE dbo.SentetikDeadlock SET V = 2 WHERE Id = 2"));
            Assert.Equal(1205, victim.Number);
            await crossing;
            await held.RollbackAsync();
            throw victim;
        };
        var decided = await run.SubmitAndApproveAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind,
            Csv("MIKRO,L-1,120.01.SNT956,Fatura,F-L1,2026-11-20,,TRY,10,10,,"), "deadlock", _ => { });
        Assert.Equal((1, 2), (decided.AppliedLines, reads));
        Assert.Equal("1|1|1", await run.ScalarAsync<string>("""
            SELECT CONCAT((SELECT COUNT(*) FROM finance.OpenItems), '|', (SELECT COUNT(*) FROM finance.OpenItemSourceBatches), '|',
                (SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType = N'finance.open-item.opening-batch-applied.v1'))
            """));

        static async Task Execute(SqlConnection connection, SqlTransaction transaction, string sql)
        {
            await using var command = new SqlCommand(sql, connection, transaction);
            await command.ExecuteNonQueryAsync();
        }
    }

    [SqlServerFact]
    public async Task The_real_accounting_month_cannot_close_while_a_line_is_written_and_a_closed_one_leaves_the_line_waiting()
    {
        await using var run = await Run.StartAsync();
        run.Cutoff = SyntheticFinanceOpeningCutoffDate.Found(new DateOnly(2026, 11, 30));
        run.Party("CAR-000957", "SENTETIK DONEM", salesCode: "120.01.SNT957", isCustomer: true);
        var period = await OpenNovemberAsync(run);
        var closes = 0;
        run.PeriodsFor = (database, company, user) => new AfterPeriodRead(
            new FinanceOpeningLedgerPeriodPortV1(database, company, user, new OpeningApprovalAuthority()), async () =>
        {
            closes++;
            // The line read the month and has not committed: the real period writer must not get past it.
            var blocked = await Record.ExceptionAsync(() => CloseAsync(run, period, failFast: true));
            Assert.Equal(1222, Assert.IsType<SqlException>(blocked?.GetBaseException()).Number);
        });
        await run.SubmitAndApproveAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind,
            Csv("MIKRO,L-1,120.01.SNT957,Fatura,F-L1,2026-11-20,,TRY,10,10,,"), "before-close", _ => { });
        Assert.Equal(1, closes);

        // Other order: the month closes first, so the next line is not written on the cut-off day.
        run.PeriodsFor = (database, company, user) => new FinanceOpeningLedgerPeriodPortV1(database, company, user, new OpeningApprovalAuthority());
        await CloseAsync(run, period, failFast: false);
        var waiting = await run.StoppedAsync(Csv("MIKRO,L-2,120.01.SNT957,Fatura,F-L2,2026-11-21,,TRY,20,20,,"), "after-close",
            (2, FinanceOpeningLedgerDayCodesV1.PeriodNotOpen));

        // The answer is only for a person with an opening permission; without one the month is not told, not even as closed.
        run.PeriodsFor = (database, company, user) =>
            new FinanceOpeningLedgerPeriodPortV1(database, company, user, new OpeningApprovalAuthority(granted: false));
        await using (var approver = run.Open(CompanyA, Approver))
            Assert.Equal((503, FinanceOpenItemOpeningBatchCodesV1.OwnerUnavailable), Refusal(
                await Assert.ThrowsAsync<FinanceOpenItemOpeningBatchException>(() => run.ContinueAsync(approver, waiting, "no-permission"))));
        Assert.Equal("10|2026-11-20|2026-11-30|2026-11-30|", await run.ScalarAsync<string>(ItemDays));
    }

    [SqlServerFact]
    public async Task The_ledger_day_migration_does_not_guess_a_day_and_its_Down_refuses_while_a_day_or_a_proposal_exists()
    {
        await using var run = await Run.StartAsync();
        run.Clock = new SyntheticFinanceClock(LateNow);
        var up = Assert.IsType<SqlOperation>(new AddOpeningLedgerDay().UpOperations[0]).Sql;
        var down = Assert.IsType<SqlOperation>(new AddOpeningLedgerDay().DownOperations[0]).Sql;
        await run.ExecuteAsync(up);
        await run.ExecuteAsync(down);

        run.Party("CAR-000958", "SENTETIK GECIS", salesCode: "120.01.SNT958", isCustomer: true);
        run.Release.State = _ => FinanceOpeningReleaseStateV1.Released;
        var batch = await run.StoppedAsync(Csv("MIKRO,L-1,120.01.SNT958,Fatura,F-L1,2026-11-20,,TRY,10,10,,"), "migration",
            (2, FinanceOpeningLedgerDayCodesV1.DecisionRequired));
        await run.ExecuteAsync(down);
        await using (var preparer = run.Open(CompanyA, Preparer)) await Propose(preparer, batch, LateDay, "migration-propose");
        Assert.Equal(52790, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(down))).Number);
        // An opening item without its days cannot be stored; the same holds for a day on any other item.
        run.Release.State = _ => FinanceOpeningReleaseStateV1.NotReleased;
        await using (var approver = run.Open(CompanyA, Approver)) await run.ContinueAsync(approver, batch, "migration-continue");
        Assert.Equal(52791, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(up))).Number);
        foreach (var change in new[] { "LedgerOn = NULL", "OpeningCutoffOn = NULL", "LedgerOn = '2026-12-30'",
                     "SourceKind = 'opening.instrument-reopened-receivable.v1'" })
            Assert.Equal(547, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync($"UPDATE finance.OpenItems SET {change}"))).Number);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpenItems"));
    }

    [SqlServerFact]
    public async Task The_voucher_source_values_each_item_at_its_own_rate_and_refuses_a_weaker_transaction()
    {
        await using var run = await Run.StartAsync();
        var customer = run.Party("CAR-000959", "SENTETIK DOVIZ", salesCode: "120.01.SNT959", isCustomer: true);
        await run.SubmitAndApproveAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, Csv(
            "MIKRO,L-1,120.01.SNT959,Fatura,F-L1,2026-11-20,,EUR,1200,1000,40,40000",
            "MIKRO,L-2,120.01.SNT959,Fatura,F-L2,2026-11-25,,EUR,500,500,42,21000"), "fx", _ => { });
        var (_, amounts) = await run.VoucherSourceAsync(OpeningCutoff);
        // The open part of each invoice, never its original amount, at its own rate: 40.000 + 21.000 = 61.000 TL.
        Assert.Equal([("40", "1000", "40000.00"), ("42", "500", "21000.00")],
            amounts.Amounts.Select(group => (group.ExchangeRate, group.Amount, group.LocalAmount)));
        Assert.All(amounts.Amounts, group => Assert.Equal(customer.CompanyAccountId, group.CompanyAccountId));
        Assert.Empty(amounts.MissingRates);

        await using var connection = new SqlConnection(run.Factory.DatabaseConnectionString);
        await connection.OpenAsync();
        await using var weak = (SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        var port = new FinanceOpeningVoucherSourceReadPortV1(Company(CompanyA));
        Assert.Equal(FinanceOpeningVoucherSourceStatusV1.Unavailable, (await port.ReadPendingLinesAsync(connection, weak, CompanyA)).Status);
        Assert.Equal(FinanceOpeningVoucherSourceStatusV1.Unavailable,
            (await port.ReadOpenItemAmountsAsync(connection, weak, CompanyA, OpeningCutoff)).Status);
    }

    // ---- helpers -------------------------------------------------------------------------------------------------------

    private static Task<FinanceOpeningLateLedgerResultV1> Propose(Scope scope, FinanceOpenItemOpeningBatchViewV1 batch, DateOnly day,
        string key, string reason = "SENTETIK gec satir", bool notInOpening = true, int line = 2) => scope.Late.ProposeAsync(
        new ProposeFinanceOpeningLateLedgerV1(FinanceOpeningLateLedgerFormatV1.OpenItems, batch.BatchId, batch.Version, batch.ContentSha256,
            line, day, reason, notInOpening),
        scope.Context, Key("late-" + key), default);

    private static Task<FinanceOpeningLateLedgerResultV1> Decide(Scope scope, FinanceOpeningLateLedgerDecisionV1 decision, string key) =>
        scope.Late.DecideAsync(decision.Id, new DecideFinanceOpeningLateLedgerV1(true, decision.Version, null), scope.Context,
            Key("late-decide-" + key), default);

    private static async Task<(int Status, string Code)> Refused(Func<Task> action)
    {
        var refused = await Assert.ThrowsAsync<FinanceOpeningLateLedgerException>(action);
        return (refused.Status, refused.Code);
    }

    private static CompanyContext Company(Guid companyId)
    {
        var company = new CompanyContext();
        company.Set(companyId);
        return company;
    }

    private static readonly Guid PeriodMaker = Guid.Parse("d4710000-0000-4000-8000-000000000011");
    private static readonly Guid PeriodChecker = Guid.Parse("d4710000-0000-4000-8000-000000000012");

    private static AccountingCommandMetadata PeriodMetadata(Guid actor) => new(actor.ToString("D"),
        AccountingPermissionManifestV1.PeriodsClose, [], "SENTETIK opening period", null, Guid.NewGuid().ToString("D"), "Web");

    private static async Task<Guid> OpenNovemberAsync(Run run)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
        var store = scope.ServiceProvider.GetRequiredService<AccountingStore>();
        var id = Guid.NewGuid();
        var (created, _) = await store.ProposePeriodAsync(id, new(2026, 11, 1), new(2026, 11, 30), PeriodMaker, PeriodMetadata(PeriodMaker));
        await store.ApprovePeriodAsync(id, created.Version, PeriodChecker, PeriodMetadata(PeriodChecker));
        await AccountingPeriodCarrySqlFixture.PrepareAsync(run.Factory, CompanyA, id, PeriodChecker);
        return id;
    }

    private static async Task CloseAsync(Run run, Guid period, bool failFast)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
        if (failFast)
        {
            var database = scope.ServiceProvider.GetRequiredService<AccountingDbContext>().Database;
            await database.OpenConnectionAsync();
            await database.ExecuteSqlRawAsync("SET LOCK_TIMEOUT 0");
        }

        await AccountingPeriodCarrySqlFixture.Store(scope.ServiceProvider, run.Factory.Services, PeriodChecker)
            .ClosePeriodAsync(period, 2, PeriodChecker, PeriodMetadata(PeriodChecker));
    }

    /// <summary>SENTETIK: only the opening approval, so without accounting.periods.read. Not a grant.</summary>
    private sealed class OpeningApprovalAuthority(bool granted = true) : IErpAuthorityRevalidationService
    {
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId,
            CancellationToken cancellationToken = default) => Task.FromResult(granted && permission == ErpPermissions.FinanceOpeningBalancesApprove
            ? new PermissionScope(true, true, new HashSet<string>(StringComparer.Ordinal), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>())
            : PermissionScope.Denied);
    }

    private sealed partial class Run
    {
        /// <summary>Submits and approves a receivables file whose application stops with exactly this line block.</summary>
        public async Task<FinanceOpenItemOpeningBatchViewV1> StoppedAsync(byte[] file, string key, (int Line, string Code) block)
        {
            var submitted = await SubmitAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, file, key);
            await using var scope = Open(CompanyA, Approver);
            Assert.Equal(block, await BlockedAsync(scope, submitted, key + "-approve"));
            return await scope.Service.ReadAsync(submitted.BatchId, forDecision: true, default);
        }

        public async Task<(int Line, string Code)> BlockedAsync(Scope scope, FinanceOpenItemOpeningBatchViewV1 batch, string key)
        {
            var refused = await Assert.ThrowsAsync<FinanceOpenItemOpeningBatchException>(() => ContinueAsync(scope, batch, key));
            Assert.Equal((409, FinanceOpenItemOpeningBatchCodesV1.ApplyRefused), Refusal(refused));
            var issue = Assert.Single(refused.Issues);
            return (issue.LineNumber, issue.Code);
        }

        /// <summary>The approver's approve decision, which also continues an approved batch whose application stopped.</summary>
        public async Task<FinanceOpenItemOpeningDecisionResultV1> ContinueAsync(Scope scope, FinanceOpenItemOpeningBatchViewV1 batch, string key) =>
            (await scope.Service.DecideAsync(batch.BatchId,
                new DecideFinanceOpenItemOpeningBatchV1(true, batch.Version, batch.ContentSha256, null), scope.Context, Key(key), default)).Result;

        public async Task<(FinanceOpeningPendingLinesAnswerV1 Pending, FinanceOpeningOpenItemAmountsAnswerV1 Amounts)> VoucherSourceAsync(
            DateOnly cutoff)
        {
            await using var connection = new SqlConnection(Factory.DatabaseConnectionString);
            await connection.OpenAsync();
            await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.Serializable);
            var port = new FinanceOpeningVoucherSourceReadPortV1(FinanceOpenItemOpeningBatchSqlServerRelationalAcceptanceTests.Company(CompanyA));
            var answer = (await port.ReadPendingLinesAsync(connection, transaction, CompanyA),
                await port.ReadOpenItemAmountsAsync(connection, transaction, CompanyA, cutoff));
            await transaction.CommitAsync();
            return answer;
        }

        public async Task<DateOnly[]> LedgerDaysAsync(Party party, DateOnly from, DateOnly to)
        {
            await using var scope = Open(CompanyA, Approver);
            var read = await new PartyLedgerService(scope.Db, scope.Company, new FixedCurrentUser(Approver, CompanyA), new AllowedPermissions())
                .ReadAuthorizedAsync(scope.Context, new PartyLedgerRequest(party.PartyId, party.CompanyAccountId, from, to), default);
            Assert.Equal(PartyLedgerOutcome.Found, read.Outcome);
            return [.. read.Ledger!.Currencies.SelectMany(currency => currency.Entries).Select(entry => entry.OccurredOn).Order()];
        }
    }
}
