namespace GoymenERP.Modules.Inventory.Domain.Costing;

/// <summary>The two positions a transfer leaves behind.</summary>
public sealed record AverageCostTransferResult(AverageCostPosition Source, AverageCostPosition Target);

/// <summary>The two positions a transfer dispatch cancellation leaves behind (KLN-D64).</summary>
public sealed record AverageCostTransferDispatchCancelResult(AverageCostPosition DispatchedTo, AverageCostPosition Source);

/// <summary>
/// KLN-D90: the cost of a transfer receipt shortage (the KLN-D21 fire). <see cref="UnitCostPerKg"/> is the dispatch unit
/// cost; <see cref="Value"/> is <c>QuantityKg · UnitCostPerKg</c>, unrounded (the posting's rounding belongs to the
/// Finance accounting-entry spec). Both are <c>null</c> when the dispatch cost is unknown: nothing is guessed.
/// </summary>
public sealed record AverageCostTransferShortageValuation(decimal QuantityKg, decimal? UnitCostPerKg, decimal? Value)
{
    /// <summary>True when the dispatch unit cost is known and the shortage carries a value.</summary>
    public bool IsKnown => Value is not null;
}

/// <summary>
/// The deterministic moving-average purchase cost core (SAT-D256…SAT-D258, SAT-D262, SAT-D265). One calculator, no screen
/// or caller re-implements it. Pure: no clock, no storage, no company or role. The key of a position (company, location,
/// product) lives in the ledger; this core only computes the next state of one position.
/// <list type="bullet">
/// <item>A purchase receipt with a positive cost recalculates: <c>round4((q·a + Δ·c) / (q + Δ))</c>, rounded once, AwayFromZero.</item>
/// <item>An issue keeps the average and lowers the quantity; below zero is unreadable, never negative.</item>
/// <item>A transfer enters the target at the SOURCE average (the target's own average then blends as a receipt).</item>
/// <item>A cancelled transfer dispatch returns to the source at the unit cost used at dispatch, never at the source's
/// average at cancel time (KLN-D64 (1)).</item>
/// <item>A transfer receipt shortage (fire) is valued at the dispatch unit cost, never at the average at receipt time
/// (KLN-D90, <see cref="ValueTransferReceiptShortage"/>).</item>
/// <item>A production receipt never enters the average: the position becomes unreadable (mixed source is OPEN).</item>
/// <item>Additional (landed) cost never enters the average in v1 (SAT-D302 (1)). The receipt entering at its own purchase
/// price, with <see cref="AverageCostMovement.AdditionalCostPerStockKg"/> kept outside the figure, is the implementation
/// reading of that decision (reversible).</item>
/// <item>Stock never goes below zero (SAT-D318 (1)) and no recovery-from-negative formula is written (SAT-D323 (2)): an
/// issue that would breach this answers <see cref="AverageCostUnreadableReason.NegativeStock"/>, fail-closed (the decision
/// file's author reading; see that reason). Unit conversion is decided (SAT-D298) but not implemented in this core yet: it
/// answers <see cref="AverageCostStatus.Unreadable"/> with its <see cref="AverageCostUnreadableReason"/>; nothing is guessed.
/// A foreign-currency cost (BS-1) is converted to TL before this core with the supplier invoice's official rate (the
/// application's rate resolver); while that rate is not recorded the cost arrives as foreign and the position answers
/// <see cref="AverageCostUnreadableReason.ForeignCurrency"/>, sticky, with no provisional rate.</item>
/// <item>SAT-D303: a customer return enters at the original issue's unit cost and blends like a receipt.</item>
/// <item>SAT-D306: a purchase return leaves at the original purchase line's unit cost:
/// <c>round4((q·a − Δ·c) / (q − Δ))</c>. A residual value at zero stock, or a non-positive remaining value, would need a
/// cost-difference record whose posting is not specified: the position is unreadable
/// (<see cref="AverageCostUnreadableReason.Return"/>), fail-closed, never a negative or invented average. SAT-D371:
/// <see cref="PurchaseReturnLeavesCostDifference"/> lets the exit refuse such a return before it is staged.</item>
/// <item>SAT-D304: an approved opening cost seeds a position the ledger never tracked (<see cref="ApplyOpeningCost"/>).</item>
/// </list>
/// A position never seen by the ledger is <c>null</c> (it reads as NoSource). A position that falls to exactly zero keeps
/// its last average as a readable value (Sinan 2026-11-11). A zero unit cost is "cost unknown": the receipt makes the
/// position <see cref="AverageCostStatus.Unreadable"/> (<see cref="AverageCostUnreadableReason.ZeroCostReceipt"/>).
/// </summary>
public static class AverageCostCalculator
{
    /// <summary>Restores the value of a previously Known movement, including the approved zero stock residual. A new
    /// zero-priced purchase receipt still follows Apply/ZeroCostReceipt; a recorded zero is never an unknown price.</summary>
    public static AverageCostPosition RestoreKnownMovementValue(AverageCostPosition? current, decimal stockOnHandBeforeKg,
        decimal quantityKg, ExactCostRatio knownValue)
    {
        current?.RequireLegacy();
        ArgumentNullException.ThrowIfNull(knownValue);
        if (quantityKg <= 0m || stockOnHandBeforeKg < 0m || knownValue.Sign < 0) throw new ArgumentOutOfRangeException(nameof(quantityKg));
        if (current?.Status == AverageCostStatus.Unreadable) return current;
        if ((current?.QuantityKg ?? 0m) != stockOnHandBeforeKg)
            return AverageCostPosition.Unreadable(AverageCostUnreadableReason.LedgerStockMismatch);
        var totalKg = stockOnHandBeforeKg + quantityKg;
        var total = ExactCostRatio.Of(stockOnHandBeforeKg).Multiply(current?.AverageCostPerKg ?? 0m).Add(knownValue);
        return AverageCostPosition.Known(totalKg, total.Divide(totalKg).Round(AverageCostPrecision.InternalScale));
    }

