using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Transfers;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
namespace GoymenERP.Api.IntegrationTests;
public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Base_transfer_forward_fix_roundtrips_empty_and_native_kg_history_without_rewriting_legacy_source_or_replay()
    {
        await using var run = await Run.StartAsync();
        string previous; string current;
        await using (var context = run.Context(CompanyA))
        {
            previous = context.Database.GetMigrations().Single(x => x.EndsWith("_AddInventoryBaseUnitAllocations", StringComparison.Ordinal));
            current = context.Database.GetMigrations().Single(x => x.EndsWith("_InventoryBaseUnitTransfersV2", StringComparison.Ordinal));
            await context.GetService<IMigrator>().MigrateAsync(previous);
            await context.GetService<IMigrator>().MigrateAsync(current);
            // Current native owners require the complete current EF schema, including physical-label split columns.
            await context.GetService<IMigrator>().MigrateAsync();
        }
        var source = await SeedFreePhysicalSourceAsync(run, CompanyA, "SYN-TRANSFER-V2-DOWN-KG", 5m);
        var plan = TransferPlan(source, await run.LocationOfAsync(CompanyA), await TransferLocationAsync(run, CompanyA, 1), "5");
        var dispatch = TransferDispatch(); var planMetadata = Metadata(run);
        await using (var stock = run.Store(CompanyA))
        {
            await stock.Store.PlanAsync(plan, planMetadata, Authorized);
            await stock.Store.DispatchAsync(plan.TransferId, dispatch, EffectiveOutgoing(plan, dispatch), InventoryTransferSourceScaleSetting.Off, Metadata(run), Authorized);
        }
        var incoming = await RecordIncomingAcceptanceDocumentAsync(run, plan.TransferId, plan.Lines[0].LineId, At.AddHours(2));
        await using (var stock = run.Store(CompanyA))
            await stock.Store.AcceptLineAsync(plan.TransferId, plan.Lines[0].LineId, incoming, Metadata(run), Authorized);
        var proofQueries = new[]
        {
            "SELECT Id,CompanyId,Version,Status,SourceLocationId,DestinationLocationId,PayloadHash,CorrelationId FROM inventory.Transfers ORDER BY Id FOR JSON PATH",
            "SELECT CompanyId,TransferId,LineId,Sequence,LabelId,ExpectedLabelVersion,PlannedKg FROM inventory.TransferLines ORDER BY TransferId,LineId FOR JSON PATH",
            "SELECT CompanyId,TransferId,LineId,LabelVersionAfterDispatch,ActualKg,DifferenceKg FROM inventory.TransferDispatchLines ORDER BY TransferId,LineId FOR JSON PATH",
            "SELECT CompanyId,TransferId,LineId,Sequence,QuantityKg,PieceCount,Block FROM inventory.TransferBuckets ORDER BY TransferId,LineId,Sequence FOR JSON PATH",
            "SELECT CompanyId,TransferId,LineId,MovementId,DocumentKind,DocumentId,DocumentLineId,AcceptedAtUtc,PayloadHash,CorrelationId FROM inventory.TransferAcceptances ORDER BY TransferId,LineId FOR JSON PATH",
            "SELECT * FROM inventory.TransferReceiptDocumentVersions ORDER BY DocumentId,Version FOR JSON PATH",
            "SELECT * FROM inventory.Commands ORDER BY CommandName,IdempotencyKeyHash FOR JSON PATH",
            "SELECT * FROM inventory.Movements ORDER BY Id FOR JSON PATH",
            "SELECT * FROM inventory.MovementLines ORDER BY MovementId,LineNumber FOR JSON PATH",
        };
        var before = new List<string>(); foreach (var sql in proofQueries) before.Add(await run.ScalarAsync<string>(sql));
        await using (var context = run.Context(CompanyA))
        {
            await context.GetService<IMigrator>().MigrateAsync(previous);
            Assert.DoesNotContain(current, await context.Database.GetAppliedMigrationsAsync());
            for (var index = 0; index < proofQueries.Length; index++) Assert.Equal(before[index], await run.ScalarAsync<string>(proofQueries[index]));
            await context.GetService<IMigrator>().MigrateAsync(current);
            // Current native owners require the complete current EF schema, including physical-label split columns.
            await context.GetService<IMigrator>().MigrateAsync();
        }
        for (var index = 0; index < proofQueries.Length; index++) Assert.Equal(before[index], await run.ScalarAsync<string>(proofQueries[index]));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.TransferAcceptances WHERE TransferId=@id AND QuantityKind=1 AND Sequence=1 AND AcceptedBucketsJson IS NULL", ("@id", plan.TransferId)));
        await using (var stock = run.Store(CompanyA))
        {
            Assert.Equal("Accepted", (await stock.Transfers.ReadAsync(plan.TransferId))!.Status);
            var replay = await stock.Store.PlanAsync(plan, planMetadata, Authorized);
            Assert.True(replay.IsReplay); Assert.Equal("Planned", replay.Transfer.Status);
            Assert.Equal("5", replay.Transfer.Lines[0].PlannedKg);
        }
    }

    [SqlServerFact]
    public async Task Base_transfer_forward_fix_Down_refuses_52380_before_dropping_real_partial_bucket_evidence_or_ledger_history()
    {
        await using var run = await Run.StartAsync(); var receipt = await NativeBaseReceiptAsync(run, "TRANSFER-V2-DOWN-BASE");
        var plan = new PlanInventoryTransferV2(Guid.NewGuid(), receipt.Request.LocationId, "Company", CompanyA,
            await TransferLocationAsync(run, CompanyA, 1), "Company", CompanyA, BaseReceiptTime,
            [new(Guid.NewGuid(), receipt.Request.LabelId, receipt.Result.LabelVersion, "3")]); var dispatch = BaseTransferDispatch();
        await using (var stock = run.Store(CompanyA))
        {
            await stock.Store.PlanBaseAsync(plan, Metadata(run), Authorized);
            await stock.Store.DispatchBaseAsync(plan.TransferId, dispatch, EffectiveOutgoing(plan.TransferId, dispatch, plan.Lines[0].LineId), InventoryTransferSourceScaleSetting.Off, Metadata(run), Authorized);
        }
        var first = await BaseIncomingDocumentAsync(run, plan.TransferId, plan.Lines[0].LineId, "1", BaseReceiptTime.AddHours(2), [new(1, "1")]);
        await using (var stock = run.Store(CompanyA)) await stock.Store.AcceptBaseAsync(plan.TransferId, plan.Lines[0].LineId, first, Metadata(run), Authorized);
        var second = await BaseIncomingDocumentAsync(run, plan.TransferId, plan.Lines[0].LineId, "1", BaseReceiptTime.AddHours(3), [new(1, "1")]);
        await using (var stock = run.Store(CompanyA)) await stock.Store.AcceptBaseAsync(plan.TransferId, plan.Lines[0].LineId, second, Metadata(run), Authorized);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.TransferAcceptances WHERE TransferId=@id AND Sequence=2 AND AcceptedBucketsJson IS NOT NULL", ("@id", plan.TransferId)));
        var proofQueries = new[]
        {
            "SELECT * FROM inventory.Transfers ORDER BY Id FOR JSON PATH",
            "SELECT * FROM inventory.TransferLines ORDER BY TransferId,LineId FOR JSON PATH",
            "SELECT * FROM inventory.TransferDispatchLines ORDER BY TransferId,LineId FOR JSON PATH",
            "SELECT * FROM inventory.TransferBuckets ORDER BY TransferId,LineId,Sequence FOR JSON PATH",
            "SELECT * FROM inventory.TransferAcceptances ORDER BY TransferId,LineId,Sequence FOR JSON PATH",
            "SELECT * FROM inventory.TransferReceiptDocumentVersions ORDER BY DocumentId,Version FOR JSON PATH",
            "SELECT * FROM inventory.Movements ORDER BY Id FOR JSON PATH",
            "SELECT * FROM inventory.MovementLines ORDER BY MovementId,LineNumber FOR JSON PATH",
            "SELECT * FROM inventory.Balances ORDER BY Id FOR JSON PATH",
            "SELECT * FROM inventory.Commands ORDER BY CommandName,IdempotencyKeyHash FOR JSON PATH",
        };
        var before = new List<string>(); foreach (var sql in proofQueries) before.Add(await run.ScalarAsync<string>(sql));
        await using (var context = run.Context(CompanyA))
        {
            var applied = (await context.Database.GetAppliedMigrationsAsync()).ToArray();
            var previous = context.Database.GetMigrations().Single(x => x.EndsWith("_AddInventoryBaseUnitAllocations", StringComparison.Ordinal));
            var error = await Assert.ThrowsAsync<SqlException>(() => context.GetService<IMigrator>().MigrateAsync(previous));
            Assert.Equal(52380, error.Number);
            // EF Core commits each migration. Later migrations whose own evidence is absent may roll back first;
            // the V2 forward-fix barrier must still hold, so everything up to V2 stays applied.
            var throughV2 = applied.TakeWhile(x => !x.EndsWith("_InventoryBaseUnitTransfersV2", StringComparison.Ordinal))
                .Concat(applied.Where(x => x.EndsWith("_InventoryBaseUnitTransfersV2", StringComparison.Ordinal))).ToArray();
            Assert.Equal(throughV2, (await context.Database.GetAppliedMigrationsAsync()).ToArray());
            Assert.Contains(throughV2, x => x.EndsWith("_InventoryBaseUnitTransfersV2", StringComparison.Ordinal));
            await context.GetService<IMigrator>().MigrateAsync(); // Restore the later schema; the proofs below must be byte-identical.
            Assert.Equal(applied, (await context.Database.GetAppliedMigrationsAsync()).ToArray());
        }
        for (var index = 0; index < proofQueries.Length; index++) Assert.Equal(before[index], await run.ScalarAsync<string>(proofQueries[index]));
        await using (var stock = run.Store(CompanyA))
        {
            var live = (await stock.Store.ReadBaseAsync(plan.TransferId))!;
            Assert.Equal("PartiallyAccepted", live.Status); Assert.Equal("1", live.Lines[0].RemainingTransitQuantity);
            Assert.Equal("2", live.Lines[0].Buckets![0].AcceptedQuantity);
        }
    }
}
