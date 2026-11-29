using System.Globalization;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain;
using GoymenERP.Modules.Inventory.Domain.Balances;
using GoymenERP.Modules.Inventory.Domain.Labels;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Modules.Inventory.Infrastructure;

internal sealed record InventoryLabelPhysicalRecordV2(long Version, MaterialLabel Label, IReadOnlyList<StockBalance> Balances);
internal interface IInventoryLabelPhysicalReaderV2
{
    Task<IReadOnlyList<InventoryLabelBaseUnitCostV2>?> ReadBaseUnitCostsAsync(InventoryLabelPhysicalRecordV2 record,
        CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<InventoryLabelBaseUnitCostV2>?>(null);
    Task<IReadOnlyList<InventoryLabelBaseUnitInvoiceShareV2>?> ReadBaseUnitInvoiceSharesAsync(InventoryLabelPhysicalRecordV2 record,
        CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<InventoryLabelBaseUnitInvoiceShareV2>?>(null);
    Task<InventoryLabelPhysicalRecordV2?> ReadPhysicalAsync(Guid companyId, Guid labelId, CancellationToken cancellationToken);
}

internal sealed partial class InventoryLabelDetailService
{
    public async Task<InventoryLabelPhysicalViewV2> GetPhysicalAsync(Guid labelId, CancellationToken cancellationToken = default)
    {
        var scope = await RequireAsync(null, cancellationToken);
        if (labelId == Guid.Empty) throw Error(404, InventoryLabelDetailCodesV1.NotFound);
        var source = physicalReader ?? throw Error(503, InventoryLabelDetailCodesV1.Unavailable);
        var record = await FencedAsync(() => source.ReadPhysicalAsync(scope.CompanyId, labelId, cancellationToken), scope, cancellationToken);
        if (record is null) throw Error(404, InventoryLabelDetailCodesV1.NotFound);
        var view = PhysicalView(record, scope.CompanyId, labelId);
        InventoryLabelGenealogyV1? genealogy = null;
        if (record.Label.BaseUnitBinding is not null)
        {
            var genealogySource = genealogyReader ?? throw Error(503, InventoryLabelDetailCodesV1.Unavailable);
            genealogy = await FencedAsync(() => genealogySource.ReadAsync(labelId, cancellationToken: cancellationToken), scope, cancellationToken);
            if (genealogy is null || !ValidGenealogy(genealogy, record.Label)) throw Error(503, InventoryLabelDetailCodesV1.Unavailable);
        }
        IReadOnlyList<InventoryLabelBaseUnitCostV2>? costs = null;
        IReadOnlyList<InventoryLabelBaseUnitInvoiceShareV2>? shares = null;
        var mayReadCosts = record.Label.BaseUnitBinding is not null && await RequireCostAsync(scope, false, cancellationToken);
        if (mayReadCosts)
        {
            costs = await FencedAsync(() => source.ReadBaseUnitCostsAsync(record, cancellationToken), scope, cancellationToken);
            await RequireCostAsync(scope, true, cancellationToken);
            var currentCosts = await FencedAsync(() => source.ReadBaseUnitCostsAsync(record, cancellationToken), scope, cancellationToken);
            await RequireCostAsync(scope, true, cancellationToken);
            if ((costs is null) != (currentCosts is null) || costs is not null && !costs.SequenceEqual(currentCosts!))
                throw Error(409, InventoryLabelDetailCodesV1.ReadConflict);
            if (costs is not null && !ValidBaseCosts(record, costs)) throw Error(503, InventoryLabelDetailCodesV1.Unavailable);
            shares = await FencedAsync(() => source.ReadBaseUnitInvoiceSharesAsync(record, cancellationToken), scope, cancellationToken);
            await RequireCostAsync(scope, true, cancellationToken);
            var confirmedShares = await FencedAsync(() => source.ReadBaseUnitInvoiceSharesAsync(record, cancellationToken), scope, cancellationToken);
            await RequireCostAsync(scope, true, cancellationToken);
            if ((shares is null) != (confirmedShares is null) || shares is not null && !shares.SequenceEqual(confirmedShares!))
                throw Error(409, InventoryLabelDetailCodesV1.ReadConflict);
        }
        var confirmed = await FencedAsync(() => source.ReadPhysicalAsync(scope.CompanyId, labelId, cancellationToken), scope, cancellationToken);
        if (confirmed is null || confirmed.Version != record.Version || confirmed.Label.Id != record.Label.Id
            || confirmed.Label.BaseUnitBinding != record.Label.BaseUnitBinding || !confirmed.Balances.SequenceEqual(record.Balances))
            throw Error(409, InventoryLabelDetailCodesV1.ReadConflict);
        if (genealogy is not null)
        {
            var confirmedGenealogy = await FencedAsync(() => genealogyReader!.ReadAsync(labelId, cancellationToken: cancellationToken), scope, cancellationToken);
            if (confirmedGenealogy is null || !SameGenealogy(genealogy, confirmedGenealogy)) throw Error(409, InventoryLabelDetailCodesV1.ReadConflict);
        }
        if (mayReadCosts) await RequireCostAsync(scope, true, cancellationToken);
        return record.Label.BaseUnitBinding is null ? view : view with
        { CostStatus = !mayReadCosts ? "Hidden" : costs is null ? "Unavailable" : "Known", BaseUnitCosts = costs, BaseUnitInvoiceShares = shares is { Count: > 0 } ? shares : null, BaseUnitGenealogy = genealogy };
    }

    private async Task<bool> RequireCostAsync(Scope scope, bool required, CancellationToken token)
    {
        await RequireAsync(scope, token); RequireIdentity(scope);
        GoymenERP.BuildingBlocks.Security.PermissionScope grant;
        try { grant = await authority.RevalidatePermissionScopeAsync(GoymenERP.BuildingBlocks.Security.ErpPermissions.InventoryAverageCostRead, scope.CompanyId, token); }
        catch (OperationCanceledException) { throw; }
        catch (Exception exception) { RequireIdentity(scope); throw Error(503, InventoryLabelDetailCodesV1.Unavailable, exception); }
        token.ThrowIfCancellationRequested(); RequireIdentity(scope);
        if (grant.IsGranted && grant.IsCompanyWide) return true;
        if (required) throw Error(403, InventoryLabelDetailCodesV1.Forbidden);
        return false;
    }
    private static bool ValidBaseCosts(InventoryLabelPhysicalRecordV2 record, IReadOnlyList<InventoryLabelBaseUnitCostV2> costs)
    {
        var binding = record.Label.BaseUnitBinding!;
        var locations = record.Balances.Where(x => x.Position.Owner.Kind == StockPartyKind.Company && x.Position.Owner.Id == record.Label.CompanyId
            && x.Position.Custodian.Kind == StockPartyKind.Company && x.Position.Custodian.Id == record.Label.CompanyId)
            .Select(x => x.Position.LocationId).Distinct().Order().ToArray();
        return costs.Count > 0 && costs.Select(x => x.LocationId).Order().SequenceEqual(locations)
            && costs.All(x => x.CurrencyId == SettingsCurrencyIdentitiesV1.TurkishLira && x.UnitId == binding.UnitId && x.UnitProfileId == binding.ProfileId
                && x.UnitProfileVersion == binding.ProfileVersion.ToString(CultureInfo.InvariantCulture) && x.QuantityScale == binding.Scale
                && long.TryParse(x.PoolVersion, NumberStyles.None, CultureInfo.InvariantCulture, out var version) && version > 0
                && x.PoolVersion == version.ToString(CultureInfo.InvariantCulture)
                && decimal.TryParse(x.PoolQuantity, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var quantity) && quantity > 0
                && decimal.TryParse(x.AverageCostPerBaseUnit, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var average) && average > 0);
    }

    internal static InventoryLabelPhysicalViewV2 PhysicalView(InventoryLabelPhysicalRecordV2 record, Guid companyId, Guid labelId)
    {
        var label = record.Label; var binding = label.BaseUnitBinding;
        if (record.Version <= 0 || companyId == Guid.Empty || label.CompanyId != companyId || label.Id != labelId
            || record.Balances.Any(balance => balance.Position.CompanyId != companyId || balance.Position.LabelId != labelId
                || balance.Position.ProductId != label.ProductId || balance.PhysicalQuantity.Binding != binding))
            throw Error(503, InventoryLabelDetailCodesV1.Unavailable);
        try
        {
            var ledger = StockLedger.FromStoredBalances(record.Balances); var balances = ledger.Balances;
            var physical = balances.Sum(balance => balance.PhysicalQuantity.Value);
            var free = balances.Where(balance => balance.Position.Block == BlockState.Free).Sum(balance => balance.PhysicalQuantity.Value);
            var blocked = balances.Where(balance => balance.Position.Block == BlockState.Blocked).Sum(balance => balance.PhysicalQuantity.Value);
            return new InventoryLabelPhysicalViewV2(companyId, labelId, record.Version.ToString(CultureInfo.InvariantCulture),
                label.Code, label.ProductId, label.ProductVersion, label.LotId, binding is null ? "Kilogram" : "BaseUnit",
                binding?.UnitId ?? SettingsUnitIdentitiesV1.Kilogram, binding?.ProfileId, binding?.ProfileVersion, binding?.Scale,
                Text(physical), Text(free), Text(blocked), binding is null ? Text(physical) : null, "NotProjected",
                balances.Select(balance => new InventoryLabelPhysicalBalanceV2(balance.Position.Owner.Kind.ToString(),
                    balance.Position.Owner.Id, balance.Position.Custodian.Kind.ToString(), balance.Position.Custodian.Id,
                    balance.Position.LocationId, balance.Position.Block.ToString(), Text(balance.PhysicalQuantity.Value),
                    binding is null ? Text(balance.PhysicalQuantity.Value) : null, balance.Pieces?.Value)).ToArray());
        }
        catch (Exception exception) when (exception is InventoryRuleException or ArgumentException or InvalidOperationException or OverflowException)
        { throw Error(503, InventoryLabelDetailCodesV1.Unavailable, exception); }
    }
    private static string Text(decimal quantity) => quantity.ToString("0.############################", CultureInfo.InvariantCulture);
}
