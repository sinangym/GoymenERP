using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Data.SqlClient;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// KIM-D72 (Sinan 2026-12-03) accounting program (Mikro) Cari code on the Cari card, against real SQL Server through the
/// real API: edited directly (no maker-checker) under its own permission, on the active company's account (the account
/// version is the fence), unique in the company (a code another account holds is refused and the refusal replays; another
/// company may use the same code), one audit event per real change, a save of the stored value is no new version, and a
/// reader without the grant writes nothing.
/// </summary>
public sealed partial class CounterpartyTaxIdentitySqlServerRelationalAcceptanceTests
{
    private const string IntegrationCodeChangedEvent = "counterparty.company-account.integration-code.changed.v1";

    [SqlServerFact]
    public async Task An_integration_code_is_set_replaced_and_cleared_unique_in_the_company_and_audited_once_per_change()
    {
        await using var test = new TaxTest();
        using var maker = test.Client();
        var first = await CreateAsync(maker, "Mikro kodu A");
        var second = await CreateAsync(maker, "Mikro kodu B");
        var (firstAccount, firstVersion, firstCode) = await ReadAccountAsync(maker, first);
        var (secondAccount, _, _) = await ReadAccountAsync(maker, second);
        Assert.Equal("1", firstVersion);
        Assert.Null(firstCode);

        // Set: trimmed as stored, one new account version, one audit event; the same key replays without a second event.
        NewKey(maker);
        var set = Body(new { expectedVersion = "1", integrationCode = "  SENTETIK-120.01  " });
        using (var saved = await PutAsync(maker, IntegrationCodePathFor(first), set))
        {
            Assert.Equal(HttpStatusCode.NoContent, saved.StatusCode);
        }

        using (var replay = await PutAsync(maker, IntegrationCodePathFor(first), set))
        {
            Assert.Equal(HttpStatusCode.NoContent, replay.StatusCode);
            Assert.True(replay.Headers.Contains("Idempotency-Replayed"));
        }

        Assert.Equal(("2", "SENTETIK-120.01"), Tail(await ReadAccountAsync(maker, first)));
        Assert.Equal(1, await CountIntegrationCodeEventsAsync(test, firstAccount));

        // The stored value again: no new version and no audit event.
        NewKey(maker);
        using (var unchanged = await PutAsync(maker, IntegrationCodePathFor(first),
                   Body(new { expectedVersion = "2", integrationCode = "SENTETIK-120.01" })))
        {
            Assert.Equal(HttpStatusCode.NoContent, unchanged.StatusCode);
        }

        Assert.Equal(("2", "SENTETIK-120.01"), Tail(await ReadAccountAsync(maker, first)));
        Assert.Equal(1, await CountIntegrationCodeEventsAsync(test, firstAccount));

        // A stale version is a conflict and writes nothing.
        NewKey(maker);
        using (var stale = await PutAsync(maker, IntegrationCodePathFor(first),
                   Body(new { expectedVersion = "1", integrationCode = "SENTETIK-999" })))
        {
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
            Assert.Equal("version_conflict", (await JsonAsync(stale)).GetProperty("code").GetString());
        }

        // Unique in the company: the second card cannot take the first card's code; the refusal is stored and replays.
        NewKey(maker);
        var taken = Body(new { expectedVersion = "1", integrationCode = "SENTETIK-120.01" });
        using (var refused = await PutAsync(maker, IntegrationCodePathFor(second), taken))
        {
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            Assert.Equal("integration_code_taken", (await JsonAsync(refused)).GetProperty("code").GetString());
        }

        using (var replayedRefusal = await PutAsync(maker, IntegrationCodePathFor(second), taken))
        {
            Assert.Equal(HttpStatusCode.Conflict, replayedRefusal.StatusCode);
            Assert.True(replayedRefusal.Headers.Contains("Idempotency-Replayed"));
        }

        Assert.Equal(("1", null), Tail(await ReadAccountAsync(maker, second)));
        Assert.Equal(0, await CountIntegrationCodeEventsAsync(test, secondAccount));

        // Too long and a control character never reach the account.
        foreach (var invalid in new[] { new string('K', 129), "SENTETIK\t120" })
        {
            NewKey(maker);
            using var badRequest = await PutAsync(maker, IntegrationCodePathFor(first),
                Body(new { expectedVersion = "2", integrationCode = invalid }));
            Assert.Equal(HttpStatusCode.BadRequest, badRequest.StatusCode);
            Assert.Equal("validation_failed", (await JsonAsync(badRequest)).GetProperty("code").GetString());
        }

        // Replace: one version and one audit event with the before and after values; the old code is then free.
        NewKey(maker);
        using (var replaced = await PutAsync(maker, IntegrationCodePathFor(first),
                   Body(new { expectedVersion = "2", integrationCode = "SENTETIK-120.02" })))
        {
            Assert.Equal(HttpStatusCode.NoContent, replaced.StatusCode);
        }

        Assert.Equal(1, await test.ScalarAsync<int>(
            "SELECT COUNT(*) FROM [audit].[AuditEvents] WHERE [EntityId]=CONVERT(nvarchar(36), @Party) AND [EventType]=@Event AND [BeforeJson] LIKE N'%SENTETIK-120.01%' AND [AfterJson] LIKE N'%SENTETIK-120.02%';",
            firstAccount, IntegrationCodeChangedEvent));
        NewKey(maker);
        using (var freed = await PutAsync(maker, IntegrationCodePathFor(second), taken))
        {
            Assert.Equal(HttpStatusCode.NoContent, freed.StatusCode);
        }

        Assert.Equal(("2", "SENTETIK-120.01"), Tail(await ReadAccountAsync(maker, second)));

        // Clear: null, one more version and one more audit event.
        NewKey(maker);
        using (var cleared = await PutAsync(maker, IntegrationCodePathFor(first),
                   Body(new { expectedVersion = "3", integrationCode = (string?)null })))
        {
            Assert.Equal(HttpStatusCode.NoContent, cleared.StatusCode);
        }

        Assert.Equal(("4", null), Tail(await ReadAccountAsync(maker, first)));
        Assert.Equal(3, await CountIntegrationCodeEventsAsync(test, firstAccount));

        // Company fence: company B has no account for the second card (404); once linked, the code is unique per company,
        // so company B's account may carry the code company A's account holds.
        using var companyB = test.Client(TestCompanyIds.CompanyB);
        NewKey(companyB);
        using (var hidden = await PutAsync(companyB, IntegrationCodePathFor(second),
                   Body(new { expectedVersion = "1", integrationCode = "SENTETIK-120.01" })))
        {
            Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        }

        NewKey(companyB);
        using (var link = await companyB.PostAsJsonAsync($"/api/v1/counterparties/{second}/company-account", new { roles = 0 }))
        {
            Assert.Equal(HttpStatusCode.Created, link.StatusCode);
        }

        var (companyBAccount, companyBVersion, _) = await ReadAccountAsync(companyB, second, TestCompanyIds.CompanyB);
        NewKey(companyB);
        using (var otherCompany = await PutAsync(companyB, IntegrationCodePathFor(second),
                   Body(new { expectedVersion = companyBVersion, integrationCode = "SENTETIK-120.01" })))
        {
            Assert.Equal(HttpStatusCode.NoContent, otherCompany.StatusCode);
        }

        Assert.Equal(2, await test.ScalarAsync<int>(
            "SELECT COUNT(*) FROM [counterparty].[CompanyPartyAccounts] WHERE [PartyId]=@Party AND [ExternalIntegrationCode]=N'SENTETIK-120.01';",
            second));
        Assert.NotEqual(secondAccount, companyBAccount);

        // A reader without the grant is refused and nothing is written.
        using var viewer = test.Client(TestCompanyIds.CompanyA, TestUsers.CompanyAViewer);
        NewKey(viewer);
        using (var denied = await PutAsync(viewer, IntegrationCodePathFor(first),
                   Body(new { expectedVersion = "4", integrationCode = "SENTETIK-GIZLI" })))
        {
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        }

        Assert.Equal(("4", null), Tail(await ReadAccountAsync(maker, first)));
        Assert.Equal(3, await CountIntegrationCodeEventsAsync(test, firstAccount));
    }

