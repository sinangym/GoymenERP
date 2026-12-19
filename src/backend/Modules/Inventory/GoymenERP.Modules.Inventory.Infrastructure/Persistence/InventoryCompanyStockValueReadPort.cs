using System.Globalization;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Costing;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Inventory.Domain.Transfers;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>
/// İP-08 / M1b: the Inventory-owned current stock value read (contract V1). It gathers, for the resolved company only and
/// untracked, the company's own on-hand positions (owner and holder = the company, KLN-D84), the owner cost pools it already
/// keeps per cost currency and, for the company base currency of kilogram stock, the legacy moving-average ledger row the
/// pool must agree with (the company-wide read's rule). The arithmetic is <see cref="CompanyStockValueCalculator"/>; this
/// class only gathers input and maps the result. Goods the company owns but a counterparty holds, and goods in transit, are
/// in no priced on-hand position, so their presence makes every valuation Unavailable (never a silently smaller total).
/// It measures <see cref="ErpPermissions.InventoryAverageCostRead"/> (company-wide) for the server's actor before and after
/// reading, writes nothing and creates no audit or attempt (a read).
/// </summary>
internal sealed class InventoryCompanyStockValueReadPort(
    InventoryDbContext dbContext,
    ICompanyContext companyContext,
    ICurrentUser currentUser,
    IErpAuthorityRevalidationService authority,
    TimeProvider timeProvider) : IInventoryCompanyStockValueReadPortV1
{
    private static readonly JsonSerializerOptions CostJson = new(JsonSerializerDefaults.Web);
    private static readonly Guid BaseCurrency = SettingsCurrencyIdentitiesV1.TurkishLira;

    public async Task<InventoryCompanyStockValueAnswerV1> ReadCurrentAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!TryContext(out var company, out var actor) || !await FenceAsync(company, actor, cancellationToken))
        {
            return InventoryCompanyStockValueAnswerV1.Denied();
        }

        var balances = await dbContext.PhysicalBalances.AsNoTracking()
            .Where(row => row.CompanyId == company && row.OwnerKind == (int)StockPartyKind.Company && row.OwnerId == company)
            .ToListAsync(cancellationToken);
        var inTransit = await dbContext.Transfers.AsNoTracking()
            .AnyAsync(row => row.CompanyId == company && (row.Status == (int)InventoryTransferStatus.InTransit
                || row.Status == (int)InventoryTransferStatus.PartiallyAccepted), cancellationToken);
        var poolRows = await dbContext.ExactCostPools.AsNoTracking()
            .Where(row => row.CompanyId == company)
            .ToListAsync(cancellationToken);
        var ledger = await dbContext.AverageCostLedger.AsNoTracking()
            .Where(row => row.CompanyId == company)
            .ToListAsync(cancellationToken);
        var readAt = timeProvider.GetUtcNow().ToUniversalTime();

        if (!await FenceAsync(company, actor, cancellationToken))
        {
            return InventoryCompanyStockValueAnswerV1.Denied();
        }

        if (balances.Any(row => row.CompanyId != company) || poolRows.Any(row => row.CompanyId != company)
            || ledger.Any(row => row.CompanyId != company))
        {
            throw new InvalidOperationException("Stok değeri okuması başka şirketin satırını gördü.");
        }

        var currencies = poolRows.Select(row => row.CurrencyId).Append(BaseCurrency).Distinct().Order().ToArray();
        var global = GlobalGap(balances, company, inTransit, out var stock, out var gapLocation, out var gapProduct);
        if (global is not null)
        {
            return InventoryCompanyStockValueAnswerV1.Found(company, readAt, currencies.Select(currency =>
                InventoryCompanyStockValuationV1.ForUnavailable(currency, currency == BaseCurrency, global, gapLocation,
                    gapProduct, stock.Count)));
        }

        var legacy = ledger.ToDictionary(row => (row.LocationId, row.ProductId));
        var onHand = stock.ToDictionary(position => (position.LocationId, position.ProductId));
        var pools = poolRows.Select(row => Pool(row, legacy, onHand)).ToArray();
        var results = CompanyStockValueCalculator.Calculate(stock, pools, currencies);
        return InventoryCompanyStockValueAnswerV1.Found(company, readAt, results.Select(result =>
            result.Status == CompanyStockValueStatus.Known
                ? InventoryCompanyStockValuationV1.ForValue(result.CurrencyId, result.CurrencyId == BaseCurrency,
                    result.Value!.Value, result.PositionCount)
                : InventoryCompanyStockValuationV1.ForUnavailable(result.CurrencyId, result.CurrencyId == BaseCurrency,
                    Code(result), result.LocationId, result.ProductId, result.PositionCount)));
    }

    /// <summary>
    /// The own on-hand positions, or the code that makes every valuation Unavailable: goods owned but held elsewhere, goods in
    /// transit, a position mixing unit histories or a negative own total (the first such position in id order is named).
    /// </summary>
    private static string? GlobalGap(IReadOnlyList<BalanceStorageRow> balances, Guid company, bool inTransit,
        out List<CompanyStockValueStock> stock, out Guid? location, out Guid? product)
    {
        stock = [];
        location = null;
        product = null;
        var heldElsewhere = balances
            .Where(row => !(row.CustodianKind == (int)StockPartyKind.Company && row.CustodianId == company) && Quantity(row) != 0m)
            .OrderBy(row => row.LocationId).ThenBy(row => row.ProductId).FirstOrDefault();
        if (heldElsewhere is not null)
        {
            (location, product) = (heldElsewhere.LocationId, heldElsewhere.ProductId);
            return InventoryCompanyStockValueUnavailableCodesV1.OwnedStockHeldElsewhere;
        }

        foreach (var group in balances.GroupBy(row => (row.LocationId, row.ProductId)).OrderBy(group => group.Key.LocationId)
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

        return inTransit ? InventoryCompanyStockValueUnavailableCodesV1.StockInTransit : null;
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
            return new(row.LocationId, row.ProductId, row.CurrencyId, key, AverageCostStatus.Unreadable, null, null,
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

        return new(row.LocationId, row.ProductId, row.CurrencyId, key, AverageCostStatus.Known, quantity, average.Value, null);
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
