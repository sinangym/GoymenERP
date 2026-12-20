using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain.Drafts;

namespace GoymenERP.Modules.Sales.Application;

/// <summary>
/// C5 (19 Dec 2026), S16 = b, S29 = a and S31 = a (Sinan, 20 Dec 2026) applied to the remainder change.
/// <list type="bullet">
/// <item><b>Floor (S29):</b> a line never goes below what is shipped plus its open shipment requests — the requested TOTAL (which
/// on a partly shipped line is the same as "open requests ≤ new quantity − shipped"; the shipped and loaded part is the domain's
/// own floor). A request or approval below it is refused (409 <c>sales_revision_conflicts_requests</c>, not recorded; the requests
/// are lowered first). Example: 8 t shipped + 10 t open requests, a reduction to 12 t is refused and the share is kept.</item>
/// <item><b>Bound share (S31):</b> a share above the new quantity no longer refuses. The request is accepted; the APPROVAL lowers the
/// share to the new quantity in the SAME SQL transaction as the decision (<see cref="ReleaseRemainderShareAsync"/>, under the
/// S15 savepoint): 20 t line, 20 t share, nothing shipped or requested, reduced to 12 t → 8 t back to the bağlantı. A release
/// that fails leaves the approval undone; the same key replays the decision and never releases twice.</item>
/// </list>
/// OFF until composed (<see cref="WithRevisionRequestFit"/>), like the C5 re-check; a store that cannot answer is 503
/// <c>revision_impact_unavailable</c>.
/// <para>Bounded (SAT-D314 / S15): future-supply and physical stock allocations never refuse a remainder change.</para>
/// </summary>
public sealed partial class SalesDraftService
{
    /// <summary>
    /// Measures <paramref name="newQuantity"/> against the line's S29 floor and answers the share fence an approval releases under
    /// (null: nothing bound above the new quantity, or the re-check is not composed).
    /// </summary>
    private async Task<SalesRemainderShareRelease?> RequireRemainderRequestFitAsync(Scope scope, string? permission, SalesOrderDraft draft,
        SalesOrderDraftLine line, decimal newQuantity, CancellationToken cancellationToken)
    {
        if (revisionShipmentRequests is null || revisionDeterminations is null || newQuantity >= line.Quantity.Value)
        {
            return null;
        }

        decimal requested;
        long? ledgerVersion;
        decimal determined;
        try
        {
            var ledger = await revisionShipmentRequests.FindShipmentRequestsAsync(line.Id, cancellationToken);
            requested = ledger?.RequestedQuantity ?? 0m;
            ledgerVersion = ledger?.Version;
            determined = await revisionDeterminations.FindLineDeterminationAsync(line.Id, cancellationToken) ?? 0m;
        }
        catch (SalesDraftStoreException)
        {
            await RequireStillAsync(scope, permission, cancellationToken);
            throw new SalesDraftServiceException(503, SalesDraftProblemCodesV1.RevisionImpactUnavailable);
        }

        await RequireStillAsync(scope, permission, cancellationToken);
        if (newQuantity < requested)
        {
            throw new SalesDraftServiceException(409, RevisionConflictsRequestsCode,
                [new SalesDraftFieldError($"lines[{line.LineNo}]", RevisionConflictsRequestsCode)]);
        }

        return determined > newQuantity
            ? new SalesRemainderShareRelease(draft.Id, line.Id, newQuantity, determined, requested, ledgerVersion)
            : null;
    }

    /// <summary>
    /// S31: inside the approval's transaction, after the S15 future-supply release, the bound share goes down to the line's approved
    /// quantity. The fence is the approval's own measurement; the store re-reads it under the sales order line lock.
    /// </summary>
    private async Task ReleaseRemainderShareAsync(Scope scope, string? permission, SalesDraftWriteEnvelope envelope, SalesOrderDraft draft,
        int changeNo, SalesRemainderShareRelease? share, CancellationToken cancellationToken)
    {
        if (share is null)
        {
            return;
        }

        var change = draft.RemainderChanges.Single(candidate => candidate.Request.ChangeNo == changeNo);
        var line = draft.Lines.Single(candidate => candidate.Id == change.Request.LineId);
        if (line.Id != share.OrderLineId || line.Quantity.Value != share.NewQuantity)
        {
            throw new InvalidOperationException("Onaylanan miktar, bağlı payın ölçüldüğü miktar değil; hiçbir şey kaydedilmedi.");
        }

        await revisionDeterminations!.ReleaseShareWithinRemainderAsync(envelope, share, cancellationToken);
        await RequireStillAsync(scope, permission, cancellationToken);
    }
}
