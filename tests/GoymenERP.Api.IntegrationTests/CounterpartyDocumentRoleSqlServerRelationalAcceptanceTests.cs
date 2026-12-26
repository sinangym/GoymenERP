using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Counterparty.Application.Contracts;
using GoymenERP.Modules.Counterparty.Domain.Accounts;
using GoymenERP.Modules.Counterparty.Domain.Parties;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

// KIM-D112/D115: the first approved document adds the cari's direction role once, audited as automatic. Synthetic only.
public sealed partial class CounterpartyTaxIdentitySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_first_approved_document_adds_its_role_once_with_one_automatic_audit_and_never_removes_a_role()
    {
        await using var test = new TaxTest(); using var maker = test.Client();
        async Task<Guid> CreatePartyAsync(string name)
        {
            NewKey(maker);
            using var created = await maker.PostAsJsonAsync("/api/v1/counterparties",
                new CreateCounterparty(PartyKind.LegalEntity, name, null, PartyRole.Supplier));
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            using var json = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
            return json.RootElement.GetProperty("id").GetGuid();
        }
        var party = await CreatePartyAsync("SENTETIK role-less cari");
        var document = Guid.NewGuid();
        AddCounterpartyRolesFromDocumentV1 For(Guid cari) => new(cari, PartyRole.Customer, CounterpartyDocumentRoleSourceV1.SalesOrderApproved,
            document, "sales.orders.approve", ["SENTETIK_ROLE"]);
        async Task<CounterpartyDocumentRoleResultV1> AddAsync(AddCounterpartyRolesFromDocumentV1 command, string approver)
        {
            await using var scope = test.Factory.Services.CreateAsyncScope();
            // The writer runs inside the approving document's request: its actor is that request's user.
            var http = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
            var previous = http.HttpContext;
            http.HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity([
                    new Claim(GoymenClaimTypes.UserId, approver),
                    new Claim(GoymenClaimTypes.CompanyAccess, TestCompanyIds.CompanyA.ToString("D"))], "SyntheticDocumentApprover")),
            };
            try
            {
                scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(TestCompanyIds.CompanyA);
                return await scope.ServiceProvider.GetRequiredService<ICounterpartyDocumentRoleWriterV1>().AddRolesFromDocumentAsync(command,
                    new CounterpartyCommandMetadata(TestCompanyIds.CompanyA, approver, $"doc-role-{Guid.NewGuid():N}", null, "System", null, null,
                        CounterpartyDocumentRoleV1.IdempotencyKey(command.Source, command.SourceDocumentId, command.PartyId, command.Roles)));
            }
            finally { http.HttpContext = previous; }
        }
        var firstApprover = Guid.NewGuid().ToString("D");
        var secondApprover = Guid.NewGuid().ToString("D");
        var first = await AddAsync(For(party), firstApprover);
        Assert.Equal((CounterpartyDocumentRoleOutcomeV1.Added, PartyRole.Customer | PartyRole.Supplier, false), (first.Outcome, first.RolesAfter, first.IsReplay));
        // A (26 Dec): a second, DIFFERENT approver of the same document (and a revision approval) finds the role there and returns calmly.
        var second = await AddAsync(For(party), secondApprover);
        Assert.Equal((CounterpartyDocumentRoleOutcomeV1.AlreadyHeld, PartyRole.Customer | PartyRole.Supplier), (second.Outcome, second.RolesAfter));
        var revision = await AddAsync(For(party), firstApprover);
        Assert.Equal(CounterpartyDocumentRoleOutcomeV1.AlreadyHeld, revision.Outcome);
        // A revision that moves the document to another cari adds the role THERE and never removes it from the first.
        var moved = await CreatePartyAsync("SENTETIK revision cari");
        var toNew = await AddAsync(For(moved), secondApprover);
        Assert.Equal((CounterpartyDocumentRoleOutcomeV1.Added, PartyRole.Customer | PartyRole.Supplier), (toNew.Outcome, toNew.RolesAfter));
        Assert.Equal(3, await test.ScalarAsync<int>("SELECT Roles FROM counterparty.CompanyPartyAccounts WHERE PartyId=@Party", party));
        Assert.Equal(3, await test.ScalarAsync<int>("SELECT Roles FROM counterparty.CompanyPartyAccounts WHERE PartyId=@Party", moved));
        foreach (var cari in new[] { party, moved })
            Assert.Equal(1, await test.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType=N'counterparty.company-account.roles.added.v1' AND JSON_VALUE(AfterJson,'$.PartyId')=CONVERT(nvarchar(36),@Party) AND JSON_VALUE(AfterJson,'$.Automatic')='true'", cari));
    }

    [SqlServerFact]
    public async Task Concurrent_document_roles_on_one_cari_both_land_audited_once_and_a_stored_receipt_never_hides_a_missing_role()
    {
        await using var test = new TaxTest(); using var maker = test.Client();
        async Task<Guid> CreateSupplierAsync(string name)
        {
            NewKey(maker);
            using var created = await maker.PostAsJsonAsync("/api/v1/counterparties",
                new CreateCounterparty(PartyKind.LegalEntity, name, null, PartyRole.Supplier));
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            using var json = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
            return json.RootElement.GetProperty("id").GetGuid();
        }
        async Task<CounterpartyDocumentRoleResultV1> AddAsync(AddCounterpartyRolesFromDocumentV1 command)
        {
            await using var scope = test.Factory.Services.CreateAsyncScope();
            var approver = Guid.NewGuid().ToString("D");
            var http = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
            var previous = http.HttpContext;
            http.HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity([
                    new Claim(GoymenClaimTypes.UserId, approver),
                    new Claim(GoymenClaimTypes.CompanyAccess, TestCompanyIds.CompanyA.ToString("D"))], "SyntheticDocumentApprover")),
            };
            try
            {
                scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(TestCompanyIds.CompanyA);
                return await scope.ServiceProvider.GetRequiredService<ICounterpartyDocumentRoleWriterV1>().AddRolesFromDocumentAsync(command,
                    new CounterpartyCommandMetadata(TestCompanyIds.CompanyA, approver, $"doc-role-{Guid.NewGuid():N}", null, "System", null, null,
                        CounterpartyDocumentRoleV1.IdempotencyKey(command.Source, command.SourceDocumentId, command.PartyId, command.Roles)));
            }
            finally { http.HttpContext = previous; }
        }
        AddCounterpartyRolesFromDocumentV1 Sale(Guid cari, Guid doc) => new(cari, PartyRole.Customer,
            CounterpartyDocumentRoleSourceV1.SalesOrderApproved, doc, "sales.orders.approve", ["SENTETIK_ROLE"]);
        AddCounterpartyRolesFromDocumentV1 Tolling(Guid cari, Guid doc) => new(cari, PartyRole.Tolling | PartyRole.Supplier,
            CounterpartyDocumentRoleSourceV1.TollingOrderApproved, doc, "sales.tolling-orders.approve", ["SENTETIK_ROLE"]);

        // inceleme (26 Dec): a supplier cari; a sales approval adds Customer while a tolling approval adds Tolling at the same
        // moment. Several caris race so the account version really collides; every one ends with all three roles.
        var caris = new List<(Guid Party, Guid SaleDoc, Guid TollingDoc)>();
        for (var i = 0; i < 6; i++) caris.Add((await CreateSupplierAsync($"SENTETIK race cari {i}"), Guid.NewGuid(), Guid.NewGuid()));
        var raced = await Task.WhenAll(caris.SelectMany(c => new[] { AddAsync(Sale(c.Party, c.SaleDoc)), AddAsync(Tolling(c.Party, c.TollingDoc)) }));
        Assert.All(raced, r => Assert.Equal(CounterpartyDocumentRoleOutcomeV1.Added, r.Outcome));
        foreach (var (party, saleDoc, tollingDoc) in caris)
        {
            Assert.Equal(7, await test.ScalarAsync<int>("SELECT Roles FROM counterparty.CompanyPartyAccounts WHERE PartyId=@Party", party));
            // A replay of either document finds its role there and returns calmly; it never answers Added from a receipt.
            var saleAgain = await AddAsync(Sale(party, saleDoc));
            Assert.Equal((CounterpartyDocumentRoleOutcomeV1.AlreadyHeld, PartyRole.Customer | PartyRole.Supplier | PartyRole.Tolling),
                (saleAgain.Outcome, saleAgain.RolesAfter));
            Assert.Equal(CounterpartyDocumentRoleOutcomeV1.AlreadyHeld, (await AddAsync(Tolling(party, tollingDoc))).Outcome);
            // Each addition is audited once, a retried one included.
            Assert.Equal(2, await test.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType=N'counterparty.company-account.roles.added.v1' AND JSON_VALUE(AfterJson,'$.PartyId')=CONVERT(nvarchar(36),@Party)", party));
        }

        // A stored receipt is not enough: when the role is missing from the account (an older lost attempt), the replay adds
        // it and does not answer from the receipt alone.
        var (lost, lostDoc, _) = caris[0];
        Assert.Equal(1, await test.ScalarAsync<int>("UPDATE counterparty.CompanyPartyAccounts SET Roles = 6, Version = Version + 1 WHERE PartyId=@Party; SELECT @@ROWCOUNT;", lost));
        var readded = await AddAsync(Sale(lost, lostDoc));
        Assert.Equal((CounterpartyDocumentRoleOutcomeV1.Added, false), (readded.Outcome, readded.IsReplay));
        Assert.Equal(7, await test.ScalarAsync<int>("SELECT Roles FROM counterparty.CompanyPartyAccounts WHERE PartyId=@Party", lost));
        // Twelve documents, twelve succeeded receipts; a lost race left no stored conflict under any document's key.
        Assert.Equal((12, 0), (
            await test.ScalarAsync<int>("SELECT COUNT(*) FROM [idempotency].[CommandExecutions] WHERE [CompanyId]=@Company AND [CommandName]=@Command AND [Outcome]=N'Succeeded';", Guid.Empty, commandName: CounterpartyDocumentRoleV1.CommandName),
            await test.ScalarAsync<int>("SELECT COUNT(*) FROM [idempotency].[CommandExecutions] WHERE [CompanyId]=@Company AND [CommandName]=@Command AND [Outcome]<>N'Succeeded';", Guid.Empty, commandName: CounterpartyDocumentRoleV1.CommandName)));
    }
}
