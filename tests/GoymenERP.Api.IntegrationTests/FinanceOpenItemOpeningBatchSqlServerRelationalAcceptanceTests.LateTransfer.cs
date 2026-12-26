using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// kural + YOL-D152 + YOL-D264 against a REAL SQL Server: the late ("ek") open item opening batch. The opening journal gate
/// and the Settings last day are SYNTHETIC ports (<see cref="SyntheticOpeningLateTransfer"/>), so these facts prove the batch
/// rules, the store and its constraints (THROW 52769, the completion index), not an Accounting or Settings outcome. Every
/// code, name and amount is SENTETIK / NOT_ENV test data.
/// </summary>
public sealed partial class FinanceOpenItemOpeningBatchSqlServerRelationalAcceptanceTests
{
    private const int LateTransferDownGuardNumber = 52769;
    private const string LateReason = "SENTETIK gec devir: kesimden sonra gelen belge";

    [SqlServerFact]
    public async Task A_late_batch_after_the_opening_journal_is_approved_with_its_reason_and_records_its_open_items()
    {
        await using var run = await Run.StartAsync();
        run.Party("CAR-000301", "SENTETIK GEC ALFA", salesCode: "120.01.SNT301", isCustomer: true);
        run.Late.Posted();
        run.Late.LastDayFromToday(5);
        var submitted = await run.SubmitAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind,
            Csv("MIKRO,L1-1,CAR-000301,Fatura,SNT-GF-1,2026-12-20,,TRY,250,250,,"), "late-1");

        var result = await ApproveLateAsync(run, submitted, "late-1", LateReason);

