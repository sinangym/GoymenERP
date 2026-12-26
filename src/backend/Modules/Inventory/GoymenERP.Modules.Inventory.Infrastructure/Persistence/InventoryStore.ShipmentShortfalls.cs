using System.Globalization;
using System.Text.Json;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain;
using GoymenERP.Modules.Inventory.Domain.Allocations;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>SAT-D531: ask for, and decide once, a shipment weight far below the reserved kilograms. Nothing here moves stock.</summary>
public sealed partial class InventoryStore : IInventoryShipmentShortfallStoreV1
{
    internal const string RecordShipmentShortfallCommand = "inventory.shipment-shortfall.record.v1";
    internal const string DecideShipmentShortfallCommand = "inventory.shipment-shortfall.decide.v1";
    private const string ShipmentShortfallEntityType = "Inventory.ShipmentShortfall";

    public async Task<InventoryShipmentShortfallResultV1> RecordShipmentShortfallAsync(RecordInventoryShipmentShortfallV1 request,
        InventoryCommandMetadata metadata, Func<CancellationToken, Task> freshAuthorityFence, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        RequireShortfallCommand(metadata, freshAuthorityFence);
        var reason = ShortfallReason(request.Reason);
        if (request.ShortfallId == Guid.Empty || request.AllocationId == Guid.Empty
            || !TryVersion(request.ExpectedAllocationVersion, out var expectedVersion) || ShortfallKilograms(request.WeighedKg) is not { } weighed)
        {
            throw ShortfallError(400, InventoryShipmentShortfallCodesV1.ValidationFailed);
        }

        var keyHash = GenealogyHash(metadata.IdempotencyKey);
        var payloadHash = GenealogyPayloadHash(new { request.ShortfallId, request.AllocationId, expectedVersion, weighedKg = weighed.ToString(), reason });
        if (await FindShortfallReplayAsync(RecordShipmentShortfallCommand, keyHash, payloadHash, metadata, cancellationToken) is { } replay)
        {
            await RequireFreshAuthorityAsync(freshAuthorityFence, cancellationToken);
            return replay;
        }

        var allocation = await dbContext.Allocations.AsNoTracking().SingleOrDefaultAsync(row => row.Id == request.AllocationId, cancellationToken)
            ?? throw ShortfallError(404, InventoryShipmentShortfallCodesV1.AllocationNotFound);
        if (allocation.Version != expectedVersion)
        {
            throw ShortfallError(409, InventoryShipmentShortfallCodesV1.AllocationVersionConflict);
        }

        if (allocation is not { Status: (int)StockAllocationStatus.Active, RemainingPieces: > 0 and var pieces }
            || allocation.DemandKind is not (null or InventoryAllocationDemandKindsV1.SalesOrderLine) || weighed.Value >= allocation.RemainingKg)
        {
            throw ShortfallError(409, InventoryShipmentShortfallCodesV1.NotApplicable);
        }

        var row = new ShipmentShortfallRow
        {
            Id = request.ShortfallId,
            CompanyId = companyContext.CompanyId,
            AllocationId = allocation.Id,
            AllocationVersion = allocation.Version,
            LabelId = allocation.LabelId,
            PieceCount = pieces,
            ReservedKg = allocation.RemainingKg,
            WeighedKg = weighed.Value,
            Reason = reason,
            RecordedBy = metadata.ActorId,
            RecordedAtUtc = timeProvider.GetUtcNow(),
            CorrelationId = metadata.CorrelationId,
            Status = ShipmentShortfallRow.Pending,
        };
        dbContext.ShipmentShortfalls.Add(row);
        var view = await ShortfallViewAsync(row, cancellationToken);
        AddShortfallCommand(RecordShipmentShortfallCommand, keyHash, payloadHash, metadata, view);
        Audit(metadata, row.CompanyId, ShipmentShortfallEntityType, row.Id, "inventory.shipment-shortfall.recorded.v1", "Record",
            versionBefore: null, versionAfter: 1, before: "{}", after: JsonSerializer.Serialize(view, Json), reason);
        await SaveShortfallAsync(InventoryShipmentShortfallCodesV1.AlreadyRecorded, freshAuthorityFence, cancellationToken);
        return new(view, false, metadata.CorrelationId);
    }

