using System.Globalization;
using System.Text.Json;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain;
using GoymenERP.Modules.Inventory.Domain.Allocations;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using GoymenERP.Modules.Inventory.Domain.Scraps;
using GoymenERP.Modules.Inventory.Domain.Stock;
using Microsoft.EntityFrameworkCore;
namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

public sealed partial class InventoryStore
{
    private const string RecordBaseScrapCommand = "inventory.stock-scrap.record.v2";
    private const string DecideBaseScrapCommand = "inventory.stock-scrap.decide.v2";
    public Task<InventoryStockScrapResultV2> RecordBaseStockScrapAsync(RecordInventoryStockScrapV2 request, InventoryCommandMetadata metadata,
        Func<CancellationToken, Task> freshAuthorityFence, CancellationToken token = default) =>
        RunStockScrapCommandAsync((fence, replay) => BaseScrapCore(() => RecordBaseScrapCore(request, metadata, fence, replay, token)), freshAuthorityFence, false, token);
    public Task<InventoryStockScrapResultV2> DecideBaseStockScrapAsync(Guid scrapId, DecideInventoryStockScrapV1 request, InventoryCommandMetadata metadata,
        Func<CancellationToken, Task> freshAuthorityFence, CancellationToken token = default) =>
        RunStockScrapCommandAsync((fence, replay) => BaseScrapCore(() => DecideBaseScrapCore(scrapId, request, metadata, fence, replay, token)), freshAuthorityFence, true, token);

    private static async Task<InventoryStockScrapResultV2> BaseScrapCore(Func<Task<InventoryStockScrapResultV2>> command)
    {
        try { return await command(); }
        catch (InventoryStoreException error) when (error.Code == InventoryStoreCodes.ConcurrentChange)
        { throw StockScrapError(409, InventoryStockScrapCodesV1.ConcurrentChange, error); }
        catch (Exception error) when (error is InventoryStoreException or InventoryRuleException or InvalidOperationException or ArgumentException or JsonException or OverflowException)
        { throw StockScrapError(503, InventoryStockScrapCodesV1.Unavailable, error); }
    }

