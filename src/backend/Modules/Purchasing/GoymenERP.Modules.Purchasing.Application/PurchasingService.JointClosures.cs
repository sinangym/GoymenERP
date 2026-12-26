using System.Data;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using GoymenERP.Modules.Purchasing.Domain.Services;

namespace GoymenERP.Modules.Purchasing.Application;

/// <summary>
/// ALS-D167: the goods of an order and the service bought for them give up their undelivered parts together, under
/// <c>purchasing.orders.close</c> (ASSUMPTION-ALSD167-1: the same name proposes and approves; the person has to differ). While goods of a
/// picked service document are at the subcontractor or on the way neither side closes, and when Inventory does not answer nothing closes.
/// </summary>
public sealed partial class PurchasingService : IPurchaseJointClosureServiceV1
{
    private IPurchaseJointClosureStoreV1 JointClosures => store as IPurchaseJointClosureStoreV1 ?? throw new PurchasingServiceException(503, "service_unavailable");

    public async Task<PurchaseJointClosureViewV1> GetJointClosureAsync(Guid orderId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var scope = await RequireAsync(bindings.ReadPermission, cancellationToken);
        await RequireVisibleOrderAsync(scope, bindings.ReadPermission, orderId, cancellationToken);
        return await JointClosureViewAsync(scope, bindings.ReadPermission, orderId, cancellationToken);
    }

    public Task<PurchaseJointClosureResponseV1> RequestJointClosureAsync(Guid orderId, RequestPurchaseJointClosureV1 request,
        PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return JointClosureCommandAsync(orderId, PurchasingCommands.OrderJointClosureRequestV1, request, metadata,
            (envelope, hash, guard, fence, token) => JointClosures.RequestJointClosureAsync(orderId, request, envelope, hash, guard, fence, token), cancellationToken);
    }

    public Task<PurchaseJointClosureResponseV1> DecideJointClosureAsync(Guid orderId, Guid closureId, DecidePurchaseJointClosureV1 request,
        PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return JointClosureCommandAsync(orderId, PurchasingCommands.OrderJointClosureDecideV1, new { closureId, request }, metadata,
            (envelope, hash, guard, fence, token) => JointClosures.DecideJointClosureAsync(orderId, closureId, request, envelope, hash, guard, fence, token), cancellationToken);
    }

    private async Task<PurchaseJointClosureResponseV1> JointClosureCommandAsync(Guid orderId, string command, object hashed, PurchasingCommandMetadata metadata,
        Func<PurchasingWriteEnvelope, string, Func<PurchaseJointClosurePlan, IDbTransaction, CancellationToken, Task>, Func<CancellationToken, Task>, CancellationToken,
            Task<PurchaseJointClosureWriteV1?>> write, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        cancellationToken.ThrowIfCancellationRequested();
        var permission = bindings.OrderClosePermission;
        var scope = await RequireAsync(permission, cancellationToken);
        await RequireVisibleOrderAsync(scope, permission, orderId, cancellationToken);
        var hash = PurchasingRequestHash.Compute(command, orderId, hashed);
        var envelope = Envelope(scope, metadata, permission!);
        PurchaseJointClosureWriteV1? written;
        try
        {
            written = await JointClosures.FindJointClosureStepAsync(envelope, hash, cancellationToken);
            if (written is null)
            {
                // A recorded refusal of this key is repeated; the steps themselves are found above.
                if (await FindReplayAsync(scope, permission, envelope, hash, command, cancellationToken) is { } earlier) ThrowIfRefusal(earlier);
                await RequireStillAsync(scope, permission, cancellationToken);
                written = await write(envelope, hash, (plan, transaction, token) => GuardJointClosureAsync(scope, orderId, plan, transaction, envelope, token),
                    token => RequireStillAsync(scope, permission, token), cancellationToken);
            }
        }
        catch (PurchaseFutureAllocationLinkException exception) { throw LinkRefusal(exception); }
        catch (PurchasingVersionConflictException) { return await RefusedAsync(PurchasingProblemCodesV1.VersionConflict, "expectedVersion", "version_conflict"); }
        catch (PurchaseServiceOrderException) { return await RefusedAsync(PurchaseJointClosure.BalanceChanged, "lines", PurchaseJointClosure.BalanceChanged); }
        catch (PurchasingRuleException exception) when (exception.Code == PurchasingRuleCodes.OrderReceiptPending) { throw ReceiptPending(exception); }
        catch (PurchasingRuleException exception) when (exception.Code is PurchasingRuleCodes.OrderNotApproved)
        { return await RefusedAsync(PurchasingProblemCodesV1.OrderState, "status", exception.Code); }
        catch (PurchasingRuleException exception) when (exception.Code == PurchaseJointClosure.NothingSelected)
        { throw new PurchasingServiceException(422, exception.Code, [new("lines", exception.Code)]); }
        catch (PurchasingRuleException exception) when (exception.Code.StartsWith("purchasing_joint_closure_", StringComparison.Ordinal))
        { return await RefusedAsync(exception.Code, "lines", exception.Code); }
        catch (PurchasingStoreException exception) { throw Store(exception); }

        if (written is null) throw new PurchasingServiceException(404, "not_found");
        return new(written.ClosureId, await JointClosureViewAsync(scope, permission, orderId, cancellationToken), written.IsReplay, written.OriginalCorrelationId);

        Task<PurchaseJointClosureResponseV1> RefusedAsync(string code, string field, string fieldCode) => TerminalAsync<PurchaseJointClosureResponseV1>(scope, permission,
            envelope, hash, command, new PurchasingTerminalRefusal(409, code, [new(field, fieldCode)]),
            _ => throw new PurchasingServiceException(409, PurchasingProblemCodesV1.ConcurrentChange), cancellationToken);
    }

