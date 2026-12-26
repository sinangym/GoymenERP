using System.Globalization;
using System.Text.Json;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain;
using GoymenERP.Modules.Inventory.Domain.Costing;
using GoymenERP.Modules.Inventory.Domain.CustomerReturns;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using GoymenERP.Modules.Inventory.Domain.Stock;
using Microsoft.EntityFrameworkCore;
using Codes = GoymenERP.Modules.Inventory.Application.InventoryCustomerReturnStockCodesV1;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>SAT-D546: what happens to blocked customer-return goods, and the guard that nothing else takes them.</summary>
public sealed partial class InventoryStore : IInventoryCustomerReturnStockStoreV1
{
    internal const string DecideCustomerReturnStockCommand = "inventory.customer-return-stock.decide.v1";
    private const string CustomerReturnStockEntityType = "Inventory.CustomerReturnStock";

    public Task<InventoryCustomerReturnStockResultV1> DecideCustomerReturnStockAsync(Guid customerReturnId,
        DecideInventoryCustomerReturnStockV1 request, InventoryCommandMetadata metadata, Func<CancellationToken, Task> freshAuthorityFence,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(freshAuthorityFence);
        RequireMetadata(metadata);
        RequireResolvedCompany();
        if (customerReturnId == Guid.Empty || request.DecisionId == Guid.Empty || !TryVersion(request.ExpectedVersion, out var expectedVersion)
            || request.Reason?.Trim() is not { Length: > 0 and <= InventoryCustomerReturnStockApiV1.MaximumReasonLength } reason
            || ReturnKilograms(request.AcceptedKg) is not { } acceptedKg || ReturnKilograms(request.RejectedKg) is not { } rejectedKg
            || metadata.IdempotencyKey != metadata.IdempotencyKey.Trim() || metadata.IdempotencyKey.Length > 128
            || metadata.CorrelationId.Length > 128)
        {
            throw ReturnStockError(400, Codes.ValidationFailed);
        }

        return ReturnStockCommandAsync(() => WithinPhysicalValidationTransactionAsync(() => DecideCustomerReturnStockCoreAsync(customerReturnId,
            request.DecisionId, expectedVersion, new(acceptedKg, request.AcceptedPieces), new(rejectedKg, request.RejectedPieces), reason,
            metadata, freshAuthorityFence, cancellationToken), cancellationToken));
    }

