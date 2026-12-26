using System.Data;
using System.Net;
using System.Text.Json;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Finance.Contracts;
using Microsoft.Data.SqlClient;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// Q-19 küçük paket (a) parça 3 (YOL-D259) against a REAL SQL Server and the real host: the approval
/// that puts an opening cutoff date in force holds <c>finance.opening-cutoff:{companyId}</c> Exclusive until its transaction
/// ends. Finance's dated writes take the same resource Shared in their own transaction (Finance writes that path); until
/// Finance's real write is on this branch the Shared side is played here by a direct <c>sp_getapplock</c> on another
/// connection, to be replaced by Finance's real path. No sleep decides an order: SQL Server's own blocking report does.
/// Every date and grant is SENTETIK.
/// </summary>
public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task The_cutoff_approval_holds_the_finance_cutoff_lock_exclusive_until_it_commits_and_leaves_other_companies_free()
    {
        var finance = new CutoffDependence();
        await using var run = await OpeningRunAsync(cutoff: false, services: finance.Register);
        using (var proposed = await ProposeCutoffAsync(run, Preparer, OpeningDate, 0, Key("cutoff-lock-propose")))
        {
            Assert.True(proposed.StatusCode == HttpStatusCode.OK, await proposed.Content.ReadAsStringAsync());
        }

        // Another connection holds an update lock on the definition row: the approval's earlier reads pass (S is compatible
        // with U); it takes the applock first in its transaction and then waits only when it writes the row (X).
        await using var rowHolder = new SqlConnection(run.Factory.DatabaseConnectionString);
        await rowHolder.OpenAsync();
        await using var rowTransaction = (SqlTransaction)await rowHolder.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        await using (var hold = new SqlCommand(
                         "SELECT COUNT(*) FROM accounting.OpeningCutoffDates WITH (UPDLOCK, HOLDLOCK) WHERE CompanyId = @c",
                         rowHolder, rowTransaction))
        {
            hold.Parameters.AddWithValue("@c", CompanyA);
            Assert.Equal(1, (int)(await hold.ExecuteScalarAsync())!);
        }

        var approval = Task.Run(async () =>
        {
            using var response = await ApproveCutoffAsync(run, Checker, 1, Key("cutoff-lock-approve"));
            return (response.StatusCode, await response.Content.ReadAsStringAsync());
        });
        Assert.True(await BlockedRequestAsync(run, approval), "The approval was never seen waiting with the lock taken.");

        // While the approval holds it Exclusive a Finance-side Shared request on the same company times out ...
        Assert.Equal(-1, await SharedCutoffLockAsync(run, CompanyA, timeoutMilliseconds: 500, commit: true));
        // ... and another company's resource is free.
        Assert.Equal(0, await SharedCutoffLockAsync(run, CompanyB, timeoutMilliseconds: 0, commit: true));

        await rowTransaction.RollbackAsync();
        var (status, body) = await approval;
        Assert.True(status == HttpStatusCode.OK, body);

        // Committed: the lock is released with the transaction and the Finance side gets it at once.
        Assert.Equal(0, await SharedCutoffLockAsync(run, CompanyA, timeoutMilliseconds: 0, commit: true));
        Assert.Equal(("Approved", 2L), (await run.ScalarAsync<string>(
                "SELECT Status FROM accounting.OpeningCutoffDates WHERE CompanyId = @c", ("@c", CompanyA)),
            await run.ScalarAsync<long>("SELECT Version FROM accounting.OpeningCutoffDates WHERE CompanyId = @c", ("@c", CompanyA))));
    }

    [SqlServerFact]
    public async Task An_open_finance_write_holding_the_cutoff_lock_shared_stops_the_approval_with_a_503_and_the_cutoff_stays_inactive()
    {
        var finance = new CutoffDependence();
        await using var run = await OpeningRunAsync(cutoff: false, services: finance.Register);
        using (var proposed = await ProposeCutoffAsync(run, Preparer, OpeningDate, 0, Key("cutoff-shared-propose")))
        {
            Assert.True(proposed.StatusCode == HttpStatusCode.OK, await proposed.Content.ReadAsStringAsync());
        }

        // A Finance write's transaction holds the resource Shared and does not end within the approval's lock timeout.
        await using var writer = new SqlConnection(run.Factory.DatabaseConnectionString);
        await writer.OpenAsync();
        await using var writeTransaction = (SqlTransaction)await writer.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        Assert.Equal(0, await GetSharedCutoffLockAsync(writer, writeTransaction, CompanyA, 0));

        var key = Key("cutoff-shared-approve");
        using (var refused = await ApproveCutoffAsync(run, Checker, 1, key))
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, refused.StatusCode);
        }

        // Nothing was written: the definition is still only proposed, at the same version, and no command was recorded.
        Assert.Equal(("Proposed", 1L, 0), (await run.ScalarAsync<string>(
                "SELECT Status FROM accounting.OpeningCutoffDates WHERE CompanyId = @c", ("@c", CompanyA)),
            await run.ScalarAsync<long>("SELECT Version FROM accounting.OpeningCutoffDates WHERE CompanyId = @c", ("@c", CompanyA)),
            await run.ScalarAsync<int>(
                "SELECT COUNT(*) FROM accounting.Commands WHERE CompanyId = @c AND CommandName = N'accounting.opening-cutoff.approve.v1'",
                ("@c", CompanyA))));

        // The write ends; the same key approves.
        await writeTransaction.CommitAsync();
        using (var approved = await ApproveCutoffAsync(run, Checker, 1, key))
        {
            Assert.True(approved.StatusCode == HttpStatusCode.OK, await approved.Content.ReadAsStringAsync());
        }
    }

    [SqlServerFact]
    public async Task A_dependent_invoice_finance_commits_while_the_change_approval_waits_for_the_cutoff_lock_stops_it_with_a_409_and_records_nothing()
    {
        // P2-1: Finance's answer read before the lock is 0; a Finance write holding the lock Shared then
        // commits a dependent invoice; the approval decides on the answer it re-reads under the Exclusive lock.
        var finance = new CutoffDependence { Answer = new AccountingOpeningCutoffDependenceAnswerV1(true, 0, null, null) };
        await using var run = await OpeningRunAsync(cutoff: false, services: finance.Register);
        await ApproveCutoffDateAsync(run, OpeningDate);
        var changed = OpeningDate.AddDays(-1);
        using (var proposed = await ProposeCutoffAsync(run, Preparer, changed, 2, Key("cutoff-late-propose")))
        {
            Assert.True(proposed.StatusCode == HttpStatusCode.OK, await proposed.Content.ReadAsStringAsync());
        }

        var callsBefore = finance.Calls;
        await using var writer = new SqlConnection(run.Factory.DatabaseConnectionString);
        await writer.OpenAsync();
        await using var writeTransaction = (SqlTransaction)await writer.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        Assert.Equal(0, await GetSharedCutoffLockAsync(writer, writeTransaction, CompanyA, 0));

        var approval = Task.Run(async () =>
        {
            using var response = await ApproveCutoffAsync(run, Checker, 3, Key("cutoff-late-approve"));
            return (response.StatusCode, await response.Content.ReadAsStringAsync());
        });
        Assert.True(await BlockedRequestAsync(run, approval), "The approval was never seen waiting for the cutoff lock.");
        // The approval already asked Finance once (before the lock) and saw no dependent invoice.
        Assert.Equal(callsBefore + 1, finance.Calls);

        // Finance's write records a dependent invoice (SENTETIK; Finance's count is the test double) and commits.
        finance.Answer = new AccountingOpeningCutoffDependenceAnswerV1(true, 1, OpeningDate, OpeningDate);
        await writeTransaction.CommitAsync();

        var (status, body) = await approval;
        Assert.True(status == HttpStatusCode.Conflict, body);
        var root = JsonDocument.Parse(body).RootElement;
        Assert.Equal(AccountingOpeningCutoffCodesV1.FinanceAcceptancesDepend, root.GetProperty("code").GetString());
        Assert.Equal(1, root.GetProperty("openingCutoffDependence").GetProperty("count").GetInt32());
        Assert.Equal(callsBefore + 2, finance.Calls);

        // Nothing was written or recorded: the approved date stays in force and the change is still only proposed.
        Assert.Equal(("Proposed", 3L, 1), (await run.ScalarAsync<string>(
                "SELECT Status FROM accounting.OpeningCutoffDates WHERE CompanyId = @c", ("@c", CompanyA)),
            await run.ScalarAsync<long>("SELECT Version FROM accounting.OpeningCutoffDates WHERE CompanyId = @c", ("@c", CompanyA)),
            await run.ScalarAsync<int>(
                "SELECT COUNT(*) FROM accounting.Commands WHERE CompanyId = @c AND CommandName = N'accounting.opening-cutoff.approve.v1'",
                ("@c", CompanyA))));
        Assert.Equal(OpeningDate, (await FinanceCutoffAsync(run)).CutoffDate);
        // The rollback released the lock with the transaction.
        Assert.Equal(0, await SharedCutoffLockAsync(run, CompanyA, timeoutMilliseconds: 0, commit: true));
    }

    /// <summary>Plays Finance's Shared side on its own connection and transaction; returns sp_getapplock's answer.</summary>
    private static async Task<int> SharedCutoffLockAsync(Run run, Guid company, int timeoutMilliseconds, bool commit)
    {
        await using var connection = new SqlConnection(run.Factory.DatabaseConnectionString);
        await connection.OpenAsync();
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        var result = await GetSharedCutoffLockAsync(connection, transaction, company, timeoutMilliseconds);
        if (commit)
        {
            await transaction.CommitAsync();
        }

        return result;
    }

    private static async Task<int> GetSharedCutoffLockAsync(SqlConnection connection, SqlTransaction transaction, Guid company,
        int timeoutMilliseconds)
    {
        await using var command = new SqlCommand(
            "DECLARE @result int; EXEC @result = sp_getapplock @Resource = @resource, @LockMode = N'Shared', "
            + "@LockOwner = N'Transaction', @LockTimeout = @timeout; SELECT @result;", connection, transaction);
        command.Parameters.Add("@resource", SqlDbType.NVarChar, 255).Value = FinanceOpeningCutoffLockV1.Resource(company);
        command.Parameters.Add("@timeout", SqlDbType.Int).Value = timeoutMilliseconds;
        return (int)(await command.ExecuteScalarAsync())!;
    }
}
