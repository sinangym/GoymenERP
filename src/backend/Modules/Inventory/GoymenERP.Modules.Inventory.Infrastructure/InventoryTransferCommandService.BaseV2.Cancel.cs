using System.Globalization;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Transfers;
namespace GoymenERP.Modules.Inventory.Infrastructure;
public sealed partial class InventoryTransferCommandService
{
    public async Task<InventoryTransferResultV2> CancelBaseDispatchAsync(
        Guid transferId,
        CancelInventoryTransferDispatchV1 request,
        InventoryCommandMetadata transport,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var scope = await RequireAsync(InventoryPermissionManifestV1.StockTransferCancel, cancellationToken);
        var replayMetadata = await FinalizeAsync(scope, transport, cancellationToken);
        if (await BaseTransferWriter.ReplayBaseCancelDispatchAsync(transferId, request, replayMetadata,
                token => FreshAuthorityFenceAsync(scope, token), cancellationToken) is { } replay)
        {
            return replay;
        }

        if (transferId == Guid.Empty
            || !long.TryParse(request.ExpectedTransferVersion, NumberStyles.None, CultureInfo.InvariantCulture,
                out var expectedVersion)
            || expectedVersion < 1
            || request.CancelledAtUtc.Offset != TimeSpan.Zero
            || CancelInventoryTransferDispatchV1.NormalizeReason(request.Reason) is null)
        {
            throw new InventoryTransferException(400, InventoryTransferCodesV1.ValidationFailed);
        }

        _ = await ReadBaseWithFenceAsync(scope, transferId, cancellationToken);
        var context = await ReadDispatchCancelContextAsync(scope, transferId, cancellationToken);
        if (context.ClosureBasis is { } storedBasis && context.ClosedAtUtc is { } storedClosedAtUtc)
        {
            return await RefuseBaseClosedWindowAsync(scope, transferId, request, storedBasis, storedClosedAtUtc,
                transport, cancellationToken);
        }

        if (context.Version != expectedVersion)
        {
            throw new InventoryTransferException(409, InventoryTransferCodesV1.TransferVersionConflict);
        }

        if (context.Status != InventoryTransferStatus.InTransit)
        {
            throw new InventoryTransferException(409, InventoryTransferCodesV1.TransferStateConflict);
        }

        if (context.HasPendingLossRequest)
        {
            // KLN-D98: refused before the Logistics/e-İrsaliye owners are asked. The request is approved, rejected or
            // withdrawn first; the cancel never withdraws it. The writer checks it again in its own transaction.
            throw new InventoryTransferException(409, InventoryTransferCodesV1.CancelLossRequestPending);
        }

        if (context.DispatchedAtUtc is not { } dispatchedAtUtc
            || context.StoredScaleSettingAtDispatch is not { } storedSetting)
        {
            // An in-transit transfer always carries its dispatch row; anything else is a storage fault.
            throw new InventoryTransferException(503, InventoryTransferCodesV1.Unavailable);
        }
        // This existing physical invariant must be checked before an irreversible Logistics/e-document fence.
        if (request.CancelledAtUtc < dispatchedAtUtc)
            throw new InventoryTransferException(400, InventoryTransferCodesV1.ValidationFailed);

        var currentSetting = InventoryTransferDispatchCancelMapping.ToDomain(
            await ReadSourceScaleSettingAsync(scope, context.SourceLocationId, cancellationToken));
        if (dispatchCancelGate is null)
        {
            // Composition gap: without the Logistics/e-İrsaliye owner no window can be proved open.
            await MeasureAsync(scope, cancellationToken);
            throw new InventoryTransferException(503, InventoryTransferCodesV1.Unavailable);
        }

        InventoryTransferDispatchCancelGateQueryV1 query;
        try
        {
            query = new(scope.CompanyId, context.TransferId, context.SourceLocationId, dispatchedAtUtc);
        }
        catch (ArgumentException exception)
        {
            throw new InventoryTransferException(503, InventoryTransferCodesV1.Unavailable, exception);
        }

        InventoryTransferDispatchCancelFactsV1? facts;
        try
        {
            facts = await dispatchCancelGate.ReadAsync(query, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            await MeasureAsync(scope, cancellationToken);
            throw new InventoryTransferException(503, InventoryTransferCodesV1.Unavailable, exception);
        }

        scope = await MeasureAsync(scope, cancellationToken);
        if (facts is null)
        {
            throw new InventoryTransferException(503, InventoryTransferCodesV1.Unavailable);
        }

        var decision = InventoryTransferCancelWindow.Evaluate(storedSetting, currentSetting,
            InventoryTransferDispatchCancelMapping.ToDomain(facts), dispatchedAtUtc);
        if (await RefuseBaseUnlessOpenAsync(scope, transferId, request, decision, transport, cancellationToken)
            is { } closedWinner)
        {
            return closedWinner;
        }

        InventoryTransferDispatchCancelConfirmationV1? confirmation;
        try
        {
            confirmation = dispatchCancelGate is IInventoryTransferDispatchCancelGatePortV2 versioned
                ? await versioned.ConfirmAsync(query, request, decision.RequiresLogisticsNoExitConfirmation,
                    decision.RequiresEDispatchCancelConfirmation, await FinalizeAsync(scope, transport, cancellationToken),
                    token => FreshAuthorityFenceAsync(scope, token), cancellationToken)
                : await dispatchCancelGate.ConfirmAsync(query, decision.RequiresLogisticsNoExitConfirmation,
                    decision.RequiresEDispatchCancelConfirmation, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            await MeasureAsync(scope, cancellationToken);
            throw new InventoryTransferException(503, InventoryTransferCodesV1.Unavailable, exception);
        }

        scope = await MeasureAsync(scope, cancellationToken);
        if (confirmation is null)
        {
            throw new InventoryTransferException(503, InventoryTransferCodesV1.Unavailable);
        }

        // The owners' confirmation-time facts are evaluated again: a departure that happened in between closes it.
        var confirmed = InventoryTransferCancelWindow.Evaluate(storedSetting, currentSetting,
            InventoryTransferDispatchCancelMapping.ToDomain(confirmation.Facts), dispatchedAtUtc);
        if (await RefuseBaseUnlessOpenAsync(scope, transferId, request, confirmed, transport, cancellationToken)
            is { } confirmedWinner)
        {
            return confirmedWinner;
        }

        var requiresLogistics = decision.RequiresLogisticsNoExitConfirmation
            || confirmed.RequiresLogisticsNoExitConfirmation;
        var requiresEDispatch = decision.RequiresEDispatchCancelConfirmation
            || confirmed.RequiresEDispatchCancelConfirmation;
        if ((requiresLogistics && confirmation.LogisticsNoExitConfirmationVersion is not >= 1)
            || (requiresEDispatch && confirmation.EDispatchCancelConfirmationVersion is not >= 1))
        {
            throw new InventoryTransferException(409, InventoryTransferCodesV1.CancelConfirmationMissing);
        }

        var metadata = await FinalizeAsync(scope, transport, cancellationToken);
        return await BaseTransferWriter.CancelBaseDispatchAsync(transferId, request,
            requiresLogistics ? confirmation.LogisticsNoExitConfirmationVersion : null,
            requiresEDispatch ? confirmation.EDispatchCancelConfirmationVersion : null,
            metadata, token => FreshAuthorityFenceAsync(scope, token), cancellationToken);
    }

    /// <summary>
    /// Closed is recorded and refused; unreadable is refused without a record; open returns null. A non-null result is
    /// the answer the key already held when the closure was about to be recorded (an exact-replay race winner).
    /// </summary>
    private async Task<InventoryTransferResultV2?> RefuseBaseUnlessOpenAsync(
        Scope scope,
        Guid transferId,
        CancelInventoryTransferDispatchV1 request,
        InventoryTransferCancelWindowDecision decision,
        InventoryCommandMetadata transport,
        CancellationToken cancellationToken)
    {
        switch (decision.State)
        {
            case InventoryTransferCancelWindowState.Open:
                return null;
            case InventoryTransferCancelWindowState.Closed
                when decision.ClosureBasis is { } basis && decision.ClosedAtUtc is { } closedAtUtc:
                return await RefuseBaseClosedWindowAsync(scope, transferId, request, basis, closedAtUtc, transport,
                    cancellationToken);
            default:
                throw new InventoryTransferException(409, InventoryTransferCodesV1.CancelWindowUnreadable);
        }
    }

    /// <summary>
    /// Persists the closure (first one wins) and the terminal refusal, then throws it. When the key already holds an
    /// answer for this exact request (a concurrent same-key winner), that answer is returned instead.
    /// </summary>
    private async Task<InventoryTransferResultV2> RefuseBaseClosedWindowAsync(
        Scope scope,
        Guid transferId,
        CancelInventoryTransferDispatchV1 request,
        InventoryTransferCancelClosureBasis basis,
        DateTimeOffset closedAtUtc,
        InventoryCommandMetadata transport,
        CancellationToken cancellationToken)
    {
        var metadata = await FinalizeAsync(scope, transport, cancellationToken);
        if (await BaseTransferWriter.RecordBaseCancelClosureAsync(transferId, request, basis, closedAtUtc, metadata,
                token => FreshAuthorityFenceAsync(scope, token), cancellationToken) is { } winner)
        {
            return winner;
        }

        throw new InventoryTransferException(409, InventoryTransferCodesV1.CancelWindowClosed);
    }

}
