using System.Net;
using System.Text.Json;
using GoymenERP.Modules.Counterparty.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// KIM-D92 (Sinan 2026-12-04) the account's two Mikro codes, against real SQL Server through the real API: the purchase
/// (supplier) code is its own field beside the sales code, edited the same way and under the same permission, audited once
/// per real change; one account may hold the same code in both fields (KIM-D101), while a code another account holds in
/// either field is refused as taken; the migration's Down refuses (52545) while a purchase code is stored.
/// </summary>
public sealed partial class CounterpartyTaxIdentitySqlServerRelationalAcceptanceTests
{
    private const string PurchaseIntegrationCodeChangedEvent =
        "counterparty.company-account.purchase-integration-code.changed.v1";

    [SqlServerFact]
    public async Task A_purchase_integration_code_is_its_own_field_may_equal_its_own_sales_code_and_is_unique_across_both_fields()
    {
        await using var test = new TaxTest();
        using var maker = test.Client();
        var first = await CreateAsync(maker, "Mikro alis A");
        var second = await CreateAsync(maker, "Mikro alis B");
        var (firstAccount, _, _) = await ReadAccountAsync(maker, first);
        var (secondAccount, _, _) = await ReadAccountAsync(maker, second);
        Assert.Equal(("1", null, null), await ReadCodesAsync(maker, first));

        // The sales code first, then the same code as the purchase code of the same account (one Mikro code for the firm).
        NewKey(maker);
        using (var sales = await PutAsync(maker, IntegrationCodePathFor(first),
                   Body(new { expectedVersion = "1", integrationCode = "SENTETIK-120.01" })))
        {
            Assert.Equal(HttpStatusCode.NoContent, sales.StatusCode);
        }

        NewKey(maker);
        var same = Body(new { expectedVersion = "2", purchaseIntegrationCode = "  SENTETIK-120.01 " });
        using (var shared = await PutAsync(maker, PurchaseIntegrationCodePathFor(first), same))
        {
            Assert.Equal(HttpStatusCode.NoContent, shared.StatusCode);
        }

        using (var replay = await PutAsync(maker, PurchaseIntegrationCodePathFor(first), same))
        {
            Assert.Equal(HttpStatusCode.NoContent, replay.StatusCode);
            Assert.True(replay.Headers.Contains("Idempotency-Replayed"));
        }

        Assert.Equal(("3", "SENTETIK-120.01", "SENTETIK-120.01"), await ReadCodesAsync(maker, first));
        Assert.Equal(1, await CountIntegrationCodeEventsAsync(test, firstAccount));
        Assert.Equal(1, await CountPurchaseIntegrationCodeEventsAsync(test, firstAccount));

        // The stored value again: no new version and no audit event. A stale version is a conflict.
        NewKey(maker);
        using (var unchanged = await PutAsync(maker, PurchaseIntegrationCodePathFor(first),
                   Body(new { expectedVersion = "3", purchaseIntegrationCode = "SENTETIK-120.01" })))
        {
            Assert.Equal(HttpStatusCode.NoContent, unchanged.StatusCode);
        }

        NewKey(maker);
        using (var stale = await PutAsync(maker, PurchaseIntegrationCodePathFor(first),
                   Body(new { expectedVersion = "2", purchaseIntegrationCode = "SENTETIK-320.99" })))
        {
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
            Assert.Equal("version_conflict", (await JsonAsync(stale)).GetProperty("code").GetString());
        }

        // A separate supplier code replaces it: one version and one audit event with the before and after values.
        NewKey(maker);
        using (var replaced = await PutAsync(maker, PurchaseIntegrationCodePathFor(first),
                   Body(new { expectedVersion = "3", purchaseIntegrationCode = "SENTETIK-320.01" })))
        {
            Assert.Equal(HttpStatusCode.NoContent, replaced.StatusCode);
        }

        Assert.Equal(("4", "SENTETIK-120.01", "SENTETIK-320.01"), await ReadCodesAsync(maker, first));
        Assert.Equal(1, await test.ScalarAsync<int>(
            "SELECT COUNT(*) FROM [audit].[AuditEvents] WHERE [EntityId]=CONVERT(nvarchar(36), @Party) AND [EventType]=@Event AND [Operation]=N'ChangePurchaseIntegrationCode' AND [BeforeJson] LIKE N'%SENTETIK-120.01%' AND [AfterJson] LIKE N'%SENTETIK-320.01%';",
            firstAccount, PurchaseIntegrationCodeChangedEvent));

        // Unique across both fields in the company: another account takes neither code, in either field; the refusal
        // is stored and replays, and the other account keeps no code, no new version and no audit event.
        foreach (var (path, member, code) in new[]
                 {
                     (PurchaseIntegrationCodePathFor(second), "purchaseIntegrationCode", "SENTETIK-320.01"),
                     (PurchaseIntegrationCodePathFor(second), "purchaseIntegrationCode", "SENTETIK-120.01"),
                     (IntegrationCodePathFor(second), "integrationCode", "SENTETIK-320.01"),
                 })
        {
            NewKey(maker);
            var taken = Body(new Dictionary<string, string?> { ["expectedVersion"] = "1", [member] = code });
            using (var refused = await PutAsync(maker, path, taken))
            {
                Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
                Assert.Equal("integration_code_taken", (await JsonAsync(refused)).GetProperty("code").GetString());
            }

            using var replayedRefusal = await PutAsync(maker, path, taken);
            Assert.Equal(HttpStatusCode.Conflict, replayedRefusal.StatusCode);
            Assert.True(replayedRefusal.Headers.Contains("Idempotency-Replayed"));
        }

        Assert.Equal(("1", null, null), await ReadCodesAsync(maker, second));
        Assert.Equal(0, await CountIntegrationCodeEventsAsync(test, secondAccount));
        Assert.Equal(0, await CountPurchaseIntegrationCodeEventsAsync(test, secondAccount));

        // Too long and a control character never reach the account; the message names the purchase member.
        foreach (var invalid in new[] { new string('K', 129), "SENTETIK\t320" })
        {
            NewKey(maker);
            using var badRequest = await PutAsync(maker, PurchaseIntegrationCodePathFor(first),
                Body(new { expectedVersion = "4", purchaseIntegrationCode = invalid }));
            Assert.Equal(HttpStatusCode.BadRequest, badRequest.StatusCode);
            var problem = await JsonAsync(badRequest);
            Assert.Equal("validation_failed", problem.GetProperty("code").GetString());
            Assert.StartsWith("purchaseIntegrationCode:", problem.GetProperty("detail").GetString(), StringComparison.Ordinal);
        }

        // Clear: the sales code stays; the freed supplier code is then free for the other account.
        NewKey(maker);
        using (var cleared = await PutAsync(maker, PurchaseIntegrationCodePathFor(first),
                   Body(new { expectedVersion = "4", purchaseIntegrationCode = (string?)null })))
        {
            Assert.Equal(HttpStatusCode.NoContent, cleared.StatusCode);
        }

        Assert.Equal(("5", "SENTETIK-120.01", null), await ReadCodesAsync(maker, first));
        Assert.Equal(3, await CountPurchaseIntegrationCodeEventsAsync(test, firstAccount));
        NewKey(maker);
        using (var freed = await PutAsync(maker, PurchaseIntegrationCodePathFor(second),
                   Body(new { expectedVersion = "1", purchaseIntegrationCode = "SENTETIK-320.01" })))
        {
            Assert.Equal(HttpStatusCode.NoContent, freed.StatusCode);
        }

        Assert.Equal(("2", null, "SENTETIK-320.01"), await ReadCodesAsync(maker, second));

        // A reader without the grant is refused and nothing is written.
        using var viewer = test.Client(TestCompanyIds.CompanyA, TestUsers.CompanyAViewer);
        NewKey(viewer);
        using (var denied = await PutAsync(viewer, PurchaseIntegrationCodePathFor(first),
                   Body(new { expectedVersion = "5", purchaseIntegrationCode = "SENTETIK-GIZLI" })))
        {
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        }

        Assert.Equal(("5", "SENTETIK-120.01", null), await ReadCodesAsync(maker, first));
    }

