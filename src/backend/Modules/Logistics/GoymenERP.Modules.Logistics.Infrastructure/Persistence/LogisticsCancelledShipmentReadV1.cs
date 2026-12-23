using System.Data.Common;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Logistics.Domain.Loading;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Logistics.Infrastructure.Persistence;

/// <summary>AG-081: "was one of these shipments cancelled?" in the caller's transaction.</summary>
public static class LogisticsCancelledShipmentReadV1
{
    public static async Task<bool> AnyAsync(DbConnection connection, DbTransaction transaction, Guid companyId,
        IReadOnlyCollection<Guid> shipmentIds, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentNullException.ThrowIfNull(shipmentIds);
        var company = new CompanyContext();
        company.Set(companyId);
        await using var db = new LogisticsDbContext(new DbContextOptionsBuilder<LogisticsDbContext>()
            .UseSqlServer(connection, contextOwnsConnection: false).Options, company);
        await db.Database.UseTransactionAsync(transaction, cancellationToken);
        var ids = shipmentIds.ToArray();
        return await db.Shares.AsNoTracking()
            .AnyAsync(share => ids.Contains(share.ShareId) && share.Kind == (int)LoadingShareKind.ShipmentCancelled, cancellationToken);
    }
}
