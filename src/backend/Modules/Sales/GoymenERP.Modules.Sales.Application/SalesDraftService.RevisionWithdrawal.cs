using System.Globalization;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain;
using GoymenERP.Modules.Sales.Domain.Drafts;

namespace GoymenERP.Modules.Sales.Application;

/// <summary>
/// C9 — option A: the preparer withdraws their own pending revision of an approved order
/// (<see cref="SalesOrderDraft.WithdrawPendingRevision"/>). The quantity revision's skeleton and permission
/// (<c>sales.orders.quantity.write</c>, the revision opener's name): fence → version shape → the key's replay → the store reads the
/// draft → fence → the floors the owners hold (Logistics shipped/loaded through the loading port, active service-line invoices) →
/// last fence → ONE save. An owner that cannot answer is 503 <c>revision_impact_unavailable</c> (no restoration on an unread
/// floor). A stale version or a wrong state is recorded under the key (409) like every revision command; a race with the approval
/// is decided by the header version (one wins). Withdrawal is neither a rejection nor a cancellation.
/// </summary>
public sealed partial class SalesDraftService
{
    public async Task<SalesOrderDraftResponse> WithdrawPendingRevisionAsync(Guid draftId, SalesDraftStateCommandRequest request,
        SalesCommandMetadata metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(metadata);
        cancellationToken.ThrowIfCancellationRequested();

        var permission = bindings.QuantityPermission;
        var scope = await RequireAsync(permission, cancellationToken);
        if (!long.TryParse(request.ExpectedVersion, NumberStyles.None, CultureInfo.InvariantCulture, out var expectedVersion)
            || expectedVersion < 1)
        {
            throw new SalesDraftServiceException(400, "validation_failed", [new("expectedVersion", "validation_failed")]);
        }

        const string commandName = SalesDraftCommands.WithdrawRevisionV1;
        var requestHash = SalesDraftRequestHash.Compute(commandName, draftId, request);
        var envelope = Envelope(scope, metadata, permission!);
        // Record visibility (#1293 pattern): a hidden order answers exactly like a missing one, before its version, state or key.
        await RequireVisibleDraftAsync(scope, permission, draftId, cancellationToken);
        var replay = await FindReplayAsync(scope, permission, envelope, requestHash, commandName, cancellationToken);
        if (replay is not null)
        {
            return await ReplayedAsync(scope, replay, cancellationToken);
        }

        if (draftId == Guid.Empty)
        {
            throw new SalesDraftServiceException(404, "not_found");
        }

        var audit = new SalesDraftStateAudit("sales.order-draft.revision-withdrawn.v1", "WithdrawPendingRevision",
            "Bekleyen sipariş revizyonu hazırlayanı tarafından geri çekildi; son onaylı içerik geri geldi (C9)");
        IReadOnlyDictionary<Guid, decimal> floors = new Dictionary<Guid, decimal>();
        SalesDraftStateResult? result;
        try
        {
            result = await store.WithdrawPendingRevisionAsync(envelope, requestHash, draftId,
                (draft, now) => draft.WithdrawPendingRevision(expectedVersion, scope.ActorId, request.Reason, floors, now), audit,
                async (draft, token) =>
                {
                    scope = await RequireStillAsync(scope, permission, token);
                    var loading = await ReadLoadingAsync(scope, permission, draft, token)
                        ?? throw new SalesDraftServiceException(503, SalesDraftProblemCodesV1.RevisionImpactUnavailable);
                    var invoiced = await ReadInvoicedServiceLinesAsync(scope, permission, draft, token)
                        ?? throw new SalesDraftServiceException(503, SalesDraftProblemCodesV1.RevisionImpactUnavailable);
                    var invoicedByLine = InvoicedByLine(invoiced);
                    // The floor of a line: what is shipped, loaded (not yet shipped) or held by active invoices — the restored
                    // (last approved) quantity may not go below it.
                    floors = draft.Lines.ToDictionary(line => line.Id, line => Math.Max(
                        loading.TryGetValue(line.Id, out var load) ? Math.Max(load.Shipped, load.Loaded) : 0m,
                        invoicedByLine.GetValueOrDefault(line.Id)));
                    scope = await RequireStillAsync(scope, permission, token);
                }, cancellationToken);
        }
        catch (SalesVersionConflictException exception)
        {
            throw await TerminalAsync(scope, permission, envelope, requestHash, new SalesDraftTerminalRefusal(409,
                SalesDraftProblemCodesV1.VersionConflict, [new("expectedVersion", exception.Code)]), cancellationToken, commandName, draftId);
        }
        catch (SalesRuleException exception) when (exception.Code is SalesRuleCodes.StateConflict
                                                       or SalesRuleCodes.RevisionWithdrawalNotPreparer)
        {
            throw await TerminalAsync(scope, permission, envelope, requestHash, new SalesDraftTerminalRefusal(409,
                exception.Code == SalesRuleCodes.StateConflict ? SalesDraftProblemCodesV1.StateConflict : exception.Code,
                [new("approvalState", exception.Code)]), cancellationToken, commandName, draftId);
        }
        catch (SalesRuleException exception) when (exception.Code is SalesRuleCodes.RevisionReasonRequired
                                                       or SalesRuleCodes.RevisionReasonTooLong)
        {
            throw new SalesDraftServiceException(422, "validation_failed", [new("reason", exception.Code)]);
        }
        catch (SalesRuleException exception)
        {
            // Unsupported scope or a floor above the approved quantity: the reason is named, nothing moved (not recorded: the
            // floor moves with the owners, and the scope may change with another revision).
            throw new SalesDraftServiceException(422, exception.Code, [new("lines", exception.Code)]);
        }
        catch (ArgumentException)
        {
            throw new SalesDraftServiceException(400, "validation_failed");
        }
        catch (SalesDraftStoreException exception) when (exception.Code == SalesDraftStoreCodes.ConcurrentChange)
        {
            var won = await FindReplayAsync(scope, permission, envelope, requestHash, commandName, cancellationToken);
            return won is null ? throw Store(exception) : await ReplayedAsync(scope, won, cancellationToken);
        }
        catch (SalesDraftStoreException exception)
        {
            throw Store(exception);
        }

        if (result is null)
        {
            throw new SalesDraftServiceException(404, "not_found");
        }

        return Response(scope, result.Draft, result.Outcome == SalesDraftWriteOutcome.Replayed, result.OriginalCorrelationId,
            await DiscloseAsync(scope, cancellationToken));
    }
}
