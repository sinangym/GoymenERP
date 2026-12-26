using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Logistics.Domain;
using GoymenERP.Modules.Logistics.Domain.Loading;
using GoymenERP.Modules.Logistics.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class LogisticsInstructionSqlServerRelationalAcceptanceTests
{
    private static readonly LogisticsMutationAudit Closing =
        new("logistics.loading-instruction.remainder-closed.v1", "CloseRemainder", "SENTETIK kalan kapatildi");

    private static LoadingInstruction AllocatedInstruction(Owners owners, Guid orderLineId, Guid allocationId, decimal quantity)
    {
        var instruction = LoadingInstruction.Create(Guid.NewGuid(), owners.Company, owners.Party, owners.Account, T0);
        instruction.AddLine(instruction.Version, Guid.NewGuid(), new SourceOrderLineRef(owners.Order, orderLineId, 0),
            Guid.NewGuid(), KgUnit, allocationId, Kg(quantity), T0);
        return instruction;
    }

    /// <summary>SAT-D539: 5 kg instructed, 3 kg shipped, the 2 kg remainder is closed once and may be instructed again.</summary>
    [SqlServerFact]
    public async Task A_closed_remainder_holds_only_the_shipped_quantity_and_the_migrations_Down_refuses_while_it_exists()
    {
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        var orderLineId = Guid.NewGuid();
        var allocationId = Guid.NewGuid();
        var instruction = AllocatedInstruction(owners, orderLineId, allocationId, 5m);
        var lineId = Assert.Single(instruction.Lines).Id;
        var id = instruction.Id;
        var guard = Assert.IsType<SqlOperation>(new AddLoadingInstructionRemainderClose().DownOperations[0]).Sql;
        await using var scope = run.Store(CompanyA);
        await scope.Store.StoreInstructionAsync(run.Envelope("close-create"), Hash("close-create"), Day, () => instruction,
            aggregateLimits: [AggregateLimit(lineId, owners, orderLineId, 5m, 7, 3)]);
        await scope.Store.MutateInstructionAsync(run.Envelope("close-issue"), Hash("close-issue"), LogisticsCommands.IssueV1,
            id, (item, now) => item.Issue(2, now), Issued);
        await scope.Store.MutateInstructionAsync(run.Envelope("close-load"), Hash("close-load"), LogisticsCommands.RecordLoadV1,
            id, (item, now) => item.RecordLoad(3, Guid.NewGuid(), lineId, Kg(5m), MeasurementKind.Measured, now), Shipped);

        // Nothing shipped yet: there is no remainder to close, the instruction is cancelled instead.
        var early = await Assert.ThrowsAsync<LogisticsRuleException>(() => scope.Store.MutateInstructionAsync(
            run.Envelope("close-early"), Hash("close-early"), LogisticsCommands.CloseRemainderV1, id,
            (item, now) => item.CloseRemainder(4, run.Actor, "SENTETIK gerekce", now), Closing));
        Assert.Equal(LogisticsRuleCodes.InstructionNothingToClose, early.Code);

        await using (var again = run.Store(CompanyA))
        {
            await again.Store.MutateInstructionAsync(run.Envelope("close-ship"), Hash("close-ship"), LogisticsCommands.RecordShipmentV1,
                id, (item, now) => item.MarkShipped(4, Guid.NewGuid(), lineId, Kg(3m), now), Shipped);
        }

        await run.ExecuteAsync(guard);

        await using (var closer = run.Store(CompanyA))
        {
            // A close against the version before the shipment loses; the one against the current version wins once.
            await Assert.ThrowsAsync<LogisticsVersionConflictException>(() => closer.Store.MutateInstructionAsync(
                run.Envelope("close-stale"), Hash("close-stale"), LogisticsCommands.CloseRemainderV1, id,
                (item, now) => item.CloseRemainder(4, run.Actor, "SENTETIK gerekce", now), Closing));
        }

        await using (var closer = run.Store(CompanyA))
        {
            var closed = await closer.Store.MutateInstructionAsync(run.Envelope("close-once"), Hash("close-once"),
                LogisticsCommands.CloseRemainderV1, id,
                (item, now) => item.CloseRemainder(5, run.Actor, "SENTETIK gerekce", now), Closing);
            var stored = closed!.Instruction.Instruction;
            Assert.Equal((LoadingInstructionStatus.Issued, 6L, run.Actor, "SENTETIK gerekce"),
                (stored.Status, stored.Version, stored.ClosedBy, stored.CloseReason));
        }

        foreach (var (key, act) in new (string, Action<LoadingInstruction, DateTimeOffset>)[]
                 {
                     ("close-twice", (item, now) => item.CloseRemainder(6, run.Actor, "SENTETIK gerekce", now)),
                     ("close-then-ship", (item, now) => item.MarkShipped(6, Guid.NewGuid(), lineId, Kg(2m), now)),
                     ("close-then-load", (item, now) => item.RecordLoad(6, Guid.NewGuid(), lineId, Kg(1m), MeasurementKind.Measured, now)),
                 })
        {
            await using var refused = run.Store(CompanyA);
            var error = await Assert.ThrowsAsync<LogisticsRuleException>(() => refused.Store.MutateInstructionAsync(
                run.Envelope(key), Hash(key), LogisticsCommands.RecordShipmentV1, id, act, Shipped));
            Assert.Equal(LogisticsRuleCodes.InstructionClosed, error.Code);
        }

        await using var reads = run.LogisticsContext(CompanyA);
        await using var reader = run.Store(CompanyA);
        var progress = Assert.Single(await reads.Progress.ReadAsync([orderLineId]));
        Assert.Equal((3m, 3m, 3m), (progress.Instructed, progress.Loaded, progress.Shipped));
        Assert.Empty((await reads.PlannedQuantity.ReadOpenInstructionQuantitiesAsync(CompanyA, [owners.Order])).Lines);

        // The open 2 kg of the order line can be instructed again, and not a gram more.
        var over = InstructionForOrderLine(owners, orderLineId, 2.001m);
        var refusal = await Assert.ThrowsAsync<LogisticsStoreException>(() => reader.Store.StoreInstructionAsync(
            run.Envelope("close-over"), Hash("close-over"), Day, () => over,
            aggregateLimits: [AggregateLimit(Assert.Single(over.Lines).Id, owners, orderLineId, 5m, 7, 3)]));
        Assert.Equal(LogisticsStoreCodes.AggregateLimitExceeded, refusal.Code);
        var rest = AllocatedInstruction(owners, orderLineId, allocationId, 2m);
        await using var next = run.Store(CompanyA);
        await next.Store.StoreInstructionAsync(run.Envelope("close-rest"), Hash("close-rest"), Day, () => rest,
            aggregateLimits: [AggregateLimit(Assert.Single(rest.Lines).Id, owners, orderLineId, 5m, 7, 3)]);

        // The close books nothing in Stock and releases nothing (LOJ-D18): the loaded 2 kg's allocation stays with the order
        // line, so the new instruction names the same allocation and loads it again.
        var restLine = Assert.Single(rest.Lines).Id;
        await next.Store.MutateInstructionAsync(run.Envelope("rest-issue"), Hash("rest-issue"), LogisticsCommands.IssueV1,
            rest.Id, (item, now) => item.Issue(2, now), Issued);
        var reloaded = await next.Store.MutateInstructionAsync(run.Envelope("rest-load"), Hash("rest-load"),
            LogisticsCommands.RecordLoadV1, rest.Id,
            (item, now) => item.RecordLoad(3, Guid.NewGuid(), restLine, Kg(2m), MeasurementKind.Measured, now), Shipped);
        Assert.Equal(allocationId, Assert.Single(reloaded!.Instruction.Instruction.Lines).AllocationId);

        var down = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard));
        Assert.Equal(52699, down.Number);
    }
}
