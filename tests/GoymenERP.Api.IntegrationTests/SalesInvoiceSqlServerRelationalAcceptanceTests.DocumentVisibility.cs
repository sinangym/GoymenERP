using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Sales.Application;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain;
using GoymenERP.Modules.Sales.Domain.CustomerReturns;
using GoymenERP.Modules.Sales.Domain.Invoices;
using GoymenERP.Modules.Sales.Infrastructure.Persistence;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// AG-006 (Q-14) on REAL SQL: the invoice and customer return of an order are seen by the order's preparer, by its sales owner and by
/// who prepared the document, by a manager and by nobody else; two representatives, one manager, two companies. SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class SalesInvoiceSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Documents_of_an_order_are_seen_by_its_people_and_by_their_preparer_and_pages_do_not_reveal_hidden_ones_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var (first, second) = (RecordVisibilityTestHost.FirstRep, RecordVisibilityTestHost.SecondRep);
        const string clerk = "SENTETIK-clerk";
        // The first representative prepared one order and is the sales owner of another; the third order is the second's alone.
        var prepared = (await OrderDraftAsync(run, CompanyA, "dv-o1", first)).Id;
        var owned = (await OrderDraftAsync(run, CompanyA, "dv-o2", second, Guid.Parse(first))).Id;
        var others = (await OrderDraftAsync(run, CompanyA, "dv-o3", second)).Id;
        var inB = (await OrderDraftAsync(run, CompanyB, "dv-b1", first)).Id;

        async Task<Guid> InvoiceAsync(Guid company, string key, string actor, Guid order1, Guid? order2 = null)
        {
            await using var scope = run.Store(company);
            return (await scope.Invoices.StoreInvoiceAsync(run.Envelope(key, actor: actor), Hash('a'), number => Invoice(Guid.NewGuid(), number,
                actor, Guid.NewGuid(), Guid.NewGuid(), order1, order2 ?? order1, company))).Invoice.Id;
        }

        // A clerk issues every invoice but one, so what a representative sees is the order's doing.
        var ofPrepared = await InvoiceAsync(CompanyA, "dv-i1", clerk, prepared);
        var ofOwned = await InvoiceAsync(CompanyA, "dv-i2", clerk, owned);
        var ofOthers = await InvoiceAsync(CompanyA, "dv-i3", clerk, others);
        var shared = await InvoiceAsync(CompanyA, "dv-i4", clerk, others, prepared);
        var byFirst = await InvoiceAsync(CompanyA, "dv-i5", first, others);
        var invoiceInB = await InvoiceAsync(CompanyB, "dv-i6", clerk, inB);
        Guid[] all = [ofPrepared, ofOwned, ofOthers, shared, byFirst];

        await AssertSeenAsync(CompanyA, RecordVisibilityV1.Own(first), [ofPrepared, ofOwned, shared, byFirst]);
        await AssertSeenAsync(CompanyA, RecordVisibilityV1.Own(second), [ofOwned, ofOthers, shared, byFirst]);
        await AssertSeenAsync(CompanyA, RecordVisibilityV1.Own(clerk), [ofPrepared, ofOwned, ofOthers, shared]);
        await AssertSeenAsync(CompanyA, RecordVisibilityV1.Own("SENTETIK-nobody"), []);
        await AssertSeenAsync(CompanyA, RecordVisibilityV1.None, []);
        await AssertSeenAsync(CompanyA, RecordVisibilityV1.All, all);
        await AssertSeenAsync(CompanyB, RecordVisibilityV1.Own(first), [invoiceInB]);
        await AssertSeenAsync(CompanyB, RecordVisibilityV1.Own(second), []);

        // The orders an own-only reader narrows a cut owner answer by: newest first, bounded, of the active company only.
        await using (var scope = run.Store(CompanyA))
        {
            var store = new SalesDocumentVisibilityStoreV1(scope.Context);
            Assert.Equal([owned, prepared], await store.ListVisibleOrderIdsAsync(RecordVisibilityV1.Own(first), 10));
            Assert.Equal([owned], await store.ListVisibleOrderIdsAsync(RecordVisibilityV1.Own(first), 1));
            Assert.Empty(await store.ListVisibleOrderIdsAsync(RecordVisibilityV1.None, 10));
        }

        // The service over the same SQL: the hidden invoice reads like a missing one and its command writes nothing.
        await using (var scope = run.Store(CompanyA))
        {
            var before = await run.ScalarAsync<int>("SELECT COUNT(*) FROM sales.InvoiceAttempts");
            foreach (var hidden in new[] { ofOthers, invoiceInB, Guid.NewGuid() })
            {
                await AssertMissingAsync(() => Service(scope, first).GetInvoiceAsync(hidden));
                await AssertMissingAsync(() => Service(scope, first).SubmitInvoiceAsync(hidden, new("9"), Command("dv-hidden-" + hidden)));
            }

            Assert.Equal(before, await run.ScalarAsync<int>("SELECT COUNT(*) FROM sales.InvoiceAttempts"));
            Assert.Equal(ofOwned, (await Service(scope, first).GetInvoiceAsync(ofOwned)).Id);
            Assert.Equal(ofOthers, (await Service(scope, RecordVisibilityTestHost.Manager).GetInvoiceAsync(ofOthers)).Id);
        }

        async Task AssertSeenAsync(Guid company, RecordVisibilityV1 visibility, Guid[] expected)
        {
            await using var scope = run.Store(company);
            var listed = new List<Guid>();
            string? cursor = null;
            do
            {
                // Pages of two are cut from the visible rows: a page is short only when it is the last one.
                var page = await scope.Invoices.ListInvoicesAsync(2, cursor, visibility);
                Assert.True(page.NextCursor is null || page.Items.Count == 2);
                listed.AddRange(page.Items.Select(invoice => invoice.Id));
                cursor = page.NextCursor;
            }
            while (cursor is not null);

            Assert.Equal(expected.Order(), listed.Order());
            Assert.Equal(expected.Order(), (await new SalesDocumentVisibilityStoreV1(scope.Context)
                .VisibleInvoicesAsync([.. all, invoiceInB, Guid.NewGuid()], visibility)).Order());
        }

        SalesInvoiceService Service(StoreScope scope, string actor)
        {
            var company = new CompanyContext();
            company.Set(CompanyA);
            var person = RecordVisibilityTestHost.StandalonePerson(actor, CompanyA);
            return RecordVisibilityTestHost.Bound(new SalesInvoiceService(company, (ICurrentUser)person,
                (IErpAuthorityRevalidationService)person, new DocumentCorrelation(run.Correlation), scope.Invoices, scope.Drafts, null!,
                TimeProvider.System, documentVisibility: new SalesDocumentVisibilityStoreV1(scope.Context)));
        }
    }

    [SqlServerFact]
    public async Task A_customer_return_follows_the_orders_of_its_original_invoice_not_that_invoices_preparer_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var (first, second) = (RecordVisibilityTestHost.FirstRep, RecordVisibilityTestHost.SecondRep);
        var order = (await OrderDraftAsync(run, CompanyA, "dvr-o1", second, Guid.Parse(first))).Id;
        var shipment = Guid.NewGuid();
        var invoice = await FinalizedAsync(run, "dvr", "GIB2026000000771", Guid.NewGuid().ToString("D"), "SENTETIK-approver",
            "SENTETIK-finalizer", (id, number) => Invoice(id, number, run.Actor, shipment, Guid.NewGuid(), order, order));
        var line = invoice.Lines.Single(candidate => candidate.Share.ShipmentId == shipment);
        var returnId = Guid.NewGuid();
        await using var scope = run.Store(CompanyA);
        var returns = (ISalesCustomerReturnStore)scope.Invoices;
        await returns.StoreCustomerReturnAsync(run.Envelope("dvr-return", actor: "SENTETIK-clerk", permission: SalesPermissionManifestV1.ReturnsWrite),
            Hash('e'), now => SalesCustomerReturn.Create(returnId, CompanyA, invoice, shipment, "IADE-SENTETIK", Day,
                [new SalesCustomerReturnLineInput(line.Id, 1m)], new Dictionary<Guid, IReadOnlyList<SalesCustomerReturnPrior>>(), "SENTETIK-clerk", now),
            new SalesDraftStateAudit("sales.customer-return.created.v1", "Create", "SENTETIK"));

        foreach (var (visibility, seen) in new[]
        {
            (RecordVisibilityV1.Own(first), true), (RecordVisibilityV1.Own(second), true), (RecordVisibilityV1.Own("SENTETIK-clerk"), true),
            (RecordVisibilityV1.All, true), (RecordVisibilityV1.Own(run.Actor), false), (RecordVisibilityV1.None, false),
        })
        {
            var listed = (await returns.ListCustomerReturnPageAsync(null, 10, null, visibility)).Items;
            var among = await new SalesDocumentVisibilityStoreV1(scope.Context).VisibleCustomerReturnsAsync([returnId, Guid.NewGuid()], visibility);
            Assert.Equal((seen ? 1 : 0, seen), (listed.Count, among.Contains(returnId)));
        }

        await using var foreign = run.Store(CompanyB);
        Assert.Empty(await new SalesDocumentVisibilityStoreV1(foreign.Context).VisibleCustomerReturnsAsync([returnId], RecordVisibilityV1.All));
    }

    private static SalesCommandMetadata Command(string key) => new(key, "SENTETIK-visibility", null, DateTimeOffset.UtcNow);

    private static async Task AssertMissingAsync(Func<Task> act)
    {
        var refused = await Assert.ThrowsAsync<SalesDraftServiceException>(act);
        Assert.Equal((404, "not_found", 0, false), (refused.Status, refused.Code, refused.Errors.Count, refused.IsReplay));
    }

    private sealed class DocumentCorrelation(string correlationId) : ICorrelationContext
    {
        public bool IsResolved => true;
        public string CorrelationId => correlationId;
        public string? CausationId => null;
        public string SourceChannel => "Web";
        public string? ClientIpAddress => "127.0.0.1";
        public string? UserAgent => "SENTETIK-agent";
        public void Set(string correlation, string? causation, string sourceChannel, string? clientIpAddress, string? userAgent)
        {
        }
    }
}
