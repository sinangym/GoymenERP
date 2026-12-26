using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Sales.Application.Contracts;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Sales.Infrastructure.Persistence;

/// <summary>AG-006: the document half of the record separation, over the same SQL conditions as the lists; reads only.</summary>
internal sealed class SalesDocumentVisibilityStoreV1(SalesDbContext dbContext) : ISalesDocumentVisibilityStoreV1
{
    public Task<IReadOnlySet<Guid>> VisibleOrdersAsync(IReadOnlyCollection<Guid> orderIds, RecordVisibilityV1 visibility,
        CancellationToken cancellationToken = default) =>
        AmongAsync(dbContext.Drafts.AsNoTracking().VisibleTo(visibility).Select(row => row.Id), orderIds, cancellationToken);

    public async Task<IReadOnlyList<Guid>> ListVisibleOrderIdsAsync(RecordVisibilityV1 visibility, int take,
        CancellationToken cancellationToken = default) =>
        await dbContext.Drafts.AsNoTracking().VisibleTo(visibility).OrderByDescending(row => row.CreatedAtUtc).ThenBy(row => row.Id)
            .Select(row => row.Id).Take(take).ToListAsync(cancellationToken);

    public Task<IReadOnlySet<Guid>> VisibleInvoicesAsync(IReadOnlyCollection<Guid> invoiceIds, RecordVisibilityV1 visibility,
        CancellationToken cancellationToken = default) =>
        AmongAsync(dbContext.Invoices.AsNoTracking().VisibleTo(dbContext, visibility).Select(row => row.Id), invoiceIds, cancellationToken);

    public Task<IReadOnlySet<Guid>> VisibleSubcontractInvoicesAsync(IReadOnlyCollection<Guid> invoiceIds, RecordVisibilityV1 visibility,
        CancellationToken cancellationToken = default) =>
        AmongAsync(dbContext.SubcontractServiceInvoices.AsNoTracking().VisibleTo(dbContext, visibility).Select(row => row.Id), invoiceIds,
            cancellationToken);

    public Task<IReadOnlySet<Guid>> VisibleCustomerReturnsAsync(IReadOnlyCollection<Guid> customerReturnIds, RecordVisibilityV1 visibility,
        CancellationToken cancellationToken = default) =>
        AmongAsync(dbContext.CustomerReturns.AsNoTracking().VisibleTo(dbContext, visibility).Select(row => row.Id), customerReturnIds,
            cancellationToken);

    private static async Task<IReadOnlySet<Guid>> AmongAsync(IQueryable<Guid> visible, IReadOnlyCollection<Guid> asked,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(asked);
        var ids = asked.Where(id => id != Guid.Empty).Distinct().ToArray();
        return ids.Length == 0
            ? new HashSet<Guid>()
            : (await visible.Where(id => ids.Contains(id)).ToListAsync(cancellationToken)).ToHashSet();
    }
}
