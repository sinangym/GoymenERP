using GoymenERP.Modules.Finance.Contracts;
using Microsoft.Data.SqlClient;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// #1307 review A P2-1: the instrument opening batch's K3 paths on a REAL SQL Server, mirroring the P2-e acceptance — the
/// authority answers (401, 403, the Cari port's refusal told in this batch's own words), company isolation, the Settings
/// opening period on submit / decide / reverse, the self-decision, the rejection that releases its serials, idempotency
/// (another payload or another actor under a key), a stale approval, a version conflict, and an application that stops on a
/// blocked line, refuses an exclusion of a line that is not pending or not blocked, continues and ends by an exclusion.
/// SENTETIK ports and data; no grant is implied.
/// </summary>
public sealed partial class FinanceInstrumentOpeningBatchSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Instrument_opening_batch_answers_authority_company_period_self_decision_idempotency_and_releases_on_rejection()
    {
        await using var run = await Run.StartAsync();
        run.Party("CAR-000331", "SENTETIK KAPPA", salesCode: "120.01.SNT331", isCustomer: true);
        var file = Csv(
            "MIKRO,K-1,Received,Cheque,InPortfolio,SNT-C-501,SENTETIK Keşideci,SENTETIK Banka,,CAR-000331,2026-11-20,2026-12-31,2027-01-15,TRY,100,,,,,");

        // 401 and 403 before anything is read; the Cari port's refusal is this batch's 403 or 503, never another batch's code.
        await using (var scope = run.Open(Preparer, authenticated: false))
            Assert.Equal(401, (await Assert.ThrowsAsync<FinanceInstrumentOpeningBatchException>(
                () => scope.Service.PreviewAsync("SENTETIK.csv", file, default))).Status);
        await using (var scope = run.Open(Unauthorized))
        {
            Assert.Equal(403, (await Assert.ThrowsAsync<FinanceInstrumentOpeningBatchException>(
                () => scope.Service.PreviewAsync("SENTETIK.csv", file, default))).Status);
            Assert.Equal(403, (await Assert.ThrowsAsync<FinanceInstrumentOpeningBatchException>(
                () => scope.Service.ListForDecisionAsync(default))).Status);
        }

        await using (var scope = run.Open(Preparer))
        {
            run.PartyFailure = new FinanceCreditLimitOpeningBatchException(409, "credit_limit_opening_batch_stale");
            Assert.Equal((503, FinanceInstrumentOpeningBatchCodesV1.OwnerUnavailable), Refusal(
                await Assert.ThrowsAsync<FinanceInstrumentOpeningBatchException>(() => scope.Service.PreviewAsync("SENTETIK.csv", file, default))));
            run.PartyFailure = new FinanceCreditLimitOpeningBatchException(403, "forbidden");
            Assert.Equal(403, (await Assert.ThrowsAsync<FinanceInstrumentOpeningBatchException>(
                () => scope.Service.PreviewAsync("SENTETIK.csv", file, default))).Status);
            run.PartyFailure = new InvalidOperationException("SENTETIK Cari kapalı");
            Assert.Equal((503, FinanceInstrumentOpeningBatchCodesV1.OwnerUnavailable), Refusal(
                await Assert.ThrowsAsync<FinanceInstrumentOpeningBatchException>(() => scope.Service.PreviewAsync("SENTETIK.csv", file, default))));
            run.PartyFailure = null;

            // A closed opening period: the preview answers, the submit is refused and nothing is stored.
            var preview = await scope.Service.PreviewAsync("SENTETIK.csv", file, default);
            run.Period = OpeningPeriodState.Closed;
            Assert.Equal((409, FinanceInstrumentOpeningBatchCodesV1.PeriodNotOpen), Refusal(await Assert.ThrowsAsync<FinanceInstrumentOpeningBatchException>(
                () => scope.Service.SubmitAsync("SENTETIK.csv", file, preview.ContentSha256, scope.Context, Key("k3-closed"), default))));
            run.Period = OpeningPeriodState.Open;
            Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.InstrumentOpeningBatches"));
        }

        FinanceInstrumentOpeningBatchViewV1 submitted;
        await using (var scope = run.Open(Preparer))
        {
            var preview = await scope.Service.PreviewAsync("SENTETIK.csv", file, default);
            submitted = (await scope.Service.SubmitAsync("SENTETIK.csv", file, preview.ContentSha256, scope.Context, Key("k3-submit"),
                default)).View;
            // The same key with another payload is a conflict, never a second batch.
            var other = Csv(
                "MIKRO,K-2,Received,Cheque,InPortfolio,SNT-C-502,SENTETIK Keşideci,SENTETIK Banka,,CAR-000331,2026-11-20,2026-12-31,2027-01-15,TRY,100,,,,,");
            var otherPreview = await scope.Service.PreviewAsync("SENTETIK-2.csv", other, default);
            Assert.Equal((409, FinanceInstrumentOpeningBatchCodesV1.IdempotencyConflict), Refusal(await Assert.ThrowsAsync<FinanceInstrumentOpeningBatchException>(
                () => scope.Service.SubmitAsync("SENTETIK-2.csv", other, otherPreview.ContentSha256, scope.Context, Key("k3-submit"), default))));
            // YOL-D51: the preparer never decides their own file.
            Assert.Equal((409, FinanceInstrumentOpeningBatchCodesV1.SelfDecision), Refusal(await Assert.ThrowsAsync<FinanceInstrumentOpeningBatchException>(
                () => scope.Service.DecideAsync(submitted.BatchId, new DecideFinanceInstrumentOpeningBatchV1(true, submitted.Version,
                    submitted.ContentSha256, null), scope.Context, Key("k3-self"), default))));
        }

        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.InstrumentOpeningBatches"));

        // Another company sees nothing and decides nothing.
        await using (var scope = run.Open(Approver, TestCompanyIds.CompanyB))
        {
            Assert.Equal(404, (await Assert.ThrowsAsync<FinanceInstrumentOpeningBatchException>(
                () => scope.Service.ReadAsync(submitted.BatchId, forDecision: true, default))).Status);
            Assert.Empty((await scope.Service.ListForDecisionAsync(default)).Items);
            Assert.Equal(404, (await Assert.ThrowsAsync<FinanceInstrumentOpeningBatchException>(() => scope.Service.DecideAsync(
                submitted.BatchId, new DecideFinanceInstrumentOpeningBatchV1(false, submitted.Version, submitted.ContentSha256, "SENTETIK"),
                scope.Context, Key("k3-other-company"), default))).Status);
        }

        var reject = new DecideFinanceInstrumentOpeningBatchV1(false, submitted.Version, submitted.ContentSha256, "SENTETIK düzeltilsin");
        await using (var scope = run.Open(Approver))
        {
            // A closed period refuses the approval (a rejection records nothing and is not gated); a stale version conflicts.
            run.Period = OpeningPeriodState.Closed;
            Assert.Equal((409, FinanceInstrumentOpeningBatchCodesV1.PeriodNotOpen), Refusal(await Assert.ThrowsAsync<FinanceInstrumentOpeningBatchException>(
                () => scope.Service.DecideAsync(submitted.BatchId, reject with { Approve = true, Reason = null }, scope.Context,
                    Key("k3-closed-decide"), default))));
            run.Period = OpeningPeriodState.Open;
            Assert.Equal((409, FinanceInstrumentOpeningBatchCodesV1.VersionConflict), Refusal(await Assert.ThrowsAsync<FinanceInstrumentOpeningBatchException>(
                () => scope.Service.DecideAsync(submitted.BatchId, reject with { ExpectedVersion = submitted.Version + 1 }, scope.Context,
                    Key("k3-version"), default))));
            var rejected = await scope.Service.DecideAsync(submitted.BatchId, reject, scope.Context, Key("k3-reject"), default);
            Assert.Equal(FinanceInstrumentOpeningBatchStatusesV1.Rejected, rejected.Result.Batch.Status);
        }

        // Another actor under the same key is a conflict (the first answer is not replayed to someone else).
        await using (var scope = run.Open(SecondApprover))
            Assert.Equal((409, FinanceInstrumentOpeningBatchCodesV1.IdempotencyConflict), Refusal(await Assert.ThrowsAsync<FinanceInstrumentOpeningBatchException>(
                () => scope.Service.DecideAsync(submitted.BatchId, reject, scope.Context, Key("k3-reject"), default))));

        // The rejection released the lines: the same serial and source load again, and nothing was recorded.
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CustomerInstruments"));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.InstrumentOpeningBatchLines WHERE Released = 1"));
        await using (var scope = run.Open(Preparer))
        {
            var again = await scope.Service.PreviewAsync("SENTETIK.csv", file, default);
            Assert.Empty(again.Issues);
            await scope.Service.SubmitAsync("SENTETIK.csv", file, again.ContentSha256, scope.Context, Key("k3-submit-again"), default);
        }
    }

    [SqlServerFact]
    public async Task Instrument_opening_approval_refuses_a_stale_file_and_an_application_that_stops_is_continued_and_ends_by_exclusion()
    {
        await using var run = await Run.StartAsync();
        run.Party("CAR-000341", "SENTETIK LAMBDA", isCustomer: true);
        var blocked = run.Party("CAR-000342", "SENTETIK MU", isCustomer: true);
        var file = Csv(
            "MIKRO,M-1,Received,Cheque,InPortfolio,SNT-C-601,SENTETIK Keşideci,SENTETIK Banka,,CAR-000341,2026-11-20,2026-12-31,2027-01-15,TRY,100,,,,,",
            "MIKRO,M-2,Received,Cheque,InPortfolio,SNT-C-602,SENTETIK Keşideci,SENTETIK Banka,,CAR-000342,2026-11-20,2026-12-31,2027-01-15,TRY,200,,,,,",
            "MIKRO,M-3,Received,Note,InPortfolio,SNT-S-603,SENTETIK Borçlu,,,CAR-000341,2026-11-20,2026-12-31,2027-01-15,TRY,300,,,,,");
        FinanceInstrumentOpeningBatchViewV1 submitted;
        await using (var scope = run.Open(Preparer))
        {
            var preview = await scope.Service.PreviewAsync("SENTETIK.csv", file, default);
            Assert.Empty(preview.Issues);
            submitted = (await scope.Service.SubmitAsync("SENTETIK.csv", file, preview.ContentSha256, scope.Context, Key("m-submit"),
                default)).View;
        }

        var approve = new DecideFinanceInstrumentOpeningBatchV1(true, submitted.Version, submitted.ContentSha256, null);
        await using (var scope = run.Open(Approver))
        {
            // The approval's own re-check: an account turned inactive since the submit stops the approval, nothing changes.
            run.Inactive.Add(blocked.CompanyAccountId);
            var stale = await Assert.ThrowsAsync<FinanceInstrumentOpeningBatchException>(
                () => scope.Service.DecideAsync(submitted.BatchId, approve, scope.Context, Key("m-stale"), default));
            Assert.Equal((409, FinanceInstrumentOpeningBatchCodesV1.Stale), Refusal(stale));
            Assert.Equal([(3, "partyCode", FinanceInstrumentOpeningBatchCodesV1.AccountInactive)],
                stale.Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)));
            Assert.Equal(FinanceInstrumentOpeningBatchStatusesV1.Submitted,
                (await scope.Service.ReadAsync(submitted.BatchId, forDecision: true, default)).Status);
            run.Inactive.Clear();

            // The account turns inactive after the re-check (the application's own check): the other lines are recorded.
            var from = run.ResolveCalls;
            run.OnResolve = call => { if (call == from + 2) run.Inactive.Add(blocked.CompanyAccountId); };
            var stopped = await Assert.ThrowsAsync<FinanceInstrumentOpeningBatchException>(
                () => scope.Service.DecideAsync(submitted.BatchId, approve, scope.Context, Key("m-approve"), default));
            run.OnResolve = null;
            Assert.Equal((409, FinanceInstrumentOpeningBatchCodesV1.ApplyRefused), Refusal(stopped));
            Assert.Equal([(3, FinanceInstrumentOpeningBatchCodesV1.AccountInactive)], stopped.Issues.Select(issue => (issue.LineNumber, issue.Code)));
            var view = await scope.Service.ReadAsync(submitted.BatchId, forDecision: true, default);
            Assert.Equal((2, 0, FinanceInstrumentOpeningBatchCodesV1.AccountInactive), (view.AppliedLines, view.ExcludedLines, view.ApplyFailureCode));
            Assert.Equal([(3, "partyCode", FinanceInstrumentOpeningBatchCodesV1.AccountInactive)],
                (await scope.Service.ReadPendingLinesAsync(submitted.BatchId, default)).Items
                    .SelectMany(line => line.Blocks.Select(block => (line.LineNumber, block.Field, block.Code))));

            // Only a pending, blocked line is excluded: a recorded line is not pending; an unblocked one is not blocked.
            var notPending = await Assert.ThrowsAsync<FinanceInstrumentOpeningBatchException>(() => scope.Service.ExcludeLinesAsync(
                submitted.BatchId, new ExcludeFinanceInstrumentOpeningLinesV1(view.Version, view.ContentSha256, [2], "SENTETIK"), scope.Context,
                Key("m-x-pending"), default));
            Assert.Equal([(2, FinanceInstrumentOpeningBatchCodesV1.LineNotPending)], notPending.Issues.Select(issue => (issue.LineNumber, issue.Code)));
            run.Inactive.Clear();
            var notBlocked = await Assert.ThrowsAsync<FinanceInstrumentOpeningBatchException>(() => scope.Service.ExcludeLinesAsync(
                submitted.BatchId, new ExcludeFinanceInstrumentOpeningLinesV1(view.Version, view.ContentSha256, [3], "SENTETIK"), scope.Context,
                Key("m-x-blocked"), default));
            Assert.Equal([(3, FinanceInstrumentOpeningBatchCodesV1.LineNotBlocked)], notBlocked.Issues.Select(issue => (issue.LineNumber, issue.Code)));
            run.Inactive.Add(blocked.CompanyAccountId);

            // Continuing while the line is still blocked stops again, at the same version, recording nothing more.
            view = await scope.Service.ReadAsync(submitted.BatchId, forDecision: true, default);
            Assert.Equal((409, FinanceInstrumentOpeningBatchCodesV1.ApplyRefused), Refusal(await Assert.ThrowsAsync<FinanceInstrumentOpeningBatchException>(
                () => scope.Service.DecideAsync(submitted.BatchId, approve with { ExpectedVersion = view.Version }, scope.Context,
                    Key("m-continue"), default))));
        }

        await using (var scope = run.Open(SecondApprover))
        {
            var view = await scope.Service.ReadAsync(submitted.BatchId, forDecision: true, default);
            Assert.Equal(2, view.AppliedLines);
            var done = await scope.Service.ExcludeLinesAsync(submitted.BatchId,
                new ExcludeFinanceInstrumentOpeningLinesV1(view.Version, view.ContentSha256, [3], "SENTETIK cari pasif"), scope.Context,
                Key("m-x"), default);
            Assert.Equal((2, 2, 1, (string?)null), (done.Result.AppliedLines, done.Result.TotalLines, done.Result.Batch.ExcludedLines,
                done.Result.Batch.ApplyFailureCode));
        }

        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CustomerInstruments"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CustomerInstruments WHERE CompanyAccountId = @a",
            ("@a", blocked.CompanyAccountId)));

        // A closed period also refuses the reversal of a recorded instrument.
        run.Period = OpeningPeriodState.Closed;
        await using (var scope = run.Open(Approver))
        {
            var view = await scope.Service.ReadAsync(submitted.BatchId, forDecision: true, default);
            Assert.Equal((409, FinanceInstrumentOpeningBatchCodesV1.PeriodNotOpen), Refusal(await Assert.ThrowsAsync<FinanceInstrumentOpeningBatchException>(
                () => scope.Service.ReverseLinesAsync(submitted.BatchId, new ReverseFinanceInstrumentOpeningLinesV1(view.Version,
                    view.ContentSha256, [2], "SENTETIK yanlış"), scope.Context, Key("m-reverse-closed"), default))));
        }

        run.Period = OpeningPeriodState.Open;
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CustomerInstruments WHERE Status = 9"));
    }

    private static (int Status, string Code) Refusal(FinanceInstrumentOpeningBatchException exception) => (exception.Status, exception.Code);
}
