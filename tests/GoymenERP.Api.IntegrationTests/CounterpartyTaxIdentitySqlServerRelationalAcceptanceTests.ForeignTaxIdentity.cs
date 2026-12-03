using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Data.SqlClient;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// KIM-D73 (Sinan 2026-12-03) foreign tax identity on the Cari card, "as the VKN", against real SQL Server through the
/// real API: entered directly while the party carries none, under the tax identity update permission; a stored one is
/// never replaced here (409, stored and replayed); the same country + number on another card of the ACTIVE company is a
/// warning on the probe and the read, never a refusal; the audit keeps only the masked number. KIM-D77: the country is
/// required and the number optional (added later to the stored country as a first entry), a placeholder is refused, and
/// the migration's Down refuses while a country stands alone.
/// </summary>
public sealed partial class CounterpartyTaxIdentitySqlServerRelationalAcceptanceTests
{
    private const string ForeignEnteredEvent = "counterparty.party.foreign-tax-identity.entered.v1";
    private const string ForeignProbePath = "/api/v1/counterparties/foreign-tax-identity/duplicates";

    [SqlServerFact]
    public async Task A_foreign_tax_identity_is_entered_once_warns_on_the_same_pair_in_the_company_and_a_stored_one_is_refused()
    {
        await using var test = new TaxTest();
        using var maker = test.Client();
        var first = await CreateAsync(maker, "Yurt Disi Bir");
        var second = await CreateAsync(maker, "Yurt Disi Iki");

        var empty = await ReadAsync(maker, PathFor(first));
        Assert.Equal(JsonValueKind.Null, empty.GetProperty("foreignTaxCountryCode").ValueKind);
        Assert.Empty(empty.GetProperty("foreignDuplicates").EnumerateArray());

        // The probe normalizes as the party stores and names nothing while no card carries the pair.
        var probe = await ForeignProbeAsync(maker, " de ", "  DE123456789 ");
        Assert.Equal("DE", probe.GetProperty("countryCode").GetString());
        Assert.Equal("DE123456789", probe.GetProperty("taxNumber").GetString());
        Assert.Empty(probe.GetProperty("duplicates").EnumerateArray());

        // TR, one side blank or a query parameter is a 400 and writes nothing.
        foreach (var invalid in new object[]
                 {
                     new { countryCode = "TR", taxNumber = "1234567890" },
                     new { countryCode = "DE", taxNumber = "  " },
                     new { countryCode = "D1", taxNumber = "DE123456789" },
                 })
        {
            using var refused = await maker.PostAsJsonAsync(ForeignProbePath, invalid);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Equal("validation_failed", (await JsonAsync(refused)).GetProperty("code").GetString());
        }

        using (var query = await maker.PostAsJsonAsync($"{ForeignProbePath}?countryCode=DE",
                   new { countryCode = "DE", taxNumber = "DE123456789" }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, query.StatusCode);
        }

        // First entry: trimmed and upper-cased as stored, one version, one audit event; the same key replays.
        NewKey(maker);
        var enter = Body(new { expectedVersion = "1", countryCode = " de ", taxNumber = "  DE123456789 " });
        using (var entered = await PutAsync(maker, ForeignPathFor(first), enter))
        {
            Assert.Equal(HttpStatusCode.NoContent, entered.StatusCode);
        }

        using (var replay = await PutAsync(maker, ForeignPathFor(first), enter))
        {
            Assert.Equal(HttpStatusCode.NoContent, replay.StatusCode);
            Assert.True(replay.Headers.Contains("Idempotency-Replayed"));
        }

        var afterEntry = await ReadAsync(maker, PathFor(first));
        Assert.Equal("DE", afterEntry.GetProperty("foreignTaxCountryCode").GetString());
        Assert.Equal("DE123456789", afterEntry.GetProperty("foreignTaxNumber").GetString());
        Assert.Equal("2", afterEntry.GetProperty("version").GetString());
        Assert.Equal(JsonValueKind.Null, afterEntry.GetProperty("taxIdentityNumber").ValueKind);
        Assert.Equal(1, await CountForeignEventsAsync(test, first));
        // Audit keeps only the last four characters of the number.
        Assert.Equal(1, await test.ScalarAsync<int>(
            "SELECT COUNT(*) FROM [audit].[AuditEvents] WHERE [EntityId]=CONVERT(nvarchar(36), @Party) AND [EventType]=@Event AND [AfterJson] LIKE N'%*******6789%' AND [AfterJson] NOT LIKE N'%DE123456789%';",
            first, ForeignEnteredEvent));

        // A stored foreign identity is never replaced here: 409, stored as a terminal answer and replayed.
        NewKey(maker);
        var replace = Body(new { expectedVersion = "2", countryCode = "FR", taxNumber = "FR12345678901" });
        using (var refused = await PutAsync(maker, ForeignPathFor(first), replace))
        {
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            Assert.Equal("foreign_tax_identity_change_requires_approval",
                (await JsonAsync(refused)).GetProperty("code").GetString());
        }

        using (var replayedRefusal = await PutAsync(maker, ForeignPathFor(first), replace))
        {
            Assert.Equal(HttpStatusCode.Conflict, replayedRefusal.StatusCode);
            Assert.True(replayedRefusal.Headers.Contains("Idempotency-Replayed"));
        }

        Assert.Equal("DE123456789", await test.ScalarAsync<string>(
            "SELECT [ForeignTaxNumber] FROM [counterparty].[Parties] WHERE [Id]=@Party;", first));
        Assert.Equal(1, await CountForeignEventsAsync(test, first));

        // A stale version on the second card is a conflict and writes nothing.
        NewKey(maker);
        using (var stale = await PutAsync(maker, ForeignPathFor(second),
                   Body(new { expectedVersion = "7", countryCode = "DE", taxNumber = "DE123456789" })))
        {
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
            Assert.Equal("version_conflict", (await JsonAsync(stale)).GetProperty("code").GetString());
        }

        // The same pair on the second card: the probe warns, the save goes through, both reads carry the warning.
        var warned = Assert.Single((await ForeignProbeAsync(maker, "DE", "DE123456789")).GetProperty("duplicates").EnumerateArray());
        Assert.Equal(first, warned.GetProperty("partyId").GetGuid());
        NewKey(maker);
        using (var duplicate = await PutAsync(maker, ForeignPathFor(second),
                   Body(new { expectedVersion = "1", countryCode = "DE", taxNumber = "DE123456789" })))
        {
            Assert.Equal(HttpStatusCode.NoContent, duplicate.StatusCode);
        }

        Assert.Equal(first, Assert.Single((await ReadAsync(maker, PathFor(second))).GetProperty("foreignDuplicates").EnumerateArray())
            .GetProperty("partyId").GetGuid());
        Assert.Equal(second, Assert.Single((await ReadAsync(maker, PathFor(first))).GetProperty("foreignDuplicates").EnumerateArray())
            .GetProperty("partyId").GetGuid());

        // Company fence: company B links the second card and never sees A's first card as a duplicate.
        using var companyB = test.Client(TestCompanyIds.CompanyB);
        using (var link = await companyB.PostAsJsonAsync($"/api/v1/counterparties/{second}/company-account", new { roles = 0 }))
        {
            Assert.Equal(HttpStatusCode.Created, link.StatusCode);
        }

        Assert.Empty((await ReadAsync(companyB, PathFor(second))).GetProperty("foreignDuplicates").EnumerateArray());
        Assert.Equal(second, Assert.Single((await ForeignProbeAsync(companyB, "DE", "DE123456789"))
            .GetProperty("duplicates").EnumerateArray()).GetProperty("partyId").GetGuid());

        // A reader without the update grant can neither probe nor enter.
        var third = await CreateAsync(maker, "Yurt Disi Uc");
        using var viewer = test.Client(TestCompanyIds.CompanyA, TestUsers.CompanyAViewer);
        using (var deniedProbe = await viewer.PostAsJsonAsync(ForeignProbePath, new { countryCode = "DE", taxNumber = "DE123456789" }))
        {
            Assert.Equal(HttpStatusCode.Forbidden, deniedProbe.StatusCode);
        }

        NewKey(viewer);
        using (var denied = await PutAsync(viewer, ForeignPathFor(third),
                   Body(new { expectedVersion = "1", countryCode = "DE", taxNumber = "DE999" })))
        {
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        }

        Assert.Equal(0, await test.ScalarAsync<int>(
            "SELECT COUNT(*) FROM [counterparty].[Parties] WHERE [Id]=@Party AND [ForeignTaxNumber] IS NOT NULL;", third));
        Assert.Equal(0, await CountForeignEventsAsync(test, third));

        // KIM-D65: cards that took a placeholder number before KIM-D77 refused it (seeded directly, as such rows would
        // stand) are never named as duplicates of each other.
        var fourth = await CreateAsync(maker, "Yurt Disi Dort");
        var fifth = await CreateAsync(maker, "Yurt Disi Bes");
        foreach (var card in new[] { fourth, fifth })
        {
            await test.ExecuteAsync(
                "UPDATE [counterparty].[Parties] SET [ForeignTaxCountryCode]=N'GB', [ForeignTaxNumber]=N'1111111111' WHERE [Id]=@Party;",
                card);
        }

        Assert.Empty((await ReadAsync(maker, PathFor(fifth))).GetProperty("foreignDuplicates").EnumerateArray());
        Assert.Empty((await ReadAsync(maker, PathFor(fourth))).GetProperty("foreignDuplicates").EnumerateArray());
        Assert.Equal(2, await test.ScalarAsync<int>(
            "SELECT COUNT(*) FROM [counterparty].[Parties] WHERE [ForeignTaxCountryCode]=N'GB' AND [ForeignTaxNumber]=N'1111111111' AND [Id]<>@Party;",
            third));
    }

