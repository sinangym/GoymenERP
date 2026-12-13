using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// YOL-D118 (SINAN-CEVAP #1189 7657376509, item 4) against a REAL SQL Server: the bank account's short code. It is given at
/// propose, stored normalised, unique per company over every account (the service refuses a taken code and the filtered unique
/// index refuses one that slips past it), and the migration's Down refuses while any account carries a code. SINAN-CEVAP #1189
/// 7660186861 item 3 ("Tek adımda"): an existing account's code is given or changed in one step under the propose name, audited
/// with the old and new code. SENTETIK data only.
/// </summary>
public sealed partial class FinanceBankAccountSqlServerRelationalAcceptanceTests
{
    private const int CodeDownGuardNumber = 52577;

    [SqlServerFact]
    public async Task A_bank_account_code_is_stored_normalised_and_unique_per_company_in_the_service_and_the_index()
    {
        await using var run = await Run.StartAsync();

        BankAccountView coded;
        await using (var a = run.Open(CompanyA, Proposer))
        {
            var proposed = await a.Accounts.ProposeAsync(a.Context, Key("p-code-1"),
                new BankAccountProposeRequest("SENTETIK hesap kodlu", Currency, "SENTETIK Banka", "SENTETIK tür", false,
                    Code: "  snt-bnk-01 "), CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, proposed.Outcome);
            coded = proposed.Resource!;

            // Another account of the same company cannot take the same code, in another letter case either.
            var taken = await a.Accounts.ProposeAsync(a.Context, Key("p-code-2"),
                new BankAccountProposeRequest("SENTETIK hesap ikinci", Currency, "SENTETIK Banka", "SENTETIK tür", false,
                    Code: "SNT-BNK-01"), CancellationToken.None);
            Assert.Equal(CommandOutcome.ValidationFailed, taken.Outcome);
            Assert.Equal(("code", "bank_account_code_taken"), (Assert.Single(taken.Issues).Field, taken.Issues[0].Code));

            // An account without a code is still definable, and any number of them may coexist.
            foreach (var key in new[] { "p-code-3", "p-code-4" })
                Assert.Equal(CommandOutcome.Succeeded, (await a.Accounts.ProposeAsync(a.Context, Key(key),
                    new BankAccountProposeRequest($"SENTETIK hesap {key}", Currency, "SENTETIK Banka", "SENTETIK tür", false),
                    CancellationToken.None)).Outcome);

            // The master card shows the stored (normalised) code.
            var page = await a.Accounts.ListMasterAsync(a.Context, CancellationToken.None);
            Assert.Equal("SNT-BNK-01", Assert.Single(page.Resource!.Items, item => item.Account.Id == coded.Id).Card.Code);
            Assert.Equal(2, page.Resource.Items.Count(item => item.Card.Code is null));
        }

        // Another company may use the same code.
        await using (var b = run.Open(CompanyB, Proposer))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await b.Accounts.ProposeAsync(b.Context, Key("p-code-b"),
                new BankAccountProposeRequest("SENTETIK B hesap", Currency, "SENTETIK Banka", "SENTETIK tür", false, Code: "SNT-BNK-01"),
                CancellationToken.None)).Outcome);
        }

        Assert.Equal("SNT-BNK-01", await run.ScalarAsync<string>("SELECT Code FROM finance.BankAccounts WHERE Id = @id", ("@id", coded.Id)));
        // The index itself refuses a duplicate that a racing writer would slip past the service's read.
        var duplicate = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "UPDATE finance.BankAccounts SET Code = 'SNT-BNK-01' WHERE CompanyId = @company AND Id <> @id AND Code IS NULL",
            ("@company", CompanyA), ("@id", coded.Id)));
        Assert.Contains(duplicate.Number, new[] { 2601, 2627 });
        // The check refuses an empty or untrimmed stored code.
        foreach (var bad in new[] { "", " SNT", "SNT " })
        {
            var check = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
                "UPDATE finance.BankAccounts SET Code = @code WHERE Id = @id", ("@code", bad), ("@id", coded.Id)));
            Assert.Contains("CK_BankAccounts_Code", check.Message, StringComparison.Ordinal);
        }

        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType = N'finance.bank-account.proposed.v1' AND AfterJson LIKE N'%\"code\":\"SNT-BNK-01\"%' AND CompanyId = @company",
            ("@company", CompanyA)));
    }

    [SqlServerFact]
    public async Task The_bank_account_code_migrations_Down_passes_without_a_code_and_refuses_while_an_account_carries_one()
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddBankAccountCode().DownOperations[0]).Sql;

        BankAccountView coded;
        await using (var a = run.Open(CompanyA, Proposer))
        {
            // An account without a code is harmless: the guard passes.
            Assert.Equal(CommandOutcome.Succeeded, (await a.Accounts.ProposeAsync(a.Context, Key("p-down-1"),
                new BankAccountProposeRequest("SENTETIK kodsuz", Currency, "SENTETIK Banka", "SENTETIK tür", false),
                CancellationToken.None)).Outcome);
            await run.ExecuteAsync(guard);

            coded = (await a.Accounts.ProposeAsync(a.Context, Key("p-down-2"),
                new BankAccountProposeRequest("SENTETIK kodlu", Currency, "SENTETIK Banka", "SENTETIK tür", false, Code: "SNT-DOWN-1"),
                CancellationToken.None)).Resource!;
        }

        var refused = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard));
        Assert.Equal(CodeDownGuardNumber, refused.Number);
        Assert.Equal("SNT-DOWN-1", await run.ScalarAsync<string>("SELECT Code FROM finance.BankAccounts WHERE Id = @id", ("@id", coded.Id)));
    }

    [SqlServerFact]
    public async Task A_code_is_given_to_a_codeless_account_and_changed_in_one_step_audited_and_replayed()
    {
        await using var run = await Run.StartAsync();

        BankAccountView proposed;
        BankAccountView other;
        await using (var a = run.Open(CompanyA, Proposer))
        {
            proposed = (await a.Accounts.ProposeAsync(a.Context, Key("sc-p-1"),
                new BankAccountProposeRequest("SENTETIK kodsuz", Currency, "SENTETIK Banka", "SENTETIK tür", false),
                CancellationToken.None)).Resource!;
            other = (await a.Accounts.ProposeAsync(a.Context, Key("sc-p-2"),
                new BankAccountProposeRequest("SENTETIK diğer", Currency, "SENTETIK Banka", "SENTETIK tür", false, Code: "SNT-OTHER"),
                CancellationToken.None)).Resource!;
        }

        // Approved first, so the code is given to an approved account that had none (the YOL-D118 legacy case).
        await using (var approver = run.Open(CompanyA, Approver))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await approver.Accounts.ApproveAsync(approver.Context, Key("sc-a-1"),
                new BankAccountApproveRequest(proposed.Id, "1"), CancellationToken.None)).Outcome);
        }

        await using (var a = run.Open(CompanyA, Proposer))
        {
            // One step by the proposer: no Ö4, no second person. Stored normalised; the version steps once.
            var given = await a.Accounts.SetCodeAsync(a.Context, Key("sc-1"),
                new BankAccountCodeSetRequest(proposed.Id, "2", " snt-bnk-01 "), CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, given.Outcome);
            Assert.False(given.IsReplay);
            Assert.Equal("3", given.Resource!.Version);
            Assert.True(given.Resource.IsActive);

            // The same key and payload replays the first answer with its correlation; nothing is written again.
            var replay = await a.Accounts.SetCodeAsync(a.Context, Key("sc-1"),
                new BankAccountCodeSetRequest(proposed.Id, "2", " snt-bnk-01 "), CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, replay.Outcome);
            Assert.True(replay.IsReplay);
            Assert.Equal(given.OriginalCorrelationId, replay.OriginalCorrelationId);
            Assert.Equal("3", replay.Resource!.Version);
            // The same key with another payload conflicts and discloses nothing.
            Assert.Equal(CommandOutcome.IdempotencyConflict, (await a.Accounts.SetCodeAsync(a.Context, Key("sc-1"),
                new BankAccountCodeSetRequest(proposed.Id, "2", "SNT-BNK-09"), CancellationToken.None)).Outcome);

            // The code already in force is not a change.
            var unchanged = await a.Accounts.SetCodeAsync(a.Context, Key("sc-2"),
                new BankAccountCodeSetRequest(proposed.Id, "3", "SNT-BNK-01"), CancellationToken.None);
            Assert.Equal(("code", "bank_account_code_unchanged"), (Assert.Single(unchanged.Issues).Field, unchanged.Issues[0].Code));

            // Another account's code is taken, in any letter case.
            var taken = await a.Accounts.SetCodeAsync(a.Context, Key("sc-3"),
                new BankAccountCodeSetRequest(proposed.Id, "3", "snt-other"), CancellationToken.None);
            Assert.Equal(CommandOutcome.ValidationFailed, taken.Outcome);
            Assert.Equal(("code", "bank_account_code_taken"), (Assert.Single(taken.Issues).Field, taken.Issues[0].Code));

            // A stale version is a recorded terminal refusal: the same key replays it and the code stays.
            var stale = await a.Accounts.SetCodeAsync(a.Context, Key("sc-4"),
                new BankAccountCodeSetRequest(proposed.Id, "2", "SNT-BNK-02"), CancellationToken.None);
            Assert.Equal(CommandOutcome.VersionConflict, stale.Outcome);
            Assert.Equal("version_conflict", Assert.Single(stale.Issues).Code);
            var staleReplay = await a.Accounts.SetCodeAsync(a.Context, Key("sc-4"),
                new BankAccountCodeSetRequest(proposed.Id, "2", "SNT-BNK-02"), CancellationToken.None);
            Assert.Equal(CommandOutcome.VersionConflict, staleReplay.Outcome);
            Assert.True(staleReplay.IsReplay);

            // Changed in one step on the current version; a proposed (unapproved) account takes a change too.
            Assert.Equal(CommandOutcome.Succeeded, (await a.Accounts.SetCodeAsync(a.Context, Key("sc-5"),
                new BankAccountCodeSetRequest(proposed.Id, "3", "SNT-BNK-02"), CancellationToken.None)).Outcome);
            var proposedChange = await a.Accounts.SetCodeAsync(a.Context, Key("sc-6"),
                new BankAccountCodeSetRequest(other.Id, "1", "SNT-BNK-01"), CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, proposedChange.Outcome);
            Assert.False(proposedChange.Resource!.IsActive);
        }

        Assert.Equal("SNT-BNK-02", await run.ScalarAsync<string>("SELECT Code FROM finance.BankAccounts WHERE Id = @id", ("@id", proposed.Id)));
        Assert.Equal(4L, await run.ScalarAsync<long>("SELECT Version FROM finance.BankAccounts WHERE Id = @id", ("@id", proposed.Id)));
        // Approval state and approver are untouched by a code change.
        Assert.Equal(Approver, await run.ScalarAsync<string>("SELECT ApprovedBy FROM finance.BankAccounts WHERE Id = @id", ("@id", proposed.Id)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT Status FROM finance.BankAccounts WHERE Id = @id", ("@id", other.Id)));
        // Two code changes on the approved account, each one audit event with the old and new code and the propose name.
        Assert.Equal(2, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType = N'finance.bank-account.code-set.v1' AND EntityId = @id",
            ("@id", proposed.Id.ToString("D"))));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType = N'finance.bank-account.code-set.v1' AND EntityId = @id "
            + "AND BeforeJson LIKE N'%\"code\":null%' AND AfterJson LIKE N'%\"code\":\"SNT-BNK-01\"%' AND EntityVersionBefore = 2 AND EntityVersionAfter = 3 "
            + "AND ActorId = @actor AND PermissionCode = N'finance.bank-account.propose'",
            ("@id", proposed.Id.ToString("D")), ("@actor", Proposer)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType = N'finance.bank-account.code-set.v1' AND EntityId = @id "
            + "AND BeforeJson LIKE N'%\"code\":\"SNT-BNK-01\"%' AND AfterJson LIKE N'%\"code\":\"SNT-BNK-02\"%'",
            ("@id", proposed.Id.ToString("D"))));
        // The replay, the conflicts and the 422 refusals wrote nothing; the stale refusal is one command record.
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.Commands WHERE CommandName = N'finance.bank-account.code.set' AND ResultJson LIKE N'%version_conflict%'"));
    }

    [SqlServerFact]
    public async Task Setting_a_code_is_company_isolated_and_two_racing_codes_leave_one()
    {
        await using var run = await Run.StartAsync();

        BankAccountView first;
        BankAccountView second;
        await using (var a = run.Open(CompanyA, Proposer))
        {
            first = (await a.Accounts.ProposeAsync(a.Context, Key("sr-p-1"),
                new BankAccountProposeRequest("SENTETIK yarış 1", Currency, "SENTETIK Banka", "SENTETIK tür", false),
                CancellationToken.None)).Resource!;
            second = (await a.Accounts.ProposeAsync(a.Context, Key("sr-p-2"),
                new BankAccountProposeRequest("SENTETIK yarış 2", Currency, "SENTETIK Banka", "SENTETIK tür", false),
                CancellationToken.None)).Resource!;
        }

        // Company B cannot reach company A's account (the tenant filter answers not found, recorded terminally),
        // and its own accounts may carry the same code.
        await using (var b = run.Open(CompanyB, Proposer))
        {
            var foreign = await b.Accounts.SetCodeAsync(b.Context, Key("sr-b-1"),
                new BankAccountCodeSetRequest(first.Id, "1", "SNT-RACE"), CancellationToken.None);
            Assert.Equal(CommandOutcome.ValidationFailed, foreign.Outcome);
            Assert.Equal(("accountId", "bank_account_not_found"), (Assert.Single(foreign.Issues).Field, foreign.Issues[0].Code));
            var own = (await b.Accounts.ProposeAsync(b.Context, Key("sr-b-p"),
                new BankAccountProposeRequest("SENTETIK B", Currency, "SENTETIK Banka", "SENTETIK tür", false), CancellationToken.None)).Resource!;
            Assert.Equal(CommandOutcome.Succeeded, (await b.Accounts.SetCodeAsync(b.Context, Key("sr-b-2"),
                new BankAccountCodeSetRequest(own.Id, "1", "SNT-RACE"), CancellationToken.None)).Outcome);
        }

        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.BankAccounts WHERE Id = @id AND Code IS NULL",
            ("@id", first.Id)));

        // Two accounts of company A take the same code at once: both pass the read, the filtered unique index lets one save.
        var barrier = new Barrier(2);
        async Task<BankAccountCommandResult> SetAsync(Guid id, string key, string code)
        {
            await using var scope = run.Open(CompanyA, Proposer, new BarrierInterceptor(barrier));
            return await scope.Accounts.SetCodeAsync(scope.Context, Key(key), new BankAccountCodeSetRequest(id, "1", code),
                CancellationToken.None);
        }

        var results = await Task.WhenAll(Task.Run(() => SetAsync(first.Id, "sr-1", "snt-race")),
            Task.Run(() => SetAsync(second.Id, "sr-2", "SNT-RACE")));
        Assert.Single(results, result => result.Outcome == CommandOutcome.Succeeded);
        var loser = Assert.Single(results, result => result.Outcome == CommandOutcome.VersionConflict);
        Assert.Equal(("request", "concurrent_change"), (Assert.Single(loser.Issues).Field, loser.Issues[0].Code));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.BankAccounts WHERE CompanyId = @company AND Code = 'SNT-RACE'", ("@company", CompanyA)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType = N'finance.bank-account.code-set.v1' AND CompanyId = @company",
            ("@company", CompanyA)));
    }
}
