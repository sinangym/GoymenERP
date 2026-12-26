using GoymenERP.Modules.Sales.Domain.Drafts;

namespace GoymenERP.Modules.Sales.Application.Contracts;

/// <summary>
/// SAT-D216: who shipped an order line, as the delivery owner names them — the one rule both over-delivery paths read.
/// </summary>
public static class SalesOrderShippersV1
{
    /// <summary>
    /// The distinct trimmed actors of every entry of the line with a shipped total (empty when nothing is shipped), or null when
    /// any such entry names none, names a blank actor or one longer than an actor id can be — fail-closed, never "nobody".
    /// </summary>
    public static IReadOnlyCollection<string>? Of(SalesOrderDeliveryReadAnswerV1 answer, Guid lineId)
    {
        ArgumentNullException.ThrowIfNull(answer);
        var shippers = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in answer.Lines.Where(entry => entry.OrderLineId == lineId && entry.ShippedQuantity > 0m))
        {
            if (entry.ShippedBy is not { Count: > 0 } named
                || named.Any(shipper => string.IsNullOrWhiteSpace(shipper) || shipper.Trim().Length > SalesOrderDraft.MaximumActorLength))
            {
                return null;
            }

            shippers.UnionWith(named.Select(shipper => shipper.Trim()));
        }

        return shippers;
    }
}
