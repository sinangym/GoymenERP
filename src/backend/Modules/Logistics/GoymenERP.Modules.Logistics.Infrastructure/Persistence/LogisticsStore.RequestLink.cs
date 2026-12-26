using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Logistics.Infrastructure.Persistence;

/// <summary>S29: the shipped total of the company's instruction lines linked to each request (company-filtered, untracked).</summary>
public sealed partial class LogisticsStore
{
    public async Task<IReadOnlyDictionary<Guid, decimal>?> ReadRequestLinkedShippedAsync(IReadOnlyCollection<Guid> requestIds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(requestIds);
        var ids = requestIds.Where(id => id != Guid.Empty).Distinct().ToArray();
        var totals = ids.ToDictionary(id => id, _ => 0m);
        if (ids.Length == 0)
        {
            return totals;
        }

        var linked = await dbContext.Lines.AsNoTracking()
            .Where(line => line.SalesShipmentRequestId != null && ids.Contains(line.SalesShipmentRequestId.Value))
            .GroupBy(line => line.SalesShipmentRequestId!.Value)
            .Select(group => new { RequestId = group.Key, Shipped = group.Sum(line => line.Shipped) })
            .ToListAsync(cancellationToken);
        foreach (var item in linked)
        {
            totals[item.RequestId] = item.Shipped;
        }

        return totals;
    }
}
