using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.Orders;

namespace GoymenERP.Modules.Purchasing.Application;

/// <summary>
/// KLN-D130 (SINAN_KARARLARI_2026-12-09_ACILIS_HAZIRLIK_EK3.md; Sinan #1189 7698644929): the approver's rejection of a Draft order
/// and the preparer's unchanged resubmission, on the same fences as every Purchasing command (#276: before the replay, right before
/// the single save), ADR-011 replay first, and the terminal refusals (§7) recorded under the key. The rejection runs under the order
/// approve permission (<c>purchasing.orders.approve</c>), the resubmission under the order create permission the preparer opened the
/// order with; no new permission. Neither has a stock, posting or accounting effect: the order stays a Draft.
/// <para>
/// Rejection refusals: a stale version, a state other than Draft, an order already carrying a mark, the preparer rejecting their own
/// order and an unknown preparer (fail-closed) are terminal 409s; a missing or too long reason is a 422 (not terminal).
/// Resubmission refusals: a stale version, a state other than Draft, an order without a mark, an unknown preparer and anyone but the
/// preparer are terminal 409s.
/// </para>
/// </summary>
public sealed partial class PurchasingService
{
    public Task<PurchaseOrderResponse> RejectOrderAsync(Guid orderId, RejectPurchaseOrderRequest request, PurchasingCommandMetadata metadata,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return ReturnOrderAsync(orderId, request, request.ExpectedVersion, metadata, PurchasingCommands.OrderRejectV1, bindings.ApprovePermission,
            (order, actor, version, now) => order.Reject(version, actor, request.Reason, now),
            new PurchasingMutationAudit("purchasing.purchase-order.rejected.v1", "Reject", "Satınalma siparişi reddedildi ve hazırlayana döndü"),
            cancellationToken);
    }

    public Task<PurchaseOrderResponse> ResubmitOrderAsync(Guid orderId, ResubmitPurchaseOrderRequest request, PurchasingCommandMetadata metadata,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return ReturnOrderAsync(orderId, request, request.ExpectedVersion, metadata, PurchasingCommands.OrderResubmitV1, bindings.CreatePermission,
            (order, actor, version, now) => order.Resubmit(version, actor, now),
            new PurchasingMutationAudit("purchasing.purchase-order.resubmitted.v1", "Resubmit", "Reddedilen satınalma siparişi yeniden onaya gönderildi"),
            cancellationToken);
    }

    private async Task<PurchaseOrderResponse> ReturnOrderAsync(Guid orderId, object wire, string expectedVersionText, PurchasingCommandMetadata metadata,
        string commandName, string? permission, Action<PurchaseOrder, string, long, DateTimeOffset> transition, PurchasingMutationAudit audit,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        cancellationToken.ThrowIfCancellationRequested();
        var scope = await RequireAsync(permission, cancellationToken);
        await RequireVisibleOrderAsync(scope, permission, orderId, cancellationToken);
        var disclosure = await DiscloseAsync(scope, cancellationToken);
        var expectedVersion = ParseVersion(expectedVersionText);
        var requestHash = PurchasingRequestHash.Compute(commandName, orderId, wire);
        var envelope = Envelope(scope, metadata, permission!);
        var replay = await FindReplayAsync(scope, permission, envelope, requestHash, commandName, cancellationToken);
        if (replay is not null)
        {
            return ReplayedOrder(replay, disclosure);
        }

        if (orderId == Guid.Empty)
        {
            throw new PurchasingServiceException(404, "not_found");
        }

        // The last fence that can still prevent the write; none after the commit.
        await RequireStillAsync(scope, permission, cancellationToken);
        var actor = scope.ActorId.Trim();
        PurchasingOrderStoreResult? result;
        try
        {
            result = await store.MutateOrderAsync(envelope, requestHash, commandName, orderId,
                (order, now) => transition(order, actor, expectedVersion, now), audit, cancellationToken);
        }
        catch (PurchasingVersionConflictException)
        {
            return await ReturnTerminalAsync(PurchasingProblemCodesV1.VersionConflict, "expectedVersion", "version_conflict");
        }
        catch (PurchasingRuleException exception) when (exception.Code == PurchasingRuleCodes.OrderNotDraft)
        {
            return await ReturnTerminalAsync(PurchasingProblemCodesV1.OrderState, "status", exception.Code);
        }
        catch (PurchasingRuleException exception) when (exception.Code is PurchasingRuleCodes.OrderRejected or PurchasingRuleCodes.OrderNotRejected)
        {
            var code = exception.Code == PurchasingRuleCodes.OrderRejected
                ? PurchasingProblemCodesV1.OrderRejected
                : PurchasingProblemCodesV1.OrderNotRejected;
            return await ReturnTerminalAsync(code, "status", exception.Code);
        }
        catch (PurchasingRuleException exception) when (exception.Code is PurchasingRuleCodes.OrderSameActor or PurchasingRuleCodes.OrderMakerUnknown
                                                             or PurchasingRuleCodes.OrderNotPreparer)
        {
            // ALS-D3 / KLN-D130: hazırlayan ≠ karar veren for the rejection; only the preparer resubmits. Terminal for this key.
            var code = exception.Code switch
            {
                PurchasingRuleCodes.OrderSameActor => PurchasingProblemCodesV1.OrderSameActor,
                PurchasingRuleCodes.OrderMakerUnknown => PurchasingProblemCodesV1.OrderMakerUnknown,
                _ => PurchasingProblemCodesV1.OrderNotPreparer,
            };
            return await ReturnTerminalAsync(code, "actor", exception.Code);
        }
        catch (PurchasingRuleException exception) when (exception.Code is PurchasingRuleCodes.OrderRejectionReasonRequired
                                                             or PurchasingRuleCodes.OrderRejectionReasonTooLong)
        {
            var code = exception.Code == PurchasingRuleCodes.OrderRejectionReasonRequired
                ? PurchasingProblemCodesV1.OrderRejectionReasonRequired
                : PurchasingProblemCodesV1.OrderRejectionReasonTooLong;
            throw new PurchasingServiceException(422, code, [new("reason", exception.Code)]);
        }
        catch (PurchasingRuleException exception)
        {
            throw new PurchasingServiceException(422, "validation_failed", [new("order", exception.Code)]);
        }
        catch (ArgumentException)
        {
            throw new PurchasingServiceException(400, "validation_failed");
        }
        catch (PurchasingStoreException exception) when (exception.Code == PurchasingStoreCodes.ConcurrentChange)
        {
            var won = await FindReplayAsync(scope, permission, envelope, requestHash, commandName, cancellationToken);
            return won is null ? throw Store(exception) : ReplayedOrder(won, disclosure);
        }
        catch (PurchasingStoreException exception)
        {
            throw Store(exception);
        }

        return result is null
            ? throw new PurchasingServiceException(404, "not_found")
            : OrderResponse(result.Order, result.Outcome == PurchasingWriteOutcome.Replayed, result.OriginalCorrelationId, disclosure);

        Task<PurchaseOrderResponse> ReturnTerminalAsync(string code, string field, string fieldCode) =>
            TerminalAsync(scope, permission, envelope, requestHash, commandName,
                new PurchasingTerminalRefusal(409, code, [new(field, fieldCode)]), replayed => ReplayedOrder(replayed, disclosure), cancellationToken);
    }
}
