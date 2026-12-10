using GoymenERP.Modules.Sales.Application;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain.Drafts;
using GoymenERP.Modules.Sales.Domain.Invoices;

namespace GoymenERP.Sales.UnitTests;

/// <summary>
/// B2c-3 (SINAN-CEVAP on Issue #1189 7567469098 item 2 and 7592231410): a service (HZM) order line is invoiced without a dispatch
/// note — a chosen quantity, at most what is still uninvoiced, on the invoice preparation day (due and rate day), beside the
/// customer's shipment shares under the SAT-D101 key; a rejected invoice releases it; an order cancel or force-close keeps only
/// the invoiced part. Every identity and amount here is synthetic.
/// </summary>
public sealed partial class SalesDraftServiceTests
{
    private static readonly Guid ServiceProduct = Guid.Parse("66666666-6666-4666-8666-0000000000b3");

    /// <summary>The invoice world's stock order (one kg share) plus an approved, customer-accepted kg service order of the same customer.</summary>
    private static async Task<(InvoiceWorld Invoicing, SalesOrderDraftDetailView Service)> ServiceInvoicingAsync(string key,
        string quantity = "10", string price = "60.00", bool subcontract = false)
    {
        var invoicing = await InvoiceWorld.CreateAsync();
        var world = invoicing.World;
        world.Products.ServiceProducts.Add(ServiceProduct);
        world.Store.ServiceInvoiced = invoicing.Invoices.ServiceHeld;
        if (subcontract)
        {
            world.ItemTypes = new FakeItemTypes();
        }

        var created = (await world.Service().CreateDraftAsync(new CreateSalesOrderDraftRequest("Order", Party, Account, Day, Currency,
            [new SalesOrderDraftLineRequest(Guid.NewGuid(), ServiceProduct, "7", KgUnit, quantity, UnitPrice: price, PriceUnitId: KgUnit)],
            DueTerms: TestDueTerms.PointDue30Wire) { SubcontractService = subcontract ? true : null }, Metadata($"{key}-create"))).Detail;
        await world.Service().SubmitDraftAsync(created.Draft.Id, Command("2"), Metadata($"{key}-submit"));
        var approved = (await WithIndependentApproverAsync(world,
            () => world.Service().ApproveDraftAsync(created.Draft.Id, Command("3"), Metadata($"{key}-approve")))).Detail;
        var accepted = await world.Service().RecordCustomerAcceptanceAsync(approved.Draft.Id, Command(approved.Draft.Version),
            Metadata($"{key}-accept"));
        return (invoicing, accepted.Detail);
    }

    private static CreateSalesInvoiceRequest ServiceOnly(SalesOrderDraftDetailView order, string quantity) =>
        new(Account, [], [new SalesInvoiceServiceLineRequest(order.Draft.Id, order.Lines[0].LineId, quantity)]);

    [Fact]
    public async Task A_service_line_is_invoiced_without_a_dispatch_note_for_a_chosen_quantity_on_the_preparation_day()
    {
        var (invoicing, service) = await ServiceInvoicingAsync("svc-inv-first");

        var created = (await invoicing.Service().CreateInvoiceAsync(ServiceOnly(service, "4"), Metadata("svc-inv-first"))).Invoice;

        var line = Assert.Single(created.Lines);
        Assert.Equal((null, null, null, null), (line.ShipmentId, line.DispatchNoteId, line.DispatchNoteNumber, line.NoteLineNo));
        Assert.Equal((Day, service.Draft.Id, service.Lines[0].LineId, "4"), (line.ShipmentDate, line.SalesOrderId, line.SalesOrderLineId, line.Quantity));
        Assert.Equal("240.00", line.Amounts.NetAmount);
        // The rate day of a service line is the preparation day (the server's business day of the create).
        Assert.Equal(Day, created.ExchangeRate!.RateDay);
        Assert.Equal(Day, created.BusinessDate);
        Assert.Empty(invoicing.Shipments.Asked);
        var guard = Assert.Single(Assert.Single(invoicing.Invoices.ServiceGuards));
        Assert.Equal(new SalesServiceLineInvoiceGuardV1(service.Draft.Id, long.Parse(service.Draft.Version, System.Globalization.CultureInfo.InvariantCulture),
            service.Lines[0].LineId, 0m, 10m, 4m), guard);
    }