    /// <summary>Reverses an immutable effect actually written to the rounded pool. That effect is signed: a valid positive
    /// receipt may lower the total rounded pool value. It is not an economic unit price and may be zero or negative.</summary>
    public static AverageCostPosition ReverseRecordedPoolEffect(AverageCostPosition current, decimal stockOnHandBeforeKg,
        decimal quantityKg, ExactCostRatio recordedValueEffect)
    {
        ArgumentNullException.ThrowIfNull(current);
        current.RequireLegacy();
        ArgumentNullException.ThrowIfNull(recordedValueEffect);
        if (quantityKg <= 0m || stockOnHandBeforeKg < 0m) throw new ArgumentOutOfRangeException(nameof(quantityKg));
        if (current.Status == AverageCostStatus.Unreadable) return current;
        if (current.QuantityKg != stockOnHandBeforeKg)
            return AverageCostPosition.Unreadable(AverageCostUnreadableReason.LedgerStockMismatch);
        if (quantityKg > stockOnHandBeforeKg) return AverageCostPosition.Unreadable(AverageCostUnreadableReason.NegativeStock);
        var remainingKg = stockOnHandBeforeKg - quantityKg;
        var remainingValue = ExactCostRatio.Of(stockOnHandBeforeKg).Multiply(current.AverageCostPerKg!.Value).Subtract(recordedValueEffect);
        if (remainingValue.Sign < 0 || remainingKg == 0m && remainingValue.Sign != 0)
            return AverageCostPosition.Unreadable(AverageCostUnreadableReason.Return);
        return AverageCostPosition.Known(remainingKg, remainingKg == 0m ? current.AverageCostPerKg!.Value
            : remainingValue.Divide(remainingKg).Round(AverageCostPrecision.InternalScale));
    }

