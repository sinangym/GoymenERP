using GoymenERP.Modules.Purchasing.Domain.Orders;
using GoymenERP.Modules.Purchasing.Domain.Quantities;

namespace GoymenERP.Modules.Purchasing.Domain.GoodsReceipts;

/// <summary>AG-177 (ALS-D114): what a receipt above its expected quantity needs before it posts.</summary>
public enum GoodsReceiptOverdeliveryOutcome
{
    /// <summary>Nothing above the expected quantity. A shortage is not an overdelivery and is never refused here.</summary>
    None = 1,

    /// <summary>Kilogram line, up to and including the warning threshold: accepted silently.</summary>
    Silent = 2,

    /// <summary>Kilogram line, above the warning threshold up to and including the approval threshold: accepted with a warning.</summary>
    Warning = 3,

    /// <summary>
    /// Above the approval threshold, or any excess on a line that is not a kilogram line: waits for the separate overdelivery
    /// approval (ALS-D116). No stock moves before it.
    /// </summary>
    ApprovalRequired = 4,
}

/// <summary>Which remaining quantity a receipt is measured against (R18 decision 5).</summary>
public enum GoodsReceiptExpectationBasis
{
    /// <summary>The receipt is linked to a delivery slice: the slice's unfulfilled part.</summary>
    DeliverySlice = 1,

    /// <summary>The receipt names no slice at all: the order line's open remainder.</summary>
    OrderLine = 2,
}

/// <summary>The stable refusal codes of the overdelivery and slice-link rules.</summary>
public static class GoodsReceiptOverdeliveryRuleCodes
{
    /// <summary>ALS-D114 (4): the thresholds are not set in Ayarlar; a kilogram delivery is refused, never defaulted.</summary>
    public const string PolicyMissing = "purchasing_goods_receipt_overdelivery_policy_missing";

    /// <summary>The Ayarlar thresholds are unusable (outside 0..100, too precise, warning above approval, or no version).</summary>
    public const string PolicyInvalid = "purchasing_goods_receipt_overdelivery_policy_invalid";

    /// <summary>The named slice is not in the line's current schedule. Never treated as "no link".</summary>
    public const string SliceUnknown = "purchasing_goods_receipt_slice_unknown";

    /// <summary>The link names an earlier (or later) schedule version. Never treated as "no link".</summary>
    public const string SliceStale = "purchasing_goods_receipt_slice_stale";

    /// <summary>Nothing of the slice is left to receive. Never treated as "no link".</summary>
    public const string SliceConsumed = "purchasing_goods_receipt_slice_consumed";
}

/// <summary>
/// ALS-D114 (3): the Ayarlar thresholds in force when the delivery is entered, with the version that is stored beside the receipt.
/// </summary>
public sealed record GoodsReceiptOverdeliveryPolicy(decimal WarningPercent, decimal ApprovalPercent, long Version)
{
    public bool IsValid => Version >= 1 && WarningPercent <= ApprovalPercent
        && GoodsReceiptKgVariance.IsValidTolerancePercent(WarningPercent)
        && GoodsReceiptKgVariance.IsValidTolerancePercent(ApprovalPercent);
}

/// <summary>A receipt's explicit link to one slice of one recorded schedule version; it is never inferred from date, order or quantity.</summary>
public sealed record GoodsReceiptSliceLink(Guid SliceId, long ScheduleVersion);

/// <summary>The line's current schedule version and what linked receipts already took from each of its slices.</summary>
public sealed record GoodsReceiptSchedule(long Version, IReadOnlyList<PurchaseOrderDeliverySlice> Slices,
    IReadOnlyDictionary<Guid, Quantity> ReceivedBySlice)
{
    /// <summary>The named slice of the current schedule; an unknown or old link is refused with its own code.</summary>
    public PurchaseOrderDeliverySlice Require(GoodsReceiptSliceLink link)
    {
        ArgumentNullException.ThrowIfNull(link);
        if (Slices.Count == 0)
        {
            throw new PurchasingRuleException(GoodsReceiptOverdeliveryRuleCodes.SliceUnknown, "Kabulün bağlı olduğu termin dilimi bulunamadı.");
        }

        if (link.ScheduleVersion != Version)
        {
            throw new PurchasingRuleException(GoodsReceiptOverdeliveryRuleCodes.SliceStale, "Termin dilimi değişti; güncel dilim seçilmelidir.");
        }

        return Slices.SingleOrDefault(candidate => candidate.SliceId == link.SliceId)
            ?? throw new PurchasingRuleException(GoodsReceiptOverdeliveryRuleCodes.SliceUnknown, "Kabulün bağlı olduğu termin dilimi bulunamadı.");
    }
}