    public async Task<InventoryShipmentShortfallResultV1> DecideShipmentShortfallAsync(Guid shortfallId,
        DecideInventoryShipmentShortfallV1 request, InventoryCommandMetadata metadata, Func<CancellationToken, Task> freshAuthorityFence,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        RequireShortfallCommand(metadata, freshAuthorityFence);
        var reason = ShortfallReason(request.Reason);
        if (shortfallId == Guid.Empty || !Enum.IsDefined(request.Decision))
        {
            throw ShortfallError(400, InventoryShipmentShortfallCodesV1.ValidationFailed);
        }

        var keyHash = GenealogyHash(metadata.IdempotencyKey);
        var payloadHash = GenealogyPayloadHash(new { shortfallId, decision = (int)request.Decision, reason });
        if (await FindShortfallReplayAsync(DecideShipmentShortfallCommand, keyHash, payloadHash, metadata, cancellationToken) is { } replay)
        {
            await RequireFreshAuthorityAsync(freshAuthorityFence, cancellationToken);
            return replay;
        }

        var row = await dbContext.ShipmentShortfalls.SingleOrDefaultAsync(candidate => candidate.Id == shortfallId, cancellationToken)
            ?? throw ShortfallError(404, InventoryShipmentShortfallCodesV1.NotFound);
        if (row.Status != ShipmentShortfallRow.Pending)
        {
            throw ShortfallError(409, InventoryShipmentShortfallCodesV1.AlreadyDecided);
        }

        // SAT-D542: neither who entered this weight nor who entered another one for the same goods may decide.
        var enteredBy = await dbContext.ShipmentShortfalls.AsNoTracking().Where(candidate => candidate.AllocationId == row.AllocationId)
            .Select(candidate => candidate.RecordedBy).ToListAsync(cancellationToken);
        if (enteredBy.Contains(metadata.ActorId, StringComparer.OrdinalIgnoreCase))
        {
            throw ShortfallError(409, InventoryShipmentShortfallCodesV1.SelfApproval);
        }

        var approve = request.Decision == InventoryShipmentShortfallDecisionKindV1.Approve;
        if (approve && !await dbContext.Allocations.AsNoTracking().AnyAsync(candidate => candidate.Id == row.AllocationId
                && candidate.Version == row.AllocationVersion && candidate.Status == (int)StockAllocationStatus.Active, cancellationToken))
        {
            throw ShortfallError(409, InventoryShipmentShortfallCodesV1.Stale);
        }

        var before = JsonSerializer.Serialize(await ShortfallViewAsync(row, cancellationToken), Json);
        row.Status = approve ? ShipmentShortfallRow.Approved : ShipmentShortfallRow.Rejected;
        row.DecidedBy = metadata.ActorId;
        row.DecidedAtUtc = timeProvider.GetUtcNow();
        row.DecisionReason = reason;
        var view = await ShortfallViewAsync(row, cancellationToken);
        AddShortfallCommand(DecideShipmentShortfallCommand, keyHash, payloadHash, metadata, view);
        Audit(metadata, row.CompanyId, ShipmentShortfallEntityType, row.Id,
            approve ? "inventory.shipment-shortfall.approved.v1" : "inventory.shipment-shortfall.rejected.v1", request.Decision.ToString(),
            versionBefore: 1, versionAfter: 2, before, JsonSerializer.Serialize(view, Json), reason);
        await SaveShortfallAsync(InventoryShipmentShortfallCodesV1.ConcurrentChange, freshAuthorityFence, cancellationToken);
        return new(view, false, metadata.CorrelationId);
    }

    /// <summary>A request whose allocation has moved on since can no longer be used, so it does not wait for anyone.</summary>
    public async Task<InventoryPendingShipmentShortfallsV1> ReadPendingShipmentShortfallsAsync(CancellationToken cancellationToken = default)
    {
        RequireResolvedCompany();
        var rows = await (from row in dbContext.ShipmentShortfalls.AsNoTracking()
                          join allocation in dbContext.Allocations.AsNoTracking() on row.AllocationId equals allocation.Id
                          where row.Status == ShipmentShortfallRow.Pending && allocation.Version == row.AllocationVersion
                              && allocation.Status == (int)StockAllocationStatus.Active
                          orderby row.RecordedAtUtc, row.Id
                          select row).Take(InventoryShipmentShortfallLimitsV1.PendingWindow + 1).ToListAsync(cancellationToken);
        var items = new List<InventoryShipmentShortfallViewV1>();
        foreach (var row in rows.Take(InventoryShipmentShortfallLimitsV1.PendingWindow))
        {
            items.Add(await ShortfallViewAsync(row, cancellationToken));
        }

        return new(items, rows.Count > InventoryShipmentShortfallLimitsV1.PendingWindow);
    }

