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

    private static PurchaseIncomingInvoiceSnapshot Invoice(decimal quantity = 10m, Guid? deductedReturn = null, decimal? accepted = null)
    {
        var (line, unit, supplier, account, currency) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var amounts = new PurchaseInvoiceAmounts(quantity * 10m, 0m, 0m);
        var invoice = PurchaseIncomingInvoice.Record(Guid.NewGuid(), Company, supplier, account, currency, currency, 2, 2, null,
            new(Guid.NewGuid(), 1, new string('a', 64), "SENTETIK", Guid.NewGuid(), new(2026, 12, 1)), amounts, null,
            [new(line, 1, Guid.NewGuid(), unit, quantity, "RawMaterial", "production-input", 0m, amounts, null)],
            [new(Guid.NewGuid(), Guid.NewGuid(), 1, new(2027, 1, 1), amounts.Payable, null)], "recorder", Now);
        invoice.Match(1, [new(Company, line, Acceptance, Order, OrderLine, 1, supplier, account, currency, unit, quantity, amounts.Net, null,
            new(2026, 11, 30), AcceptedQuantity: accepted ?? quantity,
            ReceiptAdjustments: deductedReturn is { } id ? [new(id, 2m, true)] : [])], new(Guid.NewGuid(), 1, 0m, 0m), "matcher");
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

    private static PurchaseSupplierReturnInvoiceShareRow Share(PurchaseSupplierReturnPortion portion, Guid document, Guid original, decimal kg) => new()
    {
        CompanyId = Company, ReturnInvoiceId = document, SupplierReturnId = portion.SupplierReturnId, SupplierReturnLineId = portion.SupplierReturnLineId,
        OriginalInvoiceId = original, GoodsAcceptanceId = portion.GoodsAcceptanceId, Quantity = kg, QuantityKg = kg,
    };

    private static Dictionary<Guid, PurchaseSupplierReturnInvoiceRow> Documents(params (Guid Id, PurchaseSupplierReturnInvoiceStatus Status, decimal? Payable)[] rows) =>
        rows.ToDictionary(row => row.Id, row => new PurchaseSupplierReturnInvoiceRow { ReturnInvoiceId = row.Id, Status = (int)row.Status, PayableAmount = row.Payable });

    private static string Allocation(string pendingKg, params (Guid Event, Guid Invoice, Guid Line, string Kg)[] sources) => JsonSerializer.Serialize(new
    {
        Selection = new PurchaseSupplierReturnCostAllocationV1("v1", new(false, pendingKg, pendingKg),
            sources.Select(source => new PurchaseSupplierReturnInvoicedSourceSelectionV1(source.Event, false, source.Kg, source.Kg)).ToArray()),
        InvoiceSources = sources.Select(source => new PurchaseSupplierReturnInvoiceSourceLabelV1(source.Event, source.Invoice, source.Line, "SENTETIK", 1)).ToArray(),
    }, Json);

    [Fact]
    public void An_uninvoiced_return_makes_the_amount_unavailable_and_never_zero()
    {
        var invoice = Invoice();
        var answer = PurchaseSupplierReturnPendingReadPort.Answer(invoice, [invoice], [Portion(Return())], [], Documents());
        Assert.Equal((PurchaseSupplierReturnPendingStatesV1.AmountUnavailable, null), (answer.State, answer.PendingPayable));
        var waiting = Assert.Single(answer.Returns);
        Assert.Equal((2m, null, false), (waiting.QuantityKg, waiting.ReturnInvoiceId, waiting.SharedWithOtherInvoices));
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

        var document = Guid.NewGuid();
        var documents = Documents((document, PurchaseSupplierReturnInvoiceStatus.Approved, 20m));
        var shares = new[] { Share(portion, document, first.Id, 2m) };
        var chosen = PurchaseSupplierReturnPendingReadPort.Answer(first, [first, second], [portion], shares, documents);
        Assert.Equal((PurchaseSupplierReturnPendingStatesV1.Amount, 20m), (chosen.State, chosen.PendingPayable));
        Assert.Equal(PurchaseSupplierReturnPendingStatesV1.None,
            PurchaseSupplierReturnPendingReadPort.Answer(second, [first, second], [portion], shares, documents).State);
    }

    [Theory]
    [InlineData(PurchaseSupplierReturnInvoiceStatus.Draft, PurchaseSupplierReturnPendingStatesV1.AmountUnavailable)]
    [InlineData(PurchaseSupplierReturnInvoiceStatus.Approved, PurchaseSupplierReturnPendingStatesV1.Amount)]
    [InlineData(PurchaseSupplierReturnInvoiceStatus.FinancePending, PurchaseSupplierReturnPendingStatesV1.Amount)]
    [InlineData(PurchaseSupplierReturnInvoiceStatus.FinanceAccepted, PurchaseSupplierReturnPendingStatesV1.None)]
    public void Only_an_approved_amount_is_answered_and_the_Finance_acceptance_ends_the_wait(PurchaseSupplierReturnInvoiceStatus status, string expected)
    {
        var invoice = Invoice();
        var portion = Portion(Return());
        var document = Guid.NewGuid();
        Assert.Equal(expected, PurchaseSupplierReturnPendingReadPort.Answer(invoice, [invoice], [portion], [Share(portion, document, invoice.Id, 2m)],
            Documents((document, status, 20m))).State);
    }

    [Fact]
    public void A_partly_invoiced_return_keeps_the_rest_waiting_without_an_amount()
    {
        var invoice = Invoice();
        var portion = Portion(Return());
        var document = Guid.NewGuid();
        var answer = PurchaseSupplierReturnPendingReadPort.Answer(invoice, [invoice], [portion], [Share(portion, document, invoice.Id, 1.5m)],
            Documents((document, PurchaseSupplierReturnInvoiceStatus.Approved, 15m)));
        Assert.Equal((PurchaseSupplierReturnPendingStatesV1.AmountUnavailable, null), (answer.State, answer.PendingPayable));
        Assert.Equal([1.5m, 0.5m], answer.Returns.Select(item => item.QuantityKg));
        Assert.Throws<InvalidOperationException>(() => PurchaseSupplierReturnPendingReadPort.Answer(invoice, [invoice], [portion],
            [Share(portion, document, invoice.Id, 3m)], Documents((document, PurchaseSupplierReturnInvoiceStatus.Approved, 15m))));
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
