using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using GoymenERP.Api.Endpoints;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Sales.Application;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain.Drafts;
using GoymenERP.Modules.Sales.Domain.Invoices;
using GoymenERP.Modules.Sales.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// Sinan on Issue #1189 ("Onaylı miktar faturalanınca") on real SQL Server and the real host: a service (HZM) line of a normal
/// order is realized by its FINALIZED invoiced quantity against its target. With the TEST SEAM for the three owner axes, a
/// service-only order invoiced partly is realization Partial and its user closure is the recorded 409; once finalized invoices
/// hold the whole approved quantity the realization is Completed, the order is "kapanmaya hazır" and the real route closes it.
/// The invoices are stored, approved, matched and finalized through the real Sales store. SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class SalesOrderUserCloseSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_service_only_order_is_ready_to_close_once_finalized_invoices_hold_its_approved_quantity_and_409_before_on_real_sql()
    {
        await using var run = await Run.StartAsync(readySeam: true);
        var draft = await run.ApprovedServiceDraftAsync(CompanyA, "svc-real");
        var line = Assert.Single(draft.Lines);
        var subject = await run.GrantAsync(TestUsers.CompanyA, CompanyA, SalesPermissionManifestV1.DraftsRead, SalesPermissionManifestV1.OrdersClose);
        using var client = run.Client(subject, CompanyA);
        var statusPath = $"{SalesEndpoints.DraftsPath}/{draft.Id:D}/status";
        var path = $"{SalesEndpoints.DraftsPath}/{draft.Id:D}/close";
        var version = draft.Version.ToString(System.Globalization.CultureInfo.InvariantCulture);

        async Task<(string? State, string? LineState, bool Ready)> StatusAsync()
        {
            var status = await run.JsonAsync(client, statusPath);
            var realization = status.GetProperty("realization");
            return (realization.GetProperty("state").GetString(), realization.GetProperty("lines")[0].GetProperty("state").GetString(),
                status.GetProperty("readyToClose").GetBoolean());
        }

        Assert.Equal(("NotStarted", "NotStarted", false), await StatusAsync());

        // 3.25 of 7.25 saat finalized: in progress, the user closure is the recorded 409.
        await FinalizeServiceClosureInvoice(run, draft, "svc-real-1", 0m, "3.25");
        Assert.Equal(("Partial", "Partial", false), await StatusAsync());
        using (var notReady = await client.SendAsync(Close(path, "SENTETIK-svc-partial", version)))
        {
            Assert.Equal(HttpStatusCode.Conflict, notReady.StatusCode);
            Assert.Equal(SalesDraftProblemCodesV1.OrderNotReadyToClose,
                (await notReady.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        }

        // The rest (4) finalized: invoiced = target, realization Completed, ready, and the real route closes the order.
        await FinalizeServiceClosureInvoice(run, draft, "svc-real-2", 3.25m, "4");
        Assert.Equal(("Completed", "Completed", true), await StatusAsync());
        using (var closed = await client.SendAsync(Close(path, "SENTETIK-svc-close", version)))
        {
            Assert.Equal(HttpStatusCode.OK, closed.StatusCode);
            Assert.Equal("Closed", (await closed.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetProperty("draft")
                .GetProperty("state").GetString());
        }

        Assert.Equal((3, 1), (
            await run.ScalarAsync<int>("SELECT [State] FROM [sales].[Drafts] WHERE [Id] = @id", ("@id", draft.Id)),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM [sales].[DraftUserClosures] WHERE [DraftId] = @id", ("@id", draft.Id))));
    }

    /// <summary>One service invoice of <paramref name="quantity"/> saat of the order's service line, finalized through the real store.</summary>
    private static async Task FinalizeServiceClosureInvoice(Run run, SalesOrderDraft draft, string key, decimal previously, string quantity)
    {
        await using var db = run.SalesContext(CompanyA);
        var company = new CompanyContext(); company.Set(CompanyA);
        var invoices = (ISalesInvoiceStore)new SalesStore(db, company, new AuditEventCollector(), TimeProvider.System);
        var id = Guid.NewGuid();
        var line = Assert.Single(draft.Lines);
        var amount = decimal.Parse(quantity, System.Globalization.CultureInfo.InvariantCulture);
        var hour = SettingsUnitIdentitiesV1.Hour;
        var tax = new SalesLineTaxSnapshot(Product, Day, "Normal", "Steel", "Resolved", null, "Record", Guid.NewGuid(), 1,
            "Resolved", 20m, "NotRequired", null, null, "NotApplied", null, "NotRequired", null, null, null, 0, "Normal", false);
        var terms = SalesDueTerms.Create([new(1, SalesDueBasis.OrderDate, 30, "100")]);
        var share = SalesInvoiceShareInput.ServiceLine(Guid.NewGuid(), Day, draft.Id, line.Id, draft.Revision, Product, hour, false,
            amount, quantity, new CommercialDraftFields("100.00", hour, null), tax);
        await invoices.StoreInvoiceAsync(run.SalesEnvelope($"{key}-create"), Hash($"{key}-create"), number =>
            SalesInvoice.Create(id, CompanyA, number, new(draft.Header.PartyId, draft.Header.CompanyAccountId, Currency,
                MoneyProfile, "3", 2, Day, null), [share], SalesDueDateCalculator.Compute(terms, Day, Day).DueDates,
                terms, run.Actor, T0),
            [new SalesServiceLineInvoiceGuardV1(draft.Id, draft.Version, line.Id, previously, line.Quantity.Value, amount)]);
        await invoices.DecideInvoiceAsync(run.SalesEnvelope($"{key}-submit"), Hash($"{key}-submit"), SalesInvoiceCommands.SubmitV1,
            id, (value, now) => value.Submit(1, run.Actor, now), new("sales.invoice.submitted.v1", "Submit", "SENTETIK"));
        var approved = await invoices.DecideInvoiceAsync(run.SalesEnvelope($"{key}-approve", actor: "SENTETIK-invoice-checker"),
            Hash($"{key}-approve"), SalesInvoiceCommands.ApproveV1, id,
            (value, now) => value.Approve(2, "SENTETIK-invoice-checker", now), new("sales.invoice.approved.v1", "Approve", "SENTETIK"));
        var frozen = approved!.Invoice;
        var official = new SalesOfficialInvoiceFacts($"SENTETIK-{key}", Guid.NewGuid().ToString("D"), draft.Header.PartyId, Currency,
            frozen.Totals.Payable.Amount, frozen.Totals.Payable.Amount, frozen.Totals.Vat.Amount, frozen.Totals.Withholding.Amount,
            Day, new(CompanyA, Guid.NewGuid(), "approved-import", "SENTETIK-v1", T0, null, null, null, Guid.NewGuid(), new string('a', 64), false));
        await invoices.MatchInvoiceAsync(run.SalesEnvelope($"{key}-match", actor: "SENTETIK-matcher"), Hash($"{key}-match"), id,
            (value, now) => value.RecordMatch(3, "SENTETIK-matcher", official, 0.05m, false, null, now),
            new("sales.invoice.matched.v1", "Match", "SENTETIK"));
        var finalized = await invoices.FinalizeInvoiceAsync(run.SalesEnvelope($"{key}-final"), Hash($"{key}-final"), id,
            (value, now) => value.Finalize(3, run.Actor, Guid.NewGuid, now), new("sales.invoice.finalized.v1", "Finalize", "SENTETIK"));
        Assert.Equal(SalesInvoiceState.Finalized, finalized!.Invoice.State);
    }
}
