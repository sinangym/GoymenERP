using System.Text.Json;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Costing;
using GoymenERP.Modules.Inventory.Domain.Labels;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Opening;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;
using Codes = GoymenERP.Modules.Inventory.Application.InventoryStockCostClassChangeCodesV1;
using Kinds = GoymenERP.Modules.Inventory.Application.InventoryStockCostClassChangeKindV1;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>URT-D128: goods go from the average of one accounting class to that of another; the goods themselves do not move.</summary>
public sealed partial class InventoryStore : IInventoryStockCostClassChangeStoreV1
{
    internal const string ChangeStockCostClassCommand = "inventory.stock-cost-class.change.v1";

    /// <param name="Labels">Every label that takes the new class.</param>
    /// <param name="Taken">Null for goods without a cost yet, and for goods that go at the average.</param>
    private sealed record CostClassMove(Guid ProductId, Guid LocationId, int From, int To, IReadOnlyList<LabelRow> Labels,
        IReadOnlyDictionary<Guid, decimal> Stock, CostPool Source, CostPool Target, WrongCostClassResult? Taken, IReadOnlyList<ClassSale> Sales);

    private sealed record ClassSale(MovementRow Movement, MovementLineRow Line, bool Own);

    public async Task<InventoryStockCostClassChangeResultV1> ChangeStockCostClassAsync(Guid labelId, InventoryStockCostClassMoveV1 request,
        InventoryCommandMetadata metadata, Func<CancellationToken, Task> freshAuthorityFence, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(freshAuthorityFence);
        RequireTransferCall(metadata);
        if (labelId == Guid.Empty || request.Kind is not (Kinds.PurposeChange or Kinds.Correction or Kinds.FirstClass)
            || !IsCostClass(request.ToCostClass) || request.FromCostClass is not null && !IsCostClass(request.FromCostClass)
            || request.FromCostClass == request.ToCostClass || request.FromCostClass is null != (request.Kind == Kinds.FirstClass)
            || request.Kind == Kinds.PurposeChange && !(IsBought(request.FromCostClass) && IsBought(request.ToCostClass))
            || request.Reason?.Trim() is not { Length: > 0 and <= InventoryStockCostClassChangeApiV1.MaximumReasonLength } reason
            || reason.Any(char.IsControl))
            throw TransferError(400, InventoryTransferCodesV1.ValidationFailed);
        try
        {
            return await WithinPhysicalValidationTransactionAsync(() => ChangeStockCostClassCoreAsync(labelId, request with { Reason = reason }, metadata,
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

        static bool IsCostClass(string? value) => IsBought(value) || InventoryAccountClassV1.IsOutputClass(value);
        static bool IsBought(string? value) => value is InventoryAccountClassV1.Trade or InventoryAccountClassV1.Production;
    }

    public async Task<InventoryStockCostClassViewV1?> ReadStockCostClassAsync(Guid labelId, CancellationToken cancellationToken = default)
    {
        RequireResolvedCompany();
        var label = await dbContext.Labels.AsNoTracking().SingleOrDefaultAsync(row => row.Id == labelId, cancellationToken);
        if (label is null) return null;
        var current = InventoryCostClasses.NameOf(label.CostClass);
        var none = new InventoryStockCostClassViewV1(labelId, current, null, false, []);
        if (await dbContext.MovementLines.AsNoTracking().AnyAsync(line => line.LabelId == labelId && (line.OwnerKind != (int)StockPartyKind.Company
                || line.OwnerId != companyContext.CompanyId), cancellationToken)) return none;
        var (costStatus, waitingSince) = await InventoryCostStatuses.OfAsync(dbContext, labelId, cancellationToken);
        none = none with { CostStatus = costStatus, CostWaitingSinceUtc = waitingSince };
        if (label.StockQuantityKind != 1 || label.Classification == (int)LabelClassification.Scrap
            || await InventoryLabelAccountClasses.RootsAsync(dbContext, labelId, cancellationToken) is not { } roots)
            return none;
        var made = await (from line in dbContext.MovementLines.AsNoTracking()
            join movement in dbContext.Movements.AsNoTracking() on line.MovementId equals movement.Id
            where roots.Contains(line.LabelId) && movement.Kind == (int)StockMovementKind.Receipt
                && movement.SourceKind == InventoryManufacturingRealizationContractV1.OutputSourceKind
            select movement.Id).AnyAsync(cancellationToken);
        var opening = !made && await dbContext.OpeningCountLines.AsNoTracking().AnyAsync(line => roots.Contains(line.LabelId), cancellationToken);
        string[] outputs = [InventoryAccountClassV1.SemiFinished, InventoryAccountClassV1.FinishedProduced];
        string[] bought = [InventoryAccountClassV1.Trade, InventoryAccountClassV1.Production];
        var command = current is not null ? InventoryStockCostClassCommandV1.Change
            : !made ? InventoryStockCostClassCommandV1.Give
            // The command for outputs names the label that production made, not a part of it.
            : roots.Contains(labelId) && !await dbContext.OutputAccountClasses.AsNoTracking().AnyAsync(row => row.LabelId == labelId, cancellationToken)
                ? InventoryStockCostClassCommandV1.GiveOutput : null;
        if (command is null) return none;
        return none with
        {
            Command = command,
            Choices = [.. (opening ? [.. bought, .. outputs] : made ? outputs : bought).Where(name => name != current).Select(name =>
                new InventoryStockCostClassChoiceV1(name, current is null ? []
                    : bought.Contains(current) && bought.Contains(name) ? [Kinds.PurposeChange, Kinds.Correction] : [Kinds.Correction]))],
        };
    }

    private async Task<InventoryStockCostClassChangeResultV1> ChangeStockCostClassCoreAsync(Guid labelId, InventoryStockCostClassMoveV1 request,
        InventoryCommandMetadata metadata, Func<CancellationToken, Task> freshAuthorityFence, CancellationToken token)
    {
        await LockPhysicalValidationAsync(token);
        var keyHash = GenealogyHash(metadata.IdempotencyKey.Trim());
        var payloadHash = GenealogyPayloadHash(new { labelId, request.Kind, request.FromCostClass, request.ToCostClass, request.Reason });
        var prior = await dbContext.Commands.AsNoTracking().SingleOrDefaultAsync(row => row.CommandName == ChangeStockCostClassCommand
            && row.IdempotencyKeyHash == keyHash, token);
        if (prior is not null)
        {
            await RequireFreshAuthorityAsync(freshAuthorityFence, token);
            if (prior.PayloadHash != payloadHash || !string.Equals(prior.ActorId, metadata.ActorId, StringComparison.Ordinal))
                throw TransferError(409, InventoryTransferCodesV1.IdempotencyConflict);
            return new(JsonSerializer.Deserialize<InventoryStockCostClassChangedAnswerV1>(prior.ResultJson, Json)
                ?? throw TransferError(503, InventoryTransferCodesV1.Unavailable), true, prior.CorrelationId);
        }

        var label = await dbContext.Labels.SingleOrDefaultAsync(row => row.Id == labelId, token)
            ?? throw TransferError(404, InventoryLabelGenealogyCodesV1.LabelNotFound);
        if (label.StockQuantityKind != 1 || label.Classification == (int)LabelClassification.Scrap) throw TransferError(409, Codes.NotApplicable);
        if (label.CostClass != InventoryCostClasses.Of(request.FromCostClass)) throw TransferError(409, Codes.Changed);
        var to = InventoryCostClasses.Of(request.ToCostClass);
        var move = request.Kind == Kinds.PurposeChange
            ? await ChangeOfPurposeAsync(label, to, token)
            : await CorrectionAsync(label, to, metadata.ActorId.Trim(), token);
        var answer = await RecordCostClassMoveAsync(move, request, metadata, token);
        var json = JsonSerializer.Serialize(answer, Json);
        dbContext.Commands.Add(new InventoryCommandRow
        {
            CompanyId = companyContext.CompanyId, CommandName = ChangeStockCostClassCommand, IdempotencyKeyHash = keyHash, ActorId = metadata.ActorId,
            PayloadHash = payloadHash, TargetId = labelId, ResultJson = json, CorrelationId = metadata.CorrelationId, RecordedAtUtc = answer.ChangedAtUtc,
        });
        Audit(metadata, companyContext.CompanyId, InventoryStockCostClassChangedOutboxV1.AggregateType, answer.ChangeId, ChangeStockCostClassCommand, request.Kind,
            versionBefore: null, versionAfter: 1, JsonSerializer.Serialize(new { labelId, costClass = request.FromCostClass }, Json), json, request.Reason);
        await RequireFreshAuthorityAsync(freshAuthorityFence, token);
        await dbContext.SaveChangesAsync(token);
        if (move.From == InventoryCostClasses.NotChosen)
        {
            // Goods that went into production without a class are announced again with it. The class is read back, so it is saved first.
            await InventoryProductionCostEvents.ReviseMaterialClassAsync(dbContext, answer.LabelIds, metadata, answer.ChangedAtUtc, token);
            if (dbContext.ChangeTracker.HasChanges()) await dbContext.SaveChangesAsync(token);
        }

        return new(answer, false, metadata.CorrelationId);
    }

    private async Task<CostClassMove> ChangeOfPurposeAsync(LabelRow label, int to, CancellationToken token)
    {
        var held = await dbContext.Balances.AsNoTracking().Where(row => row.LabelId == label.Id && row.QuantityKg > 0m).ToListAsync(token);
        if (held.Count == 0 || held.Any(row => !IsOursHere(row.OwnerKind, row.OwnerId, row.CustodianKind, row.CustodianId))
            || held.Select(row => row.LocationId).Distinct().Skip(1).Any())
            throw TransferError(409, Codes.NotInStock);
        var location = held[0].LocationId;
        var (source, target) = await PoolsOfAsync(location, label.ProductId, label.CostClass, to, token);
        return new(label.ProductId, location, label.CostClass, to, [label], new Dictionary<Guid, decimal> { [label.Id] = held.Sum(row => row.QuantityKg) },
            source, target, null, []);
    }

    private bool IsOursHere(int ownerKind, Guid ownerId, int custodianKind, Guid custodianId) => ownerKind == (int)StockPartyKind.Company
        && ownerId == companyContext.CompanyId && custodianKind == (int)StockPartyKind.Company && custodianId == companyContext.CompanyId;

    private async Task<(CostPool Source, CostPool Target)> PoolsOfAsync(Guid location, Guid product, int from, int to, CancellationToken token)
    {
        var tl = SettingsCurrencyIdentitiesV1.TurkishLira;
        var source = await ReadCostPoolAsync(dbContext, companyContext, location, product, tl, from, token);
        var target = await ReadCostPoolAsync(dbContext, companyContext, location, product, tl, to, token);
        return source.IsConsistent && target.IsConsistent ? (source, target) : throw TransferError(409, Codes.CostNotReady);
    }

    /// <summary>
    /// Everything that came of the same entry takes the right class. It leaves the average as if it had never been in it, which is only
    /// possible while nothing but sales, other entries and their invoices touched that average since.
    /// </summary>
    private async Task<CostClassMove> CorrectionAsync(LabelRow label, int to, string actor, CancellationToken token)
    {
        if (await InventoryLabelAccountClasses.RootsAsync(dbContext, label.Id, token) is not { Count: 1 } roots
            || await InventoryLabelAccountClasses.DescendantsAsync(dbContext, roots, token) is not { } family)
            throw TransferError(409, Codes.NotTraceable);
        var root = roots.Single();
        var members = await dbContext.Labels.Where(row => family.Contains(row.Id)).ToListAsync(token);
        // A label with goods of another entry in it, or a part whose purpose was changed since, cannot be taken back as one entry.
        if (await dbContext.LabelTransformations.AsNoTracking().AnyAsync(change => change.Kind != (int)InventoryLabelTransformationKind.Manufacturing
                && dbContext.LabelTransformationOutputs.Any(output => output.TransformationId == change.Id && family.Contains(output.LabelId))
                && dbContext.LabelTransformationInputs.Any(input => input.TransformationId == change.Id && !family.Contains(input.LabelId)), token))
            throw TransferError(409, Codes.NotTraceable);
        if (members.Any(row => row.CostClass != label.CostClass)) throw TransferError(409, Codes.Changed);

        var moved = await (from line in dbContext.MovementLines.AsNoTracking()
            join movement in dbContext.Movements.AsNoTracking() on line.MovementId equals movement.Id
            where family.Contains(line.LabelId)
            select new ClassSale(movement, line, true)).ToListAsync(token);
        var entries = moved.Where(row => row.Line.LabelId == root && row.Movement.Kind == (int)StockMovementKind.Receipt).ToArray();
        if (entries is not [{ } entry]) throw TransferError(409, Codes.NotTraceable);
        if (moved.Any(row => !IsOursHere(row.Line.OwnerKind, row.Line.OwnerId, row.Line.CustodianKind, row.Line.CustodianId)))
            throw TransferError(409, entry.Line.OwnerKind != (int)StockPartyKind.Company || entry.Line.OwnerId != companyContext.CompanyId
                ? Codes.NotApplicable : Codes.NotTraceable);
        await RequireClassOfOriginAsync(entry.Movement, root, label.CostClass, to, token);
        await RequireAnotherPersonAsync(entry.Movement, label.CostClass, family, actor, token);
        try
        {
            return await AtOwnCostAsync(label, to, family, members, moved, entry, token);
        }
        catch (InventoryTransferException exception) when (label.CostClass == InventoryCostClasses.NotChosen && exception.Code == Codes.NotTraceable)
        {
            return await FirstClassAtAverageAsync(label, to, family, members, moved, entry, token);
        }
    }

    /// <summary>
    /// ASSUMPTION-URTD128-2: production has used goods of the average nobody chose a class for, or the goods were carried elsewhere. What they
    /// cost there stays, so the goods take the average with them.
    /// </summary>
    private async Task<CostClassMove> FirstClassAtAverageAsync(LabelRow label, int to, IReadOnlyCollection<Guid> family, IReadOnlyList<LabelRow> members,
        IReadOnlyList<ClassSale> moved, ClassSale entry, CancellationToken token)
    {
        var held = await dbContext.Balances.AsNoTracking().Where(row => family.Contains(row.LabelId) && row.QuantityKg > 0m).ToListAsync(token);
        var places = held.Select(row => row.LocationId).Distinct().ToArray();
        if (places.Length > 1 || held.Any(row => !IsOursHere(row.OwnerKind, row.OwnerId, row.CustodianKind, row.CustodianId)))
            throw TransferError(409, Codes.NotTraceable);
        var location = places.Length == 1 ? places[0] : entry.Line.LocationId;
        var (source, target) = await PoolsOfAsync(location, label.ProductId, label.CostClass, to, token);
        return new(label.ProductId, location, label.CostClass, to, members,
            held.GroupBy(row => row.LabelId).ToDictionary(group => group.Key, group => group.Sum(row => row.QuantityKg)), source, target, null,
            [.. moved.Where(row => row.Line.Direction == (int)StockDirection.Out && IsSale(row.Movement))
                .OrderBy(row => row.Movement.RecordedAtUtc).ThenBy(row => row.Movement.Id)]);
    }

    private async Task<CostClassMove> AtOwnCostAsync(LabelRow label, int to, IReadOnlyCollection<Guid> family, IReadOnlyList<LabelRow> members,
        IReadOnlyList<ClassSale> moved, ClassSale entry, CancellationToken token)
    {
        var left = moved.Where(row => row != entry && row.Movement.Kind is not ((int)StockMovementKind.Block or (int)StockMovementKind.Release)).ToArray();
        // A class that production already announced is never replaced, so goods that were used up keep it.
        if (left.Any(row => row.Line.LocationId != entry.Line.LocationId || row.Line.Direction != (int)StockDirection.Out
            || !IsSale(row.Movement) && (row.Movement.Kind is not ((int)StockMovementKind.Issue or (int)StockMovementKind.Scrap)
                || label.CostClass != InventoryCostClasses.NotChosen)))
            throw TransferError(409, Codes.NotTraceable);
        if (moved.Select(row => row.Movement.Id).Distinct().Count() != moved.Count) throw TransferError(409, Codes.NotTraceable);

        var (location, product) = (entry.Line.LocationId, entry.Line.ProductId);
        var stock = (await dbContext.Balances.AsNoTracking().Where(row => family.Contains(row.LabelId) && row.QuantityKg > 0m).ToListAsync(token))
            .GroupBy(row => row.LabelId).ToDictionary(group => group.Key, group => group.Sum(row => row.QuantityKg));
        if (stock.Values.Sum() != entry.Line.QuantityKg - left.Sum(row => row.Line.QuantityKg)) throw TransferError(409, Codes.NotTraceable);
        var (source, target) = await PoolsOfAsync(location, product, label.CostClass, to, token);
        var none = new CostClassMove(product, location, label.CostClass, to, members, stock, source, target, null, []);
        if (await OwnCostAsync(entry.Movement, entry.Line, label.CostClass, token) is not { } own)
        {
            // Without any cost the goods are in no average: only their class changes, and their sales go on waiting with them.
            if (family.Any(id => source.UnpricedShares.GetValueOrDefault(id) is { } share && share.CompareTo(ExactCostRatio.Of(1m)) != 0)
                || stock.Count > 0 && stock.Keys.Any(id => !source.UnpricedShares.ContainsKey(id)))
                throw TransferError(409, Codes.CostNotReady);
            return none;
        }

        var counted = entry.Movement.SourceKind == OpeningCount.SourceKind;
        var began = await dbContext.MovementCostStamps.AsNoTracking().Where(row => row.MovementId == entry.Movement.Id)
            .MinAsync(row => (DateTimeOffset?)row.RecordedAtUtc, token)
            ?? (counted ? entry.Movement.RecordedAtUtc : throw TransferError(409, Codes.CostNotReady));
        var ownMovements = moved.Select(row => row.Movement.Id).ToHashSet();
        var changes = (await InventoryCostPoolEffects.ReadAsync(dbContext, token)).Where(effect => effect.ProductId == product && effect.LocationId == location
            && effect.CostClass == label.CostClass && effect.RecordedAtUtc >= began).OrderBy(effect => effect.RecordedAtUtc).ToArray();
        var ids = changes.Where(effect => effect.From == InventoryCostPoolEffects.Source.Movement).Select(effect => effect.SourceId).Distinct().ToArray();
        var known = moved.ToDictionary(row => row.Movement.Id);
        foreach (var batch in ids.Where(id => !known.ContainsKey(id)).Chunk(1000))
            foreach (var row in await (from line in dbContext.MovementLines.AsNoTracking()
                         join movement in dbContext.Movements.AsNoTracking() on line.MovementId equals movement.Id
                         join goods in dbContext.Labels.AsNoTracking() on line.LabelId equals goods.Id
                         where batch.Contains(movement.Id) && line.LocationId == location && line.ProductId == product && goods.CostClass == label.CostClass
                         select new ClassSale(movement, line, false)).ToListAsync(token))
                if (!known.TryAdd(row.Movement.Id, row)) throw TransferError(409, Codes.NotTraceable);
        var steps = changes.SelectMany(effect => counted && effect.From == InventoryCostPoolEffects.Source.Opening
            ? OpeningSteps(effect, own, entry.Line.QuantityKg - left.Where(row => row.Movement.RecordedAtUtc < effect.RecordedAtUtc).Sum(row => row.Line.QuantityKg))
            : [StepOf(effect, entry.Movement.Id, ownMovements, known) ?? throw TransferError(409, Codes.NotTraceable)]).ToArray();
        var taken = WrongCostClassCalculator.Take(source.ExactPosition ?? new(ExactCostRatio.Of(0m), 0m), steps, own);
        if (taken is null || taken.MovedKilograms.CompareTo(ExactCostRatio.Of(stock.Values.Sum())) != 0
            || taken.Corrections.Any(row => row.UnitCost.Round(4) >= AverageLimit))
            throw TransferError(409, Codes.NotTraceable);

        var sales = known.Values.Where(row => IsSale(row.Movement) && ids.Contains(row.Movement.Id)).ToArray();
        var saleIds = sales.Where(row => row.Own || taken.Corrections.Any(correction => correction.Id == row.Movement.Id)).Select(row => row.Movement.Id).ToArray();
        // A sale that came back, or whose cost was already settled another way, is not settled twice.
        if (await dbContext.ShipmentCostCorrections.AnyAsync(row => saleIds.Contains(row.MovementId), token)
            || await dbContext.ShipmentCostCompletions.AnyAsync(row => saleIds.Contains(row.MovementId), token)
            || await dbContext.Movements.AnyAsync(row => saleIds.Contains(row.SourceId), token))
            throw TransferError(409, Codes.NotTraceable);
        return none with { Taken = taken, Sales = [.. sales.OrderBy(row => row.Movement.RecordedAtUtc).ThenBy(row => row.Movement.Id)] };

    }

    private static bool IsSale(MovementRow movement) => movement.Kind == (int)StockMovementKind.Issue
        && movement.SourceKind == StockMovementSourceKinds.DefiniteShipment;

    /// <summary>One opening cost priced all that was counted there; the goods in question are their part of it, at the same unit cost.</summary>
    private static CostPoolStep[] OpeningSteps(InventoryCostPoolEffects.Effect effect, ExactCostRatio unit, decimal goods)
    {
        var (part, rest) = (ExactCostRatio.Of(goods), effect.Kg.Subtract(ExactCostRatio.Of(goods)));
        var step = new CostPoolStep(effect.SourceId, CostPoolStepKind.Entry, part, part.Multiply(unit), part.Multiply(unit), Wrong: true);
        return rest.Sign == 0 ? [step] : rest.Sign < 0 ? throw TransferError(409, Codes.NotTraceable)
            : [step, new(effect.SourceId, CostPoolStepKind.Entry, rest, rest.Multiply(unit), rest.Multiply(unit))];
    }

    private static CostPoolStep? StepOf(InventoryCostPoolEffects.Effect effect, Guid entry, IReadOnlySet<Guid> own, IReadOnlyDictionary<Guid, ClassSale> known)
    {
        var zero = ExactCostRatio.Of(0m);
        if (effect.From == InventoryCostPoolEffects.Source.Movement)
        {
            if (!known.TryGetValue(effect.SourceId, out var row)) return null;
            var wrong = own.Contains(effect.SourceId);
            return (StockMovementKind)row.Movement.Kind switch
            {
                StockMovementKind.Receipt or StockMovementKind.TransferAccept when effect.Kg.Sign > 0 =>
                    new(effect.SourceId, CostPoolStepKind.Entry, effect.Kg, effect.Tl, effect.Own, wrong),
                StockMovementKind.Issue or StockMovementKind.Scrap or StockMovementKind.TransferDispatch when effect.Kg.Sign < 0 =>
                    new(effect.SourceId, CostPoolStepKind.Exit, effect.Kg.Multiply(-1m), effect.Tl, effect.Own, wrong, IsSale(row.Movement)),
                _ => null,
            };
        }

        // An invoice or a production closing prices goods. One that prices these goods together with others cannot be taken apart.
        if (effect.From is not (InventoryCostPoolEffects.Source.Invoice or InventoryCostPoolEffects.Source.Production) || effect.Kg.Sign < 0
            || effect.Entries.Count == 0 || effect.Entries.Contains(entry) && effect.Entries.Any(id => id != entry)) return null;
        return new(effect.SourceId, effect.Kg.CompareTo(zero) == 0 ? CostPoolStepKind.Value : CostPoolStepKind.Entry, effect.Kg, effect.Tl, effect.Own,
            effect.Entries.Contains(entry));
    }

    /// <summary>The cost per kilogram the entry has now, its invoices included. Null when it has none at all; a part of a cost is refused.</summary>
    private async Task<ExactCostRatio?> OwnCostAsync(MovementRow entry, MovementLineRow line, int costClass, CancellationToken token)
    {
        var movementId = entry.Id;
        if (entry.SourceKind == OpeningCount.SourceKind)
        {
            var opening = await (from cost in dbContext.OpeningCosts.AsNoTracking()
                join decision in dbContext.OpeningCostDecisions.AsNoTracking() on cost.Id equals decision.OpeningCostId
                where cost.LocationId == line.LocationId && cost.ProductId == line.ProductId && cost.CostClass == costClass
                    && decision.Decision == DecisionApproved && decision.DecidedAtUtc >= entry.RecordedAtUtc
                select cost.UnitCostPerKg).ToListAsync(token);
            return opening.Count == 0 ? null : opening.Count == 1 ? ExactCostRatio.Of(opening[0]) : throw TransferError(409, Codes.NotTraceable);
        }

        var stamp = await dbContext.MovementCostStamps.AsNoTracking().SingleOrDefaultAsync(row => row.MovementId == movementId && row.LineNumber == line.LineNumber
            && row.CurrencyId == SettingsCurrencyIdentitiesV1.TurkishLira, token);
        if (stamp is { Status: (int)InventoryMovementCostStampStatusV1.Known })
        {
            var value = StampUnit(stamp).Multiply(line.QuantityKg);
            // Every kilogram of the receipt took the same part of a later price (ALS-D176). Cancelled invoices are not among the effects.
            foreach (var effect in await dbContext.PurchaseInvoiceReceiptCostEffects.AsNoTracking().Where(row => row.MovementId == movementId).ToListAsync(token))
                value = value.Add(JsonSerializer.Deserialize<InventoryPurchaseInvoiceCostReceiptResultV1>(effect.ResultJson, CostJson)!.SourceDifference.Value());

            return value.Sign < 0 ? throw TransferError(409, Codes.CostNotReady) : value.Divide(line.QuantityKg);
        }

        var first = (await dbContext.PurchaseInvoiceReceiptCostEffects.AsNoTracking().Where(row => row.MovementId == movementId).ToListAsync(token))
            .Select(InventoryPurchaseInvoiceCostStoreV1.FirstCostReceipt).ToArray();
        if (first.Length > 0)
        {
            var kilograms = first.Aggregate(ExactCostRatio.Of(0m), (sum, row) => sum.Add(row.InvoicedPhysicalKg.Value()));
            return kilograms.CompareTo(ExactCostRatio.Of(line.QuantityKg)) != 0 ? throw TransferError(409, Codes.CostNotReady)
                : first.Aggregate(ExactCostRatio.Of(0m), (sum, row) => sum.Add(row.InvoiceTlValue.Value())).Divide(kilograms);
        }

        var produced = await (from recognition in dbContext.MovementCostRecognitions.AsNoTracking()
            join generation in dbContext.ManufacturingCostGenerations.AsNoTracking() on recognition.GenerationId equals (Guid?)generation.Id
            where recognition.MovementId == movementId && recognition.LineNumber == line.LineNumber
                && recognition.CurrencyId == SettingsCurrencyIdentitiesV1.TurkishLira && generation.State == (int)InventoryManufacturingCostGenerationStateV1.Recognized
            select generation.LastResultJson).ToListAsync(token);
        if (produced.Count == 0) return null;
        return produced.Count == 1 && JsonSerializer.Deserialize<InventoryManufacturingCostGenerationResultV1>(produced[0], CostJson)!.Outputs
                .Single(row => row.ReceiptMovementId == movementId) is { OriginalTlAmount: { } amount, NetQuantityKg: > 0m and var net }
            ? ExactCostRatio.Of(amount).Divide(net) : throw TransferError(409, Codes.CostNotReady);
    }

    /// <summary>Bought goods are 153 or 150, an output of ours is 151 or 152; what was counted at the opening may be any of them.</summary>
    private async Task RequireClassOfOriginAsync(MovementRow entry, Guid root, int from, int to, CancellationToken token)
    {
        var made = entry.SourceKind == InventoryManufacturingRealizationContractV1.OutputSourceKind;
        var output = to is InventoryCostClasses.SemiFinished or InventoryCostClasses.FinishedProduced;
        var opening = !made && await dbContext.OpeningCountLines.AnyAsync(line => line.LabelId == root, token);
        if (!opening && made != output) throw TransferError(409, Codes.NotApplicable);
        // The class of an output is given with its own command first; Accounting's events follow that one.
        if (made && from == InventoryCostClasses.NotChosen && !await dbContext.OutputAccountClasses.AnyAsync(row => row.LabelId == root
                && row.AccountClass == InventoryCostClasses.NameOf(to), token))
            throw TransferError(409, Codes.NotApplicable);
    }

    private async Task RequireAnotherPersonAsync(MovementRow entry, int from, IReadOnlyCollection<Guid> family, string actor, CancellationToken token)
    {
        if (from == InventoryCostClasses.NotChosen) return;
        var makers = await (from change in dbContext.StockCostClassChanges.AsNoTracking()
            where dbContext.StockCostClassChangeLabels.Any(label => label.ChangeId == change.Id && family.Contains(label.LabelId))
            select change.RecordedBy).Distinct().ToListAsync(token);
        if (makers.Append(entry.RecordedBy).Any(maker => string.Equals(maker.Trim(), actor, StringComparison.OrdinalIgnoreCase)))
            throw TransferError(409, Codes.SamePerson);
    }

    private async Task<InventoryStockCostClassChangedAnswerV1> RecordCostClassMoveAsync(CostClassMove move, InventoryStockCostClassMoveV1 request,
        InventoryCommandMetadata metadata, CancellationToken token)
    {
        var (now, changeId, companyId) = (timeProvider.GetUtcNow(), Guid.NewGuid(), companyContext.CompanyId);
        var (zero, empty) = (ExactCostRatio.Of(0m), new ExactAverageCostPool(ExactCostRatio.Of(0m), 0m));
        var moves = new List<StoredStockCostClassMove>();
        // The dollar average is only shown (URT-D82): there the goods always go at the average.
        var foreign = await dbContext.CurrencyAverageCostLedger.AsNoTracking().Where(row => row.LocationId == move.LocationId
            && row.ProductId == move.ProductId && row.CostClass == move.From).Select(row => row.CurrencyId).Distinct().ToListAsync(token);
        var shown = new List<(Guid Currency, CostPool From, CostPool To)>();
        foreach (var currency in foreign)
            shown.Add((currency, await ReadCostPoolAsync(dbContext, companyContext, move.LocationId, move.ProductId, currency, move.From, token),
                await ReadCostPoolAsync(dbContext, companyContext, move.LocationId, move.ProductId, currency, move.To, token)));

        if (move.Taken is { } taken)
            await MoveAsync(SettingsCurrencyIdentitiesV1.TurkishLira, move.Source, move.Target, taken.Position, taken.MovedKilograms, taken.MovedValue);
        else await MoveAtAverageAsync(SettingsCurrencyIdentitiesV1.TurkishLira, move.Source, move.Target);
        foreach (var (currency, from, to) in shown.Where(row => row.From.IsConsistent && row.To.IsConsistent)) await MoveAtAverageAsync(currency, from, to);
        foreach (var label in move.Labels) label.CostClass = move.To;

        var (fromName, toName) = (InventoryCostClasses.NameOf(move.From) ?? InventoryAccountClassV1.Unknown, InventoryCostClasses.NameOf(move.To)!);
        var shipments = new List<InventoryStockCostClassShipmentV1>();
        foreach (var sale in move.Sales)
        {
            var corrected = move.Taken?.Corrections.SingleOrDefault(row => row.Id == sale.Movement.Id);
            if (corrected is null && !sale.Own) continue;
            var unit = corrected?.PreviousUnitCost ?? await dbContext.MovementCostStamps.AsNoTracking().Where(row => row.MovementId == sale.Movement.Id
                && row.CurrencyId == SettingsCurrencyIdentitiesV1.TurkishLira).Select(row => row.UnitCostPerKg).SingleOrDefaultAsync(token);
            // A sale that still waits for its cost is announced when it gets one.
            if (unit is not { } paid) continue;
            var correctionId = corrected is null ? (Guid?)null : Guid.NewGuid();
            var adjustment = InventoryExactCostRatioV1.From(corrected?.Adjustment ?? zero);
            if (corrected is not null)
                dbContext.ShipmentCostCorrections.Add(new ShipmentCostCorrectionRow
                {
                    CompanyId = companyId, MovementId = sale.Movement.Id, Sequence = 1, Id = correctionId!.Value, Kind = (int)ShipmentCostCorrectionKind.ClassCorrected,
                    CostClassChangeId = changeId, PreviousUnitCostPerKg = paid, UnitCostPerKg = corrected.UnitCost.Round(AverageCostPrecision.InternalScale),
                    CostOfSalesAdjustmentJson = JsonSerializer.Serialize(adjustment, CostJson), RecordedBy = metadata.ActorId, CorrelationId = metadata.CorrelationId,
                    CausationId = metadata.CausationId, RecordedAtUtc = now,
                });
            shipments.Add(new(correctionId, sale.Movement.SourceId, sale.Movement.Id, InventoryWeighingDifferenceOutbox.BusinessDate(sale.Movement.OccurredAtUtc),
                KgText(sale.Line.QuantityKg), paid, corrected?.UnitCost.Round(AverageCostPrecision.InternalScale) ?? paid, adjustment, fromName,
                sale.Own ? toName : fromName));
        }

        var kilograms = move.Stock.Values.Sum();
        dbContext.StockCostClassChanges.Add(new StockCostClassChangeRow
        {
            CompanyId = companyId, Id = changeId, Kind = (int)Enum.Parse<StockCostClassChangeKind>(request.Kind),
            ProductId = move.ProductId, LocationId = move.LocationId, FromClass = move.From, ToClass = move.To, QuantityKg = kilograms,
            MovesJson = JsonSerializer.Serialize(moves, CostJson), Reason = request.Reason, RecordedBy = metadata.ActorId.Trim(),
            CorrelationId = metadata.CorrelationId.Trim(), RecordedAtUtc = now,
        });
        var labels = move.Labels.Select(label => label.Id).Order().ToArray();
        dbContext.StockCostClassChangeLabels.AddRange(labels.Select(id => new StockCostClassChangeLabelRow { CompanyId = companyId, ChangeId = changeId, LabelId = id }));
        var lira = moves.SingleOrDefault(row => row.CurrencyId == SettingsCurrencyIdentitiesV1.TurkishLira);
        // Goods without a cost have nothing to post; Accounting hears of them with their first cost.
        if (lira is not null || shipments.Count > 0)
            AnnounceCostClassChange(new(Guid.NewGuid(), companyId, changeId, request.Kind, move.ProductId, move.LocationId, fromName, toName, KgText(kilograms),
                lira?.ValueOut, lira?.ValueIn, labels, shipments, InventoryWeighingDifferenceOutbox.BusinessDate(now), metadata.ActorId, metadata.CorrelationId), metadata, now);
        var whole = lira is not null && lira.Kilograms.Value().CompareTo(ExactCostRatio.Of(kilograms)) == 0;
        return new(changeId, request.Kind, move.ProductId, move.LocationId, InventoryCostClasses.NameOf(move.From), toName, KgText(kilograms),
            whole ? lira!.ValueIn.Value().Round(2) : null, labels, shipments.Count(row => row.CorrectionId is not null), request.Reason, metadata.ActorId.Trim(), now);

        async Task MoveAtAverageAsync(Guid currency, CostPool from, CostPool to)
        {
            var priced = move.Stock.Aggregate(zero, (sum, row) => sum.Add(from.PricedQuantity(row.Key, row.Value)));
            if (priced.Sign == 0) return;
            var position = from.ExactPosition!;
            await MoveAsync(currency, from, to, position.Remove(priced), priced, priced.Multiply(position.AverageCostPerKg));
        }

        async Task MoveAsync(Guid currency, CostPool from, CostPool to, ExactAverageCostPool rest, ExactCostRatio goods, ExactCostRatio value)
        {
            var (had, held) = (from.ExactPosition ?? empty, to.ExactPosition ?? empty);
            var joined = goods.Sign == 0 ? held : held.Add(goods, value);
            if (joined.AverageCostPerKg >= AverageLimit) throw TransferError(409, Codes.CostNotReady);
            var versionOut = await WriteCostPoolAsync(dbContext, companyContext, timeProvider, move.LocationId, move.ProductId, currency, from, rest, token);
            var versionIn = goods.Sign == 0 ? to.Version
                : await WriteCostPoolAsync(dbContext, companyContext, timeProvider, move.LocationId, move.ProductId, currency, to, joined, token);
            moves.Add(new(currency, InventoryExactCostRatioV1.From(goods), InventoryExactCostRatioV1.From(rest.Value.Subtract(had.Value)),
                InventoryExactCostRatioV1.From(joined.Value.Subtract(held.Value)), versionOut, versionIn));
        }
    }

    private void AnnounceCostClassChange(InventoryStockCostClassChangedV1 payload, InventoryCommandMetadata metadata, DateTimeOffset now) =>
        dbContext.OutboxMessages.Add(new InventoryOutboxRow
        {
            Id = payload.EventId,
            CompanyId = payload.CompanyId,
            EventType = InventoryStockCostClassChangedOutboxV1.EventType,
            SchemaVersion = InventoryStockCostClassChangedOutboxV1.SchemaVersion,
            SourceOperation = InventoryStockCostClassChangedOutboxV1.SourceOperation,
            AggregateType = InventoryStockCostClassChangedOutboxV1.AggregateType,
            AggregateId = payload.ChangeId,
            AggregateVersion = 1,
            Sequence = 1,
            PayloadJson = JsonSerializer.Serialize(payload, CostJson),
            OccurredAtUtc = now,
            RecordedAtUtc = now,
            CorrelationId = metadata.CorrelationId,
            CausationId = metadata.CausationId,
        });
}
