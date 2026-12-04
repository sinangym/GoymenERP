using System.Net;
using GoymenERP.Modules.Counterparty.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class CounterpartyTaxIdentitySqlServerRelationalAcceptanceTests
{
    /// <summary>
    /// KIM-D79 (Sinan 2026-12-04) against real SQL Server through the real API: a Cari carries a VKN/TCKN or a foreign tax
    /// identity, never both. Entering the other kind is a 409 <c>tax_identity_kind_conflict</c>, stored and replayed, that
    /// writes nothing; the database check refuses a direct write of both; the migration's Up guard refuses (52543) while a
    /// Cari carries both and changes nothing.
    /// </summary>
    [SqlServerFact]
    public async Task A_Cari_carries_one_tax_identity_kind_the_other_is_refused_and_the_check_and_the_migration_guard_hold()
    {
        await using var test = new TaxTest();
        using var maker = test.Client();
        var domestic = await CreateAsync(maker, "Yurt Ici Tek Tur");
        var foreign = await CreateAsync(maker, "Yurt Disi Tek Tur");
        var upGuard = Assert.IsType<SqlOperation>(new RequireSingleTaxIdentityKind().UpOperations[0]).Sql;
        // No Cari carries both: the guard lets the migration through.
        await test.ExecuteAsync(upGuard, domestic);

        NewKey(maker);
        using (var entered = await PutAsync(maker, PathFor(domestic), Body(new { expectedVersion = "1", taxIdentityNumber = Vkn })))
        {
            Assert.Equal(HttpStatusCode.NoContent, entered.StatusCode);
        }

        // A VKN/TCKN party gets no foreign identity: 409, a stored terminal answer that replays, nothing written.
        NewKey(maker);
        var foreignOnDomestic = Body(new { expectedVersion = "2", countryCode = "DE", taxNumber = (string?)null });
        using (var refused = await PutAsync(maker, ForeignPathFor(domestic), foreignOnDomestic))
        {
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            Assert.Equal("tax_identity_kind_conflict", (await JsonAsync(refused)).GetProperty("code").GetString());
        }

        using (var replayed = await PutAsync(maker, ForeignPathFor(domestic), foreignOnDomestic))
        {
            Assert.Equal(HttpStatusCode.Conflict, replayed.StatusCode);
            Assert.True(replayed.Headers.Contains("Idempotency-Replayed"));
        }

        Assert.Equal((0, "2"), (
            await test.ScalarAsync<int>(
                "SELECT COUNT(*) FROM [counterparty].[Parties] WHERE [Id]=@Party AND [ForeignTaxCountryCode] IS NOT NULL;", domestic),
            (await ReadAsync(maker, PathFor(domestic))).GetProperty("version").GetString()));
        Assert.Equal(0, await CountForeignEventsAsync(test, domestic));

        // A foreign party gets no VKN/TCKN either.
        NewKey(maker);
        using (var country = await PutAsync(maker, ForeignPathFor(foreign),
                   Body(new { expectedVersion = "1", countryCode = "GB", taxNumber = (string?)null })))
        {
            Assert.Equal(HttpStatusCode.NoContent, country.StatusCode);
        }

        NewKey(maker);
        using (var refused = await PutAsync(maker, PathFor(foreign), Body(new { expectedVersion = "2", taxIdentityNumber = OtherVkn })))
        {
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            Assert.Equal("tax_identity_kind_conflict", (await JsonAsync(refused)).GetProperty("code").GetString());
        }

        Assert.Equal(0, await test.ScalarAsync<int>(
            "SELECT COUNT(*) FROM [counterparty].[Parties] WHERE [Id]=@Party AND [TaxIdentityNumber] IS NOT NULL;", foreign));
        Assert.Equal(0, await test.ScalarAsync<int>(
            "SELECT COUNT(*) FROM [audit].[AuditEvents] WHERE [EntityId]=CONVERT(nvarchar(36), @Party) AND [EventType]=@Event;",
            foreign, EnteredEvent));

        // The database holds the same rule: a direct write of both kinds is refused.
        var check = await Assert.ThrowsAsync<SqlException>(() => test.ExecuteAsync(
            $"UPDATE [counterparty].[Parties] SET [TaxIdentityNumber]=N'{ThirdVkn}' WHERE [Id]=@Party;", foreign));
        Assert.Equal(547, check.Number);
        Assert.Contains("CK_Parties_SingleTaxIdentity", check.Message, StringComparison.Ordinal);

        // A Cari that already carries both (the check switched off here to stand for a store written before it) stops the
        // migration with 52543; which identity stays is never chosen by the guard, and nothing changes.
        await test.ExecuteAsync($"""
            ALTER TABLE [counterparty].[Parties] NOCHECK CONSTRAINT [CK_Parties_SingleTaxIdentity];
            UPDATE [counterparty].[Parties] SET [TaxIdentityNumber]=N'{ThirdVkn}' WHERE [Id]=@Party;
            """, foreign);
        var stopped = await Assert.ThrowsAsync<SqlException>(() => test.ExecuteAsync(upGuard, foreign));
        Assert.Equal(52543, stopped.Number);
        Assert.Equal(1, await test.ScalarAsync<int>(
            $"SELECT COUNT(*) FROM [counterparty].[Parties] WHERE [Id]=@Party AND [TaxIdentityNumber]=N'{ThirdVkn}' AND [ForeignTaxCountryCode]=N'GB';",
            foreign));
        await test.ExecuteAsync("""
            UPDATE [counterparty].[Parties] SET [TaxIdentityNumber]=NULL WHERE [Id]=@Party;
            ALTER TABLE [counterparty].[Parties] WITH CHECK CHECK CONSTRAINT [CK_Parties_SingleTaxIdentity];
            """, foreign);
        await test.ExecuteAsync(upGuard, foreign);
    }
}
