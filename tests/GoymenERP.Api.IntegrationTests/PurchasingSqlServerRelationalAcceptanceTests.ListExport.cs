using System.Net;
using GoymenERP.Api.Security;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Identity.Domain.Assignments;
using GoymenERP.Modules.Identity.Domain.Roles;
using GoymenERP.Modules.Identity.Domain.Users;
using GoymenERP.Modules.Identity.Infrastructure.Persistence;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// AG-039 (KLN-D152): the purchase requests and orders as files on real SQL Server and with real grants: who may not read purchase
/// prices gets a file without the price column. The supplier's name comes from a synthetic Cari answer. SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class PurchasingSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Purchase_requests_and_orders_leave_with_their_filters_and_the_price_column_only_under_the_price_right()
    {
        await using var run = await Run.StartAsync(configureHost: services =>
            services.AddScoped<IPurchasingSupplierDisplaySourceV1, SyntheticSupplierNames>());
        const string requests = "/api/v1/purchasing/requests/export?format=csv";
        const string orders = "/api/v1/purchasing/orders/export?format=csv";
        var priced = await GrantReaderAsync(run, TestUsers.CompanyA, CompanyA, ErpPermissions.PurchasingOrdersRead, ErpPermissions.PurchasingOrdersPriceRead);
        var plain = await GrantReaderAsync(run, TestUsers.CompanyAViewer, CompanyA, ErpPermissions.PurchasingOrdersRead);
        await GrantReaderAsync(run, TestUsers.CompanyB, CompanyB, ErpPermissions.PurchasingOrdersRead, ErpPermissions.PurchasingOrdersPriceRead);

        // One order each: a representative's file, like the screen, carries the records of its own reader.
        var supplier = Owners.For(CompanyA);
        var ids = new Dictionary<string, (Guid Request, Guid Order)>();
        await using (var scope = run.Store(CompanyA))
        {
            foreach (var actor in new[] { priced, plain })
            {
                var request = Request(supplier, 10m, actor);
                await scope.Store.StoreRequestAsync(run.Envelope($"x-r-{actor}", actor: actor), Hash($"r-{actor}"), Day, () => request, VersionsOf(request));
                var order = Order(supplier, null, null, 10m);
                await scope.Store.StoreOrderAsync(run.Envelope($"x-o-{actor}", actor: actor), Hash($"o-{actor}"), supplier.Account, Day, () => order, VersionsOf(order));
                ids[actor] = (request.Id, order.Id);
            }
        }

        const string head = "Sipariş (teknik referans),Sipariş,Durum,";
        const string tail = "Tedarikçi kodu,Tedarikçi,İş tarihi,Satır,Sipariş kg,Kabul,Güncellendi";
        using (var client = run.Factory.CreateClientFor(TestUsers.CompanyA, CompanyA))
        {
            var file = await ListExportEvidence.CsvAsync(client, orders + $"&status=Draft&supplierPartyId={supplier.Party:D}");
            Assert.Equal(head + "Fiyat bekliyor," + tail, file[0]);
            Assert.Contains(",Taslak,Evet,SENTETIK-1,SENTETIK Tedarikçi,", Row(file, ids[priced].Order), StringComparison.Ordinal);
            Assert.Single(await ListExportEvidence.CsvAsync(client, orders + $"&supplierPartyId={Guid.NewGuid():D}"));
            Assert.Contains(",Taslak,", Row(await ListExportEvidence.CsvAsync(client, requests + "&status=Draft"), ids[priced].Request), StringComparison.Ordinal);
            Assert.Single(await ListExportEvidence.CsvAsync(client, requests + "&status=Approved"));
            await ListExportEvidence.RefusedAsync(client, orders + "&supplierPartyId=x", HttpStatusCode.BadRequest);
            await ListExportEvidence.RefusedAsync(client, orders + "&status=x", HttpStatusCode.BadRequest);
        }

        using (var client = run.Factory.CreateClientFor(TestUsers.CompanyAViewer, CompanyA))
        {
            var file = await ListExportEvidence.CsvAsync(client, orders);
            Assert.Equal(head + tail, file[0]);
            Assert.Contains(",Taslak,SENTETIK-1,", Row(file, ids[plain].Order), StringComparison.Ordinal);
            Assert.DoesNotContain("iyat", string.Join('\n', file), StringComparison.Ordinal);
        }

        using (var client = run.Factory.CreateClientFor(TestUsers.CompanyB, CompanyB))
        {
            Assert.Single(await ListExportEvidence.CsvAsync(client, orders));
            Assert.Single(await ListExportEvidence.CsvAsync(client, requests));
        }

        // The record names the columns that left: the price column is in the first person's file, never in the second's.
        var records = (await ListExportEvidence.RecordsAsync(run.Factory.DatabaseConnectionString)).Where(record => record.List == "list.satin-alma-siparisleri").ToArray();
        Assert.Equal([true, true, false, true], records.Select(record => record.Columns.Contains("pricePending", StringComparison.Ordinal)));
    }

    private static string Row(string[] file, Guid id) => Assert.Single(file, line => line.StartsWith(id.ToString("D"), StringComparison.Ordinal));

    private static async Task<string> GrantReaderAsync(Run run, string developmentUser, Guid company, params string[] permissions)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        var actor = (await context.ExternalIdentities.SingleOrDefaultAsync(x => x.Issuer == BootstrapIdentityOptions.Issuer && x.Subject == developmentUser))?.UserId;
        if (actor is null)
        {
            actor = Guid.NewGuid();
            context.Users.Add(new UserAccount(actor.Value, "SENTETIK Purchasing reader", null));
            context.ExternalIdentities.Add(new ExternalIdentityLink(Guid.NewGuid(), actor.Value, BootstrapIdentityOptions.Issuer, developmentUser));
        }

        var role = new RoleDefinition(Guid.NewGuid(), $"PUR-X-{Guid.NewGuid():N}", "SENTETIK Purchasing reader", true);
        foreach (var permission in permissions) role.AddPermission(permission);
        var assignment = new RoleAssignment(Guid.NewGuid(), actor.Value, role.Id, company, DateTimeOffset.UtcNow.AddMinutes(-1), null, approvedByUserId: null);
        assignment.AddScope(AccessScopeType.Company, company);
        context.Roles.Add(role);
        context.RoleAssignments.Add(assignment);
        await context.SaveChangesAsync();
        return actor.Value.ToString("D");
    }

    private sealed class SyntheticSupplierNames : IPurchasingSupplierDisplaySourceV1
    {
        public Task<PurchasingSupplierDisplayBatchAnswerV1> GetAuthorizedBatchAsync(PurchasingSupplierDisplayBatchRequestV1 request, CancellationToken cancellationToken = default) =>
            Task.FromResult(new PurchasingSupplierDisplayBatchAnswerV1(PurchasingSupplierDisplayBatchOutcomeV1.Success,
                [.. request.PartyIds.Select(id => new PurchasingSupplierDisplayV1(id, "SENTETIK-1", "SENTETIK Tedarikçi", null))]));
    }
}
