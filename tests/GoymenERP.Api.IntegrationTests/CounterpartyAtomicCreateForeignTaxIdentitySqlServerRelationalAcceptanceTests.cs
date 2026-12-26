using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using GoymenERP.Modules.Counterparty.Application.Contracts;
using GoymenERP.Modules.Counterparty.Domain.Accounts;
using GoymenERP.Modules.Counterparty.Domain.Parties;

namespace GoymenERP.Api.IntegrationTests;

// KIM-D74: manual creation with a foreign identity (country + optional number) on the same atomic receipt path. Synthetic only.
public sealed partial class CounterpartyTaxIdentitySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Atomic_create_with_a_foreign_identity_records_it_with_two_audits_and_replays_the_same_receipt()
    {
        await using var test = new TaxTest(); using var maker = test.Client();
        var command = new CreateCounterparty(PartyKind.LegalEntity, "SENTETIK foreign atomic", null, PartyRole.Customer,
            ForeignTaxCountryCode: " de ", ForeignTaxNumber: " DE123456789 ");
        NewKey(maker, "foreign-original");
        using var created = await maker.PostAsJsonAsync("/api/v1/counterparties", command);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var original = await created.Content.ReadAsStringAsync();
        using var json = JsonDocument.Parse(original);
        var party = json.RootElement.GetProperty("id").GetGuid();
        Assert.Equal("2", json.RootElement.GetProperty("version").GetString());
        Assert.DoesNotContain("DE123456789", original, StringComparison.Ordinal);
        Assert.Equal("DE", await test.ScalarAsync<string>("SELECT ForeignTaxCountryCode FROM counterparty.Parties WHERE Id=@Party", party));
        Assert.Equal("DE123456789", await test.ScalarAsync<string>("SELECT ForeignTaxNumber FROM counterparty.Parties WHERE Id=@Party", party));
        Assert.Equal(0, await test.ScalarAsync<int>("SELECT COUNT(*) FROM counterparty.Parties WHERE Id=@Party AND TaxIdentityNumber IS NOT NULL", party));
        Assert.Equal(2, await test.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityId=CONVERT(nvarchar(36),@Party) AND EventType IN (N'counterparty.party.created.v1',N'counterparty.party.foreign-tax-identity.entered.v1')", party));
        NewKey(maker, "foreign-original");
        using (var replay = await maker.PostAsJsonAsync("/api/v1/counterparties", command))
        {
            Assert.Equal(HttpStatusCode.Created, replay.StatusCode);
            Assert.Equal(original, await replay.Content.ReadAsStringAsync());
        }
        NewKey(maker, "foreign-original");
        using (var changed = await maker.PostAsJsonAsync("/api/v1/counterparties", command with { ForeignTaxNumber = "DE999" }))
            Assert.Equal(HttpStatusCode.Conflict, changed.StatusCode);
    }

    [SqlServerFact]
    public async Task Atomic_create_refuses_a_domestic_and_a_foreign_identity_together_or_a_foreign_number_without_country()
    {
        await using var test = new TaxTest(); using var maker = test.Client();
        NewKey(maker);
        using (var both = await maker.PostAsJsonAsync("/api/v1/counterparties", new CreateCounterparty(PartyKind.LegalEntity,
            "SENTETIK both identities", null, PartyRole.Customer, Vkn, "DE", "DE1")))
            Assert.Equal(HttpStatusCode.BadRequest, both.StatusCode);
        NewKey(maker);
        using (var numberOnly = await maker.PostAsJsonAsync("/api/v1/counterparties", new CreateCounterparty(PartyKind.LegalEntity,
            "SENTETIK number only", null, PartyRole.Customer, ForeignTaxNumber: "DE1")))
            Assert.Equal(HttpStatusCode.BadRequest, numberOnly.StatusCode);
        NewKey(maker);
        using (var turkey = await maker.PostAsJsonAsync("/api/v1/counterparties", new CreateCounterparty(PartyKind.LegalEntity,
            "SENTETIK TR as foreign", null, PartyRole.Customer, ForeignTaxCountryCode: "TR")))
            Assert.Equal(HttpStatusCode.BadRequest, turkey.StatusCode);
        Assert.Equal(0, await test.ScalarAsync<int>("SELECT COUNT(*) FROM counterparty.Parties WHERE LegalName LIKE N'SENTETIK both%' OR LegalName LIKE N'SENTETIK number%' OR LegalName LIKE N'SENTETIK TR%'", Guid.Empty));
    }
}
