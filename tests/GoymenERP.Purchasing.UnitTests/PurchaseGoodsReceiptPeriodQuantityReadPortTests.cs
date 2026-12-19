using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Purchasing.UnitTests;

/// <summary>
/// YOL-D143 / S-22 (#1189 7871425141: the purchase side starts from the goods receipt date), over the in-memory store: the report
/// centre's period read answers the context company's goods receipt shares by their receipt time and its receipt corrections by
/// their recorded time — inclusive start, exclusive end — each in its order line's unit with the recorded weighed kilograms; a
/// supplier return is not a fact; another company's rows are never read. The same read on SQL Server:
/// <c>PurchasingSqlServerRelationalAcceptanceTests.GoodsReceiptPeriodQuantities</c>. SENTETIK.
/// </summary>
public sealed class PurchaseGoodsReceiptPeriodQuantityReadPortTests
{
    private static readonly Guid CompanyA = Guid.Parse("a1000000-0000-4000-8000-000000000001");
    private static readonly Guid CompanyB = Guid.Parse("a1000000-0000-4000-8000-000000000002");
    private static readonly Guid KgUnit = Guid.Parse("a2000000-0000-4000-8000-000000000001");
    private static readonly Guid PieceUnit = Guid.Parse("a2000000-0000-4000-8000-000000000002");
    private static readonly Guid MetreUnit = Guid.Parse("a2000000-0000-4000-8000-000000000003");
    private static readonly Guid Product = Guid.Parse("a3000000-0000-4000-8000-000000000001");
    private static readonly DateTimeOffset From = new(2026, 11, 30, 21, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset To = new(2026, 12, 31, 21, 0, 0, TimeSpan.Zero);

    private static Guid Id(int number) => Guid.Parse($"a4000000-0000-4000-8000-{number:D12}");

    [Fact]
    public async Task Receipts_and_corrections_of_the_window_are_read_in_time_order_with_unit_and_kilograms_and_returns_are_not_facts()
    {
        var name = Seed();
        await using var context = Context(name, CompanyA, out var company);
        var answer = await new PurchaseGoodsReceiptPeriodQuantityReadPort(context, company).ReadAsync(CompanyA, From, To);

        Assert.Equal((PurchaseGoodsReceiptPeriodQuantityOutcomeV1.Found, CompanyA), (answer.Outcome, answer.CompanyId));
        Assert.Equal(new[]
        {
            // The first instant of the window is in it (inclusive).
            new PurchaseGoodsReceiptPeriodQuantityLineV1(PurchaseGoodsReceiptPeriodQuantityKindV1.Accepted, Id(11), Id(11), Id(1), Id(2), From,
                Product, KgUnit, 1000m, null),
            // A piece receipt with its weighed kilograms.
            new PurchaseGoodsReceiptPeriodQuantityLineV1(PurchaseGoodsReceiptPeriodQuantityKindV1.Accepted, Id(12), Id(12), Id(1), Id(3),
                From.AddDays(5), Product, PieceUnit, 30m, 612.5m),
            // A correction of the first receipt: what it took back, in the line's unit, by its own recorded time.
            new PurchaseGoodsReceiptPeriodQuantityLineV1(PurchaseGoodsReceiptPeriodQuantityKindV1.Corrected, Id(21), Id(11), Id(1), Id(2),
                From.AddDays(6), Product, KgUnit, 100m, null),
            // The last instant before the end is in it.
            new PurchaseGoodsReceiptPeriodQuantityLineV1(PurchaseGoodsReceiptPeriodQuantityKindV1.Accepted, Id(13), Id(13), Id(1), Id(2),
                To.AddTicks(-1), Product, KgUnit, 5m, null),
        }, answer.Lines.ToArray());
    }

    [Fact]
    public async Task Another_company_is_denied_and_its_rows_are_never_part_of_the_context_companys_answer()
    {
        var name = Seed();
        await using (var context = Context(name, CompanyA, out var company))
        {
            var port = new PurchaseGoodsReceiptPeriodQuantityReadPort(context, company);
            var foreign = await port.ReadAsync(CompanyB, From, To);
            Assert.Equal((PurchaseGoodsReceiptPeriodQuantityOutcomeV1.Denied, CompanyB, 0), (foreign.Outcome, foreign.CompanyId, foreign.Lines.Count));
            Assert.DoesNotContain((await port.ReadAsync(CompanyA, From, To)).Lines, line => line.FactId == Id(91) || line.FactId == Id(92));
        }

        await using (var context = Context(name, CompanyB, out var company))
        {
            var answer = await new PurchaseGoodsReceiptPeriodQuantityReadPort(context, company).ReadAsync(CompanyB, From, To);
            Assert.Equal(new[] { Id(91), Id(92) }, answer.Lines.Select(line => line.FactId).ToArray());
        }

        await using var unresolved = new PurchasingDbContext(new DbContextOptionsBuilder<PurchasingDbContext>().UseInMemoryDatabase(name).Options,
            new CompanyContext());
        var denied = await new PurchaseGoodsReceiptPeriodQuantityReadPort(unresolved, new CompanyContext()).ReadAsync(CompanyA, From, To);
        Assert.Equal(PurchaseGoodsReceiptPeriodQuantityOutcomeV1.Denied, denied.Outcome);
    }

    [Fact]
    public async Task A_broken_stored_fact_fails_closed_and_a_reversed_or_too_long_window_is_refused()
    {
        var name = Seed();
        await using (var writer = Context(name, CompanyA, out _))
        {
            // A share whose order line is not stored: the owner's own record breaks its shape.
            writer.Acceptances.Add(Share(CompanyA, Id(14), Id(1), Id(9), From.AddDays(1), 1m, null));
            await writer.SaveChangesAsync();
        }

        await using var context = Context(name, CompanyA, out var company);
        var port = new PurchaseGoodsReceiptPeriodQuantityReadPort(context, company);
        var broken = await port.ReadAsync(CompanyA, From, To);
        Assert.Equal((PurchaseGoodsReceiptPeriodQuantityOutcomeV1.Unavailable, 0), (broken.Outcome, broken.Lines.Count));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => port.ReadAsync(CompanyA, From, From));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            port.ReadAsync(CompanyA, From, From + PurchaseGoodsReceiptPeriodQuantityRulesV1.MaximumWindow + TimeSpan.FromTicks(1)));
    }

    [Fact]
    public async Task Recorded_supplier_returns_of_the_window_carry_the_owner_quantity_in_the_line_unit_and_pending_or_rejected_are_not_facts()
    {
        var name = Seed();
        await using (var writer = Context(name, CompanyA, out _))
        {
            writer.OrderLines.Add(Line(CompanyA, Id(1), Id(4), 3, MetreUnit));
            writer.SupplierReturns.AddRange(
                // A receipt-adjusting return on the invoice cost: recorded when requested; its undo quantity is in the line unit.
                Return(CompanyA, Id(31), Id(12), Id(1), Id(3), requestedAt: From, undo: 3m, kg: 61.25m),
                // A non-adjusting return of a kg line: its kilograms are the line-unit quantity.
                Return(CompanyA, Id(32), Id(11), Id(1), Id(2), requestedAt: From.AddDays(1), undo: null, kg: 40m),
                // A non-adjusting return of a metre line: no metres recorded, never guessed from its kilograms.
                Return(CompanyA, Id(33), Id(11), Id(1), Id(4), requestedAt: From.AddDays(2), undo: null, kg: 12m),
                // A manual-cost return counts by its approval, not its request (requested before the window, approved in it).
                Return(CompanyA, Id(34), Id(11), Id(1), Id(2), requestedAt: From.AddDays(-5), undo: null, kg: 7m, status: 2, decidedAt: To.AddTicks(-1)),
                // Pending and rejected returns left no stock: not facts. Approved after the window: not in it.
                Return(CompanyA, Id(35), Id(11), Id(1), Id(2), requestedAt: From.AddDays(3), undo: null, kg: 5m, status: 1),
                Return(CompanyA, Id(36), Id(11), Id(1), Id(2), requestedAt: From.AddDays(3), undo: null, kg: 5m, status: 3, decidedAt: From.AddDays(4)),
                Return(CompanyA, Id(37), Id(11), Id(1), Id(2), requestedAt: From.AddDays(3), undo: null, kg: 5m, status: 2, decidedAt: To),
                // Requested just outside on both ends.
                Return(CompanyA, Id(38), Id(11), Id(1), Id(2), requestedAt: From.AddTicks(-1), undo: null, kg: 5m),
                Return(CompanyA, Id(39), Id(11), Id(1), Id(2), requestedAt: To, undo: null, kg: 5m));
            await writer.SaveChangesAsync();
        }

        await using (var writer = Context(name, CompanyB, out _))
        {
            writer.SupplierReturns.Add(Return(CompanyB, Id(93), Id(91), Id(8), Id(7), requestedAt: From.AddDays(2), undo: null, kg: 9m));
            await writer.SaveChangesAsync();
        }

        await using (var context = Context(name, CompanyA, out var company))
        {
            var port = new PurchaseGoodsReceiptPeriodQuantityReadPort(context, company);
            var answer = await port.ReadRecordedSupplierReturnsAsync(CompanyA, From, To);
            Assert.Equal((PurchaseGoodsReceiptPeriodQuantityOutcomeV1.Found, CompanyA), (answer.Outcome, answer.CompanyId));
            Assert.Equal(new[]
            {
                new PurchaseSupplierReturnPeriodQuantityLineV1(Id(31), Id(12), Id(1), Id(3), From, Product, PieceUnit, 3m, 61.25m),
                new PurchaseSupplierReturnPeriodQuantityLineV1(Id(32), Id(11), Id(1), Id(2), From.AddDays(1), Product, KgUnit, 40m, 40m),
                new PurchaseSupplierReturnPeriodQuantityLineV1(Id(33), Id(11), Id(1), Id(4), From.AddDays(2), Product, MetreUnit, null, 12m),
                new PurchaseSupplierReturnPeriodQuantityLineV1(Id(34), Id(11), Id(1), Id(2), To.AddTicks(-1), Product, KgUnit, 7m, 7m),
            }, answer.Lines.ToArray());
            var foreign = await port.ReadRecordedSupplierReturnsAsync(CompanyB, From, To);
            Assert.Equal((PurchaseGoodsReceiptPeriodQuantityOutcomeV1.Denied, 0), (foreign.Outcome, foreign.Lines.Count));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => port.ReadRecordedSupplierReturnsAsync(CompanyA, From, From));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
                port.ReadRecordedSupplierReturnsAsync(CompanyA, From, From + PurchaseGoodsReceiptPeriodQuantityRulesV1.MaximumWindow + TimeSpan.FromTicks(1)));
        }

        await using (var context = Context(name, CompanyB, out var company))
        {
            var answer = await new PurchaseGoodsReceiptPeriodQuantityReadPort(context, company).ReadRecordedSupplierReturnsAsync(CompanyB, From, To);
            Assert.Equal(new[] { Id(93) }, answer.Lines.Select(line => line.ReturnId).ToArray());
        }

        await using (var writer = Context(name, CompanyA, out _))
        {
            // A recorded return whose order line is not stored: the owner's own record breaks its shape.
            writer.SupplierReturns.Add(Return(CompanyA, Id(40), Id(11), Id(1), Id(9), requestedAt: From.AddDays(1), undo: null, kg: 1m));
            await writer.SaveChangesAsync();
        }

        await using (var context = Context(name, CompanyA, out var company))
        {
            var broken = await new PurchaseGoodsReceiptPeriodQuantityReadPort(context, company).ReadRecordedSupplierReturnsAsync(CompanyA, From, To);
            Assert.Equal((PurchaseGoodsReceiptPeriodQuantityOutcomeV1.Unavailable, 0), (broken.Outcome, broken.Lines.Count));
        }

        await using var unresolved = new PurchasingDbContext(new DbContextOptionsBuilder<PurchasingDbContext>().UseInMemoryDatabase(name).Options,
            new CompanyContext());
        var denied = await new PurchaseGoodsReceiptPeriodQuantityReadPort(unresolved, new CompanyContext()).ReadRecordedSupplierReturnsAsync(CompanyA, From, To);
        Assert.Equal(PurchaseGoodsReceiptPeriodQuantityOutcomeV1.Denied, denied.Outcome);
    }

    private static PurchaseSupplierReturnRow Return(Guid company, Guid id, Guid acceptance, Guid order, Guid line, DateTimeOffset requestedAt,
        decimal? undo, decimal kg, int status = 2, DateTimeOffset? decidedAt = null) => new()
    {
        CompanyId = company, ReturnId = id, ReturnLineId = Guid.NewGuid(), OrderId = order, LineId = line, GoodsAcceptanceId = acceptance,
        MovementId = Guid.NewGuid(), Status = status, Version = decidedAt is null ? 1 : 2, SourceBlock = "Free", QuantityKg = kg,
        // A manual cost is decided (or waits); an invoice cost is recorded at once.
        CostBasis = decidedAt is not null || status == 1 ? 2 : 1, UnitCostTryPerKg = 10m, ExpectedPurchaseOrderVersion = undo is null ? null : 3,
        UndoQuantity = undo, Reason = "SENTETIK iade", OccurredAtUtc = requestedAt, RequestedBy = "SENTETIK-maker", RequestedAtUtc = requestedAt,
        DecidedBy = decidedAt is null ? null : "SENTETIK-checker", DecidedAtUtc = decidedAt, DecisionReason = status == 3 ? "SENTETIK red" : null,
        CorrelationId = "SENTETIK-correlation",
    };

    private static string Seed()
    {
        var name = "purchase-period-" + Guid.NewGuid().ToString("N");
        using (var context = Context(name, CompanyA, out _))
        {
            context.OrderLines.AddRange(Line(CompanyA, Id(1), Id(2), 1, KgUnit), Line(CompanyA, Id(1), Id(3), 2, PieceUnit));
            context.Acceptances.AddRange(
                Share(CompanyA, Id(11), Id(1), Id(2), From, 1000m, null),
                Share(CompanyA, Id(12), Id(1), Id(3), From.AddDays(5), 30m, 612.5m),
                Share(CompanyA, Id(13), Id(1), Id(2), To.AddTicks(-1), 5m, null),
                // Just outside the window on both ends.
                Share(CompanyA, Id(15), Id(1), Id(2), From.AddTicks(-1), 7m, null),
                Share(CompanyA, Id(16), Id(1), Id(2), To, 8m, null));
            context.ReceiptAdjustments.AddRange(
                Adjustment(CompanyA, Id(21), Id(11), Id(1), Id(2), From.AddDays(6), 100m, supplierReturn: false),
                // A supplier return is its own outgoing document, not a correction of the receipt.
                Adjustment(CompanyA, Id(22), Id(12), Id(1), Id(3), From.AddDays(7), 3m, supplierReturn: true),
                Adjustment(CompanyA, Id(23), Id(11), Id(1), Id(2), To, 50m, supplierReturn: false));
            context.SaveChanges();
        }

        // Another company's receipt and correction in the same window (written under that company, as the store allows).
        using (var context = Context(name, CompanyB, out _))
        {
            context.OrderLines.Add(Line(CompanyB, Id(8), Id(7), 1, KgUnit));
            context.Acceptances.Add(Share(CompanyB, Id(91), Id(8), Id(7), From.AddDays(2), 9m, null));
            context.ReceiptAdjustments.Add(Adjustment(CompanyB, Id(92), Id(91), Id(8), Id(7), From.AddDays(3), 1m, supplierReturn: false));
            context.SaveChanges();
        }

        return name;
    }

    private static PurchasingDbContext Context(string name, Guid companyId, out CompanyContext company)
    {
        company = new CompanyContext();
        company.Set(companyId);
        return new PurchasingDbContext(new DbContextOptionsBuilder<PurchasingDbContext>().UseInMemoryDatabase(name).Options, company);
    }

    private static PurchaseOrderLineRow Line(Guid company, Guid order, Guid line, int lineNo, Guid unit) => new()
    {
        CompanyId = company, OrderId = order, LineId = line, LineNo = lineNo, Kind = 1, ProductId = Product, ProductVersion = "1", UnitId = unit,
        UnitIsKilogram = unit == KgUnit, Ordered = 10000m,
    };

    private static PurchaseAcceptanceRow Share(Guid company, Guid acceptance, Guid order, Guid line, DateTimeOffset at, decimal quantity, decimal? kg) => new()
    {
        AcceptanceId = acceptance, CompanyId = company, OrderId = order, LineId = line, Quantity = quantity, MeasuredQuantityKg = kg,
        OrderVersionAfter = 2, RecordedAtUtc = at, IdempotencyKeyHash = new string('a', 64), RequestHash = new string('b', 64),
        ActorId = "SENTETIK-actor", CorrelationId = "SENTETIK-correlation", ResultJson = "{}",
    };

    private static PurchaseReceiptAdjustmentRow Adjustment(Guid company, Guid adjustment, Guid acceptance, Guid order, Guid line, DateTimeOffset at,
        decimal undo, bool supplierReturn) => new()
    {
        CompanyId = company, AdjustmentId = adjustment, OrderId = order, AcceptanceId = acceptance, LineId = line, UndoQuantity = undo,
        IsSupplierReturn = supplierReturn, OrderVersionAfter = 3, RecordedBy = "SENTETIK-actor", Reason = "SENTETIK düzeltme", RecordedAtUtc = at,
        CorrelationId = "SENTETIK-correlation", ResultJson = "{}",
    };
}