    public static AverageCostPosition Apply(AverageCostPosition? current, AverageCostMovement movement, ExactCostRatio? exactUnitCost = null)
    {
        ArgumentNullException.ThrowIfNull(movement);
        current?.RequireLegacy();
        return ApplyCore(current, new(null, movement.Kind, movement.QuantityKg, movement.StockOnHandBeforeKg,
            movement.UnitCostPerStockKg, movement.UnitCostIsPerStockKg, movement.IsBaseCurrency, movement.AdditionalCostPerStockKg), exactUnitCost);
    }

    /// <summary>URN-D27 same moving-average algorithm, with no unit conversion or owner approval inference.</summary>
    public static AverageCostPosition ApplyInBaseUnit(AverageCostPosition? current, AverageCostBaseUnitMovementV1 movement,
        ExactCostRatio? exactUnitCost = null)
    {
        ArgumentNullException.ThrowIfNull(movement); ArgumentNullException.ThrowIfNull(movement.Binding);
        if (current is not null) movement.Binding.RequireSame(current.BaseUnitBinding);
        movement.Binding.RequireQuantity(movement.Quantity); movement.Binding.RequireQuantity(movement.StockOnHandBefore);
        return ApplyCore(current, new(movement.Binding, movement.Kind, movement.Quantity, movement.StockOnHandBefore,
            movement.UnitCostPerBaseUnit, movement.UnitCostIsPerBaseUnit, movement.IsBaseCurrency, movement.AdditionalCostPerBaseUnit), exactUnitCost);
    }

    private static AverageCostPosition ApplyCore(AverageCostPosition? current, AverageCostStep movement, ExactCostRatio? exactUnitCost)
    {
        if (!Enum.IsDefined(movement.Kind))
        {
            throw new ArgumentOutOfRangeException(nameof(movement), "Unknown movement kind.");
        }

        if (movement.Quantity <= 0m)
        {
            throw new ArgumentOutOfRangeException(nameof(movement), "A movement moves a positive quantity.");
        }

        if (movement.StockOnHandBefore < 0m)
        {
            throw new ArgumentOutOfRangeException(nameof(movement), "Physical stock before the movement is not negative.");
        }

        if (movement.Kind == AverageCostMovementKind.PurchaseReceipt
            && (exactUnitCost is null ? movement.UnitCost is null or < 0m : exactUnitCost.Sign < 0))
        {
            throw new ArgumentOutOfRangeException(nameof(movement), "A purchase receipt carries a non-negative unit cost.");
        }

        if (movement.Kind is AverageCostMovementKind.CustomerReturn or AverageCostMovementKind.PurchaseReturn
            && (movement.UnitCost is < 0m || exactUnitCost?.Sign < 0))
        {
            throw new ArgumentOutOfRangeException(nameof(movement), "A return's original unit cost is not negative.");
        }

        if (movement.AdditionalCost is { } additional
            && (movement.Kind != AverageCostMovementKind.PurchaseReceipt || additional < 0m))
        {
            throw new ArgumentOutOfRangeException(
                nameof(movement), "Only a purchase receipt carries an additional cost, and it is non-negative.");
        }

        if (current is { Status: AverageCostStatus.Unreadable })
        {
            return current;
        }

        var trackedQuantity = current?.QuantityInBaseUnit ?? 0m;
        if (movement.StockOnHandBefore != trackedQuantity)
        {
            return AverageCostPosition.UnreadableFor(movement.Binding, AverageCostUnreadableReason.LedgerStockMismatch);
        }

        return movement.Kind switch
        {
            AverageCostMovementKind.PurchaseReceipt => ApplyReceipt(current, movement, exactUnitCost),
            AverageCostMovementKind.Issue => ApplyIssue(current, movement),
            AverageCostMovementKind.ProductionReceipt =>
                AverageCostPosition.UnreadableFor(movement.Binding, AverageCostUnreadableReason.ProductionSource),
            AverageCostMovementKind.CustomerReturn => ApplyCustomerReturn(current, movement, exactUnitCost),
            AverageCostMovementKind.PurchaseReturn => ApplyPurchaseReturn(current, movement, exactUnitCost),
            _ => AverageCostPosition.UnreadableFor(movement.Binding, AverageCostUnreadableReason.Return),
        };
    }

