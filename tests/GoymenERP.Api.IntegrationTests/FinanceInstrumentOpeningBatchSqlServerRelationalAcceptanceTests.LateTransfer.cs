using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// kural + YOL-D152 + YOL-D264 on REAL SQL for the cheque/note opening batch: a late batch needs its reason, after the last
/// day no line passes without the approved late-day decision, and while the opening journal's period is not open the batch waits
/// and records nothing. The gate and the last day are SYNTHETIC ports; every value is SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class FinanceInstrumentOpeningBatchSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_late_cheque_batch_needs_its_reason_records_nothing_after_the_last_day_and_waits_while_the_period_is_closed()
    {
        await using var run = await Run.StartAsync();
        run.Party("CAR-000371", "SENTETIK GEC CEK", isCustomer: true);
        run.Late.Posted();
        run.Late.LastDayFromToday(-1);
        var file = Csv(
            "MIKRO,GL-1,Received,Cheque,InPortfolio,SNT-C-901,SENTETIK Keşideci,SENTETIK Banka,,CAR-000371,2026-11-20,2026-12-31,2027-01-20,TRY,100,,,,,",
            "MIKRO,GL-2,Received,Note,InPortfolio,SNT-S-902,SENTETIK Borçlu,,,CAR-000371,2026-11-20,2026-12-31,2027-01-20,TRY,200,,,,,");
        var submitted = await SubmitAsync(run, file, "gl");

        await using (var scope = run.Open(Approver))
        {
            var approve = new DecideFinanceInstrumentOpeningBatchV1(true, submitted.Version, submitted.ContentSha256, null);
            Assert.Equal((400, FinanceInstrumentOpeningBatchCodesV1.LateReasonRequired), Refusal(await Assert.ThrowsAsync<FinanceInstrumentOpeningBatchException>(
                () => scope.Service.DecideAsync(submitted.BatchId, approve, scope.Context, Key("gl-a0"), default))));
            var stopped = await Assert.ThrowsAsync<FinanceInstrumentOpeningBatchException>(() => scope.Service.DecideAsync(submitted.BatchId,
                approve with { Reason = "SENTETIK gec cek" }, scope.Context, Key("gl-a"), default));
            Assert.Equal((409, FinanceInstrumentOpeningBatchCodesV1.ApplyRefused), Refusal(stopped));
            Assert.Equal([(2, FinanceOpeningLateTransferCodesV1.AfterLastDay), (3, FinanceOpeningLateTransferCodesV1.AfterLastDay)],
                stopped.Issues.Select(issue => (issue.LineNumber, issue.Code)));
        }

        // Without the approved late-day decision (FNS-D310) no cheque or note after the last day is recorded; exclusion remains.
        await using (var scope = run.Open(SecondApprover))
        {
            var view = await scope.Service.ReadAsync(submitted.BatchId, forDecision: true, default);
            await scope.Service.ExcludeLinesAsync(submitted.BatchId, new ExcludeFinanceInstrumentOpeningLinesV1(view.Version,
                view.ContentSha256, [2, 3], "SENTETIK son gunden sonra"), scope.Context, Key("gl-b"), default);
            Assert.Equal(0, (await scope.Service.ReadAsync(submitted.BatchId, forDecision: true, default)).AppliedLines);
        }

        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CustomerInstruments"));

        // December closed: a second late file waits for a period decision, nothing is recorded, and is cancelled by a rejection.
        run.Late.Posted(periodOpen: false);
        var waitingFile = Csv(
            "MIKRO,GL-3,Received,Cheque,InPortfolio,SNT-C-903,SENTETIK Keşideci,SENTETIK Banka,,CAR-000371,2026-11-20,2026-12-31,2027-01-20,TRY,300,,,,,");
        var second = await SubmitAsync(run, waitingFile, "gl2");
        var guard = Assert.IsType<SqlOperation>(new AddOpeningLateTransfer().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);
        await using (var scope = run.Open(Approver))
        {
            var waiting = await scope.Service.DecideAsync(second.BatchId,
                new DecideFinanceInstrumentOpeningBatchV1(true, second.Version, second.ContentSha256, "SENTETIK donem kapali"), scope.Context,
                Key("gl2-a"), default);
            Assert.Equal((FinanceInstrumentOpeningBatchStatusesV1.AwaitingPeriodDecision, 0), (waiting.Result.Batch.Status, waiting.Result.AppliedLines));
            // Only the waiting state stops the rollback here: before the decision the same guard passed.
            Assert.Equal(52769, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
            var cancelled = await scope.Service.DecideAsync(second.BatchId,
                new DecideFinanceInstrumentOpeningBatchV1(false, waiting.Result.Batch.Version, second.ContentSha256, "SENTETIK iptal"),
                scope.Context, Key("gl2-b"), default);
            Assert.Equal(FinanceInstrumentOpeningBatchStatusesV1.Rejected, cancelled.Result.Batch.Status);
        }

        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CustomerInstruments WHERE SerialNumber = N'SNT-C-903'"));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.InstrumentOpeningBatchLines WHERE SourceId = N'GL-3' AND Released = 1"));
    }

    private static async Task<FinanceInstrumentOpeningBatchViewV1> SubmitAsync(Run run, byte[] file, string key)
    {
        await using var scope = run.Open(Preparer);
        var preview = await scope.Service.PreviewAsync($"SENTETIK-{key}.csv", file, default);
        Assert.Empty(preview.Issues);
        return (await scope.Service.SubmitAsync($"SENTETIK-{key}.csv", file, preview.ContentSha256, scope.Context, Key($"{key}-submit"),
            default)).View;
    }
}
