using System.Globalization;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Modules.Sales.Application.Contracts;

// ---- H-8 / YOL-D143 (Sinan, Issue #1189 7873662869): the order's own "hazır" and "açık kalan" -----------------------------------
//
// The Sipariş 360 "Gerçekleşme / İrsaliye" tab shows per order line the SAME two figures the report centre's "Sevkiyat raporu"
// shows (ISalesShipmentReportReadPortV1 + the host's ReportingSalesShipmentSourceV1): the API-41 open-order remainder of the line
// and the allocation owner's active physical allocation of the line (S17: in its own unit). Nothing is computed a second time: the remainder
// is API-41's own per-order computation and the allocation figures are read with the shared rules below.

// S17 (Sinan, 20 Dec 2026, KARARLAR.md on claude/pano-kararlar-20261219 @ 3fa2db1f): "Hazır miktar tahsisin kendi birimiyle
// gösterilir; adet, metre ve kg ayrı kalır, birimler toplanmaz." The "hazır" figure is the allocation owner's V3 answer
// (ISalesOrderAllocationReadPortV3): per line one entry per unit — kilograms as before, each base unit (adet, metre…) in its own
// unit with the Settings unit code. Nothing is converted and no two units are added together.

/// <summary>
/// The "hazır" (siparişe ayrılan stok, #1189 7871425141 md.2) rules shared by the order read and the report centre's shipment
/// source: one owner answer (<see cref="ISalesOrderAllocationReadPortV3"/>) per order, validated the same way, every unit named by
/// Settings (<see cref="ISettingsUnitIdentityCatalogV1"/>), and one line state. S17: per line a list of (unit, quantity, count) —
/// never converted, never summed across units.
/// </summary>
public static class SalesOrderReadyAllocationV1
{
    /// <summary>The line holds at least one active physical allocation: its quantity and count per unit are answered.</summary>
    public const string Allocated = "Allocated";

    /// <summary>The owner holds no active physical allocation for the line: an empty list.</summary>
    public const string None = "None";

    /// <summary>
    /// The owner's answer for the order cannot be stated per unit: the owner refuses the order (a stored allocation it cannot state
    /// per line and unit), or Settings does not know one of its units. Unknown, never zero.
    /// </summary>
    public const string Unreadable = "Unreadable";

    /// <summary>
    /// The order read only: the owner or the Settings unit names are not composed, failed, or the owner answered malformed or for
    /// another company or order — unknown, never zero. (The report centre refuses its whole report in this case instead.)
    /// </summary>
    public const string Unavailable = "Unavailable";

    /// <summary>
    /// The owner's answer for <paramref name="orderId"/>, or null when it is malformed: null, another company or order, a null line
    /// list or line, an empty line or unit id, an entry without an active allocation (count below one or quantity not above zero —
    /// a line the owner holds none for is absent) or a (line, unit) listed twice.
    /// </summary>
    public static IReadOnlyList<SalesOrderLineAllocationV3>? Validate(SalesOrderAllocationReadAnswerV3? held, Guid companyId, Guid orderId)
    {
        if (held is null || held.CompanyId != companyId || held.OrderId != orderId || held.Lines is null
            || held.Lines.Any(line => line is null || line.OrderLineId == Guid.Empty || line.UnitId == Guid.Empty || line.ActiveCount < 1
                || line.ActiveQuantity <= 0m)
            || held.Lines.Select(line => (line.OrderLineId, line.UnitId)).Distinct().Count() != held.Lines.Count)
        {
            return null;
        }

        return held.Lines;
    }