    [SqlServerFact]
    public async Task The_purchase_integration_code_migrations_Down_passes_with_only_sales_codes_and_refuses_while_a_purchase_code_exists()
    {
        await using var test = new TaxTest();
        using var maker = test.Client();
        var party = await CreateAsync(maker, "Mikro alis geri alma");
        var guard = Assert.IsType<SqlOperation>(new AddCompanyPartyAccountPurchaseIntegrationCode().DownOperations[0]).Sql;

        // A sales code alone loses nothing with the purchase column: the forward-fix guard lets the rollback through.
        NewKey(maker);
        using (var sales = await PutAsync(maker, IntegrationCodePathFor(party),
                   Body(new { expectedVersion = "1", integrationCode = "SENTETIK-120.77" })))
        {
            Assert.Equal(HttpStatusCode.NoContent, sales.StatusCode);
        }

        await test.ExecuteAsync(guard, party);

        // A stored purchase code would be lost: Down refuses and keeps it.
        NewKey(maker);
        using (var purchase = await PutAsync(maker, PurchaseIntegrationCodePathFor(party),
                   Body(new { expectedVersion = "2", purchaseIntegrationCode = "SENTETIK-320.77" })))
        {
            Assert.Equal(HttpStatusCode.NoContent, purchase.StatusCode);
        }

        var refused = await Assert.ThrowsAsync<SqlException>(() => test.ExecuteAsync(guard, party));
        Assert.Equal(52545, refused.Number);
        Assert.Equal(("3", "SENTETIK-120.77", "SENTETIK-320.77"), await ReadCodesAsync(maker, party));
    }

    private static string PurchaseIntegrationCodePathFor(Guid party) =>
        $"/api/v1/counterparties/{party}/purchase-integration-code";

    /// <summary>The company A account's version text, sales code and purchase code from the detail.</summary>
    private static async Task<(string Version, string? Sales, string? Purchase)> ReadCodesAsync(HttpClient client, Guid party)
    {
        var detail = await ReadAsync(client, $"/api/v1/counterparties/{party}");
        var account = Assert.Single(detail.GetProperty("companyAccounts").EnumerateArray(),
            item => item.GetProperty("companyId").GetGuid() == TestCompanyIds.CompanyA);
        static string? Text(JsonElement value) => value.ValueKind == JsonValueKind.Null ? null : value.GetString();
        return (account.GetProperty("version").GetString()!, Text(account.GetProperty("externalIntegrationCode")),
            Text(account.GetProperty("externalPurchaseIntegrationCode")));
    }

    private static Task<int> CountPurchaseIntegrationCodeEventsAsync(TaxTest test, Guid account) => test.ScalarAsync<int>(
        "SELECT COUNT(*) FROM [audit].[AuditEvents] WHERE [EntityId]=CONVERT(nvarchar(36), @Party) AND [EventType]=@Event;",
        account, PurchaseIntegrationCodeChangedEvent);
}
