using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain;
using GoymenERP.Modules.Sales.Domain.Drafts;

namespace GoymenERP.Modules.Sales.Application;

/// <summary>
/// AG-110 Option 3, C5: when a pending revision of an approved order is APPROVED, the shipment requests (AG-109)
/// and the bağlantı allocations (AG-079) recorded on its lines are re-checked against the new quantities — a line may not go below
/// what is requested on it nor below the product determined for it; a conflict refuses the approval (409
/// <c>sales_revision_conflicts_requests</c>, not recorded), never an automatic acceptance. The shipped and loaded floors (C6) and the
/// single application of the reduction (C7) are the existing approval's (SAT-D104 / SAT-D112, future-demand reduction).
/// <para>
/// Composed: SalesModuleExtensions adds <c>.WithRevisionRequestFit(requests, determinations)</c> to the SalesDraftService factory.
/// A store that cannot answer refuses the approval with 503
/// <c>revision_impact_unavailable</c> (nothing guessed).
/// </para>
/// </summary>
public sealed partial class SalesDraftService
{
    private ISalesShipmentRequestStore? revisionShipmentRequests;
    private ISalesContractCommitmentStore? revisionDeterminations;

    /// <summary>Composes the C5 re-check (both stores are the Sales store).</summary>
    public SalesDraftService WithRevisionRequestFit(ISalesShipmentRequestStore requests, ISalesContractCommitmentStore determinations)
    {
        revisionShipmentRequests = requests ?? throw new ArgumentNullException(nameof(requests));
        revisionDeterminations = determinations ?? throw new ArgumentNullException(nameof(determinations));
        return this;
    }

    /// <summary>S16 / UX integration: the host composition test's observation that the C5 re-check is composed.</summary>
    internal bool HasRevisionRequestFit => revisionShipmentRequests is not null && revisionDeterminations is not null;

    /// <summary>The problem code of a revision approval that conflicts with recorded requests or allocations.</summary>
    public const string RevisionConflictsRequestsCode = "sales_revision_conflicts_requests";

    private async Task RequireRevisionRequestFitAsync(Scope scope, string? permission, SalesOrderDraft current, long expectedVersion,
        string commandName, CancellationToken cancellationToken)
    {
        if (revisionShipmentRequests is null || revisionDeterminations is null || current.Version != expectedVersion
            || current.ArchivedRevisions.Count == 0 || !CompletesRevision(current, commandName))
        {
            return;
        }

        var conflicts = new List<SalesDraftFieldError>();
        try
        {
            // S29 (recorded link): a line with requests is measured by the ledger's floor (shipped + open requests), so the delivery
            // owner's shipped totals are read once; unreadable → 503 (fail-closed, never an assumed zero).
            var ledgers = new Dictionary<Guid, GoymenERP.Modules.Sales.Domain.ShipmentRequests.SalesShipmentRequestLedger>();
            foreach (var line in current.Lines)
            {
                if (await revisionShipmentRequests.FindShipmentRequestsAsync(line.Id, cancellationToken) is { } ledger)
                {
                    ledgers[line.Id] = ledger;
                }
            }

            var loading = ledgers.Count == 0 ? null : await ReadLoadingAsync(scope, permission, current, cancellationToken)
                ?? throw new SalesDraftServiceException(503, SalesDraftProblemCodesV1.RevisionImpactUnavailable);
            foreach (var line in current.Lines)
            {
                var floor = ledgers.TryGetValue(line.Id, out var ledger)
                    ? ledger.Floor(loading!.GetValueOrDefault(line.Id)?.Linked ?? 0m)
                    : 0m;
                var determined = await revisionDeterminations.FindLineDeterminationAsync(line.Id, cancellationToken) ?? 0m;
                if (line.Quantity.Value < floor || line.Quantity.Value < determined)
                {
                    conflicts.Add(new SalesDraftFieldError($"lines[{line.LineNo}]", RevisionConflictsRequestsCode));
                }
            }

            foreach (var removed in current.RemovedLines)
            {
                var requested = (await revisionShipmentRequests.FindShipmentRequestsAsync(removed.Id, cancellationToken))?.RequestedQuantity
                    ?? 0m;
                var determined = await revisionDeterminations.FindLineDeterminationAsync(removed.Id, cancellationToken) ?? 0m;
                if (requested > 0m || determined > 0m)
                {
                    conflicts.Add(new SalesDraftFieldError($"removedLines[{removed.LineNo}]", RevisionConflictsRequestsCode));
                }
            }
        }
        catch (SalesDraftStoreException)
        {
            await RequireStillAsync(scope, permission, cancellationToken);
            throw new SalesDraftServiceException(503, SalesDraftProblemCodesV1.RevisionImpactUnavailable);
        }

        await RequireStillAsync(scope, permission, cancellationToken);
        if (conflicts.Count > 0)
        {
            // No automatic acceptance: the requests or allocations are withdrawn/revised first, then the approval is asked again.
            throw new SalesDraftServiceException(409, RevisionConflictsRequestsCode, conflicts);
        }
    }

    /// <summary>
    /// R11 (finding 1): the command that brings a revision into force. The approval does so unless a customer acceptance is still
    /// required; then the acceptance of the approved, not yet accepted revision does (SAT-D103/D104). Both are measured, so a
    /// request recorded between the approval and the acceptance cannot slip past the re-check.
    /// </summary>
    public static bool CompletesRevision(SalesOrderDraft current, string commandName) => commandName switch
    {
        SalesDraftCommands.ApproveV1 => current.ApprovalState == InternalApprovalState.PendingApproval,
        SalesDraftCommands.RecordCustomerAcceptanceV1 => current.CustomerAcceptanceRequired
            && current.ApprovalState == InternalApprovalState.Approved && !current.IsCustomerAccepted,
        _ => false,
    };
}