    private async Task<InventoryStockScrapResultV2> RecordBaseScrapCore(RecordInventoryStockScrapV2 request, InventoryCommandMetadata metadata,
        Func<CancellationToken, Task> fence, bool replayOnly, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(request); RequireMetadata(metadata); RequireStockScrapMetadata(metadata); RequireResolvedCompany();
        if (request.ScrapId == Guid.Empty || request.LabelId == Guid.Empty || !TryVersion(request.ExpectedLabelVersion, out var version)
            || !BaseScrapQuantity(request.ScrapQuantity, out var quantity) || request.ScrappedAtUtc == default || request.ScrappedAtUtc.Offset != TimeSpan.Zero
            || string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Trim().Length > StockScrap.MaximumReasonLength)
            throw StockScrapError(400, InventoryStockScrapCodesV1.ValidationFailed);
        var reason = request.Reason.Trim(); var company = companyContext.CompanyId;
        var key = GenealogyHash(metadata.IdempotencyKey); var hash = GenealogyPayloadHash(new { request.ScrapId, request.LabelId,
            expectedVersion = version, scrapQuantity = BaseScrapText(quantity), scrappedAtUtc = request.ScrappedAtUtc.UtcDateTime.ToString("O", CultureInfo.InvariantCulture), reason });
        if (await BaseScrapKeyReplay(RecordBaseScrapCommand, key, hash, metadata.ActorId, fence, token) is { } replay) return replay;
        var previous = await dbContext.StockScraps.AsNoTracking().SingleOrDefaultAsync(x => x.Id == request.ScrapId, token); await fence(token);
        if (previous is not null)
        {
            if (previous.QuantityKind != 2 || previous.PayloadHash != hash || previous.RecordedBy != metadata.ActorId) throw StockScrapError(409, InventoryStockScrapCodesV1.ScrapConflict);
            return new(BaseStockScrapView(previous, null), true, previous.CorrelationId);
        }
        if (replayOnly) throw StockScrapError(409, InventoryStockScrapCodesV1.ConcurrentChange);
        var label = await dbContext.Labels.AsNoTracking().SingleOrDefaultAsync(x => x.Id == request.LabelId, token); await fence(token);
        if (label is null) throw StockScrapError(404, InventoryStockScrapCodesV1.LabelNotFound);
        if (label.Version != version) throw StockScrapError(409, InventoryStockScrapCodesV1.LabelVersionConflict);
        var identity = IdentityOnly(label); var binding = identity.BaseUnitBinding ?? throw StockScrapError(409, InventoryStockScrapCodesV1.PositionConflict);
        // A completed transfer retains its empty source position in the same ledger.
        // Ignore only known base-unit zero rows; malformed or multiple live positions still refuse.
        var rows = (await dbContext.PhysicalBalances.AsNoTracking().Where(x => x.LabelId == label.Id).ToArrayAsync(token))
            .Where(x => x is not BaseUnitBalanceRow { BaseQuantity: 0m }).ToArray(); await fence(token);
        if (rows.Length != 1 || rows[0] is not BaseUnitBalanceRow balance) throw StockScrapError(409, InventoryStockScrapCodesV1.PositionConflict);
        var stored = StoredBalance(balance, identity);
        if (balance.OwnerKind != (int)StockPartyKind.Company || balance.OwnerId != company || balance.CustodianKind != (int)StockPartyKind.Company || balance.CustodianId != company)
            throw StockScrapError(409, InventoryStockScrapCodesV1.NotOwnStock);
        if (quantity > stored.PhysicalQuantity.Value) throw StockScrapError(409, InventoryStockScrapCodesV1.ExceedsBook);
        StockScrap scrap;
        try { scrap = StockScrap.InBaseUnit(request.ScrapId, company, stored.Position, binding, stored.PhysicalQuantity.Value, quantity, request.ScrappedAtUtc, reason); }
        catch (Exception error) when (error is InventoryRuleException or ArgumentException) { throw StockScrapError(400, InventoryStockScrapCodesV1.ValidationFailed, error); }
        await RequireNoBaseScrapAllocations(label.Id, fence, token);
        var row = new StockScrapRow { Id = scrap.Id, CompanyId = company, LabelId = label.Id, LabelVersion = label.Version,
            OwnerKind = balance.OwnerKind, OwnerId = balance.OwnerId, CustodianKind = balance.CustodianKind, CustodianId = balance.CustodianId,
            LocationId = balance.LocationId, ProductId = balance.ProductId, Block = balance.Block, QuantityKind = 2,
            BookBaseQuantity = scrap.PhysicalBook.Value, ScrapBaseQuantity = scrap.PhysicalScrap.Value,
            UnitId = binding.UnitId, UnitProfileId = binding.ProfileId, UnitProfileVersion = binding.ProfileVersion, QuantityScale = binding.Scale,
            ScrappedAtUtc = scrap.ScrappedAtUtc, Reason = reason, PayloadHash = hash, RecordedAtUtc = timeProvider.GetUtcNow(), RecordedBy = metadata.ActorId,
            CorrelationId = metadata.CorrelationId };
        dbContext.StockScraps.Add(row); var view = BaseStockScrapView(row, null);
        dbContext.Commands.Add(BaseScrapCommandRow(RecordBaseScrapCommand, key, hash, metadata, view));
        Audit(metadata, company, StockScrapEntityType, row.Id, "inventory.stock-scrap.recorded.v1", "Record", null, 1, "{}", JsonSerializer.Serialize(view, Json), reason);
        await SaveStockScrapAsync(fence, token); return new(view, false, row.CorrelationId);
    }

