using System.Data;
using System.Globalization;
using GoymenERP.BuildingBlocks.Concurrency;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Inventory.Infrastructure;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations;
using GoymenERP.Modules.Settings.Application;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Codes = GoymenERP.Modules.Inventory.Application.InventoryCustomerGoodsReceiptCodesV1;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>URT-D38 (AG-042): the customer goods receipt and its undo on real SQL. SENTETIK data only.</summary>
public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    /// <summary>
    /// Acceptance example: SENTETIK customer brings 2 coils (1,250.5 kg and 980 kg). Each gets its label, stands in the
    /// customer's name, and puts nothing into the company's stock value. The same key answers the same receipt; another
    /// payload under it, a taken label code and a missing weighing ticket write nothing; another company sees nothing.
    /// </summary>
    [SqlServerFact]
    public async Task Customer_goods_receipt_stocks_each_piece_for_its_customer_outside_the_company_stock_value()
    {
        await using var run = await Run.StartAsync();
        var location = await run.LocationOfAsync(CompanyA);
        var request = CustomerReceipt(location, "SYN-MM-1", "SYN-MM-2");
        InventoryCustomerGoodsReceiptResultV1 first;
        await using (var scope = run.Store(CompanyA))
        {
            first = await CustomerReceipts(run, scope, location).RecordAsync(request, CustomerReceiptMetadata(run, "mm-1"));
        }

        Assert.False(first.IsReplay);
        Assert.Equal(("2230.5", 2, "IRS-1", "T-9"),
            (first.Receipt.TotalKg, first.Receipt.Lines.Count, first.Receipt.DocumentNumber, first.Receipt.WeighingTicketNumber));
        Assert.Equal(("SYN-MM-1", "1250.5", 12, "SYN-RULO"), (first.Receipt.Lines[0].LabelCode, first.Receipt.Lines[0].QuantityKg,
            first.Receipt.Lines[0].PieceCount, first.Receipt.Lines[0].ProductCode));
        Assert.Equal(2, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM inventory.Balances WHERE CompanyId = @c AND OwnerKind = @k AND OwnerId = @o AND CustodianId = @c AND QuantityKg > 0",
            ("@c", CompanyA), ("@k", (int)StockPartyKind.Counterparty), ("@o", request.OwnerPartyId)));
        await AssertNoCompanyCostAsync(run, request.OwnerPartyId);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType = N'inventory.customer-goods-receipt.recorded.v1'"));

        await using (var scope = run.Store(CompanyA))
        {
            var service = CustomerReceipts(run, scope, location);
            var replay = await service.RecordAsync(request, CustomerReceiptMetadata(run, "mm-1") with { CorrelationId = "SENTETIK-again" });
            Assert.Equal((true, first.OriginalCorrelationId, request.ReceiptId),
                (replay.IsReplay, replay.OriginalCorrelationId, replay.Receipt.ReceiptId));
            await AssertReceiptRefusedAsync(409, Codes.IdempotencyConflict,
                () => service.RecordAsync(request with { Note = "başka" }, CustomerReceiptMetadata(run, "mm-1")));
            await AssertReceiptRefusedAsync(409, Codes.ReceiptConflict,
                () => service.RecordAsync(request, CustomerReceiptMetadata(run, "mm-2")));
            await AssertReceiptRefusedAsync(409, Codes.LabelCodeTaken,
                () => service.RecordAsync(CustomerReceipt(location, "SYN-MM-3", "SYN-MM-2"), CustomerReceiptMetadata(run, "mm-3")));
            await AssertReceiptRefusedAsync(400, InventoryRuleCodes.CustomerReceiptWeighingRequired,
                () => service.RecordAsync(CustomerReceipt(location, "SYN-MM-4") with { WeighingTicketNumber = null },
                    CustomerReceiptMetadata(run, "mm-4")));
        }

        await using (var scope = run.Store(CompanyA))
        {
            await AssertReceiptRefusedAsync(422, Codes.OwnerIneligible,
                () => CustomerReceipts(run, scope, location, new OwnerAccounts(customer: false, supplier: true))
                    .RecordAsync(CustomerReceipt(location, "SYN-MM-5"), CustomerReceiptMetadata(run, "mm-5")));
            var listed = Assert.Single((await CustomerReceipts(run, scope, location).ListAsync()).Items);
            Assert.Equal((request.ReceiptId, 2, 0, "2230.5"), (listed.ReceiptId, listed.LineCount, listed.ReversedLineCount, listed.TotalKg));
        }

        // Every refusal left nothing behind, not even the untaken label of a refused receipt.
        Assert.Equal((1, 2, 0), (await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.CustomerGoodsReceipts"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.CustomerGoodsReceiptLines"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Labels WHERE Code IN (N'SYN-MM-3', N'SYN-MM-4', N'SYN-MM-5')")));
        await using (var scope = run.Store(CompanyB))
        {
            var foreign = CustomerReceipts(run, scope, location, company: CompanyB);
            Assert.Empty((await foreign.ListAsync()).Items);
            await AssertReceiptRefusedAsync(404, Codes.NotFound, () => foreign.ReadAsync(request.ReceiptId));
        }
    }

    [SqlServerFact]
    public async Task Customer_goods_receipt_same_key_race_records_one_receipt()
    {
        await using var run = await Run.StartAsync();
        var location = await run.LocationOfAsync(CompanyA);
        var request = CustomerReceipt(location, "SYN-MM-RACE");
        async Task<InventoryCustomerGoodsReceiptResultV1> RecordAsync()
        {
            await using var scope = run.Store(CompanyA);
            return await CustomerReceipts(run, scope, location).RecordAsync(request, CustomerReceiptMetadata(run, "mm-race"));
        }

        var results = await Task.WhenAll(Task.Run(RecordAsync), Task.Run(RecordAsync));
        Assert.Single(results, result => result.IsReplay);
        Assert.Equal((1, 1), (await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.CustomerGoodsReceipts"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Balances b JOIN inventory.Labels l ON l.Id = b.LabelId "
                + "WHERE l.Code = N'SYN-MM-RACE' AND b.QuantityKg = 1250.5")));
    }

    /// <summary>
    /// A wrong piece leaves stock by one reverse movement of its whole weight and pieces; the receipt stays readable. A
    /// second undo, a stale label version and a blocked piece are refused and change nothing.
    /// </summary>
    [SqlServerFact]
    public async Task Customer_goods_receipt_line_is_undone_once_by_one_reverse_movement_while_untouched()
    {
        await using var run = await Run.StartAsync();
        var location = await run.LocationOfAsync(CompanyA);
        var request = CustomerReceipt(location, "SYN-MM-U1", "SYN-MM-U2");
        await using var scope = run.Store(CompanyA);
        var service = CustomerReceipts(run, scope, location);
        var receipt = (await service.RecordAsync(request, CustomerReceiptMetadata(run, "undo-seed"))).Receipt;
        var wrong = receipt.Lines[0];
        var undo = new ReverseInventoryCustomerGoodsReceiptLineV1(wrong.LabelVersion, "Yanlış müşteri");

        await AssertReceiptRefusedAsync(409, Codes.LabelVersionConflict, () => service.ReverseLineAsync(receipt.ReceiptId, wrong.LineId,
            undo with { ExpectedLabelVersion = "99" }, CustomerReceiptMetadata(run, "undo-stale")));
        var undone = await service.ReverseLineAsync(receipt.ReceiptId, wrong.LineId, undo, CustomerReceiptMetadata(run, "undo-1"));
        Assert.Equal("Yanlış müşteri", undone.Receipt.Lines[0].Reversal?.Reason);
        Assert.Null(undone.Receipt.Lines[1].Reversal);
        Assert.Equal((0m, 980m), (await LabelKgAsync(run, wrong.LabelId), await LabelKgAsync(run, receipt.Lines[1].LabelId)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM inventory.Movements m JOIN inventory.MovementLines l ON l.MovementId = m.Id "
            + "WHERE m.Kind = 18 AND l.LabelId = @l AND l.QuantityKg = 1250.5 AND l.PieceCount = 12", ("@l", wrong.LabelId)));
        await AssertNoCompanyCostAsync(run, request.OwnerPartyId);

        Assert.True((await service.ReverseLineAsync(receipt.ReceiptId, wrong.LineId, undo, CustomerReceiptMetadata(run, "undo-1"))).IsReplay);
        await AssertReceiptRefusedAsync(409, Codes.AlreadyReversed, () => service.ReverseLineAsync(receipt.ReceiptId, wrong.LineId,
            undo with { ExpectedLabelVersion = undone.Receipt.Lines[0].LabelVersion }, CustomerReceiptMetadata(run, "undo-2")));

        // The second piece is blocked meanwhile: it is no longer the untouched piece that was received.
        var other = receipt.Lines[1];
        await using (var seed = run.Store(CompanyA))
        {
            var label = (await seed.Labels.FindLabelAsync(other.LabelId))!;
            StockPosition Held(BlockState block) => new(CompanyA, new(StockPartyKind.Counterparty, request.OwnerPartyId),
                new(StockPartyKind.Company, CompanyA), location, label, block);
            await seed.Movements.RecordMovementAsync(Movement(CompanyA, StockMovementKind.Block, Out(Held(BlockState.Free), 980m),
                In(Held(BlockState.Blocked), 980m)), Metadata(run));
        }

        var blockedVersion = (await service.ReadAsync(receipt.ReceiptId)).Lines[1].LabelVersion;
        await AssertReceiptRefusedAsync(409, Codes.StockChanged, () => service.ReverseLineAsync(receipt.ReceiptId, other.LineId,
            new(blockedVersion, "Yanlış ürün"), CustomerReceiptMetadata(run, "undo-blocked")));
        Assert.Equal(980m, await LabelKgAsync(run, other.LabelId));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.CustomerGoodsReceiptReversals"));
    }

    /// <summary>
    /// A subcontract order takes only its own customer's piece: another customer's order and a company sale are refused, the
    /// same customer's order reserves it, and a reserved piece can no longer be undone.
    /// </summary>
    [SqlServerFact]
    public async Task Customer_goods_are_reserved_only_for_the_same_customer_and_then_cannot_be_undone()
    {
        await using var run = await Run.StartAsync();
        var location = await run.LocationOfAsync(CompanyA);
        var request = CustomerReceipt(location, "SYN-MM-OWN");
        await using var scope = run.Store(CompanyA);
        var service = CustomerReceipts(run, scope, location);
        var receipt = (await service.RecordAsync(request, CustomerReceiptMetadata(run, "own-seed"))).Receipt;
        var line = receipt.Lines[0];

        await using (var sales = run.Store(CompanyA))
        {
            var sale = await Assert.ThrowsAsync<InventoryAllocationException>(() => sales.Store.CreateAsync(
                AllocationRequest(new(line.LabelId, line.ProductId, long.Parse(line.LabelVersion, CultureInfo.InvariantCulture)), "1"), Metadata(run)));
            Assert.Equal((422, InventoryAllocationCodesV1.OwnerNotCompany), (sale.Status, sale.Code));
        }

        await Assert.ThrowsAnyAsync<Exception>(() => ReserveForSubcontractAsync(run, line, Guid.NewGuid(), "own-other"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Allocations WHERE LabelId = @l", ("@l", line.LabelId)));
        await ReserveForSubcontractAsync(run, line, request.OwnerPartyId, "own-same");
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM inventory.Allocations WHERE LabelId = @l AND Status = 1", ("@l", line.LabelId)));

        var version = (await service.ReadAsync(receipt.ReceiptId)).Lines[0].LabelVersion;
        await AssertReceiptRefusedAsync(409, Codes.AllocationConflict, () => service.ReverseLineAsync(receipt.ReceiptId, line.LineId,
            new(version, "Yanlış müşteri"), CustomerReceiptMetadata(run, "own-undo")));
    }

    /// <summary>
    /// Q-20261222-11 = A. Acceptance example: 5,000 kg declared, the dispatch document missing. While the goods wait there is no
    /// label, movement, balance or cost row. With both papers the same arrival is received once (4,980 kg weighed), in the
    /// customer's name; the same key answers the same receipt and a second receipt of the arrival is refused.
    /// </summary>
    [SqlServerFact]
    public async Task Customer_goods_without_papers_only_wait_and_are_received_once_when_the_papers_are_complete()
    {
        await using var run = await Run.StartAsync();
        var location = await run.LocationOfAsync(CompanyA);
        await using var scope = run.Store(CompanyA);
        var service = CustomerReceipts(run, scope, location);
        var receipt = CustomerReceipt(location, "SYN-WAIT-1");
        var request = new RecordInventoryCustomerGoodsArrivalV1(Guid.NewGuid(), receipt.OwnerPartyId, receipt.OwnerCompanyAccountId,
            location, DateTimeOffset.UtcNow.AddHours(-2), "GEC-1", DocumentMissing: true, WeighingMissing: false, "SENTETIK Sorumlu", "5000");

        var before = await StockRowsAsync(run);
        var waiting = await service.RecordArrivalAsync(request, CustomerReceiptMetadata(run, "wait-1"));
        Assert.Equal((false, "5000", (Guid?)null), (waiting.IsReplay, waiting.Arrival.DeclaredKg, waiting.Arrival.ReceiptId));
        Assert.True((await service.RecordArrivalAsync(request, CustomerReceiptMetadata(run, "wait-1"))).IsReplay);
        await AssertReceiptRefusedAsync(409, Codes.ArrivalReferenceTaken, () => service.RecordArrivalAsync(
            request with { ArrivalId = Guid.NewGuid() }, CustomerReceiptMetadata(run, "wait-2")));
        await AssertReceiptRefusedAsync(400, Codes.ValidationFailed, () => service.RecordArrivalAsync(
            request with { ArrivalId = Guid.NewGuid(), TemporaryReference = "GEC-2", ArrivedAtUtc = DateTimeOffset.UtcNow.AddHours(1) },
            CustomerReceiptMetadata(run, "wait-3")));
        Assert.Equal("GEC-1", Assert.Single((await service.ListArrivalsAsync()).Items).TemporaryReference);
        Assert.Equal(before, await StockRowsAsync(run));

        var complete = receipt with
        {
            ArrivalId = request.ArrivalId,
            Lines = [receipt.Lines[0] with { QuantityKg = "4980" }],
        };
        await AssertReceiptRefusedAsync(400, InventoryRuleCodes.CustomerReceiptDocumentRequired, () => service.RecordAsync(
            complete with { DocumentNumber = null, DocumentDate = null }, CustomerReceiptMetadata(run, "wait-4")));
        await AssertReceiptRefusedAsync(409, Codes.ArrivalMismatch, () => service.RecordAsync(
            complete with { OwnerPartyId = Guid.NewGuid() }, CustomerReceiptMetadata(run, "wait-5")));
        Assert.Equal("4980", (await service.RecordAsync(complete, CustomerReceiptMetadata(run, "wait-6"))).Receipt.TotalKg);
        Assert.True((await service.RecordAsync(complete, CustomerReceiptMetadata(run, "wait-6"))).IsReplay);
        await AssertReceiptRefusedAsync(409, Codes.ArrivalAccepted, () => service.RecordAsync(complete with
        {
            ReceiptId = Guid.NewGuid(),
            Lines = [complete.Lines[0] with { LabelCode = "SYN-WAIT-2" }],
        }, CustomerReceiptMetadata(run, "wait-7")));

        Assert.Empty((await service.ListArrivalsAsync()).Items);
        Assert.Equal((1, 4980m), (await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.CustomerGoodsReceipts"),
            await run.ScalarAsync<decimal>("SELECT SUM(QuantityKg) FROM inventory.Balances WHERE OwnerId = @o", ("@o", request.OwnerPartyId))));
        await AssertNoCompanyCostAsync(run, request.OwnerPartyId);

        await using var other = run.Store(CompanyB);
        // The customer has an account in B too, so only the arrival's company stands between B and A's waiting record.
        await AssertReceiptRefusedAsync(409, Codes.ArrivalMismatch, () => CustomerReceipts(run, other, location,
                new OwnerAccounts(company: CompanyB), CompanyB)
            .RecordAsync(complete with { ReceiptId = Guid.NewGuid() }, CustomerReceiptMetadata(run, "wait-8")));
    }

    /// <summary>
    /// Q-20261222-11 = A: with the dispatch document, the weighing ticket or both missing, the arrival is only a waiting record.
    /// Trying to receive it anyway is refused, and for that customer nothing exists of a label, a movement, a balance, a cost, an
    /// allocation or an issue to production. With both papers each arrival is received once.
    /// </summary>
    [SqlServerFact]
    public async Task Customer_goods_missing_either_paper_give_no_stock_label_cost_allocation_or_consumption()
    {
        await using var run = await Run.StartAsync();
        var location = await run.LocationOfAsync(CompanyA);
        await using var scope = run.Store(CompanyA);
        var service = CustomerReceipts(run, scope, location);
        var received = 0;
        foreach (var (document, weighing) in new[] { (true, false), (false, true), (true, true) })
        {
            var name = $"SYN-EKSIK-{received}";
            var receipt = CustomerReceipt(location, name);
            var arrival = new RecordInventoryCustomerGoodsArrivalV1(Guid.NewGuid(), receipt.OwnerPartyId, receipt.OwnerCompanyAccountId,
                location, DateTimeOffset.UtcNow.AddHours(-2), name, document, weighing, "SENTETIK Sorumlu", "1250.5");
            var before = await StockRowsAsync(run);
            await service.RecordArrivalAsync(arrival, CustomerReceiptMetadata(run, name));
            var complete = receipt with { ArrivalId = arrival.ArrivalId };
            var refused = await Assert.ThrowsAsync<InventoryCustomerGoodsReceiptException>(() => service.RecordAsync(complete with
            {
                DocumentNumber = document ? null : complete.DocumentNumber,
                DocumentDate = document ? null : complete.DocumentDate,
                WeighingTicketNumber = weighing ? null : complete.WeighingTicketNumber,
            }, CustomerReceiptMetadata(run, name + "-R")));
            Assert.Equal(400, refused.Status);
            Assert.Contains(refused.Code, new[] { InventoryRuleCodes.CustomerReceiptDocumentRequired, InventoryRuleCodes.CustomerReceiptWeighingRequired });

            Assert.Equal(before, await StockRowsAsync(run));
            foreach (var (what, sql) in new[]
            {
                ("free label", "SELECT COUNT(*) FROM inventory.Labels WHERE Code = @n"),
                ("stock", "SELECT COUNT(*) FROM inventory.Balances WHERE OwnerId = @o"),
                ("movement or issue to production", "SELECT COUNT(*) FROM inventory.MovementLines WHERE OwnerId = @o"),
                ("sales allocation", "SELECT COUNT(*) FROM inventory.Allocations a JOIN inventory.Labels l ON l.Id = a.LabelId WHERE l.Code = @n"),
                ("cost", "SELECT COUNT(*) FROM inventory.PendingMovementCosts p JOIN inventory.MovementLines l ON l.MovementId = p.MovementId WHERE l.OwnerId = @o"),
            })
            {
                Assert.Equal((what, 0), (what, await run.ScalarAsync<int>(sql, ("@o", arrival.OwnerPartyId), ("@n", name))));
            }

            Assert.Equal(name, Assert.Single((await service.ListArrivalsAsync()).Items).TemporaryReference);
            await service.RecordAsync(complete, CustomerReceiptMetadata(run, name + "-T"));
            await AssertReceiptRefusedAsync(409, Codes.ArrivalAccepted, () => service.RecordAsync(complete with
            {
                ReceiptId = Guid.NewGuid(),
                Lines = [complete.Lines[0] with { LabelCode = name + "-2" }],
            }, CustomerReceiptMetadata(run, name + "-T2")));
            Assert.Empty((await service.ListArrivalsAsync()).Items);
            Assert.Equal((++received, 1250.5m), (await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.CustomerGoodsReceipts"),
                await run.ScalarAsync<decimal>("SELECT SUM(QuantityKg) FROM inventory.Balances WHERE OwnerId = @o", ("@o", arrival.OwnerPartyId))));
        }
    }

    [SqlServerFact]
    public async Task Customer_goods_arrival_race_with_two_keys_is_received_once()
    {
        await using var run = await Run.StartAsync();
        var location = await run.LocationOfAsync(CompanyA);
        var receipt = CustomerReceipt(location, "SYN-WAIT-R1");
        var arrival = Guid.NewGuid();
        await using (var scope = run.Store(CompanyA))
        {
            await CustomerReceipts(run, scope, location).RecordArrivalAsync(new(arrival, receipt.OwnerPartyId, receipt.OwnerCompanyAccountId,
                location, DateTimeOffset.UtcNow.AddHours(-2), "GEC-R", false, true, "SENTETIK Sorumlu"), CustomerReceiptMetadata(run, "arrive"));
        }

        async Task<string> ReceiveAsync(string code)
        {
            await using var scope = run.Store(CompanyA);
            try
            {
                await CustomerReceipts(run, scope, location).RecordAsync(receipt with
                {
                    ReceiptId = Guid.NewGuid(),
                    ArrivalId = arrival,
                    Lines = [receipt.Lines[0] with { LabelCode = code }],
                }, CustomerReceiptMetadata(run, code));
                return "received";
            }
            catch (InventoryCustomerGoodsReceiptException exception)
            {
                return exception.Code;
            }
        }

        var results = await Task.WhenAll(Task.Run(() => ReceiveAsync("SYN-WAIT-R1")), Task.Run(() => ReceiveAsync("SYN-WAIT-R2")));
        Assert.Equal([Codes.ArrivalAccepted, "received"], results.Order(StringComparer.Ordinal));
        Assert.Equal((1, 1), (await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.CustomerGoodsReceipts"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Labels")));
    }

    /// <summary>1,000 kg of the company's own and 400 kg of a customer's are 1,000 kg of the company's free stock, not 1,400.</summary>
    [SqlServerFact]
    public async Task Customer_goods_never_add_to_the_free_stock_of_the_company()
    {
        await using var run = await Run.StartAsync();
        var location = await run.LocationOfAsync(CompanyA);
        await using var scope = run.Store(CompanyA);
        var own = NewLabel(CompanyA, "SYN-OWN-1000");
        await scope.Labels.SaveLabelAsync(own, Metadata(run));
        await scope.Movements.RecordMovementAsync(Movement(CompanyA, StockMovementKind.Receipt,
            In(new StockPosition(CompanyA, new(StockPartyKind.Company, CompanyA), new(StockPartyKind.Company, CompanyA), location, own,
                BlockState.Free), 1000m)), Metadata(run));
        var receipt = CustomerReceipt(location, "SYN-CUST-400");
        await CustomerReceipts(run, scope, location).RecordAsync(receipt with { Lines = [receipt.Lines[0] with { QuantityKg = "400" }] },
            CustomerReceiptMetadata(run, "own-and-customer"));

        var company = new CompanyContext();
        company.Set(CompanyA);
        await using var db = run.Context(CompanyA);
        var stock = await new InventoryProductPhysicalStockReadPort(db, company).ReadAsync(CompanyA, [Product]);
        Assert.Equal(1400m, await run.ScalarAsync<decimal>("SELECT SUM(QuantityKg) FROM inventory.Balances WHERE ProductId = @p", ("@p", Product)));
        Assert.Equal(1000m, Assert.Single(stock.PhysicalKgByProduct).Value);
    }

    [SqlServerFact]
    public async Task The_customer_goods_receipt_migration_Down_passes_while_empty_and_refuses_while_a_receipt_exists()
    {
        await using var run = await Run.StartAsync();
        var location = await run.LocationOfAsync(CompanyA);
        var guard = Assert.IsType<SqlOperation>(new AddCustomerGoodsReceipts().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);
        await using (var scope = run.Store(CompanyA))
        {
            await CustomerReceipts(run, scope, location).RecordAsync(CustomerReceipt(location, "SYN-MM-DOWN"), CustomerReceiptMetadata(run, "down"));
        }

        Assert.Equal(52633, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.CustomerGoodsReceipts"));
    }

    /// <summary>AG-020 (KIM-D66): customer goods of a family counted in pieces are not received without their count.</summary>
    [SqlServerFact]
    public async Task Customer_goods_of_a_family_counted_in_pieces_are_received_only_with_their_count()
    {
        await using var run = await Run.StartAsync();
        var location = await run.LocationOfAsync(CompanyA);
        // The first line carries 12 pieces, the second none.
        var request = CustomerReceipt(location, "SYN-MM-A1", "SYN-MM-A2");
        await using (var scope = run.Store(CompanyA))
        {
            var refused = await Assert.ThrowsAsync<InventoryCustomerGoodsReceiptException>(() =>
                CustomerReceipts(run, scope, location, counted: true).RecordAsync(request, CustomerReceiptMetadata(run, "adet-1")));
            Assert.Equal((400, InventoryCustomerGoodsReceiptCodesV1.ValidationFailed), (refused.Status, refused.Code));
            Assert.Equal([new InventoryFieldIssueV1("lines[1].pieceCount", InventoryOpeningCodesV1.PieceCountRequired)], refused.Issues);
        }

        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.CustomerGoodsReceipts"));
        await using (var scope = run.Store(CompanyA))
        {
            var recorded = await CustomerReceipts(run, scope, location, counted: true).RecordAsync(
                request with { Lines = [request.Lines[0], request.Lines[1] with { PieceCount = 9 }] }, CustomerReceiptMetadata(run, "adet-2"));
            Assert.Equal([12, 9], recorded.Receipt.Lines.Select(line => line.PieceCount));
        }
    }

    private static RecordInventoryCustomerGoodsReceiptV1 CustomerReceipt(Guid location, params string[] codes) => new(
        Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), location, CountedOn,
        [.. codes.Select((code, index) => new InventoryCustomerGoodsReceiptLineRequestV1(code, Product, "1",
            index == 0 ? "1250.5" : "980", "SYN-D-1", null, index == 0 ? 12 : null))],
        "IRS-1", CountedOn, "T-9");

    private static InventoryCommandMetadata CustomerReceiptMetadata(Run run, string key) =>
        Metadata(run) with { IdempotencyKey = key, CorrelationId = "SENTETIK-" + key };

    private static InventoryCustomerGoodsReceiptService CustomerReceipts(Run run, StoreScope scope, Guid location,
        IInventoryOpeningOwnerAccountPortV1? owners = null, Guid? company = null, bool counted = false)
    {
        var context = new CompanyContext();
        context.Set(company ?? CompanyA);
        return new InventoryCustomerGoodsReceiptService(scope.Store, context, new FixedCurrentUser(run.Actor, company ?? CompanyA),
            new CustomerReceiptAuthority(), TimeProvider.System, new Locations((location, InventoryLocationStatus.Active)),
            new NamedProducts(counted), owners ?? new OwnerAccounts());
    }

    private static async Task AssertReceiptRefusedAsync(int status, string code, Func<Task> command)
    {
        var refused = await Assert.ThrowsAsync<InventoryCustomerGoodsReceiptException>(command);
        Assert.Equal((status, code), (refused.Status, refused.Code));
    }

    /// <summary>The rows of every stock and stock value table; a run starts with the fixture's own lots.</summary>
    private static async Task<string> StockRowsAsync(Run run)
    {
        var rows = new List<string>();
        foreach (var table in new[] { "Labels", "Lots", "Movements", "MovementLines", "Balances", "Allocations", "AverageCostLedger",
            "CurrencyAverageCostLedger", "PendingMovementCosts", "CustomerGoodsReceipts" })
        {
            rows.Add($"{table}={await run.ScalarAsync<int>($"SELECT COUNT(*) FROM inventory.{table}")}");
        }

        return string.Join(' ', rows);
    }

    /// <summary>No cost row, waiting or known, exists for a movement of this owner's goods.</summary>
    private static async Task AssertNoCompanyCostAsync(Run run, Guid owner)
    {
        const string movements = "(SELECT l.MovementId FROM inventory.MovementLines l WHERE l.OwnerId = @o)";
        Assert.True(await run.ScalarAsync<int>($"SELECT COUNT(*) FROM {movements} x", ("@o", owner)) > 0);
        Assert.Equal(0, await run.ScalarAsync<int>($"SELECT COUNT(*) FROM inventory.PendingMovementCosts WHERE MovementId IN {movements}", ("@o", owner)));
        // The averages are kept per product and location without an owner; these runs stock nothing of the company's own.
        foreach (var table in new[] { "AverageCostLedger", "CurrencyAverageCostLedger" })
        {
            Assert.Equal((table, 0), (table, await run.ScalarAsync<int>($"SELECT COUNT(*) FROM inventory.{table}")));
        }
    }

    private static async Task ReserveForSubcontractAsync(Run run, InventoryCustomerGoodsReceiptLineViewV1 line, Guid customer, string key)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope();
        var provider = scope.ServiceProvider;
        var company = provider.GetRequiredService<ICompanyContext>();
        company.Set(CompanyA);
        await using var db = run.Context(CompanyA);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        await using var participant = await InventorySubcontractDeliveryParticipant.EnlistAsync(db.Database.GetDbConnection(),
            transaction.GetDbTransaction(), CompanyA, new ApprovedSettingsPrerequisiteProvider(company, new FixedCurrentUser(run.Actor, CompanyA)),
            provider.GetRequiredService<IAuditEventCollector>(), provider.GetRequiredService<IAuditTransactionWriterV1>(),
            provider.GetRequiredService<ISalesOrderLineSerializationLockBinderV1>());
        var version = (await db.Labels.AsNoTracking().Where(row => row.Id == line.LabelId).Select(row => row.Version).SingleAsync())
            .ToString(CultureInfo.InvariantCulture);
        var source = new InventorySubcontractDeliverySourceV1(CompanyA, customer, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 3, 0,
            line.ProductId, "1", Guid.NewGuid(), 1, Guid.NewGuid(), 1, Guid.NewGuid(), line.LabelId, line.QuantityKg,
            InventorySubcontractDeliveryContractV1.SourceVersion, 1, Guid.NewGuid());
        await participant.ReserveAsync(new(CompanyA, Guid.NewGuid(), [new(Guid.NewGuid(), line.LabelId, version, line.QuantityKg, "SENTETIK", source)]),
            ReleaseMetadata(run, key), _ => Task.CompletedTask);
        await transaction.CommitAsync();
    }

    private sealed class NamedProducts(bool counted) : IInventoryProductStockPort
    {
        public Task<InventoryProductStockAnswer> EvaluateAsync(Guid productId, string productVersion, DateOnly effectiveOn,
            CancellationToken cancellationToken)
        {
            Assert.Equal(("1", CountedOn), (productVersion, effectiveOn));
            return Task.FromResult(new InventoryProductStockAnswer(true, [], ProductCode: "SYN-RULO", ProductName: "SENTETIK rulo", TracksPieces: counted));
        }
    }

    /// <summary>The command's and the read's own names granted company-wide; any other name is a test fault.</summary>
    private sealed class CustomerReceiptAuthority : IErpAuthorityRevalidationService
    {
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken = default)
        {
            Assert.Contains(permission, new[] { InventoryPermissionManifestV1.CustomerGoodsReceiptRecord,
                InventoryPermissionManifestV1.CustomerGoodsReceiptReverse, ErpPermissions.InventoryLabelsRead, ErpPermissions.InventoryBalancesRead });
            return Task.FromResult(new PermissionScope(true, true, new HashSet<string>(StringComparer.Ordinal) { "SYNTHETIC-RECEIPT" },
                new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>()));
        }
    }
}