    /// <summary>
    /// SAT-D304: the approved opening cost of a position the ledger never tracked (<paramref name="current"/> is null).
    /// It costs the position's whole physical stock on hand at the entered base-currency unit cost per stock kilogram.
    /// A position that already has a ledger state is never overwritten (the command refuses before calling); a missing
    /// cost is simply not entered ("yok", never zero), so a zero cost is refused here.
    /// </summary>
    public static AverageCostPosition ApplyOpeningCost(
        AverageCostPosition? current, decimal stockOnHandKg, decimal unitCostPerStockKg)
    {
        current?.RequireLegacy();
        return ApplyOpeningCostCore(current, null, stockOnHandKg, unitCostPerStockKg);
    }

    /// <summary>URN-D27: seeds the same approved opening cost in an explicit historical base unit.
    /// The caller still owns current Settings approval, physical stock and transaction checks.</summary>
    public static AverageCostPosition ApplyOpeningCostInBaseUnit(AverageCostPosition? current,
        AverageCostBaseUnitBindingV1 binding, decimal stockOnHand, decimal unitCostPerBaseUnit)
    {
        RequireBinding(binding, current, stockOnHand);
        return ApplyOpeningCostCore(current, binding, stockOnHand, unitCostPerBaseUnit);
    }

    private static AverageCostPosition ApplyOpeningCostCore(AverageCostPosition? current,
        AverageCostBaseUnitBindingV1? binding, decimal stockOnHandKg, decimal unitCostPerStockKg)
    {
        if (current is not null)
        {
            throw new InvalidOperationException("An opening cost seeds only a position the ledger never tracked.");
        }

        if (stockOnHandKg <= 0m)
        {
            throw new ArgumentOutOfRangeException(nameof(stockOnHandKg), "An opening cost costs positive stock on hand.");
        }

        if (unitCostPerStockKg <= 0m || !AverageCostPrecision.IsAtInternalScale(unitCostPerStockKg))
        {
            throw new ArgumentOutOfRangeException(
                nameof(unitCostPerStockKg), "An opening cost is positive with at most the internal scale of decimals.");
        }

        return AverageCostPosition.KnownFor(binding, stockOnHandKg, unitCostPerStockKg);
    }

    /// <summary>
    /// Moves <paramref name="quantityKg"/> from source to target. The target receives it at the source's average. Either
    /// position is unreadable when its own side cannot be computed; an unreadable or unknown source makes the target
    /// unreadable (it cannot be costed from nothing).
    /// </summary>
    public static AverageCostTransferResult ApplyTransfer(
        AverageCostPosition? source,
        decimal sourceStockOnHandBeforeKg,
        AverageCostPosition? target,
        decimal targetStockOnHandBeforeKg,
        decimal quantityKg)
    {
        source?.RequireLegacy(); target?.RequireLegacy();
        return ApplyTransferCore(source, sourceStockOnHandBeforeKg, target, targetStockOnHandBeforeKg, quantityKg, null);
    }

    /// <summary>URN-D27: uses the same source-cost transfer and blending, without conversion or history relabelling.</summary>
    public static AverageCostTransferResult ApplyTransferInBaseUnit(AverageCostBaseUnitBindingV1 binding,
        AverageCostPosition? source, decimal sourceStockOnHandBefore, AverageCostPosition? target,
        decimal targetStockOnHandBefore, decimal quantity)
    {
        RequireBinding(binding, source, sourceStockOnHandBefore);
        RequireBinding(binding, target, targetStockOnHandBefore);
        binding.RequireQuantity(quantity);
        return ApplyTransferCore(source, sourceStockOnHandBefore, target, targetStockOnHandBefore, quantity, binding);
    }

