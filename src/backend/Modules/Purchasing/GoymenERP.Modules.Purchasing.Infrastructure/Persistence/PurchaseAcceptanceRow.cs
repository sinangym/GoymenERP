namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

internal sealed class PurchaseAcceptanceRow : IPurchasingTenantRow
{
    public Guid AcceptanceId { get; set; }

    public Guid CompanyId { get; set; }

    public Guid OrderId { get; set; }

    public Guid LineId { get; set; }

    public decimal Quantity { get; set; }

    /// <summary>AK-3 (ALS-D119/ALS-D121): the weighed kilograms of a piece-line acceptance; null on a kilogram line and on older rows.</summary>
    public decimal? MeasuredQuantityKg { get; set; }

    /// <summary>
    /// AG-177 (R18 decision 5): the delivery slice this receipt was explicitly linked to and the order version of the schedule it was
    /// taken from; both or neither. With a null <see cref="OverdeliveryOutcome"/> on a row older than AG-177 the link is unknown,
    /// never inferred.
    /// </summary>
    public Guid? DeliverySliceId { get; set; }
    public long? DeliveryScheduleVersion { get; set; }

    /// <summary>
    /// AG-177 (ALS-D114): how the receipt (for a bulk receipt, the whole batch) was judged when it was entered — the expected quantity,
    /// the outcome and, on a kilogram line, the Ayarlar thresholds with their version. Null on older rows and on a correction.
    /// </summary>
    public int? OverdeliveryOutcome { get; set; }
    public decimal? OverdeliveryExpectedQuantity { get; set; }
    public decimal? OverdeliveryWarningPercent { get; set; }
    public decimal? OverdeliveryApprovalPercent { get; set; }
    public long? OverdeliveryPolicyVersion { get; set; }

    /// <summary>AG-177: the part of <see cref="Quantity"/> above the line's remainder at that moment; null on older rows (none was possible).</summary>
    public decimal? LineExcessQuantity { get; set; }

    public long OrderVersionAfter { get; set; }

    public DateTimeOffset RecordedAtUtc { get; set; }

    public required string IdempotencyKeyHash { get; set; }

    public required string RequestHash { get; set; }

    public required string ActorId { get; set; }

    public required string CorrelationId { get; set; }

    public required string ResultJson { get; set; }
}
