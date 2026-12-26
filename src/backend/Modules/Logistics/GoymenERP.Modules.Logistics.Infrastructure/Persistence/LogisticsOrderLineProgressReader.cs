using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Logistics.Domain.Loading;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Logistics.Infrastructure.Persistence;

/// <summary>
/// AT-025: Logistics's own recorded totals per Sales order line and unit for the sales section of the operations work list —
/// instructed, loaded, shipped and delivered summed over every non-cancelled instruction of the context company (the
/// <see cref="LogisticsSalesOrderDeliveryReadPort"/> shape, for a page of order lines at once). It reads Logistics's own
/// company-filtered lines only (another company's instructions are invisible, never a 403), untracked, and creates nothing.
/// The totals are the stored share totals the store moves in the same save as each appended share, so a replayed command
/// is never counted twice. No authority here: the operations work service measures its own name around the call.
/// </summary>
internal sealed class LogisticsOrderLineProgressReader(LogisticsDbContext dbContext, ICompanyContext companyContext) : ILogisticsOrderLineProgressReader
{
    /// <summary>A page is at most 100 lines (the consumer's cap); more ids is a caller error, not a bigger query.</summary>
    public const int MaximumLineIds = 100;

    public async Task<IReadOnlyList<LogisticsOrderLineProgress>> ReadAsync(IReadOnlyCollection<Guid> orderLineIds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(orderLineIds);
        cancellationToken.ThrowIfCancellationRequested();
        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty)
        {
            // Without a server-resolved company there is no tenant filter to read under: refuse, never read unscoped.
            throw new InvalidOperationException("Operasyon ilerlemesi yalnız çözümlenmiş şirket bağlamında okunur.");
        }

        var ids = orderLineIds.Where(id => id != Guid.Empty).Distinct().ToArray();
        if (ids.Length > MaximumLineIds)
        {
            throw new ArgumentOutOfRangeException(nameof(orderLineIds), $"En çok {MaximumLineIds} sipariş satırı okunur.");
        }

        if (ids.Length == 0)
        {
            return [];
        }

        // F-020: the lines of a cancelled instruction no longer hold instructed or loaded quantity (the Sales loading read and the
        // aggregate limits leave them out the same way); a cancel is refused once a shipment exists.
        var totals = await (
                from line in dbContext.Lines.AsNoTracking()
                join instruction in dbContext.Instructions.AsNoTracking()
                    on new { line.CompanyId, line.InstructionId } equals new { instruction.CompanyId, InstructionId = instruction.Id }
                where ids.Contains(line.SourceOrderLineId) && instruction.Status != (int)LoadingInstructionStatus.Cancelled
                // SAT-D539: a closed remainder counts only what was shipped.
                select new
                {
                    line.SourceOrderLineId, line.UnitId, line.Shipped, line.Delivered, line.ApprovedPlanExcess, line.ToleratedWeighingExcess,
                    Instructed = instruction.ClosedAtUtc == null ? line.Instructed : line.Shipped,
                    Loaded = instruction.ClosedAtUtc == null ? line.Loaded : line.Shipped,
                })
            .GroupBy(line => new { line.SourceOrderLineId, line.UnitId })
            .Select(group => new
            {
                group.Key.SourceOrderLineId,
                group.Key.UnitId,
                Instructed = group.Sum(line => line.Instructed),
                Loaded = group.Sum(line => line.Loaded),
                Shipped = group.Sum(line => line.Shipped),
                Delivered = group.Sum(line => line.Delivered),
                // Consumers check loaded ≤ instructed + permitted excess: the tolerated weighing excess is permitted too.
                ApprovedPlanExcess = group.Sum(line => line.ApprovedPlanExcess + line.ToleratedWeighingExcess),
                Tolerated = group.Sum(line => line.ToleratedWeighingExcess),
            })
            .ToListAsync(cancellationToken);

        return [.. totals.OrderBy(total => total.SourceOrderLineId).ThenBy(total => total.UnitId)
            .Select(total => new LogisticsOrderLineProgress(total.SourceOrderLineId, total.UnitId, total.Instructed, total.Loaded,
                total.Shipped, total.Delivered, total.ApprovedPlanExcess == 0m ? null : total.ApprovedPlanExcess,
                total.Tolerated == 0m ? null : total.Tolerated))];
    }
}
