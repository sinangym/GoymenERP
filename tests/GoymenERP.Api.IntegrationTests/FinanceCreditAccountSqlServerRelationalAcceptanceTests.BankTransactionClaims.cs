using System.Data;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class FinanceCreditAccountSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Claim_migration_down_first_guard_refuses_retained_identity_without_changing_schema_or_records()
    {
        await using var run = await Run.StartAsync(); await NonCashActualSetup(run);
        await using var scope = run.OpenMovement(Checker);
        var before = await scope.Database.BankTransactionClaims.AsNoTracking().ToArrayAsync();
        Assert.NotEmpty(before);
        var down = new AddVerifiedBankTransactionClaims().DownOperations;
        var guard = Assert.IsType<SqlOperation>(down[0]).Sql;
        Assert.Contains("UPDLOCK, HOLDLOCK", guard);
        var failure = await Assert.ThrowsAsync<SqlException>(() => scope.Database.Database.ExecuteSqlRawAsync(guard));
        Assert.Equal(52363, failure.Number);
        var after = await scope.Database.BankTransactionClaims.AsNoTracking().ToArrayAsync();
        Assert.Equal(before.Select(x => (x.CompanyId, x.BankAccountId, x.IdentityHash, x.SourceId, x.EvidenceId, x.EvidenceVersion))
            .OrderBy(x => x.SourceId), after.Select(x => (x.CompanyId, x.BankAccountId, x.IdentityHash, x.SourceId, x.EvidenceId, x.EvidenceVersion))
            .OrderBy(x => x.SourceId));
        Assert.True(await scope.Database.CreditMovements.AnyAsync(x => x.Status == 2));
    }

    [SqlServerFact]
    public async Task Different_channels_cannot_commit_the_same_verified_bank_identity_concurrently()
    {
        await using var run = await Run.StartAsync(); var (_, bank) = await NonCashActualSetup(run);
        var identity = $"SENTETIK-bank-race-{Guid.NewGuid():N}";
        var ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously); var arrived = 0;
        var owners = new[] { Guid.NewGuid(), Guid.NewGuid() };
        var results = await Task.WhenAll(Attempt(0, FinanceBankSourceV1.CreditMovement), Attempt(1, FinanceBankSourceV1.ExpensePayment));
        Assert.Equal(1, results.Count(x => x));
        await using var final = run.OpenMovement(Checker);
        Assert.Single(await final.Database.BankTransactionClaims.Where(x => owners.Contains(x.SourceId)).ToArrayAsync());

        async Task<bool> Attempt(int index, FinanceBankSourceV1 kind)
        {
            await using var scope = run.OpenMovement(Checker);
            await using var tx = await scope.Database.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            var facts = new FinanceBankTransactionRequestV1(CompanyA, bank, Currency, "12.50", new(2026, 11, 28),
                FinanceBankDirectionV1.Outgoing, kind, owners[index]);
            var proof = new FinanceVerifiedBankTransactionV1(facts, identity, Guid.NewGuid(), "1");
            Assert.Equal(FinanceBankClaimOutcomeV1.Staged, await FinanceBankTransactionClaimV1.StageAsync(scope.Database, facts, proof, default));
            if (Interlocked.Increment(ref arrived) == 2) ready.TrySetResult(true);
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(20));
            try { await scope.Database.SaveChangesAsync(); await tx.CommitAsync(); return true; }
            catch (Exception error) when (error is SqlException { Number: 1205 or 2601 or 2627 }
                || error is DbUpdateException { InnerException: SqlException { Number: 1205 or 2601 or 2627 } }
                // EF's non-retrying execution strategy wraps the deadlock victim's save failure.
                || error is InvalidOperationException { InnerException: DbUpdateException { InnerException: SqlException { Number: 1205 } } })
            {
                // A deadlock victim has already lost its transaction; disposing the isolated context is sufficient.
                return false;
            }
        }
    }

    [SqlServerFact]
    public async Task Shared_bank_identity_claim_rolls_back_with_native_transaction_then_rejects_other_channel_and_sql_duplicate()
    {
        await using var run = await Run.StartAsync(); var (_, bank) = await NonCashActualSetup(run);
        var identity = $"SENTETIK-bank-claim-{Guid.NewGuid():N}";
        var facts = new FinanceBankTransactionRequestV1(CompanyA, bank, Currency, "12.50", new(2026, 11, 28),
            FinanceBankDirectionV1.Outgoing, FinanceBankSourceV1.CreditMovement, Guid.NewGuid());
        var proof = new FinanceVerifiedBankTransactionV1(facts, identity, Guid.NewGuid(), "1");
        await using (var scope = run.OpenMovement(Checker))
        {
            Assert.Equal(FinanceBankClaimOutcomeV1.Unavailable,
                await FinanceBankTransactionClaimV1.StageAsync(scope.Database, facts, proof, default));
            await using var tx = await scope.Database.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            Assert.Equal(FinanceBankClaimOutcomeV1.Staged, await FinanceBankTransactionClaimV1.StageAsync(scope.Database, facts, proof, default));
            await scope.Database.SaveChangesAsync();
            await tx.RollbackAsync();
        }
        await using (var scope = run.OpenMovement(Checker))
        {
            Assert.Empty(await scope.Database.BankTransactionClaims.Where(x => x.SourceId == facts.SourceId).ToArrayAsync());
            await using var tx = await scope.Database.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            Assert.Equal(FinanceBankClaimOutcomeV1.Staged, await FinanceBankTransactionClaimV1.StageAsync(scope.Database, facts, proof, default));
            await scope.Database.SaveChangesAsync(); await tx.CommitAsync();
        }
        await using (var scope = run.OpenMovement(Checker))
        {
            await using var tx = await scope.Database.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            var expense = facts with { SourceKind = FinanceBankSourceV1.ExpensePayment, SourceId = Guid.NewGuid() };
            Assert.Equal(FinanceBankClaimOutcomeV1.AlreadyClaimed,
                await FinanceBankTransactionClaimV1.StageAsync(scope.Database, expense, proof with { Facts = expense }, default));
            var original = await scope.Database.BankTransactionClaims.AsNoTracking().SingleAsync(x => x.SourceId == facts.SourceId);
            scope.Database.BankTransactionClaims.Add(new FinanceBankTransactionClaimRow
            {
                CompanyId = CompanyA, BankAccountId = bank, IdentityHash = original.IdentityHash,
                SourceKind = (int)FinanceBankSourceV1.ManualPayment, SourceId = Guid.NewGuid(), CurrencyId = Currency,
                AmountText = facts.Amount, TransactionOn = facts.TransactionOn, Direction = (int)facts.Direction,
                EvidenceId = proof.EvidenceId, EvidenceVersion = "1"
            });
            var failure = await Assert.ThrowsAsync<DbUpdateException>(() => scope.Database.SaveChangesAsync());
            Assert.True(failure.InnerException is SqlException { Number: 2601 or 2627 });
            await tx.RollbackAsync();
        }
        await using var final = run.OpenMovement(Checker);
        Assert.Single(await final.Database.BankTransactionClaims.Where(x => x.SourceId == facts.SourceId).ToArrayAsync());
        Assert.Single(await final.Database.CreditMovements.ToArrayAsync());
        Assert.Empty(await final.Database.MoneyEvents.ToArrayAsync());
        Assert.Empty(await final.Database.OutgoingMoneyEvents.ToArrayAsync());
    }
}
