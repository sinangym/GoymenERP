using System.Globalization;

namespace GoymenERP.Modules.Sales.Application.Contracts;

// ---- H-8 / YOL-D143 (Sinan, Issue #1189 7873662869): the order's own "hazır" and "açık kalan" -----------------------------------
//
// The Sipariş 360 "Gerçekleşme / İrsaliye" tab shows per order line the SAME two figures the report centre's "Sevkiyat raporu"
// shows (ISalesShipmentReportReadPortV1 + the host's ReportingSalesShipmentSourceV1): the API-41 open-order remainder of the line
// and the allocation owner's active physical allocation kilograms of the line. Nothing is computed a second time: the remainder
// is API-41's own per-order computation and the allocation figures are read with the shared rules below.

/// <summary>
/// The "hazır" (siparişe ayrılan stok, #1189 7871425141 md.2) rules shared by the order read and the report centre's shipment
/// source: one owner answer (<see cref="ISalesOrderAllocationReadPortV1"/>) per order, validated the same way, and one line state.
/// </summary>
public static class SalesOrderReadyAllocationV1
{
    /// <summary>The line holds at least one active physical allocation: its kilograms and count are answered.</summary>
    public const string Allocated = "Allocated";

    /// <summary>The owner holds no active allocation for the line: zero kilograms, zero allocations.</summary>
    public const string None = "None";

    /// <summary>
    /// The owner cannot answer this order in kilograms (it refuses an order with an active base-unit allocation, which its kilogram
    /// contract cannot represent): unknown, never zero.
    /// </summary>
    public const string Unreadable = "Unreadable";

    /// <summary>
    /// The order read only: the owner is not composed, failed, or answered malformed or for another company or order — unknown,
    /// never zero. (The report centre refuses its whole report in this case instead.)
    /// </summary>
    public const string Unavailable = "Unavailable";

    /// <summary>
    /// The owner's answer for <paramref name="orderId"/> per order line, or null when it is malformed: null, another company or
    /// order, a null line list or line, an empty line id, a listed line without an active allocation (count below one or
    /// kilograms not above zero — a line the owner holds none for is absent) or a line listed twice.
    /// </summary>
    public static IReadOnlyDictionary<Guid, SalesOrderLineAllocationV1>? Lines(SalesOrderAllocationReadAnswerV1? held, Guid companyId,
        Guid orderId)
    {
        if (held is null || held.CompanyId != companyId || held.OrderId != orderId || held.Lines is null
            || held.Lines.Any(line => line is null || line.OrderLineId == Guid.Empty || line.ActiveCount < 1 || line.ActiveRemainingKg <= 0m)
            || held.Lines.Select(line => line.OrderLineId).Distinct().Count() != held.Lines.Count)
        {
            return null;
        }

        return held.Lines.ToDictionary(line => line.OrderLineId);
    }

    /// <summary>
    /// One line's state: <see cref="Unreadable"/> when the order could not be answered in kilograms (<paramref name="order"/> null),
    /// else <see cref="Allocated"/> with the exact kilograms (invariant text, never rounded) and count, else <see cref="None"/> ("0", 0).
    /// </summary>
    public static (string State, string? Kg, int? Count) Line(IReadOnlyDictionary<Guid, SalesOrderLineAllocationV1>? order, Guid lineId) =>
        order is null ? (Unreadable, null, null)
        : order.TryGetValue(lineId, out var held)
            ? (Allocated, held.ActiveRemainingKg.ToString("0.############################", CultureInfo.InvariantCulture), held.ActiveCount)
            : (None, "0", 0);
}

/// <summary>The API-41 state of one order line's open remainder in <see cref="SalesDraftLineShipmentStatusV1"/>.</summary>
public static class SalesDraftShipmentRemainingStatesV1
{
    /// <summary>
    /// API-41 measured the line: <c>remaining</c> is its open remainder in the line's order unit — "0" when API-41 leaves it out of
    /// the open-order report (shipped in full, completed within the SAT-D5 tolerance, closed with a shortfall, nothing accepted).
    /// </summary>
    public const string Measured = "Measured";

    /// <summary>API-41 could not measure the line (<c>unmeasuredReason</c>): no number, never zero.</summary>
    public const string Unmeasured = "Unmeasured";

    /// <summary>
    /// The order is not in the open-order report's scope (not in the open state, or never internally approved): it has no open
    /// remainder to ship and no number is answered.
    /// </summary>
    public const string NotOpen = "NotOpen";
}

/// <summary>
/// One order line: the API-41 open remainder ("açık kalan, sevk edilecek") in the line's order unit and the allocation owner's
/// active physical allocation ("hazır") in kilograms — the Sevkiyat raporu's own two figures for this line.
/// <c>remaining</c> is set only with <see cref="SalesDraftShipmentRemainingStatesV1.Measured"/>; <c>unmeasuredReason</c> (an API-41
/// <see cref="SalesOpenOrderUnmeasuredReasonView"/> name) only with <see cref="SalesDraftShipmentRemainingStatesV1.Unmeasured"/>.
/// <c>readyKg</c> and <c>readyCount</c> are set with <see cref="SalesOrderReadyAllocationV1.Allocated"/> and
/// <see cref="SalesOrderReadyAllocationV1.None"/> ("0", 0) and are null otherwise. Units are never converted or added.
/// </summary>
public sealed record SalesDraftLineShipmentStatusV1(
    Guid LineId,
    int LineNo,
    Guid OrderUnitId,
    string UnitCode,
    string RemainingState,
    string? Remaining,
    string? UnmeasuredReason,
    string ReadyState,
    string? ReadyKg,
    int? ReadyCount);

/// <summary>
/// GET …/{id}/shipment-status — every current line of the order once, in line order, under the draft read. Read afresh on every
/// request; nothing is stored or written. <c>draftVersion</c> is the concurrency version the lines were read against.
/// </summary>
public sealed record SalesOrderDraftShipmentStatusResponse(string DraftVersion, IReadOnlyList<SalesDraftLineShipmentStatusV1> Lines);