    [SqlServerFact]
    public async Task A_foreign_country_is_entered_alone_its_number_later_a_placeholder_is_refused_and_Down_refuses_a_lone_country()
    {
        await using var test = new TaxTest();
        using var maker = test.Client();
        var first = await CreateAsync(maker, "Yurt Disi Ulke");
        var second = await CreateAsync(maker, "Yurt Disi Ikinci Ulke");
        var relax = new GoymenERP.Modules.Counterparty.Infrastructure.Persistence.Migrations.AllowForeignTaxCountryWithoutNumber();
        var downGuard = Assert.IsType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>(relax.DownOperations[0]).Sql;
        // No foreign identity yet: the forward-fix Down guard does not block.
        await test.ExecuteAsync(downGuard, first);

        // KIM-D77: a placeholder is refused (400) on the entry and the probe and writes nothing; so is a number without a
        // country, and a probe without a number (a country alone warns about nothing).
        foreach (var invalid in new object[]
                 {
                     new { expectedVersion = "1", countryCode = "GB", taxNumber = (string?)"1111111111" },
                     new { expectedVersion = "1", countryCode = "GB", taxNumber = (string?)" 2222222222 " },
                     new { expectedVersion = "1", countryCode = "  ", taxNumber = (string?)"GB123456789" },
                     new { expectedVersion = "1", countryCode = "  ", taxNumber = (string?)null },
                 })
        {
            NewKey(maker);
            using var refused = await PutAsync(maker, ForeignPathFor(first), Body(invalid));
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Equal("validation_failed", (await JsonAsync(refused)).GetProperty("code").GetString());
        }

        foreach (var invalid in new object[]
                 {
                     new { countryCode = "GB", taxNumber = "1111111111" },
                     new { countryCode = "GB", taxNumber = "  " },
                 })
        {
            using var refused = await maker.PostAsJsonAsync(ForeignProbePath, invalid);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        }

        Assert.Equal(0, await test.ScalarAsync<int>(
            "SELECT COUNT(*) FROM [counterparty].[Parties] WHERE [Id]=@Party AND [ForeignTaxCountryCode] IS NOT NULL;", first));
        Assert.Equal(0, await CountForeignEventsAsync(test, first));

        // The country alone: upper-cased, the number stays empty, one version, one audit event, no duplicate warning.
        NewKey(maker);
        var countryOnly = Body(new { expectedVersion = "1", countryCode = " gb ", taxNumber = (string?)null });
        using (var entered = await PutAsync(maker, ForeignPathFor(first), countryOnly))
        {
            Assert.Equal(HttpStatusCode.NoContent, entered.StatusCode);
        }

        using (var replay = await PutAsync(maker, ForeignPathFor(first), countryOnly))
        {
            Assert.Equal(HttpStatusCode.NoContent, replay.StatusCode);
            Assert.True(replay.Headers.Contains("Idempotency-Replayed"));
        }

        var alone = await ReadAsync(maker, PathFor(first));
        Assert.Equal("GB", alone.GetProperty("foreignTaxCountryCode").GetString());
        Assert.Equal(JsonValueKind.Null, alone.GetProperty("foreignTaxNumber").ValueKind);
        Assert.Equal("2", alone.GetProperty("version").GetString());
        Assert.Empty(alone.GetProperty("foreignDuplicates").EnumerateArray());
        Assert.Equal(1, await CountForeignEventsAsync(test, first));
        Assert.Equal(1, await test.ScalarAsync<int>(
            "SELECT COUNT(*) FROM [audit].[AuditEvents] WHERE [EntityId]=CONVERT(nvarchar(36), @Party) AND [EventType]=@Event AND [AfterJson] LIKE N'%\"ForeignTaxCountryCode\":\"GB\"%' AND [AfterJson] LIKE N'%\"ForeignTaxNumber\":null%';",
            first, ForeignEnteredEvent));

        // A lone country is what the earlier pair rule cannot hold: Down refuses (52542) and changes nothing.
        var downRefused = await Assert.ThrowsAsync<SqlException>(() => test.ExecuteAsync(downGuard, first));
        Assert.Equal(52542, downRefused.Number);
        Assert.Equal("GB", await test.ScalarAsync<string>(
            "SELECT [ForeignTaxCountryCode] FROM [counterparty].[Parties] WHERE [Id]=@Party;", first));

        // The stored country again without a number is a no-op: 204, the version unchanged, no audit event.
        NewKey(maker);
        using (var again = await PutAsync(maker, ForeignPathFor(first),
                   Body(new { expectedVersion = "2", countryCode = "GB", taxNumber = (string?)"   " })))
        {
            Assert.Equal(HttpStatusCode.NoContent, again.StatusCode);
        }

        Assert.Equal("2", (await ReadAsync(maker, PathFor(first))).GetProperty("version").GetString());
        Assert.Equal(1, await CountForeignEventsAsync(test, first));

        // Another country on a card that carries only a country replaces something stored: approval is needed (409).
        NewKey(maker);
        using (var otherCountry = await PutAsync(maker, ForeignPathFor(first),
                   Body(new { expectedVersion = "2", countryCode = "FR", taxNumber = (string?)"FR12345678901" })))
        {
            Assert.Equal(HttpStatusCode.Conflict, otherCountry.StatusCode);
            Assert.Equal("foreign_tax_identity_change_requires_approval",
                (await JsonAsync(otherCountry)).GetProperty("code").GetString());
        }

        // The number added to the stored country replaces nothing: a first entry, one more version and audit event.
        NewKey(maker);
        using (var added = await PutAsync(maker, ForeignPathFor(first),
                   Body(new { expectedVersion = "2", countryCode = "gb", taxNumber = (string?)" GB123456789 " })))
        {
            Assert.Equal(HttpStatusCode.NoContent, added.StatusCode);
        }

        var complete = await ReadAsync(maker, PathFor(first));
        Assert.Equal("GB", complete.GetProperty("foreignTaxCountryCode").GetString());
        Assert.Equal("GB123456789", complete.GetProperty("foreignTaxNumber").GetString());
        Assert.Equal("3", complete.GetProperty("version").GetString());
        Assert.Equal(2, await CountForeignEventsAsync(test, first));
        // With a number stored, a new number is a change: approval is needed (409).
        NewKey(maker);
        using (var changed = await PutAsync(maker, ForeignPathFor(first),
                   Body(new { expectedVersion = "3", countryCode = "GB", taxNumber = (string?)"GB999999999" })))
        {
            Assert.Equal(HttpStatusCode.Conflict, changed.StatusCode);
        }

        Assert.Equal("GB123456789", await test.ScalarAsync<string>(
            "SELECT [ForeignTaxNumber] FROM [counterparty].[Parties] WHERE [Id]=@Party;", first));
        // Now every stored foreign identity carries a number again: Down passes.
        await test.ExecuteAsync(downGuard, first);

        // A lone country on the second card warns about nothing, even with the first card in the same country.
        NewKey(maker);
        using (var secondAlone = await PutAsync(maker, ForeignPathFor(second),
                   Body(new { expectedVersion = "1", countryCode = "GB", taxNumber = (string?)null })))
        {
            Assert.Equal(HttpStatusCode.NoContent, secondAlone.StatusCode);
        }

        Assert.Empty((await ReadAsync(maker, PathFor(second))).GetProperty("foreignDuplicates").EnumerateArray());
        Assert.Empty((await ReadAsync(maker, PathFor(first))).GetProperty("foreignDuplicates").EnumerateArray());
    }

    private static string ForeignPathFor(Guid party) => $"/api/v1/counterparties/{party}/foreign-tax-identity";

    private static async Task<JsonElement> ForeignProbeAsync(HttpClient client, string countryCode, string taxNumber)
    {
        using var response = await client.PostAsJsonAsync(ForeignProbePath, new { countryCode, taxNumber });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await JsonAsync(response);
    }

    private static Task<int> CountForeignEventsAsync(TaxTest test, Guid party) => test.ScalarAsync<int>(
        "SELECT COUNT(*) FROM [audit].[AuditEvents] WHERE [EntityId]=CONVERT(nvarchar(36), @Party) AND [EventType]=@Event;",
        party, ForeignEnteredEvent);
}