    [Fact]
    public async Task A_service_line_takes_at_most_its_uninvoiced_rest_and_a_larger_quantity_is_refused_with_its_own_code()
    {
        var (invoicing, service) = await ServiceInvoicingAsync("svc-inv-cap");
        await invoicing.Service().CreateInvoiceAsync(ServiceOnly(service, "4"), Metadata("svc-inv-cap-1"));

        var over = await Assert.ThrowsAsync<SalesDraftServiceException>(() =>
            invoicing.Service().CreateInvoiceAsync(ServiceOnly(service, "6.001"), Metadata("svc-inv-cap-2")));
        Assert.Equal((409, SalesInvoiceProblemCodesV1.ServiceLineOverInvoiced), (over.Status, over.Code));
        Assert.Equal([new SalesDraftFieldError("serviceLines[0].quantity", SalesInvoiceProblemCodesV1.ServiceLineOverInvoiced)], over.Errors);
        Assert.Single(invoicing.Invoices.Stored.Values, invoice => invoice.Lines.Any(item => item.Share.IsServiceLine));

        var rest = (await invoicing.Service().CreateInvoiceAsync(ServiceOnly(service, "6"), Metadata("svc-inv-cap-2"))).Invoice;
        Assert.Equal("6", Assert.Single(rest.Lines).Quantity);
        var none = await Assert.ThrowsAsync<SalesDraftServiceException>(() =>
            invoicing.Service().CreateInvoiceAsync(ServiceOnly(service, "0.001"), Metadata("svc-inv-cap-3")));
        Assert.Equal(SalesInvoiceProblemCodesV1.ServiceLineOverInvoiced, none.Code);
    }

    [Fact]
    public async Task A_rejected_invoice_releases_its_service_quantity_and_the_candidate_read_shows_the_rest_without_amounts()
    {
        var (invoicing, service) = await ServiceInvoicingAsync("svc-inv-release");
        var created = (await invoicing.Service().CreateInvoiceAsync(ServiceOnly(service, "10"), Metadata("svc-inv-release"))).Invoice;
        Assert.Empty((await invoicing.Service().GetServiceLineCandidatesAsync(Account)).Items);

        var submitted = await invoicing.Service().SubmitInvoiceAsync(created.Id, Command("1"), Metadata("svc-inv-release-submit"));
        invoicing.World.User.Id = "synthetic-invoice-approver";
        await invoicing.Service().RejectInvoiceAsync(created.Id, Command(submitted.Invoice.Version, "neden"), Metadata("svc-inv-release-reject"));

        var candidate = Assert.Single((await invoicing.Service().GetServiceLineCandidatesAsync(Account)).Items);
        // The product and unit as the order line recorded them (what the user picks by), never a fresh master read.
        var recorded = invoicing.World.Store.Drafts.Single(draft => draft.Id == service.Draft.Id).Lines[0];
        Assert.False(string.IsNullOrWhiteSpace(recorded.Product.Code) || string.IsNullOrWhiteSpace(recorded.Product.Name)
            || string.IsNullOrWhiteSpace(recorded.OrderUnit.UnitCode));
        Assert.Equal(new SalesInvoiceServiceLineCandidateView(service.Draft.Id, service.Draft.DocumentNo, service.Lines[0].LineId, 1,
            ServiceProduct, recorded.Product.Code, recorded.Product.Name, KgUnit, recorded.OrderUnit.UnitCode, "10", "0", "10"), candidate);
        var again = (await invoicing.Service().CreateInvoiceAsync(ServiceOnly(service, "10"), Metadata("svc-inv-release-again"))).Invoice;
        Assert.Equal("10", Assert.Single(again.Lines).Quantity);
    }

    [Fact]
    public async Task A_quantity_that_another_writer_changed_before_the_save_is_a_concurrent_change_and_nothing_is_stored()
    {
        var (invoicing, service) = await ServiceInvoicingAsync("svc-inv-race");
        var first = (await invoicing.Service().CreateInvoiceAsync(ServiceOnly(service, "4"), Metadata("svc-inv-race-1"))).Invoice;
        invoicing.Invoices.BeforeServiceGuardCheck = () =>
            invoicing.Invoices.Stored[first.Id].Cancel(1, "synthetic-canceller", "SENTETIK", DateTimeOffset.UnixEpoch);

        var refused = await Assert.ThrowsAsync<SalesDraftServiceException>(() =>
            invoicing.Service().CreateInvoiceAsync(ServiceOnly(service, "6"), Metadata("svc-inv-race-2")));

        Assert.Equal((409, SalesDraftProblemCodesV1.ConcurrentChange), (refused.Status, refused.Code));
        Assert.Single(invoicing.Invoices.Stored);
    }

