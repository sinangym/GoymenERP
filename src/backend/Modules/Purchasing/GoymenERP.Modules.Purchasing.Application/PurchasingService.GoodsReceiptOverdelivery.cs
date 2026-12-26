using System.Globalization;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.GoodsReceipts;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using GoymenERP.Modules.Purchasing.Domain.Quantities;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Modules.Purchasing.Application;

/// <summary>
/// AG-177 (ALS-D114, ALS-D116, ALS-D117, R18 decision 5): the overdelivery step the single and the bulk receipt share. The rule itself is
/// <see cref="GoodsReceiptOverdelivery"/>; here the Ayarlar thresholds are read when the delivery is entered and the refusals get
/// their problem codes.
/// </summary>
public sealed partial class PurchasingService
{
    public Task<PurchaseGoodsReceiptBatchResponseV1> ApproveGoodsReceiptBatchOverdeliveryAsync(Guid orderId, Guid batchId,
        DecidePurchaseGoodsReceiptBatchV1 request, PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default) =>
        DecideGoodsReceiptBatchAsync(orderId, batchId, request, metadata, PurchaseGoodsReceiptBatchCommandsV1.ApproveOverdeliveryV1,
            approve: true, PurchaseGoodsReceiptBatchDecisionKind.Overdelivery, cancellationToken);

    public Task<PurchaseGoodsReceiptBatchResponseV1> RejectGoodsReceiptBatchOverdeliveryAsync(Guid orderId, Guid batchId,
        DecidePurchaseGoodsReceiptBatchV1 request, PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default) =>
        DecideGoodsReceiptBatchAsync(orderId, batchId, request, metadata, PurchaseGoodsReceiptBatchCommandsV1.RejectOverdeliveryV1,
            approve: false, PurchaseGoodsReceiptBatchDecisionKind.Overdelivery, cancellationToken);

    /// <summary>
    /// Judges the whole receipt against the order just read. Only a kilogram line reads the thresholds: a missing or unusable set refuses
    /// its delivery even without an excess (ALS-D114 (4)), and never stops a line that uses none.
    /// </summary>
    private async Task<GoodsReceiptOverdeliveryJudgement> JudgeOverdeliveryAsync(Scope scope, string? permission, PurchaseOrder order,
        PurchaseOrderLine line, decimal received, GoodsReceiptSliceLink? link, CancellationToken cancellationToken)
    {
        var policy = line.Quantity.Unit == QuantityUnit.Kilogram
            ? await ReadOverdeliveryPolicyAsync(scope, permission, cancellationToken) : null;
        try
        {
            return GoodsReceiptOverdeliveryJudgement.Judge(order, line.Id, Quantity.Of(received, line.Quantity.Unit), link, policy);
        }
        catch (PurchasingRuleException exception)
        {
            throw OverdeliveryRefused(exception);
        }
    }

    private async Task<GoodsReceiptOverdeliveryPolicy?> ReadOverdeliveryPolicyAsync(Scope scope, string? permission, CancellationToken cancellationToken)
    {
        if (overdeliveryPolicies is null) throw ReceiptUnavailable();
        SettingsGoodsReceiptOverdeliveryPolicyV1? policy;
        try
        {
            policy = await GuardedAsync(scope, permission, () => overdeliveryPolicies.GetAsync(scope.CompanyId, cancellationToken), cancellationToken);
        }
        catch (SettingsPrerequisiteException)
        {
            // An unreadable owner is "unavailable", never "not entered".
            await RequireStillAsync(scope, permission, cancellationToken);
            throw ReceiptUnavailable();
        }

        if (policy is null) return null;
        if (policy.CompanyId != scope.CompanyId || policy.PolicyId == Guid.Empty) throw ReceiptSourceInvalid();
        return new(policy.WarningPercent, policy.ApprovalPercent, policy.Version);
    }

    private static PurchasingServiceException OverdeliveryRefused(PurchasingRuleException exception) => exception.Code switch
    {
        GoodsReceiptOverdeliveryRuleCodes.PolicyInvalid => new(503, exception.Code),
        GoodsReceiptOverdeliveryRuleCodes.PolicyMissing => new(409, exception.Code),
        GoodsReceiptOverdeliveryRuleCodes.SliceUnknown or GoodsReceiptOverdeliveryRuleCodes.SliceStale
            or GoodsReceiptOverdeliveryRuleCodes.SliceConsumed => new(409, exception.Code, [new("deliverySliceId", exception.Code)]),
        PurchasingRuleCodes.AcceptanceExceedsRemaining => new(409, PurchaseAcceptanceParticipantCodes.QuantityExceedsRemaining),
        _ => throw exception,
    };

    /// <summary>
    /// The last approval posts against the order as it is NOW: what came in while the receipt waited may have made its excess larger than
    /// the approver saw. Then nothing posts; the receipt is rejected and submitted again.
    /// </summary>
    private static void RequireStillCovered(PurchaseGoodsReceiptBatchDraft batch, PurchaseOrder order, PurchaseOrderLine line)
    {
        var received = batch.IsPieceBatch ? batch.Labels.Sum(label => (decimal)(label.PieceCount ?? 0)) : batch.ReceivedQuantityKg;
        if (batch.Overdelivery is not { } judgement)
        {
            // Submitted before AG-177: it was never judged, so the rule it was submitted under holds — it fits the remainder.
            if (received > line.RemainingQuantity.Value) throw BatchExceedsRemaining();
            return;
        }

        try
        {
            if (judgement.StillCovers(order, line.Id, Quantity.Of(received, line.Quantity.Unit))) return;
        }
        catch (PurchasingRuleException exception) when (exception.Code != PurchasingRuleCodes.AcceptanceExceedsRemaining)
        {
            throw OverdeliveryRefused(exception);
        }
        catch (PurchasingRuleException)
        {
            throw BatchExceedsRemaining();
        }

        throw judgement.Outcome == GoodsReceiptOverdeliveryOutcome.None ? BatchExceedsRemaining()
            : new PurchasingServiceException(409, PurchaseReceiptOverdeliveryCodesV1.Changed, [new("labels", PurchaseReceiptOverdeliveryCodesV1.Changed)]);
    }

    private static PurchasingServiceException BatchExceedsRemaining() =>
        new(409, PurchaseGoodsReceiptBatchCodesV1.ExceedsRemaining, [new("labels", PurchaseGoodsReceiptBatchCodesV1.ExceedsRemaining)]);

    /// <summary>The validated wire pair; both members are present or absent (the shape check runs first).</summary>
    private static GoodsReceiptSliceLink? SliceLinkOf(Guid? sliceId, string? scheduleVersion) => sliceId is { } id
        ? new(id, long.Parse(scheduleVersion!, NumberStyles.None, CultureInfo.InvariantCulture)) : null;

    private static PurchaseReceiptDeliverySliceOptionV1[] SliceOptions(PurchaseOrder order, Guid lineId)
    {
        var schedule = order.GoodsReceiptScheduleOf(lineId);
        return [.. schedule.Slices.Select((slice, index) =>
        {
            var taken = schedule.ReceivedBySlice.TryGetValue(slice.SliceId, out var value) ? value.Value : 0m;
            return new PurchaseReceiptDeliverySliceOptionV1(slice.SliceId, index + 1, slice.DeliveryDate,
                schedule.Version.ToString(CultureInfo.InvariantCulture), Exact(slice.Quantity.Value), Exact(taken),
                Exact(Math.Max(0m, slice.Quantity.Value - taken)));
        })];
    }
}
