using System.Data.Common;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// YOL-D143 / S-22 (#1189 7871425141: the purchase side starts from the goods receipt date) on real SQL Server: the report centre's
/// goods receipt period read translates on SQL and answers only the context company's receipt shares by their receipt time and its
/// receipt corrections by their recorded time, inclusive start and exclusive end, each in its order line's unit; a supplier return
/// is not a fact; a correction with a replacement receipt is one undo and one new receipt, never counted twice; company B's own
/// receipt and correction are never in company A's answer (and the reverse); nothing is written. SENTETIK.
/// </summary>
public sealed partial class PurchasingSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Goods_receipt_period_quantities_read_only_the_context_companys_receipts_and_corrections_of_the_window_on_SQL()
    {
        await using var run = await Run.StartAsync();
        var seed = await SeedApprovedAcceptanceOrderAsync(run);
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var at = AcceptanceTime.AddMinutes(5);
        var accepted = await StageAndCommitAsync(run, CompanyA, AcceptanceRequest(seed, first, "4"), Envelope("period-receipt-1", "period-1"));
        var version = long.Parse(accepted.PurchaseOrderVersion, System.Globalization.CultureInfo.InvariantCulture);
        accepted = await StageAndCommitAsync(run, CompanyA, AcceptanceRequest(seed with { Version = version }, second, "3") with
        {
            OccurredAtUtc = at.AddDays(1),
        }, Envelope("period-receipt-2", "period-2"));
        version = long.Parse(accepted.PurchaseOrderVersion, System.Globalization.CultureInfo.InvariantCulture);
        // A correction of the first receipt (1 taken back) and a supplier return from the second (2 sent back).
        var correction = Guid.NewGuid();
        version = await AdjustAsync(run, new PurchaseReceiptAdjustmentStageV1(CompanyA, correction, seed.OrderId, first, Text(version), "1", false, false,
            "SENTETIK yanlış miktar", at.AddDays(2), PurchaseReceiptAdjustmentCodesV1.CommandName, AcceptanceHash("period-correction")),
            Envelope("period-correction", "period-3"));
        version = await AdjustAsync(run, new PurchaseReceiptAdjustmentStageV1(CompanyA, Guid.NewGuid(), seed.OrderId, second, Text(version), "2", false, true,
            "SENTETIK tedarikçiye iade", at.AddDays(3), PurchaseReceiptAdjustmentCodesV1.CommandName, AcceptanceHash("period-return")),
            Envelope("period-return", "period-4"));
        // #1482 review: a correction of the first receipt with a replacement receipt (the remaining 3 taken back, 2 received anew in
        // the same command): one Corrected fact for the undo and one Accepted fact for the new receipt, nothing else.
        var replaced = Guid.NewGuid();
        var replacement = Guid.NewGuid();
        await AdjustAsync(run, new PurchaseReceiptAdjustmentStageV1(CompanyA, replaced, seed.OrderId, first, Text(version), "3", false, false,
            "SENTETIK yeniden kabul", at.AddDays(4), PurchaseReceiptAdjustmentCodesV1.CommandName, AcceptanceHash("period-replacement"),
            NewAcceptanceId: replacement, NewAcceptedQuantity: "2"), Envelope("period-replacement", "period-5"));

        // Company B's own receipt and correction in the same window (#1482 review: B's rows exist, so A's answer leaving them out is
        // proven on real rows, not on an empty table).
        var seedB = await SeedApprovedAcceptanceOrderAsync(run, companyId: CompanyB);
        var acceptedB = Guid.NewGuid();
        var acceptanceB = await StageAndCommitAsync(run, CompanyB, AcceptanceRequest(seedB, acceptedB, "5") with { CompanyId = CompanyB },
            Envelope("period-receipt-b", "period-b-1"));
        var correctionB = Guid.NewGuid();
        await AdjustAsync(run, new PurchaseReceiptAdjustmentStageV1(CompanyB, correctionB, seedB.OrderId, acceptedB,
            acceptanceB.PurchaseOrderVersion, "1", false, false, "SENTETIK B düzeltme", at.AddDays(2), PurchaseReceiptAdjustmentCodesV1.CommandName,
            AcceptanceHash("period-correction-b")), Envelope("period-correction-b", "period-b-2"));
        var before = await PeriodWriteCountsAsync(run);

        await using (var context = PeriodContext(run, CompanyA, out var company))
        {
            var port = new PurchaseGoodsReceiptPeriodQuantityReadPort(context, company);
            var answer = await port.ReadAsync(CompanyA, at, at.AddDays(10));
            Assert.Equal((PurchaseGoodsReceiptPeriodQuantityOutcomeV1.Found, CompanyA), (answer.Outcome, answer.CompanyId));
            Assert.Equal(new[]
            {
                (PurchaseGoodsReceiptPeriodQuantityKindV1.Accepted, first, first, at, 4m),
                (PurchaseGoodsReceiptPeriodQuantityKindV1.Accepted, second, second, at.AddDays(1), 3m),
                (PurchaseGoodsReceiptPeriodQuantityKindV1.Corrected, correction, first, at.AddDays(2), 1m),
                (PurchaseGoodsReceiptPeriodQuantityKindV1.Accepted, replacement, replacement, at.AddDays(4), 2m),
                (PurchaseGoodsReceiptPeriodQuantityKindV1.Corrected, replaced, first, at.AddDays(4), 3m),
            }, answer.Lines.Select(line => (line.Kind, line.FactId, line.AcceptanceId, line.OccurredAtUtc, line.Quantity)).ToArray());
            Assert.All(answer.Lines, line => Assert.Equal((seed.OrderId, seed.LineId, AcceptanceProduct, seed.UnitId, (decimal?)null),
                (line.PurchaseOrderId, line.PurchaseOrderLineId, line.ProductId, line.UnitId, line.QuantityKg)));
            // No double count: received 4 + 3 + 2, taken back 1 + 3 (the supplier return is not a fact) = 5 net, which is the order
            // line's own accepted total with the supplier return (2) added back.
            var net = answer.Lines.Sum(line => line.Kind == PurchaseGoodsReceiptPeriodQuantityKindV1.Accepted ? line.Quantity : -line.Quantity);
            Assert.Equal(5m, net);
            Assert.Equal(net, 2m + await run.ScalarAsync<decimal>(
                "SELECT Accepted FROM purchasing.PurchaseOrderLines WHERE CompanyId = @company AND OrderId = @id AND LineId = @line",
                ("@company", CompanyA), ("@id", seed.OrderId), ("@line", seed.LineId)));
            // Company B's receipt and correction are not in A's answer.
            Assert.DoesNotContain(answer.Lines, line => line.PurchaseOrderId == seedB.OrderId || line.FactId == acceptedB || line.FactId == correctionB);

            // Inclusive start, exclusive end: the window [at+1d, at+2d) holds the second receipt only.
            Assert.Equal(new[] { second }, (await port.ReadAsync(CompanyA, at.AddDays(1), at.AddDays(2))).Lines.Select(line => line.FactId).ToArray());
            // Asking for another company under A's context is refused before any read.
            Assert.Equal(PurchaseGoodsReceiptPeriodQuantityOutcomeV1.Denied, (await port.ReadAsync(CompanyB, at, at.AddDays(10))).Outcome);
        }

        await using (var context = PeriodContext(run, CompanyB, out var company))
        {
            var foreign = await new PurchaseGoodsReceiptPeriodQuantityReadPort(context, company).ReadAsync(CompanyB, at, at.AddDays(10));
            // Only B's own receipt and correction: none of A's facts.
            Assert.Equal((PurchaseGoodsReceiptPeriodQuantityOutcomeV1.Found, CompanyB), (foreign.Outcome, foreign.CompanyId));
            Assert.Equal(new[]
            {
                (PurchaseGoodsReceiptPeriodQuantityKindV1.Accepted, acceptedB, seedB.OrderId, at, 5m),
                (PurchaseGoodsReceiptPeriodQuantityKindV1.Corrected, correctionB, seedB.OrderId, at.AddDays(2), 1m),
            }, foreign.Lines.Select(line => (line.Kind, line.FactId, line.PurchaseOrderId, line.OccurredAtUtc, line.Quantity)).ToArray());
        }

        Assert.Equal(before, await PeriodWriteCountsAsync(run));
    }

    /// <summary>
    /// #1189 7874171352 on real SQL Server: the recorded supplier returns of a window translate on SQL (the COALESCE of the decision and
    /// request time, the order line join) and answer only the context company's RECORDED returns — on the invoice cost by their
    /// request time, an approved cost exception by its decision time; a pending or rejected return is never a fact — inclusive start,
    /// exclusive end, with the owner's quantity in the line unit (the receipt undo quantity, a kg line's kilograms, else none); another
    /// company's recorded return in the same window is never read; nothing is written. SENTETIK.
    /// </summary>
    [SqlServerFact]
    public async Task Supplier_return_period_quantities_read_only_the_context_companys_recorded_returns_of_the_window_on_SQL()
    {
        await using var run = await Run.StartAsync();
        var kg = await SeedApprovedAcceptanceOrderAsync(run);
        var piece = await SeedApprovedAcceptanceOrderAsync(run, GoymenERP.BuildingBlocks.Quantities.QuantityUnit.Piece, Guid.NewGuid());
        var receipt = Guid.NewGuid();
        await StageAndCommitAsync(run, CompanyA, AcceptanceRequest(kg, receipt, "6"), Envelope("return-period-receipt", "return-period-1"));
        // The piece line's return names a receipt identity only (the period read never joins the receipt share).
        var pieceReceipt = Guid.NewGuid();
        var at = AcceptanceTime.AddDays(1);
        var adjusting = Guid.NewGuid();
        var kgOnly = Guid.NewGuid();
        var pieceOnly = Guid.NewGuid();
        var approved = Guid.NewGuid();
        await using (var writer = PeriodContext(run, CompanyA, out _))
        {
            writer.SupplierReturns.AddRange(
                SupplierReturnRow(CompanyA, adjusting, kg, receipt, at, status: 2, undo: 2m, kgQuantity: 2.5m),
                SupplierReturnRow(CompanyA, kgOnly, kg, receipt, at.AddHours(1), status: 2, undo: null, kgQuantity: 1.25m),
                SupplierReturnRow(CompanyA, pieceOnly, piece, pieceReceipt, at.AddHours(2), status: 2, undo: null, kgQuantity: 30m),
                // Requested before the window, its cost exception approved inside it: recorded at the approval.
                SupplierReturnRow(CompanyA, approved, kg, receipt, at.AddDays(-3), status: 2, undo: null, kgQuantity: 0.5m, decidedAt: at.AddHours(3)),
                // Pending and rejected: no stock left, never facts.
                SupplierReturnRow(CompanyA, Guid.NewGuid(), kg, receipt, at.AddHours(4), status: 1, undo: null, kgQuantity: 1m),
                SupplierReturnRow(CompanyA, Guid.NewGuid(), kg, receipt, at.AddHours(4), status: 3, undo: null, kgQuantity: 1m, decidedAt: at.AddHours(5)));
            await writer.SaveChangesAsync();
        }

        // Company B's recorded return in the same window, on its own order.
        var foreignReturn = Guid.NewGuid();
        PurchaseOrder foreignOrder = Order(Owners.For(CompanyB), null, null, 6m);
        await using (var b = run.Store(CompanyB))
        {
            await b.Store.StoreOrderAsync(run.Envelope("return-period-b"), Hash("return-period-b"), Guid.NewGuid(), Day, () => foreignOrder,
                VersionsOf(foreignOrder));
        }

        await using (var writer = PeriodContext(run, CompanyB, out _))
        {
            writer.SupplierReturns.Add(SupplierReturnRow(CompanyB, foreignReturn,
                new AcceptanceSeed(foreignOrder.Id, foreignOrder.Lines[0].Id, KgUnit, 1), Guid.NewGuid(), at, status: 2, undo: null, kgQuantity: 3m));
            await writer.SaveChangesAsync();
        }

        var before = await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.PurchaseSupplierReturns");
        await using (var context = PeriodContext(run, CompanyA, out var company))
        {
            var port = new PurchaseGoodsReceiptPeriodQuantityReadPort(context, company);
            var answer = await port.ReadRecordedSupplierReturnsAsync(CompanyA, at, at.AddDays(1));
            Assert.Equal((PurchaseGoodsReceiptPeriodQuantityOutcomeV1.Found, CompanyA), (answer.Outcome, answer.CompanyId));
            Assert.Equal(new[]
            {
                (adjusting, receipt, kg.LineId, at, kg.UnitId, (decimal?)2m, 2.5m),
                (kgOnly, receipt, kg.LineId, at.AddHours(1), kg.UnitId, (decimal?)1.25m, 1.25m),
                (pieceOnly, pieceReceipt, piece.LineId, at.AddHours(2), piece.UnitId, (decimal?)null, 30m),
                (approved, receipt, kg.LineId, at.AddHours(3), kg.UnitId, (decimal?)0.5m, 0.5m),
            }, answer.Lines.Select(line => (line.ReturnId, line.GoodsAcceptanceId, line.PurchaseOrderLineId, line.RecordedAtUtc, line.UnitId,
                line.Quantity, line.QuantityKg)).ToArray());
            Assert.All(answer.Lines, line => Assert.Equal(AcceptanceProduct, line.ProductId));
            Assert.DoesNotContain(answer.Lines, line => line.ReturnId == foreignReturn);
            // Inclusive start, exclusive end on the recording time (the approval for a decided return).
            Assert.Equal(new[] { kgOnly }, (await port.ReadRecordedSupplierReturnsAsync(CompanyA, at.AddHours(1), at.AddHours(2))).Lines
                .Select(line => line.ReturnId).ToArray());
            Assert.Equal(new[] { approved }, (await port.ReadRecordedSupplierReturnsAsync(CompanyA, at.AddHours(3), at.AddHours(4))).Lines
                .Select(line => line.ReturnId).ToArray());
            Assert.Empty((await port.ReadRecordedSupplierReturnsAsync(CompanyA, at.AddDays(-4), at)).Lines);
            Assert.Equal(PurchaseGoodsReceiptPeriodQuantityOutcomeV1.Denied, (await port.ReadRecordedSupplierReturnsAsync(CompanyB, at, at.AddDays(1))).Outcome);
        }

        await using (var context = PeriodContext(run, CompanyB, out var company))
        {
            var foreign = await new PurchaseGoodsReceiptPeriodQuantityReadPort(context, company).ReadRecordedSupplierReturnsAsync(CompanyB, at, at.AddDays(1));
            Assert.Equal(new[] { foreignReturn }, foreign.Lines.Select(line => line.ReturnId).ToArray());
        }

        Assert.Equal(before, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.PurchaseSupplierReturns"));
    }

    /// <summary>One supplier return document row in a state the owner's checks allow (invoice cost recorded at once; manual cost decided).</summary>
    private static PurchaseSupplierReturnRow SupplierReturnRow(Guid company, Guid id, AcceptanceSeed seed, Guid acceptance, DateTimeOffset requestedAt,
        int status, decimal? undo, decimal kgQuantity, DateTimeOffset? decidedAt = null) => new()
    {
        CompanyId = company, ReturnId = id, ReturnLineId = Guid.NewGuid(), OrderId = seed.OrderId, LineId = seed.LineId, GoodsAcceptanceId = acceptance,
        MovementId = Guid.NewGuid(), Status = status, Version = decidedAt is null ? 1 : 2, SourceBlock = "Free", QuantityKg = kgQuantity,
        CostBasis = decidedAt is not null || status == 1 ? 2 : 1, UnitCostTryPerKg = 12.5m, ExpectedPurchaseOrderVersion = undo is null ? null : seed.Version,
        UndoQuantity = undo, Reason = "SENTETIK tedarikçiye iade", OccurredAtUtc = requestedAt, RequestedBy = "SENTETIK-maker",
        RequestedAtUtc = requestedAt, DecidedBy = decidedAt is null ? null : "SENTETIK-checker", DecidedAtUtc = decidedAt,
        DecisionReason = status == 3 ? "SENTETIK red" : null, CorrelationId = "SENTETIK-correlation",
    };

    private static string Text(long value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static PurchasingDbContext PeriodContext(Run run, Guid companyId, out CompanyContext company)
    {
        company = new CompanyContext();
        company.Set(companyId);
        return new PurchasingDbContext(new DbContextOptionsBuilder<PurchasingDbContext>()
            .UseSqlServer(run.Factory.DatabaseConnectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", PurchasingDbContext.Schema))
            .Options, company);
    }

    /// <summary>Commits one receipt adjustment of the request's company through the owner participant; answers the order version after it.</summary>
    private static async Task<long> AdjustAsync(Run run, PurchaseReceiptAdjustmentStageV1 request, PurchasingWriteEnvelope envelope)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope();
        await using var connection = new SqlConnection(run.Factory.DatabaseConnectionString);
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(request.CompanyId);
        await connection.OpenAsync();
        await using var transaction = (DbTransaction)await connection.BeginTransactionAsync();
        PurchaseReceiptAdjustmentResultV1 result;
        await using (var owner = await PurchaseReceiptAdjustmentParticipant.EnlistAsync(connection, transaction, request.CompanyId,
            scope.ServiceProvider.GetRequiredService<IAuditEventCollector>(), scope.ServiceProvider.GetRequiredService<IAuditTransactionWriterV1>()))
        {
            result = await owner.StageAsync(request, envelope);
        }

        await transaction.CommitAsync();
        return long.Parse(result.OrderVersion, System.Globalization.CultureInfo.InvariantCulture);
    }

    private static async Task<(int Shares, int Adjustments, int Attempts, int Audits)> PeriodWriteCountsAsync(Run run) =>
        (await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.PurchaseAcceptanceShares"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.PurchaseReceiptAdjustments"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.PurchaseAttempts"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents"));
}