    /// <summary>Not recorded under the key: once the goods are back, or the allocation is released, the same request may pass.</summary>
    private async Task GuardJointClosureAsync(Scope scope, Guid orderId, PurchaseJointClosurePlan plan, IDbTransaction transaction,
        PurchasingWriteEnvelope envelope, CancellationToken cancellationToken)
    {
        foreach (var serviceOrderId in plan.Services.Select(line => line.ServiceOrderId!.Value).Distinct().Order())
        {
            var answer = await ReadUnreturnedAsync(scope.CompanyId, serviceOrderId, transaction, cancellationToken);
            if (answer.Outcome == PurchaseUnreturnedMaterialOutcomeV1.Unavailable)
                throw new PurchasingServiceException(503, PurchaseJointClosure.MaterialUnknown, [new("materials", PurchaseJointClosure.MaterialUnknown)]);
            if (answer.Outcome == PurchaseUnreturnedMaterialOutcomeV1.Found)
                throw new PurchasingServiceException(409, PurchaseJointClosure.MaterialUnreturned, [new("materials", PurchaseJointClosure.MaterialUnreturned)]);
        }

        if (plan.Goods is { } goods && allocationLinks is not null)
            await GuardFutureAllocationsAsync(transaction, orderId, [goods.LineId], null, PurchaseFutureAllocationLinkReasonsV1.LineClosed, string.Empty, envelope, cancellationToken);
    }

