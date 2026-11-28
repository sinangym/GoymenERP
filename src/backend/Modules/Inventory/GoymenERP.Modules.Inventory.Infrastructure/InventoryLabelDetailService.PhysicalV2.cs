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
        var confirmed = await FencedAsync(() => source.ReadPhysicalAsync(scope.CompanyId, labelId, cancellationToken), scope, cancellationToken);
        if (confirmed is null || confirmed.Version != record.Version || confirmed.Label.Id != record.Label.Id
            || confirmed.Label.BaseUnitBinding != record.Label.BaseUnitBinding || !confirmed.Balances.SequenceEqual(record.Balances))
            throw Error(409, InventoryLabelDetailCodesV1.ReadConflict);
        return PhysicalView(record, scope.CompanyId, labelId);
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
