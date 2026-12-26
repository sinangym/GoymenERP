using System.Net;
using System.Security.Claims;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using System.Net.Http.Json;
using System.Text.Json;
using GoymenERP.Modules.Counterparty.Application.Contracts;
using GoymenERP.Modules.Counterparty.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

// KIM-D63: every manual cari is born a draft; the card lists its official-document gaps; only a complete draft is
// activated under the closed counterparty.parties.activate. Synthetic isolated SQL fixture only.
public sealed partial class CounterpartyTaxIdentitySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_new_cari_is_a_draft_until_it_is_complete_and_activated_once()
    {
        await using var test = new TaxTest(); using var maker = test.Client();
        var party = await CreateAsync(maker, "SENTETIK taslak cari");
        await EnterAsync(maker, party, Vkn);
        Assert.Equal(1, await test.ScalarAsync<int>("SELECT CONVERT(int, IsDraft) FROM counterparty.Parties WHERE Id=@Party", party));
        var gaps = await CompletenessAsync(maker, party);
        Assert.Equal((2, 1), (gaps.GetProperty("outcome").GetInt32(), gaps.GetProperty("state").GetInt32()));
        Assert.Equal(new[] { "address", "activation" }, Strings(gaps.GetProperty("missing")));
        var version = gaps.GetProperty("partyVersion").GetString()!;
        NewKey(maker);
        using (var early = await ActivateAsync(maker, party, long.Parse(version)))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, early.StatusCode);
            Assert.Equal(new[] { "address" }, Strings((await JsonAsync(early)).GetProperty("missing")));
        }
        Assert.Equal(version, (await CompletenessAsync(maker, party)).GetProperty("partyVersion").GetString());
        // The contact information carries its own (company account) version.
        var contactPath = $"/api/v1/counterparties/{party}/contact-information";
        var contactVersion = (await ReadAsync(maker, contactPath)).GetProperty("version").GetString();
        NewKey(maker);
        using (var address = await PutAsync(maker, contactPath, Body(new
        {
            expectedVersion = contactVersion,
            changes = new { addresses = new[] { new { id = Guid.NewGuid(), operation = "upsert", purpose = "delivery", countryCode = "tr", line1 = "SENTETIK adres" } } },
        })))
            Assert.Equal(HttpStatusCode.NoContent, address.StatusCode);
        var ready = await CompletenessAsync(maker, party);
        Assert.Equal(new[] { "activation" }, Strings(ready.GetProperty("missing")));
        var readyVersion = long.Parse(ready.GetProperty("partyVersion").GetString()!);
        NewKey(maker, "draft-activate-once");
        string activatedVersion;
        using (var activated = await ActivateAsync(maker, party, readyVersion))
        {
            Assert.Equal(HttpStatusCode.OK, activated.StatusCode);
            activatedVersion = (await JsonAsync(activated)).GetProperty("partyVersion").GetString()!;
        }
        NewKey(maker, "draft-activate-once");
        using (var replay = await ActivateAsync(maker, party, readyVersion))
        {
            Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
            Assert.Equal("true", replay.Headers.GetValues("Idempotency-Replayed").Single());
            // incelemea: the replay carries the card version too, so the screen reports the success it replays.
            Assert.Equal(activatedVersion, (await JsonAsync(replay)).GetProperty("partyVersion").GetString());
        }
        var active = await CompletenessAsync(maker, party);
        Assert.Equal((1, 2), (active.GetProperty("outcome").GetInt32(), active.GetProperty("state").GetInt32()));
        NewKey(maker);
        using (var again = await ActivateAsync(maker, party, long.Parse(active.GetProperty("partyVersion").GetString()!)))
            Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal(0, await test.ScalarAsync<int>("SELECT CONVERT(int, IsDraft) FROM counterparty.Parties WHERE Id=@Party", party));
        Assert.Equal(1, await test.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityId=CONVERT(nvarchar(36),@Party) AND EventType=N'counterparty.party.draft.activated.v1'", party));
    }

    [SqlServerFact]
    public async Task Draft_activation_without_the_closed_permission_is_refused_and_changes_nothing()
    {
        await using var test = new TaxTest(grant: false); using var maker = test.Client();
        var party = await CreateAsync(maker, "SENTETIK yetkisiz aktivasyon");
        NewKey(maker);
        using var denied = await ActivateAsync(maker, party, 1);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Assert.Equal(1, await test.ScalarAsync<int>("SELECT CONVERT(int, IsDraft) FROM counterparty.Parties WHERE Id=@Party", party));
    }

    [SqlServerFact]
    public async Task A_cari_opened_with_its_tax_identity_in_one_step_is_born_a_draft_and_a_stale_activation_changes_nothing()
    {
        await using var test = new TaxTest(); using var maker = test.Client();
        // inceleme: the one-step create (CreateWithTaxIdentity) marks the new cari a draft like the plain create.
        NewKey(maker);
        using var created = await maker.PostAsJsonAsync("/api/v1/counterparties", AtomicCreateCommand("SENTETIK tek adim taslak", Vkn));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var party = (await JsonAsync(created)).GetProperty("id").GetGuid();
        Assert.Equal(1, await test.ScalarAsync<int>("SELECT CONVERT(int, IsDraft) FROM counterparty.Parties WHERE Id=@Party", party));
        var gaps = await CompletenessAsync(maker, party);
        Assert.Equal(1, gaps.GetProperty("state").GetInt32());
        Assert.Equal(new[] { "address", "activation" }, Strings(gaps.GetProperty("missing")));
        var current = long.Parse(gaps.GetProperty("partyVersion").GetString()!);
        Assert.True(current >= 2);

        // inceleme: an activation that names an older card version is a 409 and leaves the draft, its version and the
        // audit untouched.
        NewKey(maker);
        using (var stale = await ActivateAsync(maker, party, current - 1))
        {
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
            Assert.Equal(CounterpartyProblemCodesV1.VersionConflict, (await JsonAsync(stale)).GetProperty("code").GetString());
        }
        Assert.Equal(1, await test.ScalarAsync<int>("SELECT CONVERT(int, IsDraft) FROM counterparty.Parties WHERE Id=@Party", party));
        Assert.Equal(current, await test.ScalarAsync<long>("SELECT Version FROM counterparty.Parties WHERE Id=@Party", party));
        Assert.Equal(0, await test.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityId=CONVERT(nvarchar(36),@Party) AND EventType=N'counterparty.party.draft.activated.v1'", party));
    }

    [SqlServerFact]
    public async Task A_passive_address_is_no_address_an_activation_changes_no_other_field_and_the_service_checks_the_same_permission()
    {
        await using var test = new TaxTest(); using var maker = test.Client();
        var party = await CreateAsync(maker, "SENTETIK pasif adres");
        await EnterAsync(maker, party, Vkn);
        var contactPath = $"/api/v1/counterparties/{party}/contact-information";
        var address = Guid.NewGuid();
        async Task ChangeAddressAsync(object change)
        {
            var version = (await ReadAsync(maker, contactPath)).GetProperty("version").GetString();
            NewKey(maker);
            using var response = await PutAsync(maker, contactPath, Body(new { expectedVersion = version, changes = new { addresses = new[] { change } } }));
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        }
        await ChangeAddressAsync(new { id = address, operation = "upsert", purpose = "billing", countryCode = "tr", line1 = "SENTETIK adres" });
        Assert.Equal(new[] { "activation" }, Strings((await CompletenessAsync(maker, party)).GetProperty("missing")));
        // inceleme (b): a deactivated address is no address.
        await ChangeAddressAsync(new { id = address, operation = "deactivate" });
        var gaps = await CompletenessAsync(maker, party);
        Assert.Equal(new[] { "address", "activation" }, Strings(gaps.GetProperty("missing")));
        var version = long.Parse(gaps.GetProperty("partyVersion").GetString()!);

        // inceleme (d): an activation body carrying another field is refused and changes nothing.
        NewKey(maker);
        using (var widened = await maker.PostAsJsonAsync($"/api/v1/counterparties/{party}/draft-activation",
            new { expectedVersion = version, reason = "SENTETIK", legalName = "SENTETIK BASKA UNVAN" }))
            Assert.Equal(HttpStatusCode.BadRequest, widened.StatusCode);
        Assert.Equal(version, await test.ScalarAsync<long>("SELECT Version FROM counterparty.Parties WHERE Id=@Party", party));
        Assert.DoesNotContain("BASKA", await test.ScalarAsync<string>("SELECT LegalName FROM counterparty.Parties WHERE Id=@Party", party));

        // inceleme (c): the service itself measures counterparty.parties.activate; a caller without it is refused there too.
        await using var scope = test.Factory.Services.CreateAsyncScope();
        var http = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
        var actor = Guid.NewGuid().ToString("D");
        http.HttpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([
                new Claim(GoymenClaimTypes.UserId, actor),
                new Claim(GoymenClaimTypes.CompanyAccess, TestCompanyIds.CompanyA.ToString("D"))], "SyntheticNoActivation")),
        };
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(TestCompanyIds.CompanyA);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => scope.ServiceProvider.GetRequiredService<ICounterpartyDraftActivationServiceV1>()
            .ActivateDraftAsync(party, new ActivateCounterpartyDraftV1(version, "SENTETIK"),
                new CounterpartyCommandMetadata(TestCompanyIds.CompanyA, actor, $"activate-{Guid.NewGuid():N}", null, "System", null, null, "draft-no-right")));
        Assert.Equal(1, await test.ScalarAsync<int>("SELECT CONVERT(int, IsDraft) FROM counterparty.Parties WHERE Id=@Party", party));
    }

    [SqlServerFact]
    public async Task The_draft_migration_refuses_a_lossy_Down_while_a_draft_exists()
    {
        await using var test = new TaxTest(); using var maker = test.Client();
        var party = await CreateAsync(maker, "SENTETIK taslak geri alma");
        var guard = Assert.IsType<SqlOperation>(new AddPartyDraftLifecycle().DownOperations[0]).Sql;
        await using var sql = new SqlConnection(test.Factory.DatabaseConnectionString); await sql.OpenAsync();
        await using var command = sql.CreateCommand(); command.CommandText = guard;
        Assert.Equal(52799, (await Assert.ThrowsAsync<SqlException>(() => command.ExecuteNonQueryAsync())).Number);
        Assert.Equal(1, await test.ScalarAsync<int>("SELECT CONVERT(int, IsDraft) FROM counterparty.Parties WHERE Id=@Party", party));
    }

    private static async Task<JsonElement> CompletenessAsync(HttpClient client, Guid party)
    {
        using var response = await client.GetAsync($"/api/v1/counterparties/{party}/completeness/official-document");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await JsonAsync(response);
    }

    private static Task<HttpResponseMessage> ActivateAsync(HttpClient client, Guid party, long expectedVersion) =>
        client.PostAsJsonAsync($"/api/v1/counterparties/{party}/draft-activation", new { expectedVersion, reason = "SENTETIK aktivasyon" });

    private static string[] Strings(JsonElement array) => array.EnumerateArray().Select(x => x.GetString()!).ToArray();
}