    private static AverageCostTransferResult ApplyTransferCore(AverageCostPosition? source,
        decimal sourceStockOnHandBeforeKg, AverageCostPosition? target, decimal targetStockOnHandBeforeKg,
        decimal quantityKg, AverageCostBaseUnitBindingV1? binding)
    {
        var sourceAfter = ApplyCore(source, new(binding,
            AverageCostMovementKind.Issue, quantityKg, sourceStockOnHandBeforeKg, null, true, true, null), null);
        if (source is not { Status: AverageCostStatus.Known } || sourceAfter.Status != AverageCostStatus.Known)
        {
            // The target is not touched by a source that has no readable average to hand over.
            var targetUnreadable = target is { Status: AverageCostStatus.Unreadable }
                ? target
                : AverageCostPosition.UnreadableFor(binding, AverageCostUnreadableReason.TransferSourceUnreadable);
            return new(sourceAfter, targetUnreadable);
        }

        var targetAfter = ApplyCore(target, new(binding,
            AverageCostMovementKind.PurchaseReceipt, quantityKg, targetStockOnHandBeforeKg, source.AverageCostPerBaseUnit, true, true, null), null);
        return new(sourceAfter, targetAfter);
    }

    /// <summary>
    /// KLN-D64 (1): the reverse movement of a cancelled transfer dispatch. <paramref name="quantityKg"/> leaves the position
    /// the dispatch moved it to (an issue at that position's average) and re-enters the source at
    /// <paramref name="dispatchUnitCostPerKg"/>, the unit cost the dispatch used. The source's own average at cancel time
    /// is never used for the returning quantity; it only blends with it as a receipt. A dispatch whose unit cost is unknown
    /// (<c>null</c>) leaves the source unreadable (<see cref="AverageCostUnreadableReason.TransferSourceUnreadable"/>):
    /// the returning quantity cannot be costed from nothing, and the current average is not a stand-in. A zero dispatch
    /// cost is "cost unknown" like any receipt (<see cref="AverageCostUnreadableReason.ZeroCostReceipt"/>).
    /// KLN-D64 (2): while transfers do not post to the cost ledger, the cancellation does not either; this rule is ready
    /// for when transfer cost posting starts and no movement path calls it before then.
    /// </summary>
    public static AverageCostTransferDispatchCancelResult ApplyTransferDispatchCancel(
        AverageCostPosition? dispatchedTo,
        decimal dispatchedToStockOnHandBeforeKg,
        AverageCostPosition? source,
        decimal sourceStockOnHandBeforeKg,
        decimal quantityKg,
        decimal? dispatchUnitCostPerKg)
    {
        dispatchedTo?.RequireLegacy(); source?.RequireLegacy();
        return ApplyTransferDispatchCancelCore(dispatchedTo, dispatchedToStockOnHandBeforeKg, source,
            sourceStockOnHandBeforeKg, quantityKg, dispatchUnitCostPerKg, null);
    }

    /// <summary>URN-D27/KLN-D64: cancellation restores the original dispatch cost in the original base unit.
    /// A current unit/profile change cannot reinterpret the dispatch or either cost pool.</summary>
    public static AverageCostTransferDispatchCancelResult ApplyTransferDispatchCancelInBaseUnit(
        AverageCostBaseUnitBindingV1 binding, AverageCostPosition? dispatchedTo, decimal dispatchedToStockOnHandBefore,
        AverageCostPosition? source, decimal sourceStockOnHandBefore, decimal quantity, decimal? dispatchUnitCostPerBaseUnit)
    {
        RequireBinding(binding, dispatchedTo, dispatchedToStockOnHandBefore);
        RequireBinding(binding, source, sourceStockOnHandBefore);
        binding.RequireQuantity(quantity);
        return ApplyTransferDispatchCancelCore(dispatchedTo, dispatchedToStockOnHandBefore, source,
            sourceStockOnHandBefore, quantity, dispatchUnitCostPerBaseUnit, binding);
    }