    /// <summary>
    /// Every entry of a validated answer named by Settings, per order line: kilograms first, then the other units by code (ordinal).
    /// Null when Settings does not know one of the units, or answers another unit or a blank code (the order is then
    /// <see cref="Unreadable"/>). A Settings failure is not caught here (the caller decides; never a guessed code).
    /// </summary>
    public static async Task<IReadOnlyDictionary<Guid, IReadOnlyList<SalesOrderReadyQuantityV1>>?> NameAsync(
        IReadOnlyList<SalesOrderLineAllocationV3> lines, ISettingsUnitIdentityCatalogV1 units, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(units);
        var named = new Dictionary<Guid, UnitIdentityV1>();
        foreach (var unitId in lines.Select(line => line.UnitId).Distinct())
        {
            var identity = await units.ReadAsync(unitId, cancellationToken);
            if (identity is null || identity.UnitId != unitId || string.IsNullOrWhiteSpace(identity.Code) || identity.Code.Trim() != identity.Code)
            {
                return null;
            }

            named[unitId] = identity;
        }

        return lines.GroupBy(line => line.OrderLineId).ToDictionary(group => group.Key, group => (IReadOnlyList<SalesOrderReadyQuantityV1>)
            [.. group.Select(line => new SalesOrderReadyQuantityV1(line.UnitId, named[line.UnitId].Code, named[line.UnitId].IsKilogram,
                    line.ActiveQuantity.ToString("0.############################", CultureInfo.InvariantCulture), line.ActiveCount))
                .OrderByDescending(quantity => quantity.IsKilogram).ThenBy(quantity => quantity.UnitCode, StringComparer.Ordinal)]);
    }

    /// <summary>
    /// One line's state: <see cref="Unreadable"/> (no list) when the order could not be stated per unit (<paramref name="order"/>
    /// null), else <see cref="Allocated"/> with its quantities per unit (exact invariant text, never rounded), else
    /// <see cref="None"/> (an empty list).
    /// </summary>
    public static (string State, IReadOnlyList<SalesOrderReadyQuantityV1>? Ready) Line(
        IReadOnlyDictionary<Guid, IReadOnlyList<SalesOrderReadyQuantityV1>>? order, Guid lineId) =>
        order is null ? (Unreadable, null)
        : order.TryGetValue(lineId, out var held) ? (Allocated, held)
        : (None, []);
}

/// <summary>
/// S17: one unit of a line's "hazır" — the active physical allocations in that unit: the Settings unit id and code, whether it is
/// the kilogram, the exact quantity they still hold (invariant text, never rounded or converted) and how many allocations hold it.
/// </summary>
public sealed record SalesOrderReadyQuantityV1(Guid UnitId, string UnitCode, bool IsKilogram, string Quantity, int Count);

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
/// active physical allocation ("hazır") in the allocation's own unit — the Sevkiyat raporu's own two figures for this line.
/// <c>remaining</c> is set only with <see cref="SalesDraftShipmentRemainingStatesV1.Measured"/>; <c>unmeasuredReason</c> (an API-41
/// <see cref="SalesOpenOrderUnmeasuredReasonView"/> name) only with <see cref="SalesDraftShipmentRemainingStatesV1.Unmeasured"/>.
/// S17: <c>ready</c> lists one entry per unit with <see cref="SalesOrderReadyAllocationV1.Allocated"/> (kilograms first, then by
/// unit code), is empty with <see cref="SalesOrderReadyAllocationV1.None"/> and null otherwise. Units are never converted or added.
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
    IReadOnlyList<SalesDraftLineReadyQuantityV1>? Ready);

/// <summary>
/// S17: one unit of a line's "hazır": the Settings unit id and code, the exact quantity the active physical allocations still hold
/// in that unit (invariant decimal text, never rounded or converted) and how many allocations hold it.
/// </summary>
public sealed record SalesDraftLineReadyQuantityV1(Guid UnitId, string UnitCode, string Quantity, int Count);

/// <summary>
/// GET …/{id}/shipment-status — every current line of the order once, in line order, under the draft read. Read afresh on every
/// request; nothing is stored or written. <c>draftVersion</c> is the concurrency version the lines were read against.
/// </summary>
public sealed record SalesOrderDraftShipmentStatusResponse(string DraftVersion, IReadOnlyList<SalesDraftLineShipmentStatusV1> Lines);
