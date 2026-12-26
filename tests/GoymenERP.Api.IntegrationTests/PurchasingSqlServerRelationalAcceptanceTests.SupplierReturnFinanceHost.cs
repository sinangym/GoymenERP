using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using GoymenERP.Api.FinanceRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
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
/// AG-080 live blocker (SENTETIK): the normal host binds <see cref="IPurchaseSupplierReturnFinancePortV1"/>, so a finalised supplier
/// return invoice reaches Finance's acceptance over the real HTTP routes, with the real Purchasing service, the real host
/// authority (<c>purchasing.supplier-return-invoices.finalize</c>) and real SQL. Nothing is replaced on the host. The purchase
/// invoice is 4 units, 160,000.00 net, 16,000.00 VAT, 8,000.00 withheld: 168,000.00 payable in two installments (30,000.00 and
/// 138,000.00); one unit goes back: 42,000.00.
/// </summary>
public sealed partial class PurchasingSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task AG080_the_host_hands_a_finalised_supplier_return_to_Finance_once_with_Finances_own_refusal_codes()
    {
        await using var run = await Run.StartAsync();
        await MigrateBridgeFinanceAsync(run);
        var maker = Guid.Parse("20000000-0000-0000-0000-000000000003");
        var checker = Guid.Parse("20000000-0000-0000-0000-000000000001");
        await GrantAsync(maker, PurchaseIncomingInvoicePermissionNamesV1.Read, PurchasingPermissionManifestV1.OrdersPriceRead,
            PurchaseSupplierReturnInvoicePermissionNamesV1.Prepare, PurchaseSupplierReturnInvoicePermissionNamesV1.Approve,
            PurchaseSupplierReturnInvoicePermissionNamesV1.Finalize);
        await GrantAsync(checker, PurchaseIncomingInvoicePermissionNamesV1.Read, PurchasingPermissionManifestV1.OrdersPriceRead,
            PurchaseSupplierReturnInvoicePermissionNamesV1.Approve);

        var receipt = await SeedReturnInvoiceCostReceiptAsync(run, 5m);
        var original = await StoreReturnCostInvoiceAsync(run, receipt, 4m, 160000m, vat: 16000m, withholding: 8000m);
        var returned = await StoreRecordedReturnAsync(run, receipt, 1m, 1.25m);
        await AcknowledgeOriginalAsync(run, original.Id);
        const string latest = " FROM purchasing.IncomingInvoiceRevisions WHERE InvoiceId = @id ORDER BY Version DESC";
        var admittedVersion = await run.ScalarAsync<long>("SELECT TOP (1) CAST(JSON_VALUE(SnapshotJson, '$.finalizedVersion') AS bigint)" + latest,
            ("@id", original.Id));
        var items = await AdmitBridgeAsync(run, original.Id, admittedVersion.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "30000.00", "138000.00");
        var fixture = new BridgeFixture(original, returned, items[1]);
        Assert.Equal((PurchaseSupplierReturnPendingStatesV1.Amount, 42000m),
            ((await PendingAsync(run, original.Id)).State, (await PendingAsync(run, original.Id)).PendingPayable));
        Assert.Null(await InvoiceCapAsync(run, fixture, "126000.00"));
        Assert.Equal(FinanceSupplierReturnPaymentCap.ExceedsCode, await InvoiceCapAsync(run, fixture, "126000.01"));

        using var preparer = HostClient(TestUsers.GroupAdmin, CompanyA);
        using var approver = HostClient(TestUsers.CompanyA, CompanyA);
        const string path = PurchaseSupplierReturnInvoiceWireV1.Path;
        var draft = await HostCommandAsync(preparer, path, new
        {
            originalInvoiceId = original.Id,
            lines = new[] { new { originalInvoiceLineId = original.Lines[0].Id, shares = new[] { new { supplierReturnId = returned.ReturnId,
                supplierReturnLineId = returned.ReturnLineId, quantity = "1", quantityKg = "1.25" } } } },
        }, "fin-create");
        var priced = await HostCommandAsync(preparer, At(draft, "/pricing"), new { expectedVersion = Version(draft) }, "fin-pricing");
        Assert.Equal("42000.00", priced.GetProperty("amounts").GetProperty("payable").GetString());
        var approved = await HostCommandAsync(approver, At(draft, "/approval"), new { expectedVersion = Version(priced) }, "fin-approval");

        // Finance's own installment read, through the bound port: nearest due first, the return is partial so a choice is allowed.
        var prefill = await HostGetAsync(preparer, At(draft, "/finance-installments"));
        Assert.True(prefill.GetProperty("selectionAllowed").GetBoolean());
        Assert.Equal((42000m, 0m), (decimal.Parse(prefill.GetProperty("appliedAmount").GetString()!, System.Globalization.CultureInfo.InvariantCulture),
            decimal.Parse(prefill.GetProperty("dueFromSupplierAmount").GetString()!, System.Globalization.CultureInfo.InvariantCulture)));
        Assert.Equal(2, prefill.GetProperty("installments").GetArrayLength());

        // A choice Finance refuses: its FIRST issue code reaches Purchasing unchanged and nothing is written in Finance.
        object Official() => new { documentNo = "SENTETIK-IADE-FIN", documentDate = "2026-12-22", ettn = (string?)null,
            lines = new[] { new { lineId = approved.GetProperty("lines")[0].GetProperty("id").GetGuid(), quantity = "1", net = "40000.00",
                vat = "4000.00", withholding = "2000.00" } } };
        var (finalized, outcome, reason) = await HostFinanceCommandAsync(preparer, At(draft, "/finalization"), new
        {
            expectedVersion = Version(approved), official = Official(),
            allocations = new[] { new { openItemId = items[0], amount = "42000.00" } },
        }, "fin-finalization");
        Assert.Equal(("FinancePending", "refused", "finance_customer_return_allocation_exceeds_open_amount"), (Status(finalized), outcome, reason));
        Assert.StartsWith(PurchaseSupplierReturnFinanceAnswerV1.InstallmentRefusalPrefix, reason, StringComparison.Ordinal);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CustomerReturnCredits"));

        // The answer of the accepted offer is lost: Finance accepts, Purchasing does not hear it (the adapter is called directly with
        // the exact offer Purchasing makes for the new choice). The retry over HTTP then gets Finance's stored answer: one credit.
        var choice = new[] { new { openItemId = items[0], amount = "30000.00" }, new { openItemId = items[1], amount = "12000.00" } };
        var lost = await DirectOfferAsync(run, Guid.Parse(draft.GetProperty("id").GetString()!), choice.Select(x => (x.openItemId, x.amount)).ToArray());
        Assert.Equal(PurchaseInvoiceFinanceAdmissionOutcomeV1.Admitted, lost.Outcome);
        var (admitted, admittedOutcome, _) = await HostFinanceCommandAsync(preparer, At(draft, "/finance-admission"),
            new { expectedVersion = Version(finalized), allocations = choice }, "fin-admission");
        Assert.Equal(("FinanceAccepted", "admitted"), (Status(admitted), admittedOutcome));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CustomerReturnCredits WHERE DocumentId = @d "
            + "AND SourceKind = 'official.supplier-return-invoice.v1' AND AmountText = N'42000.00'", ("@d", draft.GetProperty("id").GetGuid())));
        Assert.Equal("0.00|126000.00", await run.ScalarAsync<string>("SELECT STRING_AGG(CAST(CAST(OutstandingAmountText AS decimal(19, 2)) AS nvarchar(32)), '|') WITHIN GROUP (ORDER BY CAST(OriginalAmountText AS decimal(19, 2))) "
            + "FROM finance.OpenItems WHERE SourceId = @i", ("@i", original.Id)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType = 'finance.supplier-return-credits.accepted.v2' "
            + "AND PermissionCode = N'purchasing.supplier-return-invoices.finalize'"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.MoneyEvents"));

        // The same document under the refused (other) choice is Finance's identity conflict, reported with its exact code.
        var conflict = await DirectOfferAsync(run, draft.GetProperty("id").GetGuid(), [(items[0], "42000.00")], earlierChoice: 0);
        Assert.Equal((PurchaseInvoiceFinanceAdmissionOutcomeV1.Refused, PurchaseSupplierReturnFinanceAnswerV1.AcceptedWithOtherContent),
            (conflict.Outcome, conflict.Reason));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CustomerReturnCredits"));

        // Purchasing has learned the acceptance: nothing waits; the payable is 126,000.00 and the cap is exactly that.
        Assert.Equal(PurchaseSupplierReturnPendingStatesV1.None, (await PendingAsync(run, original.Id)).State);
        Assert.Null(await InvoiceCapAsync(run, fixture, "126000.00"));
        Assert.Equal(FinanceSupplierReturnPaymentCap.ExceedsCode, await InvoiceCapAsync(run, fixture, "126000.01"));

        HttpClient HostClient(string user, Guid company)
        {
            var client = run.Factory.CreateClientFor(user, company);
            client.DefaultRequestHeaders.Remove("Idempotency-Key");
            return client;
        }

        static string At(JsonElement invoice, string step = "") => $"{path}/{invoice.GetProperty("id").GetGuid():D}{step}";
        static string Version(JsonElement invoice) => invoice.GetProperty("version").GetString()!;
        static string Status(JsonElement invoice) => invoice.GetProperty("status").GetString()!;

        async Task GrantAsync(Guid user, params string[] permissions)
        {
            // A disposable database only; not a production grant.
            await using var scope = run.Factory.Services.CreateAsyncScope();
            var identity = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            if (!await identity.Users.AnyAsync(item => item.Id == user)) identity.Users.Add(new UserAccount(user, "SENTETIK iade faturası", null));
            var role = new RoleDefinition(Guid.NewGuid(), $"SENTETIK-FRINV-{Guid.NewGuid():N}", "Disposable return invoice test role", true);
            foreach (var permission in permissions) role.AddPermission(permission);
            var assignment = new RoleAssignment(Guid.NewGuid(), user, role.Id, CompanyA, DateTimeOffset.UtcNow.AddMinutes(-1), null, approvedByUserId: null);
            assignment.AddScope(AccessScopeType.Company, CompanyA);
            identity.Roles.Add(role); identity.RoleAssignments.Add(assignment);
            await identity.SaveChangesAsync();
        }

        // The exact offer Purchasing makes for a stored choice (its key included), sent straight to the bound adapter as the maker.
        async Task<PurchaseSupplierReturnFinanceAnswerV1> DirectOfferAsync(Run host, Guid document, (Guid OpenItemId, string Amount)[] allocations,
            int? earlierChoice = null)
        {
            await using var scope = host.Factory.Services.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
            var snapshot = await scope.ServiceProvider.GetRequiredService<IPurchaseSupplierReturnInvoiceStoreV1>().FindAsync(document);
            var invoice = PurchaseSupplierReturnInvoice.Restore(snapshot!);
            var offer = PurchaseSupplierReturnFinanceOfferV1.From(invoice, maker.ToString("D"), $"SENTETIK-lost-{Guid.NewGuid():N}", null, earlierChoice);
            if (earlierChoice is null)
                offer = offer with
                {
                    Allocations = [.. allocations.Select(item => new PurchaseSupplierReturnInvoiceAllocationV1(item.OpenItemId, item.Amount))],
                    IdempotencyKey = KeyOf(offer.ReturnInvoiceId, maker.ToString("D"), allocations),
                };
            var adapter = new PurchasingSupplierReturnFinanceAdapterV1(
                BridgeAcceptance(host, maker.ToString("D")), BridgeInstallments());
            return await adapter.OfferAsync(offer);
        }
    }

    [SqlServerFact]
    public async Task AG080_Sinans_figures_480000_less_a_42000_supplier_return_leaves_438000_payable_end_to_end_on_the_host()
    {
        // kural own figures: a 480,000.00 purchase invoice (4 units at 120,000.00, no tax), 0.35 unit goes back = 42,000.00.
        await using var run = await Run.StartAsync();
        await MigrateBridgeFinanceAsync(run);
        var maker = Guid.Parse("20000000-0000-0000-0000-000000000003");
        var checker = Guid.Parse("20000000-0000-0000-0000-000000000001");
        await GrantFigureAsync(maker, PurchaseIncomingInvoicePermissionNamesV1.Read, PurchasingPermissionManifestV1.OrdersPriceRead,
            PurchaseSupplierReturnInvoicePermissionNamesV1.Prepare, PurchaseSupplierReturnInvoicePermissionNamesV1.Approve,
            PurchaseSupplierReturnInvoicePermissionNamesV1.Finalize);
        await GrantFigureAsync(checker, PurchaseIncomingInvoicePermissionNamesV1.Read, PurchasingPermissionManifestV1.OrdersPriceRead,
            PurchaseSupplierReturnInvoicePermissionNamesV1.Approve);
        var receipt = await SeedReturnInvoiceCostReceiptAsync(run, 4m); // 1 kg a unit, so the returned 0.35 unit is 0.35 kg.
        var original = await StoreReturnCostInvoiceAsync(run, receipt, 4m, 480000m, vat: 0m, withholding: 0m);
        var returned = await StoreRecordedReturnAsync(run, receipt, 0.35m, 0.35m);
        await AcknowledgeOriginalAsync(run, original.Id);
        var admittedVersion = await run.ScalarAsync<long>("SELECT TOP (1) CAST(JSON_VALUE(SnapshotJson, '$.finalizedVersion') AS bigint) "
            + "FROM purchasing.IncomingInvoiceRevisions WHERE InvoiceId = @id ORDER BY Version DESC", ("@id", original.Id));
        var items = await AdmitBridgeAsync(run, original.Id, admittedVersion.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "240000.00", "240000.00");
        var fixture = new BridgeFixture(original, returned, items[1]);
        Assert.Equal(42000m, (await PendingAsync(run, original.Id)).PendingPayable);

        // While the return waits: 438,000.00 passes, 438,000.01 is refused.
        Assert.Null(await InvoiceCapAsync(run, fixture, "438000.00"));
        Assert.Equal(FinanceSupplierReturnPaymentCap.ExceedsCode, await InvoiceCapAsync(run, fixture, "438000.01"));

        using var preparer = FigureClient(TestUsers.GroupAdmin);
        using var approver = FigureClient(TestUsers.CompanyA);
        const string path = PurchaseSupplierReturnInvoiceWireV1.Path;
        var draft = await HostCommandAsync(preparer, path, new
        {
            originalInvoiceId = original.Id,
            lines = new[] { new { originalInvoiceLineId = original.Lines[0].Id, shares = new[] { new { supplierReturnId = returned.ReturnId,
                supplierReturnLineId = returned.ReturnLineId, quantity = "0.35", quantityKg = "0.35" } } } },
        }, "fig-create");
        string At(string step = "") => $"{path}/{draft.GetProperty("id").GetGuid():D}{step}";
        var priced = await HostCommandAsync(preparer, At("/pricing"), new { expectedVersion = draft.GetProperty("version").GetString() }, "fig-pricing");
        Assert.Equal("42000.00", priced.GetProperty("amounts").GetProperty("payable").GetString());
        var approved = await HostCommandAsync(approver, At("/approval"), new { expectedVersion = priced.GetProperty("version").GetString() }, "fig-approval");
        var (finalized, outcome, _) = await HostFinanceCommandAsync(preparer, At("/finalization"), new
        {
            expectedVersion = approved.GetProperty("version").GetString(),
            official = new { documentNo = "SENTETIK-IADE-438", documentDate = "2026-12-22", ettn = (string?)null,
                lines = new[] { new { lineId = approved.GetProperty("lines")[0].GetProperty("id").GetGuid(), quantity = "0.35", net = "42000.00",
                    vat = "0.00", withholding = "0.00" } } },
            allocations = new[] { new { openItemId = items[0], amount = "42000.00" } },
        }, "fig-finalization");
        Assert.Equal(("FinanceAccepted", "admitted"), (finalized.GetProperty("status").GetString(), outcome));

        // Accepted once: the payable is 198,000.00 + 240,000.00 = 438,000.00; nothing waits; the same limit holds.
        Assert.Equal("198000.00|240000.00", await run.ScalarAsync<string>("SELECT STRING_AGG(CAST(CAST(OutstandingAmountText AS decimal(19, 2)) "
            + "AS nvarchar(32)), '|') WITHIN GROUP (ORDER BY CAST(OutstandingAmountText AS decimal(19, 2))) FROM finance.OpenItems WHERE SourceId = @i",
            ("@i", original.Id)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CustomerReturnCredits WHERE AmountText = N'42000.00'"));
        Assert.Equal(PurchaseSupplierReturnPendingStatesV1.None, (await PendingAsync(run, original.Id)).State);
        Assert.Null(await InvoiceCapAsync(run, fixture, "438000.00"));
        Assert.Equal(FinanceSupplierReturnPaymentCap.ExceedsCode, await InvoiceCapAsync(run, fixture, "438000.01"));

        HttpClient FigureClient(string user)
        {
            var client = run.Factory.CreateClientFor(user, CompanyA);
            client.DefaultRequestHeaders.Remove("Idempotency-Key");
            return client;
        }

        async Task GrantFigureAsync(Guid user, params string[] permissions)
        {
            // A disposable database only; not a production grant.
            await using var scope = run.Factory.Services.CreateAsyncScope();
            var identity = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            if (!await identity.Users.AnyAsync(item => item.Id == user)) identity.Users.Add(new UserAccount(user, "SENTETIK iade faturası", null));
            var role = new RoleDefinition(Guid.NewGuid(), $"SENTETIK-FIG-{Guid.NewGuid():N}", "Disposable return invoice test role", true);
            foreach (var permission in permissions) role.AddPermission(permission);
            var assignment = new RoleAssignment(Guid.NewGuid(), user, role.Id, CompanyA, DateTimeOffset.UtcNow.AddMinutes(-1), null, approvedByUserId: null);
            assignment.AddScope(AccessScopeType.Company, CompanyA);
            identity.Roles.Add(role); identity.RoleAssignments.Add(assignment);
            await identity.SaveChangesAsync();
        }
    }

    /// <summary>Purchasing's key for a stored choice: the document and a hash of the actor and the choice, in the same JSON shape.</summary>
    private static string KeyOf(Guid document, string actorId, (Guid OpenItemId, string Amount)[] allocations)
    {
        var chosen = allocations.Select(item => new PurchaseSupplierReturnInvoiceAllocationV1(item.OpenItemId, item.Amount)).ToArray();
        var choice = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(
            JsonSerializer.Serialize(new { actorId, allocations = (IReadOnlyList<PurchaseSupplierReturnInvoiceAllocationV1>?)chosen }))));
        return $"supplier-return-invoice:{document:N}:{choice}";
    }

    /// <summary>Finance's acceptance service as the host composes it, with the owner's grant answer for the maker (SENTETIK).</summary>
    private static IFinanceInvoiceAcceptancePortV2 BridgeAcceptance(Run run, string actor)
    {
        var (company, collector) = BridgeCompany();
        var database = BridgeFinance(run, company, collector);
        var user = new ReturnCostUser(actor, CompanyA);
        var authority = new GoymenERP.Api.Shell.FinanceInvoiceAcceptanceAuthority(Granted([]), company, user);
        return new FinanceInvoiceAcceptanceService(database, company, user, authority, collector,
            new FinanceAuditEnvelope(GoymenERP.BuildingBlocks.Security.ErpPermissions.SalesReturnsFinalize, authority.RoleCodes, "Web"),
            TimeProvider.System);
    }

    private static IFinanceCustomerReturnInstallmentReadPortV2 BridgeInstallments() => new NoInstallments();

    private sealed class NoInstallments : IFinanceCustomerReturnInstallmentReadPortV2
    {
        public Task<FinanceCustomerReturnInstallmentPrefillV2> ReadAsync(FinanceContext context, FinanceCustomerReturnInstallmentQueryV2 query,
            CancellationToken cancellationToken) => throw new InvalidOperationException("SENTETIK: not asked in this test.");

        // Birlesim: A2's AG-176.1 member of the port; this host test never reads an accepted return either.
        public Task<FinanceCustomerReturnAcceptedV2> ReadAcceptedAsync(FinanceContext context, Guid documentId,
            CancellationToken cancellationToken) => throw new InvalidOperationException("SENTETIK: not asked in this test.");
    }

    private static async Task<JsonElement> HostGetAsync(HttpClient client, string url)
    {
        using var response = await client.GetAsync(url);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{url}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<JsonElement> HostCommandAsync(HttpClient client, string url, object body, string key) =>
        (await HostFinanceCommandAsync(client, url, body, key)).Invoice;

    private static async Task<(JsonElement Invoice, string? Outcome, string? Reason)> HostFinanceCommandAsync(HttpClient client, string url,
        object body, string key)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body) };
        request.Headers.Add("Idempotency-Key", key);
        using var response = await client.SendAsync(request);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{key}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        var answer = await response.Content.ReadFromJsonAsync<JsonElement>();
        return (answer.GetProperty("invoice"), answer.TryGetProperty("financeOutcome", out var outcome) ? outcome.GetString() : null,
            answer.TryGetProperty("financeReason", out var reason) ? reason.GetString() : null);
    }
}
