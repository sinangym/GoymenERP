using System.Globalization;
using System.Text.Json.Serialization;
using GoymenERP.Modules.Purchasing.Domain.GoodsReceipts;

namespace GoymenERP.Modules.Purchasing.Application.Contracts;

/// <summary>
/// AG-177 (ALS-D114): how a receipt compares with what was expected, as recorded when it was entered. <see cref="Outcome"/> is
/// <c>None</c>, <c>Silent</c>, <c>Warning</c> or <c>ApprovalRequired</c>; <see cref="Basis"/> says whether the chosen delivery slice or the
/// order line's remainder was expected. Quantities are in the order line's unit. The thresholds are the Ayarlar values in force
/// then; they are absent on a line that is not in kilograms, which has none.
/// </summary>
public sealed record PurchaseReceiptOverdeliveryV1(string Outcome, string Basis, string ExpectedQuantity, string ExcessQuantity,
    string OrderLineExcessQuantity,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? DeliverySliceId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? DeliveryScheduleVersion = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? WarningPercent = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ApprovalPercent = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? PolicyVersion = null)
{
    public static PurchaseReceiptOverdeliveryV1? Of(GoodsReceiptOverdeliveryJudgement? judgement) => judgement is null ? null
        : new(judgement.Outcome.ToString(), judgement.Basis.ToString(), Text(judgement.ExpectedQuantity), Text(judgement.ExcessQuantity),
            Text(judgement.LineExcessQuantity), judgement.SliceLink?.SliceId, Text(judgement.SliceLink?.ScheduleVersion),
            judgement.Policy is { } policy ? Text(policy.WarningPercent) : null,
            judgement.Policy is { } thresholds ? Text(thresholds.ApprovalPercent) : null, Text(judgement.Policy?.Version));

    private static string Text(decimal value) => PurchaseAcceptanceParticipantContractV1.FormatQuantity(value);

    private static string? Text(long? value) => value?.ToString(CultureInfo.InvariantCulture);
}

/// <summary>
/// AG-177: one delivery slice of the line's current schedule a receipt may be linked to. The link is always the user's explicit choice
/// of <see cref="SliceId"/> with <see cref="ScheduleVersion"/>; it is never inferred from a date, an order or a quantity.
/// </summary>
public sealed record PurchaseReceiptDeliverySliceOptionV1(Guid SliceId, int SliceNo, DateOnly DeliveryDate, string ScheduleVersion,
    string Quantity, string LinkedReceivedQuantity, string RemainingQuantity);

public static class PurchaseReceiptOverdeliveryCodesV1
{
    /// <summary>
    /// The single receipt needs the overdelivery approval (409): nothing was recorded. The same delivery is submitted as a bulk
    /// receipt with one label, which waits for the approver, so there is one record and one stock entry.
    /// </summary>
    public const string ApprovalRequired = "purchasing_goods_receipt_overdelivery_approval_required";

    /// <summary>More came in on the line or the slice while the receipt waited, so the excess is now above what was submitted (409).</summary>
    public const string Changed = "purchasing_goods_receipt_overdelivery_changed";
}
