using System.Data;
using System.Globalization;
using System.Text.Json;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain;
using GoymenERP.Modules.Inventory.Domain.Costing;
using GoymenERP.Modules.Inventory.Domain.Labels;
using GoymenERP.Modules.Inventory.Domain.Lots;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

public sealed partial class InventoryGoodsReceiptParticipant
{
    public async Task<InventoryUnorderedGoodsReceiptResultV2> StageAsync(InventoryUnorderedGoodsReceiptRequestV2 request,
        InventoryCommandMetadata metadata, CancellationToken cancellationToken = default)
    {
        EnsureActive();
        if (Interlocked.Exchange(ref started, 1) != 0) throw new InvalidOperationException("An Inventory participant executes one command attempt.");
        ValidateUnorderedRequest(request, metadata, companyId);
        if (transaction.IsolationLevel != IsolationLevel.Serializable)
            throw Refused(503, InventoryGoodsReceiptCodesV1.Unavailable);
        var keyHash = Hash(metadata.IdempotencyKey); var payloadHash = UnorderedRequestHash(request);
        var existing = await context.Commands.AsNoTracking().SingleOrDefaultAsync(row =>
            row.CommandName == InventoryUnorderedGoodsReceiptContractV2.CommandName && row.IdempotencyKeyHash == keyHash, cancellationToken);
        if (existing is not null)
        {
            if (existing.ActorId != metadata.ActorId || existing.TargetId != request.ReceiptId || existing.PayloadHash != payloadHash)
                throw Refused(409, InventoryGoodsReceiptCodesV1.IdempotencyConflict);
            return (await RestoreUnorderedReplayAsync(existing, metadata, cancellationToken)).OriginalResult
                with { IsReplay = true, OriginalCorrelationId = existing.CorrelationId };
        }
        if (await context.Commands.AsNoTracking().AnyAsync(row => row.CommandName == InventoryUnorderedGoodsReceiptContractV2.CommandName
            && row.TargetId == request.ReceiptId, cancellationToken))
            throw Refused(409, InventoryGoodsReceiptCodesV1.IdempotencyConflict);
        if (await context.Labels.AsNoTracking().AnyAsync(row => row.Id == request.LabelId, cancellationToken))
            throw Refused(409, InventoryGoodsReceiptCodesV1.LabelAlreadyRegistered);
        var source = request.Source; var day = source.BusinessDate;
        UnitProfileV1 profile;
        try { profile = await settings.GetUnitProfileAsync(source.UnitId, day, cancellationToken); }
        catch (SettingsPrerequisiteException) { throw Refused(503, InventoryGoodsReceiptCodesV1.QuantityProfileUnavailable); }
        if (profile is null || profile.CompanyId != companyId || profile.UnitId != source.UnitId || profile.Profile is null
            || profile.Profile.ProfileId != source.UnitProfileId || profile.Profile.Version != source.UnitProfileVersion
            || !profile.IsActive || profile.Scale is < 0 or > 28 || profile.EffectiveFrom > day
            || profile.EffectiveThrough is { } through && through < day)
            throw Refused(503, InventoryGoodsReceiptCodesV1.QuantityProfileUnavailable);
        ValidateUnorderedPhysicalQuantity(request, profile.IsKilogram);
        var accepted = DecimalQuantity(source.AcceptedQuantity);
        if (decimal.Round(accepted, profile.IsKilogram ? Math.Min(Kilograms.MaximumDecimals, profile.Scale) : profile.Scale) != accepted)
            throw Refused(400, InventoryGoodsReceiptCodesV1.InvalidQuantity);
        MaterialLot lot; MaterialLabel label; StockMovement movement;
        try
        {
            lot = new MaterialLot(request.LotId, companyId, source.ProductId, request.HeatNumber, request.CoilNumber);
            label = request.BaseQuantity is null
                ? new MaterialLabel(request.LabelId, companyId, request.LabelCode, source.ProductId, request.LotId,
                    source.ExpectedProductVersion, request.RequiredDocuments, request.HeatNumber, request.CoilNumber)
                : MaterialLabel.InBaseUnit(request.LabelId, companyId, request.LabelCode, source.ProductId, request.LotId,
                    source.ExpectedProductVersion, new StockBaseUnitBindingV1(companyId, source.UnitId,
                        source.UnitProfileId, source.UnitProfileVersion, profile.Scale), request.RequiredDocuments,
                    request.HeatNumber, request.CoilNumber);
            var position = new StockPosition(companyId, new StockOwner(request.OwnerKind, request.OwnerId),
                new StockCustodian(request.CustodianKind, request.CustodianId), request.LocationId, label,
                InventoryGoodsReceiptContractV1.OpeningBlock(request.InitialBlock, request.TraceHold));
            var line = request.BaseQuantity is { } quantity
                ? StockMovementLine.InBaseUnit(position, StockDirection.In, label.BaseUnitBinding!, quantity)
                : new StockMovementLine(position, StockDirection.In, Kilograms.Positive(DecimalQuantity(request.QuantityKg!)),
                    request.PieceCount is { } pieces ? PieceCount.Positive(pieces) : null);
            movement = new StockMovement(request.MovementId, companyId, StockMovementKind.Receipt, source.OccurredAtUtc,
                new StockSourceReference(InventoryUnorderedGoodsReceiptContractV2.SourceKind, request.ReceiptId), [line], CostResult.NotCalculated);
        }
        catch (Exception exception) when (exception is InventoryRuleException or ArgumentException)
        { throw Refused(400, InventoryGoodsReceiptCodesV1.InvalidRequest); }
        try
        {
            // No PO-only receipt price source is consulted for an unordered occurrence. Unknown is never zero.
            store.UseReceiptBusinessDate(request.LabelId, request.MovementId, source.BusinessDate);
            if (request.CostClass is { } costClass) store.UseCostClass(label.Id, InventoryCostClasses.Of(costClass));
            if (await store.SaveLotAsync(lot, [label], metadata, cancellationToken) != InventoryWriteOutcome.Recorded)
                throw Refused(409, InventoryGoodsReceiptCodesV1.LabelAlreadyRegistered);
            await store.StageReceivedLotTraceAsync(lot.Id, label.Id, request.OriginCountryCode, request.DeclaredQuality, request.TraceHold,
                request.InitialBlock, metadata, cancellationToken);
            if (await store.RecordMovementAsync(movement, metadata, cancellationToken) != InventoryWriteOutcome.Recorded)
                throw Refused(409, InventoryGoodsReceiptCodesV1.IdempotencyConflict);
        }
        catch (InventoryStoreException exception) { throw StoreRefusal(exception.Code); }
        catch (InventoryRuleException exception)
        { throw InventoryGoodsReceiptException.Refused(503, InventoryGoodsReceiptCodesV1.Unavailable, exception); }
        var version = await context.Labels.AsNoTracking().Where(row => row.Id == label.Id).Select(row => row.Version).SingleAsync(cancellationToken);
        var result = new InventoryUnorderedGoodsReceiptResultV2(request.ReceiptId, source, lot.Id, label.Id,
            version.ToString(CultureInfo.InvariantCulture), movement.Id, request.QuantityKg, request.PieceCount,
            request.BaseQuantity, false, metadata.CorrelationId);
        context.Commands.Add(new InventoryCommandRow { CompanyId = companyId, CommandName = InventoryUnorderedGoodsReceiptContractV2.CommandName,
            IdempotencyKeyHash = keyHash, ActorId = metadata.ActorId, PayloadHash = payloadHash, TargetId = request.ReceiptId,
            ResultJson = JsonSerializer.Serialize(new InventoryUnorderedGoodsReceiptSourceV2(request, result), Json),
            CorrelationId = metadata.CorrelationId, RecordedAtUtc = clock.GetUtcNow() });
        if (onStaged is not null) await onStaged(cancellationToken);
        try { await context.SaveChangesAsync(cancellationToken); }
        catch (DbUpdateConcurrencyException) { throw Refused(409, InventoryGoodsReceiptCodesV1.ConcurrentChange); }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        { throw Refused(409, InventoryGoodsReceiptCodesV1.ConcurrentChange); }
        catch (DbUpdateException) { throw Refused(503, InventoryGoodsReceiptCodesV1.Unavailable); }
        return result;
    }

