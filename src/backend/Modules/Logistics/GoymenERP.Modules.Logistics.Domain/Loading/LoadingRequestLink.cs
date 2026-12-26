namespace GoymenERP.Modules.Logistics.Domain.Loading;

/// <summary>
/// S29 recorded request–shipment link of one loading-instruction line: either the Sales shipment
/// request the line serves (identity only), or the explicit "independent shipment" declaration, or — for a line recorded before
/// the link existed, or a line whose order line had no open request — neither. Never both. Set once when the line is added.
/// </summary>
public readonly record struct LoadingRequestLink
{
    private LoadingRequestLink(Guid? salesShipmentRequestId, bool isIndependentShipment)
    {
        SalesShipmentRequestId = salesShipmentRequestId;
        IsIndependentShipment = isIndependentShipment;
    }

    /// <summary>The Sales shipment request the line serves; null when not linked.</summary>
    public Guid? SalesShipmentRequestId { get; }

    /// <summary>The user declared the line an independent shipment (no request served).</summary>
    public bool IsIndependentShipment { get; }

    /// <summary>Neither linked nor declared independent.</summary>
    public bool IsUnmarked => SalesShipmentRequestId is null && !IsIndependentShipment;

    public static LoadingRequestLink None => default;

    public static LoadingRequestLink Independent => new(null, true);

    public static LoadingRequestLink ToRequest(Guid requestId) => requestId == Guid.Empty
        ? throw new ArgumentException("Kimlik boş olamaz.", nameof(requestId))
        : new LoadingRequestLink(requestId, false);

    /// <summary>Restores a stored pair; both set is a corrupt row.</summary>
    public static LoadingRequestLink Restore(Guid? salesShipmentRequestId, bool isIndependentShipment) =>
        salesShipmentRequestId is { } id
            ? isIndependentShipment ? throw new InvalidOperationException("Talimat satırı hem talebe bağlı hem bağımsız olamaz.") : ToRequest(id)
            : isIndependentShipment ? Independent : None;
}
