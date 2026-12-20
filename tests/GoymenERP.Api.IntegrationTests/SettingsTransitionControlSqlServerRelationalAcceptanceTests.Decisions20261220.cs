using System.Net;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// İP-08 / M3, seçenek kartı kararı (NEEDS-SINAN #1189 7885736810, 20 Aralık 2026 ~15.15 UTC M1–M3; M4 ~17.40 UTC) on a
/// REAL SQL Server and the real host — route mapping and 423 evidence: a stopped Party refuses the sales invoice
/// finalisation (M1, it admits the party open item in the same request) with 423 naming Party, while the production cost
/// recognition (M3, Stock) still reaches its owner; a stopped Stock refuses the cost recognition with 423 naming Stock while
/// the invoice finalisation reaches its owner; after both restarts each reaches its owner, which answers its own code-less
/// 404 for an unknown document (an answer the guard never gives). The documents are unknown ids (a finalisable sales invoice
/// needs Sales, Finance and master-data seeding that this host fixture does not offer), so the unchanged row counts below
/// only confirm the fixture stays empty; they are not discriminating evidence that nothing was written — the minimal host
/// (the handler is never reached) and the Inventory/Purchasing facts with real documents show that. Every grant and id is
/// SENTETIK.
/// </summary>
public sealed partial class SettingsCompanyPolicySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_stopped_party_refuses_the_invoice_finalisation_and_a_stopped_stock_the_cost_recognition_each_reaching_its_owner_when_open()
    {
        await using var run = await HostRun.StartAsync();
        var subject = await run.GrantAsync(TestUsers.CompanyA, CompanyA, SettingsTransitionPermissionsV1.StopManage);
        foreach (var permission in new[]
                 {
                     ErpPermissions.SalesInvoicesFinalize, ErpPermissions.SalesOrdersPriceRead, ErpPermissions.ManufacturingOrdersClose,
                     ErpPermissions.ManufacturingReportsRead,
                 })
        {
            await run.GrantAsync(TestUsers.CompanyA, CompanyA, permission);
        }

        using var manager = run.Client(subject, CompanyA);
        var invoicePath = $"/api/v1/sales/invoices/{Guid.NewGuid():D}/finalization";
        var costPath = $"/api/v1/manufacturing/orders/{Guid.NewGuid():D}/cost-recognition";
        object invoiceBody = new { expectedVersion = "3" };
        object costBody = new { expectedVersion = 2, expectedGenerationRevision = 0, reason = "SENTETIK maliyet tanıma" };
        Assert.Equal((0, 0, 0), await FactsAsync(run));

        await run.CommandAsync(manager, Group("Party"), "d-stop-party",
            new RecordTransitionGroupRequestV1("0", false, "SENTETIK cari mutabakat farkı"));
        await StoppedAsync(manager, invoicePath, invoiceBody, "Party");
        await OwnerNotFoundAsync(manager, costPath, costBody);
        Assert.Equal((0, 0, 0), await FactsAsync(run));

        await run.CommandAsync(manager, Group("Stock"), "d-stop-stock",
            new RecordTransitionGroupRequestV1("0", false, "SENTETIK stok maliyet farkı"));
        await StoppedAsync(manager, costPath, costBody, "Stock");
        await StoppedAsync(manager, invoicePath, invoiceBody, "Party");
        await run.CommandAsync(manager, Group("Party"), "d-start-party",
            new RecordTransitionGroupRequestV1("1", true, "SENTETIK cari farkı açıklandı"));
        await OwnerNotFoundAsync(manager, invoicePath, invoiceBody);
        await StoppedAsync(manager, costPath, costBody, "Stock");
        Assert.Equal((0, 0, 0), await FactsAsync(run));

        await run.CommandAsync(manager, Group("Stock"), "d-start-stock",
            new RecordTransitionGroupRequestV1("1", true, "SENTETIK stok farkı açıklandı"));
        await OwnerNotFoundAsync(manager, costPath, costBody);
        await OwnerNotFoundAsync(manager, invoicePath, invoiceBody);
        Assert.Equal((0, 0, 0), await FactsAsync(run));

        static string Group(string group) => $"{TransitionRoot}/groups/{group}/versions";

        static async Task<(int OpenItems, int Finalizations, int CostGenerations)> FactsAsync(HostRun run) => (
            await run.CountAsync("SELECT COUNT(*) FROM [finance].[OpenItems]"),
            await run.CountAsync("SELECT COUNT(*) FROM [sales].[InvoiceFinalizations]"),
            await run.CountAsync("SELECT COUNT(*) FROM [manufacturing].[CostGenerations]"));
    }

    private static async Task StoppedAsync(HttpClient client, string path, object body, string group)
    {
        using var response = await client.SendAsync(Json(path, $"d-{Guid.NewGuid():N}", body));
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.Locked, $"{path}: {response.StatusCode} {text}");
        using var problem = JsonDocument.Parse(text);
        Assert.Equal(TransitionProblemCodesV1.GroupStopped, problem.RootElement.GetProperty("code").GetString());
        Assert.Equal([group], problem.RootElement.GetProperty("groups").EnumerateArray().Select(item => item.GetString()!).ToArray());
    }

    /// <summary>The owner's own 404 for an unknown document: the guard answers only 423, 403 or 503.</summary>
    private static async Task OwnerNotFoundAsync(HttpClient client, string path, object body)
    {
        using var response = await client.SendAsync(Json(path, $"d-{Guid.NewGuid():N}", body));
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.NotFound, $"{path}: {response.StatusCode} {text}");
        Assert.DoesNotContain(TransitionProblemCodesV1.GroupStopped, text, StringComparison.Ordinal);
    }
}