    [Fact]
    public async Task A_line_that_is_not_a_service_line_of_the_customer_order_is_not_invoiceable()
    {
        var (invoicing, service) = await ServiceInvoicingAsync("svc-inv-not");
        CreateSalesInvoiceRequest Named(Guid order, Guid line) => new(Account, [], [new SalesInvoiceServiceLineRequest(order, line, "1")]);

        var unknown = await Assert.ThrowsAsync<SalesDraftServiceException>(() =>
            invoicing.Service().CreateInvoiceAsync(Named(service.Draft.Id, Guid.NewGuid()), Metadata("svc-inv-not-1")));
        var stock = await Assert.ThrowsAsync<SalesDraftServiceException>(() =>
            invoicing.Service().CreateInvoiceAsync(Named(invoicing.Order.Draft.Id, invoicing.Order.Lines[0].LineId), Metadata("svc-inv-not-2")));
        var missingOrder = await Assert.ThrowsAsync<SalesDraftServiceException>(() =>
            invoicing.Service().CreateInvoiceAsync(Named(Guid.NewGuid(), service.Lines[0].LineId), Metadata("svc-inv-not-3")));

        foreach (var refused in new[] { unknown, stock, missingOrder })
        {
            Assert.Equal((409, SalesInvoiceProblemCodesV1.InvoiceNotReady), (refused.Status, refused.Code));
            Assert.Equal([new SalesDraftFieldError("serviceLines[0]", SalesInvoiceReasonCodesV1.ServiceLineNotInvoiceable)], refused.Errors);
        }

        Assert.Empty(invoicing.Invoices.Stored);
    }

    [Theory]
    [InlineData("0")] [InlineData("-1")] [InlineData("1.0005")] [InlineData("abc")] [InlineData("")]
    public async Task A_service_line_quantity_that_is_not_a_positive_exact_number_is_a_validation_failure(string quantity)
    {
        var (invoicing, service) = await ServiceInvoicingAsync("svc-inv-invalid");

        var refused = await Assert.ThrowsAsync<SalesDraftServiceException>(() =>
            invoicing.Service().CreateInvoiceAsync(ServiceOnly(service, quantity), Metadata("svc-inv-invalid")));

        Assert.Equal((400, "validation_failed"), (refused.Status, refused.Code));
        Assert.Equal([new SalesDraftFieldError("serviceLines[0].quantity", "invalid")], refused.Errors);
    }

    [Fact]
    public async Task The_same_service_line_twice_or_no_line_at_all_is_a_validation_failure()
    {
        var (invoicing, service) = await ServiceInvoicingAsync("svc-inv-twice");
        var line = new SalesInvoiceServiceLineRequest(service.Draft.Id, service.Lines[0].LineId, "1");

        var twice = await Assert.ThrowsAsync<SalesDraftServiceException>(() =>
            invoicing.Service().CreateInvoiceAsync(new(Account, [], [line, line]), Metadata("svc-inv-twice")));
        var empty = await Assert.ThrowsAsync<SalesDraftServiceException>(() =>
            invoicing.Service().CreateInvoiceAsync(new(Account, [], []), Metadata("svc-inv-empty")));

        Assert.Equal([new SalesDraftFieldError("serviceLines[1].salesOrderLineId", "invalid")], twice.Errors);
        Assert.Equal([new SalesDraftFieldError("shares", "count_out_of_range")], empty.Errors);
    }

    [Fact]
    public async Task On_a_foreign_currency_invoice_a_service_line_joins_only_shares_shipped_on_the_preparation_day()
    {
        var (invoicing, service) = await ServiceInvoicingAsync("svc-inv-mix");
        var mixed = invoicing.Request() with { ServiceLines = [new SalesInvoiceServiceLineRequest(service.Draft.Id, service.Lines[0].LineId, "2")] };

        // The share shipped on another day than the preparation day: the rate day differs (not USD → rate_mismatch).
        var refused = await Assert.ThrowsAsync<SalesDraftServiceException>(() =>
            invoicing.Service().CreateInvoiceAsync(mixed, Metadata("svc-inv-mix-1")));
        Assert.Equal((409, SalesInvoiceProblemCodesV1.InvoiceNotReady), (refused.Status, refused.Code));
        Assert.Contains(new SalesDraftFieldError("shares[0]", SalesInvoiceReasonCodesV1.RateMismatch), refused.Errors);

        // Shipped on the preparation day: one invoice, one rate, the share and the service line together.
        var share = invoicing.Shipments.Answer;
        invoicing.Shipments.Answer = query =>
        {
            var answer = share(query);
            return answer with
            {
                Shares = [.. answer.Shares.Select(item => item with { ShippedAtUtc = new DateTimeOffset(Day.ToDateTime(new TimeOnly(9, 0)), TimeSpan.Zero) })],
            };
        };
        var created = (await invoicing.Service().CreateInvoiceAsync(mixed, Metadata("svc-inv-mix-2"))).Invoice;
        Assert.Equal(2, created.Lines.Count);
        Assert.Single(created.Lines, line => line.ShipmentId == invoicing.ShipmentId);
        Assert.Single(created.Lines, line => line.ShipmentId is null && line.Quantity == "2");
        Assert.Equal(Day, created.ExchangeRate!.RateDay);
    }

