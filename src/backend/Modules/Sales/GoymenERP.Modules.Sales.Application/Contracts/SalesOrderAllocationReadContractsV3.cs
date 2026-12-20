namespace GoymenERP.Modules.Sales.Application.Contracts;

// ---- S17 (Sinan, 20 Dec 2026, KARARLAR.md on claude/pano-kararlar-20261219 @ 3fa2db1f): "Hazır miktar tahsisin kendi birimiyle
// gösterilir; adet, metre ve kg ayrı kalır, birimler toplanmaz." -----------------------------------------------------------------
//
// V1 (ISalesOrderAllocationReadPortV1) answers the PHYSICAL allocations in kilograms only and refuses an order holding an active
// base-unit (piece, metre…) allocation, which its kilogram contract cannot represent. V2 adds the future supply kind, still with the
// physical kind in kilograms. V3 answers every ACTIVE PHYSICAL allocation of a Sales order line in the allocation's OWN unit: the
// kilogram allocations in kilograms (the V1 figure) and each base-unit allocation in its own unit, one entry per (line, unit). Units
// are never converted and never added together. V1 and V2 stay registered and unchanged for their callers.

/// <summary>
/// S17: the Sales-declared read the ALLOCATION OWNER (Inventory) answers with the ACTIVE PHYSICAL allocations it records against the
/// lines of a Sales order, per line and per unit. Same rules as <see cref="ISalesOrderAllocationReadPortV1"/>: registered by the
/// owner in its own module, no authority (the Sales caller fences its own name before and after asking), the caller's
/// server-resolved company only, creates nothing. A future supply allocation is not physical and is not part of this answer.
/// </summary>
public interface ISalesOrderAllocationReadPortV3
{
    /// <summary>
    /// The owner's ACTIVE physical allocations of every line of <paramref name="orderId"/> in the context company, one entry per
    /// (order line, unit): the kilogram allocations under the Settings kilogram identity, each base-unit allocation under its own
    /// unit id. A line the owner holds none for has no entry. An unknown order answers an empty list. A stored state the owner
    /// cannot state per line and unit (for example a base-unit allocation without its line) is refused with
    /// <see cref="InvalidOperationException"/>, never answered partly.
    /// </summary>
    Task<SalesOrderAllocationReadAnswerV3> ReadOrderAllocationsAsync(Guid orderId, CancellationToken cancellationToken = default);
}

/// <summary>The allocation owner's V3 answer for one Sales order in the context company.</summary>
public sealed record SalesOrderAllocationReadAnswerV3(Guid CompanyId, Guid OrderId, IReadOnlyList<SalesOrderLineAllocationV3> Lines);

/// <summary>
/// One Sales order line's ACTIVE physical allocations in one unit: their count and the exact quantity they still hold in that unit
/// (Ö2, never rounded). <paramref name="UnitId"/> is a Settings unit identity (the kilogram identity for kilogram allocations).
/// </summary>
public sealed record SalesOrderLineAllocationV3(Guid OrderLineId, Guid UnitId, int ActiveCount, decimal ActiveQuantity);