    private async Task<InventoryCustomerReturnStockResultV1> DecideCustomerReturnStockCoreAsync(Guid customerReturnId, Guid decisionId,
        long expectedVersion, ReturnedGoods accepted, ReturnedGoods rejected, string reason, InventoryCommandMetadata metadata,
        Func<CancellationToken, Task> freshAuthorityFence, CancellationToken cancellationToken)
    {
        var keyHash = GenealogyHash(metadata.IdempotencyKey);
        var payloadHash = GenealogyPayloadHash(new { customerReturnId, decisionId, expectedVersion, accepted, rejected, reason });
        var prior = await dbContext.Commands.AsNoTracking().SingleOrDefaultAsync(row => row.CommandName == DecideCustomerReturnStockCommand
            && row.IdempotencyKeyHash == keyHash, cancellationToken);
        if (prior is not null)
        {
            if (prior.PayloadHash != payloadHash || !string.Equals(prior.ActorId, metadata.ActorId, StringComparison.Ordinal))
            {
                throw ReturnStockError(409, Codes.IdempotencyConflict);
            }

            await RequireFreshAuthorityAsync(freshAuthorityFence, cancellationToken);
            return new(JsonSerializer.Deserialize<InventoryCustomerReturnStockV1>(prior.ResultJson, Json)
                ?? throw ReturnStockError(503, Codes.Unavailable), true, prior.CorrelationId);
        }

        var row = await dbContext.CustomerReturnStocks.SingleOrDefaultAsync(candidate => candidate.CustomerReturnId == customerReturnId, cancellationToken)
            ?? throw ReturnStockError(404, Codes.NotFound);
        if (row.Version != expectedVersion)
        {
            throw ReturnStockError(409, Codes.VersionConflict);
        }

        if (string.Equals(row.ReceivedBy, metadata.ActorId, StringComparison.Ordinal)
            || string.Equals(row.RequestedBy, metadata.ActorId, StringComparison.Ordinal))
        {
            throw ReturnStockError(409, Codes.SelfApproval);
        }

        var before = JsonSerializer.Serialize(await ReturnStockViewAsync(row, cancellationToken), Json);
        var (stock, refusal) = row.Stock.Decide(accepted, rejected);
        if (stock is null)
        {
            throw refusal == CustomerReturnStockRefusal.ExceedsWaiting ? ReturnStockError(409, Codes.ExceedsWaiting)
                : ReturnStockError(400, Codes.ValidationFailed);
        }

        var movementId = accepted.Kilograms > 0m ? await ReleaseReturnedGoodsAsync(row, decisionId, accepted, metadata, cancellationToken) : (Guid?)null;
        row.Stock = stock;
        row.Version++;
        dbContext.CustomerReturnStockDecisions.Add(new CustomerReturnStockDecisionRow
        {
            CompanyId = row.CompanyId,
            Id = decisionId,
            CustomerReturnId = row.CustomerReturnId,
            Sequence = await dbContext.CustomerReturnStockDecisions.CountAsync(item => item.CustomerReturnId == row.CustomerReturnId, cancellationToken) + 1,
            AcceptedKg = accepted.Kilograms,
            AcceptedPieces = accepted.Pieces,
            RejectedKg = rejected.Kilograms,
            RejectedPieces = rejected.Pieces,
            Reason = reason,
            ReleaseMovementId = movementId,
            ReceivedBy = row.ReceivedBy,
            DecidedBy = metadata.ActorId,
            DecidedAtUtc = timeProvider.GetUtcNow(),
            CorrelationId = metadata.CorrelationId,
        });
        var view = await ReturnStockViewAsync(row, cancellationToken);
        dbContext.Commands.Add(new InventoryCommandRow
        {
            CompanyId = row.CompanyId,
            CommandName = DecideCustomerReturnStockCommand,
            IdempotencyKeyHash = keyHash,
            ActorId = metadata.ActorId,
            PayloadHash = payloadHash,
            TargetId = decisionId,
            ResultJson = JsonSerializer.Serialize(view, Json),
            CorrelationId = metadata.CorrelationId,
            RecordedAtUtc = timeProvider.GetUtcNow(),
        });
        Audit(metadata, row.CompanyId, CustomerReturnStockEntityType, row.CustomerReturnId, "inventory.customer-return-stock.decided.v1", "Decide",
            versionBefore: row.Version - 1, versionAfter: row.Version, before, JsonSerializer.Serialize(view, Json), reason);
        await RequireFreshAuthorityAsync(freshAuthorityFence, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        return new(view, false, metadata.CorrelationId);
    }

    /// <summary>The accepted part becomes free stock where the goods lie.</summary>
    private async Task<Guid> ReleaseReturnedGoodsAsync(CustomerReturnStockRow row, Guid decisionId, ReturnedGoods goods,
        InventoryCommandMetadata metadata, CancellationToken cancellationToken)
    {
        var (blocked, free) = await ReturnedPositionAsync(row, cancellationToken);
        var kilograms = Kilograms.Positive(goods.Kilograms);
        var pieces = goods.Pieces is { } count ? PieceCount.Of(count) : (PieceCount?)null;
        var movement = new StockMovement(Guid.NewGuid(), row.CompanyId, StockMovementKind.Release, timeProvider.GetUtcNow(),
            new StockSourceReference(InventoryCustomerReturnStockApiV1.ReleaseSourceKind, row.CustomerReturnId, decisionId),
            [new StockMovementLine(blocked, StockDirection.Out, kilograms, pieces), new StockMovementLine(free, StockDirection.In, kilograms, pieces)],
            CostResult.NotCalculated);
        return await StageMovementAsync(movement, metadata, recordAudit: true, cancellationToken) == InventoryWriteOutcome.Recorded
            ? movement.Id : throw ReturnStockError(409, Codes.ConcurrentChange);
    }

    /// <summary>Held goods never move, so they lie where the return put them.</summary>
    private async Task<(StockPosition Blocked, StockPosition Free)> ReturnedPositionAsync(CustomerReturnStockRow row, CancellationToken cancellationToken)
    {
        var line = await dbContext.MovementLines.AsNoTracking().SingleAsync(item => item.MovementId == row.ReturnMovementId, cancellationToken);
        var label = IdentityOnly(await dbContext.Labels.SingleAsync(item => item.Id == row.LabelId, cancellationToken));
        StockPosition At(BlockState block) => Position(line.CompanyId, line.OwnerKind, line.OwnerId, line.CustodianKind, line.CustodianId,
            line.LocationId, label, (int)block);
        return (At(BlockState.Blocked), At(BlockState.Free));
    }

    internal async Task<StockPosition> BlockedReturnPositionAsync(CustomerReturnStockRow row, CancellationToken cancellationToken) =>
        (await ReturnedPositionAsync(row, cancellationToken)).Blocked;

    /// <summary>
    /// Goods that wait for a decision or for sending back leave the blocked stock only by exactly that: every other command, whatever
    /// screen it comes from, is refused, a scrap included (rejected goods are still the customer's). A count corrects their kilograms.
    /// The end of a lot's wait frees the rest of the label and leaves them where they are.
    /// </summary>
    private async Task RequireNoHeldReturnTakenAsync(StockMovement movement, CancellationToken cancellationToken)
    {
        if (movement.Kind is StockMovementKind.CountAdjustment or StockMovementKind.CustomerReturnSendBack
            || movement.Kind == StockMovementKind.Release && movement.Source.Kind is InventoryCustomerReturnStockApiV1.ReleaseSourceKind
                or InventoryLotTraceV1.ReleaseSourceKind)
        {
            return;
        }

        var labels = movement.Lines.Where(line => line.Direction == StockDirection.Out && line.Position.Block == BlockState.Blocked)
            .Select(line => line.Position.LabelId).Distinct().ToArray();
        if (labels.Length > 0 && await HoldsReturnAsync(labels, cancellationToken))
        {
            throw Refused(Codes.Held, "Müşteri iadesi kabul edilmeden ya da müşteriye geri gönderilmeden stoktan çıkamaz.");
        }
    }

    /// <summary>Whether one of these labels holds returned goods that were neither accepted nor sent back.</summary>
    private Task<bool> HoldsReturnAsync(IReadOnlyCollection<Guid> labelIds, CancellationToken cancellationToken) =>
        dbContext.CustomerReturnStocks.AsNoTracking().AnyAsync(row => labelIds.Contains(row.LabelId)
            && row.ReturnedKg > row.AcceptedKg + row.SentBackKg, cancellationToken);

    public async Task<InventoryCustomerReturnStockV1?> ReadCustomerReturnStockAsync(Guid customerReturnId, CancellationToken cancellationToken = default)
    {
        RequireResolvedCompany();
        return await dbContext.CustomerReturnStocks.AsNoTracking().SingleOrDefaultAsync(row => row.CustomerReturnId == customerReturnId, cancellationToken)
            is { } stock ? await ReturnStockViewAsync(stock, cancellationToken) : null;
    }

    public async Task<InventoryOpenCustomerReturnStocksV1> ReadOpenCustomerReturnStocksAsync(CancellationToken cancellationToken = default)
    {
        RequireResolvedCompany();
        var rows = await dbContext.CustomerReturnStocks.AsNoTracking().Where(row => row.ReturnedKg > row.AcceptedKg + row.SentBackKg)
            .OrderBy(row => row.ReceivedAtUtc).ThenBy(row => row.CustomerReturnId).Take(InventoryCustomerReturnStockApiV1.OpenWindow + 1)
            .ToListAsync(cancellationToken);
        var items = new List<InventoryCustomerReturnStockV1>();
        foreach (var row in rows.Take(InventoryCustomerReturnStockApiV1.OpenWindow))
        {
            items.Add(await ReturnStockViewAsync(row, cancellationToken));
        }

        return new(items, rows.Count > InventoryCustomerReturnStockApiV1.OpenWindow);
    }

    private async Task<InventoryCustomerReturnStockV1> ReturnStockViewAsync(CustomerReturnStockRow row, CancellationToken cancellationToken)
    {
        var label = await dbContext.Labels.AsNoTracking().Where(item => item.Id == row.LabelId).Select(item => new { item.Code, item.ProductId })
            .SingleAsync(cancellationToken);
        var location = await dbContext.MovementLines.AsNoTracking().Where(item => item.MovementId == row.ReturnMovementId)
            .Select(item => item.LocationId).SingleAsync(cancellationToken);
        var decisions = await dbContext.CustomerReturnStockDecisions.AsNoTracking().Where(item => item.CustomerReturnId == row.CustomerReturnId)
            .ToListAsync(cancellationToken);
        decisions.AddRange(dbContext.CustomerReturnStockDecisions.Local.Where(item => item.CustomerReturnId == row.CustomerReturnId
            && decisions.All(stored => stored.Id != item.Id)));
        var (stock, waiting, toSendBack) = (row.Stock, row.Stock.Waiting, row.Stock.ToSendBack);
        return new(row.CustomerReturnId, row.SourceShipmentId, row.ReturnMovementId, row.LabelId, label.Code, label.ProductId, location,
            row.ReceivedAtUtc, Kg(stock.Returned), stock.Returned.Pieces, Kg(waiting), waiting.Pieces, Kg(stock.Accepted), stock.Accepted.Pieces,
            Kg(stock.Rejected), stock.Rejected.Pieces, Kg(stock.SentBack), stock.SentBack.Pieces, Kg(toSendBack), toSendBack.Pieces,
            row.Version.ToString(CultureInfo.InvariantCulture), [.. decisions.OrderBy(item => item.Sequence).Select(item =>
                new InventoryCustomerReturnStockDecisionV1(item.Id, Kg(new(item.AcceptedKg, null)), item.AcceptedPieces,
                    Kg(new(item.RejectedKg, null)), item.RejectedPieces, item.Reason, item.ReleaseMovementId, item.DecidedAtUtc))]);

        static string Kg(ReturnedGoods goods) => Kilograms.Of(goods.Kilograms).ToString();
    }

    private async Task<T> ReturnStockCommandAsync<T>(Func<Task<T>> command)
    {
        try
        {
            return await command();
        }
        catch (InventoryStoreException exception)
        {
            throw exception.Code is InventoryStoreCodes.ConcurrentChange or InventoryStoreCodes.DuplicateSource or InventoryStoreCodes.SourceGrainMismatch
                ? ReturnStockError(409, Codes.ConcurrentChange, exception) : exception.Code == InventoryLotTraceCodesV1.Hold
                ? ReturnStockError(409, exception.Code, exception) : exception.Code == InventoryScaleCodes.ScaleExceeded
                ? ReturnStockError(400, Codes.ValidationFailed, exception) : ReturnStockError(503, Codes.Unavailable, exception);
        }
        catch (InventoryRuleException exception)
        {
            throw ReturnStockError(409, Codes.StockMissing, exception);
        }
        catch (DbUpdateConcurrencyException exception)
        {
            throw ReturnStockError(409, Codes.ConcurrentChange, exception);
        }
        catch (DbUpdateException exception) when (IsUniqueConstraintViolation(exception))
        {
            throw ReturnStockError(409, Codes.ConcurrentChange, exception);
        }
        finally
        {
            dbContext.ChangeTracker.Clear();
        }
    }

    private static decimal? ReturnKilograms(string? text) => decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture,
        out var value) && value >= 0m && decimal.Round(value, 3) == value ? value : null;

    private static InventoryCustomerReturnStockException ReturnStockError(int status, string code, Exception? inner = null) => new(status, code, inner);
}

/// <summary>The read alone, for the module that sends the goods back.</summary>
internal sealed class InventoryCustomerReturnStockReadPort(InventoryStore store, BuildingBlocks.Multitenancy.ICompanyContext company)
    : IInventoryCustomerReturnStockReadPortV1
{
    public async Task<InventoryCustomerReturnStockV1?> GetAsync(Guid companyId, Guid customerReturnId, CancellationToken cancellationToken = default) =>
        company.IsResolved && company.CompanyId == companyId ? await store.ReadCustomerReturnStockAsync(customerReturnId, cancellationToken)
            : throw new InventoryCustomerReturnStockException(503, Codes.Unavailable);
}
