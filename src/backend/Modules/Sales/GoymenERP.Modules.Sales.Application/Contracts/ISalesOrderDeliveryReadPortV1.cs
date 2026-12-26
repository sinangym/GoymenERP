namespace GoymenERP.Modules.Sales.Application.Contracts;

/// <summary>
/// AT-024 ("Kısmi teslimat sipariş kalanını doğru tutar"): the Sales-declared read port the DELIVERY OWNER answers —
/// Logistics, which records definite shipments and deliveries against the Sales order line its loading-instruction line
/// is bound to (LOG-4 D4, LOG-5). Sales never reads another module's tables; the owner implements this port over its own
/// company-filtered store and registers it in its own module (the <see cref="ISalesOrderLineReferencePortV1"/> shape in
/// the other direction). Until an owner registers it, the Sales read answers 503, never an assumed zero.
/// <para>
/// The port carries NO authority (LOG-4 D6): the consumer (the Sales draft read) measures its own name before and after
/// asking. It reads under the caller's server-resolved company only — another company's records are invisible, never a
/// 403 — and it CREATES NOTHING: no attempt, audit, share or version effect. The quantities are the owner's recorded
/// totals: a replayed command (same key) or a repeated delivery id never produced a second share, so it is never counted
/// twice.
/// </para>
/// </summary>
public interface ISalesOrderDeliveryReadPortV1
{
    /// <summary>
    /// The owner's recorded shipped and delivered totals of every line of <paramref name="orderId"/> in the context
    /// company, grouped by the Sales order line and the unit it was recorded in. A line the owner holds nothing for is
    /// absent (the consumer reads that as zero). An unknown order answers an empty list.
    /// </summary>
    Task<SalesOrderDeliveryReadAnswerV1> ReadOrderDeliveriesAsync(Guid orderId, CancellationToken cancellationToken = default);

    /// <summary>
    /// API-41: the same answer for several orders in one read — one <see cref="SalesOrderDeliveryReadAnswerV1"/> per requested
    /// order (an order the owner holds nothing for answers an empty list), at most <see cref="MaximumBatchSize"/> orders. The
    /// default asks <see cref="ReadOrderDeliveriesAsync"/> order by order; the owner may answer the batch in one statement. Same
    /// rules: no authority, the caller's company only, nothing created.
    /// </summary>
    async Task<IReadOnlyList<SalesOrderDeliveryReadAnswerV1>> ReadOrdersDeliveriesAsync(IReadOnlyCollection<Guid> orderIds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(orderIds);
        if (orderIds.Count > MaximumBatchSize)
        {
            throw new ArgumentOutOfRangeException(nameof(orderIds), $"En fazla {MaximumBatchSize} sipariş birlikte okunur.");
        }

        var answers = new List<SalesOrderDeliveryReadAnswerV1>(orderIds.Count);
        foreach (var orderId in orderIds.Distinct())
        {
            answers.Add(await ReadOrderDeliveriesAsync(orderId, cancellationToken));
        }

        return answers;
    }

    /// <summary>The most orders one <see cref="ReadOrdersDeliveriesAsync"/> reads.</summary>
    const int MaximumBatchSize = 100;
}

/// <summary>The owner's answer for one Sales order in the context company.</summary>
public sealed record SalesOrderDeliveryReadAnswerV1(Guid CompanyId, Guid OrderId, IReadOnlyList<SalesOrderLineDeliveryV1> Lines);

/// <summary>
/// One Sales order line's recorded totals in one unit, exact (Ö2: kilograms ≤ 3 decimals, pieces whole; never rounded):
/// <paramref name="ShippedQuantity"/> — definitely shipped (the stock left); <paramref name="DeliveredQuantity"/> —
/// delivered to the customer, always bound to a recorded shipment, so never more than shipped.
/// <para>
/// <paramref name="ShippedBy"/> (SAT-D216, EK37: "sevki yapan kişi kendi fazla tesliminin onayını veremez"): the actors who
/// recorded the definite shipments counted in <paramref name="ShippedQuantity"/>, when the owner names them; <c>null</c> means
/// the owner does not name them, and the Sales over-delivery approval then cannot tell the shipper from the approver and refuses
/// (fail-closed). The Logistics owner fills it from the actor recorded on each shipment share (B-33); a counted shipment recorded before that
/// column existed has no actor and leaves it <c>null</c> (never back-filled), so those orders also refuse fail-closed.
/// </para>
/// </summary>
/// <para>
/// <paramref name="ShippedByRequest"/>: the part of <paramref name="ShippedQuantity"/>
/// shipped on instruction lines opened for each Sales shipment request (same unit); <c>null</c> = the owner does not name links, and
/// Sales then counts the whole shipped quantity as independent (no request is served, so no share is released on a guess).
/// <paramref name="UnmarkedShippedQuantity"/>: the part shipped on lines recorded with neither a link nor the independent declaration
/// (lines older than the link); <c>null</c> = not told. Both only add to the answer; the totals stay as they were.
/// </para>
public sealed record SalesOrderLineDeliveryV1(Guid OrderLineId, Guid UnitId, decimal ShippedQuantity, decimal DeliveredQuantity,
    IReadOnlyList<string>? ShippedBy = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<SalesShipmentRequestShippedV1>? ShippedByRequest = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    decimal? UnmarkedShippedQuantity = null);

/// <summary>S29: the definitely shipped quantity of the lines linked to one Sales shipment request (the order line's unit row).</summary>
public sealed record SalesShipmentRequestShippedV1(Guid RequestId, decimal ShippedQuantity);
