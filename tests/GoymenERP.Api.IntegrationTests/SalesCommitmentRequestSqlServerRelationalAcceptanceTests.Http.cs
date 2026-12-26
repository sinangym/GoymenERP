using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using GoymenERP.Api.Security;
using GoymenERP.Modules.Identity.Domain.Assignments;
using GoymenERP.Modules.Identity.Domain.Roles;
using GoymenERP.Modules.Identity.Domain.Users;
using GoymenERP.Modules.Identity.Infrastructure.Persistence;
using GoymenERP.Modules.Product.Application.Contracts;
using GoymenERP.Modules.Sales.Application;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain.SalesContracts;
using GoymenERP.Modules.Sales.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// A5 / S32 against a REAL SQL Server and the REAL host
/// composition, with no test-only registration: AddSalesModule registers the bağlantı and shipment request services itself. Real routes, real services, real Sales store, real grants: the record answers 201 with its Location, a bind 200 and
/// its replay the replay headers; the commitment read shows 100 t committed, 20 t determined, 80 t undetermined; a shipment request
/// is recorded and read back; another company's user reads 404 and a user without the grant 403, both code-less. The host also
/// resolves the verified shipped-quantity conversion over its Product card conversion. SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class SalesCommitmentRequestSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A5_the_bagglanti_and_shipment_request_routes_work_end_to_end_through_the_real_services_and_store_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        using (var composition = run.Factory.Services.CreateScope())
        {
            // The real host composes the re-checks and the same-transaction releases (S16/S29/S31/A11) and the request read port
            // Logistics asks when an instruction line names a request (S29).
            composition.ServiceProvider.GetRequiredService<GoymenERP.BuildingBlocks.Multitenancy.ICompanyContext>().Set(Company);
            Assert.True(composition.ServiceProvider.GetRequiredService<GoymenERP.Modules.Sales.Application.SalesDraftService>().HasRevisionRequestFit);
            Assert.NotNull(composition.ServiceProvider.GetService<ISalesShipmentRequestReadPortV1>());
        }

        var party = Guid.NewGuid();
        var account = Guid.NewGuid();
        var draft = await run.ApprovedDraftAsync("a5-http", party, account, "30");
        var line = Assert.Single(draft.Lines);
        var contractId = await ActiveContractAsync(run, party, account, "a5-http");
        await GrantAsync(run, TestUsers.CompanyA, Company, SalesPermissionManifestV1.ContractsWrite, SalesPermissionManifestV1.ContractsRead,
            SalesPermissionManifestV1.OrdersDeliveryScheduleWrite, SalesPermissionManifestV1.DraftsRead);
        using var client = run.Factory.CreateClientFor(TestUsers.CompanyA, Company);
        var commitmentPath = $"/api/v1/sales/contracts/{contractId:D}/commitment";

        using (var recorded = await client.SendAsync(Post(commitmentPath, $"{{\"unitId\":\"{KgUnit:D}\",\"quantity\":\"100\"}}", "a5-http-record")))
        {
            Assert.Equal(HttpStatusCode.Created, recorded.StatusCode);
            Assert.EndsWith(commitmentPath, recorded.Headers.Location!.ToString());
        }

        var bindBody = $"{{\"expectedVersion\":\"1\",\"orderId\":\"{draft.Id:D}\",\"orderLineId\":\"{line.Id:D}\",\"quantity\":\"20\"}}";
        using (var bound = await client.SendAsync(Post(commitmentPath + "/allocations", bindBody, "a5-http-bind")))
        {
            Assert.Equal(HttpStatusCode.OK, bound.StatusCode);
        }

        using (var replayed = await client.SendAsync(Post(commitmentPath + "/allocations", bindBody, "a5-http-bind")))
        {
            Assert.Equal(HttpStatusCode.OK, replayed.StatusCode);
            Assert.Equal("true", Assert.Single(replayed.Headers.GetValues("Idempotency-Replayed")));
        }

        var view = await client.GetFromJsonAsync<JsonElement>(commitmentPath);
        Assert.Equal(("100", "20", "80"), (view.GetProperty("committedQuantity").GetString(), view.GetProperty("allocatedQuantity").GetString(),
            view.GetProperty("productUndeterminedQuantity").GetString()));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM [sales].[ContractAllocationRevisions] WHERE [OrderLineId] = @l",
            ("@l", line.Id)));

        var requestPath = $"/api/v1/sales/drafts/{draft.Id:D}/lines/{line.Id:D}/shipment-requests";
        using (var requested = await client.SendAsync(Post(requestPath,
                   "{\"expectedVersion\":\"0\",\"quantity\":\"8\",\"requestedDate\":\"2026-12-22\"}", "a5-http-request")))
        {
            Assert.Equal(HttpStatusCode.OK, requested.StatusCode);
        }

        var requests = await client.GetFromJsonAsync<JsonElement>($"/api/v1/sales/drafts/{draft.Id:D}/shipment-requests");
        var ledger = Assert.Single(requests.GetProperty("lines").EnumerateArray());
        Assert.Equal(("8", "8"), (ledger.GetProperty("requestedQuantity").GetString(), ledger.GetProperty("openRequestedQuantity").GetString()));

        // Another company's user: not found (code-less); a user of the company without the grant: forbidden (code-less).
        await GrantAsync(run, TestUsers.CompanyB, TestCompanyIds.CompanyB, SalesPermissionManifestV1.ContractsRead);
        using var foreign = run.Factory.CreateClientFor(TestUsers.CompanyB, TestCompanyIds.CompanyB);
        using (var notFound = await foreign.GetAsync(commitmentPath))
        {
            Assert.Equal(HttpStatusCode.NotFound, notFound.StatusCode);
            Assert.DoesNotContain(contractId.ToString("D"), await notFound.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
        }

        using var viewer = run.Factory.CreateClientFor(TestUsers.CompanyAViewer, Company);
        using (var forbidden = await viewer.SendAsync(Post(commitmentPath + "/allocations", bindBody, "a5-http-forbidden")))
        {
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        }

        // The host resolves the verified conversion (A4 / S29) over its own Product card conversion.
        await using (var scope = run.Factory.Services.CreateAsyncScope())
        {
            Assert.NotNull(scope.ServiceProvider.GetService<IProductPurchaseUnitConversionV1>());
            Assert.IsType<SalesProductShippedQuantityConversion>(scope.ServiceProvider.GetRequiredService<ISalesShippedQuantityConversionPortV1>());
        }
    }

    private static HttpRequestMessage Post(string path, string json, string key)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        request.Headers.TryAddWithoutValidation("Idempotency-Key", key);
        return request;
    }

    /// <summary>An active contract of company A for the customer, through the real store, with no bağlantı yet.</summary>
    private static async Task<Guid> ActiveContractAsync(Run run, Guid party, Guid account, string key)
    {
        await using var scope = run.Scope();
        var contract = (await scope.Store.StoreContractAsync(run.Envelope($"{key}-contract", Seller, SalesPermissionManifestV1.ContractsWrite),
            Hash($"{key}-contract"), (number, now) => SalesContract.Create(Guid.NewGuid(), Company, number, party, account, Money(),
                new DateOnly(2026, 12, 1), null, [new SalesContractInstallmentInput(new DateOnly(2027, 1, 1), 1000m)], null, null, null,
                Seller, now), Audit)).Contract;
        Assert.Equal(SalesContractState.Active, contract.State);
        return contract.Id;
    }

    /// <summary>A fresh synthetic role of the given names for the development user in one company (company-wide scope).</summary>
    private static async Task GrantAsync(Run run, string developmentUser, Guid company, params string[] permissions)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        var link = await dbContext.ExternalIdentities.SingleOrDefaultAsync(x => x.Issuer == BootstrapIdentityOptions.Issuer && x.Subject == developmentUser);
        Guid actor;
        if (link is null)
        {
            actor = Guid.NewGuid();
            dbContext.Users.Add(new UserAccount(actor, "Synthetic A5 user", null));
            dbContext.ExternalIdentities.Add(new ExternalIdentityLink(Guid.NewGuid(), actor, BootstrapIdentityOptions.Issuer, developmentUser));
        }
        else
        {
            actor = link.UserId;
        }

        var roleId = Guid.NewGuid();
        var role = new RoleDefinition(roleId, $"A5-HTTP-{roleId:N}", "Synthetic A5 bağlantı role", true);
        foreach (var permission in permissions)
        {
            role.AddPermission(permission);
        }

        var assignment = new RoleAssignment(Guid.NewGuid(), actor, roleId, company, DateTimeOffset.UtcNow.AddMinutes(-1), null, approvedByUserId: null);
        assignment.AddScope(AccessScopeType.Company, company);
        dbContext.Roles.Add(role);
        dbContext.RoleAssignments.Add(assignment);
        await dbContext.SaveChangesAsync();
    }
}
