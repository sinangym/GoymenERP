using System.Globalization;
using System.Text.Json;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Allocations;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using GoymenERP.Modules.Inventory.Domain.Stock;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

public sealed partial class InventoryStore
{
    internal const string CreateBaseAllocationCommand = "inventory.physical-allocation.create.v2";
    internal const string ReleaseBaseAllocationCommand = "inventory.physical-allocation.release.v2";
    internal const string ChangeBaseAllocationCommand = "inventory.physical-allocation.change.v2";
    internal static bool TryBaseAllocationQuantity(string? text, out decimal quantity) => BaseScrapQuantity(text, out quantity);

    // Same existing scoped transaction/audit/race mechanism; the decorated owner acquires its Sales line lock inside it.
    internal async Task<T> RunBaseAllocationAsync<T>(Func<Func<CancellationToken, Task>, bool, Task<T>> command,
        Func<CancellationToken, Task> fence, CancellationToken token)
    {
        try { return await RunStockScrapCommandAsync(command, fence, true, token); }
        catch (InventoryStockScrapException error)
        { throw AllocationError(error.Status, error.Status == 409 ? InventoryAllocationCodesV1.ConcurrentChange : InventoryAllocationCodesV1.InvalidReference, error); }
        catch (StockAllocationException error)
        { throw AllocationError(409, error.Failure == StockAllocationFailure.VersionConflict ? InventoryAllocationCodesV1.AllocationVersionConflict : InventoryAllocationCodesV1.AllocationStateConflict, error); }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or OverflowException or JsonException)
        { throw AllocationError(503, InventoryAllocationCodesV1.InvalidReference, error); }
    }

    internal async Task<InventoryPhysicalAllocationResultV2> StageCreateBaseAllocationAsync(CreatePhysicalSalesAllocationV2 request,
        InventoryCommandMetadata metadata, Func<CancellationToken, Task> fence, bool replayOnly, CancellationToken token)
    {
        RequireBaseAllocationMetadata(metadata);
        if (request.AllocationId == Guid.Empty || request.SalesOrderId == Guid.Empty || request.SalesOrderLineId == Guid.Empty
            || request.ProductId == Guid.Empty || request.LabelId == Guid.Empty || !TryVersion(request.ExpectedLabelVersion, out var version)
            || string.IsNullOrWhiteSpace(request.ProductVersion) || request.ProductVersion.Length > 128
            || !BaseScrapQuantity(request.Quantity, out var quantity) || !BaseAllocationReason(request.Reason))
            throw AllocationError(400, InventoryAllocationCodesV1.ValidationFailed);
        var key = AllocationKeyHash(metadata.IdempotencyKey); var hash = AllocationPayloadHash(request);
        if (await ReadBaseAllocationReplay<InventoryPhysicalAllocationViewV2>(CreateBaseAllocationCommand, key, hash, metadata, token) is { } replay)
            return new(replay.Value, true, replay.CorrelationId);
        if (replayOnly) throw AllocationError(409, InventoryAllocationCodesV1.ConcurrentChange);
        await fence(token);
        if (await dbContext.PhysicalAllocations.AnyAsync(row => row.Id == request.AllocationId, token))
            throw AllocationError(409, InventoryAllocationCodesV1.ConcurrentChange);
        var (label, balance, binding) = await BaseAllocationPosition(request.LabelId, version, request.ProductId, token);
        var free = await UnreservedBaseAllocationQuantity(balance, binding, null, token);
        if (quantity > free) throw AllocationError(409, InventoryAllocationCodesV1.InsufficientFreeStock);
        var allocation = StockAllocation.InBaseUnit(request.AllocationId, StoredBalance(balance, IdentityOnly(label)).Position, binding, quantity);
        var now = timeProvider.GetUtcNow();
        var row = new BaseUnitAllocationRow { Id = allocation.Id, CompanyId = label.CompanyId, LabelId = label.Id,
            OwnerKind = balance.OwnerKind, OwnerId = balance.OwnerId, CustodianKind = balance.CustodianKind, CustodianId = balance.CustodianId,
            LocationId = balance.LocationId, Block = balance.Block, DemandKind = InventoryAllocationDemandKindsV1.SalesOrderLine,
            DemandId = request.SalesOrderId, DemandLineId = request.SalesOrderLineId, DemandProductId = request.ProductId,
            DemandProductVersion = request.ProductVersion, UnitId = binding.UnitId, UnitProfileId = binding.ProfileId,
            UnitProfileVersion = binding.ProfileVersion, QuantityScale = binding.Scale, AllocatedBaseQuantity = quantity, RemainingBaseQuantity = quantity,
            Status = (int)allocation.Status, Version = allocation.Version, Reason = request.Reason, ReservedUntilUtc = request.ReservedUntilUtc,
            CreatedAtUtc = now, UpdatedAtUtc = now };
        dbContext.BaseUnitAllocations.Add(row); BumpBaseAllocationLabel(label, now);
        var view = BaseAllocationView(row);
        AddBaseAllocationCommand(CreateBaseAllocationCommand, key, hash, metadata, row.Id, view);
        Audit(metadata, row.CompanyId, "Inventory.StockAllocation", row.Id, "inventory.physical-allocation.created.v2", "Create", null, row.Version,
            "{}", JsonSerializer.Serialize(view, Json), request.Reason);
        await SaveStockScrapAsync(fence, token);
        return new(view, false, metadata.CorrelationId);
    }

    internal async Task<InventoryPhysicalAllocationResultV2> StageReleaseBaseAllocationAsync(Guid allocationId, ReleasePhysicalAllocationV1 request,
        InventoryCommandMetadata metadata, Func<CancellationToken, Task> fence, bool replayOnly, CancellationToken token)
    {
        RequireBaseAllocationMetadata(metadata);
        if (allocationId == Guid.Empty || !TryVersion(request.ExpectedAllocationVersion, out var version) || !BaseAllocationReason(request.Reason))
            throw AllocationError(400, InventoryAllocationCodesV1.ValidationFailed);
        var key = AllocationKeyHash(metadata.IdempotencyKey); var hash = AllocationPayloadHash(new { allocationId, request });
        if (await ReadBaseAllocationReplay<InventoryPhysicalAllocationViewV2>(ReleaseBaseAllocationCommand, key, hash, metadata, token) is { } replay)
            return new(replay.Value, true, replay.CorrelationId);
        if (replayOnly) throw AllocationError(409, InventoryAllocationCodesV1.ConcurrentChange);
        var row = await dbContext.BaseUnitAllocations.SingleOrDefaultAsync(x => x.Id == allocationId, token)
            ?? throw AllocationError(404, InventoryAllocationCodesV1.InvalidReference);
        var label = await dbContext.Labels.SingleAsync(x => x.Id == row.LabelId, token); await fence(token);
        var allocation = RestoreBaseAllocation(row, label); var before = BaseAllocationView(row);
        allocation.ReleaseBaseUnit(version); var now = timeProvider.GetUtcNow();
        ApplyBaseAllocation(row, allocation, now); row.ReleasedAtUtc = now; row.ReleaseReason = request.Reason;
        BumpBaseAllocationLabel(label, now); var after = BaseAllocationView(row);
        AddBaseAllocationCommand(ReleaseBaseAllocationCommand, key, hash, metadata, row.Id, after);
        Audit(metadata, row.CompanyId, "Inventory.StockAllocation", row.Id, "inventory.physical-allocation.released.v2", "Release", version, row.Version,
            JsonSerializer.Serialize(before, Json), JsonSerializer.Serialize(after, Json), request.Reason);
        await SaveStockScrapAsync(fence, token);
        return new(after, false, metadata.CorrelationId);
    }

    internal async Task<InventoryPhysicalAllocationChangeResultV2> StageChangeBaseAllocationAsync(Guid allocationId, ChangePhysicalSalesAllocationV2 request,
        InventoryCommandMetadata metadata, Func<CancellationToken, Task> fence, bool replayOnly, CancellationToken token)
    {
        RequireBaseAllocationMetadata(metadata);
        if (allocationId == Guid.Empty || request.SalesOrderId == Guid.Empty || request.SalesOrderLineId == Guid.Empty || request.ProductId == Guid.Empty
            || request.TargetLabelId == Guid.Empty || !TryVersion(request.ExpectedAllocationVersion, out var version)
            || !TryVersion(request.ExpectedTargetLabelVersion, out var labelVersion) || !BaseScrapQuantity(request.Quantity, out var quantity)
            || !BaseAllocationReason(request.Reason) || string.IsNullOrWhiteSpace(request.ProductVersion) || request.ProductVersion.Length > 128
            || request.NewAllocationId == Guid.Empty || request.NewAllocationId == allocationId)
            throw AllocationError(400, InventoryAllocationCodesV1.ValidationFailed);
        var key = AllocationKeyHash(metadata.IdempotencyKey); var hash = AllocationPayloadHash(new { allocationId, request });
        if (await ReadBaseAllocationReplay<InventoryPhysicalAllocationChangeViewV2>(ChangeBaseAllocationCommand, key, hash, metadata, token) is { } replay)
            return new(replay.Value, true, replay.CorrelationId);
        if (replayOnly) throw AllocationError(409, InventoryAllocationCodesV1.ConcurrentChange);
        var source = await dbContext.BaseUnitAllocations.SingleOrDefaultAsync(row => row.Id == allocationId, token)
            ?? throw AllocationError(404, InventoryAllocationCodesV1.InvalidReference);
        if (source.DemandId != request.SalesOrderId || source.DemandLineId != request.SalesOrderLineId || source.DemandProductId != request.ProductId)
            throw AllocationError(422, InventoryAllocationCodesV1.InvalidReference);
        var sourceLabel = await dbContext.Labels.SingleAsync(x => x.Id == source.LabelId, token);
        var restored = RestoreBaseAllocation(source, sourceLabel); var before = BaseAllocationView(source);
        var (targetLabel, balance, binding) = await BaseAllocationPosition(request.TargetLabelId, labelVersion, request.ProductId, token);
        if (binding != restored.PhysicalAllocated.Binding) throw AllocationError(422, InventoryAllocationCodesV1.UnitConversionUnavailable);
        var moving = source.LabelId != request.TargetLabelId;
        if (moving != request.NewAllocationId.HasValue) throw AllocationError(400, InventoryAllocationCodesV1.ValidationFailed);
        var available = await UnreservedBaseAllocationQuantity(balance, binding, moving ? null : source.Id, token);
        if (quantity > available) throw AllocationError(409, InventoryAllocationCodesV1.InsufficientFreeStock);
        var now = timeProvider.GetUtcNow(); BaseUnitAllocationRow target;
        if (!moving)
        {
            if (quantity == source.RemainingBaseQuantity) throw AllocationError(422, InventoryAllocationCodesV1.ChangeUnchanged);
            restored.ResizeBaseUnit(version, StockPhysicalQuantityV1.InBaseUnit(binding, quantity));
            ApplyBaseAllocation(source, restored, now); target = source;
        }
        else
        {
            if (await dbContext.PhysicalAllocations.AnyAsync(x => x.Id == request.NewAllocationId!.Value, token))
                throw AllocationError(409, InventoryAllocationCodesV1.ConcurrentChange);
            restored.ReleaseBaseUnit(version); ApplyBaseAllocation(source, restored, now);
            source.ReleasedAtUtc = now; source.ReleaseReason = request.Reason;
            target = new BaseUnitAllocationRow { Id = request.NewAllocationId!.Value, CompanyId = source.CompanyId, LabelId = targetLabel.Id,
                OwnerKind = balance.OwnerKind, OwnerId = balance.OwnerId, CustodianKind = balance.CustodianKind, CustodianId = balance.CustodianId,
                LocationId = balance.LocationId, Block = balance.Block, DemandKind = source.DemandKind, DemandId = source.DemandId,
                DemandLineId = source.DemandLineId, DemandProductId = source.DemandProductId, DemandProductVersion = source.DemandProductVersion,
                UnitId = binding.UnitId, UnitProfileId = binding.ProfileId, UnitProfileVersion = binding.ProfileVersion, QuantityScale = binding.Scale,
                AllocatedBaseQuantity = quantity, RemainingBaseQuantity = quantity, Status = (int)StockAllocationStatus.Active, Version = 1,
                Reason = request.Reason, ReservedUntilUtc = source.ReservedUntilUtc, CreatedAtUtc = now, UpdatedAtUtc = now };
            dbContext.BaseUnitAllocations.Add(target); BumpBaseAllocationLabel(sourceLabel, now);
        }
        BumpBaseAllocationLabel(targetLabel, now);
        var change = new InventoryPhysicalAllocationChangeViewV2(moving ? InventoryAllocationChangeKindsV1.Move : InventoryAllocationChangeKindsV1.Resize,
            BaseAllocationView(target), moving ? BaseAllocationView(source) : null);
        dbContext.Add(new BaseUnitAllocationChangeRow { Id = Guid.NewGuid(), CompanyId = source.CompanyId, Kind = moving ? MoveChangeKind : ResizeChangeKind,
            SourceAllocationId = source.Id, SourceVersion = version, SourceLabelId = source.LabelId, SourceRemainingBaseQuantity = decimal.Parse(before.RemainingQuantity, CultureInfo.InvariantCulture),
            TargetAllocationId = target.Id, TargetLabelId = target.LabelId, TargetRemainingBaseQuantity = quantity,
            UnitId = binding.UnitId, UnitProfileId = binding.ProfileId, UnitProfileVersion = binding.ProfileVersion, QuantityScale = binding.Scale,
            Reason = request.Reason, ChangedBy = metadata.ActorId, CorrelationId = metadata.CorrelationId, ChangedAtUtc = now });
        AddBaseAllocationCommand(ChangeBaseAllocationCommand, key, hash, metadata, source.Id, change);
        Audit(metadata, source.CompanyId, "Inventory.StockAllocation", source.Id, "inventory.physical-allocation.changed.v2", "Change", version, source.Version,
            JsonSerializer.Serialize(before, Json), JsonSerializer.Serialize(change, Json), request.Reason);
        await SaveStockScrapAsync(fence, token);
        return new(change, false, metadata.CorrelationId);
    }

    private void RequireBaseAllocationMetadata(InventoryCommandMetadata metadata)
    {
        RequireResolvedCompany(); RequireMetadata(metadata); RequireAllocationMetadata(metadata);
        if (dbContext.Database.CurrentTransaction is null || lossDecisionAuditWriter is null) throw AllocationError(503, InventoryAllocationCodesV1.InvalidReference);
    }
    private static bool BaseAllocationReason(string? reason) => !string.IsNullOrWhiteSpace(reason) && reason.Length <= ReasonMaximumLength;
    private static void BumpBaseAllocationLabel(LabelRow label, DateTimeOffset now) { label.Version = checked(label.Version + 1); label.UpdatedAtUtc = now; }
    private static void ApplyBaseAllocation(BaseUnitAllocationRow row, StockAllocation allocation, DateTimeOffset now)
    { row.AllocatedBaseQuantity = allocation.PhysicalAllocated.Value; row.RemainingBaseQuantity = allocation.PhysicalRemaining.Value; row.Status = (int)allocation.Status; row.Version = allocation.Version; row.UpdatedAtUtc = now; }

    private async Task<(LabelRow Label, BaseUnitBalanceRow Balance, StockBaseUnitBindingV1 Binding)> BaseAllocationPosition(Guid labelId, long expectedVersion, Guid productId, CancellationToken token)
    {
        var label = await dbContext.Labels.SingleOrDefaultAsync(x => x.Id == labelId, token) ?? throw AllocationError(404, InventoryAllocationCodesV1.InvalidReference);
        if (label.Version != expectedVersion) throw AllocationError(409, InventoryAllocationCodesV1.LabelVersionConflict);
        if (label.ProductId != productId || label.StockQuantityKind != 2) throw AllocationError(422, InventoryAllocationCodesV1.InvalidReference);
        var material = IdentityOnly(label); var binding = material.BaseUnitBinding ?? throw AllocationError(503, InventoryAllocationCodesV1.InvalidReference);
        // A completed transfer retains its empty source position in the same ledger.
        // Ignore only known base-unit zero rows; malformed or multiple live positions still refuse.
        var balances = (await dbContext.PhysicalBalances.Where(x => x.LabelId == label.Id).ToArrayAsync(token))
            .Where(x => x is not BaseUnitBalanceRow { BaseQuantity: 0m }).ToArray();
        if (balances.Length != 1 || balances[0] is not BaseUnitBalanceRow balance || balance.Block != (int)BlockState.Free)
            throw AllocationError(409, InventoryAllocationCodesV1.InsufficientFreeStock);
        _ = StoredBalance(balance, material);
        if (!InventorySalesOwnershipGuardV1.IsCompanyOwnedAndHeld((StockPartyKind)balance.OwnerKind, balance.OwnerId,
            (StockPartyKind)balance.CustodianKind, balance.CustodianId, label.CompanyId)) throw AllocationError(422, InventoryAllocationCodesV1.OwnerNotCompany);
        return (label, balance, binding);
    }

    private async Task<decimal> UnreservedBaseAllocationQuantity(BaseUnitBalanceRow balance, StockBaseUnitBindingV1 binding, Guid? except, CancellationToken token)
    {
        var held = await dbContext.PhysicalAllocations.AsNoTracking().Where(row => row.LabelId == balance.LabelId && row.Status == (int)StockAllocationStatus.Active
            && row.OwnerKind == balance.OwnerKind && row.OwnerId == balance.OwnerId && row.CustodianKind == balance.CustodianKind
            && row.CustodianId == balance.CustodianId && row.LocationId == balance.LocationId && row.Block == balance.Block && row.Id != except).ToArrayAsync(token);
        decimal reserved = 0m;
        foreach (var item in held)
        {
            if (item is not BaseUnitAllocationRow row || row.UnitId != binding.UnitId || row.UnitProfileId != binding.ProfileId
                || row.UnitProfileVersion != binding.ProfileVersion || row.QuantityScale != binding.Scale)
                throw AllocationError(503, InventoryAllocationCodesV1.InvalidReference);
            _ = StockPhysicalQuantityV1.InBaseUnit(binding, row.RemainingBaseQuantity);
            reserved = checked(reserved + row.RemainingBaseQuantity);
        }
        if (reserved > balance.BaseQuantity) throw AllocationError(503, InventoryAllocationCodesV1.InvalidReference);
        return balance.BaseQuantity - reserved;
    }

    private static StockAllocation RestoreBaseAllocation(BaseUnitAllocationRow row, LabelRow label)
    {
        var binding = ReadBaseUnitBinding(label);
        if (binding is null || row.UnitId != binding.UnitId || row.UnitProfileId != binding.ProfileId || row.UnitProfileVersion != binding.ProfileVersion
            || row.QuantityScale != binding.Scale || row.DemandKind != InventoryAllocationDemandKindsV1.SalesOrderLine)
            throw new InvalidOperationException("The native allocation no longer proves the immutable label unit.");
        return StockAllocation.RestoreBaseUnit(row.Id, Position(row.CompanyId, row.OwnerKind, row.OwnerId, row.CustodianKind, row.CustodianId,
            row.LocationId, IdentityOnly(label), row.Block), binding, row.AllocatedBaseQuantity, row.RemainingBaseQuantity, row.Version, (StockAllocationStatus)row.Status);
    }

    internal static InventoryPhysicalAllocationViewV2 BaseAllocationView(BaseUnitAllocationRow row)
    {
        if (row.DemandKind != InventoryAllocationDemandKindsV1.SalesOrderLine || row.DemandId is null || row.DemandLineId is null
            || row.DemandProductId is null || string.IsNullOrWhiteSpace(row.DemandProductVersion) || !BaseAllocationReason(row.Reason)
            || row.UnitId == Guid.Empty || row.UnitProfileId == Guid.Empty || row.UnitProfileVersion <= 0)
            throw new InvalidOperationException("The base allocation owner proof is incomplete.");
        return new(row.Id, row.CompanyId, row.Version.ToString(CultureInfo.InvariantCulture), ((StockAllocationStatus)row.Status).ToString(), row.LabelId,
            row.DemandProductId.Value, row.DemandKind, row.DemandId.Value, row.DemandLineId.Value, row.DemandProductVersion,
            row.UnitId, row.UnitProfileId, row.UnitProfileVersion.ToString(CultureInfo.InvariantCulture), row.QuantityScale,
            BaseScrapText(row.AllocatedBaseQuantity), BaseScrapText(row.RemainingBaseQuantity), row.Reason!, row.ReservedUntilUtc, row.CreatedAtUtc, row.UpdatedAtUtc);
    }

    private async Task<BaseAllocationReplay<T>?> ReadBaseAllocationReplay<T>(string command, string key, string hash, InventoryCommandMetadata metadata, CancellationToken token) where T : class
    {
        var row = await dbContext.Commands.AsNoTracking().SingleOrDefaultAsync(x => x.CommandName == command && x.IdempotencyKeyHash == key, token);
        if (row is null) return null;
        if (row.ActorId != metadata.ActorId || row.PayloadHash != hash) throw AllocationError(409, InventoryAllocationCodesV1.IdempotencyConflict);
        var value = JsonSerializer.Deserialize<T>(row.ResultJson, Json) ?? throw AllocationError(503, InventoryAllocationCodesV1.InvalidReference);
        var views = value switch { InventoryPhysicalAllocationViewV2 single => new[] { single }, InventoryPhysicalAllocationChangeViewV2 change => change.Replaced is null ? new[] { change.Allocation } : new[] { change.Allocation, change.Replaced! }, _ => [] };
        if (views.Length == 0 || views.Any(view => view.CompanyId != companyContext.CompanyId || view.AllocationId == Guid.Empty))
            throw AllocationError(503, InventoryAllocationCodesV1.InvalidReference);
        return new(value, row.CorrelationId);
    }
    private void AddBaseAllocationCommand<T>(string command, string key, string hash, InventoryCommandMetadata metadata, Guid target, T result) =>
        dbContext.Commands.Add(new InventoryCommandRow { CompanyId = companyContext.CompanyId, CommandName = command, IdempotencyKeyHash = key,
            PayloadHash = hash, ActorId = metadata.ActorId, TargetId = target, ResultJson = JsonSerializer.Serialize(result, Json),
            CorrelationId = metadata.CorrelationId, RecordedAtUtc = timeProvider.GetUtcNow() });
    private sealed record BaseAllocationReplay<T>(T Value, string CorrelationId);
}
