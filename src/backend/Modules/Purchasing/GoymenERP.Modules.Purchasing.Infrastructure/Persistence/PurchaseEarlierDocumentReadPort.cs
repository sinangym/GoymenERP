using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

/// <summary>
/// ALS-D99 (3): answers <see cref="IPurchaseEarlierDocumentReadPortV1"/> over Purchasing's own company-filtered rows; untracked.
/// It only lets the invoice file be recorded. Which quantity may be billed is decided later, by the match.
/// </summary>
internal sealed class PurchaseEarlierDocumentReadPort(PurchasingDbContext dbContext, ICompanyContext companyContext)
    : IPurchaseEarlierDocumentReadPortV1
{
    public async Task<bool> ExistsAsync(Guid companyId, Guid supplierPartyId, Guid companyAccountId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty || companyContext.CompanyId != companyId)
        {
            throw new InvalidOperationException("Önceki alış belgesi yalnız çözümlenmiş şirket bağlamında okunur.");
        }

        if (supplierPartyId == Guid.Empty || companyAccountId == Guid.Empty)
        {
            return false;
        }

        const int approved = (int)PurchaseOrderStatus.Approved;
        if (await (from order in dbContext.Orders.AsNoTracking()
            join line in dbContext.OrderLines.AsNoTracking() on new { order.CompanyId, OrderId = order.Id } equals new { line.CompanyId, line.OrderId }
            where order.SupplierPartyId == supplierPartyId && order.CompanyAccountId == companyAccountId
                && (line.Accepted > 0m || (order.Status == approved && line.Ordered + line.AcceptedExcess - line.Technical - line.Accepted
                    - line.Cancelled - line.Closed - line.DefinitiveReturned > 0m))
            select line.LineId).AnyAsync(cancellationToken))
        {
            return true;
        }

        if (await dbContext.ServiceAcceptances.AsNoTracking()
            .AnyAsync(row => row.SupplierPartyId == supplierPartyId && row.CompanyAccountId == companyAccountId, cancellationToken))
        {
            return true;
        }

        // An unordered acceptance keeps its supplier only in its immutable record; the text narrows, the restored record decides.
        var account = companyAccountId.ToString("D");
        var candidates = await dbContext.UnorderedAcceptances.AsNoTracking().Where(row => row.RecordJson.Contains(account))
            .ToListAsync(cancellationToken);
        return candidates.Select(PurchaseUnorderedAcceptanceStoreV1.Restore).Any(record => record.Source.CompanyId == companyId
            && record.Source.SupplierPartyId == supplierPartyId && record.Source.CompanyAccountId == companyAccountId);
    }
}