    private static AverageCostTransferDispatchCancelResult ApplyTransferDispatchCancelCore(
        AverageCostPosition? dispatchedTo, decimal dispatchedToStockOnHandBeforeKg, AverageCostPosition? source,
        decimal sourceStockOnHandBeforeKg, decimal quantityKg, decimal? dispatchUnitCostPerKg,
        AverageCostBaseUnitBindingV1? binding)
    {
        if (dispatchUnitCostPerKg is < 0m)
        {
            throw new ArgumentOutOfRangeException(
                nameof(dispatchUnitCostPerKg), "A dispatch unit cost, when known, is not negative.");
        }

        var dispatchedToAfter = ApplyCore(dispatchedTo, new(binding,
            AverageCostMovementKind.Issue, quantityKg, dispatchedToStockOnHandBeforeKg, null, true, true, null), null);
        if (dispatchUnitCostPerKg is not { } dispatchUnitCost)
        {
            // The source is not re-costed from its own average: without the dispatch cost it has no figure to take back.
            var sourceUnreadable = source is { Status: AverageCostStatus.Unreadable }
                ? source
                : AverageCostPosition.UnreadableFor(binding, AverageCostUnreadableReason.TransferSourceUnreadable);
            return new(dispatchedToAfter, sourceUnreadable);
        }

        var sourceAfter = ApplyCore(source, new(binding,
            AverageCostMovementKind.PurchaseReceipt, quantityKg, sourceStockOnHandBeforeKg, dispatchUnitCost, true, true, null), null);
        return new(dispatchedToAfter, sourceAfter);
    }

    /// <summary>
    /// KLN-D90: values the shortage fire of a transfer receipt at <paramref name="dispatchUnitCostPerKg"/>, the unit cost
    /// the dispatch used (the KLN-D64 rule), never at the moving average at receipt time. An unknown dispatch cost
    /// (<c>null</c>) or a zero one ("cost unknown", as for any receipt) leaves the valuation unknown; the current average
    /// is not a stand-in. No accounting entry is written until ledger posting opens (account mapping: Finance spec), and
    /// while transfers do not post to the cost ledger (KLN-D64 (2)) no movement path calls this rule.
    /// </summary>
    public static AverageCostTransferShortageValuation ValueTransferReceiptShortage(
        decimal shortageKg,
        decimal? dispatchUnitCostPerKg)
    {
        if (shortageKg <= 0m)
        {
            throw new ArgumentOutOfRangeException(nameof(shortageKg), "A transfer receipt shortage is positive.");
        }

        if (dispatchUnitCostPerKg is < 0m)
        {
            throw new ArgumentOutOfRangeException(
                nameof(dispatchUnitCostPerKg), "A dispatch unit cost, when known, is not negative.");
        }

        return dispatchUnitCostPerKg is { } unitCost && unitCost != 0m
            ? new(shortageKg, unitCost, shortageKg * unitCost)
            : new(shortageKg, null, null);
    }

    private static AverageCostPosition ApplyReceipt(AverageCostPosition? current, AverageCostStep movement, ExactCostRatio? exactUnitCost = null)
    {
        if (!movement.CostIsPerUnit)
        {
            return AverageCostPosition.UnreadableFor(movement.Binding, AverageCostUnreadableReason.UnitConversion);
        }

        if (!movement.IsBaseCurrency)
        {
            return AverageCostPosition.UnreadableFor(movement.Binding, AverageCostUnreadableReason.ForeignCurrency);
        }

        // SAT-D302 (1): additional cost (freight, customs) never enters the v1 average. The receipt entering at its own
        // purchase price is the implementation reading of that decision (reversible). Turning it on later is a setting
        // whose key, default and owner come with the expense structure (SAT-D302 (2), ALS-D80).
        var receiptCost = exactUnitCost ?? ExactCostRatio.Of(movement.UnitCost!.Value);
        if (receiptCost.Sign == 0)
        {
            // Sinan 2026-11-11: a zero unit cost is "cost unknown", it never enters the average.
            return AverageCostPosition.UnreadableFor(movement.Binding, AverageCostUnreadableReason.ZeroCostReceipt);
        }

        var heldQuantity = current?.QuantityInBaseUnit ?? 0m;
        var newQuantity = heldQuantity + movement.Quantity;
        if (heldQuantity == 0m)
        {
            return AverageCostPosition.KnownFor(movement.Binding, newQuantity, receiptCost.Round(AverageCostPrecision.InternalScale));
        }

        var heldCost = current!.AverageCostPerBaseUnit!.Value;
        var blended = ExactCostRatio.Of(heldQuantity).Multiply(heldCost).Add(receiptCost.Multiply(movement.Quantity)).Divide(newQuantity);
        return AverageCostPosition.KnownFor(movement.Binding, newQuantity, blended.Round(AverageCostPrecision.InternalScale));
    }