/// <summary>The remaining quantities one receipt is measured against.</summary>
public sealed record GoodsReceiptExpectation(GoodsReceiptExpectationBasis Basis, Quantity Expected, Quantity LineRemaining)
{
    /// <summary>
    /// R18 decision 5: a linked receipt expects its slice's remainder, a receipt without any link the open line's remainder. An
    /// unknown, stale or consumed link is refused with its own code.
    /// </summary>
    public static GoodsReceiptExpectation Resolve(Quantity lineRemaining, GoodsReceiptSliceLink? link, GoodsReceiptSchedule? schedule)
    {
        if (link is null)
        {
            return new(GoodsReceiptExpectationBasis.OrderLine, lineRemaining, lineRemaining);
        }

        if (schedule is null)
        {
            throw new PurchasingRuleException(GoodsReceiptOverdeliveryRuleCodes.SliceUnknown, "Kabulün bağlı olduğu termin dilimi bulunamadı.");
        }

        var slice = schedule.Require(link);
        var received = schedule.ReceivedBySlice.TryGetValue(slice.SliceId, out var taken) ? taken : Quantity.Zero(slice.Quantity.Unit);
        if (!slice.Quantity.IsGreaterThan(received))
        {
            throw new PurchasingRuleException(GoodsReceiptOverdeliveryRuleCodes.SliceConsumed, "Termin diliminin teslim alınacak miktarı kalmadı.");
        }

        return new(GoodsReceiptExpectationBasis.DeliverySlice, slice.Quantity.Subtract(received), lineRemaining);
    }

    /// <summary>What <paramref name="received"/> is above the smaller of the two remainders: the excess the outcome was judged on.</summary>
    public Quantity ExcessOf(Quantity received) => Above(received, Expected.IsGreaterThan(LineRemaining) ? LineRemaining : Expected);

    /// <summary>What <paramref name="received"/> is above the order line's own remainder.</summary>
    public Quantity LineExcessOf(Quantity received) => Above(received, LineRemaining);

    private static Quantity Above(Quantity received, Quantity remaining) =>
        received.IsGreaterThan(remaining) ? received.Subtract(remaining) : Quantity.Zero(received.Unit);
}

/// <summary>
/// AG-177 (ALS-D114): the one deterministic overdelivery rule, shared by the single and the bulk receipt. Apart from the KLN-D45 kg
/// variance: neither outcome answers the other. Exact decimal arithmetic without division: excess × 100 ≤ percent × expected.
/// </summary>
public static class GoodsReceiptOverdelivery
{
    private const decimal PercentBase = 100m;

    /// <summary>
    /// Judges <paramref name="received"/> against the expected quantity and, for a linked receipt, also against the line's
    /// remainder, so a slice link never hides an excess over the order line. The stricter outcome holds.
    /// </summary>
    public static GoodsReceiptOverdeliveryOutcome Evaluate(GoodsReceiptExpectation expectation, Quantity received,
        GoodsReceiptOverdeliveryPolicy? policy)
    {
        ArgumentNullException.ThrowIfNull(expectation);
        // Only a kilogram line has thresholds; the smallest excess on any other line needs the approval (ALS-D114 (2)).
        var thresholds = received.Unit == QuantityUnit.Kilogram ? RequirePolicy(policy) : null;
        var basis = Against(expectation.Expected, received, thresholds);
        var line = Against(expectation.LineRemaining, received, thresholds);
        return basis > line ? basis : line;
    }

    /// <summary>
    /// ALS-D114 (4): a kilogram delivery is not recorded without usable thresholds, whether or not it is above the expected quantity.
    /// Another unit uses no threshold, so a missing one does not stop it.
    /// </summary>
    private static GoodsReceiptOverdeliveryPolicy RequirePolicy(GoodsReceiptOverdeliveryPolicy? policy)
    {
        if (policy is null)
        {
            throw new PurchasingRuleException(GoodsReceiptOverdeliveryRuleCodes.PolicyMissing,
                "Fazla teslim eşikleri Ayarlar'da tanımlı değil; kg satırının teslimi kaydedilemez.");
        }

        return policy.IsValid ? policy
            : throw new PurchasingRuleException(GoodsReceiptOverdeliveryRuleCodes.PolicyInvalid, "Ayarlar'daki fazla teslim eşikleri geçersiz.");
    }

    private static GoodsReceiptOverdeliveryOutcome Against(Quantity expected, Quantity received, GoodsReceiptOverdeliveryPolicy? policy)
    {
        if (!received.IsGreaterThan(expected))
        {
            return GoodsReceiptOverdeliveryOutcome.None;
        }

        if (policy is null)
        {
            return GoodsReceiptOverdeliveryOutcome.ApprovalRequired;
        }

        var excess = received.Subtract(expected).Value * PercentBase;
        return excess <= policy.WarningPercent * expected.Value ? GoodsReceiptOverdeliveryOutcome.Silent
            : excess <= policy.ApprovalPercent * expected.Value ? GoodsReceiptOverdeliveryOutcome.Warning
            : GoodsReceiptOverdeliveryOutcome.ApprovalRequired;
    }
}
