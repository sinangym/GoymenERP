using System.Net;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>YOL-D259: the cutoff date in front of the opening approval and the release fence between it and Finance. All data is SENTETIK.</summary>
public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task An_opening_record_either_commits_before_the_last_read_or_sees_the_opening_as_released()
    {
        var lira = SettingsCurrencyIdentitiesV1.TurkishLira;
        var probe = new OpeningFenceProbe();
        var held = new ReleaseProbe();
        await using var run = await OpeningRunAsync(withProducts: true, services: services =>
        {
            probe.Register(services);
            held.Register(services);
        });
        var (_, draft) = await OpeningStockReadyAsync(run, "release-fence");
        var finance = new AccountingOpeningReleaseFenceV1();

        // A writer that already asked keeps the approval out until it ends: 503, nothing recorded.
        await using (var writer = new SqlConnection(run.Factory.DatabaseConnectionString))
        {
            await writer.OpenAsync();
            await using var open = (SqlTransaction)await writer.BeginTransactionAsync();
            Assert.Equal(AccountingOpeningReleaseStateV1.NotReleased, await finance.ReadAsync(writer, open, CompanyA, lira));
            using var busy = await ApproveOpeningAsync(run, Checker, draft.DraftId, Key("release-fence"));
            Assert.Equal(HttpStatusCode.ServiceUnavailable, busy.StatusCode);
            Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId = @c", ("@c", CompanyA)));
            await open.RollbackAsync();
        }

        // A writer that asks while the approval holds the fence waits for its commit and then reads Released.
        Task<(AccountingOpeningReleaseStateV1, AccountingOpeningReleaseStateV1)>? racing = null;
        var blocked = false;
        Func<Task> race = async () =>
        {
            racing = Task.Run(async () =>
            {
                await using var late = new SqlConnection(run.Factory.DatabaseConnectionString);
                await late.OpenAsync();
                await using var open = (SqlTransaction)await late.BeginTransactionAsync();
                return (await finance.ReadAsync(late, open, CompanyA, lira), await finance.ReadAsync(late, open, CompanyA, Guid.NewGuid()));
            });
            blocked = await BlockedRequestAsync(run, racing);
        };
        using (var approved = await ApproveOpeningAsync(run, Checker, draft.DraftId, Key("release-fence"),
            beforePosting: () => held.WhileHeld = race))
        {
            Assert.True(approved.StatusCode == HttpStatusCode.OK, await approved.Content.ReadAsStringAsync());
        }

        Assert.True(blocked, "The Finance side was never seen waiting on the opening release fence.");
        Assert.Equal((AccountingOpeningReleaseStateV1.Released, AccountingOpeningReleaseStateV1.NotReleased), await racing!);

        // A Finance record dated before the opening that still gets in is shown on the posted opening; the journal stays.
        await run.GrantAsync(Checker, AccountingSubledgerReconciliationPermissionNamesV1.Read);
        Assert.Empty(Assert.Single((await OpeningStatusAsync(run, Checker)).Currencies).AfterPosting!);
        await RecordReceiptAsync(run, lira, "0.01");
        var after = Assert.Single((await OpeningStatusAsync(run, Checker)).Currencies).AfterPosting!;
        Assert.NotEmpty(after);
        Assert.All(after, line => Assert.Equal(AccountingSubledgerReconciliationStatusesV1.Difference, line.Status));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId = @c", ("@c", CompanyA)));
    }

    /// <summary>
    /// The approval's session loses a real deadlock on the release fence: sp_getapplock answers -3, the caller reads 409 and nothing is recorded.
    /// The same key approves once the other session is gone.
    /// </summary>
    [SqlServerFact]
    public async Task An_approval_chosen_as_the_deadlock_victim_on_the_release_fence_answers_409_and_records_nothing()
    {
        const string Low = "SET DEADLOCK_PRIORITY LOW;";
        const string Applock = "EXEC sp_getapplock @Resource = N'SENTETIK-opening-deadlock', @LockMode = N'Exclusive', "
            + "@LockOwner = N'Transaction', @LockTimeout = 30000;";
        var held = new ReleaseProbe();
        await using var run = await OpeningRunAsync(withProducts: true, services: held.Register);
        var (_, draft) = await OpeningStockReadyAsync(run, "release-deadlock");
        await using (var writer = new SqlConnection(run.Factory.DatabaseConnectionString))
        {
            await writer.OpenAsync();
            await using var open = (SqlTransaction)await writer.BeginTransactionAsync();
            Assert.Equal(AccountingOpeningReleaseStateV1.NotReleased,
                await new AccountingOpeningReleaseFenceV1().ReadAsync(writer, open, CompanyA, SettingsCurrencyIdentitiesV1.TurkishLira));
            Task<int>? waiting = null;
            var blocked = false;
            held.BeforeHold = async context =>
            {
                await context.Database.ExecuteSqlRawAsync(Low);
                await context.Database.ExecuteSqlRawAsync(Applock);
                waiting = Task.Run(async () =>
                {
                    await using var command = new SqlCommand(Applock, writer, open);
                    return await command.ExecuteNonQueryAsync();
                });
                blocked = await BlockedRequestAsync(run, waiting);
            };
            using var lost = await ApproveOpeningAsync(run, Checker, draft.DraftId, Key("release-deadlock"));
            var body = await lost.Content.ReadAsStringAsync();
            Assert.True(lost.StatusCode == HttpStatusCode.Conflict && body.Contains(AccountingStoreCodes.ConcurrentChange, StringComparison.Ordinal), body);
            Assert.True(blocked, "The other session was never seen waiting on the approval.");
            await waiting!;
            await open.RollbackAsync();
        }

        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId = @c", ("@c", CompanyA)));
        held.BeforeHold = null;
        using var approved = await ApproveOpeningAsync(run, Checker, draft.DraftId, Key("release-deadlock"));
        Assert.True(approved.StatusCode == HttpStatusCode.OK, await approved.Content.ReadAsStringAsync());
    }

    [SqlServerFact]
    public async Task The_opening_stays_closed_until_its_cutoff_date_is_approved()
    {
        var cutoff = new CutoffReadProbe();
        await using var run = await OpeningRunAsync(withProducts: true, services: cutoff.Register, cutoff: false);
        var (_, draft) = await OpeningStockReadyAsync(run, "cutoff", stop: AccountingOpeningJournalCodesV1.CutoffMissing);

        async Task ClosedAsync(string code)
        {
            using var refused = await ApproveOpeningAsync(run, Checker, draft.DraftId, Key("cutoff"));
            var body = await refused.Content.ReadAsStringAsync();
            Assert.True(refused.StatusCode == HttpStatusCode.Conflict, body);
            Assert.Equal([code], OpeningRefusal(body).Refusals);
        }

        await ClosedAsync(AccountingOpeningJournalCodesV1.CutoffMissing);
        using (var proposed = await ProposeCutoffAsync(run, Preparer, OpeningDate, 0, Key("cutoff-date")))
        {
            Assert.True(proposed.StatusCode == HttpStatusCode.OK, await proposed.Content.ReadAsStringAsync());
        }

        await ClosedAsync(AccountingOpeningJournalCodesV1.CutoffMissing);
        using (var second = await ApproveCutoffAsync(run, Checker, 1, Key("cutoff-date-approve")))
        {
            Assert.True(second.StatusCode == HttpStatusCode.OK, await second.Content.ReadAsStringAsync());
        }

        cutoff.Down = true;
        using (var unread = await ApproveOpeningAsync(run, Checker, draft.DraftId, Key("cutoff")))
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, unread.StatusCode);
        }

        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId = @c", ("@c", CompanyA)));
        cutoff.Down = false;
        using var approved = await ApproveOpeningAsync(run, Checker, draft.DraftId, Key("cutoff"));
        Assert.True(approved.StatusCode == HttpStatusCode.OK, await approved.Content.ReadAsStringAsync());
    }

    /// <summary>The real read of the approved date, which a test can make unreadable.</summary>
    private sealed class CutoffReadProbe
    {
        public bool Down { get; set; }

        public void Register(IServiceCollection services)
        {
            services.RemoveAll<IAccountingOpeningCutoffReadV1>();
            services.AddScoped<IAccountingOpeningCutoffReadV1>(provider =>
                new Probed(this, new AccountingOpeningCutoffReadV1(provider.GetRequiredService<IAccountingOpeningCutoffStoreV1>())));
        }

        private sealed class Probed(CutoffReadProbe probe, IAccountingOpeningCutoffReadV1 inner) : IAccountingOpeningCutoffReadV1
        {
            public Task<AccountingOpeningCutoffAnswerV1> ReadAsync(Guid companyId, CancellationToken cancellationToken = default) =>
                probe.Down ? throw new InvalidOperationException("SENTETIK: the cutoff date is unreadable.") : inner.ReadAsync(companyId, cancellationToken);
        }
    }

    private sealed class ReleaseProbe
    {
        public Func<Task>? WhileHeld { get; set; }

        /// <summary>Runs on the approval's own transaction, before it asks for the fence.</summary>
        public Func<AccountingDbContext, Task>? BeforeHold { get; set; }

        public void Register(IServiceCollection services)
        {
            services.RemoveAll<IAccountingOpeningReleaseLockV1>();
            services.AddScoped<IAccountingOpeningReleaseLockV1>(provider =>
            {
                var context = provider.GetRequiredService<AccountingDbContext>();
                return new Probed(this, new AccountingOpeningReleaseLockV1(context), context);
            });
        }

        private sealed class Probed(ReleaseProbe probe, IAccountingOpeningReleaseLockV1 inner, AccountingDbContext context) : IAccountingOpeningReleaseLockV1
        {
            public async Task<bool> HoldAsync(Guid companyId, CancellationToken cancellationToken = default)
            {
                if (probe.BeforeHold is { } before) await before(context);
                var granted = await inner.HoldAsync(companyId, cancellationToken);
                if (granted && probe.WhileHeld is { } held) await held();
                return granted;
            }
        }
    }
}
