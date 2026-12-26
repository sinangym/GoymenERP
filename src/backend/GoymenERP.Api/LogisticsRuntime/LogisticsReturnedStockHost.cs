using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Logistics.Domain.Returns;

namespace GoymenERP.Api.LogisticsRuntime;

/// <summary>KT-16: Inventory's decision about returned goods, in the unit the return was shipped in.</summary>
internal sealed class LogisticsReturnedStockHost(IInventoryCustomerReturnStockReadPortV1 stocks) : ILogisticsReturnedStockReadPortV1
{
    public async Task<IReadOnlyDictionary<Guid, LogisticsReturnedStockV1>?> ReadAsync(Guid companyId,
        IReadOnlyCollection<CustomerReturn> returns, CancellationToken cancellationToken = default)
    {
        try
        {
            var found = new Dictionary<Guid, LogisticsReturnedStockV1>();
            foreach (var item in returns)
            {
                if (await stocks.GetAsync(companyId, item.Id, cancellationToken) is { } stock)
                {
                    found[item.Id] = new(ReturnedStockUnits.InUnitOf(item, stock.AcceptedKg, stock.AcceptedPieces),
                        ReturnedStockUnits.InUnitOf(item, stock.WaitingKg, stock.WaitingPieces),
                        ReturnedStockUnits.InUnitOf(item, stock.RemainingRejectedKg, stock.RemainingRejectedPieces));
                }
            }

            return found;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return null;
        }
    }
}