    private async Task<InventoryStockScrapResultV2> DecideBaseScrapCore(Guid scrapId, DecideInventoryStockScrapV1 request, InventoryCommandMetadata metadata,
        Func<CancellationToken, Task> fence, bool replayOnly, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(request); RequireMetadata(metadata); RequireStockScrapMetadata(metadata); RequireResolvedCompany();
        if (scrapId == Guid.Empty || !Enum.IsDefined(request.Decision) || string.IsNullOrWhiteSpace(request.Reason)
            || request.Reason.Trim().Length > StockScrap.MaximumReasonLength) throw StockScrapError(400, InventoryStockScrapCodesV1.ValidationFailed);
        var reason = request.Reason.Trim(); var decision = request.Decision == InventoryStockScrapDecisionKindV1.Approve ? DecisionApproved : DecisionRejected;
        var key = GenealogyHash(metadata.IdempotencyKey); var hash = GenealogyPayloadHash(new { scrapId, decision, reason });
        if (await BaseScrapKeyReplay(DecideBaseScrapCommand, key, hash, metadata.ActorId, fence, token) is { } replay) return replay;
        var row = await dbContext.StockScraps.AsNoTracking().SingleOrDefaultAsync(x => x.Id == scrapId, token); await fence(token);
        if (row is null) throw StockScrapError(404, InventoryStockScrapCodesV1.ScrapNotFound);
        if (row.QuantityKind != 2) throw StockScrapError(409, InventoryStockScrapCodesV1.ScrapConflict);
        if (row.RecordedBy == metadata.ActorId) throw StockScrapError(409, InventoryStockScrapCodesV1.SelfApproval);
        var existing = await dbContext.StockScrapDecisions.AsNoTracking().SingleOrDefaultAsync(x => x.ScrapId == scrapId, token); await fence(token);
        if (existing is not null)
        {
            if (existing.PayloadHash != hash || existing.DecidedBy != metadata.ActorId) throw StockScrapError(409, InventoryStockScrapCodesV1.AlreadyDecided);
            return new(BaseStockScrapView(row, existing), true, existing.CorrelationId, true);
        }
        if (replayOnly) throw StockScrapError(409, InventoryStockScrapCodesV1.ConcurrentChange);
        var now = timeProvider.GetUtcNow(); Guid? movementId = null;
        if (decision == DecisionApproved)
        {
            await LockPhysicalValidationAsync(token); await fence(token);
            var label = await dbContext.Labels.SingleOrDefaultAsync(x => x.Id == row.LabelId, token); await fence(token);
            if (label is null) throw StockScrapError(503, InventoryStockScrapCodesV1.Unavailable);
            if (label.Version != row.LabelVersion) throw StockScrapError(409, InventoryStockScrapCodesV1.Stale);
            var scrap = RestoreBaseStockScrap(row, label);
            await RequireNoBaseScrapAllocations(row.LabelId, fence, token);
            var movement = scrap.WriteOff(Guid.NewGuid(), now);
            try
            {
                if (await StageMovementAsync(movement, metadata, recordAudit: false, token) != InventoryWriteOutcome.Recorded)
                    throw StockScrapError(503, InventoryStockScrapCodesV1.Unavailable);
                await fence(token);
                Audit(metadata, movement.CompanyId, MovementEntityType, movement.Id, "inventory.movement.recorded.v1", "Record", null, 1,
                    "{}", MovementAudit(movement, PayloadHash(movement)), $"Stok hareketi ({movement.Kind})");
            }
            catch (Exception error) when (error is InventoryStoreException or InventoryRuleException)
            {
                await fence(token);
                throw error is InventoryStoreException { Code: InventoryCustomerReturnStockCodesV1.Held }
                    ? StockScrapError(409, InventoryCustomerReturnStockCodesV1.Held, error)
                    : StockScrapError(503, InventoryStockScrapCodesV1.Unavailable, error);
            }
            movementId = movement.Id;
        }
        var decided = new StockScrapDecisionRow { CompanyId = companyContext.CompanyId, ScrapId = row.Id, Decision = decision, Reason = reason,
            MovementId = movementId, PayloadHash = hash, DecidedAtUtc = now, DecidedBy = metadata.ActorId, CorrelationId = metadata.CorrelationId };
        dbContext.StockScrapDecisions.Add(decided); var view = BaseStockScrapView(row, decided);
        dbContext.Commands.Add(BaseScrapCommandRow(DecideBaseScrapCommand, key, hash, metadata, view));
        Audit(metadata, row.CompanyId, StockScrapEntityType, row.Id, decision == DecisionApproved ? "inventory.stock-scrap.approved.v1" : "inventory.stock-scrap.rejected.v1",
            decision == DecisionApproved ? "Approve" : "Reject", 1, 2, JsonSerializer.Serialize(BaseStockScrapView(row, null), Json), JsonSerializer.Serialize(view, Json), reason);
        await SaveStockScrapAsync(fence, token); return new(view, false, decided.CorrelationId, true);
    }