        Assert.Equal((FinanceOpenItemOpeningBatchStatusesV1.Approved, 1, 1, LateReason),
            (result.Batch.Status, result.AppliedLines, result.TotalLines, result.Batch.DecisionReason));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OpenItems i JOIN finance.OpenItemOpeningBatchLines l ON l.OpenItemId = i.Id "
            + "WHERE l.SourceId = N'L1-1' AND i.OutstandingAmountText = N'250'"));
        // The two-person approval and the source link stay on the batch the line came from (the SQL closing guard reads them).
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OpenItemOpeningBatches WHERE Id = @id AND DecidedBy <> SubmittedBy AND DecisionReason = @reason",
            ("@id", submitted.BatchId), ("@reason", LateReason)));
    }

    [SqlServerFact]
    public async Task A_late_batch_without_a_reason_is_refused_and_nothing_is_recorded()
    {
        await using var run = await Run.StartAsync();
        run.Party("CAR-000302", "SENTETIK GEC BETA", salesCode: "120.01.SNT302", isCustomer: true);
        run.Late.Posted();
        var submitted = await run.SubmitAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind,
            Csv("MIKRO,L2-1,CAR-000302,Fatura,SNT-GF-2,2026-12-20,,TRY,90,90,,"), "late-2");

        await using (var scope = run.Open(CompanyA, Approver))
        {
            var approve = new DecideFinanceOpenItemOpeningBatchV1(true, submitted.Version, submitted.ContentSha256, "   ");
            Assert.Equal((400, FinanceOpenItemOpeningBatchCodesV1.LateReasonRequired), Refusal(
                await Assert.ThrowsAsync<FinanceOpenItemOpeningBatchException>(
                    () => scope.Service.DecideAsync(submitted.BatchId, approve, scope.Context, Key("late-2-a"), default))));
        }

        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpenItemOpeningBatches WHERE [Status] = 1"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpenItems"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpenItemOpeningBatchCommands WHERE CommandName = N'finance.open-item-opening-batch.decide'"));
    }

    [SqlServerFact]
    public async Task The_same_document_twice_in_a_late_file_or_held_by_a_waiting_batch_is_refused()
    {
        await using var run = await Run.StartAsync();
        run.Party("CAR-000303", "SENTETIK GEC GAMA", salesCode: "120.01.SNT303", isCustomer: true);
        run.Late.Posted();
        await run.SubmitAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind,
            Csv("MIKRO,L3-1,CAR-000303,Fatura,SNT-GF-3,2026-12-20,,TRY,40,40,,"), "late-3");

        await using var scope = run.Open(CompanyA, Preparer);
        var preview = await scope.Service.PreviewAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, "SENTETIK-gec-3b.csv",
            Csv("MIKRO,L3-2,CAR-000303,Fatura,SNT-GF-4,2026-12-20,,TRY,10,10,,",
                "MIKRO,L3-3,CAR-000303,Fatura,SNT-GF-4,2026-12-21,,TRY,10,10,,",
                "MIKRO,L3-4,CAR-000303,Fatura,SNT-GF-3,2026-12-20,,TRY,40,10,,"), default);
        // In one file the document comes once; a document a submitted (not yet recorded) batch holds is not completed.
        Assert.Equal([(3, "documentNumber", FinanceOpenItemOpeningBatchCodesV1.DocumentDuplicate),
                (4, "documentNumber", FinanceOpenItemOpeningBatchCodesV1.DocumentInOpenBatch)],
            preview.Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)));
    }

    [SqlServerFact]
    public async Task A_late_batch_approved_after_the_last_day_records_only_the_line_with_its_own_decision_and_the_other_is_excluded()
    {
        await using var run = await Run.StartAsync();
        run.Clock = new SyntheticFinanceClock(LateNow);
        run.Party("CAR-000304", "SENTETIK GEC DELTA", salesCode: "120.01.SNT304", isCustomer: true);
        run.Late.Posted();
        run.Release.State = _ => FinanceOpeningReleaseStateV1.Released;
        SetLastDay(run, new DateOnly(2027, 1, 9));
        // As the host answers today: the decided default, version 0 of the setting.
        run.Deadline.Version = 0;
        var submitted = await run.SubmitAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind,
            Csv("MIKRO,L4-1,CAR-000304,Fatura,SNT-GF-41,2026-12-20,,TRY,70,70,,",
                "MIKRO,L4-2,CAR-000304,Fatura,SNT-GF-42,2026-12-21,,TRY,30,30,,"), "late-4");

        await using var approver = run.Open(CompanyA, Approver);
        var approve = new DecideFinanceOpenItemOpeningBatchV1(true, submitted.Version, submitted.ContentSha256, LateReason);
        var stopped = await Assert.ThrowsAsync<FinanceOpenItemOpeningBatchException>(
            () => approver.Service.DecideAsync(submitted.BatchId, approve, approver.Context, Key("late-4-a"), default));
        // Not a hard refusal: the batch is approved, and no line passes without the approved late-day decision.
        Assert.Equal((409, FinanceOpenItemOpeningBatchCodesV1.ApplyRefused), Refusal(stopped));
        Assert.Equal([(2, FinanceOpeningLateTransferCodesV1.AfterLastDay), (3, FinanceOpeningLateTransferCodesV1.AfterLastDay)],
            stopped.Issues.Select(issue => (issue.LineNumber, issue.Code)));
        var pending = await approver.Service.ReadPendingLinesAsync(submitted.BatchId, default);
        Assert.All(pending.Items, line => Assert.Contains(line.Blocks, block => block.Code == FinanceOpeningLateTransferCodesV1.AfterLastDay));
        var view = await approver.Service.ReadAsync(submitted.BatchId, forDecision: true, default);

        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpenItems"));

        // kural: the last day is not moved and opens nothing for the batch; one line gets its own decision and only it passes.
        await using (var preparer = run.Open(CompanyA, Preparer))
        await using (var second = run.Open(CompanyA, SecondApprover))
            await Decide(second, (await Propose(preparer, view, LateDay, "late-4-p")).Decision, "late-4-d");
        stopped = await Assert.ThrowsAsync<FinanceOpenItemOpeningBatchException>(() => approver.Service.DecideAsync(submitted.BatchId,
            approve with { ExpectedVersion = view.Version }, approver.Context, Key("late-4-b"), default));
        Assert.Equal([(3, FinanceOpeningLateTransferCodesV1.AfterLastDay)], stopped.Issues.Select(issue => (issue.LineNumber, issue.Code)));
        Assert.Equal("70|2026-12-20|2027-01-05|2026-12-31|", await run.ScalarAsync<string>(ItemDays));

        view = await approver.Service.ReadAsync(submitted.BatchId, forDecision: true, default);
        var excluded = await approver.Service.ExcludeLinesAsync(submitted.BatchId,
            new ExcludeFinanceOpenItemOpeningLinesV1(view.Version, submitted.ContentSha256, [3], "SENTETIK son gunden sonra kabul edilmedi"),
            approver.Context, Key("late-4-c"), default);
        Assert.Equal((1, 1), (excluded.Result.AppliedLines, excluded.Result.Batch.ExcludedLines));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpenItems"));
    }

    [SqlServerFact]
    public async Task K07_after_the_last_day_a_line_passes_once_with_the_one_late_day_decision_of_another_person_and_not_without_it()
    {
        await using var run = await Run.StartAsync();
        run.Clock = new SyntheticFinanceClock(LateNow);
        run.Party("CAR-000312", "SENTETIK GEC TEK KARAR", salesCode: "120.01.SNT312", isCustomer: true);
        run.Late.Posted();
        run.Release.State = _ => FinanceOpeningReleaseStateV1.Released;
        SetLastDay(run, new DateOnly(2027, 1, 15));
        var submitted = await run.SubmitAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind,
            Csv("MIKRO,LC-1,CAR-000312,Fatura,SNT-GF-12,2026-12-20,,TRY,70,70,,"), "late-12");
        await using var preparer = run.Open(CompanyA, Preparer);
        await using var approver = run.Open(CompanyA, Approver);
        await using var second = run.Open(CompanyA, SecondApprover);
        await using var proposer = run.Open(CompanyA, OtherPreparer);
        async Task<FinanceOpenItemOpeningDecisionResultV1> ContinueLateAsync(Scope scope, long version, string key) =>
            (await scope.Service.DecideAsync(submitted.BatchId, new DecideFinanceOpenItemOpeningBatchV1(true, version,
                submitted.ContentSha256, LateReason), scope.Context, Key(key), default)).Result;
        async Task<string[]> StoppedAsync(string key) => [.. (await Assert.ThrowsAsync<FinanceOpenItemOpeningBatchException>(
            () => ContinueLateAsync(approver, 2, key))).Issues.Select(issue => issue.Code)];

        // Approved in time: the voucher is out, so the line waits for its ledger day.
        await Assert.ThrowsAsync<FinanceOpenItemOpeningBatchException>(() => ContinueLateAsync(approver, submitted.Version, "late-12-a"));
        var view = await approver.Service.ReadAsync(submitted.BatchId, forDecision: true, default);
        Assert.Equal((2L, FinanceOpeningLedgerDayCodesV1.DecisionRequired), (view.Version, view.ApplyFailureCode));
        var proposed = (await Propose(proposer, view, LateDay, "late-12-p")).Decision;

        // The last day is shortened behind the approval: from now on the line is one after the last day.
        SetLastDay(run, new DateOnly(2027, 1, 2));
        Assert.Equal([FinanceOpeningLateTransferCodesV1.AfterLastDay], await StoppedAsync("late-12-b"));
        // One person never takes both steps: neither the proposer nor the person who prepared the file decides.
        Assert.Equal((409, FinanceOpeningLateLedgerCodesV1.SelfDecision), await Refused(() => Decide(proposer, proposed, "late-12-self")));
        Assert.Equal((409, FinanceOpeningLateLedgerCodesV1.PreparerDecision), await Refused(() => Decide(preparer, proposed, "late-12-file")));
        Assert.Equal([FinanceOpeningLateTransferCodesV1.AfterLastDay], await StoppedAsync("late-12-c"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpenItems"));

        await Decide(second, proposed, "late-12-d");
        Assert.Equal((1, 1), (await ContinueLateAsync(approver, 2, "late-12-e")) is { } passed ? (passed.AppliedLines, passed.TotalLines) : default);
        // Nothing waits any more: continuing a finished file answers its state and records nothing again; no second decision
        // can be proposed.
        var again = await ContinueLateAsync(approver, 2, "late-12-f");
        Assert.Equal((1, 1), (again.AppliedLines, again.TotalLines));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpenItems"));
        SetLastDay(run, new DateOnly(2027, 1, 15));
        Assert.Equal((422, FinanceOpeningLateLedgerCodesV1.LinesInvalid), await Refused(() => Propose(proposer, view, LateDay, "late-12-g")));
        Assert.Equal("70|2026-12-20|2027-01-05|2026-12-31|", await run.ScalarAsync<string>(ItemDays));
        Assert.Equal("SENTETIK-onaylayan-2|2027-01-10|SENTETIK gec satir", await run.ScalarAsync<string>(
            "SELECT CONCAT(LateAcceptedBy COLLATE DATABASE_DEFAULT, '|', CONVERT(char(10), LateAcceptedAtUtc, 23), '|', LateAcceptanceReason) "
            + "FROM finance.OpenItemOpeningBatchLines WHERE SourceId = N'LC-1'"));
        // Half of the trace cannot stay (CK_OpenItemOpeningBatchLines_Late).
        await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "UPDATE finance.OpenItemOpeningBatchLines SET LateAcceptanceReason = NULL WHERE SourceId = N'LC-1'"));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType = N'finance.open-item.opening-batch-applied.v1'"));
    }

    /// <summary>The one Settings last day, as both the batch gate and the late-day proposal read it.</summary>
    private static void SetLastDay(Run run, DateOnly lastDay)
    {
        run.Late.Deadline = new FinanceOpeningLateTransferDeadlineAnswerV1(FinanceOpeningLateTransferDeadlineStatusV1.Found, lastDay, null);
        run.Deadline.LastDay = lastDay;
    }

    [SqlServerFact]
    public async Task An_unreadable_gate_or_last_day_refuses_the_late_batch_and_nothing_is_assumed()
    {
        await using var run = await Run.StartAsync();
        run.Party("CAR-000305", "SENTETIK GEC EPSILON", salesCode: "120.01.SNT305", isCustomer: true);
        var file = Csv("MIKRO,L5-1,CAR-000305,Fatura,SNT-GF-5,2026-12-20,,TRY,60,60,,");
        run.Late.Gate = FinanceOpeningJournalGateAnswerV1.Unavailable(FinanceOpeningCutoffDateUnavailableCodesV1.SourceUnavailable);
        await using (var scope = run.Open(CompanyA, Preparer))
        {
            Assert.Equal((503, FinanceOpenItemOpeningBatchCodesV1.LateGateUnavailable), Refusal(await Assert.ThrowsAsync<FinanceOpenItemOpeningBatchException>(
                () => scope.Service.PreviewAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, "SENTETIK-gec-5.csv", file, default))));
        }

        run.Late.Gate = FinanceOpeningJournalGateAnswerV1.NotPosted;
        var submitted = await run.SubmitAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, file, "late-5");
        run.Late.Gate = FinanceOpeningJournalGateAnswerV1.Unavailable(FinanceOpeningCutoffDateUnavailableCodesV1.NotRegistered);
        await using (var scope = run.Open(CompanyA, Approver))
        {
            var approve = new DecideFinanceOpenItemOpeningBatchV1(true, submitted.Version, submitted.ContentSha256, LateReason);
            Assert.Equal((503, FinanceOpenItemOpeningBatchCodesV1.LateGateUnavailable), Refusal(await Assert.ThrowsAsync<FinanceOpenItemOpeningBatchException>(
                () => scope.Service.DecideAsync(submitted.BatchId, approve, scope.Context, Key("late-5-a"), default))));
            run.Late.Posted();
            run.Late.Deadline = new FinanceOpeningLateTransferDeadlineAnswerV1(FinanceOpeningLateTransferDeadlineStatusV1.NotConfigured, null, null);
            Assert.Equal((503, FinanceOpenItemOpeningBatchCodesV1.LateLastDayUnavailable), Refusal(await Assert.ThrowsAsync<FinanceOpenItemOpeningBatchException>(
                () => scope.Service.DecideAsync(submitted.BatchId, approve, scope.Context, Key("late-5-b"), default))));
        }

        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpenItemOpeningBatches WHERE [Status] = 1"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpenItems"));
    }

    [SqlServerFact]
    public async Task A_late_line_for_a_document_already_in_the_opening_in_full_is_refused()
    {
        await using var run = await Run.StartAsync();
        run.Party("CAR-000306", "SENTETIK GEC ZETA", salesCode: "120.01.SNT306", isCustomer: true);
        await ApproveNormalAsync(run, Csv("MIKRO,L6-1,CAR-000306,Fatura,SNT-GF-6,2026-12-01,,TRY,500,500,,"), "late-6");
        run.Late.Posted();

        await using var scope = run.Open(CompanyA, Preparer);
        var preview = await scope.Service.PreviewAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, "SENTETIK-gec-6.csv",
            Csv("MIKRO,L6-9,CAR-000306,Fatura,SNT-GF-6,2026-12-01,,TRY,500,100,,"), default);
        Assert.Equal([(2, "documentNumber", FinanceOpeningLateTransferCodesV1.DocumentAlreadyInOpening)],
            preview.Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)));
    }

    [SqlServerFact]
    public async Task A_late_line_brings_only_the_missing_part_of_a_partly_opened_document()
    {
        await using var run = await Run.StartAsync();
        run.Party("CAR-000307", "SENTETIK GEC ETA", salesCode: "120.01.SNT307", isCustomer: true);
        await ApproveNormalAsync(run, Csv("MIKRO,L7-1,CAR-000307,Fatura,SNT-GF-7,2026-12-01,,TRY,1000,400,,"), "late-7");
        run.Late.Posted();

        await using (var scope = run.Open(CompanyA, Preparer))
        {
            var preview = await scope.Service.PreviewAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, "SENTETIK-gec-7.csv",
                Declared("MIKRO,L7-2,CAR-000307,Fatura,SNT-GF-7,2026-12-01,,TRY,1000,600.01,,,0,SENTETIK banka dekontu"), default);
            Assert.Equal([(2, FinanceOpeningLateTransferCodesV1.CompletionAboveMissing)], preview.Issues.Select(issue => (issue.LineNumber, issue.Code)));
            var mismatch = await scope.Service.PreviewAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, "SENTETIK-gec-7m.csv",
                Declared("MIKRO,L7-2,CAR-000307,Fatura,SNT-GF-7,2026-12-01,,TRY,999,100,,,0,SENTETIK banka dekontu"), default);
            Assert.Equal([(2, FinanceOpeningLateTransferCodesV1.CompletionMismatch)], mismatch.Issues.Select(issue => (issue.LineNumber, issue.Code)));
            // kural: the declaration is never assumed — no columns, no paid amount or no evidence are each refused.
            var undeclared = await scope.Service.PreviewAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, "SENTETIK-gec-7u.csv",
                Csv("MIKRO,L7-1,CAR-000307,Fatura,SNT-GF-7,2026-12-01,,TRY,1000,450.50,,"), default);
            // A refused completion with the opening line's own source record is also "source already loaded".
            Assert.Equal([(2, "kesimOncesiOdenen", FinanceOpeningLateTransferCodesV1.CompletionPaidRequired), (2, "sourceId", FinanceOpenItemOpeningBatchCodesV1.SourceLoaded)],
                undeclared.Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)));
            var noEvidence = await scope.Service.PreviewAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, "SENTETIK-gec-7e.csv",
                Declared("MIKRO,L7-1,CAR-000307,Fatura,SNT-GF-7,2026-12-01,,TRY,1000,450.50,,,0,"), default);
            Assert.Equal([(2, "odemeKaniti", FinanceOpeningLateTransferCodesV1.CompletionEvidenceRequired), (2, "sourceId", FinanceOpenItemOpeningBatchCodesV1.SourceLoaded)],
                noEvidence.Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)));
            // The server states the five numbers; the declared paid 0 contradicts the opening record (600 implied) and is shown.
            var partial = await scope.Service.PreviewAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, "SENTETIK-gec-7p.csv",
                Declared("MIKRO,L7-1,CAR-000307,Fatura,SNT-GF-7,2026-12-01,,TRY,1000,450.50,,,0,SENTETIK banka dekontu"), default);
            Assert.Empty(partial.Issues);
            var figures = Assert.Single(partial.Completions);
            Assert.Equal((2, "SNT-GF-7", "TRY", "1000", "0", "400", "450.50", "850.50", "600"),
                (figures.LineNumber, figures.DocumentNumber, figures.CurrencyCode, figures.DocumentAmount, figures.PaidBeforeCutoff,
                    figures.OpeningOpenAmount, figures.AmountToAdd, figures.ResultingTotal, figures.ImpliedPaidAtOpening));
            Assert.Contains((2, "kesimOncesiOdenen", FinanceOpeningLateTransferCodesV1.CompletionPaidDiffersFromOpening),
                partial.Warnings.Select(issue => (issue.LineNumber, issue.Field, issue.Code)));
            Assert.Empty(mismatch.Completions);
        }

        // The same source record of the opening line may carry the missing part (DEC-MIG-001 holds it through the completion).
        var submitted = await run.SubmitAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind,
            Declared("MIKRO,L7-1,CAR-000307,Fatura,SNT-GF-7,2026-12-01,,TRY,1000,600,,,0,SENTETIK banka dekontu"), "late-7b");
        await using (var scope = run.Open(CompanyA, Approver))
        {
            // The approver sees the same numbers on the line and in the completion list, computed by the server.
            var listed = Assert.Single((await scope.Service.ReadCompletionsAsync(submitted.BatchId, default)).Items);
            Assert.Equal(("1000", "0", "400", "600", "1000", "400"), (listed.DocumentAmount, listed.PaidBeforeCutoff,
                listed.OpeningOpenAmount, listed.AmountToAdd, listed.ResultingTotal, listed.OpeningOpenToday));
            var line = Assert.Single((await scope.Service.ReadLinesAsync(submitted.BatchId, forDecision: true, 0, 10, default)).Items);
            Assert.Equal(listed, line.Completion);
            // Rule B: the approver acknowledges every completion line by number; none, extra or unknown are refused, nothing written.
            var approve = new DecideFinanceOpenItemOpeningBatchV1(true, submitted.Version, submitted.ContentSha256, LateReason);
            Assert.Equal((400, FinanceOpenItemOpeningBatchCodesV1.CompletionAcknowledgementRequired), Refusal(
                await Assert.ThrowsAsync<FinanceOpenItemOpeningBatchException>(() => scope.Service.DecideAsync(submitted.BatchId, approve,
                    scope.Context, Key("late-7b-none"), default))));
            Assert.Equal((400, FinanceOpenItemOpeningBatchCodesV1.CompletionAcknowledgementInvalid), Refusal(
                await Assert.ThrowsAsync<FinanceOpenItemOpeningBatchException>(() => scope.Service.DecideAsync(submitted.BatchId,
                    approve with { AcknowledgedCompletionLines = [2, 3] }, scope.Context, Key("late-7b-extra"), default))));
            Assert.Equal((400, FinanceOpenItemOpeningBatchCodesV1.CompletionAcknowledgementInvalid), Refusal(
                await Assert.ThrowsAsync<FinanceOpenItemOpeningBatchException>(() => scope.Service.DecideAsync(submitted.BatchId,
                    approve with { AcknowledgedCompletionLines = [2, 2] }, scope.Context, Key("late-7b-twice"), default))));
        }

        Assert.Equal((1, 1), (await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpenItems"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpenItemOpeningBatches WHERE Status = 2")));
        var result = await ApproveLateAsync(run, submitted, "late-7b", LateReason, [2]);
        Assert.Equal((1, 1), (result.AppliedLines, result.TotalLines));
        // The opening amount and the missing part together are the document amount, never more.
        Assert.Equal(2, await run.ScalarAsync<int>("""
            SELECT IIF(SUM(CONVERT(decimal(19, 4), i.OutstandingAmountText)) = 1000, COUNT(*), -1)
            FROM finance.OpenItems i JOIN finance.OpenItemOpeningBatchLines l ON l.OpenItemId = i.Id
            WHERE l.DocumentNumber = N'SNT-GF-7'
            """));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OpenItemOpeningBatchLines c JOIN finance.OpenItemOpeningBatchLines o "
            + "ON o.CompanyId = c.CompanyId AND o.BatchId = c.CompletesBatchId AND o.LineNumber = c.CompletesLineNumber "
            + "WHERE c.BatchId = @batch AND o.SourceId = N'L7-1' AND o.BatchId <> c.BatchId", ("@batch", submitted.BatchId)));
        // The open item's audit and the acknowledgement audit (same transaction) carry the numbers and who acknowledged which line.
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType = N'finance.open-item.opening-batch-applied.v1' "
            + "AND ApprovalContextJson LIKE N'%\"paidBeforeCutoff\":\"0\"%' AND ApprovalContextJson LIKE N'%\"resultingTotal\":\"1000\"%' "
            + "AND ApprovalContextJson LIKE N'%\"impliedPaidAtOpening\":\"600\"%'"));
        var acknowledgement = await run.ScalarAsync<string>(
            "SELECT ApprovalContextJson FROM audit.AuditEvents WHERE EventType = N'finance.open-item-opening-batch.completions-acknowledged.v1'");
        foreach (var part in new[] { "\"lines\":[2]", "\"acknowledgedBy\":", "\"acknowledgedAtUtc\":", "\"amountToAdd\":\"600\"",
                     "\"resultingTotal\":\"1000\"", "\"paidBeforeCutoff\":\"0\"" })
            Assert.Contains(part, acknowledgement, StringComparison.Ordinal);
    }

    [SqlServerFact]
    public async Task The_same_document_arriving_again_after_its_completion_is_refused_and_the_database_holds_it_once()
    {
        await using var run = await Run.StartAsync();
        run.Party("CAR-000308", "SENTETIK GEC TETA", salesCode: "120.01.SNT308", isCustomer: true);
        await ApproveNormalAsync(run, Csv("MIKRO,L8-1,CAR-000308,Fatura,SNT-GF-8,2026-12-01,,TRY,300,100,,"), "late-8");
        run.Late.Posted();
        var completion = await run.SubmitAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind,
            Declared("MIKRO,L8-2,CAR-000308,Fatura,SNT-GF-8,2026-12-01,,TRY,300,150,,,0,SENTETIK banka dekontu"), "late-8b");

        await using (var scope = run.Open(CompanyA, Preparer))
        {
            // Waiting or recorded, the missing part is brought once.
            var again = await scope.Service.PreviewAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, "SENTETIK-gec-8c.csv",
                Declared("MIKRO,L8-3,CAR-000308,Fatura,SNT-GF-8,2026-12-01,,TRY,300,50,,,0,SENTETIK banka dekontu"), default);
            Assert.Equal([(2, FinanceOpeningLateTransferCodesV1.DocumentAlreadyCompleted)], again.Issues.Select(issue => (issue.LineNumber, issue.Code)));
        }

        await ApproveLateAsync(run, completion, "late-8b", LateReason, [2]);
        // The database refuses a second live completion of the same line (UX_OpenItemOpeningBatchLines_Completion).
        var duplicate = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync("""
            INSERT INTO finance.OpenItemOpeningBatchLines (CompanyId, BatchId, LineNumber, SourceSystem, SourceId, PartyCodeAsWritten,
                PartyCode, LegalName, PartyId, CompanyAccountId, ItemKind, OpenItemSourceKind, DocumentNumber, DocumentDate, CurrencyId,
                CurrencyCode, OriginalAmountText, OutstandingAmountText, Warnings, OpenItemId, Released, CompletesBatchId, CompletesLineNumber)
            SELECT CompanyId, BatchId, 99, SourceSystem, N'L8-X', PartyCodeAsWritten, PartyCode, LegalName, PartyId, CompanyAccountId,
                ItemKind, OpenItemSourceKind, DocumentNumber, DocumentDate, CurrencyId, CurrencyCode, OriginalAmountText, N'1', Warnings,
                NEWID(), 0, CompletesBatchId, CompletesLineNumber
            FROM finance.OpenItemOpeningBatchLines WHERE SourceId = N'L8-2';
            """));
        Assert.Contains(duplicate.Number, new[] { 2601, 2627 });
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OpenItemOpeningBatchLines WHERE CompletesBatchId IS NOT NULL AND Released = 0"));
        // CK_OpenItemOpeningBatchLines_Late: a completion line carries both declaration cells, a plain line neither.
        foreach (var half in new[] { "PaidEvidence = NULL WHERE SourceId = N'L8-2'", "PaidBeforeCutoffText = NULL WHERE SourceId = N'L8-2'",
            "PaidEvidence = N' ' WHERE SourceId = N'L8-2'", "PaidBeforeCutoffText = '-1' WHERE SourceId = N'L8-2'",
            "PaidBeforeCutoffText = '0', PaidEvidence = N'x' WHERE SourceId = N'L8-1'" })
            Assert.Equal(547, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
                $"UPDATE finance.OpenItemOpeningBatchLines SET {half}"))).Number);
    }

    [SqlServerFact]
    public async Task Cancelling_a_late_batch_waiting_for_a_period_decision_releases_its_lines_and_records_nothing()
    {
        await using var run = await Run.StartAsync();
        run.Party("CAR-000309", "SENTETIK GEC IOTA", salesCode: "120.01.SNT309", isCustomer: true);
        await ApproveNormalAsync(run, Csv("MIKRO,L9-1,CAR-000309,Fatura,SNT-GF-9,2026-12-01,,TRY,800,200,,"), "late-9");
        run.Late.Posted(periodOpen: false);
        var file = Declared("MIKRO,L9-2,CAR-000309,Fatura,SNT-GF-9,2026-12-01,,TRY,800,600,,,0,SENTETIK banka dekontu");
        var submitted = await run.SubmitAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, file, "late-9b");

        await using (var scope = run.Open(CompanyA, Approver))
        {
            // December closed: no automatic journal and no open item; the batch waits with its reason.
            var approve = new DecideFinanceOpenItemOpeningBatchV1(true, submitted.Version, submitted.ContentSha256, LateReason, [2]);
            var waiting = await scope.Service.DecideAsync(submitted.BatchId, approve, scope.Context, Key("late-9-a"), default);
            Assert.Equal((FinanceOpenItemOpeningBatchStatusesV1.AwaitingPeriodDecision, 0), (waiting.Result.Batch.Status, waiting.Result.AppliedLines));
            var lines = await scope.Service.ReadLinesAsync(submitted.BatchId, forDecision: true, 0, 10, default);
            Assert.Equal([FinanceOpenItemOpeningLineStatesV1.AwaitingPeriodDecision], lines.Items.Select(line => line.State));
            Assert.Contains(submitted.BatchId, (await scope.Service.ListForDecisionAsync(default)).Items.Select(item => item.BatchId));
            // Approved again while the period is still not open: it keeps waiting.
            var again = approve with { ExpectedVersion = waiting.Result.Batch.Version };
            Assert.Equal((409, FinanceOpenItemOpeningBatchCodesV1.PeriodDecisionPending), Refusal(await Assert.ThrowsAsync<FinanceOpenItemOpeningBatchException>(
                () => scope.Service.DecideAsync(submitted.BatchId, again, scope.Context, Key("late-9-b"), default))));
            // Cancellation: the waiting batch is rejected with its reason and its lines are released.
            var cancelled = await scope.Service.DecideAsync(submitted.BatchId,
                new DecideFinanceOpenItemOpeningBatchV1(false, waiting.Result.Batch.Version, submitted.ContentSha256, "SENTETIK iptal: donem karari"),
                scope.Context, Key("late-9-c"), default);
            Assert.Equal(FinanceOpenItemOpeningBatchStatusesV1.Rejected, cancelled.Result.Batch.Status);
        }

        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpenItems"));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpenItemSourceBatches"));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType = N'finance.open-item-opening-batch.awaiting-period-decision.v1'"));
        // The released completion frees the document: once the period is open the missing part may come again.
        run.Late.Posted(periodOpen: true);
        var second = await run.SubmitAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, file, "late-9d");
        Assert.Equal((1, 1), ((await ApproveLateAsync(run, second, "late-9d", LateReason, [2])).AppliedLines, 1));
    }

    [SqlServerFact]
    public async Task The_late_transfer_migrations_Down_passes_with_plain_lines_and_refuses_while_a_completion_line_exists()
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddOpeningLateTransfer().DownOperations[0]).Sql;
        run.Party("CAR-000310", "SENTETIK GEC KAPPA", salesCode: "120.01.SNT310", isCustomer: true);
        await ApproveNormalAsync(run, Csv("MIKRO,LA-1,CAR-000310,Fatura,SNT-GF-10,2026-12-01,,TRY,90,30,,"), "late-10");
        await run.ExecuteAsync(guard);

        // A plain late line completes nothing: only its batch's wait for a period decision stops the rollback.
        run.Late.Posted(periodOpen: false);
        var plain = await run.SubmitAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind,
            Csv("MIKRO,LA-0,CAR-000310,Fatura,SNT-GF-10B,2026-12-02,,TRY,40,40,,"), "late-10a");
        await run.ExecuteAsync(guard);
        await using (var scope = run.Open(CompanyA, Approver))
        {
            var waiting = await scope.Service.DecideAsync(plain.BatchId, new DecideFinanceOpenItemOpeningBatchV1(true, plain.Version,
                plain.ContentSha256, LateReason), scope.Context, Key("late-10a-wait"), default);
            Assert.Equal(FinanceOpenItemOpeningBatchStatusesV1.AwaitingPeriodDecision, waiting.Result.Batch.Status);
            Assert.Equal(LateTransferDownGuardNumber, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
            await scope.Service.DecideAsync(plain.BatchId, new DecideFinanceOpenItemOpeningBatchV1(false, waiting.Result.Batch.Version,
                plain.ContentSha256, "SENTETIK iptal"), scope.Context, Key("late-10a-cancel"), default);
        }

        await run.ExecuteAsync(guard);

        run.Late.Posted();
        var completion = await run.SubmitAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind,
            Declared("MIKRO,LA-2,CAR-000310,Fatura,SNT-GF-10,2026-12-01,,TRY,90,60,,,0,SENTETIK banka dekontu"), "late-10b");
        var refused = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard));
        Assert.Equal(LateTransferDownGuardNumber, refused.Number);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OpenItemOpeningBatchLines WHERE BatchId = @batch AND CompletesBatchId IS NOT NULL",
            ("@batch", completion.BatchId)));
    }

    [SqlServerFact]
    public async Task A_batch_whose_approval_raced_the_opening_journal_records_nothing_until_its_reason_is_given()
    {
        await using var run = await Run.StartAsync();
        run.Party("CAR-000311", "SENTETIK GEC LAMBDA", salesCode: "120.01.SNT311", isCustomer: true);
        var submitted = await run.SubmitAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind,
            Csv("MIKRO,LB-1,CAR-000311,Fatura,SNT-GF-11,2026-12-20,,TRY,75,75,,"), "late-11");
        // The decision reads "not posted" (no reason asked); the opening journal is posted before the lines are applied.
        run.Late.PostAfterReads = 1;
        await using (var scope = run.Open(CompanyA, Approver))
        {
            var approve = new DecideFinanceOpenItemOpeningBatchV1(true, submitted.Version, submitted.ContentSha256, null);
            var stopped = await Assert.ThrowsAsync<FinanceOpenItemOpeningBatchException>(
                () => scope.Service.DecideAsync(submitted.BatchId, approve, scope.Context, Key("late-11-a"), default));
            Assert.Equal((409, FinanceOpenItemOpeningBatchCodesV1.ApplyRefused), Refusal(stopped));
            Assert.Equal([(2, FinanceOpeningLateTransferCodesV1.ReasonRequired)], stopped.Issues.Select(issue => (issue.LineNumber, issue.Code)));
            var view = await scope.Service.ReadAsync(submitted.BatchId, forDecision: true, default);
            Assert.Equal((FinanceOpenItemOpeningBatchStatusesV1.Approved, 0, FinanceOpeningLateTransferCodesV1.ReasonRequired, null),
                (view.Status, view.AppliedLines, view.ApplyFailureCode, view.DecisionReason));
            Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpenItems"));

            // The reason comes later with the continuation; the line is then recorded and the reason stays on the batch.
            var continued = await scope.Service.DecideAsync(submitted.BatchId,
                new DecideFinanceOpenItemOpeningBatchV1(true, view.Version, submitted.ContentSha256, LateReason), scope.Context,
                Key("late-11-b"), default);
            Assert.Equal((1, LateReason, view.Version + 1), (continued.Result.AppliedLines, continued.Result.Batch.DecisionReason,
                continued.Result.Batch.Version));
        }

        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpenItems"));
    }

    [SqlServerFact]
    public async Task A_corrected_reexport_of_a_partly_paid_document_is_not_added_to_the_debt_already_opened()
    {
        // inceleme (P1): document 1000, 600 paid before the cutoff, opening line 400. A corrected source exports the same
        // document with 500 open; that is a new total, not an amount to add, and must never make the debt 900.
        await using var run = await Run.StartAsync();
        run.Party("CAR-000390", "SENTETIK GEC CIFT", salesCode: "120.01.SNT390", isCustomer: true);
        await ApproveNormalAsync(run, Csv("MIKRO,ZC-1,CAR-000390,Fatura,SNT-GF-90,2026-12-01,,TRY,1000,400,,"), "zc-1");
        run.Late.Posted();
        run.Late.LastDayFromToday(5);
        await using (var scope = run.Open(CompanyA, Preparer))
        {
            var preview = await scope.Service.PreviewAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, "SENTETIK-zc.csv",
                Csv("MIKRO,ZC-1,CAR-000390,Fatura,SNT-GF-90,2026-12-01,,TRY,1000,500,,"), default);
            Assert.NotEmpty(preview.Issues);
            Assert.Empty(preview.Completions);
            // Declared honestly (600 paid before the cutoff), 1000 − 600 − 400 = 0 leaves nothing to add: 500 is refused.
            var declared = Declared("MIKRO,ZC-1,CAR-000390,Fatura,SNT-GF-90,2026-12-01,,TRY,1000,500,,,600,SENTETIK banka dekontu");
            var honest = await scope.Service.PreviewAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, "SENTETIK-zc-d.csv",
                declared, default);
            Assert.Equal([(2, "outstandingAmount", FinanceOpeningLateTransferCodesV1.CompletionAboveMissing), (2, "sourceId", FinanceOpenItemOpeningBatchCodesV1.SourceLoaded)],
                honest.Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)));
            Assert.Empty(honest.Completions);
            // The bad path to its end: the file cannot even be submitted, so nothing waits for an approver.
            Assert.Equal(422, (await Assert.ThrowsAsync<FinanceOpenItemOpeningBatchException>(() => scope.Service.SubmitAsync(
                FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, "SENTETIK-zc-d.csv", declared, honest.ContentSha256, scope.Context,
                Key("zc-2"), default))).Status);
        }

        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpenItemOpeningBatches"));

        Assert.Equal(400m, await run.ScalarAsync<decimal>("""
            SELECT SUM(CONVERT(decimal(19, 4), i.OutstandingAmountText))
            FROM finance.OpenItems i JOIN finance.OpenItemOpeningBatchLines l ON l.OpenItemId = i.Id
            WHERE l.DocumentNumber = N'SNT-GF-90'
            """));
    }

    [SqlServerFact]
    public async Task The_declaration_columns_are_optional_for_plain_lines_and_only_completion_lines_may_fill_them()
    {
        await using var run = await Run.StartAsync();
        run.Party("CAR-000394", "SENTETIK GEC BEYAN", salesCode: "120.01.SNT394", isCustomer: true);
        // The old 12-column file stays valid for everything that is not a completion (ApproveNormalAsync asserts it is recorded).
        await ApproveNormalAsync(run, Csv("MIKRO,ZB-1,CAR-000394,Fatura,SNT-GF-94,2026-12-01,,TRY,500,200,,"), "zb-1");
        run.Late.Posted();
        await using var scope = run.Open(CompanyA, Preparer);
        // The 14-column file with empty declaration cells is a plain late batch.
        var plain = await scope.Service.PreviewAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, "SENTETIK-zb-p.csv",
            Declared("MIKRO,ZB-2,CAR-000394,Fatura,SNT-GF-95,2026-12-02,,TRY,70,70,,,,"), default);
        Assert.Empty(plain.Issues);
        Assert.Empty(plain.Completions);
        // A declaration on a line that completes nothing is refused (it would be read as nothing).
        var stray = await scope.Service.PreviewAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, "SENTETIK-zb-s.csv",
            Declared("MIKRO,ZB-3,CAR-000394,Fatura,SNT-GF-96,2026-12-02,,TRY,70,70,,,0,SENTETIK dekont"), default);
        Assert.Equal([(2, FinanceOpeningLateTransferCodesV1.CompletionDeclarationNotAllowed)],
            stray.Issues.Select(issue => (issue.LineNumber, issue.Code)));
        // The completion with paid 0 and the whole missing part (500 − 200 = 300) is accepted; 300.01 is refused.
        var whole = await scope.Service.PreviewAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, "SENTETIK-zb-w.csv",
            Declared("MIKRO,ZB-1,CAR-000394,Fatura,SNT-GF-94,2026-12-01,,TRY,500,300,,,0,SENTETIK dekont"), default);
        Assert.Equal("500", Assert.Single(whole.Completions).ResultingTotal);
        var above = await scope.Service.PreviewAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, "SENTETIK-zb-a.csv",
            Declared("MIKRO,ZB-1,CAR-000394,Fatura,SNT-GF-94,2026-12-01,,TRY,500,300.01,,,0,SENTETIK dekont"), default);
        // A refused completion with the opening line's own source record is also "source already loaded" (as in
        // A_corrected_reexport_of_a_partly_paid_document_is_not_added_to_the_debt_already_opened).
        Assert.Equal([(2, FinanceOpeningLateTransferCodesV1.CompletionAboveMissing), (2, FinanceOpenItemOpeningBatchCodesV1.SourceLoaded)],
            above.Issues.Select(issue => (issue.LineNumber, issue.Code)));
        // Any other header (here 13 columns) is refused as a whole.
        var thirteen = System.Text.Encoding.UTF8.GetBytes(
            string.Join(",", FinanceOpenItemOpeningBatchFormatV1.ColumnsWithCompletion.Take(13)) + "\nMIKRO,ZB-4,CAR-000394,Fatura,SNT-GF-97,2026-12-02,,TRY,70,70,,,0\n");
        Assert.Equal((400, FinanceOpenItemOpeningBatchCodesV1.HeaderInvalid), Refusal(await Assert.ThrowsAsync<FinanceOpenItemOpeningBatchException>(
            () => scope.Service.PreviewAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, "SENTETIK-zb-h.csv", thirteen, default))));
    }

    [SqlServerFact]
    public async Task A_foreign_currency_completion_waiting_after_the_last_day_shows_its_numbers_and_records_only_the_missing_part()
    {
        await using var run = await Run.StartAsync();
        run.Clock = new SyntheticFinanceClock(LateNow);
        run.Party("CAR-000395", "SENTETIK GEC AVRO", salesCode: "120.01.SNT395", isCustomer: true);
        await ApproveNormalAsync(run, Csv("MIKRO,ZE-1,CAR-000395,Fatura,SNT-GF-98,2026-12-01,,EUR,1000,400,35.1234,35123.40"), "ze-1");
        run.Late.Posted();
        run.Release.State = _ => FinanceOpeningReleaseStateV1.Released;
        SetLastDay(run, new DateOnly(2027, 1, 9));
        var submitted = await run.SubmitAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind,
            Declared("MIKRO,ZE-1,CAR-000395,Fatura,SNT-GF-98,2026-12-01,,EUR,1000,350,35.1234,35123.40,250,SENTETIK EUR dekontu"), "ze-2");

        FinanceOpenItemOpeningBatchViewV1 view;
        await using (var scope = run.Open(CompanyA, Approver))
        {
            var stopped = await Assert.ThrowsAsync<FinanceOpenItemOpeningBatchException>(() => scope.Service.DecideAsync(submitted.BatchId,
                new DecideFinanceOpenItemOpeningBatchV1(true, submitted.Version, submitted.ContentSha256, LateReason, [2]), scope.Context,
                Key("ze-2-a"), default));
            Assert.Equal((409, FinanceOpenItemOpeningBatchCodesV1.ApplyRefused), Refusal(stopped));
            // The pending-lines list carries the same server numbers for the per-line decision.
            var pending = Assert.Single((await scope.Service.ReadPendingLinesAsync(submitted.BatchId, default)).Items);
            var figures = Assert.IsType<FinanceOpenItemOpeningCompletionV1>(pending.Completion);
            Assert.Equal(("EUR", "1000", "250", "400", "350", "750", "600", "400"), (figures.CurrencyCode, figures.DocumentAmount,
                figures.PaidBeforeCutoff, figures.OpeningOpenAmount, figures.AmountToAdd, figures.ResultingTotal, figures.ImpliedPaidAtOpening,
                figures.OpeningOpenToday));
            view = await scope.Service.ReadAsync(submitted.BatchId, forDecision: true, default);
        }

        // kural, FNS-D310: the line passes only with its own approved late-day decision of another person.
        await using (var preparer = run.Open(CompanyA, OtherPreparer))
        await using (var second = run.Open(CompanyA, SecondApprover))
            await Decide(second, (await Propose(preparer, view, LateDay, "ze-2-p")).Decision, "ze-2-d");
        await using (var scope = run.Open(CompanyA, Approver))
            Assert.Equal(1, (await scope.Service.DecideAsync(submitted.BatchId, new DecideFinanceOpenItemOpeningBatchV1(true, view.Version,
                submitted.ContentSha256, LateReason), scope.Context, Key("ze-2-c"), default)).Result.AppliedLines);

        Assert.Equal(750m, await run.ScalarAsync<decimal>("""
            SELECT SUM(CONVERT(decimal(19, 4), i.OutstandingAmountText))
            FROM finance.OpenItems i JOIN finance.OpenItemOpeningBatchLines l ON l.OpenItemId = i.Id
            WHERE l.DocumentNumber = N'SNT-GF-98'
            """));
    }

    [SqlServerFact]
    public async Task A_document_recorded_late_first_is_not_recorded_again_by_an_opening_file_that_arrives_afterwards()
    {
        // Reverse order: the late batch records the whole document first; the opening file with the same document comes after.
        await using var run = await Run.StartAsync();
        run.Party("CAR-000398", "SENTETIK GEC TERS", salesCode: "120.01.SNT398", isCustomer: true);
        run.Late.Posted();
        var late = await run.SubmitAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind,
            Csv("MIKRO,ZT-9,CAR-000398,Fatura,SNT-GF-88,2026-12-01,,TRY,1000,1000,,"), "zt-late");
        Assert.Equal(1, (await ApproveLateAsync(run, late, "zt-late", LateReason)).AppliedLines);
        await using (var scope = run.Open(CompanyA, Preparer))
        {
            foreach (var (name, file) in new[]
                     {
                         ("SENTETIK-zt-12.csv", Csv("MIKRO,ZT-1,CAR-000398,Fatura,SNT-GF-88,2026-12-01,,TRY,1000,400,,")),
                         ("SENTETIK-zt-14.csv", Declared("MIKRO,ZT-1,CAR-000398,Fatura,SNT-GF-88,2026-12-01,,TRY,1000,400,,,0,SENTETIK dekont")),
                     })
            {
                var preview = await scope.Service.PreviewAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, name, file, default);
                Assert.Equal([(2, FinanceOpeningLateTransferCodesV1.DocumentAlreadyInOpening)],
                    preview.Issues.Select(issue => (issue.LineNumber, issue.Code)));
                Assert.Equal(422, (await Assert.ThrowsAsync<FinanceOpenItemOpeningBatchException>(() => scope.Service.SubmitAsync(
                    FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, name, file, preview.ContentSha256, scope.Context, Key(name),
                    default))).Status);
            }
        }

        Assert.Equal(1000m, await run.ScalarAsync<decimal>("""
            SELECT SUM(CONVERT(decimal(19, 4), i.OutstandingAmountText))
            FROM finance.OpenItems i JOIN finance.OpenItemOpeningBatchLines l ON l.OpenItemId = i.Id
            WHERE l.DocumentNumber = N'SNT-GF-88'
            """));
    }

    [SqlServerFact]
    public async Task Two_completions_of_the_same_document_submitted_at_once_hold_it_once_and_record_one_debt()
    {
        await using var run = await Run.StartAsync();
        run.Party("CAR-000399", "SENTETIK GEC ESZAMAN", salesCode: "120.01.SNT399", isCustomer: true);
        await ApproveNormalAsync(run, Csv("MIKRO,ZS-1,CAR-000399,Fatura,SNT-GF-89,2026-12-01,,TRY,1000,400,,"), "zs-1");
        run.Late.Posted();
        var files = new[]
        {
            Declared("MIKRO,ZS-2,CAR-000399,Fatura,SNT-GF-89,2026-12-01,,TRY,1000,600,,,0,SENTETIK dekont A"),
            Declared("MIKRO,ZS-3,CAR-000399,Fatura,SNT-GF-89,2026-12-01,,TRY,1000,600,,,0,SENTETIK dekont B"),
        };
        var previews = new List<string>();
        await using (var scope = run.Open(CompanyA, Preparer))
            foreach (var file in files)
            {
                var preview = await scope.Service.PreviewAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, "SENTETIK-zs.csv", file, default);
                Assert.Empty(preview.Issues);
                previews.Add(preview.ContentSha256);
            }

        // Both previews passed; the two submits race. The database (UX_OpenItemOpeningBatchLines_Completion) keeps one.
        var outcomes = await Task.WhenAll(files.Select(async (file, index) =>
        {
            await using var scope = run.Open(CompanyA, Preparer);
            try
            {
                return (await scope.Service.SubmitAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, $"SENTETIK-zs-{index}.csv", file,
                    previews[index], scope.Context, Key($"zs-race-{index}"), default)).View;
            }
            catch (FinanceOpenItemOpeningBatchException)
            {
                return null;
            }
        }));
        var winner = Assert.Single(outcomes, outcome => outcome is not null)!;
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OpenItemOpeningBatchLines WHERE CompletesBatchId IS NOT NULL AND Released = 0"));
        Assert.Equal(1, (await ApproveLateAsync(run, winner, "zs-win", LateReason, [2])).AppliedLines);
        Assert.Equal(1000m, await run.ScalarAsync<decimal>("""
            SELECT SUM(CONVERT(decimal(19, 4), i.OutstandingAmountText))
            FROM finance.OpenItems i JOIN finance.OpenItemOpeningBatchLines l ON l.OpenItemId = i.Id
            WHERE l.DocumentNumber = N'SNT-GF-89'
            """));
    }

    [SqlServerFact]
    public async Task A_completion_is_refused_while_a_third_live_line_holds_the_same_document_and_the_debt_stays_as_opened()
    {
        // inceleme (P2): the completion's exception is one applied opening line. A third live line of the document (written here
        // directly, as two files that missed each other would leave it) refuses the completion: it would be a second debt.
        await using var run = await Run.StartAsync();
        run.Party("CAR-000388", "SENTETIK GEC UCUNCU", salesCode: "120.01.SNT388", isCustomer: true);
        await ApproveNormalAsync(run, Csv("MIKRO,ZU-1,CAR-000388,Fatura,SNT-GF-87,2026-12-01,,TRY,1000,400,,"), "zu-1");
        var waiting = await run.SubmitAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind,
            Csv("MIKRO,ZU-2,CAR-000388,Fatura,SNT-GF-86,2026-12-01,,TRY,1000,600,,"), "zu-2");
        run.Late.Posted();
        var file = Declared("MIKRO,ZU-3,CAR-000388,Fatura,SNT-GF-87,2026-12-01,,TRY,1000,600,,,0,SENTETIK dekont");
        await using var scope = run.Open(CompanyA, Preparer);
        var allowed = await scope.Service.PreviewAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, "SENTETIK-zu.csv", file, default);
        Assert.Empty(allowed.Issues);
        Assert.Single(allowed.Completions);

        await run.ExecuteAsync("UPDATE finance.OpenItemOpeningBatchLines SET DocumentNumber = N'snt gf 87' WHERE BatchId = @batch",
            ("@batch", waiting.BatchId));
        var preview = await scope.Service.PreviewAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, "SENTETIK-zu.csv", file, default);
        Assert.Contains((2, "documentNumber", FinanceOpenItemOpeningBatchCodesV1.DocumentInOpenBatch),
            preview.Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)));
        Assert.Empty(preview.Completions);
        Assert.Equal((422, FinanceOpenItemOpeningBatchCodesV1.HasIssues), Refusal(await Assert.ThrowsAsync<FinanceOpenItemOpeningBatchException>(
            () => scope.Service.SubmitAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, "SENTETIK-zu.csv", file, preview.ContentSha256,
                scope.Context, Key("zu-3"), default))));
        Assert.Equal(400m, await run.ScalarAsync<decimal>("SELECT SUM(CONVERT(decimal(19, 4), OutstandingAmountText)) FROM finance.OpenItems"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpenItemOpeningBatchLines WHERE CompletesBatchId IS NOT NULL"));
    }

    /// <summary>A normal (not late) batch: submitted by the preparer, approved by the approver without a reason.</summary>
    private static async Task ApproveNormalAsync(Run run, byte[] file, string key)
    {
        var submitted = await run.SubmitAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, file, key);
        await using var scope = run.Open(CompanyA, Approver);
        var decided = await scope.Service.DecideAsync(submitted.BatchId,
            new DecideFinanceOpenItemOpeningBatchV1(true, submitted.Version, submitted.ContentSha256, null), scope.Context,
            Key($"{key}-approve"), default);
        Assert.Equal(decided.Result.TotalLines, decided.Result.AppliedLines);
    }

    private static async Task<FinanceOpenItemOpeningDecisionResultV1> ApproveLateAsync(Run run, FinanceOpenItemOpeningBatchViewV1 submitted,
        string key, string reason, IReadOnlyList<int>? acknowledged = null)
    {
        await using var scope = run.Open(CompanyA, Approver);
        return (await scope.Service.DecideAsync(submitted.BatchId,
            new DecideFinanceOpenItemOpeningBatchV1(true, submitted.Version, submitted.ContentSha256, reason, acknowledged), scope.Context,
            Key($"{key}-approve"), default)).Result;
    }

    /// <summary>kural: the 14-column file (the 12 columns, then kesimOncesiOdenen and odemeKaniti).</summary>
    private static byte[] Declared(params string[] lines) => System.Text.Encoding.UTF8.GetBytes(
        string.Join(",", FinanceOpenItemOpeningBatchFormatV1.ColumnsWithCompletion) + "\n" + string.Join("\n", lines) + "\n");
}