    public async Task<InventoryUnorderedGoodsReceiptSourceV2?> ReadUnorderedReplayAsync(Guid receiptId,
        InventoryCommandMetadata metadata, CancellationToken cancellationToken = default)
    {
        EnsureActive();
        if (Volatile.Read(ref started) != 0) throw new InvalidOperationException("Replay must be read before staging.");
        InventoryGoodsReceiptContractV1.ValidateReplayLookup(receiptId, metadata, companyId);
        var key = Hash(metadata.IdempotencyKey);
        var command = await context.Commands.AsNoTracking().SingleOrDefaultAsync(row =>
            row.CommandName == InventoryUnorderedGoodsReceiptContractV2.CommandName && row.IdempotencyKeyHash == key, cancellationToken);
        if (command is null) return null;
        if (command.TargetId != receiptId || command.ActorId != metadata.ActorId)
            throw Refused(409, InventoryGoodsReceiptCodesV1.IdempotencyConflict);
        return await RestoreUnorderedReplayAsync(command, metadata, cancellationToken);
    }

    private async Task<InventoryUnorderedGoodsReceiptSourceV2> RestoreUnorderedReplayAsync(InventoryCommandRow command, InventoryCommandMetadata metadata, CancellationToken token)
    {
        var saved = RestoreUnorderedProof(command, companyId);
        var request = saved.OriginalRequest; var result = saved.OriginalResult;
        try { ValidateUnorderedRequest(request, metadata, companyId); }
        catch (Exception exception) when (exception is InventoryGoodsReceiptException or ArgumentException)
        { throw Refused(503, InventoryGoodsReceiptCodesV1.Unavailable); }
        var label = await store.FindLabelAsync(request.LabelId, token);
        var lot = await store.FindLotAsync(request.LotId, token);
        var movement = (await store.ReadMovementsAsync(request.LabelId, token)).SingleOrDefault(row => row.Id == request.MovementId);
        if (label is null || lot is null || movement is null || label.LotId != request.LotId || label.Code != request.LabelCode
            || label.HeatNumber != request.HeatNumber || label.CoilNumber != request.CoilNumber
            || lot.ProductId != request.Source.ProductId || lot.HeatNumber != request.HeatNumber || lot.CoilNumber != request.CoilNumber
            || !label.RequiredDocuments.Order(StringComparer.Ordinal).SequenceEqual(request.RequiredDocuments.Order(StringComparer.Ordinal))
            || label.ProductId != request.Source.ProductId || label.ProductVersion != request.Source.ExpectedProductVersion
            || movement.Kind != StockMovementKind.Receipt || movement.Source.Kind != InventoryUnorderedGoodsReceiptContractV2.SourceKind
            || movement.Source.Id != request.ReceiptId || movement.Source.LineId is not null || movement.Lines.Count != 1
            || movement.OccurredAtUtc != request.Source.OccurredAtUtc || movement.Cost.Status != CostStatus.NotCalculated)
            throw Refused(503, InventoryGoodsReceiptCodesV1.Unavailable);
        var line = movement.Lines[0];
        if ((request.BaseQuantity is not null) != (line.PhysicalQuantity.Binding is not null)
            || line.PhysicalQuantity.Binding is { } binding && (binding.UnitId != request.Source.UnitId
                || binding.ProfileId != request.Source.UnitProfileId || binding.ProfileVersion != request.Source.UnitProfileVersion))
            throw Refused(503, InventoryGoodsReceiptCodesV1.Unavailable);
        if (line.Position.LabelId != request.LabelId || line.Position.ProductId != request.Source.ProductId
            || line.Position.LocationId != request.LocationId || line.Position.Owner.Kind != request.OwnerKind || line.Position.Owner.Id != request.OwnerId
            || line.Position.Custodian.Kind != request.CustodianKind || line.Position.Custodian.Id != request.CustodianId
            || line.Position.Block != InventoryGoodsReceiptContractV1.OpeningBlock(request.InitialBlock, request.TraceHold) || line.Direction != StockDirection.In
            || line.Pieces?.Value != request.PieceCount || line.PhysicalQuantity.Value != (request.BaseQuantity ?? DecimalQuantity(request.QuantityKg!)))
            throw Refused(503, InventoryGoodsReceiptCodesV1.Unavailable);
        return saved;
    }

