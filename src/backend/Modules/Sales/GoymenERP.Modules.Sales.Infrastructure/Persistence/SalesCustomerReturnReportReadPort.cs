using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Sales.Application;
using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Modules.Sales.Infrastructure.Persistence;

/// <summary>
/// KLN-D126: the Sales-owned implementation of <see cref="ISalesCustomerReturnReportReadPortV1"/> over the company-filtered store.
/// Each row is the company-wide list's own summary (<see cref="SalesCustomerReturnService.Summary"/>); a stored return of another
/// company is never answered.
/// </summary>
public sealed class SalesCustomerReturnReportReadPort(SalesStore store, ICompanyContext companyContext) : ISalesCustomerReturnReportReadPortV1
{
    public async Task<SalesCustomerReturnReportPageV1> ListByCustomerDocumentDateAsync(DateOnly from, DateOnly to, int page, int pageSize,
        CancellationToken cancellationToken = default)
    {
        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty)
            throw new InvalidOperationException("Sales customer return report read requires the resolved company.");
        var companyId = companyContext.CompanyId;
        var (items, hasMore) = await store.ListCustomerReturnsByDocumentDateAsync(from, to, page, pageSize, cancellationToken);
        if (items.Any(item => item.CompanyId != companyId))
            throw new InvalidOperationException("Sales customer return report read answered another company.");
        return new SalesCustomerReturnReportPageV1(companyId, [.. items.Select(SalesCustomerReturnService.Summary)], hasMore);
    }
}
