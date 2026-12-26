using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Modules.Sales.Application;

/// <summary>
/// AG-006: the one answer of the services to "does this actor see this document". "All" asks nothing; an own-only actor without a
/// composed <see cref="ISalesDocumentVisibilityStoreV1"/> is 503, never an opened document.
/// </summary>
internal static class SalesDocumentVisibilityV1
{
    public static async Task<IReadOnlySet<Guid>> AmongAsync(ISalesDocumentVisibilityStoreV1? store, RecordVisibilityV1 visibility,
        IReadOnlyCollection<Guid> ids,
        Func<ISalesDocumentVisibilityStoreV1, IReadOnlyCollection<Guid>, Task<IReadOnlySet<Guid>>> read)
    {
        ArgumentNullException.ThrowIfNull(visibility);
        ArgumentNullException.ThrowIfNull(ids);
        return visibility.Kind switch
        {
            RecordVisibilityKindV1.All => ids.ToHashSet(),
            RecordVisibilityKindV1.Own when ids.Count > 0 =>
                await read(store ?? throw new SalesDraftServiceException(503, "service_unavailable"), ids),
            _ => new HashSet<Guid>(),
        };
    }
}