    internal static InventoryUnorderedGoodsReceiptSourceV2 RestoreUnorderedProof(InventoryCommandRow command, Guid companyId)
    {
        InventoryUnorderedGoodsReceiptSourceV2 saved;
        try { saved = JsonSerializer.Deserialize<InventoryUnorderedGoodsReceiptSourceV2>(command.ResultJson, Json)
            ?? throw Refused(503, InventoryGoodsReceiptCodesV1.Unavailable); }
        catch (JsonException) { throw Refused(503, InventoryGoodsReceiptCodesV1.Unavailable); }
        var request = saved.OriginalRequest; var result = saved.OriginalResult;
        try { ValidateUnorderedSourcePayload(request, companyId); }
        catch (Exception exception) when (exception is InventoryGoodsReceiptException or ArgumentException)
        { throw Refused(503, InventoryGoodsReceiptCodesV1.Unavailable); }
        if (request is null || result is null || command.CommandName != InventoryUnorderedGoodsReceiptContractV2.CommandName || command.CompanyId != companyId || request.Source.CompanyId != companyId
            || command.TargetId != request.ReceiptId || result.ReceiptId != request.ReceiptId || result.Source != request.Source
            || result.LabelId != request.LabelId || result.LotId != request.LotId || result.MovementId != request.MovementId
            || result.QuantityKg != request.QuantityKg || result.BaseQuantity != request.BaseQuantity || result.PieceCount != request.PieceCount
            || result.OriginalCorrelationId != command.CorrelationId || result.IsReplay || command.PayloadHash != UnorderedRequestHash(request))
            throw Refused(503, InventoryGoodsReceiptCodesV1.Unavailable);
        return saved;
    }

