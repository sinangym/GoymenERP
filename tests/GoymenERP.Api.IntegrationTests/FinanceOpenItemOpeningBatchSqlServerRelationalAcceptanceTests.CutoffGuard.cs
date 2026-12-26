using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// YOL-D259 / ASSUMPTION-YOLD259-2 on real SQL: open items an approved two-person opening batch records are dated on or
/// before the cut-off, so the guard lets them in only as opening rows. Before the opening journal is released they pass;
/// after the release only a line with an approved late-day decision passes (FNS-D310, see the LateLedger facts). The release gate
/// and the deadline are SENTETIK ports; every code, amount and date is SENTETIK.
/// </summary>
public sealed partial class FinanceOpenItemOpeningBatchSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_batch_approved_in_time_after_the_release_is_refused_without_a_late_day_decision_and_the_same_document_is_not_loaded_twice()
    {
        await using var run = await Run.StartAsync();
        run.Party("CAR-000901", "SENTETIK GEC DEVIR", salesCode: "120.01.SNT901", isCustomer: true);
        var today = Today();
        // Approved on the last day itself, but nobody approved a ledger day for it: the approval day is no ledger day.
        run.Guard(FinanceOpeningReleaseStateV1.Released, Deadline(FinanceOpeningLateTransferDeadlineStatusV1.Found, today));
        var refused = await Assert.ThrowsAsync<FinanceOpeningCutoffViolationException>(() => run.SubmitAndApproveAsync(
            FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, Csv("MIKRO,R-905,120.01.SNT901,Fatura,F-905,2026-12-20,,TRY,10,10,,"),
            "late-no-decision", preview => Assert.Empty(preview.Issues)));
        Assert.Equal(FinanceOpeningCutoffGuardCodesV1.RecordBeforeOpeningCutoff, refused.Code);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM [finance].[OpenItems]"));

        await using var second = await Run.StartAsync();
        second.Party("CAR-000901", "SENTETIK GEC DEVIR", salesCode: "120.01.SNT901", isCustomer: true);
        second.Guard(FinanceOpeningReleaseStateV1.NotReleased, Deadline(FinanceOpeningLateTransferDeadlineStatusV1.Found, today));
        var decided = await second.SubmitAndApproveAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind,
            Csv("MIKRO,R-901,120.01.SNT901,Fatura,F-901,2026-12-20,,TRY,10,10,,"), "in-time", preview => Assert.Empty(preview.Issues));
        Assert.Equal(1, decided.AppliedLines);
        Assert.Equal(1, await second.ScalarAsync<int>(
            "SELECT COUNT(*) FROM [finance].[OpenItems] WHERE [EconomicDate] = '2026-12-20' AND [CompanyId] = @company",
            ("@company", CompanyA)));

        // The same Mikro document again: the batch's own rule refuses it before any approval.
        await using var scope = second.Open(CompanyA, Preparer);
        var again = await scope.Service.PreviewAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, "SENTETIK-again.csv",
            Csv("MIKRO,R-901,120.01.SNT901,Fatura,F-901,2026-12-20,,TRY,10,10,,"), default);
        Assert.Contains(again.Issues, issue => issue.Code == FinanceOpenItemOpeningBatchCodesV1.SourceLoaded);
    }

    [SqlServerFact]
    public async Task After_the_last_day_a_late_batch_is_refused_and_an_unreadable_gate_is_unavailable_with_nothing_recorded()
    {
        await using var run = await Run.StartAsync();
        run.Party("CAR-000902", "SENTETIK GEC KALAN", salesCode: "120.01.SNT902", isCustomer: true);
        run.Guard(FinanceOpeningReleaseStateV1.Released, Deadline(FinanceOpeningLateTransferDeadlineStatusV1.Found, Today().AddDays(-1)));
        var refused = await Assert.ThrowsAsync<FinanceOpeningCutoffViolationException>(() => run.SubmitAndApproveAsync(
            FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, Csv("MIKRO,R-902,120.01.SNT902,Fatura,F-902,2026-12-20,,TRY,10,10,,"),
            "late-after", preview => Assert.Empty(preview.Issues)));
        Assert.Equal((FinanceOpeningCutoffGuardCodesV1.RecordBeforeOpeningCutoff, "economicDate"), (refused.Code, refused.Field));

        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM [finance].[OpenItems] WHERE [CompanyId] = @company",
            ("@company", CompanyA)));

        // The refused batch stays in the decision queue, so the unreadable gate is judged on a store of its own.
        await using var other = await Run.StartAsync();
        other.Party("CAR-000903", "SENTETIK KAPI OKUNAMAZ", salesCode: "120.01.SNT903", isCustomer: true);
        other.Guard(FinanceOpeningReleaseStateV1.Unavailable, Deadline(FinanceOpeningLateTransferDeadlineStatusV1.Found, Today()));
        var unavailable = await Assert.ThrowsAsync<FinanceOpeningCutoffViolationException>(() => other.SubmitAndApproveAsync(
            FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, Csv("MIKRO,R-903,120.01.SNT903,Fatura,F-903,2026-12-20,,TRY,10,10,,"),
            "gate-unavailable", preview => Assert.Empty(preview.Issues)));
        Assert.True(unavailable.IsUnavailable);

        Assert.Equal(0, await other.ScalarAsync<int>("SELECT COUNT(*) FROM [finance].[OpenItems] WHERE [CompanyId] = @company",
            ("@company", CompanyA)));
    }

    [SqlServerFact]
    public async Task Before_the_release_an_approved_batch_passes_without_reading_the_deadline()
    {
        await using var run = await Run.StartAsync();
        run.Party("CAR-000904", "SENTETIK ACILIS", salesCode: "120.01.SNT904", isCustomer: true);
        // NotReleased: the deadline is not read at all (here it could not even be read).
        run.Guard(FinanceOpeningReleaseStateV1.NotReleased, Deadline(FinanceOpeningLateTransferDeadlineStatusV1.Unavailable, null));
        var decided = await run.SubmitAndApproveAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind,
            Csv("MIKRO,R-904,120.01.SNT904,Fatura,F-904,2026-12-20,,TRY,10,10,,"), "not-released", preview => Assert.Empty(preview.Issues));
        Assert.Equal(1, decided.AppliedLines);
    }

    private static DateOnly Today() =>
        FinanceBusinessDay.TryToday(TimeProvider.System, out var today) ? today : throw new InvalidOperationException();

    private static IFinanceOpeningLateTransferDeadlineReadPortV1 Deadline(FinanceOpeningLateTransferDeadlineStatusV1 status,
        DateOnly? lastDay) => new FixedDeadline(new FinanceOpeningLateTransferDeadlineAnswerV1(status, lastDay,
        status == FinanceOpeningLateTransferDeadlineStatusV1.Unavailable ? "SENTETIK-unavailable" : null));

    private sealed class FixedDeadline(FinanceOpeningLateTransferDeadlineAnswerV1 answer) : IFinanceOpeningLateTransferDeadlineReadPortV1
    {
        public Task<FinanceOpeningLateTransferDeadlineAnswerV1> ReadAsync(Guid companyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(answer);
    }

    private sealed class FixedGate(FinanceOpeningReleaseStateV1 state) : IFinanceOpeningReleaseReadPortV1
    {
        public Task<FinanceOpeningReleaseStateV1> ReadAsync(System.Data.Common.DbConnection connection,
            System.Data.Common.DbTransaction transaction, Guid companyId, Guid currencyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(state);
    }

    private sealed partial class Run
    {
        /// <summary>The cut-off guard's SENTETIK ports for every context <see cref="Open"/> builds from now on.</summary>
        public ServiceProvider? GuardServices { get; private set; }

        public void Guard(FinanceOpeningReleaseStateV1 gate, IFinanceOpeningLateTransferDeadlineReadPortV1 deadline)
        {
            GuardServices = new ServiceCollection()
                .AddSingleton(Cutoff)
                .AddSingleton<IFinanceOpeningReleaseReadPortV1>(new FixedGate(gate))
                .AddSingleton(deadline)
                .BuildServiceProvider();
        }
    }
}
