using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain.CustomerReturns;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Sales.Infrastructure.Persistence;

/// <summary>
/// KLN-D126 (report centre, read-only): the company's customer returns whose customer document date is in a period, every state,
/// ordered by customer document date, customer document number and id, one page by offset. One untracked read through the
/// company-filtered context (and the company again, explicitly), rebuilt through the domain like every read; it writes nothing.
/// </summary>
public sealed partial class SalesStore
{
    public async Task<(IReadOnlyList<SalesCustomerReturn> Items, bool HasMore)> ListCustomerReturnsByDocumentDateAsync(DateOnly from,
        DateOnly to, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        var companyId = RequireResolvedCompany();
        if (to < from)
        {
            throw new ArgumentOutOfRangeException(nameof(to));
        }

        if (page is < 1 or > ISalesCustomerReturnReportReadPortV1.MaximumPage)
        {
            throw new ArgumentOutOfRangeException(nameof(page));
        }

        if (pageSize is < 1 or > ISalesCustomerReturnReportReadPortV1.MaximumPageSize)
        {
            throw new ArgumentOutOfRangeException(nameof(pageSize));
        }

        var rows = await dbContext.CustomerReturns.AsNoTracking()
            .Where(row => row.CompanyId == companyId && row.CustomerDocumentDate >= from && row.CustomerDocumentDate <= to)
            .OrderBy(row => row.CustomerDocumentDate).ThenBy(row => row.CustomerDocumentNo).ThenBy(row => row.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize + 1)
            .ToListAsync(cancellationToken);
        var hasMore = rows.Count > pageSize;
        return ([.. rows.Take(pageSize).Select(SalesCustomerReturnRows.Restore)], hasMore);
    }
}
