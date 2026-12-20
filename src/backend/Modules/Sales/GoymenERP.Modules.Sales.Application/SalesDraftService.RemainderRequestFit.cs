using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain.Drafts;

namespace GoymenERP.Modules.Sales.Application;

/// <summary>
/// C5 (19 Dec 2026) and S16 = b (20 Dec 2026) applied to the remainder change — ORCHESTRATION'S IMPLEMENTATION READING, NOT A
/// SINAN DECISION (20 Dec 2026): a line never goes below what is requested on it nor below the product determined for it (its
/// bound bağlantı share). The remainder request and its approval measure the new quantity (revised quantity, or the loaded total
/// when the remainder is cancelled) against the line's recorded shipment requests and determination, exactly like the revision
/// approval's C5 re-check: a conflict refuses (409 <c>sales_revision_conflicts_requests</c>, not recorded; the requests or the
/// share are lowered first). The requested TOTAL is compared, which on a partly shipped line is the same as "open requests ≤
/// new quantity − shipped". OFF until composed (<see cref="WithRevisionRequestFit"/>), like the C5 re-check; a store that cannot
/// answer is 503 <c>revision_impact_unavailable</c>.
/// <para>Bounded (SAT-D314 / S15): this rule covers ONLY shipment requests and the bound bağlantı share. Future-supply and
/// physical stock allocations never refuse a remainder change (no "allocation present" refusal comes back here).</para>
/// </summary>
public sealed partial class SalesDraftService
{
    private async Task RequireRemainderRequestFitAsync(Scope scope, string? permission, SalesOrderDraftLine line, decimal newQuantity,
        CancellationToken cancellationToken)
    {
        if (revisionShipmentRequests is null || revisionDeterminations is null || newQuantity >= line.Quantity.Value)
        {
            return;
        }

        decimal requested;
        decimal determined;
        try
        {
            requested = (await revisionShipmentRequests.FindShipmentRequestsAsync(line.Id, cancellationToken))?.RequestedQuantity ?? 0m;
            determined = await revisionDeterminations.FindLineDeterminationAsync(line.Id, cancellationToken) ?? 0m;
        }
        catch (SalesDraftStoreException)
        {
            await RequireStillAsync(scope, permission, cancellationToken);
            throw new SalesDraftServiceException(503, SalesDraftProblemCodesV1.RevisionImpactUnavailable);
        }

        await RequireStillAsync(scope, permission, cancellationToken);
        if (newQuantity < requested || newQuantity < determined)
        {
            throw new SalesDraftServiceException(409, RevisionConflictsRequestsCode,
                [new SalesDraftFieldError($"lines[{line.LineNo}]", RevisionConflictsRequestsCode)]);
        }
    }
}
