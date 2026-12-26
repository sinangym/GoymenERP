using System.Data.Common;

namespace GoymenERP.Modules.Sales.Infrastructure.Persistence;

/// <summary>AG-081: host adapter to the Logistics owner, borrowed from the invoice's commit transaction. It may read but never
/// complete either SQL handle.</summary>
public interface ISalesInvoiceShipmentCommitReadPortV1
{
    Task<bool> AnyCancelledAsync(DbConnection connection, DbTransaction transaction, Guid companyId,
        IReadOnlyCollection<Guid> shipmentIds, CancellationToken cancellationToken = default);
}