    /// <summary>
    /// SAT-D303 / KLN-D64: the reversal of the original issue enters at that issue's unit cost and blends like a
    /// receipt. Without the original cost the position is unreadable; nothing is guessed from the current average.
    /// </summary>
    private static AverageCostPosition ApplyCustomerReturn(AverageCostPosition? current, AverageCostStep movement, ExactCostRatio? exactUnitCost)
    {
        if (movement.UnitCost is null && exactUnitCost is null)
        {
            return AverageCostPosition.UnreadableFor(movement.Binding, AverageCostUnreadableReason.Return);
        }

        return ApplyReceipt(current, movement, exactUnitCost);
    }

    /// <summary>
    /// SAT-D306: the return leaves at the original purchase line's unit cost <c>c</c>; the remaining average is
    /// <c>round4((q·a − Δ·c) / (q − Δ))</c>. Returning more than is held is negative stock (SAT-D301/D318). A return that
    /// empties the position keeps its last average only when no value is left over; a left-over value, or a remaining
    /// value that is not positive, needs a cost-difference record whose posting is not specified (SAT-D306 (c)): the
    /// position is unreadable instead, fail-closed.
    /// </summary>
    private static AverageCostPosition ApplyPurchaseReturn(AverageCostPosition? current, AverageCostStep movement, ExactCostRatio? exactUnitCost)
    {
        var heldQuantity = current?.QuantityInBaseUnit ?? 0m;
        if (current is null || movement.Quantity > heldQuantity)
        {
            return AverageCostPosition.UnreadableFor(movement.Binding, AverageCostUnreadableReason.NegativeStock);
        }

        var returnCost = exactUnitCost ?? (movement.UnitCost is { } scalar ? ExactCostRatio.Of(scalar) : null);
        if (returnCost is null)
        {
            return AverageCostPosition.UnreadableFor(movement.Binding, AverageCostUnreadableReason.Return);
        }

        if (!movement.CostIsPerUnit)
        {
            return AverageCostPosition.UnreadableFor(movement.Binding, AverageCostUnreadableReason.UnitConversion);
        }

        if (!movement.IsBaseCurrency)
        {
            return AverageCostPosition.UnreadableFor(movement.Binding, AverageCostUnreadableReason.ForeignCurrency);
        }

        if (returnCost.Sign == 0)
        {
            // A zero cost is "cost unknown" (Sinan 2026-11-11), on the way out as on the way in.
            return AverageCostPosition.UnreadableFor(movement.Binding, AverageCostUnreadableReason.ZeroCostReceipt);
        }

        var heldCost = current.AverageCostPerBaseUnit!.Value;
        var remainingQuantity = heldQuantity - movement.Quantity;
        var remainingValue = ExactCostRatio.Of(heldQuantity).Multiply(heldCost).Subtract(returnCost.Multiply(movement.Quantity));
        if (remainingQuantity == 0m ? remainingValue.Sign != 0 : remainingValue.Sign <= 0)
        {
            return AverageCostPosition.UnreadableFor(movement.Binding, AverageCostUnreadableReason.Return);
        }

        if (remainingQuantity == 0m)
        {
            return AverageCostPosition.KnownFor(movement.Binding, 0m, heldCost);
        }

        return AverageCostPosition.KnownFor(movement.Binding, remainingQuantity, remainingValue.Divide(remainingQuantity).Round(AverageCostPrecision.InternalScale));
    }

