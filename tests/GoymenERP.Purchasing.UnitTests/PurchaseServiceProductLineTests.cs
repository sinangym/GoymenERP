using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using GoymenERP.Modules.Purchasing.Domain.Quantities;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Purchasing.UnitTests;

/// <summary>
/// B2c-2 (SINAN-CEVAP 2026-12-09 on Issue #1189, comment 7560369948 item 4 "Hizmet alışı: Mal kabul atlansın"): a service (HZM)
/// purchase order line has no goods receipt and no stock entry; the incoming invoice matches the order line itself and a
/// difference waits for the existing variance approval. SENTETIK / NOT_ENV.
/// </summary>
public sealed class PurchaseServiceProductLineTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 9, 9, 0, 0, TimeSpan.FromHours(3));
    private static readonly Guid Company = Guid.Parse("b2c20000-0000-4000-8000-000000000001");
    private static readonly Guid Supplier = Guid.Parse("b2c20000-0000-4000-8000-000000000002");
    private static readonly Guid HourUnit = Guid.Parse("b2c20000-0000-4000-8000-000000000003");
    private const string Preparer = "SENTETIK-hazirlayan";
    private const string Approver = "SENTETIK-onaylayan";

    private static string CodeOf(Action action) => Assert.Throws<PurchasingRuleException>(action).Code;

    private static (PurchaseOrder Order, PurchaseOrderLine Line) ApprovedService(Quantity ordered)
    {
        var order = PurchaseOrder.Create(Guid.NewGuid(), Company, Supplier, T0, Preparer);
        var line = order.AddLine(1, Guid.NewGuid(), Guid.NewGuid(), HourUnit, ordered, null, null, isService: true, T0);
        order.Approve(2, Approver, T0);
        return (order, line);
    }

    [Fact]
    public void A_service_line_takes_no_goods_receipt_no_breakdown_and_is_no_future_supply()
    {
        var (order, line) = ApprovedService(Quantity.Of(12.5m, QuantityUnit.Measure));

        Assert.True(line.IsService);
        Assert.False(line.NeedsTheoreticalKilograms);
        Assert.Equal(PurchasingRuleCodes.ServiceLineNotReceivable,
            CodeOf(() => order.RecordAcceptance(3, Guid.NewGuid(), line.Id, Quantity.Of(1m, QuantityUnit.Measure), T0)));
        Assert.Equal(PurchasingRuleCodes.ServiceLineNotBreakable,
            CodeOf(() => order.BreakDown(3, line.Id, Guid.NewGuid(), Guid.NewGuid(), Quantity.Of(1m, QuantityUnit.Measure), T0)));
        Assert.True(order.RemainingCommitment(QuantityUnit.Measure).IsZero);
        Assert.Equal((3L, Quantity.Zero(QuantityUnit.Measure)), (order.Version, line.AcceptedQuantity));
    }

    [Fact]
    public void A_service_line_may_be_in_kilograms_and_a_service_measure_is_never_a_goods_line()
    {
        var order = PurchaseOrder.Create(Guid.NewGuid(), Company, Supplier, T0, Preparer);

        // SINAN-CEVAP 7568477609 "Hizmette de kg olsun": e.g. contract painting is entered in kg.
        var painting = order.AddLine(order.Version, Guid.NewGuid(), Guid.NewGuid(), HourUnit, Quantity.Of(5m, QuantityUnit.Kilogram), null, null,
            isService: true, T0);
        Assert.Equal(PurchasingRuleCodes.ServiceLineUnitInvalid, CodeOf(() => order.AddLine(order.Version, Guid.NewGuid(), Guid.NewGuid(), HourUnit,
            Quantity.Of(5m, QuantityUnit.Measure), T0)));
        var trip = order.AddLine(order.Version, Guid.NewGuid(), Guid.NewGuid(), HourUnit, Quantity.Of(4m, QuantityUnit.Piece), null, null, isService: true, T0);

        Assert.True(painting.IsService && trip.IsService);
        Assert.False(painting.NeedsTheoreticalKilograms || trip.NeedsTheoreticalKilograms);
        Assert.Equal(2, order.Lines.Count);
    }

    [Fact]
    public void An_invoice_line_matches_a_service_order_line_directly_and_a_price_difference_waits_for_variance_approval()
    {
        var invoice = Invoice(quantity: 10m, net: 1050m, official: false);
        var share = Share(invoice, quantity: 10m, expectedNet: 1000m, ordered: 12m, billed: 0m);

        invoice.Match(1, [], new(Guid.NewGuid(), 1, 0m, 0m), "SENTETIK-matcher", serviceLines: [share]);

        Assert.Empty(invoice.Matches);
        Assert.Equal(share, Assert.Single(invoice.ServiceLineMatches));
        Assert.Equal((share.OrderId, invoice.Amounts.Payable), Assert.Single(PurchaseInvoiceOrderShares.Of(invoice)) is var own ? (own.Key, own.Value) : default); // FNS-D277
        var variance = Assert.Single(invoice.Variances);
        Assert.Equal(("Price", 1000m, 1050m), (variance.Kind, variance.Expected, variance.Actual));
        Assert.Equal(PurchaseIncomingInvoice.VarianceApprovalRequired,
            CodeOf(() => invoice.Finalize(2, Guid.NewGuid(), "SENTETIK-finalizer", T0)));

        var snapshot = PurchaseIncomingInvoiceSnapshot.Capture(invoice);
        var restored = JsonSerializer.Deserialize<PurchaseIncomingInvoiceSnapshot>(
            JsonSerializer.Serialize(snapshot, PurchasingJson.Options), PurchasingJson.Options)!.Restore();
        Assert.Equal(share, Assert.Single(restored.ServiceLineMatches));
        Assert.Equal(invoice.Variances, restored.Variances);
    }

    [Fact]
    public void A_service_line_invoice_without_difference_finalizes_as_a_service_line_without_a_goods_cost()
    {
        var invoice = Invoice(quantity: 10m, net: 1000m, official: false);

        invoice.Match(1, [], new(Guid.NewGuid(), 1, 0m, 0m), "SENTETIK-matcher",
            serviceLines: [Share(invoice, quantity: 10m, expectedNet: 1000m, ordered: 10m, billed: 0m)]);
        invoice.Finalize(2, Guid.NewGuid(), "SENTETIK-finalizer", T0);

        Assert.Equal(PurchaseIncomingInvoiceStatus.FinancePending, invoice.Status);
        Assert.Equal("service", Assert.Single(PurchaseIncomingInvoiceFinalizationV1.Event(invoice).Lines).LinePurpose);
    }

    [Fact]
    public void A_service_line_share_cannot_exceed_the_ordered_quantity_or_disagree_with_the_invoice_line()
    {
        var invoice = Invoice(quantity: 10m, net: 1000m, official: false);
        var share = Share(invoice, quantity: 10m, expectedNet: 1000m, ordered: 12m, billed: 0m);
        var policy = new PurchaseInvoiceVariancePolicy(Guid.NewGuid(), 1, 0m, 0m);

        // #1293 A P3-1: billing beyond the order has its own code (it was the general source mismatch before).
        Assert.Equal(PurchaseIncomingInvoice.ServiceLineOverInvoiced,
            CodeOf(() => invoice.Match(1, [], policy, "SENTETIK-matcher", serviceLines: [share with { PreviouslyInvoicedQuantity = 2.5m }])));
        foreach (var broken in new[] { share with { ProductId = Guid.NewGuid() },
            share with { UnitId = Guid.NewGuid() }, share with { SupplierPartyId = Guid.NewGuid() }, share with { CurrencyId = Guid.NewGuid() },
            share with { CompanyId = Guid.NewGuid() } })
            Assert.Equal(PurchaseIncomingInvoice.SourceMismatch,
                CodeOf(() => invoice.Match(1, [], policy, "SENTETIK-matcher", serviceLines: [broken])));

        Assert.Equal((1L, PurchaseIncomingInvoiceStatus.Recorded), (invoice.Version, invoice.Status));
        Assert.Empty(invoice.ServiceLineMatches);
    }

    [Fact]
    public void A_cancelled_or_closed_service_remainder_is_not_invoiceable_and_a_share_keeps_its_unit_scale()
    {
        // #1293 A P2-1: the owner gives ordered − cancelled − closed (10 h ordered, 4 h closed → 6 h invoiceable); 6 h already billed
        // leaves nothing, so a further hour is over-invoiced. #1293 A P3-2: a trip or a piece share is whole.
        var policy = new PurchaseInvoiceVariancePolicy(Guid.NewGuid(), 1, 0m, 0m);
        var closed = Invoice(quantity: 1m, net: 100m, official: false);
        Assert.Equal(PurchaseIncomingInvoice.ServiceLineOverInvoiced, CodeOf(() => closed.Match(1, [], policy, "SENTETIK-matcher",
            serviceLines: [Share(closed, quantity: 1m, expectedNet: 100m, ordered: 6m, billed: 6m)])));
        var fraction = Invoice(quantity: 2.5m, net: 250m, official: false);
        Assert.Equal(PurchaseIncomingInvoice.PieceQuantityInvalid, CodeOf(() => fraction.Match(1, [], policy, "SENTETIK-matcher",
            serviceLines: [Share(fraction, quantity: 2.5m, expectedNet: 250m, ordered: 10m, billed: 0m, scale: 0)])));
        Assert.Equal(PurchaseIncomingInvoice.SourceMismatch, CodeOf(() => fraction.Match(1, [], policy, "SENTETIK-matcher",
            serviceLines: [Share(fraction, quantity: 2.5m, expectedNet: 250m, ordered: 10m, billed: 0m, scale: -1)])));
        Assert.Equal((1L, PurchaseIncomingInvoiceStatus.Recorded), (fraction.Version, fraction.Status));

        var whole = Invoice(quantity: 3m, net: 300m, official: false);
        whole.Match(1, [], policy, "SENTETIK-matcher", serviceLines: [Share(whole, quantity: 3m, expectedNet: 300m, ordered: 3m, billed: 0m, scale: 0)]);
        Assert.Equal(3m, Assert.Single(whole.ServiceLineMatches).Quantity);
    }

    [Fact]
    public void A_partly_invoiced_service_line_closes_only_its_uninvoiced_remainder_and_its_cap_equals_the_invoiced_quantity()
    {
        // SINAN-CEVAP 7581557712 (#1189, "Evet, faturasız kalan kapansın"): 6 of 10 saat invoiced → the closure records 4.
        var (order, line) = ApprovedService(Quantity.Of(10m, QuantityUnit.Measure));
        order.BindInvoicedServiceQuantities(new Dictionary<Guid, Quantity> { [line.Id] = Quantity.Of(6m, QuantityUnit.Measure) });

        order.CloseLine(order.Version, line.Id, Approver, "SENTETIK kalan gelmeyecek", T0);

        Assert.Equal((4m, 0m, 6m), (line.ClosedQuantity.Value, line.CancelledQuantity.Value, line.RemainingQuantity.Value));
        Assert.True(line.IsClosed);
        Assert.True(line.UninvoicedRemainder.IsZero);
        Assert.Equal(6m, PurchasingStore.InvoiceableServiceQuantity(line.Quantity.Value, line.CancelledQuantity.Value, line.ClosedQuantity.Value));
    }

    [Fact]
    public void A_partly_invoiced_service_line_cancels_only_its_uninvoiced_remainder_with_the_order()
    {
        var (order, line) = ApprovedService(Quantity.Of(10m, QuantityUnit.Measure));
        order.BindInvoicedServiceQuantities(new Dictionary<Guid, Quantity> { [line.Id] = Quantity.Of(6m, QuantityUnit.Measure) });

        order.Cancel(order.Version, Approver, "SENTETIK iptal", T0);

        Assert.Equal((PurchaseOrderStatus.Cancelled, 4m, 0m), (order.Status, line.CancelledQuantity.Value, line.ClosedQuantity.Value));
        Assert.Equal(6m, PurchasingStore.InvoiceableServiceQuantity(line.Quantity.Value, line.CancelledQuantity.Value, line.ClosedQuantity.Value));
    }

    [Fact]
    public void A_fully_invoiced_service_line_has_nothing_left_to_close_or_cancel_and_an_impossible_invoiced_quantity_is_refused()
    {
        var (order, line) = ApprovedService(Quantity.Of(10m, QuantityUnit.Measure));
        order.BindInvoicedServiceQuantities(new Dictionary<Guid, Quantity> { [line.Id] = Quantity.Of(10m, QuantityUnit.Measure) });

        Assert.Equal(PurchasingRuleCodes.LineNothingToClose, CodeOf(() => order.CloseLine(order.Version, line.Id, Approver, "SENTETIK", T0)));
        Assert.Equal(PurchasingRuleCodes.OrderNothingToCancel, CodeOf(() => order.Cancel(order.Version, Approver, "SENTETIK", T0)));
        Assert.Equal((3L, 0m, 0m), (order.Version, line.ClosedQuantity.Value, line.CancelledQuantity.Value));

        var (other, otherLine) = ApprovedService(Quantity.Of(10m, QuantityUnit.Measure));
        Assert.Equal(PurchasingRuleCodes.InternalInvariant, CodeOf(() => other.BindInvoicedServiceQuantities(
            new Dictionary<Guid, Quantity> { [otherLine.Id] = Quantity.Of(10.5m, QuantityUnit.Measure) })));
        Assert.Equal(PurchasingRuleCodes.InternalInvariant, CodeOf(() => other.BindInvoicedServiceQuantities(
            new Dictionary<Guid, Quantity> { [Guid.NewGuid()] = Quantity.Of(1m, QuantityUnit.Measure) })));
    }

    [Fact]
    public void A_foreign_currency_invoice_refuses_a_service_line_share_because_its_control_rate_day_is_undecided()
    {
        var invoice = Invoice(quantity: 10m, net: 1000m, official: true);

        Assert.Equal(PurchaseIncomingInvoice.ServiceLineRateDayPending, CodeOf(() => invoice.Match(1, [],
            new(Guid.NewGuid(), 1, 0m, 0m), "SENTETIK-matcher",
            serviceLines: [Share(invoice, quantity: 10m, expectedNet: 1000m, ordered: 10m, billed: 0m)])));
        Assert.Equal(PurchaseIncomingInvoiceStatus.Recorded, invoice.Status);
    }

    [Fact]
    public void Legacy_match_requests_and_snapshots_omit_absent_service_line_fields()
    {
        Assert.DoesNotContain("serviceLines", JsonSerializer.Serialize(new PurchaseIncomingInvoiceMatchRequestV1("1", []), PurchasingJson.Options));
        Assert.DoesNotContain("serviceLineMatches", JsonSerializer.Serialize(PurchaseIncomingInvoiceSnapshot.Capture(
            Invoice(quantity: 1m, net: 1m, official: false)), PurchasingJson.Options));
    }

    [Fact]
    public void The_service_line_columns_checks_binding_table_and_forward_fix_Down_match_the_runtime_model()
    {
        using var db = Database();
        Assert.False(db.Database.HasPendingModelChanges());
        Assert.Equal(["20261209225330_AddPurchaseServiceProductLines", "20261210132011_RecordInvoicedServiceQuantitiesOnClosureAndCancel",
            "20261214125451_AddPurchaseOrderRejection", "20261222125825_AddGoodsReceiptOverdelivery", "20261222145746_AddSupplierReturnInvoices", "20261223050344_AddPurchaseOrderLineApprovals", "20261223092813_AddPurchaseOrderServiceLineApprovals", "20261223105749_AddPurchaseInvoiceClosure", "20261223182208_AddInvoiceWeightSteps", "20261223200245_AddReceiptAdjustmentWeights", "20261223234821_AddOrderJointClosures", "20261224011232_AddPurchaseInvoiceCorrection", "20261224015842_AddPurchaseCertificateRequests", "20261224041045_AddPurchaseReceiptCostClass", "20261224053406_AddOrderRevisions", "20261224084346_AddSupplierReturnShares"], db.Database.GetMigrations().TakeLast(16));
        var model = db.GetService<IDesignTimeModel>().Model;
        var requestLines = model.FindEntityType(typeof(PurchaseRequestLineRow))!;
        var orderLines = model.FindEntityType(typeof(PurchaseOrderLineRow))!;
        Assert.False(requestLines.FindProperty(nameof(PurchaseRequestLineRow.UnitIsMeasure))!.IsNullable);
        Assert.False(orderLines.FindProperty(nameof(PurchaseOrderLineRow.IsService))!.IsNullable);
        Assert.Equal(PurchasingDbContext.RequestLineUnitKindCheck,
            Assert.Single(requestLines.GetCheckConstraints(), check => check.Name == "CK_PurchaseRequestLines_UnitKind").Sql);
        Assert.Equal(PurchasingDbContext.OrderLineUnitKindCheck,
            Assert.Single(orderLines.GetCheckConstraints(), check => check.Name == "CK_PurchaseOrderLines_UnitKind").Sql);
        Assert.Equal(PurchasingDbContext.OrderLineServiceCheck,
            Assert.Single(orderLines.GetCheckConstraints(), check => check.Name == "CK_PurchaseOrderLines_Service").Sql);
        var bindings = model.FindEntityType(typeof(PurchaseInvoiceServiceLineBindingRow))!;
        Assert.Equal((PurchasingDbContext.Schema, "InvoiceServiceLineBindings"), (bindings.GetSchema(), bindings.GetTableName()));
        Assert.Single(bindings.GetDeclaredQueryFilters());
        Assert.Equal(2, bindings.GetForeignKeys().Count(key => key.DeleteBehavior == DeleteBehavior.Restrict));

        var migration = new AddPurchaseServiceProductLines();
        Assert.Empty(migration.UpOperations.OfType<SqlOperation>());
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql;
        Assert.Contains("THROW 52554", guard, StringComparison.Ordinal);
        // #1293 A P3-3: every guard read holds its range lock until the drop.
        Assert.Contains("[purchasing].[InvoiceServiceLineBindings] WITH (UPDLOCK, HOLDLOCK)", guard, StringComparison.Ordinal);
        Assert.Contains("[purchasing].[PurchaseOrderLines] WITH (UPDLOCK, HOLDLOCK) WHERE [IsService] = 1 OR [UnitIsMeasure] = 1", guard,
            StringComparison.Ordinal);
        Assert.Contains("[purchasing].[PurchaseRequestLines] WITH (UPDLOCK, HOLDLOCK) WHERE [UnitIsMeasure] = 1", guard, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
    }

    [Fact]
    public void The_held_back_invoiced_service_columns_and_their_forward_fix_Down_match_the_runtime_model()
    {
        // SINAN-CEVAP 7581557712 (#1293 B review 3 P1-1): a closure or cancel stores what it held back, so the rebuild replays it.
        using var db = Database();
        var model = db.GetService<IDesignTimeModel>().Model;
        var closures = model.FindEntityType(typeof(PurchaseOrderLineClosureEventRow))!;
        var cancellations = model.FindEntityType(typeof(PurchaseOrderCancellationHistoryRow))!;
        var held = closures.FindProperty(nameof(PurchaseOrderLineClosureEventRow.InvoicedServiceQuantity))!;
        Assert.Equal((true, 18, 3), (held.IsNullable, held.GetPrecision(), held.GetScale()));
        var json = cancellations.FindProperty(nameof(PurchaseOrderCancellationHistoryRow.InvoicedServiceLinesJson))!;
        Assert.Equal((true, "nvarchar(max)"), (json.IsNullable, json.GetColumnType()));
        Assert.Equal(PurchasingDbContext.LineClosureInvoicedServiceCheck,
            Assert.Single(closures.GetCheckConstraints(), check => check.Name == "CK_PurchaseOrderLineClosureEvents_InvoicedService").Sql);
        Assert.Equal(PurchasingDbContext.CancellationInvoicedServiceCheck,
            Assert.Single(cancellations.GetCheckConstraints(), check => check.Name == "CK_PurchaseOrderCancellationHistory_InvoicedService").Sql);

        var migration = new RecordInvoicedServiceQuantitiesOnClosureAndCancel();
        Assert.Empty(migration.UpOperations.OfType<SqlOperation>());
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql;
        Assert.Contains("THROW 52555", guard, StringComparison.Ordinal);
        Assert.Contains("[purchasing].[PurchaseOrderLineClosureEvents] WITH (UPDLOCK, HOLDLOCK) WHERE [InvoicedServiceQuantity] IS NOT NULL", guard,
            StringComparison.Ordinal);
        Assert.Contains("[purchasing].[PurchaseOrderCancellationHistory] WITH (UPDLOCK, HOLDLOCK) WHERE [InvoicedServiceLinesJson] IS NOT NULL", guard,
            StringComparison.Ordinal);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
    }

    [Fact]
    public void The_held_back_invoiced_service_lines_round_trip_and_a_foreign_or_malformed_entry_is_refused()
    {
        var serviceLine = Guid.NewGuid(); var goodsLine = Guid.NewGuid();
        PurchaseOrderLineRow Row(Guid id, bool service) => new()
        {
            LineId = id, IsService = service, Kind = (int)PurchaseOrderLineKind.General, UnitIsMeasure = service,
        };
        var lines = new[] { Row(serviceLine, true), Row(goodsLine, false) };
        var json = PurchasingStore.InvoicedServiceLinesJson(new Dictionary<Guid, decimal> { [serviceLine] = 6m });
        Assert.Null(PurchasingStore.InvoicedServiceLinesJson(new Dictionary<Guid, decimal>()));

        var read = PurchasingStore.InvoicedServiceLinesOf(new PurchaseOrderCancellationHistoryRow { InvoicedServiceLinesJson = json }, lines);

        Assert.Equal(Quantity.Of(6m, QuantityUnit.Measure), Assert.Single(read).Value);
        Assert.Empty(PurchasingStore.InvoicedServiceLinesOf(new PurchaseOrderCancellationHistoryRow(), lines));
        foreach (var bad in new[] { PurchasingStore.InvoicedServiceLinesJson(new Dictionary<Guid, decimal> { [goodsLine] = 1m }), "[]", "{}",
            $"[{{\"LineId\":\"{serviceLine}\",\"Quantity\":0}}]" })
        {
            Assert.Throws<InvalidOperationException>(() =>
                PurchasingStore.InvoicedServiceLinesOf(new PurchaseOrderCancellationHistoryRow { InvoicedServiceLinesJson = bad }, lines));
        }
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Service_line_invoice_binding_history_cannot_be_modified_or_deleted(bool deleted)
    {
        using var db = Database();
        var row = new PurchaseInvoiceServiceLineBindingRow { CompanyId = Company, InvoiceId = Guid.NewGuid(), InvoiceLineId = Guid.NewGuid(),
            OrderId = Guid.NewGuid(), OrderLineId = Guid.NewGuid(), OrderVersion = 2, Quantity = 1m };
        db.Attach(row); if (deleted) db.Remove(row); else row.Quantity = 2m;
        Assert.Throws<InvalidOperationException>(() => db.SaveChanges());
    }

    private static PurchaseInvoiceServiceLineMatch Share(PurchaseIncomingInvoice invoice, decimal quantity, decimal expectedNet,
        decimal ordered, decimal billed, int scale = 3) => new(invoice.CompanyId, invoice.Lines[0].Id, OrderId, OrderLineId, 2,
        invoice.SupplierPartyId, invoice.CompanyAccountId, invoice.CurrencyId, invoice.Lines[0].ProductId, invoice.Lines[0].UnitId, quantity,
        expectedNet, ordered, billed, scale);

    private static readonly Guid OrderId = Guid.Parse("b2c20000-0000-4000-8000-000000000011");
    private static readonly Guid OrderLineId = Guid.Parse("b2c20000-0000-4000-8000-000000000012");

    private static PurchaseIncomingInvoice Invoice(decimal quantity, decimal net, bool official)
    {
        var currency = Guid.NewGuid(); var functional = official ? Guid.NewGuid() : currency; var vat = net * .2m;
        PurchaseInvoiceAmounts? functionalAmounts = official ? new(net * 35m, vat * 35m, 0) : null;
        return PurchaseIncomingInvoice.Record(Guid.NewGuid(), Company, Supplier, Guid.NewGuid(), currency, functional, 2, 2,
            official ? 35m : null,
            new(Guid.NewGuid(), 1, new string('a', 64), "SENTETIK-HZM-1", Guid.NewGuid(), new(2026, 12, 9)), new(net, vat, 0),
            functionalAmounts,
            [new(Guid.NewGuid(), 1, Guid.NewGuid(), HourUnit, quantity, "Service", "service", 20, new(net, vat, 0), functionalAmounts)],
            [new(Guid.NewGuid(), Guid.NewGuid(), 1, new(2027, 1, 9), net + vat, official ? (net + vat) * 35m : null)], "SENTETIK-recorder", T0);
    }

    private static PurchasingDbContext Database()
    {
        var company = new CompanyContext(); company.Set(Company);
        return new(new DbContextOptionsBuilder<PurchasingDbContext>().UseSqlServer("Server=unused.invalid;Database=unused;Connect Timeout=1;").Options, company);
    }
}
