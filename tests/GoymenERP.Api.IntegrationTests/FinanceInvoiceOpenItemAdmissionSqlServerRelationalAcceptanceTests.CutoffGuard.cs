using System.Diagnostics;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// YOL-D259 guard (FinanceOpeningCutoffGuard) on real SQL, through the invoice admission save: the guard re-reads the cut-off
/// under its own Shared application lock inside the save's transaction, so a cut-off that moved after the service's own
/// check still stops the row. SENTETIK numbers, Cari and amounts only.
/// </summary>
public sealed partial class FinanceInvoiceOpenItemAdmissionSqlServerRelationalAcceptanceTests
{
    private static readonly DateOnly GuardCutoff = new(2026, 12, 31);

    [SqlServerFact]
    public async Task The_guard_refuses_an_item_dated_on_the_cutoff_with_nothing_written_and_admits_the_day_after()
    {
        await using var run = await Run.StartAsync();
        var onDay = OfficialInvoice("SNT2026000000701", GuardCutoff, "10.00") with { EconomicDate = GuardCutoff };
        // The service's own check still sees the early SENTETIK cut-off: only the guard, reading again under its lock, stops it.
        var refused = await Assert.ThrowsAsync<FinanceOpeningCutoffViolationException>(() =>
            run.AdmitGuardedAsync(CompanyA, "guard-on-day", onDay, SyntheticFinanceOpeningCutoffDate.Found(GuardCutoff)));
        Assert.False(refused.IsUnavailable);
        Assert.Equal((FinanceOpeningCutoffGuardCodesV1.RecordBeforeOpeningCutoff, "economicDate"), (refused.Code, refused.Field));

        var later = OfficialInvoice("SNT2027000000701", GuardCutoff.AddDays(1), "10.00") with { EconomicDate = GuardCutoff.AddDays(1) };
        Assert.Equal(CommandOutcome.Succeeded, (await run.AdmitGuardedAsync(CompanyA, "guard-next-day", later,
            SyntheticFinanceOpeningCutoffDate.Found(GuardCutoff))).Outcome);

        await using var db = run.EconomicDateContext();
        Assert.Equal(0, await db.OpenItems.CountAsync(item => item.SourceId == onDay.InvoiceId));
        Assert.Equal(1, await db.OpenItems.CountAsync(item => item.SourceId == later.InvoiceId));
        // Nothing was recorded for the refused key: the same key with a later date is a new admission, not a replay.
        var retried = onDay with { DocumentDate = GuardCutoff.AddDays(1), EconomicDate = GuardCutoff.AddDays(1) };
        Assert.Equal(CommandOutcome.Succeeded, (await run.AdmitGuardedAsync(CompanyA, "guard-on-day", retried,
            SyntheticFinanceOpeningCutoffDate.Found(GuardCutoff))).Outcome);
    }

    [SqlServerFact]
    public async Task The_guard_answers_unavailable_when_the_cutoff_cannot_be_read_or_is_not_configured_and_records_nothing()
    {
        await using var run = await Run.StartAsync();
        var invoice = OfficialInvoice("SNT2027000000702", GuardCutoff.AddDays(5), "10.00") with { EconomicDate = GuardCutoff.AddDays(5) };
        // K-117: fail-closed; neither an unreadable nor a missing cut-off lets a dated row through.
        var notConfigured = SyntheticFinanceOpeningCutoffDate.Answer(FinanceOpeningCutoffDateStatusV1.NotConfigured);
        foreach (var answer in new[]
                 {
                     SyntheticFinanceOpeningCutoffDate.Answer(FinanceOpeningCutoffDateStatusV1.Unavailable, unavailableCode: "SENTETIK-unavailable"),
                     notConfigured,
                 })
        {
            var refused = await Assert.ThrowsAsync<FinanceOpeningCutoffViolationException>(() =>
                run.AdmitGuardedAsync(CompanyA, "guard-unavailable", invoice, answer));
            Assert.True(refused.IsUnavailable);
            Assert.Equal(FinanceOpeningCutoffGuardCodesV1.OpeningCutoffUnavailable, refused.Code);
            Assert.Equal(answer == notConfigured, refused.IsCutoffNotConfigured);
        }

        await using (var db = run.EconomicDateContext())
            Assert.Equal(0, await db.OpenItems.CountAsync(item => item.SourceId == invoice.InvoiceId));

        // Nothing was recorded for the key: the same request passes once the cut-off answers.
        Assert.Equal(CommandOutcome.Succeeded, (await run.AdmitGuardedAsync(CompanyA, "guard-unavailable", invoice,
            SyntheticFinanceOpeningCutoffDate.Found(GuardCutoff))).Outcome);
    }

    [SqlServerFact]
    public async Task A_cutoff_approval_holding_the_lock_exclusive_makes_the_save_wait_and_a_shared_holder_does_not()
    {
        await using var run = await Run.StartAsync();
        var resource = FinanceOpeningCutoffLockV1.Resource(CompanyA);

        // Another reader (Shared) never blocks a save.
        await using (var shared = await run.HoldCutoffLockAsync(resource, "Shared"))
        {
            var watch = Stopwatch.StartNew();
            var invoice = OfficialInvoice("SNT2027000000703", GuardCutoff.AddDays(1), "10.00") with { EconomicDate = GuardCutoff.AddDays(1) };
            Assert.Equal(CommandOutcome.Succeeded, (await run.AdmitGuardedAsync(CompanyA, "guard-shared", invoice,
                SyntheticFinanceOpeningCutoffDate.Found(GuardCutoff))).Outcome);
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"A Shared holder blocked the save for {watch.Elapsed}.");
        }

