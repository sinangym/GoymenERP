using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Manufacturing.Infrastructure.Persistence;

public sealed partial class ManufacturingStore
{
    /// <summary>The product of the sales order line the order's plan supplies (SAT-D219). Null: no such order here, or its plan has no link.</summary>
    public async Task<Guid?> ReadSalesOrderProductAsync(Guid orderId, CancellationToken cancellationToken = default)
    {
        var companyId = RequireResolvedCompany();
        return await (from order in dbContext.Orders.AsNoTracking()
            join plan in dbContext.Plans.AsNoTracking() on new { order.CompanyId, Id = order.PlanId } equals new { plan.CompanyId, plan.Id }
            where order.CompanyId == companyId && order.Id == orderId
            select plan.SalesProductId).SingleOrDefaultAsync(cancellationToken);
    }
}
