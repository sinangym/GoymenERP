using System.Data.Common;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Finance.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class FinanceBankStatementSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Document_owner_refuses_disclosure_when_read_or_import_authority_changes_after_SQL_query_without_writes()
    {
        await using var run = await Run.StartAsync(); await run.SeedBankAccountAsync(); var importId = Guid.NewGuid();
        await using (var setup = run.Open())
            Assert.Equal(CommandOutcome.Succeeded, (await setup.ReserveAsync("SENTETIK-owner-query", importId)).Outcome);
        var before = await BankAuthoritySnapshot(run);
        foreach (var allowed in new[] { FinanceAction.ReadBankStatements, FinanceAction.ImportBankStatement })
        foreach (var loss in new[] { PermissionDecision.Denied, PermissionDecision.Unavailable })
        foreach (var id in new[] { importId, Guid.NewGuid() })
        {
            var permission = new DocumentOwnerPermission(allowed);
            var query = new DocumentOwnerAfterQuery(() => permission.Refusal = loss);
            await using var scope = run.Open(permission: permission, interceptor: query);
            Assert.Equal(loss == PermissionDecision.Unavailable ? ReadOutcome.Unavailable : ReadOutcome.Denied,
                await scope.Service.CheckDocumentOwnerAsync(scope.Context, id, default));
            Assert.True(query.Fired); Assert.Equal(2, permission.ChecksAfterRefusal);
            Assert.False(scope.Db.ChangeTracker.HasChanges()); Assert.Null(scope.Db.Database.CurrentTransaction);
            Assert.Equal(before, await BankAuthoritySnapshot(run));
        }
        // Both alternatives still independently allow the same owner lookup without revocation.
        foreach (var allowed in new[] { FinanceAction.ReadBankStatements, FinanceAction.ImportBankStatement })
        {
            await using var scope = run.Open(permission: new DocumentOwnerPermission(allowed));
            Assert.Equal(ReadOutcome.Found, await scope.Service.CheckDocumentOwnerAsync(scope.Context, importId, default));
        }
        Assert.Equal(before, await BankAuthoritySnapshot(run));
    }

    [SqlServerFact]
    public async Task All_four_bank_commands_roll_back_rows_keys_and_audit_when_authority_changes_after_SQL_save_then_allow_same_key_and_replay()
    {
        await using var run = await Run.StartAsync();
        await run.SeedBankAccountAsync();
        // Authority adapters are SENTETIK / NOT_ENV. The flush, rollback, reopen and durable audit are real SQL.
        foreach (var command in new[] { "reserve", "parse", "confirm", "reverse" })
        foreach (var loss in new[] { "permission", "actor", "company", "membership", "authentication" })
        {
            var importId = Guid.NewGuid();
            var receiptId = await run.SeedReceiptAsync("100.00", new DateOnly(2026, 11, 17));
            var matchId = Guid.NewGuid();
            var reversalId = Guid.NewGuid();
            var key = $"SENTETIK-post-save-{command}-{loss}";
            // Unique file identity/reference avoids account-level duplicate lines across cases.
            var content = File.Replace("V-1", importId.ToString("N"), StringComparison.Ordinal);
            Guid lineId = default;
            await using (var setup = run.Open())
            {
                if (command != "reserve")
                    Assert.Equal(CommandOutcome.Succeeded, (await setup.ReserveAsync(key + "-seed-reserve", importId)).Outcome);
                if (command is "confirm" or "reverse")
                {
                    Assert.Equal(CommandOutcome.Succeeded, (await setup.ParseAsync(key + "-seed-parse", importId, content)).Outcome);
                    lineId = await setup.Db.BankStatementLines.Where(x => x.ImportId == importId && x.Direction == 1)
                        .Select(x => x.Id).SingleAsync();
                }
                if (command == "reverse")
                    Assert.Equal(CommandOutcome.Succeeded, (await setup.Service.ConfirmMatchAsync(setup.Context,
                        new(key + "-seed-confirm"), importId,
                        new(matchId, lineId, FinanceBankStatementCandidateKindV1.Receipt, receiptId), default)).Outcome);
            }

            var action = command is "reserve" or "parse" ? FinanceAction.ImportBankStatement : FinanceAction.MatchBankStatement;
            var permission = new CommitAuthorityPermission(action);
            var user = new CommitAuthorityUser();
            var company = new CommitAuthorityCompany();
            var flush = new CommitAuthorityAfterSave(() =>
            {
                switch (loss)
                {
                    case "permission": permission.Allowed = false; break;
                    case "actor": user.ActorId = "SENTETIK-another-actor"; break;
                    case "company": company.Set(OtherCompany); break;
                    case "membership": user.Member = false; break;
                    case "authentication": user.Authenticated = false; break;
                }
            });
            var before = await BankAuthoritySnapshot(run);
            var commandsBefore = await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.BankStatementCommands");
            var auditsBefore = await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType LIKE N'finance.bank-statement-%'");
            await using (var refused = run.Open(currentUser: user, permission: permission, interceptor: flush, currentCompany: company))
            {
                var answer = await Send(refused);
                Assert.Equal((CommandOutcome.Unavailable, false), answer);
                Assert.True(flush.Saved);
                Assert.False(refused.Db.ChangeTracker.HasChanges());
                Assert.Null(refused.Db.Database.CurrentTransaction);
                if (loss == "permission")
                {
                    Assert.True(permission.ChecksAfterRevocation > 0);
                    // Revoking this command's permission does not revoke the other bank command family.
                    var other = action == FinanceAction.ImportBankStatement ? FinanceAction.MatchBankStatement : FinanceAction.ImportBankStatement;
                    Assert.Equal(PermissionDecision.Allowed, await permission.CheckAsync(refused.Context, other, null, default));
                }
            }
            Assert.Equal(before, await BankAuthoritySnapshot(run));

            await using (var retry = run.Open())
                Assert.Equal((CommandOutcome.Succeeded, false), await Send(retry));
            var committed = await BankAuthoritySnapshot(run);
            Assert.NotEqual(before, committed);
            Assert.Equal(commandsBefore + 1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.BankStatementCommands"));
            Assert.Equal(auditsBefore + 1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType LIKE N'finance.bank-statement-%'"));
            await using (var reopened = run.Open())
                Assert.Equal((CommandOutcome.Succeeded, true), await Send(reopened));
            Assert.Equal(committed, await BankAuthoritySnapshot(run));

            async Task<(CommandOutcome, bool)> Send(Scope scope)
            {
                if (command == "reserve")
                {
                    var result = await scope.ReserveAsync(key, importId);
                    if (result.Outcome == CommandOutcome.Unavailable) Assert.Null(result.Resource);
                    return (result.Outcome, result.Replayed);
                }
                if (command == "parse")
                {
                    var result = await scope.ParseAsync(key, importId, content);
                    if (result.Outcome == CommandOutcome.Unavailable) Assert.Null(result.Resource);
                    return (result.Outcome, result.Replayed);
                }
                var match = command == "confirm"
                    ? await scope.Service.ConfirmMatchAsync(scope.Context, new(key), importId,
                        new(matchId, lineId, FinanceBankStatementCandidateKindV1.Receipt, receiptId), default)
                    : await scope.Service.ReverseMatchAsync(scope.Context, new(key), matchId,
                        new("1", reversalId, "SENTETIK authority retry"), default);
                if (match.Outcome == CommandOutcome.Unavailable) Assert.Null(match.Resource);
                return (match.Outcome, match.Replayed);
            }
        }
    }

    private static Task<string> BankAuthoritySnapshot(Run run) => run.ScalarAsync<string>(
        "SELECT (SELECT (SELECT * FROM finance.BankStatementImports ORDER BY Id FOR JSON PATH, INCLUDE_NULL_VALUES) AS imports, "
        + "(SELECT * FROM finance.BankStatementLines ORDER BY Id FOR JSON PATH, INCLUDE_NULL_VALUES) AS lines, "
        + "(SELECT * FROM finance.BankStatementMatches ORDER BY Id FOR JSON PATH, INCLUDE_NULL_VALUES) AS matches, "
        + "(SELECT * FROM finance.BankStatementMatchReversals ORDER BY Id FOR JSON PATH, INCLUDE_NULL_VALUES) AS reversals, "
        + "(SELECT * FROM finance.BankStatementCommands ORDER BY KeyHash FOR JSON PATH, INCLUDE_NULL_VALUES) AS commands, "
        + "(SELECT * FROM finance.MoneyEvents ORDER BY Id FOR JSON PATH, INCLUDE_NULL_VALUES) AS money, "
        + "(SELECT * FROM finance.OutgoingMoneyEvents ORDER BY Id FOR JSON PATH, INCLUDE_NULL_VALUES) AS outgoing, "
        + "(SELECT * FROM finance.CashTransfers ORDER BY Id FOR JSON PATH, INCLUDE_NULL_VALUES) AS transfers, "
        + "(SELECT * FROM audit.AuditEvents ORDER BY Id FOR JSON PATH, INCLUDE_NULL_VALUES) AS audit "
        + "FOR JSON PATH, WITHOUT_ARRAY_WRAPPER)");

    private sealed class DocumentOwnerPermission(FinanceAction allowed) : IFinancePermissionPort
    {
        public PermissionDecision? Refusal; public int ChecksAfterRefusal;
        public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, Guid? id, CancellationToken token)
        {
            if (Refusal is { } refusal) { ChecksAfterRefusal++; return Task.FromResult(refusal); }
            return Task.FromResult(action == allowed ? PermissionDecision.Allowed : PermissionDecision.Denied);
        }
    }

    private sealed class DocumentOwnerAfterQuery(Action revoke) : DbCommandInterceptor
    {
        public bool Fired;
        public override ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command, CommandExecutedEventData eventData,
            DbDataReader result, CancellationToken cancellationToken = default)
        {
            if (!Fired && command.CommandText.Contains("[finance].[BankStatementImports]", StringComparison.Ordinal))
            { Fired = true; revoke(); }
            return ValueTask.FromResult(result);
        }
    }

    private sealed class CommitAuthorityAfterSave(Action revoke) : SaveChangesInterceptor
    {
        public bool Saved { get; private set; }
        public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result,
            CancellationToken cancellationToken = default)
        {
            var db = Assert.IsType<GoymenERP.Modules.Finance.Infrastructure.Persistence.FinanceDbContext>(eventData.Context);
            Assert.NotNull(db.Database.CurrentTransaction);
            Assert.True(result > 0);
            Saved = true;
            revoke();
            return ValueTask.FromResult(result);
        }
    }

    private sealed class CommitAuthorityCompany : ICompanyContext
    {
        public bool IsResolved => CompanyId != Guid.Empty;
        public Guid CompanyId { get; private set; }
        public void Set(Guid value) => CompanyId = value;
    }

    private sealed class CommitAuthorityUser : ICurrentUser
    {
        public string ActorId = Actor;
        public bool Member = true, Authenticated = true;
        public bool IsAuthenticated => Authenticated;
        public string UserId => ActorId;
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { Company };
        public bool CanAccessCompany(Guid value) => Member && AllowedCompanyIds.Contains(value);
    }

    private sealed class CommitAuthorityPermission(FinanceAction protectedAction) : IFinancePermissionPort
    {
        public bool Allowed = true;
        public int ChecksAfterRevocation;
        public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, Guid? id, CancellationToken token)
        {
            if (action != protectedAction || Allowed) return Task.FromResult(PermissionDecision.Allowed);
            ChecksAfterRevocation++;
            return Task.FromResult(PermissionDecision.Denied);
        }
    }
}
