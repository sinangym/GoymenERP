using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Api.LogisticsRuntime;

/// <summary>
/// KT-16: Sales' answer whether returned goods were credited, field by field; nothing is converted or guessed. Null, more questions
/// than Sales answers at once, or a failed read: the entry stays on the list as unknown, never as credited.
/// </summary>
internal sealed class LogisticsSalesReturnCreditHost(ISalesCustomerReturnCreditReadPortV1 credits) : ILogisticsSalesReturnCreditReadPortV1
{
    public async Task<IReadOnlyDictionary<LogisticsSalesReturnCreditKeyV1, LogisticsSalesReturnCreditV1>?> ReadAsync(Guid companyId,
        IReadOnlyCollection<LogisticsSalesReturnCreditQueryV1> queries, CancellationToken cancellationToken = default)
    {
        try
        {
            var answer = await credits.ReadAsync(companyId, [.. queries.Select(query =>
                new SalesReturnCreditQueryV1(query.ShipmentId, query.ProductId, query.UnitId, query.AcceptedQuantity))], cancellationToken);
            return answer?.ToDictionary(item => new LogisticsSalesReturnCreditKeyV1(item.Key.ShipmentId, item.Key.ProductId, item.Key.UnitId),
                item => new LogisticsSalesReturnCreditV1(item.Value.Status, item.Value.Credited));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return null;
        }
    }
}