    private async Task RequireNoBaseScrapAllocations(Guid labelId, Func<CancellationToken, Task> fence, CancellationToken token)
    {
        // The native allocation owner is still kilogram-only. A real existing active claim is unknown in base units, never assumed zero or converted.
        var claimed = await dbContext.PhysicalAllocations.AsNoTracking().AnyAsync(x => x.LabelId == labelId && x.Status == (int)StockAllocationStatus.Active, token);
        await fence(token); if (claimed) throw StockScrapError(409, InventoryStockScrapCodesV1.PositionConflict);
    }
    private static bool BaseScrapQuantity(string? text, out decimal value) => decimal.TryParse(text, NumberStyles.AllowDecimalPoint,
        CultureInfo.InvariantCulture, out value) && value > 0 && text == BaseScrapText(value);
    private static string BaseScrapText(decimal value) => value.ToString("0.############################", CultureInfo.InvariantCulture);
    internal static StockScrap RestoreBaseStockScrap(StockScrapRow row, LabelRow label)
    {
        if (row.QuantityKind != 2 || row.BookKg is not null || row.ScrapKg is not null || row.BookPieceCount is not null || row.ScrapPieceCount is not null
            || row.BookBaseQuantity is not { } book || row.ScrapBaseQuantity is not { } quantity || row.UnitId is not { } unit
            || row.UnitProfileId is not { } profile || row.UnitProfileVersion is not { } version || row.QuantityScale is not { } scale
            || label.CompanyId != row.CompanyId || label.Id != row.LabelId || label.ProductId != row.ProductId)
            throw StockScrapError(503, InventoryStockScrapCodesV1.Unavailable);
        var identity = IdentityOnly(label); var binding = new StockBaseUnitBindingV1(row.CompanyId, unit, profile, version, scale);
        if (identity.BaseUnitBinding != binding) throw StockScrapError(503, InventoryStockScrapCodesV1.Unavailable);
        return StockScrap.InBaseUnit(row.Id, row.CompanyId, Position(row.CompanyId, row.OwnerKind, row.OwnerId, row.CustodianKind,
            row.CustodianId, row.LocationId, identity, row.Block), binding, book, quantity, row.ScrappedAtUtc, row.Reason);
    }
    internal static InventoryStockScrapViewV2 BaseStockScrapView(StockScrapRow row, StockScrapDecisionRow? decision)
    {
        if (row.QuantityKind != 2 || row.BookKg is not null || row.ScrapKg is not null || row.BookBaseQuantity is not { } book || row.ScrapBaseQuantity is not { } quantity
            || row.UnitId is not { } unit || row.UnitProfileId is not { } profile || row.UnitProfileVersion is not > 0 || row.QuantityScale is not { } scale
            || book <= 0 || quantity <= 0 || quantity > book || row.BookPieceCount is not null || row.ScrapPieceCount is not null)
            throw StockScrapError(503, InventoryStockScrapCodesV1.Unavailable);
        if (row.Id == Guid.Empty || row.CompanyId == Guid.Empty || row.LabelId == Guid.Empty || row.LabelVersion <= 0
            || row.OwnerKind != (int)StockPartyKind.Company || row.OwnerId != row.CompanyId
            || row.CustodianKind != (int)StockPartyKind.Company || row.CustodianId != row.CompanyId
            || row.LocationId == Guid.Empty || row.ProductId == Guid.Empty || row.Block is not (1 or 2)
            || string.IsNullOrWhiteSpace(row.RecordedBy) || string.IsNullOrWhiteSpace(row.Reason) || row.Reason.Length > StockScrap.MaximumReasonLength
            || row.ScrappedAtUtc == default || row.ScrappedAtUtc.Offset != TimeSpan.Zero || row.RecordedAtUtc == default || row.RecordedAtUtc.Offset != TimeSpan.Zero
            || decision is not null && (decision.CompanyId != row.CompanyId || decision.ScrapId != row.Id
                || string.IsNullOrWhiteSpace(decision.DecidedBy) || decision.DecidedBy == row.RecordedBy || string.IsNullOrWhiteSpace(decision.Reason)
                || decision.DecidedAtUtc == default || decision.DecidedAtUtc.Offset != TimeSpan.Zero
                || (decision.Decision == DecisionApproved ? decision.MovementId is null || decision.MovementId == Guid.Empty : decision.MovementId is not null)))
            throw StockScrapError(503, InventoryStockScrapCodesV1.Unavailable);
        var binding = new StockBaseUnitBindingV1(row.CompanyId, unit, profile, row.UnitProfileVersion.Value, scale);
        _ = StockPhysicalQuantityV1.InBaseUnit(binding, book); _ = StockPhysicalQuantityV1.InBaseUnit(binding, quantity);
        var status = decision is null ? InventoryStockScrapStatusesV1.PendingApproval : decision.Decision == DecisionApproved ? InventoryStockScrapStatusesV1.Approved
            : decision.Decision == DecisionRejected ? InventoryStockScrapStatusesV1.Rejected : throw StockScrapError(503, InventoryStockScrapCodesV1.Unavailable);
        return new(row.Id, row.CompanyId, row.LabelId, row.LabelVersion.ToString(CultureInfo.InvariantCulture), ((StockPartyKind)row.OwnerKind).ToString(), row.OwnerId,
            ((StockPartyKind)row.CustodianKind).ToString(), row.CustodianId, row.LocationId, row.ProductId, ((BlockState)row.Block).ToString(), unit, profile,
            row.UnitProfileVersion.Value.ToString(CultureInfo.InvariantCulture), scale, BaseScrapText(book), BaseScrapText(quantity), BaseScrapText(book - quantity),
            row.ScrappedAtUtc, row.Reason, row.RecordedAtUtc, status, decision is null ? null : new(status, decision.DecidedAtUtc, decision.Reason, decision.MovementId));
    }
    private async Task<InventoryStockScrapResultV2?> BaseScrapKeyReplay(string command, string key, string hash, string actor,
        Func<CancellationToken, Task> fence, CancellationToken token)
    {
        var attempt = await dbContext.Commands.AsNoTracking().SingleOrDefaultAsync(x => x.CommandName == command && x.IdempotencyKeyHash == key, token); await fence(token);
        if (attempt is null) return null;
        if (attempt.PayloadHash != hash || attempt.ActorId != actor) throw StockScrapError(409, InventoryStockScrapCodesV1.IdempotencyConflict);
        var row = await dbContext.StockScraps.AsNoTracking().SingleOrDefaultAsync(x => x.Id == attempt.TargetId, token); await fence(token);
        if (row is null || row.QuantityKind != 2) throw StockScrapError(503, InventoryStockScrapCodesV1.Unavailable);
        StockScrapDecisionRow? decision = null;
        if (command == DecideBaseScrapCommand)
        {
            decision = await dbContext.StockScrapDecisions.AsNoTracking().SingleOrDefaultAsync(x => x.ScrapId == row.Id, token); await fence(token);
            if (decision is null || decision.DecidedBy != actor || row.RecordedBy == actor || decision.PayloadHash != hash)
                throw StockScrapError(409, InventoryStockScrapCodesV1.AlreadyDecided);
        }
        else if (row.RecordedBy != actor || row.PayloadHash != hash) throw StockScrapError(409, InventoryStockScrapCodesV1.ScrapConflict);
        var saved = JsonSerializer.Deserialize<BaseStockScrapCommandResult>(attempt.ResultJson, Json);
        var actual = BaseStockScrapView(row, decision);
        if (saved?.Scrap != actual) throw StockScrapError(503, InventoryStockScrapCodesV1.Unavailable);
        return new(actual, true, attempt.CorrelationId, command == DecideBaseScrapCommand);
    }
    private InventoryCommandRow BaseScrapCommandRow(string command, string key, string hash, InventoryCommandMetadata metadata, InventoryStockScrapViewV2 view) =>
        new() { CompanyId = view.CompanyId, CommandName = command, IdempotencyKeyHash = key, ActorId = metadata.ActorId, PayloadHash = hash,
            TargetId = view.ScrapId, ResultJson = JsonSerializer.Serialize(new BaseStockScrapCommandResult(view), Json), CorrelationId = metadata.CorrelationId,
            RecordedAtUtc = timeProvider.GetUtcNow() };
    private sealed record BaseStockScrapCommandResult(InventoryStockScrapViewV2 Scrap);