    /// <summary>
    /// SAT-D371 (completes SAT-D306 (c)): whether a purchase return of <paramref name="quantityKg"/> leaving a readable
    /// position at <paramref name="unitCostPerStockKg"/> (base currency, per stock kilogram) would leave the cost
    /// difference that the purchase-return step of <see cref="Apply"/> answers as unreadable: a residual value at zero
    /// stock, or a remaining value that is not positive. The account of that difference is named by the Finance
    /// accounting-voucher spec; until then the caller refuses such a return. A position that is not readable, or a
    /// return larger than the position, has no measurable difference here (those paths keep their own rules). A cost
    /// that is unknown is not passed in: a zero or negative cost is a caller error.
    /// </summary>
    public static bool PurchaseReturnLeavesCostDifference(
        AverageCostPosition current, decimal quantityKg, decimal unitCostPerStockKg)
    {
        ArgumentNullException.ThrowIfNull(current);
        current.RequireLegacy();
        return PurchaseReturnLeavesCostDifferenceCore(current, quantityKg, unitCostPerStockKg);
    }

    /// <summary>Same SAT-D371 guard for an explicitly bound base-unit pool; no accounting policy is selected here.</summary>
    public static bool PurchaseReturnLeavesCostDifferenceInBaseUnit(AverageCostPosition current,
        AverageCostBaseUnitBindingV1 binding, decimal quantity, decimal unitCostPerBaseUnit)
    {
        ArgumentNullException.ThrowIfNull(current);
        RequireBinding(binding, current, quantity);
        return PurchaseReturnLeavesCostDifferenceCore(current, quantity, unitCostPerBaseUnit);
    }

    private static bool PurchaseReturnLeavesCostDifferenceCore(AverageCostPosition current,
        decimal quantityKg, decimal unitCostPerStockKg)
    {
        if (quantityKg <= 0m)
        {
            throw new ArgumentOutOfRangeException(nameof(quantityKg), "A return moves a positive quantity.");
        }

        if (unitCostPerStockKg <= 0m)
        {
            throw new ArgumentOutOfRangeException(
                nameof(unitCostPerStockKg), "A known return cost is positive; an unknown cost is not passed in.");
        }

        if (current.Status != AverageCostStatus.Known
            || current.QuantityInBaseUnit is not { } heldKg
            || current.AverageCostPerBaseUnit is not { } heldCost
            || quantityKg > heldKg)
        {
            return false;
        }

        return LeavesCostDifference(heldKg, heldCost, quantityKg, unitCostPerStockKg);
    }

    /// <summary>SAT-D306 (c): the single rule both the ledger step and the SAT-D371 refusal read.</summary>
    private static bool LeavesCostDifference(decimal heldKg, decimal heldCost, decimal quantityKg, decimal returnCost)
    {
        var remainingKg = heldKg - quantityKg;
        var remainingValue = (heldKg * heldCost) - (quantityKg * returnCost);
        return remainingKg == 0m ? remainingValue != 0m : remainingValue <= 0m;
    }

    private static void RequireBinding(AverageCostBaseUnitBindingV1 binding, AverageCostPosition? current,
        decimal quantity)
    {
        ArgumentNullException.ThrowIfNull(binding);
        if (current is not null) binding.RequireSame(current.BaseUnitBinding);
        binding.RequireQuantity(quantity);
    }

    private static AverageCostPosition ApplyIssue(AverageCostPosition? current, AverageCostStep movement)
    {
        var heldQuantity = current?.QuantityInBaseUnit ?? 0m;
        if (current is null || movement.Quantity > heldQuantity)
        {
            return AverageCostPosition.UnreadableFor(movement.Binding, AverageCostUnreadableReason.NegativeStock);
        }

        return AverageCostPosition.KnownFor(movement.Binding, heldQuantity - movement.Quantity, current.AverageCostPerBaseUnit!.Value);
    }
}
