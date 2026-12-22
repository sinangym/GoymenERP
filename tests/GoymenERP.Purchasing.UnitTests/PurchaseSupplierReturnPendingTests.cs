using System.Text.Json;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using GoymenERP.Modules.Purchasing.Domain.Returns;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Purchasing.UnitTests;

/// <summary>AG-080 / R6: which returned goods wait for a return invoice, and when their amount may be answered. SENTETIK.</summary>
public sealed class PurchaseSupplierReturnPendingTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid Company = Guid.NewGuid();
    private static readonly Guid Acceptance = Guid.NewGuid();
    private static readonly Guid Order = Guid.NewGuid();
    private static readonly Guid OrderLine = Guid.NewGuid();

    private static PurchaseIncomingInvoiceSnapshot Invoice(decimal quantity = 10m, Guid? deductedReturn = null, decimal? accepted = null, decimal price = 10m)
    {
        var (line, unit, supplier, account, currency) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var amounts = new PurchaseInvoiceAmounts(quantity * price, 0m, 0m);
        var invoice = PurchaseIncomingInvoice.Record(Guid.NewGuid(), Company, supplier, account, currency, currency, 2, 2, null,
            new(Guid.NewGuid(), 1, new string('a', 64), "SENTETIK", Guid.NewGuid(), new(2026, 12, 1)), amounts, null,
            [new(line, 1, Guid.NewGuid(), unit, quantity, "RawMaterial", "production-input", 0m, amounts, null)],
            [new(Guid.NewGuid(), Guid.NewGuid(), 1, new(2027, 1, 1), amounts.Payable, null)], "recorder", Now);
        invoice.Match(1, [new(Company, line, Acceptance, Order, OrderLine, 1, supplier, account, currency, unit, quantity, amounts.Net, null,
            new(2026, 11, 30), AcceptedQuantity: accepted ?? quantity,
            ReceiptAdjustments: deductedReturn is { } id ? [new(id, 2m, true)] : [])], new(Guid.NewGuid(), 1, 0m, 0m), "matcher");
        invoice.Finalize(2, Guid.NewGuid(), "finalizer", Now);
        invoice.AcknowledgeFinance(3, invoice.AdmissionId!.Value, Now);
        return PurchaseIncomingInvoiceSnapshot.Capture(invoice);
    }

    private static PurchaseSupplierReturnRow Return(PurchaseSupplierReturnStatus status = PurchaseSupplierReturnStatus.Recorded, decimal kg = 2m,
        decimal? undo = null) => new()
    {
        CompanyId = Company, ReturnId = Guid.NewGuid(), ReturnLineId = Guid.NewGuid(), OrderId = Order, LineId = OrderLine,
        GoodsAcceptanceId = Acceptance, MovementId = Guid.NewGuid(), Status = (int)status, QuantityKg = kg, UndoQuantity = undo,
    };

    private static PurchaseSupplierReturnPortion Portion(PurchaseSupplierReturnRow row, bool kilogram = true) =>
        Assert.Single(PurchaseSupplierReturnPortion.Of(row, _ => kilogram));

    private static PurchaseSupplierReturnInvoiceShareRow Share(PurchaseSupplierReturnPortion portion, Guid document,
        PurchaseIncomingInvoiceSnapshot original, decimal kg) => new()
    {
        CompanyId = Company, ReturnInvoiceId = document, SupplierReturnId = portion.SupplierReturnId, SupplierReturnLineId = portion.SupplierReturnLineId,
        OriginalInvoiceId = original.Id, OriginalInvoiceLineId = original.Lines[0].Id, GoodsAcceptanceId = portion.GoodsAcceptanceId, Quantity = kg, QuantityKg = kg,
    };

    private static Dictionary<Guid, PurchaseSupplierReturnInvoiceRow> Documents(params PurchaseSupplierReturnInvoiceRow[] rows) =>
        rows.ToDictionary(row => row.ReturnInvoiceId);

    // A real document against the original invoice; the calculator priced it (10 per kg, no VAT).
    private static PurchaseSupplierReturnInvoiceRow Document(PurchaseIncomingInvoiceSnapshot original, PurchaseSupplierReturnPortion portion,
        decimal quantity, PurchaseSupplierReturnInvoiceStatus status)
    {
        var line = Guid.NewGuid();
        var invoice = PurchaseSupplierReturnInvoice.Draft(Guid.NewGuid(), original.Restore(), [new(line, 1, original.Lines[0].Id,
            [new(portion.SupplierReturnId, portion.SupplierReturnLineId, portion.GoodsAcceptanceId, Order, OrderLine, portion.InventoryMovementId,
                quantity, quantity)])], "maker", Now);
        PurchaseInvoiceAmounts amounts = new(quantity * 10m, 0m, 0m);
        invoice.SetAmounts(1, [new(line, PurchaseSupplierReturnInvoicePriceBasis.OriginalInvoiceLine, amounts, null)]);
        if (status > PurchaseSupplierReturnInvoiceStatus.Draft) invoice.Approve(2, "checker", Now);
        if (status > PurchaseSupplierReturnInvoiceStatus.Approved)
            invoice.Finalize(3, new("SENTETIK-IADE", new(2026, 12, 22), null), [new(line, quantity, amounts)], "finalizer", Now);
        if (status > PurchaseSupplierReturnInvoiceStatus.FinancePending) invoice.AcknowledgeFinance(4, invoice.Id, Now);
        return new()
        {
            CompanyId = Company, ReturnInvoiceId = invoice.Id, OriginalInvoiceId = original.Id, Status = (int)invoice.Status, Version = invoice.Version,
            PayableAmount = invoice.Amounts!.Payable, PreparedBy = invoice.PreparedBy, ApprovedBy = invoice.ApprovedBy,
            OfficialDocumentNo = invoice.Official?.DocumentNo, SnapshotJson = JsonSerializer.Serialize(invoice.Capture(), Json),
        };
    }

    [Fact]
    public void Candidates_are_the_billed_returned_goods_without_a_living_document()
    {
        var invoice = Invoice(5m);
        var portion = Portion(Return(kg: 8m)); // Three of the eight belong to another invoice of the receipt.
        var item = Assert.Single(PurchaseSupplierReturnPendingReadPort.Candidates(invoice, [portion], []));
        Assert.Equal((invoice.Lines[0].Id, portion.SupplierReturnLineId, "5", "5"), (item.OriginalInvoiceLineId, item.SupplierReturnLineId, item.Quantity, item.QuantityKg));

        Assert.Equal("3", Assert.Single(PurchaseSupplierReturnPendingReadPort.Candidates(invoice, [portion],
            [Share(portion, Guid.NewGuid(), invoice, 2m)])).Quantity);
        Assert.Empty(PurchaseSupplierReturnPendingReadPort.Candidates(invoice, [portion], [Share(portion, Guid.NewGuid(), invoice, 5m)]));
        // Pieces without a recorded purchase quantity are shown, but nobody can bill a guess.
        Assert.Null(Assert.Single(PurchaseSupplierReturnPendingReadPort.Candidates(invoice, [Portion(Return(kg: 2m), kilogram: false)], [])).Quantity);
        Assert.Empty(PurchaseSupplierReturnPendingReadPort.Candidates(invoice, [Portion(Return(PurchaseSupplierReturnStatus.Recorded, 2m)) with { GoodsAcceptanceId = Guid.NewGuid() }], []));
    }

    private static string Allocation(string pendingKg, params (Guid Event, Guid Invoice, Guid Line, string Kg)[] sources) => JsonSerializer.Serialize(new
    {
        Selection = new PurchaseSupplierReturnCostAllocationV1("v1", new(false, pendingKg, pendingKg),
            sources.Select(source => new PurchaseSupplierReturnInvoicedSourceSelectionV1(source.Event, false, source.Kg, source.Kg)).ToArray()),
        InvoiceSources = sources.Select(source => new PurchaseSupplierReturnInvoiceSourceLabelV1(source.Event, source.Invoice, source.Line, "SENTETIK", 1)).ToArray(),
    }, Json);

    [Fact]
    public void An_uninvoiced_return_is_held_back_at_the_original_lines_amount()
    {
        var invoice = Invoice();
        var answer = PurchaseSupplierReturnPendingReadPort.Answer(invoice, [invoice], [Portion(Return())], [], Documents());
        Assert.Equal((PurchaseSupplierReturnPendingStatesV1.Amount, 20m), (answer.State, answer.PendingPayable));
        var waiting = Assert.Single(answer.Returns);
        Assert.Equal((2m, null, false), (waiting.QuantityKg, waiting.ReturnInvoiceId, waiting.SharedWithOtherInvoices));
    }

    [Theory] // 2 kg of a line billed at 10: the invoice says 20.
    [InlineData("10", "Amount", "20")] // Equal prices: nothing is open.
    [InlineData("12", "Amount", "24")] // The larger candidate is held, the rest of the invoice stays payable.
    [InlineData("8", "Amount", "20")]
    [InlineData(null, "AmountUnavailable", null)] // No order price to compare with.
    public void A_quantity_return_holds_the_larger_of_the_invoice_and_the_order_amount(string? orderPrice, string state, string? expected)
    {
        var invoice = Invoice();
        var portion = Portion(Return()) with { IsQuantityReturn = true, OrderNetUnitPrice = Number(orderPrice) };
        var answer = PurchaseSupplierReturnPendingReadPort.Answer(invoice, [invoice], [portion], [], Documents());
        Assert.Equal((state, Number(expected)), (answer.State, answer.PendingPayable));

        static decimal? Number(string? text) => text is null ? null : decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
    }

    [Fact]
    public void An_unknown_quantity_holds_the_most_it_can_be_and_never_zero()
    {
        var invoice = Invoice();
        var row = Return();
        foreach (var portion in new[] { Portion(row, kilogram: false), Portion(row) with { Quantity = 0m, MostQuantity = null } })
        {
            var answer = PurchaseSupplierReturnPendingReadPort.Answer(invoice, [invoice], [portion], [], Documents());
            Assert.Equal((PurchaseSupplierReturnPendingStatesV1.Amount, 100m), (answer.State, answer.PendingPayable));
            Assert.Equal([PurchaseSupplierReturnHoldReasonsV1.QuantityUnknown], answer.HoldReasons);
        }

        var bounded = Portion(row) with { Quantity = null, MostQuantity = 3m };
        Assert.Equal(30m, PurchaseSupplierReturnPendingReadPort.Answer(invoice, [invoice], [bounded], [], Documents()).PendingPayable);
        row.LineageMode = (int)PurchaseSupplierReturnLineageModeV1.Quantity;
        Assert.True(Portion(row).IsQuantityReturn);
    }

    [Fact]
    public void Several_returns_of_one_receipt_never_hold_more_than_the_invoice_billed()
    {
        var invoice = Invoice(3m, accepted: 10m); // The other 7 of the receipt are on another invoice.
        var answer = PurchaseSupplierReturnPendingReadPort.Answer(invoice, [invoice], [Portion(Return()), Portion(Return())], [], Documents());
        Assert.Equal((PurchaseSupplierReturnPendingStatesV1.Amount, 30m), (answer.State, answer.PendingPayable));
    }

    /// <summary>4 units billed at 100; more than 4 went back, the rest of the receipt is another invoice's. "kg@order price", no price: an ordinary return.</summary>
    [Theory]
    [InlineData("4;4@105", "420", "PriceUndecided,ReturnUndecided")] // Read in the other order this held 400: 20 too much could be paid.
    [InlineData("4;4@95", "400", "PriceUndecided")] // The invoice price is the higher one either way.
    [InlineData("3;2@105;2@110", "430", "PriceUndecided,ReturnUndecided")]
    [InlineData("1.103@105.0033;1.111@105.0033;2.507@105.0033", "420.01", "PriceUndecided")] // One price: 4 x 105.0033, whichever return was cut.
    [InlineData("4;4", "400", null)] // Exact.
    [InlineData("1;2@105", "310", "PriceUndecided")] // All of it fits: every return counts in full.
    [InlineData("4;4@", null, "PriceUndecided,ReturnUndecided")] // One of them cannot be priced at all, so nothing bounds the amount.
    public void The_order_the_returns_are_read_in_never_changes_the_amount(string returns, string? expected, string? reasons)
    {
        var invoice = Invoice(4m, accepted: 20m, price: 100m);
        var portions = returns.Split(';').Select(text => text.Split('@')).Select(part => Portion(Return(kg: Number(part[0]))) with
        {
            IsQuantityReturn = part.Length > 1, OrderNetUnitPrice = part.Length > 1 && part[1].Length > 0 ? Number(part[1]) : null,
        }).ToArray();
        var answers = Orders(portions).Select(order => PurchaseSupplierReturnPendingReadPort.Answer(invoice, [invoice], order, [], Documents())).ToArray();
        Assert.Equal([expected is null ? null : Number(expected)], answers.Select(answer => answer.PendingPayable).Distinct());
        Assert.Single(answers.Select(answer => answer.State).Distinct());
        Assert.All(answers, answer => Assert.Equal(answers[0].Returns, answer.Returns));
        Assert.All(answers, answer => Assert.Equal(reasons, answer.HoldReasons is null ? null : string.Join(',', answer.HoldReasons)));

        static decimal Number(string text) => decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
        static IEnumerable<PurchaseSupplierReturnPortion[]> Orders(PurchaseSupplierReturnPortion[] items) => items.Length < 2 ? [items]
            : items.SelectMany((item, index) => Orders([.. items[..index], .. items[(index + 1)..]]).Select(rest => (PurchaseSupplierReturnPortion[])[item, .. rest]));
    }

    [Theory]
    [InlineData(PurchaseSupplierReturnStatus.PendingCostException)]
    [InlineData(PurchaseSupplierReturnStatus.Rejected)]
    public void Goods_that_never_left_wait_for_nothing(PurchaseSupplierReturnStatus status) =>
        Assert.Empty(PurchaseSupplierReturnPortion.Of(Return(status), _ => true));

    [Fact]
    public void A_return_the_invoice_already_deducted_was_never_billed()
    {
        var row = Return(undo: 2m);
        var invoice = Invoice(8m, row.ReturnId, accepted: 10m);
        Assert.Equal(PurchaseSupplierReturnPendingStatesV1.None,
            PurchaseSupplierReturnPendingReadPort.Answer(invoice, [invoice], [Portion(row)], [], Documents()).State);
    }

    [Fact]
    public void A_receipt_billed_by_two_invoices_waits_on_both_until_one_is_chosen()
    {
        var (first, second) = (Invoice(6m), Invoice(4m));
        var portion = Portion(Return());
        foreach (var invoice in new[] { first, second })
            Assert.True(Assert.Single(PurchaseSupplierReturnPendingReadPort.Answer(invoice, [first, second], [portion], [], Documents()).Returns).SharedWithOtherInvoices);

        var document = Document(first, portion, 2m, PurchaseSupplierReturnInvoiceStatus.Approved);
        var documents = Documents(document);
        var shares = new[] { Share(portion, document.ReturnInvoiceId, first, 2m) };
        var chosen = PurchaseSupplierReturnPendingReadPort.Answer(first, [first, second], [portion], shares, documents);
        Assert.Equal((PurchaseSupplierReturnPendingStatesV1.Amount, 20m), (chosen.State, chosen.PendingPayable));
        Assert.Equal(PurchaseSupplierReturnPendingStatesV1.None,
            PurchaseSupplierReturnPendingReadPort.Answer(second, [first, second], [portion], shares, documents).State);
    }

    [Theory]
    [InlineData(PurchaseSupplierReturnInvoiceStatus.Draft, PurchaseSupplierReturnPendingStatesV1.Amount)]
    [InlineData(PurchaseSupplierReturnInvoiceStatus.Approved, PurchaseSupplierReturnPendingStatesV1.Amount)]
    [InlineData(PurchaseSupplierReturnInvoiceStatus.FinancePending, PurchaseSupplierReturnPendingStatesV1.Amount)]
    [InlineData(PurchaseSupplierReturnInvoiceStatus.FinanceAccepted, PurchaseSupplierReturnPendingStatesV1.None)]
    public void The_amount_waits_in_every_state_until_the_Finance_acceptance_ends_it(PurchaseSupplierReturnInvoiceStatus status, string expected)
    {
        var invoice = Invoice();
        var portion = Portion(Return());
        var document = Document(invoice, portion, 2m, status);
        var answer = PurchaseSupplierReturnPendingReadPort.Answer(invoice, [invoice], [portion], [Share(portion, document.ReturnInvoiceId, invoice, 2m)],
            Documents(document));
        Assert.Equal((expected, expected == PurchaseSupplierReturnPendingStatesV1.None ? null : 20m), (answer.State, answer.PendingPayable));
    }

    [Fact]
    public void A_partly_invoiced_return_holds_the_document_and_the_rest_without_counting_either_twice()
    {
        var invoice = Invoice();
        var portion = Portion(Return());
        var document = Document(invoice, portion, 1.5m, PurchaseSupplierReturnInvoiceStatus.Approved);
        var answer = PurchaseSupplierReturnPendingReadPort.Answer(invoice, [invoice], [portion], [Share(portion, document.ReturnInvoiceId, invoice, 1.5m)],
            Documents(document));
        Assert.Equal((PurchaseSupplierReturnPendingStatesV1.Amount, 20m), (answer.State, answer.PendingPayable));
        Assert.Equal([1.5m, 0.5m], answer.Returns.Select(item => item.QuantityKg));
        Assert.Throws<InvalidOperationException>(() => PurchaseSupplierReturnPendingReadPort.Answer(invoice, [invoice], [portion],
            [Share(portion, document.ReturnInvoiceId, invoice, 3m)], Documents(document)));
    }

    [Fact]
    public void The_preparers_source_choice_excludes_the_not_invoiced_part_and_the_other_invoices()
    {
        var (named, other) = (Invoice(6m), Invoice(4m));
        var row = Return(undo: 2m);
        row.CostAllocationJson = Allocation("0.5", (Guid.NewGuid(), named.Id, named.Lines[0].Id, "1.5"));
        var portion = Portion(row);
        Assert.Equal((1.5m, 1.5m), (portion.BilledKg, portion.Quantity));
        Assert.False(Assert.Single(PurchaseSupplierReturnPendingReadPort.Answer(named, [named, other], [portion], [], Documents()).Returns).SharedWithOtherInvoices);
        Assert.Equal(PurchaseSupplierReturnPendingStatesV1.None,
            PurchaseSupplierReturnPendingReadPort.Answer(other, [named, other], [portion], [], Documents()).State);

        row.CostAllocationJson = Allocation("2");
        Assert.Equal(PurchaseSupplierReturnPendingStatesV1.None,
            PurchaseSupplierReturnPendingReadPort.Answer(named, [named], [Portion(row)], [], Documents()).State);
    }

    [Fact]
    public void A_lineage_return_waits_per_receipt_part_and_a_piece_quantity_is_never_derived_from_kilograms()
    {
        var row = Return(kg: 5m);
        row.LineagePartsJson = JsonSerializer.Serialize(new[]
        {
            new PurchaseSupplierReturnLineagePartV1(Acceptance, Order, OrderLine, row.ReturnLineId, row.MovementId, 3m,
                PurchaseSupplierReturnCostBasis.InvoiceUnitCost, 1m, PendingKg: "1", Invoiced: [new(Guid.NewGuid(), "2")]),
            new PurchaseSupplierReturnLineagePartV1(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 2m,
                PurchaseSupplierReturnCostBasis.InvoiceUnitCost, 1m),
        }, Json);
        var parts = PurchaseSupplierReturnPortion.Of(row, line => line == OrderLine);
        Assert.Equal([(2m, 2m), (2m, null)], parts.Select(part => (part.BilledKg, part.Quantity)));
        Assert.Null(Portion(Return(), kilogram: false).Quantity);
        Assert.Equal(7m, Portion(Return(undo: 7m), kilogram: false).Quantity);
    }

    [Theory]
    [InlineData(PurchaseSupplierReturnLineageModeV1.Quantity, true)]
    [InlineData(PurchaseSupplierReturnLineageModeV1.Lineage, false)]
    public void A_return_stored_with_its_receipt_part_keeps_its_kind_and_its_recorded_price(PurchaseSupplierReturnLineageModeV1 mode, bool quantityReturn)
    {
        var row = Return(kg: 5m);
        row.LineageMode = (int)mode;
        row.LineagePartsJson = JsonSerializer.Serialize(new[]
        {
            new PurchaseSupplierReturnLineagePartV1(Acceptance, Order, OrderLine, row.ReturnLineId, row.MovementId, 5m,
                PurchaseSupplierReturnCostBasis.InvoiceUnitCost, 1m, SupplierUnitPriceTry: quantityReturn ? 11m : null),
        }, Json);
        var portion = Portion(row);
        Assert.Equal((quantityReturn, quantityReturn ? 11m : null), (portion.IsQuantityReturn, portion.OrderNetUnitPrice));
    }

    [Fact]
    public void The_migration_is_pure_DDL_and_its_Down_refuses_while_a_record_or_event_exists()
    {
        var migration = new AddSupplierReturnInvoices();
        Assert.Empty(migration.UpOperations.OfType<SqlOperation>());
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
        foreach (var fact in new[] { "THROW 52624", "[SupplierReturnInvoices]", "[SupplierReturnInvoiceAttempts]", PurchaseSupplierReturnInvoiceFinalizedEventV1.EventType })
            Assert.Contains(fact, guard.Sql, StringComparison.Ordinal);
        var share = Assert.Single(migration.UpOperations.OfType<CreateIndexOperation>(), index => index.Name == "UX_SupplierReturnInvoiceShares_LivingShare");
        Assert.True(share.IsUnique);
        Assert.Equal("[Released] = 0", share.Filter);
    }
}
