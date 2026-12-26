using System.Data.Common;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// YOL-D259 on real SQL: receiving a cheque opens no transaction of its own, so FinanceDbContext gives the save its short
/// cut-off transaction. The cheque, its step, its outbox event, its command record and its audit are that one transaction: a
/// real deadlock (1205) or a failed commit leaves none of them, and the second attempt with the same key stores each once.
/// SENTETIK data only.
/// </summary>
public sealed partial class FinanceCustomerInstrumentSqlServerRelationalAcceptanceTests
{
    private const string OneOfEach = "1|1|1|1|1";
    private const string NoneOfAny = "0|0|0|0|0";

    [SqlServerFact]
    public async Task A_save_in_its_own_cutoff_transaction_keeps_its_outbox_event_with_it_and_a_1205_or_failed_commit_never_makes_two()
    {
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        await run.SeedApprovedBankAccountAsync(owners);

        // The host registers no retrying strategy: nothing repeats a command by itself after a transient failure.
        await using (var scope = run.Factory.Services.CreateAsyncScope())
        {
            ((CompanyContext)scope.ServiceProvider.GetRequiredService<ICompanyContext>()).Set(CompanyA);
            Assert.False(scope.ServiceProvider.GetRequiredService<FinanceDbContext>().Database.CreateExecutionStrategy().RetriesOnFailure);
        }

        await using var guardServices = GuardServices(CompanyA);
        foreach (var phase in new[] { "deadlock-1205", "commit-fails" })
        {
            var serial = $"SENTETIK-own-tx-{phase}";
            var key = Key($"own-tx-{phase}");
            var request = Receive(owners) with { SerialNumber = serial };
            await using var fault = new OwnTransactionFault(run, owners.Bank, phase);
            await using (var first = run.Instruments(CompanyA, owners, correlation: serial, probe: fault,
                             guard: new FinanceOpeningCutoffGuard(guardServices)))
            {
                Func<Task<CustomerInstrumentCommandResult>> receive = () =>
                    first.Service.ReceiveAsync(first.Context, key, request, CancellationToken.None);
                // A deadlock victim is answered as unavailable and may be sent again; any other commit fault still surfaces.
                if (phase == "deadlock-1205") Assert.Equal(CommandOutcome.Unavailable, (await receive()).Outcome);
                else await Assert.ThrowsAnyAsync<Exception>(receive);
                // Inside the transaction, before the failure, the event was already there next to its cheque.
                Assert.Equal(1, fault.EventsInTransaction);
                Assert.Null(first.Database.Database.CurrentTransaction);
                // Nothing of the failed save is tracked as stored.
                Assert.DoesNotContain(first.Database.ChangeTracker.Entries(), entry =>
                    entry.Entity is CustomerInstrumentRow or CustomerInstrumentMovementRow or FinanceOutboxRow or FinanceCommandRow
                    && entry.State == EntityState.Unchanged);
            }

            Assert.Equal(NoneOfAny, await StoredAsync(run, serial));

            foreach (var replay in new[] { false, true })
            {
                await using var again = run.Instruments(CompanyA, owners, correlation: serial,
                    guard: new FinanceOpeningCutoffGuard(guardServices));
                var result = await again.Service.ReceiveAsync(again.Context, key, request, CancellationToken.None);
                Assert.Equal((CommandOutcome.Succeeded, replay), (result.Outcome, result.IsReplay));
                Assert.Equal(OneOfEach, await StoredAsync(run, serial));
            }
        }
    }

    private static ServiceProvider GuardServices(Guid company)
    {
        var context = new CompanyContext();
        context.Set(company);
        return new ServiceCollection().AddSingleton<ICompanyContext>(context)
            .AddSingleton(SyntheticFinanceOpeningCutoffDate.Default).BuildServiceProvider();
    }

    /// <summary>cheque | step | outbox event | command record | audit, all of the one receive command.</summary>
    private static Task<string> StoredAsync(Run run, string serial) => run.ScalarAsync<string>("""
        SELECT CONCAT(
            (SELECT COUNT(*) FROM finance.CustomerInstruments WHERE SerialNumber = @s), '|',
            (SELECT COUNT(*) FROM finance.CustomerInstrumentMovements m
                JOIN finance.CustomerInstruments i ON i.Id = m.InstrumentId WHERE i.SerialNumber = @s), '|',
            (SELECT COUNT(*) FROM finance.OutboxMessages WHERE CorrelationId = @s), '|',
            (SELECT COUNT(*) FROM finance.Commands WHERE CorrelationId = @s), '|',
            (SELECT COUNT(*) FROM audit.AuditEvents WHERE CorrelationId = @s))
        """, ("@s", serial));

    /// <summary>
    /// Fails the save's own transaction once its rows are written: as the victim of a real deadlock with a rival session that
    /// waits for the new rows while it holds the bank account row, or when it commits.
    /// </summary>
    private sealed class OwnTransactionFault(Run run, Guid bank, string phase) : SaveChangesInterceptor, IDbTransactionInterceptor, IAsyncDisposable
    {
        private SqlConnection? rival;
        private Task? rivalWait;

        private string TouchBank => $"UPDATE finance.BankAccounts SET DisplayName = DisplayName WHERE Id = '{bank:D}';";

        public int EventsInTransaction { get; private set; } = -1;

        public override async ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result,
            CancellationToken cancellationToken = default)
        {
            var transaction = (SqlTransaction)eventData.Context!.Database.CurrentTransaction!.GetDbTransaction();
            EventsInTransaction = (int)(await Command(transaction.Connection, transaction,
                $"SELECT COUNT(*) FROM finance.OutboxMessages WHERE CorrelationId = 'SENTETIK-own-tx-{phase}'").ExecuteScalarAsync(cancellationToken))!;
            if (phase != "deadlock-1205") return result;
            rival = new SqlConnection(run.Factory.DatabaseConnectionString);
            await rival.OpenAsync(cancellationToken);
            await Command(rival, null, "SET DEADLOCK_PRIORITY HIGH; BEGIN TRANSACTION; " + TouchBank)
                .ExecuteNonQueryAsync(cancellationToken);
            rivalWait = Command(rival, null, "SELECT COUNT(*) FROM finance.CustomerInstruments WITH (READCOMMITTEDLOCK, TABLOCK);")
                .ExecuteScalarAsync(CancellationToken.None);
            // Raises 1205 on this session: the rival's priority is higher.
            await Command(transaction.Connection, transaction, TouchBank)
                .ExecuteNonQueryAsync(cancellationToken);
            return result;
        }

        public ValueTask<InterceptionResult> TransactionCommittingAsync(DbTransaction transaction, TransactionEventData eventData,
            InterceptionResult result, CancellationToken cancellationToken = default) =>
            phase == "commit-fails" ? throw new InvalidOperationException("SENTETIK commit fault") : ValueTask.FromResult(result);

        // No parameters: a parameterized batch (sp_executesql) may not leave the rival's transaction open.
        private static SqlCommand Command(SqlConnection connection, SqlTransaction? transaction, string sql) =>
            new(sql, connection, transaction);

        public async ValueTask DisposeAsync()
        {
            if (rival is null) return;
            if (rivalWait is not null) await rivalWait;
            await Command(rival, null, "IF @@TRANCOUNT > 0 ROLLBACK;").ExecuteNonQueryAsync();
            await rival.DisposeAsync();
        }
    }
}
