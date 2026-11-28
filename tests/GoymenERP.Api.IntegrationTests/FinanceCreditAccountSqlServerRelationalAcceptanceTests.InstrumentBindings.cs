using System.Data.Common;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class FinanceCreditAccountSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Retained_instrument_binding_refuses_a_second_credit_and_preserves_original_approval_replay()
    {
        await using var run = await Run.StartAsync();
        var instrument = await BindingSqlInstrument(run);
        var a = await BindingSqlPropose(run, "binding-A", instrument);
        var b = await BindingSqlPropose(run, "binding-B", instrument);
        var key = Key("binding-original");
        CreditAccountCommandResult original;
        await using (var scope = new InstrumentBindingScope(run))
        {
            original = await scope.Approve(a.Id, key);
            Assert.Equal(CommandOutcome.Succeeded, original.Outcome); scope.AssertClean();
        }
        var retained = await run.ScalarAsync<string>("SELECT SourceProfileJson FROM finance.CreditAccounts WHERE Id=@id", ("@id", a.Id));
        await using (var scope = new InstrumentBindingScope(run))
        {
            var refused = await scope.Approve(b.Id, Key("binding-refused"));
            Assert.Equal(CommandOutcome.ValidationFailed, refused.Outcome);
            Assert.Equal("credit_instrument_already_bound", Assert.Single(refused.Issues).Code);
            Assert.Equal(0, scope.Saves.Attempts); scope.AssertClean();
        }
        await using (var restarted = new InstrumentBindingScope(run))
        {
            var replay = await restarted.Approve(a.Id, key);
            Assert.True(replay.IsReplay); Assert.Equal(original.OriginalCorrelationId, replay.OriginalCorrelationId);
            Assert.Equal(JsonSerializer.Serialize(original.Resource, FinanceJson.CreateOptions()),
                JsonSerializer.Serialize(replay.Resource, FinanceJson.CreateOptions()));
            Assert.Equal(0, restarted.Saves.Attempts); restarted.AssertClean();
        }
        Assert.Equal(retained, await run.ScalarAsync<string>("SELECT SourceProfileJson FROM finance.CreditAccounts WHERE Id=@id", ("@id", a.Id)));
        await BindingSqlDurable(run, a.Id, b.Id);
    }

    [SqlServerFact]
    public async Task Two_native_SQL_sessions_cannot_approve_the_same_instrument_and_loser_same_key_retry_is_readonly_refused()
    {
        await using var run = await Run.StartAsync();
        var instrument = await BindingSqlInstrument(run);
        var a = await BindingSqlPropose(run, "race-A", instrument);
        var b = await BindingSqlPropose(run, "race-B", instrument);
        var barrier = new InstrumentBindingBarrier();
        await using var first = new InstrumentBindingScope(run, barrier);
        await using var second = new InstrumentBindingScope(run, barrier);
        var keys = new[] { Key("binding-race-A"), Key("binding-race-B") };
        var results = await Task.WhenAll(first.Approve(a.Id, keys[0]), second.Approve(b.Id, keys[1]));
        Assert.Equal(2, barrier.Reads); // Both actual retained-range SELECTs completed before either decision save.
        var winner = Array.FindIndex(results, x => x.Outcome == CommandOutcome.Succeeded);
        Assert.InRange(winner, 0, 1);
        Assert.Single(results, x => x.Outcome == CommandOutcome.Succeeded);
        Assert.Equal(CommandOutcome.Unavailable, results[1 - winner].Outcome);
        Assert.Equal(1, first.Saves.Attempts); Assert.Equal(1, second.Saves.Attempts); // No mutation retry.
        first.AssertClean(); second.AssertClean();
        var ids = new[] { a.Id, b.Id };
        await using (var retry = new InstrumentBindingScope(run))
        {
            var refused = await retry.Approve(ids[1 - winner], keys[1 - winner]);
            Assert.Equal(CommandOutcome.ValidationFailed, refused.Outcome);
            Assert.Equal("credit_instrument_already_bound", Assert.Single(refused.Issues).Code);
            Assert.False(refused.IsReplay); Assert.Equal(0, retry.Saves.Attempts); retry.AssertClean();
        }
        await using (var replayScope = new InstrumentBindingScope(run))
        {
            var replay = await replayScope.Approve(ids[winner], keys[winner]);
            Assert.True(replay.IsReplay); Assert.Equal(results[winner].OriginalCorrelationId, replay.OriginalCorrelationId);
            Assert.Equal(0, replayScope.Saves.Attempts); replayScope.AssertClean();
        }
        await BindingSqlDurable(run, ids[winner], ids[1 - winner]);
        // This is an actual two-session lock race, not an interceptor-generated 1205 or a mutation-retry protocol.
    }

    [SqlServerFact]
    public async Task Binding_range_read_late_permission_loss_or_completed_cancellation_rolls_back_and_same_key_remains_available()
    {
        foreach (var cancel in new[] { false, true })
        {
            await using var run = await Run.StartAsync();
            var instrument = await BindingSqlInstrument(run);
            var proposed = await BindingSqlPropose(run, "late-binding", instrument);
            using var cancellation = new CancellationTokenSource();
            var read = new InstrumentBindingRead();
            await using (var scope = new InstrumentBindingScope(run, read))
            {
                read.After = () => { if (cancel) cancellation.Cancel(); else scope.Permission.Allowed = false; };
                if (cancel) await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scope.Approve(proposed.Id, Key("late-binding"), cancellation.Token));
                else Assert.Equal(CommandOutcome.Denied, (await scope.Approve(proposed.Id, Key("late-binding"))).Outcome);
                Assert.Equal(1, read.Reads); Assert.Equal(0, scope.Saves.Attempts); scope.AssertClean();
            }
            Assert.Equal(1L, await run.ScalarAsync<long>("SELECT Version FROM finance.CreditAccounts WHERE Id=@id", ("@id", proposed.Id)));
            Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CreditAccountCommands WHERE CommandName=@cmd",
                ("@cmd", FinanceCreditAccountService.ApproveCommand)));
            await using var retry = new InstrumentBindingScope(run);
            var approved = await retry.Approve(proposed.Id, Key("late-binding"));
            Assert.Equal(CommandOutcome.Succeeded, approved.Outcome); Assert.False(approved.IsReplay);
            Assert.Equal(1, retry.Saves.Attempts); retry.AssertClean();
            Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityType=N'Finance.CreditAccount' AND EntityId=@id",
                ("@id", proposed.Id.ToString("D"))));
        }
    }

    private static async Task BindingSqlDurable(Run run, Guid approved, Guid proposed)
    {
        Assert.Equal(2L, await run.ScalarAsync<long>("SELECT Version FROM finance.CreditAccounts WHERE Id=@id", ("@id", approved)));
        Assert.Equal(1L, await run.ScalarAsync<long>("SELECT Version FROM finance.CreditAccounts WHERE Id=@id", ("@id", proposed)));
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT Status FROM finance.CreditAccounts WHERE Id=@id", ("@id", approved)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT Status FROM finance.CreditAccounts WHERE Id=@id", ("@id", proposed)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CreditAccountCommands WHERE CommandName=@cmd",
            ("@cmd", FinanceCreditAccountService.ApproveCommand)));
        Assert.Equal(3, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE CompanyId=@c AND EntityType=N'Finance.CreditAccount'",
            ("@c", CompanyA)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CreditMovements"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.MoneyEvents"));
    }

    private static async Task<CreditAccountView> BindingSqlPropose(Run run, string reference, Guid instrument)
    {
        var input = GroupFieldsSqlRequest(CreditAccountGroup.InstrumentAndFactoring);
        var profile = input.Profile!;
        input = input with { ContractReference = reference, Profile = profile with
        { InstrumentAndFactoring = profile.InstrumentAndFactoring! with { Kind = CreditInstrumentKindV1.ChequeCollateral, InstrumentIds = [instrument] } } };
        await using var maker = run.Open(CompanyA, Maker);
        var answer = await maker.Credits.ProposeAsync(maker.Context, Key(reference + "-propose"), input, default);
        Assert.Equal(CommandOutcome.Succeeded, answer.Outcome); return answer.Resource!;
    }

    private static async Task<Guid> BindingSqlInstrument(Run run)
    {
        await using var scope = new InstrumentBindingScope(run);
        var id = Guid.NewGuid(); var date = new DateOnly(2026, 11, 15); var now = DateTimeOffset.UtcNow;
        // Controlled retained portfolio fact. This does not claim the Organization/portfolio receipt user journey.
        scope.Db.CustomerInstruments.Add(new CustomerInstrumentRow
        {
            CompanyId = CompanyA, Id = id, Version = 1, Kind = 1, Status = 1, PartyId = Guid.NewGuid(),
            CompanyAccountId = Guid.NewGuid(), CurrencyId = Currency, SerialNumber = id.ToString("N"),
            Drawer = "SENTETIK drawer", BankName = Lender, DueOn = date.AddMonths(1), ReceivedOn = date,
            StatusChangedOn = date, AmountText = "1000.00", ProfileId = Guid.NewGuid().ToString("D"), ProfileVersion = "1",
            ReceivedBy = Maker, ReceivedAtUtc = now, UpdatedBy = Maker, UpdatedAtUtc = now
        });
        await scope.Db.SaveChangesAsync(); return id;
    }

    private sealed class InstrumentBindingScope : IAsyncDisposable
    {
        private readonly IServiceScope auditScope;
        public FinanceDbContext Db { get; }
        public IAuditTransactionWriterV1 Writer { get; }
        public InstrumentBindingPermission Permission { get; } = new();
        public InstrumentBindingSave Saves { get; } = new();
        private FinanceCreditAccountService Service { get; }
        private FinanceContext Context { get; }
        public InstrumentBindingScope(Run run, IInterceptor? reads = null)
        {
            var company = new CompanyContext(); company.Set(CompanyA);
            auditScope = run.Factory.Services.CreateScope();
            auditScope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
            var collector = auditScope.ServiceProvider.GetRequiredService<AuditEventCollector>();
            Writer = auditScope.ServiceProvider.GetRequiredService<IAuditTransactionWriterV1>();
            var options = new DbContextOptionsBuilder<FinanceDbContext>().UseSqlServer(run.Factory.DatabaseConnectionString,
                sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", FinanceDbContext.Schema))
                .AddInterceptors(new AuditSaveChangesInterceptor(collector, company), Saves);
            if (reads is not null) options.AddInterceptors(reads);
            Db = new(options.Options, company);
            Service = new(Db, company, new FixedCurrentUser(Checker, CompanyA), Permission, new SyntheticCandidates(), collector,
                new(new(ErpPermissions.FinanceCreditsPropose, ["SENTETIK"], "Web"), new(ErpPermissions.FinanceCreditsApprove, ["SENTETIK"], "Web")),
                TimeProvider.System, new SyntheticCreditSources(CompanyA), new SyntheticCreditSources(CompanyA), Writer);
            Context = new(CompanyA, Checker, "binding-" + Guid.NewGuid().ToString("N"), null);
        }
        public Task<CreditAccountCommandResult> Approve(Guid id, CommandMetadata key, CancellationToken token = default) =>
            Service.ApproveAsync(Context, key, new(id, "1"), token);
        public void AssertClean()
        { Assert.False(Db.ChangeTracker.HasChanges()); Assert.False(Writer.HasPendingDrafts); Assert.Null(Db.Database.CurrentTransaction); }
        public async ValueTask DisposeAsync() { try { await Db.DisposeAsync(); } finally { auditScope.Dispose(); } }
    }

    private sealed class InstrumentBindingPermission : IFinancePermissionPort
    {
        public bool Allowed = true;
        public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, Guid? sourceId, CancellationToken token) =>
            Task.FromResult(Allowed ? PermissionDecision.Allowed : PermissionDecision.Denied);
    }
    private sealed class InstrumentBindingSave : SaveChangesInterceptor
    {
        public int Attempts;
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData data, InterceptionResult<int> result, CancellationToken token = default)
        { Attempts++; return ValueTask.FromResult(result); }
    }
    private static bool IsInstrumentBindingRange(DbCommand command) =>
        command.CommandText.Contains("[SourceProfileJson]", StringComparison.Ordinal)
        && command.CommandText.Contains("[CreditAccounts]", StringComparison.Ordinal)
        && command.CommandText.Contains("ORDER BY", StringComparison.Ordinal)
        && !command.CommandText.Contains("[ContractReference]", StringComparison.Ordinal);

    private sealed class InstrumentBindingRead : DbCommandInterceptor
    {
        public int Reads; public Action? After;
        public override ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command, CommandExecutedEventData data, DbDataReader result, CancellationToken token = default)
        { if (IsInstrumentBindingRange(command)) { Reads++; After?.Invoke(); } return ValueTask.FromResult(result); }
    }
    private sealed class InstrumentBindingBarrier : DbCommandInterceptor
    {
        private readonly TaskCompletionSource<bool> bothRead = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int reads;
        public int Reads => Volatile.Read(ref reads);
        public override async ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command, CommandExecutedEventData data, DbDataReader result, CancellationToken token = default)
        {
            if (IsInstrumentBindingRange(command))
            {
                if (Interlocked.Increment(ref reads) == 2) bothRead.TrySetResult(true);
                await bothRead.Task.WaitAsync(TimeSpan.FromSeconds(20), token);
            }
            return result;
        }
    }
}