    /// <summary>An answer that is missing, fails or contradicts itself is "not known", never "nothing there".</summary>
    private async Task<PurchaseUnreturnedMaterialAnswerV1> ReadUnreturnedAsync(Guid companyId, Guid serviceOrderId, IDbTransaction? transaction,
        CancellationToken cancellationToken)
    {
        var unknown = new PurchaseUnreturnedMaterialAnswerV1(PurchaseUnreturnedMaterialOutcomeV1.Unavailable, serviceOrderId, null);
        if (unreturnedMaterials is null) return unknown;
        try
        {
            var answer = await unreturnedMaterials.ReadAsync(companyId, serviceOrderId, transaction, cancellationToken);
            return answer is not null && answer.ServiceOrderId == serviceOrderId && answer.Outcome switch
            {
                PurchaseUnreturnedMaterialOutcomeV1.None => answer.Items is null or { Count: 0 },
                PurchaseUnreturnedMaterialOutcomeV1.Found => answer.Items is { Count: > 0 } && answer.Items.All(item => item is not null && Enum.IsDefined(item.Place)),
                _ => false,
            } ? answer : unknown;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        // Inside a closure a failed read may have broken the transaction; the refusal rolls it back either way.
        catch (Exception exception) when (exception is not UnauthorizedAccessException) { return unknown; }
    }

    private async Task<PurchaseJointClosureViewV1> JointClosureViewAsync(Scope scope, string? permission, Guid orderId, CancellationToken cancellationToken)
    {
        var facts = await GuardedAsync(scope, permission, () => JointClosures.ReadJointClosureAsync(orderId, cancellationToken), cancellationToken)
            ?? throw new PurchasingServiceException(404, "not_found");
        var order = facts.Parent.Order; var goods = PurchaseJointClosure.OpenGoods(order); var work = PurchaseJointClosure.OpenServices(facts.Services);
        var open = work.Select(item => item.Order.OrderId).ToHashSet();
        var documents = new List<PurchaseJointClosureServiceOrderV1>();
        foreach (var service in facts.Services.Where(item => open.Contains(item.OrderId)))
        {
            var answer = await ReadUnreturnedAsync(scope.CompanyId, service.OrderId, null, cancellationToken);
            documents.Add(new(service.OrderId, service.DocumentNumber!, Text(service.Version), answer.Outcome.ToString(), [.. (answer.Items ?? []).Select(item =>
                new PurchaseUnreturnedMaterialViewV1(item.SubcontractorPartyId, item.TransferId, item.Place.ToString(), item.LabelCode, item.QuantityKg,
                    item.SharedWithOtherSource))]));
        }

        var closing = await authority.RevalidatePermissionScopeAsync(bindings.OrderClosePermission!, scope.CompanyId, cancellationToken);
        await RequireStillAsync(scope, permission, cancellationToken);
        var allowed = closing.IsGranted && closing.IsCompanyWide; var reader = scope.ActorId.Trim();
        var pending = facts.Closures.Any(item => item.Approved is null);
        var joint = order.ServiceMemberships.Count > 0;
        return new(order.Id, Text(order.Version), joint, allowed && joint && !pending && order.Status == PurchaseOrderStatus.Approved && goods.Count + work.Count > 0,
            PurchaseJointClosure.IsSuggested(order, facts.Services),
            joint ? [.. goods.Select(line => new PurchaseJointClosureOpenLineV1(null, null, line.Id, LineNo(line.Id), null, line.UnitId, UnitCode(line.UnitId),
                Text(line.Quantity), Text(line.AcceptedQuantity), Text(line.RemainingQuantity), true))] : [],
            [.. work.Select(item => new PurchaseJointClosureOpenLineV1(item.Order.OrderId, item.Order.DocumentNumber, item.Line.LineId, null, item.Line.ServiceName,
                item.Line.UnitId, item.Line.UnitCode, Number(item.Line.Quantity), Number(item.Line.AcceptedQuantity), Number(item.Line.Remaining),
                item.Order.Status == PurchaseServiceOrderStatus.Approved))],
            documents, [.. facts.Closures.Select(Item)]);

        PurchaseJointClosureItemV1 Item(PurchaseJointClosureRecordV1 item)
        {
            var waiting = item.Approved is null;
            var changed = waiting && !PurchaseJointClosure.StillHolds(item.Plan, order, facts.Services);
            return new(item.ClosureId, item.Approved switch { null => "Requested", true => "Approved", false => "Refused" },
                item.Plan.Goods is { } line ? Closing(line) : null, [.. item.Plan.Services.Select(Closing)], item.Plan.NoLinkedLine, item.Reason, item.RequestedAtUtc,
                item.DecisionReason, item.DecidedAtUtc, changed, allowed && waiting && !changed && IndependentPersonV1.MayDecide(reader, [item.RequestedBy]), allowed && waiting);
        }

        PurchaseJointClosureClosingLineV1 Closing(PurchaseJointClosureLine line)
        {
            var service = facts.Services.SingleOrDefault(item => item.OrderId == line.ServiceOrderId);
            var own = service?.Lines.SingleOrDefault(item => item.LineId == line.LineId);
            return new(line.ServiceOrderId, service?.DocumentNumber, line.LineId, line.ServiceOrderId is null ? LineNo(line.LineId) : null, own?.ServiceName,
                line.UnitId, own?.UnitCode ?? UnitCode(line.UnitId), Number(line.Ordered), Number(line.Accepted), Number(line.Closing));
        }

        int? LineNo(Guid lineId) => order.Lines.Select((line, index) => (line.Id, index)).Where(item => item.Id == lineId).Select(item => (int?)(item.index + 1)).SingleOrDefault();
        // The order keeps only the unit's identity; a bound document names the same unit by its code.
        string? UnitCode(Guid unitId) => facts.Services.SelectMany(item => item.Lines).FirstOrDefault(line => line.UnitId == unitId)?.UnitCode;
        static string Number(decimal value) => PurchaseAcceptanceParticipantContractV1.FormatQuantity(value);
    }
}