    internal static void ValidateUnorderedRequest(InventoryUnorderedGoodsReceiptRequestV2 request,
        InventoryCommandMetadata metadata, Guid companyId)
    {
        ArgumentNullException.ThrowIfNull(request);
        InventoryGoodsReceiptContractV1.ValidateReplayLookup(request.ReceiptId, metadata, companyId);
        ValidateUnorderedSourcePayload(request, companyId);
    }

    private static void ValidateUnorderedSourcePayload(InventoryUnorderedGoodsReceiptRequestV2 request, Guid companyId)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.ReceiptId == Guid.Empty || companyId == Guid.Empty) throw Refused(400, InventoryGoodsReceiptCodesV1.InvalidRequest);
        var source = request.Source;
        if (source is null || source.CompanyId != companyId) throw Refused(404, InventoryGoodsReceiptCodesV1.InvalidReference);
        if (source.AcceptanceId == Guid.Empty || source.AcceptanceLineId == Guid.Empty || source.ProductId == Guid.Empty
            || source.UnitId == Guid.Empty || source.UnitProfileId == Guid.Empty || source.UnitProfileVersion < 1
            || !long.TryParse(source.ExpectedAcceptanceVersion, NumberStyles.None, CultureInfo.InvariantCulture, out var version) || version < 1
            || source.ExpectedAcceptanceVersion != version.ToString(CultureInfo.InvariantCulture)
            || string.IsNullOrWhiteSpace(source.ExpectedProductVersion) || source.ExpectedProductVersion.Length > 128
            || source.ExpectedProductVersion != source.ExpectedProductVersion.Trim()
            || source.OccurredAtUtc.Offset != TimeSpan.Zero || source.BusinessDate == default || request.LotId == Guid.Empty || request.LabelId == Guid.Empty
            || request.MovementId == Guid.Empty || request.LocationId == Guid.Empty || request.OwnerId == Guid.Empty || request.CustodianId == Guid.Empty
            || !Enum.IsDefined(request.OwnerKind) || !Enum.IsDefined(request.CustodianKind) || !Enum.IsDefined(request.InitialBlock)
            || request.RequiredDocuments is null || string.IsNullOrWhiteSpace(request.LabelCode) || request.LabelCode.Length > 64 || request.LabelCode != request.LabelCode.Trim()
            || request.HeatNumber is { } heat && (heat.Length > 64 || heat != heat.Trim())
            || request.CoilNumber is { } coil && (coil.Length > 64 || coil != coil.Trim())
            // Goods counted in another unit have one average without a class.
            || request.CostClass is not null && request.BaseQuantity is not null
            || !InventoryLotTraceV1.IsValid(request.OriginCountryCode, request.DeclaredQuality, request.TraceHold)
            || !InventoryGoodsReceiptContractV1.IsReceiptCostClass(request.CostClass, request.OwnerKind, request.OwnerId, companyId)
            || request.RequiredDocuments.Any(value => string.IsNullOrWhiteSpace(value) || value.Length > 64 || value != value.Trim()))
            throw Refused(400, InventoryGoodsReceiptCodesV1.InvalidRequest);
        var accepted = DecimalQuantity(source.AcceptedQuantity);
        if (request.BaseQuantity is { } physical)
        {
            if (physical != accepted || request.QuantityKg is not null || request.PieceCount is not null)
                throw Refused(400, InventoryGoodsReceiptCodesV1.InvalidQuantity);
        }
        else
        {
            var kilograms = DecimalQuantity(request.QuantityKg!);
            if (decimal.Round(kilograms, Kilograms.MaximumDecimals) != kilograms || request.PieceCount is < 1)
                throw Refused(400, InventoryGoodsReceiptCodesV1.InvalidQuantity);
        }
    }

    internal static void ValidateUnorderedPhysicalQuantity(InventoryUnorderedGoodsReceiptRequestV2 request, bool isKilogram)
    {
        var accepted = DecimalQuantity(request.Source.AcceptedQuantity);
        if (request.BaseQuantity is { } physical)
        {
            if (physical != accepted) throw Refused(400, InventoryGoodsReceiptCodesV1.InvalidQuantity);
            return;
        }
        if (isKilogram)
        {
            if (DecimalQuantity(request.QuantityKg!) != accepted)
                throw Refused(400, InventoryGoodsReceiptCodesV1.InvalidQuantity);
        }
        else if (request.Source.UnitId == SettingsUnitIdentitiesV1.Piece)
        {
            if (request.PieceCount is not { } count || count != accepted)
                throw Refused(400, InventoryGoodsReceiptCodesV1.InvalidQuantity);
        }
        else throw Refused(503, InventoryGoodsReceiptCodesV1.QuantityProfileUnavailable);
    }

    private static decimal DecimalQuantity(string text)
    {
        if (string.IsNullOrEmpty(text) || text.Length > 40 || text.Any(character => !char.IsAsciiDigit(character) && character != '.')
            || !decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var quantity) || quantity <= 0m
            || quantity.ToString("0.############################", CultureInfo.InvariantCulture) != text)
            throw Refused(400, InventoryGoodsReceiptCodesV1.InvalidQuantity);
        return quantity;
    }

    private static string UnorderedRequestHash(InventoryUnorderedGoodsReceiptRequestV2 request) => Hash(JsonSerializer.Serialize(
        request with { RequiredDocuments = request.RequiredDocuments.Order(StringComparer.Ordinal).ToArray() }, Json));
}