    /// <summary>
    /// KIM-D72's concurrent writer made deterministic. Another session holds account A's new code in an open transaction.
    /// Under RCSI the check before the save reads the committed value and lets account B's same code through; the save
    /// then waits on the filtered unique index until the holder commits, fails on
    /// <c>UX_CompanyPartyAccounts_ExternalIntegrationCode</c> and answers the same stored, replayed 409
    /// <c>integration_code_taken</c>. Account B keeps no code, no new version and no audit event.
    /// </summary>
    [SqlServerFact]
    public async Task A_concurrent_writer_of_the_same_integration_code_waits_on_the_unique_index_and_is_refused_as_taken()
    {
        await using var test = new TaxTest();
        using var maker = test.Client();
        var first = await CreateAsync(maker, "Mikro yaris A");
        var second = await CreateAsync(maker, "Mikro yaris B");
        var (firstAccount, _, _) = await ReadAccountAsync(maker, first);
        var (secondAccount, _, _) = await ReadAccountAsync(maker, second);

        await using var holder = new SqlConnection(test.Factory.DatabaseConnectionString);
        await holder.OpenAsync();
        Assert.True(1 == await ScalarIntAsync(holder, null,
                "SELECT CONVERT(int, is_read_committed_snapshot_on) FROM sys.databases WHERE database_id = DB_ID();"),
            "The race needs READ_COMMITTED_SNAPSHOT ON: the check before the save must read past the uncommitted code.");
        var holderSession = await ScalarIntAsync(holder, null, "SELECT @@SPID;");
        await using var transaction = (SqlTransaction)await holder.BeginTransactionAsync();
        await using (var take = holder.CreateCommand())
        {
            take.Transaction = transaction;
            take.CommandText =
                "UPDATE [counterparty].[CompanyPartyAccounts] SET [ExternalIntegrationCode]=N'SENTETIK-YARIS' WHERE [Id]=@Account;";
            take.Parameters.AddWithValue("@Account", firstAccount);
            Assert.Equal(1, await take.ExecuteNonQueryAsync());
        }

        NewKey(maker);
        var body = Body(new { expectedVersion = "1", integrationCode = "SENTETIK-YARIS" });
        var racing = PutAsync(maker, IntegrationCodePathFor(second), body);
        await using (var observer = new SqlConnection(test.Factory.DatabaseConnectionString))
        {
            await observer.OpenAsync();
            for (var attempt = 0; ; attempt++)
            {
                Assert.False(racing.IsCompleted, "The second writer finished while the first writer's code was uncommitted.");
                Assert.True(attempt < 1200, "The second writer never waited on the first writer's uncommitted code.");
                await using var blocked = new SqlCommand(
                    "SELECT COUNT(*) FROM sys.dm_exec_requests WHERE blocking_session_id = @Holder;", observer);
                blocked.Parameters.AddWithValue("@Holder", holderSession);
                if (Convert.ToInt32(await blocked.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture) > 0)
                    break;
                await Task.Delay(25);
            }
        }

        await transaction.CommitAsync();
        using (var refused = await racing)
        {
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            Assert.Equal("integration_code_taken", (await JsonAsync(refused)).GetProperty("code").GetString());
        }

        using (var replayed = await PutAsync(maker, IntegrationCodePathFor(second), body))
        {
            Assert.Equal(HttpStatusCode.Conflict, replayed.StatusCode);
            Assert.True(replayed.Headers.Contains("Idempotency-Replayed"));
        }

        Assert.Equal(("1", null), Tail(await ReadAccountAsync(maker, second)));
        Assert.Equal(0, await CountIntegrationCodeEventsAsync(test, secondAccount));
        Assert.Equal(1, await test.ScalarAsync<int>(
            "SELECT COUNT(*) FROM [counterparty].[CompanyPartyAccounts] WHERE [ExternalIntegrationCode]=N'SENTETIK-YARIS';",
            first));
    }