    private async Task<InventoryShipmentShortfallResultV1?> FindShortfallReplayAsync(string command, string keyHash, string payloadHash,
        InventoryCommandMetadata metadata, CancellationToken cancellationToken)
    {
        var prior = await dbContext.Commands.AsNoTracking()
            .SingleOrDefaultAsync(row => row.CommandName == command && row.IdempotencyKeyHash == keyHash, cancellationToken);
        if (prior is null)
        {
            return null;
        }

        if (prior.PayloadHash != payloadHash || !string.Equals(prior.ActorId, metadata.ActorId, StringComparison.Ordinal))
        {
            throw ShortfallError(409, InventoryShipmentShortfallCodesV1.IdempotencyConflict);
        }

        return new(JsonSerializer.Deserialize<InventoryShipmentShortfallViewV1>(prior.ResultJson, Json)
            ?? throw ShortfallError(503, InventoryShipmentShortfallCodesV1.Unavailable), true, prior.CorrelationId);
    }

    private async Task<InventoryShipmentShortfallViewV1> ShortfallViewAsync(ShipmentShortfallRow row, CancellationToken cancellationToken)
    {
        var label = await dbContext.Labels.AsNoTracking().Where(candidate => candidate.Id == row.LabelId)
            .Select(candidate => new { candidate.Code, candidate.ProductId }).SingleAsync(cancellationToken);
        return new(row.Id, row.CompanyId, row.AllocationId, row.AllocationVersion.ToString(CultureInfo.InvariantCulture), row.LabelId,
            label.Code, label.ProductId, row.PieceCount, Kilograms.Of(row.ReservedKg).ToString(), Kilograms.Of(row.WeighedKg).ToString(),
            Kilograms.Of(row.ReservedKg - row.WeighedKg).ToString(), row.Reason, row.RecordedAtUtc, row.Status switch
            {
                ShipmentShortfallRow.Pending => InventoryShipmentShortfallStatusesV1.PendingApproval,
                ShipmentShortfallRow.Approved => InventoryShipmentShortfallStatusesV1.Approved,
                ShipmentShortfallRow.Rejected => InventoryShipmentShortfallStatusesV1.Rejected,
                _ => throw ShortfallError(503, InventoryShipmentShortfallCodesV1.Unavailable),
            }, row.DecidedAtUtc, row.DecisionReason);
    }

    private void AddShortfallCommand(string command, string keyHash, string payloadHash, InventoryCommandMetadata metadata,
        InventoryShipmentShortfallViewV1 view) => dbContext.Commands.Add(new InventoryCommandRow
        {
            CompanyId = companyContext.CompanyId,
            CommandName = command,
            IdempotencyKeyHash = keyHash,
            ActorId = metadata.ActorId,
            PayloadHash = payloadHash,
            TargetId = view.ShortfallId,
            ResultJson = JsonSerializer.Serialize(view, Json),
            CorrelationId = metadata.CorrelationId,
            RecordedAtUtc = timeProvider.GetUtcNow(),
        });

    private async Task SaveShortfallAsync(string uniqueCode, Func<CancellationToken, Task> freshAuthorityFence, CancellationToken cancellationToken)
    {
        await RequireFreshAuthorityAsync(freshAuthorityFence, cancellationToken);
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException exception)
        {
            dbContext.ChangeTracker.Clear();
            throw ShortfallError(409, InventoryShipmentShortfallCodesV1.ConcurrentChange, exception);
        }
        catch (DbUpdateException exception) when (IsUniqueConstraintViolation(exception))
        {
            dbContext.ChangeTracker.Clear();
            throw ShortfallError(409, uniqueCode, exception);
        }
    }

    private void RequireShortfallCommand(InventoryCommandMetadata metadata, Func<CancellationToken, Task> freshAuthorityFence)
    {
        ArgumentNullException.ThrowIfNull(freshAuthorityFence);
        RequireMetadata(metadata);
        RequireResolvedCompany();
        if (metadata.IdempotencyKey != metadata.IdempotencyKey.Trim() || metadata.IdempotencyKey.Length > 128
            || metadata.ActorId != metadata.ActorId.Trim() || metadata.CorrelationId != metadata.CorrelationId.Trim()
            || metadata.CorrelationId.Length > 128)
        {
            throw ShortfallError(400, InventoryShipmentShortfallCodesV1.ValidationFailed);
        }
    }

    private static string ShortfallReason(string? reason) => reason?.Trim() is { Length: > 0 and <= InventoryShipmentShortfallLimitsV1.MaximumReasonLength } text
        ? text : throw ShortfallError(400, InventoryShipmentShortfallCodesV1.ValidationFailed);

    private static Kilograms? ShortfallKilograms(string? text)
    {
        try
        {
            return decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value) ? Kilograms.Positive(value) : null;
        }
        catch (InventoryRuleException)
        {
            return null;
        }
    }

    private static InventoryShipmentShortfallException ShortfallError(int status, string code, Exception? inner = null) => new(status, code, inner);
}