        // The approval (Exclusive) makes the save wait until it commits; then the save judges the cut-off it put in force.
        var held = await run.HoldCutoffLockAsync(resource, "Exclusive");
        var blocked = OfficialInvoice("SNT2027000000704", GuardCutoff.AddDays(1), "10.00") with { EconomicDate = GuardCutoff.AddDays(1) };
        var save = run.AdmitGuardedAsync(CompanyA, "guard-exclusive", blocked, SyntheticFinanceOpeningCutoffDate.Found(GuardCutoff));
        await Task.Delay(TimeSpan.FromSeconds(2));
        Assert.False(save.IsCompleted, "The save did not wait for the Exclusive holder.");
        await held.DisposeAsync();
        Assert.Equal(CommandOutcome.Succeeded, (await save).Outcome);

        // Held past the 15 s timeout: 503, nothing written, and the same key passes once the lock is free.
        var stuck = OfficialInvoice("SNT2027000000705", GuardCutoff.AddDays(1), "10.00") with { EconomicDate = GuardCutoff.AddDays(1) };
        await using (await run.HoldCutoffLockAsync(resource, "Exclusive"))
        {
            var timedOut = await Assert.ThrowsAsync<FinanceOpeningCutoffViolationException>(() => run.AdmitGuardedAsync(CompanyA,
                "guard-timeout", stuck, SyntheticFinanceOpeningCutoffDate.Found(GuardCutoff)));
            Assert.True(timedOut.IsUnavailable);
        }

        Assert.Equal(CommandOutcome.Succeeded, (await run.AdmitGuardedAsync(CompanyA, "guard-timeout", stuck,
            SyntheticFinanceOpeningCutoffDate.Found(GuardCutoff))).Outcome);
    }

    private sealed partial class Run
    {
        /// <summary>The admission save with the cut-off guard on its context; the service's own check keeps the early cut-off.</summary>
        public async Task<FinanceOpenItemAdmissionResult> AdmitGuardedAsync(Guid company, string key,
            FinanceInvoiceOpenItemAdmissionV1 invoice, IFinanceOpeningCutoffDateReadPortV1 guardCutoff)
        {
            var companyContext = new CompanyContext();
            companyContext.Set(company);
            var collector = new AuditEventCollector();
            await using var services = new ServiceCollection()
                .AddSingleton<ICompanyContext>(companyContext)
                .AddSingleton(guardCutoff)
                .BuildServiceProvider();
            var options = new DbContextOptionsBuilder<FinanceDbContext>()
                .UseSqlServer(Factory.DatabaseConnectionString,
                    sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", FinanceDbContext.Schema))
                .AddInterceptors(new FinanceOpeningCutoffGuard(services), new AuditSaveChangesInterceptor(collector, companyContext))
                .Options;
            await using var dbContext = new FinanceDbContext(options, companyContext);
            var service = new FinanceInvoiceOpenItemAdmissionService(dbContext, companyContext,
                new FixedCurrentUser(Actor, company), new SyntheticParty(company), new SyntheticAuthority(PermissionDecision.Allowed),
                collector, new FinanceAuditEnvelope("synthetic.finance.invoice-open-items.admit", ["SENTETIK-FINANCE"], "Web"),
                TimeProvider.System, SyntheticFinanceOpeningCutoffDate.Default);
            return await service.AdmitAsync(new FinanceContext(company, Actor, $"f2a-{Guid.NewGuid():N}", null),
                new CommandMetadata($"f2a-{key}"), invoice, CancellationToken.None);
        }

        /// <summary>Another session holding the cut-off application lock in <paramref name="mode"/> until disposed.</summary>
        public async Task<IAsyncDisposable> HoldCutoffLockAsync(string resource, string mode)
        {
            var connection = new SqlConnection(Factory.DatabaseConnectionString);
            await connection.OpenAsync();
            var transaction = (SqlTransaction)await connection.BeginTransactionAsync();
            await using (var command = new SqlCommand(
                             "DECLARE @r int; EXEC @r = sp_getapplock @Resource = @resource, @LockMode = @mode, "
                             + "@LockOwner = N'Transaction', @LockTimeout = 5000; SELECT @r;", connection, transaction))
            {
                command.Parameters.AddWithValue("@resource", resource);
                command.Parameters.AddWithValue("@mode", mode);
                Assert.True((int)(await command.ExecuteScalarAsync())! >= 0, "The SENTETIK holder did not get the lock.");
            }

            return new Holder(connection, transaction);
        }

        private sealed class Holder(SqlConnection connection, SqlTransaction transaction) : IAsyncDisposable
        {
            public async ValueTask DisposeAsync()
            {
                await transaction.CommitAsync();
                await transaction.DisposeAsync();
                await connection.DisposeAsync();
            }
        }
    }
}
