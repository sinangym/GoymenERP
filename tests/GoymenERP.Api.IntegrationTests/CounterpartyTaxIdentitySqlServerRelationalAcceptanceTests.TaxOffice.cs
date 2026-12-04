using System.Net;
using System.Text.Json;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// KIM-D62 (Sinan 2026-12-02) tax office on the Cari card, against real SQL Server through the real API: the tax office
/// is written only beside a VKN/TCKN, edited directly (no maker-checker) under the tax identity update permission, one
/// audit event per real change, a save of the stored value is no new version, and stored refusals replay.
/// </summary>
public sealed partial class CounterpartyTaxIdentitySqlServerRelationalAcceptanceTests
{
    private const string TaxOfficeChangedEvent = "counterparty.party.tax-office.changed.v1";

    [SqlServerFact]
    public async Task A_tax_office_is_set_replaced_and_cleared_beside_the_number_audited_once_per_change_and_refused_without_one()
    {
        await using var test = new TaxTest();
        using var maker = test.Client();
        var party = await CreateAsync(maker, "Vergi Dairesi");
        var office = TaxOfficePathFor(party);

        var empty = await ReadAsync(maker, PathFor(party));
        Assert.Equal(JsonValueKind.Null, empty.GetProperty("taxOffice").ValueKind);
        Assert.Equal(JsonValueKind.Null, empty.GetProperty("foreignTaxCountryCode").ValueKind);
        Assert.Equal(JsonValueKind.Null, empty.GetProperty("foreignTaxNumber").ValueKind);

        // Without a number the tax office is refused, stored as a terminal answer and replayed.
        NewKey(maker);
        var early = Body(new { expectedVersion = "1", taxOffice = "SENTETIK Kadıköy VD" });
        using (var refused = await PutAsync(maker, office, early))
        {
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            Assert.Equal("tax_office_requires_tax_identity", (await JsonAsync(refused)).GetProperty("code").GetString());
        }

        using (var replayedRefusal = await PutAsync(maker, office, early))
        {
            Assert.Equal(HttpStatusCode.Conflict, replayedRefusal.StatusCode);
            Assert.True(replayedRefusal.Headers.Contains("Idempotency-Replayed"));
        }

        Assert.Equal(0, await test.ScalarAsync<int>(
            "SELECT COUNT(*) FROM [counterparty].[Parties] WHERE [Id]=@Party AND [TaxOffice] IS NOT NULL;", party));

        await EnterAsync(maker, party, Vkn);
        Assert.Equal("2", (await ReadAsync(maker, PathFor(party))).GetProperty("version").GetString());

        // Set: trimmed as stored, one new version, one audit event; the same key replays without a second event.
        NewKey(maker);
        var set = Body(new { expectedVersion = "2", taxOffice = "  SENTETIK Kadıköy VD  " });
        using (var saved = await PutAsync(maker, office, set))
        {
            Assert.Equal(HttpStatusCode.NoContent, saved.StatusCode);
        }

        using (var replay = await PutAsync(maker, office, set))
        {
            Assert.Equal(HttpStatusCode.NoContent, replay.StatusCode);
            Assert.True(replay.Headers.Contains("Idempotency-Replayed"));
        }

        var afterSet = await ReadAsync(maker, PathFor(party));
        Assert.Equal("SENTETIK Kadıköy VD", afterSet.GetProperty("taxOffice").GetString());
        Assert.Equal("3", afterSet.GetProperty("version").GetString());
        Assert.Equal(1, await CountTaxOfficeEventsAsync(test, party));

        // The stored value again: no new version and no audit event.
        NewKey(maker);
        using (var unchanged = await PutAsync(maker, office, Body(new { expectedVersion = "3", taxOffice = "SENTETIK Kadıköy VD" })))
        {
            Assert.Equal(HttpStatusCode.NoContent, unchanged.StatusCode);
        }

        Assert.Equal("3", (await ReadAsync(maker, PathFor(party))).GetProperty("version").GetString());
        Assert.Equal(1, await CountTaxOfficeEventsAsync(test, party));

        // A stale version is a conflict and writes nothing.
        NewKey(maker);
        using (var stale = await PutAsync(maker, office, Body(new { expectedVersion = "2", taxOffice = "SENTETIK Moda VD" })))
        {
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
            Assert.Equal("version_conflict", (await JsonAsync(stale)).GetProperty("code").GetString());
        }

        // Too long and a control character never reach the party.
        foreach (var invalid in new[] { new string('V', 101), "SENTETIK\tVD" })
        {
            NewKey(maker);
            using var badRequest = await PutAsync(maker, office, Body(new { expectedVersion = "3", taxOffice = invalid }));
            Assert.Equal(HttpStatusCode.BadRequest, badRequest.StatusCode);
            Assert.Equal("validation_failed", (await JsonAsync(badRequest)).GetProperty("code").GetString());
        }

        // Replace, then clear: each is one version and one audit event with the before and after values.
        NewKey(maker);
        using (var replaced = await PutAsync(maker, office, Body(new { expectedVersion = "3", taxOffice = "SENTETIK Moda VD" })))
        {
            Assert.Equal(HttpStatusCode.NoContent, replaced.StatusCode);
        }

        Assert.Equal("SENTETIK Moda VD", await test.ScalarAsync<string>(
            "SELECT [TaxOffice] FROM [counterparty].[Parties] WHERE [Id]=@Party;", party));
        // The snapshots are System.Text.Json with its default escaping (as the other Cari audit snapshots), so the
        // match anchors on the ASCII part of each value.
        Assert.Equal(1, await test.ScalarAsync<int>(
            "SELECT COUNT(*) FROM [audit].[AuditEvents] WHERE [EntityId]=CONVERT(nvarchar(36), @Party) AND [EventType]=@Event AND [BeforeJson] LIKE N'%SENTETIK Kad%' AND [AfterJson] LIKE N'%SENTETIK Moda VD%';",
            party, TaxOfficeChangedEvent));

        NewKey(maker);
        using (var cleared = await PutAsync(maker, office, Body(new { expectedVersion = "4", taxOffice = (string?)null })))
        {
            Assert.Equal(HttpStatusCode.NoContent, cleared.StatusCode);
        }

        var afterClear = await ReadAsync(maker, PathFor(party));
        Assert.Equal(JsonValueKind.Null, afterClear.GetProperty("taxOffice").ValueKind);
        Assert.Equal("5", afterClear.GetProperty("version").GetString());
        Assert.Equal(Vkn, afterClear.GetProperty("taxIdentityNumber").GetString());
        Assert.Equal(3, await CountTaxOfficeEventsAsync(test, party));

        // A reader without the update grant is refused and nothing is written.
        using var viewer = test.Client(TestCompanyIds.CompanyA, TestUsers.CompanyAViewer);
        NewKey(viewer);
        using (var denied = await PutAsync(viewer, office, Body(new { expectedVersion = "5", taxOffice = "SENTETIK Gizli VD" })))
        {
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        }

        Assert.Equal(0, await test.ScalarAsync<int>(
            "SELECT COUNT(*) FROM [counterparty].[Parties] WHERE [Id]=@Party AND [TaxOffice] IS NOT NULL;", party));
        Assert.Equal(3, await CountTaxOfficeEventsAsync(test, party));
    }

    private static string TaxOfficePathFor(Guid party) => $"/api/v1/counterparties/{party}/tax-office";

    private static Task<int> CountTaxOfficeEventsAsync(TaxTest test, Guid party) => test.ScalarAsync<int>(
        "SELECT COUNT(*) FROM [audit].[AuditEvents] WHERE [EntityId]=CONVERT(nvarchar(36), @Party) AND [EventType]=@Event;",
        party, TaxOfficeChangedEvent);
}
