using System.Text.Json;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Labels;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Stock;
using Microsoft.EntityFrameworkCore;
using Codes = GoymenERP.Modules.Inventory.Application.InventoryOutputAccountClassCodesV1;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>Our own outputs of production without an accounting class, and giving them one afterwards.</summary>
public sealed partial class InventoryStore : IInventoryOutputAccountClassStoreV1
{
    internal const string SetOutputAccountClassCommand = "inventory.output-account-class.set.v1";
    private const string OutputAccountClassEntityType = "Inventory.OutputAccountClass";

    public async Task<InventoryOutputAccountClassResultV1> SetOutputAccountClassAsync(Guid labelId, SetInventoryOutputAccountClassV1 request,
        InventoryCommandMetadata metadata, Func<CancellationToken, Task> freshAuthorityFence, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(freshAuthorityFence);
        RequireTransferCall(metadata);
        if (labelId == Guid.Empty || !InventoryAccountClassV1.IsOutputClass(request.AccountClass)
            || request.Reason?.Trim() is not { Length: > 0 and <= InventoryOutputAccountClassApiV1.MaximumReasonLength } reason
            || reason.Any(char.IsControl))
            throw TransferError(400, InventoryTransferCodesV1.ValidationFailed);
        try
        {
            return await WithinPhysicalValidationTransactionAsync(() => SetOutputAccountClassCoreAsync(labelId, request.AccountClass, reason, metadata,
                freshAuthorityFence, cancellationToken), cancellationToken);
        }
        catch (DbUpdateException exception) when (exception is DbUpdateConcurrencyException || IsUniqueConstraintViolation(exception))
        {
            throw TransferError(409, InventoryTransferCodesV1.ConcurrentChange, exception);
        }
        finally
        {
            dbContext.ChangeTracker.Clear();
        }
    }

