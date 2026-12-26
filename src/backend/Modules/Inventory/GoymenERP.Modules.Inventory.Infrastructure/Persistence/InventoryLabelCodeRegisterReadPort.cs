using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Inventory.Application;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>KLN-D41 / URT-D62: reads the company's own labels, untracked, under the company query filter; writes nothing.</summary>
internal sealed class InventoryLabelCodeRegisterReadPort(InventoryDbContext dbContext, ICompanyContext companyContext)
    : IInventoryLabelCodeRegisterReadPortV1
{
    public async Task<IReadOnlySet<string>> RegisteredAsync(
        Guid companyId, IReadOnlyCollection<string> codes, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(codes);
        cancellationToken.ThrowIfCancellationRequested();
        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty || companyId != companyContext.CompanyId)
        {
            throw new InvalidOperationException("Etiket kodu kaydı yalnız çözümlenmiş şirketin kendisi için okunur.");
        }

        var wanted = codes.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (wanted.Length == 0)
        {
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        // The column's own collation decides, as it does for the unique index.
        var held = await dbContext.Labels.AsNoTracking()
            .Where(label => label.CompanyId == companyId && wanted.Contains(label.Code))
            .Select(label => label.Code)
            .ToListAsync(cancellationToken);
        return new HashSet<string>(held, StringComparer.OrdinalIgnoreCase);
    }
}