    public async Task<InventoryLabelStockScrapsV2?> ReadBaseStockScrapsAsync(Guid labelId, int limit = InventoryStockScrapApiV1.LabelScrapsLimit, CancellationToken token = default)
    {
        RequireResolvedCompany();
        if (labelId == Guid.Empty || limit is < 1 or > InventoryStockScrapApiV1.LabelScrapsLimit) throw StockScrapError(400, InventoryStockScrapCodesV1.ValidationFailed);
        var label = await dbContext.Labels.AsNoTracking().SingleOrDefaultAsync(x => x.Id == labelId, token);
        if (label is null) return null;
        if (label.StockQuantityKind != 2) throw StockScrapError(409, InventoryStockScrapCodesV1.PositionConflict);
        var rows = await dbContext.StockScraps.AsNoTracking().Where(x => x.LabelId == labelId).OrderByDescending(x => x.RecordedAtUtc).ThenByDescending(x => x.Id).Take(limit + 1).ToArrayAsync(token);
        var ids = rows.Take(limit).Select(x => x.Id).ToArray();
        var decisions = await dbContext.StockScrapDecisions.AsNoTracking().Where(x => ids.Contains(x.ScrapId)).ToDictionaryAsync(x => x.ScrapId, token);
        return new(labelId, rows.Take(limit).Select(x => BaseStockScrapView(x, decisions.GetValueOrDefault(x.Id))).ToArray(), rows.Length > limit);
    }
}
