using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Logistics.Domain.Loading;
using GoymenERP.Modules.Sales.Application.Contracts;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Logistics.Infrastructure.Persistence;

/// <summary>
/// DEC-SAL-005 ("irsaliyesiz yükleme"): the Logistics-owned answer to the Sales-declared <see cref="ISalesOrderLoadingReadPortV1"/>
/// — per Sales order line (the D4 binding every loading-instruction line carries) and unit, how many active instruction lines
/// Logistics holds for it (a draft or issued instruction; F-020: the lines of a cancelled instruction are no longer bound, so an
/// order line whose only instructions are cancelled is absent — the contract's valid zero), and their instructed, loaded,
/// shipped and delivered totals. It complements the AT-024 <see cref="LogisticsSalesOrderDeliveryReadPort"/> (definite
/// totals only) with the lines that are only instructed or loaded. It reads Logistics's own company-filtered lines only
/// (another company's are invisible, never a 403), untracked, and creates nothing. The totals are the stored share totals
/// (<c>CK_LoadingInstructionLines_Shares</c>: delivered ≤ shipped ≤ loaded ≤ instructed). The same Logistics-owned answer also
/// counts distinct approved, non-cancelled dispatch-note invoice-source candidates bound to the order for DEC-SAL-005's
/// "faturalanmamış irsaliye" category. No authority (LOG-4 D6): the Sales caller measures its own name around the call.
/// </summary>
internal sealed class LogisticsSalesOrderLoadingReadPort(LogisticsDbContext dbContext, ICompanyContext companyContext)
    : ISalesOrderLoadingReadPortV1
{
    public Task<SalesOrderLoadingReadAnswerV1> ReadOrderLoadingAsync(Guid orderId,
        CancellationToken cancellationToken = default) => ReadAsync(orderId, includeDispatchNotes: false, cancellationToken);

    public Task<SalesOrderLoadingReadAnswerV1> ReadOrderCancellationImpactAsync(Guid orderId,
        CancellationToken cancellationToken = default) => ReadAsync(orderId, includeDispatchNotes: true, cancellationToken);

    private async Task<SalesOrderLoadingReadAnswerV1> ReadAsync(Guid orderId, bool includeDispatchNotes,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty)
        {
            // Without a server-resolved company there is no tenant filter to read under: refuse, never read unscoped.
            throw new InvalidOperationException("Yükleme okuması yalnız çözümlenmiş şirket bağlamında yapılır.");
        }

        var companyId = companyContext.CompanyId;
        if (orderId == Guid.Empty)
        {
            return new SalesOrderLoadingReadAnswerV1(companyId, orderId, []);
        }

        // F-020 ("plana yalnız aktif talimat satırları girer"): the lines of a cancelled instruction are left out altogether, so
        // the count and the instructed total move together (Sales refuses an answer whose count and instructed disagree). A
        // cancel is refused once a shipment exists, so a cancelled instruction never carries shipped or delivered quantity.
        var totals = await (
                from line in dbContext.Lines.AsNoTracking()
                join instruction in dbContext.Instructions.AsNoTracking()
                    on new { line.CompanyId, line.InstructionId } equals new { instruction.CompanyId, InstructionId = instruction.Id }
                where line.CompanyId == companyId && line.SourceOrderId == orderId
                    && instruction.Status != (int)LoadingInstructionStatus.Cancelled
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
                Count = group.Count(),
                Instructed = group.Sum(line => line.Instructed),
                // Consumers check loaded ≤ instructed + permitted excess: the tolerated weighing excess is permitted too.
                ApprovedPlanExcess = group.Sum(line => line.ApprovedPlanExcess + line.ToleratedWeighingExcess),
                Loaded = group.Sum(line => line.Loaded),
                Shipped = group.Sum(line => line.Shipped),
                Delivered = group.Sum(line => line.Delivered),
            })
            .ToListAsync(cancellationToken);

        var activeApprovedDispatchNoteCount = includeDispatchNotes
            ? await (
                from note in dbContext.DispatchNotes.AsNoTracking()
                join line in dbContext.DispatchNoteLines.AsNoTracking()
                    on new { note.CompanyId, note.InstructionId, note.DispatchNoteId }
                    equals new { line.CompanyId, line.InstructionId, line.DispatchNoteId }
                where note.CompanyId == companyId
                    && note.Status == (int)DispatchNoteStatus.Approved
                    && !line.Released
                    && line.SourceOrderId == orderId
                select note.DispatchNoteId)
                .Distinct()
                .CountAsync(cancellationToken)
            : 0;

        // S29: a cancelled instruction never carries a shipment (above), so the linked parts are read over every line of the order.
        var links = await LogisticsShipmentRequestLinks.ReadAsync(dbContext, [orderId], cancellationToken);
        return new SalesOrderLoadingReadAnswerV1(companyId, orderId,
            [.. totals.OrderBy(total => total.SourceOrderLineId).ThenBy(total => total.UnitId)
                .Select(total => new SalesOrderLineLoadingV1(total.SourceOrderLineId, total.UnitId, total.Count, total.Instructed,
                    total.Loaded, total.Shipped, total.Delivered, total.ApprovedPlanExcess == 0m ? null : total.ApprovedPlanExcess,
                    LogisticsShipmentRequestLinks.ByRequestOf(links, orderId, total.SourceOrderLineId, total.UnitId)))],
            activeApprovedDispatchNoteCount);
    }
}
