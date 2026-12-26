using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using GoymenERP.Modules.Identity.Domain.Assignments;
using GoymenERP.Modules.Identity.Domain.Roles;
using GoymenERP.Modules.Identity.Domain.Users;
using GoymenERP.Modules.Identity.Infrastructure.Persistence;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Returns;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// AG-080: all eleven operations over HTTP on the normal host, its own service, authority check and store on real SQL. Nothing is
/// replaced. The host binds the Finance port (Finance adapter); Finance never admitted this purchase invoice, so it refuses the
/// return with its own code and the finalised document waits for Finance.
/// </summary>
public sealed partial class PurchasingSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task The_real_host_takes_a_supplier_return_invoice_from_its_candidates_to_waiting_for_Finance_over_every_endpoint()
    {
        await using var run = await Run.StartAsync();
        var maker = Guid.Parse("20000000-0000-0000-0000-000000000003");
        var checker = Guid.Parse("20000000-0000-0000-0000-000000000001");
        await GrantAsync(maker, PurchaseIncomingInvoicePermissionNamesV1.Read, PurchasingPermissionManifestV1.OrdersPriceRead,
            PurchaseSupplierReturnInvoicePermissionNamesV1.Prepare, PurchaseSupplierReturnInvoicePermissionNamesV1.Approve,
            PurchaseSupplierReturnInvoicePermissionNamesV1.Finalize);
        await GrantAsync(checker, PurchaseIncomingInvoicePermissionNamesV1.Read, PurchasingPermissionManifestV1.OrdersPriceRead,
            PurchaseSupplierReturnInvoicePermissionNamesV1.Approve);

        var receipt = await SeedReturnInvoiceCostReceiptAsync(run, 5m);
        var original = await StoreReturnCostInvoiceAsync(run, receipt, 4m, 80m);
        var returned = await StoreRecordedReturnAsync(run, receipt, 3m, 3.75m);
        await AcknowledgeOriginalAsync(run, original.Id);

        using var preparer = Client(TestUsers.GroupAdmin, CompanyA);
        using var approver = Client(TestUsers.CompanyA, CompanyA);
        using var foreign = Client(TestUsers.CompanyB, CompanyB);
        const string path = PurchaseSupplierReturnInvoiceWireV1.Path;

        var candidate = Assert.Single((await GetAsync(preparer, $"{path}/candidates?originalInvoiceId={original.Id:D}")).GetProperty("items").EnumerateArray());
        Assert.Equal((returned.ReturnId, "3", "3.75"), (candidate.GetProperty("supplierReturnId").GetGuid(),
            candidate.GetProperty("quantity").GetString(), candidate.GetProperty("quantityKg").GetString()));
        var create = new
        {
            originalInvoiceId = original.Id,
            lines = new[] { new { originalInvoiceLineId = original.Lines[0].Id, shares = new[] { new { supplierReturnId = returned.ReturnId,
                supplierReturnLineId = returned.ReturnLineId, quantity = "3", quantityKg = "3.75" } } } },
        };
        await RefusedAsync(approver, path, create, "host-create-refused", HttpStatusCode.Forbidden, null);

        // A cancelled draft gives its goods back; the same key answers the same document.
        var first = await CommandAsync(preparer, path, create, "host-create-1");
        Assert.Equal(first.GetProperty("id").GetGuid(), (await CommandAsync(preparer, path, create, "host-create-1")).GetProperty("id").GetGuid());
        var cancelled = await CommandAsync(preparer, At(first, "/cancellation"), new { expectedVersion = Version(first), reason = "SENTETIK yanlış belge" }, "host-cancel");
        Assert.Equal("Cancelled", Status(cancelled));

        var draft = await CommandAsync(preparer, path, create, "host-create-2");
        var priced = await CommandAsync(preparer, At(draft, "/pricing"), new { expectedVersion = Version(draft) }, "host-pricing");
        var amounts = priced.GetProperty("amounts");
        Assert.Equal(("60.00", "1.50", "0.75", "60.75"), (Text(amounts, "net"), Text(amounts, "vat"), Text(amounts, "withholding"), Text(amounts, "payable")));
        await RefusedAsync(preparer, At(draft, "/approval"), new { expectedVersion = Version(priced) }, "host-own-approval", HttpStatusCode.Conflict,
            PurchaseSupplierReturnInvoice.MakerChecker);
        var approved = await CommandAsync(approver, At(draft, "/approval"), new { expectedVersion = Version(priced) }, "host-approval");
        Assert.Equal("Approved", Status(approved));

        object Official(string vat) => new { documentNo = "SENTETIK-IADE-HOST", documentDate = "2026-12-22", ettn = (string?)null,
            lines = new[] { new { lineId = approved.GetProperty("lines")[0].GetProperty("id").GetGuid(), quantity = "3", net = "60.00", vat, withholding = "0.75" } } };
        await RefusedAsync(preparer, At(draft, "/finalization"), new { expectedVersion = Version(approved), official = Official("1.51") }, "host-mismatch",
            HttpStatusCode.Conflict, PurchaseSupplierReturnInvoice.OfficialMismatch);
        var difference = await CommandAsync(preparer, At(draft, "/differences"), new { expectedVersion = Version(approved), official = Official("1.51"),
            reason = "SENTETIK tedarikçi farklı yuvarladı" }, "host-difference");
        Assert.Equal(("Approved", 1), (Status(difference), difference.GetProperty("differences").GetArrayLength()));
        using (var installments = await preparer.GetAsync(At(draft, "/finance-installments")))
            Assert.Equal(HttpStatusCode.Conflict, installments.StatusCode);

        var finalized = await CommandAsync(preparer, At(draft, "/finalization"), new { expectedVersion = Version(difference), official = Official("1.50") },
            "host-finalization", "refused");
        Assert.Equal("FinancePending", Status(finalized));
        var retried = await CommandAsync(preparer, At(draft, "/finance-admission"), new { expectedVersion = Version(finalized) }, "host-finance", "refused");
        Assert.Equal(("FinancePending", Version(finalized)), (Status(retried), Version(retried)));

        Assert.Equal("FinancePending", Status(await GetAsync(preparer, At(draft))));
        var listed = (await GetAsync(preparer, $"{path}?originalInvoiceId={original.Id:D}&status=FinancePending")).GetProperty("items");
        Assert.Equal(draft.GetProperty("id").GetGuid(), Assert.Single(listed.EnumerateArray()).GetProperty("id").GetGuid());
        using (var other = await foreign.GetAsync(At(draft))) Assert.Contains(other.StatusCode, new[] { HttpStatusCode.Forbidden, HttpStatusCode.NotFound });

        // Finance compares this version with the one it admitted; the invoice itself moved on with that acknowledgement.
        const string latest = " FROM purchasing.IncomingInvoiceRevisions WHERE InvoiceId = @id ORDER BY Version DESC";
        var admitted = await run.ScalarAsync<long>("SELECT TOP (1) CAST(JSON_VALUE(SnapshotJson, '$.finalizedVersion') AS bigint)" + latest, ("@id", original.Id));
        Assert.Equal(admitted + 1, await run.ScalarAsync<long>("SELECT TOP (1) Version" + latest, ("@id", original.Id)));
        Assert.Equal(admitted, await run.ScalarAsync<long>("SELECT CAST(JSON_VALUE(PayloadJson, '$.originalInvoiceVersion') AS bigint) "
            + "FROM purchasing.OutboxMessages WHERE AggregateId = @id AND EventType = @type",
            ("@id", draft.GetProperty("id").GetGuid()), ("@type", PurchaseSupplierReturnInvoiceFinalizedEventV1.EventType)));
        Assert.Equal(60.75m, (await PendingAsync(run, original.Id)).PendingPayable);

        // The waiting document is on the first page of the unfiltered list, newest first; a changed choice is refused over HTTP too.
        var unfiltered = (await GetAsync(preparer, path)).GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal((draft.GetProperty("id").GetGuid(), "FinancePending"), (unfiltered[0].GetProperty("id").GetGuid(), Status(unfiltered[0])));
        await RefusedAsync(preparer, At(draft, "/finance-admission"), new { expectedVersion = Version(finalized),
            allocations = new[] { new { openItemId = Guid.NewGuid(), amount = "60.75" } } }, "host-changed-choice", HttpStatusCode.Conflict,
            PurchaseSupplierReturnInvoice.InstallmentsFixed);

        HttpClient Client(string user, Guid company)
        {
            var client = run.Factory.CreateClientFor(user, company);
            client.DefaultRequestHeaders.Remove("Idempotency-Key");
            return client;
        }

        static string At(JsonElement invoice, string step = "") => $"{path}/{invoice.GetProperty("id").GetGuid():D}{step}";
        static string Version(JsonElement invoice) => Text(invoice, "version");
        static string Status(JsonElement invoice) => Text(invoice, "status");
        static string Text(JsonElement value, string name) => value.GetProperty(name).GetString()!;

        static async Task<JsonElement> GetAsync(HttpClient client, string url)
        {
            using var response = await client.GetAsync(url);
            Assert.True(response.StatusCode == HttpStatusCode.OK, $"{url}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
            return await response.Content.ReadFromJsonAsync<JsonElement>();
        }

        static async Task<JsonElement> CommandAsync(HttpClient client, string url, object body, string key, string? finance = null)
        {
            using var response = await PostAsync(client, url, body, key);
            Assert.True(response.StatusCode == HttpStatusCode.OK, $"{key}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
            var answer = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(finance, answer.TryGetProperty("financeOutcome", out var outcome) ? outcome.GetString() : null);
            return answer.GetProperty("invoice");
        }

        static async Task RefusedAsync(HttpClient client, string url, object body, string key, HttpStatusCode status, string? code)
        {
            using var response = await PostAsync(client, url, body, key);
            var text = await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode == status, $"{key}: {(int)response.StatusCode} {text}");
            if (code is not null) Assert.Contains(code, text, StringComparison.Ordinal);
        }

        static async Task<HttpResponseMessage> PostAsync(HttpClient client, string url, object body, string key)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body) };
            request.Headers.Add("Idempotency-Key", key);
            return await client.SendAsync(request);
        }

        // A disposable database only; not a production grant.
        async Task GrantAsync(Guid user, params string[] permissions)
        {
            await using var scope = run.Factory.Services.CreateAsyncScope();
            var identity = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            if (!await identity.Users.AnyAsync(item => item.Id == user)) identity.Users.Add(new UserAccount(user, "SENTETIK iade faturası", null));
            var role = new RoleDefinition(Guid.NewGuid(), $"SENTETIK-RINV-{Guid.NewGuid():N}", "Disposable return invoice test role", true);
            foreach (var permission in permissions) role.AddPermission(permission);
            var assignment = new RoleAssignment(Guid.NewGuid(), user, role.Id, CompanyA, DateTimeOffset.UtcNow.AddMinutes(-1), null, approvedByUserId: null);
            assignment.AddScope(AccessScopeType.Company, CompanyA);
            identity.Roles.Add(role); identity.RoleAssignments.Add(assignment);
            await identity.SaveChangesAsync();
        }
    }
}