    private static async Task<int> ScalarIntAsync(SqlConnection connection, SqlTransaction? transaction, string sql)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        return Convert.ToInt32(await command.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static string IntegrationCodePathFor(Guid party) => $"/api/v1/counterparties/{party}/integration-code";

    private static (string Version, string? Code) Tail((Guid Account, string Version, string? Code) account) =>
        (account.Version, account.Code);

    /// <summary>The detail's account of <paramref name="company"/> (default company A): id, version text and code.</summary>
    private static async Task<(Guid Account, string Version, string? Code)> ReadAccountAsync(
        HttpClient client, Guid party, Guid? company = null)
    {
        var detail = await ReadAsync(client, $"/api/v1/counterparties/{party}");
        var account = Assert.Single(detail.GetProperty("companyAccounts").EnumerateArray(),
            item => item.GetProperty("companyId").GetGuid() == (company ?? TestCompanyIds.CompanyA));
        var code = account.GetProperty("externalIntegrationCode");
        return (account.GetProperty("id").GetGuid(), account.GetProperty("version").GetString()!,
            code.ValueKind == JsonValueKind.Null ? null : code.GetString());
    }

    private static Task<int> CountIntegrationCodeEventsAsync(TaxTest test, Guid account) => test.ScalarAsync<int>(
        "SELECT COUNT(*) FROM [audit].[AuditEvents] WHERE [EntityId]=CONVERT(nvarchar(36), @Party) AND [EventType]=@Event;",
        account, IntegrationCodeChangedEvent);
}