    [Fact]
    public async Task An_order_cancel_or_force_close_keeps_the_invoiced_service_part_and_takes_nothing_new()
    {
        var (invoicing, service) = await ServiceInvoicingAsync("svc-inv-close");
        var lineId = service.Lines[0].LineId;
        var draft = invoicing.World.Store.Drafts.Single(candidate => candidate.Id == service.Draft.Id);
        Assert.Equal(10m, draft.ServiceLineInvoiceCap(lineId, 10m));
        Assert.Null(draft.ServiceLineInvoiceCap(Guid.NewGuid(), 10m));
        Assert.Equal(7m, draft.ServiceLineInvoiceCap(lineId, 7m));

        var cancelled = draft.Cancel(draft.Version, "synthetic-canceller", "SENTETIK", new CancellationImpactSnapshot("token", [new("source", "None")]),
            DateTimeOffset.UnixEpoch, [new ServiceLineInvoicedQuantity(lineId, 4m)]);

        Assert.Equal([new ServiceLineInvoicedQuantity(lineId, 4m)], cancelled.InvoicedServiceLines);
        // SINAN-CEVAP #1189 "Siparişin geri açılması gerekir": a cancelled order keeps its invoiced part and takes nothing new.
        Assert.Null(draft.ServiceLineInvoiceCap(lineId, 10m));
        Assert.Throws<ArgumentException>(() => SalesOrderDraftCancellationProbe(invoicing, service, [new(Guid.NewGuid(), 1m)]));

        // A force-closure records the invoiced part as the service line's shipped total; the closed remainder is the rest.
        var (closing, closingOrder) = await ServiceInvoicingAsync("svc-inv-force");
        var closable = closing.World.Store.Drafts.Single(candidate => candidate.Id == closingOrder.Draft.Id);
        var facts = closable.ForceClose(closable.Version, "synthetic-closer", "SENTETIK",
            new ForceClosureImpactSnapshot("token", [new("source", "None", false)]),
            [new ForceClosureLineInput(closingOrder.Lines[0].LineId, 4m)], DateTimeOffset.UnixEpoch);
        Assert.Equal(("10", "4", "6"), (facts.Lines[0].Ordered, facts.Lines[0].Shipped, facts.Lines[0].ClosedRemainder));
        Assert.Null(closable.ServiceLineInvoiceCap(closingOrder.Lines[0].LineId, 10m));
    }

    private static CancellationFacts SalesOrderDraftCancellationProbe(InvoiceWorld invoicing, SalesOrderDraftDetailView service,
        IReadOnlyList<ServiceLineInvoicedQuantity> invoiced)
    {
        var other = invoicing.World.Store.Drafts.Single(candidate => candidate.Id == invoicing.Order.Draft.Id);
        return other.Cancel(other.Version, "synthetic-canceller", "SENTETIK", new CancellationImpactSnapshot("token", [new("source", "None")]),
            DateTimeOffset.UnixEpoch, invoiced);
    }

    [Fact]
    public async Task The_order_kilogram_price_counts_a_kg_service_line_with_its_amount_and_kilograms_beside_a_kg_stock_line()
    {
        // SINAN-CEVAP 7578572430 item 3 on Issue #1189 (#1293 B P3): 100 kg goods × 50 TL + 100 kg service × 60 TL = 11000 TL over
        // 200 kg — the document theoretical kg price is 55.00 TL/kg (a saat/sefer/adet service line would leave it unavailable).
        var world = new World();
        world.Products.ServiceProducts.Add(ServiceProduct);
        var created = (await world.Service().CreateDraftAsync(new CreateSalesOrderDraftRequest("Order", Party, Account, Day, Currency,
            [
                new SalesOrderDraftLineRequest(Guid.NewGuid(), Product, "7", KgUnit, "100", UnitPrice: "50.00", PriceUnitId: KgUnit),
                new SalesOrderDraftLineRequest(Guid.NewGuid(), ServiceProduct, "7", KgUnit, "100", UnitPrice: "60.00", PriceUnitId: KgUnit),
            ], DueTerms: TestDueTerms.PointDue30Wire), Metadata("svc-kgp-create"))).Detail;
        var draft = world.Store.Drafts.Single(candidate => candidate.Id == created.Draft.Id);

        var read = SalesDraftService.KilogramPrices(draft, []);

        Assert.Equal(2, read.Lines!.Count);
        Assert.All(read.Lines!, line => Assert.Equal("100", line.TheoreticalKg));
        Assert.Equal(("Shown", "55.00"), (read.DocumentTheoreticalPrice!.State, read.DocumentTheoreticalPrice.Value));
    }
}
