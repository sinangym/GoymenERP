using System.Globalization;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Costing;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Inventory.Domain.Transfers;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>
/// İP-08 / M1b: the Inventory-owned current stock value read (contract V1). For the resolved company only and untracked it
/// gathers three parts (#1189 7874504093), every figure from a cost Inventory already recorded, nothing derived:
/// <list type="bullet">
/// <item>On hand: the company's own goods it holds (KLN-D84) at the owner cost pools; for the company base currency of
/// kilogram stock the pool must agree with its legacy ledger row (the company-wide read's rule). The arithmetic is
/// <see cref="CompanyStockValueCalculator"/>.</item>
/// <item>Held elsewhere: the company's goods a counterparty holds, at the unit cost stamped by the dispatch of the transfer
/// whose acceptance put them at that place (the latest such acceptance of the label there).</item>
/// <item>In transit: the dispatched, not yet restored quantity of every in-transit transfer, at its dispatch stamp.</item>
/// </list>
/// A part that cannot be told is Unavailable with a code, never a smaller total. It measures
/// <see cref="ErpPermissions.InventoryAverageCostRead"/> (company-wide) for the server's actor before and after reading,
/// writes nothing and creates no audit or attempt (a read).
/// </summary>
internal sealed class InventoryCompanyStockValueReadPort(
    InventoryDbContext dbContext,
    ICompanyContext companyContext,
    ICurrentUser currentUser,
    IErpAuthorityRevalidationService authority,
    TimeProvider timeProvider) : IInventoryCompanyStockValueReadPortV1
{
    private static readonly JsonSerializerOptions CostJson = new JsonSerializerOptions(JsonSerializerDefaults.Web);
    private static readonly Guid BaseCurrency = SettingsCurrencyIdentitiesV1.TurkishLira;

    /// <summary>The read is repeated once when the company's state moved during it; a second move answers ConcurrentChange.</summary>
    internal const int Attempts = 2;

    public async Task<InventoryCompanyStockValueAnswerV1> ReadCurrentAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!TryContext(out var company, out var actor) || !await FenceAsync(company, actor, cancellationToken))
        {
            return InventoryCompanyStockValueAnswerV1.Denied();
        }

        for (var attempt = 1; ; attempt++)
        {
            // B P2-2: the parts are read by several statements (RCSI: each sees its own start). The marks before and after
            // them must be equal, else a movement, a pool/ledger/stamp update or a transfer state change committed in between
            // and a part could hold it twice or not at all: that read gives no figure.
            var before = await StockStateMark.ReadAsync(dbContext, company, cancellationToken);
            var snapshot = await ReadSnapshotAsync(company, cancellationToken);
            var after = await StockStateMark.ReadAsync(dbContext, company, cancellationToken);
            var readAt = timeProvider.GetUtcNow().ToUniversalTime();
            if (!await FenceAsync(company, actor, cancellationToken))
            {
                return InventoryCompanyStockValueAnswerV1.Denied();
            }

            if (before != after)
            {
                if (attempt < Attempts)
                {
                    continue;
                }

                return InventoryCompanyStockValueAnswerV1.ConcurrentChange(company, readAt);
            }

            return Value(company, readAt, snapshot);
        }
    }

    private async Task<Snapshot> ReadSnapshotAsync(Guid company, CancellationToken cancellationToken)
    {
        var balances = await dbContext.PhysicalBalances.AsNoTracking()
            .Where(row => row.CompanyId == company && row.OwnerKind == (int)StockPartyKind.Company && row.OwnerId == company)
            .ToListAsync(cancellationToken);
        var poolRows = await dbContext.ExactCostPools.AsNoTracking()
            .Where(row => row.CompanyId == company)
            .ToListAsync(cancellationToken);
        var ledger = await dbContext.AverageCostLedger.AsNoTracking()
            .Where(row => row.CompanyId == company)
            .ToListAsync(cancellationToken);
        var elsewhereLabels = balances
            .Where(row => !OwnHolder(row, company) && Quantity(row) != 0m)
            .Select(row => row.LabelId).Distinct().ToArray();
        var acceptances = elsewhereLabels.Length == 0 ? [] : await (
                from movement in dbContext.Movements.AsNoTracking()
                join line in dbContext.PhysicalMovementLines.AsNoTracking() on movement.Id equals line.MovementId
                where movement.CompanyId == company && line.CompanyId == company
                    && movement.Kind == (int)StockMovementKind.TransferAccept
                    && movement.SourceKind == InventoryTransfer.SourceKind
                    && line.Direction == (int)StockDirection.In && elsewhereLabels.Contains(line.LabelId)
                select new Acceptance(movement.CompanyId, line.CompanyId, movement.SourceId, line.LabelId, line.LocationId,
                    line.CustodianKind, line.CustodianId, movement.OccurredAtUtc, movement.RecordedAtUtc))
            .ToListAsync(cancellationToken);
        var transits = await dbContext.Transfers.AsNoTracking()
            .Where(row => row.CompanyId == company && (row.Status == (int)InventoryTransferStatus.InTransit
                || row.Status == (int)InventoryTransferStatus.PartiallyAccepted))
            .Select(row => new TransferState(row.CompanyId, row.Id))
            .ToListAsync(cancellationToken);
        var stampTransfers = transits.Select(transfer => transfer.Id)
            .Concat(acceptances.Select(acceptance => acceptance.TransferId)).Distinct().ToArray();
        var transferLines = stampTransfers.Length == 0 ? [] : await (
                from movement in dbContext.Movements.AsNoTracking()
                join line in dbContext.PhysicalMovementLines.AsNoTracking() on movement.Id equals line.MovementId
                where movement.CompanyId == company && line.CompanyId == company
                    && movement.SourceKind == InventoryTransfer.SourceKind && stampTransfers.Contains(movement.SourceId)
                select new TransferLine(movement.CompanyId, movement.SourceId, movement.Kind, line))
            .ToListAsync(cancellationToken);
        var dispatchMovements = transferLines.Where(entry => entry.Kind == (int)StockMovementKind.TransferDispatch)
            .Select(entry => entry.Line.MovementId).Distinct().ToArray();
        var stamps = dispatchMovements.Length == 0 ? [] : await dbContext.MovementCostStamps.AsNoTracking()
            .Where(row => row.CompanyId == company && dispatchMovements.Contains(row.MovementId))
            .ToListAsync(cancellationToken);
        return new Snapshot(balances, poolRows, ledger, acceptances, transits, transferLines, stamps);
    }

    private static InventoryCompanyStockValueAnswerV1 Value(Guid company, DateTimeOffset readAt, Snapshot snapshot)
    {
        // B P3-4: every row the read used is the resolved company's (the queries filter it; this is defence in depth).
        if (snapshot.Balances.Any(row => row.CompanyId != company) || snapshot.Pools.Any(row => row.CompanyId != company)
            || snapshot.Ledger.Any(row => row.CompanyId != company) || snapshot.Stamps.Any(row => row.CompanyId != company)
            || snapshot.Acceptances.Any(row => row.MovementCompanyId != company || row.LineCompanyId != company)
            || snapshot.Transits.Any(row => row.CompanyId != company)
            || snapshot.TransferLines.Any(row => row.MovementCompanyId != company || row.Line.CompanyId != company))
        {
            throw new InvalidOperationException("Stok değeri okuması başka şirketin satırını gördü.");
        }

        var currencies = snapshot.Pools.Select(row => row.CurrencyId).Concat(snapshot.Stamps.Select(row => row.CurrencyId))
            .Append(BaseCurrency).Distinct().Order().ToArray();
        // B P3-3: every lookup is keyed once, not scanned per balance row and currency.
        var dispatches = snapshot.TransferLines
            .Where(entry => entry.Kind == (int)StockMovementKind.TransferDispatch
                && entry.Line.OwnerKind == (int)StockPartyKind.Company && entry.Line.OwnerId == company)
            .GroupBy(entry => (entry.TransferId, entry.Line.LabelId))
            .ToDictionary(group => group.Key, group => group.Select(entry => entry.Line).ToArray());
        var restored = snapshot.TransferLines
            .Where(entry => entry.Kind is (int)StockMovementKind.TransferAccept or (int)StockMovementKind.TransferDispatchCancellation
                    or (int)StockMovementKind.TransferTransitLoss
                && entry.Line.Direction == (int)StockDirection.In)
            .GroupBy(entry => (entry.TransferId, entry.Line.LabelId))
            .ToDictionary(group => group.Key, group => group.Sum(entry => LineQuantity(entry.Line)));
        var latestAcceptance = snapshot.Acceptances
            .GroupBy(acceptance => (acceptance.LabelId, acceptance.LocationId, acceptance.CustodianKind, acceptance.CustodianId))
            .ToDictionary(group => group.Key, group => group.OrderByDescending(acceptance => acceptance.OccurredAtUtc)
                .ThenByDescending(acceptance => acceptance.RecordedAtUtc).First().TransferId);
        var transits = snapshot.Transits.Select(transfer => transfer.Id).ToHashSet();
        var stampOf = snapshot.Stamps.ToDictionary(row => (row.MovementId, row.LineNumber, row.CurrencyId));
        var elsewhere = snapshot.Balances.Where(row => !OwnHolder(row, company) && Quantity(row) != 0m)
            .OrderBy(row => row.LocationId).ThenBy(row => row.ProductId).ThenBy(row => row.LabelId).ToArray();
        var onHandGap = OnHand(snapshot.Balances, company, out var stock, out var gapLocation, out var gapProduct);
        var onHand = onHandGap is null ? OnHandResults(stock, snapshot.Pools, snapshot.Ledger, currencies) : null;

        return InventoryCompanyStockValueAnswerV1.Found(company, readAt, currencies.Select(currency =>
            InventoryCompanyStockValuationV1.Of(currency, currency == BaseCurrency,
            [
                onHandGap is not null
                    ? InventoryCompanyStockValueComponentV1.ForUnavailable(InventoryCompanyStockValuePartV1.OnHand, onHandGap,
                        gapLocation, gapProduct, stock.Count)
                    : OnHandComponent(onHand!.Single(result => result.CurrencyId == currency)),
                HeldElsewhere(currency, company, elsewhere, latestAcceptance, dispatches, stampOf),
                InTransit(currency, company, transits, dispatches, restored, stampOf),
            ])));
    }

    private static bool OwnHolder(BalanceStorageRow row, Guid company) =>
        row.CustodianKind == (int)StockPartyKind.Company && row.CustodianId == company;

    private static InventoryCompanyStockValueComponentV1 OnHandComponent(CompanyStockValueResult result) =>
        result.Status == CompanyStockValueStatus.Known
            ? InventoryCompanyStockValueComponentV1.ForValue(InventoryCompanyStockValuePartV1.OnHand, result.Value!.Value,
                result.PositionCount)
            : InventoryCompanyStockValueComponentV1.ForUnavailable(InventoryCompanyStockValuePartV1.OnHand, Code(result),
                result.LocationId, result.ProductId, result.PositionCount);

    private static IReadOnlyList<CompanyStockValueResult> OnHandResults(IReadOnlyList<CompanyStockValueStock> stock,
        IReadOnlyList<ExactCostPoolRow> poolRows, IReadOnlyList<AverageCostLedgerRow> ledger, IReadOnlyList<Guid> currencies)
    {
        var legacy = ledger.ToDictionary(row => (row.LocationId, row.ProductId));
        var onHand = stock.ToDictionary(position => (position.LocationId, position.ProductId));
        return CompanyStockValueCalculator.Calculate(stock, poolRows.Select(row => Pool(row, legacy, onHand)), currencies);
    }

    /// <summary>
    /// Held elsewhere: each own balance a counterparty holds is valued at the unit cost stamped, in this currency, by the
    /// dispatch line of the same label of the transfer whose latest acceptance put the label at that place and holder.
    /// </summary>
    private static InventoryCompanyStockValueComponentV1 HeldElsewhere(Guid currency, Guid company,
        IReadOnlyList<BalanceStorageRow> rows,
        IReadOnlyDictionary<(Guid, Guid, int, Guid), Guid> latestAcceptance,
        IReadOnlyDictionary<(Guid, Guid), MovementLineStorageRow[]> dispatches,
        IReadOnlyDictionary<(Guid, int, Guid), MovementCostStampRow> stamps)
    {
        const InventoryCompanyStockValuePartV1 part = InventoryCompanyStockValuePartV1.HeldElsewhere;
        var total = ExactCostRatio.Of(0m);
        foreach (var row in rows)
        {
            var quantity = Quantity(row);
            var unit = latestAcceptance.TryGetValue((row.LabelId, row.LocationId, row.CustodianKind, row.CustodianId), out var transfer)
                && dispatches.TryGetValue((transfer, row.LabelId), out var lines)
                    ? DispatchUnit(lines, currency, company, stamps, row.QuantityKind, row.ProductId, BindingOf(row))
                    : null;
            if (quantity < 0m || unit is null)
            {
                return InventoryCompanyStockValueComponentV1.ForUnavailable(part,
                    InventoryCompanyStockValueUnavailableCodesV1.HeldElsewhereCostUnknown, row.LocationId, row.ProductId, rows.Count);
            }

            total = total.Add(unit.Multiply(quantity));
        }

        return Exact(part, total, rows.Count);
    }

    /// <summary>
    /// In transit: per (transfer, label), the dispatched own quantity minus what an acceptance, a dispatch cancellation or a
    /// transit loss already restored, at the label's dispatch stamp in this currency.
    /// </summary>
    private static InventoryCompanyStockValueComponentV1 InTransit(Guid currency, Guid company, IReadOnlySet<Guid> transits,
        IReadOnlyDictionary<(Guid, Guid), MovementLineStorageRow[]> dispatches,
        IReadOnlyDictionary<(Guid, Guid), decimal> restored,
        IReadOnlyDictionary<(Guid, int, Guid), MovementCostStampRow> stamps)
    {
        const InventoryCompanyStockValuePartV1 part = InventoryCompanyStockValuePartV1.InTransit;
        var total = ExactCostRatio.Of(0m);
        var pending = 0;
        foreach (var pair in dispatches.Where(pair => transits.Contains(pair.Key.Item1))
                     .OrderBy(pair => pair.Key.Item1).ThenBy(pair => pair.Key.Item2))
        {
            var key = pair.Key;
            var lines = pair.Value;
            var remaining = lines.Sum(LineQuantity) - restored.GetValueOrDefault(key);
            if (remaining <= 0m)
            {
                continue;
            }

            pending++;
            var unit = DispatchUnit(lines, currency, company, stamps, lines[0].QuantityKind, lines[0].ProductId,
                lines[0] is BaseUnitMovementLineRow first ? (first.UnitId, first.UnitProfileId, first.UnitProfileVersion, first.QuantityScale) : null);
            if (unit is null)
            {
                return InventoryCompanyStockValueComponentV1.ForUnavailable(part,
                    InventoryCompanyStockValueUnavailableCodesV1.TransitDispatchCostUnknown, lines[0].LocationId,
                    lines[0].ProductId, pending);
            }

            total = total.Add(unit.Multiply(remaining));
        }

        return Exact(part, total, pending);
    }

    private static (Guid UnitId, Guid ProfileId, long ProfileVersion, int Scale)? BindingOf(BalanceStorageRow row) =>
        row is BaseUnitBalanceRow baseUnit
            ? (baseUnit.UnitId, baseUnit.UnitProfileId, baseUnit.UnitProfileVersion, baseUnit.QuantityScale)
            : null;

    /// <summary>
    /// The one unit cost the dispatch lines of a label stamped in this currency, accepted as strictly as the store's own
    /// transfer costing (<c>TransferDispatchCostAsync</c> / <c>BaseTransferDispatchCostAsync</c>, A P3-3): an Out line of the
    /// company's own goods leaving the company's own custody, of the same product (and, for a base unit, the same unit
    /// binding); a kilogram stamp Known with its exact unit and an amount equal to unit × kilograms; a base-unit stamp with
    /// no kilogram projection, a ledger version, and a base amount equal to unit × base quantity. Lines that disagree, or any
    /// line without such a stamp, give none.
    /// </summary>
    private static ExactCostRatio? DispatchUnit(IReadOnlyList<MovementLineStorageRow> lines, Guid currency, Guid company,
        IReadOnlyDictionary<(Guid, int, Guid), MovementCostStampRow> stamps, int quantityKind, Guid productId,
        (Guid UnitId, Guid ProfileId, long ProfileVersion, int Scale)? binding)
    {
        ExactCostRatio? unit = null;
        if (lines.Count == 0)
        {
            return null;
        }

        foreach (var line in lines)
        {
            if (line.QuantityKind != quantityKind || line.ProductId != productId || line.Direction != (int)StockDirection.Out
                || line.OwnerKind != (int)StockPartyKind.Company || line.OwnerId != company
                || line.CustodianKind != (int)StockPartyKind.Company || line.CustodianId != company
                || !stamps.TryGetValue((line.MovementId, line.LineNumber, currency), out var stamp))
            {
                return null;
            }

            var quantity = LineQuantity(line);
            ExactCostRatio? lineUnit;
            try
            {
                lineUnit = line switch
                {
                    BaseUnitMovementLineRow baseLine when binding is { } expected
                        && (baseLine.UnitId, baseLine.UnitProfileId, baseLine.UnitProfileVersion, baseLine.QuantityScale) == expected
                        && stamp.QuantityKind == 2 && stamp.BaseUnitCost is >= 0m and { } baseUnit
                        && stamp.BaseAmount is >= 0m and { } baseAmount && stamp.BaseLedgerVersion is >= 1
                        && stamp.UnitCostPerKg is null && stamp.Amount is null && stamp.UnitCostRatioJson is null
                        && quantity > 0m && Equals(ExactCostRatio.Of(baseUnit).Multiply(quantity), baseAmount)
                        => ExactCostRatio.Of(baseUnit),
                    MovementLineRow when stamp.QuantityKind == 1 && stamp.Status == (int)InventoryMovementCostStampStatusV1.Known
                        && stamp.UnitCostPerKg is >= 0m && stamp.Amount is >= 0m and { } amount && quantity > 0m
                        => KilogramUnit(stamp, quantity, amount),
                    _ => null,
                };
            }
            catch (Exception exception) when (exception is JsonException or InvalidOperationException or ArgumentException)
            {
                lineUnit = null;
            }

            if (lineUnit is null || lineUnit.Sign < 0 || unit is not null && unit.CompareTo(lineUnit) != 0)
            {
                return null;
            }

            unit = lineUnit;
        }

        return unit;
    }

    private static ExactCostRatio? KilogramUnit(MovementCostStampRow stamp, decimal kilograms, decimal amount)
    {
        var unit = InventoryExactCostRatioV1.Resolve(stamp.UnitCostPerKg, stamp.UnitCostRatioJson is { } ratio
            ? JsonSerializer.Deserialize<InventoryExactCostRatioV1>(ratio, CostJson) : null);
        return Equals(unit.Multiply(kilograms), amount) ? unit : null;
    }

    private static bool Equals(ExactCostRatio exact, decimal recorded) =>
        exact.TryToDecimal(out var value) && value == recorded;

    private static InventoryCompanyStockValueComponentV1 Exact(InventoryCompanyStockValuePartV1 part, ExactCostRatio total,
        int count) =>
        total.TryToDecimal(out var value) && value >= 0m
            ? InventoryCompanyStockValueComponentV1.ForValue(part, value, count)
            : InventoryCompanyStockValueComponentV1.ForUnavailable(part, InventoryCompanyStockValueUnavailableCodesV1.NotExact,
                null, null, count);

    private static decimal LineQuantity(MovementLineStorageRow line) => line switch
    {
        MovementLineRow kilograms => kilograms.QuantityKg,
        BaseUnitMovementLineRow baseUnit => baseUnit.BaseQuantity,
        _ => throw new InvalidOperationException("Tanınmayan hareket satırı türü."),
    };

    private sealed record Acceptance(Guid MovementCompanyId, Guid LineCompanyId, Guid TransferId, Guid LabelId,
        Guid LocationId, int CustodianKind, Guid CustodianId, DateTimeOffset OccurredAtUtc, DateTimeOffset RecordedAtUtc);

    private sealed record TransferState(Guid CompanyId, Guid Id);

    private sealed record TransferLine(Guid MovementCompanyId, Guid TransferId, int Kind, MovementLineStorageRow Line);

    private sealed record Snapshot(
        IReadOnlyList<BalanceStorageRow> Balances,
        IReadOnlyList<ExactCostPoolRow> Pools,
        IReadOnlyList<AverageCostLedgerRow> Ledger,
        IReadOnlyList<Acceptance> Acceptances,
        IReadOnlyList<TransferState> Transits,
        IReadOnlyList<TransferLine> TransferLines,
        IReadOnlyList<MovementCostStampRow> Stamps);

    /// <summary>
    /// The own on-hand positions (holder = the company), or the code that makes the on-hand part Unavailable: a position
    /// mixing unit histories or a negative own total (the first such position in id order is named).
    /// </summary>
    private static string? OnHand(IReadOnlyList<BalanceStorageRow> balances, Guid company,
        out List<CompanyStockValueStock> stock, out Guid? location, out Guid? product)
    {
        stock = [];
        location = null;
        product = null;
        foreach (var group in balances
                     .Where(row => row.CustodianKind == (int)StockPartyKind.Company && row.CustodianId == company)
                     .GroupBy(row => (row.LocationId, row.ProductId)).OrderBy(group => group.Key.LocationId)
                     .ThenBy(group => group.Key.ProductId))
        {
            var keys = group.Where(row => Quantity(row) != 0m).Select(UnitKey).Distinct().ToArray();
            if (keys.Length > 1)
            {
                (location, product) = group.Key;
                return InventoryCompanyStockValueUnavailableCodesV1.MixedUnitHistory;
            }

            var total = group.Sum(Quantity);
            if (total < 0m)
            {
                (location, product) = group.Key;
                return InventoryCompanyStockValueUnavailableCodesV1.NegativeStock;
            }

            if (total > 0m)
            {
                stock.Add(new CompanyStockValueStock(group.Key.LocationId, group.Key.ProductId, keys[0], total));
            }
        }

        return null;
    }

    /// <summary>
    /// A stored pool as the calculator reads it. A base-currency kilogram pool that does not agree with its legacy ledger row
    /// (the company-wide read's <see cref="InventoryAverageCostReadPort.ExactMatches"/>) reads as uncosted stock; a pool row
    /// that cannot be parsed reads the same, never as a figure.
    /// </summary>
    private static CompanyStockValuePool Pool(ExactCostPoolRow row,
        IReadOnlyDictionary<(Guid, Guid), AverageCostLedgerRow> legacy,
        IReadOnlyDictionary<(Guid, Guid), CompanyStockValueStock> onHand)
    {
        var key = row.QuantityKind == 2
            ? BaseUnitKey(row.UnitId, row.UnitProfileId, row.UnitProfileVersion, row.QuantityScale)
            : CompanyStockValueCalculator.KilogramUnitKey;
        if (row.Status == (int)AverageCostStatus.Unreadable && row.UnreadableReason is { } reason
            && Enum.IsDefined((AverageCostUnreadableReason)reason))
        {
            return new CompanyStockValuePool(row.LocationId, row.ProductId, row.CurrencyId, key, AverageCostStatus.Unreadable, null, null,
                (AverageCostUnreadableReason)reason);
        }

        var uncosted = new CompanyStockValuePool(row.LocationId, row.ProductId, row.CurrencyId, key,
            AverageCostStatus.Unreadable, null, null, AverageCostUnreadableReason.LedgerStockMismatch);
        var average = row.QuantityKind == 2 ? row.AverageCostPerBaseUnit : row.AverageCostPerKg;
        if (row.Status != (int)AverageCostStatus.Known || average is null || !TryQuantity(row, out var quantity))
        {
            return uncosted;
        }

        if (row.QuantityKind != 2 && row.CurrencyId == BaseCurrency && onHand.TryGetValue((row.LocationId, row.ProductId), out var position))
        {
            if (!legacy.TryGetValue((row.LocationId, row.ProductId), out var ledgerRow)
                || !InventoryAverageCostReadPort.ExactMatches(row, ledgerRow, position.Quantity))
            {
                return uncosted;
            }
        }

        return new CompanyStockValuePool(row.LocationId, row.ProductId, row.CurrencyId, key, AverageCostStatus.Known, quantity,
            average.Value, null);
    }

    private static bool TryQuantity(ExactCostPoolRow row, out ExactCostRatio? quantity)
    {
        quantity = null;
        try
        {
            quantity = JsonSerializer.Deserialize<InventoryExactCostRatioV1>(row.QuantityRatioJson ?? "null", CostJson)?.Value();
            return quantity is { Sign: >= 0 };
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or ArgumentException)
        {
            return false;
        }
    }

    private static decimal Quantity(BalanceStorageRow row) => row switch
    {
        BalanceRow kilograms => kilograms.QuantityKg,
        BaseUnitBalanceRow baseUnit => baseUnit.BaseQuantity,
        _ => throw new InvalidOperationException("Tanınmayan stok bakiyesi türü."),
    };

    private static string UnitKey(BalanceStorageRow row) => row switch
    {
        BalanceRow => CompanyStockValueCalculator.KilogramUnitKey,
        BaseUnitBalanceRow baseUnit => BaseUnitKey(baseUnit.UnitId, baseUnit.UnitProfileId, baseUnit.UnitProfileVersion,
            baseUnit.QuantityScale),
        _ => throw new InvalidOperationException("Tanınmayan stok bakiyesi türü."),
    };

    private static string BaseUnitKey(Guid? unit, Guid? profile, long? version, int? scale) =>
        string.Create(CultureInfo.InvariantCulture,
            $"base|{unit?.ToString("D") ?? "-"}|{profile?.ToString("D") ?? "-"}|{version?.ToString(CultureInfo.InvariantCulture) ?? "-"}|{scale?.ToString(CultureInfo.InvariantCulture) ?? "-"}");

    private static string Code(CompanyStockValueResult result) => result.Gap switch
    {
        CompanyStockValueGap.PoolUnreadable when result.PoolReason is { } reason => InventoryAverageCostReadPort.CodeOf((int)reason),
        CompanyStockValueGap.UncostedStock => InventoryCompanyStockValueUnavailableCodesV1.UncostedStock,
        CompanyStockValueGap.PoolWithoutStock => InventoryCompanyStockValueUnavailableCodesV1.PoolWithoutStock,
        CompanyStockValueGap.UnitMismatch => InventoryCompanyStockValueUnavailableCodesV1.UnitMismatch,
        CompanyStockValueGap.NotExact => InventoryCompanyStockValueUnavailableCodesV1.NotExact,
        _ => InventoryCompanyStockValueUnavailableCodesV1.UncostedStock,
    };

    private async Task<bool> FenceAsync(Guid company, string actor, CancellationToken cancellationToken)
    {
        if (!Still(company, actor))
        {
            return false;
        }

        var scope = await authority.RevalidatePermissionScopeAsync(ErpPermissions.InventoryAverageCostRead, company,
            cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return scope is { IsGranted: true, IsCompanyWide: true } && Still(company, actor);
    }

    private bool TryContext(out Guid company, out string actor)
    {
        company = companyContext.IsResolved ? companyContext.CompanyId : Guid.Empty;
        actor = currentUser.UserId ?? string.Empty;
        return company != Guid.Empty && currentUser.IsAuthenticated && actor.Length > 0 && currentUser.CanAccessCompany(company);
    }

    private bool Still(Guid company, string actor) =>
        companyContext.IsResolved && companyContext.CompanyId == company && currentUser.IsAuthenticated
        && string.Equals(currentUser.UserId, actor, StringComparison.Ordinal) && currentUser.CanAccessCompany(company);
}
