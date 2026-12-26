using GoymenERP.Modules.Logistics.Domain.Quantities;

namespace GoymenERP.Modules.Logistics.Domain.Loading;

/// <summary>
/// One product line of a loading instruction with its four separate shares (§7.4): instructed,
/// loaded, shipped, delivered. Each later share is a sub-share of the one before it, so the
/// differences (remaining to load, loaded-not-shipped, shipped-not-delivered) are always
/// non-negative and nothing is counted twice.
/// <para>
/// Every share bound is decided by <see cref="LoadingInstruction"/>; the checks in this class are a
/// second, defensive guard and report <see cref="LogisticsRuleCodes.InternalInvariant"/> so they
/// are never mistaken for the aggregate's rule.
/// </para>
/// </summary>
public sealed class LoadingInstructionLine
{
    internal LoadingInstructionLine(Guid id, SourceOrderLineRef source, Guid productId, Guid unitId, Guid? allocationId, Quantity instructed,
        LoadingRequestLink requestLink = default)
    {
        Id = id;
        RequestLink = requestLink;
        Source = source;
        ProductId = productId;
        UnitId = unitId;
        AllocationId = allocationId;
        InstructedQuantity = instructed;
        ApprovedPlanExcessQuantity = Quantity.Zero(instructed.Unit);
        ToleratedWeighingExcessQuantity = Quantity.Zero(instructed.Unit);
        LoadedQuantity = Quantity.Zero(instructed.Unit);
        ShippedQuantity = Quantity.Zero(instructed.Unit);
        DeliveredQuantity = Quantity.Zero(instructed.Unit);
    }

    public Guid Id { get; }

    /// <summary>The sales order line this loading serves: order, line and revision (Sales identities only; §5 source identity; LOG-4 D4).</summary>
    public SourceOrderLineRef Source { get; }

    /// <summary>The sales order line's id (the binding's line member, kept for readers of LOG-1..3).</summary>
    public Guid SourceOrderLineId => Source.LineId;

    public Guid ProductId { get; }

    /// <summary>The Settings unit this line is in (identity only).</summary>
    public Guid UnitId { get; }

    /// <summary>
    /// The Inventory allocation this loading draws from, identity only; null while no allocation is bound to the line.
    /// The binding comes with INV-AL-1 and shipment consumes it in LOG-5 (D3); whether a load without one is allowed
    /// is not decided here.
    /// </summary>
    public Guid? AllocationId { get; }

    /// <summary>
    /// S29 recorded link: the Sales shipment request this line was opened for, or the explicit
    /// "independent shipment" declaration, fixed when the line is added and never changed. A line recorded before the link existed
    /// carries neither (<see cref="LoadingRequestLink.IsUnmarked"/>): Sales counts its shipment as independent.
    /// </summary>
    public LoadingRequestLink RequestLink { get; }

    public Quantity InstructedQuantity { get; }
    public Quantity ApprovedPlanExcessQuantity { get; private set; }
    /// <summary>Only the owner restores the sum of independently approved exception caps; no plan change or version step.</summary>
    /// <summary>SAT-D319: kilograms above the instruction that a real weighing loaded inside the tolerance, without an approval.</summary>
    public Quantity ToleratedWeighingExcessQuantity { get; private set; }

    public void RestoreToleratedWeighingExcess(Quantity tolerated)
    {
        if (tolerated.Value < ToleratedWeighingExcessQuantity.Value) throw new InvalidOperationException("Tolerated capacity cannot decrease.");
        ToleratedWeighingExcessQuantity = tolerated;
    }

    /// <summary>
    /// The weighing tolerance: a kilogram line with no approved exception may pass its instruction by less than
    /// <paramref name="approvalPercent"/> percent of it; at that percent or above nothing is added and the approval path stays.
    /// </summary>
    internal void Tolerate(Quantity loading, decimal approvalPercent)
    {
        var over = LoadedQuantity.Value + loading.Value - InstructedQuantity.Value;
        if (InstructedQuantity.Unit == QuantityUnit.Kilogram && loading.Unit == QuantityUnit.Kilogram
            && ApprovedPlanExcessQuantity.IsZero && over > ToleratedWeighingExcessQuantity.Value
            && over * 100m < approvalPercent * InstructedQuantity.Value)
        {
            ToleratedWeighingExcessQuantity = Quantity.Of(over, QuantityUnit.Kilogram);
        }
    }

    public void RestoreApprovedPlanExcessCapacity(Quantity approved)
    {
        InstructedQuantity.RequireSameUnit(approved);
        if (approved.Value < ApprovedPlanExcessQuantity.Value) throw new InvalidOperationException("Approved capacity cannot decrease.");
        ApprovedPlanExcessQuantity = approved;
    }
    public Quantity LoadedQuantity { get; private set; }
    public Quantity ShippedQuantity { get; private set; }
    public Quantity DeliveredQuantity { get; private set; }
    public bool IsBlocked { get; private set; }

    public Quantity RemainingToLoad => Capacity.Subtract(LoadedQuantity);

    private Quantity Capacity => InstructedQuantity.Add(ApprovedPlanExcessQuantity).Add(ToleratedWeighingExcessQuantity);

    /// <summary>Loaded but not yet definitely shipped (§13: the 200 kg that stays visible).</summary>
    public Quantity LoadedNotShipped => LoadedQuantity.Subtract(ShippedQuantity);

    public Quantity ShippedNotDelivered => ShippedQuantity.Subtract(DeliveredQuantity);

    internal void SetBlocked(bool blocked) => IsBlocked = blocked;

    internal void AddLoaded(Quantity loaded)
    {
        var next = LoadedQuantity.Add(loaded);
        if (next.IsGreaterThan(Capacity))
        {
            throw new LogisticsRuleException(LogisticsRuleCodes.InternalInvariant, "İç tutarsızlık: yüklenen pay talimatı aşıyor.");
        }

        LoadedQuantity = next;
    }

    internal void AddShipped(Quantity shipped)
    {
        var next = ShippedQuantity.Add(shipped);
        if (next.IsGreaterThan(LoadedQuantity))
        {
            throw new LogisticsRuleException(LogisticsRuleCodes.InternalInvariant, "İç tutarsızlık: sevk edilen pay yüklenen payı aşıyor.");
        }

        ShippedQuantity = next;
    }

    /// <summary>AG-081: gives back one whole cancelled shipment share.</summary>
    internal void RemoveShipped(Quantity cancelled)
    {
        var next = ShippedQuantity.Subtract(cancelled);
        if (DeliveredQuantity.IsGreaterThan(next))
        {
            throw new LogisticsRuleException(LogisticsRuleCodes.ShipmentCancelDelivered, "Teslimi kaydedilmiş sevk iptal edilemez.");
        }

        ShippedQuantity = next;
    }

    internal void AddDelivered(Quantity delivered)
    {
        var next = DeliveredQuantity.Add(delivered);
        if (next.IsGreaterThan(ShippedQuantity))
        {
            throw new LogisticsRuleException(LogisticsRuleCodes.InternalInvariant, "İç tutarsızlık: teslim edilen pay sevk edilen payı aşıyor.");
        }

        DeliveredQuantity = next;
    }
}