    private async Task<InventoryOutputAccountClassResultV1> SetOutputAccountClassCoreAsync(Guid labelId, string accountClass, string reason,
        InventoryCommandMetadata metadata, Func<CancellationToken, Task> freshAuthorityFence, CancellationToken cancellationToken)
    {
        // Production takes the same lock, and a closing reads the class under Serializable: no event leaves between the class and the events
        // it corrects.
        await LockPhysicalValidationAsync(cancellationToken);
        var keyHash = GenealogyHash(metadata.IdempotencyKey.Trim());
        var payloadHash = GenealogyPayloadHash(new { labelId, accountClass, reason });
        var prior = await dbContext.Commands.AsNoTracking().SingleOrDefaultAsync(row => row.CommandName == SetOutputAccountClassCommand
            && row.IdempotencyKeyHash == keyHash, cancellationToken);
        if (prior is not null)
        {
            await RequireFreshAuthorityAsync(freshAuthorityFence, cancellationToken);
            if (prior.PayloadHash != payloadHash || !string.Equals(prior.ActorId, metadata.ActorId, StringComparison.Ordinal))
                throw TransferError(409, InventoryTransferCodesV1.IdempotencyConflict);
            return new(JsonSerializer.Deserialize<InventoryOutputAccountClassSetV1>(prior.ResultJson, Json)
                ?? throw TransferError(503, InventoryTransferCodesV1.Unavailable), true, prior.CorrelationId);
        }

        if (!await dbContext.Labels.AnyAsync(row => row.Id == labelId, cancellationToken))
            throw TransferError(404, InventoryLabelGenealogyCodesV1.LabelNotFound);
        var output = await OwnOutputs().SingleOrDefaultAsync(row => row.LabelId == labelId, cancellationToken)
            ?? throw TransferError(409, Codes.NotAnOutput);
        if (await dbContext.OutputAccountClasses.AnyAsync(row => row.LabelId == labelId, cancellationToken))
            throw TransferError(409, Codes.AlreadySet);
        var actor = metadata.ActorId.Trim();
        if (string.Equals(output.RecordedBy, actor, StringComparison.OrdinalIgnoreCase)) throw TransferError(409, Codes.SamePerson);

        var now = timeProvider.GetUtcNow();
        var companyId = companyContext.CompanyId;
        dbContext.OutputAccountClasses.Add(new OutputAccountClassRow
        {
            CompanyId = companyId, LabelId = labelId, AccountClass = accountClass, Basis = OutputAccountClassRow.Later, Reason = reason,
            RecordedBy = actor, RecordedAtUtc = now, CorrelationId = metadata.CorrelationId.Trim(),
        });
        var set = new InventoryOutputAccountClassSetV1(labelId, accountClass, reason, actor, now);
        var json = JsonSerializer.Serialize(set, Json);
        dbContext.Commands.Add(new InventoryCommandRow
        {
            CompanyId = companyId, CommandName = SetOutputAccountClassCommand, IdempotencyKeyHash = keyHash, ActorId = metadata.ActorId,
            PayloadHash = payloadHash, TargetId = labelId, ResultJson = json, CorrelationId = metadata.CorrelationId, RecordedAtUtc = now,
        });
        Audit(metadata, companyId, OutputAccountClassEntityType, labelId, "inventory.output-account-class.set.v1", "Set",
            versionBefore: null, versionAfter: 1, JsonSerializer.Serialize(new { labelId, accountClass = InventoryAccountClassV1.Unknown }, Json), json, reason);
        await RequireFreshAuthorityAsync(freshAuthorityFence, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        // The class is read back from the store, so it is saved first.
        await InventoryProductionCostEvents.ReviseOutputClassAsync(dbContext, output.OrderId, labelId, accountClass, metadata, now, cancellationToken);
        await InventoryProductionCostEvents.ReviseMaterialClassAsync(dbContext, [labelId], metadata, now, cancellationToken);
        await AverageApartAsync(labelId, accountClass, reason, metadata, cancellationToken);
        if (dbContext.ChangeTracker.HasChanges()) await dbContext.SaveChangesAsync(cancellationToken);
        return new(set, false, metadata.CorrelationId);
    }

    /// <summary>
    /// The output leaves the average of the goods nobody chose a class for (URT-D128). When its cost cannot be taken out of it any more,
    /// Accounting has the class all the same and the goods stay in that average.
    /// </summary>
    private async Task AverageApartAsync(Guid labelId, string accountClass, string reason, InventoryCommandMetadata metadata, CancellationToken token)
    {
        var label = await dbContext.Labels.SingleAsync(row => row.Id == labelId, token);
        if (label.CostClass != InventoryCostClasses.NotChosen || label.StockQuantityKind != 1) return;
        CostClassMove move;
        try
        {
            move = await CorrectionAsync(label, InventoryCostClasses.Of(accountClass), metadata.ActorId.Trim(), token);
        }
        catch (InventoryTransferException exception) when (exception.Status == 409)
        {
            return;
        }

        await RecordCostClassMoveAsync(move, new(InventoryStockCostClassChangeKindV1.FirstClass, null, accountClass, reason), metadata, token);
    }

    public async Task<InventoryOutputsWithoutAccountClassV1> ReadOutputsWithoutAccountClassAsync(CancellationToken cancellationToken = default)
    {
        RequireResolvedCompany();
        var rows = await OwnOutputs().Where(row => !dbContext.OutputAccountClasses.Any(given => given.LabelId == row.LabelId))
            .OrderBy(row => row.ProducedAtUtc).ThenBy(row => row.LabelId).Take(InventoryOutputAccountClassApiV1.OpenWindow + 1)
            .ToListAsync(cancellationToken);
        return new([.. rows.Take(InventoryOutputAccountClassApiV1.OpenWindow).Select(row => new InventoryOutputWithoutAccountClassV1(row.LabelId,
            row.LabelCode, row.ProductId, row.OrderId, row.MovementId, KgText(row.QuantityKg), row.ProducedAtUtc))],
            rows.Count > InventoryOutputAccountClassApiV1.OpenWindow);
    }

    /// <summary>What production made for ourselves and was not taken back entirely; scrap has no class.</summary>
    private IQueryable<OwnOutput> OwnOutputs() =>
        from movement in dbContext.Movements.AsNoTracking()
        where movement.Kind == (int)StockMovementKind.Receipt && movement.SourceKind == InventoryManufacturingRealizationContractV1.OutputSourceKind
        join line in dbContext.MovementLines.AsNoTracking() on movement.Id equals line.MovementId
        where line.OwnerKind == (int)StockPartyKind.Company
            && line.QuantityKg > (dbContext.MovementLines.Where(back => back.LabelId == line.LabelId && dbContext.Movements.Any(reversal =>
                reversal.Id == back.MovementId && reversal.SourceKind == InventoryManufacturingOutputReversalContractV1.OutputReversalSourceKind))
                .Sum(back => (decimal?)back.QuantityKg) ?? 0m)
        join label in dbContext.Labels.AsNoTracking() on line.LabelId equals label.Id
        where label.Classification != (int)LabelClassification.Scrap
        select new OwnOutput
        {
            LabelId = label.Id, LabelCode = label.Code, ProductId = label.ProductId, OrderId = movement.SourceId, MovementId = movement.Id,
            QuantityKg = line.QuantityKg, ProducedAtUtc = movement.OccurredAtUtc, RecordedBy = movement.RecordedBy,
        };

    private sealed class OwnOutput
    {
        public Guid LabelId { get; init; }
        public string LabelCode { get; init; } = string.Empty;
        public Guid ProductId { get; init; }
        public Guid OrderId { get; init; }
        public Guid MovementId { get; init; }
        public decimal QuantityKg { get; init; }
        public DateTimeOffset ProducedAtUtc { get; init; }
        public string RecordedBy { get; init; } = string.Empty;
    }
}
